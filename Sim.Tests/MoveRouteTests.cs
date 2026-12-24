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

    [Fact]
    public void AnOrderInATurnDoesWhatThePreviewSaid()
    {
        int whole = 0, part = 0, none = 0;
        for (int seed = 0; seed < 60; seed++)
        {
            var rng = new Random(seed);
            var sim = Game(seed);
            sim.EnterTurnMode();
            for (int turn = 0; turn < 9; turn++)
            {
                var agent = sim.ActiveAgent!;
                var goal = Somewhere(rng);
                var said = sim.PreviewMove(agent, goal, out var route);
                int before = agent.ActionPoints;
                Assert.Equal(before, agent.ActionPoints);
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
