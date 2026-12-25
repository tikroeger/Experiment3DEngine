using System;
using Godot;
using Opera;
using Sim;

/// <summary>
/// How the things and people of Full House look. What an opera house has anyway comes from <see cref="OperaProps"/>; here are the
/// things It lays hands on, each of which shows from afar whether it is all right, and what is built.
/// Fronts look along +Z, as the engine expects it.
/// </summary>
public static class OperaModels
{
    private static readonly Color Brass = new(0.86f, 0.64f, 0.28f), Iron = new(0.25f, 0.25f, 0.30f), Wood = new(0.46f, 0.27f, 0.16f), Pale = new(0.95f, 0.91f, 0.80f);
    private static readonly Color Velvet = new(0.70f, 0.10f, 0.18f), Rope = new(0.78f, 0.66f, 0.44f), GasLight = new(1f, 0.78f, 0.42f), Glass = new(0.72f, 0.86f, 0.92f);

    /// <summary>The three who can be sent about, in the colours of their cards.</summary>
    public static readonly Color[] HandColors = [new(0.25f, 0.68f, 0.72f), new(0.93f, 0.66f, 0.24f), new(0.56f, 0.76f, 0.36f)];
    public static readonly Color SingerColor = new(0.98f, 0.62f, 0.72f), UsherColor = new(0.86f, 0.20f, 0.22f);

    public static void Register(EntityModels models)
    {
        static float Broken(Entity e) => e.Get(OperaKeys.Broken).AsBool ? 1 : 0;
        static float On(Entity e) => e.IsOn ? 1 : 0;
        // What It has done shows on the thing itself: it leans, and a part of it has moved.
        void Thing(string name, Func<Node3D> build, float lean, PosePart? part = null) => models.Register(name, new(_ => build())
        {
            Motions =
            [
                new("", Broken, 0.5f, (body, t, _) => body.Rotation = new Vector3(0, 0, lean * t)),
                new("Part", Broken, 0.5f, part ?? ((_, _, _) => { })),
                new("Fine", Broken, 0.2f, (fine, t, _) => fine.Visible = t < 0.5f),
            ],
        });

        models.Register(OperaDefs.Seat, new(_ => Seat()));
        models.Register(OperaDefs.Post, new(_ => Post()));
        models.Register(OperaDefs.Mirror, new(shape => Mirror(shape.Size)));
        models.Register(OperaDefs.Panel, new(shape => Panel(shape.Size, shape.Height)) { CanBeCut = true });
        models.Register(OperaDefs.Lamp, new(_ => GasLamp())
        {
            Motions =
            [
                new("Lit", On, 0.15f, (lit, t, _) => lit.Visible = t > 0.5f),
                new("Light", On, 0.3f, (light, t, _) => { light.Visible = t > 0.01f; ((OmniLight3D)light).LightEnergy = LampEnergy * t; }),
            ],
        });

        Thing("music_desk", MusicDesk, 0.1f, (pages, t, _) => { pages.Position = new Vector3(0.5f * t, 1.05f - 0.98f * t, 0.1f); pages.Rotation = new Vector3(-0.5f + 1.9f * t, 0.9f * t, 0); });
        Thing("lime_light", LimeLight, 0, (head, t, _) => head.RotationDegrees = new Vector3(8 + 50 * t, 0, 0));
        Thing("gas_cock", GasCock, 0, (wheel, t, _) => wheel.Rotation = new Vector3(0, 0, 2.4f * t));
        Thing("trap_lever", TrapLever, 0, (lever, t, _) => lever.Rotation = new Vector3(1.1f * t - 0.5f, 0, 0));
        Thing("hoist", Hoist, 0.12f, (load, t, _) => load.Position = new Vector3(0, -0.7f * t, 0));
        Thing("box_bell", BoxBell, 0, (bell, t, _) => bell.Rotation = new Vector3(0, 0, 0.8f * t));
        Thing("stove", Stove, 0, (door, t, _) => door.Rotation = new Vector3(0, -1.9f * t, 0));
        Thing("portrait", Portrait, 0, (picture, t, _) => picture.Rotation = new Vector3(0, 0, 2.7f * t));
        Thing("winch", Winch, 0, (drum, t, _) => drum.Rotation = new Vector3(3.5f * t, 0, 0));
        Thing("anchor", Anchor, 0.1f, (rope, t, _) => rope.Scale = new Vector3(1, 1 - 0.75f * t, 1));
        Thing("counterweight", Counterweight, 0, (weight, t, _) => weight.Position = new Vector3(0.3f * t, 0.95f - 0.85f * t, 0.1f * t));
        Thing("dressing_glass", DressingGlass, 0, (glass, t, _) => glass.Rotation = new Vector3(0, 0, 0.35f * t));
        Thing("call_board", CallBoard, 0, (slip, t, _) => { slip.Position = new Vector3(0.1f * t, 1.35f - 1.3f * t, 0.09f + 0.3f * t); slip.Rotation = new Vector3(-1.5f * t, 0, 0); });

        models.Register("harp", new(_ => OperaProps.Harp()));
        models.Register("cello", new(_ => OperaProps.Cello()));
        models.Register("old_throne", new(_ => OperaProps.Throne()));
        models.Register("painted_moon", new(_ => Smaller(OperaProps.Scenery(SceneryKind.Moon), 0.62f)));
        models.Register("painted_castle", new(_ => Smaller(OperaProps.Scenery(SceneryKind.Castle), 0.62f)));
    }

