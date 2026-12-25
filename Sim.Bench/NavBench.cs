using System.Diagnostics;
using Sim;

/// <summary>
/// What it costs to look for ways, case by case: short and long ones, none at all, several floors,
/// turn mode, a lift, and a hall full of workers in which things are built and torn down.
/// The checksum is of what came out, cell by cell: a change that is only meant to be faster leaves it alone.
/// Run with: dotnet run -c Release --project Sim.Bench nav [part of a case's name]
/// </summary>
public static class NavBench
{
    private const int Size = 96, Runs = 5;

    public static void Run(string? only)
    {
        Console.WriteLine();
        Console.WriteLine($"{"looking for ways, ms per search",-44}{"mean",9}{"worst",9}{"cells",9}{"bytes",10}  checksum");
        Case(only, "short ways in a hall", () => Searches(Hall(), 200, 3, 12));
        Case(only, "long ways through a hall", () => Searches(Hall(), 100, 60, 200));
        Case(only, "long ways, nothing but walls", () => Searches(Hall(things: false), 100, 60, 200));
        Case(only, "long ways through snow", () => Searches(Snowed(Hall()), 100, 60, 200));
        Case(only, "a winding way", () => Searches(Winding(), 40, 40, 200));
        Case(only, "no way: the goal in a small pen", () => Penned(Hall(), 5));
        Case(only, "no way: the goal in the other half", () => Penned(Hall(), 40));
        Case(only, "a house of five floors", () => Searches(House(), 100, 10, 200));
        Case(only, "small rooms, 480 doors", () => Searches(Rooms(), 60, 20, 200));
        Case(only, "small rooms, 480 doors, a lock rule", () => Searches(Rooms(rule: true), 60, 20, 200));
        Case(only, "small rooms, 480 doors, terms for opening", () => Searches(Rooms(terms: true), 60, 20, 200));
        Case(only, "from a floor to the ground and back by lift", Lift);
        Case(only, "turn mode: the way to a far cell", () => Turns(far: true));
        Case(only, "turn mode: all cells within 30 points", () => Turns(far: false));
        Case(only, "a step with 30 workers and their hauls", Workers);
    }

    /// <summary>A case: something to be done so many times, each time with cells as the answer.</summary>
    private sealed record Work(int Count, Func<int, IEnumerable<Int3>?> Do);

