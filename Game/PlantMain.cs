using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Sim;

/// <summary>
/// The plant sandbox: a yard in which everything of <see cref="PlantMachines"/> can be built, and a small plant that is finished and runs. A tool
/// and a showcase for the views and the building cursor, not a game. <c>godot-mono --path Game plant.tscn</c>, with <c>-- --finished</c> for the
/// second start (or F7 and F8 while it runs). The yard itself is in <see cref="PlantSite"/>, mouse and keys are in PlantMain.Input.cs, the scripted run in PlantMain.Script.cs.
/// </summary>
public partial class PlantMain : Node3D
{
    private const string PlayerSave = "user://plant-sandbox.save", ScriptSave = "user://plant-sandbox-script.save";
    private string _savePath = PlayerSave;

    private static readonly Look YardLook = Look.Neutral with { Name = "yard" };
    private static readonly Color[] Coats = { new(0.84f, 0.56f, 0.18f), new(0.24f, 0.42f, 0.66f), new(0.40f, 0.54f, 0.34f) };

    private PlantSite _site = null!;
    private Simulation _sim = null!;
    /// <summary>Everything that belongs to the yard on show; another start or a load replaces it.</summary>
    private Node3D _stage = null!;
    private WorldView _view = null!;
    private EntityView _things = null!;
    private PipeView _pipes = null!;
    private MachineView _machines = null!;
    private BeltView _belts = null!;
    private BlastView _blasts = null!;
    private BuildCursor _cursor = null!;
    private Pointer _pointer = null!;
    private GroundMarker _spot = null!;
    private IsoCamera _camera = null!;
    private CanvasLayer _layer = null!;
    private PlantHud _hud = null!;
    private TagLayer _tags = null!;
    private ChoiceMenu _menu = null!;
    private readonly List<AgentView> _people = new();
    private int _speed = 1;
    private bool _paused;
    private double _words;
    private readonly List<Tag> _machineTags = new();
    private PlantTasks _tasks = null!;
    /// <summary>Which line of the tasks is open, and how long its place is still pointed out.</summary>
    private int _task;
    private double _taskShown;

    public override void _Ready()
    {
        LookRig.AddTo(this, YardLook);
        _camera = new IsoCamera { Name = "Camera", Yaw = 215, SizeGoal = 19, Target = new Vector3(16, 1, 20) };
        AddChild(_camera);
        _spot = GroundMarker.Create(new Color(0.45f, 1f, 0.65f), new Vector2(0.9f, 0.9f), corner: 0.45f, fill: 0.25f, reach: 0.3f);
        AddChild(_spot);
        _layer = new CanvasLayer();
        AddChild(_layer);
        _menu = new ChoiceMenu();
        AddChild(_menu);
        bool finished = OS.GetCmdlineUserArgs().Contains("--finished");
        Begin(finished ? PlantSite.Finished() : PlantSite.Empty());
        LookAtAll();
        ReadArguments();
        if (!_scripted) _hud.Say(finished ? "Click on a machine to read about it, right click for what can be done with it" : "Choose something from the list and click where it should stand");
    }

    /// <summary>The whole of the yard with its boxes, clear of the list and the strip of keys.</summary>
    private void LookAtAll() => (_camera.Yaw, _camera.Target, _camera.SizeGoal, _camera.Size) = (215, new Vector3(16, 1, 19.5f), 20.5f, 20.5f);

    /// <summary>Another yard, as new, and the view as at the start.</summary>
    private void BeginAnew(PlantSite site)
    {
        Begin(site);
        LookAtAll();
    }

