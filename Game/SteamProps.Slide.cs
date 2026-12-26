using Godot;
using static SteamModel;

public static partial class SteamProps
{
    /// <summary>
    /// The slide-valve engine of about 1885, new and well kept: three cells long, one deep, two high. Steam comes at -X at half a metre, the exhaust goes straight up
    /// at the first cell, and the shaft leaves at +Z from the middle one. The wheel is 1.84 m high and runs in a pit, so it wants solid ground under it. One sees the
    /// valve gear work: the eccentric on the shaft pushes the rod to the chest before the cylinder.
    /// </summary>
    public static SteamModel SlideEngine()
    {
        // Built with the shaft along X and the cylinder at +Z, then turned: +Z comes to -X, and +X to the front.
        var model = new SteamModel { Name = "SlideEngine" };
        var inner = Slide();
        inner.RotationDegrees = new(0, -90, 0);
        // At the end with the cylinder, away from what the shaft drives, so that no pole stands before another engine; and in the middle, as the engine is seen from either side.
        WorkLamp(model, new(-1.36f, 0.10f, 0.42f), new(-0.42f, 2.20f, 0.05f), 0, 2.4f, 5.0f);
        return model.Also(inner).Chuffs(new(-1f, 2.10f, 0));
    }

    private static SteamModel Slide()
    {
        const float axis = 0.5f, throwOf = 0.15f, rod = 0.52f, bore = 0.17f, middle = 1.12f, x = 0.04f, wheel = 0.92f, wheelX = -0.29f, gear = 0.25f, eccentric = 0.045f, link = 0.70f, ahead = 1.9f;
        var model = new SteamModel { Name = "Slide" };
        model.With(Part("Body", b =>
        {
            // The foundation leaves the pit of the wheel open.
            b.Add(ModelKit.Box(Stone, new(0.64f, 0.10f, 2.96f), 0.02f), new(0.17f, 0.05f, 0));
            b.Add(ModelKit.Box(Stone, new(0.58f, 0.08f, 2.86f), 0.02f), new(0.17f, 0.14f, 0));
            b.Add(ModelKit.Box(b.Paint(new(0.006f, 0.005f, 0.005f), 1), new(0.26f, 0.012f, 1.72f), 0.004f), new(wheelX, 0.010f, 0));
            foreach (int s in new[] { -1, 1 })
            {
                b.Add(ModelKit.Box(Brass, new(0.025f, 0.05f, 1.76f), 0.008f), new(wheelX + s * 0.14f, 0.025f, 0));
                b.Add(ModelKit.Box(Brass, new(0.30f, 0.05f, 0.025f), 0.008f), new(wheelX, 0.025f, s * 0.87f));
            }
            // The bed: a long casting, open in the middle where the crank dips.
            foreach (float side in new[] { -0.10f, 0.36f }) b.Add(ModelKit.Box(Green, new(0.09f, 0.16f, 1.80f), 0.02f), new(side, 0.26f, 0.52f));
            foreach (float z in new[] { -0.36f, 0.34f, 1.40f }) b.Add(ModelKit.Box(Green, new(0.52f, 0.14f, 0.08f), 0.02f), new(0.13f, 0.25f, z));
            b.Add(ModelKit.Box(Green, new(0.30f, 0.18f, 0.44f), 0.03f), new(x, 0.27f, middle));
            foreach (float z in new[] { -0.30f, 0.60f, 1.34f }) b.Add(ModelKit.Disc(Brass, 0.026f, 0.04f, 0.008f, 6), new(0.36f, 0.35f, z));
            foreach (float bx in new[] { -0.10f, 0.37f })
            {
                b.Add(ModelKit.Box(Green, new(0.09f, 0.18f, 0.26f), 0.02f, taper: 0.8f), new(bx, 0.41f, 0));
                b.Add(ModelKit.Disc(Brass, 0.085f, 0.10f, 0.012f, 24), new(bx, axis, 0), AlongX);
                Oiler(b, new(bx, axis + 0.09f, 0));
            }
            // Bright bars between which the crosshead runs.
            foreach (float y in new[] { -0.085f, 0.085f }) b.Add(ModelKit.Box(Steel, new(0.09f, 0.024f, 0.52f), 0.006f), new(x, axis + y, rod + 0.05f));
            b.Add(ModelKit.Box(Green, new(0.12f, 0.24f, 0.05f), 0.012f), new(x, axis - 0.03f, rod - 0.22f));
            // Steam in at the end, round to the chest; the exhaust up and away.
            b.Rod(Copper, new(0, axis, 1.50f), new(0, axis, 1.43f), 0.13f, 20);
            b.Rod(Brass, new(0, axis, 1.50f), new(0, axis, 1.47f), 0.185f, 24);
            Pipe(b, Copper, 0.06f, new(0.05f, axis, 1.45f), new(gear + 0.02f, axis, 1.40f), new(gear + 0.02f, axis, 1.24f));
            b.Rod(Copper, new(0, axis + 0.10f, 1f), new(0, 2f, 1f), 0.10f, 20);
            foreach (float y in new[] { 0.76f, 1.38f }) b.Rod(Brass, new(0, y, 1f), new(0, y + 0.04f, 1f), 0.125f, 24);
            Turned(b, Brass, new(0, 1.90f, 1f), default, 24, (0.105f, 0), (0.12f, 0.05f), (0.165f, 0.13f), (0.165f, 0.15f), (0.13f, 0.15f)); // an open mouth, not a lid
            b.Add(ModelKit.Disc(b.Paint(new(0.006f, 0.005f, 0.005f), 1), 0.132f, 0.01f, 0.002f, 24), new(0, 2.046f, 1f));
            // The chest with its lid, studs and stop valve.
            b.Add(ModelKit.Box(Green, new(0.15f, 0.27f, 0.36f), 0.02f), new(gear + 0.03f, axis, middle));
            b.Add(ModelKit.Box(Steel, new(0.03f, 0.23f, 0.32f), 0.01f), new(gear + 0.115f, axis, middle));
            foreach (float y in new[] { -0.09f, 0.09f }) foreach (float z in new[] { -0.13f, 0, 0.13f }) b.Add(ModelKit.Disc(Brass, 0.014f, 0.03f, 0.005f, 6), new(gear + 0.135f, axis + y, middle + z), AlongX);
            Turned(b, Brass, new(gear + 0.03f, axis + 0.13f, middle + 0.06f), default, 18, (0.05f, 0), (0.05f, 0.06f), (0.065f, 0.07f), (0.065f, 0.09f), (0.02f, 0.11f));
            // The governor's column at the other end, driven by a thin shaft along the bed.
            Turned(b, Green, new(0.17f, 0.18f, -1.15f), default, 28, (0.17f, 0), (0.17f, 0.05f), (0.12f, 0.08f), (0.075f, 0.16f), (0.06f, 0.62f), (0.09f, 0.68f), (0.09f, 0.72f), (0, 0.72f));
            foreach (var (y, r) in new[] { (0.25f, 0.135f), (0.80f, 0.075f) }) b.Add(Hoop(Brass, r, r - 0.05f, 0.025f, 28), new(0.17f, y, -1.15f));
            b.Rod(Steel, new(0.17f, 0.42f, -1.10f), new(0.17f, 0.42f, -0.08f), 0.014f, 8);
            b.Add(ModelKit.Box(Brass, new(0.012f, 0.09f, 0.34f), 0.004f), new(0.412f, 0.26f, 0.75f)); // the maker's plate
        }));
        // Lagged and enamelled, with polished covers.
        model.With(Part("Cylinder", b =>
        {
            var lagged = Stuff.Enamel(Bottle, 0.18f, 0.6f);
            Turned(b, lagged, new(x, axis, middle), AlongZ, 40, (bore + 0.03f, -0.18f), (bore + 0.03f, 0.18f));
            foreach (float z in new[] { -0.15f, -0.05f, 0.05f, 0.15f }) b.Add(Hoop(Brass, bore + 0.038f, bore, 0.022f, 40), new(x, axis, middle + z), AlongZ);
            foreach (int s in new[] { -1, 1 })
            {
                b.Add(ModelKit.Turned(Steel, 40, 35, (bore + 0.05f, 0), (bore + 0.05f, 0.035f), (bore * 0.7f, 0.05f), (bore * 0.3f, 0.08f), (0, 0.08f)), new(x, axis, middle + s * 0.18f), new(s * 90, 0, 0));
                Studs(b, Brass, new(x, axis, middle + s * 0.22f), Vector3.Back, bore + 0.02f, 12, 0.013f);
            }
        }), (n, s, _) => n.Position = new(0, 0, 0.5f * s.Tremble));
        model.With(Part("Stop", b =>
        {
            b.Rod(Steel, new(0, -0.12f, 0), default, 0.013f, 8);
            Handwheel(b, default, default, 0.10f);
        }), (n, s, _) => (n.Position, n.Rotation) = (new(gear + 0.03f, axis + 0.30f + 0.06f * s["opening"], middle + 0.06f), new(0, 5 * s["opening"], 0)));
        model.With(Part("Wheel", b =>
        {
            Flywheel(b, wheelX, wheel, 0.17f, 8);
            b.Rod(Steel, new(wheelX - 0.12f, 0, 0), new(-0.02f, 0, 0), 0.048f, 18);
            b.Rod(Steel, new(0.10f, 0, 0), new(0.5f, 0, 0), 0.048f, 18);
            b.Rod(Steel, new(0.46f, 0, 0), new(0.5f, 0, 0), 0.06f, 18);
            // Two webs with a counterweight, and the pin between them.
            foreach (float at in new[] { -0.015f, 0.095f })
            {
                b.Add(ModelKit.Box(Steel, new(0.028f, 0.09f, throwOf + 0.11f), 0.012f), new(at, 0, throwOf / 2));
                b.Add(ModelKit.Disc(Steel, 0.10f, 0.028f, 0.006f, 24), new(at, 0, -0.03f), AlongX);
            }
            b.Rod(Steel, new(-0.02f, 0, throwOf), new(0.10f, 0, throwOf), 0.028f, 12);
            b.Add(ModelKit.Disc(Brass, 0.095f, 0.045f, 0.008f, 32), new Vector3(gear, 0, 0) + Vector3.Back.Rotated(Vector3.Right, ahead) * eccentric, AlongX);
        }, new(0, axis, 0)), (n, s, _) => n.Rotation = new(s.Turn, 0, 0));
        model.With(Part("Rod", b =>
        {
            b.Rod(Steel, new(0, 0, 0.03f), new(0, 0, rod - 0.02f), 0.022f, 12);
            foreach (var (z, r) in new[] { (0f, 0.055f), (rod, 0.036f) }) b.Add(ModelKit.Disc(Brass, r, 0.06f, 0.008f, 18), new(0, 0, z), AlongX);
        }), (n, s, _) =>
        {
            var (pin, _, lean) = Crank(s.Turn, throwOf, rod);
            (n.Position, n.Rotation) = (new Vector3(x, axis, 0) + pin + new Vector3(0, 0.01f * s.Knock * Jerk(s.Turn), 0), new(lean, 0, 0));
        });
        model.With(Part("Crosshead", b =>
        {
            b.Add(ModelKit.Box(Brass, new(0.10f, 0.14f, 0.12f), 0.014f), default);
            b.Rod(Steel, default, new(0, 0, 0.48f), 0.021f, 12);
        }), (n, s, _) => n.Position = new(x, axis, Crank(s.Turn, throwOf, rod).Reach));
        // The strap round the eccentric with its rod, and the spindle that goes into the chest.
        model.With(Part("Strap", b =>
        {
            b.Add(Hoop(Steel, 0.118f, 0.094f, 0.035f, 32), default, AlongX);
            b.Rod(Steel, new(0, 0, 0.11f), new(0, 0, link), 0.013f, 8);
            b.Add(ModelKit.Disc(Brass, 0.026f, 0.05f, 0.006f, 14), new(0, 0, link), AlongX);
        }), (n, s, _) =>
        {
            var (pin, _, lean) = Crank(s.Turn + ahead, eccentric, link);
            (n.Position, n.Rotation) = (new Vector3(gear, axis, 0) + pin, new(lean, 0, 0));
        });
        model.With(Part("Spindle", b => b.Rod(Steel, default, new(0, 0, 0.30f), 0.013f, 8)), (n, s, _) => n.Position = new(gear, axis, Crank(s.Turn + ahead, eccentric, link).Reach));
        var balls = Governor();
        const float small = 0.62f;
        model.With(balls, (n, s, _) =>
        {
            Swing(n, s);
            (n.Position, n.Scale) = (new(0.17f, 0.88f, -1.15f), Vector3.One * small);
        });
        return model.Gland(new(x, axis + 0.05f, middle - 0.25f)).Bearing(new(0.37f, axis, 0), 0.085f, 0.10f).Joint("leaking_joint", new(0.05f, axis + 0.12f, 1.48f), 0.10f);
    }
}
