using System;
using System.Collections.Generic;
using Godot;
using Sim;

public enum DoorKind { Panelled, Grand, Steel }

/// <summary>Colours and forms shared by the doors, windows, chests and fittings of a place.</summary>
public sealed record Furnishing(string Name)
{
    public DoorKind Door { get; init; }
    /// <summary>The leaf of a door.</summary>
    public Color Leaf { get; init; } = new(0.20f, 0.47f, 0.46f);
    /// <summary>Door and window frames.</summary>
    public Color Frame { get; init; } = new(0.95f, 0.90f, 0.79f);
    /// <summary>Handles, bands, keys and plates.</summary>
    public Color Metal { get; init; } = new(0.90f, 0.66f, 0.24f);
    /// <summary>Chests.</summary>
    public Color Body { get; init; } = new(0.62f, 0.38f, 0.20f);
    public Color Dark { get; init; } = new(0.17f, 0.14f, 0.14f);
    public Color Glass { get; init; } = new(0.66f, 0.85f, 0.95f, 0.38f);
    /// <summary>A lamp that is on.</summary>
    public Color Light { get; init; } = new(1f, 0.80f, 0.46f);

    public static readonly Furnishing Cosy = new("cosy");
    public static readonly Furnishing Museum = new("museum")
    {
        Door = DoorKind.Grand,
        Leaf = new(0.36f, 0.16f, 0.11f), Frame = new(0.80f, 0.76f, 0.69f), Metal = new(0.84f, 0.64f, 0.28f),
        Body = new(0.33f, 0.17f, 0.12f), Glass = new(0.72f, 0.86f, 0.84f, 0.36f), Light = new(1f, 0.88f, 0.66f),
    };
    public static readonly Furnishing Boiler = new("boiler")
    {
        Door = DoorKind.Steel,
        Leaf = new(0.38f, 0.45f, 0.42f), Frame = new(0.24f, 0.26f, 0.29f), Metal = new(0.70f, 0.42f, 0.24f),
        Body = new(0.44f, 0.31f, 0.25f), Dark = new(0.13f, 0.13f, 0.15f), Glass = new(0.80f, 0.80f, 0.62f, 0.42f), Light = new(1f, 0.62f, 0.30f),
    };
    public static readonly IReadOnlyList<Furnishing> All = new[] { Cosy, Museum, Boiler };
}

/// <summary>
/// Models of the things every game has. Those in an opening fill it between the thin walls beside it, and just as well
/// between solid blocks; how the origin lies is said at <see cref="EntityModel"/>.
/// </summary>
public static class EntityProps
{
    public const float LampEnergy = 0.9f;

    /// <summary>From the middle of the wall to the front of a door or window frame; a little proud of the wall.</summary>
    private const float FrameHalf = ChunkMesher.WallHalf + 0.035f;
    /// <summary>How far a frame reaches in from the ends of its cells. The posts of thin walls take up WallHalf of that.</summary>
    private const float FrameIn = ChunkMesher.WallHalf + 0.045f;
    /// <summary>How far it reaches out over the wall beside it.</summary>
    private const float FrameOut = 0.03f;
    private const float Leaf = 0.055f;

    /// <summary>Rounded boxes that end at the height where a building is cut open, with a dark cap like the walls have.</summary>
    private sealed class CutBuilder(ModelBuilder b, float height, bool cut)
    {
        /// <summary>Is a small part at this height still there?</summary>
        public bool Shows(float y) => !cut || y < height - 0.03f;

        public void Box(Color color, Vector3 from, Vector3 to, float corner = 0.015f, float roughness = 0.6f)
        {
            bool sliced = cut && to.Y > height;
            if (sliced) to.Y = height;
            if (to.Y - from.Y < 0.004f) return;
            b.Add(ModelKit.Box(b.Paint(color, roughness), to - from, corner), (from + to) / 2);
            if (!sliced) return;
            var size = to - from;
            // Light frames would keep a pale edge if they were only darkened as much as walls are.
            var cap = color.Darkened(0.65f).Lerp(new Color(0.20f, 0.13f, 0.12f), 0.65f);
            b.Add(ModelKit.Box(b.Paint(cap with { A = 1 }, 0.9f), new(size.X + 0.002f, 0.012f, size.Z + 0.002f), corner, 0.002f), new((from.X + to.X) / 2, height - 0.004f, (from.Z + to.Z) / 2));
        }
    }

