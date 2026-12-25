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
    private static EntityDefTable Defs()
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

    private static Simulation LoadedAs(Simulation sim)
    {
        var bytes = Save(sim);
        var loaded = new Simulation(new World(MaterialTable.CreateDefault(), Defs()));
        WorldSerializer.LoadInto(loaded.World, new MemoryStream(bytes));
        Assert.Equal(bytes, Save(loaded));
        return loaded;
    }

    private static byte[] Save(Simulation sim)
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
