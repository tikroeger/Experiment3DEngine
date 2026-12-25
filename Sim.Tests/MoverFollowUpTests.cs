using System.IO.Compression;
using System.Text;
using Sim;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>Orders through lifts that come to nothing: that they end in good time, and are told of.</summary>
public class MoverFollowUpTests
{
    private static bool Idle(Simulation sim) => !sim.ActionInProgress && sim.ActiveAgent is { } x && !sim.Movers.HasPlansInTurn(x);

    private static void Next(Simulation sim)
    {
        sim.Step();
        if (sim.Mode == TimeMode.TurnBased && Idle(sim)) sim.EndTurn();
    }

    private static Agent By(Simulation sim, string name) => sim.Agents.First(a => a.Name == name);

    /// <summary>A lift of one cell between the floors, instead of the usual one.</summary>
    private static (Simulation Sim, Mover Lift) Small(MoverSchedule schedule, int width = 1)
    {
        var (sim, big) = Lift();
        sim.Movers.Remove(big);
        var lift = sim.Movers.Add(new MoverSpec("small", MoverBody.Platform(width, 1, sim.World.Materials.Id("wood")),
            new MoverPoint[] { new(new(8 - width, 1, 5), "down"), new(new(8 - width, 6, 5), "up") }) { Schedule = schedule })!;
        return (sim, lift);
    }

    private static void TurnOf(Simulation sim, Agent a)
    {
        for (int i = 0; sim.ActiveAgent != a; i++)
        {
            Assert.True(i < 3000);
            if (sim.ActionInProgress) sim.Step();
            else sim.EndTurn();
        }
    }

    // ---- a lift one cannot get on ----

    [Theory]
    [InlineData(MoverSchedule.BackAndForth, 10, false)]
    [InlineData(MoverSchedule.BackAndForth, 1, false)]
    [InlineData(MoverSchedule.BackAndForth, 10, true)]
    [InlineData(MoverSchedule.OnDemand, 10, false)]
    public void WhoWaitsInTurnsForALiftThatIsAlwaysFullGivesUpAfterAFewRoundsOfIt(MoverSchedule schedule, int settle, bool work)
    {
        var (sim, lift) = Small(schedule);
        sim.Spawn("on", new(7, 1, 5));
        var a = sim.Spawn("a", new(3, 1, 5));
        sim.RoundSettleSteps = settle;
        sim.EnterTurnMode();
        TurnOf(sim, a);
        var news = new List<string>();
        sim.Movers.TripFailed += (x, _, why) => news.Add($"{x.Name} {why}");
        sim.WorkFailed += (x, _, why) => news.Add($"{x.Name} {why}");
        if (work) Assert.True(sim.OrderShovelUpstairs(a));
        else Assert.True(sim.OrderMove(a, new(12, 6, 5)));
        int waits = 0;
        for (int i = 0; i < 3000 && news.Count == 0; i++)
        {
            if (i % 7 == 3)
            {
                // A copy from a file goes on the same.
                var copy = Load(Save(sim));
                copy.RoundSettleSteps = settle;
                Assert.Equal(Save(sim), Save(copy));
                for (int k = 0; k < 6; k++) { Next(sim); Next(copy); Waits(); }
                Assert.Equal(Save(sim), Save(copy));
            }
            Next(sim);
            Waits();
        }
        Assert.Equal(new[] { $"a {Reason.WaitedTooLong}" }, news);
        Assert.Null(sim.UnderWayTo(a));
        Assert.Null(a.Job);
        Assert.InRange(sim.Round - waits, 5, 100);

        void Waits() => waits = waits == 0 && a.Cell.X == 6 ? sim.Round : waits;
    }

    /// <summary>Eight go up with a lift for two that stops for longer than anybody waits at a full one: they get on two by two.</summary>
    [Fact]
    public void ACrowdThatIsTakenUpBitByBitDoesNotGiveUp()
    {
        var (sim, lift) = Lift(with: s => s with { Schedule = MoverSchedule.BackAndForth, Points = s.Points.Select(p => p with { WaitTicks = 600 }).ToArray() });
        var people = Enumerable.Range(0, 8).Select(i => sim.Spawn("a" + i, new(1 + i % 4, 1, 4 + i / 4))).ToArray();
        sim.EnterTurnMode();
        var failed = new List<string>();
        sim.Movers.TripFailed += (x, _, why) => failed.Add($"{x.Name} {why}");
        var ordered = new HashSet<Agent>();
        for (int i = 0; i < 4000 && !(ordered.Count == 8 && people.All(p => sim.UnderWayTo(p) == null)); i++)
        {
            if (sim.ActiveAgent is { } now && !sim.ActionInProgress && !ordered.Contains(now))
            {
                Assert.True(sim.OrderMove(now, new(12 + now.Id % 4, 6, 4 + now.Id / 4)));
                ordered.Add(now);
            }
            Next(sim);
        }
        Assert.Empty(failed);
        Assert.All(people, p => Assert.Equal(6, p.Cell.Y));
    }

