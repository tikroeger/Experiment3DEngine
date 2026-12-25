using System.Diagnostics;
using Sim;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>Timing and allocation of the networks, measured while nothing else runs (see <see cref="TimingCollection"/>).</summary>
[Collection("Timing")]
public class NetworkTimingTests(ITestOutputHelper output)
{
    private static double Ms(long from) => (Stopwatch.GetTimestamp() - from) * 1000.0 / Stopwatch.Frequency;

    [Fact]
    public void FiveThousandSegmentsInFiftyNetworksStepWellUnderAMillisecondWithoutAllocating()
    {
        var net = new NetworkSim();
        ushort pipe = net.Catalog.AddKind(new NetworkKindDef("water pipe", "water") { VolumePerCell = 20, LossPerCell = 5 });
        var source = new NetworkNodeDef("source", 12, NetworkPortDef.Out("water", 1));
        var tank = new NetworkNodeDef("tank", 0, NetworkPortDef.Store("water", 500, 20));
        var sinkA = new NetworkNodeDef("sink a", 6, NetworkPortDef.In("water", 1)) { Priority = 1 };
        var sinkB = new NetworkNodeDef("sink b", 8, NetworkPortDef.In("water", 1));

        long start = Stopwatch.GetTimestamp();
        // 50 U-shaped runs of 101 segments, laid out through a 128 × 128 × 32 world.
        for (int n = 0; n < 50; n++)
        {
            int y = n / 25 * 2, z0 = n % 25 * 5;
            for (int i = 0; i < 50; i++) net.AddSegment(new Int3(i, y, z0), pipe);
            net.AddSegment(new Int3(49, y, z0 + 1), pipe);
            for (int i = 49; i >= 0; i--) net.AddSegment(new Int3(i, y, z0 + 2), pipe);
            net.AddNode(source, new(0, y, z0));
            net.AddNode(tank, new(20, y, z0));
            net.AddNode(sinkA, new(40, y, z0));
            net.AddNode(sinkB, new(0, y, z0 + 2));
        }
        double buildMs = Ms(start);
        Assert.Equal(50, net.NetworkCount);
        Assert.Equal(5050, net.SegmentCount);

        // Warm up: fill the pipes, then give the runtime time to swap in its optimised code
        // (it does that in the background, a moment after a method has run often enough) and run that too.
        for (int i = 0; i < 500; i++) net.Step();
        Thread.Sleep(250);
        for (int i = 0; i < 500; i++) net.Step();

        // Measured in batches. The step itself allocates nothing, but the runtime and the test host
        // now and then allocate on this thread on their own account (seen: one lump of about 8 KB in
        // some runs). A lump lands in one batch; an allocation per step would show in every batch.
        const int batches = 8, batch = 500;
        long leastAllocated = long.MaxValue, mostAllocated = 0;
        double msPerStep = double.MaxValue;
        for (int b = 0; b < batches; b++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long from = Stopwatch.GetTimestamp();
            for (int i = 0; i < batch; i++) net.Step();
            double ms = Ms(from) / batch;
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            msPerStep = Math.Min(msPerStep, ms);
            leastAllocated = Math.Min(leastAllocated, allocated);
            mostAllocated = Math.Max(mostAllocated, allocated);
        }

        // An edit in the middle of a run: remove (splits, searching one network) and put back (merges).
        const int edits = 500;
        long editStart = Stopwatch.GetTimestamp();
        for (int i = 0; i < edits; i++)
        {
            var cell = new Int3(25, i % 2 * 2, i % 25 * 5);
            net.RemoveSegment(cell, pipe);
            net.AddSegment(cell, pipe);
        }
        double editMs = Ms(editStart);
        long resolveStart = Stopwatch.GetTimestamp();
        net.RemoveSegment(new(25, 0, 0), pipe);
        net.AddSegment(new(25, 0, 0), pipe);
        net.Step(); // the first step after an edit re-sorts the ports
        double resolveMs = Ms(resolveStart);

        output.WriteLine($"build 5050 segments + 200 nodes: {buildMs:F2} ms");
        output.WriteLine($"step: {msPerStep * 1000:F2} µs; bytes allocated per batch of {batch} steps: least {leastAllocated}, most {mostAllocated}");
        output.WriteLine($"remove + re-add a mid-run segment: {editMs * 1000 / edits:F2} µs");
        output.WriteLine($"edit + first step after it: {resolveMs * 1000:F2} µs");

        Assert.Equal(0, leastAllocated);
        Assert.True(msPerStep < 0.25, $"{msPerStep} ms per step");
        Assert.Equal(50, net.NetworkCount);
        Assert.Equal(5050, net.SegmentCount);
    }

