using System;
using Brigade;
using Godot;
using Sim;
using static PropKit;

/// <summary>How the things and people of "Hold the Stairs" look.</summary>
public static class BrigadeProps
{
    public static readonly Color[] CrewColors = { new(0.36f, 0.72f, 1f), new(0.45f, 0.92f, 0.62f), new(1f, 0.58f, 0.30f), new(0.96f, 0.84f, 0.36f) };
    private static readonly Color Brass = new(0.86f, 0.66f, 0.26f), Navy = new(0.13f, 0.17f, 0.30f);

    private static readonly HeldTool Axe = new("axe", ToolHold.Shoulder, () =>
    {
        var b = new ModelBuilder();
        b.Rod(b.Paint(new Color(0.62f, 0.42f, 0.24f)), new(0, -0.1f, 0), new(0, 0.75f, 0), 0.02f);
        b.Add(ModelKit.Box(b.Paint(new Color(0.72f, 0.16f, 0.12f), 0.45f), new(0.05f, 0.16f, 0.26f), 0.015f), new(0, 0.68f, 0.05f));
        b.Add(ModelKit.Box(b.Paint(new Color(0.80f, 0.82f, 0.86f), 0.3f), new(0.03f, 0.20f, 0.05f), 0.01f), new(0, 0.68f, 0.19f));
        return b.Build("Axe");
    });

    private static Outfit Fireman(int index) => new()
    {
        Hat = HatStyle.Cloche, HatColor = Brass, HatTrim = Brass.Darkened(0.35f), Coat = CoatStyle.Jacket, CoatColor = Navy.Lerp(CrewColors[index], 0.30f), CoatTrim = CrewColors[index],
        Trousers = new(0.12f, 0.13f, 0.19f), Shoes = new(0.09f, 0.08f, 0.08f), Gloves = new(0.42f, 0.30f, 0.20f),
    };

    private static readonly Color[] Nightshirts = { new(0.88f, 0.86f, 0.80f), new(0.66f, 0.74f, 0.86f), new(0.88f, 0.70f, 0.68f), new(0.74f, 0.84f, 0.70f), new(0.86f, 0.80f, 0.60f) };

    public static Outfit OutfitOf(Person p)
    {
        if (p.IsCrew)
            return p.Id switch
            {
                0 => Fireman(0) with { FaceHair = FaceHair.Moustache, Girth = 1.08f },
                1 => Fireman(1) with { Skin = new(0.62f, 0.43f, 0.32f), Size = 1.04f },
                2 => Fireman(2) with { Hair = HairStyle.Bun, HairColor = new(0.62f, 0.34f, 0.16f), Girth = 1.02f, Tool = Axe },
                _ => Fireman(3) with { Size = 0.95f, Girth = 0.88f, Scarf = new(0.92f, 0.90f, 0.84f), Tool = HeldTools.Lantern },
            };
        var shirt = Nightshirts[p.Id % Nightshirts.Length];
        var hair = p.Id % 3;
        var plain = new Outfit
        {
            Coat = CoatStyle.LongCoat, CoatColor = shirt, CoatTrim = shirt.Darkened(0.2f), Trousers = shirt.Darkened(0.1f), Shoes = new(0.55f, 0.42f, 0.34f),
            Hair = (HairStyle)(1 + p.Id % 3), HairColor = hair == 0 ? new(0.20f, 0.13f, 0.09f) : hair == 1 ? new(0.60f, 0.42f, 0.22f) : new(0.42f, 0.20f, 0.12f),
        };
        return p.Kind switch
        {
            PersonKind.Child => plain with { Size = 0.66f, Girth = 1.05f },
            PersonKind.Old => plain with { Size = 0.94f, HairColor = new(0.86f, 0.86f, 0.84f), Scarf = new(0.55f, 0.30f, 0.34f) },
            _ => plain,
        };
    }

