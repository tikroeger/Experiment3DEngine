namespace Sim;

/// <summary>
/// The cells that bodies on the move are in. A body between two cells is in both. A claimed
/// cell cannot be walked into, built upon with entities or filled with snow, sand or water, as
/// if it were solid; the cells of the body itself also stop sight and sound, and its walls and
/// floors stop what thin walls stop. Navigation, perception and gas ask through
/// <see cref="World.Blockers"/>, the material simulation through <see cref="World.ClaimedByMover"/>.
///
/// Follows entirely from where the movers are and is not saved. Null in <see cref="World"/>
/// while nothing moves, so that a world at rest costs nothing extra to query.
/// </summary>
internal sealed class MoverClaims
{
    private readonly Dictionary<Int3, int> _cells = new();
    private readonly Dictionary<Int3, int> _opaque = new();
    private readonly Dictionary<FaceRef, int> _faces = new();

    public bool Empty => _cells.Count == 0 && _opaque.Count == 0 && _faces.Count == 0;

    /// <summary>Id of the mover in the cell, 0 if there is none.</summary>
    public int OwnerOf(Int3 cell) => _cells.GetValueOrDefault(cell);
    public bool Opaque(Int3 cell) => _opaque.ContainsKey(cell);
    public bool Face(FaceRef face) => _faces.ContainsKey(face);

    public void Take(Mover m)
    {
        foreach (var c in m.ClaimedCells) _cells.TryAdd(c, m.Id);
        foreach (var c in m.ClaimedOpaque) _opaque.TryAdd(c, m.Id);
        foreach (var f in m.ClaimedFaces) _faces.TryAdd(f, m.Id);
    }

    public void Release(Mover m)
    {
        foreach (var c in m.ClaimedCells) if (_cells.TryGetValue(c, out int id) && id == m.Id) _cells.Remove(c);
        foreach (var c in m.ClaimedOpaque) if (_opaque.TryGetValue(c, out int id) && id == m.Id) _opaque.Remove(c);
        foreach (var f in m.ClaimedFaces) if (_faces.TryGetValue(f, out int id) && id == m.Id) _faces.Remove(f);
    }
}

public sealed partial class World
{
    /// <summary>What bodies on the move are in the way of; null while none is.</summary>
    internal MoverClaims? Claims { get; private set; }

    /// <summary>Is a moving body in the cell? See <see cref="MoverClaims"/>.</summary>
    public bool ClaimedByMover(Int3 cell) => Claims != null && Claims.OwnerOf(cell) != 0;

    internal void SetClaims(MoverClaims? claims)
    {
        Claims = claims;
        Entities.RefreshBlockers();
    }

    // Writes that say nothing until all of a body has been written, so that a handler of
    // Changed (which may save) never sees half a lift. Changed is raised afterwards.

    internal void PutSolidQuietly(Int3 p, ushort mat, CellShape shape)
    {
        var c = GetOrCreateChunk(ChunkOf(p));
        int i = LocalIndex(p);
        c.Solid[i] = mat;
        c.Shape[i] = mat == MaterialTable.Air ? (byte)CellShape.Full : (byte)shape;
        if (mat != MaterialTable.Air && shape == CellShape.Full && c.Gas != null) ClearGas(c, i);
        MarkDirty(p);
    }

    internal void PutFaceQuietly(Int3 p, Axis axis, ushort mat)
    {
        GetOrCreateChunk(ChunkOf(p)).Faces(axis)[LocalIndex(p)] = mat;
        MarkDirty(p);
        if (axis == Axis.X) Touch(new Int3(p.X, p.Y, p.Z + 1));
        else if (axis == Axis.Z) Touch(new Int3(p.X + 1, p.Y, p.Z));
    }

    internal void PutFillQuietly(Int3 p, ushort mat, int amt)
    {
        var c = GetOrCreateChunk(ChunkOf(p));
        int i = LocalIndex(p);
        c.FillMat[i] = amt == 0 ? MaterialTable.Air : mat;
        c.FillAmt[i] = (byte)amt;
        MarkDirty(p, DirtyKind.Fill);
    }

    internal void AnnounceChanged(Int3 p) => Tell(p);
}

public sealed partial class EntityStore
{
    internal void RefreshBlockers() => _world.Blockers = _blocking > 0 || _world.Claims != null ? this : null;

    /// <summary>
    /// Moves placed entities one cell over, all at once and without raising anything; the cells
    /// where something that blocks was or is are added to <paramref name="touched"/>.
    /// </summary>
    internal void HopQuietly(List<Entity> things, Int3 by, Queue<Int3> touched)
    {
        foreach (var e in things)
        {
            if (e.Def.CanBlock) foreach (var c in CellsOf(e)) touched.Enqueue(c);
            if (e.Placement == EntityPlacement.Cells) foreach (var c in CellsOf(e)) Drop(_byCell, c, e);
            else foreach (var f in FacesOf(e)) Drop(_byFace, f, e);
        }
        foreach (var e in things)
        {
            e.Cell += by;
            if (e.Placement == EntityPlacement.Cells) foreach (var c in CellsOf(e)) Add(_byCell, c, e);
            else foreach (var f in FacesOf(e)) Add(_byFace, f, e);
            if (e.Def.CanBlock) foreach (var c in CellsOf(e)) touched.Enqueue(c);
        }
    }

    internal void AnnounceMoved(Entity e) => Moved?.Invoke(e);
    internal void AnnounceBlocking(Int3 c) => BlockingChanged?.Invoke(c);
}
