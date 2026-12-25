using System;
using System.Collections.Generic;
using Brigade;
using Godot;
using Sim;

/// <summary>
/// The walls are cut so low that a shut door and an open one look alike, and doors are what this game is about. So on the storey on show
/// every door gets a board that nothing hides, as on a plan: shut, it stands hip-high right across the opening, in the
/// colour of what a hand on it has told; open, it is a low leaf swung aside, with a light strip on the free threshold.
/// </summary>
public sealed partial class BrigadeDoors : Node3D
{
    /// <summary>Not felt yet, or so long ago that it means nothing.</summary>
    public static readonly Color Unknown = new(0.95f, 0.84f, 0.62f);
    public static readonly Color Cold = new(0.42f, 0.74f, 1f), Warm = new(1f, 0.66f, 0.16f), Hot = new(1f, 0.16f, 0.07f), Open = new(0.45f, 0.95f, 0.62f);
    /// <summary>How long a hand on a door is believed, in ticks.</summary>
    public const long FeltFor = 60 * 60;
    private const float High = 1.0f, Low = 0.42f;

    private const string Code = """
        shader_type spatial;
        render_mode unshaded, depth_draw_opaque, shadows_disabled, fog_disabled;
        uniform vec4 colour : source_color;
        uniform float beat;
        varying vec3 at;
        varying vec3 side;
        void vertex() { at = VERTEX; side = abs(NORMAL); }
        void fragment() {
            // The top edge is the brightest, so that it reads as a wall seen from above.
            float shade = side.y > 0.5 ? 1.15 : side.z > 0.5 ? 0.72 : 0.55;
            float pulse = 1.0 + beat * 0.9 * (0.5 + 0.5 * sin(TIME * 6.0));
            ALBEDO = colour.rgb * shade * pulse;
            ALPHA = colour.a;
        }
        """;

    private sealed class Board
    {
        public required Entity Door;
        public required Node3D Hinge;
        public required MeshInstance3D Leaf, Sill;
        public required ShaderMaterial Paint;
        public required float Turn, Way;
        public float Opened = -1;
    }

    private static Shader? _code;
    private static readonly StringName PColour = "colour", PBeat = "beat";
    private readonly List<Board> _boards = new();
    private BrigadeGame _game = null!;
    private WorldView _view = null!;

    public static BrigadeDoors Create(BrigadeGame game, WorldView view)
    {
        var doors = new BrigadeDoors { Name = "Doors", _game = game, _view = view };
        foreach (var e in game.World.Entities.All) if (game.IsDoor(e)) doors.Add(e);
        return doors;
    }

    /// <summary>What a hand on a door has told, "" if nothing that still counts.</summary>
    public static string FeltOn(BrigadeGame game, Entity door) =>
        game.Sim.Tick - door.Get(BrigadeKeys.FeltAt).AsNumber > FeltFor ? "" : door.Get(BrigadeKeys.Felt).AsText;

