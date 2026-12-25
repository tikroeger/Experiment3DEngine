using System.Numerics;
using System.Runtime.InteropServices;

namespace Sim;

/// <summary>
/// A set of cells anywhere, whether their chunks exist or not, for sets that are filled and emptied
/// at every step: a bit per cell, 16 × 16 × 16 cells in a block. It is walked in the order of
/// <see cref="CellKey"/> (by Y, Z, X), for which only the blocks are sorted, and emptying it costs
/// what was in it, not what it once held. Blocks are used again.
/// </summary>
internal sealed class CellSet
{
    private const int RowCount = Chunk.Size * Chunk.Size;

    private sealed class Block
    {
        public Int3 Place;
        /// <summary>16 cells along X in a row; the row is <c>lz | ly &lt;&lt; Chunk.Bits</c>.</summary>
        public readonly ushort[] Rows = new ushort[RowCount];
    }

    /// <summary>Some cells of a row of 16 along X: bit 0 for the one with the lowest X.</summary>
    /// <param name="Place">The coordinate of the chunk they are in.</param>
    public readonly record struct Run(Int3 Place, ushort Row, ushort Cells);

    private readonly Dictionary<Int3, Block> _blocks = new();
    private readonly List<Block> _used = new();
    private readonly Stack<Block> _spare = new();
    private Block? _last;
    private Run[] _runs = new Run[64];

    public bool IsEmpty => _used.Count == 0;

    /// <summary>How many cells are in it. Counted when asked.</summary>
    public int Count
    {
        get
        {
            int count = 0;
            foreach (var block in _used)
                foreach (ulong four in MemoryMarshal.Cast<ushort, ulong>(block.Rows)) count += BitOperations.PopCount(four);
            return count;
        }
    }

    public void Add(Int3 p) => BlockOf(World.ChunkOf(p)).Rows[RowOf(p)] |= Bit(p);

    /// <summary>Adds the 16 cells of the row that a cell is in.</summary>
    public void AddRow(Int3 p) => BlockOf(World.ChunkOf(p)).Rows[RowOf(p)] = ushort.MaxValue;

    /// <summary>Adds a cell and its six neighbours.</summary>
    public void AddAround(Int3 p)
    {
        int lx = p.X & Chunk.Mask, ly = p.Y & Chunk.Mask, lz = p.Z & Chunk.Mask;
        if (lx is > 0 and < Chunk.Mask && ly is > 0 and < Chunk.Mask && lz is > 0 and < Chunk.Mask)
        {
            // All seven in one block, as mostly.
            var rows = BlockOf(World.ChunkOf(p)).Rows;
            int row = RowOf(p);
            ushort bit = Bit(p);
            rows[row] |= (ushort)(bit | bit << 1 | bit >> 1);
            rows[row - 1] |= bit;
            rows[row + 1] |= bit;
            rows[row - Chunk.Size] |= bit;
            rows[row + Chunk.Size] |= bit;
            return;
        }
        Add(p);
        Add(new Int3(p.X + 1, p.Y, p.Z));
        Add(new Int3(p.X - 1, p.Y, p.Z));
        Add(new Int3(p.X, p.Y + 1, p.Z));
        Add(new Int3(p.X, p.Y - 1, p.Z));
        Add(new Int3(p.X, p.Y, p.Z + 1));
        Add(new Int3(p.X, p.Y, p.Z - 1));
    }

    public bool Contains(Int3 p)
    {
        var place = World.ChunkOf(p);
        if (_last == null || _last.Place != place)
        {
            if (!_blocks.TryGetValue(place, out var block)) return false;
            _last = block;
        }
        return (_last.Rows[RowOf(p)] & Bit(p)) != 0;
    }

    public void Clear()
    {
        foreach (var block in _used)
        {
            Array.Clear(block.Rows);
            _spare.Push(block);
        }
        _used.Clear();
        _blocks.Clear();
        _last = null;
    }

    /// <summary>What is in it, row by row in the order of the cells' keys. Good until the next call.</summary>
    public ReadOnlySpan<Run> InOrder()
    {
        _used.Sort(ByPlace);
        int count = 0;
        // Layer by layer through all blocks of the same height, and in each layer row by row through those of the same Z.
        for (int from = 0, to; from < _used.Count; from = to)
        {
            to = from + 1;
            while (to < _used.Count && _used[to].Place.Y == _used[from].Place.Y) to++;
            for (int layer = 0; layer < RowCount; layer += Chunk.Size)
                for (int a = from, b; a < to; a = b)
                {
                    b = a + 1;
                    while (b < to && _used[b].Place.Z == _used[a].Place.Z) b++;
                    uint rows = 0; // those of this layer in which any of the blocks has something
                    for (int n = a; n < b; n++) rows |= CellRows.NonZero(_used[n].Rows, layer);
                    for (; rows != 0; rows &= rows - 1)
                    {
                        int row = layer + BitOperations.TrailingZeroCount(rows);
                        for (int n = a; n < b; n++)
                        {
                            if (_used[n].Rows[row] == 0) continue;
                            if (count == _runs.Length) Array.Resize(ref _runs, count * 2);
                            _runs[count++] = new Run(_used[n].Place, (ushort)row, _used[n].Rows[row]);
                        }
                    }
                }
        }
        return _runs.AsSpan(0, count);
    }

    /// <summary>The keys of all cells in their order, for saving.</summary>
    public long[] Keys()
    {
        var keys = new long[Count];
        int n = 0;
        bool sorted = true;
        foreach (var run in InOrder())
            for (uint cells = run.Cells; cells != 0; cells &= cells - 1)
            {
                keys[n] = CellKey.Pack(World.CellAt(run.Place, (run.Row << Chunk.Bits) + BitOperations.TrailingZeroCount(cells)));
                sorted &= n == 0 || keys[n - 1] <= keys[n];
                n++;
            }
        if (!sorted) Array.Sort(keys); // 2^20 cells from the middle a key is full, and the cells come in another order than their keys
        return keys;
    }

    private static int RowOf(Int3 p) => (p.Z & Chunk.Mask) | (p.Y & Chunk.Mask) << Chunk.Bits;

    private static ushort Bit(Int3 p) => (ushort)(1 << (p.X & Chunk.Mask));

    private Block BlockOf(Int3 place)
    {
        if (_last != null && _last.Place == place) return _last;
        if (!_blocks.TryGetValue(place, out var block))
        {
            if (!_spare.TryPop(out block)) block = new Block();
            block.Place = place;
            _blocks[place] = block;
            _used.Add(block);
        }
        return _last = block;
    }

    private static readonly Comparison<Block> ByPlace = static (a, b) =>
        a.Place.Y != b.Place.Y ? a.Place.Y.CompareTo(b.Place.Y) : a.Place.Z != b.Place.Z ? a.Place.Z.CompareTo(b.Place.Z) : a.Place.X.CompareTo(b.Place.X);
}
