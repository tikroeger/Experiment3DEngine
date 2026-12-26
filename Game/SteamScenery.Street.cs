using Godot;

// What goes about in the street: see StreetLife. All of them look along +Z and stand on the ground.
public static partial class SteamScenery
{
    /// <summary>Radius of the wheels of the <see cref="Dray"/>.</summary>
    public const float DrayWheel = 0.46f;

    /// <summary>The legs and the neck of a horse, moved by how far it goes.</summary>
    public sealed class HorseLegs
    {
        internal Node3D[] Upper = null!, Lower = null!;
        internal Node3D Head = null!, Tail = null!;
        private float _gone, _busy;

        public void Step(float moved, float time)
        {
            _gone += moved;
            _busy = Mathf.MoveToward(_busy, moved > 0 ? 1 : 0, 0.06f);
            for (int i = 0; i < 4; i++)
            {
                // At a walk one foot after the other: left hind, left fore, right hind, right fore.
                float phase = Mathf.Tau * (_gone / 1.7f + new[] { 0.25f, 0.75f, 0f, 0.5f }[i]);
                Upper[i].Rotation = new(-0.38f * Mathf.Sin(phase) * _busy, 0, 0);
                Lower[i].Rotation = new(0.75f * Mathf.Max(0, Mathf.Cos(phase)) * _busy, 0, 0);
            }
            Head.Rotation = new(0.05f * Mathf.Sin(Mathf.Tau * _gone / 0.85f) * _busy + 0.16f * (1 - _busy) * (0.5f + 0.5f * Mathf.Sin(time * 0.7f)), 0, 0);
            Tail.Rotation = new(0, 0.25f * Mathf.Sin(time * 1.3f), 0.2f * Mathf.Sin(time * 2.1f));
        }
    }

