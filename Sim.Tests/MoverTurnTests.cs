using Sim;
using Sim.Ai;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>Orders through lifts in turn-based mode: they outlive the turn, walking is paid for, and waiting ends the turn.</summary>
public class MoverTurnTests
{
    private static readonly Int3 Up = new(16, 6, 5);

    private static (Simulation Sim, Mover Lift, Agent A, Agent B) House()
    {
        var (sim, lift) = Lift();
        var a = sim.Spawn("a", new(2, 1, 5));
        var b = sim.Spawn("b", new(2, 1, 15));
        sim.EnterTurnMode();
        TurnOf(sim, a);
        return (sim, lift, a, b);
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

    /// <summary>The active agent has nothing left to do in this turn, neither by order nor by itself.</summary>
    private static bool Idle(Simulation sim) => !sim.ActionInProgress && sim.ActiveAgent is { } x && !sim.Movers.HasPlansInTurn(x);

    /// <summary>One step; whoever is done passes.</summary>
    private static void Next(Simulation sim)
    {
        sim.Step();
        if (Idle(sim)) sim.EndTurn();
    }

    private static void Play(Simulation sim, Func<bool> done, int max = 6000)
    {
        for (int i = 0; !done(); i++)
        {
            Assert.True(i < max, $"not in {max} steps, round {sim.Round}: " + string.Join(", ", sim.Agents.Select(a => $"{a.Name} {a.Cell} {sim.Movers.TripOf(a)?.Stage}")));
            Next(sim);
        }
    }

    [Fact]
    public void AnOrderUpstairsGoesOnFromTurnToTurn()
    {
        var (sim, lift, a, b) = House();
        sim.Movers.GoTo(lift, "up"); // so that it has to come
        Play(sim, () => lift.CurrentStop == "up");
        TurnOf(sim, a);
        Assert.True(sim.PreviewMove(a, Up, out var route));
        Assert.True(route is { LaterTurn: true, Complete: false });
        Assert.Equal((lift, "down", "up"), (route!.Ride!.Mover, route.Ride.From, route.Ride.To));
        int full = a.ActionPoints, spent = 0, turns = 0, round = sim.Round;
        sim.TurnEnded += x => { if (x == a) (spent, turns) = (spent + full - a.ActionPoints, turns + 1); };
        Assert.True(sim.OrderMove(a, Up));
        Assert.Equal(Up, sim.UnderWayTo(a));
        Until(sim, () => sim.ActiveAgent == b); // by itself: it waits
        Assert.Equal(route.Cells[^1], a.Cell);
        Assert.Equal(route.Cost, spent); // calling was free
        Assert.False(sim.ActionInProgress);
        Assert.Equal(TripStage.Waiting, sim.Movers.TripOf(a)!.Value.Stage);
        var stages = new HashSet<TripStage>();
        while (sim.Movers.TripOf(a) is { } trip)
        {
            stages.Add(trip.Stage);
            Next(sim);
            Assert.True(sim.Round < round + 60);
        }
        Until(sim, () => !a.Moving);
        Assert.Equal(Up, a.Cell);
        Assert.Contains(TripStage.Riding, stages);
        Assert.Contains(TripStage.GoingOn, stages);
        Assert.True(turns >= 2 && sim.Round > round);
        // Paid for are the walk to the lift and the one from the cell beside it, and nothing between.
        if (sim.ActiveAgent == a) spent += full - a.ActionPoints;
        Assert.Equal(route.Cost + 2 * (Up.X - 8), spent);
    }

    [Fact]
    public void WhoIsAloneGetsThereRoundByRoundAndNoStepRunsThroughMoreThanOneTurn()
    {
        var (sim, _) = Lift();
        var a = sim.Spawn("a", new(2, 1, 5));
        sim.EnterTurnMode();
        Assert.True(sim.OrderMove(a, Up));
        int rounds = 0;
        while (a.Cell != Up)
        {
            int before = sim.Round;
            Next(sim);
            Assert.InRange(sim.Round - before, 0, 2);
            Assert.True((rounds = sim.Round) < 60);
        }
        Assert.InRange(rounds, 3, 30);
    }

    [Fact]
    public void WorkUpstairsIsDoneInALaterTurn()
    {
        var (sim, _, a, _) = House();
        var stove = sim.Entities.Spawn("stove", new(18, 6, 5))!;
        var news = new List<string>();
        sim.WorkStarted += (_, job) => news.Add($"started {job.Name}");
        sim.WorkCompleted += (_, job) => news.Add($"completed {job.Name}");
        sim.WorkFailed += (_, job, why) => news.Add($"failed {job.Name}: {why}");
        Assert.True(sim.PreviewInteract(a, stove, VerbNames.Toggle, out var route));
        Assert.True(route is { LaterTurn: true, Ride: not null });
        Assert.True(sim.OrderInteract(a, stove, VerbNames.Toggle));
        var job = a.Job;
        Play(sim, () => { Assert.True(a.Job == job || stove.IsOn); return a.Job == null; });
        Assert.True(stove.IsOn);
        Assert.True(sim.Round > 1);
        Assert.Equal(new[] { "started interact", "completed interact" }, news);

        // What it is for goes while it rides: that is told once, and the trip is over.
        TurnOf(sim, a);
        var chest = sim.Entities.Spawn("chest", new(2, 1, 2))!;
        Assert.True(sim.OrderInteract(a, chest, VerbNames.Open));
        Play(sim, () => sim.Movers.TripOf(a)?.Stage == TripStage.Riding);
        sim.Entities.Remove(chest);
        Assert.Equal("failed interact: target gone", news[^1]);
        Assert.Null(a.Job);
        Assert.Null(sim.Movers.TripOf(a));
    }

    [Fact]
    public void AGameMayHaveRidesCostPoints()
    {
        var (sim, lift, a, b) = House();
        int price = a.MaxActionPoints + 1;
        sim.Movers.InTurns.RidePoints = (_, m) => m == lift ? price : 0;
        Assert.Equal(Reason.NotEnoughPoints, sim.PreviewMove(a, Up, out _).Why);
        Assert.Equal(Reason.NotEnoughPoints, sim.OrderMove(a, Up).Why);
        Assert.Null(sim.UnderWayTo(a));
        price = a.MaxActionPoints - 1; // more than the walk to the lift leaves
        Assert.True(sim.PreviewMove(a, Up, out var route));
        Assert.True(sim.OrderMove(a, Up));
        var left = new List<int>();
        sim.TurnEnded += x => { if (x == a && sim.Movers.TripOf(a) is { Stage: not TripStage.GoingOn }) left.Add(a.ActionPoints); };
        Until(sim, () => sim.ActiveAgent == b);
        Play(sim, () => sim.Movers.TripOf(a) == null);
        Assert.Equal(new[] { a.MaxActionPoints - route!.Cost, 1 }, left.Take(2)); // walked, paid,
        Assert.All(left.Skip(2), p => Assert.Equal(a.MaxActionPoints, p)); // and rode
    }

    [Fact]
    public void AGameMayHaveOrdersEndWithTheTurnOrTurnsNotEndByThemselves()
    {
        var (sim, lift, a, _) = House();
        sim.Movers.InTurns.OrderGoesOn = false;
        Assert.True(sim.PreviewMove(a, Up, out var route));
        Assert.False(route!.LaterTurn);
        Assert.True(sim.OrderMove(a, Up));
        Until(sim, () => sim.Movers.TripOf(a)?.Stage == TripStage.Riding);
        Run(sim, 30);
        Assert.Equal(a, sim.ActiveAgent);
        sim.EndTurn();
        Assert.Null(sim.Movers.TripOf(a));
        TurnOf(sim, a);
        Assert.True(sim.OrderMove(a, Up)); // it has been sent off, and takes the agent along whatever has become of the order
        Play(sim, () => lift.CurrentStop == "up");
        TurnOf(sim, a);
        Int3 near = new(10, 6, 5);
        Assert.True(sim.OrderMove(a, near));
        Until(sim, () => a.Cell == near && !a.Moving);

        sim.Movers.InTurns.OrderGoesOn = true;
        sim.Movers.InTurns.WaitingEndsTurn = false;
        TurnOf(sim, a);
        Assert.True(sim.OrderMove(a, new(2, 1, 5)));
        Until(sim, () => sim.Movers.TripOf(a)?.Stage == TripStage.Riding);
        Run(sim, 30);
        Assert.Equal(a, sim.ActiveAgent);
        Play(sim, () => a.Cell == new Int3(2, 1, 5));
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("order")]
    [InlineData("remove")]
    [InlineData("real time")]
    [InlineData("leave turns")]
    [InlineData("again")]
    public void WhateverEndsOrChangesAnOrderInTurnsMayComeAtAnyMoment(string what)
    {
        int tried = 0;
        for (int at = 1; at < 1200; at += 23)
        {
            var (sim, lift, a, _) = House();
            var failed = new List<Reason>();
            sim.Movers.TripFailed += (_, _, why) => failed.Add(why);
            sim.OrderMove(a, Up);
            for (int i = 0; i < at; i++) Next(sim);
            if (sim.Movers.TripOf(a) == null) break;
            tried++;
            Assert.Equal(Save(sim), Save(Load(Save(sim))));
            Int3? there = Up;
            bool falls = what == "remove" && lift.Riders.Contains(a.Id); // which ends a trip as it does in real time
            switch (what)
            {
                case "stop": sim.Stop(a); there = null; break;
                case "leave turns": Assert.True(sim.LeaveTurns(a)); there = null; break;
                case "remove": sim.Movers.Remove(lift); break;
                case "real time": sim.LeaveTurnMode(); break;
                case "again":
                    for (int i = 0; sim.ActiveAgent != a; i++) { Assert.True(i < 500); Next(sim); }
                    var answer = sim.PreviewMove(a, Up, out var route);
                    Assert.Equal(answer.Why, sim.OrderMove(a, Up).Why);
                    if (!answer) break; // no points left: what it was told before holds
                    Assert.Equal(route!.LaterTurn, sim.Movers.TripOf(a) != null);
                    if (!route.LaterTurn) there = route.Cells[route.Within]; // off the lift it is a walk like any other, and ends with the points
                    break;
                case "order":
                    for (int i = 0; sim.ActiveAgent != a; i++) { Assert.True(i < 500); Next(sim); }
                    if (sim.OrderMove(a, new(2, 1, 9))) there = new(2, 1, 9);
                    break;
            }
            if (there == null) Assert.Null(sim.Movers.TripOf(a));
            for (int i = 0; i < 2500; i++) { if (sim.Mode == TimeMode.TurnBased) Next(sim); else sim.Step(); }
            Assert.Null(sim.UnderWayTo(a));
            if (what == "remove") Assert.True(falls ? failed.Count <= 1 : failed.Count == (a.Cell == Up ? 0 : 1), $"{at}: {a.Cell}, {failed.Count}");
            else Assert.Empty(failed);
            if (what is "real time" or "again") Assert.True(a.Cell == there, $"{at}: {a.Cell}");
        }
        Assert.True(tried > 8);
    }

    [Fact]
    public void WhoRidesMayBeToldToStayOnOrToGoOnFromTheNextStop()
    {
        var (sim, lift, a, _) = House();
        sim.OrderMove(a, Up);
        Play(sim, () => !lift.InGrid && sim.Movers.TripOf(a)?.Stage == TripStage.Riding);
        // Only in its own turn, as always.
        while (sim.ActiveAgent == a) sim.Step();
        Assert.Equal(Reason.NotYourTurn, sim.OrderMove(a, a.Cell).Why);
        sim.Movers.InTurns.WaitingEndsTurn = false;
        while (sim.ActiveAgent != a) sim.EndTurn();
        Assert.False(lift.InGrid);
        Assert.Equal(Reason.None, sim.PreviewMove(a, a.Cell, out var route).Why);
        Assert.True(route is { LaterTurn: false, Ride: null });
        Assert.True(sim.OrderMove(a, a.Cell));
        Assert.Null(sim.UnderWayTo(a));
        Assert.True(sim.PreviewMove(a, Up, out route) && route is { LaterTurn: true, Ride.From: null });
        Assert.True(sim.OrderMove(a, Up));
        Play(sim, () => a.Cell.Y == 6 && a.Cell.X > 8);
    }

    [Fact]
    public void ASaveAtAnyStepGoesOnTheSame()
    {
        var (sim, _, a, _) = House();
        var stove = sim.Entities.Spawn("stove", new(18, 6, 5))!;
        sim.OrderInteract(a, stove, VerbNames.Toggle);
        var other = Load(Save(sim));
        int loads = 0;
        for (int i = 0; !stove.IsOn; i++)
        {
            Assert.True(i < 3000);
            Next(sim);
            Next(other);
            var file = Save(sim);
            Assert.True(file.AsSpan().SequenceEqual(Save(other)), $"step {i}");
            if (i % 5 != 0) continue;
            other = Load(file);
            Assert.True(file.AsSpan().SequenceEqual(Save(other)), $"step {i}, loaded");
            loads++;
        }
        Assert.True(loads > 20);
    }

    private sealed class Lamplighter : Behaviour
    {
        public override double Score(NpcBrain brain) => 1;
        public override void Update(NpcBrain brain, double dt)
        {
            var stove = brain.World.Entities.All.First(e => e.Def.Name == "stove");
            if (!stove.IsOn) brain.Interact(stove, VerbNames.Toggle);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnNpcTakesTheLiftInItsTurns(bool waitingEndsTurn)
    {
        var (sim, _, a, b) = House();
        sim.Movers.InTurns.WaitingEndsTurn = waitingEndsTurn;
        var stove = sim.Entities.Spawn("stove", new(18, 6, 5))!;
        b.Team = 1;
        sim.EnableNpcs(1).Add(b, new NpcArchetype { Name = "lamplighter", Behaviours = new Behaviour[] { new Lamplighter() } });
        for (int i = 0; !stove.IsOn; i++)
        {
            Assert.True(i < 6000, $"{b.Cell} {sim.Movers.TripOf(b)?.Stage} round {sim.Round}");
            sim.Step();
            if (sim.ActiveAgent == a) sim.EndTurn(); // the NPC passes by itself
        }
        Assert.InRange(sim.Round, 3, 60);
    }

    [Fact]
    public void ManyWithOrdersOnTwoFloorsNeverStandInOnePlaceAndAllGetAnAnswer()
    {
        int arrived = 0, failed = 0, orders = 0;
        for (int seed = 0; seed < 6; seed++)
        {
            var r = new Random(seed);
            var (sim, _) = Lift(with: s => s with { MaxHoldTicks = 90 });
            sim.Movers.Add(new MoverSpec("bus", MoverBody.Platform(1, 2, sim.World.Materials.Id("wood")),
                new MoverPoint[] { new(new(7, 1, 12), "down", 60), new(new(7, 6, 12), "up", 60) }) { Schedule = seed % 2 == 0 ? MoverSchedule.OnDemand : MoverSchedule.BackAndForth });
            var agents = Enumerable.Range(0, 5).Select(i => sim.Spawn($"a{i}", new(1 + i, 1, 8))).ToArray();
            var goal = new Dictionary<Agent, Int3>();
            sim.Movers.TripFailed += (a, _, _) => { Assert.True(goal.Remove(a)); failed++; };
            sim.EnterTurnMode();
            for (int i = 0; i < 6000; i++)
            {
                if (sim.ActiveAgent is { } a && !sim.ActionInProgress && sim.UnderWayTo(a) == null)
                {
                    if (goal.Remove(a, out var g)) { Assert.True(a.Cell == g, $"seed {seed} step {i}: {a.Name} at {a.Cell}, not {g}"); arrived++; }
                    var to = r.Next(2) == 0 ? new Int3(r.Next(10, 20), 6, r.Next(1, 20)) : new Int3(r.Next(1, 5), 1, r.Next(1, 20));
                    var answer = sim.PreviewMove(a, to, out var route);
                    Assert.Equal(answer.Why, sim.OrderMove(a, to).Why);
                    if (answer && route!.LaterTurn) { goal[a] = to; orders++; }
                    else { Until(sim, () => !a.Moving); sim.EndTurn(); }
                }
                Next(sim);
                var held = agents.Select(Simulation.OccupiedCell).ToList();
                Assert.True(held.Distinct().Count() == held.Count, $"seed {seed} step {i}: two in one place");
                if (i % 499 == 0) Assert.Equal(Save(sim), Save(Load(Save(sim))));
            }
            Assert.True(sim.Round > 20);
        }
        Assert.True(arrived > 40 && arrived > 4 * failed, $"{arrived} arrived, {failed} failed of {orders}");
    }

    [Theory]
    [InlineData("stopped between two stops", 1)]
    [InlineData("stopped between two stops", 0)]
    [InlineData("held up", 1)]
    [InlineData("time stands still", 0)]
    [InlineData("a job", 1)]
    public void WhoWaitsForALiftThatDoesNotMoveGivesUpAfterFiveRounds(string what, int settle)
    {
        var (sim, lift, a, b) = House();
        sim.RoundSettleSteps = settle;
        var stove = sim.Entities.Spawn("stove", new(14, 6, 5))!;
        var news = new List<string>();
        void Listen(Simulation s)
        {
            // It is told in the agent's own turn, which is the player's again.
            s.Movers.TripFailed += (x, _, why) => news.Add($"{x.Name}: {why} {s.ActiveAgent?.Name}");
            s.WorkFailed += (x, job, why) => news.Add($"{x.Name} {job.Name}: {why} {s.ActiveAgent?.Name}");
        }
        Listen(sim);
        bool rides = what.StartsWith("stopped");
        if (!rides)
        {
            sim.Movers.GoTo(lift, "up");
            for (int i = 0; lift.CurrentStop != "up"; i++) { Assert.True(i < 3000); Next(sim); if (settle == 0 && !b.Moving && sim.ActiveAgent == b) sim.OrderMove(b, new(2, 1, 14 + sim.Round % 2)); }
            if (what is "held up" or "a job") sim.World.SetSolid(new(6, 3, 5), sim.World.Materials.Id("stone"));
            TurnOf(sim, a);
        }
        Assert.True(what == "a job" ? sim.OrderInteract(a, stove, VerbNames.Toggle) : sim.OrderMove(a, Up));
        if (rides)
        {
            for (int i = 0; sim.Movers.TripOf(a)?.Stage != TripStage.Riding || lift.InGrid || lift.Position.Y == Mover.UnitsPerCell; i++)
            {
                Assert.True(i < 6000);
                if (sim.ActiveAgent == b && !sim.ActionInProgress) sim.OrderMove(b, new(2, 1, 14 + sim.Round % 2)); // so that time passes
                Next(sim);
            }
            sim.Movers.Stop(lift);
        }
        else if (what != "time stands still") Play(sim, () => lift.BlockedBy != null); // it came a part of the way
        int round = sim.Round;
        for (int i = 0; news.Count == 0; i++)
        {
            Assert.True(i < 6000 && sim.Round < round + 12, $"round {sim.Round - round}, {sim.Movers.TripOf(a)}");
            if (sim.Round == round + 3 && i % 5 == 0) { sim = Load(Save(sim)); sim.RoundSettleSteps = settle; (lift, a, b) = (sim.Movers.Find("lift")!, sim.Agents[0], sim.Agents[1]); Listen(sim); }
            Next(sim);
        }
        Assert.Equal(what == "a job" ? $"a interact: {Reason.WaitedTooLong} a" : $"a: {Reason.WaitedTooLong} a", Assert.Single(news));
        Assert.InRange(sim.Round - round, 4, 7);
        Assert.Null(sim.Movers.TripOf(a));
        Assert.Null(a.Job);
        if (rides) Assert.Contains(a.Id, lift.Riders);
    }
}
