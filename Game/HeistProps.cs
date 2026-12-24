using System;
using Godot;
using Heist;
using Sim;
using static PropKit;

/// <summary>How the things and people of the heist look: which model goes with which type, and the few models only it needs.</summary>
public static class HeistProps
{
    public static readonly Color[] CrewColors = { new(0.35f, 0.80f, 0.95f), new(1.00f, 0.62f, 0.25f), new(0.80f, 0.52f, 0.98f) };

    private static readonly Outfit[] Crew =
    {
        new()
        {
            Size = 0.92f, Girth = 0.84f, Skin = new(0.80f, 0.58f, 0.44f), Hair = HairStyle.Short, HairColor = new(0.10f, 0.09f, 0.11f),
            Hat = HatStyle.Bobble, HatColor = new(0.10f, 0.32f, 0.42f), HatTrim = new(0.35f, 0.80f, 0.95f),
            CoatColor = new(0.13f, 0.40f, 0.52f), CoatTrim = new(0.35f, 0.80f, 0.95f), Trousers = new(0.13f, 0.15f, 0.20f), Shoes = new(0.10f, 0.10f, 0.12f), Gloves = new(0.12f, 0.12f, 0.15f),
        },
        new()
        {
            Size = 1.10f, Girth = 1.24f, Skin = new(0.90f, 0.70f, 0.58f), Hair = HairStyle.None, FaceHair = FaceHair.Beard, HairColor = new(0.50f, 0.26f, 0.12f),
            Hat = HatStyle.FlatCap, HatColor = new(0.36f, 0.24f, 0.16f),
            CoatColor = new(0.78f, 0.42f, 0.15f), CoatTrim = new(0.36f, 0.20f, 0.10f), Trousers = new(0.24f, 0.20f, 0.18f), Gloves = new(0.30f, 0.22f, 0.16f),
        },
        new()
        {
            Size = 0.98f, Girth = 0.92f, Skin = new(0.52f, 0.35f, 0.26f), Hair = HairStyle.Bun, HairColor = new(0.14f, 0.10f, 0.12f),
            Coat = CoatStyle.LongCoat, CoatColor = new(0.46f, 0.27f, 0.62f), CoatTrim = new(0.80f, 0.52f, 0.98f), Trousers = new(0.18f, 0.15f, 0.24f),
            Scarf = new(0.93f, 0.80f, 0.40f), ScarfStripe = new(0.60f, 0.36f, 0.70f),
        },
    };

    private static readonly Outfit Warden = new()
    {
        Size = 1.04f, Girth = 1.10f, FaceHair = FaceHair.Moustache, HairColor = new(0.34f, 0.30f, 0.28f), Hat = HatStyle.FlatCap,
        HatColor = new(0.16f, 0.20f, 0.36f), CoatColor = new(0.20f, 0.26f, 0.46f), CoatTrim = new(0.86f, 0.70f, 0.30f),
        Trousers = new(0.14f, 0.16f, 0.24f), Tool = HeldTools.Lantern,
    };

    private static readonly Outfit Chief = Warden with
    {
        Size = 1.12f, Girth = 1.2f, Coat = CoatStyle.LongCoat, CoatColor = new(0.42f, 0.13f, 0.15f), HatColor = new(0.34f, 0.10f, 0.12f),
        FaceHair = FaceHair.Beard, HairColor = new(0.72f, 0.70f, 0.66f), Tool = HeldTools.Torch,
    };

    /// <summary>What a guard is marked with, in the turn order and over the head.</summary>
    public static Color GuardColor(Agent guard) => HeistGame.IsChief(guard) ? new Color(0.95f, 0.45f, 0.45f) : guard.Id % 2 == 1 ? new Color(0.50f, 0.68f, 1f) : new Color(0.78f, 0.62f, 1f);

    public static Outfit OutfitOf(HeistGame game, Agent agent) =>
        game.MemberOf(agent) is { } who ? Crew[who.Index] : HeistGame.IsChief(agent) ? Chief : Warden;

