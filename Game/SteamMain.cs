using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Sim;
using Steam;

/// <summary>
/// The steam game on the screen: <c>godot-mono --path Game steam.tscn</c>. All rules are in the library <c>Steam/</c>; this shows a <see cref="SteamGame"/> and passes on what the
/// player does. Mouse and keys are in SteamMain.Input.cs, scripted runs in SteamMain.Script.cs, everything written on the screen in <see cref="SteamHud"/>.
/// </summary>
public partial class SteamMain : Node3D
{
    private string _savePath = "user://steam.save", _journalPath = "user://steam-journal.txt";
    private string MorningPath => _savePath.Replace(".save", "-morning.save");

    private SteamGame _game = null!;
    private Simulation _sim = null!;
    /// <summary>Everything that belongs to the game on show; a load or a new beginning replaces it.</summary>
    private Node3D _stage = null!;
    private EntityView _things = null!;
    private PipeView _pipes = null!;
    private MachineView _machines = null!;
    private SteamView _steam = null!;
    private static readonly Vector3[] Lamps = { new(2.6f, 3, 3.6f), new(3.4f, 1, 13.4f), new(15.5f, 1, 9.5f), new(23.5f, 1, 14.6f), new(26.2f, 1, 3.9f) };
    private BeltView _belts = null!;
    private BlastView _blasts = null!;
    private BuildCursor _cursor = null!;
    private SteamMarks _marks = null!;
    private Pointer _pointer = null!;
    private IsoCamera _camera = null!;
    private CanvasLayer _layer = null!;
    private SteamHud _hud = null!;
    private TagLayer _tags = null!;
    private GameMenu _pause = null!;
    private SteamJournal _journal = null!;
    private readonly List<AgentView> _people = new();
    private readonly List<Tag> _machineTags = new();
    /// <summary>Crowns that have just come in, rising over whoever paid them.</summary>
    private readonly List<(Vector3 At, double Age)> _coins = new();
    private readonly Dictionary<Customer, long> _paid = new();

    private int _speed = 1;
    private bool _paused, _byPlayer, _pageShown, _hadCoin;
    private double _words;
    private Advice _advice = new("", "");
    private double _pointed3;

    /// <summary>Something to read covers the works, and they wait.</summary>
    private bool Covered => _hud.SheetShown || _pause.Open;
    private bool Still => _paused || Covered || _frozen;

    public override void _Ready()
    {
        Ui.Use(UiStyle.Steam, this);
        LookRig.AddTo(this, SteamHall.Light);
        SteamHall.AddMaterials(MaterialTables.CreateFlammable()); // for how brick and tile are laid; the colours stand in the level
        _camera = new IsoCamera { Name = "Camera" };
        AddChild(_camera);
        _layer = new CanvasLayer();
        AddChild(_layer);
        var above = new CanvasLayer { Layer = 2 };
        AddChild(above);
        above.AddChild(_pause = new GameMenu { Save = QuickSave, Load = () => Load(_savePath), HasSave = () => SaveFile.Exists(_savePath), Help = () => _hud.ShowHelp(), Restart = () => BeginAnew(), RestartAsks = true });
        ReadArguments();
        _journal = new SteamJournal(_journalPath);
        BeginAnew(intro: !_scripted);
    }

    public override void _ExitTree() => _journal.Dispose();

    private void LookAtAll() => (_camera.Yaw, _camera.Target, _camera.SizeGoal, _camera.Size) = (20, new Vector3(12.6f, 2, 9.4f), 17, 17);

    private void BeginAnew(bool intro = true)
    {
        Begin(new SteamGame());
        LookAtAll();
        _journal.Write(_game, "begin");
        SaveFile.Write(MorningPath, _game.Save);
        if (intro) _hud.ShowIntro();
    }

