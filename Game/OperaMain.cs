using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Opera;
using Sim;

/// <summary>
/// Full House: a haunted opera, in which It can only act where nobody is looking. All rules live in <see cref="OperaGame"/>; this scene
/// shows the house and passes on input. Started with <c>godot-mono --path Game opera.tscn</c>. The mouse and the keys are in
/// OperaMain.Input.cs, the runs without a hand on the mouse in OperaMain.Script.cs, the measuring in OperaMain.Measure.cs.
/// </summary>
public partial class OperaMain : Node3D
{
    /// <summary>The player's quick save. Scripted runs never touch it, see <see cref="ReadArguments"/>.</summary>
    private const string PlayerSave = "user://opera.save", ScriptSave = "user://opera-script.save";
    private string _savePath = PlayerSave;

    private static readonly Look HouseLook = Look.Night with
    {
        Name = "opera", BackgroundTop = new Color(0.10f, 0.07f, 0.13f), BackgroundBottom = new Color(0.05f, 0.04f, 0.08f),
        AmbientAbove = new Color(0.62f, 0.54f, 0.60f), AmbientBelow = new Color(0.36f, 0.28f, 0.30f),
        AmbientEnergy = 1.5f, Saturation = 1.08f, Contrast = 1.04f, Weather = null, Fog = null,
    };

    private OperaGame _game = null!;
    /// <summary>Everything that belongs to the game on show; starting again replaces it.</summary>
    private Node3D _stage = null!;
    private World _world = null!;
    private WorldView _view = null!;
    private EntityView _things = null!;
    private FogView _fog = null!;
    private LookRig _look = null!;
    private IsoCamera _camera = null!;
    private CanvasLayer _layer = null!;
    private OperaHud _hud = null!;
    private GameMenu _menu = null!;
    private OperaMarks _marks = null!;
    private CellOverlay _unseen = null!, _dim = null!, _adds = null!, _spot = null!;
    private GroundMarker _cursor = null!;
    /// <summary>The three metres of floor before the wall on which a mirror would hang.</summary>
    private GroundMarker _mirrorFoot = null!;
    private LiveSight _sight = null!;
    private readonly List<AgentView> _people = new();
    private Node3D _shade = null!;
    private double _shadeLeft;
    private Node3D _chandelier = null!;
    private bool _peopleStale, _endShown, _paused;
    /// <summary>The act of which the forecast is shown in the morning, 0 to 2.</summary>
    private int _act;
    private bool _showSight = true;

    // For the signs over the house.
    public int Act => _act;
    public int? Chosen => _chosen;
    public Tool ToolInHand => _tool;
    public Why? LastWhy => _why;
    public string LastWhyTitle => _whyTitle;
    /// <summary>It was only a lamp: the lines are enough.</summary>
    public bool LastWhyIsSmall => _whySmall;
    /// <summary>How many see a cell right now; up to a tenth of a second old.</summary>
    public int EyesOn(Int3 cell) => _sight.CountAt(cell);

    private ulong? _seed;

    public override void _Ready()
    {
        Ui.Use(UiStyle.Opera, this);
        _look = LookRig.AddTo(this, HouseLook);
        _camera = new IsoCamera { Name = "Camera", Yaw = 0, Pitch = 56, SizeGoal = View, Target = Middle };
        AddChild(_camera);
        _cursor = GroundMarker.Create(Ui.Colours.Good, new Vector2(0.9f, 0.9f), corner: 0.45f, fill: 0.25f, reach: 0.3f);
        AddChild(_cursor);
        _mirrorFoot = GroundMarker.Create(Ui.Colours.Good, new Vector2(2.9f, 0.9f), corner: 0.2f, fill: 0.35f, reach: 0.3f);
        AddChild(_mirrorFoot);
        _layer = new CanvasLayer();
        AddChild(_layer);
        var above = new CanvasLayer { Layer = 2 };
        AddChild(above);
        above.AddChild(_menu = new GameMenu { Save = QuickSave, Load = QuickLoad, Help = () => _hud.ShowHelp(), Restart = StartAgain });
        _seed = SeedAsked();
        Begin();
        ReadArguments();
        if (!_scripted) _hud.ShowIntro();
    }

