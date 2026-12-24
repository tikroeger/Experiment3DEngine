using Sim;

namespace Sim.Tests;

/// <summary>Where snow or sand meets water: wet snow has its true height, and shores are slopes instead of cliffs.</summary>
public class ShoreTests
{
    private static World Ground()
    {
        // Water is pure blue and grains have no blue at all, so that the surfaces can be told apart.
        var w = new World(MaterialTables.With(MaterialTable.CreateDefault(), d => d.Name switch
        {
            "water" => d with { R = 0, G = 0, B = 1, Shallow = (0, 0, 1) },
            "snow" or "sand" => d with { R = 1, G = 1, B = 0, Shallow = (1, 1, 0) },
            _ => d,
        }));
        w.SetSolidBox(new(0, 0, 0), new(31, 0, 15), w.Materials.Id("stone"));
        return w;
    }

    private static void Fill(World w, string material, int x0, int x1, Func<int, int, int> amount, int y = 1)
    {
        for (int z = 0; z < 16; z++) for (int x = x0; x <= x1; x++) w.SetFill(new(x, y, z), w.Materials.Id(material), (byte)amount(x, z));
    }

    /// <summary>The points of the surface, without the sides of cuts, of water or of everything else.</summary>
    private static List<(float X, float Y, float Z)> Points(World w, bool water, int chunk = 0)
    {
        var m = ChunkMesher.BuildFill(w, new(chunk, 0, 0));
        var points = new List<(float, float, float)>();
        for (int i = 0; i < m.Positions.Count; i += 3)
            if (m.Normals[i + 1] > 0.3f && (m.Colors[i] < 0.01f) == water) points.Add((m.Positions[i], m.Positions[i + 1], m.Positions[i + 2]));
        return points;
    }

    [Theory]
    [InlineData(27, 22)] // almost nothing left of the snow: the water lies in the cell above, a metre up
    [InlineData(135, 35)]
    [InlineData(255, 14)]
    public void MeltwaterOnSnowIsAsHighAsBothTogether(int snow, int water)
    {
        var w = Ground();
        Fill(w, "snow", 0, 31, (_, _) => snow);
        Fill(w, "water", 0, 31, (_, _) => water, y: 2);
        float expected = 1 + (snow + water) / 255f;
        var m = ChunkMesher.BuildFill(w, Int3.Zero);
        for (int i = 1; i < m.Positions.Count; i += 3) Assert.True(m.Positions[i] < expected + 0.005f);
        Assert.Equal(10 - expected, GridRaycast.Cast(w, 5.5, 10, 5.5, 0, -1, 0, 100)!.Value.Distance, 0.005);
    }

    [Fact]
    public void TheSurfaceDoesNotJumpWhenMeltwaterGetsDeep()
    {
        var w = Ground();
        Fill(w, "snow", 0, 31, (_, _) => 60);
        double before = 0;
        for (int water = 1; water <= 255; water++)
        {
            Fill(w, "water", 0, 31, (_, _) => water, y: 2);
            double top = 10 - GridRaycast.Cast(w, 5.5, 10, 5.5, 0, -1, 0, 100)!.Value.Distance;
            if (water > 1) Assert.InRange(top - before, 0.003, 0.025);
            before = top;
        }
        Assert.Equal(3, before, 0.005); // deep water stands where it is
    }

    [Theory]
    [InlineData("snow")]
    [InlineData("sand")]
    public void AShoreIsASlopeThatEndsOverTheWater(string material)
    {
        var w = Ground();
        Fill(w, material, 0, 7, (_, _) => 250);
        Fill(w, "water", 8, 31, (_, _) => 60);
        float level = 1 + 60 / 255f;

        var m = ChunkMesher.BuildFill(w, Int3.Zero);
        for (int i = 0; i < m.Positions.Count; i += 3)
            if (m.Positions[i] is > 6 and < 9.5f && m.Positions[i + 1] > level) Assert.True(m.Normals[i + 1] > 0.5f, "a cliff");
        Assert.Contains(Points(w, water: false), p => p.X > 8.2f && p.Y > level);
        Assert.DoesNotContain(Points(w, water: false), p => p.X >= 9f && p.Y > level);
        Assert.All(Points(w, water: true), p => Assert.Equal(level, p.Y, 0.001f));
    }

    [Fact]
    public void RipplesInTheWaterDoNotTearTheEdge()
    {
        var w = Ground();
        var random = new Random(5);
        Fill(w, "sand", 0, 7, (_, _) => 255);
        Fill(w, "water", 8, 31, (_, _) => 80 + random.Next(50));
        var water = Points(w, water: true).Where(p => p.X == 9).ToLookup(p => p.Z, p => p.Y);
        int seen = 0;
        foreach (var p in Points(w, water: false).Where(p => p.X == 9))
        {
            seen++;
            Assert.All(water[p.Z], y => Assert.True(p.Y < y - 0.02f, $"sand at z {p.Z} is {p.Y - y:0.000} m above the water a whole cell from the shore"));
        }
        Assert.True(seen > 60);
    }

    [Fact]
    public void BothSurfacesMeetAtTheBordersOfChunks()
    {
        for (int seed = 0; seed < 20; seed++)
        {
            var w = Ground();
            var random = new Random(seed);
            for (int z = 0; z < 16; z++)
            for (int x = 8; x < 24; x++)
                switch (random.Next(5))
                {
                    case 0: break;
                    case 1: w.SetFill(new(x, 1, z), w.Materials.Id("water"), (byte)random.Next(20, 60)); break;
                    case 2:
                        w.SetFill(new(x, 1, z), w.Materials.Id("snow"), (byte)random.Next(100, 255));
                        w.SetFill(new(x, 2, z), w.Materials.Id("water"), (byte)random.Next(8, 50));
                        break;
                    default: w.SetFill(new(x, 1, z), w.Materials.Id(seed % 2 == 0 ? "snow" : "sand"), (byte)random.Next(100, 255)); break;
                }
            var left = Border(0);
            Assert.True(left.Count > 20);
            Assert.Equal(left, Border(1));

            // Water is lower than everything beside it here, so there are no steps with an edge on one side only.
            HashSet<(int, int)> Border(int chunk)
            {
                var highest = new Dictionary<float, float>();
                foreach (bool water in new[] { false, true })
                    foreach (var p in Points(w, water, chunk))
                        if (p.X == 16) highest[p.Z] = Math.Max(highest.GetValueOrDefault(p.Z), p.Y);
                return highest.Where(h => h.Value > 1.05f).Select(h => ((int)MathF.Round(h.Key * 1000), (int)MathF.Round(h.Value * 1000))).ToHashSet();
            }
        }
    }
}
