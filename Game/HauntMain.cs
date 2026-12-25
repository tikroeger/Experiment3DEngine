using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using NoticeToQuit;
using Sim;

/// <summary>
/// "Notice to Quit": three people clear an old woman's house in one night, and she had a lodger. All rules live in
/// <see cref="HauntGame"/>; this scene shows it and passes on input. Started with <c>godot-mono --path Game haunt.tscn</c>.
/// What the mouse and the keys do is in HauntMain.Input.cs, the scripted run in HauntMain.Script.cs.
/// </summary>
public partial class HauntMain : Node3D
{
    /// <summary>The player's quick save. Scripted runs must never touch it, see <see cref="ReadArguments"/>.</summary>
    private const string PlayerSave = "user://haunt.save", ScriptSave = "user://haunt-script.save";
    private string _savePath = PlayerSave;
    private static readonly Int3 GroundFloor = new(13, 1, 7);

    private static readonly Look HouseLook = Look.Night with
    {
        Name = "haunt",
        AmbientEnergy = 0.42f, Saturation = 0.86f, Contrast = 1.12f, Weather = null,
        Sun = Look.Night.Sun with { Energy = 0.30f },
        Fog = new FogLook(new Color(0.04f, 0.05f, 0.08f), Strength: 0.7f, Near: 6, Far: 40),
    };

    private HauntGame _game = null!;
    /// <summary>Everything that belongs to the night on show; starting again replaces it.</summary>
    private Node3D _stage = null!;
    private World _world = null!;
    private WorldView _view = null!;
    private EntityView _things = null!;
    private TurnView _turns = null!;
    private FogView _dark = null!;
    private LookRig _look = null!;
    private IsoCamera _camera = null!;
    private CanvasLayer _layer = null!;
    private HauntHud _hud = null!;
    private GroundMarker _cursor = null!;
    private ChoiceMenu _menu = null!;
    private readonly List<AgentView> _people = new();
    private readonly HashSet<int> _selected = new();
    private double _endIn;
    private bool _peopleStale, _endShown, _highWalls;
    private Agent? _lastActive;
    private readonly Dictionary<(int Id, string Key), EntityValue> _lastSeen = new();

    public override void _Ready()
    {
        _look = LookRig.AddTo(this, HouseLook);
        _camera = new IsoCamera { Name = "Camera", Yaw = 215, SizeGoal = 17 };
        AddChild(_camera);
        _cursor = GroundMarker.Create(WalkHere, new Vector2(0.9f, 0.9f), corner: 0.45f, fill: 0.25f, reach: 0.3f);
        AddChild(_cursor);
        _layer = new CanvasLayer();
        AddChild(_layer);
        _menu = new ChoiceMenu();
        AddChild(_menu);
        _seed = SeedAsked();
        Begin();
        ReadArguments();
        if (!_scripted) _hud.ShowIntro();
    }

    private ulong? _seed;

