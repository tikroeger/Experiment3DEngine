using Sim;

namespace Sim.Tests;

/// <summary>Networks with temperature, pressure and speed (DESIGN.md, section 29), a piece at a time.</summary>
public class NetworkPhysicsTests
{
    private static NetworkSim Net(World? world = null, MaterialSim? materials = null, params NetworkKindDef[] own)
    {
        var net = new NetworkSim(world, materials);
        net.Catalog.AddSubstance(SubstanceDef.Water);
        foreach (var kind in own) net.Catalog.AddKind(kind);
        PlantKit.AddTo(net.Catalog);
        return net;
    }

    private static ushort Lay(NetworkSim net, string kind, Int3 from, int along = 1, Axis axis = Axis.X)
    {
        ushort id = net.Catalog.KindId(kind);
        for (int i = 0; i < along; i++) Assert.True(net.AddSegment(from + (axis == Axis.X ? new Int3(i, 0, 0) : axis == Axis.Y ? new Int3(0, i, 0) : new Int3(0, 0, i)), id));
        return id;
    }

    private static readonly NetworkNodeDef Fire = new("fire", 1, NetworkPortDef.Out("heat", 400));
    private static NetworkNodeDef Source(string medium, int rate, int upTo = 0) => new($"{medium} source {rate} {upTo}", rate, NetworkPortDef.Out(medium, 1) with { UpTo = upTo });
    private static NetworkNodeDef Sink(string medium, int rate, int from = 0, int full = 0) => new($"{medium} sink {rate} {from}", rate, NetworkPortDef.In(medium, 1) with { From = from, Full = full });

    private static void Steps(NetworkSim net, int n)
    {
        for (int i = 0; i < n; i++) net.Step();
    }

    private static void Books(NetworkSim net)
    {
        var b = net.HeatBooks;
        Assert.Equal(b.Held, b.Fired + b.Brought - b.Worked - b.ToRooms - b.Vented);
    }

    /// <summary>A stone box around an open room, 1 to 8 along x and z, 1 to 4 high.</summary>
    private static Simulation Room(int ambient)
    {
        var w = new World(MaterialTables.CreateFlammable()) { AmbientTemperature = ambient };
        w.SetSolidBox(new(0, 0, 0), new(9, 5, 9), w.Materials.Id("stone"));
        w.SetSolidBox(new(1, 1, 1), new(8, 4, 8), 0);
        var sim = new Simulation(w);
        PlantKit.AddTo(sim.Networks.Catalog);
        return sim;
    }

    private static void Steps(Simulation sim, int n)
    {
        for (int i = 0; i < n * Simulation.MaterialInterval; i++) sim.Step();
    }

    // ---- steam ----

    [Fact]
    public void WaterBoilsInAClosedBoilerAndCondensesAgainAndNothingIsLost()
    {
        var net = Net();
        ushort boiler = Lay(net, "boiler", new(0, 0, 0), 2);
        Assert.Equal(300, net.Put(new(0, 0, 0), boiler, "water", 300, 20));
        var fire = net.AddNode(Fire, new(0, 0, 0));
        var last = net.StateAt(new(0, 0, 0), boiler);
        Assert.Equal((0, 300L, 0L), (last.Pressure, last.Liquid, last.Gas));
        while (last.Pressure < 500)
        {
            net.Step();
            var now = net.StateAt(new(0, 0, 0), boiler);
            Assert.True(now.Celsius >= last.Celsius && now.Pressure >= last.Pressure && net.Tick < 1000);
            Assert.Equal(300, now.Liquid + now.Gas / 8);
            last = now;
        }
        // The boiling curve: 6 bar with that of the air are at 158 °C.
        Assert.InRange(last.Celsius, 155, 161);
        Assert.True(last.Gas > 0);
        fire.Enabled = false;
        var cooler = net.AddNode(new NetworkNodeDef("cooler", 1, NetworkPortDef.In("heat", 400) with { From = 40 }), new(1, 0, 0));
        Steps(net, 1000);
        var cold = net.StateAt(new(0, 0, 0), boiler);
        Assert.Equal(0, cold.Pressure);
        Assert.InRange(cold.Celsius, 38, 45);
        Assert.Equal(300, cold.Liquid + cold.Gas / 8);
        Assert.True(cooler.TotalCycles > 0);
        Books(net);
    }

