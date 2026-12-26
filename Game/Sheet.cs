using System;
using Godot;

/// <summary>
/// A page over the darkened game, with a title, something to read or set, and buttons for an answer. While it is on show the game
/// should wait. One at a time; <see cref="Show(string, Control, float, ValueTuple{string, string, Action}[])"/> replaces it.
/// </summary>
public sealed partial class Sheet : Control
{
    private PanelContainer? _page;
    private ScrollContainer _scroll = null!;
    private Control _body = null!;

    public static Sheet Create()
    {
        var sheet = new Sheet { Name = "Sheet", Visible = false, MouseFilter = MouseFilterEnum.Stop };
        sheet.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var veil = new ColorRect { Color = new Color(0.01f, 0.015f, 0.03f, 0.66f), MouseFilter = MouseFilterEnum.Ignore };
        veil.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        sheet.AddChild(veil);
        return sheet;
    }

    /// <summary>Text on a page. Bbcode.</summary>
    public void Show(string title, string text, float width = 820, params (string Label, string Icon, Action Do)[] answers)
    {
        var words = Ui.RichText(width);
        words.AddThemeConstantOverride("line_separation", 4);
        words.Text = text;
        Show(title, words, width, answers);
    }

    /// <summary>The first answer is the usual one: it stands out. Keys are up to the scene.</summary>
    public void Show(string title, Control body, float width, params (string Label, string Icon, Action Do)[] answers)
    {
        // Often it is a button of the old page that asks for the new one: it has to outlive its own click.
        _page?.Hide();
        _page?.QueueFree();
        _page = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        // As tall as what is in it, but never taller than the picture: then it scrolls, and the buttons stay in reach.
        _scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        // The bar has its own room beside the body. If it took it from the text, that would grow by a line, lose the bar, shrink, and so on for ever.
        // It stands in the right margin, so that everything else keeps to the middle whether there is a bar or not.
        float bar = 8 + _scroll.GetVScrollBar().GetCombinedMinimumSize().X;
        _scroll.CustomMinimumSize = new Vector2(width + bar, 0);
        var frame = Ui.Box(Ui.Colours.Panel with { A = 0.97f }, 32, Ui.Colours.Accent, 2);
        frame.ContentMarginRight -= bar;
        _page.AddThemeStyleboxOverride("panel", frame);
        var column = new VBoxContainer { CustomMinimumSize = new Vector2(width, 0) };
        column.AddThemeConstantOverride("separation", 20);
        _page.AddChild(column);
        if (title.Length > 0)
        {
            var heading = Ui.Heading(title);
            (heading.CustomMinimumSize, heading.SizeFlagsHorizontal) = (new Vector2(width, 0), SizeFlags.ShrinkBegin);
            column.AddChild(heading);
        }
        _body = body;
        body.CustomMinimumSize = body.CustomMinimumSize with { X = width };
        body.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _scroll.AddChild(body);
        column.AddChild(_scroll);
        if (answers.Length > 0)
        {
            var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, CustomMinimumSize = new Vector2(width, 0), SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
            row.AddThemeConstantOverride("separation", 12);
            foreach (var (label, icon, act) in answers)
            {
                var button = Ui.Button(label, act, icon);
                button.CustomMinimumSize = new Vector2(150, 48);
                if (row.GetChildCount() == 0) MakeMain(button);
                row.AddChild(button);
            }
            column.AddChild(row);
        }
        AddChild(_page);
        _page.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
        (_page.GrowHorizontal, _page.GrowVertical) = (GrowDirection.Both, GrowDirection.Both);
        Visible = true;
        Fit();
    }

    /// <summary>Text knows its height only once it is laid out, and the window may change.</summary>
    private void Fit()
    {
        if (_page == null) return;
        float others = _page.GetCombinedMinimumSize().Y - _scroll.GetCombinedMinimumSize().Y;
        float tall = Mathf.Min(_body.GetCombinedMinimumSize().Y, GetViewportRect().Size.Y - others - 2 * Ui.Margin);
        if (Mathf.IsEqualApprox(_scroll.CustomMinimumSize.Y, tall)) return;
        _scroll.CustomMinimumSize = _scroll.CustomMinimumSize with { Y = tall };
        _page.ResetSize();
        _page.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
    }

    public override void _Process(double delta)
    {
        if (Visible) Fit();
    }

    /// <summary>The colour of the game on the button that is meant.</summary>
    public static void MakeMain(Button button)
    {
        var accent = Ui.Colours.Accent;
        button.AddThemeStyleboxOverride("normal", Ui.Box(accent, 10));
        button.AddThemeStyleboxOverride("hover", Ui.Box(accent.Lightened(0.25f), 10));
        button.AddThemeFontOverride("font", Ui.Bold);
        foreach (string state in new[] { "font_color", "font_hover_color", "icon_normal_color", "icon_hover_color" }) button.AddThemeColorOverride(state, new Color(0.08f, 0.07f, 0.06f));
    }

    public void Close() => Visible = false;
}
