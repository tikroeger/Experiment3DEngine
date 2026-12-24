using System;
using Godot;
using static PropKit;

/// <summary>What is painted on a <see cref="MuseumProps.Painting"/>.</summary>
public enum Motif { Hills, Sea, Portrait, Shapes }

/// <summary>
/// Things that stand and hang in a museum, and what people come to steal from it. Every model has
/// its origin on the ground in the middle of its footprint unless noted, and faces +Z like a
/// <see cref="CharacterModel"/>. Sizes are in metres. Parts that can move are child nodes with the
/// name given; everything else is a single mesh.
/// </summary>
public static class MuseumProps
{
    private static readonly Color Marble = new(0.90f, 0.88f, 0.84f), Stone = new(0.66f, 0.63f, 0.58f), Dark = new(0.13f, 0.13f, 0.16f);
    private static readonly Color Wood = new(0.42f, 0.24f, 0.14f), PaleWood = new(0.76f, 0.56f, 0.34f), Bone = new(0.90f, 0.84f, 0.70f);
    private static readonly Color Gold = new(0.95f, 0.69f, 0.18f), Brass = new(0.80f, 0.60f, 0.26f), Steel = new(0.66f, 0.70f, 0.76f);
    private static readonly Color Velvet = new(0.58f, 0.07f, 0.13f), Lapis = new(0.10f, 0.24f, 0.58f), Cream = new(0.95f, 0.90f, 0.78f);
    private static readonly Color Skin = new(0.90f, 0.70f, 0.55f), Glass = new(0.70f, 0.88f, 0.95f, 0.24f);

    /// <summary>Adds the models that open: the entity types "display_case" (one cell) and "sarcophagus" (one by two along Z).</summary>
    public static void Register(EntityModels models)
    {
        static float Open(Sim.Entity e) => e.IsOpen ? 1 : 0;
        models.Register("display_case", new(shape => DisplayCase(shape.Style.Body, shape.Tint, shape.Style.Metal))
        {
            Motions = new Motion[] { new("Lid", Open, 0.7f, (lid, t, _) => OpenDisplayCase(lid, t)) },
        });
        models.Register("sarcophagus", new(shape => Sarcophagus(paint: shape.Tint))
        {
            Motions = new Motion[] { new("Lid", Open, 1.6f, (lid, t, _) => OpenSarcophagus(lid, t)) },
        });
    }

    /// <summary>Height of the cushion in a <see cref="DisplayCase"/>: put the exhibit here.</summary>
    public const float CushionTop = 1.06f;

    /// <summary>
    /// A cabinet for one cell with a glass cover, 1.66 high. The cover is the part "Lid", see <see cref="OpenDisplayCase"/>.
    /// </summary>
    public static Node3D DisplayCase(Color? wood = null, Color? cushion = null, Color? metal = null)
    {
        var b = new ModelBuilder();
        var body = b.Paint(wood ?? Wood, 0.5f);
        var panel = b.Paint((wood ?? Wood).Lightened(0.12f), 0.5f);
        var brass = b.Paint(metal ?? Brass, 0.35f);
        b.Add(ModelKit.Box(b.Paint(Dark), new(0.80f, 0.10f, 0.80f), 0.02f), new(0, 0.05f, 0));
        b.Add(ModelKit.Box(body, new(0.82f, 0.82f, 0.82f), 0.03f), new(0, 0.50f, 0));
        for (int side = 0; side < 4; side++)
            b.Add(ModelKit.Box(panel, new(0.60f, 0.56f, 0.03f), 0.02f), new Vector3(0, 0.50f, 0.41f).Rotated(Vector3.Up, side * Mathf.Pi / 2), new(0, side * 90, 0));
        b.Add(ModelKit.Box(body, new(0.92f, 0.10f, 0.92f), 0.04f), new(0, 0.95f, 0));
        b.Add(ModelKit.Box(b.Paint(cushion ?? Velvet, 0.95f), new(0.68f, 0.08f, 0.68f), 0.08f, 0.03f), new(0, 1.02f, 0));
        b.Add(ModelKit.Box(brass, new(0.26f, 0.10f, 0.03f), 0.01f), new(0, 0.62f, 0.425f));
        var root = Root("DisplayCase", b.Build("Cabinet"));

        const float half = 0.40f, height = 0.64f;
        var lid = new ModelBuilder();
        var edge = lid.Paint(metal ?? Brass, 0.35f);
        lid.Add(ModelKit.Box(lid.Paint(Glass, 0.05f), new(2 * half, height, 2 * half), 0.01f), new(0, height / 2, half));
        foreach (float y in new[] { 0.012f, height })
            for (int side = 0; side < 4; side++)
                lid.Rod(edge, Corner(side, y), Corner(side + 1, y), 0.016f, 6);
        for (int side = 0; side < 4; side++) lid.Rod(edge, Corner(side, 0), Corner(side, height), 0.016f, 6);
        var cover = lid.Build("Lid");
        cover.Position = new Vector3(0, 1.0f, -half);
        root.AddChild(cover);
        return root;

        Vector3 Corner(int i, float y) => new(i % 4 is 0 or 3 ? half : -half, y, i % 4 < 2 ? 2 * half : 0);
    }

    /// <summary>Swings the cover up about its back edge: 0 shut, 1 open.</summary>
    public static void OpenDisplayCase(Node3D lid, float open) => lid.Rotation = new Vector3(-1.25f * open, 0, 0);

    /// <summary>A stone block to put something on, for one cell.</summary>
    public static Node3D Plinth(float height = 1f, Color? stone = null)
    {
        var b = new ModelBuilder();
        var marble = b.Paint(stone ?? Marble, 0.5f);
        b.Add(ModelKit.Box(marble, new(0.72f, 0.14f, 0.72f), 0.03f), new(0, 0.07f, 0));
        b.Add(ModelKit.Box(marble, new(0.54f, height - 0.2f, 0.54f), 0.02f), new(0, height / 2, 0));
        b.Add(ModelKit.Box(marble, new(0.68f, 0.10f, 0.68f), 0.03f), new(0, height - 0.05f, 0));
        b.Add(ModelKit.Box(b.Paint(Brass, 0.35f), new(0.24f, 0.10f, 0.02f), 0.01f), new(0, height * 0.62f, 0.275f));
        return b.Build("Plinth");
    }

