using Godot;
using static SteamModel;

/// <summary>
/// Where power leaves the plant. Who uses it is never seen: a shaft goes into a wall, a belt out through a slot, a line off to a pole. Each has a dial with two
/// hands: red for what is wanted out there ("wanted"), black for what it gets ("served"). As long as the black one covers the red, all is well.
/// </summary>
public static partial class SteamProps
{
    private static readonly Color WantedTone = new(0.72f, 0.06f, 0.03f);

    private static SteamModel TwoHands(this SteamModel model, Vector3 at, float radius)
    {
        var red = Part("Wanted", b => b.Add(ModelKit.Box(b.Paint(WantedTone, 0.5f, 0.5f), new(radius * 0.17f, radius * 0.94f, 0.008f), 0.003f, taper: 0.6f), new(0, radius * 0.40f, 0)), at + Vector3.Back * 0.032f);
        var black = Part("Served", b =>
        {
            b.Add(ModelKit.Box(Iron, new(radius * 0.30f, radius * 0.80f, 0.008f), 0.003f, taper: 0.5f), new(0, radius * 0.32f, 0));
            b.Add(ModelKit.Disc(Brass, radius * 0.13f, 0.02f, 0.004f, 16), default, AlongZ);
        }, at + Vector3.Back * 0.044f);
        return model.With(red, (n, s, _) => Point(n, 0.06f + 0.80f * s["wanted"]))
            .With(black, (n, s, t) => Point(n, 0.06f + 0.80f * s["served"] + 0.004f * Mathf.Sin(t * 9) * s["served"]));
    }

    /// <summary>A plate under a dial with the word that says what it counts.</summary>
    private static void Counter(ModelBuilder b, Vector3 at, float radius, string word)
    {
        Dial(b, at, radius, good: -1, red: false);
        b.Add(ModelKit.Box(Iron, new(radius * 2.1f, radius * 0.52f, 0.02f), 0.006f), at + new Vector3(0, -radius * 1.45f, -0.03f));
        b.Add(ModelKit.Text(b.Paint(new(0.92f, 0.74f, 0.40f), 0.5f, 0.3f), word, radius * 0.34f), at + new Vector3(0, -radius * 1.45f, -0.010f));
    }

    /// <summary>How many painted signs there are.</summary>
    public const int Marks = 6;

    /// <summary>What a sign is painted in; the same for the card of that customer. Counted from 1, as "mark" is.</summary>
    public static Color MarkTone(int mark) => MarkTones[Mathf.PosMod(mark - 1, Marks)];

    private static readonly Color[] MarkTones = { new(0.80f, 0.20f, 0.13f), new(0.17f, 0.42f, 0.66f), new(0.90f, 0.66f, 0.16f), new(0.24f, 0.52f, 0.30f), new(0.88f, 0.84f, 0.74f), new(0.55f, 0.30f, 0.55f) };

