using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Sim;

/// <summary>
/// Hoists to try out and look at: two baskets over a wheel in which people are the weight, and a coal hoist on a shaft with and without a counterweight.
/// A tool, not a game. <c>godot-mono --path Game hoists.tscn</c>. The yard is in <see cref="HoistsSite"/>, the scripted run in HoistsMain.Script.cs.
/// </summary>
public partial class HoistsMain : Node3D
{
    private const string PlayerSave = "user://hoists.save", ScriptSave = "user://hoists-script.save";
    private static readonly Color[] Coats = { new(0.84f, 0.56f, 0.18f), new(0.24f, 0.42f, 0.66f), new(0.62f, 0.26f, 0.32f) };
    private string _savePath = PlayerSave;

    private HoistsSite _site = null!;
    private Simulation _sim = null!;
    /// <summary>Everything that belongs to the yard on show; a load replaces it.</summary>
    private Node3D _stage = null!;
    private WorldView _view = null!;
    private PipeView _pipes = null!;
    private Pointer _pointer = null!;
    private EntityView _things = null!;
    private IsoCamera _camera = null!;
    private GroundMarker _spot = null!;
    private CanvasLayer _layer = null!;
    private TagLayer _tags = null!;
    private RichTextLabel _text = null!;
    private Node3D _flywheel = null!;
    private readonly List<AgentView> _people = new();
    private readonly HashSet<string> _chosen = new() { "Ada" };
    private Vector2 _mouse;
    private bool _paused;
    /// <summary>`--iron`: in the dark iron of the steam plant.</summary>
    private bool _iron;
    private int _speed = 1;
    private string _said = "";
    private double _saidFor;

