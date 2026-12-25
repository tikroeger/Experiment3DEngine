using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// What one can see of the state of a machine, by name: "speed", "fire", "knock", "leak" and whatever else a game tells. A model asks for the names it
/// knows and leaves the others alone, so a new condition needs no change here. All go from 0 to 1 unless noted; what was never told is 0, or what
/// <see cref="Usual"/> says.
/// </summary>
public sealed class SteamSigns
{
    /// <summary>A machine in good order of which nothing has been told.</summary>
    private static readonly Dictionary<string, float> Usual = new() { ["speed"] = 0.75f, ["air"] = 0.5f, ["level"] = 0.65f };
    private readonly Dictionary<string, float> _told = new();

    /// <summary>Angle of its shaft in radians.</summary>
    public float Turn { get; set; }

    public float this[string name]
    {
        get => _told.TryGetValue(name, out float v) ? v : Usual.GetValueOrDefault(name);
        set => _told[name] = value;
    }

    // The names that the models of <see cref="SteamProps"/> know.

    /// <summary>0 stands, 0.75 is the speed it is made for, 1 is dangerous.</summary>
    public float Speed => this["speed"];
    /// <summary>A worn or badly set engine jerks at each end of its stroke.</summary>
    public float Knock => this["knock"];
    /// <summary>Steam blows out where the piston rod goes in.</summary>
    public float Leak => this["leak"];
    /// <summary>How much burns. What colour it has depends on the air as well.</summary>
    public float Fire => this["fire"];
    /// <summary>0.5 is just right; with less the fire is dark and lazy, with more pale and thin.</summary>
    public float Air => this["air"];
    /// <summary>How far the fire door stands open.</summary>
    public float Door => this["door"];
    public float Pressure => this["pressure"];
    public float Level => this["level"];

    /// <summary>How hot the fire looks, 0 to 1.</summary>
    public float Heat => Fire <= 0 ? 0 : Mathf.Clamp(0.25f + 0.25f * Fire + 0.75f * (Air - 0.3f), 0.12f, 1);
}

/// <summary>
/// A model with parts that show how the machine is: <see cref="Show"/> puts all of them where they belong. It knows nothing of the simulation,
/// so it runs in a gallery as well as in a game.
/// </summary>
public sealed partial class SteamModel : Node3D
{
    private readonly List<Action<SteamSigns, float>> _moves = new();
    private readonly List<(Vector3 At, float Phase)> _glands = new();
    private readonly List<(Vector3 At, float Radius)> _stacks = new();
    private float _time, _last, _puffed;

    /// <summary>A part and how it moves; it gets the signs and a clock in seconds.</summary>
    public SteamModel With(Node3D part, Action<Node3D, SteamSigns, float>? move = null)
    {
        AddChild(part);
        if (move != null) _moves.Add((signs, time) => move(part, signs, time));
        return this;
    }

    /// <summary>A place where steam blows out once in a turn if the packing leaks.</summary>
    public SteamModel Gland(Vector3 at, float phase = 0)
    {
        _glands.Add((at, phase));
        return this;
    }

    /// <summary>A place where smoke comes out while there is a fire: "smoke" is how black it is, from a thin haze to soot.</summary>
    public SteamModel Smokes(Vector3 at, float radius)
    {
        _stacks.Add((at, radius));
        return this;
    }

    public void Show(SteamSigns signs, float dt, SoftPuffs? puffs = null)
    {
        _time += dt;
        foreach (var move in _moves) move(signs, _time);
        if (puffs != null && signs.Leak > 0.02f && _last != signs.Turn)
            foreach (var (at, phase) in _glands)
                for (int half = 0; half < 2; half++)
                    if (Passed(_last, signs.Turn, phase + half * Mathf.Pi))
                        for (int i = 0; i < 1 + (int)(4 * signs.Leak); i++)
                            puffs.Add(GlobalTransform * (at + new Vector3(0.10f * (i % 3 - 1), 0.05f * (i % 2), 0)), new Color(0.93f, 0.90f, 0.86f, 0.18f + 0.40f * signs.Leak), 0.22f + 0.40f * signs.Leak, 0.5f + 0.9f * signs.Leak, 0.7f + 0.5f * signs.Leak, 0.02f * i);
        _last = signs.Turn;
        if (puffs == null || signs.Fire <= 0.02f || _stacks.Count == 0 || _time - _puffed < 0.22f) return;
        _puffed = _time;
        float soot = Mathf.Clamp(signs["smoke"], 0, 1);
        var tone = new Color(0.62f, 0.56f, 0.50f, 0.20f).Lerp(new Color(0.045f, 0.040f, 0.038f, 0.92f), soot);
        foreach (var (at, radius) in _stacks) puffs.Add(GlobalTransform * at, tone, radius * (2.6f + 1.6f * soot), 2.6f + 1.4f * signs.Fire, 3.2f);
    }

