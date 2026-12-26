using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using Steam;

/// <summary>
/// What stands on the screen of the steam game: the next thing to do and the customers on the left, money, clock and the hours of the day top middle, what can be bought and the
/// machine that was clicked on the right, needle, glass and grate bottom middle, and the sheets. It reads the game and changes nothing; what is clicked is told by events.
/// </summary>
public sealed partial class SteamHud : Control
{
    private static UiColours C => Ui.Colours;
    private const float Wide = 330, Inner = Wide - 24;
    /// <summary>How much of the left side belongs to panels.</summary>
    public const float LeftWidth = Ui.Margin + Wide + Ui.Gap;

    /// <summary>To be set before this goes on show.</summary>
    public IReadOnlyList<GameAction> Actions { get; set; } = Array.Empty<GameAction>();
    public IReadOnlyList<GameAction> Paces { get; set; } = Array.Empty<GameAction>();

    public event Action? DoAsked, ShowAsked, HandAsked;
    /// <summary>One of the answers of the card that shows, by its place.</summary>
    public event Action<int>? ChoiceAsked;
    public event Action<Customer>? SignAsked, CustomerClicked;
    /// <summary>Yes or no to whoever asks for more.</summary>
    public event Action<Customer, bool>? RushAnswered;
    public event Action<SetDef>? SetChosen;
    public event Action<string>? PieceChosen;

    private SteamGame _game = null!;
    private PanelContainer _advice = null!, _shop = null!, _about = null!, _hintBox = null!, _status = null!, _heardBox = null!, _paceBox = null!;
    private Label _adviceHead = null!, _adviceTitle = null!, _goal = null!, _purse = null!, _due = null!, _clock = null!;
    private RichTextLabel _adviceHow = null!, _aboutText = null!, _hint = null!, _heard = null!, _paceText = null!;
    private Button _doIt = null!;
    private Control _adviceButtons = null!, _choices = null!;
    private VBoxContainer _shopRows = null!, _aboutRows = null!, _left = null!, _right = null!;
    private Toast _toast = null!;
    private Sheet _sheet = null!;
    private ActionBar _bar = null!;
    private DayStrip _strip = null!;
    private Gauges _gauges = null!;
    private readonly List<Card> _cards = new();
    private readonly List<(Button Button, GameAction Action)> _paces = new();
    private string _shopKey = "", _aboutKey = "", _hintText = "";
    private Action? _answer;
    /// <summary>Where Escape leads from the sheet; null just closes it.</summary>
    private Action? _stepBack;

    /// <summary>Say how and why, and not only what.</summary>
    public bool Explains { get; set; } = true;
    /// <summary>Single pieces instead of sets.</summary>
    public bool Pieces { get; set; }
    public string LastSaid { get; private set; } = "";
    public bool SheetShown => _sheet.Visible;

    public static SteamHud Create(SteamGame game)
    {
        var hud = new SteamHud { Name = "SteamHud", MouseFilter = MouseFilterEnum.Ignore, _game = game };
        hud.SetAnchorsPreset(LayoutPreset.FullRect);
        return hud;
    }

