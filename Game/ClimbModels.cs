using System;
using Godot;
using Sim;

/// <summary>What the things one climbs are made of, so that they fit a ship as well as a tomb: see <see cref="ClimbModels.Register"/>.</summary>
public enum ClimbStuff { Iron, Wood, Stone, Rope }

/// <summary>
/// Plain models for everything one climbs (<see cref="EntityDef.Climb"/>) that has no model of its own: a ladder on a wall, a free one, steep
/// stairs; for railings (<see cref="EntityDef.ReachOver"/>) and hatches in the floor (<see cref="EntityDef.Carries"/>). Of iron, unless a game says otherwise with
/// <see cref="Register"/>. One piece is a metre high and goes on in the next. Where the rungs are the figures know as well: <see cref="CharacterModel.Climbing"/>; so they are at the same place in every material.
/// </summary>
public static class ClimbModels
{
    /// <summary>From one rung to the next, so that they go on evenly from cell to cell.</summary>
    public const float Rung = 0.25f;
    /// <summary>From the middle of the cell to the rungs of a ladder.</summary>
    public const float Reach = 0.34f;
    private const float HalfWidth = 0.23f, Tread = 0.25f;

    /// <summary>Things of this type are of this material: <c>Register(models, defs["rope_ladder"], ClimbStuff.Rope)</c>. A tint of the entity goes before the usual colour.</summary>
    public static void Register(EntityModels models, EntityDef def, ClimbStuff stuff) => models.Register(def.Name, For(def, stuff));

    /// <summary>The model for a type that is climbed, reached over or lies in the floor as a hatch.</summary>
    public static EntityModel For(EntityDef def, ClimbStuff stuff = ClimbStuff.Iron) => def switch
    {
        { Climb.Slopes: true } => SteepStairs(stuff),
        { Climb: not null } => Ladder(stuff),
        { Carries: true } => Hatch(stuff),
        { ReachOver: true } => Railing(stuff),
        _ => throw new ArgumentException($"{def.Name} is nothing to climb, no railing and no hatch."),
    };

    /// <summary>The main colour and the one for what hands and feet wear bright.</summary>
    private static (Material Body, Material Worn) Paints(ModelBuilder b, ClimbStuff stuff, Color? tint)
    {
        var (body, worn, rough) = stuff switch
        {
            ClimbStuff.Wood => (new Color(0.40f, 0.27f, 0.17f), new Color(0.58f, 0.42f, 0.27f), 0.85f),
            ClimbStuff.Stone => (new Color(0.56f, 0.51f, 0.43f), new Color(0.68f, 0.63f, 0.54f), 0.95f),
            ClimbStuff.Rope => (new Color(0.66f, 0.54f, 0.35f), new Color(0.50f, 0.35f, 0.22f), 0.95f),
            _ => (new Color(0.30f, 0.32f, 0.35f), new Color(0.40f, 0.42f, 0.45f), 0.55f),
        };
        return (b.Paint(tint ?? body, rough), b.Paint(tint?.Lightened(0.15f) ?? worn, rough));
    }

    private static EntityModel Ladder(ClimbStuff stuff) => new(shape =>
    {
        var b = new ModelBuilder();
        // On a wall the origin is at its surface, else in the middle of the cell, with what is ahead at -Z.
        bool wall = shape.Def.FaceMounted;
        float z = wall ? 0.5f - ChunkMesher.WallHalf - Reach : -Reach, high = shape.Size.Y;
        var (body, worn) = Paints(b, stuff, shape.Tint);
        // Of stone there are no poles: steps that stand out of the wall, or out of a slab if there is none.
        if (stuff == ClimbStuff.Stone && !wall) b.Add(ModelKit.Box(body, new(0.72f, high, 0.12f), 0.015f), new(0, high / 2, z - 0.10f));
        else if (stuff == ClimbStuff.Wood)
            foreach (int side in new[] { -1, 1 }) b.Add(ModelKit.Box(body, new(0.055f, high, 0.085f), 0.008f), new(side * (HalfWidth + 0.02f), high / 2, z));
        else if (stuff != ClimbStuff.Stone)
            foreach (int side in new[] { -1, 1 }) b.Rod(body, new(side * HalfWidth, 0, z), new(side * HalfWidth, high, z), stuff == ClimbStuff.Rope ? 0.018f : 0.026f);
        for (float y = Rung / 2; y < high; y += Rung)
        {
            if (stuff == ClimbStuff.Stone)
            {
                float back = wall ? 0 : z - 0.05f;
                b.Add(ModelKit.Box(worn, new(0.46f, 0.085f, z + 0.045f - back), 0.018f), new(0, y - 0.03f, (z + 0.045f + back) / 2));
                continue;
            }
            float reach = stuff == ClimbStuff.Rope ? HalfWidth + 0.035f : HalfWidth;
            b.Rod(stuff == ClimbStuff.Iron ? body : worn, new(-reach, y, z), new(reach, y, z), stuff == ClimbStuff.Iron ? 0.016f : 0.021f, stuff == ClimbStuff.Iron ? 6 : 8);
            if (stuff == ClimbStuff.Rope) // a knot above and below holds each rung
                foreach (int side in new[] { -1, 1 }) b.Add(SoftMesh.Ball(body, 0.033f, 0.042f, 0.033f, 8), new(side * HalfWidth, y, z));
        }
        if (wall && stuff is ClimbStuff.Iron or ClimbStuff.Wood)
            foreach (int side in new[] { -1, 1 })
                if (stuff == ClimbStuff.Iron) b.Rod(body, new(side * HalfWidth, 0.5f, 0), new(side * HalfWidth, 0.5f, z), 0.018f, 6);
                else b.Add(ModelKit.Box(body, new(0.045f, 0.08f, z), 0.006f), new(side * (HalfWidth + 0.02f), 0.5f, z / 2));
        return Turned(b.Build("Ladder"), shape);
    }) { Variant = (e, _) => e.Rotation & 1 };