    /// <summary>
    /// An enamel sign on two irons, by which one tells the outlets apart: "mark" 1 to <see cref="Marks"/> picks its colour, and a shape with it, for those who do not
    /// tell colours apart. With 0 there is none.
    /// </summary>
    private static SteamModel Marked(this SteamModel model, Vector3 at, float size = 1)
    {
        for (int i = 1; i <= Marks; i++)
        {
            int mark = i;
            var sign = Part($"Mark{i}", b =>
            {
                foreach (int s in new[] { -1, 1 }) b.Rod(Iron, new(s * 0.17f, -0.28f, -0.02f), new(s * 0.17f, 0, -0.02f), 0.012f, 6);
                b.Add(ModelKit.Box(Iron, new(0.50f, 0.40f, 0.025f), 0.02f), default);
                b.Add(ModelKit.Box(Stuff.Enamel(MarkTone(mark), 0.25f, 0.2f), new(0.46f, 0.36f, 0.02f), 0.018f), new(0, 0, 0.008f));
                var white = b.Paint(mark == 5 ? new Color(0.10f, 0.10f, 0.12f) : new Color(0.95f, 0.91f, 0.80f), 0.4f, 0.1f);
                const float z = 0.022f;
                // Disc, square, triangle, diamond, cross, two bars.
                switch (mark)
                {
                    case 1: b.Add(ModelKit.Disc(white, 0.11f, 0.012f, 0.002f, 28), new(0, 0, z), AlongZ); break;
                    case 2: b.Add(ModelKit.Box(white, new(0.19f, 0.19f, 0.012f), 0.002f), new(0, 0, z)); break;
                    case 3: b.Place(ModelKit.Turned(white, 3, 0, (0.14f, 0), (0.14f, 0.012f), (0, 0.012f)), new Transform3D(new Basis(Vector3.Back, Mathf.Pi / 2) * new Basis(Vector3.Right, Mathf.Pi / 2), new(0, -0.03f, z - 0.004f))); break; // point up
                    case 4: b.Add(ModelKit.Box(white, new(0.17f, 0.17f, 0.012f), 0.002f), new(0, 0, z), new(0, 0, 45)); break;
                    case 5: foreach (float turn in new[] { 0f, 90f }) b.Add(ModelKit.Box(white, new(0.24f, 0.07f, 0.012f), 0.002f), new(0, 0, z), new(0, 0, turn)); break;
                    default: foreach (float y in new[] { -0.06f, 0.06f }) b.Add(ModelKit.Box(white, new(0.26f, 0.065f, 0.012f), 0.002f), new(0, y, z)); break;
                }
            }, at);
            sign.Scale = Vector3.One * size;
            model.With(sign, (n, s, _) => n.Visible = Mathf.RoundToInt(s["mark"]) == mark);
        }
        return model;
    }

    /// <summary>The sign of a customer on a post of its own, for the place where their goods stand. It is to be shown with "mark".</summary>
    /// <param name="bulbs">With a string of electric bulbs around the sign, as a fair has it.</param>
    public static SteamModel MarkPost(bool bulbs = false)
    {
        var model = new SteamModel { Name = "MarkPost" };
        model.With(Part("Post", b =>
        {
            b.Add(ModelKit.Box(Iron, new(0.30f, 0.05f, 0.30f), 0.015f), new(0, 0.025f, 0));
            b.Rod(Iron, new(0, 0, -0.03f), new(0, 1.96f, -0.03f), 0.03f, 10);
        }));
        // A lantern over the sign, so that it can be read in the dark as well.
        var glass = new StandardMaterial3D { AlbedoColor = new(0.95f, 0.72f, 0.40f), Roughness = 0.4f, EmissionEnabled = true, Emission = new(1f, 0.66f, 0.30f), EmissionEnergyMultiplier = 1.1f };
        model.With(Part("Lantern", b =>
        {
            b.Rod(Iron, new(0, 1.95f, -0.03f), new(0, 2.30f, 0.02f), 0.018f, 8);
            b.Rod(Iron, new(0, 2.30f, 0.02f), new(0, 2.30f, 0.24f), 0.018f, 8);
            b.Add(ModelKit.Turned(Green, 20, 30, (0.04f, 0.10f), (0.15f, 0), (0.14f, 0), (0.03f, 0.08f)), new(0, 2.22f, 0.24f));
            b.Add(SoftMesh.Ball(glass, 0.055f, 0.065f, 0.055f, 14), new(0, 2.20f, 0.24f));
        }));
        model.AddChild(Lamplight.Of(new OmniLight3D { LightColor = new(1f, 0.90f, 0.74f), OmniRange = 1.7f, LightEnergy = 1.7f, LightSpecular = 0.1f, Position = new(0, 2.05f, 0.42f) }, glass));
        if (bulbs)
        {
            var glow = new StandardMaterial3D { AlbedoColor = new(1f, 0.86f, 0.58f), Roughness = 0.4f, EmissionEnabled = true, Emission = new(1f, 0.74f, 0.38f), EmissionEnergyMultiplier = 2.6f };
            model.With(Part("Bulbs", b =>
            {
                const float wide = 0.50f, high = 0.40f;
                b.Add(ModelKit.Box(Brass, new(2 * wide + 0.13f, 2 * high + 0.13f, 0.03f), 0.03f), new(0, 1.60f, -0.012f));
                b.Add(ModelKit.Box(Stuff.Enamel(new(0.20f, 0.022f, 0.022f), 0.35f, 0.3f), new(2 * wide + 0.08f, 2 * high + 0.08f, 0.03f), 0.025f), new(0, 1.60f, -0.004f));
                for (int i = 0; i < 20; i++)
                {
                    // Six along the top and the bottom, four up each side, evenly round the frame.
                    var at = i < 6 ? new Vector2(-wide + 2 * wide * (i + 0.5f) / 6, high) : i < 10 ? new(wide, high - 2 * high * (i - 5.5f) / 4)
                        : i < 16 ? new(wide - 2 * wide * (i - 9.5f) / 6, -high) : new(-wide, -high + 2 * high * (i - 15.5f) / 4);
                    b.Add(SoftMesh.Ball(glow, 0.038f, 0.038f, 0.038f, 8), new(at.X, 1.60f + at.Y, 0.035f));
                }
            }));
            model.AddChild(Lamplight.Of(new OmniLight3D { LightColor = new(1f, 0.80f, 0.50f), OmniRange = 3.2f, LightEnergy = 1.3f, LightSpecular = 0.2f, Position = new(0.2f, 1.6f, 0.7f) }, glow));
        }
        return model.Marked(new(0, 1.60f, 0), 1.7f);
    }

