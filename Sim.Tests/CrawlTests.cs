using Sim;

namespace Sim.Tests;

/// <summary>Tight spaces: places one cell high (<see cref="Agent.Crawl"/>), and gangways one cell wide.</summary>
public class CrawlTests
{
    /// <summary>
    /// Two rooms on stone, x 1-5 and x 12-16, joined at (6..11, z 3) by a duct one cell high, and with <paramref name="round"/> far off by a passage one can stand in at z 40.
    /// Over the duct runs a corridor with a door of its own.
    /// </summary>
    private static Simulation Rooms(bool round = false)
    {
        var defs = EntityTestWorld.Defs();
        defs.Add(new EntityDef("ballast") { Carriable = true, Weight = 5, Stack = 50 });
        defs.Add(new EntityDef("grille") { FaceMounted = true, BlocksMovement = true, Openable = true, PassableWhenOpen = true, Verbs = new VerbDef[] { new(VerbNames.Open, 0.4, 1), new(VerbNames.Close, 0.4, 1) } });
        defs.Add(new EntityDef("ladder") { Climb = ClimbRules.Ladder });
        var w = new World(MaterialTable.CreateDefault(), defs);
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(17, 6, 42), stone);
        w.SetSolidBox(new(1, 1, 1), new(5, 5, 41), 0);
        w.SetSolidBox(new(12, 1, 1), new(16, 5, 41), 0);
        w.SetSolidBox(new(6, 1, 3), new(11, 1, 3), 0);
        w.SetSolidBox(new(6, 3, 3), new(11, 4, 3), 0);
        if (round) w.SetSolidBox(new(6, 1, 40), new(11, 2, 40), 0);
        return new Simulation(w);
    }

    private static readonly Int3 West = new(2, 1, 3), East = new(15, 1, 3);

    private static int Walk(Simulation sim, Agent a, int most = 3000)
    {
        int ticks = 0;
        while (a.Moving && ticks++ < most) sim.Step();
        Assert.False(a.Moving);
        return ticks;
    }

    private static byte[] Save(Simulation sim)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(sim.World, ms);
        return ms.ToArray();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyWhoCrawlsGetsThroughAndSlowly(bool turns)
    {
        var sim = Rooms();
        var w = sim.World;
        var a = sim.Spawn("a", West);
        a.MaxActionPoints = 1000;
        Assert.True(Nav.IsCrawlway(w, new(8, 1, 3)));
        Assert.False(Nav.IsCrawlway(w, West) || Nav.IsCrawlway(w, new(8, 3, 3)) || Nav.IsCrawlway(w, new(8, 2, 3)));
        Assert.Equal(Reason.Unreachable, sim.OrderMove(a, East).Why);
        Assert.Equal(Reason.CannotCrawl, sim.WhyNotCrawl(a, new(8, 1, 3)));
        a.Crawl = ClimbRules.Crawling;
        Assert.Equal(Reason.None, sim.WhyNotCrawl(a, new(8, 1, 3)));
        if (turns)
        {
            sim.EnterTurnMode();
            Assert.Equal(7 * 2 + 6 * 6, sim.PathCost(a, East));
        }
        Assert.True(sim.PreviewMove(a, East, out var route).Accepted);
        Assert.True(sim.OrderMove(a, East).Accepted);
        int ticks = Walk(sim, a);
        Assert.Equal(East, a.Cell);
        Assert.InRange(ticks, route!.Seconds * 60 - 3, route.Seconds * 60 + 3);
        Assert.InRange(route.Seconds * a.Speed, 7 + 18 - 0.01, 7 + 18 + 0.01);
    }

    [Fact]
    public void ALoadIsTooMuchButNobodyIsShutIn()
    {
        var sim = Rooms();
        var a = sim.Spawn("a", West);
        a.Crawl = ClimbRules.Crawling;
        var one = sim.Entities.Create("ballast");
        Assert.True(sim.Entities.GiveTo(a, one));
        Assert.True(sim.PreviewMove(a, East, out _).Accepted);
        one.Set(StateKeys.Count, 2);
        Assert.Equal(Reason.TooHeavy, sim.WhyNotCrawl(a, new(6, 1, 3)));
        Assert.Equal(Reason.Unreachable, sim.OrderMove(a, East).Why);
        one.Set(StateKeys.Count, 1);
        Assert.True(sim.OrderMove(a, new(8, 1, 3)).Accepted); // one can stop in there
        Walk(sim, a);
        Assert.True(sim.IsCrawling(a));
        one.Set(StateKeys.Count, 4);
        Assert.True(sim.OrderMove(a, West).Accepted);
        Walk(sim, a);
        Assert.False(sim.IsCrawling(a));
        // What is let go of in there lies there.
        one.Set(StateKeys.Count, 1);
        sim.OrderMove(a, new(8, 1, 3));
        Walk(sim, a);
        Assert.True(sim.Drop(a, one));
        Assert.Equal(new Int3(8, 1, 3), one.Cell);
    }

    [Fact]
    public void AWayRoundIsTakenIfItIsShorterAndWithALoad()
    {
        var sim = Rooms(round: true);
        var a = sim.Spawn("a", new(2, 1, 20));
        a.Crawl = ClimbRules.Crawling;
        Assert.True(sim.PreviewMove(a, new(15, 1, 3), out var low).Accepted);
        Assert.Contains(new Int3(8, 1, 3), low!.Cells);
        Assert.True(sim.PreviewMove(a, new(15, 1, 38), out var high).Accepted);
        Assert.Contains(new Int3(8, 1, 40), high!.Cells);
        sim.Entities.GiveTo(a, sim.Entities.Create("ballast"));
        sim.Entities.HeldBy(a)[0].Set(StateKeys.Count, 2);
        Assert.True(sim.PreviewMove(a, new(15, 1, 3), out var round).Accepted);
        Assert.Contains(new Int3(8, 1, 40), round!.Cells);
        // The crew thinks of it too: it takes as much as gets through, not as much as it can lift.
        var b = Rooms();
        var worker = b.Spawn("w", West);
        worker.Crawl = ClimbRules.Crawling;
        b.World.Entities.PlaceInCells(b.Entities.Create("ballast"), new(2, 1, 5));
        b.Entities.All.Single(e => e.Def.Name == "ballast").Set(StateKeys.Count, 3);
        b.Crew.Enlist(worker);
        var haul = b.Crew.Add(b.World.EntityDefs["ballast"], 3, new Int3(2, 1, 5), new Int3(14, 1, 5));
        for (int i = 0; i < 20000 && b.Crew.Hauls.Count > 0; i++) b.Step();
        Assert.Equal(3, haul.Brought);
    }

    [Fact]
    public void WhatIsAboveIsNotInTheWayAndWhatIsBeforeItIs()
    {
        var sim = Rooms();
        var w = sim.World;
        var a = sim.Spawn("a", West);
        a.Crawl = ClimbRules.Crawling;
        // A thin ceiling with a shut door on it, right above.
        w.SetSolidBox(new(6, 2, 3), new(11, 2, 3), 0);
        for (int x = 6; x <= 11; x++) w.SetFace(new(x, 2, 3), Axis.Y, w.Materials.Id("stone"));
        var above = w.Entities.SpawnOnFace("door", new(9, 2, 3), Axis.X)!;
        above.Set(StateKeys.Locked, true);
        Assert.True(sim.PreviewMove(a, East, out _).Accepted);
        above.Set(StateKeys.Locked, false);
        // A grille in the duct is opened on the way.
        var grille = w.Entities.SpawnOnFace("grille", new(8, 1, 3), Axis.X)!;
        Assert.True(sim.OrderMove(a, East).Accepted);
        Walk(sim, a);
        Assert.Equal(East, a.Cell);
        Assert.True(grille.IsOpen);
        Assert.False(above.IsOpen);
        w.SetFace(new(9, 1, 3), Axis.X, w.Materials.Id("stone"));
        Assert.Equal(Reason.Unreachable, sim.OrderMove(a, West).Why);
    }

    [Fact]
    public void OneWorksInThereButNobodyIsSentThereToStandAbout()
    {
        var sim = Rooms();
        var lever = sim.Entities.Spawn("ballast", new(11, 1, 3))!;
        Assert.NotNull(lever);
        var crew = Enumerable.Range(0, 4).Select(i => sim.Spawn("c" + i, new(1 + i, 1, 6))).ToList();
        foreach (var c in crew) c.Crawl = ClimbRules.Crawling;
        Assert.Equal(4, sim.OrderGroupMove(crew, new(5, 1, 3)));
        for (int i = 0; i < 1000; i++) sim.Step();
        Assert.All(crew, c => Assert.False(sim.IsCrawling(c)));
        Assert.True(sim.OrderMove(crew[0], new(9, 1, 3)).Accepted);
        Walk(sim, crew[0]);
        Assert.Equal(0.6, sim.EyesOf(crew[0]).Y - crew[0].Y, 6);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void SearchesAgreeWithThePlainOnes(int seed)
    {
        var r = new Random(seed);
        for (int round = 0; round < 12; round++)
        {
            var sim = Rooms(round % 2 == 0);
            var w = sim.World;
            ushort stone = w.Materials.Id("stone");
            for (int i = 0; i < 25; i++) w.SetSolid(new(r.Next(1, 17), r.Next(1, 4), r.Next(1, 9)), stone, r.Next(3) == 0 ? CellShape.Slab : CellShape.Full);
            for (int i = 0; i < 20; i++) w.SetFace(new(r.Next(1, 17), r.Next(1, 4), r.Next(1, 9)), (Axis)r.Next(3), stone);
            for (int i = 0; i < 6; i++) w.SetFill(new(r.Next(1, 17), 1, r.Next(1, 9)), w.Materials.Id("snow"), (byte)r.Next(1, 120));
            for (int i = 0; i < 4; i++) w.Entities.SpawnOnFace(r.Next(2) == 0 ? "door" : "grille", new(r.Next(2, 16), 1, r.Next(1, 9)), Axis.X);
            for (int i = 0; i < 3; i++) w.Entities.Spawn("ladder", new(r.Next(1, 6), r.Next(1, 4), r.Next(1, 9)));
            w.SetSolid(West, 0); w.SetSolid(West + Int3.Up, 0); w.SetFace(West + Int3.Up, Axis.Y, 0);
            var a = sim.Spawn("a", West);
            a.Crawl = ClimbRules.Crawling;
            if (round % 3 == 0) a.Leap = new LeapRules();
            var froms = new List<Int3> { West };
            for (int i = 0; i < 60; i++) if (new Int3(r.Next(1, 17), r.Next(1, 4), r.Next(1, 9)) is var c && Nav.IsStandable(w, c, mover: a)) froms.Add(c);
            foreach (var from in froms.Take(8))
            {
                sim.Teleport(a, from);
                foreach (var to in froms.TakeLast(8)) Assert.Equal(NavCellsTests.PlainPath(w, from, to, 20000, 0, a), Nav.FindPath(w, from, to, mover: a));
                Assert.Equal(NavCellsTests.PlainCosts(w, from, 60, a).ToList(), sim.WalkCosts(from, 60, a, 20000).ToList());
            }
        }
    }

    [Fact]
    public void SavedInAnyTickItGoesOnTheSameAndADamagedBlockIsRefused()
    {
        var sim = Rooms();
        var a = sim.Spawn("a", West);
        Assert.DoesNotContain(sim.World.CollectState(), b => b.Key == "simulation.crawls");
        a.Crawl = new() { Cost = 4, Points = 9, MostWeight = 2 };
        sim.OrderMove(a, East);
        for (int tick = 0; tick < 600; tick += 13)
        {
            var file = Save(sim);
            var other = Rooms();
            WorldSerializer.LoadInto(other.World, new MemoryStream(file));
            Assert.Equal(file, Save(other));
            Assert.Equal(a.Crawl, other.Agents[0].Crawl);
            for (int i = 0; i < 13; i++) { sim.Step(); other.Step(); }
            Assert.Equal(Save(sim), Save(other));
        }
        var blocks = sim.World.CollectState();
        byte[] good = blocks.Single(b => b.Key == "simulation.crawls").Bytes, before = Save(sim);
        int refused = 0;
        for (int i = 0; i <= 2 * good.Length; i++)
        {
            var bytes = i <= good.Length ? good[..Math.Min(i, good.Length)] : good.Select((b, n) => n == i - good.Length - 1 ? (byte)(b ^ 0xFF) : b).ToArray();
            byte[] damaged = OldFormats.Write(sim.World, 5, blocks.Select(b => b.Key == "simulation.crawls" ? (b.Key, b.Version, bytes) : b).ToArray());
            if (Record.Exception(() => WorldSerializer.LoadInto(sim.World, new MemoryStream(damaged))) is { } ex)
            {
                Assert.IsType<InvalidDataException>(ex);
                Assert.Equal(before, Save(sim));
                refused++;
            }
            else WorldSerializer.LoadInto(sim.World, new MemoryStream(before));
        }
        Assert.True(refused > good.Length, $"{refused}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhoMeetInAGangwayOneCellWideGetPastEachOther(bool low)
    {
        // Standing height: the duct opened up by one.
        for (int crowd = 1; crowd <= 4; crowd++)
        {
            var sim = Rooms();
            if (!low) sim.World.SetSolidBox(new(6, 2, 3), new(11, 2, 3), 0);
            var there = Enumerable.Range(0, crowd).Select(i => sim.Spawn("t" + i, new(1 + i, 1, 3))).ToList();
            var back = Enumerable.Range(0, crowd).Select(i => sim.Spawn("b" + i, new(16 - i, 1, 3))).ToList();
            foreach (var a in sim.Agents) a.Crawl = ClimbRules.Crawling;
            // One stands in the middle and stays there.
            var stands = sim.Spawn("s", new(9, 1, 3));
            stands.Crawl = ClimbRules.Crawling;
            for (int i = 0; i < crowd; i++)
            {
                Assert.True(sim.OrderMove(there[i], new(16 - i, 1, 6)).Accepted);
                Assert.True(sim.OrderMove(back[i], new(1 + i, 1, 6)).Accepted);
            }
            int ticks = 0;
            while (sim.Agents.Any(a => a.Moving) && ticks++ < 6000) sim.Step();
            Assert.True(ticks < (low ? 5000 : 1500), $"{crowd}: {ticks}");
            for (int i = 0; i < crowd; i++) Assert.Equal((new Int3(16 - i, 1, 6), new Int3(1 + i, 1, 6)), (there[i].Cell, back[i].Cell));
            Assert.Equal(new Int3(9, 1, 3), stands.Cell);
        }
    }

    [Fact]
    public void WhoIsInTheDuctGoesFirst()
    {
        var sim = Rooms();
        var one = sim.Spawn("one", new(4, 1, 3));
        var two = sim.Spawn("two", new(14, 1, 3));
        foreach (var a in sim.Agents) a.Crawl = ClimbRules.Crawling;
        sim.OrderMove(one, new(15, 1, 5));
        for (int i = 0; i < 60; i++) sim.Step();
        Assert.True(sim.IsCrawling(one));
        sim.OrderMove(two, new(2, 1, 5));
        for (int i = 0; (one.Moving || two.Moving) && i < 3000; i++)
        {
            sim.Step();
            Assert.False(sim.IsCrawling(one) && sim.IsCrawling(two));
        }
        Assert.Equal((new Int3(15, 1, 5), new Int3(2, 1, 5)), (one.Cell, two.Cell));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThroughAHatchAndDownALadderIntoTheBilge(bool turns)
    {
        // Plates at 2 over a bilge one cell high, x 1 to 9; a hatch with a ladder under it at each end.
        var defs = LadderTests.Defs();
        var w = new World(MaterialTable.CreateDefault(), defs);
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(10, 1, 4), stone);
        w.SetSolidBox(new(1, 1, 2), new(9, 1, 2), 0);
        for (int x = 2; x <= 8; x++) w.SetFace(new(x, 2, 2), Axis.Y, stone);
        w.SetSolidBox(new(5, 2, 0), new(5, 4, 4), stone); // nothing but the bilge leads to the other side
        var hatches = new List<Entity>();
        foreach (int x in new[] { 1, 9 })
        {
            Assert.NotNull(w.Entities.Spawn("free ladder", new(x, 1, 2)));
            hatches.Add(w.Entities.SpawnOnFace("hatch", new(x, 2, 2), Axis.Y)!);
        }
        var sim = new Simulation(w);
        var a = sim.Spawn("a", new(3, 2, 3));
        a.MaxActionPoints = 200;
        var far = new Int3(7, 2, 3);
        if (turns) sim.EnterTurnMode();
        Assert.Equal(Reason.Unreachable, sim.OrderMove(a, far).Why);
        a.Crawl = ClimbRules.Crawling;
        Assert.Equal(NavCellsTests.PlainPath(w, a.Cell, far, 20000, 0, a), Nav.FindPath(w, a.Cell, far, mover: a));
        Assert.True(sim.OrderMove(a, far).Accepted);
        Walk(sim, a);
        Assert.Equal(far, a.Cell);
        Assert.All(hatches, h => Assert.True(h.IsOpen));
        // Shut and locked above somebody they are shut in.
        Assert.True(sim.OrderMove(a, new(6, 1, 2)).Accepted);
        Walk(sim, a);
        foreach (var h in hatches) { h.Set(StateKeys.Open, false); h.Set(StateKeys.Locked, true); }
        Assert.Equal(Reason.Unreachable, sim.OrderMove(a, far).Why);
        Assert.True(sim.OrderMove(a, new(1, 1, 2)).Accepted);
        Walk(sim, a);
        hatches[0].Set(StateKeys.Locked, false);
        Assert.True(sim.OrderMove(a, new(3, 2, 3)).Accepted);
        Walk(sim, a);
        Assert.Equal(new Int3(3, 2, 3), a.Cell);
    }

    [Fact]
    public void InTurnsTheWayLeadsThroughWhoStandsThere()
    {
        var sim = Rooms();
        sim.World.SetSolidBox(new(6, 2, 3), new(11, 2, 3), 0);
        var a = sim.Spawn("a", West);
        sim.Spawn("s", new(9, 1, 3)).Initiative = -1;
        a.MaxActionPoints = 100;
        sim.EnterTurnMode();
        Assert.True(sim.OrderMove(a, East).Accepted);
        Walk(sim, a);
        Assert.Equal(East, a.Cell);
    }
}