    private static EntityModel SteepStairs(ClimbStuff stuff) => new(shape =>
    {
        var b = new ModelBuilder();
        var (body, worn) = Paints(b, stuff, shape.Tint);
        for (int i = 0; i < 4; i++)
        {
            float top = (i + 1) * Tread, z = 0.5f - (i + 0.5f) * Tread;
            // Blocks of stone, each on the one before; else boards or plates with nothing behind them.
            if (stuff == ClimbStuff.Stone)
            {
                b.Add(ModelKit.Box(body, new(0.94f, top, Tread), 0.012f), new(0, top / 2, z));
                b.Add(ModelKit.Box(worn, new(0.98f, 0.055f, Tread + 0.025f), 0.014f), new(0, top - 0.0275f, z + 0.012f));
            }
            else if (stuff == ClimbStuff.Iron) b.Add(ModelKit.Box(worn, new(0.74f, 0.035f, Tread + 0.03f), 0.01f), new(0, top - 0.018f, z));
            else b.Add(ModelKit.Box(worn, new(0.76f, 0.05f, Tread + 0.02f), 0.012f), new(0, top - 0.025f, z));
        }
        if (stuff == ClimbStuff.Stone) return Turned(b.Build("SteepStairs"), shape);
        foreach (int side in new[] { -1, 1 })
        {
            float x = side * 0.40f;
            if (stuff == ClimbStuff.Wood)
            {
                b.Place(ModelKit.Box(body, new(0.06f, 0.20f, Mathf.Sqrt2), 0.008f), new(new Basis(Vector3.Right, Mathf.Pi / 4), new(x, 0.46f, 0)));
                b.Place(ModelKit.Box(worn, new(0.06f, 0.05f, Mathf.Sqrt2 + 0.02f), 0.012f), new(new Basis(Vector3.Right, Mathf.Pi / 4), new(x, 1.45f, 0)));
                b.Add(ModelKit.Box(body, new(0.055f, 0.95f, 0.055f), 0.008f), new(x, 0.97f, 0));
                continue;
            }
            bool rope = stuff == ClimbStuff.Rope;
            b.Rod(body, new(x, 0.02f, 0.5f), new(x, 1.02f, -0.5f), rope ? 0.026f : 0.045f);
            b.Rod(body, new(x, 0.95f, 0.5f), new(x, 1.95f, -0.5f), 0.022f);
            foreach (float z in rope ? new[] { 0.25f, -0.25f } : new[] { 0f })
            {
                b.Rod(body, new(x, 0.52f - z, z), new(x, 1.45f - z, z), rope ? 0.012f : 0.018f, 6);
                if (rope) foreach (float y in new[] { 0.52f, 1.45f }) b.Add(SoftMesh.Ball(body, 0.036f, 0.036f, 0.036f, 8), new(x, y - z, z));
            }
        }
        return Turned(b.Build("SteepStairs"), shape);
    }) { Variant = (e, _) => e.Rotation & 1 };

