using Godot;
using Sim;

/// <summary>
/// The rooms around the machines of a steam plant, 1880 to 1920, dark and warm: what they are built of, how they are lit, and their fittings in iron,
/// brass and opal glass. Fittings stand on the ground or, where noted, hang on a wall that faces +Z.
/// </summary>
public static class SteamHall
{
    /// <summary>After dark, lit by lamps and fires; a little blue comes in from outside, which makes the lamps look warmer.</summary>
    public static readonly Look Light = Look.Neutral with
    {
        Name = "steam hall",
        BackgroundTop = new Color(0.035f, 0.030f, 0.035f), BackgroundBottom = new Color(0.075f, 0.045f, 0.030f),
        AmbientAbove = new Color(0.62f, 0.46f, 0.34f), AmbientBelow = new Color(0.34f, 0.18f, 0.11f), AmbientEnergy = 0.36f,
        Sun = new SunLook(Elevation: 52, Heading: 60, new Color(0.62f, 0.66f, 0.86f), Energy: 0.32f) { ShadowBlur = 2.5f },
        Fog = new FogLook(new Color(0.10f, 0.055f, 0.030f), Strength: 0.35f, Near: 0, Far: 30),
        White = 2.6f, Contrast = 1.10f, Saturation = 1.06f,
        Occlusion = new OcclusionLook { Intensity = 2.4f },
        Weather = new WeatherLook(Count: 900, Size: 0.07f, new Color(1f, 0.78f, 0.48f, 0.35f), Velocity: new Vector3(0.05f, 0.05f, 0.03f), Sway: 0.7f) { Twinkle = 0.8f },
        Glow = new GlowLook(Strength: 0.55f, From: 1.15f, Wide: 0.7f),
        Shine = new ShineLook(new Color(1f, 0.66f, 0.34f), new Color(0.20f, 0.11f, 0.065f), 2.6f),
    };

    /// <summary>The same place out of doors at dusk: light enough that black smoke stands out against the sky, since one reads the fire by it.</summary>
    public static readonly Look Dusk = Light with
    {
        Name = "steam dusk",
        BackgroundTop = new Color(0.20f, 0.19f, 0.25f), BackgroundBottom = new Color(0.46f, 0.27f, 0.17f),
        AmbientAbove = new Color(0.60f, 0.54f, 0.58f), AmbientBelow = new Color(0.42f, 0.24f, 0.16f), AmbientEnergy = 0.46f,
        Sun = new SunLook(Elevation: 24, Heading: 62, new Color(1f, 0.62f, 0.38f), Energy: 0.75f) { ShadowBlur = 2f },
        Fog = new FogLook(new Color(0.26f, 0.17f, 0.13f), Strength: 0.30f, Near: 0, Far: 40),
    };

    /// <summary>The hours of a day in a sooty town, from which <see cref="At"/> mixes. It never gets as bright as in the country, and brass and lamps stay the warmest things in it.</summary>
    private static readonly (float Hour, Look Look)[] Hours = MakeHours();