    public static void Register(EntityModels models)
    {
        var defs = EntityDefTable.CreateDefault();
        foreach (string door in new[] { BrigadeDefs.FlatDoor, BrigadeDefs.RoomDoor, BrigadeDefs.FrontDoor }) models.Register(door, models.For(defs["door"]));
        // What was broken has no glass any more.
        var window = models.For(defs["window"]);
        models.Register(BrigadeDefs.Window, new(shape => shape.Variant is true ? Broken(shape) : EntityProps.Window(shape))
        {
            CanBeCut = true, Variant = (e, _) => e.Get(BrigadeKeys.Broken).AsBool, Motions = window.Motions,
        });
        models.Register(BrigadeDefs.Skylight, new(_ => Hatch())
        {
            Motions = new Motion[] { new("Lid", e => e.IsOpen ? 1 : 0, 0.8f, (lid, t, _) => lid.Rotation = new Vector3(0, 0, 2.0f * t)) },
        });
        models.Register("bed", new(shape => Bed(1.85f)));
        models.Register("cot", new(_ => Bed(0.92f)));
        models.Register("wardrobe", new(_ => Wardrobe()));
        models.Register("sofa", new(_ => Sofa()));
        models.Register("dresser", new(_ => Dresser(0.95f)));
        models.Register("cupboard", new(_ => Dresser(1.45f)));
        models.Register("kitchen_table", new(_ => Table(0.88f, new Color(0.62f, 0.45f, 0.28f), cloth: false)));
        models.Register("parlour_table", new(_ => Table(0.80f, new Color(0.40f, 0.25f, 0.17f), cloth: true)));
        models.Register("stove", new(_ => Stove()));
        models.Register("fire_engine", new(_ => FireEngine()));
        models.Register("hydrant", new(_ => Hydrant()));
        models.Register("street_lamp", new(_ => GasLamp()));
    }

    private static Node3D Broken(EntityShape shape)
    {
        // The frame of the usual window with a few shards left in it.
        var b = new ModelBuilder();
        var frame = b.Paint(new Color(0.20f, 0.17f, 0.15f));
        float half = shape.Size.X / 2 - 0.08f, top = Mathf.Min(shape.Size.Y, shape.Height);
        foreach (float side in new[] { -1f, 1f }) b.Add(ModelKit.Box(frame, new(0.1f, top, 0.14f), 0.01f), new(side * half, top / 2, 0));
        b.Add(ModelKit.Box(frame, new(2 * half + 0.1f, 0.07f, 0.2f), 0.01f), new(0, 0.035f, 0));
        if (!shape.IsCut) b.Add(ModelKit.Box(frame, new(2 * half + 0.1f, 0.08f, 0.14f), 0.01f), new(0, top - 0.04f, 0));
        var glass = b.Paint(new Color(0.65f, 0.78f, 0.85f, 0.7f), 0.1f);
        for (int i = 0; i < 4; i++) b.Add(ModelKit.Box(glass, new(0.13f, 0.10f + 0.05f * (i % 3), 0.012f), 0.004f, taper: 0.1f), new(-0.3f + 0.2f * i, 0.13f, 0));
        return Root("BrokenWindow", b.Build("Frame"));
    }

    private static Node3D Hatch()
    {
        var b = new ModelBuilder();
        var wood = b.Paint(new Color(0.55f, 0.20f, 0.16f));
        b.Add(ModelKit.Box(wood, new(0.98f, 0.07f, 0.98f), 0.02f), new(0.49f, 0.05f, 0));
        b.Add(ModelKit.Box(b.Paint(new Color(0.60f, 0.72f, 0.82f), 0.15f), new(0.7f, 0.03f, 0.7f), 0.01f), new(0.49f, 0.09f, 0));
        var lid = Root("Lid", b.Build("Board"));
        lid.Position = new Vector3(-0.49f, 0, 0);
        return Root("Hatch", lid);
    }

