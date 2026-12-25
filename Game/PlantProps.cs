using System;
using Godot;
using static PropKit;

/// <summary>
/// Machines and fittings of a steam power plant. Every model has its origin on the ground in the
/// middle of its footprint unless noted, and faces +Z. Sizes are in metres. Parts that can move are
/// child nodes with the name given. Pipes run at <see cref="PipeRadius"/> through the middle of
/// cells, so half a metre above a floor.
/// </summary>
public static class PlantProps
{
    private static readonly Color Iron = new(0.23f, 0.25f, 0.28f), Steel = new(0.60f, 0.64f, 0.69f), Copper = new(0.80f, 0.44f, 0.24f);
    private static readonly Color Brass = new(0.84f, 0.63f, 0.26f), Dark = new(0.10f, 0.10f, 0.12f), Green = new(0.18f, 0.38f, 0.33f);
    private static readonly Color Red = new(0.76f, 0.15f, 0.11f), Cream = new(0.94f, 0.91f, 0.82f), Brick = new(0.60f, 0.28f, 0.20f);
    private static readonly Color Fire = new(1f, 0.46f, 0.10f), Yellow = new(0.96f, 0.74f, 0.14f), Wood = new(0.52f, 0.34f, 0.20f);

    /// <summary>Radius of pipes, without their flanges.</summary>
    public const float PipeRadius = 0.17f;

    /// <summary>Adds the models that move with an entity's state: "boiler" (fire door) and "breaker" by "open" and "on", "valve" by "open".</summary>
    public static void Register(EntityModels models)
    {
        static float Open(Sim.Entity e) => e.IsOpen ? 1 : 0;
        static float On(Sim.Entity e) => e.IsOn ? 1 : 0;
        models.Register("boiler", new(shape => Boiler(shape.Tint)) { Motions = new Motion[] { new("Door", Open, 0.8f, (door, t, _) => OpenFireDoor(door, t)) } });
        models.Register("valve", new(shape => Valve(shape.Tint)) { Motions = new Motion[] { new("Wheel", Open, 1.2f, (wheel, t, _) => TurnValve(wheel, t)) } });
        models.Register("breaker", new(_ => Breaker()) { Motions = new Motion[] { new("Lever", On, 0.25f, (lever, t, _) => ThrowBreaker(lever, t)) } });
    }

    /// <summary>
    /// A fire-tube boiler on a brick bed, two cells wide, three deep and 2.9 high, its fire door towards +Z. The door is the part
    /// "Door", see <see cref="OpenFireDoor"/>. Steam leaves at the dome on top, smoke at the back.
    /// </summary>
    /// <param name="fire">Whether there is a fire behind the door.</param>
    public static Node3D Boiler(Color? paint = null, bool fire = true)
    {
        var b = new ModelBuilder();
        var shell = b.Paint(paint ?? Green, 0.45f);
        var iron = b.Paint(Iron, 0.5f);
        var brass = b.Paint(Brass, 0.3f);
        var brick = b.Paint(Brick, 0.9f);
        const float y = 1.45f, front = 1.30f;
        b.Add(ModelKit.Box(brick, new(1.90f, 0.80f, 2.70f), 0.03f), new(0, 0.40f, -0.12f));
        var joint = b.Paint(Brick.Darkened(0.25f), 0.95f);
        for (int row = 1; row < 5; row++) b.Add(ModelKit.Box(joint, new(1.91f, 0.018f, 2.71f), 0.004f), new(0, row * 0.16f, -0.12f));
        b.Add(ModelKit.Disc(shell, 0.88f, 2.55f, 0.06f, 36), new(0, y, -0.08f), new(90, 0, 0));
        foreach (float z in new[] { -1.05f, -0.35f, 0.35f, 1.0f })
        {
            b.Add(ModelKit.Disc(iron, 0.90f, 0.07f, 0.02f, 36), new(0, y, z), new(90, 0, 0));
            Bolts(b, brass, new(0, y, z), Vector3.Back, 0.905f, 18, 0.018f);
        }
        b.Add(ModelKit.Disc(iron, 0.92f, 0.10f, 0.03f, 36), new(0, y, front - 0.08f), new(90, 0, 0));
        Bolts(b, brass, new(0, y, front - 0.02f), Vector3.Back, 0.82f, 20, 0.028f);

        // The fire hole with its glow, below; gauges and a name plate, above.
        b.Add(ModelKit.Box(b.Paint(Dark, 0.9f), new(0.62f, 0.46f, 0.06f), 0.04f), new(0, 1.12f, front - 0.02f));
        if (fire)
        {
            b.Add(ModelKit.Box(b.Paint(Fire, 0.8f, 2.2f), new(0.52f, 0.20f, 0.05f), 0.05f), new(0, 1.02f, front));
            foreach (var (x, h) in new[] { (-0.17f, 0.17f), (-0.05f, 0.24f), (0.08f, 0.19f), (0.19f, 0.13f) })
                b.Add(SoftMesh.Loft(b.Paint(new Color(1f, 0.78f, 0.25f), 0.8f, 2.4f), new Ring[] { new(0, 0.05f, 0.01f), new(h * 0.4f, 0.055f, 0.01f), new(h, 0.004f, 0.004f) }, 8), new(x, 1.02f, front + 0.02f));
        }
        Dial(b, new(-0.32f, 1.80f, front + 0.01f), 0.15f, 0.65f);
        Dial(b, new(0.32f, 1.80f, front + 0.01f), 0.15f, 0.30f);
        b.Rod(b.Paint(new Color(0.72f, 0.90f, 0.95f), 0.1f), new(0, 1.62f, front + 0.05f), new(0, 1.98f, front + 0.05f), 0.025f);
        foreach (float gy in new[] { 1.60f, 2.0f }) b.Add(ModelKit.Box(brass, new(0.08f, 0.06f, 0.10f), 0.015f), new(0, gy, front + 0.02f));

        b.Add(SoftMesh.Loft(shell, new Ring[] { new(2.2f, 0.32f, 0.32f), new(2.55f, 0.32f, 0.32f), new(2.72f, 0.22f, 0.22f), new(2.76f, 0.04f, 0.04f) }, 20), new(0, 0, 0.3f));
        b.Add(ModelKit.Disc(brass, 0.33f, 0.06f, 0.02f, 24), new(0, 2.40f, 0.3f));
        b.Rod(brass, new(0, 2.70f, 0.3f), new(0, 2.90f, 0.3f), 0.05f);
        b.Rod(brass, new(-0.02f, 2.84f, 0.3f), new(0.34f, 2.80f, 0.3f), 0.018f, 6);
        b.Add(SoftMesh.Ball(iron, 0.06f, 0.06f, 0.06f), new(0.34f, 2.78f, 0.3f));
        b.Add(ModelKit.Disc(iron, 0.26f, 0.75f, 0.03f, 24), new(0, 2.50f, -0.95f));
        b.Add(ModelKit.Disc(iron, 0.31f, 0.08f, 0.02f, 24), new(0, 2.84f, -0.95f));
        var root = Root("Boiler", b.Build("Body"));

        var d = new ModelBuilder();
        var plate = d.Paint(Iron, 0.45f);
        d.Add(ModelKit.Box(plate, new(0.68f, 0.52f, 0.07f), 0.05f), new(0.36f, 0, 0.035f));
        d.Add(ModelKit.Box(plate, new(0.10f, 0.40f, 0.09f), 0.03f), new(0.03f, 0, 0.03f));
        foreach (float dy in new[] { -0.13f, 0.13f }) d.Add(ModelKit.Box(d.Paint(Steel, 0.4f), new(0.52f, 0.05f, 0.03f), 0.01f), new(0.28f, dy, 0.075f));
        Curve(d, d.Paint(Brass, 0.3f), 0.018f, new(0.62f, -0.10f, 0.07f), new(0.62f, -0.06f, 0.13f), new(0.62f, 0.06f, 0.13f), new(0.62f, 0.10f, 0.07f));
        for (int i = 0; i < 3; i++) d.Add(ModelKit.Box(d.Paint(fire ? Fire : Dark, 0.8f, fire ? 1.6f : 0), new(0.05f, 0.10f, 0.02f), 0.008f), new(0.24f + i * 0.12f, 0, 0.071f));
        var door = d.Build("Door");
        door.Position = new Vector3(-0.36f, 1.12f, front + 0.04f);
        root.AddChild(door);
        return root;
    }

