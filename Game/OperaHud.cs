using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Opera;
using Sim;

/// <summary>
/// Everything written on the screen of Full House: what It may be after, the bar with what can be built or the three who can be sent,
/// the bill and the newspaper, and the pages to be read. It reads the game and changes nothing; what is picked it passes on.
/// </summary>
public partial class OperaHud : Control
{
    public static readonly Color Ink = new(0.09f, 0.06f, 0.11f, 0.90f), Paper = new(0.95f, 0.92f, 0.86f), Dim = new(0.68f, 0.63f, 0.70f);
    public static readonly Color Good = new(0.55f, 0.92f, 0.60f), Gold = new(1f, 0.82f, 0.42f), Bad = new(1f, 0.42f, 0.36f), Blue = new(0.52f, 0.60f, 1f), Violet = new(0.80f, 0.55f, 1f);

    /// <summary>What the scene knows and the rules do not.</summary>
    public readonly record struct View(Tool Tool, int Act, int? Chosen, bool Pointing, bool Paused, int Speed, string? Held);
    public View State;
    /// <summary>How many see a cell at this moment.</summary>
    public Func<Int3, int> EyesOn { get; set; } = _ => 0;

    private OperaGame _game = null!;
    private RichTextLabel _left = null!, _right = null!, _hint = null!, _log = null!, _sheet = null!, _guide = null!, _lesson = null!;
    private PanelContainer _hintBox = null!, _logBox = null!, _sheetBox = null!, _guideBox = null!, _lessonBox = null!;
    private StyleBoxFlat _sheetStyle = null!;
    private ColorRect _veil = null!;
    private ThingList _list = null!;
    private HBoxContainer _morning = null!, _evening = null!;
    private readonly Dictionary<string, Button> _buttons = new();
    private readonly List<(string Text, double Left)> _lines = new();
    private readonly Dictionary<RichTextLabel, string> _shown = new();
    private double _refreshIn;

    public event Action<Tool>? ToolPicked;
    public event Action<int>? ActPicked, HandPicked;
    public event Action<HouseLight>? LightPicked;
    public event Action? UndoAsked, OpenAsked, LimeAsked, PauseAsked, FasterAsked;
    public event Action<string>? ThingPicked;
    public event Action<string?>? ThingHovered;
    /// <summary>Every line that is said, for the log of a script.</summary>
    public event Action<string>? Heard;

    public static OperaHud Create(OperaGame game)
    {
        var hud = new OperaHud { _game = game, Name = "OperaHud", MouseFilter = MouseFilterEnum.Ignore };
        hud.SetAnchorsPreset(LayoutPreset.FullRect);
        return hud;
    }

    public static string Tint(Color color, string text) => $"[color=#{color.ToHtml(false)}]{text}[/color]";
    private static string Key(string keys) => Tint(Gold, keys);

    public static string TitleOf(string def) => def switch
    {
        OperaDefs.Seat => "A seat", OperaDefs.Post => "An usher", OperaDefs.Lamp => "A gas lamp", OperaDefs.Mirror => "A tall mirror", OperaDefs.Panel => "A piece of wall", _ => def.Replace('_', ' '),
    };

    private static StyleBoxFlat Panel(Color color, int margin = 12, Color? border = null)
    {
        var box = new StyleBoxFlat { BgColor = color };
        box.SetCornerRadiusAll(8);
        box.SetContentMarginAll(margin);
        if (border is not { } b) return box;
        box.BorderColor = b;
        box.SetBorderWidthAll(2);
        return box;
    }

    private (PanelContainer Box, RichTextLabel Text) TextBox(int size, float width, int margin = 12, Color? border = null)
    {
        var box = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        box.AddThemeStyleboxOverride("panel", Panel(Ink, margin, border));
        var text = Words(size, width);
        box.AddChild(text);
        AddChild(box);
        return (box, text);
    }

    private static RichTextLabel Words(int size, float width)
    {
        var text = new RichTextLabel { BbcodeEnabled = true, FitContent = true, ScrollActive = false, MouseFilter = MouseFilterEnum.Ignore, AutowrapMode = width > 0 ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off };
        if (width > 0) text.CustomMinimumSize = new Vector2(width, 0);
        text.AddThemeColorOverride("default_color", Paper);
        foreach (string font in new[] { "normal_font_size", "bold_font_size", "italics_font_size" }) text.AddThemeFontSizeOverride(font, size);
        return text;
    }

    public override void _Ready()
    {
        // Left: the evening and what It may be after.
        var box = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Position = new Vector2(14, 14) };
        box.AddThemeStyleboxOverride("panel", Panel(Ink));
        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        _left = Words(14, 268);
        _list = new ThingList { Hud = this, Game = _game, CustomMinimumSize = new Vector2(268, 10), MouseFilter = MouseFilterEnum.Stop };
        _list.Picked += key => ThingPicked?.Invoke(key);
        _list.Hovered += key => ThingHovered?.Invoke(key);
        column.AddChild(_left);
        column.AddChild(_list);
        box.AddChild(column);
        AddChild(box);

