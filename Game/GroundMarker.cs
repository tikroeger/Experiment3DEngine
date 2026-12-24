using System.Collections.Generic;
using Godot;

/// <summary>
/// Marks a place on the ground: a glowing outline between two dark ones, a faint fill and a
/// ripple running inwards, with an arrow bobbing above it if wanted. The bright line shows on dark
/// floors, the dark ones on snow. It is painted onto whatever surface lies inside its volume, so it
/// follows snow, slopes and steps by itself, and it ignores light and fog.
/// The origin is on the ground in the middle of the place.
/// </summary>
public partial class GroundMarker : Node3D
{
    private const string PaintShader = """
        shader_type spatial;
        render_mode unshaded, fog_disabled, shadows_disabled, cull_front, depth_test_disabled, depth_draw_never;
        stencil_mode read, compare_not_equal, 77; // KeepOffMark

        uniform sampler2D depth : hint_depth_texture, filter_nearest;
        uniform vec3 colour : source_color;
        uniform vec3 rim : source_color;
        uniform vec2 half_size;
        uniform float corner;
        uniform float below;
        uniform float above;
        uniform float fill;
        uniform float pulse;

        // A line around d = 0 with soft edges about a pixel wide.
        float line(float d, float half_width, float pixel) {
            return 1.0 - smoothstep(half_width - 0.5 * pixel, half_width + 0.5 * pixel, abs(d));
        }

        void fragment() {
            // Where the surface behind this pixel is, in the space of the marker.
            vec4 view = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, texture(depth, SCREEN_UV).r, 1.0);
            vec3 at = (inverse(MODEL_MATRIX) * INV_VIEW_MATRIX * vec4(view.xyz / view.w, 1.0)).xyz;
            at.y += 0.5 * (above - below); // the volume hangs around its own middle
            if (at.y < -below || at.y > above) discard;

            // Metres from the outline, negative inside.
            vec2 q = abs(at.xz) - half_size + corner;
            float d = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - corner;
            if (d > 0.0) discard;

            // Lines never get thinner than a few pixels, however far the view is zoomed out.
            float pixel = 2.0 / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y);
            float core = max(0.045, 1.4 * pixel), dark = core + max(0.05, 1.6 * pixel);
            float edge = d + dark + pixel;
            float bright = line(edge, core, pixel);

            float inner = min(half_size.x, half_size.y);
            float wave = fract(TIME * 0.45);
            float ripple = line(edge + 0.1 + wave * (inner * 0.7), core * 0.7, pixel) * (1.0 - wave) * pulse;
            float glow = fill * (0.55 + 0.45 * exp(3.0 * edge / inner)) * (1.0 + 0.25 * pulse * sin(TIME * 2.8)) * step(edge, 0.0);

            // Nothing on walls, and fill and ripple only where it is fairly level, so that they
            // hardly touch whoever stands in the place.
            vec3 normal = normalize(cross(dFdx(at), dFdy(at)));
            float ground = smoothstep(0.15, 0.35, abs(normal.y)), level = smoothstep(0.35, 0.75, abs(normal.y));
            glow *= level;
            ripple *= level;

            float strength = max(line(edge, dark, pixel) * 0.95 * ground, max(bright * ground, ripple));
            ALPHA = max(strength, glow);
            ALBEDO = mix(mix(colour, rim, line(edge, dark, pixel)), colour * 1.15, max(bright, ripple * step(edge, -dark)));
        }
        """;

    private const string ArrowShader = """
        shader_type spatial;
        render_mode unshaded, fog_disabled, shadows_disabled;
        uniform vec3 colour : source_color;
        void fragment() {
            // Lighter towards the viewer, so that it looks round without any light on it.
            ALBEDO = colour * mix(0.72, 1.15, clamp(dot(NORMAL, VIEW), 0.0, 1.0));
        }
        """;

    private const string RimShader = """
        shader_type spatial;
        render_mode unshaded, fog_disabled, shadows_disabled, cull_front;
        uniform vec3 colour : source_color;
        void vertex() { VERTEX += NORMAL * 0.06; }
        void fragment() { ALBEDO = colour; }
        """;

    private static Shader? _paintCode, _arrowCode, _rimCode;

