using Godot;
using static SteamModel;

public static partial class SteamProps
{
    /// <summary>
    /// The upright engine of <see cref="Sim.LargeMachines"/>, of about 1870 and 6 m high, on 3 by 6 by 3 cells: the cylinder stands at the bottom, over it a slender frame carries
    /// the crank, and on the shaft at the top turns a wheel of 3 m, at +Z. At the other end a pair of bevel wheels hands on to a shaft that goes straight up. Its front bearing hangs on
    /// a bracket at -Z, so that one walks through under it and oils it from the floor above. Steam comes at +X at one metre and a half; the exhaust blows at -X.
    /// </summary>
    public static SteamModel UprightEngine()
    {
        const float axis = 4.5f, throwOf = 0.36f, rod = 1.35f, deck = 0.30f, sole = 0.98f, top = 2.02f, bore = 0.40f, legZ = 0.36f, wheelZ = 1.0f, upright = -1.0f, bevel = 0.25f;
        var model = new SteamModel { Name = "UprightEngine" };
        model.With(Part("Body", b =>
        {
            // The bed: two steps of stone, and on them the box that the cylinder stands on.
            b.Add(ModelKit.Box(Stone, new(2.96f, 0.18f, 1.96f), 0.03f), new(0, 0.09f, 0.5f));
            b.Add(ModelKit.Box(Stone, new(2.78f, 0.13f, 1.80f), 0.03f), new(0, 0.235f, 0.5f));
            b.Add(ModelKit.Box(Green, new(1.42f, sole - deck, 0.94f), 0.05f, taper: 0.88f), new(0, (sole + deck) / 2, 0));
            b.Add(ModelKit.Box(Brass, new(1.44f, 0.03f, 0.96f), 0.01f), new(0, deck + 0.05f, 0));
            b.Add(ModelKit.Box(Green, new(1.40f, 0.08f, 0.96f), 0.025f), new(0, sole, 0));
            Sunburst(b, new(0, deck + 0.20f, 0.455f), 0.24f);
            foreach (int sx in new[] { -1, 1 }) foreach (int sz in new[] { -1, 1 }) b.Add(ModelKit.Disc(Brass, 0.04f, 0.07f, 0.012f, 6), new(sx * 0.62f, sole + 0.06f, sz * 0.40f));

            // The cylinder in its boards, with the box of the valve at the right and the exhaust at the left.
            Turned(b, Iron, new(0, sole + 0.03f, 0), default, 48, (0, 0), (bore + 0.10f, 0), (bore + 0.10f, 0.08f), (bore + 0.04f, 0.10f));
            Turned(b, Wood, new(0, sole + 0.12f, 0), default, 48, (bore + 0.05f, 0), (bore + 0.05f, top - sole - 0.22f));
            for (int i = 0; i < 3; i++) b.Add(Hoop(Brass, bore + 0.064f, bore, 0.045f), new(0, sole + 0.24f + i * 0.27f, 0));
            Turned(b, Iron, new(0, top - 0.10f, 0), default, 48, (bore + 0.10f, 0), (bore + 0.10f, 0.08f));
            Turned(b, Stuff.Metal(SteelTone, 0.55f, 0.1f), new(0, top - 0.02f, 0), default, 48, (bore + 0.08f, 0), (bore + 0.08f, 0.04f), (0.20f, 0.07f), (0.13f, 0.10f), (0.12f, 0.20f), (0.05f, 0.21f));
            Studs(b, Brass, new(0, top + 0.02f, 0), Vector3.Up, bore + 0.05f, 16, 0.02f);
            b.Add(ModelKit.Box(Green, new(0.36f, 0.78f, 0.50f), 0.03f), new(0.62f, 1.52f, 0.05f));
            b.Add(ModelKit.Box(Steel, new(0.30f, 0.70f, 0.03f), 0.015f), new(0.62f, 1.52f, 0.31f));
            foreach (float y in new[] { 1.24f, 1.52f, 1.80f }) foreach (int s in new[] { -1, 1 }) b.Add(ModelKit.Disc(Brass, 0.02f, 0.03f, 0.006f, 6), new(0.62f + s * 0.12f, y, 0.33f), AlongZ);
            Turned(b, Brass, new(0.62f, 1.90f, 0.18f), default, 20, (0.07f, 0), (0.07f, 0.04f), (0.045f, 0.05f), (0.045f, 0.11f), (0, 0.11f));
            b.Rod(Copper, new(0.78f, 1.5f, 0), new(1.5f, 1.5f, 0), 0.13f, 24);
            foreach (float x in new[] { 0.84f, 1.46f }) b.Add(ModelKit.Disc(Brass, 0.19f, 0.05f, 0.01f, 28), new(x, 1.5f, 0), AlongX);
            Pipe(b, Copper, 0.105f, new(-0.40f, 1.32f, 0), new(-1.0f, 1.32f, 0), new(-1.0f, 2.22f, 0));
            Turned(b, Brass, new(-1.0f, 2.16f, 0), default, 28, (0.11f, 0), (0.15f, 0.02f), (0.13f, 0.09f), (0.20f, 0.22f), (0.185f, 0.225f), (0.10f, 0.08f));
            // Two cocks at its foot, for the water that stands in it while it is cold.
            foreach (int s in new[] { -1, 1 })
            {
                b.Rod(Brass, new(s * 0.26f, 1.13f, 0.36f), new(s * 0.26f, 1.13f, 0.60f), 0.030f, 12);
                b.Add(SoftMesh.Ball(Brass, 0.055f, 0.055f, 0.055f, 12), new(s * 0.26f, 1.13f, 0.52f));
                b.Rod(Red, new(s * 0.26f, 1.15f, 0.52f), new(s * 0.26f, 1.27f, 0.52f), 0.016f, 8);
            }
            // The dial looks to the front, under the wheel.
            Dial(b, new(0, 1.50f, bore + 0.10f), 0.27f, good: 0.60f);

            // The throttle, worked from the low floor: a wheel on a stand at the left, a rod across, and up to the steam pipe.
            Turned(b, Green, new(-1.0f, deck, 1.0f), default, 24, (0.19f, 0), (0.19f, 0.05f), (0.09f, 0.10f), (0.07f, 0.40f), (0.12f, 0.45f), (0.12f, 0.52f), (0, 0.54f));
            b.Rod(Steel, new(-1.0f, deck + 0.20f, 0.90f), new(1.14f, deck + 0.20f, 0.90f), 0.022f, 8);
            b.Rod(Steel, new(1.14f, deck + 0.20f, 0.90f), new(1.14f, deck + 0.20f, 0.02f), 0.022f, 8);
            b.Rod(Steel, new(1.14f, deck + 0.20f, 0.02f), new(1.14f, 1.36f, 0), 0.022f, 8);
            foreach (var p in new Vector3[] { new(1.14f, deck + 0.20f, 0.90f), new(1.14f, deck + 0.20f, 0.02f) }) b.Add(SoftMesh.Ball(Brass, 0.045f, 0.045f, 0.045f, 12), p);
            Turned(b, Brass, new(1.14f, 1.30f, 0), default, 24, (0.06f, 0), (0.17f, 0.05f), (0.19f, 0.20f), (0.17f, 0.35f), (0.05f, 0.42f));

            // The frame: a pair of legs before the crank and one behind it, that lean together to its bearings.
            foreach (int sz in new[] { -1, 1 })
            {
                foreach (int sx in new[] { -1, 1 })
                {
                    Vector3 low = new(sx * 0.43f, top + 0.02f, sz * legZ), high = new(sx * 0.17f, axis - 0.16f, sz * legZ);
                    var way = high - low;
                    b.Place(ModelKit.Box(Green, new(0.13f, way.Length(), 0.16f), 0.025f, taper: 0.8f), new(new Basis(new Quaternion(Vector3.Up, way.Normalized())), (low + high) / 2));
                    b.Add(ModelKit.Box(Green, new(0.22f, 0.07f, 0.26f), 0.02f), low + Vector3.Up * 0.03f);
                    b.Add(ModelKit.Disc(Brass, 0.028f, 0.05f, 0.008f, 6), low + new Vector3(sx * 0.075f, 0.09f, sz * 0.04f));
                }
                foreach (var (y, half) in new[] { (2.72f, 0.37f), (3.66f, 0.27f) })
                {
                    b.Add(ModelKit.Box(Green, new(half * 2, 0.09f, 0.10f), 0.02f), new(0, y, sz * legZ));
                    b.Add(ModelKit.Box(Brass, new(half * 1.5f, 0.02f, 0.012f), 0.004f), new(0, y, sz * (legZ + 0.052f)));
                }
                // The bearing on top of them.
                b.Add(ModelKit.Box(Green, new(0.46f, 0.26f, 0.20f), 0.03f), new(0, axis - 0.09f, sz * legZ));
                b.Add(ModelKit.Disc(Brass, 0.15f, 0.22f, 0.015f, 24), new(0, axis, sz * legZ), AlongZ);
                b.Add(ModelKit.Box(Green, new(0.32f, 0.09f, 0.18f), 0.025f), new(0, axis + 0.15f, sz * legZ));
                foreach (int sx in new[] { -1, 1 }) b.Add(ModelKit.Disc(Brass, 0.025f, 0.05f, 0.008f, 6), new(sx * 0.18f, axis + 0.06f, sz * legZ));
            }
            Oiler(b, new(0, axis + 0.19f, legZ));
            // The way of the crosshead.
            foreach (int sx in new[] { -1, 1 }) b.Add(ModelKit.Box(Steel, new(0.05f, 1.24f, 0.13f), 0.01f), new(sx * 0.185f, 3.18f, 0));
            foreach (float y in new[] { 2.60f, 3.78f }) foreach (int sx in new[] { -1, 1 }) b.Add(ModelKit.Box(Green, new(0.08f, 0.08f, 2 * legZ), 0.015f), new(sx * 0.235f, y, 0));

            // The bracket for the front bearing: an arm from the frame with a strut under it that stays over people's heads.
            b.Add(ModelKit.Box(Green, new(0.17f, 0.16f, 0.36f), 0.025f), new(0, axis - 0.24f, -0.56f));
            b.Rod(Green, new(0, 3.72f, -legZ), new(0, axis - 0.30f, -0.70f), 0.05f, 12);
            b.Add(ModelKit.Box(Green, new(0.34f, 0.22f, 0.20f), 0.03f), new(0, axis - 0.10f, -0.60f));
            b.Add(ModelKit.Disc(Brass, 0.15f, 0.21f, 0.015f, 24), new(0, axis, -0.60f), AlongZ);
            // Over it a second arm holds the shaft that goes up.
            b.Add(ModelKit.Box(Green, new(0.14f, 0.30f, 0.16f), 0.02f), new(0, axis + 0.32f, -legZ));
            b.Add(ModelKit.Box(Green, new(0.13f, 0.12f, 0.70f), 0.025f), new(0, axis + 0.49f, -0.64f));
            b.Add(ModelKit.Disc(Green, 0.155f, 0.13f, 0.02f, 24), new(0, axis + 0.49f, upright));
            b.Add(ModelKit.Disc(Brass, 0.11f, 0.20f, 0.012f, 20), new(0, axis + 0.49f, upright));
            Oiler(b, new(0, axis + 0.55f, -0.62f));
        }));

        // The crank, with the pin at the top while Turn is 0; seen from the front it goes with the clock.
        Vector3 PinOf(SteamSigns s) => new Vector3(Mathf.Sin(s.Turn), Mathf.Cos(s.Turn), 0) * throwOf;
        float Below(SteamSigns s)
        {
            var pin = PinOf(s);
            return axis + pin.Y - Mathf.Sqrt(rod * rod - pin.X * pin.X);
        }
        model.With(Part("Shaft", b =>
        {
            b.Rod(Steel, new(0, 0, upright + bevel), new(0, 0, -0.12f), 0.085f, 24);
            b.Rod(Steel, new(0, 0, 0.12f), new(0, 0, wheelZ + 0.30f), 0.085f, 24);
            foreach (int s in new[] { -1, 1 })
            {
                b.Add(ModelKit.Box(Steel, new(0.22f, throwOf + 0.26f, 0.08f), 0.04f), new(0, throwOf / 2, s * 0.15f));
                b.Add(ModelKit.Box(Red, new(0.44f, 0.24f, 0.08f), 0.05f), new(0, -0.22f, s * 0.15f));
            }
            b.Rod(Steel, new(0, throwOf, -0.15f), new(0, throwOf, 0.15f), 0.065f, 18);
            b.Add(ModelKit.Disc(Brass, 0.13f, 0.05f, 0.01f, 24), new(0.05f, 0, 0.225f), AlongZ); // moves the valve
            Bevel(b, new(0, 0, upright + bevel), new(-90, 0, 0), bevel);
        }, new(0, axis, 0)), (n, s, _) => n.Rotation = new(0, 0, -s.Turn));
        model.With(Part("Wheel", b => Flywheel(b, 0, 1.47f, 0.30f, 6), new(0, axis, wheelZ)), (n, s, _) => n.Basis = new Basis(Vector3.Back, -s.Turn) * new Basis(Vector3.Up, Mathf.Pi / 2));
        model.With(Part("Up", b =>
        {
            Bevel(b, new(0, bevel, 0), new(180, 0, 0), bevel);
            b.Rod(Steel, new(0, bevel, 0), new(0, 1.0f, 0), 0.065f, 18);
        }, new(0, axis, upright)), (n, s, _) => n.Rotation = new(0, s.Turn + Mathf.Pi / 18, 0));
        model.With(Part("Rod", b =>
        {
            b.Add(SoftMesh.Loft(Steel, new Ring[] { new(-rod + 0.06f, 0.034f, 0.034f), new(-rod / 2, 0.052f, 0.052f), new(-0.10f, 0.038f, 0.038f) }, 14), default);
            b.Add(ModelKit.Disc(Brass, 0.125f, 0.16f, 0.012f, 24), default, AlongZ);
            b.Add(ModelKit.Box(Steel, new(0.28f, 0.09f, 0.12f), 0.02f), new(0, 0.10f, 0));
            b.Add(ModelKit.Disc(Brass, 0.085f, 0.15f, 0.012f, 20), new(0, -rod, 0), AlongZ);
        }), (n, s, _) =>
        {
            var pin = PinOf(s);
            n.Position = new Vector3(0, axis, 0) + pin + new Vector3(0, 0.02f * s.Knock * Jerk(s.Turn), 0);
            n.Rotation = new(0, 0, -Mathf.Atan2(pin.X, axis + pin.Y - Below(s)));
        });
        model.With(Part("Crosshead", b =>
        {
            b.Add(ModelKit.Box(Steel, new(0.30f, 0.20f, 0.11f), 0.02f), default);
            foreach (int s in new[] { -1, 1 }) b.Add(ModelKit.Box(Brass, new(0.05f, 0.26f, 0.17f), 0.012f), new(s * 0.145f, 0, 0));
            b.Rod(Steel, default, new(0, -1.50f, 0), 0.042f, 16);
        }), (n, s, _) => n.Position = new(0, Below(s), 0));
        // The thin rod that goes down from the shaft to the valve.
        const float valveX = 0.62f, valveRod = 2.15f, valveZ = 0.225f;
        (Vector3 From, Vector3 To) Valve(SteamSigns s)
        {
            var from = new Vector3(Mathf.Cos(s.Turn) * 0.05f, axis - Mathf.Sin(s.Turn) * 0.05f, valveZ);
            return (from, new(valveX, from.Y - Mathf.Sqrt(valveRod * valveRod - (valveX - from.X) * (valveX - from.X)), valveZ));
        }
        model.With(Part("ValveRod", b =>
        {
            b.Rod(Steel, new(0, -valveRod, 0), new(0, -0.14f, 0), 0.018f, 8);
            b.Add(Hoop(Steel, 0.165f, 0.128f, 0.045f, 28), default, AlongZ);
        }), (n, s, _) =>
        {
            var (from, to) = Valve(s);
            n.Position = from;
            n.Rotation = new(0, 0, Mathf.Atan2(to.X - from.X, from.Y - to.Y));
        });
        model.With(Part("Valve", b =>
        {
            b.Add(ModelKit.Disc(Brass, 0.05f, 0.07f, 0.01f, 16), default, AlongZ);
            b.Rod(Steel, default, new(0, -0.45f, -0.04f), 0.020f, 8);
        }), (n, s, _) => n.Position = Valve(s).To);

        model.With(Needle(new(0, 1.50f, bore + 0.135f), 0.22f), (n, s, t) => Point(n, s.Pressure + 0.004f * Mathf.Sin(t * 9)));
        model.With(Part("Throttle", b =>
        {
            b.Rod(Steel, new(0, 0, -0.16f), default, 0.022f, 8);
            Handwheel(b, default, AlongZ, 0.21f, Red);
        }), (n, s, _) => (n.Position, n.Rotation) = (new(-1.0f, deck + 0.49f, 1.17f + 0.08f * s["opening"]), new(0, 0, -5 * s["opening"])));
        // The balls dance on top of the frame, over everything else.
        var balls = Governor();
        model.With(balls, (n, s, _) =>
        {
            Swing(n, s);
            (n.Position, n.Scale) = (new(0, axis + 0.55f, -legZ + 0.02f), Vector3.One * 0.95f);
        });
        // A lamp of its own, before the wheel and high up, by which it is oiled in the evening.
        var opal = new StandardMaterial3D { AlbedoColor = new(1f, 0.80f, 0.50f), Roughness = 0.4f, EmissionEnabled = true, Emission = new(1f, 0.72f, 0.38f), EmissionEnergyMultiplier = 1.8f };
        model.With(Part("Lamp", b =>
        {
            b.Rod(Brass, new(0.62f, top, legZ + 0.1f), new(0.62f, top + 1.0f, 0.95f), 0.022f, 10);
            b.Add(SoftMesh.Ball(opal, 0.12f, 0.12f, 0.12f, 18), new(0.62f, top + 1.10f, 0.98f));
            b.Add(ModelKit.Turned(Brass, 18, 30, (0.05f, 0), (0.09f, 0.03f), (0.06f, 0.05f)), new(0.62f, top + 0.97f, 0.97f));
        }));
        model.AddChild(Lamplight.Of(new OmniLight3D { LightColor = new(1f, 0.76f, 0.46f), OmniRange = 6.5f, LightEnergy = 2.6f, LightSpecular = 0.6f, Position = new(0.7f, top + 1.6f, 2.4f) }, opal));
        return model.Bearing(new(0, axis, -0.60f), 0.15f, 0.21f).Joint("leaking_joint", new(1.46f, 1.5f, 0), 0.14f).Gland(new(0, top + 0.20f, 0.08f)).Drains(new(0, 1.13f, 0.60f), 0.52f, 1.13f - deck);
    }

