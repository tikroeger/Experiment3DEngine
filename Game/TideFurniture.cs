using System;
using Godot;
using static PropKit;

/// <summary>
/// The models only Tern House needs. Every model has its origin on the ground in the middle of its footprint and faces +Z;
/// what hangs on a wall has it at the middle of its lower edge on the wall. Sizes are in metres.
/// </summary>
public static class TideFurniture
{
    private static readonly Color Wood = new(0.42f, 0.27f, 0.17f), PaleWood = new(0.66f, 0.50f, 0.34f), Iron = new(0.20f, 0.21f, 0.24f), Brass = new(0.80f, 0.62f, 0.28f);
    private static readonly Color Paper = new(0.95f, 0.90f, 0.76f), Linen = new(0.86f, 0.84f, 0.78f), Glow = new(1f, 0.80f, 0.45f), Eerie = new(0.35f, 0.95f, 0.80f);

    private static Node3D Burning(string name, MeshInstance3D body, Vector3 flame, float size, float range)
    {
        var b = new ModelBuilder();
        b.Add(SoftMesh.Ball(b.Paint(Glow, 0.4f, 3f), size, size * 1.5f, size, 12), flame);
        var root = Root(name, body, b.Build("Lit"));
        root.AddChild(new OmniLight3D { Name = "Light", Position = flame + new Vector3(0, 0.25f, 0.1f), LightColor = new Color(1f, 0.78f, 0.48f), LightEnergy = 2.3f, OmniRange = range, OmniAttenuation = 0.8f, ShadowEnabled = true });
        return root;
    }

