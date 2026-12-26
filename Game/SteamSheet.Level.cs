using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using Steam;

// The last page: the wash-house as the game has it, played by a bot, to see the models follow real machines.
public sealed partial class SteamSheet
{
    private SteamGame? _game;
    private SteamBot _bot = null!;
    private PipeView _pipes = null!;
    private MachineView _machines = null!;
    private SteamView _steam = null!;
    private int _pace = 1;
    private bool _ails;
    private double _nextWords;

    private static int Skip => OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--skip="))?[7..].ToInt() ?? 0;

    private static readonly string[] Presses = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--at="))?[5..].Split(',') ?? Array.Empty<string>();

    private void BuildLevel()
    {
        (_camera.Yaw, _camera.Pitch, _camera.SizeGoal, _camera.Target) = (20, 34, 17, new(12.6f, 2, 9.4f));
        SteamHall.AddMaterials(MaterialTables.CreateFlammable()); // for how brick and tile are laid, as in the game
        _game = new SteamGame();
        _bot = new SteamBot(SteamBot.Thrifty);
        _ails = false;
        _tried.Clear();
        var sim = _game.Sim; // it brings its faults with it
        bool crew = OS.GetCmdlineUserArgs().Contains("--crew"); // both hands, as soon as they can be had
        for (int i = 0; i < Skip * 60; i++)
        {
            Step();
            if (crew && i % 60 == 0) _game.Hire();
        }
        if (Skip > 0) GD.Print($"day {_game.Day}, {_game.Clock.TimeOfDay / 3600.0:0.0} h: " + string.Join(", ", _game.Customers.Where(c => c.Signed).Select(c => $"{c.Name} now {c.Share / 10} %, made {SteamGoods.Made(c, _game.Clock.TimeOfDay):0.00}")));
        if (OS.GetCmdlineUserArgs().Contains("--ail")) Ail(600);
        // `--low=180`: the pump stands and nobody looks, until the glass shows so many thousandths.
        if (OS.GetCmdlineUserArgs().FirstOrDefault(v => v.StartsWith("--low="))?[6..].ToInt() is { } low && _game.Find("pump") is { } pump)
        {
            for (int i = 0; i < 60 * 3600 && _game.WaterLevel > low; i++)
            {
                _game.SetOpening(pump, 0);
                _game.Step();
            }
            _pace = 0;
            GD.Print($"water {_game.WaterLevel / 10} %, {_game.Pressure / 100.0:0.0} bar, {_game.Clock.TimeText}");
        }
        if (OS.GetCmdlineUserArgs().Contains("--turned")) Turned();
        if (OS.GetCmdlineUserArgs().Contains("--vacuum")) Vacuum();

        var view = new WorldView { Name = "WorldView" };
        _stage!.AddChild(view);
        view.Init(_game.World);
        // The hour of the clock, or for pictures `--hour=12.5`.
        float? hour = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--hour="))?[7..].ToFloat();
        if (!_plain) _stage!.AddChild(Daylight.Create(_look, () => hour is { } h ? (long)(h * 3600) : _game?.Clock.TimeOfDay ?? 0));
        if (!_plain && _tried.Count == 0) _stage.AddChild(SteamScenery.Worn(_game));
        if (!_plain && _tried.Count == 0) _stage.AddChild(SteamScenery.YardLamps());
        if (!_plain && _tried.Count == 0) _stage.AddChild(SteamScenery.EngineYard()); // what is tried out stands where the street would be
        if (!_plain && _tried.Count == 0) _stage.AddChild(SteamGoods.Create(_game, SteamScenery.GoodsBeside()));
        if (!_plain && _tried.Count == 0)
        {
            var life = SteamScenery.YardLife(() => hour ?? _game!.Clock.TimeOfDay / 3600f, () => 1);
            _stage.AddChild(life);
            if (OS.GetCmdlineUserArgs().Contains("--feast")) Feasts(life, SteamScenery.YardFeast(() => true, _puffs, () => new Vector3[] { new(9.4f, 5.2f, 7.7f) }), 3, 18);
        }
        foreach (var engine in _tried.Where(e => e.Def.Name is "condensing_engine" or "condensing_turbine"))
        {
            var wall = SteamProps.ShaftOut();
            wall.Show(new SteamSigns(), 0); // no customer, so no sign on it
            wall.Position = new(engine.Cell.X + engine.Size.X + 1.5f, 1, engine.Cell.Z + 0.5f);
            _stage.AddChild(wall);
        }
        // The steam comes through a wall, and the water that has been steam runs into a tank.
        foreach (var e in _tried)
        {
            var b = new ModelBuilder();
            if (e.Def.Name is "condensing_engine" or "condensing_turbine")
            {
                b.Add(ModelKit.Box(Stuff.Of(Laid.Brick, new(0.35f, 0.175f, 0.12f), new(0.17f, 0.12f, 0.095f), 0.7f), new(0.80f, 1.5f, 0.98f), 0.01f), new(-0.60f, 0.75f, 0.5f));
                b.Add(ModelKit.Box(Stuff.Enamel(SteamProps.Black, 0.4f), new(0.88f, 0.07f, 1.06f), 0.02f), new(-0.60f, 1.53f, 0.5f));
            }
            else if (e.Def.Name == "electric_air_pump")
            {
                b.Add(ModelKit.Disc(Stuff.Enamel(SteamProps.Bottle, 0.3f), 0.30f, 0.74f, 0.03f, 32), new(0.5f, 0.37f, 1.60f));
                foreach (float y in new[] { 0.10f, 0.66f }) b.Add(ModelKit.Disc(Stuff.Metal(new(0.90f, 0.64f, 0.27f), 0.24f), 0.315f, 0.05f, 0.01f, 32), new(0.5f, y, 1.60f));
            }
            else continue;
            var box = b.Build("End");
            box.Position = new(e.Cell.X, 1, e.Cell.Z);
            _stage.AddChild(box);
        }
        // The cooling water comes from the river, through a box of bricks at the end of each pipe.
        foreach (var condenser in _tried.Where(e => e.Def.Name == "surface_condenser"))
        {
            var b = new ModelBuilder();
            b.Add(ModelKit.Box(Stuff.Of(Laid.Brick, new(0.35f, 0.175f, 0.12f), new(0.17f, 0.12f, 0.095f), 0.7f), new(0.9f, 0.8f, 0.5f), 0.01f), new(0, 0.4f, 0));
            b.Add(ModelKit.Box(Stuff.Enamel(SteamProps.Black, 0.4f), new(0.98f, 0.07f, 0.58f), 0.02f), new(0, 0.83f, 0));
            var box = b.Build("River");
            box.Position = new(condenser.Cell.X + 2.5f, 1, condenser.Cell.Z + 4.75f);
            _stage.AddChild(box);
        }
        var people = new List<AgentView>();
        var models = EntityModels.CreateDefault(Furnishing.Boiler);
        PlantModels.Register(models);
        SteamProps.Register(models, pumpFeeds: true);
        var things = new EntityView { Name = "Things" };
        _stage.AddChild(things);
        things.Init(_game.World, view, models, id => people.FirstOrDefault(v => v.Agent.Id == id)?.Hand);
        _stage.AddChild(_pipes = PipeView.Create(sim, view, _puffs, SteamProps.Pipes));
        _stage.AddChild(_machines = MachineView.Create(sim, things, _pipes, _puffs));
        _stage.AddChild(_steam = SteamView.Create(sim, things, _pipes, _puffs));
        foreach (var agent in sim.Agents)
        {
            var person = AgentView.Create(agent, new(0.30f, 0.20f, 0.13f), _game.World, SteamCrew.Of(agent.Name));
            _stage.AddChild(person);
            people.Add(person);
        }
        _nextWords = 0;
    }

