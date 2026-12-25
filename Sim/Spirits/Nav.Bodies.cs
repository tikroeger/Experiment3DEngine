namespace Sim;

// Ways for agents with a body of their own (AgentBody). Same questions as for everybody, same
// searches; only what can be stood in and stepped between is another matter. All is made of
// two moves: one cell to the side, and one cell up or down. A step in both directions at once
// (stairs) is the two one after the other, over the upper corner.
public static partial class Nav
{
    private static bool Stands(World w, Int3 c, Spirit s, bool ignoreFill, int wadeBonus)
    {
        var up1 = c + Int3.Up;
        bool slab = IsSlab(w, c) || OnStairs(w, c);
        if (!s.Solidless)
        {
            if (w.IsFullSolid(c) || w.GetSolid(up1) != MaterialTable.Air || HasFloorFace(w, up1)) return false;
            if (slab && (w.GetSolid(up1 + Int3.Up) != MaterialTable.Air || HasFloorFace(w, up1 + Int3.Up))) return false;
        }
        else if (!s.Body.Floors && HasFloorFace(w, up1)) return false;
        if (!s.Body.Things && w.Blockers is { } blockers
            && (blockers.BlocksCellMovement(c) || blockers.BlocksCellMovement(up1) || slab && blockers.BlocksCellMovement(up1 + Int3.Up))) return false;
        if (!s.Body.Things && w.Climbs != null && (OnStairs(w, up1) || slab && OnStairs(w, up1 + Int3.Up))) return false;
        if (!s.Body.Floats)
        {
            if (!ignoreFill && TooDeep(w, c, wadeBonus)) return false;
            if (!slab && !Supported(w, c) && Perch(w, c) == null) return false;
        }
        return !s.BarredFrom(w, c);
    }

    private static bool Steps(World w, Int3 a, Int3 b, Spirit s, bool ignoreFill, int wadeBonus)
    {
        int dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
        if (Math.Abs(dx) > 1 || Math.Abs(dy) > 1 || Math.Abs(dz) > 1 || a == b) return false;
        if (!Stands(w, b, s, ignoreFill, wadeBonus) || s.Refuses(a, b)) return false;
        if (dx == 0 && dz == 0) return s.Body.Floats ? Rises(w, a, b, s) : Rises(w, a, b, s, opens: true) && Climbs(w, a, b, s.Agent);
        if (dx != 0 && dz != 0)
        {
            if (dy != 0) return false;
            var viaX = new Int3(a.X + dx, a.Y, a.Z);
            var viaZ = new Int3(a.X, a.Y, a.Z + dz);
            if (w.Climbs != null && !s.Body.Floats && (IsPerch(w, a) || IsPerch(w, b) || IsPerch(w, viaX) || IsPerch(w, viaZ))) return false;
            return Stands(w, viaX, s, ignoreFill, wadeBonus) && Stands(w, viaZ, s, ignoreFill, wadeBonus)
                && Slides(w, a, viaX, s) && Slides(w, viaX, b, s) && Slides(w, a, viaZ, s) && Slides(w, viaZ, b, s)
                && Portal(w, a, b, s.Agent, out _, out _);
        }
        bool? climbs = s.Body.Floats ? null : GetsOnOrOff(w, a, b, s.Agent);
        if (climbs == false) return false;
        if (dy == 0 && climbs == null && !s.Body.Floats && Math.Abs(FeetHeight(w, b) - FeetHeight(w, a)) > MaxStep + 0.001f) return false;
        if (dy != 0)
        {
            if (!s.Body.Floats && climbs == null && Math.Abs(FeetHeight(w, b) - FeetHeight(w, a)) > MaxStep + 0.001f) return false;
            // Over the upper corner. One who walks has no need to stand there, only to fit through.
            var corner = dy > 0 ? new Int3(a.X, b.Y, a.Z) : new Int3(b.X, a.Y, b.Z);
            if (s.BarredFrom(w, corner)) return false;
            return dy > 0 ? Rises(w, a, corner, s) && Slides(w, corner, b, s) && Portal(w, corner, b, s.Agent, out _, out _)
                : Slides(w, a, corner, s) && Portal(w, a, corner, s.Agent, out _, out _) && Rises(w, corner, b, s);
        }
        return Slides(w, a, b, s) && Portal(w, a, b, s.Agent, out _, out _);
    }

