using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Temple;

/// <summary>What stands on the screen in the temple of traps: the two with their hearts and stones, what was said last, the keys, and a hint at the mouse.</summary>
public sealed partial class TempleHud : Control
{
    private const float SaySeconds = 7;
    private static readonly Color Ink = new(0.13f, 0.09f, 0.06f, 0.84f), Pale = new(0.98f, 0.94f, 0.86f), Heart = new(0.95f, 0.30f, 0.26f), Gold = new(1f, 0.82f, 0.36f);

    private TempleGame _game = null!;
    private readonly List<(string Text, double Until)> _said = new();
    private readonly Label _keys = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly RichTextLabel _hint = new() { BbcodeEnabled = true, FitContent = true, AutowrapMode = TextServer.AutowrapMode.Off, MouseFilter = MouseFilterEnum.Ignore, Visible = false };
    private readonly List<Control> _cards = new();
    private readonly Panel _next = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _advice = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = MouseFilterEnum.Ignore, Position = new Vector2(12, 27) };
    private double _now;
    /// <summary>For each of the two: hearts when last looked, and until when the card is lit because one was lost.</summary>
    private readonly (int Hearts, double Until)[] _hurt = new (int, double)[2];
    /// <summary>Show what the player could try next.</summary>
    public bool Advises { get; set; } = true;

    public Func<int, bool> Selected { get; set; } = _ => false;
    public event Action<int>? Picked;
    public string KeyLine { set => _keys.Text = value; }
    /// <summary>Said in the middle of the screen for as long as it is so.</summary>
    public bool Paused { get; set; }
    /// <summary>The line said last, for scripts.</summary>
    public string LastSaid { get; private set; } = "";

    public static TempleHud Create(TempleGame game)
    {
        var hud = new TempleHud { Name = "Hud", _game = game, MouseFilter = MouseFilterEnum.Ignore };
        hud.SetAnchorsPreset(LayoutPreset.FullRect);
        foreach (var who in game.Party)
        {
            var card = new Control { Position = new Vector2(16, 16 + who.Index * 66), Size = new Vector2(236, 58), MouseFilter = MouseFilterEnum.Stop, TooltipText = $"Click: choose {who.Name}. Stones are for throwing (T), at a wire or a jar." };
            card.Draw += () => hud.DrawCard(card, who);
            card.GuiInput += e =>
            {
                if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) hud.Picked?.Invoke(who.Index);
            };
            hud._cards.Add(card);
            hud.AddChild(card);
        }
        hud._next.Position = new Vector2(16, 156);
        hud._next.AddThemeStyleboxOverride("panel", Box(Ink, 9, 0));
        var title = new Label { Text = "What next?   (H hides this)", Position = new Vector2(12, 6), MouseFilter = MouseFilterEnum.Ignore };
        title.AddThemeFontSizeOverride("font_size", 13);
        title.AddThemeColorOverride("font_color", Gold);
        hud._advice.AddThemeFontSizeOverride("font_size", 15);
        hud._advice.AddThemeColorOverride("font_color", Pale);
        hud._next.AddChild(title);
        hud._next.AddChild(hud._advice);
        hud.AddChild(hud._next);
        hud._keys.AddThemeFontSizeOverride("font_size", 16);
        hud._keys.AddThemeColorOverride("font_color", Pale);
        hud._keys.AddThemeStyleboxOverride("normal", Box(Ink with { A = 0.7f }, 7, 8));
        hud.AddChild(hud._keys);
        hud._hint.AddThemeStyleboxOverride("normal", Box(Ink, 7, 8));
        hud._hint.AddThemeColorOverride("default_color", Pale);
        hud.AddChild(hud._hint);
        return hud;
    }

    public void Say(string text)
    {
        LastSaid = text;
        _said.Add((text, _now + SaySeconds));
        if (_said.Count > 5) _said.RemoveAt(0);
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

    public override void _Process(double delta)
    {
        _now += delta;
        _said.RemoveAll(s => s.Until <= _now);
        _keys.ResetSize();
        _keys.Position = new Vector2(16, GetViewportRect().Size.Y - _keys.Size.Y - 14);
        string advice = Advises ? _game.Advice() : "";
        _next.Visible = advice.Length > 0;
        if (_next.Visible)
        {
            const float wide = 300;
            _advice.Text = advice;
            _advice.Size = new Vector2(wide - 24, 0);
            _next.Size = new Vector2(wide, 27 + _advice.GetCombinedMinimumSize().Y + 10);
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
        float width = GetViewportRect().Size.X, y = 22;
        foreach (var (text, until) in _said)
        {
            float alpha = Mathf.Clamp((float)(until - _now), 0, 1);
            float wide = font.GetStringSize(text, fontSize: 16).X;
            var box = new Rect2(Mathf.Round((width - wide) / 2 - 12), y, wide + 24, 27);
            DrawStyleBox(Box(Ink with { A = Ink.A * alpha }, 7, 0), box);
            DrawString(font, box.Position + new Vector2(12, 19), text, fontSize: 16, modulate: Pale with { A = alpha });
            y += 31;
        }
        if (Paused)
        {
            const string stands = "Paused   -   P: go on";
            float broad = font.GetStringSize(stands, fontSize: 26).X;
            var place = new Vector2(Mathf.Round((width - broad) / 2), GetViewportRect().Size.Y * 0.72f);
            DrawStyleBox(Box(Ink, 9, 0), new Rect2(place - new Vector2(20, 32), new Vector2(broad + 40, 48)));
            DrawString(font, place, stands, fontSize: 26, modulate: Gold);
        }
        if (!_game.Won) return;
        const string done = "The idol is yours";
        long seconds = _game.WonAt / 60;
        string again = $"{(seconds < 60 ? "" : $"{seconds / 60} min ")}{seconds % 60} s     F8: once more";
        var middle = GetViewportRect().Size * new Vector2(0.5f, 0.24f); // above those who have made it
        float w = font.GetStringSize(done, fontSize: 44).X;
        DrawStyleBox(Box(Ink, 14, 0), new Rect2(middle - new Vector2(w / 2 + 40, 70), new Vector2(w + 80, 130)));
        DrawString(font, middle + new Vector2(-w / 2, -8), done, fontSize: 44, modulate: Gold);
        DrawString(font, middle + new Vector2(-font.GetStringSize(again, fontSize: 18).X / 2, 32), again, fontSize: 18, modulate: Pale);
    }

    private void DrawCard(Control card, Explorer who)
    {
        var font = ThemeDB.FallbackFont;
        var color = TrapsMain.PartyColors[who.Index];
        var style = Box(Ink, 9, 0);
        if (Selected(who.Index))
        {
            style.BorderColor = color;
            style.SetBorderWidthAll(2);
        }
        style.BgColor = Ink.Lerp(Heart, 0.75f * Mathf.Clamp((float)(_hurt[who.Index].Until - _now), 0, 1));
        card.DrawStyleBox(style, new Rect2(Vector2.Zero, card.Size));
        card.DrawCircle(new Vector2(29, 29), 17, who.Down ? color.Darkened(0.6f) : color, antialiased: true);
        card.DrawString(font, new Vector2(24, 36), who.Name[..1], fontSize: 19, modulate: Ink with { A = 1 });
        card.DrawString(font, new Vector2(56, 24), who.Down ? $"{who.Name} is out of it" : who.Name, fontSize: 16, modulate: Pale);
        for (int i = 0; i < Explorer.MaxHearts; i++) DrawHeart(card, new Vector2(63 + i * 18, 40), i < who.Hearts ? Heart : new Color(1, 1, 1, 0.16f));
        int stones = _game.StonesOf(who);
        card.DrawCircle(new Vector2(148, 40), 5.5f, new Color(0.72f, 0.66f, 0.56f), antialiased: true);
        card.DrawString(font, new Vector2(158, 45), stones == 1 ? "1 stone" : $"{stones} stones", fontSize: 14, modulate: Pale);
        if (!who.Down && _game.World.Entities.HeldBy(who.Agent).Any(e => e.Def.Name == TempleGame.Idol)) card.DrawString(font, new Vector2(158, 24), "the idol", fontSize: 14, modulate: Gold);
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
