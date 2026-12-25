using System.IO.Compression;
using Sim;

namespace Sim.Tests;

/// <summary>Saves of networks with temperature, pressure and speed: exact, in two blocks, and checked before anything changes.</summary>
public class PlantSaveTests
{
    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    /// <summary>A world file without its packing.</summary>
    private static byte[] Unpacked(byte[] file)
    {
        using var raw = new MemoryStream();
        using (var gz = new GZipStream(new MemoryStream(file), CompressionMode.Decompress)) gz.CopyTo(raw);
        return raw.ToArray();
    }

    private static byte[] Packed(byte[] raw)
    {
        using var file = new MemoryStream();
        using (var gz = new GZipStream(file, CompressionLevel.Fastest, leaveOpen: true)) gz.Write(raw);
        return file.ToArray();
    }

    private static int PlaceOfSecondBlock(byte[] raw) => System.Text.Encoding.Latin1.GetString(raw).IndexOf(NetworkSim.MoreStateKey, StringComparison.Ordinal);

    private static Simulation Loaded(byte[] file)
    {
        var w = new World(PlantTests.Materials());
        var sim = new Simulation(w);
        WorldSerializer.LoadInto(w, new MemoryStream(file));
        PlantTests.Define(sim.Networks.Catalog);
        return sim;
    }

    private static byte[] Bytes(NetworkSim net)
    {
        var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        net.Write(w);
        w.Flush();
        return ms.ToArray();
    }

    private static NetworkSim Read(byte[] bytes, NetworkCatalog catalog)
    {
        var net = new NetworkSim(catalog: catalog);
        net.Read(new BinaryReader(new MemoryStream(bytes)));
        return net;
    }

    [Theory]
    [InlineData(120)] // burning up
    [InlineData(345)] // the valve just opened, the engine coming up to speed
    [InlineData(371)]
    public void APlantGoesOnFromASaveAsIfNothingHadHappened(int at)
    {
        var sim = PlantTests.Build();
        void Go(Simulation s, int from, int to)
        {
            for (int i = from; i < to; i++)
            {
                if (i == 340) s.Networks.FindNode("main")!.Opening = 1000;
                if (i == 420) s.Networks.Damage(new(4, 2, 0), s.Networks.Catalog.KindId("steam_pipe"), 700);
                PlantTests.Steps(s, 1);
            }
        }
        Go(sim, 0, at);
        var other = Loaded(Saved(sim.World));
        Assert.Equal(Saved(sim.World), Saved(other.World)); // also while it waits for its first step
        other.Networks.LoadPendingState();
        Assert.Equal(Saved(sim.World), Saved(other.World));
        // Everything a view reads is there at once.
        Assert.Equal(sim.Networks.StateAt(new(0, 2, 0), 6), other.Networks.StateAt(new(0, 2, 0), 6));
        Go(sim, at, 480);
        Go(other, at, 480);
        Assert.Equal(Saved(sim.World), Saved(other.World));
        Assert.Equal(sim.Networks.HeatBooks, other.Networks.HeatBooks);
    }

    [Fact]
    public void ASaveMadeInAHandlerTellsWhatWasNotToldYet()
    {
        var sim = PlantTests.Build();
        var net = sim.Networks;
        PlantTests.Steps(sim, 10);
        ushort pipe = net.Catalog.KindId("steam_pipe"), shaft = net.Catalog.KindId("shaft");
        byte[]? file = null;
        var told = new List<(NetworkAlarmKind, Int3)>();
        net.Alarm += a =>
        {
            told.Add((a.What, a.Cell));
            if (file != null) return;
            net.Damage(new(7, 2, -1), shaft, 1000); // told after this one
            file = Saved(sim.World);
        };
        net.Damage(new(4, 2, 0), pipe, 1000);
        Assert.Equal(new[] { (NetworkAlarmKind.Burst, new Int3(4, 2, 0)), (NetworkAlarmKind.Burst, new Int3(7, 2, -1)) }, told);

        var other = Loaded(file!);
        var heard = new List<(NetworkAlarmKind, Int3)>();
        other.Networks.Alarm += a => heard.Add((a.What, a.Cell));
        PlantTests.Steps(other, 1);
        Assert.Equal(new[] { (NetworkAlarmKind.Burst, new Int3(7, 2, -1)) }, heard);
        PlantTests.Steps(sim, 1);
        Assert.Equal(Saved(sim.World), Saved(other.World));
    }

