using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using Tide;

/// <summary>
/// Everything written on the screen of Low Water: goals, the house with the sea in it, the three cards of the party, what a
/// click would do, what just happened, tests of skill, and the sheets for the beginning, the help and the end. It reads the
/// game and changes nothing. The drawn parts are in TideHud.Parts.cs.
/// </summary>
public partial class TideHud : Control
{
    public static readonly Color Ink = new(0.04f, 0.08f, 0.10f, 0.86f), Paper = new(0.93f, 0.92f, 0.87f), Dim = new(0.60f, 0.68f, 0.72f);
    public static readonly Color Good = new(0.52f, 0.90f, 0.62f), Gold = new(1f, 0.83f, 0.44f), Bad = new(1f, 0.45f, 0.36f), Sea = new(0.30f, 0.66f, 0.84f);

    private TideGame _game = null!;
    private RichTextLabel _goals = null!, _sheet = null!, _hint = null!, _log = null!;
    private PanelContainer _goalsBox = null!, _sheetBox = null!, _hintBox = null!, _logBox = null!;
    private ColorRect _veil = null!;
    private Label _keys = null!;
    private HouseGauge _house = null!;
    private DrawCard _draw = null!;
    private readonly List<MemberCard> _cards = new();
    private readonly List<(string Text, double Left)> _lines = new();
    private string _goalsText = "", _hintText = "", _logText = "", _sheetText = "";
    private double _refreshIn;

    /// <summary>Every line that is said, for the log of a script.</summary>
    public event Action<string>? Heard;
    /// <summary>A card was clicked, or clicked with the right button.</summary>
    public event Action<int>? Picked, Asked;
    /// <summary>A click while a sheet is shown, wherever it was.</summary>
    public event Action? Dismissed;
    /// <summary>Is somebody among those who get the orders?</summary>
    public Func<int, bool> Selected { get; set; } = _ => false;
    /// <summary>Does the player know where somebody is? For the small house.</summary>
    public Func<Agent, bool> Knows { get; set; } = _ => true;

    public static TideHud Create(TideGame game)
    {
        var hud = new TideHud { _game = game, Name = "TideHud", MouseFilter = MouseFilterEnum.Ignore };
        hud.SetAnchorsPreset(LayoutPreset.FullRect);
        return hud;
    }

    public static StyleBoxFlat Panel(Color color, int margin = 12, Color? border = null)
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

    public static (PanelContainer Box, RichTextLabel Text) TextBox(Control parent, int size, float width, int margin = 12, Color? border = null)
    {
        var box = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        box.AddThemeStyleboxOverride("panel", Panel(Ink, margin, border));
        var text = new RichTextLabel { BbcodeEnabled = true, FitContent = true, ScrollActive = false, MouseFilter = MouseFilterEnum.Ignore, AutowrapMode = width > 0 ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off };
        if (width > 0) text.CustomMinimumSize = new Vector2(width, 0);
        text.AddThemeColorOverride("default_color", Paper);
        foreach (string font in new[] { "normal_font_size", "bold_font_size", "italics_font_size" }) text.AddThemeFontSizeOverride(font, size);
        box.AddChild(text);
        parent.AddChild(box);
        return (box, text);
    }

