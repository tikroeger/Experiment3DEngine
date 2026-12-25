using System.IO.Compression;
using Sim;

namespace Sim.Tests;

/// <summary>
/// Loading, second round: a file says completely what state the world is in, whatever was
/// running before, whoever attaches when, and whoever fails along the way.
/// </summary>
public class LoadFixTests
{
    internal static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    /// <summary>The content of a file, without the compression (whose bytes say nothing).</summary>
    internal static byte[] Unzip(byte[] file)
    {
        using var o = new MemoryStream();
        using (var g = new GZipStream(new MemoryStream(file), CompressionMode.Decompress)) g.CopyTo(o);
        return o.ToArray();
    }

    internal static byte[] Zip(byte[] raw)
    {
        using var o = new MemoryStream();
        using (var g = new GZipStream(o, CompressionLevel.Fastest, true)) g.Write(raw);
        return o.ToArray();
    }

    internal static void Load(World w, byte[] file) => WorldSerializer.LoadInto(w, new MemoryStream(file));

    private static void Catalog(Simulation s)
    {
        var c = s.Networks.Catalog;
        c.AddMedium(new NetworkMediumDef("water") { Material = "water" });
        c.AddKind(new NetworkKindDef("pipe", "water") { VolumePerCell = 40, LeakRate = 9 });
        c.AddNode(new NetworkNodeDef("source", 12, NetworkPortDef.Out("water", 1)));
        c.AddNode(new NetworkNodeDef("outlet", 5, NetworkPortDef.In("water", 1), NetworkPortDef.Outlet("water", 1)));
        c.AddNode(new NetworkNodeDef("radiator", 1, NetworkPortDef.In("water", 1)) { HeatsTo = 60 });
    }

    private static NetworkNodeDef Def(NetworkSim n, string name)
    {
        Assert.True(n.Catalog.TryNode(name, out var d));
        return d!;
    }

    private static void Configure(Simulation s)
    {
        s.WeatherArea = (-12, -12, 12, 12, 9);
        s.Materials.Bounds = (-12, -12, 12, 12);
        s.Snowfall = 4;
        s.Falling("water").Rate = 2;
        s.Falling("sand").Rate = 1;
    }