    /// <summary>The sign of a customer alone, for a wall that faces +Z, about half a metre wide times <paramref name="size"/>.</summary>
    /// <param name="lamp">With a lamp over it that is lit in the evening.</param>
    public static SteamModel MarkSign(int mark, float size, bool lamp = false)
    {
        var model = new SteamModel { Name = "MarkSign" }.Marked(default, size);
        var signs = new SteamSigns();
        signs["mark"] = mark;
        model.Show(signs, 0);
        if (!lamp) return model;
        // A lamp on a bent arm over it, white enough that blue and green shine as well as red.
        float high = 0.20f * size;
        var glass = new StandardMaterial3D { AlbedoColor = new(0.95f, 0.80f, 0.55f), Roughness = 0.4f, EmissionEnabled = true, Emission = new(1f, 0.80f, 0.50f), EmissionEnergyMultiplier = 1.6f };
        model.With(Part("Lamp", b =>
        {
            b.Rod(Iron, new(0, high, 0), new(0, high + 0.52f, 0.08f), 0.022f, 8);
            b.Rod(Iron, new(0, high + 0.52f, 0.08f), new(0, high + 0.54f, 0.44f), 0.022f, 8);
            b.Add(ModelKit.Turned(Green, 20, 30, (0.05f, 0.14f), (0.22f, 0), (0.20f, 0), (0.04f, 0.11f)), new(0, high + 0.40f, 0.44f));
            b.Add(SoftMesh.Ball(glass, 0.08f, 0.08f, 0.08f, 12), new(0, high + 0.39f, 0.44f));
        }));
        model.AddChild(Lamplight.Of(new OmniLight3D { LightColor = new(1f, 0.91f, 0.76f), OmniRange = 2.6f, LightEnergy = 1.8f, LightSpecular = 0.1f, Position = new(0, high + 0.12f, 0.75f) }, glass));
        return model;
    }