    private static string ReadLevel() => File.ReadAllText(Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "Levels", HoistsSite.LevelName));

    public override void _Ready()
    {
        Ui.Use(UiStyle.Plant, this);
        _iron = OS.GetCmdlineUserArgs().Contains("--iron");
        LookRig.AddTo(this, _iron ? SteamHall.At(13) : Look.Neutral);
        _camera = new IsoCamera { Name = "Camera", Yaw = 235, SizeGoal = 18, Target = new Vector3(8.3f, 4, 8.2f) };
        AddChild(_camera);
        _spot = GroundMarker.Create(Ui.Colours.Walk, new Vector2(0.9f, 0.9f), corner: 0.45f, fill: 0.25f, reach: 0.3f);
        AddChild(_spot);
        _layer = new CanvasLayer();
        AddChild(_layer);
        _tags = new TagLayer();
        _layer.AddChild(_tags);
        var (box, text) = Ui.TextBox(430);
        (box.Position, _text) = (new Vector2(16, 16), text);
        _layer.AddChild(box);
        Begin(NewSite());
        ReadArguments();
    }

    private HoistsSite NewSite() => _iron ? HoistsSite.New(ReadLevel(), SteamHall.AddMaterials, "stokehold", "yard_brick", "hall_boards") : HoistsSite.New(ReadLevel());

    private void Begin(HoistsSite site)
    {
        (_site, _sim) = (site, site.Sim);
        _stage?.QueueFree();
        _stage = new Node3D { Name = "Stage" };
        AddChild(_stage);
        _view = new WorldView { Name = "WorldView" };
        _stage.AddChild(_view);
        _view.Init(site.World);

        _people.Clear();
        _things = new EntityView { Name = "Things" };
        _stage.AddChild(_things);
        var models = EntityModels.CreateDefault(Furnishing.Boiler);
        models.Register(HoistsSite.Tub, new(_ => TubModel()));
        models.Register(HoistsSite.Lever, _iron ? SteamProps.BrakeLever() : TrapProps.Lever());
        _things.Init(site.World, _view, models, id => _people.FirstOrDefault(v => v.Agent.Id == id)?.Hand);

        // These two lines show all there is of hoists.
        var movers = MoverView.Create(_sim, _view, _things);
        _stage.AddChild(movers);
        _stage.AddChild(HoistView.Create(_sim, _view, _iron ? SteamProps.Hoists : null));

        var puffs = SoftPuffs.Create(60);
        _stage.AddChild(puffs);
        _pipes = PipeView.Create(_sim, _view, puffs, _iron ? SteamProps.Pipes : null);
        _stage.AddChild(_pipes);
        var at = site.Motor.Cell;
        _flywheel = EngineModel(new Vector3(at.X + 0.5f, at.Y, at.Z + 0.5f));

        foreach (var agent in _sim.Agents)
        {
            var coat = Coats[agent.Id % Coats.Length];
            var view = AgentView.Create(agent, coat, site.World, Outfits.Plain(coat) with { Hat = HatStyle.FlatCap, HatColor = coat.Darkened(0.45f), Trousers = new(0.30f, 0.32f, 0.38f) });
            view.Carrier = movers.Under;
            _stage.AddChild(view);
            _people.Add(view);
        }
        _pointer = new Pointer(site.World, _view) { People = _people, Things = _things, Matters = e => e.Def.Name == HoistsSite.Lever };
        _sim.Movers.TripFailed += (agent, _, why) => Say($"{agent.Name} cannot go on: {why}");
    }

    private static Node3D TubModel()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(new Color(0.30f, 0.33f, 0.37f), 0.6f);
        b.Add(ModelKit.Box(iron, new(0.80f, 0.55f, 0.80f), 0.06f), new(0, 0.42f, 0));
        b.Add(ModelKit.Box(b.Paint(new Color(0.045f, 0.045f, 0.05f), 0.9f), new(0.70f, 0.16f, 0.70f), 0.08f, 0.07f, 0.6f), new(0, 0.72f, 0));
        // Lumps that catch the light, and a bright rim: else it is a black hole.
        var rng = new Random(5);
        var coals = new[] { b.Paint(new Color(0.13f, 0.13f, 0.145f), 0.25f), b.Paint(new Color(0.21f, 0.21f, 0.23f), 0.3f), b.Paint(new Color(0.08f, 0.08f, 0.09f), 0.3f) };
        for (int i = 0; i < 30; i++)
        {
            float x = (float)rng.NextDouble() * 0.60f - 0.30f, z = (float)rng.NextDouble() * 0.60f - 0.30f, size = 0.11f + 0.08f * (float)rng.NextDouble();
            b.Add(ModelKit.Box(coals[i % 3], new Vector3(1, 0.8f, 0.9f) * size, size * 0.2f), new(x, 0.80f + 0.12f * (1 - (x * x + z * z) / 0.18f), z), new(i * 37 % 60, i * 71 % 90, i * 53 % 60));
        }
        var rim = b.Paint(new Color(0.46f, 0.49f, 0.53f), 0.4f);
        foreach (int s in new[] { -1, 1 })
        {
            b.Add(ModelKit.Box(rim, new(0.86f, 0.05f, 0.06f), 0.01f), new(0, 0.69f, s * 0.40f));
            b.Add(ModelKit.Box(rim, new(0.06f, 0.05f, 0.86f), 0.01f), new(s * 0.40f, 0.69f, 0));
        }
        foreach (float x in new[] { -0.28f, 0.28f })
        foreach (float z in new[] { -0.36f, 0.36f }) b.Add(ModelKit.Disc(iron, 0.14f, 0.06f), new(x, 0.14f, z), new(90, 0, 0));
        return b.Build("Tub");
    }

    /// <summary>A bed with a flywheel on the end of the shaft, which stands for whatever a game turns it with.</summary>
    private Node3D EngineModel(Vector3 at)
    {
        var bed = new ModelBuilder();
        bed.Add(ModelKit.Box(bed.Paint(new Color(0.18f, 0.40f, 0.34f), 0.5f), new(0.9f, 0.42f, 0.9f), 0.05f), at + new Vector3(0, 0.21f, 0.1f));
        _stage.AddChild(bed.Build("Bed"));
        var wheel = new ModelBuilder();
        var red = wheel.Paint(new Color(0.76f, 0.15f, 0.11f), 0.5f);
        wheel.Add(ModelKit.Ring(red, 0.62f, 0.14f), default, new(90, 0, 0));
        for (int i = 0; i < 3; i++) wheel.Add(ModelKit.Box(red, new(0.07f, 1.2f, 0.07f), 0.02f), default, new(0, 0, i * 60));
        var node = wheel.Build("Flywheel");
        node.Position = at + new Vector3(0, 0.5f, 0.62f);
        _stage.AddChild(node);
        return node;
    }

    // ---- words ----

    private void Say(string what) => (_said, _saidFor) = (what, 5);

    private static string Kilos(long grams) => $"{grams / 1000} kg";

    private static string InWords(HoistState state) => state switch
    {
        HoistState.Resting => "rests", HoistState.Moving => "moves", HoistState.Braked => "the brake is on", HoistState.Stopped => "stopped", HoistState.Blocked => "something is in the way",
        HoistState.Balanced => "both weigh the same", HoistState.NoPower => "the shaft turns too slowly or not at all", _ => state.ToString(),
    };

    private string Words()
    {
        var (movers, hoists, baskets) = (_sim.Movers, _sim.Hoists, _site.Baskets);
        string State(Hoist h) => Ui.Tint(hoists.StateOf(h) is HoistState.Moving ? Ui.Colours.Good : Ui.Colours.Warn, InWords(hoists.StateOf(h)));
        string Cage(bool balanced) => $"{(balanced ? "With" : "Without")} a counterweight{(balanced ? $" of {Kilos(_site.Coal(true).Spec.Counterweight)}" : "")}: {State(_site.Coal(balanced))}, has used {Ui.Tint(Ui.Colours.Accent, $"{_site.Used(balanced)} kJ")}";
        int rpm = _sim.Networks.Reading(_site.Motor, 0);
        return string.Join("\n",
            "[b]Two baskets, and people are the weight[/b]",
            $"Left {Kilos(movers.LoadOf(baskets.Mover))}, right {Kilos(movers.LoadOf(baskets.Other!))}: {State(baskets)}",
            "", "[b]Coal on a shaft[/b]", $"The shaft turns at {rpm} a minute, the engine is {(_site.Motor.Enabled ? "on" : "off")}", Cage(false), Cage(true), "",
            $"{Ui.Key("B")} brake of the baskets   {Ui.Key("C")} coal up or down   {Ui.Key("R")} engine on or off",
            $"{Ui.Key("1")} {Ui.Key("2")} {Ui.Key("3")} Ada, Ben, Cleo, {Ui.Key("4")} all   click: walk there, or pull the lever",
            $"{Ui.Key("P")} pause   {Ui.Key("F")} faster   {Ui.Key("F5")} save   {Ui.Key("F9")} load   {Ui.Key("F8")} start again   {Ui.Key("Esc")} quit",
            _saidFor > 0 ? Ui.Tint(Ui.Colours.Accent, _said) : " ");
    }

    // ---- per frame ----

    public override void _PhysicsProcess(double delta)
    {
        for (int i = 0; i < _speed && !_paused; i++) _sim.Step();
    }

    public override void _Process(double delta)
    {
        float pace = _paused ? 0 : _speed;
        _pipes.Pace = pace;
        _flywheel.Rotate(Vector3.Back, _sim.Networks.Reading(_site.Motor, 0) / 60f * PipeView.SlowMotion * Mathf.Tau * (float)delta * pace);
        _saidFor -= delta;
        _text.Text = Words();
        foreach (var view in _people) view.Selected = _chosen.Contains(view.Agent.Name);
        _tags.Tags.Clear();
        foreach (var m in _sim.Movers.All)
            _tags.Tags.Add(new(new Vector3((float)m.X, (float)m.Y - 0.3f, (float)m.Z + 1), Kilos(_sim.Movers.LoadOf(m)), Ui.Colours.Text, 2));
        foreach (var e in _sim.Entities.All)
            if (e.Def.Name == HoistsSite.Lever) _tags.Tags.Add(new(new Vector3(e.Cell.X, e.Cell.Y + 1.3f, e.Cell.Z + 0.5f), _site.Baskets.Braked ? "brake of the baskets: on" : "brake of the baskets: off", Ui.Colours.Text, 3));
        Hover();
        RunAutomation();
    }

    private void Hover()
    {
        if (Pointer.OverControls(_layer, _mouse)) _pointer.Clear();
        else _pointer.Update(_camera, _mouse);
        _things.Highlight = _pointer.Thing?.Id;
        var goal = _pointer.OnGround ? _pointer.Standing() : null;
        _spot.Visible = goal != null;
        if (goal is { } g) _spot.Position = new Vector3(g.X + 0.5f, Nav.FeetHeight(_site.World, g), g.Z + 0.5f);
    }

    // ---- mouse and keys ----

    private void Click()
    {
        Hover();
        if (_pointer.Person?.Agent is { } who)
        {
            Choose(who.Name);
            return;
        }
        var chosen = _sim.Agents.Where(a => _chosen.Contains(a.Name)).ToList();
        if (_pointer.Thing is { } lever)
        {
            var can = chosen.Where(a => _sim.ActionOn(a, lever, HoistSim.BrakeVerb).Possible).ToList();
            if (can.Count == 0 || !_sim.OrderInteract(can[0], lever, HoistSim.BrakeVerb)) Say("None of them can get to the lever");
            return;
        }
        if (_pointer.Standing() is not { } goal || _pointer.Hit == null) return;
        if (_sim.OrderGroupMove(chosen, goal) == 0) Say("No way there now");
    }

    private void Choose(params string[] names)
    {
        _chosen.Clear();
        _chosen.UnionWith(names);
    }

    public override void _Input(InputEvent e)
    {
        // While a script plays, a hand on the real mouse must not get in its way.
        if (Scripted.Foreign(e))
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (e is InputEventMouse mouse) _mouse = mouse.Position;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: true, AltPressed: false, ButtonIndex: MouseButton.Left }) Click();
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        switch (key.Keycode)
        {
            case Key.Key1 or Key.Key2 or Key.Key3: Choose(_sim.Agents[(int)(key.Keycode - Key.Key1)].Name); break;
            case Key.Key4: Choose(_sim.Agents.Select(a => a.Name).ToArray()); break;
            case Key.B: _site.TurnBrake(); break;
            case Key.C:
                if (!_site.SendCoal()) Say("Neither of them can go there");
                break;
            case Key.R: _site.Motor.Enabled = !_site.Motor.Enabled; break;
            case Key.P: _paused = !_paused; break;
            case Key.F: _speed = _speed == 1 ? 4 : 1; break;
            case Key.F5: Say(SaveFile.Write(_savePath, _site.Save) ? "Saved" : "It could not be saved"); break;
            case Key.F9: QuickLoad(); break;
            case Key.F8: Begin(NewSite()); break;
            case Key.Escape: GetTree().Quit(); break;
        }
    }

    private void QuickLoad()
    {
        if (!SaveFile.Exists(_savePath))
        {
            Say("There is no save yet (F5)");
            return;
        }
        try
        {
            using var memory = new MemoryStream(Godot.FileAccess.GetFileAsBytes(_savePath));
            Begin(HoistsSite.Load(memory, _iron ? SteamHall.AddMaterials : null));
            Say("Loaded");
        }
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            Say("That save is damaged or from another version");
        }
    }
}
