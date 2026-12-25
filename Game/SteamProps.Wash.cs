using System;
using Godot;
using static SteamModel;

/// <summary>What stands in the wash-house, about 1880: it lives by the steam and the shaft it gets, and "served" (0 to 1) says how much of that comes. All stand still and cold without.</summary>
public static partial class SteamProps
{
    private static Material Linen => Stuff.Of(Laid.Plaster, new(0.80f, 0.76f, 0.66f), new(0.55f, 0.52f, 0.46f), 0.15f);
    private static Material PaleWood => Stuff.Of(Laid.Boards, new(0.52f, 0.36f, 0.21f), new(0.25f, 0.16f, 0.09f), 0.6f);

    /// <summary>The surface of warm water that heaves the more steam comes; an ellipse of <paramref name="wide"/> by <paramref name="deep"/>.</summary>
    private static MeshInstance3D Bubbling(Vector3 at, float wide, float deep, Color tone, float froth)
    {
        return Part("Surface", b =>
        {
            b.Place(ModelKit.Disc(b.Paint(tone, 0.08f), 1, 0.02f, 0.004f, 40), new(Basis.FromScale(new(wide, 1, deep)), default));
            var foam = b.Paint(new(0.86f, 0.88f, 0.86f), 0.5f);
            // Froth along the edge, more where it was pushed to.
            for (int i = 0; i < (int)(26 * froth); i++)
            {
                float a = i * 2.399f, r = 0.62f + 0.32f * Mathf.PosMod(i * 0.618f, 1), size = 0.05f + 0.05f * Mathf.PosMod(i * 0.37f, 1);
                b.Add(SoftMesh.Ball(foam, size, size * 0.45f, size, 10), new(Mathf.Cos(a) * wide * r, 0.012f, Mathf.Sin(a) * deep * r));
            }
        }, at);
    }

