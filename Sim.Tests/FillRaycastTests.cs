using System.Numerics;
using Sim;

namespace Sim.Tests;

/// <summary>Rays meet fill where it is drawn, not at the walls of its cell.</summary>
public class FillRaycastTests
{
    private static World Ground()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), w.Materials.Id("stone"));
        return w;
    }

    private static void Snow(World w, Int3 at, int amount) => w.SetFill(at, w.Materials.Id("snow"), (byte)amount);

    private static RayHit Cast(World w, Vector3 from, Vector3 to, bool anyFill = false, Cutaway? cut = null)
    {
        var d = to - from;
        return GridRaycast.Cast(w, from.X, from.Y, from.Z, d.X, d.Y, d.Z, 100, cut ?? Cutaway.None, anyFill)!.Value;
    }

    [Fact]
    public void ARayPassesOverShallowSnowOntoTheGroundBehind()
    {
        var w = Ground();
        Snow(w, new(5, 1, 5), 51); // a fifth of a cell
        Vector3 from = new(3.5f, 2.5f, 5.5f), to = new(6.5f, 1f, 5.5f);

        var hit = Cast(w, from, to);
        Assert.Equal((new Int3(6, 0, 5), Int3.Up), (hit.Cell, hit.Normal));

        var old = Cast(w, from, to, anyFill: true);
        Assert.Equal((new Int3(5, 1, 5), new Int3(-1, 0, 0)), (old.Cell, old.Normal));
    }

    [Fact]
    public void ItMeetsTheTopAndTheSideAtTheirRealPlace()
    {
        var w = Ground();
        Snow(w, new(5, 1, 5), 51);

        var top = Cast(w, new(5.5f, 5, 5.5f), new(5.5f, 0, 5.5f));
        Assert.Equal((new Int3(5, 1, 5), Int3.Up), (top.Cell, top.Normal));
        Assert.Equal(3.8, top.Distance, 5);

        var side = Cast(w, new(2, 1.1f, 5.5f), new(9, 1.1f, 5.5f));
        Assert.Equal((new Int3(5, 1, 5), new Int3(-1, 0, 0)), (side.Cell, side.Normal));
        Assert.Equal(3, side.Distance, 5);

        var inside = Cast(w, new(5.5f, 1.1f, 5.5f), new(9, 1.1f, 5.5f));
        Assert.Equal((Int3.Zero, 0.0), (inside.Normal, inside.Distance));
    }

    [Fact]
    public void TheMaximumDistanceCountsToTheSurface()
    {
        var w = Ground();
        Snow(w, new(5, 1, 5), 51);
        Assert.Null(GridRaycast.Cast(w, 5.5, 5, 5.5, 0, -1, 0, 3.7));
        Assert.NotNull(GridRaycast.Cast(w, 5.5, 5, 5.5, 0, -1, 0, 3.9));
    }

    [Fact]
    public void ASaggedCellInsideAPileIsFull()
    {
        var w = Ground();
        Snow(w, new(5, 1, 5), 200);
        Snow(w, new(5, 2, 5), 100);
        var across = Cast(w, new(2, 1.95f, 5.5f), new(9, 1.95f, 5.5f));
        Assert.Equal(new Int3(5, 1, 5), across.Cell);

        // Cut open above it, its own top is what one sees.
        Assert.Equal(5 - 1 - 200 / 255.0, Cast(w, new(5.5f, 5, 5.5f), new(5.5f, 0, 5.5f), cut: new Cutaway(2)).Distance, 5);
    }

    [Fact]
    public void FallingSnowIsNotInTheWay()
    {
        var w = Ground();
        Snow(w, new(5, 6, 5), 120);
        Vector3 from = new(5.5f, 12, 5.5f), to = new(5.5f, 0, 5.5f);
        Assert.Equal(new Int3(5, 0, 5), Cast(w, from, to).Cell);
        Assert.Equal(new Int3(5, 6, 5), Cast(w, from, to, anyFill: true).Cell);
    }

    [Fact]
    public void RaysAgreeWithTheDrawnSurface()
    {
        var r = new Random(4);
        var w = Ground();
        for (int z = 0; z < 16; z++)
        for (int x = 0; x < 16; x++)
        {
            // Gentle dunes, up to two cells deep.
            int depth = (int)(255 * (1 + 0.5 * Math.Sin(x * 0.7) + 0.4 * Math.Cos(z * 0.6)));
            for (int y = 1; depth > 0; y++, depth -= 255) Snow(w, new(x, y, z), Math.Min(depth, 255));
        }
        var mesh = ChunkMesher.BuildFill(w, Int3.Zero);
        Vector3 V(int i) => new(mesh.Positions[3 * i], mesh.Positions[3 * i + 1], mesh.Positions[3 * i + 2]);

        int rays = 0, sameColumn = 0;
        for (int i = 0; i < 400; i++)
        {
            var target = new Vector3(3 + 10 * r.NextSingle(), 1.8f, 3 + 10 * r.NextSingle());
            float yaw = MathF.Tau * r.NextSingle();
            var d = Vector3.Normalize(new(MathF.Cos(yaw), -1, MathF.Sin(yaw)));
            var from = target - 4 * d;
            float drawn = float.PositiveInfinity;
            for (int t = 0; t < mesh.Indices.Count; t += 3)
                drawn = Math.Min(drawn, Meet(from, d, V(mesh.Indices[t]), V(mesh.Indices[t + 1]), V(mesh.Indices[t + 2])));
            if (float.IsInfinity(drawn)) continue;

            var hit = GridRaycast.Cast(w, from.X, from.Y, from.Z, d.X, d.Y, d.Z, 100)!.Value;
            Assert.InRange(hit.Distance, drawn - 0.8, drawn + 0.8);
            var at = from + d * (drawn + 1e-3f);
            rays++;
            if (hit.Cell.X == (int)at.X && hit.Cell.Z == (int)at.Z) sameColumn++;
        }
        Assert.True(rays > 300, $"{rays} rays met the surface");
        Assert.True(sameColumn > 0.8 * rays, $"{sameColumn} of {rays} in the column that is seen there");
    }

    private static float Meet(Vector3 from, Vector3 d, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 e1 = b - a, e2 = c - a, p = Vector3.Cross(d, e2), s = from - a, q = Vector3.Cross(s, e1);
        float det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-9f) return float.PositiveInfinity;
        float u = Vector3.Dot(s, p) / det, v = Vector3.Dot(d, q) / det, t = Vector3.Dot(e2, q) / det;
        return u < -1e-5f || v < -1e-5f || u + v > 1.00001f || t < 0 ? float.PositiveInfinity : t;
    }

    [Fact]
    public void RaysThroughSnowAllocateNothing()
    {
        var w = Ground();
        for (int x = 0; x < 16; x++) for (int z = 0; z < 16; z++) Snow(w, new(x, 1, z), 40 + 10 * x);
        int hits = 0;
        void Run()
        {
            for (int i = 0; i < 1000; i++)
                if (GridRaycast.Cast(w, 0.5, 3, 0.5, 1, -0.15, 0.6, 100) != null) hits++;
        }
        Run();
        long before = GC.GetAllocatedBytesForCurrentThread();
        Run();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(2000, hits);
    }
}
