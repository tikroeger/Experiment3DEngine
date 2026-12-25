namespace Sim;

/// <summary>Tuning of sound propagation. Losses are in the same unit as loudness: metres of open travel.</summary>
public sealed record SoundSettings
{
    public static readonly SoundSettings Default = new();

    /// <summary>What passing through a thin wall costs.</summary>
    public double WallLoss { get; init; } = 8;
    /// <summary>What passing through a thin floor or ceiling costs.</summary>
    public double FloorLoss { get; init; } = 10;
    /// <summary>No sound is followed further than this many cells from its source along any axis.</summary>
    public int MaxRadius { get; init; } = 32;
}

/// <summary>
/// Sound, spread from cell to cell so that it goes round corners and through
/// doorways like the real thing.
///
/// Loudness is measured in metres of reach: a sound of loudness 12 is heard up
/// to 12 m away along an open path, and what a listener hears is the loudness
/// left over after the shortest path to them. Each metre travelled costs 1, a
/// thin wall or floor on the way costs <see cref="SoundSettings.WallLoss"/> or
/// <see cref="SoundSettings.FloorLoss"/> extra, and full solids let nothing
/// through. Slabs, snow, sand and water do not affect sound.
///
/// Steps go to the 6 face neighbours and the 12 edge neighbours; a diagonal step
/// is only taken where it cuts no corner (otherwise the sound goes round, or
/// through the wall at the wall's cost). Costs are whole thousandths, so the
/// result is exact and identical on every run.
/// </summary>
public static class Sound
{
    internal const int Unit = 1000;
    // Rounded up, so that no path is ever shorter than the straight line.
    internal const int DiagonalCost = 1415;

    /// <summary>A step to a neighbour, and what it costs with nothing in the way.</summary>
    internal readonly record struct Step(int Dx, int Dy, int Dz, int Cost);

    internal static readonly Step[] Steps = BuildSteps();

    private static Step[] BuildSteps()
    {
        var list = new List<Step>();
        for (int dy = -1; dy <= 1; dy++)
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            int n = Math.Abs(dx) + Math.Abs(dy) + Math.Abs(dz);
            if (n is 1 or 2) list.Add(new Step(dx, dy, dz, n == 1 ? Unit : DiagonalCost));
        }
        return list.ToArray();
    }

    /// <summary>
    /// Spreads a sound from a cell and returns how loud it is everywhere it reaches.
    /// </summary>
    public static SoundField EmitSound(World world, Int3 source, double loudness, SoundSettings? settings = null) =>
        Run(world, source, loudness, settings ?? SoundSettings.Default);

    /// <summary>As the other overload, for a sound made at a continuous position.</summary>
    public static SoundField EmitSound(World world, Vec3d position, double loudness, SoundSettings? settings = null) =>
        EmitSound(world, position.Cell, loudness, settings);

    /// <summary>
    /// How loud a sound is for one listener; 0 if it is not heard. Cheaper than a
    /// full field because the search heads for the listener (<see cref="SoundSearch"/>)
    /// and ignores detours that could not reach them.
    /// </summary>
    public static double HearingAt(World world, Int3 source, double loudness, Int3 listenerCell, SoundSettings? settings = null) =>
        new SoundSearch().At(world, source, loudness, listenerCell, settings ?? SoundSettings.Default);

    /// <summary>
    /// Which of the listeners hear a sound louder than <paramref name="threshold"/>:
    /// their index in <paramref name="listenerCells"/> and what they hear, in the order given.
    /// </summary>
    public static List<(int Index, double Loudness)> Hearers(
        World world, Int3 source, double loudness, IReadOnlyList<Int3> listenerCells,
        double threshold = 0, SoundSettings? settings = null) =>
        EmitSound(world, source, loudness, settings).Hearers(listenerCells, threshold);

    /// <summary>A loss in cost units; anything that would overflow simply ends the path.</summary>
    internal static int Loss(double metres) =>
        metres <= 0 ? 0 : (int)Math.Min(Math.Round(metres * Unit), int.MaxValue / 4);

    /// <summary>What a sound may cost before it is no longer heard, and how many cells it is followed along any axis.</summary>
    internal static (int Budget, int Radius) Reach(double loudness, SoundSettings s) =>
        (loudness > 0 ? (int)Math.Min(Math.Floor(loudness * Unit), (double)int.MaxValue / 4) : 0,
            Math.Clamp((int)Math.Ceiling(loudness), 0, Math.Max(s.MaxRadius, 0)));

    /// <summary>What the step from a cell costs with all that is in its way; <see cref="int.MaxValue"/> if it cannot be taken.</summary>
    internal static int CostOf(ref CellReader r, int x, int y, int z, in Step step, int wallLoss, int floorLoss)
    {
        var (dx, dy, dz, plain) = step;
        long cost = plain;
        int nx = x + dx, ny = y + dy, nz = z + dz;
        if (r.IsFullSolid(nx, ny, nz)) return int.MaxValue;
        if (plain != Unit)
        {
            int mask = (dx != 0 ? 1 : 0) | (dy != 0 ? 2 : 0) | (dz != 0 ? 4 : 0);
            var corner = new Occlusion.Corner(dx, dy, dz, false, 0, 0, SolidOnly: true);
            if (!Occlusion.CornerClear(ref r, x, y, z, mask, in corner)) return int.MaxValue;
        }
        else
        {
            var axis = dx != 0 ? Axis.X : dy != 0 ? Axis.Y : Axis.Z;
            int fx = Math.Max(x, nx), fy = Math.Max(y, ny), fz = Math.Max(z, nz); // the face is the higher cell's
            if (r.Face(fx, fy, fz, axis)) cost += axis == Axis.Y ? floorLoss : wallLoss;
            if (r.HasEntities) cost += Loss(r.EntityFaceLoss(fx, fy, fz, axis));
        }
        if (r.HasEntities) cost += Loss(r.EntityCellLoss(nx, ny, nz));
        return cost < int.MaxValue / 2 ? (int)cost : int.MaxValue;
    }

    private static SoundField Run(World world, Int3 source, double loudness, SoundSettings s)
    {
        var (budget, radius) = Reach(loudness, s);
        int side = 2 * radius + 1;
        var cost = new int[side * side * side];
        Array.Fill(cost, int.MaxValue);
        var field = new SoundField(source, radius, budget, cost);
        if (budget <= 0) return field;

        int wallLoss = Loss(s.WallLoss), floorLoss = Loss(s.FloorLoss);
        var r = new CellReader(world);
        var queue = new PriorityQueue<int, int>();
        int start = radius + radius * side + radius * side * side;
        cost[start] = 0;
        queue.Enqueue(start, 0);

        while (queue.TryDequeue(out int index, out int c))
        {
            if (c > cost[index]) continue; // stale queue entry
            int ox = index % side - radius, oz = index / side % side - radius, oy = index / (side * side) - radius;
            int x = source.X + ox, y = source.Y + oy, z = source.Z + oz;

            foreach (var step in Steps)
            {
                int nox = ox + step.Dx, noy = oy + step.Dy, noz = oz + step.Dz;
                if (nox < -radius || nox > radius || noy < -radius || noy > radius || noz < -radius || noz > radius) continue;
                int ni = (nox + radius) + (noz + radius) * side + (noy + radius) * side * side;
                int least = Math.Min(cost[ni], budget);
                if (c + step.Cost >= least) continue; // no better, whatever is in the way
                int nc = CostOf(ref r, x, y, z, step, wallLoss, floorLoss);
                if (nc == int.MaxValue || (nc += c) >= least) continue;
                cost[ni] = nc;
                queue.Enqueue(ni, nc);
            }
        }
        return field;
    }
}

