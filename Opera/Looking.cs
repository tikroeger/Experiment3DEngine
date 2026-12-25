using Sim;
using Sim.Ai;

namespace Opera;

/// <summary>Somebody who looks, there already or only thought of: where the eyes are, which way they face and how good they are.</summary>
public readonly record struct Eye(Vec3d At, double Facing, SenseConfig With)
{
    /// <summary>The eyes of somebody standing (or sitting) in the middle of a cell.</summary>
    public static Eye In(World world, Int3 cell, double facing, SenseConfig with) => new(Perception.EyePosition(world, cell), facing, with);
    public static Eye Of(Simulation sim, Agent agent) => new(Perception.EyePosition(agent), agent.Facing, sim.SensesOf(agent));
}

/// <summary>What comes of looking at a cell.</summary>
public enum Glance : byte
{
    /// <summary>Turned away, too far or something in between.</summary>
    None,
    /// <summary>It would be seen if there were light.</summary>
    TooDark,
    /// <summary>Seen, by itself.</summary>
    Seen,
    /// <summary>Seen in a mirror.</summary>
    InMirror,
}

/// <summary>A mirror on a wall: where the glass is and which side it shows.</summary>
public readonly record struct Glass(Axis Axis, int Plane, int Side, int From, int To, int Low, int High)
{
    public static Glass? Of(Entity e)
    {
        if (e.Def.Name != OperaDefs.Mirror || e.Placement != EntityPlacement.Face || e.Axis == Axis.Y) return null;
        bool x = e.Axis == Axis.X;
        int along = x ? e.Cell.Z : e.Cell.X;
        return new(e.Axis, x ? e.Cell.X : e.Cell.Z, e.Side == FaceSide.Negative ? -1 : 1, along, along + e.Def.Size.X, e.Cell.Y, e.Cell.Y + e.Def.Size.Y);
    }

    /// <summary>The glass of a mirror that would be hung on the side of a cell that quarter turns say: 0 north, 1 east, 2 south, 3 west.</summary>
    public static Glass On(Int3 cell, int rotation)
    {
        int wide = 3, high = 2;
        return (rotation & 3) switch
        {
            0 => new(Axis.Z, cell.Z, 1, cell.X, cell.X + wide, cell.Y, cell.Y + high),
            1 => new(Axis.X, cell.X + 1, -1, cell.Z, cell.Z + wide, cell.Y, cell.Y + high),
            2 => new(Axis.Z, cell.Z + 1, -1, cell.X, cell.X + wide, cell.Y, cell.Y + high),
            _ => new(Axis.X, cell.X, 1, cell.Z, cell.Z + wide, cell.Y, cell.Y + high),
        };
    }

    /// <summary>The faces that stand at right angles to the glass between the cells before it. A wall in one of them would run through the mirror.</summary>
    public IEnumerable<(Int3 Cell, Axis Axis)> Across()
    {
        int before = Side > 0 ? Plane : Plane - 1;
        for (int along = From + 1; along < To; along++)
            for (int y = Low; y < High; y++)
                yield return Axis == Axis.X ? (new Int3(before, y, along), Axis.Z) : (new Int3(along, y, before), Axis.X);
    }

    /// <summary>Where a look at a point through this glass meets it, a hair before it, or null.</summary>
    public Vec3d? Meets(Vec3d eye, Vec3d point)
    {
        bool x = Axis == Axis.X;
        double mine = (x ? eye.X : eye.Z) - Plane, its = (x ? point.X : point.Z) - Plane;
        if (mine * Side <= 0 || its * Side <= 0) return null;
        double t = mine / (mine + its), across = x ? eye.Z + (point.Z - eye.Z) * t : eye.X + (point.X - eye.X) * t, y = eye.Y + (point.Y - eye.Y) * t;
        if (across < From || across >= To || y < Low || y >= High) return null;
        double before = Plane + 0.01 * Side;
        return x ? new Vec3d(before, y, across) : new Vec3d(across, y, before);
    }
}

/// <summary>
/// The rule of sight for eyes that are only thought of: those of guests who have not come yet. It is the engine's
/// (<c>Simulation.NoticeabilityOf(viewer, cell)</c>) put together from the same parts; a test compares the two for everybody in a full house.
/// Mirrors are the game's own: the engine reflects only bodies that are seen in no other way.
/// </summary>
public static class Looking
{
    /// <summary>Whether a cell lies before the eyes, by itself, whatever the light. <paramref name="near"/>: so close that no light is needed.</summary>
    public static bool Reaches(World world, in Eye eye, Int3 cell, out bool near)
    {
        var with = eye.With;
        var point = Vec3d.CentreOf(cell);
        double dx = point.X - eye.At.X, dy = point.Y - eye.At.Y, dz = point.Z - eye.At.Z, d2 = dx * dx + dy * dy + dz * dz;
        near = d2 <= with.ProximityRange * with.ProximityRange;
        return d2 < with.ViewRange * with.ViewRange
            && Perception.InViewCone(eye.At, eye.Facing, near ? 2 * Math.PI : with.FovRadians, with.ViewRange, point)
            && Perception.CanSeeCell(world, eye.At, cell);
    }

    /// <summary>Whether a cell lies before the eyes in a mirror.</summary>
    public static bool Reflects(World world, in Eye eye, in Glass glass, Int3 cell)
    {
        var point = Vec3d.CentreOf(cell);
        if (glass.Meets(eye.At, point) is not { } at) return false;
        if (eye.At.DistanceTo(at) + at.DistanceTo(point) >= eye.With.ViewRange) return false;
        return Perception.InViewCone(eye.At, eye.Facing, eye.With.FovRadians, eye.With.ViewRange, at)
            && Perception.HasLineOfSight(world, eye.At, at) && Perception.CanSeeCell(world, at, cell);
    }

    public static Glance At(World world, IReadOnlyList<Glass> mirrors, in Eye eye, Int3 cell, int light)
    {
        bool dark = false;
        if (Reaches(world, eye, cell, out bool near))
        {
            if (near || light >= eye.With.MinLight) return Glance.Seen;
            dark = true;
        }
        for (int i = 0; i < mirrors.Count; i++)
        {
            if (!Reflects(world, eye, mirrors[i], cell)) continue;
            if (light >= eye.With.MinLight) return Glance.InMirror;
            dark = true;
        }
        return dark ? Glance.TooDark : Glance.None;
    }
}