    /// <summary>A bevel wheel that turns about Y before it is laid as <paramref name="lie"/> says, with its teeth towards +Y at an angle of 45 degrees.</summary>
    private static void Bevel(ModelBuilder b, Vector3 at, Vector3 lie, float radius)
    {
        const int teeth = 18;
        b.Add(ModelKit.Turned(Iron, 36, 30, (0, -0.07f), (radius * 0.45f, -0.07f), (radius * 0.92f, -0.035f), (radius * 0.96f, 0), (radius * 0.70f, radius * 0.24f), (0, radius * 0.24f)), at, lie);
        b.Add(ModelKit.Disc(Brass, radius * 0.40f, 0.20f, 0.012f, 20), at, lie);
        var lay = Basis.FromEuler(new(Mathf.DegToRad(lie.X), Mathf.DegToRad(lie.Y), Mathf.DegToRad(lie.Z)));
        for (int i = 0; i < teeth; i++)
        {
            var turn = lay * new Basis(Vector3.Up, Mathf.Tau * i / teeth) * new Basis(Vector3.Back, Mathf.Pi / 4);
            b.Place(ModelKit.Box(Steel, new(0.10f, 0.045f, Mathf.Tau * radius / teeth * 0.42f), 0.006f, taper: 0.8f), new(turn, at + lay * (new Basis(Vector3.Up, Mathf.Tau * i / teeth) * new Vector3(radius * 0.86f, radius * 0.13f, 0))));
        }
    }
}
