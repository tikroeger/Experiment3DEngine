using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
/// Everything that sets the mood of a scene, as plain data: background, light, fog, colour
/// treatment and weather in the air. <see cref="LookRig"/> puts it on screen. A game picks a
/// preset or writes its own, e.g. <c>Look.Winter with { Weather = null }</c>.
/// </summary>
public sealed record Look
{
    public required string Name { get; init; }

    /// <summary>
    /// Background colour at the top and bottom edge of the screen. The camera always looks down,
    /// so this is what shows beyond the edge of the world, not a sky with a horizon.
    /// </summary>
    public required Color BackgroundTop { get; init; }
    public required Color BackgroundBottom { get; init; }

    /// <summary>
    /// Light without a direction: surfaces facing up get the first colour, surfaces facing down the
    /// second, walls a mix. It is all that lights a shadow, so it sets the colour of the shadows.
    /// </summary>
    public required Color AmbientAbove { get; init; }
    public required Color AmbientBelow { get; init; }
    public float AmbientEnergy { get; init; } = 0.5f;

    /// <summary>The one light that casts shadows over the whole scene: sun, moon or a skylight.</summary>
    public required SunLook Sun { get; init; }

    public FogLook? Fog { get; init; }

    public Godot.Environment.ToneMapper ToneMapper { get; init; } = Godot.Environment.ToneMapper.Filmic;
    public float Exposure { get; init; } = 1f;
    /// <summary>
    /// Brightness that becomes pure white. White snow in full light reaches the sum of sun and
    /// ambient energy; keep this above that sum or the snow turns into a flat white patch.
    /// </summary>
    public float White { get; init; } = 2f;

    public float Brightness { get; init; } = 1f;
    public float Contrast { get; init; } = 1f;
    public float Saturation { get; init; } = 1f;

    public OcclusionLook? Occlusion { get; init; } = new();

    public WeatherLook? Weather { get; init; }

    /// <summary>A soft halo around what is brighter than white: lamps, fire, a spark on brass. None unless a look asks for it.</summary>
    public GlowLook? Glow { get; init; }
    /// <summary>What polished metal mirrors. Without it metal is only as bright as the lamps on it, and turns almost black in a dark room.</summary>
    public ShineLook? Shine { get; init; }

    /// <summary>
    /// A look on the way from one to another. What only one of the two has (fog, glow, ...) stays as in <paramref name="a"/>, and so do the weather
    /// and the corners: these do not change by degrees.
    /// </summary>
    public static Look Between(Look a, Look b, float share)
    {
        if (share <= 0) return a;
        if (share >= 1) return b;
        float Mix(float x, float y) => Mathf.Lerp(x, y, share);
        return a with
        {
            BackgroundTop = a.BackgroundTop.Lerp(b.BackgroundTop, share), BackgroundBottom = a.BackgroundBottom.Lerp(b.BackgroundBottom, share),
            AmbientAbove = a.AmbientAbove.Lerp(b.AmbientAbove, share), AmbientBelow = a.AmbientBelow.Lerp(b.AmbientBelow, share), AmbientEnergy = Mix(a.AmbientEnergy, b.AmbientEnergy),
            Sun = a.Sun with
            {
                Elevation = Mix(a.Sun.Elevation, b.Sun.Elevation), Heading = Mix(a.Sun.Heading, b.Sun.Heading), Color = a.Sun.Color.Lerp(b.Sun.Color, share), Energy = Mix(a.Sun.Energy, b.Sun.Energy),
                ShadowOpacity = Mix(a.Sun.ShadowOpacity, b.Sun.ShadowOpacity), ShadowBlur = Mix(a.Sun.ShadowBlur, b.Sun.ShadowBlur),
            },
            Fog = a.Fog is { } f && b.Fog is { } g ? new(f.Color.Lerp(g.Color, share), Mix(f.Strength, g.Strength), Mix(f.Near, g.Near), Mix(f.Far, g.Far)) : a.Fog,
            Exposure = Mix(a.Exposure, b.Exposure), White = Mix(a.White, b.White), Brightness = Mix(a.Brightness, b.Brightness), Contrast = Mix(a.Contrast, b.Contrast), Saturation = Mix(a.Saturation, b.Saturation),
            Glow = a.Glow is { } h && b.Glow is { } i ? new(Mix(h.Strength, i.Strength), Mix(h.From, i.From), Mix(h.Wide, i.Wide)) : a.Glow,
            Shine = a.Shine is { } r && b.Shine is { } s ? new(r.Color.Lerp(s.Color, share), r.Room.Lerp(s.Room, share), Mix(r.Strength, s.Strength)) : a.Shine,
        };
    }

