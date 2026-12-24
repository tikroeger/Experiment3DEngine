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
    private static readonly Color Ink = new(0.05f, 0.06f, 0.10f, 0.84f), Paper = new(0.93f, 0.92f, 0.87f), Dim = new(0.62f, 0.65f, 0.72f);
    private static readonly Color Good = new(0.52f, 0.90f, 0.56f), Gold = new(1f, 0.83f, 0.40f), Bad = new(1f, 0.42f, 0.34f);
    private static readonly Color[] StageColors = { new(0.52f, 0.82f, 0.60f), new(1f, 0.80f, 0.30f), new(1f, 0.50f, 0.22f), new(1f, 0.25f, 0.25f) };

    private HeistGame _game = null!;
    private RichTextLabel _goals = null!, _sheet = null!, _hint = null!;
    private PanelContainer _goalsBox = null!, _sheetBox = null!, _hintBox = null!;
    private ColorRect _veil = null!;
    private Label _message = null!, _keys = null!;
    private AlarmBar _alarm = null!;
    private readonly List<CrewCard> _cards = new();
    private double _messageLeft;
    private ulong _saidAt;
    private string _goalsText = "", _hintText = "";

    /// <summary>A card was clicked.</summary>
    public event Action<int>? Picked;
    /// <summary>Is somebody of the crew among those who get the orders?</summary>
    public Func<int, bool> Selected { get; set; } = _ => false;

    public static HeistHud Create(HeistGame game)
    {
        var hud = new HeistHud { _game = game, Name = "HeistHud", MouseFilter = MouseFilterEnum.Ignore };
        hud.SetAnchorsPreset(LayoutPreset.FullRect);
        return hud;
    }

    private static StyleBoxFlat Panel(Color color, int margin = 12, Color? border = null)
    {
        var box = new StyleBoxFlat { BgColor = color };
        box.SetCornerRadiusAll(8);
        box.SetContentMarginAll(margin);
        if (border is { } b)
        {
            box.BorderColor = b;
            box.SetBorderWidthAll(2);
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
        foreach (string font in new[] { "normal_font_size", "bold_font_size" }) text.AddThemeFontSizeOverride(font, size);
        box.AddChild(text);
        AddChild(box);
        return (box, text);
    }

    public override void _Ready()
    {
        (_goalsBox, _goals) = TextBox(15, 350);
        _goalsBox.Position = new Vector2(14, 14);

        _alarm = new AlarmBar { Game = _game, MouseFilter = MouseFilterEnum.Ignore };
        _alarm.SetAnchorsPreset(LayoutPreset.CenterTop);
        _alarm.Position = new Vector2(-240, 12);
        _alarm.Size = new Vector2(480, 74);
        AddChild(_alarm);

        for (int i = 0; i < _game.Crew.Count; i++)
        {
            int index = i;
            var card = new CrewCard { Game = _game, Index = i, Hud = this };
            card.SetAnchorsPreset(LayoutPreset.BottomLeft);
            card.Position = new Vector2(14, -14 - 130 * (_game.Crew.Count - i));
            card.Size = new Vector2(196, 124);
            card.Clicked += () => Picked?.Invoke(index);
            AddChild(card);
            _cards.Add(card);
        }

        _message = SceneKit.HudLabel(18);
        _message.SetAnchorsPreset(LayoutPreset.CenterTop);
        (_message.OffsetLeft, _message.OffsetRight, _message.OffsetTop, _message.OffsetBottom) = (-380, 380, 98, 132);
        _message.CustomMinimumSize = new Vector2(760, 0); // a label that wraps has no width of its own
        _message.HorizontalAlignment = HorizontalAlignment.Center;
        _message.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _message.AddThemeStyleboxOverride("normal", Panel(Ink, 9));
        _message.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(_message);

        _keys = SceneKit.HudLabel(14);
        _keys.SetAnchorsPreset(LayoutPreset.BottomRight);
        _keys.HorizontalAlignment = HorizontalAlignment.Right;
        _keys.GrowHorizontal = GrowDirection.Begin;
        _keys.GrowVertical = GrowDirection.Begin;
        _keys.OffsetRight = _keys.OffsetLeft = -16;
        _keys.OffsetBottom = _keys.OffsetTop = -12;
        _keys.AddThemeColorOverride("font_color", new Color(0.80f, 0.83f, 0.90f));
        AddChild(_keys);

        (_hintBox, _hint) = TextBox(16, 0, 8);

        _veil = new ColorRect { Color = new Color(0.02f, 0.03f, 0.06f, 0.62f), Visible = false, MouseFilter = MouseFilterEnum.Ignore };
        _veil.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_veil);
        (_sheetBox, _sheet) = TextBox(18, 860, 30, Gold);
        _sheetBox.SetAnchorsPreset(LayoutPreset.Center);
        _sheetBox.GrowHorizontal = _sheetBox.GrowVertical = GrowDirection.Both;
        _sheetBox.Visible = false;
    }

    /// <summary>A line about what happened, shown for a while.</summary>
    public void Say(string text)
    {
        // Two things at once are both worth reading; more than two are not.
        bool together = _message.Visible && Time.GetTicksMsec() - _saidAt < 600 && _message.Text != text;
        _message.Text = together ? _message.Text.Split('\n')[^1] + "\n" + text : text;
        _messageLeft = 4 + _message.Text.Length * 0.045;
        _saidAt = Time.GetTicksMsec();
        _message.Visible = !SheetShown;
        _message.ResetSize();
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
    private static string Title(string text) => $"[center][font_size=34]{Tint(Gold, text)}[/font_size][/center]\n\n";
    private static string Key(string keys) => Tint(Gold, keys);

    public void ShowIntro()
    {
        string crew = string.Join("\n", _game.Crew.Select(c => $"   {Tint(HeistProps.CrewColors[c.Index], $"{c.Name}, {c.Profile.Role}.")} {c.Profile.Good}"));
        Sheet(Title("The Lantern Street Museum")
            + "Half past two at night. Upstairs in the strongroom lies the [b]Comet Crown[/b]. The key to the strongroom is in the guards' desk "
            + "on the ground floor. Get in, take the crown, and bring everybody back to the van and drive off before dawn.\n\n"
            + crew + "\n\n"
            + $"{Tint(Gold, "The way in")} is the side door next to the van. It is locked: let Odile ({Key("3")}) pick it.\n"
            + $"{Tint(Gold, "Stay in the dark.")} Where it is dark a guard only sees you from two steps away. The coloured floor is what a guard sees.\n"
            + $"{Tint(Gold, "Listen.")} Guards hear steps and noises. Sneak past them ({Key("C")}), or throw a coin ({Key("T")}) to send them somewhere else.\n"
            + $"{Tint(Gold, "Leave no trace.")} Guards notice open doors, dark rooms and empty cases, and the alarm rises.\n"
            + $"{Tint(Gold, "If you are seen,")} the game goes on turn by turn. A guard who hunts is faster than you: get out of sight, and it runs again.\n\n"
            + $"Click: walk, or do what the words beside the mouse say.  {Key("1 2 3")} choose somebody, {Key("4")} all.  {Key("H")} all keys.\n\n"
            + $"[center]{Tint(Good, "Click to begin")}[/center]");
    }

    public void ShowHelp() => Sheet(Title("Help")
        + $"{Key("Left click")}  walk there, or do what the words beside the mouse say\n"
        + $"{Key("Right click")}  everything that can be done there\n"
        + $"{Key("1  2  3")}  choose Wren, Bram or Odile (or click them, or their cards)      {Key("4")}  all three\n"
        + $"{Key("C")}  sneak or walk: sneaking is slow and nearly silent\n"
        + $"{Key("T")}  throw a coin: then click where it should land, or {Key("Esc")}\n"
        + $"{Key("Tab")}  look at the other floor      {Key("Space")}  back to whoever is chosen\n"
        + $"{Key("V")}  what guards see: the guard pointed at and the nearest, all, or none\n"
        + $"{Key("O")}  all goals, or only the next one (or point at them)\n"
        + $"{Key("G")}  mark everything on this floor that can be used, not only what is near      {Key("B")}  walls up or down\n\n"
        + $"{Key("Enter")}  turn by turn: end this turn      {Key("Shift+Enter")}  end the turns of the whole crew\n\n"
        + $"{Key("W A S D")}  move the view      {Key("Q  E")}  turn it      {Key("Z  X")}  tilt it      {Key("Mouse wheel")}  nearer or farther\n"
        + $"{Key("P")}  pause      {Key("F5")}  quick save      {Key("F9")}  quick load      {Key("F8")}  start again\n\n"
        + "Doors stay open behind you: shut them, guards look. Locked doors and cases: Odile picks them quietly, Bram breaks them loudly, a key opens them. "
        + "The crown's case is wired to a bell; without power it stays silent. Loot goes into the van when its carrier gets there. With the crown in it, click the van to drive off.\n\n"
        + $"[center]{Tint(Dim, $"Evening {_game.Seed}: the guards begin their rounds elsewhere every time")}\n{Tint(Good, "Click to go on")}[/center]");

    public void ShowPause() => Sheet(Title("Paused") + $"[center]{Tint(Good, "Click to go on")}[/center]");

    public void ShowEnd(HeistResult r)
    {
        string List(IReadOnlyList<string> names) => names.Count == 0 ? "nobody" : string.Join(", ", names);
        string text = Title(r.Won ? "You got away with it" : "The night is over") + $"[center]{r.Reason}[/center]\n\n";
        text += $"In the van: {(r.Loot.Count == 0 ? "nothing" : Tint(Gold, string.Join(", ", r.Loot)))}\nGot away: {Tint(Good, List(r.Escaped))}\n";
        if (r.Caught.Count > 0) text += $"{(r.Won ? "Left behind" : "Caught")}: {Tint(Bad, List(r.Caught))}\n";
        text += $"Time: {r.Seconds / 60}:{r.Seconds % 60:00}\n\n";
        foreach (var (what, points) in r.Lines) text += $"   {Tint(points < 0 ? Bad : Paper, $"{points,6:+0;-0}")}   {what}\n";
        text += $"\n[center][font_size=26]{Tint(Gold, $"{r.Score} points: {r.Rank}")}[/font_size][/center]\n\n";
        text += $"[center]{Tint(Good, "R: play again")}      {Tint(Dim, "F9: back to the last quick save")}[/center]";
        Sheet(text);
    }

    // ---- per frame ----

    public string KeyLine { set { if (_keys.Text != value) _keys.Text = value; } }

    public override void _Process(double delta)
    {
        _messageLeft -= delta;
        _message.Visible = _messageLeft > 0 && !SheetShown;
        _message.Modulate = new Color(1, 1, 1, (float)Math.Clamp(_messageLeft * 2, 0, 1));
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
        if (!GoalsOpen && !_goalsBox.GetGlobalRect().HasPoint(Mouse()))
        {
            var goal = all.FirstOrDefault(o => o.Required && o.State != ObjectiveState.Done);
            int extra = all.Count(o => !o.Required), got = all.Count(o => !o.Required && o.State == ObjectiveState.Done);
            text = Tint(Gold, "• ") + (goal?.Title ?? "Drive off: click the van") + "\n"
                + Tint(Dim, $"{all.Count(o => o.Required && o.State == ObjectiveState.Done)} of {all.Count(o => o.Required)} done, extras {got} of {extra}  (O: all)");
            ShowGoals(text);
            return;
        }
        bool extras = false, next = false;
        foreach (var o in _game.Story.Objectives.All)
        {
            if (!o.Required && !extras)
            {
                extras = true;
                text += Tint(Dim, "Worth taking along") + "\n";
            }
            bool done = o.State == ObjectiveState.Done;
            // The first goal still open is the one to think about.
            bool now = o.Required && !done && !next;
            next |= now;
            string line = o.Title;
            if (!o.Required && !done && _game.Story.FindEntity(o.Name) is { } thing && _game.World.Entities.CarrierOf(thing) is >= 0 and var id && id < _game.Crew.Count) line += $" - {_game.Crew[id].Name} has it";
            text += (done ? Tint(Good, "✓ " + line) : now ? Tint(Gold, "• ") + line : Tint(Dim, "• " + line)) + "\n";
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
            var font = GetThemeDefaultFont();
            DrawStyleBox(Panel(Ink), new Rect2(Vector2.Zero, Size));
            int stage = Math.Min(Game.Stage, 3);
            var color = StageColors[stage];
            DrawString(font, new Vector2(14, 24), "ALARM", fontSize: 14, modulate: Dim);
            DrawString(font, new Vector2(70, 25), HeistGame.StageNames[stage].ToUpperInvariant(), fontSize: 18, modulate: color);
            int left = (int)Math.Max(0, Game.SecondsLeft);
            string time = $"{Game.Story.Clock.TimeText}   {(Game.PoliceFirst ? "police" : "dawn")} in {left / 60}:{left % 60:00}";
            DrawString(font, new Vector2(0, 25), time, HorizontalAlignment.Right, Size.X - 14, 17, left < 60 || Game.PoliceComing ? Bad : Paper);

            const float x0 = 14, y = 36, h = 14;
            float w = Size.X - 2 * x0;
            DrawRect(new Rect2(x0, y, w, h), new Color(1, 1, 1, 0.10f));
            DrawRect(new Rect2(x0, y, w * (float)Game.Alarm / 100, h), color);
            for (int i = 0; i < HeistGame.StageAt.Length; i++)
            {
                float x = x0 + w * HeistGame.StageAt[i] / 100f;
                DrawRect(new Rect2(x - 1, y - 3, 2, h + 6), i < stage ? StageColors[i + 1] : Paper);
                string name = HeistGame.StageNames[i + 1];
                float wide = font.GetStringSize(name, fontSize: 12).X;
                DrawString(font, new Vector2(Math.Min(x - wide / 2, x0 + w - wide), 66), name, fontSize: 12, modulate: i < stage ? StageColors[i + 1] : Dim);
            }
        }
    }

    /// <summary>One of the crew: who, in the dark or seen, what is carried.</summary>
    private partial class CrewCard : Control
    {
        public required HeistGame Game;
        public required HeistHud Hud;
        public required int Index;
        public event Action? Clicked;

        public override void _GuiInput(InputEvent e)
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
            Clicked?.Invoke();
            AcceptEvent();
        }

        public override void _Draw()
        {
            var who = Game.Crew[Index];
            var font = GetThemeDefaultFont();
            var color = HeistProps.CrewColors[Index];
            bool selected = Hud.Selected(Index) && !who.Caught;
            DrawStyleBox(Panel(selected ? new Color(0.12f, 0.15f, 0.23f, 0.94f) : Ink, border: selected ? color : new Color(1, 1, 1, 0.08f)), new Rect2(Vector2.Zero, Size));
            var ink = who.Caught ? Dim : Paper;
            DrawCircle(new Vector2(22, 23), 11, who.Caught ? Dim : color);
            DrawString(font, new Vector2(18, 29), $"{Index + 1}", fontSize: 15, modulate: new Color(0.05f, 0.06f, 0.1f));
            DrawString(font, new Vector2(40, 23), who.Name, fontSize: 18, modulate: ink);
            DrawString(font, new Vector2(40, 38), $"{who.Profile.Role}  -  {who.Agent.MaxActionPoints} AP", fontSize: 12, modulate: Dim);
            if (who.Caught)
            {
                DrawString(font, new Vector2(14, 70), "CAUGHT", fontSize: 20, modulate: Bad);
                return;
            }

            double noticed = Game.Noticed(who);
            var (word, tone) = noticed >= 1 ? ("THEY ARE AFTER YOU", Bad) : noticed > 0.05 ? ("being noticed", StageColors[1])
                : Game.Hidden(who) ? ("hidden in the dark", new Color(0.55f, 0.72f, 1f)) : ("in the light", Gold);
            DrawString(font, new Vector2(14, 60), word, fontSize: 14, modulate: tone);
            DrawRect(new Rect2(14, 66, Size.X - 28, 4), new Color(1, 1, 1, 0.10f));
            DrawRect(new Rect2(14, 66, (Size.X - 28) * (float)noticed, 4), tone);

            string doing = who.Agent.InteractVerb switch
            {
                HeistVerbs.Pick when !who.Agent.Moving => "picking the lock ...",
                HeistVerbs.Wire when !who.Agent.Moving => "at the fuses ...",
                _ => who.Sneaking ? "sneaking" : who.Agent.Moving ? "walking" : "waiting",
            };
            DrawString(font, new Vector2(14, 87), $"{doing}  -  {Game.CoinsOf(who).Count()} coins", fontSize: 13, modulate: ink);
            var things = Game.World.Entities.HeldBy(who.Agent).Where(e => e.Def.Name != HeistDefs.Coin).OrderByDescending(HeistGame.IsLoot).Select(e => HeistGame.IsLoot(e) ? HeistGame.Label(e) : e.Def.Name.Replace('_', ' ')).ToList();
            DrawString(font, new Vector2(14, 107), things.Count == 0 ? $"slips free {(Game.SlipsLeft(who) switch { 0 => "no more", 1 => "once", _ => "twice" })}" : string.Join(", ", things),
                HorizontalAlignment.Left, Size.X - 24, 13, things.Count == 0 ? Dim : Gold);
        }
    }
}
