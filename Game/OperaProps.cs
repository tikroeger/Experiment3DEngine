using System;
using Godot;
using static PropKit;

/// <summary>What a <see cref="OperaProps.Scenery"/> shows.</summary>
public enum SceneryKind { Tree, Moon, Castle, Waves }

/// <summary>
/// Things in an opera house: the hall, the orchestra and the stage. Every model has its origin on
/// the ground in the middle of its footprint unless noted, and faces +Z. Sizes are in metres. Parts
/// that can move are child nodes with the name given.
/// </summary>
public static class OperaProps
{
    private static readonly Color Gold = new(0.92f, 0.68f, 0.24f), Brass = new(0.82f, 0.60f, 0.24f), Dark = new(0.10f, 0.10f, 0.12f);
    private static readonly Color Velvet = new(0.62f, 0.06f, 0.12f), Wood = new(0.44f, 0.22f, 0.12f), Cream = new(0.95f, 0.90f, 0.78f);
    private static readonly Color Varnish = new(0.66f, 0.30f, 0.12f), Iron = new(0.22f, 0.22f, 0.26f), Board = new(0.72f, 0.56f, 0.38f);
    private static readonly Color CandleLight = new(1f, 0.80f, 0.45f);

    /// <summary>Adds the models that move with an entity's state: "curtain" and "piano" by "open".</summary>
    public static void Register(EntityModels models)
    {
        static float Open(Sim.Entity e) => e.IsOpen ? 1 : 0;
        models.Register("curtain", new(shape => Curtain(shape.Size.X, shape.Size.Y, shape.Tint))
        {
            Motions = new Motion[] { new("Left", Open, 2.5f, (half, t, _) => DrawCurtain(half, t)), new("Right", Open, 2.5f, (half, t, _) => DrawCurtain(half, t)) },
        });
        models.Register("piano", new(shape => GrandPiano(shape.Tint))
        {
            Motions = new Motion[] { new("Lid", Open, 1.2f, (lid, t, _) => OpenPiano(lid, t)) },
        });
    }

    /// <summary>Folding seats side by side along X, half a metre each, for one row of cells.</summary>
    public static Node3D SeatRow(int seats = 4, Color? cloth = null, Color? wood = null)
    {
        var b = new ModelBuilder();
        var red = b.Paint(cloth ?? Velvet, 0.95f);
        var brown = b.Paint(wood ?? Wood, 0.5f);
        var gold = b.Paint(Gold, 0.4f);
        const float w = 0.5f;
        for (int i = 0; i < seats; i++)
        {
            float x = (i + 0.5f - seats / 2f) * w;
            b.Add(ModelKit.Box(red, new(0.42f, 0.13f, 0.42f), 0.05f), new(x, 0.44f, 0.04f));
            b.Add(ModelKit.Box(brown, new(0.44f, 0.60f, 0.07f), 0.04f), new(x, 0.76f, -0.25f), new(-10, 0, 0));
            b.Add(ModelKit.Box(red, new(0.38f, 0.50f, 0.08f), 0.04f), new(x, 0.74f, -0.205f), new(-10, 0, 0));
            b.Add(SoftMesh.Ball(gold, 0.03f, 0.03f, 0.02f, 8), new(x, 1.055f, -0.29f));
        }
        for (int i = 0; i <= seats; i++)
        {
            float x = (i - seats / 2f) * w;
            b.Add(ModelKit.Box(brown, new(0.05f, 0.60f, 0.40f), 0.02f), new(x, 0.30f, -0.04f));
            b.Add(ModelKit.Box(brown, new(0.08f, 0.05f, 0.46f), 0.025f), new(x, 0.62f, 0));
        }
        return b.Build("SeatRow");
    }

    /// <summary>A chandelier with two rings of candle lamps. The origin is at the ceiling; it hangs down 2.6 and is 2 across.</summary>
    /// <param name="on">Whether its lamps are lit. Its light on other things belongs to the level.</param>
    public static Node3D Chandelier(bool on = true, Color? metal = null)
    {
        var b = new ModelBuilder();
        var gold = b.Paint(metal ?? Gold, 0.3f);
        var glass = b.Paint(new Color(0.80f, 0.92f, 1f, 0.55f), 0.05f);
        var flame = b.Paint(on ? CandleLight : new Color(0.55f, 0.50f, 0.42f), 0.4f, on ? 1.8f : 0);
        var cream = b.Paint(Cream);
        b.Add(ModelKit.Disc(gold, 0.16f, 0.06f, 0.02f), new(0, -0.03f, 0));
        b.Rod(gold, new(0, 0, 0), new(0, -1.1f, 0), 0.02f);
        b.Add(SoftMesh.Loft(gold, new Ring[]
        {
            new(-2.35f, 0.02f, 0.02f), new(-2.25f, 0.12f, 0.12f), new(-2.10f, 0.06f, 0.06f), new(-1.85f, 0.15f, 0.15f), new(-1.60f, 0.05f, 0.05f),
            new(-1.30f, 0.10f, 0.10f), new(-1.10f, 0.02f, 0.02f),
        }, 16));
        b.Add(SoftMesh.Ball(glass, 0.09f, 0.12f, 0.09f), new(0, -2.46f, 0));
        foreach (var (count, radius, y) in new[] { (10, 0.92f, -2.0f), (6, 0.52f, -1.45f) })
        {
            b.Add(ModelKit.Ring(gold, radius * 0.72f, 0.03f), new(0, y + 0.02f, 0));
            var before = Vector3.Zero;
            for (int i = 0; i <= count; i++)
            {
                float a = Mathf.Tau * i / count;
                var way = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                var cup = way * radius + Vector3.Up * (y + 0.06f);
                if (i > 0) // strings of glass beads from lamp to lamp
                    for (int k = 1; k < 5; k++)
                        b.Add(SoftMesh.Ball(glass, 0.022f, 0.028f, 0.022f, 6), before.Lerp(cup, k / 5f) + Vector3.Down * (0.05f + 0.14f * Mathf.Sin(k / 5f * Mathf.Pi)));
                before = cup;
                if (i == count) break;
                Curve(b, gold, 0.018f, way * 0.10f + Vector3.Up * (y + 0.12f), way * radius * 0.5f + Vector3.Up * (y - 0.10f), cup + Vector3.Down * 0.03f);
                b.Add(ModelKit.Disc(gold, 0.06f, 0.025f, 0.01f, 12), cup);
                b.Add(ModelKit.Disc(cream, 0.022f, 0.12f, 0.005f, 8), cup + Vector3.Up * 0.07f);
                b.Add(SoftMesh.Ball(flame, 0.028f, 0.05f, 0.028f, 8), cup + Vector3.Up * 0.17f);
                b.Add(SoftMesh.Ball(glass, 0.028f, 0.05f, 0.028f, 6), cup + Vector3.Down * 0.09f);
            }
        }
        return b.Build("Chandelier");
    }

