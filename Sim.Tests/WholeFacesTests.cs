using System.Numerics;
using Sim;

namespace Sim.Tests;

/// <summary>Level fill is drawn in few large faces. They have to be the same surface as the small ones, with no crack between them.</summary>
public class WholeFacesTests
{
    private readonly record struct Point(int X, int Y, int Z)
    {
        public static Point Of(Vector3 v) => new((int)MathF.Round(v.X * 4096), (int)MathF.Round(v.Y * 4096), (int)MathF.Round(v.Z * 4096));
    }

    private readonly record struct Triangle(Vector3 A, Vector3 B, Vector3 C, Vector3 Colour, Vector3 Normal)
    {
        public Vector3 Middle => (A + B + C) / 3;
        /// <summary>Twice the area, pointing out at the front.</summary>
        public Vector3 Across => Vector3.Cross(C - A, B - A);
        public bool Level => Math.Abs(A.Y - B.Y) < 1e-4f && Math.Abs(A.Y - C.Y) < 1e-4f;
    }

    private static List<Triangle> Triangles(MeshData m)
    {
        var all = new List<Triangle>();
        for (int i = 0; i < m.Indices.Count; i += 3)
            all.Add(new(At(m.Positions, i), At(m.Positions, i + 1), At(m.Positions, i + 2), At(m.Colors, i), At(m.Normals, i)));
        return all;

        Vector3 At(List<float> of, int i) => new(of[3 * m.Indices[i]], of[3 * m.Indices[i] + 1], of[3 * m.Indices[i] + 2]);
    }

