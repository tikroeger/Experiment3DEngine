using System.Collections.Generic;
using Godot;

/// <summary>What the colours of a screen mean. Marks drawn in the world take theirs from here too, so that both agree.</summary>
public sealed record UiColours
{
    /// <summary>Behind words, letting a little of the world through; and a lighter one for what can be clicked on it.</summary>
    public Color Panel { get; init; } = new(0.055f, 0.065f, 0.095f, 0.88f);
    public Color Raised { get; init; } = new(0.13f, 0.15f, 0.20f, 0.95f);
    public Color Edge { get; init; } = new(1, 1, 1, 0.10f);
    /// <summary>Words, and words that matter less.</summary>
    public Color Text { get; init; } = new(0.96f, 0.95f, 0.91f);
    public Color Dim { get; init; } = new(0.70f, 0.73f, 0.79f);
    /// <summary>The colour of the game: titles, what is chosen, what to do next.</summary>
    public Color Accent { get; init; } = new(1f, 0.80f, 0.38f);
    public Color Good { get; init; } = new(0.50f, 0.88f, 0.58f);
    public Color Warn { get; init; } = new(1f, 0.66f, 0.24f);
    public Color Bad { get; init; } = new(1f, 0.43f, 0.36f);
    /// <summary>On the ground: where a click walks to, and where something is aimed.</summary>
    public Color Walk { get; init; } = new(0.45f, 1f, 0.65f);
    public Color Aim { get; init; } = new(1f, 0.85f, 0.35f);

    /// <summary>The people one leads, in the order of their number keys; far apart also for those who confuse red and green.</summary>
    public static readonly IReadOnlyList<Color> Party = new Color[] { new(0.33f, 0.76f, 1f), new(1f, 0.62f, 0.24f), new(0.78f, 0.52f, 1f), new(0.98f, 0.86f, 0.36f), new(0.40f, 0.85f, 0.62f) };
}

/// <summary>How the screen of a game looks, as data: <see cref="Ui.Use"/> puts it on. Words are the same in all games, titles are not.</summary>
public sealed record UiStyle(string Name, string TitleFont)
{
    public UiColours Colours { get; init; } = new();
    /// <summary>Title fonts run large or small; this evens them out.</summary>
    public float TitleScale { get; init; } = 1;
    /// <summary>How round the corners of panels are, in pixels.</summary>
    public int Corner { get; init; } = 10;
    /// <summary>Panels have stepped corners and a double line of <see cref="UiColours.Edge"/>, see <see cref="DecoFrame"/>.</summary>
    public bool Deco { get; init; }

    public static readonly UiStyle Plain = new("plain", "BebasNeue") { TitleScale = 1.15f };
    public static readonly UiStyle Heist = new("heist", "Limelight") { Corner = 4 };
    public static readonly UiStyle Haunt = new("haunt", "IMFellEnglishSC")
    {
        TitleScale = 1.15f, Corner = 3,
        Colours = new() { Panel = new(0.065f, 0.050f, 0.045f, 0.90f), Raised = new(0.17f, 0.13f, 0.11f, 0.95f), Accent = new(0.96f, 0.66f, 0.36f), Text = new(0.95f, 0.91f, 0.84f), Dim = new(0.76f, 0.70f, 0.63f) },
    };
    public static readonly UiStyle Brigade = new("brigade", "BebasNeue") { TitleScale = 1.2f, Corner = 6, Colours = new() { Accent = new(1f, 0.70f, 0.26f) } };
    public static readonly UiStyle Tide = new("tide", "CormorantSC")
    {
        TitleScale = 1.15f, Corner = 5,
        Colours = new() { Panel = new(0.030f, 0.080f, 0.105f, 0.90f), Raised = new(0.07f, 0.17f, 0.21f, 0.95f), Accent = new(0.62f, 0.88f, 0.90f), Dim = new(0.64f, 0.76f, 0.80f) },
    };
    public static readonly UiStyle Opera = new("opera", "CinzelDecorative")
    {
        TitleScale = 0.9f, Corner = 3,
        Colours = new() { Panel = new(0.080f, 0.040f, 0.075f, 0.92f), Raised = new(0.20f, 0.09f, 0.15f, 0.95f), Accent = new(0.95f, 0.76f, 0.42f), Dim = new(0.78f, 0.69f, 0.75f) },
    };
    public static readonly UiStyle Plant = new("plant", "AlfaSlabOne")
    {
        TitleScale = 0.85f, Corner = 5,
        Colours = new() { Panel = new(0.085f, 0.070f, 0.055f, 0.92f), Raised = new(0.20f, 0.16f, 0.12f, 0.95f), Accent = new(0.96f, 0.68f, 0.32f), Dim = new(0.77f, 0.72f, 0.65f) },
    };
    /// <summary>The steam game: Art Deco in bottle green and brass. Words have 10:1 or more against every panel, dim ones and warnings at least 5:1.</summary>
    public static readonly UiStyle Steam = new("steam", "Limelight")
    {
        Corner = 0, Deco = true,
        Colours = new()
        {
            Panel = new(0.050f, 0.075f, 0.065f, 0.94f), Raised = new(0.10f, 0.16f, 0.135f, 0.96f), Edge = new(0.93f, 0.70f, 0.36f, 0.75f), Accent = new(0.93f, 0.70f, 0.36f),
            Text = new(0.95f, 0.90f, 0.78f), Dim = new(0.72f, 0.67f, 0.55f), Bad = new(1f, 0.46f, 0.35f),
        },
    };
    public static readonly UiStyle Temple = new("temple", "MarcellusSC")
    {
        TitleScale = 1.05f, Corner = 3,
        Colours = new() { Panel = new(0.115f, 0.080f, 0.050f, 0.92f), Raised = new(0.24f, 0.17f, 0.11f, 0.95f), Accent = new(0.98f, 0.79f, 0.38f), Dim = new(0.81f, 0.74f, 0.63f) },
    };
    public static readonly UiStyle Tomb = new("tomb", "MarcellusSC")
    {
        TitleScale = 1.05f, Corner = 4,
        Colours = new() { Panel = new(0.035f, 0.070f, 0.130f, 0.91f), Raised = new(0.07f, 0.15f, 0.26f, 0.95f), Accent = new(1f, 0.80f, 0.34f), Text = new(0.98f, 0.95f, 0.88f), Dim = new(0.72f, 0.78f, 0.85f) },
    };
    public static readonly UiStyle Snow = new("snow", "LilitaOne")
    {
        Corner = 14,
        Colours = new() { Panel = new(0.075f, 0.125f, 0.225f, 0.88f), Raised = new(0.15f, 0.23f, 0.38f, 0.95f), Accent = new(1f, 0.80f, 0.32f), Dim = new(0.75f, 0.82f, 0.92f) },
    };
}
