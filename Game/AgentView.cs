using System;
using Godot;
using Sim;

/// <summary>One agent on screen: its figure, which moves as the agent does, and a selection ring.</summary>
public partial class AgentView : Node3D
{
    public const float Height = 1.7f;
    public const float Radius = 0.28f;
    /// <summary>Metres per second above which movement is taken for a teleport.</summary>
    private const float MaxSpeed = 15f;

    private CharacterModel _figure = null!;
    private MeshInstance3D _ring = null!;
    private World? _world;

    public Agent Agent { get; private set; } = null!;

    /// <summary>
    /// The lift, platform or vehicle an agent is on, see <see cref="MoverView.Under"/>. The figure goes with it exactly and
    /// only its own steps are eased, so that the feet stay on the deck. Null if the game has none.
    /// </summary>
    public Func<Agent, Mover?>? Carrier { get; set; }
    private Mover? _carrier;
    private Vector3 _carrierAt;

    public bool Selected
    {
        get => _ring.Visible;
        set => _ring.Visible = value;
    }

    /// <summary>The colour in which their shape shows through whatever stands before them, so that they are found in a house of several floors. Null for not at all.</summary>
    public Color? Found
    {
        get => _found;
        set
        {
            if (_found == value) return;
            _found = value;
            ShaderMaterial? shape = null;
            if (value is { } tone)
            {
                shape = new ShaderMaterial { Shader = GD.Load<Shader>("res://found.gdshader") };
                shape.SetShaderParameter("tone", tone);
            }
            Cover(_figure);
            _ring.MaterialOverlay = shape;

            void Cover(Node node)
            {
                if (node is MeshInstance3D mesh) mesh.MaterialOverlay = shape;
                foreach (var child in node.GetChildren()) Cover(child);
            }
        }
    }
    private Color? _found;

    /// <summary>What the figure carries; may be changed at any time.</summary>
    public HeldTool? Tool
    {
        get => _figure.Tool;
        set => _figure.Tool = value;
    }

    /// <summary>The hand that holds what the agent carries, for <see cref="EntityView.Init"/>.</summary>
    public Node3D Hand => _figure.FreeHand;

    /// <param name="color">Colour of the coat if no outfit is given.</param>
    /// <param name="world">Given a world, the feet follow the treads of its staircases and the shovel shows what is being dug.</param>
    public static AgentView Create(Agent agent, Color color, World? world = null, Outfit? outfit = null)
    {
        var view = new AgentView { Agent = agent, Name = agent.Name, _world = world };
        view._figure = CharacterModel.Create(outfit ?? Outfits.Plain(color), agent.Id);
        view.AddChild(view._figure);
        IsoCamera.IgnoreHeight(view);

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

        view.Position = view.SimPosition();
        return view;
    }

    private Vector3 SimPosition()
    {
        float? stairs = _world == null ? null : ChunkMesher.StairSurface(_world, Agent.X, Agent.Y, Agent.Z)
            ?? (_world.Entities.Count > 0 && !OnRungs ? ClimbModels.Surface(_world, Agent.X, Agent.Y, Agent.Z) : null);
        return new((float)Agent.X, stairs ?? (float)Agent.Y, (float)Agent.Z);
    }

    /// <summary>Where the hand goes while the agent works on an entity, in the space of the figure.</summary>
    private Vector3? ReachPoint()
    {
        if (!Agent.Working || Agent.InteractTarget is not { } target || _world == null) return null;
        var e = _world.Entities.Outermost(target);
        float height, reach = 0.46f;
        switch (e.Placement)
        {
            // The agent faces the middle of it. Handles, locks and buttons are at hand height if the thing reaches up there.
            case EntityPlacement.Cells when e.Def.WorkPlaces.Count > 0: // before the place itself, wherever on the thing that is
                height = 1.05f;
                break;
            case EntityPlacement.Cells:
                height = e.Cell.Y - Position.Y + (e.Def.Carriable && !e.Def.BlocksMovement ? 0.12f : Mathf.Min(e.Def.Size.Y * 0.55f, 1.05f));
                break;
            case EntityPlacement.Face when e.Axis == Axis.Y:
                height = e.Cell.Y - Position.Y + (e.Side == FaceSide.Negative ? -0.2f : 0.2f);
                break;
            case EntityPlacement.Face:
                float low = e.Cell.Y - Position.Y;
                height = Mathf.Clamp(1.02f, low + 0.3f, low + e.Def.Size.Y - 0.3f);
                break;
            default: // in the agent's own hands
                height = 1.0f;
                reach = 0.30f;
                break;
        }
        return new Vector3(0.05f, Mathf.Clamp(height, 0.08f, 1.65f), reach) / _figure.Scale.X;
    }

