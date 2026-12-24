using System.Text;
using Sim;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

public class EntitySaveTests
{
    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    [Fact]
    public void EntitiesTheirStateAndInventoriesSurviveSaveAndLoad()
    {
        var w = Walled();
        var store = w.Entities;
        var sim = NewSim(w);
        var agent = sim.Spawn("a", new(3, 1, 3));

        var door = Door(w);
        door.Set(StateKeys.Key, "red");
        door.Set(StateKeys.Locked, true);
        var machine = store.Spawn("machine", new(14, 1, 12), rotation: 1)!;
        machine.Set("charge", 0.75);
        var painting = store.SpawnOnFace("painting", new(WallX, 2, 8), Axis.X, FaceSide.Negative)!;
        painting.Set("artist", "Vermeer");
        var chest = store.Spawn("chest", new(4, 1, 8))!;
        chest.Set(StateKeys.Open, true);
        var bag = store.Create("bag");
        var gone = store.Spawn("coin", new(1, 1, 1))!; // leaves a gap in the ids
        var coinInBag = store.Create("coin");
        var key = store.Create("key");
        key.Set(StateKeys.Key, "red");
        var limbo = store.Create("coin");
        store.Remove(gone);
        store.PutInto(bag, coinInBag);
        store.PutInto(chest, bag);
        store.GiveTo(agent, key);

        var loaded = SaveAndLoad(w);
        Assert.Equal(Describe(w), Describe(loaded));
        Assert.Equal(store.Count, loaded.Entities.Count);

        // The indexes are rebuilt, not just the list.
        var door2 = loaded.Entities.OnFace(new(WallX, 2, DoorZ), Axis.X).Single();
        Assert.Equal(door.Id, door2.Id);
        Assert.True(door2.IsLocked);
        Assert.Equal("red", door2.Get(StateKeys.Key).AsText);
        Assert.Equal(machine.Id, loaded.Entities.At(new(16, 2, 13)).Single().Id);
        Assert.Equal(0.75, loaded.Entities.Get(machine.Id)!.Get("charge").AsNumber);
        Assert.Equal(FaceSide.Negative, loaded.Entities.Get(painting.Id)!.Side);
        var chest2 = loaded.Entities.Get(chest.Id)!;
        var bag2 = loaded.Entities.ContentsOf(chest2).Single();
        Assert.Equal(coinInBag.Id, loaded.Entities.ContentsOf(bag2).Single().Id);
        Assert.Equal(key.Id, loaded.Entities.HeldBy(agent.Id).Single().Id);
        Assert.Equal(EntityPlacement.None, loaded.Entities.Get(limbo.Id)!.Placement);

        // What blocks, blocks again; and the locked door is still locked for those without the key.
        Assert.NotNull(loaded.Blockers);
        Assert.Null(Nav.FindPath(loaded, new(7, 1, DoorZ), new(13, 1, DoorZ)));
        Assert.False(Nav.IsStandable(loaded, new(15, 1, 13)));

        // New entities carry on after the highest id ever used.
        Assert.Equal(store.Create("coin").Id, loaded.Entities.Create("coin").Id);

        // A simulation started on the loaded world finds the agent, with the key in its hands.
        var sim2 = NewSim(loaded);
        var agent2 = sim2.Agents.Single();
        Assert.Equal("a", agent2.Name);
        Assert.Equal(agent.Cell, agent2.Cell);
        Assert.True(sim2.OrderMove(agent2, new(13, 1, DoorZ)));
        Settle(sim2);
        Assert.True(door2.IsOpen);
        Assert.False(door2.IsLocked);

        // Loading into the world a simulation is running on keeps the agent object, and the
        // entity objects from before the load are dead.
        var reloaded = SaveAndLoad(w, w);
        Assert.Same(w, reloaded);
        Assert.Same(agent, sim.Agents.Single());
        Assert.False(door.Alive);
        Assert.NotSame(door, w.Entities.Get(door.Id));
        Assert.Equal(key.Id, w.Entities.HeldBy(agent).Single().Id);
    }

    [Fact]
    public void SavingTwiceGivesTheSameBytes()
    {
        byte[] Bytes()
        {
            var w = Walled();
            Door(w).Set("z", 1);
            var chest = w.Entities.Spawn("chest", new(4, 1, 8))!;
            chest.Set("b", "x");
            chest.Set("a", true);
            w.Entities.PutInto(chest, w.Entities.Create("coin"));
            return Saved(w);
        }
        Assert.Equal(Bytes(), Bytes());
    }