        // Right: the money.
        var (rightBox, right) = TextBox(14, 232);
        _right = right;
        rightBox.SetAnchorsPreset(LayoutPreset.TopRight);
        (rightBox.OffsetLeft, rightBox.OffsetRight, rightBox.OffsetTop) = (-270, -14, 14);

        // Above: what matters most.
        (_guideBox, _guide) = TextBox(17, 620, 10, Gold);
        _guideBox.SetAnchorsPreset(LayoutPreset.CenterTop);
        (_guideBox.OffsetLeft, _guideBox.OffsetRight, _guideBox.OffsetTop) = (-320, 320, 12);
        // What was said stands on the left below, where no part of the house is.
        (_logBox, _log) = TextBox(14, 268, 9);
        _logBox.SetAnchorsPreset(LayoutPreset.BottomLeft);
        _logBox.GrowVertical = GrowDirection.Begin;
        (_logBox.OffsetLeft, _logBox.OffsetRight, _logBox.OffsetTop, _logBox.OffsetBottom) = (14, 306, -84, -84);

        BuildBars();

        (_hintBox, _hint) = TextBox(15, 0, 8);
        _hintBox.Visible = false;
        (_lessonBox, _lesson) = TextBox(16, 250, 18, Gold);
        // Beside the house, so that it covers nothing it speaks of.
        _lessonBox.SetAnchorsPreset(LayoutPreset.BottomRight);
        (_lessonBox.OffsetLeft, _lessonBox.OffsetRight, _lessonBox.OffsetBottom, _lessonBox.OffsetTop) = (-304, -14, -110, -110);
        _lessonBox.GrowVertical = GrowDirection.Begin;
        _lessonBox.Visible = false;

