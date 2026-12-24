using System;
using Godot;

/// <summary>
/// The things that stand around in the snow game. Every model has its origin on the ground in the
/// middle of its footprint unless noted, and faces +Z like a <see cref="CharacterModel"/>, so its
/// right-hand side is towards -X. Sizes are in metres. Most models are a single mesh.
/// </summary>
public static class SnowProps
{
    private static readonly Color Red = new(0.78f, 0.13f, 0.11f), Cream = new(0.95f, 0.90f, 0.78f), Green = new(0.12f, 0.38f, 0.25f);
    private static readonly Color Dark = new(0.13f, 0.13f, 0.16f), Steel = new(0.55f, 0.58f, 0.63f), Gold = new(0.93f, 0.68f, 0.20f);
    private static readonly Color Wood = new(0.55f, 0.35f, 0.20f), Snow = new(0.93f, 0.95f, 1f);
    private static readonly Color WarmLight = new(1f, 0.80f, 0.45f);

    public const float BusLength = 7f, BusWidth = 1.9f;

    /// <summary>
    /// A small-town bus, 7 long, 1.9 wide without its mirrors and 2.6 high, with the door on its right-hand side (-X).
    /// </summary>
    /// <param name="destination">Shown above the windscreen; short, about eight letters.</param>
    /// <param name="festive">Snow on the roof and a wreath at the front and back.</param>
    public static Node3D Bus(string destination = "TOWN", Color? body = null, Color? trim = null, bool festive = true)
    {
        var b = new ModelBuilder();
        var red = b.Paint(body ?? Red, 0.45f);
        var cream = b.Paint(trim ?? Cream, 0.5f);
        var glass = b.Paint(new Color(1f, 0.80f, 0.46f), 0.3f, 0.55f);
        var dark = b.Paint(Dark);
        var steel = b.Paint(Steel, 0.35f);
        var tyre = b.Paint(new Color(0.22f, 0.22f, 0.26f), 0.8f);
        const float front = BusLength / 2, side = BusWidth / 2;

        b.Add(ModelKit.Box(dark, new(1.6f, 0.4f, 6.4f), 0.1f), new(0, 0.42f, 0));
        b.Add(ModelKit.Box(red, new(BusWidth, 1.0f, 6.9f), 0.32f, 0.12f), new(0, 0.90f, 0));
        b.Add(ModelKit.Box(cream, new(BusWidth + 0.03f, 0.09f, 6.93f), 0.33f, 0.03f), new(0, 1.34f, 0));
        b.Add(ModelKit.Box(glass, new(BusWidth - 0.10f, 0.80f, 6.78f), 0.28f, 0.02f), new(0, 1.74f, 0));
        b.Add(ModelKit.Box(cream, new(BusWidth + 0.04f, 0.46f, 6.96f), 0.34f, 0.22f), new(0, 2.30f, 0));

        // Pillars between the windows, and at the corners.
        for (int i = 1; i < 6; i++) b.Add(ModelKit.Box(red, new(BusWidth - 0.03f, 0.80f, 0.13f), 0.01f), new(0, 1.74f, -front + i * BusLength / 6));
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f })
            b.Rod(red, new(x * (side - 0.17f), 1.3f, z * (front - 0.22f)), new(x * (side - 0.17f), 2.2f, z * (front - 0.22f)), 0.13f, 12);
        b.Add(ModelKit.Box(red, new(0.06f, 0.80f, 0.06f), 0.01f), new(0, 1.74f, front - 0.10f));

        foreach (float z in new[] { -2.15f, 2.15f })
        {
            b.Add(ModelKit.Disc(dark, 0.50f, BusWidth + 0.02f, 0.02f), new(0, 0.62f, z), new(0, 0, 90));
            foreach (float x in new[] { -1f, 1f })
            {
                b.Add(ModelKit.Disc(tyre, 0.42f, 0.28f, 0.08f), new(x * (side - 0.08f), 0.42f, z), new(0, 0, 90));
                b.Add(ModelKit.Disc(cream, 0.25f, 0.30f, 0.04f, 14), new(x * (side - 0.07f), 0.42f, z), new(0, 0, 90));
                b.Add(ModelKit.Disc(steel, 0.09f, 0.34f, 0.03f, 10), new(x * (side - 0.07f), 0.42f, z), new(0, 0, 90));
            }
        }

        // The face: big round lamps, a grille between them and a bumper.
        var lamp = b.Paint(new Color(1f, 0.94f, 0.72f), 0.3f, 1.8f);
        var tail = b.Paint(new Color(1f, 0.16f, 0.10f), 0.4f, 1.2f);
        foreach (float x in new[] { -0.60f, 0.60f })
        {
            b.Add(ModelKit.Disc(steel, 0.21f, 0.12f, 0.04f), new(x, 0.88f, front - 0.04f), new(90, 0, 0));
            b.Add(ModelKit.Disc(lamp, 0.16f, 0.12f, 0.05f), new(x, 0.88f, front - 0.01f), new(90, 0, 0));
            b.Add(ModelKit.Disc(steel, 0.13f, 0.10f, 0.03f), new(x * 1.12f, 0.92f, -front + 0.05f), new(90, 0, 0));
            b.Add(ModelKit.Disc(tail, 0.10f, 0.12f, 0.04f), new(x * 1.12f, 0.92f, -front + 0.04f), new(90, 0, 0));
        }
        b.Add(ModelKit.Box(dark, new(0.62f, 0.34f, 0.08f), 0.03f), new(0, 0.80f, front - 0.03f));
        for (int i = 0; i < 3; i++) b.Add(ModelKit.Box(steel, new(0.56f, 0.035f, 0.10f), 0.01f), new(0, 0.71f + i * 0.09f, front - 0.02f));
        foreach (float z in new[] { -1f, 1f }) b.Add(ModelKit.Box(steel, new(BusWidth + 0.02f, 0.14f, 0.34f), 0.14f, 0.05f), new(0, 0.46f, z * (front - 0.13f)));
        b.Add(ModelKit.Box(cream, new(0.44f, 0.13f, 0.05f), 0.01f), new(0, 0.66f, -front + 0.03f));

        // Where it goes: at the front and back, and along both sides.
        var letters = b.Paint(new Color(1f, 0.86f, 0.42f), 0.6f, 1.2f);
        foreach (float turn in new[] { 0f, 180f })
        {
            var way = Vector3.Back.Rotated(Vector3.Up, Mathf.DegToRad(turn));
            b.Add(ModelKit.Box(dark, new(1.15f, 0.30f, 0.10f), 0.04f), way * (front - 0.01f) + new Vector3(0, 2.28f, 0), new(0, turn, 0));
            b.Add(ModelKit.Text(letters, destination, 0.17f), way * (front + 0.045f) + new Vector3(0, 2.28f, 0), new(0, turn, 0));
        }
        foreach (float x in new[] { -1f, 1f })
            b.Add(ModelKit.Text(cream, destination, 0.30f), new(x * (side + 0.005f), 0.92f, -0.55f), new(0, x * 90, 0));

        // The door, a step below it, and the mirrors.
        b.Add(ModelKit.Box(cream, new(0.10f, 1.80f, 1.06f), 0.02f), new(-side, 1.27f, 0.95f));
        foreach (float z in new[] { 0.70f, 1.20f }) b.Add(ModelKit.Box(glass, new(0.13f, 1.48f, 0.38f), 0.02f), new(-side, 1.28f, z));
        b.Add(ModelKit.Box(steel, new(0.24f, 0.07f, 1.0f), 0.02f), new(-side - 0.02f, 0.36f, 0.95f));
        foreach (float x in new[] { -1f, 1f })
        {
            b.Rod(dark, new(x * (side - 0.1f), 2.0f, front - 0.25f), new(x * (side + 0.18f), 2.0f, front + 0.08f), 0.02f, 6);
            b.Add(ModelKit.Box(dark, new(0.20f, 0.34f, 0.07f), 0.03f), new(x * (side + 0.18f), 1.86f, front + 0.08f));
        }

        if (festive)
        {
            var snow = b.Paint(Snow, 0.9f);
            b.Add(ModelKit.Box(snow, new(1.50f, 0.18f, 6.4f), 0.30f, 0.09f), new(0, 2.53f, 0));
            Wreath(b, new(0, 1.24f, front + 0.01f), 0, 0.21f);
            Wreath(b, new(0, 1.12f, -front - 0.01f), 180, 0.24f);
        }
        return b.Build("Bus");
    }

    /// <summary>A pillar box 0.7 across and 1.95 high, so that it still shows when snowed in. The slot faces +Z.</summary>
    public static Node3D Letterbox(Color? body = null, Color? trim = null, bool snowy = true)
    {
        var b = new ModelBuilder();
        var red = b.Paint(body ?? Red, 0.4f);
        var cream = b.Paint(trim ?? Cream, 0.5f);
        var dark = b.Paint(Dark);
        b.Add(ModelKit.Disc(dark, 0.33f, 0.16f, 0.03f), new(0, 0.08f, 0));
        b.Add(ModelKit.Disc(red, 0.28f, 1.45f, 0.02f, 24), new(0, 0.86f, 0));
        foreach (float y in new[] { 0.22f, 1.50f }) b.Add(ModelKit.Disc(cream, 0.30f, 0.06f, 0.02f, 24), new(0, y, 0));
        b.Add(ModelKit.Disc(red, 0.36f, 0.12f, 0.04f, 24), new(0, 1.60f, 0));
        b.Add(SoftMesh.Loft(red, new Ring[] { new(1.62f, 0.34f, 0.34f), new(1.74f, 0.27f, 0.27f), new(1.82f, 0.13f, 0.13f), new(1.84f, 0.02f, 0.02f) }, 24));

        // The slot under a little hood, and a plate with an envelope.
        b.Add(ModelKit.Box(red, new(0.42f, 0.16f, 0.14f), 0.03f), new(0, 1.34f, 0.24f));
        b.Add(ModelKit.Box(dark, new(0.31f, 0.055f, 0.03f), 0.01f), new(0, 1.33f, 0.305f));
        b.Add(ModelKit.Box(cream, new(0.36f, 0.25f, 0.10f), 0.02f), new(0, 1.08f, 0.245f));
        foreach (float x in new[] { -1f, 1f }) b.Rod(dark, new(x * 0.155f, 1.175f, 0.297f), new(0, 1.07f, 0.297f), 0.012f, 6);
        if (snowy)
            b.Add(SoftMesh.Loft(b.Paint(Snow, 0.9f), new Ring[]
            {
                new(1.68f, 0.33f, 0.33f), new(1.73f, 0.35f, 0.35f), new(1.84f, 0.28f, 0.28f), new(1.93f, 0.13f, 0.13f), new(1.95f, 0.02f, 0.02f),
            }, 24));
        return b.Build("Letterbox");
    }

    /// <summary>A bus stop sign on a post, 2.9 high, readable from +Z and -Z. The origin is at the foot of the post.</summary>
    public static Node3D BusSign(Color? board = null, Color? rim = null, bool snowy = true)
    {
        var b = new ModelBuilder();
        var yellow = b.Paint(board ?? new Color(0.98f, 0.76f, 0.12f), 0.5f);
        var blue = b.Paint(rim ?? new Color(0.13f, 0.25f, 0.50f), 0.5f);
        var cream = b.Paint(Cream);
        b.Rod(blue, Vector3.Zero, new(0, 2.7f, 0), 0.045f, 10);
        b.Add(ModelKit.Box(blue, new(0.74f, 0.07f, 0.82f), 0.12f, 0.02f), new(0, 2.40f, 0), new(90, 0, 0));
        b.Add(ModelKit.Box(yellow, new(0.64f, 0.09f, 0.72f), 0.08f, 0.02f), new(0, 2.40f, 0), new(90, 0, 0));
        b.Add(ModelKit.Box(blue, new(0.40f, 0.52f, 0.05f), 0.03f), new(0, 1.50f, 0));
        b.Add(ModelKit.Box(cream, new(0.34f, 0.46f, 0.07f), 0.02f), new(0, 1.50f, 0));
        foreach (float turn in new[] { 0f, 180f })
        {
            // The front of a little bus.
            void Face(Material paint, float w, float h, float x, float y, float z)
            {
                var at = new Vector3(x, 0, z).Rotated(Vector3.Up, Mathf.DegToRad(turn));
                b.Add(ModelKit.Box(paint, new(w, h, 0.02f), 0.01f), at + new Vector3(0, y, 0), new(0, turn, 0));
            }
            Face(blue, 0.38f, 0.36f, 0, 2.43f, 0.05f);
            Face(yellow, 0.30f, 0.15f, 0, 2.47f, 0.06f);
            foreach (float x in new[] { -0.12f, 0.12f })
            {
                Face(yellow, 0.06f, 0.05f, x, 2.32f, 0.06f);
                Face(blue, 0.08f, 0.09f, x, 2.22f, 0.05f);
            }
            for (int i = 0; i < 4; i++) Face(blue, 0.24f, 0.025f, 0, 1.64f - i * 0.09f, 0.035f);
        }
        if (snowy) b.Add(ModelKit.Box(b.Paint(Snow, 0.9f), new(0.70f, 0.10f, 0.16f), 0.07f, 0.05f), new(0, 2.84f, 0));
        return b.Build("BusSign");
    }

    /// <summary>
    /// A small waiting shelter: 3 wide, 0.95 deep and 2.6 high. It is open to the front (+Z) and at the sides, with a
    /// glass back and a bench.
    /// </summary>
    /// <param name="festive">Snow on the roof and a string of lights along its front edge.</param>
    public static Node3D BusShelter(Color? frame = null, Color? roof = null, bool festive = true)
    {
        var b = new ModelBuilder();
        var green = b.Paint(frame ?? Green, 0.5f);
        var red = b.Paint(roof ?? Red, 0.5f);
        var wood = b.Paint(Wood, 0.8f);
        const float x = 1.40f, z = 0.38f;
        foreach (float sx in new[] { -x, x })
        {
            b.Rod(green, new(sx, 0, -z), new(sx, 2.35f, -z), 0.05f);
            b.Rod(green, new(sx, 0, z), new(sx, 2.35f, z), 0.05f);
            b.Rod(green, new(sx, 2.0f, z), new(sx * 0.82f, 2.32f, z), 0.03f, 6);
        }
        foreach (float y in new[] { 0.30f, 1.15f, 2.05f }) b.Rod(green, new(-x, y, -z), new(x, y, -z), 0.03f, 6);
        b.Rod(green, new(0, 0.30f, -z), new(0, 2.05f, -z), 0.03f, 6);
        b.Add(ModelKit.Box(b.Paint(new Color(0.62f, 0.80f, 0.90f, 0.35f), 0.1f), new(2 * x, 1.75f, 0.02f), 0.005f), new(0, 1.18f, -z));

        b.Add(ModelKit.Box(red, new(3.0f, 0.14f, 0.95f), 0.10f, 0.05f), new(0, 2.40f, 0), new(4, 0, 0));
        b.Add(ModelKit.Box(b.Paint(Cream), new(3.04f, 0.06f, 0.99f), 0.10f, 0.02f), new(0, 2.34f, 0), new(4, 0, 0));
        foreach (float bz in new[] { -0.28f, -0.14f }) b.Add(ModelKit.Box(wood, new(2.1f, 0.05f, 0.12f), 0.02f), new(0, 0.48f, bz));
        foreach (float bx in new[] { -0.8f, 0.8f }) b.Add(ModelKit.Box(green, new(0.06f, 0.46f, 0.22f), 0.02f), new(bx, 0.23f, -0.21f));
        if (festive)
        {
            b.Add(ModelKit.Box(b.Paint(Snow, 0.9f), new(2.86f, 0.18f, 0.84f), 0.14f, 0.09f), new(0, 2.52f, -0.01f), new(4, 0, 0));
            LightString(b, new(-1.45f, 2.27f, 0.54f), new(1.45f, 2.27f, 0.54f), 9);
        }
        return b.Build("BusShelter");
    }

    /// <summary>
    /// What turns a plain wall with an opening into a kiosk: striped awning, name board, counter with goods, lanterns and
    /// wreaths. The origin is on the ground at the outside of the wall, below the middle of the opening, which should reach
    /// from 1.0 to 2.0 above the ground; the wall above it should be 3 high. Up to 1.9 nothing sticks out more than 0.25, so people can stand in front.
    /// </summary>
    /// <param name="opening">Width of the opening.</param>
    public static Node3D KioskFront(float opening = 4f, string name = "KIOSK", Color? stripe = null, Color? board = null)
    {
        var b = new ModelBuilder();
        FitKioskFront(b, opening, 0, name, stripe ?? Red, board ?? Green);
        return b.Build("KioskFront");
    }

    /// <summary>
    /// A free-standing kiosk with a <see cref="KioskFront"/> facing +Z. It is as wide and deep as given, plus the awning
    /// which reaches 0.7 further to the front, and 3.35 high.
    /// </summary>
    public static Node3D Kiosk(float width = 3.2f, float depth = 2f, string name = "KIOSK", Color? walls = null, Color? stripe = null, Color? board = null)
    {
        var b = new ModelBuilder();
        var wood = b.Paint(walls ?? new Color(0.80f, 0.55f, 0.28f), 0.8f);
        var dark = b.Paint(board ?? Green);
        float opening = width - 0.8f;
        b.Add(ModelKit.Box(dark, new(width + 0.06f, 0.18f, depth + 0.06f), 0.03f), new(0, 0.09f, 0));
        b.Add(ModelKit.Box(wood, new(width, 3.0f, depth), 0.05f), new(0, 1.50f, 0));
        for (float x = -width / 2 + 0.25f; x < width / 2; x += 0.5f)
            b.Add(ModelKit.Box(b.Paint((walls ?? new Color(0.80f, 0.55f, 0.28f)).Darkened(0.18f), 0.8f), new(0.03f, 2.9f, depth + 0.02f), 0.005f), new(x, 1.50f, 0));
        b.Add(ModelKit.Box(b.Paint(WarmLight, 0.8f, 0.7f), new(opening, 0.98f, 0.04f), 0.01f), new(0, 1.50f, depth / 2 + 0.01f));
        b.Add(ModelKit.Box(dark, new(width + 0.22f, 0.16f, depth + 0.22f), 0.08f, 0.05f), new(0, 3.08f, 0));
        b.Add(ModelKit.Box(b.Paint(Snow, 0.9f), new(width + 0.10f, 0.24f, depth + 0.10f), 0.16f, 0.10f), new(0, 3.22f, 0));
        FitKioskFront(b, opening, depth / 2, name, stripe ?? Red, board ?? Green);
        return b.Build("Kiosk");
    }

    private static void FitKioskFront(ModelBuilder b, float opening, float wall, string name, Color stripe, Color board)
    {
        var cream = b.Paint(Cream, 0.7f);
        var striped = b.Paint(stripe, 0.7f);
        var wood = b.Paint(Wood, 0.8f);
        var green = b.Paint(board, 0.6f);
        float half = opening / 2;

        b.Add(ModelKit.Box(wood, new(opening + 0.2f, 0.08f, 0.40f), 0.03f), new(0, 1.0f, wall + 0.05f));
        foreach (float x in new[] { -half + 0.2f, half - 0.2f }) b.Rod(wood, new(x, 0.72f, wall), new(x, 0.97f, wall + 0.19f), 0.025f, 6);

        // Goods along the counter: papers, jars of sweets, oranges, and round again.
        var paper = b.Paint(new Color(0.90f, 0.89f, 0.84f), 0.9f);
        var orange = b.Paint(new Color(0.96f, 0.52f, 0.10f), 0.7f);
        var sweets = new[] { new Color(0.90f, 0.30f, 0.45f), new Color(0.25f, 0.62f, 0.70f), new Color(0.95f, 0.76f, 0.22f) };
        int places = Mathf.Max((int)(opening / 0.45f), 1);
        for (int i = 0; i < places; i++)
        {
            float x = (i + 0.5f) * opening / places - half;
            switch (i % 3)
            {
                case 0:
                    b.Add(ModelKit.Box(paper, new(0.26f, 0.12f, 0.20f), 0.01f), new(x, 1.10f, wall + 0.07f), new(0, 8, 0));
                    b.Add(ModelKit.Box(b.Paint(Dark), new(0.20f, 0.13f, 0.04f), 0.01f), new(x, 1.10f, wall + 0.03f), new(0, 8, 0));
                    break;
                case 1:
                    for (int k = 0; k < 2; k++)
                    {
                        float jar = x - 0.09f + k * 0.18f;
                        b.Add(ModelKit.Disc(b.Paint(sweets[(i + k) % sweets.Length], 0.3f), 0.075f, 0.20f, 0.03f, 10), new(jar, 1.14f, wall + 0.07f));
                        b.Add(ModelKit.Disc(b.Paint(Gold, 0.4f), 0.06f, 0.04f, 0.01f, 10), new(jar, 1.26f, wall + 0.07f));
                    }
                    break;
                default:
                    b.Add(ModelKit.Box(wood, new(0.32f, 0.09f, 0.24f), 0.01f, taper: 1.1f), new(x, 1.085f, wall + 0.07f));
                    for (int k = 0; k < 6; k++)
                        b.Add(SoftMesh.Ball(orange, 0.05f, 0.05f, 0.05f, 8), new(x - 0.10f + k % 3 * 0.10f, 1.15f, wall + 0.02f + k / 3 * 0.10f));
                    break;
            }
        }

        // The awning falls from 2.45 at the wall to 2.1 at its front edge, which hangs down in scallops.
        const float reach = 0.70f, drop = 0.35f;
        float width = opening + 0.5f, tilt = Mathf.RadToDeg(Mathf.Atan2(drop, reach));
        int stripes = Mathf.Max((int)(width / 0.35f) | 1, 3);
        for (int i = 0; i < stripes; i++)
        {
            float w = width / stripes, x = (i + 0.5f) * w - width / 2;
            var cloth = i % 2 == 0 ? striped : cream;
            b.Add(ModelKit.Box(cloth, new(w, 0.04f, new Vector2(reach, drop).Length()), 0.005f), new(x, 2.45f - drop / 2, wall + reach / 2), new(tilt, 0, 0));
            b.Add(ModelKit.Disc(cloth, w / 2, 0.035f, 0.01f, 16), new(x, 2.45f - drop, wall + reach), new(90, 0, 0));
        }

        float boardWidth = Mathf.Max(name.Length * 0.24f + 0.4f, 1f);
        b.Add(ModelKit.Box(b.Paint(Gold, 0.4f), new(boardWidth + 0.08f, 0.44f, 0.09f), 0.03f), new(0, 2.70f, wall + 0.05f));
        b.Add(ModelKit.Box(green, new(boardWidth, 0.36f, 0.12f), 0.02f), new(0, 2.70f, wall + 0.05f));
        b.Add(ModelKit.Text(b.Paint(new Color(1f, 0.90f, 0.62f), 0.6f, 0.4f), name, 0.24f), new(0, 2.70f, wall + 0.115f));

        // A lantern and a wreath on either side of the name, clear of any door beside the opening.
        var iron = b.Paint(Dark);
        var glow = b.Paint(new Color(1f, 0.78f, 0.40f), 0.4f, 1.6f);
        foreach (float side in new[] { -1f, 1f })
        {
            float x = side * (boardWidth / 2 + 0.24f);
            b.Add(ModelKit.Box(iron, new(0.18f, 0.05f, 0.18f), 0.02f), new(x, 2.84f, wall + 0.10f));
            b.Add(ModelKit.Disc(glow, 0.07f, 0.22f, 0.03f, 10), new(x, 2.71f, wall + 0.10f));
            b.Add(ModelKit.Box(iron, new(0.16f, 0.04f, 0.16f), 0.02f), new(x, 2.58f, wall + 0.10f));
            Wreath(b, new(x + side * 0.32f, 2.72f, wall + 0.05f), 0, 0.15f);
        }
    }

    /// <summary>A green wreath with berries and a golden bow, hanging on something that faces the given way.</summary>
    private static void Wreath(ModelBuilder b, Vector3 at, float turn, float radius)
    {
        var place = new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad(turn)), at);
        void Part(Mesh mesh, Vector3 offset, Vector3 degrees = default) =>
            b.Place(mesh, place * new Transform3D(Basis.FromEuler(degrees * (Mathf.Pi / 180)), offset));

        Part(ModelKit.Ring(b.Paint(new Color(0.13f, 0.40f, 0.20f), 0.9f), radius, radius * 0.5f), Vector3.Zero, new(90, 0, 0));
        var berry = b.Paint(new Color(0.88f, 0.12f, 0.12f), 0.4f);
        for (int i = 0; i < 5; i++)
        {
            float angle = Mathf.Tau * (i + 0.5f) / 5 - Mathf.Pi / 2;
            Part(SoftMesh.Ball(berry, radius * 0.18f, radius * 0.18f, radius * 0.18f, 8), new(radius * Mathf.Cos(angle), radius * Mathf.Sin(angle), radius * 0.28f));
        }
        foreach (float side in new[] { -1f, 1f })
            Part(ModelKit.Box(b.Paint(Gold, 0.4f), new(radius * 0.55f, radius * 0.34f, radius * 0.2f), radius * 0.08f), new(side * radius * 0.30f, -radius, radius * 0.3f), new(0, 0, side * 20));
    }

    /// <summary>Little warm lamps on a wire that sags between them.</summary>
    private static void LightString(ModelBuilder b, Vector3 from, Vector3 to, int lamps)
    {
        var wire = b.Paint(Dark);
        var colours = new[] { WarmLight, new Color(1f, 0.35f, 0.25f), new Color(0.45f, 0.90f, 0.50f) };
        var before = from;
        for (int i = 1; i <= lamps + 1; i++)
        {
            float t = i / (lamps + 1f);
            var at = from.Lerp(to, t) + Vector3.Down * (0.05f * Mathf.Sin(t * Mathf.Pi) + (i % 2 == 0 ? 0.03f : 0));
            b.Rod(wire, before, at, 0.012f, 4);
            if (i <= lamps) b.Add(SoftMesh.Ball(b.Paint(colours[i % colours.Length], 0.4f, 0.8f), 0.045f, 0.06f, 0.045f, 8), at + Vector3.Down * 0.05f);
            before = at;
        }
    }
}

