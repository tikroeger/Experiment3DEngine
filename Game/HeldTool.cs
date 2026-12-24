using System;
using Godot;

/// <summary>How a tool is carried while nothing is being done with it.</summary>
public enum ToolHold
{
    /// <summary>One hand in front of the chest, the tool resting on the shoulder.</summary>
    Shoulder,
    /// <summary>Held out at the side, hanging down from the hand.</summary>
    Hang,
    /// <summary>Raised beside the head.</summary>
    Raise,
    /// <summary>Both hands on a bar in front, for machines on wheels.</summary>
    Push,
}

/// <summary>What the character does with the tool while <see cref="Sim.Agent.Shovelling"/>.</summary>
public enum ToolWork
{
    /// <summary>No use for digging: a shovel is taken out for the job.</summary>
    None,
    Scoop,
    /// <summary>Keep pushing; the machine does the work.</summary>
    Push,
}

/// <param name="Color">Colour of the light.</param>
/// <param name="Along">Where it sits, measured from the grip along the tool.</param>
public sealed record ToolGlow(Color Color, float Energy, float Range, float Along);

/// <summary>
/// Something to carry. <paramref name="Build"/> makes its shape with the main grip at the origin and
/// the business end towards +Y; the hollow side of a blade faces -Z. To add a tool, add an entry to
/// <see cref="HeldTools"/>; only a new way of holding it needs new code in <see cref="CharacterModel"/>.
/// </summary>
public sealed record HeldTool(string Name, ToolHold Hold, Func<Node3D> Build)
{
    public ToolWork Work { get; init; }
    public ToolGlow? Glow { get; init; }
    /// <summary>For scooping tools: distance from the grip to the middle of the blade.</summary>
    public float Reach { get; init; } = 1f;
}

public static class HeldTools
{
    public static readonly HeldTool Shovel = new("shovel", ToolHold.Shoulder, BuildShovel) { Work = ToolWork.Scoop, Reach = 1.02f };

    public static readonly HeldTool Lantern = new("lantern", ToolHold.Hang, BuildLantern)
    {
        Glow = new(new Color(1f, 0.72f, 0.36f), 0.7f, 4.5f, 0.24f),
    };

    public static readonly HeldTool Torch = new("torch", ToolHold.Raise, BuildTorch)
    {
        Glow = new(new Color(1f, 0.58f, 0.24f), 0.8f, 5f, 0.52f),
    };

    /// <summary>Only the bar in the hands; the machine itself (snow blower, cart) stands in front of the character.</summary>
    public static readonly HeldTool PushBar = new("push bar", ToolHold.Push, BuildPushBar) { Work = ToolWork.Push };

    private static StandardMaterial3D Paint(float r, float g, float b, float roughness = 0.7f, float glow = 0) => new()
    {
        AlbedoColor = new Color(r, g, b), Roughness = roughness,
        EmissionEnabled = glow > 0, Emission = new Color(r, g, b), EmissionEnergyMultiplier = glow,
    };

    private static MeshInstance3D Add(Node3D root, Mesh mesh, Vector3 at = default, Vector3 degrees = default)
    {
        var part = new MeshInstance3D { Mesh = mesh, Position = at, RotationDegrees = degrees };
        root.AddChild(part);
        return part;
    }

    private static CylinderMesh Rod(float length, float radius, Material material) =>
        new() { TopRadius = radius, BottomRadius = radius, Height = length, RadialSegments = 8, Rings = 1, Material = material };

    private static Node3D BuildShovel()
    {
        var root = new Node3D();
        var wood = Paint(0.70f, 0.48f, 0.27f);
        var blade = Paint(0.22f, 0.46f, 0.74f, 0.45f);
        Add(root, Rod(0.94f, 0.018f, wood), new(0, 0.43f, 0));
        Add(root, Rod(0.17f, 0.022f, blade), new(0, -0.05f, 0), new(0, 0, 90));
        Add(root, SoftMesh.Loft(blade, new Ring[]
        {
            new(0.82f, 0.03f, 0.022f), new(0.87f, 0.15f, 0.018f, 0.012f), new(0.96f, 0.185f, 0.012f, 0.025f),
            new(1.10f, 0.185f, 0.010f, 0.005f), new(1.20f, 0.175f, 0.006f, -0.045f),
        }, 16, 4f));
        return root;
    }

    private static Node3D BuildLantern()
    {
        var root = new Node3D();
        var iron = Paint(0.20f, 0.18f, 0.17f, 0.5f);
        var glass = Paint(1f, 0.78f, 0.40f, 0.4f, 1.6f);
        Add(root, new TorusMesh { InnerRadius = 0.050f, OuterRadius = 0.064f, Rings = 14, RingSegments = 5, Material = iron }, new(0, 0.05f, 0), new(90, 0, 0));
        Add(root, SoftMesh.Loft(iron, new Ring[] { new(0.10f, 0.02f, 0.02f), new(0.15f, 0.09f, 0.09f), new(0.17f, 0.09f, 0.09f) }, 10, smoothing: 1));
        Add(root, SoftMesh.Loft(glass, new Ring[] { new(0.17f, 0.055f, 0.055f), new(0.24f, 0.072f, 0.072f), new(0.31f, 0.055f, 0.055f) }, 10));
        Add(root, SoftMesh.Loft(iron, new Ring[] { new(0.31f, 0.085f, 0.085f), new(0.35f, 0.085f, 0.085f) }, 10, smoothing: 1));
        for (int i = 0; i < 4; i++)
        {
            float angle = Mathf.Tau * (i + 0.5f) / 4;
            Add(root, Rod(0.16f, 0.007f, iron), new(0.075f * Mathf.Cos(angle), 0.24f, 0.075f * Mathf.Sin(angle)));
        }
        return root;
    }

    private static Node3D BuildTorch()
    {
        var root = new Node3D();
        Add(root, SoftMesh.Loft(Paint(0.45f, 0.29f, 0.17f), new Ring[] { new(-0.14f, 0.018f, 0.018f), new(0.30f, 0.028f, 0.028f) }, 8, smoothing: 1));
        Add(root, SoftMesh.Loft(Paint(0.24f, 0.18f, 0.14f), new Ring[] { new(0.27f, 0.034f, 0.034f), new(0.33f, 0.050f, 0.050f), new(0.39f, 0.040f, 0.040f) }, 8));
        Add(root, SoftMesh.Loft(Paint(1f, 0.46f, 0.10f, 1, 1.8f), new Ring[]
        {
            new(0.36f, 0.030f, 0.030f), new(0.44f, 0.062f, 0.062f), new(0.53f, 0.036f, 0.036f), new(0.62f, 0.004f, 0.004f),
        }, 8));
        Add(root, SoftMesh.Loft(Paint(1f, 0.85f, 0.40f, 1, 2.2f), new Ring[]
        {
            new(0.37f, 0.02f, 0.02f), new(0.43f, 0.040f, 0.040f), new(0.52f, 0.004f, 0.004f),
        }, 8), new(0, 0, 0.032f));
        return root;
    }

    private static Node3D BuildPushBar()
    {
        var root = new Node3D();
        var steel = Paint(0.25f, 0.26f, 0.30f, 0.5f);
        Add(root, Rod(0.52f, 0.02f, steel), new(0.2f, 0, 0), new(0, 0, 90));
        // Short, since the handles of the machine carry on from here in a direction of their own.
        foreach (float x in new[] { -0.04f, 0.44f }) Add(root, Rod(0.08f, 0.02f, steel), new(x, 0.03f, 0));
        return root;
    }
}
