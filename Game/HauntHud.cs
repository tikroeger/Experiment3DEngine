using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using NoticeToQuit;
using Sim;
using Sim.Scenarios;

/// <summary>
/// Everything written on the screen of "Notice to Quit": what to do next, the hour, the cards of the three with their fear,
/// what somebody says, what a click would do, and the sheets. It reads the game and changes nothing.
/// </summary>
public partial class HauntHud : Control
{
    private static UiColours C => Ui.Colours;

    private HauntGame _game = null!;
    private RichTextLabel _goals = null!, _hint = null!;
    private PanelContainer _goalsBox = null!, _hintBox = null!;
    private Toast _toast = null!;
    private Sheet _sheet = null!;
    private ActionBar _bar = null!;
    private Hour _hour = null!;
    private readonly List<Card> _cards = new();
    private string _goalsText = "", _hintText = "";

    /// <summary>A card was clicked.</summary>
    public event Action<int>? Picked;
    /// <summary>What the buttons at the bottom right do; to be set before the hud goes on show.</summary>
    public IReadOnlyList<GameAction> Actions { get; set; } = Array.Empty<GameAction>();
    /// <summary>Asked for by a button at the end: another night, or the last save.</summary>
    public event Action? Again, LoadAsked;
    public Func<int, bool> Selected { get; set; } = _ => false;
    /// <summary>Does the game stand still behind a sheet or the menu? What is said then waits too.</summary>
    public Func<bool> Waits { get; set; } = () => false;

    public static HauntHud Create(HauntGame game)
    {
        var hud = new HauntHud { _game = game, Name = "HauntHud", MouseFilter = MouseFilterEnum.Ignore };
        hud.SetAnchorsPreset(LayoutPreset.FullRect);
        return hud;
    }

    public override void _Ready()
    {
        (_goalsBox, _goals) = Ui.TextBox(350);
        _goalsBox.Position = new Vector2(Ui.Margin, Ui.Margin);
        AddChild(_goalsBox);

        _hour = new Hour { Game = _game, MouseFilter = MouseFilterEnum.Ignore };
        _hour.SetAnchorsPreset(LayoutPreset.CenterTop);
        _hour.Position = new Vector2(-Hour.Wide / 2, Ui.Margin);
        _hour.Size = new Vector2(Hour.Wide, Hour.Tall);
        AddChild(_hour);

        for (int i = 0; i < 3; i++)
        {
            int index = i;
            var card = new Card { Game = _game, Index = i, Hud = this, MouseDefaultCursorShape = CursorShape.PointingHand };
            card.SetAnchorsPreset(LayoutPreset.BottomLeft);
            card.Position = new Vector2(Ui.Margin, -Ui.Margin + Ui.Gap - (Card.Tall + Ui.Gap) * (3 - i));
            card.Size = new Vector2(Card.Wide, Card.Tall);
            card.Clicked += () => Picked?.Invoke(index);
            AddChild(card);
            _cards.Add(card);
        }

        AddChild(_bar = ActionBar.Create(Actions));
        (_hintBox, _hint) = Ui.TextBox(0, 9);
        AddChild(_hintBox);
        AddChild(_sheet = Sheet.Create());
        // Above the sheet, so that a load that fails at the end of the night can still say so.
        AddChild(_toast = Toast.Create(Ui.Margin + Hour.Tall + Ui.Gap));
        _toast.Beside = new Control[] { _goalsBox };
    }

    /// <summary>What the cards and the buttons leave free at the bottom.</summary>
    public (float Left, float Right) FreeBelow => (Ui.Margin + Card.Wide + Ui.Gap, _bar.Position.X - Ui.Gap);

    /// <summary>The panels on show, by name: nothing in the world is to be written under them, nor one of them over another.</summary>
    public IEnumerable<(string Name, Rect2 At)> Panels
    {
        get
        {
            if (_goalsBox.Visible) yield return ("goal", _goalsBox.GetGlobalRect());
            yield return ("hour", _hour.GetGlobalRect());
            if (_toast.Visible) yield return ("message", _toast.GetGlobalRect());
            foreach (var card in _cards) yield return ($"card {card.Index + 1}", card.GetGlobalRect());
            yield return ("buttons", _bar.GetGlobalRect());
        }
    }

    // ---- what is said ----

    private readonly Queue<(int Who, string Text)> _waiting = new();
    private double _messageLeft, _shownFor;
    private int _length;
    private string _message = "";
    private bool _waited;

    /// <summary>
    /// A line, shown for a while: what somebody says, or what the game has to say. Words of the three wait until those before
    /// them could be read; the game's own come at once.
    /// </summary>
    public void Say(Agent? who, string text)
    {
        if (who != null && _messageLeft > 0 && _shownFor < ReadingTime) _waiting.Enqueue((HauntProps.IndexOf(_game, who), text));
        else Show(who, text);
    }

