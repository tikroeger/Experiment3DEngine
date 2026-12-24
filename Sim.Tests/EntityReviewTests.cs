using Sim;
using Xunit.Abstractions;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>Cases found in review of the entity layer: damaged saves, orders for things that are gone, containers, reach, handlers.</summary>
public class EntityReviewTests(ITestOutputHelper output)
{
    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    private static World Load(byte[] bytes, World? into = null)
    {
        into ??= new World(MaterialTable.CreateDefault(), Defs());
        WorldSerializer.LoadInto(into, new MemoryStream(bytes));
        return into;
    }

    /// <summary>A valid file whose state block <paramref name="key"/> holds exactly what the callback writes.</summary>
    private static byte[] FileWithBlock(string key, Action<BinaryWriter> write)
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), w.Materials.Id("stone"));
        w.AttachState(key, write, _ => { });
        return Saved(w);
    }

    // ---- damaged blocks ----

    [Fact]
    public void CorruptEntityBlockWithAContainmentCycleIsRefused()
    {
        byte[] file = FileWithBlock("entities", b =>
        {
            b.Write(3); b.Write(1); b.Write("bag"); b.Write(2);
            for (int id = 1; id <= 2; id++)
            {
                b.Write(id); b.Write(0); b.Write((byte)EntityPlacement.Contained);
                b.Write(0); b.Write(0); b.Write(0); b.Write((byte)0); b.Write((byte)0); b.Write((byte)0);
                b.Write(3 - id); // each inside the other
                b.Write(0);
            }
        });
        World? w = null;
        var error = Record.Exception(() => w = Load(file));
        if (error == null)
        {
            var hang = new Thread(() => w!.Entities.Outermost(w.Entities.Get(1)!)) { IsBackground = true };
            hang.Start();
            output.WriteLine($"accepted; Outermost returned within 2 s: {hang.Join(2000)}");
        }
        Assert.IsType<InvalidDataException>(error);
    }

    [Theory]
    [InlineData("truncated")]
    [InlineData("version")]
    public void CorruptAgentBlockIsRefusedWithTheWorldLeftIntact(string how)
    {
        byte[] file = FileWithBlock("simulation.agents", b => b.Write(how == "version" ? 99 : 1));
        var w = Walled();
        var sim = NewSim(w);
        sim.Spawn("a", new(3, 1, 3));
        Door(w);
        string before = Describe(w);
        Assert.ThrowsAny<Exception>(() => Load(file, w));
        Assert.Equal(before, Describe(w));
        Assert.True(w.IsFullSolid(new(20, 0, 20)), "terrain was replaced");
    }

    /// <summary>The same for a block that main already had, to see whether this is new.</summary>
    [Fact]
    public void ForComparisonCorruptSimulationBlockOfMain()
    {
        byte[] file = FileWithBlock("simulation", b => b.Write(1));
        var w = Walled();
        NewSim(w);
        Assert.ThrowsAny<Exception>(() => Load(file, w));
        Assert.True(w.IsFullSolid(new(20, 0, 20)), "terrain was replaced");
    }

    [Theory]
    [InlineData("next")]
    [InlineData("turn")]
    public void AgentBlockWithIndexesOutOfRangeIsRefused(string how)
    {
        var w = Floor();
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(3, 1, 3));
        if (how == "turn") sim.EnterTurnMode();
        else Assert.True(sim.OrderMove(a, new(9, 1, 3)));
        if (how == "turn") typeof(Simulation).GetField("_turnIndex", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(sim, -1);
        else a.Next = 99;
        byte[] file = Saved(w);
        var error = Record.Exception(() =>
        {
            var loaded = NewSim(Load(file));
            var later = Record.Exception(() => { _ = loaded.ActiveAgent; loaded.Step(); });
            output.WriteLine($"accepted; first use afterwards: {later?.GetType().Name}");
        });
        Assert.IsType<InvalidDataException>(error);
    }

    // ---- save continuation ----

    [Fact]
    public void ASaveContinuesExactlyWhenTheItemOfAnOrderIsGone()
    {
        Simulation Make()
        {
            var w = Floor();
            var sim = NewSim(w);
            var a = sim.Spawn("a", new(3, 1, 3));
            var altar = w.Entities.Spawn("altar", new(9, 1, 3))!; // 1
            var coin = w.Entities.Create("coin"); // 2
            w.Entities.GiveTo(a, coin);
            Assert.True(sim.OrderInteract(a, altar, "pray", coin));
            for (int i = 0; i < 10; i++) sim.Step();
            w.Entities.Remove(coin); // burnt, stolen, eaten
            return sim;
        }
        int straightDone = 0, resumedDone = 0;
        var straight = Make();
        straight.Interacted += (_, _, _) => straightDone++;
        var resumed = NewSim(Load(Saved(Make().World)));
        resumed.Interacted += (_, _, _) => resumedDone++;
        for (int i = 0; i < 400; i++) { straight.Step(); resumed.Step(); }
        output.WriteLine($"interactions carried out: straight {straightDone}, after save and load {resumedDone}");
        Assert.Equal(straightDone, resumedDone);
    }

    [Fact]
    public void ASaveContinuesExactlyWhenTheTargetOfAnOrderIsGone()
    {
        // In turn mode the material clock runs only while somebody acts.
        Simulation Make()
        {
            var w = Floor();
            var sim = NewSim(w);
            var a = sim.Spawn("a", new(3, 1, 3));
            var altar = w.Entities.Spawn("altar", new(4, 1, 3))!;
            sim.EnterTurnMode();
            Assert.True(sim.OrderInteract(a, altar, "pray"));
            for (int i = 0; i < 10; i++) sim.Step();
            w.Entities.Remove(altar);
            return sim;
        }
        var straight = Make();
        var resumed = NewSim(Load(Saved(Make().World)));
        for (int i = 0; i < 60; i++) { straight.Step(); resumed.Step(); }
        output.WriteLine($"action ticks: straight {straight.ActionTicks}, after save and load {resumed.ActionTicks}");
        Assert.Equal(Saved(straight.World), Saved(resumed.World));
    }

    [Fact]
    public void LoadingIntoARunningSimulationBringsTheNamesOfTheFile()
    {
        var w = Floor();
        NewSim(w).Spawn("Alice", new(3, 1, 3));
        byte[] file = Saved(w);
        var other = Floor();
        var sim = NewSim(other);
        sim.Spawn("Bob", new(5, 1, 5));
        Load(file, other);
        Assert.Equal("Alice", sim.Agents[0].Name);
    }

    [Fact]
    public void TwoWarmThingsInOneCellKeepWarmingWhenOneIsTaken()
    {
        var defs = Defs();
        defs.Add(new EntityDef("candle") { Carriable = true, HeatSource = 60, Weight = 0.1 });
        var w = new World(MaterialTable.CreateDefault(), defs);
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), w.Materials.Id("stone"));
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(3, 1, 3));
        var one = w.Entities.Spawn("candle", new(4, 1, 3))!;
        w.Entities.Spawn("candle", new(4, 1, 3));
        Assert.True(w.Entities.GiveTo(a, one));
        int straight = sim.Air.Thermal.SourceCount;
        var world = new World(MaterialTable.CreateDefault(), defs);
        WorldSerializer.LoadInto(world, new MemoryStream(Saved(w)));
        int late = NewSim(world).Air.Thermal.SourceCount;
        output.WriteLine($"heat sources: straight {straight}, simulation attached after a load {late}");
        Assert.Equal(1, straight);
    }

    // ---- containers ----

    [Fact]
    public void NothingComesOutOfALockedChestThroughABagInIt()
    {
        var w = Floor();
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(3, 1, 3));
        var chest = w.Entities.Spawn("chest", new(4, 1, 3))!;
        var bag = w.Entities.Create("bag");
        var coin = w.Entities.Create("coin");
        var mine = w.Entities.Create("coin");
        w.Entities.PutInto(bag, coin);
        w.Entities.PutInto(chest, bag);
        w.Entities.GiveTo(a, mine);
        chest.Set(StateKeys.Locked, true);
        Assert.Equal(InteractResult.Refused, sim.Interact(a, bag, VerbNames.Take)); // the bag itself is safe
        var put = sim.Interact(a, bag, VerbNames.Put, mine);
        var take = sim.Interact(a, coin, VerbNames.Take);
        output.WriteLine($"put into the bag in the locked chest: {put}; take the coin out of it: {take}");
        Assert.Equal(InteractResult.Refused, take);
        Assert.Equal(InteractResult.Refused, put);
    }

    [Fact]
    public void SomethingCanMoveFromABagInAContainerToTheContainerItself()
    {
        var defs = Defs();
        defs.Add(new EntityDef("sack") { Carriable = true, Weight = 0, Slots = 3 });
        var w = new World(MaterialTable.CreateDefault(), defs);
        var chest = w.Entities.Create("chest"); // capacity 40
        var sack = w.Entities.Create("sack");
        var anvil = w.Entities.Create("anvil"); // 25
        Assert.True(w.Entities.PutInto(sack, anvil));
        Assert.True(w.Entities.PutInto(chest, sack));
        Assert.True(w.Entities.PutInto(chest, anvil), "refused although the total does not change");
    }

    [Fact]
    public void ContentsAddedWhileAContainerIsRemovedDoNotDangle()
    {
        var w = Floor();
        var store = w.Entities;
        var bag = store.Spawn("bag", new(4, 1, 4))!;
        store.PutInto(bag, store.Create("coin"));
        store.Removed += e =>
        {
            if (e.Def.Name == "coin") store.PutInto(bag, store.Create("key")); // what is left of it
        };
        store.Remove(bag);
        Assert.Null(Record.Exception(() => Load(Saved(w))));
    }

    // ---- bodies and doors ----

    [Fact]
    public void DroppingABulkyThingDoesNotTrapItsCarrier()
    {
        var defs = Defs();
        defs.Add(new EntityDef("crate") { Carriable = true, BlocksMovement = true, Weight = 5, Verbs = new VerbDef[] { new(VerbNames.Take) } });
        var w = new World(MaterialTable.CreateDefault(), defs);
        w.SetSolidBox(new(0, 0, 0), new(23, 0, 23), w.Materials.Id("stone"));
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(3, 1, 3));
        var crate = w.Entities.Create("crate");
        w.Entities.GiveTo(a, crate);
        if (!sim.Drop(a, crate)) return; // refusing would be fine
        bool move = sim.OrderMove(a, new(8, 1, 3));
        var take = sim.Interact(a, crate, VerbNames.Take);
        output.WriteLine($"dropped; can walk away: {move}; can pick it up again: {take}");
        Assert.True(move || take == InteractResult.Done);
    }

    [Theory]
    [InlineData("door")]
    [InlineData("window")]
    public void SnowIsNotShovelledThroughAClosedDoorOrAWindow(string kind)
    {
        var w = Walled();
        var door = w.Entities.SpawnOnFace(kind, new(WallX, 1, DoorZ), Axis.X)!;
        door.Set(StateKeys.Locked, true);
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(WallX - 1, 1, DoorZ));
        var target = new Int3(WallX, 1, DoorZ);
        w.SetFill(target, w.Materials.Id("snow"), 60);
        sim.Materials.WakeAll();
        bool ordered = sim.OrderShovel(a, target);
        Settle(sim);
        output.WriteLine($"ordered {ordered}, snow left {w.GetFill(target).Amt}, agent at {a.Cell}, door open {door.IsOpen}");
        Assert.True(w.GetFill(target).Amt > 0);
    }

    [Fact]
    public void AThrownScoopDoesNotPassAClosedDoor()
    {
        var w = Walled();
        var door = Door(w);
        door.Set(StateKeys.Locked, true);
        var sim = NewSim(w);
        // Digging at (9,1,5), in front of the door, standing south of it: sideways is through the door.
        var target = new Int3(WallX - 1, 1, DoorZ);
        var a = sim.Spawn("a", new(WallX - 1, 1, DoorZ - 1));
        w.SetFill(target, w.Materials.Id("snow"), 200);
        for (int i = 0; i < 200; i++) sim.Step();
        int Beyond()
        {
            int sum = 0;
            for (int x = WallX; x < Size; x++) for (int z = 0; z < Size; z++) for (int y = 1; y < 5; y++) sum += w.GetFill(new(x, y, z)).Amt;
            return sum;
        }
        int before = Beyond();
        sim.OrderShovel(a, target);
        Settle(sim);
        output.WriteLine($"snow behind the locked door: {before} before, {Beyond()} after");
        Assert.Equal(before, Beyond());
    }

    [Fact]
    public void ACurtainThatCostsNothingIsStillOpenedWhenWalkedThrough()
    {
        var defs = Defs();
        defs.Add(new EntityDef("curtain") { FaceMounted = true, Size = new(5, 2, 1), BlocksMovement = true, BlocksSight = true, Openable = true, PassableWhenOpen = true, PassCost = 0 });
        var w = new World(MaterialTable.CreateDefault(), defs);
        w.SetSolidBox(new(0, 0, 0), new(23, 0, 23), w.Materials.Id("stone"));
        var curtain = w.Entities.SpawnOnFace("curtain", new(10, 1, 3), Axis.X)!; // z 3..7
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(9, 1, 4));
        Assert.True(sim.OrderMove(a, new(10, 1, 5)));
        Settle(sim);
        Assert.Equal(new Int3(10, 1, 5), a.Cell);
        Assert.True(curtain.IsOpen, "walked through the closed curtain");
    }

    [Fact]
    public void ReachDoesNotGoThroughACeiling()
    {
        var w = Floor();
        ushort wood = w.Materials.Id("wood"), brick = w.Materials.Id("brick");
        // A storey two cells high: the floor above is the low Y face of y = 3.
        for (int x = 0; x < 6; x++) for (int z = 0; z < 6; z++) w.SetFace(new(x, 3, z), Axis.Y, wood);
        w.SetFace(new(3, 2, 3), Axis.X, brick);
        var sw = w.Entities.SpawnOnFace("switch", new(3, 2, 3), Axis.X, FaceSide.Positive)!;
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(3, 3, 3));
        Assert.True(Nav.IsStandable(w, a.Cell));
        Assert.Equal(InteractResult.OutOfReach, sim.Interact(a, sw, VerbNames.Toggle));
    }

    // ---- handlers ----

    [Fact]
    public void AHandlerMayTeleportTheAgentThatOpensADoor()
    {
        var w = Walled();
        Door(w);
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(WallX - 1, 1, DoorZ));
        a.Speed = 100; // arrives within the tick
        w.Entities.StateChanged += (_, key) => { if (key == StateKeys.Open) sim.Teleport(a, new(2, 1, 2)); };
        Assert.True(sim.OrderMove(a, new(WallX, 1, DoorZ)));
        Assert.Null(Record.Exception(() => { for (int i = 0; i < 60; i++) sim.Step(); }));
        Assert.Equal(new Int3(2, 1, 2), a.Cell);
    }

    [Fact]
    public void AHandlerMayTeleportTheAgentThatOpensADoorAtNormalSpeed()
    {
        var w = Walled();
        Door(w);
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(WallX - 1, 1, DoorZ));
        w.Entities.StateChanged += (_, key) => { if (key == StateKeys.Open) sim.Teleport(a, new(2, 1, 2)); };
        Assert.True(sim.OrderMove(a, new(WallX, 1, DoorZ)));
        Assert.Null(Record.Exception(() => { for (int i = 0; i < 60; i++) sim.Step(); }));
        output.WriteLine($"cell {a.Cell}, at {a.X:0.###} {a.Y:0.###} {a.Z:0.###}");
        Assert.Equal((2.5, 2.5), (a.X, a.Z));
    }

    [Theory]
    [InlineData("verb")]
    [InlineData("walk")]
    public void AHandlerMaySpawnAnAgent(string how)
    {
        var w = Walled();
        var door = Door(w);
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(3, 1, DoorZ));
        w.Entities.StateChanged += (_, _) => { if (sim.Agents.Count == 1) sim.Spawn("guard", new(13, 1, DoorZ)); };
        if (how == "verb") Assert.True(sim.OrderInteract(a, door, VerbNames.Open));
        else Assert.True(sim.OrderMove(a, new(12, 1, DoorZ)));
        Assert.Null(Record.Exception(() => Settle(sim)));
    }

    [Fact]
    public void AVerbThatEndsTheTurnIsNotChargedToTheNextRound()
    {
        var w = Floor();
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(3, 1, 3));
        var altar = w.Entities.Spawn("altar", new(4, 1, 3))!;
        sim.Verbs.Register("pray", (s, _, _, _) => { s.EndTurn(); return true; });
        sim.EnterTurnMode();
        Assert.Equal(InteractResult.Done, sim.Interact(a, altar, "pray"));
        Assert.Equal((2, a.MaxActionPoints), (sim.Round, a.ActionPoints));
    }

    [Fact]
    public void AnOrderForSomethingHeldThatCannotBePaidForIsRefused()
    {
        var defs = Defs();
        defs.Add(new EntityDef("flask") { Carriable = true, Verbs = new VerbDef[] { new("drink", 0.5, 4) } });
        var w = new World(MaterialTable.CreateDefault(), defs);
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), w.Materials.Id("stone"));
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(3, 1, 3));
        a.MaxActionPoints = 2;
        var flask = w.Entities.Create("flask");
        w.Entities.GiveTo(a, flask);
        sim.EnterTurnMode();
        Assert.False(sim.OrderInteract(a, flask, "drink"));
    }

    // ---- more of the same ----

    [Fact]
    public void AGateLockedDuringADiagonalStepTurnsTheAgentBack()
    {
        var defs = Defs();
        defs.Add(new EntityDef("gate") { FaceMounted = true, Size = new(5, 2, 1), BlocksMovement = true, BlocksSight = true, Openable = true, PassableWhenOpen = true });
        var w = new World(MaterialTable.CreateDefault(), defs);
        w.SetSolidBox(new(0, 0, 0), new(23, 0, 23), w.Materials.Id("stone"));
        var gate = w.Entities.SpawnOnFace("gate", new(10, 1, 3), Axis.X)!;
        gate.Set(StateKeys.Open, true);
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(9, 1, 4));
        Assert.True(sim.OrderMove(a, new(10, 1, 5)));
        for (int i = 0; i < 3; i++) sim.Step();
        Assert.Equal(new Int3(9, 1, 4), a.Cell);
        gate.Set(StateKeys.Open, false);
        gate.Set(StateKeys.Locked, true);
        Settle(sim);
        Assert.Equal(9, a.Cell.X);
    }

    [Theory]
    [InlineData("water")]
    [InlineData("snow")]
    public void FillDoesNotPassAClosedDoor(string material)
    {
        var w = Walled();
        Door(w);
        var sim = NewSim(w);
        for (int y = 1; y <= 2; y++) w.SetFill(new(WallX - 1, y, DoorZ), w.Materials.Id(material), 255);
        for (int i = 0; i < 300; i++) sim.Step();
        int beyond = 0;
        for (int x = WallX; x < Size; x++) for (int z = 0; z < Size; z++) beyond += w.GetFill(new(x, 1, z)).Amt;
        Assert.Equal(0, beyond);
    }

    /// <summary>
    /// Every event the simulation and the entities raise, each with a handler that spawns an
    /// agent the first time it fires, through walking, a door, taking, dropping, shovelling
    /// and a round of turns.
    /// </summary>
    [Theory]
    [InlineData("StateChanged")]
    [InlineData("BlockingChanged")]
    [InlineData("Moved")]
    [InlineData("Added")]
    [InlineData("Removed")]
    [InlineData("Interacted")]
    [InlineData("Scooped")]
    [InlineData("ModeChanged")]
    [InlineData("RoundStarted")]
    [InlineData("TurnStarted")]
    [InlineData("TurnEnded")]
    public void AHandlerOfAnyEventMaySpawnAnAgent(string which)
    {
        var w = Walled();
        var door = Door(w);
        var coin = w.Entities.Spawn("coin", new(4, 1, 8))!;
        w.SetFill(new(6, 1, 9), w.Materials.Id("snow"), 100);
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(3, 1, DoorZ));
        var b = sim.Spawn("b", new(5, 1, 8));
        int fired = 0, next = 14;
        void Spawn()
        {
            fired++;
            if (fired <= 3) sim.Spawn("extra" + fired, new(next++, 1, 15));
        }
        switch (which)
        {
            case "StateChanged": w.Entities.StateChanged += (_, _) => Spawn(); break;
            case "BlockingChanged": w.Entities.BlockingChanged += _ => Spawn(); break;
            case "Moved": w.Entities.Moved += _ => Spawn(); break;
            case "Added": w.Entities.Added += _ => Spawn(); break;
            case "Removed": w.Entities.Removed += _ => Spawn(); break;
            case "Interacted": sim.Interacted += (_, _, _) => Spawn(); break;
            case "Scooped": sim.Scooped += (_, _) => Spawn(); break;
            case "ModeChanged": sim.ModeChanged += _ => Spawn(); break;
            case "RoundStarted": sim.RoundStarted += _ => Spawn(); break;
            case "TurnStarted": sim.TurnStarted += _ => Spawn(); break;
            case "TurnEnded": sim.TurnEnded += _ => Spawn(); break;
        }

        var ex = Record.Exception(() =>
        {
            // In real time: both at once, one through the door, one picking up and shovelling.
            Assert.True(sim.OrderMove(a, new(12, 1, DoorZ)));
            Assert.True(sim.OrderInteract(b, coin, VerbNames.Take));
            Settle(sim);
            Assert.True(sim.OrderInteract(a, door, VerbNames.Close));
            Assert.True(sim.OrderShovel(b, new(6, 1, 9)));
            Settle(sim);
            sim.Drop(b, coin);
            w.Entities.Spawn("coin", new(7, 1, 12));
            w.Entities.Remove(coin);

            // By turns: everybody, the newcomers included, gets a turn; then back, in mid-step.
            sim.EnterTurnMode();
            for (int turn = 0; turn < 12; turn++)
            {
                var active = sim.ActiveAgent!;
                if (active == a) sim.OrderInteract(a, door, VerbNames.Open);
                else sim.OrderMove(active, new(active.Cell.X, 1, active.Cell.Z + 1));
                Settle(sim);
                sim.EndTurn();
            }
            sim.OrderMove(sim.ActiveAgent!, new(sim.ActiveAgent!.Cell.X, 1, sim.ActiveAgent.Cell.Z + 2));
            sim.Step();
            sim.LeaveTurnMode();
            sim.OrderMove(a, new(3, 1, DoorZ));
            for (int i = 0; i < 5; i++) sim.Step();
            sim.EnterTurnMode(); // with agents in the middle of a step
            Settle(sim);
        });
        Assert.Null(ex);
        Assert.True(fired > 0, "the event never fired");
        Assert.Equal(2 + Math.Min(fired, 3), sim.Agents.Count);
    }

    /// <summary>Main raised one event inside the agent loop already.</summary>
    [Fact]
    public void ForComparisonSpawningFromScoopedAsOnMain()
    {
        var w = Floor();
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(3, 1, 3));
        w.SetFill(new(4, 1, 3), w.Materials.Id("snow"), 100);
        sim.Scooped += (_, _) => sim.Spawn("b", new(9, 1, 9));
        Assert.True(sim.OrderShovel(a, new(4, 1, 3)));
        Assert.Null(Record.Exception(() => Settle(sim)));
    }
}