    /// <summary>Everything at once, across chunk borders and negative coordinates: a house, snow, fire, smoke, pipes.</summary>
    internal static Simulation Scene(int seed)
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), brick = w.Materials.Id("brick"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(-12, -2, -12), new(12, 0, 12), stone);
        for (int y = 1; y < 4; y++)
        for (int i = -4; i < 4; i++)
        {
            if (i != 0) w.SetFace(new(i, y, -4), Axis.Z, brick);
            w.SetFace(new(i, y, 4), Axis.Z, brick);
            w.SetFace(new(-4, y, i), Axis.X, brick);
            w.SetFace(new(4, y, i), Axis.X, brick);
        }
        for (int x = -4; x < 4; x++)
        for (int z = -4; z < 4; z++)
            w.SetSolid(new(x, 4, z), stone, CellShape.Slab);
        for (int x = -10; x < -5; x++)
        for (int z = -10; z < 10; z++)
            w.SetFill(new(x, 1, z), snow, (byte)(40 + (x * 31 + z * 17 + seed * 7 & 127)));
        var s = new Simulation(w);
        Configure(s);
        Catalog(s);
        s.Air.Thermal.SetSource(new(-1, 1, 0), 200 + seed);
        s.Air.Gas.SetEmitter(new(1, 1, 1), w.Materials.Id("smoke"), 30);
        var n = s.Networks;
        ushort pipe = n.Catalog.KindId("pipe");
        for (int x = -9; x <= 9; x++) n.AddSegment(new(x, 6, 2), pipe);
        n.AddNode(Def(n, "source"), new(-9, 6, 2));
        n.AddNode(Def(n, "outlet"), new(9, 6, 2));
        n.AddNode(Def(n, "radiator"), new(0, 6, 2));
        return s;
    }

    /// <summary>Material steps <paramref name="from"/> to <paramref name="to"/> of a fixed script of weather changes and building.</summary>
    internal static void Play(Simulation s, int from, int to, int seed)
    {
        for (int i = from; i < to; i++)
        {
            var r = new Random(seed * 100003 + i);
            if (i % 30 == 0)
            {
                s.World.AmbientTemperatureUnits = new[] { -160, 17, 250, 90, -40 }[i / 30 % 5];
                s.AmbientRate = new[] { (1, 1), (1, 3), (7, 5), (0, 1), (1, 1000) }[(i / 30 + seed) % 5];
            }
            if (r.Next(5) == 0)
            {
                var p = new Int3(r.Next(-12, 13), r.Next(1, 7), r.Next(-12, 13));
                ushort stone = s.World.Materials.Id("stone");
                switch (r.Next(5))
                {
                    case 0: s.World.SetSolid(p, stone); break;
                    case 1: s.World.SetSolid(p, 0); break;
                    case 2: s.World.SetSolid(p, stone, CellShape.Slab); break;
                    case 3:
                    {
                        var q = new Int3(r.Next(-9, 10), 6, 2);
                        s.Networks.LoadPendingState();
                        if (r.Next(2) == 0) s.Networks.DestroySegment(q, 0);
                        else s.Networks.AddSegment(q, 0);
                        break;
                    }
                    default: s.World.SetFace(p, (Axis)r.Next(3), (ushort)(r.Next(2) == 0 ? stone : 0)); break;
                }
            }
            for (int k = 0; k < Simulation.MaterialInterval; k++) s.Step();
        }
    }

    /// <summary>A number for what is in the cells, whatever order chunks and gas layers are kept in.</summary>
    internal static long Content(World w)
    {
        long sum = 0;
        foreach (var (cc, c) in w.Chunks)
        for (int i = 0; i < Chunk.Volume; i++)
        {
            ulong x = (ulong)((cc.X * 73L + cc.Y * 7919L + cc.Z * 104729L) * 1000003 + i) * 0x9E3779B97F4A7C15UL;
            x ^= x >> 31;
            long v = 0;
            v = v * 31 + c.Solid[i]; v = v * 31 + c.Shape[i]; v = v * 31 + c.FillMat[i]; v = v * 257 + c.FillAmt[i];
            v = v * 31 + c.FaceX[i]; v = v * 31 + c.FaceY[i]; v = v * 31 + c.FaceZ[i]; v = v * 31 + (c.Temp?[i] ?? 0);
            if (c.Gas != null)
                foreach (var l in c.Gas) v += l.Amt[i] * (l.Mat * 7907L + 3);
            sum += (long)(x | 1) * v;
        }
        return sum;
    }

    // ---- saving after a load gives the file again, and the run goes on as it would have ----

    /// <summary>
    /// Stop anywhere, save, load (into nothing, into a running world, into one that had
    /// loaded something else before), play on: the end is the same file, byte for byte.
    /// </summary>
    [Fact]
    public void ARunSplitAnywhereAndLoadedIntoAnythingEndsTheSame()
    {
        const int End = 220;
        for (int seed = 0; seed < 2; seed++)
        {
            var whole = Scene(seed);
            Play(whole, 0, End, seed);
            byte[] end = Unzip(Saved(whole.World));
            foreach (int split in new[] { 1, 90, 200 })
            for (int mode = 0; mode < 3; mode++)
            {
                var first = Scene(seed);
                Play(first, 0, split, seed);
                byte[] file = Saved(first.World);
                Simulation second;
                if (mode == 0)
                {
                    var w = new World(MaterialTable.CreateDefault());
                    Load(w, file);
                    second = new Simulation(w);
                    Catalog(second);
                }
                else
                {
                    second = Scene(seed + 50);
                    Play(second, 0, 25, seed + 7);
                    if (mode == 2)
                    {
                        Load(second.World, Saved(Scene(99).World));
                        Play(second, 0, 9, 3);
                    }
                    Load(second.World, file);
                }
                Configure(second);
                Assert.Equal(Unzip(file), Unzip(Saved(second.World)));
                Play(second, split, End, seed);
                Assert.True(Unzip(Saved(second.World)).AsSpan().SequenceEqual(end), $"seed {seed}, split at {split}, mode {mode}");
            }
        }
    }

    [Fact]
    public void RestingGasAtAChunkBorderSavesTheSameAfterLoading()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), smoke = w.Materials.Id("smoke");
        w.SetSolidBox(new(0, 0, 0), new(3, 3, 3), stone);
        w.SetSolidBox(new(0, 1, 1), new(2, 2, 2), 0);
        for (int y = 1; y <= 2; y++)
        for (int z = 1; z <= 2; z++)
            w.SetFace(new(0, y, z), Axis.X, stone);
        var s = new Simulation(w);
        w.AddGas(new(1, 1, 1), smoke, 200);
        for (int i = 0; i < 3000 && s.Air.Gas.ActiveCount > 0; i++) s.Air.Step();
        Assert.Equal(0, s.Air.Gas.ActiveCount);
        w.SetSolid(new(-20, 0, 0), stone); // the world's extent grows over an empty chunk beside the room
        byte[] file = Saved(w);

        var w2 = new World(MaterialTable.CreateDefault());
        _ = new Simulation(w2);
        Load(w2, file);
        Assert.Equal(w.Chunks.Count, w2.Chunks.Count);
        Assert.Equal(Unzip(file), Unzip(Saved(w2)));
    }

    [Fact]
    public void AGasThatWasGoneAtTheSaveAndComesBackSavesInTheSameOrder()
    {
        static World Build(out Simulation s)
        {
            var w = new World(MaterialTable.CreateDefault());
            w.SetSolidBox(new(0, 0, 0), new(6, 6, 6), 1);
            w.SetSolidBox(new(1, 1, 1), new(5, 5, 5), 0);
            s = new Simulation(w);
            w.SetGas(new(2, 2, 2), w.Materials.Id("smoke"), 9);
            w.SetGas(new(2, 2, 2), w.Materials.Id("smoke"), 0);
            w.AmbientTemperature = 90;
            w.AddGas(new(3, 3, 3), w.Materials.Id("steam"), 100);
            return w;
        }
        var a = Build(out var sa);
        byte[] file = Saved(a);
        var b = new World(MaterialTable.CreateDefault());
        var sb = new Simulation(b);
        Load(b, file);
        foreach (var (w, s) in new[] { (a, sa), (b, sb) })
        {
            w.AddGas(new(4, 4, 4), w.Materials.Id("smoke"), 50);
            for (int i = 0; i < 60; i++) s.Step();
        }
        Assert.Equal(Content(a), Content(b));
        Assert.Equal(Unzip(Saved(a)), Unzip(Saved(b)));
    }

    [Fact]
    public void GasLayersAreKeptInOrderOfMaterialWhicheverCameFirst()
    {
        var table = MaterialTable.CreateDefault();
        ushort smoke = table.Id("smoke"), steam = table.Id("steam");
        var a = new World(table);
        a.AddGas(new(1, 1, 1), smoke, 5);
        a.AddGas(new(1, 1, 1), steam, 5);
        var b = new World(table);
        b.AddGas(new(1, 1, 1), steam, 5);
        b.AddGas(new(1, 1, 1), smoke, 5);
        Assert.Equal(a.Chunks[default].Gas!.Select(l => l.Mat), b.Chunks[default].Gas!.Select(l => l.Mat));
        Assert.Equal(Unzip(Saved(a)), Unzip(Saved(b)));
    }

    // ---- damaged files ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FlippedBitsNeverChangeAnythingWhenTheLoadFails(bool insideTheCompression)
    {
        var donor = Scene(3);
        Play(donor, 0, 40, 3);
        byte[] file = Saved(donor.World), raw = Unzip(file);
        Simulation Fresh()
        {
            var s = Scene(1);
            Play(s, 0, 40, 1);
            s.World.TakeDirtyKinds();
            return s;
        }
        var sim = Fresh();
        byte[] before = Saved(sim.World);
        var r = new Random(5);
        int tail = Math.Max(0, raw.Length - 12000), failed = 0;
        for (int n = 0; n < 150; n++)
        {
            byte[] f = (byte[])(insideTheCompression ? raw : file).Clone();
            int at = insideTheCompression ? (n % 3 == 0 ? r.Next(200) : r.Next(tail, raw.Length)) : r.Next(f.Length);
            f[at] ^= (byte)(1 << r.Next(8));
            if (insideTheCompression) f = Zip(f);
            try
            {
                Load(sim.World, f);
            }
            catch (Exception)
            {
                failed++;
                Assert.Equal(before, Saved(sim.World));
                Assert.Empty(sim.World.TakeDirtyKinds());
                continue;
            }
            // Accepted (the bit was in a cell, say): then the world must also run.
            Configure(sim);
            for (int k = 0; k < 12; k++) sim.Step();
            sim = Fresh();
        }
        Assert.True(failed > 10);
    }

    [Fact]
    public void TruncatedContentNeverLoads()
    {
        var donor = Scene(3);
        Play(donor, 0, 40, 3);
        byte[] raw = Unzip(Saved(donor.World));
        var sim = Scene(1);
        Play(sim, 0, 40, 1);
        byte[] before = Saved(sim.World);
        var r = new Random(6);
        for (int n = 0; n < 120; n++)
        {
            int len = n < 60 ? raw.Length - 1 - n : r.Next(raw.Length);
            Assert.ThrowsAny<Exception>(() => Load(sim.World, Zip(raw[..len])));
            Assert.Equal(before, Saved(sim.World));
        }
        Assert.ThrowsAny<Exception>(() => Load(sim.World, Zip(raw.Append((byte)0).ToArray())));
        Assert.Equal(before, Saved(sim.World));
    }

    [Fact]
    public void AFileHoldingABlockTwiceIsRefused()
    {
        var donor = Scene(3);
        var blocks = donor.World.CollectState();
        byte[] file = OldFormats.Write(donor.World, 5, blocks.Append(blocks[0]).ToArray());
        var sim = Scene(1);
        byte[] before = Saved(sim.World);
        Assert.Throws<InvalidDataException>(() => Load(sim.World, file));
        Assert.Equal(before, Saved(sim.World));
    }

    // ---- owners ----

    private static byte[] WithBlock(World w, string key, int version, byte[] bytes) =>
        OldFormats.Write(w, 5, w.CollectState().Where(b => b.Key != key).Append((key, version, bytes)).ToArray());

    [Fact]
    public void AnOwnerWhoseWaitingBlockIsBadLeavesASaveableWorld()
    {
        var donor = Scene(3);
        byte[] file = WithBlock(donor.World, "thermal", 2, new byte[] { 1, 2, 3 });
        var w = new World(MaterialTable.CreateDefault());
        Load(w, file);
        Assert.Throws<InvalidDataException>(() => new Simulation(w));
        var keys = w.CollectState().Select(b => b.Key).ToList();
        Assert.Equal(keys.Distinct().Count(), keys.Count);
        Assert.Contains("thermal", keys);
        var again = new World(MaterialTable.CreateDefault());
        Load(again, Saved(w)); // and what it saves can be loaded
    }

    [Fact]
    public void AGameBlockRejectedOnAttachIsNotSavedTwice()
    {
        var a = new World(MaterialTable.CreateDefault());
        a.AttachState("game", 2, w => w.Write(1L), (r, v) => { r.ReadInt64(); return () => { }; });
        var b = new World(MaterialTable.CreateDefault());
        Load(b, Saved(a)); // nobody attached yet
        int coins = 5;
        // An older program, which knows only version 1 of its block: refused.
        Assert.Throws<InvalidDataException>(() =>
            b.AttachState("game", 1, w => w.Write(coins), (r, v) => { int c = r.ReadInt32(); return () => coins = c; }));
        // A world always carries the block of its entities as well, so only the game's own are counted.
        Assert.Equal(new[] { ("game", 2) }, b.CollectState().Where(s => s.Key == "game").Select(s => (s.Key, s.Version)));
        Assert.Equal(5, coins);
        Load(b, Saved(b));
        // The right owner still gets it afterwards.
        long got = 0;
        b.AttachState("game", 2, w => w.Write(got), (r, v) => { long x = r.ReadInt64(); return () => got = x; });
        Assert.Equal(1L, got);
    }

    [Fact]
    public void AWaitingBlockWhoseOwnerFailsToPutItInPlaceStaysWaiting()
    {
        var a = new World(MaterialTable.CreateDefault());
        a.AttachState("game", w => w.Write(7), r => r.ReadInt32());
        var b = new World(MaterialTable.CreateDefault());
        Load(b, Saved(a));
        // The simple form reads after the fact, so a failure comes while putting the state in place.
        Assert.Throws<EndOfStreamException>(() => b.AttachState("game", w => w.Write(0L), r => r.ReadInt64()));
        // A world always carries the block of its entities as well, so only the game's own are counted.
        Assert.Equal(new[] { ("game", 1) }, b.CollectState().Where(s => s.Key == "game").Select(s => (s.Key, s.Version)));
        int got = 0;
        b.AttachState("game", w => w.Write(got), r => got = r.ReadInt32());
        Assert.Equal(7, got);
    }

    private static byte[] GameFile(int value)
    {
        var w = new World(MaterialTable.CreateDefault());
        w.AttachState("game", 1, b => b.Write(value), (r, v) => { r.ReadInt32(); return () => { }; });
        return Saved(w);
    }

    [Fact]
    public void AnOwnerAttachedWhileTheWorldReloadsGetsTheBlockOfTheNewFile()
    {
        var world = new World(MaterialTable.CreateDefault());
        int got = -1;
        bool attached = false;
        Load(world, GameFile(111)); // nobody has asked for "game" yet, so it is kept
        world.Reloaded += () =>
        {
            if (attached) return;
            attached = true;
            world.AttachState("game", 1, b => b.Write(got), (r, v) => { int x = r.ReadInt32(); return () => got = x; });
        };
        Load(world, GameFile(222));
        Assert.Equal(222, got);
        Assert.Equal(GameFile(222), Saved(world));
    }

    [Fact]
    public void AnOwnerReplacedWhileTheWorldReloadsGetsTheBlockOfTheNewFileAndTheOldOwnerNothing()
    {
        var world = new World(MaterialTable.CreateDefault());
        int old = -1, got = -1;
        world.AttachState("game", 1, b => b.Write(old), (r, v) => { int x = r.ReadInt32(); return () => old = x; });
        Load(world, GameFile(111));
        Assert.Equal(111, old);
        world.Reloaded += () =>
            world.AttachState("game", 1, b => b.Write(got), (r, v) => { int x = r.ReadInt32(); return () => got = x; });
        Load(world, GameFile(222));
        Assert.Equal(222, got);
        Assert.Equal(111, old);
    }

    // ---- a file without state blocks ----

    /// <summary>
    /// Versions 1 to 3 hold no state of the simulations, and a version 4 file need not: the
    /// loaded world then starts from the defaults, not from what happened to be running.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void AFileWithoutStateGivesTheSameWorldWhateverWasRunningBefore(int version)
    {
        var source = Scene(4);
        Play(source, 0, 40, 4);
        byte[] file = OldFormats.Write(source.World, version);

        var fresh = new Simulation(new World(MaterialTable.CreateDefault()));
        Load(fresh.World, file);
        var busy = Scene(1);
        Play(busy, 0, 65, 1);
        busy.AmbientRate = (1, 20);
        busy.World.AmbientTemperature = 31;
        Load(busy.World, file);

        foreach (var sim in new[] { fresh, busy })
        {
            Assert.Equal(0, sim.Tick);
            Assert.Equal(0, sim.ActionTicks);
            Assert.Equal((1, 1), sim.AmbientRate);
            Assert.Equal(0, sim.Air.Thermal.SourceCount);
            Assert.Equal(0, sim.Air.Gas.EmitterCount);
            Assert.Equal(0, sim.Air.Thermal.RemainderLost);
            Assert.Equal(0, sim.Networks.SegmentCount);
            int ambient = version >= 3 ? source.World.AmbientTemperature * World.TemperatureScale : World.DefaultAmbientUnits;
            Assert.Equal(ambient, sim.World.AmbientTemperatureUnits);
        }
        Assert.Equal(Content(fresh.World), Content(busy.World));

        // And from there both do the same, weather included.
        foreach (var sim in new[] { fresh, busy })
        {
            sim.Weather.Clear();
            Configure(sim);
            sim.World.AmbientTemperature = 3;
            for (int i = 0; i < 60 * Simulation.MaterialInterval; i++) sim.Step();
        }
        Assert.Equal(fresh.Tick, busy.Tick);
        Assert.Equal(Content(fresh.World), Content(busy.World));
        Assert.Equal(fresh.World.CollectState().Single(b => b.Key == "thermal").Bytes, busy.World.CollectState().Single(b => b.Key == "thermal").Bytes);
        Assert.Equal(fresh.World.CollectState().Single(b => b.Key == "gas").Bytes, busy.World.CollectState().Single(b => b.Key == "gas").Bytes);
        Assert.Equal(fresh.World.CollectState().Single(b => b.Key == "materials").Bytes, busy.World.CollectState().Single(b => b.Key == "materials").Bytes);
        Assert.Equal(fresh.World.CollectState().Single(b => b.Key == "simulation").Bytes, busy.World.CollectState().Single(b => b.Key == "simulation").Bytes);
    }

    // ---- failures while the loaded world is put in place ----

    [Fact]
    public void AFailingReloadedHandlerStillLeavesTheSimulationsRestored()
    {
        var donor = Scene(3);
        Play(donor, 0, 40, 3);
        byte[] file = Saved(donor.World);
        var sim = Scene(1);
        Play(sim, 0, 20, 1);
        int later = 0;
        sim.World.Reloaded += () => throw new InvalidOperationException("view broke");
        sim.World.Reloaded += () => later++;

        var ex = Assert.Throws<AggregateException>(() => Load(sim.World, file));
        Assert.Equal("view broke", Assert.Single(ex.InnerExceptions).Message);
        Assert.Equal(1, later); // the subscriber after the failing one was told too
        Assert.Equal(donor.Tick, sim.Tick);
        Assert.Equal(Unzip(file), Unzip(Saved(sim.World)));
    }

    [Fact]
    public void AFailingOwnerDoesNotKeepTheOthersFromTheirState()
    {
        // "aaa" sorts before every block of the simulations and "zzz" after them.
        static void Attach(World w, string key, Action commit) =>
            w.AttachState(key, 1, b => b.Write(1), (r, v) => { r.ReadInt32(); return commit; });

        var donor = Scene(3);
        Attach(donor.World, "aaa", () => { });
        Attach(donor.World, "zzz", () => { });
        Play(donor, 0, 40, 3);
        byte[] file = Saved(donor.World);

        var sim = Scene(1);
        int last = 0;
        Attach(sim.World, "aaa", () => throw new InvalidOperationException("first broke"));
        Attach(sim.World, "zzz", () => last++);
        Play(sim, 0, 20, 1);

        var ex = Assert.Throws<AggregateException>(() => Load(sim.World, file));
        Assert.Contains("aaa", Assert.Single(ex.InnerExceptions).Message);
        Assert.Equal("first broke", ex.InnerExceptions[0].InnerException!.Message);
        Assert.Equal(1, last);
        Assert.Equal(donor.Tick, sim.Tick);
        Assert.Equal(donor.Air.Thermal.SourceCount, sim.Air.Thermal.SourceCount);
        Assert.Equal(Content(donor.World), Content(sim.World));
        // The world is whole: it runs on exactly as the saved one does.
        Play(donor, 40, 70, 3);
        Configure(sim);
        Play(sim, 40, 70, 3);
        Assert.Equal(Content(donor.World), Content(sim.World));
    }

    // ---- the ambient rate is kept within what the arithmetic holds ----

    [Theory]
    [InlineData(2, 6, 1, 3)]
    [InlineData(0, 7, 0, 1)]
    [InlineData(1_000_000, 999_999, 1_000_000, 999_999)]
    [InlineData(int.MaxValue, 1, 1_000_000, 1)]
    [InlineData(int.MaxValue, int.MaxValue, 1, 1)]
    [InlineData(int.MaxValue, 3, 1_000_000, 1)]
    [InlineData(3, 4_000_000, 1, 1_000_000)]
    [InlineData(1, int.MaxValue, 0, 1)]
    public void TheAmbientRateIsReducedAndLimited(int num, int den, int keptNum, int keptDen)
    {
        var sim = new Simulation(new World(MaterialTable.CreateDefault())) { AmbientRate = (num, den) };
        Assert.Equal((keptNum, keptDen), sim.AmbientRate);
    }

    [Theory]
    [InlineData(1, 100000)]
    [InlineData(1, int.MaxValue)]
    [InlineData(int.MaxValue, int.MaxValue)]
    [InlineData(1000000, 1)]
    [InlineData(int.MaxValue, 1)]
    public void AnExtremeRateOverALargeHotAreaRunsAndItsSaveLoads(int num, int den)
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), w.Materials.Id("stone"));
        for (int x = 0; x < 16; x++)
        for (int z = 0; z < 16; z++)
        for (int y = 1; y <= 2; y++)
            w.SetFill(new(x, y, z), snow, 255);
        w.AmbientTemperature = 1000;
        // Far more columns than hold snow: each hit stands for a great many steps.
        var sim = new Simulation(w) { WeatherArea = (0, 0, 511, 511, 5), AmbientRate = (num, den), ThawColumns = 1 };
        long before = ThawTests.Total(w, snow), least = before;
        for (int i = 0; i < 6000; i++)
        {
            sim.Step();
            if (i % 600 != 0) continue;
            long now = ThawTests.Total(w, snow);
            Assert.InRange(now, 0, least);
            least = now;
            var copy = new Simulation(new World(MaterialTable.CreateDefault()));
            Load(copy.World, Saved(w));
            Assert.Equal(sim.AmbientRate, copy.AmbientRate);
        }
        if (sim.AmbientRate.Num > 0) Assert.True(least < before);
    }

    /// <summary>A rate and area the setters accept must not leave a save that cannot be loaded.</summary>
    [Fact]
    public void AfterTheLargestRateTheSaveStillLoads()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(31, 0, 31), 1);
        for (int x = 0; x < 32; x++)
        for (int z = 0; z < 32; z++)
            w.SetFill(new(x, 1, z), w.Materials.Id("snow"), 255);
        w.AmbientTemperature = 1000;
        var s = new Simulation(w) { WeatherArea = (0, 0, 510, 510, 5), AmbientRate = (int.MaxValue, 1), ThawColumns = 1 };
        for (int n = 0; n < 6000; n++)
        {
            s.Step();
            if (n % 60 == 59) Load(new Simulation(new World(MaterialTable.CreateDefault())).World, Saved(w));
        }
    }

    [Fact]
    public void ADenominatorTooLargeForTheCarryIsRefused()
    {
        var w = new World(MaterialTable.CreateDefault());
        var thermal = new ThermalSim(w);
        Assert.Throws<ArgumentOutOfRangeException>(() => thermal.WeatherColumn(0, 0, 5, 1, ThermalSim.MaxStepsDen + 1));
        thermal.WeatherColumn(0, 0, 5, long.MaxValue, ThermalSim.MaxStepsDen);
    }
}
