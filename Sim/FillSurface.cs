namespace Sim;

/// <summary>
/// How high the fill of a cell is drawn, asked of the world directly. The same rules as in <see cref="FillMesher"/>, which
/// keeps its own copy because it asks many times per cell with the chunks at hand. Smoothing between columns is left out.
/// </summary>
internal static class FillSurface
{
    /// <summary>
    /// Top of the fill in a cell above the bottom of the cell, 0 to 1, or a negative number if none is drawn there:
    /// no fill, or fill that is still falling.
    /// </summary>
    public static double Top(World w, Int3 p, in Cutaway cut)
    {
        byte amount = w.GetFill(p).Amt;
        if (amount == 0 || IsFalling(w, p)) return -1;
        return ContinuesInto(w, p + Int3.Up, cut) ? 1 : ChunkMesher.FillTop(amount, IsSlab(w, p));
    }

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
