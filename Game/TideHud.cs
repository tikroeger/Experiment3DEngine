using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using Tide;

/// <summary>
/// Everything written on the screen of Low Water: the next goal, the sea, the house with the water in it, the three cards of the
/// party, the buttons, what a click would do, what just happened, tests of skill, and the sheets for the beginning, the help and
/// the end. It reads the game and changes nothing. The drawn parts are in TideHud.Parts.cs.
/// </summary>
public partial class TideHud : Control
{
    private static UiColours C => Ui.Colours;
    /// <summary>The water of this game, wherever it is drawn or spoken of; and what stands in the dark.</summary>
    public static readonly Color Sea = new(0.36f, 0.72f, 0.92f), Moonlight = new(0.62f, 0.78f, 1f);

    private TideGame _game = null!;
    private RichTextLabel _goals = null!, _hint = null!;
    private PanelContainer _goalsBox = null!, _hintBox = null!;
    private Toast _toast = null!;
    private Sheet _sheet = null!;
    private ActionBar _bar = null!;
    private SeaBar _sea = null!;
    private HouseGauge _house = null!;
    private DrawCard _draw = null!;
    private readonly List<MemberCard> _cards = new();
    private readonly Queue<string> _waiting = new();
    private ulong _holdUntil;
    private int _toastSettles;
    private string _goalsText = "", _hintText = "";
    private double _refreshIn;

    /// <summary>Every line that is said, for the log of a script.</summary>
    public event Action<string>? Heard;
    /// <summary>A card was clicked, or clicked with the right button; a floor of the small house was clicked.</summary>
    public event Action<int>? Picked, Asked, FloorAsked;
    /// <summary>What the buttons at the bottom right do; to be set before the hud goes on show.</summary>
    public IReadOnlyList<GameAction> Actions { get; set; } = Array.Empty<GameAction>();
    /// <summary>A sheet was put away by its button; another evening, or the last save, was asked for by one.</summary>
    public event Action? Closed, Again, LoadAsked;
    /// <summary>Is somebody among those who get the orders?</summary>
    public Func<int, bool> Selected { get; set; } = _ => false;
    /// <summary>Does the player know where somebody is? For the small house.</summary>
    public Func<Agent, bool> Knows { get; set; } = _ => true;
    /// <summary>The floor on show.</summary>
    public Func<int> ShownFloor { get; set; } = () => 1;
    /// <summary>Does something to read or choose cover the game?</summary>
    public Func<bool> Covered { get; set; } = () => false;

    public static TideHud Create(TideGame game)
    {
        var hud = new TideHud { _game = game, Name = "TideHud", MouseFilter = MouseFilterEnum.Ignore };
        hud.SetAnchorsPreset(LayoutPreset.FullRect);
        return hud;
    }

