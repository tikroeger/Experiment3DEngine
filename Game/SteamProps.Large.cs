using Godot;
using static SteamModel;

/// <summary>The two machines of <see cref="Sim.LargeMachines"/>, which go from storey to storey, to the cells and work places they have there.</summary>
public static partial class SteamProps
{
    /// <summary>
    /// An upright trunk engine of about 1880 with a wheel of 5.9 m, on 6 by 6 by 3 cells of which it fills a part. The floor is one up from its lowest corner, so that
    /// the wheel (at -Z) dips into a pit and comes through the floor above. The connecting rod goes up into a bright hollow trunk that slides in the cylinder; that is
    /// how it fits under it. In front a pair of toothed wheels hands on to the shaft that leaves at +Z, half a metre lower.
    /// </summary>
    public static SteamModel FlywheelEngine()
    {
        const float floor = 1, axis = 3, crank = 0.5f, throwOf = 0.42f, rod = 1.62f, foot = 4.02f, top = 5.72f, bore = 0.74f, trunk = 0.31f, below = 0.95f, wheelZ = -1f, gearZ = 1.33f;
        var model = new SteamModel { Name = "FlywheelEngine" };
        model.With(Part("Body", b =>
        {
            // On the floor: stone and the bed, open in the middle for the crank.
            b.Add(ModelKit.Box(Stone, new(3.98f, 0.24f, 1.98f), 0.03f), new(0, floor + 0.12f, crank));
            b.Add(ModelKit.Box(Stone, new(3.76f, 0.16f, 1.90f), 0.03f), new(0, floor + 0.32f, crank));
            foreach (int s in new[] { -1, 1 })
            {
                b.Add(ModelKit.Box(Green, new(0.95f, 0.62f, 1.72f), 0.05f), new(s * 1.20f, floor + 0.70f, crank));
                b.Add(ModelKit.Box(Green, new(2.6f, 0.62f, 0.20f), 0.04f), new(0, floor + 0.70f, crank + s * 0.76f));
                b.Add(ModelKit.Box(Brass, new(3.36f, 0.03f, 0.012f), 0.004f), new(0, floor + 0.90f, crank + s * 0.865f));
                for (int i = 0; i < 5; i++) b.Add(ModelKit.Disc(Brass, 0.045f, 0.07f, 0.012f, 6), new(-1.5f + 0.75f * i, floor + 1.03f, crank + s * 0.76f));
            }
            // Bearings before and behind the crank.
            foreach (float z in new[] { crank - 0.62f, crank + 0.60f })
            {
                b.Add(ModelKit.Box(Green, new(0.86f, axis - floor - 1.0f, 0.30f), 0.04f, taper: 0.68f), new(0, (axis + floor + 1.0f) / 2 - 0.02f, z));
                b.Add(ModelKit.Disc(Brass, 0.21f, 0.33f, 0.02f, 28), new(0, axis, z), AlongZ);
                b.Add(ModelKit.Box(Green, new(0.50f, 0.12f, 0.28f), 0.03f), new(0, axis + 0.21f, z));
                Oiler(b, new(0, axis + 0.29f, z));
            }
            // Four round columns carry the cylinder.
            foreach (int sx in new[] { -1, 1 })
                foreach (int sz in new[] { -1, 1 })
                {
                    Vector3 at = new(sx * 0.80f, floor + 1.0f, crank + sz * 0.74f);
                    Turned(b, Steel, at, default, 20, (0.13f, 0), (0.13f, 0.08f), (0.085f, 0.12f), (0.075f, foot - floor - 1.12f), (0.12f, foot - floor - 1.06f), (0.12f, foot - floor - 1.0f));
                }
            b.Add(ModelKit.Box(Green, new(1.92f, 0.14f, 1.84f), 0.04f), new(0, foot + 0.05f, crank));
            // Steam comes at the left, and leaves at the right, both at half a metre over the floor of the cylinder.
            foreach (int s in new[] { -1, 1 })
            {
                b.Rod(Copper, new(s * 0.60f, 4.5f, 0), new(s * 1f, 4.5f, 0), 0.13f, 20);
                b.Rod(Brass, new(s * 0.95f, 4.5f, 0), new(s * 0.995f, 4.5f, 0), 0.19f, 24);
            }
            // The throttle on the bed, where one stands at the right, and the dial over it.
            Turned(b, Green, new(1.50f, floor + 1.0f, crank + 0.5f), default, 24, (0.16f, 0), (0.16f, 0.05f), (0.08f, 0.10f), (0.06f, 0.42f), (0.10f, 0.47f), (0, 0.47f));
            b.Rod(Iron, new(1.50f, floor + 1.55f, crank + 0.44f), new(1.50f, floor + 2.02f, crank + 0.44f), 0.03f, 8);
            Dial(b, new(1.50f, floor + 2.12f, crank + 0.5f), 0.22f, good: 0.60f);
            // The frame of the toothed wheels, and the bearing of the shaft that leaves.
            b.Add(ModelKit.Box(Green, new(0.40f, 2.5f - floor - 0.55f, 0.16f), 0.03f, taper: 0.7f), new(-0.5f, (2.5f + floor + 0.55f) / 2 - 0.05f, 1.42f));
            b.Add(ModelKit.Disc(Brass, 0.14f, 0.16f, 0.015f, 24), new(-0.5f, 2.5f, 1.42f), AlongZ);
            Sunburst(b, new(0, floor + 0.72f, crank + 0.875f), 0.20f);
        }));
        model.With(Part("Cylinder", b =>
        {
            float high = top - foot;
            Turned(b, Iron, new(0, foot + 0.12f, crank), default, 56, (0, 0), (bore + 0.13f, 0), (bore + 0.13f, 0.10f), (bore + 0.04f, 0.12f));
            Turned(b, Wood, new(0, foot + 0.22f, crank), default, 56, (bore + 0.05f, 0), (bore + 0.05f, high - 0.32f));
            for (int i = 0; i < 4; i++) b.Add(Hoop(Brass, bore + 0.066f, bore, 0.05f, 56), new(0, foot + 0.36f + i * (high - 0.60f) / 3, crank));
            Turned(b, Iron, new(0, top - 0.12f, crank), default, 56, (bore + 0.13f, 0), (bore + 0.13f, 0.10f));
            Turned(b, Steel, new(0, top - 0.02f, crank), default, 56, (bore + 0.10f, 0), (bore + 0.10f, 0.05f), (trunk + 0.14f, 0.09f), (trunk + 0.13f, 0.15f), (trunk + 0.02f, 0.16f), (trunk + 0.02f, 0));
            Studs(b, Brass, new(0, top + 0.03f, crank), Vector3.Up, bore + 0.045f, 22, 0.024f);
            Turned(b, Brass, new(0, foot - 0.10f, crank), default, 32, (trunk + 0.02f, 0), (trunk + 0.10f, 0.02f), (trunk + 0.10f, 0.10f), (trunk + 0.02f, 0.12f)); // the packing round the trunk
        }), (n, s, _) => n.Position = new(0, s.Tremble, 0));

        // The shaft turns the other way than the one it drives.
        (Vector3 Pin, float Up) At(SteamSigns s)
        {
            var pin = new Vector3(Mathf.Sin(s.Turn), Mathf.Cos(s.Turn), 0) * throwOf;
            return (pin, pin.Y + Mathf.Sqrt(rod * rod - pin.X * pin.X));
        }
        model.With(Part("Shaft", b =>
        {
            b.Rod(Steel, new(0, 0, wheelZ - 0.42f), new(0, 0, crank - 0.22f), 0.14f, 24);
            b.Rod(Steel, new(0, 0, crank + 0.22f), new(0, 0, gearZ + 0.10f), 0.14f, 24);
            foreach (int s in new[] { -1, 1 })
            {
                b.Add(ModelKit.Box(Steel, new(0.34f, throwOf * 2 + 0.40f, 0.12f), 0.05f), new(0, 0.05f, crank + s * 0.21f));
                b.Add(ModelKit.Box(Steel, new(0.58f, 0.30f, 0.12f), 0.06f), new(0, -0.32f, crank + s * 0.21f));
            }
            b.Rod(Steel, new(0, throwOf, crank - 0.2f), new(0, throwOf, crank + 0.2f), 0.09f, 20);
            Gear(b, new(0, 0, gearZ), 0.354f, 22);
        }, new(0, axis, 0)), (n, s, _) => n.Rotation = new(0, 0, -s.Turn));
        var wheel = Part("Wheel", b => Flywheel(b, 0, 2.93f, 0.62f, 8), new(0, axis, wheelZ));
        model.With(wheel, (n, s, _) => n.Basis = new Basis(Vector3.Back, -s.Turn) * new Basis(Vector3.Up, Mathf.Pi / 2));
        model.With(Part("Out", b =>
        {
            Gear(b, new(0, 0, gearZ), 0.354f, 22);
            b.Rod(Steel, new(0, 0, gearZ - 0.08f), new(0, 0, 1.5f), 0.075f, 18);
        }, new(-0.5f, 2.5f, 0)), (n, s, _) => n.Rotation = new(0, 0, s.Turn + Mathf.Pi / 22));
        model.With(Part("Rod", b =>
        {
            b.Rod(Steel, new(0, 0.14f, 0), new(0, rod - 0.06f, 0), 0.060f, 16);
            b.Add(ModelKit.Disc(Brass, 0.17f, 0.22f, 0.015f, 24), default, AlongZ);
            b.Add(ModelKit.Box(Steel, new(0.38f, 0.12f, 0.17f), 0.02f), new(0, -0.14f, 0));
        }), (n, s, _) =>
        {
            var (pin, up) = At(s);
            n.Position = new Vector3(0, axis, crank) + pin + new Vector3(0, 0.02f * s.Knock * Jerk(s.Turn), 0);
            n.Rotation = new(0, 0, Mathf.Atan2(pin.X, up - pin.Y));
        });
        // A sleeve, open below: the rod swings in it.
        model.With(Part("Trunk", b =>
        {
            Turned(b, Steel, default, default, 40, (trunk, -below), (trunk, 1.35f), (trunk - 0.05f, 1.35f), (trunk - 0.05f, -below), (trunk, -below));
            Turned(b, b.Paint(new(0.01f, 0.01f, 0.01f), 1), new(0, -0.2f, 0), default, 24, (0, 0), (trunk - 0.05f, 0));
        }), (n, s, _) => n.Position = new(0, axis + At(s).Up, crank));
        model.With(Needle(new(1.50f, floor + 2.12f, crank + 0.535f), 0.18f), (n, s, t) => Point(n, s.Pressure + 0.004f * Mathf.Sin(t * 9)));
        model.With(Part("Throttle", b =>
        {
            b.Rod(Steel, new(0, -0.18f, 0), default, 0.022f, 8);
            Handwheel(b, default, default, 0.20f);
        }), (n, s, _) => (n.Position, n.Rotation) = (new(1.50f, floor + 1.50f + 0.10f * s["opening"], crank + 0.5f), new(0, 5 * s["opening"], 0)));
        var balls = Governor();
        model.With(Part("Stand", b => Turned(b, Green, new(-1.45f, floor + 1.0f, crank + 0.35f), default, 24, (0.20f, 0), (0.20f, 0.06f), (0.10f, 0.12f), (0.075f, 0.50f), (0.13f, 0.56f), (0, 0.56f))));
        model.With(balls, (n, s, _) =>
        {
            Swing(n, s);
            (n.Position, n.Scale) = (new(-1.45f, floor + 1.56f, crank + 0.35f), Vector3.One * 1.25f);
        });
        return model.Bearing(new(0, axis, crank + 0.60f), 0.21f, 0.33f).Joint("leaking_joint", new(-0.95f, 4.62f, 0), 0.14f);
    }

