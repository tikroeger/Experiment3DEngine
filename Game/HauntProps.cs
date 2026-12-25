using System;
using System.Collections.Generic;
using Godot;
using NoticeToQuit;
using Sim;
using static PropKit;

/// <summary>How the things and people of "Notice to Quit" look: which model goes with which type, and the few models only it needs.</summary>
public static class HauntProps
{
    public static readonly Color[] Colors = { new(0.96f, 0.66f, 0.36f), new(0.55f, 0.80f, 0.50f), new(0.50f, 0.72f, 0.98f) };

    private static readonly Outfit[] Three =
    {
        new() // Nell, the niece
        {
            Size = 0.95f, Girth = 0.90f, Skin = new(0.88f, 0.68f, 0.56f), Hair = HairStyle.Bob, HairColor = new(0.46f, 0.20f, 0.10f), Coat = CoatStyle.LongCoat,
            CoatColor = new(0.66f, 0.36f, 0.18f), CoatTrim = new(0.96f, 0.66f, 0.36f), Trousers = new(0.24f, 0.20f, 0.22f), Scarf = new(0.92f, 0.84f, 0.68f), ScarfStripe = new(0.66f, 0.36f, 0.18f),
        },
        new() // Tobit, from next door
        {
            Size = 1.05f, Girth = 1.20f, Skin = new(0.92f, 0.74f, 0.62f), Hair = HairStyle.None, FaceHair = FaceHair.Moustache, HairColor = new(0.70f, 0.68f, 0.64f),
            Hat = HatStyle.FlatCap, HatColor = new(0.28f, 0.32f, 0.22f), CoatColor = new(0.30f, 0.46f, 0.28f), CoatTrim = new(0.20f, 0.28f, 0.18f), Trousers = new(0.30f, 0.26f, 0.20f),
        },
        new() // Imre, from the council
        {
            Size = 1.02f, Girth = 0.88f, Skin = new(0.66f, 0.46f, 0.34f), Hair = HairStyle.Short, HairColor = new(0.08f, 0.07f, 0.08f),
            CoatColor = new(0.24f, 0.36f, 0.56f), CoatTrim = new(0.80f, 0.84f, 0.92f), Trousers = new(0.14f, 0.16f, 0.22f), Shoes = new(0.08f, 0.08f, 0.09f),
        },
    };

    /// <summary>A man in his shirtsleeves, all of one pale colour.</summary>
    private static readonly Outfit Lodger = new()
    {
        Size = 1.06f, Girth = 0.80f, Skin = new(0.74f, 0.82f, 0.84f), Hair = HairStyle.Short, HairColor = new(0.56f, 0.64f, 0.68f), FaceHair = FaceHair.Moustache,
        CoatColor = new(0.78f, 0.86f, 0.88f), CoatTrim = new(0.50f, 0.60f, 0.66f), Trousers = new(0.36f, 0.44f, 0.50f), Shoes = new(0.30f, 0.36f, 0.40f),
    };

    public static Outfit OutfitOf(HauntGame game, Agent agent) => game.IsVisitor(agent) ? Three[IndexOf(game, agent)] : Lodger;
    public static int IndexOf(HauntGame game, Agent agent)
    {
        for (int i = 0; i < game.Visitors.Count; i++) if (game.Visitors[i] == agent) return i;
        return 0;
    }

    private static readonly Color Wood = new(0.36f, 0.23f, 0.14f), Dark = new(0.22f, 0.14f, 0.09f), Brass = new(0.80f, 0.62f, 0.30f), China = new(0.90f, 0.92f, 0.94f), Blue = new(0.26f, 0.40f, 0.62f);

