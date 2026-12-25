using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Heist;
using Sim;
using Sim.Ai;
using Sim.Scenarios;

/// <summary>
/// Everything written on the screen of the heist: goals, alarm, time, the three cards of the crew, what a click would do, what
/// just happened, and the sheets for the beginning, the help and the end. It reads the game and changes nothing.
/// </summary>
public partial class HeistHud : Control
{
    private static UiColours C => Ui.Colours;
    private static Color StageColor(int stage) => stage switch { 0 => C.Good, 1 => C.Accent, 2 => C.Warn, _ => C.Bad };
    private static readonly Color Moonlight = new(0.58f, 0.76f, 1f);

    private HeistGame _game = null!;
    private RichTextLabel _goals = null!, _hint = null!;
    private PanelContainer _goalsBox = null!, _hintBox = null!;
    private Toast _toast = null!;
    private Sheet _sheet = null!;
    private ActionBar _bar = null!;
    private AlarmBar _alarm = null!;
    private readonly List<CrewCard> _cards = new();
    private string _goalsText = "", _hintText = "";

    /// <summary>A card was clicked.</summary>
    public event Action<int>? Picked;
    /// <summary>What the buttons at the bottom right do; to be set before the hud goes on show.</summary>
    public IReadOnlyList<GameAction> Actions { get; set; } = Array.Empty<GameAction>();
    /// <summary>A sheet was put away by its button, and starting again was asked for by one.</summary>
    public event Action? Closed, Again, LoadAsked;
    /// <summary>Is somebody of the crew among those who get the orders?</summary>
    public Func<int, bool> Selected { get; set; } = _ => false;

    public static HeistHud Create(HeistGame game)
    {
        var hud = new HeistHud { _game = game, Name = "HeistHud", MouseFilter = MouseFilterEnum.Ignore };
        hud.SetAnchorsPreset(LayoutPreset.FullRect);
        return hud;
    }

    public override void _Ready()
    {
        (_goalsBox, _goals) = Ui.TextBox(350);
        _goalsBox.Position = new Vector2(Ui.Margin, Ui.Margin);
        AddChild(_goalsBox);

        _alarm = new AlarmBar { Game = _game, MouseFilter = MouseFilterEnum.Ignore };
        _alarm.SetAnchorsPreset(LayoutPreset.CenterTop);
        _alarm.Position = new Vector2(-270, Ui.Margin);
        _alarm.Size = new Vector2(540, 88);
        AddChild(_alarm);

        for (int i = 0; i < _game.Crew.Count; i++)
        {
            int index = i;
            var card = new CrewCard { Game = _game, Index = i, Hud = this, MouseDefaultCursorShape = CursorShape.PointingHand };
            card.SetAnchorsPreset(LayoutPreset.BottomLeft);
            card.Position = new Vector2(Ui.Margin, -Ui.Margin + Ui.Gap - (CrewCard.Tall + Ui.Gap) * (_game.Crew.Count - i));
            card.Size = new Vector2(CrewCard.Wide, CrewCard.Tall);
            card.Clicked += () => Picked?.Invoke(index);
            AddChild(card);
            _cards.Add(card);
        }

        AddChild(_bar = ActionBar.Create(Actions));
        AddChild(_toast = Toast.Create(118));
        _toast.Beside = new Control[] { _goalsBox };
        (_hintBox, _hint) = Ui.TextBox(0, 9);
        AddChild(_hintBox);
        AddChild(_sheet = Sheet.Create());
    }

    /// <summary>What the cards and the buttons leave free at the bottom.</summary>
    public (float Left, float Right) FreeBelow => (Ui.Margin + CrewCard.Wide + Ui.Gap, _bar.Position.X - Ui.Gap);

    /// <summary>A line about what happened, shown for a while.</summary>
    public void Say(string text) => _toast.Say(text);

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
    private static string Key(string keys) => Ui.Key(keys);