/// <summary>More cases from review, written here rather than taken over.</summary>
public class EntityReviewMoreTests
{
    private static long Fill(World w, ushort mat)
    {
        long sum = 0;
        foreach (var chunk in w.Chunks.Values)
            for (int i = 0; i < Chunk.Volume; i++)
                if (chunk.FillMat[i] == mat) sum += chunk.FillAmt[i];
        return sum;
    }

    /// <summary>
    /// A room two cells high (y 1 and 2) over x, z 2..8, with the given ceiling at y = 3.
    /// With <paramref name="porch"/> the ceiling is only over the shoveller and the dig (x 4..5, z 5).
    /// </summary>
    private static World Room(string ceiling, bool porch = false)
    {
        var w = Floor();
        ushort stone = w.Materials.Id("stone"), wood = w.Materials.Id("wood");
        for (int x = 2; x <= 8; x++)
        for (int z = 2; z <= 8; z++)
        {
            if (porch && (z != 5 || x < 4 || x > 5)) continue;
            if (ceiling == "slab") w.SetSolid(new(x, 3, z), stone, CellShape.Slab);
            else if (ceiling == "floor") w.SetFace(new(x, 3, z), Axis.Y, wood);
            else if (ceiling == "block") w.SetSolid(new(x, 3, z), stone);
        }
        return w;
    }

