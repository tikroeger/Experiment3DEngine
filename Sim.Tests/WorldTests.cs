using Sim;

namespace Sim.Tests;

public class WorldTests
{
    private static World NewWorld() => new(MaterialTable.CreateDefault());

    [Fact]
    public void CellsRoundTripAcrossChunksAndNegativeCoordinates()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone");
        var cells = new[] { new Int3(0, 0, 0), new Int3(15, 15, 15), new Int3(16, 0, 0), new Int3(-1, -1, -1), new Int3(-17, 40, 100) };
        foreach (var c in cells) w.SetSolid(c, stone);
        foreach (var c in cells) Assert.Equal(stone, w.GetSolid(c));
        Assert.Equal(MaterialTable.Air, w.GetSolid(new Int3(1, 0, 0)));
        Assert.Equal(new Int3(-1, -1, -1), World.ChunkOf(new Int3(-1, -1, -1)));
        Assert.Equal(new Int3(-2, 2, 6), World.ChunkOf(new Int3(-17, 40, 100)));
    }

    [Fact]
    public void FullSolidDisplacesFillButSlabKeepsIt()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
        var p = new Int3(3, 3, 3);

        w.SetFill(p, snow, 100);
        w.SetSolid(p, stone, CellShape.Slab);
        Assert.Equal((snow, (byte)100), w.GetFill(p));

        w.SetSolid(p, stone);
        Assert.Equal((MaterialTable.Air, (byte)0), w.GetFill(p));

        w.SetFill(p, snow, 50); // ignored: cell is a full solid
        Assert.Equal((byte)0, w.GetFill(p).Amt);
    }

    [Fact]
    public void EditOnChunkBorderDirtiesExistingNeighbour()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone");
        w.SetSolid(new Int3(20, 0, 0), stone); // creates chunk (1,0,0)
        w.TakeDirty();

        w.SetSolid(new Int3(15, 0, 5), stone); // border of chunk (0,0,0), next to (1,0,0)
        var dirty = w.TakeDirty();
        Assert.Contains(new Int3(0, 0, 0), dirty);
        Assert.Contains(new Int3(1, 0, 0), dirty);
        Assert.Equal(2, dirty.Count);
        Assert.Empty(w.TakeDirty());
    }

    [Fact]
    public void RaycastHitsFirstCellAndReportsEntryFace()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), stone);
        w.SetFill(new(4, 1, 4), snow, 10);

        var down = GridRaycast.Cast(w, 2.5, 10, 2.5, 0, -1, 0, 100);
        Assert.Equal(new Int3(2, 0, 2), down!.Value.Cell);
        Assert.Equal(Int3.Up, down.Value.Normal);
        Assert.Equal(new Int3(2, 1, 2), down.Value.OpenCell);
        Assert.Equal(9.0, down.Value.Distance, 6);

        var ontoSnow = GridRaycast.Cast(w, 4.5, 10, 4.5, 0, -1, 0, 100);
        Assert.Equal(new Int3(4, 1, 4), ontoSnow!.Value.Cell);

        var sideways = GridRaycast.Cast(w, -5, 0.5, 3.5, 1, 0, 0, 100);
        Assert.Equal(new Int3(0, 0, 3), sideways!.Value.Cell);
        Assert.Equal(new Int3(-1, 0, 0), sideways.Value.Normal);

        Assert.Null(GridRaycast.Cast(w, 2.5, 10, 2.5, 0, 1, 0, 100));
        Assert.Null(GridRaycast.Cast(w, 2.5, 10, 2.5, 0, -1, 0, 5));
    }

    [Fact]
    public void RaycastIgnoresCellsAboveTheCut()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone");
        w.SetSolid(new(0, 0, 0), stone);
        w.SetSolid(new(0, 5, 0), stone);

        Assert.Equal(new Int3(0, 5, 0), GridRaycast.Cast(w, 0.5, 10, 0.5, 0, -1, 0, 100)!.Value.Cell);
        Assert.Equal(new Int3(0, 0, 0), GridRaycast.Cast(w, 0.5, 10, 0.5, 0, -1, 0, 100, cutY: 5)!.Value.Cell);
    }

    [Fact]
    public void MesherCullsHiddenFaces()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone");

        w.SetSolid(new(1, 1, 1), stone);
        Assert.Equal(12, ChunkMesher.Build(w, Int3.Zero).TriangleCount);

        w.SetSolid(new(2, 1, 1), stone);
        Assert.Equal(20, ChunkMesher.Build(w, Int3.Zero).TriangleCount);

        // A slab does not hide its neighbour's side, and always shows its own top.
        w.SetSolid(new(2, 1, 1), stone, CellShape.Slab);
        Assert.Equal(2 * (6 + 5), ChunkMesher.Build(w, Int3.Zero).TriangleCount);
    }

    [Fact]
    public void MesherCutawayRemovesUpperCellsAndCapsTheCut()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(1, 0, 1), new(1, 3, 1), stone); // a 4-high pillar

        Assert.Equal(2 * (4 * 4 + 2), ChunkMesher.Build(w, Int3.Zero).TriangleCount);
        Assert.Equal(2 * (2 * 4 + 2), ChunkMesher.Build(w, Int3.Zero, cutY: 2).TriangleCount);
        Assert.Equal(0, ChunkMesher.Build(w, Int3.Zero, cutY: 0).TriangleCount);
    }

    [Fact]
    public void MesherFillIsBlendedIntoTheGround()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(4, 0, 4), stone);
        int groundTriangles = ChunkMesher.Build(w, Int3.Zero).TriangleCount;
        w.SetFill(new(2, 1, 2), snow, 51); // a fifth of a cell

        var mesh = ChunkMesher.Build(w, Int3.Zero);
        // Four triangles on the cell itself; around it the surface tapers out over two
        // triangles on each side and a single corner-cutting one on each diagonal. No vertical sides.
        Assert.Equal(groundTriangles + 4 + 4 * 2 + 4 * 1, mesh.TriangleCount);

        // A lone patch (true height 1.2) is pulled down towards the ground at y = 1 on all sides,
        // and reaches the ground exactly at the outer corners of the surrounding cells.
        float max = 0;
        bool touchesGroundAtOuterEdge = false;
        for (int i = 0; i < mesh.Positions.Count; i += 3)
        {
            float x = mesh.Positions[i], y = mesh.Positions[i + 1], z = mesh.Positions[i + 2];
            bool onSlope = mesh.Normals[i + 1] is > 0.5f and < 1f;
            if (!onSlope) continue;
            max = MathF.Max(max, y);
            if (x == 1f && z == 2f && y == 1f) touchesGroundAtOuterEdge = true;
        }
        Assert.Equal(1.05f, max, 3);
        Assert.True(touchesGroundAtOuterEdge);
    }

    [Fact]
    public void MesherLevelFillStaysFlat()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone"), water = w.Materials.Id("water");
        // A walled basin, two by two, filled to the same level.
        w.SetSolidBox(new(0, 0, 0), new(3, 1, 3), stone);
        w.SetSolidBox(new(1, 1, 1), new(2, 1, 2), 0);
        for (int z = 1; z <= 2; z++)
        for (int x = 1; x <= 2; x++)
            w.SetFill(new(x, 1, z), water, 128);

        var mesh = ChunkMesher.Build(w, Int3.Zero);
        float level = 1 + 128 / 255f;
        for (int i = 0; i < mesh.Positions.Count; i += 3)
        {
            float y = mesh.Positions[i + 1];
            bool inBasin = mesh.Positions[i] is > 0.99f and < 3.01f && mesh.Positions[i + 2] is > 0.99f and < 3.01f;
            if (inBasin && y > 1.001f && y < 1.999f) Assert.Equal(level, y, 3);
        }
    }

    [Fact]
    public void MesherBuildsWallSegmentsAndCornerPosts()
    {
        var w = NewWorld();
        ushort brick = w.Materials.Id("brick");

        // One free-standing wall face: a segment (2 sides + top) and two end posts (3 sides + top each).
        w.SetFace(new(2, 0, 2), Axis.X, brick);
        Assert.Equal(2 * (3 + 4 + 4), ChunkMesher.Build(w, Int3.Zero).TriangleCount);

        // An L-corner shares the post at the corner.
        w.SetFace(new(2, 0, 2), Axis.Z, brick);
        Assert.Equal(2 * (3 + 3 + 4 + 4 + 3), ChunkMesher.Build(w, Int3.Zero).TriangleCount);

        // All wall geometry stays within the wall thickness of the grid lines.
        var mesh = ChunkMesher.Build(w, Int3.Zero);
        for (int i = 0; i < mesh.Positions.Count; i += 3)
        {
            float x = mesh.Positions[i], z = mesh.Positions[i + 2];
            Assert.True(MathF.Abs(x - 2) <= ChunkMesher.WallHalf + 1e-4f || MathF.Abs(z - 2) <= ChunkMesher.WallHalf + 1e-4f);
        }
    }

    [Fact]
    public void RaycastStopsAtThinWallsFromBothSides()
    {
        var w = NewWorld();
        w.SetFace(new(5, 1, 0), Axis.X, w.Materials.Id("brick"));

        var fromWest = GridRaycast.Cast(w, 2.5, 1.5, 0.5, 1, 0, 0, 100)!.Value;
        Assert.True(fromWest.IsFace);
        Assert.Equal(new Int3(4, 1, 0), fromWest.OpenCell);
        Assert.Equal(new Int3(5, 1, 0), fromWest.FaceCell);
        Assert.Equal(Axis.X, fromWest.FaceAxis);
        Assert.Equal(2.5, fromWest.Distance, 6);

        var fromEast = GridRaycast.Cast(w, 7.5, 1.5, 0.5, -1, 0, 0, 100)!.Value;
        Assert.Equal(new Int3(5, 1, 0), fromEast.OpenCell);
        Assert.Equal(new Int3(5, 1, 0), fromEast.FaceCell);

        Assert.Null(GridRaycast.Cast(w, 2.5, 2.5, 0.5, 1, 0, 0, 100)); // passes above the wall
    }

    [Fact]
    public void SaveLoadRoundTripsTheDemoWorld()
    {
        var original = DemoWorld.Create();
        using var ms = new MemoryStream();
        WorldSerializer.Save(original, ms);

        var copy = NewWorld();
        copy.SetSolid(new Int3(500, 500, 500), copy.Materials.Id("stone")); // must disappear on load
        ms.Position = 0;
        WorldSerializer.LoadInto(copy, ms);

        Assert.Equal(original.Chunks.Count, copy.Chunks.Count);
        foreach (var (cc, chunk) in original.Chunks)
        {
            var other = copy.Chunks[cc];
            Assert.Equal(chunk.Solid, other.Solid);
            Assert.Equal(chunk.Shape, other.Shape);
            Assert.Equal(chunk.FillMat, other.FillMat);
            Assert.Equal(chunk.FillAmt, other.FillAmt);
            Assert.Equal(chunk.FaceX, other.FaceX);
            Assert.Equal(chunk.FaceY, other.FaceY);
            Assert.Equal(chunk.FaceZ, other.FaceZ);
        }
        Assert.Contains(World.ChunkOf(new Int3(500, 500, 500)), copy.TakeDirty());
    }

    [Fact]
    public void LoadRemapsMaterialsByName()
    {
        var a = NewWorld();
        a.SetSolid(Int3.Zero, a.Materials.Id("brick"));
        a.SetFill(Int3.Up, a.Materials.Id("water"), 77);
        using var ms = new MemoryStream();
        WorldSerializer.Save(a, ms);

        var table = new MaterialTable();
        table.Add(new("water", MaterialKind.Liquid, 0, 0, 1));
        table.Add(new("extra", MaterialKind.Solid, 1, 1, 1));
        table.Add(new("brick", MaterialKind.Solid, 1, 0, 0));
        foreach (var name in new[] { "stone", "grass", "wood", "roof", "snow", "sand" })
            table.Add(new(name, MaterialKind.Solid, 0, 0, 0));
        var b = new World(table);
        ms.Position = 0;
        WorldSerializer.LoadInto(b, ms);

        Assert.Equal(table.Id("brick"), b.GetSolid(Int3.Zero));
        Assert.Equal((table.Id("water"), (byte)77), b.GetFill(Int3.Up));
    }

    [Fact]
    public void LoadOfCorruptFileLeavesWorldUntouched()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone");
        w.SetSolid(Int3.Zero, stone);
        using var ms = new MemoryStream(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
        Assert.ThrowsAny<Exception>(() => WorldSerializer.LoadInto(w, ms));
        Assert.Equal(stone, w.GetSolid(Int3.Zero));
    }

    [Fact]
    public void WallCutCoversOnlyTheBuildingTheCellIsIn()
    {
        var w = DemoWorld.Create();
        Assert.Equal(WallCut.None, WallCut.Around(w, DemoWorld.PartyStart[0])); // outdoors

        var inside = new Int3(12, 1, 12);
        var cut = WallCut.Around(w, inside);
        Assert.Equal(DemoWorld.UpperY, WallCut.CeilingAbove(w, inside));
        Assert.True(cut.IsLow(new Int3(DemoWorld.HouseX0, 1, 12)));          // west wall, own storey
        Assert.True(cut.IsLow(new Int3(DemoWorld.HouseX1 + 1, 1, 12)));      // east wall
        Assert.True(cut.IsHidden(new Int3(DemoWorld.HouseX0, 2, 12)));       // the wall above it
        Assert.False(cut.Affects(new Int3(DemoWorld.HouseX0 - 4, 1, 12)));   // something out in the yard
        Assert.False(cut.Affects(new Int3(DemoWorld.HouseX0, 0, 12)));       // below the storey

        // Lowered walls make the mesh smaller, and a ray passes where they were.
        int full = 0, lowered = 0;
        foreach (var cc in w.Chunks.Keys)
        {
            full += ChunkMesher.Build(w, cc, DemoWorld.UpperY).TriangleCount;
            lowered += ChunkMesher.Build(w, cc, DemoWorld.UpperY, cut).TriangleCount;
        }
        Assert.True(lowered < full);
        Assert.True(GridRaycast.Cast(w, 5.5, 1.5, 10.5, 1, 0, 0, 100, DemoWorld.UpperY)!.Value.IsFace);
        var through = GridRaycast.Cast(w, 5.5, 1.5, 10.5, 1, 0, 0, 100, DemoWorld.UpperY, cut);
        Assert.True(through == null || through.Value.Distance > 6);
    }

    [Fact]
    public void DirtyKindsTellFillChangesFromStructureChanges()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
        w.SetSolid(new Int3(5, 0, 5), stone);
        w.SetSolid(new Int3(40, 0, 5), stone);
        w.TakeDirty();

        w.SetFill(new Int3(5, 1, 5), snow, 100);
        var kinds = w.TakeDirtyKinds();
        Assert.Equal((new Int3(0, 0, 0), DirtyKind.Fill), Assert.Single(kinds));
        Assert.Empty(w.TakeDirtyKinds());

        // Structure and fill changes in one chunk add up; another chunk keeps its own kind.
        w.SetFill(new Int3(5, 1, 5), snow, 120);
        w.SetFace(new Int3(5, 1, 5), Axis.X, stone);
        w.SetFill(new Int3(40, 1, 5), snow, 50);
        var byChunk = w.TakeDirtyKinds().ToDictionary(k => k.Chunk, k => k.Kind);
        Assert.Equal(DirtyKind.All, byChunk[new Int3(0, 0, 0)]);
        Assert.Equal(DirtyKind.Fill, byChunk[new Int3(2, 0, 0)]);

        // A fill change on a chunk border marks the neighbour as fill-only too.
        w.SetFill(new Int3(32, 1, 5), snow, 50);
        byChunk = w.TakeDirtyKinds().ToDictionary(k => k.Chunk, k => k.Kind);
        Assert.Equal(DirtyKind.Fill, byChunk[new Int3(2, 0, 0)]);
    }
}