    public override void _Ready()
    {
        // A click on the goals is not meant for the floor behind them; the script "screen" checks it.
        (_goalsBox, _goals) = Ui.TextBox(350);
        _goalsBox.MouseFilter = MouseFilterEnum.Stop;
        _goalsBox.Position = new Vector2(Ui.Margin, Ui.Margin);
        AddChild(_goalsBox);

        _sea = new SeaBar { Game = _game, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_sea);
        PlaceSea();
        Resized += PlaceSea;

        _house = new HouseGauge { Game = _game, Hud = this, MouseDefaultCursorShape = CursorShape.PointingHand };
        _house.SetAnchorsPreset(LayoutPreset.TopRight);
        _house.Position = new Vector2(-HouseGauge.Wide - Ui.Margin, Ui.Margin);
        _house.Size = new Vector2(HouseGauge.Wide, HouseGauge.Tall);
        _house.Clicked += floor => FloorAsked?.Invoke(floor);
        AddChild(_house);

        for (int i = 0; i < _game.Party.Count; i++)
        {
            int index = i;
            var card = new MemberCard { Game = _game, Index = i, Hud = this, MouseDefaultCursorShape = CursorShape.PointingHand };
            card.SetAnchorsPreset(LayoutPreset.BottomLeft);
            card.Position = new Vector2(Ui.Margin, -Ui.Margin + Ui.Gap - (MemberCard.Tall + Ui.Gap) * (_game.Party.Count - i));
            card.Size = new Vector2(MemberCard.Wide, MemberCard.Tall);
            card.Clicked += right => (right ? Asked : Picked)?.Invoke(index);
            AddChild(card);
            _cards.Add(card);
        }

        _draw = new DrawCard { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        _draw.SetAnchorsPreset(LayoutPreset.CenterBottom);
        _draw.Size = new Vector2(DrawCard.Wide, DrawCard.Tall);
        _draw.Position = new Vector2(-DrawCard.Wide / 2, -DrawCard.Tall - 144); // above the order of turns
        AddChild(_draw);

        AddChild(_bar = ActionBar.Create(Actions));
        AddChild(_toast = Toast.Create(ToastTop));
        (_hintBox, _hint) = Ui.TextBox(0, 9);
        _hintBox.Visible = false;
        AddChild(_hintBox);
        AddChild(_sheet = Sheet.Create());
    }

    /// <summary>In the middle, but never under its neighbours: with large words there is less room between them.</summary>
    private void PlaceSea()
    {
        const float goals = 350 + 2 * 12;
        float from = Ui.Margin + goals + Ui.Gap, to = Size.X - Ui.Margin - HouseGauge.Wide - Ui.Gap;
        float wide = Mathf.Min(SeaBar.Wide, to - from);
        _sea.Size = new Vector2(wide, SeaBar.Tall);
        _sea.Position = new Vector2(Mathf.Clamp((Size.X - wide) / 2, from, to - wide), Ui.Margin);
    }

    private const float ToastTop = Ui.Margin + SeaBar.Tall + Ui.Gap;

    /// <summary>What the cards and the buttons leave free at the bottom.</summary>
    public (float Left, float Right) FreeBelow => (Ui.Margin + MemberCard.Wide + Ui.Gap, _bar.Position.X - Ui.Gap);

    // ---- what is said ----

    /// <summary>An answer to what the player has just done: at once.</summary>
    public void Say(string text)
    {
        Heard?.Invoke(text);
        Put(text);
    }

    /// <summary>
    /// Something that happened in the house. A warning about the sea must not be wiped away by the next small find, so each line
    /// stands for a moment before another takes its place; two that come together are shown together.
    /// </summary>
    public void Tell(string text)
    {
        Heard?.Invoke(text);
        _waiting.Enqueue(text);
        if (_waiting.Count > 4) _waiting.Dequeue();
    }

    private void Put(string text)
    {
        _toast.Say(text);
        _toastSettles = 3;
        _holdUntil = Time.GetTicksMsec() + (ulong)Math.Min(5000, 1200 + 25 * text.Length);
    }

    private void TellNext()
    {
        if (_waiting.Count == 0 || Covered() || Time.GetTicksMsec() < _holdUntil) return;
        Put(_waiting.Dequeue());
        if (_waiting.TryDequeue(out string? also)) Put(also);
    }

    /// <summary>Something the player has to see at once, also while a sheet covers the messages: then it stands at the foot of the sheet.</summary>
    public void Notice(string text)
    {
        if (!SheetShown)
        {
            Say(text);
            return;
        }
        Heard?.Invoke(text);
        _show(text);
    }

    /// <summary>Another game is on show: what was said in the one before does not belong to it.</summary>
    public void Forget()
    {
        _waiting.Clear();
        _holdUntil = 0;
        _draw.Forget();
        // The kit's messages cannot be taken back, so there is a new place for them.
        int at = _toast.GetIndex();
        RemoveChild(_toast);
        _toast.QueueFree();
        AddChild(_toast = Toast.Create(ToastTop));
        MoveChild(_toast, at);
    }

    /// <summary>What was drawn from the bag for a test of skill.</summary>
    public void ShowDraw(TideCheck check) => _draw.Show(check);

    /// <summary>A clue has been understood.</summary>
    public void ShowClue(Clue clue) => Tell($"[b]{Tint(C.Accent, clue.Title)}[/b]: {clue.Text} {Tint(C.Dim, "(N: notebook)")}");

    /// <summary>Words beside the mouse: what a click there does. Empty for none. Bbcode.</summary>
    public void Hint(string text, Vector2 mouse)
    {
        _hintBox.Visible = text.Length > 0 && !Covered() && mouse != Vector2.Zero;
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
        _hintBox.Position = at.Max(new Vector2(8, 8));
    }

    // ---- sheets ----

    public bool SheetShown => _sheet.Visible;
    /// <summary>Is it the last page, how it ended?</summary>
    public bool EndShown => SheetShown && _end;
    private bool _end;

    // For scripts: what is on the sheet and among the messages, and where things are.
    public string SheetText { get; private set; } = "";
    public Vector2 SheetSize => _sheet.GetChildren().OfType<PanelContainer>().Last().Size;
    public string MessageText => _toast.Visible ? _toast.GetChild<RichTextLabel>(0).GetParsedText() : "";
    public Vector2 MiddleOfCard(int index) => _cards[index].GetGlobalRect().GetCenter();
    public Vector2 MiddleOfFloor(int floor) => _house.GlobalPosition + _house.MiddleOf(floor);
    /// <summary>The panels that stand there all the time, for a look at whether any two overlap.</summary>
    public IEnumerable<(string Name, Rect2 At)> Panels() => new (string, Control)[] { ("goals", _goalsBox), ("sea", _sea), ("house", _house), ("buttons", _bar), ("test", _draw), ("message", _toast) }
        .Concat(_cards.Select((c, i) => ($"card {i + 1}", (Control)c))).Where(p => p.Item2.Visible).Select(p => (p.Item1, p.Item2.GetGlobalRect()));

    public void CloseSheet() => _sheet.Close();

    /// <summary>Lays the sheet out again, with one more line at its foot.</summary>
    private Action<string> _show = _ => { };

    private void Lay(string title, string text, float width, params (string, string, Action)[] answers)
    {
        _show = more =>
        {
            SheetText = more.Length == 0 ? text : $"{text}\n\n[center]{Tint(C.Bad, more)}[/center]";
            _sheet.Show(title, SheetText, width, answers);
        };
        _end = false;
        _show("");
    }

    private static string Tint(Color color, string text) => Ui.Tint(color, text);
    private static string Key(string keys) => Ui.Key(keys);
    private static string Head(string text) => $"[b]{Tint(C.Accent, text)}[/b]";
    private static string Little(string text) => $"[font_size={Ui.Small}]{text}[/font_size]";

    public void ShowIntro()
    {
        string party = string.Join("\n", _game.Party.Select(m => $"{Key($"{m.Index + 1}")}  {Tint(TideProps.PartyColors[m.Index], $"[b]{m.First}[/b], {m.Profile.Role}.")} {m.Profile.Good}"));
        Lay("Low Water",
            "The sea is climbing through Tern House, floor by floor. One of the household has called it. Find out [b]who[/b], [b]with which thing[/b] "
            + "and [b]where[/b] it is bound. Take that thing to that place, name the one who called, and the sea goes back.\n\n"
            + party + "\n\n"
            + $"{Head("Start here:")} click the marked floor behind the front door. All three go together.\n"
            + $"{Head("Stay in the light.")} What comes with the sea walks only in the dark.",
            780, ("Begin", "play", () => Closed?.Invoke()));
    }

    public void ShowHelp()
    {
        string Row(string key, string what) => $"[cell]{Key(key)}    [/cell][cell]{what}      [/cell]";
        Lay("Help",
            "[b]Click[/b] to walk, or to do what the words beside the mouse say. [b]Right click[/b] for all that can be done there, also on a card.\n"
            + "Signs: a dot can be used, a star is a clue, a thing, a place or oil, a lock is a jammed door.\n\n"
            + "[table=4]"
            + Row("1 2 3", "choose one; if one is down: help") + Row("4", "choose all three")
            + Row("L", "light a lantern; one alone: also put it out") + Row("O", "pour in a flask of oil")
            + Row("G", "set the lantern down") + Row("N", "notebook")
            + Row("Tab", "look at the next floor") + Row("Space", "back to whoever is chosen")
            + Row("V", "show where it is light enough") + Row("M", "mark all that can be used")
            + Row("F", "three times as fast") + Row("B", "walls up or down")
            + Row("Enter", "end this turn") + Row("Shift+Enter", "end the turns of all three")
            + Row("W A S D", "move the view") + Row("Wheel", "nearer or farther")
            + Row("Q E", "turn the view") + Row("Z X", "tilt the view")
            + Row("F5", "save") + Row("F9", "load")
            + Row("Esc", "menu") + Row("F8", "twice: start again")
            + "[/table]\n\n"
            + $"{Head("Clues")} need light. Seven or eight of the ten are usually enough if you put them together. Emlyn searches and reads fastest. Two together do better than one.\n"
            + $"{Head("The answer:")} carry the thing to its place, click there and choose the name. A wrong name makes the sea leap up.\n"
            + $"{Head("Doors")} stay open behind you. Shut ones hold the sea back for a while. Berit is best at forcing a jammed one.\n"
            + $"{Head("Water")} over the knee puts out a lamp on the floor, water to the waist one in the hand. What it covers is lost.\n"
            + $"{Head("Nerve")} runs out in the dark, faster alone. At zero somebody runs. Without health somebody is down. Ines helps with both.\n"
            + $"{Head("The way out:")} a flare on the roof calls a boat, once the reef is under water. That is half a victory.\n\n"
            + Tint(C.Dim, $"Evening {_game.Seed}: the answer and where things lie are different every time."),
            960, ("Go on", "play", () => Closed?.Invoke()));
    }

    /// <param name="canLoad">Is there a save to go back to?</param>
    public void ShowEnd(TideResult r, bool canLoad)
    {
        string List(IReadOnlyList<string> names) => names.Count == 0 ? "nobody" : string.Join(", ", names);
        string text = $"[center]{r.Reason}\n\n{(r.Turned ? "It was" : "It would have been")} [b]{Tint(C.Accent, r.Answer.ToString())}[/b].[/center]\n\n"
            + $"Alive: {Tint(C.Good, List(r.Alive))}\n" + (r.Gone.Count > 0 ? $"{(r.Won && !r.Turned ? "Left behind" : "Lost")}: {Tint(C.Bad, List(r.Gone))}\n" : "")
            + $"Clues: {r.Clues} of {Puzzle.Clues}     Wrong names: {r.WrongNames}     Time: {r.Seconds / 60}:{r.Seconds % 60:00}\n\n";
        if (r.Lines.Count > 0)
        {
            text += "[table=2]";
            foreach (var (what, points) in r.Lines) text += $"[cell][right]{Tint(points < 0 ? C.Bad : C.Good, $"{points:+0;-0}")}    [/right][/cell][cell]{what}[/cell]";
            text += "[/table]\n\n";
        }
        text += $"[center][font_size={Ui.Large}][b]{Tint(C.Accent, r.Won ? $"{r.Score} points: {r.Rank}" : r.Rank)}[/b][/font_size][/center]";
        var answers = new List<(string, string, Action)> { ("Another evening", "rotate-ccw", () => Again?.Invoke()) };
        if (canLoad) answers.Add(("Load the last save", "folder-open", () => LoadAsked?.Invoke()));
        Lay(r.Turned ? "The tide has turned" : r.Won ? "Away over the water" : "The sea has Tern House", text, 720, answers.ToArray());
        _end = true;
    }

    // ---- per frame ----

    public override void _Process(double delta)
    {
        _toast.Muted = Covered();
        TellNext();
        // How tall its text is the message box learns a frame late, and does not shrink by itself.
        if (_toastSettles > 0 && _toastSettles-- < 3) _toast.ResetSize();
        // These go through all there is in the house: ten times a second is enough.
        if ((_refreshIn -= delta) > 0) return;
        _refreshIn = 0.1;
        UpdateGoals();
        _sea.QueueRedraw();
        _house.QueueRedraw();
        foreach (var card in _cards) card.QueueRedraw();
    }

    private void UpdateGoals()
    {
        int clues = _game.Known.Count(), lost = _game.CluesLost;
        string text = Little(Head("NEXT")) + "\n";
        if (_game.Ebbing) text += $"[b]{Tint(C.Good, "The tide has turned.")}[/b]";
        else if (_game.BoatIn is { } left) text += $"[b]Everybody to the roof![/b]\n{Tint(C.Accent, $"The boat comes in {(int)left / 60}:{(int)left % 60:00}.")}";
        else text += $"[b]{_game.NextGoal()}[/b]";
        if (!_game.Ebbing)
        {
            if (_game.Emergency() is { } help) text += $"\n{Tint(C.Bad, help)}";
            if (_game.BoatIn == null && _game.Advice() is { } advice) text += $"\n{Tint(C.Accent, advice)}";
            if (_game.SeaLevel >= TideGame.BoatFrom && !_game.FlareFired) text += "\n" + Tint(C.Dim, "A flare from the roof would bring a boat now");
        }
        text += "\n" + Little(Tint(C.Dim, $"Clues {clues} of {Puzzle.Clues}") + (lost > 0 ? Tint(C.Bad, $", {lost} lost to the sea") : ""));
        if (text == _goalsText) return;
        _goalsText = text;
        _goals.Text = text;
        _goalsBox.ResetSize();
    }

    // ---- when the sea comes ----

    /// <summary>The floor the sea reaches next: 0 the cellar, 3 the roof, 4 none is left.</summary>
    private static int NextFloor(TideGame game) => game.SeaLevel < 1 ? 0 : game.SeaLevel < 4 ? 1 : game.SeaLevel < 7 ? 2 : game.SeaLevel < 10 ? 3 : 4;

    /// <summary>Seconds until the sea, as it climbs by itself, stands at a floor. What wrong names have added to it counts as well.</summary>
    private static double SecondsTo(TideGame game, int floor)
    {
        double now = game.Seconds, leapt = game.SeaLevel - TideGame.LevelAfter(now), goal = 1 + 3 * floor - leapt;
        for (int i = 1; i < TideGame.Tide.Count; i++)
        {
            var (from, low) = TideGame.Tide[i - 1];
            var (to, high) = TideGame.Tide[i];
            if (goal <= high) return Math.Max(0, from + (to - from) * Math.Max(0, goal - low) / (high - low) - now);
        }
        return 0;
    }

    /// <summary>Not to the second: the sea is no clock.</summary>
    private static string Roughly(double seconds) => seconds < 45 ? "in under a minute" : $"in about {Math.Max(1, (int)Math.Round(seconds / 60))} min";
}
