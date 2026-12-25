using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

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
        if (_world.ChunkAt(cc) is not { } chunk) return null;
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

/// <summary>The queued cells of one chunk in one <see cref="ActiveFront"/>: a bit per cell, 16 cells along X in a row.</summary>
internal sealed class FrontCells(Chunk chunk)
{
    public const int Rows = Chunk.Size * Chunk.Size;

    public readonly Chunk Chunk = chunk;
    /// <summary>To be looked at in the next step.</summary>
    public ushort[] Pending = new ushort[Rows];
    /// <summary>Being looked at in this step.</summary>
    public ushort[] Current = new ushort[Rows];
    /// <summary>Changed since the last step, which has queued the cells below them too (<see cref="ActiveFront.MarkChanged(Int3)"/>).</summary>
    public readonly ushort[] Done = new ushort[Rows];
    /// <summary>In the list of chunks that have something pending.</summary>
    public bool Listed;
}

/// <summary>Some cells of a row of 16 along X that are to be looked at.</summary>
/// <param name="Row">Which row of the chunk: <c>lz | ly &lt;&lt; Chunk.Bits</c>. Its first cell has the index <c>Row &lt;&lt; Chunk.Bits</c>.</param>
/// <param name="Cells">Bit 0 for the cell with lx = 0.</param>
internal readonly record struct FrontRow(Chunk Chunk, ushort Row, ushort Cells);

/// <summary>
/// The work list of a sparse cell simulation. A step looks at every queued cell and at the
/// pairs it forms with its +X, +Y and +Z neighbours, so a changed cell queues itself and its
/// three lower neighbours. The list is kept as bits, chunk by chunk, so that queueing a cell
/// twice costs nothing and putting the list in order means sorting a few chunks, not all cells.
/// </summary>
internal sealed class ActiveFront
{
    private readonly World _world;
    private readonly int _slot;
    private ChunkCursor _cursor;
    private List<FrontCells> _pending = new();
    private List<FrontCells> _current = new();
    private FrontRow[] _rows = new FrontRow[64];
    private int _rowCount;

    /// <param name="gas">Says whose it is; every front keeps its own books.</param>
    public ActiveFront(World world, bool gas)
    {
        _world = world;
        _slot = world.FrontCount++;
        _cursor = new ChunkCursor(world);
    }

    /// <summary>Nothing is queued.</summary>
    public bool Empty => _pending.Count == 0;

    /// <summary>Number of queued cells. Counted when asked; <see cref="Empty"/> is quicker.</summary>
    public int Count
    {
        get
        {
            int count = 0;
            foreach (var cells in _pending)
                foreach (ulong four in MemoryMarshal.Cast<ushort, ulong>(cells.Pending)) count += BitOperations.PopCount(four);
            return count;
        }
    }

    /// <summary>The books of a chunk something is about to be queued in.</summary>
    private FrontCells CellsOf(Chunk chunk)
    {
        var cells = (uint)_slot < (uint)chunk.Fronts.Length ? chunk.Fronts[_slot] : null;
        if (cells is not { Listed: true }) cells = Enlist(chunk, cells);
        return cells;
    }

    private FrontCells Enlist(Chunk chunk, FrontCells? cells)
    {
        if (cells == null)
        {
            if (chunk.Fronts.Length <= _slot) Array.Resize(ref chunk.Fronts, Math.Max(_slot + 1, 2));
            chunk.Fronts[_slot] = cells = new FrontCells(chunk);
        }
        cells.Listed = true;
        _pending.Add(cells);
        return cells;
    }

    /// <summary>The chunk of a cell, created if missing; null beyond the world's extent, where nothing is simulated.</summary>
    public Chunk? ChunkFor(Int3 p) => _cursor.Find(p) ?? (_world.InExtent(p) ? _cursor.Require(p) : null);

    /// <summary>A chunk that is not there yet, created; null beyond the world's extent.</summary>
    private Chunk? Grow(Int3 cc) => _world.ChunkInExtent(cc) ? _world.GetOrCreateChunk(cc) : null;

    /// <summary>Queues one cell for the next step.</summary>
    public void Activate(Int3 p)
    {
        if (ChunkFor(p) is { } chunk) Activate(chunk, World.LocalIndex(p));
    }

