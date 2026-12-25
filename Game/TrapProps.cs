using System;
using Godot;
using Sim;
using static PropKit;

/// <summary>
/// What belongs to traps and is an ordinary thing: a plate, a wire, a boulder, a dart, a stone. Any game can take single ones for types of its own:
/// <c>models.Register("my_plate", TrapProps.Plate())</c>.
/// </summary>
public static class TrapProps
{
    private static readonly Color Rock = new(0.62f, 0.53f, 0.40f), Wood = new(0.42f, 0.28f, 0.16f), Iron = new(0.30f, 0.29f, 0.30f), Rope = new(0.86f, 0.78f, 0.58f);

    private static float On(Entity e) => e.IsOn ? 1 : 0;
    private static float Open(Entity e) => e.IsOpen ? 1 : 0;

    /// <summary>A stone plate for one cell that sinks while its state "on" is true.</summary>
    public static EntityModel Plate(Color? stone = null) => new(_ => MysteryProps.PressurePlate(stone))
    {
        Motions = new Motion[] { new("Plate", On, 0.12f, (plate, t, _) => MysteryProps.PressPlate(plate, t)) },
    };

    /// <summary>A lever as long as a forearm in a stone mount, to be seen from across a room, for a type like "switch"; it tips down while its state "on" is true.</summary>
    public static EntityModel Lever(Color? stone = null, Color? knob = null) => new(_ => LeverModel(stone ?? Rock.Darkened(0.35f), knob ?? new Color(0.95f, 0.70f, 0.18f)))
    {
        Motions = new Motion[] { new("Lever", On, 0.3f, (lever, t, _) => lever.Rotation = new(Mathf.Lerp(-0.75f, 0.75f, t), 0, 0)) },
    };

    /// <summary>A cord between two pegs along the length of the type; it lies on the ground once the state "on" is true.</summary>
    public static EntityModel Wire(float height = 0.22f, Color? cord = null) => new(shape => WireModel(shape.Size.X, height, cord ?? Rope))
    {
        Motions = new Motion[] { new("Cord", On, 0.18f, (cord, t, _) => cord.Transform = new Transform3D(Basis.FromScale(new(1, 1 - 0.9f * t, 1)), new(0, 0.02f * t, 0))) },
    };

    /// <summary>A ball as large as its type, of rock with bands around it, so that one sees it turn.</summary>
    public static EntityModel Boulder(Color? stone = null) => new(shape => BoulderModel(shape.Size.Y / 2, stone ?? Rock));

    /// <summary>A dart one cell above the edge it is mounted on: in a wall it sticks out, on the ground it lies.</summary>
    public static EntityModel Dart(Color? feathers = null) => new(shape => DartModel(shape.Variant is true, feathers ?? new Color(0.80f, 0.20f, 0.16f)))
    {
        Variant = (e, _) => e.Placement is EntityPlacement.Cells or EntityPlacement.Held, HeldSize = 0.4f, HeldTurn = new(60, 0, 0), KeepsWall = false,
    };

    public static EntityModel Stone(Color? stone = null) => new(_ => StoneModel(stone ?? new Color(0.55f, 0.50f, 0.44f))) { HeldSize = 0.16f };

    /// <summary>A crossing of planks with a rope on both sides, for something flat in a gap: it reaches a little beyond its cells to both sides (X).</summary>
    public static EntityModel Planks(float beyond = 0.35f) => new(shape => PlanksModel(shape.Size.X / 2 + beyond, shape.Size.Z));

    /// <summary>Bars in an opening that rise into the lintel when it is open.</summary>
    public static EntityModel Portcullis() => new(PortcullisModel)
    {
        Motions = new Motion[] { new("Bars", Open, 0.9f, (bars, t, shape) => { bars.Position = new(0, t * (shape.Size.Y - 0.15f), 0); bars.Scale = new(1, Mathf.Max(1 - t, 0.08f), 1); }) },
    };

    private static Node3D LeverModel(Color stone, Color knob)
    {
        const float y = 0.85f;
        var b = new ModelBuilder();
        var rock = b.Paint(stone, 0.9f);
        b.Add(ModelKit.Box(rock, new(0.44f, 0.72f, 0.10f), 0.03f), new(0, y, 0.05f));
        b.Add(ModelKit.Box(b.Paint(stone.Darkened(0.6f), 1f), new(0.12f, 0.50f, 0.02f), 0.008f), new(0, y, 0.10f));
        var l = new ModelBuilder();
        l.Rod(l.Paint(Wood, 0.7f), Vector3.Zero, new(0, 0, 0.40f), 0.034f);
        l.Add(SoftMesh.Ball(l.Paint(knob, 0.35f), 0.085f, 0.085f, 0.085f), new(0, 0, 0.44f));
        var lever = l.Build("Lever");
        lever.Position = new(0, y, 0.07f);
        return Root("LeverMount", b.Build("Mount"), lever);
    }

    private static Node3D WireModel(float length, float height, Color cord)
    {
        var b = new ModelBuilder();
        var wood = b.Paint(Wood, 0.8f);
        float end = length / 2 - 0.10f;
        foreach (float x in new[] { -end, end }) b.Rod(wood, new(x, 0, 0), new(x, height + 0.10f, 0), 0.045f);
        var c = new ModelBuilder();
        // It sags a little.
        Curve(c, c.Paint(cord, 0.7f), 0.024f, new(-end, height, 0), new(-end / 2, height - 0.02f, 0), new(0, height - 0.03f, 0), new(end / 2, height - 0.02f, 0), new(end, height, 0));
        return Root("Wire", b.Build("Pegs"), c.Build("Cord"));
    }

