using Sim;
using Xunit;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>Boilers and engines of the later years, and what each is good for.</summary>
public class WorksTests(ITestOutputHelper output)
{
    /// <summary>Steam of a given pressure, engines one behind the other on one shaft, and a vacuum or the open air behind the last.</summary>
    private sealed class Bench
    {
        public readonly NetworkSim Net = new();
        public readonly List<NetworkNode> Engines = new();
        private readonly NetworkNode _load;
        private readonly ushort _first, _between;
        public Bench(int boils, bool vacuum, int load, params string[] engines)
        {
            var c = Net.Catalog;
            PlantKit.AddWorksTo(c);
            _first = c.AddKind(PlantKit.WaterTubes with { Name = "endless", VolumePerCell = 1_000_000, Stands = 9000 });
            _between = c.KindId("steam_pipe");
            ushort last = c.KindId("exhaust_pipe"), shaft = c.KindId("shaft");
            // Along z: each engine has its steam on the left and its exhaust above; the pipe above leads round to the left of the next.
            for (int i = 0; i < engines.Length; i++)
            {
                int z = 4 * i;
                Net.AddSegment(new(1, 0, z), shaft);
                for (int k = 0; k < 4 && i < engines.Length - 1; k++) Net.AddSegment(new(1, 0, z + 1 + k), shaft);
                if (i == 0) Net.AddSegment(new(-1, 0, 0), _first);
                if (i == engines.Length - 1)
                    for (int k = 0; k < 40; k++) Net.AddSegment(new(-k, 1, z), last);
                else
                {
                    foreach (var cell in new Int3[] { new(0, 1, 0), new(0, 1, 1), new(-1, 1, 1), new(-1, 1, 2), new(-1, 0, 2), new(-1, 0, 3), new(-1, 0, 4) })
                        Net.AddSegment(cell + new Int3(0, 0, z), _between);
                }
                Engines.Add(Net.AddNode(c.Nodes.First(n => n.Name == engines[i]), new(0, 0, z)));
            }
            Net.Put(new(-1, 0, 0), _first, "water", 600_000, boils);
            Net.AddNode(new NetworkNodeDef("fire", 200_000, NetworkPortDef.Out("heat", 1) with { UpTo = boils }), new(-1, 0, 0));
            int end = 4 * (engines.Length - 1);
            // Behind the last: a pipe that is kept cold and pumped empty, or one that is open.
            if (vacuum)
            {
                Net.AddNode(new NetworkNodeDef("river", 100_000, NetworkPortDef.In("heat", 1) with { From = 42, Full = 50 }), new(-3, 1, end));
                Net.AddNode(new NetworkNodeDef("drain", 2000, NetworkPortDef.In("water", 1) with { Lifts = 100 }, NetworkPortDef.Outlet("water", 1)) { AirPump = new(0, 1, 40) }, new(-4, 1, end));
            }
            else Net.AddNode(PlantKit.Whistle("vent", 4000), new(-3, 1, end));
            _load = Net.AddNode(new NetworkNodeDef("load", load, NetworkPortDef.In("rotation", 1) with { From = 250, Full = 300 }), new(1, 0, 0));
        }

        public string Bar => $"{Net.StateAt(new(-1, 0, 0), _first).Pressure / 100.0:0.0}";
        public int Speed => Net.StateAt(new(1, 0, 0), Net.Catalog.KindId("shaft")).Speed;

        /// <summary>Work out of a unit of steam that came from the boiler.</summary>
        public (double Work, double Yield) Measure(int warm = 3000, int steps = 600)
        {
            for (int i = 0; i < warm; i++) Net.Step();
            long work = 0, steam = 0;
            for (int i = 0; i < steps; i++) { Net.Step(); work += _load.Flow(0); steam += Engines[0].LastCycles * 8; }
            return (work / (double)steps, work / (double)Math.Max(1, steam));
        }