    [Fact]
    public void MorePressureComesFromMoreSteamAndFromMoreHeat()
    {
        var net = Net(own: PlantKit.SteamPipe with { Name = "thin_walled", Shell = 0 }); // (cold iron would condense the first of it)
        ushort pipe = Lay(net, "thin_walled", new(0, 0, 0), 5);
        net.Put(new(0, 0, 0), pipe, "steam", 50, 150);
        int at50 = net.StateAt(new(0, 0, 0), pipe).Pressure;
        net.Put(new(0, 0, 0), pipe, "steam", 50, 150);
        int at100 = net.StateAt(new(0, 0, 0), pipe).Pressure;
        net.AddNode(Fire, new(0, 0, 0)).Throttle = 1;
        Steps(net, 5);
        Assert.True(at50 > 0 && at100 > at50 && net.StateAt(new(0, 0, 0), pipe).Pressure > at100);
    }

    [Fact]
    public void PipesWarmTheRoomTheyRunThroughAndWrappedOnesLess()
    {
        float Warmth(string? kind)
        {
            var sim = Room(0);
            if (kind != null)
            {
                ushort id = Lay(sim.Networks, kind, new(2, 2, 4), 6);
                sim.Networks.Put(new(2, 2, 4), id, "steam", 400, 160);
            }
            Steps(sim, 60);
            Books(sim.Networks);
            return sim.World.GetTemperatureUnits(new(4, 2, 4));
        }
        float none = Warmth(null), wrapped = Warmth("wrapped_steam_pipe"), bare = Warmth("steam_pipe");
        Assert.True(none < wrapped && wrapped < bare, $"{none} {wrapped} {bare}");
    }

    [Fact]
    public void AFullPipeInTheColdFreezesStopsAndBursts()
    {
        var sim = Room(-20);
        var net = sim.Networks;
        var told = new List<NetworkAlarmKind>();
        net.Alarm += a => told.Add(a.What);
        ushort pipe = Lay(net, "thin_water_pipe", new(2, 2, 4), 5);
        net.Put(new(2, 2, 4), pipe, "water", 40, 10);
        for (int i = 0; i < 4000 && !told.Contains(NetworkAlarmKind.Frozen); i++) Steps(sim, 1);
        Assert.Contains(NetworkAlarmKind.Frozen, told);
        Assert.InRange(net.StateAt(new(2, 2, 4), pipe).Ice, NetworkSim.BlockedByIce, 1000);
        var tap = net.AddNode(Sink("water", 5), new(4, 2, 4));
        Steps(sim, 5);
        Assert.Equal(0, tap.TotalCycles);
        for (int i = 0; i < 6000 && !told.Contains(NetworkAlarmKind.Burst); i++) Steps(sim, 1);
        Assert.Equal(new[] { NetworkAlarmKind.Frozen, NetworkAlarmKind.Creaking, NetworkAlarmKind.Burst }, told.Take(3));
        Assert.True(net.LeakCount > 0);
        Books(net);
    }

