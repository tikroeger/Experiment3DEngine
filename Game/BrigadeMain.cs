using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Brigade;
using Godot;
using Sim;

/// <summary>
/// "Hold the Stairs": a fire brigade in a tenement at night. All rules live in <see cref="BrigadeGame"/>; this scene shows it and
/// passes on input. Started with <c>godot-mono --path Game brigade.tscn</c>. What the mouse and the keys do is in
/// BrigadeMain.Input.cs, the scripted runs in BrigadeMain.Script.cs.
/// </summary>
public partial class BrigadeMain : Node3D
{
    /// <summary>The player's quick save. Scripted runs must never touch it, see <see cref="ReadArguments"/>.</summary>
    private const string PlayerSave = "user://brigade.save", ScriptSave = "user://brigade-script.save";
    private string _savePath = PlayerSave;

    private static readonly Look NightLook = Look.Night with
    {
        Name = "brigade",
        AmbientEnergy = 0.60f, Saturation = 1.0f, Contrast = 1.05f, Weather = null,
        Fog = null,
    };

    /// <summary>Strong light and long reach, so that a burning room lights its walls and people; the glow in the air is that of <see cref="BrigadeGlow"/>.</summary>
    private static readonly FireStyle Blaze = new() { ShadowLights = 3, LightEnergy = 5.5f, LightReach = 3, LightColor = new Color(1f, 0.55f, 0.20f), Brightness = 2.3f, Halo = 0, Flicker = 0.28f, Flames = new FlameLook(new Color(1f, 0.52f, 0.10f)) { Width = 0.62f } };

    private BrigadeGame _game = null!;
    /// <summary>Everything that belongs to the call on show; another call replaces it.</summary>
    private Node3D _stage = null!;
    private World _world = null!;
    private WorldView _view = null!;
    private EntityView _things = null!;
    private FogView _fog = null!;
    private FireView _fire = null!;
    private GasView _gas = null!;
    private BrigadeEffects _effects = null!;
    private BrigadeRooms _rooms = null!;
    private BrigadeGlow _glow = null!;
    private BrigadeDoors _doors = null!;
    private LookRig _look = null!;
    private IsoCamera _camera = null!;
    private CanvasLayer _layer = null!;
    private BrigadeHud _hud = null!;
    private BrigadeSheets _sheets = null!;
    private BrigadeMarks _marks = null!;
    private GroundMarker _cursor = null!, _aim = null!;
    private ChoiceMenu _menu = null!;
    private GameMenu _pause = null!;
    /// <summary>Something to read or choose covers the game, and it waits.</summary>
    private bool Covered => _sheets.Shown || _pause.Open;
    /// <summary>No call has been chosen yet: the one on the stage only stands behind the list, and is not to be saved.</summary>
    private bool _standIn;
    private readonly List<AgentView> _people = new();
    private readonly List<ShaderMaterial> _outlines = new();
    private readonly SortedSet<int> _selected = new();
    private bool _peopleStale, _endShown, _highWalls;
    /// <summary>The first orders have been given, or it is too late for them.</summary>
    private bool _toldFirst;

    private static readonly double[] Paces = { 0.25, 0.5, 1, 2 };
    private int _pace = 2;
    private bool _paused;
    private double _owed;

    /// <summary>The storey the player looks at, 0 for the ground floor; null for that of whoever is chosen.</summary>
    private int? _floor;
    private int _ownFloor;
    private int ShownFloor => _floor ?? _ownFloor;

