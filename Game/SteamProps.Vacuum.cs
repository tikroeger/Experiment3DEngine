using Godot;
using static SteamModel;

/// <summary>What works with a vacuum, about 1890 to 1910. All of it one cell high, since the wide pipe of the spent steam goes on in the cell above.</summary>
public static partial class SteamProps
{
    /// <summary>The mouth for an exhaust pipe at the top of a machine's first cell.</summary>
    private static void ExhaustMouth(ModelBuilder b, Vector3 at, float from)
    {
        b.Rod(Green, at with { Y = from }, at with { Y = 0.97f }, 0.24f, 28);
        // Painted and open: a flat lid of brass would throw the light of every lamp into one's eyes.
        b.Rod(Green, at with { Y = 0.93f }, at with { Y = 0.985f }, 0.36f, 32);
        b.Add(Hoop(Brass, 0.365f, 0.33f, 0.02f, 32), at with { Y = 0.955f });
        b.Add(ModelKit.Disc(b.Paint(new(0.01f, 0.01f, 0.01f), 1), 0.23f, 0.012f, 0.002f, 28), at with { Y = 0.985f });
        Studs(b, Brass, at with { Y = 0.985f }, Vector3.Up, 0.29f, 12, 0.016f);
    }

    /// <summary>
    /// A quick engine in a closed case on two cells by one: steam in at -X, the shaft with a small heavy wheel at +X, the spent steam up out of the first
    /// cell. Its rods show between case and cylinders.
    /// </summary>
    public static SteamModel CondensingEngine()
    {
        var model = new SteamModel { Name = "CondensingEngine" };
        model.With(Part("Body", b =>
        {
            Steps(b, Stone, default, new(1.96f, 0.12f, 0.94f), 2, 0.03f);
            b.Add(ModelKit.Box(Red, new(1.24f, 0.50f, 0.56f), 0.05f), new(-0.30f, 0.37f, 0));
            foreach (float x in new[] { -0.62f, -0.02f })
            {
                b.Add(ModelKit.Box(Red, new(0.44f, 0.32f, 0.06f), 0.03f), new(x, 0.37f, 0.29f));
                b.Add(ModelKit.Turned(Brass, 24, 20, (0.10f, 0), (0.10f, 0.02f), (0.03f, 0.045f), (0, 0.045f)), new(x, 0.37f, 0.32f), AlongZ);
                foreach (int s in new[] { -1, 1 }) foreach (int k in new[] { -1, 1 }) b.Add(ModelKit.Disc(Brass, 0.016f, 0.03f, 0.005f, 6), new(x + s * 0.18f, 0.37f + k * 0.12f, 0.325f), AlongZ);
            }
            // The small cylinder stands free on short stays; the large one lies under the mouth of the exhaust.
            Turned(b, Wood, new(-0.02f, 0.72f, 0), default, 32, (0.17f, 0), (0.17f, 0.20f));
            foreach (float y in new[] { 0.75f, 0.89f }) b.Add(Hoop(Brass, 0.178f, 0.14f, 0.025f, 32), new(-0.02f, y, 0));
            Turned(b, Steel, new(-0.02f, 0.92f, 0), default, 32, (0.19f, 0), (0.19f, 0.03f), (0.06f, 0.06f), (0, 0.06f));
            for (int i = 0; i < 4; i++)
            {
                var way = Vector3.Right.Rotated(Vector3.Up, Mathf.Pi / 4 + i * Mathf.Pi / 2) * 0.14f;
                b.Rod(Steel, way + new Vector3(-0.02f, 0.60f, 0), way + new Vector3(-0.02f, 0.73f, 0), 0.016f, 8);
            }
            Turned(b, Wood, new(-0.5f, 0.62f, 0), default, 36, (0.27f, 0), (0.27f, 0.16f));
            b.Add(Hoop(Brass, 0.278f, 0.24f, 0.03f, 36), new(-0.5f, 0.70f, 0));
            ExhaustMouth(b, new(-0.5f, 0, 0), 0.76f);
            Pipe(b, Copper, 0.07f, new(-1f, 0.5f, 0), new(-0.96f, 0.5f, 0), new(-0.96f, 0.5f, -0.38f), new(-0.02f, 0.5f, -0.38f), new(-0.02f, 0.80f, -0.38f), new(-0.02f, 0.80f, -0.16f));
            b.Add(ModelKit.Box(Red, new(0.12f, 0.42f, 0.30f), 0.02f, taper: 0.75f), new(0.88f, 0.32f, 0));
            b.Add(ModelKit.Disc(Brass, 0.10f, 0.14f, 0.012f, 20), new(0.88f, 0.5f, 0), AlongX);
            Oiler(b, new(0.88f, 0.60f, 0));
            Dial(b, new(-0.32f, 0.80f, 0.27f), 0.075f);
        }));
        model.With(Needle(new(-0.32f, 0.80f, 0.29f), 0.062f), (n, s, t) => Point(n, s.Pressure + 0.004f * Mathf.Sin(t * 9)));
        model.With(Part("Wheel", b =>
        {
            b.Rod(Steel, new(0.30f, 0, 0), new(1f, 0, 0), 0.05f, 16);
            Flywheel(b, 0.58f, 0.44f, 0.16f, 6);
        }, new(0, 0.5f, 0)), (n, s, _) => n.Rotation = new(s.Turn, 0, 0));
        model.With(Part("Rod", b => b.Rod(Steel, new(0, -0.10f, 0), new(0, 0.12f, 0), 0.03f, 12)), (n, s, _) => n.Position = new(-0.02f, 0.66f + 0.045f * Mathf.Cos(s.Turn) + s.Tremble * 0.4f, 0));
        return model.Bearing(new(0.88f, 0.5f, 0), 0.10f, 0.14f).Gland(new(-0.02f, 0.68f, 0.16f));
    }