    [Fact]
    public void APipeThatIsNotFullStandsTheFrostAndThawsAgain()
    {
        var sim = Room(-20);
        var net = sim.Networks;
        var told = new List<NetworkAlarmKind>();
        net.Alarm += a => told.Add(a.What);
        ushort pipe = Lay(net, "water_pipe", new(2, 2, 4), 3);
        net.Put(new(2, 2, 4), pipe, "water", 40, 1);
        for (int i = 0; i < 6000 && net.StateAt(new(2, 2, 4), pipe).Ice < 1000; i++) Steps(sim, 1);
        Assert.Equal(1000, net.StateAt(new(2, 2, 4), pipe).Ice);
        net.AddNode(Fire, new(2, 2, 4));
        Steps(sim, 20);
        Assert.Equal(new[] { NetworkAlarmKind.Frozen, NetworkAlarmKind.Thawed }, told);
        Assert.Equal((0, 0), (net.StateAt(new(2, 2, 4), pipe).Ice, net.WearOf(new(2, 2, 4), pipe)));
        Books(net);
    }

    [Fact]
    public void WhatAMachineMakesOutOfNothingHasItsHeatWithIt()
    {
        var net = Net();
        ushort pipe = Lay(net, "steam_pipe", new(0, 0, 0), 2), water = Lay(net, "water_pipe", new(0, 0, 3), 2);
        net.AddNode(Source("steam", 5), new(0, 0, 0));
        net.AddNode(Source("water", 5), new(0, 0, 3));
        Steps(net, 60);
        var state = net.StateAt(new(0, 0, 0), pipe);
        Assert.True(state.Celsius > 90 && state.Gas > state.Liquid, $"{state}");
        Assert.InRange(net.StateAt(new(0, 0, 3), water).Celsius, 18, 21);
        Books(net);
    }

    [Fact]
    public void AFilmOfIceInAnEmptyPipeBlocksNothing()
    {
        var sim = Room(-15);
        var net = sim.Networks;
        ushort pipe = Lay(net, "water_pipe", new(3, 2, 4));
        net.Put(new(3, 2, 4), pipe, "water", 1, 0);
        Steps(sim, 30);
        var film = net.StateAt(new(3, 2, 4), pipe);
        Assert.True(film.Ice >= NetworkSim.BlockedByIce && !film.Blocked, $"{film}");
        net.AddNode(PlantKit.Machines.First(m => m.Name == "one_way_valve"), new(4, 2, 4));
        Lay(net, "water_pipe", new(5, 2, 4));
        net.AddNode(Source("water", 3), new(3, 2, 4));
        Steps(sim, 30);
        Assert.InRange(net.StateAt(new(3, 2, 4), pipe).Ice, 0, 100); // (full, and at rest in the frost, it begins again)
        Assert.True(net.StateAt(new(5, 2, 4), pipe).Liquid > 10);
    }

    // ---- limits ----

    [Fact]
    public void ABoilerWarnsThenGoesUpWithABlastAndItsSteamFillsTheRoom()
    {
        var sim = Room(15);
        var (w, net) = (sim.World, sim.Networks);
        w.SetSolid(new(6, 1, 4), w.Materials.Id("wood"));
        var told = new List<NetworkAlarm>();
        int gone = 0, blasts = 0;
        net.Alarm += told.Add;
        net.SegmentDestroyed += s => gone++;
        sim.Structure.Exploded += _ => blasts++;
        ushort boiler = Lay(net, "boiler", new(4, 1, 4));
        net.Put(new(4, 1, 4), boiler, "water", 150, 95);
        net.AddNode(Fire, new(4, 1, 4));
        for (int i = 0; i < 1500 && gone == 0; i++) Steps(sim, 1);
        Assert.Equal(new[] { NetworkAlarmKind.Creaking, NetworkAlarmKind.Burst }, told.Select(a => a.What));
        Assert.True(told[0].Value is >= 750 and < 1000 && told[1].Value > 1000);
        Assert.Equal((1, 1), (gone, blasts));
        Assert.NotEqual(w.Materials.Id("wood"), w.GetSolid(new(6, 1, 4)));
        Assert.True(w.TotalGasFine(w.Materials.Id("steam")) + net.Ledger("steam").Spilled > 0);
        Assert.True(w.GetTemperatureUnits(new(4, 1, 4)) > 40 * World.TemperatureScale);
        Assert.Equal(150 * 8, (net.Ledger("water").Leaked + net.Ledger("water").Spilled) * 8 + net.Ledger("steam").Leaked + net.Ledger("steam").Spilled);
        Books(net);
    }