    [Theory]
    [InlineData(1, 0, false)]
    [InlineData(1, 100, false)]
    [InlineData(1, 200, false)]
    [InlineData(10, 0, false)]
    [InlineData(1, 100, true)]
    public void ADeckThatHasBecomeForbiddenIsNotWaitedForInTurns(int settle, int before, bool stairs)
    {
        var (sim, lift) = Small(MoverSchedule.BackAndForth);
        ushort stone = sim.World.Materials.Id("stone");
        var a = sim.Spawn("a", new(3, 1, 5));
        sim.RoundSettleSteps = settle;
        bool forbidden = false;
        sim.World.WayCost = (_, c) => forbidden && lift.DeckSet.Contains(c - lift.Origin) && lift.InGrid ? float.PositiveInfinity : 0;
        Run(sim, before); // the lift is somewhere else when it is waited for
        sim.EnterTurnMode();
        TurnOf(sim, a);
        var news = new List<string>();
        sim.Movers.TripFailed += (x, _, why) => news.Add($"{x.Name} {why}");
        Assert.True(sim.OrderMove(a, new(12, 6, 5)));
        forbidden = true;
        if (stairs) // a way that was not there before
            for (int x = 0; x < 9; x++)
            {
                for (int y = 1; y <= (x + 1) / 2; y++) sim.World.SetSolid(new(x, y, 10), stone);
                if (x % 2 == 0) sim.World.SetSolid(new(x, x / 2 + 1, 10), stone, CellShape.Slab);
            }
        int came = 0, round = sim.Round;
        bool here = false;
        for (int i = 0; i < 4000 && news.Count == 0 && sim.UnderWayTo(a) != null; i++)
        {
            Next(sim);
            bool now = lift.InGrid && lift.At == 0;
            if (now && !here && a.Cell == new Int3(6, 1, 5)) came++;
            here = now;
        }
        Assert.True(sim.Round - round < 100, $"{sim.Round - round} rounds");
        Assert.InRange(came, 0, 1); // it is looked at once, when it is there
        if (stairs) Assert.Equal(new Int3(12, 6, 5), a.Cell);
        else Assert.Equal(new[] { $"a {Reason.Unreachable}" }, news);
    }

    // ---- what a fall ends ----

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void WhoseLiftIsRemovedUnderThemIsToldThatTheOrderIsOver(bool turns, bool work)
    {
        var (sim, lift) = Lift();
        var a = sim.Spawn("a", new(3, 1, 5));
        if (turns) { sim.EnterTurnMode(); TurnOf(sim, a); }
        var goal = new Int3(12, 6, 5);
        Assert.True(work ? sim.OrderShovelUpstairs(a) : sim.OrderMove(a, goal));
        for (int i = 0; i < 2000 && !(sim.Movers.TripOf(a)?.Stage == TripStage.Riding && a.Y > 3); i++) Next(sim);
        Assert.False(lift.InGrid);
        var copy = Load(Save(sim));
        var news = new List<string>[] { new(), new() };
        foreach (var (s, k) in new[] { (sim, 0), (copy, 1) })
        {
            s.Movers.TripFailed += (x, to, why) => news[k].Add($"walk {x.Name} {to == goal} {why}");
            s.WorkFailed += (x, _, why) => news[k].Add($"work {x.Name} {why}");
            s.Movers.Remove(s.Movers.Find("lift")!);
        }
        for (int i = 0; i < 300; i++)
        {
            Next(sim);
            Next(copy);
            if (news[0].Count > 0 && i % 20 == 0) Assert.Equal(Save(sim), Save(copy));
        }
        Assert.Equal(news[0], news[1]);
        // In real time it looks for another way in the same tick, before it falls, and finds none.
        Assert.Equal((work ? "work a " : "walk a True ") + (!turns ? Reason.Unreachable : work ? Reason.Cancelled : Reason.Falling), Assert.Single(news[0]));
        Assert.Equal(1, a.Cell.Y);
        Assert.Null(sim.UnderWayTo(a));
    }

