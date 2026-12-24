using Sim;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>Networks together with gas, heat, the turn clock and the world file.</summary>
public class NetworkCouplingTests(ITestOutputHelper output)
{
    private static NetworkNodeDef Source(string medium, int perStep) => new($"{medium} source", perStep, NetworkPortDef.Out(medium, 1));
    private static NetworkNodeDef Sink(string medium, int perStep) => new($"{medium} sink", perStep, NetworkPortDef.In(medium, 1));

    /// <summary>A stone box with a roof: inside cells run from 1 to <paramref name="size"/> − 2, y from 1 to <paramref name="height"/>.</summary>
    private static Simulation ClosedRoom(int size = 10, int height = 5, int ambient = -5)
    {
        var w = new World(MaterialTable.CreateDefault()) { AmbientTemperature = ambient };
        w.SetSolidBox(new(0, 0, 0), new(size - 1, height + 1, size - 1), w.Materials.Id("stone"));
        w.SetSolidBox(new(1, 1, 1), new(size - 2, height, size - 2), 0);
        return new Simulation(w);
    }

    private static void MaterialSteps(Simulation sim, int steps)
    {
        for (int i = 0; i < steps * Simulation.MaterialInterval; i++) sim.Step();
    }

    private static long Fill(World w, ushort mat)
    {
        long sum = 0;
        foreach (var chunk in w.Chunks.Values)
            for (int i = 0; i < Chunk.Volume; i++)
                if (chunk.FillMat[i] == mat) sum += chunk.FillAmt[i];
        return sum;
    }

    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    private static byte[] Bytes(NetworkSim net)
    {
        var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        net.Write(w);
        w.Flush();
        return ms.ToArray();
    }

    private static NetworkSim Loaded(NetworkSim from, NetworkCatalog catalog)
    {
        var net = new NetworkSim(catalog: catalog);
        net.Read(new BinaryReader(new MemoryStream(Bytes(from))));
        return net;
    }

    // ---- the turn clock ----

    [Fact]
    public void AnIdleTurnBasedWorldDoesNotAdvanceNetworks()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(11, 0, 11), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var agent = sim.Spawn("a", new(1, 1, 1));
        var net = sim.Networks;
        ushort wire = net.Catalog.AddKind(new NetworkKindDef("wire", "electricity"));
        for (int x = 3; x < 6; x++) net.AddSegment(new(x, 1, 8), wire);
        var source = net.AddNode(Source("electricity", 4), new(3, 1, 8));
        var lamp = net.AddNode(Sink("electricity", 4), new(5, 1, 8));

        for (int i = 0; i < 60; i++) sim.Step();
        Assert.Equal(10, net.Tick);

        sim.EnterTurnMode();
        while (sim.ActionInProgress) sim.Step(); // let whatever entering the mode started finish
        long tick = net.Tick, made = source.TotalCycles, used = lamp.TotalCycles;
        byte[] state = Bytes(net);
        for (int i = 0; i < 600; i++) sim.Step(); // the player thinks for ten seconds
        Assert.Equal(tick, net.Tick);
        Assert.Equal(made, source.TotalCycles);
        Assert.Equal(used, lamp.TotalCycles);
        Assert.Equal(state, Bytes(net));