    /// <summary>To the side, as far as walls go.</summary>
    private static bool Slides(World w, Int3 a, Int3 b, Spirit s)
    {
        if (!s.Body.Walls)
            for (int y = 0; y < 2; y++)
            {
                var up = new Int3(b.X, b.Y + y, b.Z);
                if (w.WallBetween(new Int3(a.X, a.Y + y, a.Z), up) || w.IsFullSolid(up) || y == 1 && w.GetSolid(up) != MaterialTable.Air) return false;
            }
        return !s.BarredBetween(w, a, b);
    }

    /// <summary>One cell up or down.</summary>
    /// <param name="opens">What is shut in the floor is another matter: it can be opened.</param>
    private static bool Rises(World w, Int3 a, Int3 b, Spirit s, bool opens = false)
    {
        int low = Math.Min(a.Y, b.Y);
        var middle = new Int3(a.X, low + 1, a.Z);
        var top = middle + Int3.Up;
        var head = b + Int3.Up;
        if (!s.Body.Floors)
        {
            if (HasFloorFace(w, middle) || HasFloorFace(w, top) || w.IsFullSolid(b) || w.GetSolid(head) != MaterialTable.Air) return false;
        }
        // Through a floor, but not down into the ground: that has no other side for it to come out of.
        else if (w.IsFullSolid(b) && w.IsFullSolid(head)) return false;
        if (!opens && !s.Body.Things && w.Blockers != null
            && (w.Entities.FaceBlocksMovement(middle, Axis.Y) || w.Entities.FaceBlocksMovement(top, Axis.Y))) return false;
        return !s.BarredBetween(w, new Int3(a.X, low, a.Z), middle);
    }

    private static void Neighbours(World w, Int3 a, List<(Int3 Cell, float Cost)> result, bool ignoreFill, int wadeBonus, Agent mover, Spirit s)
    {
        result.Clear();
        foreach (var (dx, dz) in Orthogonal)
        for (int dy = -1; dy <= 1; dy++)
        {
            var b = new Int3(a.X + dx, a.Y + dy, a.Z + dz);
            if (!Steps(w, a, b, s, ignoreFill, wadeBonus)) continue;
            Portal(w, a, b, mover, out float extra, out _);
            result.Add((b, StepCost(w, a, b, mover) + extra));
        }
        foreach (var (dx, dz) in Diagonal)
        {
            var b = new Int3(a.X + dx, a.Y, a.Z + dz);
            if (Steps(w, a, b, s, ignoreFill, wadeBonus)) result.Add((b, Sqrt2 * MoveCost(w, b, mover)));
        }
        if (!s.Body.Floats)
        {
            AddClimbs(w, a, result, ignoreFill, wadeBonus, mover);
            if (mover.Leap is not { } leap) return;
            foreach (var d in Leaps)
                if (CanLeap(w, a, a + d, ignoreFill, wadeBonus, mover)) result.Add((a + d, leap.Cost));
            return;
        }
        for (int dy = -1; dy <= 1; dy += 2)
        {
            var b = new Int3(a.X, a.Y + dy, a.Z);
            if (Steps(w, a, b, s, ignoreFill, wadeBonus)) result.Add((b, 1f));
        }
    }

    /// <summary>For places to go to: not in the middle of a wall, though it may well be on its way through one.</summary>
    private static bool Rests(World w, Int3 c, Agent? mover, int wadeBonus) =>
        IsStandable(w, c, wadeBonus: wadeBonus, mover: mover)
        && (mover?.Spirit == null || !w.IsFullSolid(c) && w.GetSolid(c + Int3.Up) == MaterialTable.Air);
}
