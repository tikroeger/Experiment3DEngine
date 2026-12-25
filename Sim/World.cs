namespace Sim;

/// <summary>
/// The cell world. All edits go through the Set* methods so that the affected
/// chunks are marked dirty for whoever consumes <see cref="TakeDirty"/>.
/// </summary>
public sealed partial class World
{
    private readonly Dictionary<Int3, Chunk> _chunks = new();
    private readonly Dictionary<Int3, DirtyKind> _dirty = new();

    public World(MaterialTable materials, EntityDefTable? entityDefs = null)
    {
        Materials = materials;
        EntityDefs = entityDefs ?? EntityDefTable.CreateDefault();
        Entities = new EntityStore(this);
        // A loaded file replaces the entities too: none, unless it brings an entity block.
        Reloaded += Entities.Clear;
        // Entities are a state block of the world's own (a few bytes while there are none).
        AttachState(EntityStore.StateKey, EntityStore.StateVersion, Entities.SaveState, Entities.PrepareState);
        // Zones, markers and routes likewise: a file says all of them, and none if it has no block.
        AttachPlaces();
    }

    public MaterialTable Materials { get; }

    /// <summary>The entity types of this world; games add their own.</summary>
    public EntityDefTable EntityDefs { get; }
    /// <summary>Everything in the world that is neither terrain nor a character: doors, items, machines.</summary>
    public EntityStore Entities { get; }
    /// <summary>
    /// What entities put in the way of movement, sight and sound. Null as long as no
    /// blocking entity is placed, so that such a world costs nothing extra to query.
    /// </summary>
    public IWorldBlockers? Blockers { get; internal set; }

    /// <summary>What it costs somebody, in cells of walking, to go into a cell, beyond the walking: known traps and <see cref="Simulation.WayCost"/>. Infinite: never. Null if there is neither.</summary>
    internal Func<Agent, Int3, float>? WayCost { get; set; }

    /// <summary>
    /// Raised for every cell whose content was changed through the Set* methods. What a step of
    /// the world changes (weather, heat, gas, fill, networks) is told when that step is complete,
    /// once per cell, so that a handler never sees, or saves, a world in the middle of a move.
    /// </summary>
    public event Action<Int3>? Changed;

    /// <summary>
    /// As <see cref="Changed"/>, but always at once and before it, for the engine's own bookkeeping.
    /// Handlers may only note the cell: no change to the world, no event, no call into a game.
    /// </summary>
    internal event Action<Int3>? ChangedNow;
    public IReadOnlyDictionary<Int3, Chunk> Chunks => _chunks;
    /// <summary><see cref="Chunks"/>, to go through without allocating.</summary>
    internal Dictionary<Int3, Chunk> ChunksByPlace => _chunks;

    public static Int3 ChunkOf(Int3 p) => new(p.X >> Chunk.Bits, p.Y >> Chunk.Bits, p.Z >> Chunk.Bits);

    internal static int LocalIndex(Int3 p) =>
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

    /// <summary>Material of the thin wall or floor on the low face of a cell along <paramref name="axis"/>; 0 = none.</summary>
    public ushort GetFace(Int3 p, Axis axis) =>
        _chunks.TryGetValue(ChunkOf(p), out var c) ? c.Faces(axis)[LocalIndex(p)] : MaterialTable.Air;

    /// <summary>True if a thin wall separates two horizontally adjacent cells (same Y, one step in X or Z).</summary>
    public bool WallBetween(Int3 a, Int3 b)
    {
        if (b.X != a.X) return GetFace(b.X > a.X ? b : a, Axis.X) != MaterialTable.Air;
        return GetFace(b.Z > a.Z ? b : a, Axis.Z) != MaterialTable.Air;
    }

    /// <summary>True if the cell holds neither structure nor fill. Thin faces do not count.</summary>
    public bool IsEmpty(Int3 p) => GetSolid(p) == MaterialTable.Air && GetFill(p).Amt == 0;

    // ---- edits ----

