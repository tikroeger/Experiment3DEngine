namespace Sim;

/// <summary>
/// Describes which thin walls are lowered so they do not hide what is behind them:
/// inside the box, walls at level <see cref="Y"/> are drawn knee-high and walls
/// above it not at all. Walls elsewhere are untouched.
/// This is only the walls, and only a box: <see cref="Cutaway"/> describes everything a
/// viewer hides, for the exact outline of a building.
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
    public static WallCut Around(World world, Int3 cell, int maxCells = 4000) =>
        Cutaway.Around(world, cell, lowWalls: true, maxCells).Walls;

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
}

/// <summary>
/// What a viewer leaves out so that one can look into a building: everything at or above level
/// <see cref="Y"/>, and thin walls from level <see cref="WallY"/> up, where they stand knee-high.
/// With an <see cref="Area"/> this applies only to the columns of one building, otherwise to the
/// whole world. Meshes and mouse picking take the same description, so that what is drawn is
/// what is clicked. It is about the camera only: what characters see does not depend on it.
/// Start from <see cref="None"/>, not from the default value, which hides everything.
/// </summary>
public readonly record struct Cutaway(int Y, int WallY = int.MaxValue, Footprint? Area = null)
{
    /// <summary>Everything is shown.</summary>
    public static readonly Cutaway None = new(int.MaxValue);

    /// <summary>
    /// The cut for someone standing in <paramref name="cell"/>: under a ceiling, everything above
    /// their storey is hidden, but only for the building they are in, meaning all that is under
    /// the same roof at their level. Under open sky nothing is hidden. The storey is that of the
    /// rooms around them, so on a staircase the cut changes once, on arriving upstairs.
    /// </summary>
    public static Cutaway Around(World world, Int3 cell, bool lowWalls = true, int maxCells = 4000)
    {
        if (WallCut.CeilingAbove(world, cell) is not { } ceiling) return None;
        var (plan, floor, usual) = Footprint.UnderOneRoof(world, cell, ceiling, maxCells);
        if (usual < ceiling)
        {
            // Under a stairwell or in a high hall: the storey ends lower than what is right overhead.
            ceiling = usual;
            (plan, floor, _) = Footprint.UnderOneRoof(world, cell, ceiling, maxCells);
        }
        return new Cutaway(ceiling, lowWalls ? Math.Min(floor, cell.Y) : int.MaxValue, plan);
    }

    /// <summary>
    /// The cut given as a level and lowered walls: limited to the box of <paramref name="wallCut"/>
    /// if there is one, for the whole world if not.
    /// </summary>
    public static Cutaway From(int cutY, WallCut? wallCut)
    {
        // The box includes the next cells out, which own the far walls of the building.
        if (wallCut is not { } w || w.MaxX <= w.MinX || w.MaxZ <= w.MinZ) return new Cutaway(cutY);
        return new Cutaway(cutY, w.Y, Footprint.Box(w.MinX, w.MinZ, w.MaxX - 1, w.MaxZ - 1));
    }

    /// <summary>The box around the lowered walls, for callers that keep level and walls apart (see <see cref="From"/>).</summary>
    public WallCut Walls => Area is { } a ? new WallCut(WallY, a.MinX, a.MinZ, a.MaxX + 1, a.MaxZ + 1) : WallCut.None;

    /// <summary>Is everything in this cell hidden: its block, its fill and the thin floor under it?</summary>
    public bool IsHidden(Int3 p) => p.Y >= Y && Covers(p.X, p.Z);

    /// <summary>Is the thin wall on this cell's low face along X or Z not drawn at all?</summary>
    public bool IsWallHidden(Int3 p, Axis axis) => (p.Y >= Y || p.Y > WallY) && BelongsToWall(p, axis);

    /// <summary>Is the thin wall on this cell's low face along X or Z drawn knee-high?</summary>
    public bool IsWallLow(Int3 p, Axis axis) => p.Y == WallY && p.Y < Y && BelongsToWall(p, axis);

    /// <summary>Is that wall lowered or hidden, so that it should not stop a mouse click?</summary>
    public bool IsWallOpen(Int3 p, Axis axis) => (p.Y >= Y || p.Y >= WallY) && BelongsToWall(p, axis);

    /// <summary>Is a column part of the area that is cut?</summary>
    public bool Covers(int x, int z) => Area == null || Area.Contains(x, z);

    /// <summary>A wall is cut with the columns on either side of it: outer walls belong to their building.</summary>
    internal bool BelongsToWall(Int3 p, Axis axis) =>
        Covers(p.X, p.Z) || (axis == Axis.X ? Covers(p.X - 1, p.Z) : Covers(p.X, p.Z - 1));

    /// <summary>The lowest hidden level of a column.</summary>
    internal int LevelAt(int x, int z) => Y != int.MaxValue && Covers(x, z) ? Y : int.MaxValue;

    /// <summary>The same cut for someone who only looks at these columns: nothing, if it is all elsewhere.</summary>
    internal Cutaway Within(int minX, int minZ, int maxX, int maxZ) =>
        Area is { } a && (a.MinX > maxX || a.MaxX < minX || a.MinZ > maxZ || a.MaxZ < minZ) ? None : this;
}