    /// <param name="last">What a value of a thing was when one of the three last saw it: what nobody sees must not be seen to change.</param>
    public static void Register(EntityModels models, Func<Entity, string, EntityValue> last)
    {
        var defs = EntityDefTable.CreateDefault();
        models.Register(HauntDefs.Door, models.For(defs["door"]));
        void Fixed(string type, Func<Node3D> build) => models.Register(type, new(_ => build()));
        void Changing(string type, Func<object, Node3D> build, Func<Entity, object> of) => models.Register(type, new(shape => build(shape.Variant!)) { Variant = (e, _) => of(e) });

        Changing(HauntDefs.KitchenTable, v => KitchenTable((string)v), e => last(e, HauntKeys.OnTable).AsText);
        Changing(HauntDefs.Dresser, v => Dresser((bool)v), e => last(e, HauntKeys.Empty).AsBool);
        Changing(HauntDefs.CoatStand, v => CoatStand((int)v), e => (int)last(e, HauntKeys.Coats).AsNumber);
        Changing(HauntDefs.Piano, v => UprightPiano((bool)v), e => last(e, HauntKeys.Turned).AsBool);
        Changing(HauntDefs.Pile, v => Pile((int)v), e => (int)last(e, HauntKeys.Crates).AsNumber);
        Changing(HauntDefs.SideTable, v => SideTable((string)v), e => e.Get(HauntKeys.Shows).AsText);
        Changing(HauntDefs.Desk, v => Desk((string)v), e => e.Get(HauntKeys.Shows).AsText);

        Fixed(HauntDefs.Hearth, HearthFire);
        Fixed("stove", Stove);
        Fixed("sink", Sink);
        Fixed("clock", () => MysteryProps.GrandfatherClock(9f, Wood));
        Fixed("bookcase", () => MysteryProps.Bookcase(0.96f, 3, Wood));
        Fixed("armchair", () => MysteryProps.Armchair(new Color(0.46f, 0.20f, 0.20f)));
        Fixed("chair", Chair);
        Fixed("shrub", Shrub);
        Fixed("bed", Bed);
        Fixed("wall_mirror", WallMirror);
        Fixed(HauntDefs.LodgerTable, LodgerTable);
        models.Register(HauntDefs.OilLamp, new(_ => OilLamp()) { HeldSize = 0.42f });
        models.Register(HauntDefs.HandMirror, new(_ => HandMirror()) { HeldSize = 0.44f });
        models.Register(HauntDefs.Crate, new(_ => MuseumProps.Crate(0.6f, "CHINA")) { HeldSize = 0.55f });
        models.Register(HauntDefs.RentBook, new(_ => Book()) { HeldSize = 0.28f });
        models.Register(HauntDefs.RoomKey, new(_ => Key()) { HeldSize = 0.22f });
    }

    private static Node3D At(Node3D node, float x, float y, float z, float turn = 0)
    {
        node.Position = new Vector3(x, y, z);
        node.RotationDegrees = new Vector3(0, turn, 0);
        return Root(node.Name + "At", node);
    }

    private static void Legs(ModelBuilder b, Material paint, float w, float d, float h, float thick = 0.035f)
    {
        foreach (float x in new[] { -w, w })
        foreach (float z in new[] { -d, d }) b.Rod(paint, new(x, 0, z), new(x, h, z), thick);
    }

    // ---- kitchen ----