    public static void Register(EntityModels models)
    {
        static float On(Entity e) => e.IsOn ? 1 : 0;
        static float Open(Entity e) => e.IsOpen ? 1 : 0;
        static object? Shows(Entity e, World world) => (e.Get(HeistKeys.Shows).AsText, e.Get(HeistKeys.Broken).AsBool);

        var defs = EntityDefTable.CreateDefault();
        foreach (string door in new[] { HeistDefs.Door, HeistDefs.SteelDoor }) models.Register(door, models.For(defs["door"]));
        foreach (string lamp in new[] { "ceiling_lamp", "night_lamp" }) models.Register(lamp, models.For(defs["lamp"]));
        models.Register("street_lamp", new(_ => StreetLamp()));
        models.Register(HeistDefs.FuseBox, new(_ => FuseBox())
        {
            Motions = new Motion[]
            {
                new("Lever", On, 0.25f, (lever, t, _) => lever.Rotation = new Vector3(Mathf.Lerp(2.5f, 0.45f, t), 0, 0)),
                new("Lit", On, 0.2f, (lit, t, _) => lit.Visible = t > 0.5f),
            },
        });
        models.Register(HeistDefs.Case, new(shape => CaseWith(shape))
        {
            Variant = Shows,
            Motions = new Motion[] { new("Case/Lid", Open, 0.6f, (lid, t, shape) =>
            {
                lid.Visible = shape.Variant is not (string _, true); // smashed: no glass left
                MuseumProps.OpenDisplayCase(lid, t);
            }) },
        });
        models.Register(HeistDefs.Plinth, new(shape => PlinthWith(shape)) { Variant = Shows });
        models.Register(HeistDefs.Desk, new(_ => MuseumProps.GuardDesk()));
        models.Register(HeistDefs.Van, new(_ => MuseumProps.Van("FRESH LINEN", new Color(0.24f, 0.36f, 0.44f))));
        models.Register(HeistDefs.Crown, new(_ => MuseumProps.Crown()) { HeldSize = 0.40f });
        models.Register(HeistDefs.Opal, new(_ => Opal()) { HeldSize = 0.22f });
        models.Register(HeistDefs.Idol, new(_ => Heron()) { HeldSize = 0.45f });
        models.Register(HeistDefs.Bust, new(_ => Harbourmaster()) { HeldSize = 0.62f });
        models.Register(HeistDefs.Coin, new(_ => Coin()) { HeldSize = 0.05f });

        models.Register("bench", new(_ => MuseumProps.Bench(0.95f)));
        models.Register("vase", new(_ => OnPlinth(MuseumProps.Vase(), 0.55f)));
        models.Register("statue", new(_ => MuseumProps.Statue()));
        models.Register("armour", new(_ => MuseumProps.Armour()));
        models.Register("crate", new(_ => MuseumProps.Crate()));
        models.Register("bookcase", new(_ => MysteryProps.Bookcase(0.96f)));
        models.Register("workbench", new(_ => Scaled(PlantProps.Workbench(), 0.95f)));
        models.Register("study_desk", new(_ => Scaled(MysteryProps.StudyDesk(), 0.8f)));
        models.Register("painting", new(shape => MuseumProps.Painting(1.1f, 0.85f, (Motif)((int)(shape.Variant ?? 0) % Enum.GetValues<Motif>().Length)))
        {
            Variant = (e, _) => (int)e.Get("motif").AsNumber,
        });
    }

    private static Node3D Scaled(Node3D model, float by)
    {
        model.Scale = Vector3.One * by;
        return Root("Scaled", model);
    }

    private static Node3D OnPlinth(Node3D thing, float height)
    {
        thing.Position = new Vector3(0, height, 0);
        return Root("OnPlinth", MuseumProps.Plinth(height), thing);
    }

    private static Node3D? Exhibit(object? variant)
    {
        string shows = variant is (string name, bool _) ? name : "";
        return shows switch
        {
            HeistDefs.Crown => MuseumProps.Crown(),
            HeistDefs.Opal => Opal(),
            HeistDefs.Idol => Heron(),
            HeistDefs.Bust => Harbourmaster(),
            _ => null,
        };
    }

    private static Node3D CaseWith(EntityShape shape)
    {
        var box = MuseumProps.DisplayCase(shape.Style.Body, null, shape.Style.Metal);
        box.Name = "Case";
        var root = Root("CaseWith", box);
        if (Exhibit(shape.Variant) is not { } exhibit) return root;
        exhibit.Position = new Vector3(0, MuseumProps.CushionTop, 0);
        root.AddChild(exhibit);
        return root;
    }

    private static Node3D PlinthWith(EntityShape shape)
    {
        const float height = 0.85f;
        return Exhibit(shape.Variant) is { } exhibit ? OnPlinth(exhibit, height) : Root("Empty", MuseumProps.Plinth(height));
    }

