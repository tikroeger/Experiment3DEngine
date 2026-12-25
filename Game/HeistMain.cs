using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Heist;
using Sim;
using Sim.Ai;

/// <summary>
/// The heist: a crew of three, a museum at night. All rules live in <see cref="HeistGame"/>; this scene shows it and passes on
/// input. Started with <c>godot-mono --path Game heist.tscn</c>. What the mouse and the keys do is in HeistMain.Input.cs, the
/// scripted run in HeistMain.Script.cs.
/// </summary>
public partial class HeistMain : Node3D
{
    /// <summary>The player's quick save. Scripted runs must never touch it, see <see cref="ReadArguments"/>.</summary>
    private const string PlayerSave = "user://heist.save", ScriptSave = "user://heist-script.save";
    private string _savePath = PlayerSave;
    /// <summary>A place on each floor of the museum, to open the building at.</summary>
    private static readonly Int3 GroundFloor = new(24, 1, 14), UpperFloor = new(24, 4, 14);

    private static readonly Look NightLook = Look.Night with
    {
        Name = "heist",
        AmbientEnergy = 0.55f, Saturation = 0.92f, Contrast = 1.06f, Weather = null,
        Fog = new FogLook(new Color(0.05f, 0.07f, 0.12f), Strength: 0.6f, Near: 8, Far: 45),
    };

    private HeistGame _game = null!;
    /// <summary>Everything that belongs to the game on show; starting again replaces it.</summary>
    private Node3D _stage = null!;
    private World _world = null!;
    private WorldView _view = null!;
    private EntityView _things = null!;
    private TurnView _turns = null!;
    private SightView _sight = null!;
    private FogView _dark = null!;
    private HeistNoise _noise = null!;
    private CellOverlay _heard = null!;
    private LookRig _look = null!;
    private IsoCamera _camera = null!;
    private CanvasLayer _layer = null!;
    private HeistHud _hud = null!;
    private HeistMarks _marks = null!;
    private GroundMarker _cursor = null!;
    private ChoiceMenu _menu = null!;
    private GameMenu _pause = null!;
    /// <summary>Something to read or choose covers the game, and it waits.</summary>
    private bool Covered => _hud.SheetShown || _pause.Open;
    private readonly List<AgentView> _people = new();
    private readonly HashSet<int> _selected = new();
    private bool _peopleStale, _otherFloor, _leaderUp, _endShown, _highWalls;
    private Agent? _lastActive;
    /// <summary>The round in which the rest of the crew passes.</summary>
    private int _passRound = -1;

    private bool Upstairs => _shownFloor.Y >= UpperFloor.Y;
    private Int3 _shownFloor = GroundFloor;

    public override void _Ready()
    {
        Ui.Use(UiStyle.Heist, this);
        _look = LookRig.AddTo(this, NightLook);
        _camera = new IsoCamera { Name = "Camera", Yaw = 215, SizeGoal = 22 };
        AddChild(_camera);
        _cursor = GroundMarker.Create(WalkHere, new Vector2(0.9f, 0.9f), corner: 0.45f, fill: 0.25f, reach: 0.3f);
        AddChild(_cursor);
        _layer = new CanvasLayer();
        AddChild(_layer);
        _menu = new ChoiceMenu();
        AddChild(_menu);
        _seed = SeedAsked();
        var above = new CanvasLayer { Layer = 2 };
        AddChild(above);
        above.AddChild(_pause = new GameMenu { Save = QuickSave, Load = QuickLoad, HasSave = () => SaveFile.Exists(_savePath), Help = () => _hud.ShowHelp(), Restart = StartAgain, NothingToLose = () => _game.Over || _game.Seconds < 1 });
        Begin();
        ReadArguments();
        if (!_scripted) _hud.ShowIntro();
    }

    /// <summary>The evening asked for with --seed, played again and again; else every evening is another.</summary>
    private ulong? _seed;

