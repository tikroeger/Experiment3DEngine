using System;
using Godot;

/// <summary>Where the frame of a hoist stands: a post at each end, from the ground to the axles of the wheels, and beams from one to the other.</summary>
/// <param name="From">The foot of the one post; its height is that of the ground.</param>
/// <param name="To">The foot of the other.</param>
/// <param name="Wheels">The height of the axles. The wheels are 0.12 wide and stand in line with the posts.</param>
/// <param name="Head">The middle of the wheel above the beams that leads the rope on to the drum, of a driven hoist.</param>
/// <param name="ToDrum">Level, from the head wheel to the drum. The axle lies across it.</param>
public readonly record struct HoistFrame(Vector3 From, Vector3 To, float Wheels, Vector3? Head, Vector3 ToDrum);

/// <summary>
/// What the parts of a <see cref="HoistView"/> look like. Each is built around its own middle, with axles along X. <see cref="Plain"/> is wood and iron without a style;
/// a game sets what it wants different: <c>new HoistLook { Drum = ... }</c>.
/// </summary>
public sealed class HoistLook
{
    /// <summary>The radii on which ropes lie. A model has to keep to them.</summary>
    public const float WheelRadius = 0.34f, DrumRadius = 0.26f;
    /// <summary>How wide and deep a counterweight is.</summary>
    public const float WeightWide = 0.45f;

    private static readonly Color Iron = new(0.25f, 0.27f, 0.30f), Red = new(0.78f, 0.16f, 0.11f), Beam = new(0.44f, 0.31f, 0.20f);

    public static readonly HoistLook Plain = new();

    /// <summary>A metre of rope, standing.</summary>
    public Action<ModelBuilder> Rope { get; init; } = b => b.Add(ModelKit.Disc(b.Paint(new Color(0.62f, 0.50f, 0.32f), 0.9f), 0.022f, 1, 0.001f, 6));

    public Action<ModelBuilder> Wheel { get; init; } = b =>
    {
        var iron = b.Paint(Iron, 0.45f);
        b.Add(ModelKit.Ring(iron, WheelRadius, 0.09f), default, new(0, 0, 90));
        for (int i = 0; i < 3; i++) b.Add(ModelKit.Box(iron, new(0.05f, WheelRadius * 2, 0.05f), 0.01f), default, new(i * 60, 0, 0));
        b.Add(ModelKit.Disc(iron, 0.07f, 0.24f), default, new(0, 0, 90));
    };

    /// <summary>The drum with its rope, no longer than 0.72. It should have something that is not round, so that one sees it turn.</summary>
    public Action<ModelBuilder> Drum { get; init; } = b =>
    {
        b.Add(ModelKit.Disc(b.Paint(new Color(0.52f, 0.40f, 0.24f), 0.9f), DrumRadius, 0.6f), default, new(0, 0, 90));
        foreach (float x in new[] { -0.32f, 0.32f }) b.Add(ModelKit.Disc(b.Paint(Iron, 0.45f), DrumRadius + 0.10f, 0.05f), new(x, 0, 0), new(0, 0, 90));
        foreach (float x in new[] { -0.355f, 0.355f }) b.Add(ModelKit.Box(b.Paint(Red, 0.5f), new(0.02f, DrumRadius * 1.8f, 0.07f), 0.005f), new(x, 0, 0));
    };

    /// <summary>What the drum lies in, seen from the middle of its axle, half a metre above the floor. Not drawn where a machine stands, for that has a model.</summary>
    public Action<ModelBuilder>? Stand { get; init; } = b =>
    {
        var wood = b.Paint(Beam, 0.85f);
        foreach (int s in new[] { -1, 1 })
        {
            foreach (int z in new[] { -1, 1 }) b.Rod(wood, new(s * 0.42f, -0.48f, z * 0.32f), new(s * 0.42f, -0.02f, z * 0.05f), 0.04f, 8);
            b.Add(ModelKit.Box(wood, new(0.10f, 0.08f, 0.80f), 0.01f), new(s * 0.42f, -0.46f, 0));
            b.Add(ModelKit.Disc(b.Paint(Iron, 0.45f), 0.08f, 0.10f), new(s * 0.42f, 0, 0), new(0, 0, 90));
        }
    };

    /// <summary>
    /// A post at the drum with two lamps, seen from the middle of its axle like the <see cref="Stand"/>, and what is lit of it: the upper one while the drum gets
    /// too little to turn, the lower one while it gets enough. So one sees at the winch why a cage does not come. Null for none.
    /// </summary>
    public (Action<ModelBuilder> Post, Action<ModelBuilder> Short, Action<ModelBuilder> Fed)? Lamps { get; init; } = LampPost(Iron, Iron, 0.45f);

