using System.Diagnostics;
using Sim;

/// <summary>
/// What it takes to redraw a sea that rises: 5 by 3 chunks of water between a shore and the open edge, a pier on posts and some
/// houses standing in it. Each move lifts the whole surface a little and rebuilds what a view is told to, each chunk on its own.
/// </summary>
internal static class SeaBench
{
    private const int Width = 80, Depth = 48;

    public static void Run()
    {
        foreach (bool open in new[] { true, false })
        foreach (int level in new[] { 7, 14 }) // in the middle of a chunk, and close to its upper border
            Rise(open, level);
    }

    private static void Rise(bool open, int level)
    {
        var world = new World(MaterialTable.CreateDefault());
        ushort stone = world.Materials.Id("stone"), wood = world.Materials.Id("wood"), water = world.Materials.Id("water");
        world.SetSolidBox(new(0, 0, 0), new(Width - 1, level - 5, Depth - 1), stone);
        if (!open)
        {
            // A beach that rises along z, a pier, and two houses with floors.
            for (int z = 36; z < Depth; z++) world.SetSolidBox(new(0, level - 4, z), new(Width - 1, level - 5 + (z - 34) / 2, z), stone);
            for (int z = 8; z < 40; z++) for (int x = 20; x < 23; x++) world.SetFace(new(x, level + 1, z), Axis.Y, wood);
            foreach (int hx in new[] { 40, 60 })
                for (int y = level - 4; y <= level + 1; y++)
                for (int i = 0; i < 10; i++)
                {
                    world.SetFace(new(hx + i, y, 20), Axis.Z, wood);
                    world.SetFace(new(hx + i, y, 30), Axis.Z, wood);
                    world.SetFace(new(hx, y, 20 + i), Axis.X, wood);
                    world.SetFace(new(hx + 10, y, 20 + i), Axis.X, wood);
                }
        }
        void Fill(int y, int amount)
        {
            for (int z = 0; z < Depth; z++)
            for (int x = 0; x < Width; x++)
                if (!world.IsFullSolid(new(x, y, z))) world.SetFill(new(x, y, z), water, (byte)amount);
        }
        for (int y = level - 4; y < level; y++) Fill(y, 255);
        Fill(level, 20);

        using var tracker = new MeshTracker(world);
        tracker.Take();
        var times = new List<double>();
        double telling = 0;
        int chunks = 0, empty = 0, vertices = 0;
        long bytes = 0;
        const int moves = 60;
        var mesh = new MeshData();
        for (int move = -20; move < moves; move++)
        {
            long told = Stopwatch.GetTimestamp();
            Fill(level, 40 + (move + 20) * 2);
            var changed = tracker.Take();
            if (move >= 0) telling += Stopwatch.GetElapsedTime(told).TotalMilliseconds;
            long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            int seen = 0, none = 0, count = 0;
            foreach (var (cc, kind) in changed)
            {
                if ((kind & DirtyKind.Fill) == 0) continue;
                ChunkMesher.BuildFill(mesh, world, cc, Cutaway.None, skirts: true);
                seen++;
                count += mesh.VertexCount;
                if (mesh.VertexCount == 0) none++;
            }
            if (move < 0) continue; // getting warm
            times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            (chunks, empty, vertices) = (chunks + seen, empty + none, vertices + count);
        }
        times.Sort();
        Console.WriteLine($"{(open ? "open sea" : "shore, pier and houses"),-24} surface at {level,2}: {times[moves / 2],7:0.00} ms a move (median), best {times[0]:0.00}; "
            + $"{(double)chunks / moves:0} chunks, {(double)empty / moves:0} of them empty, {vertices / moves} vertices, {bytes / moves / 1024} KB allocated; {telling / moves:0.00} ms to change the cells and find the chunks");
    }
}
