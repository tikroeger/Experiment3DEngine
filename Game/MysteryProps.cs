using System;
using Godot;
using static PropKit;

/// <summary>
/// Things for old houses, libraries, cellars and tombs: a scholar's study, a cult's meeting place
/// and what lies buried below. Every model has its origin on the ground in the middle of its
/// footprint unless noted, and faces +Z. Sizes are in metres. Parts that can move are child nodes
/// with the name given.
/// </summary>
public static class MysteryProps
{
    private static readonly Color Wood = new(0.40f, 0.23f, 0.14f), PaleWood = new(0.62f, 0.44f, 0.28f), Dark = new(0.11f, 0.10f, 0.12f);
    private static readonly Color Brass = new(0.80f, 0.60f, 0.26f), Iron = new(0.24f, 0.24f, 0.27f), Paper = new(0.93f, 0.88f, 0.74f);
    private static readonly Color Leather = new(0.42f, 0.16f, 0.12f), Rock = new(0.50f, 0.50f, 0.50f), Bone = new(0.90f, 0.85f, 0.72f);
    private static readonly Color Flame = new(1f, 0.72f, 0.28f), Eerie = new(0.30f, 0.95f, 0.65f), Sandstone = new(0.76f, 0.64f, 0.46f);
    private static readonly Color[] Covers =
    {
        new(0.50f, 0.14f, 0.12f), new(0.14f, 0.28f, 0.42f), new(0.18f, 0.36f, 0.24f), new(0.62f, 0.44f, 0.18f), new(0.30f, 0.18f, 0.34f), new(0.34f, 0.22f, 0.14f),
    };

    /// <summary>Adds the models that move with an entity's state: "bookcase_door" and "spike_trap" by "open", "pressure_plate" by "on".</summary>
    public static void Register(EntityModels models)
    {
        static float Open(Sim.Entity e) => e.IsOpen ? 1 : 0;
        static float On(Sim.Entity e) => e.IsOn ? 1 : 0;
        models.Register("spike_trap", new(_ => SpikeTrap()) { Motions = new Motion[] { new("Spikes", Open, 0.12f, (spikes, t, _) => RaiseSpikes(spikes, t)) } });
        models.Register("pressure_plate", new(_ => PressurePlate()) { Motions = new Motion[] { new("Plate", On, 0.15f, (plate, t, _) => PressPlate(plate, t)) } });
        models.Register("bookcase_door", new(shape => SecretBookcase(shape.Style.Body)) { Motions = new Motion[] { new("Case", Open, 1.8f, (door, t, _) => SwingBookcase(door, t)) } });
    }

    /// <summary>A tall bookcase against a wall behind it, 2.3 high and 0.4 deep.</summary>
    /// <param name="width">In metres.</param>
    /// <param name="seed">Another number gives other books.</param>
    public static Node3D Bookcase(float width = 1.9f, int seed = 1, Color? wood = null)
    {
        var b = new ModelBuilder();
        FillBookcase(b, width, seed, wood ?? Wood, 0);
        return b.Build("Bookcase");
    }

    /// <summary>A bookcase one cell wide that is a door. It is the part "Case", see <see cref="SwingBookcase"/>.</summary>
    public static Node3D SecretBookcase(Color? wood = null, int seed = 5)
    {
        var b = new ModelBuilder();
        FillBookcase(b, 0.98f, seed, wood ?? Wood, 0.49f);
        var swinging = b.Build("Case");
        swinging.Position = new Vector3(-0.49f, 0, 0);
        return Root("SecretBookcase", swinging);
    }

    /// <summary>Turns a secret bookcase about its left edge: 0 shut, 1 open.</summary>
    public static void SwingBookcase(Node3D swinging, float open) => swinging.Rotation = new Vector3(0, -1.4f * open, 0);

    private static void FillBookcase(ModelBuilder b, float width, int seed, Color color, float middle)
    {
        var wood = b.Paint(color, 0.6f);
        var dice = new Random(seed);
        b.Add(ModelKit.Box(b.Paint(color.Darkened(0.35f), 0.8f), new(width - 0.04f, 2.16f, 0.04f), 0.005f), new(middle, 1.12f, -0.16f));
        foreach (float side in new[] { -1f, 1f }) b.Add(ModelKit.Box(wood, new(0.06f, 2.2f, 0.38f), 0.015f), new(middle + side * (width / 2 - 0.03f), 1.10f, 0));
        b.Add(ModelKit.Box(wood, new(width + 0.08f, 0.10f, 0.44f), 0.03f), new(middle, 2.25f, 0));
        b.Add(ModelKit.Box(wood, new(width, 0.12f, 0.40f), 0.02f), new(middle, 0.06f, 0));
        for (int shelf = 0; shelf < 5; shelf++)
        {
            float y = 0.12f + shelf * 0.42f;
            b.Add(ModelKit.Box(wood, new(width - 0.08f, 0.035f, 0.34f), 0.008f), new(middle, y, 0.01f));
            float x = -width / 2 + 0.08f, end = width / 2 - 0.08f;
            while (x < end - 0.03f)
            {
                double what = dice.NextDouble();
                if (what < 0.02 && end - x > 0.26f) // something else than books
                {
                    if (dice.Next(2) == 0) Skull(b, new(middle + x + 0.12f, y + 0.02f, 0.04f), 0.8f);
                    else
                    {
                        b.Add(ModelKit.Disc(b.Paint(Brass, 0.35f), 0.05f, 0.03f, 0.01f), new(middle + x + 0.12f, y + 0.035f, 0.04f));
                        b.Add(SoftMesh.Ball(b.Paint(new Color(0.25f, 0.50f, 0.55f), 0.3f), 0.09f, 0.09f, 0.09f), new(middle + x + 0.12f, y + 0.14f, 0.04f));
                    }
                    x += 0.25f;
                    continue;
                }
                if (what < 0.12) { x += 0.05f + 0.08f * (float)dice.NextDouble(); continue; } // a gap
                float w = Mathf.Min(0.035f + 0.035f * (float)dice.NextDouble(), end - x), h = 0.24f + 0.11f * (float)dice.NextDouble();
                var cover = b.Paint(Covers[dice.Next(Covers.Length)], 0.7f);
                float lean = what > 0.94 ? 9 : 0;
                b.Add(ModelKit.Box(cover, new(w - 0.004f, h, 0.24f), 0.008f), new(middle + x + w / 2 + (lean > 0 ? 0.02f : 0), y + 0.018f + h / 2, 0.02f), new(0, 0, -lean));
                if (w > 0.05f && lean == 0) b.Add(ModelKit.Box(b.Paint(Brass, 0.4f), new(w - 0.012f, 0.018f, 0.01f), 0.002f), new(middle + x + w / 2, y + 0.018f + h * 0.78f, 0.139f));
                x += w + (lean > 0 ? 0.05f : 0);
            }
        }
    }