    /// <summary>
    /// Iron: a post at each end, a bar at 1 m, one half way up and a toe board. Wood: the same of square timber. Stone: a balustrade. Rope: wooden posts and two ropes that sag.
    /// If it can be opened it is a gate and swings.
    /// </summary>
    private static EntityModel Railing(ClimbStuff stuff) => new(shape =>
    {
        var b = new ModelBuilder();
        var (paint, worn) = Paints(b, stuff, shape.Tint);
        float half = shape.Size.X / 2, top = Mathf.Min(1, shape.Height), wide = shape.Size.X;
        if (stuff == ClimbStuff.Stone)
        {
            b.Add(ModelKit.Box(paint, new(wide, 0.14f, 0.20f), 0.015f), new(0, 0.07f, 0));
            float head = top - 0.12f;
            if (head > 0.2f)
            {
                for (float x = -half + 0.125f; x < half; x += 0.25f)
                    b.Add(ModelKit.Turned(paint, 14, 40, (0.055f, 0.14f), (0.055f, 0.19f), (0.032f, 0.24f), (0.072f, 0.14f + (head - 0.14f) * 0.45f), (0.030f, head - 0.09f), (0.055f, head - 0.05f), (0.055f, head)), new(x, 0, 0));
                b.Add(ModelKit.Box(worn, new(wide, 0.12f, 0.24f), 0.02f), new(0, head + 0.06f, 0));
            }
        }
        else
        {
            bool iron = stuff == ClimbStuff.Iron;
            for (float x = -half; x <= half + 0.01f; x += 1)
                if (iron) b.Rod(paint, new(x, 0, 0), new(x, top, 0), 0.022f);
                else b.Add(ModelKit.Box(stuff == ClimbStuff.Rope ? worn : paint, new(0.075f, top + 0.03f, 0.075f), 0.012f), new(Mathf.Clamp(x, -half + 0.037f, half - 0.037f), (top + 0.03f) / 2, 0));
            foreach (float y in new[] { 0.5f, 0.98f })
            {
                if (y >= top) continue;
                if (iron) b.Rod(paint, new(-half, y, 0), new(half, y, 0), 0.020f);
                else if (stuff == ClimbStuff.Wood) b.Add(ModelKit.Box(y > 0.9f ? worn : paint, new(wide, y > 0.9f ? 0.05f : 0.10f, y > 0.9f ? 0.11f : 0.035f), 0.008f), new(0, y - 0.01f, 0));
                else
                    for (float x = -half; x < half - 0.01f; x += 1)
                    {
                        float at = y - 0.05f;
                        PropKit.Curve(b, paint, 0.019f, new(x, at, 0), new(x + 0.25f, at - 0.055f, 0), new(x + 0.5f, at - 0.075f, 0), new(x + 0.75f, at - 0.055f, 0), new(x + 1, at, 0));
                    }
            }
            if (stuff != ClimbStuff.Rope) b.Add(ModelKit.Box(paint, new(wide, 0.10f, iron ? 0.012f : 0.03f), 0.004f), new(0, 0.05f, 0));
        }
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

    /// <summary>A lid in the floor with a ring to lift it by, that falls open beyond the upright. Of rope there is none: that is a net, which carries nobody, so it is of wood.</summary>
    private static EntityModel Hatch(ClimbStuff stuff) => new(shape =>
    {
        var b = new ModelBuilder();
        var of = stuff == ClimbStuff.Rope ? ClimbStuff.Wood : stuff;
        var (body, worn) = Paints(b, of, shape.Tint);
        var ring = of == ClimbStuff.Iron ? worn : Paints(b, ClimbStuff.Iron, null).Body;
        float wide = shape.Size.X - 0.03f, half = shape.Size.X / 2;
        const float thick = 0.07f;
        if (of == ClimbStuff.Wood)
        {
            int boards = Mathf.RoundToInt(wide / 0.19f);
            for (int i = 0; i < boards; i++) b.Add(ModelKit.Box(worn, new(wide / boards - 0.008f, thick, wide), 0.008f), new(half - wide / 2 + wide * (i + 0.5f) / boards, 0.035f, 0));
            foreach (int s in new[] { -1, 1 }) b.Add(ModelKit.Box(ring, new(wide * 0.86f, 0.012f, 0.06f), 0.004f), new(half - wide * 0.05f, thick + 0.004f, s * wide * 0.32f));
        }
        else
        {
            b.Add(ModelKit.Box(body, new(wide, thick, wide), 0.012f), new(half, 0.035f, 0));
            b.Add(ModelKit.Box(worn, new(wide - 0.16f, 0.02f, wide - 0.16f), 0.006f), new(half, thick, 0));
        }
        b.Add(ModelKit.Turned(ring, 20, 40, (0.045f, 0), (0.062f, 0), (0.062f, 0.014f), (0.045f, 0.014f), (0.045f, 0)), new(half + wide * 0.36f, thick + 0.012f, 0));
        var lid = PropKit.Root("Lid", b.Build("Board"));
        lid.Position = new(-half, 0, 0);
        return PropKit.Root("Hatch", lid);
    })
    {
        Motions = new Motion[] { new("Lid", e => e.IsOpen ? 1 : 0, 0.8f, (lid, t, _) => lid.Rotation = new(0, 0, 2.0f * t)) },
    };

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
