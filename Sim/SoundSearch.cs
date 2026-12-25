namespace Sim;

/// <summary>
/// One sound and any number of listeners, asked one after the other. It answers exactly what
/// <see cref="Sound.EmitSound(World, Int3, double, SoundSettings?)"/> would say of the listener's
/// cell, but follows the sound only as far as the answers need: straight towards the listener where
/// the way is open, round the houses where it is not. What was followed for one listener serves the
/// next, so all of them together never cost more than spreading the sound everywhere once.
///
/// The listeners' handlers may change the world in between. The search notices
/// (<see cref="World.ObstacleVersion"/>) and starts again, so each listener hears the world as it is then.
/// Keeps its memory for the next sound.
/// </summary>
internal sealed class SoundSearch
{
    // A* with the length of the way through empty space as the estimate. It never exceeds the true cost,
    // and by no more than a step costs from one cell to the next, so a cell taken off the queue has its
    // final cost, whichever listener the search was heading for at the time.
    private int[] _cost = Array.Empty<int>(); // the least found so far; ~cost once it is final
    private readonly PriorityQueue<int, long> _open = new();
    /// <summary>Reached, but too far round for the present listener. The next one may need it.</summary>
    private readonly List<(int Index, int Cost)> _aside = new();
    private readonly List<(int Index, int Cost)> _reached = new();
    private readonly List<(int, long)> _next = new();

    private World? _world; // null: nothing begun
    private SoundSettings _settings = SoundSettings.Default;
    private Int3 _source;
    private double _loudness;
    private long _version;
    private int _radius, _side, _budget, _target;

    /// <summary>How many cells it has gone on from since it was made: what the answers cost.</summary>
    public long Followed { get; private set; }

    /// <summary>The next question is about a new sound, even if it looks the same as the last.</summary>
    public void Forget() => _world = null;

    /// <summary>How loud the sound is in the listener's cell; 0 if it is not heard there.</summary>
    public double At(World world, Int3 source, double loudness, Int3 ear, SoundSettings settings)
    {
        if (_world != world || _source != source || _loudness != loudness || _version != world.ObstacleVersion || _settings != settings)
            Begin(world, source, loudness, settings);
        long dx = (long)ear.X - source.X, dy = (long)ear.Y - source.Y, dz = (long)ear.Z - source.Z;
        if (_budget <= 0 || Math.Abs(dx) > _radius || Math.Abs(dy) > _radius || Math.Abs(dz) > _radius) return 0;
        int target = Index((int)dx, (int)dy, (int)dz);
        if (_cost[target] >= 0 && !Follow(target)) return 0;
        return (_budget - ~_cost[target]) / (double)Sound.Unit;
    }

    private int Index(int dx, int dy, int dz) => dx + _radius + (dz + _radius) * _side + (dy + _radius) * _side * _side;

    private void Begin(World world, Int3 source, double loudness, SoundSettings settings)
    {
        (_world, _source, _loudness, _settings, _version) = (world, source, loudness, settings, world.ObstacleVersion);
        (_budget, _radius) = Sound.Reach(loudness, settings);
        _side = 2 * _radius + 1;
        _target = -1;
        _open.Clear();
        _aside.Clear();
        if (_budget <= 0) return;
        int size = _side * _side * _side;
        if (_cost.Length < size) _cost = new int[size];
        Array.Fill(_cost, int.MaxValue, 0, size);
        int start = Index(0, 0, 0);
        _cost[start] = 0;
        _aside.Add((start, 0));
    }

    /// <summary>Goes on until the cost of the target is final. False if the sound does not get there.</summary>
    private bool Follow(int target)
    {
        int radius = _radius, side = _side, layer = side * side, budget = _budget;
        int tx = target % side, tz = target / side % side, ty = target / layer;
        var cost = _cost;
        var r = new CellReader(_world!);
        // Nothing gets into a full solid, so nobody need look for a way there.
        if (r.IsFullSolid(_source.X + tx - radius, _source.Y + ty - radius, _source.Z + tz - radius) && cost[target] != 0) return false;
        if (_target != target) HeadFor(target, tx, ty, tz);
        int wallLoss = Sound.Loss(_settings.WallLoss), floorLoss = Sound.Loss(_settings.FloorLoss);
        var steps = Sound.Steps;

        while (_open.TryDequeue(out int index, out long priority))
        {
            int c = CostIn(priority);
            if (cost[index] != c) continue; // a better way was found since, or it is done
            cost[index] = ~c;
            Followed++;
            int bx = index % side, bz = index / side % side, by = index / layer;
            int x = _source.X + bx - radius, y = _source.Y + by - radius, z = _source.Z + bz - radius;
            foreach (var step in steps)
            {
                int nx = bx + step.Dx, ny = by + step.Dy, nz = bz + step.Dz;
                if ((uint)nx >= (uint)side || (uint)ny >= (uint)side || (uint)nz >= (uint)side) continue;
                int ni = nx + nz * side + ny * layer, known = cost[ni];
                // Most neighbours are settled without a look at the world. (What is final is below 0.)
                if (c + step.Cost >= Math.Min(known, budget)) continue;
                int nc = Sound.CostOf(ref r, x, y, z, step, wallLoss, floorLoss);
                if (nc == int.MaxValue || (nc += c) >= Math.Min(known, budget)) continue;
                cost[ni] = nc;
                int whole = nc + Estimate(nx - tx, ny - ty, nz - tz);
                if (whole >= budget) _aside.Add((ni, nc));
                else _open.Enqueue(ni, Priority(whole, nc));
            }
            if (index == target) return true;
        }
        return false;
    }

    /// <summary>Puts what was reached so far in order for another listener.</summary>
    private void HeadFor(int target, int tx, int ty, int tz)
    {
        _target = target;
        _reached.Clear();
        foreach (var (index, priority) in _open.UnorderedItems)
            if (_cost[index] == CostIn(priority)) _reached.Add((index, CostIn(priority)));
        foreach (var one in _aside)
            if (_cost[one.Index] == one.Cost) _reached.Add(one);
        _open.Clear();
        _aside.Clear();
        _next.Clear();
        foreach (var (index, c) in _reached)
        {
            int whole = c + Estimate(index % _side - tx, index / (_side * _side) - ty, index / _side % _side - tz);
            if (whole >= _budget) _aside.Add((index, c));
            else _next.Add((index, Priority(whole, c)));
        }
        _open.EnqueueRange(_next);
    }

    /// <summary>The shortest whole way first; of equal ones the one that has got furthest.</summary>
    private static long Priority(int whole, int cost) => (long)whole << 32 | (uint)(int.MaxValue - cost);
    private static int CostIn(long priority) => int.MaxValue - (int)(uint)priority;

    /// <summary>What the way over such a distance costs where nothing is in it: as many diagonal steps as can be, the rest straight.</summary>
    private static int Estimate(int dx, int dy, int dz)
    {
        dx = Math.Abs(dx);
        dy = Math.Abs(dy);
        dz = Math.Abs(dz);
        int all = dx + dy + dz, most = Math.Max(dx, Math.Max(dy, dz));
        int diagonal = Math.Min(all - most, all / 2);
        return diagonal * Sound.DiagonalCost + (all - 2 * diagonal) * Sound.Unit;
    }
}
