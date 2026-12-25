using Godot;
using static SteamModel;

/// <summary>The boilers and engines of the plant's later years, as the simulation has them in PlantKit.AddWorksTo.</summary>
public static partial class SteamProps
{
    /// <summary>Machines whose models bring the shaft that runs through their cells.</summary>
    public static readonly string[] OwnShafts = { "high_cylinder", "middle_cylinder", "low_cylinder" };

    /// <summary>
    /// A water-tube boiler of about 1900 on two cells by three, four high: below the fire, over it a front of steel headers in which each tube has its own lid, on top the drum, end on. Its flue goes off
    /// at the back, at the right as seen from the front.
    /// </summary>
    public static SteamModel TubeBoiler()
    {
        const float front = 1.40f, drum = 3.42f, radius = 0.46f, casing = 2.86f;
        var model = new SteamModel { Name = "TubeBoiler" };
        model.With(Part("Body", b =>
        {
            b.Add(ModelKit.Box(Bricks, new(1.92f, casing, 2.70f), 0.02f), new(0, casing / 2, -0.10f));
            b.Add(ModelKit.Box(Stone, new(2f, 0.14f, 2.94f), 0.02f), new(0, 0.07f, 0));
            b.Add(ModelKit.Box(Stone, new(2f, 0.12f, 2.80f), 0.02f), new(0, casing, -0.08f));
            foreach (int s in new[] { -1, 1 })
                foreach (float z in new[] { -1.15f, -0.20f, 0.85f })
                {
                    b.Add(ModelKit.Box(Iron, new(0.05f, casing - 0.1f, 0.14f), 0.012f), new(s * 0.965f, casing / 2, z));
                    foreach (float y in new[] { 0.5f, 1.5f, 2.6f }) b.Add(ModelKit.Disc(Brass, 0.04f, 0.04f, 0.01f, 8), new(s * 0.985f, y, z), AlongX);
                }
            // The iron front with its green ribs, two mouths wide.
            b.Add(ModelKit.Box(Iron, new(1.90f, casing - 0.10f, 0.07f), 0.02f), new(0, casing / 2, front - 0.06f));
            foreach (float x in new[] { -0.92f, 0f, 0.92f }) b.Add(ModelKit.Box(Green, new(0.09f, casing - 0.1f, 0.10f), 0.02f), new(x, casing / 2, front - 0.03f));
            foreach (float y in new[] { 0.16f, 1.38f, 2.80f }) b.Add(ModelKit.Box(Green, new(1.92f, 0.08f, 0.10f), 0.02f), new(0, y, front - 0.03f));
            foreach (float x in new[] { -0.92f, 0f, 0.92f }) foreach (float y in new[] { 0.16f, 0.76f, 1.38f, 2.09f, 2.80f }) b.Add(ModelKit.Disc(Brass, 0.028f, 0.04f, 0.008f, 8), new(x, y, front + 0.03f), AlongZ);
            // The lids of the tubes, in rows that are set off against each other.
            foreach (int s in new[] { -1, 1 })
                for (int row = 0; row < 6; row++)
                    for (int i = 0; i < 4; i++)
                    {
                        Vector3 at = new(s * 0.46f + (i - 1.5f) * 0.185f + (row % 2 - 0.5f) * 0.05f, 1.56f + row * 0.215f, front - 0.01f);
                        b.Add(ModelKit.Disc(Steel, 0.072f, 0.045f, 0.01f, 14), at, AlongZ);
                        b.Add(ModelKit.Disc(Brass, 0.026f, 0.08f, 0.006f, 6), at, AlongZ);
                    }
            // The drum on its saddles, and two stout pipes down to the headers.
            var coat = Stuff.Enamel(new(0.075f, 0.055f, 0.045f), 0.5f);
            b.Add(ModelKit.Turned(coat, 48, 25, (0, -1.44f), (radius * 0.6f, -1.42f), (radius, -1.30f), (radius, 1.28f), (radius * 0.6f, 1.40f), (0, 1.42f)), new(0, drum, 0), AlongZ);
            foreach (float z in new[] { -1.15f, -0.35f, 0.45f, 1.18f }) b.Add(Hoop(Brass, radius + 0.014f, radius - 0.02f, 0.05f, 48), new(0, drum, z), AlongZ);
            foreach (float z in new[] { -0.85f, 0.75f }) b.Add(ModelKit.Box(Iron, new(0.80f, 0.24f, 0.12f), 0.02f), new(0, casing + 0.10f, z));
            foreach (int s in new[] { -1, 1 }) Pipe(b, Copper, 0.065f, new(s * 0.30f, drum - 0.30f, 1.20f), new(s * 0.62f, drum - 0.34f, 1.30f), new(s * 0.62f, casing - 0.06f, 1.30f));
            WaterGlass(b, new(-0.17f, drum + 0.02f, 1.47f), 0.36f);
            Dial(b, new(0.17f, drum + 0.04f, 1.45f), 0.16f);
            // The collar of the flue.
            b.Add(ModelKit.Box(Iron, new(0.94f, 0.94f, 0.06f), 0.02f), new(0.5f, 0.5f, -1.47f));
        }));
        foreach (int s in new[] { -1, 1 }) Hearth(model, new(s * 0.46f, 0.86f, front), 0.27f);
        model.With(Needle(new(0.17f, drum + 0.04f, 1.485f), 0.13f), (n, s, t) => Point(n, s.Pressure + 0.004f * Mathf.Sin(t * 9)));
        return model.With(Water(0.36f, new(-0.17f, drum - 0.16f, 1.485f)), (n, s, t) => Level(n, s, t));
    }

    /// <summary>
    /// A mill engine with valves that drop, about 1890: five cells long, two deep, two high. Steam comes at -X into the first cell of the back row, the exhaust goes up there, and the shaft leaves at +Z from
    /// the fourth cell. Its wheel is 2.9 m high and stands in the back row in a pit, so it wants solid ground. On the cylinder a plate rocks to and fro and works four valves by four thin rods.
    /// </summary>
    public static SteamModel DropValveEngine()
    {
        // Built with the shaft along X and the cylinder at +Z, as the slide engine, then turned.
        var model = new SteamModel { Name = "DropValveEngine" };
        var inner = DropValves();
        inner.RotationDegrees = new(0, -90, 0);
        return model.Also(inner);
    }