    [Theory]
    [InlineData("slab")]
    [InlineData("floor")]
    [InlineData("block")]
    [InlineData("sky")]
    [InlineData("slab", true)]
    [InlineData("floor", true)]
    [InlineData("block", true)]
    public void SnowShovelledIndoorsStaysUnderTheCeiling(string ceiling, bool porch = false)
    {
        var w = Room(ceiling, porch);
        ushort snow = w.Materials.Id("snow");
        var target = new Int3(5, 1, 5);
        w.SetFill(target, snow, 255);
        // Banks beside it, so that scoops are heaved up as high as they will go.
        w.SetFill(new(5, 1, 4), snow, 255);
        w.SetFill(new(5, 1, 6), snow, 255);
        w.SetFill(new(5, 2, 4), snow, 200);
        w.SetFill(new(5, 2, 6), snow, 200);
        var sim = NewSim(w);
        sim.Materials.Bounds = (0, 0, Size - 1, Size - 1);
        var a = sim.Spawn("a", new(4, 1, 5));
        long before = Fill(w, snow);
        int scoops = 0;
        sim.Scooped += (_, _) => scoops++;

        Assert.True(sim.OrderShovel(a, target));
        for (int i = 0; i < 3000 && sim.ActionInProgress; i++)
        {
            sim.Step();
            Assert.Equal(before, Fill(w, snow)); // every scoop lands somewhere, whole
        }
        Assert.True(scoops > 0);

        long above = 0;
        for (int x = 0; x < Size; x++)
        for (int z = 0; z < Size; z++)
        for (int y = 3; y <= 6; y++)
        {
            var (mat, amt) = w.GetFill(new(x, y, z));
            if (mat == snow) above += amt;
        }
        if (ceiling == "sky") return; // nothing to stay under; see the next test
        // Under a ceiling nothing gets above it — not even beside it, where the sky is open
        // (the porch): a scoop does not arc over the roof its thrower stands under.
        Assert.Equal(0, above);
    }

