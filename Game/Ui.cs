using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
/// The screen kit of all games. A scene calls <see cref="Use"/> before it makes any controls; from then on every panel, button,
/// menu and tooltip has the style of the game, and words are as large as the player has set them. The parts are
/// <see cref="ActionBar"/> (what can be done, as buttons with their keys), <see cref="GameMenu"/> (pause, settings, other games),
/// <see cref="Sheet"/> (a page to read, with an answer), <see cref="Toast"/> (what just happened) and the small ones here.
/// </summary>
public static class Ui
{
    /// <summary>The sizes of words, and no others, so that all screens read alike.</summary>
    public const int Small = 15, Body = 18, Large = 22, Title = 40;
    /// <summary>From the edge of the picture, and between panels.</summary>
    public const int Margin = 16, Gap = 8;

    public static UiStyle Style { get; private set; } = UiStyle.Plain;
    public static UiColours Colours => Style.Colours;
    public static Font Regular => Face("Barlow-Medium");
    public static Font Bold => Face("Barlow-Bold");
    public static Font TitleFace { get; private set; } = null!;

    /// <summary>Runs without a hand on the mouse: their window, settings and pictures must not depend on the player's.</summary>
    public static bool Scripted { get; } = OS.GetCmdlineUserArgs().Any(a => new[] { "--play", "--shot", "--bot", "--measure", "--menus" }.Any(p => a.StartsWith(p, StringComparison.Ordinal)));

    private static readonly Dictionary<string, Font> Faces = new();

    /// <summary>
    /// A font of ui/fonts by its file name. Read from the file itself, because a fresh checkout has not been imported; an
    /// exported game holds only the imported one.
    /// </summary>
    public static Font Face(string name)
    {
        if (Faces.TryGetValue(name, out var known)) return known;
        string path = $"res://ui/fonts/{name}.ttf";
        return Faces[name] = FileAccess.FileExists(path) ? new FontFile { Data = FileAccess.GetFileAsBytes(path) } : GD.Load<Font>(path);
    }

    /// <summary>Puts on a style. Everything made after it, and everything on show, takes it from the default theme.</summary>
    public static void Use(UiStyle style, Node scene)
    {
        Style = style;
        TitleFace = Face(style.TitleFont);
        ThemeDB.FallbackFont = Regular;
        ThemeDB.FallbackFontSize = Body;

        var theme = ThemeDB.GetDefaultTheme();
        var c = style.Colours;
        theme.DefaultFont = Regular;
        theme.DefaultFontSize = Body;
        theme.SetFont("normal_font", "RichTextLabel", Regular);
        theme.SetFont("bold_font", "RichTextLabel", Bold);
        theme.SetFont("italics_font", "RichTextLabel", Face("Barlow-MediumItalic"));
        theme.SetColor("default_color", "RichTextLabel", c.Text);
        foreach (string size in new[] { "normal_font_size", "bold_font_size", "italics_font_size" }) theme.SetFontSize(size, "RichTextLabel", Body);
        theme.SetColor("font_color", "Label", c.Text);
        theme.SetStylebox("panel", "PanelContainer", Frame(c.Panel));
        theme.SetStylebox("panel", "PopupMenu", Box(c.Panel with { A = 0.97f }, 8, c.Edge));
        theme.SetStylebox("hover", "PopupMenu", Box(c.Raised, 4));
        theme.SetConstant("v_separation", "PopupMenu", 10);
        theme.SetFontSize("font_size", "PopupMenu", Body);
        theme.SetColor("font_color", "PopupMenu", c.Text);
        theme.SetColor("font_hover_color", "PopupMenu", c.Accent);
        theme.SetStylebox("panel", "TooltipPanel", Box(c.Panel with { A = 0.97f }, 9, c.Edge));
        theme.SetFontSize("font_size", "TooltipLabel", Small);
        theme.SetColor("font_color", "TooltipLabel", c.Text);
        foreach (string kind in new[] { "Button", "OptionButton", "CheckButton" })
        {
            theme.SetStylebox("normal", kind, Box(c.Raised, 10, c.Edge));
            theme.SetStylebox("hover", kind, Box(c.Raised.Lightened(0.10f), 10, c.Accent with { A = 0.7f }));
            theme.SetStylebox("pressed", kind, Box(c.Accent.Darkened(0.55f), 10, c.Accent));
            theme.SetStylebox("disabled", kind, Box(c.Raised with { A = 0.45f }, 10));
            theme.SetStylebox("focus", kind, new StyleBoxEmpty());
            theme.SetFontSize("font_size", kind, Body);
            theme.SetColor("font_color", kind, c.Text);
            theme.SetColor("font_hover_color", kind, c.Text);
            theme.SetColor("font_pressed_color", kind, c.Text);
            theme.SetColor("font_disabled_color", kind, c.Dim with { A = 0.5f });
        }
        UiSettings.Apply(scene.GetWindow());
    }