    // ---- doors ----

    private static bool IsDouble(EntityShape shape) => shape.Size.X > 1.4f;

    /// <summary>
    /// A frame with one leaf, or two if it is wider than one cell. The leaves are the parts "LeafLow" and "LeafHigh", by the
    /// end they hang at, and lie across the opening until <see cref="SwingDoor"/> turns them.
    /// </summary>
    public static Node3D Door(EntityShape shape)
    {
        var s = shape.Style;
        float half = shape.Size.X / 2, top = shape.Size.Y;
        var root = new Node3D { Name = "Door" };

        var frame = new ModelBuilder();
        var cut = new CutBuilder(frame, shape.Height, shape.IsCut);
        foreach (float side in new[] { -1f, 1f })
        {
            float a = side * (half - FrameIn), c = side * (half + FrameOut);
            cut.Box(s.Frame, new(Mathf.Min(a, c), 0, -FrameHalf), new(Mathf.Max(a, c), top + 0.04f, FrameHalf));
        }
        cut.Box(s.Frame, new(-half - FrameOut, top - 0.10f, -FrameHalf), new(half + FrameOut, top + 0.04f, FrameHalf));
        cut.Box(s.Dark.Lerp(s.Frame, 0.35f), new(-half + FrameIn, 0, -FrameHalf + 0.02f), new(half - FrameIn, 0.018f, FrameHalf - 0.02f), 0.008f);
        if (s.Door == DoorKind.Grand)
        {
            // A cornice, and feet to the frame.
            cut.Box(s.Frame, new(-half - 0.07f, top + 0.03f, -FrameHalf - 0.045f), new(half + 0.07f, top + 0.12f, FrameHalf + 0.045f), 0.03f);
            foreach (float side in new[] { -1f, 1f })
            {
                float a = side * (half - FrameIn - 0.01f), c = side * (half + 0.05f);
                cut.Box(s.Frame, new(Mathf.Min(a, c), 0, -FrameHalf - 0.02f), new(Mathf.Max(a, c), 0.20f, FrameHalf + 0.02f));
            }
        }
        root.AddChild(frame.Build("Frame"));

        var hang = shape.Variant as DoorHang? ?? default;
        // Along the X axis of the model the ends may be the other way round than along the axis of the world.
        bool hingeRight = hang.HingeHigh == hang.AlongX, swingFront = hang.SwingHigh;
        float opening = shape.Size.X - 2 * FrameIn;
        // The leaf is on the side it opens to, so that it swings clear of the frame.
        float z = (swingFront ? 1 : -1) * (FrameHalf - Leaf / 2 - 0.03f);
        if (IsDouble(shape))
        {
            AddLeaf("LeafLow", false, opening / 2);
            AddLeaf("LeafHigh", true, opening / 2);
        }
        else AddLeaf(hingeRight ? "LeafHigh" : "LeafLow", hingeRight, opening);
        return root;

        void AddLeaf(string name, bool right, float width)
        {
            var leaf = BuildLeaf(shape, right ? -1 : 1, width - 0.012f, top - 0.115f);
            leaf.Name = name;
            leaf.Position = new((right ? 1 : -1) * (opening / 2 - Leaf / 2), 0.02f, z);
            root.AddChild(leaf);
        }
    }

    /// <summary>Turns a leaf about its hinges: 0 shut, 1 open.</summary>
    public static void SwingDoor(Node3D leaf, float open, EntityShape shape)
    {
        var hang = shape.Variant as DoorHang? ?? default;
        bool right = leaf.Name == "LeafHigh";
        leaf.Rotation = new(0, open * Mathf.Pi / 2 * (right == hang.SwingHigh ? 1 : -1), 0);
    }

