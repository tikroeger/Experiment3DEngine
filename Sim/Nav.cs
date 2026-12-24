namespace Sim;

/// <summary>
/// Walkability and pathfinding, derived directly from the cells so that it is
/// always in step with the world. A character is one cell wide and two tall
/// and is identified by the cell its feet are in.
/// </summary>
public static partial class Nav
{
    /// <summary>Largest height difference that can be walked without a ladder.</summary>
    public const float MaxStep = 0.5f;

    private const float Sqrt2 = 1.41421356f;

    private static readonly (int Dx, int Dz)[] Orthogonal = { (1, 0), (-1, 0), (0, 1), (0, -1) };
    private static readonly (int Dx, int Dz)[] Diagonal = { (1, 1), (1, -1), (-1, 1), (-1, -1) };

    private static bool HasFloorFace(World w, Int3 c) => w.GetFace(c, Axis.Y) != MaterialTable.Air;
    private static bool IsSlab(World w, Int3 c) => w.GetSolid(c) != MaterialTable.Air && w.GetShape(c) == CellShape.Slab;

    /// <summary>Nothing in the cell that a body cannot pass through.</summary>
    private static bool BodyFits(World w, Int3 c) =>
        w.GetSolid(c) == MaterialTable.Air && !HasFloorFace(w, c) && !(w.Blockers is { } blockers && blockers.BlocksCellMovement(c));

    /// <summary>
    /// Can a character stand with its feet in this cell? With <paramref name="ignoreFill"/>
    /// the depth of snow or water is not considered, only the structure.
    /// <paramref name="wadeBonus"/> (see <see cref="Agent.WadeBonus"/>) is added to the fill
    /// material's wade limit. It never opens a cell that is completely full (255) or has
    /// fill in the cell above: that is buried, not deep. For a <paramref name="mover"/> with a
    /// body of its own (<see cref="AgentBody"/>) it goes by what that passes through and whether it needs ground.
    /// </summary>
    public static bool IsStandable(World w, Int3 c, bool ignoreFill = false, int wadeBonus = 0, Agent? mover = null)
    {
        if (mover?.Spirit is { } spirit) return Stands(w, c, spirit, ignoreFill, wadeBonus);
        if (w.IsFullSolid(c)) return false;
        if (w.Blockers is { } blockers && blockers.BlocksCellMovement(c)) return false;

        if (!ignoreFill && TooDeep(w, c, wadeBonus)) return false;

        var up1 = c + Int3.Up;
        if (IsSlab(w, c))
        {
            // Standing half a metre up, so the body reaches into the third cell.
            return BodyFits(w, up1) && BodyFits(w, up1 + Int3.Up);
        }

        return Supported(w, c) && BodyFits(w, up1);
    }

    /// <summary>Is there snow or water in the cell that one with such boots cannot wade through?</summary>
    private static bool TooDeep(World w, Int3 c, int wadeBonus)
    {
        var (fillMat, fillAmt) = w.GetFill(c);
        if (fillAmt == 0) return false;
        int limit = w.Materials[fillMat].WadeLimit;
        if (fillAmt <= limit) return false;
        return wadeBonus <= 0 || fillAmt > Math.Min(254, limit + (long)wadeBonus) || w.GetFill(c + Int3.Up).Amt > 0;
    }

    /// <summary>Does what is below the cell carry somebody?</summary>
    private static bool Supported(World w, Int3 c)
    {
        var below = c + Int3.Down;
        if (w.IsFullSolid(below) || HasFloorFace(w, c)) return true;
        var (belowMat, belowAmt) = w.GetFill(below);
        return belowAmt == 255 && w.Materials[belowMat].Kind == MaterialKind.Granular
            || w.Materials.CanFreeze && w.IceCarries(c);
    }

    /// <summary>Height of the feet of a character standing in the cell.</summary>
    public static float FeetHeight(World w, Int3 c) => c.Y + (IsSlab(w, c) ? 0.5f : 0f);