    private const float View = 30.5f;
    private static readonly Vector3 Middle = new(16, 1, 14.3f);

    private void StartAgain()
    {
        Begin();
        if (!_scripted) _hud.ShowIntro();
    }

    /// <summary>A new season, in place of the one on show.</summary>
    private void Begin()
    {
        _game = new OperaGame(new OperaOptions { Seed = _seed ?? (ulong)Random.Shared.Next(1, 100000) });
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
        OperaModels.Register(models);
        _things.Init(_world, _view, models);
        _pointer = new Pointer(_world, _view) { People = _people, Things = _things, PersonMargin = 0.12f };

        _fog = FogView.Create(_game.Sim, new FogStyle { DarkCover = 0.50f, Dark = new Color(0.03f, 0.03f, 0.10f), LightCurve = 0.8f });
        _stage.AddChild(_fog);
        _fog.Darkness = true;
        _fog.FogOfWar = false;

        CellOverlay Overlay(OverlayStyle style)
        {
            var overlay = CellOverlay.Create(_world, _view, style);
            _stage.AddChild(overlay);
            return overlay;
        }
        _unseen = Overlay(new(new Color(0.05f, 0.05f, 0.20f)) { Fill = 0.62f, LineColor = new Color(0.36f, 0.40f, 0.95f), Line = 0.8f, CellHint = 0.25f, FadeSeconds = 0.4f });
        _dim = Overlay(new(new Color(0.42f, 0.18f, 0.62f)) { Fill = 0.34f, Line = 0.5f, CellHint = 0, Layer = 1, FadeSeconds = 0.4f });
        _adds = Overlay(new(new Color(1f, 0.86f, 0.42f)) { Fill = 0.45f, Line = 1, CellHint = 0.3f, Layer = 3, FadeSeconds = 0.08f });
        _spot = Overlay(new(new Color(0.96f, 1f, 0.86f)) { Fill = 0.40f, Line = 1, CellHint = 0, Layer = 4 });

        _sight = new LiveSight(_game);
        _marks = new OperaMarks { Name = "Marks", Main = this, Game = _game, Camera = _camera, MouseFilter = Control.MouseFilterEnum.Ignore };
        _marks.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _layer.AddChild(_marks);
        _hud = OperaHud.Create(_game);
        ConnectHud();
        _layer.AddChild(_hud);
        _game.News += Hear;
        _game.Sim.AgentsRestored += () => _peopleStale = true;

        Furnish();
        _ghost = new Node3D { Name = "Ghost" };
        _stage.AddChild(_ghost);
        IsoCamera.IgnoreHeight(_ghost);
        (_tool, _chosen, _pointing, _endShown, _paused, _act) = (Tool.None, null, false, false, false, 0);
        (_ghostOf, _shownForecast, _why, _held) = (null, (-1, -1), null, null);
        ShowPeople();
    }

    private Node3D? _finery;

    /// <summary>
    /// What stands about for the eye only: the curtain, the drum, the violin, and the chandelier over the hall. Made once and kept for
    /// every season after it: to put these models together takes most of a second.
    /// </summary>
    private void Furnish()
    {
        if (_finery == null)
        {
            _finery = new Node3D { Name = "Finery" };
            AddChild(_finery);
            MakeFinery(_finery);
        }
        (_chandelier.Position, _chandelier.Rotation) = (new Vector3(16, 8.2f, 19.5f), Vector3.Zero); // it may have come down
        _shade.Visible = false;
    }

