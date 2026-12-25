using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>A game that can be started from <see cref="StartScreen"/> and the menu.</summary>
public sealed record GameEntry(string Scene, string Title, string About, UiStyle Style)
{
    public static readonly IReadOnlyList<GameEntry> All = new[]
    {
        new GameEntry("heist", "The Lantern Street Museum", "Three thieves, one night, one crown. Stay in the dark.", UiStyle.Heist),
        new GameEntry("brigade", "Hold the Stairs", "A burning house and a crew of four. Get everybody out.", UiStyle.Brigade),
        new GameEntry("tide", "Low Water", "A house that the sea comes into, and what happened in it.", UiStyle.Tide),
        new GameEntry("opera", "Full House", "Run an opera that something else calls its home.", UiStyle.Opera),
        new GameEntry("haunt", "Notice to Quit", "Clear out an old house in one night. Somebody still lives there.", UiStyle.Haunt),
        new GameEntry("traps", "The Temple of Traps", "Two explorers, one idol, and a floor that is not to be trusted.", UiStyle.Temple),
        new GameEntry("tomb", "The Weighing Queen", "One light, one strong, and a tomb in which everything is a scale.", UiStyle.Tomb),
        new GameEntry("plant", "The Steam Plant", "Fire, water, pressure. Build it, and keep it from going up.", UiStyle.Plant),
        new GameEntry("snow", "Snow Day", "Dig yourself out and catch the bus to work.", UiStyle.Snow),
    };

    public string Path => $"res://{Scene}.tscn";
}

/// <summary>
/// The pause menu of every game, on Escape: go on, save, load, help, start again, settings, other games, quit. A game leaves out
/// what it does not have by passing null. The scene stops its clock while <see cref="Open"/>.
/// </summary>
public sealed partial class GameMenu : Control
{
    private Sheet _sheet = null!;

    public bool Open => _sheet.Visible;

    /// <summary>What the game can do. Null where it cannot.</summary>
    public Action? Save { get; init; }
    public Action? Load { get; init; }
    public Action? Help { get; init; }
    public Action? Restart { get; init; }
    /// <summary>The game asks by itself before it starts again; else the menu does.</summary>
    public bool RestartAsks { get; init; }

    public override void _Ready()
    {
        Name = "GameMenu";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _sheet = Sheet.Create();
        AddChild(_sheet);
    }

    public void Close() => _sheet.Close();

    public void Pause()
    {
        var rows = new VBoxContainer();
        rows.AddThemeConstantOverride("separation", 10);
        void Row(string text, string icon, string key, Action? act, bool main = false)
        {
            if (act == null) return;
            var button = Ui.Button(text, () =>
            {
                _sheet.Close();
                act();
            }, icon);
            button.Alignment = HorizontalAlignment.Left;
            button.CustomMinimumSize = new Vector2(0, 48);
            if (main) Sheet.MakeMain(button);
            if (key.Length > 0)
            {
                var hint = new Label { Text = key, MouseFilter = MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
                hint.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, margin: 14);
                hint.AddThemeFontSizeOverride("font_size", Ui.Small);
                hint.AddThemeColorOverride("font_color", main ? new Color(0.08f, 0.07f, 0.06f) : Ui.Colours.Dim);
                button.AddChild(hint);
            }
            rows.AddChild(button);
        }
        Row("Go on", "play", "Esc", () => { }, main: true);
        Row("Save", "save", "F5", Save);
        Row("Load the last save", "folder-open", "F9", Load);
        Row("Help", "circle-question-mark", "H", Help);
        Row("Start again", "rotate-ccw", "F8", Restart == null ? null : AskRestart);
        Row("Settings", "settings", "", Settings);
        Row("Other games", "log-out", "", () => Leave(() => GetTree().ChangeSceneToFile(StartScreen.Path)));
        Row("Quit", "door-open", "", () => Leave(() => GetTree().Quit()));
        _sheet.Show("Paused", rows, 380);
    }

    /// <summary>Is there nothing to lose, as before the first step or after the end? Then leaving asks no question.</summary>
    public Func<bool>? NothingToLose { get; init; }

    private void AskRestart()
    {
        if (RestartAsks || NothingToLose?.Invoke() == true) Restart!();
        else
            _sheet.Show("Start again?", "[center]This one is given up.[/center]", 460, ("Stay", "undo-2", Pause), ("Start again", "rotate-ccw", () =>
            {
                _sheet.Close();
                Restart!();
            }));
    }

    private void Leave(Action go)
    {
        if (NothingToLose?.Invoke() == true)
        {
            go();
            return;
        }
        var answers = new List<(string, string, Action)> { ("Stay", "undo-2", Pause) };
        if (Save != null)
            answers.Add(("Save and leave", "save", () =>
            {
                Save();
                go();
            }));
        answers.Add(("Leave", "door-open", go));
        _sheet.Show("Leave the game?", $"[center]{(Save != null ? "What you have not saved is lost." : "This game cannot be saved yet: you will start from the beginning next time.")}[/center]", 560, answers.ToArray());
    }

    public void Settings() => ShowSettings(_sheet, Pause);

    /// <summary>The settings, on any sheet. They work at once and are kept.</summary>
    public static void ShowSettings(Sheet sheet, Action back)
    {
        var rows = new VBoxContainer();
        rows.AddThemeConstantOverride("separation", 18);
        void Choice(string name, string about, IReadOnlyList<string> options, int now, Action<int> set)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            var words = Ui.RichText(270);
            words.Text = $"{name}\n[font_size={Ui.Small}]{Ui.Tint(Ui.Colours.Dim, about)}[/font_size]";
            row.AddChild(words);
            for (int i = 0; i < options.Count; i++)
            {
                int which = i;
                var button = Ui.Button(options[i], () =>
                {
                    set(which);
                    ShowSettings(sheet, back);
                });
                button.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                if (i == now) Sheet.MakeMain(button);
                row.AddChild(button);
            }
            rows.AddChild(row);
        }
        var window = sheet.GetWindow();
        Choice("Size of words", "And of buttons and panels", UiSettings.TextSizeNames, UiSettings.TextSize, i => UiSettings.Set(window, textSize: i));
        Choice("Window", "", new[] { "Window", "Full screen" }, UiSettings.FullScreen ? 1 : 0, i => UiSettings.Set(window, fullScreen: i == 1));
        Choice("Picture", "Choose Fast if the game stutters", new[] { "Fast", "Sharp" }, UiSettings.FullSharpness ? 1 : 0, i => UiSettings.Set(window, fullSharpness: i == 1));
        sheet.Show("Settings", rows, 720, ("Back", "undo-2", back));
    }

    /// <summary>Keys while the menu is open, also those written beside its rows; true if the key was for it.</summary>
    public bool KeyPressed(Key key)
    {
        if (!Open) return false;
        var act = key switch { Key.F5 => Save, Key.F9 => Load, Key.H or Key.F1 => Help, Key.F8 when Restart != null => AskRestart, _ => null };
        if (act != null || key is Key.Escape or Key.P) Close();
        act?.Invoke();
        return true;
    }
}