    // ---- presets ----

    /// <summary>Clear, even daylight without a mood of its own, for judging shapes and materials.</summary>
    public static readonly Look Neutral = new()
    {
        Name = "neutral",
        BackgroundTop = new Color(0.17f, 0.20f, 0.26f),
        BackgroundBottom = new Color(0.10f, 0.12f, 0.16f),
        AmbientAbove = new Color(0.62f, 0.70f, 0.86f),
        AmbientBelow = new Color(0.50f, 0.48f, 0.46f),
        AmbientEnergy = 0.55f,
        Sun = new SunLook(Elevation: 48, Heading: 150, new Color(1.0f, 0.96f, 0.89f), Energy: 1.15f),
    };

    /// <summary>A bright, festive winter morning: low warm sun, blue shadows, a few flakes in the air.</summary>
    public static readonly Look Winter = new()
    {
        Name = "winter",
        BackgroundTop = new Color(0.50f, 0.66f, 0.86f),
        BackgroundBottom = new Color(0.98f, 0.86f, 0.76f),
        AmbientAbove = new Color(0.55f, 0.71f, 1.0f),
        AmbientBelow = new Color(0.78f, 0.74f, 0.78f),
        AmbientEnergy = 0.66f,
        Sun = new SunLook(Elevation: 26, Heading: 205, new Color(1.0f, 0.86f, 0.66f), Energy: 1.75f) { ShadowBlur = 1.5f },
        Fog = new FogLook(new Color(0.80f, 0.84f, 0.93f), Strength: 0.45f, Near: 10, Far: 90),
        Contrast = 1.08f,
        Saturation = 1.12f,
        Weather = new WeatherLook(Count: 4000, Size: 0.16f, new Color(1f, 1f, 1f, 0.9f), Velocity: new Vector3(0.35f, -1.5f, 0.2f), Sway: 0.35f)
        {
            StaysOutdoors = true,
        },
    };

    /// <summary>A closed building after dark: moonlight from high windows, deep shadows, dust in the air.</summary>
    public static readonly Look Night = new()
    {
        Name = "night",
        BackgroundTop = new Color(0.17f, 0.20f, 0.28f),
        BackgroundBottom = new Color(0.11f, 0.12f, 0.16f),
        AmbientAbove = new Color(0.36f, 0.46f, 0.70f),
        AmbientBelow = new Color(0.40f, 0.30f, 0.26f),
        AmbientEnergy = 0.20f,
        Sun = new SunLook(Elevation: 50, Heading: 128, new Color(0.58f, 0.76f, 1.0f), Energy: 0.62f) { ShadowBlur = 2f },
        Fog = new FogLook(new Color(0.06f, 0.08f, 0.13f), Strength: 0.8f, Near: 0, Far: 30),
        Contrast = 1.25f,
        Saturation = 0.70f,
        Occlusion = new OcclusionLook { Intensity = 3f },
        Weather = new WeatherLook(Count: 1800, Size: 0.11f, new Color(0.80f, 0.87f, 1f, 0.6f), Velocity: new Vector3(0.10f, -0.05f, 0.07f), Sway: 0.6f)
        {
            Twinkle = 0.8f,
        },
    };

