namespace Sim;

/// <param name="Cell">The first non-empty cell the ray entered.</param>
/// <param name="Normal">The face it entered through (zero if the ray started inside the cell).</param>
public readonly record struct RayHit(Int3 Cell, Int3 Normal);

public static class GridRaycast
{
    /// <summary>
    /// Walks the grid along a ray and returns the first cell holding a solid or any fill.
    /// Cells at or above <paramref name="cutY"/> are treated as empty (floor cutaway).
    /// </summary>
    public static RayHit? Cast(
        World world,
        double ox, double oy, double oz,
        double dx, double dy, double dz,
        double maxDist,
        int cutY = int.MaxValue)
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
        while (true)
        {
            var cell = new Int3(x, y, z);
            if (y < cutY && !world.IsEmpty(cell)) return new RayHit(cell, normal);

            if (tMaxX <= tMaxY && tMaxX <= tMaxZ)
            {
                if (tMaxX > maxDist) return null;
                x += stepX; tMaxX += tDeltaX; normal = new Int3(-stepX, 0, 0);
            }
            else if (tMaxY <= tMaxZ)
            {
                if (tMaxY > maxDist) return null;
                y += stepY; tMaxY += tDeltaY; normal = new Int3(0, -stepY, 0);
            }
            else
            {
                if (tMaxZ > maxDist) return null;
                z += stepZ; tMaxZ += tDeltaZ; normal = new Int3(0, 0, -stepZ);
            }
        }
    }
}