    /// <summary>
    /// Can a character walk from one standable cell directly to a neighbouring one?
    /// With <paramref name="ignoreFill"/> snow and water are treated as if they were not there,
    /// which gives the route one would take after digging. <paramref name="wadeBonus"/> is as
    /// for <see cref="IsStandable"/>.
    ///
    /// Entities count too (see <see cref="World.Blockers"/>): a closed door that
    /// <paramref name="mover"/> can open is passable, a locked one only for a mover with the
    /// key (so for nobody when no mover is given), a window never.
    /// </summary>
    public static bool CanStep(World w, Int3 a, Int3 b, bool ignoreFill = false, int wadeBonus = 0, Agent? mover = null)
    {
        if (mover?.Spirit is { } spirit) return Steps(w, a, b, spirit, ignoreFill, wadeBonus);
        int dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
        if (Math.Abs(dx) > 1 || Math.Abs(dy) > 1 || Math.Abs(dz) > 1 || (dx == 0 && dz == 0)) return false;
        // The cell being left may have filled up since it was entered; one can still wade out of it.
        if (!IsStandable(w, a, ignoreFill: true) || !IsStandable(w, b, ignoreFill, wadeBonus)) return false;
        if (Math.Abs(FeetHeight(w, b) - FeetHeight(w, a)) > MaxStep + 0.001f) return false;

        if (dx != 0 && dz != 0)
        {
            // Diagonal: only on one level, and only if neither corner is cut.
            if (dy != 0) return false;
            var viaX = new Int3(a.X + dx, a.Y, a.Z);
            var viaZ = new Int3(a.X, a.Y, a.Z + dz);
            return CanStep(w, a, viaX, ignoreFill, wadeBonus, mover) && CanStep(w, viaX, b, ignoreFill, wadeBonus, mover)
                && CanStep(w, a, viaZ, ignoreFill, wadeBonus, mover) && CanStep(w, viaZ, b, ignoreFill, wadeBonus, mover)
                && (w.Blockers == null || Portal(w, a, b, mover, out _, out _));
        }

        // No thin wall in the way anywhere along the body.
        int yLow = Math.Min(a.Y, b.Y), yHigh = Math.Max(a.Y, b.Y) + 1;
        for (int y = yLow; y <= yHigh; y++)
            if (w.WallBetween(new Int3(a.X, y, a.Z), new Int3(b.X, y, b.Z))) return false;
        if (w.Blockers != null && !Portal(w, a, b, mover, out _, out _)) return false;

        // Changing level: the head must clear whatever is above the lower cell.
        if (dy != 0)
        {
            var lower = dy > 0 ? a : b;
            if (!BodyFits(w, new Int3(lower.X, yHigh, lower.Z))) return false;
        }
        return true;
    }

    /// <summary>
    /// Cost multiplier for walking into a cell: wading through fill is slow. The same for
    /// everybody: a wade bonus makes deeper fill passable, not faster. Slippery ground
    /// (<see cref="World.SlipperyAt"/>) costs up to half a cell more, and ice is walked on, not waded through.
    /// </summary>
    public static float MoveCost(World w, Int3 c, Agent? mover = null)
    {
        if (mover?.Spirit is { Body.Floats: true }) return 1f; // it touches none of that
        var (mat, amt) = w.GetFill(c);
        if (!w.Materials.AnySlippery || w.SlipperyAt(c) is not (> 0 and var slippery)) return 1f + amt / 100f;
        bool onTop = w.Materials[mat].Slippery > 0 || w.Ice?.LidIn(c) > 0;
        return 1f + (onTop ? 0 : amt / 100f) + slippery / 200f;
    }

    /// <summary>
    /// What entities on the faces between two neighbouring cells mean for a step from one
    /// to the other: false if something there cannot be passed by <paramref name="mover"/>;
    /// otherwise the extra path cost and action points for opening what is closed (0 if
    /// nothing is). Diagonal steps are only allowed where nothing at all has to be opened,
    /// so doors are always walked through squarely.
    /// </summary>
    internal static bool Portal(World w, Int3 a, Int3 b, Agent? mover, out float cost, out int points)
    {
        cost = 0;
        points = 0;
        if (w.Blockers is not { } blockers || mover?.Spirit is { Body.Things: true } || a.X == b.X && a.Z == b.Z) return true;

        if (a.X != b.X && a.Z != b.Z)
        {
            var viaX = new Int3(b.X, a.Y, a.Z);
            var viaZ = new Int3(a.X, a.Y, b.Z);
            return Free(w, a, viaX, mover) && Free(w, viaX, b, mover) && Free(w, a, viaZ, mover) && Free(w, viaZ, b, mover);
        }

        var axis = a.X != b.X ? Axis.X : Axis.Z;
        int yLow = Math.Min(a.Y, b.Y), yHigh = Math.Max(a.Y, b.Y) + 1;
        for (int y = yLow; y <= yHigh; y++)
        {
            var cell = new Int3(Math.Max(a.X, b.X), y, Math.Max(a.Z, b.Z));
            if (!blockers.FacePassage(cell, axis, mover, out float c, out int p)) return false;
            // A door two cells high is met twice on the way; it is opened once.
            cost = Math.Max(cost, c);
            points = Math.Max(points, p);
        }
        return true;

        // Not "costs nothing to open" but "nothing shut there at all": a curtain that is free
        // to push aside is still in the way of a body cutting the corner.
        static bool Free(World w, Int3 a, Int3 b, Agent? mover) => Unobstructed(w, a, b);
    }

