using System;
using System.Collections.Generic;
using Godot;

/// <summary>A menu that opens where one clicks, with a line for each thing that can be done there.</summary>
public partial class ChoiceMenu : PopupMenu
{
    private readonly List<Action?> _choices = new();

    public ChoiceMenu()
    {
        Name = "ChoiceMenu";
        IndexPressed += index =>
        {
            if (index < _choices.Count) _choices[(int)index]?.Invoke();
        };
    }

    /// <summary>
    /// Opens the menu. Things may change while it is open, so a choice has to check whether it can still be made.
    /// </summary>
    /// <param name="choices">What each line says and does; a line that does nothing is greyed out.</param>
    public void Open(Vector2 at, IEnumerable<(string Label, Action? Do)> choices)
    {
        Clear();
        _choices.Clear();
        foreach (var (label, action) in choices)
        {
            AddItem(label);
            SetItemDisabled(_choices.Count, action == null);
            _choices.Add(action);
        }
        if (_choices.Count == 0) return;
        ResetSize();
        Position = (Vector2I)at;
        Popup();
    }
}