    private static Node3D KitchenTable(string on)
    {
        var b = new ModelBuilder();
        var wood = b.Paint(new Color(0.58f, 0.42f, 0.27f), 0.7f);
        b.Add(ModelKit.Box(wood, new(1.86f, 0.07f, 1.7f), 0.03f), new(0, 0.76f, 0));
        Legs(b, wood, 0.78f, 0.70f, 0.74f, 0.05f);
        var china = b.Paint(China, 0.3f);
        var blue = b.Paint(Blue, 0.4f);
        const float top = 0.80f;
        if (on == Table.China)
        {
            for (int i = 0; i < 3; i++)
            for (int k = 0; k < 4 - i; k++) b.Add(ModelKit.Disc(k % 2 == 0 ? china : blue, 0.15f - 0.02f * i, 0.025f, 0.01f), new(-0.5f + 0.45f * i, top + 0.02f + 0.03f * k, 0.25f - 0.2f * i));
            for (int i = 0; i < 4; i++) b.Add(ModelKit.Disc(china, 0.05f, 0.09f, 0.02f), new(0.35f + 0.13f * (i % 2), top + 0.05f, 0.3f + 0.13f * (i / 2)));
            b.Add(SoftMesh.Ball(blue, 0.13f, 0.12f, 0.13f), new(0.55f, top + 0.11f, -0.35f));
        }
        else if (on == Table.Laid)
        {
            // A white cloth, and four places: three alike, and one with a card.
            b.Add(ModelKit.Box(b.Paint(new Color(0.95f, 0.94f, 0.90f), 0.85f), new(1.5f, 0.012f, 1.5f), 0.01f), new(0, top + 0.004f, 0));
            var steel = b.Paint(new Color(0.75f, 0.77f, 0.80f), 0.25f);
            for (int i = 0; i < 4; i++)
            {
                var place = i switch { 0 => new Vector3(-0.42f, 0, 0.48f), 1 => new(0.42f, 0, 0.48f), 2 => new(-0.42f, 0, -0.48f), _ => new Vector3(0.42f, 0, -0.48f) };
                b.Add(ModelKit.Disc(blue, 0.17f, 0.02f, 0.01f), place + new Vector3(0, top + 0.02f, 0));
                b.Add(ModelKit.Disc(china, 0.14f, 0.03f, 0.01f), place + new Vector3(0, top + 0.03f, 0));
                foreach (float x in new[] { -0.23f, 0.23f }) b.Add(ModelKit.Box(steel, new(0.022f, 0.01f, 0.24f), 0.004f), place + new Vector3(x, top + 0.02f, 0));
                b.Add(ModelKit.Disc(china, 0.05f, 0.10f, 0.02f), place + new Vector3(0.2f, top + 0.06f, place.Z > 0 ? -0.24f : 0.24f));
                if (i == 3) b.Add(ModelKit.Box(b.Paint(new Color(1f, 0.98f, 0.86f), 0.8f, 0.35f), new(0.17f, 0.11f, 0.012f), 0.004f), place + new Vector3(-0.02f, top + 0.09f, 0.22f), new(-12, 0, 0));
            }
            b.Rod(b.Paint(new Color(0.96f, 0.95f, 0.88f), 0.6f, 0.4f), new(0, top, 0), new(0, top + 0.26f, 0), 0.022f);
            b.Add(SoftMesh.Ball(b.Paint(new Color(1f, 0.80f, 0.40f), 0.3f, 3f), 0.018f, 0.04f, 0.018f), new(0, top + 0.31f, 0));
        }
        return b.Build("KitchenTable");
    }

    private static Node3D Dresser(bool empty)
    {
        var b = new ModelBuilder();
        var wood = b.Paint(new Color(0.30f, 0.40f, 0.38f), 0.6f);
        var inside = b.Paint(new Color(0.18f, 0.24f, 0.23f), 0.8f);
        b.Add(ModelKit.Box(wood, new(1.8f, 0.86f, 0.62f), 0.03f), new(0, 0.43f, -0.12f));
        b.Add(ModelKit.Box(inside, new(1.7f, 1.0f, 0.05f), 0.01f), new(0, 1.36f, -0.40f));
        foreach (float x in new[] { -0.86f, 0.86f }) b.Add(ModelKit.Box(wood, new(0.06f, 1.04f, 0.32f), 0.02f), new(x, 1.38f, -0.27f));
        foreach (float y in new[] { 1.18f, 1.52f, 1.88f }) b.Add(ModelKit.Box(wood, new(1.76f, 0.04f, 0.32f), 0.01f), new(0, y, -0.27f));
        foreach (float x in new[] { -0.45f, 0.45f }) b.Add(SoftMesh.Ball(b.Paint(Brass, 0.3f), 0.03f, 0.03f, 0.03f), new(x, 0.62f, 0.2f));
        if (!empty)
        {
            var china = b.Paint(China, 0.3f);
            for (int i = 0; i < 6; i++) b.Add(ModelKit.Disc(i % 2 == 0 ? china : b.Paint(Blue, 0.4f), 0.13f, 0.02f, 0.008f), new(-0.66f + 0.265f * i, 1.34f, -0.33f), new(78, 0, 0));
            for (int i = 0; i < 5; i++) b.Add(ModelKit.Disc(china, 0.055f, 0.10f, 0.02f), new(-0.6f + 0.3f * i, 1.59f, -0.27f));
        }
        return b.Build("Dresser");
    }

