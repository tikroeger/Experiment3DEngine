using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using SnowDay;

/// <summary>
/// The snow game: dig a way from the front door to the bus stop each morning.
/// All rules live in <see cref="SnowDayGame"/>; this scene shows it and passes on input.
/// </summary>
public partial class SnowMain : Node3D
{
    private SnowDayGame _game = null!;
    /// <summary>Everything that belongs to the level on show.</summary>
    private Node3D? _stage;
    private World _world = null!;
    private WorldView _view = null!;
    private IsoCamera _camera = null!;
    private AgentView _dad = null!;
    private Label _hud = null!;
    private Label _dayEnd = null!;
    private ColorRect _dayEndBackdrop = null!;
    private MeshInstance3D _cursor = null!;
    private StandardMaterial3D _cursorMaterial = null!;

    private static readonly Color OnTimeColour = new(1f, 0.80f, 0.16f), LateColour = new(1f, 0.42f, 0.28f);
    private Node3D _bus = null!;
    private MeshInstance3D _stopArrow = null!, _stopGlowBox = null!;
    private StandardMaterial3D _stopGlow = null!, _stopArrowMaterial = null!;
    private Label3D _stopTime = null!;
    private Label _busInfo = null!;
    private Phase _lastPhase;
    private Node3D _blower = null!;
    private readonly List<(AgentView View, Label3D Speech)> _neighbours = new();
    private readonly List<MeshInstance3D> _saltPatches = new();
    private static readonly Color JobColour = new(0.45f, 0.95f, 0.50f);
    private readonly List<MeshInstance3D> _jobTiles = new();
    private readonly List<Label3D> _jobLabels = new();
    /// <summary>The keys that accept the first, second, ... job of the day.</summary>
    private static readonly Key[] JobKeys = { Key.J, Key.K, Key.L };
    /// <summary>The promises a second Enter would break, and for how many seconds more it does.</summary>
    private readonly HashSet<Job> _warnedAbout = new();
    private double _warningTime;
    /// <summary>Seconds the evening screen has been up. Keys meant for the morning must not skip it.</summary>
    private double _eveningTime;
    private const double EveningPause = 1;
    /// <summary>Pointers at the edge of the screen to jobs that are out of view.</summary>
    private readonly List<Label> _jobPointers = new();
    private CanvasLayer _layer = null!;
    /// <summary>Help on or off as the player chose; until then it shows on the first day in a level.</summary>
    private bool? _help;
    private int _firstDay;
    private bool _botJobs;
    private LookRig _look = null!;

    private static readonly Look CalmLook = Look.Winter;
    /// <summary>Grey light, haze, and thick snow driven sideways.</summary>
    private static readonly Look BlizzardLook = Look.Winter with
    {
        Name = "blizzard",
        BackgroundTop = new Color(0.56f, 0.62f, 0.72f),
        BackgroundBottom = new Color(0.74f, 0.77f, 0.83f),
        AmbientAbove = new Color(0.76f, 0.81f, 0.92f),
        Sun = Look.Winter.Sun with { Color = new Color(0.86f, 0.90f, 1f), Energy = 0.8f, ShadowOpacity = 0.6f },
        Fog = new FogLook(new Color(0.78f, 0.82f, 0.88f), Strength: 0.75f, Near: -10, Far: 60),
        Saturation = 0.95f,
        Weather = new WeatherLook(Count: 14000, Size: 0.17f, new Color(1f, 1f, 1f, 0.95f), Velocity: new Vector3(4.5f, -5f, 1.5f), Sway: 0.5f)
        {
            StaysOutdoors = true,
        },
    };
    /// <summary>Clear air and a milder sun.</summary>
    private static readonly Look ThawLook = Look.Winter with
    {
        Name = "thaw",
        Sun = Look.Winter.Sun with { Color = new Color(1f, 0.90f, 0.72f), Elevation = 32 },
        Weather = null,
    };

    private RayHit? _hover;
    private string _status = "";
    private double _statusTime;
    private bool _lowWalls = true;

    // Automation: `-- --shot=/path.png [--frames=N] [--bot [--gadgets] [--jobs]] [--level=2] [--days=N] [--until=HH:MM] [--press=KEY,KEY] [--yaw=D] [--pitch=D] [--zoom=S] [--look=x,y,z]`
    private string? _shotPath;
    private int _shotFrame = 30;
    private int _frames;
    private readonly Queue<Key> _press = new();
    private bool _bot, _botGadgets;
    private int _botDays = 1;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        _look = LookRig.AddTo(this, CalmLook);

        _camera = new IsoCamera { Name = "Camera", Yaw = 215, SizeGoal = 27 };
        AddChild(_camera);

        (_cursor, _cursorMaterial) = SceneKit.Cursor();
        AddChild(_cursor);

        ShowLevel(args.Contains("--level=2") ? SnowDayGame.StartAtCornerHouse() : new SnowDayGame());