    /// <summary>Shows a yard in place of the one there was.</summary>
    private void Begin(PlantSite site)
    {
        (_site, _sim) = (site, site.Sim);
        _stage?.QueueFree();
        foreach (var child in _layer.GetChildren()) child.QueueFree();
        _stage = new Node3D { Name = "Stage" };
        AddChild(_stage);

        _view = new WorldView { Name = "WorldView" };
        _stage.AddChild(_view);
        _view.Init(site.World);

        _people.Clear();
        _things = new EntityView { Name = "Things" };
        _stage.AddChild(_things);
        var models = EntityModels.CreateDefault(Furnishing.Boiler);
        PlantModels.Register(models);
        _things.Init(site.World, _view, models, id => _people.FirstOrDefault(v => v.Agent.Id == id)?.Hand);
        _pointer = new Pointer(site.World, _view) { People = _people, Things = _things };

        var puffs = SoftPuffs.Create(420);
        _stage.AddChild(puffs);
        _pipes = PipeView.Create(_sim, _view, puffs);
        _stage.AddChild(_pipes);
        _machines = MachineView.Create(_sim, _things, _pipes, puffs);
        _stage.AddChild(_machines);
        _blasts = BlastView.Create(_sim, _camera);
        _stage.AddChild(_blasts);
        _stage.AddChild(FlightView.Create(_sim, _things));
        _stage.AddChild(FireView.Create(_sim, _view));
        _belts = BeltView.Create(_sim, _machines.MeshOf);
        _stage.AddChild(_belts);
        var gas = new GasView { Name = "Gas" };
        _stage.AddChild(gas);
        gas.Init(site.World, _view);

        _cursor = BuildCursor.Create(_sim, _things, _pipes, _belts, _pointer);
        _cursor.TitleOf = PlantSite.Title;
        _stage.AddChild(_cursor);

        _tags = new TagLayer { Left = PlantHud.ListWidth };
        _layer.AddChild(_tags);
        _hud = PlantHud.Create(_sim);
        _hud.Chosen += name =>
        {
            if (name == "") _cursor.ChooseTakeDown();
            else _cursor.Choose(name);
        };
        _layer.AddChild(_hud);
        _cursor.Said += _hud.Say;
        _tasks = new PlantTasks(site);
        (_task, _taskShown) = (_tasks.Next, 0);
        _hud.TaskChosen += ShowTask;
        _hud.Tasks(_tasks, _task);

        foreach (var agent in _sim.Agents)
        {
            var coat = Coats[agent.Id % Coats.Length];
            var outfit = Outfits.Plain(coat) with { Hat = HatStyle.FlatCap, HatColor = coat.Darkened(0.45f), Gloves = new Color(0.40f, 0.30f, 0.20f), Trousers = new(0.30f, 0.32f, 0.38f) };
            var view = AgentView.Create(agent, coat, site.World, outfit);
            _stage.AddChild(view);
            _people.Add(view);
        }
        _sim.WorkFailed += (agent, _, why) => { if (agent == Foreman) _hud.Say($"{agent.Name}: {BuildCursor.Why(why)}"); };
        _sim.Networks.Alarm += OnAlarm;
        _selected = null;
    }

    /// <summary>Whoever is not one of the crew does what the player says.</summary>
    private Agent? Foreman => _sim.Agents.FirstOrDefault(a => _sim.Crew.WorkerOf(a) == null);

    /// <summary>Opens a line of the tasks and shows its place; a second click shuts it.</summary>
    private void ShowTask(int which)
    {
        _task = which == _task && _taskShown > 0 ? -1 : which;
        _hud.Tasks(_tasks, _task);
        if (_task < 0 || _tasks.All[_task].Where() is not { } at) return;
        _taskShown = 6;
        _camera.CenterOn(new Vector3(at.X + 0.5f, 1, at.Z + 0.5f));
        _camera.SizeGoal = Mathf.Min(_camera.SizeGoal, 13);
    }

    /// <summary>Does the next of the tasks in the place of the player.</summary>
    private void DoNextTask()
    {
        int next = _tasks.Next;
        if (next < 0)
        {
            _hud.Say("All of it has been done. F7: the finished plant, as new");
            return;
        }
        _taskShown = 0;
        ShowTask(next);
        try
        {
            _tasks.All[next].Do();
            _hud.Say(_tasks.All[next].Title);
        }
        catch (PlantSite.CannotBuild not)
        {
            _hud.Say($"{PlantSite.Title(not.Def)}: {BuildCursor.Why(not.Check)}. " + (not.Check.First == BuildReason.TooExpensive
                ? "A lathe uses up iron as well; what you take down gives some back" : "F8: the empty yard, F7: the finished plant, both as new"));
        }
    }

