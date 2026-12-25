using Godot;
using static PropKit;

/// <summary>
/// What makes many floors out of one hall: gratings to walk on, railings, stairs, ladders, posts, and the ribs and plates of a ship. Walks are open
/// iron, so that one sees through them who stands below. Sizes in metres; the top of a walk is at its origin's height.
/// </summary>
public static class SteamIron
{
    /// <summary>From one floor of an engine house to the next, and how high a railing is. Floors lie on the borders of cells, so walks are whole metres high, long and wide.</summary>
    public const float Storey = 4, RailHigh = 1.0f;

    private static Material Iron => Stuff.Enamel(new(0.075f, 0.072f, 0.075f), 0.50f, 0.8f);
    private static Material Green => Stuff.Enamel(SteamProps.Bottle, 0.36f);
    private static Material Brass => Stuff.Metal(new(0.90f, 0.64f, 0.27f), 0.26f);
    private static Material Steel => Stuff.Metal(new(0.50f, 0.49f, 0.49f), 0.34f, 0.5f);

    /// <summary>
    /// A walk of grating, <paramref name="longX"/> by <paramref name="longZ"/>, with its middle at the origin. The bars are real, so lamps throw their
    /// shadow on what is below; they lie across the shorter way.
    /// </summary>
    public static Node3D Walk(float longX, float longZ)
    {
        var b = new ModelBuilder();
        bool along = longX >= longZ;
        float length = along ? longX : longZ, wide = along ? longZ : longX;
        Vector3 At(float l, float y, float w) => along ? new(l, y, w) : new(w, y, l);
        Vector3 Size(float l, float y, float w) => along ? new(l, y, w) : new(w, y, l);
        const float gap = 0.085f;
        int bars = Mathf.Max(1, Mathf.RoundToInt(length / gap));
        var bar = ModelKit.Box(Steel, Size(0.016f, 0.035f, wide - 0.06f), 0);
        for (int i = 0; i < bars; i++) b.Add(bar, At(-length / 2 + length * (i + 0.5f) / bars, -0.018f, 0));
        int ties = Mathf.Max(1, Mathf.RoundToInt(wide / 0.33f));
        for (int i = 1; i < ties; i++) b.Add(ModelKit.Box(Steel, Size(length, 0.016f, 0.014f), 0), At(0, -0.012f, -wide / 2 + wide * i / ties));
        // The channel irons at its edges and the beams under it.
        foreach (int s in new[] { -1, 1 })
        {
            b.Add(ModelKit.Box(Green, Size(length, 0.18f, 0.045f), 0.006f), At(0, -0.085f, s * (wide / 2 - 0.022f)));
            b.Add(ModelKit.Box(Green, Size(length, 0.022f, 0.09f), 0.004f), At(0, -0.165f, s * (wide / 2 - 0.045f)));
        }
        int beams = Mathf.Max(1, Mathf.RoundToInt(length / 1.5f));
        for (int i = 0; i <= beams; i++) b.Add(ModelKit.Box(Green, Size(0.05f, 0.13f, wide - 0.05f), 0.006f), At(Mathf.Lerp(-length / 2 + 0.025f, length / 2 - 0.025f, i / (float)beams), -0.105f, 0));
        return b.Build("Walk");
    }

    /// <summary>A railing along some corners: posts with balls, two bars, the upper one of brass, and a kick plate.</summary>
    public static Node3D Railing(params Vector3[] corners)
    {
        var b = new ModelBuilder();
        for (int i = 0; i + 1 < corners.Length; i++) Rails(b, corners[i], corners[i + 1], i + 2 == corners.Length);
        return b.Build("Railing");
    }

    /// <summary>The same along the open side of a stair, with a rail of dark wood: it lies across a wall, where a line of brass would be taken for a pipe.</summary>
    public static Node3D Handrail(Vector3 from, Vector3 to)
    {
        var b = new ModelBuilder();
        Rails(b, from, to, rail: b.Paint(new(0.10f, 0.055f, 0.035f), 0.45f));
        return b.Build("Handrail");
    }

