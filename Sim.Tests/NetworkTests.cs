using System.Diagnostics;
using Sim;
using Xunit.Abstractions;

namespace Sim.Tests;

public class NetworkTests
{
    private readonly ITestOutputHelper _out;

    public NetworkTests(ITestOutputHelper output) => _out = output;

    // ---- shared definitions: everything a game would put in a data file ----

    private static NetworkCatalog Catalog()
    {
        var c = new NetworkCatalog();
        c.AddMedium(new NetworkMediumDef("water") { Material = "water" });
        c.AddKind(new NetworkKindDef("water pipe", "water") { VolumePerCell = 20, LeakRate = 30 });
        c.AddKind(new NetworkKindDef("steam pipe", "steam") { VolumePerCell = 10, LossPerCell = 250, LeakRate = 10 });
        c.AddKind(new NetworkKindDef("flue", "heat"));
        c.AddKind(new NetworkKindDef("shaft", "rotation"));
        c.AddKind(new NetworkKindDef("wire", "electricity") { Embedded = true });
        c.AddKind(new NetworkKindDef("lossy wire", "electricity") { LossPerCell = 100, Embedded = true });
        c.AddKind(new NetworkKindDef("thin wire", "electricity") { Capacity = 5, Embedded = true });
        return c;
    }

    private static NetworkNodeDef Source(string medium, int perStep) => new($"{medium} source {perStep}", perStep, NetworkPortDef.Out(medium, 1));
    private static NetworkNodeDef Sink(string medium, int perStep, int priority = 0) =>
        new($"{medium} sink {perStep}/{priority}", perStep, NetworkPortDef.In(medium, 1)) { Priority = priority };

    private static void Line(NetworkSim net, ushort kind, Int3 from, Int3 step, int count, NetworkSides sides = NetworkSides.All)
    {
        for (int i = 0; i < count; i++)
            Assert.True(net.AddSegment(new Int3(from.X + step.X * i, from.Y + step.Y * i, from.Z + step.Z * i), kind, sides));
    }

    private static void Run(NetworkSim net, int steps)
    {
        for (int i = 0; i < steps; i++) net.Step();
    }

    private static byte[] Bytes(NetworkSim net)
    {
        var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        net.Write(w);
        w.Flush();
        return ms.ToArray();
    }

    private static long Total(World w, ushort mat, int minX = int.MinValue, int maxX = int.MaxValue)
    {
        long sum = 0;
        foreach (var (cc, chunk) in w.Chunks)
            for (int i = 0; i < Chunk.Volume; i++)
            {
                if (chunk.FillMat[i] != mat) continue;
                int x = (cc.X << Chunk.Bits) + (i & Chunk.Mask);
                if (x >= minX && x <= maxX) sum += chunk.FillAmt[i];
            }
        return sum;
    }

    /// <summary>Checks links and network membership against a search of the whole thing from scratch.</summary>
    private static void AssertConsistent(NetworkSim net)
    {
        var all = net.Segments.ToDictionary(s => (s.Cell, s.Kind));
        Int3[] dirs = { new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1) };
        var links = new Dictionary<(Int3, ushort), List<(Int3, ushort)>>();
        foreach (var s in all.Values)
        {
            NetworkSides expected = NetworkSides.None;
            var list = links[(s.Cell, s.Kind)] = new();
            for (int d = 0; d < 6; d++)
            {
                var side = (NetworkSides)(1 << d);
                var back = (NetworkSides)(1 << (d ^ 1));
                if (!all.TryGetValue((s.Cell + dirs[d], s.Kind), out var n)) continue;
                if (s.Closed || n.Closed || (s.Sides & side) == 0 || (n.Sides & back) == 0) continue;
                expected |= side;
                list.Add((n.Cell, n.Kind));
            }
            Assert.Equal(expected, s.Links);
        }

        var component = new Dictionary<(Int3, ushort), int>();
        int components = 0;
        foreach (var start in all.Keys.OrderBy(k => all[k].Id))
        {
            if (component.ContainsKey(start)) continue;
            var stack = new Stack<(Int3, ushort)>();
            stack.Push(start);
            component[start] = components;
            while (stack.Count > 0)
                foreach (var n in links[stack.Pop()])
                    if (component.TryAdd(n, components)) stack.Push(n);
            components++;
        }
        Assert.Equal(components, net.NetworkCount);
        var netOfComponent = new Dictionary<int, int>();
        foreach (var (key, comp) in component)
        {
            if (netOfComponent.TryGetValue(comp, out int id)) Assert.Equal(id, all[key].Network);
            else netOfComponent[comp] = all[key].Network;
        }
        Assert.Equal(components, netOfComponent.Values.Distinct().Count());

