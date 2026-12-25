using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Sim;
using Sim.Ai;
using Tide;

/// <summary>
/// Low Water: three people, a house on a tidal rock, and the sea coming up through it. All rules live in <see cref="TideGame"/>;
/// this scene shows it and passes on input. Started with <c>godot-mono --path Game tide.tscn</c>. What the mouse and the keys
/// do is in TideMain.Input.cs, the scripted runs in TideMain.Script.cs.
/// </summary>
public partial class TideMain : Node3D
{
    /// <summary>The player's quick save. Scripted runs must never touch it, see <see cref="ReadArguments"/>.</summary>
    private const string PlayerSave = "user://tide.save", ScriptSave = "user://tide-script.save";
    private string _savePath = PlayerSave;

    private static readonly Look DuskLook = Look.Night with
    {
        Name = "tide", BackgroundTop = new Color(0.13f, 0.20f, 0.26f), BackgroundBottom = new Color(0.06f, 0.11f, 0.15f),
        AmbientAbove = new Color(0.34f, 0.50f, 0.62f), AmbientBelow = new Color(0.30f, 0.28f, 0.30f),
        AmbientEnergy = 1.6f, Saturation = 1.0f, Contrast = 1.05f, Weather = null,
        Fog = new FogLook(new Color(0.05f, 0.10f, 0.13f), Strength: 0.6f, Near: 10, Far: 50),
    };

    private TideGame _game = null!;
    /// <summary>Everything that belongs to the game on show; starting again replaces it.</summary>
    private Node3D _stage = null!;
    private World _world = null!;
    private WorldView _view = null!;
    private EntityView _things = null!;
    private TurnView _turns = null!;
    private FogView _fog = null!;
    private HeistNoise _noise = null!;
    private CellOverlay _lit = null!;
    private LookRig _look = null!;
    private IsoCamera _camera = null!;
    private CanvasLayer _layer = null!;
    private TideHud _hud = null!;
    private TideNotebook _book = null!;
    private TurnHud _strip = null!;
    private GameMenu _pause = null!;
    private HeistMarks _marks = null!;
    private GroundMarker _cursor = null!;
    private ChoiceMenu _menu = null!;
    private TideSea _sea = null!;
    private readonly List<AgentView> _people = new();
    private readonly HashSet<int> _selected = new();
    private bool _knowAll, _peopleStale, _endShown, _highWalls, _showLit, _allMarks;
    private Agent? _lastActive;
    /// <summary>The floor the player looks at instead of the one the chosen one is on.</summary>
    private int? _otherFloor;
    private int _shownFloor = 1, _leaderFloor = 1, _marksIn, _litIn;
    /// <summary>The round in which the rest of the party passes.</summary>
    private int _passRound = -1;

    private static readonly string[] FloorNames = { "Cellar", "Ground", "Upstairs", "Roof" };

    public override void _Ready()
    {
        Ui.Use(UiStyle.Tide, this);
        _look = LookRig.AddTo(this, DuskLook);
        _camera = new IsoCamera { Name = "Camera", Yaw = 215, SizeGoal = 21 };
        AddChild(_camera);
        _cursor = GroundMarker.Create(WalkHere, new Vector2(0.9f, 0.9f), corner: 0.45f, fill: 0.25f, reach: 0.3f);
        AddChild(_cursor);
        _layer = new CanvasLayer();
        AddChild(_layer);
        _menu = new ChoiceMenu();
        AddChild(_menu);
        var above = new CanvasLayer { Layer = 2 };
        AddChild(above);
        above.AddChild(_pause = new GameMenu { Save = QuickSave, Load = QuickLoad, Help = () => _hud.ShowHelp(), Restart = StartAgain });
        _seed = SeedAsked();
        Begin();
        ReadArguments();
        if (!_scripted) _hud.ShowIntro();
    }

    /// <summary>The evening asked for with --seed, played again and again; else every evening is another.</summary>
    private ulong? _seed;