    private static void Rails(ModelBuilder b, Vector3 from, Vector3 to, bool last = true, Material? rail = null)
    {
        float length = from.DistanceTo(to);
        int fields = Mathf.Max(1, Mathf.RoundToInt(length / 1.25f));
        for (int i = 0; i < fields + (last ? 1 : 0); i++)
        {
            var at = from.Lerp(to, i / (float)fields);
            b.Rod(Iron, at, at + Vector3.Up * RailHigh, 0.018f, 8);
            foreach (float y in new[] { 0.55f, RailHigh }) b.Add(SoftMesh.Ball(rail == null ? Brass : Iron, 0.032f, 0.032f, 0.032f, 10), at + Vector3.Up * y);
        }
        b.Rod(rail ?? Brass, from + Vector3.Up * RailHigh, to + Vector3.Up * RailHigh, rail == null ? 0.018f : 0.03f, 8);
        b.Rod(Iron, from + Vector3.Up * 0.55f, to + Vector3.Up * 0.55f, 0.013f, 6);
    }

    /// <summary>
    /// Open iron stairs that climb towards -Z: foot at the origin, <paramref name="rise"/> up over <paramref name="run"/>. People walk up half a metre
    /// per metre; what is steeper needs the rules for steep stairs or ladders.
    /// </summary>
    public static Node3D Stairs(float rise, float run, float wide = 0.9f)
    {
        var b = new ModelBuilder();
        Vector3 foot = default, head = new(0, rise, -run);
        var way = (head - foot).Normalized();
        var turn = new Basis(Vector3.Right, Mathf.Atan2(rise, run));
        foreach (int s in new[] { -1, 1 })
        {
            var side = Vector3.Right * s * wide / 2;
            b.Place(ModelKit.Box(Green, new(0.04f, 0.24f, head.Length()), 0.006f), new(turn, side + head / 2));
            Rails(b, side + way * 0.15f, side + head);
        }
        int steps = Mathf.RoundToInt(rise / 0.21f);
        for (int i = 1; i < steps; i++)
        {
            var at = head * (i / (float)steps);
            for (int k = 0; k < 4; k++) b.Add(ModelKit.Box(Steel, new(wide - 0.04f, 0.03f, 0.018f), 0), at + new Vector3(0, 0, (k - 1.5f) * 0.065f));
            b.Add(ModelKit.Box(Brass, new(wide - 0.04f, 0.035f, 0.02f), 0.004f), at + new Vector3(0, 0, 0.13f)); // worn bright
        }
        return b.Build("Stairs");
    }

    /// <summary>A ladder against a wall that faces +Z, with bars that run on beyond the top to hold on to.</summary>
    public static Node3D Ladder(float high)
    {
        var b = new ModelBuilder();
        foreach (int s in new[] { -1, 1 })
        {
            b.Rod(Iron, new(s * 0.22f, 0, 0.12f), new(s * 0.22f, high + RailHigh, 0.12f), 0.022f, 8);
            foreach (float y in new[] { 0.4f, high - 0.3f }) b.Rod(Iron, new(s * 0.22f, y, 0.12f), new(s * 0.22f, y, 0), 0.016f, 6);
        }
        for (float y = 0.28f; y < high; y += 0.28f) b.Rod(Steel, new(-0.22f, y, 0.12f), new(0.22f, y, 0.12f), 0.014f, 6);
        return b.Build("Ladder");
    }