    /// <summary>
    /// A wash copper on two cells by two: a pan of beaten copper set in brick, in which the linen boils. Its steam comes at -X out of the pipe one floor up, over the
    /// first cell. The better it is served the more it heaves and steams.
    /// </summary>
    public static SteamModel WashCopper()
    {
        var model = new SteamModel { Name = "WashCopper" };
        const float pan = 0.72f, rim = 1.02f;
        model.With(Part("Body", b =>
        {
            Steps(b, Stone, default, new(1.94f, 0.12f, 1.94f), 2, 0.04f);
            Turned(b, Bricks, new(0, 0.12f, 0), default, 8, (0.98f, 0), (0.98f, 0.66f), (0, 0.66f));
            foreach (float y in new[] { 0.24f, 0.72f }) Turned(b, Iron, new(0, y, 0), default, 8, (0.95f, 0), (1.0f, 0), (1.0f, 0.05f), (0.95f, 0.05f));
            Turned(b, Stone, new(0, 0.78f, 0), default, 8, (1.0f, 0), (1.0f, 0.06f), (0.80f, 0.08f), (0, 0.08f));
            // The pan with its rolled rim, open at the top.
            Turned(b, Copper, new(0, 0.80f, 0), default, 56, (pan * 0.96f, 0), (pan, rim - 0.84f), (pan + 0.06f, rim - 0.80f), (pan + 0.05f, rim - 0.76f), (pan - 0.03f, rim - 0.80f), (pan - 0.05f, 0));
            for (int i = 0; i < 24; i++) b.Add(SoftMesh.Ball(Copper, 0.018f, 0.018f, 0.012f, 8), new Vector3(0, 0.88f, 0) + Vector3.Back.Rotated(Vector3.Up, i * Mathf.Tau / 24) * (pan + 0.005f));
            // The steam comes down beside it, through a little valve.
            Pipe(b, Copper, 0.055f, new(-1.5f, 1.5f, -0.5f), new(-0.86f, 1.5f, -0.5f), new(-0.86f, 0.94f, -0.5f), new(-0.62f, 0.94f, -0.36f));
            b.Rod(Brass, new(-0.86f, 1.20f, -0.5f), new(-0.86f, 1.36f, -0.5f), 0.085f, 16);
            Handwheel(b, new(-0.86f, 1.28f, -0.36f), AlongZ, 0.09f);
            b.Rod(Brass, new(-0.86f, 1.28f, -0.5f), new(-0.86f, 1.28f, -0.36f), 0.018f, 8);
            // In front the cock to let it out, a bucket below, and the lid leaning on the bricks.
            b.Rod(Brass, new(0.30f, 0.34f, 0.88f), new(0.30f, 0.34f, 1.04f), 0.035f, 12);
            b.Rod(Brass, new(0.30f, 0.34f, 0.99f), new(0.30f, 0.26f, 0.99f), 0.028f, 10);
            b.Rod(Brass, new(0.23f, 0.42f, 0.95f), new(0.37f, 0.42f, 0.95f), 0.012f, 8);
            b.Rod(Brass, new(0.30f, 0.34f, 0.95f), new(0.30f, 0.42f, 0.95f), 0.012f, 8);
        }));
        model.With(Bubbling(new(0, 0.95f, 0), pan - 0.04f, pan - 0.04f, new(0.47f, 0.55f, 0.55f), 1), (n, s, t) =>
        {
            n.Position = new(0, 0.95f + s["served"] * 0.010f * (Mathf.Sin(t * 7.3f) + Mathf.Sin(t * 11.9f + 1)), 0);
            n.Rotation = new(s["served"] * 0.018f * Mathf.Sin(t * 5.1f), 0.15f * Mathf.Sin(t * 0.21f) * s["served"], s["served"] * 0.018f * Mathf.Cos(t * 4.3f));
        });
        // Three bundles of linen that rise and roll about in it.
        for (int i = 0; i < 3; i++)
        {
            float phase = i * 2.1f, far = 0.30f + 0.06f * i;
            float went = phase, last = 0;
            model.With(Part($"Linen{i}", b =>
            {
                b.Add(SoftMesh.Ball(Linen, 0.24f, 0.09f, 0.16f, 14), default, new(0, 30 * i, 8));
                b.Add(SoftMesh.Ball(Linen, 0.15f, 0.10f, 0.19f, 14), new(0.10f, 0.02f, 0.06f), new(10, 70 * i, 0));
            }), (n, s, t) =>
            {
                went += Mathf.Clamp(t - last, 0, 0.1f) * 0.55f * s["served"];
                last = t;
                n.Position = new(Mathf.Cos(went) * far, 0.95f + s["served"] * 0.035f * Mathf.Sin(t * 2.3f + phase), Mathf.Sin(went) * far);
                n.Rotation = new(s["served"] * 0.25f * Mathf.Sin(t * 1.7f + phase), -went, s["served"] * 0.2f * Mathf.Cos(t * 1.3f + phase));
            });
        }
        // The stick for stirring leans on the rim.
        model.With(Part("Stick", b => b.Rod(PaleWood, new(0.10f, 0.86f, 0.10f), new(0.86f, 1.72f, 0.42f), 0.024f, 10)));
        return model.Steams(new(-0.2f, 1.02f, 0), 0.30f).Steams(new(0.25f, 1.02f, 0.2f), 0.26f).Joint("leaking_joint", new(-0.86f, 1.28f, -0.5f), 0.12f);
    }

