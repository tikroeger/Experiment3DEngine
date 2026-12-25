using Sim;
using Sim.Ai;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>Orders to work or to use something whose way leads through a lift: the job stays with the agent all the way.</summary>
public class MoverWorkTests
{
    /// <summary>The lift of <see cref="Lift"/> with a stove on the upper floor and one agent below.</summary>
    private static (Simulation Sim, Mover Lift, Agent A, Entity Stove, List<string> News) House(Func<MoverSpec, MoverSpec>? with = null)
    {
        var (sim, lift) = Lift(with: with);
        var stove = sim.Entities.Spawn("stove", new(14, 6, 5))!;
        return (sim, lift, sim.Spawn("a", new(2, 1, 5)), stove, Listen(sim));
    }

    private static List<string> Listen(Simulation sim)
    {
        var news = new List<string>();
        sim.WorkStarted += (_, job) => news.Add($"started {job.Name}");
        sim.WorkCompleted += (_, job) => news.Add($"completed {job.Name}");
        sim.WorkFailed += (_, job, why) => news.Add($"failed {job.Name}: {why}");
        sim.Movers.TripFailed += (_, _, why) => news.Add($"trip failed: {why}");
        return news;
    }

    [Fact]
    public void WhatIsUpstairsIsUsedWithOneOrder()
    {
        var (sim, lift, a, stove, news) = House();
        sim.Movers.GoTo(lift, "up");
        Until(sim, () => lift.CurrentStop == "up");
        Assert.True(sim.OrderInteract(a, stove, VerbNames.Toggle));
        var job = a.Job!;
        var stages = new HashSet<TripStage>();
        while (sim.Movers.TripOf(a) is { } trip)
        {
            stages.Add(trip.Stage);
            Assert.Same(job, a.Job);
            Assert.True(job.Away);
            Assert.False(a.Working);
            Assert.Equal(0, sim.WorkProgress(a));
            Assert.Equal(stove, a.InteractTarget);
            Assert.Equal(6, trip.Goal.Y);
            Assert.Equal(trip.Goal, sim.UnderWayTo(a));
            Assert.Empty(news);
            sim.Step();
            Assert.True(sim.Tick < 3000);
        }
        Assert.Equal(4, stages.Count);
        Assert.False(job.Away);
        Assert.Equal("up", lift.CurrentStop);
        Until(sim, () => a.Job == null, 600);
        Assert.True(stove.IsOn);
        Assert.Equal(new[] { "started interact", "completed interact" }, news);

        // And down again, for a job of many units.
        var snow = new Int3(1, 1, 12);
        sim.World.SetFill(snow, sim.World.Materials.Id("snow"), 250);
        Assert.True(sim.OrderShovel(a, snow));
        Until(sim, () => a.Working, 3000);
        Assert.Equal(1, a.Cell.Y);
        Until(sim, () => a.Job == null, 600);
        Assert.Equal(0, sim.World.GetFill(snow).Amt);
        Assert.Equal(new[] { "started shovel", "completed shovel" }, news.Skip(2));
    }

    [Fact]
    public void ThePreviewTellsTheWayToTheWork()
    {
        var (sim, lift, a, stove, _) = House();
        var before = Save(sim);
        Assert.True(sim.PreviewInteract(a, stove, VerbNames.Toggle, out var route));
        Assert.Equal(before, Save(sim));
        Assert.Same(lift, route!.Ride!.Mover);
        Assert.Equal(("down", "up"), (route.Ride.From, route.Ride.To));
        var spot = route.Ride.Then!.Cells[^1];
        Assert.Contains(spot, sim.InteractionSpots(stove));
        double expected = route.Expected!.Value;
        Assert.True(sim.OrderInteract(a, stove, VerbNames.Toggle));
        long ordered = sim.Tick;
        bool started = false;
        sim.WorkStarted += (_, _) => started = true;
        Until(sim, () => started, 3000);
        Assert.Equal(spot, a.Cell);
        Assert.InRange((sim.Tick - ordered) * Simulation.TickSeconds - expected, -0.05, 0.05);

        // Beside it already; on foot; not at all.
        Assert.True(sim.PreviewInteract(a, stove, VerbNames.Toggle, out route));
        Assert.Equal((1, 0.0), (route!.Cells.Count, route.Seconds));
        var other = sim.Spawn("b", new(12, 6, 12));
        Assert.True(sim.PreviewInteract(other, stove, VerbNames.Toggle, out route));
        Assert.True(route is { Ride: null, Complete: true, Cells.Count: > 3 });
        sim.Movers.Stop(lift);
        Assert.Equal(Reason.Unreachable, sim.PreviewInteract(sim.Spawn("c", new(2, 1, 5)), stove, VerbNames.Toggle, out route).Why);
        Assert.Null(route);
    }

