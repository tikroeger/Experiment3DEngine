using System;
using Godot;
using Sim;

/// <summary>
/// Plain models for everything one climbs (<see cref="EntityDef.Climb"/>) that has no model of its own: a ladder on a wall, a free one, steep
/// stairs; and railings (<see cref="EntityDef.ReachOver"/>). One piece is a metre high and goes on in the next. Where the rungs are the figures know as well: <see cref="CharacterModel.Climbing"/>.
/// </summary>
public static class ClimbModels
{
    /// <summary>From one rung to the next, so that they go on evenly from cell to cell.</summary>
    public const float Rung = 0.25f;
    /// <summary>From the middle of the cell to the rungs of a ladder.</summary>
    public const float Reach = 0.34f;
    private const float HalfWidth = 0.23f, Tread = 0.25f;

    public static readonly EntityModel Ladder = new(shape =>
    {
        var b = new ModelBuilder();
        // On a wall the origin is at its surface, else in the middle of the cell, with what is ahead at -Z.
        float z = shape.Def.FaceMounted ? 0.5f - ChunkMesher.WallHalf - Reach : -Reach;
        var iron = b.Paint(shape.Tint ?? new Color(0.30f, 0.32f, 0.35f), 0.55f);
        foreach (int side in new[] { -1, 1 }) b.Rod(iron, new(side * HalfWidth, 0, z), new(side * HalfWidth, shape.Size.Y, z), 0.026f);
        for (float y = Rung / 2; y < shape.Size.Y; y += Rung) b.Rod(iron, new(-HalfWidth, y, z), new(HalfWidth, y, z), 0.016f, 6);
        if (shape.Def.FaceMounted)
            foreach (int side in new[] { -1, 1 }) b.Rod(iron, new(side * HalfWidth, 0.5f, 0), new(side * HalfWidth, 0.5f, z), 0.018f, 6);
        return Turned(b.Build("Ladder"), shape);
    }) { Variant = (e, _) => e.Rotation & 1 };

    public static readonly EntityModel SteepStairs = new(shape =>
    {
        var b = new ModelBuilder();
        var iron = b.Paint(shape.Tint ?? new Color(0.30f, 0.32f, 0.35f), 0.55f);
        var plate = b.Paint((shape.Tint ?? new Color(0.30f, 0.32f, 0.35f)).Lightened(0.15f), 0.7f);
        for (int i = 0; i < 4; i++) b.Add(ModelKit.Box(plate, new(0.74f, 0.035f, Tread + 0.03f), 0.01f), new(0, (i + 1) * Tread - 0.018f, 0.5f - (i + 0.5f) * Tread));
        foreach (int side in new[] { -1, 1 })
        {
            float x = side * 0.40f;
            b.Rod(iron, new(x, 0.02f, 0.5f), new(x, 1.02f, -0.5f), 0.045f);
            b.Rod(iron, new(x, 0.95f, 0.5f), new(x, 1.95f, -0.5f), 0.022f);
            b.Rod(iron, new(x, 0.52f, 0), new(x, 1.45f, 0), 0.018f, 6);
        }
        return Turned(b.Build("SteepStairs"), shape);
    }) { Variant = (e, _) => e.Rotation & 1 };

    /// <summary>A post at each end, a bar at 1 m, one half way up and a toe board. If it can be opened it is a gate and swings.</summary>
    public static readonly EntityModel Railing = new(shape =>
    {
        var b = new ModelBuilder();
        var iron = b.Paint(shape.Tint ?? new Color(0.30f, 0.32f, 0.35f), 0.55f);
        float half = shape.Size.X / 2, top = Mathf.Min(1, shape.Height);
        for (float x = -half; x <= half + 0.01f; x += 1) b.Rod(iron, new(x, 0, 0), new(x, top, 0), 0.022f);
        foreach (float y in new[] { 0.5f, 0.98f }) if (y < top) b.Rod(iron, new(-half, y, 0), new(half, y, 0), 0.020f);
        b.Add(ModelKit.Box(iron, new(shape.Size.X, 0.10f, 0.012f), 0.004f), new(0, 0.05f, 0));
        var body = b.Build("Rail");
        body.Position = new(half, 0, 0); // hangs on its end
        var hinge = new Node3D { Name = "Hinge", Position = new(-half, 0, 0) };
        hinge.AddChild(body);
        return PropKit.Root("Railing", hinge);
    })
    {
        CanBeCut = true,
        Motions = new Motion[] { new("Hinge", e => e.IsOpen ? 1 : 0, 0.5f, (hinge, t, _) => hinge.Rotation = new(0, -1.5f * t, 0)) },
    };

    public static EntityModel For(EntityDef def) => def.Climb is { Slopes: true } ? SteepStairs : Ladder;

    /// <summary>Models look towards -Z at rotation 0 and +Z at 1, as those of the plant do.</summary>
    private static Node3D Turned(Node3D body, EntityShape shape)
    {
        if (!shape.Def.FaceMounted && shape.Variant is 1) body.Rotation = new Vector3(0, Mathf.Pi, 0);
        return body;
    }

    /// <summary>Height of the slope of steep stairs under somebody whose feet are at about y, or null if they are not on any.</summary>
    public static float? Surface(World world, double x, double y, double z)
    {
        int cx = (int)Math.Floor(x), cz = (int)Math.Floor(z), cy = (int)Math.Floor(y + 0.01);
        for (int i = 0; i > -2; i--)
            foreach (var e in world.Entities.At(new Int3(cx, cy + i, cz)))
            {
                if (e.Def.Climb is not { Slopes: true }) continue;
                double along = (e.Rotation & 3) switch { 0 => 1 - (z - cz), 1 => x - cx, 2 => z - cz, _ => 1 - (x - cx) };
                double height = cy + i + along;
                if (Math.Abs(height - y) < 0.7) return (float)height;
            }
        return null;
    }
}
