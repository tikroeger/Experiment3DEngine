using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Sim;

/// <summary>
/// The look of the steam plant on one page: a mill hall with a boiler and an engine at work, to judge light, materials and models, and to try how a
/// machine shows its state. <c>godot-mono --path Game steamsheet.tscn</c>. On most pages the keys set the signs directly; the
/// last page is the first level of the steam game with its machines at work.
/// </summary>
public sealed partial class SteamSheet : Node3D
{
    private const int Wide = 18, Deep = 13, High = 6;

    /// <summary>What can be shown, on the number keys and with N. Faults are at the mark at which nobody should miss them, or beyond.</summary>
    private static readonly (string Name, string Look, (string, float)[] Signs)[] States =
    {
        ("all is well", "bright orange fire, balls of the governor half way out", Array.Empty<(string, float)>()),
        ("too little air", "dark red, lazy fire, black smoke", new[] { ("air", 0.12f), ("smoke", 1f), ("pressure", 0.32f), ("speed", 0.55f) }),
        ("too much air", "pale, white fire", new[] { ("air", 1f), ("smoke", 0f) }),
        ("the big end is loose", "rod and frame jerk at each end of the stroke", new[] { ("loose_big_end", 0.8f) }),
        ("the packing leaks", "steam at the piston rod with every stroke", new[] { ("leaking_gland", 0.8f) }),
        ("it runs away", "balls fly out flat, belt ripples, thick quick exhaust", new[] { ("speed", 1f), ("pressure", 0.93f) }),
        ("low water", "glasses nearly empty", new[] { ("level", 0.06f), ("pressure", 0.80f) }),
        ("it stands still", "steam shut off, fire banked", new[] { ("speed", 0f), ("air", 0.2f), ("fire", 0.5f), ("pressure", 0.45f), ("opening", 0f) }),
        ("a bearing runs dry", "smoke at the shaft, and its brass begins to glow", new[] { ("dry_bearing", 0.8f) }),
        ("a joint leaks", "a plume at the valve (yard)", new[] { ("leaking_joint", 0.7f) }),
        ("the pump runs empty", "it races, shakes and spits (yard)", new[] { ("runs_empty", 0.8f) }),
    };

    private readonly SteamSigns _signs = new() { ["fire"] = 0.8f, ["pressure"] = 0.62f };
    private readonly List<SteamModel> _models = new();
    private Node3D? _stage;
    private enum Page { Hall, House, Ship, Yard, Works, Level, Mill }
    private Page _page;
    private LookRig _look = null!;
    private SoftPuffs _puffs = null!;
    private IsoCamera _camera = null!;
    private RichTextLabel _words = null!;
    private PanelContainer _panel = null!;
    private int _state, _frames, _shotAt = 40;
    private double _time;
    private float _stroke;
    private string? _shot;
    private (string Name, float Value)[] _told = Array.Empty<(string, float)>();
    private bool _measures, _plain;
    private int _measured;
    private double _processor, _card, _worst;

    public override void _Ready()
    {
        Ui.Use(UiStyle.Steam, this);
        _look = LookRig.AddTo(this, SteamHall.Light);
        _camera = new IsoCamera();
        ShowPage(OS.GetCmdlineUserArgs() is var said && said.Contains("--level") ? Page.Level : said.Contains("--mill") ? Page.Mill : said.Contains("--works") ? Page.Works : said.Contains("--yard") ? Page.Yard : said.Contains("--house") ? Page.House : said.Contains("--ship") ? Page.Ship : Page.Hall);
        var layer = new CanvasLayer();
        AddChild(layer);
        (_panel, _words) = Ui.TextBox(400);
        _panel.Position = new(18, 18);
        layer.AddChild(_panel);
        ReadArguments();
        Set(_state);
        AddChild(_camera);
    }