    public void ShowIntro()
    {
        _end = false;
        string crew = string.Join("\n", _game.Crew.Select(c => $"{Ui.Key((c.Index + 1).ToString())}  {Tint(HeistProps.CrewColors[c.Index], $"[b]{c.Name}[/b], {c.Profile.Role}.")} {c.Profile.Good}"));
        _sheet.Show("The Lantern Street Museum",
            "Half past two at night. Upstairs in the strongroom lies the [b]Comet Crown[/b]. The key to the strongroom is in the guards' desk "
            + "on the ground floor. Take the crown, bring everybody back to the van, and drive off before dawn.\n\n"
            + crew + "\n\n"
            + $"{Tint(C.Accent, "[b]Start here:[/b]")} the side door next to the van is locked. Choose Odile and click the door.\n"
            + $"{Tint(C.Accent, "[b]Stay in the dark.[/b]")} The coloured floor is what a guard sees. In the dark they see you only from two steps away.\n"
            + $"{Tint(C.Accent, "[b]If you are seen,[/b]")} the game goes on turn by turn until you are out of sight again.",
            820, ("Begin", "play", () => Closed?.Invoke()));
    }

    public void ShowHelp()
    {
        _end = false;
        string Row(string key, string what) => $"[cell]{Key(key)}    [/cell][cell]{what}      [/cell]";
        _sheet.Show("Help",
            $"[b]Click[/b] to walk, or to do what the words beside the mouse say. [b]Right click[/b] for everything that can be done there.\n\n"
            + "[table=4]"
            + Row("1 2 3", "choose one of the crew") + Row("4", "all three")
            + Row("C", "sneak: slow, nearly silent") + Row("T", "throw a coin; Esc puts it away")
            + Row("Tab", "look at the other floor") + Row("Space", "back to whoever is chosen")
            + Row("V", "what guards see") + Row("G", "mark all that can be used")
            + Row("O", "all goals, or the next one") + Row("B", "walls up or down")
            + Row("Enter", "end this turn") + Row("Shift+Enter", "end the crew's turns")
            + Row("W A S D", "move the view") + Row("Wheel", "nearer or farther")
            + Row("Q E", "turn the view") + Row("Z X", "tilt the view")
            + Row("F5", "save") + Row("F9", "load")
            + "[/table]\n\n"
            + $"{Tint(C.Accent, "[b]Doors[/b]")} stay open behind you: shut them, guards look. Odile picks locks quietly, Bram breaks them loudly, a key simply opens them.\n"
            + $"{Tint(C.Accent, "[b]Noise[/b]")} brings guards. A thrown coin sends them where you want them.\n"
            + $"{Tint(C.Accent, "[b]The crown's case[/b]")} is wired to a bell. Without power it stays silent.\n"
            + $"{Tint(C.Accent, "[b]The van[/b]")} takes loot from whoever gets there. With the crown in it, click it to drive off.\n\n"
            + Tint(C.Dim, $"Evening {_game.Seed}: the guards begin their rounds elsewhere every time."),
            860, ("Go on", "play", () => Closed?.Invoke()));
    }

    /// <param name="canLoad">Is there a save to go back to?</param>
    public void ShowEnd(HeistResult r, bool canLoad)
    {
        _end = true;
        string List(IReadOnlyList<string> names) => names.Count == 0 ? "nobody" : string.Join(", ", names);
        string text = $"[center]{r.Reason}[/center]\n\n";
        text += $"In the van: {(r.Loot.Count == 0 ? "nothing" : Tint(C.Accent, string.Join(", ", r.Loot)))}\nGot away: {Tint(C.Good, List(r.Escaped))}\n";
        if (r.Caught.Count > 0) text += $"{(r.Won ? "Left behind" : "Caught")}: {Tint(C.Bad, List(r.Caught))}\n";
        text += $"Time: {r.Seconds / 60}:{r.Seconds % 60:00}\n\n[table=2]";
        foreach (var (what, points) in r.Lines) text += $"[cell][right]{Tint(points < 0 ? C.Bad : C.Good, $"{points:+0;-0}")}    [/right][/cell][cell]{what}[/cell]";
        text += $"[/table]\n\n[center][font_size=28][b]{Tint(C.Accent, $"{r.Score} points: {r.Rank}")}[/b][/font_size][/center]";
        var answers = new List<(string, string, Action)> { ("Play again", "rotate-ccw", () => Again?.Invoke()) };
        if (canLoad) answers.Add(("Load the last save", "folder-open", () => LoadAsked?.Invoke()));
        _sheet.Show(r.Won ? "You got away with it" : "The night is over", text, 620, answers.ToArray());
    }

