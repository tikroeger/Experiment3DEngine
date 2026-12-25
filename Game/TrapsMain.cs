using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Sim;
using Temple;

/// <summary>
/// The showcase for things that fly and roll and for traps: two people in a small temple, about five minutes. All rules are in
/// <see cref="TempleGame"/>, the temple is Levels/trap-temple.level; this scene shows it and passes on input. Started with
/// <c>godot-mono --path Game traps.tscn</c>. What the mouse and the keys do is in TrapsMain.Input.cs, the scripted run in TrapsMain.Script.cs.
/// </summary>
public partial class TrapsMain : Node3D
{
    /// <summary>The player's quick save. Scripted runs never touch it, see <see cref="ReadArguments"/>.</summary>
    private const string PlayerSave = "user://temple.save", ScriptSave = "user://temple-script.save";
    private string _savePath = PlayerSave;
    /// <summary>From the moment it is won to the sheet that says so.</summary>
    private const int EndAfterTicks = 90;

    /// <summary>Neither red like dangerous ground nor gold like the arrow.</summary>
    public static readonly Color[] PartyColors = { new(0.86f, 0.52f, 0.98f), new(0.35f, 0.66f, 0.98f) };

    private static readonly Outfit[] Outfits =
    {
        global::Outfits.Explorer with { Tool = null },
        global::Outfits.Watchman with { Tool = null, Coat = CoatStyle.Jacket, Hat = HatStyle.FlatCap, CoatColor = new(0.24f, 0.44f, 0.68f), Trousers = new(0.55f, 0.47f, 0.34f) },
    };

    private static readonly Look Desert = Look.Neutral with
    {
        Name = "desert",
        BackgroundTop = new Color(0.86f, 0.72f, 0.52f), BackgroundBottom = new Color(0.74f, 0.58f, 0.40f),
        AmbientAbove = new Color(0.66f, 0.70f, 0.84f), AmbientBelow = new Color(0.62f, 0.48f, 0.34f), AmbientEnergy = 0.50f,
        Sun = new SunLook(Elevation: 42, Heading: 160, new Color(1.0f, 0.90f, 0.72f), Energy: 1.25f) { ShadowBlur = 1.3f },
        Contrast = 1.05f, Saturation = 1.05f,
        Weather = new WeatherLook(Count: 900, Size: 0.08f, new Color(1f, 0.94f, 0.80f, 0.35f), Velocity: new Vector3(0.25f, -0.05f, 0.10f), Sway: 0.6f) { Twinkle = 0.5f },
    };

    /// <summary>Redder and stronger than usual: the floors here are of the colour of sand.</summary>
    private static readonly OverlayStyle Danger = new TrapStyle().Danger with { Color = new Color(0.95f, 0.16f, 0.08f), Fill = 0.38f, LowFill = 0.38f, Line = 0.95f, LineWidth = 0.06f };

    private TempleGame _game = null!;
    /// <summary>Everything that belongs to the game on show; starting again replaces it.</summary>
    private Node3D _stage = null!;
    private World _world = null!;
    private WorldView _view = null!;
    private EntityView _things = null!;
    private MoverView _movers = null!;
    private TrapView _traps = null!;
    private ThrowArc _arc = null!;
    private TurnView _turns = null!;
    private Pointer _pointer = null!;
    private LookRig _look = null!;
    private IsoCamera _camera = null!;
    private CanvasLayer _layer = null!;
    private TempleHud _hud = null!;
    private GroundMarker _cursor = null!, _goal = null!;
    private ChoiceMenu _menu = null!;
    private GameMenu _pause = null!;
    /// <summary>Something to read or choose covers the game, and it waits.</summary>
    private bool Covered => _hud.SheetShown || _pause.Open;
    private readonly List<AgentView> _people = new();
    private readonly HashSet<int> _selected = new();
    private bool _peopleStale, _highWalls;
    private Agent? _lastActive;