    private void OnAlarm(NetworkAlarm alarm)
    {
        string what = PlantSite.Title(_sim.Networks.Catalog.Kinds[alarm.Kind].Name);
        string? text = alarm.What switch
        {
            NetworkAlarmKind.Burst when what == "boiler" => "The boiler has gone up! F7: the finished plant, as new   F8: the empty yard",
            NetworkAlarmKind.Burst => _tasks.IsRuin ? null : $"The {what} has burst!", NetworkAlarmKind.Creaking => $"The {what} creaks: too much for it",
            NetworkAlarmKind.Dry => $"The {what} runs dry: draw the fire or let water in", NetworkAlarmKind.Frozen => $"The {what} is frozen",
            NetworkAlarmKind.ValveOpened => "The safety valve blows", _ => null,
        };
        if (text != null) _hud.Say(text);
    }

    // ---- saving ----

    private void QuickSave()
    {
        // Beside the old one first: if the disk is full or the game is killed meanwhile, that is still there.
        string path = ProjectSettings.GlobalizePath(_savePath), beside = path + ".new";
        try
        {
            using (var file = File.Create(beside)) _site.Save(file);
            File.Move(beside, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _hud.Say("The yard could not be saved");
            return;
        }
        _hud.Say("Saved. F9 goes back to here");
    }

    private void QuickLoad()
    {
        if (!Godot.FileAccess.FileExists(_savePath))
        {
            _hud.Say("There is no save yet (F5)");
            return;
        }
        try
        {
            using var memory = new MemoryStream(Godot.FileAccess.GetFileAsBytes(_savePath));
            Begin(PlantSite.Load(memory));
            _hud.Say("Loaded");
        }
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            _hud.Say("That save is damaged or from another version");
        }
    }

    // ---- per frame ----

    public override void _PhysicsProcess(double delta)
    {
        if (_paused) return;
        for (int i = 0; i < _speed; i++) _sim.Step();
    }

    public override void _Process(double delta)
    {
        float pace = _paused ? 0 : _speed;
        const int every = Simulation.MaterialInterval;
        float between = Mathf.Min(1, (_sim.Tick % every + (_paused ? 0 : _speed * (float)Engine.GetPhysicsInterpolationFraction())) / every);
        (_pipes.Pace, _machines.Pace, _belts.Pace, _blasts.Pace) = (pace, pace, pace, pace);
        (_machines.Between, _belts.Between) = (between, between);

        UpdateHover();
        if ((_words -= delta) <= 0)
        {
            _words = 0.2;
            _machineTags.Clear();
            _machineTags.AddRange(_machines.Tags());
            var seconds = TimeSpan.FromSeconds(_sim.Tick / 60);
            _hud.Show($"{_sim.Building.Funds!.Has(0, PlantSite.Money)} {PlantSite.Money}", $"{seconds:m\\:ss}   {(_paused ? "paused" : _speed == 1 ? "" : $"{_speed} times as fast")}", Keys(),
                _cursor.Tool switch { BuildTool.Build => _cursor.Def!.Name, BuildTool.TakeDown => "", _ => "-" });
            _hud.Sheet(SheetOf(_selected ?? _pointed));
            if (_tasks.Look()) _task = _tasks.Next;
            _hud.Tasks(_tasks, _task);
        }
        _tags.Tags.Clear();
        _tags.Tags.AddRange(_cursor.Tags);
        _tags.Tags.AddRange(_machineTags);
        if ((_taskShown -= delta) > 0 && _task >= 0 && _tasks.All[_task].Where() is { } place)
            _tags.Tags.Insert(0, new(new Vector3(place.X + 0.5f, place.Y + 1.3f, place.Z + 0.5f), "here", new Color(1f, 0.83f, 0.40f), 2));
        RunAutomation();
    }
}
