using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Sim;

/// <summary>
/// Shows the fixture for floors, walkways, large machines and tight places (<see cref="StoreysSite"/>); a tool, not a game. <c>godot-mono --path Game storeys.tscn</c>.
/// 1 to 4 choose somebody, a click sends them, Page Up and Page Down cut the building open floor by floor, V cuts it open upright at the near wall, then in front of who is chosen (X: the other way), Home goes to the hall and End to the ship; the camera as everywhere.
/// <c>-- --play=walk</c> sends everybody round and quits, with 0 if all arrive; <c>--shot=/path.png</c> takes a picture, with <c>--look=x,y,z --zoom= --yaw= --pitch= --skip=SECONDS --cut= --section=room|person --who=</c>.
/// </summary>
public partial class StoreysMain : Node3D
{
    private static readonly Color[] Coats = { new(0.84f, 0.56f, 0.18f), new(0.24f, 0.42f, 0.66f), new(0.40f, 0.54f, 0.34f), new(0.62f, 0.30f, 0.28f) };
    /// <summary>Just above the heads of who stands on each floor.</summary>
    private static readonly int[] Cuts = { 4, 8, int.MaxValue };

    private StoreysSite _site = null!;
    private Simulation _sim = null!;
    private WorldView _view = null!;
    private PipeView _pipes = null!;
    private MachineView _machines = null!;
    private Pointer _pointer = null!;
    private IsoCamera _camera = null!;
    private readonly List<AgentView> _people = new();
    private int _chosen, _cut = 2, _frames;
    /// <summary>The columns inside the hall and inside the ship.</summary>
    private static readonly Footprint Hall = Footprint.Box(1, 1, 21, 11), Ship = Footprint.Box(27, 4, 38, 7);
    /// <summary>Cut open upright: not at all, at the near wall of the room the chosen person is in, or right in front of them. Across which axis? Null: the shorter one.</summary>
    private enum Upright { No, Room, Person }
    private Upright _upright;
    private Axis? _across;
    private string? _shot;
    private SteamView _steam = null!;

