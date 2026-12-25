using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;
using Sim.Scenarios;
using Tomb;

/// <summary>What stands on the screen in the tomb: the two with their wounds and what they weigh, the time, what was said, advice, a hint at the mouse, and a sheet at the start and the end.</summary>
public sealed partial class TombHud : Control
{
    private const float SaySeconds = 8, CardWide = 270, CardHigh = 96;
    private static readonly Color Ink = new(0.13f, 0.09f, 0.06f, 0.86f), Pale = new(0.98f, 0.94f, 0.86f), Dim = new(0.76f, 0.70f, 0.60f), Heart = new(0.95f, 0.30f, 0.26f), Gold = new(1f, 0.82f, 0.36f), Warn = new(1f, 0.52f, 0.36f);

    private TombGame _game = null!;
    private readonly List<(string Text, double Until)> _said = new();
    private readonly RichTextLabel _hint = new() { BbcodeEnabled = true, FitContent = true, AutowrapMode = TextServer.AutowrapMode.Off, MouseFilter = MouseFilterEnum.Ignore, Visible = false };
    private readonly List<Control> _cards = new();
    private readonly Panel _next = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _advice = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = MouseFilterEnum.Ignore, Position = new Vector2(12, 27) };
    private readonly Label _keys = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly Control _sheet = new() { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
    private (string Title, Color Paint, List<(string Left, string Right)> Lines, string Foot) _page = ("", Colors.White, new(), "");
    private double _now;
    private readonly (int Hearts, double Until)[] _hurt = new (int, double)[2];

    /// <summary>Show what the player could try next.</summary>
    public bool Advises { get; set; } = true;
    public Func<int, bool> Selected { get; set; } = _ => false;
    public event Action<int>? Picked;
    public event Action<int, Entity>? DropAsked;
    public bool Paused { get; set; }
    /// <summary>The line said last, for scripts.</summary>
    public string LastSaid { get; private set; } = "";
    /// <summary>A sheet lies over the game, which waits.</summary>
    public bool SheetShown => _sheet.Visible;

    public static TombHud Create(TombGame game)
    {
        var hud = new TombHud { Name = "Hud", _game = game, MouseFilter = MouseFilterEnum.Ignore };
        hud.SetAnchorsPreset(LayoutPreset.FullRect);
        foreach (var who in game.Party)
        {
            var card = new Control { Position = new Vector2(16, 16 + who.Index * (CardHigh + 8)), Size = new Vector2(CardWide, CardHigh), MouseFilter = MouseFilterEnum.Stop, TooltipText = $"{who.Profile.Good}\nClick: choose {who.Name}. Click on a thing carried: put it down." };
            card.Draw += () => hud.DrawCard(card, who);
            card.GuiInput += e =>
            {
                if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click) return;
                if (hud.ItemAt(who, click.Position) is { } item) hud.DropAsked?.Invoke(who.Index, item);
                else hud.Picked?.Invoke(who.Index);
            };
            hud._cards.Add(card);
            hud.AddChild(card);
        }
        hud._next.Position = new Vector2(16, 24 + 2 * (CardHigh + 8));
        hud._next.AddThemeStyleboxOverride("panel", Box(Ink, 9, 0));
        var title = new Label { Text = "What next?   (H hides this)", Position = new Vector2(12, 6), MouseFilter = MouseFilterEnum.Ignore };
        title.AddThemeFontSizeOverride("font_size", 13);
        title.AddThemeColorOverride("font_color", Gold);
        hud._advice.AddThemeFontSizeOverride("font_size", 15);
        hud._advice.AddThemeColorOverride("font_color", Pale);
        hud._next.AddChild(title);
        hud._next.AddChild(hud._advice);
        hud.AddChild(hud._next);
        hud._keys.Text = "Click: walk, use   Right click: all choices   1, 2, 3: Nessa, Bo, both   R: run   X: drop the heaviest   P: pause   F1: help";
        hud._keys.AddThemeFontSizeOverride("font_size", 15);
        hud._keys.AddThemeColorOverride("font_color", Pale);
        hud._keys.AddThemeStyleboxOverride("normal", Box(Ink with { A = 0.7f }, 7, 8));
        hud.AddChild(hud._keys);
        hud._hint.AddThemeStyleboxOverride("normal", Box(Ink, 7, 8));
        hud._hint.AddThemeColorOverride("default_color", Pale);
        hud.AddChild(hud._hint);
        hud._sheet.SetAnchorsPreset(LayoutPreset.FullRect);
        hud._sheet.Draw += hud.DrawSheet;
        hud.AddChild(hud._sheet);
        return hud;
    }

    public void Say(string text)
    {
        LastSaid = text;
        _said.Add((text, _now + SaySeconds));
        if (_said.Count > 4) _said.RemoveAt(0);
    }

    public void Hint(string text, Vector2 at)
    {
        _hint.Visible = text.Length > 0;
        if (!_hint.Visible) return;
        if (_hint.Text != text)
        {
            _hint.Text = text;
            _hint.ResetSize();
        }
        var size = GetViewportRect().Size;
        _hint.Position = new Vector2(Mathf.Min(at.X + 18, size.X - _hint.Size.X - 8), Mathf.Min(at.Y + 18, size.Y - _hint.Size.Y - 8)).Round();
    }

    // ---- the sheet ----

    public void ShowIntro()
    {
        if (_game.Over) return;
        _page = ("The Tomb of the Weighing Queen", Gold, new()
        {
            ("She weighed everybody who came before her. Her tomb still does.", ""),
            ("", ""),
            ("Bring the Queen's Heart to the camel before dusk, and what else you can carry.", ""),
            ("Every plate, shelf and pedestal in there is a scale. Whoever takes something away", ""),
            ("had better leave the same weight in its place.", ""),
            ("", ""),
            ("Nessa, 50 kg", "sees loose slabs if she walks, wedges them, carries 24 kg"),
            ("Bo, 90 kg", "carries 64 kg, a granite block too, lifts shut gates"),
            ("", ""),
            ("Click", "walk, take, use: what a click does is said at the mouse"),
            ("Right click", "all choices; on a person: hand over, put down"),
            ("1, 2, 3", "Nessa, Bo, both"),
            ("R, X", "run or walk; drop the heaviest thing"),
            ("Arrows, Q E, wheel", "look about;  C: to the chosen one;  B: walls"),
            ("F5, F9, F8", "save, load, begin again;  P: pause;  H: advice"),
        }, "Click to begin");
        ShowSheet();
    }

    public void ShowEnd()
    {
        if (_game.Result is not { } result) return;
        var lines = new List<(string, string)> { (result.Reason, ""), ("", "") };
        foreach (var (what, points) in result.Lines) lines.Add((char.ToUpper(what[0]) + what[1..], points.ToString("+0;-0")));
        if (result.Won) lines.Add(("Together", result.Score.ToString()));
        lines.Add(("", ""));
        lines.Add((result.Rank, ""));
        lines.Add(($"Home: {(result.Home.Count > 0 ? string.Join(", ", result.Home) : "nobody")}{(result.Lost.Count > 0 ? $"     Lost: {string.Join(", ", result.Lost)}" : "")}", ""));
        _page = (result.Won ? "Home before dark" : "The tomb keeps it", result.Won ? Gold : Warn, lines, "F8: once more     F9: back to the last save");
        ShowSheet();
    }

    private void ShowSheet()
    {
        _sheet.Visible = true;
        _sheet.QueueRedraw();
    }

    public void CloseSheet() => _sheet.Visible = false;

    private void DrawSheet()
    {
        var font = ThemeDB.FallbackFont;
        var size = GetViewportRect().Size;
        const float wide = 760, row = 25;
        float high = 118 + _page.Lines.Count * row + 40;
        var at = ((size - new Vector2(wide, high)) / 2).Round();
        _sheet.DrawRect(new Rect2(Vector2.Zero, size), new Color(0.05f, 0.03f, 0.02f, 0.45f));
        _sheet.DrawStyleBox(Box(Ink with { A = 0.95f }, 16, 0), new Rect2(at, new Vector2(wide, high)));
        _sheet.DrawString(font, at + new Vector2(36, 62), _page.Title, fontSize: 36, modulate: _page.Paint);
        float y = at.Y + 104;
        foreach (var (left, right) in _page.Lines)
        {
            _sheet.DrawString(font, new Vector2(at.X + 36, y), left, fontSize: 17, modulate: right.Length > 0 ? Gold : Pale);
            _sheet.DrawString(font, new Vector2(at.X + 246, y), right, fontSize: 17, modulate: Pale);
            y += row;
        }
        _sheet.DrawString(font, new Vector2(at.X + 36, y + 12), _page.Foot, fontSize: 16, modulate: Dim);
    }

    // ---- per frame ----

    public override void _Process(double delta)
    {
        _now += delta;
        _said.RemoveAll(s => s.Until <= _now);
        _keys.ResetSize();
        _keys.Position = new Vector2(16, GetViewportRect().Size.Y - _keys.Size.Y - 14);
        string advice = Advises && !SheetShown ? _game.Advice().Text : "";
        _next.Visible = advice.Length > 0;
        if (_next.Visible)
        {
            _advice.Text = advice;
            _advice.Size = new Vector2(CardWide - 24, 0);
            _next.Size = new Vector2(CardWide, 27 + _advice.GetCombinedMinimumSize().Y + 10);
        }
        foreach (var who in _game.Party)
        {
            ref var h = ref _hurt[who.Index];
            h = (who.Hearts, who.Hearts < h.Hearts ? _now + 1.2 : h.Until);
        }
        foreach (var card in _cards) card.QueueRedraw();
        QueueRedraw();
    }

    public override void _Draw()
    {
        var font = ThemeDB.FallbackFont;
        var size = GetViewportRect().Size;
        float y = 22;
        foreach (var (text, until) in _said)
        {
            float alpha = Mathf.Clamp((float)(until - _now), 0, 1);
            float wide = font.GetStringSize(text, fontSize: 16).X;
            var box = new Rect2(Mathf.Round(Mathf.Clamp((size.X - wide) / 2 - 12, CardWide + 28, Mathf.Max(CardWide + 28, size.X - wide - 32))), y, wide + 24, 27);
            if (box.Position.X + box.Size.X > size.X - 250) box.Position = new Vector2(CardWide + 28, y + 0);
            DrawStyleBox(Box(Ink with { A = Ink.A * alpha }, 7, 0), box);
            DrawString(font, box.Position + new Vector2(12, 19), text, fontSize: 16, modulate: Pale with { A = alpha });
            y += 31;
        }
        DrawGoals(font, size);
        if (Paused) Banner(font, "Paused   -   P: go on", size.Y * 0.72f, Gold);
        else if (_game.Closing) Banner(font, $"The entrance closes in {Math.Ceiling(_game.UntilClosed):0} s", size.Y * 0.80f, _game.UntilClosed < 20 && _now % 0.6 < 0.3 ? Pale : Warn);
    }

    private void Banner(Font font, string text, float y, Color color)
    {
        float broad = font.GetStringSize(text, fontSize: 26).X;
        var place = new Vector2(Mathf.Round((GetViewportRect().Size.X - broad) / 2), y);
        DrawStyleBox(Box(Ink, 9, 0), new Rect2(place - new Vector2(20, 32), new Vector2(broad + 40, 48)));
        DrawString(font, place, text, fontSize: 26, modulate: color);
    }

    private void DrawGoals(Font font, Vector2 size)
    {
        const float wide = 236;
        var loot = _game.World.Entities.All.Where(e => TombGame.IsLoot(e) && _game.Aboard(e)).ToList();
        var goals = _game.Story.Objectives.All.ToList();
        var at = new Vector2(size.X - wide - 16, 16);
        DrawStyleBox(Box(Ink, 9, 0), new Rect2(at, new Vector2(wide, 62 + goals.Count * 21)));
        int left = (int)Math.Ceiling(_game.UntilDusk);
        DrawString(font, at + new Vector2(14, 24), $"Dusk in {left / 60}:{left % 60:00}", fontSize: 17, modulate: left < 120 ? Warn : Gold);
        float y = at.Y + 47;
        foreach (var goal in goals)
        {
            bool done = goal.State == ObjectiveState.Done;
            DrawString(font, new Vector2(at.X + 14, y), $"{(done ? "+" : "-")} {Short(goal.Name)}", fontSize: 14, modulate: done ? Dim : Pale);
            y += 21;
        }
        DrawString(font, new Vector2(at.X + 14, y), $"On the camel: {loot.Sum(e => e.Get(TombKeys.Worth).AsNumber):0} points", fontSize: 14, modulate: Pale);
    }

    private static string Short(string goal) => goal switch { "open_gate" => "Open the stone gate", "take_heart" => "Take the Queen's Heart", _ => "Bring it to the camel" };

    // ---- the cards ----

    private const float ItemsY = 70;

    private IEnumerable<(Entity Item, Rect2 Box, string Text)> ItemsOf(Explorer who)
    {
        var font = ThemeDB.FallbackFont;
        float x = 12;
        foreach (var item in _game.Carried(who))
        {
            string text = $"{Brief(item)} {_game.World.Entities.WeightOf(item):0}";
            float wide = font.GetStringSize(text, fontSize: 12).X + 12;
            yield return (item, new Rect2(x, ItemsY, wide, 20), text);
            x += wide + 4;
        }
    }

    private static string Brief(Entity item) => item.Def.Name switch { TombDefs.Heart => "Heart", TombDefs.Sandbag => "sand", TombDefs.GoldBar => "gold", _ => item.Def.Name };

    private Entity? ItemAt(Explorer who, Vector2 at) => who.Down ? null : ItemsOf(who).FirstOrDefault(i => i.Box.HasPoint(at)).Item;

    private void DrawCard(Control card, Explorer who)
    {
        var font = ThemeDB.FallbackFont;
        var color = TombMain.PartyColors[who.Index];
        var style = Box(Ink, 9, 0);
        if (Selected(who.Index))
        {
            style.BorderColor = color;
            style.SetBorderWidthAll(2);
        }
        style.BgColor = Ink.Lerp(Heart, 0.75f * Mathf.Clamp((float)(_hurt[who.Index].Until - _now), 0, 1));
        card.DrawStyleBox(style, new Rect2(Vector2.Zero, card.Size));
        card.DrawCircle(new Vector2(29, 31), 17, who.Down ? color.Darkened(0.6f) : color, antialiased: true);
        card.DrawString(font, new Vector2(23, 38), who.Name[..1], fontSize: 19, modulate: Ink with { A = 1 });
        card.DrawString(font, new Vector2(56, 25), who.Down ? $"{who.Name} is lost" : who.Name, fontSize: 16, modulate: Pale);
        if (who.Down) return;
        for (int i = 0; i < Explorer.MaxHearts; i++) DrawHeart(card, new Vector2(120 + i * 18, 20), i < who.Hearts ? Heart : new Color(1, 1, 1, 0.16f));
        string state = who.Chokes ? "NO AIR" : who.Running ? "runs" : "";
        card.DrawString(font, new Vector2(CardWide - 62, 25), state, fontSize: 14, modulate: who.Chokes ? Warn : Dim);
        // What every plate feels, in the largest letters of all.
        string sum = who.Load > 0 ? $"{who.Profile.Body:0} + {who.Load:0} = " : "";
        card.DrawString(font, new Vector2(56, 50), sum, fontSize: 15, modulate: Dim);
        card.DrawString(font, new Vector2(56 + font.GetStringSize(sum, fontSize: 15).X, 51), $"{who.Weight:0} kg", fontSize: 21, modulate: Gold);
        var bar = new Rect2(56, 58, CardWide - 70, 5);
        card.DrawRect(bar, new Color(1, 1, 1, 0.14f));
        card.DrawRect(bar with { Size = new Vector2(bar.Size.X * (float)Math.Min(1, who.Load / who.Profile.Carries), 5) }, color);
        foreach (var (item, box, text) in ItemsOf(who))
        {
            card.DrawStyleBox(Box(TombGame.IsLoot(item) ? new Color(0.50f, 0.36f, 0.10f) : new Color(0.34f, 0.28f, 0.22f), 5, 0), box);
            card.DrawString(font, box.Position + new Vector2(6, 14), text, fontSize: 12, modulate: Pale);
        }
    }

    private static void DrawHeart(Control on, Vector2 at, Color color)
    {
        on.DrawCircle(at + new Vector2(-3, -2), 3.8f, color, antialiased: true);
        on.DrawCircle(at + new Vector2(3, -2), 3.8f, color, antialiased: true);
        on.DrawColoredPolygon(new[] { at + new Vector2(-6.5f, -0.4f), at + new Vector2(6.5f, -0.4f), at + new Vector2(0, 6.8f) }, color);
    }

    private static StyleBoxFlat Box(Color color, int radius, float margin)
    {
        var box = new StyleBoxFlat { BgColor = color, AntiAliasing = true };
        box.SetCornerRadiusAll(radius);
        box.SetContentMarginAll(margin);
        return box;
    }
}
