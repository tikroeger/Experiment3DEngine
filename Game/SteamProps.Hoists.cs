using System;
using Godot;

/// <summary>Winches and hoists in the dark iron of the steam plant.</summary>
public static partial class SteamProps
{
    /// <summary>For <see cref="HoistView"/>: riveted lattice posts, spoked wheels, a cage of iron, and a drum with an oxblood flange that shows from afar whether it turns.</summary>
    public static readonly HoistLook Hoists = new()
    {
        Rope = b => b.Add(ModelKit.Disc(b.Paint(new Color(0.66f, 0.55f, 0.38f), 0.8f), 0.024f, 1, 0.001f, 8)),
        Wheel = b =>
        {
            const float r = HoistLook.WheelRadius;
            // A rim with a groove for the rope.
            b.Add(ModelKit.Turned(Iron, 40, 25, (r - 0.07f, -0.05f), (r + 0.035f, -0.05f), (r + 0.035f, -0.035f), (r - 0.022f, 0), (r + 0.035f, 0.035f), (r + 0.035f, 0.05f), (r - 0.07f, 0.05f), (r - 0.07f, -0.05f)), default, AlongX);
            for (int i = 0; i < 6; i++)
            {
                var way = Vector3.Up.Rotated(Vector3.Right, i * Mathf.Tau / 6);
                b.Rod(i == 0 ? Brass : Red, way * 0.05f, way * (r - 0.06f), 0.022f, 8);
            }
            Turned(b, Brass, default, AlongX, 20, (0, -0.10f), (0.035f, -0.10f), (0.035f, -0.06f), (0.075f, -0.06f), (0.075f, 0.06f), (0.035f, 0.06f), (0.035f, 0.10f), (0, 0.10f));
            b.Add(ModelKit.Disc(Steel, 0.028f, 0.34f, 0.004f, 12), default, AlongX);
        },
        Drum = b =>
        {
            // The rope lies on it turn by turn.
            const int turns = 13;
            const float half = 0.29f, r = HoistLook.DrumRadius;
            var outline = new (float, float)[turns * 2 + 1];
            for (int i = 0; i < outline.Length; i++) outline[i] = (i % 2 == 0 ? r - 0.022f : r, Mathf.Lerp(-half, half, i / (float)(outline.Length - 1)));
            b.Add(ModelKit.Turned(b.Paint(new Color(0.50f, 0.40f, 0.26f), 0.85f), 32, 50, outline), default, AlongX);
            foreach (int s in new[] { -1, 1 })
            {
                b.Add(ModelKit.Disc(Red, r + 0.09f, 0.04f, 0.008f, 40), new(s * 0.31f, 0, 0), AlongX);
                Studs(b, Brass, new(s * 0.332f, 0, 0), Vector3.Right, r + 0.055f, 10, 0.014f);
                // One pale bar from rim to rim, for the eye.
                b.Add(ModelKit.Box(b.Paint(Cream, 0.5f), new(0.012f, r * 2 + 0.06f, 0.055f), 0.004f), new(s * 0.335f, 0, 0));
                b.Add(ModelKit.Disc(Brass, 0.06f, 0.03f, 0.006f, 18), new(s * 0.345f, 0, 0), AlongX);
            }
        },
        Stand = b => WinchBed(b, -0.5f, false),
        Lamps = HoistLook.LampPost(Black, BrassTone, 0.24f, metal: 1),
        Brake = b =>
        {
            b.Add(ModelKit.Box(b.Paint(new Color(0.62f, 0.09f, 0.05f), 0.5f, 0.35f), new(0.15f, 0.07f, 0.34f), 0.02f), new(0, 0.02f, 0));
            b.Add(ModelKit.Box(Iron, new(0.19f, 0.05f, 0.40f), 0.01f), new(0, -0.04f, 0));
        },
        Weight = (b, tall) =>
        {
            const float wide = HoistLook.WeightWide;
            int slabs = Mathf.Max(2, Mathf.RoundToInt(tall / 0.16f));
            for (int i = 0; i < slabs; i++) b.Add(ModelKit.Box(Iron, new(wide - (i % 2) * 0.025f, tall / slabs - 0.008f, wide - (i % 2) * 0.025f), 0.012f), new(0, (i + 0.5f) * tall / slabs - tall / 2, 0));
            foreach (int s in new[] { -1, 1 }) b.Add(ModelKit.Box(Red, new(0.05f, tall + 0.03f, wide + 0.03f), 0.008f), new(s * 0.13f, 0, 0));
            b.Add(ModelKit.Ring(Steel, 0.07f, 0.03f), new(0, tall / 2 + 0.06f, 0), AlongZ);
        },
        Frame = HoistTower,
        Cage = CoalCage,
    };