    private static SteamModel DropValves()
    {
        const float axis = 0.5f, shaftZ = -1f, throwOf = 0.36f, rod = 1.30f, bore = 0.30f, middle = 1.86f, half = 0.42f, x = 0.36f, wheel = 1.47f, wheelX = -0.58f, plateX = x + bore + 0.15f, ahead = 1.7f;
        var model = new SteamModel { Name = "DropValves" };
        model.With(Part("Body", b =>
        {
            b.Add(ModelKit.Box(Stone, new(1.16f, 0.08f, 4.94f), 0.02f), new(0.40f, 0.04f, 0));
            b.Add(ModelKit.Box(Stone, new(1.06f, 0.07f, 4.84f), 0.02f), new(0.40f, 0.11f, 0));
            // The pit: as long as the wheel is where it goes through the floor.
            float reach = Mathf.Sqrt(wheel * wheel - axis * axis) + 0.06f, near = Mathf.Max(-2.47f, shaftZ - reach);
            float end = shaftZ + reach, centre = (near + end) / 2, length = end - near;
            b.Add(ModelKit.Box(b.Paint(new(0.006f, 0.005f, 0.005f), 1), new(0.52f, 0.012f, length), 0.004f), new(wheelX, 0.010f, centre));
            foreach (int s in new[] { -1, 1 })
            {
                b.Add(ModelKit.Box(Brass, new(0.03f, 0.06f, length + 0.04f), 0.01f), new(wheelX + s * 0.27f, 0.03f, centre));
                b.Add(ModelKit.Box(Brass, new(0.57f, 0.06f, 0.03f), 0.01f), new(wheelX, 0.03f, centre + s * length / 2));
            }
            Rail(b, new(wheelX, 0, 0.62f), new(wheelX, 0, 1.45f));
            // Frame and bearings.
            foreach (float side in new[] { x - 0.30f, x + 0.30f }) b.Add(ModelKit.Box(Green, new(0.13f, 0.20f, 3.70f), 0.03f), new(side, 0.24f, 0.30f));
            foreach (float z in new[] { -1.52f, 0.95f, 2.12f }) b.Add(ModelKit.Box(Green, new(0.72f, 0.18f, 0.12f), 0.03f), new(x, 0.23f, z));
            b.Add(ModelKit.Box(Green, new(0.50f, 0.16f, 0.72f), 0.03f), new(x, 0.23f, middle));
            foreach (float bx in new[] { x - 0.32f, x + 0.36f })
            {
                b.Add(ModelKit.Box(Green, new(0.17f, 0.24f, 0.46f), 0.03f, taper: 0.8f), new(bx, 0.42f, shaftZ));
                b.Add(ModelKit.Disc(Brass, 0.135f, 0.19f, 0.015f, 28), new(bx, axis, shaftZ), AlongX);
                b.Add(ModelKit.Box(Green, new(0.14f, 0.07f, 0.34f), 0.02f), new(bx, axis + 0.13f, shaftZ));
                Oiler(b, new(bx, axis + 0.17f, shaftZ));
            }
            foreach (float y in new[] { -0.13f, 0.13f }) b.Add(ModelKit.Box(Steel, new(0.15f, 0.035f, 1.06f), 0.008f), new(x, axis + y, shaftZ + rod));
            foreach (float z in new[] { -0.52f, 0.52f }) b.Add(ModelKit.Box(Green, new(0.20f, 0.38f, 0.07f), 0.015f), new(x, axis - 0.05f, shaftZ + rod + z));
            foreach (float z in new[] { -0.25f, 0.25f }) Oiler(b, new(x, axis + 0.16f, shaftZ + rod + z));
            // Steam in at the end of the back row, into the cylinder from behind; the exhaust from it up.
            b.Rod(Copper, new(-0.5f, axis, 2.5f), new(-0.5f, axis, 2.28f), 0.13f, 20);
            b.Rod(Brass, new(-0.5f, axis, 2.495f), new(-0.5f, axis, 2.45f), 0.19f, 24);
            Pipe(b, Copper, 0.12f, new(-0.5f, axis, 2.30f), new(-0.5f, axis, 2.02f), new(x - 0.2f, axis, 2.02f));
            b.Add(SoftMesh.Ball(Iron, 0.17f, 0.17f, 0.17f, 24), new(-0.5f, axis, 2.24f));
            Pipe(b, Copper, 0.13f, new(x - 0.10f, axis + 0.36f, 2f), new(-0.5f, axis + 0.36f, 2f), new(-0.5f, 2f, 2f));
            b.Rod(Brass, new(-0.5f, 1.95f, 2f), new(-0.5f, 1.995f, 2f), 0.20f, 24);
            b.Place(ModelKit.Box(Brass, new(0.012f, 0.13f, 0.62f), 0.004f), new(Basis.Identity, new(x + 0.371f, 0.25f, -0.25f)));
            // The foot of the governor.
            Turned(b, Green, new(x, 0.14f, -2.10f), default, 28, (0.21f, 0), (0.21f, 0.06f), (0.15f, 0.10f), (0.09f, 0.20f), (0.07f, 0.78f), (0.11f, 0.84f), (0.11f, 0.88f), (0, 0.88f));
            foreach (var (y, r) in new[] { (0.24f, 0.155f), (0.92f, 0.085f) }) b.Add(Hoop(Brass, r, r - 0.05f, 0.03f, 28), new(x, y, -2.10f));
            b.Rod(Steel, new(x, 0.42f, -2.05f), new(x, 0.42f, -1.10f), 0.018f, 8);
        }));
        model.With(Part("Cylinder", b =>
        {
            Turned(b, Stuff.Of(Laid.Boards, Mahogany, Mahogany.Darkened(0.6f), 0.1f), new(x, axis, middle), AlongZ, 44, (bore + 0.05f, -half), (bore + 0.05f, half));
            foreach (float z in new[] { -0.34f, -0.12f, 0.12f, 0.34f }) b.Add(Hoop(Brass, bore + 0.062f, bore, 0.035f, 44), new(x, axis, middle + z), AlongZ);
            foreach (int s in new[] { -1, 1 })
            {
                b.Add(ModelKit.Turned(Steel, 44, 35, (bore + 0.08f, 0), (bore + 0.08f, 0.05f), (bore * 0.78f, 0.07f), (bore * 0.34f, 0.11f), (0, 0.11f)), new(x, axis, middle + s * half), new(s * 90, 0, 0));
                Studs(b, Brass, new(x, axis, middle + s * (half + 0.055f)), Vector3.Back, bore + 0.035f, 16, 0.018f);
                // The four valves lie across the cylinder at its corners.
                foreach (int up in new[] { -1, 1 })
                {
                    Vector3 at = new(x, axis + up * (bore + 0.01f), middle + s * (half - 0.09f));
                    b.Rod(Green, at - Vector3.Right * 0.30f, at + Vector3.Right * 0.36f, 0.085f, 18);
                    b.Rod(Brass, at + Vector3.Right * 0.36f, at + Vector3.Right * 0.40f, 0.065f, 16);
                }
            }
        }), (n, s, _) => n.Position = new(0, 0, 0.8f * s.Tremble));
        // The plate that rocks, with its four rods; each reaches to the arm of its valve.
        static float Rocks(SteamSigns s) => 0.42f * Mathf.Sin(s.Turn + ahead);
        model.With(Part("Plate", b =>
        {
            b.Add(ModelKit.Disc(Steel, 0.15f, 0.03f, 0.006f, 32), default, AlongX);
            b.Add(Hoop(Brass, 0.15f, 0.125f, 0.036f, 32), default, AlongX);
            b.Add(ModelKit.Disc(Brass, 0.045f, 0.08f, 0.01f, 16), default, AlongX);
            b.Add(ModelKit.Box(Steel, new(0.03f, 0.20f, 0.04f), 0.01f), new(0, -0.20f, 0));
        }, new(plateX + 0.02f, axis, middle)), (n, s, _) => n.Rotation = new(Rocks(s), 0, 0));
        for (int i = 0; i < 4; i++)
        {
            int up = i < 2 ? 1 : -1, side = i % 2 == 0 ? -1 : 1;
            Vector3 valve = new(plateX + 0.04f, axis + up * (bore + 0.01f), middle + side * (half - 0.09f)), hub = new(plateX + 0.04f, axis, middle);
            const float arm = 0.12f;
            float held = Mathf.Atan2(up * 0.6f, side), reach = new Vector2(side * (half - 0.09f), up * (bore + 0.01f)).Length() - 0.16f;
            var bar = Part($"Link{i}", b => { b.Rod(Steel, new(0, 0, -0.5f), new(0, 0, 0.5f), 0.011f, 8); });
            var lever = Part($"Arm{i}", b =>
            {
                b.Rod(Brass, default, new(0, 0, arm), 0.018f, 8);
                b.Add(ModelKit.Disc(Brass, 0.030f, 0.04f, 0.006f, 12), default, AlongX);
                b.Add(ModelKit.Disc(Steel, 0.022f, 0.04f, 0.006f, 12), new(0, 0, arm), AlongX);
            }, valve);
            Vector3 On(SteamSigns s) => hub + new Vector3(0, Mathf.Sin(held - Rocks(s)), Mathf.Cos(held - Rocks(s))) * 0.125f;
            // The end of the arm keeps its distance from the plate as well as it can: the valve turns by what the rod pushes it.
            float rest = Mathf.Atan2(-up, 0); // straight towards the middle line
            Vector3 End(SteamSigns s) { float a = rest + side * up * 0.9f * Rocks(s); return valve + new Vector3(0, Mathf.Sin(a), Mathf.Cos(a)) * arm; }
            model.With(lever, (n, s, _) => n.Rotation = new(-(rest + side * up * 0.9f * Rocks(s)), 0, 0));
            model.With(bar, (n, s, _) =>
            {
                Vector3 a = On(s), c = End(s), way = c - a;
                n.Transform = new(new Basis(Vector3.Right, -Mathf.Atan2(way.Y, way.Z)) * Basis.FromScale(new(1, 1, way.Length())), (a + c) / 2);
            });
        }
        model.With(Part("Wheel", b =>
        {
            Flywheel(b, wheelX, wheel, 0.40f, 8);
            b.Rod(Steel, new(wheelX - 0.28f, 0, 0), new(x - 0.12f, 0, 0), 0.075f, 22);
            b.Rod(Steel, new(x + 0.12f, 0, 0), new(1f, 0, 0), 0.075f, 22);
            foreach (int s in new[] { -1, 1 })
            {
                b.Add(ModelKit.Box(Steel, new(0.05f, 0.18f, throwOf + 0.20f), 0.02f), new(x + s * 0.12f, 0, throwOf / 2));
                b.Add(ModelKit.Disc(Steel, 0.20f, 0.05f, 0.01f, 32), new(x + s * 0.12f, 0, -0.10f), AlongX);
            }
            b.Rod(Steel, new(x - 0.12f, 0, throwOf), new(x + 0.12f, 0, throwOf), 0.05f, 16);
            b.Add(ModelKit.Disc(Brass, 0.16f, 0.06f, 0.01f, 32), new Vector3(plateX - 0.02f, 0, 0) + Vector3.Back.Rotated(Vector3.Right, ahead) * 0.07f, AlongX);
        }, new(0, axis, shaftZ)), (n, s, _) => n.Rotation = new(s.Turn, 0, 0));
        // From the eccentric to the foot of the plate, along the engine.
        model.With(Part("Drive", b => b.Rod(Steel, new(0, 0, -0.5f), new(0, 0, 0.5f), 0.016f, 8)), (n, s, _) =>
        {
            Vector3 a = new Vector3(plateX, axis, shaftZ) + new Vector3(0, -Mathf.Sin(s.Turn + ahead), Mathf.Cos(s.Turn + ahead)) * 0.07f;
            Vector3 c = new Vector3(plateX, axis, middle) + new Vector3(0, -Mathf.Cos(Rocks(s)), -Mathf.Sin(Rocks(s))) * 0.29f;
            Vector3 way = c - a;
            n.Transform = new(new Basis(Vector3.Right, -Mathf.Atan2(way.Y, way.Z)) * Basis.FromScale(new(1, 1, way.Length())), (a + c) / 2);
        });
        model.With(Part("Rod", b =>
        {
            b.Add(SoftMesh.Loft(Steel, new Ring[] { new(0.08f, 0.030f, 0.030f), new(rod / 2, 0.045f, 0.045f), new(rod - 0.06f, 0.030f, 0.030f) }, 14), default, AlongZ);
            foreach (var (z, r) in new[] { (0f, 0.095f), (rod, 0.06f) })
            {
                b.Add(ModelKit.Box(Steel, new(0.09f, r * 2.1f, r * 2.3f), 0.02f), new(0, 0, z));
                b.Add(ModelKit.Disc(Brass, r * 0.80f, 0.105f, 0.01f, 20), new(0, 0, z), AlongX);
            }
        }), (n, s, _) =>
        {
            var (pin, _, lean) = Crank(s.Turn, throwOf, rod);
            (n.Position, n.Rotation) = (new Vector3(x, axis, shaftZ) + pin + new Vector3(0, 0.015f * s.Knock * Jerk(s.Turn), 0), new(lean, 0, 0));
        });
        model.With(Part("Crosshead", b =>
        {
            b.Add(ModelKit.Box(Steel, new(0.17f, 0.22f, 0.22f), 0.02f), default);
            foreach (float y in new[] { -0.105f, 0.105f }) b.Add(ModelKit.Box(Brass, new(0.18f, 0.03f, 0.28f), 0.008f), new(0, y, 0));
            b.Rod(Steel, default, new(0, 0, 1.0f), 0.034f, 14);
        }), (n, s, _) => n.Position = new(x, axis, shaftZ + Crank(s.Turn, throwOf, rod).Reach));
        var balls = Governor();
        model.With(balls, (n, s, _) =>
        {
            Swing(n, s);
            (n.Position, n.Scale) = (new(x, 1.0f, -2.10f), Vector3.One * 0.95f);
        });
        return model.Gland(new(x, axis + 0.08f, middle - half - 0.12f)).Bearing(new(x + 0.36f, axis, shaftZ), 0.135f, 0.19f).Joint("leaking_joint", new(-0.5f, axis + 0.14f, 2.44f), 0.12f);
    }

