namespace Sim;

/// <summary>What became of an entity whose wall or floor went away.</summary>
public enum UnseatOutcome : byte
{
    /// <summary>It was fixed to what broke and is gone (through <see cref="EntityStore.Remove"/>): a door, a window, a wall lamp.</summary>
    Removed,
    /// <summary>It hung on what broke and can be carried: it now lies in a cell as an item.</summary>
    Dropped,
    /// <summary>It stood on what broke and came down to the next thing that carries it.</summary>
    Fell,
    /// <summary>It fell out of the world and was removed.</summary>
    Lost,
}

/// <param name="From">The cell it was in or on before.</param>
/// <param name="To">The cell it lies or stands in now; <paramref name="From"/> if it is gone.</param>
public readonly record struct EntityUnseatedEvent(Entity Entity, UnseatOutcome Outcome, Int3 From, Int3 To);

// What happens to doors, windows, lamps and furniture when the structure that holds them
// goes. Nothing floats: whenever a piece is broken or removed through StructureSim, whether
// support is on or not, the entities on and around it are looked at there and then.
//
//  - An entity mounted on one side of a face (a lamp, a switch, a painting) needs the thin
//    wall or floor on that face, or a full block behind it.
//  - An entity in an opening (a door, a window, a hatch) needs a frame: any piece touching
//    one of its faces, by a surface or an edge. For doors and windows what lies under their
//    lower edge does not count, so a door does not stay standing on its sill when the walls
//    have gone.
//  - A ladder on a wall also hangs on the piece above or below it that hangs or stands itself, and on the
//    side of a machine. Free standing it stands on the piece below; a piece of steep stairs leans on the floor
//    beside its head or its foot, or on the next piece there.
//  - An entity in cells (a chest, a machine, an item lying about) needs something under at
//    least one of its lowest cells: a full block, a half block or thin floor in the cell,
//    or another entity that blocks movement. Snow, sand and rubble do not carry it: debris
//    moves on, and what lay on it would be left hanging. It comes down through them.
//
// What has lost its hold is removed if it was mounted and cannot be carried, and otherwise
// comes down, at once, to the first place that carries it. What rested on it follows.
public sealed partial class StructureSim
{
    /// <summary>An entity lost the wall or floor that held it; raised after it was removed or moved.</summary>
    public event Action<EntityUnseatedEvent>? EntityUnseated;

    /// <summary>Entities that lost their hold so far (saved).</summary>
    public long EntitiesUnseated { get; private set; }

    /// <summary>
    /// Looks at the entities in, on and above a cell and lets go of those that nothing holds.
    /// For structure changed with the world's own setters instead of through this class.
    /// </summary>
    public void SettleEntities(Int3 cell)
    {
        if (_world.Entities.Count == 0) return;
        var work = new List<Entity>();
        AroundBlock(cell, work);
        work.AddRange(_world.Entities.At(cell));
        var unseated = new List<EntityUnseatedEvent>();
        int resets = _resets;
        _world.InOneGo(() => Settle(work, unseated));
        Announce(unseated, resets);
    }

    /// <summary>Lets go of what a piece held that has just gone. Part of the same change; the caller tells of it afterwards (<see cref="Announce"/>).</summary>
    private void SettleEntitiesAfter(Piece gone, List<EntityUnseatedEvent> unseated)
    {
        if (_world.Entities.Count == 0) return;
        var work = new List<Entity>();
        Around(gone, work);
        Settle(work, unseated);
    }

    /// <summary>What is mounted on faces and held by something, of all that is near some pieces; by id. For a part of the building that moves away: see <see cref="IsHeld"/>.</summary>
    internal List<Entity> HangingOn(IEnumerable<Piece> pieces)
    {
        var near = new List<Entity>();
        foreach (var piece in pieces) Around(piece, near);
        return near.Distinct().Where(e => e.Placement == EntityPlacement.Face && Held(e)).OrderBy(e => e.Id).ToList();
    }

    /// <summary>Does anything hold a thing that is mounted on a face, as the building is now?</summary>
    internal bool IsHeld(Entity e) => Held(e);

    /// <summary>Takes something off its wall as if that had gone: what can be carried comes down before it, anything else is lost.</summary>
    internal void LetGo(Entity e)
    {
        if (e.Def.Carriable && _world.Entities.PlaceInCells(e, Before(e))) return;
        _world.Entities.Remove(e);
    }

    /// <summary>The cell something mounted on a face comes down in.</summary>
    private Int3 Before(Entity e)
    {
        var other = new FaceRef(e.Cell, e.Axis).Opposite;
        var (cell, behind) = e.Side == FaceSide.Negative ? (other, e.Cell) : (e.Cell, other);
        return _world.IsFullSolid(cell) ? behind : cell;
    }