    /// <summary>A slim iron post under a walk, with brackets that spread at its head.</summary>
    public static Node3D Post(float high)
    {
        var b = new ModelBuilder();
        b.Add(ModelKit.Turned(Green, 20, 35, (0.17f, 0), (0.17f, 0.08f), (0.11f, 0.12f), (0.11f, 0.50f), (0.13f, 0.53f), (0.13f, 0.58f), (0.075f, 0.63f), (0.065f, high - 0.5f), (0.10f, high - 0.46f), (0.10f, high - 0.40f), (0.065f, high - 0.36f), (0.065f, high - 0.18f)), default);
        foreach (float y in new[] { 0.53f, high - 0.46f }) b.Add(ModelKit.Turned(Brass, 20, 0, (0.06f, 0), (0.135f, 0), (0.135f, 0.03f), (0.06f, 0.03f)), new(0, y, 0));
        for (int i = 0; i < 4; i++)
        {
            var way = Vector3.Right.Rotated(Vector3.Up, i * Mathf.Pi / 2);
            b.Rod(Green, way * 0.06f + Vector3.Up * (high - 0.55f), way * 0.42f + Vector3.Up * (high - 0.19f), 0.022f, 8);
        }
        return b.Build("Post");
    }

    /// <summary>A connecting rod of the large engine, ready to be put in, on two wooden trestles. Along X, 2.9 m long.</summary>
    public static Node3D SpareRod()
    {
        var b = new ModelBuilder();
        var wood = Stuff.Of(Laid.Boards, new(0.36f, 0.22f, 0.12f), new(0.16f, 0.09f, 0.05f), 0.8f);
        foreach (int s in new[] { -1, 1 })
        {
            b.Add(ModelKit.Box(wood, new(0.12f, 0.10f, 0.80f), 0.01f), new(s * 0.85f, 0.66f, 0));
            foreach (int z in new[] { -1, 1 }) foreach (int x in new[] { -1, 1 }) b.Rod(wood, new(s * 0.85f + x * 0.17f, 0, z * 0.32f), new(s * 0.85f, 0.64f, z * 0.28f), 0.032f, 6);
        }
        b.Rod(Steel, new(-1.2f, 0.79f, 0), new(1.2f, 0.79f, 0), 0.075f, 18);
        foreach (int s in new[] { -1, 1 }) b.Add(ModelKit.Ring(Brass, s < 0 ? 0.21f : 0.15f, 0.12f), new(s * 1.33f, 0.79f, 0));
        return b.Build("SpareRod");
    }

    /// <summary>A small drum of oil with a brass tap, 0.8 m high.</summary>
    public static Node3D OilDrum()
    {
        var b = new ModelBuilder();
        var paint = Stuff.Enamel(SteamProps.Oxblood, 0.45f, 0.6f);
        b.Add(ModelKit.Disc(paint, 0.27f, 0.78f, 0.02f, 28), new(0, 0.40f, 0));
        foreach (float y in new[] { 0.05f, 0.28f, 0.53f, 0.76f }) b.Add(ModelKit.Disc(Iron, 0.285f, 0.035f, 0.01f, 28), new(0, y, 0));
        b.Rod(Brass, new(0, 0.14f, 0.26f), new(0, 0.14f, 0.37f), 0.025f, 10);
        b.Rod(Brass, new(0, 0.14f, 0.34f), new(0, 0.21f, 0.34f), 0.012f, 8);
        b.Add(ModelKit.Disc(Brass, 0.05f, 0.03f, 0.008f, 14), new(0.12f, 0.80f, 0.08f));
        return b.Build("OilDrum");
    }

