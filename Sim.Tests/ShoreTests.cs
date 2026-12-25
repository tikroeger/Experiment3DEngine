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

    /// <summary>Is the grain surface below the water, or not there, over a point of the ground? Points are a quarter of a cell apart.</summary>
    private static bool IsOpen(World w, float x, float z, float level) =>
        !Points(w, water: false).Any(p => MathF.Abs(p.X - x) < 0.01f && MathF.Abs(p.Z - z) < 0.01f && p.Y > level);

    [Theory]
    [InlineData(60)] // hardly higher than the water
    [InlineData(130)]
    [InlineData(255)]
    public void ADitchBetweenBanksStaysOpen(int bank)
    {
        // Straight, with a bend, a branch and a dead end; and one that runs diagonally.
        var ditch = new HashSet<(int X, int Z)>();
        for (int x = 2; x <= 12; x++) ditch.Add((x, 3));
        for (int z = 3; z <= 8; z++) ditch.Add((12, z));
        for (int z = 3; z <= 6; z++) ditch.Add((6, z));
        for (int i = 0; i < 5; i++) { ditch.Add((2 + i, 9 + i)); ditch.Add((3 + i, 9 + i)); }
        var w = Ground();
        for (int z = 0; z < 16; z++)
        for (int x = 0; x < 32; x++)
            w.SetFill(new(x, 1, z), w.Materials.Id(ditch.Contains((x, z)) ? "water" : "snow"), (byte)(ditch.Contains((x, z)) ? 40 : bank));
        float level = 1 + 40 / 255f;
        Assert.All(ditch, c => Assert.True(IsOpen(w, c.X + 0.5f, c.Z + 0.5f, level), $"snow over the middle of the ditch at {c}"));
        // Nor does any lie across it between two cells.
        Assert.All(ditch.Where(c => ditch.Contains((c.X + 1, c.Z))), c => Assert.True(IsOpen(w, c.X + 1, c.Z + 0.5f, level), $"snow across the ditch at {c}"));
    }

    [Fact]
    public void ASingleHoleAndADitchOfTwoCellsStayOpen()
    {
        var w = Ground();
        Fill(w, "snow", 0, 31, (_, _) => 230);
        Fill(w, "water", 8, 9, (_, _) => 40);
        w.SetFill(new(4, 1, 7), w.Materials.Id("water"), 40);
        float level = 1 + 40 / 255f;
        Assert.True(IsOpen(w, 4.5f, 7.5f, level));
        foreach (float x in new[] { 8.5f, 8.75f, 9f, 9.25f, 9.5f }) Assert.True(IsOpen(w, x, 7.5f, level), $"at {x}");
    }

    [Theory]
    [InlineData("snow", 1)]
    [InlineData("snow", 10)]
    [InlineData("sand", 1)]
    public void ADustingOnTheWaterDoesNotCloseADitch(string dust, int units)
    {
        var w = Ground();
        Fill(w, "snow", 0, 31, (_, _) => 230);
        Fill(w, "water", 8, 8, (_, _) => 200);
        w.SetFill(new(8, 2, 7), w.Materials.Id(dust), (byte)units);
        // Grains have no blue at all, dusted water has some yellow.
        var m = ChunkMesher.BuildFill(w, Int3.Zero);
        foreach (float z in new[] { 5.5f, 6.5f, 7f, 7.5f, 8f, 8.5f, 9.5f })
        {
            float water = 0, grains = 0;
            for (int i = 0; i < m.Positions.Count; i += 3)
                if (MathF.Abs(m.Positions[i] - 8.5f) < 0.01f && MathF.Abs(m.Positions[i + 2] - z) < 0.01f)
                    if (m.Colors[i + 2] > 0.1f) water = Math.Max(water, m.Positions[i + 1]); else grains = Math.Max(grains, m.Positions[i + 1]);
            Assert.True(water > 1.7f && grains < water, $"at {z}: water at {water}, grains at {grains}");
        }
        // It is seen as colour, and is as high as both together.
        Assert.Equal(1 + (200 + units) / 255f, 10 - GridRaycast.Cast(w, 8.5, 10, 7.5, 0, -1, 0, 100)!.Value.Distance, 0.005);
    }

    [Theory]
    [InlineData(60, 8), InlineData(135, 8), InlineData(135, 50), InlineData(60, 90)]
    public void AFlakeOnSlushIsSnowAndNotABlockOfWater(int snow, int water)
    {
        var w = Ground();
        Fill(w, "snow", 0, 31, (_, _) => snow);
        Fill(w, "water", 0, 31, (_, _) => water, y: 2);
        var before = Middle();
        w.SetFill(new(5, 3, 5), w.Materials.Id("snow"), 1);
        var after = Middle();
        Assert.True(after.Blue <= before.Blue + 0.001f, $"blue {before.Blue} before and {after.Blue} after");
        // A soft bump, lower than the column itself since it slopes down to its neighbours. A block of liquid would be level.
        double column = 10 - GridRaycast.Cast(w, 5.5, 10, 5.5, 0, -1, 0, 100)!.Value.Distance;
        Assert.True(after.Height < column - 0.05, $"{after.Height} in a column of {column}");

        (float Height, float Blue) Middle()
        {
            var m = ChunkMesher.BuildFillInSmallFaces(w, Int3.Zero, Cutaway.None);
            var points = Enumerable.Range(0, m.Positions.Count / 3).Where(k => m.Normals[3 * k + 1] > 0.3f
                && MathF.Abs(m.Positions[3 * k] - 5.5f) < 0.01f && MathF.Abs(m.Positions[3 * k + 2] - 5.5f) < 0.01f);
            int top = points.MaxBy(k => m.Positions[3 * k + 1]);
            return (m.Positions[3 * top + 1], m.Colors[3 * top + 2]);
        }
    }

    [Fact]
    public void ADustingOnAPondIsASheetOfSnow()
    {
        // Not tinted water, which would show every cell with more or less on it, and a step along the shore.
        var w = Ground();
        var random = new Random(3);
        Fill(w, "snow", 0, 31, (_, _) => 210);
        for (int z = 3; z <= 12; z++)
        for (int x = 3; x <= 12; x++)
        {
            w.SetFill(new(x, 1, z), w.Materials.Id("water"), 200);
            w.SetFill(new(x, 2, z), w.Materials.Id("snow"), (byte)random.Next(1, 30));
        }
        Assert.Empty(Points(w, water: true));
        var m = ChunkMesher.BuildFill(w, Int3.Zero);
        for (int i = 0; i < m.Positions.Count; i += 3)
        {
            Assert.True(m.Colors[i + 2] < 0.001f, "blue shows through");
            if (m.Positions[i] is > 1 and < 15 && m.Positions[i + 2] is > 1 and < 15) Assert.True(m.Normals[i + 1] > 0.9f, "a step");
        }
    }

    [Fact]
    public void AWideShoreReachesOverTheWaterAlsoInTheCornersOfAPond()
    {
        var w = Ground();
        Fill(w, "snow", 0, 31, (x, z) => x is >= 5 and <= 10 && z is >= 5 and <= 10 ? 0 : 255);
        for (int z = 5; z <= 10; z++) for (int x = 5; x <= 10; x++) w.SetFill(new(x, 1, z), w.Materials.Id("water"), 40);
        float level = 1 + 40 / 255f;
        foreach (var (x, z) in new[] { (5.5f, 7.5f), (5.5f, 5.5f), (10.5f, 5.5f), (5.5f, 10.5f), (10.5f, 10.5f) }) Assert.False(IsOpen(w, x, z, level), $"at {x}, {z}");
        for (int z = 6; z <= 9; z++) for (int x = 6; x <= 9; x++) Assert.True(IsOpen(w, x + 0.5f, z + 0.5f, level));
    }

    [Theory]
    [InlineData(1, false), InlineData(2, false), InlineData(3, false)]
    [InlineData(4, true), InlineData(5, true), InlineData(6, true)] // with a dusting here and there
    public void EveryChunkThatAChangeBesideWaterReachesIsReported(int seed, bool dusted)
    {
        var random = new Random(seed);
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(6, 0, 6), new(25, 0, 25), w.Materials.Id("stone"));
        for (int z = 6; z <= 25; z++) for (int x = 6; x <= 25; x++) Change(new(x, 1, z));
        using var tracker = new MeshTracker(w);
        tracker.Take();
        var known = w.Chunks.Keys.ToDictionary(c => c, c => ChunkMesher.BuildFill(w, c));
        int changes = 0;
        for (int i = 0; i < 250; i++)
        {
            var p = new Int3(random.Next(10, 22), 1, random.Next(10, 22));
            Change(p);
            var reported = tracker.Take().Where(r => (r.Kind & DirtyKind.Fill) != 0).Select(r => r.Chunk).ToHashSet();
            foreach (var cc in known.Keys.ToList())
            {
                var now = ChunkMesher.BuildFill(w, cc);
                if (now.Positions.SequenceEqual(known[cc].Positions) && now.Colors.SequenceEqual(known[cc].Colors) && now.Indices.SequenceEqual(known[cc].Indices)) continue;
                Assert.True(reported.Contains(cc), $"change {i} at {p}: chunk {cc} looks different but was not reported");
                known[cc] = now;
                changes++;
            }
        }
        Assert.True(changes > 250);

        void Change(Int3 p)
        {
            w.SetFill(p, w.Materials.Id(random.Next(5) < 2 ? "water" : "snow"), (byte)random.Next(20, 255));
            if (dusted) w.SetFill(p + Int3.Up, w.Materials.Id("snow"), (byte)(random.Next(2) * random.Next(1, 20)));
        }
    }
}