    /// <summary>
    /// Banks two cells high and full on every side a short throw reaches: the only way to be
    /// rid of a scoop is onto their tops, two above the dig. Under the open sky that is where
    /// it goes; under a ceiling at that height there is nowhere, and nothing moves.
    /// </summary>
    [Theory]
    [InlineData("sky", false)]
    [InlineData("slab", false)]
    [InlineData("floor", false)]
    [InlineData("block", false)]
    [InlineData("slab", true)]
    [InlineData("floor", true)]
    [InlineData("block", true)]
    public void AScoopIsHeavedTwoAboveTheDigOnlyUnderTheOpenSky(string ceiling, bool porch)
    {
        var w = Room(ceiling, porch);
        ushort snow = w.Materials.Id("snow");
        var target = new Int3(5, 1, 5);
        w.SetFill(target, snow, 255);
        foreach (var (x, z) in new[] { (5, 4), (5, 6), (6, 5) })
        for (int y = 1; y <= 2; y++)
            w.SetFill(new(x, y, z), snow, 255);
        var sim = NewSim(w);
        sim.Materials.Bounds = (0, 0, Size - 1, Size - 1);
        var a = sim.Spawn("a", new(4, 1, 5));
        a.ThrowReach = 1;
        a.ShovelSeconds = 0; // at once, before the banks have had time to slump
        long before = Fill(w, snow);

        Assert.True(sim.OrderShovel(a, target));
        sim.Step();

        Assert.Equal(before, Fill(w, snow));
        if (ceiling == "sky") Assert.True(w.GetFill(target).Amt < 255); // the first scoop went up and over
        else
        {
            Assert.Equal(255, w.GetFill(target).Amt);
            Assert.False(sim.ActionInProgress); // given up: nowhere to put it
            for (int x = 0; x < Size; x++)
            for (int z = 0; z < Size; z++)
            for (int y = 3; y <= 6; y++)
                Assert.Equal(0, w.GetFill(new(x, y, z)).Amt);
        }
    }

