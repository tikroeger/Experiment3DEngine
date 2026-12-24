namespace Sim;

/// <summary>A continuous position in the world, in metres. Cell (x, y, z) spans x..x+1 etc.</summary>
public readonly record struct Vec3d(double X, double Y, double Z)
{
    /// <summary>The cell containing this point.</summary>
    public Int3 Cell => new((int)Math.Floor(X), (int)Math.Floor(Y), (int)Math.Floor(Z));

    public static Vec3d CentreOf(Int3 c) => new(c.X + 0.5, c.Y + 0.5, c.Z + 0.5);

    public double DistanceTo(Vec3d o)
    {
        double dx = o.X - X, dy = o.Y - Y, dz = o.Z - Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }
}

/// <summary>Which cells <see cref="Perception.VisibleCells(World, Vec3d, double, double, double, VisibleCellFilter)"/> reports.</summary>
public enum VisibleCellFilter
{
    /// <summary>Every cell that can be seen into: anything but full solids and cells packed full of snow or sand.</summary>
    Open,
    /// <summary>Only cells a character could stand in, seen if the feet cell or the head cell above it is seen.</summary>
    Standable,
}

/// <summary>
/// Sight, computed from the cells on demand so it always matches the world.
/// Everything here is a pure function of the world and its arguments.
///
/// What blocks sight: full solids, the lower half of a slab cell, snow and sand up
/// to their surface, and thin walls and floors. Missing faces (doorways, windows,
/// stairwells) and liquids let it through. See <see cref="Occlusion.Clear"/> for the
/// corner and symmetry guarantees.
/// </summary>
public static class Perception
{
    /// <summary>Height of a standing character's eyes above its feet, in metres.</summary>
    public const double EyeHeight = 1.6;

    /// <summary>Share of full noticeability that remains in complete darkness.</summary>
    public const double DarkNoticeability = 0.1;

    /// <summary>Eye position of a character standing in the middle of a cell.</summary>
    public static Vec3d EyePosition(World world, Int3 feetCell) =>
        new(feetCell.X + 0.5, Nav.FeetHeight(world, feetCell) + EyeHeight, feetCell.Z + 0.5);

    /// <summary>Eye position of an agent, wherever it is between cells.</summary>
    public static Vec3d EyePosition(Agent agent) => new(agent.X, agent.Y + EyeHeight, agent.Z);

    /// <summary>
    /// True if nothing stands between the two points. Symmetric: swapping the points
    /// never changes the answer.
    /// </summary>
    public static bool HasLineOfSight(World world, Vec3d from, Vec3d to)
    {
        var r = new CellReader(world);
        return Occlusion.Clear(ref r, from.X, from.Y, from.Z, to.X, to.Y, to.Z);
    }

    /// <summary>
    /// True if the cell can be seen from the eye: the line to the cell's centre is
    /// clear, not counting what the cell itself holds (so a cell half full of snow
    /// is seen when its snow is).
    /// </summary>
    public static bool CanSeeCell(World world, Vec3d eye, Int3 cell)
    {
        var r = new CellReader(world);
        return Occlusion.Clear(ref r, eye.X, eye.Y, eye.Z, cell.X + 0.5, cell.Y + 0.5, cell.Z + 0.5, skipB: true);
    }

    /// <summary>
    /// The field-of-view test without occlusion. The view is a horizontal wedge:
    /// the target must be within <paramref name="range"/> metres of the eye and its
    /// compass direction within half of <paramref name="fovRadians"/> of
    /// <paramref name="facing"/> (radians around Y, 0 faces +Z, as <see cref="Agent.Facing"/>).
    /// Looking up or down is not limited, so stairs and balconies need no special case;
    /// a target directly above or below is inside the wedge.
    /// </summary>
    public static bool InViewCone(Vec3d eye, double facing, double fovRadians, double range, Vec3d target)
    {
        double dx = target.X - eye.X, dy = target.Y - eye.Y, dz = target.Z - eye.Z;
        if (dx * dx + dy * dy + dz * dz > range * range) return false;
        return InWedge(dx, dz, Math.Sin(facing), Math.Cos(facing), fovRadians);
    }

    private static bool InWedge(double dx, double dz, double sinF, double cosF, double fov)
    {
        if (fov >= 2 * Math.PI) return true;
        double h2 = dx * dx + dz * dz;
        if (h2 < 1e-12) return true;
        double along = dx * sinF + dz * cosF;
        return along >= Math.Cos(fov / 2) * Math.Sqrt(h2) - 1e-9;
    }

    /// <summary>
    /// The cheap single-target test: inside the view wedge and range, then line of sight.
    /// </summary>
    public static bool CanSee(World world, Vec3d observerEye, double facing, double fovRadians, double range, Vec3d targetPoint) =>
        InViewCone(observerEye, facing, fovRadians, range, targetPoint) && HasLineOfSight(world, observerEye, targetPoint);