    private void Add(Entity e)
    {
        var hang = DoorHang.Of(e, _game.World);
        _code ??= new Shader { Code = Code };
        var paint = new ShaderMaterial { Shader = _code, RenderPriority = FogView.Priority + 4 };
        var sillPaint = new ShaderMaterial { Shader = _code, RenderPriority = FogView.Priority + 3 };
        sillPaint.SetShaderParameter(PColour, Open with { A = 0.55f });
        // In the frame of the opening: x along it, from -0.5 to 0.5.
        var frame = new Node3D
        {
            Position = new Vector3(e.Cell.X + (hang.AlongX ? 0.5f : 0), Nav.FeetHeight(_game.World, e.Cell), e.Cell.Z + (hang.AlongX ? 0 : 0.5f)),
            Rotation = new Vector3(0, hang.AlongX ? 0 : -Mathf.Pi / 2, 0), // x of the frame is z of the world then
        };
        float way = hang.HingeHigh ? -1 : 1;
        var hinge = new Node3D { Position = new Vector3(-way * 0.42f, 0, 0) };
        var leaf = new MeshInstance3D { Mesh = new BoxMesh { Size = Vector3.One }, MaterialOverride = paint, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        hinge.AddChild(leaf);
        frame.AddChild(hinge);
        var sill = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.80f, 0.03f, 0.30f) }, MaterialOverride = sillPaint, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Position = new Vector3(0, 0.03f, 0) };
        frame.AddChild(sill);
        AddChild(frame);
        // The z of the frame is that of the world for an opening along x, and minus x for one along z.
        float toHigh = hang.AlongX ? 1 : -1;
        float turn = -way * toHigh * (hang.SwingHigh ? 1 : -1) * Mathf.Pi / 2;
        _boards.Add(new Board { Door = e, Hinge = hinge, Leaf = leaf, Sill = sill, Paint = paint, Turn = turn, Way = way });
    }

    /// <summary>The door whose board or threshold a ray meets first, or null. What is left of a door between low walls is too small to point at.</summary>
    public Entity? Pick(Vector3 from, Vector3 along)
    {
        Entity? best = null;
        float nearest = float.PositiveInfinity;
        foreach (var b in _boards)
        {
            if (!((Node3D)b.Hinge.GetParent()).Visible) continue;
            var c = b.Door.Cell;
            bool x = b.Door.Axis != Axis.X;
            float half = b.Door.IsOpen ? 0.24f : 0.17f;
            var low = new Vector3(c.X - (x ? 0 : half), c.Y, c.Z - (x ? half : 0));
            if (Meets(low, low + new Vector3(x ? 1 : 2 * half, b.Door.IsOpen ? 0.25f : High, x ? 2 * half : 1)) is { } far && far < nearest) (best, nearest) = (b.Door, far);
        }
        return best;

        float? Meets(Vector3 low, Vector3 high)
        {
            float enter = 0, leave = float.PositiveInfinity;
            for (int i = 0; i < 3; i++)
            {
                float over = Mathf.Abs(along[i]) < 1e-6f ? 1e6f : 1 / along[i], a = (low[i] - from[i]) * over, z = (high[i] - from[i]) * over;
                enter = Mathf.Max(enter, Mathf.Min(a, z));
                leave = Mathf.Min(leave, Mathf.Max(a, z));
            }
            return enter <= leave ? enter : null;
        }
    }

    public override void _Process(double delta)
    {
        foreach (var b in _boards)
        {
            var e = b.Door;
            var frame = (Node3D)b.Hinge.GetParent();
            frame.Visible = e.Alive && _view.Cut != Cutaway.None && !_view.Cut.IsHidden(e.Cell) && _view.Cut.IsWallOpen(e.Cell, e.Axis) && e.Cell.Y == _view.Cut.WallY;
            if (!frame.Visible) continue;
            float goal = e.IsOpen ? 1 : 0;
            b.Opened = b.Opened < 0 ? goal : Mathf.MoveToward(b.Opened, goal, (float)delta * 4);
            bool broken = e.Get(BrigadeKeys.Broken).AsBool;
            float high = Mathf.Lerp(High, Low, b.Opened), length = broken ? 0.38f : 0.84f;
            b.Hinge.Rotation = new Vector3(0, b.Turn * b.Opened, 0);
            b.Leaf.Scale = new Vector3(length, high, Mathf.Lerp(0.17f, 0.09f, b.Opened));
            b.Leaf.Position = new Vector3(b.Way * length / 2, high / 2, 0);
            b.Sill.Visible = b.Opened > 0.5f;
            string felt = FeltOn(_game, e);
            bool burns = _game.Sim.Fire.IsBurning(e), hot = !e.IsOpen && felt == "hot" || burns;
            var tone = hot ? Hot : e.IsOpen ? Unknown.Darkened(0.35f) : felt == "warm" ? Warm : felt == "cold" ? Cold : Unknown;
            b.Paint.SetShaderParameter(PColour, tone with { A = e.IsOpen ? 0.85f : 0.97f });
            b.Paint.SetShaderParameter(PBeat, hot ? 1f : 0f);
        }
    }
}