/// <summary>The result of spreading one sound: how loud it is in every cell it reaches.</summary>
public sealed class SoundField
{
    private const double Unit = 1000;
    private readonly int _radius, _budget;
    private readonly int[] _cost;

    internal SoundField(Int3 source, int radius, int budget, int[] cost)
    {
        Source = source;
        _radius = radius;
        _budget = budget;
        _cost = cost;
    }

    public Int3 Source { get; }

    /// <summary>Loudness left in a cell; 0 where the sound is not heard.</summary>
    public double At(Int3 cell)
    {
        int dx = cell.X - Source.X, dy = cell.Y - Source.Y, dz = cell.Z - Source.Z;
        int r = _radius;
        if (dx < -r || dx > r || dy < -r || dy > r || dz < -r || dz > r) return 0;
        int side = 2 * r + 1;
        int c = _cost[(dx + r) + (dz + r) * side + (dy + r) * side * side];
        return c >= _budget ? 0 : (_budget - c) / Unit;
    }

    /// <summary>Every cell where the sound is louder than the threshold, ordered by Y, then Z, then X.</summary>
    public IEnumerable<(Int3 Cell, double Loudness)> Cells(double threshold = 0)
    {
        int r = _radius, side = 2 * r + 1, i = 0;
        for (int dy = -r; dy <= r; dy++)
        for (int dz = -r; dz <= r; dz++)
        for (int dx = -r; dx <= r; dx++, i++)
        {
            int c = _cost[i];
            if (c >= _budget) continue;
            double loud = (_budget - c) / Unit;
            if (loud > threshold) yield return (new Int3(Source.X + dx, Source.Y + dy, Source.Z + dz), loud);
        }
    }

    /// <summary>
    /// Which of the listeners hear the sound louder than <paramref name="threshold"/>:
    /// their index in the list and what they hear, in the order given.
    /// </summary>
    public List<(int Index, double Loudness)> Hearers(IReadOnlyList<Int3> listenerCells, double threshold = 0)
    {
        var result = new List<(int, double)>();
        for (int i = 0; i < listenerCells.Count; i++)
        {
            double loud = At(listenerCells[i]);
            if (loud > threshold) result.Add((i, loud));
        }
        return result;
    }
}