    /// <summary>Head and shoulders of somebody important, 0.72 high; belongs on a <see cref="Plinth"/>.</summary>
    public static Node3D Bust(Color? stone = null)
    {
        var b = new ModelBuilder();
        var marble = b.Paint(stone ?? Marble, 0.6f);
        b.Add(ModelKit.Disc(b.Paint(Dark, 0.4f), 0.13f, 0.06f, 0.02f), new(0, 0.03f, 0));
        b.Add(SoftMesh.Loft(marble, new Ring[]
        {
            new(0.05f, 0.09f, 0.09f), new(0.14f, 0.11f, 0.09f), new(0.24f, 0.25f, 0.13f), new(0.33f, 0.25f, 0.13f),
            new(0.40f, 0.11f, 0.09f), new(0.47f, 0.075f, 0.08f), new(0.54f, 0.07f, 0.08f),
        }, 18, 2.3f));
        b.Add(SoftMesh.Ball(marble, 0.115f, 0.145f, 0.125f, 16), new(0, 0.575f, 0.01f));
        b.Add(SoftMesh.Ball(marble, 0.020f, 0.040f, 0.032f, 8), new(0, 0.565f, 0.135f));
        foreach (float x in new[] { -1f, 1f })
        {
            b.Add(SoftMesh.Ball(marble, 0.035f, 0.013f, 0.03f, 8), new(x * 0.045f, 0.612f, 0.110f));
            b.Add(SoftMesh.Ball(marble, 0.02f, 0.035f, 0.025f, 8), new(x * 0.115f, 0.565f, 0));
        }
        // Curls in three rings over the back of the head, and a beard.
        for (int row = 0; row < 3; row++)
        for (int i = 0; i < 9; i++)
        {
            float angle = Mathf.Pi * (i / 8f) + Mathf.Pi, r = 0.115f - row * 0.03f;
            b.Add(SoftMesh.Ball(marble, 0.038f, 0.038f, 0.038f, 8), new(r * Mathf.Cos(angle), 0.63f + row * 0.035f, r * Mathf.Sin(angle) + 0.03f));
        }
        foreach (var (x, y) in new[] { (-0.045f, 0.49f), (0.045f, 0.49f), (0f, 0.47f), (0f, 0.445f) })
            b.Add(SoftMesh.Ball(marble, 0.04f, 0.04f, 0.035f, 8), new(x, y, 0.085f));
        return b.Build("Bust");
    }

    /// <summary>A two-handled clay vase, 0.72 high.</summary>
    public static Node3D Vase(Color? clay = null, Color? pattern = null)
    {
        var b = new ModelBuilder();
        var body = b.Paint(clay ?? new Color(0.80f, 0.40f, 0.20f), 0.6f);
        var dark = b.Paint(pattern ?? Dark, 0.5f);
        var outline = new Ring[]
        {
            new(0, 0.11f, 0.11f), new(0.04f, 0.09f, 0.09f), new(0.14f, 0.17f, 0.17f), new(0.32f, 0.235f, 0.235f), new(0.46f, 0.20f, 0.20f),
            new(0.55f, 0.085f, 0.085f), new(0.65f, 0.075f, 0.075f), new(0.71f, 0.125f, 0.125f), new(0.72f, 0.12f, 0.12f),
        };
        b.Add(SoftMesh.Loft(body, outline, 24));
        b.Add(ModelKit.Disc(dark, 0.10f, 0.01f, 0.002f), new(0, 0.722f, 0));
        foreach (var (y, h) in new[] { (0.02f, 0.03f), (0.20f, 0.03f), (0.43f, 0.03f) }) Belt(y, h);
        for (int i = 0; i < 12; i++) // a zigzag around the widest part
        {
            float a = Mathf.Tau * i / 12, c = a + Mathf.Tau / 24, d = a + Mathf.Tau / 12;
            b.Rod(dark, Around(a, 0.27f), Around(c, 0.37f), 0.011f, 4);
            b.Rod(dark, Around(c, 0.37f), Around(d, 0.27f), 0.011f, 4);
        }
        foreach (float x in new[] { -1f, 1f })
            Curve(b, dark, 0.022f, new(x * 0.07f, 0.63f, 0), new(x * 0.17f, 0.655f, 0), new(x * 0.235f, 0.58f, 0), new(x * 0.225f, 0.47f, 0), new(x * 0.175f, 0.43f, 0));
        return b.Build("Vase");

        Vector3 Around(float angle, float y) => new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * (RadiusAt(outline, y) + 0.012f) + Vector3.Up * y;
        void Belt(float y, float h) => b.Add(SoftMesh.Loft(dark, new Ring[]
        {
            new(y, RadiusAt(outline, y) + 0.008f, RadiusAt(outline, y) + 0.008f), new(y + h, RadiusAt(outline, y + h) + 0.008f, RadiusAt(outline, y + h) + 0.008f),
        }, 24, smoothing: 1));
    }