    /// <summary>A heavy bay horse in harness, with white feet.</summary>
    public static (Node3D, HorseLegs) Horse()
    {
        var root = new Node3D { Name = "Horse" };
        var coat = new Color(0.215f, 0.105f, 0.055f);
        MeshInstance3D Piece(Node3D on, string name, Vector3 at, System.Action<ModelBuilder> make)
        {
            var b = new ModelBuilder();
            make(b);
            var part = b.Build(name);
            part.Position = at;
            on.AddChild(part);
            return part;
        }
        Piece(root, "Body", default, b =>
        {
            var bay = b.Paint(coat, 0.55f);
            var leather = b.Paint(new(0.055f, 0.04f, 0.03f), 0.5f);
            b.Add(SoftMesh.Ball(bay, 0.31f, 0.35f, 0.72f, 24), new(0, 1.20f, 0));
            b.Add(SoftMesh.Ball(bay, 0.30f, 0.38f, 0.36f, 20), new(0, 1.24f, 0.48f));
            b.Add(SoftMesh.Ball(bay, 0.33f, 0.38f, 0.38f, 20), new(0, 1.26f, -0.46f));
            // Collar, a strap round the belly, traces back to the dray.
            b.Add(ModelKit.Ring(leather, 0.41f, 0.13f), new(0, 1.32f, 0.66f), new(68, 0, 0));
            foreach (int s in new[] { -1, 1 })
            {
                b.Add(SoftMesh.Ball(Brass, 0.035f, 0.05f, 0.035f, 10), new(s * 0.17f, 1.72f, 0.60f));
                b.Rod(leather, new(s * 0.36f, 1.18f, 0.55f), new(s * 0.36f, 1.05f, -0.9f), 0.022f, 6);
            }
            b.Add(ModelKit.Ring(leather, 0.375f, 0.055f), new(0, 1.21f, 0.12f), new(90, 0, 0));
        });
        var head = Piece(root, "Head", new(0, 1.42f, 0.66f), b =>
        {
            var bay = b.Paint(coat, 0.55f);
            var black = b.Paint(new(0.03f, 0.022f, 0.02f), 0.7f);
            PropKit.Curve(b, bay, 0.185f, new(0, -0.10f, 0), new(0, 0.18f, 0.16f), new(0, 0.40f, 0.30f), new(0, 0.55f, 0.40f));
            PropKit.Curve(b, bay, 0.115f, new(0, 0.56f, 0.38f), new(0, 0.42f, 0.60f), new(0, 0.24f, 0.78f));
            b.Add(SoftMesh.Ball(b.Paint(new(0.66f, 0.58f, 0.50f), 0.7f), 0.04f, 0.16f, 0.03f, 10), new(0, 0.47f, 0.655f), new(-48, 0, 0)); // the blaze
            PropKit.Curve(b, black, 0.075f, new(0, 0.68f, 0.34f), new(0, 0.52f, 0.16f), new(0, 0.30f, 0.02f), new(0, 0.12f, -0.10f));
            foreach (int s in new[] { -1, 1 })
            {
                b.Rod(bay, new(s * 0.07f, 0.62f, 0.36f), new(s * 0.09f, 0.80f, 0.38f), 0.030f, 8);
                b.Add(SoftMesh.Ball(black, 0.018f, 0.022f, 0.022f, 8), new(s * 0.112f, 0.50f, 0.52f));
            }
            b.Add(ModelKit.Ring(black, 0.125f, 0.028f), new(0, 0.33f, 0.68f), new(50, 0, 0));
        });
        var tail = Piece(root, "Tail", new(0, 1.40f, -0.82f), b => PropKit.Curve(b, b.Paint(new(0.03f, 0.022f, 0.02f), 0.8f), 0.065f, new(0, 0, 0.05f), new(0, -0.05f, -0.10f), new(0, -0.35f, -0.16f), new(0, -0.72f, -0.12f)));
        Node3D[] upper = new Node3D[4], lower = new Node3D[4];
        for (int i = 0; i < 4; i++)
        {
            bool fore = i % 2 == 0;
            upper[i] = Piece(root, $"Leg{i}", new((i < 2 ? 1 : -1) * 0.18f, 1.05f, fore ? 0.50f : -0.52f), b => b.Add(SoftMesh.Loft(b.Paint(coat, 0.55f), new Ring[] { new(-0.50f, 0.062f, 0.070f), new(-0.25f, 0.085f, 0.105f), new(0.10f, 0.13f, 0.17f) }, 12), default));
            lower[i] = Piece(upper[i], "Shin", new(0, -0.50f, 0), b =>
            {
                var white = b.Paint(new(0.60f, 0.54f, 0.46f), 0.8f);
                b.Add(SoftMesh.Loft(b.Paint(coat.Darkened(0.4f), 0.6f), new Ring[] { new(-0.34f, 0.045f, 0.050f), new(0.03f, 0.062f, 0.068f) }, 10), default);
                b.Add(ModelKit.Turned(white, 14, 40, (0.055f, -0.24f), (0.105f, -0.42f), (0.115f, -0.47f), (0.06f, -0.48f)), default);
                b.Add(ModelKit.Turned(b.Paint(new(0.05f, 0.045f, 0.04f), 0.6f), 14, 30, (0.075f, -0.47f), (0.095f, -0.55f), (0, -0.55f)), default);
            });
        }
        return (root, new HorseLegs { Upper = upper, Lower = lower, Head = head, Tail = tail });
    }