    /// <summary>
    /// True if no entity at all stands between two neighbouring cells: nothing that would
    /// have to be opened first. For reaching and touching, where a closed door is in the way
    /// even though one could walk through it.
    /// </summary>
    internal static bool Unobstructed(World w, Int3 a, Int3 b)
    {
        if (w.Blockers == null) return true;
        if (a.X != b.X && a.Z != b.Z)
        {
            // Diagonal neighbours: both ways round the corner.
            var viaX = new Int3(b.X, a.Y, a.Z);
            var viaZ = new Int3(a.X, a.Y, b.Z);
            return Unobstructed(w, a, viaX) && Unobstructed(w, viaX, b) && Unobstructed(w, a, viaZ) && Unobstructed(w, viaZ, b);
        }
        var axis = a.X != b.X ? Axis.X : Axis.Z;
        int yLow = Math.Min(a.Y, b.Y), yHigh = Math.Max(a.Y, b.Y) + 1;
        for (int y = yLow; y <= yHigh; y++)
            if (w.Entities.FaceBlocksMovement(new Int3(Math.Max(a.X, b.X), y, Math.Max(a.Z, b.Z)), axis)) return false;
        return true;
    }

    /// <summary>Action points for an orthogonal step onto clear ground in turn-based mode.</summary>
    public const int OrthogonalStepPoints = 2;
    /// <summary>Action points for a diagonal step onto clear ground: one and a half orthogonal steps.</summary>
    public const int DiagonalStepPoints = 3;

    /// <summary>
    /// Whole action points for one step between neighbouring cells in turn-based mode:
    /// 2 for an orthogonal step (level or up/down a step), 3 for a diagonal one, times
    /// <see cref="MoveCost"/> of the cell entered, rounded to nearest (halves up).
    /// So snow filling 100/255 of a cell doubles the price, and a shallow dusting costs nothing extra.
    /// </summary>
    public static int StepPoints(World w, Int3 from, Int3 to, Agent? mover = null)
    {
        int basePoints = from.X != to.X && from.Z != to.Z ? DiagonalStepPoints : OrthogonalStepPoints;
        int points = Math.Max(1, (int)MathF.Round(basePoints * MoveCost(w, to, mover), MidpointRounding.AwayFromZero));
        // Opening a closed door on the way costs what its "open" (and "unlock") verbs cost.
        if (w.Blockers != null && Portal(w, from, to, mover, out _, out int extra)) points += extra;
        return points;
    }

    public static void Neighbours(World w, Int3 a, List<(Int3 Cell, float Cost)> result, bool ignoreFill = false, int wadeBonus = 0, Agent? mover = null)
    {
        if (mover?.Spirit is { } spirit)
        {
            Neighbours(w, a, result, ignoreFill, wadeBonus, mover, spirit);
            return;
        }
        bool portals = w.Blockers != null;
        result.Clear();
        foreach (var (dx, dz) in Orthogonal)
        for (int dy = -1; dy <= 1; dy++)
        {
            var b = new Int3(a.X + dx, a.Y + dy, a.Z + dz);
            if (!CanStep(w, a, b, ignoreFill, wadeBonus, mover)) continue;
            float cost = MoveCost(w, b);
            if (portals && Portal(w, a, b, mover, out float extra, out _)) cost += extra;
            result.Add((b, cost));
        }
        foreach (var (dx, dz) in Diagonal)
        {
            var b = new Int3(a.X + dx, a.Y, a.Z + dz);
            if (CanStep(w, a, b, ignoreFill, wadeBonus, mover)) result.Add((b, Sqrt2 * MoveCost(w, b)));
        }
    }