    /// <summary>A new evening, in place of the one on show.</summary>
    private void Begin()
    {
        _game = new HeistGame(new HeistOptions { Seed = _seed ?? (ulong)Random.Shared.Next(1, 10000) });
        _world = _game.World;
        _stage?.QueueFree();
        foreach (var child in _layer.GetChildren()) child.QueueFree();
        _stage = new Node3D { Name = "Stage" };
        AddChild(_stage);

        _view = new WorldView { Name = "WorldView" };
        _stage.AddChild(_view);
        _view.Init(_world);

        _people.Clear();
        _things = new EntityView { Name = "Things" };
        _stage.AddChild(_things);
        var models = EntityModels.CreateDefault(Furnishing.Museum);
        HeistProps.Register(models);
        _things.Init(_world, _view, models, id => _people.FirstOrDefault(v => v.Agent.Id == id)?.Hand);

        _pointer = new Pointer(_world, _view)
        {
            People = _people,
            Things = _things,
            // Furniture is only in the way; a click there is a click on the floor beside it.
            Matters = e => Offer(e) != null,
            PersonMargin = 0.12f,
        };

        var sim = _game.Sim;
        _turns = TurnView.Create(sim, _view);
        _stage.AddChild(_turns);
        _dark = FogView.Create(sim, new FogStyle { DarkCover = 0.46f, Dark = new Color(0.020f, 0.032f, 0.080f) });
        _stage.AddChild(_dark);
        _dark.Darkness = true;
        // The usual pale yellow is lost on moonlit marble.
        var sight = new SightStyle { Calm = new Color(1.0f, 0.74f, 0.22f), Suspicious = new Color(1.0f, 0.46f, 0.08f) };
        _sight = SightView.Create(sim, _view, sight with { Cone = sight.Cone with { Fill = 0.34f } });
        _stage.AddChild(_sight);
        ShowCones(); // as the player had chosen before starting again
        _sight.Conceals = a => !IsShown(a);
        _noise = new HeistNoise { Name = "Noise" };
        _stage.AddChild(_noise);
        _heard = CellOverlay.Create(_world, _view, new OverlayStyle(new Color(1f, 0.92f, 0.60f)) { Fill = 0.16f, LowFill = 0.05f, CellHint = 0, Line = 0.8f });
        _stage.AddChild(_heard);

        _hud = HeistHud.Create(_game);
        _hud.Mouse = () => _mouse;
        _hud.Selected = _selected.Contains;
        _hud.Picked += Select;
        _hud.Actions = Actions();
        _hud.Closed += CloseSheet;
        // The sheet goes with the hud, so not while its button is being pressed.
        _hud.Again += () => Callable.From(StartAgain).CallDeferred();
        _hud.LoadAsked += QuickLoad;
        _layer.AddChild(_hud);
        var marks = SightHud.Create(sim, _sight);
        marks.HeadOf = a => _people.FirstOrDefault(v => v.Agent == a) is { } v ? v.Position + new Vector3(0, AgentView.Height + 0.15f, 0) : null;
        _layer.AddChild(marks);
        _layer.MoveChild(marks, 0);
        var strip = TurnHud.Create(_turns);
        strip.Room = () => _hud.FreeBelow;
        strip.ColorOf = a => _game.MemberOf(a) is { } who ? HeistProps.CrewColors[who.Index] : HeistProps.GuardColor(a);
        _layer.AddChild(strip);
        _layer.MoveChild(strip, 1);
        _marks = new HeistMarks { Name = "Marks" };
        _layer.AddChild(_marks);
        _layer.MoveChild(_marks, 0);

        _game.Said += _hud.Say;
        sim.NoiseEmitted += ShowNoise;
        sim.AgentsRestored += () => _peopleStale = true;

        _selected.Clear();
        _selected.Add(0);
        _otherFloor = _endShown = _aiming = false;
        _lastActive = null;
        ShowPeople();
        _camera.Target = new Vector3(15, 1, 12);
    }

    /// <summary>One figure for every agent there is; done again after a load, which replaces the agents.</summary>
    private void ShowPeople()
    {
        _peopleStale = false;
        foreach (var view in _people) view.QueueFree();
        _people.Clear();
        foreach (var agent in _game.Sim.Agents)
        {
            var view = AgentView.Create(agent, _game.MemberOf(agent) is { } who ? HeistProps.CrewColors[who.Index] : new Color(0.3f, 0.4f, 0.7f), _world, HeistProps.OutfitOf(_game, agent));
            _stage.AddChild(view);
            _people.Add(view);
            // Only for the eye: guards go by the LightMap.
            if (_game.MemberOf(agent) != null)
                view.AddChild(new OmniLight3D { Position = new Vector3(0, 1.9f, 0.6f), OmniRange = 2.4f, LightEnergy = 0.55f, LightSpecular = 0, LightColor = new Color(0.75f, 0.85f, 1f) });
        }
    }