    /// <summary>One leaf, running from its hinges at the origin along X in the direction given.</summary>
    private static Node3D BuildLeaf(EntityShape shape, int way, float width, float height)
    {
        var s = shape.Style;
        var b = new ModelBuilder();
        var cut = new CutBuilder(b, shape.Height - 0.02f, shape.IsCut);
        var color = shape.Tint ?? s.Leaf;
        const float half = Leaf / 2;
        void Box(Color c, float x0, float y0, float x1, float y1, float thick, float corner = 0.012f, float roughness = 0.6f)
        {
            float a = way * (x0 - half), d = way * (x1 - half);
            cut.Box(c, new(Mathf.Min(a, d), y0, -thick), new(Mathf.Max(a, d), y1, thick), corner, roughness);
        }

        Box(color, 0, 0, width, height, half);
        float knob = width - 0.085f, knobY = Mathf.Min(1.0f, height * 0.52f);
        var metal = b.Paint(s.Metal, 0.35f);
        switch (s.Door)
        {
            case DoorKind.Panelled:
                var panel = color.Lightened(0.16f);
                float split = height * 0.47f, middle = width / 2;
                foreach (var (y0, y1) in new[] { (0.14f, split - 0.06f), (split + 0.10f, height - 0.12f) })
                {
                    if (width < 0.5f) { Box(panel, 0.09f, y0, width - 0.09f, y1, half + 0.014f, 0.01f); continue; }
                    Box(panel, 0.085f, y0, middle - 0.035f, y1, half + 0.014f, 0.01f);
                    Box(panel, middle + 0.035f, y0, width - 0.085f, y1, half + 0.014f, 0.01f);
                }
                if (cut.Shows(knobY))
                    foreach (float z in new[] { -1f, 1f })
                    {
                        b.Add(ModelKit.Disc(metal, 0.042f, 0.02f), new(way * (knob - half), knobY, z * (half + 0.012f)), new(90, 0, 0));
                        b.Rod(metal, new(way * (knob - half), knobY, z * half), new(way * (knob - half), knobY, z * (half + 0.06f)), 0.014f);
                        b.Add(SoftMesh.Ball(metal, 0.040f, 0.040f, 0.032f), new(way * (knob - half), knobY, z * (half + 0.075f)));
                    }
                break;

            case DoorKind.Grand:
                // Panels set off by thin metal lines, a kick plate and a tall pull handle.
                foreach (var (y0, y1) in new[] { (0.26f, height * 0.46f), (height * 0.46f + 0.09f, height - 0.11f) })
                {
                    Box(s.Metal, 0.085f, y0, width - 0.085f, y1, half + 0.007f, 0.006f, 0.35f);
                    Box(color.Lightened(0.07f), 0.105f, y0 + 0.02f, width - 0.105f, y1 - 0.02f, half + 0.014f, 0.008f);
                }
                Box(s.Metal, 0.05f, 0.04f, width - 0.05f, 0.18f, half + 0.007f, 0.006f, 0.35f);
                if (cut.Shows(knobY + 0.2f))
                    foreach (float z in new[] { -1f, 1f })
                    {
                        float x = way * (width - 0.055f - half), out_ = z * (half + 0.055f);
                        b.Rod(metal, new(x, knobY - 0.17f, out_), new(x, knobY + 0.22f, out_), 0.016f);
                        foreach (float y in new[] { knobY - 0.13f, knobY + 0.18f }) b.Rod(metal, new(x, y, z * half), new(x, y, out_), 0.012f);
                    }
                break;

            case DoorKind.Steel:
                // Plate with a rim, two ribs, rivets, a round window and a big lever.
                var rim = color.Darkened(0.22f);
                foreach (var (y0, y1) in new[] { (0f, 0.09f), (height * 0.34f, height * 0.34f + 0.07f), (height * 0.62f, height * 0.62f + 0.07f), (height - 0.09f, height) })
                    Box(rim, 0, y0, width, y1, half + 0.012f);
                Box(rim, 0, 0, 0.07f, height, half + 0.012f);
                Box(rim, width - 0.07f, 0, width, height, half + 0.012f);
                var rivet = b.Paint(s.Frame.Lightened(0.25f), 0.4f);
                for (float y = 0.045f; y < height; y += (height - 0.09f) / 8)
                    if (cut.Shows(y))
                        foreach (float x in new[] { 0.035f, width - 0.035f })
                            b.Add(ModelKit.Disc(rivet, 0.014f, Leaf + 0.045f, 0.008f, 8), new(way * (x - half), y, 0), new(90, 0, 0));
                float eye = height * 0.82f;
                if (cut.Shows(eye + 0.1f))
                {
                    b.Add(ModelKit.Disc(b.Paint(s.Metal, 0.35f), 0.105f, Leaf + 0.04f, 0.012f, 20), new(way * (width / 2 - half), eye, 0), new(90, 0, 0));
                    b.Add(ModelKit.Disc(b.Paint(s.Glass with { A = 1 }, 0.25f, 0.25f), 0.075f, Leaf + 0.05f, 0.008f, 20), new(way * (width / 2 - half), eye, 0), new(90, 0, 0));
                }
                if (cut.Shows(knobY + 0.1f))
                    foreach (float z in new[] { -1f, 1f })
                    {
                        float x = way * (width - 0.10f - half), out_ = z * (half + 0.06f);
                        b.Rod(metal, new(x, knobY, z * half), new(x, knobY, out_), 0.022f);
                        b.Rod(metal, new(x, knobY, out_), new(x - way * 0.19f, knobY + 0.05f, out_), 0.018f);
                    }
                break;
        }
        // Hinges.
        foreach (float y in new[] { 0.22f, height - 0.22f })
            if (cut.Shows(y + 0.05f)) b.Rod(metal, new(0, y - 0.05f, 0), new(0, y + 0.05f, 0), half + 0.006f);
        return b.Build("Leaf");
    }

