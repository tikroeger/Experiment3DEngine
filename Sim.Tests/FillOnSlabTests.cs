using Sim;

namespace Sim.Tests;

public class FillOnSlabTests
{
    /// <summary>Heights of the upward-facing fill surface near the middle of a cell.</summary>
    private static List<float> SurfacesAt(World w, int x, int z)
    {
        var mesh = ChunkMesher.BuildFill(w, Int3.Zero);
        var heights = new SortedSet<float>();
        for (int i = 0; i < mesh.Positions.Count; i += 3)
            if (mesh.Positions[i] == x + 0.5f && mesh.Positions[i + 2] == z + 0.5f && mesh.Normals[i + 1] > 0.9f)
                heights.Add(MathF.Round(mesh.Positions[i + 1], 3));
        return heights.ToList();
    }

    private static World Ground(out ushort stone, out ushort snow)
    {
        var w = new World(MaterialTable.CreateDefault());
        stone = w.Materials.Id("stone");
        snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(12, 0, 12), stone);
        return w;
    }

    [Theory]
    [InlineData(1)] // slabs lying on the ground
    [InlineData(4)] // a slab roof in the air
    public void SnowOnSlabsStartsAtTheTopOfTheSlab(int y)
    {
        var w = Ground(out ushort stone, out ushort snow);
        for (int z = 2; z <= 8; z++)
        for (int x = 2; x <= 8; x++)
        {
            w.SetSolid(new(x, y, z), stone, CellShape.Slab);
            w.SetFill(new(x, y, z), snow, 102); // two fifths of the half cell above the slab
        }
        Assert.Equal(new[] { y + 0.7f }, SurfacesAt(w, 5, 5));
        // At the eaves the snow ends on the slab and does not hang through it.
        var mesh = ChunkMesher.BuildFill(w, Int3.Zero);
        for (int i = 1; i < mesh.Positions.Count; i += 3) Assert.True(y == 1 || mesh.Positions[i] >= y + 0.499f);
    }

    [Fact]
    public void SnowDirectlyBelowASlabRoofIsItsOwnSurface()
    {
        var w = Ground(out ushort stone, out ushort snow);
        for (int z = 2; z <= 8; z++)
        for (int x = 2; x <= 8; x++)
        {
            w.SetFill(new(x, 1, z), snow, 51);
            w.SetSolid(new(x, 2, z), stone, CellShape.Slab);
            w.SetFill(new(x, 2, z), snow, 102);
        }
        Assert.Equal(new[] { 1.2f, 2.7f }, SurfacesAt(w, 5, 5));
    }
}
