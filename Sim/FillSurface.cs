namespace Sim;

/// <summary>
/// How high the fill of a cell is drawn, asked of the world directly. The same rules as in <see cref="FillMesher"/>, which
/// keeps its own copy because it asks many times per cell with the chunks at hand. Smoothing between columns is left out.
/// </summary>
internal static class FillSurface
{
    /// <summary>
    /// Top of the fill in a cell above the bottom of the cell, up to 1, or a negative number if none is drawn there:
    /// no fill, fill that is still falling, or fill floating so low that all of it is drawn in the cell below.
    /// </summary>
    /// <param name="cell">In: the cell asked about. Out: the one whose fill is seen there, which may be floating on it.</param>
    public static double Top(World w, ref Int3 cell, in Cutaway cut)
    {
        var p = cell;
        if (w.GetFill(p).Amt == 0 || IsFalling(w, p)) return -1;
        var top = p;
        while (ContinuesInto(w, top + Int3.Up, cut))
        {
            top += Int3.Up;
            if (top.Y > p.Y + FillMesher.GapReach) return 1; // more on top than it could be lowered by
        }
        float height = top.Y + ChunkMesher.FillTop(w.GetFill(top).Amt, IsSlab(w, top)), gaps = 0f;
        for (var q = top; q.Y > height - FillMesher.GapReach; q += Int3.Down)
        {
            if (!ContinuesInto(w, q, cut)) break;
            var (below, amount) = w.GetFill(q + Int3.Down);
            if (w.GetFill(q).Mat != below)
                gaps += FillMesher.Gap(w.Materials[w.GetFill(q).Mat], w.Materials[below], ChunkMesher.FillTop(amount, IsSlab(w, q + Int3.Down)), height - q.Y);
        }
        double drawn = height - gaps - p.Y;
        if (drawn < 1.5) drawn -= StairDrop(w, p, top, height - gaps, cut);
        if (drawn >= 1) return 1;
        if (drawn >= 0) cell = top;
        return drawn;
    }

    /// <summary>How much lower the pile is drawn because it lies on stairs. Not below the flat top of the step, which is what a ray meets there.</summary>
    private static float StairDrop(World w, Int3 foot, Int3 top, float height, in Cutaway cut)
    {
        while (height - foot.Y < 1f && ContinuesInto(w, foot, cut) && w.GetFill(foot + Int3.Down).Amt > 0) foot += Int3.Down;
        float ground = foot.Y + (IsSlab(w, foot) ? 0.5f : 0f), depth = height - ground;
        if (depth >= 1f || w.Materials[w.GetFill(top).Mat].Kind == MaterialKind.Liquid || IsDust(w, top) || FillMesher.StairsUnder(w, foot) < 0) return 0f;
        return Math.Min(FillMesher.StairDrop(depth), Math.Max(depth - 0.01f, 0f));
    }

    private static bool IsDust(World w, Int3 top) => w.GetFill(top + Int3.Down) is { Amt: > 0 } below
        && FillMesher.IsDust(w.Materials[w.GetFill(top).Mat], w.Materials[below.Mat], ChunkMesher.FillTop(w.GetFill(top).Amt, IsSlab(w, top)));

    private static bool IsSlab(World w, Int3 p) => w.GetSolid(p) != MaterialTable.Air && w.GetShape(p) == CellShape.Slab;

    /// <summary>Is the fill in a cell the upper part of a pile that starts below it?</summary>
    private static bool ContinuesInto(World w, Int3 above, in Cutaway cut) =>
        !cut.IsHidden(above) && w.GetFill(above).Amt > 0 && w.GetFace(above, Axis.Y) == MaterialTable.Air && !IsSlab(w, above)
        && Carries(w, above + Int3.Down, above);

    private static bool Carries(World w, Int3 below, Int3 above)
    {
        var (material, amount) = w.GetFill(below);
        return amount >= FillMesher.EnoughToCarry || (amount > 0 && material != w.GetFill(above).Mat);
    }

    private static bool IsFalling(World w, Int3 p)
    {
        for (int lowest = p.Y - FillMesher.ReachDown; p.Y > lowest; p += Int3.Down)
        {
            if (w.GetFace(p, Axis.Y) != MaterialTable.Air || IsSlab(w, p) || w.IsFullSolid(p + Int3.Down)) return false;
            if (!Carries(w, p + Int3.Down, p)) return true;
        }
        return false;
    }
}