    /// <summary>A stage curtain along X with a golden hem and a draped top. Its halves are the parts "Left" (-X) and "Right", see <see cref="DrawCurtain"/>.</summary>
    public static Node3D Curtain(float width = 8f, float height = 4.5f, Color? cloth = null)
    {
        var b = new ModelBuilder();
        var red = b.Paint((cloth ?? Velvet).Darkened(0.12f), 0.95f);
        var gold = b.Paint(Gold, 0.5f);
        b.Rod(gold, new(-width / 2 - 0.1f, height, 0), new(width / 2 + 0.1f, height, 0), 0.05f);
        foreach (float x in new[] { -1f, 1f }) b.Add(SoftMesh.Ball(gold, 0.10f, 0.10f, 0.10f), new(x * (width / 2 + 0.15f), height, 0));
        int swags = Mathf.Max(Mathf.RoundToInt(width / 1.6f), 1);
        float w = width / swags;
        for (int i = 0; i < swags; i++)
        {
            float x = (i + 0.5f) * w - width / 2;
            for (int k = 0; k < 4; k++) // each drape is a few sagging folds, one below the other
            {
                float drop = 0.16f + k * 0.17f;
                Curve(b, red, 0.10f, new(x - w / 2, height - 0.05f, 0.14f), new(x - w / 4, height - 0.05f - drop * 0.72f, 0.18f), new(x, height - 0.05f - drop, 0.20f), new(x + w / 4, height - 0.05f - drop * 0.72f, 0.18f), new(x + w / 2, height - 0.05f, 0.14f));
            }
            Curve(b, gold, 0.03f, new(x - w / 2, height - 0.05f, 0.18f), new(x - w / 4, height - 0.63f, 0.22f), new(x, height - 0.84f, 0.24f), new(x + w / 4, height - 0.63f, 0.22f), new(x + w / 2, height - 0.05f, 0.18f));
        }
        for (int i = 0; i <= swags; i++)
        {
            float x = i * w - width / 2;
            b.Rod(gold, new(x, height, 0.24f), new(x, height - 0.65f, 0.24f), 0.018f, 6);
            b.Add(SoftMesh.Loft(gold, new Ring[] { new(0, 0.07f, 0.07f), new(0.16f, 0.05f, 0.05f), new(0.20f, 0.02f, 0.02f) }, 10), new(x, height - 0.85f, 0.24f));
        }
        var root = Root("Curtain", b.Build("Top"));
        foreach (int side in new[] { -1, 1 })
        {
            var half = new ModelBuilder();
            var folds = half.Paint(cloth ?? Velvet, 0.95f);
            var hollows = half.Paint((cloth ?? Velvet).Darkened(0.35f), 0.95f);
            var hem = half.Paint(Gold, 0.6f);
            int count = Mathf.Max(Mathf.RoundToInt(width / 2 / 0.20f), 2);
            float step = width / 2 / count;
            for (int i = 0; i < count; i++)
            {
                float x = -side * (i + 0.5f) * step, z = i % 2 == 0 ? 0.06f : -0.06f;
                half.Add(ModelKit.Disc(i % 2 == 0 ? folds : hollows, step * 0.62f, height - 0.22f, 0.02f, 10), new(x, height / 2 + 0.09f, z));
                half.Add(ModelKit.Disc(hem, step * 0.64f, 0.16f, 0.02f, 10), new(x, 0.10f, z));
            }
            var node = half.Build(side < 0 ? "Left" : "Right");
            node.Position = new Vector3(side * width / 2, 0, 0); // on its outer edge, where it is gathered
            root.AddChild(node);
        }
        return root;
    }

    /// <summary>Gathers half a curtain at its outer edge: 0 closed, 1 open.</summary>
    public static void DrawCurtain(Node3D half, float open) => half.Scale = new Vector3(Mathf.Lerp(1, 0.16f, open), 1, Mathf.Lerp(1, 1.4f, open));

    /// <summary>A concert grand for two cells by two, the keys towards +Z. Its lid is the part "Lid", see <see cref="OpenPiano"/>.</summary>
    public static Node3D GrandPiano(Color? color = null)
    {
        var b = new ModelBuilder();
        var black = b.Paint(color ?? Dark, 0.15f);
        var gold = b.Paint(Gold, 0.35f);
        var white = b.Paint(new Color(0.96f, 0.95f, 0.90f), 0.3f);
        const float y = 0.86f;
        void Body(ModelBuilder to, Material paint, float at, float thick, float grow, Vector3 shift) // a long bass side at -X, short at +X
        {
            to.Add(ModelKit.Box(paint, new(1.50f + grow, thick, 0.75f + grow), 0.04f, 0.015f), new Vector3(0, at, 0.17f) + shift);
            to.Add(ModelKit.Box(paint, new(0.92f + grow, thick, 0.95f + grow), 0.04f, 0.015f), new Vector3(-0.29f, at, -0.42f) + shift);
            to.Add(ModelKit.Disc(paint, 0.46f + grow / 2, thick, 0.015f, 28), new Vector3(-0.29f, at, -0.52f) + shift);
            to.Add(ModelKit.Disc(paint, 0.52f + grow / 2, thick, 0.015f, 28), new Vector3(0.20f, at, -0.10f) + shift);
        }
        Body(b, black, y, 0.28f, 0, Vector3.Zero);
        Body(b, b.Paint(new Color(0.70f, 0.48f, 0.20f), 0.5f), y + 0.135f, 0.02f, -0.08f, Vector3.Zero);
        for (int i = 0; i < 16; i++) b.Rod(gold, new(-0.66f + i * 0.078f, y + 0.15f, 0.40f), new(-0.60f + i * 0.045f, y + 0.15f, -0.62f + Mathf.Max(i - 7, 0) * 0.085f), 0.004f, 4);
        b.Add(ModelKit.Box(black, new(1.50f, 0.14f, 0.30f), 0.03f), new(0, y - 0.07f, 0.68f));
        foreach (float x in new[] { -0.70f, 0.70f }) b.Add(ModelKit.Box(black, new(0.10f, 0.20f, 0.30f), 0.03f), new(x, y + 0.02f, 0.68f));
        for (int i = 0; i < 28; i++)
        {
            float x = -0.63f + (i + 0.5f) * 1.26f / 28;
            b.Add(ModelKit.Box(white, new(0.041f, 0.025f, 0.17f), 0.003f), new(x, y + 0.012f, 0.72f));
            if (i % 7 is not (2 or 6)) b.Add(ModelKit.Box(b.Paint(Dark, 0.2f), new(0.024f, 0.03f, 0.10f), 0.003f), new(x + 0.0225f, y + 0.03f, 0.69f));
        }
        b.Add(ModelKit.Box(black, new(0.72f, 0.26f, 0.02f), 0.01f), new(0, y + 0.29f, 0.44f), new(-15, 0, 0));
        b.Add(ModelKit.Box(b.Paint(Cream, 0.9f), new(0.40f, 0.22f, 0.01f), 0.002f), new(0, y + 0.30f, 0.46f), new(-15, 0, 0));
        foreach (var foot in new Vector3[] { new(-0.62f, 0, 0.45f), new(0.62f, 0, 0.45f), new(-0.29f, 0, -0.75f) })
        {
            b.Add(SoftMesh.Loft(black, new Ring[] { new(0.08f, 0.035f, 0.035f), new(0.20f, 0.05f, 0.05f), new(0.60f, 0.085f, 0.085f), new(0.74f, 0.09f, 0.09f) }, 10), foot);
            b.Add(SoftMesh.Ball(gold, 0.045f, 0.045f, 0.045f, 8), foot + new Vector3(0, 0.045f, 0));
        }
        foreach (float x in new[] { -0.06f, 0.06f }) b.Rod(black, new(x, 0.12f, 0.45f), new(x, 0.74f, 0.45f), 0.014f, 6);
        b.Add(ModelKit.Box(black, new(0.22f, 0.06f, 0.10f), 0.02f), new(0, 0.12f, 0.46f));
        for (int i = -1; i <= 1; i++) b.Add(ModelKit.Box(gold, new(0.03f, 0.015f, 0.12f), 0.006f), new(i * 0.06f, 0.09f, 0.55f));
        var root = Root("GrandPiano", b.Build("Body"));

        var lid = new ModelBuilder();
        Body(lid, lid.Paint(color ?? Dark, 0.15f), 0.015f, 0.03f, 0.03f, new(0.765f, 0, 0));
        var cover = lid.Build("Lid");
        cover.Position = new Vector3(-0.765f, y + 0.15f, 0); // on its hinges along the bass side
        root.AddChild(cover);
        OpenPiano(cover, 1);
        return root;
    }