    /// <summary>A scholar's desk covered with papers, two cells along X and 1.2 high with its lamp. The person sits at -Z.</summary>
    public static Node3D StudyDesk(bool lamp = true, Color? wood = null)
    {
        var b = new ModelBuilder();
        var brown = b.Paint(wood ?? Wood, 0.5f);
        var light = b.Paint((wood ?? Wood).Lightened(0.10f), 0.5f);
        b.Add(ModelKit.Box(brown, new(1.90f, 0.08f, 0.90f), 0.03f), new(0, 0.77f, 0));
        b.Add(ModelKit.Box(b.Paint(new Color(0.14f, 0.32f, 0.24f), 0.8f), new(1.10f, 0.012f, 0.62f), 0.02f, 0.003f), new(0, 0.813f, -0.05f));
        b.Add(ModelKit.Box(light, new(0.80f, 0.52f, 0.03f), 0.01f), new(0, 0.46f, 0.38f));
        foreach (float x in new[] { -0.68f, 0.68f })
        {
            b.Add(ModelKit.Box(brown, new(0.46f, 0.73f, 0.80f), 0.02f), new(x, 0.37f, 0));
            foreach (float z in new[] { -0.405f, 0.405f })
                for (int i = 0; i < 3; i++)
                {
                    b.Add(ModelKit.Box(light, new(0.38f, 0.19f, 0.02f), 0.01f), new(x, 0.16f + i * 0.22f, z));
                    b.Add(SoftMesh.Ball(b.Paint(Brass, 0.35f), 0.02f, 0.02f, 0.015f, 8), new(x, 0.16f + i * 0.22f, z * 1.04f));
                }
        }
        OpenBook(b, new(-0.05f, 0.82f, -0.10f), 12, Covers[0]);
        foreach (var (x, z, turn) in new[] { (0.42f, -0.20f, -15f), (0.50f, 0.02f, 30f), (-0.46f, -0.22f, 8f), (0.12f, 0.24f, -40f) })
            b.Add(ModelKit.Box(b.Paint(Paper, 0.9f), new(0.21f, 0.004f, 0.29f), 0.001f), new(x, 0.822f + x * 0.004f, z), new(0, turn, 0));
        BookPile(b, new(-0.72f, 0.81f, 0.12f), 4, 11);
        b.Add(ModelKit.Disc(b.Paint(Dark, 0.2f), 0.035f, 0.05f, 0.012f, 12), new(0.30f, 0.845f, 0.18f));
        b.Rod(b.Paint(Colors.White, 0.8f), new(0.30f, 0.86f, 0.18f), new(0.39f, 1.05f, 0.23f), 0.010f, 6);
        // A lamp with a green glass shade.
        var brass = b.Paint(Brass, 0.3f);
        b.Add(ModelKit.Disc(brass, 0.085f, 0.03f, 0.01f), new(0.72f, 0.825f, 0.15f));
        b.Rod(brass, new(0.72f, 0.82f, 0.15f), new(0.72f, 1.12f, 0.15f), 0.014f);
        b.Add(SoftMesh.Loft(b.Paint(new Color(0.12f, 0.55f, 0.36f), 0.2f, lamp ? 0.7f : 0), new Ring[] { new(1.05f, 0.18f, 0.09f), new(1.10f, 0.17f, 0.085f), new(1.18f, 0.09f, 0.04f), new(1.19f, 0.03f, 0.02f) }, 16, 3), new(0.72f, 0, 0.15f));
        if (lamp) b.Add(ModelKit.Box(b.Paint(Flame, 0.4f, 1.8f), new(0.26f, 0.02f, 0.10f), 0.01f), new(0.72f, 1.045f, 0.15f));
        return b.Build("StudyDesk");
    }

    /// <summary>A leather armchair, 1.15 high, for one cell.</summary>
    public static Node3D Armchair(Color? leather = null)
    {
        var b = new ModelBuilder();
        var hide = b.Paint(leather ?? Leather, 0.45f);
        var seat = b.Paint((leather ?? Leather).Lightened(0.08f), 0.45f);
        foreach (float x in new[] { -0.32f, 0.32f })
        {
            foreach (float z in new[] { -0.30f, 0.30f }) b.Add(ModelKit.Disc(b.Paint(Wood, 0.5f), 0.035f, 0.14f, 0.01f, 10), new(x, 0.07f, z));
            b.Add(ModelKit.Box(hide, new(0.17f, 0.42f, 0.76f), 0.07f), new(x * 1.12f, 0.36f, 0.02f));
            b.Add(ModelKit.Disc(hide, 0.10f, 0.78f, 0.04f, 16), new(x * 1.12f, 0.58f, 0.02f), new(90, 0, 0));
            b.Add(SoftMesh.Ball(hide, 0.10f, 0.20f, 0.13f), new(x * 1.02f, 0.90f, -0.24f)); // ears
        }
        b.Add(ModelKit.Box(hide, new(0.62f, 0.26f, 0.72f), 0.05f), new(0, 0.27f, 0.02f));
        b.Add(ModelKit.Box(seat, new(0.56f, 0.16f, 0.62f), 0.07f), new(0, 0.44f, 0.08f));
        b.Add(ModelKit.Box(hide, new(0.72f, 0.86f, 0.18f), 0.08f), new(0, 0.72f, -0.32f), new(-8, 0, 0));
        for (int i = 0; i < 9; i++) b.Add(SoftMesh.Ball(b.Paint(Brass, 0.35f), 0.017f, 0.017f, 0.012f, 6), new((i % 3 - 1) * 0.17f, 0.66f + i / 3 * 0.15f, -0.225f - i / 3 * 0.021f));
        return b.Build("Armchair");
    }