    /// <summary>Sets the structure of a cell. Material 0 removes it. A full solid displaces any fill.</summary>
    public void SetSolid(Int3 p, ushort mat, CellShape shape = CellShape.Full)
    {
        var c = GetOrCreateChunk(ChunkOf(p));
        int i = LocalIndex(p);
        byte form = mat == MaterialTable.Air ? (byte)CellShape.Full : (byte)shape;
        if (c.Solid[i] == mat && c.Shape[i] == form) return; // nothing changes, so nobody is told
        c.Solid[i] = mat;
        c.Shape[i] = form;
        if (mat != MaterialTable.Air && shape == CellShape.Full)
        {
            c.FillMat[i] = MaterialTable.Air;
            c.FillAmt[i] = 0;
            if (c.Gas != null) ClearGas(c, i);
        }
        MarkDirty(p);
        if (mat != MaterialTable.Air) BuiltVersion++;
        Tell(Event.Changed, p);
    }

    /// <summary>Sets the fill of a cell. Ignored if the cell is a full solid.</summary>
    public void SetFill(Int3 p, ushort mat, byte amt)
    {
        var c = GetOrCreateChunk(ChunkOf(p));
        int i = LocalIndex(p);
        if (c.Solid[i] != MaterialTable.Air && c.Shape[i] == (byte)CellShape.Full) return;
        if (mat != MaterialTable.Air && Materials[mat].Kind == MaterialKind.Gas) return; // gas lives in its own layer: AddGas
        if (mat == MaterialTable.Air || amt == 0)
        {
            mat = MaterialTable.Air;
            amt = 0;
        }
        if (c.FillMat[i] == mat && c.FillAmt[i] == amt) return;
        c.FillMat[i] = mat;
        c.FillAmt[i] = amt;
        MarkDirty(p, DirtyKind.Fill);
        Tell(Event.Changed, p);
    }

    /// <summary><see cref="SetFill"/> for a row of 16 cells along X, from the lowest of its chunk on, none of which is a full block. Tells of each cell that changes.</summary>
    internal void SetFillRow(Chunk c, Int3 first, ushort mat, byte amt)
    {
        if (amt == 0) mat = MaterialTable.Air;
        int at = LocalIndex(first);
        var mats = c.FillMat.AsSpan(at, Chunk.Size);
        var amounts = c.FillAmt.AsSpan(at, Chunk.Size);
        uint changed = 0;
        for (int x = 0; x < Chunk.Size; x++)
        {
            if (mats[x] == mat && amounts[x] == amt) continue;
            mats[x] = mat;
            amounts[x] = amt;
            changed |= 1u << x;
        }
        if (changed == 0) return;
        const uint low = 1, high = 1u << Chunk.Mask;
        if ((changed & low) != 0) MarkDirty(first, DirtyKind.Fill);
        if ((changed & ~(low | high)) != 0) MarkDirty(first + new Int3(1, 0, 0), DirtyKind.Fill);
        if ((changed & high) != 0) MarkDirty(first + new Int3(Chunk.Mask, 0, 0), DirtyKind.Fill);
        for (; changed != 0; changed &= changed - 1) Tell(Event.Changed, first + new Int3(System.Numerics.BitOperations.TrailingZeroCount(changed), 0, 0));
    }

    /// <summary>Sets or removes (material 0) the thin wall or floor on a cell's low face.</summary>
    public void SetFace(Int3 p, Axis axis, ushort mat)
    {
        ref ushort face = ref GetOrCreateChunk(ChunkOf(p)).Faces(axis)[LocalIndex(p)];
        if (face == mat) return; // nothing changes, so nobody is told
        face = mat;
        MarkDirty(p);
        if (mat != MaterialTable.Air) BuiltVersion++;
        if (!Tell(Event.Changed, p)) return;
        // A wall's far-end corner post is meshed by the next cell along the wall,
        // so that cell's chunk has to exist and be rebuilt too.
        if (axis == Axis.X) Touch(new Int3(p.X, p.Y, p.Z + 1));
        else if (axis == Axis.Z) Touch(new Int3(p.X + 1, p.Y, p.Z));
    }

    private void Touch(Int3 p)
    {
        GetOrCreateChunk(ChunkOf(p));
        MarkDirty(p);
    }

    /// <summary>Fills an inclusive box with a full solid (or clears it with material 0). <see cref="Changed"/> is raised once all of it is done.</summary>
    public void SetSolidBox(Int3 min, Int3 max, ushort mat)
    {
        BeginChange();
        try
        {
            for (int y = min.Y; y <= max.Y; y++)
            for (int z = min.Z; z <= max.Z; z++)
            for (int x = min.X; x <= max.X; x++)
                SetSolid(new Int3(x, y, z), mat);
        }
        finally { EndChange(); }
    }

    // ---- dirty tracking ----