    public override void _Ready()
    {
        Ui.Use(UiStyle.Brigade, this);
        _look = LookRig.AddTo(this, NightLook);
        // What is brighter than white shines beyond its edges. Only this game needs it, so it is set here and not in the look.
        if (_look.GetChildren().OfType<WorldEnvironment>().FirstOrDefault()?.Environment is { } air)
            (air.GlowEnabled, air.GlowIntensity, air.GlowStrength, air.GlowBloom, air.GlowHdrThreshold) = (true, 0.55f, 1.0f, 0, 1.1f);
        _camera = new IsoCamera { Name = "Camera", Yaw = 28, Pitch = 42, SizeGoal = 21 };
        AddChild(_camera);
        _cursor = GroundMarker.Create(WalkHere, new Vector2(0.9f, 0.9f), corner: 0.45f, fill: 0.25f, reach: 0.3f);
        AddChild(_cursor);
        _aim = GroundMarker.Create(BrigadeHud.Water, new Vector2(1.3f, 1.3f), corner: 0.6f, fill: 0.2f, reach: 0.4f);
        AddChild(_aim);
        _layer = new CanvasLayer();
        AddChild(_layer);
        _menu = new ChoiceMenu();
        AddChild(_menu);
        _sheets = BrigadeSheets.Create();
        _sheets.Chosen += name => Begin(new BrigadeOptions { Call = name, Seed = NewSeed() });
        _sheets.Closed += CloseSheet;
        _sheets.EndAsked += EndCall;
        _sheets.Again += () => Begin(_game.Options);
        _sheets.Another += () => Begin(_game.Options with { Seed = NewSeed() });
        _sheets.CallsAsked += ShowCalls;
        _sheets.LoadAsked += QuickLoad;
        _layer.AddChild(_sheets);
        var above = new CanvasLayer { Layer = 2 };
        AddChild(above);
        above.AddChild(_pause = new GameMenu { Save = QuickSave, Load = QuickLoad, HasSave = () => SaveFile.Exists(_savePath), Help = () => _sheets.ShowHelp(_game), Restart = ShowCalls, NothingToLose = () => _standIn || _game.Over, RestartAsks = true });
        var asked = Asked();
        _standIn = asked == null;
        Show(new BrigadeGame(asked ?? new BrigadeOptions { Seed = NewSeed() }));
        ReadArguments();
        if (_scripted) return;
        if (asked == null) ShowCalls();
        else _sheets.ShowArrival(_game);
    }

    private ulong NewSeed() => _seedAsked ?? (ulong)Random.Shared.Next(1, 100000);

    /// <summary>Goes to a call, in place of the one on show.</summary>
    private void Begin(BrigadeOptions options)
    {
        _standIn = false;
        Show(new BrigadeGame(options));
        _sheets.ShowArrival(_game);
    }

    /// <summary>Puts a game on the stage: a new one or one from a save.</summary>
    private void Show(BrigadeGame game)
    {
        _game = game;
        _world = _game.World;
        _stage?.QueueFree();
        _stage = new Node3D { Name = "Stage" };
        AddChild(_stage);
        var sim = _game.Sim;

        _view = new WorldView { Name = "WorldView" };
        _stage.AddChild(_view);
        _view.Init(_world);

        _people.Clear();
        _things = new EntityView { Name = "Things" };
        _stage.AddChild(_things);
        var models = EntityModels.CreateDefault(Furnishing.Cosy);
        BrigadeProps.Register(models);
        _things.Init(_world, _view, models, id => _people.FirstOrDefault(v => v.Agent.Id == id)?.Hand);

        _pointer = new Pointer(_world, _view)
        {
            People = _people,
            Things = _things,
            Matters = e => _game.IsDoor(e) || _game.IsWindow(e) || e.Def.Name is "hydrant" or "fire_engine" or BrigadeDefs.Skylight,
            PersonMargin = 0.14f,
        };

        _fire = FireView.Create(sim, _view, Blaze);
        _stage.AddChild(_fire);
        _gas = new GasView { Name = "GasView", Thickness = 1.15f, Ambient = new Color(0.95f, 0.86f, 0.82f) };
        _stage.AddChild(_gas);
        _gas.Init(_world, _view);

        _fog = FogView.Create(sim, new FogStyle { UnseenCover = 0.74f, Unseen = new Color(0.035f, 0.04f, 0.075f), RememberedCover = 0.42f });
        _stage.AddChild(_fog);
        _fog.Eyes = a => _game.PersonOf(a) is { IsCrew: true, OnFeet: true };
        _fog.Range = 14;
        _fog.FogOfWar = true;
        // A fire is seen through the windows from the street, so it is no secret in which room one burns.
        // From outside the windows show it (BrigadeGlow); the flames themselves would lick through the outer walls, as they do not
        // know what stands beside a burning bed.
        _fire.Shows = c => !_closed || _game.Outside(c);
        _fire.NodeOf = e => _things.NodeOf(e.Id);

        _effects = BrigadeEffects.Create(_game, _view, _people);
        _stage.AddChild(_effects);
        _rooms = new BrigadeRooms(_game);
        _glow = BrigadeGlow.Create(_game, _view, _rooms, _fire);
        _stage.AddChild(_glow);
        _doors = BrigadeDoors.Create(_game, _view);
        _stage.AddChild(_doors);

        foreach (var child in _layer.GetChildren()) if (child != _sheets) child.QueueFree();
        _marks = new BrigadeMarks { Game = _game, Camera = _camera, People = _people, OnFloor = IsOnFloor, Selected = _selected.Contains };
        _layer.AddChild(_marks);
        _hud = BrigadeHud.Create(_game, _rooms);
        _hud.Actions = Actions();
        _hud.Mouse = () => _mouse;
        _hud.Selected = _selected.Contains;
        _hud.Picked += i => Select(i, more: Input.IsKeyPressed(Key.Shift));
        _hud.Plan.Picked += floor => _floor = floor;
        _layer.AddChild(_hud);
        _layer.MoveChild(_sheets, -1);

        _game.Told += n =>
        {
            _hud.Tell(n.Text, n.Bad);
            Log("- " + n.Text);
        };
        sim.AgentsRestored += () => _peopleStale = true;
        _selected.Clear();
        _selected.Add(0);
        (_floor, _endShown, _paused, _pace, _owed, _toldFirst, _seeking) = (null, false, false, 2, 0, false, false);
        ShowPeople();
        _camera.Target = new Vector3(18, 2, 16);
        _cameraFloor = -1;
    }