    /// <summary>
    /// One of the three cylinders that stand in a row over one shaft, on two cells: steam comes at -X into the upper cell, the exhaust goes up over the second one, and the shaft runs through at half a metre.
    /// They have the same bed and legs, so that a row of them is one engine; what differs is the cylinder, which is the wider the lower the pressure in it, and the number on it.
    /// </summary>
    /// <param name="stage">1 for high pressure, 2 for the middle, 3 for low.</param>
    public static SteamModel RowCylinder(int stage)
    {
        bool low = stage == 3;
        // The low one is three cells high and two deep, with its shaft in the back row.
        float axisZ = low ? -0.5f : 0, z = low ? -0.42f : 0, bore = stage == 1 ? 0.19f : stage == 2 ? 0.29f : 0.47f, tall = low ? 3f : 2f, foot = low ? 1.62f : 1.18f, head = low ? 2.62f : 1.84f;
        const float axis = 0.5f, throwOf = 0.16f;
        float rod = low ? 0.78f : 0.46f, ahead = (stage - 1) * Mathf.Tau / 3;
        var model = new SteamModel { Name = $"Cylinder{stage}" };
        model.With(Part("Body", b =>
        {
            float deep = low ? 1.96f : 0.96f, middle = 0;
            b.Add(ModelKit.Box(Stone, new(1.99f, 0.10f, deep), 0.015f), new(0, 0.05f, middle));
            foreach (int s in new[] { -1, 1 })
            {
                b.Add(ModelKit.Box(Green, new(1.94f, 0.16f, 0.12f), 0.02f), new(0, 0.18f, axisZ + s * 0.36f));
                b.Add(ModelKit.Box(Green, new(0.12f, 0.16f, 0.80f), 0.02f), new(s * 0.86f, 0.18f, axisZ));
                // Bearings, and legs that lean together under the cylinder.
                b.Add(ModelKit.Box(Green, new(0.13f, 0.26f, 0.34f), 0.02f, taper: 0.75f), new(s * 0.40f, 0.36f, axisZ));
                b.Add(ModelKit.Disc(Brass, 0.105f, 0.15f, 0.012f, 24), new(s * 0.40f, axis, axisZ), AlongX);
                Oiler(b, new(s * 0.40f, axis + 0.11f, axisZ));
                foreach (int f in new[] { -1, 1 })
                {
                    Vector3 down = new(s * 0.60f, 0.26f, axisZ + f * 0.36f), up = new(s * Mathf.Max(0.26f, bore * 0.75f), foot, z + f * (low ? 0.36f : 0.27f));
                    var way = up - down;
                    b.Place(ModelKit.Box(Green, new(0.10f, way.Length(), 0.11f), 0.02f, taper: 0.85f), new(new Basis(new Quaternion(Vector3.Up, way.Normalized())), (down + up) / 2));
                    b.Add(ModelKit.Disc(Brass, 0.030f, 0.05f, 0.008f, 6), down + new Vector3(s * 0.10f, 0.02f, 0));
                }
            }
            b.Add(ModelKit.Box(Green, new(Mathf.Max(0.72f, bore * 2 + 0.16f), 0.07f, low ? 0.98f : 0.74f), 0.02f), new(0, foot, z));
            b.Add(ModelKit.Box(Steel, new(0.12f, 2 * throwOf + 0.26f, 0.03f), 0.006f), new(0, axis + rod, z - 0.10f)); // here the crosshead slides
            // Steam in from the left in the upper cell, out over the right one.
            b.Rod(Copper, new(-1f, 1.5f, axisZ), new(-0.80f, 1.5f, axisZ), 0.13f, 20);
            b.Rod(Brass, new(-0.995f, 1.5f, axisZ), new(-0.95f, 1.5f, axisZ), 0.19f, 24);
            float inlet = low ? 1.95f : 1.5f;
            if (low) Pipe(b, Copper, 0.12f, new(-0.82f, 1.5f, axisZ), new(-0.72f, 1.5f, axisZ), new(-0.72f, inlet, axisZ), new(-bore, inlet, z));
            else b.Rod(Copper, new(-0.82f, inlet, axisZ), new(-bore, inlet, z), 0.10f, 18);
            float outlet = head - 0.22f, wide = low ? 0.17f : 0.12f;
            Pipe(b, Copper, wide, new(bore * 0.8f, outlet, z), new(low ? 0.72f : 0.5f, outlet, z), new(0.5f + (low ? 0.10f : 0), head + 0.06f, axisZ), new(0.5f, tall, axisZ));
            b.Rod(Brass, new(0.5f, tall - 0.05f, axisZ), new(0.5f, tall - 0.005f, axisZ), 0.19f, 24);
            if (!low) return;
            // Before the low one a step, to oil what is above.
            b.Add(ModelKit.Box(Stuff.Of(Laid.Plates, new(0.16f, 0.14f, 0.13f), new(0.03f, 0.03f, 0.03f), 0.6f), new(1.5f, 0.05f, 0.62f), 0.01f), new(0, 0.95f, 0.62f));
            foreach (int s in new[] { -1, 1 }) foreach (float at in new[] { 0.36f, 0.90f }) b.Rod(Iron, new(s * 0.68f, 0.08f, at), new(s * 0.68f, 0.95f, at), 0.022f, 8);
            Rail(b, new(-0.70f, 0.96f, 0.90f), new(0.70f, 0.96f, 0.90f));
        }));
        model.With(Part("Cylinder", b =>
        {
            float high = head - foot;
            Turned(b, Iron, new(0, foot, z), default, 44, (0, 0), (bore + 0.08f, 0), (bore + 0.08f, 0.06f), (bore + 0.03f, 0.08f));
            Turned(b, Stuff.Enamel(Bottle, 0.18f, 0.6f), new(0, foot + 0.07f, z), default, 44, (bore + 0.03f, 0), (bore + 0.03f, high - 0.13f));
            for (int i = 0; i < 3; i++) b.Add(Hoop(Brass, bore + 0.040f, bore, 0.028f, 44), new(0, foot + 0.13f + i * (high - 0.25f) / 2, z));
            Turned(b, Steel, new(0, head - 0.07f, z), default, 44, (bore + 0.08f, 0), (bore + 0.08f, 0.05f), (bore * 0.75f, 0.07f), (bore * 0.3f, 0.10f), (0, 0.11f));
            Studs(b, Brass, new(0, head - 0.015f, z), Vector3.Up, bore + 0.05f, 10 + 4 * stage, 0.015f);
            // Its number on a brass plate in front.
            b.Add(ModelKit.Box(Brass, new(0.24f, 0.20f, 0.02f), 0.02f), new(0, foot + high * 0.52f, z + bore + 0.045f));
            b.Add(ModelKit.Text(b.Paint(Black, 0.6f), new string('I', stage), 0.15f), new(0, foot + high * 0.52f, z + bore + 0.058f));
        }), (n, s, _) => n.Position = new(0, 0.4f * s.Tremble, 0));
        model.With(Part("Shaft", b =>
        {
            foreach (int s in new[] { -1, 1 })
            {
                b.Rod(Steel, new(s * 1f, 0, 0), new(s * 0.09f, 0, 0), 0.055f, 18);
                b.Rod(Red, new(s * 0.985f, 0, 0), new(s * 0.90f, 0, 0), 0.12f, 24);
                b.Add(ModelKit.Box(Steel, new(0.045f, throwOf + 0.13f, 0.12f), 0.015f), new(s * 0.10f, throwOf / 2, 0));
                b.Add(ModelKit.Box(Steel, new(0.045f, 0.14f, 0.24f), 0.03f), new(s * 0.10f, -0.12f, 0));
            }
            b.Rod(Steel, new(-0.10f, throwOf, 0), new(0.10f, throwOf, 0), 0.034f, 14);
            // The marks on the couplings by which one sees it turn.
            foreach (int s in new[] { -1, 1 }) for (int i = 0; i < 6; i++) b.Add(ModelKit.Disc(Brass, 0.014f, 0.10f, 0.004f, 6), new Vector3(s * 0.942f, 0, 0) + Vector3.Up.Rotated(Vector3.Right, i * Mathf.Tau / 6) * 0.09f, AlongX);
        }, new(0, axis, axisZ)), (n, s, _) => n.Rotation = new(s.Turn + ahead, 0, 0));
        (Vector3 Pin, float Up) At(SteamSigns s)
        {
            var pin = new Vector3(0, Mathf.Cos(s.Turn + ahead), Mathf.Sin(s.Turn + ahead)) * throwOf;
            return (pin, pin.Y + Mathf.Sqrt(rod * rod - pin.Z * pin.Z));
        }
        model.With(Part("Rod", b =>
        {
            b.Rod(Steel, new(0, 0.04f, 0), new(0, rod - 0.02f, 0), 0.022f, 12);
            foreach (var (y, r) in new[] { (0f, 0.058f), (rod, 0.036f) }) b.Add(ModelKit.Disc(Brass, r, 0.08f, 0.008f, 18), new(0, y, 0), AlongX);
        }), (n, s, _) =>
        {
            var (pin, up) = At(s);
            n.Position = new Vector3(0, axis + 0.01f * s.Knock * Jerk(s.Turn), axisZ) + pin;
            n.Rotation = new(Mathf.Atan2(-pin.Z, up - pin.Y), 0, 0);
        });
        model.With(Part("Crosshead", b =>
        {
            b.Add(ModelKit.Box(Brass, new(0.13f, 0.11f, 0.13f), 0.015f), default);
            b.Rod(Steel, default, new(0, foot - axis - rod + throwOf + 0.04f, 0), 0.022f, 12);
        }), (n, s, _) => n.Position = new(0, axis + At(s).Up, axisZ));
        return model.Gland(new(0, foot - 0.03f, z + 0.10f), ahead).Bearing(new(-0.40f, axis, axisZ), 0.105f, 0.15f).Joint("leaking_joint", new(-0.97f, 1.64f, axisZ), 0.11f);
    }