    private static Node3D Stove()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(new Color(0.15f, 0.16f, 0.18f), 0.5f);
        b.Add(ModelKit.Box(iron, new(0.88f, 0.82f, 0.74f), 0.04f), new(0, 0.45f, -0.05f));
        b.Add(ModelKit.Box(b.Paint(new Color(0.26f, 0.27f, 0.30f), 0.4f), new(0.60f, 0.34f, 0.03f), 0.02f), new(0, 0.44f, 0.33f));
        foreach (float x in new[] { -0.2f, 0.2f }) b.Add(ModelKit.Disc(b.Paint(new Color(0.30f, 0.31f, 0.34f), 0.4f), 0.15f, 0.02f), new(x, 0.87f, 0));
        b.Rod(iron, new(-0.25f, 0.85f, -0.28f), new(-0.25f, 2.6f, -0.28f), 0.09f, 12);
        b.Add(SoftMesh.Ball(b.Paint(new Color(0.55f, 0.20f, 0.16f), 0.3f), 0.15f, 0.12f, 0.15f), new(0.2f, 0.98f, 0));
        return b.Build("Stove");
    }

    private static Node3D Sink()
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Box(b.Paint(Wood, 0.7f), new(0.92f, 0.70f, 0.62f), 0.03f), new(0, 0.35f, -0.12f));
        b.Add(ModelKit.Box(b.Paint(China, 0.3f), new(0.92f, 0.20f, 0.66f), 0.05f), new(0, 0.80f, -0.10f));
        b.Add(ModelKit.Box(b.Paint(new Color(0.40f, 0.44f, 0.48f), 0.4f), new(0.70f, 0.02f, 0.44f), 0.01f), new(0, 0.895f, -0.08f));
        Curve(b, b.Paint(Brass, 0.3f), 0.02f, new(0, 0.9f, -0.38f), new(0, 1.15f, -0.38f), new(0, 1.2f, -0.26f), new(0, 1.12f, -0.18f));
        return b.Build("Sink");
    }

    // ---- hall ----

    private static Node3D CoatStand(int coats)
    {
        var b = new ModelBuilder();
        var wood = b.Paint(Dark, 0.5f);
        b.Add(ModelKit.Disc(wood, 0.26f, 0.06f, 0.02f), new(0, 0.03f, 0));
        b.Rod(wood, new(0, 0.03f, 0), new(0, 1.85f, 0), 0.035f, 10);
        b.Add(SoftMesh.Ball(wood, 0.06f, 0.06f, 0.06f), new(0, 1.88f, 0));
        // Those of the three, in their colours, and one that is nobody's.
        var cloth = new[] { new Color(0.66f, 0.36f, 0.18f), new Color(0.30f, 0.46f, 0.28f), new Color(0.24f, 0.36f, 0.56f), new Color(0.80f, 0.82f, 0.78f) };
        for (int i = 0; i < 4; i++)
        {
            float a = Mathf.Pi / 4 + i * Mathf.Pi / 2;
            var out_ = new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a));
            b.Rod(wood, new Vector3(0, 1.55f, 0), out_ * 0.24f + new Vector3(0, 1.70f, 0), 0.018f);
            if (i >= coats) continue;
            var paint = b.Paint(cloth[i].Darkened(0.12f), 0.9f);
            b.Add(ModelKit.Box(paint, new(0.32f, 0.98f, 0.15f), 0.07f, taper: 0.55f), out_ * 0.25f + new Vector3(0, 1.12f, 0), new(0, Mathf.RadToDeg(a), 0));
        }
        return b.Build("CoatStand");
    }

    private static Node3D Pile(int crates)
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Box(b.Paint(new Color(0.42f, 0.36f, 0.24f), 0.95f), new(0.92f, 0.02f, 0.92f), 0.01f), new(0, 0.01f, 0));
        b.Add(ModelKit.Box(b.Paint(new Color(0.50f, 0.22f, 0.16f), 0.6f), new(0.55f, 0.36f, 0.22f), 0.05f), new(-0.1f, 0.20f, -0.30f), new(0, 8, 0));
        b.Rod(b.Paint(Dark, 0.5f), new(-0.2f, 0.42f, -0.31f), new(0f, 0.42f, -0.29f), 0.02f);
        var root = Root("Pile", b.Build("Mat"));
        for (int i = 0; i < Math.Min(crates, 3); i++)
        {
            var crate = MuseumProps.Crate(0.42f, "CHINA");
            crate.Position = new Vector3(i == 1 ? 0.24f : -0.2f, i == 2 ? 0.42f : 0.02f, 0.18f);
            crate.RotationDegrees = new Vector3(0, i * 7 - 4, 0);
            root.AddChild(crate);
        }
        return root;
    }

    private static Node3D WallMirror()
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Box(b.Paint(Brass, 0.4f), new(0.74f, 1.34f, 0.05f), 0.03f), new(0, 1.15f, 0.03f));
        b.Add(ModelKit.Box(b.Paint(new Color(0.62f, 0.78f, 0.84f), 0.05f, 0.25f), new(0.62f, 1.22f, 0.02f), 0.01f), new(0, 1.15f, 0.055f));
        b.Add(SoftMesh.Ball(b.Paint(Brass, 0.4f), 0.12f, 0.07f, 0.04f), new(0, 1.84f, 0.04f));
        return b.Build("WallMirror");
    }

    // ---- parlour and study ----

    private static Node3D HearthFire()
    {
        var b = new ModelBuilder();
        var stone = b.Paint(new Color(0.46f, 0.42f, 0.38f), 0.85f);
        foreach (float x in new[] { -0.40f, 0.40f }) b.Add(ModelKit.Box(stone, new(0.18f, 0.98f, 0.60f), 0.03f), new(x, 0.49f, -0.18f));
        b.Add(ModelKit.Box(stone, new(1.0f, 0.16f, 0.72f), 0.03f), new(0, 1.04f, -0.14f));
        b.Add(ModelKit.Box(b.Paint(new Color(0.07f, 0.06f, 0.06f), 0.95f), new(0.64f, 0.94f, 0.08f), 0.01f), new(0, 0.48f, -0.42f));
        b.Add(ModelKit.Box(stone, new(0.96f, 0.05f, 0.80f), 0.02f), new(0, 0.025f, 0));
        foreach (float x in new[] { -0.14f, 0.02f, 0.16f }) b.Rod(b.Paint(Dark, 0.9f), new(x - 0.12f, 0.10f, -0.05f), new(x + 0.10f, 0.14f, -0.24f), 0.05f);
        var flames = new ModelBuilder();
        for (int i = 0; i < 5; i++)
        {
            float h = 0.14f + 0.07f * (i % 3);
            flames.Add(SoftMesh.Ball(flames.Paint(i % 2 == 0 ? new Color(1f, 0.48f, 0.12f) : new Color(1f, 0.74f, 0.26f), 0.5f, 2.6f), 0.06f, h, 0.05f), new(-0.2f + 0.1f * i, 0.14f + h * 0.8f, -0.16f + 0.03f * (i % 2)));
        }
        var root = Root("Hearth", b.Build("Stone"), flames.Build("Flames"));
        root.AddChild(new OmniLight3D { Name = "Light", Position = new Vector3(0, 0.75f, 0.55f), LightColor = new Color(1f, 0.56f, 0.24f), LightEnergy = FireEnergy, OmniRange = 6.5f, ShadowEnabled = true });
        return root;
    }

    public const float FireEnergy = 2.6f, OilEnergy = 1.7f;

    private static Node3D UprightPiano(bool turned)
    {
        var b = new ModelBuilder();
        var wood = b.Paint(new Color(0.20f, 0.11f, 0.08f), 0.3f);
        b.Add(ModelKit.Box(wood, new(1.66f, 1.22f, 0.36f), 0.03f), new(0, 0.63f, -0.28f));
        b.Add(ModelKit.Box(wood, new(1.74f, 0.05f, 0.44f), 0.02f), new(0, 1.26f, -0.26f));
        b.Add(ModelKit.Box(wood, new(1.66f, 0.10f, 0.40f), 0.02f), new(0, 0.68f, 0.04f));
        foreach (float x in new[] { -0.78f, 0.78f }) b.Rod(wood, new(x, 0, 0.18f), new(x, 0.66f, 0.18f), 0.04f);
        b.Add(ModelKit.Box(b.Paint(new Color(0.94f, 0.92f, 0.84f), 0.3f), new(1.46f, 0.03f, 0.20f), 0.005f), new(0, 0.745f, 0.10f));
        var black = b.Paint(new Color(0.05f, 0.05f, 0.06f), 0.3f);
        for (int i = 0; i < 19; i++) if (i % 7 is not (2 or 6)) b.Add(ModelKit.Box(black, new(0.03f, 0.03f, 0.11f), 0.004f), new(-0.68f + 0.075f * i, 0.77f, 0.06f));
        var page = b.Paint(new Color(0.96f, 0.94f, 0.86f), 0.9f, 0.12f);
        // The last page lies open on the other side.
        b.Add(ModelKit.Box(page, new(0.24f, 0.32f, 0.01f), 0.003f), new(-0.13f, 1.02f, -0.07f), new(-14, 0, turned ? 5 : 0));
        if (turned) b.Add(ModelKit.Box(page, new(0.24f, 0.32f, 0.02f), 0.003f), new(-0.13f, 1.03f, -0.055f), new(-14, 0, -3));
        else b.Add(ModelKit.Box(page, new(0.24f, 0.32f, 0.02f), 0.003f), new(0.13f, 1.02f, -0.07f), new(-14, 0, 0));
        var stool = OperaProps.Stool(new Color(0.46f, 0.20f, 0.20f));
        stool.Position = new Vector3(0, 0, 0.30f);
        stool.Scale = Vector3.One * 0.8f;
        return Root("Piano", b.Build("Case"), stool);
    }

    private static Node3D Chair()
    {
        var b = new ModelBuilder();
        var wood = b.Paint(new Color(0.42f, 0.27f, 0.16f), 0.6f);
        Legs(b, wood, 0.19f, 0.19f, 0.46f, 0.022f);
        b.Add(ModelKit.Box(b.Paint(new Color(0.30f, 0.36f, 0.42f), 0.9f), new(0.46f, 0.06f, 0.46f), 0.03f), new(0, 0.48f, 0));
        foreach (float x in new[] { -0.19f, 0f, 0.19f }) b.Rod(wood, new(x, 0.46f, -0.20f), new(x, 1.02f, -0.26f), 0.02f);
        b.Add(ModelKit.Box(wood, new(0.46f, 0.10f, 0.035f), 0.02f), new(0, 1.02f, -0.26f));
        return b.Build("Chair");
    }

    private static Node3D SideTable(string shows)
    {
        var b = new ModelBuilder();
        var wood = b.Paint(Dark, 0.4f);
        b.Add(ModelKit.Disc(wood, 0.36f, 0.04f, 0.015f), new(0, 0.66f, 0));
        b.Rod(wood, new(0, 0.05f, 0), new(0, 0.66f, 0), 0.04f, 10);
        b.Add(ModelKit.Disc(wood, 0.22f, 0.05f, 0.02f), new(0, 0.03f, 0));
        b.Add(ModelKit.Disc(b.Paint(new Color(0.88f, 0.86f, 0.80f), 0.9f), 0.27f, 0.008f, 0.003f), new(0, 0.685f, 0));
        var root = Root("SideTable", b.Build("Table"));
        if (shows == HauntDefs.HandMirror)
        {
            var glass = HandMirror();
            glass.Position = new Vector3(0, 0.72f, 0.18f);
            glass.RotationDegrees = new Vector3(-90, 20, 0);
            root.AddChild(Root("On", glass));
        }
        return root;
    }

    private static Node3D Desk(string shows)
    {
        var desk = MysteryProps.StudyDesk(false, Wood);
        var root = Root("Desk", desk);
        if (shows == HauntDefs.RentBook) root.AddChild(At(Book(), 0.05f, 0.84f, 0.05f, 12));
        return root;
    }

    // ---- his room ----

    private static Node3D LodgerTable()
    {
        var b = new ModelBuilder();
        var wood = b.Paint(new Color(0.40f, 0.28f, 0.20f), 0.6f);
        b.Add(ModelKit.Box(wood, new(0.86f, 0.05f, 0.80f), 0.02f), new(0, 0.74f, 0));
        Legs(b, wood, 0.36f, 0.33f, 0.73f);
        b.Add(ModelKit.Disc(b.Paint(China, 0.3f), 0.05f, 0.09f, 0.02f), new(0.2f, 0.81f, 0.1f));
        b.Add(ModelKit.Box(b.Paint(new Color(0.88f, 0.84f, 0.72f), 0.9f), new(0.26f, 0.01f, 0.36f), 0.003f), new(-0.14f, 0.77f, 0.05f), new(0, 9, 0));
        // The empty place where a key has lain for forty years.
        b.Add(ModelKit.Ring(b.Paint(new Color(0.26f, 0.17f, 0.11f), 0.9f), 0.05f, 0.012f), new(0.12f, 0.767f, -0.18f));
        return b.Build("LodgerTable");
    }

    private static Node3D Bed()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(new Color(0.18f, 0.18f, 0.20f), 0.4f);
        b.Add(ModelKit.Box(b.Paint(new Color(0.90f, 0.89f, 0.84f), 0.9f), new(0.84f, 0.26f, 1.86f), 0.08f), new(0, 0.42f, 0));
        b.Add(ModelKit.Box(b.Paint(new Color(0.34f, 0.40f, 0.52f), 0.95f), new(0.90f, 0.14f, 1.24f), 0.06f), new(0, 0.52f, 0.30f));
        b.Add(ModelKit.Box(b.Paint(new Color(0.96f, 0.95f, 0.92f), 0.9f), new(0.58f, 0.12f, 0.34f), 0.05f), new(0, 0.60f, -0.70f));
        foreach (float z in new[] { -0.95f, 0.95f })
        {
            float h = z < 0 ? 1.1f : 0.8f;
            foreach (float x in new[] { -0.44f, 0.44f }) b.Rod(iron, new(x, 0, z), new(x, h, z), 0.025f);
            b.Rod(iron, new(-0.44f, h, z), new(0.44f, h, z), 0.022f);
            for (int i = 0; i < 4; i++) b.Rod(iron, new(-0.26f + 0.17f * i, 0.4f, z), new(-0.26f + 0.17f * i, h, z), 0.012f);
        }
        return b.Build("Bed");
    }

    private static Node3D Shrub()
    {
        var b = new ModelBuilder();
        for (int i = 0; i < 4; i++) b.Add(SoftMesh.Ball(b.Paint(new Color(0.10f, 0.20f + 0.02f * i, 0.12f), 0.95f), 0.30f, 0.28f, 0.30f), new(0.18f * (i % 2 * 2 - 1), 0.28f + 0.10f * (i / 2), 0.16f * (i / 2 * 2 - 1)));
        return b.Build("Shrub");
    }

    // ---- small things ----

    private static Node3D OilLamp()
    {
        var b = new ModelBuilder();
        var brass = b.Paint(Brass, 0.35f);
        b.Add(ModelKit.Disc(brass, 0.12f, 0.03f, 0.01f), new(0, 0.015f, 0));
        b.Add(SoftMesh.Ball(brass, 0.10f, 0.07f, 0.10f), new(0, 0.10f, 0));
        b.Add(ModelKit.Disc(brass, 0.05f, 0.03f, 0.01f), new(0, 0.17f, 0));
        b.Add(ModelKit.Ring(brass, 0.07f, 0.008f), new(0, 0.46f, 0), new(90, 0, 0));
        foreach (float x in new[] { -0.07f, 0.07f }) b.Rod(brass, new(x, 0.16f, 0), new(x, 0.42f, 0), 0.007f, 6);
        var glow = new ModelBuilder();
        glow.Add(SoftMesh.Ball(glow.Paint(new Color(1f, 0.80f, 0.44f), 0.2f, 2.4f), 0.055f, 0.11f, 0.055f), new(0, 0.28f, 0));
        var root = Root("OilLamp", b.Build("Lamp"), glow.Build("Lit"));
        root.AddChild(new OmniLight3D { Name = "Light", Position = new Vector3(0, 0.55f, 0), LightColor = new Color(1f, 0.74f, 0.42f), LightEnergy = OilEnergy, OmniRange = 5.2f });
        return root;
    }

    private static Node3D HandMirror()
    {
        var b = new ModelBuilder();
        var silver = b.Paint(new Color(0.72f, 0.70f, 0.66f), 0.3f);
        b.Rod(silver, new(0, 0, 0), new(0, 0.20f, 0), 0.022f);
        b.Add(ModelKit.Disc(silver, 0.14f, 0.03f, 0.012f, 24), new(0, 0.33f, 0), new(90, 0, 0));
        b.Add(ModelKit.Disc(b.Paint(new Color(0.70f, 0.88f, 0.95f), 0.05f, 0.7f), 0.12f, 0.034f, 0.004f, 24), new(0, 0.33f, 0.003f), new(90, 0, 0));
        return b.Build("HandMirror");
    }

    private static Node3D Book()
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Box(b.Paint(new Color(0.92f, 0.89f, 0.78f), 0.9f), new(0.25f, 0.045f, 0.35f), 0.005f), new(0.005f, 0.03f, 0));
        foreach (float y in new[] { 0.006f, 0.056f }) b.Add(ModelKit.Box(b.Paint(new Color(0.62f, 0.14f, 0.14f), 0.6f), new(0.27f, 0.012f, 0.37f), 0.004f), new(0, y, 0));
        return b.Build("Book");
    }

    private static Node3D Key()
    {
        var b = new ModelBuilder();
        var brass = b.Paint(Brass, 0.25f, 0.35f);
        b.Add(ModelKit.Ring(brass, 0.055f, 0.014f), new(-0.09f, 0.03f, 0));
        b.Rod(brass, new(-0.035f, 0.03f, 0), new(0.16f, 0.03f, 0), 0.013f);
        foreach (float x in new[] { 0.11f, 0.15f }) b.Rod(brass, new(x, 0.03f, 0), new(x, 0.03f, 0.05f), 0.011f);
        b.Add(ModelKit.Disc(b.Paint(new Color(0.95f, 0.76f, 0.36f), 0.25f, 0.5f), 0.075f, 0.012f, 0.004f), new(-0.20f, 0.02f, 0.05f));
        return b.Build("Key");
    }
}
