using Sim;
using Xunit;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>In turns: a lift that serves people is not full however crowded it looks, and a walk that was cut short by the points leads on.</summary>
public class MoverServedTests
{
    private static bool Idle(Simulation sim) => !sim.ActionInProgress && sim.ActiveAgent is { } x && !sim.Movers.HasPlansInTurn(x);

    private static void Next(Simulation sim)
    {
        sim.Step();
        if (sim.Mode == TimeMode.TurnBased && Idle(sim)) sim.EndTurn();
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

    /// <summary>What comes from a file goes on the same.</summary>
    private static void LoadsTheSame(Simulation sim, int steps = 6)
    {
        var copy = Load(Save(sim));
        (copy.RoundSettleSteps, copy.Movers.InTurns.RoundsToWait) = (sim.RoundSettleSteps, sim.Movers.InTurns.RoundsToWait);
        Assert.Equal(Save(sim), Save(copy));
        for (int k = 0; k < steps; k++) { Next(sim); Next(copy); }
        Assert.Equal(Save(sim), Save(copy));
    }

    private static List<string> News(Simulation sim)
    {
        var news = new List<string>();
        sim.Movers.TripFailed += (x, _, why) => news.Add($"{x.Name} {why}");
        sim.WorkFailed += (x, _, why) => news.Add($"{x.Name} {why}");
        return news;
    }

    /// <summary>A lift of one cell with these stops, at x 7, z 5, and an upper floor at y 6 from x 8 on.</summary>
    private static (Simulation Sim, Mover Lift) Small(MoverSchedule schedule, int wait, params (int Y, string Name)[] stops)
    {
        var (sim, big) = Lift();
        sim.Movers.Remove(big);
        var spec = new MoverSpec("small", MoverBody.Platform(1, 1, sim.World.Materials.Id("wood")), stops.Select(s => new MoverPoint(new(7, s.Y, 5), s.Name, wait)).ToArray()) { Schedule = schedule };
        return (sim, sim.Movers.Add(spec)!);
    }

    /// <summary>Twelve want up and twelve down, four of them waiting at a time; the last to come waits below for many rounds in which others are served.</summary>
    [Theory]
    [InlineData(MoverSchedule.OnDemand, false)]
    [InlineData(MoverSchedule.BackAndForth, false)]
    [InlineData(MoverSchedule.OnDemand, true)]
    public void WhoWaitsWhileOthersGetOffAndOnIsTakenAlongInTheEnd(MoverSchedule schedule, bool saves)
    {
        var (sim, _) = Small(schedule, 120, (1, "down"), (6, "up"));
        var ups = Enumerable.Range(0, 12).Select(i => sim.Spawn("u" + i, new(2 + i % 3, 1, 1 + i / 3))).ToList();
        var downs = Enumerable.Range(0, 12).Select(i => sim.Spawn("d" + i, new(10 + i % 3, 6, 1 + i / 3))).ToList();
        var last = sim.Spawn("last", new(4, 1, 5));
        foreach (var a in sim.Agents) a.MaxActionPoints = 40;
        sim.RoundSettleSteps = 10;
        sim.EnterTurnMode();
        var news = News(sim);
        var had = new HashSet<Agent>();
        for (int i = 0; i < 6000 && !(had.Contains(last) && sim.UnderWayTo(last) == null); i++)
        {
            if (saves && i % 97 == 50) LoadsTheSame(sim);
            if (sim.ActiveAgent is { } x && !sim.ActionInProgress && !sim.Movers.HasPlansInTurn(x))
            {
                int k = ups.Contains(x) ? ups.IndexOf(x) : downs.IndexOf(x);
                if (x == last && had.Add(x)) Assert.True(sim.OrderMove(x, new(12, 6, 12)));
                else if (ups.Contains(x) && had.Contains(last) && Waiting(ups, 1) < 4 && had.Add(x)) sim.OrderMove(x, new(14 + k % 3, 6, 8 + k / 3));
                else if (downs.Contains(x) && Waiting(downs, 6) < 4 && had.Add(x)) sim.OrderMove(x, new(1 + k % 3, 1, 10 + k / 3));
                else sim.EndTurn();
            }
            sim.Step();
        }
        Assert.DoesNotContain(news, n => n.EndsWith(Reason.WaitedTooLong.ToString()));
        Assert.Equal(new Int3(12, 6, 12), last.Cell);

        int Waiting(List<Agent> some, int y) => some.Count(a => a.Cell.Y == y && sim.UnderWayTo(a) != null);
    }

    /// <summary>The lift stops here for many rounds, and who is on it is only passing through.</summary>
    [Fact]
    public void WhoRidesThroughAStopDoesNotSendAwayThoseWhoWaitThere()
    {
        var (sim, lift) = Small(MoverSchedule.BackAndForth, 900, (1, "down"), (4, "middle"), (6, "up"));
        sim.World.SetSolidBox(new(0, 3, 0), new(5, 3, 10), sim.World.Materials.Id("stone"));
        sim.World.SetSolid(new(6, 3, 5), sim.World.Materials.Id("stone"));
        var through = sim.Spawn("through", new(6, 1, 5));
        var waits = sim.Spawn("waits", new(4, 4, 5));
        sim.RoundSettleSteps = 10;
        sim.EnterTurnMode();
        var news = News(sim);
        TurnOf(sim, through);
        Assert.True(sim.OrderMove(through, new(12, 6, 5)));
        TurnOf(sim, waits);
        Assert.True(sim.OrderMove(waits, new(12, 6, 8)));
        int both = 0, round = 0;
        for (int i = 0; i < 6000 && sim.UnderWayTo(waits) != null; i++)
        {
            if (lift.InGrid && lift.CurrentStop == "middle" && through.Cell == lift.Origin && sim.Round != round) (both, round) = (both + 1, sim.Round);
            if (i % 50 == 20) LoadsTheSame(sim);
            Next(sim);
        }
        Assert.True(both > 5, $"only {both} rounds");
        Assert.Empty(news);
        Assert.Equal((new Int3(12, 6, 5), new Int3(12, 6, 8)), (through.Cell, waits.Cell));
    }

    /// <summary>Somebody stands on the lift for good, until they are taken out of the world for a while: what was counted till then is forgotten.</summary>
    [Fact]
    public void WhenSomebodyOnTheLiftIsTakenOutThoseWhoWaitCountFromTheStart()
    {
        var (sim, _) = Small(MoverSchedule.BackAndForth, 600, (1, "down"), (6, "up"));
        var on = sim.Spawn("on", new(7, 1, 5));
        var other = sim.Spawn("other", new(5, 1, 8));
        var a = sim.Spawn("a", new(5, 1, 5));
        sim.RoundSettleSteps = 10;
        sim.EnterTurnMode();
        var news = News(sim);
        TurnOf(sim, a);
        Assert.True(sim.OrderMove(a, new(12, 6, 5)));
        Until(sim, () => a.Cell.X == 6 && a.Path == null, () => Next(sim));
        int from = sim.Round;
        Until(sim, () => sim.Round >= from + 3, () => Next(sim));
        Assert.Empty(news);
        from = sim.Round;
        Assert.True(sim.TakeOut(on));
        sim.Teleport(other, new(7, 1, 5)); // somebody else has the place before anybody can get on, and stays
        LoadsTheSame(sim, 2);
        Until(sim, () => news.Count > 0, () => Next(sim));
        Assert.Equal(new[] { $"a {Reason.WaitedTooLong}" }, news);
        Assert.InRange(sim.Round - from, 5, 100);
    }

    private static void Until(Simulation sim, Func<bool> done, Action next)
    {
        for (int i = 0; !done(); i++)
        {
            Assert.True(i < 3000, $"not so by round {sim.Round}");
            next();
        }
    }

    /// <summary>
    /// The points reach to the first cell beyond the ditch only, and the deck that is the bridge leaves meanwhile: with the lift, to where the order leads and not
    /// to where this turn's walk would have ended.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWalkCutShortByThePointsWhoseWayClosesGoesOnToWhereItLeads(bool stopped)
    {
        var (sim, lift) = MoverFollowUpTests.Ditch();
        var a = sim.Spawn("a", new(0, 1, 5));
        var goal = new Int3(12, 1, 9);
        sim.EnterTurnMode();
        TurnOf(sim, a);
        a.MaxActionPoints = a.ActionPoints = 1000;
        Assert.True(sim.OrderMove(a, goal));
        int all = a.StepCosts!.Sum();
        sim.Stop(a);
        MoverTestWorld.Until(sim, () => a.Path == null);
        a.MaxActionPoints = a.ActionPoints = all - 5;
        sim.Teleport(a, new(0, 1, 5));
        Assert.True(sim.OrderMove(a, goal));
        var short_ = a.Path![^1];
        Assert.True(short_ != goal && short_.X >= 8, $"{short_}");
        Assert.Null(sim.Movers.TripOf(a));
        Assert.True(sim.Movers.GoTo(lift, "up"));
        MoverTestWorld.Until(sim, () => !lift.InGrid && a.Path != null);
        Assert.True(a.Cell.X < 5);
        LoadsTheSame(sim, 2);
        if (stopped) sim.Stop(a);
        var news = News(sim);
        for (int i = 0; i < 6000 && (a.Path != null || sim.UnderWayTo(a) != null); i++)
        {
            if (i % 40 == 0) LoadsTheSame(sim);
            Next(sim);
        }
        Assert.Empty(news);
        if (stopped) Assert.True(a.Cell.X < 5);
        else Assert.Equal(goal, a.Cell);
    }
}