    [Fact]
    public void InTurnsThePreviewTellsTheWholeWayAndTheOrderWalksWhatItSays()
    {
        var (sim, _, a, _, news) = House();
        var chest = sim.Entities.Spawn("chest", new(2, 1, 21))!;
        sim.EnterTurnMode();
        while (sim.ActiveAgent != a) sim.EndTurn();
        int orders = 0;
        for (; !chest.IsOpen; orders++)
        {
            Assert.True(orders < 12);
            var answer = sim.PreviewInteract(a, chest, VerbNames.Open, out var route);
            Assert.Contains(route!.Cells[^1], sim.InteractionSpots(chest));
            int points = a.ActionPoints;
            Assert.Equal(answer.Why, sim.OrderInteract(a, chest, VerbNames.Open).Why);
            if (answer)
            {
                Until(sim, () => a.Job == null && !a.Moving);
                Assert.Equal(route.Cells[route.Within], a.Cell);
                Assert.True(chest.IsOpen || points - a.ActionPoints == route.WithinCost, $"{points} to {a.ActionPoints}, said {route.WithinCost}");
                Assert.Equal(chest.IsOpen, news[^1] == "completed interact");
            }
            if (!chest.IsOpen) sim.EndTurn();
        }
        Assert.True(orders > 1);
    }

    public static IEnumerable<object[]> Ends()
    {
        foreach (string what in new[] { "target removed", "item removed", "stop", "move", "other job", "lift removed", "lift stopped", "take out", "despawn", "teleport", "turns" })
            yield return new object[] { what };
    }

    [Theory]
    [MemberData(nameof(Ends))]
    public void WhateverEndsTheJobOnTheWayEndsTheTripAndIsToldOnce(string what)
    {
        for (int at = 1; at < 700; at += 37)
        {
            var (sim, lift, a, stove, news) = House();
            var tool = sim.Entities.Spawn("coin", a.Cell)!;
            var below = sim.Entities.Spawn("chest", new(1, 1, 9))!;
            Assert.True(sim.Entities.GiveTo(a, tool));
            Assert.True(sim.OrderWork(a, JobNames.Interact, stove, tool, VerbNames.Toggle));
            Run(sim, at);
            bool working = a.Working;
            if (a.Job == null) { Assert.True(at > 300); break; }
            string? expected = null;
            switch (what)
            {
                case "target removed": sim.Entities.Remove(stove); expected = "target gone"; break;
                case "item removed": sim.Entities.Remove(tool); expected = "missing item"; break;
                case "stop": sim.Stop(a); expected = "cancelled"; break;
                case "move": Assert.True(sim.OrderMove(a, new(3, 1, 12))); expected = "replaced"; break;
                case "other job": Assert.True(sim.OrderInteract(a, below, VerbNames.Open)); expected = "replaced"; break;
                case "lift removed": sim.Movers.Remove(lift); break;
                case "lift stopped": sim.Movers.Stop(lift); break;
                case "take out": sim.TakeOut(a); expected = "agent away"; break;
                case "despawn": sim.Despawn(a); break;
                case "teleport": sim.Teleport(a, new(3, 1, 12)); expected = "cancelled"; break;
                case "turns": sim.EnterTurnMode(); expected = "cancelled"; break;
            }
            Assert.Equal(Save(sim), Save(Load(Save(sim))));
            if (expected != null)
            {
                Assert.Equal($"failed interact: {expected}", news[^1]);
                if (what is not ("move" or "other job")) Assert.Null(sim.Movers.TripOf(a));
                if (what != "other job") Assert.Null(a.Job);
            }
            Run(sim, 1500);
            string all = $"{what} at {at}: {string.Join(", ", news)}; {a.Cell}";
            Assert.True(sim.Movers.TripOf(a) == null || what == "lift stopped", all);
            Assert.DoesNotContain(news, n => n.StartsWith("trip"));
            Assert.True(news.Count(n => n.StartsWith("failed")) <= 1, all);
            if (what == "move") Assert.True(a.Cell == new Int3(3, 1, 12), all);
            if (what == "other job") Assert.True(below.IsOpen && news[^1] == "completed interact", all);
            if (what is "lift removed" or "lift stopped" && !stove.IsOn && a.Job == null) Assert.StartsWith("failed interact: ", news[^1]);
            if (what is not ("lift removed" or "lift stopped" or "other job")) Assert.True(a.Job == null && (!stove.IsOn || working), all);
        }
    }

