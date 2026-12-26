using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// The windows of a mill as a score: of each floor so many are lit as it gets of the power that it wants. They come on one after the other, and where the power is not
/// enough for all, some flicker.
/// </summary>
public sealed partial class MillWindows : Node3D
{
    /// <summary>What part of a floor's windows is lit, 0 to 1; all of them, if this is not set.</summary>
    public Func<int, float>? Served { get; init; }

    /// <summary>How often threads broke on a floor today. When it goes up, all its windows flare up red once and then stay dark, for <see cref="Dark"/> seconds together.</summary>
    public Func<int, int>? Broken { get; init; }
    private const float Dark = 4, Red = 1.1f;

    /// <summary>The shaft that drives the floors. As it slows down towards the mark where threads break, the light sags, and a dark wave runs along the
    /// windows again and again: a change, which the eye catches while it is busy elsewhere. While threads strain it runs deep and twice as fast; a slow shaft at which
    /// nobody spins does them no harm.</summary>
    public ShaftReading? Shaft { get; init; }
    /// <summary>So many turns above the mark the light begins to sag.</summary>
    private const float Margin = 25;
    /// <summary>How often the wave passes a window in a second, at first and under the mark. Rows as wide as the mill must stay well under three.</summary>
    private const float Slow = 0.45f, Fast = 0.9f;
    private float _strain, _under, _wave, _day;

    /// <summary>From this on a customer is content, and then the whole floor is lit.</summary>
    private const float Enough = 0.95f;

    private readonly List<(ShaderMaterial Glass, float Share, int Broken, float Dark)> _rows = new();
    private static Shader? _shader;

    /// <summary>The glass of the next floor. Windows stand every <paramref name="bay"/> metres, one of them at 0.</summary>
    public Material Row(int number, float bay)
    {
        var glass = new ShaderMaterial { Shader = _shader ??= new Shader { Code = Code } };
        glass.SetShaderParameter("bay", bay);
        glass.SetShaderParameter("row", number);
        _rows.Add((glass, Goal(number), int.MaxValue, 0)); // what broke before one looked is no news
        glass.SetShaderParameter("share", Goal(number));
        return glass;
    }

    /// <summary>For so many seconds every window is lit, whoever works behind it.</summary>
    public float Feast { get; set; }

    private float Goal(int row) => Feast > 0 ? 1 : Served?.Invoke(row) is not { } share ? 1 : share >= Enough ? 1 : share;

    public override void _Process(double delta)
    {
        float day = Daylight.Bright;
        if (Mathf.Abs(day - _day) > 0.01f)
        {
            _day = day;
            foreach (var (glass, _, _, _) in _rows) glass.SetShaderParameter("day", day);
        }
        Feast = Mathf.Max(0, Feast - (float)delta);
        // A shaft that stands strains nobody: then the windows are dark anyway.
        float turns = Shaft?.Turns() ?? float.MaxValue, goal = Shaft == null || turns < 20 ? 0 : Mathf.Clamp(1 - (turns - Shaft.Breaks) / Margin, 0, 1);
        float strain = Mathf.MoveToward(_strain, goal, 0.8f * (float)delta);
        // When threads strain it comes at a blow: there are only seconds left.
        float under = Mathf.MoveToward(_under, Shaft?.Danger?.Invoke() ?? goal >= 1 ? 1 : 0, 2.5f * (float)delta);
        if (strain > 0) _wave = (_wave + Mathf.Lerp(Slow, Fast, under) * (float)delta) % 1;
        if (strain > 0 || _strain > 0)
            foreach (var (glass, _, _, _) in _rows)
            {
                glass.SetShaderParameter("strain", strain);
                glass.SetShaderParameter("depth", strain * Mathf.Lerp(0.45f, 0.92f, under));
                glass.SetShaderParameter("wave", _wave);
            }
        (_strain, _under) = (strain, under);
        for (int i = 0; i < _rows.Count; i++)
        {
            var (glass, share, broken, dark) = _rows[i];
            int now = Broken?.Invoke(i) ?? 0;
            dark = now > broken ? Dark : Mathf.Max(0, dark - (float)delta);
            // They go out at a blow, and come back one after the other.
            float next = dark > 0 ? Mathf.MoveToward(share, 0, 5 * (float)delta) : Mathf.MoveToward(share, Goal(i), 0.45f * (float)delta);
            glass.SetShaderParameter("alarm", Mathf.Clamp((dark - (Dark - Red)) / Red, 0, 1));
            if (next != share) glass.SetShaderParameter("share", next);
            _rows[i] = (glass, next, now, dark);
        }
    }

    private const string Code = """
        shader_type spatial;
        uniform float share = 1.0;
        uniform float alarm = 0.0;
        uniform float strain = 0.0;
        uniform float depth = 0.0;
        uniform float wave = 0.0;
        uniform float bay = 2.3;
        uniform float day = 0.0;
        uniform float row = 0.0;
        uniform vec3 glass : source_color = vec3(0.055, 0.068, 0.078);
        uniform vec3 light : source_color = vec3(0.92, 0.56, 0.25);
        varying vec3 at;
        void vertex() { at = VERTEX; }
        void fragment() {
            float n = floor(at.x / bay + 0.5);
            // Every window has its place in the order in which they are lit, spread evenly over the floor.
            float turn = 0.02 + 0.96 * fract(n * 0.61803 + row * 0.37 + 10.0);
            float on = smoothstep(turn - 0.015, turn + 0.015, share);
            // The last ones that still get something struggle.
            float weak = (1.0 - step(0.99, share)) * (1.0 - smoothstep(0.02, 0.16, share - turn));
            on *= 1.0 - weak * (0.35 + 0.35 * sin(TIME * 13.0 + n * 5.0) * sin(TIME * 3.1 + n * 2.0));
            // Behind the glass belts and looms go to and fro.
            on *= 0.95 + 0.05 * sin(TIME * 7.0 + n * 2.4 + at.x * 3.0);
            // Gas and belts sink together: darker and browner, and a dark wave runs along the floor, eight windows from one to the next.
            float crest = 0.5 + 0.5 * cos(6.28318 * (n / 8.0 - wave));
            float sag = 1.0 - (1.0 - 0.30 * strain) * (1.0 - depth * crest * crest);
            vec3 lamp = mix(light, vec3(light.r, light.g * 0.62, light.b * 0.35), strain * 0.7);
            // By day nothing glows orange: the rooms behind are bright and pale, and the dark panes are those where nobody works.
            lamp = mix(lamp, mix(vec3(0.60, 0.56, 0.47), vec3(0.52, 0.35, 0.20), strain * 0.7), day * 0.85);
            float red = alarm; // one flare that fades: rows as wide as the mill must never flash quickly, red least of all
            ALBEDO = mix(glass, lamp * mix(0.45, 0.50, day) * (1.0 - sag), on);
            EMISSION = mix(lamp * on * mix(0.17, 0.05, day) * (1.0 - sag), vec3(0.75, 0.035, 0.012), red);
            ROUGHNESS = mix(0.35, 0.7, on);
        }
        """;
}
