using System.Runtime.CompilerServices;

namespace Sim;

/// <summary>
/// Tells a viewer which chunk meshes to rebuild. The world reports the chunks a changed
/// cell touches; meshes also depend on cells a little further away (stairs and rounded
/// edges on their neighbours, the soft fill surface on several columns), and this adds
/// the chunks within that reach. Moving fill never asks for a structure mesh. The same goes
/// for what a viewer hides: <see cref="Recut"/> adds the meshes a changed cutaway reaches.
/// <para>
/// Only one consumer may take the changes of a world: <see cref="Take"/> empties the world's
/// own report, so a second consumer would silently miss whatever the first one took. Creating a
/// second tracker for a world therefore throws until the first one is disposed. Several views of
/// one world have to share a tracker and pass on what it returns.
/// </para>
/// </summary>
public sealed class MeshTracker : IDisposable
{
    /// <summary>The tracker in use for each world. Holds neither worlds nor trackers alive.</summary>
    private static readonly ConditionalWeakTable<World, MeshTracker> Live = new();

    private readonly World _world;
    private bool _disposed;
    private readonly Dictionary<Int3, DirtyKind> _pending = new();
    /// <summary>Changed cells near a chunk border. Whether structure changed there is known once the world reports.</summary>
    private readonly HashSet<Int3> _nearBorder = new();

    /// <exception cref="InvalidOperationException">The world already has a tracker that was not disposed.</exception>
    public MeshTracker(World world)
    {
        if (!Live.TryAdd(world, this))
            throw new InvalidOperationException(
                "This world already has a MeshTracker. Only one may take its changes: share that one, or dispose it first.");
        _world = world;
        _world.Changed += OnCellChanged;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _world.Changed -= OnCellChanged;
        Live.Remove(_world);
    }

    private void OnCellChanged(Int3 p)
    {
        Add(p, ChunkMesher.ReachSide, ChunkMesher.ReachUp, ChunkMesher.ReachDown, DirtyKind.Fill);
        const int reach = ChunkMesher.StructureReach;
        if (NearBorder(p.X) || NearBorder(p.Y) || NearBorder(p.Z)) _nearBorder.Add(p);

        static bool NearBorder(int v) => (v & Chunk.Mask) is < reach or > Chunk.Mask - reach;
    }

    /// <summary>
    /// Returns what has to be rebuilt since the last call: world changes and changed cuts. This takes the world's own report
    /// (<see cref="World.TakeDirtyKinds"/>), so nothing else should.
    /// </summary>
    public IReadOnlyList<(Int3 Chunk, DirtyKind Kind)> Take()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var reported = _world.TakeDirtyKinds();
        var structure = new HashSet<Int3>();
        foreach (var (cc, kind) in reported)
        {
            Add(cc, kind);
            if ((kind & DirtyKind.Structure) != 0) structure.Add(cc);
        }
        if (structure.Count > 0)
        {
            const int reach = ChunkMesher.StructureReach;
            foreach (var p in _nearBorder)
                if (structure.Contains(World.ChunkOf(p))) Add(p, reach, reach, reach, DirtyKind.Structure);
        }
        _nearBorder.Clear();

        var result = new List<(Int3, DirtyKind)>(_pending.Count);
        foreach (var (cc, kind) in _pending) result.Add((cc, kind));
        _pending.Clear();
        return result;
    }

    /// <summary>
    /// Asks for the meshes that look different when the cut changes, to be returned by the next
    /// <see cref="Take"/>. False if there are none.
    /// </summary>
    public bool Recut(in Cutaway from, in Cutaway to)
    {
        if (from == to) return false;
        bool any = false;
        foreach (var cc in _world.Chunks.Keys)
        {
            var kind = AffectedBy(cc, from, to);
            if (kind == DirtyKind.None) continue;
            Add(cc, kind);
            any = true;
        }
        return any;
    }

    /// <summary>
    /// The meshes of a chunk that a changed cut reaches: those near a column that is cut at
    /// another level than before, at the heights where something appears or disappears.
    /// </summary>
    private DirtyKind AffectedBy(Int3 cc, in Cutaway from, in Cutaway to)
    {
        const int side = ChunkMesher.CutReachSide > ChunkMesher.ReachSide ? ChunkMesher.CutReachSide : ChunkMesher.ReachSide;
        int bottom = cc.Y << Chunk.Bits, top = bottom + Chunk.Mask;
        int minX = (cc.X << Chunk.Bits) - side, maxX = minX + Chunk.Mask + 2 * side;
        int minZ = (cc.Z << Chunk.Bits) - side, maxZ = minZ + Chunk.Mask + 2 * side;
        Cutaway a = from.Within(minX, minZ, maxX, maxZ), b = to.Within(minX, minZ, maxX, maxZ);
        if (a == b) return DirtyKind.None;

        var kind = DirtyKind.None;
        for (int z = minZ; z <= maxZ && kind != DirtyKind.All; z++)
        for (int x = minX; x <= maxX && kind != DirtyKind.All; x++)
        {
            int cutA = a.LevelAt(x, z), cutB = b.LevelAt(x, z);
            if (cutA != cutB)
            {
                // Cells from the lower up to below the higher level.
                long low = Math.Min(cutA, cutB), high = Math.Max(cutA, cutB) - 1L;
                if (top >= low - ChunkMesher.ReachUp && bottom <= high + ChunkMesher.ReachDown) kind |= DirtyKind.Fill;
                if (top >= low - ChunkMesher.CutReachY && bottom <= high + ChunkMesher.CutReachY) kind |= DirtyKind.Structure;
            }
            Wall(Axis.X);
            Wall(Axis.Z);

            void Wall(Axis axis)
            {
                int wallA = a.WallLevelAt(x, z, axis), wallB = b.WallLevelAt(x, z, axis);
                if (wallA == wallB) return;
                // The wall at the level itself is lowered, those above it are hidden. Where none is built nothing changes:
                // a building of solid blocks looks the same from every side.
                int low = Math.Max(Math.Min(wallA, wallB), bottom - ChunkMesher.CutReachY);
                int high = Math.Min(Math.Max(wallA, wallB), top + ChunkMesher.CutReachY);
                for (int y = low; y <= high && (kind & DirtyKind.Structure) == 0; y++)
                    if (_world.GetFace(new Int3(x, y, z), axis) != MaterialTable.Air) kind |= DirtyKind.Structure;
            }
        }
        return kind;
    }

    /// <summary>Marks the chunks holding any mesh cell that looks at <paramref name="p"/>.</summary>
    /// <param name="up">How far up a mesh cell looks, so how far below the change it may be.</param>
    /// <param name="down">How far down a mesh cell looks.</param>
    private void Add(Int3 p, int side, int up, int down, DirtyKind kind)
    {
        var min = World.ChunkOf(new Int3(p.X - side, p.Y - up, p.Z - side));
        var max = World.ChunkOf(new Int3(p.X + side, p.Y + down, p.Z + side));
        for (int y = min.Y; y <= max.Y; y++)
        for (int z = min.Z; z <= max.Z; z++)
        for (int x = min.X; x <= max.X; x++)
        {
            var cc = new Int3(x, y, z);
            if (_world.Chunks.ContainsKey(cc)) Add(cc, kind);
        }
    }

    private void Add(Int3 cc, DirtyKind kind) => _pending[cc] = _pending.GetValueOrDefault(cc) | kind;
}