    // ---- windows ----

    private const float SillTop = 0.075f, WindowTop = 0.085f, Bar = 0.05f;

    /// <summary>How far up the lower half of a window slides.</summary>
    public static float SashTravel(EntityShape shape) => (shape.Size.Y - SillTop - WindowTop) / 2 - Bar;

    /// <summary>A window in two halves of which the lower one, the part "Sash", slides up in front of the other.</summary>
    public static Node3D Window(EntityShape shape)
    {
        var s = shape.Style;
        float half = shape.Size.X / 2, top = shape.Size.Y;
        var frameColor = shape.Tint ?? s.Frame;
        var root = new Node3D { Name = "Window" };
        var fixedPart = new ModelBuilder();
        var cut = new CutBuilder(fixedPart, shape.Height, shape.IsCut);
        foreach (float side in new[] { -1f, 1f })
        {
            float a = side * (half - FrameIn), c = side * (half + FrameOut);
            cut.Box(frameColor, new(Mathf.Min(a, c), 0, -FrameHalf), new(Mathf.Max(a, c), top + 0.03f, FrameHalf));
        }
        cut.Box(frameColor, new(-half - FrameOut, top - WindowTop, -FrameHalf), new(half + FrameOut, top + 0.03f, FrameHalf));
        // The sill sticks out on both sides.
        cut.Box(frameColor, new(-half - 0.05f, -0.03f, -FrameHalf - 0.055f), new(half + 0.05f, SillTop - 0.03f, FrameHalf + 0.055f), 0.02f);
        cut.Box(frameColor, new(-half + FrameIn, 0, -0.07f), new(half - FrameIn, SillTop, 0.07f));

        float middle = (SillTop + top - WindowTop) / 2;
        Sash(fixedPart, cut, middle - Bar / 2, top - WindowTop, -0.032f);
        root.AddChild(fixedPart.Build("Frame"));

        var lower = new ModelBuilder();
        Sash(lower, new CutBuilder(lower, shape.Height, shape.IsCut), SillTop, middle + Bar / 2, 0.032f);
        root.AddChild(lower.Build("Sash"));
        return root;

        void Sash(ModelBuilder b, CutBuilder c, float y0, float y1, float z)
        {
            float x = half - FrameIn + 0.005f;
            const float t = 0.024f;
            // Steel windows have thinner, darker bars than wooden ones.
            var color = s.Door == DoorKind.Steel ? frameColor.Lightened(0.12f) : frameColor;
            c.Box(color, new(-x, y0, z - t), new(x, y0 + Bar, z + t), 0.01f);
            c.Box(color, new(-x, y1 - Bar, z - t), new(x, y1, z + t), 0.01f);
            c.Box(color, new(-x, y0, z - t), new(-x + Bar, y1, z + t), 0.01f);
            c.Box(color, new(x - Bar, y0, z - t), new(x, y1, z + t), 0.01f);
            int panes = Math.Max(2, Mathf.RoundToInt(2 * x / 0.36f));
            for (int i = 1; i < panes; i++)
            {
                float at = -x + 2 * x * i / panes;
                c.Box(color, new(at - 0.014f, y0, z - 0.017f), new(at + 0.014f, y1, z + 0.017f), 0.006f);
            }
            float glassTop = shape.IsCut ? Mathf.Min(y1 - Bar / 2, shape.Height - 0.01f) : y1 - Bar / 2;
            if (glassTop > y0 + Bar)
                b.Add(ModelKit.Box(b.Paint(s.Glass, 0.12f), new(2 * x - Bar, glassTop - y0 - Bar / 2, 0.012f), 0.004f), new(0, (y0 + Bar / 2 + glassTop) / 2, z));
        }
    }