    /// <summary>
    /// A turbine on three cells by one: its case grows in steps from the narrow end, where the steam goes in, to the wide one under the exhaust. Steam comes at -X
    /// in a pipe along its side, the shaft leaves at +X; nothing on it moves but the coupling, so one has to listen.
    /// </summary>
    public static SteamModel CondensingTurbine()
    {
        var model = new SteamModel { Name = "CondensingTurbine" };
        model.With(Part("Body", b =>
        {
            Steps(b, Stone, default, new(2.96f, 0.14f, 0.94f), 2, 0.03f);
            var case_ = Stuff.Enamel(new(0.12f, 0.115f, 0.11f), 0.34f, 0.3f);
            // From the wide end on the left to the narrow one.
            Turned(b, case_, new(-1.0f, 0.5f, 0), new(0, 0, -90), 48, (0, -0.40f), (0.30f, -0.40f), (0.40f, -0.30f), (0.40f, 0.36f), (0.33f, 0.40f), (0.33f, 0.90f), (0.26f, 0.94f), (0.26f, 1.44f), (0.17f, 1.50f), (0.17f, 1.62f), (0, 1.62f));
            foreach (var (x, r) in new[] { (-1.22f, 0.40f), (-0.68f, 0.40f), (-0.34f, 0.33f), (0.20f, 0.26f) }) b.Add(Hoop(Brass, r + 0.012f, r - 0.03f, 0.035f), new(x, 0.5f, 0), AlongX);
            // The two halves of the case are bolted together along its middle.
            foreach (int s in new[] { -1, 1 })
                foreach (var (from, to, r) in new[] { (-1.30f, -0.66f, 0.40f), (-0.60f, -0.12f, 0.33f), (-0.06f, 0.42f, 0.26f) })
                {
                    b.Add(ModelKit.Box(case_, new(to - from, 0.07f, 0.08f), 0.01f), new((from + to) / 2, 0.5f, s * (r + 0.03f)));
                    for (float x = from + 0.08f; x < to; x += 0.13f) b.Add(ModelKit.Disc(Brass, 0.018f, 0.10f, 0.006f, 6), new(x, 0.5f, s * (r + 0.045f)));
                }
            foreach (float x in new[] { -1.0f, 0.1f }) b.Add(ModelKit.Box(case_, new(0.26f, 0.22f, 0.56f), 0.02f), new(x, 0.21f, 0));
            ExhaustMouth(b, new(-1.0f, 0, 0), 0.82f);
            Pipe(b, Copper, 0.07f, new(-1.5f, 0.5f, 0), new(-1.46f, 0.5f, 0), new(-1.46f, 0.24f, 0), new(-1.46f, 0.24f, 0.42f), new(0.30f, 0.24f, 0.42f), new(0.30f, 0.5f, 0.42f), new(0.30f, 0.5f, 0.24f));
            // Bearings, and between them the governor's case with the dial.
            foreach (float x in new[] { 0.72f, 1.36f })
            {
                b.Add(ModelKit.Box(Green, new(0.20f, 0.44f, 0.36f), 0.03f, taper: 0.8f), new(x, 0.33f, 0));
                b.Add(ModelKit.Disc(Brass, 0.12f, 0.22f, 0.012f, 24), new(x, 0.5f, 0), AlongX);
                Oiler(b, new(x, 0.62f, 0));
            }
            b.Rod(Green, new(0.10f, 0.72f, 0), new(0.10f, 0.86f, 0), 0.05f, 12);
            Dial(b, new(0.10f, 0.88f, 0.04f), 0.10f);
        }));
        model.With(Needle(new(0.10f, 0.88f, 0.065f), 0.085f), (n, s, t) => Point(n, s.Pressure + 0.004f * Mathf.Sin(t * 9)));
        model.With(Part("Wheel", b =>
        {
            b.Rod(Steel, new(0.55f, 0, 0), new(1.5f, 0, 0), 0.05f, 16);
            foreach (float x in new[] { 1.0f, 1.08f }) b.Add(ModelKit.Disc(Red, 0.17f, 0.06f, 0.012f, 28), new(x, 0, 0), AlongX);
            for (int i = 0; i < 6; i++) b.Add(ModelKit.Disc(Brass, 0.022f, 0.20f, 0.006f, 6), new Vector3(1.04f, 0, 0) + Vector3.Up.Rotated(Vector3.Right, i * Mathf.Tau / 6) * 0.12f, AlongX);
        }, new(0, 0.5f, 0)), (n, s, _) => n.Rotation = new(s.Turn, 0, 0));
        return model.Bearing(new(0.72f, 0.5f, 0), 0.12f, 0.22f).Gland(new(0.58f, 0.62f, 0));
    }