    public static readonly IReadOnlyList<Look> Presets = new[] { Neutral, Winter, Night };

    public static Look? Find(string name) => Presets.FirstOrDefault(p => p.Name == name);

    /// <summary>The preset after this one, going round; the first one for a look that is not a preset.</summary>
    public Look Next()
    {
        int i = Presets.ToList().FindIndex(p => p.Name == Name);
        return Presets[(i + 1) % Presets.Count];
    }
}

/// <param name="Elevation">Degrees above the horizon.</param>
/// <param name="Heading">Degrees around the vertical axis.</param>
public sealed record SunLook(float Elevation, float Heading, Color Color, float Energy)
{
    public bool Shadows { get; init; } = true;
    /// <summary>1 lets no sunlight into the shadows, 0 makes them invisible.</summary>
    public float ShadowOpacity { get; init; } = 1f;
    /// <summary>
    /// Softness of the shadow edge, in steps of the shadow map. The map follows the zoom, so an
    /// edge looks about equally soft on screen at every zoom level.
    /// </summary>
    public float ShadowBlur { get; init; } = 1f;
}

/// <summary>Haze that thickens with the distance from the viewer, i.e. towards the top of the screen.</summary>
/// <param name="Strength">How much of the fog colour covers the farthest things, 0–1.</param>
/// <param name="Near">Where it starts, in metres behind the point the camera looks at (negative: in front).</param>
/// <param name="Far">Where it reaches full strength, measured the same way.</param>
public sealed record FogLook(Color Color, float Strength, float Near, float Far);

/// <summary>Darkening of corners and crevices.</summary>
public sealed record OcclusionLook
{
    /// <summary>
    /// How far a wall or edge darkens its surroundings. In an orthographic view Godot needs a far
    /// larger number than the visible effect suggests: 5 shades the corners of a room, while 1
    /// leaves only stray dark spots.
    /// </summary>
    public float Radius { get; init; } = 5f;
    public float Intensity { get; init; } = 2f;
    public float Power { get; init; } = 1.5f;
    /// <summary>How much it also darkens sunlit surfaces, 0–1. A little keeps corners visible in the sun.</summary>
    public float InSunlight { get; init; } = 0.15f;
}

/// <summary>Small soft specks in the air: snow, dust, ash, embers.</summary>
/// <param name="Count">Specks in the whole volume around the view, roughly a fifth of them on screen.</param>
/// <param name="Size">Diameter in metres at a medium zoom of 30; it keeps its size on screen at other zooms.</param>
/// <param name="Velocity">Metres per second at that zoom, y pointing up.</param>
/// <param name="Sway">How far each speck wanders sideways, in metres at that zoom.</param>
public sealed record WeatherLook(int Count, float Size, Color Color, Vector3 Velocity, float Sway)
{
    /// <summary>How much specks fade in and out while they turn in the light, 0–1.</summary>
    public float Twinkle { get; init; }
    /// <summary>Leave out <see cref="LookRig.Indoors"/>, so it does not snow into a house whose roof is hidden.</summary>
    public bool StaysOutdoors { get; init; }
}

/// <param name="Strength">How bright the halo is.</param>
/// <param name="From">Brightness from which a thing has one; 1 is white paper in full light.</param>
/// <param name="Wide">0 keeps it close around the light, 1 spreads it far.</param>
public sealed record GlowLook(float Strength = 0.6f, float From = 1.0f, float Wide = 0.5f);

/// <summary>
/// The room as metal mirrors it: tall lit windows all around, and a dark floor. It is not the real room but one that suits every place in it,
/// which nobody notices on round and moving parts.
/// </summary>
/// <param name="Color">Colour of the windows and lamps.</param>
/// <param name="Room">Colour between them.</param>
public sealed record ShineLook(Color Color, Color Room, float Strength = 2f);