    [Fact]
    public void AHandlerMayLoadAFileOrThrow()
    {
        var sim = PlantTests.Build();
        var file = Saved(sim.World);
        ushort pipe = sim.Networks.Catalog.KindId("steam_pipe");
        int calls = 0;
        void Load(NetworkAlarm _)
        {
            calls++;
            WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        }
        sim.Networks.Alarm += Load;
        sim.Networks.Damage(new(4, 2, 0), pipe, 1000);
        Assert.Equal(1, calls);
        sim.Networks.LoadPendingState();
        Assert.True(sim.Networks.NetworkAt(new(4, 2, 0), pipe) >= 0);
        sim.Networks.Alarm -= Load;

        int heard = 0;
        void Throw(NetworkAlarm _) => throw new InvalidOperationException("handler");
        sim.Networks.Alarm += Throw;
        Assert.Throws<InvalidOperationException>(() => sim.Networks.Damage(new(4, 2, 0), pipe, 1000));
        sim.Networks.Alarm -= Throw;
        sim.Networks.Alarm += _ => heard++;
        PlantTests.Steps(sim, 2); // the step after works, and tells nothing twice
        Assert.Equal(0, heard);
    }

    [Fact]
    public void PlainNetworksWriteNoSecondBlockAndTheSameStreamAsEver()
    {
        var w = new World(MaterialTable.CreateDefault());
        var sim = new Simulation(w);
        var net = sim.Networks;
        ushort pipe = net.Catalog.AddKind(new NetworkKindDef("pipe", "water") { VolumePerCell = 40 });
        net.AddSegment(new(0, 1, 0), pipe);
        net.AddNode(new NetworkNodeDef("source", 3, NetworkPortDef.Out("water", 1)), new(0, 1, 0));
        PlantTests.Steps(sim, 20);
        Assert.Equal(NetworkSim.SaveVersion, BitConverter.ToInt32(Bytes(net)));
        Assert.Equal(-1, PlaceOfSecondBlock(Unpacked(Saved(w))));
        Assert.NotNull(net.Catalog.PhysicalAdded); // no system of its own either
    }

    [Fact]
    public void AnOldSaveTakesOnTemperatureWhenItsKindsGetASubstance()
    {
        var old = new NetworkSim();
        old.Catalog.AddKind(new NetworkKindDef("water_pipe", "water") { VolumePerCell = 40 });
        old.Catalog.AddKind(new NetworkKindDef("steam_pipe", "steam") { VolumePerCell = 40 });
        old.AddSegment(new(0, 0, 0), 0);
        old.AddSegment(new(5, 0, 0), 1);
        old.Put(new(0, 0, 0), 0, "water", 30);
        old.Put(new(5, 0, 0), 1, "steam", 16);
        var catalog = new NetworkCatalog();
        PlantKit.AddTo(catalog);
        var net = Read(Bytes(old), catalog);
        var water = net.StateAt(new(0, 0, 0), catalog.KindId("water_pipe"));
        var steam = net.StateAt(new(5, 0, 0), catalog.KindId("steam_pipe"));
        Assert.Equal((30L, 16L), (water.Liquid, steam.Gas + steam.Liquid * 8));
        Assert.True(water.Celsius > 0 && steam.Celsius > 50);
        var b = net.HeatBooks;
        Assert.Equal(b.Held, b.Fired + b.Brought - b.Worked - b.ToRooms - b.Vented);
        // And back again: a game that takes the substance away keeps the amounts.
        var plain = new NetworkCatalog();
        plain.AddKind(new NetworkKindDef("water_pipe", "water") { VolumePerCell = 40 });
        plain.AddKind(new NetworkKindDef("steam_pipe", "steam") { VolumePerCell = 40 });
        Assert.Equal(30, Read(Bytes(net), plain).Held("water"));
        // Without the kinds they are spilled, as the amounts they were, and the heat with them.
        var none = Read(Bytes(net), new NetworkCatalog());
        Assert.Equal((2, 30L, 0L), (none.SegmentsDroppedOnRead, none.Ledger("water").Spilled, none.HeatBooks.Held));
        b = none.HeatBooks;
        Assert.Equal(b.Held, b.Fired + b.Brought - b.Worked - b.ToRooms - b.Vented);
    }

