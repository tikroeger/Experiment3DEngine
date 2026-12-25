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
internal sealed class MoverClaims(EntityStore store)
{
    // Two cabins side by side have the wall between them in common, so a place may be held more than
    // once, and is free only when nobody holds it any more. The cells go by the lowest id, which
    // like all of this depends on where the movers are and not on who came first.
    private readonly Dictionary<Int3, int> _cells = new();
    private readonly List<(Int3 Cell, int Mover)> _alsoIn = new();
    private readonly Dictionary<Int3, int> _opaque = new(); // how many hold it
    private readonly Dictionary<FaceRef, int> _faces = new();

    public bool Empty => _cells.Count == 0 && _opaque.Count == 0 && _faces.Count == 0;

    /// <summary>Id of the mover in the cell, 0 if there is none.</summary>
    public int OwnerOf(Int3 cell) => _cells.GetValueOrDefault(cell);
    public bool Opaque(Int3 cell) => _opaque.ContainsKey(cell);
    public bool Face(FaceRef face) => _faces.ContainsKey(face);
    public IEnumerable<FaceRef> Faces => _faces.Keys;

    public void Take(Mover m)
    {
        store.NoteObstacles();
        foreach (var c in m.ClaimedCells)
        {
            if (_cells.TryAdd(c, m.Id)) continue;
            int other = _cells[c];
            _cells[c] = Math.Min(other, m.Id);
            _alsoIn.Add((c, Math.Max(other, m.Id)));
        }
        foreach (var c in m.ClaimedOpaque) _opaque[c] = _opaque.GetValueOrDefault(c) + 1;
        foreach (var f in m.ClaimedFaces)
        {
            _faces[f] = _faces.GetValueOrDefault(f) + 1;
            store.NoteClaim(f, true);
        }
    }

    /// <summary>Undoes <see cref="Take"/>, with the lists as they were then.</summary>
    public void Release(Mover m)
    {
        store.NoteObstacles();
        foreach (var c in m.ClaimedCells)
        {
            if (_alsoIn.Remove((c, m.Id)) || !_cells.Remove(c)) continue;
            int next = int.MaxValue;
            foreach (var (cell, id) in _alsoIn) if (cell == c) next = Math.Min(next, id);
            if (next == int.MaxValue) continue;
            _alsoIn.Remove((c, next));
            _cells[c] = next;
        }
        foreach (var c in m.ClaimedOpaque) Less(_opaque, c);
        foreach (var f in m.ClaimedFaces)
        {
            Less(_faces, f);
            store.NoteClaim(f, _faces.ContainsKey(f));
        }

        static void Less<T>(Dictionary<T, int> held, T key) where T : notnull
        {
            if (held.GetValueOrDefault(key) is var n && n > 1) held[key] = n - 1;
            else held.Remove(key);
        }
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
        if (Claims is { } old)
            foreach (var f in old.Faces) Entities.NoteClaim(f, false);
        Claims = claims;
        ObstacleVersion++;
        Entities.RefreshBlockers();
    }

    /// <summary>
    /// Goes up whenever structure is put somewhere. A mover looks ahead only from whole cells;
    /// in between it looks again if this has changed: something may stand where it is going.
    /// </summary>
    internal int BuiltVersion { get; private set; }

    /// <summary>Something else that no mover passes through was put somewhere: a belt.</summary>
    internal void NoteBuilt() => BuiltVersion++;

    /// <summary>
    /// Goes up whenever anything changes that could be in the way of a sound: a cell, a wall, an
    /// entity that blocks, a body on the move. More often than need be, but never too seldom.
    /// </summary>
    internal long ObstacleVersion { get; set; }
}

public sealed partial class EntityStore
{
    internal void NoteObstacles() => _world.ObstacleVersion++;

    internal void RefreshBlockers() => _world.Blockers = _blocking > 0 || _world.Claims != null ? this : null;

    /// <summary>
    /// Moves placed entities one cell over, all at once. Only within a change of the world, of
    /// which it is one part: the engine's books hear of it when all of them are in place, the game when the change is done.
    /// </summary>
    internal void Hop(List<Entity> things, Int3 by)
    {
        var touched = new List<Int3>();
        foreach (var e in things)
        {
            if (e.Def.CanBlock) foreach (var c in CellsOf(e)) touched.Add(c);
            if (e.Placement == EntityPlacement.Cells) foreach (var c in CellsOf(e)) Drop(_byCell, c, e);
            else foreach (var f in FacesOf(e)) Drop(_byFace, f, e);
        }
        foreach (var e in things)
        {
            e.Cell += by;
            if (e.Placement == EntityPlacement.Cells) foreach (var c in CellsOf(e)) Add(_byCell, c, e);
            else foreach (var f in FacesOf(e)) Add(_byFace, f, e);
            if (e.Def.CanBlock) foreach (var c in CellsOf(e)) touched.Add(c);
        }
        foreach (var c in touched) _world.Tell(World.Event.Blocking, c);
        foreach (var e in things) _world.Tell(World.Event.Moved, e);
    }

    /// <summary>As <see cref="World.BuiltVersion"/>, for entities that block: put somewhere, or a door shut. Not when a mover carries one along: movers mind each other.</summary>
    internal int BlockingVersion { get; private set; }
}
