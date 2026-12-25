using Sim;

namespace Sim.Tests;

/// <summary>
/// No surface of water, snow or sand lies in the plane of a floor, slab or block above it, where the two would fight over every
/// pixel, and none comes up through a floor. Beside a floor the surface goes on without a seam.
/// </summary>
public class CoplanarFillTests
{
    /// <summary>Two rooms of 16 by 16 cells side by side on a ground of stone, both filled in the cells at height 1.</summary>
    private static World Cellar(string fill, int amount)
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(-3, 0, -3), new(34, 0, 18), w.Materials.Id("stone"));
        for (int z = 0; z < 16; z++) for (int x = 0; x < 32; x++) w.SetFill(new(x, 1, z), w.Materials.Id(fill), (byte)amount);
        return w;
    }

    private static void Cover(World w, string with, int x, int y, int z)
    {
        var p = new Int3(x, y, z);
        ushort wood = w.Materials.Id("wood");
        if (with == "floor") w.SetFace(p, Axis.Y, wood);
        else if (with == "slab") w.SetSolid(p, wood, CellShape.Slab);
        else w.SetSolid(p, wood);
    }

    private readonly record struct Triangle(Vec A, Vec B, Vec C)
    {
        public float MinY => Math.Min(A.Y, Math.Min(B.Y, C.Y));
        public float MaxY => Math.Max(A.Y, Math.Max(B.Y, C.Y));
        public Int3 Column => new((int)MathF.Floor((A.X + B.X + C.X) / 3), 0, (int)MathF.Floor((A.Z + B.Z + C.Z) / 3));
        /// <summary>Is it seen from above, and not on edge?</summary>
        public bool FacesUp => (C.X - A.X) * (B.Z - A.Z) - (C.Z - A.Z) * (B.X - A.X) is > 1e-7f or < -1e-7f;
    }

    private readonly record struct Vec(float X, float Y, float Z);

    private static List<Triangle> Triangles(MeshData m)
    {
        var all = new List<Triangle>();
        for (int i = 0; i < m.Indices.Count; i += 3) all.Add(new(At(m.Indices[i]), At(m.Indices[i + 1]), At(m.Indices[i + 2])));
        return all;
        Vec At(int v) => new(m.Positions[3 * v], m.Positions[3 * v + 1], m.Positions[3 * v + 2]);
    }

    /// <summary>In every filled cell with a floor above it: no triangle in the plane of that.</summary>
    private static void AssertNoneInTheFloor(World w, Int3 chunk, Cutaway cut)
    {
        foreach (var t in Triangles(ChunkMesher.BuildFill(w, chunk, cut, skirts: true)))
        {
            if (!t.FacesUp) continue;
            var c = t.Column;
            for (int y = (chunk.Y << Chunk.Bits) + 1; y <= (chunk.Y << Chunk.Bits) + Chunk.Size; y++)
            {
                var above = new Int3(c.X, y, c.Z);
                if (cut.IsHidden(above) || w.GetFace(above, Axis.Y) == MaterialTable.Air) continue;
                Assert.False(Math.Abs(t.MinY - y) < 0.00002f && Math.Abs(t.MaxY - y) < 0.00002f && w.GetFill(above + Int3.Down).Amt > 0,
                    $"in the plane at {y}: {t}");
            }
        }
    }

    [Theory]
    [InlineData("water", "floor")]
    [InlineData("water", "slab")]
    [InlineData("water", "block")]
    [InlineData("snow", "floor")]
    [InlineData("sand", "floor")]
    [InlineData("sand", "slab")]
    public void AFullCellEndsInsideTheFloorAboveIt(string fill, string with)
    {
        for (int amount = 225; amount <= 255; amount += 5)
        {
            var w = Cellar(fill, amount);
            for (int z = 0; z < 16; z++) for (int x = 0; x < 32; x++) Cover(w, with, x, 2, z);
            foreach (var t in Triangles(ChunkMesher.BuildFill(w, Int3.Zero)))
                Assert.True(t.MaxY <= 2 - FillMesher.LidGap + 1e-5f, $"{amount}: {t}");
            // Up to where the floor begins nothing is drawn any lower than it was.
            if (amount == 225) Assert.Equal(1 + 225 / 255f, Triangles(ChunkMesher.BuildFill(w, Int3.Zero)).Max(t => t.MaxY), 1e-4f);
        }
    }

    [Fact]
    public void WithoutItsFloorInViewTheSurfaceIsWhereItIs()
    {
        var w = Cellar("water", 255);
        for (int z = 0; z < 16; z++) for (int x = 0; x < 32; x++) Cover(w, "floor", x, 2, z);
        foreach (var t in Triangles(ChunkMesher.BuildFill(w, Int3.Zero, cutY: 2)))
            if (t.Column is { X: > 0 and < 15, Z: > 0 and < 15 }) Assert.True(t.MinY == 2f && t.MaxY == 2f, $"{t}");
    }

    /// <summary>
    /// Water that reaches from under a floor into the open: along the edge of the floor both cells end in the same line, and the
    /// open one is drawn as if there were no floor anywhere.
    /// </summary>
    [Theory]
    [InlineData("water", 255)]
    [InlineData("water", 240)]
    [InlineData("sand", 255)]
    [InlineData("sand", 230)]
    public void NoSeamAtTheEdgeOfAFloor(string fill, int amount)
    {
        foreach (int edge in new[] { 8, 16 }) // within a chunk, and between two
        {
            var bare = Cellar(fill, amount);
            var w = Cellar(fill, amount);
            for (int z = 0; z < 16; z++) for (int x = edge; x < 32; x++) Cover(w, "floor", x, 2, z);

            // In small faces, which have a point every 25 cm; that large ones are the same surface is tested elsewhere.
            var open = Edge(ChunkMesher.BuildFillInSmallFaces(w, new(0, 0, 0), Cutaway.None), edge, left: true);
            var under = Edge(ChunkMesher.BuildFillInSmallFaces(w, new(edge >> 4, 0, 0), Cutaway.None), edge, left: false);
            Assert.Equal(4 * 16 + 1, open.Count);
            Assert.Equal(open, under);
            Assert.Equal(open, Edge(ChunkMesher.BuildFillInSmallFaces(bare, new(0, 0, 0), Cutaway.None), edge, left: true));
            AssertNoneInTheFloor(w, Int3.Zero, Cutaway.None);
            AssertNoneInTheFloor(w, new(1, 0, 0), Cutaway.None);
        }
    }

    /// <summary>The points on the plane x that belong to surfaces on one side of it, by z.</summary>
    private static SortedDictionary<float, float> Edge(MeshData m, float x, bool left)
    {
        var found = new SortedDictionary<float, float>();
        foreach (var t in Triangles(m))
        {
            if (!t.FacesUp || (t.A.X + t.B.X + t.C.X) / 3 < x != left) continue;
            // The lowest: layers also taper out over the floor, one cell higher.
            foreach (var v in new[] { t.A, t.B, t.C })
                if (v.X == x && v.Z is >= 0 and <= 16) found[v.Z] = Math.Min(v.Y, found.GetValueOrDefault(v.Z, float.MaxValue));
        }
        return found;
    }

    /// <summary>A pile beside a covered cell is higher than the floor of that: the slope between them must not come up through it.</summary>
    [Theory]
    [InlineData("water")]
    [InlineData("sand")]
    public void ASlopeDoesNotComeThroughTheFloor(string fill)
    {
        var w = Cellar(fill, 255);
        for (int z = 0; z < 16; z++)
        {
            for (int x = 8; x < 16; x++) Cover(w, "floor", x, 2, z);
            for (int x = 0; x < 8; x++) w.SetFill(new(x, 2, z), w.Materials.Id(fill), 200);
        }
        // In the cell under the floor. What lies on the floor belongs to the cell above and tapers out there.
        int through = 0;
        var full = ChunkMesher.BuildFill(w, Int3.Zero);
        foreach (var t in Triangles(full))
            if (t.FacesUp && t.Column.X is > 8 and < 15) Assert.True(t.MaxY <= 2 - FillMesher.LidGap + 1e-5f, $"{t}");
            else if (t.FacesUp && t.Column.X == 8 && t.MinY < 2 - FillMesher.LidGap + 1e-5f) through++;
        Assert.True(through > 0);
    }

    [Fact]
    public void NothingLiesInThePlaneOfAFloorInRandomBuildings()
    {
        for (int seed = 1; seed <= 60; seed++)
        {
            var random = new Random(seed);
            var w = new World(MaterialTable.CreateDefault());
            string[] fills = { "water", "snow", "sand" }, lids = { "floor", "slab", "block" };
            w.SetSolidBox(new(-2, 0, -2), new(17, 0, 17), w.Materials.Id("stone"));
            for (int z = -2; z < 18; z++)
            for (int x = -2; x < 18; x++)
            for (int y = 1; y < 7; y++)
            {
                if (random.Next(4) == 0) Cover(w, lids[random.Next(3)], x, y, z);
                if (random.Next(5) == 0) w.SetFace(new(x, y, z), random.Next(2) == 0 ? Axis.X : Axis.Z, w.Materials.Id("wood"));
                if (!w.IsFullSolid(new(x, y, z)) && random.Next(2) == 0)
                    w.SetFill(new(x, y, z), w.Materials.Id(fills[random.Next(3)]), (byte)(random.Next(2) == 0 ? 255 : random.Next(20, 256)));
            }
            AssertNoneInTheFloor(w, Int3.Zero, Cutaway.None);
            AssertNoneInTheFloor(w, Int3.Zero, Cutaway.From(4, null));
        }
    }

    /// <summary>A floor laid on a block: only one of the two shows its top, and only one its side.</summary>
    [Fact]
    public void AFloorOnABlockIsDrawnOnce()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(2, 0, 2), new(5, 1, 5), w.Materials.Id("stone"));
        for (int z = 2; z <= 5; z++) for (int x = 2; x <= 5; x++) Cover(w, "floor", x, 2, z);
        float up = 0, side = 0;
        foreach (var t in Triangles(ChunkMesher.BuildStructure(w, Int3.Zero)))
        {
            if (t.MinY == 2 && t.MaxY == 2) up += 0.5f;
            if (t.A.X == 6 && t.B.X == 6 && t.C.X == 6) side += Math.Abs((t.B.Y - t.A.Y) * (t.C.Z - t.A.Z) - (t.B.Z - t.A.Z) * (t.C.Y - t.A.Y)) / 2;
        }
        Assert.Equal(16, up);
        Assert.Equal(8, side, 1e-4f);
        // With the floor hidden the block has its top again.
        Assert.Equal(32, Triangles(ChunkMesher.BuildStructure(w, Int3.Zero, cutY: 2)).Count(t => t.MinY == 2 && t.MaxY == 2));
    }
}
