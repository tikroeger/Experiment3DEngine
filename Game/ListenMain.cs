using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

/// <summary>
/// The listening room: two minutes in which one learns how a pump and an engine sound when they are well, and then says of eight machines what
/// ails them, by ear alone. And a page with a slider for everything, to tune the voices. <c>godot-mono --path Game listen.tscn</c>, with
/// <c>-- --seed=7</c> for a certain order. The machines are a few numbers each (<see cref="ListenMachine"/>), no simulation runs here.
/// </summary>
public sealed partial class ListenMain : Control
{
    public const string Path = "res://listen.tscn";
    private const string PlayerResult = "user://listening.txt", ScriptResult = "user://listening-script.txt";
    /// <summary>Between two rounds it is quiet, or the change from one machine to the next would tell something.</summary>
    private const double Silence = 0.9;

    private static UiColours C => Ui.Colours;
    private SoundStage _sounds = null!;
    private GameMenu _menu = null!;
    private PanelContainer? _page;
    private Control _middle = null!;

    private readonly List<(ListenMachine Machine, HeardMachine Heard)> _running = new();
    private ListenTest? _test;
    private int? _seed;
    private double _listened, _silence;
    private Action? _then;

    public override void _Ready()
    {
        Ui.Use(UiStyle.Plant, this);
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(new ListenWall());
        _middle = new Control { MouseFilter = MouseFilterEnum.Ignore };
        _middle.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_middle);
        _sounds = SoundStage.AddTo(this);
        _sounds.Add("boiler_house", new MachineValues());
        AddChild(_menu = new GameMenu { NothingToLose = () => _test == null || _test.Over || _test.Now == 0, Restart = ShowStart });
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--seed=", StringComparison.Ordinal)) is { } seed) _seed = int.Parse(seed["--seed=".Length..], CultureInfo.InvariantCulture);
        ShowStart();
        StartScript();
    }

    public override void _Process(double delta)
    {
        _sounds.Hall.Paused = _menu.Open;
        if (_menu.Open) return;
        foreach (var (machine, _) in _running) machine.Run(delta * _sounds.Hall.Fast);
        if (_silence > 0 && (_silence -= delta) <= 0)
        {
            _then?.Invoke();
            _then = null;
        }
        else if (_silence <= 0) _listened += delta;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } key || _menu.KeyPressed(key.Keycode)) return;
        if (key.Keycode == Key.Escape) _menu.Pause();
    }

    // ---- machines ----

    private ListenMachine Run(string voice, string condition = "", int strength = 0, Vector3 place = default)
    {
        var machine = new ListenMachine(voice);
        if (condition.Length > 0) machine.Set(condition, strength);
        _running.Add((machine, _sounds.Add(voice, machine, place)));
        return machine;
    }

    /// <summary>A machine as it is in a round. The joint sits beside it, whichever machine that is, and a tight one is there too.</summary>
    private void Run(ListenRound round, bool well = false)
    {
        Stop();
        bool joint = round.Condition == "leaking_joint" && !well;
        Run(round.Machine, joint || well ? "" : round.Condition, round.Strength);
        Run("valve_joint", joint ? round.Condition : "", round.Strength);
    }

    private void Stop()
    {
        foreach (var (_, heard) in _running) _sounds.Hall.Remove(heard);
        _running.Clear();
        _sounds.Hall.Fast = 1;
    }

    /// <summary>What a machine or a condition is called.</summary>
    private static string Title(string name) => name switch
    {
        "" => "Healthy",
        ListenTest.Unsure => "I cannot tell",
        _ => SoundStage.Bank.Conditions.TryGetValue(name, out var c) ? c.Title : char.ToUpperInvariant(name[0]) + name[1..].Replace('_', ' '),
    };

    /// <summary>What an answer sounds like. It is about the sound and not about machines, and the same in all rounds.</summary>
    private static string Meaning(string answer) => answer switch
    {
        "" => "Even beats, and nothing beside them",
        ListenTest.Unsure => "",
        _ => SoundStage.Bank.Conditions[answer].Hint,
    };

    /// <summary>How many were right the time before, so that one sees whether one learns.</summary>
    private static int? _before;

    // ---- pages ----

    /// <summary>A page in the middle in place of the one before.</summary>
    private VBoxContainer Page(string title, float width, int apart = 16)
    {
        // The old one is often gone because one of its own buttons was pressed.
        _page?.Hide();
        _page?.QueueFree();
        _page = new PanelContainer();
        _page.AddThemeStyleboxOverride("panel", Ui.Box(C.Panel with { A = 0.95f }, 28, C.Accent, 2));
        var column = new VBoxContainer { CustomMinimumSize = new Vector2(width, 0) };
        column.AddThemeConstantOverride("separation", apart);
        _page.AddChild(column);
        column.AddChild(Ui.Heading(title, 34));
        _middle.AddChild(_page);
        _page.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
        (_page.GrowHorizontal, _page.GrowVertical) = (GrowDirection.Both, GrowDirection.Both);
        return column;
    }

    private static RichTextLabel Words(VBoxContainer into, string text, float width, int size = Ui.Body)
    {
        var words = Ui.RichText(width, size);
        words.Text = text;
        into.AddChild(words);
        return words;
    }

    private Button Push(string text, Action act, string? icon = null, bool main = false)
    {
        var button = Ui.Button(text, () =>
        {
            _sounds.Ring("ui_click", 0.35f);
            act();
        }, icon);
        button.CustomMinimumSize = new Vector2(150, 46);
        if (main) Sheet.MakeMain(button);
        return button;
    }

    private static void Row(VBoxContainer into, params Button[] buttons)
    {
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 12);
        foreach (var button in buttons) row.AddChild(button);
        into.AddChild(row);
    }

    private void ShowStart()
    {
        Stop();
        (_test, _then, _silence) = (null, null, 0);
        var page = Page("Listening room", 640);
        Words(page, "A good engineer hears what is wrong before the gauge shows it. First you hear two machines in good order. Then eight machines run, one after the other, and you say what ails them, if anything does.\n\nIt takes about two minutes. Use headphones if you have some.", 640);
        if (!_sounds.CanBeHeard) Words(page, Ui.Tint(C.Warn, "There are no sound files on this computer, so nothing will be heard."), 640);
        Row(page, Push("Begin", () => ShowWell(0), "play", main: true), Push("Try freely", ShowFree, "settings"), Push("Other games", () => GetTree().ChangeSceneToFile(StartScreen.Path), "log-out"));
    }

    private static readonly (string Voice, string Text)[] InOrder =
    {
        ("steam_pump", "One stroke a second. Each has a soft puff of steam, the dull [b]thud of the water[/b] behind it, and the light clack of the valves."),
        ("steam_engine", "Two even puffs in every turn, the crosshead sliding between them, and the wheel under it all. Nothing rings, nothing squeaks."),
    };

    /// <summary>A machine in good order, to compare the others with.</summary>
    private void ShowWell(int which)
    {
        Stop();
        Run(InOrder[which].Voice);
        var page = Page(Title(InOrder[which].Voice), 560);
        Words(page, $"{Ui.Tint(C.Good, "This one is healthy.")} {InOrder[which].Text}", 560);
        bool last = which == InOrder.Length - 1;
        Row(page, Push(last ? "I am ready" : "Next", () =>
        {
            if (last) StartTest();
            else ShowWell(which + 1);
        }, "play", main: true));
    }

    private void StartTest()
    {
        _test = new ListenTest(_seed ?? (int)(Time.GetUnixTimeFromSystem() % 1_000_000));
        ShowRound();
        NextMachine();
    }

    /// <summary>
    /// The page of all eight rounds: it is made once and stays as it is, so that nothing on it can give an answer away. Only the row of dots
    /// goes on.
    /// </summary>
    private void ShowRound()
    {
        const float Wide = 560;
        var page = Page("What do you hear?", Wide, 10);
        foreach (string answer in ListenTest.Answers.Append(ListenTest.Unsure))
        {
            var pair = new VBoxContainer();
            pair.AddThemeConstantOverride("separation", 2);
            pair.AddChild(Push(Title(answer), () => Answer(answer)));
            if (Meaning(answer) is { Length: > 0 } meaning)
            {
                var words = Words(pair, $"[center]{Ui.Tint(C.Dim, meaning)}[/center]", Wide, Ui.Small);
                words.BbcodeEnabled = true;
            }
            page.AddChild(pair);
        }
        page.AddChild(_dots = new Dots { CustomMinimumSize = new Vector2(0, 22), Of = ListenTest.Count });
    }

    private Dots _dots = null!;

    private void Answer(string condition)
    {
        // A second click in the silence is not an answer to the next one.
        if (_test is not { Over: false } test || _silence > 0) return;
        test.Answer(condition, _listened);
        _dots.Done = test.Now;
        _dots.QueueRedraw();
        NextMachine();
    }

    private void NextMachine()
    {
        Stop();
        _silence = Silence;
        _then = () =>
        {
            if (_test!.Over) ShowResult();
            else
            {
                Run(_test.Rounds[_test.Now]);
                _listened = 0;
            }
        };
    }

    private static string ResultPath => Ui.Scripted ? ScriptResult : PlayerResult;

    private void ShowResult()
    {
        var test = _test!;
        // The results of a player are kept one after the other.
        string report = test.Report(Title, DateTime.Now), old = !Ui.Scripted && FileAccess.FileExists(ResultPath) ? FileAccess.GetFileAsString(ResultPath) + "\n" : "";
        using (var file = FileAccess.Open(ResultPath, FileAccess.ModeFlags.Write)) file?.StoreString(old + report);
        int right = test.Rounds.Count(r => r.Right);
        string next = _before is { } before ? $"The time before you had {before} right." : "Compare them below, and then do it once more: the first time tells whether the sounds speak for themselves, the second whether one learns them.";
        _before = right;
        const float Wide = 860;
        var page = Page("What you heard", Wide, 10);
        Words(page, $"{test.Summary()} {next}", Wide);
        var table = new GridContainer { Columns = 6 };
        table.AddThemeConstantOverride("h_separation", 18);
        table.AddThemeConstantOverride("v_separation", 4);
        void Cell(string text, Color color)
        {
            var label = new Label { Text = text, SizeFlagsHorizontal = SizeFlags.ExpandFill, VerticalAlignment = VerticalAlignment.Center };
            label.AddThemeFontSizeOverride("font_size", Ui.Small);
            label.AddThemeColorOverride("font_color", color);
            table.AddChild(label);
        }
        foreach (string head in new[] { "Machine", "It was", "You said", "After", "", "" }) Cell(head, C.Dim);
        foreach (var round in test.Rounds)
        {
            Cell(Title(round.Machine), C.Text);
            Cell(round.Well ? Title("") : $"{Title(round.Condition)}, {ListenTest.Word(round.Strength)}", C.Text);
            Cell(Title(round.Answer ?? ""), round.Right ? C.Good : C.Bad);
            Cell($"{round.Seconds.ToString("0.0", CultureInfo.InvariantCulture)} s", C.Text);
            foreach (bool well in new[] { false, true })
            {
                var button = Push(well ? "Healthy" : "Hear it", () => Run(round, well), "play");
                button.CustomMinimumSize = new Vector2(120, 38);
                button.AddThemeFontSizeOverride("font_size", Ui.Small);
                button.Disabled = well && round.Well;
                table.AddChild(button);
            }
        }
        page.AddChild(table);
        Words(page, Ui.Tint(C.Dim, $"Order {test.Seed}. Written to {ProjectSettings.GlobalizePath(ResultPath)}"), Wide, Ui.Small);
        Row(page, Push("Quiet", Stop, "pause"), Push("Try freely", ShowFree, "settings"), Push("Once more", ShowStart, "rotate-ccw", main: true));
    }

    // ---- the page with the sliders ----

    private string _tuned = "steam_engine";
    private bool _company;

    /// <summary>Every value a voice follows gets a slider: what they are is read from voices.json, so a new condition is here by itself.</summary>
    private void ShowFree()
    {
        const float Wide = 900;
        Stop();
        (_test, _then, _silence) = (null, null, 0);
        var machine = Run(_tuned);
        if (_company) Company(_tuned);
        _sounds.Focus(null);
        var page = Page("Try freely", Wide, 12);

        var kinds = new HFlowContainer();
        kinds.AddThemeConstantOverride("h_separation", 8);
        kinds.AddThemeConstantOverride("v_separation", 8);
        foreach (string voice in SoundStage.Bank.Voices.Keys.Where(v => v != "boiler_house"))
        {
            var button = Push(Title(voice), () =>
            {
                _tuned = voice;
                ShowFree();
            }, main: voice == _tuned);
            button.CustomMinimumSize = new Vector2(0, 40);
            kinds.AddChild(button);
        }
        page.AddChild(kinds);
        Words(page, Ui.Tint(C.Dim, SoundStage.Bank.Voices[_tuned].About), Wide, Ui.Small);

        if (machine.Pace > 0)
        {
            Slider(page, "Speed", "Turns a second, in tenths", 0, 80, machine.Pace * 10, v => machine.Pace = v / 10);
            Slider(page, "Pressure", "Of the steam; 600 is usual", 0, 1000, machine.Pressure, v => machine.Pressure = (int)v);
        }
        foreach (string name in SoundStage.Bank.Voices[_tuned].Values.Where(v => v != SoundBank.Speed))
        {
            string about = SoundStage.Bank.Conditions.TryGetValue(name, out var c) ? c.Hint : "";
            Slider(page, Title(name), about, 0, 1000, machine.Get(name), v => machine.Set(name, (int)v));
        }

        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 20);
        void Check(string text, bool on, Action<bool> set)
        {
            var check = new CheckButton { Text = text, ButtonPressed = on, FocusMode = FocusModeEnum.None };
            check.Toggled += on => set(on);
            row.AddChild(check);
        }
        Check("Fire and pump beside it", _company, on =>
        {
            _company = on;
            if (on) Company(_tuned);
            else
                foreach (var other in _running.Skip(1).ToList())
                {
                    _sounds.Hall.Remove(other.Heard);
                    _running.Remove(other);
                }
        });
        Check("Put an ear to it", false, on => _sounds.Focus(on ? _running[0].Heard : null, double.PositiveInfinity));
        Check("Eight times as fast", false, on => _sounds.Hall.Fast = on ? 8 : 1);
        page.AddChild(row);
        Row(page, Push("Back", ShowStart, "undo-2", main: true));
    }

    /// <summary>What runs beside a machine in a real boiler house, a few metres off.</summary>
    private void Company(string besides)
    {
        Run("fire", place: new Vector3(-4, 0, 0));
        Run("boiler", place: new Vector3(-4, 0, 0));
        if (besides != "steam_pump") Run("steam_pump", place: new Vector3(4, 0, 0));
        if (besides != "steam_engine") Run("steam_engine", place: new Vector3(4, 0, 3));
    }

    private static void Slider(VBoxContainer into, string name, string about, double least, double most, double now, Action<float> set)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 16);
        var words = Ui.RichText(430);
        words.Text = about.Length == 0 ? name : $"{name}  [font_size={Ui.Small}]{Ui.Tint(C.Dim, about)}[/font_size]";
        row.AddChild(words);
        var number = new Label { Text = $"{now:0}", CustomMinimumSize = new Vector2(52, 0), HorizontalAlignment = HorizontalAlignment.Right };
        var slider = new HSlider { MinValue = least, MaxValue = most, Step = 1, Value = now, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 28) };
        var rail = Ui.Box(C.Raised, 0, C.Edge);
        rail.ContentMarginTop = rail.ContentMarginBottom = 4;
        slider.AddThemeStyleboxOverride("slider", rail);
        foreach (string part in new[] { "grabber_area", "grabber_area_highlight" }) slider.AddThemeStyleboxOverride(part, Ui.Box(C.Accent, 0));
        slider.ValueChanged += v =>
        {
            number.Text = $"{v:0}";
            set((float)v);
        };
        row.AddChild(slider);
        row.AddChild(number);
        into.AddChild(row);
    }

    /// <summary>How far the test has come: as many dots as rounds.</summary>
    private sealed partial class Dots : Control
    {
        public int Of, Done;
        public override void _Draw()
        {
            for (int i = 0; i < Of; i++)
            {
                var at = new Vector2(Size.X / 2 + (i - (Of - 1) / 2f) * 24, Size.Y / 2 + 3);
                DrawCircle(at, 6, i < Done ? C.Accent : C.Raised, antialiased: true);
                DrawArc(at, 6, 0, Mathf.Tau, 24, C.Accent with { A = 0.6f }, 1.2f, antialiased: true);
            }
        }
    }
}