    // ---- per frame ----

    public override void _Process(double delta)
    {
        _toast.Muted = SheetShown;
        UpdateGoals();
        _alarm.QueueRedraw();
        foreach (var card in _cards) card.QueueRedraw();
    }

    /// <summary>All goals on show, not only the next; pointing at them does the same for as long.</summary>
    public bool GoalsOpen { get; set; }
    /// <summary>Where the mouse is.</summary>
    public Func<Vector2> Mouse { get; set; } = () => Vector2.Zero;

    private void UpdateGoals()
    {
        string text = "";
        var all = _game.Story.Objectives.All;
        int extra = all.Count(o => !o.Required), got = all.Count(o => !o.Required && o.State == ObjectiveState.Done);
        if (!GoalsOpen && !_goalsBox.GetGlobalRect().HasPoint(Mouse()))
        {
            var goal = all.FirstOrDefault(o => o.Required && o.State != ObjectiveState.Done);
            text = $"[font_size={Ui.Small}]{Tint(C.Accent, "[b]NEXT[/b]")}[/font_size]\n[b]{goal?.Title ?? "Drive off: click the van"}[/b]\n"
                + $"[font_size={Ui.Small}]{Tint(C.Dim, $"{all.Count(o => o.Required && o.State == ObjectiveState.Done)} of {all.Count(o => o.Required)} done, extras {got} of {extra}")}[/font_size]";
            ShowGoals(text);
            return;
        }
        bool extras = false, next = false;
        text = $"[font_size={Ui.Small}]{Tint(C.Accent, "[b]TONIGHT[/b]")}[/font_size]\n";
        foreach (var o in all)
        {
            if (!o.Required && !extras)
            {
                extras = true;
                text += $"[font_size={Ui.Small}]{Tint(C.Accent, "[b]WORTH TAKING ALONG[/b]")}[/font_size]\n";
            }
            bool done = o.State == ObjectiveState.Done;
            // The first goal still open is the one to think about.
            bool now = o.Required && !done && !next;
            next |= now;
            string line = o.Title;
            if (!o.Required && !done && _game.Story.FindEntity(o.Name) is { } thing && _game.World.Entities.CarrierOf(thing) is >= 0 and var id && id < _game.Crew.Count) line += $" - {_game.Crew[id].Name} has it";
            text += (done ? Tint(C.Good, "✓ " + line) : now ? $"[b]{line}[/b]" : Tint(C.Dim, line)) + "\n";
        }
        ShowGoals(text);
    }

    private void ShowGoals(string text)
    {
        if (text == _goalsText) return;
        _goalsText = text;
        _goals.Text = text.TrimEnd('\n');
        _goalsBox.ResetSize();
    }

    /// <summary>How far the alarm has risen, its stages, and the time that is left.</summary>
    private partial class AlarmBar : Control
    {
        public required HeistGame Game;

        public override void _Draw()
        {
            int stage = Math.Min(Game.Stage, 3);
            var color = StageColor(stage);
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), C.Panel, stage == 0 ? C.Edge : color, stage == 0 ? 1 : 2);
            float x = 16 + Ui.Write(this, new Vector2(16, 31), "Alarm", Ui.Body, C.Dim);
            Ui.Write(this, new Vector2(x + 9, 32), HeistGame.StageNames[stage], Ui.Large, color, bold: true);
            int left = (int)Math.Max(0, Game.SecondsLeft);
            bool hurry = left < 60 || Game.PoliceComing;
            string time = $"{left / 60}:{left % 60:00}";
            Ui.WriteRight(this, new Vector2(Size.X - 16, 32), time, Ui.Large, hurry ? C.Bad : C.Text, bold: true);
            Ui.WriteRight(this, new Vector2(Size.X - 25 - Ui.Bold.GetStringSize(time, fontSize: Ui.Large).X, 31), Game.PoliceFirst ? "Police in" : "Dawn in", Ui.Body, hurry ? C.Bad : C.Dim);

