using System;
using System.Linq;
using Godot;
using Sim;
using Tomb;
using static PropKit;

/// <summary>How the things of the tomb look: which model goes with which type, and the models it brings along. Colours can be changed where they are parameters.</summary>
public static class TombProps
{
    private static readonly Color Sand = new(0.80f, 0.64f, 0.42f), Gold = new(0.95f, 0.72f, 0.24f), Lapis = new(0.14f, 0.32f, 0.62f), Teal = new(0.16f, 0.58f, 0.55f),
        Clay = new(0.74f, 0.42f, 0.26f), Wood = new(0.46f, 0.30f, 0.17f), Ink = new(0.12f, 0.09f, 0.08f), Bone = new(0.90f, 0.85f, 0.72f), Linen = new(0.90f, 0.84f, 0.70f),
        Alabaster = new(0.94f, 0.88f, 0.76f), Granite = new(0.50f, 0.42f, 0.42f), Bronze = new(0.62f, 0.42f, 0.20f);

    public static void Register(EntityModels models)
    {
        static float Open(Entity e) => e.IsOpen ? 1 : 0;
        static float On(Entity e) => e.IsOn ? 1 : 0;
        static object? OnIt(Entity e, World world) => string.Join(",", world.Entities.ContentsOf(e).Select(c => c.Def.Name));

        models.Register(TombDefs.Heart, new(_ => HeartScarab()) { HeldSize = 0.45f });
        models.Register(TombDefs.Mask, new(_ => GoldenMask()) { HeldSize = 0.55f });
        models.Register(TombDefs.Cat, new(_ => SittingCat()) { HeldSize = 0.45f });
        models.Register(TombDefs.Sistrum, new(_ => Sistrum()) { HeldSize = 0.42f });
        models.Register(TombDefs.Jar, new(_ => StoneJar()) { HeldSize = 0.40f });
        models.Register(TombDefs.GoldBar, new(_ => GoldBar()) { HeldSize = 0.40f });
        models.Register(TombDefs.Amulet, new(_ => Amulet()) { HeldSize = 0.20f });
        models.Register(TombDefs.Sandbag, new(_ => Sandbag()) { HeldSize = 0.50f });
        models.Register(TombDefs.Block, new(_ => GraniteBlock()) { HeldSize = 0.62f });

        models.Register(TombDefs.Pedestal, new(shape => ScaleWith(shape.Variant as string ?? "", 1)) { Variant = OnIt });
        models.Register(TombDefs.Shelf, new(shape => ScaleWith(shape.Variant as string ?? "", 2)) { Variant = OnIt });
        models.Register(TombDefs.Plate, new(shape => WeighingPlate(shape.Variant is int kg ? kg : 0))
        {
            Variant = (e, _) => (int)e.Get(TombKeys.Limit).AsNumber,
            Motions = new Motion[] { new("Plate", On, 0.15f, (plate, t, _) => MysteryProps.PressPlate(plate, t)) },
        });
        models.Register(TombDefs.LooseSlab, new(_ => LooseSlab()) { Motions = new Motion[] { new("Slab", On, 0.12f, (slab, t, _) => slab.Position = new(0, -0.03f * t, 0)) } });
        // The gate rises into its lintel, the slab of the entrance as well: it only shows its foot while it is up.
        foreach (string gate in new[] { TombDefs.Gate, TombDefs.LowGate, TombDefs.Slab })
            models.Register(gate, new(shape => StoneGate(shape.Size.X, shape.Size.Y, shape.Def.Name == TombDefs.Slab))
            {
                Motions = new Motion[] { new("Stone", Open, shapeSeconds(gate), (stone, t, shape) => { stone.Position = new(0, t * (shape.Size.Y - 0.12f), 0); stone.Scale = new(1, Mathf.Max(1 - t, 0.06f), 1); }) },
            });
        models.Register(TombDefs.Lever, TrapProps.Lever());
        models.Register(TombDefs.Coffer, new(_ => Coffer()) { Motions = new Motion[] { new("Lid", Open, 0.6f, (lid, t, _) => lid.Rotation = new(-1.7f * t, 0, 0)) } });
        models.Register(TombDefs.Camel, new(shape => Camel(packed: shape.Variant is int n ? n : 0)) { Variant = (e, world) => Math.Min(world.Entities.ContentsOf(e).Count, 6) });
        models.Register(TombDefs.Dart, TrapProps.Dart());
        models.Register(TombDefs.Boulder, TrapProps.Boulder(new Color(0.60f, 0.48f, 0.36f)));

        models.Register("dart_mouth", new(_ => DartMouth()) { KeepsWall = false });
        models.Register("torch", new(_ => WallTorch()));
        models.Register("brazier", new(_ => Lit(MysteryProps.Brazier(), 1.3f, 5.5f)));
        models.Register("campfire", new(_ => Lit(Campfire(), 0.7f, 5f)));
        models.Register("skeleton", new(_ => Skeleton()));
        models.Register("urn", new(_ => Scaled(MuseumProps.Vase(), 1.15f)));
        models.Register("canopic", new(shape => MysteryProps.CanopicJar(shape.Variant is int head ? head : 0)) { Variant = (e, _) => (int)e.Get("head").AsNumber });
        models.Register("altar", new(_ => MysteryProps.Altar(new Color(0.98f, 0.70f, 0.30f))));
        models.Register("tent", new(_ => Tent()));
        models.Register("sarcophagus", new(_ => Scaled(MuseumProps.Sarcophagus(), 1.45f)));
        models.Register("column", new(_ => MysteryProps.TombPillar()));
        models.Register("obelisk", new(_ => Obelisk()));
        models.Register("palm", new(shape => Palm(shape.Variant is int seed ? seed : 0)) { Variant = (e, _) => e.Id % 3 });
        models.Register("guardian", new(_ => MysteryProps.TombGuardian()));

        static float shapeSeconds(string gate) => gate == TombDefs.Slab ? 1.4f : 0.7f;
    }