    /// <summary>Raises the lid of a piano: 0 shut, 1 open.</summary>
    public static void OpenPiano(Node3D lid, float open) => lid.Rotation = new Vector3(0, 0, 0.62f * open);

    /// <summary>A round stool, 0.5 high.</summary>
    public static Node3D Stool(Color? cushion = null)
    {
        var b = new ModelBuilder();
        var black = b.Paint(Dark, 0.3f);
        b.Add(ModelKit.Disc(b.Paint(cushion ?? Velvet, 0.95f), 0.20f, 0.10f, 0.04f), new(0, 0.47f, 0));
        b.Add(ModelKit.Disc(black, 0.19f, 0.04f, 0.01f), new(0, 0.41f, 0));
        b.Rod(black, new(0, 0.14f, 0), new(0, 0.42f, 0), 0.03f);
        for (int i = 0; i < 3; i++)
        {
            var way = Vector3.Back.Rotated(Vector3.Up, i * Mathf.Tau / 3);
            b.Rod(black, Vector3.Up * 0.20f, way * 0.20f + Vector3.Up * 0.015f, 0.022f, 6);
        }
        return b.Build("Stool");
    }

    /// <summary>A wall of organ pipes with a player's desk in front, 4 wide, 1.6 deep and 4.6 high. The player sits at +Z.</summary>
    public static Node3D Organ(Color? wood = null, Color? pipes = null)
    {
        var b = new ModelBuilder();
        var brown = b.Paint(wood ?? Wood, 0.5f);
        var light = b.Paint((wood ?? Wood).Lightened(0.12f), 0.5f);
        var gold = b.Paint(Gold, 0.4f);
        var tin = b.Paint(pipes ?? new Color(0.78f, 0.80f, 0.84f), 0.25f);
        var mouth = b.Paint(Dark);
        const float back = -0.35f;
        b.Add(ModelKit.Box(brown, new(4.0f, 1.30f, 0.90f), 0.04f), new(0, 0.65f, back));
        b.Add(ModelKit.Box(gold, new(4.06f, 0.07f, 0.96f), 0.02f), new(0, 1.32f, back));
        for (int i = 0; i < 6; i++) if (i is not (2 or 3)) b.Add(ModelKit.Box(light, new(0.54f, 0.90f, 0.03f), 0.02f), new((i - 2.5f) * 0.65f, 0.65f, back + 0.455f));
        b.Add(ModelKit.Box(brown, new(3.9f, 2.4f, 0.10f), 0.02f), new(0, 2.5f, back - 0.38f));

        // Three towers of large pipes with two fields of small ones between them.
        for (int i = 0; i < 25; i++)
        {
            float x = (i - 12) * 0.152f;
            int fromTower = Math.Min(Math.Min(Math.Abs(i - 12), Math.Abs(i - 1)), Math.Abs(i - 23));
            bool tower = fromTower <= 1;
            float high = tower ? (Math.Abs(i - 12) <= 1 ? 2.85f : 2.35f) - fromTower * 0.18f : 1.25f + 0.10f * Math.Abs(((i < 12 ? i : 24 - i) - 6.5f));
            float r = tower ? 0.085f : 0.055f, z = back + (tower ? 0.24f : 0.10f);
            b.Add(SoftMesh.Loft(tin, new Ring[] { new(0, 0.02f, 0.02f), new(0.28f, r, r), new(0.32f, r, r), new(high, r, r) }, 12, smoothing: 1), new(x, 1.34f, z));
            b.Add(ModelKit.Disc(mouth, r * 0.8f, 0.01f, 0.002f, 12), new(x, 1.345f + high, z));
            b.Add(ModelKit.Box(mouth, new(r * 1.1f, 0.05f, 0.02f), 0.008f), new(x, 1.72f, z + r - 0.006f));
        }
        foreach (int tower in new[] { -11, 0, 11 })
        {
            float x = tower * 0.152f, top = tower == 0 ? 4.32f : 3.82f;
            b.Add(ModelKit.Box(brown, new(0.62f, 0.16f, 0.60f), 0.05f), new(x, top, back + 0.12f));
            b.Add(ModelKit.Box(gold, new(0.68f, 0.05f, 0.66f), 0.02f), new(x, top + 0.09f, back + 0.12f));
            b.Add(SoftMesh.Ball(gold, 0.09f, 0.13f, 0.09f), new(x, top + 0.20f, back + 0.12f));
            b.Add(ModelKit.Box(gold, new(0.60f, 0.07f, 0.03f), 0.01f), new(x, 2.35f, back + 0.335f));
        }
        foreach (int side in new[] { -1, 1 }) b.Add(ModelKit.Box(gold, new(1.0f, 0.06f, 0.03f), 0.01f), new(side * 0.84f, 2.10f, back + 0.165f));

        // The desk: three steps of keys, stops at both sides, pedals below.
        b.Add(ModelKit.Box(light, new(1.40f, 0.10f, 0.62f), 0.03f), new(0, 0.80f, 0.36f));
        foreach (int side in new[] { -1, 1 })
        {
            b.Add(ModelKit.Box(brown, new(0.08f, 0.80f, 0.56f), 0.02f), new(side * 0.66f, 0.40f, 0.36f));
            b.Add(ModelKit.Box(brown, new(0.22f, 0.42f, 0.36f), 0.03f), new(side * 0.58f, 1.03f, 0.24f));
            for (int k = 0; k < 9; k++) b.Add(ModelKit.Disc(b.Paint(Cream, 0.4f), 0.022f, 0.04f, 0.006f, 10), new(side * (0.52f + k % 3 * 0.06f), 0.92f + k / 3 * 0.10f, 0.43f), new(90, 0, 0));
        }
        for (int row = 0; row < 3; row++)
        {
            b.Add(ModelKit.Box(brown, new(0.92f, 0.06f, 0.18f), 0.01f), new(0, 0.88f + row * 0.09f, 0.46f - row * 0.12f));
            for (int i = 0; i < 22; i++) b.Add(ModelKit.Box(i % 7 is 1 or 4 ? mouth : b.Paint(Cream, 0.4f), new(0.036f, 0.02f, 0.13f), 0.003f), new((i - 10.5f) * 0.041f, 0.918f + row * 0.09f, 0.49f - row * 0.12f));
        }
        for (int i = 0; i < 12; i++) b.Add(ModelKit.Box(light, new(0.04f, 0.04f, 0.45f), 0.01f), new((i - 5.5f) * 0.08f, 0.05f, 0.42f));
        return b.Build("Organ");
    }