    private void ShowNoise(Sim.Ai.Noise noise)
    {
        bool crew = _game.MemberOf(noise.Source) != null;
        if (noise.Kind == NoiseKind.Footstep)
        {
            if (crew && noise.Loudness > 2) _noise.Show(noise.Position, noise.Loudness, new Color(0.65f, 0.85f, 1f), 0.28);
        }
        else if (noise.Kind == NoiseKind.Alarm) _noise.Show(noise.Position, noise.Loudness, new Color(1f, 0.35f, 0.28f), 0.4);
        else _noise.Show(noise.Position, noise.Loudness, noise.Loudness > 12 ? new Color(1f, 0.55f, 0.25f) : new Color(1f, 0.92f, 0.60f));
    }

    // ---- saving ----

    private void StartAgain()
    {
        Begin();
        _hud.ShowIntro();
    }

    private bool QuickSave()
    {
        if (_game.Over) return false;
        if (!SaveFile.Write(_savePath, _game.Save))
        {
            _hud.Say("The game could not be saved.");
            return false;
        }
        _hud.Say("Saved. F9 comes back to here.");
        return true;
    }

    private void QuickLoad()
    {
        if (!Godot.FileAccess.FileExists(_savePath))
        {
            _hud.Say("There is no quick save yet (F5).");
            return;
        }
        try
        {
            using var memory = new MemoryStream(Godot.FileAccess.GetFileAsBytes(_savePath));
            _game.Load(memory);
        }
        catch (Exception e) when (e is InvalidDataException or IOException) // all that Load throws for a bad file
        {
            _pause.Tell("Not loaded", "That save is damaged or from another version.");
            return;
        }
        _hud.CloseSheet();
        _passRound = -1; // it was said about a round that is not played any more
        _endShown = _aiming = false;
        _lastActive = null;
        _selected.RemoveWhere(i => _game.Crew[i].Caught);
        _hud.Say("Loaded.");
    }

    // ---- per frame ----

    public override void _PhysicsProcess(double delta)
    {
        if (Covered) return;
        for (int i = 0; i < _speed && !_game.Over; i++)
        {
            _bot?.Act(_game);
            _game.Step();
        }
        PassTurns();
    }

    /// <summary>Ends the turns of those who have nothing left to do, or whom the player told to wait this round.</summary>
    private void PassTurns()
    {
        var sim = _game.Sim;
        if (sim.Mode != TimeMode.TurnBased) _passRound = -1;
        else if (sim.ActiveAgent is { } active && _game.MemberOf(active) != null && !sim.ActionInProgress
            && (_passRound == sim.Round || active.ActionPoints <= 0)) sim.EndTurn();
    }

    public override void _Process(double delta)
    {
        if (_peopleStale || _people.Count != _game.Sim.Agents.Count) ShowPeople();
        _selected.RemoveWhere(i => _game.Crew[i].Caught);
        if (_selected.Count == 0 && _game.Free.FirstOrDefault() is { } left) _selected.Add(left.Index);
        FollowTurn();

        var focus = Leader?.Agent.Cell ?? GroundFloor;
        bool up = _world.Zones.Contains("museum", focus) && focus.Y >= 3;
        if (up != _leaderUp) (_leaderUp, _otherFloor) = (up, false); // the view goes along when the chosen one takes the stairs
        _shownFloor = up != _otherFloor ? UpperFloor : GroundFloor;
        _look.Indoors = _view.OpenBuildingAround(_shownFloor, !_highWalls);
        foreach (var view in _people)
        {
            view.Visible = IsShown(view.Agent) && !_view.IsHidden(view.Agent.Cell);
            view.Selected = _game.MemberOf(view.Agent) is { } who && _selected.Contains(who.Index);
        }

        UpdateHover();
        UpdateMarks();
        UpdateNames();
        _sight.Hovered = _coneMode == 0 ? GuardToShow() : null;
        // The help may have been asked for from the menu: then back to how it ended.
        if (_game.Over && (!_endShown || !_hud.SheetShown && !_pause.Open))
        {
            _endShown = true;
            _hud.ShowEnd(_game.Result!, canLoad: Godot.FileAccess.FileExists(_savePath));
        }
        RunAutomation();
    }