/// <summary>
/// A walk-behind snow blower for somebody holding <see cref="HeldTools.PushBar"/>: a child of the person's node,
/// with its origin at their feet and its front towards +Z. It takes up 0.65 to 1.7 in front of them and is 0.8 wide;
/// on bare ground the engine is 0.9 high and the chute 1.55.
/// Call <see cref="Ride"/> every frame to let it climb onto the snow ahead; the handles keep to the hands.
/// </summary>
public partial class SnowBlower : Node3D
{
    /// <summary>Where to measure the snow: this far in front of the person.</summary>
    public const float Ahead = 1.15f;
    /// <summary>How deep it eats into the snow before it starts to climb, and how high it can climb.</summary>
    private const float Bite = 0.45f, MaxLift = 0.75f;
    /// <summary>Ends of the push bar, in the space of the person.</summary>
    private static readonly Vector3 Grip = new(0, 0.86f, 0.37f);
    /// <summary>Where the handles meet the machine, in its own space.</summary>
    private static readonly Vector3 Bracket = new(0, 0.50f, -0.22f);
    private static readonly Vector3 Axle = new(0, 0, 1.0f);

    private Node3D _machine = null!, _handles = null!;
    private float _lift;

    public static SnowBlower Create(Color? paint = null, Color? trim = null)
    {
        var blower = new SnowBlower { Name = "Blower" };
        blower._machine = BuildMachine(paint ?? new Color(0.95f, 0.42f, 0.08f), trim ?? new Color(0.95f, 0.90f, 0.78f));
        blower._handles = BuildHandles();
        blower.AddChild(blower._machine);
        blower.AddChild(blower._handles);
        blower.Place();
        return blower;
    }