    private static (float, Look)[] MakeHours()
    {
        static Color C(float r, float g, float b) => new(r, g, b);
        static Look Sky(string name, Color top, Color bottom, Color above, Color below, float ambient, SunLook sun, Color haze, float strength, Color mirrored, Color room) => Light with
        {
            Name = name, BackgroundTop = top, BackgroundBottom = bottom, AmbientAbove = above, AmbientBelow = below, AmbientEnergy = ambient, Sun = sun,
            Fog = new FogLook(haze, strength, Near: 0, Far: 40), Shine = new ShineLook(mirrored, room, 2.4f),
        };
        static SunLook Sun(float high, float from, Color color, float energy, float blur = 1.6f) => new(high, from, color, energy) { ShadowBlur = blur };

        // The sun comes from the left in the morning, from the front at noon and from the right in the evening; the camera looks to the back.
        // Morning is cool and misty, the afternoon golden and dusty: by the shadows alone nobody would tell one from the other.
        var grey = Sky("dawn", C(0.20f, 0.26f, 0.36f), C(0.47f, 0.45f, 0.48f), C(0.52f, 0.62f, 0.80f), C(0.28f, 0.25f, 0.27f), 0.56f, Sun(9, -66, C(0.95f, 0.78f, 0.70f), 0.28f, 2.5f), C(0.36f, 0.40f, 0.48f), 0.60f, C(0.76f, 0.78f, 0.84f), C(0.16f, 0.17f, 0.21f));
        var morning = Sky("morning", C(0.50f, 0.60f, 0.70f), C(0.80f, 0.79f, 0.70f), C(0.66f, 0.76f, 0.90f), C(0.38f, 0.35f, 0.33f), 0.60f, Sun(24, -48, C(1f, 0.93f, 0.74f), 1.15f), C(0.68f, 0.73f, 0.77f), 0.58f, C(0.98f, 0.95f, 0.86f), C(0.27f, 0.28f, 0.30f));
        var noon = Sky("noon", C(0.53f, 0.59f, 0.63f), C(0.76f, 0.74f, 0.67f), C(0.76f, 0.81f, 0.86f), C(0.44f, 0.39f, 0.35f), 0.58f, Sun(58, 12, C(1f, 0.95f, 0.84f), 1.15f), C(0.62f, 0.63f, 0.62f), 0.28f, C(0.98f, 0.95f, 0.88f), C(0.29f, 0.29f, 0.29f));
        var afternoon = Sky("afternoon", C(0.50f, 0.45f, 0.38f), C(0.84f, 0.60f, 0.30f), C(0.72f, 0.63f, 0.56f), C(0.50f, 0.33f, 0.20f), 0.52f, Sun(27, 58, C(1f, 0.80f, 0.52f), 1.35f), C(0.62f, 0.50f, 0.36f), 0.42f, C(1f, 0.84f, 0.62f), C(0.28f, 0.23f, 0.19f));
        var sunset = Sky("sunset", C(0.24f, 0.24f, 0.34f), C(0.60f, 0.36f, 0.22f), C(0.52f, 0.58f, 0.76f), C(0.36f, 0.27f, 0.22f), 0.56f, Sun(12, 80, C(1f, 0.67f, 0.40f), 0.90f, 2f), C(0.32f, 0.24f, 0.23f), 0.36f, C(1f, 0.62f, 0.34f), C(0.22f, 0.14f, 0.11f));
        var blue = Sky("nightfall", C(0.075f, 0.085f, 0.15f), C(0.21f, 0.13f, 0.14f), C(0.42f, 0.44f, 0.62f), C(0.32f, 0.20f, 0.16f), 0.40f, Sun(7, 84, C(0.80f, 0.60f, 0.66f), 0.10f, 2.5f), C(0.13f, 0.10f, 0.13f), 0.36f, C(1f, 0.66f, 0.38f), C(0.19f, 0.12f, 0.09f));
        // Cooler and darker than the hall: here the lamps bring the warmth.
        var night = Sky("night", C(0.012f, 0.018f, 0.040f), C(0.026f, 0.030f, 0.048f), C(0.31f, 0.42f, 0.70f), C(0.14f, 0.145f, 0.18f), 0.24f, Light.Sun with { Energy = 0.17f, Color = C(0.42f, 0.62f, 1f) }, C(0.022f, 0.030f, 0.058f), 0.40f, C(1f, 0.66f, 0.36f), C(0.17f, 0.11f, 0.085f));
        // What metal mirrors falls on everything else as well, and it is warm: it has to fade with the day, or the street stays violet and bright all night.
        sunset = sunset with { Shine = new(C(1f, 0.72f, 0.50f), C(0.18f, 0.14f, 0.13f), 2.0f) };
        blue = blue with { Shine = new(C(1f, 0.70f, 0.46f), C(0.12f, 0.095f, 0.09f), 1.4f) };
        night = night with { Shine = new(C(1f, 0.70f, 0.44f), C(0.085f, 0.075f, 0.075f), 0.90f) };
        return new[] { (5.0f, night), (6.0f, grey), (7.6f, morning), (11.0f, noon), (13.5f, noon with { Sun = noon.Sun with { Heading = 30, Elevation = 54 } }), (16.5f, afternoon), (18.4f, sunset), (19.3f, blue), (20.3f, night) };
    }

