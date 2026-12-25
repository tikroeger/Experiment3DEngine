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
    private double _nextWords;

    private static int Skip => OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--skip="))?[7..].ToInt() ?? 0;

    private static readonly string[] Presses = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--at="))?[5..].Split(',') ?? Array.Empty<string>();

    private void BuildLevel()
    {
        (_camera.Yaw, _camera.Pitch, _camera.SizeGoal, _camera.Target) = (215, 34, 13, new(9.5f, 1.5f, 9f));
        _game = new SteamGame();
        _bot = new SteamBot(SteamBot.Thrifty);
        var sim = _game.Sim;
        PlantFaults.AddTo(sim);
        for (int i = 0; i < Skip * 60; i++) Step();
        if (OS.GetCmdlineUserArgs().Contains("--ail")) Ail(600);
        if (OS.GetCmdlineUserArgs().Contains("--turned")) Turned();

        var view = new WorldView { Name = "WorldView" };
        _stage!.AddChild(view);
        view.Init(_game.World);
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
            var person = AgentView.Create(agent, new(0.30f, 0.20f, 0.13f), _game.World, Outfits.Plain(new(0.30f, 0.20f, 0.13f)) with { Hat = HatStyle.FlatCap });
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
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_game == null) return;
        for (int i = 0; i < _pace; i++) Step();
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
        long time = _game.Clock.TimeOfDay;
        string rows = string.Join("\n", _game.Sim.Machines.All.Where(m => m.Entity != null && _steam.SignsOf(m.Entity) != null).Select(m => $"{SteamDefs.Title(m.Entity!.Def.Name)}  {Ui.Tint(Ui.Colours.Dim, About(m))}"));
        _words.Text = $"{Ui.Tint(Ui.Colours.Accent, $"The wash-house, day {_game.Day}, {time / 3600}:{time / 60 % 60:00}")}\n\n{rows}\n\n"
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

    private void Ail(int value)
    {
        var faults = _game!.Sim.Machines.Faults;
        foreach (var m in _game.Sim.Machines.All)
            foreach (var fault in faults.Defs)
                if (m.Entity is { } e && fault.On.Contains(e.Def.Name)) faults.Set(e, fault.Name, faults.Value(m, fault.Name) > 0 ? 0 : value);
    }

    private void LevelKey(Key key)
    {
        if (key == Key.Space) _pace = _pace == 0 ? 1 : 0;
        else if (key == Key.F) _pace = _pace == 8 ? 1 : 8;
        else if (key == Key.B) Ail(600);
        else if (key == Key.R) Reload();
        else if (key == Key.K) Wreck();
    }
}