    /// <summary>The news waits in a queue of the movers: a save in between holds it.</summary>
    [Fact]
    public void ThatAFallHasEndedAnOrderIsToldAfterALoadToo()
    {
        var (sim, lift) = Lift();
        var a = sim.Spawn("a", new(3, 1, 5));
        sim.EnterTurnMode();
        TurnOf(sim, a);
        Assert.True(sim.OrderMove(a, new(12, 6, 5)));
        for (int i = 0; i < 2000 && !(sim.Movers.TripOf(a)?.Stage == TripStage.Riding && a.Y > 3); i++) Next(sim);
        int told = 0, toldLater = 0;
        byte[]? file = null;
        sim.Movers.TripFailed += (_, _, _) => told++;
        sim.Falls.Started += _ => file ??= Save(sim);
        sim.Movers.Remove(lift);
        for (int i = 0; i < 100 && told == 0; i++) Next(sim);
        Assert.NotNull(file);
        var later = Load(file!);
        later.Movers.TripFailed += (_, _, why) => { Assert.Equal(Reason.Falling, why); toldLater++; };
        for (int i = 0; i < 200; i++) Next(later);
        Assert.Equal((1, 1), (told, toldLater));
    }

    [Fact]
    public void WhoHasToStepAsideForSomethingFallingWhileWaitingIsToldToo()
    {
        var (sim, lift) = Lift(with: s => s with { Speed = 200 }); // it takes its time
        var a = sim.Spawn("a", new(3, 1, 5));
        _ = sim.Falls;
        Assert.True(sim.Movers.GoTo(lift, "up"));
        Until(sim, () => lift.InGrid && lift.At == 1);
        Assert.True(sim.OrderMove(a, new(12, 6, 5)));
        Until(sim, () => sim.Movers.TripOf(a)?.Stage == TripStage.Waiting);
        var news = new List<string>();
        sim.Movers.TripFailed += (x, _, why) => news.Add($"{x.Name} {why}");
        Assert.NotNull(sim.World.Entities.Spawn("crate", a.Cell + new Int3(0, 4, 0)));
        Until(sim, () => news.Count > 0, 300);
        Run(sim, 60);
        Assert.Equal(new[] { $"a {Reason.Cancelled}" }, news);
        Assert.Null(sim.UnderWayTo(a));
    }

    /// <summary>A platform that pushes comes through where somebody is on the way to the lift: the order ends there, and they are told.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhoIsPushedOnTheWayToALiftIsToldThatTheOrderIsOver(bool work)
    {
        int cut = 0;
        for (int delay = 0; delay < 240; delay += 8)
        {
            var (sim, _) = Lift();
            var pusher = sim.Movers.Add(new MoverSpec("pusher", MoverBody.Block(new(1, 2, 3), sim.World.Materials.Id("wood")),
                new MoverPoint[] { new(new(3, 1, 1), "north"), new(new(3, 1, 12), "south") }) { OnAgent = MoverRule.Push, MaxHoldTicks = 0 })!;
            var a = sim.Spawn("a", new(0, 1, 7));
            Assert.True(sim.Movers.GoTo(pusher, "south"));
            Run(sim, delay);
            var news = new List<string>();
            sim.Movers.TripFailed += (x, _, why) => news.Add($"walk {why}");
            sim.WorkFailed += (x, _, why) => news.Add($"work {why}");
            sim.WorkCompleted += (_, _) => news.Add("done");
            Assert.True(work ? sim.OrderShovelUpstairs(a) : sim.OrderMove(a, new(12, 6, 5)));
            for (int i = 0; i < 6000 && news.Count == 0 && (a.Job != null || sim.UnderWayTo(a) != null || a.Path != null); i++) sim.Step();
            Run(sim, 5);
            if (work || a.Cell != new Int3(12, 6, 5)) Assert.Single(news); // there, or told why not
            else Assert.Empty(news);
            if (news.Count > 0 && news[0] != "done") cut++;
        }
        Assert.True(cut > 0);
    }

    // ---- a deck that was part of the way ----