    /// <summary>The yard at an hour of the day, 0 to 24: grey dawn at six, sun until half past six in the evening, dark from eight.</summary>
    public static Look At(float hour)
    {
        if (hour <= Hours[0].Hour) return Hours[0].Look;
        for (int i = 1; i < Hours.Length; i++)
            if (hour < Hours[i].Hour) return Look.Between(Hours[i - 1].Look, Hours[i].Look, (hour - Hours[i - 1].Hour) / (Hours[i].Hour - Hours[i - 1].Hour));
        return Hours[^1].Look;
    }

    /// <summary>What walls and floors are made of, by name: "hall_tile" on the floor, "green_tile" low on walls, "hall_wall" above, "stokehold" where coal lies, "hall_boards".</summary>
    public static void AddMaterials(MaterialTable table)
    {
        void Add(string name, float r, float g, float b, Laid laid, Color joints, float worn)
        {
            if (!table.TryId(name, out _)) table.Add(new MaterialDef(name, MaterialKind.Solid, r, g, b));
            SurfaceLook.Grains[name] = new SurfaceGrain(joints, default) { Laid = laid, Worn = worn };
        }
        Add("hall_tile", 0.27f, 0.095f, 0.070f, Laid.Chequer, new Color(0.115f, 0.090f, 0.080f), 0.25f);
        Add("green_tile", 0.095f, 0.27f, 0.20f, Laid.Tile, new Color(0.030f, 0.045f, 0.035f), 0.15f);
        Add("hall_wall", 0.47f, 0.33f, 0.215f, Laid.Plaster, default, 0.35f);
        Add("stokehold", 0.30f, 0.20f, 0.165f, Laid.Brick, new Color(0.07f, 0.055f, 0.05f), 0.7f);
        Add("hall_boards", 0.34f, 0.18f, 0.09f, Laid.Boards, new Color(0.05f, 0.03f, 0.02f), 0.3f);
        Add("yard_brick", 0.44f, 0.17f, 0.11f, Laid.Brick, new Color(0.17f, 0.12f, 0.095f), 0.4f);
        // In one plain tone a heap of it looked like a sheet of paper that somebody had dropped.
        SurfaceLook.Grains["ash"] = new SurfaceGrain(new(0.115f, 0.105f, 0.10f), new(0.34f, 0.315f, 0.29f)) { Crumbs = 7, Strength = 1, Pebbles = 0, Patches = 0.92f };
    }

    private static readonly Color LampLight = new(1f, 0.74f, 0.44f);
    private static Material Brass => Stuff.Metal(new(0.90f, 0.64f, 0.27f), 0.24f);
    private static Material Iron => Stuff.Enamel(SteamProps.Black, 0.40f);
    private static Material Green => Stuff.Enamel(SteamProps.Bottle, 0.30f);

    private static void Turned(ModelBuilder b, Material m, float y, int sides, params (float, float)[] outline) => b.Add(ModelKit.Turned(m, sides, 35, outline), new(0, y, 0));