    /// <summary>Moves on by one frame.</summary>
    /// <param name="snow">Height of the snow <see cref="Ahead"/> of the person, measured from their feet.</param>
    public void Ride(float snow, float dt)
    {
        _lift = Mathf.Lerp(_lift, Mathf.Clamp(snow - Bite, 0, MaxLift), 1 - Mathf.Exp(-7 * dt));
        Place();
    }

    private void Place()
    {
        // Nose up a little while it climbs.
        _machine.Transform = new Transform3D(new Basis(Vector3.Right, -0.10f * _lift / MaxLift), Axle + new Vector3(0, _lift, 0));
        var along = _machine.Transform * Bracket - Grip;
        _handles.Transform = new Transform3D(
            new Basis(new Quaternion(Vector3.Up, along.Normalized())) * Basis.FromScale(new Vector3(1, along.Length(), 1)), Grip);
    }

    /// <summary>Two bars of length 1 upwards, stretched as needed.</summary>
    private static Node3D BuildHandles()
    {
        var b = new ModelBuilder();
        var steel = b.Paint(new Color(0.25f, 0.26f, 0.30f), 0.5f);
        foreach (float x in new[] { -0.24f, 0.24f }) b.Rod(steel, new(x, 0, 0), new(x, 1, 0), 0.02f);
        return b.Build("Handles");
    }