    [Fact]
    public void AWorldThatNeverHadAnEntitySavesNoEntityBlock()
    {
        var plain = new World(MaterialTable.CreateDefault());
        plain.SetSolid(new(1, 0, 1), plain.Materials.Id("stone"));
        byte[] before = Saved(plain);

        var other = new World(MaterialTable.CreateDefault());
        other.SetSolid(new(1, 0, 1), other.Materials.Id("stone"));
        Assert.Equal(before, Saved(other));
        other.Entities.Remove(other.Entities.Spawn("key", new(1, 1, 1))!);
        Assert.NotEqual(before, Saved(other)); // it remembers the id it has used
    }

    [Fact]
    public void EntityTypesAreSavedByNameSoTheTableMayChange()
    {
        var w = Floor();
        w.Entities.Spawn("altar", new(3, 1, 3));
        w.Entities.Spawn("coin", new(4, 1, 3));
        byte[] save = Saved(w);

        // Another table: the same names in another order, with other types in between.
        var defs = new EntityDefTable();
        defs.Add(new EntityDef("lamp"));
        defs.Add(new EntityDef("coin") { Carriable = true, Weight = 2 });
        defs.Add(new EntityDef("altar") { BlocksMovement = true });
        var other = new World(MaterialTable.CreateDefault(), defs);
        WorldSerializer.LoadInto(other, new MemoryStream(save));
        Assert.Same(defs["altar"], other.Entities.At(new(3, 1, 3)).Single().Def);
        Assert.Equal(2, other.Entities.At(new(4, 1, 3)).Single().Def.Weight);

        // A table that lacks a type in use refuses the file and keeps everything it had.
        var poor = new World(MaterialTable.CreateDefault(), new EntityDefTable());
        poor.SetSolid(new(1, 1, 1), poor.Materials.Id("stone"));
        poor.EntityDefs.Add(new EntityDef("rock"));
        var rock = poor.Entities.Spawn("rock", new(2, 1, 2))!;
        var error = Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(poor, new MemoryStream(save)));
        Assert.Contains("altar", error.Message);
        Assert.Equal(poor.Materials.Id("stone"), poor.GetSolid(new(1, 1, 1)));
        Assert.True(rock.Alive);
        Assert.Same(rock, poor.Entities.At(new(2, 1, 2)).Single());
    }

    [Theory]
    [InlineData(1)] // cells only
    [InlineData(2)] // thin faces
    [InlineData(3)] // temperature and gas
    [InlineData(4)] // state blocks, but none for entities
    public void WorldFilesFromBeforeEntitiesStillLoadAndBringNoEntities(int version)
    {
        var source = new World(MaterialTable.CreateDefault());
        source.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), source.Materials.Id("stone"));
        source.SetFill(new(4, 1, 4), source.Materials.Id("snow"), 90);
        source.SetFace(new(6, 1, 6), Axis.X, source.Materials.Id("wood"));

        var ms = new MemoryStream();
        if (version == 4)
        {
            // What this build writes for a world without entities is the format as it was before them.
            var saver = new Simulation(source);
            for (int i = 0; i < 30; i++) saver.Step();
            WorldSerializer.Save(source, ms);
        }
        else
        {
            // The older layouts, written by hand.
            using var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true);
            using var bw = new BinaryWriter(gz, Encoding.UTF8);
            bw.Write(0x57443345u);
            bw.Write(version);
            bw.Write(source.Materials.Count);
            for (ushort id = 0; id < source.Materials.Count; id++) bw.Write(source.Materials[id].Name);
            bw.Write(source.Chunks.Count);
            foreach (var (cc, chunk) in source.Chunks)
            {
                bw.Write(cc.X); bw.Write(cc.Y); bw.Write(cc.Z);
                foreach (ushort v in chunk.Solid) bw.Write(v);
                bw.Write(chunk.Shape);
                foreach (ushort v in chunk.FillMat) bw.Write(v);
                bw.Write(chunk.FillAmt);
                if (version < 2) continue;
                foreach (ushort v in chunk.FaceX) bw.Write(v);
                foreach (ushort v in chunk.FaceY) bw.Write(v);
                foreach (ushort v in chunk.FaceZ) bw.Write(v);
            }
            if (version >= 3)
            {
                bw.Write(21); // ambient temperature
                bw.Write(1); // one chunk with temperatures: one warm cell
                bw.Write(0); bw.Write(0); bw.Write(0);
                bw.Write(1);
                bw.Write((ushort)Chunk.Index(2, 1, 2));
                bw.Write((short)(10 * World.TemperatureScale));
                bw.Write(0); // no gas
            }
        }
        ms.Position = 0;

        // The world loaded into has entities and a simulation with an agent holding one.
        var w = Walled();
        var sim = NewSim(w);
        var agent = sim.Spawn("a", new(2, 1, 2));
        var door = Door(w);
        w.Entities.GiveTo(agent, w.Entities.Create("coin"));
        using var light = new LightMap(w);
        int resets = 0;
        w.Entities.Reset += () => resets++;
        WorldSerializer.LoadInto(w, ms);

        Assert.Equal(w.Materials.Id("stone"), w.GetSolid(new(3, 0, 3)));
        Assert.Equal((w.Materials.Id("snow"), (byte)90), w.GetFill(new(4, 1, 4)));
        Assert.Equal(version >= 2 ? w.Materials.Id("wood") : MaterialTable.Air, w.GetFace(new(6, 1, 6), Axis.X));
        if (version == 3)
        {
            Assert.Equal(21, w.AmbientTemperature);
            Assert.Equal(31f, w.GetTemperature(new(2, 1, 2)));
        }
        Assert.Equal(0, w.Entities.Count);
        Assert.False(door.Alive);
        Assert.Null(w.Blockers);
        Assert.Empty(w.Entities.OnFace(new(WallX, 1, DoorZ), Axis.X));
        Assert.Empty(w.Entities.HeldBy(agent));
        Assert.Equal(1, resets);
        Assert.Equal(1, w.Entities.Create("coin").Id);
        // Files older than the agent block leave the agents of the running simulation alone.
        if (version < 4) Assert.Same(agent, sim.Agents.Single());
    }

    // ---- exact continuation ----

    /// <summary>A house wall with a locked door, a key, a chest, coins, snow, and two agents. Empty for loading into.</summary>
    private static Simulation Scene(bool populate)
    {
        if (!populate) return NewSim(new World(MaterialTable.CreateDefault(), Defs()));

        var w = Walled();
        var store = w.Entities;
        var door = Door(w); // 1
        door.Set(StateKeys.Key, "red");
        door.Set(StateKeys.Locked, true);
        store.Spawn("key", new(6, 1, 2))!.Set(StateKeys.Key, "red"); // 2
        store.Spawn("chest", new(15, 1, 8)); // 3
        for (int i = 0; i < 3; i++) store.Spawn("coin", new(5 + i, 1, 12)); // 4, 5, 6
        store.Spawn("stove", new(18, 1, 18)); // 7
        ushort snow = w.Materials.Id("snow");
        for (int x = 2; x <= 6; x++) w.SetFill(new(x, 1, 16), snow, 150);

        var sim = NewSim(w);
        sim.Spawn("a", new(3, 1, 3));
        sim.Spawn("b", new(4, 1, 9)).Initiative = 5;
        return sim;
    }

    /// <summary>The orders of the script, by tick. Refers to everything by id, so it plays on a loaded world too.</summary>
    private static void Act(Simulation sim, int tick)
    {
        var store = sim.World.Entities;
        Agent a = sim.Agents[0], b = sim.Agents[1];
        Entity E(int id) => store.Get(id)!;
        switch (tick)
        {
            case 0:
                sim.Snowfall = 2;
                sim.OrderInteract(a, E(2), VerbNames.Take);
                sim.OrderInteract(b, E(5), VerbNames.Take);
                break;
            case 110: sim.OrderMove(a, new(13, 1, DoorZ)); break; // through the locked door, key in hand
            case 150: sim.OrderInteract(b, E(4), VerbNames.Take); break;
            case 330: sim.OrderInteract(a, E(3), VerbNames.Open); break;
            case 360: sim.OrderShovel(b, new(4, 1, 16)); break;
            case 520: sim.EnterTurnMode(); break; // b first: higher initiative
            case 530: sim.OrderMove(b, new(6, 1, 13)); break;
            case 600: sim.OrderInteract(b, E(6), VerbNames.Take); break;
            case 680: sim.EndTurn(); break;
            case 690: sim.OrderInteract(a, E(7), VerbNames.Toggle); break; // too far for one turn: refused
            case 700: sim.OrderMove(a, new(17, 1, 12)); break;
            case 790: sim.EndTurn(); break;
            case 800: sim.OrderShovel(b, new(5, 1, 16)); break;
            case 900: sim.LeaveTurnMode(); break;
            case 910:
                sim.OrderInteract(a, E(7), VerbNames.Toggle);
                sim.OrderMove(b, new(12, 1, DoorZ));
                break;
            case 1100:
                if (store.HeldBy(b).Count > 0) sim.Drop(b, store.HeldBy(b)[0]);
                sim.OrderInteract(a, E(3), VerbNames.Put, E(2)); // the key goes into the chest
                break;
        }
    }

    private static void Run(Simulation sim, int from, int to)
    {
        for (int tick = from; tick < to; tick++)
        {
            Act(sim, tick);
            sim.Step();
        }
    }

    private static string Agents(Simulation sim) => string.Join("\n", sim.Agents.Select(a =>
        $"{a.Name} {a.Cell} {a.X:R} {a.Y:R} {a.Z:R} {a.Facing:R} ap{a.ActionPoints} goal {a.Goal} moving {a.Moving} " +
        $"shovel {a.ShovelTarget} interact {a.InteractTarget} {a.InteractVerb}"))
        + $"\n{sim.Mode} round {sim.Round} active {sim.ActiveAgent?.Name} order {string.Join(",", sim.TurnOrder.Select(a => a.Name))} tick {sim.Tick}/{sim.ActionTicks}";

    private const int End = 1300;

    [Fact]
    public void TheScriptDoesWhatItIsMeantToShow()
    {
        var sim = Scene(populate: true);
        var store = sim.World.Entities;
        Run(sim, 0, End);
        Assert.True(store.Get(1)!.IsOpen); // the door, unlocked with the key on the way through
        Assert.False(store.Get(1)!.IsLocked);
        Assert.True(store.Get(3)!.IsOpen);
        Assert.True(store.Get(7)!.IsOn);
        Assert.Equal(1, sim.Air.Thermal.SourceCount);
        Assert.Same(store.Get(2), store.ContentsOf(store.Get(3)!).Single()); // the key ended up in the chest
        Assert.Equal(2, store.HeldBy(sim.Agents[1]).Count); // three coins picked up, one dropped again
        Assert.Equal(EntityPlacement.Cells, store.Get(4)!.Placement);
        Assert.True(sim.World.GetFill(new(4, 1, 16)).Amt < 150);
        Assert.Equal(new Int3(12, 1, DoorZ), sim.Agents[1].Cell);
    }

    public static IEnumerable<object[]> SavePoints()
    {
        // Named moments, then a sweep so that every kind of half-done thing is cut somewhere.
        foreach (int n in new[] { 1, 20, 112, 128, 135, 345, 366, 400, 521, 535, 560, 610, 685, 720, 795, 830, 905, 930, 1101, 1110 })
            yield return new object[] { n };
        for (int n = 47; n < End; n += 97) yield return new object[] { n };
    }

    [Theory]
    [MemberData(nameof(SavePoints))]
    public void LoadingASaveContinuesExactlyWithAgentsDoorsAndOrdersUnderWay(int before)
    {
        var straight = Scene(populate: true);
        Run(straight, 0, End);

        var first = Scene(populate: true);
        Run(first, 0, before);
        byte[] save = Saved(first.World);
        var resumed = Scene(populate: false);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(save));
        resumed.Snowfall = 2; // settings are the game's to restore
        Assert.Equal(Agents(first), Agents(resumed));
        Assert.Equal(save, Saved(resumed.World));
        Run(resumed, before, End);

        Assert.Equal(Agents(straight), Agents(resumed));
        Assert.Equal(Describe(straight.World), Describe(resumed.World));
        Assert.Equal(straight.Air.Thermal.SourceCount, resumed.Air.Thermal.SourceCount);
        // Cell for cell and block for block: terrain, snow, temperature, entities, agents, turn state.
        Assert.Equal(Saved(straight.World), Saved(resumed.World));
    }

    [Fact]
    public void SavesCaughtMidWalkAndMidInteractionReallyAreMidWay()
    {
        var sim = Scene(populate: true);
        Run(sim, 0, 128);
        var a = sim.Agents[0];
        Assert.True(a.Moving); // on the way to the door
        Assert.NotEqual(a.Cell.X + 0.5, a.X, 3);

        Run(sim, 128, 345);
        Assert.NotNull(a.InteractTarget); // ordered to open the chest

        Run(sim, 345, 560);
        Assert.Equal(TimeMode.TurnBased, sim.Mode);
        Assert.True(sim.Agents[1].Moving); // b's turn, walking

        // A simulation attached after the load picks the block up just the same.
        byte[] save = Saved(sim.World);
        var world = new World(MaterialTable.CreateDefault(), Defs());
        WorldSerializer.LoadInto(world, new MemoryStream(save));
        Assert.Equal(save, Saved(world));
        var late = NewSim(world);
        Assert.Equal(Agents(sim), Agents(late));
        Assert.Equal(TimeMode.TurnBased, late.Mode);
        Assert.Same(late.Agents[1], late.ActiveAgent);
    }

    [Fact]
    public void LoadingReportsTheModeItBringsAndThatAgentsWereReplaced()
    {
        var first = Scene(populate: true);
        Run(first, 0, 560);
        var resumed = Scene(populate: false);
        var log = new List<string>();
        resumed.ModeChanged += m => log.Add($"mode {m}");
        resumed.AgentsRestored += () => log.Add($"agents {resumed.Agents.Count}");
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(Saved(first.World)));
        Assert.Equal(new[] { "mode TurnBased", "agents 2" }, log);
    }
}
