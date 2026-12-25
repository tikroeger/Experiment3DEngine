namespace Sim;

/// <summary>
/// The cells that bodies on the move are in. A body between two cells is in both. A claimed
/// cell cannot be walked into, built upon with entities or filled with snow, sand or water, as
/// if it were solid; the cells of the body itself also stop sight and sound, and its walls and
/// floors stop what thin walls stop. Navigation, perception, gas and heat ask through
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
    private readonly Parts _faces = new(), _halfBlocks = new(); // a half block by the bottom of its cell

    /// <summary>Faces with the materials of the parts of bodies that are on them.</summary>
    private sealed class Parts
    {
        private readonly Dictionary<FaceRef, ushort> _one = new();
        // Further ones on a face that is in _one already. Looked up by face, because large bodies side by side have
        // hundreds of faces in common; only the least of a face is ever asked for, so no order shows.
        private readonly Dictionary<FaceRef, List<ushort>> _more = new();

        public int Count => _one.Count;
        public IEnumerable<FaceRef> Faces => _one.Keys;
        public bool On(FaceRef face) => _one.ContainsKey(face);

        public void Add(FaceRef face, ushort material)
        {
            if (_one.TryAdd(face, material)) return;
            if (!_more.TryGetValue(face, out var others)) _more[face] = others = new List<ushort>(1);
            others.Add(material);
        }

        public void Remove(FaceRef face, ushort material)
        {
            if (!_more.TryGetValue(face, out var others)) { _one.Remove(face); return; }
            if (!others.Remove(material))
            {
                _one[face] = others[^1];
                others.RemoveAt(others.Count - 1);
            }
            if (others.Count == 0) _more.Remove(face);
        }

        /// <summary>What the part that conducts heat worst lets through, so that it does not matter in which order they came.</summary>
        public int HeatShare(FaceRef face, MaterialTable materials)
        {
            if (!_one.TryGetValue(face, out ushort one)) return int.MaxValue;
            int least = Share(one);
            if (_more.Count > 0 && _more.TryGetValue(face, out var others))
                foreach (ushort material in others) least = Math.Min(least, Share(material));
            return least;

            int Share(ushort id) => ThermalSim.ShareOf(materials[id].Conductivity, materials[id].Insulation);
        }
    }

    public bool Empty => _cells.Count == 0 && _opaque.Count == 0 && _faces.Count == 0;

    /// <summary>Id of the mover in the cell, 0 if there is none.</summary>
    public int OwnerOf(Int3 cell) => _cells.GetValueOrDefault(cell);
    public bool Opaque(Int3 cell) => _opaque.ContainsKey(cell);
    public bool Face(FaceRef face) => _faces.On(face);
    /// <summary>Is the bottom of the cell closed: by a floor of a body, or by a half block, which closes it at a stop too?</summary>
    public bool Floor(Int3 cell) => Closes(new FaceRef(cell, Axis.Y));
    /// <summary>Is the face closed for what flows: by a wall or floor of a body, or by a half block standing on it?</summary>
    public bool Closes(FaceRef face) => _faces.On(face) || _halfBlocks.On(face);
    /// <summary>All faces that <see cref="Closes"/> is true for, some of them perhaps twice. They are in <see cref="EntityStore.FacesIn"/>.</summary>
    public IEnumerable<FaceRef> Faces => _faces.Faces.Concat(_halfBlocks.Faces);
    /// <summary>The most heat that crosses the face, as <see cref="IWorldBlockers.FaceHeatShare"/>.</summary>
    public int HeatShare(FaceRef face, MaterialTable materials) => Math.Min(_faces.HeatShare(face, materials), _halfBlocks.HeatShare(face, materials));

    public void Take(Mover m)
    {
        store.NoteWayChange();
        foreach (var c in m.ClaimedCells)
        {
            if (_cells.TryAdd(c, m.Id)) continue;
            int other = _cells[c];
            _cells[c] = Math.Min(other, m.Id);
            _alsoIn.Add((c, Math.Max(other, m.Id)));
        }
        foreach (var c in m.ClaimedOpaque) _opaque[c] = _opaque.GetValueOrDefault(c) + 1;
        foreach (var (f, material) in m.ClaimedFaces) Add(_faces, f, material);
        foreach (var (c, material) in m.ClaimedHalfBlocks) Add(_halfBlocks, new FaceRef(c, Axis.Y), material);

        void Add(Parts to, FaceRef f, ushort material)
        {
            to.Add(f, material);
            store.NoteClaim(f, true);
        }
    }

    /// <summary>Undoes <see cref="Take"/>, with the lists as they were then.</summary>
    public void Release(Mover m)
    {
        store.NoteWayChange();
        foreach (var c in m.ClaimedCells)
        {
            if (_alsoIn.Remove((c, m.Id)) || !_cells.Remove(c)) continue;
            int next = int.MaxValue;
            foreach (var (cell, id) in _alsoIn) if (cell == c) next = Math.Min(next, id);
            if (next == int.MaxValue) continue;
            _alsoIn.Remove((c, next));
            _cells[c] = next;
        }
        foreach (var c in m.ClaimedOpaque)
        {
            if (_opaque.GetValueOrDefault(c) is var n && n > 1) _opaque[c] = n - 1;
            else _opaque.Remove(c);
        }
        foreach (var (f, material) in m.ClaimedFaces) Less(_faces, f, material);
        foreach (var (c, material) in m.ClaimedHalfBlocks) Less(_halfBlocks, new FaceRef(c, Axis.Y), material);

        void Less(Parts from, FaceRef f, ushort material)
        {
            from.Remove(f, material);
            store.NoteClaim(f, Closes(f));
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
        NoteWayChange();
        Entities.RefreshBlockers();
    }

    /// <summary>
    /// Goes up whenever structure is put somewhere. A mover looks ahead only from whole cells;
    /// in between it looks again if this has changed: something may stand where it is going.
    /// </summary>
    internal int BuiltVersion { get; private set; }

    /// <summary>Something else that no mover passes through was put somewhere: a belt.</summary>
    internal void NoteBuilt() => BuiltVersion++;
}

public sealed partial class EntityStore
{
    /// <summary>See <see cref="World.WayVersion"/>.</summary>
    internal void NoteWayChange() => _world.NoteWayChange();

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
            if (e.Def.Climb != null) NoteClimb(e, false);
            if (e.Def.Carries && e.Blocking) NoteOpened(e);
            if (e.Def.CanBlock) foreach (var c in CellsOf(e)) touched.Add(c);
            if (e.Placement == EntityPlacement.Cells) foreach (var c in CellsOf(e)) Drop(_byCell, c, e);
            else foreach (var f in FacesOf(e)) Drop(_byFace, f, e);
        }
        foreach (var e in things)
        {
            e.Cell += by;
            if (e.Placement == EntityPlacement.Cells) foreach (var c in CellsOf(e)) Add(_byCell, c, e);
            else foreach (var f in FacesOf(e)) Add(_byFace, f, e);
            if (e.Def.Climb != null) NoteClimb(e, true);
            if (e.Def.CanBlock) foreach (var c in CellsOf(e)) touched.Add(c);
        }
        foreach (var c in touched) _world.Tell(World.Event.Blocking, c);
        foreach (var e in things) _world.Tell(World.Event.Moved, e);
    }

    /// <summary>As <see cref="World.BuiltVersion"/>, for entities that block: put somewhere, or a door shut. Not when a mover carries one along: movers mind each other.</summary>
    internal int BlockingVersion { get; private set; }
}