    /// <summary>A crane that runs under the roof: two girders along Z on a bridge, a crab with its drum, and the hook <paramref name="drop"/> metres below.</summary>
    public static Node3D Crane(float span, float drop)
    {
        var b = new ModelBuilder();
        foreach (int s in new[] { -1, 1 })
        {
            foreach (float y in new[] { 0f, 0.55f }) b.Add(ModelKit.Box(Green, new(0.16f, 0.06f, span), 0.008f), new(s * 0.55f, y, 0));
            int fields = Mathf.RoundToInt(span / 0.6f);
            for (int i = 0; i < fields; i++)
                b.Rod(Green, new(s * 0.55f, i % 2 == 0 ? 0 : 0.55f, -span / 2 + span * i / fields), new(s * 0.55f, i % 2 == 0 ? 0.55f : 0, -span / 2 + span * (i + 1) / fields), 0.026f, 6);
            b.Add(ModelKit.Box(Iron, new(1.7f, 0.22f, 0.26f), 0.02f), new(0, -0.10f, s * (span / 2 - 0.15f)));
        }
        b.Add(ModelKit.Box(Iron, new(1.25f, 0.16f, 0.9f), 0.02f), new(0, 0.67f, 0));
        b.Add(ModelKit.Disc(Steel, 0.20f, 0.8f, 0.02f, 24), new(0, 0.95f, 0), new(0, 0, 90));
        foreach (int s in new[] { -1, 1 })
        {
            b.Add(ModelKit.Disc(Iron, 0.28f, 0.05f, 0.01f, 24), new(s * 0.42f, 0.95f, 0), new(0, 0, 90));
            b.Rod(Iron, new(s * 0.07f, 0.8f, 0), new(s * 0.05f, -drop + 0.30f, 0), 0.012f, 6);
        }
        b.Add(ModelKit.Box(Stuff.Enamel(SteamProps.Oxblood, 0.4f), new(0.22f, 0.34f, 0.16f), 0.03f), new(0, -drop + 0.22f, 0));
        Curve(b, Iron, 0.035f, new(0, -drop + 0.06f, 0), new(0, -drop - 0.06f, 0), new(0.11f, -drop - 0.17f, 0), new(0, -drop - 0.28f, 0), new(-0.11f, -drop - 0.18f, 0));
        return b.Build("Crane");
    }

    /// <summary>
    /// The side of a ship from within, along X and facing +Z: plates in rows with their rivets, a rib every metre that follows the bend of the hull to its
    /// floor, and stringers. The origin is at the foot, where the bend ends; it reaches 1.1 m further out at the top.
    /// </summary>
    public static Node3D Hull(int length, float high)
    {
        var b = new ModelBuilder();
        var plate = Stuff.Enamel(new(0.24f, 0.13f, 0.095f), 0.55f, 0.9f);
        var rib = Stuff.Enamel(new(0.33f, 0.19f, 0.12f), 0.5f, 0.7f);
        const int bend = 8;
        var line = new Vector3[bend + 1];
        for (int i = 0; i <= bend; i++)
        {
            float t = i / (float)bend;
            line[i] = new(0, high * Mathf.Pow(t, 1.35f), -1.1f * Mathf.Pow(t, 0.55f));
        }
        for (int i = 0; i < bend; i++)
        {
            Vector3 from = line[i], to = line[i + 1], middle = (from + to) / 2;
            var turn = new Basis(Vector3.Right, Mathf.Atan2(to.Z - from.Z, to.Y - from.Y));
            float tall = from.DistanceTo(to);
            // Every second row lies over its neighbours.
            b.Place(ModelKit.Box(plate, new(length, tall + 0.10f, 0.03f), 0.004f), new(turn, middle + turn * new Vector3(0, 0, i % 2 == 0 ? -0.03f : 0)));
            for (int x = 0; x <= length; x++)
            {
                b.Place(ModelKit.Box(rib, new(0.035f, tall + 0.03f, 0.22f), 0.004f), new(turn, middle + turn * new Vector3(x - length / 2f, 0, 0.10f)));
                b.Place(ModelKit.Box(rib, new(0.13f, tall + 0.03f, 0.025f), 0.004f), new(turn, middle + turn * new Vector3(x - length / 2f, 0, 0.21f)));
            }
            var rivet = ModelKit.Disc(plate, 0.016f, 0.02f, 0.006f, 5);
            for (int k = 0; k < length * 5; k++)
                b.Place(rivet, new(turn * new Basis(Vector3.Right, Mathf.Pi / 2), from + turn * new Vector3(-length / 2f + (k + 0.5f) / 5, 0.03f, 0.02f)));
        }
        foreach (int i in new[] { 3, 6 }) b.Add(ModelKit.Box(rib, new(length, 0.05f, 0.30f), 0.005f), line[i] + new Vector3(0, 0, 0.13f));
        return b.Build("Hull");
    }
}