    [Fact]
    public void AJobIsTheSameAfterLoadingAtAnyMomentOfTheWay()
    {
        var (sim, _, a, stove, _) = House();
        sim.OrderInteract(a, stove, VerbNames.Toggle);
        var other = Load(Save(sim));
        for (int i = 0; a.Job != null; i++)
        {
            Assert.True(i < 3000);
            sim.Step();
            other.Step();
            if (i % 7 != 0) continue;
            var file = Save(sim);
            Assert.Equal(file, Save(other));
            other = Load(file);
            Assert.Equal(file, Save(other));
            Assert.Equal(a.Job?.Away, other.Agents[0].Job?.Away);
            Assert.Equal(sim.Movers.TripOf(a)?.Stage, other.Movers.TripOf(other.Agents[0])?.Stage);
        }
        Assert.True(stove.IsOn);
    }

    [Fact]
    public void ASaveInAHandlerHoldsAJobThatIsAboutToFail()
    {
        // The lift goes in the same step in which a door event is told; the end of the job is still to be told then.
        var (sim, lift, a, stove, news) = House();
        sim.OrderInteract(a, stove, VerbNames.Toggle);
        Until(sim, () => sim.Movers.TripOf(a)?.Stage == TripStage.Waiting || sim.Movers.TripOf(a)?.Stage == TripStage.Boarding);
        var second = sim.Spawn("b", new(2, 1, 5));
        sim.OrderInteract(second, stove, VerbNames.Toggle);
        byte[]? file = null;
        sim.WorkFailed += (_, _, _) => file ??= Save(sim);
        sim.Movers.Remove(lift);
        Until(sim, () => news.Count(n => n.StartsWith("failed")) == 2, 400);
        Assert.All(news, n => Assert.Equal("failed interact: unreachable", n));
        var loaded = Load(file!);
        Assert.Equal(file, Save(loaded));
        var rest = Listen(loaded);
        Run(loaded, 400);
        Assert.All(loaded.Agents, x => Assert.Null(x.Job));
        Assert.Equal(new[] { "failed interact: unreachable" }, rest);
    }

