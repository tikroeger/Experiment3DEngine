using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// Small clouds that rise, spread and fade: steam, smoke, ash, spray. They are soft discs lit by the scene, all drawn in one
/// go, and cost nothing while there are none. For the lasting smoke and steam of the simulation there is <see cref="GasView"/>.
/// </summary>
public sealed partial class SoftPuffs : Node3D
{
    private const string PuffShader = """
        shader_type spatial;
        render_mode skip_vertex_transform, shadows_disabled, depth_draw_never, specular_disabled, diffuse_lambert_wrap;
        uniform float now;
        uniform float ragged = 0.0;
        uniform vec2 wind = vec2(0.0);
        uniform sampler2D depth_texture : hint_depth_texture, repeat_disable, filter_nearest;
        varying float shown;
        varying vec2 disc;
        varying vec2 own;

        // INSTANCE_CUSTOM: when it came, seconds it lasts, metres it rises, a number of its own.
        void vertex() {
            float life = clamp((now - INSTANCE_CUSTOM.x) / INSTANCE_CUSTOM.y, 0.0, 1.0), seed = INSTANCE_CUSTOM.w;
            float size = length(MODEL_MATRIX[0].xyz) * (0.35 + 0.65 * sqrt(life));
            vec3 at = MODEL_MATRIX[3].xyz;
            at.y += INSTANCE_CUSTOM.z * (1.0 - (1.0 - life) * (1.0 - life));
            at.xz += 0.25 * life * vec2(sin(seed * 40.0 + life * 3.0), cos(seed * 57.0 + life * 2.6));
            at.xz += wind * INSTANCE_CUSTOM.y * life * life; // straight up at first, then more and more with the wind
            shown = smoothstep(0.0, 0.12, life) * (1.0 - smoothstep(0.35, 1.0, life));
            disc = VERTEX.xy * 2.0;
            own = vec2(seed, life);
            // A little towards the viewer, so that the ground does not cut it off.
            VERTEX = (VIEW_MATRIX * vec4(at, 1.0)).xyz + vec3(VERTEX.xy * 2.0 * size * vec2(1.0, 1.0 + 0.5 * ragged * life), 0.3);
            NORMAL = vec3(0.0, 0.0, 1.0);
        }
        void fragment() {
            float r = length(disc);
            if (ragged > 0.0) {
                float a = atan(disc.y, disc.x) + own.x * 40.0;
                r *= 1.0 + ragged * (0.30 + 0.14 * sin(3.0 * a + 2.0 * own.y) + 0.10 * sin(5.0 * a - 3.0 * own.y) + 0.06 * sin(9.0 * a + r * 6.0));
            }
            if (r >= 1.0) discard;
            NORMAL = normalize(vec3(disc * 0.8, 1.0 - 0.5 * r));
            ALBEDO = COLOR.rgb;
            // It fades into what is close behind it, so that a wall does not cut it along a line.
            vec4 seen = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, textureLod(depth_texture, SCREEN_UV, 0.0).r, 1.0);
            ALPHA = COLOR.a * smoothstep(0.0, 0.45, VERTEX.z - seen.z / seen.w) * shown * (1.0 - r * r) * (1.0 - 0.4 * r);
        }
        """;

    private const int Floats = 20;
    private static Shader? _code;
    private static readonly StringName PNow = "now";

    private readonly ShaderMaterial _paint = new() { Shader = _code ??= new Shader { Code = PuffShader }, RenderPriority = 1 };
    private readonly MultiMesh _multi = new() { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true };
    private readonly MultiMeshInstance3D _node = new() { CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
    private readonly List<(float End, float[] Data, Vector3 At)> _puffs = new();
    private float[] _buffer = Array.Empty<float>();
    private float _now;
    private int _made;
    private bool _dirty;

    public static SoftPuffs Create(int most)
    {
        var puffs = new SoftPuffs { Name = "Puffs", Most = most };
        puffs._multi.Mesh = new QuadMesh { Size = Vector2.One, Material = puffs._paint };
        puffs._node.Multimesh = puffs._multi;
        puffs.AddChild(puffs._node);
        IsoCamera.IgnoreHeight(puffs);
        return puffs;
    }

    /// <summary>When there are as many as this, no more are added until some have gone.</summary>
    public int Most { get; set; }
    public int Count => _puffs.Count;
    /// <summary>0: round, as at first. 1: with uneven edges and drawn out as they rise, for steam that is seen from near by.</summary>
    public float Ragged { set => _paint.SetShaderParameter("ragged", value); }

    /// <summary>Metres a second along X and Z that the air carries them once they have lost their own way.</summary>
    public Vector2 Wind { set => _paint.SetShaderParameter("wind", value); }

    /// <param name="radius">Metres, when it has spread.</param>
    /// <param name="rise">Metres it goes up in its time.</param>
    public void Add(Vector3 at, Color color, float radius, float rise, float seconds, float delay = 0)
    {
        if (_puffs.Count >= Most) return;
        if (_puffs.Count == 0) _now = 0; // starts anew, so that it stays precise
        color = color.SrgbToLinear();
        float seed = _made++ * 0.618034f % 1;
        _puffs.Add((_now + delay + seconds, new[]
        {
            radius, 0, 0, at.X, 0, radius, 0, at.Y, 0, 0, radius, at.Z,
            color.R, color.G, color.B, color.A, _now + delay, seconds, rise, seed,
        }, at));
        _dirty = true;
    }

    public void Clear()
    {
        _puffs.Clear();
        _node.Visible = false;
    }

    public override void _Process(double delta)
    {
        if (_puffs.Count == 0) return;
        _now += (float)delta;
        _dirty |= _puffs.RemoveAll(p => p.End <= _now) > 0;
        _node.Visible = _puffs.Count > 0;
        if (!_node.Visible) return;
        _paint.SetShaderParameter(PNow, _now);
        if (!_dirty) return;
        _dirty = false;

        if (_multi.InstanceCount < _puffs.Count)
        {
            _multi.InstanceCount = (_puffs.Count + 31) & ~31;
            _buffer = new float[_multi.InstanceCount * Floats];
        }
        Vector3 low = _puffs[0].At, high = low;
        for (int i = 0; i < _puffs.Count; i++)
        {
            _puffs[i].Data.CopyTo(_buffer, i * Floats);
            low = low.Min(_puffs[i].At);
            high = high.Max(_puffs[i].At);
        }
        _multi.Buffer = _buffer;
        _multi.VisibleInstanceCount = _puffs.Count;
        _node.CustomAabb = new Aabb(low, high - low).Grow(4);
    }
}
