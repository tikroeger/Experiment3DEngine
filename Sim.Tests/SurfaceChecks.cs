using Sim;

namespace Sim.Tests;

/// <summary>Geometry checks shared by the mesh tests.</summary>
internal static class SurfaceChecks
{
    /// <summary>
    /// Fails if an edge is not shared by two triangles, unless both its ends are where the
    /// surface may stop according to <paramref name="mayEnd"/>.
    /// </summary>
    public static void HasNoCracks(IEnumerable<MeshData> meshes, string what, Func<(float X, float Y, float Z), bool> mayEnd)
    {
        var edges = new Dictionary<((int, int, int), (int, int, int)), int>();
        var vertical = new Dictionary<(int, int, int), int>();
        foreach (var mesh in meshes)
        for (int t = 0; t < mesh.Indices.Count; t += 3)
        {
            var a = Key(mesh, mesh.Indices[t]);
            var b = Key(mesh, mesh.Indices[t + 1]);
            var c = Key(mesh, mesh.Indices[t + 2]);
            if (a == b || b == c || c == a) continue;
            foreach (var (from, to) in new[] { (a, b), (b, c), (c, a) })
            {
                if (from.Item1 == to.Item1 && from.Item3 == to.Item3)
                {
                    // Cut faces meeting in a vertical line may divide it differently: count by the millimetre.
                    int sign = Math.Sign(to.Item2 - from.Item2);
                    for (int y = Math.Min(from.Item2, to.Item2); y < Math.Max(from.Item2, to.Item2); y++)
                    {
                        var at = (from.Item1, y, from.Item3);
                        vertical[at] = vertical.GetValueOrDefault(at) + sign;
                    }
                    continue;
                }
                edges[(from, to)] = edges.GetValueOrDefault((from, to)) + 1;
                edges[(to, from)] = edges.GetValueOrDefault((to, from)) - 1;
            }
        }
        var open = edges.Where(e => e.Value > 0).Select(e => e.Key)
            .Where(e => !AtRest(e.Item1) || !AtRest(e.Item2)).ToList();
        Assert.True(open.Count == 0, $"{what}: {open.Count} open edges, e.g. {string.Join(" ", open.Take(4))}");
        var gaps = vertical.Where(e => e.Value != 0 && !AtRest(e.Key)).Select(e => e.Key).ToList();
        Assert.True(gaps.Count == 0, $"{what}: {gaps.Count} mm of open vertical edges, e.g. {string.Join(" ", gaps.Take(4))}");

        static (int, int, int) Key(MeshData m, int v) =>
            ((int)MathF.Round(m.Positions[v * 3] * 1000), (int)MathF.Round(m.Positions[v * 3 + 1] * 1000), (int)MathF.Round(m.Positions[v * 3 + 2] * 1000));
        bool AtRest((int X, int Y, int Z) p) => mayEnd((p.X / 1000f, p.Y / 1000f, p.Z / 1000f));
    }

    /// <summary>
    /// Looks along many parallel rays, from above at a slant, and returns how many meet the back
    /// of a triangle first: there one looks through a hole into the inside of something.
    /// </summary>
    public static int HolesSeen(IReadOnlyList<MeshData> meshes, (float X, float Y, float Z) direction,
        (float X, float Z) from, (float X, float Z) to, float step, List<string>? where = null)
    {
        // Sheared so that the rays run straight down, with the triangles sorted into a grid by x and z.
        float sx = direction.X / direction.Y, sz = direction.Z / direction.Y;
        var grid = new Dictionary<(int, int), List<(int Mesh, int Triangle)>>();
        for (int m = 0; m < meshes.Count; m++)
        for (int t = 0; t < meshes[m].Indices.Count; t += 3)
        {
            var (a, b, c) = (Point(m, t), Point(m, t + 1), Point(m, t + 2));
            for (int z = (int)MathF.Floor(Math.Min(a.Z, Math.Min(b.Z, c.Z))); z <= Math.Max(a.Z, Math.Max(b.Z, c.Z)); z++)
            for (int x = (int)MathF.Floor(Math.Min(a.X, Math.Min(b.X, c.X))); x <= Math.Max(a.X, Math.Max(b.X, c.X)); x++)
            {
                if (!grid.TryGetValue((x, z), out var list)) grid[(x, z)] = list = new();
                list.Add((m, t));
            }
        }

        int holes = 0;
        for (float rz = from.Z + 0.0137f; rz < to.Z; rz += step)
        for (float rx = from.X + 0.0071f; rx < to.X; rx += step)
        {
            if (!grid.TryGetValue(((int)MathF.Floor(rx), (int)MathF.Floor(rz)), out var near)) continue;
            float back = float.NegativeInfinity, front = float.NegativeInfinity;
            foreach (var (m, t) in near)
            {
                var (a, b, c) = (Point(m, t), Point(m, t + 1), Point(m, t + 2));
                float area = (b.X - a.X) * (c.Z - a.Z) - (c.X - a.X) * (b.Z - a.Z);
                if (MathF.Abs(area) < 1e-7f) continue;
                float u = ((rx - a.X) * (c.Z - a.Z) - (c.X - a.X) * (rz - a.Z)) / area;
                float v = ((b.X - a.X) * (rz - a.Z) - (rx - a.X) * (b.Z - a.Z)) / area;
                if (u < 0 || v < 0 || u + v > 1) continue;
                float y = a.Y + u * (b.Y - a.Y) + v * (c.Y - a.Y);
                if (area > 0) front = Math.Max(front, y);
                // Wall tops sit a few millimetres below the rim of their sides; that is no hole.
                else if (y - MathF.Floor(y) < 0.995f) back = Math.Max(back, y);
            }
            if (back < front + 1e-3f || float.IsNegativeInfinity(back)) continue;
            holes++;
            where?.Add($"({rx + sx * back:0.00}, {back:0.00}, {rz + sz * back:0.00})");
        }
        return holes;

        (float X, float Y, float Z) Point(int m, int index)
        {
            var mesh = meshes[m];
            int v = mesh.Indices[index] * 3;
            float y = mesh.Positions[v + 1];
            return (mesh.Positions[v] - sx * y, y, mesh.Positions[v + 2] - sz * y);
        }
    }
}