    [Fact]
    public void DamagedBlocksAreRefusedBeforeAnythingChanges()
    {
        var sim = PlantTests.Build();
        PlantTests.Steps(sim, 60);
        sim.Networks.Damage(new(4, 2, 0), sim.Networks.Catalog.KindId("steam_pipe"), 300);
        var good = Bytes(sim.Networks);
        var catalog = new NetworkCatalog();
        PlantTests.Define(catalog);
        var target = Read(good, catalog);
        var before = Bytes(target);
        Assert.Equal(good, before);
        var random = new Random(5);
        for (int i = 0; i < 400; i++)
        {
            byte[] bad = i % 4 == 0 ? good[..random.Next(good.Length)] : (byte[])good.Clone();
            for (int k = i % 4; k > 0; k--) bad[random.Next(bad.Length)] = (byte)random.Next(256);
            try { target.Read(new BinaryReader(new MemoryStream(bad))); }
            catch (InvalidDataException)
            {
                Assert.Equal(before, Bytes(target));
                continue;
            }
            // What is taken in works: it steps and can be saved.
            for (int s = 0; s < 3; s++) target.Step();
            Read(Bytes(target), catalog);
            target.Read(new BinaryReader(new MemoryStream(good)));
        }
    }

    [Fact]
    public void ADamagedSecondBlockFailsTheLoadOfTheWorldWithOrWithoutNetworksInUse()
    {
        var sim = PlantTests.Build();
        PlantTests.Steps(sim, 20);
        var file = Unpacked(Saved(sim.World));
        int at = PlaceOfSecondBlock(file);
        Assert.True(at > 0);
        int refused = 0;
        for (int i = 0; i < 60; i++)
        {
            var bad = (byte[])file.Clone();
            for (int k = 0; k < 8; k++) bad[at + NetworkSim.MoreStateKey.Length + 8 + 40 + i * 5 + k] = 0xff;
            var w = new World(PlantTests.Materials());
            var fresh = new Simulation(w);
            if (i % 2 == 0) PlantTests.Define(fresh.Networks.Catalog);
            var before = Saved(w);
            try { WorldSerializer.LoadInto(w, new MemoryStream(Packed(bad))); }
            catch (InvalidDataException) { refused++; Assert.Equal(before, Saved(w)); }
        }
        Assert.InRange(refused, 40, 60);
    }