    /// <summary>A long-case clock, 2.3 high, for one cell. The pendulum is the part "Pendulum": turn it about Z to let it swing.</summary>
    /// <param name="hour">What it shows, 0 to 12.</param>
    public static Node3D GrandfatherClock(float hour = 11.9f, Color? wood = null)
    {
        var b = new ModelBuilder();
        var brown = b.Paint(wood ?? Wood, 0.5f);
        var brass = b.Paint(Brass, 0.3f);
        var dark = b.Paint(Dark);
        b.Add(ModelKit.Box(brown, new(0.62f, 0.50f, 0.40f), 0.03f), new(0, 0.25f, 0));
        foreach (float x in new[] { -0.20f, 0.20f }) b.Add(ModelKit.Box(brown, new(0.08f, 1.15f, 0.34f), 0.02f), new(x, 1.05f, 0));
        b.Add(ModelKit.Box(b.Paint((wood ?? Wood).Darkened(0.4f), 0.8f), new(0.44f, 1.15f, 0.05f), 0.01f), new(0, 1.05f, -0.14f));
        b.Add(ModelKit.Box(brown, new(0.60f, 0.62f, 0.40f), 0.03f), new(0, 1.86f, 0));
        b.Add(ModelKit.Box(brown, new(0.68f, 0.08f, 0.46f), 0.03f), new(0, 2.18f, 0));
        foreach (float x in new[] { -0.25f, 0f, 0.25f }) b.Add(SoftMesh.Ball(brass, 0.045f, x == 0 ? 0.09f : 0.055f, 0.045f), new(x, 2.26f, 0.12f));
        b.Add(ModelKit.Disc(brass, 0.24f, 0.04f, 0.01f, 28), new(0, 1.87f, 0.20f), new(90, 0, 0));
        b.Add(ModelKit.Disc(b.Paint(Paper, 0.7f), 0.21f, 0.05f, 0.005f, 28), new(0, 1.87f, 0.20f), new(90, 0, 0));
        for (int i = 0; i < 12; i++)
        {
            float a = Mathf.Tau * i / 12;
            b.Add(ModelKit.Box(dark, new(0.014f, i % 3 == 0 ? 0.05f : 0.03f, 0.01f), 0.002f), new(0.175f * Mathf.Sin(a), 1.87f + 0.175f * Mathf.Cos(a), 0.226f), new(0, 0, Mathf.RadToDeg(-a)));
        }
        foreach (var (a, length) in new[] { (Mathf.Tau * hour / 12, 0.10f), (Mathf.Tau * (hour % 1), 0.15f) })
            b.Rod(dark, new(0, 1.87f, 0.232f), new(length * Mathf.Sin(a), 1.87f + length * Mathf.Cos(a), 0.232f), 0.009f, 6);
        foreach (var (x, y) in new[] { (-0.09f, 0.95f), (0.09f, 1.10f) })
        {
            b.Rod(brass, new(x, 1.58f, -0.04f), new(x, y, -0.04f), 0.005f, 4);
            b.Add(ModelKit.Disc(brass, 0.035f, 0.20f, 0.01f, 12), new(x, y, -0.04f));
        }
        var root = Root("GrandfatherClock", b.Build("Body"));
        var p = new ModelBuilder();
        p.Rod(p.Paint(Brass, 0.3f), Vector3.Zero, new(0, -0.78f, 0), 0.009f, 6);
        p.Add(ModelKit.Disc(p.Paint(Brass, 0.25f), 0.085f, 0.025f, 0.01f, 20), new(0, -0.80f, 0), new(90, 0, 0));
        var pendulum = p.Build("Pendulum");
        pendulum.Position = new Vector3(0, 1.56f, 0.06f);
        root.AddChild(pendulum);
        return root;
    }

    /// <summary>A globe of the world in a wooden stand, 1.1 high.</summary>
    public static Node3D Globe()
    {
        var b = new ModelBuilder();
        var brown = b.Paint(Wood, 0.5f);
        var brass = b.Paint(Brass, 0.3f);
        for (int i = 0; i < 3; i++)
        {
            var way = Vector3.Back.Rotated(Vector3.Up, i * Mathf.Tau / 3);
            Curve(b, brown, 0.026f, way * 0.30f + Vector3.Up * 0.02f, way * 0.12f + Vector3.Up * 0.30f, way * 0.36f + Vector3.Up * 0.70f);
        }
        b.Add(ModelKit.Ring(brown, 0.38f, 0.06f), new(0, 0.72f, 0));
        const float r = 0.31f;
        var middle = new Vector3(0, 0.74f, 0);
        b.Add(SoftMesh.Ball(b.Paint(new Color(0.18f, 0.42f, 0.52f), 0.35f), r, r, r, 28), middle);
        foreach (var (lat, lon, sx, sy) in new[] { (25f, 20f, 0.15f, 0.11f), (-10f, 35f, 0.09f, 0.13f), (40f, 100f, 0.17f, 0.10f), (35f, 200f, 0.13f, 0.11f), (-15f, 225f, 0.08f, 0.14f), (-25f, 130f, 0.09f, 0.06f), (72f, 280f, 0.08f, 0.05f), (30f, 310f, 0.13f, 0.09f) })
        {
            var turn = Basis.FromEuler(new(Mathf.DegToRad(-lat), Mathf.DegToRad(lon), 0));
            b.Place(SoftMesh.Ball(b.Paint(new Color(0.72f, 0.62f, 0.34f), 0.7f), sx, sy, 0.035f, 12), new Transform3D(turn, middle + turn * new Vector3(0, 0, r - 0.022f)));
        }
        b.Add(ModelKit.Ring(brass, 0.345f, 0.025f), middle, new(90, 20, 0));
        b.Rod(brass, middle + new Vector3(-0.12f, -0.34f, 0), middle + new Vector3(0.12f, 0.34f, 0), 0.012f, 6);
        return b.Build("Globe");
    }

    /// <summary>An open book on a carved stand, 1.25 high, read from +Z.</summary>
    /// <param name="glow">Makes its signs shine; null for an ordinary book.</param>
    public static Node3D Lectern(Color? glow = null)
    {
        var b = new ModelBuilder();
        var brown = b.Paint(Wood, 0.6f);
        b.Add(ModelKit.Box(brown, new(0.50f, 0.08f, 0.44f), 0.03f), new(0, 0.04f, 0));
        b.Add(SoftMesh.Loft(brown, new Ring[] { new(0.06f, 0.15f, 0.13f), new(0.20f, 0.07f, 0.07f), new(0.55f, 0.09f, 0.09f), new(0.90f, 0.06f, 0.06f), new(1.02f, 0.14f, 0.12f) }, 8, smoothing: 2));
        var desk = new Transform3D(Basis.FromEuler(new(0.42f, 0, 0)), new(0, 1.08f, 0));
        b.Place(ModelKit.Box(brown, new(0.62f, 0.04f, 0.46f), 0.015f), desk);
        b.Place(ModelKit.Box(brown, new(0.62f, 0.05f, 0.03f), 0.01f), desk * new Transform3D(Basis.Identity, new(0, 0.03f, 0.22f)));
        OpenBook(b, new(0, 1.11f, 0.01f), 0, Covers[4], glow, 24);
        return b.Build("Lectern");
    }

    /// <summary>A magic circle painted on the floor with five candles, 2.8 across, for three cells by three.</summary>
    /// <param name="glow">Colour of the signs when awake; null for plain chalk.</param>
    public static Node3D RitualCircle(Color? glow = null, bool candles = true)
    {
        var b = new ModelBuilder();
        var chalk = glow is { } colour ? b.Paint(colour, 0.5f, 1.8f) : b.Paint(new Color(0.88f, 0.86f, 0.80f), 0.9f);
        const float y = 0.012f;
        void Line(Vector3 from, Vector3 to, float width)
        {
            var along = to - from;
            b.Add(ModelKit.Box(chalk, new(width, 0.012f, along.Length()), 0.003f), (from + to) / 2, new(0, Mathf.RadToDeg(Mathf.Atan2(along.X, along.Z)), 0));
        }
        Vector3 At(float turn, float r) => new(r * Mathf.Sin(turn * Mathf.Tau), y, r * Mathf.Cos(turn * Mathf.Tau));
        foreach (float r in new[] { 1.36f, 1.06f })
            for (int i = 0; i < 48; i++) Line(At(i / 48f, r), At((i + 1.05f) / 48f, r), 0.035f);
        for (int i = 0; i < 7; i++) Line(At(i / 7f, 1.05f), At((i + 3) / 7f, 1.05f), 0.028f); // a star with seven points
        for (int i = 0; i < 14; i++) // signs between the two rings
        {
            float t = (i + 0.5f) / 14;
            Line(At(t, 1.13f), At(t, 1.29f), 0.024f);
            if (i % 3 != 0) Line(At(t, 1.27f), At(t + 0.016f, 1.20f), 0.022f);
            if (i % 2 == 0) Line(At(t - 0.014f, 1.16f), At(t + 0.014f, 1.16f), 0.022f);
        }
        for (int i = 0; i < 16; i++) Line(At(i / 16f, 0.26f), At((i + 1.05f) / 16f, 0.26f), 0.028f);
        if (candles) for (int i = 0; i < 5; i++) Candle(b, At(i / 5f, 1.21f) with { Y = 0 }, 0.12f + i * 3 % 5 * 0.035f, true);
        return b.Build("RitualCircle");
    }