    /// <summary>A picture in a golden frame. The origin is at the middle of its lower edge, on the surface of the wall behind it.</summary>
    /// <param name="width">Outside of the frame; so is the height.</param>
    public static Node3D Painting(float width = 1.4f, float height = 1.1f, Motif motif = Motif.Hills, Color? frame = null)
    {
        var b = new ModelBuilder();
        var gold = b.Paint(frame ?? Gold, 0.4f);
        const float bar = 0.09f;
        foreach (float side in new[] { -1f, 1f })
        {
            b.Add(ModelKit.Box(gold, new(width, bar, 0.08f), 0.025f), new(0, height / 2 + side * (height - bar) / 2, 0.04f));
            b.Add(ModelKit.Box(gold, new(bar, height, 0.08f), 0.025f), new(side * (width - bar) / 2, height / 2, 0.04f));
            foreach (float y in new[] { bar / 2, height - bar / 2 })
                b.Add(SoftMesh.Ball(gold, 0.065f, 0.065f, 0.035f, 10), new(side * (width - bar) / 2, y, 0.075f));
        }

        // The picture is built from thin flat pieces, each a little in front of the one before; what hangs over is hidden by the frame.
        float w = width - 2 * bar, h = height - 2 * bar;
        int layer = 0;
        Material Colour(float r, float g, float bl) => b.Paint(new Color(r, g, bl), 0.9f);
        void Patch(Material paint, float x, float y, float pw, float ph) // all from 0 to 1, from the lower left
        {
            x -= pw / 2; y -= ph / 2;
            float x0 = Mathf.Max(x, 0), x1 = Mathf.Min(x + pw, 1), y0 = Mathf.Max(y, 0), y1 = Mathf.Min(y + ph, 1);
            b.Add(ModelKit.Box(paint, new((x1 - x0) * w, (y1 - y0) * h, 0.004f), 0.001f), new(((x0 + x1) / 2 - 0.5f) * w, bar + (y0 + y1) / 2 * h, 0.02f + 0.003f * layer++));
        }
        void Oval(Material paint, float x, float y, float rx, float ry) => // from 0 to 1 as well, but must stay inside
            b.Add(SoftMesh.Ball(paint, rx * w, ry * h, 0.006f, 16), new((x - 0.5f) * w, bar + y * h, 0.02f + 0.003f * layer++));

        switch (motif)
        {
            case Motif.Hills:
                Patch(Colour(0.98f, 0.78f, 0.50f), 0.5f, 0.5f, 1, 1);
                Patch(Colour(0.55f, 0.72f, 0.85f), 0.5f, 0.86f, 1, 0.28f);
                Oval(Colour(1f, 0.93f, 0.66f), 0.70f, 0.66f, 0.08f, 0.10f);
                Oval(Colour(0.48f, 0.56f, 0.62f), 0.30f, 0.30f, 0.29f, 0.28f);
                Oval(Colour(0.42f, 0.55f, 0.40f), 0.68f, 0.24f, 0.31f, 0.23f);
                Patch(Colour(0.30f, 0.45f, 0.25f), 0.5f, 0.12f, 1, 0.24f);
                foreach (float x in new[] { 0.16f, 0.25f, 0.83f }) Oval(Colour(0.12f, 0.27f, 0.18f), x, 0.33f, 0.035f, 0.17f);
                break;
            case Motif.Sea:
                Patch(Colour(0.70f, 0.80f, 0.84f), 0.5f, 0.5f, 1, 1);
                Oval(Colour(0.95f, 0.95f, 0.92f), 0.25f, 0.80f, 0.16f, 0.07f);
                Patch(Colour(0.13f, 0.36f, 0.50f), 0.5f, 0.20f, 1, 0.40f);
                Oval(Colour(0.36f, 0.18f, 0.12f), 0.60f, 0.40f, 0.17f, 0.07f);
                Patch(Colour(0.30f, 0.16f, 0.10f), 0.60f, 0.60f, 0.015f, 0.42f);
                Oval(Colour(0.97f, 0.93f, 0.84f), 0.66f, 0.63f, 0.09f, 0.15f);
                Oval(Colour(0.80f, 0.22f, 0.18f), 0.53f, 0.58f, 0.06f, 0.11f);
                foreach (var (x, y) in new[] { (0.20f, 0.28f), (0.42f, 0.16f), (0.75f, 0.22f), (0.60f, 0.09f) }) Patch(Colour(0.62f, 0.82f, 0.86f), x, y, 0.16f, 0.018f);
                break;
            case Motif.Portrait:
                Patch(Colour(0.20f, 0.17f, 0.16f), 0.5f, 0.5f, 1, 1);
                Oval(Colour(0.34f, 0.27f, 0.20f), 0.5f, 0.58f, 0.44f, 0.38f);
                Oval(Colour(0.28f, 0.12f, 0.08f), 0.5f, 0.62f, 0.21f, 0.26f);
                Oval(Colour(0.14f, 0.30f, 0.34f), 0.5f, 0.19f, 0.38f, 0.185f);
                Patch(b.Paint(Skin, 0.9f), 0.5f, 0.40f, 0.12f, 0.14f);
                Oval(b.Paint(Skin, 0.9f), 0.5f, 0.60f, 0.14f, 0.18f);
                foreach (float x in new[] { 0.445f, 0.555f }) Oval(Colour(0.12f, 0.10f, 0.10f), x, 0.62f, 0.018f, 0.018f);
                Patch(Colour(0.70f, 0.25f, 0.22f), 0.5f, 0.505f, 0.08f, 0.018f);
                Oval(Colour(0.96f, 0.93f, 0.86f), 0.5f, 0.325f, 0.13f, 0.045f);
                break;
            default:
                Patch(b.Paint(Cream, 0.9f), 0.5f, 0.5f, 1, 1);
                Patch(Colour(0.84f, 0.18f, 0.14f), 0.20f, 0.72f, 0.40f, 0.56f);
                Patch(Colour(0.12f, 0.26f, 0.60f), 0.80f, 0.14f, 0.40f, 0.28f);
                Patch(Colour(0.96f, 0.76f, 0.16f), 0.80f, 0.86f, 0.40f, 0.28f);
                foreach (float x in new[] { 0.41f, 0.60f }) Patch(b.Paint(Dark, 0.9f), x, 0.5f, 0.03f, 1);
                foreach (float y in new[] { 0.29f, 0.43f, 0.71f }) Patch(b.Paint(Dark, 0.9f), 0.5f, y, 1, 0.035f);
                break;
        }
        return b.Build("Painting");
    }

    /// <summary>Two brass posts with a velvet rope between them, lying along X.</summary>
    /// <param name="length">From post to post.</param>
    public static Node3D RopeBarrier(float length = 2f, Color? rope = null)
    {
        var b = new ModelBuilder();
        var brass = b.Paint(Brass, 0.3f);
        foreach (float x in new[] { -length / 2, length / 2 })
        {
            b.Add(ModelKit.Disc(brass, 0.17f, 0.05f, 0.02f), new(x, 0.025f, 0));
            b.Rod(brass, new(x, 0, 0), new(x, 0.95f, 0), 0.03f, 10);
            b.Add(ModelKit.Disc(brass, 0.05f, 0.05f, 0.015f, 12), new(x, 0.86f, 0));
            b.Add(SoftMesh.Ball(brass, 0.06f, 0.06f, 0.06f), new(x, 0.98f, 0));
        }
        var points = new Vector3[9];
        for (int i = 0; i < points.Length; i++)
        {
            float t = i / (points.Length - 1f);
            points[i] = new((t - 0.5f) * length, 0.86f - 0.30f * Mathf.Sin(t * Mathf.Pi), 0);
        }
        Curve(b, b.Paint(rope ?? Velvet, 0.9f), 0.035f, points);
        return b.Build("RopeBarrier");
    }

    /// <summary>A marble figure in a long robe holding up a golden star, 2.75 high with its base. For one cell.</summary>
    public static Node3D Statue(Color? stone = null, Color? star = null)
    {
        var b = new ModelBuilder();
        var marble = b.Paint(stone ?? Marble, 0.6f);
        b.Add(ModelKit.Box(marble, new(0.90f, 0.16f, 0.90f), 0.03f), new(0, 0.08f, 0));
        b.Add(ModelKit.Box(marble, new(0.74f, 0.36f, 0.74f), 0.02f), new(0, 0.32f, 0));
        b.Add(ModelKit.Box(marble, new(0.82f, 0.08f, 0.82f), 0.03f), new(0, 0.52f, 0));
        b.Add(SoftMesh.Loft(marble, new Ring[]
        {
            new(0.54f, 0.27f, 0.25f), new(0.75f, 0.24f, 0.22f), new(1.10f, 0.20f, 0.18f), new(1.34f, 0.145f, 0.12f),
            new(1.52f, 0.17f, 0.13f), new(1.64f, 0.19f, 0.12f), new(1.72f, 0.09f, 0.08f), new(1.82f, 0.055f, 0.06f),
        }, 20));
        for (int i = 0; i < 11; i++) // folds of the robe
        {
            float a = Mathf.Tau * i / 11;
            var way = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
            b.Rod(marble, way * 0.265f + Vector3.Up * 0.55f, way * 0.135f + Vector3.Up * 1.32f, 0.026f, 6);
        }
        b.Add(ModelKit.Ring(marble, 0.14f, 0.05f), new(0, 1.34f, 0));
        b.Add(SoftMesh.Ball(marble, 0.095f, 0.12f, 0.105f, 14), new(0, 1.92f, 0.01f));
        b.Add(SoftMesh.Ball(marble, 0.018f, 0.03f, 0.025f, 8), new(0, 1.91f, 0.112f));
        b.Add(SoftMesh.Ball(marble, 0.115f, 0.10f, 0.11f, 14), new(0, 1.965f, -0.035f));
        b.Add(SoftMesh.Ball(marble, 0.06f, 0.055f, 0.06f, 10), new(0, 1.95f, -0.15f));
        Curve(b, marble, 0.045f, new(0.17f, 1.62f, 0), new(0.30f, 1.85f, 0.04f), new(0.24f, 2.16f, 0.06f)); // the raised arm
        Curve(b, marble, 0.045f, new(-0.17f, 1.62f, 0), new(-0.29f, 1.38f, 0.04f), new(-0.17f, 1.20f, 0.18f));
        b.Add(SoftMesh.Ball(marble, 0.05f, 0.06f, 0.05f, 8), new(0.24f, 2.20f, 0.06f));
        var gold = b.Paint(star ?? Gold, 0.35f);
        for (int i = 0; i < 5; i++)
        {
            float a = Mathf.Tau * i / 5;
            var tip = new Vector3(0.24f + 0.17f * Mathf.Sin(a), 2.42f + 0.17f * Mathf.Cos(a), 0.06f);
            b.Place(SoftMesh.Loft(gold, new Ring[] { new(0, 0.055f, 0.03f), new(0.17f, 0.006f, 0.006f) }, 8, smoothing: 1),
                new Transform3D(new Basis(Vector3.Forward, a), new(0.24f, 2.42f, 0.06f)));
            b.Add(SoftMesh.Ball(gold, 0.012f, 0.012f, 0.012f, 6), tip);
        }
        b.Add(SoftMesh.Ball(gold, 0.06f, 0.06f, 0.035f, 10), new(0.24f, 2.42f, 0.06f));
        return b.Build("Statue");
    }

