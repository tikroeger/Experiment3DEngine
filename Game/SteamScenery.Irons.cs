using Godot;

// What holds shafts and pipes at the walls of the engine house of a mill.
public static partial class SteamScenery
{
    /// <summary>
    /// An iron post at the edge of a floor that carries a shaft along Z on its head, <paramref name="high"/> over the floor, and with an arm towards +Z the upright shaft from
    /// which it comes, <paramref name="reach"/> away.
    /// </summary>
    private static Node3D Post(float high, float reach)
    {
        var b = new ModelBuilder();
        var green = Stuff.Enamel(SteamProps.Bottle, 0.3f);
        float arm = high - 1.05f;
        b.Add(ModelKit.Box(green, new(0.34f, 0.07f, 0.34f), 0.015f), new(0, 0.035f, 0));
        b.Add(ModelKit.Turned(green, 24, 30, (0.13f, 0), (0.13f, 0.12f), (0.075f, 0.22f), (0.065f, high - 0.35f), (0.12f, high - 0.24f), (0.12f, high - 0.14f)), new(0, 0.05f, 0));
        foreach (float y in new[] { 0.30f, high - 0.42f }) b.Add(ModelKit.Disc(Brass, 0.088f, 0.035f, 0.008f, 24), new(0, y, 0));
        b.Add(ModelKit.Box(green, new(0.30f, 0.10f, 0.22f), 0.02f), new(0, high - 0.10f, 0));
        b.Add(ModelKit.Disc(Brass, 0.105f, 0.18f, 0.012f, 20), new(0, high, 0), new(90, 0, 0));
        // The arm, with a tie from above, and at its end the ring round the upright shaft.
        b.Add(ModelKit.Box(green, new(0.09f, 0.14f, reach - 0.08f), 0.015f), new(0, arm, (reach - 0.08f) / 2));
        b.Rod(Iron, new(0, high - 0.30f, 0), new(0, arm + 0.06f, reach * 0.80f), 0.022f, 8);
        b.Add(ModelKit.Disc(green, 0.17f, 0.15f, 0.02f, 24), new(0, arm, reach));
        b.Add(ModelKit.Disc(Brass, 0.115f, 0.21f, 0.012f, 20), new(0, arm, reach));
        return b.Build("Post");
    }

    /// <summary>A pipe that comes out of a wall <paramref name="far"/> behind a tap, with a plate over it. The origin is the foot of the tap.</summary>
    private static Node3D Supply(float far)
    {
        var b = new ModelBuilder();
        var blue = Stuff.Enamel(new(0.075f, 0.155f, 0.215f), 0.28f);
        const float high = 0.47f;
        b.Rod(blue, new(0, high, 0), new(0, high, -far), 0.10f, 18);
        b.Add(ModelKit.Disc(blue, 0.24f, 0.06f, 0.012f, 28), new(0, high, -far + 0.17f), new(90, 0, 0));
        b.Add(ModelKit.Disc(Brass, 0.135f, 0.05f, 0.01f, 24), new(0, high, -far + 0.22f), new(90, 0, 0));
        for (int i = 0; i < 6; i++) b.Add(ModelKit.Disc(Brass, 0.022f, 0.03f, 0.005f, 6), new Vector3(0, high, -far + 0.205f) + Vector3.Up.Rotated(Vector3.Back, i * Mathf.Tau / 6) * 0.19f, new(90, 0, 0));
        b.Add(Flat(Brass, new(0.98f, 0.36f, 0.02f)), new(0, 1.42f, -far + 0.14f));
        b.Add(Flat(Stuff.Enamel(new(0.80f, 0.75f, 0.62f), 0.3f), new(0.92f, 0.30f, 0.02f)), new(0, 1.42f, -far + 0.15f));
        b.Add(ModelKit.Text(b.Paint(new(0.06f, 0.17f, 0.33f), 0.5f), "WATER", 0.19f), new(0, 1.42f, -far + 0.163f));
        return b.Build("Supply");
    }

    private static readonly Vector3[] Lamps = { new(2.6f, 3, 3.6f), new(3.4f, 1, 13.4f) };
    /// <summary>Short ones on piers in the low wall to the street, so that no post stands before shaft and engines.</summary>
    private static readonly Vector3[] LowLamps = { new(19, 1, 13.6f), new(19, 1, 8.6f) };
    /// <summary>On the walls: between the places of the customers, by the old engine, and where the fire is tended: behind boiler and coal, and over the ash pan. With the way they face, in degrees.</summary>
    private static readonly (Vector3 At, float Turn)[] WallLamps = { (new(12.5f, 2.3f, 3.10f), 0), (new(14.5f, 2.3f, 3.10f), 0), (new(16.5f, 2.3f, 3.10f), 0), (new(11.02f, 1.9f, 5.5f), 90),
        (new(5.2f, 3.3f, 3.12f), 0), (new(9.6f, 3.3f, 3.12f), 0), (new(7.4f, 1.95f, 9.02f), 0) };

    /// <summary>The lamps inside the <see cref="EngineYard"/> of level 1, by whose light the crew works in the evening.</summary>
    public static Node3D YardLamps()
    {
        var root = new Node3D { Name = "YardLamps" };
        foreach (var at in Lamps) Put(root, SteamHall.LampPost(), at.X, at.Z, 0, at.Y);
        foreach (var at in LowLamps)
        {
            var pier = new ModelBuilder();
            pier.Add(ModelKit.Box(Stuff.Of(Laid.Brick, new(0.44f, 0.17f, 0.11f), Joint, 0.4f), new(0.46f, 0.86f, 0.46f), 0.012f), new(0, 0.43f, 0));
            pier.Add(ModelKit.Box(Stuff.Of(Laid.Plaster, Trim, Joint, 0.4f), new(0.56f, 0.09f, 0.56f), 0.02f), new(0, 0.90f, 0));
            Put(root, pier.Build("Pier"), at.X, at.Z, 0, at.Y);
            Put(root, SteamHall.LampPost(1.45f), at.X, at.Z, 0, at.Y + 0.94f);
        }
        foreach (var (at, turn) in WallLamps) Put(root, SteamHall.Sconce(at.X < 11 ? 2.0f : 1.1f, at.X < 11 ? 6 : 4.5f), at.X, at.Z, turn, at.Y);
        return root;
    }
}
