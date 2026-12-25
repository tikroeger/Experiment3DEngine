using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;

/// <summary>Everything written on the screen of the plant sandbox: the fund, the list of what can be built, words beside the mouse, what happened, the keys.</summary>
public sealed partial class PlantHud : Control
{
    private static readonly Color Ink = new(0.06f, 0.07f, 0.10f, 0.93f), Paper = new(0.93f, 0.92f, 0.87f), Dim = new(0.62f, 0.65f, 0.72f), Gold = new(1f, 0.83f, 0.40f);

    private Label _fund = null!, _message = null!, _keys = null!, _clock = null!;
    private RichTextLabel _hint = null!, _sheet = null!;
    private PanelContainer _hintBox = null!, _sheetBox = null!;
    private readonly Dictionary<string, Button> _buttons = new();
    private double _messageLeft;
    private PanelContainer _taskBox = null!;
    private VBoxContainer _taskList = null!;
    private Label _taskHead = null!, _taskHow = null!, _taskAbout = null!;
    private readonly List<Button> _taskRows = new();
    private string _hintText = "", _chosen = "";

    /// <summary>How much of the left side the list takes.</summary>
    public const float ListWidth = 250;

    /// <summary>A line of the list was clicked: the name of what to build, or "" for taking down.</summary>
    public event Action<string>? Chosen;
    /// <summary>A line of what is worth trying was clicked.</summary>
    public event Action<int>? TaskChosen;

    public static PlantHud Create(Simulation sim)
    {
        var hud = new PlantHud { Name = "PlantHud", MouseFilter = MouseFilterEnum.Ignore };
        hud.SetAnchorsPreset(LayoutPreset.FullRect);
        hud.Build(sim);
        return hud;
    }

    private static StyleBoxFlat Box(Color color, int margin, int corner = 6)
    {
        var box = new StyleBoxFlat { BgColor = color };
        box.SetCornerRadiusAll(corner);
        box.SetContentMarginAll(margin);
        return box;
    }