        _veil = new ColorRect { Color = new Color(0.03f, 0.01f, 0.05f, 0.66f), Visible = false, MouseFilter = MouseFilterEnum.Ignore };
        _veil.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_veil);
        (_sheetBox, _sheet) = TextBox(17, 820, 28, Gold);
        _sheetStyle = (StyleBoxFlat)_sheetBox.GetThemeStylebox("panel");
        _sheetBox.SetAnchorsPreset(LayoutPreset.Center);
        _sheetBox.GrowHorizontal = _sheetBox.GrowVertical = GrowDirection.Both;
        _sheetBox.Visible = false;
    }

    // ---- the bar ----

    private void BuildBars()
    {
        HBoxContainer Bar()
        {
            var bar = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
            bar.AddThemeConstantOverride("separation", 5);
            bar.SetAnchorsPreset(LayoutPreset.BottomWide);
            (bar.OffsetTop, bar.OffsetBottom, bar.OffsetLeft, bar.OffsetRight) = (-70, -12, 10, -10);
            AddChild(bar);
            return bar;
        }
        void Gap(HBoxContainer bar, int wide) => bar.AddChild(new Control { CustomMinimumSize = new Vector2(wide, 0), MouseFilter = MouseFilterEnum.Ignore });
        void Add(HBoxContainer bar, string name, int wide, Action pressed, Color? border = null)
        {
            var button = new Button { Name = name, CustomMinimumSize = new Vector2(wide, 56), FocusMode = FocusModeEnum.None };
            button.AddThemeFontSizeOverride("font_size", 14);
            button.AddThemeColorOverride("font_color", Paper);
            button.AddThemeStyleboxOverride("normal", Panel(Ink, 6, border ?? new Color(0.35f, 0.28f, 0.38f)));
            button.AddThemeStyleboxOverride("hover", Panel(new Color(0.22f, 0.15f, 0.25f, 0.95f), 6, Gold));
            button.AddThemeStyleboxOverride("pressed", Panel(new Color(0.40f, 0.28f, 0.14f, 0.95f), 6, Gold));
            button.AddThemeStyleboxOverride("disabled", Panel(Ink with { A = 0.6f }, 6));
            button.Pressed += pressed;
            bar.AddChild(button);
            _buttons[name] = button;
        }

        _morning = Bar();
        foreach (var tool in new[] { Tool.Seat, Tool.Post, Tool.Lamp, Tool.Mirror, Tool.Wall, Tool.Remove }) Add(_morning, tool.ToString(), 92, () => ToolPicked?.Invoke(tool));
        Add(_morning, "Undo", 68, () => UndoAsked?.Invoke());
        Gap(_morning, 8);
        foreach (var light in Enum.GetValues<HouseLight>()) Add(_morning, $"Light{light}", 76, () => LightPicked?.Invoke(light));
        Gap(_morning, 8);
        for (int i = 0; i < 3; i++)
        {
            int act = i;
            Add(_morning, $"Act{i}", 74, () => ActPicked?.Invoke(act));
        }
        Gap(_morning, 8);
        Add(_morning, "Open", 150, () => OpenAsked?.Invoke(), Gold);

        _evening = Bar();
        for (int i = 0; i < 3; i++)
        {
            int hand = i;
            Add(_evening, $"Hand{i}", 210, () => HandPicked?.Invoke(hand), OperaModels.HandColors[i]);
        }
        Gap(_evening, 12);
        Add(_evening, "Lime", 150, () => LimeAsked?.Invoke());
        Gap(_evening, 12);
        Add(_evening, "Pause", 90, () => PauseAsked?.Invoke());
        Add(_evening, "Faster", 90, () => FasterAsked?.Invoke());
    }

    /// <summary>The middle of a button, for a script that clicks it.</summary>
    public Vector2 ButtonAt(string name) => _buttons[name].GetGlobalRect().GetCenter();

    private void Set(string name, string text, bool on = false, bool enabled = true)
    {
        var b = _buttons[name];
        if (b.Text != text) b.Text = text;
        b.Disabled = !enabled;
        var color = on ? Gold : Paper;
        if (b.GetThemeColor("font_color") != color)
        {
            b.AddThemeColorOverride("font_color", color);
            b.AddThemeColorOverride("font_hover_color", color);
        }
    }

    private void ShowBars()
    {
        _morning.Visible = _game.Phase == Phase.Building && !SheetShown;
        _evening.Visible = _game.Phase == Phase.Show && !SheetShown;
        if (_morning.Visible)
        {
            Set("Seat", "1  Seat\n£8", State.Tool == Tool.Seat);
            Set("Post", $"2  Usher\n£14 + £{OperaDefs.Upkeep(OperaDefs.Post)}", State.Tool == Tool.Post);
            Set("Lamp", "3  Lamp\n£16 + £3", State.Tool == Tool.Lamp);
            Set("Mirror", "4  Mirror\n£24", State.Tool == Tool.Mirror);
            Set("Wall", "5  Walls\nopen, close", State.Tool == Tool.Wall);
            Set("Remove", "6  Remove\nhalf back", State.Tool == Tool.Remove);
            Set("Undo", "Undo\nU", enabled: _game.UndoCount > 0);
            foreach (var light in Enum.GetValues<HouseLight>())
                Set($"Light{light}", $"{(light == HouseLight.Lit ? "Hall lit" : light == HouseLight.Half ? "Hall half" : "Hall dark")}\n£{OperaGame.GasOf(light)}", _game.HouseLight == light);
            string[] acts = ["Act 1\nquiet", "Act 2\nloud", "Act 3\ndark"];
            for (int i = 0; i < 3; i++) Set($"Act{i}", acts[i], State.Act == i);
            Set("Open", "Open the doors\nEnter", true);
        }
        if (!_evening.Visible) return;
        foreach (var hand in _game.Hands)
        {
            string doing = hand.Task switch
            {
                HandTask.Idle => "is free", HandTask.Walk => "walks",
                HandTask.Tend when _game.AgentOf(hand).Moving => $"to {Weak.Of(hand.Thing).Name}",
                HandTask.Tend when _game.IsBroken(hand.Thing) && !_game.IsMending(hand) => $"too late at {Weak.Of(hand.Thing).Name}",
                HandTask.Tend when hand.Done > 0 => $"mends {Weak.Of(hand.Thing).Name}",
                HandTask.Tend => $"watches {(hand.Thing == Weak.Singer ? "over Ilaria" : Weak.Of(hand.Thing).Name)}",
                HandTask.Relight => _game.AgentOf(hand).Moving ? "to a lamp" : "is at a lamp", _ => "calms people",
            };
            Set($"Hand{hand.Index}", $"{hand.Index + 1}  {hand.First}\n{doing}", State.Chosen == hand.Index);
        }
        double wait = _game.LimeWait;
        Set("Lime", "L  Lime light\n" + (State.Pointing ? "click a place" : _game.IsBroken("lime") ? "is out" : _game.Act == 0 ? "only in the acts" : wait > 0 ? $"in {wait:0} s" : "all eyes there"), State.Pointing, _game.WhyNotLime().IsNone);
        Set("Pause", State.Paused ? "Go on\nSpace" : "Pause\nSpace", State.Paused);
        Set("Faster", $"{State.Speed}x\nF", State.Speed > 1);
    }

    // ---- what is said ----

    public void Say(string text)
    {
        Heard?.Invoke(text);
        _lines.RemoveAll(l => l.Text == text);
        _lines.Add((text, 5 + text.Length * 0.045));
        if (_lines.Count > 6) _lines.RemoveAt(0);
    }

    public void Say(OperaNews n) => Say(Tint(n.Kind switch
    {
        NewsKind.Deed or NewsKind.Looms or NewsKind.Happened or NewsKind.Trouble or NewsKind.Sign => Bad,
        NewsKind.Mended or NewsKind.DrivenOff or NewsKind.Averted or NewsKind.CueDone or NewsKind.Rested => Good,
        NewsKind.Cue or NewsKind.Noise or NewsKind.Fled => Gold,
        NewsKind.Glimpse => new Color(0.70f, 0.95f, 1f),
        _ => Paper,
    }, n.Text));

    public void Forget() => _lines.Clear();

    /// <summary>What nobody saw this evening, and why, for the bill. Not in a save: after loading it begins anew.</summary>
    public List<string> Unseen { get; } = new();

    private static string Times(int n) => n switch { 0 => "never", 1 => "once", 2 => "twice", _ => $"{n} times" };

    /// <summary>Words beside the mouse: what a click there does. Empty for none. Bbcode.</summary>
    public void Hint(string text, Vector2 mouse)
    {
        _hintBox.Visible = text.Length > 0 && !SheetShown && mouse != Vector2.Zero;
        if (!_hintBox.Visible) return;
        if (Put(_hint, text)) _hintBox.ResetSize();
        var room = GetViewportRect().Size;
        var at = mouse + new Vector2(20, 18);
        if (at.X + _hintBox.Size.X > room.X - 8) at.X = mouse.X - _hintBox.Size.X - 14;
        if (at.Y + _hintBox.Size.Y > room.Y - 84) at.Y = mouse.Y - _hintBox.Size.Y - 14;
        _hintBox.Position = at;
    }

    private bool Put(RichTextLabel label, string text)
    {
        if (_shown.GetValueOrDefault(label) == text) return false;
        label.Text = _shown[label] = text;
        return true;
    }

    // ---- per frame ----

    public override void _Process(double delta)
    {
        if (!SheetShown && State.Held == null)
            for (int i = _lines.Count - 1; i >= 0; i--)
            {
                _lines[i] = (_lines[i].Text, _lines[i].Left - delta);
                if (_lines[i].Left <= 0) _lines.RemoveAt(i);
            }
        ShowBars();
        _list.QueueRedraw();
        string guide = SheetShown ? "" : Guide();
        _guideBox.Visible = guide.Length > 0;
        if (Put(_guide, guide)) _guideBox.ResetSize();
        _logBox.Visible = _lines.Count > 0 && !SheetShown;
        if (Put(_log, string.Join("\n", _lines.Select(l => l.Text))))
        {
            _logBox.ResetSize();
            (_logBox.OffsetTop, _logBox.OffsetBottom) = (-84 - _logBox.Size.Y, -84);
        }
        if ((_refreshIn -= delta) > 0) return;
        _refreshIn = 0.15;
        Put(_left, Left());
        Put(_right, Right());
    }

    /// <summary>The one thing that matters most now.</summary>
    private string Guide()
    {
        if (_game.Phase == Phase.Building)
        {
            var open = _game.InPlay.Where(k => k != Weak.Singer && _game.Forecast.CountAt(State.Act, _game.PlaceOf(k)) == 0).Select(k => Weak.Of(k).Name).ToArray();
            string list = open.Length <= 3 ? string.Join(", ", open) : string.Join(", ", open.Take(3)) + $" and {open.Length - 3} more";
            return open.Length == 0 ? $"In act {State.Act + 1} somebody will see each of the things It is after; only empty floor lies in the haze. Look at the other acts ({Key("Tab")}), or open the doors ({Key("Enter")})."
                : $"In act {State.Act + 1} nobody will see {Tint(Blue, list)}. Where the haze lies, It can act.";
        }
        if (_game.Phase != Phase.Show) return "";
        if (State.Held != null) return $"Time stands still. Read what it says on the right, then {Tint(Good, "click to go on")}.";
        if (_game.Looming is { } left)
            return Tint(Bad, $"{_game.Purpose.Looms}!  " + (_game.CanAvert ? $"{left:0} s: click one of the red crosses to put it right." : $"{left:0} s, and there is no spare part left to put anything right."));
        if (_game.CanBind && _game.Stirring.Count == 0)
            return Tint(new Color(0.70f, 0.95f, 1f), "The last act: It can be laid to rest.") + (_game.RuledOut.Count >= Relic.All.Count - 1
                ? $" It lives in {Relic.All.First(r => !_game.RuledOut.Contains(r.Key)).Name}. Wait until that stirs, then point the lime light at it ({Key("L")})."
                : $" When It rests, two things in the hall stir, and It lives in one of them. Then point the lime light there ({Key("L")}).");
        if (_game.CanBind)
            return $"{Tint(new Color(0.70f, 0.95f, 1f), "One of the two things that stir is where It lives.")} Point the lime light at it now ({Key("L")}): with {OperaGame.BindEyes} pairs of eyes on it for {OperaGame.BindSeconds:0} seconds, It is laid to rest.";
        return "";
    }

    private string Left()
    {
        var text = $"[font_size=18]{Tint(Gold, _game.Tonight.Name)}[/font_size]  {Tint(Dim, $"{_game.EveningIndex + 1} of {Evening.All.Count}")}\n";
        if (_game.Phase == Phase.Show)
        {
            string part = _game.Part switch { Part.Doors => "The guests come in", Part.PauseOne or Part.PauseTwo => "Pause", Part.Curtain => "The curtain falls", _ => $"Act {_game.Act}: {(_game.Act == 1 ? "quiet" : _game.Act == 2 ? "loud" : "dark")}" };
            text += $"[b]{part}[/b]  {(int)_game.PartLeft / 60}:{(int)_game.PartLeft % 60:00}\n";
        }
        else foreach (string hint in _game.Hints) text += Tint(Paper, $"[i]{hint}[/i]") + "\n";
        var plots = _game.Suspected.Select(Plot.Of).ToArray();
        text += "\n" + (plots.Length == 1 ? "It means to " : "It means to do one of these: ") + string.Join(", or ", plots.Select(p => Tint(Bad, p.Name))) + $". For that it needs {Plot.Enough} of the 5 things.";
        return text;
    }

    private static string Pounds(int n) => n < 0 ? $"-£{-n}" : $"£{n}";

    private string Right()
    {
        string text = $"[font_size=22]{Tint(Gold, $"£{_game.Money}")}[/font_size]    good name {Tint(Gold, _game.Reputation.ToString())}\n";
        if (_game.Phase == Phase.Building)
        {
            var (rent, wages, gas) = _game.Costs();
            var forecast = _game.Forecast;
            int patron = _game.PatronHere ? OperaGame.PatronPays : 0;
            int low = forecast.Takings * 68 / 100 + patron - rent - wages - gas, high = forecast.Takings * 87 / 100 + patron - rent - wages - gas;
            text += $"\nGuests tonight: {forecast.Guests}" + (_game.Seats().Count() < _game.Demand ? Tint(Good, $"  ({_game.Demand} want to come: more seats!)") : Tint(Dim, $"  (as many as want to come)"))
                + $"\nTickets: up to £{forecast.Takings}" + (patron > 0 ? $"\nThe patron: £{patron}" : "")
                + $"\n{Tint(Dim, $"rent £{rent}, wages £{wages}, gas £{gas}")}\nIt will bring about {Tint(low < 0 ? Bad : Good, $"{Pounds(low)} to {Pounds(high)}")}";
            if (_game.Money + low < 0) text += "\n" + Tint(Bad, "A poor evening could ruin the house!");
        }
        else if (_game.Phase == Phase.Show)
        {
            var color = _game.Applause >= 62 ? Good : _game.Applause >= 45 ? Gold : Bad;
            text += $"\nApplause {Tint(color, $"{_game.Applause}")}  {Tint(color, new string('|', _game.Applause / 4))}\nGuests: {_game.Guests.Count(g => !g.Leaving)}\n"
                + $"Spare parts tonight: {Tint(_game.Spares > 0 ? Good : Bad, _game.Spares.ToString())}\n{Tint(OperaModels.UsherColor.Lightened(0.35f), "In red: your ushers")}\n{Tint(Dim, _game.Act switch { 1 => "A noise turns every head", 2 => "A noise turns only heads nearby", 3 => "Unlit places are not seen", _ => "Everybody looks about" })}";
        }
        if (_game.RuledOut.Count > 0) text += "\n\n" + Tint(Dim, "It does not live in " + string.Join(", ", _game.RuledOut.Select(k => Relic.Of(k).Name)) + ".");
        text += "\n\n" + Tint(Dim, _game.Phase == Phase.Building ? "H help   F5 save   F9 load" : "V haze   H help   F5 save   F9 load");
        return text;
    }

    // ---- pages ----

    public bool SheetShown => _sheetBox != null && _sheetBox.Visible;

    /// <summary>False if there was none, or it stays (the end).</summary>
    public bool CloseSheet()
    {
        if (!SheetShown || _game.Over) return false;
        _veil.Visible = _sheetBox.Visible = false;
        return true;
    }

    private void Sheet(string text, bool newspaper = false)
    {
        _sheetStyle.BgColor = newspaper ? new Color(0.93f, 0.89f, 0.79f) : Ink with { A = 0.97f };
        _sheet.AddThemeColorOverride("default_color", newspaper ? new Color(0.13f, 0.10f, 0.09f) : Paper);
        Put(_sheet, text);
        _veil.Visible = _sheetBox.Visible = true;
        _sheetBox.ResetSize();
        _sheetBox.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
    }

    private static string Title(string text) => $"[center][font_size=34]{Tint(Gold, text)}[/font_size][/center]\n\n";
    private static string GoOn(string text) => $"\n\n[center]{Tint(Good, text)}[/center]";

    public void ShowIntro() => Sheet(Title("Full House")
        + $"The Halcyon is a small opera house, and something lives in it. You have five evenings to save the season.\n\n"
        + $"[b]It can only act where nobody is looking.[/b]\n\n"
        + $"{Tint(Gold, "In the morning")} you build, and time stands still. The {Tint(Blue, "dark haze")} shows what nobody will see tonight. An eye hangs over everything It can tamper with: "
        + $"{Tint(Good, "open")} if somebody will see it, {Tint(Blue, "shut")} if nobody will. Seats bring money, and guests see what lies before them. Ushers see where nobody sits. Lamps, mirrors and gaps in the walls let people see more.\n\n"
        + $"{Tint(Gold, "In the evening")} you have three people to send about. Whatever trembles with a {Tint(Bad, "red ring")} is being tampered with: "
        + $"[b]click it[/b], and whoever is nearest runs there. If anybody sees it in time, It lets go. If not, it is done. There is one spare part each evening: click what is done to put it right, or keep the part for the last moment.\n\n"
        + $"Once three of the five things It needs are done, it happens. It must not come to that."
        + GoOn("Click to begin"));

    public void ShowHelp() => Sheet(Title("Help")
        + $"{Tint(Gold, "In the morning")}\n{Key("1 to 6")} what to build: click where it goes; bright cells are what it would let people see     {Key("R")} turn an usher\n"
        + $"{Key("Tab")} the next act: each act has other light     {Key("U")} undo     {Key("right click")} empty hand     {Key("Enter")} open the doors\n"
        + "A lit hall lets people see more of it, but the audience likes the dark: it costs applause. So does every gap in the walls.\n"
        + $"{Tint(Violet, "Violet haze")}: somebody looks there, but there is too little light.\n\n"
        + $"{Tint(Gold, "In the evening")}\n{Key("Left click")} on anything that can be watched, mended, lit or calmed: the nearest who is free goes. {Key("1 2 3")} choose who goes instead; then the floor can be clicked as well.\n"
        + $"{Key("L")} the lime light: every guest looks where you point it, for {OperaGame.LimeSeconds} seconds\n"
        + $"{Tint(Gold, "Gold rings")} are what the piece asks for: somebody has to be there in time, or the audience hisses\n"
        + $"Dashed lines after a deed come from those who missed it: {Tint(Gold, "gold")} had turned round, {Tint(Violet, "violet")} had too little light, grey looked elsewhere. A line in the color of one of your people is their way\n"
        + "Those in red are your ushers. The mouse over anything or anybody says what it is\n"
        + $"{Key("Space")} pause (orders can be given)     {Key("F")} faster     {Key("V")} haze on or off\n\n"
        + "When nothing is unseen, It makes a noise so that heads turn, or puts out a lamp nobody watches. In the quiet act a noise turns heads in the whole house, in the loud one only nearby. "
        + "Whoever is frightened three times leaves. A mirror shows It to those who look into it.\n"
        + "While It rests, two things in the hall stir, with pale rings: one is what It is bound to, the other changes. Find out which before the last evening.\n\n"
        + $"{Key("W A S D")} move the view   {Key("Q E")} turn it   {Key("Z X")} tilt it   {Key("wheel")} nearer   {Key("Home")} back     {Key("F5")} save   {Key("F9")} load   {Key("F8")} start again"
        + GoOn("Click to go on"));

    /// <summary>A few words when something happens for the first time, while the time stands still. Null takes them away.</summary>
    public void Teach(string? what)
    {
        _lessonBox.Visible = what != null;
        if (what == null) return;
        Put(_lesson, what switch
        {
            "show" => $"[b]The guests come in.[/b] The haze now shows what nobody sees [i]at this moment[/i]. Your three people are Odalys, Tam and Posy. Send them by clicking the signs, best to where the eye is shut. {Key("Space")} stops the time.",
            "sign" => $"{Tint(Bad, "Something trembles!")} When the red ring is full, it is done. [b]Click it now:[/b] whoever is nearest runs there and looks.",
            "deed" => $"{Tint(Bad, "It has acted.")} The lines show whose view was missing: {Tint(Gold, "gold")} for those who had turned round for a noise, {Tint(Violet, "violet")} where it was too dark, grey where nobody looks at all. Tomorrow morning you can do something about that.",
            "cue" => $"{Tint(Gold, "The piece needs somebody.")} Click the gold ring: whoever is there in time earns applause; if nobody is, the audience hisses.",
            _ => $"{Tint(Bad, "Three things are done, and It is about to have what it wants.")} Put one of them right before the time runs out: click a red cross. That takes the spare part, and you have one each evening; without it nothing can be put right.",
        } + $"\n[center]{Tint(Good, "Click to go on")}[/center]");
        _lessonBox.ResetSize();
        (_lessonBox.OffsetBottom, _lessonBox.OffsetTop) = (-110, -110 - _lessonBox.Size.Y);
    }

    public void ShowBill()
    {
        var b = _game.Bills[^1];
        Color ink = new(0.13f, 0.10f, 0.09f), red = new(0.62f, 0.10f, 0.08f), faint = new(0.42f, 0.36f, 0.32f);
        string Line(string what, int pounds) => $"[cell]{what}[/cell][cell]   {Tint(pounds < 0 ? red : ink, $"{(pounds < 0 ? "-" : "")}£{Math.Abs(pounds)}")}[/cell]";
        string what = b.Purposed ? $"It wanted to {Plot.Of(b.Purpose).Name}, and it did." : $"It wanted to {Plot.Of(b.Purpose).Name}. It did not get that far.";
        int name = b.ReputationAfter - b.ReputationBefore;
        Sheet($"[center]{Tint(faint, $"THE LANTERN STREET COURIER   -   the morning after {_game.Tonight.Name.ToLowerInvariant()}")}\n\n[font_size=38][b]{b.Headline}[/b][/font_size]\n[i]{b.Report}[/i][/center]\n\n"
            + $"[table=2]{Line($"Tickets of {b.Came - b.Fled} guests, applause {b.Applause}", b.Tickets)}{(b.Subsidy > 0 ? Line("The patron", b.Subsidy) : "")}{Line("Rent", -b.Rent)}{Line("Wages", -b.Wages)}{Line("Gas", -b.Gas)}{(b.Repairs > 0 ? Line("Repairs", -b.Repairs) : "")}"
            + $"{Line("[b]In the till now[/b]", b.After)}[/table]\n\n{what} It was seen and let go {Times(b.Foiled)}."
            + (Unseen.Count > 0 ? "\n\n[b]Where nobody looked[/b]\n" + string.Join("\n", Unseen.TakeLast(5)) + "\n" : "")
            + $"\nThe good name of the house: {b.ReputationAfter} ({Tint(name < 0 ? red : ink, $"{name:+0;-0;0}")})\n\n[center]{Tint(red, "Click to go on")}[/center]", newspaper: true);
    }

    /// <summary>What is new this morning.</summary>
    public void ShowMorning()
    {
        var plots = _game.Suspected.Select(Plot.Of).ToArray();
        Sheet(Title(_game.Tonight.Name) + $"{_game.Tonight.News}\n\n"
            + $"{Tint(Gold, "Found this morning:")}\n" + string.Join("\n", _game.Hints.Select(h => $"   [i]{h}[/i]"))
            + $"\n\nSo it means to {string.Join(", or to ", plots.Select(p => Tint(Bad, p.Name)))}."
            + (_game.Tonight.Places > 1 ? $"\n{Tint(Bad, $"It has grown stronger: it can be in {(_game.Tonight.Places == 2 ? "two" : "three")} places at once.")}" : "")
            + (_game.Finding.Length > 0 ? $"\n\n{Tint(new Color(0.70f, 0.95f, 1f), _game.Finding)}" : "")
            + GoOn("Click to go to work"));
    }

    public void ShowEnd()
    {
        var b = _game.Bills.Count > 0 ? _game.Bills[^1] : null;
        var (title, text) = _game.Ending switch
        {
            Ending.LaidToRest => ("Laid to rest", $"It lived in {_game.Heart.Name}. The whole house looked at it, and that was more than It could bear. The season is saved, and so is the Halcyon, for good."),
            Ending.SeasonSaved => ("The season is saved", $"The gala is over, and the house still stands. It is still there, somewhere: it lives in {_game.Heart.Name}. Next year it will be back."),
            Ending.Chandelier => ("The chandelier has come down", "On a full house. Nobody was badly hurt, but nobody will ever sit under that ceiling again."),
            Ending.SingerGone => ("Ilaria Fenn is gone", "She did not even take her shoes. Without a voice there is no opera."),
            _ => ("The till is empty", "The rent is due and cannot be paid. On Monday the Halcyon becomes a warehouse for carpets."),
        };
        Sheet(Title(title) + $"[center]{text}[/center]\n\n"
            + (b != null ? $"[center][i]{b.Headline}[/i]\n\nEvening {_game.EveningIndex + 1} of {Evening.All.Count}      £{_game.Money}      good name {_game.Reputation}\n"
                + $"It was seen and let go {Times(_game.Bills.Sum(x => x.Foiled))}; nobody looked {Times(_game.Bills.Sum(x => x.Deeds))}[/center]" : "")
            + (_game.Won ? "" : $"\n\n[center]{Tint(Dim, $"It meant to {_game.Purpose.Name}, and it lives in {_game.Heart.Name}.")}[/center]")
            + $"\n\n[center]{Tint(Good, "R: another season")}      {Tint(Dim, "F9: back to the last quick save")}[/center]");
    }

    // ---- the list of what It needs ----

    /// <summary>
    /// The things in play, one a line: in the morning how many will see each in the three acts, in the evening how it stands with them.
    /// A click on a line is a click on the thing.
    /// </summary>
    private sealed partial class ThingList : Control
    {
        public OperaHud Hud = null!;
        public OperaGame Game = null!;
        public event Action<string>? Picked;
        public event Action<string?>? Hovered;
        private const int High = 21;
        private int _line = -1;
        private string[] _keys = [];

        public ThingList() => MouseExited += () => { _line = -1; Hovered?.Invoke(null); };

        public override void _GuiInput(InputEvent e)
        {
            if (e is InputEventMouseMotion motion)
            {
                int line = (int)((motion.Position.Y - 18) / High);
                if (line == _line) return;
                _line = line;
                Hovered?.Invoke(line >= 0 && line < _keys.Length ? _keys[line] : null);
            }
            else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } && _line >= 0 && _line < _keys.Length) Picked?.Invoke(_keys[_line]);
        }

        public override void _Draw()
        {
            bool morning = Game.Phase == Phase.Building;
            if (!morning) DrawString(ThemeDB.FallbackFont, new Vector2(222, 13), "eyes on it", fontSize: 11, modulate: Dim);
            _keys = Game.InPlay.ToArray();
            CustomMinimumSize = new Vector2(268, 20 + _keys.Length * High);
            var font = ThemeDB.FallbackFont;
            void Text(float x, float y, string text, Color color, int size = 14) => DrawString(font, new Vector2(x, y), text, fontSize: size, modulate: color);
            if (morning)
            {
                Text(160, 13, "act 1", Hud.State.Act == 0 ? Gold : Dim, 12);
                Text(196, 13, "act 2", Hud.State.Act == 1 ? Gold : Dim, 12);
                Text(232, 13, "act 3", Hud.State.Act == 2 ? Gold : Dim, 12);
            }
            for (int i = 0; i < _keys.Length; i++)
            {
                string key = _keys[i];
                float y = 18 + i * High;
                if (i == _line) DrawRect(new Rect2(-4, y, Size.X + 8, High), new Color(1, 1, 1, 0.08f));
                bool broken = !morning && Game.IsBroken(key), sign = !morning && Game.Signs.Contains(key);
                Text(2, y + 15, Capital(Weak.Of(key).Name), broken || sign ? Bad : Paper);
                if (morning)
                {
                    if (key == Weak.Singer)
                    {
                        Text(160, y + 15, "in the pauses", Dim, 12);
                        continue;
                    }
                    for (int act = 0; act < 3; act++)
                    {
                        var cell = Game.PlaceOf(key);
                        int n = Game.Forecast.CountAt(act, cell), dark = Game.Forecast.DarkAt(act, cell);
                        var at = new Vector2(174 + 36 * act, y + High / 2f);
                        if (n > 0) Text(at.X - font.GetStringSize(n.ToString(), fontSize: 13).X / 2, y + 15, n.ToString(), Good, 13);
                        else
                        {
                            string none = dark > 0 ? "dark" : "0";
                            Text(at.X - font.GetStringSize(none, fontSize: 13).X / 2, y + 15, none, dark > 0 ? Violet : Blue, 13);
                        }
                    }
                }
                else
                {
                    var cue = Game.Cues.FirstOrDefault(c => c.Cue.Thing == key);
                    var guard = Game.Hands.FirstOrDefault(h => h.Task == HandTask.Tend && h.Thing == key);
                    if (sign) Text(160, y + 15, "TREMBLES", Bad, 12);
                    else if (cue.Cue != null) Text(160, y + 15, $"needed: {cue.Left:0} s", Gold, 12);
                    else if (broken) Text(160, y + 15, guard?.Done > 0 ? "being mended" : "done", Bad, 12);
                    else if (guard != null) Text(160, y + 15, guard.First, OperaModels.HandColors[guard.Index], 12);
                    if (sign || broken) continue;
                    if (key == Weak.Singer)
                    {
                        bool stage = Game.Act > 0, seen = Game.WhoSees(key) != null;
                        Text(212, y + 15, stage ? "on stage" : seen ? "seen" : "alone", stage || seen ? Good : Blue, 12);
                        continue;
                    }
                    int eyes = Hud.EyesOn(Game.PlaceOf(key));
                    var there = new Vector2(252, y + High / 2f);
                    if (eyes > 0) Text(there.X - font.GetStringSize(eyes.ToString(), fontSize: 13).X / 2, y + 15, eyes.ToString(), Good, 13);
                    else Text(there.X - font.GetStringSize("0", fontSize: 13).X / 2, y + 15, "0", Blue, 13);
                }
            }
        }

        private static string Capital(string s) => char.ToUpperInvariant(s[0]) + s[1..];
    }
}
