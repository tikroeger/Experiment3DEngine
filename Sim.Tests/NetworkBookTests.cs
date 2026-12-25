using System.IO.Compression;
using Sim;
using Sim.Levels;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>Customers (loads), what they wanted and got (meters), and where the heat of each machine went (books).</summary>
public class NetworkBookTests(ITestOutputHelper output)
{
    private static NetworkNodeDef Street(int from = 0, int full = 0) => NetworkNodeDef.Load("street", PlantKit.Power, 100, from, full);

    /// <summary>A source of so much power a step, and customers on its wire.</summary>
    private static (NetworkSim Net, NetworkNode Source, NetworkNode[] Loads) Wired(int gives, int customers)
    {
        var net = new NetworkSim();
        PlantKit.AddTo(net.Catalog);
        ushort wire = net.Catalog.KindId("wire");
        for (int x = 0; x <= customers; x++) net.AddSegment(new(x, 0, 0), wire);
        var source = net.AddNode(new NetworkNodeDef("source", gives, NetworkPortDef.Out(PlantKit.Power, 1)), new(0, 0, 0));
        var street = net.Catalog.AddNode(Street());
        return (net, source, Enumerable.Range(1, customers).Select(x => net.AddNode(street, new(x, 0, 0))).ToArray());
    }

    private static void Steps(NetworkSim net, int n) { for (int i = 0; i < n; i++) net.Step(); }

    [Fact]
    public void AMeterCountsWhatWasWantedAndWhatCame()
    {
        var (net, _, loads) = Wired(60, 1);
        var load = loads[0];
        load.Throttle = 40;
        var meter = net.Meter(load);
        Assert.Same(meter, net.Meter(load));
        Steps(net, 3); // the source has something ready from its second step on
        (long wanted, long delivered) = (meter.Wanted, meter.Delivered);
        Steps(net, 10);
        Assert.Equal((400, 400, 40, 40, 1000), (meter.Wanted - wanted, meter.Delivered - delivered, meter.Asks, meter.Gets, meter.Served));

        // More is asked for than there is: seen in the same step, however long it went well before.
        load.Throttle = 100;
        long shortSteps = meter.ShortSteps;
        net.Step();
        Assert.Equal((100, true, true), (meter.Asks, meter.Gets is 58 or 59 or 60, meter.Served < 610));
        Assert.Equal(shortSteps + 1, meter.ShortSteps);
        Assert.Equal(meter.Served, meter.Reading, 10d);

        // Turned down it asks for less at once; switched off for nothing, and that is no shortage.
        load.Throttle = 5;
        net.Step();
        Assert.Equal((5, 5), (meter.Asks, meter.Gets));
        load.Enabled = false;
        (wanted, delivered, long steps) = (meter.Wanted, meter.Delivered, meter.Steps);
        Steps(net, 20);
        Assert.Equal((wanted, delivered, steps, 1000), (meter.Wanted, meter.Delivered, meter.Steps, meter.Served));
    }

    [Fact]
    public void WhoComesFirstIsServedFirst()
    {
        var (net, _, loads) = Wired(60, 3);
        foreach (var l in loads) l.Throttle = 40;
        net.SetPriority(loads[2], 2);
        var meters = loads.Select(l => net.Meter(l)).ToArray();
        Steps(net, 20);
        Assert.Equal(40, meters[2].Gets);
        Assert.InRange(meters[0].Gets, 8, 11); // what is left, shared
        Assert.InRange(meters[1].Gets, 8, 11);
    }

    /// <summary>What comes at the wrong speed is delivered, and does not count as good.</summary>
    [Fact]
    public void GoodIsWhatCameWithTheRightReading()
    {
        var net = new NetworkSim();
        PlantKit.AddTo(net.Catalog);
        ushort shaft = net.Catalog.KindId("shaft");
        for (int x = 0; x < 3; x++) net.AddSegment(new(x, 0, 0), shaft);
        var motor = net.AddNode(new NetworkNodeDef("motor", 1, NetworkPortDef.Out(PlantKit.Rotation, 30) with { UpTo = 300 }), new(0, 0, 0));
        var looms = net.AddNode(NetworkNodeDef.Load("looms", PlantKit.Rotation, 100, from: 100), new(2, 0, 0));
        looms.Throttle = 5;
        var meter = net.Meter(looms);
        (meter.GoodFrom, meter.GoodTo) = (250, 320);
        Steps(net, 100);
        Assert.True(meter.IsGood && meter.Reading is > 280 and <= 300, $"{meter.Reading}");
        long good = meter.Good, delivered = meter.Delivered;
        Assert.InRange(good, 5 * 80, delivered - 1); // not while it came up to speed
        Steps(net, 10);
        Assert.Equal((good + 50, delivered + 50), (meter.Good, meter.Delivered));
        motor.Enabled = false;
        Steps(net, 200);
        Assert.False(meter.IsGood);
        Assert.True(meter.Good < meter.Delivered - 5);
    }