    /// <summary>A new evening, in place of the one on show.</summary>
    private void Begin()
    {
        _game = new TideGame(new TideOptions { Seed = _seed ?? (ulong)Random.Shared.Next(1, 10000) });
        _world = _game.World;
        _stage?.QueueFree();
        foreach (var child in _layer.GetChildren())
        {
            _layer.RemoveChild(child); // at once: the order of the new ones is counted from the first
            child.QueueFree();
        }
        _stage = new Node3D { Name = "Stage" };
        AddChild(_stage);

        _view = new WorldView { Name = "WorldView" };
        _stage.AddChild(_view);
        _view.Init(_world);
        _sea = new TideSea { Name = "Sea", Game = _game, View = _view };
        _stage.AddChild(_sea);

        _people.Clear();
        _things = new EntityView { Name = "Things" };
        _stage.AddChild(_things);
        var models = EntityModels.CreateDefault(Furnishing.Museum);
        TideProps.Register(models);
        _things.Init(_world, _view, models, id => _people.FirstOrDefault(v => v.Agent.Id == id)?.Hand);

        _pointer = new Pointer(_world, _view)
        {
            People = _people,
            Things = _things,
            // Furniture that is only in the way does not matter; a click there is a click on the floor beside it.
            Matters = e => Knows(e) && Offer(e) != null,
            PersonMargin = 0.12f,
        };

        var sim = _game.Sim;
        _turns = TurnView.Create(sim, _view);
        _stage.AddChild(_turns);
        _fog = FogView.Create(sim, new FogStyle { DarkCover = 0.34f, Dark = new Color(0.04f, 0.11f, 0.17f), RememberedCover = 0.30f, Remembered = new Color(0.10f, 0.17f, 0.22f), UnseenCover = 0.90f, Unseen = new Color(0.04f, 0.075f, 0.10f) });
        _stage.AddChild(_fog);
        _fog.Darkness = true;
        _fog.FogOfWar = true;
        _fog.Range = 12;
        _fog.SaveWith("tide.seen");
        _things.Shows = _fog.Shows;
        _noise = new HeistNoise { Name = "Noise" };
        _stage.AddChild(_noise);
        _lit = CellOverlay.Create(_world, _view, new OverlayStyle(new Color(1f, 0.82f, 0.42f)) { Fill = 0.10f, LowFill = 0.10f, CellHint = 0, Line = 0.9f });
        _stage.AddChild(_lit);

        _hud = TideHud.Create(_game);
        _hud.Selected = _selected.Contains;
        _hud.Knows = a => a.Team != _game.DrownedTeam || _fog.InView(a.Cell);
        _hud.ShownFloor = () => _shownFloor;
        _hud.Covered = () => Paused;
        _hud.Picked += Select;
        _hud.Asked += OpenPockets;
        _hud.FloorAsked += floor => _otherFloor = floor;
        _hud.Actions = Actions();
        _hud.Closed += CloseSheet;
        // The sheet goes with the hud, so not while its button is being pressed.
        _hud.Again += () => Callable.From(StartAgain).CallDeferred();
        _hud.LoadAsked += QuickLoad;
        _layer.AddChild(_hud);
        _strip = TurnHud.Create(_turns);
        _strip.Room = () => _hud.FreeBelow;
        _strip.ColorOf = a => TideProps.ColorOf(_game, a);
        _strip.Conceals = a => _game.MemberOf(a) is { Able: false };
        _layer.AddChild(_strip);
        _layer.MoveChild(_strip, 1);
        _marks = new HeistMarks { Name = "Marks" };
        _layer.AddChild(_marks);
        _layer.MoveChild(_marks, 0);
        _book = TideNotebook.Create(_game);
        _book.Seen = Knows;
        _book.Closed += _book.Close;
        _layer.AddChild(_book);

        _game.Said += _hud.Tell;
        _game.Checked += _hud.ShowDraw;
        _game.Story.EventRaised += e =>
        {
            if (e.Name == "clue") _hud.ShowClue(_game.Puzzle.All[(int)e.Value]);
        };
        // They walked there and could not do it: somebody has to say why.
        sim.WorkFailed += (agent, _, why) =>
        {
            if (_game.WhyFailed(agent, why) is { } text) _hud.Say(text);
        };
        sim.NoiseEmitted += ShowNoise;
        sim.AgentsRestored += () => _peopleStale = true;

        _selected.Clear();
        _selected.UnionWith([0, 1, 2]);
        _otherFloor = null;
        _endShown = false;
        _lastActive = null;
        ShowPeople();
        _camera.Target = new Vector3(20.5f, 4, 9.5f);
        _camera.SizeGoal = 17;
        PutUpBeacon();
    }

