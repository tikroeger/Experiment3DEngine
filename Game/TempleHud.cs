using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;
using Temple;

/// <summary>
/// What stands on the screen in the temple of traps: what to try next, the two with their hearts and stones, what just happened,
/// what a click would do, and the sheets for the beginning, the help and the end. It reads the game and changes nothing.
/// </summary>
public sealed partial class TempleHud : Control
{
    private static UiColours C => Ui.Colours;

    private TempleGame _game = null!;
    private RichTextLabel _advice = null!, _hint = null!;
    private PanelContainer _adviceBox = null!, _hintBox = null!, _pausedBox = null!;
    private Toast _toast = null!;
    private Sheet _sheet = null!;
    private ActionBar _bar = null!;
    private readonly List<Control> _cards = new();
    /// <summary>Said since the last picture: one search can find several things, and they are to be read together.</summary>
    private readonly List<string> _news = new();
    private string _adviceText = "", _hintText = "";
    private double _now;
    /// <summary>For each of the two: hearts when last looked, and until when the card is lit because one was lost.</summary>
    private readonly (int Hearts, double Until)[] _hurt = new (int, double)[2];

    /// <summary>Show what the player could try next.</summary>
    public bool Advises { get; set; } = true;
    /// <summary>Said at the top for as long as it is so.</summary>
    public bool Paused { get; set; }
    /// <summary>The line said last, for scripts.</summary>
    public string LastSaid { get; private set; } = "";
    /// <summary>What the buttons at the bottom right do; to be set before the hud goes on show.</summary>
    public IReadOnlyList<GameAction> Actions { get; set; } = Array.Empty<GameAction>();
    public Func<int, bool> Selected { get; set; } = _ => false;

    /// <summary>A card was clicked: one of the two, or the one for both.</summary>
    public event Action<int>? Picked;
    public event Action? BothPicked;
    /// <summary>A sheet was put away by its button, and starting again or loading was asked for by one.</summary>
    public event Action? Closed, Again, LoadAsked;

    public static TempleHud Create(TempleGame game)
    {
        var hud = new TempleHud { Name = "Hud", _game = game, MouseFilter = MouseFilterEnum.Ignore };
        hud.SetAnchorsPreset(LayoutPreset.FullRect);
        return hud;
    }

    public override void _Ready()
    {
        (_adviceBox, _advice) = Ui.TextBox(340);
        _adviceBox.Position = new Vector2(Ui.Margin, Ui.Margin);
        AddChild(_adviceBox);

        (_pausedBox, var paused) = Ui.TextBox(0, 9);
        paused.Text = $"[b]{Ui.Tint(C.Accent, "Paused")}[/b]   You can still give orders.   {Ui.Key("P")} goes on";
        _pausedBox.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterTop);
        _pausedBox.GrowHorizontal = GrowDirection.Both;
        _pausedBox.OffsetTop = _pausedBox.OffsetBottom = Ui.Margin;
        AddChild(_pausedBox);

        // From below: both, then the two in the order of their keys.
        float bottom = -Ui.Margin;
        var both = new BothCard { Hud = this, TooltipText = "Both  (3)\nBoth walk where you click." };
        both.Clicked += () => BothPicked?.Invoke();
        Place(both, BothCard.Tall);
        foreach (var who in _game.Party.Reverse())
        {
            var card = new ExplorerCard { Hud = this, Who = who, TooltipText = $"{who.Name}  ({who.Index + 1})\nFinds traps within {who.Eye} metres.{(who.Leaps ? " Leaps over gaps." : "")}" };
            card.Clicked += () => Picked?.Invoke(who.Index);
            Place(card, ExplorerCard.Tall);
        }

        AddChild(_bar = ActionBar.Create(Actions));
        (_hintBox, _hint) = Ui.TextBox(0, 9);
        _hintBox.Visible = false;
        AddChild(_hintBox);
        AddChild(_sheet = Sheet.Create());
        AddChild(_toast = Toast.Create(Ui.Margin));