    // ---- chests ----

    /// <summary>
    /// A chest with a rounded lid, the part "Lid", which turns about its back edge. The part "Padlock" hangs in front.
    /// </summary>
    public static Node3D Chest(EntityShape shape)
    {
        var s = shape.Style;
        float w = shape.Size.X - 0.16f, d = Mathf.Min(shape.Size.Z * 0.60f, 0.9f), h = shape.Size.Y * 0.40f, rise = shape.Size.Y * 0.19f;
        const float wall = 0.045f;
        var wood = shape.Tint ?? s.Body;
        var root = new Node3D { Name = "Chest" };

        var b = new ModelBuilder();
        var paint = b.Paint(wood, 0.7f);
        var metal = b.Paint(s.Metal, 0.38f);
        var dark = b.Paint(wood.Darkened(0.72f), 0.95f);
        var line = b.Paint(wood.Darkened(0.35f), 0.8f);
        b.Add(ModelKit.Box(line, new(w - 0.02f, 0.05f, d - 0.02f), 0.02f), new(0, 0.025f, 0));
        foreach (float z in new[] { -1f, 1f }) b.Add(ModelKit.Box(paint, new(w, h - 0.03f, wall), 0.018f), new(0, h / 2 + 0.015f, z * (d - wall) / 2));
        foreach (float x in new[] { -1f, 1f }) b.Add(ModelKit.Box(paint, new(wall, h - 0.03f, d - 0.01f), 0.018f), new(x * (w - wall) / 2, h / 2 + 0.015f, 0));
        b.Add(ModelKit.Box(dark, new(w - wall, 0.03f, d - wall), 0.005f), new(0, h * 0.45f, 0));
        // Gaps between the boards.
        for (int i = 1; i < 3; i++) b.Add(ModelKit.Box(line, new(w - 0.03f, 0.010f, d + 0.004f), 0.01f, 0.002f), new(0, 0.03f + (h - 0.03f) * i / 3, 0));
        int bands = Math.Max(2, Mathf.RoundToInt(w / 0.4f));
        float Band(int i) => -w / 2 + 0.13f + (w - 0.26f) * i / (bands - 1);
        for (int i = 0; i < bands; i++)
        {
            foreach (float z in new[] { -1f, 1f }) b.Add(ModelKit.Box(metal, new(0.065f, h, 0.022f), 0.008f), new(Band(i), h / 2 + 0.002f, z * (d / 2)));
        }
        foreach (float x in new[] { -1f, 1f }) b.Rod(metal, new(x * (w / 2 + 0.03f), h * 0.62f, -0.08f), new(x * (w / 2 + 0.03f), h * 0.62f, 0.08f), 0.016f);
        b.Add(ModelKit.Box(metal, new(0.13f, 0.13f, 0.03f), 0.015f), new(0, h - 0.085f, d / 2 + 0.004f));
        b.Add(ModelKit.Disc(b.Paint(s.Dark), 0.017f, 0.045f, 0.004f, 10), new(0, h - 0.085f, d / 2 + 0.004f), new(90, 0, 0));
        root.AddChild(b.Build("Box"));

        var l = new ModelBuilder();
        var lidPaint = l.Paint(wood.Lightened(0.05f), 0.7f);
        var lidMetal = l.Paint(s.Metal, 0.38f);
        l.Add(Vault(lidPaint, w + 0.015f, d + 0.015f, rise), new(0, 0, d / 2));
        for (int i = 0; i < bands; i++) l.Add(Vault(lidMetal, 0.065f, d + 0.04f, rise + 0.013f), new(Band(i), -0.001f, d / 2));
        l.Add(ModelKit.Box(l.Paint(wood.Darkened(0.72f), 0.95f), new(w - 2 * wall, 0.012f, d - 2 * wall), 0.004f), new(0, -0.002f, d / 2));
        l.Add(ModelKit.Box(lidMetal, new(0.075f, 0.12f, 0.028f), 0.012f), new(0, -0.01f, d + 0.022f));
        var lid = l.Build("Lid");
        lid.Position = new(0, h + 0.004f, -d / 2);
        root.AddChild(lid);

        var p = new ModelBuilder();
        var iron = p.Paint(s.Dark.Lightened(0.25f), 0.35f);
        p.Add(ModelKit.Box(p.Paint(s.Metal.Lightened(0.15f), 0.3f), new(0.13f, 0.11f, 0.05f), 0.02f), new(0, -0.10f, 0));
        p.Add(ModelKit.Ring(iron, 0.040f, 0.020f), new(0, -0.045f, 0), new(90, 0, 0));
        p.Add(ModelKit.Disc(iron, 0.014f, 0.056f, 0.003f, 8), new(0, -0.10f, 0), new(90, 0, 0));
        var padlock = p.Build("Padlock");
        padlock.Position = new(0, h - 0.045f, d / 2 + 0.058f);
        root.AddChild(padlock);
        return root;
    }