    private static Node3D Scaled(Node3D model, float by)
    {
        model.Scale = Vector3.One * by;
        return Root("Scaled", model);
    }

    private static Node3D Lit(Node3D fire, float height, float range) => Root("Lit", fire,
        new OmniLight3D { Position = new Vector3(0, height, 0), OmniRange = range, LightEnergy = 1.1f, LightColor = new Color(1f, 0.70f, 0.38f), LightSpecular = 0.2f });

    private static void Flame(ModelBuilder b, Vector3 at, float height, float width)
    {
        b.Add(SoftMesh.Loft(b.Paint(new Color(1f, 0.48f, 0.10f), 0.8f, 2f), new Ring[] { new(0, width * 0.6f, width * 0.6f), new(height * 0.3f, width, width), new(height * 0.7f, width * 0.45f, width * 0.45f), new(height, 0.005f, 0.005f) }, 10), at);
        b.Add(SoftMesh.Ball(b.Paint(new Color(1f, 0.78f, 0.45f), 0.8f, 2.4f), width * 0.55f, height * 0.24f, width * 0.55f, 8), at + new Vector3(0, height * 0.24f, 0.02f));
    }

    // ---- what one carries home ----

    /// <summary>A winged scarab with a red stone, as large as two hands.</summary>
    public static Node3D HeartScarab(Color? stone = null)
    {
        var b = new ModelBuilder();
        var gold = b.Paint(Gold, 0.3f);
        var blue = b.Paint(Lapis, 0.4f);
        var red = b.Paint(stone ?? new Color(0.92f, 0.12f, 0.16f), 0.12f, 0.8f);
        b.Add(ModelKit.Disc(gold, 0.17f, 0.05f, 0.02f, 24), new(0, 0.025f, 0));
        b.Add(SoftMesh.Ball(blue, 0.13f, 0.09f, 0.16f, 18), new(0, 0.12f, 0));
        b.Add(SoftMesh.Ball(gold, 0.09f, 0.06f, 0.06f, 14), new(0, 0.12f, 0.15f));
        b.Add(SoftMesh.Ball(red, 0.09f, 0.08f, 0.10f, 18), new(0, 0.18f, -0.01f));
        b.Add(ModelKit.Ring(gold, 0.095f, 0.025f), new(0, 0.175f, -0.01f));
        foreach (float x in new[] { -1f, 1f })
        {
            for (int i = 0; i < 4; i++) // wings, feather by feather
                b.Place(SoftMesh.Ball(i % 2 == 0 ? gold : blue, 0.13f, 0.018f, 0.032f, 10), new Transform3D(new Basis(Vector3.Up, x * (0.5f - i * 0.33f)), new(x * 0.20f, 0.10f + i * 0.008f, 0.06f - i * 0.055f)));
            for (int i = 0; i < 3; i++) b.Rod(gold, new(x * 0.10f, 0.07f, 0.08f - i * 0.08f), new(x * 0.19f, 0.01f, 0.12f - i * 0.12f), 0.012f, 6);
        }
        return b.Build("HeartScarab");
    }

    /// <summary>A queen's mask of gold with a striped headcloth, half a metre high.</summary>
    public static Node3D GoldenMask()
    {
        var b = new ModelBuilder();
        var gold = b.Paint(Gold, 0.28f);
        var blue = b.Paint(Lapis, 0.45f);
        var ink = b.Paint(Ink, 0.5f);
        for (int i = 0; i < 9; i++) // the headcloth, stripe by stripe
        {
            float y = i * 0.05f, w = i < 6 ? 0.23f - i * 0.008f : 0.18f - (i - 6) * 0.045f;
            b.Add(SoftMesh.Loft(i % 2 == 0 ? gold : blue, new Ring[] { new(y, w, 0.12f, -0.03f), new(y + 0.052f, w - 0.004f, 0.12f, -0.03f) }, 18, smoothing: 1));
        }
        b.Add(SoftMesh.Ball(gold, 0.125f, 0.165f, 0.10f, 18), new(0, 0.27f, 0.07f));
        b.Add(SoftMesh.Loft(blue, new Ring[] { new(0, 0.022f, 0.022f), new(0.10f, 0.03f, 0.03f) }, 10), new(0, 0.03f, 0.13f));
        b.Add(SoftMesh.Ball(gold, 0.022f, 0.045f, 0.03f, 8), new(0, 0.27f, 0.165f));
        b.Add(SoftMesh.Ball(b.Paint(new Color(0.70f, 0.28f, 0.18f), 0.4f), 0.04f, 0.012f, 0.02f, 8), new(0, 0.20f, 0.155f));
        foreach (float x in new[] { -1f, 1f })
        {
            b.Add(SoftMesh.Ball(ink, 0.040f, 0.017f, 0.02f, 10), new(x * 0.055f, 0.305f, 0.148f), new(0, x * 20, 0));
            b.Add(SoftMesh.Ball(b.Paint(Bone, 0.3f), 0.014f, 0.010f, 0.02f, 8), new(x * 0.05f, 0.306f, 0.158f));
        }
        b.Add(SoftMesh.Ball(gold, 0.02f, 0.05f, 0.03f, 8), new(0, 0.46f, 0.08f));
        return b.Build("GoldenMask");
    }