    private readonly ShaderMaterial _paint = new() { Shader = _paintCode ??= new Shader { Code = PaintShader } };
    private readonly ShaderMaterial _arrowPaint = new() { Shader = _arrowCode ??= new Shader { Code = ArrowShader } };
    private readonly ShaderMaterial _rimPaint = new() { Shader = _rimCode ??= new Shader { Code = RimShader } };
    private readonly BoxMesh _volume = new();
    private readonly MeshInstance3D _box = new() { CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    private MeshInstance3D? _arrow;
    private Color _color;
    private Vector2 _size;
    private float _arrowHeight;
    private bool _animated = true;

    /// <summary>How far below and above its origin the marker looks for ground.</summary>
    private const float Below = 0.3f;
    private float _reach;

    /// <param name="size">Width (X) and depth (Z) in metres.</param>
    /// <param name="corner">Radius of the corners; half the size or more gives a circle or an oval with straight sides.</param>
    /// <param name="fill">Strength of the colour inside the outline, 0 to 1.</param>
    /// <param name="arrowHeight">Height of the tip of the arrow above the origin; 0 for no arrow.</param>
    /// <param name="reach">See <see cref="Reach"/>.</param>
    public static GroundMarker Create(Color color, Vector2 size, float corner = 0.3f, float fill = 0.32f, float arrowHeight = 0, float reach = 0.6f)
    {
        var marker = new GroundMarker { Name = "GroundMarker" };
        marker._volume.Material = marker._paint;
        marker._box.Mesh = marker._volume;
        marker.AddChild(marker._box);
        marker._paint.SetShaderParameter("below", Below);
        marker._paint.SetShaderParameter("fill", fill);
        marker._paint.SetShaderParameter("corner", Mathf.Min(corner, Mathf.Min(size.X, size.Y) / 2));
        marker.Size = size;
        marker.Reach = reach;
        marker.Color = color;
        marker.Animated = true;
        marker.ArrowHeight = arrowHeight;
        return marker;
    }

    /// <summary>What <see cref="KeepOff"/> leaves in the stencil buffer; the paint shader skips pixels that have it.</summary>
    private const int KeepOffMark = 77;

    /// <summary>
    /// Keeps every ground marker off a model: furniture, a counter, a vehicle. Call it once when the model is complete.
    /// It works for the opaque standard materials of the model, which it replaces with copies on this model only;
    /// parts with a shader of their own are still painted.
    /// </summary>
    public static void KeepOff(Node model)
    {
        var copies = new Dictionary<Material, Material>();
        void Visit(Node node)
        {
            if (node is MeshInstance3D { Mesh: { } mesh } part)
                for (int i = 0; i < mesh.GetSurfaceCount(); i++)
                {
                    if (part.GetActiveMaterial(i) is not BaseMaterial3D { Transparency: BaseMaterial3D.TransparencyEnum.Disabled } material) continue;
                    if (!copies.TryGetValue(material, out var copy))
                    {
                        var marked = (BaseMaterial3D)material.Duplicate();
                        marked.StencilMode = BaseMaterial3D.StencilModeEnum.Custom;
                        marked.StencilFlags = (int)BaseMaterial3D.StencilFlagsEnum.Write;
                        marked.StencilCompare = BaseMaterial3D.StencilCompareEnum.Always;
                        marked.StencilReference = KeepOffMark;
                        copies[material] = copy = marked;
                    }
                    if (part.MaterialOverride != null) { part.MaterialOverride = copy; break; }
                    part.SetSurfaceOverrideMaterial(i, copy);
                }
            foreach (var child in node.GetChildren()) Visit(child);
        }
        Visit(model);
    }

    /// <summary>May be changed at any time; the dark lines follow in a dark shade of it.</summary>
    public Color Color
    {
        get => _color;
        set
        {
            if (value == _color) return;
            _color = value;
            var rim = Color.FromHsv(value.H, Mathf.Min(value.S * 1.2f, 1), 0.20f);
            _paint.SetShaderParameter("colour", value);
            _paint.SetShaderParameter("rim", rim);
            _arrowPaint.SetShaderParameter("colour", value);
            _rimPaint.SetShaderParameter("colour", rim);
        }
    }

    public Vector2 Size
    {
        get => _size;
        set
        {
            _size = value;
            _volume.Size = new Vector3(value.X, _reach + Below, value.Y);
            _paint.SetShaderParameter("half_size", value / 2);
        }
    }

    /// <summary>
    /// How high above the origin the ground may be. Everything roughly level below that is painted, so keep it just above
    /// the snow where shelves, awnings or low roofs hang over the place.
    /// </summary>
    public float Reach
    {
        get => _reach;
        set
        {
            _reach = value;
            Size = _size;
            _box.Position = new Vector3(0, (value - Below) / 2, 0);
            _paint.SetShaderParameter("above", value);
        }
    }

    /// <summary>Without animation the outline and the arrow stand still.</summary>
    public bool Animated
    {
        get => _animated;
        set
        {
            _animated = value;
            _paint.SetShaderParameter("pulse", value ? 1f : 0f);
        }
    }

    /// <summary>Height of the tip of the arrow above the origin; 0 for no arrow.</summary>
    public float ArrowHeight
    {
        get => _arrowHeight;
        set
        {
            _arrowHeight = value;
            if (value <= 0) { _arrow?.QueueFree(); _arrow = null; return; }
            if (_arrow != null) return;
            var mesh = SoftMesh.Loft(_arrowPaint, new Ring[]
            {
                new(0, 0.03f, 0.03f), new(0.06f, 0.10f, 0.10f), new(0.52f, 0.40f, 0.40f), new(0.62f, 0.40f, 0.40f), new(0.68f, 0.33f, 0.33f),
            }, 16, smoothing: 1);
            _arrow = new MeshInstance3D { Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            _arrow.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = _rimPaint, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            AddChild(_arrow);
            PlaceArrow();
        }
    }

    public override void _Process(double delta) => PlaceArrow();

    private void PlaceArrow()
    {
        if (_arrow == null) return;
        float time = _animated ? Time.GetTicksMsec() * 0.001f : 0;
        _arrow.Position = new Vector3(0, _arrowHeight + 0.15f * Mathf.Sin(time * 2.8f), 0);
    }
}