        var layer = _layer = new CanvasLayer();
        AddChild(layer);
        _hud = SceneKit.HudLabel(17);
        // White text on snow needs something dark behind it.
        var panel = new StyleBoxFlat { BgColor = new Color(0.05f, 0.07f, 0.12f, 0.55f) };
        panel.SetCornerRadiusAll(6);
        panel.SetContentMarginAll(10);
        _hud.AddThemeStyleboxOverride("normal", panel);
        layer.AddChild(_hud);

        _busInfo = SceneKit.HudLabel(26);
        _busInfo.SetAnchorsPreset(Control.LayoutPreset.TopWide);
        _busInfo.HorizontalAlignment = HorizontalAlignment.Right; // clear of the panel on the left, however wide that gets
        _busInfo.OffsetTop = 12;
        _busInfo.OffsetRight = -20;
        layer.AddChild(_busInfo);

        _dayEndBackdrop = new ColorRect { Color = new Color(0.05f, 0.07f, 0.12f, 0.72f), Visible = false };
        _dayEndBackdrop.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(_dayEndBackdrop);
        _dayEnd = SceneKit.HudLabel(24);
        _dayEnd.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _dayEnd.HorizontalAlignment = HorizontalAlignment.Center;
        _dayEnd.VerticalAlignment = VerticalAlignment.Center;
        _dayEnd.Visible = false;
        layer.AddChild(_dayEnd);

        double until = 0;
        Vector3? look = null;
        foreach (var arg in args)
        {
            string value = arg.Contains('=') ? arg[(arg.IndexOf('=') + 1)..] : "";
            if (arg.StartsWith("--shot=")) _shotPath = value;
            else if (arg.StartsWith("--frames=")) _shotFrame = int.Parse(value);
            else if (arg == "--bot") _bot = true;
            else if (arg == "--gadgets") _botGadgets = true;
            else if (arg == "--jobs") _botJobs = true;
            else if (arg.StartsWith("--days=")) _botDays = int.Parse(value);
            else if (arg.StartsWith("--press="))
                foreach (var name in value.Split(',')) _press.Enqueue(Enum.Parse<Key>(name));
            else if (arg.StartsWith("--until="))
            {
                var p = value.Split(':');
                until = int.Parse(p[0]) * 60 + int.Parse(p[1]);
            }
            else if (arg.StartsWith("--yaw=")) _camera.Yaw = float.Parse(value);
            else if (arg.StartsWith("--pitch=")) _camera.Pitch = float.Parse(value);
            else if (arg.StartsWith("--zoom=")) { _camera.SizeGoal = float.Parse(value); _camera.Size = _camera.SizeGoal; }
            else if (arg.StartsWith("--look="))
            {
                var p = value.Split(',');
                look = new Vector3(float.Parse(p[0]), float.Parse(p[1]), float.Parse(p[2]));
            }
        }