    [Fact]
    public void ASafetyValveBlowsAndShutsAgainAndKeepsTheBoilerWhole()
    {
        var sim = Room(15);
        var net = sim.Networks;
        var told = new List<(NetworkAlarmKind, string?)>();
        net.Alarm += a => told.Add((a.What, a.Node?.Name));
        ushort boiler = Lay(net, "boiler", new(4, 1, 4));
        net.Put(new(4, 1, 4), boiler, "water", 150, 95);
        net.AddNode(PlantKit.Machines.First(m => m.Name == "safety_valve"), new(4, 1, 4)).Name = "safety";
        var fire = net.AddNode(Fire, new(4, 1, 4));
        for (int i = 0; i < 400; i++)
        {
            Steps(sim, 1);
            if (told.Contains((NetworkAlarmKind.ValveOpened, "safety"))) fire.Enabled = false;
        }
        Assert.Equal(new[] { NetworkAlarmKind.ValveOpened, NetworkAlarmKind.ValveShut }, told.Select(t => t.Item1));
        Assert.InRange(net.StateAt(new(4, 1, 4), boiler).Pressure, 500, 760);
        Assert.True(net.Ledger("steam").Leaked > 0);
        Assert.Equal(1, net.SegmentCount);
    }

    [Fact]
    public void ABoilerRunDryIsRuinedByItsFire()
    {
        var net = Net();
        ushort boiler = Lay(net, "boiler", new(0, 0, 0));
        net.AddNode(Fire, new(0, 0, 0));
        var told = new List<(NetworkAlarmKind What, float At, long Tick)>();
        net.Alarm += a => told.Add((a.What, a.What == NetworkAlarmKind.Burst ? 0 : net.StateAt(new(0, 0, 0), boiler).Celsius, net.Tick));
        Steps(net, 1300);
        // First that there is no water in it, then that it gets too hot, each of them once, and long before it goes.
        Assert.Equal(new[] { NetworkAlarmKind.Dry, NetworkAlarmKind.Creaking, NetworkAlarmKind.Burst }, told.Select(t => t.What));
        Assert.InRange(told[0].At, 100, 120);
        Assert.InRange(told[1].At, 300, 320);
        Assert.True(told[2].Tick - told[0].Tick > 150, string.Join(", ", told));
        Books(net);
    }

    [Fact]
    public void WearLowersWhatItStandsAndIsMended()
    {
        var net = Net();
        ushort pipe = Lay(net, "steam_pipe", new(0, 0, 0), 3);
        Assert.False(net.Damage(new(1, 0, 0), pipe, 500));
        var state = net.StateAt(new(0, 0, 0), pipe);
        Assert.Equal((500, new Int3(1, 0, 0), 900), (state.Wear, state.WeakSpot, state.Stands));
        Assert.Equal(200, net.Repair(new(1, 0, 0), pipe, 200));
        Assert.Equal(300, net.WearOf(new(1, 0, 0), pipe));
        int gone = 0;
        net.SegmentDestroyed += s => { gone++; Assert.Equal(new Int3(1, 0, 0), s.Cell); };
        Assert.True(net.Damage(new(1, 0, 0), pipe, 700));
        Assert.Equal((1, 2, 2), (gone, net.LeakCount, net.NetworkCount));
    }

    // ---- flow ----