    /// <summary>A large condenser on two cells by one: a drum full of thin tubes, the spent steam in at -X, the cooling water at +X in a box that can be opened to clean them.</summary>
    public static SteamModel SurfaceCondenser()
    {
        var model = new SteamModel { Name = "SurfaceCondenser" };
        model.With(Part("Body", b =>
        {
            Steps(b, Stone, default, new(1.90f, 0.10f, 0.86f), 2, 0.03f);
            foreach (float x in new[] { -0.45f, 0.45f }) b.Add(ModelKit.Box(Green, new(0.18f, 0.22f, 0.62f), 0.02f), new(x, 0.18f, 0));
            Turned(b, Green, new(0, 0.52f, 0), AlongX, 44, (0.40f, -0.66f), (0.40f, 0.66f));
            foreach (float x in new[] { -0.66f, -0.22f, 0.22f, 0.66f }) b.Add(Hoop(Brass, 0.445f, 0.36f, 0.055f, 44), new(x, 0.52f, 0), AlongX);
            // Boxes at both ends with their lids.
            foreach (int s in new[] { -1, 1 })
            {
                Turned(b, Iron, new(s * 0.68f, 0.52f, 0), new(0, 0, s * -90), 44, (0.42f, 0), (0.42f, 0.10f), (0.36f, 0.16f), (0.12f, 0.20f), (0, 0.20f));
                Studs(b, Brass, new(s * 0.79f, 0.52f, 0), Vector3.Right * s, 0.385f, 18, 0.017f);
            }
            b.Rod(Green, new(-1f, 0.5f, 0), new(-0.80f, 0.5f, 0), 0.24f, 28);
            b.Rod(Brass, new(-1f, 0.5f, 0), new(-0.94f, 0.5f, 0), 0.34f, 28);
            b.Rod(Copper, new(0.84f, 0.5f, 0), new(1f, 0.5f, 0), 0.11f, 20);
            b.Rod(Brass, new(0.95f, 0.5f, 0), new(1f, 0.5f, 0), 0.17f, 20);
            // The gauge for the vacuum, on top where one sees it, and large: it is what one goes by.
            b.Rod(Brass, new(0, 0.90f, 0.10f), new(0, 1.02f, 0.14f), 0.026f, 10);
            Dial(b, new(0, 1.19f, 0.16f), 0.20f, good: 0.14f, red: false);
        }));
        // To the left of the middle: less than the air outside.
        model.With(Needle(new(0, 1.19f, 0.195f), 0.17f), (n, s, t) => Point(n, 0.5f - 0.42f * s["vacuum"] + (0.004f + 0.02f * s.Seen("air_leak")) * Mathf.Sin(t * 7)));
        return DrawsAir(model, new(-0.94f, 0.52f, 0), 0.34f, tie: 0.72f, drum: 0.445f);
    }

