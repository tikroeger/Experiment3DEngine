using Sim;

namespace Sim.Tests;

/// <summary>Fill on its way down is not drawn as if it were part of a pile.</summary>
public class FallingFillTests
{
    private static World Ground(int snowDepth)
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), w.Materials.Id("stone"));
        for (int z = 3; z <= 11; z++)
        for (int x = 3; x <= 11; x++)
            for (int y = 1, left = snowDepth; left > 0; y++, left -= 255)
                w.SetFill(new(x, y, z), w.Materials.Id("snow"), (byte)Math.Min(left, 255));
        return w;
    }

    private static float Top(World w)
    {
        var m = ChunkMesher.BuildFill(w, Int3.Zero);
        float top = float.NegativeInfinity;
        for (int i = 1; i < m.Positions.Count; i += 3) top = Math.Max(top, m.Positions[i]);
        return top;
    }

    [Theory]
    [InlineData(100, new[] { 0, 60 })] // a clump in mid-air
    [InlineData(255, new[] { 0, 5, 80 })] // a trickle from the roof onto deep snow
    [InlineData(100, new[] { 100, 40, 40, 40, 40, 40, 40, 40, 40, 40 })] // a long stream
    [InlineData(0, new[] { 0, 0, 200 })] // over bare ground
    public void FallingSnowMakesNoPillar(int depth, int[] column)
    {
        var w = Ground(depth);
        var before = ChunkMesher.BuildFill(w, Int3.Zero);
        ushort snow = w.Materials.Id("snow");
        for (int i = 0; i < column.Length; i++)
            if (column[i] > 0) w.SetFill(new(7, 1 + i, 7), snow, (byte)column[i]);
        w.SetFill(new(7, 1, 7), depth > 0 ? snow : (ushort)0, (byte)depth);

        Assert.True(Top(w) < 1 + depth / 255f + 0.05f, $"drawn up to {Top(w)}");
        if (column[1] == 0 || depth < 192) Assert.Equal(before.Positions, ChunkMesher.BuildFill(w, Int3.Zero).Positions);
    }

    [Fact]
    public void SnowThatSagsUnderneathKeepsItsHeight()
    {
        var w = Ground(255 + 100);
        float before = Top(w);
        for (int z = 3; z <= 11; z++)
        for (int x = 3; x <= 11; x++)
            w.SetFill(new(x, 1, z), w.Materials.Id("snow"), (byte)(215 + (x * 7 + z * 13) % 40));
        Assert.Equal(before, Top(w));
    }

    [Fact]
    public void AnotherMaterialCarriesHoweverLittleThereIs()
    {
        var w = Ground(10);
        w.SetFill(new(7, 2, 7), w.Materials.Id("sand"), 200);
        // Drawn right on the snow, not from the bottom of its own cell; the smooth surface does not quite reach the peak.
        Assert.InRange(Top(w), 1.3f, 1 + 210 / 255f);
    }
}