    private Label Line(int size, Color color)
    {
        var label = new Label { MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    private (PanelContainer, RichTextLabel) TextBox(int size, float width)
    {
        var box = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        box.AddThemeStyleboxOverride("panel", Box(Ink, 9));
        var text = new RichTextLabel { BbcodeEnabled = true, FitContent = true, ScrollActive = false, MouseFilter = MouseFilterEnum.Ignore, AutowrapMode = width > 0 ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off };
        if (width > 0) text.CustomMinimumSize = new(width, 0);
        text.AddThemeColorOverride("default_color", Paper);
        foreach (string font in new[] { "normal_font_size", "bold_font_size" }) text.AddThemeFontSizeOverride(font, size);
        box.AddChild(text);
        AddChild(box);
        return (box, text);
    }

    private void Build(Simulation sim)
    {
        var side = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        side.AddThemeStyleboxOverride("panel", Box(Ink, 10));
        side.SetAnchorsPreset(LayoutPreset.LeftWide);
        (side.OffsetLeft, side.OffsetTop, side.OffsetRight, side.OffsetBottom) = (12, 12, 246, -12);
        AddChild(side);
        var column = new VBoxContainer();
        side.AddChild(column);
        column.AddChild(_fund = Line(20, Gold));
        column.AddChild(_clock = Line(13, Dim));
        column.AddChild(_buttons[""] = Entry("Take down", "", () => Chosen?.Invoke("")));
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        column.AddChild(scroll);
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 1);
        scroll.AddChild(list);
        foreach (var (heading, things) in PlantSite.Catalogue)
        {
            var title = Line(13, Gold);
            title.Text = heading;
            list.AddChild(new Control { CustomMinimumSize = new(0, 5) });
            list.AddChild(title);
            foreach (string name in things)
                if (sim.Building.DefOf(name) is { } def)
                    list.AddChild(_buttons[name] = Entry(PlantSite.Title(name), string.Join(" ", def.Cost.Select(c => c.Count)), () => Chosen?.Invoke(name)));
        }

        scroll.GetVScrollBar().ValueChanged += _ => HideCut(scroll, list);
        scroll.Resized += () => HideCut(scroll, list);
        list.SortChildren += () => Callable.From(() => HideCut(scroll, list)).CallDeferred();

        _message = Line(17, Paper);
        _message.SetAnchorsPreset(LayoutPreset.CenterTop);
        _message.GrowHorizontal = GrowDirection.Both;
        _message.Position = new(_message.Position.X, 16);
        _message.HorizontalAlignment = HorizontalAlignment.Center;
        _message.AddThemeStyleboxOverride("normal", Box(Ink, 9));
        _message.Visible = false;
        AddChild(_message);

        _keys = Line(13, new Color(0.88f, 0.90f, 0.94f));
        _keys.AddThemeStyleboxOverride("normal", Box(Ink, 8));
        // A low strip beside the list, so that little of the yard is behind it.
        _keys.SetAnchorsPreset(LayoutPreset.BottomLeft);
        _keys.GrowVertical = GrowDirection.Begin;
        (_keys.OffsetLeft, _keys.OffsetBottom) = (ListWidth + 6, -12);
        AddChild(_keys);

        // What is worth trying, and below it all about the machine one has clicked on.
        var right = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        right.AddThemeConstantOverride("separation", 8);
        right.SetAnchorsPreset(LayoutPreset.TopRight);
        right.GrowHorizontal = GrowDirection.Begin;
        (right.OffsetRight, right.OffsetTop) = (-14, 14);
        AddChild(right);
        _taskBox = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        _taskBox.AddThemeStyleboxOverride("panel", Box(Ink, 9));
        right.AddChild(_taskBox);
        _taskBox.AddChild(_taskList = new VBoxContainer());
        _taskList.AddThemeConstantOverride("separation", 3);
        _taskAbout = Line(14, Paper);
        (_taskAbout.AutowrapMode, _taskAbout.CustomMinimumSize) = (TextServer.AutowrapMode.WordSmart, new(330, 0));
        _taskList.AddChild(_taskAbout);
        _taskList.AddChild(_taskHead = Line(16, Gold));
        _taskHow = Line(14, Paper);
        (_taskHow.AutowrapMode, _taskHow.CustomMinimumSize) = (TextServer.AutowrapMode.WordSmart, new(330, 0));
        _taskList.AddChild(_taskHow);
        var keys = Line(13, Dim);
        keys.Text = "N: have the next one done for you   H: hide this\nF7: finished plant, as new   F8: empty yard";
        _taskList.AddChild(keys);

        (_sheetBox, _sheet) = TextBox(15, 330);
        RemoveChild(_sheetBox);
        _sheetBox.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        right.AddChild(_sheetBox);
        (_hintBox, _hint) = TextBox(15, 0);
    }

    /// <summary>A line that the edge of the list would cut is not shown at all.</summary>
    private static void HideCut(ScrollContainer scroll, Control list)
    {
        if (!IsInstanceValid(scroll) || !IsInstanceValid(list)) return;
        float from = scroll.ScrollVertical, to = from + scroll.Size.Y;
        foreach (var line in list.GetChildren().OfType<Control>())
        {
            bool whole = line.Position.Y >= from - 1 && line.Position.Y + line.Size.Y <= to + 1;
            line.Modulate = whole ? Colors.White : Colors.Transparent;
        }
    }

    private static Button Entry(string text, string price, Action click)
    {
        var button = new Button { Text = text, Alignment = HorizontalAlignment.Left, FocusMode = FocusModeEnum.None, CustomMinimumSize = new(0, 24), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        button.AddThemeFontSizeOverride("font_size", 14);
        button.AddThemeColorOverride("font_color", Paper);
        button.AddThemeColorOverride("font_pressed_color", Colors.Black);
        button.AddThemeColorOverride("font_hover_pressed_color", Colors.Black);
        button.AddThemeStyleboxOverride("normal", Box(new(1, 1, 1, 0.05f), 4, 4));
        button.AddThemeStyleboxOverride("hover", Box(new(1, 1, 1, 0.16f), 4, 4));
        button.AddThemeStyleboxOverride("pressed", Box(Gold, 4, 4));
        button.AddThemeStyleboxOverride("hover_pressed", Box(Gold, 4, 4));
        button.ToggleMode = true;
        button.Pressed += click;
        if (price != "")
        {
            var tag = new Label { Text = price, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
            tag.AddThemeFontSizeOverride("font_size", 13);
            tag.AddThemeColorOverride("font_color", Dim);
            tag.SetAnchorsPreset(LayoutPreset.FullRect);
            tag.OffsetRight = -8;
            button.AddChild(tag);
        }
        return button;
    }

    /// <summary>Where a line of the list is on the screen, scrolled into view; for a script that clicks on it.</summary>
    public Rect2 Reveal(string name)
    {
        var button = _buttons[name];
        for (Node? n = button.GetParent(); n != null; n = n.GetParent())
            if (n is ScrollContainer scroll) scroll.EnsureControlVisible(button);
        return button.GetGlobalRect();
    }

    public void Say(string text)
    {
        _message.Text = char.ToUpperInvariant(text[0]) + text[1..];
        _message.ResetSize();
        _message.Visible = true;
        _messageLeft = 3 + text.Length * 0.05;
    }

    /// <summary>Words beside the mouse; bbcode, empty for none.</summary>
    public void Hint(string text, Vector2 mouse)
    {
        _hintBox.Visible = text.Length > 0;
        if (text.Length == 0) return;
        if (text != _hintText)
        {
            _hint.Text = _hintText = text;
            _hintBox.ResetSize();
        }
        var room = GetViewportRect().Size;
        var at = mouse + new Vector2(22, 20);
        if (at.X + _hintBox.Size.X > room.X - 8) at.X = mouse.X - _hintBox.Size.X - 14;
        if (at.Y + _hintBox.Size.Y > room.Y - 8) at.Y = mouse.Y - _hintBox.Size.Y - 14;
        _hintBox.Position = at;
    }

    /// <summary>The list of what is worth trying; the words of the one that is open stand below its line.</summary>
    public void Tasks(PlantTasks tasks, int open)
    {
        if (_taskRows.Count == 0)
            for (int i = 0; i < tasks.All.Count; i++)
            {
                int which = i;
                var row = Entry("", "", () => TaskChosen?.Invoke(which));
                _taskRows.Add(row);
                _taskList.AddChild(row);
                _taskList.MoveChild(row, 2 + i);
            }
        _taskAbout.Text = tasks.About;
        _taskHead.Text = tasks.Next < 0 ? $"{tasks.Heading}: all done" : tasks.Heading;
        for (int i = 0; i < _taskRows.Count; i++)
        {
            _taskRows[i].Text = (tasks.IsDone(i) ? "\u2713  " : $"{i + 1}  ") + tasks.All[i].Title;
            _taskRows[i].SelfModulate = tasks.IsDone(i) ? new Color(0.62f, 0.95f, 0.66f) : Colors.White;
            _taskRows[i].SetPressedNoSignal(i == open);
        }
        _taskHow.Visible = open >= 0;
        if (open < 0) return;
        _taskHow.Text = tasks.All[open].How;
        int line = _taskRows[open].GetIndex(), now = _taskHow.GetIndex();
        if (now != line + 1) _taskList.MoveChild(_taskHow, now < line ? line : line + 1);
    }

    public bool TasksShown { get => _taskBox.Visible; set => _taskBox.Visible = value; }

    /// <summary>All about one machine, in the corner; empty for nothing.</summary>
    public void Sheet(string text)
    {
        _sheetBox.Visible = text.Length > 0;
        if (text == _sheet.Text) return;
        _sheet.Text = text;
        _sheetBox.ResetSize();
    }

    public void Show(string fund, string clock, string keys, string chosen)
    {
        (_fund.Text, _clock.Text, _keys.Text) = (fund, clock, keys);
        if (chosen == _chosen) return;
        _chosen = chosen;
        foreach (var (name, button) in _buttons) button.SetPressedNoSignal(name == chosen);
    }

    public override void _Process(double delta)
    {
        if (_messageLeft > 0 && (_messageLeft -= delta) <= 0) _message.Visible = false;
    }
}