    public static Node3D Lantern()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Iron, 0.4f);
        b.Add(ModelKit.Disc(iron, 0.13f, 0.07f, 0.02f), new(0, 0.035f, 0));
        for (int i = 0; i < 4; i++)
        {
            float a = Mathf.Pi / 4 + i * Mathf.Pi / 2;
            b.Rod(iron, new(0.10f * Mathf.Cos(a), 0.06f, 0.10f * Mathf.Sin(a)), new(0.10f * Mathf.Cos(a), 0.30f, 0.10f * Mathf.Sin(a)), 0.012f, 6);
        }
        b.Add(ModelKit.Disc(iron, 0.13f, 0.05f, 0.02f), new(0, 0.32f, 0));
        b.Add(ModelKit.Disc(iron, 0.06f, 0.06f, 0.02f), new(0, 0.37f, 0));
        Curve(b, iron, 0.012f, new(-0.11f, 0.32f, 0), new(-0.07f, 0.46f, 0), new(0.07f, 0.46f, 0), new(0.11f, 0.32f, 0));
        return Burning("Lantern", b.Build("Body"), new(0, 0.17f, 0), 0.055f, 7.5f);
    }

    public static Node3D WallLamp()
    {
        var b = new ModelBuilder();
        var brass = b.Paint(Brass, 0.35f);
        b.Add(ModelKit.Box(brass, new(0.16f, 0.26f, 0.03f), 0.01f), new(0, 1.62f, 0.02f));
        Curve(b, brass, 0.018f, new(0, 1.58f, 0.03f), new(0, 1.52f, 0.12f), new(0, 1.56f, 0.22f), new(0, 1.62f, 0.22f));
        b.Add(ModelKit.Disc(brass, 0.09f, 0.05f, 0.02f), new(0, 1.65f, 0.22f));
        b.Rod(b.Paint(Iron, 0.4f), new(0, 1.90f, 0.22f), new(0, 1.94f, 0.22f), 0.08f, 12);
        return Burning("WallLamp", b.Build("Body"), new(0, 1.78f, 0.22f), 0.065f, 8.5f);
    }

    public static Node3D OilCan()
    {
        var b = new ModelBuilder();
        var tin = b.Paint(new Color(0.76f, 0.26f, 0.18f), 0.4f);
        b.Add(ModelKit.Box(tin, new(0.30f, 0.36f, 0.20f), 0.03f), new(0, 0.18f, 0));
        b.Add(ModelKit.Box(b.Paint(Paper, 0.7f), new(0.20f, 0.14f, 0.21f), 0.01f), new(0, 0.18f, 0));
        b.Rod(b.Paint(Brass, 0.3f), new(0.09f, 0.35f, 0), new(0.16f, 0.48f, 0), 0.025f);
        Curve(b, tin, 0.014f, new(-0.12f, 0.36f, 0), new(-0.09f, 0.44f, 0), new(0.0f, 0.44f, 0), new(0.03f, 0.36f, 0));
        return b.Build("OilCan");
    }

    /// <summary>What a clue looks like: "prints", "portrait", "letter", "box", "diary" or "book".</summary>
    public static Node3D Clue(string look)
    {
        var b = new ModelBuilder();
        var paper = b.Paint(Paper, 0.8f, 0.25f);
        var ink = b.Paint(new Color(0.24f, 0.18f, 0.20f), 0.8f);
        switch (look)
        {
            case "prints":
                var wet = b.Paint(new Color(0.42f, 0.72f, 0.74f), 0.05f, 0.35f);
                for (int i = 0; i < 4; i++)
                {
                    float side = i % 2 == 0 ? -0.10f : 0.10f, z = -0.36f + 0.24f * i;
                    b.Add(ModelKit.Box(wet, new(0.12f, 0.015f, 0.22f), 0.006f), new(side, 0.012f, z));
                    for (int t = 0; t < 4; t++) b.Add(SoftMesh.Ball(wet, 0.018f, 0.008f, 0.022f, 8), new(side - 0.045f + 0.03f * t, 0.015f, z + 0.14f));
                }
                break;
            case "portrait":
                var picture = MuseumProps.Painting(0.8f, 0.9f, 0);
                picture.RotationDegrees = new Vector3(-12, 0, 0);
                var slash = new ModelBuilder();
                var black = slash.Paint(new Color(0.03f, 0.03f, 0.04f), 0.9f);
                for (int i = 0; i < 3; i++) slash.Rod(black, new(-0.25f + i * 0.18f, 0.28f, 0.09f), new(-0.05f + i * 0.18f, 0.70f, 0.0f), 0.012f, 6);
                return Root("Portrait", picture, slash.Build("Cuts"));
            case "box":
                var char_ = b.Paint(new Color(0.15f, 0.11f, 0.10f), 0.9f);
                b.Add(ModelKit.Box(char_, new(0.52f, 0.24f, 0.36f), 0.02f), new(0, 0.12f, 0));
                b.Add(ModelKit.Box(b.Paint(new Color(0.45f, 0.10f, 0.12f), 0.9f, 0.2f), new(0.44f, 0.02f, 0.28f), 0.005f), new(0, 0.25f, 0));
                b.Add(ModelKit.Box(char_, new(0.52f, 0.05f, 0.36f), 0.02f), new(0, 0.38f, -0.22f), new(-70, 0, 0));
                break;
            case "letter":
                b.Add(ModelKit.Box(paper, new(0.34f, 0.012f, 0.44f), 0.004f), new(-0.05f, 0.012f, 0), new(0, 14, 0));
                b.Add(ModelKit.Box(paper, new(0.30f, 0.012f, 0.20f), 0.004f), new(0.17f, 0.024f, 0.10f), new(0, -22, 0));
                for (int i = 0; i < 5; i++) b.Add(ModelKit.Box(ink, new(0.22f, 0.004f, 0.012f), 0.001f), new(-0.06f, 0.020f, -0.14f + i * 0.06f), new(0, 14, 0));
                break;
            default:
                // An open book: a small one is somebody's diary, a big one is the house's.
                float s = look == "diary" ? 0.8f : 1.15f;
                b.Add(ModelKit.Box(b.Paint(look == "diary" ? new Color(0.54f, 0.16f, 0.20f) : new Color(0.16f, 0.30f, 0.30f), 0.6f), new(0.60f * s, 0.03f, 0.42f * s), 0.01f), new(0, 0.015f, 0));
                foreach (float side in new[] { -1f, 1f })
                {
                    b.Add(ModelKit.Box(paper, new(0.27f * s, 0.05f, 0.37f * s), 0.012f), new(side * 0.14f * s, 0.05f, 0), new(0, 0, side * 5));
                    for (int i = 0; i < 4; i++) b.Add(ModelKit.Box(ink, new(0.19f * s, 0.004f, 0.012f), 0.001f), new(side * 0.14f * s, 0.082f, (-0.12f + i * 0.08f) * s), new(0, 0, side * 5));
                }
                break;
        }
        return b.Build("Clue");
    }

    /// <summary>One of the four things the tide can be called with: bell, bowl, flute, candle.</summary>
    public static Node3D Relic(int which)
    {
        var b = new ModelBuilder();
        switch (which)
        {
            case 0:
                var iron = b.Paint(new Color(0.17f, 0.17f, 0.20f), 0.35f, 0.05f);
                b.Add(ModelKit.Disc(iron, 0.19f, 0.06f, 0.02f), new(0, 0.05f, 0));
                b.Add(ModelKit.Box(iron, new(0.32f, 0.26f, 0.32f), 0.06f, taper: 0.55f), new(0, 0.20f, 0));
                b.Add(SoftMesh.Ball(iron, 0.09f, 0.08f, 0.09f, 14), new(0, 0.34f, 0));
                b.Add(ModelKit.Ring(iron, 0.06f, 0.018f), new(0, 0.45f, 0), new(90, 0, 0));
                break;
            case 1:
                var silver = b.Paint(new Color(0.88f, 0.90f, 0.95f), 0.15f, 0.12f);
                b.Add(ModelKit.Disc(silver, 0.10f, 0.05f, 0.02f), new(0, 0.03f, 0));
                b.Add(SoftMesh.Ball(silver, 0.24f, 0.15f, 0.24f, 20), new(0, 0.18f, 0));
                b.Add(ModelKit.Disc(b.Paint(new Color(0.20f, 0.34f, 0.40f), 0.1f), 0.20f, 0.12f, 0.02f), new(0, 0.285f, 0));
                b.Add(ModelKit.Ring(silver, 0.21f, 0.022f), new(0, 0.33f, 0));
                break;
            case 2:
                var bone = b.Paint(new Color(0.96f, 0.91f, 0.78f), 0.5f, 0.15f);
                b.Rod(bone, new(-0.28f, 0.10f, 0), new(0.28f, 0.14f, 0), 0.040f, 12);
                b.Add(SoftMesh.Ball(bone, 0.06f, 0.055f, 0.055f, 12), new(-0.29f, 0.10f, 0));
                b.Add(SoftMesh.Ball(bone, 0.05f, 0.045f, 0.045f, 12), new(0.29f, 0.14f, 0));
                var hole = b.Paint(new Color(0.10f, 0.07f, 0.06f), 0.9f);
                for (int i = 0; i < 5; i++) b.Add(ModelKit.Disc(hole, 0.014f, 0.01f, 0.002f, 10), new(-0.08f + i * 0.07f, 0.155f + i * 0.005f, 0));
                b.Add(ModelKit.Box(b.Paint(new Color(0.36f, 0.12f, 0.16f), 0.9f), new(0.30f, 0.07f, 0.20f), 0.02f), new(0, 0.035f, 0));
                break;
            default:
                var wax = b.Paint(new Color(0.08f, 0.07f, 0.09f), 0.3f);
                b.Add(ModelKit.Disc(b.Paint(Brass, 0.3f), 0.15f, 0.04f, 0.015f), new(0, 0.02f, 0));
                b.Rod(wax, new(0, 0.03f, 0), new(0, 0.42f, 0), 0.065f, 14);
                b.Add(SoftMesh.Ball(wax, 0.03f, 0.08f, 0.03f, 10), new(0.06f, 0.30f, 0.02f));
                b.Rod(b.Paint(Linen, 0.9f), new(0, 0.42f, 0), new(0.01f, 0.48f, 0), 0.008f, 6);
                break;
        }
        return b.Build("Relic");
    }

    /// <summary>Where the tide can be bound: altar, dry fountain, cradle, great lamp. Each stands in a ring of wet salt.</summary>
    public static Node3D Place(int which)
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Ring(b.Paint(Eerie, 0.4f, 0.9f), 0.60f, 0.022f), new(0, 0.02f, 0));
        if (which == 0)
        {
            var altar = MysteryProps.Altar(Eerie);
            altar.Scale = Vector3.One * 0.62f;
            return Root("Place", b.Build("Ring"), altar);
        }
        if (which == 1)
        {
            var stone = b.Paint(new Color(0.60f, 0.62f, 0.60f), 0.8f);
            b.Add(ModelKit.Disc(stone, 0.46f, 0.30f, 0.05f, 24), new(0, 0.15f, 0));
            b.Add(ModelKit.Disc(b.Paint(new Color(0.20f, 0.24f, 0.22f), 0.9f), 0.38f, 0.02f, 0.005f, 24), new(0, 0.305f, 0));
            b.Rod(stone, new(0, 0.3f, 0), new(0, 0.85f, 0), 0.07f, 12);
            b.Add(ModelKit.Disc(stone, 0.24f, 0.08f, 0.03f), new(0, 0.86f, 0));
            b.Add(SoftMesh.Ball(stone, 0.08f, 0.12f, 0.08f, 12), new(0, 0.98f, 0));
        }
        else if (which == 2)
        {
            var wood = b.Paint(PaleWood, 0.6f);
            b.Add(ModelKit.Box(wood, new(0.52f, 0.30f, 0.84f), 0.04f), new(0, 0.42f, 0));
            b.Add(ModelKit.Box(b.Paint(Linen, 0.9f), new(0.44f, 0.08f, 0.74f), 0.03f), new(0, 0.56f, 0));
            b.Add(ModelKit.Box(wood, new(0.52f, 0.34f, 0.05f), 0.03f), new(0, 0.70f, -0.40f));
            foreach (float z in new[] { -0.32f, 0.32f }) Curve(b, wood, 0.03f, new(-0.36f, 0.16f, z), new(-0.18f, 0.05f, z), new(0.18f, 0.05f, z), new(0.36f, 0.16f, z));
            foreach (float z in new[] { -0.32f, 0.32f })
            foreach (float x in new[] { -0.2f, 0.2f }) b.Rod(wood, new(x, 0.08f, z), new(x, 0.32f, z), 0.025f);
        }
        else
        {
            var iron = b.Paint(new Color(0.18f, 0.30f, 0.30f), 0.4f);
            var glass = b.Paint(new Color(0.62f, 0.86f, 0.86f), 0.05f, 0.35f);
            b.Add(ModelKit.Disc(iron, 0.42f, 0.36f, 0.04f), new(0, 0.18f, 0));
            for (int i = 0; i < 5; i++) b.Add(ModelKit.Disc(glass, 0.24f + 0.09f * Mathf.Sin((i + 0.5f) / 5 * Mathf.Pi), 0.19f, 0.05f), new(0, 0.48f + i * 0.20f, 0));
            b.Add(ModelKit.Disc(iron, 0.32f, 0.10f, 0.03f), new(0, 1.44f, 0));
            b.Add(SoftMesh.Ball(iron, 0.16f, 0.12f, 0.16f, 14), new(0, 1.54f, 0));
        }
        return b.Build("Place");
    }

    public static Node3D FlareBox()
    {
        var b = new ModelBuilder();
        var red = b.Paint(new Color(0.84f, 0.20f, 0.16f), 0.5f, 0.15f);
        b.Add(ModelKit.Box(red, new(0.62f, 0.44f, 0.42f), 0.03f), new(0, 0.26f, 0));
        b.Add(ModelKit.Box(b.Paint(Paper, 0.6f, 0.2f), new(0.40f, 0.18f, 0.43f), 0.01f), new(0, 0.28f, 0));
        foreach (float x in new[] { -0.14f, 0f, 0.14f }) b.Rod(b.Paint(Brass, 0.3f), new(x, 0.44f, 0), new(x, 0.74f, 0), 0.045f, 10);
        return b.Build("FlareBox");
    }

    public static Node3D Barrel()
    {
        var b = new ModelBuilder();
        var wood = b.Paint(new Color(0.48f, 0.32f, 0.20f), 0.7f);
        b.Add(SoftMesh.Ball(wood, 0.40f, 0.62f, 0.40f, 20), new(0, 0.45f, 0));
        foreach (float y in new[] { 0.03f, 0.87f }) b.Add(ModelKit.Disc(wood, 0.31f, 0.06f, 0.02f), new(0, y, 0));
        foreach (float y in new[] { 0.18f, 0.72f }) b.Add(ModelKit.Ring(b.Paint(Iron, 0.4f), 0.365f, 0.025f), new(0, y, 0));
        return b.Build("Barrel");
    }

    public static Node3D Bed()
    {
        var b = new ModelBuilder();
        var wood = b.Paint(Wood, 0.6f);
        b.Add(ModelKit.Box(wood, new(0.92f, 0.22f, 0.96f), 0.03f), new(0, 0.26f, 0));
        b.Add(ModelKit.Box(b.Paint(Linen, 0.9f), new(0.84f, 0.16f, 0.90f), 0.05f), new(0, 0.42f, 0));
        b.Add(ModelKit.Box(b.Paint(new Color(0.30f, 0.40f, 0.52f), 0.9f), new(0.87f, 0.09f, 0.58f), 0.04f), new(0, 0.49f, 0.17f));
        b.Add(SoftMesh.Ball(b.Paint(new Color(0.95f, 0.94f, 0.90f), 0.9f), 0.28f, 0.08f, 0.14f, 14), new(0, 0.54f, -0.29f));
        b.Add(ModelKit.Box(wood, new(0.92f, 0.86f, 0.06f), 0.03f), new(0, 0.45f, -0.46f));
        return b.Build("Bed");
    }

    public static Node3D Easel()
    {
        var b = new ModelBuilder();
        var wood = b.Paint(PaleWood, 0.6f);
        foreach (float x in new[] { -0.30f, 0.30f }) b.Rod(wood, new(x, 0, 0.18f), new(x * 0.2f, 1.6f, -0.08f), 0.025f);
        b.Rod(wood, new(0, 0, -0.36f), new(0, 1.5f, -0.08f), 0.025f);
        b.Add(ModelKit.Box(wood, new(0.72f, 0.05f, 0.10f), 0.01f), new(0, 0.62f, 0.12f));
        b.Add(ModelKit.Box(b.Paint(new Color(0.12f, 0.24f, 0.28f), 0.8f), new(0.66f, 0.72f, 0.03f), 0.01f), new(0, 1.0f, 0.06f), new(-10, 0, 0));
        b.Add(SoftMesh.Ball(b.Paint(new Color(0.60f, 0.86f, 0.80f), 0.8f, 0.2f), 0.13f, 0.17f, 0.01f, 14), new(0.04f, 1.06f, 0.075f), new(-10, 0, 0));
        return b.Build("Easel");
    }

    public static Node3D DeadPlant(int seed)
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Box(b.Paint(new Color(0.62f, 0.34f, 0.24f), 0.8f), new(0.50f, 0.46f, 0.50f), 0.05f, taper: 1.2f), new(0, 0.23f, 0));
        b.Add(ModelKit.Disc(b.Paint(new Color(0.18f, 0.13f, 0.10f), 1f), 0.24f, 0.04f, 0.01f), new(0, 0.46f, 0));
        var leaf = b.Paint(new Color(0.46f, 0.42f, 0.24f), 0.9f);
        for (int i = 0; i < 7; i++)
        {
            float a = seed * 0.7f + i * 0.9f, r = 0.30f + 0.05f * (i * seed % 4);
            float x = Mathf.Cos(a), z = Mathf.Sin(a), h = 0.95f + 0.07f * (i * 3 % 5);
            Curve(b, leaf, 0.016f, new(0, 0.46f, 0), new(x * r * 0.4f, h, z * r * 0.4f), new(x * r, h + 0.08f, z * r), new(x * r * 1.4f, h - 0.30f, z * r * 1.4f));
        }
        return b.Build("DeadPlant");
    }

    public static Node3D Stove()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(new Color(0.13f, 0.14f, 0.16f), 0.4f);
        b.Add(ModelKit.Box(iron, new(0.92f, 0.78f, 0.80f), 0.03f), new(0, 0.44f, 0));
        b.Add(ModelKit.Box(b.Paint(Iron, 0.3f), new(0.96f, 0.06f, 0.86f), 0.02f), new(0, 0.86f, 0));
        foreach (float x in new[] { -0.22f, 0.22f }) b.Add(ModelKit.Disc(iron, 0.15f, 0.03f, 0.01f), new(x, 0.90f, 0.05f));
        b.Add(ModelKit.Box(b.Paint(Brass, 0.3f), new(0.34f, 0.03f, 0.03f), 0.01f), new(0, 0.62f, 0.42f));
        b.Rod(iron, new(0, 0.88f, -0.28f), new(0, 2.3f, -0.28f), 0.09f, 14);
        return b.Build("Stove");
    }

    public static Node3D Table(float width)
    {
        var b = new ModelBuilder();
        var wood = b.Paint(Wood, 0.55f);
        b.Add(ModelKit.Box(wood, new(width, 0.07f, 0.74f), 0.02f), new(0, 0.78f, 0));
        b.Add(ModelKit.Box(wood, new(width - 0.16f, 0.14f, 0.58f), 0.01f), new(0, 0.68f, 0));
        foreach (float x in new[] { -width / 2 + 0.08f, width / 2 - 0.08f })
        foreach (float z in new[] { -0.29f, 0.29f }) b.Rod(wood, new(x, 0, z), new(x, 0.76f, z), 0.035f);
        b.Add(SoftMesh.Ball(b.Paint(Brass, 0.3f), 0.022f, 0.022f, 0.022f, 8), new(0, 0.68f, 0.30f));
        b.Add(ModelKit.Disc(b.Paint(Linen, 0.6f), 0.11f, 0.02f, 0.006f), new(width * 0.2f, 0.825f, 0.05f));
        return b.Build("Table");
    }

    public static Node3D RockingHorse()
    {
        var b = new ModelBuilder();
        var coat = b.Paint(new Color(0.88f, 0.84f, 0.78f), 0.6f);
        var red = b.Paint(new Color(0.70f, 0.20f, 0.18f), 0.6f);
        foreach (float x in new[] { -0.15f, 0.15f }) Curve(b, red, 0.03f, new(x, 0.16f, -0.48f), new(x, 0.04f, -0.2f), new(x, 0.04f, 0.2f), new(x, 0.16f, 0.48f));
        foreach (float x in new[] { -0.12f, 0.12f })
        foreach (float z in new[] { -0.24f, 0.24f }) b.Rod(coat, new(x, 0.08f, z * 1.2f), new(x * 0.8f, 0.55f, z), 0.035f);
        b.Add(SoftMesh.Ball(coat, 0.15f, 0.15f, 0.34f, 16), new(0, 0.62f, 0));
        b.Rod(coat, new(0, 0.68f, 0.24f), new(0, 0.96f, 0.36f), 0.075f, 10);
        b.Add(SoftMesh.Ball(coat, 0.075f, 0.09f, 0.16f, 14), new(0, 1.0f, 0.43f), new(20, 0, 0));
        b.Add(ModelKit.Box(red, new(0.24f, 0.06f, 0.24f), 0.02f), new(0, 0.77f, -0.02f));
        return b.Build("RockingHorse");
    }

    public static Node3D RowingBoat()
    {
        var b = new ModelBuilder();
        var hull = b.Paint(new Color(0.28f, 0.44f, 0.46f), 0.6f);
        var wood = b.Paint(PaleWood, 0.6f);
        foreach (float side in new[] { -1f, 1f })
            for (int i = 0; i < 3; i++)
                Curve(b, hull, 0.06f, new(-0.92f, 0.44f + i * 0.02f, 0), new(-0.45f, 0.14f + i * 0.15f, side * (0.22f + i * 0.07f)), new(0.45f, 0.14f + i * 0.15f, side * (0.22f + i * 0.07f)), new(0.92f, 0.44f + i * 0.02f, 0));
        b.Add(ModelKit.Box(hull, new(1.3f, 0.06f, 0.42f), 0.03f), new(0, 0.12f, 0));
        foreach (float x in new[] { -0.35f, 0.30f }) b.Add(ModelKit.Box(wood, new(0.18f, 0.04f, 0.72f), 0.01f), new(x, 0.38f, 0));
        b.Rod(wood, new(-0.7f, 0.50f, 0.18f), new(0.75f, 0.46f, -0.12f), 0.022f);
        return b.Build("RowingBoat");
    }

    public static Node3D WineRack()
    {
        var b = new ModelBuilder();
        var wood = b.Paint(Wood, 0.7f);
        foreach (float x in new[] { -0.45f, 0f, 0.45f }) b.Add(ModelKit.Box(wood, new(0.05f, 1.9f, 0.42f), 0.01f), new(x, 0.95f, -0.2f));
        for (int row = 0; row < 6; row++)
        {
            float y = 0.12f + row * 0.35f;
            b.Add(ModelKit.Box(wood, new(0.94f, 0.04f, 0.42f), 0.01f), new(0, y, -0.2f));
            if (row == 5) break;
            for (int i = 0; i < 6; i++)
            {
                if ((row * 5 + i * 3) % 7 == 0) continue;
                float x = -0.37f + i * 0.145f + (i > 2 ? 0.02f : 0);
                b.Rod(b.Paint(i % 2 == 0 ? new Color(0.14f, 0.30f, 0.20f) : new Color(0.34f, 0.18f, 0.14f), 0.2f), new(x, y + 0.08f, -0.36f), new(x, y + 0.08f, 0.02f), 0.052f, 10);
            }
        }
        return b.Build("WineRack");
    }

    public static Node3D Wardrobe()
    {
        var b = new ModelBuilder();
        var wood = b.Paint(new Color(0.36f, 0.20f, 0.15f), 0.5f);
        b.Add(ModelKit.Box(wood, new(0.94f, 1.86f, 0.60f), 0.03f), new(0, 0.95f, -0.16f));
        b.Add(ModelKit.Box(wood, new(1.0f, 0.09f, 0.68f), 0.03f), new(0, 1.90f, -0.16f));
        var panel = b.Paint(new Color(0.48f, 0.29f, 0.20f), 0.5f);
        foreach (float x in new[] { -0.23f, 0.23f })
        {
            b.Add(ModelKit.Box(panel, new(0.38f, 1.56f, 0.03f), 0.015f), new(x, 0.98f, 0.145f));
            b.Add(SoftMesh.Ball(b.Paint(Brass, 0.3f), 0.025f, 0.025f, 0.025f, 8), new(x * 0.2f, 0.95f, 0.18f));
        }
        return b.Build("Wardrobe");
    }
}
