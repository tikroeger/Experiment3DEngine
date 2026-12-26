using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// Lets a look follow the clock: the sun goes round from left to right, the colours turn with it, and lamps are lit at dusk one after another, so that one sees
/// about what time it is. <c>AddChild(Daylight.Create(rig, () => clock.TimeOfDay))</c> is all a scene needs; its lamps are <see cref="Lamplight"/>s.
/// </summary>
public partial class Daylight : Node
{
    private LookRig _rig = null!;
    private Func<long> _seconds = null!;
    private Func<float, Look> _lookAt = null!;
    private long _shown = -1;

    /// <summary>The hour of the scene, 0 to 24; evening where no clock runs, for then all lamps are lit.</summary>
    public static float Hour { get; private set; } = 20;
    /// <summary>How much day there is, 0 to 1: what glows is seen only after dark.</summary>
    public static float Bright => Mathf.SmoothStep(7.0f, 8.6f, Hour) * (1 - Mathf.SmoothStep(16.8f, 18.4f, Hour));

    /// <param name="seconds">Seconds since midnight.</param>
    /// <param name="lookAt">The look at an hour from 0 to 24; that of the steam yard if left out.</param>
    public static Daylight Create(LookRig rig, Func<long> seconds, Func<float, Look>? lookAt = null)
    {
        var day = new Daylight { Name = "Daylight", _rig = rig, _seconds = seconds, _lookAt = lookAt ?? SteamHall.At };
        day.Follow();
        return day;
    }

    public override void _Process(double delta) => Follow();

    public override void _ExitTree() => Hour = 20;

    private void Follow()
    {
        long now = _seconds();
        float hour = Hour = now / 3600f;
        foreach (var lamp in Lamplight.All) lamp.Share = lamp.At(hour);
        // Every change makes the card work out anew what metal mirrors, and nobody sees the sun move within a minute.
        if (now / 60 == _shown) return;
        _shown = now / 60;
        _rig.Look = _lookAt(_shown / 60f);
    }
}

/// <summary>
/// The light of one lamp or of the windows of one house: belongs to what glows, and turns it up and down. By itself it is always lit; a <see cref="Daylight"/>
/// in the scene lights it in the evening and puts it out in the morning, each at a time of its own.
/// </summary>
public partial class Lamplight : Node3D
{
    /// <summary>All that are in the scene now.</summary>
    public static readonly List<Lamplight> All = new();

    private readonly List<(StandardMaterial3D Glass, Color Color, float Glow)> _glass = new();
    private OmniLight3D? _light;
    private float _energy, _share = 1;

    /// <summary>Hours at which it is lit and put out.</summary>
    public float Lit { get; set; } = 17.5f;
    public float Out { get; set; } = 6.9f;
    /// <summary>Colour of the glass while no light is behind it: opal glass is pale, a window dark.</summary>
    public Color Unlit { get; set; } = new(0.60f, 0.55f, 0.45f);
    /// <summary>How long lighting takes, in hours: a gas flame comes up slowly.</summary>
    private const float Rise = 0.12f;

    /// <param name="light">What shines on the things around, if anything does.</param>
    /// <param name="glass">What glows. No other lamp may use the same material.</param>
    public static Lamplight Of(OmniLight3D? light, params StandardMaterial3D[] glass)
    {
        var lamp = new Lamplight { Name = "Lamplight", _light = light, _energy = light?.LightEnergy ?? 0 };
        foreach (var g in glass) lamp._glass.Add((g, g.AlbedoColor, g.EmissionEnergyMultiplier));
        if (light != null) lamp.AddChild(light);
        return lamp;
    }

    public override void _EnterTree()
    {
        All.Add(this);
        // The lamplighter comes along the street: from left to right, and in the same order in the morning.
        float along = Mathf.Clamp(GlobalPosition.X, -12, 32) * 0.016f;
        if (_light != null) (Lit, Out) = (Lit + along, Out + along);
    }

    public override void _ExitTree() => All.Remove(this);

    /// <summary>How much of it is lit at an hour, 0 to 1.</summary>
    public float At(float hour) => hour >= 12 ? Mathf.SmoothStep(Lit, Lit + Rise, hour) : 1 - Mathf.SmoothStep(Out, Out + Rise, hour);

    public float Share
    {
        get => _share;
        set
        {
            if (value == _share) return;
            _share = value;
            foreach (var (glass, color, glow) in _glass) (glass.AlbedoColor, glass.EmissionEnergyMultiplier) = (Unlit.Lerp(color, value), glow * value);
            if (_light == null) return;
            _light.LightEnergy = _energy * value;
            _light.Visible = value > 0;
        }
    }
}