    /// <summary>For `--turned`: each machine four times, a quarter turn on from one to the next, with a piece of pipe or shaft at each of its ports, so that one sees whether the models meet them.</summary>
    private void Turned()
    {
        var sim = _game!.Sim;
        int column = 0;
        PlantMachines.AddTo(sim, condensing: true);
        foreach (string name in new[] { "small_engine", "steam_pump", "steam_valve", "boiler" })
        {
            for (int turn = 0; turn < 4; turn++)
            {
                var at = new Int3(3 + 5 * turn, 1, 16 + (column == 3 ? 5 : 2 * column) + (column == 0 ? -1 : 0));
                if (column == 0) at = at with { X = 3 + 5 * turn, Z = 14 };
                if (name == "boiler") sim.Entities.Spawn("firebox", at, turn);
                var e = sim.Entities.Spawn(name, name == "boiler" ? at + Int3.Up : at, turn);
                GD.Print($"{name} turned {turn}: {(e == null ? "no room" : $"cells {e.Cell} size {e.Size}")}");
                if (e != null && sim.Building.ThingOf(e) is { } thing)
                    foreach (var c in sim.Building.Connections(thing.Def.Name, e.Cell, e.Rotation)) GD.Print($"   {c.Medium} at {c.Cell} beyond {c.Beyond}");
            }
            column++;
        }
    }

