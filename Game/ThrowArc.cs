using Godot;
using Sim;

/// <summary>
/// Shows where a throw would go while the player aims: a row of dots along the way that <see cref="FlightSim.PlanThrow(Agent, Entity, Int3)"/>
/// has worked out, and a ring where the thing comes to lie. Beyond the first thing it meets the dots are faint. <see cref="Show"/> once per frame or whenever the
/// plan changes, <see cref="Clear"/> when the aiming ends. Knows no game.
/// </summary>
public sealed partial class ThrowArc : Node3D
{
    private const float Step = 0.24f, Radius = 0.058f, Rim = 0.026f;

    private readonly StandardMaterial3D _paint = new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha, DisableFog = true, NoDepthTest = true, RenderPriority = 30,
    };
    /// <summary>A dark rim around each dot: on a floor of their own brightness one would not see them otherwise.</summary>
    private readonly StandardMaterial3D _rim = new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.10f, 0.06f, 0.03f, 0.75f), Grow = true, GrowAmount = Rim,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha, DisableFog = true, NoDepthTest = true, RenderPriority = 29,
    };
    private readonly MultiMesh _dots = new() { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true };
    private GroundMarker _ring = null!;
    private ThrowPlan? _shown;

    /// <summary>For a throw that gets there, and for one that meets something else before.</summary>
    public Color Good { get; set; } = new(1.0f, 0.88f, 0.40f);
    public Color Bad { get; set; } = new(1.0f, 0.42f, 0.32f);

    public static ThrowArc Create()
    {
        var arc = new ThrowArc { Name = "ThrowArc", Visible = false };
        arc._dots.Mesh = SoftMesh.Ball(arc._paint, Radius, Radius, Radius, 8);
        arc.AddChild(new MultiMeshInstance3D { Multimesh = arc._dots, MaterialOverride = arc._rim, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        arc.AddChild(new MultiMeshInstance3D { Multimesh = arc._dots, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        arc._ring = GroundMarker.Create(arc.Good, new Vector2(0.62f, 0.62f), corner: 0.31f, fill: 0.30f, reach: 0.35f);
        arc.AddChild(arc._ring);
        IsoCamera.IgnoreHeight(arc);
        return arc;
    }

    public void Clear()
    {
        Visible = false;
        _shown = null;
    }

    public void Show(ThrowPlan? plan)
    {
        if (plan == null) { Clear(); return; }
        Visible = true;
        if (ReferenceEquals(plan, _shown)) return;
        _shown = plan;

        var path = plan.Path;
        var color = path.Reaches ? Good : Bad;
        var points = path.Points;
        int count = 0;
        float gone = 0, length = 0;
        for (int i = 1; i < points.Count; i++) length += (V(points[i]) - V(points[i - 1])).Length();
        _dots.InstanceCount = (int)(length / Step) + 2;
        for (int i = 1; i < points.Count && count < _dots.InstanceCount; i++)
        {
            Vector3 a = V(points[i - 1]), b = V(points[i]);
            float far = (b - a).Length();
            while (gone < far && count < _dots.InstanceCount)
            {
                // The first ones would sit in the hand of the thrower.
                float size = count < 2 ? 0.01f : i > path.FirstHit ? 0.7f : 1;
                _dots.SetInstanceTransform(count, new Transform3D(Basis.FromScale(Vector3.One * size), a.Lerp(b, gone / far)));
                _dots.SetInstanceColor(count++, color with { A = i > path.FirstHit ? 0.45f : 0.95f });
                gone += Step;
            }
            gone -= far;
        }
        _dots.VisibleInstanceCount = count;
        var end = V(points[^1]);
        _ring.Position = end;
        _ring.Color = color;
    }

    private static Vector3 V(Vec3d v) => new((float)v.X, (float)v.Y, (float)v.Z);
}
