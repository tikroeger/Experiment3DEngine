namespace Sim;

/// <summary>Result of a ray walk through the grid.</summary>
/// <param name="Cell">
/// For a cell hit: the first non-empty cell the ray entered.
/// For a face hit: the open cell the ray was in when it ran into the thin wall or floor.
/// </param>
/// <param name="Normal">Direction pointing back out of the surface that was hit (zero if the ray started inside a cell).</param>
/// <param name="Distance">Distance along the ray to the hit.</param>
/// <param name="IsFace">True if a thin wall or floor was hit rather than a cell.</param>
/// <param name="FaceCell">The cell that owns the face (only for face hits).</param>
/// <param name="FaceAxis">Which face of <paramref name="FaceCell"/> (only for face hits).</param>
public readonly record struct RayHit(Int3 Cell, Int3 Normal, double Distance, bool IsFace, Int3 FaceCell, Axis FaceAxis)
{
    /// <summary>The open cell in front of the surface that was hit.</summary>
    public Int3 OpenCell => IsFace ? Cell : Cell + Normal;
}

public static class GridRaycast
{
    /// <summary>
    /// Walks the grid along a ray and returns the first thing in the way: a cell
    /// holding a solid or any fill, or a thin wall or floor between two cells.
    /// What is cut from <paramref name="cutY"/> up is treated as empty, and thin walls lowered
    /// or hidden by <paramref name="wallCut"/> are ignored. With a wall cut both apply only
    /// within its box, see <see cref="Cutaway.From"/>.
    /// </summary>
    public static RayHit? Cast(
        World world,
        double ox, double oy, double oz,
        double dx, double dy, double dz,
        double maxDist,
        int cutY = int.MaxValue,
        WallCut? wallCut = null)
    {
        return Cast(world, ox, oy, oz, dx, dy, dz, maxDist, Cutaway.From(cutY, wallCut));
    }

    /// <summary>
    /// The same for a viewer that hides part of the world: whatever <paramref name="cut"/> hides
    /// or lowers is not in the way, so that the ray hits what is drawn.
    /// </summary>
    public static RayHit? Cast(
        World world,
        double ox, double oy, double oz,
        double dx, double dy, double dz,
        double maxDist,
        in Cutaway cut)
    {
        double len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        if (len == 0) return null;
        dx /= len; dy /= len; dz /= len;

        int x = (int)Math.Floor(ox), y = (int)Math.Floor(oy), z = (int)Math.Floor(oz);
        int stepX = dx > 0 ? 1 : -1, stepY = dy > 0 ? 1 : -1, stepZ = dz > 0 ? 1 : -1;
        double tDeltaX = dx != 0 ? Math.Abs(1 / dx) : double.PositiveInfinity;
        double tDeltaY = dy != 0 ? Math.Abs(1 / dy) : double.PositiveInfinity;
        double tDeltaZ = dz != 0 ? Math.Abs(1 / dz) : double.PositiveInfinity;
        double tMaxX = dx > 0 ? (x + 1 - ox) / dx : dx < 0 ? (x - ox) / dx : double.PositiveInfinity;
        double tMaxY = dy > 0 ? (y + 1 - oy) / dy : dy < 0 ? (y - oy) / dy : double.PositiveInfinity;
        double tMaxZ = dz > 0 ? (z + 1 - oz) / dz : dz < 0 ? (z - oz) / dz : double.PositiveInfinity;

        var normal = Int3.Zero;
        double t = 0;
        while (true)
        {
            var cell = new Int3(x, y, z);
            if (!cut.IsHidden(cell) && !world.IsEmpty(cell)) return new RayHit(cell, normal, t, false, default, default);

            Axis axis;
            if (tMaxX <= tMaxY && tMaxX <= tMaxZ)
            {
                t = tMaxX; x += stepX; tMaxX += tDeltaX; normal = new Int3(-stepX, 0, 0); axis = Axis.X;
            }
            else if (tMaxY <= tMaxZ)
            {
                t = tMaxY; y += stepY; tMaxY += tDeltaY; normal = new Int3(0, -stepY, 0); axis = Axis.Y;
            }
            else
            {
                t = tMaxZ; z += stepZ; tMaxZ += tDeltaZ; normal = new Int3(0, 0, -stepZ); axis = Axis.Z;
            }
            if (t > maxDist) return null;

            // The face just crossed belongs to whichever of the two cells has the higher coordinate.
            var next = new Int3(x, y, z);
            int step = axis == Axis.X ? stepX : axis == Axis.Y ? stepY : stepZ;
            var owner = step > 0 ? next : cell;
            if (!(axis == Axis.Y ? cut.IsHidden(owner) : cut.IsWallOpen(owner, axis)) && world.GetFace(owner, axis) != MaterialTable.Air)
                return new RayHit(cell, normal, t, true, owner, axis);
        }
    }
}