    /// <summary>Two lamps on a post for <see cref="Lamps"/>, red over green.</summary>
    public static (Action<ModelBuilder> Post, Action<ModelBuilder> Short, Action<ModelBuilder> Fed) LampPost(Color post, Color trim, float rough, float metal = 0)
    {
        var (red, green) = (new Color(1f, 0.13f, 0.06f), new Color(0.20f, 0.90f, 0.38f));
        Vector3 At(float y) => new(0.43f, y, -0.40f);
        return (b =>
        {
            var iron = b.Paint(post, 0.45f);
            Material edge = metal > 0 ? Stuff.Metal(trim, rough) : b.Paint(trim, rough);
            b.Rod(iron, At(-0.48f), At(0.50f), 0.024f, 10);
            b.Add(ModelKit.Box(iron, new(0.13f, 0.38f, 0.13f), 0.02f), At(0.69f));
            b.Add(ModelKit.Box(edge, new(0.18f, 0.03f, 0.18f), 0.01f), At(0.895f));
            // Round glasses to all four sides.
            foreach (var (y, tone) in new[] { (0.78f, red), (0.60f, green) })
            {
                var dark = b.Paint(tone.Darkened(0.82f), 0.2f);
                foreach (var lie in new Vector3[] { new(0, 0, 90), new(90, 0, 0) }) b.Add(ModelKit.Disc(dark, 0.055f, 0.16f, 0.01f, 20), At(y), lie);
            }
        }, Lit(0.78f, red), Lit(0.60f, green));

        Action<ModelBuilder> Lit(float y, Color tone) => b =>
        {
            var light = b.Paint(tone, 0.3f, 1.8f);
            foreach (var lie in new Vector3[] { new(0, 0, 90), new(90, 0, 0) }) b.Add(ModelKit.Disc(light, 0.060f, 0.175f, 0.012f, 20), At(y), lie);
        };
    }

    /// <summary>The brake while it is on: a shoe that lies on a wheel from below, 0.34 long along Z.</summary>
    public Action<ModelBuilder> Brake { get; init; } = b => b.Add(ModelKit.Box(b.Paint(Red, 0.5f, 0.6f), new(0.2f, 0.12f, 0.34f), 0.03f));

    /// <summary>A counterweight so many metres high. Its rope is tied 0.1 above it.</summary>
    public Action<ModelBuilder, float> Weight { get; init; } = (b, tall) =>
    {
        b.Add(ModelKit.Box(b.Paint(Iron.Darkened(0.2f), 0.6f), new(WeightWide, tall, WeightWide), 0.04f));
        b.Add(ModelKit.Ring(b.Paint(Iron, 0.4f), 0.07f, 0.03f), new(0, tall / 2 + 0.05f, 0), new(90, 0, 0));
    };

    /// <summary>Null for wheels that hang from a ceiling.</summary>
    public Action<ModelBuilder, HoistFrame>? Frame { get; init; } = PlainFrame;

    /// <summary>
    /// What stands on the deck of a hoist that a drum drives, seen from the origin of the mover: from the lower to the higher corner, with the deck at the height of the lower
    /// one and the ropes tied to the corners of the higher. The last is the way from post to post; to the sides across it people get on. Null for a bare deck on ropes.
    /// </summary>
    public Action<ModelBuilder, Vector3, Vector3, Vector3>? Cage { get; init; }

    private static void PlainFrame(ModelBuilder b, HoistFrame f)
    {
        var wood = b.Paint(Beam, 0.85f);
        var along = ((f.To - f.From) with { Y = 0 }).Normalized();
        var across = along.Cross(Vector3.Up);
        var turned = new Basis(across, Vector3.Up, across.Cross(Vector3.Up));
        float tall = f.Wheels + 0.1f - f.From.Y;
        foreach (var post in new[] { f.From, f.To }) b.Place(ModelKit.Box(wood, new(0.16f, tall, 0.16f), 0.02f), new(turned, post + Vector3.Up * tall / 2));
        // Two beams with the wheels between them.
        var middle = ((f.From + f.To) / 2) with { Y = f.Wheels };
        foreach (float side in new[] { -0.17f, 0.17f }) b.Place(ModelKit.Box(wood, new(0.08f, 0.16f, (f.To - f.From).Length() + 0.16f), 0.02f), new(turned, middle + across * side));
        if (f.Head is not { } head) return;
        var axle = Vector3.Up.Cross(f.ToDrum);
        var facing = new Basis(axle, Vector3.Up, axle.Cross(Vector3.Up));
        foreach (float side in new[] { -0.13f, 0.13f })
        {
            // A timber on the beams that carries one end of the axle.
            b.Place(ModelKit.Box(wood, new(0.08f, 0.10f, 1.15f), 0.02f), new(facing, new Vector3(head.X, f.Wheels + 0.13f, head.Z) - f.ToDrum * 0.18f + axle * side));
            float high = head.Y + 0.08f - f.Wheels - 0.18f;
            b.Place(ModelKit.Box(wood, new(0.07f, high, 0.12f), 0.02f), new(facing, new Vector3(head.X, f.Wheels + 0.18f + high / 2, head.Z) + axle * side));
        }
    }
}