    /// <summary>Shows a game in place of the one there was.</summary>
    private void Begin(SteamGame game)
    {
        (_game, _sim) = (game, game.Sim);
        _stage?.QueueFree();
        foreach (var child in _layer.GetChildren()) child.QueueFree();
        _stage = new Node3D { Name = "Stage" };
        AddChild(_stage);

        var view = new WorldView { Name = "WorldView" };
        _stage.AddChild(view);
        view.Init(game.World);
        _people.Clear();
        _things = new EntityView { Name = "Things" };
        _stage.AddChild(_things);
        var models = EntityModels.CreateDefault(Furnishing.Boiler);
        PlantModels.Register(models);
        SteamProps.Register(models, pumpFeeds: true); // it takes its steam from the boiler that it feeds
        _things.Init(game.World, view, models, id => _people.FirstOrDefault(v => v.Agent.Id == id)?.Hand);
        _pointer = new Pointer(game.World, view) { People = _people, Things = _things };

        var puffs = SoftPuffs.Create(420);
        _stage.AddChild(puffs);
        _stage.AddChild(_pipes = PipeView.Create(_sim, view, puffs, SteamProps.Pipes));
        _stage.AddChild(_machines = MachineView.Create(_sim, _things, _pipes, puffs));
        _stage.AddChild(SteamScenery.Washhouse());
        foreach (var at in Lamps)
        {
            var lamp = SteamHall.LampPost();
            lamp.Position = at;
            _stage.AddChild(lamp);
        }
        _stage.AddChild(_steam = SteamView.Create(game.Sim, _things, _pipes, puffs));
        _stage.AddChild(_blasts = BlastView.Create(_sim, _camera));
        _stage.AddChild(FlightView.Create(_sim, _things));
        _stage.AddChild(FireView.Create(_sim, view));
        _stage.AddChild(_belts = BeltView.Create(_sim, _machines.MeshOf));
        var gas = new GasView { Name = "Gas" };
        _stage.AddChild(gas);
        gas.Init(game.World, view);
        _stage.AddChild(_marks = SteamMarks.Create(game));
        _cursor = BuildCursor.Create(_sim, _things, _pipes, _belts, _pointer);
        _cursor.TitleOf = SteamDefs.Title;
        _stage.AddChild(_cursor);

        _layer.AddChild(_tags = new TagLayer { Left = SteamHud.LeftWidth });
        _hud = SteamHud.Create(game);
        (_hud.Actions, _hud.Paces) = (Actions(), Paces());
        _hud.DoAsked += DoNext;
        _hud.ShowAsked += ShowNext;
        _hud.SignAsked += Sign;
        _hud.CustomerClicked += c => { _selected = game.Find(c.Name); GoTo(c.Def.Cell); };
        _hud.SetChosen += Choose;
        _hud.PieceChosen += name => { _marks.Shown = null; _cursor.Choose(name); };
        _layer.AddChild(_hud);
        _cursor.Said += text => { _hud.Say(text); _journal.Write(_game, "said", text); };

        game.News += OnNews;
        game.Paid += OnPaid;
        _paid.Clear();
        _coins.Clear();
        (_selected, _pageShown, _words, _speed, _paused) = (null, false, 0, 1, false);
        foreach (var agent in _sim.Agents) AddPerson(agent);
    }

    private void AddPerson(Agent agent)
    {
        var coat = new Color(0.40f, 0.20f, 0.16f);
        var outfit = Outfits.Plain(coat) with { Hat = HatStyle.FlatCap, HatColor = coat.Darkened(0.45f), Gloves = new Color(0.40f, 0.30f, 0.20f), Trousers = new(0.24f, 0.22f, 0.22f) };
        var view = AgentView.Create(agent, coat, _game.World, outfit);
        _stage.AddChild(view);
        _people.Add(view);
    }

    // ---- what the game tells ----

    private void OnNews(SteamNews news)
    {
        _hud.Say(news.Text);
        _journal.Write(_game, news.Bad ? "trouble" : "news", news.Text);
        if (!_byPlayer) SlowDown(news.Text);
    }

    /// <summary>For anything new time goes at its normal pace again, whether good or bad: otherwise it would give away what is bad.</summary>
    private void SlowDown(string why)
    {
        if (_speed == 1) return;
        _speed = 1;
        _journal.Write(_game, "speed", $"1, for: {why}");
    }

    private void OnPaid(Customer c, long cents)
    {
        long before = _paid.GetValueOrDefault(c), now = before + cents;
        if (!_hadCoin) _journal.Write(_game, "first coin", c.Name);
        _hadCoin = true;
        _paid[c] = now;
        if (now / 100 == before / 100) return;
        _coins.Add((new Vector3(c.Def.Cell.X + 1, c.Def.Cell.Y + 1.6f, c.Def.Cell.Z + 0.5f), 0));
    }

    // ---- what the player does ----

