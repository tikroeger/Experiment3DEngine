using Sim;

namespace Sim.Tests;

public class MixedFillColourTests
{
    private const float Sand = 0.52f; // blue is what tells the default sand and snow apart

    private static World SnowBesideSand(int seed)
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort snow = w.Materials.Id("snow"), sand = w.Materials.Id("sand");
        w.SetSolidBox(new(0, 0, 0), new(31, 0, 31), w.Materials.Id("stone"));
        var random = new Random(seed);
        for (int z = 4; z < 28; z++)
        for (int x = 4; x < 28; x++)
            if (random.Next(5) > 0) w.SetFill(new(x, 1, z), random.Next(2) == 0 ? snow : sand, (byte)random.Next(120, 256));
        return w;
    }

    [Fact]
    public void ColoursAgreeWhereCellsAndChunksMeet()
    {
        var w = SnowBesideSand(5);
        var seen = new Dictionary<(int, int, int, int, int, int), (float R, float G, float B)>();
        int shared = 0;
        foreach (var chunk in new Int3[] { new(0, 0, 0), new(1, 0, 0), new(0, 0, 1), new(1, 0, 1) })
        {
            var m = ChunkMesher.BuildFill(w, chunk);
            for (int i = 0; i < m.Positions.Count; i += 3)
            {
                if (m.Normals[i + 1] < 0.3f || m.Positions[i + 1] < 1.05f) continue; // cut faces, and the hidden rim of thin edges
                int Q(float v, float scale) => (int)MathF.Round(v * scale);
                var key = (Q(m.Positions[i], 1000), Q(m.Positions[i + 1], 1000), Q(m.Positions[i + 2], 1000),
                    Q(m.Normals[i], 50), Q(m.Normals[i + 1], 50), Q(m.Normals[i + 2], 50));
                var colour = (R: m.Colors[i], G: m.Colors[i + 1], B: m.Colors[i + 2]);
                if (!seen.TryAdd(key, colour))
                {
                    shared++;
                    var other = seen[key];
                    Assert.True(MathF.Abs(other.R - colour.R) + MathF.Abs(other.G - colour.G) + MathF.Abs(other.B - colour.B) < 0.02f,
                        $"{other} against {colour} at {key}");
                }
            }
        }
        Assert.True(shared > 3000, $"only {shared} shared points");
    }

    [Fact]
    public void SnowFadesIntoSandButNotIntoWater()
    {
        float BlueInTheMiddleOfTheBorder(string left, string right)
        {
            var w = new World(MaterialTable.CreateDefault());
            w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), w.Materials.Id("stone"));
            for (int z = 2; z < 14; z++)
            for (int x = 2; x < 14; x++)
                w.SetFill(new(x, 1, z), w.Materials.Id(x < 8 ? left : right), 255);
            var m = ChunkMesher.BuildFill(w, Int3.Zero);
            float low = 1f, high = 0f;
            for (int i = 0; i < m.Positions.Count; i += 3)
                if (m.Positions[i] == 8f && m.Positions[i + 2] == 7.5f && m.Normals[i + 1] > 0.9f)
                    (low, high) = (Math.Min(low, m.Colors[i + 2]), Math.Max(high, m.Colors[i + 2]));
            Assert.True(low <= high);
            return high - low < 0.01f ? low : float.NaN; // both sides show the same colour, or a sharp border
        }
        var table = MaterialTable.CreateDefault();
        float snow = table[table.Id("snow")].B;
        Assert.Equal((snow + Sand) / 2, BlueInTheMiddleOfTheBorder("snow", "sand"), 0.03f);
        Assert.Equal(float.NaN, BlueInTheMiddleOfTheBorder("snow", "water"));
    }
}
