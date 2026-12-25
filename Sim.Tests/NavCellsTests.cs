using Sim;

namespace Sim.Tests;

/// <summary>
/// A search for a way notes what it has found out about each cell (<c>NavCells</c>). It must not show:
/// here the same searches are written down once more in the plainest form, asking
/// <see cref="Nav.Neighbours"/> about every step, and both have to come to the same, also between equally good ways.
/// </summary>
public class NavCellsTests
{
    internal static List<Int3>? PlainPath(World w, Int3 start, Int3 goal, int most, int wade, Agent? mover)
    {
        if (mover?.Body == null && !Nav.IsStandable(w, start, ignoreFill: true, mover: mover)) return null;
        if (start == goal) return new() { start };
        if (!Nav.IsStandable(w, goal, wadeBonus: wade, mover: mover)) return null;
        var open = new PriorityQueue<Int3, float>();
        var best = new Dictionary<Int3, float> { [start] = 0 };
        var from = new Dictionary<Int3, Int3>();
        var next = new List<(Int3 Cell, float Cost)>();
        open.Enqueue(start, Left(start));
        while (open.TryDequeue(out var c, out float priority))
        {
            if (c == goal)
            {
                var way = new List<Int3> { c };
                while (from.TryGetValue(c, out c)) way.Add(c);
                way.Reverse();
                return way;
            }
            if (priority > best[c] + Left(c) + 0.0001f) continue;
            if (--most < 0) return null;
            Nav.Neighbours(w, c, next, wadeBonus: wade, mover: mover);
            foreach (var (n, step) in next)
            {
                float cost = best[c] + step;
                if (best.TryGetValue(n, out float old) && old <= cost) continue;
                best[n] = cost;
                from[n] = c;
                open.Enqueue(n, cost + Left(n));
            }
        }
        return null;

        float Left(Int3 c) => Nav.Heuristic(c, goal, mover?.Body != null);
    }

    internal static Dictionary<Int3, int> PlainCosts(World w, Int3 start, int budget, Agent agent)
    {
        var cost = new Dictionary<Int3, int> { [start] = 0 };
        var open = new PriorityQueue<Int3, int>();
        var next = new List<(Int3 Cell, float Cost)>();
        open.Enqueue(start, 0);
        while (open.TryDequeue(out var c, out int sum))
        {
            if (sum > cost[c]) continue;
            Nav.Neighbours(w, c, next, wadeBonus: agent.WadeBonus, mover: agent);
            foreach (var (n, _) in next)
            {
                int total = sum + Nav.StepPoints(w, c, n, agent);
                if (total > budget || cost.TryGetValue(n, out int old) && old <= total) continue;
                cost[n] = total;
                open.Enqueue(n, total);
            }
        }
        return cost;
    }

    /// <summary>A house of two floors across chunk borders, with doors, stairs, snow and things standing about.</summary>
    internal static Simulation House(Random r)
    {
        var sim = new Simulation(new World(MaterialTable.CreateDefault()));
        var w = sim.World;
        ushort brick = w.Materials.Id("brick");
        w.SetSolidBox(new(-10, 0, -10), new(21, 0, 21), brick);
        for (int x = -10; x <= 21; x++) for (int z = -10; z <= 5; z++) w.SetFace(new(x, 4, z), Axis.Y, brick);
        for (int i = 0; i < 4; i++)
        {
            w.SetSolid(new(i, 1 + i, 9 - i), brick);
            w.SetFace(new(i, 4, 5), Axis.Y, 0);
        }
        for (int i = 0; i < 25; i++) Change(sim, r);
        for (int i = 0; i < 3; i++) sim.Spawn("a" + i, new(r.Next(-10, 22), 1, r.Next(-10, 22))).WadeBonus = 60 * i;
        if (r.Next(2) == 0) sim.Agents[1].Leap = new LeapRules { Cost = 3 + r.Next(3), Points = 5 + r.Next(5) };
        return sim;
    }