    private static void Case(string? only, string what, Func<Work> build)
    {
        if (only != null && !what.Contains(only, StringComparison.OrdinalIgnoreCase)) return;
        double[]? best = null;
        ulong sum = 0;
        long bytes = 0, cells = 0;
        for (int run = 0; run < Runs; run++)
        {
            var work = build();
            best ??= Enumerable.Repeat(double.MaxValue, work.Count).ToArray();
            work.Do(0); // the first search of a world gets its memory
            sum = 14695981039346656037;
            bytes = cells = 0;
            void Mix(int v) => sum = (sum ^ (uint)v) * 1099511628211;
            for (int i = 0; i < work.Count; i++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                var answer = work.Do(i);
                best[i] = Math.Min(best[i], (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);
                bytes += GC.GetAllocatedBytesForCurrentThread() - before;
                if (answer == null) { Mix(-1); continue; }
                foreach (var c in answer) { Mix(c.X); Mix(c.Y); Mix(c.Z); cells++; }
            }
        }
        Console.WriteLine($"{what,-44}{best!.Average(),9:0.000}{best!.Max(),9:0.000}{cells / best!.Length,9}{bytes / best!.Length,10}  {sum:x16}");
    }

    private static EntityDefTable Defs()
    {
        var defs = EntityDefTable.CreateDefault();
        defs.Add(new EntityDef("press") { Size = new(3, 2, 2), BlocksMovement = true, BlocksSight = true });
        return defs;
    }

    /// <summary>A hall with four rooms along one side, their doors shut but not locked, and rows of machines.</summary>
    private static Simulation Hall(bool things = true)
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        ushort stone = w.Materials.Id("stone"), brick = w.Materials.Id("brick");
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), stone);
        for (int y = 1; y <= 3; y++)
        for (int i = 0; i < Size; i++)
        {
            bool gap = i % 24 == 12 && y <= 2;
            if (!gap) w.SetFace(new(i, y, 16), Axis.Z, brick);
            if (i < 16)
                for (int x = 24; x < Size; x += 24) w.SetFace(new(x, y, i), Axis.X, brick);
        }
        if (things)
        {
            for (int x = 12; x < Size; x += 24) w.Entities.PlaceOnFace(w.Entities.Create("door"), new(x, 1, 16), Axis.Z);
            for (int x = 6; x < Size - 6; x += 8)
            for (int z = 24; z < Size - 6; z += 6)
                if ((x / 8 + z / 6) % 5 != 0) w.Entities.Spawn("press", new(x, 1, z));
        }
        else
        {
            for (int x = 6; x < Size - 6; x += 8)
            for (int z = 24; z < Size - 6; z += 6)
                if ((x / 8 + z / 6) % 5 != 0) w.SetSolidBox(new(x, 1, z), new(x + 2, 2, z + 1), brick);
        }
        return new Simulation(w);
    }

    private static Simulation Snowed(Simulation sim)
    {
        var w = sim.World;
        ushort snow = w.Materials.Id("snow");
        for (int z = 17; z < Size; z++)
        for (int x = 0; x < Size; x++)
        {
            int depth = (x * 7 + z * 13) % 90 + (x / 10 + z / 9) % 3 * 40;
            if (w.Entities.At(new(x, 1, z)).Count == 0) w.SetFill(new(x, 1, z), snow, (byte)depth);
        }
        return sim;
    }

    /// <summary>Rooms of 3 × 3 with a shut door in every wall. The rules only answer.</summary>
    private static Simulation Rooms(bool rule = false, bool terms = false)
    {
        const int size = 48;
        var w = new World(MaterialTable.CreateDefault(), Defs());
        ushort brick = w.Materials.Id("brick");
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), brick);
        for (int line = 3; line < size; line += 3)
        for (int i = 0; i < size; i++)
        {
            for (int y = i % 3 == 1 ? 3 : 1; y <= 3; y++)
            {
                w.SetFace(new(line, y, i), Axis.X, brick);
                w.SetFace(new(i, y, line), Axis.Z, brick);
            }
            if (i % 3 != 1) continue;
            w.Entities.SpawnOnFace("door", new(line, 1, i), Axis.X);
            w.Entities.SpawnOnFace("door", new(i, 1, line), Axis.Z);
        }
        var sim = new Simulation(w);
        if (rule) w.Entities.UnlockRule = (a, e) => a.Team == 7 || w.Entities.HasKeyFor(a, e);
        if (terms) sim.Verbs.SetTerms(VerbNames.Open, new VerbTerms { Cost = (_, _, c) => c });
        return sim;
    }

    /// <summary>One long way there and back between walls.</summary>
    private static Simulation Winding()
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        ushort brick = w.Materials.Id("brick");
        w.SetSolidBox(new(0, 0, 0), new(63, 0, 63), brick);
        for (int z = 4; z < 64; z += 4)
        for (int x = 0; x < 64; x++)
        for (int y = 1; y <= 3; y++)
            if (z / 4 % 2 == 0 ? x > 1 : x < 62) w.SetFace(new(x, y, z), Axis.Z, brick);
        return new Simulation(w);
    }

    /// <summary>Five floors of 40 × 40 with rooms, and stairs in two corners.</summary>
    private static Simulation House()
    {
        const int size = 40, storey = 4;
        var w = new World(MaterialTable.CreateDefault(), Defs());
        ushort stone = w.Materials.Id("stone"), brick = w.Materials.Id("brick"), wood = w.Materials.Id("wood");
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), stone);
        for (int floor = 0; floor < 5; floor++)
        {
            int y0 = 1 + floor * storey;
            if (floor > 0)
                for (int x = 0; x < size; x++)
                for (int z = 0; z < size; z++) w.SetFace(new(x, y0, z), Axis.Y, wood);
            for (int i = 0; i < size; i++)
            for (int y = y0; y < y0 + 3; y++)
                if (i % 10 != 5 || y == y0 + 2)
                    for (int line = 10; line < size; line += 10)
                    {
                        w.SetFace(new(line, y, i), Axis.X, brick);
                        w.SetFace(new(i, y, line), Axis.Z, brick);
                    }
            if (floor % 2 == 1) w.Entities.PlaceOnFace(w.Entities.Create("door"), new(10, y0, 5), Axis.X);
        }
        for (int floor = 0; floor < 4; floor++)
        foreach (int z in new[] { 1, size - 2 })
        {
            // Half blocks, each half a cell higher than the last, and a hole in the floor above.
            int y0 = 1 + floor * storey, side = floor % 2;
            for (int step = 0; step < 2 * storey; step++)
            {
                int x = side == 0 ? 1 + step : size - 2 - step;
                w.SetFace(new(x, y0 + storey, z), Axis.Y, 0);
                for (int line = 10; line < size; line += 10)
                    for (int y = y0; y < y0 + 7; y++) w.SetFace(new(line, y, z), Axis.X, 0);
                for (int y = y0; y < y0 + step / 2; y++) w.SetSolid(new(x, y, z), stone);
                if (step % 2 == 0) w.SetSolid(new(x, y0 + step / 2, z), stone, CellShape.Slab);
                else w.SetSolid(new(x, y0 + step / 2, z), stone);
            }
        }
        return new Simulation(w);
    }

    /// <summary>Ways between places drawn once and for all; the answer is the way.</summary>
    private static Work Searches(Simulation sim, int count, int least, int most)
    {
        var w = sim.World;
        var pairs = new List<(Int3 From, Int3 To)>();
        var places = Places(w);
        var random = new Random(5);
        while (pairs.Count < count)
        {
            Int3 a = places[random.Next(places.Count)], b = places[random.Next(places.Count)];
            int apart = Math.Abs(a.X - b.X) + Math.Abs(a.Z - b.Z) + 4 * Math.Abs(a.Y - b.Y);
            if (apart >= least && apart <= most) pairs.Add((a, b));
        }
        var walker = sim.Spawn("walker", pairs[0].From);
        return new(count, i => Nav.FindPath(w, pairs[i].From, pairs[i].To, mover: walker));
    }

    private static List<Int3> Places(World w)
    {
        var places = new List<Int3>();
        foreach (var cc in w.Chunks.Keys.OrderBy(c => c.Y).ThenBy(c => c.Z).ThenBy(c => c.X).ToList())
        for (int i = 0; i < Chunk.Volume; i++)
        {
            var c = new Int3(cc.X * 16 + (i & 15), cc.Y * 16 + (i >> 8), cc.Z * 16 + (i >> 4 & 15));
            if (Nav.IsStandable(w, c)) places.Add(c);
        }
        return places;
    }

    private static Work Penned(Simulation sim, int size)
    {
        var w = sim.World;
        ushort brick = w.Materials.Id("brick");
        int from = Size - size;
        for (int i = from; i < Size; i++)
        for (int y = 1; y <= 2; y++)
        {
            w.SetFace(new(from, y, i), Axis.X, brick);
            w.SetFace(new(i, y, from), Axis.Z, brick);
        }
        foreach (var e in w.Entities.All.ToList())
            if (e.Cell.X < from && e.Cell.X + 3 > from || e.Cell.Z < from && e.Cell.Z + 2 > from) w.Entities.Remove(e);
        var walker = sim.Spawn("walker", new(2, 1, 2));
        var goal = new Int3(Size - 2, 1, Size - 2);
        return new(30, i => Nav.FindPath(w, new(2 + i % 6, 1, 2 + i / 6), goal, mover: walker));
    }

    private static Work Lift()
    {
        var sim = Hall();
        var w = sim.World;
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(20, 14, 40), new(70, 14, 80), stone);
        sim.Movers.Add(new MoverSpec("lift", MoverBody.Platform(2, 2, stone), new MoverPoint[] { new(new(18, 1, 53), "a"), new(new(18, 15, 53), "b") }));
        var down = sim.Spawn("down", new(3, 1, 20));
        var up = sim.Spawn("up", new(60, 15, 70));
        sim.Step();
        return new(20, i =>
        {
            sim.PreviewMove(i % 2 == 0 ? down : up, i % 2 == 0 ? new Int3(66 - i, 15, 78) : new Int3(2, 1, 20 + i), out var route);
            return route?.Cells;
        });
    }

    private static Work Turns(bool far)
    {
        var sim = Hall();
        var walker = sim.Spawn("walker", new(48, 1, 60));
        if (far) return new(20, i => sim.SearchTurnRoutes(walker).To(new Int3(4 * i + 2, 1, i % 2 == 0 ? 2 : 93))?.Cells);
        return new(20, i => sim.ReachableCells(walker, 30 + i % 3).Select(c => c.Key with { Y = c.Value }));
    }

    /// <summary>Workers that carry things from one place to another without end, while walls come and go and doors open.</summary>
    private static Work Workers()
    {
        var sim = Hall();
        var w = sim.World;
        ushort brick = w.Materials.Id("brick");
        var places = Places(w);
        var random = new Random(9);
        var workers = new List<Agent>();
        for (int i = 0; i < 30; i++) workers.Add(sim.Spawn("w" + i, places[random.Next(places.Count)]));
        int step = 0;
        return new(400, _ =>
        {
            step++;
            if (step % 7 == 0)
            {
                var c = places[random.Next(places.Count)];
                if (w.Entities.At(c).Count == 0 && workers.TrueForAll(a => a.Cell != c)) w.SetSolid(c, w.GetSolid(c) == 0 ? brick : (ushort)0);
            }
            foreach (var a in workers)
                if (!a.Moving) sim.OrderMove(a, places[random.Next(places.Count)]);
            for (int tick = 0; tick < 6; tick++) sim.Step();
            return workers.Select(a => a.Cell);
        });
    }
}