    /// <summary>
    /// A* from start to goal. Returns the cells to walk through, including both ends,
    /// or null if there is no route within the search budget.
    /// </summary>
    public static List<Int3>? FindPath(World w, Int3 start, Int3 goal, int maxExpanded = 20000, bool ignoreFill = false, int wadeBonus = 0, Agent? mover = null)
    {
        if (mover?.Spirit == null && !IsStandable(w, start, ignoreFill: true)) return null; // (a spirit gets out of wherever it has got into)
        // Staying put is always possible, even snowed in deeper than one could wade into.
        if (start == goal) return new List<Int3> { start };
        if (!IsStandable(w, goal, ignoreFill, wadeBonus, mover)) return null;
        if (GoalIsPenned(w, start, goal, ignoreFill, wadeBonus, mover)) return null;

        var open = new PriorityQueue<Int3, float>();
        var cameFrom = new Dictionary<Int3, Int3>();
        var best = new Dictionary<Int3, float> { [start] = 0 };
        var neighbours = new List<(Int3, float)>(12);
        open.Enqueue(start, Heuristic(start, goal));

        var danger = mover == null ? null : w.DangerFor;
        int expanded = 0;
        while (open.TryDequeue(out var current, out float priority))
        {
            if (current == goal)
            {
                var path = new List<Int3> { current };
                while (cameFrom.TryGetValue(current, out var prev))
                {
                    current = prev;
                    path.Add(current);
                }
                path.Reverse();
                return path;
            }

            float g = best[current];
            if (priority > g + Heuristic(current, goal) + 0.0001f) continue; // stale queue entry
            if (++expanded > maxExpanded) return null;

            Neighbours(w, current, neighbours, ignoreFill, wadeBonus, mover);
            foreach (var (next, cost) in neighbours)
            {
                float ng = g + cost;
                if (danger != null && danger(mover!, next) is > 0 and var worth)
                {
                    // Who is sent into it goes; nobody passes through what they never enter.
                    if (worth != TrapDef.Never) ng += worth;
                    else if (next != goal) continue;
                }
                if (best.TryGetValue(next, out float old) && old <= ng) continue;
                best[next] = ng;
                cameFrom[next] = current;
                open.Enqueue(next, ng + Heuristic(next, goal));
            }
        }
        return null;
    }

    /// <summary>How many cells around a goal are explored to find out whether it is shut in.</summary>
    public const int PenCheckCells = 256;

    /// <summary>
    /// True if the goal lies in a small closed-off pocket that does not contain the start:
    /// a quick walk backwards from the goal runs out of cells. Without this, an order to
    /// somewhere unreachable makes the main search visit the whole map before giving up.
    /// </summary>
    private static bool GoalIsPenned(World w, Int3 start, Int3 goal, bool ignoreFill, int wadeBonus, Agent? mover)
    {
        var seen = new HashSet<Int3> { goal };
        var queue = new Queue<Int3>();
        queue.Enqueue(goal);
        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            // Every cell from which c can be stepped into.
            for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
            {
                if (dx == 0 && dz == 0 && mover?.Spirit is not { Body.Floats: true }) continue;
                if (dy != 0 && dx != 0 && dz != 0) continue; // diagonal steps stay level
                var n = new Int3(c.X + dx, c.Y + dy, c.Z + dz);
                if (seen.Contains(n) || !CanStep(w, n, c, ignoreFill, wadeBonus, mover)) continue;
                if (n == start || seen.Count >= PenCheckCells) return false;
                seen.Add(n);
                queue.Enqueue(n);
            }
        }
        return true;
    }

    private static float Heuristic(Int3 a, Int3 b)
    {
        int dx = Math.Abs(a.X - b.X), dz = Math.Abs(a.Z - b.Z), dy = Math.Abs(a.Y - b.Y);
        return Math.Max(dx, dz) + (Sqrt2 - 1) * Math.Min(dx, dz) + dy * 0.5f;
    }

    /// <summary>
    /// The standable cells closest to <paramref name="around"/> by walking distance,
    /// nearest first, starting with the cell itself. Used to spread a group around a destination.
    /// </summary>
    public static List<Int3> NearbyStandable(World w, Int3 around, int count, int wadeBonus = 0, Agent? mover = null)
    {
        var result = new List<Int3>(count);
        if (count <= 0 || !IsStandable(w, around, wadeBonus: wadeBonus, mover: mover)) return result;

        var seen = new HashSet<Int3> { around };
        var queue = new Queue<Int3>();
        var neighbours = new List<(Int3, float)>(12);
        queue.Enqueue(around);
        while (queue.Count > 0 && result.Count < count)
        {
            var c = queue.Dequeue();
            result.Add(c);
            Neighbours(w, c, neighbours, wadeBonus: wadeBonus, mover: mover);
            foreach (var (n, _) in neighbours)
                if (seen.Add(n)) queue.Enqueue(n);
        }
        return result;
    }

    /// <summary>
    /// Finds a standable cell at or near a clicked cell: the cell itself, one level
    /// up or down, then the surrounding cells out to <paramref name="radius"/>.
    /// </summary>
    public static Int3? SnapToStandable(World w, Int3 c, int radius = 2, int wadeBonus = 0, Agent? mover = null)
    {
        for (int r = 0; r <= radius; r++)
        for (int dz = -r; dz <= r; dz++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r) continue;
            foreach (int dy in stackalloc[] { 0, -1, 1 })
            {
                var n = new Int3(c.X + dx, c.Y + dy, c.Z + dz);
                if (Rests(w, n, mover, wadeBonus)) return n;
            }
        }
        return null;
    }
}