    /// <summary>
    /// A fast engine about 1900, closed all around because it throws its oil about: one cell, two high. Steam comes at -X, the shaft leaves at +X, the exhaust goes up. Only the wheel with its brass mark and the
    /// spindle on top show how fast it runs.
    /// </summary>
    public static SteamModel FastEngine()
    {
        const float axis = 0.5f;
        var model = new SteamModel { Name = "FastEngine" };
        model.With(Part("Body", b =>
        {
            b.Add(ModelKit.Box(Stone, new(0.98f, 0.08f, 0.96f), 0.015f), new(0, 0.04f, 0));
            b.Add(ModelKit.Box(Green, new(0.62f, 0.86f, 0.74f), 0.06f, taper: 0.86f), new(-0.08f, 0.51f, 0));
            b.Add(ModelKit.Box(Green, new(0.70f, 0.07f, 0.84f), 0.02f), new(-0.08f, 0.11f, 0));
            // The door to the crank, with its bolts, and the dial of the oil pump.
            b.Add(ModelKit.Disc(Steel, 0.20f, 0.04f, 0.01f, 36), new(-0.08f, 0.48f, 0.355f), new(84, 0, 0));
            Studs(b, Brass, new(-0.08f, 0.48f, 0.38f), Vector3.Back, 0.165f, 8, 0.016f);
            Dial(b, new(-0.08f, 0.80f, 0.36f), 0.085f, good: 0.60f);
            Turned(b, Brass, new(0.27f, axis, 0), AlongX, 24, (0.12f, -0.05f), (0.12f, 0.03f), (0.08f, 0.05f), (0.06f, 0.05f));
            // A waist one can look through, and the cylinder.
            foreach (int sx in new[] { -1, 1 }) foreach (int sz in new[] { -1, 1 }) b.Rod(Steel, new(-0.08f + sx * 0.18f, 0.92f, sz * 0.20f), new(-0.08f + sx * 0.18f, 1.14f, sz * 0.20f), 0.028f, 10);
            Turned(b, Iron, new(-0.08f, 1.12f, 0), default, 40, (0, 0), (0.33f, 0), (0.33f, 0.05f), (0.28f, 0.06f));
            Turned(b, Stuff.Enamel(Bottle, 0.18f, 0.6f), new(-0.08f, 1.17f, 0), default, 40, (0.29f, 0), (0.29f, 0.50f));
            foreach (float y in new[] { 1.22f, 1.42f, 1.62f }) b.Add(Hoop(Brass, 0.30f, 0.26f, 0.026f, 40), new(-0.08f, y, 0));
            Turned(b, Steel, new(-0.08f, 1.67f, 0), default, 40, (0.33f, 0), (0.33f, 0.04f), (0.22f, 0.06f), (0.10f, 0.08f), (0, 0.08f));
            Studs(b, Brass, new(-0.08f, 1.715f, 0), Vector3.Up, 0.295f, 14, 0.014f);
            // Steam up the outside; the exhaust out of the head.
            Pipe(b, Copper, 0.075f, new(-0.44f, axis, 0), new(-0.44f, 1.42f, 0), new(-0.30f, 1.42f, 0));
            b.Rod(Copper, new(-0.5f, axis, 0), new(-0.42f, axis, 0), 0.13f, 20);
            b.Rod(Brass, new(-0.495f, axis, 0), new(-0.455f, axis, 0), 0.19f, 24);
            Pipe(b, Copper, 0.09f, new(0.16f, 1.52f, 0), new(0.30f, 1.52f, 0), new(0.30f, 1.80f, 0), new(0, 1.88f, 0), new(0, 2f, 0));
            b.Rod(Brass, new(0, 1.95f, 0), new(0, 1.995f, 0), 0.17f, 24);
        }));
        model.With(Part("Wheel", b =>
        {
            b.Add(Hoop(Steel, 0.44f, 0.36f, 0.09f, 56), new(0.40f, 0, 0), AlongX);
            b.Add(ModelKit.Disc(Red, 0.37f, 0.05f, 0.008f, 48), new(0.40f, 0, 0), AlongX);
            b.Add(ModelKit.Box(Brass, new(0.07f, 0.15f, 0.07f), 0.01f), new(0.41f, 0.26f, 0));
            foreach (float a in new[] { 2.1f, 4.2f }) b.Add(ModelKit.Disc(b.Paint(Black, 0.7f), 0.07f, 0.06f, 0.004f, 20), new Vector3(0.405f, 0, 0) + Vector3.Up.Rotated(Vector3.Right, a) * 0.22f, AlongX);
            b.Rod(Steel, new(0.20f, 0, 0), new(0.5f, 0, 0), 0.055f, 18);
        }, new(0, axis, 0)), (n, s, _) => n.Rotation = new(s.Turn, 0, 0));
        model.With(Part("Piston", b => b.Rod(Steel, default, new(0, 0.30f, 0), 0.030f, 14)), (n, s, _) => n.Position = new(-0.08f, 0.90f + 0.05f * Mathf.Cos(s.Turn), 0));
        model.With(Part("Spindle", b =>
        {
            b.Rod(Steel, default, new(0, 0.12f, 0), 0.016f, 10);
            b.Add(ModelKit.Disc(Brass, 0.035f, 0.03f, 0.008f, 14), new(0, 0.12f, 0));
        }), (n, s, _) => n.Position = new(-0.24f, 1.72f + 0.04f * Mathf.Sin(s.Turn), 0.10f));
        model.With(Needle(new(-0.08f, 0.80f, 0.385f), 0.068f), (n, s, t) => Point(n, 0.60f * Mathf.Clamp(s.Speed / 0.75f, 0, 1.4f) + 0.004f * Mathf.Sin(t * 9))); // the oil pump hangs on the shaft
        return model.Gland(new(-0.08f, 1.10f, 0.08f)).Bearing(new(0.27f, axis, 0), 0.12f, 0.10f).Joint("leaking_joint", new(-0.47f, axis + 0.13f, 0), 0.10f);
    }