    /// <summary>A stone altar with a bowl, a dagger and candles, two cells along X and 1 high without them.</summary>
    /// <param name="glow">What shines in the bowl and the carvings; null for nothing.</param>
    public static Node3D Altar(Color? glow = null)
    {
        var b = new ModelBuilder();
        var rock = b.Paint(new Color(0.36f, 0.37f, 0.40f), 0.9f);
        var signs = glow is { } colour ? b.Paint(colour, 0.5f, 1.8f) : b.Paint(Dark, 0.9f);
        b.Add(ModelKit.Box(rock, new(1.90f, 0.16f, 0.96f), 0.04f), new(0, 0.08f, 0));
        b.Add(ModelKit.Box(rock, new(1.50f, 0.70f, 0.66f), 0.04f, taper: 1.05f), new(0, 0.50f, 0));
        b.Add(ModelKit.Box(rock, new(1.92f, 0.16f, 0.90f), 0.05f), new(0, 0.92f, 0));
        for (int i = -1; i <= 1; i++)
        {
            var at = new Vector3(i * 0.48f, 0.52f, 0.345f);
            b.Add(ModelKit.Ring(signs, 0.13f, 0.024f), at, new(90, 0, 0));
            for (int k = 0; k < 3; k++) // three curling arms
                Curve(b, signs, 0.011f, at, at + new Vector3(0.05f, 0.04f, 0).Rotated(Vector3.Back, k * Mathf.Tau / 3), at + new Vector3(0.03f, 0.11f, 0).Rotated(Vector3.Back, k * Mathf.Tau / 3));
        }
        b.Add(SoftMesh.Loft(b.Paint(Brass, 0.35f), new Ring[] { new(1.0f, 0.08f, 0.08f), new(1.03f, 0.05f, 0.05f), new(1.08f, 0.15f, 0.15f), new(1.15f, 0.19f, 0.19f) }, 20));
        b.Add(ModelKit.Disc(glow is { } shine ? b.Paint(shine, 0.2f, 1.4f) : b.Paint(new Color(0.35f, 0.04f, 0.06f), 0.15f), 0.17f, 0.012f, 0.003f), new(0, 1.152f, 0));
        var blade = b.Paint(new Color(0.72f, 0.75f, 0.80f), 0.2f);
        b.Place(SoftMesh.Loft(blade, new Ring[] { new(0, 0.026f, 0.008f), new(0.16f, 0.020f, 0.007f), new(0.30f, 0.002f, 0.002f) }, 8, smoothing: 2), new Transform3D(Basis.FromEuler(new(Mathf.Pi / 2, 0.7f, 0)), new(0.40f, 1.015f, 0.10f)));
        b.Rod(b.Paint(Leather, 0.6f), new(0.40f, 1.02f, 0.10f), new(0.32f, 1.02f, 0.01f), 0.017f, 8);
        b.Rod(b.Paint(Brass, 0.3f), new(0.355f, 1.02f, 0.14f), new(0.445f, 1.02f, 0.06f), 0.014f, 8);
        foreach (float x in new[] { -1f, 1f }) { Candle(b, new(x * 0.80f, 1.0f, -0.18f), 0.24f, true); Candle(b, new(x * 0.68f, 1.0f, -0.28f), 0.14f, true); }
        Skull(b, new(-0.42f, 1.0f, 0.12f), 1);
        return b.Build("Altar");
    }

    /// <summary>A tall stone from long ago with glowing signs, 2.6 high, for one cell.</summary>
    public static Node3D StandingStone(Color? glow = null, Color? stone = null)
    {
        var b = new ModelBuilder();
        var rock = b.Paint(stone ?? new Color(0.30f, 0.34f, 0.36f), 0.85f);
        var light = b.Paint(glow ?? Eerie, 0.5f, 2f);
        b.Add(SoftMesh.Loft(rock, new Ring[] { new(0, 0.44f, 0.36f), new(0.4f, 0.40f, 0.30f), new(1.4f, 0.36f, 0.25f, 0.02f), new(2.2f, 0.28f, 0.20f, 0.04f), new(2.55f, 0.14f, 0.10f, 0.04f), new(2.6f, 0.03f, 0.03f, 0.04f) }, 7, 2.6f, 1));
        foreach (var (x, z, s) in new[] { (-0.38f, 0.20f, 0.13f), (0.36f, 0.24f, 0.10f), (0.20f, -0.38f, 0.14f) }) b.Add(SoftMesh.Ball(rock, s, s * 0.6f, s, 6), new(x, s * 0.4f, z));
        void Sign(float y, float z, params Vector2[] points)
        {
            for (int i = 1; i < points.Length; i++) b.Rod(light, new(points[i - 1].X, y + points[i - 1].Y, z), new(points[i].X, y + points[i].Y, z), 0.017f, 6);
        }
        Sign(0.75f, 0.30f, new(-0.10f, 0), new(0, 0.20f), new(0.10f, 0), new(-0.12f, 0.12f), new(0.12f, 0.12f));
        Sign(1.15f, 0.285f, new(0, 0), new(0, 0.24f), new(0.10f, 0.14f), new(0, 0.06f), new(-0.10f, 0.14f), new(0, 0.24f));
        Sign(1.58f, 0.268f, new(-0.09f, 0), new(-0.09f, 0.18f), new(0.09f, 0.18f), new(0.09f, 0), new(0, 0.10f));
        b.Add(SoftMesh.Ball(light, 0.10f, 0.05f, 0.03f), new(0, 2.02f, 0.232f)); // an eye
        b.Add(SoftMesh.Ball(b.Paint(Dark), 0.022f, 0.045f, 0.03f, 8), new(0, 2.02f, 0.243f));
        return b.Build("StandingStone");
    }

