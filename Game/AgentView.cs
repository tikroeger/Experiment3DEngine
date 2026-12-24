using Godot;
using Sim;

/// <summary>Placeholder body for one agent: a capsule with a nose and a selection ring.</summary>
public partial class AgentView : Node3D
{
    public const float Height = 1.7f;
    public const float Radius = 0.28f;

    private MeshInstance3D _ring = null!;

    public Agent Agent { get; private set; } = null!;

    public bool Selected
    {
        get => _ring.Visible;
        set => _ring.Visible = value;
    }

    public static AgentView Create(Agent agent, Color color)
    {
        var view = new AgentView { Agent = agent, Name = agent.Name };

        var bodyMaterial = new StandardMaterial3D { AlbedoColor = color, Roughness = 0.7f };
        view.AddChild(new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = Radius, Height = Height, Material = bodyMaterial },
            Position = new Vector3(0, Height / 2, 0),
        });
        view.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.16f, 0.16f, 0.22f), Material = bodyMaterial },
            Position = new Vector3(0, Height * 0.8f, Radius),
        });

        var ringMaterial = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new Color(1f, 0.92f, 0.35f),
        };
        view._ring = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.40f, OuterRadius = 0.47f, Rings = 32, RingSegments = 6, Material = ringMaterial },
            Position = new Vector3(0, 0.04f, 0),
            Scale = new Vector3(1, 0.2f, 1),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        view.AddChild(view._ring);

        view.Position = SimPosition(agent);
        return view;
    }

    private static Vector3 SimPosition(Agent a) => new((float)a.X, (float)a.Y, (float)a.Z);

    public override void _Process(double delta)
    {
        // The sim moves in fixed ticks; ease towards it so motion is smooth at any frame rate.
        float k = 1f - Mathf.Exp(-30f * (float)delta);
        Position = Position.Lerp(SimPosition(Agent), k);
        Rotation = new Vector3(0, Mathf.LerpAngle(Rotation.Y, (float)Agent.Facing, 1f - Mathf.Exp(-12f * (float)delta)), 0);
    }
}
