using Sim;
using Sim.Ai;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>
/// A file whose entity or agent block is truncated, damaged, from a newer version or
/// nonsensical is refused before anything is touched: world, entities, agents and what
/// follows stay exactly as they were.
/// </summary>
public class EntitySafeLoadTests
{
    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    /// <summary>A game in full swing: a locked door, things carried and contained, an order under way, turn-based.</summary>
    private static Simulation Game(int seed = 0)
    {
        var w = Walled();
        var store = w.Entities;
        var door = Door(w);
        door.Set(StateKeys.Key, "red");
        door.Set(StateKeys.Locked, true);
        var chest = store.Spawn("chest", new(15, 1, 8))!;
        chest.Set(StateKeys.Open, true);
        var bag = store.Create("bag");
        store.PutInto(bag, store.Create("coin"));
        store.PutInto(chest, bag);
        store.Spawn("stove", new(18, 1, 18))!.Set(StateKeys.On, true);
        for (int x = 2; x <= 6; x++) w.SetFill(new(x, 1, 16), w.Materials.Id("snow"), (byte)(120 + seed));
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(3, 1, 3));
        var b = sim.Spawn("b", new(14, 1, 9));
        b.Team = sim.Factions.Define("others");
        sim.Factions.Set(b.Team, Factions.Player, Relation.Hostile);
        var key = store.Create("key");
        key.Set(StateKeys.Key, "red");
        store.GiveTo(a, key);
        sim.OrderMove(a, new(8, 1, 5));
        Run(sim, 20);
        sim.EnterTurnMode();
        Run(sim, 5);
        sim.OrderInteract(sim.ActiveAgent!, sim.ActiveAgent == a ? door : chest, sim.ActiveAgent == a ? VerbNames.Unlock : VerbNames.Close);
        Run(sim, 3);
        return sim;
    }

    private static void Run(Simulation sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    /// <summary>The file of another game, with one state block replaced by the given bytes.</summary>
    private static readonly Lazy<Simulation> Donor = new(() => Game(seed: 7));

    private static byte[] FileWith(string key, int version, byte[] bytes)
    {
        var donor = Donor.Value; // only ever read
        // In order of key, as a save has them: blocks are put in place in the order of the file.
        var blocks = donor.World.CollectState().Where(b => b.Key != key).Append((key, version, bytes))
            .OrderBy(b => b.Item1, StringComparer.Ordinal).ToArray();
        return OldFormats.Write(donor.World, 5, blocks);
    }

    private const int AgentsVersion = Simulation.AgentStateVersion;
    private static int VersionOf(string key) => key == "entities" ? EntityStore.StateVersion : AgentsVersion;

    private static byte[] Block(World w, string key) => w.CollectState().Single(b => b.Key == key).Bytes;

    private static byte[] Bytes(Action<BinaryWriter> write)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) write(w);
        return ms.ToArray();
    }

    private static void AssertRefusedAndNothingChanged(byte[] file)
    {
        var sim = Game();
        var twin = Game();
        byte[] before = Saved(sim.World);
        Assert.Equal(before, Saved(twin.World));
        string entities = Describe(sim.World);
        var agents = sim.Agents.ToArray();
        int resets = 0;
        sim.Entities.Reset += () => resets++;

        Assert.IsType<InvalidDataException>(Record.Exception(() => WorldSerializer.LoadInto(sim.World, new MemoryStream(file))));

        Assert.Equal(before, Saved(sim.World)); // cells, entities, agents, turn state, every simulation
        Assert.Equal(entities, Describe(sim.World));
        Assert.Equal(agents, sim.Agents);
        Assert.Equal(0, resets);
        Assert.Equal(TimeMode.TurnBased, sim.Mode);
        // And it plays on exactly as if nothing had been tried.
        foreach (var s in new[] { sim, twin })
        {
            Run(s, 40);
            s.EndTurn();
            Run(s, 40);
        }
        Assert.Equal(Saved(twin.World), Saved(sim.World));
    }

    [Fact]
    public void TheFixtureIsAFileThatLoads()
    {
        var donor = Game(seed: 7);
        byte[] file = FileWith("entities", EntityStore.StateVersion, Block(donor.World, "entities"));
        var sim = Game();
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        Assert.Equal(Describe(donor.World), Describe(sim.World));
        foreach (var (a, b) in donor.World.CollectState().Zip(sim.World.CollectState()))
            Assert.True(a.Key == b.Key && a.Bytes.SequenceEqual(b.Bytes), $"block {a.Key} differs");
        Assert.Equal(Saved(donor.World), Saved(sim.World));
    }

    [Fact]
    public void AFileFromASimulationWithoutAgentsLeavesNone()
    {
        // A level saved without characters, teams or turns: its agent block is one byte saying so.
        var level = NewSim(Walled());
        Door(level.World);
        Run(level, 5);
        Assert.Equal(new byte[] { 0 }, Block(level.World, "simulation.agents"));

        var sim = Game();
        int restored = 0;
        var modes = new List<TimeMode>();
        sim.AgentsRestored += () => restored++;
        sim.ModeChanged += modes.Add;
        byte[] file = Saved(level.World);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        Assert.Empty(sim.Agents);
        Assert.Empty(sim.TurnOrder);
        Assert.Null(sim.ActiveAgent);
        Assert.Equal(TimeMode.RealTime, sim.Mode);
        Assert.Equal(1, sim.Factions.Count);
        Assert.Equal(1, restored);
        Assert.Equal(new[] { TimeMode.RealTime }, modes);
        Assert.Equal(file, Saved(sim.World)); // the saved state came back whole
        Assert.Equal(1, sim.World.Entities.Count); // the entities are the file's: its door and nothing else

        // The first byte is 0 or 1 and nothing follows a 0.
        AssertRefusedAndNothingChanged(FileWith("simulation.agents", AgentsVersion, new byte[] { 2 }));
        AssertRefusedAndNothingChanged(FileWith("simulation.agents", AgentsVersion, new byte[] { 0, 0 }));
    }

    [Fact]
    public void AFileWithoutAnAgentBlockLeavesNoAgentsAndNoBrains()
    {
        var level = NewSim(Walled());
        byte[] file = OldFormats.Write(level.World, 5,
            level.World.CollectState().Where(b => b.Key != "simulation.agents").ToArray());
        var sim = Game();
        sim.EnableNpcs(1);
        sim.Npcs!.Add(sim.Agents[1], new NpcArchetype { Name = "guard", Behaviours = [new Idle()] });
        Run(sim, 10); // so that the director follows everybody's footsteps
        int restored = 0;
        sim.AgentsRestored += () => restored++;
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        Assert.Empty(sim.Agents);
        Assert.Empty(sim.Npcs.Brains);
        Assert.Equal(TimeMode.RealTime, sim.Mode);
        Assert.Equal(1, sim.Factions.Count);
        Assert.Equal(1, restored);
        Run(sim, 30);
        var party = sim.Spawn("new", new(3, 1, 3)); // a party is spawned again after loading
        Assert.Equal(0, party.Id);
        Assert.True(sim.OrderMove(party, new(6, 1, 3)));
        Run(sim, 120);
        Assert.Equal(new Int3(6, 1, 3), party.Cell);
    }

    [Theory]
    [InlineData("entities")]
    [InlineData("simulation.agents")]
    public void ATruncatedBlockIsRefused(string key)
    {
        byte[] whole = Block(Donor.Value.World, key);
        foreach (int length in new[] { 0, 1, 5, whole.Length / 2, whole.Length - 1 })
            AssertRefusedAndNothingChanged(FileWith(key, VersionOf(key), whole[..length]));
    }

    [Theory]
    [InlineData("entities")]
    [InlineData("simulation.agents")]
    public void ABlockWithSomethingAfterItsEndIsRefused(string key)
    {
        byte[] whole = Block(Donor.Value.World, key);
        AssertRefusedAndNothingChanged(FileWith(key, VersionOf(key), whole.Append((byte)0).ToArray()));
    }

    [Theory]
    [InlineData("entities")]
    [InlineData("simulation.agents")]
    public void ABlockFromANewerVersionIsRefused(string key)
    {
        byte[] whole = Block(Donor.Value.World, key);
        AssertRefusedAndNothingChanged(FileWith(key, VersionOf(key) + 1, whole));
    }

    [Theory]
    [InlineData("entities")]
    [InlineData("simulation.agents")]
    public void ABlockOfNoiseIsRefused(string key)
    {
        var rng = new Random(5);
        for (int n = 0; n < 6; n++)
        {
            var bytes = new byte[rng.Next(1, 200)];
            rng.NextBytes(bytes);
            AssertRefusedAndNothingChanged(FileWith(key, VersionOf(key), bytes));
        }
    }

    /// <summary>Every single byte of a good block damaged in turn: refused untouched, or loaded into something that holds together.</summary>
    [Theory]
    [InlineData("entities")]
    [InlineData("simulation.agents")]
    public void AnyOneDamagedByteIsRefusedOrLoadsIntoAWorldThatHoldsTogether(string key)
    {
        byte[] whole = Block(Donor.Value.World, key);
        int refused = 0, loaded = 0;
        // Every byte of the first hundred, where the counts and indexes are, then a sample of the rest.
        for (int i = 0; i < whole.Length; i += i < 100 ? 1 : 7)
        {
            byte[] bad = (byte[])whole.Clone();
            bad[i] ^= 0xFF;
            var sim = Game();
            byte[] before = Saved(sim.World);
            var error = Record.Exception(() => WorldSerializer.LoadInto(sim.World, new MemoryStream(FileWith(key, VersionOf(key), bad))));
            if (error != null)
            {
                Assert.IsType<InvalidDataException>(error);
                Assert.Equal(before, Saved(sim.World));
                refused++;
                continue;
            }
            loaded++;
            // Whatever it says now, using it must not hang or throw.
            foreach (var e in sim.Entities.All)
            {
                sim.Entities.Outermost(e);
                sim.Entities.WeightOf(e);
            }
            _ = sim.ActiveAgent;
            Run(sim, 30);
            if (sim.Mode == TimeMode.TurnBased) sim.EndTurn();
            Run(sim, 30);
            Saved(sim.World);
        }
        Assert.True(refused > 10 && loaded > 10, $"{refused} refused, {loaded} loaded");
    }

    private static void Entity(BinaryWriter b, int id, int type, EntityPlacement placement, int holder)
    {
        b.Write(id); b.Write(type); b.Write((byte)placement);
        b.Write(0); b.Write(0); b.Write(0); b.Write((byte)0); b.Write((byte)0); b.Write((byte)0);
        b.Write(holder);
        b.Write(0);
    }

    [Fact]
    public void ContainersInsideEachOtherAreRefused()
    {
        // Two bags, each in the other; then a ring of three.
        AssertRefusedAndNothingChanged(FileWith("entities", 1, Bytes(b =>
        {
            b.Write(3); b.Write(1); b.Write("bag"); b.Write(2);
            Entity(b, 1, 0, EntityPlacement.Contained, 2);
            Entity(b, 2, 0, EntityPlacement.Contained, 1);
        })));
        AssertRefusedAndNothingChanged(FileWith("entities", 1, Bytes(b =>
        {
            b.Write(4); b.Write(1); b.Write("bag"); b.Write(3);
            Entity(b, 1, 0, EntityPlacement.Contained, 2);
            Entity(b, 2, 0, EntityPlacement.Contained, 3);
            Entity(b, 3, 0, EntityPlacement.Contained, 1);
        })));
        // A bag in itself.
        AssertRefusedAndNothingChanged(FileWith("entities", 1, Bytes(b =>
        {
            b.Write(2); b.Write(1); b.Write("bag"); b.Write(1);
            Entity(b, 1, 0, EntityPlacement.Contained, 1);
        })));
    }

    [Fact]
    public void ReferencesThatLeadNowhereAreRefused()
    {
        // Inside something that is not in the file; inside something that is no container;
        // held by nobody; an id beyond the counter; an id twice; a type that is not listed.
        AssertRefusedAndNothingChanged(FileWith("entities", 1, Bytes(b =>
        {
            b.Write(3); b.Write(1); b.Write("coin"); b.Write(1);
            Entity(b, 1, 0, EntityPlacement.Contained, 2);
        })));
        AssertRefusedAndNothingChanged(FileWith("entities", 1, Bytes(b =>
        {
            b.Write(3); b.Write(1); b.Write("coin"); b.Write(2);
            Entity(b, 1, 0, EntityPlacement.Contained, 2);
            Entity(b, 2, 0, EntityPlacement.Cells, -1);
        })));
        AssertRefusedAndNothingChanged(FileWith("entities", 1, Bytes(b =>
        {
            b.Write(2); b.Write(1); b.Write("coin"); b.Write(1);
            Entity(b, 1, 0, EntityPlacement.Held, -1);
        })));
        AssertRefusedAndNothingChanged(FileWith("entities", 1, Bytes(b =>
        {
            b.Write(2); b.Write(1); b.Write("coin"); b.Write(1);
            Entity(b, 5, 0, EntityPlacement.Cells, -1);
        })));
        AssertRefusedAndNothingChanged(FileWith("entities", 1, Bytes(b =>
        {
            b.Write(3); b.Write(1); b.Write("coin"); b.Write(2);
            Entity(b, 1, 0, EntityPlacement.Cells, -1);
            Entity(b, 1, 0, EntityPlacement.Cells, -1);
        })));
        AssertRefusedAndNothingChanged(FileWith("entities", 1, Bytes(b =>
        {
            b.Write(2); b.Write(1); b.Write("coin"); b.Write(1);
            Entity(b, 1, 3, EntityPlacement.Cells, -1);
        })));
        AssertRefusedAndNothingChanged(FileWith("entities", 1, Bytes(b =>
        {
            b.Write(2); b.Write(1); b.Write("unobtainium"); b.Write(0);
        })));
    }

    /// <summary>A good agent block of a game, with one thing in it changed by reflection before saving.</summary>
    private static byte[] AgentBlockAfter(Action<Simulation> damage)
    {
        var donor = Game(seed: 7);
        damage(donor);
        return Block(donor.World, "simulation.agents");
    }

    private static void SetPrivate(Simulation sim, string field, object value) =>
        typeof(Simulation).GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(sim, value);

    [Fact]
    public void AgentBlocksWithIndexesOutOfRangeAreRefused()
    {
        // Where the agent is on its path; the turn; the turn order.
        AssertRefusedAndNothingChanged(FileWith("simulation.agents", AgentsVersion, AgentBlockAfter(s =>
        {
            s.Agents[0].Path = new List<Int3> { new(3, 1, 3), new(4, 1, 3) };
            s.Agents[0].StepCosts = null;
            s.Agents[0].Next = 2;
        })));
        AssertRefusedAndNothingChanged(FileWith("simulation.agents", AgentsVersion, AgentBlockAfter(s =>
        {
            s.Agents[0].Path = new List<Int3> { new(3, 1, 3), new(4, 1, 3) };
            s.Agents[0].StepCosts = null;
            s.Agents[0].Next = -1;
        })));
        AssertRefusedAndNothingChanged(FileWith("simulation.agents", AgentsVersion, AgentBlockAfter(s =>
        {
            s.Agents[0].Path = new List<Int3> { new(3, 1, 3), new(4, 1, 3) };
            s.Agents[0].Next = 1;
            s.Agents[0].StepCosts = new List<int> { 0 };
        })));
        AssertRefusedAndNothingChanged(FileWith("simulation.agents", AgentsVersion, AgentBlockAfter(s => SetPrivate(s, "_turnIndex", -1))));
        AssertRefusedAndNothingChanged(FileWith("simulation.agents", AgentsVersion, AgentBlockAfter(s => SetPrivate(s, "_turnIndex", 3))));
        AssertRefusedAndNothingChanged(FileWith("simulation.agents", AgentsVersion, AgentBlockAfter(s => SetPrivate(s, "_order", new List<Agent> { s.Agents[0], s.Agents[0] }))));
        AssertRefusedAndNothingChanged(FileWith("simulation.agents", AgentsVersion, AgentBlockAfter(s => s.Agents[1].X = double.NaN)));
    }

    [Fact]
    public void AnOrderInAFileForSomethingThatIsNotInItIsDroppedWhole()
    {
        // Cannot come from play (orders end when their entity is removed), but a file can say anything.
        var donor = Game(seed: 7);
        var a = donor.Agents[0];
        var altar = donor.Entities.Spawn("altar", new(4, 1, 3))!;
        var coin = donor.Entities.Create("coin");
        donor.Entities.GiveTo(a, coin);
        a.Work = new WorkOrder(JobNames.Interact, altar, coin, "pray");
        byte[] agents = Block(donor.World, "simulation.agents");
        a.Work = null;
        donor.Entities.Remove(coin); // the entity block is written without the coin
        var blocks = donor.World.CollectState().Where(b => b.Key != "simulation.agents").Append(("simulation.agents", AgentsVersion, agents))
            .OrderBy(b => b.Item1, StringComparer.Ordinal).ToArray();

        var sim = Game();
        WorldSerializer.LoadInto(sim.World, new MemoryStream(OldFormats.Write(donor.World, 5, blocks)));
        Assert.Null(sim.Agents[0].Work);
        int prayed = 0;
        sim.Interacted += (_, _, verb) => prayed += verb == "pray" ? 1 : 0;
        Run(sim, 200);
        Assert.Equal(0, prayed);
    }

    [Fact]
    public void AnOrderEndsTheMomentItsTargetOrItsItemIsRemoved()
    {
        foreach (bool removeItem in new[] { false, true })
        foreach (bool turns in new[] { false, true })
        {
            var w = Floor();
            var sim = NewSim(w);
            var a = sim.Spawn("a", new(3, 1, 3));
            var altar = w.Entities.Spawn("altar", new(9, 1, 3))!;
            var bag = w.Entities.Create("bag");
            var coin = w.Entities.Create("coin");
            w.Entities.PutInto(bag, coin);
            w.Entities.GiveTo(a, bag);
            if (turns) sim.EnterTurnMode();
            Assert.True(sim.OrderInteract(a, altar, "pray", coin));
            Run(sim, 6);
            Assert.True(a.Moving);
            Assert.Same(altar, a.InteractTarget);

            // The item goes with the bag it is in.
            w.Entities.Remove(removeItem ? bag : altar);
            Assert.Null(a.InteractTarget);
            Assert.False(a.Working);
            var twin = NewSim(new World(MaterialTable.CreateDefault(), Defs()));
            WorldSerializer.LoadInto(twin.World, new MemoryStream(Saved(w)));
            for (int i = 0; i < 120; i++)
            {
                sim.Step();
                twin.Step();
            }
            Assert.False(a.Moving); // it stopped after the step it was on
            Assert.True(a.Cell.X < 8);
            Assert.Equal(Saved(w), Saved(twin.World));
        }
    }
}
