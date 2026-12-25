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
    private SoundStage _sounds = null!;
    private PlantVoices _voices = null!;
    private BuildCursor _cursor = null!;
    private Pointer _pointer = null!;
    private GroundMarker _spot = null!;
    private IsoCamera _camera = null!;
    private CanvasLayer _layer = null!;
    private PlantHud _hud = null!;
    private TagLayer _tags = null!;
    private ChoiceMenu _menu = null!;
    private GameMenu _pause = null!;
    /// <summary>Something to read or choose covers the yard, and it waits.</summary>
    private bool Covered => _hud.SheetShown || _pause.Open;
    private bool Still => _paused || Covered || _frozen;
    private readonly List<AgentView> _people = new();
    private int _speed = 1;
    private bool _paused;
    private double _words;
    private readonly List<Tag> _machineTags = new();
    private PlantTasks _tasks = null!;
    /// <summary>Which of the tasks is on show, and how long its place is still pointed out.</summary>
    private int _task;
    private double _taskShown;

    public override void _Ready()
    {
        Ui.Use(UiStyle.Plant, this);
        LookRig.AddTo(this, YardLook);
        _camera = new IsoCamera { Name = "Camera", Yaw = 215, SizeGoal = 19, Target = new Vector3(16, 1, 20) };
        AddChild(_camera);
        _spot = GroundMarker.Create(Ui.Colours.Walk, new Vector2(0.9f, 0.9f), corner: 0.45f, fill: 0.25f, reach: 0.3f);
        AddChild(_spot);
        _layer = new CanvasLayer();
        AddChild(_layer);
        _menu = new ChoiceMenu();
        AddChild(_menu);
        var above = new CanvasLayer { Layer = 2 };
        AddChild(above);
        above.AddChild(_pause = new GameMenu { Save = QuickSave, Load = QuickLoad, HasSave = () => SaveFile.Exists(_savePath), Help = () => _hud.ShowHelp(), Restart = () => _hud.AskForYard(finished: false), RestartAsks = true });
        bool finished = OS.GetCmdlineUserArgs().Contains("--finished");
        Begin(finished ? PlantSite.Finished() : PlantSite.Empty());
        LookAtAll();
        ReadArguments();
        if (!_scripted) _hud.ShowIntro(_tasks, finished);
    }

    /// <summary>The whole of the yard with its boxes, clear of the panels.</summary>
    private void LookAtAll() => (_camera.Yaw, _camera.Target, _camera.SizeGoal, _camera.Size) = (215, new Vector3(17.4f, 1, 18.5f), 20.5f, 20.5f);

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
        _sounds = SoundStage.AddTo(_stage, _camera);
        _voices = new PlantVoices(_sim, (voice, machine, at) => _sounds.Add(voice, machine, new Vector3(at.X + 0.5f, at.Y + 0.5f, at.Z + 0.5f)), _sounds.Hall.Remove) { Drawn = _machines.TurnOf };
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
        (_hud.Actions, _hud.Paces, _hud.Mouse) = (Actions(), Paces(), () => _mouse);
        _hud.Chosen += name => _cursor.Choose(name);
        _hud.DoAsked += DoNextTask;
        _hud.MenuAsked += () => { if (_selected is { Alive: true } e) OpenMenu(e); };
        _hud.WarningClicked += LookAtDanger;
        // The sheet goes with the hud, so not while its button is being pressed.
        _hud.YardAsked += finished => Callable.From(() => OtherYard(finished)).CallDeferred();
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
        (_danger, _words) = (null, 0);
        _hud.Warn("", "");
    }

    private void OtherYard(bool finished)
    {
        BeginAnew(finished ? PlantSite.Finished() : PlantSite.Empty());
        _hud.Say(finished ? "Click a machine to read about it, right click it for what can be done with it" : "Choose a piece at the bottom left and click where it should stand");
    }

    /// <summary>Whoever is not one of the crew does what the player says.</summary>
    private Agent? Foreman => _sim.Agents.FirstOrDefault(a => _sim.Crew.WorkerOf(a) == null);

    /// <summary>Puts one of the tasks on show and points out its place.</summary>
    private void ShowTask(int which)
    {
        _task = which;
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
            _hud.Say("All of it has been done");
            return;
        }
        ShowTask(next);
        try
        {
            _tasks.All[next].Do();
            _hud.Say(_tasks.All[next].Title);
        }
        catch (PlantSite.CannotBuild not)
        {
            _hud.Say(InWords(not));
        }
    }

    /// <summary>What keeps a task from being done for the player, and what to do so that it can be.</summary>
    private string InWords(PlantSite.CannotBuild not)
    {
        if (not is not { Check: { } check, Item: { } item }) return not.Message;
        if (check.First == BuildReason.TooExpensive) return $"{BuildCursor.Why(check)}. A lathe uses up iron as well";
        string what = PlantSite.Title(item.Def);
        if (_cursor.InTheWay(check) is { } there) return $"There is no room for the {what}: {there} is in the way. Take it down (K), then press N again";
        if (check.First == BuildReason.OutOfBounds) return $"There is no room for the {what}: the yard ends there. Take the firebox down (K) and put it farther in";
        if (check.First == BuildReason.AgentInTheWay) return $"Somebody stands where the {what} goes. Wait a moment, then press N again";
        return $"{what}: {_cursor.Refusal(check)}";
    }

    private void OnAlarm(NetworkAlarm alarm)
    {
        var kind = _sim.Networks.Catalog.Kinds[alarm.Kind];
        string what = PlantSite.Title(kind.Name);
        string? text = alarm.What switch
        {
            NetworkAlarmKind.Burst when kind.Blast > 0 => $"The {what} has gone up! Right click on the wreck to mend it, or start again from the menu",
            // The warning at the top says it, for as long as it lasts.
            NetworkAlarmKind.Creaking or NetworkAlarmKind.Dry when kind.Blast > 0 => null,
            NetworkAlarmKind.Burst => _tasks.IsRuin ? null : $"The {what} has burst!", NetworkAlarmKind.Creaking => $"The {what} creaks: too much for it",
            NetworkAlarmKind.Dry => $"The {what} runs dry: draw the fire or let water in", NetworkAlarmKind.Frozen => $"The {what} is frozen",
            NetworkAlarmKind.ValveOpened => "The safety valve blows", _ => null,
        };
        if (text != null) _hud.Say(text);
    }

    // ---- a boiler that will blow ----

    private Vector3? _danger;

    /// <summary>Tells of the boiler that is worst off, for as long as it is: near what it stands, worn, or hot with next to no water in it.</summary>
    private void LookForDanger()
    {
        var kinds = _sim.Networks.Catalog;
        static double Heat(NetworkState s, int stands) => stands > 0 ? s.Celsius * 1000 / stands : 0;
        NetworkState? worst = null;
        int hottest = 0;
        foreach (var net in _sim.Networks.Networks)
        {
            if (kinds.Kinds[net.Kind] is not { Blast: > 0, StandsHeat: var stands } || !_sim.Networks.TryGetState(net.Id, out var s) || !s.Creaking && !s.Dry) continue;
            if (worst is { } w && (s.Creaking, Math.Max(s.Strain, Heat(s, stands))).CompareTo((w.Creaking, Math.Max(w.Strain, Heat(w, hottest)))) <= 0) continue;
            (worst, hottest) = (s, stands);
        }
        _danger = null;
        if (worst is not { } bad)
        {
            _hud.Warn("", "");
            return;
        }
        var at = new Vector3(bad.WeakSpot.X + 0.5f, bad.WeakSpot.Y + 0.5f, bad.WeakSpot.Z + 0.5f);
        _danger = at;
        bool hot = bad.Dry || Heat(bad, hottest) > bad.Strain;
        string state = hot ? $"{bad.Celsius:0} of the {hottest} °C it stands" : $"{bad.Pressure / 100.0:0.0} of the {bad.Stands / 100.0:0.0} bar it stands";
        string todo = hot ? "Shut the firebox or let water in." : "Shut the firebox or let steam out.";
        _hud.Warn(bad.Creaking ? "The boiler is about to blow!" : "The boiler runs dry!", $"{state}. {todo}\n{WhereIs(at)}");
    }

    private string WhereIs(Vector3 at)
    {
        var (seen, room) = (_camera.UnprojectPosition(at), GetViewport().GetVisibleRect().Size);
        string away = seen.X < PlantHud.ListWidth ? "to the left" : seen.X > room.X ? "to the right" : seen.Y < 0 ? "above" : seen.Y > room.Y ? "below" : "";
        return away == "" ? "It has a red sign over it. Click here to go there." : $"It is out of sight, {away}. Click here to go there.";
    }

    private void LookAtDanger()
    {
        if (_danger is not { } at) return;
        _camera.CenterOn(at);
        _camera.SizeGoal = Mathf.Min(_camera.SizeGoal, 13);
    }

    // ---- saving ----

    private bool QuickSave()
    {
        if (!SaveFile.Write(_savePath, _site.Save))
        {
            _hud.Say("The yard could not be saved");
            return false;
        }
        _hud.Say("Saved. F9 comes back to here");
        return true;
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
            _pause.Tell("Not loaded", "That save is damaged or from another version.");
        }
    }

    // ---- per frame ----

    public override void _PhysicsProcess(double delta)
    {
        if (Still) return;
        for (int i = 0; i < _speed; i++) _sim.Step();
    }

    public override void _Process(double delta)
    {
        float pace = Still ? 0 : _speed;
        const int every = Simulation.MaterialInterval;
        float between = Mathf.Min(1, (_sim.Tick % every + (Still ? 0 : _speed * (float)Engine.GetPhysicsInterpolationFraction())) / every);
        (_pipes.Pace, _machines.Pace, _belts.Pace, _blasts.Pace) = (pace, pace, pace, pace);
        (_machines.Between, _belts.Between) = (between, between);
        (_sounds.Hall.Paused, _sounds.Hall.Fast) = (Still, _speed);
        _voices.Step(delta * pace);
        // Whoever clicks a machine puts an ear to it.
        _sounds.Focus(_selected is { Alive: true } heard ? _voices.Of(heard.Id) : null);

        UpdateHover();
        if ((_words -= delta) <= 0)
        {
            _words = 0.2;
            _machineTags.Clear();
            _machineTags.AddRange(_machines.Tags());
            var seconds = TimeSpan.FromSeconds(_sim.Tick / 60);
            _hud.Show($"{_sim.Building.Funds!.Has(0, PlantSite.Money)} {PlantSite.Money}", $"{(int)seconds.TotalMinutes}:{seconds.Seconds:00}", _cursor.Tool == BuildTool.Build ? _cursor.Def!.Name : "");
            _hud.AboutMachine(SheetOf(_selected ?? _pointed), clicked: _selected != null);
            LookForDanger();
            if (_tasks.Look()) _task = _tasks.Next;
            _hud.Tasks(_tasks, _task);
        }
        _tags.Tags.Clear();
        _tags.Tags.AddRange(_cursor.Tags);
        _tags.Tags.AddRange(_machineTags);
        if ((_taskShown -= delta) > 0 && _task >= 0 && _tasks.All[_task].Where() is { } place)
            _tags.Tags.Insert(0, new(new Vector3(place.X + 0.5f, place.Y + 1.3f, place.Z + 0.5f), "here", Ui.Colours.Accent, 2));
        RunAutomation();
    }
}
