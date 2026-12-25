using System;
using System.Collections.Generic;
using System.Linq;
using Brigade;
using Godot;

/// <summary>
/// Everything written on the screen of "Hold the Stairs": who is thought to be inside, the state of the house and the water, the
/// four cards of the crew, what just happened, and what a click would do. It reads the game and changes nothing. The big
/// sheets are in BrigadeSheets.cs.
/// </summary>
public partial class BrigadeHud : Control
{
    public static readonly Color Ink = new(0.05f, 0.05f, 0.08f, 0.84f), Paper = new(0.94f, 0.92f, 0.86f), Dim = new(0.64f, 0.65f, 0.70f);
    public static readonly Color Good = new(0.52f, 0.90f, 0.56f), Gold = new(1f, 0.80f, 0.36f), Bad = new(1f, 0.42f, 0.32f), Water = new(0.45f, 0.75f, 1f);

    private BrigadeGame _game = null!;
    private RichTextLabel _list = null!, _log = null!, _hint = null!;
    private PanelContainer _listBox = null!, _logBox = null!, _hintBox = null!;
    private Label _keys = null!;
    private PanelContainer _adviceBox = null!;
    private RichTextLabel _advice = null!;
    private string _adviceText = "";
    private StateBar _state = null!;
    private readonly List<CrewCard> _cards = new();
    private readonly List<(string Text, bool Bad, double Until)> _lines = new();
    private string _listText = "", _logText = "", _hintText = "";
    private double _time;

    /// <summary>A card was clicked.</summary>
    public event Action<int>? Picked;
    /// <summary>Is somebody of the crew among those who get the orders?</summary>
    public Func<int, bool> Selected { get; set; } = _ => false;
    /// <summary>"PAUSED", "SLOW", or "".</summary>
    public string Pace { get; set; } = "";
    /// <summary>Nothing but the sheet is shown while one is open.</summary>
    public bool Quiet { get; set; }

    public static BrigadeHud Create(BrigadeGame game)
    {
        var hud = new BrigadeHud { _game = game, Name = "BrigadeHud", MouseFilter = MouseFilterEnum.Ignore };
        hud.SetAnchorsPreset(LayoutPreset.FullRect);
        return hud;
    }

    public static StyleBoxFlat Panel(Color color, int margin = 12, Color? border = null)
    {
        var box = new StyleBoxFlat { BgColor = color };
        box.SetCornerRadiusAll(7);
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
        foreach (string font in new[] { "normal_font_size", "bold_font_size" }) text.AddThemeFontSizeOverride(font, size);
        box.AddChild(text);
        parent.AddChild(box);
        return (box, text);
    }

    public static string Tint(Color color, string text) => $"[color=#{color.ToHtml(false)}]{text}[/color]";

    public override void _Ready()
    {
        (_listBox, _list) = TextBox(this, 14, 300);
        _listBox.Position = new Vector2(14, 14);

        _state = new StateBar { Game = _game, Hud = this, MouseFilter = MouseFilterEnum.Ignore };
        _state.SetAnchorsPreset(LayoutPreset.CenterTop);
        _state.Position = new Vector2(-250, 12);
        _state.Size = new Vector2(500, 66);
        AddChild(_state);

        for (int i = 0; i < 4; i++)
        {
            int index = i;
            var card = new CrewCard { Game = _game, Index = i, Hud = this };
            card.SetAnchorsPreset(LayoutPreset.CenterBottom);
            card.Position = new Vector2(-436 + 220 * i, -126);
            card.Size = new Vector2(212, 114);
            card.Clicked += () => Picked?.Invoke(index);
            AddChild(card);
            _cards.Add(card);
        }

        (_logBox, _log) = TextBox(this, 14, 340, 9);
        _logBox.SetAnchorsPreset(LayoutPreset.TopRight);
        _logBox.GrowHorizontal = GrowDirection.Begin;
        _logBox.OffsetLeft = _logBox.OffsetRight = -14;
        _logBox.OffsetTop = 14;

        _keys = SceneKit.HudLabel(13);
        _keys.SetAnchorsPreset(LayoutPreset.BottomRight);
        _keys.HorizontalAlignment = HorizontalAlignment.Right;
        _keys.GrowHorizontal = GrowDirection.Begin;
        _keys.GrowVertical = GrowDirection.Begin;
        _keys.OffsetRight = _keys.OffsetLeft = -16;
        _keys.OffsetBottom = _keys.OffsetTop = -12;
        _keys.AddThemeColorOverride("font_color", new Color(0.80f, 0.81f, 0.86f));
        AddChild(_keys);

        (_adviceBox, _advice) = TextBox(this, 16, 0, 10, Gold with { A = 0.55f });
        _adviceBox.GrowHorizontal = GrowDirection.Both;
        _adviceBox.GrowVertical = GrowDirection.Begin;
        _adviceBox.Visible = false;

        (_hintBox, _hint) = TextBox(this, 15, 0, 8);
    }