    /// <summary>Anything anybody can do, in any order; a second plant, that is saved and loaded again and again, stays the same to the last byte, and the books of mass and heat stay right.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void RandomPlayWithSavesInBetweenKeepsBothPlantsAlikeAndTheBooksRight(int seed)
    {
        var random = new Random(seed);
        var catalog = new NetworkCatalog();
        PlantTests.Define(catalog);
        catalog.AddNode(new NetworkNodeDef("fire", 1, NetworkPortDef.Out("heat", 300)));
        catalog.AddNode(new NetworkNodeDef("water source", 6, NetworkPortDef.Out("water", 1) with { UpTo = 600 }));
        catalog.AddNode(new NetworkNodeDef("steam sink", 10, NetworkPortDef.In("steam", 1) with { From = 50 }));
        var a = new NetworkSim(catalog: catalog);
        var b = a;
        b = Read(Bytes(a), catalog);
        var defs = catalog.Nodes.OrderBy(d => d.Name, StringComparer.Ordinal).ToArray();
        long putMass = 0;
        for (int step = 0; step < 700; step++)
        {
            int what = random.Next(12), index = random.Next(1000), value = random.Next(1100);
            var cell = new Int3(random.Next(6), random.Next(2), random.Next(2));
            ushort kind = (ushort)random.Next(catalog.Kinds.Count);
            int put = 0;
            foreach (var net in new[] { a, b })
            {
                var node = net.Nodes.Count > 0 ? net.Nodes[index % net.Nodes.Count] : null;
                switch (what)
                {
                    case 0 or 1 or 2: net.AddSegment(cell, kind); break;
                    case 3: net.RemoveSegment(cell, kind); break;
                    case 4: net.DestroySegment(cell, kind); break;
                    case 5 or 6: if (net.Nodes.Count < 25) net.AddNode(defs[index % defs.Length], cell).Name = "n" + index; break;
                    case 7: if (node != null) net.RemoveNode(node); break;
                    case 8: if (node != null) node.Opening = value; break;
                    case 9: put = net.Put(cell, kind, index % 2 == 0 ? "water" : "steam", value / 4, index % 200); put *= index % 2 == 0 ? 8 : 1; break;
                    case 10: net.Damage(cell, kind, value); break;
                    case 11:
                        if (net.FindGauge("g" + index % 5) is { } gauge)
                        {
                            if (value < 300) net.RemoveGauge(gauge);
                            else if (node != null) net.AddControl(gauge, node, value, index % 3 * 50, index % 2 == 0);
                        }
                        else net.AddGauge("g" + index % 5, (NetworkQuantity)(value % 7), cell, kind, new NetworkMark(value));
                        break;
                }
                net.Step();
            }
            putMass += put;
            Assert.Equal(Bytes(a), Bytes(b));
            if (random.Next(6) == 0) b = Read(Bytes(b), catalog);
            var books = a.HeatBooks;
            Assert.Equal(books.Held, books.Fired + books.Brought - books.Worked - books.ToRooms - books.Vented);
            Assert.All(a.Networks, n => Assert.True(n.Content >= 0));
        }
        Assert.True(a.Tick == 700 && putMass > 0);
    }

    [Fact]
    public void MassIsNeitherMadeNorLost()
    {
        // The random plant above has machines that make and use water; here only what is put in, moved, leaked and spilled.
        var random = new Random(11);
        var catalog = new NetworkCatalog();
        PlantTests.Define(catalog);
        catalog.AddNode(new NetworkNodeDef("fire", 1, NetworkPortDef.Out("heat", 300)));
        var net = new NetworkSim(catalog: catalog);
        string[] machines = { "fire", "steam_valve", "water_valve", "safety_valve", "condenser", "hand_pump", "steam_trap", "whistle", "cooling_tower" };
        ushort[] kinds = { catalog.KindId("boiler"), catalog.KindId("steam_pipe"), catalog.KindId("water_pipe"), catalog.KindId("tank") };
        long put = 0;
        for (int step = 0; step < 1500; step++)
        {
            var cell = new Int3(random.Next(7), random.Next(2), 0);
            ushort kind = kinds[random.Next(kinds.Length)];
            switch (random.Next(8))
            {
                case < 3: net.AddSegment(cell, kind); break;
                case 3: net.DestroySegment(cell, kind); break;
                case 4: if (net.Nodes.Count < 30 && catalog.TryNode(machines[random.Next(machines.Length)], out var def)) net.AddNode(def!, cell); break;
                case 5: if (net.Nodes.Count > 10) net.RemoveNode(net.Nodes[random.Next(net.Nodes.Count)]); break;
                default: put += 8 * net.Put(cell, kind, "water", random.Next(80)); break;
            }
            net.Step();
            var (w, s) = (net.Ledger("water"), net.Ledger("steam"));
            long emitted = w.Emitted * 8 + s.Emitted;
            Assert.Equal(put, PlantTests.Water(net) + (w.Leaked + w.Spilled) * 8 + s.Leaked + s.Spilled + emitted);
        }
        Assert.True(net.Ledger("steam").Leaked > 0 && net.Ledger("water").Leaked > 0);
    }

