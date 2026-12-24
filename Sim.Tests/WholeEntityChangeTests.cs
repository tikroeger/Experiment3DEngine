using Sim;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>
/// Whatever is done to entities is done completely before anybody hears of it: a handler of any
/// event about it that saves, fails or loads a file finds nothing half placed, half removed or
/// half fallen down.
/// </summary>
public class WholeEntityChangeTests
{
    private sealed class Bug : Exception { }

    private static readonly Dictionary<string, Action<Simulation>> Changes = new()
    {
        ["move"] = sim => Assert.True(sim.Entities.PlaceInCells(Named(sim, "machine"), new(16, 1, 14))),
        ["spawn"] = sim => sim.Entities.Spawn("altar", new(18, 1, 18)),
        ["mount"] = sim => sim.Entities.SpawnOnFace("door", new(WallX, 1, DoorZ), Axis.X),
        ["remove"] = sim => Assert.True(sim.Entities.Remove(Named(sim, "chest"))),
        ["unplace"] = sim => sim.Entities.Unplace(Named(sim, "machine")),
        ["give"] = sim => Assert.True(sim.Entities.GiveTo(sim.Agents[0], Named(sim, "painting"))),
        ["store"] = sim => Assert.True(sim.Entities.PutInto(Named(sim, "chest"), Named(sim, "coin"))),
        ["state"] = sim => Named(sim, "window").Set(StateKeys.Open, true),
        ["switch"] = sim => Named(sim, "stove").Set(StateKeys.On, true),
        ["break"] = sim => Assert.True(sim.Structure.Break(Piece.Face(new(WallX, 2, 12), Axis.X))),
        ["fall"] = sim => sim.Structure.Remove(Piece.Block(new(14, 1, 3))),
        ["leave"] = sim => Assert.True(sim.Despawn(sim.Agents[0])),
        ["leave with all"] = sim => Assert.True(sim.Despawn(sim.Agents[0], CarriedThings.Remove)),
    };

    public static TheoryData<string> Names()
    {
        var data = new TheoryData<string>();
        foreach (string name in Changes.Keys) data.Add(name);
        return data;
    }

    private static Entity Named(Simulation sim, string name) => sim.Entities.All.First(e => e.Def.Name == name);

    private static Simulation Game()
    {
        var w = Walled();
        ushort brick = w.Materials.Id("brick");
        w.SetFace(new(WallX, 1, 9), Axis.X, 0);
        w.SetSolid(new(14, 1, 3), brick);
        var sim = NewSim(w);
        var store = sim.Entities;
        store.Spawn("machine", new(13, 1, 13));
        var chest = store.Spawn("chest", new(3, 1, 3))!;
        var bag = store.Create("bag");
        Assert.True(store.PutInto(bag, store.Create("coin")));
        Assert.True(store.PutInto(chest, bag));
        store.Spawn("coin", new(5, 1, 5));
        store.SpawnOnFace("window", new(WallX, 1, 9), Axis.X);
        store.Spawn("stove", new(20, 1, 20));
        // On one wall piece: a painting that can be carried and a lamp that cannot, back to back.
        store.SpawnOnFace("painting", new(WallX, 2, 12), Axis.X, FaceSide.Positive);
        store.SpawnOnFace("lamp", new(WallX, 2, 12), Axis.X, FaceSide.Negative);
        // On a block: an altar with a coin on it.
        store.Spawn("altar", new(14, 2, 3));
        store.Spawn("coin", new(14, 3, 3));
        var agent = sim.Spawn("porter", new(7, 1, 7));
        agent.CarryCapacity = 100;
        Assert.True(store.GiveTo(agent, store.Create("anvil")));
        Assert.True(store.GiveTo(agent, store.Create("bag")));
        return sim;
    }

