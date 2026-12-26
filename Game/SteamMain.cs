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
    /// <summary>Which level is played: `--level=name`.</summary>
    private string _level = "steam-yard";
    private bool _levelGiven;
    /// <summary>The works there are to run, each with a level and saves of its own.</summary>
    private static readonly (string Level, string Title, string About)[] Works =
    [
        ("steam-yard", "The yard", "An old boiler, one engine, and neighbours who buy its power one after the other. Begin here: it shows what there is to know."),
        ("steam-mill", "Monday morning", "The engine house of a cotton mill, three floors high and narrow. The mill pays for even speed, and you decide on which floor the big machines stand. It takes six days: the yard is the better beginning."),
    ];
    private string _slot = "";
    private string MorningPath => _savePath.Replace(".save", "-morning.save");

    private SteamGame _game = null!;
    private Simulation _sim = null!;
    /// <summary>Everything that belongs to the game on show; a load or a new beginning replaces it.</summary>
    private Node3D _stage = null!;
    private EntityView _things = null!;
    private PipeView _pipes = null!;
    private MachineView _machines = null!;
    private SteamView _steam = null!;
    private BeltView _belts = null!;
    private BlastView _blasts = null!;
    private SoundStage _sounds = null!;
    private PlantVoices _voices = null!;
    private StreetLife _life = null!;
    private Feast _feast = null!;
    private MillFloors _floors = null!;
    /// <summary>When the alarm bell last rang, in ms.</summary>
    private ulong _rung;
    private readonly List<Warning> _warnings = new();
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
    /// <summary>So many steps in place of one, for hours in which all is well: one of them in some two seconds. Every step is reckoned as at any other pace, and it stops at the first new card with something to do.</summary>
    private const int UntilNeeded = 16;
    /// <summary>Promises that run just now, to see when one begins.</summary>
    private int _rushes;
    /// <summary>The cards the player ran on past with it, and when.</summary>
    private readonly Dictionary<string, (int Day, long Tick)> _passed = new();
    /// <summary>What is seen and heard goes no faster than this.</summary>
    private int Shown => Math.Min(_speed, 4);
    /// <summary>When the great order was kept, in real milliseconds; 0 for not yet.</summary>
    private ulong _wonAt;
    private bool _paused, _byPlayer, _pageShown, _hadCoin;
    private double _words;
    private readonly AdviceCard _card = new();
    private Advice _advice = new("", "");
    private ulong _advisedAt;
    private double _pointed3;

    /// <summary>Something to read covers the works, and they wait.</summary>
    private bool Covered => _hud.SheetShown || _pause.Open;
    private bool Still => _paused || Covered || _frozen;

    public override void _Ready()
    {
        Ui.Use(UiStyle.Steam, this);
        AddChild(Daylight.Create(LookRig.AddTo(this, SteamHall.Light), () => _game?.Clock.TimeOfDay ?? SteamGame.Dawn));
        SteamHall.AddMaterials(MaterialTables.CreateFlammable()); // for how brick and tile are laid; the colours stand in the level
        _camera = new IsoCamera { Name = "Camera" };
        AddChild(_camera);
        _layer = new CanvasLayer();
        AddChild(_layer);
        var above = new CanvasLayer { Layer = 2 };
        AddChild(above);
        above.AddChild(_pause = new GameMenu { Save = QuickSave, Load = () => Load(_savePath), HasSave = () => SaveFile.Exists(_savePath), Help = () => _hud.ShowHelp(), Restart = () => ChooseWorks(back: true), RestartAsks = true, RestartText = "Start again, or the other level" });
        ReadArguments();
        _journal = new SteamJournal(_journalPath);
        if (_scripted || _levelGiven) BeginAnew(intro: !_scripted);
        else
        {
            BeginAnew(intro: false);
            ChooseWorks(back: false);
        }
    }

    /// <summary>The first page: which of the works to run.</summary>
    /// <param name="back">Something is being played, and one may also stay there.</param>
    private void ChooseWorks(bool back) => _hud.ShowWorks(back ? () =>
    {
        _hud.CloseSheet();
        if (_pageShown) ShowEndOfDay();
    } : null, () => GetTree().ChangeSceneToFile(StartScreen.Path), Works.Select(w => (w.Title, w.About, SaveFile.Exists(PathsOf(w.Level).Save), (Action)(() => Enter(w.Level)))).ToArray());

    private void Enter(string level)
    {
        if (level != _level)
        {
            _level = level;
            (_savePath, _journalPath) = PathsOf(level);
            _journal.Dispose();
            _journal = new SteamJournal(_journalPath);
        }
        BeginAnew();
    }

    /// <summary>A save belongs to one level and, if there is one, to one slot.</summary>
    private (string Save, string Journal) PathsOf(string level)
    {
        string name = (level == Works[0].Level ? "" : $"-level-{level["steam-".Length..]}") + (_slot == "" ? "" : "-" + _slot);
        return ($"user://steam{name}.save", $"user://steam-journal{name}.txt");
    }

    public override void _ExitTree() => _journal.Dispose();

    private bool IsHouse => _level == "steam-mill";

    private void LookAtAll() => (_camera.Yaw, _camera.Target, _camera.SizeGoal, _camera.Size) = IsHouse ? (20, new Vector3(10.0f, 6.9f, 8.5f), 27.5f, 27.5f) : (20, new Vector3(10.6f, 2, 9.0f), 15, 15);

    private void BeginAnew(bool intro = true)
    {
        Begin(new SteamGame(_level));
        LookAtAll();
        _journal.Write(_game, "begin");
        KeepMorning();
        if (intro) _hud.ShowIntro(SaveFile.Exists(_savePath) ? () => Load(_savePath) : null);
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
        SteamCoalStore.Register(models);
        SteamProps.Register(models, pumpFeeds: true); // it takes its steam from the boiler that it feeds
        _things.Init(game.World, view, models, id => _people.FirstOrDefault(v => v.Agent.Id == id)?.Hand);
        _pointer = new Pointer(game.World, view) { People = _people, Things = _things };

        var puffs = SoftPuffs.Create(420);
        puffs.Wind = SteamScenery.Wind;
        _stage.AddChild(puffs);
        _stage.AddChild(_pipes = PipeView.Create(_sim, view, puffs, SteamProps.Pipes));
        _stage.AddChild(_machines = MachineView.Create(_sim, _things, _pipes, puffs));
        _machines.FullAt["box"] = SteamGame.CoalAtDawn;
        _stage.AddChild(IsHouse ? SteamScenery.MillHouse(2, 21, 1, 16, SteamScenery.MillStoreys, game.Customers.Select(c => c.Def.Cell.X + 0.5f).ToArray(),
            outletHigh: 11, stairs: [new(3, 11, 1, 5, 11), new(13, 21, 5, 9, 6)], line: (5, 18, 11.5f, 2.5f),
            floors: game.Customers.Count, served: i => game.Customers[i] is { Signed: true, Open: true, Away: false } c ? c.Share / 1000f : 0,
            dial: new(game.Customers.Max(c => c.Breaks), () => game.ShaftTurns, () => game.ThreadsStrain),
            broken: i => game.Customers[i].Broken, riser: (17.5f, 7.5f), taps: game.Find("town_2") is { } tap ? [new(tap.Cell.X + 0.5f, tap.Cell.Y, tap.Cell.Z + 0.5f)] : null) : SteamScenery.EngineYard(2, 19, 3, 16));
        if (!IsHouse) _stage.AddChild(SteamGoods.Create(game, SteamScenery.GoodsBeside()));
        _stage.AddChild(SteamScenery.Worn(game));
        float Hour() => game.Clock.TimeOfDay / 3600f;
        float Pace() => Still || game.Phase != SteamPhase.Day ? 0 : Shown;
        if (_stage.FindChild("MillWindows", true, false) is MillWindows mill) mill.Paused = () => Pace() == 0;
        _stage.AddChild(_life = IsHouse ? SteamScenery.MillLife(Hour, Pace) : SteamScenery.YardLife(Hour, Pace));
        bool Won() => game.Done || game.OrderIsKept;
        IEnumerable<Vector3> Whistles() => game.Of("boiler").Where(m => !m.Broken && m.Entity != null).Select(m => new Vector3(m.Entity!.Cell.X + 1.4f, m.Entity.Cell.Y + 1.2f, m.Entity.Cell.Z + 0.7f));
        _stage.AddChild(_feast = IsHouse ? SteamScenery.MillFeast(Won, puffs, Whistles) : SteamScenery.YardFeast(Won, puffs, Whistles));
        if (!IsHouse) _stage.AddChild(SteamScenery.YardLamps());
        if (!IsHouse) _stage.AddChild(PipePosts.Create(_sim, "steam_pipe", "wrapped_steam_pipe")); // in the mill they run along walls and floors
        _stage.AddChild(_steam = SteamView.Create(game.Sim, _things, _pipes, puffs));
        _stage.AddChild(_blasts = BlastView.Create(_sim, _camera));
        _sounds = SoundStage.AddTo(_stage, _camera);
        _voices = new PlantVoices(_sim, (voice, machine, at) => _sounds.Add(voice, machine, new Vector3(at.X + 0.5f, at.Y + 0.5f, at.Z + 0.5f)), _sounds.Hall.Remove) { Drawn = _machines.TurnOf };
        _voices.VoiceOf[LargeMachines.Upright] = _voices.VoiceOf[SteamDefs.SmallEngine] = _voices.VoiceOf[SteamDefs.NewEngine] = "steam_engine";
        _floors = new MillFloors(game, (voice, source, at) => _sounds.Add(voice, source, new Vector3(at.X, at.Y, at.Z)));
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
        _hud.DoAsked += () => DoNext("button");
        _hud.ChoiceAsked += place =>
        {
            if (Time.GetTicksMsec() - _advisedAt < 500 || _advice.Or is not { } or || place >= or.Count) return; // the card has only just changed
            Act($"{_advice.Title} {or[place].Label}", or[place].Do, "button");
        };
        _hud.RushAnswered += (c, yes) => Act(yes ? "Promise" : "Decline", () => _game.Answer(c, yes));
        _hud.ShowAsked += ShowNext;
        _hud.SignAsked += Sign;
        _hud.CustomerClicked += c => { _selected = game.Find(c.Name); GoTo(c.Def.Cell); };
        _hud.SetChosen += Choose;
        _hud.HandAsked += () => Act("A second hand", _game.Hire);
        _hud.PieceChosen += name => { _marks.Shown = null; _cursor.Choose(name); };
        _layer.AddChild(_hud);
        _cursor.Said += text => { _hud.Say(text); _journal.Write(_game, "said", text); };

        game.News += OnNews;
        game.Paid += OnPaid;
        game.RushDone += (c, cents) => _feast.Shower(new(c.Def.Cell.X + 0.5f, c.Def.Cell.Y + 1.2f, c.Def.Cell.Z + 0.6f), 40 + (int)Math.Min(260, cents / 25));
        _paid.Clear();
        _coins.Clear();
        _card.Done();
        _passed.Clear();
        _rushes = game.Wishes.Count(w => w.State == RushState.On);
        (_selected, _pageShown, _words, _speed, _paused) = (null, false, 0, 1, false);
        foreach (var agent in _sim.Agents) AddPerson(agent);
    }

    private void AddPerson(Agent agent)
    {
        var view = AgentView.Create(agent, new Color(0.40f, 0.20f, 0.16f), _game.World, SteamCrew.Of(agent.Name));
        _stage.AddChild(view);
        _people.Add(view);
    }

    // ---- what the game tells ----

    /// <summary>Blows of water still to be heard, and when the next one comes.</summary>
    private int _blows;
    private ulong _blowAt;

    private void StrikeOn()
    {
        if (_blows == 0 || Time.GetTicksMsec() < _blowAt) return;
        // Water in the cylinder, as in an engine that gets wet steam: the hard knock of iron is that of a loose bearing, and players learn to tell the two apart.
        _sounds.Ring("engine_slug", 1);
        (_blows, _blowAt) = (_blows - 1, Time.GetTicksMsec() + 480);
    }

    private void OnNews(SteamNews news)
    {
        // News without words: something can be heard that the player knows. Time slows down, and the ear has some seconds before the eye is told.
        // The words of the win stand for some seconds, whatever else happens in them: it is in the journal, and what is dangerous stands on the card.
        if (news.Great)
        {
            _wonAt = Time.GetTicksMsec();
            _hud.Cheer();
        }
        // An offer has its Yes and No in the row at once, so the card with the sums may not come seconds later: neither it nor the win waits until the last one has been read.
        if (news.Great || news.Calls) _card.Done();
        if (news.Text != "" && (news.Great || _wonAt == 0 || Time.GetTicksMsec() - _wonAt > 8000)) _hud.Say(news.Text);
        _journal.Write(_game, news.Bad ? "trouble" : news.Text == "" ? "to be heard" : "news", news.Text);
        if (_byPlayer) return;
        // Four floors may break in the same moment: one bell for them, not four on top of each other.
        if (news.Bad && Time.GetTicksMsec() - _rung > 1000)
        {
            if (news.Knocks) (_blows, _blowAt) = (3, 0);
            else _sounds.Ring("ui_warning");
            _rung = Time.GetTicksMsec();
        }
        if (news.Great)
        {
            _sounds.Ring("ui_cheer");
            _feast.Cheer();
            SteamScenery.Gather(_life, IsHouse ? 16.5f : 17.2f, IsHouse ? 5 : 3, IsHouse ? 21 : 18, Feast.Lasts);
            if (_stage.FindChild("MillWindows", true, false) is MillWindows windows) windows.Feast = Feast.Lasts;
        }
        if (news.Text == "" && _speed == UntilNeeded) _hud.SayPace("Listen."); // or one would not know why it stopped; what it is the ear may still find out first
        if (news.Bad || news.Calls || news.Great) SlowDown(news.Text);
    }

    /// <summary>When somebody waits for an answer, something is wrong or can be heard for the first time, time goes at its normal pace again. That a customer opens or shuts is no reason.</summary>
    private void SlowDown(string why)
    {
        if (_speed == 1) return;
        _speed = 1;
        _journal.Write(_game, "speed", $"1, for: {why}");
    }

    private void OnPaid(Customer c, long cents)
    {
        long before = _paid.GetValueOrDefault(c), now = before + cents;
        if (!_hadCoin && _game.Day == 1 && _game.Customers.Sum(o => o.CentsToday) <= cents) _journal.Write(_game, "first coin", c.Name);
        _hadCoin = true;
        _paid[c] = now;
        if (now / 100 == before / 100) return;
        _sounds.Ring("ui_coin", 0.25f);
        _coins.Add((new Vector3(c.Def.Cell.X + 1, c.Def.Cell.Y + 1.6f, c.Def.Cell.Z + 0.5f), 0));
    }

    // ---- what the player does ----

    /// <summary>Does something for the player: news that come of it are no surprise and do not slow time down. Says why if it cannot be done.</summary>
    /// <param name="by">Who had the idea: the player's own hand, or the advice by its button or key; for the journal.</param>
    private bool Act(string what, Func<Reason> act, string by = "hand")
    {
        _byPlayer = true;
        var not = act();
        _byPlayer = false;
        _journal.Write(_game, not.IsNone ? $"act, {by}" : "refused", not.IsNone ? what : $"{what}: {BuildCursor.Why(not)}");
        if (!not.IsNone) _hud.Say($"{what}: {BuildCursor.Why(not)}");
        _card.Done();
        _words = 0;
        return not.IsNone;
    }

    /// <summary>Does what the card says. It never spends money: of what is to be bought it shows the places, and each piece is clicked.</summary>
    private void DoNext(string by)
    {
        if (Time.GetTicksMsec() - _advisedAt < 500) return; // the card has only just changed, and it was the other one that was meant
        if (_advice.Buys is { } set)
        {
            if (_marks.Shown != set) Choose(set);
            else if (_advice.Where is { } at) { GoTo(at); _hud.Say("Click the outline that glows to build it"); }
        }
        else if (_advice.Or != null) _hud.Say("That is yours to say: press one of the answers on the card");
        else if (_advice.Do is { } act) Act(_advice.Title, act, by);
        else if (_game.Asked != null) _hud.Say("Yes or no is yours to say, on their card");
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

    /// <summary>Does the card speak of what is there, or is the mouse close to it?</summary>
    private bool IsNear(Vector3 at) => _advice.Where is { } where && (at - new Vector3(where.X + 0.5f, where.Y + 0.5f, where.Z + 0.5f)).Length() < 1.8f
        || !_scripted && _camera.UnprojectPosition(at).DistanceTo(GetViewport().GetMousePosition()) < 70;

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
        _hud.Hush();
        _coins.Clear();
        _pageShown = false;
        _game.NextMorning();
        _speed = 1;
        _journal.Write(_game, "morning", $"purse {_game.Purse.Crowns:0.00}");
        KeepMorning();
        _words = 0;
    }

    private void ShowEndOfDay()
    {
        _pageShown = true;
        while (_cursor.Cancel()) { }
        _journal.Write(_game, _game.Phase == SteamPhase.Lost ? "lost" : _game.Done ? "page, done" : "page",
            FormattableString.Invariant($"purse {_game.Purse.Crowns:0.00}; ") + string.Join("; ", _game.Page.Sold.Select(s => $"{s.Title} {s.Share / 10} %")) + "; mood " + string.Join("/", _game.Customers.Where(c => c.Signed).Select(c => c.Mood)));
        if (_game.Phase == SteamPhase.Lost) _hud.ShowLost(BeginDayAgain, () => BeginAnew());
        else _hud.ShowPage(NextDay, Works.SkipWhile(w => w.Level != _level).Skip(1).Select(w => ((string, Action)?)(w.Title, () =>
        {
            if (QuickSave()) Enter(w.Level);
        })).FirstOrDefault());
    }

    // ---- saving ----

    private bool QuickSave()
    {
        bool done = SaveFile.Write(MorningPath, s => s.Write(_morning)) && SaveFile.Write(_savePath, _game.Save);
        _hud.Say(done ? "Saved. F9 comes back to here" : "The game could not be saved");
        return done;
    }

    /// <summary>The day as the morning found it, for whoever goes under. F5 puts it beside the save, or a day gone on from could only be begun again at the very beginning.</summary>
    private byte[] _morning = [];

    private void KeepMorning()
    {
        using var memory = new MemoryStream();
        _game.Save(memory);
        _morning = memory.ToArray();
    }

    private void BeginDayAgain() => Show(_morning, "The morning of that day");

    private void Load(string path)
    {
        if (!SaveFile.Exists(path))
        {
            _hud.Say("There is no save yet (F5)");
            return;
        }
        byte[] saved = Godot.FileAccess.GetFileAsBytes(path);
        if (!Show(saved, "Loaded")) return;
        // Without the morning of this very day, as beside older saves, the day begins again where the save was made.
        byte[] morning = SaveFile.Exists(MorningPath) ? Godot.FileAccess.GetFileAsBytes(MorningPath) : saved;
        try { _morning = Read(morning) is { Phase: SteamPhase.Day } before && before.Day == _game.Day ? morning : saved; }
        catch (Exception e) when (e is InvalidDataException or IOException) { _morning = saved; }
    }

    private SteamGame Read(byte[] saved)
    {
        var game = new SteamGame(_level);
        using var memory = new MemoryStream(saved);
        game.Load(memory);
        return game;
    }

    private bool Show(byte[] saved, string said)
    {
        try
        {
            Begin(Read(saved));
            _journal.Write(_game, "loaded", said);
            _hud.Say(said);
            return true;
        }
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            GD.PrintErr($"{_savePath}: {e.Message}");
            _pause.Tell("Not loaded", Said(e));
            return false;
        }
    }

    /// <summary>The library says in words what is wrong with a save; anything else is no use to a player.</summary>
    private static string Said(Exception e)
    {
        for (Exception? at = e; at != null; at = at.InnerException)
            if (at.Message.StartsWith("The save is of", StringComparison.Ordinal)) return at.Message + ".";
        return "That save is damaged or from another version.";
    }

    /// <summary>Whoever runs on past a card has seen it: a question or something to buy is not held out again that day, any other care for an hour (1800 steps). What is urgent always stops.</summary>
    private bool IsPassed(Advice next) => !next.Urgent && _passed.TryGetValue(next.Title, out var at) && at.Day == _game.Day && (next.Or != null || next.Buys != null || _sim.Tick - at.Tick < 1800);

    // ---- per frame ----

    public override void _PhysicsProcess(double delta)
    {
        if (Still) return;
        for (int i = 0; i < _speed && _game.Phase == SteamPhase.Day; i++)
        {
            _bot?.Act(_game);
            _game.Step();
        }
        // Looked at here and not with the words of the screen: between two of those, minutes would go by.
        if (_speed == UntilNeeded && _game.Advise(_marks.Shown) is { Wants: true } next && !IsPassed(next))
        {
            if (next.Title == _advice.Title) _hud.SayPace($"Still: \"{next.Title}\""); // the same card as an hour ago: nothing on the screen would tell why it stopped
            SlowDown(next.Title);
            _card.Done();
            _words = 0;
        }
        // The hours one has promised are the best of the day: nobody runs into them without a look, and what one ran past before counts anew.
        int rushes = _game.Wishes.Count(w => w.State == RushState.On);
        if (rushes > _rushes)
        {
            _passed.Clear();
            if (_speed == UntilNeeded)
            {
                _hud.SayPace("A rush begins.");
                SlowDown("a rush begins");
            }
        }
        _rushes = rushes;
    }

    public override void _Process(double delta)
    {
        bool still = Still || _game.Phase != SteamPhase.Day;
        float pace = still ? 0 : Shown;
        const int every = Simulation.MaterialInterval;
        float between = Mathf.Min(1, (_sim.Tick % every + (still ? 0 : _speed * (float)Engine.GetPhysicsInterpolationFraction())) / every);
        (_pipes.Pace, _machines.Pace, _belts.Pace, _blasts.Pace) = (pace, pace, pace, pace);
        _steam.Pace = pace;
        // The painted sign at their outlet has the colour of their card.
        for (int i = 0; i < _game.Customers.Count; i++)
            if (_game.Find(_game.Customers[i].Name) is { } outlet && _steam.SignsOf(outlet) is { } signs) signs["mark"] = i + 1;
        // A tall engine that is being warmed lets its water out, less and less of it, until the card says that it is warm.
        foreach (var tall in _game.Of(LargeMachines.Upright))
            if (tall.Entity is { } its && _steam.SignsOf(its) is { } shown)
                shown["drains"] = !tall.Broken && tall.Node is { Opening: > 0 } node && _sim.Networks.Reading(node, 0) > 0 ? SteamGame.ColdFor(its) / (float)SteamGame.WarmsFor : 0;
        (_machines.Between, _steam.Between, _belts.Between) = (between, between, between);
        foreach (var agent in _sim.Agents)
            if (_people.All(v => v.Agent != agent)) AddPerson(agent);
        if (_game.Phase != SteamPhase.Day && !_pageShown) ShowEndOfDay();

        (_sounds.Hall.Paused, _sounds.Hall.Fast) = (still, Shown);
        StrikeOn();
        _voices.Step(delta * pace);
        _floors.Step(still ? 0 : delta);
        // Whoever clicks a machine puts an ear to it.
        _sounds.Focus(_selected is { Alive: true } heard ? _voices.Of(heard.Id) : null);

        UpdateHover();
        if ((_words -= delta) <= 0)
        {
            _words = 0.2;
            var advice = _card.Now(_game, _marks.Shown);
            if (advice.Title != _advice.Title)
            {
                _journal.Write(_game, "advice", advice.Title);
                _advisedAt = Time.GetTicksMsec();
                if (advice.Or != null || advice.Urgent) SlowDown(advice.Title); // a question only the player can answer, or something that breaks
            }
            _advice = advice;
            _hud.Advise(advice);
            _sounds.Hall.Warnings(_warnings);
            // A fault one knows is not written down either until it is spoken of: the ear comes first.
            _hud.Hear(_warnings.Where(w => IsPlain(w) && !_game.IsHushed(w.Condition)).OrderByDescending(w => w.Strength * w.Gain).Select(CaptionOf).Prepend(_blowAt > 0 && Time.GetTicksMsec() < _blowAt + 4000 ? "heavy thuds (water)" : "").Where(c => c != "").Distinct().Take(2).ToList());
            _hud.Status();
            _hud.Shop(_marks.Shown, _cursor.Tool == BuildTool.Build ? _cursor.Def!.Name : "");
            _marks.Glimpse = _cursor.Tool == BuildTool.None ? _hud.Pointed : null;
            _hud.About(_selected, SheetOf(_selected), _selected is { Alive: true } e ? HandlesOf(e) : Array.Empty<SteamHud.Handle>());
            _machineTags.Clear();
            // The main valve's own hangs over the cock behind it, as the camera sees it. The boiler's number stands on the gauge at the bottom, whose needle is slower: two that differ are one too many.
            _machineTags.AddRange(_machines.Tags().Where(t => t.Text != "main valve").Select(t => t.Text.StartsWith("boiler ") && t.Text.EndsWith(" bar") ? t with { Text = "boiler" } : t));
            // Water under the red line is a warning, not a reading: it stays beside a machine that is framed.
            for (int i = 0; i < _machineTags.Count; i++)
                if (_machineTags[i].Text.StartsWith("water ") && int.TryParse(_machineTags[i].Text.Split(' ')[1], out int level) && level < 25) _machineTags[i] = _machineTags[i] with { Color = Ui.Colours.Bad };
            if (_game.Find("main_2") is { } upper && _machineTags.FindIndex(t => t.Text == "steam valve" && (t.At - Middle(upper)).Length() < 1.6f) is >= 0 and var tag) _machineTags[tag] = _machineTags[tag] with { Text = "upper main valve" };
            if (_game.Find("main") is { } main) _machineTags.Add(new(Middle(main) + new Vector3(0.9f, 0.45f, 0), "main valve", Ui.Colours.Text, 1)); // right beside its red wheel, away from the brass one: the steam pump stands in front of it
            if (_game.Find("pump") is { } pump) _machineTags.Add(new(Middle(pump) + Vector3.Down * 0.65f, "steam pump", Ui.Colours.Text, 1));
            if (_game.Find("cock") is { } cock) _machineTags.Add(new(Middle(cock) + new Vector3(-0.2f, 0.95f, 0), "filling cock", Ui.Colours.Text, 1));
            foreach (var fire in _game.Of("firebox")) if (!fire.Broken) _machineTags.Add(new(UnderFire(fire.Entity!), "firebox", Ui.Colours.Text, 1));
            // From far off they would lie over each other: then only what the card speaks of and what the mouse is near has its name.
            // And in the small yard from the second day on: by then one knows what a boiler is, and nine names stood round two of them.
            if (_camera.Size > 22 || !IsHouse && _game.Day > 1) _machineTags.RemoveAll(t => t.Text != "main valve" && t.Weight < 2 && !IsNear(t.Text == "firebox" ? t.At - BeforePan : t.At)); // what has burst or runs dry is told from any distance
            foreach (var errand in _game.Errands)
                if (_sim.Entities.Get(errand.Thing) is { Alive: true } thing) _machineTags.Add(new(Middle(thing) + Vector3.Up * 0.7f, $"{TitleOf(thing)}: {(errand.Fault != "" ? "to be mended" : errand.Opening == 0 ? "to be shut" : $"to {errand.Opening / 10} %")}", Ui.Colours.Aim, 2));
            foreach (var agent in _sim.Agents)
            {
                // At the coal box the head is close under the panel of the day, and other words would push the name up behind it: then it stands at the feet.
                var feet = new Vector3(agent.Cell.X + 0.5f, agent.Cell.Y, agent.Cell.Z + 0.5f);
                var name = new Tag(feet + Vector3.Up * 2.1f, agent.Name, Ui.Colours.Text, 1);
                _machineTags.Add(UnderPanel(name, lines: 2) ? name with { At = feet + Vector3.Down * 0.2f } : name);
            }
            var turns = new HashSet<int>(); // engines on one shaft turn alike: the number is written once
            foreach (string name in new[] { LargeMachines.Upright, SteamDefs.NewEngine, SteamDefs.SmallEngine })
                foreach (var engine in _game.Of(name))
                    if (!engine.Broken && engine.Node != null && (SteamGame.IsUnproved(engine.Entity!) || turns.Add(_sim.Networks.Reading(engine.Node, 1)) || IsNear(Middle(engine.Entity!)))) _machineTags.Add(new(Middle(engine.Entity!) + Vector3.Down * (engine.Entity!.Def.Size.Y / 2f + (SteamGame.ColdFor(engine.Entity!) > 0 ? 2.9f : 1.9f)), // lower while water runs out at its foot
                         $"{SteamDefs.Title(name)}: {(!SteamGame.IsUnproved(engine.Entity!) || engine.Node.Opening > SteamGame.Crack ? $"{_sim.Networks.Reading(engine.Node, 1)} turns" : SteamGame.ColdFor(engine.Entity!) == 0 ? "warm" : engine.Node.Opening > 0 ? "warms up" : "cold")}", Ui.Colours.Text, 1)); // the shaft drags a cold one round with it
            foreach (var c in _game.Customers)
                if (SignOf(c) is { Text.Length: > 0 } sign) _machineTags.Add(sign);
            _machineTags.RemoveAll(t => UnderPanel(t));
        }
        _tags.Tags.Clear();
        if ((_pointed3 -= delta) > 0 && _advice.Where is { } at) _tags.Tags.Add(new(new Vector3(at.X + 0.5f, at.Y + 1.5f, at.Z + 0.5f), "here", Ui.Colours.Accent, 2));
        if (_marks.Shown is { } set && _marks.Top is { } top && _game.NextOf(set) is { } piece)
        {
            int cost = _game.CostOf(piece);
            bool can = _game.CanPay(set, piece);
            _tags.Tags.Add(new(top, $"{(set.Pieces.Length > 1 ? $"{Array.IndexOf(set.Pieces, piece) + 1} of {set.Pieces.Length}: " : "")}{SteamDefs.Title(piece.Thing)}, {cost}{(!can ? $", {cost - Math.Floor(_game.Purse.Crowns):0} more needed" : cost > _game.Purse.Free ? ", on credit" : "")}", can ? Ui.Colours.Accent : Ui.Colours.Warn, 2));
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

    /// <summary>The machine that the card asks the player to do something with: for ten seconds after the card has got another title, while it is shown, and as long as something breaks otherwise.</summary>
    private int? SpokenOf()
    {
        if (_advice.Where is not { } at || Covered || !(_pointed3 > 0 || _advice.Urgent || (_advice.Do ?? (object?)_advice.Or) != null && Time.GetTicksMsec() - _advisedAt < 10_000)) return null;
        return _game.World.Entities.At(at).FirstOrDefault(e => _sim.Machines.Of(e) != null)?.Id;
    }

    /// <summary>On the floor in front of the ash pan: the name must not cover the glow, which tells how the fire is doing.</summary>
    private static Vector3 UnderFire(Entity fire) => Middle(fire) + Vector3.Down * 0.95f + BeforePan;
    private static readonly Vector3 BeforePan = new(0, 0.35f, 1.70f);

    /// <summary>Would a panel cover the middle of these words? The words of <see cref="TagLayer"/> stand a line above their place.</summary>
    /// <param name="lines">Also if they were pushed up by so many lines, because others stand there already.</param>
    private bool UnderPanel(Tag tag, int lines = 0)
    {
        var at = _camera.UnprojectPosition(tag.At) - new Vector2(0, 11);
        return _hud.Panels().Any(p => p.At.Grow(6).GrowSide(Side.Bottom, 22 * lines).HasPoint(at));
    }

    /// <summary>A good ear hears a fault coming; it is written down only once anybody would hear it, which is when the game speaks of it too.</summary>
    private static bool IsPlain(Warning w) => w.Condition is not (SteamGame.Joint or SteamGame.Bearing) || w.Strength >= 200;

    /// <summary>What can be heard to be wrong, in words and with the side it comes from. A fault gets its name only when one has been at its place or cured it.</summary>
    private string CaptionOf(Warning w)
    {
        string sound = w.Condition switch
        {
            SteamGame.Joint => w.Strength < 500 ? "a thin hiss" : "a broad hiss",
            MillFloors.Snapped => "threads snapping",
            SteamGame.Bearing => w.Strength < 450 ? "a chirp, once a turn" : "a squeal without end",
            _ => SoundStage.Bank.Conditions[w.Condition].Title.ToLowerInvariant(),
        };
        string name = w.Condition is SteamGame.Joint or SteamGame.Bearing && _game.Knows(w.Condition) ? $" ({SoundStage.Bank.Conditions[w.Condition].Title.ToLowerInvariant()})" : "";
        return sound + name + (w.Pan < -0.25f ? ", to the left" : w.Pan > 0.25f ? ", to the right" : "");
    }

    /// <summary>What hangs over a customer.</summary>
    private Tag SignOf(Customer c)
    {
        var size = _game.World.EntityDefs[c.Def.Type].Size;
        var at = new Vector3(c.Def.Cell.X + size.X / 2f, c.Def.Cell.Y + 1.7f, c.Def.Cell.Z + size.Z / 2f);
        if (!c.Signed) return _game.IsOffered(c) ? new(at, $"{c.Def.Title}: wants to sign", Ui.Colours.Accent, 2) : new(at, c.Def.Title, Ui.Colours.Dim with { A = 0.8f }, 0);
        string how = _game.Clock.Paused ? ": waits" : c.Service switch { Service.Well => "", Service.Short or Service.Badly => $": {c.Share / 10} %", Service.Away => ": gone for today", Service.CutOff => ": cut off", Service.Bare => $": no more {c.Def.Stuff}", Service.Ties => $": ties threads until {_game.TiedAt(c)}", _ => "" };
        // In the whole house the enamel signs say whose outlet it is, with the mark of the card: a name would lie over them. There only what is wrong is written, under the sign.
        if (IsHouse && _camera.Size > 22) return new(at + Vector3.Down * 0.9f, how.TrimStart(':', ' '), SteamHud.ColourOf(c.Service), 2);
        return new(at, c.Def.Title + how, SteamHud.ColourOf(c.Service), c.Service is Service.Short or Service.Badly or Service.Away or Service.Ties or Service.Bare ? 2 : 1);
    }
}