    /// <summary>A golden harp, 1.8 high, its strings in the plane of X.</summary>
    public static Node3D Harp(Color? color = null)
    {
        var b = new ModelBuilder();
        var gold = b.Paint(color ?? Gold, 0.35f);
        var wire = b.Paint(new Color(0.90f, 0.88f, 0.80f), 0.4f);
        b.Add(ModelKit.Box(gold, new(0.52f, 0.12f, 0.34f), 0.06f), new(0, 0.06f, 0));
        b.Add(SoftMesh.Loft(gold, new Ring[] { new(0.10f, 0.05f, 0.05f), new(0.20f, 0.035f, 0.035f), new(1.60f, 0.035f, 0.035f), new(1.70f, 0.07f, 0.07f), new(1.78f, 0.05f, 0.05f) }, 12), new(-0.36f, 0, 0));
        Curve(b, gold, 0.04f, new(-0.36f, 1.70f, 0), new(-0.12f, 1.60f, 0), new(0.10f, 1.38f, 0), new(0.36f, 1.46f, 0), new(0.46f, 1.32f, 0));
        var neck = new Vector3[] { new(-0.36f, 1.70f, 0), new(-0.12f, 1.60f, 0), new(0.10f, 1.38f, 0), new(0.36f, 1.46f, 0), new(0.46f, 1.32f, 0) };
        Vector3 low = new(-0.18f, 0.14f, 0), high = new(0.46f, 1.30f, 0);
        var along = high - low;
        b.Place(SoftMesh.Loft(b.Paint(Varnish, 0.4f), new Ring[] { new(0, 0.10f, 0.16f), new(0.3f, 0.09f, 0.14f), new(along.Length(), 0.05f, 0.06f) }, 12), new Transform3D(new Basis(new Quaternion(Vector3.Up, along.Normalized())), low));
        b.Rod(gold, new(-0.36f, 0.10f, 0), new(-0.12f, 0.16f, 0), 0.05f);
        for (int i = 1; i < 16; i++)
        {
            float t = i / 16f;
            b.Rod(i % 7 == 0 ? b.Paint(Velvet) : wire, low.Lerp(high, t * 0.95f) + new Vector3(-0.05f, 0.03f, 0), Along(neck, 0.35f + t * 3.4f), 0.004f, 4);
        }
        return b.Build("Harp");
    }

    /// <summary>A cello leaning on a small stand, 1.3 high.</summary>
    public static Node3D Cello(Color? color = null)
    {
        var b = new ModelBuilder();
        Strings(b, color ?? Varnish, new Transform3D(Basis.FromEuler(new(-0.16f, 0, 0)), new(0, 0.10f, 0.06f)), 1f);
        var iron = b.Paint(Iron, 0.4f);
        foreach (float x in new[] { -0.22f, 0.22f }) b.Rod(iron, new(0, 0.50f, -0.16f), new(x, 0.01f, -0.26f), 0.015f, 6);
        b.Rod(iron, new(0, 0.50f, -0.16f), new(0, 0.01f, 0.20f), 0.015f, 6);
        return b.Build("Cello");
    }

    /// <summary>A violin with its bow, lying on its back, 0.62 long along Z. Something to carry.</summary>
    public static Node3D Violin(Color? color = null)
    {
        var b = new ModelBuilder();
        Strings(b, color ?? Varnish, new Transform3D(Basis.FromEuler(new(-Mathf.Pi / 2, 0, 0)), new(0, 0.035f, 0.30f)), 0.48f);
        b.Rod(b.Paint(Wood, 0.5f), new(0.17f, 0.02f, 0.30f), new(0.22f, 0.02f, -0.32f), 0.007f, 6);
        b.Rod(b.Paint(Cream), new(0.155f, 0.02f, 0.27f), new(0.205f, 0.02f, -0.31f), 0.004f, 4);
        return b.Build("Violin");
    }