    /// <summary>Has stopped where only the ladder holds them.</summary>
    private bool HangsOnLadder()
    {
        if (_world!.Entities.Count == 0 || !Nav.IsPerch(_world, Agent.Cell)) return false;
        foreach (var e in _world.Entities.At(Agent.Cell + Int3.Down)) if (e.Def.Climb is { Slopes: false }) return true;
        return ClimbModels.Surface(_world, Agent.X, Agent.Y, Agent.Z) == null;
    }

    /// <summary>Going straight up or down a ladder, not over steep stairs or over its edge.</summary>
    private bool OnRungs => Agent.InClimb is { } climb && climb.From.X == climb.To.X && climb.From.Z == climb.To.Z;

    /// <summary>
    /// Height of the ground above the figure's own at one of its feet. The body glides along the slope of a
    /// staircase, which touches the back of each tread; the feet stand on the treads themselves.
    /// </summary>
    private float? TreadUnder(Vector3 foot)
    {
        var at = Position + Basis * foot;
        float rise = 0.5f / ChunkMesher.Treads;
        if (ChunkMesher.StairSurface(_world!, at.X, Agent.Y, at.Z) is not { } slope)
        {
            if (_world!.Entities.Count == 0 || ClimbModels.Surface(_world, at.X, Agent.Y, at.Z) is not { } steep) return null;
            (slope, rise) = (steep, 0.25f);
        }
        return Mathf.Ceil(slope / rise - 0.01f) * rise - Position.Y;
    }

    public override void _Process(double delta)
    {
        // The sim moves in fixed ticks; ease towards it so motion is smooth at any frame rate.
        float dt = (float)delta;
        var carrier = Carrier?.Invoke(Agent);
        var carrierAt = carrier == null ? default : new Vector3((float)carrier.X, (float)carrier.Y, (float)carrier.Z);
        if (carrier != null && carrier == _carrier) Position += carrierAt - _carrierAt;
        (_carrier, _carrierAt) = (carrier, carrierAt);
        var before = Position;
        Position = Position.Lerp(SimPosition(), 1f - Mathf.Exp(-30f * dt));
        Rotation = new Vector3(0, Mathf.LerpAngle(Rotation.Y, (float)Agent.Facing, 1f - Mathf.Exp(-12f * dt)), 0);

        _figure.ScoopSeconds = (float)Agent.ShovelSeconds;
        _figure.Work(Agent.Shovelling ? Agent.ShovelTarget : null);
        if (_world != null && Agent.ShovelTarget is { } target && _world.GetFill(target) is { Amt: > 0 } fill)
        {
            var material = _world.Materials[fill.Mat];
            _figure.LoadColor = new Color(material.R, material.G, material.B);
        }

        _figure.ReachTo = ReachPoint();
        _figure.Climbing = OnRungs || _world != null && Agent.InClimb == null && HangsOnLadder();
        _figure.Crawling = _world != null && Agent.Crawl != null && Agent.Body == null && Nav.IsCrawlway(_world, Agent.Cell);

        // The steps follow the movement on screen, but not a jump to somewhere else.
        float moved = new Vector2(Position.X - before.X, Position.Z - before.Z).Length();
        _figure.Advance(dt, moved < MaxSpeed * dt ? moved : 0, _world == null ? null : TreadUnder, Position.Y - before.Y);
    }
}
