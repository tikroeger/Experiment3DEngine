using System;
using System.Collections.Generic;
using System.Linq;
using Brigade;
using Godot;
using Sim;

/// <summary>
/// Makes the fire the brightest thing in the picture, and shows where it and its smoke are without looking into every room: windows glow
/// or go black, light falls from them into the street, a glow lies over the smoke of a burning room, and smoke pours out of
/// whatever stands open. People in smoke get an outline.
/// </summary>
public sealed partial class BrigadeGlow : Node3D
{
    /// <summary>Over the fog of war (<see cref="FogView.Priority"/>): that it burns in there is seen from the street.</summary>
    private const int FlamePriority = FogView.Priority + 1, HaloPriority = FogView.Priority + 2, OutlinePriority = FogView.Priority + 3;
    private const int MostWindowLights = 4;
    private static readonly Color FireLight = new(1f, 0.50f, 0.16f);

    // Lower down it burns, above hangs the smoke: the line between them sinks as the room fills.
    private const string PaneCode = """
        shader_type spatial;
        render_mode unshaded, cull_disabled, shadows_disabled, fog_disabled;
        uniform float fire; uniform float smoke; uniform float lamp; uniform float seed; uniform float open;
        void fragment() {
            float t = TIME * 1.3 + seed;
            float beat = 0.80 + 0.13 * sin(t * 7.3) + 0.08 * sin(t * 12.7 + 1.0) + 0.06 * sin(t * 23.1);
            float high = 1.0 - UV.y;
            float line = mix(1.25, 0.35, smoothstep(0.1, 0.8, smoke)) + 0.05 * sin(UV.x * 6.0 + t);
            float veil = smoothstep(line - 0.25, line + 0.15, high);
            vec3 night = vec3(0.012, 0.016, 0.028);
            vec3 flames = mix(vec3(1.0, 0.55, 0.13), vec3(1.0, 0.20, 0.03), clamp(high * 0.9, 0.0, 1.0)) * 4.2 * beat;
            vec3 seen = mix(night, vec3(0.75, 0.48, 0.20), lamp) ;
            seen = mix(seen, flames, smoothstep(0.0, 0.45, fire));
            // Smoke before a fire is a dull red, before none it is black.
            seen = mix(seen, mix(vec3(0.030, 0.027, 0.026), vec3(0.62, 0.12, 0.02) * beat, smoothstep(0.0, 0.5, fire)), veil * smoothstep(0.08, 0.35, smoke));
            ALBEDO = seen;
            ALPHA = mix(0.97, 0.80, open);
        }
        """;

    private const string HaloCode = """
        shader_type spatial;
        render_mode unshaded, blend_add, depth_draw_never, depth_test_disabled, shadows_disabled, fog_disabled, skip_vertex_transform;
        uniform vec3 colour : source_color;
        uniform float strength;
        varying vec2 disc;
        void vertex() {
            disc = VERTEX.xy * 2.0;
            VERTEX = (VIEW_MATRIX * vec4(MODEL_MATRIX[3].xyz, 1.0)).xyz + vec3(VERTEX.xy * 2.0 * length(MODEL_MATRIX[0].xyz), 0.0);
        }
        void fragment() {
            float r = min(length(disc), 1.0);
            ALBEDO = colour;
            ALPHA = strength * (1.0 - r) * (1.0 - r) * (1.0 + r);
        }
        """;

    private const string OutlineCode = """
        shader_type spatial;
        render_mode unshaded, depth_draw_never, shadows_disabled, fog_disabled;
        uniform vec3 colour : source_color;
        uniform float strength;
        void fragment() {
            float rim = 1.0 - clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0);
            ALBEDO = colour;
            ALPHA = strength * (0.30 + 0.70 * smoothstep(0.25, 0.75, rim));
        }
        """;

    private static readonly StringName PFire = "fire", PSmoke = "smoke", PLamp = "lamp", POpen = "open", PStrength = "strength";
    private static Shader? _paneShader, _haloShader, _outlineShader;

    private sealed class Pane
    {
        public required Entity Window;
        public required BrigadeRooms.Room Room;
        public required MeshInstance3D Node;
        public required ShaderMaterial Paint;
        /// <summary>From the window away from the house.</summary>
        public required Vector3 Out;
        public Vector3 Middle => Node.Position;
        public double Puff;
    }

    private sealed record Halo(MeshInstance3D Node, ShaderMaterial Paint);

    private BrigadeGame _game = null!;
    private WorldView _view = null!;
    private BrigadeRooms _rooms = null!;
    private readonly List<Pane> _panes = new();
    private readonly Dictionary<BrigadeRooms.Room, Halo> _halos = new();
    private readonly List<OmniLight3D> _lights = new();
    private readonly List<(Entity Opening, Int3 Inside, Vector3 At, Vector3 Out)> _ways = new();
    private readonly double[] _wayPuffs = new double[8];
    private SoftPuffs _smoke = null!;
    private double _time;
    private int _seen = -1;

