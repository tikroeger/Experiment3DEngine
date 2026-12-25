using Sim;
using static Sim.Tests.PlantBuildTests;
using static Sim.Tests.PlantWorld;

namespace Sim.Tests;

/// <summary>Gauges, regulators and handwheels as things one builds and points, what the building cursor is told, pipes that join, and mistakes at a boiler.</summary>
public class InstrumentTests
{
    private static Simulation Reload(Simulation sim)
    {
        var twin = Define(new Simulation(new World(MaterialTables.CreateFlammable(), Goods())) { WeatherArea = sim.WeatherArea }, false);
        WorldSerializer.LoadInto(twin.World, new MemoryStream(Bytes(sim)));
        return twin;
    }

    private static ushort Kind(Simulation sim, string name) => sim.Networks.Catalog.KindId(name);
    private static string Name(Entity e) => e.Get("name").AsText;

    /// <summary>A tank with a glass, a valve beside it, and a regulator that has not been pointed at anything.</summary>
    private static (Simulation Sim, Entity Glass, Entity Valve, Entity Regulator) Tank()
    {
        var sim = Yard();
        Put(sim, "tank", new(4, 1, 4));
        sim.Networks.Put(new(4, 1, 4), Kind(sim, "tank"), "water", 100, 15);
        var glass = Put(sim, "water_glass", new(4, 1, 3), 2);
        var valve = Put(sim, "water_valve", new(5, 1, 4));
        var regulator = Put(sim, "regulator", new(8, 1, 8));
        return (sim, glass, valve, regulator);
    }

    [Fact]
    public void A_regulator_is_pointed_at_a_gauge_and_a_valve()
    {
        var (sim, glass, valve, regulator) = Tank();
        var m = sim.Machines.Of(regulator)!;
        sim.Steps(1);
        Assert.Equal((MachineStatus.Waits, "gauge"), (m.Status, m.For));
        Assert.Equal(MachineSim.NoSuchLink, sim.Machines.Point(regulator, sim.Entities.All.First(e => e.Def.Name == "tank")));
        Assert.Equal(MachineSim.NoSuchLink, sim.Machines.WhyNotPoint(glass, valve));
        Assert.True(sim.Machines.Point(regulator, glass).IsNone);
        sim.Steps(1);
        Assert.Equal((MachineStatus.Waits, "machine"), (m.Status, m.For));
        Assert.True(sim.Machines.Point(regulator, valve).IsNone);
        Assert.Equal(("water_glass_1", "water_valve_1", 400.0), (Name(glass), Name(valve), regulator.Get("target").AsNumber)); // it holds what it finds
        sim.Steps(1);
        Assert.Equal((MachineStatus.Runs, 400), (m.Status, sim.Machines.Of(glass)!.Gauge!.Value));
        Assert.Equal((0, 400), (sim.Machines.Of(valve)!.Node!.Opening, sim.GaugeReading("water_glass_1")));

        sim.Machines.Regulate(regulator, 600, 100);
        sim.Steps(1);
        Assert.Equal(1000, sim.Machines.Of(valve)!.Node!.Opening);
        sim.Machines.Switch(regulator, false); // and somebody sets it by hand
        sim.Machines.Of(valve)!.Node!.Opening = 250;
        sim.Steps(2);
        Assert.Equal((250, MachineStatus.Off), (sim.Machines.Of(valve)!.Node!.Opening, m.Status));

        var wheel = Put(sim, "handwheel", new(9, 1, 8));
        Assert.True(sim.Machines.Point(wheel, valve).IsNone);
        var boss = sim.Spawn("boss", new Int3(9, 1, 9));
        Assert.True(sim.OrderInteract(boss, wheel, PlantHands.OpenMore).Accepted);
        sim.Steps(30);
        Assert.Equal(500, sim.Machines.Of(valve)!.Node!.Opening);
    }