    /// <summary>An instrument of the violin family standing upright, 1.22 high at full size, its front towards +Z.</summary>
    private static void Strings(ModelBuilder b, Color color, Transform3D place, float size)
    {
        var body = b.Paint(color, 0.3f);
        var dark = b.Paint(Dark, 0.4f);
        place *= new Transform3D(Basis.FromScale(Vector3.One * size), Vector3.Zero);
        void Part(Mesh mesh, Vector3 at = default, Vector3 degrees = default) => b.Place(mesh, place * new Transform3D(Basis.FromEuler(degrees * (Mathf.Pi / 180)), at));
        Part(SoftMesh.Loft(body, new Ring[]
        {
            new(0, 0.08f, 0.06f), new(0.06f, 0.20f, 0.08f), new(0.18f, 0.22f, 0.085f), new(0.32f, 0.135f, 0.08f), new(0.40f, 0.135f, 0.08f),
            new(0.52f, 0.175f, 0.08f), new(0.62f, 0.13f, 0.07f), new(0.66f, 0.03f, 0.05f),
        }, 20, 2.6f));
        Part(ModelKit.Box(dark, new(0.045f, 0.60f, 0.025f), 0.01f), new(0, 0.80f, 0.085f));
        Part(ModelKit.Box(body, new(0.05f, 0.48f, 0.05f), 0.02f), new(0, 0.86f, 0.05f));
        Part(ModelKit.Disc(body, 0.04f, 0.06f, 0.015f, 14), new(0, 1.16f, 0.04f), new(0, 0, 90));
        Part(ModelKit.Box(dark, new(0.05f, 0.20f, 0.02f), 0.01f, taper: 1.4f), new(0, 0.13f, 0.10f));
        Part(ModelKit.Box(b.Paint(Board), new(0.10f, 0.07f, 0.015f), 0.004f), new(0, 0.29f, 0.10f));
        foreach (float x in new[] { -1f, 1f })
        {
            Part(ModelKit.Box(dark, new(0.012f, 0.12f, 0.012f), 0.005f), new(x * 0.085f, 0.33f, 0.074f), new(0, 0, x * -8));
            foreach (float y in new[] { 1.06f, 1.11f }) Part(ModelKit.Disc(dark, 0.012f, 0.06f, 0.004f, 6), new(x * 0.05f, y, 0.04f), new(0, 0, 90));
        }
        for (int i = 0; i < 4; i++)
        {
            float x = (i - 1.5f) * 0.012f;
            b.Rod(b.Paint(new Color(0.90f, 0.88f, 0.80f), 0.4f), place * new Vector3(x * 1.5f, 0.22f, 0.112f), place * new Vector3(x, 1.08f, 0.10f), 0.003f * size, 4);
        }
    }

    /// <summary>A copper kettledrum on legs with two sticks, 0.95 high, for one cell.</summary>
    public static Node3D Kettledrum(Color? copper = null)
    {
        var b = new ModelBuilder();
        var bowl = b.Paint(copper ?? new Color(0.80f, 0.42f, 0.22f), 0.25f);
        var iron = b.Paint(Iron, 0.4f);
        b.Add(SoftMesh.Loft(bowl, new Ring[] { new(0.34f, 0.05f, 0.05f), new(0.38f, 0.20f, 0.20f), new(0.55f, 0.36f, 0.36f), new(0.80f, 0.40f, 0.40f), new(0.84f, 0.40f, 0.40f) }, 24));
        b.Add(ModelKit.Disc(b.Paint(Cream, 0.8f), 0.39f, 0.03f, 0.01f, 28), new(0, 0.86f, 0));
        b.Add(ModelKit.Ring(iron, 0.40f, 0.035f), new(0, 0.86f, 0));
        for (int i = 0; i < 6; i++)
        {
            var way = Vector3.Back.Rotated(Vector3.Up, i * Mathf.Tau / 6);
            b.Rod(iron, way * 0.42f + Vector3.Up * 0.88f, way * 0.40f + Vector3.Up * 0.64f, 0.012f, 6);
            b.Rod(iron, way * 0.40f + Vector3.Up * 0.89f - way.Cross(Vector3.Up) * 0.04f, way * 0.40f + Vector3.Up * 0.89f + way.Cross(Vector3.Up) * 0.04f, 0.012f, 6);
        }
        for (int i = 0; i < 4; i++)
        {
            var way = new Vector3(1, 0, 1).Normalized().Rotated(Vector3.Up, i * Mathf.Pi / 2);
            b.Rod(iron, way * 0.36f + Vector3.Up * 0.62f, way * 0.38f + Vector3.Up * 0.02f, 0.02f, 6);
        }
        foreach (float x in new[] { -0.10f, 0.12f })
        {
            b.Rod(b.Paint(Board), new(x, 0.895f, 0.16f), new(x * 0.4f, 0.895f, -0.18f), 0.010f, 6);
            b.Add(SoftMesh.Ball(b.Paint(Cream, 0.9f), 0.035f, 0.03f, 0.035f, 8), new(x * 0.4f, 0.90f, -0.20f));
        }
        return b.Build("Kettledrum");
    }