    [Fact]
    public void WaterHeldByADoorPoursThroughWhenItOpensAndNoneIsLost()
    {
        var w = Walled();
        var door = Door(w);
        ushort water = w.Materials.Id("water"), stone = w.Materials.Id("stone");
        // A basin against the door, so the water has nowhere else to go.
        for (int y = 1; y <= 2; y++)
        {
            w.SetSolid(new(WallX - 1, y, DoorZ - 1), stone);
            w.SetSolid(new(WallX - 1, y, DoorZ + 1), stone);
            w.SetSolid(new(WallX - 2, y, DoorZ), stone);
            // And a walled yard beyond the door, so that none runs off the edge of the world.
            for (int z = 2; z <= 8; z++) w.SetSolid(new(WallX + 4, y, z), stone);
            for (int x = WallX; x <= WallX + 4; x++)
            {
                w.SetSolid(new(x, y, 2), stone);
                w.SetSolid(new(x, y, 8), stone);
            }
        }
        var sim = NewSim(w);
        sim.Materials.Bounds = (0, 0, Size - 1, Size - 1);
        sim.ThawColumns = 0; // no weather drying it up meanwhile
        w.SetFill(new(WallX - 1, 1, DoorZ), water, 255);
        w.SetFill(new(WallX - 1, 2, DoorZ), water, 255);
        long total = Fill(w, water);

        long Beyond()
        {
            long sum = 0;
            for (int x = WallX; x < Size; x++)
            for (int z = 0; z < Size; z++) sum += w.GetFill(new(x, 1, z)).Amt;
            return sum;
        }
        for (int i = 0; i < 600; i++) sim.Step();
        Assert.Equal(0, Beyond());
        Assert.Equal(total, Fill(w, water));
        Assert.Equal(0, sim.Materials.AwakeCount); // at rest behind the door

        door.Set(StateKeys.Open, true);
        Assert.True(sim.Materials.AwakeCount > 0, "opening the door should wake the water behind it");
        for (int i = 0; i < 600; i++)
        {
            sim.Step();
            Assert.Equal(total, Fill(w, water));
        }
        Assert.True(Beyond() > total / 2, $"only {Beyond()} of {total} came through");
    }

