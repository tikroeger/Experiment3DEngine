using Sim;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>What the machines of <see cref="PlantKit"/> achieve, one at a time.</summary>
public class PlantMachineTests(ITestOutputHelper output)
{
    /// <summary>A closed room of stone, 1 to 8 along x and z, 1 to 4 high.</summary>
    private static Simulation Room(int ambient = 15)
    {
        var w = new World(PlantTests.Materials()) { AmbientTemperature = ambient };
        w.SetSolidBox(new(0, 0, 0), new(9, 5, 9), w.Materials.Id("stone"));
        w.SetSolidBox(new(1, 1, 1), new(8, 4, 8), 0);
        var sim = new Simulation(w);
        PlantKit.AddTo(sim.Networks.Catalog);
        return sim;
    }

    private static NetworkNode Set(NetworkSim net, string machine, Int3 at, int opening = 1000)
    {
        Assert.True(net.Catalog.TryNode(machine, out var def));
        var node = net.AddNode(def!, at);
        node.Opening = opening;
        return node;
    }

    private static ushort Lay(NetworkSim net, string kind, params Int3[] cells)
    {
        ushort id = net.Catalog.KindId(kind);
        foreach (var cell in cells) Assert.True(net.AddSegment(cell, id));
        return id;
    }

    private static void Steps(Simulation sim, int n) => PlantTests.Steps(sim, n);

    /// <summary>An engine or turbine between dry steam kept at a pressure, an exhaust kept empty, and a load on its shaft.</summary>
    private static (NetworkSim Net, NetworkNode Machine, ushort Shaft) Bench(string machine, int pressure)
    {
        var net = new NetworkSim();
        PlantKit.AddTo(net.Catalog);
        Lay(net, "wrapped_steam_pipe", new(0, 0, 0), new(-1, 0, 0), new(-2, 0, 0));
        ushort shaft = Lay(net, "shaft", new(2, 0, 0), new(3, 0, 0));
        Lay(net, "steam_pipe", new(1, 1, 0), new(1, 2, 0), new(1, 3, 0), new(1, 4, 0));
        net.AddNode(new NetworkNodeDef("steam", 200, NetworkPortDef.Out("steam", 1) with { UpTo = pressure }), new(-2, 0, 0));
        net.AddNode(new NetworkNodeDef("drain", 200, NetworkPortDef.In("water", 1)), new(0, 0, 0));
        net.AddNode(new NetworkNodeDef("away", 200, NetworkPortDef.In("steam", 1)), new(1, 3, 0));
        net.AddNode(new NetworkNodeDef("away_water", 200, NetworkPortDef.In("water", 1)), new(1, 4, 0));
        net.AddNode(new NetworkNodeDef("load", 200, NetworkPortDef.In("rotation", 1) with { From = 200, Full = 300 }), new(3, 0, 0));
        return (net, Set(net, machine, new(1, 0, 0)), shaft);
    }

    [Fact]
    public void ATurbineGivesMoreForItsSteamThanAnEngineButOnlyAtHighPressureAndSlowly()
    {
        (long PerSteam, int Half, long Work) Try(string machine, int pressure)
        {
            var (net, node, shaft) = Bench(machine, pressure);
            int half = -1;
            for (int i = 0; i < 600; i++)
            {
                net.Step();
                if (half < 0 && net.StateAt(new(2, 0, 0), shaft).Speed >= 150) half = i;
            }
            long work = node.TotalCycles * node.Def.Ports[1].Amount;
            return (node.TotalCycles == 0 ? 0 : 100 * work / (node.TotalCycles * node.Def.Ports[0].Amount), half, work);
        }
        var engine = Try("engine", 900);
        var turbine = Try("turbine", 900);
        var low = (Engine: Try("engine", 300), Turbine: Try("turbine", 300));
        output.WriteLine($"9 bar: engine {engine}, turbine {turbine}; 3 bar: {low}");
        Assert.Equal((250, 400), (engine.PerSteam, turbine.PerSteam));
        Assert.True(turbine.Work > engine.Work);
        Assert.True(2 * turbine.Half > 3 * engine.Half && turbine.Half < 300);
        Assert.True(low.Engine.Work > 1000 && low.Turbine.Work == 0);
    }

    [Fact]
    public void ARadiatorWarmsARoomInAMinuteAndMuchMoreThanTheBarePipeItReplaces()
    {
        float Warmth(string? kind)
        {
            var sim = Room(5);
            var net = sim.Networks;
            if (kind != null)
            {
                Lay(net, "wrapped_steam_pipe", new(2, 1, 1), new(3, 1, 1));
                net.AddNode(new NetworkNodeDef("steam", 60, NetworkPortDef.Out("steam", 1) with { UpTo = 200 }), new(2, 1, 1));
                if (kind == "radiator")
                {
                    Lay(net, "wrapped_steam_pipe", new Int3(4, 1, 1));
                    net.Catalog.AddNode(PlantKit.Fitting("in", "steam", "wrapped_steam_pipe", kind, 20));
                }
                Lay(net, kind, new(4, 1, 1), new(5, 1, 1), new(6, 1, 1)); // the bare pipe is a variant of the wrapped one and joins it
                if (kind == "radiator") Set(net, "in", new(4, 1, 1));
                Set(net, "steam_trap", new(7, 1, 1));
            }
            Steps(sim, 600);
            return sim.World.GetTemperatureUnits(new(4, 2, 5)) / (float)World.TemperatureScale;
        }
        float none = Warmth(null), pipe = Warmth("steam_pipe"), radiator = Warmth("radiator");
        output.WriteLine($"after 60 s: {none:0.0}° without, {pipe:0.0}° bare pipe, {radiator:0.0}° radiator");
        Assert.InRange(radiator, 15, 35);
        Assert.True(radiator - none > 2 * (pipe - none));
    }