    /// <summary>Returns the chunks changed since the last call and clears the set.</summary>
    public List<Int3> TakeDirty()
    {
        var list = new List<Int3>(_dirty.Keys);
        _dirty.Clear();
        return list;
    }

    /// <summary>
    /// Like <see cref="TakeDirty"/>, but also says what changed in each chunk, so a
    /// viewer that keeps structure and fill in separate meshes can rebuild only one.
    /// </summary>
    public List<(Int3 Chunk, DirtyKind Kind)> TakeDirtyKinds()
    {
        var list = new List<(Int3, DirtyKind)>(_dirty.Count);
        foreach (var (chunk, kind) in _dirty) list.Add((chunk, kind));
        _dirty.Clear();
        return list;
    }

    private void AddDirty(Int3 cc, DirtyKind kind)
    {
        _dirty.TryGetValue(cc, out var old);
        _dirty[cc] = old | kind;
    }

    public void MarkAllDirty()
    {
        foreach (var key in _chunks.Keys) AddDirty(key, DirtyKind.All);
    }

    private void MarkDirty(Int3 p, DirtyKind kind = DirtyKind.All)
    {
        var cc = ChunkOf(p);
        AddDirty(cc, kind);
        // A cell on a chunk border also changes the mesh of the neighbouring chunks
        // (hidden faces, smoothed fill corners), including diagonal ones.
        int lx = p.X & Chunk.Mask, ly = p.Y & Chunk.Mask, lz = p.Z & Chunk.Mask;
        if (lx is > 0 and < Chunk.Mask && ly is > 0 and < Chunk.Mask && lz is > 0 and < Chunk.Mask) return;
        for (int dy = -1; dy <= 1; dy++)
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            if (dx == 0 && dy == 0 && dz == 0) continue;
            if (!Touches(lx, dx) || !Touches(ly, dy) || !Touches(lz, dz)) continue;
            var n = new Int3(cc.X + dx, cc.Y + dy, cc.Z + dz);
            if (_chunks.ContainsKey(n)) AddDirty(n, kind);
        }

        static bool Touches(int local, int d) => d == 0 || (d < 0 ? local == 0 : local == Chunk.Mask);
    }

    // ---- chunk access (used by save/load) ----

    internal Chunk GetOrCreateChunk(Int3 cc)
    {
        if (!_chunks.TryGetValue(cc, out var c))
        {
            c = new Chunk { Place = cc };
            _chunks[cc] = c;
            if (_chunks.TryGetValue(new Int3(cc.X - 1, cc.Y, cc.Z), out var n)) (c.West, n.East) = (n, c);
            if (_chunks.TryGetValue(new Int3(cc.X + 1, cc.Y, cc.Z), out n)) (c.East, n.West) = (n, c);
            if (_chunks.TryGetValue(new Int3(cc.X, cc.Y - 1, cc.Z), out n)) (c.Below, n.Above) = (n, c);
            if (_chunks.TryGetValue(new Int3(cc.X, cc.Y + 1, cc.Z), out n)) (c.Above, n.Below) = (n, c);
            if (_chunks.TryGetValue(new Int3(cc.X, cc.Y, cc.Z - 1), out n)) (c.North, n.South) = (n, c);
            if (_chunks.TryGetValue(new Int3(cc.X, cc.Y, cc.Z + 1), out n)) (c.South, n.North) = (n, c);
        }
        return c;
    }

    /// <summary>How many <see cref="ActiveFront"/>s this world has had: the number of the next.</summary>
    internal int FrontCount;

    /// <summary>The chunk at a chunk coordinate, or null.</summary>
    internal Chunk? ChunkAt(Int3 cc) => _chunks.TryGetValue(cc, out var c) ? c : null;

    /// <summary>Removes all chunks; the removed chunks are reported dirty so views can drop them.</summary>
    internal void Clear()
    {
        foreach (var (key, chunk) in _chunks)
        {
            AddDirty(key, DirtyKind.All);
            // Whoever still holds one of them, such as a view that has not looked since, shall not hold them all.
            chunk.West = chunk.East = chunk.Below = chunk.Above = chunk.North = chunk.South = null;
        }
        _chunks.Clear();
        NoteWayChange();
        _thermalChunks = 0;
        _gasLayers = 0;
        _extentChunks = -1;
    }

    internal void MarkChunkDirty(Int3 cc) => AddDirty(cc, DirtyKind.All);
}