    private void Activate(Chunk chunk, int i) => CellsOf(chunk).Pending[i >> Chunk.Bits] |= (ushort)(1 << (i & Chunk.Mask));

    /// <summary>Queues a cell whose content changed, together with the cells that own its lower pairs.</summary>
    public void MarkChanged(Int3 p)
    {
        if (ChunkFor(p) is { } chunk) MarkChanged(chunk, World.LocalIndex(p));
    }

    /// <summary><see cref="MarkChanged(Int3)"/> for the cell with an index in a chunk.</summary>
    public void MarkChanged(Chunk chunk, int i) => MarkRow(chunk, i >> Chunk.Bits, 1u << (i & Chunk.Mask));

    /// <summary>
    /// <see cref="MarkChanged(Int3)"/> for several cells of a row at once. Chunks missing below
    /// them are created: first the one in X, then in Y, then in Z. Where that could happen
    /// (<see cref="CouldGrow"/>) cells have to be marked one by one, in the order they change in,
    /// since the order in which chunks are created is part of what a save holds.
    /// </summary>
    public void MarkRow(Chunk chunk, int row, uint bits)
    {
        var cells = CellsOf(chunk);
        // Once done with, a cell is not looked at again before the next step.
        bits &= ~(uint)cells.Done[row];
        if (bits == 0) return;
        uint all = bits;
        var pending = cells.Pending;
        pending[row] |= (ushort)(bits | bits >> 1);
        if ((bits & 1) != 0)
        {
            if ((chunk.West ?? Grow(chunk.Place + new Int3(-1, 0, 0))) is { } west) Activate(west, (row << Chunk.Bits) + Chunk.Mask);
            else all &= ~1u;
        }
        if (row >= Chunk.Size) pending[row - Chunk.Size] |= (ushort)bits;
        else if ((chunk.Below ?? Grow(chunk.Place + Int3.Down)) is { } below)
            CellsOf(below).Pending[row + FrontCells.Rows - Chunk.Size] |= (ushort)bits;
        else all = 0;
        if ((row & Chunk.Mask) != 0) pending[row - 1] |= (ushort)bits;
        else if ((chunk.North ?? Grow(chunk.Place + new Int3(0, 0, -1))) is { } north)
            CellsOf(north).Pending[row + Chunk.Mask] |= (ushort)bits;
        else all = 0;
        // Done with only if all three lower neighbours are queued: the world may grow before the next
        // step, and then one that was beyond its end has to be queued by the next change here. A
        // list that comes from a file has no marks and would do so.
        cells.Done[row] |= (ushort)all;
    }

    /// <summary>
    /// Could something moving between these cells and their upper neighbours create a chunk: by
    /// going into it, or by queueing a cell in it? Rarely so, since a chunk is missing only once.
    /// </summary>
    public bool CouldGrow(Chunk chunk, int row, uint bits)
    {
        bool first = (bits & 1) != 0, last = (bits & 1 << Chunk.Mask) != 0;
        int ly = row >> Chunk.Bits, lz = row & Chunk.Mask;
        if (first && Missing(chunk, chunk.West, -1, 0, 0)) return true;
        if (last && Missing(chunk, chunk.East, 1, 0, 0)) return true;
        if (ly == 0)
        {
            if (Missing(chunk, chunk.Below, 0, -1, 0)) return true;
            if (last && chunk.East is { } east && Missing(east, east.Below, 0, -1, 0)) return true;
            if (lz == Chunk.Mask && chunk.South is { } south && Missing(south, south.Below, 0, -1, 0)) return true;
        }
        if (lz == 0)
        {
            if (Missing(chunk, chunk.North, 0, 0, -1)) return true;
            if (last && chunk.East is { } east && Missing(east, east.North, 0, 0, -1)) return true;
            if (ly == Chunk.Mask && chunk.Above is { } above && Missing(above, above.North, 0, 0, -1)) return true;
        }
        if (ly == Chunk.Mask)
        {
            if (Missing(chunk, chunk.Above, 0, 1, 0)) return true;
            if (first && chunk.Above is { } above && Missing(above, above.West, -1, 0, 0)) return true;
        }
        if (lz == Chunk.Mask)
        {
            if (Missing(chunk, chunk.South, 0, 0, 1)) return true;
            if (first && chunk.South is { } south && Missing(south, south.West, -1, 0, 0)) return true;
        }
        return false;
    }