    internal static void Change(Simulation sim, Random r)
    {
        var w = sim.World;
        var c = new Int3(r.Next(-10, 20), r.Next(4) == 0 ? 4 : 1, r.Next(-10, 20));
        var axis = r.Next(2) == 0 ? Axis.X : Axis.Z;
        var along = axis == Axis.X ? new Int3(0, 0, 1) : new Int3(1, 0, 0);
        switch (r.Next(6))
        {
            case 0:
                for (int i = 0; i < 9; i++) for (int y = 0; y < 3; y++) w.SetFace(c + new Int3(along.X * i, y, along.Z * i), axis, w.Materials.Id("wood"));
                break;
            case 1:
                for (int y = 0; y < 2; y++) w.SetFace(c + new Int3(0, y, 0), axis, 0);
                var door = w.Entities.Create("door");
                if (!w.Entities.PlaceOnFace(door, c, axis)) w.Entities.Remove(door);
                else if (r.Next(3) == 0) door.Set(StateKeys.Locked, true);
                break;
            case 2: w.SetSolid(c, r.Next(3) == 0 ? (ushort)0 : w.Materials.Id("stone"), r.Next(2) == 0 ? CellShape.Slab : CellShape.Full); break;
            case 3: w.Entities.Spawn("chest", c); break;
            default:
                for (int i = 0; i < 12; i++) w.SetFill(c + new Int3(i % 4, 0, i / 4), w.Materials.Id("snow"), (byte)r.Next(256));
                break;
        }
    }

    [Fact]
    public void WaysAndPricesAreThoseOfThePlainSearch()
    {
        int found = 0, none = 0;
        for (int seed = 0; seed < 5; seed++)
        {
            var r = new Random(seed);
            var sim = House(r);
            for (int i = 0; i < 30; i++)
            {
                Change(sim, r);
                if (i % 10 == 9)
                {
                    // Into the same world: what the last search has left behind belongs to another one.
                    using var file = new MemoryStream();
                    WorldSerializer.Save(sim.World, file);
                    file.Position = 0;
                    WorldSerializer.LoadInto(sim.World, file);
                }
                var a = sim.Agents[r.Next(sim.Agents.Count)];
                Int3 from = a.Cell, to = new(r.Next(-10, 22), r.Next(3) == 0 ? 4 : 1, r.Next(-10, 22));
                int most = r.Next(5) == 0 ? r.Next(200) : 20000;
                var way = Nav.FindPath(sim.World, from, to, most, wadeBonus: a.WadeBonus, mover: a);
                Assert.Equal(PlainPath(sim.World, from, to, most, a.WadeBonus, a), way);
                if (way == null) none++; else found++;

                if (i % 5 != 0 || !Nav.IsStandable(sim.World, from, ignoreFill: true)) continue;
                var plain = PlainCosts(sim.World, from, 25, a);
                Assert.Equal(plain.ToList(), sim.WalkCosts(from, 25, a, 20000).ToList()); // in the same order, too
                // One search for all goals, a few cells at a time, knows the same prices.
                var routes = sim.SearchTurnRoutes(a);
                foreach (var (cell, points) in plain.Where((_, n) => n % 40 == 0))
                {
                    while (!routes.Search(cell, 7)) { }
                    if (from == routes.Start) Assert.Equal(points, routes.CostTo(cell));
                }
            }
        }
        Assert.True(found > 30 && none > 15, $"{found} ways, {none} times none");
    }

    [Fact]
    public void ASearchAllocatesOnlyItsAnswer()
    {
        var w = House(new Random(3)).World;
        w.SetSolidBox(new(0, 0, 30), new(30, 0, 60), w.Materials.Id("brick")); // apart, and too large for the look back from the goal
        Int3 start = new(-9, 1, -9), goal = new(20, 1, 20);
        for (int x = -10; x <= 21; x++) foreach (int z in new[] { -9, 20 }) for (int y = 1; y < 3; y++) { w.SetSolid(new(x, y, z), 0); w.SetFill(new(x, y, z), 0, 0); }
        Assert.Null(Nav.FindPath(w, start, new(15, 1, 45)));
        Assert.Equal(0, Allocations.Of(() => Nav.FindPath(w, start, new(15, 1, 45))));
        var way = Nav.FindPath(w, start, goal);
        Assert.NotNull(way);
        long answer = Allocations.Of(() => new List<Int3>(way.Count).Add(default));
        Assert.Equal(answer, Allocations.Of(() => Nav.FindPath(w, start, goal)));
    }

