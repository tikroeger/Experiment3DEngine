using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Sim;
using Tomb;

/// <summary>
/// The tomb of the Weighing Queen: two explorers, one light and one strong, and a tomb in which everything goes by weight. All
/// rules live in <see cref="TombGame"/>; this scene shows it and passes on input. Started with
/// <c>godot-mono --path Game tomb.tscn</c>. What the mouse and the keys do is in TombMain.Input.cs, the scripted run in TombMain.Script.cs.
/// </summary>
public partial class TombMain : Node3D
{
    /// <summary>The player's quick save. Scripted runs never touch it, see <see cref="ReadArguments"/>.</summary>
    private const string PlayerSave = "user://tomb.save", ScriptSave = "user://tomb-script.save";
    private string _savePath = PlayerSave;
    /// <summary>A place in the tomb, to open the building at.</summary>
    private static readonly Int3 InTheTomb = new(21, 1, 14);

    public static readonly Color[] PartyColors = { UiColours.Party[1], UiColours.Party[0] };

    private static readonly Outfit[] Clothes =
    {
        Outfits.Explorer with { Tool = null, Size = 0.92f, Girth = 0.84f, CoatColor = new(0.86f, 0.46f, 0.20f), Trousers = new(0.62f, 0.52f, 0.36f) },
        new()
        {
            Size = 1.12f, Girth = 1.28f, Skin = new(0.56f, 0.38f, 0.28f), Hair = HairStyle.Short, FaceHair = FaceHair.Beard, HairColor = new(0.16f, 0.11f, 0.09f),
            Hat = HatStyle.FlatCap, HatColor = new(0.86f, 0.80f, 0.66f), CoatColor = new(0.24f, 0.46f, 0.66f), CoatTrim = new(0.90f, 0.82f, 0.64f),
            Trousers = new(0.46f, 0.38f, 0.28f), Gloves = new(0.42f, 0.28f, 0.16f),
        },
    };

    private static readonly Look Afternoon = Look.Neutral with
    {
        Name = "tomb",
        BackgroundTop = new Color(0.90f, 0.70f, 0.48f), BackgroundBottom = new Color(0.74f, 0.54f, 0.36f),
        AmbientAbove = new Color(0.62f, 0.62f, 0.78f), AmbientBelow = new Color(0.60f, 0.44f, 0.32f), AmbientEnergy = 0.46f,
        Sun = new SunLook(Elevation: 34, Heading: 160, new Color(1.0f, 0.84f, 0.62f), Energy: 1.15f) { ShadowBlur = 1.3f },
        Contrast = 1.05f, Saturation = 1.05f,
        Weather = new WeatherLook(Count: 700, Size: 0.08f, new Color(1f, 0.94f, 0.80f, 0.30f), Velocity: new Vector3(0.35f, -0.05f, 0.15f), Sway: 0.6f) { Twinkle = 0.5f },
    };

    private static readonly OverlayStyle Danger = new TrapStyle().Danger with { Color = new Color(0.95f, 0.16f, 0.08f), Fill = 0.34f, LowFill = 0.34f, Line = 0.95f, LineWidth = 0.06f };

    private TombGame _game = null!;
    /// <summary>Everything that belongs to the game on show; starting again replaces it.</summary>
    private Node3D _stage = null!;
    private World _world = null!;
    private WorldView _view = null!;
    private EntityView _things = null!;
    private TrapView _traps = null!;
    private FogView _fog = null!;
    private Pointer _pointer = null!;
    private LookRig _look = null!;
    private IsoCamera _camera = null!;
    private CanvasLayer _layer = null!;
    private TombHud _hud = null!;
    private GroundMarker _cursor = null!, _goal = null!;
    private ChoiceMenu _menu = null!;
    private GameMenu _pause = null!;
    /// <summary>Something to read or choose covers the game, and it waits.</summary>
    private bool Covered => _hud.SheetShown || _pause.Open;
    private readonly List<AgentView> _people = new();
    private readonly HashSet<int> _selected = new();
    private bool _peopleStale, _highWalls;

