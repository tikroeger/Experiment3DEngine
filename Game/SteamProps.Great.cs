using System;
using System.Linq;
using Godot;
using static SteamModel;

/// <summary>Machines that are as high as a house: one walks around them on several floors.</summary>
public static partial class SteamProps
{
    /// <summary>One cylinder of a <see cref="StandingEngine"/>: where along the shaft, how wide, and how far its crank is ahead, in turns.</summary>
    public readonly record struct Stand(float X, float Bore, float Ahead);

    /// <summary>
    /// An engine that stands upright, its cylinders on legs high over the shaft, which lies along X. With a flywheel of 3 m radius at
    /// <see cref="GreatWheelX"/> it drives a mill (<see cref="GreatEngine"/>), without one a ship. The origin is on the floor under the shaft.
    /// </summary>
    /// <param name="shaft">Height of the shaft.</param>
    /// <param name="scale">1: the cylinders stand 5.5 m above the floor of a shaft at 2.15 m.</param>
    public static SteamModel StandingEngine(string name, Stand[] stands, float shaft, float scale, float wheel = 0)
    {
        float throwOf = 0.52f * scale, rod = 1.75f * scale, bed = shaft - 0.62f * scale;
        float slide = shaft + rod, foot = slide + throwOf + 0.62f * scale, tall = 1.45f * scale; // the middle of the crosshead's way; the cylinders
        float left = stands.Min(c => c.X - c.Bore) - 0.35f * scale, right = stands.Max(c => c.X + c.Bore) + 0.35f * scale, middle = (left + right) / 2;
        var model = new SteamModel { Name = name };
        model.With(Part("Body", b =>
        {
            Steps(b, Stone, new(middle, 0, 0), new(right - left + 0.5f, bed - 0.30f * scale, 3.0f * scale), 3, 0.08f);
            b.Add(ModelKit.Box(Green, new(right - left + 0.1f, 0.32f * scale, 2.5f * scale), 0.04f), new(middle, bed - 0.16f * scale, 0));
            foreach (int s in new[] { -1, 1 }) b.Add(ModelKit.Box(Brass, new(right - left, 0.025f, 0.012f), 0.004f), new(middle, bed - 0.10f * scale, s * 1.256f * scale));
            foreach (var c in stands)
            {
                // Four legs lean together under the cylinder; on the hind ones the crosshead slides.
                foreach (int sx in new[] { -1, 1 })
                    foreach (int sz in new[] { -1, 1 })
                    {
                        Vector3 low = new(c.X + sx * c.Bore * 0.95f, bed, sz * 1.02f * scale), high = new(c.X + sx * c.Bore * 0.62f, foot, sz * 0.40f * scale);
                        var way = high - low;
                        b.Place(ModelKit.Box(Green, new(0.20f * scale, way.Length(), 0.30f * scale), 0.03f, taper: 0.72f), new(new Basis(new Quaternion(Vector3.Up, way.Normalized())), (low + high) / 2));
                        b.Add(ModelKit.Box(Green, new(0.32f * scale, 0.10f * scale, 0.46f * scale), 0.02f), low + Vector3.Up * 0.05f * scale);
                        foreach (int k in new[] { -1, 1 }) b.Add(ModelKit.Disc(Brass, 0.035f * scale, 0.09f * scale, 0.01f, 6), low + new Vector3(0, 0.12f * scale, k * 0.18f * scale));
                    }
                foreach (int sz in new[] { -1, 1 }) b.Add(ModelKit.Box(Green, new(c.Bore * 1.5f, 0.12f * scale, 0.10f * scale), 0.02f), new(c.X, Mathf.Lerp(bed, foot, 0.42f), sz * 0.76f * scale));
                b.Add(ModelKit.Box(Steel, new(0.26f * scale, 2 * throwOf + 0.5f * scale, 0.07f * scale), 0.01f), new(c.X, slide, -0.30f * scale));
                b.Add(ModelKit.Box(Green, new(0.34f * scale, 2 * throwOf + 0.6f * scale, 0.10f * scale), 0.02f), new(c.X, slide, -0.38f * scale));
            }
            // Bearings on both sides of each crank.
            foreach (float x in stands.SelectMany(c => new[] { c.X - 0.42f * scale, c.X + 0.42f * scale }))
            {
                b.Add(ModelKit.Box(Green, new(0.24f * scale, shaft - bed, 0.62f * scale), 0.03f, taper: 0.75f), new(x, (bed + shaft) / 2, 0));
                b.Add(ModelKit.Disc(Brass, 0.20f * scale, 0.22f * scale, 0.02f, 24), new(x, shaft, 0), AlongX);
                b.Add(ModelKit.Box(Green, new(0.20f * scale, 0.10f * scale, 0.46f * scale), 0.03f), new(x, shaft + 0.17f * scale, 0));
                Oiler(b, new(x, shaft + 0.22f * scale, 0));
            }
            if (wheel <= 0) return;
            // Beyond the wheel a bearing of its own, and a kerb around the pit.
            float outer = GreatWheelX - 0.75f;
            Steps(b, Stone, new(outer, 0, 0), new(0.75f, shaft - 0.55f, 1.4f), 3, 0.06f);
            b.Add(ModelKit.Box(Green, new(0.34f, 0.60f, 0.80f), 0.03f, taper: 0.72f), new(outer, shaft - 0.27f, 0));
            b.Add(ModelKit.Disc(Brass, 0.22f, 0.34f, 0.02f, 24), new(outer, shaft, 0), AlongX);
            Oiler(b, new(outer, shaft + 0.22f, 0));
        }));
        // What sits on the legs, and trembles along its axis if something is loose below.
        model.With(Part("Cylinders", b =>
        {
            foreach (var c in stands)
            {
                float r = c.Bore;
                Turned(b, Iron, new(c.X, foot, 0), default, 48, (0, 0), (r + 0.13f, 0), (r + 0.13f, 0.10f), (r + 0.04f, 0.12f));
                Turned(b, Wood, new(c.X, foot + 0.10f, 0), default, 48, (r + 0.05f, 0), (r + 0.05f, tall - 0.18f));
                for (int i = 0; i < 4; i++) b.Add(Hoop(Brass, r + 0.066f, r, 0.05f), new(c.X, foot + 0.24f + i * (tall - 0.46f) / 3, 0));
                Turned(b, Iron, new(c.X, foot + tall - 0.10f, 0), default, 48, (r + 0.13f, 0), (r + 0.13f, 0.10f));
                Turned(b, Steel, new(c.X, foot + tall, 0), default, 48, (r + 0.10f, 0), (r + 0.10f, 0.05f), (r * 0.7f, 0.08f), (r * 0.62f, 0.13f), (r * 0.22f, 0.16f), (r * 0.20f, 0.24f), (0, 0.25f));
                Studs(b, Brass, new(c.X, foot + tall + 0.05f, 0), Vector3.Up, r + 0.045f, 20, 0.024f);
                foreach (int s in new[] { -1, 1 }) Oiler(b, new(c.X + s * r * 0.5f, foot + tall + 0.12f, 0));
                Turned(b, Brass, new(c.X, foot - 0.16f, 0), default, 20, (0.06f, 0), (0.12f, 0.02f), (0.12f, 0.07f), (0.09f, 0.16f));
                // The box of the valve in front, with a dial that one reads from the platform.
                b.Add(ModelKit.Box(Green, new(r * 1.1f, tall * 0.72f, 0.34f), 0.03f), new(c.X, foot + tall * 0.48f, r + 0.16f));
                b.Add(ModelKit.Box(Steel, new(r * 1.0f, tall * 0.62f, 0.03f), 0.02f), new(c.X, foot + tall * 0.48f, r + 0.34f));
                Dial(b, new(c.X, foot + tall * 0.55f, r + 0.40f), 0.15f * scale + 0.02f, good: 0.60f * (1 - 0.6f * Array.IndexOf(stands, c) / stands.Length));
            }
            for (int i = 0; i + 1 < stands.Length; i++) // from one to the next over a stout pipe
            {
                Stand a = stands[i], e = stands[i + 1];
                float y = foot + tall * 0.75f, z = -Mathf.Min(a.Bore, e.Bore) - 0.14f;
                Pipe(b, Copper, 0.15f * scale, new(a.X, y, z + 0.1f), new(a.X, y, z - 0.18f), new(e.X, y, z - 0.18f), new(e.X, y, z + 0.1f));
            }
        }), (n, s, _) => n.Position = new(0, s.Tremble, 0));
        foreach (var c in stands)
        {
            var needle = Needle(new(c.X, foot + tall * 0.55f, c.Bore + 0.435f), 0.12f * scale + 0.015f);
            float share = 1 - 0.6f * Array.IndexOf(stands, c) / Math.Max(1, stands.Length);
            model.With(needle, (n, s, t) => Point(n, s.Pressure * share + 0.004f * Mathf.Sin(t * 9 + c.X)));
            Pose(model, c, shaft, throwOf, rod, foot, scale);
            model.Gland(new(c.X, foot - 0.12f, 0.12f), c.Ahead * Mathf.Tau);
        }
        // The shaft with its cranks, the wheel and an eccentric for each valve.
        model.With(Part("Shaft", b =>
        {
            b.Rod(Steel, new(wheel > 0 ? GreatWheelX - 0.95f : left - 0.1f, 0, 0), new(stands[0].X - 0.40f * scale, 0, 0), 0.15f * scale, 24);
            b.Rod(Steel, new(stands[^1].X + 0.40f * scale, 0, 0), new(right + 0.25f, 0, 0), 0.15f * scale, 24);
            for (int i = 0; i + 1 < stands.Length; i++) b.Rod(Steel, new(stands[i].X + 0.24f * scale, 0, 0), new(stands[i + 1].X - 0.24f * scale, 0, 0), 0.15f * scale, 24);
            foreach (var c in stands)
            {
                var turn = new Basis(Vector3.Right, c.Ahead * Mathf.Tau);
                foreach (int s in new[] { -1, 1 })
                    b.Place(ModelKit.Box(Steel, new(0.13f * scale, throwOf * 1.9f, 0.36f * scale), 0.05f, taper: 0.8f), new(turn, new Vector3(c.X + s * 0.20f * scale, 0, 0) + turn * new Vector3(0, throwOf * 0.35f, 0)));
                b.Rod(Steel, new Vector3(c.X - 0.2f * scale, 0, 0) + turn * Vector3.Up * throwOf, new Vector3(c.X + 0.2f * scale, 0, 0) + turn * Vector3.Up * throwOf, 0.10f * scale, 20);
            }
            if (wheel > 0) Flywheel(b, GreatWheelX, wheel, 0.62f, 8);
        }, new(0, shaft, 0)), (n, s, _) => n.Rotation = new(s.Turn, 0, 0));
        // The governor on a stand of its own over the free end of the shaft: that is where one sees from afar that such an engine races.
        float stand = right + 0.12f;
        model.With(Part("Stand", b =>
        {
            b.Add(ModelKit.Box(Green, new(0.26f * scale, shaft + 0.30f * scale - bed, 0.30f * scale), 0.03f, taper: 0.7f), new(stand, (bed + shaft + 0.30f * scale) / 2, 0.42f * scale));
            Turned(b, Brass, new(stand, shaft + 0.28f * scale, 0.42f * scale), default, 20, (0.13f * scale, 0), (0.13f * scale, 0.04f), (0.05f, 0.08f));
            b.Rod(Steel, new(stand, shaft, 0), new(stand, shaft, 0.42f * scale), 0.035f * scale, 12);
        }));
        var balls = Governor();
        balls.Scale = Vector3.One * 1.5f * scale;
        balls.Position = new(stand, shaft + 0.32f * scale, 0.42f * scale);
        model.With(balls, (n, s, _) => { Swing(n, s); n.Scale = Vector3.One * 1.5f * scale; });
        return model.Bearing(new(stands[0].X - 0.42f * scale, shaft, 0), 0.20f * scale, 0.22f * scale);
    }