        public override string ToString() => string.Join(", ", Engines.Select(e => $"{e.Def.Name} {e.LastCycles}/{e.Def.MaxCycles}"))
            + $"; steam {Net.StateAt(new(-1, 0, 0), _first).Pressure}, between {(Engines.Count > 1 ? Net.StateAt(new(0, 1, 0), _between).Pressure : 0)} {(Engines.Count > 2 ? Net.StateAt(new(0, 1, 4), _between).Pressure : 0)}, behind {Net.StateAt(new(0, 1, 4 * (Engines.Count - 1)), Net.Catalog.KindId("exhaust_pipe")).Pressure}, shaft {Net.StateAt(new(1, 0, 0), Net.Catalog.KindId("shaft")).Speed}";
    }

    [Theory]
    [InlineData("cornish_boiler", 1)] [InlineData("lancashire_boiler", 2)] [InlineData("water_tube_boiler", 2)]
    public void ABoilerBuiltTurnedToEverySideGetsUpSteam(string name, int fires)
    {
        for (int rotation = 0; rotation < 4; rotation++)
        {
            var sim = PlantBuildTests.Yard();
            PlantMachines.AddTo(sim, works: true);
            sim.Building.Funds = null;
            var nets = sim.Networks;
            ushort kind = nets.Catalog.KindId(name);
            var boiler = PlantBuildTests.Put(sim, name, new(10, 1, 10), rotation);
            var node = sim.Machines.Of(boiler)!.Node!;
            var flue = sim.Building.Connections(name, boiler.Cell, rotation).First(c => c.Kind == "flue").Beyond;
            Assert.True(sim.Building.Build(new BuildOrder(new BuildItem("flue", flue))).Ok);
            nets.AddNode(PlantKit.Chimney("stack", 9, 5_000 * fires), flue + new Int3(1, 0, 0));
            nets.Put(boiler.Cell, kind, "water", 125 * (int)(nets.Catalog.Kinds[kind].VolumePerCell) * boiler.Def.Size.X * boiler.Def.Size.Y * boiler.Def.Size.Z / 250, 15);
            var start = nets.StateAt(boiler.Cell, kind);
            int ready = -1;
            for (int i = 0; i < 6000 && ready < 0; i++)
            {
                node.Add(0, 1000);
                nets.Step();
                if (nets.StateAt(boiler.Cell, kind).Pressure >= 400) ready = i / 10;
            }
            var s = nets.StateAt(boiler.Cell, kind);
            if (rotation == 0) output.WriteLine($"{name}: water {start.Liquid} level {start.Level}, 4 bar after {ready} s, air {node.Air}, smoke {node.Smoke}, {s}");
            Assert.True(name == "water_tube_boiler" ? ready is > 20 and < 90 : ready > 120, $"{ready} s");
            Assert.True(ready > 0, $"{name} turned {rotation}: {s}, air {node.Air}, coal {node.Level(0)}");
            var b = nets.HeatBooks;
            Assert.Equal(b.Held, b.Fired + b.Brought - b.Worked - b.ToRooms - b.Vented);
        }
    }