    /// <summary>A line about what happened, shown for a while.</summary>
    public void Say(string text, bool bad = false)
    {
        _lines.RemoveAll(l => l.Text == text);
        _lines.Add((text, bad, _time + 9 + text.Length * 0.05));
        if (_lines.Count > 6) _lines.RemoveAt(0);
    }

    public void ForgetLines() => _lines.Clear();

    /// <summary>Words beside the mouse: what a click there does. Empty for none. Bbcode.</summary>
    public void Hint(string text, Vector2 mouse)
    {
        _hintBox.Visible = text.Length > 0 && !Quiet;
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

    /// <summary>What to do next, above the cards of the crew. Bbcode, empty for none.</summary>
    public string Advice
    {
        set
        {
            _adviceBox.Visible = value.Length > 0 && !Quiet;
            if (value == _adviceText) return;
            _advice.Text = _adviceText = value;
            _adviceBox.ResetSize();
            _adviceBox.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterBottom, LayoutPresetMode.KeepSize);
            _adviceBox.OffsetTop -= 138;
            _adviceBox.OffsetBottom -= 138;
        }
    }

    public string KeyLine { set { if (_keys.Text != value) _keys.Text = value; } }

    public override void _Process(double delta)
    {
        _time += delta;
        _listBox.Visible = _state.Visible = _keys.Visible = !Quiet;
        foreach (var card in _cards)
        {
            card.Visible = !Quiet;
            card.QueueRedraw();
        }
        _state.QueueRedraw();
        UpdateLog();
        UpdateList();
    }