    private const float LampEnergy = 1.5f;

    private static Node3D Smaller(Node3D model, float by)
    {
        var root = new Node3D { Name = "Smaller" };
        model.Scale = Vector3.One * by;
        root.AddChild(model);
        return root;
    }

    /// <summary>What a thing in the hand looks like, before it is paid for.</summary>
    public static Node3D Ghost(string building) => building switch
    {
        OperaDefs.Seat => Seat(),
        OperaDefs.Post => Post(),
        OperaDefs.Lamp => GasLamp(),
        OperaDefs.Mirror => Mirror(new Vector3(3, 2, 0.1f)),
        _ => new Node3D(),
    };

    // ---- what is built ----

    /// <summary>An armchair for one, which looks at the stage in the north.</summary>
    private static Node3D Seat()
    {
        var b = new ModelBuilder();
        var red = b.Paint(Velvet, 0.95f);
        var gold = b.Paint(Brass, 0.4f);
        var brown = b.Paint(Wood, 0.5f);
        b.Add(ModelKit.Box(red, new(0.60f, 0.16f, 0.52f), 0.06f), new(0, 0.40f, -0.05f));
        b.Add(ModelKit.Box(brown, new(0.70f, 0.72f, 0.10f), 0.05f), new(0, 0.66f, 0.27f), new(10, 0, 0));
        b.Add(ModelKit.Box(red, new(0.58f, 0.56f, 0.10f), 0.05f), new(0, 0.68f, 0.21f), new(10, 0, 0));
        foreach (float x in new[] { -0.34f, 0.34f }) b.Add(ModelKit.Box(brown, new(0.08f, 0.58f, 0.50f), 0.03f), new(x, 0.30f, 0));
        b.Add(SoftMesh.Ball(gold, 0.05f, 0.05f, 0.04f, 8), new(0, 1.04f, 0.33f));
        return b.Build("Seat");
    }

    /// <summary>A round mat with a brass post, and an arrow on the mat for where the usher looks.</summary>
    private static Node3D Post()
    {
        var b = new ModelBuilder();
        var red = b.Paint(UsherColor, 0.9f);
        var gold = b.Paint(Brass, 0.35f, 0.25f);
        b.Add(ModelKit.Disc(red, 0.44f, 0.04f, 0.01f), new(0, 0.02f, 0));
        b.Add(ModelKit.Ring(gold, 0.43f, 0.03f), new(0, 0.04f, 0));
        b.Add(ModelKit.Box(gold, new(0.09f, 0.03f, 0.40f), 0.01f), new(0, 0.05f, 0.04f));
        foreach (float side in new[] { -1f, 1f }) b.Add(ModelKit.Box(gold, new(0.09f, 0.03f, 0.26f), 0.01f), new(side * 0.08f, 0.05f, 0.26f), new(0, side * -45, 0));
        b.Rod(gold, new(-0.36f, 0, -0.30f), new(-0.36f, 0.95f, -0.30f), 0.025f);
        b.Add(SoftMesh.Ball(gold, 0.06f, 0.06f, 0.06f, 10), new(-0.36f, 1.0f, -0.30f));
        return b.Build("Post");
    }