    [Fact]
    public void AValveEvensOutAndAOneWayValveLetsNothingBack()
    {
        var net = Net();
        ushort pipe = Lay(net, "steam_pipe", new(0, 0, 0), 2);
        Lay(net, "steam_pipe", new(3, 0, 0), 4);
        net.Put(new(0, 0, 0), pipe, "steam", 120, 200);
        var valve = net.AddNode(PlantKit.Valve("valve", "steam", 100), new(2, 0, 0));
        valve.Opening = 0;
        Steps(net, 20);
        Assert.Equal(0, net.StateAt(new(3, 0, 0), pipe).Gas + net.StateAt(new(3, 0, 0), pipe).Liquid);
        valve.Opening = 100;
        net.Step();
        Assert.Equal(10, valve.Flow(0));
        Steps(net, 200);
        int left = net.StateAt(new(0, 0, 0), pipe).Pressure, right = net.StateAt(new(3, 0, 0), pipe).Pressure;
        Assert.InRange(Math.Abs(left - right), 0, 12);
        net.RemoveNode(valve);
        net.AddNode(PlantKit.Valve("check", "steam", 100, oneWay: true), new(2, 0, 0));
        net.Put(new(3, 0, 0), pipe, "steam", 100, 200);
        long before = net.StateAt(new(0, 0, 0), pipe).Gas;
        Steps(net, 20);
        Assert.Equal(before, net.StateAt(new(0, 0, 0), pipe).Gas);
        Books(net);
    }

    [Fact]
    public void AReducingValveHoldsThePressureBehindIt()
    {
        var net = Net();
        ushort pipe = Lay(net, "steam_pipe", new(0, 0, 0), 20);
        Lay(net, "steam_pipe", new(21, 0, 0), 2);
        net.Put(new(0, 0, 0), pipe, "steam", 1000, 200);
        net.AddNode(PlantKit.ReducingValve("reducer", "steam", 50, 200), new(20, 0, 0));
        Steps(net, 100);
        Assert.InRange(net.StateAt(new(21, 0, 0), pipe).Pressure, 150, 215);
        Assert.True(net.StateAt(new(0, 0, 0), pipe).Pressure > 300);
    }

    [Fact]
    public void AThinPipeIsABottleneck()
    {
        long Through(string kind)
        {
            var net = Net();
            Lay(net, kind, new(0, 0, 0), 5);
            net.AddNode(Source("water", 40), new(0, 0, 0));
            var sink = net.AddNode(Sink("water", 40), new(4, 0, 0));
            Steps(net, 50);
            return sink.TotalCycles;
        }
        Assert.Equal(500, Through("thin_water_pipe"), 60d);
        Assert.InRange(Through("water_pipe"), 1800, 2000);
    }

    [Fact]
    public void APumpLiftsWaterOnlyAsHighAsItsPressureReaches()
    {
        long Lifted(int height)
        {
            var net = Net();
            Lay(net, "water_pipe", new(0, 0, 0), height + 1, Axis.Y);
            net.AddNode(Source("water", 5, upTo: 100), new(0, 0, 0)); // 1 bar: ten metres
            var tap = net.AddNode(Sink("water", 5), new(0, height, 0));
            Steps(net, 600);
            return tap.TotalCycles;
        }
        Assert.True(Lifted(6) > 1000);
        Assert.Equal(0, Lifted(12));
    }

    [Fact]
    public void ACondenserPassesHeatButNoWater()
    {
        var net = Net();
        ushort steam = Lay(net, "steam_pipe", new(0, 0, 0), 3), water = Lay(net, "water_pipe", new(4, 0, 0), 5);
        net.Put(new(0, 0, 0), steam, "steam", 160, 120);
        net.Put(new(4, 0, 0), water, "water", 150, 10);
        net.AddNode(PlantKit.Machines.First(m => m.Name == "condenser"), new(3, 0, 0));
        Steps(net, 300);
        var (hot, cold) = (net.StateAt(new(0, 0, 0), steam), net.StateAt(new(4, 0, 0), water));
        Assert.Equal((160L, 150L), (hot.Gas + hot.Liquid * 8, cold.Liquid));
        Assert.True(hot.Liquid >= 15 && cold.Celsius > 30);
        Assert.InRange(hot.Celsius - cold.Celsius, 0, 5);
        Books(net);
    }