    /// <summary>
    /// A box mangle on two cells by one: rollers of maple in a cast frame, a wheel with teeth, and a screw on top that presses them. Its shaft comes at -X at half a
    /// metre. With the clutch out ("served" 0) the pulley turns and the rollers stand.
    /// </summary>
    public static SteamModel Mangle()
    {
        var model = new SteamModel { Name = "Mangle" };
        const float low = 0.72f, high = 0.95f, side = 0.70f;
        model.With(Part("Body", b =>
        {
            foreach (int s in new[] { -1, 1 })
            {
                float x = s * side;
                // Each side of the frame: a foot, two legs that lean together, an arch.
                b.Add(ModelKit.Box(Green, new(0.12f, 0.08f, 0.88f), 0.02f), new(x, 0.04f, 0));
                foreach (int z in new[] { -1, 1 })
                {
                    b.Rod(Green, new(x, 0.06f, z * 0.38f), new(x, 0.62f, z * 0.17f), 0.042f, 10);
                    b.Rod(Green, new(x, 0.60f, z * 0.17f), new(x, 1.26f, z * 0.17f), 0.042f, 10);
                    b.Add(ModelKit.Disc(Brass, 0.055f, 0.05f, 0.01f, 16), new(x, 1.27f, z * 0.17f));
                }
                b.Add(ModelKit.Box(Green, new(0.10f, 0.09f, 0.46f), 0.02f), new(x, 1.22f, 0));
                b.Add(ModelKit.Box(Green, new(0.08f, 0.06f, 0.52f), 0.015f), new(x, 0.32f, 0));
                b.Add(ModelKit.Box(Brass, new(0.11f, 0.12f, 0.22f), 0.015f), new(x, low, 0));
                b.Add(ModelKit.Box(Brass, new(0.11f, 0.12f, 0.22f), 0.015f), new(x, high, 0));
                b.Rod(Steel, new(x, high, 0), new(x, 1.40f, 0), 0.024f, 10);
            }
            b.Add(ModelKit.Box(Green, new(2 * side, 0.09f, 0.10f), 0.02f), new(0, 1.24f, 0));
            b.Rod(Green, new(-side, 0.20f, 0), new(side, 0.20f, 0), 0.03f, 10);
            Sunburst(b, new(0, 1.24f, 0.055f), 0.13f);
            // Tables before and behind the rollers, one with what is still to do, one with what is done.
            foreach (int z in new[] { -1, 1 })
            {
                b.Add(ModelKit.Box(PaleWood, new(1.24f, 0.03f, 0.30f), 0.008f), new(0, 0.80f, z * 0.31f));
                foreach (int s in new[] { -1, 1 }) b.Rod(Green, new(s * 0.62f, 0.79f, z * 0.40f), new(s * side, 0.60f, z * 0.17f), 0.014f, 6);
            }
            for (int i = 0; i < 4; i++) b.Add(ModelKit.Box(Linen, new(0.40f - 0.015f * i, 0.035f, 0.22f), 0.014f), new(0.32f, 0.835f + 0.036f * i, -0.31f), new(0, 3 * (i % 2), 0));
            b.Add(ModelKit.Box(Green, new(0.10f, 0.42f, 0.24f), 0.03f, taper: 0.7f), new(-0.86f, 0.25f, 0));
            b.Rod(Brass, new(-0.92f, 0.5f, 0), new(-0.80f, 0.5f, 0), 0.07f, 16);
        }));
        for (int i = 0; i < 2; i++)
        {
            float x = i == 0 ? -side : side;
            model.With(Part($"Press{i}", b => { Handwheel(b, default, default, 0.12f); }, new(x, 1.41f, 0)));
        }
        // The pulley goes with the shaft; the rollers take part of it, and only when there is something to press.
        float went = 0, last = 0;
        model.With(Part("Spin", b =>
        {
            // Out to the middle of the next cell, where a shaft that comes from there ends.
            b.Rod(Steel, new(-1.5f, 0, 0), new(-0.56f, 0, 0), 0.055f, 16);
            b.Rod(Brass, new(-1.06f, 0, 0), new(-0.98f, 0, 0), 0.09f, 20);
            b.Add(ModelKit.Disc(Red, 0.17f, 0.07f, 0.012f, 28), new(-0.60f, 0, 0), AlongX);
            for (int i = 0; i < 5; i++) b.Add(ModelKit.Disc(Brass, 0.022f, 0.09f, 0.005f, 8), new Vector3(-0.60f, 0, 0) + Vector3.Up.Rotated(Vector3.Right, i * Mathf.Tau / 5) * 0.11f, AlongX);
        }, new(0, 0.5f, 0)), (n, s, _) =>
        {
            n.Rotation = new(s.Turn, 0, 0);
            float by = Mathf.PosMod(s.Turn - last, Mathf.Tau);
            if (by < 2) went += by * 0.22f * Mathf.Min(1, 1.6f * s["served"]);
            last = s.Turn;
        });
        foreach (var (y, way, r) in new[] { (low, 1f, 0.115f), (high, -1f, 0.105f) })
            model.With(Part($"Roller{(way > 0 ? 0 : 1)}", b =>
            {
                b.Rod(b.Paint(new(0.66f, 0.50f, 0.32f), 0.55f), new(-0.62f, 0, 0), new(0.62f, 0, 0), r, 28);
                foreach (int s in new[] { -1, 1 }) b.Rod(Brass, new(s * 0.62f, 0, 0), new(s * 0.645f, 0, 0), r + 0.006f, 28);
                b.Rod(Steel, new(-side - 0.05f, 0, 0), new(side + 0.20f, 0, 0), 0.03f, 12);
                // Wheels with teeth outside the frame let the two turn against each other.
                b.Rod(Red, new(side + 0.09f, 0, 0), new(side + 0.15f, 0, 0), 0.105f, 28);
                for (int i = 0; i < 16; i++)
                {
                    var turn = new Basis(Vector3.Right, (i + (way > 0 ? 0 : 0.5f)) * Mathf.Tau / 16);
                    b.Place(ModelKit.Box(Red, new(0.06f, 0.035f, 0.022f), 0.004f), new(turn, new Vector3(side + 0.12f, 0, 0) + turn * Vector3.Up * 0.115f));
                }
                b.Add(ModelKit.Box(Brass, new(0.012f, 0.15f, 0.03f), 0.004f), new(side + 0.158f, 0, 0)); // by this one sees them turn
            }, new(0, y, 0)), (n, _, _) => n.Rotation = new(way * went, 0, 0));
        // A sheet goes through and hangs down in front; it creeps on and begins anew.
        model.With(Part("Sheet", b =>
        {
            b.Add(ModelKit.Box(Linen, new(0.96f, 0.012f, 0.86f), 0.005f), new(0, 0, 0));
            b.Add(ModelKit.Box(Linen, new(0.96f, 0.40f, 0.012f), 0.005f), new(0, -0.20f, 0.43f));
            foreach (float x in new[] { -0.40f, 0.40f }) b.Add(ModelKit.Box(b.Paint(Oxblood, 0.8f), new(0.03f, 0.41f, 0.014f), 0.003f), new(x, -0.20f, 0.431f));
        }, new(0, 0.835f, 0)), (n, _, _) => n.Position = new(0, 0.835f, 0.05f * Mathf.Sin(went * 0.5f)));
        return model.Bearing(new(-0.86f, 0.5f, 0), 0.07f, 0.12f);
    }