    [Fact]
    public void SeveralEmittersOfOneGasInACellAddUpAndStopOneByOne()
    {
        var defs = Defs();
        defs.Add(new EntityDef("censer") { Carriable = true, EmitsGas = "smoke", GasPerStep = 30, HeatSource = 40 });
        defs.Add(new EntityDef("brazier") { Carriable = true, HeatSource = 90 });
        var w = new World(MaterialTable.CreateDefault(), defs);
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), w.Materials.Id("stone"));
        var sim = NewSim(w);
        var cell = new Int3(4, 1, 4);
        var one = w.Entities.Spawn("censer", cell)!;
        var two = w.Entities.Spawn("censer", cell)!;
        var hot = w.Entities.Spawn("brazier", cell)!;
        Assert.Equal((1, 1), (sim.Air.Thermal.SourceCount, sim.Air.Gas.EmitterCount));

        int Target()
        {
            for (int i = 0; i < 3 * Simulation.MaterialInterval; i++) sim.Step();
            return (int)Math.Round(w.GetTemperature(cell));
        }
        Assert.Equal(90, Target()); // the hottest counts
        w.Entities.Remove(hot);
        Assert.Equal((1, 1), (sim.Air.Thermal.SourceCount, sim.Air.Gas.EmitterCount));
        for (int i = 0; i < 200 * Simulation.MaterialInterval; i++) sim.Step();
        Assert.InRange(w.GetTemperature(cell), 39.5, 40.5); // down to the censers'
        w.Entities.Remove(one);
        Assert.Equal((1, 1), (sim.Air.Thermal.SourceCount, sim.Air.Gas.EmitterCount));
        w.Entities.Remove(two);
        Assert.Equal((0, 0), (sim.Air.Thermal.SourceCount, sim.Air.Gas.EmitterCount));
    }

    [Fact]
    public void WhatGoesIntoABagCountsAgainstEveryContainerAroundIt()
    {
        var defs = Defs();
        defs.Add(new EntityDef("sack") { Carriable = true, Weight = 0, Slots = 3 });
        var w = new World(MaterialTable.CreateDefault(), defs);
        var chest = w.Entities.Create("chest"); // holds 40
        var sack = w.Entities.Create("sack");
        Assert.True(w.Entities.PutInto(chest, sack));
        Assert.True(w.Entities.PutInto(sack, w.Entities.Create("anvil"))); // 25
        Assert.False(w.Entities.PutInto(sack, w.Entities.Create("anvil"))); // 50 in the chest
        Assert.True(w.Entities.PutInto(sack, w.Entities.Create("coin")));
        Assert.Equal(26, w.Entities.ContentWeight(chest));
    }

    [Fact]
    public void ABulkyThingIsDroppedBesideTheAgentOrNotAtAll()
    {
        var defs = Defs();
        defs.Add(new EntityDef("crate") { Carriable = true, BlocksMovement = true, Weight = 5, Verbs = new VerbDef[] { new(VerbNames.Take) } });
        var w = new World(MaterialTable.CreateDefault(), defs);
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), w.Materials.Id("stone"));
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(3, 1, 3));
        var other = sim.Spawn("b", new(4, 1, 3)); // in the way to the east
        var crate = w.Entities.Create("crate");
        w.Entities.GiveTo(a, crate);
        Assert.True(sim.Drop(a, crate));
        Assert.Equal(new Int3(2, 1, 3), crate.Cell); // west, the next in order
        Assert.True(sim.OrderMove(a, new(3, 1, 6)));
        Assert.Equal(InteractResult.Done, sim.Interact(a, crate, VerbNames.Take));

        // Walled in on all four sides: refused, and still in hand.
        ushort brick = w.Materials.Id("brick");
        var pit = sim.Spawn("c", new(7, 1, 7));
        w.Entities.GiveTo(pit, w.Entities.Create("crate"));
        for (int y = 1; y <= 2; y++)
        {
            w.SetFace(new(7, y, 7), Axis.X, brick);
            w.SetFace(new(8, y, 7), Axis.X, brick);
            w.SetFace(new(7, y, 7), Axis.Z, brick);
            w.SetFace(new(7, y, 8), Axis.Z, brick);
        }
        var held = w.Entities.HeldBy(pit)[0];
        Assert.False(sim.Drop(pit, held));
        Assert.Equal(EntityPlacement.Held, held.Placement);
        Assert.NotNull(other);
    }
}