    private void MakeFinery(Node3D into)
    {
        var curtain = OperaProps.Curtain(14.2f, 3.0f);
        curtain.GetNode<Node3D>("Top").Visible = false; // it would hide the stage
        foreach (string half in new[] { "Left", "Right" }) OperaProps.DrawCurtain(curtain.GetNode<Node3D>(half), 1);
        curtain.Position = new Vector3(16, 1, 13.0f);
        into.AddChild(curtain);
        void Stand(Node3D what, float x, float z, float turn, float size = 1)
        {
            what.Position = new Vector3(x, 1, z);
            what.RotationDegrees = new Vector3(0, turn, 0);
            what.Scale = Vector3.One * size;
            into.AddChild(what);
            IsoCamera.IgnoreHeight(what);
        }
        Stand(OperaProps.Kettledrum(), 18.7f, 13.5f, 0, 0.9f);
        Stand(OperaProps.Violin(), 13.6f, 13.5f, 180);
        Stand(OperaProps.Candelabra(), 26.5f, 24.0f, 0, 0.9f);
        Stand(OperaProps.Candelabra(), 5.5f, 24.0f, 0, 0.9f);
        _chandelier = OperaProps.Chandelier();
        _chandelier.Scale = Vector3.One * 0.85f;
        IsoCamera.IgnoreHeight(_chandelier);
        into.AddChild(_chandelier);
        _shade = OperaModels.Shade();
        into.AddChild(_shade);
    }

    // ---- what happens ----

    /// <summary>The last deed, and whose view was missing.</summary>
    private Why? _why;
    private double _whyLeft;
    private string _whyTitle = "";
    private bool _whySmall;
    /// <summary>Things a player is told the first time they happen, with the time standing still.</summary>
    private readonly HashSet<string> _told = new();

    private void Hear(OperaNews n)
    {
        _hud.Say(n);
        switch (n.Kind)
        {
            case NewsKind.Deed when n.Why != null:
                bool small = n.Text.StartsWith("A lamp", StringComparison.Ordinal);
                if (small && _why != null && !_whySmall) break; // what matters more stays
                (_why, _whyLeft, _whyTitle, _whySmall) = (n.Why, small ? 3 : 8, n.Text, small);
                if (small) break;
                _hud.Unseen.Add($"{n.Text} {n.Why.Text}");
                Teach("deed");
                break;
            case NewsKind.Sign: Teach("sign"); break;
            case NewsKind.Cue: Teach("cue"); break;
            case NewsKind.Looms: Teach("looms"); break;
            case NewsKind.Glimpse when n.Cell is { } cell:
                _shade.Position = new Vector3(cell.X + 0.5f, 1, cell.Z + 0.5f);
                _shadeLeft = 2.5;
                break;
        }
    }

    /// <summary>What is held up before the player goes on, by its key; null for nothing.</summary>
    private string? _held;

    private void Teach(string what)
    {
        if (_game.EveningIndex > 1 || !_told.Add(what) || !_teaches) return;
        _held = what;
        _hud.Teach(what);
    }

    private bool _teaches = true;

    // ---- people ----

    /// <summary>One figure for every agent there is; done again when one comes or goes, and after a load, which replaces them.</summary>
    private void ShowPeople()
    {
        _peopleStale = false;
        var here = _game.Sim.Agents.ToHashSet();
        foreach (var gone in _people.Where(v => !here.Contains(v.Agent)).ToList())
        {
            gone.QueueFree();
            _people.Remove(gone);
        }
        var shown = _people.Select(v => v.Agent).ToHashSet();
        foreach (var agent in _game.Sim.Agents)
        {
            if (agent.Name == "It" || shown.Contains(agent)) continue;
            var (color, outfit) = OperaModels.Look(_game, agent);
            var view = AgentView.Create(agent, color, _world, outfit);
            _stage.AddChild(view);
            _people.Add(view);
        }
        _agents = _game.Sim.Agents.Count;
    }

    private int _agents;

    /// <summary>The engine's figures cannot sit: whoever has a seat is let down into it, so that the legs are gone and the head is where it should be.</summary>
    private void SeatPeople()
    {
        foreach (var view in _people)
        {
            view.Visible = !view.Agent.TakenOut && !view.Agent.Gone;
            view.Selected = _chosen is { } h && _game.Hands[h].AgentId == view.Agent.Id;
        }
        foreach (var g in _game.Guests)
        {
            if (!g.Seated) continue;
            if (ViewOf(g.AgentId)?.GetChildOrNull<Node3D>(0) is not { } figure) continue;
            float goal = g.Leaving ? 0 : -0.46f;
            if (figure.Position.Y != goal) figure.Position = figure.Position with { Y = Mathf.MoveToward(figure.Position.Y, goal, 0.05f) };
        }
    }