    /// <summary>The words shown now, "" for none.</summary>
    public string Saying => _messageLeft > 0 ? _message : "";

    private double ReadingTime => 1 + _length * 0.04;

    /// <summary>Nobody says anything more.</summary>
    public void Hush()
    {
        _waiting.Clear();
        _messageLeft = 0;
    }

    private void Show(Agent? who, string text)
    {
        (_shownFor, _length) = (0, text.Length);
        _message = who == null ? text : $"[b]{Called(HauntProps.IndexOf(_game, who))}[/b]   {text}";
        _messageLeft = 4 + text.Length * 0.05;
        _toast.Say(_message);
    }

    private void UpdateMessage(double delta)
    {
        bool waits = Waits() && !_game.Over;
        if (!waits)
        {
            // The toast runs on behind a sheet, so what was not read yet is said again.
            if (_waited && _messageLeft > 0) _toast.Say(_message);
            _messageLeft -= delta;
            _shownFor += delta;
            if (_waiting.Count > 0 && (_messageLeft <= 0 || _shownFor >= ReadingTime) && _waiting.Dequeue() is var (speaker, words)) Show(_game.Visitors[speaker], words);
        }
        _waited = waits;
        _toast.Muted = waits || _messageLeft <= 0;
    }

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
        _hintBox.Position = at;
    }

    // ---- sheets ----

    public bool SheetShown => _sheet.Visible;
    /// <summary>The page that tells how it ended is up, and not the help over it.</summary>
    public bool EndShown => SheetShown && _end;
    private bool _end;
    public void CloseSheet() => _sheet.Close();

    private static string Tint(Color color, string text) => Ui.Tint(color, text);
    private static string Lead(string text) => Tint(C.Accent, $"[b]{text}[/b]");
    private string Called(int i) => Tint(HauntProps.Colors[i], _game.Visitors[i].Name);

    public void ShowIntro()
    {
        _end = false;
        string Who(int i, string what) => $"{Ui.Key((i + 1).ToString())}  [b]{Called(i)}[/b] {what}\n";
        _sheet.Show("Notice to Quit",
            "Averil Tonks is dead. Her house has to be empty by six in the morning, when the van comes. There are three of you.\n\n"
            + Who(0, "is her niece.") + Who(1, "lived next door for thirty years.") + Who(2, "is from the council and has the list.") + "\n"
            + $"{Lead("Start here:")} click the kitchen table to pack the china, then carry the crate to the front door.\n"
            + $"{Lead("Mind their fear.")} It grows in the dark and when somebody is alone. The fire in the parlour calms them.",
            760, ("Begin", "play", CloseSheet));
    }

    public void ShowHelp()
    {
        _end = false;
        string Row(string key, string what) => $"[cell]{Ui.Key(key)}    [/cell][cell]{what}      [/cell]";
        _sheet.Show("Help",
            "[b]Click[/b] to walk, or to do what the words beside the mouse say. [b]Right click[/b] for everything that can be done there.\n\n"
            + "[table=4]"
            + Row("1 2 3", "choose one of the three") + Row("4", "all three")
            + Row("G", "put down what is in the hand") + Row("N", "notebook, with a hint")
            + Row("T", "turn by turn, or real time") + Row("Enter", "end this turn")
            + Row("Space", "back to whoever is chosen") + Row("B", "walls up or down")
            + Row("W A S D", "move the view") + Row("Q E", "turn the view")
            + Row("Wheel", "nearer or farther") + Row("P", "pause")
            + Row("F5", "save") + Row("F9", "load")
            + "[/table]\n\n"
            + $"{Lead("Hands.")} Each has one hand free, for a lamp or something else. Small things go into a pocket.\n"
            + $"{Lead("Fear.")} The card says why it rises or falls. Darkness and being alone raise it. Company helps, the fire in the parlour helps most.\n"
            + $"{Lead("Shaken")} people work slowly. Whoever {Lead("panics")} runs to the fire and takes no orders. If all three panic at once, the night is over.",
            860, ("Go on", "play", CloseSheet));
    }

    public void ShowPaper(string name)
    {
        if (Papers.All.TryGetValue(name, out var paper)) _sheet.Show(paper.Title, paper.Text, 760, ("Go on", "play", CloseSheet));
    }

    public void ShowNotebook()
    {
        var known = _game.Known.ToList();
        string text = $"{Lead("What to try next:")} {_game.Advice.Words}\n\n";
        if (known.Count == 0) text += Tint(C.Dim, "Nothing written down yet. Three people, one house, a list.");
        else
        {
            text += $"His name: {Lead(_game.HisName)}\n\n";
            // Of all but the rent book only the line that matters, or the page would grow higher than the picture.
            text += string.Join("\n", known.Select(k => k == "rent_book" ? $"{Lead(Papers.All[k].Title)}\n{Papers.All[k].Text.Replace("\n\n", "\n")}\n" : $"{Lead(Papers.All[k].Title + ":")} {Papers.All[k].Text.Split("\n\n")[^1]}"));
        }
        _sheet.Show("Notebook", text, 860, ("Go on", "play", CloseSheet));
    }

    /// <param name="canLoad">Is there a save to go back to?</param>
    public void ShowEnd(bool canLoad)
    {
        _end = true;
        var end = Papers.Endings.GetValueOrDefault(_game.Ending) ?? new(_game.Ending, "");
        string after = Math.Max(1, (int)Math.Round(_game.Seconds / 60)) switch { 1 => "one minute", var m => $"{m} minutes" };
        var answers = new List<(string, string, Action)> { ("Another night", "rotate-ccw", () => Again?.Invoke()) };
        if (canLoad) answers.Add(("Load the last save", "folder-open", () => LoadAsked?.Invoke()));
        _sheet.Show(end.Title, end.Text + $"\n\n[center]{Tint(C.Dim, $"{_game.Story.Clock.TimeText}, after {after}")}[/center]", 760, answers.ToArray());
    }

    // ---- what to do next ----

    /// <summary>The room the next goal is about, by the name of its zone; "" if it is about none.</summary>
    public string GoalRoom { get; private set; } = "";

    /// <summary>A goal in a few words, how to go about it as far as the game knows, and the room it is in.</summary>
    private (string Head, string How, string Room) Words(Objective goal)
    {
        var state = _game.Story.State;
        bool doorThere = _game.Sim.Rooms.Current("passage") == "let" && state.Flag("door_known");
        const string comeBack = "It comes only while nobody looks: everybody out of the back passage, and then come back.";
        switch (goal.Name)
        {
            case "kitchen":
                bool table = state.Flag("table_cleared"), dresser = _game.Find(HauntDefs.Dresser)!.Get(HauntKeys.Empty).AsBool;
                bool crate = (table ? 1 : 0) + (dresser ? 1 : 0) > goal.Progress;
                return ("Clear the kitchen", crate ? "Carry the crate to the things for the van, by the front door." : !table ? "Pack the china from the kitchen table." : "Pack what is in the dresser.", crate ? "hall" : "kitchen");
            case "look":
                return ("One last look round the kitchen", "Everybody out of it for a moment first.", "kitchen");
            case "book":
                return ("Find Averil's accounts", "The table is laid for four. Who is the fourth? Her desk is in the study, at the end of the back passage.", "study");
            case "name":
                var places = new[] { ("coat_found", "his coat"), ("page_read", "his music"), ("card_read", "his card at the table") }.Where(p => !state.Flag(p.Item1)).Select(p => p.Item2);
                return ($"Learn his whole name: {_game.HisName}", $"Still to be found: {string.Join(", ", places)}.", "");
            case "key":
                return state.Flag("key_left") ? ("Take his key", "He put it down where he stood.", "") : ("Get his key", "He has it on him, and only a mirror shows him.", "");
            case "room":
                return doorThere ? ("Go in at the fourth door", "It is there now, in the back passage." + (state.Flag("expected") ? " Whoever has his key should go." : ""), "passage") : ("Find the fourth door in the back passage", comeBack, "passage");
            case "settle":
                return ("Call him by his name and give back his key", doorThere ? "Lay it on the table in his room, behind the fourth door in the back passage." : "The fourth door in the back passage is gone. " + comeBack, "passage");
            default:
                return (goal.Title, "", "");
        }
    }

    private void UpdateGoals()
    {
        _goalsBox.Visible = !_game.Over;
        if (_game.Over) return;
        var open = _game.Story.Objectives.All.Where(o => o.State == ObjectiveState.Active).ToList();
        string Little(string words) => $"[font_size={Ui.Small}]{words}[/font_size]";
        var (head, how, room) = open.Count > 0 ? Words(open[0]) : (_game.Advice.Words, "", "");
        GoalRoom = room;
        string text = $"{Little(Lead("NEXT"))}\n[b]{head}[/b]";
        if (how.Length > 0) text += $"\n{how}";
        if (open.Count > 0 && open[0].Target > 1) text += "\n" + Little(Tint(C.Dim, $"{open[0].Progress} of {open[0].Target} done"));
        if (open.Count > 1) text += "\n" + Little(Lead("ALSO") + string.Concat(open.Skip(1).Select(o => "\n" + Tint(C.Dim, Words(o).Head))));
        if (text == _goalsText) return;
        _goals.Text = _goalsText = text;
        _goalsBox.ResetSize();
    }

    // ---- per frame ----

    public override void _Process(double delta)
    {
        UpdateMessage(delta);
        UpdateGoals();
        _hour.QueueRedraw();
        foreach (var card in _cards) card.QueueRedraw();
    }

    /// <summary>What time it is, and until when there is time.</summary>
    private partial class Hour : Control
    {
        public const float Wide = 252, Tall = 48;
        public required HauntGame Game;

        public override void _Draw()
        {
            var clock = Game.Story.Clock;
            bool late = clock.Hour == 5; // from here on somebody has said so as well
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), C.Panel, late ? C.Warn : C.Edge, late ? 2 : 1);
            Ui.Write(this, new Vector2(16, 32), clock.TimeText, Ui.Large, late ? C.Warn : C.Text, bold: true);
            Ui.WriteRight(this, new Vector2(Size.X - 16, 30), "The van comes at six", Ui.Small, C.Dim);
        }
    }

    /// <summary>One of the three: who, how frightened and why, what is in the hand and the pockets.</summary>
    private partial class Card : Control
    {
        public const float Wide = 250, Tall = 128;
        public required HauntGame Game;
        public required HauntHud Hud;
        public required int Index;
        public event Action? Clicked;

        private (string Words, bool Worse) _mood = ("", false);
        private double _moodAge = 1;
        private bool _hover;

        public override void _Ready()
        {
            MouseEntered += () => _hover = true;
            MouseExited += () => _hover = false;
        }

        public override void _Process(double delta)
        {
            // Not every frame: it takes a look at everything in the house.
            if ((_moodAge += delta) < 0.25) return;
            (_moodAge, _mood) = (0, Game.Mood(Game.Visitors[Index]));
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
            Clicked?.Invoke();
            AcceptEvent();
        }

        public override void _Draw()
        {
            const float left = 16;
            var who = Game.Visitors[Index];
            var color = HauntProps.Colors[Index];
            bool selected = Hud.Selected(Index), panicked = Game.IsPanicked(who), shaken = Game.IsShaken(who);
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), selected ? C.Raised : _hover ? C.Panel.Lightened(0.08f) : C.Panel, selected ? color : C.Edge, selected ? 2 : 1);
            Ui.DrawNumber(this, new Vector2(left + 11, 25), 13, $"{Index + 1}", color);
            Ui.Write(this, new Vector2(48, 32), who.Name, Ui.Large, C.Text, bold: true);
            string doing = who.Working ? "busy" : who.Moving ? "walking" : "";
            if (doing.Length > 0) Ui.WriteRight(this, new Vector2(Size.X - left, 31), doing, Ui.Small, C.Dim);

            float fear = (float)Math.Clamp(Game.Fear(who) / 100, 0, 1);
            var (word, tone) = panicked ? ("panicked", C.Bad) : shaken ? ("shaken", C.Warn) : fear > 0.25f ? ("uneasy", C.Text) : ("calm", C.Good);
            Ui.Write(this, new Vector2(left, 57), "Fear", Ui.Small, C.Dim);
            Ui.DrawBar(this, new Rect2(left + 40, 48, 104, 8), fear, tone);
            Ui.WriteRight(this, new Vector2(Size.X - left, 57), word, Ui.Small, tone);

            // Why, or what helps, with an arrow for which way it goes; what calms is of no interest to the calm.
            if (_mood.Words.Length > 0 && (_mood.Worse || fear > 0))
            {
                var ink = _mood.Worse ? C.Warn : C.Good;
                float up = _mood.Worse ? 1 : -1;
                var middle = new Vector2(left + 5, 72);
                DrawColoredPolygon(new[] { middle + new Vector2(0, -5 * up), middle + new Vector2(5, 4 * up), middle + new Vector2(-5, 4 * up) }, ink);
                Ui.Write(this, new Vector2(left + 16, 77), _mood.Words, Ui.Small, ink, Size.X - 2 * left - 16);
            }

            var hand = Game.InHand(who);
            Ui.Write(this, new Vector2(left, 98), hand != null ? "Holds " + HauntGame.Label(hand) : "One hand free", Ui.Small, hand != null ? C.Text : C.Dim, Size.X - 2 * left);
            string pockets = string.Join(", ", Game.World.Entities.HeldBy(who).Where(h => !HauntDefs.NeedsHand(h)).Select(HauntGame.Label));
            Ui.Write(this, new Vector2(left, 117), pockets.Length > 0 ? pockets : Game.RoomAt(who.Cell), Ui.Small, pockets.Length > 0 ? C.Accent : C.Dim, Size.X - 2 * left);
        }
    }
}