    /// <summary>In turn mode whoever's turn it is is the one chosen, and in view.</summary>
    private void FollowTurn()
    {
        var active = _game.Sim.ActiveAgent;
        if (active == _lastActive) return;
        _lastActive = active;
        if (_game.MemberOf(active) is not { Caught: false } who) return;
        _selected.Clear();
        _selected.Add(who.Index);
        _otherFloor = _aiming = false;
        var at = _camera.UnprojectPosition(FeetOf(who.Agent));
        var screen = GetViewport().GetVisibleRect().Size;
        if (at.X < screen.X * 0.2f || at.X > screen.X * 0.8f || at.Y < screen.Y * 0.2f || at.Y > screen.Y * 0.75f) _camera.CenterOn(FeetOf(who.Agent));
    }

    /// <summary>Small signs over the things near the chosen one that something can be done with.</summary>
    private void UpdateMarks()
    {
        if (_marksIn-- > 0) return;
        _marksIn = 10;
        _marks.Marks.Clear();
        if (Covered || Leader is not { } leader) return;
        foreach (var e in _world.Entities.All)
        {
            if (e.Placement is not (EntityPlacement.Cells or EntityPlacement.Face) || e.Cell.Y >= 3 != Upstairs) continue;
            double far = Math.Max(Math.Abs(e.Cell.X - leader.Agent.X), Math.Abs(e.Cell.Z - leader.Agent.Z));
            if (far > (_allMarks ? 100 : 9) || Offer(e) is not { } offer) continue;
            var at = new Vector3(e.Cell.X, e.Cell.Y, e.Cell.Z) + (e.Placement != EntityPlacement.Face ? new Vector3(e.Size.X / 2f, 0, e.Size.Z / 2f)
                : e.Axis == Axis.X ? new Vector3(0, 0, 0.5f) : new Vector3(0.5f, 0, 0));
            float up = e.Placement == EntityPlacement.Face ? 0.9f : Math.Min(e.Size.Y, 2) + 0.35f;
            // The way in is pointed out until somebody has opened something.
            bool first = e.Get(HeistKeys.Name).AsText == "service_door" && e.IsLocked && _game.Story.Objectives["get_in"].State != Sim.Scenarios.ObjectiveState.Done;
            _marks.Marks.Add((_camera, at + new Vector3(0, up, 0), e.IsLocked, offer.Action.Possible, HeistGame.IsLoot(e) || e.Get(HeistKeys.Shows).AsText.Length > 0, first));
        }
    }

    /// <summary>In turn mode every guard in view bears the name and the colour they have in the turn order.</summary>
    private void UpdateNames()
    {
        _marks.Names.Clear();
        if (_game.Sim.Mode != TimeMode.TurnBased || Covered) return;
        foreach (var view in _people)
            if (view.Visible && _game.MemberOf(view.Agent) == null)
                _marks.Names.Add((_camera, view.Position, HeistGame.ShortNameOf(view.Agent), HeistProps.GuardColor(view.Agent), view.Agent == _game.Sim.ActiveAgent));
    }

    private int _marksIn;
    private bool _allMarks;

    private static Vector3 FeetOf(Agent a) => new((float)a.X, (float)a.Y, (float)a.Z);

    /// <summary>Is somebody on the floor on show, or outside where they can be seen anyway?</summary>
    private bool IsShown(Agent agent)
    {
        if (agent.TakenOut) return false;
        return !_world.Zones.Contains("museum", agent.Cell) || agent.Cell.Y >= 3 == Upstairs;
    }

    /// <summary>The guard whose view matters most: the one pointed at, else one who is noticing somebody, else the nearest on this floor.</summary>
    private Agent? GuardToShow()
    {
        if (_pointedAgent is { } pointed && pointed.Team == _game.GuardTeam) return pointed;
        if (Leader is not { } leader) return null;
        return _game.Npcs.Brains.Where(b => IsShown(b.Agent))
            .OrderByDescending(b => b.Alert).ThenBy(b => b.DistanceTo(leader.Agent)).FirstOrDefault()?.Agent;
    }
}