    public override void _Ready()
    {
        // What is written on the screen is in front of the house: a click on it is not meant for what lies behind.
        (_goalsBox, _goals) = TextBox(this, 15, 340);
        _goalsBox.MouseFilter = MouseFilterEnum.Stop;
        _goalsBox.Position = new Vector2(14, 14);

        _house = new HouseGauge { Game = _game, Hud = this, MouseFilter = MouseFilterEnum.Stop };
        _house.SetAnchorsPreset(LayoutPreset.TopRight);
        _house.Size = new Vector2(300, 214);
        _house.Position = new Vector2(-314, 14);
        AddChild(_house);

        for (int i = 0; i < _game.Party.Count; i++)
        {
            int index = i;
            var card = new MemberCard { Game = _game, Index = i, Hud = this };
            card.SetAnchorsPreset(LayoutPreset.BottomLeft);
            card.Position = new Vector2(14, -14 - 138 * (_game.Party.Count - i));
            card.Size = new Vector2(236, 132);
            card.Clicked += right => (right ? Asked : Picked)?.Invoke(index);
            AddChild(card);
            _cards.Add(card);
        }

        (_logBox, _log) = TextBox(this, 17, 720, 9);
        _logBox.MouseFilter = MouseFilterEnum.Stop;
        _logBox.SetAnchorsPreset(LayoutPreset.CenterTop);
        (_logBox.OffsetLeft, _logBox.OffsetRight, _logBox.OffsetTop, _logBox.OffsetBottom) = (-369, 369, 14, 14);

        _draw = new DrawCard { MouseFilter = MouseFilterEnum.Ignore };
        _draw.SetAnchorsPreset(LayoutPreset.CenterBottom);
        _draw.Size = new Vector2(460, 96);
        _draw.Position = new Vector2(-230, -238);
        AddChild(_draw);

        _keys = SceneKit.HudLabel(14);
        _keys.MouseFilter = MouseFilterEnum.Stop;
        _keys.SetAnchorsPreset(LayoutPreset.BottomRight);
        _keys.HorizontalAlignment = HorizontalAlignment.Right;
        _keys.GrowHorizontal = _keys.GrowVertical = GrowDirection.Begin;
        _keys.OffsetRight = _keys.OffsetLeft = -16;
        _keys.OffsetBottom = _keys.OffsetTop = -12;
        _keys.AddThemeColorOverride("font_color", new Color(0.78f, 0.86f, 0.90f));
        AddChild(_keys);

        (_hintBox, _hint) = TextBox(this, 16, 0, 8);
        _hintBox.Visible = false;

        // Over everything else, so that no card behind a sheet can be clicked.
        _veil = new ColorRect { Color = new Color(0.01f, 0.04f, 0.06f, 0.66f), Visible = false, MouseFilter = MouseFilterEnum.Stop };
        _veil.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right }) Dismissed?.Invoke();
        };
        _veil.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_veil);
        (_sheetBox, _sheet) = TextBox(this, 18, 880, 30, Gold);
        _sheetBox.SetAnchorsPreset(LayoutPreset.Center);
        _sheetBox.GrowHorizontal = _sheetBox.GrowVertical = GrowDirection.Both;
        _sheetBox.Visible = false;
    }

    /// <summary>A line about what happened, shown for a while; up to four at a time.</summary>
    public void Say(string text)
    {
        Heard?.Invoke(text);
        _lines.RemoveAll(l => l.Text == text);
        _lines.Add((text, 5 + text.Length * 0.05));
        if (_lines.Count > 4) _lines.RemoveAt(0);
    }

    /// <summary>Something the player has to see at once, also while a sheet hides the log: then it stands at the foot of the sheet.</summary>
    public void Notice(string text)
    {
        if (!SheetShown)
        {
            Say(text);
            return;
        }
        Heard?.Invoke(text);
        Lay($"{_sheetText}\n\n[center]{Tint(Bad, text)}[/center]");
    }

    /// <summary>Another game is on show: what was said in the one before does not belong to it.</summary>
    public void Forget()
    {
        _lines.Clear();
        _draw.Forget();
    }

    /// <summary>What was drawn from the bag for a test of skill.</summary>
    public void ShowDraw(TideCheck check) => _draw.Show(check);

    /// <summary>A clue has been understood: its words stay longer than what is said in passing.</summary>
    public void ShowClue(Clue clue) => Say($"{Tint(Gold, clue.Title)}: {clue.Text} {Tint(Dim, "(N: notebook)")}");

    /// <summary>Words beside the mouse: what a click there does. Empty for none. Bbcode.</summary>
    public void Hint(string text, Vector2 mouse)
    {
        _hintBox.Visible = text.Length > 0 && !SheetShown && mouse != Vector2.Zero;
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
    /// <summary>What stands on the sheet, and how many lines in the log: for scripts.</summary>
    public string SheetText => _sheet.Text;
    public int LineCount => _lines.Count;

    public void CloseSheet() => _veil.Visible = _sheetBox.Visible = false;

    private void Sheet(string text) => Lay(_sheetText = text);

    private void Lay(string text)
    {
        _sheet.Text = text;
        _veil.Visible = _sheetBox.Visible = true;
        _sheetBox.ResetSize();
        _sheetBox.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
    }

    public static string Tint(Color color, string text) => $"[color=#{color.ToHtml(false)}]{text}[/color]";
    private static string Title(string text) => $"[center][font_size=34]{Tint(Gold, text)}[/font_size][/center]\n\n";
    private static string Key(string keys) => Tint(Gold, keys);

    public void ShowIntro()
    {
        string party = string.Join("\n", _game.Party.Select(m => $"   {Tint(TideProps.PartyColors[m.Index], $"{m.Name}, {m.Profile.Role}.")} {m.Profile.Good}"));
        Sheet(Title("Low Water")
            + "Tern House stands on a rock that the sea cuts off twice a day. Nobody there has answered for a week. You cross at dusk, and behind you "
            + "the tide turns, and does not stop. [b]One of the household has called it.[/b] Find out [b]who[/b], [b]with which thing[/b], and [b]where[/b] it is bound. "
            + "Carry that thing to that place and name the one who called, and the sea goes back.\n\n" + party + "\n\n"
            + $"{Tint(Gold, "The water rises,")} floor by floor, cellar first. Shut doors hold it for a while. What it covers is lost.\n"
            + $"{Tint(Gold, "Light keeps them off.")} What comes with the sea walks only in the dark. Whoever stands in lamplight is safe, as long as the oil lasts.\n"
            + $"{Tint(Gold, "Look for clues:")} go through the furniture, read what you find. Six or seven of the ten are enough if you put them together ({Key("N")}: notebook).\n"
            + $"{Tint(Gold, "A wrong name")} makes the sea leap up. If all goes wrong: a flare on the roof calls a boat, once the reef is under water.\n\n"
            + $"Click: walk, or do what the words beside the mouse say.  Right click: everything else.  {Key("1 2 3")} choose one, {Key("4")} all: they go together.\n"
            + $"Small signs can be clicked too: a dot is something to use or go through, a star something found, a lock a jammed door.  {Key("H")} all keys.\n"
            + $"Reading the notebook and the help costs no time.\n\n[center]{Tint(Good, "Click to begin")}[/center]");
    }

    public void ShowHelp() => Sheet(Title("Help")
        + $"{Key("Left click")}  walk there, or do what the words beside the mouse say      {Key("Right click")}  everything that can be done\n"
        + $"{Key("1  2  3")}  choose Ines, Berit or Emlyn (or click them, or their cards)      {Key("4")}  all three: whoever is chosen comes along\n"
        + $"{Key("N")}  notebook: clues, and who, what and where; click a name there to cross it out or ring it\n"
        + $"{Key("L")}  light the lantern or put it out      {Key("O")}  pour in a flask of oil      {Key("G")}  set the lantern down\n"
        + $"{Key("Right click on a card")}  what this one has with them: set down, light, fill\n"
        + $"{Key("Tab")}  look at the next floor      {Key("Space")}  back to whoever is chosen      {Key("F")}  three times as fast\n"
        + $"{Key("V")}  show where it is light enough      {Key("M")}  mark everything that can be used      {Key("B")}  walls up or down\n"
        + $"{Key("Enter")}  turn by turn: end this turn      {Key("Shift+Enter")}  end the turns of all three\n"
        + $"{Key("W A S D")}  move the view   {Key("Q  E")}  turn it   {Key("Z  X")}  tilt it   {Key("Mouse wheel")}  nearer or farther\n"
        + $"{Key("P")}  pause      {Key("F5")}  quick save      {Key("F9")}  quick load      {Key("F8")}  twice: start again\n\n"
        + "Searching and reading need light. Emlyn does both in half the time and deciphers best; Ines keeps calm, dresses wounds and steadies the frightened; "
        + "Berit forces jammed doors without breaking them and wades deepest. Two together do better at any test than one, and search faster.\n"
        + "Doors stay open behind you. Shut ones hold the sea until it stands a person's height against them, and the Drowned until they have beaten them in. "
        + "Water over the knee puts out a lamp on the floor, water to the waist one in the hand. A place under deep water cannot be used any more.\n"
        + "In the dark nerve runs out, faster alone. At zero somebody runs, and comes to a moment later. Without wounds left somebody is down, and drowns if left in the water.\n\n"
        + $"[center]{Tint(Dim, $"Evening {_game.Seed}: the answer and where things lie are different every time")}\n{Tint(Good, "Click to go on")}[/center]");

    public void ShowPause() => Sheet(Title("Paused") + $"[center]{Tint(Good, "Click to go on")}[/center]");

    public void ShowEnd(TideResult r)
    {
        string List(IReadOnlyList<string> names) => names.Count == 0 ? "nobody" : string.Join(", ", names);
        string text = Title(r.Turned ? "The tide has turned" : r.Won ? "Away over the water" : "The sea has Tern House") + $"[center]{r.Reason}\n\n"
            + $"{(r.Turned ? "It was" : "It would have been")} {Tint(Gold, r.Answer.ToString())}.[/center]\n\n"
            + $"Alive: {Tint(Good, List(r.Alive))}\n" + (r.Gone.Count > 0 ? $"{(r.Won && !r.Turned ? "Left behind" : "Lost")}: {Tint(Bad, List(r.Gone))}\n" : "")
            + $"Clues: {r.Clues} of 10      Wrong names: {r.WrongNames}      Time: {r.Seconds / 60}:{r.Seconds % 60:00}\n\n";
        foreach (var (what, points) in r.Lines) text += $"   {Tint(points < 0 ? Bad : Paper, $"{points,6:+0;-0}")}   {what}\n";
        text += $"\n[center][font_size=26]{Tint(Gold, r.Won ? $"{r.Score} points: {r.Rank}" : r.Rank)}[/font_size][/center]\n\n";
        text += $"[center]{Tint(Good, "R: another evening")}      {Tint(Dim, "F9: back to the last quick save")}[/center]";
        Sheet(text);
    }

    // ---- per frame ----

    public string KeyLine { set { if (_keys.Text != value) _keys.Text = value; } }

    public override void _Process(double delta)
    {
        if (!SheetShown)
            for (int i = _lines.Count - 1; i >= 0; i--)
            {
                _lines[i] = (_lines[i].Text, _lines[i].Left - delta);
                if (_lines[i].Left <= 0) _lines.RemoveAt(i);
            }
        // The newest in white, what came before it paler.
        string log = "[center]" + string.Join("\n", _lines.Select((l, i) => i == _lines.Count - 1 ? l.Text : Tint(Dim, l.Text))) + "[/center]";
        _logBox.Visible = _lines.Count > 0 && !SheetShown;
        if (log != _logText)
        {
            _log.Text = _logText = log;
            _logBox.ResetSize();
        }
        // These go through all there is in the house: ten times a second is enough.
        if ((_refreshIn -= delta) > 0) return;
        _refreshIn = 0.1;
        UpdateGoals();
        _house.QueueRedraw();
        foreach (var card in _cards) card.QueueRedraw();
    }

    /// <summary>
    /// What somebody who plays for the first time would want to be told just now; null if nothing. It says what can be done
    /// and why, not what the answer is.
    /// </summary>
    private string? Advice()
    {
        var able = _game.Able.ToList();
        if (able.Count == 0) return null;
        bool Inside(Member m) => _game.World.Zones.Contains("house", m.Agent.Cell);
        if (!able.Any(Inside)) return _game.Seconds < 60 ? "Go in by the front door: click the floor behind it" : null;
        if (_game.Party.FirstOrDefault(m => m.State == MemberState.Down && m.CarriedBy < 0) is { } down) return $"{down.First} is down: click on {down.First} to help, before the water comes";
        if (_game.Sim.Mode == Sim.TimeMode.TurnBased) return able.All(m => _game.IsLit(m.Agent.Cell)) ? "In the light they cannot touch you. Enter ends the turn" : "Into the light, or away from them: L lights a lantern. Enter ends the turn";
        var lamps = able.Select(m => (Who: m, Lamp: _game.LampOf(m))).Where(l => l.Lamp != null).ToList();
        if (lamps.Where(l => l.Lamp!.IsOn && TideGame.OilIn(l.Lamp) < 30).Select(l => l.Who).FirstOrDefault() is { } low)
            return _game.Flasks > 0 ? $"{low.First}'s lantern burns low: O pours in a flask of oil" : $"{low.First}'s lantern burns low and there is no oil: look for a can, or light a lamp on a wall";
        if (able.FirstOrDefault(m => Inside(m) && !_game.IsLit(m.Agent.Cell)) is { } dark)
            return $"{dark.First} stands in the dark and loses nerve: stay by a lantern, or light one (L)";
        int done = _game.World.Entities.All.Count(e => e.Get(TideKeys.Searched).AsBool) + _game.Known.Count();
        if (done == 0) return _game.SeaLevel < 1.9 ? "The cellar goes under first, so look there first: click the marked door" : "Click on furniture to search it, and on what you find to read it";
        if (_game.Known.Count() is > 0 and < 4 && _game.SeaLevel < 4 && _game.Party.All(m => m.Agent.Cell.Y >= 4) && _game.Find("cellar_door").IsOpen && _game.SeaLevel > 2)
            return "The sea comes up the cellar stairs next. A shut cellar door holds it for a while";
        return null;
    }

    private void UpdateGoals()
    {
        int clues = _game.Known.Count(), lost = _game.CluesLost;
        string text = _game.Ebbing ? Tint(Good, "The tide has turned.")
            : _game.BoatIn is { } left ? Tint(Gold, $"The boat comes in {(int)left / 60}:{(int)left % 60:00}. Everybody to the roof!")
            : $"{Tint(Gold, "•")} {(clues < 6 ? "Search the house for clues" : "Work out the answer (N), bring the thing to its place and name the one who called")}\n"
            + (Advice() is { } advice ? $"{Tint(Sea, "•")} {advice}\n" : "")
            + $"{Tint(Dim, "Clues")} {clues} of 10{(lost > 0 ? Tint(Bad, $", {lost} lost to the sea") : "")}      {Tint(Dim, "Oil")} {_game.Flasks} {(_game.Flasks == 1 ? "flask" : "flasks")}"
            + (_game.SeaLevel >= TideGame.BoatFrom && !_game.FlareFired ? "\n" + Tint(Dim, "A flare from the roof would bring a boat now") : "");
        if (text == _goalsText) return;
        _goalsText = text;
        _goals.Text = text;
        _goalsBox.ResetSize();
    }
}