    /// <summary>A winch on a shaft. The drum on it is bare until a hoist hangs on it; then <see cref="HoistView"/> lays the one with the rope over it, which turns.</summary>
    private static Node3D Winch(bool electric) => Part("Winch", b =>
    {
        WinchBed(b, 0, electric);
        b.Add(ModelKit.Disc(Wood, HoistLook.DrumRadius - 0.05f, 0.58f, 0.01f, 28), new(0, 0.5f, 0), AlongX);
        foreach (int s in new[] { -1, 1 }) b.Add(ModelKit.Disc(Iron, HoistLook.DrumRadius + 0.06f, 0.02f, 0.004f, 36), new(s * 0.31f, 0.5f, 0), AlongX);
    });

    /// <summary>The bed, the two bearings and the band of the brake, in one cell, the axle along X half a metre above <paramref name="floor"/>.</summary>
    private static void WinchBed(ModelBuilder b, float floor, bool electric)
    {
        Vector3 At(float x, float y, float z) => new(x, floor + y, z);
        b.Add(ModelKit.Box(Iron, new(0.98f, 0.05f, 0.86f), 0.01f), At(0, 0.025f, 0));
        foreach (int z in new[] { -1, 1 }) b.Add(ModelKit.Box(Green, new(0.96f, 0.07f, 0.10f), 0.012f), At(0, 0.085f, z * 0.34f));
        foreach (int s in new[] { -1, 1 })
        {
            float x = s * 0.425f;
            // A foot with two legs, and the cap of the bearing in brass.
            foreach (int z in new[] { -1, 1 }) b.Rod(Green, At(x, 0.10f, z * 0.30f), At(x, 0.46f, z * 0.07f), 0.035f, 8);
            b.Add(ModelKit.Box(Green, new(0.09f, 0.05f, 0.40f), 0.01f), At(x, 0.24f, 0));
            b.Add(ModelKit.Box(Green, new(0.10f, 0.14f, 0.20f), 0.02f), At(x, 0.46f, 0));
            b.Add(ModelKit.Disc(Brass, 0.085f, 0.11f, 0.01f, 20), At(x, 0.51f, 0), AlongX);
            Oiler(b, At(x, 0.62f, 0));
        }
        b.Add(ModelKit.Disc(Steel, 0.045f, 1.0f, 0.004f, 16), At(0, 0.5f, 0), AlongX);
        if (electric)
        {
            // A flat motor around the axle, its coils to be seen.
            b.Add(Hoop(Iron, 0.40f, 0.29f, 0.10f), At(-0.425f, 0.5f, 0), AlongX);
            for (int i = 0; i < 12; i++) b.Add(SoftMesh.Ball(Copper, 0.035f, 0.05f, 0.05f, 10), At(-0.47f, 0.5f, 0) + Vector3.Up.Rotated(Vector3.Right, i * Mathf.Tau / 12) * 0.25f);
        }
        // The band of the brake around one flange, and its lever with a weight.
        b.Add(Hoop(Steel, 0.372f, 0.358f, 0.045f), At(0.31f, 0.5f, 0), AlongX);
        b.Rod(Steel, At(0.31f, 0.20f, 0.30f), At(0.31f, 0.24f, 0.47f), 0.018f, 8);
        b.Add(ModelKit.Disc(Iron, 0.07f, 0.09f, 0.012f, 18), At(0.31f, 0.24f, 0.44f), AlongX);
    }

    /// <summary>A flat bar from one place to another. Its width lies along <paramref name="side"/>.</summary>
    private static void Flat(ModelBuilder b, Material m, Vector3 from, Vector3 to, Vector3 side, float wide, float thick)
    {
        var way = to - from;
        float length = way.Length();
        way /= length;
        side = (side - way * side.Dot(way)).Normalized();
        b.Place(ModelKit.Box(m, new(wide, length, thick), Mathf.Min(wide, thick) * 0.2f), new(new Basis(side, way, side.Cross(way)), (from + to) / 2));
    }

    /// <summary>Two angle irons with a zigzag of flat bars between them, riveted. <paramref name="side"/> points from the one to the other.</summary>
    private static void Lattice(ModelBuilder b, Vector3 from, Vector3 to, Vector3 side, float wide, float deep)
    {
        foreach (int s in new[] { -1, 1 }) Flat(b, Iron, from + side * (s * wide / 2), to + side * (s * wide / 2), side, 0.030f, deep);
        int bays = Mathf.Max(1, Mathf.RoundToInt((to - from).Length() / (wide * 1.1f)));
        var step = (to - from) / bays;
        var face = side.Cross(step.Normalized());
        var stud = ModelKit.Disc(Brass, 0.014f, 0.012f, 0.004f, 6);
        var turn = new Basis(new Quaternion(Vector3.Up, face));
        for (int i = 0; i < bays; i++)
        {
            int s = i % 2 == 0 ? 1 : -1;
            Flat(b, Iron, from + step * i - side * (s * wide / 2), from + step * (i + 1) + side * (s * wide / 2), side, 0.026f, 0.014f);
            foreach (int f in new[] { -1, 1 }) b.Place(stud, new(turn, from + step * i - side * (s * wide / 2) + face * (f * deep / 2)));
        }
    }