    [Fact]
    public void ARuleMaySearchAndBuildInTheMiddleOfASearch()
    {
        var sim = new Simulation(new World(MaterialTable.CreateDefault()));
        var w = sim.World;
        ushort brick = w.Materials.Id("brick");
        w.SetSolidBox(new(0, 0, 0), new(20, 0, 8), brick);
        for (int z = 0; z <= 8; z++) for (int y = 1; y < 3; y++) if (z != 4) w.SetFace(new(10, y, z), Axis.X, brick);
        var door = w.Entities.Create("door");
        Assert.True(w.Entities.PlaceOnFace(door, new(10, 1, 4), Axis.X));
        door.Set(StateKeys.Locked, true);
        var a = sim.Spawn("a", new(2, 1, 4));
        List<Int3>? inner = null;
        w.Entities.UnlockRule = (_, _) =>
        {
            if (inner != null) return true;
            inner = Nav.FindPath(w, new(1, 1, 1), new(8, 1, 7));
            for (int z = 0; z <= 8; z++) if (z != 1) for (int y = 1; y < 3; y++) w.SetSolid(new(13, y, z), brick);
            return true;
        };
        // The new wall counts at once for the search that is under way.
        var way = Nav.FindPath(w, a.Cell, new(18, 1, 4), mover: a);
        Assert.Equal(PlainPath(w, new(1, 1, 1), new(8, 1, 7), 20000, 0, null), inner);
        Assert.Contains(new Int3(13, 1, 1), way!);
    }

    /// <summary>
    /// Behind the door lies a row of cells with a gap at each end, one of them nearer. What the rule does closes the near one,
    /// of which the search knows already. Whatever kind of change it is, the way leads through the other.
    /// </summary>
    [Theory]
    [InlineData("a wall")]
    [InlineData("a thin wall")]
    [InlineData("a thing")]
    [InlineData("a window")]
    [InlineData("snow")]
    [InlineData("thin ice")]
    [InlineData("deeper snow is too deep now")]
    public void WhatARuleChangesCountsAtOnce(string change)
    {
        var defs = EntityDefTable.CreateDefault();
        defs.Add(new EntityDef("crate") { BlocksMovement = true });
        var w = new World(MaterialTables.Freezing(MaterialTable.CreateDefault()), defs) { AmbientTemperature = -5 };
        var sim = new Simulation(w);
        ushort brick = w.Materials.Id("brick"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, -1, 0), new(20, 0, 8), brick);
        for (int y = 1; y < 3; y++)
        for (int z = 0; z <= 8; z++)
        {
            if (z is not (4 or 3)) w.SetFace(new(5, y, z), Axis.X, brick);
            if (z is not (4 or 8)) w.SetSolid(new(8, y, z), brick);
        }
        // One opening is free, so that the search comes by the gap before it has asked about the door.
        foreach (int z in new[] { 3, 4 })
        {
            var door = w.Entities.SpawnOnFace("door", new(5, 1, z), Axis.X)!;
            door.Set(StateKeys.Locked, z == 4);
            door.Set(StateKeys.Open, z == 3);
        }
        var near = new Int3(8, 1, 4);
        if (change == "thin ice")
        {
            w.SetSolid(near + Int3.Down, 0);
            w.SetFill(near + Int3.Down, w.Materials.Id("water"), 255);
            sim.Ice.Freeze(near + Int3.Down, 255);
        }
        if (change.StartsWith("deeper")) w.SetFill(near, snow, 60);
        var a = sim.Spawn("a", new(4, 1, 5));
        Assert.Contains(near, Nav.FindPath(w, a.Cell, new(12, 1, 4), mover: a)!);

