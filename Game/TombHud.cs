using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using Sim.Scenarios;
using Tomb;

/// <summary>
/// What stands on the screen in the tomb: what to try next, the time and the loot, what just happened, the two with their wounds
/// and what they weigh, a hint at the mouse, and the sheets for the beginning, the help and the end. It reads the game and changes nothing.
/// </summary>
public sealed partial class TombHud : Control
{
    private static UiColours C => Ui.Colours;

    private TombGame _game = null!;
    private RichTextLabel _goals = null!, _hint = null!;
    private PanelContainer _goalsBox = null!, _hintBox = null!;
    private Toast _toast = null!;
    private Sheet _sheet = null!;
    private DayBar _day = null!;
    private readonly List<Card> _cards = new();
    private string _goalsText = "", _hintText = "";

    /// <summary>Say what the player could try next, not only what the day is about.</summary>
    public bool Advises { get; set; } = true;
    public Func<int, bool> Selected { get; set; } = _ => false;
    /// <summary>What the buttons at the bottom right do; to be set before this goes on show.</summary>
    public IReadOnlyList<GameAction> Actions { get; set; } = Array.Empty<GameAction>();
    /// <summary>A card was clicked, and a thing on a card.</summary>
    public event Action<int>? Picked;
    public event Action<int, Entity>? DropAsked;
    /// <summary>Asked for by the buttons of the last sheet.</summary>
    public event Action? Again, LoadAsked;
    /// <summary>The line said last, for scripts.</summary>
    public string LastSaid { get; private set; } = "";
    /// <summary>Is a line on show that can be read?</summary>
    public bool Says => _toast.Visible;
    /// <summary>A sheet lies over the game, which waits.</summary>
    public bool SheetShown => _sheet.Visible;
    /// <summary>The sheet on show is the one for the end.</summary>
    public bool EndShown { get; private set; }

    public static TombHud Create(TombGame game)
    {
        var hud = new TombHud { Name = "Hud", _game = game, MouseFilter = MouseFilterEnum.Ignore };
        hud.SetAnchorsPreset(LayoutPreset.FullRect);
        return hud;
    }

    public override void _Ready()
    {
        (_goalsBox, _goals) = Ui.TextBox(330);
        _goalsBox.Position = new Vector2(Ui.Margin, Ui.Margin);
        AddChild(_goalsBox);

        _day = new DayBar { Game = _game, MouseFilter = MouseFilterEnum.Ignore };
        _day.SetAnchorsPreset(LayoutPreset.CenterTop);
        _day.Position = new Vector2(-DayBar.Wide / 2, Ui.Margin);
        _day.Size = new Vector2(DayBar.Wide, DayBar.Tall);
        AddChild(_day);

        foreach (var who in _game.Party)
        {
            var card = new Card { Hud = this, Who = who, MouseDefaultCursorShape = CursorShape.PointingHand, TooltipText = $"{who.Profile.Good}\nA click on a thing carried puts it down." };
            card.SetAnchorsPreset(LayoutPreset.BottomLeft);
            card.Position = new Vector2(Ui.Margin, -Ui.Margin + Ui.Gap - (Card.Tall + Ui.Gap) * (_game.Party.Count - who.Index));
            card.Size = new Vector2(Card.Wide, Card.Tall);
            AddChild(card);
            _cards.Add(card);
        }
        AddChild(ActionBar.Create(Actions));
        (_hintBox, _hint) = Ui.TextBox(0, 9);
        AddChild(_hintBox);
        AddChild(_sheet = Sheet.Create());
        AddChild(_toast = Toast.Create(Ui.Margin + DayBar.Tall + Ui.Gap));
        _toast.Beside = new Control[] { _goalsBox };
    }

    public void Say(string text) => _toast.Say(LastSaid = text);

