using Sim;

namespace Sim.Tests;

/// <summary>A light's field is worked out cell by cell as it is asked for. Nobody may notice: not by the order of questions, nor by a save in between.</summary>
public class LightFieldTests
{
    private const int Size = 24;

    private static byte[] All(LightMap map, IEnumerable<int> order)
    {
        var levels = new byte[Size * Size * 6];
        foreach (int i in order) levels[i] = map.LightAt(new(i % Size, i / (Size * Size), i / Size % Size));
        return levels;
    }

    private static LightMap Lit(World w, Int3[] lamps)
    {
        var map = new LightMap(w, 5);
        foreach (var c in lamps) map.AddLight(c, 9, 210);
        return map;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void LevelsDoNotDependOnWhatWasAskedBefore(int seed)
    {
        var r = new Random(seed);
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), stone);
        Int3 Any() => new(r.Next(Size), r.Next(1, 6), r.Next(Size));
        for (int i = 0; i < 12; i++) w.Entities.SpawnOnFace("door", Any() with { Y = 1 }, i % 2 == 0 ? Axis.X : Axis.Z);
        var lamps = new[] { Any(), Any(), Any() };
        using var map = Lit(w, lamps);
        var order = Enumerable.Range(0, Size * Size * 6).ToArray();
        for (int round = 0; round < 25; round++)
        {
            for (int i = 0; i < 6; i++)
            {
                switch (r.Next(4))
                {
                    case 0: w.SetSolid(Any(), r.Next(3) == 0 ? (ushort)0 : stone); break;
                    case 1: w.SetFace(Any(), (Axis)r.Next(3), r.Next(3) == 0 ? (ushort)0 : stone); break;
                    case 2: w.SetFill(Any(), snow, (byte)r.Next(256)); break;
                    default: var door = w.Entities.All.ElementAt(r.Next(w.Entities.All.Count())); door.Set(StateKeys.Open, !door.IsOpen); break;
                }
                for (int k = 0; k < 5; k++) map.LightAt(Any()); // some of each field is known when the next change comes
            }
            if (round % 5 == 4)
            {
                // Saved and loaded with fields half known.
                using var file = new MemoryStream();
                WorldSerializer.Save(w, file);
                file.Position = 0;
                WorldSerializer.LoadInto(w, file);
                map.InvalidateAll();
            }
            using var fresh = Lit(w, lamps);
            byte[] straight = All(fresh, order);
            r.Shuffle(order);
            Assert.Equal(straight, All(map, order));
            Array.Sort(order);
        }
    }

    /// <summary>The field of a light that is gone serves the next of its size, with nothing left of what the other one lit.</summary>
    [Fact]
    public void ALampPutUpAgainNeedsNoNewField()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(79, 0, 9), w.Materials.Id("stone"));
        using var map = new LightMap(w);
        Int3 left = new(20, 2, 5), right = new(50, 2, 5);
        int id = map.AddLight(left, 32, 200);
        int[] Row() => Enumerable.Range(0, 80).Select(x => (int)map.LightAt(new(x, 1, 5))).ToArray();
        var before = Row();
        long bytes = Allocations.Of(() =>
        {
            map.RemoveLight(id);
            id = map.AddLight(left, 32, 200);
            map.LightAt(new(21, 1, 5));
        });
        Assert.True(bytes < 2000, $"{bytes} bytes"); // and not 300,000
        Assert.Equal(before, Row());
        map.RemoveLight(id);
        map.AddLight(right, 32, 200);
        using var fresh = new LightMap(w);
        fresh.AddLight(right, 32, 200);
        Assert.Equal(Enumerable.Range(0, 80).Select(x => (int)fresh.LightAt(new(x, 1, 5))), Row());
    }
}