    /// <summary>
    /// Two globes of opal glass by which one sees from afar how a customer is served: bright and steady while they get what they want, a dull ember that flickers
    /// while they get too little, dark while they want nothing. "wanted" and "served" as for <see cref="TwoHands"/>.
    /// </summary>
    private static SteamModel Globes(this SteamModel model, params Vector3[] at)
    {
        var glass = new StandardMaterial3D { Roughness = 0.35f, EmissionEnabled = true };
        var light = new OmniLight3D { LightColor = new(1f, 0.76f, 0.42f), OmniRange = 3.0f, LightSpecular = 0.2f, Position = at[0].Lerp(at[^1], 0.5f) + new Vector3(0, 0, 0.45f) };
        model.AddChild(light);
        float glow = 0;
        return model.With(Part("Globes", b =>
        {
            foreach (var p in at)
            {
                b.Add(ModelKit.Turned(Brass, 16, 30, (0.05f, 0), (0.075f, 0.02f), (0.045f, 0.06f), (0.055f, 0.10f)), p);
                b.Add(SoftMesh.Ball(glass, 0.125f, 0.125f, 0.125f, 20), p + Vector3.Up * 0.21f);
                b.Add(ModelKit.Turned(Brass, 12, 30, (0.035f, 0), (0.02f, 0.05f), (0, 0.06f)), p + Vector3.Up * 0.325f);
            }
        }), (_, s, t) =>
        {
            float wanted = s["wanted"], share = wanted < 0.02f ? 0 : Mathf.Clamp(s["served"] / wanted, 0, 1);
            // Full from nineteen parts in twenty on, as they are content from there; below it falls off fast, so that one sees it.
            float goal = wanted < 0.02f ? 0 : share >= 0.94f ? 1 : 0.08f + 0.22f * share + 0.05f * Mathf.Sin(t * 11) * Mathf.Sin(t * 2.3f);
            glow = Mathf.Lerp(glow, goal, 0.08f);
            var hue = new Color(0.85f, 0.22f, 0.06f).Lerp(new(1f, 0.78f, 0.42f), Mathf.Clamp(glow * 1.3f, 0, 1));
            glass.AlbedoColor = new Color(0.17f, 0.15f, 0.125f).Lerp(hue, Mathf.Clamp(glow * 1.6f, 0, 1));
            (glass.Emission, glass.EmissionEnergyMultiplier) = (hue, 1.5f * glow);
            (light.Visible, light.LightEnergy) = (glow > 0.4f, 1.5f * glow);
        });
    }