    /// <summary>
    /// Shows "air_leak" at a flange around X, at the left end of a drum: ribbons of pale cloth are tied around the drum. They lie still down its sides while the joint is tight, and stream over
    /// the drum towards the gap and flutter when it takes in air; then straw and scraps from the floor are drawn into it as well. Nothing red and no mist: those are heat and steam in
    /// this game, and here cold air goes in.
    /// </summary>
    /// <param name="gap">The middle of the joint, with its <paramref name="radius"/>.</param>
    /// <param name="tie">So far to the right of it the ribbons are tied, around a drum of <paramref name="drum"/>.</param>
    private static SteamModel DrawsAir(SteamModel model, Vector3 gap, float radius, float tie, float drum)
    {
        const float wide = 0.115f, length = 0.60f;
        foreach (float degrees in new[] { -70f, -20f, 20f, 70f })
        {
            float angle = Mathf.DegToRad(degrees), own = degrees * 0.13f;
            bool low = Mathf.Abs(degrees) > 45;
            var rests = Part("Ribbon", b =>
            {
                const int parts = 9;
                for (int k = 0; k < parts; k++)
                {
                    var turn = new Basis(Vector3.Right, angle + Mathf.Sign(angle) * (k + 0.5f) * 0.13f);
                    b.Place(ModelKit.Box(b.Paint(new(0.46f, 0.41f, 0.31f), 0.95f), new(wide * 0.6f, 0.012f, drum * 0.13f + 0.012f), 0.003f), new(turn, turn * Vector3.Up * (drum + 0.012f)));
                }
            }, gap + Vector3.Right * (tie - (low ? 0.20f : 0.08f)));
            model.With(rests, (n, s, _) => n.Visible = s.Seen("air_leak") <= 0);
            var streams = Part("Drawn", b =>
            {
                // One long wave, flat over the drum; higher and lower it flutters.
                const int parts = 14;
                const float step = length / parts, high = 0.032f, bend = 0.72f;
                for (int k = 0; k < parts; k++)
                {
                    float grows = Mathf.Min(1, k / 4f), slope = grows * high * bend * Mathf.Cos(k * bend) / step;
                    b.Add(ModelKit.Box(b.Paint(new(0.90f, 0.84f, 0.68f), 0.9f, 0.10f), new(step + 0.014f, 0.012f, wide), 0.003f), new(-(k + 0.5f) * step, grows * high * Mathf.Sin(k * bend), 0), new(0, 0, -Mathf.RadToDeg(Mathf.Atan(slope))));
                }
            });
            var at = gap + Vector3.Right * tie;
            var turned = new Basis(Vector3.Right, angle);
            model.With(streams, (n, s, t) =>
            {
                float seen = s.Seen("air_leak");
                n.Visible = seen > 0;
                var flat = new Basis(Vector3.Back, -0.10f - 0.05f * Mathf.Sin(t * 5 + own)).Scaled(new(1, 1.5f + 0.9f * Mathf.Sin(t * (9 + 14 * seen) + own), 1)); // never flat, or it looks like a label
                n.Transform = new(turned * flat, at + turned * Vector3.Up * (drum + 0.03f));
            });
        }
        // The joint gapes: a black slit all around, with the bright edge of the packing pushed out.
        model.With(Part("Gap", b =>
        {
            b.Add(Hoop(b.Paint(new(0.004f, 0.004f, 0.004f), 1), radius + 0.008f, radius - 0.10f, 0.045f), default, AlongX);
            b.Add(Hoop(b.Paint(new(0.62f, 0.55f, 0.42f), 0.9f), radius + 0.016f, radius - 0.05f, 0.010f), new(0.026f, 0, 0), AlongX);
        }, gap + new Vector3(0.028f, 0, 0)), (n, s, _) => n.Visible = s.Seen("air_leak") > 0);
        // Straw, chaff and scraps of paper from the floor: they creep up, are caught, and are gone in the gap.
        const int bits = 30;
        for (int i = 0; i < bits; i++)
        {
            float own = i * 0.618f, side = i % 2 == 0 ? 1 : -1, off = Mathf.PosMod(i * 0.377f, 1), size = 1.2f + 0.8f * Mathf.PosMod(i * 0.29f, 1);
            int kind = i % 3;
            var bit = Part($"Bit{i}", b =>
            {
                if (kind == 0) b.Add(ModelKit.Box(b.Paint(new(0.86f, 0.80f, 0.66f), 0.9f, 0.12f), new Vector3(0.085f, 0.006f, 0.065f) * size, 0.002f)); // paper
                else if (kind == 1) b.Add(ModelKit.Box(b.Paint(new(0.78f, 0.60f, 0.27f), 0.9f, 0.10f), new Vector3(0.15f, 0.014f, 0.014f) * size, 0.004f)); // straw
                else b.Add(ModelKit.Box(b.Paint(new(0.52f, 0.33f, 0.14f), 0.9f, 0.05f), new Vector3(0.075f, 0.008f, 0.05f) * size, 0.003f)); // a dry leaf
            });
            bit.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            // From the floor beside the joint, before it or behind it, in a bend up to the ring.
            float angle = side * Mathf.Lerp(0.5f, 2.2f, off);
            var end = gap + new Vector3(0, Mathf.Cos(angle), Mathf.Sin(angle)) * (radius * 0.98f);
            var start = new Vector3(gap.X + Mathf.Lerp(-0.45f, 0.75f, Mathf.PosMod(i * 0.531f, 1)), 0.03f, side * Mathf.Lerp(0.62f, 1.25f, off));
            var bend = new Vector3(Mathf.Lerp(start.X, end.X, 0.5f), Mathf.Lerp(0.10f, 0.95f, 1 - off), side * (radius + 0.30f));
            model.With(bit, (n, s, t) =>
            {
                float seen = s.Seen("air_leak"), on = Mathf.PosMod(t * (0.28f + 0.42f * seen) + own, 1);
                // The more air goes in, the more it finds; slow on the floor, fast at the end.
                n.Visible = seen > 0 && Mathf.PosMod(own, 1) <= 0.35f + seen;
                float way = on * on * (0.35f + 0.65f * on);
                n.Position = start.Lerp(bend, way).Lerp(bend.Lerp(end, way), way);
                n.Basis = Basis.FromEuler(new(own * 9 + way * 14, own * 5 + way * 9, own * 7 + way * 11)).Scaled(Vector3.One * Mathf.Clamp(on * 12, 0.01f, 1));
            });
        }
        return model;
    }