    /// <summary>A sea or a level of sand on uneven ground, with walls, floors, slabs and snow here and there, or with <paramref name="kind"/> 3 a heap of everything.</summary>
    private static World Make(int seed)
    {
        var random = new Random(seed);
        int kind = seed % 4, level = random.Next(3, 9);
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), wood = w.Materials.Id("wood"), snow = w.Materials.Id("snow"), sand = w.Materials.Id("sand"), water = w.Materials.Id("water");
        w.SetSolidBox(new(-5, 0, -5), new(36, 0, 20), stone);
        for (int z = -5; z <= 20; z++)
        for (int x = -5; x <= 36; x++)
        {
            int ground = kind == 0 ? 0 : kind == 1 ? (int)(2 + 2 * Math.Sin(x * 0.3) + 2 * Math.Cos(z * 0.25)) : random.Next(20) == 0 ? random.Next(1, 8) : 1;
            for (int y = 1; y <= ground; y++) w.SetSolid(new(x, y, z), stone);
            if (random.Next(60) == 0) w.SetSolid(new(x, ground + 1, z), wood, CellShape.Slab);
            for (int y = 1; y < 11; y++)
            {
                var p = new Int3(x, y, z);
                if (random.Next(kind == 3 ? 20 : 300) == 0) w.SetFace(p, (Axis)random.Next(3), wood);
                if (kind == 2 && y == level + 1 && x is > 4 and < 24 && z > 6) w.SetFace(p, Axis.Y, wood);
                if (w.IsFullSolid(p)) continue;
                ushort main = kind == 2 && x > 18 ? sand : water;
                if (kind == 3 && random.Next(30) == 0) w.SetFill(p, new[] { water, snow, sand }[random.Next(3)], (byte)random.Next(1, 256));
                else if (y < level) w.SetFill(p, main, 255);
                else if (y == level && seed % 5 != 0) w.SetFill(p, main, (byte)(seed * 7 % 255 + 1));
                else if (y == level + 1 && z > 12 && x < 10 && random.Next(4) != 0) w.SetFill(p, snow, (byte)random.Next(1, 256));
            }
        }
        return w;
    }

    [Fact]
    public void LargeFacesAreTheSameSurfaceInRandomWorlds()
    {
        int merged = 0;
        for (int seed = 1; seed <= 60; seed++)
        {
            var w = Make(seed);
            var cut = seed % 3 == 0 ? Cutaway.From(5, null) : Cutaway.None;
            foreach (bool skirts in new[] { true, false })
            {
                List<Triangle> small = Triangles(ChunkMesher.BuildFillInSmallFaces(w, Int3.Zero, cut, skirts)), large = Triangles(ChunkMesher.BuildFill(w, Int3.Zero, cut, skirts));
                // What is not level is drawn by the same faces as before, to the last bit.
                var before = new HashSet<Triangle>(small);
                var after = new HashSet<Triangle>(large);
                var gone = small.FindAll(t => !after.Contains(t));
                var come = large.FindAll(t => !before.Contains(t));
                merged += gone.Count - come.Count;
                foreach (var t in come) Assert.True(t.Normal == Vector3.UnitY && (t.Level ? t.Across.Y > 0 : skirts && t.Across.Y == 0), $"{seed}: {t}");
                foreach (var t in gone) Assert.True((t.Normal - Vector3.UnitY).Length() < 1e-5f, $"{seed}: {t}");

                // The others cover the same places and no more, at the same height and in the same colour.
                var faces = come.FindAll(t => t.Level);
                foreach (var t in gone)
                    if (t.Level) Assert.True(faces.Exists(f => Covers(f, t.Middle) && (f.Colour - t.Colour).Length() < 1e-4f), $"{seed}: {t}");
                Assert.Equal(Area(gone, level: true), Area(come, level: true), 0.01f);
                Assert.Equal(Area(gone, level: false), Area(come, level: false), 0.01f);
            }
        }
        Assert.True(merged > 100_000, $"{merged}");

        static float Area(List<Triangle> of, bool level) => of.Where(t => t.Level == level).Sum(t => t.Across.Length() / 2);

        static bool Covers(in Triangle t, Vector3 p)
        {
            if (Math.Abs(t.A.Y - p.Y) > 1e-4f) return false;
            return Side(t.A, t.C) && Side(t.C, t.B) && Side(t.B, t.A);
            bool Side(Vector3 a, Vector3 b) => (b.X - a.X) * (p.Z - a.Z) - (b.Z - a.Z) * (p.X - a.X) < 1e-4f;
        }
    }

    /// <summary>
    /// The outline, that is all edges with a face on one side only, is as long as with small faces. Where a point of one face lay
    /// on the edge of another, the edges would not match and count as outline on both sides.
    /// </summary>
    [Fact]
    public void NoEdgeIsLeftOpenWithinAChunkOrBetweenTwo()
    {
        for (int seed = 1; seed <= 60; seed++)
        {
            var w = Make(seed);
            List<Triangle> small = new(), large = new();
            foreach (var cc in new[] { Int3.Zero, new Int3(1, 0, 0) })
            {
                small.AddRange(Triangles(ChunkMesher.BuildFillInSmallFaces(w, cc, Cutaway.None)));
                large.AddRange(Triangles(ChunkMesher.BuildFill(w, cc, Cutaway.None)));
            }
            Assert.Equal(Outline(small), Outline(large), 0.05);
        }

        static double Outline(List<Triangle> of)
        {
            var open = new Dictionary<(Point, Point), int>();
            foreach (var t in of)
                foreach (var (a, b) in new[] { (Point.Of(t.A), Point.Of(t.B)), (Point.Of(t.B), Point.Of(t.C)), (Point.Of(t.C), Point.Of(t.A)) })
                {
                    if (a == b) continue;
                    if (open.GetValueOrDefault((b, a)) > 0) open[(b, a)]--;
                    else open[(a, b)] = open.GetValueOrDefault((a, b)) + 1;
                }
            return open.Sum(e => e.Value * new Vector3(e.Key.Item1.X - e.Key.Item2.X, e.Key.Item1.Y - e.Key.Item2.Y, e.Key.Item1.Z - e.Key.Item2.Z).Length() / 4096.0);
        }
    }

    private static World Sea()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(-8, 0, -8), new(24, 0, 24), w.Materials.Id("stone"));
        for (int z = -8; z <= 24; z++) for (int x = -8; x <= 24; x++) for (int y = 1; y <= 5; y++) w.SetFill(new(x, y, z), w.Materials.Id("water"), (byte)(y < 5 ? 255 : 90));
        return w;
    }

    [Fact]
    public void AnOpenSeaIsOneFaceAndCostsNoMemory()
    {
        var w = Sea();
        var mesh = ChunkMesher.BuildFill(w, Int3.Zero);
        Assert.Equal(65, mesh.VertexCount); // a point for every metre of the border, and the middle
        for (int i = 0; i < 3; i++) ChunkMesher.BuildFill(mesh, w, Int3.Zero, Cutaway.None, skirts: true);
        Assert.Equal(0, Allocations.Of(() => { for (int i = 0; i < 10; i++) ChunkMesher.BuildFill(mesh, w, Int3.Zero, Cutaway.None, skirts: true); }));
    }

    [Fact]
    public void AMeshIsKnownAgain()
    {
        var w = Sea();
        ulong before = ChunkMesher.BuildFill(w, Int3.Zero).Fingerprint();
        w.SetFill(new(8, 2, 8), w.Materials.Id("water"), 250); // deep below the surface
        Assert.Equal(before, ChunkMesher.BuildFill(w, Int3.Zero).Fingerprint());
        w.SetFill(new(8, 5, 8), w.Materials.Id("water"), 91);
        Assert.NotEqual(before, ChunkMesher.BuildFill(w, Int3.Zero).Fingerprint());
        Assert.Equal(new MeshData().Fingerprint(), new MeshData().Fingerprint());
    }
}