        foreach (var stats in net.Networks)
        {
            Assert.Equal(stats.Segments, net.SegmentsOf(stats.Id).Count());
            Assert.InRange(stats.Content, 0, stats.Volume);
        }
    }

    // ---- connectivity ----

    [Fact]
    public void SegmentsJoinMergeAndSplit()
    {
        var net = new NetworkSim(catalog: Catalog());
        ushort pipe = net.Catalog.KindId("water pipe");

        Line(net, pipe, new(0, 0, 0), new(1, 0, 0), 5);
        Assert.Equal(1, net.NetworkCount);
        Line(net, pipe, new(6, 0, 0), new(1, 0, 0), 4);
        Assert.Equal(2, net.NetworkCount);
        Assert.NotEqual(net.NetworkAt(new(0, 0, 0), pipe), net.NetworkAt(new(6, 0, 0), pipe));
        Assert.False(net.AddSegment(new(6, 0, 0), pipe)); // already there

        // The missing piece merges the two.
        Assert.True(net.AddSegment(new(5, 0, 0), pipe));
        Assert.Equal(1, net.NetworkCount);
        Assert.Equal(10, net.NetworkStatsAt(new(9, 0, 0), pipe).Segments);
        AssertConsistent(net);

        // Taking one out of the middle splits; taking the end off does not.
        Assert.True(net.RemoveSegment(new(3, 0, 0), pipe));
        Assert.Equal(2, net.NetworkCount);
        Assert.Equal(3, net.NetworkStatsAt(new(0, 0, 0), pipe).Segments);
        Assert.Equal(6, net.NetworkStatsAt(new(9, 0, 0), pipe).Segments);
        Assert.True(net.RemoveSegment(new(9, 0, 0), pipe));
        Assert.Equal(2, net.NetworkCount);
        Assert.False(net.RemoveSegment(new(9, 0, 0), pipe));
        Assert.Equal(-1, net.NetworkAt(new(9, 0, 0), pipe));
        AssertConsistent(net);

        // A junction: removing it leaves three pieces.
        Line(net, pipe, new(6, 0, 1), new(0, 0, 1), 3);
        Assert.Equal(2, net.NetworkCount);
        Assert.True(net.RemoveSegment(new(6, 0, 0), pipe));
        Assert.Equal(4, net.NetworkCount);
        AssertConsistent(net);
    }

    [Fact]
    public void ARingStaysOneNetworkWhenCutOnce()
    {
        var net = new NetworkSim(catalog: Catalog());
        ushort pipe = net.Catalog.KindId("water pipe");
        Line(net, pipe, new(0, 0, 0), new(1, 0, 0), 4);
        Line(net, pipe, new(0, 0, 3), new(1, 0, 0), 4);
        Line(net, pipe, new(0, 0, 1), new(0, 0, 1), 2);
        Line(net, pipe, new(3, 0, 1), new(0, 0, 1), 2);
        Assert.Equal(1, net.NetworkCount);

        net.RemoveSegment(new(1, 0, 0), pipe);
        Assert.Equal(1, net.NetworkCount);
        net.RemoveSegment(new(2, 0, 3), pipe);
        Assert.Equal(2, net.NetworkCount);
        AssertConsistent(net);
    }

    [Fact]
    public void PipesSideBySideDoNotJoinUnlessTheirSidesAllowIt()
    {
        var net = new NetworkSim(catalog: Catalog());
        ushort pipe = net.Catalog.KindId("water pipe"), steam = net.Catalog.KindId("steam pipe");

        Line(net, pipe, new(0, 0, 0), new(1, 0, 0), 6, NetworkSides.AlongX);
        Line(net, pipe, new(0, 0, 1), new(1, 0, 0), 6, NetworkSides.AlongX);
        Assert.Equal(2, net.NetworkCount);

        // Another kind in the very same cells is its own network.
        Line(net, steam, new(0, 0, 0), new(1, 0, 0), 6);
        Assert.Equal(3, net.NetworkCount);
        Assert.NotEqual(net.NetworkAt(new(0, 0, 0), pipe), net.NetworkAt(new(0, 0, 0), steam));

        // One side opened is not enough; both pieces have to face each other.
        net.SetSides(new(2, 0, 0), pipe, NetworkSides.AlongX | NetworkSides.ZPos);
        Assert.Equal(3, net.NetworkCount);
        net.SetSides(new(2, 0, 1), pipe, NetworkSides.AlongX | NetworkSides.ZNeg);
        Assert.Equal(2, net.NetworkCount);
        Assert.True(net.TryGetSegment(new(2, 0, 0), pipe, out var tee));
        Assert.Equal(NetworkSides.AlongX | NetworkSides.ZPos, tee.Links);

        // Closing the side again separates them.
        net.SetSides(new(2, 0, 0), pipe, NetworkSides.AlongX);
        Assert.Equal(3, net.NetworkCount);
        AssertConsistent(net);
    }

    [Fact]
    public void RandomEditsKeepNetworksEqualToAFullSearch()
    {
        var net = new NetworkSim(catalog: Catalog());
        ushort[] kinds = { net.Catalog.KindId("water pipe"), net.Catalog.KindId("wire") };
        var source = net.AddNode(Source("water", 50), new(0, 0, 0));
        var random = new Random(12345);
        for (int op = 0; op < 4000; op++)
        {
            var cell = new Int3(random.Next(7), random.Next(3), random.Next(7));
            ushort kind = kinds[random.Next(2)];
            switch (random.Next(10))
            {
                case < 5: net.AddSegment(cell, kind, (NetworkSides)random.Next(32, 64) | (NetworkSides)random.Next(64)); break;
                case < 7: net.RemoveSegment(cell, kind); break;
                case 7: net.DestroySegment(cell, kind); break;
                case 8: net.SetClosed(cell, kind, random.Next(2) == 0); break;
                default: net.SetSides(cell, kind, (NetworkSides)random.Next(64)); break;
            }
            if (op % 7 == 0) net.Step(); // puts content into the pipes, so splitting has something to share out
            if (op % 25 == 0) AssertConsistent(net);
        }
        AssertConsistent(net);

        // Nothing was created or lost on the way except what the ledger says.
        var ledger = net.Ledger("water");
        Assert.Equal(source.TotalCycles, net.Held("water") + ledger.Spilled + ledger.Leaked + ledger.Lost);
        Assert.True(ledger.Spilled > 0);
    }

    // ---- supply, demand, storage ----

    [Fact]
    public void SurplusChargesStorageAndStorageCoversAShortage()
    {
        var net = new NetworkSim(catalog: Catalog());
        ushort wire = net.Catalog.KindId("wire");
        Line(net, wire, new(0, 0, 0), new(1, 0, 0), 3);
        var source = net.AddNode(Source("electricity", 10), new(0, 0, 0));
        var battery = net.AddNode(new NetworkNodeDef("battery", 0, NetworkPortDef.Store("electricity", 100)), new(1, 0, 0));
        var lamp = net.AddNode(new NetworkNodeDef("lamp", 1, NetworkPortDef.In("electricity", 6)), new(2, 0, 0));

        Run(net, 5);
        var stats = net.NetworkStatsAt(new(0, 0, 0), wire);
        Assert.Equal(10, stats.Supplied);
        Assert.Equal(6, stats.Delivered);
        Assert.Equal(4, stats.Charged);
        Assert.Equal(10, stats.Flow);
        Assert.Equal(1000, stats.Satisfied);
        Assert.Equal(4, battery.Flow(0));
        Assert.Equal(-10, source.Flow(0));
        Assert.Equal(1, lamp.LastCycles);
        Assert.Equal(battery.Level(0) * 10, stats.Pressure); // the battery is the only place to hold anything

        for (int i = 0; i < 60; i++)
        {
            net.Step();
            Assert.Equal(source.TotalCycles, lamp.TotalCycles * 6 + net.Held("electricity"));
        }
        Assert.Equal(100, battery.Level(0));
        Assert.Equal(6, source.LastCycles); // nowhere to put more than the lamp uses
        Assert.Equal(1000, net.NetworkStatsAt(new(0, 0, 0), wire).Pressure);

        // Source off: the lamp burns on the battery, then goes dark.
        source.Enabled = false;
        int lit = 0;
        for (int i = 0; i < 40; i++)
        {
            net.Step();
            lit += lamp.LastCycles;
            Assert.Equal(source.TotalCycles, lamp.TotalCycles * 6 + net.Held("electricity"));
        }
        Assert.InRange(lit, 16, 18);
        Assert.Equal(0, lamp.LastCycles);
        Assert.Equal(0, battery.Level(0));
        Assert.Equal(0, net.NetworkStatsAt(new(0, 0, 0), wire).Pressure);
    }

    [Fact]
    public void PipesHoldContentAndShowItAsPressure()
    {
        var net = new NetworkSim(catalog: Catalog());
        ushort pipe = net.Catalog.KindId("water pipe");
        Line(net, pipe, new(0, 0, 0), new(1, 0, 0), 10); // holds 200
        var well = net.AddNode(Source("water", 15), new(0, 0, 0));
        var tap = net.AddNode(Sink("water", 10), new(9, 0, 0));

        Run(net, 20);
        var stats = net.NetworkStatsAt(new(0, 0, 0), pipe);
        Assert.InRange(stats.Pressure, 1, 999);
        Assert.Equal(stats.Content * 1000 / 200, stats.Pressure);

        Run(net, 60);
        stats = net.NetworkStatsAt(new(0, 0, 0), pipe);
        Assert.Equal(200, stats.Content);
        Assert.Equal(1000, stats.Pressure);
        Assert.Equal(10, well.LastCycles); // backed up to what the tap takes
        Assert.Equal(10, tap.LastCycles);
        Assert.Equal(well.TotalCycles, tap.TotalCycles + net.Held("water"));

        // The pipe keeps the tap running for a while after the well stops.
        well.Enabled = false;
        Run(net, 10);
        Assert.Equal(10, tap.LastCycles);
        Run(net, 30);
        Assert.Equal(0, tap.LastCycles);
        Assert.Equal(0, net.NetworkStatsAt(new(0, 0, 0), pipe).Content);
    }

    [Fact]
    public void ShortSupplyGoesByPriorityThenInProportion()
    {
        var net = new NetworkSim(catalog: Catalog());
        ushort wire = net.Catalog.KindId("wire");
        Line(net, wire, new(0, 0, 0), new(1, 0, 0), 4);
        net.AddNode(Source("electricity", 10), new(0, 0, 0));
        var important = net.AddNode(Sink("electricity", 8, priority: 5), new(1, 0, 0));
        var ordinary = net.AddNode(Sink("electricity", 8), new(2, 0, 0));

        Run(net, 10);
        Assert.Equal(8, important.Flow(0));
        Assert.Equal(2, ordinary.Flow(0));
        Assert.Equal(8, important.LastCycles);
        Assert.Equal(2, ordinary.LastCycles);
        var stats = net.NetworkStatsAt(new(0, 0, 0), wire);
        Assert.Equal(16, stats.Demand);
        Assert.Equal(625, stats.Satisfied);
        Assert.Equal(625, stats.Pressure);

        // Same priority: the same share each.
        net.SetPriority(ordinary, 5);
        Run(net, 10);
        Assert.Equal(5, important.Flow(0));
        Assert.Equal(5, ordinary.Flow(0));

        // Unequal demand, equal priority: in proportion, odd units to the earlier node.
        var small = net.AddNode(Sink("electricity", 4, priority: 5), new(3, 0, 0));
        Run(net, 10);
        Assert.Equal(4, important.Flow(0));
        Assert.Equal(4, ordinary.Flow(0));
        Assert.Equal(2, small.Flow(0));
        Assert.Equal(10, important.Flow(0) + ordinary.Flow(0) + small.Flow(0));
    }

    [Fact]
    public void AKindsCapacityLimitsTheFlow()
    {
        var net = new NetworkSim(catalog: Catalog());
        ushort thin = net.Catalog.KindId("thin wire");
        Line(net, thin, new(0, 0, 0), new(1, 0, 0), 2);
        var source = net.AddNode(Source("electricity", 10), new(0, 0, 0));
        var sink = net.AddNode(Sink("electricity", 8), new(1, 0, 0));
        Run(net, 10);
        Assert.Equal(5, sink.Flow(0));
        Assert.Equal(5, source.LastCycles);
        Assert.Equal(5, net.NetworkStatsAt(new(0, 0, 0), thin).Delivered);
    }

    [Fact]
    public void LossPerCellIsExactOverTime()
    {
        var net = new NetworkSim(catalog: Catalog());
        ushort wire = net.Catalog.KindId("lossy wire");
        Line(net, wire, new(0, 0, 0), new(1, 0, 0), 7); // 0.7 units per step
        var source = net.AddNode(Source("electricity", 10), new(0, 0, 0));
        var sink = net.AddNode(Sink("electricity", 5), new(6, 0, 0));
        Run(net, 1001);
        var ledger = net.Ledger("electricity");
        Assert.Equal(700, ledger.Lost);
        Assert.Equal(source.TotalCycles, sink.TotalCycles + net.Held("electricity") + ledger.Lost);
        Assert.Equal(5, sink.LastCycles);
    }

    // ---- valves ----

    [Fact]
    public void AClosedValveSplitsTheNetworkWithoutChangingTheSegments()
    {
        var net = new NetworkSim(catalog: Catalog());
        ushort pipe = net.Catalog.KindId("water pipe");
        Line(net, pipe, new(0, 0, 0), new(1, 0, 0), 7);
        var well = net.AddNode(Source("water", 10), new(0, 0, 0));
        var tap = net.AddNode(Sink("water", 10), new(6, 0, 0));
        Run(net, 30);
        Assert.Equal(10, tap.LastCycles);
        var before = net.Segments.Select(s => (s.Id, s.Cell, s.Kind, s.Sides)).ToList();

        var valve = new Int3(3, 0, 0);
        Assert.True(net.SetClosed(valve, pipe, true));
        Assert.Equal(3, net.NetworkCount); // upstream, the valve itself, downstream
        Assert.True(net.TryGetSegment(valve, pipe, out var seg));
        Assert.True(seg.Closed);
        Assert.Equal(NetworkSides.None, seg.Links);
        Assert.Equal(NetworkSides.All, seg.Sides);
        Assert.Equal(before, net.Segments.Select(s => (s.Id, s.Cell, s.Kind, s.Sides)).ToList());

        Run(net, 40);
        Assert.Equal(0, tap.LastCycles);
        Assert.Equal(0, well.LastCycles); // upstream is full
        Assert.Equal(1000, net.NetworkStatsAt(new(0, 0, 0), pipe).Pressure);
        Assert.Equal(0, net.NetworkStatsAt(new(6, 0, 0), pipe).Pressure);
        Assert.Equal(well.TotalCycles, tap.TotalCycles + net.Held("water"));

        Assert.True(net.SetClosed(valve, pipe, false));
        Assert.Equal(1, net.NetworkCount);
        Run(net, 10);
        Assert.Equal(10, tap.LastCycles);
        Assert.Equal(well.TotalCycles, tap.TotalCycles + net.Held("water"));
        Assert.Equal(0, net.Ledger("water").Spilled);
        AssertConsistent(net);
    }

    [Fact]
    public void ANodeSwitchedOffNeitherGivesNorTakes()
    {
        var net = new NetworkSim(catalog: Catalog());
        ushort wire = net.Catalog.KindId("wire");
        Line(net, wire, new(0, 0, 0), new(1, 0, 0), 2);
        net.AddNode(Source("electricity", 4), new(0, 0, 0));
        var lamp = net.AddNode(Sink("electricity", 4), new(1, 0, 0));
        Run(net, 5);
        Assert.Equal(1000, lamp.Satisfied);
        lamp.Enabled = false;
        Run(net, 5);
        Assert.Equal(0, lamp.LastCycles);
        Assert.Equal(0, lamp.Flow(0));
        Assert.Equal(0, net.NetworkStatsAt(new(0, 0, 0), wire).Demand);
        lamp.Enabled = true;
        lamp.Throttle = 2;
        Run(net, 5);
        Assert.Equal(2, lamp.LastCycles);
    }

    // ---- the cell world ----

    private static readonly NetworkNodeDef Pump = new("pump", 20,
        NetworkPortDef.Intake("water", 1),
        NetworkPortDef.Out("water", 1) with { Offset = new Int3(0, 2, 0) });

    private static readonly NetworkNodeDef Spout = new("spout", 20,
        NetworkPortDef.In("water", 1),
        NetworkPortDef.Outlet("water", 1) with { Offset = new Int3(0, -1, 0) });

    /// <summary>Two walled basins, A at x 1–4 and B at x 7–10, with a pumped pipe over the wall between them.</summary>
    private static (World World, MaterialSim Mats, NetworkSim Net) TwoBasins()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), water = w.Materials.Id("water");
        w.SetSolidBox(new(0, 0, 0), new(11, 2, 5), stone);
        w.SetSolidBox(new(1, 1, 1), new(4, 2, 4), 0);
        w.SetSolidBox(new(7, 1, 1), new(10, 2, 4), 0);
        for (int z = 1; z <= 4; z++)
        for (int x = 1; x <= 4; x++)
            w.SetFill(new(x, 1, z), water, 200);
        var mats = new MaterialSim(w);
        var net = new NetworkSim(w, mats, Catalog());
        Line(net, net.Catalog.KindId("water pipe"), new(1, 3, 1), new(1, 0, 0), 8);
        net.AddNode(Pump, new(1, 1, 1));
        net.AddNode(Spout, new(8, 3, 1));
        return (w, mats, net);
    }

    [Fact]
    public void APumpDrainsOneBasinIntoAnotherAndNoWaterIsLost()
    {
        var (w, mats, net) = TwoBasins();
        ushort water = w.Materials.Id("water");
        long start = Total(w, water);
        Assert.Equal(16 * 200, start);

        for (int i = 0; i < 1500; i++)
        {
            net.Step();
            mats.Step();
            Assert.Equal(start, Total(w, water) + net.Held("water"));
        }
        long a = Total(w, water, 1, 4), b = Total(w, water, 7, 10);
        _out.WriteLine($"basin A {a}, basin B {b}, in pipes and buffers {net.Held("water")}");
        Assert.True(a < start / 10, $"basin A still holds {a}");
        Assert.True(b > start * 8 / 10, $"basin B only holds {b}");
        var ledger = net.Ledger("water");
        Assert.Equal(ledger.Taken, ledger.Emitted + net.Held("water"));
        Assert.Equal(b, ledger.Emitted);
    }

    [Fact]
    public void ABlockedOutletBacksUpInsteadOfLosingWater()
    {
        var (w, mats, net) = TwoBasins();
        ushort water = w.Materials.Id("water"), stone = w.Materials.Id("stone");
        w.SetSolid(new(8, 2, 1), stone); // plug the spout's opening
        long start = Total(w, water);
        for (int i = 0; i < 200; i++)
        {
            net.Step();
            mats.Step();
        }
        Assert.Equal(0, Total(w, water, 7, 10));
        Assert.Equal(start, Total(w, water) + net.Held("water"));
        Assert.Equal(0, net.Nodes[0].LastCycles); // the pump has stalled against a full pipe
        Assert.Equal(1000, net.NetworkStatsAt(new(1, 3, 1), net.Catalog.KindId("water pipe")).Pressure);
    }

    /// <summary>A walled yard with a pipe run across it at y = 2, a well at one end and a tap at the other.</summary>
    private static (World World, MaterialSim Mats, NetworkSim Net, NetworkNode Well, NetworkNode Tap) Yard()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(15, 3, 15), w.Materials.Id("stone"));
        w.SetSolidBox(new(1, 1, 1), new(14, 3, 14), 0);
        var mats = new MaterialSim(w);
        var net = new NetworkSim(w, mats, Catalog());
        Line(net, net.Catalog.KindId("water pipe"), new(2, 2, 5), new(1, 0, 0), 10);
        var well = net.AddNode(Source("water", 15), new(2, 2, 5));
        var tap = net.AddNode(Sink("water", 10), new(11, 2, 5));
        return (w, mats, net, well, tap);
    }

    [Fact]
    public void ABrokenPipeFloodsTheRoomUntilItIsMended()
    {
        var (w, mats, net, well, tap) = Yard();
        ushort water = w.Materials.Id("water"), pipe = net.Catalog.KindId("water pipe");
        void Step(int steps)
        {
            for (int i = 0; i < steps; i++)
            {
                net.Step();
                mats.Step();
                var l = net.Ledger("water");
                Assert.Equal(well.TotalCycles, tap.TotalCycles + net.Held("water") + l.Leaked + l.Spilled);
                Assert.Equal(l.Leaked, Total(w, water));
            }
        }

        Step(60);
        Assert.Equal(10, tap.LastCycles);
        Assert.Equal(200, net.NetworkStatsAt(new(2, 2, 5), pipe).Content);
        Assert.Equal(0, Total(w, water));

        // Break it in the middle, mid-flow.
        NetworkSegment? broken = null;
        net.SegmentDestroyed += s => broken = s;
        Assert.True(net.DestroySegment(new(6, 2, 5), pipe));
        Assert.Equal(new Int3(6, 2, 5), broken!.Value.Cell);
        Assert.Equal(2, net.NetworkCount);
        Assert.Equal(2, net.LeakCount);
        Assert.Equal(20, net.Ledger("water").Spilled); // what was in the broken piece
        Assert.True(net.TryGetSegment(new(5, 2, 5), pipe, out var upstream));
        Assert.Equal(NetworkSides.XPos, upstream.OpenEnds);
        Assert.True(net.TryGetSegment(new(7, 2, 5), pipe, out var downstream));
        Assert.Equal(NetworkSides.XNeg, downstream.OpenEnds);

        Step(1);
        Assert.Equal(30, net.NetworkStatsAt(new(2, 2, 5), pipe).Leaked);
        Step(60);
        Assert.Equal(0, tap.LastCycles);
        Assert.Equal(15, well.LastCycles); // everything the well makes runs out of the break
        Assert.Equal(15, net.NetworkStatsAt(new(2, 2, 5), pipe).Leaked);
        Assert.Equal(0, net.NetworkStatsAt(new(11, 2, 5), pipe).Content);
        long flooded = Total(w, water);
        Assert.True(flooded > 800, $"only {flooded} on the floor");
        Assert.True(w.GetFill(new(6, 1, 5)).Amt > 0);

        // Mend it: no more leaks, one network, the tap runs again and the puddle stops growing.
        Assert.True(net.AddSegment(new(6, 2, 5), pipe));
        Assert.Equal(0, net.LeakCount);
        Assert.Equal(1, net.NetworkCount);
        Step(40);
        Assert.Equal(10, tap.LastCycles);
        Assert.Equal(flooded, Total(w, water));
        AssertConsistent(net);
    }

    [Fact]
    public void SealingAnOpenEndStopsTheLeak()
    {
        var (w, mats, net, well, _) = Yard();
        ushort water = w.Materials.Id("water"), pipe = net.Catalog.KindId("water pipe");
        Run(net, 40);
        net.DestroySegment(new(6, 2, 5), pipe);
        Run(net, 5);
        Assert.True(Total(w, water) > 0);
        Assert.True(net.SealLeaks(new(5, 2, 5), pipe));
        Assert.True(net.SealLeaks(new(7, 2, 5), pipe));
        Assert.Equal(0, net.LeakCount);
        long puddle = Total(w, water);
        for (int i = 0; i < 40; i++) { net.Step(); mats.Step(); }
        Assert.Equal(puddle, Total(w, water));
        Assert.Equal(0, well.LastCycles); // the capped stub is full
    }

    [Fact]
    public void ASolidPlacedOnAPipeBreaksItButAWireSurvivesInsideAWall()
    {
        var (w, _, net, _, tap) = Yard();
        ushort stone = w.Materials.Id("stone"), pipe = net.Catalog.KindId("water pipe"), wire = net.Catalog.KindId("wire");
        Line(net, wire, new(2, 2, 5), new(1, 0, 0), 10);
        Run(net, 40);
        int destroyed = 0;
        net.SegmentDestroyed += _ => destroyed++;

        w.SetSolid(new(6, 2, 5), stone, CellShape.Slab); // a slab leaves room
        Assert.Equal(0, destroyed);
        w.SetSolid(new(6, 2, 5), stone);
        Assert.Equal(1, destroyed);
        Assert.False(net.TryGetSegment(new(6, 2, 5), pipe, out _));
        Assert.True(net.TryGetSegment(new(6, 2, 5), wire, out _));
        Assert.Equal(3, net.NetworkCount); // two pipe stubs and the unbroken wire
        Assert.Equal(2, net.LeakCount);

        // The break is buried in stone, so nothing can come out of it.
        Run(net, 40);
        Assert.Equal(0, Total(w, w.Materials.Id("water")));
        Assert.Equal(0, net.Ledger("water").Leaked);
        Assert.Equal(0, tap.LastCycles);

        // Pipes cannot be laid in solid rock, wires can.
        Assert.False(net.AddSegment(new(0, 0, 0), pipe));
        Assert.True(net.AddSegment(new(0, 0, 0), wire));
        // Digging the stone out does not bring the pipe back.
        w.SetSolid(new(6, 2, 5), 0);
        Assert.False(net.TryGetSegment(new(6, 2, 5), pipe, out _));
    }

    [Fact]
    public void GasAndHeatGoThroughTheEnvironmentCallbacks()
    {
        var w = new World(MaterialTable.CreateDefault());
        var net = new NetworkSim(w, new MaterialSim(w), Catalog());
        var emitted = new List<(Int3 Cell, string Medium, int Amount)>();
        var env = (WorldNetworkEnvironment)net.Environment;
        env.EmitOther = (cell, medium, amount) => { emitted.Add((cell, medium.Name, amount)); return amount; };
        env.TakeOther = (_, medium, max) => medium.Name == "heat" ? Math.Min(max, 3) : 0;

        // A steam pipe with a broken end, a radiator that heats its cell, and a heat exchanger warmed by its surroundings.
        ushort steam = net.Catalog.KindId("steam pipe"), flue = net.Catalog.KindId("flue");
        Line(net, steam, new(0, 5, 0), new(1, 0, 0), 4);
        net.AddNode(Source("steam", 30), new(0, 5, 0));
        Run(net, 10);
        net.DestroySegment(new(3, 5, 0), steam);
        net.Step();
        Assert.Contains((new Int3(3, 5, 0), "steam", 10), emitted);

        emitted.Clear();
        net.AddSegment(new(0, 9, 0), flue);
        net.AddNode(Source("heat", 7), new(0, 9, 0));
        net.AddNode(new NetworkNodeDef("radiator", 7, NetworkPortDef.In("heat", 1), NetworkPortDef.Outlet("heat", 1)), new(0, 9, 0));
        Run(net, 5);
        Assert.Contains((new Int3(0, 9, 0), "heat", 7), emitted);

        net.AddSegment(new(4, 9, 4), flue);
        var exchanger = net.AddNode(new NetworkNodeDef("exchanger", 5, NetworkPortDef.Intake("heat", 1), NetworkPortDef.Out("heat", 1)), new(4, 9, 4));
        net.AddNode(Sink("heat", 5), new(4, 9, 4));
        Run(net, 5);
        Assert.Equal(3, exchanger.Flow(0));
        Assert.Equal(3, exchanger.LastCycles);
    }

    // ---- machines ----

    private sealed record Plant(
        NetworkSim Net, NetworkNode Well, NetworkNode Furnace, NetworkNode Boiler, NetworkNode Engine,
        NetworkNode Generator, NetworkNode[] Lamps);

    /// <summary>
    /// well → water pipe → boiler ← flue ← furnace; boiler → steam pipe → engine → shaft → generator → wire → three lamps.
    /// Every machine is nothing but a recipe.
    /// </summary>
    private static Plant BuildPlant()
    {
        var net = new NetworkSim(catalog: Catalog());
        var c = net.Catalog;
        var well = new NetworkNodeDef("well", 5, NetworkPortDef.Out("water", 2));
        var furnace = new NetworkNodeDef("furnace", 5, NetworkPortDef.Out("heat", 3));
        // 10 water + 15 heat → 21 steam
        var boiler = new NetworkNodeDef("boiler", 1,
            NetworkPortDef.In("water", 10),
            NetworkPortDef.In("heat", 15) with { Offset = new Int3(0, -1, 0) },
            NetworkPortDef.Out("steam", 21) with { Offset = new Int3(0, 1, 0) });
        // 4 steam → 3 rotation, up to five times a step
        var engine = new NetworkNodeDef("engine", 5,
            NetworkPortDef.In("steam", 4),
            NetworkPortDef.Out("rotation", 3) with { Offset = new Int3(1, 0, 0) });
        // 3 rotation → 2 electricity
        var generator = new NetworkNodeDef("generator", 5,
            NetworkPortDef.In("rotation", 3),
            NetworkPortDef.Out("electricity", 2) with { Offset = new Int3(1, 0, 0) });
        var lamp = new NetworkNodeDef("lamp", 1, NetworkPortDef.In("electricity", 3));

        Line(net, c.KindId("water pipe"), new(0, 1, 0), new(1, 0, 0), 4);   // well at x 0, boiler at x 3
        net.AddSegment(new(3, 0, 0), c.KindId("flue"));                      // furnace under the boiler
        Line(net, c.KindId("steam pipe"), new(3, 2, 0), new(1, 0, 0), 4);   // 4 cells × 0.25 = 1 steam lost per step
        Line(net, c.KindId("shaft"), new(7, 2, 0), new(1, 0, 0), 3);
        Line(net, c.KindId("lossy wire"), new(10, 2, 0), new(1, 0, 0), 10); // 10 cells × 0.1 = 1 electricity lost per step

        return new Plant(net,
            net.AddNode(well, new(0, 1, 0)),
            net.AddNode(furnace, new(3, 0, 0)),
            net.AddNode(boiler, new(3, 1, 0)),
            net.AddNode(engine, new(6, 2, 0)),
            net.AddNode(generator, new(9, 2, 0)),
            new[] { net.AddNode(lamp, new(13, 2, 0)), net.AddNode(lamp, new(16, 2, 0)), net.AddNode(lamp, new(19, 2, 0)) });
    }

    private static void AssertPlantBalances(Plant p)
    {
        var net = p.Net;
        // Every medium: made = used + still held + lost along the way.
        Assert.Equal(p.Well.TotalCycles * 2, p.Boiler.TotalCycles * 10 + net.Held("water"));
        Assert.Equal(p.Furnace.TotalCycles * 3, p.Boiler.TotalCycles * 15 + net.Held("heat"));
        Assert.Equal(p.Boiler.TotalCycles * 21, p.Engine.TotalCycles * 4 + net.Held("steam") + net.Ledger("steam").Lost);
        Assert.Equal(p.Engine.TotalCycles * 3, p.Generator.TotalCycles * 3 + net.Held("rotation"));
        Assert.Equal(p.Generator.TotalCycles * 2,
            p.Lamps.Sum(l => l.TotalCycles) * 3 + net.Held("electricity") + net.Ledger("electricity").Lost);
    }

    [Fact]
    public void BoilerEngineGeneratorLampChainReachesItsSteadyState()
    {
        var p = BuildPlant();
        var net = p.Net;
        var c = net.Catalog;
        Assert.Equal(5, net.NetworkCount);
        net.Step();
        for (int i = 0; i < p.Boiler.PortCount; i++) Assert.True(p.Boiler.Connected(i));

        for (int i = 0; i < 40; i++)
        {
            net.Step();
            AssertPlantBalances(p);
        }

        // Steady state, step after step.
        for (int i = 0; i < 20; i++)
        {
            net.Step();
            AssertPlantBalances(p);
            Assert.Equal(5, p.Well.LastCycles);       // 10 water
            Assert.Equal(5, p.Furnace.LastCycles);    // 15 heat
            Assert.Equal(1, p.Boiler.LastCycles);     // 21 steam
            Assert.Equal(5, p.Engine.LastCycles);     // 20 steam → 15 rotation
            Assert.Equal(5, p.Generator.LastCycles);  // 15 rotation → 10 electricity
            Assert.All(p.Lamps, l => Assert.Equal(1, l.LastCycles)); // 3 × 3, and 1 lost in the wire

            var water = net.NetworkStatsAt(new(0, 1, 0), c.KindId("water pipe"));
            Assert.Equal((10, 10, 0), (water.Supplied, water.Delivered, water.Lost));
            var heat = net.NetworkStatsAt(new(3, 0, 0), c.KindId("flue"));
            Assert.Equal((15, 15), (heat.Supplied, heat.Delivered));
            var steam = net.NetworkStatsAt(new(3, 2, 0), c.KindId("steam pipe"));
            Assert.Equal((21, 20, 1), (steam.Supplied, steam.Delivered, steam.Lost));
            var shaft = net.NetworkStatsAt(new(7, 2, 0), c.KindId("shaft"));
            Assert.Equal((15, 15, 1000), (shaft.Supplied, shaft.Delivered, shaft.Pressure));
            var wire = net.NetworkStatsAt(new(10, 2, 0), c.KindId("lossy wire"));
            Assert.Equal((10, 9, 1, 1000), (wire.Supplied, wire.Delivered, wire.Lost, wire.Satisfied));
            Assert.Equal(-21, p.Boiler.Flow(2));
            Assert.Equal(10, p.Boiler.Flow(0));
        }

        // One lamp off: less electricity is wanted, and that backs up through generator, engine and boiler to the well.
        p.Lamps[2].Enabled = false;
        Run(net, 100);
        long generator = p.Generator.TotalCycles, well = p.Well.TotalCycles;
        for (int i = 0; i < 200; i++)
        {
            net.Step();
            AssertPlantBalances(p);
            Assert.Equal(1, p.Lamps[0].LastCycles);
            Assert.Equal(1, p.Lamps[1].LastCycles);
        }
        // 6 for the lamps + 1 lost = 7 electricity a step = 3.5 generator cycles instead of 5.
        Assert.InRange(p.Generator.TotalCycles - generator, 690, 710);
        Assert.InRange(p.Well.TotalCycles - well, 650, 760);

        // Furnace out: the plant runs down and the lamps go dark.
        p.Furnace.Enabled = false;
        Run(net, 100);
        AssertPlantBalances(p);
        Assert.Equal(0, p.Boiler.LastCycles);
        Assert.Equal(0, p.Engine.LastCycles);
        Assert.Equal(0, p.Generator.LastCycles);
        Assert.All(p.Lamps, l => Assert.Equal(0, l.LastCycles));
        Assert.Equal(0, net.NetworkStatsAt(new(10, 2, 0), c.KindId("lossy wire")).Pressure);
    }

    [Fact]
    public void AStageLiftOnTheShaftSharesRotationWithTheGenerator()
    {
        var p = BuildPlant();
        var lift = p.Net.AddNode(new NetworkNodeDef("stage lift", 6, NetworkPortDef.In("rotation", 1)) { Priority = 10 }, new(8, 2, 0));
        Run(p.Net, 60);
        Assert.Equal(6, lift.LastCycles);          // the lift comes first
        Assert.Equal(3, p.Generator.LastCycles);   // 9 rotation left → 3 cycles
        var shaft = p.Net.NetworkStatsAt(new(7, 2, 0), p.Net.Catalog.KindId("shaft"));
        Assert.Equal((15, 21, 714), (shaft.Delivered, shaft.Demand, shaft.Satisfied));
        Assert.Equal(p.Engine.TotalCycles * 3, p.Generator.TotalCycles * 3 + lift.TotalCycles + p.Net.Held("rotation"));
    }

    // ---- hosting ----

    [Fact]
    public void AWorldWithoutSegmentsCostsNothing()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var net = sim.Networks;
        ushort snow = w.Materials.Id("snow");
        for (int i = 0; i < 10; i++) sim.Step(); // warm up

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) net.Step();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(0, net.NetworkCount);

        // World edits go past it untouched too.
        w.SetFill(new(3, 1, 3), snow, 100);
        w.SetSolid(new(4, 1, 4), w.Materials.Id("stone"));
        Assert.Equal(0, net.SegmentCount);
    }

    [Fact]
    public void TheSimulationStepsNetworksWithTheMaterials()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        ushort wire = sim.Networks.Catalog.AddKind(new NetworkKindDef("wire", "electricity"));
        Line(sim.Networks, wire, new(1, 1, 1), new(1, 0, 0), 3);
        sim.Networks.AddNode(Source("electricity", 4), new(1, 1, 1));
        var lamp = sim.Networks.AddNode(Sink("electricity", 4), new(3, 1, 1));
        for (int i = 0; i < 60; i++) sim.Step();
        Assert.Equal(60 / Simulation.MaterialInterval, sim.Networks.Tick);
        Assert.Equal(4, lamp.LastCycles);
    }

    // ---- save, load, determinism ----

    /// <summary>The plant, knocked about: pieces removed and re-added, a valve closed, a pipe broken and venting.</summary>
    private static Plant Scenario(int steps)
    {
        var p = BuildPlant();
        var net = p.Net;
        var c = net.Catalog;
        ushort wire = c.KindId("lossy wire"), steam = c.KindId("steam pipe"), water = c.KindId("water pipe");
        var battery = net.AddNode(new NetworkNodeDef("battery", 0, NetworkPortDef.Store("electricity", 50, 4)), new(11, 2, 0));
        for (int i = 0; i < steps; i++)
        {
            switch (i)
            {
                case 20: Line(net, steam, new(3, 3, 0), new(0, 1, 0), 3); break;       // a dead-end branch
                case 30: net.SetClosed(new(15, 2, 0), wire, true); break;              // cuts off two lamps
                case 45: net.DestroySegment(new(3, 4, 0), steam); break;               // the branch breaks and vents
                case 50: net.RemoveSegment(new(1, 1, 0), water); break;                // frees ids for reuse
                case 55: net.AddSegment(new(1, 1, 0), water); net.AddSegment(new(1, 1, 1), water); break;
                case 60: net.SetClosed(new(15, 2, 0), wire, false); break;
                case 70: net.RemoveNode(battery); break;
                case 75: net.SetPriority(p.Lamps[1], 3); p.Engine.Throttle = 4; break;
            }
            net.Step();
        }
        return p;
    }

    [Fact]
    public void SaveAndLoadRestoreEverythingAndTheRunContinuesIdentically()
    {
        foreach (int savedAt in new[] { 48, 65, 90 })
        {
            var original = Scenario(savedAt).Net;
            byte[] saved = Bytes(original);

            // A fresh simulation that only knows the definitions.
            var defs = Scenario(0).Net.Catalog;
            var loaded = new NetworkSim(catalog: defs);
            loaded.AddSegment(new(40, 0, 0), defs.KindId("wire")); // whatever was there is replaced
            loaded.Read(new BinaryReader(new MemoryStream(saved)));

            Assert.Equal(saved, Bytes(loaded));
            Assert.Equal(original.Segments.ToList(), loaded.Segments.ToList());
            Assert.Equal(original.Networks.Select(n => (n.Id, n.Kind, n.Segments, n.Content)).ToList(),
                loaded.Networks.Select(n => (n.Id, n.Kind, n.Segments, n.Content)).ToList());
            Assert.Equal(original.LeakCount, loaded.LeakCount);
            Assert.Equal(original.Tick, loaded.Tick);
            AssertConsistent(loaded);

            for (int i = 0; i < 60; i++)
            {
                if (i == 20)
                {
                    foreach (var sim in new[] { original, loaded })
                    {
                        sim.RemoveSegment(new(5, 2, 0), defs.KindId("steam pipe"));
                        sim.AddSegment(new(5, 2, 0), defs.KindId("steam pipe"));
                        sim.AddSegment(new(5, 3, 0), defs.KindId("steam pipe"));
                    }
                }
                original.Step();
                loaded.Step();
                Assert.Equal(Bytes(original), Bytes(loaded));
                Assert.Equal(original.Networks.ToList(), loaded.Networks.ToList());
            }
        }
    }

    [Fact]
    public void LoadingRejectsWhatDoesNotFitAndKeepsTheOldState()
    {
        var net = Scenario(50).Net;
        byte[] saved = Bytes(net);

        var stranger = new NetworkSim(); // knows no kinds at all
        stranger.Catalog.AddKind(new NetworkKindDef("rope", "pull"));
        stranger.AddSegment(new(0, 0, 0), 0);
        Assert.Throws<InvalidDataException>(() => stranger.Read(new BinaryReader(new MemoryStream(saved))));
        Assert.Equal(1, stranger.SegmentCount);

        byte[] wrongVersion = (byte[])saved.Clone();
        wrongVersion[0] = 99;
        Assert.Throws<InvalidDataException>(() => net.Read(new BinaryReader(new MemoryStream(wrongVersion))));
        Assert.Equal(saved, Bytes(net));
    }

    [Fact]
    public void TheSameEditsGiveTheSameResultEveryTime()
    {
        byte[] first = Bytes(Scenario(120).Net);
        for (int i = 0; i < 3; i++) Assert.Equal(first, Bytes(Scenario(120).Net));

        // With the cell world in the loop as well.
        static (byte[], long) Flood()
        {
            var (w, mats, net, _, _) = Yard();
            for (int i = 0; i < 150; i++)
            {
                if (i == 50) net.DestroySegment(new(6, 2, 5), net.Catalog.KindId("water pipe"));
                net.Step();
                mats.Step();
            }
            long hash = 17;
            foreach (var (cc, chunk) in w.Chunks.OrderBy(c => (c.Key.Y, c.Key.Z, c.Key.X)))
                for (int i = 0; i < Chunk.Volume; i++)
                    hash = unchecked(hash * 31 + chunk.FillAmt[i] + cc.X);
            return (Bytes(net), hash);
        }
        var a = Flood();
        var b = Flood();
        Assert.Equal(a.Item1, b.Item1);
        Assert.Equal(a.Item2, b.Item2);
    }

    // ---- performance ----

    [Fact]
    public void FiveThousandSegmentsInFiftyNetworksStepWellUnderAMillisecond()
    {
        var net = new NetworkSim(catalog: Catalog());
        ushort pipe = net.Catalog.KindId("water pipe");
        var source = Source("water", 12);
        var tank = new NetworkNodeDef("tank", 0, NetworkPortDef.Store("water", 500, 20));
        var sinkA = Sink("water", 6, priority: 1);
        var sinkB = Sink("water", 8);

        var build = Stopwatch.StartNew();
        // 50 U-shaped runs of 101 segments, laid out through a 128 × 128 × 32 world.
        for (int n = 0; n < 50; n++)
        {
            int y = n / 25 * 2, z0 = n % 25 * 5;
            for (int i = 0; i < 100; i++)
            {
                var cell = i < 50 ? new Int3(i, y, z0) : new Int3(99 - i, y, z0 + 2);
                if (i == 50) net.AddSegment(new Int3(49, y, z0 + 1), pipe);
                net.AddSegment(cell, pipe);
            }
            net.AddNode(source, new(0, y, z0));
            net.AddNode(tank, new(20, y, z0));
            net.AddNode(sinkA, new(40, y, z0));
            net.AddNode(sinkB, new(0, y, z0 + 2));
        }
        build.Stop();
        Assert.Equal(50, net.NetworkCount);
        Assert.Equal(5050, net.SegmentCount);

        Run(net, 200); // warm up, fill the pipes
        // The best of several batches: other tests run at the same time and a busy machine says nothing about the code.
        const int steps = 2000, batch = 400;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        double msPerStep = double.MaxValue;
        for (int done = 0; done < steps; done += batch)
        {
            var sw = Stopwatch.StartNew();
            Run(net, batch);
            msPerStep = Math.Min(msPerStep, sw.Elapsed.TotalMilliseconds / batch);
        }
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;

        // An edit in the middle of a run: remove (splits, searching one network) and put back (merges).
        const int edits = 500;
        var edit = Stopwatch.StartNew();
        for (int i = 0; i < edits; i++)
        {
            var cell = new Int3(25, i % 2 * 2, i % 25 * 5);
            net.RemoveSegment(cell, pipe);
            net.AddSegment(cell, pipe);
        }
        edit.Stop();
        var resolve = Stopwatch.StartNew();
        net.RemoveSegment(new(25, 0, 0), pipe);
        net.AddSegment(new(25, 0, 0), pipe);
        net.Step(); // the first step after an edit re-sorts the ports
        resolve.Stop();

        _out.WriteLine($"build 5050 segments + 200 nodes: {build.Elapsed.TotalMilliseconds:F2} ms");
        _out.WriteLine($"step: {msPerStep * 1000:F2} µs ({msPerStep:F5} ms), {allocated / (double)steps:F1} bytes allocated per step");
        _out.WriteLine($"remove + re-add a mid-run segment: {edit.Elapsed.TotalMilliseconds * 1000 / edits:F2} µs");
        _out.WriteLine($"edit + first step after it: {resolve.Elapsed.TotalMilliseconds * 1000:F2} µs");

        Assert.True(allocated < 1024, $"{allocated} bytes allocated in {steps} steps"); // a stray runtime allocation at most, nothing per step
        Assert.True(msPerStep < 0.25, $"{msPerStep} ms per step");
        Assert.Equal(50, net.NetworkCount);
        AssertConsistent(net);
    }
}