    private readonly Dictionary<int, AgentView> _byId = new();
    private AgentView? ViewOf(int agentId)
    {
        if (_byId.Count != _people.Count || _byId.Count > 0 && !IsInstanceValid(_byId.First().Value))
        {
            _byId.Clear();
            foreach (var v in _people) _byId[v.Agent.Id] = v;
        }
        return _byId.GetValueOrDefault(agentId);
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
            Timed("own: load", () => _game.Load(memory));
        }
        catch (Exception e) when (e is InvalidDataException or IOException) // all that Load throws for a bad file
        {
            _hud.Say("That save is damaged or from another version.");
            return;
        }
        _hud.CloseSheet();
        _hud.Teach(null);
        _hud.Unseen.Clear();
        _sight.Clear();
        _byId.Clear();
        (_tool, _chosen, _pointing, _endShown, _why, _held, _shownForecast) = (Tool.None, null, false, false, null, null, (-1, -1));
        if (_game.Phase == Phase.Bill) _hud.ShowBill();
        _hud.Say("Loaded.");
    }

    // ---- per frame ----

    /// <summary>Nothing moves while something is to be read or chosen.</summary>
    private bool Reading => _hud.SheetShown || _menu.Open;

    public override void _PhysicsProcess(double delta)
    {
        if (Reading || _paused || _held != null || _game.Phase != Phase.Show) return;
        for (int i = 0; i < _speed && _game.Phase == Phase.Show && _held == null; i++)
        {
            _bot?.Act(_game);
            Timed("the rules, a step", _game.Step);
        }
        if (_game.Phase == Phase.Bill) Timed("own: the bill", _hud.ShowBill);
    }

    public override void _Process(double delta)
    {
        if (_peopleStale || _agents != _game.Sim.Agents.Count) Timed("own: people come", ShowPeople);
        Timed("own: people", SeatPeople);
        CutOpen();
        Timed("own: hover", UpdateHover);
        Timed("own: overlays", () => ShowOverlays(delta));
        Tremble();
        if (_whyLeft > 0 && _held == null && !_paused && !Reading) _whyLeft -= delta;
        if (_whyLeft <= 0) _why = null;
        _shade.Visible = (_shadeLeft -= delta) > 0;
        _marks.QueueRedraw();
        _hud.State = new(_act, _chosen, _paused, _held, Reading);
        if (_game.Over && !_endShown)
        {
            _endShown = true;
            ShowEnd();
        }
        RunAutomation(delta);
    }

    private void ShowEnd() => _hud.ShowEnd(canLoad: Godot.FileAccess.FileExists(_savePath));

    private static readonly Footprint House = Footprint.Box(2, 2, 29, 26);
    private ViewSide _side = ViewSide.Any;

    /// <summary>The walls are always down: what matters is what lies behind them.</summary>
    private void CutOpen()
    {
        var back = _camera.GlobalBasis.Z;
        _side = _side.Follow(back.X, back.Z);
        var cut = new Cutaway(4, 1, House, _side);
        _view.SetCut(cut);
        _look.Indoors = cut.Walls;
        _chandelier.Visible = _game.Phase == Phase.Show;
    }

    private (int Version, int Act) _shownForecast = (-1, -1);
    private int _sightIn, _shownSight = -1;

    /// <summary>In the morning what nobody will see in the act chosen; in the evening what nobody sees at this moment.</summary>
    private void ShowOverlays(double delta)
    {
        float beat = 0.5f + 0.5f * Mathf.Sin(Time.GetTicksMsec() / 700f);
        _unseen.Strength = _game.Phase == Phase.Building ? 0.78f + 0.22f * beat : 0.80f;
        if (_game.Phase == Phase.Building)
        {
            var forecast = _game.Forecast;
            if (_shownForecast == (forecast.Version, _act)) return;
            _shownForecast = (forecast.Version, _act);
            _shownSight = -1;
            var dark = new List<Int3>();
            var none = new List<Int3>();
            for (int i = 0; i < OperaGame.FloorCells; i++)
            {
                var cell = OperaGame.FloorCell(i);
                if (!_game.IsInside(cell) || forecast.CountAt(_act, cell) > 0) continue;
                (forecast.DarkAt(_act, cell) > 0 ? dark : none).Add(cell);
            }
            _unseen.Show(none);
            _dim.Show(dark);
            _spot.Clear();
            return;
        }
        _adds.Clear();
        _shownForecast = (-1, -1);
        if (_game.Phase != Phase.Show || !_showSight)
        {
            if (_game.Phase == Phase.Show) _sight.Update(2, --_sightIn % 6 == 0); // the eyes over the things go by it as well
            if (_shownSight == -2) return;
            _shownSight = -2;
            foreach (var overlay in new[] { _unseen, _dim, _spot }) overlay.Clear();
            return;
        }
        _dim.Clear();
        bool count = --_sightIn <= 0;
        if (count) _sightIn = 6;
        _sight.Update(2, count);
        if (_game.LimeAt is { } lime) _spot.Show(Around(lime));
        else _spot.Clear();
        if (_shownSight == _sight.Version) return;
        _shownSight = _sight.Version;
        _unseen.Show(Enumerable.Range(0, OperaGame.FloorCells).Select(OperaGame.FloorCell).Where(c => _game.IsInside(c) && _sight.CountAt(c) == 0));
    }

    private IEnumerable<Int3> Around(Int3 c)
    {
        for (int z = -1; z <= 1; z++)
            for (int x = -1; x <= 1; x++)
                if (_game.IsInside(c + new Int3(x, 0, z))) yield return c + new Int3(x, 0, z);
    }

    /// <summary>What It is at trembles, and the lamp it is putting out flickers; when the chandelier is about to come down it swings.</summary>
    private void Tremble()
    {
        float t = Time.GetTicksMsec() / 1000f;
        _trembled.RemoveWhere(id =>
        {
            if (_things.NodeOf(id)?.GetChildOrNull<Node3D>(0) is { } still)
            {
                still.Position = Vector3.Zero;
                if (still.GetNodeOrNull<Node3D>("Lit") is { } lit) lit.Visible = _world.Entities.Get(id) is { IsOn: true };
            }
            return true;
        });
        foreach (string key in _game.Signs)
            if (_game.ThingOf(key) is { } thing && _things.NodeOf(thing.Id)?.GetChildOrNull<Node3D>(0) is { } body)
            {
                body.Position = new Vector3(Mathf.Sin(t * 47) * 0.035f, Mathf.Abs(Mathf.Sin(t * 31)) * 0.03f, Mathf.Cos(t * 41) * 0.035f);
                _trembled.Add(thing.Id);
            }
        foreach (var lamp in _game.SignLamps)
            if (_things.NodeOf(lamp.Id)?.GetChildOrNull<Node3D>(0) is { } body)
            {
                body.Position = new Vector3(Mathf.Sin(t * 60) * 0.02f, 0, 0);
                if (body.GetNodeOrNull<Node3D>("Lit") is { } lit) lit.Visible = Mathf.Sin(t * 23) + Mathf.Sin(t * 37) > -0.3f;
                _trembled.Add(lamp.Id);
            }
        bool swings = _game.Looming != null && _game.Purpose.Key == "chandelier";
        _chandelier.Rotation = swings ? new Vector3(Mathf.Sin(t * 2.6f) * 0.14f, 0, Mathf.Sin(t * 3.1f) * 0.22f) : Vector3.Zero;
        if (_game.Ending == Ending.Chandelier) _chandelier.Position = _chandelier.Position.MoveToward(new Vector3(16, 1.9f, 18), 0.25f);
    }

    private readonly HashSet<int> _trembled = new();

    private static Vector3 FeetOf(Int3 cell) => new(cell.X + 0.5f, 1, cell.Z + 0.5f);
}