    [Fact]
    public void WhatAMachineCouldDoBesidesWhatItDoes()
    {
        var sim = PlantTests.Build();
        var net = sim.Networks;
        var (engine, main, lamps) = (net.FindNode("engine")!, net.FindNode("main")!, net.FindNode("lamps")!);
        Assert.Equal(0, net.CouldRun(engine)); // no steam yet
        PlantTests.Steps(sim, 430);
        Assert.Equal(0, net.CouldRun(engine)); // the valve is shut
        main.Opening = 1000;
        lamps.Throttle = 1;
        PlantTests.Steps(sim, 300);
        Assert.InRange(net.CouldRun(engine), 700, 1000); // steam in plenty ...
        long before = engine.TotalCycles;
        PlantTests.Steps(sim, 100);
        Assert.True(engine.TotalCycles - before < 250, $"{engine.TotalCycles - before}"); // ... and little asked of it
        Assert.Equal(1000, net.CouldRun(net.FindNode("fire")!));
        sim.World.SetFill(new(0, 1, 0), 0, 0);
        PlantTests.Steps(sim, 300);
        Assert.Equal(0, net.CouldRun(net.FindNode("fire")!));
    }

    /// <summary>Every unit of heat that went is in one book: of a machine, of a pipe, or it has leaked.</summary>
    [Fact]
    public void TheBooksOfTheMachinesAddUpToThoseOfTheWhole()
    {
        var sim = PlantTests.Build();
        var net = sim.Networks;
        net.KeepsBooks = true;
        var start = net.HeatBooks;
        PlantTests.Steps(sim, 430);
        net.FindNode("main")!.Opening = 1000;
        PlantTests.Steps(sim, 900);
        var whole = net.HeatBooks;
        var each = net.BookedMachines.Select(name => (name, book: net.BookOf(name))).ToArray();
        long unit = 8 * World.TemperatureScale, rooms = Enumerable.Range(0, net.Catalog.Kinds.Count).Sum(k => net.RoomHeat((ushort)k));
        foreach (var (name, book) in each) output.WriteLine($"{name}: {book}");
        output.WriteLine($"rooms {rooms} whole {whole} fired {(whole.Fired - start.Fired) / unit}");
        void Close(long one, long other) => Assert.InRange(one - other / unit, -20, 20); // each book is cut to whole units
        Close(each.Sum(e => e.book.Fired), whole.Fired - start.Fired);
        Close(each.Sum(e => e.book.Worked), whole.Worked - start.Worked);
        // A tower under the open sky lets it go, one under a roof warms the room; both are away. Nothing leaks here.
        Close(each.Sum(e => e.book.Away) + rooms, whole.Vented + whole.ToRooms - start.Vented - start.ToRooms);
        Assert.True(net.BookOf("engine").Worked > 1000 && net.BookOf("cooling_tower").Away > 1000 && net.BookOf("condenser").Passed > 1000 && net.BookOf("generator") == default);
        net.BookOf("firebox", out long cycles);
        Assert.Equal(net.FindNode("fire")!.TotalCycles, cycles);
        Assert.Equal(4000, net.BookOf("firebox").Fired / (2.0 * cycles), 200d); // of each unit of coal
    }

    [Fact]
    public void AMachineThatIsGoneLeavesItsBook()
    {
        var sim = PlantTests.Build();
        var net = sim.Networks;
        net.KeepsBooks = true;
        PlantTests.Steps(sim, 300);
        var fire = net.FindNode("fire")!;
        var meter = net.Meter(fire, 1);
        long fired = net.BookOf("firebox", out long cycles).Fired;
        Assert.True(fired > 0 && fired == net.BookOf(fire).Fired);
        net.RemoveNode(fire);
        Assert.Equal((fired, 0), (net.BookOf("firebox", out long after).Fired, net.Meters.Count));
        Assert.Equal(cycles, after);
        net.KeepsBooks = false;
        Assert.Equal(default, net.BookOf("firebox"));
        Assert.Equal(0, meter.Steps);
    }

    /// <summary>In the middle of work the rest goes the same way after a load, meters and books included.</summary>
    [Fact]
    public void ALoadGoesOnCounting()
    {
        var sim = PlantTests.Build();
        Prepare(sim);
        PlantTests.Steps(sim, 430);
        sim.Networks.FindNode("main")!.Opening = 1000;
        PlantTests.Steps(sim, 137);
        sim.Networks.RemoveNode(sim.Networks.FindNode("tower")!);
        var again = Loaded(Saved(sim));
        Assert.Equal(Saved(sim), Saved(again)); // before anybody has asked
        PlantTests.Steps(sim, 200);
        PlantTests.Steps(again, 200);
        var (a, b) = (sim.Networks.Meters, again.Networks.Meters);
        Assert.Equal(2, b.Count);
        Assert.Equal(a.Select(Show), b.Select(Show));
        Assert.Equal(sim.Networks.BookedMachines.Select(n => sim.Networks.BookOf(n)), again.Networks.BookedMachines.Select(n => again.Networks.BookOf(n)));
        Assert.Equal(Saved(sim), Saved(again));

        static string Show(NetworkMeter m) => $"{m.Node.Id} {m.Port} {m.GoodFrom} {m.GoodTo} {m.Wanted} {m.Delivered} {m.Good} {m.Steps} {m.ShortSteps} {m.Asks} {m.Gets} {m.Reading}";
    }