    private static Node3D BuildMachine(Color paint, Color trim)
    {
        var b = new ModelBuilder();
        var orange = b.Paint(paint, 0.45f);
        var cream = b.Paint(trim, 0.5f);
        var dark = b.Paint(new Color(0.14f, 0.14f, 0.17f));
        var steel = b.Paint(new Color(0.62f, 0.65f, 0.70f), 0.35f);
        var red = b.Paint(new Color(0.80f, 0.12f, 0.10f), 0.4f);

        // Tracks with a wheel at each end.
        foreach (float x in new[] { -0.29f, 0.29f })
        {
            b.Add(ModelKit.Box(dark, new(0.28f, 0.15f, 0.66f), 0.13f, 0.03f), new(x, 0.14f, 0), new(0, 0, 90));
            foreach (float z in new[] { -0.19f, 0.19f })
                b.Add(ModelKit.Disc(cream, 0.085f, 0.17f, 0.02f, 12), new(x, 0.14f, z), new(0, 0, 90));
        }

        // Deck, engine with its cover, tank cap and exhaust.
        b.Add(ModelKit.Box(orange, new(0.50f, 0.26f, 0.60f), 0.07f), new(0, 0.40f, -0.02f));
        b.Add(ModelKit.Box(dark, new(0.40f, 0.16f, 0.36f), 0.05f), new(0, 0.60f, -0.08f));
        b.Add(ModelKit.Box(orange, new(0.46f, 0.20f, 0.42f), 0.10f, 0.08f, 0.88f), new(0, 0.76f, -0.08f));
        b.Add(ModelKit.Disc(cream, 0.13f, 0.03f, 0.01f, 16), new(0, 0.865f, -0.08f));
        b.Add(ModelKit.Disc(red, 0.05f, 0.07f, 0.015f, 10), new(0.13f, 0.88f, -0.20f));
        b.Rod(steel, new(0.25f, 0.62f, -0.10f), new(0.25f, 0.62f, 0.12f), 0.055f, 10);
        b.Add(ModelKit.Box(steel, new(0.54f, 0.06f, 0.08f), 0.02f), new(0, Bracket.Y, Bracket.Z));

        // Housing: open to the front, with the auger inside.
        const float back = 0.34f, front = 0.70f;
        b.Add(ModelKit.Box(orange, new(0.80f, 0.50f, 0.05f), 0.02f), new(0, 0.32f, back));
        b.Add(ModelKit.Box(orange, new(0.80f, 0.05f, 0.30f), 0.02f), new(0, 0.565f, back + 0.13f), new(8, 0, 0));
        foreach (float x in new[] { -0.39f, 0.39f })
        {
            b.Add(ModelKit.Box(orange, new(0.54f, 0.04f, front - back), 0.10f, 0.01f), new(x, 0.31f, (front + back) / 2), new(0, 0, 90));
            b.Add(ModelKit.Box(dark, new(0.06f, 0.05f, 0.34f), 0.02f), new(x, 0.03f, (front + back) / 2));
        }
        b.Add(ModelKit.Box(dark, new(0.74f, 0.44f, 0.04f), 0.02f), new(0, 0.32f, back + 0.02f));
        b.Rod(steel, new(-0.38f, 0.27f, back + 0.18f), new(0.38f, 0.27f, back + 0.18f), 0.035f);
        for (int i = 0; i < 6; i++)
        {
            // Blades that lean towards the middle, where the snow has to go.
            float x = -0.30f + i * 0.12f;
            b.Add(ModelKit.Disc(steel, 0.17f, 0.025f, 0.01f, 14), new(x, 0.27f, back + 0.18f), new(0, 0, 90 + (i < 3 ? 22 : -22)));
        }

        // The chute, turned a little to the left, with a flap that throws the snow forwards.
        const float turn = 35;
        var chute = new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad(turn)), new Vector3(0, 0.52f, back + 0.02f));
        b.Place(ModelKit.Disc(dark, 0.16f, 0.08f, 0.02f, 16), chute * new Transform3D(Basis.Identity, new Vector3(0, 0.08f, 0)));
        b.Place(SoftMesh.Loft(orange, new Ring[]
        {
            new(0.08f, 0.14f, 0.14f), new(0.30f, 0.105f, 0.10f), new(0.65f, 0.10f, 0.095f), new(0.82f, 0.11f, 0.10f, 0.02f), new(0.92f, 0.115f, 0.11f, 0.06f),
        }, 14, 4f), chute);
        b.Place(ModelKit.Disc(cream, 0.125f, 0.05f, 0.015f, 16), chute * new Transform3D(Basis.Identity, new Vector3(0, 0.62f, 0)));
        b.Place(ModelKit.Box(orange, new(0.25f, 0.05f, 0.34f), 0.05f, 0.02f), chute * new Transform3D(new Basis(Vector3.Right, 0.45f), new Vector3(0, 0.96f, 0.13f)));
        b.Place(ModelKit.Box(dark, new(0.18f, 0.12f, 0.06f), 0.02f), chute * new Transform3D(new Basis(Vector3.Right, 0.3f), new Vector3(0, 0.86f, 0.16f)));

        // A lamp to see by on winter mornings.
        b.Add(ModelKit.Disc(dark, 0.075f, 0.08f, 0.02f, 14), new(-0.15f, 0.74f, 0.15f), new(90, 0, 0));
        b.Add(ModelKit.Disc(b.Paint(new Color(1f, 0.93f, 0.68f), 0.3f, 1.8f), 0.058f, 0.08f, 0.02f, 14), new(-0.15f, 0.74f, 0.165f), new(90, 0, 0));
        return b.Build("Machine");
    }
}