    [Theory]
    [InlineData("gas")]
    [InlineData("p")]
    public void NewsOfAKindWithAShortNameIsRead(string name)
    {
        Simulation Game()
        {
            var game = new Simulation(new World(PlantTests.Materials()));
            game.Networks.Catalog.AddKind(new NetworkKindDef(name, "power") { StandsBlast = 100 });
            return game;
        }
        var sim = Game();
        for (int x = 0; x < 3; x++) sim.Networks.AddSegment(new(x, 1, 0), 0);
        sim.Structure.Explode(new(1, 1, 0), 3, 900);
        var other = Game();
        WorldSerializer.LoadInto(other.World, new MemoryStream(Saved(sim.World))); // with the news still waiting
        int told = 0, heard = 0;
        sim.Networks.Alarm += _ => told++;
        other.Networks.Alarm += _ => heard++;
        PlantTests.Steps(sim, 1);
        PlantTests.Steps(other, 1);
        Assert.Equal(3, told);
        Assert.Equal(told, heard);
    }

    /// <summary>What can be asked is there before the first step after a load, whatever is asked first, and asking changes nothing.</summary>
    [Fact]
    public void QuestionsRightAfterALoadHaveTheirAnswers()
    {
        var sim = PlantTests.Build();
        PlantTests.Steps(sim, 430);
        sim.Step();
        ushort pipe = sim.Networks.Catalog.KindId("steam_pipe"), boiler = sim.Networks.Catalog.KindId("boiler");
        sim.Networks.Damage(new(4, 2, 0), pipe, 300);
        var file = Saved(sim.World);
        Assert.True(sim.GaugeReading("boiler") > 200);
        var questions = new Func<Simulation, object?>[]
        {
            s => s.GaugeReading("boiler"), s => s.Networks.StateAt(new(0, 2, 0), boiler), s => s.Networks.WearOf(new(4, 2, 0), pipe),
            s => s.Networks.FindNode("main")!.Opening, s => s.Networks.NodeById(0)!.Name, s => s.Networks.FindGauge("glass")!.Value,
            s => s.Networks.Gauges.Count, s => s.Networks.Controls.Count, s => s.Networks.Nodes.Count, s => s.Networks.SegmentCount,
            s => s.Networks.NetworkCount, s => s.Networks.Segments.Count(), s => s.Networks.Networks.Count(), s => s.Networks.SegmentsOf(0).Count(),
            s => s.Networks.NetworkAt(new(0, 2, 0), boiler), s => s.Networks.TryGetSegment(new(0, 2, 0), boiler, out var found) ? found : null,
            s => s.Networks.TryGetNetwork(0, out var stats) ? stats.Content : -1, s => s.Networks.HeatBooks, s => s.Networks.Tick,
            s => s.Networks.Held("water"), s => s.Networks.Ledger("water"), s => s.Networks.LeakCount,
        };
        foreach (var ask in questions)
        {
            var other = Loaded(file);
            Assert.Equal(ask(sim), ask(other));
            Assert.False(other.Networks.HasPendingState);
            Assert.Equal(file, Saved(other.World));
        }
        // Asked before the catalog has everything, it waits; only the gauges answer.
        var early = new Simulation(new World(PlantTests.Materials()));
        PlantKit.AddTo(early.Networks.Catalog); // all but the lamps
        WorldSerializer.LoadInto(early.World, new MemoryStream(file));
        Assert.Equal(0, early.Networks.SegmentCount);
        Assert.Equal(sim.GaugeReading("boiler"), early.GaugeReading("boiler"));
        Assert.Equal(file, Saved(early.World));
        PlantTests.Define(early.Networks.Catalog);
        Assert.Equal(sim.Networks.SegmentCount, early.Networks.SegmentCount);
        Assert.Equal(file, Saved(early.World));
    }