    private bool Missing(Chunk from, Chunk? there, int dx, int dy, int dz) =>
        there == null && _world.ChunkInExtent(from.Place + new Int3(dx, dy, dz));

    /// <summary>
    /// Starts a new queue and returns the queued cells, row by row in a fixed order (by Y, Z, X).
    /// Good until the next call.
    /// </summary>
    public ReadOnlySpan<FrontRow> Begin()
    {
        (_current, _pending) = (_pending, _current);
        _pending.Clear();
        _rowCount = 0;
        foreach (var cells in _current)
        {
            (cells.Current, cells.Pending) = (cells.Pending, cells.Current);
            Array.Clear(cells.Pending);
            Array.Clear(cells.Done);
            cells.Listed = false;
        }
        _current.Sort(ByPlace);

        // Layer by layer through all chunks of the same height, and in each layer row by row
        // through those of the same Z: that is the order of the cells' keys.
        for (int from = 0, to; from < _current.Count; from = to)
        {
            to = from + 1;
            while (to < _current.Count && _current[to].Chunk.Place.Y == _current[from].Chunk.Place.Y) to++;
            for (int ly = 0; ly < Chunk.Size; ly++)
                for (int a = from, b; a < to; a = b)
                {
                    b = a + 1;
                    while (b < to && _current[b].Chunk.Place.Z == _current[a].Chunk.Place.Z) b++;
                    AddRows(a, b, ly << Chunk.Bits);
                }
        }
        return _rows.AsSpan(0, _rowCount);
    }

    private void AddRows(int a, int b, int layer)
    {
        uint used = 0; // the rows of this layer in which any of the chunks has something
        for (int n = a; n < b; n++) used |= CellRows.NonZero(_current[n].Current, layer);
        for (; used != 0; used &= used - 1)
        {
            int row = layer + BitOperations.TrailingZeroCount(used);
            for (int n = a; n < b; n++)
            {
                var cells = _current[n];
                if (cells.Current[row] == 0) continue;
                if (_rowCount == _rows.Length) Array.Resize(ref _rows, _rows.Length * 2);
                _rows[_rowCount++] = new FrontRow(cells.Chunk, (ushort)row, cells.Current[row]);
            }
        }
    }

    private static readonly Comparison<FrontCells> ByPlace = static (a, b) =>
    {
        Int3 p = a.Chunk.Place, q = b.Chunk.Place;
        return p.Y != q.Y ? p.Y.CompareTo(q.Y) : p.Z != q.Z ? p.Z.CompareTo(q.Z) : p.X.CompareTo(q.X);
    };

    /// <summary>The queued cells in a fixed order, for saving.</summary>
    public long[] Snapshot()
    {
        var keys = new long[Count];
        int n = 0;
        foreach (var cells in _pending)
            for (int row = 0; row < FrontCells.Rows; row++)
                for (uint bits = cells.Pending[row]; bits != 0; bits &= bits - 1)
                    keys[n++] = CellKey.Pack(World.CellAt(cells.Chunk.Place, (row << Chunk.Bits) + BitOperations.TrailingZeroCount(bits)));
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
        foreach (var cells in _pending)
        {
            Array.Clear(cells.Pending);
            Array.Clear(cells.Done);
            cells.Listed = false;
        }
        _pending.Clear();
        // Nor may what was looked at last keep the chunks of the old world alive.
        _current.Clear();
        Array.Clear(_rows); // all of it: a busier step before the last has left its rows behind
        _rowCount = 0;
        _cursor.Forget();
    }
}

/// <summary>What the 16 cells of a row are like, as bits (bit 0 for the first), for passes that go row by row.</summary>
internal static class CellRows
{
    /// <summary>Which of the 16 values from an index on are not 0.</summary>
    public static uint NonZero(ushort[] values, int first)
    {
        var cells = values.AsSpan(first, Chunk.Size);
        ref ushort at = ref MemoryMarshal.GetReference(cells);
        var low = Vector128.Equals(Vector128.LoadUnsafe(ref at), Vector128<ushort>.Zero);
        var high = Vector128.Equals(Vector128.LoadUnsafe(ref at, 8), Vector128<ushort>.Zero);
        return ~Vector128.Narrow(low, high).ExtractMostSignificantBits() & 0xFFFF;
    }