    /// <summary>
    /// An air pump on one cell: a broad dark red barrel under an open hood in which one sees the bucket go up and down, moved by a crank at the shaft behind it or by a motor.
    /// Nothing else is as broad and as low, so it is not taken for a steam pump, which is slim, green and has its steam cylinder on top. Water from -X to +X at half a metre.
    /// </summary>
    public static SteamModel AirPump(bool electric)
    {
        var model = new SteamModel { Name = "AirPump" };
        const float shaft = 0.5f, back = -0.34f;
        model.With(Part("Body", b =>
        {
            Steps(b, Stone, default, new(0.92f, 0.10f, 0.92f), 2, 0.03f);
            var red = Stuff.Enamel(Oxblood, 0.34f);
            Turned(b, red, new(0, 0.10f, 0.13f), default, 40, (0.33f, 0), (0.33f, 0.05f), (0.24f, 0.13f), (0.28f, 0.22f), (0.28f, 0.56f), (0.33f, 0.58f), (0.33f, 0.62f), (0.25f, 0.62f), (0.25f, 0.50f), (0, 0.50f));
            foreach (float y in new[] { 0.36f, 0.62f }) b.Add(Hoop(Brass, 0.292f, 0.25f, 0.035f, 40), new(0, y, 0.13f));
            b.Add(Hoop(Brass, 0.335f, 0.25f, 0.018f, 40), new(0, 0.725f, 0.13f));
            b.Add(ModelKit.Disc(b.Paint(new(0.05f, 0.08f, 0.09f), 0.08f), 0.25f, 0.01f, 0.002f, 32), new(0, 0.61f, 0.13f)); // the water over the bucket
            foreach (int s in new[] { -1, 1 })
            {
                b.Rod(Copper, new(s * 0.22f, 0.5f, 0.10f), new(s * 0.40f, 0.5f, 0), 0.08f, 16);
                b.Rod(Copper, new(s * 0.40f, 0.5f, 0), new(s * 0.5f, 0.5f, 0), 0.08f, 16);
                b.Rod(Brass, new(s * 0.45f, 0.5f, 0), new(s * 0.5f, 0.5f, 0), 0.13f, 18);
                // Guides for the crosshead.
                b.Rod(Steel, new(s * 0.13f, 0.62f, 0.12f), new(s * 0.13f, 1.22f, 0.12f), 0.018f, 8);
            }
            b.Add(ModelKit.Box(Green, new(0.34f, 0.06f, 0.10f), 0.015f), new(0, 1.22f, 0.12f));
            if (!electric) return;
            // The motor of about 1900: a ring with its coils and a brush holder.
            b.Add(ModelKit.Disc(Iron, 0.24f, 0.28f, 0.03f, 32), new(0.18f, shaft + 0.10f, back + 0.04f), AlongX);
            foreach (float x in new[] { 0.05f, 0.31f }) b.Add(Hoop(Copper, 0.21f, 0.12f, 0.07f, 28), new(x, shaft + 0.10f, back + 0.04f), AlongX);
            b.Add(ModelKit.Box(Iron, new(0.34f, 0.34f, 0.24f), 0.02f), new(0.18f, 0.24f, back + 0.02f));
            foreach (float x in new[] { 0.12f, 0.24f }) b.Add(SoftMesh.Ball(Brass, 0.032f, 0.038f, 0.032f, 10), new(x, shaft + 0.37f, back + 0.04f));
        }));
        const float throwOf = 0.09f;
        model.With(Part("Wheel", b =>
        {
            b.Rod(Steel, new(electric ? -0.26f : -0.5f, 0, 0), new(electric ? 0.10f : 0.5f, 0, 0), 0.035f, 14);
            b.Add(ModelKit.Disc(Red, 0.17f, 0.05f, 0.012f, 28), new(-0.24f, 0, 0), AlongX);
            b.Rod(Brass, new(-0.27f, throwOf, 0), new(-0.33f, throwOf, 0), 0.03f, 12);
        }, new(0, shaft, back)), (n, s, _) => n.Rotation = new(s.Turn, 0, 0));
        // One arm on each side goes up from the crank to the crosshead; here the near one.
        const float arm = 0.62f;
        model.With(Part("Rod", b =>
        {
            b.Rod(Steel, default, new(0, arm, 0), 0.020f, 10);
            foreach (float y in new[] { 0, arm }) b.Add(ModelKit.Disc(Brass, 0.045f, 0.05f, 0.008f, 14), new(0, y, 0), AlongX);
        }), (n, s, _) =>
        {
            var pin = new Vector3(-0.31f, shaft + throwOf * Mathf.Cos(s.Turn), back + throwOf * Mathf.Sin(s.Turn));
            float reach = 0.12f - pin.Z, up = Mathf.Sqrt(arm * arm - reach * reach);
            (n.Position, n.Rotation) = (pin, new(Mathf.Atan2(reach, up), 0, 0));
        });
        model.With(Part("Crosshead", b =>
        {
            b.Add(ModelKit.Box(Steel, new(0.32f, 0.06f, 0.07f), 0.01f), default);
            b.Rod(Steel, new(-0.33f, 0, 0), default, 0.022f, 10);
            b.Rod(Steel, default, new(0, -0.42f, 0), 0.024f, 12);
        }), (n, s, _) =>
        {
            float y = shaft + throwOf * Mathf.Cos(s.Turn), reach = 0.12f - back - throwOf * Mathf.Sin(s.Turn);
            n.Position = new(0, y + Mathf.Sqrt(arm * arm - reach * reach), 0.12f);
        });
        return model.Bearing(new(-0.10f, shaft, back), 0.05f, 0.06f).Joint("runs_empty", new(0.36f, 0.62f, 0), 0.09f);
    }
}