    /// <summary>Does something for the player: news that come of it are no surprise and do not slow time down. Says why if it cannot be done.</summary>
    private bool Act(string what, Func<Reason> act)
    {
        _byPlayer = true;
        var not = act();
        _byPlayer = false;
        _journal.Write(_game, not.IsNone ? "act" : "refused", not.IsNone ? what : $"{what}: {BuildCursor.Why(not)}");
        if (!not.IsNone) _hud.Say($"{what}: {BuildCursor.Why(not)}");
        _words = 0;
        return not.IsNone;
    }

    private void DoNext()
    {
        if (_advice.Do is { } act) Act(_advice.Title, act);
        else _hud.Say("There is nothing to do just now but to wait, or to choose for yourself");
    }

    private void ShowNext()
    {
        if (_advice.Where is not { } at) return;
        GoTo(at);
        _pointed3 = 5;
        if (_game.World.Entities.At(at).FirstOrDefault(e => _sim.Machines.Of(e) != null) is { } thing) _selected = thing;
    }

    private void GoTo(Int3 cell)
    {
        var at = new Vector3(cell.X + 0.5f, cell.Y, cell.Z + 0.5f);
        // Whoever sees it already keeps the view, and with it the boiler.
        var room = new Rect2(Vector2.Zero, GetViewport().GetVisibleRect().Size).Grow(-60);
        if (room.HasPoint(_camera.UnprojectPosition(at)) && !_hud.Panels().Any(p => p.At.Grow(30).HasPoint(_camera.UnprojectPosition(at)))) return;
        _camera.CenterOn(at);
    }

    private void Sign(Customer c) => Act($"Sign {c.Def.Title.ToLowerInvariant()}", () => _game.Accept(c));

    /// <summary>Shows the places of a set, or takes them away again.</summary>
    private void Choose(SetDef set)
    {
        while (_cursor.Cancel()) { }
        _marks.Shown = _marks.Shown == set ? null : set;
        _words = 0;
        _journal.Write(_game, "choose", _marks.Shown?.Name ?? "nothing");
        if (_marks.Shown != null && _game.NextOf(set) is { } next) GoTo(next.Corners[0]);
    }

    private void PlaceNext()
    {
        if (_marks.Shown is not { } set || _game.NextOf(set) is not { } piece) return;
        string what = SteamDefs.Title(piece.Thing);
        if (!Act($"The {what}", () => _game.Place(set))) return;
        if (_game.IsWaiting(set)) _hud.Say($"{_sim.Agents.FirstOrDefault()?.Name ?? "Somebody"} steps aside first");
        if (_game.IsBuilt(set)) _marks.Shown = null;
    }

    // ---- days ----

    private void NextDay()
    {
        _hud.CloseSheet();
        _pageShown = false;
        _game.NextMorning();
        _speed = 1;
        _journal.Write(_game, "morning", $"purse {_game.Purse.Crowns:0.00}");
        SaveFile.Write(MorningPath, _game.Save);
        _words = 0;
    }

    private void ShowEndOfDay()
    {
        _pageShown = true;
        while (_cursor.Cancel()) { }
        _journal.Write(_game, _game.Phase == SteamPhase.Lost ? "lost" : _game.Done ? "page, done" : "page",
            FormattableString.Invariant($"purse {_game.Purse.Crowns:0.00}; ") + string.Join("; ", _game.Page.Sold.Select(s => $"{s.Title} {s.Share / 10} %")) + "; mood " + string.Join("/", _game.Customers.Where(c => c.Signed).Select(c => c.Mood)));
        if (_game.Phase == SteamPhase.Lost) _hud.ShowLost(() => Load(MorningPath), () => BeginAnew());
        else _hud.ShowPage(NextDay);
    }

    // ---- saving ----

    private bool QuickSave()
    {
        bool done = SaveFile.Write(_savePath, _game.Save);
        _hud.Say(done ? "Saved. F9 comes back to here" : "The game could not be saved");
        return done;
    }

