using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
/// A page over the darkened game, with a title, something to read or set, and buttons for an answer. While it is on show the game
/// should wait. One at a time; <see cref="Show(string, Control, float, ValueTuple{string, string, Action}[])"/> replaces it.
/// </summary>
public sealed partial class Sheet : Control
{
    private PanelContainer? _page;

    /// <summary>What Enter, Space and the first button do.</summary>
    private Action? _answer;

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

    /// <summary>The first answer is the usual one: it stands out, and Enter gives it.</summary>
    public void Show(string title, Control body, float width, params (string Label, string Icon, Action Do)[] answers)
    {
        _page?.Free();
        _page = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        _page.AddThemeStyleboxOverride("panel", Ui.Box(Ui.Colours.Panel with { A = 0.97f }, 32, Ui.Colours.Accent, 2));
        var column = new VBoxContainer { CustomMinimumSize = new Vector2(width, 0) };
        column.AddThemeConstantOverride("separation", 20);
        _page.AddChild(column);
        if (title.Length > 0) column.AddChild(Ui.Heading(title));
        column.AddChild(body);
        if (answers.Length > 0)
        {
            var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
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
        _answer = answers.FirstOrDefault().Do;
        AddChild(_page);
        _page.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
        (_page.GrowHorizontal, _page.GrowVertical) = (GrowDirection.Both, GrowDirection.Both);
        Visible = true;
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

    /// <summary>Enter or Space.</summary>
    public void Answer() => _answer?.Invoke();
}