    /// <summary>A low vault of a given width lying along X, flat below, with its base around the origin.</summary>
    private static ArrayMesh Vault(Material material, float width, float depth, float rise)
    {
        const int steps = 12;
        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        var indices = new List<int>();
        Vector2 At(int i)
        {
            // Somewhat squarer than a half oval, with short upright sides.
            float angle = Mathf.Pi * i / steps, c = Mathf.Cos(angle), s = Mathf.Sin(angle);
            return new(Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), 0.75f) * depth / 2, Mathf.Pow(Mathf.Max(s, 0), 0.75f) * rise);
        }
        void Triangle(int a, int c, int d) => indices.AddRange(new[] { a, c, d });
        for (int i = 0; i <= steps; i++)
        {
            Vector2 p = At(i), before = At(Math.Max(i - 1, 0)), after = At(Math.Min(i + 1, steps));
            var along = after - before; // from the front over the top to the back
            var n = new Vector3(0, -along.X, along.Y).Normalized();
            foreach (float x in new[] { -width / 2, width / 2 })
            {
                points.Add(new(x, p.Y, p.X));
                normals.Add(n);
            }
            if (i == 0) continue;
            int k = i * 2;
            Triangle(k - 2, k, k - 1);
            Triangle(k - 1, k, k + 1);
        }
        foreach (float side in new[] { -1f, 1f })
        {
            int first = points.Count;
            for (int i = 0; i <= steps; i++)
            {
                points.Add(new(side * width / 2, At(i).Y, At(i).X));
                normals.Add(new(side, 0, 0));
                if (i < 2) continue;
                if (side > 0) Triangle(first, first + i - 1, first + i);
                else Triangle(first, first + i, first + i - 1);
            }
        }
        int under = points.Count;
        foreach (var (x, z) in new[] { (-1f, -1f), (1f, -1f), (1f, 1f), (-1f, 1f) })
        {
            points.Add(new(x * width / 2, 0, z * depth / 2));
            normals.Add(Vector3.Down);
        }
        Triangle(under, under + 2, under + 1);
        Triangle(under, under + 3, under + 2);

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = points.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, material);
        return mesh;
    }

    // ---- small things ----

    /// <summary>A key lying on the ground, 0.36 long and larger than life so that it can be found. The bow is on the -X side.</summary>
    public static Node3D Key(EntityShape shape)
    {
        var b = new ModelBuilder();
        var metal = b.Paint(shape.Tint ?? shape.Style.Metal, 0.32f);
        const float y = 0.026f;
        for (int i = 0; i < 3; i++)
        {
            // Three rings make a clover.
            float angle = Mathf.Tau * i / 3 + Mathf.Pi;
            b.Add(ModelKit.Ring(metal, 0.042f, 0.022f), new(-0.115f + 0.040f * Mathf.Cos(angle), y, 0.040f * Mathf.Sin(angle)));
        }
        b.Rod(metal, new(-0.075f, y, 0), new(0.18f, y, 0), 0.016f);
        b.Rod(metal, new(-0.055f, y, 0), new(-0.030f, y, 0), 0.026f);
        b.Add(ModelKit.Box(metal, new(0.030f, 0.024f, 0.080f), 0.006f), new(0.160f, y, 0.045f));
        b.Add(ModelKit.Box(metal, new(0.024f, 0.024f, 0.058f), 0.006f), new(0.110f, y, 0.035f));
        return b.Build("Key");
    }

    /// <summary>A lever on a plate; the part "Lever" points up when on, and "Lit" is the little lamp above it when it glows.</summary>
    public static Node3D Switch(EntityShape shape)
    {
        var s = shape.Style;
        var root = new Node3D { Name = "Switch" };
        // At hand height if it is on the upper of the two cells a person takes up.
        float y = shape.Flat ? shape.Size.Y / 2 : Mathf.Min(0.32f, shape.Size.Y / 2);
        var b = new ModelBuilder();
        var plate = b.Paint(shape.Tint ?? (s.Door == DoorKind.Steel ? s.Leaf : s.Frame), 0.5f);
        var metal = b.Paint(s.Metal, 0.35f);
        b.Add(ModelKit.Box(metal, new(0.25f, 0.37f, 0.03f), 0.012f), new(0, y, 0.015f));
        b.Add(ModelKit.Box(plate, new(0.21f, 0.33f, 0.05f), 0.02f), new(0, y, 0.025f));
        b.Add(ModelKit.Box(b.Paint(s.Dark), new(0.055f, 0.17f, 0.012f), 0.005f), new(0, y - 0.035f, 0.049f));
        b.Add(ModelKit.Disc(b.Paint(s.Dark), 0.030f, 0.02f, 0.006f, 14), new(0, y + 0.112f, 0.050f), new(90, 0, 0));
        b.Add(SoftMesh.Ball(b.Paint(new Color(0.45f, 0.16f, 0.13f), 0.4f), 0.021f, 0.021f, 0.016f), new(0, y + 0.112f, 0.060f));
        root.AddChild(b.Build("Plate"));

        var l = new ModelBuilder();
        l.Rod(l.Paint(s.Metal, 0.35f), Vector3.Zero, new(0, 0, 0.13f), 0.017f);
        l.Add(SoftMesh.Ball(l.Paint(new Color(0.80f, 0.20f, 0.14f), 0.4f), 0.034f, 0.034f, 0.034f), new(0, 0, 0.145f));
        var lever = l.Build("Lever");
        lever.Position = new(0, y - 0.035f, 0.045f);
        root.AddChild(lever);

        var g = new ModelBuilder();
        g.Add(SoftMesh.Ball(g.Paint(new Color(0.45f, 1f, 0.42f), 0.4f, 1.6f), 0.024f, 0.024f, 0.019f));
        var lit = g.Build("Lit");
        lit.Position = new(0, y + 0.112f, 0.061f);
        root.AddChild(lit);
        return root;
    }

    /// <summary>A globe on a bracket. "Lit" is the globe when it glows, "Light" the light it gives.</summary>
    public static Node3D Lamp(EntityShape shape)
    {
        var s = shape.Style;
        var root = new Node3D { Name = "Lamp" };
        float y = shape.Size.Y / 2;
        // On a wall the globe stands on an arm; on a floor or ceiling it sits on a short rod.
        var globe = shape.Flat ? new Vector3(0, y, 0.22f) : new Vector3(0, y + 0.10f, 0.17f);
        var b = new ModelBuilder();
        var metal = b.Paint(s.Metal, 0.35f);
        b.Add(ModelKit.Disc(metal, 0.075f, 0.03f, 0.012f), new(0, y, 0.015f), new(90, 0, 0));
        if (shape.Flat) b.Rod(metal, new(0, y, 0), globe, 0.016f);
        else
        {
            b.Rod(metal, new(0, y, 0.01f), new(0, y - 0.03f, 0.17f), 0.014f);
            b.Rod(metal, new(0, y - 0.03f, 0.17f), globe, 0.014f);
            b.Add(ModelKit.Disc(metal, 0.055f, 0.025f, 0.01f), globe + new Vector3(0, -0.085f, 0));
        }
        b.Add(SoftMesh.Ball(b.Paint((shape.Tint ?? s.Light).Lerp(new Color(0.75f, 0.75f, 0.75f), 0.6f), 0.3f), 0.093f, 0.098f, 0.093f, 16), globe);
        root.AddChild(b.Build("Bracket"));

        var color = shape.Tint ?? s.Light;
        var g = new ModelBuilder();
        g.Add(SoftMesh.Ball(g.Paint(color, 0.4f, 1.7f), 0.097f, 0.102f, 0.097f, 16));
        var lit = g.Build("Lit");
        lit.Position = globe;
        root.AddChild(lit);
        root.AddChild(new OmniLight3D
        {
            Name = "Light", Position = globe + new Vector3(0, 0, 0.12f), LightColor = color, LightEnergy = LampEnergy,
            OmniRange = Mathf.Clamp(shape.Def.LightRadius * 0.7f, 2f, 9f),
        });
        return root;
    }

    /// <summary>A plain box of the right size with the name of the type on it, for types that have no model yet.</summary>
    public static Node3D Fallback(EntityShape shape)
    {
        var b = new ModelBuilder();
        var size = shape.Size;
        var color = shape.Tint ?? new Color(0.64f, 0.63f, 0.68f);
        bool onFace = shape.Def.FaceMounted;
        var box = onFace ? new Vector3(size.X - 0.14f, size.Y - 0.14f, 0.06f) : size - new Vector3(0.16f, 0.10f, 0.16f);
        var middle = new Vector3(0, onFace ? size.Y / 2 : box.Y / 2, onFace ? 0.03f : 0);
        b.Add(ModelKit.Box(b.Paint(color, 0.8f), box, onFace ? 0.03f : 0.09f), middle);
        if (!onFace) b.Add(ModelKit.Box(b.Paint(color.Lightened(0.14f), 0.8f), new(box.X * 0.86f, 0.03f, box.Z * 0.86f), 0.07f, 0.012f), middle + new Vector3(0, box.Y / 2, 0));

        // The name on the front, as large as fits.
        string name = shape.Def.Name;
        var ink = b.Paint(color.Darkened(0.62f), 0.8f);
        float letters = Mathf.Min(0.20f, box.X * 0.84f / Mathf.Max(name.Length * 0.72f, 1));
        b.Add(ModelKit.Text(ink, name, letters), middle + new Vector3(0, 0, box.Z / 2 + 0.005f));
        return b.Build("Fallback");
    }
}
