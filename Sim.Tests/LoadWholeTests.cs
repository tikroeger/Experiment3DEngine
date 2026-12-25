using Sim;
using Sim.Scenarios;
using Xunit;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>What a game's own code can and cannot do to a file while it is being put in place.</summary>
public class LoadWholeTests
{
    [Fact]
    public void NobodyIsToldCellByCellWhatAFileBrings()
    {
        // The chest comes before what lies in it: a handler that took it away then left things inside nothing.
        var from = Floor();
        var chest = from.Entities.Spawn("chest", new(4, 1, 4))!;
        for (int i = 0; i < 3; i++) Assert.True(from.Entities.PutInto(chest, from.Entities.Create("coin")));
        from.Entities.SpawnOnFace("door", new(9, 1, 9), Axis.X);
        var file = LoadFixTests.Saved(from);

        var w = Floor();
        int blocking = 0, resets = 0;
        w.Entities.BlockingChanged += _ =>
        {
            blocking++;
            foreach (var e in w.Entities.All.ToArray()) w.Entities.Remove(e);
        };
        w.Entities.Reset += () => resets++;
        LoadFixTests.Load(w, file);
        Assert.Equal(0, blocking);
        Assert.True(resets > 0);
        Assert.Equal(LoadFixTests.Unzip(file), LoadFixTests.Unzip(LoadFixTests.Saved(w)));
        LoadFixTests.Load(Floor(), LoadFixTests.Saved(w));
        Assert.True(w.Entities.BlocksCellMovement(new(4, 1, 4)));

        w.Entities.Remove(w.Entities.All.First(e => e.Def.Name == "chest")); // and from then on it is told again
        Assert.True(blocking > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AResetHandlerThatFailsKeepsNobodyFromHearing(bool first)
    {
        World Lit(out Simulation sim, bool failing)
        {
            var w = Floor();
            if (failing && first) w.Entities.Reset += () => throw new FormatException();
            sim = new Simulation(w);
            if (failing && !first) w.Entities.Reset += () => throw new FormatException();
            return w;
        }
        var from = Lit(out var there, false);
        from.Entities.SpawnOnFace("lamp", new(5, 1, 5), Axis.X)!.Set(StateKeys.On, true);
        there.Step();
        int light = there.Lights.LightAt(new(5, 1, 5));
        Assert.True(light > 0);

        var w = Lit(out var sim, true);
        int heard = 0;
        w.Entities.Reset += () => heard++;
        Assert.Throws<AggregateException>(() => LoadFixTests.Load(w, LoadFixTests.Saved(from)));
        Assert.True(heard > 0);
        Assert.Equal(light, sim.Lights.LightAt(new(5, 1, 5)));
        Assert.Equal(LoadFixTests.Unzip(LoadFixTests.Saved(from)), LoadFixTests.Unzip(LoadFixTests.Saved(w)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RulesFindWhatAFileBringsWhoeverHearsOfItFirst(bool fails)
    {
        var from = ScenarioKit.Flat();
        from.World.Entities.SpawnOnFace("lamp", new(4, 1, 9), Axis.Z)!.Set(Scenario.EntityNameKey, "gate");
        _ = from.Scenario;
        var file = LoadFixTests.Saved(from.World);

        // This handler is there before the scenario, so it hears of the load before the scenario does.
        var sim = ScenarioKit.Flat();
        bool loading = false;
        Entity? found = null;
        sim.World.Entities.Reset += () =>
        {
            if (!loading) return;
            found = sim.Scenario.FindEntity("gate");
            if (fails) throw new FormatException();
        };
        Assert.Null(sim.Scenario.FindEntity("gate"));
        loading = true;
        if (fails) Assert.Throws<AggregateException>(() => LoadFixTests.Load(sim.World, file));
        else LoadFixTests.Load(sim.World, file);
        var gate = Assert.Single(sim.World.Entities.All);
        Assert.Same(gate, found);
        Assert.Same(gate, sim.Scenario.FindEntity("gate"));
    }

    [Fact]
    public void ALoadMakesNoChunkThatIsNotInTheFile()
    {
        // Something in the way where the air is warm, next to a chunk that is missing inside the box around all
        // others. No simulation has run in this world, or it would have made that chunk itself.
        var from = Floor(2 * Chunk.Size);
        from.SetSolid(new(-3, 0, 3), 1);
        var gap = new Int3(-1, 0, 1);
        from.Entities.Spawn("chest", new(0, 1, Chunk.Size + 4));
        from.SetTemperature(new(0, 1, Chunk.Size + 4), 300);
        Assert.False(from.Chunks.ContainsKey(gap));
        var file = LoadFixTests.Saved(from);

        var sim = new Simulation(Floor());
        LoadFixTests.Load(sim.World, file);
        Assert.False(sim.World.Chunks.ContainsKey(gap));
        Assert.Equal(from.Chunks.Count, sim.World.Chunks.Count);
    }

    [Fact]
    public void NoCountInAFileReservesMemoryOrFailsInAnyOtherWay()
    {
        var w = Floor(4);
        var sim = new Simulation(w);
        w.Entities.Spawn("chest", new(1, 1, 1));
        w.SetTemperature(new(2, 1, 2), 90);
        w.SetGas(new(2, 1, 1), w.Materials.Id("steam"), 90);
        sim.Step();
        var good = LoadFixTests.Unzip(LoadFixTests.Saved(w));
        Assert.Single(w.Chunks);
        // The cells of the one chunk hold no counts; everything around them is tried.
        const int cells = Chunk.Volume * (2 + 1 + 2 + 1 + 2 + 2 + 2);
        int first = 4 + 4 + 4;
        for (ushort id = 0; id < w.Materials.Count; id++) first += 1 + w.Materials[id].Name.Length;
        Assert.Equal(1, BitConverter.ToInt32(good, first)); // so many chunks
        int skip = first + 4 + 12, loaded = 0, refused = 0;
        for (int p = 4; p + 4 <= good.Length; p++)
        {
            if (p == skip) p += cells;
            foreach (int count in new[] { 0x6F000001, 0x10000000, -1 })
            {
                var bad = (byte[])good.Clone();
                BitConverter.TryWriteBytes(bad.AsSpan(p), count);
                var other = Floor(4);
                _ = new Simulation(other);
                var file = LoadFixTests.Zip(bad);
                long before = GC.GetAllocatedBytesForCurrentThread();
                try { LoadFixTests.Load(other, file); loaded++; }
                catch (Exception e) when (e is InvalidDataException or EndOfStreamException) { refused++; }
                long used = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.True(used < 32 << 20, $"{used >> 20} MB for {count} at byte {p}");
            }
        }
        Assert.True(refused > 100, $"{refused} refused, {loaded} loaded");
    }

    [Fact]
    public void ALargeBlockOfStateComesBackWhole()
    {
        var bytes = new byte[5_000_001];
        new Random(3).NextBytes(bytes);
        var w = Floor(4);
        w.AttachState("large", 1, b => b.Write(bytes), (_, _) => () => { });
        var file = LoadFixTests.Saved(w);
        byte[]? read = null;
        var other = Floor(4);
        other.AttachState("large", 1, _ => { }, (r, _) => { read = r.ReadBytes(bytes.Length + 1); return () => { }; });
        LoadFixTests.Load(other, file);
        Assert.Equal(bytes, read);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGameSavedWhileFiresArePutOutHasNoneOfThem(bool atACell)
    {
        var sim = FireScenes.Field();
        foreach (var c in new Int3[] { new(4, 1, 5), new(6, 1, 5), new(5, 1, 6) }) // around one cell
        {
            sim.World.SetSolid(c, sim.World.Materials.Id("wood"));
            Assert.True(sim.Fire.Ignite(FireTarget.Block(c)));
        }
        int told = 0;
        var files = new List<byte[]>();
        sim.Fire.Extinguished += (_, _) =>
        {
            told++;
            Assert.Equal(0, sim.Fire.BurningCount);
            files.Add(LoadFixTests.Saved(sim.World));
        };
        Assert.Equal(3, atACell ? sim.Fire.Extinguish(new Int3(5, 1, 5)) : sim.Fire.ExtinguishAll());
        Assert.Equal(3, told);
        foreach (var file in files)
        {
            var other = FireScenes.Field();
            LoadFixTests.Load(other.World, file);
            Assert.Equal(0, other.Fire.BurningCount);
        }
        Assert.Equal(0, sim.Fire.ExtinguishAll());
    }
}
