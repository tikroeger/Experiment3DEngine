using Godot;

// Low water, the one thing that can burst a boiler: to be seen from across the yard, before one reads a number.
public static partial class SteamProps
{
    /// <summary>Under this part of the glass the red line lies.</summary>
    private const float RedLine = 0.25f;

    /// <summary>
    /// The water glass of a boiler, with the red line on its plate and above the drum a signal as at the first railways: a disc that stands low and edge-on while the water is fine.
    /// Under the red line it rises and turns its face, and column and lamp glow red; the lamp swells and fades slowly, the lower the water the brighter.
    /// </summary>
    private static Node3D WaterGauge()
    {
        const float foot = 0.18f, high = 0.65f; // as the column of every glass is moved
        var b = new ModelBuilder();
        var cream = Stuff.Enamel(new(0.90f, 0.86f, 0.74f), 0.4f);
        var red = Stuff.Enamel(new(0.62f, 0.055f, 0.035f), 0.4f);
        var black = b.Paint(new Color(0.05f, 0.05f, 0.05f), 0.6f);
        b.Rod(Copper, new(0, 0.5f, 0), new(0, 0.5f, -0.5f), 0.05f, 10);
        b.Add(ModelKit.Box(Brass, new(0.41f, 0.87f, 0.04f), 0.02f), new(0, 0.52f, -0.012f));
        b.Add(ModelKit.Box(cream, new(0.36f, 0.82f, 0.05f), 0.015f), new(0, 0.52f, 0));
        b.Add(ModelKit.Box(red, new(0.34f, high * RedLine, 0.012f), 0.003f), new(0, foot + high * RedLine / 2, 0.024f));
        foreach (float y in new[] { 0.13f, 0.91f }) b.Add(ModelKit.Disc(Brass, 0.10f, 0.09f, 0.02f), new(0, y, 0.10f));
        for (int i = 2; i <= 5; i++) b.Add(ModelKit.Box(black, new(0.07f, 0.018f, 0.01f), 0.002f), new(0.12f, foot + i * high / 5, 0.03f));
        // A tube behind the plate, in which the rod with lamp and disc slides: down while all is well, so that no pole stands about for nothing, and up when it calls, so high
        // that nobody who stands before the boiler hides it.
        const float back = -0.09f;
        var iron = Stuff.Enamel(Black, 0.4f);
        b.Rod(iron, new(0, 0.25f, back), new(0, 1.02f, back), 0.040f, 12);
        b.Add(ModelKit.Disc(Brass, 0.055f, 0.05f, 0.015f, 14), new(0, 1.02f, back));
        var rod = new ModelBuilder();
        rod.Rod(iron, new(0, -1.62f, 0), new(0, -0.60f, 0), 0.026f, 10);
        rod.Add(ModelKit.Disc(Brass, 0.135f, 0.08f, 0.02f, 28), new(0, -0.62f, 0), new(90, 0, 0));
        var slide = rod.Build("Slide");
        slide.Position = new(0, LowWater.Down, back);
        // The disc: pale, so that it stands out before brick and iron, with a red bar across.
        var disc = new ModelBuilder();
        var pale = new StandardMaterial3D { AlbedoColor = new(0.95f, 0.92f, 0.82f), Roughness = 0.5f, EmissionEnabled = true, Emission = new(1f, 0.93f, 0.78f), EmissionEnergyMultiplier = 0 };
        var bar = new StandardMaterial3D { AlbedoColor = new(0.78f, 0.05f, 0.03f), Roughness = 0.5f, EmissionEnabled = true, Emission = new(1f, 0.08f, 0.03f), EmissionEnergyMultiplier = 0 };
        disc.Add(ModelKit.Disc(iron, 0.62f, 0.060f, 0.008f, 48), new(0, 0.16f, 0), new(90, 0, 0));
        disc.Add(ModelKit.Disc(pale, 0.56f, 0.066f, 0.008f, 48), new(0, 0.16f, 0), new(90, 0, 0));
        disc.Add(ModelKit.Box(bar, new(1.00f, 0.27f, 0.074f), 0.01f), new(0, 0.16f, 0));
        disc.Add(ModelKit.Text(disc.Paint(new Color(0.97f, 0.94f, 0.86f), 0.5f), "WATER", 0.19f), new(0, 0.16f, 0.040f));
        var signal = disc.Build("Disc");

        var water = new StandardMaterial3D { AlbedoColor = new(0.25f, 0.60f, 1f), Roughness = 0.15f, EmissionEnabled = true, Emission = new(0.25f, 0.60f, 1f), EmissionEnergyMultiplier = 0.35f };
        var column = new Node3D { Name = "Level", Position = new(0, foot, 0.10f) };
        column.AddChild(new MeshInstance3D { Name = "Liquid", Mesh = ModelKit.Disc(water, 0.055f, 1, 0.002f, 12), Position = new(0, 0.5f, 0) });
        var lens = new StandardMaterial3D { AlbedoColor = new(0.20f, 0.02f, 0.015f), Roughness = 0.2f, EmissionEnabled = true, Emission = new(1f, 0.10f, 0.04f), EmissionEnergyMultiplier = 0 };
        var eye = new MeshInstance3D { Name = "Eye", Mesh = SoftMesh.Ball(lens, 0.110f, 0.110f, 0.060f, 18), Position = new(0, -0.62f, 0.040f) };
        var light = new OmniLight3D { Name = "Warning", LightColor = new(1f, 0.16f, 0.07f), OmniRange = 2.0f, LightSpecular = 0.1f, Position = new(-0.25f, -0.75f, 0.50f), Visible = false };
        foreach (var part in new Node3D[] { signal, eye, light }) slide.AddChild(part);
        var glass = PropKit.Root("Glass", b.Build("Body"), column, slide);
        glass.AddChild(new LowWater(column, high, water, lens, light, slide, signal, pale, bar) { Name = "LowWater" });
        return glass;
    }