    /// <summary>A flat dray on four wheels with shafts for a horse 3 m before its middle; the wheels turn about X. The last is its load of bales and barrels.</summary>
    public static (Node3D, Node3D[], Node3D) Dray()
    {
        var root = new Node3D { Name = "Dray" };
        var b = new ModelBuilder();
        b.Add(ModelKit.Box(Timber, new(1.36f, 0.09f, 2.9f), 0.012f), new(0, 0.90f, 0));
        var paint = Stuff.Enamel(new(0.10f, 0.085f, 0.075f), 0.5f, 0.6f);
        foreach (int s in new[] { -1, 1 })
        {
            b.Add(ModelKit.Box(paint, new(0.07f, 0.16f, 2.94f), 0.012f), new(s * 0.68f, 0.93f, 0));
            foreach (float z in new[] { -1.4f, 1.4f }) b.Rod(Timber, new(s * 0.62f, 0.94f, z), new(s * 0.66f, 1.50f, z * 1.03f), 0.028f, 8);
            b.Rod(Timber, new(s * 0.38f, 0.84f, 1.3f), new(s * 0.42f, 1.10f, 3.45f), 0.038f, 10);
        }
        foreach (float y in new[] { 1.20f, 1.42f }) b.Rod(Timber, new(-0.66f, y, 1.42f), new(0.66f, y, 1.42f), 0.022f, 8);
        foreach (float z in new[] { -0.92f, 0.92f }) b.Rod(Iron, new(-0.72f, DrayWheel, z), new(0.72f, DrayWheel, z), 0.035f, 8);
        root.AddChild(b.Build("Body"));
        var wheels = new Node3D[4];
        for (int i = 0; i < 4; i++)
        {
            var w = new ModelBuilder();
            Wheel(w, default, DrayWheel);
            var wheel = w.Build($"Wheel{i}");
            wheel.Position = new(i % 2 == 0 ? -0.76f : 0.76f, DrayWheel, i < 2 ? -0.92f : 0.92f);
            root.AddChild(wheels[i] = wheel);
        }
        var load = new Node3D { Name = "Load" };
        var bales = Bales(0.36f, (0.04f, 0, 0.30f, 8), (-0.02f, 0, -0.32f, -6), (0, 0, -0.95f, 3), (0, 1, -0.05f, 14), (0.02f, 1, -0.70f, -8));
        bales.Position = new(0, 0.29f, -0.2f);
        load.AddChild(bales);
        root.AddChild(load);
        return (root, wheels, load);
    }

    /// <summary>A ginger cat with a white breast: once sitting, once on its way, and a tail for both.</summary>
    public static (Node3D Whole, Node3D Sits, Node3D Goes, Node3D Tail, Node3D[] Legs) Cat()
    {
        var root = new Node3D { Name = "Cat" };
        Material Fur(ModelBuilder b) => b.Paint(new(0.60f, 0.30f, 0.11f), 0.7f);
        void Head(ModelBuilder b, Vector3 at)
        {
            b.Add(SoftMesh.Ball(Fur(b), 0.066f, 0.058f, 0.062f, 16), at);
            b.Add(SoftMesh.Ball(b.Paint(new(0.62f, 0.58f, 0.52f), 0.8f), 0.030f, 0.022f, 0.02f, 10), at + new Vector3(0, -0.018f, 0.052f));
            foreach (int s in new[] { -1, 1 })
            {
                b.Add(ModelKit.Turned(Fur(b), 4, 0, (0.026f, 0), (0, 0.055f)), at + new Vector3(s * 0.038f, 0.040f, 0), new(0, 45, 0));
                b.Add(SoftMesh.Ball(b.Paint(new(0.75f, 0.62f, 0.15f), 0.3f, 0.3f), 0.010f, 0.010f, 0.006f, 8), at + new Vector3(s * 0.026f, 0.010f, 0.057f));
            }
        }
        var sit = new ModelBuilder();
        sit.Add(SoftMesh.Ball(Fur(sit), 0.105f, 0.10f, 0.13f, 18), new(0, 0.10f, -0.05f));
        sit.Add(SoftMesh.Loft(Fur(sit), new Ring[] { new(0.06f, 0.095f, 0.105f), new(0.20f, 0.075f, 0.075f), new(0.31f, 0.045f, 0.045f) }, 14), new(0, 0, 0.01f), new(8, 0, 0));
        sit.Add(SoftMesh.Ball(sit.Paint(new(0.62f, 0.58f, 0.52f), 0.8f), 0.036f, 0.07f, 0.03f, 12), new(0, 0.21f, 0.085f));
        foreach (int s in new[] { -1, 1 }) sit.Rod(Fur(sit), new(s * 0.038f, 0.18f, 0.075f), new(s * 0.036f, 0.012f, 0.10f), 0.020f, 8);
        Head(sit, new(0, 0.355f, 0.075f));
        var go = new ModelBuilder();
        go.Add(SoftMesh.Ball(Fur(go), 0.068f, 0.072f, 0.21f, 18), new(0, 0.215f, 0));
        Head(go, new(0, 0.30f, 0.23f));
        Node3D sits = sit.Build("Sits"), goes = go.Build("Goes");
        root.AddChild(sits);
        root.AddChild(goes);
        goes.Visible = false;
        var legs = new Node3D[4];
        for (int i = 0; i < 4; i++)
        {
            var l = new ModelBuilder();
            l.Rod(Fur(l), default, new(0, -0.18f, 0), 0.018f, 8);
            goes.AddChild(legs[i] = l.Build($"Leg{i}"));
            legs[i].Position = new(i % 2 == 0 ? -0.042f : 0.042f, 0.19f, i < 2 ? 0.13f : -0.13f);
        }
        var t = new ModelBuilder();
        PropKit.Curve(t, Fur(t), 0.017f, default, new(0, 0.04f, -0.12f), new(0, 0.12f, -0.20f), new(0, 0.24f, -0.22f));
        var tail = t.Build("Tail");
        tail.Position = new(0, 0.12f, -0.15f);
        root.AddChild(tail);
        return (root, sits, goes, tail, legs);
    }

