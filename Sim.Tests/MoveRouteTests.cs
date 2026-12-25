using Sim;

namespace Sim.Tests;

/// <summary>What a move would cost and which way it would take is told before it is ordered, and holds.</summary>
public class MoveRouteTests
{
    /// <summary>Two floors' worth of walls, steps, snow and doors, different for each seed, with three agents.</summary>
    private static Simulation Game(int seed)
    {
        var rng = new Random(seed);
        var defs = EntityTestWorld.Defs();
        var w = new World(MaterialTable.CreateDefault(), defs) { AmbientTemperature = -5 };
        ushort stone = w.Materials.Id("stone"), brick = w.Materials.Id("brick"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), stone);
        for (int i = 0; i < 25; i++) w.SetSolid(new(rng.Next(16), 1, rng.Next(16)), stone, rng.Next(2) == 0 ? CellShape.Slab : CellShape.Full);
        for (int i = 0; i < 40; i++) w.SetFace(new(rng.Next(16), 1, rng.Next(16)), rng.Next(2) == 0 ? Axis.X : Axis.Z, brick);
        for (int i = 0; i < 40; i++) w.SetFill(new(rng.Next(16), 1, rng.Next(16)), snow, (byte)rng.Next(20, 160));
        for (int i = 0; i < 6; i++) w.Entities.SpawnOnFace("door", new(rng.Next(1, 15), 1, rng.Next(1, 15)), rng.Next(2) == 0 ? Axis.X : Axis.Z);
        var sim = new Simulation(w);
        for (int n = 0; n < 200 && sim.Agents.Count < 3; n++)
        {
            var c = new Int3(rng.Next(16), 1, rng.Next(16));
            if (Nav.IsStandable(w, c) && sim.Agents.All(a => a.Cell != c)) sim.Spawn($"a{sim.Agents.Count}", c);
        }
        return sim;
    }

    private static Int3 Somewhere(Random rng) => new(rng.Next(-1, 17), rng.Next(1, 3), rng.Next(-1, 17));

    /// <summary>
    /// <see cref="Game"/> with an upper floor (feet at y = 5, x 0..15, z 10..15) that one can only ride to, by one lift
    /// or two, and an island (x 22..26) beyond it to which a platform goes back and forth.
    /// </summary>
    private static Simulation GameWithMovers(int seed)
    {
        var rng = new Random(seed + 1000);
        var sim = Game(seed);
        var w = sim.World;
        ushort stone = w.Materials.Id("stone"), wood = w.Materials.Id("wood");
        w.SetSolidBox(new(0, 4, 10), new(15, 4, 15), stone);
        w.SetSolidBox(new(22, 4, 10), new(26, 4, 15), stone);
        for (int i = 0; i < 12; i++) w.SetFill(new(rng.Next(6, 16), 5, rng.Next(10, 16)), w.Materials.Id("snow"), (byte)rng.Next(20, 160));
        int lifts = rng.Next(1, 3);
        for (int n = 0; n < lifts; n++)
        {
            int x = 2 + 7 * n;
            for (int z = 6; z <= 9; z++)
            for (int i = x - 1; i <= x + 2; i++)
            for (int y = 1; y <= 2; y++)
            {
                var c = new Int3(i, y, z);
                w.SetSolid(c, MaterialTable.Air);
                w.SetFill(c, MaterialTable.Air, 0);
                w.SetFace(c, Axis.X, MaterialTable.Air);
                w.SetFace(c, Axis.Z, MaterialTable.Air);
                foreach (var axis in new[] { Axis.X, Axis.Z })
                    foreach (var e in w.Entities.OnFace(c, axis).ToArray()) w.Entities.Remove(e);
            }
            foreach (var a in sim.Agents.Where(a => a.Cell.X >= x - 1 && a.Cell.X <= x + 2 && a.Cell.Z is >= 6 and <= 9)) sim.Teleport(a, new(x, 5, 12));
            var body = rng.Next(2) == 0 ? MoverBody.Platform(2, 2, wood)
                : MoverBody.Cabin(new(2, 2, 2), wood, stone, new FaceRef[]
                {
                    new(new(0, 0, 0), Axis.Z), new(new(0, 1, 0), Axis.Z), new(new(1, 0, 0), Axis.Z), new(new(1, 1, 0), Axis.Z),
                    new(new(0, 0, 2), Axis.Z), new(new(0, 1, 2), Axis.Z), new(new(1, 0, 2), Axis.Z), new(new(1, 1, 2), Axis.Z),
                });
            Assert.NotNull(sim.Movers.Add(new MoverSpec("lift" + n, body, new MoverPoint[] { new(new(x, 1, 8), "down", rng.Next(90)), new(new(x, 5, 8), "up", rng.Next(90)) })
            {
                Start = rng.Next(2), Speed = rng.Next(800, 4000), Acceleration = rng.Next(2) * 1500,
                Schedule = rng.Next(3) == 0 ? MoverSchedule.BackAndForth : MoverSchedule.OnDemand,
            }));
        }
        Assert.NotNull(sim.Movers.Add(new MoverSpec("ferry", MoverBody.Platform(2, 2, wood), new MoverPoint[] { new(new(16, 5, 12), "near", 80), new(new(18, 5, 12)), new(new(20, 5, 12), "far", 80) })
        { Schedule = rng.Next(2) == 0 ? MoverSchedule.BackAndForth : MoverSchedule.OnDemand, Speed = 2000, Acceleration = 1000 }));
        return sim;
    }

    private static Int3 SomewhereWithMovers(Random rng) => rng.Next(5) switch
    {
        0 or 1 => new(rng.Next(-1, 17), rng.Next(1, 3), rng.Next(-1, 17)),
        2 or 3 => new(rng.Next(16), 5, rng.Next(10, 16)),
        _ => new(rng.Next(22, 27), 5, rng.Next(10, 16)),
    };

    /// <summary>Somebody plays with the movers.</summary>
    private static void Command(Simulation sim, Random rng)
    {
        var m = sim.Movers.All.ElementAt(rng.Next(sim.Movers.Count));
        switch (rng.Next(6))
        {
            case 0: sim.Movers.Stop(m); break;
            case 1: case 2: sim.Movers.Start(m); break;
            case 3: sim.Movers.Reverse(m); break;
            default: sim.Movers.GoTo(m, m.Points[rng.Next(2) == 0 ? 0 : m.Points.Count - 1].Stop!); break;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOrderInATurnDoesWhatThePreviewSaid(bool movers)
    {
        int whole = 0, part = 0, none = 0, rides = 0, toTheLift = 0;
        for (int seed = 0; seed < 60; seed++)
        {
            var rng = new Random(seed);
            var sim = movers ? GameWithMovers(seed) : Game(seed);
            sim.EnterTurnMode();
            for (int turn = 0; turn < 9; turn++)
            {
                var agent = sim.ActiveAgent!;
                if (movers) Command(sim, rng);
                var goal = movers ? SomewhereWithMovers(rng) : Somewhere(rng);
                int before = agent.ActionPoints;
                var said = sim.PreviewMove(agent, goal, out var route);
                Assert.Equal(before, agent.ActionPoints);
                if (route?.Ride is { } ride)
                {
                    // The order walks to the lift, at the price told, and gets there in a later turn.
                    rides++;
                    Assert.Null(sim.PathCost(agent, goal));
                    Assert.True(route is { Complete: false, LaterTurn: true });
                    Assert.Equal((null, null, null, null), (ride.Wait, ride.Travel, ride.Then, route.Expected));
                    if (ride.From == null)
                    {
                        // It is riding already, and sees at the next stop.
                        Assert.Equal((agent.Cell, 0), (Assert.Single(route.Cells), route.Cost));
                        Assert.True(said && sim.OrderMove(agent, goal));
                        Assert.Equal(TripStage.Riding, sim.Movers.TripOf(agent)?.Stage);
                        sim.Stop(agent);
                        sim.EndTurn();
                        continue;
                    }
                    Assert.Equal(ride.AtStop, ride.Mover.CurrentStop == ride.From);
                    Assert.Contains(ride.To, ride.Mover.Points.Select(p => p.Stop));
                    var landing = route.Cells[^1];
                    if (!sim.Agents.Any(a => a != agent && a.Cell == landing)) Assert.Equal(sim.PathCost(agent, landing), route.Cost);
                    var walk = sim.SearchTurnRoutes(agent).To(landing)!;
                    Assert.Equal((walk.Within, walk.Cost, walk.Seconds), (route.Within, route.Cost, route.Seconds));
                    Assert.Equal(said, sim.OrderMove(agent, goal));
                    Assert.Equal(said ? goal : null, sim.UnderWayTo(agent));
                    var way = new List<Int3> { agent.Cell };
                    for (int i = 0; i < 4000 && agent.Path != null; i++)
                    {
                        sim.Step();
                        if (way[^1] != agent.Cell) way.Add(agent.Cell);
                        if (sim.Movers.TripOf(agent) is { Stage: not TripStage.Walking }) break; // it is there, and gets on
                    }
                    if (said) Assert.Equal(route.Cells.Take(route.Within + 1), way);
                    if (said && route.Within == route.Cells.Count - 1) toTheLift++;
                    if (sim.ActiveAgent == agent) Assert.Equal(said ? before - route.WithinCost : before, agent.ActionPoints);
                    sim.Stop(agent);
                    Until(sim, agent);
                    if (sim.ActiveAgent == agent) sim.EndTurn();
                    continue;
                }
                Assert.Equal(sim.PathCost(agent, goal), route?.Cost);
                Assert.Equal(said, sim.OrderMove(agent, goal));
                if (said)
                {
                    Assert.NotNull(route);
                    var walked = new List<Int3> { agent.Cell };
                    for (int i = 0; i < 4000 && agent.Path != null; i++)
                    {
                        sim.Step();
                        if (walked[^1] != agent.Cell) walked.Add(agent.Cell);
                    }
                    Assert.Equal(route!.Cells.Take(route.Within + 1), walked);
                    Assert.Equal(before - route.WithinCost, agent.ActionPoints);
                    if (route.Complete) whole++;
                    else part++;
                }
                else
                {
                    none++;
                    Assert.True(route == null || said.Why == Reason.NotEnoughPoints);
                }
                sim.EndTurn();
            }
        }
        Assert.True(whole > 30 && part > 50 && none > 50, $"{whole} {part} {none}");
        Assert.True(!movers || (rides > 50 && toTheLift > 10), $"{rides} {toTheLift}");

        static void Until(Simulation sim, Agent agent) { for (int i = 0; i < 600 && agent.Path != null; i++) sim.Step(); }
    }

    /// <summary>
    /// One order after another, some in the middle of the trip before, with movers sent about: the answer, the
    /// walk, the mover and its stops are always as told, and so is the time, whenever one is told.
    /// </summary>
    [Fact]
    public void InRealTimeItTellsTheRideToo()
    {
        var wrong = new List<string>();
        int rides = 0, known = 0, chains = 0, refused = 0, moving = 0, elsewhere = 0;
        for (int seed = 0; seed < 50; seed++)
        {
            var rng = new Random(seed);
            var sim = GameWithMovers(seed);
            sim.AllySpacing = false;
            var agent = sim.Agents[0];
            for (int n = 0; n < 14; n++)
            {
                string at = $"seed {seed}, order {n}";
                if (rng.Next(3) == 0) Command(sim, rng);
                for (int i = rng.Next(3) == 0 ? rng.Next(200) : 0; i > 0; i--) sim.Step();
                var goal = SomewhereWithMovers(rng);
                byte[] file = Saved(sim.World);
                var said = sim.PreviewMove(agent, goal, out var route);
                Assert.Equal(file, Saved(sim.World));
                var (trip, path, falls) = (sim.Movers.TripOf(agent), agent.Path, sim.Falls.IsFalling(agent));
                Assert.Equal(said, sim.OrderMove(agent, goal));
                Assert.Equal(said.Accepted, route != null);
                if (route == null)
                {
                    if (!falls) refused++;
                    Assert.Equal(trip, sim.Movers.TripOf(agent)); // left as it was
                    Assert.Same(path, agent.Path);
                    continue;
                }
                var set = sim.Movers.TripOf(agent);
                string before = route.Ride is { } r ? $"[{r.Mover.Spec.Schedule} at {r.Mover.At} to {r.Mover.Toward} off {r.Mover.Offset} calls {string.Join(",", r.Mover.Calls)} wait {r.Mover.Wait} trip {trip?.Stage}]" : "";
                Assert.Equal(route.Ride?.Mover, set?.Mover);
                Assert.Equal((route.Ride?.From, route.Ride?.To), (set?.From, set?.To));
                if (route.Ride == null) Assert.Equal(goal, route.Cells[^1]);
                else rides++;
                if (route.Ride is { From: null }) moving++;
                if (route.Ride?.Then?.Ride != null) chains++;
                if (rng.Next(4) == 0) continue; // another order before long

                bool fails = false;
                var log = new List<string>();
                var used = new List<Mover>();
                int getsOff = -1;
                static IEnumerable<Mover> Movers(MoveRoute r) => r.Ride is { } n ? Movers(n.Then!).Prepend(n.Mover) : Enumerable.Empty<Mover>();
                static string Told(MoveRoute r) => string.Join(" ", r.Cells.Select(c => $"{c.X},{c.Y},{c.Z}")) + $" in {r.Seconds:0.00}" + (r.Ride is { } n ? $"; {n.Mover.Name} wait {n.Wait:0.00} travel {n.Travel:0.00}; " + (n.Then != null ? Told(n.Then) : "") : "");
                void Failed(Agent a, Int3 g, Reason why) => fails = true;
                sim.Movers.TripFailed += Failed;
                var walked = new List<Int3>(); // from where the step it may be in the middle of leads
                int ticks = 0, came = -1, landed = -1;
                Note();
                for (; sim.UnderWayTo(agent) != null && ticks < 20000; ticks++)
                {
                    if (route.Ride is { From: not null } && landed < 0 && sim.Movers.TripOf(agent) is { Stage: not TripStage.Walking }) landed = ticks;
                    if (landed >= 0 && came < 0 && sim.Movers.TripOf(agent) is not { Stage: TripStage.Waiting }) came = ticks;
                    if (landed < 0) Note();
                    var on = sim.Movers.TripOf(agent) is { Stage: TripStage.Riding } riding ? riding.Mover : null;
                    if (on != null && (used.Count == 0 || used[^1] != on)) used.Add(on);
                    if (getsOff < 0 && used.Count > 0 && on != used[0]) getsOff = ticks;
                    string l = $"{agent.Cell.X},{agent.Cell.Y},{agent.Cell.Z}/{sim.Movers.TripOf(agent)?.Stage}";
                    if (log.Count == 0 || !log[^1].EndsWith(l)) log.Add($"{ticks / 60.0:0.00}:{l}");
                    sim.Step();
                }
                sim.Movers.TripFailed -= Failed;
                if (landed < 0) Note();
                void Note()
                {
                    if (walked.Count == 0 ? agent.Cell == route.Cells[0] : walked[^1] != agent.Cell) walked.Add(agent.Cell);
                }
                if (route.Ride is not { From: null }) Assert.Equal(route.Cells, walked);
                if (route.Expected is not { } expected) continue;
                known++;
                Assert.False(fails, at);
                Assert.Equal(goal, agent.Cell);
                if (route.Ride?.Wait is { } wait && Math.Abs(wait - (came - landed) * Simulation.TickSeconds) > 0.05) wrong.Add($"{at}: waited {(came - landed) / 60.0}, not {wait}, {before} {Told(route)}");
                double took = ticks * Simulation.TickSeconds;
                if (route.Ride == null)
                {
                    if (took < expected - 0.01 || took > expected + 0.05) wrong.Add($"{at}: walked for {took}, not {expected}");
                    continue;
                }
                // Up to where it gets off all is as told. From there it searches anew, and may take a way as
                // good as the one foreseen but not the same, even another lift.
                double off = route.Seconds + route.Ride.Wait!.Value + route.Ride.Travel!.Value;
                if (Math.Abs(off - getsOff * Simulation.TickSeconds) > 0.1) wrong.Add($"{at}: got off after {getsOff / 60.0}, not {off}, {before} {Told(route)}\n  really {string.Join(" ", log)}");
                if (used.SequenceEqual(Movers(route)))
                {
                    if (Math.Abs(took - expected) > 1) wrong.Add($"{at}: took {took}, not {expected}, {before} {Told(route)}\n  really {string.Join(" ", log)}");
                }
                else elsewhere++;
            }
        }
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {known}\n" + string.Join("\n", wrong.Take(12)));
        Assert.True(rides > 100 && known > 60 && chains > 10 && refused > 20 && moving > 3 && elsewhere < known / 20, $"{rides} {known} {chains} {refused} {moving} {elsewhere}");
    }

    [Fact]
    public void InRealTimeItTellsTheWayAndHowLongItTakes()
    {
        int walked = 0;
        for (int seed = 0; seed < 40; seed++)
        {
            var rng = new Random(seed);
            var sim = Game(seed);
            sim.AllySpacing = false; // nobody waits for anybody
            var agent = sim.Agents[0];
            for (int n = 0; n < 6; n++)
            {
                var goal = Somewhere(rng);
                var said = sim.PreviewMove(agent, goal, out var route);
                Assert.Equal(said, sim.OrderMove(agent, goal));
                Assert.Equal(said.Accepted, route != null);
                if (route == null) continue;
                Assert.True(route.Complete);
                Assert.Equal(0, route.Cost);
                Assert.Equal(goal, route.Cells[^1]);
                int ticks = 0;
                for (; agent.Path != null && ticks < 6000; ticks++) sim.Step();
                Assert.Equal(goal, agent.Cell);
                Assert.InRange(ticks * Simulation.TickSeconds, route.Seconds - 0.001, route.Seconds + 2.0 / 60);
                walked++;

                // And from the middle of a step.
                if (!sim.OrderMove(agent, Somewhere(rng))) continue;
                for (int i = 0; i < 7; i++) sim.Step();
                goal = Somewhere(rng);
                if (!sim.PreviewMove(agent, goal, out route)) continue;
                sim.OrderMove(agent, goal);
                for (ticks = 0; agent.Path != null && ticks < 6000; ticks++) sim.Step();
                Assert.InRange(ticks * Simulation.TickSeconds, route!.Seconds - 0.001, route.Seconds + 2.0 / 60);
            }
        }
        Assert.True(walked > 60, $"{walked}");
    }

    [Fact]
    public void OneSearchInPiecesGivesTheSameRoutesAsAFreshOneForEach()
    {
        for (int seed = 0; seed < 30; seed++)
        {
            var rng = new Random(seed);
            var sim = Game(seed);
            sim.EnterTurnMode();
            var agent = sim.ActiveAgent!;
            var kept = sim.SearchTurnRoutes(agent);
            for (int n = 0; n < 40; n++)
            {
                var goal = Somewhere(rng);
                int calls = 0;
                while (!kept.Search(goal, 5)) Assert.True(++calls < 1000);
                int known = kept.Searched;
                var route = kept.To(goal);
                Assert.Equal(known, kept.Searched); // nothing left to search
                var fresh = sim.SearchTurnRoutes(agent).To(goal);
                Assert.Equal(fresh?.Cells, route?.Cells);
                Assert.Equal(fresh?.Points, route?.Points);
                Assert.Equal(fresh?.Cost, kept.CostTo(goal));
                Assert.Equal((fresh?.Within, fresh?.Seconds), (route?.Within, route?.Seconds));
            }
        }
    }

    [Fact]
    public void ItSaysWhyAnOrderWouldBeRefusedAndStillShowsTheWay()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 3), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var a = sim.Spawn("a", new(1, 1, 1));
        var b = sim.Spawn("b", new(3, 1, 1));
        sim.EnterTurnMode();
        var active = sim.ActiveAgent!;
        var other = active == a ? b : a;

        Assert.Equal(Reason.NotYourTurn, sim.PreviewMove(other, new(8, 1, 2), out var route).Why);
        Assert.Equal(new Int3(8, 1, 2), route!.Cells[^1]);
        Assert.Equal(Reason.Occupied, sim.PreviewMove(active, other.Cell, out route).Why);
        Assert.Null(route);
        Assert.Equal(Reason.Unreachable, sim.PreviewMove(active, new(8, 5, 2), out route).Why);
        Assert.Null(route);
        Assert.True(sim.SpendActionPoints(active, active.ActionPoints));
        Assert.Equal(Reason.NotEnoughPoints, sim.PreviewMove(active, new(8, 1, 2), out route).Why);
        Assert.Equal(0, route!.Within);
        Assert.True(route.Cost > 0 && route.WithinCost == 0);
        Assert.True(sim.PreviewMove(active, active.Cell, out route));
        Assert.Equal((1, 0, true), (route!.Cells.Count, route.Cost, route.Complete));

        sim.LeaveTurnMode();
        sim.TakeOut(a);
        Assert.Equal(Reason.AgentAway, sim.PreviewMove(a, new(8, 1, 2), out route).Why);
        Assert.Null(route);
    }

    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    [Fact]
    public void LookingChangesNothing()
    {
        for (int seed = 0; seed < 10; seed++)
        {
            var sim = Game(seed);
            sim.EnterTurnMode();
            byte[] before = Saved(sim.World);
            var rng = new Random(seed);
            for (int n = 0; n < 30; n++) sim.PreviewMove(sim.Agents[n % 3], Somewhere(rng), out _);
            Assert.Equal(before, Saved(sim.World));
        }
    }
}