    [Fact]
    public void WhoCarriesThingsUpGoesOnWithoutKnowingOfTheLift()
    {
        var (sim, _, a, _, news) = House();
        var chest = sim.Entities.Spawn("chest", new(12, 6, 9))!;
        chest.Set(StateKeys.Open, true);
        var coins = Enumerable.Range(0, 3).Select(i => sim.Entities.Spawn("coin", new(2 + i, 1, 9))!).ToArray();
        for (int i = 0; coins.Any(c => sim.Entities.Outermost(c) != chest); i++)
        {
            Assert.True(i < 12000);
            sim.Step();
            // As a crew gives its orders: whoever neither has a job nor moves gets the next.
            if (a.Job != null || a.Moving || coins.All(c => sim.Entities.Outermost(c) == chest)) continue;
            var held = coins.FirstOrDefault(c => sim.Entities.CarrierOf(c) == a.Id);
            Assert.True(held != null ? sim.OrderInteract(a, chest, VerbNames.Put, held)
                : sim.OrderInteract(a, coins.First(c => sim.Entities.Outermost(c) != chest), VerbNames.Take));
        }
        Assert.Equal(6, news.Count(n => n.StartsWith("completed")));
        Assert.DoesNotContain(news, n => n.Contains("failed"));
    }

    [Fact]
    public void TheNearestPlaceToWorkFromCountsWithTheRide()
    {
        var (sim, _, a, _, _) = House();
        // A job that can be done from upstairs or from far away below.
        Int3 up = new(9, 6, 5), far = new(2, 1, 22);
        sim.Jobs.Register(new JobDef("look") { Spots = (_, _, _, into) => { into.Add(up); into.Add(far); }, Complete = (_, _, _) => JobResult.Finished });
        Assert.True(sim.OrderWork(a, "look", up));
        Until(sim, () => a.Job == null);
        Assert.Equal(far, a.Cell);
        sim.Teleport(a, new(5, 1, 2));
        Assert.True(sim.OrderWork(a, "look", up));
        Until(sim, () => a.Job == null);
        Assert.Equal(up, a.Cell);
    }

    private sealed class Lamplighter(List<WorkStatus> seen) : Behaviour
    {
        public override double Score(NpcBrain brain) => 1;
        public override void Update(NpcBrain brain, double dt)
        {
            var stove = brain.World.Entities.All.First(e => e.Def.Name == "stove");
            if (!stove.IsOn) seen.Add(brain.Interact(stove, VerbNames.Toggle));
        }
    }

    [Fact]
    public void AnNpcUsesWhatIsUpstairs()
    {
        var (sim, _, a, stove, _) = House();
        var seen = new List<WorkStatus>();
        a.Team = 1;
        sim.EnableNpcs(1).Add(a, new NpcArchetype { Name = "lamplighter", Behaviours = new Behaviour[] { new Lamplighter(seen) } });
        Until(sim, () => sim.Movers.TripOf(a)?.Stage == TripStage.Riding, 3000);
        Run(sim, 60);
        Assert.Equal(WorkStatus.Moving, seen[^1]); // not at work yet, though it stands still
        Until(sim, () => stove.IsOn, 3000);
        Assert.DoesNotContain(WorkStatus.Failed, seen);
        Assert.Contains(WorkStatus.Working, seen);
    }