    public override void _Ready()
    {
        MakeStatus();
        AddChild(_left = Column(Ui.Gap));
        (_left.Position, _left.CustomMinimumSize) = (new(Ui.Margin, Ui.Margin), new(Wide, 0));
        MakeAdvice();
        foreach (var customer in _game.Customers)
        {
            var card = new Card { Hud = this, Customer = customer };
            _left.AddChild(card);
            _cards.Add(card);
        }
        // Under the cards, whose hours it shows. In the middle at the top it lay over the outlets of a house.
        _left.AddChild(_strip = new DayStrip { Game = _game, MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new(Wide, DayStrip.Tall) });
        AddChild(_right = Column(Ui.Gap));
        _right.SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight);
        _right.GrowHorizontal = GrowDirection.Begin;
        (_right.OffsetLeft, _right.OffsetRight, _right.OffsetTop, _right.OffsetBottom) = (-Ui.Margin - Wide, -Ui.Margin, Ui.Margin, Ui.Margin);
        _right.AddChild(_shop = Panel("Shop"));
        _shop.AddChild(_shopRows = Column(6));
        // The machine that was clicked: at the bottom, over the buttons. Under the shop it would lie over the customers' signs.
        AddChild(_about = Panel("About"));
        _about.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomRight);
        (_about.GrowHorizontal, _about.GrowVertical) = (GrowDirection.Begin, GrowDirection.Begin);
        (_about.OffsetLeft, _about.OffsetRight) = (-Ui.Margin - Wide, -Ui.Margin);
        var about = Column(8);
        _about.AddChild(about);
        about.AddChild(_aboutText = Ui.RichText(Inner));
        about.AddChild(_aboutRows = Column(6));
        _about.Visible = false;
        float wide = _game.Customers.Any(c => c.Def.Thread > 0) ? Gauges.WithShaft : Gauges.Wide; // where threads hang on it, the shaft has a dial of its own
        _gauges = new Gauges { Game = _game, MouseFilter = MouseFilterEnum.Ignore, Size = new(wide, Gauges.Tall) };
        _gauges.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterBottom);
        (_gauges.OffsetLeft, _gauges.OffsetRight, _gauges.OffsetTop, _gauges.OffsetBottom) = (-wide / 2, wide / 2, -Ui.Margin - Gauges.Tall, -Ui.Margin);
        AddChild(_gauges);
        (_heardBox, _heard) = Ui.TextBox(0, 8);
        _heardBox.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterBottom);
        (_heardBox.GrowHorizontal, _heardBox.GrowVertical, _heardBox.Visible) = (GrowDirection.Both, GrowDirection.Begin, false);
        _heardBox.OffsetTop = _heardBox.OffsetBottom = -Ui.Margin - Gauges.Tall - Ui.Gap;
        AddChild(_heardBox);
        (_paceBox, _paceText) = Ui.TextBox(0, 8);
        (_paceBox.Name, _paceBox.Visible) = ("PaceNote", false);
        AddChild(_paceBox);
        AddChild(_bar = ActionBar.Create(Actions));
        // Down at the left, beside the gauge one looks at anyway: under it there is only the street, and at the top it lay over the boiler.
        AddChild(_toast = Toast.Create(0));
        _toast.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomLeft);
        (_toast.GrowHorizontal, _toast.GrowVertical) = (GrowDirection.End, GrowDirection.Begin);
        (_toast.OffsetLeft, _toast.OffsetRight, _toast.OffsetTop, _toast.OffsetBottom) = (Ui.Gap, Ui.Gap, -Ui.Gap, -Ui.Gap);
        _toast.Widest = 430;
        (_hintBox, _hint) = Ui.TextBox(0, 9);
        _hintBox.Visible = false;
        AddChild(_hintBox);
        AddChild(_plate = new WinPlate { Name = "WinPlate", MouseFilter = MouseFilterEnum.Ignore, Visible = false });
        AddChild(_sheet = Sheet.Create());
    }

    // ---- the win ----

    private WinPlate _plate = null!;

    /// <summary>The great order is kept: said large, in the middle, for as long as it takes to look up.</summary>
    public void Cheer() => _plate.Show(_game.Level.Order!.Who);

    /// <summary>A plate of dark enamel with brass lines and stepped corners, between the two columns. It takes no clicks: the works go on under it.</summary>
    private sealed partial class WinPlate : Control
    {
        private const float Lasts = 8, Comes = 0.35f, Goes = 1.2f, Tall = 112, Step = 10;
        private Label _title = null!, _under = null!;
        private float _since;

        public override void _Ready()
        {
            AddChild(_title = Ui.Heading("The level is won!", 32));
            AddChild(_under = Line(Ui.Body, C.Text, bold: true));
            _under.HorizontalAlignment = HorizontalAlignment.Center;
        }

        public void Show(string who)
        {
            _under.Text = $"{who} has what was promised. See the day out.";
            (_since, Visible) = (0, true);
            _Process(0);
        }

        public override void _Process(double delta)
        {
            if (!Visible) return;
            _since += (float)delta;
            if (_since > Lasts) { Visible = false; return; }
            float room = GetViewportRect().Size.X - 2 * (Ui.Margin + Wide + Ui.Gap), wide = Math.Min(StatusWide, room);
            (Size, Position) = (new(wide, Tall), new((GetViewportRect().Size.X - wide) / 2, Ui.Margin + StatusTall + Ui.Gap));
            (_title.Position, _title.Size) = (new(0, 10), new(wide, 46));
            (_under.Position, _under.Size) = (new(0, 67), new(wide, 26));
            Modulate = new(1, 1, 1, Math.Min(1, Math.Min(_since / Comes, (Lasts - _since) / Goes)));
            QueueRedraw();
        }

        public override void _Draw()
        {
            Vector2[] Stepped(float inset, float step)
            {
                float l = inset, t = inset, r = Size.X - inset, b = Size.Y - inset;
                return [new(l + step, t), new(r - step, t), new(r - step, t + step), new(r, t + step), new(r, b - step), new(r - step, b - step), new(r - step, b), new(l + step, b), new(l + step, b - step), new(l, b - step), new(l, t + step), new(l + step, t + step)];
            }
            DrawColoredPolygon(Stepped(0, Step), C.Panel with { A = 0.96f });
            foreach (var (inset, width) in new[] { (3f, 3f), (10f, 1f) })
            {
                var line = Stepped(inset, Step);
                DrawPolyline([.. line, line[0]], C.Accent, width, true);
            }
            // A short line between the two sentences, with a lozenge in its middle.
            var middle = new Vector2(Size.X / 2, 61);
            foreach (int side in new[] { -1, 1 }) DrawLine(middle + new Vector2(side * 12, 0), middle + new Vector2(side * Size.X * 0.28f, 0), C.Accent, 1, true);
            DrawColoredPolygon([middle + new Vector2(0, -5), middle + new Vector2(5, 0), middle + new Vector2(0, 5), middle + new Vector2(-5, 0)], C.Accent);
        }
    }

    // ---- small parts ----

    private static VBoxContainer Column(int gap) => Spaced(new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore }, gap);
    private static HBoxContainer Row(int gap) => Spaced(new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore }, gap);
    private static T Spaced<T>(T box, int gap) where T : BoxContainer
    {
        box.AddThemeConstantOverride("separation", gap);
        return box;
    }

    private static PanelContainer Panel(string name) => new() { Name = name, MouseFilter = MouseFilterEnum.Stop, CustomMinimumSize = new(Wide, 0) };

    private static Label Line(int size, Color color, bool bold = false)
    {
        var label = new Label { MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        if (bold) label.AddThemeFontOverride("font", Ui.Bold);
        return label;
    }

    private static Button LowButton(string text, Action click, string? icon = null, int size = Ui.Small)
    {
        static StyleBoxFlat Low(Color color, Color border, int width = 1)
        {
            var box = Ui.Box(color, 10, border, width);
            box.ContentMarginTop = box.ContentMarginBottom = 4;
            return box;
        }
        var button = Ui.Button(text, click, icon);
        button.FocusMode = FocusModeEnum.None;
        button.AddThemeFontSizeOverride("font_size", size);
        button.AddThemeConstantOverride("icon_max_width", 18);
        button.AddThemeConstantOverride("h_separation", 6);
        button.AddThemeStyleboxOverride("normal", Low(C.Raised, C.Edge));
        button.AddThemeStyleboxOverride("hover", Low(C.Raised.Lightened(0.10f), C.Accent with { A = 0.7f }));
        foreach (string state in new[] { "pressed", "hover_pressed" }) button.AddThemeStyleboxOverride(state, Low(C.Accent.Darkened(0.55f), C.Accent, 2));
        return button;
    }

    private static string Cap(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
    private static string Strong(Color color, string text) => Ui.Tint(color, $"[b]{text}[/b]");
    private static string Crowns(long cents) => $"{cents / 100.0:0.0}";

    private static void Emptied(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            node.RemoveChild(child);
            child.QueueFree();
        }
    }

    // ---- top middle ----

    private const float StatusTall = 74, StatusWide = 480;

    private void MakeStatus()
    {
        AddChild(_status = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new(StatusWide, StatusTall) });
        _status.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterTop);
        _status.GrowHorizontal = GrowDirection.Both;
        _status.OffsetTop = _status.OffsetBottom = Ui.Margin;
        var row = Row(8);
        _status.AddChild(row);
        row.AddChild(new TextureRect { Texture = UiIcons.Get("coins"), CustomMinimumSize = new(24, 24), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, Modulate = C.Accent, MouseFilter = MouseFilterEnum.Ignore });
        var money = Column(-4);
        (money.CustomMinimumSize, money.Alignment) = (new(104, 0), BoxContainer.AlignmentMode.Center);
        row.AddChild(money);
        money.AddChild(_purse = Line(Ui.Large, C.Text, bold: true));
        money.AddChild(_due = Line(Ui.Small, C.Dim));
        row.AddChild(_clock = Line(Ui.Large, C.Dim));
        (_clock.SizeFlagsHorizontal, _clock.HorizontalAlignment) = (SizeFlags.ExpandFill, HorizontalAlignment.Center);
        foreach (var pace in Paces)
        {
            var button = LowButton(pace.Key == "Space" ? "" : pace.Name, pace.Do, pace.Key == "Space" ? pace.Icon : null, Ui.Body);
            (button.Name, button.ToggleMode, button.TooltipText) = (pace.Name, true, $"{pace.Name}  ({pace.Key})\n{pace.Tip}");
            row.AddChild(button);
            _paces.Add((button, pace));
        }
    }

    /// <summary>Who wants power at which hour, and where in the day one is.</summary>
    private sealed partial class DayStrip : Control
    {
        public const float Tall = 62;
        private const float Edge = 14, From = 6, To = 22;
        public required SteamGame Game;

        private float At(double hour) => Edge + (float)((hour - From) / (To - From)) * (Size.X - 2 * Edge);

        public override void _Process(double delta) => QueueRedraw();

        public override void _Draw()
        {
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), C.Panel, C.Edge);
            for (int hour = (int)From; hour <= To; hour += 2) Ui.Write(this, new Vector2(At(hour) - 6, 16), $"{hour}", 12, C.Dim);
            var signed = Game.Customers.Where(c => c.Signed || Game.IsOffered(c)).ToList();
            float tall = Math.Min(9, 36f / Math.Max(1, signed.Count));
            for (int i = 0; i < signed.Count; i++)
            {
                var c = signed[i];
                foreach (var (from, to) in c.Def.Hours)
                {
                    var box = new Rect2(At(from / 3600.0), 22 + i * tall, At(to / 3600.0) - At(from / 3600.0), tall - 2);
                    if (!c.Signed) DrawRect(box, C.Dim with { A = 0.45f }, false, 1);
                    else DrawRect(box, c.Open && !Game.Clock.Paused && Game.Clock.TimeOfDay >= from && Game.Clock.TimeOfDay < to ? ColourOf(c.Service) : C.Accent.Darkened(0.35f));
                }
            }
            foreach (var (rush, state) in Game.Wishes.Where(w => w.Stands).Select(w => (w.Def, w.State)))
                if (signed.FindIndex(c => c.Name == rush.Customer) is >= 0 and var at) DrawRect(new Rect2(At(rush.BeginsAt / 3600.0), 20 + at * tall, At(rush.EndsAt / 3600.0) - At(rush.BeginsAt / 3600.0), tall + 2), state == RushState.Asked ? C.Accent : C.Text, false, 2);
            float now = At(Game.Clock.TimeOfDay / 3600.0);
            DrawLine(new(now, 19), new(now, Tall - 4), C.Text, 2);
        }
    }

    public static Color ColourOf(Service service) => service switch
    {
        Service.Well => C.Good, Service.Short => C.Warn, Service.Badly or Service.Away or Service.Ties or Service.Bare => C.Bad, _ => C.Dim,
    };

    // ---- left: what to do next, and the customers ----

    private void MakeAdvice()
    {
        _left.AddChild(_advice = Panel("Advice"));
        var column = Column(6);
        _advice.AddChild(column);
        column.AddChild(_adviceHead = Line(Ui.Small, C.Accent, bold: true));
        column.AddChild(_adviceTitle = Line(Ui.Large, C.Text, bold: true));
        (_adviceTitle.AutowrapMode, _adviceTitle.CustomMinimumSize) = (TextServer.AutowrapMode.WordSmart, new(Inner, 0));
        column.AddChild(_adviceHow = Ui.RichText(Inner));
        var buttons = Row(8);
        column.AddChild(_adviceButtons = buttons);
        buttons.AddChild(LowButton("Show me", () => ShowAsked?.Invoke(), "eye"));
        buttons.AddChild(_doIt = LowButton("Do it for me (N)", () => DoAsked?.Invoke(), "wrench"));
        column.AddChild(_choices = new HFlowContainer { MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new(Inner, 0) }); // three long names take two lines, and the column keeps its width
        _choices.AddThemeConstantOverride("h_separation", 6);
        _choices.AddThemeConstantOverride("v_separation", 6);
        for (int i = 0; i < 3; i++)
        {
            int place = i;
            var choice = LowButton("", () => ChoiceAsked?.Invoke(place));
            Sheet.MakeMain(choice);
            _choices.AddChild(choice);
        }
        column.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore }); // the goal stays at the bottom, however much is said above it
        column.AddChild(_goal = Line(Ui.Small, C.Text.Lerp(C.Dim, 0.4f)));
        (_goal.AutowrapMode, _goal.CustomMinimumSize) = (TextServer.AutowrapMode.WordSmart, new(Inner, 0));
    }

    public void Advise(Advice advice)
    {
        int good = _game.Customers.Count(c => c.GoodDay);
        _adviceHead.Text = advice.Urgent ? "AT ONCE" : "NEXT";
        _adviceHead.AddThemeColorOverride("font_color", advice.Urgent ? C.Bad : C.Accent);
        if (_adviceTitle.Text != advice.Title) _adviceTitle.Text = advice.Title;
        if (_adviceHow.Text != advice.How) _adviceHow.Text = advice.How;
        _adviceHow.Visible = Explains;
        _adviceButtons.Visible = advice.Or == null && (advice.Where != null || advice.Do != null);
        _choices.Visible = advice.Or != null;
        for (int i = 0; i < _choices.GetChildCount(); i++)
        {
            var choice = _choices.GetChild<Button>(i);
            choice.Visible = i < advice.Or?.Count;
            if (choice.Visible && choice.Text != advice.Or![i].Label) choice.Text = advice.Or[i].Label;
        }
        _doIt.Visible = advice.Do != null || advice.Buys != null;
        _doIt.Text = $"{advice.Act ?? "Do it for me"} (N)";
        _goal.Text = _game.Done ? "The level is done. Go on as long as you like." : "Goal: " + _game.Aim() + (_game.Level.Order == null ? $" Today so far: {good}." : "");
        // It only ever grows, or the cards under it would slide away from the mouse whenever the words change.
        // Overnight nobody has the mouse there: a new day begins with a small one.
        if (Explains != _wasLong || _game.Day != _tallOn) (_wasLong, _tallOn, _tallest) = (Explains, _game.Day, Explains ? Reserved : 0);
        _tallest = Math.Max(_tallest, _advice.GetCombinedMinimumSize().Y);
        _advice.CustomMinimumSize = new(Wide, _tallest);
        _advice.ResetSize();
    }

    /// <summary>Room for eight lines: nearly everything that is ever said, so that the cards under it stay where they are.</summary>
    private const float Reserved = 256;
    private float _tallest = Reserved;
    private bool _wasLong = true;
    private int _tallOn;

    /// <summary>A customer: how they are served now, how today has been, what they think and pay.</summary>
    private sealed partial class Card : Control
    {
        private const float Tall = 56, Low = 34;
        /// <summary>From four cards on the column reaches far down: whoever has nothing to say but how the day goes says it in one line.
        /// Also whoever asks: a row that grew then would push those under it away from the mouse.</summary>
        private bool IsLow => Customer.Signed && Hud._cards.Count(v => v.Visible) > 3;
        public required SteamHud Hud;
        public required Customer Customer;
        private Button _sign = null!, _yes = null!, _no = null!;
        private bool _hover;

        public override void _Ready()
        {
            CustomMinimumSize = new(Wide, Tall);
            MouseDefaultCursorShape = CursorShape.PointingHand;
            TooltipText = $"They want {Customer.Def.Wants} units of power, and pay up to {Customer.CrownsAnHour:0.0} crowns an hour. Click to go there.";
            MouseEntered += () => _hover = true;
            MouseExited += () => _hover = false;
            AddChild(_sign = LowButton("Sign", () => Hud.SignAsked?.Invoke(Customer), size: Ui.Body));
            Sheet.MakeMain(_sign);
            (_sign.Position, _sign.Size) = (new(Wide - 78, 11), new(66, 34));
            AddChild(_yes = LowButton("Yes", () => Hud.RushAnswered?.Invoke(Customer, true), size: Ui.Body));
            AddChild(_no = LowButton("No", () => Hud.RushAnswered?.Invoke(Customer, false), size: Ui.Body));
            foreach (var button in new[] { _yes, _no }) // they have to fit into a low row as well; and neither is the better answer, so they look alike
                foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed" })
                    if (button.GetThemeStylebox(state) is StyleBoxFlat box)
                    {
                        (box.ContentMarginTop, box.ContentMarginBottom, box.BorderColor) = (1, 1, C.Accent);
                        box.SetBorderWidthAll(2); // a thinner one is lost in a small window
                    }
            (_yes.Position, _yes.Size, _no.Position, _no.Size) = (new(Wide - 122, 11), new(56, 34), new(Wide - 62, 11), new(50, 34));
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
            Hud.CustomerClicked?.Invoke(Customer);
            AcceptEvent();
        }

        public override void _Process(double delta)
        {
            _sign.Visible = Hud._game.IsOffered(Customer);
            _yes.Visible = _no.Visible = Asks;
            _yes.TooltipText = Hud._game.WishOf(Customer) is { State: RushState.Asked } wish ? Hud._game.SumOf(wish) : "";
            // Of those one does not know yet, one card is enough.
            Visible = Known(Customer) || Hud._game.Customers.First(c => !Known(c)) == Customer;
            float tall = IsLow ? Low : Tall;
            if (CustomMinimumSize.Y != tall)
            {
                CustomMinimumSize = new(Wide, tall);
                float top = IsLow ? 4 : 11, high = IsLow ? 26 : 34;
                (_yes.Position, _yes.Size, _no.Position, _no.Size) = (new(Wide - 122, top), new(56, high), new(Wide - 62, top), new(50, high));
            }
            QueueRedraw();
        }

        private bool Known(Customer c) => c.Signed || Hud._game.IsOffered(c);
        private bool Asks => Hud._game.WishOf(Customer) is { State: RushState.Asked };

        public override void _Draw()
        {
            var c = Customer;
            bool offered = Hud._game.IsOffered(c), known = c.Signed || offered;
            bool waits = c.Open && Hud._game.Clock.Paused; // for the first steam of all
            var color = waits || Asks ? C.Accent : c.Signed ? ColourOf(c.Service) : offered ? C.Accent : C.Dim with { A = 0.5f };
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), _hover ? C.Panel.Lightened(0.05f) : C.Panel, C.Edge);
            DrawRect(new Rect2(0, 0, 5, Size.Y), color);
            if (known) DrawSign(new(28, 18), Hud._game.Customers.TakeWhile(o => o != c).Count() + 1);
            Ui.Write(this, new(known ? 46 : 16, 24), known ? c.Def.Title : "Somebody else, later", Ui.Body, known ? C.Text : C.Dim, bold: known);
            if (!known) { Ui.Write(this, new(16, 46), "They hear of good service.", Ui.Small, C.Dim); return; }
            string pays = $"{c.CrownsAnHour:0.0} crowns/h";
            if (offered) { Ui.Write(this, new(16, 46), $"wants to sign, pays {pays}", Ui.Small, C.Accent); return; }
            var (rush, state) = Hud._game.WishOf(c) is { } wish ? (wish.Def, wish.State) : (null, RushState.None);
            if (Asks && IsLow) return; // when, and what for, stands on the card, and beside the mouse
            if (Asks) { Ui.Write(this, new(16, 46), $"{rush!.From}-{rush.To}, {(rush.Pays == 2 ? "double" : $"{rush.Pays:0.#} times")} pay?", Ui.Small, C.Accent); return; }
            if (!IsLow) Ui.WriteRight(this, new(Wide - 12, 24), pays, Ui.Small, C.Dim);
            int today = !Hud._game.TodaySaysMuch(c) ? -1 : (int)(c.GotToday * 100 / c.WantedToday);
            string now = waits ? "waits for the shaft" : state == RushState.Agreed ? $"wants more from {rush!.From}" : rush != null ? $"rush until {rush.To}: gets {c.Share / 10} %"
                : Hud._game.ComingUp(c) is var (turns, needs) ? $"the shaft turns {turns}, needs {needs}" : c.Service switch
            {
                _ when Hud._game.ThreadsStrain && c.Spins && c.Open => $"threads break in {Math.Max(1, c.HoldsFor)} s",
                Service.Well => c.Spins ? "threads run" : "well served", Service.Short => $"gets {c.Share / 10} %", Service.Badly => $"gets {c.Share / 10} %: too little to pay", Service.CutOff => "cut off", Service.Bare => $"no more {c.Def.Stuff}", Service.Away => "gone for today", Service.Ties => $"ties threads until {Hud._game.TiedAt(c)}",
                _ => NextOpening(c),
            };
            if (IsLow)
            {
                bool strains = now.StartsWith("threads break", StringComparison.Ordinal); // in the same line: a card that grew now would slide away from under the mouse
                bool calm = !strains && state != RushState.On && (c.Service == Service.Well || now == "closed for today") && Hud._game.ComingUp(c) == null;
                string brief = state == RushState.Agreed && !strains && c.Service != Service.Badly ? $"more from {rush!.From}" : strains ? $"breaks in {Math.Max(1, c.HoldsFor)} s" : waits ? "waits" : state == RushState.On ? $"rush: gets {c.Share / 10} %" : Hud._game.ComingUp(c) is var (_, need) ? $"needs {need} turns" : c.Service == Service.Badly ? $"only {c.Share / 10} %" : c.Service == Service.Ties ? $"ties until {Hud._game.TiedAt(c)}" : now;
                if (calm && today >= 0) Ui.WriteRight(this, new(Wide - 12, 23), c.Late ? "from tomorrow" : $"today {today} %", Ui.Small, c.Late ? C.Dim : today >= 95 ? C.Good : C.Warn);
                else Ui.WriteRight(this, new(Wide - 12, 23), brief, Ui.Small, strains ? C.Bad : color);
                return;
            }
            Ui.Write(this, new(16, 46), now, Ui.Small, now.StartsWith("threads break", StringComparison.Ordinal) ? C.Bad : color);
            if (today >= 0 && (!c.Late || now.Length < 16)) Ui.WriteRight(this, new(Wide - 12, 46), c.Late ? "counts from tomorrow" : $"today {today} %", Ui.Small, c.Late ? C.Dim : today >= 95 ? C.Good : C.Warn);
        }

        /// <summary>The enamel sign that hangs at their outlet, in its colour and with its shape.</summary>
        private void DrawSign(Vector2 at, int mark)
        {
            DrawRect(new Rect2(at - new Vector2(12, 9), new(24, 18)), SteamProps.MarkTone(mark));
            var white = mark == 5 ? new Color(0.10f, 0.10f, 0.12f) : new Color(0.95f, 0.91f, 0.80f);
            void Bar(float wide, float tall, float up = 0) => DrawRect(new Rect2(at + new Vector2(-wide / 2, up - tall / 2), new(wide, tall)), white);
            void Corners(params Vector2[] corners) => DrawColoredPolygon(corners.Select(p => at + p).ToArray(), white);
            switch (mark)
            {
                case 1: DrawCircle(at, 5.5f, white, antialiased: true); break;
                case 2: Bar(10, 10); break;
                case 3: Corners(new(-6.5f, 5), new(0, -6), new(6.5f, 5)); break;
                case 4: Corners(new(-6.5f, 0), new(0, -6.5f), new(6.5f, 0), new(0, 6.5f)); break;
                case 5: Bar(12, 4); Bar(4, 12); break;
                default: Bar(13, 3.5f, -3); Bar(13, 3.5f, 3); break;
            }
        }

        private string NextOpening(Customer c)
        {
            long now = Hud._game.Clock.TimeOfDay;
            if (c.Def.OpenAt(now)) return Hud._game.Clock.Paused ? "waits for the shaft" : "opens now";
            foreach (var (from, _) in c.Def.Hours)
                if (from > now) return $"opens {from / 3600:00}:{from / 60 % 60:00}";
            return "closed for today";
        }
    }

    // ---- right: what can be bought ----

    private static readonly Dictionary<string, string> Abouts = new()
    {
        ["small_engine"] = "Turns a shaft with steam, from half a bar on, best from two.", ["slide_engine"] = "Turns a shaft with steam, and makes two thirds more of it than the old one. It has to stand on the ground.", ["shaft"] = "Carries the turning of an engine.",
        ["regulator"] = "Point it at a gauge, then at a machine: it opens and shuts the machine by the gauge.", ["boiler"] = "Stands on a firebox and needs water. Bursts beyond 7 bar, or if it runs dry.",
        ["firebox"] = "Burns coal and heats the boiler on top of it.", ["ash_pan"] = "Goes in front of a firebox and gathers its ash.", ["safety_valve"] = "On top of a boiler: lets steam out at 4.5 bar.",
        ["whistle"] = "On top of a boiler. Sounds while it is open.", ["steam_pipe"] = "Carries steam. Click where it begins and where it ends.", ["wrapped_steam_pipe"] = "A steam pipe that loses only a quarter of the heat. Click where it begins and where it ends.", ["steam_valve"] = "Goes between two steam pipes. It is built shut.",
        ["coal_store"] = "Coal by the wagon, at half the price.",
        ["exhaust_heater"] = "On top of the old engine: its exhaust warms the water that goes through.", ["steam_pump"] = "Presses water into a boiler with steam of that boiler.",
        ["water_pipe"] = "Carries water. Click where it begins and where it ends.", ["pressure_gauge"] = "Reads the pressure of the boiler or pipe it is on.", ["water_glass"] = "Reads how full of water a boiler is.",
    };

    /// <summary>The rows of the shop, what each is good for, and whether it is the one chosen.</summary>
    private readonly List<(Button Row, string Name, Func<string> Words, bool Chosen, SetDef? Set)> _shopWords = new();
    private RichTextLabel _shopAbout = null!;
    private VBoxContainer _placeRows = null!;
    private readonly List<(Label Label, Func<(string Text, Color Tone)> Price)> _shopPrices = new();
    /// <summary>The set of the shop that the mouse is on, or null.</summary>
    public SetDef? Pointed { get; private set; }
    /// <summary>The machine whose places are listed; "" for none.</summary>
    private string _openKind = "", _lastChosen = "";
    /// <summary>"New engine" for "New engine: cellar".</summary>
    private static string KindOf(SetDef set) => set.Title.Split(": ")[0];

    /// <summary>Under the list stands what one of them is good for: the one under the mouse, or the one chosen, or the first. All of them at once would cover the customers' signs.</summary>
    private void Explain()
    {
        Pointed = null;
        foreach (var (label, price) in _shopPrices)
        {
            var (text, tone) = price();
            // A long name and a long price would be written over each other: then what is missing is left out, and the grey says it.
            if (text.IndexOf(" (", StringComparison.Ordinal) is > 0 and var extra && label.GetParent() is Button named && WidthOf(named, named.Text) + WidthOf(label, text) > Inner - 34) text = text[..extra];
            if (label.Text != text) label.Text = text;
            if (label.GetThemeColor("font_color") != tone) label.AddThemeColorOverride("font_color", tone);
        }
        if (_shopWords.Count == 0) return;
        int at = _shopWords.FindIndex(w => w.Row.IsHovered()); // and not where the mouse is: whoever plays by a script has another one
        Pointed = at < 0 ? null : _shopWords[at].Set;
        if (at < 0) at = Math.Max(0, _shopWords.FindIndex(w => w.Chosen));
        // With its name before it: the words stand under the last row, and may be about the first.
        string words = $"{Strong(C.Text, _shopWords[at].Name)}  {Ui.Tint(C.Dim, _shopWords[at].Words())}";
        if (_shopAbout.Text == words) return;
        _shopAbout.Text = words;
        _shop.ResetSize();
        _right.ResetSize();
    }

    private static float WidthOf(Control on, string text) => on.GetThemeFont("font").GetStringSize(text, fontSize: on.GetThemeFontSize("font_size")).X;

    /// <summary>What there is to buy: whole sets with their places, or single pieces.</summary>
    /// <param name="chosen">The set whose places are on show.</param>
    /// <param name="inHand">The single piece in hand.</param>
    public void Shop(SetDef? chosen, string inHand)
    {
        var sets = _game.Shop.ToList();
        var things = _game.Things.Values.Where(t => _game.IsUnlocked(t.Name)).ToList();
        // Whose places are shown on the ground, or by "Show the places" on the card, is open here as well.
        if (chosen != null && chosen.Name != _lastChosen) _openKind = KindOf(chosen);
        _lastChosen = chosen?.Name ?? "";
        // The rows stay for as long as they are the same: with the purse only their prices change, and a row made anew would not know that the mouse is on it.
        string key = Pieces ? $"p{inHand}|{string.Join(",", things.Select(t => t.Name))}" : $"s{chosen?.Name}|{_openKind}|{string.Join(",", sets.Select(s => s.Name))}|";
        bool hand = !Pieces && _game.CanHireAnother;
        key += hand;
        _shop.Visible = Pieces || sets.Count > 0 || hand;
        if (key == _shopKey)
        {
            Explain();
            return;
        }
        _shopKey = key;
        Emptied(_shopRows);
        _shopWords.Clear();
        _shopPrices.Clear();
        _shopRows.AddChild(Head(Pieces ? "SINGLE PIECES, IN CROWNS" : "WHAT TO BUY, IN CROWNS"));
        if (Pieces)
        {
            foreach (var thing in things)
            {
                var row = Entry(Cap(SteamDefs.Title(thing.Name)), () => ($"{thing.Cost}", _game.Purse.Free >= thing.Cost ? C.Good : C.Dim), thing.Name == inHand, () => PieceChosen?.Invoke(thing.Name));
                _shopRows.AddChild(row);
                _shopWords.Add((row, Cap(SteamDefs.Title(thing.Name)), () => Abouts.GetValueOrDefault(thing.Name, ""), thing.Name == inHand, null));
            }
        }
        else
            // First what, then where: a machine for which there are several places is one row, and its places stand under it once it has been clicked.
            foreach (var set in sets)
            {
                string kind = KindOf(set);
                var same = sets.Where(s => KindOf(s) == kind).ToList();
                bool places = same.Count > 1;
                if (places && same[0] == set)
                {
                    var head = Entry(kind, () => ($"{same.Count} places, from {same.Min(_game.CostOf)}", ToneOf(same.MinBy(_game.CostOf)!)), _openKind == kind, () => { _openKind = _openKind == kind ? "" : kind; _shopKey = ""; if (chosen != null && KindOf(chosen) == kind) SetChosen?.Invoke(chosen); },
                        _openKind == kind ? "chevron-down" : "chevron-right");
                    _shopRows.AddChild(head);
                    _shopWords.Add((head, kind, () => _openKind == kind ? "Point at a place to see it in the house. A click only marks it: you pay when you build there." : _game.Kinds(same), _openKind == kind && chosen == null, null));
                }
                if (places && _openKind != kind) continue;
                if (places && same[0] == set)
                {
                    // A line at their left holds the places together, or the next machine would pass for one of them.
                    var group = new PanelContainer();
                    var line = new StyleBoxFlat { DrawCenter = false, BorderColor = C.Accent, BorderWidthLeft = 2, ContentMarginLeft = 14, ExpandMarginLeft = -8 };
                    group.AddThemeStyleboxOverride("panel", line);
                    group.AddChild(_placeRows = Column(6));
                    _shopRows.AddChild(group);
                }
                var row = Entry(places ? Cap(set.Title[(kind.Length + 2)..]) : set.Title, () => (PriceOf(set), ToneOf(set)), set == chosen, () => SetChosen?.Invoke(set));
                (places ? _placeRows : _shopRows).AddChild(row);
                _shopWords.Add((row, set.Title, () => set == chosen ? Ui.Tint(C.Accent, "Its place glows: click it there.") : _game.AboutOf(set) + (places ? "" : " A click only marks its place: you pay when you build there."), set == chosen, set));
            }
        if (hand)
        {
            var row = Entry($"Take on {SteamGame.Helper}", () => ($"{_game.Level.Wage} a day", C.Good), false, () => HandAsked?.Invoke());
            _shopRows.AddChild(row);
            _shopWords.Add((row, SteamGame.Helper, () => _game.Level.Helper, false, null));
        }
        _shopRows.AddChild(_shopAbout = Ui.RichText(Inner, Ui.Small));
        Explain();

        // Green for what one can pay, orange for what one pays with the money that is owed tonight.
        Color ToneOf(SetDef set) => _game.BringsDebt(set) || _game.Purse.Free < _game.CostOf(set) && _game.OnCredit(set) ? C.Warn : _game.Purse.Free >= _game.CostOf(set) ? C.Good : C.Dim;

        string PriceOf(SetDef set) => _game.CostOf(set) is var cost && _game.Purse.Free >= cost ? $"{cost}" : _game.OnCredit(set) ? $"{cost} (on credit)" : $"{cost} ({cost - Math.Floor(_game.Purse.Crowns):0} short)";

        static Label Head(string text)
        {
            var head = Line(Ui.Small, C.Accent, bold: true);
            head.Text = text;
            return head;
        }
        Button Entry(string text, Func<(string Text, Color Tone)> price, bool on, Action click, string? icon = null)
        {
            var button = LowButton(text, click, icon, Ui.Body);
            (button.ToggleMode, button.Alignment) = (true, HorizontalAlignment.Left);
            button.SetPressedNoSignal(on);
            var label = Line(Ui.Body, C.Good, bold: true);
            _shopPrices.Add((label, price));
            (label.HorizontalAlignment, label.VerticalAlignment) = (HorizontalAlignment.Right, VerticalAlignment.Center);
            label.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            label.OffsetRight = -10;
            button.AddChild(label);
            return button;
        }
    }

    // ---- right: the machine that was clicked ----

    /// <summary>A line of buttons for a machine: what it is about, and what can be chosen, of which one may be on.</summary>
    public sealed record Handle(string Title, params (string Label, bool On, Action Do)[] Choices);

    private object? _aboutWhom;
    private IReadOnlyList<Handle> _handles = [];

    /// <summary>All about one machine and all that can be done with it; empty for none.</summary>
    /// <param name="whom">What it is about: two things may have the very same buttons.</param>
    public void About(object? whom, string text, IReadOnlyList<Handle> handles)
    {
        _handles = handles;
        _about.Visible = text.Length > 0;
        if (_aboutText.Text != text)
        {
            _aboutText.Text = text;
            _about.ResetSize();
        }
        // Always, and not only for new buttons: a thing without any may be the first that is clicked.
        _about.OffsetTop = _about.OffsetBottom = _bar.GetGlobalRect().Position.Y - GetViewportRect().Size.Y - Ui.Gap;
        string key = string.Join("|", handles.Select(h => h.Title + string.Join(",", h.Choices.Select(c => c.Label + c.On))));
        if (key == _aboutKey && whom == _aboutWhom) return;
        (_aboutKey, _aboutWhom) = (key, whom);
        Emptied(_aboutRows);
        for (int i = 0; i < handles.Count; i++)
        {
            var handle = handles[i];
            if (handle.Title.Length > 0)
            {
                var title = Line(Ui.Small, C.Dim);
                title.Text = handle.Title;
                _aboutRows.AddChild(title);
            }
            var row = Row(5);
            _aboutRows.AddChild(row);
            for (int j = 0; j < handle.Choices.Length; j++)
            {
                var (label, on, _) = handle.Choices[j];
                (int line, int place) = (i, j);
                var button = LowButton(label, () => _handles[line].Choices[place].Do(), size: Ui.Body); // what it does now, not what it did when it was made
                (button.ToggleMode, button.SizeFlagsHorizontal) = (true, SizeFlags.ExpandFill);
                button.SetPressedNoSignal(on);
                row.AddChild(button);
            }
        }
        _about.ResetSize();
    }

    // ---- bottom middle: needle, glass, grate ----

    /// <summary>What one always wants to see: the pressure with the range that is good, the water, and the coal.</summary>
    private sealed partial class Gauges : Control
    {
        public const float Wide = 400, Tall = 132, WithShaft = 532;
        private const float Top = 700, Low = SteamGame.GoodNeedle, High = 370, Blows = 400;
        public required SteamGame Game;
        private float _pressure, _level, _before, _turns;
        private double _since, _longSince;
        private int _trend, _creeps;
        /// <summary>The glass of a boiler upstairs, in thousandths; under 0 for none.</summary>
        private float _upper = -1;
        private float _early;
        private bool _looked;

        public override void _Process(double delta)
        {
            // A game that is loaded has its pressure already: that is no news.
            if (!_looked) (_looked, _pressure, _before, _early) = (true, Game.Pressure, Game.Pressure, Game.Pressure);
            _pressure = Mathf.Lerp(_pressure, Game.Pressure, 1 - Mathf.Exp(-6 * (float)delta));
            // The glass has not been read before the first step, and it does not fill up when it is.
            _level = _level <= 0 ? Game.WaterLevel : Mathf.Lerp(_level, Game.WaterLevel, 1 - Mathf.Exp(-6 * (float)delta));
            _upper = Game.UpperWater is not { } there ? -1 : _upper < 0 ? there : Mathf.Lerp(_upper, there, 1 - Mathf.Exp(-6 * (float)delta));
            _turns = Mathf.Lerp(_turns, Game.ShaftTurns, 1 - Mathf.Exp(-6 * (float)delta));
            if ((_since += delta) > 1.5)
            {
                _trend = _pressure > _before + 4 ? 1 : _pressure < _before - 4 ? -1 : 0;
                (_since, _before) = (0, _pressure);
            }
            // What is too slow for that is seen in a longer while.
            if ((_longSince += delta) > 6)
            {
                _creeps = _pressure > _early + 3 ? 1 : _pressure < _early - 3 ? -1 : 0;
                (_longSince, _early) = (0, _pressure);
            }
            QueueRedraw();
        }

        private static float Angle(float value) => Mathf.DegToRad(150 + 240 * Mathf.Clamp(value / Top, 0, 1));

        public override void _Draw()
        {
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), C.Panel, C.Edge);
            var middle = new Vector2(76, 72);
            const float r = 54;
            DrawCircle(middle, r + 5, C.Accent.Darkened(0.45f));
            DrawCircle(middle, r + 1, new Color(0.93f, 0.88f, 0.76f));
            DrawArc(middle, r - 6, Angle(Low), Angle(High), 32, new Color(0.25f, 0.55f, 0.28f), 7, true);
            DrawArc(middle, r - 6, Angle(Blows), Angle(Top), 32, new Color(0.75f, 0.16f, 0.10f), 7, true);
            var ink = new Color(0.12f, 0.09f, 0.07f);
            for (int bar = 0; bar <= 7; bar++)
            {
                var way = Vector2.FromAngle(Angle(bar * 100));
                DrawLine(middle + way * (r - 2), middle + way * (r - 12), ink, 1.5f, true);
                Ui.Write(this, middle + way * (r - 20) + new Vector2(-3, 5), $"{bar}", 12, ink);
            }
            var needle = Vector2.FromAngle(Angle(_pressure));
            DrawLine(middle - needle * 12, middle + needle * (r - 8), ink, 3, true);
            DrawCircle(middle, 5, C.Accent.Darkened(0.3f));

            Ui.Write(this, new(146, 30), "Pressure", Ui.Small, C.Dim);
            var color = _pressure > Blows ? C.Bad : _pressure < Low ? C.Warn : C.Good;
            float x = 146 + Ui.Write(this, new(146, 56), $"{_pressure / 100:0.0} bar", Ui.Large, color, bold: true);
            Ui.Write(this, new(146, 74), _trend > 0 ? "rises" : _trend < 0 ? "falls" : _creeps > 0 ? "rises slowly" : _creeps < 0 ? "falls slowly" : "steady", Ui.Small, C.Dim);
            int coal = Game.Of("firebox").Sum(f => Game.CoalOn(f.Entity!)), left = Game.Find("coal") is { } box ? Game.Sim.Machines.CountOf(box, Game.World.EntityDefs["coal"]) : 0;
            Ui.Write(this, new(146, 98), "In the fire", Ui.Small, C.Dim);
            Ui.Write(this, new(146, 119), coal == 0 ? "no coal" : coal == 1 ? "1 bucket" : $"{coal} buckets", Ui.Body, coal == 0 ? C.Bad : coal < 2 ? C.Warn : C.Text, bold: true);
            Ui.Write(this, new(248, 98), "In the box", Ui.Small, C.Dim);
            Ui.Write(this, new(248, 119), left == 1 ? "1 bucket" : $"{left} buckets", Ui.Body, left < 10 ? C.Bad : C.Text, bold: true);

            Ui.Write(this, new(248, 30), "Water", Ui.Small, C.Dim);
            if (Game.Sim.Tick == 0) Ui.Write(this, new(248, 56), "...", Ui.Large, C.Dim, bold: true);
            // With a boiler on each floor the number is that of the lower glass, and a word says whose it is: one that runs dry must not hide behind the other.
            float level = _upper >= 0 ? Math.Min(_level, _upper) : _level;
            if (Game.Sim.Tick > 0) Ui.Write(this, new(248, 56), $"{level / 10:0} %", Ui.Large, level < 250 ? C.Bad : level is < 400 or > 850 ? C.Warn : C.Good, bold: true);
            bool under = level < 250 && Game.Sim.Tick > 0;
            Ui.Write(this, new(248, 74), _upper >= 0 ? _upper < _level ? "upstairs" : "in the cellar" : under ? "under the line" : "red line: 25 %", Ui.Small, under ? C.Bad : C.Dim);
            var glass = new Rect2(346, 14, 26, 104);
            DrawRect(glass.Grow(4), C.Accent.Darkened(0.45f));
            DrawRect(glass, new Color(0.10f, 0.09f, 0.09f));
            void Fill(float x, float wide, float to)
            {
                float high = glass.Size.Y * Mathf.Clamp(to / 1000, 0, 1);
                DrawRect(new Rect2(x, glass.End.Y - high, wide, high), new Color(0.38f, 0.66f, 0.86f));
            }
            Fill(glass.Position.X, _upper >= 0 ? 11 : glass.Size.X, _level);
            if (_upper >= 0) // two glasses side by side: the cellar at the left, upstairs at the right
            {
                Fill(glass.Position.X + 15, 11, _upper);
                DrawRect(new Rect2(glass.Position.X + 11, glass.Position.Y, 4, glass.Size.Y), C.Accent.Darkened(0.45f));
            }
            float low = glass.End.Y - glass.Size.Y * 0.25f;
            DrawLine(new(glass.Position.X - 4, low), new(glass.End.X + 4, low), C.Bad, 2);
            if (Size.X > Wide) DrawShaft(new(458, 60));
        }

        /// <summary>The turns of the line shaft, with the mark under which threads break.</summary>
        private void DrawShaft(Vector2 middle)
        {
            const float r = 44, most = 300;
            float At(float turns) => Mathf.DegToRad(150 + 240 * Mathf.Clamp(turns / most, 0, 1));
            int breaks = Game.Customers.Max(c => c.Def.Thread > 0 ? c.Breaks : 0);
            bool strains = Game.ThreadsStrain;
            DrawCircle(middle, r + 5, strains ? C.Bad : C.Accent.Darkened(0.45f));
            DrawCircle(middle, r + 1, new Color(0.93f, 0.88f, 0.76f));
            DrawArc(middle, r - 5, At(0), At(breaks), 32, new Color(0.75f, 0.16f, 0.10f), 6, true);
            DrawArc(middle, r - 5, At(breaks), At(most), 32, new Color(0.25f, 0.55f, 0.28f), 6, true);
            var ink = new Color(0.12f, 0.09f, 0.07f);
            for (int mark = 0; mark <= most; mark += 50) DrawLine(middle + Vector2.FromAngle(At(mark)) * (r - 2), middle + Vector2.FromAngle(At(mark)) * (r - (mark % 100 == 0 ? 12 : 8)), ink, 1.5f, true);
            var needle = Vector2.FromAngle(At(_turns));
            DrawLine(middle - needle * 9, middle + needle * (r - 7), ink, 3, true);
            DrawCircle(middle, 4, C.Accent.Darkened(0.3f));
            Ui.Write(this, middle + new Vector2(-42, 64), $"Shaft {_turns:0}", Ui.Body, strains ? C.Bad : _turns < breaks + 10 ? C.Warn : C.Good, bold: true);
        }
    }

    // ---- words that come and go ----

    /// <summary>What can be heard, for whoever does not hear it, or not yet.</summary>
    public void Hear(IReadOnlyList<string> captions)
    {
        string text = captions.Count == 0 || SheetShown ? "" : $"{Ui.Tint(C.Dim, "You hear:")}  " + string.Join("   ", captions.Select(c => Ui.Tint(C.Warn, c)));
        _heardBox.Visible = text.Length > 0;
        if (_heard.Text == text) return;
        _heard.Text = text;
        _heardBox.ResetSize();
    }

    public void Say(string text) => _toast.Say(LastSaid = Cap(text));

    private const double PaceNoteStands = 6;
    private double _paceNote;

    /// <summary>Why time does not run on, or no longer: right under the buttons of the pace, where whoever has pressed one looks.</summary>
    public void SayPace(string text)
    {
        _paceText.Text = Ui.Tint(C.Accent, LastSaid = Cap(text));
        _paceNote = PaceNoteStands;
        _paceBox.ResetSize();
    }

    /// <summary>Takes back what was said: it belonged to another day.</summary>
    public void Hush()
    {
        _toast.Clear();
        _paceNote = 0;
    }

    /// <summary>Words beside the mouse; bbcode, empty for none.</summary>
    public void Hint(string text, Vector2 mouse)
    {
        _hintBox.Visible = text.Length > 0 && !SheetShown;
        if (!_hintBox.Visible) return;
        if (text != _hintText)
        {
            _hint.Text = _hintText = text;
            _hintBox.ResetSize();
        }
        var room = GetViewportRect().Size;
        var at = mouse + new Vector2(22, 20);
        if (at.X + _hintBox.Size.X > room.X - 8) at.X = mouse.X - _hintBox.Size.X - 14;
        if (at.Y + _hintBox.Size.Y > room.Y - 8) at.Y = mouse.Y - _hintBox.Size.Y - 14;
        _hintBox.Position = at.Round();
    }

    // ---- sheets ----

    public void CloseSheet() => _sheet.Close();
    /// <summary>Away from the sheet without choosing anything of it: closes it, unless it has a way of its own to go back.</summary>
    public void StepBack() => (_stepBack ?? CloseSheet)();
    /// <summary>The sheet has a way of its own to go back, so that it is not simply closed.</summary>
    public bool LeadsAway => _stepBack != null;
    /// <summary>What the first button of the sheet does.</summary>
    public void Answer() => _answer?.Invoke();

    private void Page(string title, string text, float width, params (string Label, string Icon, Action Do)[] answers)
    {
        _answer = answers[0].Do;
        _stepBack = null;
        _sheet.Show(title, text, width, answers);
    }

    /// <param name="goOn">Goes on from the save of this level; null if there is none.</param>
    public void ShowIntro(Action? goOn = null)
    {
        var parts = _game.Level.Intro.Split('*'); // every second one stands between two stars
        string text = string.Concat(parts.Select((p, i) => i % 2 == 1 ? Strong(C.Accent, p) : p));
        (string, string, Action) begin = ("Begin", "play", CloseSheet);
        if (goOn == null) Page(_game.Level.Name, text, 780, begin);
        else Page(_game.Level.Name, text, 780, ("Go on from the save", "rotate-ccw", goOn), begin);
    }

    /// <summary>The first page: which works to run.</summary>
    /// <param name="stay">Goes back to what is being played; null if nothing is.</param>
    /// <param name="leave">Goes back to where the games are chosen.</param>
    public void ShowWorks(Action? stay, Action leave, params (string Title, string About, bool Saved, Action Do)[] works)
    {
        Page("Banked Fires",
            "Steam, coal, and people who pay for the power that arrives." + (stay == null ? "" : " What you have not saved is lost when you begin.") + "\n\n" + string.Join("\n\n", works.Select((w, i) => $"{Strong(C.Accent, $"{i + 1}. {w.Title}")}\n{w.About}{(w.Saved ? "\n" + Ui.Tint(C.Good, "There is a save to go on from.") : "")}")),
            700, [.. stay == null ? [] : new[] { ("Stay here", "undo-2", stay) }, .. works.Select((w, i) => ($"{i + 1}. {w.Title}", "play", w.Do)), .. stay == null ? new[] { ("Other games", "log-out", leave) } : []]);
        _stepBack = stay ?? leave;
    }

    public void ShowHelp()
    {
        string Row(string key, string what) => $"[cell]{Ui.Key(key)}    [/cell][cell]{what}      [/cell]";
        Page("Help",
            "[b]Click[/b] a machine to see what it does and to set it. [b]Click[/b] what glows on the ground to build it there.\n\n"
            + "[table=4]"
            + Row("Space", "pause") + Row("1 2 3", "speed: normal, twice, four times")
            + Row("N", "do what the card says") + Row("O", "advice short or long")
            + Row("C", "single pieces, or whole sets") + Row("U", "undo what was built last")
            + Row("K", "take down what is yours") + Row("R", "turn the piece in hand")
            + Row("W A S D", "move the view") + Row("Wheel", "nearer or farther")
            + Row("Q E", "turn the view") + Row("Z X", "tilt the view")
            + Row("F5", "save") + Row("F9", "load")
            + "[/table]\n\n"
            + $"{Strong(C.Accent, "The damper")} of the firebox says how fast it burns. A fire is slow: act before the needle is where you want it.\n"
            + $"{Strong(C.Accent, "At noon")} most of them shut and want nothing. The fire does not know that.\n"
            + $"{Strong(C.Accent, "The pump")} runs on steam of the boiler. Without pressure only the filling cock brings water.\n"
            + $"{Strong(C.Accent, "Pay")} is by amount, from half of what they want on. A good day is 95 %.\n"
            + $"{Strong(C.Accent, "Due tonight")} are the rent, the wages, and the coal burnt so far: so it grows through the day.\n"
            + $"{Strong(C.Accent, "Power")} is counted in units. Rest the mouse on a customer's card to see how many they want.\n"
            + $"{Strong(C.Accent, "Listen.")} A machine sounds wrong before it looks wrong. Click it to put your ear to it.\n"
            + $"{Strong(C.Accent, "Speed")} goes back to normal by itself when somebody asks for you or something is wrong. {Strong(C.Accent, "Next")} runs on through quiet hours until there is something to do.",
            860, ("Go on", "play", CloseSheet));
    }

    /// <summary>The page of the day.</summary>
    /// <param name="on">Leads on to the next works, once these are won; null if there are none.</param>
    public void ShowPage(Action next, (string Name, Action Do)? on = null)
    {
        var page = _game.Page;
        long sum = page.Sold.Sum(s => s.Cents) + page.Spent.Sum(s => s.Cents);
        string Money(long cents) => Ui.Tint(cents < 0 ? C.Bad : C.Good, $"{cents / 100.0:+0.0;-0.0;0.0}");
        // First what became of the day and what is coming: on a full day the page is longer than the picture.
        string text = "";
        int good = _game.Customers.Count(c => c.GoodDay);
        if (_game.Done) text += Strong(C.Good, _game.OrderIsKept ? $"The level is won! {_game.Level.Won}" : _game.Level.Order == null ? $"{good} customers were served well all day. The level is won!" : $"Served well all day: {good} of {_game.Level.Goal}.") + "\n\n";
        else text += $"Served well all day: {good} of {_game.Level.Goal}.{(_game.Customers.Any(c => c.Signed && c.Late) ? " Whoever signed during the day counts from tomorrow." : "")}\n\n";
        if (_game.Tidings() is { Length: > 0 } tidings) text += Strong(C.Accent, "What people say: ") + tidings + "\n\n";
        text += "[table=3]";
        foreach (var (title, cents, share) in page.Sold)
            text += $"[cell]{title}        [/cell][cell][right]{Money(cents)}      [/right][/cell][cell]{Ui.Tint(share >= Customer.Enough ? C.Good : C.Warn, $"got {share / 10} % of {(page.Notes.Any(n => n.Contains($"{title}: you had promised")) ? "the usual, but not the rush" : "what they wanted")}")}{(_game.Customers.Any(c => c.Def.Title == title && c.Late) ? Ui.Tint(C.Dim, "; signed during the day, counts from tomorrow") : "")}[/cell]";
        foreach (var (what, cents) in page.Spent)
            text += $"[cell]{NameOf(what)}        [/cell][cell][right]{Money(cents)}      [/right][/cell][cell]{(what == Entry.Coal && _game.StoreSaved(cents) is > 0 and var saved ? Ui.Tint(C.Good, $"by the wagon; the store saved {saved / 100.0:0.0}") : " ")}[/cell]";
        text += $"[cell][b]Total[/b][/cell][cell][right][b]{Money(sum)}[/b]      [/right][/cell][cell][b]{Crowns(_game.Purse.Cents)} crowns in the purse[/b][/cell][/table]\n";
        if (_game.Helped && _game.Purse.Owed > 0) text += "\n" + Ui.Tint(C.Warn, $"The town has paid your debts, this once. It takes a third of what comes in until {Crowns(_game.Purse.Owed)} crowns are paid back.") + "\n";
        if (_game.Purse.Cents < 0) text += "\n" + Ui.Tint(C.Warn, $"You are in debt. Coal still comes, down to {_game.Purse.Limit / 100} crowns below nothing, but nothing can be bought.") + "\n";
        text += "\n" + Strong(C.Accent, "For tomorrow: ") + _game.Question() + "\n";
        if (page.Notes.Count > 0) text += $"\n{Strong(C.Accent, "What happened")}\n" + string.Join("\n", Together(page.Notes)) + "\n";
        text += "\n" + Ui.Tint(C.Dim, "Where the heat of the coal went: " + string.Join(", ", page.Heat.Select((h, i) => $"{page.Percent(i)} % {h.Where}"))) + "\n";
        Page(_game.OrderIsKept ? "The level is won" : _game.Done ? "The works are running" : $"Day {page.Day} is over", text, 760, [(_game.Done ? "One more day" : "Next day", "play", next), .. _game.Done && on is { } more ? new[] { ($"Save, and on to {more.Name}", "chevrons-right", more.Do) } : []]);
    }

    /// <summary>What happened to several at the same minute, like the threads of every floor, is one line.</summary>
    private static List<string> Together(IEnumerable<string> notes)
    {
        var lines = new List<string>();
        (string Time, string Who, string What) last = default;
        foreach (string note in notes)
        {
            int time = note.IndexOf("  ", StringComparison.Ordinal), colon = note.IndexOf(": ", StringComparison.Ordinal);
            var now = time > 0 && colon > time ? (note[..time], note[(time + 2)..colon], note[colon..]) : (note, "", "");
            if (now.Item2 != "" && now.Item1 == last.Time && now.Item3 == last.What && last.Who != "")
            {
                last.Who += ", " + now.Item2;
                lines[^1] = $"{last.Time}  {last.Who}{last.What.Replace("crowns.", "crowns each.")}";
                continue;
            }
            last = now;
            lines.Add(note);
        }
        return lines;
    }

    private static string NameOf(Entry what) => what switch { Entry.Built => "Built and mended", Entry.Refunds => "Taken down", Entry.Town => "The town", Entry.Threads => "Broken threads", _ => what.ToString() };

    public void ShowLost(Action again, Action anew) => Page("The bailiff",
        "There is nothing left to pay the coal with, and the town does not help twice.\n\nThe day can be begun once more, as the morning found it.", 640,
        ("Begin the day again", "rotate-ccw", again), ("Begin the level again", "hammer", anew));

    // ---- per frame ----

    public void Status()
    {
        _purse.Text = Crowns(_game.Purse.Cents);
        _purse.AddThemeColorOverride("font_color", _game.Purse.Cents < 0 ? C.Bad : C.Text);
        long due = _game.DueTonight;
        _due.Text = due == 0 ? "crowns" : $"{(due + 50) / 100} due tonight";
        _due.AddThemeColorOverride("font_color", due > _game.Purse.Cents ? C.Warn : C.Dim);
        _clock.Text = _game.Clock.Paused ? $"{_game.Clock.TimeText}, waits" : $"Day {_game.Day}   {_game.Clock.TimeText}";
    }

    /// <summary>What is on show and where, by name; a script looks whether anything covers anything else.</summary>
    public IEnumerable<(string Name, Rect2 At)> Panels()
    {
        foreach (var (name, box) in new (string, Control)[] { ("status", _status), ("pace", _paceBox), ("day", _strip), ("shop", _shop), ("machine", _about), ("gauges", _gauges), ("actions", _bar), ("message", _toast), ("advice", _advice), ("heard", _heardBox) }.Concat(_cards.Select((c, i) => ($"customer {i + 1}", (Control)c))))
            if (box.IsVisibleInTree()) yield return (name, box.GetGlobalRect());
    }

    public override void _Process(double delta)
    {
        _toast.Muted = SheetShown;
        _paceBox.Visible = (_paceNote -= delta) > 0 && !SheetShown;
        _paceBox.Position = new(_status.Position.X + _status.Size.X - _paceBox.Size.X, _status.Position.Y + _status.Size.Y + 6);
        foreach (var (button, pace) in _paces) button.SetPressedNoSignal(pace.On?.Invoke() ?? false);
    }
}