    public static Node3D SittingCat(Color? stone = null, Color? trim = null)
    {
        var b = new ModelBuilder();
        var blue = b.Paint(stone ?? Lapis.Lightened(0.05f), 0.3f);
        var gold = b.Paint(trim ?? Gold, 0.3f);
        b.Add(ModelKit.Box(gold, new(0.24f, 0.05f, 0.36f), 0.015f), new(0, 0.025f, 0));
        b.Add(SoftMesh.Loft(blue, new Ring[] { new(0.05f, 0.095f, 0.13f, -0.03f), new(0.18f, 0.085f, 0.11f, -0.02f), new(0.32f, 0.055f, 0.06f, 0.03f), new(0.40f, 0.045f, 0.05f, 0.05f) }, 16));
        b.Add(SoftMesh.Ball(blue, 0.07f, 0.065f, 0.075f, 14), new(0, 0.44f, 0.07f));
        b.Add(SoftMesh.Ball(blue, 0.035f, 0.028f, 0.035f, 10), new(0, 0.42f, 0.135f));
        b.Add(ModelKit.Ring(gold, 0.052f, 0.022f), new(0, 0.365f, 0.045f), new(12, 0, 0));
        foreach (float x in new[] { -1f, 1f })
        {
            b.Add(SoftMesh.Loft(blue, new Ring[] { new(0, 0.028f, 0.018f), new(0.08f, 0.004f, 0.004f) }, 8, smoothing: 1), new(x * 0.042f, 0.485f, 0.06f), new(0, 0, x * -10));
            b.Rod(blue, new(x * 0.04f, 0.32f, 0.06f), new(x * 0.045f, 0.06f, 0.13f), 0.026f);
            b.Add(SoftMesh.Ball(gold, 0.012f, 0.012f, 0.01f, 8), new(x * 0.03f, 0.45f, 0.133f));
        }
        Curve(b, blue, 0.02f, new(0, 0.07f, -0.15f), new(0.10f, 0.065f, -0.13f), new(0.13f, 0.065f, 0.0f), new(0.11f, 0.065f, 0.10f));
        return b.Build("Cat");
    }

    /// <summary>A rattle of silver: a loop with bars on a handle, lying.</summary>
    public static Node3D Sistrum()
    {
        var b = new ModelBuilder();
        var silver = b.Paint(new Color(0.84f, 0.86f, 0.90f), 0.22f);
        b.Rod(b.Paint(Teal, 0.5f), new(0, 0.03f, -0.24f), new(0, 0.03f, -0.02f), 0.024f);
        Curve(b, silver, 0.014f, new(0.02f, 0.03f, -0.02f), new(0.09f, 0.03f, 0.08f), new(0.08f, 0.03f, 0.20f), new(0, 0.03f, 0.26f), new(-0.08f, 0.03f, 0.20f), new(-0.09f, 0.03f, 0.08f), new(-0.02f, 0.03f, -0.02f));
        for (int i = 0; i < 3; i++)
        {
            b.Rod(silver, new(-0.13f, 0.03f, 0.07f + i * 0.06f), new(0.13f, 0.03f, 0.07f + i * 0.06f), 0.007f, 6);
            foreach (float x in new[] { -0.03f, 0.03f }) b.Add(ModelKit.Disc(b.Paint(Gold, 0.3f), 0.02f, 0.012f, 0.004f, 10), new(x + i * 0.01f, 0.03f, 0.07f + i * 0.06f), new(0, 0, 90));
        }
        return b.Build("Sistrum");
    }

    public static Node3D StoneJar(Color? stone = null)
    {
        var b = new ModelBuilder();
        b.Add(SoftMesh.Loft(b.Paint(stone ?? Alabaster, 0.35f), new Ring[] { new(0, 0.09f, 0.09f), new(0.08f, 0.13f, 0.13f), new(0.28f, 0.16f, 0.16f), new(0.40f, 0.10f, 0.10f), new(0.44f, 0.09f, 0.09f), new(0.47f, 0.12f, 0.12f) }, 20));
        var band = b.Paint((stone ?? Alabaster).Darkened(0.28f), 0.5f);
        foreach (float y in new[] { 0.14f, 0.24f }) b.Add(ModelKit.Ring(band, 0.152f, 0.012f), new(0, y, 0));
        b.Add(ModelKit.Disc(b.Paint(Teal, 0.5f), 0.10f, 0.03f, 0.01f), new(0, 0.48f, 0));
        return b.Build("StoneJar");
    }