    /// <summary>
    /// A shaft that goes out through a wall, on one cell and two high: it comes at -X at half a metre and runs over a bearing into an iron box in a pier of brick.
    /// </summary>
    public static SteamModel ShaftOut()
    {
        var model = new SteamModel { Name = "ShaftOut" };
        const float axis = 0.5f, face = 0.02f;
        model.With(Part("Body", b =>
        {
            b.Add(ModelKit.Box(Bricks, new(0.46f, 1.86f, 0.92f), 0.01f), new(0.26f, 0.93f, 0));
            b.Add(ModelKit.Box(Stone, new(0.52f, 0.12f, 0.98f), 0.02f), new(0.24f, 0.06f, 0));
            b.Add(ModelKit.Box(Stone, new(0.52f, 0.12f, 0.98f), 0.02f), new(0.24f, 1.92f, 0));
            // The box in the wall: a round mouth with a dark hole behind it.
            b.Add(ModelKit.Disc(Green, 0.34f, 0.07f, 0.02f, 40), new(face, axis, 0), AlongX);
            b.Add(Hoop(Brass, 0.27f, 0.20f, 0.05f, 40), new(face - 0.035f, axis, 0), AlongX);
            b.Add(ModelKit.Disc(b.Paint(new(0.006f, 0.005f, 0.005f), 1), 0.21f, 0.012f, 0.002f, 32), new(face - 0.036f, axis, 0), AlongX);
            Studs(b, Brass, new(face - 0.035f, axis, 0), Vector3.Left, 0.305f, 10, 0.018f);
            // The bearing before it.
            b.Add(ModelKit.Box(Green, new(0.16f, axis - 0.06f, 0.36f), 0.03f, taper: 0.7f), new(-0.17f, (axis - 0.06f) / 2, 0));
            b.Add(ModelKit.Disc(Brass, 0.105f, 0.17f, 0.012f, 24), new(-0.17f, axis, 0), AlongX);
            Oiler(b, new(-0.17f, axis + 0.10f, 0));
        }));
        model.With(Part("Wheel", b =>
        {
            b.Rod(Steel, new(-0.56f, 0, 0), new(face, 0, 0), 0.058f, 18);
            foreach (float x in new[] { -0.42f, -0.36f }) b.Add(ModelKit.Disc(Red, 0.17f, 0.045f, 0.01f, 28), new(x, 0, 0), AlongX);
            for (int i = 0; i < 6; i++) b.Add(ModelKit.Disc(Brass, 0.022f, 0.15f, 0.005f, 6), new Vector3(-0.39f, 0, 0) + Vector3.Up.Rotated(Vector3.Right, i * Mathf.Tau / 6) * 0.12f, AlongX);
            // By a key on the shaft one sees it turn in the mouth.
            b.Add(ModelKit.Box(Brass, new(0.10f, 0.03f, 0.03f), 0.005f), new(-0.05f, 0.065f, 0));
        }, new(0, axis, 0)), (n, s, _) => n.Rotation = new(s.Turn, 0, 0));
        // In the colour of its sign: the coupling, the rim of the mouth and a strip up the pillar, so that one can follow with the eye which piece of shaft goes to whom.
        for (int i = 1; i <= Marks; i++)
        {
            int mark = i;
            var tone = Stuff.Enamel(MarkTone(mark), 0.25f, 0.2f);
            model.With(Part($"Line{mark}", b =>
            {
                b.Add(Hoop(tone, 0.345f, 0.275f, 0.09f, 40), new(face - 0.01f, axis, 0), AlongX);
                b.Add(ModelKit.Box(tone, new(0.03f, 1.02f, 0.26f), 0.008f), new(face + 0.005f, 1.35f, 0));
            }), (n, s, _) => n.Visible = Mathf.RoundToInt(s["mark"]) == mark);
            model.With(Part($"Coupling{mark}", b => { foreach (float x in new[] { -0.42f, -0.36f }) b.Add(ModelKit.Disc(tone, 0.20f, 0.05f, 0.01f, 28), new(x, 0, 0), AlongX); }, new(0, axis, 0)),
                (n, s, _) => (n.Visible, n.Rotation) = (Mathf.RoundToInt(s["mark"]) == mark, new(s.Turn, 0, 0)));
        }
        // Dial and sign look the way the shaft comes from, for from there one sees the outlet, whichever way it is turned.
        var front = new SteamModel { Name = "Front", RotationDegrees = new(0, -90, 0) };
        front.With(Part("Dial", b => Dial(b, new(0, 1.34f, 0.02f), 0.23f, good: -1, red: false))).TwoHands(new(0, 1.34f, 0.02f), 0.23f).Marked(new(0, 2.68f, -0.14f), 1.6f).Globes(new(-0.38f, 1.97f, -0.16f), new(0.38f, 1.97f, -0.16f));
        return model.Also(front).Bearing(new(-0.17f, axis, 0), 0.105f, 0.17f);
    }