    /// <summary>Words beside the mouse: what a click there does. Empty for none. Bbcode.</summary>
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
        var at = mouse + new Vector2(20, 18);
        if (at.X + _hintBox.Size.X > room.X - 8) at.X = mouse.X - _hintBox.Size.X - 14;
        if (at.Y + _hintBox.Size.Y > room.Y - 8) at.Y = mouse.Y - _hintBox.Size.Y - 14;
        _hintBox.Position = at.Round();
    }

    // ---- sheets ----

    public void CloseSheet()
    {
        EndShown = false;
        _sheet.Close();
    }

    private static string Strong(Color color, string text) => Ui.Tint(color, $"[b]{text}[/b]");

    public void ShowIntro() => _sheet.Show("The Tomb of the Weighing Queen",
        "She weighed everybody who came before her. Her tomb still does.\n\n"
        + "Bring the [b]Queen's Heart[/b] to the camel before dusk, and whatever else you can carry.\n\n"
        + $"{Ui.Key("1")}  {Strong(TombMain.PartyColors[0], "Nessa, 50 kg.")} Sees loose slabs if she walks, and wedges them. Carries 24 kg.\n"
        + $"{Ui.Key("2")}  {Strong(TombMain.PartyColors[1], "Bo, 90 kg.")} Carries 64 kg, even a granite block. Lifts gates that have fallen shut.\n\n"
        + $"{Strong(C.Accent, "Everything is a scale.")} Plates, shelves and pedestals feel weight. If you take something away, leave the same weight in its place.\n"
        + $"{Strong(C.Accent, "Point before you click.")} The words beside the mouse say what a click does, and whether a scale will feel it.",
        820, ("Begin", "play", CloseSheet));

    public void ShowHelp()
    {
        EndShown = false;
        string Row(string key, string what) => $"[cell]{Ui.Key(key)}    [/cell][cell]{what}      [/cell]";
        _sheet.Show("Help",
            "[b]Click[/b] to walk, or to do what the words beside the mouse say. [b]Right click[/b] for everything that can be done there; on a person, to hand things over.\n\n"
            + "[table=4]"
            + Row("1 2", "choose Nessa or Bo") + Row("3", "both")
            + Row("R", "run or walk") + Row("T", "put down the heaviest thing")
            + Row("O", "advice on or off") + Row("B", "walls up or down")
            + Row("W A S D", "move the view") + Row("Space", "back to whoever is chosen")
            + Row("Q E", "turn the view") + Row("Wheel", "nearer or farther")
            + Row("F5", "save") + Row("F9", "load")
            + "[/table]\n\n"
            + $"{Strong(C.Accent, "Weight")} is what a body weighs and all it carries. The number on a plate says when it goes down.\n"
            + $"{Strong(C.Accent, "Loose slabs")} shoot darts. Nessa sees them five paces ahead at a walk, half as far at a run.\n"
            + $"{Strong(C.Accent, "If the tomb wakes,")} a boulder comes and the entrance closes. Loads slow you down.\n"
            + $"{Strong(C.Accent, "Three wounds")} and somebody is lost. Resting at the camp heals.\n"
            + $"{Strong(C.Accent, "The camel")} takes the loot from whoever comes near. With the Heart on it, click it to ride home.",
            820, ("Go on", "play", CloseSheet));
    }

    /// <param name="canLoad">Is there a save to go back to?</param>
    public void ShowEnd(bool canLoad)
    {
        if (_game.Result is not { } r) return;
        static string List(IReadOnlyList<string> names) => names.Count == 0 ? "nobody" : string.Join(", ", names);
        string text = $"[center]{r.Reason}[/center]\n\nHome: {Ui.Tint(C.Good, List(r.Home))}\n";
        if (r.Lost.Count > 0) text += $"Lost: {Ui.Tint(C.Bad, List(r.Lost))}\n";
        text += $"Time: {r.Seconds / 60}:{r.Seconds % 60:00}\n";
        if (r.Lines.Count > 0)
        {
            text += "\n[table=2]";
            foreach (var (what, points) in r.Lines) text += $"[cell][right]{Ui.Tint(points < 0 ? C.Bad : C.Good, $"{points:+0;-0}")}    [/right][/cell][cell]{char.ToUpper(what[0]) + what[1..]}[/cell]";
            text += "[/table]\n";
        }
        text += $"\n[center][font_size=28]{Strong(C.Accent, r.Won ? $"{r.Score} points: {r.Rank}" : r.Rank)}[/font_size][/center]";
        var answers = new List<(string, string, Action)> { ("Play again", "rotate-ccw", () => Again?.Invoke()) };
        if (canLoad) answers.Add(("Load the last save", "folder-open", () => LoadAsked?.Invoke()));
        _sheet.Show(r.Won ? "Home before dark" : "The tomb keeps it", text, 620, answers.ToArray());
        EndShown = true;
    }

    // ---- per frame ----

    public override void _Process(double delta)
    {
        // At the end there is still something to say about loading, and the page leaves room for it.
        _toast.Muted = SheetShown && !EndShown;
        UpdateGoals();
        _day.QueueRedraw();
        foreach (var card in _cards) card.Tick(delta);
    }

    private void UpdateGoals()
    {
        var all = _game.Story.Objectives.All;
        string advice = Advises ? _game.Advice().Text : "";
        string text = $"[font_size={Ui.Small}]{Strong(_game.Closing ? C.Bad : C.Accent, "NEXT")}[/font_size]\n";
        if (advice.Length > 0) text += advice;
        else text += $"[b]{all.FirstOrDefault(o => o.State != ObjectiveState.Done)?.Title ?? "Ride home: click the camel"}[/b]";
        text += $"\n[font_size={Ui.Small}]{Ui.Tint(C.Dim, $"{all.Count(o => o.State == ObjectiveState.Done)} of {all.Count()} goals done")}[/font_size]";
        if (text == _goalsText) return;
        _goals.Text = _goalsText = text;
        _goalsBox.ResetSize();
    }

    /// <summary>How long until dusk, or until the entrance is shut, and what the loot on the camel is worth.</summary>
    private sealed partial class DayBar : Control
    {
        public const float Wide = 480, Tall = 66;
        /// <summary>As in tomb.json, for how full the bar is.</summary>
        private const double Day = 12 * 60, Shutting = 75;
        public required TombGame Game;

        public override void _Draw()
        {
            bool closing = Game.Closing;
            double left = Math.Max(0, closing ? Game.UntilClosed : Game.UntilDusk);
            var color = closing || left < 60 ? C.Bad : left < 180 ? C.Warn : C.Accent;
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), C.Panel, closing ? color : C.Edge, closing ? 2 : 1);
            float x = 16 + Ui.Write(this, new Vector2(16, 33), closing ? "The entrance shuts in" : "Dusk in", Ui.Body, closing ? color : C.Dim);
            int whole = (int)Math.Ceiling(left);
            Ui.Write(this, new Vector2(x + 9, 34), closing ? $"{whole} s" : $"{whole / 60}:{whole % 60:00}", Ui.Large, color, bold: true);
            string worth = $"{Game.World.Entities.All.Where(e => TombGame.IsLoot(e) && Game.Aboard(e)).Sum(e => e.Get(TombKeys.Worth).AsNumber):0}";
            Ui.WriteRight(this, new Vector2(Size.X - 16, 34), worth, Ui.Large, C.Text, bold: true);
            Ui.WriteRight(this, new Vector2(Size.X - 25 - Ui.Bold.GetStringSize(worth, fontSize: Ui.Large).X, 33), closing ? "Loot" : "On the camel", Ui.Body, C.Dim);
            Ui.DrawBar(this, new Rect2(16, 46, Size.X - 32, 8), (float)(left / (closing ? Shutting : Day)), color);
        }
    }

    /// <summary>One of the two: wounds, weight, load, and what is carried.</summary>
    private sealed partial class Card : Control
    {
        public const float Wide = 320, Tall = 122;
        private const float Edge = 16, ItemsY = 88, ItemsTall = 24;
        public required TombHud Hud;
        public required Explorer Who;
        private bool _hover;
        private int _hearts;
        private double _hurt;

        public override void _Ready()
        {
            MouseEntered += () => _hover = true;
            MouseExited += () => _hover = false;
        }

        public void Tick(double delta)
        {
            _hurt = Who.Hearts < _hearts ? 1.2 : Math.Max(0, _hurt - delta);
            _hearts = Who.Hearts;
            QueueRedraw();
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click) return;
            if (!Who.Down && Items().FirstOrDefault(i => i.Box.HasPoint(click.Position)).Item is { } item) Hud.DropAsked?.Invoke(Who.Index, item);
            else Hud.Picked?.Invoke(Who.Index);
            AcceptEvent();
        }

        /// <summary>What is carried, the heaviest first, as far as there is room; the last place then says how many more.</summary>
        private IEnumerable<(Entity? Item, Rect2 Box, string Text)> Items()
        {
            const float more = 40;
            var entities = Hud._game.World.Entities;
            var carried = Hud._game.Carried(Who).OrderByDescending(entities.WeightOf).ToList();
            float x = Edge;
            for (int i = 0; i < carried.Count; i++)
            {
                string text = $"{Brief(carried[i])} {entities.WeightOf(carried[i]):0}";
                float wide = Ui.Regular.GetStringSize(text, fontSize: Ui.Small).X + 14;
                if (x + wide > Wide - Edge - (i < carried.Count - 1 ? more : 0))
                {
                    yield return (null, new Rect2(x, ItemsY, more - 4, ItemsTall), $"+{carried.Count - i}");
                    yield break;
                }
                yield return (carried[i], new Rect2(x, ItemsY, wide, ItemsTall), text);
                x += wide + 4;
            }
        }

        private static string Brief(Entity item) => item.Def.Name switch { TombDefs.Heart => "Heart", TombDefs.Sandbag => "sand", TombDefs.GoldBar => "gold", var name => name.Replace('_', ' ') };

        public override void _Draw()
        {
            var color = TombMain.PartyColors[Who.Index];
            bool selected = Hud.Selected(Who.Index) && !Who.Down;
            var back = selected ? C.Raised : _hover && !Who.Down ? C.Panel.Lightened(0.08f) : C.Panel;
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), back.Lerp(C.Bad with { A = 0.95f }, 0.6f * (float)Math.Min(1, _hurt)), selected ? color : C.Edge, selected ? 2 : 1);
            Ui.DrawNumber(this, new Vector2(29, 29), 13, $"{Who.Index + 1}", Who.Down ? C.Dim : color);
            Ui.Write(this, new Vector2(51, 36), Who.Name, Ui.Large, Who.Down ? C.Dim : C.Text, bold: true);
            if (Who.Down)
            {
                Ui.Write(this, new Vector2(Edge, 76), "Lost", Ui.Large, C.Bad, bold: true);
                return;
            }
            for (int i = 0; i < Explorer.MaxHearts; i++) DrawHeart(new Vector2(Wide - 24 - (Explorer.MaxHearts - 1 - i) * 22, 29), i < Who.Hearts ? C.Bad : new Color(1, 1, 1, 0.16f));
            string state = Who.Chokes ? "No air!" : Who.Running ? "Running" : "";
            Ui.Write(this, new Vector2(136, 35), state, Ui.Small, Who.Chokes ? C.Bad : C.Dim, bold: Who.Chokes);
            // What every plate feels, in the largest letters of all.
            string sum = Who.Load > 0 ? $"{Who.Profile.Body:0} + {Who.Load:0} =" : "Weighs";
            float x = Edge + Ui.Write(this, new Vector2(Edge, 65), sum, Ui.Body, C.Dim);
            Ui.Write(this, new Vector2(x + 7, 66), $"{Who.Weight:0} kg", Ui.Large, C.Accent, bold: true);
            Ui.WriteRight(this, new Vector2(Wide - Edge, 65), $"carries {Who.Load:0} of {Who.Profile.Carries:0}", Ui.Small, C.Dim);
            Ui.DrawBar(this, new Rect2(Edge, 75, Wide - 2 * Edge, 5), (float)Math.Min(1, Who.Load / Who.Profile.Carries), color);
            foreach (var (item, box, text) in Items())
            {
                Ui.DrawBox(this, box, item != null && TombGame.IsLoot(item) ? C.Accent.Darkened(0.68f) : C.Raised.Lightened(0.06f), item != null && TombGame.IsLoot(item) ? C.Accent with { A = 0.5f } : C.Edge);
                Ui.Write(this, box.Position + new Vector2(7, 17), text, Ui.Small, C.Text);
            }
        }

        private void DrawHeart(Vector2 at, Color color)
        {
            // One outline, so that a pale heart shows no seams.
            var points = new Vector2[28];
            for (int i = 0; i < points.Length; i++)
            {
                float t = i * Mathf.Tau / points.Length;
                points[i] = at + 0.55f * new Vector2(16 * Mathf.Pow(Mathf.Sin(t), 3), -(13 * Mathf.Cos(t) - 5 * Mathf.Cos(2 * t) - 2 * Mathf.Cos(3 * t) - Mathf.Cos(4 * t)));
            }
            DrawColoredPolygon(points, color);
        }
    }
}