    /// <summary>The hall, a house of three floors, the engine room of a ship, the yard with everything small and old, or the first level with real machines. TAB goes from one to the next.</summary>
    private void ShowPage(Page page)
    {
        _stage?.QueueFree();
        AddChild(_stage = new Node3D { Name = "Page" });
        _models.Clear();
        _stage.AddChild(_puffs = SoftPuffs.Create(320));
        _puffs.Wind = SteamScenery.Wind;
        _page = page;
        _puffs.Ragged = 1;
        _game = null;
        _works = null;
        Light();
        if (page is Page.Level or Page.House or Page.Ship or Page.Works or Page.Mill)
        {
            if (page == Page.Level) BuildLevel();
            else if (page == Page.Works) BuildWorks();
            else if (page == Page.Mill) BuildMill();
            else if (page == Page.House) BuildHouse();
            else BuildShip();
            return;
        }
        if (page == Page.Yard)
        {
            (_camera.Yaw, _camera.Pitch, _camera.SizeGoal, _camera.Target) = (25, 24, 22, new(9.0f, 7.3f, 5f));
            BuildYard();
            return;
        }
        (_camera.Yaw, _camera.Pitch, _camera.SizeGoal, _camera.Target) = (32, 30, 12.5f, new(8.6f, 2.6f, 5.6f));
        BuildRoom();
        PlaceMachines();
    }

    private void Light()
    {
        var look = _page is Page.Yard or Page.Works ? SteamHall.Dusk : SteamHall.Light;
        _look.Look = _plain ? look with { Glow = null, Shine = null } : look;
    }

    private T Put<T>(T thing, float x, float y, float z, float turn = 0) where T : Node3D
    {
        (thing.Position, thing.RotationDegrees) = (new(x, y, z), new(0, turn, 0));
        _stage!.AddChild(thing);
        if (thing is SteamModel model) _models.Add(model);
        return thing;
    }

    private void Person(Color coat, float x, float z, float turn) => Put(CharacterModel.Create(Worker(coat)), x, 1, z, turn);

    private void Person(Outfit who, float x, float z, float turn) => Put(CharacterModel.Create(who), x, 1, z, turn);

    /// <summary>Dark clothes and a light neckerchief, by which one finds people among dark machines.</summary>
    private static Outfit Worker(Color coat) => Outfits.Plain(coat) with { Scarf = new(0.86f, 0.78f, 0.62f), ScarfStripe = new(0.62f, 0.16f, 0.10f), Hat = HatStyle.FlatCap, HatColor = coat.Lightened(0.12f) };

    private void BuildYard()
    {
        var table = MaterialTable.CreateDefault();
        SteamHall.AddMaterials(table);
        var world = new World(table, EntityDefTable.CreateDefault());
        world.SetSolidBox(new(0, 0, 0), new(19, 0, 17), table.Id("stokehold"));
        world.SetSolidBox(new(0, 1, 0), new(19, 3, 0), table.Id("yard_brick"));
        var view = new WorldView();
        _stage!.AddChild(view);
        view.Init(world);
        for (int i = 0; i < 3; i++) Put(SteamHall.Sconce(1.6f), 6.5f + 5.5f * i, 2.7f, 1);

        // At the back what is tall, each with the way its smoke takes.
        Put(SteamProps.Chimney(16), 2f, 1, 3f);
        Put(SteamProps.Chimney(9), 5f, 1, 3f);
        Put(SteamProps.Chimney(4), 7.5f, 1, 2.5f);
        Put(SteamProps.MillBoiler(1), 10f, 1, 4f);
        Put(SteamProps.Flue(), 12.5f, 1, 2.5f, 90);
        Put(SteamProps.Flue(corner: true), 13.5f, 1, 2.5f, 180);
        Put(SteamProps.UprightBoiler(1.4f), 15.5f, 1, 2.5f);
        Put(SteamHall.LampPost(shadows: true), 7.1f, 1, 9.3f);
        Put(SteamHall.LampPost(), 16.6f, 1, 6.2f);
        Put(SteamHall.LampPost(), 3.4f, 1, 6.6f);
        Put(SteamProps.OldFirebox(), 14f, 1, 5f);
        Put(SteamProps.OldBoiler(), 14f, 2, 5f);
        // In front what is small.
        Put(SteamProps.SmallEngine(), 5f, 1, 8f);
        Put(SteamProps.OldEngine(), 9f, 1, 8.5f);
        Put(SteamProps.HandPump(), 11.5f, 1, 8.5f);
        Put(SteamProps.SteamPump(), 13.5f, 1, 8.5f);
        Put(SteamProps.StopValve(), 15.5f, 1, 8.5f);
        Put(SteamProps.ValveStand(), 15.5f, 1, 8.5f);
        Put(SteamProps.UprightBoiler(), 17.5f, 1, 7.5f);
        // Right in front what works with a vacuum: engine, turbine, condenser and the pumps that keep the air out.
        Put(SteamProps.CondensingEngine(), 5f, 1, 10.5f);
        Put(SteamProps.CondensingTurbine(), 8.5f, 1, 10.5f);
        Put(SteamProps.SurfaceCondenser(), 12f, 1, 10.5f);
        Put(SteamProps.AirPump(false), 14.5f, 1, 10.5f);
        Put(SteamProps.AirPump(true), 16f, 1, 10.5f);
        Put(SteamProps.TownMain(), 3.5f, 1, 13f);
        Put(SteamProps.ExhaustHeater(), 5.2f, 1, 13f);
        Put(SteamProps.SlideEngine(), 2.5f, 1, 16f);
        // Where power leaves the plant: by shaft, by belt, by wire.
        Put(SteamProps.ShaftOut(), 5.2f, 1, 16f);
        Put(SteamProps.BeltOut(), 7.6f, 1, 16f);
        Put(SteamProps.LineOut(), 10.8f, 1, 16f);
        Put(SteamProps.PowerPole(), 15.2f, 1, 15.6f, 90);
        Vector3 board = new(10.8f, 1, 16f), pole = new(15.2f, 1, 15.6f);
        var turn = new Basis(Vector3.Up, Mathf.Pi / 2);
        Put(SteamProps.Wires(SteamProps.LineLeaves.Select(p => board + p).ToArray(), SteamProps.PoleHolds.Select(p => pole + turn * p).ToArray()), 0, 0, 0);
        Put(PlantProps.CoalHeap(), 17.6f, 1, 9.8f);
        Person(SteamCrew.Emil, 12.4f, 9.5f, 200);
        Person(SteamCrew.Ada, 2.6f, 8.2f, 120);
    }