    /// <summary>Swings a fire door on its hinges: 0 shut, 1 open.</summary>
    public static void OpenFireDoor(Node3D door, float open) => door.Rotation = new Vector3(0, -2.0f * open, 0);

    /// <summary>
    /// A steam turbine with its generator on one bed, five cells long along X, two deep and 2.1 high. Steam comes in at -X. The shaft
    /// between the two is the part "Shaft"; turn it about X while the machine runs.
    /// </summary>
    public static Node3D Turbine(Color? paint = null, Color? generator = null)
    {
        var b = new ModelBuilder();
        var shell = b.Paint(paint ?? Green, 0.4f);
        var dynamo = b.Paint(generator ?? new Color(0.28f, 0.36f, 0.46f), 0.45f);
        var iron = b.Paint(Iron, 0.5f);
        var brass = b.Paint(Brass, 0.3f);
        const float y = 1.15f;
        b.Add(ModelKit.Box(b.Paint(new Color(0.55f, 0.55f, 0.56f), 0.9f), new(4.9f, 0.34f, 1.86f), 0.04f), new(0, 0.17f, 0));
        b.Add(ModelKit.Box(b.Paint(Yellow, 0.7f), new(4.92f, 0.05f, 1.88f), 0.04f), new(0, 0.30f, 0));

        // The turbine grows towards the low-pressure end. A loft lying along X: its height becomes +X.
        void Lying(Mesh mesh, float x) => b.Add(mesh, new(x, y, 0), new(0, 0, -90));
        Lying(SoftMesh.Loft(shell, new Ring[] { new(0, 0.34f, 0.34f), new(0.10f, 0.44f, 0.44f), new(0.85f, 0.56f, 0.56f), new(1.60f, 0.78f, 0.78f), new(1.85f, 0.80f, 0.80f), new(1.98f, 0.50f, 0.50f) }, 32), -2.25f);
        foreach (var (x, r) in new[] { (-2.0f, 0.49f), (-1.40f, 0.60f), (-0.80f, 0.76f) }) Lying(ModelKit.Disc(iron, r + 0.03f, 0.07f, 0.02f, 32), x);
        b.Add(ModelKit.Box(iron, new(1.95f, 0.09f, 1.55f), 0.04f), new(-1.27f, y, 0)); // the joint between the two halves
        for (int i = 0; i < 8; i++) foreach (float z in new[] { -0.72f, 0.72f }) b.Add(ModelKit.Disc(brass, 0.03f, 0.08f, 0.01f, 8), new(-2.12f + i * 0.245f, y + 0.07f, z));
        foreach (float x in new[] { -1.95f, -0.62f }) b.Add(ModelKit.Box(iron, new(0.30f, 0.85f, 1.10f), 0.04f, taper: 0.8f), new(x, 0.70f, 0));
        Curve(b, b.Paint(Copper, 0.3f), 0.16f, new(-1.72f, y + 0.45f, 0), new(-1.72f, y + 0.80f, 0), new(-1.95f, y + 0.92f, 0), new(-2.42f, y + 0.92f, 0));
        b.Add(ModelKit.Disc(iron, 0.24f, 0.07f, 0.02f), new(-2.42f, y + 0.92f, 0), new(0, 0, 90));
        Dial(b, new(-1.05f, y + 0.52f, 0.66f), 0.13f, 0.55f, -35);

        // The generator: a ribbed drum with a box for the cables.
        Lying(ModelKit.Disc(dynamo, 0.66f, 1.55f, 0.06f, 32), 1.35f);
        for (int i = 0; i < 9; i++) Lying(ModelKit.Disc(dynamo, 0.71f, 0.05f, 0.015f, 32), 0.75f + i * 0.15f);
        b.Add(ModelKit.Box(iron, new(1.45f, 0.50f, 1.20f), 0.04f), new(1.35f, 0.56f, 0));
        b.Add(ModelKit.Box(iron, new(0.60f, 0.26f, 0.44f), 0.04f), new(1.35f, y + 0.76f, 0));
        b.Add(ModelKit.Text(b.Paint(Yellow, 0.6f), "6 kV", 0.13f), new(1.35f, y + 0.76f, 0.225f));
        Lying(ModelKit.Disc(copperRing(), 0.34f, 0.16f, 0.02f, 28), 2.22f);
        Lying(ModelKit.Disc(iron, 0.18f, 0.22f, 0.03f), 2.32f);
        foreach (float x in new[] { -0.10f, 0.38f }) b.Add(ModelKit.Box(iron, new(0.16f, 0.95f, 0.42f), 0.04f, taper: 0.75f), new(x, 0.80f, 0));
        var root = Root("Turbine", b.Build("Body"));

        var s = new ModelBuilder();
        var steel = s.Paint(Steel, 0.25f);
        s.Add(ModelKit.Disc(steel, 0.09f, 0.95f, 0.01f), default, new(0, 0, 90));
        s.Add(ModelKit.Disc(s.Paint(Red, 0.4f), 0.26f, 0.12f, 0.03f, 24), new(0, 0, 0), new(0, 0, 90));
        for (int i = 0; i < 6; i++)
        {
            var way = Vector3.Up.Rotated(Vector3.Right, i * Mathf.Tau / 6);
            s.Add(ModelKit.Disc(s.Paint(Brass, 0.3f), 0.03f, 0.16f, 0.01f, 8), way * 0.19f, new(0, 0, 90));
        }
        var shaft = s.Build("Shaft");
        shaft.Position = new Vector3(0.14f, y, 0);
        root.AddChild(shaft);
        return root;

        Material copperRing() => b.Paint(Copper, 0.3f);
    }

