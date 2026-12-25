using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;

// A plant that really runs, with what no level has yet: furnaces on flues, chimneys, belts, the slide engine. Here one sees whether the models meet their pipes and
// show what the simulation says; the other pages only play it.
public sealed partial class SteamSheet
{
    private Simulation? _works;
    private readonly List<(NetworkNode Node, Entity Thing)> _fires = new();

    private void BuildWorks()
    {
        (_camera.Yaw, _camera.Pitch, _camera.SizeGoal, _camera.Target) = (20, 30, 28, new(15f, 3.4f, 9f));
        var table = MaterialTable.CreateDefault();
        SteamHall.AddMaterials(table);
        var world = new World(table, EntityDefTable.CreateDefault());
        world.SetSolidBox(new(0, 0, 0), new(33, 0, 33), table.Id("stokehold"));
        var sim = _works = new Simulation(world);
        PlantMachines.AddTo(sim, fuel: null, ash: null, works: true);
        PlantFaults.AddTo(sim);
        _fires.Clear();
        _tried.Clear();
        var net = sim.Networks;
        // A pipe with water without end in it, for steam that comes from elsewhere.
        ushort endless = net.Catalog.AddKind(PlantKit.WaterTubes with { Name = "endless", VolumePerCell = 1_000_000, Stands = 9000 });
        ushort Kind(string name) => net.Catalog.KindId(name);

        Entity Stand(string name, int x, int y, int z, int rotation = 0)
        {
            var e = sim.Entities.Spawn(name, new Int3(x, y, z), rotation);
            if (e == null) throw new InvalidOperationException($"No room for {name} at {x},{y},{z}.");
            _tried.Add(e);
            return e;
        }
        Int3 End(Entity e, Func<BuildConnection, bool> which) => sim.Building.Connections(e.Def.Name, e.Cell, e.Rotation).First(which).Beyond;
        NetworkNode NodeOf(Entity e) => sim.Machines.Of(e)?.Node!;

        // Three fires, each with a chimney of its own, whose damper lets through enough, too little and hardly anything.
        int last = 0;
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--ports="))?[8..] is { } asked)
            foreach (string name in asked.Split(','))
            {
                var size = world.EntityDefs[name].Size;
                GD.Print($"{name} {size.X}x{size.Y}x{size.Z}: " + string.Join("; ", sim.Building.Connections(name, default, 0).Select(c => $"{c.Medium}{(c.Kind == c.Medium ? "" : " " + c.Kind)} {c.Cell.X},{c.Cell.Y},{c.Cell.Z} -> {c.Beyond.X},{c.Beyond.Y},{c.Beyond.Z}{(c.World ? " open" : "")}")));
            }
        foreach (var (x, chimney, damper, far) in new[] { (1, "short_chimney", 1000, 0), (9, "chimney", 55, 0), (18, "tall_chimney", 10, 2) })
        {
            var furnace = Stand("furnace", x, 1, 3, 2);
            Stand("boiler", x, 2, 3, 2);
            net.Put(new(x, 2, 3), Kind("boiler"), "water", 250, 140);
            net.AddNode(new NetworkNodeDef($"cooler{x}", 600, NetworkPortDef.In("heat", 1) with { From = 140, Full = 160 }), new(x, 2, 3));
            var back = End(furnace, c => c.Kind == "flue");
            int to = x + 4 + far;
            for (int i = back.X; i < to; i++) net.AddSegment(back with { X = i }, Kind("flue"));
            var stack = Stand(chimney, to, 1, back.Z);
            NodeOf(stack).Opening = damper;
            _fires.Add((NodeOf(furnace), stack));
            last = to - 1;
        }
        // Along a branch of the last flue what helps it, and what lives by it.
        int aside = last;
        for (int z = 3; z < 11; z++) net.AddSegment(new(aside, 1, z), Kind("flue"));
        for (int i = 0; i < 5; i++) Stand(new[] { "electric_flue_fan", "steam_jet", "economiser", "superheater", "flue_fan" }[i], aside + 1, 1, 6 + i);
        Stand("draught_gauge", aside, 1, 11);

        // Belts: a shaft that is driven at each of them, and something to turn.
        void Turns(string name, Int3 at, int gives) => net.AddNode(new NetworkNodeDef(name, gives, NetworkPortDef.Out("rotation", 1) with { UpTo = 300, Flywheel = 4000 }), at);
        void Takes(string name, Int3 at, int takes) => net.AddNode(new NetworkNodeDef(name, takes, NetworkPortDef.In("rotation", 1) with { From = 100, Full = 300, Flywheel = 1000 }), at);
        foreach (var (name, x, z, load) in new[] { ("belt_drive", 5, 9, 60), ("belt_drive", 5, 14, 60), ("great_belt", 13, 9, 300) })
        {
            var belt = Stand(name, x, 1, z);
            var ends = sim.Building.Connections(name, belt.Cell, 0).Select(c => c.Beyond).ToArray();
            for (int i = -1; i <= 1; i++) net.AddSegment(ends[0] + new Int3(0, 0, i), Kind("shaft"));
            for (int i = 0; i <= 1; i++) net.AddSegment(ends[1] + new Int3(0, 0, i), Kind("shaft"));
            Turns($"motor{x}{z}", ends[0], 600);
            Takes($"load{x}{z}", ends[1] + new Int3(0, 0, 1), load);
        }
        var hanging = Stand("line_belt", 17, 1, 13);
        for (int x = 15; x <= 19; x++) net.AddSegment(new(x, 4, 13), Kind("shaft"));
        for (int x = 18; x <= 19; x++) net.AddSegment(new(x, 1, 13), Kind("shaft"));
        Turns("overhead", new(15, 4, 13), 200);
        Takes("bench", new(19, 1, 13), 30);

        // From one storey to the next: a piece of the floor above, with a hole for the belt.
        var (hole, boards) = (new Int3(27, 4, 19), sim.World.Materials.Id("hall_boards"));
        sim.World.SetSolidBox(new(24, 4, 16), new(30, 4, 20), boards);
        sim.World.SetSolid(hole, MaterialTable.Air);
        Stand("storey_belt", 27, 1, 19);
        for (int x = 25; x <= 29; x++) net.AddSegment(new(x, 5, 19), Kind("shaft"));
        for (int x = 28; x <= 29; x++) net.AddSegment(new(x, 1, 19), Kind("shaft"));
        Turns("upstairs", new(25, 5, 19), 200);
        Takes("downstairs", new(29, 1, 19), 30);

        // The slide engine; its steam comes below, with that of the others.
        var engine = Stand("slide_engine", 9, 1, 14);
        foreach (var c in sim.Building.Connections("slide_engine", engine.Cell, 0))
        {
            if (c.Medium == "rotation") for (int i = 0; i < 2; i++) net.AddSegment(c.Beyond + new Int3(0, 0, i), Kind("shaft"));
        }
        // In front the later years: boilers with their fires in them, each with a chimney, and the mill engine.
        foreach (var (name, x, boils) in new[] { ("cornish_boiler", 1, 140), ("lancashire_boiler", 7, 165), ("water_tube_boiler", 14, 190) })
        {
            var boiler = Stand(name, x, 1, 20, 2);
            net.Put(boiler.Cell, Kind(name), "water", 1500, boils);
            net.AddNode(new NetworkNodeDef($"{name}_cooler", 1200, NetworkPortDef.In("heat", 1) with { Kind = name, From = boils, Full = boils + 20 }), boiler.Cell);
            var back = End(boiler, c => c.Kind == "flue");
            net.AddSegment(back, Kind("flue"));
            _fires.Add((NodeOf(boiler), Stand("short_chimney", back.X + 1, 1, back.Z)));
        }
        var mill = End(Stand("mill_engine", 19, 1, 23), c => c.Medium == "rotation");
        for (int i = 0; i < 3; i++) net.AddSegment(mill + new Int3(0, 0, i), Kind("shaft"));
        Takes("drive_mill", mill + new Int3(0, 0, 2), 250);
        // Three cylinders over one shaft: what one lets go, the next takes, over the gap and down.
        foreach (var (name, x, z) in new[] { ("high_cylinder", 2, 29), ("middle_cylinder", 5, 29), ("low_cylinder", 8, 29) })
        {
            Stand(name, x, 1, z);
            net.AddSegment(new(x + 2, 1, z), Kind("shaft"));
            if (name == "low_cylinder") break;
            foreach (var at in new Int3[] { new(x + 1, 3, z), new(x + 2, 3, z), new(x + 2, 2, z) }) net.AddSegment(at, Kind("steam_pipe"));
        }
        Takes("drive_row", new(10, 1, 29), 200);
        // The great turbine with its generator, and the fast engine with a small one.
        Stand("great_turbine", 14, 1, 29);
        net.AddSegment(new(19, 1, 29), Kind("shaft"));
        Stand("great_generator", 20, 1, 29);
        Stand("fast_engine", 26, 1, 29);
        net.AddSegment(new(27, 1, 29), Kind("shaft"));
        Stand("generator", 28, 1, 29);
        Takes("drive_fast", new(27, 1, 29), 40);
        // Behind each the open air, or the steam would soon stand still.
        foreach (var (at, into, boils) in new[] { (new Int3(9, 4, 29), new Int3(1, 2, 29), 190), (new(14, 3, 29), new(13, 1, 29), 190), (new(26, 3, 29), new(25, 1, 29), 160), (new(19, 3, 23), new(18, 1, 23), 160), (new(9, 3, 14), new(8, 1, 14), 155) })
        {
            net.AddSegment(at, Kind("exhaust_pipe"));
            net.AddSegment(into, endless);
            net.Put(into, endless, "water", 600_000, boils);
            net.AddNode(new NetworkNodeDef($"fire{at.X}_{at.Z}", 200_000, NetworkPortDef.Out("heat", 1) with { UpTo = boils }), into);
            Stand("exhaust_head", at.X, at.Y, at.Z);
        }

        // The upright engine, with a shaft that goes up from its top as in the mill of level 2.
        LargeMachines.AddUprightTo(sim);
        Stand(LargeMachines.Upright, 27, 1, 22);
        var steamed = new Int3(30, 2, 23);
        net.AddSegment(steamed, endless);
        net.Put(steamed, endless, "water", 600_000, 160);
        net.AddNode(new NetworkNodeDef("fire_upright", 200_000, NetworkPortDef.Out("heat", 1) with { UpTo = 160 }), steamed);
        for (int y = 6; y <= 9; y++) net.AddSegment(new(28, y, 22), Kind("shaft"));
        Takes("drive_upright", new(28, 9, 22), 40);

        for (int i = 0; i < Math.Max(Skip, 1) * 60; i++) StepWorks();
        if (OS.GetCmdlineUserArgs().Contains("--pressures"))
            foreach (var n in _tried.Select(NodeOf).Where(n => n != null))
                GD.Print($"{n.Def.Name}: " + string.Join(", ", n.Def.Ports.Select((port, i) => net.TryGetState(net.NetworkAt(n.Cell + port.Offset, port.Kind is { } own ? Kind(own) : Kind("steam_pipe")), out var a) || net.TryGetState(net.NetworkAt(n.Cell + port.Offset, endless), out a) ? $"{port.Medium} {a.Pressure} at {a.Celsius}, steam {a.Gas} water {a.Liquid}" : port.Medium)) + $"; {n.TotalCycles} strokes, {n.LastCycles}, speed {string.Join("/", n.Def.Ports.Select((q, i) => q.Medium == "rotation" ? net.Reading(n, i) : 0))}");
        if (OS.GetCmdlineUserArgs().Contains("--ail"))
        {
            sim.Machines.Faults.Set(_tried.Where(e => e.Def.Name == "belt_drive").Last(), "slipping_belt", 850);
            for (int i = 0; i < 20 * 60; i++) StepWorks();
        }

        var view = new WorldView { Name = "WorldView" };
        _stage!.AddChild(view);
        view.Init(world);
        var models = EntityModels.CreateDefault(Furnishing.Boiler);
        PlantModels.Register(models);
        SteamProps.Register(models);
        var things = new EntityView { Name = "Things" };
        _stage.AddChild(things);
        things.Init(world, view, models, _ => null);
        foreach (var (x, z) in new[] { (24.4f, 16.4f), (30.6f, 16.4f), (24.4f, 20.6f), (30.6f, 20.6f) })
        {
            var column = SteamHall.Column(3);
            column.Position = new(x, 1, z);
            _stage!.AddChild(column);
        }
        _stage.AddChild(_pipes = PipeView.Create(sim, view, _puffs, new Dictionary<string, PipeLook>(SteamProps.Pipes) { ["endless"] = SteamProps.Pipes["steel_steam_pipe"] }));
        _stage.AddChild(_machines = MachineView.Create(sim, things, _pipes, _puffs));
        _stage.AddChild(_steam = SteamView.Create(sim, things, _pipes, _puffs));
        _nextWords = 0;
    }

