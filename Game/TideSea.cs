using System;
using System.Collections.Generic;
using Godot;
using Sim;
using Tide;

/// <summary>
/// The face of the water, only for the eye: ripples, a line of foam where it meets walls and floor, and a gleam that is seen
/// even in the dark, so that one can tell at a glance how far the sea has come. It lies on the water the world already
/// draws. Beyond the edge of the world, which is a small square of the sea, four sheets carry it on.
/// </summary>
public partial class TideSea : Node3D
{
    private const float Far = 90, West = 0, East = 42, North = -6, South = 35;
    /// <summary>Thinner films than this, in 1/255 m, are left to the world's own drawing.</summary>
    private const int Thin = 10;

    private const string Code = """
        shader_type spatial;
        render_mode blend_mix, depth_draw_never, cull_disabled, shadows_disabled;
        // How much of the light is left: the sea beyond the world has no fog over it and would shine beside the rest.
        uniform float left = 1.0;
        varying vec3 place;
        void vertex() { place = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }
        float ripple(vec2 p, float t) {
            float a = sin(p.x * 2.1 + t * 0.9 + 1.7 * sin(p.y * 0.9 + t * 0.35));
            float b = sin(p.y * 2.7 - t * 0.7 + 1.5 * sin(p.x * 1.1 - t * 0.28));
            return a * b;
        }
        void fragment() {
            vec2 p = place.xz;
            float r = ripple(p, TIME);
            float line = smoothstep(0.86, 0.98, 1.0 - abs(r)) * 0.55 + smoothstep(0.55, 0.95, r) * 0.45;
            // Which of the four sides end at a wall or a dry floor stands in the colour.
            float d = 1.0;
            d = min(d, COLOR.r > 0.5 ? UV.x : 1.0);
            d = min(d, COLOR.g > 0.5 ? 1.0 - UV.x : 1.0);
            d = min(d, COLOR.b > 0.5 ? UV.y : 1.0);
            d = min(d, COLOR.a > 0.5 ? 1.0 - UV.y : 1.0);
            float foam = 1.0 - smoothstep(0.05, 0.13 + 0.05 * sin(p.x * 5.0 + p.y * 4.0 + TIME * 1.6), d);
            ALBEDO = mix(vec3(0.05, 0.30, 0.38), vec3(0.75, 0.95, 0.96), clamp(foam * 0.8 + line * 0.25, 0.0, 1.0)) * left;
            EMISSION = vec3(0.010, 0.075, 0.095) + vec3(0.10, 0.30, 0.33) * (line * 0.30 + foam * 0.65);
            EMISSION *= left;
            NORMAL = normalize(NORMAL + (VIEW_MATRIX * vec4(cos(p.x * 2.1 + TIME), 0.0, cos(p.y * 2.7 - TIME), 0.0)).xyz * 0.10);
            ROUGHNESS = 0.12;
            SPECULAR = 0.6;
            ALPHA = 0.55 + 0.35 * foam;
        }
        """;

    public required TideGame Game { get; init; }
    public required WorldView View { get; init; }

    private readonly ArrayMesh _mesh = new();
    private ShaderMaterial _paint = null!;
    private Node3D _far = null!;
    private double _wait;
    private readonly List<Vector3> _points = new(), _normals = new();
    private readonly List<Vector2> _within = new();
    private readonly List<Color> _shores = new();