    private static Node3D Bed(float length)
    {
        var b = new ModelBuilder();
        var wood = b.Paint(new Color(0.42f, 0.27f, 0.17f));
        float end = length / 2;
        b.Add(ModelKit.Box(wood, new(0.86f, 0.22f, length), 0.03f), new(0, 0.24f, 0));
        b.Add(ModelKit.Box(wood, new(0.90f, 0.85f, 0.07f), 0.03f), new(0, 0.43f, -end + 0.03f));
        b.Add(ModelKit.Box(wood, new(0.90f, 0.55f, 0.07f), 0.03f), new(0, 0.28f, end - 0.03f));
        b.Add(ModelKit.Box(b.Paint(new Color(0.90f, 0.88f, 0.82f)), new(0.80f, 0.16f, length - 0.14f), 0.06f), new(0, 0.42f, 0));
        b.Add(ModelKit.Box(b.Paint(new Color(0.56f, 0.26f, 0.28f)), new(0.84f, 0.12f, length * 0.6f), 0.05f), new(0, 0.48f, length * 0.16f));
        b.Add(ModelKit.Box(b.Paint(new Color(0.96f, 0.95f, 0.92f)), new(0.56f, 0.12f, 0.28f), 0.06f), new(0, 0.54f, -end + 0.26f));
        return Root("Bed", b.Build("Bed"));
    }

    private static Node3D Wardrobe()
    {
        var b = new ModelBuilder();
        var wood = b.Paint(new Color(0.38f, 0.23f, 0.14f));
        var dark = b.Paint(new Color(0.24f, 0.14f, 0.09f));
        b.Add(ModelKit.Box(wood, new(0.90f, 1.75f, 0.62f), 0.03f), new(0, 0.90f, -0.12f));
        b.Add(ModelKit.Box(dark, new(0.98f, 0.10f, 0.70f), 0.03f), new(0, 1.80f, -0.12f));
        foreach (float x in new[] { -0.215f, 0.215f }) b.Add(ModelKit.Box(dark, new(0.36f, 1.4f, 0.03f), 0.01f), new(x, 0.95f, 0.20f));
        b.Add(SoftMesh.Ball(b.Paint(Brass, 0.3f), 0.025f, 0.025f, 0.025f, 8), new(0.03f, 0.95f, 0.23f));
        return Root("Wardrobe", b.Build("Wardrobe"));
    }

    private static Node3D Sofa()
    {
        var b = new ModelBuilder();
        var cloth = b.Paint(new Color(0.26f, 0.42f, 0.36f), 0.9f);
        var light = b.Paint(new Color(0.33f, 0.52f, 0.44f), 0.9f);
        b.Add(ModelKit.Box(cloth, new(1.85f, 0.34f, 0.72f), 0.08f), new(0, 0.26f, 0));
        b.Add(ModelKit.Box(cloth, new(1.85f, 0.62f, 0.2f), 0.09f), new(0, 0.56f, -0.30f));
        foreach (float x in new[] { -0.86f, 0.86f }) b.Add(ModelKit.Box(cloth, new(0.18f, 0.42f, 0.74f), 0.08f), new(x, 0.42f, 0));
        foreach (float x in new[] { -0.38f, 0.38f }) b.Add(ModelKit.Box(light, new(0.72f, 0.14f, 0.52f), 0.06f), new(x, 0.48f, 0.06f));
        return Root("Sofa", b.Build("Sofa"));
    }

    private static Node3D Dresser(float height)
    {
        var b = new ModelBuilder();
        var wood = b.Paint(new Color(0.50f, 0.33f, 0.20f));
        b.Add(ModelKit.Box(wood, new(0.92f, height, 0.55f), 0.03f), new(0, height / 2 + 0.02f, -0.14f));
        for (float y = 0.22f; y < height - 0.1f; y += 0.30f)
        {
            b.Add(ModelKit.Box(b.Paint(new Color(0.60f, 0.42f, 0.27f)), new(0.80f, 0.24f, 0.03f), 0.01f), new(0, y, 0.15f));
            b.Add(SoftMesh.Ball(b.Paint(Brass, 0.3f), 0.025f, 0.025f, 0.025f, 8), new(0, y, 0.18f));
        }
        b.Add(ModelKit.Disc(b.Paint(new Color(0.78f, 0.82f, 0.88f)), 0.08f, 0.18f, 0.02f), new(0.22f, height + 0.11f, -0.12f));
        return Root("Dresser", b.Build("Dresser"));
    }