    /// <summary>One figure for everybody; done again after a load, which replaces the agents.</summary>
    private void ShowPeople()
    {
        _peopleStale = false;
        foreach (var view in _people) view.QueueFree();
        _people.Clear();
        _outlines.Clear();
        foreach (var p in _game.People)
        {
            var view = AgentView.Create(p.Agent, Colors.White, _world, BrigadeProps.OutfitOf(p));
            _stage.AddChild(view);
            _people.Add(view);
            _outlines.Add(BrigadeGlow.Outline(view, p.IsCrew ? BrigadeProps.CrewColors[p.Id] : new Color(1f, 0.95f, 0.82f)));
            // Each of the crew has a lamp at the belt.
            if (p.IsCrew) view.AddChild(new OmniLight3D { Position = new Vector3(0, 1.7f, 0.5f), OmniRange = 5.5f, LightEnergy = 1.3f, LightSpecular = 0.1f, LightColor = new Color(1f, 0.88f, 0.68f) });
        }
    }

    // ---- saving ----

    private bool HasSave => Godot.FileAccess.FileExists(_savePath);

    /// <summary>Says something, also while a page covers the messages.</summary>
    private void Report(string text, bool bad = false)
    {
        if (_sheets.Shown) _sheets.ShowTrouble(text);
        else _hud.Say(text, bad);
    }

    private bool QuickSave()
    {
        if (_standIn || _game.Over)
        {
            Report(_standIn ? "Choose a call first: there is nothing to save yet." : "The call is over: there is nothing left to save.");
            return false;
        }
        if (!SaveFile.Write(_savePath, _game.Save))
        {
            Report("The call could not be saved.", true);
            return false;
        }
        _hud.Say("Saved. F9 comes back to here.");
        return true;
    }