    /// <summary>A stand with sheet music, read from +Z, 1.25 high.</summary>
    public static Node3D MusicStand(bool lamp = true)
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Dark, 0.4f);
        b.Rod(iron, new(0, 0.25f, 0), new(0, 1.05f, 0), 0.018f, 8);
        for (int i = 0; i < 3; i++) b.Rod(iron, new(0, 0.32f, 0), Vector3.Back.Rotated(Vector3.Up, i * Mathf.Tau / 3 + Mathf.Pi / 3) * 0.28f + Vector3.Up * 0.012f, 0.012f, 6);
        var desk = new Transform3D(Basis.FromEuler(new(-0.45f, 0, 0)), new(0, 1.08f, 0));
        b.Place(ModelKit.Box(iron, new(0.52f, 0.34f, 0.02f), 0.01f), desk);
        b.Place(ModelKit.Box(iron, new(0.52f, 0.02f, 0.06f), 0.008f), desk * new Transform3D(Basis.Identity, new(0, -0.16f, 0.03f)));
        foreach (float x in new[] { -0.112f, 0.112f })
        {
            b.Place(ModelKit.Box(b.Paint(Cream, 0.9f), new(0.215f, 0.29f, 0.01f), 0.002f), desk * new Transform3D(Basis.Identity, new(x, 0, 0.016f)));
            for (int i = 0; i < 4; i++) b.Place(ModelKit.Box(iron, new(0.17f, 0.012f, 0.004f), 0.001f), desk * new Transform3D(Basis.Identity, new(x, 0.10f - i * 0.065f, 0.022f)));
        }
        if (lamp)
        {
            b.Place(ModelKit.Disc(b.Paint(Brass, 0.4f), 0.035f, 0.26f, 0.01f, 12), desk * new Transform3D(Basis.FromEuler(new(0, 0, Mathf.Pi / 2)), new(0, 0.20f, 0.07f)));
            b.Place(ModelKit.Box(b.Paint(CandleLight, 0.4f, 1.6f), new(0.22f, 0.02f, 0.03f), 0.008f), desk * new Transform3D(Basis.Identity, new(0, 0.168f, 0.07f)));
        }
        return b.Build("MusicStand");
    }

    /// <summary>A platform for the conductor with a brass rail at its back, for one cell. The orchestra is at +Z.</summary>
    public static Node3D Podium(Color? carpet = null)
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Box(b.Paint(Wood, 0.5f), new(0.98f, 0.24f, 0.98f), 0.04f), new(0, 0.12f, 0));
        b.Add(ModelKit.Box(b.Paint(carpet ?? Velvet, 0.95f), new(0.88f, 0.03f, 0.88f), 0.03f), new(0, 0.245f, 0));
        b.Add(ModelKit.Box(b.Paint(Gold, 0.4f), new(1.0f, 0.03f, 1.0f), 0.04f), new(0, 0.20f, 0));
        var brass = b.Paint(Brass, 0.3f);
        foreach (float x in new[] { -0.42f, 0.42f }) Curve(b, brass, 0.022f, new(x, 0.24f, -0.42f), new(x, 0.70f, -0.42f), new(x, 1.12f, -0.42f));
        foreach (float y in new[] { 0.70f, 1.12f }) b.Rod(brass, new(-0.42f, y, -0.42f), new(0.42f, y, -0.42f), 0.022f, 8);
        return b.Build("Podium");
    }

    /// <summary>A theatre lamp on a tripod, 2.1 high. The lamp is the part "Head": turn it about Y to follow somebody, about X to aim up or down.</summary>
    public static Node3D StageLamp(bool on = true, Color? light = null)
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Iron, 0.4f);
        b.Rod(iron, new(0, 0.45f, 0), new(0, 1.62f, 0), 0.028f);
        for (int i = 0; i < 3; i++) b.Rod(iron, new(0, 0.85f, 0), Vector3.Back.Rotated(Vector3.Up, i * Mathf.Tau / 3) * 0.44f + Vector3.Up * 0.02f, 0.02f, 6);
        var root = Root("StageLamp", b.Build("Stand"));
        var h = new ModelBuilder();
        var black = h.Paint(Dark, 0.4f);
        var lens = h.Paint(light ?? new Color(1f, 0.90f, 0.62f), 0.2f, on ? 2.2f : 0);
        foreach (float x in new[] { -1f, 1f }) h.Rod(h.Paint(Iron, 0.4f), new(0, 0, 0), new(x * 0.22f, 0.24f, 0), 0.018f, 6);
        h.Add(ModelKit.Disc(black, 0.18f, 0.40f, 0.05f), new(0, 0.26f, 0), new(90, 0, 0));
        for (int i = 0; i < 3; i++) h.Add(ModelKit.Ring(black, 0.185f, 0.03f), new(0, 0.26f, -0.12f + i * 0.07f), new(90, 0, 0));
        h.Add(ModelKit.Disc(lens, 0.15f, 0.03f, 0.01f), new(0, 0.26f, 0.20f), new(90, 0, 0));
        foreach (float side in new[] { -1f, 1f }) // flaps that shape the light
        {
            h.Add(ModelKit.Box(black, new(0.30f, 0.015f, 0.20f), 0.005f), new(0, 0.26f + side * 0.21f, 0.28f), new(side * -25, 0, 0));
            h.Add(ModelKit.Box(black, new(0.015f, 0.30f, 0.20f), 0.005f), new(side * 0.21f, 0.26f, 0.28f), new(0, side * 25, 0));
        }
        var head = h.Build("Head");
        head.Position = new Vector3(0, 1.62f, 0);
        head.RotationDegrees = new Vector3(12, 0, 0);
        root.AddChild(head);
        return root;
    }

    /// <summary>The one bare lamp left burning on an empty stage at night, 1.7 high.</summary>
    public static Node3D GhostLight(bool on = true, Color? light = null)
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Iron, 0.4f);
        b.Add(ModelKit.Disc(iron, 0.22f, 0.05f, 0.02f), new(0, 0.025f, 0));
        b.Rod(iron, new(0, 0, 0), new(0, 1.40f, 0), 0.022f);
        b.Add(ModelKit.Disc(b.Paint(Brass, 0.4f), 0.045f, 0.08f, 0.01f, 12), new(0, 1.42f, 0));
        b.Add(SoftMesh.Ball(b.Paint(light ?? new Color(0.80f, 0.95f, 1f), 0.3f, on ? 2.5f : 0), 0.07f, 0.09f, 0.07f), new(0, 1.54f, 0));
        for (int i = 0; i < 6; i++)
        {
            var way = Vector3.Back.Rotated(Vector3.Up, i * Mathf.Tau / 6);
            Curve(b, iron, 0.007f, way * 0.05f + Vector3.Up * 1.42f, way * 0.12f + Vector3.Up * 1.54f, Vector3.Up * 1.70f);
        }
        b.Add(ModelKit.Ring(iron, 0.12f, 0.014f), new(0, 1.54f, 0));
        return b.Build("GhostLight");
    }

    /// <summary>A painted board held up by a strut behind it, as scenery. Up to 2 wide, 0.8 deep and 3 high.</summary>
    public static Node3D Scenery(SceneryKind kind)
    {
        var b = new ModelBuilder();
        var board = b.Paint(Board, 0.9f);
        Material Colour(float r, float g, float bl) => b.Paint(new Color(r, g, bl), 0.9f);
        void Round(Material paint, float x, float y, float r, float z = 0) => b.Add(ModelKit.Disc(paint, r, 0.05f, 0.005f, 28), new(x, y, z), new(90, 0, 0));
        void Flat(Material paint, float x, float y, float w, float h, float z = 0, float turn = 0) => b.Add(ModelKit.Box(paint, new(w, h, 0.05f), 0.01f), new(x, y, z), new(0, 0, turn));
        float strut = 1.5f;
        switch (kind)
        {
            case SceneryKind.Tree:
                Flat(Colour(0.42f, 0.26f, 0.15f), 0, 0.75f, 0.26f, 1.5f);
                foreach (var (x, y, r) in new[] { (-0.45f, 1.65f, 0.48f), (0.45f, 1.70f, 0.50f), (0f, 2.30f, 0.58f) }) Round(Colour(0.16f, 0.42f, 0.24f), x, y, r);
                foreach (var (x, y, r) in new[] { (-0.42f, 1.72f, 0.34f), (0.48f, 1.78f, 0.35f), (0.02f, 2.38f, 0.42f) }) Round(Colour(0.28f, 0.58f, 0.30f), x, y, r, 0.03f);
                foreach (var (x, y) in new[] { (-0.55f, 1.62f), (-0.30f, 1.88f), (0.55f, 1.65f), (0.35f, 1.95f), (0.10f, 2.55f), (-0.15f, 2.25f) }) Round(Colour(0.86f, 0.18f, 0.14f), x, y, 0.07f, 0.06f);
                break;
            case SceneryKind.Moon:
                strut = 1.9f;
                Flat(board, 0, 0.8f, 0.08f, 1.6f, -0.03f);
                Round(Colour(0.98f, 0.88f, 0.52f), 0, 2.1f, 0.75f);
                foreach (var (x, y, r) in new[] { (-0.28f, 2.40f, 0.14f), (0.30f, 2.52f, 0.10f), (0.42f, 1.80f, 0.13f) }) Round(Colour(0.88f, 0.74f, 0.38f), x, y, r, 0.03f);
                foreach (float x in new[] { -0.20f, 0.20f }) Round(b.Paint(Dark), x, 2.15f, 0.05f, 0.03f);
                Curve(b, b.Paint(Dark), 0.02f, new(-0.24f, 1.92f, 0.04f), new(0, 1.80f, 0.04f), new(0.24f, 1.92f, 0.04f));
                foreach (var (x, y, r) in new[] { (-0.75f, 1.45f, 0.24f), (-0.42f, 1.38f, 0.30f), (-0.05f, 1.42f, 0.24f) }) Round(Colour(0.86f, 0.90f, 0.96f), x, y, r, 0.06f);
                break;
            case SceneryKind.Castle:
                strut = 1.8f;
                var stone = Colour(0.62f, 0.60f, 0.66f);
                Flat(stone, 0, 0.95f, 1.5f, 1.9f);
                for (int i = 0; i < 4; i++) Flat(stone, -0.60f + i * 0.40f, 1.98f, 0.22f, 0.24f);
                foreach (float x in new[] { -0.78f, 0.78f })
                {
                    Flat(Colour(0.52f, 0.50f, 0.58f), x, 1.10f, 0.44f, 2.2f, 0.03f);
                    b.Add(SoftMesh.Loft(Colour(0.70f, 0.20f, 0.18f), new Ring[] { new(2.2f, 0.30f, 0.03f), new(2.85f, 0.01f, 0.02f) }, 8, smoothing: 1), new(x, 0, 0.03f));
                    Flat(b.Paint(CandleLight, 0.6f, 0.6f), x, 1.60f, 0.12f, 0.26f, 0.06f);
                }
                Flat(Colour(0.30f, 0.18f, 0.12f), 0, 0.42f, 0.56f, 0.84f, 0.03f);
                Round(Colour(0.30f, 0.18f, 0.12f), 0, 0.84f, 0.28f, 0.03f);
                break;
            default:
                strut = 0.7f;
                for (int row = 0; row < 2; row++)
                {
                    var blue = row == 0 ? Colour(0.12f, 0.34f, 0.56f) : Colour(0.24f, 0.56f, 0.74f);
                    float z = row * 0.16f, y = 0.50f - row * 0.18f;
                    Flat(blue, 0, y / 2, 1.9f, y, z);
                    for (int i = 0; i < 4; i++)
                    {
                        float x = -0.71f + i * 0.475f + row * 0.06f;
                        Round(blue, x, y, 0.235f, z);
                        Curve(b, Colour(0.94f, 0.97f, 1f), 0.03f, new(x - 0.19f, y + 0.14f, z + 0.02f), new(x, y + 0.235f, z + 0.02f), new(x + 0.18f, y + 0.12f, z + 0.02f), new(x + 0.10f, y + 0.05f, z + 0.02f));
                    }
                }
                break;
        }
        b.Rod(board, new(0, strut, -0.03f), new(0, 0.03f, -0.62f), 0.025f, 6);
        b.Add(ModelKit.Box(board, new(0.10f, 0.05f, 0.64f), 0.01f), new(0, 0.025f, -0.32f));
        b.Add(SoftMesh.Loft(b.Paint(Iron, 0.9f), new Ring[] { new(0.05f, 0.14f, 0.10f), new(0.15f, 0.13f, 0.09f), new(0.20f, 0.04f, 0.03f) }, 10), new(0, 0, -0.50f)); // a sandbag
        return b.Build($"Scenery{kind}");
    }

    /// <summary>A golden throne with a high back, 1.9 high, for one cell.</summary>
    public static Node3D Throne(Color? cloth = null)
    {
        var b = new ModelBuilder();
        var gold = b.Paint(Gold, 0.35f);
        var red = b.Paint(cloth ?? Velvet, 0.95f);
        b.Add(ModelKit.Box(gold, new(0.76f, 0.12f, 0.70f), 0.03f), new(0, 0.40f, 0));
        b.Add(ModelKit.Box(red, new(0.62f, 0.12f, 0.60f), 0.05f), new(0, 0.50f, 0.03f));
        b.Add(ModelKit.Box(gold, new(0.76f, 1.10f, 0.10f), 0.04f), new(0, 1.0f, -0.32f));
        b.Add(ModelKit.Disc(gold, 0.38f, 0.10f, 0.03f, 28), new(0, 1.53f, -0.32f), new(90, 0, 0));
        b.Add(ModelKit.Box(red, new(0.56f, 0.86f, 0.06f), 0.04f), new(0, 1.02f, -0.28f));
        b.Add(ModelKit.Disc(red, 0.27f, 0.06f, 0.02f, 24), new(0, 1.48f, -0.28f), new(90, 0, 0));
        b.Add(SoftMesh.Ball(b.Paint(new Color(0.10f, 0.55f, 0.35f), 0.1f, 0.3f), 0.06f, 0.06f, 0.04f), new(0, 1.82f, -0.26f));
        foreach (float x in new[] { -0.34f, 0.34f })
        {
            foreach (float z in new[] { -0.28f, 0.28f }) b.Add(SoftMesh.Loft(gold, new Ring[] { new(0, 0.05f, 0.05f), new(0.06f, 0.06f, 0.06f), new(0.16f, 0.03f, 0.03f), new(0.36f, 0.05f, 0.05f) }, 10), new(x, 0, z));
            b.Rod(gold, new(x, 0.44f, 0.28f), new(x, 0.76f, 0.28f), 0.03f);
            b.Add(ModelKit.Box(gold, new(0.10f, 0.07f, 0.64f), 0.03f), new(x, 0.78f, 0));
            b.Add(SoftMesh.Ball(gold, 0.07f, 0.06f, 0.07f), new(x, 0.79f, 0.33f));
            b.Add(SoftMesh.Ball(gold, 0.06f, 0.09f, 0.06f), new(x, 1.62f, -0.32f));
        }
        return b.Build("Throne");
    }

    /// <summary>A marble column with golden foot and head, for one cell.</summary>
    public static Node3D Column(float height = 4f, Color? stone = null)
    {
        var b = new ModelBuilder();
        var marble = b.Paint(stone ?? new Color(0.86f, 0.80f, 0.74f), 0.4f);
        var gold = b.Paint(Gold, 0.4f);
        b.Add(ModelKit.Box(marble, new(0.80f, 0.20f, 0.80f), 0.03f), new(0, 0.10f, 0));
        b.Add(ModelKit.Disc(gold, 0.36f, 0.12f, 0.05f, 24), new(0, 0.26f, 0));
        b.Add(ModelKit.Disc(marble, 0.27f, height - 0.8f, 0.01f, 24), new(0, height / 2 - 0.05f, 0));
        for (int i = 0; i < 12; i++)
        {
            var way = Vector3.Back.Rotated(Vector3.Up, i * Mathf.Tau / 12);
            b.Rod(marble, way * 0.26f + Vector3.Up * 0.32f, way * 0.26f + Vector3.Up * (height - 0.5f), 0.032f, 6);
            Curve(b, gold, 0.026f, way * 0.27f + Vector3.Up * (height - 0.48f), way * 0.31f + Vector3.Up * (height - 0.28f), way * 0.40f + Vector3.Up * (height - 0.24f)); // leaves
        }
        b.Add(ModelKit.Disc(gold, 0.30f, 0.06f, 0.02f, 24), new(0, height - 0.50f, 0));
        b.Add(SoftMesh.Loft(gold, new Ring[] { new(height - 0.46f, 0.27f, 0.27f), new(height - 0.14f, 0.36f, 0.36f) }, 20));
        b.Add(ModelKit.Box(marble, new(0.84f, 0.14f, 0.84f), 0.03f), new(0, height - 0.07f, 0));
        return b.Build("Column");
    }

    /// <summary>A laughing and a weeping mask with ribbons, 1.2 wide and 0.8 high. The origin is at the middle of the lower edge, on the wall.</summary>
    public static Node3D Masks()
    {
        var b = new ModelBuilder();
        var gold = b.Paint(Gold, 0.35f);
        var pale = b.Paint(Cream, 0.5f);
        var dark = b.Paint(Dark);
        foreach (int side in new[] { -1, 1 })
        {
            var place = new Transform3D(new Basis(Vector3.Forward, side * 0.16f), new(side * 0.27f, side < 0 ? 0.50f : 0.38f, 0.06f + (side < 0 ? 0.05f : 0)));
            void Part(Mesh mesh, Vector3 at, Vector3 degrees = default) => b.Place(mesh, place * new Transform3D(Basis.FromEuler(degrees * (Mathf.Pi / 180)), at));
            Part(SoftMesh.Loft(side < 0 ? gold : pale, new Ring[] { new(-0.30f, 0.04f, 0.04f), new(-0.20f, 0.15f, 0.08f), new(0.02f, 0.22f, 0.10f), new(0.20f, 0.23f, 0.09f), new(0.28f, 0.15f, 0.05f) }, 20, 2.3f), Vector3.Zero);
            foreach (float x in new[] { -1f, 1f })
            {
                Part(SoftMesh.Ball(dark, 0.055f, 0.032f, 0.03f, 10), new(x * 0.095f, 0.07f, 0.09f), new(0, 0, x * side * -18));
                Part(ModelKit.Box(side < 0 ? pale : gold, new(0.11f, 0.02f, 0.03f), 0.008f), new(x * 0.10f, 0.145f, 0.09f), new(0, 0, x * side * -20));
            }
            Part(SoftMesh.Ball(side < 0 ? gold : pale, 0.03f, 0.055f, 0.04f, 8), new(0, 0, 0.105f));
            for (int i = -3; i <= 3; i++) // the mouth bends up or down
                Part(SoftMesh.Ball(dark, 0.028f, 0.032f, 0.03f, 8), new(i * 0.034f, -0.125f - side * (i * i - 4) * 0.008f * 1f, 0.078f - Math.Abs(i) * 0.006f));
        }
        foreach (int side in new[] { -1, 1 })
            Curve(b, b.Paint(Velvet, 0.9f), 0.03f, new(side * 0.30f, 0.62f, 0.04f), new(side * 0.52f, 0.52f, 0.05f), new(side * 0.46f, 0.30f, 0.05f), new(side * 0.58f, 0.06f, 0.05f));
        return b.Build("Masks");
    }

    /// <summary>A candelabra with five candles, 1.6 high, for the floor.</summary>
    public static Node3D Candelabra(bool on = true, Color? metal = null)
    {
        var b = new ModelBuilder();
        var gold = b.Paint(metal ?? Gold, 0.35f);
        b.Add(SoftMesh.Loft(gold, new Ring[]
        {
            new(0, 0.18f, 0.18f), new(0.05f, 0.16f, 0.16f), new(0.12f, 0.04f, 0.04f), new(0.50f, 0.025f, 0.025f), new(0.62f, 0.06f, 0.06f), new(0.72f, 0.025f, 0.025f), new(1.25f, 0.025f, 0.025f),
        }, 12));
        for (int i = 0; i < 5; i++)
        {
            var cup = i == 4 ? new Vector3(0, 1.32f, 0) : Vector3.Back.Rotated(Vector3.Up, i * Mathf.Pi / 2 + Mathf.Pi / 4) * 0.24f + Vector3.Up * 1.20f;
            if (i < 4) Curve(b, gold, 0.016f, new(0, 0.90f, 0), new Vector3(cup.X * 0.9f, 0.92f, cup.Z * 0.9f), cup);
            else b.Rod(gold, new(0, 1.2f, 0), cup, 0.02f);
            b.Add(ModelKit.Disc(gold, 0.05f, 0.03f, 0.01f, 12), cup);
            b.Add(ModelKit.Disc(b.Paint(Cream, 0.7f), 0.022f, 0.18f, 0.004f, 8), cup + Vector3.Up * 0.10f);
            if (on) b.Add(SoftMesh.Loft(b.Paint(new Color(1f, 0.72f, 0.28f), 0.4f, 2.2f), new Ring[] { new(0, 0.008f, 0.008f), new(0.025f, 0.02f, 0.02f), new(0.075f, 0.003f, 0.003f) }, 8), cup + Vector3.Up * 0.19f);
        }
        return b.Build("Candelabra");
    }
}