    /// <summary>A valve in a metre of pipe along X with a red hand wheel on top, for one cell. The wheel is the part "Wheel", see <see cref="TurnValve"/>.</summary>
    public static Node3D Valve(Color? pipe = null, Color? wheel = null, float wide = 1)
    {
        var b = new ModelBuilder();
        float top = 1.02f + 0.38f * (wide - 1); // a wide wheel stands higher, clear of what is beside it
        var metal = b.Paint(pipe ?? Copper, 0.35f);
        var iron = b.Paint(Iron, 0.45f);
        b.Add(ModelKit.Disc(metal, PipeRadius, 1f, 0.005f, 20), new(0, 0.5f, 0), new(0, 0, 90));
        foreach (float x in new[] { -0.46f, -0.24f, 0.24f, 0.46f }) Flange(b, iron, new(x, 0.5f, 0), Vector3.Right);
        b.Add(SoftMesh.Ball(iron, 0.25f, 0.25f, 0.24f, 16), new(0, 0.5f, 0));
        b.Add(ModelKit.Disc(iron, 0.15f, 0.12f, 0.03f), new(0, 0.77f, 0));
        b.Rod(b.Paint(Brass, 0.3f), new(0, 0.80f, 0), new(0, top + 0.06f, 0), 0.028f * wide);
        foreach (float x in new[] { -0.09f, 0.09f }) b.Rod(iron, new(x, 0.80f, 0), new(x * 0.6f, 0.98f, 0), 0.018f, 6);
        b.Add(ModelKit.Box(iron, new(0.36f, 0.27f, 0.10f), 0.02f), new(0, 0.14f, 0));
        var root = Root("Valve", b.Build("Body"));
        var w = new ModelBuilder();
        HandWheel(w, wheel ?? Red, 0.24f * wide);
        var turning = w.Build("Wheel");
        turning.Position = new Vector3(0, top, 0);
        root.AddChild(turning);
        return root;
    }

    /// <summary>Turns a hand wheel a good one and a half times and raises it a little: 0 shut, 1 open.</summary>
    public static void TurnValve(Node3D wheel, float open)
    {
        wheel.Position = new Vector3(0, 1.02f + 0.07f * open, 0);
        wheel.Rotation = new Vector3(0, 3.25f * Mathf.Pi * open, 0); // ends between the spokes, so that one sees the difference
    }