    public bool Paused { get; set; }
    /// <summary>The house is looked at from outside.</summary>
    public bool Closed { get; set; }
    /// <summary>The storey that is shown if not.</summary>
    public int Storey { get; set; }
    public int PuffCount => _smoke.Count;

    public static BrigadeGlow Create(BrigadeGame game, WorldView view, BrigadeRooms rooms, FireView fire)
    {
        var glow = new BrigadeGlow { Name = "Glow", _game = game, _view = view, _rooms = rooms };
        glow._smoke = SoftPuffs.Create(420);
        glow.AddChild(glow._smoke);
        foreach (var e in game.World.Entities.All)
        {
            var face = new FaceRef(e.Cell, e.Axis);
            if (game.IsWindow(e)) glow.AddPane(e, face);
            else if (e.Def.Name == BrigadeDefs.FrontDoor || e.Def.Name == BrigadeDefs.Skylight)
            {
                bool roof = e.Axis == Axis.Y;
                bool low = rooms.At(face.Cell) != null;
                var inside = low ? face.Cell : face.Opposite;
                var at = roof ? new Vector3(e.Cell.X + 0.5f, e.Cell.Y + 0.2f, e.Cell.Z + 0.5f) : new Vector3(e.Cell.X + 0.5f, e.Cell.Y + 1.7f, e.Cell.Z);
                glow._ways.Add((e, roof ? inside : inside + Int3.Up, at, roof ? Vector3.Zero : new Vector3(0, 0, inside.Z >= e.Cell.Z ? -1 : 1)));
            }
        }
        for (int i = 0; i < MostWindowLights; i++)
        {
            var light = new OmniLight3D { LightColor = FireLight, OmniRange = 7, OmniAttenuation = 1.2f, LightSpecular = 0.1f, Visible = false };
            glow.AddChild(light);
            glow._lights.Add(light);
        }
        // The flames of the engine's view are drawn with the scene, and black smoke would lie over them.
        if (fire.GetNodeOrNull<MultiMeshInstance3D>("Flames")?.Multimesh?.Mesh?.SurfaceGetMaterial(0) is { } flames) flames.RenderPriority = FlamePriority;
        return glow;
    }

