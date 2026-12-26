using Godot;

// Low water, the one thing that can burst a boiler: to be seen from across the yard, before one reads a number.
public static partial class SteamProps
{
    /// <summary>Under this part of the glass the red line lies.</summary>
    private const float RedLine = 0.25f;

    /// <summary>
    /// The water glass of a boiler, with the red line on its plate and above the drum a signal as at a railway. While the water is fine its arm hangs down. Under the red line
    /// the arm swings out, and column and lamp glow red; the lamp swells and fades slowly, the lower the water the brighter.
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
        // The mast, so high that nobody who stands before the boiler hides the arm; the lamp in its ring looks to the front.
        const float mast = 2.05f;
        b.Rod(Stuff.Enamel(Black, 0.4f), new(0, 0.94f, 0.05f), new(0, mast, 0.05f), 0.032f, 10);
        b.Add(ModelKit.Disc(Brass, 0.05f, 0.05f, 0.015f, 14), new(0, 0.97f, 0.05f));
        b.Add(ModelKit.Disc(Brass, 0.135f, 0.08f, 0.02f, 28), new(0, mast + 0.10f, 0.05f), new(90, 0, 0));
        b.Add(SoftMesh.Ball(Brass, 0.04f, 0.05f, 0.04f, 10), new(0, mast + 0.27f, 0.05f));
        var arm = new ModelBuilder();
        arm.Add(ModelKit.Box(red, new(0.86f, 0.21f, 0.03f), 0.01f), new(-0.46f, 0, 0));
        arm.Add(ModelKit.Box(cream, new(0.10f, 0.214f, 0.034f), 0.004f), new(-0.72f, 0, 0));
        arm.Add(ModelKit.Disc(Brass, 0.06f, 0.06f, 0.015f, 16), default, new(90, 0, 0));
        var signal = arm.Build("Arm");
        signal.Position = new(0, mast - 0.14f, 0.11f);

        var water = new StandardMaterial3D { AlbedoColor = new(0.25f, 0.60f, 1f), Roughness = 0.15f, EmissionEnabled = true, Emission = new(0.25f, 0.60f, 1f), EmissionEnergyMultiplier = 0.35f };
        var column = new Node3D { Name = "Level", Position = new(0, foot, 0.10f) };
        column.AddChild(new MeshInstance3D { Name = "Liquid", Mesh = ModelKit.Disc(water, 0.055f, 1, 0.002f, 12), Position = new(0, 0.5f, 0) });
        var lens = new StandardMaterial3D { AlbedoColor = new(0.20f, 0.02f, 0.015f), Roughness = 0.2f, EmissionEnabled = true, Emission = new(1f, 0.10f, 0.04f), EmissionEnergyMultiplier = 0 };
        var eye = new MeshInstance3D { Name = "Eye", Mesh = SoftMesh.Ball(lens, 0.110f, 0.110f, 0.060f, 18), Position = new(0, mast + 0.10f, 0.090f) };
        var light = new OmniLight3D { Name = "Warning", LightColor = new(1f, 0.16f, 0.07f), OmniRange = 2.0f, LightSpecular = 0.1f, Position = new(-0.25f, mast, 0.45f), Visible = false };
        var glass = PropKit.Root("Glass", b.Build("Body"), column, eye, signal, light);
        glass.AddChild(new LowWater(column, high, water, lens, light, signal) { Name = "LowWater" });
        return glass;
    }

    /// <summary>Looks at how high the column of a glass stands and lights the warning.</summary>
    private sealed partial class LowWater : Node
    {
        private readonly Node3D _column = null!, _arm = null!;
        private readonly float _high;
        private readonly StandardMaterial3D _water = null!, _lens = null!;
        private readonly OmniLight3D _light = null!;
        private float _low, _time;

        public LowWater() { }
        public LowWater(Node3D column, float high, StandardMaterial3D water, StandardMaterial3D lens, OmniLight3D light, Node3D arm) =>
            (_column, _high, _water, _lens, _light, _arm) = (column, high, water, lens, light, arm);

        private const float Hangs = 1.35f;
        public override void _Ready() => _arm.Rotation = new(0, 0, Hangs);

        public override void _Process(double delta)
        {
            float level = _column.Scale.Y / _high, goal = level < RedLine ? 0.45f + 0.55f * Mathf.Clamp((RedLine - level) / 0.15f, 0, 1) : 0;
            if (goal == 0 && _low == 0) return;
            _low = Mathf.MoveToward(_low, goal, (float)delta * 0.8f);
            _time += (float)delta;
            // One swell in two seconds: it calls, and it never flashes.
            float swell = _low * (0.72f + 0.28f * Mathf.Sin(_time * Mathf.Pi));
            var colour = new Color(0.25f, 0.60f, 1f).Lerp(new(1f, 0.13f, 0.05f), Mathf.Min(1, _low * 2.2f));
            (_water.AlbedoColor, _water.Emission, _water.EmissionEnergyMultiplier) = (colour, colour, 0.35f + 1.6f * swell);
            _arm.Rotation = new(0, 0, Hangs * (1 - Mathf.SmoothStep(0, 0.45f, _low)));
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
