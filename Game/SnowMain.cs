using System;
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
    private World _world = null!;
    private WorldView _view = null!;
    private IsoCamera _camera = null!;
    private AgentView _dad = null!;
    private Label _hud = null!;
    private Label _dayEnd = null!;
    private ColorRect _dayEndBackdrop = null!;
    private MeshInstance3D _cursor = null!;
    private StandardMaterial3D _cursorMaterial = null!;

    private RayHit? _hover;
    private string _status = "";
    private double _statusTime;
    private bool _lowWalls = true;

    // Automation: `-- --shot=/path.png [--frames=N] [--bot] [--days=N] [--yaw=D] [--pitch=D] [--zoom=S] [--look=x,y,z]`
    private string? _shotPath;
    private int _shotFrame = 30;
    private int _frames;
    private bool _bot;
    private int _botDays = 1;

    public override void _Ready()
    {
        _game = new SnowDayGame();
        _world = _game.World;

        // A low winter sun: long shadows make the shape of the snow readable.
        AddChild(SceneKit.Environment(new Color(0.63f, 0.72f, 0.84f), new Color(0.60f, 0.70f, 0.90f), 0.62f));
        AddChild(SceneKit.Sun(24, 205, new Color(1.0f, 0.90f, 0.76f), 1.15f));

        _view = new WorldView { Name = "WorldView" };
        AddChild(_view);
        _view.Init(_world);

        _camera = new IsoCamera { Name = "Camera", Target = new Vector3(18, 1, 12), Yaw = 215, SizeGoal = 27 };
        AddChild(_camera);

        (_cursor, _cursorMaterial) = SceneKit.Cursor();
        AddChild(_cursor);

        _dad = AgentView.Create(_game.Dad, new Color(0.86f, 0.33f, 0.28f));
        AddChild(_dad);

        AddChild(BuildBusStop());
        AddChild(new OmniLight3D
        {
            Position = new Vector3(SnowLevel.HouseX1 - 0.2f, 1.6f, 18.5f),
            LightColor = new Color(1f, 0.62f, 0.28f),
            LightEnergy = 2.2f,
            OmniRange = 6f,
        });

        var layer = new CanvasLayer();
        AddChild(layer);
        _hud = SceneKit.HudLabel(17);
        layer.AddChild(_hud);

        _dayEndBackdrop = new ColorRect { Color = new Color(0.05f, 0.07f, 0.12f, 0.72f), Visible = false };
        _dayEndBackdrop.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(_dayEndBackdrop);
        _dayEnd = SceneKit.HudLabel(24);
        _dayEnd.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _dayEnd.HorizontalAlignment = HorizontalAlignment.Center;
        _dayEnd.VerticalAlignment = VerticalAlignment.Center;
        _dayEnd.Visible = false;
        layer.AddChild(_dayEnd);

        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            string value = arg.Contains('=') ? arg[(arg.IndexOf('=') + 1)..] : "";
            if (arg.StartsWith("--shot=")) _shotPath = value;
            else if (arg.StartsWith("--frames=")) _shotFrame = int.Parse(value);
            else if (arg == "--bot") _bot = true;
            else if (arg.StartsWith("--days=")) _botDays = int.Parse(value);
            else if (arg.StartsWith("--yaw=")) _camera.Yaw = float.Parse(value);
            else if (arg.StartsWith("--pitch=")) _camera.Pitch = float.Parse(value);
            else if (arg.StartsWith("--zoom=")) { _camera.SizeGoal = float.Parse(value); _camera.Size = _camera.SizeGoal; }
            else if (arg.StartsWith("--look="))
            {
                var p = value.Split(',');
                _camera.Target = new Vector3(float.Parse(p[0]), float.Parse(p[1]), float.Parse(p[2]));
            }
        }
    }

    private Node3D BuildBusStop()
    {
        var root = new Node3D { Name = "BusStop" };
        var sign = SnowLevel.BusStopSign;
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

        // The cells that count as "at the bus stop".
        var zone = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(1.0f, 0.78f, 0.05f, 0.62f),
        };
        root.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(3f, 0.04f, 2f), Material = zone },
            Position = new Vector3(25.5f, 1.03f, 4f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        return root;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_bot)
        {
            SnowBot.Act(_game);
            if (_game.Phase == Phase.DayEnd && _game.Day < _botDays)
            {
                while (_game.Buy(Upgrade.Shovel) || _game.Buy(Upgrade.Thermos)) { }
                _game.Sleep();
            }
        }
        _game.Step();
    }

    public override void _Process(double delta)
    {
        _statusTime -= delta;
        UpdateCut();
        UpdateHover();
        UpdateHud();
        _dad.Visible = _game.Dad.Cell.Y < _view.CutY;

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
            else if (key.Keycode == Key.Space && _game.Phase == Phase.Morning) _camera.CenterOn(_dad.Position);
            else if (_game.Phase == Phase.DayEnd)
            {
                if (key.Keycode == Key.Key1) Say(_game.Buy(Upgrade.Shovel) ? "Bought a bigger shovel" : "Cannot buy that");
                else if (key.Keycode == Key.Key2) Say(_game.Buy(Upgrade.Thermos) ? "Bought a bigger thermos" : "Cannot buy that");
                else if (key.Keycode is Key.Enter or Key.KpEnter or Key.Space) _game.Sleep();
            }
            return;
        }

        if (e is not InputEventMouseButton { Pressed: true } button || button.AltPressed) return;
        if (_game.Phase != Phase.Morning || _hover is not { } hit) return;
        bool left = button.ButtonIndex == MouseButton.Left;
        if (!left && button.ButtonIndex != MouseButton.Right) return;

        // Right-click always shovels; left-click shovels snow that is too deep to walk into, and walks otherwise.
        bool snow = !hit.IsFace && IsShovellable(hit.Cell);
        if (snow && (!left || !Nav.IsStandable(_world, hit.Cell)))
        {
            if (_game.Energy < SnowDayGame.ScoopEnergy) Say("Too tired to shovel. Rest indoors by the fire.");
            else if (!_game.Sim.OrderShovel(_game.Dad, hit.Cell)) Say("Cannot get next to that yet");
            return;
        }

        if (MoveTarget() is { } goal && !_game.Sim.OrderMove(_game.Dad, goal)) Say("No way there yet: the snow is too deep");
    }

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
        return Nav.SnapToStandable(_world, cell);
    }

    /// <summary>Indoors, hide the roof and lower the walls so Dad stays visible.</summary>
    private void UpdateCut()
    {
        var cell = _game.Dad.Cell;
        int cut = WallCut.CeilingAbove(_world, cell) ?? int.MaxValue;
        _view.SetCut(cut, _lowWalls ? WallCut.Around(_world, cell) : WallCut.None);
    }

    private void UpdateHover()
    {
        var mouse = GetViewport().GetMousePosition();
        var origin = _camera.ProjectRayOrigin(mouse);
        var dir = _camera.ProjectRayNormal(mouse);
        _hover = GridRaycast.Cast(_world, origin.X, origin.Y, origin.Z, dir.X, dir.Y, dir.Z, 600, _view.CutY, _view.WallCut);

        _cursor.Visible = false;
        if (_shotPath != null || _game.Phase != Phase.Morning || _hover is not { } hit) return;

        if (!hit.IsFace && IsShovellable(hit.Cell) && !Nav.IsStandable(_world, hit.Cell))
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

        string activity = _game.Dad.Shovelling ? "Shovelling" : _game.Resting ? "Resting by the fire" : "";
        string message = _statusTime > 0 ? _status : activity;
        string late = _game.Clock > SnowDayGame.WorkStart ? "  (late: every minute costs wages)" : "";
        _hud.Text =
            $"Day {_game.Day}    {SnowDayGame.FormatClock(_game.Clock)}    Work starts 08:00{late}\n" +
            $"Energy {Bar(_game.Energy, _game.MaxEnergy)} {_game.Energy:0}/{_game.MaxEnergy:0}\n" +
            $"Money {_game.Money}    Shovel level {_game.ShovelLevel + 1}\n" +
            $"{message}\n\n" +
            "Click deep snow: shovel it · Click ground: walk · Right-click: shovel even shallow snow\n" +
            "Get to the yellow bus stop by 08:00 · Rest indoors to regain energy\n" +
            "Camera: WASD pan · Q/E turn · Z/X tilt · wheel zoom · Space centre · V walls";

        if (!dayEnd || _game.Summary is not { } s) return;
        string headline = s.Arrived
            ? $"Caught the bus at {SnowDayGame.FormatClock(s.ArrivalClock)}"
            : "Snowed in. No work today.";
        string Offer(int key, string name, Upgrade upgrade) =>
            _game.NextCost(upgrade) is { } cost
                ? $"[{key}]  {name}: {cost}{(cost > _game.Money ? "  (not enough money)" : "")}"
                : $"{name}: best there is";
        _dayEnd.Text =
            $"Day {s.Day}\n{headline}\n\n" +
            $"Worked {s.HoursWorked:0.0} hours    +{s.Wage}\n" +
            $"House upkeep    −{s.Upkeep}\n" +
            $"Money    {_game.Money}\n\n" +
            $"{Offer(1, "Bigger shovel", Upgrade.Shovel)}\n" +
            $"{Offer(2, "Bigger thermos (more energy)", Upgrade.Thermos)}\n\n" +
            $"[Enter]  Sleep\n{(_statusTime > 0 ? _status : "")}";
    }
}
