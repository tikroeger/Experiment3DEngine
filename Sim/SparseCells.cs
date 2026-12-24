namespace Sim;

/// <summary>Packs a cell coordinate into one number whose natural order is by Y, then Z, then X.</summary>
internal static class CellKey
{
    private const int Bias = 1 << 20;
    private const long Mask = (1L << 21) - 1;

    public static long Pack(Int3 p) =>
        ((long)(p.Y + Bias) << 42) | ((long)(p.Z + Bias) << 21) | (long)(p.X + Bias);

    public static Int3 Unpack(long key) =>
        new((int)(key & Mask) - Bias, (int)(key >> 42) - Bias, (int)((key >> 21) & Mask) - Bias);
}

/// <summary>Chunk lookup that remembers the last chunk, since successive lookups are mostly neighbours.</summary>
internal struct ChunkCursor
{
    private readonly World _world;
    private Int3 _cc;
    private Chunk? _chunk;

    public ChunkCursor(World world)
    {
        _world = world;
        _cc = default;
        _chunk = null;
    }

    /// <summary>The chunk holding a cell, or null if it does not exist.</summary>
    public Chunk? Find(Int3 p)
    {
        var cc = World.ChunkOf(p);
        if (_chunk != null && cc == _cc) return _chunk;
        if (!_world.Chunks.TryGetValue(cc, out var chunk)) return null;
        _cc = cc;
        _chunk = chunk;
        return chunk;
    }

    /// <summary>The chunk holding a cell, created if needed.</summary>
    public Chunk Require(Int3 p)
    {
        var cc = World.ChunkOf(p);
        if (_chunk != null && cc == _cc) return _chunk;
        _cc = cc;
        _chunk = _world.GetOrCreateChunk(cc);
        return _chunk;
    }

    public void Forget() => _chunk = null;
}

/// <summary>
/// The work list of a sparse cell simulation. A step looks at every queued cell and at the
/// pairs it forms with its +X, +Y and +Z neighbours, so a changed cell queues itself and its
/// three lower neighbours. Stamps stored in the chunks keep the list free of duplicates
/// without hashing, which is why a world can have only one thermal and one gas simulation.
/// </summary>
internal sealed class ActiveFront
{
    private readonly World _world;
    private readonly bool _gas;
    private ChunkCursor _cursor;
    private List<long> _pending = new();
    private List<long> _current = new();
    private int _gen = 1;

    public ActiveFront(World world, bool gas)
    {
        _world = world;
        _gas = gas;
        _cursor = new ChunkCursor(world);
    }

    public int Count => _pending.Count;

    private int[] Stamps(Chunk c) =>
        _gas ? c.GasStamp ??= new int[Chunk.Volume] : c.ThermalStamp ??= new int[Chunk.Volume];

    /// <summary>The chunk of a cell, created if missing; null beyond the world's extent, where nothing is simulated.</summary>
    public Chunk? ChunkFor(Int3 p) => _cursor.Find(p) ?? (_world.InExtent(p) ? _cursor.Require(p) : null);

    /// <summary>Queues one cell for the next step. False if it is beyond the world's extent.</summary>
    public bool Activate(Int3 p)
    {
        var chunk = ChunkFor(p);
        if (chunk == null) return false;
        var stamps = Stamps(chunk);
        int i = World.LocalIndex(p);
        if (stamps[i] >> 1 == _gen) return true;
        stamps[i] = _gen << 1;
        _pending.Add(CellKey.Pack(p));
        return true;
    }

    /// <summary>Queues a cell whose content changed, together with the cells that own its lower pairs.</summary>
    public void MarkChanged(Int3 p)
    {
        var chunk = ChunkFor(p);
        if (chunk == null) return;
        var stamps = Stamps(chunk);
        int i = World.LocalIndex(p);
        int done = (_gen << 1) | 1;
        if (stamps[i] == done) return;
        if (stamps[i] >> 1 != _gen) _pending.Add(CellKey.Pack(p));
        // Done with only if all three are queued: the world may grow before the next step, and then
        // one that was beyond its end has to be queued by the next change here. A list
        // that comes from a file has no marks and would do so.
        bool all = Activate(new Int3(p.X - 1, p.Y, p.Z)) & Activate(new Int3(p.X, p.Y - 1, p.Z)) & Activate(new Int3(p.X, p.Y, p.Z - 1));
        stamps[i] = all ? done : _gen << 1;
    }

    /// <summary>Returns the queued cells in a fixed order (by Y, Z, X) and starts a new queue.</summary>
    public List<long> Begin()
    {
        (_current, _pending) = (_pending, _current);
        _pending.Clear();
        _gen++;
        _current.Sort();
        return _current;
    }

    /// <summary>The queued cells in a fixed order, for saving.</summary>
    public long[] Snapshot()
    {
        var keys = _pending.ToArray();
        Array.Sort(keys);
        return keys;
    }

    /// <summary>Replaces the queue with a saved one.</summary>
    public void Restore(long[] keys)
    {
        Reset();
        foreach (long key in keys) Activate(CellKey.Unpack(key));
    }

    public static void Write(BinaryWriter w, long[] keys)
    {
        w.Write(keys.Length);
        foreach (long key in keys) w.Write(key);
    }

    public static long[] Read(BinaryReader r)
    {
        int count = r.ReadInt32();
        if (count < 0 || count > (r.BaseStream.Length - r.BaseStream.Position) / sizeof(long))
            throw new InvalidDataException("Cell list is longer than the data that holds it");
        var keys = new long[count];
        for (int i = 0; i < keys.Length; i++) keys[i] = r.ReadInt64();
        return keys;
    }

    /// <summary>Empties the queue, e.g. after the world was replaced.</summary>
    public void Reset()
    {
        _pending.Clear();
        _gen++;
        _cursor.Forget();
    }
}

internal static class PhaseMath
{
    /// <summary>
    /// Whole quanta to convert this step for a temperature excess given in
    /// 1/<see cref="World.TemperatureScale"/> °C. The fraction is turned into an extra quantum
    /// on some steps, chosen by a hash of cell and step, so the average rate is exact and the
    /// result repeatable.
    /// </summary>
    public static int Quanta(int excessUnits, int rate, Int3 c, long tick)
    {
        long budget = (long)excessUnits * rate;
        int quanta = (int)(budget >> 10);
        uint h = (uint)(c.X * 73856093) ^ (uint)(c.Y * 19349663) ^ (uint)(c.Z * 83492791) ^ (uint)(tick * 2654435761L);
        h ^= h >> 15;
        h *= 0x2C1B3C6D;
        h ^= h >> 12;
        if ((h & 1023) < (budget & 1023)) quanta++;
        return quanta;
    }
}