    private void UpdateLog()
    {
        _lines.RemoveAll(l => l.Until < _time);
        _logBox.Visible = _lines.Count > 0; // over a sheet as well: that there is no save has to be seen
        string text = string.Join("\n", _lines.Select((l, i) => Tint(l.Bad ? Bad : i == _lines.Count - 1 ? Paper : Dim, l.Text)));
        if (text == _logText) return;
        _log.Text = _logText = text;
        _logBox.ResetSize();
        _logBox.SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight, LayoutPresetMode.KeepSize, 14);
    }

    /// <summary>Who is thought to be in there: what was said in the street, and what the crew has found out since.</summary>
    private void UpdateList()
    {
        string text = Tint(Gold, "IT BEGAN IN THE") + $" {Tint(Bad, BrigadeSheets.Burning(_game))}\n\n{Tint(Gold, "IN THE HOUSE")}\n";
        var flats = _game.Setup.Words.Where(w => w.Count > 0).Select(w => w.Flat).Concat(_game.Residents.Where(r => r.Found || r.Reported).Select(r => r.Flat))
            .Distinct().OrderByDescending(f => f, StringComparer.Ordinal);
        foreach (string flat in flats)
        {
            var known = _game.Residents.Where(r => r.Flat == flat && (r.Found || r.Reported)).ToList();
            int said = _game.Setup.Words.Where(w => w.Flat == flat).Sum(w => w.Count);
            int searched = _game.Searched.Count(r => r.StartsWith(flat, StringComparison.Ordinal));
            bool through = searched >= 3 && !_game.StillInside.Any(k => k.Flat == flat);
            text += $"{Tint(through ? Dim : Paper, $"{_game.Setup.Families[flat]}, {CallSetup.FlatLabel(flat)}")} {Tint(searched >= 3 ? Good : Dim, searched >= 3 ? "searched" : searched > 0 ? $"{searched} of 3 rooms" : "")}\n";
            foreach (var p in known) text += $"   {Tint(Tone(p), $"{p.Name}: {Word(p)}")}\n";
            if (said > known.Count && !through) text += $"   {Tint(Gold, $"{(known.Count > 0 ? "still " : "")}{said - known.Count} said to be there")}\n";
        }
        int rooms = _game.World.Zones.All.Count(z => z.HasTag("room"));
        text += Tint(Dim, $"{_game.Residents.Count(r => r.State == PersonState.Safe)} out, {_game.Searched.Count} of {rooms} rooms searched");
        if (text == _listText) return;
        _list.Text = _listText = text;
        _listBox.ResetSize();

        static Color Tone(Person p) => p.OnlySaid ? Gold : p.State switch { PersonState.Safe => Good, PersonState.Dead => Dim, PersonState.Down => Bad, PersonState.Carried => Water, _ => p.Leader >= 0 ? Water : Gold };
    }

    private string Word(Person p) => p.State switch
    {
        _ when p.OnlySaid => p.SaidAt is { } said ? $"said to be in there, {_game.PlaceLabel(said).Split(',')[0]}" : "missing, not where they were said to be",
        PersonState.Safe => "safe",
        PersonState.Dead => "dead",
        PersonState.Carried => $"carried by {_game.People[p.Leader].Name}",
        _ when p.Leader >= 0 => $"with {_game.People[p.Leader].Name}",
        PersonState.Down => $"unconscious, {_game.PlaceLabel(p.Cell).Split(',')[0]}",
        _ => _game.PlaceLabel(p.Cell).Split(',')[0],
    };

    /// <summary>Time, how much of the house stands, and the water.</summary>
    private partial class StateBar : Control
    {
        public required BrigadeGame Game;
        public required BrigadeHud Hud;

        public override void _Draw()
        {
            var font = GetThemeDefaultFont();
            DrawStyleBox(Panel(Ink), new Rect2(Vector2.Zero, Size));
            int s = (int)Game.Seconds;
            DrawString(font, new Vector2(16, 30), $"{s / 60}:{s % 60:00}", fontSize: 24, modulate: Paper);
            if (Hud.Pace.Length > 0) DrawString(font, new Vector2(16, 54), Hud.Pace, fontSize: 14, modulate: Gold);
            Bar(100, "HOUSE", $"{Game.Standing}% stands", (Game.Standing - BrigadeGame.LostBelow) / (100f - BrigadeGame.LostBelow), Game.Standing > 80 ? Good : Game.Standing > 60 ? Gold : Bad);
            string water = Game.OnHydrant ? "hydrant" : $"tank {Game.Tank:0} s";
            Bar(300, "WATER", $"{water}, hose {Game.HoseUsed:0} of {Game.Call.Hose} m", Game.OnHydrant ? 1 : (float)(Game.Tank / Game.Call.Tank), Game.OnHydrant || Game.Tank > 15 ? Water : Bad);

            void Bar(float x, string name, string text, float part, Color color)
            {
                DrawString(font, new Vector2(x, 24), name, fontSize: 13, modulate: Dim);
                DrawRect(new Rect2(x, 31, 180, 9), new Color(1, 1, 1, 0.11f));
                DrawRect(new Rect2(x, 31, 180 * Mathf.Clamp(part, 0, 1), 9), color);
                DrawString(font, new Vector2(x, 56), text, fontSize: 13, modulate: Paper);
            }
        }
    }

    /// <summary>One of the crew: who, how they are, what they are at, what they have in their arms.</summary>
    private partial class CrewCard : Control
    {
        public required BrigadeGame Game;
        public required BrigadeHud Hud;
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
            var who = Game.People[Index];
            var font = GetThemeDefaultFont();
            var color = BrigadeProps.CrewColors[Index];
            bool selected = Hud.Selected(Index), out_ = !who.OnFeet;
            DrawStyleBox(Panel(selected ? new Color(0.14f, 0.15f, 0.22f, 0.95f) : Ink, border: selected ? color : new Color(1, 1, 1, 0.08f)), new Rect2(Vector2.Zero, Size));
            DrawCircle(new Vector2(21, 21), 11, out_ ? Dim : color);
            DrawString(font, new Vector2(17, 27), $"{Index + 1}", fontSize: 15, modulate: new Color(0.05f, 0.06f, 0.1f));
            DrawString(font, new Vector2(39, 21), who.Name, fontSize: 17, modulate: out_ ? Dim : Paper);
            DrawString(font, new Vector2(39, 35), who.Profile!.Trade, fontSize: 11, modulate: Dim);
            string marks = (who.Crawls ? "crawls  " : "") + (who.ShutsDoors ? "" : "leaves doors open");
            DrawString(font, new Vector2(92, 21), marks, HorizontalAlignment.Right, Size.X - 104, 11, Gold);
            if (out_)
            {
                DrawString(font, new Vector2(14, 68), who.State == PersonState.Dead ? "DEAD" : who.State == PersonState.Carried ? "CARRIED OUT" : "DOWN! Get them out", fontSize: 17, modulate: Bad);
                return;
            }
            int health = Game.Health(who), breath = Game.Breath(who), mask = Game.Mask(who);
            Bar(44, "health", health / 100f, health > 60 ? Good : health > 30 ? Gold : Bad);
            Bar(59, "breath", breath / 100f, breath > 40 ? Water : Bad);
            if (who.Profile.Mask > 0) Bar(74, "mask", mask / (float)who.Profile.Mask, new Color(0.80f, 0.72f, 1f));
            DrawString(font, new Vector2(12, who.Profile.Mask > 0 ? 100 : 92), Doing(who), HorizontalAlignment.Left, Size.X - 20, 13, who.Task.Kind == TaskKind.None && who.Way.Count == 0 ? Dim : Paper);
            if (who.Busy > 0 && who.BusyOf > 0) DrawRect(new Rect2(0, Size.Y - 4, Size.X * (1 - who.Busy / (float)who.BusyOf), 4), color);

            void Bar(float y, string name, float part, Color tone)
            {
                DrawString(font, new Vector2(12, y + 9), name, fontSize: 11, modulate: Dim);
                DrawRect(new Rect2(56, y + 1, Size.X - 68, 8), new Color(1, 1, 1, 0.11f));
                DrawRect(new Rect2(56, y + 1, (Size.X - 68) * Mathf.Clamp(part, 0, 1), 8), tone);
            }
        }

        private string Doing(Person p)
        {
            if (p.Carrying >= 0) return $"carries {Game.People[p.Carrying].Name}";
            if (Game.Residents.FirstOrDefault(r => r.Leader == p.Id) is { } led) return $"leads {led.Name}";
            bool there = p.Way.Count == 0;
            string doing = p.Task.Kind switch
            {
                TaskKind.Go => "on the way",
                TaskKind.Search => there ? "searching the room ..." : "going to search",
                TaskKind.Take => $"going for {Game.People[p.Task.Target].Name}",
                TaskKind.Force => there ? "breaking it open ..." : "going to break it open",
                TaskKind.Hydrant => there ? "at the hydrant ..." : "to the hydrant",
                TaskKind.Hatch => there ? "opening the hatch ..." : "to the hatch",
                TaskKind.Cut => there ? "cutting ..." : "going to cut",
                TaskKind.Help => "helps with the hose",
                TaskKind.None => Game.Outside(p.Cell) ? "waits in the street" : "waits",
                _ => "at it",
            };
            if (Game.Holder == p) return Game.Spraying ? "WATER!" : p.Task.Kind == TaskKind.Go ? "brings the hose" : "has the nozzle";
            return doing;
        }
    }
}