    /// <summary>
    /// The shortest way into the open is the best one, as anybody would expect: with an exhaust head an engine runs behind a single cell of pipe as it does behind twelve. With a mere valve at the end it chokes,
    /// since no more goes into a pipe in a step than there is room for in it.
    /// </summary>
    [Theory]
    [InlineData("slide_engine")] [InlineData("mill_engine")] [InlineData("fast_engine")] [InlineData("low_cylinder")] [InlineData("great_turbine")]
    public void AShortExhaustWithAHeadDoesNotChokeAnEngine(string name)
    {
        var at = new Dictionary<(string Pipe, int Cells, bool Head), int>();
        foreach (string pipe in new[] { "steam_pipe", "exhaust_pipe" })
            foreach (int cells in new[] { 1, 4, 12 })
                foreach (bool head in new[] { true, false })
                {
                    var net = new NetworkSim();
                    net.KeepsBooks = true;
                    var c = net.Catalog;
                    PlantKit.AddWorksTo(c);
                    ushort first = c.AddKind(PlantKit.WaterTubes with { Name = "endless", VolumePerCell = 1_000_000, Stands = 9000 }), kind = c.KindId(pipe), shaft = c.KindId("shaft");
                    net.AddSegment(new(-1, 0, 0), first);
                    net.AddSegment(new(1, 0, 0), shaft);
                    for (int k = 0; k < cells; k++) net.AddSegment(new(-k, 1, 0), kind);
                    var engine = net.AddNode(c.Nodes.First(n => n.Name == name), new(0, 0, 0));
                    int boils = name is "great_turbine" ? 190 : 160;
                    net.Put(new(-1, 0, 0), first, "water", 600_000, boils);
                    net.AddNode(new NetworkNodeDef("fire", 200_000, NetworkPortDef.Out("heat", 1) with { UpTo = boils }), new(-1, 0, 0));
                    var end = net.AddNode(head ? c.Nodes.First(n => n.Name == "exhaust_head") : PlantKit.Whistle("vent", 4000), new(1 - cells, 1, 0));
                    net.AddNode(new NetworkNodeDef("load", 100_000, NetworkPortDef.In("rotation", 1) with { From = 250, Full = 300 }), new(1, 0, 0));
                    for (int i = 0; i < 600; i++) net.Step();
                    long strokes = engine.TotalCycles;
                    for (int i = 0; i < 300; i++) net.Step();
                    at[(pipe, cells, head)] = (int)(engine.TotalCycles - strokes);
                    var state = net.StateAt(new(0, 1, 0), kind);
                    output.WriteLine($"{name} {pipe} {cells} {(head ? "head " : "valve")}: {engine.TotalCycles - strokes} of {300 * engine.Def.MaxCycles}, {net.StateAt(new(1, 0, 0), shaft).Speed} turns, behind {state.Pressure}, water {state.Liquid}, out {end.Flow(0)}");
                    var b = net.HeatBooks;
                    Assert.Equal(b.Held, b.Fired + b.Brought - b.Worked - b.ToRooms - b.Vented);
                }
        foreach (string pipe in new[] { "steam_pipe", "exhaust_pipe" })
        {
            Assert.InRange(at[(pipe, 1, true)], at[(pipe, 12, false)] * 95 / 100, int.MaxValue);
            Assert.InRange(at[(pipe, 1, true)], at[(pipe, 12, true)] * 95 / 100, at[(pipe, 12, true)] * 105 / 100);
        }
    }