    private static void Listen(Simulation sim, Action heard)
    {
        var store = sim.Entities;
        store.Added += _ => heard();
        store.Moved += _ => heard();
        store.Removed += _ => heard();
        store.StateChanged += (_, _) => heard();
        store.BlockingChanged += _ => heard();
        sim.World.Changed += _ => heard();
        sim.Structure.EntityUnseated += _ => heard();
    }

    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    /// <summary>What the change leaves behind undisturbed, and how many events tell of it.</summary>
    private static (string Entities, long Unseated, int Events) Plain(string name)
    {
        var sim = Game();
        int events = 0;
        Listen(sim, () => events++);
        Changes[name](sim);
        Assert.True(events > 0);
        return (Describe(sim.World), sim.Structure.EntitiesUnseated, events);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void ASaveInAnyEventHoldsAllOfIt(string name)
    {
        var plain = Plain(name);
        var sim = Game();
        int events = 0;
        Listen(sim, () =>
        {
            events++;
            Assert.Equal(plain.Entities, Describe(sim.World));
            var loaded = NewSim(SaveAndLoad(sim.World));
            Assert.Equal(plain.Entities, Describe(loaded.World));
            Assert.Equal(plain.Unseated, loaded.Structure.EntitiesUnseated);
        });
        Changes[name](sim);
        Assert.Equal(plain.Events, events);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void AHandlerThatFailsCostsNothing(string name)
    {
        var plain = Plain(name);
        for (int k = 0; k < plain.Events; k++)
        {
            var sim = Game();
            int events = 0;
            Listen(sim, () => { if (events++ == k) throw new Bug(); });
            Assert.Throws<Bug>(() => Changes[name](sim));
            Assert.Equal(plain.Entities, Describe(sim.World));
            Assert.Equal(plain.Unseated, sim.Structure.EntitiesUnseated);
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void AFileLoadedInAnyEventIsLeftAsItIs(string name)
    {
        var other = Game();
        for (int i = 0; i < 20; i++) other.Step();
        Assert.True(other.Entities.Remove(Named(other, "machine")));
        _ = other.Structure;
        byte[] file = Saved(other.World);
        int events = Plain(name).Events;
        for (int k = 0; k < events; k++)
        {
            var sim = Game();
            int heard = 0;
            Listen(sim, () => { if (heard++ == k) WorldSerializer.LoadInto(sim.World, new MemoryStream(file)); });
            Changes[name](sim);
            Assert.True(file.AsSpan().SequenceEqual(Saved(sim.World)), $"{name}: loaded in event {k} of {events}");
        }
    }

    [Fact]
    public void OfThingsRemovedTogetherTheContentsAreToldFirstAndAllAreGone()
    {
        var sim = Game();
        var gone = new List<string>();
        sim.Entities.Removed += e =>
        {
            gone.Add(e.Def.Name);
            Assert.False(e.Alive);
            Assert.DoesNotContain(sim.Entities.All, x => x.Def.Name == "chest");
        };
        sim.Entities.Remove(Named(sim, "chest"));
        Assert.Equal(new[] { "coin", "bag", "chest" }, gone);
    }

    [Fact]
    public void ALampRemovedInAHandlerIsOutAtOnce()
    {
        var sim = Game();
        sim.Lights.Ambient = 0;
        var cell = new Int3(WallX - 1, 2, 12);
        Assert.True(sim.Lights.LightAt(cell) > 0);
        sim.Entities.Moved += e =>
        {
            if (e.Def.Name != "machine") return;
            sim.Entities.Remove(Named(sim, "lamp"));
            Assert.Equal(0, sim.Lights.LightAt(cell)); // the engine's own books do not wait
        };
        Changes["move"](sim);
        Assert.DoesNotContain(sim.Entities.All, x => x.Def.Name == "lamp");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatALevelPlacesIsWholeAndStopsAtALoad(bool build)
    {
        const string text = "level 1\nsize 9 4 9\nwall brick 1,0,1..3,2,3 around\n"
            + "object door 2,0,1 face=n cut=true locked=true\nobject chest 2,0,2 holds=key locked=true\nobject chest 6,0,6 holds=key locked=true\n";
        Sim.Levels.Level Start(Action<World> heard)
        {
            var level = Sim.Levels.LevelReader.Read(text);
            var w = level.World;
            w.Changed += _ => heard(w);
            w.Entities.Added += _ => heard(w);
            w.Entities.Moved += _ => heard(w);
            w.Entities.StateChanged += (_, _) => heard(w);
            w.Entities.BlockingChanged += _ => heard(w);
            return level;
        }
        void Place(Sim.Levels.Level level)
        {
            if (build) level.Build(Sim.Levels.LevelEntities.Register(new(), level.World.EntityDefs));
            else Sim.Levels.LevelEntities.Spawn(level);
        }

        int events = 0;
        var plain = Start(w =>
        {
            events++;
            // The doorway is never open without its door, no lock is still to come and no chest empty.
            var file = SaveAndLoad(w, new World(MaterialTable.CreateDefault()));
            var door = file.Entities.All.First(e => e.Def.Name == "door");
            Assert.True(door.IsLocked);
            if (file.Entities.All.FirstOrDefault(e => e.Def.Name == "chest") is not { } chest) return;
            Assert.True(chest.IsLocked);
            Assert.Single(file.Entities.ContentsOf(chest));
        });
        Place(plain);
        Assert.Equal(5, plain.World.Entities.Count); // a door, two chests, two keys
        Assert.True(events > 5, $"{events}");

        byte[] other = Saved(new World(MaterialTable.CreateDefault()) { AmbientTemperature = 3 });
        for (int k = 0; k < events; k++)
        {
            int heard = 0;
            var level = Start(w => { if (heard++ == k) WorldSerializer.LoadInto(w, new MemoryStream(other)); });
            Place(level);
            Assert.True(other.AsSpan().SequenceEqual(Saved(level.World)), $"loaded in event {k} of {events}");
        }
    }

    [Fact]
    public void ABurntOutContainerGoesAlsoIfAHandlerThrowsForItsContent()
    {
        var defs = FireScenes.Defs();
        defs.Add(new EntityDef("crate") { Slots = 4, Burn = Flammability.Wood with { BurnRate = 160 }, FuelUnits = 60 });
        var w = new World(MaterialTable.CreateDefault(), defs) { AmbientTemperature = 10 };
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var crate = w.Entities.Spawn("crate", new(5, 1, 5))!;
        var key = w.Entities.Create("key");
        Assert.True(w.Entities.PutInto(crate, key));
        int thrown = 0;
        w.Entities.Removed += e => { if (e == key) { thrown++; throw new Bug(); } };
        sim.Fire.Ignite(crate);
        for (int i = 0; i < 1200 && crate.Alive; i++)
            try { sim.Step(); }
            catch (Bug) { }
        Assert.Equal((1, false, 0), (thrown, crate.Alive, w.Entities.Count));
    }

    [Fact]
    public void NothingIsCountedInAGameLoadedWhileAWallLetsGoOfThings()
    {
        var w = new World(MaterialTable.CreateDefault(), FireScenes.Defs());
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), w.Materials.Id("stone"));
        for (int y = 1; y < 4; y++)
            for (int x = 3; x < 7; x++) w.SetFace(new(x, y, 5), Axis.Z, w.Materials.Id("brick"));
        var sim = new Simulation(w);
        sim.Structure.Enabled = true;
        Assert.NotNull(w.Entities.SpawnOnFace("tapestry", new(4, 1, 5), Axis.Z, FaceSide.Positive));
        byte[] file = Saved(w);
        bool loaded = false;
        w.Entities.Removed += _ =>
        {
            if (loaded) return;
            loaded = true;
            WorldSerializer.LoadInto(w, new MemoryStream(file));
        };
        for (int y = 1; y < 3 && !loaded; y++)
            for (int x = 4; x < 6 && !loaded; x++)
            {
                w.SetFace(new(x, y, 5), Axis.Z, MaterialTable.Air);
                sim.Structure.SettleEntities(new(x, y, 5));
            }
        Assert.True(loaded);
        Assert.Equal(0, sim.Structure.EntitiesUnseated);
        Assert.Equal(file, Saved(w));
    }

    [Theory]
    [InlineData("blocking")]
    [InlineData("removed")]
    [InlineData("before the simulation")]
    [InlineData("left")]
    public void AnOrderForAThingIsGoneInEveryEventOfItsRemoval(string saveIn)
    {
        var w = Floor();
        byte[]? file = null;
        bool armed = false;
        void Save() { if (armed) file ??= Saved(w); }
        if (saveIn == "before the simulation") w.Entities.Removed += _ => Save();
        var a = NewSim(w);
        var p = a.Spawn("p", new(2, 1, 2));
        var bearer = a.Spawn("bearer", new(12, 1, 13));
        bearer.CarryCapacity = 100;
        var thing = a.Entities.Spawn(saveIn == "left" ? "coin" : "chest", new(12, 1, 12))!;
        Assert.Equal(OrderResult.Ok, a.OrderInteract(p, thing, saveIn == "left" ? VerbNames.Take : VerbNames.Open));
        for (int i = 0; i < 7; i++) a.Step();
        Assert.NotNull(p.Work);
        var failed = new List<Reason>();
        a.WorkFailed += (_, _, why) => failed.Add(why);
        if (saveIn == "blocking") w.Entities.BlockingChanged += _ => Save();
        if (saveIn is "removed" or "left") w.Entities.Removed += _ => Save();
        if (saveIn == "left") Assert.True(a.Entities.GiveTo(bearer, thing)); // and goes with whoever has it
        Assert.NotNull(p.Work);
        armed = true;
        if (saveIn == "left") Assert.True(a.Despawn(bearer, CarriedThings.Remove));
        else Assert.True(a.Entities.Remove(thing));
        Assert.Equal(new[] { Reason.TargetGone }, failed);

        var loaded = new World(MaterialTable.CreateDefault(), Defs());
        var b = NewSim(loaded);
        WorldSerializer.LoadInto(loaded, new MemoryStream(file!));
        for (int i = 0; i < 100; i++) { a.Step(); b.Step(); }
        Assert.Equal(Saved(w), Saved(loaded));
    }

    [Fact]
    public void AnObjectThatDoesNotFitLeavesAGameLoadedMeanwhileAlone()
    {
        var level = Levels.LevelReader.Read(
            "level 1\nsize 9 4 9\nobject chest 2,0,2 holds=anvil,anvil,anvil,anvil,anvil,anvil,anvil,anvil,anvil,anvil,anvil,anvil\n",
            new Levels.LevelReadOptions { NewWorld = m => new World(m, Defs()) });
        var w = level.World;
        var other = new World(MaterialTable.CreateDefault(), Defs());
        for (int i = 0; i < 4; i++) other.Entities.Create("coin");
        byte[] file = Saved(other);
        bool loaded = false;
        w.Entities.Added += _ =>
        {
            if (loaded) return;
            loaded = true;
            WorldSerializer.LoadInto(w, new MemoryStream(file));
        };
        Assert.Throws<InvalidOperationException>(() => Levels.LevelEntities.Spawn(level));
        Assert.True(loaded);
        Assert.Equal(file, Saved(w));
    }

    [Fact]
    public void HandlersThatSetEachOtherOffForEverAreStopped()
    {
        var sim = NewSim(Walled());
        var stove = sim.Entities.Spawn("stove", new(8, 1, 8))!;
        int told = 0;
        void Toggle(Entity e, string key)
        {
            if (++told < 3 * World.MaxHeldByHandlers) e.Set(StateKeys.On, !e.IsOn); // ends some time, also without a limit
        }
        sim.Entities.StateChanged += Toggle;
        var x = Assert.Throws<InvalidOperationException>(() => stove.Set(StateKeys.On, true));
        Assert.Contains("stove", x.Message);
        Assert.InRange(told, 1, World.MaxHeldByHandlers + 10);
        // And everything goes on as usual.
        sim.Entities.StateChanged -= Toggle;
        int after = 0;
        sim.Entities.StateChanged += (_, _) => after++;
        stove.Set(StateKeys.On, !stove.IsOn);
        Assert.Equal(1, after);
    }

    [Fact]
    public void WhatAHandlerDoesIsToldInTheOrderItWasDone()
    {
        var sim = NewSim(Walled());
        var chest = sim.Entities.Spawn("chest", new(3, 1, 3))!;
        var porter = sim.Spawn("porter", new(7, 1, 8));
        porter.CarryCapacity = 100;
        var log = new List<string>();
        sim.Entities.Added += e => log.Add("added " + e.Def.Name);
        sim.Entities.Moved += e => log.Add("moved " + e.Def.Name);
        sim.Entities.Removed += e =>
        {
            log.Add("removed " + e.Def.Name);
            if (e != chest) return;
            Assert.True(sim.Entities.GiveTo(porter, sim.Entities.Create("coin")));
            Assert.True(sim.Despawn(porter, CarriedThings.Remove));
        };
        sim.Entities.Remove(chest);
        Assert.Equal(new[] { "removed chest", "added coin", "moved coin", "removed coin" }, log);
    }

    [Fact]
    public void APipeUnderARockIsGoneBeforeAnybodyHearsOfTheRock()
    {
        var w = Floor();
        byte[]? file = null;
        w.Changed += _ => file ??= Saved(w); // before there are networks
        var sim = NewSim(w);
        ushort pipe = Pipes(sim);
        var cells = new[] { new Int3(4, 1, 4), new Int3(5, 1, 4), new Int3(6, 1, 4) };
        foreach (var c in cells) Assert.True(sim.Networks.AddSegment(c, pipe));
        var broken = new List<Int3>();
        sim.Networks.SegmentDestroyed += s => broken.Add(s.Cell);
        w.SetSolid(cells[1], w.Materials.Id("stone"));
        Assert.Equal(new[] { cells[1] }, broken);

        var loaded = new World(MaterialTable.CreateDefault(), Defs());
        var again = NewSim(loaded);
        Pipes(again);
        WorldSerializer.LoadInto(loaded, new MemoryStream(file!));
        again.Networks.LoadPendingState();
        Assert.Equal(2, again.Networks.SegmentCount);
        Assert.Equal(Saved(w), Saved(loaded));

        static ushort Pipes(Simulation s)
        {
            s.Networks.Catalog.AddMedium(new NetworkMediumDef("water") { Material = "water" });
            return s.Networks.Catalog.AddKind(new NetworkKindDef("pipe", "water") { VolumePerCell = 40, Capacity = 120, LeakRate = 9 });
        }
    }

    private static ushort EtherPipe(NetworkSim net)
    {
        net.Catalog.AddMedium(new NetworkMediumDef("ether"));
        return net.Catalog.AddKind(new NetworkKindDef("pipe", "ether") { VolumePerCell = 40, Capacity = 120, LeakRate = 9 });
    }

    [Fact]
    public void ARockPutOnALeakingPipeFromTheMiddleOfItsStepBreaksItAtTheEnd()
    {
        var w = Floor();
        var sim = NewSim(w);
        var net = sim.Networks;
        ushort pipe = EtherPipe(net), rock = w.Materials.Id("stone");
        for (int x = 3; x < 10; x++) Assert.True(net.AddSegment(new(x, 1, 4), pipe));
        var source = new NetworkNodeDef("source", 30, NetworkPortDef.Out("ether", 1));
        foreach (int x in new[] { 3, 9 }) net.AddNode(source, new(x, 1, 4));
        for (int i = 0; i < 5; i++) sim.Step();
        var broken = new List<int>();
        net.SegmentDestroyed += s => broken.Add(s.Cell.X);
        w.SetSolid(new(6, 1, 4), rock);
        ((WorldNetworkEnvironment)net.Environment).EmitOther = (_, _, amount) =>
        {
            w.SetSolid(new(5, 1, 4), rock);
            w.SetSolid(new(7, 1, 4), rock);
            return amount;
        };
        for (int i = 0; i < 60; i++) sim.Step();
        Assert.Equal(new[] { 5, 6, 7 }, broken.Order());
        Assert.Equal(4, net.SegmentCount);
    }

    [Fact]
    public void ChangesOfCellsAllocateNothingWhereThereArePipes()
    {
        var w = Floor();
        var net = NewSim(w).Networks;
        Assert.True(net.AddSegment(new(8, 1, 8), EtherPipe(net)));
        ushort snow = w.Materials.Id("snow");
        long least = long.MaxValue;
        for (int k = 0; k < 5; k++) // (the counter can be too high while other tests run)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) w.SetFill(new(3, 1, 3), snow, (byte)(1 + i % 7));
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.Equal(0, least);
    }

    [Fact]
    public void ManyPipesCrushedAtOnceAreEachToldOnceAndSoon()
    {
        const int side = 140;
        var w = new World(MaterialTable.CreateDefault(), Defs());
        var net = NewSim(w).Networks;
        ushort pipe = EtherPipe(net);
        for (int x = 0; x < side; x++)
            for (int z = 0; z < side; z++) net.AddSegment(new(x, 5, z), pipe, NetworkSides.None);
        var told = new HashSet<Int3>();
        net.SegmentDestroyed += s => Assert.True(told.Add(s.Cell));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        w.SetSolidBox(new(0, 5, 0), new(side - 1, 5, side - 1), w.Materials.Id("stone"));
        Assert.Equal(side * side, told.Count);
        Assert.Equal(0, net.SegmentCount);
        Assert.True(clock.ElapsedMilliseconds < 2500, $"took {clock.ElapsedMilliseconds} ms"); // about 50; 6,400 if every cell looks at every pipe
    }
}
