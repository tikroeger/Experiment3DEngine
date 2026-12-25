using System;
using Godot;

/// <summary>What a <see cref="ShaftDial"/> shows.</summary>
/// <param name="Breaks">Below so many turns a minute it gets dangerous: up to there the scale is red.</param>
/// <param name="Turns">How fast the shaft turns now, in turns a minute.</param>
/// <param name="Danger">Whether the red lamp over it burns.</param>
public sealed record ShaftReading(float Breaks, Func<float> Turns, Func<bool>? Danger = null);

/// <summary>
/// A great dial on a wall that faces +Z, for the turns of a line shaft: to be read from the lowest floor and by whoever looks at the whole house. In a stepped frame of
/// stone and brass, lit from behind like the clock of a station. The origin is its middle, on the wall.
/// </summary>
public sealed partial class ShaftDial : Node3D
{
    public const float Radius = 1.22f;
    private const int Full = 300;

    private ShaftReading _of = null!;
    private Node3D _hand = null!;
    private StandardMaterial3D _lamp = null!;
    private OmniLight3D _light = null!;
    private float _shown, _glow;

    /// <summary>Where the hand points at so many turns, clockwise from the top, in radians.</summary>
    private static float Angle(float turns) => Mathf.DegToRad(-130 + 260 * Mathf.Clamp(turns / Full, 0, 1.04f));

    private static Vector3 At(float turns, float radius, float z) => new(Mathf.Sin(Angle(turns)) * radius, Mathf.Cos(Angle(turns)) * radius, z);

    public static ShaftDial Create(ShaftReading of)
    {
        var dial = new ShaftDial { Name = "ShaftDial", _of = of };
        var b = new ModelBuilder();
        var stone = Stuff.Of(Laid.Plaster, new(0.44f, 0.35f, 0.25f), new(0.17f, 0.12f, 0.095f), 0.4f);
        var brass = Stuff.Metal(new(0.90f, 0.64f, 0.27f), 0.24f);
        var green = Stuff.Enamel(SteamProps.Bottle, 0.3f);
        var ivory = b.Paint(new(0.84f, 0.77f, 0.60f), 0.5f, 0.16f);
        var ink = b.Paint(new(0.045f, 0.035f, 0.03f), 0.6f);
        var red = b.Paint(new(0.70f, 0.075f, 0.045f), 0.5f, 0.12f);
        var good = b.Paint(new(0.10f, 0.36f, 0.20f), 0.5f, 0.05f);
        Vector3 facing = new(90, 0, 0);

        // The frame: steps of stone behind, wings of green enamel with three lines of brass at each side.
        for (int i = 0; i < 3; i++) b.Add(ModelKit.Box(stone, new(3.10f - 0.34f * i, 2.56f + 0.24f * i, 0.10f + 0.03f * i), 0.015f), new(0, 0, 0.05f + 0.015f * i));
        foreach (int s in new[] { -1, 1 })
        {
            b.Add(ModelKit.Box(green, new(0.24f, 2.10f, 0.05f), 0.01f), new(s * 1.385f, 0, 0.12f));
            for (int i = -1; i <= 1; i++) b.Add(ModelKit.Box(brass, new(0.018f, 1.90f, 0.02f), 0.004f), new(s * 1.385f + i * 0.06f, 0, 0.15f));
        }
        b.Add(ModelKit.Disc(brass, Radius + 0.09f, 0.12f, 0.03f, 72), new(0, 0, 0.20f), facing);
        b.Add(ModelKit.Disc(ivory, Radius, 0.03f, 0.005f, 72), new(0, 0, 0.255f), facing);

        // Red up to where threads break, green from there on.
        const float inner = 0.93f, step = 5;
        for (float t = 0; t < Full; t += step)
        {
            float middle = t + step / 2;
            b.Add(ModelKit.Box(middle < of.Breaks ? red : good, new(0.105f, middle < of.Breaks ? 0.17f : 0.07f, 0.008f), 0.002f), At(middle, middle < of.Breaks ? 1.09f : 1.14f, 0.274f), new(0, 0, -Mathf.RadToDeg(Angle(middle))));
        }
        for (int t = 0; t <= Full; t += 10)
        {
            bool large = t % 50 == 0;
            b.Add(ModelKit.Box(ink, new(large ? 0.040f : 0.018f, large ? 0.20f : 0.10f, 0.010f), 0.002f), At(t, large ? inner + 0.02f : inner + 0.05f, 0.277f), new(0, 0, -Mathf.RadToDeg(Angle(t))));
            if (large) b.Add(ModelKit.Text(ink, $"{t}", 0.21f), At(t, 0.68f, 0.275f));
        }
        b.Add(ModelKit.Text(ink, "TURNS", 0.15f), new(0, -0.80f, 0.275f));
        // The lamp for danger, in a small house on top.
        b.Add(ModelKit.Box(green, new(0.46f, 0.13f, 0.30f), 0.02f), new(0, 1.60f, 0.16f));
        b.Add(ModelKit.Turned(brass, 20, 30, (0.17f, 0), (0.19f, 0.03f), (0.13f, 0.06f)), new(0, 1.66f, 0.17f));
        dial._lamp = new StandardMaterial3D { AlbedoColor = new(0.16f, 0.02f, 0.015f), Roughness = 0.2f, EmissionEnabled = true, Emission = new(1f, 0.10f, 0.04f), EmissionEnergyMultiplier = 0 };
        b.Add(SoftMesh.Ball(dial._lamp, 0.15f, 0.20f, 0.15f, 20), new(0, 1.84f, 0.17f));
        dial.AddChild(b.Build("Face"));
        dial.AddChild(dial._light = new OmniLight3D { LightColor = new(1f, 0.16f, 0.07f), OmniRange = 2.6f, Position = new(0, 1.5f, 0.75f), Visible = false });

        var h = new ModelBuilder();
        h.Add(ModelKit.Box(ink, new(0.125f, 1.24f, 0.016f), 0.004f, taper: 0.35f), new(0, 0.42f, 0));
        h.Add(ModelKit.Disc(ink, 0.15f, 0.018f, 0.004f, 28), new(0, -0.27f, 0), facing);
        h.Add(ModelKit.Disc(brass, 0.10f, 0.05f, 0.012f, 28), new(0, 0, 0.012f), facing);
        dial._hand = h.Build("Hand");
        dial._hand.Position = new(0, 0, 0.30f);
        dial.AddChild(dial._hand);
        dial._shown = of.Turns();
        dial._hand.Rotation = new(0, 0, -Angle(dial._shown));
        return dial;
    }

    public override void _Process(double delta)
    {
        _shown = Mathf.Lerp(_shown, _of.Turns(), 1 - Mathf.Exp(-5 * (float)delta));
        _hand.Rotation = new(0, 0, -Angle(_shown));
        // It swells and fades, as a lamp that somebody shades with a hand.
        float goal = _of.Danger?.Invoke() == true ? 0.65f + 0.35f * Mathf.Sin(Time.GetTicksMsec() * 0.009f) : 0;
        _glow = Mathf.MoveToward(_glow, goal, 4 * (float)delta);
        _lamp.EmissionEnergyMultiplier = 2.4f * _glow;
        (_light.Visible, _light.LightEnergy) = (_glow > 0.02f, 2.2f * _glow);
    }
}