    private void BuildRoom()
    {
        var table = MaterialTable.CreateDefault();
        SteamHall.AddMaterials(table);
        var world = new World(table, EntityDefTable.CreateDefault());
        ushort Mat(string name) => table.Id(name);
        world.SetSolidBox(new(0, 0, 0), new(Wide, 0, Deep), Mat("hall_tile"));
        world.SetSolidBox(new(1, 0, 1), new(7, 0, Deep), Mat("stokehold"));
        foreach (var (min, max) in new[] { (new Int3(0, 1, 0), new Int3(Wide, High, 0)), (new Int3(0, 1, 0), new Int3(0, High, Deep)) })
        {
            world.SetSolidBox(min, max, Mat("hall_wall"));
            world.SetSolidBox(min, max with { Y = 2 }, Mat("green_tile"));
        }
        var windows = new[] { 2, 7, 11, 15 };
        foreach (int x in windows) world.SetSolidBox(new(x, 3, 0), new(x + 1, 5, 0), MaterialTable.Air);
        foreach (int z in new[] { 3, 8 }) world.SetSolidBox(new(0, 3, z), new(0, 5, z + 1), MaterialTable.Air);
        var view = new WorldView();
        _stage!.AddChild(view);
        view.Init(world);

        foreach (int x in windows) Put(SteamHall.Window(2, 3), x + 1, 3, 1);
        foreach (int z in new[] { 3, 8 }) Put(SteamHall.Window(2, 3), 1, 3, z + 1, 90);
        foreach (float y in new[] { 1.10f, 2.93f, 6.90f })
        {
            Put(SteamHall.Moulding(Wide, y > 2 ? 0.16f : 0.22f), 1 + Wide / 2f, y, 1);
            Put(SteamHall.Moulding(Deep, y > 2 ? 0.16f : 0.22f), 1, y, 1 + Deep / 2f, 90);
        }
        foreach (float x in new[] { 5.5f, 10f, 14f }) Put(SteamHall.Sconce(), x, 3.7f, 1.12f);
        Put(SteamHall.Sconce(), 1.12f, 3.7f, 6.5f, 90);
        foreach (float x in new[] { 5.5f, 10f, 14f, 18f }) Put(SteamHall.Pilaster(High), x, 1, 1);
        foreach (float z in new[] { 6.5f, 12f }) Put(SteamHall.Pilaster(High), 1, 1, z, 90);
        Put(SteamHall.Clock(), 10f, 5.35f, 1.12f);
        Put(SteamHall.Column(High - 0.07f), 7.5f, 1, 2.1f);
        // One girder along the back wall carries the shaft. Lamps stand, since one does not see the roof they would hang from.
        Put(SteamHall.Girder(Wide - 0.2f), 1 + Wide / 2f, 6.93f, 2.1f);
        Put(SteamHall.LampPost(3.6f, 3.0f, shadows: true), 16.8f, 1, 10.6f);
        Put(SteamHall.LampPost(3.6f, 2.6f), 8.6f, 1, 5.2f);
        Put(SteamHall.LampPost(3.6f, 2.4f), 6.9f, 1, 12.2f);
    }