    /// <summary>
    /// A ditch, too wide to step across, that only the deck of a lift bridges while it is down; and stairs that lead down from the upper floor on
    /// the far side, so that one gets across with a ride as well.
    /// </summary>
    internal static (Simulation Sim, Mover Lift) Ditch()
    {
        var (sim, lift) = Lift();
        var w = sim.World;
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(6, 0, 0), new(7, 0, 23), MaterialTable.Air);
        for (int x = 0; x < 11; x++)
        {
            for (int y = 1; y < 6; y++) w.SetSolid(new(8 + x, y, 21), MaterialTable.Air);
            int up = (11 - x) / 2; // from (8, 6) down to (18, 1)
            for (int y = 1; y <= up; y++) w.SetSolid(new(8 + x, y, 21), stone);
            if (x % 2 == 0) w.SetSolid(new(8 + x, up + 1, 21), stone, CellShape.Slab);
        }
        return (sim, lift);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void WhoseWayLedOverADeckThatHasLeftTakesTheLift(bool turns, bool work)
    {
        var (sim, lift) = Ditch();
        var a = sim.Spawn("a", new(0, 1, 14));
        a.MaxActionPoints = 40; // in turns, enough for all of the way on foot
        if (turns) { sim.EnterTurnMode(); TurnOf(sim, a); }
        var goal = new Int3(9, 1, 5);
        if (work) sim.World.SetFill(goal, sim.World.Materials.Id("snow"), 200);
        var news = new List<string>();
        sim.Movers.TripFailed += (x, _, why) => news.Add($"walk {x.Name} {why}");
        sim.WorkFailed += (x, _, why) => news.Add($"work {x.Name} {why}");
        sim.WorkCompleted += (x, _) => news.Add($"done {x.Name}");
        Assert.True(work ? sim.OrderShovel(a, goal) : sim.OrderMove(a, goal));
        Assert.Null(sim.Movers.TripOf(a)); // on foot
        Assert.True(sim.Movers.GoTo(lift, "up"));
        Until(sim, () => !lift.InGrid && a.Path != null);
        Assert.True(a.Cell.X < 5); // it leaves before anybody is on it
        for (int i = 0; i < 6000 && (a.Path != null || a.Job != null || sim.UnderWayTo(a) != null); i++)
        {
            if (i % 40 == 0)
            {
                var copy = Load(Save(sim));
                for (int k = 0; k < 10; k++) { Next(sim); Next(copy); }
                Assert.Equal(Save(sim), Save(copy));
            }
            Next(sim);
        }
        Assert.Equal(work ? new[] { "done a" } : Array.Empty<string>(), news);
        if (!work) Assert.Equal(goal, a.Cell);
        Assert.True(a.Cell.X >= 8);
    }

    // ---- the place on the deck that is foretold ----