    /// <summary>
    /// All cells the observer can see, in a fixed order (by Y, then Z, then X).
    /// A cell is tested at its centre, with the same wedge, range and occlusion rules as
    /// <see cref="CanSee"/>, so a vision cone drawn from this list agrees with detection.
    /// Cells in parts of the world that hold nothing at all (no chunk) are left out.
    /// </summary>
    public static List<Int3> VisibleCells(
        World world, Vec3d eye, double facing, double fovRadians, double range,
        VisibleCellFilter filter = VisibleCellFilter.Open)
    {
        var result = new List<Int3>();
        VisibleCells(world, eye, facing, fovRadians, range, result, filter);
        return result;
    }

    /// <summary>As the other overload, but adds to a collection the caller owns (a reused list, or a set).</summary>
    public static void VisibleCells(
        World world, Vec3d eye, double facing, double fovRadians, double range,
        ICollection<Int3> result, VisibleCellFilter filter = VisibleCellFilter.Open)
    {
        if (range <= 0) return;
        var r = new CellReader(world);
        double sinF = Math.Sin(facing), cosF = Math.Cos(facing);
        double range2 = range * range;
        int reach = (int)Math.Ceiling(range);
        var e = eye.Cell;

        for (int y = e.Y - reach; y <= e.Y + reach; y++)
        {
            double cy = y + 0.5, dy = cy - eye.Y;
            for (int z = e.Z - reach; z <= e.Z + reach; z++)
            {
                double cz = z + 0.5, dz = cz - eye.Z;
                double dyz2 = dy * dy + dz * dz;
                if (dyz2 > range2) continue;
                for (int x = e.X - reach; x <= e.X + reach; x++)
                {
                    double cx = x + 0.5, dx = cx - eye.X;
                    if (dx * dx + dyz2 > range2) continue;
                    if (!InWedge(dx, dz, sinF, cosF, fovRadians)) continue;
                    if (!r.ChunkExists(x, y, z)) continue;
                    if (r.OpaqueHeight(x, y, z) >= 1) continue;

                    bool seen;
                    if (filter == VisibleCellFilter.Standable)
                    {
                        seen = Nav.IsStandable(world, new Int3(x, y, z))
                            && (Occlusion.Clear(ref r, eye.X, eye.Y, eye.Z, cx, cy, cz, skipB: true)
                                || Occlusion.Clear(ref r, eye.X, eye.Y, eye.Z, cx, cy + 1, cz, skipB: true));
                    }
                    else
                    {
                        seen = Occlusion.Clear(ref r, eye.X, eye.Y, eye.Z, cx, cy, cz, skipB: true);
                    }
                    if (seen) result.Add(new Int3(x, y, z));
                }
            }
        }
    }

    /// <summary>
    /// How noticeable something is to an observer who has a clear view of it, from
    /// 0 (cannot be noticed) to 1 (unmissable):
    ///
    ///   noticeability = (1 − (distance / range)²) × (0.1 + 0.9 × light / 255)
    ///
    /// So it is 1 right in front of the observer in full light, falls slowly at first
    /// and reaches 0 at the edge of the range, and darkness scales it down to a tenth.
    /// A stealth game adds this to a suspicion meter each tick, or compares it with a threshold.
    /// </summary>
    public static double Noticeability(double distance, double range, byte light) =>
        Noticeability(distance, range, light, DarkNoticeability);

    /// <summary>
    /// As <see cref="Noticeability(double, double, byte)"/>, for an observer with eyes of its
    /// own for the dark: <paramref name="darkNoticeability"/> (0 to 1) is the share that
    /// remains in complete darkness — 0 for one who sees nothing without light, 1 for one to
    /// whom light makes no difference.
    /// </summary>
    public static double Noticeability(double distance, double range, byte light, double darkNoticeability)
    {
        if (range <= 0 || distance >= range) return 0;
        double d = Math.Max(distance, 0) / range;
        double dark = darkNoticeability >= 1 ? 1 : darkNoticeability > 0 ? darkNoticeability : 0;
        return (1 - d * d) * (dark + (1 - dark) * light / 255.0);
    }

    /// <summary>
    /// <see cref="Noticeability(double, double, byte)"/> for a target point, using the light
    /// in the target's cell; 0 if the observer cannot see the point at all.
    /// </summary>
    public static double Noticeability(
        World world, LightMap light, Vec3d observerEye, double facing, double fovRadians, double range, Vec3d targetPoint)
    {
        if (!CanSee(world, observerEye, facing, fovRadians, range, targetPoint)) return 0;
        return Noticeability(observerEye.DistanceTo(targetPoint), range, light.LightAt(targetPoint.Cell));
    }
}
