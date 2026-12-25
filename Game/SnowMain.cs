using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using SnowDay;

/// <summary>
/// The snow game: dig a way from the front door to the bus stop each morning.
/// All rules live in <see cref="SnowDayGame"/>; this scene shows it and passes on input. What the mouse and the keys do is in
/// SnowMain.Input.cs, what is written on the screen in SnowHud.cs, and runs without a hand on the mouse in SnowMain.Script.cs.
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
    private SnowHud _hud = null!;
    private GameMenu _pause = null!;
    /// <summary>Something to read or choose covers the game, and it waits. The evening page covers nothing that goes on.</summary>
    private bool Covered => _pause.Open || _hud.Shown is SnowHud.Page.Intro or SnowHud.Page.Help;

    private static readonly Color OnTimeColour = new(1f, 0.80f, 0.16f), LateColour = new(1f, 0.42f, 0.28f);
    private Node3D _bus = null!;
    private GroundMarker _stopMarker = null!;
    private Label3D _stopTime = null!;
    private Phase _lastPhase;
    private SnowBlower _blower = null!;
    private readonly List<(AgentView View, Label3D Speech)> _neighbours = new();
    private readonly List<GroundMarker> _saltPatches = new();
    private static readonly Color JobColour = new(0.45f, 0.95f, 0.50f);
    private readonly List<GroundMarker> _jobTiles = new();
    private readonly List<Label3D> _jobLabels = new();
    private CanvasLayer _layer = null!;
    private LookRig _look = null!;
    /// <summary>The news that has been told: of which morning, of which home, that the first bus is gone, that Dad gets tired, what jobs are.</summary>
    private int _toldDay;
    private SnowLevel? _toldLevel;
    private bool _toldLate, _toldTired, _toldJobs;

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

    public override void _Ready()
    {
        Ui.Use(UiStyle.Snow, this);
        _look = LookRig.AddTo(this, CalmLook);

        _camera = new IsoCamera { Name = "Camera", Yaw = 215, SizeGoal = 27 };
        AddChild(_camera);

        _goalMark = GroundMarker.Create(Ui.Colours.Walk, new Vector2(0.9f, 0.9f), corner: 0.45f, fill: 0.25f, reach: 0.5f);
        AddChild(_goalMark);
        _digMark = GroundMarker.Create(new Color(0.30f, 0.62f, 1f), new Vector2(0.76f, 0.76f), corner: 0.12f, fill: 0.4f, reach: 0.5f);
        AddChild(_digMark);
        _aimMark = GroundMarker.Create(Ui.Colours.Aim, new Vector2(2.6f, 2.6f), corner: 1.3f, fill: 0.3f);
        AddChild(_aimMark);

        _hud = SnowHud.Create(Actions());
        _hud.Closed += _hud.CloseSheet;
        _hud.Slept += GoOn;
        _hud.Bought += Buy;
        ShowLevel(OS.GetCmdlineUserArgs().Contains("--level=2") ? SnowDayGame.StartAtCornerHouse() : new SnowDayGame());
        _layer = new CanvasLayer();
        AddChild(_layer);
        _layer.AddChild(_hud);
        var above = new CanvasLayer { Layer = 2 };
        AddChild(above);
        above.AddChild(_pause = new GameMenu { Help = _hud.ShowHelp });

        ReadArguments();
        if (!_scripted && !_bot) _hud.ShowIntro();
    }

    /// <summary>Shows a game: builds everything that belongs to its level, in place of the level before.</summary>
    private void ShowLevel(SnowDayGame game)
    {
        _game = _hud.Game = game;
        _world = game.World;
        game.Board.Completed += job => Say($"{job.Client} pays {job.Pay}, and a cup of cocoa gives back some energy.");
        _stage?.QueueFree();
        _stage = new Node3D { Name = "Level" };
        AddChild(_stage);

        _view = new WorldView { Name = "WorldView" };
        _stage.AddChild(_view);
        _view.Init(_world);
        _pointer = new Pointer(_world, _view);

        _dad = AgentView.Create(game.Dad, new Color(0.86f, 0.33f, 0.28f), _world, SnowOutfits.Dad);
        _stage.AddChild(_dad);
        _neighbours.Clear();
        foreach (var neighbour in game.Neighbours)
        {
            var view = AgentView.Create(neighbour, Colors.Gray, _world, SnowOutfits.Of(neighbour.Name));
            var speech = new Label3D
            {
                Position = new Vector3(0, 2.6f, 0), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true,
                Font = Ui.Bold, FontSize = 64, OutlineSize = 20, PixelSize = 0.008f,
            };
            view.AddChild(speech);
            _stage.AddChild(view);
            _neighbours.Add((view, speech));
        }
        _blower = SnowBlower.Create();
        _dad.AddChild(_blower);

        _stage.AddChild(BuildBusStop());
        var box = game.Level.Letterbox;
        _stage.AddChild(FacingRoad(SnowProps.Letterbox(), box.X + 1f, box.Z + 0.5f));
        if (game.Level.KioskFront is { } kiosk)
        {
            var front = FacingRoad(SnowProps.KioskFront(opening: kiosk.X1 - kiosk.X0 - 1), (kiosk.X0 + kiosk.X1 + 1) / 2f, kiosk.Z0 - ChunkMesher.WallHalf);
            GroundMarker.KeepOff(front); // the job tiles lie right below its counter
            _stage.AddChild(front);
        }
        _bus = SnowProps.Bus();
        _bus.RotationDegrees = new Vector3(0, 90, 0); // drives towards +X
        _bus.Visible = false;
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
        _lastPhase = game.Phase;
        _aiming = false;
    }

    /// <summary>Leaves the day-end screen: the next morning, perhaps in a new home.</summary>
    private void GoOn()
    {
        var next = _game.GoOn();
        if (next != _game) ShowLevel(next);
    }

    /// <summary>Puts a model, which faces +Z, on the ground so that it faces the main road.</summary>
    private static Node3D FacingRoad(Node3D model, float x, float z)
    {
        model.Position = new Vector3(x, 1, z);
        model.RotationDegrees = new Vector3(0, 180, 0);
        return model;
    }

    private Node3D BuildBusStop()
    {
        var root = new Node3D { Name = "BusStop" };
        var sign = _game.Level.BusStopSign;
        root.AddChild(FacingRoad(SnowProps.BusShelter(), sign.X + 0.5f, sign.Z + 1.45f));
        root.AddChild(FacingRoad(SnowProps.BusSign(), sign.X - 1.6f, sign.Z + 1.2f));

        // Marks the cells that count as "at the bus stop", with the time of the next bus floating above the arrow.
        _stopMarker = GroundMarker.Create(OnTimeColour, new Vector2(3, 2), arrowHeight: 2.8f);
        _stopMarker.Position = new Vector3(sign.X + 0.5f, sign.Y, sign.Z);
        root.AddChild(_stopMarker);
        _stopTime = new Label3D
        {
            Position = StopArrowPosition + new Vector3(0, 1.1f, 0),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = true,
            Font = Ui.Bold,
            FontSize = 96,
            OutlineSize = 28,
            PixelSize = 0.009f,
        };
        root.AddChild(_stopTime);
        return root;
    }

    private Vector3 StopArrowPosition => new(_game.Level.BusStopSign.X + 0.5f, 4.2f, _game.Level.BusStopSign.Z);

    private void UpdateBusStop()
    {
        // The bus comes from the left end of the road and leaves at the right one.
        double? position = _game.Weekend ? null : BusService.Position(_game.Clock);
        _bus.Visible = position != null && _game.Phase != Phase.DayEnd;
        if (position is { } p)
        {
            float stop = _game.Level.BusStop.X + 0.5f;
            float distance = p < 0 ? stop + SnowProps.BusLength / 2 : _game.Level.SizeX - stop + SnowProps.BusLength / 2;
            _bus.Position = new Vector3(stop + (float)p * distance, 1f, _game.Level.BusStop.Z - 1.9f);
        }

        if (_game.Phase != _lastPhase && _game.Phase == Phase.Waiting) _camera.CenterOn(StopArrowPosition with { Y = 1 });
        _lastPhase = _game.Phase;

        // No bus, no marker.
        _stopMarker.Visible = _stopTime.Visible = !_game.Weekend;
        var colour = _game.Late ? LateColour : OnTimeColour;
        _stopMarker.Color = colour;
        _stopMarker.Reach = SnowDepth(_game.Level.BusStopSign, -1, 1, -1, 0) + 0.25f;
        _stopTime.Modulate = colour;
        _stopTime.Text = $"Bus {SnowDayGame.FormatClock(_game.NextBus)}";
    }

    public override void _PhysicsProcess(double delta)
    {
        for (int i = 0; i < _speed && !Covered; i++) Advance();
    }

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
        _warningTime -= delta;
        _eveningTime = _game.Phase == Phase.DayEnd ? _eveningTime + delta : 0;
        PressKeys();
        UpdateCut();
        UpdatePointer();
        ClickPoint();
        UpdatePages();
        UpdateNews();
        UpdateBusStop();
        UpdateGadgets();
        UpdateJobs();
        foreach (var (view, speech) in _neighbours)
        {
            view.Visible = !_view.IsHidden(view.Agent.Cell);
            speech.Text = _game.SaidBy(view.Agent) ?? "";
        }
        UpdateWeather();
        _dad.Visible = !_view.IsHidden(_game.Dad.Cell) && !(_game.Phase == Phase.Riding || _game.Summary?.Bus != null);
        TakePicture();
    }

    /// <summary>The evening has its page, unless the help or the menu is in front of it.</summary>
    private void UpdatePages()
    {
        bool evening = _game.Phase == Phase.DayEnd;
        if (evening && _hud.Shown == SnowHud.Page.None && !_pause.Open) _hud.ShowEvening();
        else if (!evening && _hud.Shown == SnowHud.Page.Evening) _hud.CloseSheet();
    }

    /// <summary>Tells what a new morning brings, once it can be read, and the few things that are good to know the first time.</summary>
    private void UpdateNews()
    {
        if (_game.Phase != Phase.Morning || Covered) return;
        if (_toldDay != _game.Day)
        {
            _toldLate = _game.Late;
            var news = new List<string>();
            if (_game.Level != _toldLevel)
            {
                if (_toldLevel != null) news.Add($"A new home: {_game.Level.Name.ToLowerInvariant()}.");
                if (_game.Level.Hint != "") news.Add($"{_game.Level.Hint}.");
            }
            if (_game.Weather != Weather.Calm) news.Add($"{SnowHud.Describe(_game.Weather)}.");
            if (_game.Day == 1) news.Add("Click the deep snow outside the front door to shovel it.");
            if (!_toldJobs && _game.Board.Jobs.FirstOrDefault() is { } first)
            {
                _toldJobs = true;
                news.Add($"{first.Client} would pay for help. {Ui.Key(JobKeys[0].ToString())} promises it.");
            }
            (_toldDay, _toldLevel) = (_game.Day, _game.Level);
            if (news.Count > 0) Say(string.Join("\n", news));
        }
        if (_game.Late && !_toldLate)
        {
            _toldLate = true;
            Say($"The {SnowDayGame.FormatClock(SnowDayGame.WorkStart)} bus is gone. The next one comes at {SnowDayGame.FormatClock(_game.NextBus)}.");
        }
        if (!_toldTired && _game.Energy < 3 * _game.ScoopCost)
        {
            _toldTired = true;
            Say("Dad is getting tired. Go back indoors and rest.");
        }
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

    /// <summary>Deepest snow in the columns around a cell, measured from the bottom of the cell.</summary>
    private float SnowDepth(Int3 cell, int x0, int x1, int z0, int z1)
    {
        float depth = 0;
        for (int x = x0; x <= x1; x++)
        for (int z = z0; z <= z1; z++)
            depth = Mathf.Max(depth, SnowTop(cell + new Int3(x, 0, z)) - cell.Y);
        return depth;
    }

    /// <summary>Marks the cells the jobs still need cleared, with the client's name above them.</summary>
    private void UpdateJobs()
    {
        var jobs = _game.Phase == Phase.Morning ? _game.Board.Jobs.Where(SnowHud.IsOpen).ToList() : [];
        var left = jobs.SelectMany(j => j.Place.Where(c => !j.IsCellDone(c))).ToList();
        while (_jobTiles.Count < left.Count)
        {
            var tile = GroundMarker.Create(JobColour, new Vector2(0.8f, 0.8f), corner: 0.15f);
            _jobTiles.Add(tile);
            AddChild(tile);
        }
        for (int i = 0; i < _jobTiles.Count; i++)
        {
            _jobTiles[i].Visible = i < left.Count;
            if (i >= left.Count) continue;
            _jobTiles[i].Position = new Vector3(left[i].X + 0.5f, left[i].Y, left[i].Z + 0.5f);
            _jobTiles[i].Reach = SnowDepth(left[i], 0, 0, 0, 0) + 0.25f;
        }
        while (_jobLabels.Count < jobs.Count)
        {
            var label = new Label3D
            {
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true,
                Font = Ui.Bold, FontSize = 80, OutlineSize = 24, PixelSize = 0.008f, Modulate = JobColour,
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
        var inside = new Rect2(Vector2.Zero, GetViewport().GetVisibleRect().Size).Grow(-40);
        var away = new List<(string, Vector2)>();
        for (int i = 0; i < jobs.Count; i++)
        {
            var at = _camera.UnprojectPosition(_jobLabels[i].Position);
            _jobLabels[i].Visible = inside.HasPoint(at);
            if (!_jobLabels[i].Visible) away.Add((jobs[i].Client, at));
        }
        _hud.PointOut(away);
    }

    private void UpdateWeather() => _look.Look = _game.Weather switch
    {
        Weather.Blizzard => BlizzardLook,
        Weather.Thaw => ThawLook,
        _ => CalmLook,
    };

    /// <summary>Shows where salt is working and which tool Dad holds.</summary>
    private void UpdateGadgets()
    {
        _dad.Tool = _game.UsingBlower ? HeldTools.PushBar : HeldTools.Shovel;
        _blower.Visible = _game.UsingBlower;
        var ahead = _dad.Position + _dad.Basis.Z * SnowBlower.Ahead;
        var under = new Int3(Mathf.FloorToInt(ahead.X), _game.Dad.Cell.Y, Mathf.FloorToInt(ahead.Z));
        _blower.Ride(SnowTop(under) - _dad.Position.Y, (float)GetProcessDeltaTime());
        while (_saltPatches.Count < _game.Salted.Count)
        {
            var patch = GroundMarker.Create(new Color(0.15f, 0.75f, 0.80f), new Vector2(2.6f, 2.6f), corner: 1.3f, fill: 0.45f);
            _saltPatches.Add(patch);
            AddChild(patch);
        }
        for (int i = 0; i < _saltPatches.Count; i++)
        {
            _saltPatches[i].Visible = i < _game.Salted.Count;
            if (i >= _game.Salted.Count) continue;
            var spot = _game.Salted[i];
            _saltPatches[i].Position = new Vector3(spot.Cell.X + 0.5f, spot.Cell.Y, spot.Cell.Z + 0.5f);
            _saltPatches[i].Reach = SnowDepth(spot.Cell, -1, 1, -1, 1) + 0.25f;
        }
    }

    /// <summary>Indoors, hide the roof and lower the walls so Dad stays visible.</summary>
    private void UpdateCut() => _look.Indoors = _view.OpenBuildingAround(_game.Dad.Cell, _lowWalls);
}