    private void PutUpBeacon()
    {
        if (_beacon != null && IsInstanceValid(_beacon)) _beacon.QueueFree();
        _beacon = GroundMarker.Create(Ui.Colours.Aim, new Vector2(2.6f, 1.6f), corner: 0.4f, fill: 0.2f, arrowHeight: 0.6f);
        _beacon.Position = new Vector3(20.5f, 4, 11);
        _stage.AddChild(_beacon);
    }

    /// <summary>
    /// The first two places to click: the floor behind the front door, and the door to the cellar, which the sea takes
    /// first. Gone once somebody has been down there, has found something elsewhere, or it is too late for it.
    /// </summary>
    private GroundMarker? _beacon;
    private static readonly Vector3 CellarDoor = new(18, 4, 15.5f);

    private void ShowTheWay(bool inside)
    {
        if (_beacon == null) return;
        _beacon.Visible = !Paused && _shownFloor == 1;
        if (inside) _beacon.Position = CellarDoor;
        if (_game.Party.Any(m => m.Agent.Cell.Y < 4) || _game.Known.Any() || _game.SeaLevel > 1.4)
        {
            _beacon.QueueFree();
            _beacon = null;
        }
    }

    /// <summary>A click on the mark at the cellar door means the cellar, not the floor before its door.</summary>
    private Int3 Meant(Int3 goal) => _beacon != null && _beacon.Position == CellarDoor && goal.Y == 4 && goal.Z is 15 && goal.X is >= 16 and <= 18
        && Nav.SnapToStandable(_world, new Int3(13, 1, 18), 3) is { } below ? below : goal;

    /// <summary>One figure for every agent there is; done again when one comes or goes, and after a load, which replaces them.</summary>
    private void ShowPeople()
    {
        _peopleStale = false;
        foreach (var gone in _people.Where(v => !_game.Sim.Agents.Contains(v.Agent)).ToList())
        {
            gone.QueueFree();
            _people.Remove(gone);
        }
        foreach (var agent in _game.Sim.Agents)
        {
            if (_people.Any(v => v.Agent == agent)) continue;
            bool ours = _game.MemberOf(agent) != null;
            var view = AgentView.Create(agent, TideProps.ColorOf(_game, agent), _world, TideProps.OutfitOf(_game, agent));
            _stage.AddChild(view);
            _people.Add(view);
            // Only for the eye: the rules go by the LightMap. What comes out of the sea has a cold gleam about it.
            view.AddChild(new OmniLight3D
            {
                Position = new Vector3(0, ours ? 1.9f : 1.2f, 0.6f), OmniRange = ours ? 2.4f : 3.0f, LightEnergy = ours ? 0.6f : 1.3f, LightSpecular = 0,
                LightColor = ours ? new Color(0.80f, 0.86f, 1f) : TideProps.DrownedColor,
            });
        }
    }

    private void ShowNoise(Sim.Ai.Noise noise)
    {
        bool ours = _game.MemberOf(noise.Source) != null, theirs = noise.Source != null && !ours;
        // One of them is heard before it is seen: rings through the walls, on whatever floor is on show.
        if (theirs)
        {
            if (TideGame.FloorOf((int)Math.Floor(noise.Position.Y)) == _shownFloor) _noise.Show(noise.Position, Math.Min(noise.Loudness, 6), TideProps.DrownedColor, noise.Kind == NoiseKind.Footstep ? 0.55 : 0.9);
        }
        else if (noise.Kind != NoiseKind.Footstep) _noise.Show(noise.Position, noise.Loudness, ours ? new Color(1f, 0.70f, 0.36f) : new Color(0.55f, 0.80f, 1f));
    }

