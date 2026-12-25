namespace Sim.Tests;
/// <summary>A lid laid on a high heap moves the corners beside the heap, also in the mesh of the chunk below: that has to be told.</summary>
public class LidReachTests
{
    static string Key(MeshData m) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(m, new System.Text.Json.JsonSerializerOptions { IncludeFields = true }))));
    [Theory]
    [InlineData("floor"), InlineData("slab"), InlineData("block")]
    public void ALidHighUpIsReported(string with)
    {
        var bad = new List<string>();
        int changed = 0;
        for (int foot = 10; foot < 19; foot++)
        for (int turn = 0; turn < 4; turn++)
            foreach (float[] heights in new float[][] { [3.96f, 0.21f, 0.63f, 0.88f], [3.96f, 0.58f, 2.02f, 1.13f], [3.96f, 0.21f, 3.96f, 0.3f], [3f, 0.2f, 0.6f, 0.9f] })
            {
                var w = new World(MaterialTable.CreateDefault());
                ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
                w.SetSolidBox(new(0, foot - 1, 0), new(15, foot - 1, 15), stone);
                w.SetSolidBox(new(0, 30, 0), new(0, 30, 0), stone);
                int lid = 0, lx = 0, lz = 0;
                for (int q = 0; q < 4; q++)
                {
                    int side = (q + turn) & 3, x0 = side is 0 or 3 ? 4 : 8, z0 = side is 0 or 1 ? 4 : 8;
                    int y = foot;
                    for (int z = z0; z < z0 + 4; z++)
                    for (int x = x0; x < x0 + 4; x++)
                    {
                        y = foot;
                        for (int left = (int)MathF.Round(heights[q] * 255); left > 0; left -= 255, y++) w.SetFill(new(x, y, z), snow, (byte)Math.Min(left, 255));
                    }
                    if (q == 0) (lid, lx, lz) = (y, x0 == 4 ? 7 : 8, z0 == 4 ? 7 : 8);
                }
                using var tracker = new MeshTracker(w);
                tracker.Take();
                var before = w.Chunks.Keys.ToDictionary(c => c, c => Key(ChunkMesher.BuildFill(w, c)));
                var at = new Int3(lx, lid, lz);
                if (with == "floor") w.SetFace(at, Axis.Y, stone);
                else if (with == "slab") w.SetSolid(at, stone, CellShape.Slab);
                else w.SetSolid(at, stone);
                var told = tracker.Take().ToDictionary(r => r.Chunk, r => r.Kind);
                foreach (var (c, was) in before)
                    if (Key(ChunkMesher.BuildFill(w, c)) != was)
                    {
                        changed++;
                        if ((told.GetValueOrDefault(c) & DirtyKind.Fill) == 0) bad.Add($"foot {foot} turn {turn} [{string.Join(' ', heights)}] lid {at}: chunk {c}");
                    }
            }
        Assert.True(bad.Count == 0 && changed > 0, $"{changed} changed, {bad.Count} not reported:\n" + string.Join("\n", bad.Take(12)));
    }
}