        int asked = 0;
        w.Entities.UnlockRule = (_, _) =>
        {
            if (asked++ > 0) return true;
            switch (change)
            {
                case "a wall": w.SetSolid(near, brick); break;
                case "a thin wall": w.SetFace(near, Axis.X, brick); break;
                case "a thing": w.Entities.Spawn("crate", near); break;
                case "a window": w.Entities.SpawnOnFace("window", near, Axis.X); break;
                case "snow": w.SetFill(near, snow, 255); w.SetFill(near + Int3.Up, snow, 200); break;
                case "thin ice": sim.Ice.Thaw(near + Int3.Down, 255); break;
                default: w.Materials.Override(w.Materials[snow] with { WadeLimit = 20 }); break;
            }
            return true;
        };
        var way = Nav.FindPath(w, a.Cell, new(12, 1, 4), mover: a)!;
        Assert.True(asked > 0);
        Assert.Contains(new Int3(8, 1, 8), way);
        Assert.Equal(PlainPath(w, a.Cell, new(12, 1, 4), 20000, 0, a), way);
    }

    /// <summary>A rule that only answers does not cost a second look at the cells, however many doors there are.</summary>
    [Fact]
    public void ARuleThatChangesNothingCostsNoSecondLook()
    {
        var w = new World(MaterialTable.CreateDefault());
        var sim = new Simulation(w);
        ushort brick = w.Materials.Id("brick");
        w.SetSolidBox(new(0, 0, 0), new(40, 0, 2), brick);
        for (int x = 4; x <= 36; x += 4)
        {
            for (int z = 0; z < 3; z++) for (int y = 1; y < 3; y++) if (z != 1) w.SetFace(new(x, y, z), Axis.X, brick);
            w.Entities.SpawnOnFace("door", new(x, 1, 1), Axis.X)!.Set(StateKeys.Locked, true);
        }
        var a = sim.Spawn("a", new(1, 1, 1));
        int asked = 0;
        w.Entities.UnlockRule = (_, _) => { asked++; return true; };
        sim.Verbs.SetTerms(VerbNames.Open, new VerbTerms { Cost = (_, _, c) => c });
        Assert.NotNull(Nav.FindPath(w, a.Cell, new(39, 1, 1), mover: a));
        int looks = w.SpareNavCells!.Looks;
        asked = 0;
        Assert.NotNull(Nav.FindPath(w, a.Cell, new(39, 1, 1), mover: a));
        Assert.True(asked >= 9);
        Assert.Equal(looks + 1, w.SpareNavCells!.Looks); // the one at its beginning
    }

    [Fact]
    public void ARuleCannotUseTheTurnSearchItIsAskedBy()
    {
        var sim = new Simulation(new World(MaterialTable.CreateDefault()));
        var w = sim.World;
        ushort brick = w.Materials.Id("brick");
        w.SetSolidBox(new(0, 0, 0), new(30, 0, 12), brick);
        for (int z = 0; z <= 12; z++) for (int y = 1; y < 3; y++) if (z != 4) w.SetFace(new(10, y, z), Axis.X, brick);
        var door = w.Entities.Create("door");
        Assert.True(w.Entities.PlaceOnFace(door, new(10, 1, 4), Axis.X));
        door.Set(StateKeys.Locked, true);
        var a = sim.Spawn("a", new(2, 1, 4));
        TurnRoutes? routes = null;
        bool own = false;
        w.Entities.UnlockRule = (_, _) => own || routes == null || routes.CostTo(new(9, 1, 4)) + routes.CostTo(new(20, 1, 9)) > 0;
        int points = PlainCosts(w, a.Cell, 10000, a)[new(20, 1, 9)];
        routes = sim.SearchTurnRoutes(a);
        // It would settle cells while others are only half looked at, and prices would come out too high.
        Assert.Throws<InvalidOperationException>(() => routes.CostTo(new(20, 1, 9)));
        own = true;
        Assert.Equal(points, routes.CostTo(new(20, 1, 9)));
    }

    [Fact]
    public void ASearchKeepsNothingOfTheWorld()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(40, 0, 40), w.Materials.Id("brick"));
        Assert.NotNull(Nav.FindPath(w, new(1, 1, 1), new(39, 1, 39)));
        Assert.True(w.SpareNavCells!.IsEmpty);
    }
}