    /// <summary>
    /// A great turbine of about 1910 on five cells by two, two high. Steam comes at -X in the back row, runs along the side to the narrow end and leaves at the wide one, upwards. The shaft lies low at +X in the back
    /// row; a casing with toothed wheels brings it there. Nothing on it moves but the coupling, so one reads its dials and listens.
    /// </summary>
    public static SteamModel GreatTurbine()
    {
        const float axis = 1.0f, low = 0.5f, back = -0.5f;
        var model = new SteamModel { Name = "GreatTurbine" };
        model.With(Part("Body", b =>
        {
            b.Add(ModelKit.Box(Stone, new(4.96f, 0.10f, 1.96f), 0.02f), new(0, 0.05f, 0));
            foreach (float x in new[] { -1.75f, -0.30f, 0.95f }) b.Add(ModelKit.Box(Green, new(0.34f, 0.62f, 1.50f), 0.04f, taper: 0.88f), new(x, 0.40f, 0.05f));
            b.Add(ModelKit.Box(Green, new(4.20f, 0.10f, 1.60f), 0.02f), new(-0.25f, 0.15f, 0.05f));
            // The case, in steps from the narrow end to the wide one.
            Turned(b, Stuff.Enamel(Bottle, 0.25f, 0.5f), new(0, axis, 0.05f), AlongX, 56, (0.18f, -1.32f), (0.34f, -1.26f), (0.40f, -1.10f), (0.40f, -0.50f), (0.54f, -0.42f), (0.54f, 0.20f), (0.72f, 0.32f), (0.76f, 1.10f), (0.86f, 1.22f), (0.86f, 2.00f), (0.60f, 2.24f), (0.20f, 2.30f));
            foreach (var (x, r) in new[] { (1.10f, 0.41f), (0.52f, 0.41f), (-0.18f, 0.55f), (-1.08f, 0.77f), (-1.98f, 0.87f) }) b.Add(Hoop(Brass, r + 0.004f, r - 0.05f, 0.045f, 56), new(x, axis, 0.05f), AlongX);
            // The joint between its halves, bolted all along.
            foreach (int s in new[] { -1, 1 })
                foreach (var (from, to, r) in new[] { (0.50f, 1.12f, 0.41f), (-0.22f, 0.42f, 0.55f), (-1.12f, -0.32f, 0.75f), (-2.02f, -1.24f, 0.87f) })
                {
                    b.Add(ModelKit.Box(Green, new(to - from, 0.10f, 0.12f), 0.015f), new((from + to) / 2, axis, 0.05f + s * r));
                    for (float x = from + 0.10f; x < to; x += 0.17f) b.Add(ModelKit.Disc(Brass, 0.024f, 0.14f, 0.006f, 6), new(x, axis, 0.05f + s * (r + 0.02f)));
                }
            // Steam in low at the back, forward along the side, and up to the narrow end by its valve.
            b.Rod(Copper, new(-2.5f, low, back), new(-2.36f, low, back), 0.13f, 20);
            b.Rod(Brass, new(-2.495f, low, back), new(-2.45f, low, back), 0.19f, 24);
            Pipe(b, Copper, 0.11f, new(-2.38f, low, back), new(-2.38f, 0.34f, 0.92f), new(1.02f, 0.34f, 0.92f), new(1.02f, axis, 0.80f), new(1.02f, axis, 0.42f));
            b.Add(SoftMesh.Ball(Iron, 0.18f, 0.18f, 0.18f, 24), new(1.02f, 0.72f, 0.88f));
            for (float x = -1.9f; x < 0.9f; x += 0.7f) b.Add(Hoop(Brass, 0.125f, 0.08f, 0.04f, 20), new(x, 0.34f, 0.92f), AlongX);
            // The exhaust goes up at the wide end.
            b.Rod(Green, new(-2f, 1.55f, back + 0.06f), new(-2f, 1.90f, back), 0.33f, 32);
            b.Rod(Brass, new(-2f, 1.90f, back), new(-2f, 1.995f, back), 0.40f, 32);
            // The casing of the toothed wheels, with a bearing for the shaft.
            b.Add(ModelKit.Box(Iron, new(0.62f, 1.38f, 1.42f), 0.08f, taper: 0.90f), new(1.72f, 0.80f, -0.12f));
            b.Add(ModelKit.Box(Green, new(0.70f, 0.09f, 1.50f), 0.02f), new(1.72f, 0.16f, -0.12f));
            foreach (float y in new[] { 0.40f, 0.80f, 1.20f }) foreach (float z in new[] { -0.72f, 0.46f }) b.Add(ModelKit.Disc(Brass, 0.026f, 0.05f, 0.008f, 6), new(2.03f, y, z), AlongX);
            Turned(b, Brass, new(2.06f, low, back), AlongX, 28, (0.17f, -0.10f), (0.17f, 0.04f), (0.10f, 0.07f), (0.07f, 0.07f));
            Oiler(b, new(1.72f, 1.50f, -0.12f));
            // Its two dials: the steam before it, and on the wide end how fast it runs.
            foreach (var (x, y, z) in new[] { (0.12f, 1.62f, 0.34f), (-0.68f, 1.86f, 0.34f) })
            {
                b.Rod(Brass, new(x, y - 0.34f, z - 0.10f), new(x, y, z - 0.04f), 0.022f, 8);
                Dial(b, new(x, y, z), 0.17f);
            }
        }));
        model.With(Needle(new(0.12f, 1.62f, 0.375f), 0.14f), (n, s, t) => Point(n, s.Pressure + 0.004f * Mathf.Sin(t * 9)));
        model.With(Needle(new(-0.68f, 1.86f, 0.375f), 0.14f), (n, s, t) => Point(n, 0.60f * Mathf.Clamp(s.Speed / 0.75f, 0, 1.6f) + 0.003f * Mathf.Sin(t * 7)));
        model.With(Part("Throttle", b =>
        {
            b.Rod(Steel, new(0, 0, -0.30f), default, 0.02f, 8);
            Handwheel(b, default, AlongZ, 0.15f);
        }), (n, s, _) => (n.Position, n.Rotation) = (new(1.02f, 0.72f, 0.95f + 0.04f * s["opening"]), new(0, 0, 5 * s["opening"])));
        model.With(Part("Coupling", b =>
        {
            b.Rod(Steel, new(2.05f, 0, 0), new(2.5f, 0, 0), 0.07f, 18);
            b.Rod(Red, new(2.24f, 0, 0), new(2.40f, 0, 0), 0.17f, 28);
            for (int i = 0; i < 6; i++) b.Add(ModelKit.Disc(Brass, 0.022f, 0.19f, 0.006f, 6), new Vector3(2.32f, 0, 0) + Vector3.Up.Rotated(Vector3.Right, i * Mathf.Tau / 6) * 0.12f, AlongX);
        }, new(0, low, back)), (n, s, _) => n.Rotation = new(s.Turn, 0, 0));
        return model.Bearing(new(2.06f, low, back), 0.17f, 0.14f).Joint("leaking_joint", new(-2.46f, low + 0.14f, back), 0.12f);
    }