    /// <summary>A wooden board with photographs, notes and red string, 1.7 wide and 1.1 high. The origin is at the middle of its lower edge, on the wall.</summary>
    public static Node3D ClueBoard()
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Box(b.Paint(Wood, 0.6f), new(1.70f, 1.10f, 0.05f), 0.02f), new(0, 0.55f, 0.025f));
        b.Add(ModelKit.Box(b.Paint(new Color(0.72f, 0.54f, 0.34f), 0.95f), new(1.58f, 0.98f, 0.06f), 0.01f), new(0, 0.55f, 0.027f));
        var pins = new Vector3[] { new(-0.55f, 0.85f, 0.075f), new(-0.10f, 0.92f, 0.075f), new(0.48f, 0.82f, 0.075f), new(-0.42f, 0.36f, 0.075f), new(0.10f, 0.46f, 0.075f), new(0.58f, 0.34f, 0.075f) };
        for (int i = 0; i < pins.Length; i++)
        {
            float turn = (i * 37 % 13 - 6) * 1.6f;
            bool photo = i % 2 == 0;
            var place = new Transform3D(new Basis(Vector3.Back, Mathf.DegToRad(turn)), pins[i] + new Vector3(0, -0.10f, -0.013f));
            b.Place(ModelKit.Box(b.Paint(photo ? Colors.White : Paper, 0.8f), new(photo ? 0.24f : 0.20f, photo ? 0.28f : 0.27f, 0.006f), 0.001f), place);
            if (photo)
            {
                b.Place(ModelKit.Box(b.Paint(new Color(0.34f, 0.31f, 0.29f), 0.6f), new(0.20f, 0.19f, 0.004f), 0.001f), place * new Transform3D(Basis.Identity, new(0, 0.025f, 0.004f)));
                b.Place(SoftMesh.Ball(b.Paint(new Color(0.72f, 0.68f, 0.62f), 0.8f), 0.032f, 0.042f, 0.004f, 10), place * new Transform3D(Basis.Identity, new(0, 0.05f, 0.007f)));
                b.Place(SoftMesh.Ball(b.Paint(new Color(0.18f, 0.17f, 0.18f), 0.8f), 0.07f, 0.045f, 0.004f, 10), place * new Transform3D(Basis.Identity, new(0, -0.02f, 0.007f)));
            }
            else
                for (int k = 0; k < 5; k++) b.Place(ModelKit.Box(b.Paint(Dark, 0.9f), new(k == 4 ? 0.09f : 0.15f, 0.009f, 0.003f), 0.001f), place * new Transform3D(Basis.Identity, new(k == 4 ? -0.03f : 0, 0.07f - k * 0.04f, 0.004f)));
        }
        var red = b.Paint(new Color(0.80f, 0.10f, 0.10f), 0.6f);
        foreach (var (from, to) in new[] { (0, 1), (1, 2), (1, 4), (3, 4), (4, 5), (2, 5), (0, 3) }) b.Rod(red, pins[from], pins[to], 0.006f, 4);
        foreach (var pin in pins) b.Add(SoftMesh.Ball(red, 0.018f, 0.018f, 0.018f, 8), pin);
        return b.Build("ClueBoard");
    }

    /// <summary>A few things to find: "skull", "book", "scroll", "lantern", "vial", "orb". Each small enough to carry.</summary>
    public static Node3D Curio(string kind, Color? glow = null)
    {
        var b = new ModelBuilder();
        switch (kind)
        {
            case "skull":
                Skull(b, Vector3.Zero, 1.3f);
                break;
            case "book":
                var cover = b.Paint(Covers[4], 0.6f);
                b.Add(ModelKit.Box(b.Paint(Paper, 0.9f), new(0.27f, 0.075f, 0.36f), 0.005f), new(0.005f, 0.055f, 0));
                foreach (float y in new[] { 0.012f, 0.098f }) b.Add(ModelKit.Box(cover, new(0.30f, 0.018f, 0.40f), 0.012f, 0.006f), new(0, y, 0));
                b.Add(ModelKit.Box(cover, new(0.025f, 0.10f, 0.40f), 0.012f), new(-0.145f, 0.055f, 0));
                foreach (float x in new[] { -0.12f, 0.12f }) foreach (float z in new[] { -0.17f, 0.17f }) b.Add(ModelKit.Box(b.Paint(Brass, 0.3f), new(0.06f, 0.012f, 0.06f), 0.01f, 0.004f), new(x, 0.108f, z));
                b.Add(ModelKit.Ring(glow is { } sign ? b.Paint(sign, 0.4f, 1.8f) : b.Paint(Brass, 0.3f), 0.065f, 0.016f), new(0, 0.108f, 0));
                b.Add(SoftMesh.Ball(b.Paint(glow ?? new Color(0.75f, 0.10f, 0.12f), 0.1f, glow == null ? 0 : 1.8f), 0.026f, 0.014f, 0.026f, 10), new(0, 0.112f, 0));
                break;
            case "scroll":
                b.Add(ModelKit.Disc(b.Paint(Paper, 0.9f), 0.045f, 0.34f, 0.004f, 16), new(0, 0.05f, 0), new(0, 0, 90));
                b.Add(ModelKit.Disc(b.Paint(Wood, 0.5f), 0.016f, 0.42f, 0.005f, 10), new(0, 0.05f, 0), new(0, 0, 90));
                foreach (float x in new[] { -0.21f, 0.21f }) b.Add(SoftMesh.Ball(b.Paint(Brass, 0.3f), 0.022f, 0.022f, 0.022f, 8), new(x, 0.05f, 0));
                b.Add(ModelKit.Disc(b.Paint(new Color(0.75f, 0.10f, 0.12f), 0.6f), 0.048f, 0.03f, 0.004f, 16), new(0, 0.05f, 0), new(0, 0, 90));
                break;
            case "lantern":
                var iron = b.Paint(Iron, 0.4f);
                b.Add(ModelKit.Disc(iron, 0.11f, 0.04f, 0.012f), new(0, 0.02f, 0));
                b.Add(SoftMesh.Ball(b.Paint(glow ?? Flame, 0.3f, 1.8f), 0.05f, 0.075f, 0.05f), new(0, 0.14f, 0));
                b.Add(ModelKit.Disc(b.Paint(new Color(1f, 0.92f, 0.75f, 0.28f), 0.05f), 0.09f, 0.20f, 0.02f), new(0, 0.14f, 0));
                for (int i = 0; i < 4; i++)
                {
                    var way = new Vector3(0.1f, 0, 0).Rotated(Vector3.Up, i * Mathf.Pi / 2 + 0.4f);
                    b.Rod(iron, way + Vector3.Up * 0.03f, way + Vector3.Up * 0.25f, 0.008f, 6);
                }
                b.Add(SoftMesh.Loft(iron, new Ring[] { new(0.24f, 0.12f, 0.12f), new(0.29f, 0.07f, 0.07f), new(0.33f, 0.03f, 0.03f) }, 14));
                Curve(b, iron, 0.008f, new(-0.10f, 0.26f, 0), new(-0.09f, 0.40f, 0), new(0, 0.46f, 0), new(0.09f, 0.40f, 0), new(0.10f, 0.26f, 0));
                break;
            case "vial":
                b.Add(SoftMesh.Loft(b.Paint(glow ?? Eerie, 0.1f, 1.0f), new Ring[] { new(0.01f, 0.06f, 0.06f), new(0.06f, 0.085f, 0.085f), new(0.12f, 0.06f, 0.06f), new(0.13f, 0.03f, 0.03f) }, 16));
                b.Add(SoftMesh.Loft(b.Paint(new Color(0.85f, 0.95f, 1f, 0.35f), 0.05f), new Ring[] { new(0, 0.07f, 0.07f), new(0.06f, 0.10f, 0.10f), new(0.14f, 0.06f, 0.06f), new(0.18f, 0.03f, 0.03f), new(0.24f, 0.03f, 0.03f), new(0.25f, 0.042f, 0.042f) }, 16));
                b.Add(ModelKit.Disc(b.Paint(PaleWood, 0.9f), 0.028f, 0.05f, 0.006f, 10), new(0, 0.265f, 0));
                break;
            case "orb":
                b.Add(SoftMesh.Loft(b.Paint(Brass, 0.3f), new Ring[] { new(0, 0.12f, 0.12f), new(0.04f, 0.07f, 0.07f), new(0.09f, 0.10f, 0.10f) }, 16));
                b.Add(SoftMesh.Ball(b.Paint(glow ?? new Color(0.50f, 0.30f, 0.90f), 0.05f, 0.9f), 0.13f, 0.13f, 0.13f, 24), new(0, 0.20f, 0));
                for (int i = 0; i < 3; i++) Curve(b, b.Paint(Brass, 0.3f), 0.012f, new Vector3(0.09f, 0.07f, 0).Rotated(Vector3.Up, i * Mathf.Tau / 3), new Vector3(0.14f, 0.14f, 0).Rotated(Vector3.Up, i * Mathf.Tau / 3), new Vector3(0.13f, 0.21f, 0).Rotated(Vector3.Up, i * Mathf.Tau / 3));
                break;
            default:
                throw new ArgumentException($"No curio is called '{kind}'", nameof(kind));
        }
        return b.Build("Curio_" + kind);
    }

    /// <summary>A fire bowl on three legs, 1.2 high with its flames.</summary>
    public static Node3D Brazier(bool on = true, Color? flame = null)
    {
        var b = new ModelBuilder();
        var iron = b.Paint(Iron, 0.6f);
        b.Add(SoftMesh.Loft(iron, new Ring[] { new(0.52f, 0.10f, 0.10f), new(0.60f, 0.26f, 0.26f), new(0.76f, 0.36f, 0.36f), new(0.80f, 0.37f, 0.37f) }, 20));
        b.Add(ModelKit.Ring(iron, 0.36f, 0.05f), new(0, 0.80f, 0));
        for (int i = 0; i < 3; i++)
        {
            var way = Vector3.Back.Rotated(Vector3.Up, i * Mathf.Tau / 3);
            Curve(b, iron, 0.025f, way * 0.34f + Vector3.Up * 0.74f, way * 0.20f + Vector3.Up * 0.36f, way * 0.36f + Vector3.Up * 0.03f);
        }
        b.Add(ModelKit.Ring(iron, 0.20f, 0.03f), new(0, 0.36f, 0));
        var dice = new Random(4);
        for (int i = 0; i < 14; i++)
            b.Add(ModelKit.Box(on && i % 3 == 0 ? b.Paint(new Color(1f, 0.35f, 0.08f), 0.9f, 1.4f) : b.Paint(Dark, 0.8f), Vector3.One * 0.11f, 0.02f),
                new(0.24f * Mathf.Sqrt(i / 14f) * Mathf.Cos(i * 2.4f), 0.80f, 0.24f * Mathf.Sqrt(i / 14f) * Mathf.Sin(i * 2.4f)), new(dice.Next(90), dice.Next(90), dice.Next(90)));
        if (on)
            foreach (var (x, z, h, r) in new[] { (0f, 0f, 0.42f, 0.13f), (-0.14f, 0.05f, 0.28f, 0.09f), (0.13f, 0.08f, 0.32f, 0.10f), (0.04f, -0.14f, 0.30f, 0.09f), (-0.06f, 0.15f, 0.20f, 0.07f) })
            {
                b.Add(SoftMesh.Loft(b.Paint(flame ?? new Color(1f, 0.48f, 0.10f), 0.8f, 2f), new Ring[] { new(0, r * 0.6f, r * 0.6f), new(h * 0.3f, r, r), new(h * 0.7f, r * 0.45f, r * 0.45f), new(h, 0.005f, 0.005f) }, 10), new(x, 0.80f, z));
                b.Add(SoftMesh.Ball(b.Paint((flame ?? new Color(1f, 0.48f, 0.10f)).Lightened(0.45f), 0.8f, 2.4f), r * 0.55f, h * 0.24f, r * 0.55f, 8), new(x * 1.25f, 0.88f, z * 1.25f + 0.02f));
            }
        return b.Build("Brazier");
    }

    /// <summary>A floor slab for one cell whose spikes shoot out: the part "Spikes", see <see cref="RaiseSpikes"/>.</summary>
    public static Node3D SpikeTrap(Color? stone = null)
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Box(b.Paint(stone ?? Sandstone, 0.9f), new(0.98f, 0.05f, 0.98f), 0.03f, 0.015f), new(0, 0.025f, 0));
        var s = new ModelBuilder();
        for (int i = 0; i < 9; i++)
        {
            var at = new Vector3((i % 3 - 1) * 0.30f, 0, (i / 3 - 1) * 0.30f);
            b.Add(ModelKit.Disc(b.Paint(Dark, 1f), 0.065f, 0.01f, 0.002f, 14), at + Vector3.Up * 0.048f);
            s.Add(SoftMesh.Loft(s.Paint(new Color(0.66f, 0.68f, 0.72f), 0.3f), new Ring[] { new(-0.6f, 0.045f, 0.045f), new(0.10f, 0.045f, 0.045f), new(0.62f, 0.003f, 0.003f) }, 8, smoothing: 1), at);
        }
        var spikes = s.Build("Spikes");
        var root = Root("SpikeTrap", b.Build("Slab"), spikes);
        RaiseSpikes(spikes, 0);
        return root;
    }

    /// <summary>Moves the spikes of a trap: 0 hidden in the floor, 1 out.</summary>
    public static void RaiseSpikes(Node3D spikes, float up)
    {
        spikes.Visible = up > 0.01f;
        spikes.Position = new Vector3(0, Mathf.Lerp(-0.62f, 0, up), 0);
    }

    /// <summary>A stone plate in the floor for one cell that sinks under a weight: the part "Plate", see <see cref="PressPlate"/>.</summary>
    public static Node3D PressurePlate(Color? stone = null)
    {
        var b = new ModelBuilder();
        var rock = b.Paint(stone ?? Sandstone, 0.9f);
        foreach (float side in new[] { -1f, 1f })
        {
            b.Add(ModelKit.Box(rock, new(0.98f, 0.05f, 0.12f), 0.01f), new(0, 0.025f, side * 0.43f));
            b.Add(ModelKit.Box(rock, new(0.12f, 0.05f, 0.74f), 0.01f), new(side * 0.43f, 0.025f, 0));
        }
        b.Add(ModelKit.Box(b.Paint(Dark, 1f), new(0.76f, 0.01f, 0.76f), 0.005f), new(0, 0.005f, 0));
        var p = new ModelBuilder();
        p.Add(ModelKit.Box(p.Paint((stone ?? Sandstone).Darkened(0.12f), 0.9f), new(0.70f, 0.07f, 0.70f), 0.02f), new(0, 0.035f, 0));
        var sign = p.Paint((stone ?? Sandstone).Darkened(0.5f), 0.9f);
        p.Add(ModelKit.Ring(sign, 0.20f, 0.025f), new(0, 0.066f, 0));
        for (int i = 0; i < 8; i++) p.Rod(sign, new Vector3(0.24f, 0.066f, 0).Rotated(Vector3.Up, i * Mathf.Pi / 4), new Vector3(0.31f, 0.066f, 0).Rotated(Vector3.Up, i * Mathf.Pi / 4), 0.012f, 6);
        return Root("PressurePlate", b.Build("Frame"), p.Build("Plate"));
    }

    /// <summary>Moves a pressure plate: 0 up, 1 pressed.</summary>
    public static void PressPlate(Node3D plate, float pressed) => plate.Position = new Vector3(0, 0.03f - 0.045f * pressed, 0);

    /// <summary>A guardian with the head of a jackal sitting on a block, 1.7 high, for one cell by two along Z.</summary>
    public static Node3D TombGuardian(Color? stone = null, Color? trim = null)
    {
        var b = new ModelBuilder();
        var black = b.Paint(stone ?? new Color(0.17f, 0.17f, 0.21f), 0.4f);
        var gold = b.Paint(trim ?? new Color(0.92f, 0.68f, 0.22f), 0.35f);
        b.Add(ModelKit.Box(b.Paint(Sandstone, 0.85f), new(0.90f, 0.42f, 1.90f), 0.03f), new(0, 0.21f, 0));
        b.Add(ModelKit.Box(gold, new(0.92f, 0.05f, 1.92f), 0.02f), new(0, 0.36f, 0));
        b.Place(SoftMesh.Loft(black, new Ring[] { new(-0.75f, 0.08f, 0.09f), new(-0.62f, 0.23f, 0.20f), new(-0.2f, 0.17f, 0.16f), new(0.25f, 0.21f, 0.20f), new(0.42f, 0.12f, 0.12f) }, 16), new Transform3D(Basis.FromEuler(new(Mathf.Pi / 2, 0, 0)), new(0, 0.66f, -0.05f)));
        b.Add(SoftMesh.Loft(black, new Ring[] { new(0.60f, 0.19f, 0.18f), new(0.90f, 0.13f, 0.14f, 0.05f), new(1.20f, 0.09f, 0.10f, 0.10f), new(1.32f, 0.07f, 0.08f, 0.12f) }, 14), new(0, 0, 0.26f));
        b.Add(SoftMesh.Ball(black, 0.12f, 0.11f, 0.15f, 14), new(0, 1.36f, 0.40f));
        b.Place(SoftMesh.Loft(black, new Ring[] { new(0, 0.085f, 0.075f), new(0.18f, 0.045f, 0.045f), new(0.30f, 0.03f, 0.03f) }, 10), new Transform3D(Basis.FromEuler(new(1.75f, 0, 0)), new(0, 1.35f, 0.48f)));
        foreach (float x in new[] { -1f, 1f })
        {
            b.Add(SoftMesh.Loft(black, new Ring[] { new(0, 0.05f, 0.03f), new(0.12f, 0.045f, 0.022f), new(0.32f, 0.004f, 0.004f) }, 8), new(x * 0.075f, 1.42f, 0.34f), new(0, 0, x * -8));
            b.Add(SoftMesh.Ball(gold, 0.022f, 0.012f, 0.03f, 8), new(x * 0.085f, 1.39f, 0.51f), new(0, x * 25, 0));
            Curve(b, black, 0.06f, new(x * 0.15f, 0.62f, 0.25f), new(x * 0.17f, 0.49f, 0.55f), new(x * 0.17f, 0.48f, 0.84f)); // front paws
            b.Add(SoftMesh.Ball(black, 0.14f, 0.20f, 0.24f, 12), new(x * 0.19f, 0.60f, -0.52f));
            Curve(b, black, 0.05f, new(x * 0.24f, 0.48f, -0.55f), new(x * 0.26f, 0.47f, -0.35f), new(x * 0.26f, 0.47f, -0.18f));
        }
        foreach (float y in new[] { 1.02f, 1.08f }) b.Add(ModelKit.Ring(gold, 0.125f, 0.04f), new(0, y, 0.33f), new(12, 0, 0));
        Curve(b, black, 0.03f, new(0, 0.62f, -0.78f), new(0, 0.44f, -0.96f), new(0, 0.16f, -0.985f));
        return b.Build("TombGuardian");
    }

    /// <summary>A broken pillar in a tomb, up to 3 high, for one cell, painted with rings.</summary>
    public static Node3D TombPillar(float height = 3f, bool broken = false, Color? stone = null)
    {
        var b = new ModelBuilder();
        var sand = b.Paint(stone ?? Sandstone, 0.9f);
        var paints = new[] { new Color(0.68f, 0.22f, 0.15f), new Color(0.12f, 0.34f, 0.54f), new Color(0.20f, 0.46f, 0.34f) };
        b.Add(ModelKit.Disc(sand, 0.46f, 0.16f, 0.03f, 24), new(0, 0.08f, 0));
        float top = broken ? height * 0.55f : height - 0.55f;
        b.Add(SoftMesh.Loft(sand, new Ring[] { new(0.14f, 0.30f, 0.30f), new(0.35f, 0.35f, 0.35f), new(top, 0.30f, 0.30f) }, 20));
        for (int i = 0; i < 3; i++) if (top - 0.16f - i * 0.12f > 0.5f) b.Add(ModelKit.Disc(b.Paint(paints[i], 0.85f), 0.325f, 0.07f, 0.01f, 24), new(0, top - 0.12f - i * 0.12f, 0));
        if (broken)
        {
            for (int i = 0; i < 7; i++) b.Add(ModelKit.Box(sand, new(0.18f, 0.20f + i * 5 % 7 * 0.05f, 0.18f), 0.02f), new(0.18f * Mathf.Cos(i * 0.9f), top, 0.18f * Mathf.Sin(i * 0.9f)), new(i * 7 % 11, i * 40, i * 5 % 9));
            foreach (var (x, z, s) in new[] { (0.40f, 0.28f, 0.17f), (-0.36f, 0.36f, 0.12f), (0.10f, 0.44f, 0.10f) }) b.Add(ModelKit.Box(sand, new(s, s * 0.8f, s), 0.02f), new(x, s * 0.4f, z), new(10, x * 90, 6));
        }
        else
        {
            // Opens at the top like a bundle of reeds.
            b.Add(SoftMesh.Loft(sand, new Ring[] { new(top, 0.29f, 0.29f), new(top + 0.22f, 0.36f, 0.36f), new(top + 0.40f, 0.46f, 0.46f) }, 24));
            for (int i = 0; i < 12; i++)
            {
                var way = Vector3.Back.Rotated(Vector3.Up, i * Mathf.Tau / 12);
                Curve(b, b.Paint(paints[i % 3], 0.85f), 0.024f, way * 0.30f + Vector3.Up * top, way * 0.365f + Vector3.Up * (top + 0.22f), way * 0.46f + Vector3.Up * (top + 0.38f));
            }
            b.Add(ModelKit.Box(sand, new(0.80f, 0.15f, 0.80f), 0.02f), new(0, height - 0.075f, 0));
        }
        return b.Build("TombPillar");
    }

    /// <summary>A sealed clay jar with an animal's head as its lid, 0.7 high.</summary>
    /// <param name="head">0 falcon, 1 jackal, 2 cat.</param>
    public static Node3D CanopicJar(int head = 0, Color? clay = null)
    {
        var b = new ModelBuilder();
        var body = b.Paint(clay ?? new Color(0.88f, 0.80f, 0.64f), 0.7f);
        var blue = b.Paint(new Color(0.12f, 0.34f, 0.54f), 0.6f);
        var gold = b.Paint(new Color(0.92f, 0.68f, 0.22f), 0.35f);
        var dark = b.Paint(Dark);
        b.Add(SoftMesh.Loft(body, new Ring[] { new(0, 0.11f, 0.11f), new(0.10f, 0.14f, 0.14f), new(0.32f, 0.19f, 0.19f), new(0.42f, 0.17f, 0.17f), new(0.44f, 0.13f, 0.13f) }, 20));
        b.Add(ModelKit.Disc(blue, 0.155f, 0.03f, 0.01f, 20), new(0, 0.44f, 0));
        for (int i = 0; i < 4; i++) b.Add(ModelKit.Box(blue, new(0.10f - i % 2 * 0.03f, 0.014f, 0.02f), 0.004f), new(0, 0.14f + i * 0.055f, 0.150f + i * 0.011f));
        b.Add(SoftMesh.Ball(body, 0.12f, 0.13f, 0.12f, 16), new(0, 0.56f, 0));
        foreach (float x in new[] { -1f, 1f })
        {
            b.Add(SoftMesh.Ball(dark, 0.018f, 0.018f, 0.012f, 8), new(x * 0.05f, 0.59f, 0.103f));
            if (head > 0) b.Add(SoftMesh.Loft(body, new Ring[] { new(0, 0.04f, 0.025f), new(head == 1 ? 0.15f : 0.08f, 0.004f, 0.004f) }, 8, smoothing: 1), new(x * 0.07f, 0.65f, 0), new(0, 0, x * -10));
        }
        if (head == 0) b.Add(SoftMesh.Loft(gold, new Ring[] { new(0, 0.035f, 0.03f), new(0.08f, 0.004f, 0.004f) }, 8, smoothing: 1), new(0, 0.56f, 0.105f), new(120, 0, 0));
        else b.Add(SoftMesh.Ball(body, head == 1 ? 0.04f : 0.05f, 0.035f, head == 1 ? 0.10f : 0.045f, 10), new(0, 0.54f, 0.11f));
        return b.Build("CanopicJar");
    }

    private static void Candle(ModelBuilder b, Vector3 at, float height, bool lit)
    {
        var wax = b.Paint(new Color(0.92f, 0.86f, 0.72f), 0.6f);
        b.Add(ModelKit.Disc(wax, 0.055f, 0.015f, 0.006f, 12), at + Vector3.Up * 0.008f);
        b.Add(ModelKit.Disc(wax, 0.035f, height, 0.01f, 12), at + Vector3.Up * height / 2);
        if (lit) b.Add(SoftMesh.Loft(b.Paint(Flame, 0.4f, 2.2f), new Ring[] { new(0, 0.008f, 0.008f), new(0.03f, 0.024f, 0.024f), new(0.09f, 0.003f, 0.003f) }, 8), at + Vector3.Up * (height + 0.005f));
    }

    /// <summary>A skull about 0.17 high at size 1, looking towards +Z.</summary>
    private static void Skull(ModelBuilder b, Vector3 at, float size)
    {
        var bone = b.Paint(Bone, 0.7f);
        var dark = b.Paint(Dark, 1f);
        void Part(Material paint, float rx, float ry, float rz, float x, float y, float z) => b.Add(SoftMesh.Ball(paint, rx * size, ry * size, rz * size, 12), at + new Vector3(x, y, z) * size);
        Part(bone, 0.075f, 0.072f, 0.090f, 0, 0.105f, -0.01f);
        Part(bone, 0.052f, 0.040f, 0.050f, 0, 0.048f, 0.035f);
        foreach (float x in new[] { -1f, 1f }) Part(dark, 0.022f, 0.022f, 0.020f, x * 0.030f, 0.095f, 0.068f);
        Part(dark, 0.009f, 0.015f, 0.012f, 0, 0.066f, 0.080f);
        for (int i = -2; i <= 2; i++) b.Add(ModelKit.Box(bone, new Vector3(0.012f, 0.022f, 0.012f) * size, 0.003f * size), at + new Vector3(i * 0.015f, 0.026f, 0.080f - Math.Abs(i) * 0.005f) * size);
    }

    /// <summary>An open book, 0.5 wide, readable from +Z when lying flat.</summary>
    private static void OpenBook(ModelBuilder b, Vector3 at, float turn, Color cover, Color? glow = null, float tilt = 0)
    {
        var place = new Transform3D(Basis.FromEuler(new(Mathf.DegToRad(tilt), Mathf.DegToRad(turn), 0)), at);
        void Part(Mesh mesh, Vector3 offset, Vector3 degrees = default) => b.Place(mesh, place * new Transform3D(Basis.FromEuler(degrees * (Mathf.Pi / 180)), offset));
        var ink = glow is { } colour ? b.Paint(colour, 0.5f, 1.6f) : b.Paint(Dark, 0.9f);
        Part(ModelKit.Box(b.Paint(cover, 0.6f), new(0.50f, 0.015f, 0.34f), 0.01f, 0.005f), new(0, 0.008f, 0));
        foreach (float x in new[] { -1f, 1f })
        {
            Part(ModelKit.Box(b.Paint(Paper, 0.9f), new(0.23f, 0.035f, 0.31f), 0.008f), new(x * 0.118f, 0.030f, 0), new(0, 0, x * 4));
            for (int i = 0; i < 6; i++)
            {
                if (x > 0 && i < 3) continue; // room for a drawing
                Part(ModelKit.Box(ink, new(0.17f, 0.004f, 0.008f), 0.001f), new(x * 0.118f, 0.049f, -0.11f + i * 0.042f), new(0, 0, x * 4));
            }
        }
        Part(ModelKit.Ring(ink, 0.045f, 0.010f), new(0.118f, 0.049f, -0.075f), new(0, 0, 4));
    }

    private static void BookPile(ModelBuilder b, Vector3 at, int books, int seed)
    {
        var dice = new Random(seed);
        float y = 0;
        for (int i = 0; i < books; i++)
        {
            float h = 0.04f + 0.03f * (float)dice.NextDouble(), turn = dice.Next(-18, 18);
            b.Add(ModelKit.Box(b.Paint(Covers[dice.Next(Covers.Length)], 0.7f), new(0.22f, h, 0.30f), 0.008f), at + new Vector3(0, y + h / 2, 0), new(0, turn, 0));
            b.Add(ModelKit.Box(b.Paint(Paper, 0.9f), new(0.21f, h * 0.66f, 0.306f), 0.004f), at + new Vector3(0.008f, y + h / 2, 0), new(0, turn, 0));
            y += h;
        }
    }
}