    private void PlaceMachines()
    {
        Put(SteamProps.MillBoiler(), 3.5f, 1, 4.2f);
        var engine = new Vector3(12f, 1, 6.2f);
        Put(SteamProps.MillEngine(), engine.X, engine.Y, engine.Z);
        // The belt goes up to a shaft along the back wall.
        const float pulley = 0.55f;
        var wheel = engine + SteamProps.WheelMiddle;
        var shaft = new Vector3(wheel.X, 6.15f, 2.1f);
        Put(SteamProps.Belt(wheel, SteamProps.WheelRadius, shaft, pulley, 0.36f), 0, 0, 0);
        Put(SteamProps.LineShaft(9, SteamProps.WheelRadius / pulley, 0.75f, (wheel.X - 13f, pulley, 0.42f), (2.6f, 0.38f, 0.26f), (-3.4f, 0.30f, 0.22f)), 13f, shaft.Y, shaft.Z);

        // Steam goes from the boiler along under the ceiling and down to the engine.
        var stop = new Vector3(4.55f, 4.03f, 3.85f);
        var chest = engine + new Vector3(1.16f, 3.45f, 2.45f);
        const float under = 6.2f;
        Put(SteamProps.SteamPipe(0.12f, stop, new(5.6f, stop.Y, stop.Z), new(5.6f, under, stop.Z), new(5.6f, under, chest.Z), new(chest.X, under, chest.Z), chest), 0, 0, 0);

        Person(SteamCrew.Ada, 4.6f, 8.9f, 200);
        Person(SteamCrew.Emil, 14.6f, 8.6f, 250);
        Put(PlantProps.CoalHeap(), 1.8f, 1, 10.6f);
        Put(PlantProps.CoalHeap(), 2.6f, 1, 11.4f, 70);
        Put(PlantProps.CoalCart(), 5.6f, 1, 11.0f, 30);
    }

    private void Set(int state)
    {
        _state = state;
        if (_page is Page.Level or Page.Works) return;
        foreach (var (name, usual) in new[] { ("speed", 0.75f), ("air", 0.5f), ("fire", 0.8f), ("smoke", 0.15f), ("pressure", 0.62f), ("level", 0.65f), ("opening", 1f), ("loose_big_end", 0f), ("leaking_gland", 0f), ("dry_bearing", 0f), ("leaking_joint", 0f), ("runs_empty", 0f) }) _signs[name] = usual;
        foreach (var (name, value) in States[state].Signs) _signs[name] = value;
        foreach (var (name, value) in _told) _signs[name] = value;
        string Row(string name, int i) => i == state ? Ui.Tint(Ui.Colours.Accent, $"{(i + 1) % 10}  {name}") + "\n" + Ui.Tint(Ui.Colours.Dim, "     " + States[i].Look) : i < 10 ? $"{(i + 1) % 10}  {name}" : $"-  {name}";
        _words.Text = string.Join("\n", States.Select((s, i) => Row(s.Name, i)))
            + $"\n\n{Ui.Key("N")} next   {Ui.Key("TAB")} next page\n{Ui.Key("W A S D")} move   {Ui.Key("Q E")} turn   {Ui.Key("Z X")} tilt";
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _time += delta;
        _signs.Turn += dt * Mathf.Tau * (_signs.Speed <= 0.75f ? _signs.Speed : 0.75f + 6 * (_signs.Speed - 0.75f)); // 45 turns a minute as it should
        // The stoker opens the first door now and then.
        float round = (float)(_time % 9);
        _signs["door"] = Mathf.Clamp(Mathf.Min(round - 0.2f, 5 - round), 0, 1);
        _stroke += dt * _signs.Speed * (1 + 2.5f * _signs.Seen("runs_empty"));
        _signs["stroke"] = _stroke % 1;
        _signs["damper"] = _signs.Air;
        foreach (var model in _models) model.Show(_signs, dt, _puffs);
        if (_game != null) ShowLevel(delta);
        if (_works != null) ShowWorks(delta);
        if (_measures) Measure();
        if (_shot == null || ++_frames < _shotAt) return;
        var picture = GetViewport().Picture();
        // On a busy machine the graphics card is not ready for a second or so after the start, and all is black until then.
        var small = (Image)picture.Duplicate();
        small.Resize(16, 9, Image.Interpolation.Nearest);
        if (_frames < _shotAt + 600 && small.GetData().Max() < 12) return;
        picture.SavePng(_shot);
        GetTree().Quit();
    }