    /// <summary>A deck of three cells in a row, whose middle one nobody enters, or only if they must: whoever gets on stays on this side of it, and the preview knows.</summary>
    [Theory]
    [InlineData(float.PositiveInfinity, false)]
    [InlineData(float.PositiveInfinity, true)]
    [InlineData(50f, false)]
    [InlineData(0f, false)]
    [InlineData(0f, true)]
    public void ThePreviewNamesThePlaceOnTheDeckThatIsTaken(float cost, bool away)
    {
        var w = Floor();
        w.SetSolidBox(new(8, 5, 0), new(20, 5, 20), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var lift = sim.Movers.Add(new MoverSpec("lift", MoverBody.Platform(3, 1, w.Materials.Id("wood")),
            new MoverPoint[] { new(new(5, 1, 2), "down"), new(new(5, 6, 2), "up") }))!;
        w.WayCost = (_, c) => c == new Int3(6, 1, 2) ? cost : 0;
        var a = sim.Spawn("a", new(2, 1, 2));
        if (away)
        {
            Assert.True(sim.Movers.GoTo(lift, "up"));
            Until(sim, () => lift.InGrid && lift.At == 1);
        }
        Assert.True(sim.PreviewMove(a, new(12, 6, 2), out var route));
        var then = route!.Ride!.Then!;
        Assert.True(sim.OrderMove(a, new(12, 6, 2)));
        Until(sim, () => sim.Movers.TripOf(a)?.Stage == TripStage.Riding && a.Path == null);
        Assert.Equal(cost > 0 ? new Int3(0, 0, 0) : new Int3(2, 0, 0), a.Cell - lift.Origin);
        Assert.Equal(new Int3(5, 6, 2) + (a.Cell - lift.Origin), then.Cells[0]);
    }

    /// <summary>Costs at random on the deck, below and where it arrives: the preview names the place that is taken.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThePreviewAndTheRideAgreeWhateverTheDeckCosts(bool away)
    {
        int rides = 0, costly = 0;
        for (int seed = 0; seed < 150; seed++)
        {
            var r = new Random(seed);
            var w = Floor();
            w.SetSolidBox(new(8, 5, 0), new(20, 5, 20), w.Materials.Id("stone"));
            var sim = new Simulation(w);
            int width = r.Next(1, 3);
            var lift = sim.Movers.Add(new MoverSpec("lift", MoverBody.Platform(3, width, w.Materials.Id("wood")),
                new MoverPoint[] { new(new(5, 1, 2), "down"), new(new(5, 6, 2), "up") }))!;
            var costs = new Dictionary<Int3, float>();
            foreach (int y in new[] { 1, 6 })
                for (int x = 5; x < 8; x++)
                    for (int z = 2; z < 2 + width; z++)
                        if (r.Next(3) == 0) costs[new(x, y, z)] = r.Next(2) == 0 ? float.PositiveInfinity : r.Next(1, 60);
            w.WayCost = (_, c) => costs.GetValueOrDefault(c);
            var a = sim.Spawn("a", new(2, 1, r.Next(1, 4)));
            if (away)
            {
                Assert.True(sim.Movers.GoTo(lift, "up"));
                Until(sim, () => lift.InGrid && lift.At == 1);
            }
            var goal = new Int3(12, 6, 2);
            if (!sim.PreviewMove(a, goal, out var route)) continue;
            Assert.True(sim.OrderMove(a, goal));
            for (int i = 0; i < 2000 && sim.Movers.TripOf(a) != null && !(sim.Movers.TripOf(a)?.Stage == TripStage.Riding && a.Path == null); i++) sim.Step();
            if (sim.Movers.TripOf(a) == null) continue; // no place that suits
            rides++;
            if (costs.Count > 0) costly++;
            Assert.True(new Int3(5, 6, 2) + (a.Cell - lift.Origin) == route!.Ride!.Then!.Cells[0], $"seed {seed}: on {a.Cell - lift.Origin}, said {route.Ride.Then.Cells[0]}, costs {string.Join(", ", costs)}");
        }
        Assert.True(costly > 40, $"{costly} of {rides}");
    }

    // ---- old files ----

    /// <summary>
    /// A file of 64dda27, which wrote trips in the layout before this one (version 5): in the second round somebody is getting on the lift to clear
    /// snow upstairs, somebody waits upstairs to come down, and somebody is walking to the lift. They all get where they got to there.
    /// </summary>
    [Fact]
    public void AFileOfTheVersionBeforeWithTripsInItGoesOn()
    {
        using var save = typeof(MoverFollowUpTests).Assembly.GetManifestResourceStream("movers-64dda27.save")!;
        using var copy = new MemoryStream();
        save.CopyTo(copy);
        byte[] file = copy.ToArray();
        using var plain = new MemoryStream();
        using (var unpack = new GZipStream(new MemoryStream(file), CompressionMode.Decompress)) unpack.CopyTo(plain);
        byte[] key = Encoding.UTF8.GetBytes(MoverSim.StateKey);
        Assert.Equal(5, BitConverter.ToInt32(plain.ToArray(), plain.ToArray().AsSpan().IndexOf(key) + key.Length));

        var sim = Load(file);
        Assert.Equal((TimeMode.TurnBased, 2), (sim.Mode, sim.Round));
        Assert.Equal((TripStage.Boarding, TripStage.Waiting, TripStage.Walking),
            (sim.Movers.TripOf(By(sim, "worker"))?.Stage, sim.Movers.TripOf(By(sim, "down"))?.Stage, sim.Movers.TripOf(By(sim, "far"))?.Stage));
        Assert.True(By(sim, "worker").Job?.Away);
        Assert.Equal(Save(sim), Save(Load(Save(sim))));
        var news = new List<string>();
        sim.Movers.TripFailed += (x, _, why) => news.Add($"{x.Name} {why}");
        sim.WorkFailed += (x, _, why) => news.Add($"{x.Name} {why}");
        sim.WorkCompleted += (x, _) => news.Add($"{x.Name} done");
        for (int i = 0; i < 6000; i++) Next(sim);
        Assert.Equal(new[] { "worker done" }, news);
        Assert.Equal((new Int3(12, 6, 5), new Int3(14, 6, 11), new Int3(2, 1, 2), new Int3(12, 6, 8)),
            (By(sim, "walker").Cell, By(sim, "worker").Cell, By(sim, "down").Cell, By(sim, "far").Cell));
    }
}

internal static class MoverFollowUpOrders
{
    /// <summary>Work on the upper floor: some snow to clear.</summary>
    public static OrderResult OrderShovelUpstairs(this Simulation sim, Agent a)
    {
        sim.World.SetFill(new(12, 6, 5), sim.World.Materials.Id("snow"), 200);
        return sim.OrderShovel(a, new(12, 6, 5));
    }
}