    /// <summary>The rod and the crosshead of one cylinder, and the piston rod that goes up out of it.</summary>
    private static void Pose(SteamModel model, Stand c, float shaft, float throwOf, float rod, float foot, float scale)
    {
        (float Y, Vector3 Pin) At(SteamSigns s)
        {
            float a = s.Turn + c.Ahead * Mathf.Tau;
            var pin = new Vector3(0, Mathf.Cos(a), Mathf.Sin(a)) * throwOf;
            return (pin.Y + Mathf.Sqrt(rod * rod - pin.Z * pin.Z), pin);
        }
        model.With(Part("Rod", b =>
        {
            b.Rod(Steel, new(0, 0.16f * scale, 0), new(0, rod - 0.10f * scale, 0), 0.062f * scale, 16);
            foreach (float y in new[] { 0f, rod }) b.Add(ModelKit.Disc(Brass, (y == 0 ? 0.19f : 0.13f) * scale, 0.20f * scale, 0.015f, 24), new(0, y, 0), AlongX);
            b.Add(ModelKit.Box(Steel, new(0.17f * scale, 0.13f * scale, 0.42f * scale), 0.02f), new(0, -0.15f * scale, 0));
        }), (n, s, _) =>
        {
            var (y, pin) = At(s);
            n.Position = new Vector3(c.X, shaft, 0) + pin + new Vector3(0, 0.02f * s.Knock * Jerk(s.Turn), 0);
            n.Rotation = new(Mathf.Atan2(-pin.Z, y - pin.Y), 0, 0);
        });
        model.With(Part("Crosshead", b =>
        {
            b.Add(ModelKit.Box(Steel, new(0.24f * scale, 0.30f * scale, 0.24f * scale), 0.03f), default);
            b.Add(ModelKit.Box(Brass, new(0.27f * scale, 0.38f * scale, 0.10f * scale), 0.015f), new(0, 0, -0.20f * scale));
            b.Rod(Steel, default, new(0, foot - shaft - rod + throwOf, 0), 0.055f * scale, 16);
        }), (n, s, _) => n.Position = new(c.X, shaft + At(s).Y, 0));
    }