    /// <summary>What a picture of the hall costs, for `--measure`: 60 frames to warm up, then the mean of 300.</summary>
    private void Measure()
    {
        var root = GetTree().Root.GetViewportRid();
        if (_measured++ == 0) RenderingServer.ViewportSetMeasureRenderTime(root, true);
        if (_measured <= 60) return;
        _processor += RenderingServer.ViewportGetMeasuredRenderTimeCpu(root) + RenderingServer.GetFrameSetupTimeCpu();
        _card += RenderingServer.ViewportGetMeasuredRenderTimeGpu(root);
        _worst = Math.Max(_worst, RenderingServer.ViewportGetMeasuredRenderTimeGpu(root));
        if (_measured < 360) return;
        GD.Print($"processor {_processor / 300:0.00} ms, graphics card {_card / 300:0.00} ms (at worst {_worst:0.00}), {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)} draw calls, {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame) / 1000} thousand triangles");
        GetTree().Quit();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return;
        if (key.Keycode == Key.Tab)
        {
            ShowPage((Page)(((int)_page + 1) % 7));
            Set(_state);
        }
        if (_page is Page.Level or Page.Works)
        {
            if (_page == Page.Level) LevelKey(key.Keycode);
            else WorksKey(key.Keycode);
            return;
        }
        int number = (int)key.Keycode - (int)Key.Key1;
        if (key.Keycode == Key.N) Set((_state + 1) % States.Length);
        else if (key.Keycode == Key.Key0) Set(9);
        else if (number >= 0 && number < 9) Set(number);
    }

    /// <summary>`-- [--house | --ship | --yard | --works | --level [--skip=SECONDS] [--ail]] --shot=/path.png [--state=N] [--sign=name:0.5] [--words] [--frames=N] [--yaw=D] [--pitch=D] [--zoom=S] [--look=x,y,z]`, or `--measure`; `--plain` without glow and reflections</summary>
    private void ReadArguments()
    {
        var args = OS.GetCmdlineUserArgs().Select(a => a.Split('=', 2)).ToDictionary(p => p[0], p => p.Length > 1 ? p[1] : "");
        float Number(string text) => float.Parse(text, CultureInfo.InvariantCulture);
        _shot = args.GetValueOrDefault("--shot");
        if (_shot != null) Scripted.Begin();
        _measures = args.ContainsKey("--measure");
        if (_plain = args.ContainsKey("--plain")) Light();
        _panel.Visible = _shot == null || args.ContainsKey("--words");
        if (args.TryGetValue("--state", out var state)) _state = Mathf.Clamp((int)Number(state) - 1, 0, States.Length - 1);
        if (args.TryGetValue("--sign", out var sign)) _told = sign.Split(',').Select(one => one.Split(':')).Where(one => one.Length == 2).Select(one => (one[0], Number(one[1]))).ToArray();
        if (args.TryGetValue("--frames", out var frames)) _shotAt = (int)Number(frames);
        if (args.TryGetValue("--yaw", out var yaw)) _camera.Yaw = Number(yaw);
        if (args.TryGetValue("--pitch", out var pitch)) _camera.Pitch = Number(pitch);
        if (args.TryGetValue("--zoom", out var zoom)) _camera.SizeGoal = Number(zoom);
        if (args.TryGetValue("--look", out var look) && look.Split(',') is { Length: 3 } at) _camera.Target = new(Number(at[0]), Number(at[1]), Number(at[2]));
    }
}
