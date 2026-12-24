using System;
using System.Collections.Generic;
using Godot;
using Sim;

/// <summary>
/// Paints a way through the world onto the ground: a soft dashed line with rounded bends that follows snow and stairs, and
/// a ring around the cell it ends in. The part beyond <see cref="Show"/>'s <c>within</c> has a second colour: too far for this turn.
/// Like <see cref="CellOverlay"/> it can be read on any ground, and nothing hidden by the cutaway is painted.
/// </summary>
public partial class GroundRoute : Node3D
{
    private const int MaxPoints = 128;

    private const string PaintShader = """
        shader_type spatial;
        render_mode unshaded, fog_disabled, shadows_disabled, cull_front, depth_test_disabled, depth_draw_never;
        stencil_mode read, compare_not_equal, 77; // GroundMarker.KeepOff

        uniform sampler2D depth : hint_depth_texture, filter_nearest;
        uniform sampler2D normals : hint_normal_roughness_texture, filter_nearest;
        uniform vec4 points[128]; // w: metres from the start
        uniform int count;
        uniform float within;
        uniform vec3 colour : source_color;
        uniform vec3 beyond : source_color;
        uniform vec3 rim : source_color;
        uniform float drift;

        float line(float d, float half_width, float pixel) {
            return 1.0 - smoothstep(half_width - 0.5 * pixel, half_width + 0.5 * pixel, d);
        }

        void fragment() {
            float z = texture(depth, SCREEN_UV).r;
            vec4 view = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, z, 1.0);
            vec3 at = (INV_VIEW_MATRIX * vec4(view.xyz / view.w, 1.0)).xyz;
            vec3 normal = mat3(INV_VIEW_MATRIX) * (texture(normals, SCREEN_UV).xyz * 2.0 - 1.0);
            float up = normal.y / max(length(normal), 0.001);
            if (z <= 0.0 || up < 0.2) discard;

            float off = 1e6, along = 0.0;
            for (int i = 0; i + 1 < count; i++) {
                vec3 a = points[i].xyz, b = points[i + 1].xyz;
                vec2 ab = b.xz - a.xz;
                float s = clamp(dot(at.xz - a.xz, ab) / max(dot(ab, ab), 1e-6), 0.0, 1.0);
                if (abs(at.y - mix(a.y, b.y, s)) > 0.6) continue;
                float d = distance(at.xz, a.xz + ab * s);
                if (d < off) { off = d; along = mix(points[i].w, points[i + 1].w, s); }
            }
            float pixel = 2.0 / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y);
            float core = max(0.055, 1.3 * pixel), dark = core + max(0.04, 1.4 * pixel);

            // The line stops short of the ring.
            vec4 last = points[count - 1];
            float end = distance(at.xz, last.xz);
            if (abs(at.y - last.y) > 0.6) end = 1e6;
            float dash = abs(fract((along - TIME * drift) / 0.5) - 0.5) * 0.5; // metres from the middle of a dash
            float dashed = length(vec2(max(dash - 0.10, 0.0), off));
            float clear = step(0.42, end);
            float bright = line(dashed, core, pixel) * clear;
            float outer = line(dashed, dark, pixel) * clear;
            float ring = abs(end - 0.30);
            bright = max(bright, line(ring, core, pixel));
            outer = max(outer, line(ring, dark, pixel));

            float fade = smoothstep(0.2, 0.5, up);
            ALPHA = max(outer * 0.8, bright) * fade;
            vec3 tone = along > within + 0.01 ? beyond : colour;
            ALBEDO = mix(rim, tone * 1.15, bright);
        }
        """;