    [Fact]
    public void FourThousandSegmentsOfSteamInTwentyRoomyNetworksStepWellUnderAMillisecond()
    {
        var w = new World(MaterialTable.CreateDefault());
        var net = new NetworkSim(w);
        PlantKit.AddTo(net.Catalog);
        ushort pipe = net.Catalog.KindId("steam_pipe");
        var source = new NetworkNodeDef("source", 10, NetworkPortDef.Out("steam", 4) with { UpTo = 500 });
        var sink = new NetworkNodeDef("sink", 10, NetworkPortDef.In("steam", 4) with { From = 100, Full = 400 });
        for (int n = 0; n < 20; n++)
        {
            for (int i = 0; i < 200; i++) net.AddSegment(new(i, n / 10 * 3, n % 10 * 3), pipe);
            net.AddNode(source, new(0, n / 10 * 3, n % 10 * 3));
            net.AddNode(sink, new(199, n / 10 * 3, n % 10 * 3));
            net.AddGauge("g" + n, NetworkQuantity.Pressure, new(100, n / 10 * 3, n % 10 * 3), pipe, new NetworkMark(300));
        }
        for (int i = 0; i < 2000; i++) net.Step();
        Thread.Sleep(250);
        for (int i = 0; i < 500; i++) net.Step();
        double best = double.MaxValue;
        for (int b = 0; b < 8; b++)
        {
            long from = Stopwatch.GetTimestamp();
            for (int i = 0; i < 200; i++) net.Step();
            best = Math.Min(best, Ms(from) / 200);
        }
        long allocated = Allocations.Of(() => { for (int i = 0; i < 200; i++) net.Step(); });
        output.WriteLine($"step: {best * 1000:F1} µs, {allocated} bytes in 200 steps; {net.StateAt(new(0, 0, 0), pipe)}");
        Assert.Equal(0, allocated);
        Assert.True(best < 0.5, $"{best} ms per step");
    }

    [Fact]
    public void LeaksHeatersAndWorldPortsDoNotMakeTheStepAllocateEither()
    {
        // The parts of the step the large scene above does not reach: open ends, intakes, outlets, heat sources.
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(15, 6, 15), w.Materials.Id("stone"));
        w.SetSolidBox(new(1, 1, 1), new(14, 5, 14), 0);
        var sim = new Simulation(w);
        var net = sim.Networks;
        ushort pipe = net.Catalog.AddKind(new NetworkKindDef("pipe", "air") { VolumePerCell = 10, LeakRate = 2 });
        for (int x = 2; x <= 8; x++) net.AddSegment(new(x, 3, 3), pipe);
        net.AddNode(new NetworkNodeDef("fan", 6, NetworkPortDef.Intake("air", 1), NetworkPortDef.Out("air", 1)), new(2, 3, 3));
        net.AddNode(new NetworkNodeDef("grille", 2, NetworkPortDef.In("air", 1), NetworkPortDef.Outlet("air", 1)) { HeatsTo = 40 }, new(4, 3, 3));
        net.AddNode(new NetworkNodeDef("grille 2", 2, NetworkPortDef.In("air", 1), NetworkPortDef.Outlet("air", 1)) { HeatsTo = 30 }, new(4, 3, 3));
        ((WorldNetworkEnvironment)net.Environment).TakeOther = static (_, _, max) => max;
        net.DestroySegment(new(8, 3, 3), pipe);
        Assert.Equal(1, net.LeakCount);

        for (int i = 0; i < 500; i++) net.Step();
        Thread.Sleep(250);
        for (int i = 0; i < 500; i++) net.Step();
        long least = long.MaxValue;
        for (int b = 0; b < 8; b++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 500; i++) net.Step();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - allocated);
        }
        Assert.True(net.Ledger("air").Leaked > 0 && net.Ledger("air").Emitted > 0 && net.Nodes[1].Heating);
        Assert.Equal(0, least);
    }
}