    [Fact]
    public void ASteamTrapKeepsARadiatorWorking()
    {
        (int Level, float Celsius) After(bool trap)
        {
            var sim = Room(5);
            var net = sim.Networks;
            ushort radiator = Lay(net, "radiator", new(4, 1, 1), new(5, 1, 1), new(6, 1, 1));
            net.AddNode(new NetworkNodeDef("steam", 20, NetworkPortDef.Out("steam", 1) with { UpTo = 200 }), new(4, 1, 1));
            if (trap) Set(net, "steam_trap", new(7, 1, 1));
            Steps(sim, 900);
            var state = net.StateAt(new(4, 1, 1), radiator);
            return (state.Level, state.Celsius);
        }
        var (with, without) = (After(true), After(false));
        output.WriteLine($"after 90 s with trap {with}, without {without}");
        Assert.True(with.Level < 150 && with.Celsius > 90);
        Assert.True(without.Level > 900 && without.Celsius < with.Celsius - 20);
    }

    [Fact]
    public void AWellLiftsWaterOutOfTheWorldAsHighAsItReachesAndNotMoreThanThereIs()
    {
        var sim = Room();
        var (w, net) = (sim.World, sim.Networks);
        ushort water = w.Materials.Id("water");
        w.SetSolid(new(4, 0, 4), 0);
        w.SetSolid(new(4, -1, 4), w.Materials.Id("stone"));
        foreach (var side in new[] { new Int3(3, 0, 4), new(5, 0, 4), new(4, 0, 3), new(4, 0, 5) }) Assert.True(w.IsFullSolid(side));
        w.SetFill(new(4, 0, 4), water, 200);
        ushort pipe = Lay(net, "water_pipe", new(4, 1, 4), new(4, 2, 4), new(4, 3, 4), new(4, 4, 4), new(5, 4, 4), new(6, 4, 4));
        var well = Set(net, "well", new(4, 1, 4));
        Steps(sim, 20);
        long early = well.TotalCycles;
        Steps(sim, 200);
        var state = net.StateAt(new(4, 1, 4), pipe);
        output.WriteLine($"{early} in 2 s, {well.TotalCycles} in 22 s; {state}");
        Assert.InRange(early, 120, 160); // 8 a step
        Assert.InRange(state.Pressure, 170, 215); // what it reaches: 2 bar
        Assert.Equal(200, w.GetFill(new(4, 0, 4)).Item2 + state.Liquid + well.Level(0) + well.Level(1));

        // With somebody drawing on it, it runs dry and stops, and no unit is made.
        net.AddNode(new NetworkNodeDef("draw", 5, NetworkPortDef.In("water", 1)), new(6, 4, 4));
        Steps(sim, 200);
        Assert.Equal(0, w.GetFill(new(4, 0, 4)).Item2);
        Assert.InRange(well.TotalCycles, 192, 200);
    }

    [Fact]
    public void ATapFillsABasinInFrontOfItUntilItIsShut()
    {
        var sim = Room();
        var (w, net) = (sim.World, sim.Networks);
        ushort pipe = Lay(net, "water_pipe", new(4, 1, 4), new(5, 1, 4), new(6, 1, 4));
        net.Put(new(4, 1, 4), pipe, "water", 100);
        var tap = Set(net, "tap", new(4, 1, 4), 0);
        Steps(sim, 20);
        Assert.Equal(0, net.Ledger("water").Emitted);
        tap.Opening = 500;
        Steps(sim, 10);
        long half = net.Ledger("water").Emitted;
        tap.Opening = 1000;
        Steps(sim, 5);
        long full = net.Ledger("water").Emitted - half;
        tap.Opening = 0;
        Steps(sim, 2);
        long shut = net.Ledger("water").Emitted;
        Steps(sim, 20);
        output.WriteLine($"half open {half} in 1 s, open {full} in half a second");
        Assert.InRange(half, 32, 44);
        Assert.InRange(full, 32, 44);
        Assert.Equal(shut, net.Ledger("water").Emitted);
        Assert.Equal(100, shut + net.StateAt(new(4, 1, 4), pipe).Liquid + tap.Level(0) + tap.Level(1));
    }

    [Fact]
    public void AWhistleSoundsWhileItIsOpenAndCostsTheBoilerLittle()
    {
        var sim = Room();
        var net = sim.Networks;
        ushort boiler = Lay(net, "boiler", new(3, 1, 4), new(4, 1, 4), new(5, 1, 4));
        net.Put(new(3, 1, 4), boiler, "water", 700, 250);
        var whistle = Set(net, "whistle", new(4, 1, 4), 0);
        Steps(sim, 5);
        int before = net.StateAt(new(3, 1, 4), boiler).Pressure;
        Assert.InRange(before, 300, 1100);
        Assert.Equal(0, whistle.Flow(0));
        whistle.Opening = 1000;
        for (int i = 0; i < 30; i++)
        {
            Steps(sim, 1);
            Assert.Equal(6, whistle.Flow(0));
        }
        whistle.Opening = 0;
        Steps(sim, 1);
        Assert.Equal(0, whistle.Flow(0));
        int after = net.StateAt(new(3, 1, 4), boiler).Pressure;
        output.WriteLine($"3 s of whistle: {before} to {after}");
        Assert.InRange(after, before * 85 / 100, before);
        Assert.Equal(180, net.Ledger("steam").Leaked);
    }
}
