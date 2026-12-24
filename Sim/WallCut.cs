namespace Sim;

/// <summary>
/// Describes which thin walls are lowered so they do not hide what is behind them:
/// inside the box, walls at level <see cref="Y"/> are drawn knee-high and walls
/// above it not at all. Walls elsewhere are untouched.
/// </summary>
public readonly record struct WallCut(int Y, int MinX, int MinZ, int MaxX, int MaxZ)
{
    public static readonly WallCut None = new(int.MaxValue, 0, 0, -1, -1);

    private bool InBox(Int3 p) => p.X >= MinX && p.X <= MaxX && p.Z >= MinZ && p.Z <= MaxZ;

    /// <summary>The wall on this cell is drawn knee-high.</summary>
    public bool IsLow(Int3 p) => p.Y == Y && InBox(p);
    /// <summary>The wall on this cell is not drawn at all.</summary>
    public bool IsHidden(Int3 p) => p.Y > Y && InBox(p);
    /// <summary>The wall on this cell is lowered or hidden, and should not stop a mouse click.</summary>
    public bool Affects(Int3 p) => p.Y >= Y && InBox(p);

    /// <summary>
    /// The cut for someone standing in <paramref name="cell"/>: if there is a ceiling
    /// overhead, the walls of everything under the same roof at that level; otherwise none.
    /// </summary>
    public static WallCut Around(World world, Int3 cell, int maxCells = 4000)
    {
        if (!HasCeiling(world, cell)) return None;

        int minX = cell.X, maxX = cell.X, minZ = cell.Z, maxZ = cell.Z;
        var seen = new HashSet<Int3> { cell };
        var queue = new Queue<Int3>();
        queue.Enqueue(cell);
        while (queue.Count > 0 && seen.Count < maxCells)
        {
            var c = queue.Dequeue();
            minX = Math.Min(minX, c.X); maxX = Math.Max(maxX, c.X);
            minZ = Math.Min(minZ, c.Z); maxZ = Math.Max(maxZ, c.Z);
            Visit(new Int3(c.X + 1, c.Y, c.Z));
            Visit(new Int3(c.X - 1, c.Y, c.Z));
            Visit(new Int3(c.X, c.Y, c.Z + 1));
            Visit(new Int3(c.X, c.Y, c.Z - 1));
        }
        // Walls sit on the low faces of cells, so the far walls belong to the next cells out.
        return new WallCut(cell.Y, minX, minZ, maxX + 1, maxZ + 1);

        void Visit(Int3 n)
        {
            if (!world.IsFullSolid(n) && HasCeiling(world, n) && seen.Add(n)) queue.Enqueue(n);
        }
    }

    /// <summary>The level of the first ceiling above a cell, or null if it is under open sky.</summary>
    public static int? CeilingAbove(World world, Int3 cell, int reach = 8)
    {
        for (int y = cell.Y + 1; y <= cell.Y + reach; y++)
        {
            var above = new Int3(cell.X, y, cell.Z);
            if (world.GetFace(above, Axis.Y) != MaterialTable.Air || world.GetSolid(above) != MaterialTable.Air) return y;
        }
        return null;
    }

    private static bool HasCeiling(World world, Int3 cell) => CeilingAbove(world, cell) != null;
}
