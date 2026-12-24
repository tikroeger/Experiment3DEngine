using System.Collections.Generic;
using Godot;
using Sim;

/// <summary>The flames of one kind of fuel.</summary>
/// <param name="Color">The middle of the flame; <see cref="FireStyle"/> has the core and the tips.</param>
public sealed record FlameLook(Color Color)
{
    /// <summary>Metres a single fire reaches at full strength. Several together burn higher.</summary>
    public float Height { get; init; } = 1.35f;
    /// <summary>Width of one tongue in metres.</summary>
    public float Width { get; init; } = 0.78f;
    /// <summary>Tongues, scraps and sparks, as a multiple of the usual number.</summary>
    public float Density { get; init; } = 1;
    /// <summary>Sparks for each fire. They are few: about one fire in three has one at 0.35.</summary>
    public float Sparks { get; init; } = 0.35f;
    /// <summary>How strongly what burns glows, 0 to 1.</summary>
    public float Embers { get; init; } = 0.8f;
}

/// <summary>What <see cref="FireView"/> looks like, as data. Vary it with <c>with</c>.</summary>
public sealed record FireStyle
{
    /// <summary>The hottest part of the flames, and their tips.</summary>
    public Color Core { get; init; } = new(1.0f, 0.88f, 0.42f);
    public Color Tip { get; init; } = new(0.93f, 0.27f, 0.06f);
    public float Brightness { get; init; } = 1.55f;
    /// <summary>1 is lively; lower is calmer.</summary>
    public float Speed { get; init; } = 1;
    public float Sway { get; init; } = 0.22f;
    /// <summary>What burns if <see cref="Fuels"/> does not name it.</summary>
    public FlameLook Flames { get; init; } = new(new Color(1.0f, 0.52f, 0.10f));
    /// <summary>By the name of the material or of the type of entity.</summary>
    public IReadOnlyDictionary<string, FlameLook> Fuels { get; init; } = new Dictionary<string, FlameLook>
    {
        ["cloth"] = new(new Color(1.0f, 0.58f, 0.14f)) { Height = 1.45f, Width = 0.62f, Embers = 0.5f, Sparks = 0.6f },
        ["oil"] = new(new Color(1.0f, 0.46f, 0.07f)) { Height = 1.25f, Width = 0.95f, Embers = 0, Sparks = 0.08f },
        ["coal"] = new(new Color(1.0f, 0.42f, 0.08f)) { Height = 0.70f, Width = 0.55f, Embers = 1, Sparks = 0.3f },
    };
    /// <summary>Seconds in which a new fire grows to its full size.</summary>
    public float GrowSeconds { get; init; } = 3;

    // ---- light ----

    public Color LightColor { get; init; } = new(1.0f, 0.60f, 0.26f);
    /// <summary>Strength of a light that <see cref="FireSim.Lights"/> gives as 255.</summary>
    public float LightEnergy { get; init; } = 2.6f;
    /// <summary>Metres added to the reach of the light.</summary>
    public float LightReach { get; init; } = 1.5f;
    /// <summary>How much the light flickers, 0 to 1.</summary>
    public float Flicker { get; init; } = 0.22f;
    /// <summary>Lights that would be closer to each other than this become one.</summary>
    public float LightSpacing { get; init; } = 4;
    /// <summary>
    /// How many of the lights, the strongest first, cast shadows, and so do not shine through walls. Each costs up to two
    /// more passes over what stands around it.
    /// </summary>
    public int ShadowLights { get; init; } = 2;
    /// <summary>A soft glow in the air around each light, 0 to 1.</summary>
    public float Halo { get; init; } = 0.20f;
    public float HaloRadius { get; init; } = 2.6f;

    // ---- what it leaves ----

    public Color CharColor { get; init; } = new(0.085f, 0.070f, 0.062f);
    /// <summary>How much of the burnt material's own colour is covered at most, 0 to 1.</summary>
    public float CharCover { get; init; } = 0.93f;
    public Color EmberColor { get; init; } = new(1.0f, 0.36f, 0.07f);
    public float EmberStrength { get; init; } = 1;

    // ---- short effects ----

    public Color Steam { get; init; } = new(0.93f, 0.95f, 0.98f, 0.55f);
    public Color Smoke { get; init; } = new(0.23f, 0.22f, 0.23f, 0.55f);
    public Color Ash { get; init; } = new(0.47f, 0.45f, 0.44f, 0.50f);
    /// <summary>Clouds in the air at the same time at most, over all fires.</summary>
    public int MaxPuffs { get; init; } = 96;
}