    private static void Prepare(Simulation sim)
    {
        var net = sim.Networks;
        net.KeepsBooks = true;
        net.Meter(net.FindNode("lamps")!).GoodFrom = 900;
        net.Meter(net.FindNode("engine")!, 1);
    }

    [Fact]
    public void WhoAsksForNoneOfItHasTheSameSaveAsEver()
    {
        var sim = PlantTests.Build();
        PlantTests.Steps(sim, 50);
        Assert.DoesNotContain(NetworkSim.BooksKey, sim.World.CollectState().Select(b => b.Key));
        var meter = sim.Networks.Meter(sim.Networks.FindNode("lamps")!);
        Assert.Contains(NetworkSim.BooksKey, sim.World.CollectState().Select(b => b.Key));
        sim.Networks.RemoveMeter(meter);
        Assert.DoesNotContain(NetworkSim.BooksKey, sim.World.CollectState().Select(b => b.Key));
    }

    /// <summary>Whatever byte of the block is wrong, either the load is refused and the world is as it was, or what was read can be saved and played.</summary>
    [Fact]
    public void ADamagedBlockIsRefusedBeforeAnythingChanges()
    {
        var sim = PlantTests.Build();
        Prepare(sim);
        PlantTests.Steps(sim, 300);
        sim.Networks.RemoveNode(sim.Networks.FindNode("tower")!);
        byte[] raw = Unpacked(Saved(sim));
        int at = System.Text.Encoding.Latin1.GetString(raw).IndexOf(NetworkSim.BooksKey, StringComparison.Ordinal);
        int length = sim.World.CollectState().Single(b => b.Key == NetworkSim.BooksKey).Bytes.Length;
        var other = PlantTests.Build();
        PlantTests.Steps(other, 20);
        byte[] was = Saved(other);
        var random = new Random(5);
        int refused = 0;
        for (int n = 0; n < 150; n++)
        {
            byte[] bad = (byte[])raw.Clone();
            bad[at + NetworkSim.BooksKey.Length + random.Next(length + 8)] ^= (byte)(1 << random.Next(8));
            try { WorldSerializer.LoadInto(other.World, new MemoryStream(Packed(bad))); }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException)
            {
                refused++;
                Assert.Equal(was, Saved(other));
                continue;
            }
            other.Networks.LoadPendingState();
            Assert.Null(other.Networks.LoadProblem);
            PlantTests.Steps(other, 2);
            was = Saved(other);
        }
        output.WriteLine($"{refused} refused");
        Assert.InRange(refused, 20, 149);
    }

    private static byte[] Saved(Simulation sim)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(sim.World, ms);
        return ms.ToArray();
    }

    private static Simulation Loaded(byte[] file)
    {
        var w = new World(PlantTests.Materials());
        var sim = new Simulation(w);
        WorldSerializer.LoadInto(w, new MemoryStream(file));
        PlantTests.Define(sim.Networks.Catalog);
        return sim;
    }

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

    /// <summary>The boiler goes up in the very step in which the meters of the customers on it are read.</summary>
    [Fact]
    public void ACustomerOnABoilerThatBurstsIsNotChargedAndEverythingGoesOn()
    {
        var site = PlantSite.Finished();
        var net = site.Sim.Networks;
        net.KeepsBooks = true;
        var load = NetworkNodeDef.Load("copper", PlantKit.Steam, 20);
        var meters = new List<NetworkMeter>();
        foreach (var cell in new Int3[] { new(10, 2, 18), new(11, 2, 18), new(10, 2, 19), new(11, 2, 19) })
        {
            var node = net.AddNode(load, cell);
            node.Throttle = 1;
            meters.Add(net.Meter(node));
        }
        site.Run(5);
        foreach (var node in net.Nodes.ToArray())
            if (node.Def.Name.StartsWith("safety")) net.RemoveNode(node);
        site.Sim.Machines.Of(site.Named("main"))!.Node!.Opening = 0;
        foreach (var control in net.Controls.ToArray())
            if (control.Node.Name == "fire") { control.Enabled = false; control.Node.Opening = 1000; }
        bool burst = false;
        net.Alarm += a => burst |= a.What == NetworkAlarmKind.Burst;
        for (int i = 0; i < 200 && !burst; i++) site.Run(1);
        Assert.True(burst);
        site.Run(1);
        long delivered = meters.Sum(m => m.Delivered);
        using var file = new MemoryStream();
        site.Save(file);
        file.Position = 0;
        var again = PlantSite.Load(file);
        again.Sim.Networks.Catalog.AddNode(load);
        site.Run(5);
        again.Run(5);
        Assert.Contains(meters, m => m.Gets == 0);
        Assert.Equal(meters.Sum(m => m.Delivered), again.Sim.Networks.Meters.Sum(m => m.Delivered));
        using MemoryStream a1 = new(), b1 = new();
        site.Save(a1);
        again.Save(b1);
        Assert.Equal(a1.ToArray(), b1.ToArray());
        output.WriteLine($"{delivered} until it burst, {meters.Sum(m => m.Delivered)} later");
    }
}