            const float x0 = 16, y = 46, h = 12;
            float w = Size.X - 2 * x0;
            Ui.DrawBar(this, new Rect2(x0, y, w, h), (float)Game.Alarm / 100, color);
            for (int i = 0; i < HeistGame.StageAt.Length; i++)
            {
                float at = x0 + w * HeistGame.StageAt[i] / 100f;
                var ink = i < stage ? StageColor(i + 1) : C.Dim;
                DrawRect(new Rect2(at - 1, y - 3, 2, h + 6), ink);
                string name = HeistGame.StageNames[i + 1];
                float wide = Ui.Regular.GetStringSize(name, fontSize: Ui.Small).X;
                Ui.Write(this, new Vector2(Math.Min(at - wide / 2, x0 + w - wide), 78), name, Ui.Small, ink);
            }
        }
    }

    /// <summary>One of the crew: who, in the dark or seen, what is carried.</summary>
    private partial class CrewCard : Control
    {
        public const float Wide = 250, Tall = 112;
        public required HeistGame Game;
        public required HeistHud Hud;
        public required int Index;
        public event Action? Clicked;
        private bool _hover;

        public override void _Ready()
        {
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
            var who = Game.Crew[Index];
            var color = HeistProps.CrewColors[Index];
            bool selected = Hud.Selected(Index) && !who.Caught;
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), selected ? C.Raised : _hover && !who.Caught ? C.Panel.Lightened(0.08f) : C.Panel, selected ? color : C.Edge, selected ? 2 : 1);
            var ink = who.Caught ? C.Dim : C.Text;
            Ui.DrawNumber(this, new Vector2(26, 28), 13, $"{Index + 1}", who.Caught ? C.Dim : color);
            float x = 48 + Ui.Write(this, new Vector2(48, 34), who.Name, Ui.Large, ink, bold: true);
            Ui.Write(this, new Vector2(x + 14, 33), who.Profile.Role, Ui.Small, C.Dim);
            if (who.Caught)
            {
                Ui.Write(this, new Vector2(16, 76), "Caught", Ui.Large, C.Bad, bold: true);
                return;
            }

            double noticed = Game.Noticed(who);
            var (word, tone) = noticed >= 1 ? ("They are after you!", C.Bad) : noticed > 0.05 ? ("Being noticed", C.Warn)
                : Game.Hidden(who) ? ("Hidden in the dark", Moonlight) : ("In the light", C.Accent);
            Ui.Write(this, new Vector2(16, 59), word, Ui.Body, tone);
            Ui.DrawBar(this, new Rect2(16, 67, Size.X - 32, 5), (float)noticed, tone);

            string doing = who.Agent.InteractVerb switch
            {
                _ when Game.IsPicking(who) => "Picking the lock",
                HeistVerbs.Wire when !who.Agent.Moving => "At the fuses",
                _ => who.Sneaking ? "Sneaking" : who.Agent.Moving ? "Walking" : "Waiting",
            };
            var things = Game.World.Entities.HeldBy(who.Agent).Where(e => e.Def.Name != HeistDefs.Coin).OrderByDescending(HeistGame.IsLoot).Select(e => HeistGame.IsLoot(e) ? HeistGame.Label(e) : e.Def.Name.Replace('_', ' ')).ToList();
            float wide = Ui.Write(this, new Vector2(16, 97), doing, Ui.Small, ink);
            string also = things.Count > 0 ? string.Join(", ", things) : Game.SlipsLeft(who) switch { 0 => "Next time they are caught", 1 => "Can slip free once", _ => "Can slip free twice" };
            Ui.Write(this, new Vector2(28 + wide, 97), also, Ui.Small, things.Count == 0 ? C.Dim : C.Accent, Size.X - wide - 40);
        }
    }
}