    /// <summary>An engine in another size is the same engine for another boiler: it takes and gives that much, and makes as much out of its steam.</summary>
    [Theory]
    [InlineData("slide_engine", 3, 8)] [InlineData("slide_engine", 1, 4)] [InlineData("mill_engine", 1, 2)] [InlineData("slide_engine", 2, 1)]
    public void AnEngineComesInSizes(string name, int part, int of)
    {
        foreach (int boils in new[] { 125, 144, 160 })
        {
            var whole = Run(PlantKit.WorksEngines.First(e => e.Name == name));
            foreach (bool open in new[] { false, true })
            {
                var sized = Run(PlantKit.InSize(PlantKit.WorksEngines.First(e => e.Name == name), part, of, open));
                output.WriteLine($"{name} {part}/{of} {(open ? "open" : "pipe")} at {boils} °C, {sized.Bar} hundredths of a bar: {sized.Steam:0.0} steam to {sized.Work:0.0} work a step, whole {whole.Steam:0.0} to {whole.Work:0.0}; turns {sized.Speed} and {whole.Speed}");
                // All goes by whole units, so a very small one loses up to one of work in every step.
                Assert.InRange(sized.Steam, whole.Steam * part / of - 1, whole.Steam * part / of + 1);
                Assert.InRange(sized.Work, whole.Work * part / of - 1, whole.Work * part / of + 1);
            }

            (double Steam, double Work, int Bar, int Speed) Run(NetworkNodeDef def)
            {
                var net = new NetworkSim();
                net.KeepsBooks = true;
                var c = net.Catalog;
                PlantKit.AddTo(c);
                c.AddNode(def);
                PlantKit.AddWorksTo(c);
                ushort first = c.AddKind(PlantKit.WaterTubes with { Name = "endless", VolumePerCell = 1_000_000, Stands = 9000 }), shaft = c.KindId("shaft"), pipe = c.KindId("exhaust_pipe");
                net.AddSegment(new(-1, 0, 0), first);
                net.AddSegment(new(1, 0, 0), shaft);
                net.AddSegment(new(0, 1, 0), pipe);
                net.AddNode(c.Nodes.First(n => n.Name == "exhaust_head"), new(0, 1, 0));
                var engine = net.AddNode(def, new(0, 0, 0));
                net.Put(new(-1, 0, 0), first, "water", 600_000, boils);
                net.AddNode(new NetworkNodeDef("fire", 200_000, NetworkPortDef.Out("heat", 1) with { UpTo = boils }), new(-1, 0, 0));
                net.AddNode(new NetworkNodeDef("load", 100_000, NetworkPortDef.In("rotation", 1) with { From = 250, Full = 300 }), new(1, 0, 0));
                for (int i = 0; i < 900; i++) net.Step();
                long strokes = engine.TotalCycles, work = 0;
                for (int i = 0; i < 600; i++) { net.Step(); work -= engine.Flow(1); }
                var b = net.HeatBooks;
                Assert.Equal(b.Held, b.Fired + b.Brought - b.Worked - b.ToRooms - b.Vented);
                return ((engine.TotalCycles - strokes) * def.Ports[0].Amount / 600.0, work / 600.0, net.StateAt(new(-1, 0, 0), first).Pressure, net.StateAt(new(1, 0, 0), shaft).Speed);
            }
        }
    }

    [Fact]
    public void AnEngineWhoseStrokeDoesNotComeOutWholeIsRefused() =>
        Assert.Throws<ArgumentException>(() => PlantKit.InSize(PlantKit.WorksEngines.First(e => e.Name == "slide_engine"), 1, 3));

    /// <summary>The kit builds the machine of a name with the game's own node, if there is one: a small slide engine stays a slide engine, with its size on the floor and its shaft at the side.</summary>
    [Fact]
    public void AGamesOwnSizeIsWhatGetsBuilt()
    {
        var sim = PlantBuildTests.Yard();
        sim.Networks.Catalog.AddNode(PlantKit.InSize(PlantKit.WorksEngines.First(e => e.Name == "slide_engine"), 3, 8, exhaustToWorld: true));
        PlantMachines.AddTo(sim, works: true);
        sim.Building.Funds = null;
        var engine = PlantBuildTests.Put(sim, "slide_engine", new(10, 1, 10), 0);
        Assert.Equal(new Int3(3, 2, 1), engine.Def.Size);
        Assert.Equal(3, sim.Machines.Of(engine)!.Node!.Ports[0].Amount);
        Assert.True(sim.Building.Connections("slide_engine", engine.Cell, 0).Single(c => c.Role == NetworkPortRole.Output && c.Medium == "steam").World); // its exhaust wants no pipe
    }

