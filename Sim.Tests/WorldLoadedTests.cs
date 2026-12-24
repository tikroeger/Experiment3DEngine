using Sim;

namespace Sim.Tests;

/// <summary><see cref="World.Loaded"/> comes once, after every block, whatever the blocks are called.</summary>
public class WorldLoadedTests
{
    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    private static World With(List<string> log)
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolid(new(1, 0, 1), w.Materials.Id("stone"));
        foreach (string key in new[] { "zz", "aa" })
            w.AttachState(key, 1, b => b.Write(7), (r, _) =>
            {
                r.ReadInt32();
                return () => log.Add(key);
            });
        w.Reloaded += () => log.Add("reloaded");
        w.Loaded += () => log.Add("loaded");
        return w;
    }

    [Fact]
    public void ItComesOnceAfterEveryBlock()
    {
        var log = new List<string>();
        var w = With(log);
        byte[] save = Saved(w);
        Assert.Empty(log);
        WorldSerializer.LoadInto(w, new MemoryStream(save));
        Assert.Equal(new[] { "reloaded", "aa", "zz", "loaded" }, log);
        Assert.Equal(save, Saved(w));
    }

    [Fact]
    public void ADamagedFileDoesNotRaiseItAndAFailingListenerStopsNobody()
    {
        var log = new List<string>();
        var w = With(log);
        byte[] save = Saved(w);
        Assert.ThrowsAny<Exception>(() => WorldSerializer.LoadInto(w, new MemoryStream(save[..(save.Length / 2)])));
        Assert.Empty(log);

        int told = 0;
        w.Reloaded += () => throw new InvalidOperationException("no");
        w.Loaded += () => throw new InvalidOperationException("no");
        w.Loaded += () => told++;
        Assert.Throws<AggregateException>(() => WorldSerializer.LoadInto(w, new MemoryStream(save)));
        Assert.Equal(1, told);
    }
}