    /// <summary>Who goes about around the <see cref="EngineYard"/>: along the street in front, along the lane behind, and a dray that comes up at the left.</summary>
    public static StreetLife YardLife(System.Func<float> hour, System.Func<float> pace) => StreetLife.Create(hour, pace, new StreetLife.Way[]
    {
        new(Strollers, new(-16, 1, 17.9f), new(6, 1, 17.6f), new(20, 1, 17.8f), new(40, 1, 18.4f)),
        new(Strollers, new(40, 1, 18.2f), new(22, 1, 18.0f), new(10, 1, 17.8f), new(-16, 1, 18.4f)),
        new(Strollers, new(-9, 1, -3.4f), new(12, 1, -3.3f), new(44, 1, -3.5f)),
        new(Strollers, new(44, 1, -1.6f), new(12, 1, -1.4f), new(-1, 1, -0.4f), new(-1.6f, 1, 12), new(-2.4f, 1, 34)),
    }, new(75, -1, new(-1.2f, 1, 40), new(-1.3f, 1, 22), new(-1.3f, 1, 6), new(1.5f, 1, 0.4f), new(9, 1, -0.5f), new(46, 1, -0.5f)),
        new(9.0f, 1.1f, 16.45f), new(16.5f, 1.1f, 16.45f), new(20.4f, 1, 17.0f));

    /// <summary>Who goes about around the <see cref="MillHouse"/> of level 2: the hands of the mill come in the morning and leave in the evening by the door of the stair tower, and a dray fetches cloth.</summary>
    public static StreetLife MillLife(System.Func<float> hour, System.Func<float> pace)
    {
        Vector3 door = new(-4, 1, 0.6f);
        return StreetLife.Create(hour, pace, new StreetLife.Way[]
        {
            new(h => h is > 5.9f and < 8.8f ? 11 : h is > 12.6f and < 13.1f ? 14 : 0, new(-26, 1, 19), new(-12, 1, 13), new(-5, 1, 6), door),
            new(h => h is > 5.9f and < 8.8f ? 7 : h is > 12.6f and < 13.1f ? 10 : 0, new(36, 1, 18.6f), new(18, 1, 18.0f), new(3, 1, 18.0f), new(-2.5f, 1, 14), new(-4, 1, 6), door),
            new(h => h is > 18 and < 20.4f ? 11 : h is > 12 and < 12.4f ? 14 : 0, door, new(-5, 1, 6), new(-12, 1, 12), new(-26, 1, 17)),
            new(h => h is > 18 and < 20.4f ? 7 : 0, door, new(-3.4f, 1, 7), new(-2, 1, 14.5f), new(3, 1, 17.7f), new(18, 1, 17.8f), new(36, 1, 19)),
            new(Strollers, new(40, 1, 12), new(28, 1, 10), new(25, 1, 17.6f), new(4, 1, 17.8f), new(-24, 1, 20)),
        }, new(60, 2, new(48, 1, 4), new(34, 1, 8.5f), new(25.6f, 1, 13.6f), new(26.4f, 1, 18.4f), new(32, 1, 19.5f), new(48, 1, 16)),
            new(9.4f, 1.1f, 16.45f), new(18.4f, 1.1f, 16.4f), new(-0.2f, 1, 16.2f));
    }

    // ---- when a level is won ----