        void Place(Card card, float tall)
        {
            card.SetAnchorsPreset(LayoutPreset.BottomLeft);
            (card.OffsetLeft, card.OffsetRight) = (Ui.Margin, Ui.Margin + Card.Wide);
            (card.OffsetTop, card.OffsetBottom) = (bottom - tall, bottom);
            bottom -= tall + Ui.Gap;
            AddChild(card);
            _cards.Add(card);
        }
    }

    /// <summary>What the cards and the buttons leave free at the bottom.</summary>
    public (float Left, float Right) FreeBelow => (Ui.Margin + Card.Wide + Ui.Gap, _bar.Position.X - Ui.Gap);

    /// <summary>A line about what happened, shown for a while.</summary>
    public void Say(string text)
    {
        LastSaid = text;
        if (!_news.Contains(text)) _news.Add(text);
    }

    /// <summary>Words beside the mouse: what a click there does. Empty for none. Bbcode.</summary>
    public void Hint(string text, Vector2 mouse)
    {
        _hintBox.Visible = text.Length > 0 && !SheetShown;
        if (!_hintBox.Visible) return;
        if (_hintText != text)
        {
            _hint.Text = _hintText = text;
            _hintBox.ResetSize();
        }
        var room = GetViewportRect().Size;
        var at = mouse + new Vector2(20, 18);
        if (at.X + _hintBox.Size.X > room.X - 8) at.X = mouse.X - _hintBox.Size.X - 14;
        if (at.Y + _hintBox.Size.Y > room.Y - 8) at.Y = mouse.Y - _hintBox.Size.Y - 14;
        _hintBox.Position = at.Round();
    }

    // ---- sheets ----

    public bool SheetShown => _sheet.Visible;
    /// <summary>The sheet on show is the one for the end: it stays until one of its answers is given.</summary>
    public bool EndShown { get; private set; }

    public void CloseSheet()
    {
        EndShown = false;
        _sheet.Close();
    }

    private static string Named(Explorer who) => $"{Ui.Key($"{who.Index + 1}")}  [b]{Ui.Tint(TrapsMain.PartyColors[who.Index], who.Name)}[/b]";
    private static string Point(string text) => $"[b]{Ui.Tint(C.Accent, text)}[/b]";

    public void ShowIntro()
    {
        var (ilka, oren) = (_game.Party[0], _game.Party[1]);
        _sheet.Show("The Temple of Traps",
            "Somewhere in this temple stands an idol. Carry it out, and bring both explorers out with it.\n\n"
            + $"{Named(ilka)} finds traps from {ilka.Eye} metres away, and can leap over a gap.\n"
            + $"{Named(oren)} has the steadier hands, for disarming what was found.\n\n"
            + $"{Point("Start here:")} click on the ground between the two stone jackals. That is the way in.\n"
            + $"{Point("Look before you walk:")} {Ui.Key("F")} looks for traps.\n"
            + $"{Point("If somebody goes down,")} they come round a few seconds later, not far away.",
            760, ("Begin", "play", () => Closed?.Invoke()));
    }

    public void ShowHelp()
    {
        EndShown = false;
        string Row(string key, string what) => $"[cell]{Ui.Key(key)}    [/cell][cell]{what}      [/cell]";
        _sheet.Show("Help",
            "[b]Click[/b] to walk, or to do what the words beside the mouse say. [b]Right click[/b] for everything that can be done there.\n\n"
            + "[table=4]"
            + Row("1 2", "choose one of the two") + Row("3", "both")
            + Row("F", "look for traps") + Row("T", "throw a stone; Esc puts it away")
            + Row("O", "what next: show or hide") + Row("P", "pause, and still give orders")
            + Row("M", "turn by turn, or real time") + Row("Enter", "end this turn")
            + Row("Space", "back to whoever is chosen") + Row("B", "walls up or down")
            + Row("W A S D", "move the view") + Row("Wheel", "nearer or farther")
            + Row("Q E", "turn the view") + Row("Z X", "tilt the view")
            + Row("F5", "save") + Row("F9", "load")
            + Row("F8", "twice: start again") + Row("Esc", "menu")
            + "[/table]\n\n"
            + $"{Point("Red ground")} is where a trap you have found strikes.\n"
            + $"{Point("Stones:")} one thrown at a wire sets the trap off from afar. More of them lie about.\n"
            + $"{Point("Hearts:")} whoever has lost all {Explorer.MaxHearts} is out of it for a few seconds, then comes round with all of them.",
            860, ("Go on", "play", () => Closed?.Invoke()));
    }

    /// <param name="canLoad">Is there a save to go back to?</param>
    public void ShowEnd(bool canLoad)
    {
        long seconds = _game.WonAt / 60;
        string text = "[center]Both are out, and the idol with them.\n\n"
            + $"Time: [b]{seconds / 60}:{seconds % 60:00}[/b]\n"
            + string.Join("\n", _game.Party.Select(w => $"{Ui.Tint(TrapsMain.PartyColors[w.Index], w.Name)}: {w.Hearts} of {Explorer.MaxHearts} hearts left")) + "[/center]";
        var answers = new List<(string, string, Action)> { ("Play again", "rotate-ccw", () => Again?.Invoke()) };
        if (canLoad) answers.Add(("Load the last save", "folder-open", () => LoadAsked?.Invoke()));
        _sheet.Show("The idol is yours", text, 560, answers.ToArray());
        EndShown = true;
    }

    // ---- per frame ----

    public override void _Process(double delta)
    {
        _now += delta;
        _pausedBox.Visible = Paused;
        _toast.Position = _toast.Position with { Y = Paused ? Ui.Margin + _pausedBox.Size.Y + Ui.Gap : Ui.Margin };
        // At the end there is still something to say about saving and loading, and the page leaves room for it.
        _toast.Muted = SheetShown && !EndShown;
        if (_news.Count > 0 && !_toast.Muted)
        {
            _toast.Say(string.Join("\n", _news));
            _news.Clear();
        }
        ShowAdvice();
        foreach (var who in _game.Party)
        {
            ref var h = ref _hurt[who.Index];
            h = (who.Hearts, who.Hearts < h.Hearts ? _now + 1.2 : h.Until);
        }
        foreach (var card in _cards) card.QueueRedraw();
    }

    private void ShowAdvice()
    {
        string advice = Advises ? _game.Advice() : "";
        _adviceBox.Visible = advice.Length > 0;
        if (advice.Length == 0 || advice == _adviceText) return;
        _adviceText = advice;
        _advice.Text = $"[font_size={Ui.Small}]{Point("WHAT NEXT?")}[/font_size]\n" + KeysIn().Replace(advice, m => Ui.Key(m.Value));
        _adviceBox.ResetSize();
    }

    /// <summary>The keys named in a piece of advice: "(F)", "press T".</summary>
    [GeneratedRegex(@"(?<=\()[A-Z0-9](?=\))|(?<=press )[A-Z]\b")]
    private static partial Regex KeysIn();

    // ---- the party ----

    /// <summary>A panel that is a button.</summary>
    private abstract partial class Card : Control
    {
        public const float Wide = 250;
        public required TempleHud Hud;
        public event Action? Clicked;
        protected bool Hover { get; private set; }

        protected Card()
        {
            MouseDefaultCursorShape = CursorShape.PointingHand;
            MouseEntered += () => Hover = true;
            MouseExited += () => Hover = false;
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
            Clicked?.Invoke();
            AcceptEvent();
        }

        protected Color Back(bool selected) => selected ? C.Raised : Hover ? C.Panel.Lightened(0.08f) : C.Panel;
    }

    /// <summary>One of the two: the key, the hearts, the stones, and what they are good at.</summary>
    private sealed partial class ExplorerCard : Card
    {
        public const float Tall = 78;
        public required Explorer Who;

        public override void _Draw()
        {
            var color = TrapsMain.PartyColors[Who.Index];
            bool selected = Hud.Selected(Who.Index) && !Who.Down;
            var back = Back(selected).Lerp(C.Bad, 0.6f * Mathf.Clamp((float)(Hud._hurt[Who.Index].Until - Hud._now), 0, 1));
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), back, selected ? color : C.Edge, selected ? 2 : 1);
            Ui.DrawNumber(this, new Vector2(26, 27), 13, $"{Who.Index + 1}", Who.Down ? C.Dim : color);
            float x = 48 + Ui.Write(this, new Vector2(48, 34), Who.Name, Ui.Large, Who.Down ? C.Dim : C.Text, bold: true);
            Ui.Write(this, new Vector2(x + 14, 33), Who.Leaps ? "sharp eyes, leaps" : "steady hands", Ui.Small, C.Dim, Size.X - x - 22);
            if (Who.Down)
            {
                Ui.Write(this, new Vector2(16, 63), "Out of it for a moment", Ui.Body, C.Bad);
                return;
            }
            for (int i = 0; i < Explorer.MaxHearts; i++) DrawHeart(new Vector2(25 + i * 21, 57), i < Who.Hearts ? C.Bad : C.Dim with { A = 0.25f });
            int stones = Hud._game.StonesOf(Who);
            string held = stones == 1 ? "1 stone" : $"{stones} stones";
            Ui.WriteRight(this, new Vector2(Size.X - 14, 62), held, Ui.Small, C.Dim);
            if (Hud._game.World.Entities.HeldBy(Who.Agent).Any(e => e.Def.Name == TempleGame.Idol))
                Ui.WriteRight(this, new Vector2(Size.X - 24 - Ui.Regular.GetStringSize(held, fontSize: Ui.Small).X, 62), "idol", Ui.Small, C.Accent, bold: true);
        }

        private void DrawHeart(Vector2 at, Color color)
        {
            // One shape, so that a pale heart shows no seams.
            var points = new Vector2[28];
            for (int i = 0; i < points.Length; i++)
            {
                float t = Mathf.Tau * i / points.Length, sin = Mathf.Sin(t);
                points[i] = at + 0.52f * new Vector2(16 * sin * sin * sin, -(13 * Mathf.Cos(t) - 5 * Mathf.Cos(2 * t) - 2 * Mathf.Cos(3 * t) - Mathf.Cos(4 * t)));
            }
            DrawColoredPolygon(points, color);
        }
    }

    /// <summary>Both at once. Turn by turn there is no such thing.</summary>
    private sealed partial class BothCard : Card
    {
        public const float Tall = 42;

        public override void _Draw()
        {
            bool possible = Hud._game.Sim.Mode != Sim.TimeMode.TurnBased && Hud._game.Party.All(w => !w.Down);
            bool selected = Hud._game.Party.All(w => Hud.Selected(w.Index));
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), Back(selected), selected ? C.Accent : C.Edge, selected ? 2 : 1);
            Ui.DrawNumber(this, new Vector2(26, Size.Y / 2), 11, "3", possible ? C.Accent : C.Dim);
            Ui.Write(this, new Vector2(48, Size.Y / 2 + 6), "Both together", Ui.Body, possible ? C.Text : C.Dim);
        }
    }
}
