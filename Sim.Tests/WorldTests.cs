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
        Assert.Equal(new RayHit(new Int3(2, 0, 2), Int3.Up), down);

        var ontoSnow = GridRaycast.Cast(w, 4.5, 10, 4.5, 0, -1, 0, 100);
        Assert.Equal(new Int3(4, 1, 4), ontoSnow!.Value.Cell);

        var sideways = GridRaycast.Cast(w, -5, 0.5, 3.5, 1, 0, 0, 100);
        Assert.Equal(new RayHit(new Int3(0, 0, 3), new Int3(-1, 0, 0)), sideways);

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
        Assert.Equal(6, ChunkMesher.Build(w, Int3.Zero).QuadCount);

        w.SetSolid(new(2, 1, 1), stone);
        Assert.Equal(10, ChunkMesher.Build(w, Int3.Zero).QuadCount);

        // A slab does not hide its neighbour's side, and always shows its own top.
        w.SetSolid(new(2, 1, 1), stone, CellShape.Slab);
        Assert.Equal(6 + 5, ChunkMesher.Build(w, Int3.Zero).QuadCount);
    }

    [Fact]
    public void MesherCutawayRemovesUpperCellsAndCapsTheCut()
    {
        var w = NewWorld();
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(1, 0, 1), new(1, 3, 1), stone); // a 4-high pillar

        Assert.Equal(4 * 4 + 2, ChunkMesher.Build(w, Int3.Zero).QuadCount);
        Assert.Equal(2 * 4 + 2, ChunkMesher.Build(w, Int3.Zero, cutY: 2).QuadCount);
        Assert.Equal(0, ChunkMesher.Build(w, Int3.Zero, cutY: 0).QuadCount);
    }

    [Fact]
    public void MesherFillHeightFollowsAmount()
    {
        var w = NewWorld();
        ushort snow = w.Materials.Id("snow");
        w.SetFill(new(1, 1, 1), snow, 51); // a fifth of a cell

        var mesh = ChunkMesher.Build(w, Int3.Zero);
        Assert.Equal(5, mesh.QuadCount); // no bottom face
        float maxY = float.MinValue;
        for (int i = 1; i < mesh.Positions.Count; i += 3) maxY = Math.Max(maxY, mesh.Positions[i]);
        Assert.Equal(1.2f, maxY, 3);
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
    public void DemoWorldStaircaseReachesTheUpperFloor()
    {
        var w = DemoWorld.Create();
        // Top step is level with the upper floor (top surface at y = 5).
        Assert.True(w.IsFullSolid(new Int3(18, 4, 16)));
        Assert.True(w.IsEmpty(new Int3(18, 5, 16)));
        // First step is a slab on the ground floor.
        Assert.Equal(CellShape.Slab, w.GetShape(new Int3(11, 1, 16)));
        // Stairwell is open above the lower steps.
        Assert.True(w.IsEmpty(new Int3(12, 4, 16)));
    }
}