/// <summary>A set of columns, such as the ground plan of a building. Equal if it holds the same columns.</summary>
public sealed class Footprint : IEquatable<Footprint>
{
    private readonly bool[] _in;
    private readonly int _sizeX, _sizeZ;

    /// <param name="columns">Must not be empty.</param>
    public Footprint(IReadOnlyCollection<(int X, int Z)> columns)
    {
        MinX = columns.Min(c => c.X); MaxX = columns.Max(c => c.X);
        MinZ = columns.Min(c => c.Z); MaxZ = columns.Max(c => c.Z);
        _sizeX = MaxX - MinX + 1;
        _sizeZ = MaxZ - MinZ + 1;
        _in = new bool[_sizeX * _sizeZ];
        foreach (var (x, z) in columns) _in[x - MinX + (z - MinZ) * _sizeX] = true;
    }

    private Footprint(int minX, int minZ, int maxX, int maxZ)
    {
        MinX = minX; MaxX = maxX; MinZ = minZ; MaxZ = maxZ;
        _sizeX = maxX - minX + 1;
        _sizeZ = maxZ - minZ + 1;
        _in = new bool[_sizeX * _sizeZ];
        Array.Fill(_in, true);
    }

    /// <summary>All columns of a box; both ends are part of it.</summary>
    public static Footprint Box(int minX, int minZ, int maxX, int maxZ)
    {
        // Callers ask for the same box every frame, or for every ray: hand out the last one again.
        if (_lastBox is { } last && last.MinX == minX && last.MinZ == minZ && last.MaxX == maxX && last.MaxZ == maxZ) return last;
        return _lastBox = new Footprint(minX, minZ, maxX, maxZ);
    }

    [ThreadStatic] private static Footprint? _lastBox;

    public int MinX { get; }
    public int MinZ { get; }
    /// <summary>The last column that may be part of it.</summary>
    public int MaxX { get; }
    public int MaxZ { get; }

    public bool Contains(int x, int z)
    {
        x -= MinX;
        z -= MinZ;
        return (uint)x < (uint)_sizeX && (uint)z < (uint)_sizeZ && _in[x + z * _sizeX];
    }

    public bool Equals(Footprint? other) =>
        ReferenceEquals(this, other) || other != null && MinX == other.MinX && MinZ == other.MinZ
        && _sizeX == other._sizeX && _sizeZ == other._sizeZ && _in.AsSpan().SequenceEqual(other._in);

    public override bool Equals(object? obj) => Equals(obj as Footprint);
    public override int GetHashCode() => HashCode.Combine(MinX, MinZ, _sizeX, _sizeZ);