    /// <summary>What a piece may have held or borne: mounted on it, beside it or standing on it.</summary>
    private void Around(Piece gone, List<Entity> work)
    {
        var store = _world.Entities;
        var c = gone.Cell;
        if (!gone.IsFace)
        {
            AroundBlock(c, work);
            work.AddRange(store.At(c));
        }
        else
        {
            int axis = (int)gone.Axis;
            var n = Unit[axis];
            work.AddRange(store.OnFace(c, gone.Axis));
            for (int b = 0; b < 3; b++)
            {
                if (b == axis) continue;
                var v = Unit[b];
                work.AddRange(store.OnFace(c + v, gone.Axis));
                work.AddRange(store.OnFace(c - v, gone.Axis));
                work.AddRange(store.OnFace(c, (Axis)b));
                work.AddRange(store.OnFace(c - n, (Axis)b));
                work.AddRange(store.OnFace(c + v, (Axis)b));
                work.AddRange(store.OnFace(c - n + v, (Axis)b));
            }
            if (gone.Part == PiecePart.FaceY) work.AddRange(store.At(c));
        }
    }

    /// <summary>Everything mounted on a face that a block in the cell touches, and what stands on the block.</summary>
    private void AroundBlock(Int3 c, List<Entity> work)
    {
        var store = _world.Entities;
        for (int a = 0; a < 3; a++)
        {
            var u = Unit[a];
            work.AddRange(store.OnFace(c, (Axis)a));
            work.AddRange(store.OnFace(c + u, (Axis)a));
            for (int b = 0; b < 3; b++)
            {
                if (b == a) continue;
                var v = Unit[b];
                work.AddRange(store.OnFace(c - v, (Axis)a));
                work.AddRange(store.OnFace(c + v, (Axis)a));
                work.AddRange(store.OnFace(c + u - v, (Axis)a));
                work.AddRange(store.OnFace(c + u + v, (Axis)a));
            }
        }
        work.AddRange(store.At(c + Int3.Up));
    }

    private void Settle(List<Entity> work, List<EntityUnseatedEvent> unseated)
    {
        var store = _world.Entities;
        // In order of id, and each only once per round; what rested on a thing that went is added behind.
        work.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        var seen = new HashSet<int>();
        for (int i = 0; i < work.Count; i++)
        {
            var e = work[i];
            if (!e.Alive || !seen.Add(e.Id)) continue;
            if (e.Placement == EntityPlacement.Face)
            {
                if (Held(e)) continue;
                var from = e.Cell;
                if (e.Def.Climb != null)
                {
                    int listed = work.Count;
                    store.ClimbsAround(e.Def, from, work); // what held on to it
                    for (int k = listed; k < work.Count; k++) if (work[k] != e) seen.Remove(work[k].Id);
                }
                if (e.Def.Carriable && store.PlaceInCells(e, Before(e)))
                {
                    var to = Fall(e, work, seen);
                    Unseat(e, to == null ? UnseatOutcome.Lost : UnseatOutcome.Dropped, from, to ?? from);
                }
                else
                {
                    store.Remove(e);
                    Unseat(e, UnseatOutcome.Removed, from, from);
                }
            }
            else if (e.Placement == EntityPlacement.Cells && e.Def.Rolls == null) // what rolls falls by itself (RollSim)
            {
                var from = e.Cell;
                var to = Fall(e, work, seen);
                if (to == null) Unseat(e, UnseatOutcome.Lost, from, from);
                else if (to != from) Unseat(e, UnseatOutcome.Fell, from, to.Value);
            }
        }

        void Unseat(Entity e, UnseatOutcome outcome, Int3 from, Int3 to)
        {
            EntitiesUnseated++;
            unseated.Add(new EntityUnseatedEvent(e, outcome, from, to));
        }
    }

    /// <summary>Raises the events about what lost its hold, until a handler loads a file. False if one has, since <paramref name="resets"/>.</summary>
    private bool Announce(List<EntityUnseatedEvent> unseated, int resets)
    {
        foreach (var news in unseated)
        {
            if (_resets != resets) return false;
            using (_world.Telling()) EntityUnseated?.Invoke(news);
        }
        return _resets == resets;
    }

    private static bool LiesBelow(Piece piece, int bottom) =>
        piece.Part == PiecePart.FaceY ? piece.Cell.Y <= bottom : piece.Cell.Y < bottom;

