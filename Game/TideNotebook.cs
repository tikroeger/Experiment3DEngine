using System;
using System.Linq;
using Godot;
using Tide;

/// <summary>
/// The party's notebook: what the clues say, and the four people, things and places with room for marks. It crosses out only
/// what a clue says outright, or what was tried; putting two clues together is left to the player, who can cross out and
/// ring names by clicking. The game stands still while it is open.
/// </summary>
public partial class TideNotebook : Control
{
    private static readonly Color Page = new(0.93f, 0.88f, 0.76f), Pen = new(0.20f, 0.17f, 0.20f), Faded = new(0.48f, 0.42f, 0.38f), Red = new(0.72f, 0.16f, 0.14f), Blue = new(0.12f, 0.34f, 0.60f);
    private static readonly string[] Headings = { "WHO called the tide?", "WITH WHAT?", "WHERE is it bound?" };
    private static readonly Vector2 Sheet = new(1240, 780);

    private TideGame _game = null!;
    private RichTextLabel _clues = null!;
    private readonly Entry[] _entries = new Entry[12];

    public static TideNotebook Create(TideGame game)
    {
        var book = new TideNotebook { _game = game, Name = "Notebook", Visible = false, MouseFilter = MouseFilterEnum.Stop };
        book.SetAnchorsPreset(LayoutPreset.FullRect);
        return book;
    }

    public override void _Ready()
    {
        var veil = new ColorRect { Color = new Color(0.01f, 0.04f, 0.06f, 0.6f), MouseFilter = MouseFilterEnum.Ignore };
        veil.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(veil);
        var page = new Panel { Size = Sheet, MouseFilter = MouseFilterEnum.Ignore };
        page.SetAnchorsPreset(LayoutPreset.Center);
        page.Position = -Sheet / 2;
        page.AddThemeStyleboxOverride("panel", TideHud.Panel(Page, 0, new Color(0.42f, 0.28f, 0.18f)));
        AddChild(page);
        page.AddChild(new ColorRect { Color = new Color(0.42f, 0.28f, 0.18f, 0.35f), Position = new Vector2(628, 20), Size = new Vector2(2, Sheet.Y - 40), MouseFilter = MouseFilterEnum.Ignore });

        _clues = new RichTextLabel { BbcodeEnabled = true, Position = new Vector2(30, 24), Size = new Vector2(580, Sheet.Y - 48), MouseFilter = MouseFilterEnum.Pass };
        _clues.AddThemeColorOverride("default_color", Pen);
        foreach (string font in new[] { "normal_font_size", "bold_font_size", "italics_font_size" }) _clues.AddThemeFontSizeOverride(font, 16);
        page.AddChild(_clues);

        for (int q = 0; q < 3; q++)
        {
            float top = 24 + q * 238;
            page.AddChild(Text(Headings[q], 20, new Vector2(650, top), Red));
            for (int i = 0; i < 4; i++)
            {
                var entry = new Entry { Game = _game, Which = (Question)q, Value = i, Position = new Vector2(650, top + 30 + i * 49), Size = new Vector2(566, 46) };
                page.AddChild(_entries[4 * q + i] = entry);
            }
        }
        page.AddChild(Text("Click a name: crossed out, ringed, nothing.  Red: a clue says so.   N closes.", 14, new Vector2(650, Sheet.Y - 38), Faded));
    }

    private static Label Text(string text, int size, Vector2 at, Color color)
    {
        var label = new Label { Text = text, Position = at, MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    public void Open()
    {
        var known = _game.Known.ToList();
        string text = $"[font_size=26]{TideHud.Tint(Red, "What we know")}[/font_size]\n";
        if (known.Count == 0) text += "\nNothing yet. Papers are hidden in the furniture; marks, pictures and boxes lie in the open.\n";
        foreach (var clue in known) text += $"\n[b]{clue.Title}.[/b] {clue.Text}\n";
        var tried = _game.Tried.ToList();
        if (tried.Count > 0) text += $"\n[b]{TideHud.Tint(Red, "Wrong:")}[/b] " + string.Join("; ", tried) + ".\n";
        if (_game.CluesLost > 0) text += $"\n{TideHud.Tint(Faded, $"The sea has taken {_game.CluesLost} we never read.")}\n";
        _clues.Text = text;
        foreach (var entry in _entries) entry.QueueRedraw();
        Visible = true;
    }

    public void Close() => Visible = false;

    /// <summary>One name with what is known about it, and the player's mark.</summary>
    private partial class Entry : Control
    {
        public required TideGame Game;
        public required Question Which;
        public required int Value;

        public override void _GuiInput(InputEvent e)
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } button) return;
            Game.SetMark(Which, Value, Game.MarkOf(Which, Value) + (button.ButtonIndex == MouseButton.Left ? 1 : -1));
            AcceptEvent();
            QueueRedraw();
        }

        public override void _Draw()
        {
            var font = GetThemeDefaultFont();
            var subject = Lore.Of(Which)[Value];
            bool outright = Game.CrossedOut(Which, Value);
            int mark = Game.MarkOf(Which, Value);
            string name = char.ToUpperInvariant(subject.Name[0]) + subject.Name[1..];
            DrawString(font, new Vector2(16, 20), name, fontSize: 19, modulate: outright || mark == 1 ? Faded : Pen);
            DrawString(font, new Vector2(16, 38), subject.About, HorizontalAlignment.Left, Size.X - 20, 13, Faded);
            float wide = font.GetStringSize(name, fontSize: 19).X;
            if (outright || mark == 1) DrawLine(new Vector2(10, 16), new Vector2(24 + wide, 11), outright ? Red : Blue, 2.5f, true);
            if (mark != 2) return;
            var ring = new Vector2[33];
            for (int i = 0; i < ring.Length; i++) ring[i] = new Vector2(16 + wide / 2, 14) + new Vector2(MathF.Cos(i * MathF.Tau / 32) * (wide / 2 + 14), MathF.Sin(i * MathF.Tau / 32) * 14);
            DrawPolyline(ring, Blue, 2.2f, true);
        }
    }
}