    /// <summary>A spur wheel facing Z.</summary>
    private static void Gear(ModelBuilder b, Vector3 at, float radius, int teeth)
    {
        b.Add(ModelKit.Disc(Iron, radius - 0.02f, 0.14f, 0.01f, 40), at, AlongZ);
        b.Add(ModelKit.Disc(Brass, radius * 0.36f, 0.17f, 0.012f, 24), at, AlongZ);
        for (int i = 0; i < teeth; i++)
        {
            var turn = new Basis(Vector3.Back, Mathf.Tau * i / teeth);
            b.Place(ModelKit.Box(Steel, new(Mathf.Tau * radius / teeth * 0.46f, 0.06f, 0.14f), 0.008f, taper: 0.7f), new(turn, at + turn * new Vector3(0, radius, 0)));
        }
    }

    /// <summary>
    /// A water-tube boiler of 9 m on three by three cells: the fire below, behind it brickwork up to the top, before that a bank of tubes that one sees from the walks, and across on
    /// top the drum with its glass, dial and valve. A second dial below tells the stoker the same. Front at +Z.
    /// </summary>
    public static SteamModel DrumBoiler()
    {
        const float front = 1.5f, low = 2f, drumY = 8.45f, drumZ = 0.62f, radius = 0.52f;
        var model = new SteamModel { Name = "DrumBoiler" };
        var tube = new StandardMaterial3D { AlbedoColor = new(0.25f, 0.20f, 0.18f), Metallic = 0.7f, Roughness = 0.42f };
        model.With(Part("Body", b =>
        {
            b.Add(ModelKit.Box(Bricks, new(2.94f, low - 0.06f, 2.86f), 0.02f), new(0, low / 2, -0.03f));
            b.Add(ModelKit.Box(Stone, new(3f, 0.16f, 3f), 0.02f), new(0, 0.08f, 0));
            b.Add(ModelKit.Box(Iron, new(2.98f, 0.10f, 2.98f), 0.02f), new(0, low - 0.05f, 0));
            b.Add(ModelKit.Box(Iron, new(2.86f, 1.76f, 0.08f), 0.02f), new(0, 1.03f, front - 0.06f));
            foreach (float x in new[] { -1.40f, -0.55f, 0.55f, 1.40f })
            {
                b.Add(ModelKit.Box(Green, new(0.10f, 1.80f, 0.10f), 0.02f), new(x, 1.02f, front - 0.03f));
                for (int i = 0; i < 6; i++) b.Add(ModelKit.Disc(Brass, 0.022f, 0.03f, 0.006f, 6), new(x, 0.28f + 0.30f * i, front + 0.025f), AlongZ);
            }
            // The mouth for the ashes at the right.
            b.Add(ModelKit.Box(Iron, new(0.66f, 0.72f, 0.06f), 0.02f), new(0.98f, 0.52f, front - 0.01f));
            b.Add(ModelKit.Box(b.Paint(new(0.012f, 0.010f, 0.010f), 1), new(0.50f, 0.46f, 0.07f), 0.01f), new(0.98f, 0.42f, front));
            // The dial for the stoker.
            Dial(b, new(-0.98f, 1.42f, front + 0.02f), 0.24f);
            Pipe(b, Copper, 0.022f, new(-1.30f, 1.42f, front - 0.02f), new(-1.44f, 1.42f, 1.36f), new(-1.44f, drumY, 0.9f));
            // Brickwork at the back, with irons.
            b.Add(ModelKit.Box(Bricks, new(2.90f, 6.0f, 1.74f), 0.02f), new(0, low + 3f, -0.60f));
            foreach (float y in new[] { 3.9f, 5.9f, 7.95f }) b.Add(ModelKit.Box(Stone, new(2.98f, 0.16f, 1.84f), 0.02f), new(0, y, -0.58f));
            foreach (int s in new[] { -1, 1 })
                foreach (float z in new[] { -1.2f, 0f })
                {
                    b.Add(ModelKit.Box(Iron, new(0.05f, 5.9f, 0.16f), 0.012f), new(s * 1.46f, low + 3f, z));
                    foreach (float y in new[] { 2.8f, 4.8f, 6.8f }) b.Add(ModelKit.Disc(Brass, 0.05f, 0.05f, 0.012f, 8), new(s * 1.485f, y, z), AlongX);
                }
            // The lower header, and the drum with its heads.
            b.Rod(Iron, new(-1.36f, low + 0.26f, drumZ), new(1.36f, low + 0.26f, drumZ), 0.22f, 28);
            foreach (int s in new[] { -1, 1 }) b.Rod(Brass, new(s * 1.36f, low + 0.26f, drumZ), new(s * 1.40f, low + 0.26f, drumZ), 0.24f, 28);
            var coat = Stuff.Enamel(new(0.075f, 0.055f, 0.045f), 0.5f);
            b.Add(ModelKit.Turned(coat, 48, 25, (0, -1.49f), (radius * 0.6f, -1.47f), (radius, -1.36f), (radius, 1.36f), (radius * 0.6f, 1.47f), (0, 1.49f)), new(0, drumY, drumZ), AlongX);
            foreach (float x in new[] { -1.25f, -0.42f, 0.42f, 1.25f }) b.Add(Hoop(Brass, radius + 0.014f, radius - 0.02f, 0.06f, 48), new(x, drumY, drumZ), AlongX);
            foreach (int s in new[] { -1, 1 }) b.Add(ModelKit.Box(Iron, new(0.14f, 0.50f, 0.60f), 0.02f), new(s * 1.0f, 8.12f, -0.02f));
            WaterGlass(b, new(-0.22f, drumY, drumZ + radius + 0.10f), 0.40f);
            Dial(b, new(0.18f, drumY + 0.02f, drumZ + radius + 0.09f), 0.17f);
            Turned(b, Iron, new(0.85f, drumY + radius - 0.04f, drumZ), default, 24, (0.15f, 0), (0.15f, 0.05f), (0.09f, 0.08f), (0.09f, 0.24f), (0.14f, 0.26f), (0.14f, 0.40f), (0, 0.43f));
            Sunburst(b, new(0, 7.95f, 0.36f), 0.22f);
            // The uptake behind.
            Turned(b, Soot, new(0, 8.0f, -1f), default, 32, (0.46f, 0), (0.46f, 0.10f), (0.30f, 0.34f), (0.30f, 0.98f), (0.36f, 0.98f), (0.36f, 1.04f), (0.27f, 1.04f), (0.27f, 0.80f));
            // A walk's worth of doors in the brickwork, to sweep the tubes from both floors.
            foreach (int s in new[] { -1, 1 }) foreach (float y in new[] { 4.9f, 6.9f }) b.Add(ModelKit.Box(Iron, new(0.05f, 0.50f, 0.42f), 0.02f), new(s * 1.47f, y, -0.60f));
        }));
        // The tubes: the front row bends into the drum, a second stands behind it.
        model.With(Part("Tubes", b =>
        {
            for (int i = 0; i < 13; i++)
            {
                float x = -1.26f + 0.21f * i;
                PropKit.Curve(b, tube, 0.050f, new(x, low + 0.40f, drumZ + 0.08f), new(x, low + 0.9f, drumZ + 0.24f), new(x, 7.2f, drumZ + 0.24f), new(x, 7.98f, drumZ + 0.08f));
                if (i < 12) b.Rod(tube, new(x + 0.105f, low + 0.40f, drumZ - 0.06f), new(x + 0.105f, 8.0f, drumZ - 0.06f), 0.050f, 10);
            }
            foreach (float y in new[] { 3.4f, 5.2f, 7.0f }) b.Add(ModelKit.Box(Iron, new(2.72f, 0.07f, 0.05f), 0.01f), new(0, y, drumZ + 0.31f));
        }));
        Hearth(model, new(0, 1.16f, front - 0.01f), 0.50f, 6, 3);
        model.With(Needle(new(-0.98f, 1.42f, front + 0.055f), 0.19f), (n, s, t) => Point(n, s.Pressure + 0.004f * Mathf.Sin(t * 9)));
        model.With(Needle(new(0.18f, drumY + 0.02f, drumZ + radius + 0.125f), 0.14f), (n, s, t) => Point(n, s.Pressure + 0.004f * Mathf.Sin(t * 9)));
        model.With(Water(0.40f, new(-0.22f, drumY - 0.20f, drumZ + radius + 0.115f)), (n, s, t) => Level(n, s, t));
        model.With(Ember(m => ModelKit.Box(m, new(0.46f, 0.12f, 0.03f), 0.02f), new(0.98f, 0.27f, front + 0.03f), 0.4f), (n, s, t) => Burn(n, 0.55f * s.Heat, t + 3, 1.6f));
        return model.Smokes(new(0, 9.1f, -1f), 0.30f);
    }