    private static Node3D Table(float width, Color color, bool cloth)
    {
        var b = new ModelBuilder();
        var wood = b.Paint(color);
        b.Add(ModelKit.Box(wood, new(width, 0.06f, width), 0.02f), new(0, 0.74f, 0));
        foreach (float x in new[] { -1f, 1f }) foreach (float z in new[] { -1f, 1f })
            b.Rod(wood, new(x * width * 0.42f, 0, z * width * 0.42f), new(x * width * 0.42f, 0.74f, z * width * 0.42f), 0.035f);
        if (cloth) b.Add(ModelKit.Box(b.Paint(new Color(0.86f, 0.80f, 0.68f)), new(width + 0.04f, 0.16f, width + 0.04f), 0.03f), new(0, 0.71f, 0));
        b.Add(ModelKit.Disc(b.Paint(new Color(0.90f, 0.90f, 0.92f)), 0.12f, 0.03f, 0.01f), new(0.1f, 0.80f, 0.12f));
        return Root("Table", b.Build("Table"));
    }

    private static Node3D Stove()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(new Color(0.16f, 0.16f, 0.18f), 0.45f);
        b.Add(ModelKit.Box(iron, new(0.86f, 0.74f, 0.70f), 0.04f), new(0, 0.44f, -0.06f));
        b.Add(ModelKit.Box(b.Paint(new Color(0.26f, 0.26f, 0.29f), 0.4f), new(0.92f, 0.05f, 0.76f), 0.02f), new(0, 0.84f, -0.06f));
        b.Add(ModelKit.Box(b.Paint(new Color(1f, 0.50f, 0.18f), 0.5f, 1.2f), new(0.30f, 0.16f, 0.02f), 0.01f), new(-0.18f, 0.42f, 0.30f));
        b.Rod(iron, new(0.26f, 0.84f, -0.26f), new(0.26f, 2.4f, -0.26f), 0.07f, 10);
        b.Add(ModelKit.Disc(b.Paint(new Color(0.70f, 0.42f, 0.26f), 0.35f), 0.16f, 0.16f, 0.02f), new(-0.18f, 0.94f, -0.02f));
        return Root("Stove", b.Build("Stove"));
    }

    /// <summary>A steam pump on a red carriage, two cells wide and four long.</summary>
    private static Node3D FireEngine()
    {
        var b = new ModelBuilder();
        var red = b.Paint(new Color(0.72f, 0.12f, 0.10f), 0.35f);
        var iron = b.Paint(new Color(0.15f, 0.15f, 0.17f), 0.5f);
        var brass = b.Paint(Brass, 0.25f);
        b.Add(ModelKit.Box(red, new(1.25f, 0.22f, 3.5f), 0.05f), new(0, 0.78f, 0));
        b.Add(ModelKit.Box(red, new(1.35f, 0.55f, 1.0f), 0.08f), new(0, 1.12f, 1.15f));
        b.Add(ModelKit.Box(b.Paint(new Color(0.30f, 0.18f, 0.12f)), new(1.25f, 0.12f, 0.5f), 0.05f), new(0, 1.46f, 1.15f));
        b.Add(ModelKit.Disc(brass, 0.48f, 1.25f, 0.08f, 24), new(0, 1.52f, -0.85f));
        b.Add(ModelKit.Disc(iron, 0.52f, 0.10f, 0.03f, 24), new(0, 1.25f, -0.85f));
        b.Add(ModelKit.Disc(iron, 0.30f, 0.30f, 0.05f, 20), new(0, 2.28f, -0.85f));
        b.Add(ModelKit.Disc(b.Paint(new Color(0.92f, 0.92f, 0.88f)), 0.13f, 0.04f, 0.01f), new(0.36f, 1.70f, -0.52f), new(90, 45, 0));
        b.Rod(brass, new(-0.45f, 1.0f, 0.1f), new(-0.45f, 1.7f, 0.1f), 0.06f);
        b.Rod(brass, new(0.45f, 1.0f, 0.1f), new(0.45f, 1.7f, 0.1f), 0.06f);
        // The hose reel.
        b.Add(ModelKit.Disc(b.Paint(new Color(0.78f, 0.70f, 0.52f), 0.9f), 0.40f, 0.70f, 0.04f, 20), new(0, 1.28f, 0.1f), new(0, 0, 90));
        foreach (var (z, r) in new[] { (-1.15f, 0.66f), (1.2f, 0.52f) })
        foreach (float x in new[] { -0.80f, 0.80f })
        {
            b.Add(ModelKit.Ring(red, r, 0.10f), new(x, r, z), new(0, 0, 90));
            b.Add(ModelKit.Disc(brass, 0.10f, 0.18f, 0.02f), new(x, r, z), new(0, 0, 90));
            for (int i = 0; i < 6; i++)
            {
                var out_ = new Vector3(0, Mathf.Sin(i * Mathf.Pi / 3), Mathf.Cos(i * Mathf.Pi / 3)) * r;
                b.Rod(red, new(x, r, z), new Vector3(x, r, z) + out_, 0.03f, 6);
            }
        }
        var root = Root("FireEngine", b.Build("Engine"));
        foreach (float x in new[] { -0.7f, 0.7f })
        {
            var lamp = new ModelBuilder();
            lamp.Add(ModelKit.Disc(lamp.Paint(new Color(1f, 0.80f, 0.45f), 0.4f, 2f), 0.11f, 0.24f, 0.04f), Vector3.Zero);
            var part = lamp.Build("Lamp");
            part.Position = new Vector3(x, 1.65f, 1.68f);
            root.AddChild(part);
        }
        root.AddChild(new OmniLight3D { Position = new Vector3(0, 2.0f, 1.9f), LightColor = new Color(1f, 0.80f, 0.50f), LightEnergy = 1.3f, OmniRange = 6 });
        return root;
    }

    private static Node3D Hydrant()
    {
        var b = new ModelBuilder();
        var red = b.Paint(new Color(0.80f, 0.16f, 0.12f), 0.4f);
        b.Add(ModelKit.Disc(red, 0.20f, 0.10f, 0.02f), new(0, 0.05f, 0));
        b.Add(ModelKit.Disc(red, 0.14f, 0.75f, 0.04f), new(0, 0.45f, 0));
        b.Add(SoftMesh.Ball(red, 0.17f, 0.13f, 0.17f, 12), new(0, 0.85f, 0));
        b.Rod(b.Paint(Brass, 0.3f), new(-0.27f, 0.60f, 0), new(0.27f, 0.60f, 0), 0.07f, 12);
        return Root("Hydrant", b.Build("Hydrant"));
    }

    private static Node3D GasLamp()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(new Color(0.12f, 0.14f, 0.15f), 0.5f);
        b.Add(ModelKit.Disc(iron, 0.18f, 0.20f, 0.03f), new(0, 0.10f, 0));
        b.Rod(iron, new(0, 0.1f, 0), new(0, 2.9f, 0), 0.05f, 10);
        b.Rod(iron, new(-0.28f, 2.6f, 0), new(0.28f, 2.6f, 0), 0.025f);
        b.Add(ModelKit.Box(b.Paint(new Color(1f, 0.84f, 0.52f), 0.4f, 1.8f), new(0.26f, 0.36f, 0.26f), 0.03f, taper: 1.25f), new(0, 3.08f, 0));
        b.Add(ModelKit.Box(iron, new(0.42f, 0.16f, 0.42f), 0.03f, taper: 0.2f), new(0, 3.34f, 0));
        var root = Root("GasLamp", b.Build("Post"));
        root.AddChild(new OmniLight3D { Position = new Vector3(0, 2.8f, 0), LightColor = new Color(1f, 0.80f, 0.50f), LightEnergy = 2.0f, OmniRange = 9 });
        return root;
    }
}