    /// <summary>
    /// Three baths on three cells by two: enamelled tubs on feet between low panelled walls, on a floor of tiles, with brass taps. Steam comes at -X out of the pipe one
    /// floor up, over the first cell. With hot water they steam; without, the water stands grey.
    /// </summary>
    public static SteamModel Baths()
    {
        var model = new SteamModel { Name = "Baths" };
        var enamel = Stuff.Enamel(new(0.84f, 0.82f, 0.76f), 0.16f);
        model.With(Part("Body", b =>
        {
            b.Add(ModelKit.Box(Stuff.Of(Laid.Chequer, new(0.62f, 0.57f, 0.47f), Bottle, 0.2f), new(2.96f, 0.10f, 1.96f), 0.015f), new(0, 0.05f, 0));
            b.Add(ModelKit.Box(Stone, new(3.0f, 0.06f, 2.0f), 0.015f), new(0, 0.03f, 0));
            for (int i = -1; i <= 1; i++)
            {
                float x = i * 0.98f;
                b.Place(ModelKit.Turned(enamel, 44, 40, (0.30f, 0), (0.42f, 0.10f), (0.46f, 0.42f), (0.52f, 0.46f), (0.52f, 0.49f), (0.46f, 0.50f), (0.43f, 0.44f), (0.40f, 0.36f)), new(Basis.FromScale(new(0.62f, 1, 1.34f)), new(x, 0.22f, 0.14f)));
                b.Place(ModelKit.Turned(Red, 44, 40, (0.305f, 0), (0.428f, 0.10f), (0.466f, 0.34f), (0.462f, 0.36f)), new(Basis.FromScale(new(0.62f, 1, 1.34f)), new(x, 0.22f, 0.14f)));
                foreach (int sx in new[] { -1, 1 }) foreach (int sz in new[] { -1, 1 }) b.Rod(Brass, new(x + sx * 0.20f, 0.10f, 0.14f + sz * 0.42f), new(x + sx * 0.17f, 0.30f, 0.14f + sz * 0.38f), 0.035f, 10);
                // Two taps on one pillar, and over it the pipe they hang on.
                b.Rod(Brass, new(x, 0.10f, -0.66f), new(x, 1.0f, -0.66f), 0.028f, 12);
                b.Rod(Brass, new(x - 0.12f, 0.88f, -0.66f), new(x + 0.12f, 0.88f, -0.66f), 0.024f, 10);
                foreach (int s in new[] { -1, 1 })
                {
                    b.Add(ModelKit.Disc(Brass, 0.045f, 0.03f, 0.008f, 12), new(x + s * 0.12f, 0.93f, -0.66f));
                    b.Rod(Brass, new(x + s * 0.12f, 0.88f, -0.66f), new(x + s * 0.12f, 0.95f, -0.66f), 0.012f, 8);
                }
                Pipe(b, Brass, 0.024f, new(x, 0.88f, -0.66f), new(x, 0.88f, -0.46f), new(x, 0.76f, -0.44f));
            }
            // Walls between them, as high as one's shoulder when one sits.
            foreach (float x in new[] { -1.47f, -0.49f, 0.49f, 1.47f })
            {
                b.Add(ModelKit.Box(Wood, new(0.05f, 0.86f, 1.5f), 0.01f), new(x, 0.55f, -0.14f));
                b.Rod(Brass, new(x, 1.02f, -0.90f), new(x, 1.02f, 0.62f), 0.020f, 10);
                b.Add(SoftMesh.Ball(Brass, 0.035f, 0.035f, 0.035f, 12), new(x, 1.02f, 0.64f));
            }
            b.Add(ModelKit.Box(Stuff.Of(Laid.Tile, new(0.70f, 0.66f, 0.56f), new(0.38f, 0.35f, 0.29f), 0.2f), new(2.98f, 1.15f, 0.06f), 0.01f), new(0, 0.67f, -0.94f));
            b.Add(ModelKit.Box(Green, new(2.98f, 0.10f, 0.08f), 0.01f), new(0, 1.20f, -0.94f));
            Pipe(b, Copper, 0.055f, new(-2f, 1.5f, -0.5f), new(-1.62f, 1.5f, -0.5f), new(-1.62f, 1.5f, -0.80f), new(-1.40f, 1.32f, -0.86f), new(-1.40f, 1.0f, -0.86f), new(1.30f, 1.0f, -0.86f));
            foreach (float x in new[] { -0.55f, 1.40f }) b.Add(ModelKit.Box(Linen, new(0.08f, 0.34f, 0.32f), 0.02f), new(x, 0.88f, 0.34f)); // towels over the rail
        }));
        for (int i = -1; i <= 1; i++)
        {
            float x = i * 0.98f, phase = i * 1.7f;
            model.With(Bubbling(new(x, 0.62f, 0.14f), 0.25f, 0.56f, new(0.36f, 0.52f, 0.55f), 0.5f), (n, s, t) => n.Position = new(x, 0.62f + 0.004f * s["served"] * Mathf.Sin(t * 2.1f + phase), 0.14f));
            model.Steams(new(x, 0.70f, 0.14f + 0.2f * i), 0.24f);
        }
        return model.Joint("leaking_joint", new(-1.62f, 1.5f, -0.5f), 0.12f);
    }