    private static void HoistTower(ModelBuilder b, HoistFrame f)
    {
        var along = ((f.To - f.From) with { Y = 0 }).Normalized();
        var across = Vector3.Up.Cross(along);
        var turned = new Basis(across, Vector3.Up, across.Cross(Vector3.Up));
        foreach (var foot in new[] { f.From, f.To })
        {
            b.Place(ModelKit.Box(Stone, new(0.52f, 0.10f, 0.30f), 0.02f), new(turned, foot + Vector3.Up * 0.05f));
            Lattice(b, foot + Vector3.Up * 0.10f, foot with { Y = f.Wheels - 0.09f }, across, 0.34f, 0.07f);
            b.Place(ModelKit.Box(Red, new(0.44f, 0.05f, 0.14f), 0.01f), new(turned, foot with { Y = f.Wheels - 0.09f }));
        }
        // Two beams with the wheels between them, and a bearing for each end of an axle.
        foreach (int s in new[] { -1, 1 })
        {
            var off = across * (s * 0.17f);
            Lattice(b, f.From with { Y = f.Wheels } - along * 0.10f + off, f.To with { Y = f.Wheels } + along * 0.10f + off, Vector3.Up, 0.13f, 0.05f);
        }
        if (f.Head is not { } head) return;
        var axle = Vector3.Up.Cross(f.ToDrum);
        float beam = f.Wheels + 0.10f;
        foreach (int s in new[] { -1, 1 })
        {
            var under = new Vector3(head.X, beam, head.Z) + axle * (s * 0.13f);
            Flat(b, Iron, under - f.ToDrum * 0.70f, under + f.ToDrum * 0.36f, axle, 0.06f, 0.06f);
            // An A of flat iron up to the axle.
            foreach (int z in new[] { -1, 1 }) Flat(b, Iron, under + f.ToDrum * (z * 0.30f), under with { Y = head.Y }, axle, 0.030f, 0.05f);
            b.Place(ModelKit.Disc(Brass, 0.06f, 0.05f, 0.01f, 16), new(new Basis(new Quaternion(Vector3.Up, axle)), under with { Y = head.Y }));
        }
    }

    /// <summary>A cage of angle iron: lattice at the sides of the posts, open where one gets on, and no roof, so that one sees what is in it.</summary>
    private static void CoalCage(ModelBuilder b, Vector3 low, Vector3 high, Vector3 along)
    {
        const float inset = 0.06f;
        var middle = ((low + high) / 2) with { Y = 0 };
        var across = Vector3.Up.Cross(along);
        float a = Mathf.Abs((high - low).Dot(along)) / 2 - inset, c = Mathf.Abs((high - low).Dot(across)) / 2 - inset;
        Vector3 At(float x, float y, float z) => middle + across * (x * c) + along * (z * a) + Vector3.Up * y;
        float kick = low.Y + 0.05f, rail = Mathf.Lerp(low.Y, high.Y, 0.55f);
        foreach (int z in new[] { -1, 1 })
        {
            foreach (int x in new[] { -1, 1 }) Flat(b, Iron, At(x, low.Y, z), At(x, high.Y, z), across, 0.055f, 0.055f);
            foreach (float y in new[] { rail, high.Y }) Flat(b, y == rail ? Red : Iron, At(-1, y, z), At(1, y, z), Vector3.Up, 0.05f, 0.03f);
            Flat(b, Red, At(-1, kick, z), At(1, kick, z), Vector3.Up, 0.12f, 0.03f);
            // A net of thin bars up to the rail.
            int bars = Mathf.Max(3, Mathf.RoundToInt(c * 2 / 0.24f));
            for (int i = 1; i < bars; i++) b.Rod(Iron, At(-1 + 2f * i / bars, kick, z), At(-1 + 2f * i / bars, rail, z), 0.010f, 6);
            foreach (int s in new[] { -1, 1 }) Flat(b, Iron, At(-s, rail, z), At(s, high.Y, z), Vector3.Up, 0.022f, 0.012f);
        }
        foreach (int x in new[] { -1, 1 }) Flat(b, Iron, At(x, high.Y, -1), At(x, high.Y, 1), Vector3.Up, 0.05f, 0.03f);
    }

    /// <summary>The lever of a brake: black iron with a brass knob.</summary>
    public static EntityModel BrakeLever() => TrapProps.Lever(Black, BrassTone);
}