/// <summary>The wall behind the pages: a brass sunburst over dark panels. It never moves, so it tells nothing about the machine.</summary>
public sealed partial class ListenWall : Control
{
    public ListenWall()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    public override void _Ready() => Resized += QueueRedraw;

    public override void _Draw()
    {
        var (dark, warm, brass) = (new Color(0.050f, 0.040f, 0.034f), new Color(0.115f, 0.080f, 0.055f), new Color(0.80f, 0.56f, 0.27f));
        DrawRect(new Rect2(Vector2.Zero, Size), dark);
        var foot = new Vector2(Size.X / 2, Size.Y * 1.04f);
        float far = Size.Length();
        const int Rays = 22;
        for (int i = 0; i < Rays; i += 2)
        {
            float a = Mathf.Pi + Mathf.Pi * i / Rays, b = Mathf.Pi + Mathf.Pi * (i + 1) / Rays;
            DrawColoredPolygon(new[] { foot, foot + Vector2.FromAngle(a) * far, foot + Vector2.FromAngle(b) * far }, warm);
        }
        for (int i = 0; i < 4; i++) DrawArc(foot, Size.Y * (0.30f + 0.035f * i), Mathf.Pi, Mathf.Tau, 96, brass with { A = 0.55f - 0.12f * i }, 5 - i, antialiased: true);
        // Stepped pillars at both sides.
        for (int side = 0; side < 2; side++)
            for (int step = 0; step < 3; step++)
            {
                float wide = 74 - step * 20, tall = Size.Y * (0.78f + 0.08f * step);
                float x = side == 0 ? 0 : Size.X - wide;
                DrawRect(new Rect2(x, Size.Y - tall, wide, tall), warm.Darkened(0.25f - 0.12f * step));
                DrawRect(new Rect2(x, Size.Y - tall, wide, 3), brass with { A = 0.6f });
            }
    }
}