    /// <summary>
    /// Where the water of the town comes in, on one cell: a stout post with its valve and a meter whose hand goes round while water runs. The pipe goes through it at half a metre, whichever way.
    /// </summary>
    public static SteamModel TownMain()
    {
        var model = new SteamModel { Name = "TownMain" };
        var blue = Stuff.Enamel(new(0.075f, 0.155f, 0.215f), 0.28f);
        model.With(Part("Body", b =>
        {
            b.Add(ModelKit.Box(Iron, new(0.74f, 0.05f, 0.74f), 0.015f), new(0, 0.025f, 0));
            Studs(b, Brass, new(0, 0.05f, 0), Vector3.Up, 0.31f, 8, 0.018f);
            Turned(b, blue, new(0, 0.05f, 0), default, 32, (0.25f, 0), (0.25f, 0.05f), (0.17f, 0.10f), (0.16f, 0.28f), (0.23f, 0.34f), (0.23f, 0.56f), (0.15f, 0.62f), (0.13f, 0.74f), (0.17f, 0.77f), (0.17f, 0.81f), (0, 0.81f));
            foreach (float y in new[] { 0.35f, 0.60f }) b.Add(Hoop(Brass, 0.242f, 0.20f, 0.03f, 32), new(0, y, 0));
            for (int i = 0; i < 8; i++) b.Rod(blue, new Vector3(0, 0.15f, 0) + Vector3.Right.Rotated(Vector3.Up, i * Mathf.Tau / 8) * 0.165f, new Vector3(0, 0.33f, 0) + Vector3.Right.Rotated(Vector3.Up, i * Mathf.Tau / 8) * 0.165f, 0.018f, 6);
            b.Rod(Steel, new(0, 0.84f, 0), new(0, 1.0f, 0), 0.022f, 10);
            Handwheel(b, new(0, 0.99f, 0), default, 0.15f);
            b.Rod(Brass, new(0, 0.5f, 0.20f), new(0, 0.5f, 0.27f), 0.05f, 12);
            Dial(b, new(0, 0.5f, 0.27f), 0.11f, good: -1, red: false);
        }));
        float ran = 0, last = 0;
        model.With(Needle(new(0, 0.5f, 0.295f), 0.09f), (n, s, t) =>
        {
            ran += Mathf.Clamp(t - last, 0, 0.1f) * 3.5f * s["served"];
            last = t;
            n.Rotation = new(0, 0, -ran);
        });
        return model;
    }

