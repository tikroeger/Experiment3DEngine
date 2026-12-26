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
    private float _strain, _under, _wave, _day, _run;

    /// <summary>From this on a customer is content, and then the whole floor is lit.</summary>
    private const float Enough = 0.95f;

    private readonly List<(ShaderMaterial Glass, float Share, int Broken, float Dark)> _rows = new();
    private static Shader? _shader;

    /// <summary>The glass of the next floor. Windows stand every <paramref name="bay"/> metres, one of them at 0, their middle at the height <paramref name="middle"/>.</summary>
    public Material Row(int number, float bay, float middle)
    {
        var glass = new ShaderMaterial { Shader = _shader ??= new Shader { Code = Code } };
        glass.SetShaderParameter("bay", bay);
        glass.SetShaderParameter("row", number);
        glass.SetShaderParameter("middle", middle);
        _rows.Add((glass, Goal(number), int.MaxValue, 0)); // what broke before one looked is no news
        glass.SetShaderParameter("share", Goal(number));
        return glass;
    }

    /// <summary>For so many seconds every window is lit, whoever works behind it.</summary>
    public float Feast { get; set; }

    /// <summary>Whether the game stands still, and with it the belts.</summary>
    public Func<bool>? Paused { get; set; }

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
        // The belts run as the shaft does, and stand with it.
        if (Paused?.Invoke() != true) _run = (_run + 0.8f * Mathf.Min(Shaft?.Turns() ?? 230, 300) / 230 * (float)delta) % 1000;
        foreach (var (glass, _, _, _) in _rows) glass.SetShaderParameter("run", _run);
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
        uniform float middle = 0.0;
        uniform float run = 0.0;
        uniform vec3 glass : source_color = vec3(0.055, 0.068, 0.078);
        uniform vec3 light : source_color = vec3(0.92, 0.56, 0.25);
        varying vec3 at;
        float hash(float a) { return fract(sin(a * 12.9898 + 4.1) * 43758.5453); }
        float edge(float d) { return 1.0 - smoothstep(-0.02, 0.02, d); }
        float limb(vec2 p, vec2 a, vec2 b, float thick) {
            vec2 d = b - a;
            return edge(length(p - a - d * clamp(dot(p - a, d) / dot(d, d), 0.0, 1.0)) - thick);
        }
        // What stands in the light of the room, 0 to 1. Three rooms take turns, each also the other way round, so that no two beside each other are alike:
        // a loom with its belt and somebody at it, racks with bobbins, and a passage with only a column and the backs of machines.
        float inside(vec2 p, float n) {
            float own = hash(n * 1.7 + row * 17.0), kind = mod(n * 2.0 + row * 1.0 + floor(own * 1.6) + 30.0, 3.0);
            p.x = (p.x + 0.16 * (own - 0.5)) * (hash(n * 3.1 + row * 5.0) < 0.5 ? -1.0 : 1.0);
            float dark = edge(abs(p.y - 0.84) - 0.045); // the shaft
            if (kind < 0.5) {
                dark = max(dark, edge(max(abs(p.x - 0.22) - 0.44, p.y + 0.52)));
                dark = max(dark, edge(max(abs(p.x - 0.22) - 0.40, abs(p.y + 0.22) - 0.05)));
                dark = max(dark, edge(max(abs(abs(p.x - 0.22) - 0.36) - 0.045, p.y + 0.20)));
                float along = p.x - mix(0.30, 0.52, (p.y + 0.2) / 1.04);
                float belt = edge(abs(abs(along) - 0.08) - 0.028) * step(-0.2, p.y) * step(p.y, 0.84);
                dark = max(dark, belt * (0.60 + 0.35 * step(0.22, fract(p.y * 0.9 + sign(along) * run + own))));
                if (own > 0.25) {
                    float lean = 0.03 * sin(run * 2.2 + n);
                    vec2 head = vec2(-0.40 + lean, 0.13);
                    dark = max(dark, edge(length((p - head) * vec2(1.15, 1.0)) - 0.105));
                    dark = max(dark, limb(p, vec2(-0.43 + 0.6 * lean, -0.18), vec2(-0.45, -0.75), 0.145));
                    dark = max(dark, limb(p, vec2(-0.36 + 0.6 * lean, -0.14), vec2(-0.10, -0.25 + lean), 0.045));
                }
            } else if (kind < 1.5) {
                float shelf = min(abs(p.y + 0.30), min(abs(p.y - 0.02), abs(p.y - 0.34)));
                float bobbins = step(-0.62, p.y) * step(p.y, 0.48) * edge(abs(fract(p.x * 5.5) - 0.5) - 0.27) * step(0.35, hash(floor(p.x * 5.5) + floor((p.y + 0.62) / 0.32) * 9.0 + n))
                    * edge(fract((p.y + 0.62) / 0.32) - 0.62);
                dark = max(dark, max(edge(shelf - 0.02), bobbins * 0.8) * step(abs(p.x + 0.1), 0.5));
                dark = max(dark, edge(p.y + 0.62));
            } else {
                dark = max(dark, edge(abs(p.x + 0.34) - 0.07));
                dark = max(dark, edge(max(abs(p.x + 0.34) - 0.13, abs(p.y - 0.70) - 0.05)));
                dark = max(dark, edge(p.y + 0.60 - 0.16 * step(0.05, p.x) - 0.10 * step(0.40, p.x)));
            }
            return dark;
        }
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
            lamp = mix(lamp, mix(vec3(0.62, 0.55, 0.42), vec3(0.52, 0.35, 0.20), strain * 0.7), day * 0.85);
            // A room and no blind: brighter above, where the light of the far windows is, and dark things in it.
            vec2 p = vec2(at.x - n * bay, at.y - middle);
            float deep = smoothstep(-1.0, 0.7, p.y) * (1.0 - 0.45 * smoothstep(0.25, 0.75, abs(p.x)));
            lamp *= mix(mix(0.62, 0.34, day), mix(1.18, 1.08, day), deep);
            lamp *= 1.0 - mix(0.50, 0.66, day) * inside(p, n);
            float red = alarm; // one flare that fades: rows as wide as the mill must never flash quickly, red least of all
            // In a dark pane the sky lies, by day, slanting and a little different in each.
            vec3 pane = glass + day * vec3(0.050, 0.060, 0.070) * smoothstep(-0.5, 1.3, p.y + 0.5 * p.x + 0.5 * hash(n * 7.0 + row));
            ALBEDO = mix(pane, lamp * mix(0.45, 0.50, day) * (1.0 - sag), on);
            EMISSION = mix(lamp * on * mix(0.17, 0.05, day) * (1.0 - sag), vec3(0.75, 0.035, 0.012), red);
            ROUGHNESS = mix(0.35, 0.7, on);
        }
        """;
}