    public override void _Ready()
    {
        Ui.Use(UiStyle.Tomb, this);
        _look = LookRig.AddTo(this, Afternoon);
        _camera = new IsoCamera { Name = "Camera", Yaw = 215, SizeGoal = 17 };
        AddChild(_camera);
        _cursor = GroundMarker.Create(Ui.Colours.Walk, new Vector2(0.9f, 0.9f), corner: 0.45f, fill: 0.25f, reach: 0.3f);
        AddChild(_cursor);
        _goal = GroundMarker.Create(Ui.Colours.Accent, new Vector2(0.8f, 0.8f), corner: 0.4f, fill: 0.15f, arrowHeight: 1.7f, reach: 0.3f);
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

    /// <summary>A new day, in place of the one on show.</summary>
    private void Begin()
    {
        _game = new TombGame();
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
        TombProps.Register(models);
        _things.Init(_world, _view, models, id => _people.FirstOrDefault(v => v.Agent.Id == id)?.Hand);

        _stage.AddChild(FlightView.Create(sim, _things));
        _traps = TrapView.Create(sim, _view, () => _game.Party.Select(w => w.Agent), new TrapStyle { Danger = Danger });
        _stage.AddChild(_traps);
        _fog = FogView.Create(sim, new FogStyle { Unseen = new Color(0.10f, 0.07f, 0.05f), Remembered = new Color(0.20f, 0.14f, 0.10f), RememberedCover = 0.38f });
        _stage.AddChild(_fog);
        _fog.FogOfWar = true;
        _fog.Range = 30;
        _traps.Shows = _fog.WasSeen;
        _things.Shows = e => !_traps.Conceals(e) && _fog.Shows(e);

        _pointer = new Pointer(_world, _view)
        {
            People = _people,
            Things = _things,
            Matters = e => !_traps.Conceals(e) && _fog.Shows(e) && (e.Def.Name == TombDefs.Plate || Offers(e).Count > 0),
        };

        _hud = TombHud.Create(_game);
        _hud.Selected = _selected.Contains;
        _hud.Picked += Select;
        _hud.DropAsked += (who, item) => Drop(_game.Party[who], item);
        _hud.Actions = Actions();
        // The sheet goes with the display, so not while its button is being pressed.
        _hud.Again += () => Callable.From(StartAgain).CallDeferred();
        _hud.LoadAsked += QuickLoad;
        _layer.AddChild(_hud);

        _game.Said += _hud.Say;
        sim.AgentsRestored += () => _peopleStale = true;
        _selected.Clear();
        _selected.Add(0);
        ShowPeople();
        _camera.Target = new Vector3(21, 1, 10);
    }

    /// <summary>One figure for each; done again after a load, which replaces the agents.</summary>
    private void ShowPeople()
    {
        _peopleStale = false;
        foreach (var view in _people) view.QueueFree();
        _people.Clear();
        foreach (var who in _game.Party)
        {
            var view = AgentView.Create(who.Agent, PartyColors[who.Index], _world, Clothes[who.Index]);
            _stage.AddChild(view);
            _people.Add(view);
            // A little light to go by; nothing in the rules asks for it.
            view.AddChild(new OmniLight3D { Position = new Vector3(0, 1.9f, 0.5f), OmniRange = 4.5f, LightEnergy = 0.7f, LightSpecular = 0, LightColor = new Color(1f, 0.82f, 0.56f) });
        }
    }

    private void StartAgain()
    {
        _endShown = false;
        Begin();
        _hud.ShowIntro();
    }

    // ---- saving ----

    private void QuickSave()
    {
        if (_game.Over) return;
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
        catch (Exception e) when (e is InvalidDataException or IOException) // all that Load throws for a bad file
        {
            _hud.Say("That save is damaged or from another version.");
            return;
        }
        _peopleStale = true;
        _hud.CloseSheet();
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
    }

    public override void _Process(double delta)
    {
        if (_peopleStale) ShowPeople();
        _selected.RemoveWhere(i => _game.Party[i].Down);
        if (_selected.Count == 0 && _game.Up.FirstOrDefault() is { } left) _selected.Add(left.Index);
        // The tomb is one building under one roof: it stands open all the time, with its near walls low.
        _look.Indoors = _view.OpenBuildingAround(InTheTomb, !_highWalls);
        if (Leader is { } leader) Follow(leader);
        foreach (var view in _people)
        {
            view.Visible = !view.Agent.TakenOut && !_view.IsHidden(view.Agent.Cell);
            view.Selected = _game.Of(view.Agent) is { } who && _selected.Contains(who.Index);
        }
        UpdateHover();
        PointAtGoal();
        if (_game.Over && !_hud.SheetShown && !_endShown)
        {
            _endShown = true;
            _hud.ShowEnd(canLoad: Godot.FileAccess.FileExists(_savePath));
        }
        if (!_game.Over) _endShown = false;
        RunAutomation();
    }

    private bool _endShown;

    /// <summary>A golden arrow over what the advice is about, as long as advice is shown.</summary>
    private void PointAtGoal()
    {
        _goal.Visible = false;
        if (!_hud.Advises || _game.Over || _game.Advice().Thing is not { } name) return;
        var outer = _world.Entities.Outermost(_game.Find(name));
        if (outer.Placement is not (EntityPlacement.Cells or EntityPlacement.Face) || !_fog.Shows(outer) || _things.NodeOf(outer.Id) is not { } node || !node.IsVisibleInTree()) return;
        _goal.Position = node.Position;
        _goal.ArrowHeight = outer.Def.BlocksMovement ? outer.Def.Size.Y + 0.7f : 1.0f;
        _goal.Visible = true;
    }

    /// <summary>The view goes along when the chosen one walks towards the edge of it.</summary>
    private void Follow(Explorer who)
    {
        if (_scriptLooks || !who.Agent.Moving) return;
        var at = _camera.UnprojectPosition(FeetOf(who.Agent));
        var screen = GetViewport().GetVisibleRect().Size;
        if (at.X < screen.X * 0.30f || at.X > screen.X * 0.70f || at.Y < screen.Y * 0.30f || at.Y > screen.Y * 0.70f)
            _camera.Target = _camera.Target.Lerp(FeetOf(who.Agent), 0.05f);
    }

    private static Vector3 FeetOf(Agent a) => new((float)a.X, (float)a.Y, (float)a.Z);
}
