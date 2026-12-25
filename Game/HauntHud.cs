using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using NoticeToQuit;
using Sim;
using Sim.Scenarios;

/// <summary>
/// Everything written on the screen of "Notice to Quit": what is to do, the hour, the cards of the three with their nerves,
/// what somebody says, what a click would do, and the sheets. It reads the game and changes nothing.
/// </summary>
public partial class HauntHud : Control
{
    private static readonly Color Ink = new(0.05f, 0.045f, 0.05f, 0.86f), Paper = new(0.92f, 0.89f, 0.82f), Dim = new(0.62f, 0.60f, 0.58f);
    private static readonly Color Gold = new(0.96f, 0.76f, 0.42f), Good = new(0.62f, 0.82f, 0.58f), Bad = new(0.92f, 0.38f, 0.32f);

    private HauntGame _game = null!;
    private RichTextLabel _goals = null!, _sheet = null!, _hint = null!, _message = null!;
    private PanelContainer _goalsBox = null!, _sheetBox = null!, _hintBox = null!, _messageBox = null!;
    private ColorRect _veil = null!;
    private Label _keys = null!, _hour = null!;
    private readonly List<Card> _cards = new();
    private double _messageLeft;
    private string _goalsText = "", _hintText = "";

    /// <summary>A card was clicked.</summary>
    public event Action<int>? Picked;
    public Func<int, bool> Selected { get; set; } = _ => false;
    public Func<Vector2> Mouse { get; set; } = () => Vector2.Zero;

    public static HauntHud Create(HauntGame game)
    {
        var hud = new HauntHud { _game = game, Name = "HauntHud", MouseFilter = MouseFilterEnum.Ignore };
        hud.SetAnchorsPreset(LayoutPreset.FullRect);
        return hud;
    }

    private static StyleBoxFlat Panel(Color color, int margin = 12, Color? border = null)
    {
        var box = new StyleBoxFlat { BgColor = color };
        box.SetCornerRadiusAll(4);
        box.SetContentMarginAll(margin);
        if (border is { } b)
        {
            box.BorderColor = b;
            box.SetBorderWidthAll(1);
        }
        return box;
    }

    private (PanelContainer Box, RichTextLabel Text) TextBox(int size, float width, int margin = 12, Color? border = null)
    {
        var box = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        box.AddThemeStyleboxOverride("panel", Panel(Ink, margin, border));
        var text = new RichTextLabel { BbcodeEnabled = true, FitContent = true, ScrollActive = false, MouseFilter = MouseFilterEnum.Ignore, AutowrapMode = width > 0 ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off };
        if (width > 0) text.CustomMinimumSize = new Vector2(width, 0);
        text.AddThemeColorOverride("default_color", Paper);
        foreach (string font in new[] { "normal_font_size", "bold_font_size", "italics_font_size" }) text.AddThemeFontSizeOverride(font, size);
        box.AddChild(text);
        AddChild(box);
        return (box, text);
    }