    /// <summary>
    /// For `--vacuum`: beside the wash-house a condensing engine and a turbine, each with its boiler, its condenser with cold water and its air pump, run for
    /// three minutes. The turbine's joint leaks with `--ail`.
    /// </summary>
    private void Vacuum()
    {
        var sim = _game!.Sim;
        var net = sim.Networks;
        PlantMachines.AddTo(sim, condensing: true);
        sim.Machines.Faults.Add(PlantFaults.AirLeak);
        var c = net.Catalog;
        ushort Kind(string name) => c.KindId(name);
        ushort boiler = c.AddKind(PlantKit.Boiler with { Name = "great_boiler", VolumePerCell = 20_000 });
        foreach (var (name, long_, boils, z) in new[] { ("condensing_engine", 2, 152, 16), ("condensing_turbine", 3, 184, 23) })
        {
            const int x = 5;
            net.AddSegment(new(x - 1, 1, z), boiler);
            net.Put(new(x - 1, 1, z), boiler, "water", 15_000, boils);
            net.AddNode(new NetworkNodeDef(name + "_fire", 20_000, NetworkPortDef.Out("heat", 1) with { UpTo = boils }), new(x - 1, 1, z));
            var engine = sim.Entities.Spawn(name, new Int3(x, 1, z), 0);
            for (int i = 0; i < 2; i++) net.AddSegment(new(x + long_ + i, 1, z), Kind("shaft")); // into a wall, to whoever uses it
            net.AddNode(new NetworkNodeDef(name + "_load", 400, NetworkPortDef.In("rotation", 1) with { From = 250, Full = 300 }), new(x + long_, 1, z));
            int end = x + long_ + 2;
            for (int i = x; i <= end; i++) net.AddSegment(new(i, 2, z), Kind("exhaust_pipe"));
            net.AddSegment(new(end, 1, z), Kind("exhaust_pipe"));
            var condenser = sim.Entities.Spawn("surface_condenser", new Int3(end + 1, 1, z), 0);
            for (int i = 0; i < 5; i++) net.AddSegment(new(end + 3, 1, z + i), Kind("water_pipe"));
            net.Put(new(end + 3, 1, z), Kind("water_pipe"), "water", 180, 15);
            net.AddNode(new NetworkNodeDef(name + "_river", 2000, NetworkPortDef.In("heat", 1) with { From = 15, Full = 25 }), new(end + 3, 1, z + 1));
            var pump = sim.Entities.Spawn("electric_air_pump", new Int3(end, 1, z + 1), 1);
            net.AddSegment(new(end, 1, z + 1), Kind("wire"));
            net.AddNode(new NetworkNodeDef(name + "_current", 20, NetworkPortDef.Out("power", 1)), new(end, 1, z + 1));
            net.AddSegment(new(end, 1, z + 2), Kind("water_pipe"));
            net.AddNode(new NetworkNodeDef(name + "_hot_well", 40, NetworkPortDef.In("water", 1)), new(end, 1, z + 2));
            if (engine == null || condenser == null || pump == null) GD.Print($"{name}: no room for {(engine == null ? "it" : condenser == null ? "its condenser" : "its pump")}");
            else _tried.AddRange(new[] { engine, condenser, pump });
        }
        for (int i = 0; i < 180 * 60; i++) Step();
        if (OS.GetCmdlineUserArgs().Contains("--ail"))
        {
            sim.Machines.Faults.Set(_tried[^2], "air_leak", 700);
            for (int i = 0; i < 180 * 60; i++) Step();
        }
    }

    private readonly List<Entity> _tried = new();

    /// <summary>Saves the level and loads it again while it is on show.</summary>
    private void Reload()
    {
        using var file = new System.IO.MemoryStream();
        _game!.Save(file);
        file.Position = 0;
        _game.Load(file);
    }

    private void Wreck()
    {
        foreach (var m in _game!.Sim.Machines.All.ToList())
            if (m.Entity is { } e && _steam.SignsOf(e) != null)
            {
                if (m.Broken) _game.Sim.Machines.Mend(e, 100_000);
                else _game.Sim.Machines.Hit(e, 100_000);
            }
    }