    /// <summary>What turns in a dynamo, and stands around it: a ring with its poles, coils of copper, and in front the drum with its brushes. The shaft lies along X through the origin.</summary>
    private static void Coils(SteamModel model, Vector3 middle, float radius, float wide, float sparkAt)
    {
        model.With(Part("Ring", b =>
        {
            b.Add(Hoop(Green, radius, radius * 0.80f, wide * 0.62f, 56), middle, AlongX);
            foreach (int s in new[] { -1, 1 }) b.Add(Hoop(Brass, radius * 1.004f, radius * 0.95f, 0.025f, 56), middle + Vector3.Right * s * wide * 0.30f, AlongX);
            for (int i = 0; i < 6; i++)
            {
                var turn = new Basis(Vector3.Right, Mathf.Tau * (i + 0.5f) / 6);
                b.Place(ModelKit.Box(Iron, new(wide * 0.50f, radius * 0.26f, radius * 0.30f), 0.01f), new(turn, middle + turn * new Vector3(0, radius * 0.70f, 0)));
                b.Place(ModelKit.Box(Copper, new(wide * 0.66f, radius * 0.17f, radius * 0.42f), 0.03f), new(turn, middle + turn * new Vector3(0, radius * 0.72f, 0)));
            }
            // The holder of the brushes.
            b.Add(Hoop(Brass, radius * 0.46f, radius * 0.40f, 0.03f, 32), middle + Vector3.Right * sparkAt, AlongX);
            for (int i = 0; i < 4; i++)
            {
                var turn = new Basis(Vector3.Right, Mathf.Tau * i / 4);
                b.Place(ModelKit.Box(Brass, new(0.06f, radius * 0.20f, radius * 0.09f), 0.008f), new(turn, middle + Vector3.Right * sparkAt + turn * new Vector3(0, radius * 0.34f, 0)));
            }
        }));
        model.With(Part("Armature", b =>
        {
            b.Add(ModelKit.Disc(Iron, radius * 0.55f, wide * 0.70f, 0.02f, 40), default, AlongX);
            for (int i = 0; i < 12; i++) b.Place(ModelKit.Box(Copper, new(wide * 0.78f, radius * 0.035f, radius * 0.10f), 0.006f), new(new Basis(Vector3.Right, Mathf.Tau * i / 12), Vector3.Up.Rotated(Vector3.Right, Mathf.Tau * i / 12) * radius * 0.555f));
            b.Add(ModelKit.Disc(Copper, radius * 0.24f, wide * 0.24f, 0.01f, 32), new(sparkAt, 0, 0), AlongX);
        }, middle), (n, s, _) => n.Rotation = new(s.Turn, 0, 0));
    }