    /// <summary>
    /// A heater for the feed water over the exhaust of an engine, on one cell: a lagged drum, warm below, open above. The pipe goes through it at half a metre,
    /// whichever way. Its thermometer rises and steam wafts from the top while the engine puffs into it.
    /// </summary>
    public static SteamModel ExhaustHeater()
    {
        var model = new SteamModel { Name = "ExhaustHeater" };
        model.With(Part("Body", b =>
        {
            b.Rod(Copper, new(0, -0.04f, 0), new(0, 0.12f, 0), 0.10f, 20);
            b.Rod(Brass, new(0, 0, 0), new(0, 0.035f, 0), 0.17f, 24);
            Turned(b, Copper, new(0, 0.10f, 0), default, 40, (0.10f, 0), (0.36f, 0.09f));
            Turned(b, Wood, new(0, 0.19f, 0), default, 40, (0.37f, 0), (0.37f, 0.56f));
            foreach (float y in new[] { 0.21f, 0.35f, 0.65f, 0.74f }) b.Add(Hoop(Brass, 0.382f, 0.34f, 0.03f, 40), new(0, y, 0));
            Turned(b, Copper, new(0, 0.75f, 0), default, 40, (0.36f, 0), (0.30f, 0.08f), (0.11f, 0.13f), (0.10f, 0.24f));
            b.Add(Hoop(Brass, 0.12f, 0.085f, 0.025f, 20), new(0, 0.98f, 0));
            // The thermometer.
            b.Add(ModelKit.Box(Brass, new(0.10f, 0.36f, 0.03f), 0.012f), new(0.17f, 0.50f, 0.36f), new(0, 26, 0));
            b.Add(ModelKit.Box(b.Paint(Cream, 0.5f), new(0.07f, 0.31f, 0.01f), 0.004f), new(0.178f, 0.50f, 0.376f), new(0, 26, 0));
        }));
        model.With(Part("Mercury", b => b.Add(ModelKit.Box(b.Paint(new(0.75f, 0.05f, 0.03f), 0.4f, 0.3f), new(0.018f, 0.26f, 0.008f), 0.003f), new(0, 0.13f, 0)), new(0.182f, 0.37f, 0.385f)), (n, s, _) =>
        {
            n.Rotation = new(0, Mathf.DegToRad(26), 0);
            n.Scale = new(1, 0.15f + 0.85f * s["served"], 1);
        });
        return model.Steams(new(0, 1.02f, 0), 0.14f);
    }
}