    /// <summary>Three cylinders built in a row as a player would, turned to every side: one shaft through all of them, and the steam from one to the next and nowhere past it.</summary>
    [Fact]
    public void ThreeCylindersInARowAreOneEngine()
    {
        for (int rotation = 0; rotation < 4; rotation++)
        {
            var sim = PlantBuildTests.Yard();
            PlantMachines.AddTo(sim, works: true);
            sim.Building.Funds = null;
            var nets = sim.Networks;
            ushort shaft = nets.Catalog.KindId("shaft"), pipe = nets.Catalog.KindId("steam_pipe");
            var row = new List<NetworkNode>();
            var along = Turned(new(1, 0, 0), rotation);
            var start = new Int3(12, 1, 12);
            BuildConnection[] Of(string name, Int3 cell) => sim.Building.Connections(name, cell, rotation).ToArray();
            void Lay(string what, params Int3[] cells) { foreach (var c in cells) Assert.True(sim.Building.Build(new BuildOrder(new BuildItem(what, c))).Ok, $"{what} at {c}"); }

            Int3? exhaust = null, end = null;
            foreach (string name in new[] { "high_cylinder", "middle_cylinder", "low_cylinder" })
            {
                // Where its corner has to be for its shaft to go on from the piece laid last.
                var corner = start;
                if (end is { } e) corner = start + (e - Of(name, start).Where(c => c.Medium == "rotation").Select(c => c.Beyond).OrderBy(b => Along(b)).First());
                var joints = Of(name, corner);
                Assert.Equal(2, joints.Count(c => c.Medium == "rotation"));
                var engine = PlantBuildTests.Put(sim, name, corner, rotation);
                row.Add(sim.Machines.Of(engine)!.Node!);
                var steam = joints.Where(c => c.Medium == "steam").OrderBy(c => Along(c.Beyond)).ToArray();
                Assert.Equal(2, steam.Length);
                // From the top of the one before: over its end, and down to the side of this one.
                if (exhaust is { } from)
                {
                    var over = steam[0].Beyond with { Y = from.Y };
                    Lay("steam_pipe", from, over);
                    for (int y = from.Y - 1; y >= steam[0].Beyond.Y; y--) Lay("steam_pipe", over with { Y = y });
                }
                else Lay("steam_pipe", steam[0].Beyond);
                exhaust = steam[1].Beyond;
                end = joints.Where(c => c.Medium == "rotation").Select(c => c.Beyond).OrderBy(b => Along(b)).Last();
                Lay("shaft", end.Value);
            }
            Lay("steam_pipe", exhaust!.Value);
            Assert.Single(row.Select(n => nets.NetworkAt(n.Cell + n.Def.Ports[1].Offset, shaft)).Distinct());
            int[] steamNets = row.SelectMany(n => new[] { 0, 2 }.Select(p => nets.NetworkAt(n.Cell + n.Def.Ports[p].Offset, pipe))).ToArray();
            Assert.DoesNotContain(-1, steamNets);
            Assert.Equal((steamNets[1], steamNets[3]), (steamNets[2], steamNets[4]));
            Assert.Equal(4, steamNets.Distinct().Count());

            int Along(Int3 c) => c.X * along.X + c.Z * along.Z;
        }

        static Int3 Turned(Int3 o, int turns)
        {
            for (int i = 0; i < turns; i++) o = Turning.Cell(o, new(1, 1, 1), 1);
            return o;
        }
    }

    /// <summary>The crankshaft lies across a cylinder that lies: the shaft leaves at the side, however the engine is turned, and never in line with the piston.</summary>
    [Theory]
    [InlineData("slide_engine", 1, 1)] [InlineData("mill_engine", 3, 2)]
    public void ALyingEngineTurnsAShaftAtItsSide(string name, int crank, int beside)
    {
        for (int rotation = 0; rotation < 4; rotation++)
        {
            var sim = PlantBuildTests.Yard();
            PlantMachines.AddTo(sim, works: true);
            sim.Building.Funds = null;
            var engine = PlantBuildTests.Put(sim, name, new(10, 1, 10), rotation);
            var shaft = sim.Building.Connections(name, engine.Cell, rotation).Where(c => c.Medium == "rotation").ToArray();
            Assert.Single(shaft);
            Assert.True(sim.Building.Build(new BuildOrder(new BuildItem("shaft", shaft[0].Beyond))).Ok);
            var node = sim.Machines.Of(engine)!.Node!;
            var port = node.Def.Ports.Single(p => p.Medium == "rotation");
            Assert.Equal(shaft[0].Beyond, node.Cell + port.Offset);
            if (rotation == 0) Assert.Equal(new Int3(crank, 0, beside), port.Offset);
            Assert.True(sim.Networks.NetworkAt(shaft[0].Beyond, sim.Networks.Catalog.KindId("shaft")) >= 0);
        }
    }