    private void QuickLoad()
    {
        if (!HasSave)
        {
            Report("There is no save yet. F5 makes one.");
            return;
        }
        BrigadeGame loaded;
        try
        {
            // A save knows which call it is of, so it always makes a game of its own; the one on show is not touched.
            using var memory = new MemoryStream(Godot.FileAccess.GetFileAsBytes(_savePath));
            loaded = BrigadeGame.Open(memory);
        }
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            Report("That save is damaged or from another version.", true);
            return;
        }
        _sheets.Close();
        _standIn = false;
        Show(loaded);
        _hud.Say("Loaded. Time stands still: Space goes on.");
        _paused = true;
    }

    // ---- per frame ----

    public override void _PhysicsProcess(double delta)
    {
        if (Covered || _paused) return;
        _owed += Paces[_pace] * _speed;
        for (; _owed >= 1 && !_game.Over; _owed--)
        {
            _bot?.Act(_game);
            if (_measure == null) { _game.Step(); continue; }
            long start = Stopwatch.GetTimestamp();
            _game.Step();
            _stepped += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
    }

    /// <summary>The advice last given, so that the log has each once.</summary>
    private string _advised = "";
    private BrigadeMeasure? _measure;
    /// <summary>Milliseconds the simulation took since the last frame, while that is measured.</summary>
    private double _stepped;

    public override void _Process(double delta)
    {
        long began = Stopwatch.GetTimestamp();
        if (_peopleStale) ShowPeople();
        var leader = Leader;
        _ownFloor = leader != null && !_game.Outside(leader.Cell) ? FloorOf(leader.Cell) : _ownFloor;
        OpenHouse(leader);
        FollowFloor();
        foreach (var view in _people)
        {
            var p = _game.People[view.Agent.Id];
            var cell = p.State == PersonState.Carried ? _game.People[p.Leader].Cell : p.Cell;
            // Those of the house are seen while somebody sees them, or for a moment after.
            bool seen = p.IsCrew || p.State is PersonState.Safe or PersonState.Carried || _game.InSight(p);
            view.Visible = seen && !_view.IsHidden(cell) && (_game.Outside(cell) || !_closed);
            view.Selected = p.IsCrew && _selected.Contains(p.Id);
            if (view.Visible) BrigadeGlow.Show(_outlines[p.Id], _game.Outside(cell) ? 0 : 0.12f + 0.75f * Math.Min(1, _game.DangerAt(cell).Smoke / 110f));
        }
        _rooms.Update(delta);
        (_glow.Closed, _glow.Storey, _glow.Paused, _hud.Plan.Shown) = (_closed, ShownFloor, _paused || Covered, _closed ? -1 : ShownFloor);
        bool quiet = Covered;
        _toldFirst |= BrigadeAdvice.FirstDone(_game) && !_paused || _game.Seconds > 90;
        if (_toldFirst)
        {
            string advice = _tryAdvice ?? BrigadeAdvice.Next(_game, _selected);
            if (!quiet && advice.Length > 0 && advice != _advised) Log("= " + (_advised = advice).Replace('\n', ' '));
            _hud.Next = BrigadeAdvice.NextBox(_game, advice);
        }
        else _hud.Next = BrigadeAdvice.FirstOrders(_game, _selected, _paused, all: !quiet && _hud.NextOpen);
        _hud.Quiet = _marks.Quiet = quiet;
        _hud.Pace = _paused ? "Stopped" : Paces[_pace] switch { 1 => "", < 1 => "Slow", _ => "Fast" };
        UpdateHover();
        _aim.Visible = _game.SprayAt is { } at && !_view.IsHidden(at) && !quiet;
        if (_game.SprayAt is { } spray) _aim.Position = new Vector3(spray.X + 0.5f, spray.Y + 0.02f, spray.Z + 0.5f);
        // The help may have been asked for from the menu: then back to how it ended.
        if (_game.Over && (!_endShown || !_sheets.Shown && !_pause.Open))
        {
            _endShown = true;
            _sheets.ShowEnd(_game, _game.Result!, HasSave);
        }
        RunAutomation();
        if (_measure == null) return;
        _measure.Add("6 this game's own views", Stopwatch.GetElapsedTime(began).TotalMilliseconds);
        _measure.Add("2 simulation", _stepped);
        _measure.Add("3 meshing the house", _view.LastFrameMs);
        _measure.Add("4 smoke", _gas.LastFrameMs);
        _measure.Add("5 flames", _fire.LastFrameMs);
        _stepped = 0;
        if (!_measure.Frame()) return;
        GD.Print(_measure.Table());
        GD.Print($"at the end: {_game.Seconds:0} s of {_game.Call.Name}, {_game.Sim.Fire.BurningCount} fires, {_gas.VolumeCount} volumes of smoke, {_glow.PuffCount} puffs, {_fire.LightCount} fire lights");
        GetTree().Quit();
    }

    /// <summary>The house is seen from outside, roof and all: nobody chosen is in it and no floor was asked for.</summary>
    private bool _closed;
    /// <summary>The storey the camera was last taken to; -1 is the street.</summary>
    private int _cameraFloor = -1;

    /// <summary>Goes up and down with the storey on show, and leaves what the player has done with the camera otherwise as it is.</summary>
    private void FollowFloor()
    {
        int floor = _closed ? -1 : ShownFloor;
        if (floor == _cameraFloor) return;
        _camera.Target += Place(floor) - Place(_cameraFloor);
        _cameraFloor = floor;

        static Vector3 Place(int floor) => floor < 0 ? new Vector3(18, 2, 16) : new Vector3(17.5f, 1 + 3 * floor, 12);
    }

    private void OpenHouse(Person? leader)
    {
        _closed = _floor == null && (leader == null || _game.Outside(leader.Cell));
        if (_closed)
        {
            _view.SetCut(Cutaway.None);
            _look.Indoors = WallCut.None;
            return;
        }
        var cell = new Int3(_game.House.Min.X + 7, _game.House.Min.Y + 3 * ShownFloor, _game.House.Max.Z - 1);
        _look.Indoors = _view.OpenBuildingAround(cell, !_highWalls);
    }

    private int FloorOf(Int3 cell) => Math.Clamp((cell.Y - _game.House.Min.Y) / 3, 0, _game.Call.Storeys - 1);
    private static string StoreyName(int floor) => CallSetup.FlatLabel($"s{floor + 1}.left").Split(',')[0];
    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>Is a place on the floor on show, or outside?</summary>
    private bool IsOnFloor(Int3 cell) => _game.Outside(cell) || !_closed && FloorOf(cell) == ShownFloor;

    private static Vector3 FeetOf(Agent a) => new((float)a.X, (float)a.Y, (float)a.Z);
}