    [Fact]
    public void Links_survive_moving_taking_down_undoing_and_a_load()
    {
        var (sim, glass, valve, regulator) = Tank();
        sim.Machines.Point(regulator, glass);
        sim.Machines.Point(regulator, valve);
        sim.Machines.Regulate(regulator, 600, 100);
        void Works(Simulation s, string when)
        {
            s.Networks.LoadPendingState();
            var node = s.Networks.FindNode("water_valve_1");
            Assert.True(node != null && s.Networks.Controls.Count == 1 && s.Networks.Gauges.Count == 1 && s.Networks.Controls[0].Node == node, when);
            node!.Opening = 1;
            s.Steps(2);
            Assert.True(node.Opening == 1000, when);
        }
        Works(sim, "at first");
        var control = sim.Machines.Of(regulator)!.Control!;
        Assert.True(sim.Building.Move(valve, new(5, 1, 5), 0).Ok);
        Assert.True(sim.Building.Move(glass, new(3, 1, 4), 1).Ok);
        Assert.Same(control, sim.Machines.Of(regulator)!.Control);
        Works(sim, "moved");
        foreach (string what in new[] { "water_valve", "water_glass", "regulator" })
        {
            var e = sim.Entities.All.Single(x => x.Def.Name == what);
            Assert.True(sim.Building.TakeDown(new[] { sim.Building.ThingOf(e)! }).Ok);
            Assert.Empty(sim.Networks.Controls);
            Assert.Equal(what == "water_glass" ? 0 : 1, sim.Networks.Gauges.Count);
            sim.Steps(1);
            Assert.True(sim.Building.Undo().IsNone);
            Works(sim, what);
        }
        Works(Reload(sim), "loaded");
        // Of a tank that is gone it shows nothing, and goes on when there is one again.
        sim.Networks.DestroySegment(new(4, 1, 4), Kind(sim, "tank"));
        sim.Steps(1);
        var reads = sim.Machines.Of(sim.Entities.All.Single(x => x.Def.Name == "water_glass"))!;
        Assert.Equal((MachineStatus.Waits, "level"), (reads.Status, reads.For));
        sim.Machines.Mend(sim.Entities.All.Single(x => x.Def.Name == "tank"), 100);
        Works(sim, "mended");
    }

    [Fact]
    public void What_is_copied_together_belongs_together()
    {
        var (sim, glass, valve, regulator) = Tank();
        sim.Machines.Point(regulator, glass);
        sim.Machines.Point(regulator, valve);
        sim.Machines.Regulate(regulator, 600, 100);
        var print = sim.Building.Copy(new(4, 1, 3), new(8, 1, 8));
        Assert.True(sim.Building.Build(new BuildOrder(print.At(new(12, 1, 10), 1))).Ok);
        sim.Steps(1);
        var copy = sim.Machines.Of(sim.Entities.All.Last(e => e.Def.Name == "regulator"))!;
        Assert.Equal(("water_glass_2", "water_valve_2"), (copy.Entity!.Get("gauge").AsText, copy.Entity.Get("sets").AsText));
        Assert.Equal((MachineStatus.Runs, 0), (copy.Status, copy.Control!.Gauge.Value)); // its own tank is empty
        Assert.Equal(sim.Machines.Of(sim.Entities.All.Last(e => e.Def.Name == "water_valve"))!.Node, copy.Control.Node);
        Assert.Equal((2, 2), (sim.Networks.Gauges.Count, sim.Networks.Controls.Count));
        Assert.Equal("water_valve_1", regulator.Get("sets").AsText);
    }

    [Fact]
    public void Valves_are_built_shut_and_machines_open()
    {
        var sim = Yard();
        int i = 0;
        foreach (var (what, opening) in new[] { ("steam_valve", 0), ("water_valve", 0), ("tap", 0), ("whistle", 0), ("one_way_valve", 1000), ("safety_valve", 1000), ("engine", 1000), ("firebox", 1000) })
        {
            var cell = new Int3(2, 1, 2 + 2 * i++);
            if (sim.Building.DefOf(what)!.OnlyThere) // it sits on a pipe, here one in the ground
            {
                sim.World.SetSolid(cell + Int3.Down, MaterialTable.Air);
                sim.Networks.AddSegment(cell + Int3.Down, Kind(sim, "steam_pipe"));
            }
            Assert.Equal(opening, sim.Machines.Of(Put(sim, what, cell))!.Node!.Opening);
        }
    }