    /// <summary>
    /// A broad belt that runs out through a slot in a wall, on two cells by two and three high. The shaft comes at -X at half a metre in the front row; the wall is at
    /// the back. With "slipping_belt" it flaps.
    /// </summary>
    public static SteamModel BeltOut()
    {
        var model = new SteamModel { Name = "BeltOut" };
        const float axis = 0.5f, row = 0.5f, pulley = 0.43f, wall = -0.70f, wide = 0.46f, x = 0.10f;
        Vector3 far = new(x, 2.55f, -1.55f);
        model.With(Part("Body", b =>
        {
            // The wall around its slot, in four pieces, so that one looks into the dark behind.
            const float low = 1.42f, high = 2.62f, half = 0.44f;
            float back = wall - 0.15f;
            b.Add(ModelKit.Box(Bricks, new(1.96f, low, 0.30f), 0.01f), new(0, low / 2, back));
            b.Add(ModelKit.Box(Bricks, new(1.96f, 2.86f - high, 0.30f), 0.01f), new(0, (2.86f + high) / 2, back));
            foreach (int s in new[] { -1, 1 })
            {
                float inner = x + s * half, outer = s * 0.98f;
                b.Add(ModelKit.Box(Bricks, new(Mathf.Abs(outer - inner), high - low, 0.30f), 0.01f), new((inner + outer) / 2, (low + high) / 2, back));
                b.Add(ModelKit.Box(Green, new(0.09f, high - low + 0.18f, 0.10f), 0.015f), new(inner, (low + high) / 2, wall));
            }
            foreach (float y in new[] { low, high }) b.Add(ModelKit.Box(Green, new(2 * half + 0.18f, 0.09f, 0.10f), 0.015f), new(x, y, wall));
            foreach (int s in new[] { -1, 1 }) foreach (float y in new[] { low, high }) b.Add(ModelKit.Disc(Brass, 0.04f, 0.04f, 0.01f, 12), new(x + s * half, y, wall + 0.055f), AlongZ);
            b.Add(ModelKit.Box(b.Paint(new(0.005f, 0.004f, 0.004f), 1), new(2 * half, high - low, 0.02f), 0.002f), new(x, (low + high) / 2, wall - 0.28f));
            b.Add(ModelKit.Box(Stone, new(2f, 0.14f, 0.40f), 0.02f), new(0, 2.92f, back));
            Sunburst(b, new(x, high + 0.10f, wall + 0.02f), 0.16f);
            Steps(b, Stone, new(0, 0, row), new(1.94f, 0.08f, 0.94f), 1, 0.02f);
            foreach (float at in new[] { x - 0.48f, x + 0.48f })
            {
                b.Add(ModelKit.Box(Green, new(0.16f, axis - 0.10f, 0.40f), 0.03f, taper: 0.7f), new(at, (axis + 0.02f) / 2, row));
                b.Add(ModelKit.Disc(Brass, 0.105f, 0.17f, 0.012f, 24), new(at, axis, row), AlongX);
                Oiler(b, new(at, axis + 0.10f, row));
            }
            Counter(b, new(-0.68f, 2.02f, wall + 0.04f), 0.21f, "BELT");
        }));
        model.With(Part("Wheel", b =>
        {
            b.Rod(Steel, new(-1.5f, 0, 0), new(x + 0.62f, 0, 0), 0.058f, 18);
            b.Rod(Brass, new(-1.05f, 0, 0), new(-0.97f, 0, 0), 0.09f, 20);
            // A pulley with a crowned face; its spokes show at both sides of the belt.
            b.Add(Hoop(Red, pulley, pulley - 0.05f, wide + 0.05f, 48), new(x, 0, 0), AlongX);
            foreach (int s in new[] { -1, 1 })
                for (int i = 0; i < 6; i++) b.Rod(Red, new(x + s * 0.15f, 0, 0), new Vector3(x + s * 0.15f, 0, 0) + Vector3.Up.Rotated(Vector3.Right, i * Mathf.Tau / 6) * (pulley - 0.03f), 0.028f, 8);
            b.Rod(Brass, new(x - 0.27f, 0, 0), new(x + 0.27f, 0, 0), 0.085f, 20);
        }, new(0, axis, row)), (n, s, _) => n.Rotation = new(s.Turn, 0, 0));
        var belt = Belt(new(x, axis, row), pulley, far, pulley, wide, until: wall - 0.20f);
        return model.Also(belt).TwoHands(new(-0.68f, 2.02f, wall + 0.04f), 0.21f).Marked(new(-0.62f, 3.24f, wall)).Bearing(new(x - 0.48f, axis, row), 0.105f, 0.17f);
    }