    /// <summary>
    /// A stone coffin for one cell by two along Z, 1.1 high, with a painted golden figure on it, its head towards -Z.
    /// The figure is the part "Lid", see <see cref="OpenSarcophagus"/>.
    /// </summary>
    public static Node3D Sarcophagus(Color? stone = null, Color? paint = null)
    {
        var b = new ModelBuilder();
        var rock = b.Paint(stone ?? new Color(0.78f, 0.66f, 0.46f), 0.85f);
        var hollow = b.Paint(Dark, 1f);
        b.Add(ModelKit.Box(rock, new(0.98f, 0.14f, 1.98f), 0.03f), new(0, 0.07f, 0));
        foreach (float side in new[] { -1f, 1f })
        {
            b.Add(ModelKit.Box(rock, new(0.12f, 0.60f, 1.86f), 0.03f), new(side * 0.38f, 0.42f, 0));
            b.Add(ModelKit.Box(rock, new(0.86f, 0.60f, 0.12f), 0.03f), new(0, 0.42f, side * 0.87f));
        }
        b.Add(ModelKit.Box(hollow, new(0.68f, 0.03f, 1.66f), 0.01f), new(0, 0.155f, 0));
        var signs = b.Paint(paint ?? Lapis, 0.7f);
        foreach (float side in new[] { -1f, 1f }) // a row of simple signs along both sides
            for (int i = 0; i < 7; i++)
            {
                var at = new Vector3(side * 0.442f, 0.46f, -0.72f + i * 0.24f);
                if (i % 3 == 0) b.Add(ModelKit.Disc(signs, 0.055f, 0.012f, 0.003f, 14), at, new(0, 0, 90));
                else if (i % 3 == 1) b.Add(ModelKit.Box(signs, new(0.012f, 0.16f, 0.05f), 0.004f), at);
                else foreach (float y in new[] { -0.05f, 0.01f, 0.07f }) b.Add(ModelKit.Box(signs, new(0.012f, 0.025f, 0.14f), 0.004f), at + Vector3.Up * y);
            }
        var root = Root("Sarcophagus", b.Build("Box"));

        // The figure is modelled standing, facing +Z, and then laid on its back.
        var lid = new ModelBuilder();
        var gold = lid.Paint(Gold, 0.35f);
        var blue = lid.Paint(paint ?? Lapis, 0.5f);
        var red = lid.Paint(new Color(0.72f, 0.16f, 0.12f), 0.5f);
        var body = new Ring[]
        {
            new(-0.86f, 0.17f, 0.14f, 0.04f), new(-0.76f, 0.20f, 0.15f, 0.03f), new(-0.45f, 0.22f, 0.12f), new(-0.05f, 0.29f, 0.15f),
            new(0.30f, 0.36f, 0.18f), new(0.45f, 0.30f, 0.16f), new(0.50f, 0.20f, 0.14f),
        };
        var lying = new Transform3D(Basis.FromEuler(new(-Mathf.Pi / 2, 0, 0)), new(0, 0.06f, 0));
        void Lay(Mesh mesh, Vector3 at = default, Vector3 degrees = default) =>
            lid.Place(mesh, lying * new Transform3D(Basis.FromEuler(degrees * (Mathf.Pi / 180)), at));
        lid.Add(ModelKit.Box(lid.Paint(stone ?? new Color(0.78f, 0.66f, 0.46f), 0.85f), new(0.90f, 0.08f, 1.88f), 0.03f), new(0, 0.04f, 0));
        Lay(SoftMesh.Loft(gold, body, 20, 2.3f));
        for (int i = 0; i < 7; i++)
        {
            float y = -0.70f + i * 0.11f;
            Lay(SoftMesh.Loft(i % 2 == 0 ? blue : red, new[] { Widen(RingAt(body, y), 0.014f), Widen(RingAt(body, y + 0.035f), 0.014f) }, 20, 2.3f, 1));
        }
        Lay(SoftMesh.Loft(blue, new Ring[] { new(0.34f, 0.30f, 0.12f, 0.02f), new(0.52f, 0.27f, 0.14f), new(0.72f, 0.21f, 0.16f), new(0.82f, 0.12f, 0.10f), new(0.84f, 0.03f, 0.03f) }, 18));
        for (int i = 0; i < 4; i++)
            Lay(ModelKit.Box(gold, new(0.50f - i * 0.03f, 0.022f, 0.04f), 0.008f), new(0, 0.40f + i * 0.055f, 0.135f));
        Lay(SoftMesh.Ball(gold, 0.13f, 0.16f, 0.10f, 14), new(0, 0.64f, 0.10f));
        foreach (float x in new[] { -1f, 1f })
        {
            Lay(SoftMesh.Ball(lid.Paint(Colors.White), 0.030f, 0.015f, 0.012f, 8), new(x * 0.05f, 0.67f, 0.185f));
            Lay(SoftMesh.Ball(lid.Paint(Dark), 0.013f, 0.013f, 0.012f, 8), new(x * 0.05f, 0.67f, 0.192f));
            Lay(SoftMesh.Limb(gold, 0.34f, 0.045f, 0.035f), new(x * 0.26f, 0.26f, 0.17f), new(0, 0, x * -62)); // arms crossed on the chest
        }
        Lay(SoftMesh.Ball(gold, 0.018f, 0.03f, 0.02f, 8), new(0, 0.635f, 0.20f));
        Lay(ModelKit.Box(blue, new(0.05f, 0.14f, 0.05f), 0.02f, taper: 0.7f), new(0, 0.46f, 0.18f));
        var figure = lid.Build("Lid");
        figure.Position = new Vector3(0, 0.72f, 0);
        root.AddChild(figure);
        return root;
    }

    /// <summary>Pushes the lid aside: 0 shut, 1 open. It then hangs over the side by almost half its width.</summary>
    public static void OpenSarcophagus(Node3D lid, float open)
    {
        lid.Position = new Vector3(0.45f * open, 0.72f, 0);
        lid.Rotation = new Vector3(0, 0.2f * open, 0);
    }