    [Fact]
    public void Before_it_is_built_one_sees_what_goes_in_and_out_and_where()
    {
        var sim = Yard();
        string[] Seen(string what, Int3 cell, int turn) => sim.Building.Connections(what, cell, turn)
            .Select(c => $"{c.Role} {c.Medium} {c.Beyond.X - cell.X},{c.Beyond.Y - cell.Y},{c.Beyond.Z - cell.Z}{(c.World ? " open" : "")}{(c.Joined ? " there" : "")}").ToArray();
        void Same(string[] want, string[] seen) => Assert.Equal(want.Order(), seen.Order());
        Same(new[] { "Input steam -1,0,0", "Output rotation 2,0,0", "Output steam 0,1,0" }, Seen("engine", new(5, 1, 5), 0));
        Same(new[] { "Input steam 0,0,-1", "Output rotation 0,0,2", "Output steam 0,1,0" }, Seen("engine", new(5, 1, 5), 1));
        Same(new[] { "Input water -1,0,0", "Output water 1,0,0" }, Seen("one_way_valve", new(5, 3, 5), 0));
        Same(new[] { "Through steam -1,0,0", "Through steam 1,0,0" }, Seen("steam_valve", new(5, 3, 5), 0));
        var fire = Seen("firebox", new(5, 1, 5), 0);
        Assert.Contains("Input coal 0,0,0 open", fire);
        Assert.Contains("Output ash 0,0,-1 open there", fire);
        Assert.Contains("Output heat 0,1,0", fire);
        Same(new[] { "Input  0,0,1 open there", "Output  0,0,-1 open there" }, Seen("arm", new(5, 1, 5), 0));
        Same(new[] { "Input pressure 0,0,-1" }, Seen("pressure_gauge", new(5, 1, 5), 0));
        Put(sim, "boiler", new(5, 1, 3));
        Same(new[] { "Input pressure 0,0,-1 there" }, Seen("pressure_gauge", new(5, 1, 5), 0));
    }

    /// <summary>Its pipe has to be there, a pond need not: when it is checked as well as when a plan is finished.</summary>
    [Fact]
    public void A_connection_that_is_needed_is_one_of_pipe()
    {
        var sim = Yard();
        var b = sim.Building;
        b.Add(new BuildDef("piped well", BuildForm.Stands, "well") { NeedsConnection = true });
        Assert.Contains(b.Connections("piped well", new(5, 1, 5)), c => c is { World: true, Joined: false });
        Assert.Equal(BuildReason.NotConnected, b.Check("piped well", new(5, 1, 5)).First);
        var site = b.Build(new BuildOrder(new BuildItem("piped well", new(5, 1, 5))) { AsPlan = true }).Sites[0];
        while (site.Done < site.Units) Assert.True(b.WorkAt(site).IsNone);
        Assert.Equal((site, BuildReason.NotConnected), (Assert.Single(b.Sites), site.Blocked));
        var side = b.Connections("piped well", new(5, 1, 5)).First(c => !c.World && c.Beyond.Y == 1); // one of its sides will do
        Assert.True(sim.Networks.AddSegment(side.Beyond, Kind(sim, side.Kind)));
        Assert.True(b.Check("piped well", new(5, 1, 5)).First != BuildReason.NotConnected);
        sim.Steps(1);
        Assert.Empty(b.Sites);
        Assert.Equal("well", Assert.Single(sim.Machines.All).TypeName);
    }

    // ---- bare and wrapped ----

