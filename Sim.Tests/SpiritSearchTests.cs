using Sim;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>What a search notes of the cells are the rules for people; one with a body of its own goes by others, and so does whoever searches next.</summary>
public class SpiritSearchTests
{
    private static World House(Random r, int size = 14)
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        ushort stone = w.Materials.Id("stone"), brick = w.Materials.Id("brick");
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), stone);
        for (int i = 0; i < size * size / 5; i++) w.SetSolid(new(r.Next(size), 1 + r.Next(3), r.Next(size)), stone);
        for (int i = 0; i < size * size; i++) w.SetFace(new(1 + r.Next(size - 1), 1 + r.Next(4), 1 + r.Next(size - 1)), r.Next(2) == 0 ? Axis.X : Axis.Z, brick);
        for (int i = 0; i < size * 6; i++) w.SetFace(new(r.Next(size), 4, r.Next(size)), Axis.Y, brick);
        for (int i = 0; i < 6; i++) w.Entities.SpawnOnFace("door", new(1 + r.Next(size - 1), 1, r.Next(size)), Axis.X);
        return w;
    }

    /// <summary>What the cheapest way costs, by the plain rules and nothing remembered.</summary>
    private static float? Cheapest(World w, Int3 from, Int3 to, Agent mover)
    {
        var best = new Dictionary<Int3, float> { [from] = 0 };
        var open = new PriorityQueue<Int3, float>();
        var beside = new List<(Int3, float)>();
        open.Enqueue(from, 0);
        while (open.TryDequeue(out var c, out float cost))
        {
            if (c == to) return cost;
            if (cost > best[c]) continue;
            Nav.Neighbours(w, c, beside, mover: mover);
            foreach (var (next, step) in beside)
                if (!best.TryGetValue(next, out float had) || cost + step < had) open.Enqueue(next, best[next] = cost + step);
        }
        return null;
    }

    private static float CostOf(World w, List<Int3> way, Agent mover)
    {
        float cost = 0;
        var beside = new List<(Int3 Cell, float Cost)>();
        for (int i = 1; i < way.Count; i++)
        {
            Nav.Neighbours(w, way[i - 1], beside, mover: mover);
            cost += beside.Single(n => n.Cell == way[i]).Cost;
        }
        return cost;
    }

    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(true, false, true, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, false, true)]
    public void AWayIsFoundByTheRulesOfItsBody_WhereverThereIsOne(bool walls, bool floors, bool things, bool floats)
    {
        int ways = 0, none = 0, others = 0;
        for (int seed = 0; seed < 12; seed++)
        {
            var r = new Random(seed);
            var sim = NewSim(House(r));
            var w = sim.World;
            var spots = Box3.Of(new(0, 1, 0), new(13, 4, 13)).Cells().ToList();
            var (ghost, solid) = (sim.Spawn("g", new(1, 1, 1)), sim.Spawn("s", new(2, 1, 1)));
            sim.Spirits.SetBody(ghost, new AgentBody { Walls = walls, Floors = floors, Things = things, Floats = floats });
            foreach (var who in new[] { ghost, solid, ghost, solid }) // by turns: they share the memory of the search
            {
                var places = spots.Where(c => Nav.IsStandable(w, c, mover: who)).ToList();
                if (places.Count < 2) continue;
                for (int i = 0; i < 6; i++)
                {
                    Int3 from = places[r.Next(places.Count)], to = places[r.Next(places.Count)];
                    var way = Nav.FindPath(w, from, to, mover: who);
                    var least = Cheapest(w, from, to, who);
                    Assert.Equal(least == null, way == null);
                    if (way == null) { none++; continue; }
                    // (For people the search reckons half a cell for each level there is still to go, which a stair does not cost: Nav.Heuristic.)
                    Assert.InRange(CostOf(w, way, who), least!.Value - 0.01f, least.Value + 0.01f + (who == ghost ? 0 : 0.5f * 3));
                    ways++;
                    if (who == ghost && !(Cheapest(w, from, to, solid) <= least.Value + 0.01f)) others++;
                }
            }
        }
        Assert.True(ways > 50 && others > 5, $"{ways} ways, {none} none, {others} that people do not have");
    }

    /// <summary>From within a wall, to a room without a door, in real time and in turns, and where there are lifts, whose routes are another search.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ItWalksIntoAShutRoomAndOutOfAWall(bool lifts, bool floats)
    {
        var sim = lifts ? MoverTestWorld.Lift().Sim : new Simulation(MoverTestWorld.Floor());
        var w = sim.World;
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(1, 1, 10), new(5, 3, 14), stone);
        w.SetSolidBox(new(2, 1, 11), new(4, 3, 13), MaterialTable.Air);
        var (ghost, solid) = (sim.Spawn("g", new(3, 1, 18)), sim.Spawn("s", new(4, 1, 18)));
        sim.Spirits.SetBody(ghost, new AgentBody { Walls = true, Floats = floats });
        Int3 inside = new(3, 1, 12), wall = new(3, 1, 14), before = new(3, 1, 16);
        Assert.False(sim.OrderMove(solid, inside).Accepted);
        foreach (var goal in new[] { inside, wall, before })
        {
            Assert.True(sim.OrderMove(ghost, goal).Accepted, $"{goal}");
            for (int i = 0; i < 600 && ghost.Moving; i++) sim.Step();
            Assert.Equal(goal, ghost.Cell);
        }
        foreach (var a in new[] { ghost, solid }) { a.TakesTurns = true; a.MaxActionPoints = 40; }
        sim.EnterTurnMode();
        for (int i = 0; i < 20 && sim.ActiveAgent != ghost; i++) { sim.EndTurn(); sim.Step(); }
        Assert.Equal(ghost, sim.ActiveAgent);
        var reach = sim.ReachableCells(ghost);
        Assert.Equal(8, reach[inside]); // four cells straight through the wall
        Assert.True(reach.ContainsKey(wall));
        Assert.DoesNotContain(inside, sim.ReachableCells(solid).Keys);
        Assert.True(sim.OrderMove(ghost, inside).Accepted);
        for (int i = 0; i < 600 && ghost.Cell != inside; i++) sim.Step();
        Assert.Equal(inside, ghost.Cell);
    }

    [Fact]
    public void PlatesDoNotFeelIt_AndWhatFliesAndRollsGoesThroughIt()
    {
        var defs = Defs();
        defs.Add(new EntityDef("plate") { Senses = new SenseRules { Weight = 30 } });
        defs.Add(new EntityDef("boulder") { BlocksMovement = true, Weight = 1500, Rolls = new RollRules() });
        var w = new World(MaterialTable.CreateDefault(), defs);
        w.SetSolidBox(new(0, 0, 0), new(30, 0, 10), w.Materials.Id("stone"));
        var sim = NewSim(w);
        var ghost = sim.Spawn("g", new(8, 1, 3));
        sim.Spirits.SetBody(ghost, new AgentBody { Walls = true, Things = true, Traceless = true });
        var plate = w.Entities.Spawn("plate", new(8, 1, 3))!;
        plate.Set("name", "p");
        var trap = sim.Traps.Add(TrapText.ReadTrap("trap t when=p reset=2s\nstrike 8,1,3 strength=20\nend", default));
        var boulder = w.Entities.Spawn("boulder", new(5, 1, 3))!;
        var coin = w.Entities.Spawn("coin", new(2, 1, 3))!;
        var hit = new List<string>();
        sim.Flights.Happened += n => { if (n.Kind == FlightNewsKind.HitAgent) hit.Add("coin"); };
        sim.Rolling.Happened += n => { if (n.Kind == RollNewsKind.HitAgent) hit.Add("boulder"); };
        for (int i = 0; i < 30; i++) sim.Step();
        Assert.Equal(TrapState.Ready, trap.State);
        Assert.NotNull(sim.Flights.Launch(coin, new Vec3d(4.5, 2.6, 3.5), new(9000, 1000, 0)));
        for (int i = 0; i < 60; i++) sim.Step();
        Assert.True(sim.Rolling.Push(boulder, new(1, 0, 0), 5000));
        for (int i = 0; i < 200; i++) sim.Step();
        Assert.True(boulder.Cell.X > 9, $"{boulder.Cell}");
        Assert.Empty(hit);
        Assert.Equal(new Int3(8, 1, 3), ghost.Cell);
    }
}