    private static Shader? _code;
    private readonly ShaderMaterial _paint = new() { Shader = _code ??= new Shader { Code = PaintShader }, RenderPriority = CellOverlay.Priority + 6 };
    private readonly BoxMesh _volume = new();
    private readonly MeshInstance3D _box = new() { CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
    private World _world = null!;
    private WorldView? _view;
    private Cutaway _cut = Cutaway.None;
    private readonly List<Int3> _cells = new();
    private int _within;

    /// <param name="color">The way as far as one gets.</param>
    /// <param name="beyond">The rest of it.</param>
    public static GroundRoute Create(World world, WorldView? view, Color color, Color beyond)
    {
        var route = new GroundRoute { Name = "GroundRoute", _world = world, _view = view, ProcessPriority = 20 };
        route._volume.Material = route._paint;
        route._box.Mesh = route._volume;
        route.AddChild(route._box);
        IsoCamera.IgnoreHeight(route);
        route._paint.SetShaderParameter("colour", color);
        route._paint.SetShaderParameter("beyond", beyond);
        route._paint.SetShaderParameter("rim", Color.FromHsv(color.H, Mathf.Min(color.S * 1.2f, 1), 0.16f));
        route._paint.SetShaderParameter("drift", 0.35f);
        return route;
    }

    /// <summary>Cells the player is not to know about, for example because nobody has seen them; the way is not drawn there. Null for none.</summary>
    public Func<Int3, bool>? Conceals { get; set; }

    /// <summary>Draws the way again, after the answers of <see cref="Conceals"/> or the ground have changed.</summary>
    public void Refresh() => Build();

    /// <summary>The cells of the way shown, both ends included; empty for none.</summary>
    public IReadOnlyList<Int3> Cells => _cells;

    /// <summary>Shows a way from cell to neighbouring cell. Cells after the one numbered <paramref name="within"/> are shown as out of reach.</summary>
    public void Show(IReadOnlyList<Int3> cells, int within = int.MaxValue)
    {
        bool same = cells.Count == _cells.Count && within == _within;
        for (int i = 0; same && i < cells.Count; i++) same = cells[i] == _cells[i];
        if (same) return;
        _cells.Clear();
        _cells.AddRange(cells);
        _within = within;
        Build();
    }

    public void Clear() => Show(Array.Empty<Int3>());

    public override void _Process(double delta)
    {
        var cut = _view?.Cut ?? Cutaway.None;
        if (cut == _cut) return;
        _cut = cut;
        Build();
    }

    private void Build()
    {
        // Only the last piece in sight of a way that is partly hidden: it leads to where one points.
        int first = _cells.Count;
        while (first > 0 && !_cut.IsHidden(_cells[first - 1]) && Conceals?.Invoke(_cells[first - 1]) != true) first--;
        _box.Visible = _cells.Count - first > 1;
        if (!_box.Visible) return;

        var way = new List<(Vector3 At, bool Reached)>();
        for (int i = first; i < _cells.Count; i++) way.Add((Ground(_cells[i]), i <= _within));
        // Bends are rounded, and straight pieces need only their ends.
        var points = new List<(Vector3 At, bool Reached)> { way[0] };
        for (int i = 1; i < way.Count - 1; i++)
        {
            var (at, reached) = way[i];
            Vector3 before = way[i - 1].At, after = way[i + 1].At;
            bool turnsOut = way[i + 1].Reached != reached;
            if ((at - before).DistanceSquaredTo(after - at) < 1e-4f && !turnsOut) continue;
            if (turnsOut || way.Count * 3 > MaxPoints) { points.Add(way[i]); continue; }
            Vector3 from = at.Lerp(before, 0.4f), to = at.Lerp(after, 0.4f);
            for (int k = 0; k <= 3; k++)
            {
                float t = k / 3f;
                points.Add((from.Lerp(at, t).Lerp(at.Lerp(to, t), t), reached));
            }
        }
        points.Add(way[^1]);
        // Longer than anybody walks in a turn: the far end matters.
        if (points.Count > MaxPoints) points.RemoveRange(0, points.Count - MaxPoints);

        var data = new Vector4[MaxPoints];
        float length = 0, within = 0;
        Vector3 low = points[0].At, high = low;
        for (int i = 0; i < points.Count; i++)
        {
            var at = points[i].At;
            if (i > 0) length += new Vector2(at.X - points[i - 1].At.X, at.Z - points[i - 1].At.Z).Length();
            if (points[i].Reached) within = length;
            data[i] = new Vector4(at.X, at.Y, at.Z, length);
            low = low.Min(at);
            high = high.Max(at);
        }
        _paint.SetShaderParameter("points", data);
        _paint.SetShaderParameter("count", points.Count);
        _paint.SetShaderParameter("within", within);
        var margin = new Vector3(0.6f, 0.7f, 0.6f);
        _volume.Size = high - low + margin * 2;
        _box.Position = (low + high) / 2;
    }

    private Vector3 Ground(Int3 c) =>
        new(c.X + 0.5f, Math.Min(Nav.FeetHeight(_world, c) + _world.GetFill(c).Amt / 255f, c.Y + 1f), c.Z + 0.5f);
}