    // ---- shafts ----

    [Fact]
    public void AShaftTakesTimeToGetUpToSpeedAndRunsDown()
    {
        var net = Net();
        ushort shaft = Lay(net, "shaft", new(0, 0, 0), 4);
        var wheel = new NetworkNodeDef("flywheel", 1, NetworkPortDef.Out("rotation", 20) with { Flywheel = 2000 });
        var engine = net.AddNode(wheel, new(0, 0, 0));
        Steps(net, 30);
        int early = net.StateAt(new(0, 0, 0), shaft).Speed;
        Steps(net, 300);
        int full = net.StateAt(new(0, 0, 0), shaft).Speed;
        Assert.InRange(early, 100, 200);
        Assert.InRange(full, 295, 300);
        engine.Enabled = false;
        Steps(net, 300);
        Assert.InRange(net.StateAt(new(0, 0, 0), shaft).Speed, 200, 290);
        // Cut in two, both pieces go on at the speed they had.
        int before = net.StateAt(new(0, 0, 0), shaft).Speed;
        Assert.True(net.RemoveSegment(new(2, 0, 0), shaft));
        Assert.InRange(net.StateAt(new(0, 0, 0), shaft).Speed, before - 2, before);
        Assert.InRange(net.StateAt(new(3, 0, 0), shaft).Speed, before - 4, before + 4); // (whole units: a short piece holds few)
    }

    [Fact]
    public void WithoutLoadOrGovernorAnEngineTearsItsShaftAndAGovernorHoldsIt()
    {
        (int Speed, int Segments) Run(bool governed)
        {
            var net = Net();
            ushort shaft = Lay(net, "shaft", new(0, 0, 0), 4);
            var engine = net.AddNode(new NetworkNodeDef("wild", 40, NetworkPortDef.Out("rotation", 1) with { UpTo = 900, Flywheel = 1000 }) { Rises = 10, Falls = 10 }, new(0, 0, 0));
            if (governed) net.AddControl(net.AddGauge("turns", NetworkQuantity.Speed, new(0, 0, 0), shaft), engine, 320, 40);
            Steps(net, 400);
            return (net.StateAt(new(0, 0, 0), shaft).Speed, net.SegmentCount);
        }
        Assert.True(Run(false).Segments < 4);
        var (speed, segments) = Run(true);
        Assert.Equal(4, segments);
        Assert.InRange(speed, 280, 320);
    }

    [Fact]
    public void AGearboxTurnsTheSecondShaftFaster()
    {
        var net = Net();
        ushort shaft = Lay(net, "shaft", new(0, 0, 0), 2);
        Lay(net, "shaft", new(3, 0, 0), 2);
        net.Put(new(0, 0, 0), shaft, "rotation", 200);
        net.AddNode(PlantKit.Gearbox("gear", 2, 1), new(2, 0, 0));
        net.Step();
        Steps(net, 20);
        int slow = net.StateAt(new(0, 0, 0), shaft).Speed, fast = net.StateAt(new(3, 0, 0), shaft).Speed;
        Assert.InRange(fast, slow * 2 - 12, slow * 2 + 12);
    }

    // ---- definitions ----

    [Fact]
    public void ATurnedMachineHasItsPortsTurnedAndIsFoundByName()
    {
        var c = new NetworkCatalog();
        var pump = c.AddNode(PlantKit.Pump());
        var turned = c.Turned(pump, 1);
        Assert.Equal(new Int3(0, 0, -1), turned.Ports[0].Offset); // what was west is north
        Assert.Same(turned, c.Turned(pump, 5));
        Assert.True(c.TryNode("pump@2", out var back));
        Assert.Equal(new Int3(1, 0, 0), back!.Ports[0].Offset);
    }