    private static Node3D Opal()
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Disc(b.Paint(new Color(0.85f, 0.68f, 0.32f), 0.3f), 0.12f, 0.05f, 0.02f), new(0, 0.025f, 0));
        b.Add(SoftMesh.Ball(b.Paint(new Color(0.55f, 0.92f, 0.90f), 0.08f, 0.6f), 0.13f, 0.16f, 0.13f, 18), new(0, 0.19f, 0));
        b.Add(SoftMesh.Ball(b.Paint(new Color(0.95f, 0.62f, 0.85f), 0.08f, 0.5f), 0.07f, 0.10f, 0.07f, 14), new(0.05f, 0.22f, 0.06f));
        return b.Build("Opal");
    }

    /// <summary>A golden heron on a round base, 0.5 high.</summary>
    private static Node3D Heron()
    {
        var b = new ModelBuilder();
        var gold = b.Paint(new Color(0.95f, 0.72f, 0.28f), 0.25f, 0.15f);
        b.Add(ModelKit.Disc(b.Paint(new Color(0.16f, 0.30f, 0.28f), 0.3f), 0.15f, 0.06f, 0.02f), new(0, 0.03f, 0));
        foreach (float x in new[] { -0.03f, 0.03f }) b.Rod(gold, new(x, 0.05f, 0), new(x, 0.22f, 0), 0.012f, 6);
        b.Add(SoftMesh.Ball(gold, 0.075f, 0.075f, 0.14f, 14), new(0, 0.27f, -0.02f), new(-18, 0, 0));
        Curve(b, gold, 0.024f, new(0, 0.31f, 0.09f), new(0, 0.38f, 0.13f), new(0, 0.44f, 0.08f), new(0, 0.50f, 0.10f));
        b.Add(SoftMesh.Ball(gold, 0.036f, 0.034f, 0.045f, 12), new(0, 0.51f, 0.12f));
        b.Rod(gold, new(0, 0.51f, 0.15f), new(0, 0.49f, 0.28f), 0.010f, 6);
        return b.Build("Heron");
    }

    /// <summary>The bust of a seafarer in green bronze.</summary>
    private static Node3D Harbourmaster() => MuseumProps.Bust(new Color(0.28f, 0.46f, 0.38f));

    private static Node3D Coin()
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Disc(b.Paint(new Color(1f, 0.80f, 0.30f), 0.25f, 0.5f), 0.09f, 0.03f, 0.01f), new(0, 0.02f, 0));
        return b.Build("Coin");
    }

    private static Node3D FuseBox()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(new Color(0.20f, 0.22f, 0.25f), 0.5f);
        b.Add(ModelKit.Box(b.Paint(new Color(0.78f, 0.62f, 0.16f), 0.5f), new(0.62f, 0.80f, 0.16f), 0.03f), new(0, 1.15f, 0.08f));
        b.Add(ModelKit.Box(iron, new(0.50f, 0.66f, 0.02f), 0.02f), new(0, 1.15f, 0.165f));
        for (int i = 0; i < 4; i++) b.Add(ModelKit.Box(b.Paint(new Color(0.90f, 0.88f, 0.80f), 0.5f), new(0.07f, 0.12f, 0.03f), 0.01f), new(-0.17f + i * 0.09f, 0.95f, 0.18f));
        b.Rod(iron, new(0.2f, 1.5f, 0.06f), new(0.2f, 2.6f, 0.06f), 0.03f);
        var lever = new ModelBuilder();
        lever.Rod(lever.Paint(new Color(0.75f, 0.77f, 0.80f), 0.3f), Vector3.Zero, new(0, 0.22f, 0), 0.022f);
        lever.Add(SoftMesh.Ball(lever.Paint(new Color(0.88f, 0.18f, 0.14f), 0.4f), 0.045f, 0.045f, 0.045f), new(0, 0.24f, 0));
        var arm = lever.Build("Lever");
        arm.Position = new Vector3(0.05f, 1.18f, 0.18f);
        var glow = new ModelBuilder();
        glow.Add(SoftMesh.Ball(glow.Paint(new Color(0.35f, 1f, 0.45f), 0.3f, 2f), 0.035f, 0.035f, 0.02f), new(-0.17f, 1.38f, 0.18f));
        return Root("FuseBox", b.Build("Box"), arm, glow.Build("Lit"));
    }

    private static Node3D StreetLamp()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(new Color(0.13f, 0.17f, 0.18f), 0.5f);
        b.Add(ModelKit.Disc(iron, 0.20f, 0.18f, 0.03f), new(0, 0.09f, 0));
        b.Add(ModelKit.Disc(iron, 0.11f, 0.5f, 0.03f), new(0, 0.4f, 0));
        b.Rod(iron, new(0, 0.3f, 0), new(0, 3.1f, 0), 0.05f, 10);
        b.Add(ModelKit.Disc(iron, 0.09f, 0.08f, 0.02f), new(0, 2.5f, 0));
        b.Add(ModelKit.Box(iron, new(0.36f, 0.06f, 0.36f), 0.02f), new(0, 3.12f, 0));
        b.Add(ModelKit.Box(b.Paint(new Color(1f, 0.86f, 0.58f), 0.4f, 2.2f), new(0.28f, 0.38f, 0.28f), 0.03f), new(0, 3.34f, 0));
        b.Add(ModelKit.Box(iron, new(0.42f, 0.10f, 0.42f), 0.03f, taper: 0.4f), new(0, 3.58f, 0));
        var root = Root("StreetLamp", b.Build("Post"));
        root.AddChild(new OmniLight3D { Position = new Vector3(0, 3.0f, 0), LightColor = new Color(1f, 0.82f, 0.55f), LightEnergy = 2.4f, OmniRange = 8f });
        return root;
    }
}