    private static Node3D BoulderModel(float radius, Color color)
    {
        var b = new ModelBuilder();
        var rock = b.Paint(color, 0.95f);
        var middle = new Vector3(0, radius, 0);
        b.Add(SoftMesh.Ball(rock, radius * 0.98f, radius * 0.98f, radius * 0.98f, 28), middle);
        // Flat chips and dents all over it, and two carved bands crossing: without them one would not see it roll.
        var dice = new Random(11);
        for (int i = 0; i < 46; i++)
        {
            float y = 1 - 2 * (i + 0.5f) / 46, around = i * 2.399963f, r = Mathf.Sqrt(1 - y * y);
            var way = new Vector3(r * Mathf.Cos(around), y, r * Mathf.Sin(around));
            float size = radius * (0.16f + 0.13f * dice.NextSingle());
            var paint = b.Paint(i % 3 == 0 ? color.Darkened(0.16f) : i % 3 == 1 ? color.Lightened(0.08f) : color.Darkened(0.05f), 0.95f);
            b.Place(SoftMesh.Ball(paint, size, size * 0.30f, size * 0.85f, 9), new Transform3D(new Basis(new Quaternion(Vector3.Up, way)), middle + way * radius * 0.95f));
        }
        var band = b.Paint(color.Darkened(0.48f), 0.95f);
        b.Place(ModelKit.Ring(band, radius * 0.975f, radius * 0.07f), new Transform3D(Basis.FromScale(new(1, 1.6f, 1)), middle));
        b.Place(ModelKit.Ring(band, radius * 0.975f, radius * 0.07f), new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2) * Basis.FromScale(new(1, 1.6f, 1)), middle));
        return b.Build("Boulder");
    }

    private static Node3D DartModel(bool lies, Color feathers)
    {
        var b = new ModelBuilder();
        // Its front, +Z, is where it came from: the tip is a little inside the wall.
        float y = lies ? 0.04f : 0.5f, back = lies ? 0.28f : 0.52f, tip = back - 0.56f;
        b.Rod(b.Paint(Wood.Lightened(0.15f), 0.7f), new(0, y, tip + 0.08f), new(0, y, back), 0.014f, 6);
        b.Place(SoftMesh.Loft(b.Paint(Iron, 0.35f), new Ring[] { new(0, 0.030f, 0.030f), new(0.13f, 0.003f, 0.003f) }, 8, smoothing: 1), new Transform3D(new Basis(Vector3.Right, -Mathf.Pi / 2), new(0, y, tip + 0.10f)));
        for (int i = 0; i < 3; i++)
            b.Place(ModelKit.Box(b.Paint(feathers, 0.8f), new(0.012f, 0.075f, 0.16f), 0.004f), new Transform3D(new Basis(Vector3.Back, i * Mathf.Tau / 3), new Vector3(0, y, back - 0.08f) + Vector3.Up.Rotated(Vector3.Back, i * Mathf.Tau / 3) * 0.045f));
        return b.Build("Dart");
    }

    private static Node3D PlanksModel(float reach, float width)
    {
        var b = new ModelBuilder();
        int planks = Mathf.RoundToInt(width / 0.25f);
        for (int i = 0; i < planks; i++)
        {
            var wood = b.Paint(i % 2 == 0 ? Wood.Lightened(0.16f) : Wood.Lightened(0.05f), 0.8f);
            b.Add(ModelKit.Box(wood, new(2 * reach - 0.06f * (i % 3), 0.05f, width / planks - 0.03f), 0.008f), new(0, 0.03f, -width / 2 + width * (i + 0.5f) / planks));
        }
        var dark = b.Paint(Wood.Darkened(0.25f), 0.8f);
        var rope = b.Paint(Rope, 0.8f);
        float side = width / 2 - 0.06f, end = reach - 0.10f;
        foreach (float z in new[] { -side, side })
        {
            foreach (float x in new[] { -end, end }) b.Rod(dark, new(x, 0, z), new(x, 0.62f, z), 0.045f);
            Curve(b, rope, 0.022f, new(-end, 0.56f, z), new(-end / 2, 0.47f, z), new(0, 0.44f, z), new(end / 2, 0.47f, z), new(end, 0.56f, z));
        }
        return Root("Planks", b.Build("Deck"));
    }

    private static Node3D StoneModel(Color color)
    {
        var b = new ModelBuilder();
        b.Add(SoftMesh.Ball(b.Paint(color, 0.95f), 0.115f, 0.075f, 0.09f, 9), new(0, 0.07f, 0), new(4, 20, 6));
        b.Add(SoftMesh.Ball(b.Paint(color.Lightened(0.1f), 0.95f), 0.07f, 0.05f, 0.065f, 7), new(0.035f, 0.10f, 0.02f), new(10, 60, 14));
        return b.Build("Stone");
    }

    private static Node3D PortcullisModel(EntityShape shape)
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Iron, 0.45f);
        float width = shape.Size.X - 0.08f, height = Mathf.Min(shape.Size.Y, shape.Height) - 0.03f;
        int bars = Mathf.RoundToInt(width / 0.2f);
        for (int i = 0; i < bars; i++) b.Rod(iron, new(-width / 2 + width * (i + 0.5f) / bars, 0.02f, 0), new(-width / 2 + width * (i + 0.5f) / bars, height, 0), 0.026f, 8);
        for (float y = 0.35f; y < height; y += 0.6f) b.Add(ModelKit.Box(iron, new(width, 0.05f, 0.05f), 0.01f), new(0, y, 0));
        return Root("Portcullis", b.Build("Bars"));
    }
}