    /// <summary>A slender cast-iron column with a stepped foot, flutes and a fan of leaves under the ceiling.</summary>
    public static Node3D Column(float high)
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Box(Iron, new(0.56f, 0.14f, 0.56f), 0.015f), new(0, 0.07f, 0));
        b.Add(ModelKit.Box(Iron, new(0.46f, 0.14f, 0.46f), 0.015f), new(0, 0.21f, 0));
        Turned(b, Green, 0.28f, 28, (0.21f, 0), (0.21f, 0.10f), (0.17f, 0.14f), (0.16f, 1.10f), (0.19f, 1.13f), (0.19f, 1.20f), (0.125f, 1.26f), (0.105f, high - 1.10f));
        foreach (float y in new[] { 0.42f, 1.44f, high - 0.86f }) Turned(b, Brass, y, 28, (0.10f, 0), (y < 1 ? 0.185f : 0.205f, 0), (y < 1 ? 0.185f : 0.205f, 0.035f), (0.10f, 0.035f));
        for (int i = 0; i < 10; i++) // flutes, as raised ribs
        {
            var way = Vector3.Right.Rotated(Vector3.Up, i * Mathf.Tau / 10);
            b.Rod(Green, way * 0.160f + Vector3.Up * 0.52f, way * 0.160f + Vector3.Up * 1.36f, 0.020f, 6);
        }
        Turned(b, Green, high - 0.83f, 28, (0.105f, 0), (0.12f, 0.20f), (0.20f, 0.42f), (0.34f, 0.56f), (0.34f, 0.60f));
        for (int i = 0; i < 12; i++)
        {
            var way = Vector3.Right.Rotated(Vector3.Up, i * Mathf.Tau / 12);
            b.Rod(Brass, way * 0.13f + Vector3.Up * (high - 0.62f), way * 0.33f + Vector3.Up * (high - 0.28f), 0.012f, 5);
        }
        b.Add(ModelKit.Box(Iron, new(0.76f, 0.12f, 0.76f), 0.012f), new(0, high - 0.17f, 0));
        b.Add(ModelKit.Box(Iron, new(0.90f, 0.11f, 0.90f), 0.012f), new(0, high - 0.055f, 0));
        return b.Build("Column");
    }

    private static OmniLight3D Shine(Vector3 at, float reach, float energy, bool shadows) => new()
    {
        Name = "Light", Position = at, LightColor = LampLight, OmniRange = reach, LightEnergy = energy, OmniAttenuation = 1.1f, LightSpecular = 0.6f,
        ShadowEnabled = shadows, ShadowBlur = 2.0f, ShadowOpacity = 0.85f, OmniShadowMode = OmniLight3D.ShadowMode.DualParaboloid,
    };

    /// <summary>A lamp of opal glass in stepped rings, on a brass rod from the ceiling. The origin is where it hangs.</summary>
    public static Node3D Pendant(float drop, float energy = 2.4f, bool shadows = false)
    {
        var b = new ModelBuilder();
        Turned(b, Brass, -0.06f, 20, (0.03f, 0), (0.11f, 0.02f), (0.11f, 0.06f));
        b.Rod(Brass, default, new(0, -drop + 0.30f, 0), 0.016f, 8);
        Turned(b, Brass, -drop, 28, (0.16f, 0.17f), (0.30f, 0.17f), (0.30f, 0.20f), (0.20f, 0.23f), (0.20f, 0.27f), (0.10f, 0.30f), (0.05f, 0.38f), (0, 0.38f));
        var glass = b.Paint(new Color(1f, 0.80f, 0.50f), 0.4f, 2.2f);
        Turned(b, glass, -drop, 28, (0, -0.16f), (0.08f, -0.16f), (0.08f, -0.10f), (0.17f, -0.09f), (0.17f, -0.01f), (0.25f, 0.0f), (0.25f, 0.17f));
        Turned(b, Brass, -drop - 0.22f, 12, (0, 0), (0.025f, 0.03f), (0.025f, 0.06f));
        var lamp = b.Build("Pendant");
        lamp.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        lamp.AddChild(Lamplight.Of(Shine(new(0, -drop - 0.30f, 0), 9.5f, energy, shadows), glass));
        return lamp;
    }

    /// <summary>An iron girder along X with rivets and slanting ties, to carry lamps, shafts and pipes. The origin is the middle of its lower edge.</summary>
    public static Node3D Girder(float length, float high = 0.34f)
    {
        var b = new ModelBuilder();
        foreach (float y in new[] { 0.025f, high - 0.025f }) b.Add(ModelKit.Box(Green, new(length, 0.05f, 0.18f), 0.008f), new(0, y, 0));
        int fields = Mathf.Max(2, Mathf.RoundToInt(length / 0.55f));
        for (int i = 0; i < fields; i++)
        {
            float a = -length / 2 + length * i / fields, e = a + length / fields;
            b.Rod(Green, new(a, i % 2 == 0 ? 0.05f : high - 0.05f, 0), new(e, i % 2 == 0 ? high - 0.05f : 0.05f, 0), 0.022f, 6);
            b.Add(ModelKit.Disc(Brass, 0.022f, 0.20f, 0.006f, 8), new(a, i % 2 == 0 ? 0.03f : high - 0.03f, 0), new(90, 0, 0));
        }
        return b.Build("Girder");
    }

    /// <summary>A street lamp for a yard: fluted iron post, ladder bar, lantern with a stepped roof.</summary>
    public static Node3D LampPost(float high = 3.4f, float energy = 2.8f, bool shadows = false)
    {
        var b = new ModelBuilder();
        Turned(b, Iron, 0, 24, (0.20f, 0), (0.20f, 0.10f), (0.15f, 0.14f), (0.13f, 0.62f), (0.15f, 0.66f), (0.07f, 0.74f), (0.05f, high - 0.62f), (0.09f, high - 0.55f), (0.09f, high - 0.50f), (0, high - 0.50f));
        Turned(b, Brass, 0.70f, 24, (0.05f, 0), (0.085f, 0), (0.085f, 0.03f), (0.05f, 0.03f));
        b.Rod(Iron, new(-0.26f, high - 0.72f, 0), new(0.26f, high - 0.72f, 0), 0.016f, 8);
        foreach (int s in new[] { -1, 1 }) b.Add(SoftMesh.Ball(Brass, 0.03f, 0.03f, 0.03f, 10), new(s * 0.26f, high - 0.72f, 0));
        var glass = b.Paint(new Color(1f, 0.80f, 0.50f), 0.4f, 2.2f);
        b.Add(ModelKit.Turned(glass, 6, 0, (0, high - 0.49f), (0.11f, high - 0.49f), (0.18f, high - 0.12f), (0, high - 0.12f)), default);
        for (int i = 0; i < 6; i++)
        {
            var way = Vector3.Right.Rotated(Vector3.Up, -i * Mathf.Tau / 6);
            b.Rod(Iron, way * 0.115f + Vector3.Up * (high - 0.50f), way * 0.188f + Vector3.Up * (high - 0.11f), 0.012f, 5);
        }
        b.Add(ModelKit.Turned(Iron, 6, 0, (0.23f, high - 0.12f), (0.23f, high - 0.08f), (0.15f, high - 0.03f), (0.15f, high + 0.01f), (0.07f, high + 0.06f), (0.07f, high + 0.10f), (0, high + 0.16f)), default);
        var lamp = b.Build("LampPost");
        lamp.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        lamp.AddChild(Lamplight.Of(Shine(new(0, high - 0.30f, 0), 9.5f, energy, shadows), glass));
        return lamp;
    }

    /// <summary>A lantern of amber glass between brass ribs, with an iron cap and a stepped foot, on a wall that faces +Z: large and simple, as it is seen from afar. As a plain pale bowl it was taken for a mushroom by day.</summary>
    public static Node3D Sconce(float energy = 1.1f, float reach = 4.5f)
    {
        var b = new ModelBuilder();
        var glass = b.Paint(new Color(1f, 0.76f, 0.44f), 0.5f, 1.6f);
        const float off = 0.10f; // the wall cuts off the back of the bowl
        b.Add(ModelKit.Turned(glass, 32, 40, (0.10f, 0), (0.13f, 0.02f), (0.24f, 0.40f), (0, 0.40f)), new(0, 0.10f, off));
        for (int i = 0; i <= 6; i++)
        {
            var way = Vector3.Right.Rotated(Vector3.Up, -i * Mathf.Pi / 6);
            b.Rod(Brass, way * 0.135f + new Vector3(0, 0.11f, off), way * 0.245f + new Vector3(0, 0.50f, off), 0.013f, 6);
        }
        b.Add(ModelKit.Turned(Brass, 32, 35, (0, 0), (0.272f, 0), (0.272f, 0.03f), (0, 0.03f)), new(0, 0.49f, off));
        b.Add(ModelKit.Turned(Iron, 32, 35, (0.265f, 0), (0.20f, 0.05f), (0.19f, 0.08f), (0.10f, 0.115f), (0.045f, 0.125f), (0, 0.125f)), new(0, 0.52f, off));
        b.Add(ModelKit.Turned(Brass, 16, 35, (0, 0), (0.035f, 0.02f), (0.025f, 0.06f), (0, 0.09f)), new(0, 0.64f, off));
        b.Add(ModelKit.Turned(Brass, 24, 35, (0, 0), (0.03f, 0.02f), (0.05f, 0.10f), (0.09f, 0.11f), (0.09f, 0.16f), (0.13f, 0.17f), (0.13f, 0.235f), (0, 0.235f)), new(0, -0.12f, off));
        b.Add(ModelKit.Box(Brass, new(0.16f, 0.34f, 0.03f), 0.01f), new(0, 0.02f, 0.015f));
        var lamp = b.Build("Sconce");
        lamp.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        var light = Lamplight.Of(Shine(new(0, 0.55f, 0.45f), reach, energy, false), glass);
        light.Unlit = new(0.30f, 0.21f, 0.11f);
        lamp.AddChild(light);
        return lamp;
    }

    /// <summary>
    /// A tall window of small panes with a rising sun in its head, for an opening in a wall that faces +Z. The origin is the middle of its sill.
    /// </summary>
    /// <param name="lamp">Lights up by itself in the evening, with somebody at work behind it, and is dull by day. Otherwise it always shows a night sky.</param>
    public static Node3D Window(float wide, float high, float deep = 0.30f, bool lamp = false)
    {
        var b = new ModelBuilder();
        var night = lamp ? b.Paint(new Color(0.72f, 0.45f, 0.22f), 0.4f, 0.20f) : b.Paint(new Color(0.10f, 0.17f, 0.30f), 0.15f, 0.55f);
        var warm = b.Paint(new Color(0.36f, 0.25f, 0.12f), 0.3f, 0.12f);
        b.Add(ModelKit.Box(night, new(wide, high, 0.03f), 0.002f), new(0, high / 2, -deep));
        var frame = Iron;
        void Bar(Vector3 from, Vector3 to, float thick = 0.045f) => b.Rod(frame, from + Vector3.Back * -(deep - 0.03f), to + Vector3.Back * -(deep - 0.03f), thick / 2, 6);
        float head = high - wide * 0.52f;
        int bars = Mathf.Max(2, Mathf.RoundToInt(wide / 0.45f)), rows = Mathf.Max(2, Mathf.RoundToInt(head / 0.5f));
        for (int i = 0; i <= bars; i++) Bar(new(-wide / 2 + wide * i / bars, 0, 0), new(-wide / 2 + wide * i / bars, head, 0));
        for (int i = 0; i <= rows; i++) Bar(new(-wide / 2, head * i / rows, 0), new(wide / 2, head * i / rows, 0), i == rows ? 0.08f : 0.045f);
        for (int i = 0; i <= 8; i++)
        {
            float angle = Mathf.Pi * i / 8, reach = Mathf.Min(wide / 2 / Mathf.Max(Mathf.Abs(Mathf.Cos(angle)), 0.01f), (high - head) / Mathf.Max(Mathf.Sin(angle), 0.01f));
            Bar(new(0, head, 0), new(Mathf.Cos(angle) * reach, head + Mathf.Sin(angle) * reach, 0), 0.05f);
        }
        b.Add(ModelKit.Turned(warm, 28, 0, (wide * 0.17f, 0), (wide * 0.17f, 0.05f), (0, 0.05f)), new(0, head, -deep + 0.02f), new(90, 0, 0));
        // Surround and sill.
        var stone = Stuff.Of(Laid.Plaster, new(0.42f, 0.33f, 0.24f), default, 0.3f);
        foreach (int s in new[] { -1, 1 }) b.Add(ModelKit.Box(stone, new(0.16f, high + 0.10f, 0.14f), 0.015f), new(s * (wide / 2 + 0.06f), high / 2, 0.03f));
        for (int i = 0; i < 3; i++) b.Add(ModelKit.Box(stone, new(wide + 0.44f - i * 0.36f, 0.11f, 0.16f), 0.012f), new(0, high + 0.10f + i * 0.11f, 0.03f));
        b.Add(ModelKit.Box(stone, new(wide + 0.40f, 0.10f, 0.22f), 0.015f), new(0, -0.03f, 0.10f));
        b.Add(ModelKit.Box(stone, new(wide, 0.04f, deep + 0.04f), 0.01f), new(0, 0.005f, -deep / 2)); // over what lies in the opening
        var window = b.Build("Window");
        if (lamp)
        {
            var glow = Lamplight.Of(null, night);
            (glow.Lit, glow.Out, glow.Unlit) = (17.2f, 7.4f, new Color(0.17f, 0.20f, 0.21f));
            window.AddChild(glow);
        }
        return window;
    }

    /// <summary>A moulding along a wall that faces +Z: dark iron with a brass line. The origin is its middle.</summary>
    public static Node3D Moulding(float length, float high = 0.16f)
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Box(Iron, new(length, high, 0.07f), 0.01f), new(0, 0, 0.035f));
        b.Add(ModelKit.Box(Brass, new(length, high * 0.18f, 0.085f), 0.004f), new(0, high * 0.22f, 0.0425f));
        return b.Build("Moulding");
    }

    /// <summary>A flat pillar on a wall that faces +Z, in steps and with gold lines that run up it. The origin is at its foot.</summary>
    public static Node3D Pilaster(float high)
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Box(Green, new(0.62f, high, 0.08f), 0.012f), new(0, high / 2, 0.04f));
        b.Add(ModelKit.Box(Green, new(0.40f, high, 0.13f), 0.012f), new(0, high / 2, 0.065f));
        foreach (float x in new[] { -0.10f, 0f, 0.10f }) b.Add(ModelKit.Box(Brass, new(0.022f, high - 0.9f - (x == 0 ? 0 : 0.18f), 0.02f), 0.005f), new(x, (high - (x == 0 ? 0 : 0.18f)) / 2 + 0.05f, 0.135f));
        for (int i = 0; i < 3; i++) b.Add(ModelKit.Box(Iron, new(0.66f + 0.09f * i, 0.09f, 0.16f + 0.04f * i), 0.01f), new(0, high - 0.23f + 0.09f * i, 0.08f));
        b.Add(ModelKit.Box(Iron, new(0.72f, 0.24f, 0.18f), 0.012f), new(0, 0.12f, 0.09f));
        return b.Build("Pilaster");
    }

    /// <summary>The clock of the works, in a stepped brass case, on a wall that faces +Z.</summary>
    public static Node3D Clock(float radius = 0.42f)
    {
        var b = new ModelBuilder();
        foreach (var (w, h, z) in new[] { (2.9f, 1.3f, 0.05f), (2.3f, 1.9f, 0.08f), (1.7f, 2.4f, 0.11f) }) b.Add(ModelKit.Box(Iron, new(w * radius, h * radius, z), 0.015f), new(0, 0, z / 2));
        b.Add(ModelKit.Turned(Brass, 40, 35, (radius * 1.08f, 0), (radius * 1.08f, 0.05f), (radius * 0.95f, 0.06f), (radius * 0.95f, 0.02f)), new(0, 0, 0.11f), new(90, 0, 0));
        b.Add(ModelKit.Disc(b.Paint(new Color(1f, 0.86f, 0.62f), 0.5f, 0.55f), radius * 0.96f, 0.02f, 0.002f, 40), new(0, 0, 0.135f), new(90, 0, 0));
        var black = b.Paint(new(0.03f, 0.025f, 0.02f), 0.6f);
        for (int i = 0; i < 12; i++)
        {
            var way = Vector3.Up.Rotated(Vector3.Back, i * Mathf.Tau / 12);
            b.Rod(black, way * radius * 0.72f + Vector3.Back * 0.15f, way * radius * 0.88f + Vector3.Back * 0.15f, radius * (i % 3 == 0 ? 0.035f : 0.018f), 4);
        }
        b.Rod(black, new(0, 0, 0.16f), new(radius * 0.40f, radius * 0.26f, 0.16f), radius * 0.035f, 5);
        b.Rod(black, new(0, 0, 0.17f), new(-radius * 0.10f, radius * 0.72f, 0.17f), radius * 0.022f, 5);
        return b.Build("Clock");
    }
}