    /// <summary>A dynamo on one cell; the shaft runs through it along X.</summary>
    public static SteamModel Dynamo()
    {
        const float axis = 0.5f;
        var model = new SteamModel { Name = "Dynamo" };
        model.With(Part("Body", b =>
        {
            b.Add(ModelKit.Box(Iron, new(0.84f, 0.08f, 0.80f), 0.02f), new(0, 0.04f, 0));
            b.Add(ModelKit.Box(Green, new(0.32f, 0.12f, 0.62f), 0.02f), new(-0.05f, 0.12f, 0));
            foreach (int s in new[] { -1, 1 })
            {
                b.Add(ModelKit.Box(Green, new(0.07f, axis - 0.08f, 0.20f), 0.015f, taper: 0.7f), new(s * 0.40f, (axis + 0.04f) / 2, 0));
                b.Add(ModelKit.Disc(Brass, 0.085f, 0.10f, 0.01f, 20), new(s * 0.40f, axis, 0), AlongX);
                Oiler(b, new(s * 0.40f, axis + 0.09f, 0));
            }
        }));
        Coils(model, new(-0.05f, axis, 0), 0.42f, 0.46f, 0.27f);
        model.With(Part("Axle", b => b.Rod(Steel, new(-0.5f, 0, 0), new(0.5f, 0, 0), 0.05f, 16), new(0, axis, 0)), (n, s, _) => n.Rotation = new(s.Turn, 0, 0));
        return model.Bearing(new(0.40f, axis, 0), 0.085f, 0.10f).Scorches(new(-0.05f, axis + 0.36f, 0), 0.16f);
    }

