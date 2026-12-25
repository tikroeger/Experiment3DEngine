using Godot;
using static SteamModel;

/// <summary>The boilers and engines of the plant's later years, as the simulation has them in PlantKit.AddWorksTo.</summary>
public static partial class SteamProps
{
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
            Pipe(b, Copper, 0.13f, new(x - 0.15f, axis + 0.18f, 1.72f), new(-0.5f, axis + 0.32f, 1.80f), new(-0.5f, 1.15f, 2f), new(-0.5f, 2f, 2f));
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
}
