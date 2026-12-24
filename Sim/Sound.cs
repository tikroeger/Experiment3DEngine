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
    private const int Unit = 1000;
    // Rounded up, so that no path is ever shorter than the straight line.
    private const int DiagonalCost = 1415;

    private static readonly (int Dx, int Dy, int Dz)[] Steps = BuildSteps();

    private static (int, int, int)[] BuildSteps()
    {
        var list = new List<(int, int, int)>();
        for (int dy = -1; dy <= 1; dy++)
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            int n = Math.Abs(dx) + Math.Abs(dy) + Math.Abs(dz);
            if (n is 1 or 2) list.Add((dx, dy, dz));
        }
        return list.ToArray();
    }

    /// <summary>
    /// Spreads a sound from a cell and returns how loud it is everywhere it reaches.
    /// </summary>
    public static SoundField EmitSound(World world, Int3 source, double loudness, SoundSettings? settings = null) =>
        Run(world, source, loudness, settings ?? SoundSettings.Default, null);

    /// <summary>As the other overload, for a sound made at a continuous position.</summary>
    public static SoundField EmitSound(World world, Vec3d position, double loudness, SoundSettings? settings = null) =>
        EmitSound(world, position.Cell, loudness, settings);

    /// <summary>
    /// How loud a sound is for one listener; 0 if it is not heard. Cheaper than a
    /// full field because the search stops at the listener and ignores detours that
    /// could not reach them.
    /// </summary>
    public static double HearingAt(World world, Int3 source, double loudness, Int3 listenerCell, SoundSettings? settings = null) =>
        Run(world, source, loudness, settings ?? SoundSettings.Default, listenerCell).At(listenerCell);

    /// <summary>
    /// Which of the listeners hear a sound louder than <paramref name="threshold"/>:
    /// their index in <paramref name="listenerCells"/> and what they hear, in the order given.
    /// </summary>
    public static List<(int Index, double Loudness)> Hearers(
        World world, Int3 source, double loudness, IReadOnlyList<Int3> listenerCells,
        double threshold = 0, SoundSettings? settings = null) =>
        EmitSound(world, source, loudness, settings).Hearers(listenerCells, threshold);

    /// <summary>An entity's sound loss in cost units; anything that would overflow simply ends the path.</summary>
    private static int EntityLoss(double metres) =>
        metres <= 0 ? 0 : (int)Math.Min(Math.Round(metres * Unit), int.MaxValue / 4);

    private static SoundField Run(World world, Int3 source, double loudness, SoundSettings s, Int3? target)
    {
        int budget = loudness > 0 ? (int)Math.Min(Math.Floor(loudness * Unit), (double)int.MaxValue / 4) : 0;
        int radius = Math.Clamp((int)Math.Ceiling(loudness), 0, Math.Max(s.MaxRadius, 0));
        int side = 2 * radius + 1;
        var cost = new int[side * side * side];
        Array.Fill(cost, int.MaxValue);
        var field = new SoundField(source, radius, budget, cost);
        if (budget <= 0) return field;

        int wallLoss = (int)Math.Round(Math.Max(s.WallLoss, 0) * Unit);
        int floorLoss = (int)Math.Round(Math.Max(s.FloorLoss, 0) * Unit);
        var r = new CellReader(world);
        var queue = new PriorityQueue<int, int>();
        int start = radius + radius * side + radius * side * side;
        cost[start] = 0;
        queue.Enqueue(start, 0);

        int targetIndex = -1;
        if (target is { } t)
        {
            int tx = t.X - source.X, ty = t.Y - source.Y, tz = t.Z - source.Z;
            if (Math.Abs(tx) > radius || Math.Abs(ty) > radius || Math.Abs(tz) > radius) return field;
            targetIndex = (tx + radius) + (tz + radius) * side + (ty + radius) * side * side;
        }

        while (queue.TryDequeue(out int index, out int c))
        {
            if (c > cost[index]) continue; // stale queue entry
            if (index == targetIndex) break;
            int ox = index % side - radius, oz = index / side % side - radius, oy = index / (side * side) - radius;
            int x = source.X + ox, y = source.Y + oy, z = source.Z + oz;

            foreach (var (dx, dy, dz) in Steps)
            {
                int nox = ox + dx, noy = oy + dy, noz = oz + dz;
                if (nox < -radius || nox > radius || noy < -radius || noy > radius || noz < -radius || noz > radius) continue;
                int nx = x + dx, ny = y + dy, nz = z + dz;
                if (r.IsFullSolid(nx, ny, nz)) continue;

                int nc;
                if (dx != 0 && dy == 0 && dz == 0)
                    nc = c + Unit + (r.Face(dx > 0 ? nx : x, y, z, Axis.X) ? wallLoss : 0) + EntityLoss(r.EntityFaceLoss(dx > 0 ? nx : x, y, z, Axis.X));
                else if (dy != 0 && dx == 0 && dz == 0)
                    nc = c + Unit + (r.Face(x, dy > 0 ? ny : y, z, Axis.Y) ? floorLoss : 0) + EntityLoss(r.EntityFaceLoss(x, dy > 0 ? ny : y, z, Axis.Y));
                else if (dz != 0 && dx == 0 && dy == 0)
                    nc = c + Unit + (r.Face(x, y, dz > 0 ? nz : z, Axis.Z) ? wallLoss : 0) + EntityLoss(r.EntityFaceLoss(x, y, dz > 0 ? nz : z, Axis.Z));
                else
                {
                    int mask = (dx != 0 ? 1 : 0) | (dy != 0 ? 2 : 0) | (dz != 0 ? 4 : 0);
                    var corner = new Occlusion.Corner(dx, dy, dz, false, 0, 0, SolidOnly: true);
                    if (!Occlusion.CornerClear(ref r, x, y, z, mask, in corner)) continue;
                    nc = c + DiagonalCost;
                }
                if (r.HasEntities) nc += EntityLoss(r.EntityCellLoss(nx, ny, nz));
                if (nc >= budget) continue;

                if (target is { } goal)
                {
                    // Even a straight open line from here to the listener would use up the rest.
                    double gx = goal.X - nx, gy = goal.Y - ny, gz = goal.Z - nz;
                    if (nc + Math.Sqrt(gx * gx + gy * gy + gz * gz) * Unit >= budget) continue;
                }

                int ni = (nox + radius) + (noz + radius) * side + (noy + radius) * side * side;
                if (nc >= cost[ni]) continue;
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