    /// <summary>The alarm of a burst and the end of the segment are two news: who saves or throws at the first keeps nobody from the second.</summary>
    [Fact]
    public void WhoSavesOrThrowsAtABurstKeepsNobodyFromHearing()
    {
        var sim = PlantTests.Build();
        ushort pipe = sim.Networks.Catalog.KindId("steam_pipe");
        byte[]? file = null;
        int alarms = 0;
        var gone = new List<NetworkSegment>();
        sim.Networks.Alarm += _ =>
        {
            file ??= Saved(sim.World);
            throw new InvalidOperationException("mine");
        };
        sim.Networks.Alarm += _ => alarms++;
        sim.Networks.SegmentDestroyed += _ => throw new InvalidOperationException("mine too");
        sim.Networks.SegmentDestroyed += gone.Add;
        Assert.Throws<AggregateException>(() => sim.Networks.Damage(new(4, 2, 0), pipe, 1000));
        Assert.Equal((1, new Int3(4, 2, 0)), (alarms, Assert.Single(gone).Cell));

        var other = Loaded(file!);
        var later = new List<NetworkSegment>();
        int again = 0;
        other.Networks.Alarm += _ => again++;
        other.Networks.SegmentDestroyed += later.Add;
        PlantTests.Steps(other, 2);
        Assert.Equal(gone, later);
        Assert.Equal(0, again);
    }