    public override void _Ready()
    {
        _site = new StoreysSite(File.ReadAllText(Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "Levels", StoreysSite.LevelName)));
        _sim = _site.Sim;
        LookRig.AddTo(this, Look.Neutral);
        _camera = new IsoCamera { Name = "Camera", Yaw = 215, Target = new Vector3(11, 5, 6), SizeGoal = 22 };
        AddChild(_camera);
        _view = new WorldView { Name = "WorldView" };
        AddChild(_view);
        _view.Init(_site.World);
        var things = new EntityView { Name = "Things" };
        AddChild(things);
        var models = EntityModels.CreateDefault(Furnishing.Boiler);
        PlantModels.Register(models);
        SteamProps.Register(models);
        things.Init(_site.World, _view, models, id => _people.FirstOrDefault(v => v.Agent.Id == id)?.Hand);
        var puffs = SoftPuffs.Create(420);
        AddChild(puffs);
        AddChild(_pipes = PipeView.Create(_sim, _view, puffs, SteamProps.Pipes));
        AddChild(_machines = MachineView.Create(_sim, things, _pipes, puffs));
        AddChild(_steam = SteamView.Create(_sim, things, _pipes, puffs));
        foreach (var agent in _sim.Agents)
        {
            var coat = Coats[agent.Id % Coats.Length];
            var view = AgentView.Create(agent, coat, _site.World, Outfits.Plain(coat) with { Hat = HatStyle.FlatCap, HatColor = coat.Darkened(0.45f) });
            AddChild(view);
            _people.Add(view);
        }
        _pointer = new Pointer(_site.World, _view) { People = _people, Things = things };
        Choose(0);

        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            string value = arg.Contains('=') ? arg[(arg.IndexOf('=') + 1)..] : "";
            float[] numbers = value.Split(',').Select(s => float.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out float n) ? n : 0).ToArray();
            switch (arg.Split('=')[0])
            {
                case "--play": Walk(); break;
                case "--shot": _shot = value; break;
                case "--look" when numbers.Length == 3: _camera.Target = new Vector3(numbers[0], numbers[1], numbers[2]); break;
                case "--zoom": _camera.SizeGoal = _camera.Size = numbers[0]; break;
                case "--cut": Cut((int)numbers[0]); break;
                case "--section": (_upright, _across) = (value.StartsWith("person") ? Upright.Person : Upright.Room, value.Split('-')[^1] switch { "x" => Axis.X, "z" => Axis.Z, _ => null }); break;
                case "--yaw": _camera.Yaw = numbers[0]; break;
                case "--pitch": _camera.Pitch = numbers[0]; break;
                case "--skip": for (int i = 0; i < numbers[0] * 60; i++) _sim.Step(); break;
                case "--who": Choose((int)numbers[0] - 1); break;
            }
        }
    }

    private void Choose(int which)
    {
        _chosen = which;
        for (int i = 0; i < _people.Count; i++) (_people[i].Selected, _people[i].Found) = (i == which, i == which ? new Color(1f, 0.86f, 0.32f, 0.8f) : null);
    }

    private void Cut(int floor)
    {
        _upright = Upright.No;
        _cut = Math.Clamp(floor, 0, Cuts.Length - 1);
        _view.SetCut(Cuts[_cut]);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left, AltPressed: false } click)
        {
            _pointer.Update(_camera, click.Position);
            if (_pointer.Person is { } person) Choose(_people.IndexOf(person));
            else if (_pointer.Standing() is { } to) _sim.OrderMove(_people[_chosen].Agent, to);
        }
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        switch (key.Keycode)
        {
            case >= Key.Key1 and <= Key.Key4: Choose((int)(key.Keycode - Key.Key1)); break;
            case Key.V when _upright == Upright.Person: Cut(_cut); break;
            case Key.V: _upright++; break;
            case Key.X when _upright != Upright.No: _across = _view.Cut.Front?.Across == Axis.X ? Axis.Z : Axis.X; break;
            case Key.Pageup: Cut(_cut + 1); break;
            case Key.Pagedown: Cut(_cut - 1); break;
            case Key.Home: _camera.CenterOn(new Vector3(11, 5, 6)); break;
            case Key.End: _camera.CenterOn(new Vector3(32.5f, 3, 6)); break;
        }
    }

    public override void _PhysicsProcess(double delta) => _sim.Step();

    public override void _Process(double delta)
    {
        const int every = Simulation.MaterialInterval;
        var who = _people[_chosen].Agent.Cell;
        if (_upright == Upright.Room) _view.OpenRoom(who.X > 23 ? Ship : Hall, _across);
        else if (_upright == Upright.Person) _view.OpenInFrontOf(who, _across);
        _view.Accent(_upright == Upright.No ? null : StoreyOf(who), who.X > 23 ? Ship : Hall);
        foreach (var view in _people) view.Visible = !_view.IsHidden(view.Agent.Cell);
        _machines.Between = _steam.Between = Mathf.Min(1, (_sim.Tick % every + (float)Engine.GetPhysicsInterpolationFraction()) / every);
        if (_shot == null || ++_frames != 60) return;
        using var picture = GetViewport().Picture();
        picture.SavePng(_shot);
        GetTree().Quit();
    }

    /// <summary>Cellar, hall and gallery; in the ship the bilge, the plates and the deck. Somebody on a stair belongs to the storey they come from below.</summary>
    private static (float, float) StoreyOf(Int3 cell)
    {
        int[] floors = cell.X > 23 ? new[] { 1, 2, 6, 10 } : new[] { 1, 5, 9, 13 };
        int i = floors.Length - 2;
        while (i > 0 && floors[i] > cell.Y) i--;
        return (floors[i], floors[i + 1]);
    }

    /// <summary>Up, down, through the bilge and past one another, with every pose there is for it.</summary>
    private async void Walk()
    {
        var ways = new (Agent Who, Int3 To)[]
        {
            (_site.Fitter, new(14, 7, 6)), (_site.Oiler, new(31, 1, 6)), (_site.Mate, new(28, 2, 4)), (_site.Fitter, new(12, 9, 2)), (_site.Oiler, new(30, 6, 6)), (_site.Fitter, new(3, 1, 3)),
        };
        bool well = _site.Sim.WorkPlacesOutOfReach().Count == 0;
        foreach (var (who, to) in ways)
        {
            well &= _sim.OrderMove(who, to).Accepted;
            for (int i = 0; i < 3000 && who.Moving; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            GD.Print($"{who.Name} is at {who.Cell}, sent to {to}");
            well &= who.Cell == to;
        }
        GetTree().Quit(well ? 0 : 1);
    }
}