    [Fact]
    public void Bare_and_wrapped_pipes_are_one()
    {
        var sim = Yard();
        var net = sim.Networks;
        ushort bare = Kind(sim, "steam_pipe"), wrapped = Kind(sim, "wrapped_steam_pipe");
        Assert.True(sim.Building.Build(new BuildOrder(sim.Building.Line("steam_pipe", new(2, 1, 2), new(5, 1, 2)))).Ok);
        Assert.True(sim.Building.Build(new BuildOrder(sim.Building.Line("wrapped_steam_pipe", new(6, 1, 2), new(9, 1, 2)))).Ok);
        Assert.Equal((1, net.NetworkAt(new(2, 1, 2), bare)), (net.NetworkCount, net.NetworkAt(new(9, 1, 2), wrapped)));
        Assert.True(net.TryGetSegment(new(7, 1, 2), bare, out var there) && there.Kind == wrapped); // whoever asks for either finds the one that is there
        Assert.Equal(BuildReason.NoSpace, sim.Building.Check(new BuildOrder(new BuildItem("steam_pipe", new(7, 1, 2)))).First);
        Assert.Equal("wrapped_steam_pipe", Assert.Single(sim.Building.At(new(7, 1, 2))).Def.Name);
        net.Put(new(2, 1, 2), bare, "steam", 900, 150);
        var twin = Reload(sim);
        foreach (var s in new[] { sim, twin })
        {
            s.Steps(5);
            Assert.True(s.Networks.RemoveSegment(new(5, 1, 2), bare));
            Assert.Equal((2, wrapped), (s.Networks.NetworkCount, s.Networks.Segments.Single(x => x.Cell == new Int3(6, 1, 2)).Kind));
            s.Networks.AddSegment(new(5, 1, 2), wrapped);
            Assert.Equal(1, s.Networks.NetworkCount);
            s.Steps(20);
        }
        Same(sim, twin);
    }

    [Fact]
    public void Kinds_that_were_strangers_when_it_was_saved_join_and_the_other_way_round()
    {
        NetworkSim Net(bool kin)
        {
            var net = new NetworkSim();
            net.Catalog.AddKind(new NetworkKindDef("a", "x") { VolumePerCell = 10 });
            net.Catalog.AddKind(new NetworkKindDef("b", "x") { VolumePerCell = 10, HeatLoss = 1, VariantOf = kin ? "a" : null });
            return net;
        }
        NetworkSim Copy(NetworkSim from, bool kin)
        {
            using var ms = new MemoryStream();
            from.Write(new BinaryWriter(ms));
            var to = Net(kin);
            to.Read(new BinaryReader(new MemoryStream(ms.ToArray())));
            Assert.Null(to.LoadProblem);
            return to;
        }
        var strangers = Net(false);
        for (int x = 0; x < 6; x++) strangers.AddSegment(new(x, 0, 0), (ushort)(x / 3));
        Assert.Equal(2, strangers.NetworkCount);
        strangers.Put(new(0, 0, 0), 0, "x", 24);
        var joined = Copy(strangers, true);
        Assert.Equal((1, 6, 24), (joined.NetworkCount, joined.SegmentCount, joined.Put(new(5, 0, 0), 1, "x", 1000) is var fits ? 60 - fits : 0));
        Assert.Equal(3, joined.Segments.Count(s => s.Kind == 1));
        var again = Copy(joined, true);
        Assert.Equal((1, 3), (again.NetworkCount, again.Segments.Count(s => s.Kind == 1)));
        // In a game that no longer calls them kin the wrapping is off, but nothing is lost.
        var apart = Copy(joined, false);
        Assert.Equal((1, 6, 0), (apart.NetworkCount, apart.SegmentCount, apart.Segments.Count(s => s.Kind == 1)));
        // Two in one cell: only one has room, and the other goes with its run.
        strangers.AddSegment(new(0, 0, 0), 1);
        var crowded = Copy(strangers, true);
        Assert.Equal((1, 6), (crowded.NetworkCount, crowded.SegmentCount));

        var c = Net(false).Catalog;
        Assert.Throws<ArgumentException>(() => c.AddKind(new NetworkKindDef("c", "x") { VolumePerCell = 11, VariantOf = "a" }));
        Assert.Throws<ArgumentException>(() => c.AddKind(new NetworkKindDef("c", "x") { VolumePerCell = 10, VariantOf = "z" }));
    }