    /// <summary>Which of the 16 thin walls or floors from an index on shut the opening they are in: all but gratings.</summary>
    public static uint Closed(ushort[] faces, int first, MaterialTable materials)
    {
        uint there = NonZero(faces, first);
        if (!materials.AnyGrated) return there;
        for (uint left = there; left != 0; left &= left - 1)
        {
            int lx = BitOperations.TrailingZeroCount(left);
            if (!materials.Closes(faces[first + lx])) there &= ~(1u << lx);
        }
        return there;
    }

    /// <summary>Which of the 16 values from an index on are a certain one.</summary>
    public static uint Are(byte[] values, int first, byte value)
    {
        var cells = values.AsSpan(first, Chunk.Size);
        return Vector128.Equals(Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(cells)), Vector128.Create(value)).ExtractMostSignificantBits();
    }

    /// <summary>Which of some cells of a row are under the open sky; <see cref="World.IsExposedToSky"/> for all of them.</summary>
    public static uint Exposed(World world, Chunk chunk, int row, uint cells)
    {
        int ly = row >> Chunk.Bits, lz = row & Chunk.Mask, y = (chunk.Place.Y << Chunk.Bits) + ly;
        ref int cover = ref MemoryMarshal.GetReference(world.CoverOf(chunk).AsSpan(lz << Chunk.Bits, Chunk.Size));
        uint exposed = 0, unknown = 0;
        for (int four = 0; four < 4; four++)
        {
            var heights = Vector128.LoadUnsafe(ref cover, (nuint)(4 * four));
            exposed |= Vector128.LessThanOrEqual(heights, Vector128.Create(y)).ExtractMostSignificantBits() << 4 * four;
            unknown |= Vector128.Equals(heights, Vector128.Create(World.CoverUnknown)).ExtractMostSignificantBits() << 4 * four;
        }
        for (unknown &= cells; unknown != 0; unknown &= unknown - 1)
        {
            int lx = BitOperations.TrailingZeroCount(unknown);
            var c = new Int3((chunk.Place.X << Chunk.Bits) + lx, y, (chunk.Place.Z << Chunk.Bits) + lz);
            if (world.IsExposedToSky(c)) exposed |= 1u << lx;
        }
        return exposed & cells;
    }

    /// <summary>
    /// Which of some cells of a row have an entity (a door, a window) or a part of a moving body on the face
    /// to their upper neighbour along each axis. Asked only while there is something in the way at all (<see cref="World.Blockers"/>).
    /// </summary>
    /// <param name="above">The chunk of the row above, if it exists; <paramref name="south"/> likewise.</param>
    public static (uint X, uint Y, uint Z) Doors(World world, Chunk chunk, int row, uint cells, Chunk? above, Chunk? south)
    {
        var store = world.Entities;
        int rowAbove = (row + Chunk.Size) % FrontCells.Rows, rowSouth = (row & ~Chunk.Mask) | (row + 1 & Chunk.Mask);
        // One may be on a face of a chunk that is not there.
        uint x = (store.FacesIn(chunk)?.Row(Axis.X, row) ?? 0) >> 1;
        if ((cells & 1u << Chunk.Mask) != 0)
        {
            var east = chunk.East != null ? store.FacesIn(chunk.East) : store.FacesIn(chunk.Place + new Int3(1, 0, 0));
            if (east != null) x |= east.Row(Axis.X, row) << Chunk.Mask;
        }
        uint y = (above != null ? store.FacesIn(above) : store.FacesIn(chunk.Place + Int3.Up))?.Row(Axis.Y, rowAbove) ?? 0;
        uint z = (south != null ? store.FacesIn(south) : store.FacesIn(chunk.Place + new Int3(0, 0, 1)))?.Row(Axis.Z, rowSouth) ?? 0;
        return (x & cells, y & cells, z & cells);
    }

    /// <summary>Which cells of the row are full solids.</summary>
    public static uint FullSolid(Chunk chunk, int first)
    {
        uint solid = NonZero(chunk.Solid, first);
        return solid == 0 ? 0 : solid & Are(chunk.Shape, first, (byte)CellShape.Full);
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