    [Fact]
    public void KindsAndSubstancesThatMakeNoSenseAreRefused()
    {
        var c = new NetworkCatalog();
        Assert.Throws<ArgumentException>(() => c.AddKind(PlantKit.WaterPipe)); // no substance yet
        c.AddSubstance(SubstanceDef.Water);
        Assert.Throws<ArgumentException>(() => c.AddSubstance(SubstanceDef.Water));
        Assert.Throws<ArgumentException>(() => c.AddKind(PlantKit.WaterPipe with { VolumePerCell = 0 }));
        Assert.Throws<ArgumentException>(() => c.AddKind(PlantKit.WaterPipe with { Medium = "oil" }));
        Assert.Throws<ArgumentException>(() => c.AddKind(PlantKit.WaterPipe with { RatedSpeed = 3 }));
        Assert.Throws<ArgumentException>(() => new NetworkNodeDef("half", 0, NetworkPortDef.Through("water")));
        Assert.False(c.AnyPhysical);
    }

    // ---- filling ----

    [Theory]
    [InlineData("water_pipe", "water", 400, null)]
    [InlineData("water_pipe", "water", 360, 90)]
    [InlineData("steam_pipe", "steam", 5000, 200)]
    [InlineData("boiler", "steam", 100_000, null)]
    [InlineData("shaft", "rotation", 5000, null)]
    public void WhoFillsAPipeDoesNotBurstIt(string kind, string medium, int units, int? celsius)
    {
        var net = Net();
        ushort k = Lay(net, kind, new(0, 0, 0), 10);
        var alarms = new List<NetworkAlarm>();
        net.Alarm += alarms.Add;
        int went = net.Put(new(0, 0, 0), k, medium, units, celsius);
        Assert.InRange(went, 1, units - 1);
        Assert.InRange(net.StateAt(new(0, 0, 0), k).Strain, 600, 749);
        Assert.Equal(0, net.Put(new(0, 0, 0), k, medium, units, celsius));
        Steps(net, 100);
        Assert.Empty(alarms);
        Books(net);
        // On purpose it goes on.
        Assert.True(net.Put(new(0, 0, 0), k, medium, units, celsius, beyond: true) > 0);
        Steps(net, 100);
        Assert.Contains(alarms, a => a.What == NetworkAlarmKind.Burst);
        Books(net);
    }

    [Theory]
    [InlineData("water_pipe", "water")]
    [InlineData("steam_pipe", "steam")]
    public void AMachineWithoutALimitStopsInTimeAndOneWithAHighOneBurstsThePipe(string kind, string medium)
    {
        foreach (int upTo in new[] { 0, 3000 })
        {
            var net = Net();
            ushort k = Lay(net, kind, new(0, 0, 0), 5);
            var alarms = new List<NetworkAlarm>();
            net.Alarm += alarms.Add;
            net.AddNode(Source(medium, 20, upTo), new(0, 0, 0));
            Steps(net, 300);
            Assert.Equal(upTo > 0, alarms.Exists(a => a.What == NetworkAlarmKind.Burst));
            if (upTo > 0) continue;
            Assert.Empty(alarms);
            Assert.InRange(net.StateAt(new(0, 0, 0), k).Strain, 600, 749);
        }
    }