        // Play ahead without drawing, to look at a later moment. Only the bot goes to bed by itself.
        if (!_bot) _botDays = 1;
        while (until > 0 && (_game.Day < _botDays || (_game.Phase != Phase.DayEnd && _game.Clock < until))) Advance();
        if (look is { } target) _camera.Target = target;
        if (_press.Count > 0) _bot = false; // from here on the keys play
    }

    /// <summary>Shows a game: builds everything that belongs to its level, in place of the level before.</summary>
    private void ShowLevel(SnowDayGame game)
    {
        _game = game;
        _world = game.World;
        _stage?.QueueFree();
        _stage = new Node3D { Name = "Level" };
        AddChild(_stage);

        _view = new WorldView { Name = "WorldView" };
        _stage.AddChild(_view);
        _view.Init(_world);

        _dad = AgentView.Create(game.Dad, new Color(0.86f, 0.33f, 0.28f), _world, SnowOutfits.Dad);
        _stage.AddChild(_dad);
        _neighbours.Clear();
        foreach (var neighbour in game.Neighbours)
        {
            var view = AgentView.Create(neighbour, Colors.Gray, _world, SnowOutfits.Of(neighbour.Name));
            var speech = new Label3D
            {
                Position = new Vector3(0, 2.6f, 0), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true,
                FontSize = 64, OutlineSize = 20, PixelSize = 0.008f,
            };
            view.AddChild(speech);
            _stage.AddChild(view);
            _neighbours.Add((view, speech));
        }
        _blower = BuildBlower();
        _dad.AddChild(_blower);

        _stage.AddChild(BuildBusStop());
        _stage.AddChild(BuildLetterbox());
        _bus = BuildBus();
        _stage.AddChild(_bus);
        var fire = game.Level.Fireplace;
        _stage.AddChild(new OmniLight3D
        {
            Position = new Vector3(fire.X - 0.2f, fire.Y + 0.6f, fire.Z + 0.5f),
            LightColor = new Color(1f, 0.62f, 0.28f),
            LightEnergy = 2.2f,
            OmniRange = 6f,
        });

        var centre = game.Level.Centre;
        _camera.Target = new Vector3(centre.X, centre.Y, centre.Z);
        _hover = null;
        _lastPhase = game.Phase;
        _firstDay = game.Day;
    }

    /// <summary>Leaves the day-end screen: the next morning, perhaps in a new home.</summary>
    private void GoOn()
    {
        var next = _game.GoOn();
        if (next == _game) return;
        ShowLevel(next);
        Say($"A new home: {next.Level.Name.ToLowerInvariant()}");
    }

    private Node3D BuildBusStop()
    {
        var root = new Node3D { Name = "BusStop" };
        var sign = _game.Level.BusStopSign;
        var postMaterial = new StandardMaterial3D { AlbedoColor = new Color(0.35f, 0.37f, 0.42f), Roughness = 0.5f };
        var signMaterial = new StandardMaterial3D { AlbedoColor = new Color(0.98f, 0.80f, 0.16f), Roughness = 0.6f };
        root.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.05f, Height = 2.6f, Material = postMaterial },
            Position = new Vector3(sign.X + 0.5f, sign.Y + 1.3f, sign.Z + 0.85f),
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.7f, 0.5f, 0.06f), Material = signMaterial },
            Position = new Vector3(sign.X + 0.5f, sign.Y + 2.4f, sign.Z + 0.85f),
        });

        // A column of light over the cells that count as "at the bus stop", taller than any
        // snow bank, with an arrow and the time of the next bus floating above it.
        _stopGlow = new StandardMaterial3D
        {
            DisableFog = true,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        };
        _stopGlowBox = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(3f, 2f, 2f), Material = _stopGlow },
            Position = new Vector3(sign.X + 0.5f, 2.03f, sign.Z),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        root.AddChild(_stopGlowBox);
        _stopArrowMaterial = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        _stopArrow = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.45f, BottomRadius = 0f, Height = 0.8f, Material = _stopArrowMaterial },
            Position = StopArrowPosition,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        root.AddChild(_stopArrow);
        _stopTime = new Label3D
        {
            Position = StopArrowPosition + new Vector3(0, 1.1f, 0),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = true,
            FontSize = 96,
            OutlineSize = 28,
            PixelSize = 0.009f,
        };
        root.AddChild(_stopTime);
        return root;
    }

    private Vector3 StopArrowPosition => new(_game.Level.BusStopSign.X + 0.5f, 4.2f, _game.Level.BusStopSign.Z);

    /// <summary>Placeholder bus, facing +X, its origin on the road at the middle of the bus.</summary>
    private static Node3D BuildBus()
    {
        var root = new Node3D { Name = "Bus", Visible = false };
        StandardMaterial3D Paint(float r, float g, float b, float glow = 0) => new()
        {
            AlbedoColor = new Color(r, g, b), Roughness = 0.5f,
            EmissionEnabled = glow > 0, Emission = new Color(r, g, b), EmissionEnergyMultiplier = glow,
        };
        void Box(Vector3 size, Vector3 at, StandardMaterial3D paint) =>
            root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size, Material = paint }, Position = at });

        var red = Paint(0.78f, 0.16f, 0.14f);
        var cream = Paint(0.96f, 0.91f, 0.78f);
        var window = Paint(1.0f, 0.82f, 0.48f, 0.7f);
        var dark = Paint(0.12f, 0.12f, 0.14f);
        Box(new(BusLength, 1.05f, 1.9f), new(0, 0.95f, 0), red);
        Box(new(BusLength - 0.1f, 0.75f, 1.84f), new(0, 1.8f, 0), window);
        Box(new(BusLength, 0.22f, 1.9f), new(0, 2.25f, 0), cream);
        for (int i = 0; i <= 5; i++)
            Box(new(0.14f, 0.8f, 1.9f), new(-BusLength / 2 + 0.07f + i * (BusLength - 0.14f) / 5, 1.8f, 0), red);
        foreach (float z in new[] { -0.65f, 0.65f })
            Box(new(0.06f, 0.2f, 0.28f), new(BusLength / 2 + 0.02f, 0.75f, z), Paint(1f, 0.95f, 0.75f, 2f));
        foreach (float x in new[] { -2.2f, 2.2f })
        foreach (float z in new[] { -0.82f, 0.82f })
            root.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.42f, BottomRadius = 0.42f, Height = 0.3f, Material = dark },
                Position = new Vector3(x, 0.42f, z),
                RotationDegrees = new Vector3(90, 0, 0),
            });
        return root;
    }

    private const float BusLength = 7f;

    private void UpdateBusStop()
    {
        // The bus comes from the left end of the road and leaves at the right one.
        double? position = _game.Weekend ? null : BusService.Position(_game.Clock);
        _bus.Visible = position != null && _game.Phase != Phase.DayEnd;
        if (position is { } p)
        {
            float stop = _game.Level.BusStop.X + 0.5f;
            float distance = p < 0 ? stop + BusLength / 2 : _game.Level.SizeX - stop + BusLength / 2;
            _bus.Position = new Vector3(stop + (float)p * distance, 1f, _game.Level.BusStop.Z - 1.9f);
        }

        if (_game.Phase != _lastPhase && _game.Phase == Phase.Waiting) _camera.CenterOn(StopArrowPosition with { Y = 1 });
        if (_game.Phase != _lastPhase && _game.Phase == Phase.DayEnd) _statusTime = 0; // news of the morning is old by now
        _lastPhase = _game.Phase;

        // No bus, no marker.
        _stopArrow.Visible = _stopTime.Visible = !_game.Weekend;
        _stopGlowBox.Visible = !_game.Weekend && _game.Phase == Phase.Morning; // it would tint Dad while he waits
        var colour = _game.Late ? LateColour : OnTimeColour;
        // Deeper than the marker's own colour: over white snow a light yellow disappears.
        _stopGlow.AlbedoColor = new Color(colour.R, colour.G, 0f, 0.62f);
        _stopArrowMaterial.AlbedoColor = colour;
        _stopTime.Modulate = colour;
        _stopTime.Text = $"Bus {SnowDayGame.FormatClock(_game.NextBus)}";
        _stopArrow.Position = StopArrowPosition + new Vector3(0, 0.2f * Mathf.Sin(Time.GetTicksMsec() * 0.004f), 0);
    }

    public override void _PhysicsProcess(double delta) => Advance();

    private void Advance()
    {
        if (_bot)
        {
            SnowBot.Act(_game, _botJobs);
            if (_botGadgets) SnowBot.UseGadgets(_game);
            if (_game.Phase == Phase.DayEnd && _game.Day < _botDays)
            {
                if (_botGadgets && !_game.HasBlower) _game.Buy(Upgrade.Blower); // saves up for it first
                else if (_botGadgets) while (_game.Buy(Upgrade.Fuel) || _game.Buy(Upgrade.Salt)) { }
                else while (_game.Buy(Upgrade.Shovel) || _game.Buy(Upgrade.Thermos)) { }
                GoOn();
            }
        }
        _game.Step();
    }

    public override void _Process(double delta)
    {
        _statusTime -= delta;
        _warningTime -= delta;
        _eveningTime = _game.Phase == Phase.DayEnd ? _eveningTime + delta : 0;
        if (_shotPath != null && _frames % 5 == 4 && _press.TryDequeue(out var pressed))
            Input.ParseInputEvent(new InputEventKey { Keycode = pressed, Pressed = true });
        UpdateCut();
        UpdateHover();
        UpdateHud();
        UpdateBusStop();
        UpdateGadgets();
        UpdateJobs();
        foreach (var (view, speech) in _neighbours)
        {
            view.Visible = view.Agent.Cell.Y < _view.CutY;
            speech.Text = _game.SaidBy(view.Agent) ?? "";
        }
        UpdateWeather();
        _dad.Visible = _game.Dad.Cell.Y < _view.CutY && !(_game.Phase == Phase.Riding || _game.Summary?.Bus != null);

        if (_shotPath != null && ++_frames == _shotFrame)
        {
            GD.Print($"day {_game.Day} {SnowDayGame.FormatClock(_game.Clock)} phase {_game.Phase} dad {_game.Dad.Cell} energy {_game.Energy:0} money {_game.Money}");
            GetViewport().GetTexture().GetImage().SavePng(_shotPath);
            GetTree().Quit();
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false } key)
        {
            if (key.Keycode == Key.V) _lowWalls = !_lowWalls;
            else if (key.Keycode == Key.H) _help = !ShowHelp;
            else if (key.Keycode == Key.Space && _game.Phase == Phase.Morning) _camera.CenterOn(_dad.Position);
            else if (key.Keycode is Key.Enter or Key.KpEnter && _game.Weekend && _game.Phase == Phase.Morning) EndWeekendMorning();
            else if (key.Keycode == Key.B && _game.Phase == Phase.Morning) ToggleBlower();
            else if (Array.IndexOf(JobKeys, key.Keycode) is >= 0 and var n && _game.Phase == Phase.Morning)
            {
                if (n < _game.Board.Jobs.Count && _game.Board.Jobs[n] is var job && _game.Board.Accept(job)) Say($"Promised: {job.Client} is counting on you");
            }
            else if (key.Keycode == Key.T && _game.Phase == Phase.Morning) ThrowSalt();
            else if (_game.Phase == Phase.DayEnd)
            {
                int offer = (int)key.Keycode - (int)Key.Key1;
                if (offer >= 0 && offer < Offers.Length)
                    Say(_game.Buy(Offers[offer].Upgrade) ? $"Bought: {Offers[offer].Name}" : "Cannot buy that");
                else if (key.Keycode is Key.Enter or Key.KpEnter or Key.Space && _eveningTime > EveningPause) GoOn();
            }
            return;
        }

        if (e is not InputEventMouseButton { Pressed: true } button || button.AltPressed) return;
        if (_game.Phase != Phase.Morning || _hover is not { } hit) return;
        bool left = button.ButtonIndex == MouseButton.Left;
        if (!left && button.ButtonIndex != MouseButton.Right) return;

        // Right-click always shovels; left-click shovels snow that is too deep to walk into, and walks otherwise.
        bool snow = !hit.IsFace && IsShovellable(hit.Cell);
        if (snow && (!left || !Nav.IsStandable(_world, hit.Cell, wadeBonus: _game.Dad.WadeBonus)))
        {
            if (_game.Energy < _game.ScoopCost) Say("Too tired to shovel. Rest indoors by the fire.");
            else if (!_game.Sim.OrderShovel(_game.Dad, hit.Cell)) Say("Cannot get next to that yet");
            return;
        }

        if (MoveTarget() is { } goal && !_game.Sim.OrderMove(_game.Dad, goal)) Say("No way there yet: the snow is too deep");
    }

    private static readonly (Upgrade Upgrade, string Name)[] Offers =
    {
        (Upgrade.Shovel, "Bigger shovel"),
        (Upgrade.Thermos, "Bigger thermos (more energy)"),
        (Upgrade.Salt, "Bag of salt (melts a patch of snow)"),
        (Upgrade.Blower, "Snow blower (fast, loud, needs fuel)"),
        (Upgrade.Boots, "Higher boots (wade through deeper snow, tiring)"),
        (Upgrade.Fuel, "Fill up the snow blower"),
    };

    private void ToggleBlower()
    {
        if (!_game.HasBlower) Say("You have no snow blower");
        else if (!_game.UseBlower(!_game.UsingBlower)) Say("The snow blower is out of fuel");
        else if (_game.UsingBlower && _game.Clock < SnowDayGame.QuietUntil)
            Say($"Snow blower on. Before {SnowDayGame.FormatClock(SnowDayGame.QuietUntil)} the noise costs a fine of {SnowDayGame.NoiseFine}!");
        else Say(_game.UsingBlower ? "Snow blower on" : "Back to the shovel");
    }

    private void ThrowSalt()
    {
        if (_game.Salt == 0) Say("No salt left");
        else if (_hover is { } hit && _game.ThrowSalt(hit.Cell.X, hit.Cell.Z)) Say("Salt thrown: the snow there is melting");
        else Say("Point at snow close to Dad to throw salt");
    }

    private static bool IsOpen(Job job) => job.State is JobState.Offered or JobState.Accepted;

    /// <summary>Ends the morning, but asks for a second press if a promise would be broken.</summary>
    private void EndWeekendMorning()
    {
        if (_warningTime <= 0) _warnedAbout.Clear();
        if (_game.Board.Unfinished.FirstOrDefault(j => !_warnedAbout.Contains(j)) is { } promised)
        {
            Say($"You promised {promised.Client} to {promised.Task}! Press Enter again to let them down");
            _warnedAbout.Add(promised);
            _warningTime = 3;
            return;
        }
        _game.CallItADay();
    }

    private string JobLine(Job job, int index) => job.State == JobState.Offered
        ? $"{job.Client} asks: {job.Task} for {job.Pay}?  {(index < JobKeys.Length ? $"[{JobKeys[index]}] promise to do it" : "")}\n"
        : $"Promised {job.Client}: {job.Task}, {job.CellsDone} of {job.Place.Count} done, pays {job.Pay}\n";

    private Node3D BuildLetterbox()
    {
        var red = new StandardMaterial3D { AlbedoColor = new Color(0.80f, 0.15f, 0.13f), Roughness = 0.5f };
        var root = new Node3D { Name = "Letterbox", Position = new Vector3(_game.Level.Letterbox.X + 1f, _game.Level.Letterbox.Y, _game.Level.Letterbox.Z + 0.5f) };
        root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.6f, 1.7f, 0.5f), Material = red }, Position = new Vector3(0, 0.85f, 0) });
        root.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.3f, BottomRadius = 0.3f, Height = 0.5f, Material = red }, Position = new Vector3(0, 1.7f, 0), RotationDegrees = new Vector3(90, 0, 0) });
        return root;
    }

    /// <summary>Height of the snow in a column, or of the ground if there is none.</summary>
    private float SnowTop(Int3 cell)
    {
        float top = cell.Y;
        for (int y = cell.Y; y <= cell.Y + 3; y++)
        {
            int amount = _world.GetFill(new Int3(cell.X, y, cell.Z)).Amt;
            if (amount > 0) top = y + amount / 255f;
        }
        return top;
    }

    /// <summary>Marks the cells the jobs still need cleared, with the client's name above them.</summary>
    private void UpdateJobs()
    {
        var jobs = _game.Phase == Phase.Morning ? _game.Board.Jobs.Where(IsOpen).ToList() : [];
        var left = jobs.SelectMany(j => j.Place.Where(c => !j.IsCellDone(c))).ToList();
        while (_jobTiles.Count < left.Count)
        {
            var tile = new MeshInstance3D
            {
                Mesh = new BoxMesh
                {
                    Size = new Vector3(0.8f, 0.04f, 0.8f),
                    Material = new StandardMaterial3D
                    {
                        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                        AlbedoColor = JobColour with { A = 0.55f },
                    },
                },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            _jobTiles.Add(tile);
            AddChild(tile);
        }
        for (int i = 0; i < _jobTiles.Count; i++)
        {
            _jobTiles[i].Visible = i < left.Count;
            if (i < left.Count) _jobTiles[i].Position = new Vector3(left[i].X + 0.5f, SnowTop(left[i]) + 0.12f, left[i].Z + 0.5f);
        }
        while (_jobLabels.Count < jobs.Count)
        {
            var label = new Label3D
            {
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true,
                FontSize = 80, OutlineSize = 24, PixelSize = 0.008f, Modulate = JobColour,
            };
            _jobLabels.Add(label);
            AddChild(label);
        }
        for (int i = 0; i < _jobLabels.Count; i++)
        {
            _jobLabels[i].Visible = i < jobs.Count;
            if (i >= jobs.Count) continue;
            var job = jobs[i];
            var middle = job.Place[job.Place.Count / 2];
            _jobLabels[i].Position = new Vector3(middle.X + 0.5f, 4.6f, middle.Z + 0.5f);
            _jobLabels[i].Text = job.State == JobState.Offered ? $"{job.Client}: {job.Pay}" : $"{job.CellsDone}/{job.Place.Count}";
        }
        UpdateJobPointers(jobs);
    }

    /// <summary>Points from the edge of the screen to jobs that are out of view.</summary>
    private void UpdateJobPointers(List<Job> jobs)
    {
        while (_jobPointers.Count < jobs.Count)
        {
            var label = SceneKit.HudLabel(20);
            label.AddThemeColorOverride("font_color", JobColour);
            label.AddThemeConstantOverride("outline_size", 8);
            label.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.8f));
            _jobPointers.Add(label);
            _layer.AddChild(label);
        }
        var screen = GetViewport().GetVisibleRect().Size;
        for (int i = 0; i < _jobPointers.Count; i++)
        {
            var pointer = _jobPointers[i];
            pointer.Visible = false;
            if (i >= jobs.Count) continue;
            var at = _camera.UnprojectPosition(_jobLabels[i].Position);
            bool inView = new Rect2(Vector2.Zero, screen).Grow(-40).HasPoint(at);
            _jobLabels[i].Visible = inView;
            if (inView) continue;
            string arrow = at.X < 40 ? "←" : at.X > screen.X - 40 ? "→" : at.Y < 40 ? "↑" : "↓";
            pointer.Text = arrow == "→" ? $"{jobs[i].Client} {arrow}" : $"{arrow} {jobs[i].Client}";
            pointer.ResetSize();
            var place = at.Clamp(new Vector2(16, 16), screen - pointer.Size - new Vector2(16, 16));
            var panel = _hud.GetRect().Grow(8);
            if (panel.Intersects(new Rect2(place, pointer.Size))) place.Y = panel.End.Y;
            pointer.Position = place;
            pointer.Visible = true;
        }
    }

    private void UpdateWeather() => _look.Look = _game.Weather switch
    {
        Weather.Blizzard => BlizzardLook,
        Weather.Thaw => ThawLook,
        _ => CalmLook,
    };

    private static string Describe(Weather weather) => weather switch
    {
        Weather.Blizzard => "blizzard, snow all morning",
        Weather.Thaw => "thaw, the snow sinks but is heavy",
        _ => "calm",
    };

    /// <summary>Shows where salt is working and which tool Dad holds.</summary>
    private void UpdateGadgets()
    {
        _dad.Tool = _game.UsingBlower ? HeldTools.PushBar : HeldTools.Shovel;
        _blower.Visible = _game.UsingBlower;
        while (_saltPatches.Count < _game.Salted.Count)
        {
            var patch = new MeshInstance3D
            {
                Mesh = new CylinderMesh
                {
                    TopRadius = 1.3f, BottomRadius = 1.3f, Height = 0.04f,
                    Material = new StandardMaterial3D
                    {
                        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                        AlbedoColor = new Color(0.15f, 0.75f, 0.80f, 0.45f),
                    },
                },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            _saltPatches.Add(patch);
            AddChild(patch);
        }
        for (int i = 0; i < _saltPatches.Count; i++)
        {
            _saltPatches[i].Visible = i < _game.Salted.Count;
            if (i >= _game.Salted.Count) continue;
            // Float just above the highest snow the salt is working on.
            var spot = _game.Salted[i];
            float top = SaltSpot.Shape.Max(d => SnowTop(spot.Cell + new Int3(d.Dx, 0, d.Dz)));
            _saltPatches[i].Position = new Vector3(spot.Cell.X + 0.5f, top + 0.05f, spot.Cell.Z + 0.5f);
        }
    }

    private static Node3D BuildBlower()
    {
        var orange = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.50f, 0.12f), Roughness = 0.5f };
        var root = new Node3D { Name = "Blower", Visible = false };
        root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.75f, 0.5f, 0.55f), Material = orange }, Position = new Vector3(0, 0.3f, 0.7f) });
        root.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.09f, BottomRadius = 0.12f, Height = 0.5f, Material = orange }, Position = new Vector3(0, 0.75f, 0.75f) });
        return root;
    }

    private bool ShowHelp => _help ?? _game.Day == _firstDay;

    private void Say(string text)
    {
        _status = text;
        _statusTime = 3;
    }

    private bool IsShovellable(Int3 cell)
    {
        var (mat, amt) = _world.GetFill(cell);
        return amt > 0 && _world.Materials[mat].Kind == MaterialKind.Granular;
    }

    private Int3? MoveTarget()
    {
        if (_hover is not { } hit) return null;
        var cell = !hit.IsFace && _world.GetSolid(hit.Cell) == MaterialTable.Air ? hit.Cell : hit.OpenCell;
        return Nav.SnapToStandable(_world, cell, wadeBonus: _game.Dad.WadeBonus);
    }

    /// <summary>Indoors, hide the roof and lower the walls so Dad stays visible.</summary>
    private void UpdateCut()
    {
        var cell = _game.Dad.Cell;
        int cut = WallCut.CeilingAbove(_world, cell) ?? int.MaxValue;
        var walls = _lowWalls ? WallCut.Around(_world, cell) : WallCut.None;
        _view.SetCut(cut, walls);
        _look.Indoors = walls;
    }

    private void UpdateHover()
    {
        var mouse = GetViewport().GetMousePosition();
        var origin = _camera.ProjectRayOrigin(mouse);
        var dir = _camera.ProjectRayNormal(mouse);
        _hover = GridRaycast.Cast(_world, origin.X, origin.Y, origin.Z, dir.X, dir.Y, dir.Z, 600, _view.CutY, _view.WallCut);

        _cursor.Visible = false;
        if (_shotPath != null || _game.Phase != Phase.Morning || _hover is not { } hit) return;

        if (!hit.IsFace && IsShovellable(hit.Cell) && !Nav.IsStandable(_world, hit.Cell, wadeBonus: _game.Dad.WadeBonus))
        {
            // Deep snow: clicking will dig it.
            _cursor.Visible = true;
            _cursor.Scale = Vector3.One * 1.04f;
            _cursor.Position = new Vector3(hit.Cell.X + 0.5f, hit.Cell.Y + 0.5f, hit.Cell.Z + 0.5f);
            _cursorMaterial.AlbedoColor = new Color(0.3f, 0.6f, 1f, 0.35f);
        }
        else if (MoveTarget() is { } goal)
        {
            _cursor.Visible = true;
            _cursor.Scale = new Vector3(0.9f, 0.06f, 0.9f);
            _cursor.Position = new Vector3(goal.X + 0.5f, Nav.FeetHeight(_world, goal) + 0.05f, goal.Z + 0.5f);
            _cursorMaterial.AlbedoColor = new Color(0.4f, 1f, 0.5f, 0.55f);
        }
    }

    private static string Bar(double value, double max)
    {
        int filled = (int)Math.Round(Math.Clamp(value / max, 0, 1) * 20);
        return new string('█', filled) + new string('░', 20 - filled);
    }

    private void UpdateHud()
    {
        bool dayEnd = _game.Phase == Phase.DayEnd;
        _dayEnd.Visible = dayEnd;
        _dayEndBackdrop.Visible = dayEnd;

        string activity = _game.Dad.Shovelling ? (_game.UsingBlower ? "Blowing snow" : "Shovelling") : _game.Resting ? "Resting by the fire"
            : _game.CatchingBreath ? "Catching his breath" : "";
        string message = _statusTime > 0 ? _status : activity;
        string bus = SnowDayGame.FormatClock(_game.NextBus);
        int minutes = Math.Max(0, (int)Math.Ceiling(_game.NextBus - _game.Clock));
        _busInfo.Visible = !dayEnd;
        _busInfo.AddThemeColorOverride("font_color", _game.Late ? LateColour : Colors.White);
        _busInfo.Text = _game.Phase switch
        {
            Phase.Waiting => $"Waiting for the {bus} bus",
            Phase.Riding => _game.Late ? $"Off to work, late: {_game.WagesLost} wages lost" : "Off to work, right on time!",
            _ when _game.Weekend => $"{Calendar.Weekday(_game.Day)}: no work today    [Enter] call it a day",
            _ when _game.Late => $"LATE! Next bus {bus}, in {minutes} min    Wages lost: {_game.WagesLost}",
            _ => $"Bus in {minutes} min",
        };
        string tool = _game.UsingBlower ? "Snow blower" : $"Shovel level {_game.ShovelLevel + 1}";
        if (_game.HasBlower) tool += $"    Fuel {_game.Fuel}/{SnowDayGame.FuelTank}";
        string gadgets = (_game.Salt > 0 ? " · T: throw salt at the mouse" : "") + (_game.HasBlower ? " · B: snow blower on/off" : "");
        string help = !ShowHelp ? "H: help" :
            "Click deep snow: shovel it · Click ground: walk · Right-click: shovel even shallow snow\n" +
            (_game.Weekend ? "No bus today · Help out for extra pay, or enjoy the morning\n" : "Get to the glowing bus stop by 08:00 · Later buses every 20 minutes, for less pay\n") +
            (_game.Level.Hint == "" ? "" : _game.Level.Hint + "\n") +
            $"Rest indoors to regain energy{gadgets}\n" +
            "Camera: WASD pan · Q/E turn · Z/X tilt · wheel zoom · Space centre · V walls · H: hide this help";
        string weather = _game.Weather == Weather.Calm ? "" : $"{Describe(_game.Weather)}";
        string jobLines = string.Concat(_game.Board.Jobs.Select((job, i) => IsOpen(job) ? JobLine(job, i) : ""));
        _hud.Text =
            $"Day {_game.Day}, {Calendar.Weekday(_game.Day)}    {SnowDayGame.FormatClock(_game.Clock)}    {weather}\n" +
            $"Energy {Bar(_game.Energy, _game.MaxEnergy)} {_game.Energy:0}/{_game.MaxEnergy:0}\n" +
            $"Money {_game.Money}    {tool}    Salt {_game.Salt}\n" +
            $"{jobLines}{message}\n{help}";
        _hud.ResetSize(); // the panel shrinks with the text

        if (!dayEnd || _game.Summary is not { } s) return;
        string headline = _game.Weekend ? $"{Calendar.Weekday(s.Day)}, a day off"
            : s.Bus is not { } taken ? "Snowed in. No work today."
            : taken > SnowDayGame.WorkStart
                ? $"Late: took the {SnowDayGame.FormatClock(taken)} bus and lost {SnowDayGame.Wage(SnowDayGame.WorkStart) - s.Wage} in wages"
                : $"On time: at the stop by {SnowDayGame.FormatClock(s.ArrivalClock)}, caught the {SnowDayGame.FormatClock(taken)} bus";
        string Offer(int key, string name, Upgrade upgrade) =>
            _game.NextCost(upgrade) is { } cost
                ? $"[{key}]  {name}: {cost}{(cost > _game.Money ? "  (not enough money)" : "")}"
                : $"{name}: {(upgrade is Upgrade.Shovel or Upgrade.Thermos or Upgrade.Boots ? "best there is" : "nothing more needed")}";
        var offers = Offers.Select((o, i) => (o.Upgrade, Text: Offer(i + 1, o.Name, o.Upgrade)))
            .Where(o => o.Upgrade != Upgrade.Fuel || _game.HasBlower).Select(o => o.Text);
        string jobs = string.Concat(_game.Board.Jobs.Select(j => j.State switch
        {
            JobState.Done => $"{j.Client}    +{j.Pay}\n",
            JobState.Broken => $"{j.Client} was let down and will not ask again for a while\n",
            _ => "",
        }));
        string fine = _game.Fine > 0 ? $"Fine for noise before {SnowDayGame.FormatClock(SnowDayGame.QuietUntil)}    −{_game.Fine}\n" : "";
        _dayEnd.Text =
            $"Day {s.Day}\n{headline}\n\n" +
            $"Worked {s.HoursWorked:0.0} hours    +{s.Wage}\n" +
            $"House upkeep    −{s.Upkeep}\n{jobs}{fine}" +
            $"Money    {_game.Money}\n\n" +
            $"{string.Join("\n", offers)}\n\n" +
            $"Tomorrow, {Calendar.Weekday(s.Day + 1)}: {Describe(Calendar.WeatherOn(s.Day + 1))}{(Calendar.IsWeekend(s.Day + 1) ? ", no work" : "")}\n" +
            (_game.MovesTonight ? $"The family is moving! Tomorrow starts at {_game.Level.Next!.Name.ToLowerInvariant()}\n" : "") +
            $"[Enter]  Sleep\n{(_statusTime > 0 ? _status : "")}";
    }
}