    /// <summary>A panel in the style's shape.</summary>
    public static StyleBoxFlat Box(Color color, int margin = 12, Color? border = null, int width = 1)
    {
        var box = new StyleBoxFlat { BgColor = color, AntiAliasing = true };
        box.SetCornerRadiusAll(Style.Corner);
        box.SetContentMarginAll(margin);
        if (border is { } line)
        {
            box.BorderColor = line;
            box.SetBorderWidthAll(width);
        }
        return box;
    }

    /// <summary>What a panel with words on it stands in: a <see cref="Box"/> with a thin edge, or the frame of the style.</summary>
    public static StyleBox Frame(Color color, int margin = 12) => Style.Deco ? DecoFrame.Of(color, Colours.Edge, margin) : Box(color, margin, Colours.Edge);

    /// <summary>A panel with rich text in it, as wide as said or, for 0, as its longest line. It lets clicks through.</summary>
    public static (PanelContainer Box, RichTextLabel Text) TextBox(float width, int margin = 12, int size = Body)
    {
        var box = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddThemeStyleboxOverride("panel", Frame(Colours.Panel, margin));
        var text = RichText(width, size);
        box.AddChild(text);
        return (box, text);
    }

    public static RichTextLabel RichText(float width, int size = Body)
    {
        var text = new RichTextLabel
        {
            BbcodeEnabled = true, FitContent = true, ScrollActive = false, MouseFilter = Control.MouseFilterEnum.Ignore,
            AutowrapMode = width > 0 ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off,
        };
        if (width > 0) text.CustomMinimumSize = new Vector2(width, 0);
        foreach (string font in new[] { "normal_font_size", "bold_font_size", "italics_font_size" }) text.AddThemeFontSizeOverride(font, size);
        return text;
    }

    /// <summary>A heading in the game's own letters.</summary>
    public static Label Heading(string text, int size = Title)
    {
        var label = new Label { Text = text, HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontOverride("font", TitleFace);
        label.AddThemeFontSizeOverride("font_size", (int)(size * Style.TitleScale));
        label.AddThemeColorOverride("font_color", Colours.Accent);
        return label;
    }

    /// <summary>A button that never takes the keyboard: the keys belong to the game.</summary>
    public static Button Button(string text, Action pressed, string? icon = null)
    {
        var button = new Button { Text = text, FocusMode = Control.FocusModeEnum.None, MouseDefaultCursorShape = Control.CursorShape.PointingHand };
        if (icon != null)
        {
            button.Icon = UiIcons.Get(icon);
            button.ExpandIcon = false;
            button.AddThemeConstantOverride("icon_max_width", 22);
            button.AddThemeConstantOverride("h_separation", 10);
        }
        button.Pressed += pressed;
        return button;
    }

    /// <summary>Words in a colour, as bbcode.</summary>
    public static string Tint(Color color, string text) => $"[color=#{color.ToHtml(false)}]{text}[/color]";
    /// <summary>The name of a key, as bbcode, to stand out in a sentence.</summary>
    public static string Key(string key) => $"[b]{Tint(Colours.Accent, key)}[/b]";

    // ---- for controls that draw themselves ----

    public static void DrawBox(CanvasItem on, Rect2 at, Color color, Color? border = null, int width = 1) => on.DrawStyleBox(Box(color, 0, border, width), at);

    /// <summary>A line of words from its left end and base line; cut off at a width, if there is one.</summary>
    public static float Write(CanvasItem on, Vector2 at, string text, int size, Color color, float width = -1, bool bold = false)
    {
        var font = bold ? Bold : Regular;
        on.DrawString(font, at, text, HorizontalAlignment.Left, width, size, color);
        return font.GetStringSize(text, fontSize: size).X;
    }

    public static void WriteRight(CanvasItem on, Vector2 end, string text, int size, Color color, bool bold = false) =>
        Write(on, end - new Vector2((bold ? Bold : Regular).GetStringSize(text, fontSize: size).X, 0), text, size, color, bold: bold);

    /// <summary>A bar that is part full.</summary>
    public static void DrawBar(CanvasItem on, Rect2 at, float full, Color color)
    {
        on.DrawRect(at, new Color(1, 1, 1, 0.13f));
        on.DrawRect(new Rect2(at.Position, new Vector2(at.Size.X * Math.Clamp(full, 0, 1), at.Size.Y)), color);
    }

    /// <summary>A disc with the number of somebody's key on it.</summary>
    public static void DrawNumber(CanvasItem on, Vector2 middle, float radius, string number, Color color)
    {
        on.DrawCircle(middle, radius, color, antialiased: true);
        int size = (int)(radius * 1.45f);
        on.DrawString(Bold, middle + new Vector2(-Bold.GetStringSize(number, fontSize: size).X / 2, size * 0.35f), number, fontSize: size, modulate: new Color(0.05f, 0.06f, 0.09f));
    }
}