    /// <summary>A new night, in place of the one on show.</summary>
    private void Begin()
    {
        _game = new HauntGame(new HauntOptions { Seed = _seed ?? (ulong)Random.Shared.Next(1, 10000) });
        _world = _game.World;
        _stage?.QueueFree();
        foreach (var child in _layer.GetChildren()) child.QueueFree();
        _stage = new Node3D { Name = "Stage" };
        AddChild(_stage);
        _lastSeen.Clear();

        _view = new WorldView { Name = "WorldView" };
        _stage.AddChild(_view);
        _view.Init(_world);

        _people.Clear();
        _things = new EntityView { Name = "Things" };
        _stage.AddChild(_things);
        var models = EntityModels.CreateDefault(Furnishing.Cosy);
        HauntProps.Register(models, LastSeen);
        _things.Init(_world, _view, models, id => _people.FirstOrDefault(v => v.Agent.Id == id) is { Visible: true } v ? v.Hand : null);

        _pointer = new Pointer(_world, _view)
        {
            People = _people,
            Things = _things,
            Matters = e => Offer(e) != null,
            PersonMargin = 0.12f,
        };

        var sim = _game.Sim;
        _turns = TurnView.Create(sim, _view);
        _stage.AddChild(_turns);
        // The plan of the house is known; what nobody sees now is as good as dark.
        var unseen = new Color(0.020f, 0.024f, 0.040f);
        _dark = FogView.Create(sim, new FogStyle { Unseen = unseen, UnseenCover = 0.66f, Remembered = unseen, RememberedCover = 0.66f, DarkCover = 0.62f, Dark = new Color(0.012f, 0.016f, 0.036f) });
        _stage.AddChild(_dark);
        _dark.FogOfWar = true;
        _dark.Darkness = true;

        // His room is not to be seen coming, so it stays covered until one of the three has seen that it is there.
        var lodging = _world.Zones["lodging"].Boxes[0];
        Vector3 low = new(lodging.Min.X, lodging.Min.Y - 0.1f, lodging.Min.Z - 0.2f), high = new(lodging.Max.X + 1.2f, lodging.Max.Y + 0.6f, lodging.Max.Z + 1.2f);
        _curtain = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = high - low, Material = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.004f, 0.005f, 0.012f) } },
            Position = (low + high) / 2, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false,
        };
        IsoCamera.IgnoreHeight(_curtain);
        _stage.AddChild(_curtain);
        _things.Shows = e => !HidesRoom || e.Placement == EntityPlacement.Held || !lodging.Contains(e.Cell) && e != _game.Find("fourth_door");

        _hud = HauntHud.Create(_game);
        _hud.Mouse = () => _mouse;
        _hud.Selected = _selected.Contains;
        _hud.Picked += Select;
        _layer.AddChild(_hud);
        var strip = TurnHud.Create(_turns);
        strip.ColorOf = a => _game.IsVisitor(a) ? HauntProps.Colors[HauntProps.IndexOf(_game, a)] : new Color(0.70f, 0.80f, 0.84f);
        strip.Conceals = a => !_game.IsVisitor(a);
        _layer.AddChild(strip);
        _layer.MoveChild(strip, 0);

        _game.Said += _hud.Say;
        _game.PaperFound += _hud.ShowPaper;
        _game.LookAt += Glance;
        sim.AgentsRestored += () =>
        {
            _peopleStale = true;
            _lastSeen.Clear();
        };

        _selected.Clear();
        _selected.Add(0);
        _endShown = false;
        _lastActive = null;
        ShowPeople();
        _camera.Target = new Vector3(12, 1, 7);
    }

    /// <summary>What a value of a thing was when one of the three last saw it: what changes behind their backs must not be seen to change.</summary>
    private EntityValue LastSeen(Entity e, string key)
    {
        if (!_lastSeen.TryGetValue((e.Id, key), out var value) || _game.Seen(e)) _lastSeen[(e.Id, key)] = value = e.Get(key);
        return value;
    }

    /// <summary>One figure for every agent there is; done again after a load, which replaces the agents, and when somebody comes or goes.</summary>
    private void ShowPeople()
    {
        _peopleStale = false;
        foreach (var view in _people) view.QueueFree();
        _people.Clear();
        foreach (var agent in _game.Sim.Agents)
        {
            var view = AgentView.Create(agent, Colors.White, _world, HauntProps.OutfitOf(_game, agent));
            _stage.AddChild(view);
            _people.Add(view);
            view.Visible = _game.IsVisitor(agent);
        }
        _faded = 0;
    }

    private MeshInstance3D _curtain = null!;
    private bool HidesRoom => _game.Sim.Rooms.Current("passage") == "let" && !_game.Story.State.Flag("door_known");

    // ---- what the shared view does not show yet ----

    private float _faded;
    private bool _himShown;

    /// <summary>Him: there while somebody sees him in the glass, and gone slowly.</summary>
    private void ShowLodger(float dt)
    {
        if (_people.FirstOrDefault(v => !_game.IsVisitor(v.Agent)) is not { } view) return;
        _faded = Mathf.MoveToward(_faded, _game.SeesLodger ? 1 : 0, dt / (_game.SeesLodger ? 0.35f : 1.2f));
        view.Visible = _faded > 0;
        if (view.Visible) Fade(view, 1 - 0.72f * _faded);
        if (_faded >= 1 && _shots != null && !_himShown)
        {
            _himShown = true;
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(_shots, "haunt-him.png"));
        }
    }

    private static void Fade(Node node, float transparency)
    {
        if (node is GeometryInstance3D shape)
        {
            shape.Transparency = transparency;
            shape.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }
        foreach (var child in node.GetChildren()) Fade(child, transparency);
    }

    /// <summary>Lamps that flicker and go out, and the fire: the light of the models follows the plays of light.</summary>
    private void ShowLight()
    {
        double beat = Time.GetTicksMsec() / 1000.0;
        foreach (var e in _world.Entities.All)
        {
            if (e.Def.LightRadius == 0 || _things.NodeOf(e.Id) is not { } node || Lamp(node) is not { } light) continue;
            bool fire = e.Def.Name == HauntDefs.Hearth, oil = e.Def.Name == HauntDefs.OilLamp;
            float full = fire ? HauntProps.FireEnergy : oil ? HauntProps.OilEnergy : EntityProps.LampEnergy * 1.5f;
            float share = e.Def.Name == "lamp" && !e.IsOn ? 0 : _game.Sim.LightPlays.ShareOf(e) / 256f;
            if (fire) share *= 0.88f + 0.12f * (float)(Math.Sin(beat * 9.1) * Math.Sin(beat * 5.3 + 1) + 0.4 * Math.Sin(beat * 17.7));
            light.Visible = share > 0.01f && !(HidesRoom && _curtain.Visible && e.Get(HauntKeys.Name).AsText == "lodger_lamp");
            light.LightEnergy = full * share;
            if (node.FindChild("Lit", owned: false) is Node3D lit) lit.Visible = share > 0.25f;
        }
    }

    private static OmniLight3D? Lamp(Node node)
    {
        foreach (var child in node.GetChildren())
            if (child as OmniLight3D is { } light || (light = Lamp(child)!) != null) return light;
        return null;
    }

    // ---- looking where it matters ----

    private double _glanceLeft;
    private Vector3 _glanceAt;

    private void Glance(Entity thing)
    {
        if (_bot != null) return;
        _glanceAt = new Vector3(thing.Cell.X + 0.5f, thing.Cell.Y, thing.Cell.Z + 0.5f);
        _glanceLeft = 2.6;
        _camera.CenterOn(_glanceAt);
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
            _hud.Say(null, "The game could not be saved.");
            return;
        }
        file.StoreBuffer(memory.ToArray());
        _hud.Say(null, "Saved. F9 goes back to here.");
    }

    private void QuickLoad()
    {
        if (!Godot.FileAccess.FileExists(_savePath))
        {
            _hud.Say(null, "There is no quick save yet (F5).");
            return;
        }
        try
        {
            using var memory = new MemoryStream(Godot.FileAccess.GetFileAsBytes(_savePath));
            _game.Load(memory);
        }
        catch (Exception e) when (e is InvalidDataException or IOException) // all that Load throws for a bad file
        {
            _hud.Say(null, "That save is damaged or from another version.");
            return;
        }
        _hud.CloseSheet();
        _endShown = false;
        _lastActive = null;
        _hud.Say(null, "Loaded.");
    }

    // ---- per frame ----

    public override void _PhysicsProcess(double delta)
    {
        if (_hud.SheetShown) return;
        for (int i = 0; i < _speed && !_game.Over && !_hud.SheetShown; i++)
        {
            _bot?.Act(_game);
            _game.Step();
        }
        var sim = _game.Sim;
        if (_bot == null && sim.ActiveAgent is { } active && _game.IsVisitor(active) && !sim.ActionInProgress && active.ActionPoints <= 0) sim.EndTurn();
    }

    public override void _Process(double delta)
    {
        if (_peopleStale || _people.Count != _game.Sim.Agents.Count) ShowPeople();
        FollowTurn();
        if (_glanceLeft > 0 && (_glanceLeft -= delta) <= 0 && _camera.Target == _glanceAt && Leader is { } leader) _camera.CenterOn(FeetOf(leader));

        _look.Indoors = _view.OpenBuildingAround(GroundFloor, !_highWalls);
        foreach (var view in _people)
            if (_game.IsVisitor(view.Agent)) view.Selected = _selected.Contains(HauntProps.IndexOf(_game, view.Agent));
        _curtain.Visible = HidesRoom;
        ShowLodger((float)delta);
        ShowLight();
        UpdateHover();
        _hud.KeyLine = Turns
            ? "TURN BY TURN\nEnter: end turn   T: back to real time\nH: help"
            : "1 2 3  choose, 4 all   X: put down   N: notebook\nT: turn by turn   Space: go to\nF5 save   F9 load   H: help";
        // A moment to see it before one reads it: he goes, and every lamp is lit.
        if (!_game.Over) _endIn = 5;
        else if (!_endShown && (_endIn -= delta) < 0)
        {
            _endShown = true;
            _hud.ShowEnd();
        }
        RunAutomation();
    }

    /// <summary>In turn mode whoever's turn it is is the one chosen, and in view.</summary>
    private void FollowTurn()
    {
        var active = _game.Sim.ActiveAgent;
        if (active == _lastActive) return;
        _lastActive = active;
        if (!_game.IsVisitor(active)) return;
        _selected.Clear();
        _selected.Add(HauntProps.IndexOf(_game, active!));
        var at = _camera.UnprojectPosition(FeetOf(active!));
        var screen = GetViewport().GetVisibleRect().Size;
        if (at.X < screen.X * 0.2f || at.X > screen.X * 0.8f || at.Y < screen.Y * 0.2f || at.Y > screen.Y * 0.75f) _camera.CenterOn(FeetOf(active!));
    }

    private static Vector3 FeetOf(Agent a) => new((float)a.X, (float)a.Y, (float)a.Z);
}