    private static bool Passed(float from, float to, float angle) => Mathf.Floor((to - angle) / Mathf.Tau) != Mathf.Floor((from - angle) / Mathf.Tau);

    // ---- how things move ----

    /// <summary>
    /// A crank on a shaft along X with the cylinder towards +Z: where its pin is for an angle, how far the crosshead is from the shaft, and how the
    /// connecting rod between them leans.
    /// </summary>
    public static (Vector3 Pin, float Reach, float Lean) Crank(float turn, float throwOf, float rod)
    {
        float y = -Mathf.Sin(turn) * throwOf, z = Mathf.Cos(turn) * throwOf;
        return (new(0, y, z), z + Mathf.Sqrt(rod * rod - y * y), Mathf.Asin(y / rod));
    }

    /// <summary>How far a loose engine is thrown at this moment, -1 to 1: hard at each dead centre, then it dies away.</summary>
    public static float Jerk(float turn)
    {
        float since = Mathf.PosMod(turn, Mathf.Pi);
        return Mathf.Exp(-since * 5) * Mathf.Cos(since * 22) * (Mathf.PosMod(turn, Mathf.Tau) < Mathf.Pi ? 1 : -1);
    }

    private static readonly Color[] Heats = { new(0.05f, 0.02f, 0.02f), new(0.55f, 0.06f, 0.02f), new(1f, 0.24f, 0.04f), new(1f, 0.50f, 0.12f), new(1f, 0.80f, 0.42f) };

    /// <summary>The colour of a fire, by which one reads it.</summary>
    public static Color HeatColour(float heat)
    {
        float t = Mathf.Clamp(heat, 0, 1) * (Heats.Length - 1);
        int i = Mathf.Min((int)t, Heats.Length - 2);
        return Heats[i].Lerp(Heats[i + 1], t - i);
    }

    /// <summary>Fire never burns evenly.</summary>
    public static float Flicker(float time, float seed = 0) => 0.90f + 0.07f * Mathf.Sin(time * 7.3f + seed) + 0.05f * Mathf.Sin(time * 17.1f + seed * 3);

    private static Shader? _fire;

    /// <summary>A piece of fire with a paint of its own, <paramref name="high"/> metres high around its origin and seen from +Z; <see cref="Burn"/> sets it.</summary>
    public static MeshInstance3D Ember(Func<Material, Mesh> make, Vector3 at, float high)
    {
        var paint = new ShaderMaterial { Shader = _fire ??= GD.Load<Shader>("res://firebed.gdshader") };
        paint.SetShaderParameter("foot", -high / 2);
        paint.SetShaderParameter("head", high / 2);
        return new MeshInstance3D { Name = "Ember", Position = at, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Mesh = make(paint) };
    }

    public static void Burn(Node3D ember, float heat, float time, float strength = 1.6f)
    {
        var paint = (ShaderMaterial)((MeshInstance3D)ember).Mesh.SurfaceGetMaterial(0);
        paint.SetShaderParameter(PColour, HeatColour(heat));
        paint.SetShaderParameter(PHeat, heat);
        paint.SetShaderParameter(PStrength, strength * Flicker(time, ember.Position.X * 9));
        paint.SetShaderParameter(PClock, time);
    }

    private static readonly StringName PColour = "colour", PHeat = "heat", PStrength = "strength", PClock = "clock";
}