    /// <summary>A small golden figure with ruby eyes, 0.44 high. Something to steal.</summary>
    public static Node3D Idol(Color? metal = null, Color? gems = null)
    {
        var b = new ModelBuilder();
        var gold = b.Paint(metal ?? Gold, 0.3f);
        var dark = b.Paint((metal ?? Gold).Darkened(0.35f), 0.4f);
        var ruby = b.Paint(gems ?? new Color(0.88f, 0.05f, 0.15f), 0.1f, 0.5f);
        b.Add(ModelKit.Box(dark, new(0.24f, 0.05f, 0.20f), 0.02f), new(0, 0.025f, 0));
        b.Add(SoftMesh.Loft(gold, new Ring[] { new(0.04f, 0.10f, 0.08f), new(0.12f, 0.09f, 0.075f), new(0.20f, 0.075f, 0.06f), new(0.22f, 0.05f, 0.05f) }, 14, 3));
        b.Add(ModelKit.Box(gold, new(0.20f, 0.17f, 0.15f), 0.04f), new(0, 0.29f, 0)); // a big square head
        foreach (float x in new[] { -1f, 1f })
        {
            b.Add(SoftMesh.Ball(ruby, 0.026f, 0.022f, 0.014f, 10), new(x * 0.045f, 0.315f, 0.075f));
            b.Add(ModelKit.Disc(dark, 0.038f, 0.03f, 0.008f, 12), new(x * 0.11f, 0.28f, 0), new(0, 0, 90));
            b.Add(SoftMesh.Limb(gold, 0.10f, 0.026f, 0.022f, 8), new(x * 0.09f, 0.20f, 0.01f), new(-35, 0, 0));
            b.Add(SoftMesh.Ball(gold, 0.04f, 0.035f, 0.05f, 8), new(x * 0.055f, 0.075f, 0.08f));
        }
        b.Add(ModelKit.Box(dark, new(0.10f, 0.035f, 0.02f), 0.01f), new(0, 0.245f, 0.075f));
        for (int i = 0; i < 4; i++) b.Add(ModelKit.Box(b.Paint(Cream), new(0.014f, 0.016f, 0.01f), 0.002f), new(-0.033f + i * 0.022f, 0.250f, 0.087f));
        b.Add(ModelKit.Box(dark, new(0.03f, 0.055f, 0.03f), 0.01f), new(0, 0.29f, 0.085f));
        for (int i = -2; i <= 2; i++) // feathers
            b.Add(SoftMesh.Ball(i % 2 == 0 ? gold : ruby, 0.022f, 0.06f - Math.Abs(i) * 0.008f, 0.014f, 8), new(i * 0.042f, 0.39f - Math.Abs(i) * 0.012f, 0), new(0, 0, i * -14));
        return b.Build("Idol");
    }