    /// <summary>
    /// Water comes to rest, whatever valves join the pipes: also between hot ones that are nearly empty, where one unit
    /// turns to steam and raises the pressure beyond that of where it came from. These are some of the seeds with which it ran for ever.
    /// </summary>
    [Theory]
    [InlineData(4)]
    [InlineData(52)]
    [InlineData(70)]
    [InlineData(119)]
    [InlineData(157)]
    [InlineData(168)]
    [InlineData(174)]
    [InlineData(268)]
    public void WaterComesToRestInRingsOfValves(int seed)
    {
        var random = new Random(seed);
        var net = Net();
        int count = 3 + random.Next(3);
        string[] kinds = { "water_pipe", "thin_water_pipe", "tank" };
        for (int i = 0; i < count; i++)
        {
            int length = 1 + random.Next(8);
            ushort kind = Lay(net, kinds[random.Next(3)], new(3 * i, 0, 0), length, Axis.Y);
            net.Put(new(3 * i, 0, 0), kind, "water", random.Next(40 * length), 100 + random.Next(150), beyond: true);
        }
        for (int i = 0; i < 2 * count; i++)
        {
            int from = i % count, to = random.Next(count);
            if (from == to) continue;
            net.AddNode(new NetworkNodeDef("link" + i, 0, NetworkPortDef.Through("water"), NetworkPortDef.Through("water", new(3 * (to - from), 0, 0)))
                { Link = new NetworkLinkDef(1 + random.Next(2000)) { OneWay = random.Next(3) == 0 } }, new(3 * from, 0, 0));
        }
        Steps(net, 3000);
        long flows = 0;
        for (int i = 0; i < 100; i++)
        {
            Steps(net, 1);
            foreach (var n in net.Nodes) flows += Math.Abs(n.Flow(0));
        }
        Assert.Equal(0, flows);
        Books(net);
    }

    [Fact]
    public void AValveDoesNotLiftWater()
    {
        var net = Net();
        ushort low = Lay(net, "tank", new(0, 0, 0), 3), high = Lay(net, "tank", new(0, 4, 5), 3);
        net.Put(new(0, 0, 0), low, "water", 400);
        net.AddNode(new NetworkNodeDef("steep", 0, NetworkPortDef.Through("water"), NetworkPortDef.Through("water", new(0, 4, 5))) { Link = new NetworkLinkDef(40) }, new(0, 0, 0));
        Steps(net, 200);
        Assert.Equal(0, net.StateAt(new(0, 4, 5), high).Liquid);
        net.Put(new(0, 4, 5), high, "water", 300);
        Steps(net, 300);
        Assert.InRange(net.StateAt(new(0, 4, 5), high).Liquid, 0, 5); // down it runs
    }

    [Fact]
    public void AVeryHighLimitIsAsGoodAsNone()
    {
        var net = Net();
        ushort pipe = Lay(net, "steam_pipe", new(0, 0, 0), 5);
        Lay(net, "steam_pipe", new(10, 0, 0), 3);
        Lay(net, "steam_pipe", new(14, 0, 0), 3);
        net.AddNode(Source("steam", 5, int.MaxValue), new(0, 0, 0));
        net.AddNode(new NetworkNodeDef("hot", 5, NetworkPortDef.Out("heat", 1) with { UpTo = int.MaxValue }), new(0, 0, 0));
        net.Put(new(10, 0, 0), pipe, "steam", 100, 150);
        net.AddNode(PlantKit.ReducingValve("wide", "steam", 50, int.MaxValue), new(13, 0, 0));
        Steps(net, 10);
        var state = net.StateAt(new(0, 0, 0), pipe);
        Assert.True(state.Gas + state.Liquid * 8 >= 40, $"{state}");
        var behind = net.StateAt(new(14, 0, 0), pipe); // (much of it condenses in the cold pipe)
        Assert.True(behind.Gas + behind.Liquid * 8 > 20, $"{behind}");
        Assert.True(net.HeatBooks.Fired > 0);
        Books(net);
    }

    [Fact]
    public void TheBetterItLosesHeatTheMoreItWarms()
    {
        long last = 0;
        foreach (int loss in new[] { 1, 4, 16, 32, 64 })
        {
            var sim = Room(15);
            var net = sim.Networks;
            ushort kind = net.Catalog.AddKind(PlantKit.Radiator with { Name = "r", HeatLoss = loss, Shell = 1000 });
            net.AddSegment(new(3, 2, 4), kind);
            net.Put(new(3, 2, 4), kind, "steam", 100, 150);
            Steps(sim, 16);
            Assert.True(net.HeatBooks.ToRooms > last, $"{loss}: {net.HeatBooks.ToRooms} after {last}");
            last = net.HeatBooks.ToRooms;
        }
    }
}