    /// <summary>Looks at how high the column of a glass stands and lights the warning.</summary>
    private sealed partial class LowWater : Node
    {
        private readonly Node3D _column = null!, _slide = null!, _disc = null!;
        private readonly float _high;
        private readonly StandardMaterial3D _water = null!, _lens = null!, _pale = null!, _bar = null!;
        private readonly OmniLight3D _light = null!;
        private float _low, _time;

        public LowWater() { }
        public LowWater(Node3D column, float high, StandardMaterial3D water, StandardMaterial3D lens, OmniLight3D light, Node3D slide, Node3D disc, StandardMaterial3D pale, StandardMaterial3D bar) =>
            (_column, _high, _water, _lens, _light, _slide, _disc, _pale, _bar) = (column, high, water, lens, light, slide, disc, pale, bar);

        public const float Down = 1.68f, Up = 2.66f; // how high the rod stands
        private const float Aside = 1.92f; // edge-on as the camera stands
        public override void _Ready() => _disc.Rotation = new(0, Aside, 0);

        public override void _Process(double delta)
        {
            // Glasses are put up facing every way, and the disc is read from one: whichever way the glass stands, lamp and disc look to the front. Else one a quarter turn
            // round would show its face while all is well, and hide it when the water is low.
            if (!Mathf.IsZeroApprox(_slide.GlobalRotation.Y)) _slide.GlobalRotation = Vector3.Zero;
            float level = _column.Scale.Y / _high, goal = level < RedLine ? 0.45f + 0.55f * Mathf.Clamp((RedLine - level) / 0.15f, 0, 1) : 0;
            if (goal == 0 && _low == 0) return;
            _low = Mathf.MoveToward(_low, goal, (float)delta * 0.8f);
            _time += (float)delta;
            // One swell in two seconds: it calls, and it never flashes.
            float swell = _low * (0.72f + 0.28f * Mathf.Sin(_time * Mathf.Pi));
            var colour = new Color(0.25f, 0.60f, 1f).Lerp(new(1f, 0.13f, 0.05f), Mathf.Min(1, _low * 2.2f));
            (_water.AlbedoColor, _water.Emission, _water.EmissionEnergyMultiplier) = (colour, colour, 0.35f + 1.6f * swell);
            float shown = Mathf.SmoothStep(0, 0.45f, _low);
            // First up, then round.
            _slide.Position = _slide.Position with { Y = Mathf.Lerp(Down, Up, Mathf.SmoothStep(0, 0.6f, shown)) };
            _disc.Rotation = new(0, Mathf.Lerp(Aside, 0.35f, Mathf.SmoothStep(0.35f, 1, shown)), 0);
            // It has its own light, or it would be grey at dusk.
            (_pale.EmissionEnergyMultiplier, _bar.EmissionEnergyMultiplier) = (shown * (0.18f + 0.22f * swell), shown * (0.25f + 0.35f * swell));
            _lens.EmissionEnergyMultiplier = 6 * swell;
            (_light.Visible, _light.LightEnergy) = (_low > 0, 1.1f * swell);
        }
    }

    private static Shader? _glow;
    /// <summary>
    /// The plates of a boiler that is fired with too little water begin to glow, dull red, from the fire upwards. A shell a little larger than the drum; <paramref name="mesh"/>
    /// lies as it does. The glow ends at <paramref name="top"/> above the lowest point.
    /// </summary>
    private static void Glows(SteamModel model, System.Func<Material, Mesh> mesh, Vector3 at, Vector3 turn, float low, float top)
    {
        var paint = new ShaderMaterial { Shader = _glow ??= new Shader { Code = """
            shader_type spatial;
            render_mode unshaded, blend_add, depth_draw_never, shadows_disabled;
            uniform float heat = 0.0;
            uniform float low = 0.0;
            uniform float top = 1.0;
            varying float up;
            void vertex() { up = (MODEL_MATRIX * vec4(VERTEX, 1.0)).y - NODE_POSITION_WORLD.y; }
            void fragment() {
                float h = heat * (1.0 - smoothstep(low, mix(low, top, heat), up));
                ALBEDO = vec3(1.0, 0.13, 0.025) * h * (0.5 + 1.3 * h);
            }
            """ } };
        paint.SetShaderParameter("low", low - at.Y);
        paint.SetShaderParameter("top", top - at.Y);
        model.With(new MeshInstance3D { Name = "RedPlates", Mesh = mesh(paint), Position = at, RotationDegrees = turn, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false }, (n, s, t) =>
        {
            // A cold boiler that nobody has filled yet has no pressure, and does not glow.
            float dry = (1 - Mathf.SmoothStep(0.05f, 0.16f, s.Level)) * Mathf.Clamp(s.Pressure / 0.08f, 0, 1);
            n.Visible = dry > 0.01f;
            if (n.Visible) paint.SetShaderParameter("heat", dry * (0.94f + 0.06f * Mathf.Sin(t * 1.3f)));
        });
    }
}