    private void AddPane(Entity e, FaceRef face)
    {
        if ((_rooms.At(face.Cell) ?? _rooms.At(face.Opposite)) is not { } room) return;
        bool x = e.Axis == Axis.X, inLow = _rooms.At(face.Cell) == room;
        var paint = new ShaderMaterial { Shader = _paneShader ??= new Shader { Code = PaneCode } };
        paint.SetShaderParameter("seed", e.Id * 1.7f);
        var away = (x ? Vector3.Right : Vector3.Back) * (inLow ? -1 : 1);
        float high = e.Def.Size.Y;
        var node = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(0.82f, high - 0.16f) }, MaterialOverride = paint, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = new Vector3(e.Cell.X + (x ? 0 : 0.5f), e.Cell.Y + high / 2 + 0.03f, e.Cell.Z + (x ? 0.5f : 0)) + away * 0.043f,
            Rotation = new Vector3(0, x ? Mathf.Pi / 2 : 0, 0),
        };
        AddChild(node);
        _panes.Add(new Pane { Window = e, Room = room, Node = node, Paint = paint, Out = away });
    }

    public override void _Process(double delta)
    {
        _time += delta;
        if (_seen != _rooms.Version)
        {
            _seen = _rooms.Version;
            LookAtWindows();
            LookAtHalos();
        }
        float t = (float)_time;
        float beat = 1 + 0.13f * Mathf.Sin(t * 7.3f) + 0.07f * Mathf.Sin(t * 12.7f + 1) + 0.05f * Mathf.Sin(t * 23.1f + 2);
        int n = 0;
        foreach (var pane in _panes.Where(p => p.Node.Visible && p.Room.Fire > 0.05f).OrderByDescending(p => p.Room.Fire * (p.Out.Z > 0 ? 1.5f : 1)).Take(MostWindowLights))
        {
            var light = _lights[n++];
            light.Position = pane.Middle + pane.Out * 0.9f;
            light.LightEnergy = (0.8f + 3.2f * pane.Room.Fire) * (1 - 0.5f * pane.Room.Smoke) * beat;
            light.Visible = true;
        }
        for (; n < _lights.Count; n++) _lights[n].Visible = false;
        foreach (var (room, halo) in _halos)
            if (halo.Node.Visible) halo.Paint.SetShaderParameter(PStrength, (0.10f + 0.42f * Math.Max(room.Fire, room.Embers * 0.35f)) * beat);
        if (!Paused) Pour(delta);
    }

    private void LookAtWindows()
    {
        foreach (var pane in _panes)
        {
            bool gone = !pane.Window.Alive;
            pane.Node.Visible = !gone && !_view.Cut.IsHidden(pane.Window.Cell) && !_view.Cut.IsWallOpen(pane.Window.Cell, pane.Window.Axis);
            if (!pane.Node.Visible) continue;
            var room = pane.Room;
            pane.Paint.SetShaderParameter(PFire, Math.Max(room.Fire, room.Embers * 0.25f));
            pane.Paint.SetShaderParameter(PSmoke, room.Smoke);
            pane.Paint.SetShaderParameter(PLamp, room.Lamp ? 1f : 0f);
            pane.Paint.SetShaderParameter(POpen, pane.Window.IsOpen ? 1f : 0f);
        }
    }

    /// <summary>One glow for each burning room of the storey on show; from outside the windows are enough.</summary>
    private void LookAtHalos()
    {
        foreach (var room in _rooms.All)
        {
            bool shows = !Closed && room.Storey == Storey && room.Fire + room.Embers > 0;
            if (!_halos.TryGetValue(room, out var halo))
            {
                if (!shows) continue;
                var paint = new ShaderMaterial { Shader = _haloShader ??= new Shader { Code = HaloCode }, RenderPriority = HaloPriority };
                paint.SetShaderParameter("colour", FireLight);
                halo = _halos[room] = new(new MeshInstance3D { Mesh = new QuadMesh { Size = Vector2.One }, MaterialOverride = paint, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Scale = Vector3.One * 4.2f }, paint);
                AddChild(halo.Node);
            }
            halo.Node.Visible = shows;
            halo.Node.Position = room.Heart;
        }
    }

    /// <summary>Smoke from everything that stands open, as much as hangs behind it.</summary>
    private void Pour(double delta)
    {
        foreach (var pane in _panes)
        {
            // A little comes through the joints of a shut one.
            float much = pane.Room.Smoke * (pane.Window.IsOpen ? 1 : 0.16f);
            if (much < 0.05f || _view.Cut.IsHidden(pane.Window.Cell) || (pane.Puff -= delta * (0.4f + 3.2f * much)) > 0) continue;
            pane.Puff = 0.5;
            Puff(pane.Middle + new Vector3(0, 0.25f, 0) + pane.Out * 0.25f, pane.Out, much, pane.Window.IsOpen ? pane.Room.Fire : 0);
        }
        for (int i = 0; i < _ways.Count && i < _wayPuffs.Length; i++)
        {
            var (opening, inside, at, away) = _ways[i];
            if (!opening.Alive || !opening.IsOpen || _view.Cut.IsHidden(opening.Cell)) continue;
            float much = _game.World.GetGas(inside, _game.World.Materials.Id("smoke")) / 255f;
            if (much < 0.05f || (_wayPuffs[i] -= delta * (0.5f + 4f * much)) > 0) continue;
            _wayPuffs[i] = 0.4;
            Puff(at, away, much, 0);
        }
    }

    private void Puff(Vector3 at, Vector3 away, float much, float fire)
    {
        // Lit from below where it burns, otherwise grey against the night.
        var grey = new Color(0.62f, 0.59f, 0.58f).Lerp(new Color(1f, 0.52f, 0.24f), 0.6f * fire);
        float size = 0.55f + 0.75f * much, seconds = 2.2f + 1.6f * much;
        _smoke.Add(at, grey with { A = Math.Min(0.92f, 0.45f + 0.8f * much) }, size, 1.4f + 1.6f * much, seconds);
        _smoke.Add(at + away * 0.55f + new Vector3(0, 0.7f, 0), grey.Darkened(0.15f) with { A = Math.Min(0.8f, 0.35f + 0.7f * much) }, size * 1.35f, 1.8f + 1.8f * much, seconds * 1.15f, 0.35f);
    }

    // ---- people in smoke ----

    /// <summary>Gives a figure an outline that shows through smoke. <see cref="Show"/> says how strongly.</summary>
    public static ShaderMaterial Outline(Node figure, Color color)
    {
        var paint = new ShaderMaterial { Shader = _outlineShader ??= new Shader { Code = OutlineCode }, RenderPriority = OutlinePriority };
        paint.SetShaderParameter("colour", color);
        paint.SetShaderParameter(PStrength, 0f);
        foreach (var part in figure.FindChildren("*", "GeometryInstance3D", owned: false).OfType<GeometryInstance3D>()) part.MaterialOverlay = paint;
        return paint;
    }

    public static void Show(ShaderMaterial outline, float strength) => outline.SetShaderParameter(PStrength, strength);
}