    public override void _Ready()
    {
        Ui.Use(UiStyle.Temple, this);
        _look = LookRig.AddTo(this, Desert);
        _camera = new IsoCamera { Name = "Camera", Yaw = 325, SizeGoal = 15 };
        AddChild(_camera);
        _cursor = GroundMarker.Create(WalkHere, new Vector2(0.9f, 0.9f), corner: 0.45f, fill: 0.25f, reach: 0.3f);
        AddChild(_cursor);
        _goal = GroundMarker.Create(new Color(1f, 0.80f, 0.28f), new Vector2(0.8f, 0.8f), corner: 0.4f, fill: 0.15f, arrowHeight: 1.7f, reach: 0.3f);
        AddChild(_goal);
        _layer = new CanvasLayer();
        AddChild(_layer);
        _menu = new ChoiceMenu();
        AddChild(_menu);
        var above = new CanvasLayer { Layer = 2 };
        AddChild(above);
        above.AddChild(_pause = new GameMenu { Save = QuickSave, Load = QuickLoad, Help = () => _hud.ShowHelp(), Restart = StartAgain });
        Begin();
        ReadArguments();
        if (!_scripted) _hud.ShowIntro();
    }

    /// <summary>The levels lie beside the project, not in it.</summary>
    private static string ReadLevel() => File.ReadAllText(Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "Levels", TempleGame.LevelName));

    private void Begin()
    {
        _game = new TempleGame(ReadLevel());
        _world = _game.World;
        _stage?.QueueFree();
        foreach (var child in _layer.GetChildren()) child.QueueFree();
        _stage = new Node3D { Name = "Stage" };
        AddChild(_stage);
        var sim = _game.Sim;

        _view = new WorldView { Name = "WorldView" };
        _stage.AddChild(_view);
        _view.Init(_world);

        _people.Clear();
        _things = new EntityView { Name = "Things" };
        _stage.AddChild(_things);
        var models = EntityModels.CreateDefault(Furnishing.Museum);
        RegisterModels(models);
        _things.Init(_world, _view, models, id => _people.FirstOrDefault(v => v.Agent.Id == id)?.Hand);

        // These lines show all there is of flights, rolling and traps.
        _movers = MoverView.Create(sim, _view, _things);
        _movers.Dust = new Color(0.90f, 0.83f, 0.70f, 0.75f);
        _stage.AddChild(_movers);
        _stage.AddChild(FlightView.Create(sim, _things));
        _traps = TrapView.Create(sim, _view, () => _game.Party.Select(w => w.Agent), new TrapStyle { Danger = Danger });
        _stage.AddChild(_traps);
        _things.Shows = e => !_traps.Conceals(e);
        _stage.AddChild(LeapPose.Create(() => _people));
        _arc = ThrowArc.Create();
        _stage.AddChild(_arc);

        _pointer = new Pointer(_world, _view)
        {
            People = _people,
            Things = _things,
            Matters = e => !_traps.Conceals(e) && (_aiming ? e.Def.BlocksMovement : Offers(e).Count > 0),
        };
        _turns = TurnView.Create(sim, _view);
        _stage.AddChild(_turns);

        _hud = TempleHud.Create(_game);
        _hud.Selected = _selected.Contains;
        _hud.Picked += Select;
        _hud.BothPicked += SelectBoth;
        _hud.Actions = Actions();
        _hud.Closed += _hud.CloseSheet;
        // The sheet goes with the hud, so not while its button is being pressed.
        _hud.Again += () => Callable.From(StartAgain).CallDeferred();
        _hud.LoadAsked += QuickLoad;
        _layer.AddChild(_hud);
        var strip = TurnHud.Create(_turns);
        strip.Room = () => _hud.FreeBelow;
        strip.ColorOf = a => _game.Of(a) is { } who ? PartyColors[who.Index] : Colors.Gray;
        _layer.AddChild(strip);

        _game.Said += _hud.Say;
        sim.AgentsRestored += () => _peopleStale = true;
        _selected.Clear();
        _selected.Add(0);
        _aiming = false;
        _lastActive = null;
        ShowPeople();
        _camera.Target = new Vector3(6, 3, 5);
    }

    private void StartAgain()
    {
        (_againUntil, _paused) = (0, false);
        Begin();
        _hud.ShowIntro();
    }

    private static void RegisterModels(EntityModels models)
    {
        models.Register(TempleGame.Plate, TrapProps.Plate());
        models.Register(TempleGame.Wire, TrapProps.Wire(height: 0.26f, cord: new Color(0.16f, 0.07f, 0.06f)));
        models.Register("switch", TrapProps.Lever());
        models.Register(TempleGame.Boulder, TrapProps.Boulder());
        models.Register(TempleGame.Dart, TrapProps.Dart());
        models.Register(TempleGame.Stone, TrapProps.Stone());
        models.Register(TempleGame.Gate, TrapProps.Portcullis());
        models.Register("planks", TrapProps.Planks());
        models.Register(TempleGame.Idol, new(_ => MuseumProps.Idol()) { HeldSize = 0.42f });
        models.Register(TempleGame.Pedestal, new(shape => PedestalWith(shape.Variant is true)) { Variant = (e, world) => world.Entities.ContentsOf(e).Count > 0 });
        models.Register(TempleGame.Jar, new(shape => MysteryProps.CanopicJar(shape.Variant is int head ? head : 0)) { Variant = (e, _) => e.Id % 3 });
        models.Register("brazier", new(_ => WithLight(MysteryProps.Brazier())));
        models.Register("pillar", new(_ => MysteryProps.TombPillar()));
        models.Register("guardian", new(_ => MysteryProps.TombGuardian()));
    }

    private static Node3D PedestalWith(bool idol)
    {
        const float height = 1.0f;
        var stone = MuseumProps.Plinth(height, new Color(0.66f, 0.56f, 0.42f));
        if (!idol) return PropKit.Root("Pedestal", stone);
        var on = MuseumProps.Idol();
        on.Position = new Vector3(0, height, 0);
        return PropKit.Root("Pedestal", stone, on);
    }

    private static Node3D WithLight(Node3D brazier) => PropKit.Root("Brazier", brazier,
        new OmniLight3D { Position = new Vector3(0, 1.3f, 0), OmniRange = 5.5f, LightEnergy = 1.1f, LightColor = new Color(1f, 0.70f, 0.38f), LightSpecular = 0.2f, ShadowEnabled = true });

    /// <summary>One figure for each; done again after a load, which replaces the agents.</summary>
    private void ShowPeople()
    {
        _peopleStale = false;
        foreach (var view in _people) view.QueueFree();
        _people.Clear();
        foreach (var who in _game.Party)
        {
            var view = AgentView.Create(who.Agent, PartyColors[who.Index], _world, Outfits[who.Index]);
            view.Carrier = _movers.Under;
            _stage.AddChild(view);
            _people.Add(view);
        }
    }

    // ---- saving ----

    private void QuickSave()
    {
        if (_game.Won)
        {
            _hud.Say("It is won. There is nothing left to save.");
            return;
        }
        using var memory = new MemoryStream();
        _game.Save(memory);
        using var file = Godot.FileAccess.Open(_savePath, Godot.FileAccess.ModeFlags.Write);
        if (file == null)
        {
            _hud.Say("The game could not be saved.");
            return;
        }
        file.StoreBuffer(memory.ToArray());
        _hud.Say("Saved. F9 comes back to here.");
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
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            _hud.Say("That save is damaged or from another version.");
            return;
        }
        (_aiming, _lastActive, _peopleStale) = (false, null, true);
        _hud.CloseSheet();
        _hud.Say("Loaded.");
    }

    // ---- per frame ----

    public override void _PhysicsProcess(double delta)
    {
        if (Covered) return;
        for (int i = 0; i < _speed && !_paused; i++) _game.Step();
        var sim = _game.Sim;
        // Whoever has nothing left to do does not have to say so.
        if (sim.ActiveAgent is { ActionPoints: <= 0 } && !sim.ActionInProgress) sim.EndTurn();
    }

    public override void _Process(double delta)
    {
        if (_peopleStale) ShowPeople();
        _selected.RemoveWhere(i => _game.Party[i].Down);
        if (_selected.Count == 0 && _game.Party.FirstOrDefault(w => !w.Down) is { } left) _selected.Add(left.Index);
        FollowTurn();

        if (Leader is { } leader)
        {
            // Open as long as one of them is in there, whoever is chosen.
            var open = Inside(leader.Agent.Cell);
            foreach (var who in _game.Party)
                if (WallCut.CeilingAbove(_world, open) == null && !who.Down) open = Inside(who.Agent.Cell);
            _look.Indoors = _view.OpenBuildingAround(open, !_highWalls);
            Follow(leader);
        }
        foreach (var view in _people)
        {
            view.Visible = !view.Agent.TakenOut && !_view.IsHidden(view.Agent.Cell);
            view.Selected = _game.Of(view.Agent) is { } who && _selected.Contains(who.Index);
        }
        UpdateHover();
        PointAtGoal();
        _hud.Paused = _paused;
        // Not at once: one wants to see the two standing outside with it.
        if (_game.Won && !Covered && _game.Sim.Tick >= _game.WonAt + EndAfterTicks) _hud.ShowEnd(canLoad: Godot.FileAccess.FileExists(_savePath));
        RunAutomation();
    }

    /// <summary>Whoever stands at the door sees into the temple: the first cell under a roof within a few steps, or the cell itself.</summary>
    private Int3 Inside(Int3 cell)
    {
        if (WallCut.CeilingAbove(_world, cell) != null) return cell;
        foreach (var way in new Int3[] { new(1, 0, 0), new(-1, 0, 0), new(0, 0, 1), new(0, 0, -1) })
        {
            var at = cell;
            for (int i = 0; i < 3 && !_world.WallBetween(at, at + way) && !_world.IsFullSolid(at + way); i++)
                if (WallCut.CeilingAbove(_world, at += way) != null) return at;
        }
        return cell;
    }

    /// <summary>A golden arrow over what the hint is about, as long as hints are shown.</summary>
    private void PointAtGoal()
    {
        _goal.Visible = false;
        if (!_hud.Advises || _game.Advice().Place is not { } name) return;
        Vector3 at;
        // Close above the ground: any higher and from this side it would seem to be about the ground behind.
        float high = 0.55f;
        if (_game.Find(name) is { } thing)
        {
            var outer = _world.Entities.Outermost(thing);
            if (outer.Placement is not (EntityPlacement.Cells or EntityPlacement.Face) || _traps.Conceals(outer) || _things.NodeOf(outer.Id) is not { } node || !node.IsVisibleInTree()) return;
            if (outer.Placement == EntityPlacement.Face) high = 1.35f;
            else if (outer.Def.BlocksMovement) high = outer.Def.Size.Y + 0.55f;
            // In front of what hangs on a wall.
            at = node.Position + (outer.Placement == EntityPlacement.Face ? node.Basis.Z.Normalized() * 0.45f : Vector3.Zero);
        }
        else if (_world.Markers.TryGet(name, out var marker) && !_view.IsHidden(marker.Cell)) at = new Vector3(marker.Cell.X + 0.5f, Nav.FeetHeight(_world, marker.Cell), marker.Cell.Z + 0.5f);
        else return;
        // Whoever is aiming there already has found it, and wants to see it.
        if (_plan is { } plan && FeetDistance(plan.Path.Points[^1], at) < 1.3f) return;
        _goal.Position = at;
        _goal.ArrowHeight = high;
        _goal.Visible = true;
    }

    /// <summary>In turn mode whoever's turn it is is the one chosen.</summary>
    private void FollowTurn()
    {
        var active = _game.Sim.ActiveAgent;
        if (active == _lastActive) return;
        _lastActive = active;
        if (_game.Of(active) is not { } who) return;
        _selected.Clear();
        _selected.Add(who.Index);
        _aiming = false;
    }

    /// <summary>The view goes along when the chosen one walks towards the edge of it.</summary>
    private void Follow(Explorer who)
    {
        if (_scriptLooks || !who.Agent.Moving) return;
        var at = _camera.UnprojectPosition(FeetOf(who.Agent));
        var screen = GetViewport().GetVisibleRect().Size;
        if (at.X < screen.X * 0.28f || at.X > screen.X * 0.72f || at.Y < screen.Y * 0.28f || at.Y > screen.Y * 0.72f)
            _camera.Target = _camera.Target.Lerp(FeetOf(who.Agent), 0.05f);
    }

    private static float FeetDistance(Vec3d a, Vector3 b) => new Vector2((float)a.X - b.X, (float)a.Z - b.Z).Length();

    private static Vector3 FeetOf(Agent a) => new((float)a.X, (float)a.Y, (float)a.Z);
}
