using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Opera;
using Sim;

/// <summary>
/// Everything written on the screen of Full House: what It is after and what will be seen of that, the money, how the evening goes, the
/// three who can be sent, the buttons in their groups, and the pages to be read. It reads the game and changes nothing; what is picked
/// it passes on.
/// </summary>
public partial class OperaHud : Control
{
    private static UiColours C => Ui.Colours;
    /// <summary>Colours that mean something only here: seen by nobody, looked at but too dark, and It itself.</summary>
    public static readonly Color Blue = new(0.52f, 0.60f, 1f), Violet = new(0.80f, 0.55f, 1f), Pale = new(0.70f, 0.95f, 1f);

    /// <summary>What the scene knows and the rules do not.</summary>
    public readonly record struct View(int Act, int? Chosen, bool Paused, string? Held, bool Covered);
    public View State;
    /// <summary>How many see a cell at this moment.</summary>
    public Func<Int3, int> EyesOn { get; set; } = _ => 0;

    /// <summary>The buttons, to be set before this goes on show: what is built, the menu and the doors, and those of the evening.</summary>
    public IReadOnlyList<GameAction> BuildActions { get; set; } = [];
    public IReadOnlyList<GameAction> DoorActions { get; set; } = [];
    public IReadOnlyList<GameAction> EveningActions { get; set; } = [];

    private OperaGame _game = null!;
    private RichTextLabel _left = null!, _right = null!, _hint = null!, _guide = null!, _lesson = null!;
    private PanelContainer _leftBox = null!, _rightBox = null!, _hintBox = null!, _guideBox = null!, _lessonBox = null!;
    private ThingList _list = null!;
    private StateBar _state = null!;
    private HBoxContainer _morning = null!;
    private ActionBar _evening = null!;
    private Toast _toast = null!;
    private Sheet _sheet = null!;
    private readonly List<ActionBar> _bars = new();
    private readonly List<HandCard> _cards = new();
    private readonly Dictionary<RichTextLabel, string> _shown = new();
    private double _refreshIn;

    private const float LeftWide = 300, RightWide = 270, BarHigh = 76, HeadingHigh = 26;
    /// <summary>Where the panel on the left ends.</summary>
    public const float LeftEdge = Ui.Margin + LeftWide + 24;

    public event Action<int>? ActPicked, HandPicked;
    public event Action<HouseLight>? LightPicked;
    public event Action<string>? ThingPicked;
    public event Action<string?>? ThingHovered;
    /// <summary>The button of a page or of a lesson: to go on, to begin another season, to load.</summary>
    public event Action? GoOnAsked, AgainAsked, LoadAsked;
    /// <summary>Every line that is said, for the log of a script.</summary>
    public event Action<string>? Heard;

    public static OperaHud Create(OperaGame game)
    {
        var hud = new OperaHud { _game = game, Name = "OperaHud", MouseFilter = MouseFilterEnum.Ignore };
        hud.SetAnchorsPreset(LayoutPreset.FullRect);
        return hud;
    }

    private static string Tint(Color color, string text) => Ui.Tint(color, text);
    private static string Key(string keys) => Ui.Key(keys);
    private static string Small(string text) => $"[font_size={Ui.Small}]{text}[/font_size]";
    private static string Capital(string s) => char.ToUpperInvariant(s[0]) + s[1..];
    private static string Pounds(int n) => n < 0 ? $"-£{-n}" : $"£{n}";

    public static string TitleOf(string def) => def switch
    {
        OperaDefs.Seat => "A seat", OperaDefs.Post => "An usher", OperaDefs.Lamp => "A gas lamp", OperaDefs.Mirror => "A tall mirror", OperaDefs.Panel => "A piece of wall", _ => def.Replace('_', ' '),
    };