    /// <summary>
    /// A switchboard on two cells by one, two high: marble in an iron frame, brass instruments, knife switches. The cable comes in the first cell at the floor; three
    /// wires leave from <see cref="LineLeaves"/> and go on to a <see cref="PowerPole"/>. Its two lamps burn as brightly as the line is fed.
    /// </summary>
    public static SteamModel LineOut()
    {
        var model = new SteamModel { Name = "LineOut" };
        const float front = 0.10f;
        model.With(Part("Body", b =>
        {
            var marble = Stuff.Of(Laid.Plaster, new(0.34f, 0.32f, 0.30f), new(0.20f, 0.185f, 0.17f), 0.05f);
            b.Add(ModelKit.Box(Iron, new(1.94f, 0.12f, 0.70f), 0.02f), new(0, 0.06f, 0));
            foreach (float x in new[] { -0.94f, 0, 0.94f })
            {
                b.Add(ModelKit.Box(Iron, new(0.07f, 1.86f, 0.09f), 0.01f), new(x, 0.95f, 0.03f));
                b.Rod(Iron, new(x, 1.5f, 0), new(x, 0.12f, -0.30f), 0.02f, 8);
            }
            foreach (int s in new[] { -1, 1 }) b.Add(ModelKit.Box(marble, new(0.86f, 1.62f, 0.05f), 0.01f), new(s * 0.47f, 0.99f, 0.06f));
            b.Add(ModelKit.Box(Iron, new(1.96f, 0.10f, 0.12f), 0.02f), new(0, 1.86f, 0.03f));
            Sunburst(b, new(0, 1.90f, 0.09f), 0.17f);
            Counter(b, new(-0.47f, 1.42f, front + 0.03f), 0.23f, "LINE");
            // Two smaller instruments that only belong there.
            foreach (float x in new[] { 0.28f, 0.66f }) Dial(b, new(x, 1.52f, front + 0.03f), 0.125f, good: 0.60f);
            // Copper bars and three knife switches, shut.
            foreach (float y in new[] { 1.22f, 0.62f }) b.Add(ModelKit.Box(Copper, new(0.62f, 0.035f, 0.02f), 0.004f), new(0.47f, y, front));
            for (int i = 0; i < 3; i++)
            {
                float x = 0.25f + 0.22f * i;
                foreach (float y in new[] { 1.10f, 0.74f }) b.Add(ModelKit.Box(Copper, new(0.05f, 0.07f, 0.09f), 0.006f), new(x, y, front + 0.02f));
                b.Add(ModelKit.Box(Copper, new(0.022f, 0.42f, 0.05f), 0.004f), new(x, 0.92f, front + 0.05f));
                b.Rod(Copper, new(x, 1.13f, front), new(x, 1.22f, front), 0.012f, 6);
                b.Rod(Copper, new(x, 0.71f, front), new(x, 0.62f, front), 0.012f, 6);
                b.Rod(Iron, new(x, 0.96f, front + 0.07f), new(x, 0.96f, front + 0.20f), 0.018f, 8);
                b.Add(SoftMesh.Ball(Red, 0.035f, 0.035f, 0.035f, 12), new(x, 0.96f, front + 0.21f));
            }
            Handwheel(b, new(-0.47f, 0.66f, front + 0.09f), AlongZ, 0.15f);
            b.Rod(Brass, new(-0.47f, 0.66f, front), new(-0.47f, 0.66f, front + 0.09f), 0.03f, 10);
            // Insulators on top.
            foreach (var at in LineLeaves) Insulator(b, at - Vector3.Up * 0.17f);
            foreach (float x in new[] { -0.80f, 0.80f }) b.Rod(Brass, new(x, 1.90f, 0.05f), new(x, 1.97f, 0.05f), 0.04f, 12);
        }));
        var glass = new StandardMaterial3D { AlbedoColor = new(1f, 0.80f, 0.50f), Roughness = 0.3f, EmissionEnabled = true, Emission = new(1f, 0.68f, 0.32f) };
        model.With(Part("Bulbs", b => { foreach (float x in new[] { -0.80f, 0.80f }) b.Add(SoftMesh.Ball(glass, 0.055f, 0.075f, 0.055f, 16), new(x, 2.04f, 0.05f)); }));
        var light = new OmniLight3D { Position = new(0, 1.9f, 0.7f), LightColor = new(1f, 0.68f, 0.36f), OmniRange = 3.2f, LightSpecular = 0.4f };
        model.With(light, (n, s, t) =>
        {
            // A line that gets too little makes them dim and restless.
            float served = s["served"], lack = Mathf.Clamp(s["wanted"] - served, 0, 1), burns = served * (1 - 0.35f * lack * (0.5f + 0.5f * Mathf.Sin(t * 13)));
            glass.EmissionEnergyMultiplier = 0.05f + 3.0f * burns;
            light.LightEnergy = 0.9f * burns;
        });
        foreach (float x in new[] { 0.28f, 0.66f }) model.With(Needle(new(x, 1.52f, front + 0.055f), 0.105f), (n, s, t) => Point(n, 0.62f * s["served"] + 0.004f * Mathf.Sin(t * 8 + x)));
        return model.TwoHands(new(-0.47f, 1.42f, front + 0.03f), 0.23f).Marked(new(-0.47f, 2.17f, 0.10f));
    }