    [Fact]
    public void EveryJobOnTwoFloorsIsDoneOrItsEndIsToldOnce()
    {
        for (int seed = 0; seed < 4; seed++)
        {
            var r = new Random(seed);
            var (sim, lift) = Lift(with: s => s with { MaxHoldTicks = 60 });
            sim.Movers.Add(new MoverSpec("second", MoverBody.Platform(1, 2, sim.World.Materials.Id("wood")),
                new MoverPoint[] { new(new(7, 1, 12), "down"), new(new(7, 6, 12), "up") }));
            var things = new List<Entity>();
            foreach (int floor in new[] { 1, 6 })
                for (int i = 0; i < 3; i++) things.Add(sim.Entities.Spawn("stove", new(floor == 1 ? 1 : 15, floor, 2 + 7 * i))!);
            var agents = Enumerable.Range(0, 5).Select(i => sim.Spawn($"a{i}", new(2 + i % 3, 1, 8 + i))).ToArray();
            var open = new HashSet<WorkOrder>();
            int done = 0, failed = 0, rides = 0;
            sim.WorkCompleted += (_, job) => { Assert.True(open.Remove(job)); done++; };
            sim.WorkFailed += (_, job, _) => { Assert.True(open.Remove(job)); failed++; };
            sim.Movers.TripFailed += (_, _, _) => Assert.Fail("a trip for a job is told as a job");
            for (int i = 0; i < 5000; i++)
            {
                foreach (var a in agents)
                    if ((a.Job == null && !a.Moving) || r.Next(2000) == 0)
                    {
                        Assert.True(sim.OrderInteract(a, things[r.Next(things.Count)], VerbNames.Toggle));
                        open.Add(a.Job!);
                        if (a.Job!.Away) rides++;
                    }
                if (i == 3000) sim.Movers.Stop(lift);
                if (i % 401 == 0) Assert.Equal(Save(sim), Save(Load(Save(sim))));
                sim.Step();
                foreach (var a in agents)
                {
                    Assert.Equal(a.Job?.Away == true, sim.Movers.TripOf(a) != null);
                    Assert.False(a.Working && sim.Movers.TripOf(a) != null);
                }
            }
            Assert.True(done > 20 && rides > 10, $"{done} done, {failed} failed, {rides} with a ride");
            Assert.Equal(open.Count, agents.Count(a => a.Job != null));
        }
    }

    [Fact]
    public void ToldOnlyToWalkAfterLoadingOneWhoWasOnTheWayToAJobArrives()
    {
        // At the lift for a job, and held up there by somebody in the way: another order then takes over the trip as it is.
        int tried = 0;
        var goal = new Int3(16, 6, 9);
        for (int seed = 0; seed < 12; seed++)
        {
            var random = new Random(seed);
            var (sim, _, a, stove, _) = House();
            for (int i = 0; i < 5; i++) sim.Spawn($"o{i}", new(3 + random.Next(2), 1, 2 + 2 * i));
            foreach (var one in sim.Agents) Assert.True(sim.OrderInteract(one, stove, VerbNames.Toggle));
            Agent? held = null;
            for (int i = 0; i < 900 && held == null; i++)
            {
                sim.Step();
                held = sim.Agents.FirstOrDefault(x => sim.Movers.TripOf(x)?.Stage == TripStage.Boarding && x.Path != null && x.Waiting);
            }
            if (held == null) continue;
            tried++;
            sim = Load(Save(sim));
            held = sim.AgentById(held.Id)!;
            Assert.True(sim.OrderMove(held, goal));
            Until(sim, () => held.Cell == goal, 4000);
        }
        Assert.True(tried > 5);
    }

    [Fact]
    public void AJobEndsWhenItsLiftStandsBetweenTwoStopsForGood()
    {
        var (sim, lift, a, stove, news) = House();
        Assert.True(sim.OrderInteract(a, stove, VerbNames.Toggle));
        Until(sim, () => sim.Movers.TripOf(a)?.Stage == TripStage.Riding && !lift.InGrid);
        Run(sim, 30);
        sim.Movers.Stop(lift);
        Run(sim, MoverSim.MaxTripWait + 60);
        Assert.Null(a.Job);
        Assert.Equal($"failed interact: {Reason.WaitedTooLong}", Assert.Single(news));
        Assert.Contains(a.Id, lift.Riders);
    }

    [Fact]
    public void PlacesFarApartAreFoundAsOneWouldBe()
    {
        const int size = 260;
        var sim = new Simulation(Floor(size));
        AddLift(sim, 6);
        var a = sim.Spawn("a", new(size / 2, 1, size / 2));
        var spots = new Int3[] { new(1, 1, 1), new(size - 2, 1, size - 2), new(1, 1, size - 2) };
        sim.Jobs.Register(new JobDef("look") { Spots = (_, _, _, into) => into.AddRange(spots), Complete = (_, _, _) => JobResult.Finished });
        Assert.True(sim.OrderWork(a, "look", spots[0]));
        Assert.InRange(sim.Movers.LastSearch, 1, 2000);
    }
}
