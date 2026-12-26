using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

/// <summary>The first thing one sees: all the games, a click away. <c>start.tscn</c>, and the main scene.</summary>
public sealed partial class StartScreen : Control
{
    public const string Path = "res://start.tscn";
    private Sheet _sheet = null!;
    private string? _picture;
    private int _frames;
    private readonly List<Button> _cards = new();

    public override void _Ready()
    {
        string? Asked(string name) => OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith(name, StringComparison.Ordinal))?[name.Length..];
        _picture = Asked("--shot=") ?? Asked("--picture=");
        Ui.Use(UiStyle.Plain, this);
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var back = new ColorRect { Color = new Color(0.065f, 0.075f, 0.110f), MouseFilter = MouseFilterEnum.Ignore };
        back.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(back);

        var middle = new CenterContainer();
        middle.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(middle);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 28);
        middle.AddChild(column);
        column.AddChild(Ui.Heading("What shall we play?", 46));
        var grid = new GridContainer { Columns = 4 };
        grid.AddThemeConstantOverride("h_separation", 18);
        grid.AddThemeConstantOverride("v_separation", 18);
        column.AddChild(grid);
        foreach (var game in GameEntry.All)
        {
            var card = Card(game);
            _cards.Add(card);
            grid.AddChild(card);
        }
        Fit();
        Resized += Fit;

        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 12);
        row.AddChild(Ui.Button("Settings", () => GameMenu.ShowSettings(_sheet, _sheet.Close), "settings"));
        // No game, so it has no card.
        row.AddChild(Ui.Button("Listening room", () => GetTree().ChangeSceneToFile(ListenMain.Path), "volume-2"));
        row.AddChild(Ui.Button("Quit", () => GetTree().Quit(), "door-open"));
        column.AddChild(row);
        _sheet = Sheet.Create();
        AddChild(_sheet);
        if (OS.GetCmdlineUserArgs().Contains("--menus")) _ = Run();
    }

    /// <summary>
    /// `--shot=/path.png` takes a picture and quits, `--picture=` the same in the window and with the settings a player gets.
    /// `--menus` clicks through the settings and into the first game, and quits, with 0 if all went as it should.
    /// </summary>
    private async Task Run()
    {
        var tree = GetTree();
        async Task Click(Func<Button, bool> which)
        {
            for (int i = 0; i < 5; i++) await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            var button = FindChildren("*", "Button", owned: false).Cast<Button>().Last(b => b.IsVisibleInTree() && which(b));
            var at = GetWindow().GetFinalTransform() * button.GetGlobalRect().GetCenter();
            foreach (bool pressed in new[] { true, false })
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = at, GlobalPosition = at });
            for (int i = 0; i < 5; i++) await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
        try
        {
            await Click(b => b.Text == "Settings");
            await Click(b => b.Text == "Small");
            await Click(b => b.Text == "Normal");
            if (UiSettings.TextSize != 1) throw new InvalidOperationException("the size of words was not set");
            await Click(b => b.Text == "Large");
            await Click(b => b.Text == "Back");
            if (_sheet.Visible || UiSettings.TextSize != 2) throw new InvalidOperationException("the settings did not go away, or were not kept");
            if (_cards[^1].GetGlobalRect().End.X > GetViewportRect().Size.X || _cards[0].GlobalPosition.X < 0) throw new InvalidOperationException("the games do not fit on the screen");
            tree.CreateTimer(4).Timeout += () => tree.Quit(tree.CurrentScene?.SceneFilePath == GameEntry.All[0].Path ? 0 : 1); // whichever game comes first
            await Click(b => b == _cards[0]);
        }
        catch (Exception e)
        {
            GD.PrintErr($"menus FAILED: {e.Message}");
            tree.Quit(1);
        }
    }

    /// <summary>Four games side by side, also where large words leave little room.</summary>
    private void Fit()
    {
        float wide = Mathf.Min(320, (GetViewportRect().Size.X - 2 * Ui.Margin - 3 * 18) / 4);
        foreach (var card in _cards) card.CustomMinimumSize = new Vector2(wide, 230);
    }

    private Button Card(GameEntry game)
    {
        var c = game.Style.Colours;
        var card = Ui.Button("", () => GetTree().ChangeSceneToFile(game.Path));
        StyleBoxFlat Face(Color color, Color edge, int width)
        {
            var box = Ui.Box(color, 0, edge, width);
            box.SetCornerRadiusAll(game.Style.Corner + 4);
            return box;
        }
        card.AddThemeStyleboxOverride("normal", Face(c.Raised, c.Accent with { A = 0.35f }, 1));
        card.AddThemeStyleboxOverride("hover", Face(c.Raised.Lightened(0.09f), c.Accent, 3));
        card.AddThemeStyleboxOverride("pressed", Face(c.Raised, c.Accent, 3));
        var column = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
        column.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, margin: 20);
        column.AddThemeConstantOverride("separation", 14);
        var title = new Label { Text = game.Title, HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = MouseFilterEnum.Ignore };
        title.AddThemeFontOverride("font", Ui.Face(game.Style.TitleFont));
        title.AddThemeFontSizeOverride("font_size", (int)(32 * game.Style.TitleScale));
        title.AddThemeColorOverride("font_color", c.Accent);
        var about = new Label { Text = game.About, HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = MouseFilterEnum.Ignore };
        about.AddThemeColorOverride("font_color", c.Text);
        column.AddChild(title);
        column.AddChild(about);
        card.AddChild(column);
        return card;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Keycode: Key.Escape }) _sheet.Close();
    }

    public override void _Process(double delta)
    {
        if (_picture == null || ++_frames != 30) return;
        GetViewport().Picture().SavePng(_picture);
        GetTree().Quit();
    }
}