    private void Load(string path)
    {
        if (!SaveFile.Exists(path))
        {
            _hud.Say("There is no save yet (F5)");
            return;
        }
        try
        {
            var game = new SteamGame();
            using var memory = new MemoryStream(Godot.FileAccess.GetFileAsBytes(path));
            game.Load(memory);
            Begin(game);
            _journal.Write(_game, "loaded");
            _hud.Say("Loaded");
        }
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            GD.PrintErr($"{path}: {e.Message}");
            _pause.Tell("Not loaded", "That save is damaged or from another version.");
        }
    }

    // ---- per frame ----

    public override void _PhysicsProcess(double delta)
    {
        if (Still) return;
        for (int i = 0; i < _speed && _game.Phase == SteamPhase.Day; i++)
        {
            _bot?.Act(_game);
            _game.Step();
        }
    }

    public override void _Process(double delta)
    {
        bool still = Still || _game.Phase != SteamPhase.Day;
        float pace = still ? 0 : _speed;
        const int every = Simulation.MaterialInterval;
        float between = Mathf.Min(1, (_sim.Tick % every + (still ? 0 : _speed * (float)Engine.GetPhysicsInterpolationFraction())) / every);
        (_pipes.Pace, _machines.Pace, _belts.Pace, _blasts.Pace) = (pace, pace, pace, pace);
        _steam.Pace = pace;
        (_machines.Between, _steam.Between, _belts.Between) = (between, between, between);
        foreach (var agent in _sim.Agents)
            if (_people.All(v => v.Agent != agent)) AddPerson(agent);
        if (_game.Phase != SteamPhase.Day && !_pageShown) ShowEndOfDay();

        UpdateHover();
        if ((_words -= delta) <= 0)
        {
            _words = 0.2;
            var advice = _game.Advise();
            if (advice.Title != _advice.Title) _journal.Write(_game, "advice", advice.Title);
            _advice = advice;
            _hud.Advise(advice);
            _hud.Status();
            _hud.Shop(_marks.Shown, _cursor.Tool == BuildTool.Build ? _cursor.Def!.Name : "");
            _hud.About(SheetOf(_selected), _selected is { Alive: true } e ? HandlesOf(e) : Array.Empty<SteamHud.Handle>());
            _machineTags.Clear();
            _machineTags.AddRange(_machines.Tags());
            foreach (var c in _game.Customers) _machineTags.Add(SignOf(c));
        }
        _tags.Tags.Clear();
        if ((_pointed3 -= delta) > 0 && _advice.Where is { } at) _tags.Tags.Add(new(new Vector3(at.X + 0.5f, at.Y + 1.5f, at.Z + 0.5f), "here", Ui.Colours.Accent, 2));
        if (_marks.Shown is { } set && _marks.Top is { } top && _game.NextOf(set) is { } piece)
        {
            int cost = _game.CostOf(piece);
            bool can = _game.Purse.Free >= cost;
            _tags.Tags.Add(new(top, $"{SteamDefs.Title(piece.Thing)}, {(can ? $"{cost} crowns" : $"{cost - _game.Purse.Free} crowns short")}", can ? Ui.Colours.Accent : Ui.Colours.Warn, 2));
        }
        for (int i = _coins.Count - 1; i >= 0; i--)
        {
            var (from, age) = _coins[i];
            _coins[i] = (from, age += delta);
            if (age > 1.4) _coins.RemoveAt(i);
            else _tags.Tags.Add(new(from + Vector3.Up * (float)(0.7 + age * 0.8), "+ 1", Ui.Colours.Accent, 2));
        }
        _tags.Tags.AddRange(_cursor.Tags);
        _tags.Tags.AddRange(_machineTags);
        RunAutomation();
    }

    /// <summary>What hangs over a customer.</summary>
    private Tag SignOf(Customer c)
    {
        var size = _game.World.EntityDefs[c.Def.Type].Size;
        var at = new Vector3(c.Def.Cell.X + size.X / 2f, c.Def.Cell.Y + 1.7f, c.Def.Cell.Z + size.Z / 2f);
        if (!c.Signed) return _game.IsOffered(c) ? new(at, $"{c.Def.Title}: wants to sign", Ui.Colours.Accent, 2) : new(at, c.Def.Title, Ui.Colours.Dim with { A = 0.8f }, 0);
        string how = _game.Clock.Paused ? ": waits for steam" : c.Service switch { Service.Well => "", Service.Short or Service.Badly => $": {c.Share / 10} %", Service.Away => ": gone for today", Service.CutOff => ": cut off", _ => ": closed" };
        return new(at, c.Def.Title + how, SteamHud.ColourOf(c.Service), c.Service is Service.Short or Service.Badly or Service.Away ? 2 : 1);
    }
}