    /// <summary>
    /// The columns of everything under the same roof as <paramref name="cell"/>, at its level:
    /// open cells with something overhead that touch each other (thin walls do not part them),
    /// stairs and furniture between them, and the blocks its walls and chimneys are made of.
    /// Also the levels most of these cells have their floor and their ceiling at.
    /// </summary>
    /// <param name="ceiling">Blocks reaching up to this level are walls, lower ones furniture.</param>
    internal static (Footprint Plan, int Floor, int Ceiling) UnderOneRoof(World world, Int3 cell, int ceiling, int maxCells)
    {
        var inside = new HashSet<(int X, int Z)> { (cell.X, cell.Z) };
        var pillars = new HashSet<(int X, int Z)>();
        var queue = new Queue<(int X, int Z)>(inside);
        var floors = new Dictionary<int, int>();
        var ceilings = new Dictionary<int, int>();
        while (queue.Count > 0 && inside.Count < maxCells)
        {
            var (x, z) = queue.Dequeue();
            Measure(new Int3(x, cell.Y, z));
            Visit(x, z, x + 1, z);
            Visit(x, z, x - 1, z);
            Visit(x, z, x, z + 1);
            Visit(x, z, x, z - 1);
        }

        // Corners of block walls touch the inside only diagonally.
        var corners = new List<(int, int)>();
        foreach (var (x, z) in inside)
        for (int dx = -1; dx <= 1; dx += 2)
        for (int dz = -1; dz <= 1; dz += 2)
            if (pillars.Contains((x + dx, z)) && pillars.Contains((x, z + dz)) && !inside.Contains((x + dx, z + dz)) && Rises(x + dx, z + dz))
                corners.Add((x + dx, z + dz));

        inside.UnionWith(pillars);
        inside.UnionWith(corners);
        var plan = new Footprint(inside);
        if (floors.Count == 0) return (plan, cell.Y, ceiling); // stuck inside a block
        return (plan,
            floors.OrderByDescending(f => f.Value).ThenByDescending(f => f.Key).First().Key,
            ceilings.OrderByDescending(c => c.Value).ThenBy(c => c.Key).First().Key);

        void Measure(Int3 p)
        {
            if (world.IsFullSolid(p) || WallCut.CeilingAbove(world, p) is not { } top) return;
            ceilings[top] = ceilings.GetValueOrDefault(top) + 1;
            int y = p.Y;
            while (y > p.Y - 8 && world.GetFace(p with { Y = y }, Axis.Y) == MaterialTable.Air && world.GetSolid(p with { Y = y - 1 }) == MaterialTable.Air) y--;
            floors[y] = floors.GetValueOrDefault(y) + 1;
        }

        void Visit(int fromX, int fromZ, int x, int z)
        {
            if (inside.Contains((x, z))) return;
            var n = new Int3(x, cell.Y, z);
            if (!world.IsFullSolid(n))
            {
                if (WallCut.CeilingAbove(world, n) != null) Enter(x, z);
                return;
            }
            // Behind a thin wall a block is not part of the building, but something built against it.
            if (world.WallBetween(new Int3(fromX, cell.Y, fromZ), n)) return;
            if (Rises(x, z)) pillars.Add((x, z));
            else if (WallCut.CeilingAbove(world, new Int3(x, OpenAbove(x, z), z)) != null) Enter(x, z);
        }

        void Enter(int x, int z)
        {
            inside.Add((x, z));
            queue.Enqueue((x, z));
        }

        // Is this column solid all the way to the ceiling?
        bool Rises(int x, int z) => OpenAbove(x, z) >= ceiling;

        int OpenAbove(int x, int z)
        {
            int y = cell.Y;
            while (y < ceiling && world.IsFullSolid(new Int3(x, y, z))) y++;
            return y;
        }
    }
}