    /// <summary>Pennants over the yard of level 1, away over the goods at the right, and at the left down to the street: never before dials and shaft.</summary>
    public static Feast YardFeast(System.Func<bool> won, SoftPuffs puffs, System.Func<System.Collections.Generic.IEnumerable<Vector3>> whistles)
    {
        Vector3 west = new(2.0f, 7.4f, 2.7f), middle = new(10.6f, 7.0f, 2.7f), east = new(19.4f, 7.6f, 2.7f), corner = new(27.5f, 6.4f, 9.0f), gate = new(2.0f, 5.6f, 15.6f);
        var feast = Feast.Create(won, new Feast.Line[] { new(west, middle, 0.9f), new(middle, east, 0.9f), new(east, corner, 0.9f), new(west, gate, 1.0f) }, new(new(0, 1, 1), new(21, 9, 17)), puffs, whistles);
        foreach (var top in new[] { west, middle, east, corner, gate }) feast.Pole(FlagPole(top.Y - 1 + 0.25f), new(top.X, 1, top.Z));
        return feast;
    }

    /// <summary>Pennants along the edges of the floors of level 2, and from the roof down to the street.</summary>
    public static Feast MillFeast(System.Func<bool> won, SoftPuffs puffs, System.Func<System.Collections.Generic.IEnumerable<Vector3>> whistles)
    {
        var lines = new System.Collections.Generic.List<Feast.Line>();
        foreach (var (y, z) in new[] { (5f, 10f), (9f, 5f) })
            for (int i = 0; i < 4; i++) lines.Add(new(new(2 + 4.75f * i, y + 0.05f, z + 0.16f), new(2 + 4.75f * (i + 1), y + 0.05f, z + 0.16f), 0.45f));
        Vector3 left = new(-3.4f, 5.4f, 15.5f), right = new(26.4f, 5.4f, 14.5f);
        lines.Add(new(new(2.2f, 14.1f, 1.4f), left, 1.4f));
        lines.Add(new(new(20.8f, 14.1f, 1.4f), right, 1.4f));
        var feast = Feast.Create(won, lines, new(new(-3, 1, 0), new(30, 16, 19)), puffs, whistles);
        foreach (var top in new[] { left, right }) feast.Pole(FlagPole(top.Y - 1 + 0.25f), new(top.X, 1, top.Z));
        return feast;
    }

    /// <summary>A slender pole with a ball of brass.</summary>
    private static Node3D FlagPole(float high)
    {
        var b = new ModelBuilder();
        var iron = Stuff.Enamel(SteamProps.Black, 0.4f);
        b.Rod(iron, default, new(0, high, 0), 0.045f, 10);
        b.Add(ModelKit.Disc(iron, 0.14f, 0.12f, 0.02f, 16), new(0, 0.06f, 0));
        b.Add(SoftMesh.Ball(Stuff.Metal(new(0.90f, 0.64f, 0.27f), 0.24f), 0.10f, 0.10f, 0.10f, 14), new(0, high + 0.08f, 0));
        return b.Build("FlagPole");
    }

    /// <summary>Those who come running to cheer: at the kerb before the works, looking in.</summary>
    /// <param name="front">The line on which they stand, in Z, and <paramref name="from"/> to <paramref name="to"/> in X.</param>
    public static void Gather(StreetLife life, float front, float from, float to, float seconds)
    {
        const int many = 14;
        var places = new Vector3[many];
        for (int i = 0; i < many; i++) places[i] = new(Mathf.Lerp(from, to, (i + 0.5f) / many) + 0.35f * Mathf.Sin(i * 2.4f), 1, front + 0.9f * (i * 5 % 3) / 2f);
        // The nearer to an end of the street, the likelier from there.
        var ends = new Vector3[many];
        for (int i = 0; i < many; i++) ends[i] = i < many / 2 ? new(from - 9 - 1.3f * (many / 2 - i), 1, front + 1.5f) : new(to + 9 + 1.3f * (i - many / 2), 1, front + 1.5f);
        life.Gather(places, ends, Mathf.Pi, seconds);
    }

    private static float Strollers(float hour) => hour is < 5.5f or > 22 ? 0 : hour is < 8 or > 17 and < 20 ? 5 : 3;
}