    /// <summary>Where the wheel of the <see cref="GreatEngine"/> turns, how large it is, and how high its shaft lies: it reaches 0.85 m under the floor and through the walk above.</summary>
    public const float GreatWheelX = -2.95f, GreatWheelRadius = 3.0f, GreatShaft = 2.15f;

    /// <summary>The engine of a large mill about 1890: two cylinders side by side, 7 m high, with a flywheel through two floors. Its shaft lies along X.</summary>
    public static SteamModel GreatEngine() => StandingEngine("GreatEngine", new Stand[] { new(-0.95f, 0.78f, 0), new(1.10f, 0.50f, 0.25f) }, GreatShaft, 1, GreatWheelRadius);

    /// <summary>The engine of a small steamer about 1890: the steam works in three cylinders one after the other. Low and close, to fit between the ribs; 3.9 m high.</summary>
    public static SteamModel ShipEngine() => StandingEngine("ShipEngine", new Stand[] { new(-1.45f, 0.62f, 0), new(0.10f, 0.44f, 1 / 3f), new(1.30f, 0.30f, 2 / 3f) }, 0.85f, 0.68f);

    /// <summary>
    /// A boiler over three floors, 4 m wide and 3.4 m deep, for a house with storeys of <see cref="SteamIron.Storey"/>: at the bottom the ashes fall out, on the first floor
    /// it is fired, on the second one reads its glasses. Front at +Z; the origin is on the lowest floor, in the middle.
    /// </summary>
    public static SteamModel TallBoiler()
    {
        const float wide = 4f, deep = 3.4f, floor = SteamIron.Storey, top = 6.85f, drum = 7.85f, front = deep / 2, radius = 0.50f;
        var model = new SteamModel { Name = "TallBoiler" };
        model.With(Part("Body", b =>
        {
            b.Add(ModelKit.Box(Bricks, new(wide, top, deep - 0.1f), 0.02f), new(0, top / 2, -0.05f));
            foreach (float y in new[] { 0.12f, floor - 0.12f, top }) b.Add(ModelKit.Box(Stone, new(wide + 0.14f, 0.20f, deep + 0.04f), 0.02f), new(0, y, -0.05f));
            // Irons that hold the brickwork together.
            foreach (float z in new[] { -1.3f, -0.1f, 1.1f })
                foreach (int s in new[] { -1, 1 })
                {
                    b.Add(ModelKit.Box(Iron, new(0.06f, top - 0.2f, 0.18f), 0.012f), new(s * (wide / 2 + 0.03f), top / 2, z));
                    foreach (float y in new[] { 0.6f, 2.6f, 4.6f, 6.1f }) b.Add(ModelKit.Disc(Brass, 0.05f, 0.06f, 0.012f, 8), new(s * (wide / 2 + 0.08f), y, z), AlongX);
                }
            // Below: three mouths for the ashes, with their slides drawn up.
            for (int i = -1; i <= 1; i++)
            {
                b.Add(ModelKit.Box(Iron, new(0.98f, 1.25f, 0.08f), 0.02f), new(i * 1.22f, 0.86f, front));
                b.Add(ModelKit.Box(b.Paint(new(0.012f, 0.010f, 0.010f), 1), new(0.72f, 0.72f, 0.10f), 0.01f), new(i * 1.22f, 0.60f, front));
                b.Add(ModelKit.Box(Steel, new(0.76f, 0.34f, 0.03f), 0.01f), new(i * 1.22f, 1.18f, front + 0.06f));
                b.Rod(Steel, new(i * 1.22f, 1.3f, front + 0.08f), new(i * 1.22f, 2.3f, front + 0.08f), 0.018f, 6);
                Handwheel(b, new(i * 1.22f, 2.3f, front + 0.14f), AlongZ, 0.16f);
            }
            // The iron front of the firing floor.
            b.Add(ModelKit.Box(Iron, new(wide - 0.06f, top - floor - 0.15f, 0.10f), 0.02f), new(0, (top + floor) / 2 - 0.02f, front));
            foreach (float x in new[] { -1.93f, 0f, 1.93f })
            {
                b.Add(ModelKit.Box(Green, new(0.16f, top - floor - 0.1f, 0.15f), 0.02f), new(x, (top + floor) / 2, front + 0.03f));
                for (float y = floor + 0.25f; y < top - 0.1f; y += 0.3f) b.Add(ModelKit.Disc(Brass, 0.022f, 0.03f, 0.006f, 6), new(x, y, front + 0.115f), AlongZ);
            }
            // Over the fires the ends of the tubes, each with its lid.
            foreach (int s in new[] { -1, 1 })
                for (int row = 0; row < 4; row++)
                    for (int i = 0; i < 7; i++)
                    {
                        Vector3 at = new(s * 0.97f + (i - 3) * 0.225f + (row % 2 - 0.5f) * 0.06f, floor + 1.72f + row * 0.26f, front + 0.05f);
                        b.Add(ModelKit.Disc(Steel, 0.085f, 0.05f, 0.012f, 12), at, AlongZ);
                        b.Add(ModelKit.Disc(Brass, 0.030f, 0.09f, 0.008f, 6), at, AlongZ);
                    }
            Sunburst(b, new(0, floor + 2.62f, front + 0.13f), 0.24f);
            // On top two drums that reach forward, with their ends to the platform.
            foreach (int s in new[] { -1, 1 })
            {
                b.Add(ModelKit.Turned(Stuff.Enamel(new(0.075f, 0.055f, 0.045f), 0.5f), 48, 25, (0, 0), (radius * 0.6f, 0.03f), (radius, 0.14f), (radius, deep + 0.1f), (radius * 0.6f, deep + 0.22f), (0, deep + 0.25f)), new(s * 1.0f, drum, -front - 0.05f), AlongZ);
                foreach (float z in new[] { -1.4f, -0.4f, 0.6f, 1.5f }) b.Add(Hoop(Brass, radius + 0.014f, radius - 0.02f, 0.06f), new(s * 1.0f, drum, z), AlongZ);
                Studs(b, Steel, new(s * 1.0f, drum, front + 0.08f), Vector3.Back, radius - 0.03f, 28, 0.018f);
                foreach (float z in new[] { -1.1f, 0.9f }) b.Add(ModelKit.Box(Iron, new(0.9f, drum - radius - top + 0.2f, 0.14f), 0.02f), new(s * 1.0f, (drum - radius + top) / 2, z));
                WaterGlass(b, new(s * 1.0f - 0.18f, drum + 0.02f, front + 0.24f), 0.40f);
                Dial(b, new(s * 1.0f + 0.16f, drum + 0.06f, front + 0.22f), 0.17f);
                Turned(b, Iron, new(s * 1.0f, drum + radius - 0.03f, -0.2f), default, 24, (0.18f, 0), (0.18f, 0.06f), (0.11f, 0.09f), (0.11f, 0.30f), (0.17f, 0.32f), (0.17f, 0.52f), (0, 0.56f));
                Handwheel(b, new(s * 1.0f, drum + radius + 0.72f, -0.2f), default, 0.20f);
                b.Rod(Steel, new(s * 1.0f, drum + radius + 0.5f, -0.2f), new(s * 1.0f, drum + radius + 0.72f, -0.2f), 0.02f, 8);
            }
            Pipe(b, Copper, 0.13f, new(-1.0f, drum + radius + 0.38f, -0.2f), new(1.0f, drum + radius + 0.38f, -0.2f), new(wide / 2 + 0.3f, drum + radius + 0.38f, -0.2f));
        }));
        foreach (int s in new[] { -1, 1 })
        {
            Hearth(model, new(s * 0.97f, floor + 1.02f, front + 0.07f), 0.44f);
            model.With(Needle(new(s * 1.0f + 0.16f, drum + 0.06f, front + 0.255f), 0.145f), (n, g, t) => Point(n, g.Pressure + 0.004f * Mathf.Sin(t * 9 + s)));
            model.With(Water(0.40f, new(s * 1.0f - 0.18f, drum + 0.02f - 0.20f, front + 0.255f)), (n, g, t) => Level(n, g, t));
        }
        // The ashes still glow when they fall.
        for (int i = -1; i <= 1; i++)
        {
            int own = i;
            model.With(Ember(m => ModelKit.Box(m, new(0.62f, 0.14f, 0.03f), 0.02f), new(i * 1.22f, 0.34f, front + 0.05f), 0.4f), (n, s, t) => Burn(n, 0.55f * s.Heat, t + own * 3, 1.6f));
        }
        model.With(new OmniLight3D { Name = "AshLight", Position = new(0, 0.55f, front + 0.6f), OmniRange = 3.2f, LightColor = new(1f, 0.36f, 0.10f), OmniAttenuation = 1.3f }, (n, s, t) => ((OmniLight3D)n).LightEnergy = 0.9f * s.Fire * Flicker(t));
        return model;
    }
}