    public override void _Ready()
    {
        Game.World.Changed += OnChanged;
        Game.World.Entities.BlockingChanged += OnDoor;
        // Below everything the fog and the marks on the floor lay over it.
        _paint = new ShaderMaterial { Shader = new Shader { Code = Code }, RenderPriority = 1 };
        AddChild(new MeshInstance3D { Mesh = _mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        var dim = (ShaderMaterial)_paint.Duplicate();
        dim.SetShaderParameter("left", 0.16f);
        _far = new Node3D();
        AddChild(_far);
        IsoCamera.IgnoreHeight(this);
        var deep = new StandardMaterial3D { AlbedoColor = new Color(0.006f, 0.02f, 0.03f), Roughness = 0.4f };
        Sheet(West - Far, North - Far, East + Far, North);
        Sheet(West - Far, South, East + Far, South + Far);
        Sheet(West - Far, North, West, South);
        Sheet(East, North, East + Far, South);

        void Sheet(float x0, float z0, float x1, float z1)
        {
            foreach (var (material, up) in new (Material, float)[] { (deep, -0.02f), (dim, 0.015f) })
                _far.AddChild(new MeshInstance3D
                {
                    Mesh = new PlaneMesh { Size = new Vector2(x1 - x0, z1 - z0), Material = material },
                    Position = new Vector3((x0 + x1) / 2, up, (z0 + z1) / 2), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
        }
    }

    public override void _Process(double delta)
    {
        _far.Position = new Vector3(0, (float)Game.SeaLevel, 0);
        if ((_wait -= delta) > 0 || !_stale && View.Cut == _cut) return;
        (_wait, _stale, _cut) = (0.15, false, View.Cut);
        Rebuild();
    }

    /// <summary>Has any water, wall or door changed since the face was last made?</summary>
    private bool _stale = true;
    private Cutaway _cut;

    private void OnChanged(Int3 _) => _stale = true;
    private void OnDoor(Int3 _) => _stale = true;

    public override void _ExitTree()
    {
        Game.World.Changed -= OnChanged;
        Game.World.Entities.BlockingChanged -= OnDoor;
    }

    private bool Wet(Int3 c) => Game.World.GetFill(c).Amt >= Thin && !View.IsHidden(c);

    /// <summary>The top of the water in a cell; in half a cell it stands on the slab.</summary>
    private float Top(Int3 c)
    {
        float amount = Game.World.GetFill(c).Amt / 255f, floor = (float)Nav.FeetHeight(Game.World, c) - c.Y;
        float top = (floor is > 0.4f and < 0.6f ? 0.5f + amount * 0.5f : amount) + 0.02f;
        // Under a ceiling it must not come out of the floor above.
        return c.Y + (top > 0.99f && Game.World.HasFloorIn(c + Int3.Up) ? 0.99f : top);
    }

    private void Rebuild()
    {
        var world = Game.World;
        _points.Clear();
        _normals.Clear();
        _within.Clear();
        _shores.Clear();
        int top = Math.Min((int)Math.Floor(Game.SeaLevel) + 1, 12);
        for (int z = (int)North; z < (int)South; z++)
        for (int x = (int)West; x < (int)East; x++)
        for (int y = top; y >= -2; y--)
        {
            var c = new Int3(x, y, z);
            if (!Wet(c)) continue;
            if (y < top && Wet(c + Int3.Up) && !world.HasFloorIn(c + Int3.Up)) continue;
            Square(c);
            // Out on the sea there is nothing more below; in the house there may be another floor.
            if (x is < 10 or > 31 || z is < 9 or > 24) break;
        }
        _mesh.ClearSurfaces();
        if (_points.Count == 0) return;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = _points.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = _normals.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = _within.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = _shores.ToArray();
        _mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        _mesh.SurfaceSetMaterial(0, _paint);
    }

    private void Square(Int3 c)
    {
        float y = Top(c);
        float Ends(int dx, int dz)
        {
            var n = new Int3(c.X + dx, c.Y, c.Z + dz);
            if (n.X < West || n.X >= East || n.Z < North || n.Z >= South) return 0;
            return !Wet(n) || Game.World.WallBetween(c, n) || Game.World.Entities.FaceBlocksMovement(FaceRef.Between(c, n)) ? 1 : 0;
        }
        var shore = new Color(Ends(-1, 0), Ends(1, 0), Ends(0, -1), Ends(0, 1));
        Vector2 a = new(0, 0), b = new(1, 0), d = new(0, 1), e = new(1, 1);
        foreach (var corner in new[] { a, b, e, a, e, d })
        {
            _points.Add(new Vector3(c.X + corner.X, y, c.Z + corner.Y));
            _normals.Add(Vector3.Up);
            _within.Add(corner);
            _shores.Add(shore);
        }
    }
}