    /// <summary>A crown, 0.32 across and 0.24 high.</summary>
    public static Node3D Crown(Color? metal = null, Color? lining = null)
    {
        var b = new ModelBuilder();
        var gold = b.Paint(metal ?? Gold, 0.3f);
        b.Add(SoftMesh.Loft(b.Paint(lining ?? Velvet, 0.95f), new Ring[] { new(0.01f, 0.135f, 0.135f), new(0.12f, 0.135f, 0.135f), new(0.18f, 0.09f, 0.09f), new(0.19f, 0.02f, 0.02f) }, 16));
        foreach (float y in new[] { 0.015f, 0.075f }) b.Add(ModelKit.Ring(gold, 0.145f, 0.03f), new(0, y, 0));
        b.Add(ModelKit.Disc(gold, 0.147f, 0.06f, 0.005f, 24), new(0, 0.045f, 0));
        var gems = new[] { new Color(0.85f, 0.06f, 0.16f), new Color(0.08f, 0.55f, 0.32f), new Color(0.10f, 0.28f, 0.80f) };
        for (int i = 0; i < 8; i++)
        {
            float a = Mathf.Tau * i / 8;
            var way = new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a));
            float high = i % 2 == 0 ? 0.21f : 0.16f;
            b.Rod(gold, way * 0.145f + Vector3.Up * 0.07f, way * 0.155f + Vector3.Up * high, 0.018f, 6);
            b.Add(SoftMesh.Ball(i % 2 == 0 ? gold : b.Paint(Cream, 0.2f), 0.026f, 0.026f, 0.026f, 8), way * 0.155f + Vector3.Up * (high + 0.01f));
            b.Add(SoftMesh.Ball(b.Paint(gems[i % 3], 0.1f, 0.3f), 0.022f, 0.022f, 0.022f, 8), way * 0.152f + Vector3.Up * 0.045f);
        }
        return b.Build("Crown");
    }

    /// <summary>A cut stone standing on its point, 0.26 high.</summary>
    public static Node3D Gem(Color? color = null)
    {
        var b = new ModelBuilder();
        var stone = b.Paint(color ?? new Color(0.10f, 0.70f, 0.85f), 0.05f, 0.25f);
        var light = b.Paint((color ?? new Color(0.10f, 0.70f, 0.85f)).Lightened(0.45f), 0.05f, 0.35f);
        b.Add(SoftMesh.Loft(stone, new Ring[] { new(0, 0.004f, 0.004f), new(0.17f, 0.14f, 0.14f) }, 8, smoothing: 1));
        b.Add(SoftMesh.Loft(light, new Ring[] { new(0.17f, 0.14f, 0.14f), new(0.25f, 0.085f, 0.085f), new(0.255f, 0.08f, 0.08f) }, 8, smoothing: 1));
        return b.Build("Gem");
    }

    /// <summary>A golden cup, 0.32 high.</summary>
    public static Node3D Goblet(Color? metal = null, Color? gems = null)
    {
        var b = new ModelBuilder();
        var gold = b.Paint(metal ?? Gold, 0.3f);
        b.Add(SoftMesh.Loft(gold, new Ring[]
        {
            new(0, 0.09f, 0.09f), new(0.02f, 0.085f, 0.085f), new(0.05f, 0.025f, 0.025f), new(0.11f, 0.022f, 0.022f), new(0.14f, 0.05f, 0.05f),
            new(0.20f, 0.095f, 0.095f), new(0.31f, 0.105f, 0.105f), new(0.32f, 0.10f, 0.10f),
        }, 20));
        b.Add(ModelKit.Disc(b.Paint(new Color(0.30f, 0.03f, 0.10f), 0.2f), 0.088f, 0.008f, 0.002f), new(0, 0.322f, 0));
        b.Add(SoftMesh.Ball(gold, 0.036f, 0.026f, 0.036f, 10), new(0, 0.085f, 0));
        var gem = b.Paint(gems ?? new Color(0.08f, 0.55f, 0.32f), 0.1f, 0.3f);
        for (int i = 0; i < 6; i++)
            b.Add(SoftMesh.Ball(gem, 0.02f, 0.02f, 0.02f, 8), new(0.102f * Mathf.Sin(i * Mathf.Tau / 6), 0.25f, 0.102f * Mathf.Cos(i * Mathf.Tau / 6)));
        return b.Build("Goblet");
    }

    /// <summary>A cushioned bench without a back, 0.5 high, along X.</summary>
    public static Node3D Bench(float length = 1.8f, Color? cushion = null)
    {
        var b = new ModelBuilder();
        var wood = b.Paint(Wood, 0.5f);
        var cloth = b.Paint(cushion ?? Velvet, 0.95f);
        b.Add(ModelKit.Box(wood, new(length, 0.09f, 0.56f), 0.03f), new(0, 0.36f, 0));
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f })
            b.Add(ModelKit.Box(wood, new(0.08f, 0.34f, 0.08f), 0.02f, taper: 1.3f), new(x * (length / 2 - 0.10f), 0.17f, z * 0.19f));
        int pads = Mathf.Max(Mathf.RoundToInt(length / 0.6f), 1);
        for (int i = 0; i < pads; i++)
        {
            float w = (length - 0.06f) / pads, x = (i + 0.5f) * w - (length - 0.06f) / 2;
            b.Add(ModelKit.Box(cloth, new(w - 0.01f, 0.12f, 0.52f), 0.05f), new(x, 0.45f, 0));
            b.Add(SoftMesh.Ball(b.Paint(Brass, 0.4f), 0.02f, 0.01f, 0.02f, 8), new(x, 0.512f, 0));
        }
        return b.Build("Bench");
    }

    /// <summary>A suit of armour on a low base with a halberd, 2.35 high. For one cell.</summary>
    public static Node3D Armour(Color? plume = null, Color? metal = null)
    {
        var b = new ModelBuilder();
        var steel = b.Paint(metal ?? Steel, 0.3f);
        var dark = b.Paint(Dark);
        var red = b.Paint(plume ?? new Color(0.78f, 0.13f, 0.11f), 0.9f);
        var brass = b.Paint(Brass, 0.35f);
        b.Add(ModelKit.Box(b.Paint(Wood, 0.5f), new(0.80f, 0.12f, 0.70f), 0.03f), new(0, 0.06f, 0));
        foreach (float x in new[] { -1f, 1f })
        {
            b.Add(SoftMesh.Ball(steel, 0.075f, 0.055f, 0.14f, 10), new(x * 0.12f, 0.16f, 0.05f));
            b.Add(SoftMesh.Limb(steel, 0.40f, 0.075f, 0.055f), new(x * 0.12f, 0.58f, 0));
            b.Add(SoftMesh.Ball(steel, 0.085f, 0.07f, 0.09f, 10), new(x * 0.12f, 0.58f, 0.02f));
            b.Add(SoftMesh.Limb(steel, 0.40f, 0.095f, 0.08f), new(x * 0.11f, 0.98f, 0));
            b.Add(SoftMesh.Ball(steel, 0.12f, 0.10f, 0.12f, 12), new(x * 0.28f, 1.47f, 0));
            b.Add(ModelKit.Ring(brass, 0.10f, 0.02f), new(x * 0.285f, 1.41f, 0));
            b.Add(SoftMesh.Ball(steel, 0.065f, 0.065f, 0.065f, 10), new(x * 0.33f, 1.18f, 0));
        }
        Curve(b, steel, 0.055f, new(-0.29f, 1.45f, 0), new(-0.33f, 1.18f, 0), new(-0.37f, 1.18f, 0.22f)); // holds the halberd
        Curve(b, steel, 0.055f, new(0.29f, 1.45f, 0), new(0.33f, 1.18f, 0), new(0.31f, 0.93f, 0.06f));
        foreach (var hand in new Vector3[] { new(-0.37f, 1.18f, 0.24f), new(0.31f, 0.90f, 0.07f) }) b.Add(SoftMesh.Ball(steel, 0.06f, 0.07f, 0.06f, 10), hand);
        b.Add(SoftMesh.Loft(steel, new Ring[] { new(0.84f, 0.23f, 0.18f), new(1.00f, 0.19f, 0.15f), new(1.10f, 0.16f, 0.13f) }, 18)); // the skirt
        b.Add(SoftMesh.Loft(steel, new Ring[] { new(1.06f, 0.16f, 0.13f), new(1.25f, 0.23f, 0.18f, 0.02f), new(1.45f, 0.23f, 0.16f), new(1.56f, 0.10f, 0.09f) }, 18));
        b.Add(ModelKit.Ring(brass, 0.155f, 0.03f), new(0, 1.08f, 0));
        b.Add(SoftMesh.Loft(steel, new Ring[] { new(1.53f, 0.11f, 0.11f), new(1.62f, 0.13f, 0.14f), new(1.74f, 0.125f, 0.135f), new(1.83f, 0.07f, 0.08f), new(1.85f, 0.01f, 0.01f) }, 18));
        b.Add(ModelKit.Box(dark, new(0.17f, 0.025f, 0.03f), 0.008f), new(0, 1.715f, 0.128f));
        for (int i = -1; i <= 1; i++) b.Add(ModelKit.Box(dark, new(0.012f, 0.05f, 0.02f), 0.004f), new(i * 0.035f, 1.63f, 0.138f));
        Curve(b, red, 0.045f, new(0, 1.84f, 0.02f), new(0, 1.95f, -0.04f), new(0, 1.93f, -0.16f), new(0, 1.80f, -0.23f));

        b.Rod(b.Paint(Wood, 0.7f), new(-0.37f, 0.12f, 0.26f), new(-0.37f, 2.10f, 0.26f), 0.022f, 8);
        b.Add(SoftMesh.Loft(steel, new Ring[] { new(0, 0.028f, 0.014f), new(0.25f, 0.003f, 0.003f) }, 8, smoothing: 1), new(-0.37f, 2.10f, 0.26f));
        b.Add(ModelKit.Disc(steel, 0.13f, 0.02f, 0.008f), new(-0.42f, 1.96f, 0.26f), new(90, 0, 0));
        b.Add(ModelKit.Box(steel, new(0.15f, 0.04f, 0.02f), 0.008f), new(-0.28f, 1.98f, 0.26f));
        return b.Build("Armour");
    }

    /// <summary>A nailed wooden crate for one cell, readable from the front.</summary>
    public static Node3D Crate(float size = 0.9f, string label = "FRAGILE", Color? wood = null)
    {
        var b = new ModelBuilder();
        var board = b.Paint(wood ?? PaleWood, 0.85f);
        var frame = b.Paint((wood ?? PaleWood).Darkened(0.18f), 0.85f);
        float half = size / 2, bar = size * 0.12f;
        b.Add(ModelKit.Box(b.Paint((wood ?? PaleWood).Darkened(0.45f), 0.9f), new(size * 0.92f, size * 0.94f, size * 0.92f), 0.01f), new(0, half, 0));
        for (int side = 0; side < 4; side++)
        {
            var turn = new Transform3D(new Basis(Vector3.Up, side * Mathf.Pi / 2), Vector3.Zero);
            void Part(Material paint, float x, float y, float w, float h, float z) =>
                b.Place(ModelKit.Box(paint, new(w, h, 0.03f), 0.008f), turn * new Transform3D(Basis.Identity, new(x, y, z)));
            for (int i = 0; i < 5; i++) Part(board, 0, size * (0.1f + 0.2f * i), size * 0.96f, size * 0.185f, half - 0.03f);
            foreach (float s in new[] { -1f, 1f })
            {
                Part(frame, s * (half - bar / 2), half, bar, size, half - 0.01f);
                Part(frame, 0, half + s * (half - bar / 2), size - 2 * bar, bar, half - 0.01f);
            }
        }
        for (int i = 0; i < 5; i++) b.Add(ModelKit.Box(board, new(size * 0.97f, 0.03f, size * 0.185f), 0.008f), new(0, size - 0.01f, size * (0.2f * i - 0.4f)));
        if (label != "") b.Add(ModelKit.Text(b.Paint(new Color(0.55f, 0.12f, 0.10f), 0.9f), label, Mathf.Min(size * 0.14f, size * 0.95f / label.Length)), new(0, half, half - 0.012f));
        return b.Build("Crate");
    }

    /// <summary>
    /// A camera on a bracket. The origin is on the surface of the wall where the bracket is fixed; it reaches 0.55 out.
    /// The camera is the part "Head"; turning it about Y sweeps it from side to side.
    /// </summary>
    /// <param name="on">Whether its little lamp is lit.</param>
    public static Node3D SecurityCamera(bool on = true, Color? body = null)
    {
        var b = new ModelBuilder();
        var dark = b.Paint(Dark);
        b.Add(ModelKit.Box(dark, new(0.14f, 0.18f, 0.04f), 0.02f), new(0, 0, 0.02f));
        b.Rod(dark, new(0, 0, 0.02f), new(0, 0.02f, 0.22f), 0.025f);
        b.Add(SoftMesh.Ball(dark, 0.045f, 0.045f, 0.045f), new(0, 0.02f, 0.22f));
        var root = Root("SecurityCamera", b.Build("Bracket"));
        var h = new ModelBuilder();
        var white = h.Paint(body ?? new Color(0.88f, 0.89f, 0.90f), 0.4f);
        h.Add(ModelKit.Box(white, new(0.17f, 0.15f, 0.34f), 0.03f), new(0, 0.10f, 0.08f), new(18, 0, 0));
        h.Add(ModelKit.Box(white, new(0.21f, 0.025f, 0.42f), 0.02f), new(0, 0.19f, 0.10f), new(18, 0, 0));
        h.Add(ModelKit.Disc(h.Paint(Dark, 0.1f), 0.055f, 0.08f, 0.01f), new(0, 0.045f, 0.25f), new(108, 0, 0));
        h.Add(SoftMesh.Ball(h.Paint(on ? new Color(1f, 0.12f, 0.08f) : new Color(0.25f, 0.05f, 0.05f), 0.3f, on ? 2f : 0), 0.016f, 0.016f, 0.012f, 8), new(0.055f, 0.105f, 0.245f));
        var head = h.Build("Head");
        head.Position = new Vector3(0, 0.02f, 0.22f);
        root.AddChild(head);
        return root;
    }

    /// <summary>A desk for one or two cells along X with a small screen and a mug; the person sits at -Z.</summary>
    public static Node3D GuardDesk(float width = 1.8f, bool on = true)
    {
        var b = new ModelBuilder();
        var wood = b.Paint(Wood, 0.6f);
        b.Add(ModelKit.Box(wood, new(width, 0.07f, 0.80f), 0.03f), new(0, 0.76f, 0));
        b.Add(ModelKit.Box(wood, new(width - 0.10f, 0.50f, 0.04f), 0.01f), new(0, 0.48f, 0.34f));
        foreach (float x in new[] { -1f, 1f }) b.Add(ModelKit.Box(wood, new(0.28f, 0.72f, 0.70f), 0.02f), new(x * (width / 2 - 0.18f), 0.36f, 0));
        foreach (float y in new[] { 0.22f, 0.42f, 0.62f })
        {
            float x = width / 2 - 0.18f;
            b.Add(ModelKit.Box(b.Paint(Wood.Lightened(0.12f), 0.6f), new(0.23f, 0.16f, 0.02f), 0.01f), new(x, y, -0.352f));
            b.Add(SoftMesh.Ball(b.Paint(Brass, 0.4f), 0.018f, 0.018f, 0.018f, 8), new(x, y, -0.37f));
        }
        float screen = -width / 2 + 0.36f;
        var grey = b.Paint(new Color(0.78f, 0.75f, 0.68f), 0.6f);
        b.Add(ModelKit.Box(grey, new(0.42f, 0.34f, 0.32f), 0.04f), new(screen, 0.99f, 0.10f), new(0, 12, 0));
        var picture = b.Paint(on ? new Color(0.35f, 0.75f, 0.85f) : Dark, 0.2f, on ? 1.2f : 0);
        b.Place(ModelKit.Box(picture, new(0.33f, 0.24f, 0.02f), 0.01f),
            new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad(12)), new(screen, 1.0f, 0.10f)) * new Transform3D(Basis.Identity, new(0, 0, -0.16f)));
        b.Add(ModelKit.Disc(b.Paint(new Color(0.78f, 0.13f, 0.11f), 0.4f), 0.04f, 0.10f, 0.01f, 12), new(width / 2 - 0.2f, 0.845f, -0.12f));
        b.Add(ModelKit.Box(b.Paint(Cream, 0.9f), new(0.22f, 0.02f, 0.30f), 0.004f), new(0.10f, 0.805f, -0.12f), new(0, -10, 0));
        return b.Build("GuardDesk");
    }

    /// <summary>A delivery van, 4 long, 1.8 wide and 2.2 high, driving towards +Z. Good for getting away in.</summary>
    /// <param name="sign">Painted on both sides.</param>
    public static Node3D Van(string sign = "LAUNDRY", Color? body = null, Color? stripe = null)
    {
        var b = new ModelBuilder();
        var paint = b.Paint(body ?? new Color(0.20f, 0.34f, 0.42f), 0.45f);
        var cream = b.Paint(stripe ?? Cream, 0.5f);
        var glass = b.Paint(new Color(0.16f, 0.22f, 0.28f), 0.1f);
        var dark = b.Paint(Dark);
        var steel = b.Paint(Steel, 0.35f);
        b.Add(ModelKit.Box(paint, new(1.76f, 1.62f, 2.75f), 0.14f), new(0, 1.24f, -0.60f));
        b.Add(ModelKit.Box(paint, new(1.72f, 0.66f, 1.35f), 0.16f, 0.12f), new(0, 0.76f, 1.28f)); // bonnet
        b.Add(ModelKit.Box(paint, new(1.66f, 0.72f, 0.95f), 0.12f, taper: 0.92f), new(0, 1.40f, 0.92f)); // cab
        b.Add(ModelKit.Box(glass, new(1.42f, 0.46f, 0.05f), 0.03f), new(0, 1.42f, 1.385f), new(-3, 0, 0));
        b.Add(ModelKit.Box(cream, new(1.79f, 0.10f, 2.65f), 0.02f), new(0, 0.86f, -0.60f));
        b.Add(ModelKit.Box(dark, new(1.60f, 0.22f, 3.7f), 0.03f), new(0, 0.42f, 0));
        foreach (float z in new[] { -1.98f, 1.96f }) b.Add(ModelKit.Box(steel, new(1.74f, 0.13f, 0.12f), 0.04f), new(0, 0.46f, z));
        foreach (float x in new[] { -1f, 1f })
        {
            b.Add(ModelKit.Box(glass, new(0.03f, 0.40f, 0.60f), 0.02f), new(x * 0.815f, 1.43f, 0.95f));
            foreach (float z in new[] { -1.25f, 1.25f })
            {
                b.Add(ModelKit.Disc(dark, 0.37f, 0.24f, 0.05f, 24), new(x * 0.78f, 0.37f, z), new(0, 0, 90));
                b.Add(ModelKit.Disc(cream, 0.20f, 0.26f, 0.03f, 20), new(x * 0.78f, 0.37f, z), new(0, 0, 90));
            }
            b.Add(ModelKit.Disc(b.Paint(new Color(1f, 0.93f, 0.70f), 0.2f, 0.8f), 0.13f, 0.06f, 0.02f), new(x * 0.60f, 0.86f, 1.95f), new(90, 0, 0));
            b.Add(ModelKit.Box(b.Paint(new Color(0.85f, 0.10f, 0.08f), 0.3f, 0.5f), new(0.10f, 0.22f, 0.04f), 0.01f), new(x * 0.74f, 0.80f, -1.985f));
            b.Add(ModelKit.Box(dark, new(0.06f, 0.16f, 0.10f), 0.02f), new(x * 0.86f, 1.30f, 1.20f));
            if (sign != "") b.Add(ModelKit.Text(cream, sign, Mathf.Min(0.30f, 2.6f / sign.Length)), new(x * 0.885f, 1.42f, -0.65f), new(0, x * 90, 0));
        }
        for (int i = -3; i <= 3; i++) b.Add(ModelKit.Box(dark, new(0.05f, 0.26f, 0.03f), 0.01f), new(i * 0.11f, 0.80f, 1.955f));
        b.Add(ModelKit.Box(dark, new(0.02f, 1.35f, 0.02f), 0.004f), new(0, 1.26f, -1.972f));
        foreach (float x in new[] { -0.10f, 0.10f }) b.Add(ModelKit.Box(steel, new(0.03f, 0.20f, 0.04f), 0.01f), new(x, 1.12f, -1.985f));
        return b.Build("Van");
    }

    /// <summary>Bones of a long-necked dinosaur on a low base, 5.6 long along X with the head at +X, 1.8 deep and 3.4 high.</summary>
    public static Node3D Skeleton(Color? bone = null)
    {
        var b = new ModelBuilder();
        var bones = b.Paint(bone ?? Bone, 0.8f);
        var iron = b.Paint(Dark);
        b.Add(ModelKit.Box(b.Paint(Stone, 0.8f), new(5.0f, 0.20f, 1.7f), 0.05f), new(-0.2f, 0.10f, 0));
        b.Add(ModelKit.Box(b.Paint(Brass, 0.35f), new(0.60f, 0.14f, 0.03f), 0.01f), new(0, 0.10f, 0.86f));

        // The spine from the tip of the tail to the head, with a bone every so often that gets thicker towards the body.
        var spine = new Vector3[]
        {
            new(-2.75f, 0.75f, 0), new(-2.2f, 1.05f, 0), new(-1.5f, 1.45f, 0), new(-0.8f, 1.75f, 0), new(0, 1.85f, 0),
            new(0.7f, 1.80f, 0), new(1.2f, 2.05f, 0), new(1.55f, 2.50f, 0), new(1.85f, 2.95f, 0), new(2.3f, 3.15f, 0),
        };
        const int Count = 46;
        var before = spine[0];
        for (int i = 1; i <= Count; i++)
        {
            float t = i / (float)Count * (spine.Length - 1);
            var at = Along(spine, t);
            float thick = Mathf.Lerp(0.03f, 0.10f, 1 - Mathf.Min(Mathf.Abs(t - 4.2f) / 4.5f, 1));
            b.Rod(bones, before, at, thick * 0.55f, 6);
            b.Add(SoftMesh.Ball(bones, thick, thick, thick, 8), at);
            var up = (at - before).Cross(Vector3.Back).Normalized();
            if (up.Y < 0) up = -up;
            b.Rod(bones, at, at + up * thick * 1.9f, thick * 0.28f, 5);
            before = at;
        }
        for (int i = 0; i < 9; i++) // ribs, longest in the middle
        {
            float x = -0.62f + i * 0.155f, size = 0.62f + 0.38f * Mathf.Sin(Mathf.Pi * (i + 0.5f) / 9);
            foreach (float z in new[] { -1f, 1f })
                Curve(b, bones, 0.026f, new(x, 1.80f, 0), new(x + 0.02f, 1.68f, z * 0.40f * size), new(x + 0.05f, 1.35f, z * 0.50f * size), new(x + 0.10f, 1.80f - 0.85f * size, z * 0.24f * size));
        }
        foreach (float z in new[] { -1f, 1f })
        {
            Leg(new(-0.85f, 1.65f, z * 0.22f), new(-0.62f, 1.00f, z * 0.42f), new(-0.92f, 0.32f, z * 0.42f));
            Leg(new(0.85f, 1.60f, z * 0.22f), new(0.72f, 0.98f, z * 0.40f), new(0.88f, 0.32f, z * 0.40f));
            b.Add(SoftMesh.Ball(bones, 0.22f, 0.14f, 0.06f, 10), new(-0.85f, 1.68f, z * 0.20f));
            b.Add(SoftMesh.Ball(bones, 0.10f, 0.24f, 0.05f, 10), new(0.85f, 1.60f, z * 0.24f), new(0, 0, -15));
            b.Add(SoftMesh.Ball(iron, 0.045f, 0.045f, 0.03f, 8), new(2.40f, 3.20f, z * 0.085f));
        }
        b.Add(SoftMesh.Ball(bones, 0.21f, 0.12f, 0.115f, 12), new(2.42f, 3.16f, 0), new(0, 0, -8));
        b.Add(SoftMesh.Ball(bones, 0.17f, 0.07f, 0.095f, 12), new(2.62f, 3.08f, 0), new(0, 0, -10));
        b.Add(SoftMesh.Ball(bones, 0.19f, 0.035f, 0.08f, 10), new(2.52f, 2.97f, 0), new(0, 0, -16));
        foreach (float x in new[] { -1.5f, 1.35f }) b.Rod(iron, new(x, 0.18f, 0), new(x, x < 0 ? 1.42f : 2.20f, 0), 0.025f, 6);
        return b.Build("Skeleton");

        void Leg(Vector3 hip, Vector3 knee, Vector3 foot)
        {
            b.Rod(bones, hip, knee, 0.065f, 8);
            b.Rod(bones, knee, foot, 0.05f, 8);
            foreach (var joint in new[] { hip, knee, foot }) b.Add(SoftMesh.Ball(bones, 0.10f, 0.10f, 0.09f, 8), joint);
            for (int i = -1; i <= 1; i++) b.Rod(bones, foot, new(foot.X + 0.20f, 0.23f, foot.Z + i * 0.10f), 0.028f, 6);
        }
    }
}