        // An action moves the world on, networks included, on the same clock as the materials.
        Assert.True(sim.OrderMove(sim.ActiveAgent!, new(3, 1, 1)));
        long actionTicks = sim.ActionTicks;
        while (sim.ActionInProgress) sim.Step();
        long materialSteps = sim.ActionTicks / Simulation.MaterialInterval - actionTicks / Simulation.MaterialInterval;
        Assert.True(materialSteps > 0);
        Assert.Equal(tick + materialSteps, net.Tick);
        Assert.Same(agent, sim.ActiveAgent);
    }

    // ---- gas ----

    private static (Simulation Sim, NetworkNode Boiler, ushort Pipe) SteamRoom(int size, int ambient)
    {
        var sim = ClosedRoom(size, 5, ambient);
        var c = sim.Networks.Catalog;
        c.AddMedium(new NetworkMediumDef("steam") { Material = "steam" });
        ushort pipe = c.AddKind(new NetworkKindDef("steam pipe", "steam") { VolumePerCell = 10, LeakRate = 10 });
        for (int x = 1; x <= 3; x++) sim.Networks.AddSegment(new(x, 3, 1), pipe);
        var boiler = sim.Networks.AddNode(Source("steam", 8), new(1, 3, 1));
        return (sim, boiler, pipe);
    }

    [Fact]
    public void ABrokenSteamPipeFillsAClosedRoomAndEveryUnitIsAccountedFor()
    {
        // A hot boiler room, so the steam does not condense on the way.
        var (sim, boiler, pipe) = SteamRoom(size: 10, ambient: 80);
        var w = sim.World;
        var net = sim.Networks;
        ushort steam = w.Materials.Id("steam");

        MaterialSteps(sim, 20);
        Assert.Equal(30, net.NetworkStatsAt(new(1, 3, 1), pipe).Content);
        Assert.Equal(0, w.TotalGasFine(steam));

        Assert.True(net.DestroySegment(new(3, 3, 1), pipe));
        for (int i = 0; i < 300; i++)
        {
            MaterialSteps(sim, 1);
            var l = net.Ledger("steam");
            Assert.Equal(boiler.TotalCycles, net.Held("steam") + l.Leaked + l.Spilled);
            Assert.Equal(l.Leaked * World.GasScale, w.TotalGasFine(steam));
        }
        var ledger = net.Ledger("steam");
        output.WriteLine($"leaked {ledger.Leaked} units of steam, {w.GasCells().Count()} cells hold some");
        Assert.Equal(10, ledger.Spilled); // what was in the broken piece
        Assert.True(ledger.Leaked > 2000);
        Assert.Equal(8, boiler.LastCycles); // all of it goes out of the break
        Assert.True(w.GetGas(new(7, 4, 7), steam) > 0, "the steam reached the far corner");
        Assert.True(w.GasCells().Count() > 200);
    }

    [Fact]
    public void SteamThatFindsNoRoomStaysInThePipe()
    {
        // A cupboard of one cell beside the pipe: the break soon has nowhere to blow.
        var (sim, boiler, pipe) = SteamRoom(size: 10, ambient: 80);
        var w = sim.World;
        var net = sim.Networks;
        ushort steam = w.Materials.Id("steam"), stone = w.Materials.Id("stone");
        w.SetSolidBox(new(1, 1, 1), new(8, 5, 8), stone);
        Assert.Equal(0, net.SegmentCount); // buried pipes break
        foreach (var cell in new Int3[] { new(1, 3, 1), new(2, 3, 1), new(3, 3, 1), new(4, 3, 1) }) w.SetSolid(cell, 0);
        for (int x = 1; x <= 3; x++) Assert.True(net.AddSegment(new(x, 3, 1), pipe));
        MaterialSteps(sim, 10);
        net.DestroySegment(new(3, 3, 1), pipe); // leaves cells 3 and 4 for the steam

        for (int i = 0; i < 400; i++)
        {
            MaterialSteps(sim, 1);
            var l = net.Ledger("steam");
            Assert.Equal(boiler.TotalCycles, net.Held("steam") + l.Leaked + l.Spilled);
            Assert.Equal(l.Leaked * World.GasScale, w.TotalGasFine(steam));
        }
        Assert.Equal(0, boiler.LastCycles);
        Assert.Equal(0, net.NetworkStatsAt(new(1, 3, 1), pipe).Leaked);
        Assert.Equal(1000, net.NetworkStatsAt(new(1, 3, 1), pipe).Pressure);
        Assert.True(w.GetGas(new(3, 3, 1), steam) >= 250);
    }

    [Fact]
    public void AVentExtractsSmokeFromARoom()
    {
        var sim = ClosedRoom(8, 3);
        var w = sim.World;
        var net = sim.Networks;
        ushort smoke = w.Materials.Id("smoke");
        net.Catalog.AddMedium(new NetworkMediumDef("smoke") { Material = "smoke" });
        ushort duct = net.Catalog.AddKind(new NetworkKindDef("duct", "smoke"));
        for (int x = 2; x <= 5; x++)
        for (int z = 2; z <= 5; z++)
            w.SetGas(new(x, 1, z), smoke, 200);
        long before = w.TotalGasFine(smoke);

        // Smoke rises, so the vent sits under the ceiling.
        net.AddSegment(new(3, 3, 3), duct);
        var vent = net.AddNode(new NetworkNodeDef("vent", 30, NetworkPortDef.Intake("smoke", 1), NetworkPortDef.Out("smoke", 1)), new(3, 3, 3));
        var chimney = net.AddNode(Sink("smoke", 30), new(3, 3, 3));

        for (int i = 0; i < 400; i++)
        {
            MaterialSteps(sim, 1);
            Assert.Equal(before, w.TotalGasFine(smoke) + net.Ledger("smoke").Taken * World.GasScale);
            Assert.Equal(net.Ledger("smoke").Taken, chimney.TotalCycles + net.Held("smoke"));
        }
        long left = w.TotalGasFine(smoke);
        output.WriteLine($"smoke: {before / World.GasScale} units before, {left / World.GasScale} left, vent took {vent.TotalCycles}");
        Assert.True(left < before / 5, $"{left} of {before} still in the room");
    }

    // ---- heat ----

    [Fact]
    public void ARadiatorOnAHotWaterLoopMeltsTheSnowNextToIt()
    {
        var sim = ClosedRoom(9, 3);
        var w = sim.World;
        var net = sim.Networks;
        ushort snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        // Flow and return run through the same cells as two kinds.
        ushort flow = net.Catalog.AddKind(new NetworkKindDef("flow pipe", "hot water") { VolumePerCell = 5 });
        ushort back = net.Catalog.AddKind(new NetworkKindDef("return pipe", "cool water") { VolumePerCell = 5 });
        for (int x = 2; x <= 5; x++)
        {
            net.AddSegment(new(x, 1, 2), flow);
            net.AddSegment(new(x, 1, 2), back);
        }
        var heater = net.AddNode(new NetworkNodeDef("heater", 10, NetworkPortDef.In("cool water", 1), NetworkPortDef.Out("hot water", 1)), new(2, 1, 2));
        var radiator = net.AddNode(
            new NetworkNodeDef("radiator", 10, NetworkPortDef.In("hot water", 1), NetworkPortDef.Out("cool water", 1)) { HeatsTo = 70 },
            new(5, 1, 2));
        // Fill the loop: with water on both sides it circulates without a gap.
        Assert.Equal(10, heater.Add(0, 10));
        Assert.Equal(10, radiator.Add(0, 10));
        w.SetFill(new(5, 1, 3), snow, 150);
        w.SetFill(new(6, 1, 2), snow, 150);
        w.SetFill(new(6, 1, 3), snow, 150);

        MaterialSteps(sim, 3);
        Assert.True(radiator.Heating);
        Assert.Equal(1, sim.Air.Thermal.SourceCount);
        for (int i = 0; i < 600; i++)
        {
            MaterialSteps(sim, 1);
            Assert.Equal(20, net.Held("hot water") + net.Held("cool water")); // the loop loses nothing
            Assert.Equal(10, radiator.LastCycles);
        }
        output.WriteLine($"radiator cell {w.GetTemperature(new(5, 1, 2)):F1} °C, snow left {Fill(w, snow)}, water {Fill(w, water)}, radiator ran {radiator.TotalCycles} cycles");
        Assert.True(w.GetTemperature(new(5, 1, 2)) > 60);
        Assert.Equal(0, Fill(w, snow));
        Assert.True(Fill(w, water) > 0);

        // Heater off: the loop stops, the radiator stops being a heat source and the room cools.
        heater.Enabled = false;
        MaterialSteps(sim, 20);
        Assert.Equal(0, radiator.LastCycles);
        Assert.False(radiator.Heating);
        Assert.Equal(0, sim.Air.Thermal.SourceCount);
        float warm = w.GetTemperature(new(5, 1, 2));
        MaterialSteps(sim, 200);
        Assert.True(w.GetTemperature(new(5, 1, 2)) < warm - 10);

        // Running again and then taken away: the source goes with the node.
        heater.Enabled = true;
        MaterialSteps(sim, 20);
        Assert.Equal(1, sim.Air.Thermal.SourceCount);
        Assert.True(net.RemoveNode(radiator));
        Assert.Equal(0, sim.Air.Thermal.SourceCount);
    }

    [Fact]
    public void TwoHeatersOnOneCellKeepItsSourceWhileEitherRunsAndTheHotterOneWins()
    {
        var sim = ClosedRoom(9, 3);
        var w = sim.World;
        var net = sim.Networks;
        ushort main = net.Catalog.AddKind(new NetworkKindDef("gas main", "gas"));
        var cell = new Int3(4, 1, 4);
        net.AddSegment(cell, main);
        net.AddNode(Source("gas", 4), cell);
        NetworkNodeDef Burner(string name, int heatsTo) => new(name, 1, NetworkPortDef.In("gas", 1)) { HeatsTo = heatsTo };
        var small = net.AddNode(Burner("small burner", 60), cell);
        var large = net.AddNode(Burner("large burner", 90), cell); // steps second
        var thermal = sim.Air.Thermal;

        void Steps(int count, int sources, float? temperature = null)
        {
            for (int i = 0; i < count; i++)
            {
                // Checked after every single step: the source must not blink.
                MaterialSteps(sim, 1);
                Assert.Equal(sources, thermal.SourceCount);
                if (temperature is { } t && i > 0) Assert.Equal(t, w.GetTemperature(cell), 0.01f);
            }
        }

        MaterialSteps(sim, 5);
        Assert.True(small.Heating && large.Heating);
        Steps(10, sources: 1, temperature: 90); // the hotter of the two

        // The one that steps second goes off: the cell stays a source, now at the other's temperature.
        large.Enabled = false;
        Steps(10, sources: 1, temperature: 60);
        Assert.False(large.Heating);
        Assert.True(small.Heating);

        large.Enabled = true;
        Steps(10, sources: 1, temperature: 90);
        // And the one that steps first.
        small.Enabled = false;
        Steps(10, sources: 1, temperature: 90);
        large.Enabled = false;
        Steps(3, sources: 0);

        // Removing one of two running heaters leaves the source in place at once, without waiting for a step.
        small.Enabled = large.Enabled = true;
        Steps(5, sources: 1);
        Assert.True(net.RemoveNode(large));
        Assert.Equal(1, thermal.SourceCount);
        Steps(5, sources: 1, temperature: 60);
        Assert.True(net.RemoveNode(small));
        Assert.Equal(0, thermal.SourceCount);
    }

    [Fact]
    public void ABoilerWithoutHeatDoesNotRun()
    {
        var sim = ClosedRoom(9, 3);
        var w = sim.World;
        var net = sim.Networks;
        ushort pipe = net.Catalog.AddKind(new NetworkKindDef("water pipe", "feed water") { VolumePerCell = 10 });
        ushort steam = net.Catalog.AddKind(new NetworkKindDef("steam pipe", "boiler steam") { VolumePerCell = 10 });
        for (int x = 2; x <= 4; x++) net.AddSegment(new(x, 2, 4), pipe);
        net.AddSegment(new(4, 3, 4), steam);
        net.AddNode(Source("feed water", 5), new(2, 2, 4));
        // The firebox is the cell under the boiler.
        var boilerDef = new NetworkNodeDef("boiler", 5,
            NetworkPortDef.In("feed water", 1),
            NetworkPortDef.Out("boiler steam", 2) with { Offset = new Int3(0, 1, 0) })
        { NeedsHeat = 100, HeatOffset = new Int3(0, -1, 0) };
        var boiler = net.AddNode(boilerDef, new(4, 2, 4));
        var engine = net.AddNode(Sink("boiler steam", 10), new(4, 3, 4));

        MaterialSteps(sim, 60);
        Assert.Equal(0, boiler.TotalCycles);
        Assert.True(boiler.TooCold);
        Assert.Equal(boiler.Capacity(0), boiler.Level(0)); // water is there; it is the fire that is missing
        Assert.Equal(0, engine.TotalCycles);

        sim.Air.Thermal.SetSource(new(4, 1, 4), 400); // light the fire
        int lit = 0;
        while (boiler.LastCycles == 0 && lit < 300) { MaterialSteps(sim, 1); lit++; }
        output.WriteLine($"boiler started {lit} steps after the fire was lit, firebox at {w.GetTemperature(new(4, 1, 4)):F0} °C");
        Assert.InRange(lit, 1, 299);
        MaterialSteps(sim, 20);
        Assert.Equal(5, boiler.LastCycles);
        Assert.False(boiler.TooCold);
        Assert.Equal(10, engine.LastCycles);

        // The fire goes out: once the firebox has cooled below 100 °C the boiler stops again.
        sim.Air.Thermal.RemoveSource(new(4, 1, 4));
        int cooling = 0;
        while (boiler.LastCycles > 0 && cooling < 3000) { MaterialSteps(sim, 1); cooling++; }
        Assert.True(boiler.TooCold, "the boiler is still running long after the fire went out");
        Assert.True(w.GetTemperature(new(4, 1, 4)) < 100);

        // Without a world there is no temperature to meet.
        var bare = new NetworkSim();
        bare.Catalog.AddKind(new NetworkKindDef("water pipe", "feed water"));
        bare.AddSegment(new(0, 0, 0), 0);
        bare.AddNode(Source("feed water", 5), new(0, 0, 0));
        var cold = bare.AddNode(boilerDef, new(0, 0, 0));
        for (int i = 0; i < 10; i++) bare.Step();
        Assert.Equal(0, cold.TotalCycles);
        Assert.True(cold.TooCold);
    }

    // ---- loading against a catalog that has changed ----

    private static NetworkCatalog PipeCatalog(int volume, params NetworkNodeDef[] nodes)
    {
        var c = new NetworkCatalog();
        c.AddKind(new NetworkKindDef("pipe", "water") { VolumePerCell = volume, Capacity = 120, LeakRate = 9 });
        foreach (var node in nodes) c.AddNode(node);
        return c;
    }

    private static void AssertWithinBounds(NetworkSim net)
    {
        foreach (var n in net.Networks)
        {
            Assert.InRange(n.Content, 0, n.Volume);
            Assert.True(n.Supplied >= 0 && n.Delivered >= 0 && n.Charged >= 0 && n.Discharged >= 0 && n.Lost >= 0);
        }
        foreach (var node in net.Nodes)
        {
            Assert.InRange(node.LastCycles, 0, node.Def.MaxCycles);
            for (int p = 0; p < node.PortCount; p++) Assert.InRange(node.Level(p), 0, node.Capacity(p));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AKindThatHoldsLessThanWhenSavedSpillsTheExcess(bool withProducer)
    {
        var well = new NetworkNodeDef("well", 50, NetworkPortDef.Out("water", 1));
        var tap = new NetworkNodeDef("tap", 1, NetworkPortDef.In("water", 1));
        var a = new NetworkSim(catalog: PipeCatalog(40));
        for (int x = 0; x < 10; x++) a.AddSegment(new(x, 0, 0), 0);
        var node = a.AddNode(well, new(0, 0, 0));
        for (int i = 0; i < 30; i++) a.Step();
        if (!withProducer) a.RemoveNode(node);
        a.AddNode(tap, new(9, 0, 0));
        Assert.Equal(400, a.NetworkStatsAt(new(0, 0, 0), 0).Content);
        long held = a.Held("water"), spilled = a.Ledger("water").Spilled;

        // The same save, read by a game whose pipes now hold 10 a cell instead of 40.
        var b = Loaded(a, PipeCatalog(10, well, tap));
        Assert.Equal(100, b.NetworkStatsAt(new(0, 0, 0), 0).Content);
        Assert.Equal(spilled + 300, b.Ledger("water").Spilled);
        Assert.Equal(held + spilled, b.Held("water") + b.Ledger("water").Spilled);
        AssertWithinBounds(b);

        long before = b.Held("water") + b.Ledger("water").Spilled;
        long made = b.Nodes.Where(n => n.Def == well).Sum(n => n.TotalCycles), used = b.Nodes.Where(n => n.Def == tap).Sum(n => n.TotalCycles);
        for (int i = 0; i < 50; i++)
        {
            b.Step();
            AssertWithinBounds(b);
            long madeNow = b.Nodes.Where(n => n.Def == well).Sum(n => n.TotalCycles), usedNow = b.Nodes.Where(n => n.Def == tap).Sum(n => n.TotalCycles);
            Assert.Equal(before + (madeNow - made) - (usedNow - used), b.Held("water") + b.Ledger("water").Spilled);
        }
        Assert.Equal(1, b.Nodes[^1].LastCycles);
    }

    [Fact]
    public void AnOverfullPipeNeverAsksProducersForLessThanNothing()
    {
        // The second guard behind the clamp on reading. Content above the volume cannot be reached
        // through the API, so it is forced in here.
        var well = new NetworkNodeDef("well", 50, NetworkPortDef.Out("water", 1));
        var net = new NetworkSim(catalog: PipeCatalog(10));
        for (int x = 0; x < 10; x++) net.AddSegment(new(x, 0, 0), 0);
        var node = net.AddNode(well, new(0, 0, 0));
        for (int i = 0; i < 10; i++) net.Step();
        Assert.Equal(100, net.NetworkStatsAt(new(0, 0, 0), 0).Content);
        var nets = (System.Collections.IList)typeof(NetworkSim)
            .GetField("_nets", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(net)!;
        ((NetworkSim.Net)nets[0]!).Content = 400;

        net.Step();
        var stats = net.NetworkStatsAt(new(0, 0, 0), 0);
        Assert.Equal(0, stats.Supplied);
        Assert.Equal(100, stats.Content);
        Assert.Equal(300, stats.Lost); // the excess is booked, not hidden
        Assert.Equal(300, net.Ledger("water").Lost);
        Assert.Equal(50, node.Level(0));
        Assert.Equal(0, node.LastCycles);
        AssertWithinBounds(net);
    }

    [Fact]
    public void AStoreOrBufferThatHoldsLessThanWhenSavedSpillsTheExcess()
    {
        NetworkNodeDef Tank(int capacity) => new("tank", 0, NetworkPortDef.Store("water", capacity));
        NetworkNodeDef Well(int perStep) => new("well", perStep, NetworkPortDef.Out("water", 1));
        var a = new NetworkSim(catalog: PipeCatalog(10));
        for (int x = 0; x < 3; x++) a.AddSegment(new(x, 0, 0), 0);
        var well = a.AddNode(Well(40), new(0, 0, 0));
        var tank = a.AddNode(Tank(500), new(2, 0, 0));
        for (int i = 0; i < 40; i++) a.Step();
        Assert.Equal(500, tank.Level(0));
        Assert.Equal(40, well.Level(0));
        long held = a.Held("water");

        var b = Loaded(a, PipeCatalog(10, Well(15), Tank(120)));
        Assert.Equal(120, b.Nodes[1].Level(0));
        Assert.Equal(15, b.Nodes[0].Level(0));
        Assert.Equal(15, b.Nodes[0].Throttle);
        Assert.Equal(380 + 25, b.Ledger("water").Spilled);
        Assert.Equal(held, b.Held("water") + b.Ledger("water").Spilled);
        for (int i = 0; i < 20; i++)
        {
            b.Step();
            AssertWithinBounds(b);
        }
    }

    [Fact]
    public void ANodeWhoseDefinitionIsGoneIsDroppedAndWhatItHeldIsSpilled()
    {
        var well = new NetworkNodeDef("well", 20, NetworkPortDef.Out("water", 1));
        var tank = new NetworkNodeDef("tank", 0, NetworkPortDef.Store("water", 300));
        var tap = new NetworkNodeDef("tap", 5, NetworkPortDef.In("water", 1));
        var a = new NetworkSim(catalog: PipeCatalog(10));
        for (int x = 0; x < 4; x++) a.AddSegment(new(x, 0, 0), 0);
        a.AddNode(well, new(0, 0, 0));
        var oldTank = a.AddNode(tank, new(1, 0, 0));
        a.AddNode(tap, new(3, 0, 0));
        for (int i = 0; i < 30; i++) a.Step();
        long held = a.Held("water");
        Assert.True(oldTank.Level(0) > 100);

        // This version of the game has no tank any more.
        var b = Loaded(a, PipeCatalog(10, well, tap));
        Assert.Equal(1, b.NodesDroppedOnRead);
        Assert.Equal(new[] { "well", "tap" }, b.Nodes.Select(n => n.Def.Name));
        Assert.Equal(new[] { 0, 2 }, b.Nodes.Select(n => n.Id)); // the others keep their ids
        Assert.Equal(oldTank.Level(0), b.Ledger("water").Spilled);
        Assert.Equal(held, b.Held("water") + b.Ledger("water").Spilled);
        Assert.Equal(4, b.SegmentCount);
        for (int i = 0; i < 20; i++)
        {
            b.Step();
            AssertWithinBounds(b);
        }
        Assert.Equal(5, b.Nodes[1].LastCycles);
        Assert.Equal(3, b.AddNode(tap, new(2, 0, 0)).Id); // new ids go on from where the save was

        // A segment kind that is gone takes its pipes with it, and what was in them is spilled.
        var noPipes = new NetworkCatalog();
        noPipes.AddKind(new NetworkKindDef("hose", "water"));
        noPipes.AddNode(well);
        noPipes.AddNode(tank);
        noPipes.AddNode(tap);
        var c = Loaded(a, noPipes);
        Assert.Equal(0, c.SegmentCount);
        Assert.Equal(4, c.SegmentsDroppedOnRead);
        Assert.Equal(3, c.Nodes.Count);
        Assert.Equal(held, c.Held("water") + c.Ledger("water").Spilled);
        for (int i = 0; i < 20; i++) c.Step();
        AssertWithinBounds(c);
        Assert.True(c.AddSegment(new(0, 0, 0), 0)); // the freed ids are in order
        AssertWithinBounds(Loaded(c, noPipes));
    }

    [Fact]
    public void ANodeWhoseDefinitionChangedKeepsOnlyWhatStillFitsItsPorts()
    {
        var mixer = new NetworkNodeDef("mixer", 10, NetworkPortDef.In("water", 2), NetworkPortDef.In("oil", 1), NetworkPortDef.Out("paint", 1));
        var a = new NetworkSim(catalog: PipeCatalog(10));
        var node = a.AddNode(mixer, new(0, 0, 0));
        node.Add(0, 20);
        node.Add(1, 7);
        node.Add(2, 4);

        // Now: more water per cycle, the second port takes solvent instead of oil, and there is no output port.
        var changed = new NetworkNodeDef("mixer", 4, NetworkPortDef.In("water", 3), NetworkPortDef.In("solvent", 1));
        var catalog = PipeCatalog(10, changed);
        var b = Loaded(a, catalog);
        var loaded = Assert.Single(b.Nodes);
        Assert.Equal(0, b.NodesDroppedOnRead);
        Assert.Equal(12, loaded.Level(0)); // capacity is now 3 × 4
        Assert.Equal(0, loaded.Level(1));
        Assert.Equal(8, b.Ledger("water").Spilled);
        Assert.Equal(7, b.Ledger("oil").Spilled);
        Assert.Equal(4, b.Ledger("paint").Spilled);
        Assert.Equal(4, loaded.Throttle);
        for (int i = 0; i < 5; i++) b.Step();
        AssertWithinBounds(b);
    }

    [Fact]
    public void WaterIsConservedWhileTheWorldIsDugUpAndPipesBreak()
    {
        int breaks = 0, loads = 0;
        long moved = 0;
        for (int seed = 0; seed < 6; seed++)
        {
            var random = new Random(seed);
            var w = new World(MaterialTable.CreateDefault());
            ushort stone = w.Materials.Id("stone"), water = w.Materials.Id("water");
            w.SetSolidBox(new(0, 0, 0), new(20, 9, 20), stone);
            w.SetSolidBox(new(1, 1, 1), new(19, 9, 19), 0);
            for (int x = 1; x < 20; x++)
            for (int z = 1; z < 20; z++)
                w.SetFill(new(x, 1, z), water, 180);
            var mats = new MaterialSim(w);
            var catalog = new NetworkCatalog();
            catalog.AddMedium(new NetworkMediumDef("water") { Material = "water" });
            ushort pipe = catalog.AddKind(new NetworkKindDef("pipe", "water") { VolumePerCell = 40, Capacity = 120, LeakRate = 9 });
            var net = new NetworkSim(w, mats, catalog);
            net.SegmentDestroyed += _ => breaks++;
            for (int x = 3; x < 17; x++)
            {
                net.AddSegment(new(x, 4, 10), pipe);
                net.AddSegment(new(10, 4, x), pipe);
            }
            var pump = new NetworkNodeDef("pump", 30, NetworkPortDef.Intake("water", 1) with { Offset = new(0, -3, 0) }, NetworkPortDef.Out("water", 1));
            var outlet = new NetworkNodeDef("outlet", 20, NetworkPortDef.In("water", 1), NetworkPortDef.Outlet("water", 1));
            var tank = new NetworkNodeDef("tank", 0, NetworkPortDef.Store("water", 900, 25));
            net.AddNode(pump, new(3, 4, 10));
            net.AddNode(outlet, new(16, 4, 10));
            net.AddNode(tank, new(10, 4, 3));
            net.AddNode(outlet, new(10, 4, 16));

            // Leaks land in the world as water, so only spills and losses leave the count.
            long Total() => Fill(w, water) + net.Held("water") + net.Ledger("water").Spilled + net.Ledger("water").Lost;
            long before = Total();
            for (int i = 0; i < 400; i++)
            {
                if (random.Next(6) == 0)
                {
                    int along = random.Next(3, 17);
                    var cell = random.Next(2) == 0 ? new Int3(along, 4, 10) : new Int3(10, 4, along);
                    if (random.Next(2) == 0)
                    {
                        if (w.GetFill(cell).Amt == 0) w.SetSolid(cell, stone); // a rockfall onto the pipe
                    }
                    else
                    {
                        w.SetSolid(cell, 0);
                        net.AddSegment(cell, pipe); // dug out and mended
                    }
                    if (random.Next(5) == 0) net.SetClosed(cell, pipe, random.Next(2) == 0);
                }
                net.Step();
                mats.Step();
                Assert.True(Total() == before, $"seed {seed} step {i}: {Total()} instead of {before}");
                AssertWithinBounds(net);

                if (i % 125 == 60)
                {
                    // A copy read from here writes the same bytes, and two copies stay in step.
                    loads++;
                    var one = Loaded(net, catalog);
                    var two = Loaded(net, catalog);
                    Assert.Equal(Bytes(net), Bytes(one));
                    for (int k = 0; k < 20; k++) { one.Step(); two.Step(); }
                    Assert.Equal(Bytes(one), Bytes(two));
                }
            }
            moved += net.Ledger("water").Emitted + net.Ledger("water").Leaked;
        }
        output.WriteLine($"{breaks} pipes broken, {moved} units of water moved, {loads} reloads");
        Assert.True(breaks > 50);
        Assert.True(moved > 2_000);
    }

    // ---- the world file ----

    /// <summary>What a game registers at start-up, for a new world and a loaded one alike.</summary>
    private static void Define(NetworkCatalog c)
    {
        c.AddMedium(new NetworkMediumDef("water") { Material = "water" });
        c.AddMedium(new NetworkMediumDef("steam") { Material = "steam" });
        c.AddKind(new NetworkKindDef("water pipe", "water") { VolumePerCell = 20, LeakRate = 30 });
        c.AddKind(new NetworkKindDef("steam pipe", "steam") { VolumePerCell = 10, LossPerCell = 150, LeakRate = 10 });
        c.AddKind(new NetworkKindDef("heating pipe", "hot water") { VolumePerCell = 5 });
        c.AddNode(new NetworkNodeDef("pump", 20, NetworkPortDef.Intake("water", 1), NetworkPortDef.Out("water", 1) with { Offset = new Int3(0, 2, 0) }));
        c.AddNode(new NetworkNodeDef("spout", 20, NetworkPortDef.In("water", 1), NetworkPortDef.Outlet("water", 1) with { Offset = new Int3(0, -1, 0) }));
        c.AddNode(new NetworkNodeDef("steam source", 8, NetworkPortDef.Out("steam", 1)));
        c.AddNode(new NetworkNodeDef("hot water source", 3, NetworkPortDef.Out("hot water", 1)));
        c.AddNode(new NetworkNodeDef("radiator", 3, NetworkPortDef.In("hot water", 1)) { HeatsTo = 70 });
        c.AddNode(new NetworkNodeDef("tank", 0, NetworkPortDef.Store("water", 300, 10)));
    }

    private static NetworkNodeDef Def(NetworkSim net, string name)
    {
        Assert.True(net.Catalog.TryNode(name, out var def));
        return def!;
    }

    /// <summary>
    /// Two basins under one roof with a pumped pipe between them, a steam pipe that will break,
    /// and a radiator beside a snow drift.
    /// </summary>
    private static Simulation Plant(bool populate)
    {
        var w = new World(MaterialTable.CreateDefault());
        var sim = new Simulation(w);
        if (!populate) return sim;

        ushort stone = w.Materials.Id("stone"), water = w.Materials.Id("water"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(13, 7, 7), stone);
        w.SetSolidBox(new(1, 3, 1), new(12, 6, 6), 0); // the hall above
        w.SetSolidBox(new(1, 1, 1), new(4, 2, 4), 0);  // basin A
        w.SetSolidBox(new(7, 1, 1), new(10, 2, 4), 0); // basin B
        for (int z = 1; z <= 4; z++)
        for (int x = 1; x <= 4; x++)
            w.SetFill(new(x, 1, z), water, 200);
        w.SetFill(new(11, 3, 5), snow, 180);
        w.SetFill(new(12, 3, 6), snow, 180);

        var net = sim.Networks;
        Define(net.Catalog);
        ushort pipe = net.Catalog.KindId("water pipe"), steam = net.Catalog.KindId("steam pipe"), heating = net.Catalog.KindId("heating pipe");
        for (int x = 1; x <= 8; x++) net.AddSegment(new(x, 3, 1), pipe);
        net.AddNode(Def(net, "pump"), new(1, 1, 1));
        net.AddNode(Def(net, "spout"), new(8, 3, 1));
        net.AddNode(Def(net, "tank"), new(4, 3, 1));
        for (int x = 2; x <= 9; x++) net.AddSegment(new(x, 5, 5), steam);
        net.AddNode(Def(net, "steam source"), new(2, 5, 5));
        for (int z = 3; z <= 6; z++) net.AddSegment(new(12, 3, z), heating);
        net.AddNode(Def(net, "hot water source"), new(12, 3, 3));
        net.AddNode(Def(net, "radiator"), new(12, 3, 6));
        return sim;
    }

    private static void RunPlant(Simulation sim, int from, int to)
    {
        var net = sim.Networks;
        for (int step = from; step < to; step++)
        {
            switch (step)
            {
                case 30: Assert.True(net.DestroySegment(new(6, 5, 5), net.Catalog.KindId("steam pipe"))); break; // the steam pipe bursts
                case 70: Assert.True(net.SetClosed(new(5, 3, 1), net.Catalog.KindId("water pipe"), true)); break;
                case 110: Assert.True(net.SetClosed(new(5, 3, 1), net.Catalog.KindId("water pipe"), false)); break;
                case 130: sim.World.SetSolid(new(3, 3, 1), sim.World.Materials.Id("stone")); break;                 // a rockfall breaks the water pipe
            }
            for (int i = 0; i < Simulation.MaterialInterval; i++) sim.Step();
        }
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(20, 60)]
    [InlineData(45, 90)]
    [InlineData(100, 80)]
    [InlineData(160, 60)]
    public void ASavedWorldWithNetworksContinuesExactlyAsIfNothingHadHappened(int before, int after)
    {
        var straight = Plant(populate: true);
        RunPlant(straight, 0, before + after);

        var first = Plant(populate: true);
        RunPlant(first, 0, before);
        byte[] save = Saved(first.World);

        var resumed = Plant(populate: false);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(save));
        // The networks arrive with the world but are only read once the game has defined its kinds and machines.
        Assert.True(resumed.Networks.HasPendingState);
        Assert.Equal(0, resumed.Networks.SegmentCount);
        Assert.Equal(save, Saved(resumed.World)); // saving before that loses nothing
        Define(resumed.Networks.Catalog);
        resumed.Networks.LoadPendingState();
        Assert.False(resumed.Networks.HasPendingState);
        Assert.Equal(first.Networks.Segments.ToList(), resumed.Networks.Segments.ToList());
        RunPlant(resumed, before, before + after);

        var net = straight.Networks;
        Assert.Equal(net.Tick, resumed.Networks.Tick);
        Assert.Equal(net.Networks.ToList(), resumed.Networks.Networks.ToList());
        Assert.Equal(net.Nodes.Select(n => (n.Id, n.LastCycles, n.TotalCycles, n.Heating)).ToList(),
            resumed.Networks.Nodes.Select(n => (n.Id, n.LastCycles, n.TotalCycles, n.Heating)).ToList());
        Assert.Equal(straight.Air.Thermal.SourceCount, resumed.Air.Thermal.SourceCount);
        // Cell for cell, and every state block including the networks.
        Assert.Equal(Saved(straight.World), Saved(resumed.World));

        if (before + after >= 100)
        {
            // The scene really does exercise the coupling.
            Assert.True(net.Ledger("water").Taken > 0 && net.Ledger("water").Emitted > 0);
            Assert.True(net.Ledger("steam").Leaked > 0);
            Assert.True(net.Nodes.Single(n => n.Def.Name == "radiator").TotalCycles > 0);
        }
    }

    [Fact]
    public void SavedNetworksAreReadOnTheNextStepIfNobodyAsksEarlier()
    {
        var first = Plant(populate: true);
        RunPlant(first, 0, 50);
        byte[] save = Saved(first.World);

        // Loaded into a bare world: the block waits there until the simulation's networks are first used.
        var world = new World(MaterialTable.CreateDefault());
        WorldSerializer.LoadInto(world, new MemoryStream(save));
        Assert.Equal(save, Saved(world));
        var resumed = new Simulation(world);
        Define(resumed.Networks.Catalog);
        Assert.True(resumed.Networks.HasPendingState);
        // Editing before the saved state is in would be lost, so it is refused.
        Assert.Throws<InvalidOperationException>(() => resumed.Networks.AddSegment(new(1, 3, 2), 0));

        RunPlant(first, 50, 120);
        RunPlant(resumed, 50, 120);
        Assert.False(resumed.Networks.HasPendingState);
        Assert.Equal(first.Networks.SegmentCount, resumed.Networks.SegmentCount);
        Assert.Equal(Saved(first.World), Saved(resumed.World));
    }

    [Fact]
    public void LoadingAWorldWithoutNetworksEmptiesTheOnesThatWereThere()
    {
        var plain = new World(MaterialTable.CreateDefault());
        plain.SetSolidBox(new(0, 0, 0), new(7, 0, 7), plain.Materials.Id("stone"));
        byte[] save = Saved(plain);

        var sim = Plant(populate: true);
        RunPlant(sim, 0, 40);
        Assert.True(sim.Networks.SegmentCount > 0 && sim.Air.Thermal.SourceCount > 0);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(save));
        Assert.Equal(0, sim.Networks.SegmentCount);
        Assert.Empty(sim.Networks.Nodes);
        Assert.False(sim.Networks.HasPendingState);
        Assert.Equal(0, sim.Air.Thermal.SourceCount);
        for (int i = 0; i < 60; i++) sim.Step();
        Assert.Equal(0, sim.Networks.NetworkCount);
    }
}