    /// <summary>Does anything hold an entity that is mounted on a face?</summary>
    private bool Held(Entity e) => WouldHold(_world.Entities.FacesOf(e), e.Side, Under(e.Def, e.Cell.Y), null) || e.Def.Climb != null && _world.Entities.ClimbHangs(_world.Entities.FacesOf(e), e.Side, e, faces => WouldHold(faces, e.Side, e.Cell.Y, null));

    /// <summary>The level below which nothing holds something in an opening: a door hangs in its frame. But a railing stands on the floor.</summary>
    internal static int Under(EntityDef def, int cellY) => def.ReachOver ? int.MinValue : cellY;

    /// <summary>Would something hold a thing mounted on these faces? <paramref name="along"/>: pieces to be placed along with it.</summary>
    internal bool WouldHold(List<FaceRef> faces, FaceSide side, int bottom, Dictionary<Piece, (ushort Mat, bool Full)>? along)
    {
        _query.Along = along is { Count: > 0 } ? along : null;
        try { return Held(faces, side, bottom); }
        finally { _query.Along = null; }
    }

    private bool Held(List<FaceRef> faces, FaceSide side, int bottom)
    {
        foreach (var f in faces)
        {
            var place = Piece.Face(f.Cell, f.Axis);
            var s = _query;
            s.Begin(_world);
            if (Info(s, place).Mat != MaterialTable.Air) return true;
            if (side != FaceSide.Both)
            {
                if (Info(s, Piece.Block(side == FaceSide.Positive ? f.Opposite : f.Cell)) is { Mat: not MaterialTable.Air, Full: true }) return true;
                continue;
            }
            Neighbours(s, place, false);
            foreach (var near in s.Near)
                if (f.Axis == Axis.Y || !LiesBelow(near.Piece, bottom)) return true;
        }
        return false;
    }

    private bool Carried(Entity e, Int3 origin, List<Int3> cells)
    {
        cells.Clear();
        EntityStore.Feet(e.Def, origin, e.Rotation, cells);
        foreach (var c in cells)
        {
            if (_world.HasFloorIn(c)) return true;
            var below = c + Int3.Down;
            if (_world.IsFullSolid(below)) return true;
            if (_world.EntityDefs.AnyCarries && _world.Entities.CarriesOver(c)) return true;
            foreach (var other in _world.Entities.At(below))
                if (other != e && other.Def.BlocksMovement && !other.Def.FaceMounted) return true;
        }
        return e.Def.Climb != null && _world.Entities.ClimbHolds(e.Def, origin, e.Rotation, e);
    }

    /// <summary>
    /// Lets an entity in cells come down to where something carries it. Returns where it is
    /// now, or null if it fell out of the world and was removed.
    /// </summary>
    private Int3? Fall(Entity e, List<Entity> work, HashSet<int> seen)
    {
        var store = _world.Entities;
        var cells = new List<Int3>();
        var from = e.Cell;
        var at = from;
        bool lost = false;
        while (!Carried(e, at, cells))
        {
            var next = at + Int3.Down;
            if (next.Y < MaterialSim.KillY) { lost = true; break; }
            if (!store.CanPlaceInCells(e.Def, next, e.Rotation, e)) break; // wedged: it stays on what is in its way
            at = next;
        }
        if (!lost && at == from) return from;
        if (e.Def.Climb != null)
        {
            int listed = work.Count;
            store.ClimbsAround(e.Def, from, work); // what held on to it
            for (int i = listed; i < work.Count; i++) if (work[i] != e) seen.Remove(work[i].Id);
        }

        // What stood on it comes after it.
        cells.Clear();
        EntityStore.Footprint(e.Def, from, e.Rotation, cells);
        int top = from.Y + e.Size.Y - 1;
        foreach (var c in cells)
        {
            if (e.Def.Shape == null ? c.Y != top : cells.Contains(c + Int3.Up)) continue;
            foreach (var above in store.At(c + Int3.Up))
                if (above != e)
                {
                    seen.Remove(above.Id);
                    work.Add(above);
                }
        }
        if (lost)
        {
            store.Remove(e);
            return null;
        }
        store.PlaceInCells(e, at, e.Rotation);
        return at;
    }

    /// <summary>Is an entity where a piece would go: one in the cell of a block, or one in the opening a wall or floor would close?</summary>
    private bool EntityInTheWay(Piece piece)
    {
        var store = _world.Entities;
        if (store.Count == 0) return false;
        if (!piece.IsFace) return store.At(piece.Cell).Count > 0;
        foreach (var e in store.OnFace(piece.Cell, piece.Axis))
            if (e.Side == FaceSide.Both) return true;
        return store.RunsThroughShape(new FaceRef(piece.Cell, piece.Axis));
    }
}
