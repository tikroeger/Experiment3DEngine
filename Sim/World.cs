namespace Sim;

/// <summary>
/// The cell world. All edits go through the Set* methods so that the affected
/// chunks are marked dirty for whoever consumes <see cref="TakeDirty"/>.
/// </summary>
public sealed class World
{
    private readonly Dictionary<Int3, Chunk> _chunks = new();
    private readonly HashSet<Int3> _dirty = new();

    public World(MaterialTable materials)
    {
        Materials = materials;
    }

    public MaterialTable Materials { get; }
    public IReadOnlyDictionary<Int3, Chunk> Chunks => _chunks;

    public static Int3 ChunkOf(Int3 p) => new(p.X >> Chunk.Bits, p.Y >> Chunk.Bits, p.Z >> Chunk.Bits);

    private static int LocalIndex(Int3 p) =>
        Chunk.Index(p.X & Chunk.Mask, p.Y & Chunk.Mask, p.Z & Chunk.Mask);

    // ---- reads ----

    public ushort GetSolid(Int3 p) =>
        _chunks.TryGetValue(ChunkOf(p), out var c) ? c.Solid[LocalIndex(p)] : MaterialTable.Air;

    public CellShape GetShape(Int3 p) =>
        _chunks.TryGetValue(ChunkOf(p), out var c) ? (CellShape)c.Shape[LocalIndex(p)] : CellShape.Full;

    public (ushort Mat, byte Amt) GetFill(Int3 p)
    {
        if (!_chunks.TryGetValue(ChunkOf(p), out var c)) return (MaterialTable.Air, 0);
        int i = LocalIndex(p);
        return (c.FillMat[i], c.FillAmt[i]);
    }

    public bool IsFullSolid(Int3 p)
    {
        if (!_chunks.TryGetValue(ChunkOf(p), out var c)) return false;
        int i = LocalIndex(p);
        return c.Solid[i] != MaterialTable.Air && c.Shape[i] == (byte)CellShape.Full;
    }

    public bool IsEmpty(Int3 p) => GetSolid(p) == MaterialTable.Air && GetFill(p).Amt == 0;

    // ---- edits ----

    /// <summary>Sets the structure of a cell. Material 0 removes it. A full solid displaces any fill.</summary>
    public void SetSolid(Int3 p, ushort mat, CellShape shape = CellShape.Full)
    {
        var c = GetOrCreateChunk(ChunkOf(p));
        int i = LocalIndex(p);
        c.Solid[i] = mat;
        c.Shape[i] = mat == MaterialTable.Air ? (byte)CellShape.Full : (byte)shape;
        if (mat != MaterialTable.Air && shape == CellShape.Full)
        {
            c.FillMat[i] = MaterialTable.Air;
            c.FillAmt[i] = 0;
        }
        MarkDirty(p);
    }

    /// <summary>Sets the fill of a cell. Ignored if the cell is a full solid.</summary>
    public void SetFill(Int3 p, ushort mat, byte amt)
    {
        var c = GetOrCreateChunk(ChunkOf(p));
        int i = LocalIndex(p);
        if (c.Solid[i] != MaterialTable.Air && c.Shape[i] == (byte)CellShape.Full) return;
        if (mat == MaterialTable.Air || amt == 0)
        {
            mat = MaterialTable.Air;
            amt = 0;
        }
        c.FillMat[i] = mat;
        c.FillAmt[i] = amt;
        MarkDirty(p);
    }

    /// <summary>Fills an inclusive box with a full solid (or clears it with material 0).</summary>
    public void SetSolidBox(Int3 min, Int3 max, ushort mat)
    {
        for (int y = min.Y; y <= max.Y; y++)
        for (int z = min.Z; z <= max.Z; z++)
        for (int x = min.X; x <= max.X; x++)
            SetSolid(new Int3(x, y, z), mat);
    }

    // ---- dirty tracking ----

    /// <summary>Returns the chunks changed since the last call and clears the set.</summary>
    public List<Int3> TakeDirty()
    {
        var list = new List<Int3>(_dirty);
        _dirty.Clear();
        return list;
    }

    public void MarkAllDirty()
    {
        foreach (var key in _chunks.Keys) _dirty.Add(key);
    }

    private void MarkDirty(Int3 p)
    {
        var cc = ChunkOf(p);
        _dirty.Add(cc);
        // A cell on a chunk border also changes which faces the neighbouring chunk shows.
        int lx = p.X & Chunk.Mask, ly = p.Y & Chunk.Mask, lz = p.Z & Chunk.Mask;
        if (lx == 0) MarkIfExists(new Int3(cc.X - 1, cc.Y, cc.Z));
        if (lx == Chunk.Mask) MarkIfExists(new Int3(cc.X + 1, cc.Y, cc.Z));
        if (ly == 0) MarkIfExists(new Int3(cc.X, cc.Y - 1, cc.Z));
        if (ly == Chunk.Mask) MarkIfExists(new Int3(cc.X, cc.Y + 1, cc.Z));
        if (lz == 0) MarkIfExists(new Int3(cc.X, cc.Y, cc.Z - 1));
        if (lz == Chunk.Mask) MarkIfExists(new Int3(cc.X, cc.Y, cc.Z + 1));
    }

    private void MarkIfExists(Int3 cc)
    {
        if (_chunks.ContainsKey(cc)) _dirty.Add(cc);
    }

    // ---- chunk access (used by save/load) ----

    internal Chunk GetOrCreateChunk(Int3 cc)
    {
        if (!_chunks.TryGetValue(cc, out var c))
        {
            c = new Chunk();
            _chunks[cc] = c;
        }
        return c;
    }

    /// <summary>Removes all chunks; the removed chunks are reported dirty so views can drop them.</summary>
    internal void Clear()
    {
        foreach (var key in _chunks.Keys) _dirty.Add(key);
        _chunks.Clear();
    }

    internal void MarkChunkDirty(Int3 cc) => _dirty.Add(cc);
}