    /// <summary>Where the three wires leave a <see cref="LineOut"/>, seen from its middle.</summary>
    public static readonly Vector3[] LineLeaves = { new(-0.40f, 2.10f, -0.02f), new(0, 2.10f, -0.02f), new(0.40f, 2.10f, -0.02f) };

    /// <summary>Where the three wires hang on a <see cref="PowerPole"/>, seen from its foot.</summary>
    public static readonly Vector3[] PoleHolds = { new(-0.62f, 5.32f, 0), new(0, 5.72f, 0), new(0.62f, 5.32f, 0) };

    private static void Insulator(ModelBuilder b, Vector3 at)
    {
        b.Rod(Iron, at, at + Vector3.Up * 0.07f, 0.018f, 8);
        Turned(b, b.Paint(new(0.62f, 0.60f, 0.55f), 0.12f), at, default, 18, (0.02f, 0.03f), (0.065f, 0.04f), (0.055f, 0.08f), (0.035f, 0.09f), (0.055f, 0.11f), (0.045f, 0.15f), (0.025f, 0.16f), (0.03f, 0.18f), (0, 0.19f));
    }

    /// <summary>A pole of timber with a crossbar for three wires, 5.8 m high. Its bar lies along X, so the line runs along Z.</summary>
    public static Node3D PowerPole() => Part("PowerPole", b =>
    {
        var wood = Stuff.Of(Laid.Boards, new(0.20f, 0.125f, 0.075f), new(0.09f, 0.055f, 0.03f), 0.9f);
        b.Add(ModelKit.Turned(wood, 14, 30, (0.15f, 0), (0.095f, 5.45f), (0.03f, 5.55f), (0, 5.55f)), default);
        b.Add(ModelKit.Box(wood, new(1.5f, 0.11f, 0.10f), 0.01f), new(0, 5.08f, 0.10f));
        foreach (int s in new[] { -1, 1 }) b.Rod(Iron, new(s * 0.52f, 5.05f, 0.10f), new(0, 4.55f, 0.10f), 0.018f, 6);
        foreach (var at in PoleHolds) Insulator(b, at - Vector3.Up * 0.17f);
        foreach (int s in new[] { -1, 1 }) b.Rod(Iron, new(s * 0.62f, 5.08f, 0.10f), new(s * 0.62f, 5.16f, 0), 0.018f, 6);
        for (int i = 0; i < 9; i++) b.Rod(Iron, new(i % 2 == 0 ? -0.24f : 0, 1.9f + 0.32f * i, 0), new(i % 2 == 0 ? 0 : 0.24f, 1.9f + 0.32f * i, 0), 0.014f, 6); // to climb
        b.Rod(Iron, new(0, 0.6f, 0.14f), new(0, 1.5f, 0.12f), 0.03f, 8);
    });

    /// <summary>Wires from some points to as many others, each hanging through by <paramref name="sag"/> metres.</summary>
    public static Node3D Wires(Vector3[] from, Vector3[] to, float sag = 0.35f) => Part("Wires", b =>
    {
        const int pieces = 14;
        for (int w = 0; w < from.Length; w++)
        {
            Vector3 At(int i) { float u = i / (float)pieces; return from[w].Lerp(to[w], u) - Vector3.Up * sag * 4 * u * (1 - u); }
            for (int i = 0; i < pieces; i++) b.Rod(Iron, At(i), At(i + 1), 0.014f, 5);
        }
    });
}