    /// <summary>A gas lamp on a stand, with its light. The light is only for the eye: what is seen by it the rules know from the LightMap.</summary>
    private static Node3D GasLamp()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Iron, 0.4f);
        var brass = b.Paint(Brass, 0.35f);
        b.Add(ModelKit.Disc(iron, 0.20f, 0.06f, 0.02f), new(0, 0.03f, 0));
        b.Rod(iron, new(0, 0, 0), new(0, 1.55f, 0), 0.03f);
        b.Add(ModelKit.Disc(brass, 0.13f, 0.05f, 0.02f), new(0, 1.58f, 0));
        b.Add(ModelKit.Disc(brass, 0.12f, 0.05f, 0.02f), new(0, 1.98f, 0));
        for (int i = 0; i < 4; i++)
        {
            var way = Vector3.Back.Rotated(Vector3.Up, (i + 0.5f) * Mathf.Tau / 4) * 0.115f;
            b.Rod(brass, way + Vector3.Up * 1.58f, way + Vector3.Up * 1.98f, 0.01f, 6);
        }
        var root = PropKit.Root("GasLamp", b.Build("Stand"));
        var lit = new ModelBuilder();
        lit.Add(SoftMesh.Ball(lit.Paint(GasLight, 0.3f, 2.6f), 0.08f, 0.14f, 0.08f, 10), new(0, 1.78f, 0));
        root.AddChild(lit.Build("Lit"));
        root.AddChild(new OmniLight3D { Name = "Light", Position = new Vector3(0, 1.9f, 0), OmniRange = 6.5f, OmniAttenuation = 1.1f, LightEnergy = LampEnergy, LightSpecular = 0.2f, LightColor = GasLight });
        return root;
    }

    private static Node3D Mirror(Vector3 size)
    {
        var b = new ModelBuilder();
        var gold = b.Paint(Brass, 0.35f, 0.15f);
        var glass = b.Paint(Glass, 0.08f, 0.35f);
        float w = size.X - 0.1f, h = size.Y;
        b.Add(ModelKit.Box(glass, new(w - 0.1f, h - 0.1f, 0.02f), 0.005f), new(0, h / 2, 0.05f));
        foreach (float side in new[] { -1f, 1f })
        {
            b.Add(ModelKit.Box(gold, new(0.10f, h, 0.09f), 0.03f), new(side * (w / 2 - 0.05f), h / 2, 0.05f));
            b.Add(ModelKit.Box(gold, new(w, 0.10f, 0.09f), 0.03f), new(0, h / 2 + side * (h / 2 - 0.05f), 0.05f));
        }
        for (int i = 0; i < 3; i++) b.Add(ModelKit.Box(b.Paint(Colors.White, 0.1f, 0.7f), new(0.05f, h * 0.55f, 0.02f), 0.005f), new(-w * 0.28f + i * 0.16f, h * 0.52f, 0.055f), new(0, 0, -24));
        return b.Build("Mirror");
    }

    /// <summary>A piece of wall that comes out: one sees the frame around it.</summary>
    private static Node3D Panel(Vector3 size, float height)
    {
        var b = new ModelBuilder();
        var cloth = b.Paint(new Color(0.36f, 0.42f, 0.50f), 0.9f);
        var gold = b.Paint(Brass, 0.4f, 0.1f);
        b.Add(ModelKit.Box(cloth, new(size.X - 0.04f, height, 0.14f), 0.02f), new(0, height / 2, 0));
        foreach (float side in new[] { -1f, 1f }) b.Add(ModelKit.Box(gold, new(0.08f, height + 0.03f, 0.19f), 0.02f), new(side * (size.X / 2 - 0.05f), height / 2, 0));
        b.Add(ModelKit.Box(gold, new(size.X - 0.04f, 0.06f, 0.19f), 0.02f), new(0, height, 0));
        return b.Build("Panel");
    }

    // ---- what It lays hands on ----

    private static Node3D With(string name, ModelBuilder body, Action<ModelBuilder> part, Vector3 at = default, Action<ModelBuilder>? fine = null)
    {
        var root = PropKit.Root(name, body.Build("Body"));
        var moving = new ModelBuilder();
        part(moving);
        var node = moving.Build("Part");
        node.Position = at;
        root.AddChild(node);
        if (fine != null)
        {
            var good = new ModelBuilder();
            fine(good);
            root.AddChild(good.Build("Fine"));
        }
        return root;
    }

    private static Node3D MusicDesk()
    {
        var b = new ModelBuilder();
        var wood = b.Paint(Wood, 0.5f);
        b.Add(ModelKit.Disc(wood, 0.24f, 0.06f, 0.02f), new(0, 0.03f, 0));
        b.Rod(wood, new(0, 0, 0), new(0, 0.95f, 0), 0.04f);
        b.Add(ModelKit.Box(wood, new(0.70f, 0.04f, 0.46f), 0.02f), new(0, 1.0f, 0.05f), new(-28, 0, 0));
        return With("MusicDesk", b, p =>
        {
            foreach (float side in new[] { -1f, 1f }) p.Add(ModelKit.Box(p.Paint(Pale, 0.8f, 0.15f), new(0.28f, 0.02f, 0.36f), 0.008f), new(side * 0.15f, 0.03f, 0), new(0, 0, side * 5));
        }, new(0, 1.05f, 0.1f));
    }

    private static Node3D LimeLight()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Iron, 0.4f);
        for (int i = 0; i < 3; i++) b.Rod(iron, new(0, 0.9f, 0), Vector3.Back.Rotated(Vector3.Up, i * Mathf.Tau / 3) * 0.42f, 0.03f, 6);
        b.Rod(iron, new(0, 0.8f, 0), new(0, 1.25f, 0), 0.04f);
        return With("LimeLight", b, p =>
        {
            var brass = p.Paint(Brass, 0.35f);
            p.Add(ModelKit.Disc(brass, 0.26f, 0.55f, 0.05f), new(0, 0.15f, 0), new(90, 0, 0));
            p.Add(ModelKit.Disc(p.Paint(Iron, 0.4f), 0.30f, 0.06f, 0.02f), new(0, 0.15f, 0.26f), new(90, 0, 0));
        }, new(0, 1.25f, 0), f => f.Add(ModelKit.Disc(f.Paint(new Color(0.92f, 1f, 0.84f), 0.2f, 3f), 0.23f, 0.04f, 0.01f), new(0, 1.36f, 0.31f), new(98, 0, 0)));
    }

    private static Node3D GasCock()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Iron, 0.4f);
        var brass = b.Paint(Brass, 0.4f);
        b.Rod(brass, new(-0.45f, 0.5f, -0.2f), new(0.45f, 0.5f, -0.2f), 0.07f);
        foreach (float x in new[] { -0.3f, 0.3f }) b.Rod(brass, new(x, 0, -0.2f), new(x, 1.5f, -0.2f), 0.06f);
        b.Add(ModelKit.Disc(iron, 0.17f, 0.10f, 0.02f), new(0.3f, 1.35f, -0.12f), new(90, 0, 0));
        b.Add(ModelKit.Disc(b.Paint(Pale, 0.5f, 0.2f), 0.14f, 0.02f, 0.005f), new(0.3f, 1.35f, -0.06f), new(90, 0, 0));
        b.Rod(brass, new(0, 0.5f, -0.2f), new(0, 0.85f, 0), 0.05f);
        return With("GasCock", b, p =>
        {
            var red = p.Paint(new Color(0.80f, 0.16f, 0.12f), 0.5f);
            p.Add(ModelKit.Ring(red, 0.24f, 0.05f), default, new(90, 0, 0));
            for (int i = 0; i < 2; i++) p.Add(ModelKit.Box(red, new(0.46f, 0.05f, 0.04f), 0.01f), default, new(0, 0, i * 90 + 20));
        }, new(0, 0.9f, 0.08f));
    }

    private static Node3D TrapLever()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Iron, 0.4f);
        b.Add(ModelKit.Box(iron, new(0.50f, 0.22f, 0.60f), 0.04f), new(0, 0.11f, 0));
        for (int i = 0; i < 3; i++) b.Add(ModelKit.Box(b.Paint(Brass, 0.4f), new(0.52f, 0.03f, 0.05f), 0.01f), new(0, 0.235f, -0.18f + i * 0.18f));
        return With("TrapLever", b, p =>
        {
            p.Rod(p.Paint(Iron, 0.4f), default, new(0, 0.95f, 0), 0.04f);
            p.Add(SoftMesh.Ball(p.Paint(new Color(0.82f, 0.16f, 0.12f), 0.4f), 0.10f, 0.10f, 0.10f), new(0, 0.98f, 0));
        }, new(0, 0.18f, 0));
    }

    private static Node3D Hoist()
    {
        var b = new ModelBuilder();
        var wood = b.Paint(Wood, 0.6f);
        foreach (float x in new[] { -0.4f, 0.4f }) b.Add(ModelKit.Box(wood, new(0.10f, 1.9f, 0.10f), 0.02f), new(x, 0.95f, 0));
        b.Add(ModelKit.Box(wood, new(0.95f, 0.12f, 0.14f), 0.02f), new(0, 1.9f, 0));
        b.Add(ModelKit.Box(wood, new(0.95f, 0.10f, 0.40f), 0.02f), new(0, 0.05f, 0));
        return With("Hoist", b, p =>
        {
            var rope = p.Paint(Rope, 0.9f);
            foreach (float x in new[] { -0.2f, 0f, 0.2f }) p.Rod(rope, new(x, 1.9f, 0), new(x, 1.0f, 0), 0.025f, 6);
            p.Add(ModelKit.Box(p.Paint(new Color(0.52f, 0.20f, 0.18f), 0.7f), new(0.56f, 0.30f, 0.22f), 0.03f), new(0, 0.9f, 0));
        });
    }

    private static Node3D BoxBell()
    {
        var b = new ModelBuilder();
        var wood = b.Paint(Wood, 0.5f);
        b.Add(ModelKit.Box(wood, new(0.36f, 0.85f, 0.30f), 0.04f), new(0, 0.42f, 0));
        b.Add(ModelKit.Box(b.Paint(Velvet, 0.9f), new(0.40f, 0.04f, 0.34f), 0.02f), new(0, 0.87f, 0));
        b.Rod(b.Paint(Brass, 0.4f), new(0, 0.88f, -0.1f), new(0, 1.45f, -0.1f), 0.02f);
        return With("BoxBell", b, p =>
        {
            var gold = p.Paint(Brass, 0.3f, 0.2f);
            p.Add(SoftMesh.Loft(gold, [new(-0.30f, 0.20f, 0.20f), new(-0.22f, 0.14f, 0.14f), new(-0.05f, 0.10f, 0.10f), new(0, 0.04f, 0.04f)], 14));
            p.Add(SoftMesh.Ball(gold, 0.05f, 0.05f, 0.05f, 8), new(0, -0.31f, 0));
        }, new(0, 1.42f, 0));
    }

    private static Node3D Stove()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Iron.Darkened(0.2f), 0.5f);
        b.Add(ModelKit.Disc(iron, 0.34f, 1.05f, 0.05f), new(0, 0.60f, 0));
        b.Add(ModelKit.Disc(b.Paint(Brass, 0.4f), 0.37f, 0.05f, 0.02f), new(0, 1.10f, 0));
        b.Rod(iron, new(0, 1.1f, -0.1f), new(0, 2.2f, -0.1f), 0.09f);
        b.Add(ModelKit.Box(b.Paint(new Color(1f, 0.46f, 0.14f), 0.4f, 1.8f), new(0.26f, 0.22f, 0.04f), 0.02f), new(0, 0.55f, 0.32f));
        return With("Stove", b, p => p.Add(ModelKit.Box(p.Paint(Iron, 0.4f), new(0.32f, 0.30f, 0.04f), 0.02f), new(0.16f, 0, 0)), new(-0.16f, 0.55f, 0.36f));
    }

    private static Node3D Portrait()
    {
        var b = new ModelBuilder();
        var wood = b.Paint(Wood, 0.5f);
        foreach (float x in new[] { -0.3f, 0.3f }) b.Rod(wood, new(x, 0, 0.1f), new(0, 1.8f, -0.05f), 0.03f, 6);
        b.Rod(wood, new(0, 0, -0.35f), new(0, 1.8f, -0.05f), 0.03f, 6);
        return With("Portrait", b, p =>
        {
            p.Add(ModelKit.Box(p.Paint(Brass, 0.4f, 0.1f), new(0.72f, 0.92f, 0.06f), 0.03f));
            p.Add(ModelKit.Box(p.Paint(new Color(0.20f, 0.26f, 0.24f), 0.8f), new(0.58f, 0.78f, 0.02f), 0.005f), new(0, 0, 0.035f));
            p.Add(SoftMesh.Ball(p.Paint(new Color(0.92f, 0.74f, 0.62f), 0.7f), 0.12f, 0.15f, 0.03f), new(0, 0.12f, 0.05f));
            p.Add(SoftMesh.Ball(p.Paint(new Color(0.12f, 0.12f, 0.16f), 0.7f), 0.24f, 0.20f, 0.03f), new(0, -0.22f, 0.045f));
            p.Add(ModelKit.Disc(p.Paint(new Color(0.12f, 0.12f, 0.16f), 0.7f), 0.10f, 0.03f, 0.01f), new(0, 0.30f, 0.05f), new(90, 0, 0));
        }, new(0, 1.15f, 0.10f));
    }

    private static Node3D Winch()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Iron, 0.4f);
        foreach (float x in new[] { -0.38f, 0.38f }) b.Add(ModelKit.Box(iron, new(0.08f, 0.95f, 0.60f), 0.03f, null, 0.5f), new(x, 0.47f, 0));
        b.Rod(b.Paint(Rope, 0.9f), new(0, 0.95f, 0), new(0, 2.6f, -0.4f), 0.03f, 6);
        return With("Winch", b, p =>
        {
            p.Add(ModelKit.Disc(p.Paint(Rope, 0.9f), 0.24f, 0.66f, 0.03f), default, new(0, 0, 90));
            p.Add(ModelKit.Disc(p.Paint(Brass, 0.4f), 0.32f, 0.05f, 0.01f), new(0.33f, 0, 0), new(0, 0, 90));
            p.Rod(p.Paint(Iron, 0.4f), new(0.45f, 0, 0), new(0.45f, 0.36f, 0), 0.03f, 6);
            p.Rod(p.Paint(new Color(0.82f, 0.16f, 0.12f), 0.4f), new(0.45f, 0.36f, 0), new(0.62f, 0.36f, 0), 0.04f, 6);
        }, new(0, 0.80f, 0));
    }

    private static Node3D Anchor()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Iron, 0.4f);
        b.Add(ModelKit.Box(iron, new(0.60f, 0.16f, 0.60f), 0.04f), new(0, 0.08f, 0));
        b.Add(ModelKit.Ring(b.Paint(Brass, 0.4f), 0.16f, 0.05f), new(0, 0.30f, 0), new(90, 0, 0));
        return With("Anchor", b, p =>
        {
            var rope = p.Paint(Rope, 0.9f);
            p.Rod(rope, default, new(0, 2.3f, 0), 0.05f);
            for (int i = 0; i < 4; i++) p.Add(ModelKit.Ring(rope, 0.10f, 0.05f), new(0, 0.10f + i * 0.07f, 0));
        }, new(0, 0.40f, 0));
    }

    private static Node3D Counterweight()
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Iron, 0.4f);
        foreach (float x in new[] { -0.32f, 0.32f }) b.Rod(iron, new(x, 0, 0), new(x, 2.1f, 0), 0.03f);
        b.Rod(iron, new(-0.36f, 2.1f, 0), new(0.36f, 2.1f, 0), 0.04f);
        return With("Counterweight", b, p =>
        {
            var dark = p.Paint(Iron.Darkened(0.2f), 0.6f);
            for (int i = 0; i < 3; i++) p.Add(ModelKit.Box(i == 1 ? p.Paint(new Color(0.70f, 0.16f, 0.14f), 0.6f) : dark, new(0.46f, 0.18f, 0.30f), 0.03f), new(0, i * 0.20f, 0));
        }, new(0, 0.95f, 0), f => f.Rod(f.Paint(Rope, 0.9f), new(0, 1.45f, 0), new(0, 2.1f, 0), 0.03f, 6));
    }

    private static Node3D DressingGlass()
    {
        var b = new ModelBuilder();
        var white = b.Paint(Pale, 0.6f);
        b.Add(ModelKit.Box(white, new(0.90f, 0.08f, 0.45f), 0.03f), new(0, 0.74f, 0));
        foreach (float x in new[] { -0.38f, 0.38f }) b.Add(ModelKit.Box(white, new(0.08f, 0.72f, 0.38f), 0.02f), new(x, 0.36f, 0));
        for (int i = 0; i < 3; i++) b.Add(ModelKit.Disc(b.Paint(new Color(0.96f, 0.50f + 0.1f * i, 0.62f), 0.4f), 0.05f, 0.12f, 0.02f, 10), new(-0.3f + i * 0.13f, 0.84f, 0.08f));
        return With("DressingGlass", b, p =>
        {
            p.Add(SoftMesh.Ball(p.Paint(Brass, 0.4f), 0.32f, 0.42f, 0.04f));
            p.Add(SoftMesh.Ball(p.Paint(Glass, 0.08f, 0.5f), 0.27f, 0.37f, 0.05f), new(0, 0, 0.01f));
        }, new(0, 1.24f, -0.12f));
    }

    private static Node3D CallBoard()
    {
        var b = new ModelBuilder();
        foreach (float x in new[] { -0.4f, 0.4f }) b.Rod(b.Paint(Wood, 0.5f), new(x, 0, 0), new(x, 1.7f, 0), 0.03f);
        b.Add(ModelKit.Box(b.Paint(Wood, 0.5f), new(0.92f, 0.80f, 0.06f), 0.02f), new(0, 1.25f, 0));
        b.Add(ModelKit.Box(b.Paint(new Color(0.18f, 0.34f, 0.26f), 0.9f), new(0.80f, 0.68f, 0.02f), 0.005f), new(0, 1.25f, 0.035f));
        foreach (var (x, y) in new[] { (-0.26f, 1.40f), (0.26f, 1.42f), (-0.22f, 1.08f), (0.24f, 1.10f) }) b.Add(ModelKit.Box(b.Paint(Pale, 0.8f, 0.1f), new(0.18f, 0.14f, 0.01f), 0.003f), new(x, y, 0.05f), new(0, 0, x * 20));
        return With("CallBoard", b, p => p.Add(ModelKit.Box(p.Paint(new Color(1f, 0.72f, 0.78f), 0.8f, 0.3f), new(0.22f, 0.18f, 0.01f), 0.003f)), new(0, 1.35f, 0.09f));
    }

    // ---- people ----

    private static readonly Color[] Coats =
    [
        new(0.16f, 0.17f, 0.24f), new(0.30f, 0.14f, 0.24f), new(0.14f, 0.26f, 0.28f), new(0.42f, 0.18f, 0.20f), new(0.22f, 0.22f, 0.22f), new(0.36f, 0.30f, 0.46f), new(0.20f, 0.30f, 0.20f), new(0.52f, 0.40f, 0.26f),
    ];
    private static readonly Color[] Hairs = [new(0.16f, 0.11f, 0.09f), new(0.34f, 0.21f, 0.12f), new(0.62f, 0.44f, 0.24f), new(0.72f, 0.72f, 0.72f), new(0.45f, 0.19f, 0.10f)];
    private static readonly Color[] Skins = [new(0.95f, 0.78f, 0.66f), new(0.86f, 0.64f, 0.50f), new(0.58f, 0.39f, 0.28f), new(0.40f, 0.26f, 0.19f)];

    public static (Color Color, Outfit Outfit) Look(OperaGame game, Agent a)
    {
        foreach (var h in game.Hands)
            if (h.AgentId == a.Id)
                return (HandColors[h.Index], new Outfit
                {
                    CoatColor = HandColors[h.Index], CoatTrim = HandColors[h.Index].Darkened(0.4f), Coat = h.Index == 0 ? CoatStyle.LongCoat : CoatStyle.Jacket, Skin = Skins[h.Index == 1 ? 2 : 0],
                    Hair = h.Index == 1 ? HairStyle.Short : h.Index == 0 ? HairStyle.Bun : HairStyle.Bob, HairColor = Hairs[h.Index == 0 ? 3 : h.Index == 1 ? 0 : 4], Size = 1.06f,
                });
        if (a.Id == game.Singer.Id)
            return (SingerColor, new Outfit { CoatColor = SingerColor, CoatTrim = new Color(1f, 0.92f, 0.94f), Coat = CoatStyle.LongCoat, Hair = HairStyle.Bun, HairColor = Hairs[0], Skin = Skins[1], Size = 1.06f });
        if (a.Name == "usher")
            return (UsherColor, new Outfit { CoatColor = UsherColor, CoatTrim = Brass, Trousers = new Color(0.12f, 0.12f, 0.16f), Hat = HatStyle.FlatCap, HatColor = UsherColor, Skin = Skins[a.Id % 4], Gloves = Colors.White });
        bool patron = a.Name == "patron";
        int n = a.Id * 7;
        var coat = patron ? new Color(0.46f, 0.22f, 0.56f) : Coats[n % Coats.Length];
        return (coat, new Outfit
        {
            CoatColor = coat, CoatTrim = patron ? Brass : coat.Darkened(0.4f), Coat = n % 3 == 0 ? CoatStyle.LongCoat : CoatStyle.Jacket, Skin = Skins[n / 3 % 4], HairColor = Hairs[n / 5 % Hairs.Length],
            Hair = (HairStyle)(1 + n / 2 % 3), FaceHair = n % 3 == 1 ? (FaceHair)(1 + n % 2) : FaceHair.None, Size = 0.96f + n % 5 * 0.02f, Girth = 0.95f + n % 4 * 0.05f,
        });
    }

    /// <summary>What one sees in a mirror for a moment: something pale and too tall.</summary>
    public static Node3D Shade()
    {
        var b = new ModelBuilder();
        var pale = b.Paint(new Color(0.78f, 0.96f, 1f), 0.3f, 1.6f);
        b.Add(SoftMesh.Loft(pale, [new(0.05f, 0.34f, 0.26f), new(0.6f, 0.22f, 0.17f), new(1.35f, 0.25f, 0.16f), new(1.60f, 0.09f, 0.08f)], 12));
        b.Add(SoftMesh.Ball(pale, 0.13f, 0.18f, 0.13f), new(0, 1.80f, 0));
        foreach (float side in new[] { -1f, 1f }) b.Rod(pale, new(side * 0.22f, 1.40f, 0), new(side * 0.34f, 0.55f, 0.10f), 0.035f, 6);
        return b.Build("Shade");
    }
}