    private double Yield(int boils, bool vacuum, double load, params string[] row)
    {
        var full = new Bench(boils, vacuum, 5000, row);
        var (work, yield) = full.Measure();
        if (load < 1) (work, yield) = new Bench(boils, vacuum, (int)(work * load), row).Measure();
        output.WriteLine($"{full.Bar,4} {(vacuum ? "vacuum" : "open  ")} load {load:0.00}: {work,6:0.0} work, {yield:0.00} of a unit of steam; {full}");
        return yield;
    }

    /// <summary>What a player gains with every step up: the same steam does more, but only where it is used as it wants to be.</summary>
    [Fact]
    public void EveryStepOfTheAgeGetsMoreOutOfTheSameSteam()
    {
        double slide = Yield(152, false, 1, "slide_engine"), cold = Yield(152, true, 1, "slide_engine"), mill = Yield(152, true, 1, "mill_engine");
        double compound = Yield(180, true, 1, "high_cylinder", "low_cylinder"), triple = Yield(198, true, 1, "high_cylinder", "middle_cylinder", "low_cylinder"), turbine = Yield(198, true, 1, "great_turbine");
        Assert.True(cold > slide * 1.2 && mill > cold * 1.15 && compound > mill * 1.3 && triple > compound * 1.15 && turbine > triple, $"{slide:0.00} {cold:0.00} {mill:0.00} {compound:0.00} {triple:0.00} {turbine:0.00}");

        // High pressure is wasted on one cylinder, a third cylinder on middling pressure, and a turbine without a vacuum.
        Assert.True(Yield(198, true, 1, "high_cylinder", "low_cylinder") > Yield(198, true, 1, "mill_engine") * 1.25);
        Assert.True(Yield(180, true, 1, "high_cylinder", "middle_cylinder", "low_cylinder") < compound * 1.12);
        Assert.True(Yield(198, false, 1, "great_turbine") < Yield(198, false, 1, "high_cylinder", "low_cylinder"));
    }

    [Fact]
    public void AThrottledEngineWastesSteamAtPartLoadAndTripGearDoesNot()
    {
        double Lost(string engine) => 1 - Yield(152, true, 0.35, engine) / Yield(152, true, 1, engine);
        double slide = Lost("slide_engine"), mill = Lost("mill_engine");
        output.WriteLine($"lost at a third of the load: slide {slide:0.00}, mill {mill:0.00}");
        Assert.InRange(slide, 0.15, 0.4);
        Assert.True(mill < slide * 0.8);
    }

    [Fact]
    public void AFastEngineIsUpToSpeedLongBeforeAMillEngine()
    {
        int Until(string engine)
        {
            var bench = new Bench(180, false, 40, engine);
            for (int i = 0; i < 1000; i++)
            {
                bench.Net.Step();
                if (bench.Speed >= 250) return i;
            }
            return 1000;
        }
        int fast = Until("fast_engine"), mill = Until("mill_engine");
        output.WriteLine($"at 250 turns after {fast} and {mill} steps");
        Assert.True(fast < 60 && mill > fast * 3);
    }

    [Fact]
    public void OnlyWhoAsksForThemHasThem()
    {
        var plain = new NetworkSim();
        PlantKit.AddCondensingTo(plain.Catalog);
        PlantKit.AddDraughtTo(plain.Catalog);
        Assert.False(plain.Catalog.TryKindId("lancashire_boiler", out _));
        var sim = PlantBuildTests.Yard();
        PlantMachines.AddTo(sim, works: true);
        foreach (var made in PlantKit.WorksMachines) Assert.NotNull(sim.Building.DefOf(made.Name));
        Assert.NotNull(sim.Building.DefOf("steel_steam_pipe"));
        Assert.Throws<ArgumentException>(() => plain.Catalog.AddNode(PlantKit.ExpansionEngine("odd") with { Expansion = new(0, 1, 2) { Span = -1 } }));
    }
}
