using System.Diagnostics;
using Sim;
using Sim.Ai;

namespace Sim.Tests;

/// <summary>
/// Where ladders, hatches and low places meet the rest of the engine: hauls that cannot come along, how high somebody on hands and knees is for everything that
/// strikes, sees and hears, what happens when the hold is lost, and lifts.
/// </summary>
public class HeightEdgeTests
{
    internal static EntityDefTable Defs()
    {
        var defs = LadderTests.Defs();
        defs.Add(new EntityDef("plate") { Senses = new SenseRules { Weight = 30 } });
        defs.Add(new EntityDef("wire") { Senses = new SenseRules { Crossed = true } });
        defs.Add(new EntityDef("stone") { Carriable = true, Weight = 0.5 });
        defs.Add(new EntityDef("drum") { Carriable = true, Weight = 2, BlocksMovement = true });
        defs.Add(new EntityDef("boulder") { BlocksMovement = true, Weight = 100, Rolls = new RollRules() });
        return defs;
    }

    /// <summary>
    /// A bilge one cell high (y 1) under plates at y 2, from x 3 to x 11, and the room above, up to y 6. At x 1 and 2 there are no plates, and one can stand.
    /// </summary>
    private static Simulation Bilge()
    {
        var w = new World(MaterialTable.CreateDefault(), Defs()) { AmbientTemperature = 10 };
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(12, 7, 6), stone);
        w.SetSolidBox(new(1, 1, 1), new(11, 6, 5), 0);
        for (int z = 1; z <= 5; z++)
            for (int x = 3; x <= 11; x++) w.SetFace(new(x, 2, z), Axis.Y, stone);
        var sim = new Simulation(w);
        sim.Hazards.Define("person", new HazardLimits { Gases = [new GasLimit("smoke", 20, Breathed: true)], HotC = 60, Flames = 1 });
        sim.Hazards.Everyone = "person";
        return sim;
    }

    private static Agent Crawler(Simulation sim, Int3 cell)
    {
        var a = sim.Spawn("crawler", cell);
        a.Crawl = ClimbRules.Crawling;
        Assert.True(sim.IsCrawling(a));
        return a;
    }

    private static readonly Int3 InBilge = new(7, 1, 3), OnPlates = new(7, 2, 3), Overhead = new(7, 5, 3);

    private static void Run(Simulation sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    private static List<HazardEvent> Told(Simulation sim)
    {
        var told = new List<HazardEvent>();
        sim.Hazards.Exposed += told.Add;
        return told;
    }

    private static void Fill(World w, int y, string gas)
    {
        for (int x = 3; x <= 11; x++)
            for (int z = 1; z <= 5; z++) w.SetGas(new(x, y, z), w.Materials.Id(gas), 200);
    }

    // ---- hauling ----

    /// <summary>Six piles, ten workers, six hauls onto a block nobody gets up to, and one ladder far off that has nothing to do with it.</summary>
    [Fact]
    public void OneLadderCostsIdleWorkersNextToNothing()
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(127, 0, 127), stone);
        w.SetSolidBox(new(60, 1, 60), new(62, 6, 62), stone);
        w.Entities.Spawn("free ladder", new(100, 1, 100));
        var sim = new Simulation(w);
        var ballast = w.EntityDefs["ballast"];
        for (int i = 0; i < 6; i++)
        {
            var pile = sim.Entities.Create("ballast");
            w.Entities.PlaceInCells(pile, new(5 + 3 * i, 1, 5));
            pile.Set(StateKeys.Count, 20);
            sim.Crew.Add(ballast, 20, new Int3(5 + 3 * i, 1, 5), new Int3(61, 7, 61));
        }
        for (int i = 0; i < 10; i++) sim.Crew.Enlist(sim.Spawn("w" + i, new(20 + i, 1, 20)));
        var watch = Stopwatch.StartNew();
        Run(sim, 300);
        Assert.True(watch.Elapsed.TotalSeconds < 10, $"{watch.Elapsed.TotalMilliseconds / 300:F1} ms a tick"); // (it was a hundred and more)
        Assert.Equal(0, sim.LongLoadSearches);
        Assert.All(sim.Crew.Hauls, h => Assert.Equal(0, h.Brought));
        // The way is made, and they get to work again by themselves.
        for (int y = 1; y < 7; y++) w.Entities.Spawn("free ladder", new(59, y, 61));
        for (int i = 0; i < 30_000 && sim.Crew.Hauls.Count > 0; i++) sim.Step();
        Assert.Empty(sim.Crew.Hauls);
    }

    /// <summary>What does not come up the only ladder costs one long search, and not one for each haul, each worker and each look.</summary>
    [Fact]
    public void WhatIsTooBulkyForTheLadderIsNotTriedAgainAndAgain()
    {
        // (A small place up there would be seen to be shut in at a glance.)
        var w = new World(MaterialTable.CreateDefault(), Defs());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(39, 0, 19), stone);
        w.SetSolidBox(new(20, 1, 0), new(39, 4, 19), stone);
        for (int y = 1; y < 5; y++) w.Entities.Spawn("free ladder", new(19, y, 3));
        var sim = new Simulation(w);
        for (int i = 0; i < 4; i++)
        {
            w.Entities.PlaceInCells(sim.Entities.Create("plank"), new(1 + i, 1, 7));
            sim.Crew.Add(w.EntityDefs["plank"], 1, new Int3(1 + i, 1, 7), new Int3(29 + i, 5, 3));
        }
        for (int i = 0; i < 5; i++) sim.Crew.Enlist(sim.Spawn("w" + i, new(1 + i, 1, 1)));
        Run(sim, 60 * Simulation.MaterialInterval);
        Assert.InRange(sim.LongLoadSearches, 5, 15); // two rounds of each worker at most
        Assert.All(sim.Crew.Workers, x => Assert.Equal(CrewTask.None, x.Task));
        Assert.Equal(4, sim.Crew.Hauls.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IfTheNearestPileCannotComeDownTheNextIsFetched(bool saved)
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(40, 0, 6), stone);
        for (int z = 0; z <= 6; z++)
            for (int x = 6; x <= 9; x++) w.SetFace(new(x, 4, z), Axis.Y, stone);
        for (int y = 1; y < 4; y++) w.Entities.Spawn("free ladder", new(5, y, 3));
        var sim = new Simulation(w);
        var plank = w.EntityDefs["plank"];
        w.Entities.PlaceInCells(sim.Entities.Create("plank"), new(7, 4, 3));
        w.Entities.PlaceInCells(sim.Entities.Create("plank"), new(35, 1, 3));
        sim.Crew.Enlist(sim.Spawn("w", new(4, 1, 5)));
        sim.Crew.Add(plank, 2, default, new Int3(2, 1, 2));
        for (int i = 0; i < 4000 && sim.Crew.Hauls[0].Brought == 0; i++) sim.Step();
        Assert.Equal(1, sim.Crew.Hauls[0].Brought);
        // The other one stays up there. Nothing is left to do, and what is avoided for now goes into a file like all else.
        Run(sim, 200);
        if (saved) sim = LoadedAs(sim);
        Assert.Equal(1, sim.Crew.Hauls[0].Brought);
        Assert.Contains(sim.World.Entities.At(new Int3(7, 4, 3)), e => e.Def.Name == "plank");
        // It is wanted up there too: that it cannot come down for the first haul is no reason to leave it for the second.
        sim.Crew.Add(sim.World.EntityDefs["plank"], 1, default, new Int3(9, 4, 5), priority: -1);
        for (int i = 0; i < 4000 && sim.Crew.Hauls.Count > 1; i++) sim.Step();
        Assert.Single(sim.Crew.Hauls);
        Assert.Contains(sim.World.Entities.At(new Int3(9, 4, 5)), e => e.Def.Name == "plank");
    }

    /// <summary>
    /// An upper floor (y 4) at x 6 to 9 with a ladder up to it at x 5, a plank up there and one far off on the ground. With a lift: one that has nothing to do with it, or one
    /// from the ground to that floor.
    /// </summary>
    private static Simulation TwoPlanks(bool lift, bool serves)
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(40, 0, 6), stone);
        for (int z = 0; z <= 6; z++)
            for (int x = 6; x <= 9; x++) w.SetFace(new(x, 4, z), Axis.Y, stone);
        for (int y = 1; y < 4; y++) w.Entities.Spawn("free ladder", new(5, y, 3));
        var sim = new Simulation(w);
        if (lift) sim.Movers.Add(new MoverSpec("lift", MoverBody.Platform(1, 1, w.Materials.Id("wood")), serves ? [new(new(10, 1, 3), "low"), new(new(10, 4, 3), "high")] : [new(new(38, 1, 5), "low"), new(new(38, 4, 5), "high")]));
        w.Entities.PlaceInCells(sim.Entities.Create("plank"), new(7, 4, 3));
        w.Entities.PlaceInCells(sim.Entities.Create("plank"), new(25, 1, 3));
        sim.Crew.Enlist(sim.Spawn("w", new(4, 1, 5)));
        return sim;
    }

    /// <summary>A lift somewhere is no reason to pick up what cannot come down the ladder: it does not lead there.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALiftThatDoesNotServeTheFloorChangesNothing(bool lift)
    {
        var sim = TwoPlanks(lift, serves: false);
        sim.Crew.Add(sim.World.EntityDefs["plank"], 2, default, new Int3(2, 1, 2));
        int taken = 0;
        var upper = sim.World.Entities.At(new Int3(7, 4, 3)).Single(e => e.Def.Name == "plank");
        for (int i = 0; i < 4000; i++)
        {
            sim.Step();
            if (upper.Placement == EntityPlacement.Held) taken++;
        }
        Assert.Equal(1, sim.Crew.Hauls[0].Brought);
        Assert.Equal((0, new Int3(7, 4, 3)), (taken, upper.Cell));
    }

    /// <summary>And one that does lead there is used, for both of them if need be.</summary>
    [Fact]
    public void ALiftThatServesTheFloorBringsDownWhatTheLadderDoesNotTake()
    {
        var sim = TwoPlanks(lift: true, serves: true);
        sim.Crew.Add(sim.World.EntityDefs["plank"], 2, default, new Int3(2, 1, 2));
        for (int i = 0; i < 12_000 && sim.Crew.Hauls.Count > 0; i++) sim.Step();
        Assert.Empty(sim.Crew.Hauls);
        // And up again, when it is wanted there.
        sim.Crew.Add(sim.World.EntityDefs["plank"], 1, new Int3(2, 1, 2), new Int3(7, 4, 5));
        for (int i = 0; i < 12_000 && sim.Crew.Hauls.Count > 0; i++) sim.Step();
        Assert.Empty(sim.Crew.Hauls);
        // Switched off it is of no use, and nobody sets out.
        sim.Movers.All.Single().Running = false;
        sim.Crew.Add(sim.World.EntityDefs["plank"], 1, new Int3(7, 4, 5), new Int3(2, 1, 4));
        Run(sim, 1200);
        Assert.Contains(sim.World.Entities.At(new Int3(7, 4, 5)), e => e.Def.Name == "plank");
        sim.Movers.All.Single().Running = true;
        for (int i = 0; i < 12_000 && sim.Crew.Hauls.Count > 0; i++) sim.Step();
        Assert.Empty(sim.Crew.Hauls);
    }

    /// <summary>Piles of planks on an upper floor of 40 by 30, which cannot come down its ladder, and hauls that would take them from anywhere.</summary>
    internal static Simulation ManyPiles(int piles, int hauls, bool lift = false)
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(59, 0, 29), stone);
        for (int z = 0; z < 30; z++)
            for (int x = 6; x < 46; x++) w.SetFace(new(x, 4, z), Axis.Y, stone);
        for (int y = 1; y < 4; y++) w.Entities.Spawn("free ladder", new(5, y, 3));
        var sim = new Simulation(w);
        if (lift) sim.Movers.Add(new MoverSpec("lift", MoverBody.Platform(1, 1, w.Materials.Id("wood")), [new(new(55, 1, 5), "low"), new(new(55, 4, 5), "high")]));
        for (int i = 0; i < piles; i++) w.Entities.PlaceInCells(sim.Entities.Create("plank"), new(6 + i % 40, 4, i / 40));
        for (int i = 0; i < hauls; i++) sim.Crew.Add(w.EntityDefs["plank"], 1, default, new Int3(1, 1, 2 + 2 * i));
        sim.Crew.Enlist(sim.Spawn("w", new(3, 1, 5)));
        return sim;
    }

    /// <summary>What one search has seen answers for all piles on that floor, and what is left alone for a while is noted once for each haul and not for each pile.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ManyPilesThatCannotComeCostOneSearchAndOneEntryForEachHaul(bool lift)
    {
        var sim = ManyPiles(400, 5, lift);
        Run(sim, 2 * Simulation.MaterialInterval);
        Assert.InRange(sim.LongLoadSearches, 1, 2);
        Assert.Equal(5, sim.Crew.Workers[0].Avoid.Count);
        // A file goes on as the world it was made of.
        var loaded = LoadedAs(sim);
        for (int i = 0; i < 400; i++)
        {
            sim.Step();
            loaded.Step();
        }
        Assert.Equal(Save(sim), Save(loaded));
        // One that can come is found among them all.
        sim.World.Entities.PlaceInCells(sim.Entities.Create("plank"), new(50, 1, 20));
        for (int i = 0; i < 4000 && sim.Crew.Hauls.Count == 5; i++) sim.Step();
        Assert.Equal(4, sim.Crew.Hauls.Count);
    }

    internal static Simulation LoadedAs(Simulation sim)
    {
        var bytes = Save(sim);
        var loaded = new Simulation(new World(MaterialTable.CreateDefault(), Defs()));
        WorldSerializer.LoadInto(loaded.World, new MemoryStream(bytes));
        Assert.Equal(bytes, Save(loaded));
        return loaded;
    }

    internal static byte[] Save(Simulation sim)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(sim.World, ms);
        return ms.ToArray();
    }

    // ---- how much of somebody there is ----

    [Fact]
    public void WhoCrawlsBreathesWhatIsInTheirOwnCell()
    {
        var sim = Bilge();
        var a = Crawler(sim, InBilge);
        Assert.Equal(InBilge, sim.HeadOf(a));
        var told = Told(sim);
        Fill(sim.World, 2, "smoke");
        Run(sim, 40);
        Assert.Empty(told);
        Fill(sim.World, 1, "smoke");
        Run(sim, 40);
        Assert.Contains(told, e => e.Kind == HazardKind.Gas && e.Source == InBilge);
        Assert.Equal(OnPlates + Int3.Up, sim.HeadOf(sim.Spawn("on the plates", OnPlates)));
    }

    [Fact]
    public void WhatHappensAboveThePlatesDoesNotReachWhoCrawlsUnderThem()
    {
        var sim = Bilge();
        var w = sim.World;
        sim.Hazards.Define("person", new HazardLimits { Blast = 1, Debris = 1, Impact = 1 });
        var a = Crawler(sim, InBilge);
        var told = Told(sim);
        var wire = w.Entities.Spawn("wire", OnPlates)!;
        _ = sim.Traps;
        Run(sim, 60);
        Assert.False(wire.IsOn);
        w.Entities.Remove(wire); // (the stone would touch it)
        sim.Flights.Launch("stone", new Vec3d(4.5, 2.4, 3.5), new Int3(12_000, 0, 0));
        Run(sim, 60);
        w.SetSolid(Overhead, w.Materials.Id("stone"));
        sim.Structure.Damage(Piece.Block(Overhead), 100_000, DamageKind.Blast);
        Run(sim, 60);
        sim.Structure.Explode(new(9, 4, 3), 3, 20);
        Run(sim, 60);
        Assert.Empty(told);
        // Whoever stands there has all of it.
        wire = w.Entities.Spawn("wire", OnPlates)!;
        var b = sim.Spawn("b", OnPlates);
        Run(sim, 10);
        Assert.True(wire.IsOn);
        sim.Structure.Explode(new(9, 3, 3), 4, 40);
        Run(sim, 10);
        Assert.Contains(told, e => e.Agent == b && e.Kind == HazardKind.Blast);
        Assert.DoesNotContain(told, e => e.Agent == a);
    }

    [Fact]
    public void WhoCrawlsIsStruckInTheirOwnCell()
    {
        var sim = Bilge();
        sim.Hazards.Define("person", new HazardLimits { Blast = 1, Impact = 1 });
        var a = Crawler(sim, InBilge);
        var told = Told(sim);
        sim.Flights.Launch("stone", new Vec3d(4.5, 1.4, 3.5), new Int3(12_000, 0, 0));
        Run(sim, 30);
        Assert.Contains(told, e => e.Agent == a && e.Kind == HazardKind.Impact);
        var wire = sim.World.Entities.Spawn("wire", InBilge)!;
        _ = sim.Traps;
        Run(sim, 10);
        Assert.True(wire.IsOn);
    }

    [Fact]
    public void ABoulderRollsOverThePlatesAndNotOverWhoIsUnderThem()
    {
        var sim = Bilge();
        sim.Hazards.Define("person", new HazardLimits { Impact = 1 });
        var a = Crawler(sim, InBilge);
        var told = Told(sim);
        var boulder = sim.World.Entities.Spawn("boulder", new(4, 2, 3))!;
        Assert.True(sim.Rolling.Push(boulder, new(1, 0, 0), 4000));
        Run(sim, 300);
        Assert.True(boulder.Cell.X > InBilge.X);
        Assert.Empty(told);
        Assert.Equal(InBilge, a.Cell);
    }

    [Fact]
    public void FireAboveThePlatesIsNoExposureUnderThem()
    {
        var sim = Bilge();
        var a = Crawler(sim, InBilge);
        sim.World.SetTemperature(OnPlates, 300);
        Assert.InRange(sim.Fire.ExposureOf(a).Celsius, 0, 60);
        Assert.InRange(sim.Fire.ExposureOf(sim.Spawn("b", OnPlates)).Celsius, 200, 400);
    }

    [Fact]
    public void AThrowIsAimedAtWhoCrawlsAndFromTheirHands()
    {
        var sim = Bilge();
        var a = Crawler(sim, InBilge);
        var b = Crawler(sim, new(10, 1, 3));
        var stone = sim.Entities.Create("stone");
        Assert.True(sim.Entities.GiveTo(a, stone));
        var plan = sim.Flights.PlanThrow(a, stone, b);
        Assert.NotNull(plan);
        Assert.True(plan.Path.Reaches);
        Assert.InRange(plan.From.Y, 1.1, 1.9);
    }

    [Fact]
    public void NoiseIsMadeAndHeardUnderThePlates()
    {
        var sim = Bilge();
        var a = Crawler(sim, InBilge);
        Assert.Equal(InBilge, sim.BodyOf(a).Cell);
        Assert.Equal(1.6, sim.EyesOf(a).Y, 6);
    }

    /// <summary>Somebody on the plates sees nobody through them; one in the bilge sees who is in there.</summary>
    [Fact]
    public void WhoCrawlsIsSeenAtTheirOwnHeight()
    {
        var sim = Bilge();
        var a = Crawler(sim, InBilge);
        var b = Crawler(sim, new(3, 1, 3));
        b.Facing = Math.PI / 2;
        var c = sim.Spawn("c", new(3, 2, 3));
        c.Facing = Math.PI / 2;
        Assert.True(sim.NoticeabilityOf(b, a) > 0);
        Assert.Equal(0, sim.NoticeabilityOf(c, a));
        // Nor is there a head to be seen above them.
        Assert.False(sim.Structure.CellOccupied!(OnPlates));
        Assert.True(sim.Structure.CellOccupied!(InBilge));
    }

    // ---- losing the hold ----

    private static Simulation OnLadder(bool falling, out Agent a)
    {
        var sim = LadderTests.Storeys("free", falling);
        a = sim.Spawn("a", new(1, 1, 3));
        Assert.Equal(Reason.None, sim.OrderMove(a, new(11, 5, 3)).Why);
        while (a.Y < 3.3) sim.Step();
        return sim;
    }

    private static void RemoveLadders(Simulation sim)
    {
        foreach (var l in sim.Entities.All.Where(e => e.Def.Climb != null).ToArray()) sim.Entities.Remove(l);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhoIsBroughtBackInMidClimbIsNotLeftBetweenTwoCells(bool falling)
    {
        var sim = OnLadder(falling, out var a);
        Assert.True(sim.TakeOut(a));
        Run(sim, 50);
        Assert.True(sim.BringBack(a));
        Run(sim, 100);
        Assert.Equal(new Int3(5, 3, 3), a.Cell);
        Assert.Equal(3, a.Y, 9);
        Assert.False(a.Moving);
        Assert.Equal(Reason.None, sim.OrderMove(a, new(11, 5, 3)).Why);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhoIsTakenOutOnALadderThatGoesIsDownWhenBroughtBack(bool falling)
    {
        var sim = OnLadder(falling, out var a);
        sim.TakeOut(a);
        RemoveLadders(sim);
        Run(sim, 10);
        if (!falling) Assert.Equal(1, a.Y, 9); // (falling is for those who are there)
        Assert.True(a.TakenOut);
        sim.BringBack(a);
        Run(sim, 300);
        Assert.Equal(new Int3(5, 1, 3), a.Cell);
        Assert.Equal(1, a.Y, 9);
        Assert.Equal(Reason.None, sim.OrderMove(a, new(1, 1, 3)).Why);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AHatchOpenedUnderSomebodyLetsThemDown(bool falling, bool ladder)
    {
        var sim = LadderTests.Storeys("hatch", falling);
        if (!ladder) RemoveLadders(sim);
        var a = sim.Spawn("a", new(8, 5, 3));
        var hatch = sim.Entities.All.Single(e => e.Def.Name == "hatch");
        Run(sim, 10);
        Assert.Equal(new Int3(8, 5, 3), a.Cell);
        hatch.Set(StateKeys.Open, true);
        Run(sim, 300);
        // With a ladder under it they have something to hold on to.
        Assert.Equal(new Int3(8, ladder ? 5 : 1, 3), a.Cell);
        Assert.Equal(Reason.None, sim.OrderMove(a, ladder ? new(11, 5, 3) : new(10, 1, 3)).Why);
    }

    [Fact]
    public void AHatchIsNotTakenDownUnderSomebodyAndIfItGoesTheyComeDown()
    {
        var sim = LadderTests.Storeys("hatch");
        RemoveLadders(sim);
        sim.Building.Add(new BuildDef("hatch", BuildForm.InFloor, "hatch"));
        var a = sim.Spawn("a", new(8, 5, 3));
        var hatch = sim.Building.At(new(8, 5, 3)).Single();
        Assert.Equal(BuildReason.AgentInTheWay, sim.Building.CheckTakeDown([hatch]).First);
        Assert.False(sim.Building.TakeDown([hatch]).Ok);
        Assert.True(sim.Building.CheckTakeDown([hatch], asPlan: true).Ok);
        sim.Teleport(a, new(10, 5, 3));
        Assert.True(sim.Building.CheckTakeDown([hatch]).Ok);
        // Nobody stands on one that is open.
        sim.Teleport(a, new(8, 5, 3));
        sim.Entities.Remove(hatch.Entity!); // the game may do as it likes
        Run(sim, 10);
        Assert.Equal(new Int3(8, 1, 3), a.Cell);
    }

    // ---- putting down ----

    [Fact]
    public void SomethingBulkyPutDownInADuctLandsWhereThereIsRoom()
    {
        var sim = Bilge();
        var a = sim.Spawn("a", new(1, 1, 3));
        a.Crawl = ClimbRules.Crawling;
        var drum = sim.Entities.Create("drum");
        Assert.True(sim.Entities.GiveTo(a, drum));
        Assert.Equal(Reason.None, sim.OrderMove(a, InBilge).Why);
        while (a.Moving) sim.Step();
        Assert.True(sim.IsCrawling(a));
        sim.PutDownEverything(a);
        Assert.Equal(EntityPlacement.Cells, drum.Placement);
        Assert.InRange(drum.Cell.X, 1, 2); // where there are no plates over it
    }

    [Theory]
    [InlineData("drum")]
    [InlineData("stone")]
    public void WhoLeavesTheWorldOnALadderLeavesTheirThingsOnTheGround(string what)
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 6), w.Materials.Id("stone"));
        var sim = new Simulation(w); // in which nothing falls
        for (int y = 1; y < 6; y++) w.Entities.Spawn("free ladder", new(5, y, 3));
        var a = sim.Spawn("a", new(5, 4, 3));
        var thing = sim.Entities.Create(what);
        Assert.True(sim.Entities.GiveTo(a, thing));
        Assert.True(sim.Despawn(a));
        Assert.Equal(EntityPlacement.Cells, thing.Placement);
        Assert.Equal(1, thing.Cell.Y);
    }

    // ---- hatches ----

    /// <summary>A ladder out of a bilge, with a hatch right over the head: it costs as much from below as from above.</summary>
    [Fact]
    public void AShutHatchOverABilgeIsPaidForInBothDirections()
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(10, 1, 4), stone);
        w.SetSolidBox(new(1, 1, 2), new(9, 1, 2), 0);
        for (int x = 2; x <= 8; x++) w.SetFace(new(x, 2, 2), Axis.Y, stone);
        w.Entities.Spawn("free ladder", new(1, 1, 2));
        var hatch = w.Entities.SpawnOnFace("hatch", new(1, 2, 2), Axis.Y)!;
        var sim = new Simulation(w);
        var a = sim.Spawn("a", new(4, 1, 2));
        a.Crawl = ClimbRules.Crawling;
        Int3 low = new(1, 1, 2), top = new(1, 2, 2);
        Assert.Equal((8, 8), (Nav.StepPoints(w, low, top, a), Nav.StepPoints(w, top, low, a)));
        hatch.Set(StateKeys.Open, true);
        Assert.Equal((7, 7), (Nav.StepPoints(w, low, top, a), Nav.StepPoints(w, top, low, a)));
        // Up a whole storey it is met once, over the head.
        var tall = LadderTests.Storeys("hatch");
        var b = tall.Spawn("b", new(8, 1, 3));
        int points = 0;
        for (int y = 1; y < 5; y++) points += Nav.StepPoints(tall.World, new(8, y, 3), new(8, y + 1, 3), b);
        Assert.Equal(4 * 7 + 1, points);
    }

    /// <summary>Out of a duct sideways onto a ladder that goes on below, with a shut hatch right over the cell: that is opened with this step, and paid for.</summary>
    [Fact]
    public void AHatchOverALadderIsPaidForOutOfADuctToo()
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(10, 4, 4), stone);
        w.SetSolidBox(new(1, 1, 2), new(1, 4, 2), 0); // the shaft
        w.SetSolidBox(new(1, 4, 2), new(8, 4, 2), 0); // the duct
        for (int x = 2; x <= 8; x++) w.SetFace(new(x, 5, 2), Axis.Y, stone);
        for (int y = 1; y <= 4; y++) Assert.NotNull(w.Entities.Spawn("free ladder", new(1, y, 2)));
        var hatch = w.Entities.SpawnOnFace("hatch", new(1, 5, 2), Axis.Y)!;
        var sim = new Simulation(w);
        var a = sim.Spawn("a", new(3, 4, 2));
        a.Crawl = ClimbRules.Crawling;
        Int3 duct = new(2, 4, 2), rung = new(1, 4, 2), top = new(1, 5, 2);
        int Up() => Nav.StepPoints(w, duct, rung, a) + Nav.StepPoints(w, rung, top, a);
        int Down() => Nav.StepPoints(w, top, rung, a) + Nav.StepPoints(w, rung, duct, a);
        var (up, down) = (Up(), Down());
        hatch.Set(StateKeys.Open, true);
        Assert.Equal((Up() + 1, Down() + 1), (up, down));
        hatch.Set(StateKeys.Open, false);
        // What a search says is what is paid, and it opens on the way.
        var steps = new List<(Int3 Cell, float Cost)>();
        Nav.Neighbours(w, duct, steps, mover: a);
        var cells = NavCells.Open(w, false, 0, a);
        foreach (var step in cells.StepsFrom(cells.NumberOf(duct))) Assert.Contains((cells.CellOf(step.To), step.Cost), steps);
        Assert.Equal(Nav.StepPoints(w, duct, rung, a), cells.StepsFrom(cells.NumberOf(duct)).ToArray().Where(s => cells.CellOf(s.To) == rung).Select(s => cells.PointsOf(cells.NumberOf(duct), s)).Single());
        cells.Close();
        Assert.Equal(Reason.None, sim.OrderMove(a, rung).Why);
        while (a.Moving) sim.Step();
        Assert.True(hatch.IsOpen);
        // Under one that is locked there is no way on, neither up nor down.
        sim.Teleport(a, new(3, 4, 2));
        hatch.Set(StateKeys.Open, false);
        hatch.Set(StateKeys.Locked, true);
        Assert.Equal(Reason.Unreachable, sim.OrderMove(a, top).Why);
        Assert.Equal(Reason.Unreachable, sim.OrderMove(a, new(1, 1, 2)).Why);
        Assert.False(hatch.IsOpen);
    }

    // ---- lights ----

    [Fact]
    public void TheLampOfWhoCrawlsShinesUnderThePlates()
    {
        var sim = Bilge();
        sim.World.EntityDefs.Add(new EntityDef("lantern") { Carriable = true, LightRadius = 8, LightIntensity = 200 });
        var a = sim.Spawn("a", InBilge);
        a.Crawl = ClimbRules.Crawling;
        Assert.True(sim.Entities.GiveTo(a, sim.Entities.Create("lantern")));
        var map = sim.Lights;
        map.Ambient = 0;
        void Below()
        {
            Assert.True(map.LightAt(sim.Agents[0].Cell + new Int3(1, 0, 0)) > map.Ambient + 100);
            Assert.Equal(map.Ambient, map.LightAt(sim.Agents[0].Cell + new Int3(1, 1, 0)));
        }
        Below();
        sim.Teleport(a, new(9, 1, 3));
        Below();
        a.Crawl = null; // no matter how it comes that its head is elsewhere
        Assert.Equal(map.Ambient, map.LightAt(new Int3(10, 1, 3)));
        a.Crawl = ClimbRules.Crawling;
        Below();
        // On the plates as ever.
        sim.Teleport(a, OnPlates);
        Assert.True(map.LightAt(OnPlates + Int3.Up) > map.Ambient + 190);
    }

    // ---- putting down while taken out ----

    [Fact]
    public void WhoIsTakenOutDoesNotPutSomethingBulkyIntoThemselves()
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 6), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var a = sim.Spawn("a", new(5, 1, 3));
        var drum = sim.Entities.Create("drum");
        Assert.True(sim.Entities.GiveTo(a, drum));
        Assert.True(sim.TakeOut(a));
        sim.PutDownEverything(a);
        Assert.Equal(EntityPlacement.Cells, drum.Placement);
        Assert.NotEqual(a.Cell, drum.Cell);
        Assert.Equal(1, drum.Cell.Y);
        Assert.True(sim.BringBack(a));
        Assert.Equal(Reason.None, sim.OrderMove(a, new(1, 1, 1)).Why);
    }

    // ---- lifts ----

    private static Mover Lift(Simulation sim, Int3 low, Int3 high, int start, MoverRule rule = MoverRule.Stop) =>
        sim.Movers.Add(new MoverSpec("lift", MoverBody.Platform(2, 2, sim.World.Materials.Id("wood")), [new(low, "down"), new(high, "up")]) { Start = start, OnAgent = rule })!;

    /// <summary>A shaft at x 6 and 7, z 5 and 6, beside a block eight high, with a ladder on its wall all the way up.</summary>
    private static Simulation Shaft(int start, MoverRule rule, out Mover lift)
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(20, 0, 12), stone);
        w.SetSolidBox(new(8, 1, 0), new(20, 7, 12), stone);
        for (int y = 1; y < 8; y++) Assert.NotNull(w.Entities.SpawnOnFace("ladder", new(8, y, 5), Axis.X, FaceSide.Negative));
        var sim = new Simulation(w);
        lift = Lift(sim, new(6, 1, 5), new(6, 8, 5), start, rule);
        return sim;
    }

    /// <summary>From below a lift takes along whoever hangs on the wall of its shaft.</summary>
    [Theory]
    [InlineData(MoverRule.Stop)]
    [InlineData(MoverRule.Push)]
    public void ALiftThatComesUpPicksUpWhoIsOnALadder(MoverRule rule)
    {
        var sim = Shaft(0, rule, out var lift);
        var a = sim.Spawn("a", new(7, 4, 5));
        Assert.True(sim.Movers.GoTo(lift, "up"));
        Run(sim, 1000);
        Assert.Equal("up", lift.CurrentStop);
        Assert.Equal((new Int3(7, 8, 5), 8.0), (a.Cell, a.Y));
        Assert.Equal(Reason.None, sim.OrderMove(a, new(12, 8, 5)).Why);
    }

    /// <summary>One that comes down waits over their head until they have climbed off, and hurts nobody.</summary>
    [Theory]
    [InlineData(MoverRule.Stop, false)]
    [InlineData(MoverRule.Stop, true)]
    [InlineData(MoverRule.Push, false)]
    public void ALiftThatComesDownWaitsForWhoIsOnALadder(MoverRule rule, bool falling)
    {
        var sim = Shaft(1, rule, out var lift);
        if (falling) sim.Falls.Enabled = true;
        int crushed = 0;
        sim.Movers.Happened += e => crushed += e.Name.EndsWith("crushed") ? 1 : 0;
        var a = sim.Spawn("a", new(7, 3, 5));
        Assert.True(sim.Movers.GoTo(lift, "down"));
        Run(sim, 1000);
        Assert.Equal((new Int3(7, 3, 5), 3.0), (a.Cell, a.Y));
        Assert.Equal(5 * (long)Mover.UnitsPerCell, lift.Position.Y);
        Assert.Equal(Reason.None, sim.OrderMove(a, new(1, 1, 5)).Why);
        Run(sim, 1500);
        // (One that pushes has people end their walk outside the shaft, as anywhere.)
        Assert.Equal(new Int3(rule == MoverRule.Push ? 5 : 1, 1, 5), a.Cell);
        Assert.Equal("down", lift.CurrentStop);
        Assert.Equal(0, crushed);
    }

    /// <summary>A ladder up to where a lift stops: one steps from it onto the platform, or waits for it there.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ALadderMayEndAtALiftsStop(int start)
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(20, 0, 12), stone);
        w.SetSolidBox(new(8, 1, 0), new(20, 4, 12), stone);
        for (int y = 1; y < 5; y++) w.Entities.Spawn("free ladder", new(5, y, 5));
        var sim = new Simulation(w);
        var lift = Lift(sim, new(6, 1, 5), new(6, 5, 5), start);
        var a = sim.Spawn("a", new(4, 1, 5));
        Assert.Equal(Reason.None, sim.OrderMove(a, new(12, 5, 5)).Why);
        if (start == 1)
        {
            while (a.Y < 3.2) sim.Step();
            sim.Movers.GoTo(lift, "down"); // it leaves while they are on the ladder
        }
        for (int i = 0; i < 4000 && sim.UnderWayTo(a) != null; i++) sim.Step();
        Assert.Equal(new Int3(12, 5, 5), a.Cell);
    }

    /// <summary>What is on the plates over them is of no concern to who crawls, and so they are of none to a lift that stops there.</summary>
    [Fact]
    public void ALiftComesDownOnThePlatesOverSomebody()
    {
        var sim = Bilge();
        var a = Crawler(sim, new(6, 1, 3));
        var lift = Lift(sim, new(6, 3, 3), new(6, 5, 3), 1);
        foreach (var c in new Int3[] { new(6, 2, 3), new(7, 2, 3), new(6, 2, 4), new(7, 2, 4) }) Assert.False(sim.Structure.CellOccupied!(c));
        sim.Movers.GoTo(lift, "down");
        Run(sim, 600);
        Assert.Equal("down", lift.CurrentStop);
        Assert.Equal(new Int3(6, 1, 3), a.Cell);
    }

    /// <summary>Under an opening in the plates one stands up. A lift that closes it waits for them, or has them make room under the plates beside it.</summary>
    [Theory]
    [InlineData(MoverRule.Stop, false)]
    [InlineData(MoverRule.Push, true)]
    public void ALiftThatClosesTheWayIntoABilge(MoverRule rule, bool makesRoom)
    {
        var sim = Bilge();
        for (int x = 6; x <= 7; x++)
            for (int z = 3; z <= 4; z++) sim.World.SetFace(new(x, 2, z), Axis.Y, 0);
        var a = sim.Spawn("a", new(6, 1, 3));
        a.Crawl = ClimbRules.Crawling;
        var lift = Lift(sim, new(6, 2, 3), new(6, 5, 3), 1, rule);
        sim.Movers.GoTo(lift, "down");
        Run(sim, 900);
        Assert.Equal(makesRoom ? "down" : null, lift.CurrentStop);
        Assert.Equal(makesRoom, sim.IsCrawling(a));
        Assert.Equal(Reason.None, sim.OrderMove(a, new(10, 1, 3)).Why);
        Run(sim, 900);
        Assert.Equal(new Int3(10, 1, 3), a.Cell);
        Assert.Equal("down", lift.CurrentStop);
        // From under it nobody gets out there, and who crawls under it is not lifted either.
        Assert.Equal(Reason.None, sim.OrderMove(a, new(6, 1, 3)).Why);
        Run(sim, 900);
        Assert.True(sim.IsCrawling(a));
    }

    /// <summary>A ladder that goes along in a lift stays one: whoever holds on to it is not taken for somebody who has lost their hold.</summary>
    [Fact]
    public void ALadderOnALiftTakesItsClimberAlong()
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        w.SetSolidBox(new(0, 0, 0), new(20, 0, 12), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var lift = Lift(sim, new(6, 1, 5), new(6, 8, 5), 0);
        Assert.NotNull(w.Entities.Spawn("free ladder", new(6, 1, 5)));
        var a = sim.Spawn("a", new(6, 1, 5));
        sim.Movers.GoTo(lift, "up");
        for (int i = 0; i < 1000; i++)
        {
            sim.Step();
            Assert.Equal(lift.Position.Y / (double)Mover.UnitsPerCell, a.Y, 1.0);
        }
        Assert.Equal("up", lift.CurrentStop);
        Assert.Equal((new Int3(6, 8, 5), 8.0), (a.Cell, a.Y));
    }
}

[Collection("Timing")]
public class HeightTimingTests
{
    /// <summary>
    /// 800 piles on an upper floor that cannot come down its ladder, five hauls that would take them from anywhere, one worker. It looks again every five seconds, and the
    /// step in which it does costs a few milliseconds, once the code is optimised; it was seconds when each pile was weighed against each.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ManyPilesThatCannotComeCostLittle(bool lift)
    {
        var sim = HeightEdgeTests.ManyPiles(800, 5, lift);
        // The dearest step of a round in which it looks once; the best round, as others use the machine too. On until it is fast enough, or clearly never will be.
        double best = double.MaxValue;
        for (int round = 0; round < 3 || round < 40 && best >= 60; round++)
        {
            double worst = 0;
            for (int i = 0; i < 60 * Simulation.MaterialInterval; i++)
            {
                long start = Stopwatch.GetTimestamp();
                sim.Step();
                worst = Math.Max(worst, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
            best = Math.Min(best, worst);
        }
        Assert.True(best < 60, $"{best:0.0} ms for the dearest step");
        Assert.True(sim.LongLoadSearches >= 3);
    }
}