    [Theory]
    [InlineData(false)] // loaded into a game that has not used networks yet
    [InlineData(true)]  // or into a bare world, and a game begun on that
    public void TwoBlocksThatContradictEachOtherAreFoundAlsoWhereNobodyUsesNetworks(bool bare)
    {
        var sim = PlantTests.Build();
        PlantTests.Steps(sim, 10);
        sim.Networks.Damage(new(4, 2, 0), sim.Networks.Catalog.KindId("steam_pipe"), 300);
        var raw = Unpacked(Saved(sim.World));
        int wear = -1;
        for (int i = PlaceOfSecondBlock(raw); wear < 0; i++)
            if (BitConverter.ToInt32(raw, i) == 1 && BitConverter.ToUInt16(raw, i + 8) == 300) wear = i + 4;
        BitConverter.GetBytes(99_999).CopyTo(raw, wear); // wear of a segment that is not there
        var file = Packed(raw);
        var w = new World(PlantTests.Materials());
        if (!bare)
        {
            var game = new Simulation(w);
            Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(w, new MemoryStream(file)));
            Assert.Equal(0, game.Networks.SegmentCount);
            return;
        }
        WorldSerializer.LoadInto(w, new MemoryStream(file));
        var late = new Simulation(w);
        for (int i = 0; i < 2; i++) Assert.Throws<InvalidDataException>(() => late.Networks); // every time, not empty networks the second
        Assert.True(PlaceOfSecondBlock(Unpacked(Saved(w))) > 0); // and what was in the file is still in the next
    }

    /// <summary>Damage that looks like a lot of heat never keeps the game that took it in from reading its own save.</summary>
    [Fact]
    public void HeatBeyondAllMeasureDoesNotSpoilTheNextSave()
    {
        var sim = PlantTests.Build();
        PlantTests.Steps(sim, 10);
        var good = Bytes(sim.Networks);
        long books = sim.Networks.HeatBooks.Brought;
        int at = Enumerable.Range(0, good.Length - 8).First(i => BitConverter.ToInt64(good, i) == books) - 8; // five books, brought is the second
        int nets = BitConverter.ToInt32(good, at + 40);
        Assert.True(nets > 1);
        // Every network almost at the limit of what is read, and the books beyond it.
        for (int n = 0; n < nets; n++) BitConverter.GetBytes((1L << 60) - 1).CopyTo(good, at + 44 + 14 * n + 4);
        BitConverter.GetBytes(1L << 61).CopyTo(good, at + 8);
        NetworkCatalog Catalog()
        {
            var catalog = new NetworkCatalog();
            PlantTests.Define(catalog);
            return catalog;
        }
        var net = Read(good, Catalog());
        for (int s = 0; s < 50; s++) net.Step();
        var saved = Bytes(net);
        Assert.Equal(saved, Bytes(Read(saved, Catalog())));
    }

    [Fact]
    public void AnEnormousNetworkKeepsItsHeat()
    {
        NetworkCatalog Catalog()
        {
            var catalog = new NetworkCatalog();
            PlantTests.Define(catalog);
            catalog.AddKind(PlantKit.Boiler with { Name = "sea", VolumePerCell = 1_000_000, Shell = 1_000_000, Stands = 0, StandsHeat = 0 });
            return catalog;
        }
        var net = new NetworkSim(catalog: Catalog());
        ushort sea = net.Catalog.KindId("sea");
        for (int x = 0; x < 3000; x++) net.AddSegment(new(x, 0, 0), sea);
        for (int i = 0; i < 20; i++) net.Put(default, sea, "steam", 2_000_000_000, 1000, beyond: true);
        net.Step();
        Assert.True(net.HeatBooks.Held > 1L << 50, $"{net.HeatBooks.Held}");
        var again = Read(Bytes(net), Catalog());
        Assert.Equal(net.HeatBooks, again.HeatBooks);
        Assert.Equal(Bytes(net), Bytes(again));
    }

    /// <summary>From before water and steam had heat: pipes were full to the brim, and machines had some in their buffers.</summary>
    [Fact]
    public void AnOldSaveNeitherBurstsItsPipesNorFreezesItsBuffers()
    {
        NetworkNodeDef spring = new("spring", 40, NetworkPortDef.Out("water", 1)), maker = new("maker", 1, NetworkPortDef.In("coal", 1), NetworkPortDef.Out("steam", 80));
        var old = new NetworkSim();
        old.Catalog.AddKind(new NetworkKindDef("water_pipe", "water") { VolumePerCell = 40 });
        for (int x = 0; x < 10; x++) old.AddSegment(new(x, 0, 0), 0);
        old.AddNode(spring, new(0, 0, 0));
        old.AddNode(maker, new(0, 5, 0)).Add(1, 80);
        for (int i = 0; i < 100; i++) old.Step();
        long held = old.Held("water");
        Assert.True(held >= 400);

        var catalog = new NetworkCatalog();
        PlantKit.AddTo(catalog);
        catalog.AddNode(spring);
        catalog.AddNode(maker);
        var net = Read(Bytes(old), catalog);
        ushort water = catalog.KindId("water_pipe"), steam = catalog.KindId("steam_pipe");
        Assert.Equal(held, net.Held("water") + net.Ledger("water").Spilled);
        Assert.InRange(net.StateAt(new(0, 0, 0), water).Pressure, 500, 599);
        net.AddSegment(new(0, 5, 0), steam);
        var alarms = new List<NetworkAlarm>();
        net.Alarm += alarms.Add;
        for (int i = 0; i < 300; i++) net.Step(); // the spring goes on pushing
        Assert.Empty(alarms);
        Assert.Equal(11, net.SegmentCount);
        var state = net.StateAt(new(0, 5, 0), steam);
        Assert.True(state.Gas > 0 && state.Celsius > 100, $"{state}");
        var b = net.HeatBooks;
        Assert.Equal(b.Held, b.Fired + b.Brought - b.Worked - b.ToRooms - b.Vented);
    }
}