    // ---- mistakes ----

    private static (Simulation Sim, Machine Boiler, List<(string What, int Second)> Told) Kettle(int water)
    {
        var sim = Yard(16);
        sim.World.AmbientTemperature = 15;
        var fire = Put(sim, "firebox", new(5, 1, 5));
        var boiler = sim.Machines.Of(Put(sim, "boiler", new(5, 2, 5)))!;
        if (water > 0) sim.Networks.Put(new(5, 2, 5), Kind(sim, "boiler"), "water", water, 15);
        Put(sim, "safety_valve", new(6, 3, 6));
        Put(sim, "ash_pan", new(5, 1, 4));
        sim.Machines.Put(fire, sim.Good("coal"), 40);
        var told = new List<(string, int)>();
        sim.Networks.Alarm += a => told.Add(($"{a.What} {sim.Networks.Catalog.Kinds[a.Kind].Name}", (int)(sim.Networks.Tick / 10)));
        return (sim, boiler, told);
    }

    [Fact]
    public void Fire_before_water_is_said_long_before_the_boiler_goes()
    {
        var (sim, boiler, told) = Kettle(0);
        sim.Steps(1);
        Assert.Equal((MachineStatus.Waits, "water"), (boiler.Status, boiler.For)); // before the fire has even warmed it
        for (int i = 0; i < 150 && !boiler.Broken; i++) sim.Steps(10);
        Assert.Equal(new[] { "Dry boiler", "Creaking boiler", "Burst boiler" }, told.Select(t => t.What).Distinct().Take(3));
        int dry = told[0].Second, burst = told.First(t => t.What == "Burst boiler").Second;
        Assert.True(dry < 35 && burst - dry > 50, string.Join(", ", told));
        Assert.Equal(MachineStatus.Broken, boiler.Status);
    }

    [Fact]
    public void Water_in_time_saves_it_and_a_filled_boiler_says_nothing()
    {
        var (sim, boiler, told) = Kettle(0);
        for (int i = 0; i < 100 && told.Count == 0; i++) sim.Steps(10);
        Assert.True(sim.Networks.StateAt(new(5, 2, 5), Kind(sim, "boiler")).Dry);
        sim.Steps(50);
        Assert.Single(told); // once
        var twin = Reload(sim);
        sim.Networks.Put(new(5, 2, 5), Kind(sim, "boiler"), "water", 800, 15);
        sim.Steps(300);
        Assert.False(sim.Networks.StateAt(new(5, 2, 5), Kind(sim, "boiler")).Dry || boiler.Broken);
        Assert.Equal(MachineStatus.Idle, boiler.Status);
        int more = 0;
        twin.Networks.Alarm += a => { if (a.What == NetworkAlarmKind.Dry) more++; };
        twin.Steps(20);
        Assert.Equal(0, more); // nor again after a load

        (sim, boiler, told) = Kettle(800);
        sim.Steps(900);
        Assert.DoesNotContain(told, t => t.What is "Dry boiler" or "Creaking boiler" or "Burst boiler");
        Assert.Equal(MachineStatus.Idle, boiler.Status);
    }