    /// <summary>One cell of pipe along X.</summary>
    public static Node3D Pipe(Color? color = null)
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Disc(b.Paint(color ?? Copper, 0.35f), PipeRadius, 1f, 0.005f, 20), new(0, 0.5f, 0), new(0, 0, 90));
        foreach (float x in new[] { -0.46f, 0.46f }) Flange(b, b.Paint(Iron, 0.45f), new(x, 0.5f, 0), Vector3.Right);
        return b.Build("Pipe");
    }

    /// <summary>One cell of pipe that bends from -X to +Z.</summary>
    public static Node3D PipeBend(Color? color = null)
    {
        var b = new ModelBuilder();
        var metal = b.Paint(color ?? Copper, 0.35f);
        var before = new Vector3(-0.5f, 0.5f, 0);
        for (int i = 1; i <= 8; i++) // a quarter circle around the corner of the cell
        {
            float a = Mathf.Pi / 2 * i / 8;
            var at = new Vector3(-0.5f + 0.5f * Mathf.Sin(a), 0.5f, 0.5f - 0.5f * Mathf.Cos(a));
            b.Rod(metal, before, at, PipeRadius, 20);
            b.Add(SoftMesh.Ball(metal, PipeRadius, PipeRadius, PipeRadius, 16), at.Lerp(before, i == 8 ? 0.9f : 0));
            before = at;
        }
        Flange(b, b.Paint(Iron, 0.45f), new(-0.46f, 0.5f, 0), Vector3.Right);
        Flange(b, b.Paint(Iron, 0.45f), new(0, 0.5f, 0.46f), Vector3.Back);
        return b.Build("PipeBend");
    }

    /// <summary>A pressure gauge on a post, 1.5 high.</summary>
    /// <param name="reading">0 to 1; the last quarter of the dial is red.</param>
    public static Node3D Gauge(float reading = 0.4f)
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Iron, 0.5f);
        b.Add(ModelKit.Disc(iron, 0.16f, 0.05f, 0.02f), new(0, 0.025f, 0));
        b.Rod(b.Paint(Copper, 0.35f), Vector3.Zero, new(0, 1.12f, 0), 0.04f);
        b.Add(ModelKit.Disc(iron, 0.065f, 0.07f, 0.015f, 12), new(0, 1.0f, 0));
        Dial(b, new(0, 1.28f, 0), 0.22f, reading, -18);
        return b.Build("Gauge");
    }

    /// <summary>A pump with an electric motor on a bed, two cells along X, one deep and 1.1 high.</summary>
    public static Node3D Pump(Color? paint = null)
    {
        var b = new ModelBuilder();
        var blue = b.Paint(paint ?? new Color(0.16f, 0.34f, 0.56f), 0.4f);
        var iron = b.Paint(Iron, 0.5f);
        b.Add(ModelKit.Box(iron, new(1.8f, 0.14f, 0.72f), 0.03f), new(0, 0.07f, 0));
        b.Add(ModelKit.Disc(blue, 0.27f, 0.72f, 0.05f, 24), new(0.48f, 0.50f, 0), new(0, 0, 90));
        for (int i = 0; i < 6; i++) b.Add(ModelKit.Disc(blue, 0.30f, 0.03f, 0.01f, 24), new(0.25f + i * 0.09f, 0.50f, 0), new(0, 0, 90));
        b.Add(ModelKit.Box(iron, new(0.55f, 0.16f, 0.46f), 0.03f), new(0.48f, 0.20f, 0));
        b.Add(ModelKit.Box(iron, new(0.22f, 0.12f, 0.18f), 0.02f), new(0.48f, 0.80f, 0));
        b.Rod(b.Paint(Steel, 0.3f), new(-0.40f, 0.50f, 0), new(0.15f, 0.50f, 0), 0.05f);
        b.Add(ModelKit.Disc(b.Paint(Yellow, 0.5f), 0.12f, 0.14f, 0.02f), new(0, 0.50f, 0), new(0, 0, 90));
        b.Add(ModelKit.Disc(blue, 0.36f, 0.30f, 0.07f, 28), new(-0.48f, 0.50f, 0), new(0, 0, 90)); // the snail
        b.Add(ModelKit.Box(iron, new(0.24f, 0.20f, 0.40f), 0.03f), new(-0.48f, 0.22f, 0));
        b.Rod(blue, new(-0.48f, 0.55f, -0.22f), new(-0.48f, 1.04f, -0.22f), 0.13f, 16);
        Flange(b, iron, new(-0.48f, 1.06f, -0.22f), Vector3.Up, 0.20f);
        b.Rod(blue, new(-0.60f, 0.50f, 0), new(-0.86f, 0.50f, 0), 0.14f, 16);
        Flange(b, iron, new(-0.88f, 0.50f, 0), Vector3.Right, 0.21f);
        return b.Build("Pump");
    }

    /// <summary>A riveted tank on four legs, for two cells by two, 3 high, with a ladder and a level glass at the front.</summary>
    /// <param name="label">Painted on the front.</param>
    /// <param name="level">How full the glass shows it, 0 to 1.</param>
    public static Node3D Tank(string label = "WATER", float level = 0.6f, Color? paint = null)
    {
        var b = new ModelBuilder();
        var shell = b.Paint(paint ?? Steel, 0.4f);
        var iron = b.Paint(Iron, 0.5f);
        b.Add(SoftMesh.Loft(shell, new Ring[]
        {
            new(0.55f, 0.10f, 0.10f), new(0.62f, 0.50f, 0.50f), new(0.80f, 0.84f, 0.84f), new(0.95f, 0.88f, 0.88f), new(2.60f, 0.88f, 0.88f),
            new(2.75f, 0.84f, 0.84f), new(2.90f, 0.45f, 0.45f), new(2.94f, 0.10f, 0.10f),
        }, 36));
        foreach (float y in new[] { 0.98f, 1.78f, 2.56f })
        {
            b.Add(ModelKit.Disc(iron, 0.895f, 0.07f, 0.02f, 36), new(0, y, 0));
            Bolts(b, b.Paint(Brass, 0.3f), new(0, y, 0), Vector3.Up, 0.90f, 20, 0.018f);
        }
        for (int i = 0; i < 4; i++)
        {
            var way = new Vector3(1, 0, 1).Normalized().Rotated(Vector3.Up, i * Mathf.Pi / 2);
            b.Rod(iron, way * 0.76f, way * 0.76f + Vector3.Up * 1.0f, 0.06f);
            b.Add(ModelKit.Disc(iron, 0.12f, 0.04f, 0.01f), way * 0.76f + Vector3.Up * 0.02f);
        }
        if (label != "") b.Add(ModelKit.Text(b.Paint(Cream, 0.7f), label, Mathf.Min(0.20f, 1.0f / label.Length)), new(0, 2.18f, 0.885f));
        b.Rod(b.Paint(new Color(0.80f, 0.92f, 0.96f), 0.1f), new(0.10f, 1.10f, 0.93f), new(0.10f, 1.68f, 0.93f), 0.030f);
        b.Rod(b.Paint(new Color(0.12f, 0.45f, 0.80f), 0.2f, 0.4f), new(0.10f, 1.11f, 0.935f), new(0.10f, 1.11f + 0.56f * Mathf.Clamp(level, 0.02f, 1), 0.935f), 0.032f);
        foreach (float y in new[] { 1.08f, 1.70f }) b.Add(ModelKit.Box(b.Paint(Brass, 0.3f), new(0.09f, 0.06f, 0.12f), 0.015f), new(0.10f, y, 0.91f));
        foreach (float x in new[] { -0.62f, -0.30f }) b.Rod(iron, new(x, 0, 0.95f), new(x, 2.95f, 0.86f), 0.022f, 6);
        for (int i = 0; i < 9; i++) b.Rod(iron, new(-0.62f, 0.28f + i * 0.30f, 0.94f - i * 0.009f), new(-0.30f, 0.28f + i * 0.30f, 0.94f - i * 0.009f), 0.016f, 6);
        b.Add(ModelKit.Disc(iron, 0.26f, 0.08f, 0.02f), new(0, 2.95f, 0));
        return b.Build("Tank");
    }

    /// <summary>A desk with dials, lamps and levers, two cells along X and 1.5 high. The operator stands at +Z.</summary>
    /// <param name="alarm">Whether the red lamp is lit.</param>
    public static Node3D ControlDesk(bool alarm = false)
    {
        var b = new ModelBuilder();
        var body = b.Paint(Green, 0.5f);
        var iron = b.Paint(Iron, 0.5f);
        b.Add(ModelKit.Box(iron, new(1.90f, 0.10f, 0.72f), 0.03f), new(0, 0.05f, 0));
        b.Add(ModelKit.Box(body, new(1.86f, 0.75f, 0.62f), 0.03f), new(0, 0.47f, -0.03f));
        b.Add(ModelKit.Box(body, new(1.90f, 0.10f, 0.72f), 0.03f), new(0, 0.90f, 0.03f), new(14, 0, 0));
        b.Add(ModelKit.Box(body, new(1.90f, 0.62f, 0.16f), 0.03f), new(0, 1.22f, -0.28f), new(-8, 0, 0));
        for (int i = 0; i < 4; i++) Dial(b, new(-0.66f + i * 0.34f, 1.24f, -0.19f), 0.135f, 0.25f + 0.17f * i, -8);
        var lamps = new[] { (new Color(0.30f, 0.95f, 0.35f), true), (Yellow, false), (new Color(1f, 0.15f, 0.10f), alarm) };
        for (int i = 0; i < 3; i++)
        {
            b.Add(ModelKit.Disc(iron, 0.055f, 0.05f, 0.01f, 14), new(0.74f, 1.40f - i * 0.16f, -0.19f + i * 0.02f), new(82, 0, 0));
            b.Add(SoftMesh.Ball(b.Paint(lamps[i].Item2 ? lamps[i].Item1 : lamps[i].Item1.Darkened(0.55f), 0.3f, lamps[i].Item2 ? 1.8f : 0), 0.04f, 0.04f, 0.03f), new(0.74f, 1.40f - i * 0.16f, -0.16f + i * 0.02f));
        }
        for (int i = 0; i < 5; i++)
        {
            float x = -0.70f + i * 0.22f, lean = i % 2 == 0 ? 0.08f : -0.06f;
            b.Add(ModelKit.Box(b.Paint(Dark), new(0.05f, 0.03f, 0.30f), 0.01f), new(x, 0.955f, 0.05f), new(14, 0, 0));
            b.Rod(b.Paint(Steel, 0.3f), new(x, 0.93f, 0.05f), new(x, 1.12f, 0.05f + lean), 0.014f, 6);
            b.Add(SoftMesh.Ball(b.Paint(i == 4 ? Red : Dark, 0.3f), 0.035f, 0.035f, 0.035f), new(x, 1.13f, 0.05f + lean));
        }
        for (int i = 0; i < 6; i++) b.Add(ModelKit.Disc(b.Paint(i % 3 == 0 ? Red : i % 3 == 1 ? Yellow : Cream, 0.4f), 0.032f, 0.04f, 0.01f, 12), new(0.46f + i % 3 * 0.14f, 0.965f - i / 3 * 0.035f, -0.02f + i / 3 * 0.14f), new(14, 0, 0));
        return b.Build("ControlDesk");
    }

    /// <summary>An electric cabinet for one cell, 2 high, with a big lever at the front: the part "Lever", see <see cref="ThrowBreaker"/>.</summary>
    public static Node3D Breaker(Color? paint = null)
    {
        var b = new ModelBuilder();
        var grey = b.Paint(paint ?? new Color(0.48f, 0.54f, 0.56f), 0.5f);
        var iron = b.Paint(Iron, 0.5f);
        b.Add(ModelKit.Box(iron, new(0.94f, 0.12f, 0.60f), 0.02f), new(0, 0.06f, 0));
        b.Add(ModelKit.Box(grey, new(0.92f, 1.86f, 0.58f), 0.03f), new(0, 1.05f, 0));
        b.Add(ModelKit.Box(b.Paint((paint ?? new Color(0.48f, 0.54f, 0.56f)).Lightened(0.12f), 0.5f), new(0.80f, 1.70f, 0.03f), 0.02f), new(0, 1.05f, 0.29f));
        for (int i = 0; i < 5; i++) b.Add(ModelKit.Box(iron, new(0.46f, 0.025f, 0.02f), 0.008f), new(0, 0.34f + i * 0.06f, 0.308f));
        b.Add(ModelKit.Box(b.Paint(Yellow, 0.6f), new(0.30f, 0.30f, 0.015f), 0.02f), new(0, 1.66f, 0.308f), new(0, 0, 45));
        foreach (var (x, y, turn) in new[] { (0.018f, 1.71f, -28f), (-0.018f, 1.61f, -28f) }) b.Add(ModelKit.Box(b.Paint(Dark), new(0.035f, 0.14f, 0.02f), 0.005f), new(x, y, 0.318f), new(0, 0, turn)); // a flash
        b.Add(ModelKit.Box(b.Paint(Dark), new(0.075f, 0.03f, 0.02f), 0.005f), new(0, 1.66f, 0.318f));
        b.Add(ModelKit.Box(iron, new(0.16f, 0.46f, 0.06f), 0.03f), new(0, 1.05f, 0.32f));
        foreach (float x in new[] { -0.26f, 0f, 0.26f })
        {
            b.Add(ModelKit.Disc(b.Paint(Cream, 0.3f), 0.05f, 0.14f, 0.02f, 12), new(x, 2.04f, 0));
            b.Add(ModelKit.Disc(b.Paint(Cream, 0.3f), 0.07f, 0.03f, 0.01f, 12), new(x, 2.04f, 0));
            b.Add(SoftMesh.Ball(b.Paint(Copper, 0.3f), 0.035f, 0.035f, 0.035f), new(x, 2.13f, 0));
        }
        var root = Root("Breaker", b.Build("Cabinet"));
        var l = new ModelBuilder();
        l.Add(ModelKit.Disc(l.Paint(Steel, 0.3f), 0.05f, 0.20f, 0.01f, 12), default, new(0, 0, 90));
        l.Rod(l.Paint(Steel, 0.3f), Vector3.Zero, new(0, 0.28f, 0), 0.022f);
        l.Add(ModelKit.Disc(l.Paint(Red, 0.4f), 0.035f, 0.24f, 0.015f, 12), new(0, 0.29f, 0), new(0, 0, 90));
        var lever = l.Build("Lever");
        lever.Position = new Vector3(0, 1.05f, 0.37f);
        root.AddChild(lever);
        ThrowBreaker(lever, 1);
        return root;
    }

    /// <summary>Moves the lever of a breaker: 0 off and down, 1 on and up.</summary>
    public static void ThrowBreaker(Node3D lever, float on) => lever.Rotation = new Vector3(Mathf.Lerp(2.5f, 0.45f, on), 0, 0);

    /// <summary>A heap of coal for one cell, up to 0.6 high.</summary>
    /// <param name="amount">0 to 1.</param>
    public static Node3D CoalHeap(float amount = 1)
    {
        var b = new ModelBuilder();
        var coal = new[] { b.Paint(new Color(0.09f, 0.09f, 0.11f), 0.35f), b.Paint(new Color(0.15f, 0.15f, 0.18f), 0.3f) };
        float high = 0.10f + 0.42f * amount, wide = 0.30f + 0.17f * amount;
        b.Add(SoftMesh.Loft(coal[0], new Ring[] { new(0, wide * 0.92f, wide * 0.92f), new(high * 0.45f, wide * 0.55f, wide * 0.55f), new(high * 0.80f, wide * 0.10f, wide * 0.10f) }, 12, smoothing: 1));
        var dice = new Random(7); // the same heap every time
        for (int i = 0; i < 80; i++)
        {
            float t = i / 80f, a = i * 2.4f, r = wide * Mathf.Sqrt(t);
            float size = 0.09f + 0.07f * (float)dice.NextDouble();
            float y = Mathf.Max(high * 0.85f * (1 - r / wide), 0.03f);
            b.Add(ModelKit.Box(coal[i % 2], new Vector3(1, 0.8f, 0.9f) * size, size * 0.2f), new(r * Mathf.Cos(a), y, r * Mathf.Sin(a)), new(dice.Next(90), dice.Next(90), dice.Next(90)));
        }
        return b.Build("CoalHeap");
    }

    /// <summary>A tipping cart on four wheels, one cell wide and 1.4 long along Z, 1.05 high with its load.</summary>
    /// <param name="load">0 to 1.</param>
    public static Node3D CoalCart(float load = 1, Color? paint = null)
    {
        var b = new ModelBuilder();
        var tub = b.Paint(paint ?? new Color(0.62f, 0.30f, 0.16f), 0.6f);
        var iron = b.Paint(Iron, 0.5f);
        b.Add(ModelKit.Box(iron, new(0.62f, 0.10f, 1.30f), 0.02f), new(0, 0.32f, 0));
        foreach (float x in new[] { -0.32f, 0.32f })
        foreach (float z in new[] { -0.40f, 0.40f })
        {
            b.Add(ModelKit.Disc(iron, 0.19f, 0.09f, 0.02f), new(x, 0.19f, z), new(0, 0, 90));
            b.Add(ModelKit.Disc(b.Paint(Steel, 0.4f), 0.06f, 0.11f, 0.02f, 10), new(x, 0.19f, z), new(0, 0, 90));
        }
        b.Add(ModelKit.Box(tub, new(0.62f, 0.46f, 0.98f), 0.08f, 0.04f, taper: 1.35f), new(0, 0.62f, 0));
        b.Add(ModelKit.Box(iron, new(0.86f, 0.06f, 1.36f), 0.10f, 0.02f), new(0, 0.84f, 0));
        b.Add(ModelKit.Box(b.Paint(Dark, 0.9f), new(0.78f, 0.02f, 1.26f), 0.08f, 0.005f), new(0, 0.868f, 0));
        if (load > 0)
        {
            var coal = b.Paint(new Color(0.15f, 0.15f, 0.18f), 0.3f);
            var dice = new Random(3);
            for (int i = 0; i < 34; i++)
            {
                float x = (float)dice.NextDouble() - 0.5f, z = (float)dice.NextDouble() - 0.5f, size = 0.12f + 0.07f * (float)dice.NextDouble();
                b.Add(ModelKit.Box(coal, Vector3.One * size, size * 0.2f), new(x * 0.62f, 0.86f + 0.16f * load * (1 - 2 * Mathf.Max(Math.Abs(x), Math.Abs(z))), z * 1.08f), new(dice.Next(90), dice.Next(90), dice.Next(90)));
            }
        }
        foreach (float x in new[] { -0.26f, 0.26f }) b.Rod(iron, new(x, 0.45f, -0.62f), new(x, 0.95f, -0.86f), 0.02f, 6);
        b.Rod(iron, new(-0.26f, 0.95f, -0.86f), new(0.26f, 0.95f, -0.86f), 0.025f);
        return b.Build("CoalCart");
    }

    /// <summary>A workbench with a vice and tools, two cells along X, 1.05 high.</summary>
    public static Node3D Workbench()
    {
        var b = new ModelBuilder();
        var wood = b.Paint(Wood, 0.8f);
        var iron = b.Paint(Iron, 0.5f);
        var steel = b.Paint(Steel, 0.3f);
        b.Add(ModelKit.Box(wood, new(1.90f, 0.10f, 0.80f), 0.02f), new(0, 0.85f, 0));
        foreach (float x in new[] { -0.84f, 0.84f })
        foreach (float z in new[] { -0.30f, 0.30f }) b.Add(ModelKit.Box(wood, new(0.11f, 0.80f, 0.11f), 0.02f), new(x, 0.40f, z));
        b.Add(ModelKit.Box(b.Paint(Wood.Darkened(0.2f), 0.8f), new(1.70f, 0.05f, 0.66f), 0.01f), new(0, 0.24f, 0));
        b.Add(ModelKit.Box(b.Paint(Red, 0.5f), new(0.50f, 0.26f, 0.28f), 0.03f), new(0.40f, 0.40f, 0.05f)); // a tool box
        Curve(b, iron, 0.014f, new(0.24f, 0.53f, 0.05f), new(0.28f, 0.60f, 0.05f), new(0.52f, 0.60f, 0.05f), new(0.56f, 0.53f, 0.05f));
        b.Add(ModelKit.Box(iron, new(0.18f, 0.12f, 0.16f), 0.03f), new(-0.62f, 0.96f, 0.14f));
        foreach (float z in new[] { 0.18f, 0.30f }) b.Add(ModelKit.Box(iron, new(0.26f, 0.13f, 0.06f), 0.015f), new(-0.62f, 1.03f, z));
        b.Rod(steel, new(-0.62f, 0.98f, 0.30f), new(-0.62f, 0.98f, 0.46f), 0.018f, 8);
        b.Rod(steel, new(-0.72f, 0.98f, 0.45f), new(-0.52f, 0.98f, 0.45f), 0.011f, 6);
        b.Rod(steel, new(-0.15f, 0.915f, 0.12f), new(0.12f, 0.915f, 0.24f), 0.018f, 6); // a spanner
        foreach (var p in new Vector3[] { new(-0.17f, 0.915f, 0.11f), new(0.14f, 0.915f, 0.25f) }) b.Add(ModelKit.Ring(steel, 0.035f, 0.024f), p);
        b.Rod(wood, new(0.34f, 0.92f, -0.10f), new(0.62f, 0.92f, 0.06f), 0.018f, 8); // a hammer
        b.Add(ModelKit.Box(steel, new(0.07f, 0.06f, 0.17f), 0.015f), new(0.62f, 0.935f, 0.06f), new(0, 30, 0));
        for (int i = 0; i < 4; i++) b.Add(ModelKit.Disc(b.Paint(Brass, 0.3f), 0.022f, 0.02f, 0.004f, 6), new(0.10f + i * 0.07f, 0.91f, -0.14f + i % 2 * 0.06f));
        return b.Build("Workbench");
    }

    /// <summary>A small electric lamp on a bracket with a wire cage. The origin is on the wall where it is fixed; it reaches 0.3 out.</summary>
    /// <param name="light">Red for an alarm.</param>
    public static Node3D CageLamp(bool on = true, Color? light = null)
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Iron, 0.5f);
        b.Add(ModelKit.Disc(iron, 0.11f, 0.05f, 0.015f), new(0, 0, 0.025f), new(90, 0, 0));
        b.Add(ModelKit.Disc(iron, 0.07f, 0.10f, 0.02f), new(0, 0, 0.09f), new(90, 0, 0));
        b.Add(SoftMesh.Ball(b.Paint(light ?? new Color(1f, 0.78f, 0.42f), 0.3f, on ? 2f : 0), 0.065f, 0.065f, 0.095f), new(0, 0, 0.20f));
        for (int i = 0; i < 6; i++)
        {
            var way = Vector3.Up.Rotated(Vector3.Back, i * Mathf.Tau / 6);
            Curve(b, iron, 0.008f, way * 0.075f + Vector3.Back * 0.12f, way * 0.095f + Vector3.Back * 0.20f, Vector3.Back * 0.32f);
        }
        b.Add(ModelKit.Ring(iron, 0.095f, 0.014f), new(0, 0, 0.20f), new(90, 0, 0));
        return b.Build("CageLamp");
    }

    /// <summary>A small horned demon made of ember and soot, 1.1 high. It belongs in the fire, not beside it.</summary>
    public static Node3D EmberImp(Color? soot = null, Color? glow = null)
    {
        var b = new ModelBuilder();
        var skin = b.Paint(soot ?? new Color(0.20f, 0.10f, 0.11f), 0.8f);
        var ember = b.Paint(glow ?? Fire, 0.6f, 1.8f);
        var horn = b.Paint(new Color(0.80f, 0.70f, 0.55f), 0.5f);
        b.Add(SoftMesh.Loft(skin, new Ring[] { new(0.24f, 0.11f, 0.10f), new(0.38f, 0.19f, 0.17f, 0.02f), new(0.56f, 0.16f, 0.13f), new(0.66f, 0.07f, 0.07f) }, 16));
        b.Add(SoftMesh.Ball(ember, 0.11f, 0.10f, 0.05f), new(0, 0.40f, 0.155f)); // the fire in its belly
        b.Add(SoftMesh.Ball(skin, 0.19f, 0.16f, 0.16f, 16), new(0, 0.80f, 0.02f));
        foreach (float x in new[] { -1f, 1f })
        {
            b.Add(SoftMesh.Ball(ember, 0.045f, 0.035f, 0.02f), new(x * 0.075f, 0.83f, 0.165f), new(0, 0, x * 22));
            Curve(b, horn, 0.026f, new(x * 0.11f, 0.92f, 0), new(x * 0.18f, 1.02f, 0), new(x * 0.15f, 1.12f, 0.02f));
            b.Add(SoftMesh.Loft(skin, new Ring[] { new(0, 0.05f, 0.02f), new(0.16f, 0.004f, 0.004f) }, 8, smoothing: 1), new(x * 0.17f, 0.80f, 0), new(0, 0, x * -75)); // ears
            Curve(b, skin, 0.035f, new(x * 0.15f, 0.58f, 0), new(x * 0.28f, 0.48f, 0.06f), new(x * 0.25f, 0.36f, 0.18f));
            b.Add(SoftMesh.Ball(skin, 0.05f, 0.045f, 0.05f), new(x * 0.25f, 0.35f, 0.20f));
            Curve(b, skin, 0.045f, new(x * 0.09f, 0.28f, 0), new(x * 0.13f, 0.16f, 0.05f), new(x * 0.11f, 0.04f, 0));
            b.Add(SoftMesh.Ball(skin, 0.055f, 0.035f, 0.09f), new(x * 0.11f, 0.035f, 0.04f));
        }
        for (int i = -2; i <= 2; i++) b.Add(SoftMesh.Ball(i % 2 == 0 ? ember : horn, 0.018f, 0.026f, 0.015f, 6), new(i * 0.032f, 0.735f + Math.Abs(i) * 0.008f, 0.160f)); // a grin
        Curve(b, skin, 0.022f, new(0, 0.30f, -0.12f), new(0, 0.18f, -0.30f), new(0.08f, 0.32f, -0.44f), new(0.05f, 0.48f, -0.42f));
        b.Add(SoftMesh.Loft(ember, new Ring[] { new(0, 0.06f, 0.015f), new(0.13f, 0.004f, 0.004f) }, 8, smoothing: 1), new(0.05f, 0.47f, -0.42f));
        return b.Build("EmberImp");
    }

    /// <summary>A wheel lying flat around the origin with four spokes.</summary>
    private static void HandWheel(ModelBuilder b, Color color, float radius)
    {
        var paint = b.Paint(color, 0.4f);
        b.Add(ModelKit.Ring(paint, radius, 0.045f));
        b.Add(ModelKit.Disc(paint, 0.05f, 0.06f, 0.015f, 12));
        for (int i = 0; i < 4; i++) b.Rod(paint, Vector3.Zero, Vector3.Right.Rotated(Vector3.Up, i * Mathf.Pi / 2) * radius, 0.017f, 6);
    }

    /// <summary>A round dial with a needle, facing +Z and leaning back by some degrees (negative).</summary>
    private static void Dial(ModelBuilder b, Vector3 at, float radius, float reading, float lean = 0)
    {
        var place = new Transform3D(Basis.FromEuler(new(Mathf.DegToRad(lean), 0, 0)), at);
        void Part(Mesh mesh, Vector3 offset, Vector3 degrees = default) => b.Place(mesh, place * new Transform3D(Basis.FromEuler(degrees * (Mathf.Pi / 180)), offset));
        Vector3 Way(float t) => Vector3.Up.Rotated(Vector3.Back, Mathf.DegToRad(Mathf.Lerp(130, -130, t)));
        Part(ModelKit.Disc(b.Paint(Brass, 0.3f), radius, 0.08f, 0.02f, 24), new(0, 0, 0.01f), new(90, 0, 0));
        Part(ModelKit.Disc(b.Paint(Cream, 0.6f), radius * 0.86f, 0.09f, 0.005f, 24), new(0, 0, 0.012f), new(90, 0, 0));
        for (int i = 0; i <= 8; i++)
            Part(ModelKit.Box(b.Paint(i >= 6 ? Red : Dark, 0.6f), new(radius * 0.08f, radius * 0.18f, 0.008f), 0.002f), Way(i / 8f) * radius * 0.68f + Vector3.Back * 0.058f, new(0, 0, Mathf.Lerp(130, -130, i / 8f)));
        b.Rod(b.Paint(Red, 0.5f), place * (Way(reading) * radius * -0.15f + Vector3.Back * 0.066f), place * (Way(reading) * radius * 0.62f + Vector3.Back * 0.066f), radius * 0.045f, 6);
        Part(SoftMesh.Ball(b.Paint(Dark), radius * 0.10f, radius * 0.10f, 0.02f, 8), new(0, 0, 0.066f));
    }

    private static void Flange(ModelBuilder b, Material paint, Vector3 at, Vector3 along, float radius = PipeRadius + 0.07f)
    {
        b.Rod(paint, at - along * 0.035f, at + along * 0.035f, radius, 20);
        Bolts(b, b.Paint(Brass, 0.3f), at, along, radius * 0.94f, 8, 0.022f);
    }

    /// <summary>A ring of bolt heads around an axis.</summary>
    private static void Bolts(ModelBuilder b, Material paint, Vector3 at, Vector3 along, float radius, int count, float size)
    {
        var side = along.Abs().IsEqualApprox(Vector3.Up) ? Vector3.Right : Vector3.Up;
        for (int i = 0; i < count; i++) b.Add(SoftMesh.Ball(paint, size, size, size, 6), at + side.Rotated(along, i * Mathf.Tau / count) * radius);
    }
}