    private void Step()
    {
        _bot.Act(_game!);
        _game!.Step();
        // `--dry=600`: the bearings stay so many thousandths dry, whoever oils them.
        if (OS.GetCmdlineUserArgs().FirstOrDefault(v => v.StartsWith("--dry="))?[6..].ToInt() is { } dry)
            foreach (var engine in _game!.Sim.Machines.All)
                if (engine.Entity is { } e && _game.Sim.Machines.Faults.DefOf(SteamGame.Bearing)!.On.Contains(e.Def.Name)) _game.Sim.Machines.Faults.Set(e, SteamGame.Bearing, dry);
    }

    public override void _PhysicsProcess(double delta)
    {
        for (int i = 0; i < _pace; i++)
            if (_game != null) Step();
            else if (_works != null) StepWorks();
    }

    private void ShowLevel(double delta)
    {
        const int every = Simulation.MaterialInterval;
        (_pipes.Pace, _machines.Pace, _steam.Pace) = (_pace, _pace, _pace);
        _machines.Between = _steam.Between = Mathf.Min(1, (_game!.Sim.Tick % every + _pace * (float)Engine.GetPhysicsInterpolationFraction()) / every);
        // For pictures: `--at=30:R,60:K` presses keys at those frames.
        foreach (string press in Presses)
            if (press.Split(':') is { Length: 2 } p && p[0].ToInt() == _frames) LevelKey(OS.FindKeycodeFromString(p[1]));
        if ((_nextWords -= delta) > 0) return;
        _nextWords = 0.25;
        foreach (var e in _tried)
            if (_frames < 60 && _steam.SignsOf(e) is { } s) GD.Print($"{e.Def.Name}: speed {s.Speed:0.00} pressure {s.Pressure:0.00} vacuum {s["vacuum"]:0.00} turn {s.Turn:0.0}");
        long time = _game.Clock.TimeOfDay;
        string rows = string.Join("\n", _game.Sim.Machines.All.Where(m => m.Entity != null && _steam.SignsOf(m.Entity) != null).Select(m => $"{SteamDefs.Title(m.Entity!.Def.Name)}  {Ui.Tint(Ui.Colours.Dim, About(m))}"));
        _words.Text = $"{Ui.Tint(Ui.Colours.Accent, $"The engine yard, day {_game.Day}, {time / 3600}:{time / 60 % 60:00}")}\n\n{rows}\n\n"
            + $"{Ui.Key("SPACE")} pause   {Ui.Key("F")} fast   {Ui.Key("B")} let pump and valve go bad\n{Ui.Key("R")} save and load   {Ui.Key("K")} wreck or mend\n{Ui.Key("TAB")} next page   {Ui.Key("Q E")} turn";
    }

    private string About(Machine m)
    {
        var s = _steam.SignsOf(m.Entity!)!;
        string ails = string.Concat(_game!.Sim.Machines.Faults.Of(m.Entity!).Where(f => f.Stage != FaultStage.None).Select(f => $", {f.Def.Name.Replace('_', ' ')}"));
        return (m.Def?.Name switch
        {
            "firebox" => $"fire {s.Fire * 100:0} %", "boiler" => $"pressure {s.Pressure * 100:0} %, water {s.Level * 100:0} %",
            "small_engine" => $"speed {s.Speed * 100 / 0.75f:0} %", "steam_pump" or "steam_valve" => $"open {s["opening"] * 100:0} %", _ => "",
        }) + ails;
    }

    /// <summary>Lets all that can ail go bad, or mends it again. By a switch of its own: after some play a machine has a little of a fault anyhow.</summary>
    private void Ail(int value)
    {
        var faults = _game!.Sim.Machines.Faults;
        bool bad = _ails = !_ails;
        foreach (var m in _game.Sim.Machines.All)
            foreach (var fault in faults.Defs)
                if (m.Entity is { } e && fault.On.Contains(e.Def.Name)) faults.Set(e, fault.Name, bad ? value : 0);
    }

    private void LevelKey(Key key)
    {
        if (key == Key.Space) _pace = _pace == 0 ? 1 : 0;
        else if (key == Key.F) _pace = _pace == 8 ? 1 : 8;
        else if (key == Key.B) Ail(600);
        else if (key == Key.R) Reload();
        else if (key == Key.K) Wreck();
    }

    /// <summary>`--feast`: as if the great order had just been kept.</summary>
    private static void Feasts(StreetLife life, Feast feast, float from, float to)
    {
        life.GetParent().AddChild(feast);
        feast.Cheer();
        SteamScenery.Gather(life, from > 4 ? 16.5f : 17.2f, from, to, Feast.Lasts);
        if (life.GetParent().FindChild("MillWindows", true, false) is MillWindows windows) windows.Feast = Feast.Lasts;
    }
}