    // ---- all of it, at random ----

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Random_building_pointing_and_loading_keeps_two_worlds_alike(int seed)
    {
        var random = new Random(seed);
        var sim = Yard(14);
        string[] what = { "tank", "boiler", "water_glass", "pressure_gauge", "thermometer", "regulator", "regulator", "water_valve", "steam_valve", "steam_pipe", "wrapped_steam_pipe", "water_pipe", "handwheel", "electric_pump" };
        var twin = Reload(sim);
        int most = 0;
        for (int i = 0; i < 250; i++)
        {
            int dice = random.Next(100), a = random.Next(1000), b = random.Next(1000), turn = random.Next(4);
            var cell = new Int3(random.Next(1, 9), random.Next(1, 3), random.Next(1, 9));
            foreach (var s in new[] { sim, twin })
            {
                var all = s.Entities.All.ToList();
                var regulators = all.Where(e => e.Def.Name == "regulator").ToList();
                var marks = all.Where(e => s.Machines.Of(e) is { Def: { Reads: not null } or { Node: not null } }).ToList();
                if (dice < 45 || all.Count == 0) s.Building.Build(new BuildOrder(new BuildItem(what[a % what.Length], cell, turn)));
                else if (dice < 48) s.Machines.Point(all[a % all.Count], all[b % all.Count]);
                else if (dice < 70) { if (regulators.Count * marks.Count > 0) s.Machines.Point(regulators[a % regulators.Count], marks[b % marks.Count]); }
                else if (dice < 76) s.Building.Move(all[a % all.Count], cell, turn);
                else if (dice < 82) { if (s.Building.At(cell) is { Count: > 0 } here) s.Building.TakeDown(here); }
                else if (dice < 88) s.Building.Undo();
                else if (dice < 92) s.Building.Build(new BuildOrder(s.Building.Copy(new(1, 1, 1), new(4, 2, 4)).At(cell, turn)) { Partly = true });
                else if (dice < 95)
                {
                    s.Networks.LoadPendingState();
                    if (dice < 94) s.Networks.Put(cell, Kind(s, "tank"), "water", 60, 20);
                    else s.Networks.DestroySegment(cell, Kind(s, "steam_pipe"));
                }
                else if (regulators.Count > 0) s.Machines.Regulate(regulators[a % regulators.Count], b, a % 100, a % 2 == 0);
                s.Steps(dice % 3);
            }
            Same(sim, twin);
            if (i % 10 == 0) twin = Reload(sim);
            most = Math.Max(most, sim.Networks.Controls.Count);
            foreach (var m in sim.Machines.All)
                if (m.Control is { } c) Assert.True(sim.Networks.FindNode(m.Entity!.Get("sets").AsText) == c.Node && c.Gauge.Name == m.Entity.Get("gauge").AsText, $"{i}: {m}");
            Assert.True(sim.Networks.Gauges.Count <= sim.Machines.All.Count(m => m.Def!.Reads != null) && sim.Networks.Controls.Count <= sim.Machines.All.Count(m => m.Def!.Regulates), $"{i}");
        }
        Assert.True(most > 0, "nothing was ever regulated");
    }

    /// <summary>What the machines read off the networks they have to read in the same step also if the game was saved just before it: that a boiler is empty, that it has burst, what a gauge shows.</summary>
    [Fact]
    public void Saved_as_a_boiler_bursts_the_same_step_goes_on()
    {
        var sim = Yard();
        Put(sim, "boiler", new(5, 1, 5));
        Put(sim, "pressure_gauge", new(5, 1, 4), 2);
        var files = new List<byte[]>();
        var ends = new Dictionary<long, byte[]>();
        sim.AddSystem("between", StepPhase.AfterWorld, 5, _ => files.Add(Bytes(sim)));
        for (int i = 0; i < 40; i++)
        {
            if (i == 20) sim.Networks.Damage(new(5, 1, 5), Kind(sim, "boiler"), 1000);
            sim.Step();
            ends[sim.Tick] = Bytes(sim);
        }
        Assert.True(sim.Machines.All[0].Broken && files.Count > 5);
        foreach (var file in files.SkipLast(1))
        {
            var twin = Define(new Simulation(new World(MaterialTables.CreateFlammable(), Goods())) { WeatherArea = sim.WeatherArea }, false);
            twin.AddSystem("between", StepPhase.AfterWorld, 5, _ => { });
            WorldSerializer.LoadInto(twin.World, new MemoryStream(file));
            twin.Step();
            Assert.True(ends[twin.Tick].AsSpan().SequenceEqual(Bytes(twin)), $"saved before {twin.Tick}: {string.Join(", ", twin.Machines.All.Select(m => $"{m.Status} {m.For}"))}");
        }
    }
}
