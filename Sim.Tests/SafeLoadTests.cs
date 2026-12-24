using System.IO.Compression;
using Sim;

namespace Sim.Tests;

/// <summary>A load either happens completely or not at all, and a loaded world wakes by itself.</summary>
public class SafeLoadTests
{
    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    /// <summary>A busy little world: weather, a fire in snow, smoke.</summary>
    private static Simulation Scene(int steps, int seed = 0)
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), stone);
        for (int z = 3; z <= 12; z++)
        for (int x = 3; x <= 12; x++)
            w.SetFill(new(x, 1, z), snow, (byte)(50 + (x * 7 + z * 13 + seed * 5) % 150));
        w.SetFill(new(7, 1, 7), MaterialTable.Air, 0);
        var sim = new Simulation(w);
        Configure(sim);
        sim.Air.Thermal.SetSource(new(7, 1, 7), 250 + seed);
        sim.Air.Gas.SetEmitter(new(8, 2, 8), w.Materials.Id("smoke"), 40);
        Run(sim, steps);
        return sim;
    }

    private static void Configure(Simulation sim)
    {
        sim.WeatherArea = (0, 0, 15, 15, 8);
        sim.Materials.Bounds = (0, 0, 15, 15);
        sim.Snowfall = 3;
    }

    private static void Run(Simulation sim, int steps)
    {
        for (int i = 0; i < steps * Simulation.MaterialInterval; i++) sim.Step();
    }

    /// <summary>A valid current file of another world, with one state block replaced or added.</summary>
    private static byte[] FileWithBlock(string key, int version, byte[] bytes)
    {
        var donor = Scene(20, seed: 3);
        var blocks = donor.World.CollectState().Where(b => b.Key != key).Append((key, version, bytes)).ToArray();
        return OldFormats.Write(donor.World, 5, blocks);
    }

    /// <summary>Tries a load that must fail, then checks that nothing at all has changed, now or in what follows.</summary>
    private static void AssertLoadFailsAndChangesNothing(byte[] file)
    {
        var sim = Scene(60);
        var twin = Scene(60);
        byte[] before = Saved(sim.World);
        Assert.Equal(before, Saved(twin.World));
        var dirtyBefore = sim.World.TakeDirtyKinds();

        Assert.ThrowsAny<Exception>(() => WorldSerializer.LoadInto(sim.World, new MemoryStream(file)));

        Assert.Equal(before, Saved(sim.World)); // cells, temperature, gas and every simulation's state
        Assert.Empty(sim.World.TakeDirtyKinds());
        Assert.Equal(twin.Tick, sim.Tick);
        Run(sim, 80);
        Run(twin, 80);
        Assert.Equal(Saved(twin.World), Saved(sim.World)); // and it carries on exactly as if nothing had been tried
        Assert.NotEmpty(dirtyBefore);
    }

    [Fact]
    public void TheFixtureWriterWritesTheCurrentFormat()
    {
        var sim = Scene(30);
        byte[] viaWriter = OldFormats.Write(sim.World, 5, sim.World.CollectState().ToArray());
        var a = Scene(0, seed: 9);
        var b = Scene(0, seed: 9);
        WorldSerializer.LoadInto(a.World, new MemoryStream(viaWriter));
        WorldSerializer.LoadInto(b.World, new MemoryStream(Saved(sim.World)));
        Assert.Equal(Saved(b.World), Saved(a.World));
        Assert.Equal(Saved(sim.World), Saved(a.World));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    [InlineData(200)]
    [InlineData(-40)]
    [InlineData(-500)]
    public void ATruncatedFileChangesNothing(int cut)
    {
        byte[] file = Saved(Scene(40, seed: 2).World);
        int length = cut > 0 ? Math.Min(cut, file.Length - 1) : file.Length + cut;
        AssertLoadFailsAndChangesNothing(file[..length]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(12)]
    public void AFileCutInItsLastBytesLoadsCompletelyOrNotAtAll(int missing)
    {
        // The last eight bytes are the compressor's checksum and length. Without them the
        // content may still be all there; then it loads, and it loads all of it.
        byte[] file = Saved(Scene(40, seed: 2).World);
        var whole = Scene(5);
        WorldSerializer.LoadInto(whole.World, new MemoryStream(file));

        var sim = Scene(60);
        byte[] before = Saved(sim.World);
        var ex = Record.Exception(() => WorldSerializer.LoadInto(sim.World, new MemoryStream(file[..^missing])));
        Assert.Equal(ex == null ? Saved(whole.World) : before, Saved(sim.World));
    }

    [Fact]
    public void AFileDamagedInTransitChangesNothing()
    {
        byte[] file = Saved(Scene(40, seed: 2).World);
        foreach (int at in new[] { file.Length / 3, file.Length / 2, file.Length - 20, file.Length - 6 })
        {
            byte[] damaged = (byte[])file.Clone();
            damaged[at] ^= 0x5A;
            AssertLoadFailsAndChangesNothing(damaged);
        }
    }

    [Theory]
    [InlineData("gas")]
    [InlineData("thermal")]
    [InlineData("materials")]
    [InlineData("simulation")]
    public void ADamagedStateBlockChangesNothing(string key)
    {
        var donor = Scene(20, seed: 3);
        var (_, version, good) = donor.World.CollectState().Single(b => b.Key == key);

        AssertLoadFailsAndChangesNothing(FileWithBlock(key, version, Array.Empty<byte>()));
        AssertLoadFailsAndChangesNothing(FileWithBlock(key, version, good[..(good.Length / 2)]));       // cut short
        AssertLoadFailsAndChangesNothing(FileWithBlock(key, version, good.Concat(new byte[3]).ToArray())); // too long
        // A count that claims far more than the block holds.
        byte[] lying = (byte[])good.Clone();
        int countAt = key switch { "materials" or "gas" => 8, "thermal" => 40, _ => -1 };
        if (countAt >= 0)
        {
            BitConverter.GetBytes(int.MaxValue).CopyTo(lying, countAt);
            AssertLoadFailsAndChangesNothing(FileWithBlock(key, version, lying));
        }
    }

    [Theory]
    [InlineData("gas")]
    [InlineData("thermal")]
    [InlineData("materials")]
    [InlineData("simulation")]
    public void ABlockFromANewerVersionOfItsOwnerChangesNothing(string key)
    {
        var donor = Scene(20, seed: 3);
        var (_, version, good) = donor.World.CollectState().Single(b => b.Key == key);
        var ex = Record.Exception(() => WorldSerializer.LoadInto(Scene(5).World, new MemoryStream(FileWithBlock(key, version + 1, good))));
        Assert.IsType<InvalidDataException>(ex);
        Assert.Contains(key, ex.Message);
        AssertLoadFailsAndChangesNothing(FileWithBlock(key, version + 1, good));
        AssertLoadFailsAndChangesNothing(FileWithBlock(key, 0, good));
    }

    [Fact]
    public void AGoodBlockAfterABadOneIsNotAppliedEither()
    {
        // "thermal" is the last block: the blocks before it are fine and prepared, and still nothing of them is applied.
        var donor = Scene(20, seed: 3);
        // (The entity layer adds "entities" and "simulation.agents", the world its "places"; all sort before "thermal".)
        Assert.True(donor.World.CollectState().Select(b => b.Key).SequenceEqual(new[] { "entities", "gas", "materials", "places", "simulation", "simulation.agents", "thermal" }));
        AssertLoadFailsAndChangesNothing(FileWithBlock("thermal", 2, new byte[] { 1, 2, 3 }));
    }

    [Fact]
    public void ABlockNobodyKnowsIsCarriedAlongNotAnError()
    {
        byte[] file = FileWithBlock("something-from-the-future", 7, new byte[] { 1, 2, 3, 4 });
        var sim = Scene(10);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        Configure(sim);

        // Saved again, the block is still in the file, version and all …
        byte[] again = Saved(sim.World);
        var other = new World(MaterialTable.CreateDefault());
        WorldSerializer.LoadInto(other, new MemoryStream(again));
        Assert.Contains(other.CollectState(), b => b.Key == "something-from-the-future" && b.Version == 7 && b.Bytes.SequenceEqual(new byte[] { 1, 2, 3, 4 }));

        // … and whoever knows it gets it when it attaches.
        int got = 0, gotVersion = 0;
        other.AttachState("something-from-the-future", 7, _ => { }, (r, v) => { int value = r.ReadInt32(); return () => { got = value; gotVersion = v; }; });
        Assert.Equal(0x04030201, got);
        Assert.Equal(7, gotVersion);
    }

    [Fact]
    public void AnOwnerSeesTheVersionItsBlockWasSavedWithAndCanRejectIt()
    {
        var old = new World(MaterialTable.CreateDefault());
        old.AttachState("game", 1, w => w.Write((short)12), (r, v) => { short coins = r.ReadInt16(); return () => { }; });
        byte[] file = Saved(old);

        // Version 2 of the same owner stores an int, and still reads version 1.
        var now = new World(MaterialTable.CreateDefault());
        int coins = 0;
        now.AttachState("game", 2, w => w.Write(coins), (r, v) =>
        {
            int value = v >= 2 ? r.ReadInt32() : r.ReadInt16();
            if (value < 0) throw new InvalidDataException("Negative coins");
            return () => coins = value;
        });
        WorldSerializer.LoadInto(now, new MemoryStream(file));
        Assert.Equal(12, coins);

        // Its own check failing stops the load before anything changes.
        coins = -5;
        byte[] bad = Saved(now);
        coins = 77;
        now.SetSolid(new(1, 1, 1), now.Materials.Id("stone"));
        Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(now, new MemoryStream(bad)));
        Assert.Equal(77, coins);
        Assert.Equal(now.Materials.Id("stone"), now.GetSolid(new(1, 1, 1)));
    }

    // ---- waking after a load ----

    /// <summary>A version 3 file: cells, temperature and gas, but nothing about what was awake.</summary>
    private static byte[] Version3(World w) => OldFormats.Write(w, 3);

    private static World Overhang()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(7, 0, 7), w.Materials.Id("stone"));
        w.SetFill(new(3, 5, 3), w.Materials.Id("snow"), 80); // in mid-air: an old save caught it falling
        return w;
    }

    [Fact]
    public void AnOldSaveSettlesAfterLoadingWithoutAnyoneWakingIt()
    {
        var sim = Scene(30);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(Version3(Overhang())));
        Assert.False(sim.Materials.RestoredFromSave);
        Assert.True(sim.Materials.AwakeCount > 0);
        sim.Snowfall = 0;
        Run(sim, 30);
        Assert.Equal((byte)80, sim.World.GetFill(new(3, 1, 3)).Amt);
        Assert.Equal(0, sim.World.GetFill(new(3, 5, 3)).Amt);
    }

    [Fact]
    public void LoadingACurrentSaveAndThenAnOldOneStillWakesTheMaterials()
    {
        var sim = Scene(30);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(Saved(Scene(45, seed: 1).World)));
        Assert.True(sim.Materials.RestoredFromSave);

        WorldSerializer.LoadInto(sim.World, new MemoryStream(Version3(Overhang())));
        Assert.False(sim.Materials.RestoredFromSave);
        Assert.Equal(1, sim.Materials.AwakeCount); // exactly the fill of the new world, nothing left over from the old
        sim.Snowfall = 0;
        Run(sim, 30);
        Assert.Equal((byte)80, sim.World.GetFill(new(3, 1, 3)).Amt);
    }

    [Fact]
    public void LoadingAnOldSaveAndThenACurrentOneContinuesExactly()
    {
        var straight = Scene(45, seed: 1);
        byte[] file = Saved(straight.World);
        Run(straight, 100);

        var sim = Scene(30);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(Version3(Overhang())));
        Run(sim, 7);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        Assert.True(sim.Materials.RestoredFromSave);
        Configure(sim);
        Run(sim, 100);
        Assert.Equal(Saved(straight.World), Saved(sim.World));
    }

    [Fact]
    public void AVersion4FileWithItsUnversionedBlocksStillLoads()
    {
        // Blocks as version 4 wrote them: no version field, and the layouts of that time
        // (thermal without the weather's carry, simulation without the ambient rate).
        var source = Overhang();
        source.AmbientTemperature = 4;
        byte[] thermal = OldFormats.Bytes(w => { w.Write(123L); w.Write(5L); w.Write(6L); w.Write(0); w.Write(1); w.Write(CellKey.Pack(new Int3(2, 1, 2))); w.Write(90); w.Write(int.MaxValue); });
        byte[] simulation = OldFormats.Bytes(w => { w.Write(600L); w.Write(0L); w.Write(0x1234567890ABCDEFul); });
        byte[] materials = OldFormats.Bytes(w => { w.Write(100L); w.Write(1); w.Write(CellKey.Pack(new Int3(3, 5, 3))); });
        byte[] file = OldFormats.Write(source, 4, ("materials", 0, materials), ("simulation", 0, simulation), ("thermal", 0, thermal));

        var sim = Scene(10);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        Assert.Equal(4, sim.World.AmbientTemperature);
        Assert.Equal(4 * World.TemperatureScale, sim.World.AmbientTemperatureUnits);
        Assert.Equal(600, sim.Tick);
        Assert.Equal((1, 1), sim.AmbientRate);
        Assert.Equal(5, sim.Air.Thermal.RemainderLost);
        Assert.Equal(1, sim.Air.Thermal.SourceCount);
        Assert.True(sim.Materials.RestoredFromSave);
        Assert.Equal(1, sim.Materials.AwakeCount);
    }
}