    /// <summary>A great generator on three cells by two, two high: the shaft comes low at -X in the back row, toothed wheels in a casing lift it to a ring of nearly two metres.</summary>
    public static SteamModel GreatGenerator()
    {
        const float axis = 1.0f, low = 0.5f, back = -0.5f;
        var model = new SteamModel { Name = "GreatGenerator" };
        model.With(Part("Body", b =>
        {
            b.Add(ModelKit.Box(Stone, new(2.96f, 0.10f, 1.96f), 0.02f), new(0, 0.05f, 0));
            b.Add(ModelKit.Box(Green, new(0.62f, 0.24f, 1.30f), 0.03f), new(0.28f, 0.20f, 0.02f));
            b.Add(ModelKit.Box(Iron, new(0.52f, 1.34f, 1.42f), 0.08f, taper: 0.90f), new(-0.92f, 0.78f, -0.12f));
            foreach (float y in new[] { 0.40f, 0.80f, 1.20f }) foreach (float z in new[] { -0.72f, 0.46f }) b.Add(ModelKit.Disc(Brass, 0.026f, 0.05f, 0.008f, 6), new(-1.18f, y, z), AlongX);
            Turned(b, Brass, new(-1.20f, low, back), AlongX, 28, (0.07f, -0.07f), (0.10f, -0.07f), (0.17f, -0.04f), (0.17f, 0.10f));
            // The outer bearing.
            b.Add(ModelKit.Box(Green, new(0.22f, axis - 0.10f, 0.60f), 0.03f, taper: 0.6f), new(1.24f, (axis + 0.10f) / 2, 0.02f));
            b.Add(ModelKit.Disc(Brass, 0.15f, 0.26f, 0.015f, 28), new(1.24f, axis, 0.02f), AlongX);
            Oiler(b, new(1.24f, axis + 0.16f, 0.02f));
            // A dial for the current, on the casing.
            b.Rod(Brass, new(-0.92f, 1.44f, 0.30f), new(-0.92f, 1.62f, 0.36f), 0.022f, 8);
            Dial(b, new(-0.92f, 1.70f, 0.40f), 0.19f);
            // The cables, thick as an arm, down to the first cell.
            foreach (float z in new[] { 0.10f, 0.26f }) PropKit.Curve(b, b.Paint(new(0.05f, 0.045f, 0.04f), 0.7f), 0.045f, new(0.30f, 0.42f, 0.66f + z), new(-0.10f, 0.16f, 0.62f + z), new(-0.80f, 0.15f, 0.62f + z), new(-1.30f, 0.15f, 0.30f), new(-1.20f, 0.12f, -0.30f));
        }));
        Coils(model, new(0.28f, axis, 0.02f), 0.90f, 0.86f, 0.56f);
        model.With(Part("Axle", b => b.Rod(Steel, new(-0.70f, 0, 0), new(1.42f, 0, 0), 0.075f, 18), new(0, axis, 0.02f)), (n, s, _) => n.Rotation = new(s.Turn, 0, 0));
        model.With(Part("Coupling", b =>
        {
            b.Rod(Steel, new(-1.5f, 0, 0), new(-1.15f, 0, 0), 0.07f, 18);
            b.Rod(Red, new(-1.42f, 0, 0), new(-1.30f, 0, 0), 0.16f, 28);
            for (int i = 0; i < 6; i++) b.Add(ModelKit.Disc(Brass, 0.022f, 0.15f, 0.006f, 6), new Vector3(-1.36f, 0, 0) + Vector3.Up.Rotated(Vector3.Right, i * Mathf.Tau / 6) * 0.115f, AlongX);
        }, new(0, low, back)), (n, s, _) => n.Rotation = new(-s.Turn, 0, 0));
        model.With(Needle(new(-0.92f, 1.70f, 0.435f), 0.155f), (n, s, t) => Point(n, 0.60f * s["served"] + 0.004f * Mathf.Sin(t * 11)));
        return model.Bearing(new(1.24f, axis, 0.02f), 0.15f, 0.26f).Scorches(new(0.28f, axis + 0.80f, 0.02f), 0.30f);
    }

    /// <summary>The open end of an exhaust pipe, up on a roof: a copper drum in the cell of the last piece of pipe that holds back the water, with a thin drain, and open on top.</summary>
    public static SteamModel ExhaustHead()
    {
        var model = new SteamModel { Name = "ExhaustHead" };
        model.With(Part("Body", b =>
        {
            // Wide enough to take the end of a wide exhaust pipe into it, and with a hem below, so that it sits as well on a thin one.
            Turned(b, Copper, new(0, 0, 0), default, 44, (0.17f, 0.34f), (0.30f, 0.36f), (0.42f, 0.48f), (0.44f, 0.54f), (0.44f, 0.84f), (0.41f, 0.90f), (0.46f, 0.98f), (0.43f, 0.98f), (0.38f, 0.89f), (0, 0.89f));
            foreach (float y in new[] { 0.55f, 0.83f }) b.Add(Hoop(Brass, 0.452f, 0.42f, 0.030f, 44), new(0, y, 0));
            for (int i = 0; i < 10; i++) b.Add(ModelKit.Disc(Brass, 0.016f, 0.02f, 0.005f, 8), Vector3.Back.Rotated(Vector3.Up, i * Mathf.Tau / 10) * 0.445f + Vector3.Up * 0.69f, new(90, i * 36, 0));
            b.Add(ModelKit.Disc(b.Paint(new(0.012f, 0.010f, 0.010f), 1), 0.375f, 0.012f, 0.002f, 36), new(0, 0.896f, 0));
            // The little water that is held back runs off at the side.
            Pipe(b, Brass, 0.020f, new(0.34f, 0.44f, 0.20f), new(0.42f, 0.36f, 0.24f), new(0.42f, 0.06f, 0.24f));
        }));
        return model.Blows(new(0, 1.02f, 0), 0.28f);
    }
}