    private void StepWorks()
    {
        foreach (var (fire, _) in _fires) fire.Add(0, 1000);
        _works!.Step();
        // The steam that is let go comes down as water; here it runs off, or in a minute the yard is a pond.
        if (_works.Tick % 6 == 0)
            for (int x = 0; x < 33; x++)
                for (int z = 0; z < 33; z++)
                    if (_works.World.GetFill(new(x, 1, z)) is { Amt: > 0 } wet) _works.World.SetFill(new(x, 1, z), wet.Mat, 0);
    }

    private void ShowWorks(double delta)
    {
        const int every = Simulation.MaterialInterval;
        (_pipes.Pace, _machines.Pace, _steam.Pace) = (_pace, _pace, _pace);
        _machines.Between = _steam.Between = Mathf.Min(1, (_works!.Tick % every + _pace * (float)Engine.GetPhysicsInterpolationFraction()) / every);
        foreach (string press in Presses)
            if (press.Split(':') is { Length: 2 } p && p[0].ToInt() == _frames) WorksKey(OS.FindKeycodeFromString(p[1]));
        if ((_nextWords -= delta) > 0) return;
        _nextWords = 0.25;
        var rows = _tried.Select(e => (Thing: e, Node: _works.Machines.Of(e)?.Node)).Where(r => r.Node != null).Select(r => r.Thing.Def.Name switch
        {
            "furnace" => $"furnace  air {r.Node!.Air / 10} %, smoke {r.Node.Smoke / 10} %",
            "short_chimney" or "chimney" or "tall_chimney" => $"{r.Thing.Def.Name.Replace('_', ' ')}  damper {r.Node!.Opening / 10} %, smoke {r.Node.Smoke / 10} %",
            "belt_drive" or "great_belt" or "line_belt" or "storey_belt" => $"{r.Thing.Def.Name.Replace('_', ' ')}  slips {r.Node!.Slips / 10} %, {_works.Networks.Reading(r.Node, 0)} to {_works.Networks.Reading(r.Node, 1)} turns",
            "high_cylinder" or "middle_cylinder" or "low_cylinder" or "great_turbine" or "fast_engine" or "mill_engine" or "slide_engine" => $"{r.Thing.Def.Name.Replace('_', ' ')}  works at {r.Node!.LastCycles} of {r.Node.Def.MaxCycles}, {_works.Networks.Reading(r.Node, 1)} turns",
            _ => "",
        }).Where(row => row != "").ToList();
        if (_shot != null && _frames < 12) rows.ForEach(row => GD.Print(row));
        _words.Text = $"{Ui.Tint(Ui.Colours.Accent, "A plant that runs")}\n\n{string.Join("\n", rows)}\n\n{Ui.Key("SPACE")} pause   {Ui.Key("F")} fast   {Ui.Key("B")} stretch the front belt\n{Ui.Key("O")} belts on the loose pulley   {Ui.Key("K")} throw the front belt off or put it on\n{Ui.Key("TAB")} next page";
    }

    private void WorksKey(Key key)
    {
        var front = _tried.Last(e => e.Def.Name == "belt_drive");
        var faults = _works!.Machines.Faults;
        if (key == Key.Space) _pace = _pace == 0 ? 1 : 0;
        else if (key == Key.F) _pace = _pace == 8 ? 1 : 8;
        else if (key == Key.B) faults.Set(front, "slipping_belt", faults.Value(front, "slipping_belt") > 300 ? 0 : 850);
        else if (key == Key.O)
            foreach (var e in _tried.Where(e => e.Def.Name.Contains("belt"))) _works.Machines.Of(e)!.Node!.Opening = _works.Machines.Of(e)!.Node!.Opening > 0 ? 0 : 1000;
        else if (key == Key.K && _works.Machines.Of(front) is { } m)
        {
            if (m.Broken) _works.Machines.Mend(front, 100_000);
            else _works.Machines.Hit(front, 100_000);
        }
    }
}