    // ---- saving ----

    /// <summary>Another evening, with its first page.</summary>
    private void StartAgain()
    {
        Begin();
        _hud.ShowIntro();
    }

    private void QuickSave()
    {
        if (_game.Over) return;
        // Beside the old one first: if the disk is full or the game is killed meanwhile, that is still there.
        string path = ProjectSettings.GlobalizePath(_savePath), beside = path + ".new";
        try
        {
            using (var file = File.Create(beside)) _game.Save(file);
            File.Move(beside, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _hud.Notice("The game could not be saved.");
            return;
        }
        _hud.Notice("Saved. F9 comes back to here.");
    }

    private void QuickLoad()
    {
        _book.Close(); // what there is to say stands behind it
        if (!Godot.FileAccess.FileExists(_savePath))
        {
            _hud.Notice("There is no quick save yet (F5).");
            return;
        }
        try
        {
            using var memory = new MemoryStream(Godot.FileAccess.GetFileAsBytes(_savePath));
            _game.Load(memory);
        }
        catch (Exception e) when (e is InvalidDataException or IOException) // all that Load throws for a bad file
        {
            _hud.Notice("That save is damaged or from another version.");
            return;
        }
        _hud.CloseSheet();
        _passRound = -1; // it was said about a round that is not played any more
        _endShown = false;
        _lastActive = null;
        PutUpBeacon(); // goes again by itself if it is too late for it
        _hud.Forget();
        _hud.Say("Loaded.");
    }

    // ---- per frame ----

    /// <summary>Nothing moves while something is to be read or chosen.</summary>
    private bool Paused => _hud.SheetShown || _book.Visible || _pause.Open;

    public override void _PhysicsProcess(double delta)
    {
        if (Paused) return;
        for (int i = 0; i < _speed && !_game.Over; i++)
        {
            _bot?.Act(_game);
            Timed("the rules, a step", _game.Step);
        }
        PassTurns();
    }

    /// <summary>Ends the turns of those who have nothing left to do, or whom the player told to wait this round.</summary>
    private void PassTurns()
    {
        var sim = _game.Sim;
        if (sim.Mode != TimeMode.TurnBased) _passRound = -1;
        else if (sim.ActiveAgent is { } active && _game.MemberOf(active) is { Able: true } && !sim.ActionInProgress
            && (_passRound == sim.Round || active.ActionPoints <= 0)) sim.EndTurn();
    }

    public override void _Process(double delta)
    {
        if (_peopleStale || _people.Count != _game.Sim.Agents.Count || _people.Any(v => v.Agent.Gone)) ShowPeople();
        KeepSelection();
        FollowTurn();
        Timed("own: floor", ShowFloor);
        foreach (var view in _people)
        {
            view.Visible = !view.Agent.TakenOut && _fog.Shows(view.Agent) && IsShown(view.Agent.Cell) && !_view.IsHidden(view.Agent.Cell);
            view.Selected = _game.MemberOf(view.Agent) is { } who && _selected.Contains(who.Index);
            // Whoever is down lies on the floor.
            bool down = _game.MemberOf(view.Agent) is { State: MemberState.Down };
            view.RotationDegrees = new Vector3(down ? -86 : 0, view.RotationDegrees.Y, 0);
        }
        Timed("own: hover", UpdateHover);
        Timed("own: marks", UpdateMarks);
        UpdateNames();
        Timed("own: lit", UpdateLit);
        _strip.Visible = !Paused;
        if (_game.Over && !_endShown)
        {
            _endShown = true;
            _hud.ShowEnd(_game.Result!, canLoad: Godot.FileAccess.FileExists(_savePath));
        }
        RunAutomation(delta);
    }

    private void KeepSelection()
    {
        _selected.RemoveWhere(i => _game.Party[i].State is not (MemberState.Well or MemberState.Frightened) || _game.Party[i].CarriedBy >= 0);
        if (_selected.Count == 0 && _game.Able.FirstOrDefault() is { } left) _selected.Add(left.Index);
    }

    /// <summary>Shows the floor the chosen one is on, or the one the player asked for, with everything above it taken off.</summary>
    private void ShowFloor()
    {
        var cell = Leader?.Agent.Cell ?? new Int3(20, 4, 14);
        int floor = TideGame.FloorOf(cell.Y);
        bool inside = _world.Zones.Contains("house", cell) || floor == 3;
        ShowTheWay(inside);
        if (!inside) floor = 1; // before the front door
        if (floor != _leaderFloor) (_leaderFloor, _otherFloor) = (floor, null); // the view goes along when the chosen one takes the stairs
        _shownFloor = _otherFloor ?? floor;
        // Whole only behind the first page: what cannot be seen cannot be clicked, and the way in must be plain.
        CutOpen(_game.Seconds < 1 && _hud.SheetShown);
        if (_otherFloor is { } other) _camera.Target = _camera.Target with { Y = 1 + 3 * other };
    }

    /// <summary>
    /// Takes off everything above the floor on show, always for the whole house: rooms behind a shut door belong to it too,
    /// and the cellar lies in the rock, where the engine finds no building.
    /// </summary>
    private void CutOpen(bool whole)
    {
        var back = _camera.GlobalBasis.Z;
        _side = _side.Follow(back.X, back.Z);
        int floor = 1 + 3 * _shownFloor;
        var cut = whole || _shownFloor == 3 ? Cutaway.None : new Cutaway(floor + 3, _highWalls ? int.MaxValue : floor, House, _side);
        _view.SetCut(cut);
        _look.Indoors = cut.Walls;
        // Into the cellar one looks from higher up, or the rock around it would hide half of it.
        if (_shownFloor == 0 && _pitchBefore == null) (_pitchBefore, _pitchGoal) = (_camera.Pitch, Math.Max(_camera.Pitch, 58));
        else if (_shownFloor != 0 && _pitchBefore is { } before) (_pitchBefore, _pitchGoal) = (null, before);
        if (_pitchGoal is not { } goal) return;
        _camera.Pitch = Mathf.MoveToward(_camera.Pitch, goal, 1.5f);
        if (_camera.Pitch == goal) _pitchGoal = null;
    }

    private static readonly Footprint House = Footprint.Box(10, 9, 31, 24);
    private ViewSide _side = ViewSide.Any;
    private float? _pitchBefore, _pitchGoal;

    private bool IsShown(Int3 cell) => !_world.Zones.Contains("house", cell) && cell.Y < 10 || TideGame.FloorOf(cell.Y) == _shownFloor;

    /// <summary>In turn mode whoever's turn it is is the one chosen, and in view.</summary>
    private void FollowTurn()
    {
        var active = _game.Sim.ActiveAgent;
        if (active == _lastActive) return;
        _lastActive = active;
        if (_game.MemberOf(active) is not { Able: true } who) return;
        _selected.Clear();
        _selected.Add(who.Index);
        _otherFloor = null;
        var at = _camera.UnprojectPosition(FeetOf(who.Agent));
        var screen = GetViewport().GetVisibleRect().Size;
        if (at.X < screen.X * 0.25f || at.X > screen.X * 0.75f || at.Y < screen.Y * 0.2f || at.Y > screen.Y * 0.75f) _camera.CenterOn(FeetOf(who.Agent));
    }

    /// <summary>Has the party seen this thing? Tall furniture hides the very cell it stands in, so the floor in front of it counts too.</summary>
    private bool Knows(Entity e) => _knowAll || _fog.WasSeen(e.Cell) || _game.Sim.InteractionSpots(e).Any(_fog.WasSeen);

    /// <summary>Small signs over the things near the chosen ones that something can be done with.</summary>
    private void UpdateMarks()
    {
        if (_marksIn-- > 0) return;
        _marksIn = 10;
        _marks.Marks.Clear();
        _marked.Clear();
        if (Paused || Leader is not { } leader) return;
        foreach (var e in _world.Entities.All)
        {
            if (e.Placement is not (EntityPlacement.Cells or EntityPlacement.Face) || !IsShown(e.Cell) || !Knows(e)) continue;
            double far = Math.Max(Math.Abs(e.Cell.X - leader.Agent.X), Math.Abs(e.Cell.Z - leader.Agent.Z));
            bool precious = e.Def.Name is TideDefs.Clue or TideDefs.Relic or TideDefs.Place or TideDefs.OilCan;
            if (far > (_allMarks || precious ? 100 : 8) || Offer(e) is not { } offer) continue;
            // What is done with needs no sign any more, and a lamp or a door only one if it matters now.
            if (e.Get(TideKeys.Searched).AsBool || e.Get(TideKeys.Known).AsBool || !_allMarks && (offer.Action.Verb is VerbNames.Close or TideVerbs.Douse || offer.Action.Verb == VerbNames.Open && LeadsNowhereNew(e))) continue;
            var at = new Vector3(e.Cell.X, e.Cell.Y, e.Cell.Z) + (e.Placement != EntityPlacement.Face ? new Vector3(e.Size.X / 2f, 0, e.Size.Z / 2f)
                : e.Axis == Axis.X ? new Vector3(0, 0, 0.5f) : new Vector3(0.5f, 0, 0));
            float up = e.Placement == EntityPlacement.Face ? 0.9f : Math.Min(e.Size.Y, 2) + 0.35f;
            _marks.Marks.Add((_camera, at + new Vector3(0, up, 0), e.Get(TideKeys.Jammed).AsBool, offer.Action.Possible, precious, false));
            _marked.Add((e, at + new Vector3(0, up, 0)));
        }
    }

    /// <summary>Has the party seen what lies on both sides of a door? Behind the others there is something to find.</summary>
    private bool LeadsNowhereNew(Entity door) => _fog.WasSeen(door.Cell) && _fog.WasSeen(new FaceRef(door.Cell, door.Axis).Opposite);

    /// <summary>In turn mode everybody in view bears the name and the colour they have in the turn order.</summary>
    private void UpdateNames()
    {
        _marks.Names.Clear();
        if (Paused) return;
        foreach (var view in _people)
        {
            if (!view.Visible) continue;
            var who = _game.MemberOf(view.Agent);
            if (who == null) _marks.Names.Add((_camera, view.Position, "Drowned", TideProps.DrownedColor, view.Agent == _game.Sim.ActiveAgent));
            else if (Turns || who.State != MemberState.Well)
                _marks.Names.Add((_camera, view.Position, who.State switch { MemberState.Down => $"{who.First}: DOWN", MemberState.Frightened => $"{who.First}: terrified", _ => who.First }, TideProps.PartyColors[who.Index], view.Agent == _game.Sim.ActiveAgent));
        }
    }

    /// <summary>In turn mode, and when asked for: the floor on which the light keeps them off.</summary>
    private void UpdateLit()
    {
        if (_litIn-- > 0) return;
        _litIn = 8;
        if (Paused || !(Turns || _showLit))
        {
            _lit.Clear();
            return;
        }
        int y = 1 + 3 * _shownFloor;
        var cells = new List<Int3>();
        for (int x = 10; x <= 31; x++)
        for (int z = 9; z <= 24; z++)
        {
            var c = new Int3(x, y, z);
            if (_fog.WasSeen(c) && _game.IsLit(c) && Nav.IsStandable(_world, c, ignoreFill: true)) cells.Add(c);
        }
        _lit.Show(cells);
    }

    private static Vector3 FeetOf(Agent a) => new((float)a.X, (float)a.Y, (float)a.Z);
}
