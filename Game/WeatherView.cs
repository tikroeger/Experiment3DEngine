using Godot;
using Sim;

/// <summary>
/// The specks of a <see cref="WeatherLook"/>. They fill a box around the point the camera looks at
/// and re-enter on the opposite side when they leave it, so a fixed number is enough for a world
/// of any size. The box grows with the zoom: panning and orbiting move past the specks as past
/// real ones, while zooming leaves them where they are on screen.
/// </summary>
public partial class WeatherView : MultiMeshInstance3D
{
    private const float ReferenceZoom = 30f;
    /// <summary>Edge lengths of the box, in screen heights. Wide enough to fill the screen at every camera angle.</summary>
    private static readonly Vector3 BoxShape = new(3.6f, 1.2f, 3.6f);

    private const string SpeckShader = """
        shader_type spatial;
        render_mode unshaded, fog_disabled, skip_vertex_transform, cull_disabled, depth_draw_never;

        uniform vec4 colour : source_color;
        uniform vec3 focus;    // world position the camera looks at
        uniform vec3 box;      // size of the volume in metres
        uniform vec3 offset;   // how far everything has moved, in boxes
        uniform float size;
        uniform float sway;
        uniform float twinkle;
        uniform vec4 indoors;  // min x, min z, max x, max z of a building shown without its roof
        uniform float indoors_y;
        varying flat float alpha;

        vec3 random3(uint n) {
            uvec3 h = uvec3(n, n + 7919u, n + 104729u) * 1664525u + 1013904223u;
            h ^= h >> 16u; h *= 2654435769u; h ^= h >> 15u; h *= 2246822519u; h ^= h >> 13u;
            return vec3(h >> 8u) / 16777216.0;
        }

        void vertex() {
            uint id = uint(INSTANCE_ID);
            vec3 place = fract(random3(id * 2u) + offset);
            vec3 trait = random3(id * 2u + 1u);

            // Fade out towards the borders of the box, where specks jump to the other side.
            vec3 border = min(place, 1.0 - place);
            alpha = smoothstep(0.0, 0.08, min(border.x, min(border.y, border.z)));
            alpha *= mix(0.5, 1.0, trait.x);
            alpha *= 1.0 - twinkle * (0.5 + 0.5 * sin(TIME * mix(0.4, 1.3, trait.y) + trait.z * 6.283));

            vec3 world = focus + (place - vec3(0.5, 0.35, 0.5)) * box;
            float phase = TIME * mix(0.5, 1.1, trait.z) + trait.x * 6.283;
            world.xz += sway * vec2(sin(phase), cos(phase * 0.8 + trait.y * 6.283));

            // Nothing between the viewer and the floor of the open building.
            vec3 ahead = -INV_VIEW_MATRIX[2].xyz;
            vec2 floor_point = world.xz + ahead.xz * (indoors_y - world.y) / ahead.y;
            if (all(greaterThan(floor_point, indoors.xy)) && all(lessThan(floor_point, indoors.zw))) alpha = 0.0;

            VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz + vec3(VERTEX.xy * size * mix(0.55, 1.25, trait.y), 0.0);
            POSITION = PROJECTION_MATRIX * vec4(VERTEX, 1.0);
            // The near plane sits just above the scene; specks closer than that are still drawn.
            POSITION.z = min(POSITION.z, POSITION.w);
        }

        void fragment() {
            ALBEDO = colour.rgb;
            ALPHA = colour.a * alpha * (1.0 - smoothstep(0.35, 1.0, length(UV * 2.0 - 1.0)));
        }
        """;

    private readonly WeatherLook _look = null!;
    private readonly ShaderMaterial _material = new();
    private Vector3 _offset;
    private Vector3? _lastFocus;

    public WeatherView() { } // for Godot

    public WeatherView(WeatherLook look)
    {
        Name = "WeatherView";
        IsoCamera.IgnoreHeight(this);
        _look = look;
        _material.Shader = new Shader { Code = SpeckShader };
        _material.SetShaderParameter("colour", look.Color);
        _material.SetShaderParameter("twinkle", look.Twinkle);
        // The shader places every speck by its number; the transforms stay unused.
        Multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = new QuadMesh { Size = Vector2.One, Material = _material },
            InstanceCount = look.Count,
        };
        CustomAabb = new Aabb(Vector3.One * -5000, Vector3.One * 10000); // always in view
        CastShadow = ShadowCastingSetting.Off;
        ProcessPriority = 100; // after the camera has moved
    }

    public void SetIndoors(WallCut building)
    {
        var b = _look.StaysOutdoors ? building : WallCut.None;
        _material.SetShaderParameter("indoors", new Vector4(b.MinX, b.MinZ, b.MaxX, b.MaxZ));
        _material.SetShaderParameter("indoors_y", b == WallCut.None ? 0f : (float)b.Y);
    }

    public override void _Process(double delta)
    {
        if (GetViewport().GetCamera3D() is not IsoCamera camera) return;

        float zoom = camera.Size / ReferenceZoom;
        var box = BoxShape * camera.Size;
        // At the reference zoom specks move at their real speed. Close up that would be a blur and
        // from afar a standstill, so the speed on screen changes less than the zoom does.
        var moved = _look.Velocity * Mathf.Pow(zoom, 0.7f) * (float)delta - (camera.Focus - (_lastFocus ?? camera.Focus));
        _lastFocus = camera.Focus;
        _offset = (_offset + moved / box).PosMod(1f);

        _material.SetShaderParameter("focus", camera.Focus);
        _material.SetShaderParameter("box", box);
        _material.SetShaderParameter("offset", _offset);
        _material.SetShaderParameter("size", _look.Size * zoom);
        _material.SetShaderParameter("sway", _look.Sway * zoom);
    }
}
