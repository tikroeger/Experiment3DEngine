using Sim;

namespace Sim.Tests;

/// <summary>Snow on a pond is drawn on the water, and chunks redrawn at different moments leave no crack.</summary>
public class FloatingFillTests
{
    /// <summary>A pond one cell deep, filled up to <paramref name="water"/>, over the whole ground.</summary>
    private static World Pond(int water)
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(31, 0, 15), w.Materials.Id("stone"));
        for (int z = 0; z < 16; z++) for (int x = 0; x < 32; x++) w.SetFill(new(x, 1, z), w.Materials.Id("water"), (byte)water);
        return w;
    }

    private static void Snow(World w, int depth, int x0 = 0, int x1 = 31)
    {
        for (int z = 0; z < 16; z++)
        for (int x = x0; x <= x1; x++)
            for (int y = 2, left = depth; left > 0; y++, left -= 255) w.SetFill(new(x, y, z), w.Materials.Id("snow"), (byte)Math.Min(left, 255));
    }

    private static float Top(World w)
    {
        var m = ChunkMesher.BuildFill(w, Int3.Zero);
        float top = float.NegativeInfinity;
        for (int i = 1; i < m.Positions.Count; i += 3) top = Math.Max(top, m.Positions[i]);
        return top;
    }

    [Theory]
    [InlineData(200, 10)] // a few flakes
    [InlineData(200, 255 + 30)]
    [InlineData(255, 40)] // full to the brim: nothing to lower
    [InlineData(60, 90)]
    public void SnowLiesOnTheWaterAndRaysMeetItThere(int water, int snow)
    {
        var w = Pond(water);
        Snow(w, snow);
        float expected = 1 + water / 255f + snow / 255f;
        Assert.Equal(expected, Top(w), 0.005f);

        var hit = GridRaycast.Cast(w, 5.5, 10, 5.5, 0, -1, 0, 100)!.Value;
        Assert.Equal(10 - expected, hit.Distance, 0.005);
        Assert.Equal((new Int3(5, 2 + (snow - 1) / 255, 5), Int3.Up), (hit.Cell, hit.Normal)); // the snow, not the water
    }

    [Fact]
    public void TheSurfaceRisesSteadilyWhileSnowPilesUp()
    {
        var w = Pond(100);
        float before = Top(w);
        for (int snow = 5; snow < 6 * 255; snow += 5)
        {
            Snow(w, snow);
            float now = Top(w);
            Assert.InRange(now - before, 0.5f * 5 / 255, 2.5f * 5 / 255);
            before = now;
        }
        Assert.Equal(2 + 1525 / 255f, before, 0.005f); // deep piles are drawn at their cells again
    }

    [Fact]
    public void ThinSnowRunsFromTheBankOntoThePond()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(15, 1, 15), stone);
        for (int z = 5; z <= 10; z++)
        for (int x = 5; x <= 10; x++)
        {
            w.SetSolid(new(x, 1, z), MaterialTable.Air);
            w.SetFill(new(x, 1, z), w.Materials.Id("water"), 200);
        }
        for (int z = 0; z < 16; z++) for (int x = 0; x < 16; x++) w.SetFill(new(x, 2, z), snow, 20);

        // The edge of the bank at y = 2 stays covered, and no step is left between the two.
        var m = ChunkMesher.BuildFill(w, Int3.Zero);
        int onEdge = 0;
        for (int i = 0; i < m.Positions.Count; i += 3)
        {
            if (m.Positions[i] != 5 || m.Positions[i + 2] is < 5 or > 11) continue;
            Assert.InRange(m.Positions[i + 1], 2 - 1e-4f, 2.1f);
            onEdge++;
        }
        Assert.True(onEdge > 20, $"{onEdge} points on the edge");

        w.SetFill(new(4, 2, 7), 0, 0); // nor beside a bare spot on the bank
        SurfaceChecks.HasNoCracks(new[] { ChunkMesher.BuildFill(w, Int3.Zero) }, "bank",
            p => p.X is < 1 or > 15 || p.Z is < 1 or > 15 || p.X is >= 4 and <= 5 && p.Z is >= 7 and <= 8);
    }

    [Fact]
    public void WaterOnSnowStaysLevel()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), w.Materials.Id("stone"));
        for (int z = 0; z < 16; z++)
        for (int x = 0; x < 16; x++)
        {
            w.SetFill(new(x, 1, z), w.Materials.Id("snow"), (byte)(200 + (x * 7 + z * 5) % 50));
            w.SetFill(new(x, 2, z), w.Materials.Id("water"), 100);
        }
        Assert.Equal(2 + 100 / 255f, Top(w), 0.005f);
    }

    [Fact]
    public void SkirtsOnlyAddToTheBorderOfAChunk()
    {
        var w = Pond(200);
        Snow(w, 80);
        var plain = ChunkMesher.BuildFill(w, Int3.Zero);
        var skirted = ChunkMesher.BuildFill(w, Int3.Zero, Cutaway.None, skirts: true);
        Assert.True(skirted.TriangleCount > plain.TriangleCount);

        // The side towards the other chunk hangs down; at the edge of the world there are cut faces already.
        // The lower edges of its faces, however long each is, run along the whole border.
        float top = Top(w), hem = 0f;
        for (int i = 0; i < skirted.Indices.Count; i += 3)
            for (int k = 0; k < 3; k++)
            {
                int a = 3 * skirted.Indices[i + k], b = 3 * skirted.Indices[i + (k + 1) % 3];
                if (IsLow(a) && IsLow(b)) hem += Math.Abs(skirted.Positions[a + 2] - skirted.Positions[b + 2]);
            }
        bool IsLow(int at) => skirted.Positions[at] == 16 && skirted.Positions[at + 1] < top - 0.2f;
        Assert.InRange(hem, 14f, 16.001f);
        Assert.True(skirted.TriangleCount - plain.TriangleCount <= 16 * 4 * 2, $"{skirted.TriangleCount - plain.TriangleCount} more triangles");
    }
}
