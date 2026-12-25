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

    internal const float Sqrt2 = 1.41421356f;

    private static readonly (int Dx, int Dz)[] Orthogonal = { (1, 0), (-1, 0), (0, 1), (0, -1) };
    private static readonly (int Dx, int Dz)[] Diagonal = { (1, 1), (1, -1), (-1, 1), (-1, -1) };

    private static bool HasFloorFace(World w, Int3 c) => w.GetFace(c, Axis.Y) != MaterialTable.Air;
    private static bool IsSlab(World w, Int3 c) => w.GetSolid(c) != MaterialTable.Air && w.GetShape(c) == CellShape.Slab;

    /// <summary>Nothing in the cell that a body cannot pass through.</summary>
    private static bool BodyFits(World w, Int3 c) =>
        w.GetSolid(c) == MaterialTable.Air && !HasFloorFace(w, c) && !(w.Blockers is { } blockers && blockers.BlocksCellMovement(c)) && !OnStairs(w, c);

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
        if (IsSlab(w, c) || OnStairs(w, c))
        {
            // Standing half a metre up, so the body reaches into the third cell.
            return BodyFits(w, up1) && BodyFits(w, up1 + Int3.Up);
        }

        return BodyFits(w, up1) ? Supported(w, c) || Perch(w, c) != null : mover?.Crawl != null && IsCrawlway(w, c);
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
            || w.Materials.CanFreeze && w.IceCarries(c)
            || w.EntityDefs.AnyCarries && w.Entities.CarriesOver(c);
    }

    /// <summary>Height of the feet of a character standing in the cell.</summary>
    public static float FeetHeight(World w, Int3 c) => c.Y + (IsSlab(w, c) || OnStairs(w, c) ? 0.5f : 0f);

    /// <summary>
    /// Can a character walk from one standable cell directly to a neighbouring one?
    /// With <paramref name="ignoreFill"/> snow and water are treated as if they were not there,
    /// which gives the route one would take after digging. <paramref name="wadeBonus"/> is as
    /// for <see cref="IsStandable"/>.
    ///
    /// Entities count too (see <see cref="World.Blockers"/>): a closed door that
    /// <paramref name="mover"/> can open is passable, a locked one only for a mover with the
    /// key (so for nobody when no mover is given), a window never.
    ///
    /// Straight up and down one gets on a ladder (<see cref="EntityDef.Climb"/>), and along steep stairs a whole cell up or down with each step.
    /// </summary>
    public static bool CanStep(World w, Int3 a, Int3 b, bool ignoreFill = false, int wadeBonus = 0, Agent? mover = null)
    {
        if (mover?.Spirit is { } spirit) return Steps(w, a, b, spirit, ignoreFill, wadeBonus);
        int dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
        if (Math.Abs(dx) > 1 || Math.Abs(dy) > 1 || Math.Abs(dz) > 1 || (dx == 0 && dz == 0 && (dy == 0 || w.Climbs == null))) return false;
        if (IsLowStep(w, a, b, mover)) return Crawls(w, a, b, ignoreFill, wadeBonus, mover!);
        // The cell being left may have filled up since it was entered; one can still wade out of it.
        if (!IsStandable(w, a, ignoreFill: true) || !IsStandable(w, b, ignoreFill, wadeBonus)) return false;
        if (dx == 0 && dz == 0) return Climbs(w, a, b, mover);
        if (!(GetsOnOrOff(w, a, b, mover) ?? Math.Abs(FeetHeight(w, b) - FeetHeight(w, a)) <= MaxStep + 0.001f)) return false;

        if (dx != 0 && dz != 0)
        {
            // Diagonal: only on one level, and only if neither corner is cut.
            if (dy != 0) return false;
            var viaX = new Int3(a.X + dx, a.Y, a.Z);
            var viaZ = new Int3(a.X, a.Y, a.Z + dz);
            if (w.Climbs != null && (IsPerch(w, a) || IsPerch(w, b) || IsPerch(w, viaX) || IsPerch(w, viaZ))) return false;
            if (IsLowStep(w, viaX, viaZ, mover)) return false;
            return CanStep(w, a, viaX, ignoreFill, wadeBonus, mover) && CanStep(w, viaX, b, ignoreFill, wadeBonus, mover)
                && CanStep(w, a, viaZ, ignoreFill, wadeBonus, mover) && CanStep(w, viaZ, b, ignoreFill, wadeBonus, mover)
                && (w.Blockers == null || Portal(w, a, b, mover, out _, out _));
        }

        // No thin wall in the way anywhere along the body.
        int yLow = LowestLevel(w, a, b), yHigh = Math.Max(a.Y, b.Y) + 1;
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
    /// so doors are always walked through squarely. Up and down a ladder it is hatches in the floor that count.
    /// </summary>
    internal static bool Portal(World w, Int3 a, Int3 b, Agent? mover, out float cost, out int points)
    {
        cost = 0;
        points = 0;
        if (w.Blockers is not { } blockers || mover?.Spirit is { Body.Things: true }) return true;
        if (a.X == b.X && a.Z == b.Z) return a.Y == b.Y || w.Climbs == null || mover?.OffTheGround == true || PortalAlong(w, blockers, a, b, mover, out cost, out points);

        if (a.X != b.X && a.Z != b.Z)
        {
            var viaX = new Int3(b.X, a.Y, a.Z);
            var viaZ = new Int3(a.X, a.Y, b.Z);
            return Free(w, a, viaX, mover) && Free(w, viaX, b, mover) && Free(w, a, viaZ, mover) && Free(w, viaZ, b, mover);
        }

        var axis = a.X != b.X ? Axis.X : Axis.Z;
        int yLow = LowestLevel(w, a, b), yHigh = HighestLevel(w, a, b, mover);
        for (int y = yLow; y <= yHigh; y++)
        {
            var cell = new Int3(Math.Max(a.X, b.X), y, Math.Max(a.Z, b.Z));
            if (!blockers.FacePassage(cell, axis, mover, out float c, out int p)) return false;
            // A door two cells high is met twice on the way; it is opened once.
            cost = Math.Max(cost, c);
            points = Math.Max(points, p);
        }
        if (w.Climbs != null && HatchOver(w, b, mover, out float over, out int openOver))
        {
            cost += over;
            points += openOver;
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
        if (w.Climbs != null && a.X == b.X && a.Z == b.Z) return a.Y == b.Y || !w.Entities.FaceBlocksMovement(a.Y > b.Y ? a : b, Axis.Y); // one above the other on a ladder
        var axis = a.X != b.X ? Axis.X : Axis.Z;
        int yLow = LowestLevel(w, a, b), yHigh = Math.Max(a.Y, b.Y) + 1;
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
    /// On a ladder or steep stairs it is <see cref="ClimbRules.Points"/> in place of the 2.
    /// </summary>
    public static int StepPoints(World w, Int3 from, Int3 to, Agent? mover = null)
    {
        if (mover?.Leap is { } leap && IsLeap(from, to)) return leap.Points;
        int points = ClimbOf(w, from, to, mover) is { } climb ? Math.Max(1, (int)MathF.Round(climb.Points * MoveCost(w, to, mover), MidpointRounding.AwayFromZero))
            : StepPoints(from.X != to.X && from.Z != to.Z, MoveCost(w, to, mover));
        // Opening a closed door on the way costs what its "open" (and "unlock") verbs cost.
        if (w.Blockers != null && Portal(w, from, to, mover, out _, out int extra)) points += extra;
        return points;
    }

    /// <summary>The same without doors, for a cell with a certain <see cref="MoveCost"/>.</summary>
    internal static int StepPoints(bool diagonal, float moveCost) =>
        Math.Max(1, (int)MathF.Round((diagonal ? DiagonalStepPoints : OrthogonalStepPoints) * moveCost, MidpointRounding.AwayFromZero));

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
            float cost = StepCost(w, a, b, mover);
            if (portals && Portal(w, a, b, mover, out float extra, out _)) cost += extra;
            result.Add((b, cost));
        }
        foreach (var (dx, dz) in Diagonal)
        {
            var b = new Int3(a.X + dx, a.Y, a.Z + dz);
            if (CanStep(w, a, b, ignoreFill, wadeBonus, mover)) result.Add((b, Sqrt2 * MoveCost(w, b)));
        }
        AddClimbs(w, a, result, ignoreFill, wadeBonus, mover);
        if (mover?.Leap is not { } leap) return;
        foreach (var d in Leaps)
            if (CanLeap(w, a, a + d, ignoreFill, wadeBonus, mover)) result.Add((a + d, leap.Cost));
    }

    /// <summary>
    /// A* from start to goal. Returns the cells to walk through, including both ends,
    /// or null if there is no route within the search budget.
    /// </summary>
    public static List<Int3>? FindPath(World w, Int3 start, Int3 goal, int maxExpanded = 20000, bool ignoreFill = false, int wadeBonus = 0, Agent? mover = null)
    {
        if (mover?.Spirit == null && !IsStandable(w, start, ignoreFill: true, mover: mover)) return null; // (a spirit gets out of wherever it has got into)
        // Staying put is always possible, even snowed in deeper than one could wade into.
        if (start == goal) return new List<Int3> { start };
        if (!IsStandable(w, goal, ignoreFill, wadeBonus, mover)) return null;
        var cells = NavCells.Open(w, ignoreFill, wadeBonus, mover);
        try
        {
            // A goal in a small closed-off pocket that does not contain the start is found out by a quick walk
            // backwards. Without this, an order to somewhere unreachable makes the main search visit
            // the whole map before giving up.
            return cells.ClosedOff(start, goal, PenCheckCells, out _) ? null : cells.Search(start, goal, maxExpanded);
        }
        finally { cells.Close(); }
    }

    /// <summary>How many cells around a goal are explored to find out whether it is shut in.</summary>
    public const int PenCheckCells = 256;

    /// <summary>
    /// What the way between two cells costs at least. For people half a cell more for each level: a stair goes up and along in one step, so
    /// this is a little too much, and with several stairs to choose from a way may be up to half a cell a level longer than the shortest.
    /// One with a body of its own (<see cref="AgentBody"/>) may go up anywhere, so for it the estimate is never too high and the way always the cheapest.
    /// </summary>
    internal static float Heuristic(Int3 a, Int3 b, bool body = false)
    {
        int dx = Math.Abs(a.X - b.X), dz = Math.Abs(a.Z - b.Z), dy = Math.Abs(a.Y - b.Y);
        float level = Math.Max(dx, dz) + (Sqrt2 - 1) * Math.Min(dx, dz);
        return body ? Math.Max(level, dy) : level + dy * 0.5f;
    }

    /// <summary>
    /// The standable cells closest to <paramref name="around"/> by walking distance,
    /// nearest first, starting with the cell itself. Used to spread a group around a destination. No places on ladders and steep stairs, except that one.
    /// </summary>
    public static List<Int3> NearbyStandable(World w, Int3 around, int count, int wadeBonus = 0, Agent? mover = null)
    {
        var result = new List<Int3>(count);
        if (count <= 0 || !IsStandable(w, around, wadeBonus: wadeBonus, mover: mover)) return result;

        var cells = NavCells.Open(w, ignoreFill: false, wadeBonus, mover);
        try
        {
            // The list is the queue as well: every cell in it is looked at in turn.
            int from = cells.NumberOf(around);
            cells.Flood(from);
            result.Add(around);
            if (w.Climbs != null || mover?.Crawl != null)
            {
                // Past ladders and low places, but not to places on or in them.
                var queue = new Queue<int>();
                queue.Enqueue(from);
                while (result.Count < count && queue.TryDequeue(out int c))
                    foreach (ref readonly var step in cells.StepsFrom(c))
                    {
                        if (result.Count >= count || !cells.Flood(step.To)) continue;
                        queue.Enqueue(step.To);
                        if (cells.CellOf(step.To) is var next && !IsPerch(w, next) && !(mover?.Crawl != null && IsCrawlway(w, next))) result.Add(next);
                    }
                return result;
            }
            for (int i = 0; i < result.Count; i++)
                foreach (ref readonly var step in cells.StepsFrom(cells.NumberOf(result[i])))
                    if (result.Count < count && cells.Flood(step.To)) result.Add(cells.CellOf(step.To));
        }
        finally { cells.Close(); }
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
                if (Rests(w, n, mover, wadeBonus) && (n == c || !IsPerch(w, n) && !(mover?.Crawl != null && IsCrawlway(w, n)))) return n;
            }
        }
        return null;
    }
}