    public override void _Ready()
    {
        (_goalsBox, _goals) = TextBox(16, 370);
        _goalsBox.Position = new Vector2(14, 14);

        _hour = SceneKit.HudLabel(26);
        _hour.SetAnchorsPreset(LayoutPreset.TopRight);
        _hour.GrowHorizontal = GrowDirection.Begin;
        (_hour.OffsetLeft, _hour.OffsetRight, _hour.OffsetTop) = (-20, -20, 14);
        _hour.HorizontalAlignment = HorizontalAlignment.Right;
        AddChild(_hour);

        for (int i = 0; i < 3; i++)
        {
            int index = i;
            var card = new Card { Game = _game, Index = i, Hud = this };
            card.SetAnchorsPreset(LayoutPreset.BottomLeft);
            card.Position = new Vector2(14, -14 - 122 * (3 - i));
            card.Size = new Vector2(210, 116);
            card.Clicked += () => Picked?.Invoke(index);
            AddChild(card);
            _cards.Add(card);
        }

        (_messageBox, _message) = TextBox(20, 760, 12);
        _messageBox.SetAnchorsPreset(LayoutPreset.CenterBottom);
        _messageBox.GrowHorizontal = GrowDirection.Both;
        _messageBox.GrowVertical = GrowDirection.Begin;
        _messageBox.Visible = false;

        _keys = SceneKit.HudLabel(14);
        _keys.SetAnchorsPreset(LayoutPreset.BottomRight);
        _keys.HorizontalAlignment = HorizontalAlignment.Right;
        _keys.GrowHorizontal = GrowDirection.Begin;
        _keys.GrowVertical = GrowDirection.Begin;
        _keys.OffsetRight = _keys.OffsetLeft = -16;
        _keys.OffsetBottom = _keys.OffsetTop = -12;
        _keys.AddThemeColorOverride("font_color", Dim);
        AddChild(_keys);

        (_hintBox, _hint) = TextBox(16, 0, 8);

        _veil = new ColorRect { Color = new Color(0.02f, 0.02f, 0.03f, 0.66f), Visible = false, MouseFilter = MouseFilterEnum.Ignore };
        _veil.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_veil);
        (_sheetBox, _sheet) = TextBox(19, 760, 34, Gold);
        _sheetBox.SetAnchorsPreset(LayoutPreset.Center);
        _sheetBox.GrowHorizontal = _sheetBox.GrowVertical = GrowDirection.Both;
        _sheetBox.Visible = false;
    }

    private readonly Queue<(int Who, string Text)> _waiting = new();
    private double _shownFor;
    private int _length;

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
    public string Saying => _messageLeft > 0 ? _message.Text : "";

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
        _message.Text = who == null ? $"[center]{Tint(Dim, text)}[/center]" : $"[center]{Tint(HauntProps.Colors[HauntProps.IndexOf(_game, who)], who.Name)}   {text}[/center]";
        _messageLeft = 4 + text.Length * 0.05;
        _messageBox.ResetSize();
        _messageBox.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterBottom);
        _messageBox.Position -= new Vector2(0, 90);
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

    public bool SheetShown => _sheetBox.Visible;
    public void CloseSheet() => _veil.Visible = _sheetBox.Visible = false;

    private void Sheet(string text)
    {
        _sheet.Text = text;
        _veil.Visible = _sheetBox.Visible = true;
        _sheetBox.ResetSize();
        _sheetBox.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
    }

    private static string Tint(Color color, string text) => $"[color=#{color.ToHtml(false)}]{text}[/color]";
    private static string Title(string text) => $"[center][font_size=32]{Tint(Gold, text)}[/font_size][/center]\n\n";
    private static string Key(string keys) => Tint(Gold, keys);
    private static string GoOn(string words = "Click to go on") => $"\n\n[center]{Tint(Good, words)}[/center]";
    private string Called(int i) => Tint(HauntProps.Colors[i], _game.Visitors[i].Name);

    public void ShowIntro() => Sheet(Title("Notice to Quit")
        + "Averil Tonks is dead, and her house has to be empty by six in the morning, when the van comes.\n\n"
        + $"{Called(0)} is her niece. {Called(1)} lived next door for thirty years. {Called(2)} is from the council and has the list.\n\n"
        + "There are three of you.\n\n"
        + $"Click to walk, or to do what the words beside the mouse say.  {Key("1 2 3")} choose somebody, {Key("4")} all three.  {Key("H")} all keys."
        + GoOn("Click to begin with the kitchen"));

    public void ShowHelp() => Sheet(Title("Help")
        + $"{Key("Left click")}  walk there, or do what the words beside the mouse say\n{Key("Right click")}  everything that can be done there\n"
        + $"{Key("1  2  3")}  choose one of the three (or click them, or their cards)      {Key("4")}  all three\n"
        + $"{Key("X")}  put down what is in the hand: each has one hand free, for a lamp or something else\n"
        + $"{Key("N")}  notebook: what you have read, and a hint what to try next\n"
        + $"{Key("T")}  turn by turn, or real time again      {Key("Enter")}  end the turn\n\n"
        + $"{Key("W A S D")}  move the view      {Key("Q  E")}  turn it      {Key("Mouse wheel")}  nearer or farther\n"
        + $"{Key("Space")}  back to whoever is chosen      {Key("B")}  walls up or down\n"
        + $"{Key("P")}  pause      {Key("F5")}  quick save      {Key("F9")}  quick load      {Key("F8")}  start again\n\n"
        + "The bar on a card is fear, and the words under it say why it rises (orange) or what calms (green). Darkness and being alone raise it; company helps, and the fire in the parlour helps most. "
        + "Whoever is shaken works slowly. Whoever panics runs to the fire. If all three panic at once, the night is over." + GoOn());

    public void ShowPause() => Sheet(Title("Paused") + GoOn().TrimStart('\n'));

    public void ShowPaper(string name)
    {
        if (Papers.All.TryGetValue(name, out var paper)) Sheet(Title(paper.Title) + paper.Text + GoOn());
    }

    public void ShowNotebook()
    {
        var known = _game.Known.ToList();
        string text = Title("Notebook");
        if (known.Count == 0) text += Tint(Dim, "Nothing yet. Three people, one house, a list.");
        else
        {
            text += $"His name: {Tint(Gold, _game.HisName)}\n\n";
            text += string.Join("\n\n", known.Select(k => $"[b]{Tint(Gold, Papers.All[k].Title)}[/b]\n{(k == "rent_book" ? Papers.All[k].Text.Replace("\n\n", "\n") : Papers.All[k].Text.Split("\n\n")[^1])}"));
        }
        Sheet(text + $"\n\n{Tint(Good, "What to try next: ")}{_game.Advice.Words}" + GoOn());
    }

    public void ShowEnd()
    {
        var end = Papers.Endings.GetValueOrDefault(_game.Ending) ?? new(_game.Ending, "");
        Sheet(Title(end.Title) + end.Text + $"\n\n[center]{Tint(Dim, $"{_game.Story.Clock.TimeText}, after {Math.Max(1, (int)Math.Round(_game.Seconds / 60)) switch { 1 => "one minute", var m => $"{m} minutes" }}")}[/center]\n\n"
            + $"[center]{Tint(Good, "R: another night")}      {Tint(Dim, "F9: back to the last quick save")}[/center]");
    }

    // ---- per frame ----

    public string KeyLine { set { if (_keys.Text != value) _keys.Text = value; } }

    public override void _Process(double delta)
    {
        if (!SheetShown)
        {
            _messageLeft -= delta;
            _shownFor += delta;
            if (_waiting.Count > 0 && (_messageLeft <= 0 || _shownFor >= ReadingTime) && _waiting.Dequeue() is var (speaker, words)) Show(_game.Visitors[speaker], words);
        }
        _messageBox.Visible = _messageLeft > 0 && !SheetShown;
        _messageBox.Modulate = new Color(1, 1, 1, (float)Math.Clamp(_messageLeft * 2, 0, 1));
        _hour.Text = _game.Story.Clock.TimeText;
        var lines = _game.Story.Objectives.All.Where(o => o.State is ObjectiveState.Active)
            .Select(o => Tint(Gold, "• ") + o.Title + (o.Name == "name" ? $"  {Tint(Gold, _game.HisName)}" : o.Target > 1 ? $"  {Tint(Dim, $"{o.Progress} of {o.Target}")}" : ""));
        string text = string.Join("\n", lines);
        _goalsBox.Visible = text.Length > 0;
        if (text != _goalsText)
        {
            _goals.Text = _goalsText = text;
            _goalsBox.ResetSize();
        }
        foreach (var card in _cards) card.QueueRedraw();
    }

    /// <summary>One of the three: who, how frightened, what is in the hand and the pockets.</summary>
    private partial class Card : Control
    {
        public required HauntGame Game;
        public required HauntHud Hud;
        public required int Index;
        public event Action? Clicked;

        private (string Words, bool Worse) _mood;
        private double _moodAge = 1;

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
            var who = Game.Visitors[Index];
            var font = GetThemeDefaultFont();
            var color = HauntProps.Colors[Index];
            bool selected = Hud.Selected(Index), panicked = Game.IsPanicked(who), shaken = Game.IsShaken(who);
            DrawStyleBox(Panel(selected ? new Color(0.17f, 0.14f, 0.12f, 0.94f) : Ink, border: selected ? color : new Color(1, 1, 1, 0.08f)), new Rect2(Vector2.Zero, Size));
            DrawCircle(new Vector2(22, 22), 11, color, antialiased: true);
            DrawString(font, new Vector2(18, 28), $"{Index + 1}", fontSize: 15, modulate: new Color(0.05f, 0.05f, 0.06f));
            DrawString(font, new Vector2(42, 28), who.Name, fontSize: 18, modulate: Paper);

            float fear = (float)Math.Clamp(Game.Fear(who) / 100, 0, 1);
            var tone = panicked ? Bad : shaken ? new Color(0.94f, 0.62f, 0.30f) : new Color(0.60f, 0.66f, 0.74f);
            DrawString(font, new Vector2(100, 28), panicked ? "panicked" : shaken ? "shaken" : fear > 0.25f ? "uneasy" : "calm", HorizontalAlignment.Right, Size.X - 114, 14, tone);
            DrawRect(new Rect2(14, 42, Size.X - 28, 5), new Color(1, 1, 1, 0.10f));
            DrawRect(new Rect2(14, 42, (Size.X - 28) * fear, 5), tone);

            // Why, or what helps; what calms is of no interest to the calm.
            if (_mood.Worse || fear > 0) DrawString(font, new Vector2(14, 63), _mood.Words, HorizontalAlignment.Left, Size.X - 28, 13, _mood.Worse ? new Color(0.94f, 0.62f, 0.30f) : Good);

            var held = Game.World.Entities.HeldBy(who);
            string hand = Game.InHand(who) is { } e ? HauntGame.Label(e) : "one hand free";
            DrawString(font, new Vector2(14, 84), hand, HorizontalAlignment.Left, Size.X - 28, 14, Game.InHand(who) != null ? Paper : Dim);
            string pockets = string.Join(", ", held.Where(h => !HauntDefs.NeedsHand(h)).Select(HauntGame.Label));
            DrawString(font, new Vector2(14, 104), pockets.Length > 0 ? pockets : Doing(who), HorizontalAlignment.Left, Size.X - 28, 13, pockets.Length > 0 ? Gold : Dim);
        }

        private string Doing(Agent who) => who.Working ? "busy ..." : who.Moving ? "walking" : Game.RoomAt(who.Cell);
    }
}