    public static Node3D GoldBar()
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Box(b.Paint(Gold, 0.22f), new(0.36f, 0.10f, 0.16f), 0.02f, taper: 0.82f), new(0, 0.05f, 0));
        b.Add(ModelKit.Disc(b.Paint(Gold.Darkened(0.25f), 0.3f), 0.035f, 0.006f, 0.002f), new(0, 0.101f, 0));
        return b.Build("GoldBar");
    }

    public static Node3D Amulet()
    {
        var b = new ModelBuilder();
        var teal = b.Paint(new Color(0.18f, 0.72f, 0.68f), 0.25f, 0.2f);
        b.Add(ModelKit.Ring(teal, 0.045f, 0.022f), new(0, 0.02f, 0.05f));
        b.Add(ModelKit.Box(teal, new(0.024f, 0.022f, 0.12f), 0.006f), new(0, 0.02f, -0.055f));
        b.Add(ModelKit.Box(teal, new(0.11f, 0.022f, 0.024f), 0.006f), new(0, 0.02f, -0.01f));
        Curve(b, b.Paint(Gold, 0.3f), 0.006f, new(0, 0.02f, 0.09f), new(0.12f, 0.01f, 0.08f), new(0.14f, 0.01f, -0.06f), new(0.05f, 0.01f, -0.15f));
        return b.Build("Amulet");
    }

    // ---- tools ----

    public static Node3D Sandbag(Color? cloth = null)
    {
        var b = new ModelBuilder();
        var sack = b.Paint(cloth ?? new Color(0.76f, 0.64f, 0.44f), 0.95f);
        b.Add(SoftMesh.Loft(sack, new Ring[] { new(0, 0.19f, 0.15f), new(0.08f, 0.24f, 0.19f), new(0.22f, 0.20f, 0.16f), new(0.32f, 0.07f, 0.06f), new(0.36f, 0.05f, 0.05f), new(0.42f, 0.10f, 0.08f) }, 16));
        b.Add(ModelKit.Ring(b.Paint(Wood, 0.8f), 0.056f, 0.026f), new(0, 0.345f, 0));
        return b.Build("Sandbag");
    }

    /// <summary>A block of granite with two loops of rope to lift it by.</summary>
    public static Node3D GraniteBlock(Color? stone = null)
    {
        var b = new ModelBuilder();
        var rock = stone ?? Granite;
        b.Add(ModelKit.Box(b.Paint(rock, 0.8f), new(0.60f, 0.50f, 0.60f), 0.05f), new(0, 0.25f, 0));
        var dice = new Random(3);
        for (int i = 0; i < 26; i++) // flecks
        {
            var at = new Vector3(dice.NextSingle() * 0.5f - 0.25f, 0.06f + dice.NextSingle() * 0.38f, 0.297f);
            b.Place(SoftMesh.Ball(b.Paint(i % 2 == 0 ? rock.Lightened(0.35f) : rock.Darkened(0.4f), 0.8f), 0.022f, 0.016f, 0.008f, 6), new Transform3D(new Basis(Vector3.Up, i % 4 * Mathf.Pi / 2), new Vector3(0, 0, 0)) * new Transform3D(Basis.Identity, at));
        }
        var rope = b.Paint(new Color(0.84f, 0.74f, 0.52f), 0.9f);
        foreach (float x in new[] { -0.17f, 0.17f })
            Curve(b, rope, 0.022f, new(x, 0.02f, 0.315f), new(x, 0.26f, 0.32f), new(x, 0.51f, 0.28f), new(x, 0.62f, 0), new(x, 0.51f, -0.28f), new(x, 0.26f, -0.32f), new(x, 0.02f, -0.315f));
        return b.Build("GraniteBlock");
    }

    // ---- scales ----

    /// <summary>A stone stand with a bronze pan on it, for one or two cells, and what lies on it (names of types, divided by commas).</summary>
    private static Node3D ScaleWith(string things, int cells)
    {
        const float top = 0.92f;
        var root = Root("Scale", ScaleStand(cells, top));
        var names = things.Split(',', StringSplitOptions.RemoveEmptyEntries);
        // Loot in the middle, bags of sand beside and before it.
        float wide = cells - 0.45f;
        for (int i = 0; i < names.Length; i++)
        {
            if (ModelOf(names[i]) is not { } model) continue;
            float share = names.Length == 1 ? 0.5f : i / (names.Length - 1f);
            model.Position = new Vector3((share - 0.5f) * wide, top, names.Length > cells + 1 && i % 2 == 1 ? 0.12f : 0);
            model.Scale = Vector3.One * (names.Length == 1 ? 1 : 0.8f);
            root.AddChild(model);
        }
        return root;
    }

    private static Node3D? ModelOf(string type) => type switch
    {
        TombDefs.Heart => HeartScarab(), TombDefs.Mask => GoldenMask(), TombDefs.Cat => SittingCat(), TombDefs.Sistrum => Sistrum(), TombDefs.Jar => StoneJar(),
        TombDefs.GoldBar => GoldBar(), TombDefs.Amulet => Amulet(), TombDefs.Sandbag => Sandbag(), TombDefs.Block => GraniteBlock(), _ => null,
    };

    public static Node3D ScaleStand(int cells = 1, float height = 0.92f, Color? stone = null)
    {
        var b = new ModelBuilder();
        var rock = b.Paint(stone ?? Sand.Lightened(0.05f), 0.85f);
        var bronze = b.Paint(Bronze, 0.35f);
        float w = cells - 0.16f;
        b.Add(ModelKit.Box(rock, new(w, 0.12f, 0.84f), 0.03f), new(0, 0.06f, 0));
        b.Add(ModelKit.Box(rock, new(w - 0.18f, height - 0.30f, 0.62f), 0.03f, taper: 0.92f), new(0, 0.12f + (height - 0.30f) / 2, 0));
        // The gap over the stand shows that the pan rests on something that gives.
        b.Add(ModelKit.Box(b.Paint(Ink, 1f), new(w - 0.30f, 0.08f, 0.46f), 0.01f), new(0, height - 0.15f, 0));
        b.Add(ModelKit.Box(bronze, new(w, 0.10f, 0.80f), 0.03f), new(0, height - 0.06f, 0));
        b.Add(ModelKit.Box(b.Paint(Bronze.Darkened(0.35f), 0.5f), new(w - 0.12f, 0.02f, 0.68f), 0.01f), new(0, height - 0.008f, 0));
        // The sign of the balance on its front.
        var sign = b.Paint(Teal, 0.6f);
        b.Rod(sign, new(-0.16f, 0.50f, 0.325f), new(0.16f, 0.50f, 0.325f), 0.014f);
        b.Rod(sign, new(0, 0.28f, 0.33f), new(0, 0.56f, 0.32f), 0.014f);
        foreach (float x in new[] { -0.16f, 0.16f }) b.Add(SoftMesh.Ball(sign, 0.05f, 0.025f, 0.012f, 10), new(x, 0.42f, 0.33f));
        return b.Build("Stand");
    }

    /// <summary>A pressure plate with the kilograms it goes down at written on it.</summary>
    public static Node3D WeighingPlate(int kilograms, Color? stone = null)
    {
        var root = MysteryProps.PressurePlate(stone ?? new Color(0.90f, 0.76f, 0.52f));
        if (kilograms <= 0) return root;
        var ink = new StandardMaterial3D { AlbedoColor = new Color(0.45f, 0.12f, 0.08f), Roughness = 0.9f };
        var text = ModelKit.Text(ink, $"{kilograms}", 0.30f);
        root.GetNode<Node3D>("Plate").AddChild(new MeshInstance3D { Name = "Kilograms", Mesh = text, Position = new(0, 0.085f, 0), Rotation = new(-Mathf.Pi / 2, Mathf.Pi, 0), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        return root;
    }

    public static Node3D LooseSlab(Color? stone = null)
    {
        var b = new ModelBuilder();
        var rock = stone ?? new Color(0.50f, 0.42f, 0.33f);
        b.Add(ModelKit.Box(b.Paint(rock, 0.95f), new(0.90f, 0.05f, 0.90f), 0.02f), new(0, 0.02f, 0), new(0, 2.5f, 0));
        var crack = b.Paint(rock.Darkened(0.55f), 1f);
        Curve(b, crack, 0.010f, new(-0.40f, 0.045f, 0.12f), new(-0.12f, 0.045f, 0.02f), new(0.10f, 0.045f, 0.14f), new(0.42f, 0.045f, -0.08f));
        Curve(b, crack, 0.008f, new(-0.05f, 0.045f, 0.06f), new(0.02f, 0.045f, -0.18f), new(-0.08f, 0.045f, -0.40f));
        return Root("LooseSlab", b.Build("Slab"));
    }

    // ---- gates ----

    /// <summary>A slab of stone that fills an opening, in the part "Stone"; the entrance has the sign of the Queen on it.</summary>
    public static Node3D StoneGate(float width, float height, bool sealing = false, Color? stone = null)
    {
        var b = new ModelBuilder();
        var rock = stone ?? (sealing ? new Color(0.66f, 0.54f, 0.38f) : new Color(0.58f, 0.52f, 0.44f));
        b.Add(ModelKit.Box(b.Paint(rock, 0.9f), new(width - 0.04f, height - 0.02f, 0.24f), 0.02f), new(0, height / 2, 0));
        var sign = b.Paint(rock.Darkened(0.4f), 0.9f);
        foreach (float z in new[] { -0.125f, 0.125f })
        {
            for (int i = 0; i < 2; i++) b.Add(ModelKit.Box(sign, new(width - 0.24f, 0.03f, 0.012f), 0.004f), new(0, 0.18f + i * (height - 0.36f), z));
            var gold = b.Paint(sealing ? Gold : Teal, 0.4f);
            b.Add(ModelKit.Disc(gold, 0.20f, 0.02f, 0.005f, 24), new(0, height * 0.58f, z), new(90, 0, 0));
            b.Rod(gold, new(-width * 0.32f, height * 0.40f, z), new(width * 0.32f, height * 0.40f, z), 0.022f);
            foreach (float x in new[] { -1f, 1f }) b.Rod(gold, new(x * width * 0.32f, height * 0.40f, z), new(x * width * 0.32f, height * 0.26f, z), 0.016f);
        }
        return Root("StoneGate", b.Build("Stone"));
    }

    // ---- on the walls ----

    private static Node3D DartMouth()
    {
        // A face with an open mouth, at the height where the dart comes out.
        var b = new ModelBuilder();
        var rock = b.Paint(Sand.Darkened(0.12f), 0.9f);
        b.Add(ModelKit.Box(rock, new(0.46f, 0.50f, 0.07f), 0.04f), new(0, 0.50f, 0.035f));
        b.Add(ModelKit.Disc(b.Paint(Ink, 1f), 0.10f, 0.02f, 0.004f), new(0, 0.42f, 0.072f), new(90, 0, 0));
        b.Add(ModelKit.Ring(rock, 0.11f, 0.035f), new(0, 0.42f, 0.072f), new(90, 0, 0));
        foreach (float x in new[] { -0.11f, 0.11f }) b.Add(SoftMesh.Ball(b.Paint(Teal, 0.5f), 0.05f, 0.028f, 0.02f, 10), new(x, 0.62f, 0.07f));
        return b.Build("DartMouth");
    }

    private static Node3D WallTorch()
    {
        var b = new ModelBuilder();
        var bronze = b.Paint(Bronze, 0.4f);
        b.Add(ModelKit.Box(bronze, new(0.12f, 0.20f, 0.04f), 0.01f), new(0, 0.30f, 0.02f));
        b.Rod(b.Paint(Wood, 0.8f), new(0, 0.16f, 0.05f), new(0, 0.52f, 0.20f), 0.028f);
        b.Add(SoftMesh.Loft(bronze, new Ring[] { new(0, 0.03f, 0.03f), new(0.09f, 0.07f, 0.07f) }, 12), new(0, 0.48f, 0.19f));
        Flame(b, new(0, 0.55f, 0.20f), 0.30f, 0.08f);
        return Root("Torch", b.Build("Torch"), new OmniLight3D { Position = new Vector3(0, 0.75f, 0.4f), OmniRange = 5.5f, LightEnergy = 0.9f, LightColor = new Color(1f, 0.70f, 0.38f), LightSpecular = 0.2f });
    }

    private static Node3D Coffer()
    {
        var b = new ModelBuilder();
        var wood = b.Paint(new Color(0.62f, 0.34f, 0.18f), 0.6f);
        var gold = b.Paint(Gold, 0.35f);
        b.Add(ModelKit.Box(wood, new(0.76f, 0.44f, 0.50f), 0.02f), new(0, 0.28f, 0));
        b.Add(ModelKit.Box(b.Paint(Ink, 1f), new(0.66f, 0.01f, 0.40f), 0.004f), new(0, 0.502f, 0));
        foreach (float x in new[] { -0.33f, 0.33f })
        {
            foreach (float z in new[] { -0.20f, 0.20f }) b.Add(ModelKit.Box(gold, new(0.07f, 0.52f, 0.07f), 0.015f), new(x, 0.26f, z));
        }
        b.Add(ModelKit.Box(b.Paint(Teal, 0.5f), new(0.50f, 0.20f, 0.02f), 0.006f), new(0, 0.28f, 0.252f));
        var l = new ModelBuilder();
        l.Add(ModelKit.Box(l.Paint(new Color(0.62f, 0.34f, 0.18f), 0.6f), new(0.80f, 0.09f, 0.54f), 0.03f), new(0, 0.045f, 0.27f));
        l.Add(ModelKit.Box(l.Paint(Gold, 0.35f), new(0.60f, 0.03f, 0.10f), 0.01f), new(0, 0.10f, 0.27f));
        var lid = l.Build("Lid");
        lid.Position = new(0, 0.51f, -0.27f);
        return Root("Coffer", b.Build("Box"), lid);
    }

    /// <summary>Somebody who ran here before: bones, a hat and a dart, lying along Z.</summary>
    private static Node3D Skeleton()
    {
        var b = new ModelBuilder();
        var bone = b.Paint(Bone, 0.8f);
        b.Add(SoftMesh.Ball(bone, 0.085f, 0.08f, 0.10f, 14), new(0.03f, 0.08f, 0.34f));
        foreach (float x in new[] { -0.032f, 0.032f }) b.Add(SoftMesh.Ball(b.Paint(Ink, 1f), 0.022f, 0.024f, 0.014f, 8), new(0.03f + x, 0.11f, 0.425f));
        Curve(b, bone, 0.020f, new(0.02f, 0.05f, 0.26f), new(0, 0.07f, 0.10f), new(-0.02f, 0.05f, -0.10f));
        for (int i = 0; i < 5; i++)
            foreach (float x in new[] { -1f, 1f })
                Curve(b, bone, 0.011f, new(0, 0.09f, 0.20f - i * 0.05f), new(x * (0.12f - i * 0.008f), 0.09f, 0.18f - i * 0.05f), new(x * 0.10f, 0.015f, 0.15f - i * 0.05f));
        b.Add(SoftMesh.Ball(bone, 0.10f, 0.04f, 0.06f, 12), new(-0.02f, 0.05f, -0.12f));
        b.Rod(bone, new(0.06f, 0.03f, -0.14f), new(0.16f, 0.03f, -0.44f), 0.020f);
        b.Rod(bone, new(-0.08f, 0.03f, -0.14f), new(-0.12f, 0.03f, -0.46f), 0.020f);
        b.Rod(bone, new(0.12f, 0.03f, 0.20f), new(0.34f, 0.03f, 0.30f), 0.016f);
        b.Rod(bone, new(-0.12f, 0.03f, 0.20f), new(-0.30f, 0.03f, 0.04f), 0.016f);
        var felt = b.Paint(new Color(0.44f, 0.30f, 0.18f), 0.95f);
        b.Add(ModelKit.Disc(felt, 0.17f, 0.02f, 0.008f, 20), new(-0.28f, 0.02f, 0.38f), new(4, 0, 6));
        b.Add(SoftMesh.Loft(felt, new Ring[] { new(0, 0.10f, 0.11f), new(0.10f, 0.08f, 0.09f) }, 14), new(-0.28f, 0.02f, 0.38f), new(4, 0, 6));
        b.Rod(b.Paint(Wood, 0.8f), new(0.04f, 0.08f, 0.05f), new(0.16f, 0.36f, -0.02f), 0.010f, 6);
        return b.Build("Skeleton");
    }

    // ---- the camp ----

    /// <summary>A camel lying down in one cell by two, facing +Z, with a saddle; the more it carries, the more bags hang on it.</summary>
    public static Node3D Camel(int packed = 0, Color? hide = null)
    {
        var b = new ModelBuilder();
        var fur = b.Paint(hide ?? new Color(0.80f, 0.58f, 0.34f), 0.95f);
        var dark = b.Paint((hide ?? new Color(0.80f, 0.58f, 0.34f)).Darkened(0.35f), 0.95f);
        var red = b.Paint(new Color(0.74f, 0.20f, 0.18f), 0.9f);
        var gold = b.Paint(new Color(0.95f, 0.76f, 0.34f), 0.7f);
        // The body from the tail to the chest, lying on folded legs.
        b.Place(SoftMesh.Loft(fur, new Ring[] { new(-0.80f, 0.12f, 0.14f), new(-0.60f, 0.30f, 0.28f), new(-0.10f, 0.37f, 0.34f), new(0.30f, 0.33f, 0.33f), new(0.55f, 0.18f, 0.22f) }, 18), new Transform3D(Basis.FromEuler(new(Mathf.Pi / 2, 0, 0)), new(0, 0.50f, -0.10f)));
        b.Add(SoftMesh.Ball(fur, 0.24f, 0.30f, 0.30f, 16), new(0, 0.95f, -0.22f)); // the hump
        Curve(b, fur, 0.115f, new(0, 0.55f, 0.38f), new(0, 0.52f, 0.62f), new(0, 0.86f, 0.74f), new(0, 1.24f, 0.70f));
        b.Add(SoftMesh.Ball(fur, 0.115f, 0.115f, 0.16f, 14), new(0, 1.33f, 0.76f));
        b.Add(SoftMesh.Ball(fur, 0.085f, 0.08f, 0.13f, 12), new(0, 1.28f, 0.92f));
        foreach (float x in new[] { -1f, 1f })
        {
            b.Add(SoftMesh.Ball(dark, 0.015f, 0.012f, 0.012f, 6), new(x * 0.035f, 1.30f, 1.04f));
            b.Add(SoftMesh.Ball(b.Paint(Ink, 0.3f), 0.022f, 0.024f, 0.02f, 8), new(x * 0.095f, 1.38f, 0.84f));
            b.Add(SoftMesh.Ball(fur, 0.035f, 0.05f, 0.02f, 8), new(x * 0.11f, 1.44f, 0.68f), new(0, 0, x * -35));
            b.Add(SoftMesh.Ball(fur, 0.11f, 0.15f, 0.30f, 12), new(x * 0.31f, 0.17f, -0.50f)); // hind legs folded
            b.Add(SoftMesh.Ball(fur, 0.075f, 0.09f, 0.24f, 10), new(x * 0.22f, 0.10f, 0.42f));
            b.Add(SoftMesh.Ball(dark, 0.07f, 0.045f, 0.09f, 10), new(x * 0.22f, 0.05f, 0.64f));
        }
        Curve(b, dark, 0.022f, new(0, 0.55f, -0.88f), new(0, 0.36f, -0.95f), new(0, 0.18f, -0.93f));
        // Blanket, saddle and bridle.
        for (int i = 0; i < 3; i++) // each band is a little longer than the one over it
            b.Place(SoftMesh.Loft(i % 2 == 0 ? red : gold, new Ring[] { new(-0.34f + i * 0.02f, 0.385f - i * 0.004f, 0.36f), new(0.30f - i * 0.02f, 0.385f - i * 0.004f, 0.36f) }, 20, smoothing: 1),
                new Transform3D(Basis.FromEuler(new(Mathf.Pi / 2, 0, 0)) * Basis.FromScale(new(1 + i * 0.012f, 1 - i * 0.30f, 1 + i * 0.012f)), new(0, 0.52f, -0.18f)));
        Curve(b, red, 0.035f, new(-0.24f, 0.86f, -0.02f), new(0, 1.18f, 0.06f), new(0.24f, 0.86f, -0.02f));
        b.Add(ModelKit.Ring(red, 0.098f, 0.022f), new(0, 1.28f, 0.88f), new(100, 0, 0));
        Curve(b, red, 0.012f, new(0.09f, 1.26f, 0.88f), new(0.16f, 0.90f, 0.62f), new(0.12f, 0.92f, 0.10f));
        for (int i = 0; i < Math.Min(packed, 6); i++)
        {
            float x = i % 2 == 0 ? 1 : -1, z = -0.42f + i / 2 * 0.24f;
            b.Add(SoftMesh.Ball(b.Paint(i % 3 == 0 ? Linen : i % 3 == 1 ? new Color(0.60f, 0.42f, 0.26f) : Teal, 0.95f), 0.13f, 0.17f, 0.13f, 12), new(x * 0.45f, 0.62f, z));
            b.Rod(b.Paint(Wood, 0.8f), new(x * 0.42f, 0.76f, z), new(x * 0.16f, 0.98f, z), 0.012f, 6);
        }
        return b.Build("Camel");
    }

    /// <summary>A round tent with stripes, for three cells by three, its door towards +Z.</summary>
    public static Node3D Tent(Color? stripe = null)
    {
        var b = new ModelBuilder();
        var cloth = b.Paint(Linen, 0.95f);
        var colour = b.Paint(stripe ?? new Color(0.72f, 0.26f, 0.20f), 0.95f);
        const int sides = 12;
        for (int i = 0; i < sides; i++) // panel by panel, the two in front left open
        {
            float a = Mathf.Tau * i / sides, c = Mathf.Tau * (i + 1) / sides;
            var paint = i % 2 == 0 ? cloth : colour;
            Vector3 P(float angle, float r, float y) => new(Mathf.Sin(angle) * r, y, Mathf.Cos(angle) * r);
            if (i is not (0 or sides - 1)) Panel(b, paint, P(a, 1.36f, 0), P(c, 1.36f, 0), P(c, 1.26f, 1.15f), P(a, 1.26f, 1.15f));
            Panel(b, paint, P(a, 1.46f, 1.10f), P(c, 1.46f, 1.10f), P(c, 0.03f, 2.15f), P(a, 0.03f, 2.15f));
        }
        var wood = b.Paint(Wood, 0.8f);
        b.Rod(wood, new(0, 0, 0), new(0, 2.42f, 0), 0.035f);
        b.Place(ModelKit.Box(colour, new(0.34f, 0.18f, 0.012f), 0.004f), new Transform3D(Basis.Identity, new(0.18f, 2.32f, 0)));
        b.Add(ModelKit.Disc(b.Paint(new Color(0.22f, 0.36f, 0.50f), 0.95f), 0.95f, 0.03f, 0.01f, 24), new(0, 0.015f, 0));
        b.Add(SoftMesh.Ball(colour, 0.24f, 0.10f, 0.18f, 12), new(-0.35f, 0.12f, 0.30f));
        return b.Build("Tent");
    }

    /// <summary>A flat piece of cloth between four corners, seen from both sides.</summary>
    private static void Panel(ModelBuilder b, Material paint, Vector3 a, Vector3 c, Vector3 d, Vector3 e)
    {
        var across = c - a;
        var out1 = across.Cross(e - a).Normalized() * 0.012f;
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        tool.SetMaterial(paint);
        foreach (float side in new[] { 1f, -1f })
        {
            var o = out1 * side;
            var corners = side > 0 ? new[] { a, e, d, a, d, c } : new[] { a, d, e, a, c, d };
            foreach (var p in corners)
            {
                tool.SetNormal(o.Normalized());
                tool.AddVertex(p + o);
            }
        }
        tool.Index();
        b.Add(tool.Commit());
    }

    private static Node3D Campfire()
    {
        var b = new ModelBuilder();
        for (int i = 0; i < 9; i++)
        {
            var way = Vector3.Back.Rotated(Vector3.Up, i * Mathf.Tau / 9);
            b.Add(SoftMesh.Ball(b.Paint(new Color(0.55f, 0.50f, 0.45f).Darkened(i % 3 * 0.1f), 0.95f), 0.09f, 0.07f, 0.08f, 8), way * 0.36f + Vector3.Up * 0.05f);
        }
        var log = b.Paint(Wood.Darkened(0.2f), 0.9f);
        for (int i = 0; i < 4; i++)
        {
            var way = Vector3.Back.Rotated(Vector3.Up, 0.4f + i * Mathf.Tau / 4);
            b.Rod(log, way * 0.28f + Vector3.Up * 0.05f, way * -0.05f + Vector3.Up * 0.24f, 0.045f);
        }
        Flame(b, new(0, 0.10f, 0), 0.46f, 0.14f);
        Flame(b, new(0.12f, 0.08f, 0.05f), 0.30f, 0.09f);
        Flame(b, new(-0.10f, 0.08f, -0.06f), 0.34f, 0.09f);
        // A kettle on three legs.
        var iron = b.Paint(new Color(0.22f, 0.21f, 0.22f), 0.5f);
        for (int i = 0; i < 3; i++) b.Rod(iron, Vector3.Back.Rotated(Vector3.Up, 0.2f + i * Mathf.Tau / 3) * 0.44f, new(0, 1.05f, 0), 0.014f, 6);
        b.Rod(iron, new(0, 1.05f, 0), new(0, 0.86f, 0), 0.008f, 6);
        b.Add(SoftMesh.Ball(iron, 0.12f, 0.10f, 0.12f, 14), new(0, 0.77f, 0));
        return b.Build("Campfire");
    }

    /// <summary>A palm 3.4 high for one cell.</summary>
    /// <param name="seed">Which way it leans.</param>
    public static Node3D Palm(int seed = 0, Color? leaves = null)
    {
        var b = new ModelBuilder();
        float lean = 0.18f + seed * 0.06f, turn = seed * 2.1f;
        var trunk = new Vector3[] { new(0, 0, 0), new(lean * 0.3f, 0.9f, 0), new(lean * 0.9f, 1.9f, 0), new(lean * 1.8f, 2.8f, 0) };
        for (int i = 0; i < trunk.Length; i++) trunk[i] = trunk[i].Rotated(Vector3.Up, turn);
        for (int i = 0; i < 15; i++)
        {
            float t = i / 15f * 3;
            b.Add(SoftMesh.Loft(b.Paint(Wood.Lightened(i % 2 == 0 ? 0.18f : 0.08f), 0.95f), new Ring[] { new(0, 0.115f - i * 0.003f, 0.115f - i * 0.003f), new(0.21f, 0.135f - i * 0.003f, 0.135f - i * 0.003f) }, 10, smoothing: 1), Along(trunk, t), new(0, i * 40, 0));
        }
        var top = trunk[^1];
        var green = leaves ?? new Color(0.34f, 0.56f, 0.24f);
        for (int i = 0; i < 9; i++)
        {
            float a = i * Mathf.Tau / 9 + seed;
            var way = new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a));
            float droop = i % 2 == 0 ? 0.75f : 0.35f, reach = i % 2 == 0 ? 1.15f : 1.0f;
            var rib = new[] { top, top + way * reach * 0.45f + Vector3.Up * 0.32f, top + way * reach + Vector3.Up * (0.10f - droop) };
            var leaf = b.Paint(i % 2 == 0 ? green : green.Lightened(0.10f), 0.8f);
            Curve(b, leaf, 0.018f, rib);
            for (int k = 1; k < 9; k++)
            {
                float t = k / 9f * 2;
                var at = Along(rib, t);
                var ahead = (Along(rib, Mathf.Min(t + 0.1f, 2)) - at).Normalized();
                foreach (float s in new[] { -1f, 1f })
                {
                    var across = (ahead * 0.55f + way.Cross(Vector3.Up) * s + Vector3.Down * 0.35f).Normalized();
                    float length = 0.34f - Mathf.Abs(k - 3.5f) * 0.04f;
                    b.Place(SoftMesh.Ball(leaf, 0.035f, length / 2, 0.008f, 6), new Transform3D(new Basis(new Quaternion(Vector3.Up, across)), at + across * length / 2));
                }
            }
        }
        for (int i = 0; i < 6; i++) b.Add(SoftMesh.Ball(b.Paint(new Color(0.62f, 0.30f, 0.12f), 0.6f), 0.05f, 0.06f, 0.05f, 8), top + new Vector3(Mathf.Sin(i) * 0.13f, -0.08f - i % 2 * 0.06f, Mathf.Cos(i) * 0.13f));
        return b.Build("Palm");
    }

    /// <summary>An obelisk 3 high for one cell, with signs and a golden tip.</summary>
    public static Node3D Obelisk(Color? stone = null)
    {
        var b = new ModelBuilder();
        var rock = stone ?? Sand.Lightened(0.06f);
        b.Add(ModelKit.Box(b.Paint(rock, 0.9f), new(0.80f, 0.24f, 0.80f), 0.03f), new(0, 0.12f, 0));
        b.Add(ModelKit.Box(b.Paint(rock, 0.9f), new(0.56f, 2.30f, 0.56f), 0.02f, taper: 0.72f), new(0, 1.39f, 0));
        b.Add(ModelKit.Box(b.Paint(Gold, 0.3f), new(0.40f, 0.36f, 0.40f), 0.01f, taper: 0.05f), new(0, 2.72f, 0));
        var sign = b.Paint(rock.Darkened(0.45f), 0.9f);
        for (int side = 0; side < 4; side++)
        for (int i = 0; i < 6; i++)
        {
            float y = 0.55f + i * 0.32f, z = 0.275f - (y - 0.24f) * 0.034f;
            var turn = new Basis(Vector3.Up, side * Mathf.Pi / 2);
            Mesh mark = ((i + side) % 3) switch
            {
                0 => ModelKit.Box(sign, new(0.17f, 0.05f, 0.012f), 0.004f),
                1 => SoftMesh.Ball(sign, 0.07f, 0.06f, 0.008f, 10),
                _ => ModelKit.Box(sign, new(0.05f, 0.16f, 0.012f), 0.004f),
            };
            b.Place(mark, new Transform3D(turn, turn * new Vector3(0, y, z)));
        }
        return b.Build("Obelisk");
    }
}
