using System;
using System.Collections.Generic;
using Godot;

/// <summary>Something the player can do at any time, with a key for it.</summary>
/// <param name="Name">One or two words, written under the icon.</param>
/// <param name="Key">The key that does the same, as written on it.</param>
/// <param name="Icon">A name from <see cref="UiIcons"/>.</param>
/// <param name="Tip">What it is good for, shown while the mouse is on it.</param>
public sealed record GameAction(string Name, string Key, string Icon, string Tip, Action Do)
{
    /// <summary>Is it switched on? Null for what is no switch.</summary>
    public Func<bool>? On { get; init; }
    /// <summary>Can it be done now? It stays on show either way, so that nothing jumps about.</summary>
    public Func<bool>? Possible { get; init; }
    /// <summary>Does it belong on the bar now? For what exists only turn by turn, say.</summary>
    public Func<bool>? Shown { get; init; }
    /// <summary>A name that changes, or how many are left; read all the time.</summary>
    public Func<string>? NameNow { get; init; }
    public Func<string>? Count { get; init; }
    /// <summary>The one thing the game is waiting for: larger and in the colour of the game.</summary>
    public bool Main { get; init; }
}

/// <summary>
/// The bottom right corner of every game: what can be done, as buttons that can be clicked and that teach their keys. The scene
/// still handles the keys itself; a button and its key are to call the same method.
/// </summary>
public sealed partial class ActionBar : HBoxContainer
{
    private readonly List<ActionButton> _buttons = new();

    public static ActionBar Create(IEnumerable<GameAction> actions)
    {
        var bar = new ActionBar { Name = "ActionBar", MouseFilter = MouseFilterEnum.Ignore };
        bar.AddThemeConstantOverride("separation", Ui.Gap - 2);
        bar.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomRight);
        (bar.GrowHorizontal, bar.GrowVertical) = (GrowDirection.Begin, GrowDirection.Begin);
        bar.OffsetLeft = bar.OffsetRight = -Ui.Margin;
        bar.OffsetTop = bar.OffsetBottom = -Ui.Margin;
        foreach (var action in actions)
        {
            var button = new ActionButton(action);
            bar._buttons.Add(button);
            bar.AddChild(button);
        }
        return bar;
    }

    public override void _Process(double delta)
    {
        foreach (var button in _buttons) button.Refresh();
    }

    private sealed partial class ActionButton : Control
    {
        private readonly GameAction _action;
        private (bool On, bool Possible, string Name, string Count, bool Hover, bool Down) _shown;
        private bool _hover, _down;

        public ActionButton(GameAction action)
        {
            _action = action;
            _shown = (false, true, action.Name, "", false, false);
            Name = action.Name;
            CustomMinimumSize = action.Main ? new Vector2(116, 76) : new Vector2(76, 76);
            SizeFlagsVertical = SizeFlags.ShrinkEnd;
            TooltipText = $"{action.Name}  ({action.Key})\n{action.Tip}";
            MouseDefaultCursorShape = CursorShape.PointingHand;
            MouseEntered += () => _hover = true;
            MouseExited += () => _hover = _down = false;
        }

        public void Refresh()
        {
            Visible = _action.Shown?.Invoke() ?? true;
            if (!Visible) return;
            var now = (_action.On?.Invoke() ?? false, _action.Possible?.Invoke() ?? true, _action.NameNow?.Invoke() ?? _action.Name, _action.Count?.Invoke() ?? "", _hover, _down);
            if (now == _shown) return;
            _shown = now;
            QueueRedraw();
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left } click) return;
            AcceptEvent();
            bool pressed = _down && !click.Pressed;
            _down = click.Pressed;
            if (pressed && _hover && (_action.Possible?.Invoke() ?? true)) _action.Do();
        }

        public override void _Draw()
        {
            var c = Ui.Colours;
            var (on, possible, name, count, hover, down) = _shown;
            bool lit = on || _action.Main && possible;
            var back = lit ? c.Accent.Darkened(on ? 0.62f : 0.50f) with { A = 0.95f } : c.Panel;
            if (hover && possible) back = back.Lightened(down ? 0.02f : 0.10f);
            Ui.DrawBox(this, new Rect2(Vector2.Zero, Size), back, lit || hover && possible ? c.Accent : c.Edge, lit ? 2 : 1);
            var ink = possible ? c.Text : c.Dim with { A = 0.45f };
            const float icon = 28;
            DrawTextureRect(UiIcons.Get(_action.Icon), new Rect2((Size.X - icon) / 2, 17, icon, icon), false, on ? c.Accent : ink);
            float wide = Ui.Regular.GetStringSize(name, fontSize: Ui.Small).X;
            Ui.Write(this, new Vector2(Math.Max(3, (Size.X - wide) / 2), Size.Y - 11), name, Ui.Small, ink, Size.X - 6);
            Ui.Write(this, new Vector2(7, 17), _action.Key, 13, possible ? c.Accent : ink, bold: true);
            if (count.Length > 0) Ui.WriteRight(this, new Vector2(Size.X - 7, 17), count, 14, ink, bold: true);
        }
    }
}