    public override void _Ready()
    {
        // Left: the evening, what It is after, and how it stands with each of those things.
        _leftBox = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Position = new Vector2(Ui.Margin, Ui.Margin) };
        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 10);
        _left = Ui.RichText(LeftWide);
        _list = new ThingList { Hud = this, Game = _game, CustomMinimumSize = new Vector2(LeftWide, 10), MouseDefaultCursorShape = CursorShape.PointingHand };
        _list.Picked += key => ThingPicked?.Invoke(key);
        _list.Hovered += key => ThingHovered?.Invoke(key);
        column.AddChild(_left);
        column.AddChild(_list);
        _leftBox.AddChild(column);
        AddChild(_leftBox);

        // Right: the money.
        (_rightBox, _right) = Ui.TextBox(RightWide);
        AddChild(_rightBox);

        // Above: in the morning what will not be seen, in the evening how it goes.
        (_guideBox, _guide) = Ui.TextBox(620, 10);
        AddChild(_guideBox);
        _state = new StateBar { Game = _game, Hud = this, MouseFilter = MouseFilterEnum.Ignore };
        _state.SetAnchorsPreset(LayoutPreset.CenterTop);
        _state.Position = new Vector2(-StateBar.Wide / 2, Ui.Margin);
        _state.Size = new Vector2(StateBar.Wide, StateBar.High);
        AddChild(_state);

        // Below: the three who can be sent, and the buttons.
        foreach (var hand in _game.Hands)
        {
            int index = hand.Index;
            var card = new HandCard { Game = _game, Hud = this, Index = index, MouseDefaultCursorShape = CursorShape.PointingHand };
            card.SetAnchorsPreset(LayoutPreset.BottomLeft);
            card.Position = new Vector2(Ui.Margin, -Ui.Margin + Ui.Gap - (HandCard.High + Ui.Gap) * (_game.Hands.Count - index));
            card.Size = new Vector2(HandCard.Wide, HandCard.High);
            card.Clicked += () => HandPicked?.Invoke(index);
            AddChild(card);
            _cards.Add(card);
        }
        BuildBars();

        AddChild(_toast = Toast.Create(0));
        (_hintBox, _hint) = Ui.TextBox(0, 9);
        _hintBox.Visible = false;
        AddChild(_hintBox);

        // Beside the house, so that it covers nothing it speaks of.
        _lessonBox = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        _lessonBox.AddThemeStyleboxOverride("panel", Ui.Box(C.Panel with { A = 0.97f }, 16, C.Accent, 2));
        var lines = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        lines.AddThemeConstantOverride("separation", 14);
        lines.AddChild(_lesson = Ui.RichText(RightWide - 8));
        var on = Ui.Button("Go on  (Enter)", () => GoOnAsked?.Invoke(), "play");
        Sheet.MakeMain(on);
        lines.AddChild(on);
        _lessonBox.AddChild(lines);
        AddChild(_lessonBox);

        AddChild(_sheet = Sheet.Create());
    }

    // ---- the buttons ----

    private void BuildBars()
    {
        _morning = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.End };
        _morning.AddThemeConstantOverride("separation", 24);
        _morning.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomWide);
        (_morning.OffsetTop, _morning.OffsetBottom, _morning.OffsetLeft, _morning.OffsetRight) = (-Ui.Margin - BarHigh - HeadingHigh, -Ui.Margin, Ui.Margin, -Ui.Margin);
        AddChild(_morning);

        void Group(string heading, Control what)
        {
            var group = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.End };
            group.AddThemeConstantOverride("separation", 4);
            if (heading.Length > 0)
            {
                var label = Ui.RichText(0, Ui.Small);
                label.Text = heading;
                group.AddChild(label);
            }
            group.AddChild(what);
            _morning.AddChild(group);
        }
        ActionBar Bar(IReadOnlyList<GameAction> actions)
        {
            var bar = ActionBar.Create(actions);
            _bars.Add(bar);
            return bar;
        }
        string Heading(string text) => Tint(C.Accent, $"[b]{text}[/b]");

        Group(Heading("BUILD"), Bar(BuildActions));
        Group(Heading("LIGHT IN THE HALL"), new Choice
        {
            Items = Enum.GetValues<HouseLight>().Select(l => (l.ToString(), $"£{OperaGame.GasOf(l)}", l switch
            {
                HouseLight.Dark => "The audience likes it dark, but sees little beside the stage.",
                HouseLight.Half => "People see more of the hall. The evening begins with 8 applause less.",
                _ => "People see most of the hall. The evening begins with 20 applause less.",
            })).ToArray(),
            Now = () => (int)_game.HouseLight, Pick = i => LightPicked?.Invoke((HouseLight)i),
        });
        Group(Heading("LOOK AHEAD") + Tint(C.Dim, "  Tab"), new Choice
        {
            Items = [("Act 1", "quiet", "What will be seen in the first act."), ("Act 2", "loud", "What will be seen in the second act."), ("Act 3", "dark", "What will be seen in the third act: the stage is nearly dark.")],
            Now = () => State.Act, Pick = i => ActPicked?.Invoke(i),
        });
        Group("", Bar(DoorActions));
        AddChild(_evening = Bar(EveningActions));
    }

    /// <summary>The middle of a button, for a script that clicks it.</summary>
    public Vector2 ButtonAt(string name) => _bars.SelectMany(b => b.GetChildren()).OfType<Control>().Single(b => b.Name == name).GetGlobalRect().GetCenter();

    /// <summary>The line of a thing in the list, and what stands beside the mouse now, for a script as well.</summary>
    public Vector2 LineAt(string key) => _list.GetGlobalTransform() * _list.MiddleOf(key);
    public string HintNow => _hintBox.Visible ? _shown[_hint] : "";

    // ---- what is said ----

    public void Say(string text)
    {
        Heard?.Invoke(text);
        _toast.Say(text);
    }

    public void Say(OperaNews n) => Say(Tint(n.Kind switch
    {
        NewsKind.Deed or NewsKind.Looms or NewsKind.Happened or NewsKind.Trouble or NewsKind.Sign => C.Bad,
        NewsKind.Mended or NewsKind.DrivenOff or NewsKind.Averted or NewsKind.CueDone or NewsKind.Rested => C.Good,
        NewsKind.Cue or NewsKind.Noise or NewsKind.Fled => C.Accent,
        NewsKind.Glimpse => Pale,
        _ => C.Text,
    }, n.Text));

    /// <summary>What nobody saw this evening, and why, for the bill. Not in a save: after loading it begins anew.</summary>
    public List<string> Unseen { get; } = new();

    private static string Times(int n) => n switch { 0 => "never", 1 => "once", 2 => "twice", _ => $"{n} times" };

    /// <summary>Words beside the mouse: what a click there does, or more about a panel it is on. Empty for none. Bbcode.</summary>
    public void Hint(string text, Vector2 mouse)
    {
        bool list = _list.GetGlobalRect().HasPoint(mouse), money = _rightBox.GetGlobalRect().HasPoint(mouse);
        if (State.Held == null && !list)
        {
            if (money) text = _game.Phase == Phase.Building ? MoneyInFull() : NameInFull();
            else if (_leftBox.GetGlobalRect().HasPoint(mouse)) text = Found();
        }
        _hintBox.Visible = text.Length > 0 && !State.Covered && mouse != Vector2.Zero;
        if (!_hintBox.Visible) return;
        if (Put(_hint, text)) _hintBox.ResetSize();
        var room = GetViewportRect().Size;
        // Beside the list and under the money, not over their other lines.
        var at = money ? new Vector2(room.X - Ui.Margin - _hintBox.Size.X, _rightBox.GetGlobalRect().End.Y + Ui.Gap)
            : list ? new Vector2(_leftBox.GetGlobalRect().End.X + Ui.Gap, mouse.Y - 20) : mouse + new Vector2(20, 18);
        if (at.X + _hintBox.Size.X > room.X - 8) at.X = mouse.X - _hintBox.Size.X - 14;
        if (at.Y + _hintBox.Size.Y > room.Y - Below) at.Y = mouse.Y - _hintBox.Size.Y - 14;
        _hintBox.Position = at;
    }

    /// <summary>What the buttons take up at the bottom.</summary>
    private float Below => Ui.Margin + BarHigh + Ui.Gap + (_game.Phase == Phase.Building ? HeadingHigh : 0);

    private bool Put(RichTextLabel label, string text)
    {
        if (_shown.GetValueOrDefault(label) == text) return false;
        label.Text = _shown[label] = text;
        return true;
    }

    // ---- per frame ----

    public override void _Process(double delta)
    {
        bool morning = _game.Phase == Phase.Building, evening = _game.Phase == Phase.Show;
        _morning.Visible = morning;
        _evening.Visible = _state.Visible = evening;
        foreach (var card in _cards)
        {
            card.Visible = evening;
            card.QueueRedraw();
        }
        _guideBox.Visible = morning;
        _leftBox.Visible = _rightBox.Visible = morning || evening;
        _state.QueueRedraw();
        _list.Measure();
        _list.QueueRedraw();
        if ((_refreshIn -= delta) <= 0)
        {
            _refreshIn = 0.15;
            if (Put(_left, Left())) _leftBox.ResetSize();
            if (Put(_right, morning ? MoneyMorning() : MoneyEvening())) _rightBox.ResetSize();
        }
        if (morning && Put(_guide, $"[center]{Guide()}[/center]")) _guideBox.ResetSize();

        // The size of these goes by their words. What was said stands under the house, where it covers no sign.
        var room = GetViewportRect().Size;
        _toast.Muted = State.Covered;
        _toast.Position = new Vector2((room.X - _toast.Size.X) / 2, room.Y - Below - _toast.Size.Y);
        _guideBox.Position = new Vector2((room.X - _guideBox.Size.X) / 2, Ui.Margin);
        _rightBox.Position = new Vector2(room.X - Ui.Margin - _rightBox.Size.X, Ui.Margin);
        _lessonBox.Position = new Vector2(room.X - Ui.Margin - _lessonBox.Size.X, room.Y - Below - _lessonBox.Size.Y);
    }

    /// <summary>In the morning: what nobody will see in the act that is looked at.</summary>
    private string Guide()
    {
        var open = _game.InPlay.Where(k => k != Weak.Singer && _game.Forecast.CountAt(State.Act, _game.PlaceOf(k)) == 0).Select(k => Weak.Of(k).Name).ToList();
        if (open.Count == 0) return $"In [b]act {State.Act + 1}[/b] somebody will see each of these things. {Tint(C.Dim, "Look at the other acts as well.")}";
        if (open.Count > 3) open = [.. open.Take(2), $"{open.Count - 2} more"];
        string list = open.Count == 1 ? open[0] : string.Join(", ", open.SkipLast(1)) + " and " + open[^1];
        return $"In [b]act {State.Act + 1}[/b] nobody will see {Tint(Blue, list)}.\n{Tint(C.Dim, "Where the haze lies, nobody looks, and It can act.")}";
    }

    private string Left()
    {
        string text = Small(Tint(C.Accent, $"[b]EVENING {_game.EveningIndex + 1} OF {Evening.All.Count}[/b]")) + $"\n[font_size={Ui.Large}][b]{_game.Tonight.Name}[/b][/font_size]\n";
        if (_game.CanBind)
        {
            string lime = $"Point the lime light ({Key("L")}) ";
            text += Tint(Pale, "[b]It can be laid to rest now.[/b]") + "\n"
                + (_game.Stirring.Count > 0 ? $"One of the two things that stir is where It lives. {lime}at that: {OperaGame.BindEyes} pairs of eyes for {OperaGame.BindSeconds:0} seconds are enough."
                : _game.RuledOut.Count >= Relic.All.Count - 1 ? $"It lives in {Relic.All.First(r => !_game.RuledOut.Contains(r.Key)).Name}. Wait until that stirs. {lime}at it then."
                : $"When It rests, two things in the hall stir. It lives in one of them. {lime}there then.");
        }
        else
        {
            var plots = _game.Suspected.Select(Plot.Of).Select(p => Tint(C.Bad, p.Name)).ToArray();
            text += $"It wants to {string.Join(", or to ", plots)}. It needs {Plot.Enough} things done for that, while nobody looks.";
        }
        if (_game.RuledOut.Count > 0) text += "\n" + Small(Tint(C.Dim, $"It does not live in {string.Join(", ", _game.RuledOut.Select(k => Relic.Of(k).Name))}."));
        return text;
    }

    /// <summary>With the mouse on the words above the list: what they go by.</summary>
    private string Found() => $"{Tint(C.Accent, "[b]Found this morning[/b]")}\n" + string.Join("\n", _game.Hints.Select(h => $"[i]{Broken(h)}[/i]"));

    /// <summary>In lines, for a panel that is as wide as its longest.</summary>
    private static string Broken(string text, int most = 52)
    {
        string all = "", line = "";
        foreach (string word in text.Split(' '))
        {
            if (line.Length + word.Length >= most)
            {
                all += line + "\n";
                line = "";
            }
            line += (line.Length > 0 ? " " : "") + word;
        }
        return all + line;
    }

    // ---- the money ----

    private static string Cash(int money) => Small(Tint(C.Accent, "[b]IN THE TILL[/b]")) + $"\n[font_size={Ui.Title}][b]{Pounds(money)}[/b][/font_size]\n";

    /// <summary>What the evening will bring: with thin applause, and with a lot of it.</summary>
    private (int Low, int High, int Costs, int Patron) Expected()
    {
        var (rent, wages, gas) = _game.Costs();
        int patron = _game.PatronHere ? OperaGame.PatronPays : 0, costs = rent + wages + gas, takings = _game.Forecast.Takings;
        return (takings * 68 / 100 + patron - costs, takings * 87 / 100 + patron - costs, costs, patron);
    }

    private string MoneyMorning()
    {
        var (low, high, costs, _) = Expected();
        int guests = _game.Forecast.Guests, seats = _game.Seats().Count(), want = _game.Demand;
        string text = Cash(_game.Money) + $"Tonight about [b]{Tint(low < 0 ? C.Bad : C.Good, $"{Pounds(low)} to {Pounds(high)}")}[/b]\n"
            + Small(Tint(C.Dim, $"{guests} guests pay up to £{_game.Forecast.Takings}, the evening costs £{costs}.") + "\n"
                + (seats < want ? Tint(C.Good, $"{want - seats} more would come: build seats.") : seats > want ? Tint(C.Warn, $"{seats - want} {(seats - want == 1 ? "seat stays" : "seats stay")} empty: only {want} want to come.") : Tint(C.Dim, "Everybody who wants to come has a seat.")));
        if (_game.Money + low < 0) text += "\n" + Tint(C.Bad, "A poor evening could ruin the house!");
        return text;
    }

    private string MoneyInFull()
    {
        var (rent, wages, gas) = _game.Costs();
        var (_, _, _, patron) = Expected();
        static string Line(string what, string pounds) => $"[cell]{what}      [/cell][cell][right]{pounds}[/right][/cell]";
        int ushers = _game.Posts().Count();
        return "[table=2]" + Line($"Tickets of {_game.Forecast.Guests} guests", $"up to £{_game.Forecast.Takings}") + (patron > 0 ? Line("The patron", $"£{patron}") : "")
            + Line("Rent", $"-£{rent}") + Line(ushers == 0 ? "Wages" : $"Wages, with {ushers} {(ushers == 1 ? "usher" : "ushers")}", $"-£{wages}") + Line("Gas for hall and lamps", $"-£{gas}") + "[/table]\n"
            + Small(Tint(C.Dim, "The more applause, the more the tickets bring.")) + "\n" + NameInFull();
    }

    private string NameInFull() => $"Good name of the house: [b]{_game.Reputation}[/b] of 100\n" + Small(Tint(C.Dim, $"{_game.Demand} people want to come. Good applause makes them more."));

    private string MoneyEvening()
    {
        int guests = _game.Guests.Count(g => !g.Leaving);
        return Cash(_game.Money) + $"{guests} {(guests == 1 ? "guest" : "guests")} in the house\n"
            + (_game.Spares > 0 ? Tint(C.Good, $"{_game.Spares} spare part to mend with") : Tint(C.Bad, "No spare part left tonight"));
    }

    // ---- pages ----

    public bool SheetShown => _sheet != null && _sheet.Visible;
    /// <summary>The help is on show, which may lie over a page that has to come back.</summary>
    public bool HelpShown { get; private set; }

    public void CloseSheet()
    {
        _sheet.Close();
        HelpShown = false;
    }

    private void Page(string title, string text, float width, params (string, string, Action)[] answers)
    {
        HelpShown = false;
        _sheet.Show(title, text, width, answers);
    }

    private (string, string, Action) GoOn(string words) => (words, "play", () => GoOnAsked?.Invoke());

    public void ShowIntro() => Page("Full House",
        "The Halcyon is a small opera house, and something lives in it. [b]It can only act where nobody is looking.[/b] Get through five evenings to save the season.\n\n"
        + $"{Tint(C.Accent, "[b]In the morning[/b]")} you build, and time stands still. The eye over a thing is {Tint(C.Good, "open")} if somebody will see it tonight, and {Tint(Blue, "shut")} if nobody will.\n"
        + $"{Tint(C.Accent, "[b]In the evening[/b]")} you send three people about. When something trembles in a {Tint(C.Bad, "red ring")}, click it before the ring is full.\n\n"
        + $"{Tint(C.Accent, "[b]Start here:[/b]")} nobody sees the gas cock and the trap lever. Put an usher ({Key("2")}) where one of them is in view. Then open the doors.",
        780, GoOn("Begin"));

    public void ShowHelp()
    {
        string Row(string key, string what) => $"[cell]{Key(key)}    [/cell][cell]{what}        [/cell]";
        string Part(string name) => $"[cell]{Tint(C.Dim, $"[b]{name}[/b]")}[/cell][cell] [/cell][cell] [/cell][cell] [/cell]";
        string Note(string what, Color? color = null) => Tint(color ?? C.Accent, $"[b]{what}[/b]");
        Page("Help",
            "[table=4]" + Part("Morning")
            + Row("1 to 6", "what to build; click where it goes") + Row("R", "turn an usher")
            + Row("Tab", "look at the next act") + Row("U", "undo")
            + Row("Right click", "empty hand") + Row("Enter", "open the doors")
            + Part("Evening")
            + Row("Click", "the nearest who is free goes there") + Row("1 2 3", "choose who goes")
            + Row("L", $"lime light: all guests look there, {OperaGame.LimeSeconds} s") + Row("V", "haze on or off")
            + Row("Space", "pause; orders can be given") + Row("F", "faster")
            + Part("Always")
            + Row("W A S D", "move the view") + Row("Wheel", "nearer or farther")
            + Row("Q E Z X", "turn and tilt the view") + Row("Home", "the view as it was")
            + Row("F5", "save") + Row("F9", "load")
            + "[/table]\n\n"
            + $"{Note("Applause:")} the audience likes a dark hall and whole walls. More light and open walls show more, but cost applause.\n"
            + $"{Note("Violet haze:", Violet)} somebody looks there, but it is too dark.   {Note("Gold ring:")} the piece needs somebody there in time.\n"
            + $"{Note("Dashed lines")} show who missed a deed: {Tint(C.Accent, "gold")} had turned round, {Tint(Violet, "violet")} had too little light, grey looked elsewhere.\n"
            + $"{Note("If all is seen,")} It makes a noise so that heads turn, or puts out a lamp nobody watches.\n"
            + $"{Note("Fright:")} whoever is frightened three times leaves. Click people to have them calmed.\n"
            + $"{Note("Mending")} a thing takes the one spare part of the evening. The next morning all is whole again.\n"
            + $"{Note("Where It lives:", Pale)} while It rests, two things in the hall stir. One of them is the same every evening: that one.",
            900, GoOn("Go on"));
        HelpShown = true;
    }

    /// <summary>A few words when something happens for the first time, while the time stands still. Null takes them away.</summary>
    public void Teach(string? what)
    {
        _lessonBox.Visible = what != null;
        if (what == null) return;
        Put(_lesson, what switch
        {
            "show" => $"[b]The guests come in.[/b] The haze now shows what nobody sees [i]at this moment[/i].\n\nSend your three people by clicking a sign, best where the eye is shut. {Key("Space")} stops the time.",
            "sign" => $"{Tint(C.Bad, "[b]Something trembles![/b]")} When the red ring is full, it is done.\n\n[b]Click it now:[/b] whoever is nearest runs there and looks.",
            "deed" => $"{Tint(C.Bad, "[b]It has acted.[/b]")} The lines show who missed it: {Tint(C.Accent, "gold")} had turned round for a noise, {Tint(Violet, "violet")} had too little light, grey looked elsewhere.\n\nTomorrow morning you can do something about that.",
            "cue" => $"{Tint(C.Accent, "[b]The piece needs somebody.[/b]")} Click the gold ring. Whoever is there in time earns applause; if nobody is, the audience hisses.",
            _ => $"{Tint(C.Bad, "[b]It is about to have what it wants.[/b]")} Three things are done. Put one of them right before the time runs out: click a red cross.\n\nThat takes the spare part. You have one each evening.",
        });
        _lessonBox.ResetSize();
    }

    /// <summary>The newspaper, with the bill in it. Its colours are those of paper and ink.</summary>
    public void ShowBill()
    {
        var b = _game.Bills[^1];
        Color paper = new(0.93f, 0.89f, 0.79f), ink = new(0.13f, 0.10f, 0.09f), red = new(0.62f, 0.10f, 0.08f), faint = new(0.42f, 0.36f, 0.32f);
        string Row(string what, string says, Color color) => $"[cell]{what}      [/cell][cell][right]{Tint(color, says)}[/right][/cell]";
        string Line(string what, int pounds) => Row(what, Pounds(pounds), pounds < 0 ? red : ink);
        int name = b.ReputationAfter - b.ReputationBefore;
        var text = Ui.RichText(740);
        text.AddThemeColorOverride("default_color", ink);
        text.Text = $"[center]{Small(Tint(faint, $"THE LANTERN STREET COURIER   -   the morning after {_game.Tonight.Name.ToLowerInvariant()}"))}\n[font_size={Ui.Title}][b]{b.Headline}[/b][/font_size]\n[i]{b.Report}[/i][/center]\n\n"
            + $"[table=2]{Line($"Tickets of {b.Came - b.Fled} guests, applause {b.Applause}", b.Tickets)}{(b.Subsidy > 0 ? Line("The patron", b.Subsidy) : "")}{Line("Rent", -b.Rent)}{Line("Wages", -b.Wages)}{Line("Gas", -b.Gas)}{(b.Repairs > 0 ? Line("Repairs", -b.Repairs) : "")}"
            + $"{Line("[b]In the till now[/b]", b.After)}{Row("Good name of the house", $"{b.ReputationAfter} ({name:+0;-0;0})", name < 0 ? red : ink)}[/table]\n\n"
            + $"It wanted to {Plot.Of(b.Purpose).Name}{(b.Purposed ? ", and it did." : ". It did not get that far.")} It was seen and let go {Times(b.Foiled)}."
            + (Unseen.Count > 0 ? "\n\n[b]Where nobody looked[/b]\n" + Small(string.Join("\n", Unseen.TakeLast(5))) : "");
        var sheet = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        sheet.AddThemeStyleboxOverride("panel", Ui.Box(paper, 24));
        sheet.AddChild(text);
        HelpShown = false;
        _sheet.Show("", sheet, 788, GoOn("The next morning"));
    }

    /// <summary>What is new this morning.</summary>
    public void ShowMorning()
    {
        var plots = _game.Suspected.Select(Plot.Of).Select(p => Tint(C.Bad, p.Name));
        Page(_game.Tonight.Name, $"{_game.Tonight.News}\n\n"
            + $"{Tint(C.Accent, "[b]Found this morning:[/b]")} " + string.Join(" ", _game.Hints.Select(h => $"[i]{h}[/i]"))
            + $"\nSo it wants to {string.Join(", or to ", plots)}."
            + (_game.Tonight.Places > 1 ? $"\n\n{Tint(C.Bad, $"It has grown stronger: it can be in {(_game.Tonight.Places == 2 ? "two" : "three")} places at once.")}" : "")
            + (_game.Finding.Length > 0 ? $"\n\n{Tint(Pale, _game.Finding)}" : ""),
            720, GoOn("To work"));
    }

    /// <param name="canLoad">Is there a save to go back to?</param>
    public void ShowEnd(bool canLoad)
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
        var answers = new List<(string, string, Action)> { ("Another season", "rotate-ccw", () => AgainAsked?.Invoke()) };
        if (canLoad) answers.Add(("Load the last save", "folder-open", () => LoadAsked?.Invoke()));
        Page(title, $"[center]{text}\n\n"
            + (b != null ? $"[i]{b.Headline}[/i]\n\nEvening [b]{_game.EveningIndex + 1}[/b] of {Evening.All.Count}      In the till [b]{Pounds(_game.Money)}[/b]      Good name [b]{_game.Reputation}[/b]\n"
                + $"It was seen and let go {Times(_game.Bills.Sum(x => x.Foiled))}. " + (_game.Bills.Sum(x => x.Deeds) is > 0 and var deeds ? $"Unseen, it did its work {Times(deeds)}." : "It never got its work done unseen.") : "")
            + (_game.Won ? "" : $"\n\n{Tint(C.Dim, $"It wanted to {_game.Purpose.Name}, and it lives in {_game.Heart.Name}.")}") + "[/center]",
            760, answers.ToArray());
    }

    // ---- parts that draw themselves ----

    /// <summary>
    /// The things It can lay hands on, each with its name, an eye and a line of plain words: in the morning who will look in the three acts, in
    /// the evening how it stands with them. A click on a line is a click on the thing.
    /// </summary>
    private sealed partial class ThingList : Control
    {
        public OperaHud Hud = null!;
        public OperaGame Game = null!;
        public event Action<string>? Picked;
        public event Action<string?>? Hovered;
        private const int High = 40, Head = 22, Column = 27;
        private int _line = -1;
        private string[] _keys = [];

        public ThingList() => MouseExited += () => Hover(-1);

        private void Hover(int line)
        {
            if (line == _line) return;
            _line = line;
            Hovered?.Invoke(line >= 0 && line < _keys.Length ? _keys[line] : null);
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is InputEventMouseMotion motion) Hover(motion.Position.Y < Head ? -1 : (int)((motion.Position.Y - Head) / High));
            else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } && _line >= 0 && _line < _keys.Length)
            {
                AcceptEvent();
                Picked?.Invoke(_keys[_line]);
            }
        }

        public void Measure()
        {
            _keys = Game.InPlay.ToArray();
            CustomMinimumSize = new Vector2(LeftWide, Head + _keys.Length * High);
        }

        public Vector2 MiddleOf(string key) => new(60, Head + (Array.IndexOf(_keys, key) + 0.5f) * High);

        /// <summary>The middle of the column of an act.</summary>
        private float At(int act) => Size.X - Column * (2.5f - act);

        public override void _Draw()
        {
            bool morning = Game.Phase == Phase.Building;
            Ui.Write(this, new Vector2(0, 14), morning ? "WHO WILL LOOK?" : "WHO LOOKS NOW?", Ui.Small, C.Accent, bold: true);
            if (morning)
            {
                Ui.WriteRight(this, new Vector2(At(0) - Column / 2f - 2, 14), "Act", Ui.Small, C.Dim);
                for (int act = 0; act < 3; act++)
                {
                    bool now = Hud.State.Act == act;
                    if (now) DrawRect(new Rect2(At(act) - Column / 2f, 0, Column, Size.Y), new Color(C.Accent, 0.10f));
                    Ui.Write(this, new Vector2(At(act) - 4, 14), $"{act + 1}", Ui.Small, now ? C.Accent : C.Dim, bold: now);
                }
            }
            for (int i = 0; i < _keys.Length; i++)
            {
                string key = _keys[i];
                float y = Head + i * High;
                if (i == _line) DrawRect(new Rect2(-4, y, Size.X + 8, High - 2), new Color(C.Accent, 0.14f));
                var (words, color) = morning ? Morning(key) : Evening(key);
                Ui.Write(this, new Vector2(0, y + 16), Capital(Weak.Of(key).Name), Ui.Body, C.Text, Size.X - (morning ? 3 * Column : Column) - 4);
                Ui.Write(this, new Vector2(0, y + 33), words, Ui.Small, color, Size.X);
                if (!morning)
                {
                    bool trouble = Game.IsBroken(key) || Game.Signs.Contains(key);
                    if (!trouble) OperaMarks.DrawEye(this, new Vector2(Size.X - 14, y + 12), color == Blue ? Blue : C.Good, color == Blue ? 0 : 1);
                    else Ui.WriteRight(this, new Vector2(Size.X - 10, y + 19), "!", Ui.Large, C.Bad, bold: true);
                }
                else if (key != Weak.Singer)
                    for (int act = 0; act < 3; act++)
                    {
                        var (n, dark) = Looks(key, act);
                        OperaMarks.DrawEye(this, new Vector2(At(act), y + 12), n > 0 ? C.Good : dark > 0 ? Violet : Blue, n > 0 ? 1 : dark > 0 ? 0.45f : 0);
                    }
            }
        }

        private (int Seen, int Dark) Looks(string key, int act) => (Game.Forecast.CountAt(act, Game.PlaceOf(key)), Game.Forecast.DarkAt(act, Game.PlaceOf(key)));

        private (string, Color) Morning(string key)
        {
            if (key == Weak.Singer) return ("Alone in the pauses: send somebody", C.Warn);
            var looks = Enumerable.Range(0, 3).Select(act => Looks(key, act)).ToArray();
            int[] none = [.. Enumerable.Range(0, 3).Where(a => looks[a] is (0, 0))], dark = [.. Enumerable.Range(0, 3).Where(a => looks[a] is (0, > 0))];
            if (none.Length > 0 && dark.Length > 0) return ($"Unseen in {Acts(none)}, too dark in {Acts(dark)}", Blue);
            if (none.Length > 0) return ($"Nobody looks in {Acts(none)}", Blue);
            if (dark.Length > 0) return ($"Too dark to see in {Acts(dark)}", Violet);
            return looks.Min(l => l.Seen) <= 2 ? ("Few look: a noise may turn them", C.Warn) : ("Somebody looks in every act", C.Good);
        }

        private static string Acts(int[] acts) => acts.Length switch { 3 => "any act", 2 => $"acts {acts[0] + 1} and {acts[1] + 1}", _ => $"act {acts[0] + 1}" };

        private (string, Color) Evening(string key)
        {
            var guard = Game.Hands.FirstOrDefault(h => h.Task == HandTask.Tend && h.Thing == key);
            if (Game.Signs.Contains(key)) return (guard != null ? $"It is at work here! {guard.First} runs" : "It is at work here: click!", C.Bad);
            if (Game.IsBroken(key))
                return (guard != null && Game.IsMending(guard) ? $"{guard.First} {(key == Weak.Singer ? "comforts her" : "mends it")}" : key == Weak.Singer ? "Frightened: send somebody to her" : Game.CanMend(key) ? "Done. Click to mend it" : "Done, and no spare part left", C.Bad);
            if (Game.Cues.FirstOrDefault(c => c.Cue.Thing == key) is { Cue: not null } cue) return ($"Somebody is needed here: {cue.Left:0} s", C.Accent);
            if (key == Weak.Singer && Game.Act > 0) return ("On the stage, where all see her", C.Good);
            int eyes = key == Weak.Singer ? Game.WhoSees(key) != null ? 1 : 0 : Hud.EyesOn(Game.PlaceOf(key));
            string who = guard == null ? "" : Game.AgentOf(guard).Moving ? $", {guard.First} is on the way" : $", {guard.First} is here";
            if (eyes == 0) return ((key == Weak.Singer ? "Alone" : "Nobody looks") + who, Blue);
            return ((key == Weak.Singer ? "Somebody is with her" : eyes == 1 ? "1 person looks" : $"{eyes} people look") + who, C.Good);
        }
    }

    /// <summary>The evening: which act, how long it lasts, how the audience likes it, and what matters most now.</summary>
    private sealed partial class StateBar : Control
    {
        public const float Wide = 700, High = 90;
        public OperaGame Game = null!;
        public OperaHud Hud = null!;

        public override void _Draw()
        {
            if (Game.Phase != Phase.Show) return;
            bool looms = Game.Looming != null, stirs = Game.CanBind && Game.Stirring.Count > 0;
            var edge = looms ? C.Bad : stirs ? Pale : C.Edge;
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), C.Panel, edge, looms || stirs ? 2 : 1);
            string part = Game.Part switch { Part.Doors => "The guests come in", Part.PauseOne or Part.PauseTwo => "Pause", Part.Curtain => "The curtain falls", _ => $"Act {Game.Act} of 3" };
            float x = 16 + Ui.Write(this, new Vector2(16, 30), part, Ui.Large, C.Accent, bold: true);
            if (Hud.State.Paused || Hud.State.Held != null) Ui.Write(this, new Vector2(x + 16, 30), "Time stands still", Ui.Body, C.Warn);
            string time = $"{(int)Game.PartLeft / 60}:{(int)Game.PartLeft % 60:00}";
            Ui.WriteRight(this, new Vector2(Size.X - 16, 30), time, Ui.Large, C.Text, bold: true);
            Ui.WriteRight(this, new Vector2(Size.X - 26 - Ui.Bold.GetStringSize(time, fontSize: Ui.Large).X, 29), "Ends in", Ui.Body, C.Dim);

            var color = Game.Applause >= 62 ? C.Good : Game.Applause >= 45 ? C.Warn : C.Bad;
            Ui.Write(this, new Vector2(16, 55), "Applause", Ui.Body, C.Dim);
            Ui.DrawBar(this, new Rect2(104, 43, Size.X - 104 - 60, 12), Game.Applause / 100f, color);
            Ui.WriteRight(this, new Vector2(Size.X - 16, 55), $"{Game.Applause}", Ui.Body, color, bold: true);

            var (note, ink) = Note();
            Ui.Write(this, new Vector2(16, 79), note, Ui.Small, ink, Size.X - 32);
        }

        private (string, Color) Note()
        {
            if (Game.Looming is { } left) return ($"{Game.Purpose.Looms}! {left:0} s: " + (Game.CanAvert ? "click a red cross to put it right." : "no spare part is left to stop it."), C.Bad);
            if (Game.CanBind && Game.Stirring.Count > 0) return ("Now: point the lime light (L) at what It lives in.", Pale);
            return (Game.Part switch
            {
                Part.Doors => "Send your three people to where the eye is shut.",
                Part.ActOne => "It is quiet: a noise turns heads in the whole house.",
                Part.ActTwo => "The orchestra is loud: a noise turns only the heads nearby.",
                Part.ActThree => "The stage is dark: what no lamp lights, nobody sees.",
                Part.Curtain => "",
                _ => "Everybody looks about, and Ilaria is in her room.",
            }, C.Dim);
        }
    }

    /// <summary>One of the three who can be sent: who, and what they are at. A click chooses them for the next order.</summary>
    private sealed partial class HandCard : Control
    {
        public const float Wide = 250, High = 60;
        public OperaGame Game = null!;
        public OperaHud Hud = null!;
        public int Index;
        public event Action? Clicked;
        private bool _hover;

        public override void _Ready()
        {
            TooltipText = "Choose who gets the next order. If nobody is chosen, the nearest who is free goes.";
            MouseEntered += () => _hover = true;
            MouseExited += () => _hover = false;
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
            Clicked?.Invoke();
            AcceptEvent();
        }

        public override void _Draw()
        {
            var hand = Game.Hands[Index];
            var color = OperaModels.HandColors[Index];
            bool chosen = Hud.State.Chosen == Index;
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), chosen ? C.Raised : _hover ? C.Panel.Lightened(0.08f) : C.Panel, chosen ? color : C.Edge, chosen ? 2 : 1);
            Ui.DrawNumber(this, new Vector2(26, 30), 13, $"{Index + 1}", color);
            Ui.Write(this, new Vector2(50, 26), hand.First, Ui.Body, C.Text, bold: true);
            Ui.Write(this, new Vector2(50, 47), chosen ? "Click where to go" : Doing(hand), Ui.Small, chosen ? C.Accent : C.Dim, Size.X - 58);
        }

        private string Doing(Hand hand)
        {
            bool moving = Game.AgentOf(hand).Moving;
            string thing = hand.Task == HandTask.Tend ? Weak.Of(hand.Thing).Name : "";
            return hand.Task switch
            {
                HandTask.Idle => "Free", HandTask.Walk => "On the way",
                HandTask.Tend when moving => $"To {thing}",
                HandTask.Tend when Game.IsBroken(hand.Thing) && !Game.IsMending(hand) => $"Too late at {thing}",
                HandTask.Tend when hand.Done > 0 => hand.Thing == Weak.Singer ? "Comforts Ilaria" : $"Mends {thing}",
                HandTask.Tend => hand.Thing == Weak.Singer ? "Watches over Ilaria" : $"Watches {thing}",
                HandTask.Relight => moving ? "To a lamp" : "At a lamp", _ => "Calms people",
            };
        }
    }

    /// <summary>One of a few, side by side, the chosen one lit: for what is set, not taken in the hand.</summary>
    private sealed partial class Choice : Control
    {
        public (string Name, string Detail, string Tip)[] Items = [];
        public Func<int> Now = () => 0;
        public Action<int> Pick = _ => { };
        private const float Wide = 72;
        private int _over = -1, _last = -1;

        public override void _Ready()
        {
            CustomMinimumSize = new Vector2(Wide * Items.Length, BarHigh);
            MouseDefaultCursorShape = CursorShape.PointingHand;
            TooltipText = " ";
            MouseExited += () => Over(-1);
        }

        private int At(Vector2 at) => Math.Clamp((int)(at.X / Wide), 0, Items.Length - 1);
        public override string _GetTooltip(Vector2 at) => Items[At(at)].Tip;

        private void Over(int item)
        {
            if (_over == item) return;
            _over = item;
            QueueRedraw();
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is InputEventMouseMotion motion) Over(At(motion.Position));
            else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click)
            {
                AcceptEvent();
                Pick(At(click.Position));
            }
        }

        public override void _Process(double delta)
        {
            if (_last != (_last = Now())) QueueRedraw();
        }

        public override void _Draw()
        {
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), C.Panel, C.Edge);
            for (int i = 0; i < Items.Length; i++)
            {
                bool on = Now() == i;
                var at = new Rect2(i * Wide, 0, Wide, Size.Y);
                if (on) Ui.DrawBox(this, at, C.Accent.Darkened(0.62f) with { A = 0.95f }, C.Accent, 2);
                else if (_over == i) Ui.DrawBox(this, at, C.Panel.Lightened(0.10f), C.Accent);
                void Middle(string text, float y, int size, Color color, bool bold) =>
                    Ui.Write(this, new Vector2(at.GetCenter().X - (bold ? Ui.Bold : Ui.Regular).GetStringSize(text, fontSize: size).X / 2, y), text, size, color, bold: bold);
                Middle(Items[i].Name, 36, Ui.Body, on ? C.Accent : C.Text, on);
                Middle(Items[i].Detail, 58, Ui.Small, on ? C.Text : C.Dim, false);
            }
        }
    }
}