    /// <summary>What is left of a <see cref="DrumBoiler"/> after its drum has gone up: the hearth, brickwork broken off in steps, tubes bent outwards, and half of the drum lying on them.</summary>
    public static Node3D TornDrumBoiler()
    {
        var torn = Part("Torn", Wreckage);
        torn.RotationDegrees = new(0, 180, 0); // as the whole one is turned for the simulation
        return torn;
    }

    private static void Wreckage(ModelBuilder b)
    {
        var burnt = b.Paint(new(0.055f, 0.050f, 0.048f), 0.9f);
        var glow = b.Paint(new(1f, 0.38f, 0.10f), 0.8f, 1.6f);
        b.Add(ModelKit.Box(Bricks, new(2.94f, 1.9f, 2.86f), 0.02f), new(0, 0.95f, -0.03f));
        b.Add(ModelKit.Box(Iron, new(2.86f, 1.5f, 0.08f), 0.02f), new(0, 0.90f, 1.46f), new(7, 0, 2));
        b.Add(ModelKit.Box(burnt, new(1.0f, 0.8f, 0.10f), 0.02f), new(0, 1.0f, 1.50f), new(7, 0, 2));
        // The walls behind, as high as they still stand.
        float[] left = { 5.6f, 4.9f, 5.2f, 3.8f, 3.1f, 3.5f, 2.6f, 3.0f, 4.1f, 4.6f };
        for (int i = 0; i < left.Length; i++)
        {
            float x = -1.305f + 0.29f * i;
            b.Add(ModelKit.Box(Bricks, new(0.29f, left[i] - 1.9f, 0.34f), 0.01f), new(x, (left[i] + 1.9f) / 2, -1.28f));
            if (i % 3 == 0) b.Add(ModelKit.Box(Bricks, new(0.26f, 0.13f, 0.30f), 0.015f), new(x + 0.05f, left[i] + 0.05f, -1.26f), new(0, 25, 8));
        }
        foreach (int s in new[] { -1, 1 })
            for (int i = 0; i < 5; i++)
            {
                float high = (s < 0 ? 5.0f : 4.0f) - 0.62f * i + 0.25f * (i % 2);
                b.Add(ModelKit.Box(Bricks, new(0.30f, high - 1.9f, 0.27f), 0.01f), new(s * 1.30f, (high + 1.9f) / 2, -0.98f + 0.27f * i));
            }
        // Tubes, each bent its own way.
        for (int i = 0; i < 11; i++)
        {
            float x = -1.15f + 0.23f * i, high = 1.5f + 0.55f * (i * 7 % 4), out_ = 0.35f + 0.22f * (i * 5 % 4), aside = x * 0.45f + 0.12f * (i % 3 - 1);
            PropKit.Curve(b, burnt, 0.050f, new(x, 1.9f, 0.62f), new(x, 1.9f + high * 0.5f, 0.66f), new(x + aside * 0.5f, 1.9f + high * 0.85f, 0.66f + out_ * 0.5f), new(x + aside, 1.9f + high, 0.66f + out_));
        }
        // Half of the drum, open to the side at which it tore.
        var lies = new Transform3D(Basis.FromEuler(new(0.25f, 0.5f, -0.42f)), new(-0.35f, 2.75f, -0.15f));
        b.Place(ModelKit.Turned(burnt, 36, 25, (0, -0.95f), (0.32f, -0.92f), (0.52f, -0.80f), (0.54f, 0.35f), (0.60f, 0.62f), (0.55f, 0.60f), (0.48f, 0.30f), (0.46f, -0.70f), (0, -0.80f)), lies * new Transform3D(new Basis(Vector3.Back, -Mathf.Pi / 2), Vector3.Zero));
        for (int i = 0; i < 14; i++)
        {
            var at = Vector3.Right.Rotated(Vector3.Up, i * 2.4f) * 1.25f * Mathf.Sqrt(i / 14f);
            b.Add(ModelKit.Box(i % 4 == 0 ? glow : i % 3 == 0 ? Bricks : burnt, new(0.28f, 0.16f + 0.03f * (i % 3), 0.20f), 0.03f), at + new Vector3(0, 1.98f, 0.1f), new(17 * i, 35 * i, 9 * i));
        }
    }
}
