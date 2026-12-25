using Sim;
using Xunit.Abstractions;

namespace Sim.Tests;

public class FaultTests(ITestOutputHelper output)
{
    /// <summary>A steam pump with steam at a pressure, a water supply that can be cut, and something to push against.</summary>
    internal static (NetworkSim Net, NetworkNode Pump, NetworkNode Steam, NetworkNode Water, NetworkNode Away) Pump(int steam = 400, int against = 0)
    {
        var net = new NetworkSim();
        PlantKit.AddTo(net.Catalog);
        ushort pipe = net.Catalog.KindId("wrapped_steam_pipe"), water = net.Catalog.KindId("water_pipe");
        foreach (var c in new Int3[] { new(0, 1, 0), new(0, 2, 0) }) net.AddSegment(c, pipe);
        foreach (var c in new Int3[] { new(-1, 0, 0), new(-2, 0, 0), new(1, 0, 0), new(2, 0, 0) }) net.AddSegment(c, water);
        var source = net.AddNode(new NetworkNodeDef("source", 40, NetworkPortDef.Out("steam", 1) with { UpTo = steam }), new(0, 2, 0));
        var well = net.AddNode(new NetworkNodeDef("supply", 40, NetworkPortDef.Out("water", 1) with { UpTo = 100 }), new(-2, 0, 0));
        var away = net.AddNode(new NetworkNodeDef("away", 40, NetworkPortDef.In("water", 1) with { From = against }), new(2, 0, 0));
        var pump = net.AddNode(net.Catalog.Nodes.First(n => n.Name == "steam_pump"), default);
        return (net, pump, source, well, away);
    }

    private static double PerSecond(NetworkSim net, NetworkNode pump, int steps = 100)
    {
        long before = pump.TotalCycles;
        for (int i = 0; i < steps; i++) net.Step();
        return (pump.TotalCycles - before) * 10.0 / steps / PlantKit.SteamPumpStroke;
    }

    [Fact]
    public void Look()
    {
        foreach (int against in new[] { 0, 200, 400, 550, 700 })
            foreach (int steam in new[] { 100, 200, 400, 800 })
            {
                var (net, pump, _, water, _) = Pump(steam, against);
                PerSecond(net, pump);
                double healthy = PerSecond(net, pump);
                int dry = pump.RunsEmpty, flow = pump.Flow(1), p = net.Reading(pump, 2);
                water.Enabled = false;
                PerSecond(net, pump);
                output.WriteLine($"steam {steam} against {against}: {healthy} strokes/s, empty {dry}, water {flow}, pressure {p}; without water {PerSecond(net, pump)} strokes/s, empty {pump.RunsEmpty}");
            }
    }

    /// <summary>A boiler that is kept at a pressure, a steam valve (shut) and a cold pipe behind it.</summary>
    internal static (Simulation Sim, Entity Valve) Joint(int pressure = 500, int pipe = 8, Action<Simulation>? faults = null)
    {
        var sim = PlantBuildTests.Yard();
        (faults ?? PlantFaults.AddTo)(sim);
        for (int x = 2; x <= 4; x++) sim.Networks.AddSegment(new(x, 2, 5), sim.Networks.Catalog.KindId("wrapped_steam_pipe"));
        sim.Networks.AddNode(new NetworkNodeDef("source", 300, NetworkPortDef.Out("steam", 1) with { UpTo = pressure }), new(2, 2, 5)).Name = "source";
        var valve = PlantBuildTests.Put(sim, "steam_valve", new(5, 2, 5));
        for (int x = 6; x < 6 + pipe; x++) sim.Networks.AddSegment(new(x, 2, 5), sim.Networks.Catalog.KindId("wrapped_steam_pipe"));
        sim.Steps(100);
        return (sim, valve);
    }

    [Fact]
    public void LookJoint()
    {
        foreach (int pipe in new[] { 4, 8, 16 })
            foreach (var (by, every) in new[] { (1000, 1), (250, 10), (250, 50), (100, 20), (100, 50), (50, 20) })
            {
                var (sim, valve) = Joint(pipe: pipe);
                var node = sim.Machines.Of(valve)!.Node!;
                int most = 0, cold = 0;
                for (int i = 0; i < 1200; i++)
                {
                    if (i % every == 0) node.Opening += by;
                    sim.Steps(1);
                    most = Math.Max(most, Math.Abs(node.Flow(0)));
                    if (sim.Networks.ReadingOf(node, 1, NetworkQuantity.Temperature) < 80) cold = i;
                }
                output.WriteLine($"steam pipe {pipe}, opened by {by} every {every}: joint {sim.Machines.Faults.Value(valve, "leaking_joint")}, most flow {most}, cold for {cold} steps, leaking {node.Leaking}, behind {sim.Networks.Reading(node, 1)}");
            }
    }
}
