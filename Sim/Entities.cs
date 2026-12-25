namespace Sim;

/// <summary>Where an entity is.</summary>
public enum EntityPlacement : byte
{
    /// <summary>Nowhere: just created, or taken out of the world for the moment.</summary>
    None,
    /// <summary>Occupying cells of the world.</summary>
    Cells,
    /// <summary>On a face between cells, like a thin wall.</summary>
    Face,
    /// <summary>Carried by an agent.</summary>
    Held,
    /// <summary>Inside a container entity.</summary>
    Contained,
}

/// <summary>Which side of its face an entity is on. Faces are the low faces of cells, as for thin walls.</summary>
public enum FaceSide : byte
{
    /// <summary>In the opening itself, reachable from both sides: doors, windows, bars.</summary>
    Both,
    /// <summary>On the side of the neighbouring cell with the lower coordinate (below, for a floor face).</summary>
    Negative,
    /// <summary>On the side of the cell that owns the face (above, for a floor face).</summary>
    Positive,
}

/// <summary>The low face of a cell along an axis: the same addressing as <see cref="World.GetFace"/>.</summary>
public readonly record struct FaceRef(Int3 Cell, Axis Axis)
{
    /// <summary>The face between two cells that are one orthogonal step apart.</summary>
    public static FaceRef Between(Int3 a, Int3 b)
    {
        if (a.X != b.X) return new(a.X > b.X ? a : b, Axis.X);
        if (a.Y != b.Y) return new(a.Y > b.Y ? a : b, Axis.Y);
        return new(a.Z > b.Z ? a : b, Axis.Z);
    }

    /// <summary>The cell on the other side of the face from <see cref="Cell"/>.</summary>
    public Int3 Opposite => Axis switch
    {
        Axis.X => new(Cell.X - 1, Cell.Y, Cell.Z),
        Axis.Y => new(Cell.X, Cell.Y - 1, Cell.Z),
        _ => new(Cell.X, Cell.Y, Cell.Z - 1),
    };
}

/// <summary>
/// A thing in the world that is not terrain and not a character: a door, an item, a
/// machine. What it is comes from its <see cref="Def"/>; where it is and what state it
/// is in belong to the instance. Created and moved only through the <see cref="EntityStore"/>.
/// </summary>
public sealed class Entity
{
    internal readonly SortedDictionary<string, EntityValue> StateBag = new(StringComparer.Ordinal);
    internal EntityStore? Store;
    /// <summary>Set while the entity is being removed: nothing goes into it any more.</summary>
    internal bool Removing;

    internal Entity(int id, EntityDef def)
    {
        Id = id;
        Def = def;
    }

    /// <summary>Unique within its world, never reused, kept across save and load.</summary>
    public int Id { get; }
    public EntityDef Def { get; }

    /// <summary>False once the entity was removed from its world (or the world was reloaded).</summary>
    public bool Alive => Store != null;

    public EntityPlacement Placement { get; internal set; }
    /// <summary>In cells: the lowest corner of the footprint. On a face: the cell owning the first face.</summary>
    public Int3 Cell { get; internal set; }
    /// <summary>Quarter turns around Y, 0–3. Odd values swap the X and Z extent of the footprint.</summary>
    public int Rotation { get; internal set; }
    public Axis Axis { get; internal set; }
    public FaceSide Side { get; internal set; }
    /// <summary>Id of the agent carrying it (<see cref="EntityPlacement.Held"/>) or of the container it is in; -1 otherwise.</summary>
    public int HolderId { get; internal set; } = -1;

    /// <summary>Per-instance state, ordered by name.</summary>
    public IReadOnlyDictionary<string, EntityValue> State => StateBag;

    /// <summary>A value from the state or, if not set there, from the type's properties.</summary>
    public EntityValue Get(string key)
    {
        if (StateBag.TryGetValue(key, out var v)) return v;
        return Def.Properties.TryGetValue(key, out v) ? v : default;
    }

    /// <summary>Sets a state value; the default value (kind None) removes it.</summary>
    public void Set(string key, EntityValue value)
    {
        if (Store != null) Store.SetState(this, key, value);
        else if (value.Kind == EntityValueKind.None) StateBag.Remove(key);
        else StateBag[key] = value;
    }

    public bool IsOpen => Get(StateKeys.Open).AsBool;
    public bool IsLocked => Get(StateKeys.Locked).AsBool;
    public bool IsOn => Get(StateKeys.On).AsBool;

    /// <summary>In the way right now, as far as its type's blocking flags go: false for an open door.</summary>
    public bool Blocking => !(Def.PassableWhenOpen && IsOpen);

    /// <summary>Extent in cells as placed: the type's size, turned by <see cref="Rotation"/>.</summary>
    public Int3 Size => EntityStore.Turned(Def, Rotation);

    public override string ToString() => $"{Def.Name}#{Id}";
}

/// <summary>
/// What entities put in the way of movement, sight and sound. A world without any
/// blocking entity has no blockers object at all (<see cref="World.Blockers"/> is null),
/// so navigation and perception run exactly as they did before entities existed.
/// </summary>
public interface IWorldBlockers
{
    /// <summary>A body cannot be in this cell.</summary>
    bool BlocksCellMovement(Int3 cell);
    bool BlocksCellSight(Int3 cell);
    /// <summary>What sound loses entering the cell, in metres; infinity stops it.</summary>
    double CellSoundLoss(Int3 cell);

    /// <summary>
    /// Can <paramref name="mover"/> (null: anybody) walk through the low face of a cell?
    /// If so, <paramref name="cost"/> is the extra path cost and <paramref name="points"/> the
    /// extra action points for what has to be opened on the way; both 0 for a free passage.
    /// </summary>
    bool FacePassage(Int3 cell, Axis axis, Agent? mover, out float cost, out int points);
    bool BlocksFaceSight(Int3 cell, Axis axis);
    /// <summary>What sound loses crossing the face, in metres, on top of any thin wall there.</summary>
    double FaceSoundLoss(Int3 cell, Axis axis);
    /// <summary>The share of the usual gas flow, in 1/256, that crosses the low face of a cell: 256 where nothing is in the way, 0 where it is sealed.</summary>
    int FaceGasPassage(Int3 cell, Axis axis);
    /// <summary>The most heat that crosses the low face of a cell, in 1/<see cref="ThermalSim.Fine"/> of the difference per step (see <see cref="EntityDef.HeatConductivity"/>); <see cref="int.MaxValue"/> where nothing is in the way.</summary>
    int FaceHeatShare(Int3 cell, Axis axis);
}

/// <summary>
/// All entities of a world, with an index by cell and by face. Everything that
/// lists entities does so in order of id.
/// </summary>
public sealed partial class EntityStore : IWorldBlockers
{
    private static readonly IReadOnlyList<Entity> None = Array.Empty<Entity>();

    private readonly World _world;
    private readonly SortedDictionary<int, Entity> _all = new();
    private readonly Dictionary<Int3, List<Entity>> _byCell = new();
    private readonly Dictionary<FaceRef, List<Entity>> _byFace = new();
    private int _nextId = 1;
    /// <summary>Entities placed in the world whose type can block something.</summary>
    private int _blocking;

    internal EntityStore(World world)
    {
        _world = world;
    }

    public EntityDefTable Defs => _world.EntityDefs;
    public int Count => _all.Count;
    /// <summary>Every entity, in order of id.</summary>
    public IEnumerable<Entity> All => _all.Values;

    /// <summary>Raised when an entity has come into being.</summary>
    public event Action<Entity>? Added;
    /// <summary>Raised when an entity is gone for good.</summary>
    public event Action<Entity>? Removed;
    /// <summary>Raised when an entity was put somewhere else: placed, picked up, dropped, stored.</summary>
    public event Action<Entity>? Moved;
    /// <summary>Raised when a state value of an entity changed, with its name.</summary>
    public event Action<Entity, string>? StateChanged;
    /// <summary>
    /// Raised for each cell around which what blocks movement, sight or sound may have changed. Not by
    /// loading a save, which raises <see cref="Reset"/>.
    /// </summary>
    public event Action<Int3>? BlockingChanged;

    // As World.ChangedNow: at once, for the engine's own bookkeeping, which may only take note.
    internal Action<Int3>? BlockingChangedNow;
    internal Action<World.Event, Entity, string?>? Now;
    /// <summary>As <see cref="Now"/>, but exactly once for each event that is going to be raised (Now may come more often).</summary>
    internal Action<World.Event, Entity, string?>? Noted;

    internal Action<Int3>? BlockingHandlers => BlockingChanged;

    /// <summary>
    /// Raised for everything <see cref="Added"/>, <see cref="Moved"/>, <see cref="StateChanged"/> and
    /// <see cref="Removed"/> are raised for, right after them, and says who did it: <see cref="EntityChange.By"/>.
    /// </summary>
    public event Action<EntityChange>? Changed;

    internal Action<EntityChange>? ChangeHandlers => Changed;
    internal Delegate? Handlers(World.Event what) => what switch
    {
        World.Event.Added => Added,
        World.Event.Moved => Moved,
        World.Event.State => StateChanged,
        _ => Removed,
    };
    /// <summary>
    /// Raised after all entities were replaced at once by loading a save. (A load raises it
    /// twice: once when the old ones are gone, once more when those of the file are in place.)
    /// </summary>
    public event Action? Reset;

    /// <summary>As <see cref="Reset"/>, but before any handler of the game: the engine's own books are right when one of those asks, for light, say.</summary>
    internal Action? ResetNow;

    public Entity? Get(int id) => _all.GetValueOrDefault(id);

    /// <summary>Entities occupying a cell, including items lying in it.</summary>
    public IReadOnlyList<Entity> At(Int3 cell) => _byCell.TryGetValue(cell, out var list) ? list : None;

    /// <summary>Entities on the low face of a cell along an axis.</summary>
    public IReadOnlyList<Entity> OnFace(Int3 cell, Axis axis) =>
        _byFace.TryGetValue(new FaceRef(cell, axis), out var list) ? list : None;

    /// <summary>Entities on the face between two orthogonally adjacent cells.</summary>
    public IReadOnlyList<Entity> Between(Int3 a, Int3 b) =>
        _byFace.TryGetValue(FaceRef.Between(a, b), out var list) ? list : None;

    // ---- creating and removing ----

    /// <summary>Makes an entity that is not anywhere yet; place it, hand it to an agent or put it into a container next.</summary>
    public Entity Create(string defName) => Create(Defs[defName]);

    public Entity Create(EntityDef def)
    {
        var e = CreateQuietly(def);
        _world.Tell(World.Event.Added, e);
        return e;
    }

    /// <summary>Creates an entity occupying cells. Returns null if it does not fit there.</summary>
    public Entity? Spawn(string defName, Int3 origin, int rotation = 0)
    {
        var e = CreateQuietly(Defs[defName]);
        _world.BeginChange();
        try
        {
            if (!PlaceInCells(e, origin, rotation, quiet: true)) return Discard(e);
            _world.Tell(World.Event.Added, e);
        }
        finally { _world.EndChange(); }
        return e;
    }

    /// <summary>Creates an entity on the low face of a cell. Returns null if the type or the face does not allow it.</summary>
    public Entity? SpawnOnFace(string defName, Int3 cell, Axis axis, FaceSide side = FaceSide.Both)
    {
        var e = CreateQuietly(Defs[defName]);
        _world.BeginChange();
        try
        {
            if (!PlaceOnFace(e, cell, axis, side, quiet: true)) return Discard(e);
            _world.Tell(World.Event.Added, e);
        }
        finally { _world.EndChange(); }
        return e;
    }

    private Entity CreateQuietly(EntityDef def)
    {
        var e = new Entity(_nextId++, def) { Store = this };
        foreach (var (key, value) in def.InitialState) e.StateBag[key] = value;
        _all.Add(e.Id, e);
        return e;
    }

    private Entity? Discard(Entity e)
    {
        _all.Remove(e.Id);
        e.Store = null;
        return null;
    }

    /// <summary>Removes an entity for good, and with it everything it contains. <see cref="Removed"/> is raised once all of it is gone, for the contents first.</summary>
    public bool Remove(Entity e)
    {
        if (e.Store != this || e.Removing) return false;
        _world.BeginChange();
        try
        {
            var removed = new List<Entity>();
            RemoveQuietly(e, removed);
            foreach (var gone in removed) _world.Tell(World.Event.Removed, gone);
        }
        finally { _world.EndChange(); }
        return true;
    }

    // ---- placing ----

    /// <summary>The size of a type turned by a number of quarter turns.</summary>
    public static Int3 Turned(EntityDef def, int rotation) =>
        (rotation & 1) == 0 ? def.Size : new Int3(def.Size.Z, def.Size.Y, def.Size.X);

    /// <summary>The cells an entity of a type would occupy. A face-mounted type lying about as an item takes one cell.</summary>
    public static void Footprint(EntityDef def, Int3 origin, int rotation, List<Int3> into)
    {
        if (def.Shape is { } shape)
        {
            for (int i = 0; i < shape.Count; i++) into.Add(origin + Turning.Cell(shape[i], def.Size, rotation));
            return;
        }
        var size = def.FaceMounted ? new Int3(1, 1, 1) : Turned(def, rotation);
        for (int y = 0; y < size.Y; y++)
        for (int z = 0; z < size.Z; z++)
        for (int x = 0; x < size.X; x++)
            into.Add(new Int3(origin.X + x, origin.Y + y, origin.Z + z));
    }

    /// <summary>Is this one of the cells of a type, both as at rotation 0 from its lowest corner?</summary>
    internal static bool Covers(EntityDef def, Int3 c) =>
        def.Shape is { } shape ? shape.Contains(c) : c.X >= 0 && c.Y >= 0 && c.Z >= 0 && c.X < def.Size.X && c.Y < def.Size.Y && c.Z < def.Size.Z;

    /// <summary>Of the cells an entity of a type would occupy those with which it stands on something: <see cref="EntityDef.Foundation"/>, or the lowest row.</summary>
    internal static void Feet(EntityDef def, Int3 origin, int rotation, List<Int3> into)
    {
        if (def.Foundation is { } feet)
        {
            for (int i = 0; i < feet.Count; i++) into.Add(origin + Turning.Cell(feet[i], def.Size, rotation));
            return;
        }
        var cells = new List<Int3>();
        Footprint(def, origin, rotation, cells);
        foreach (var c in cells) if (c.Y == origin.Y) into.Add(c);
    }

    /// <summary>How far above its lowest corner a type stands on the floor.</summary>
    internal static int FootLevel(EntityDef def) => def.Foundation is { } feet ? feet.Min(c => c.Y) : 0;

    /// <summary>Would a wall or floor run through a thing with a <see cref="EntityDef.Shape"/> of its own if it stood there?</summary>
    internal bool IsCutThrough(EntityDef def, Int3 origin, int rotation)
    {
        if (def.Shape == null) return false;
        var cells = new List<Int3>();
        Footprint(def, origin, rotation, cells);
        return IsCutThrough(cells);
    }

    /// <summary>Do a wall, a floor or something mounted in one run between two of these cells?</summary>
    private bool IsCutThrough(List<Int3> cells)
    {
        foreach (var c in cells)
            for (var axis = Axis.X; axis <= Axis.Z; axis++)
                if (cells.Contains(new FaceRef(c, axis).Opposite) && (_world.GetFace(c, axis) != MaterialTable.Air || OnFace(c, axis).Count > 0)) return true;
        return false;
    }

    /// <summary>Would something in this face run through the middle of a thing with a <see cref="EntityDef.Shape"/>?</summary>
    internal bool RunsThroughShape(FaceRef face)
    {
        if (!_world.EntityDefs.AnyShaped) return false;
        foreach (var e in At(face.Cell))
            if (e.Def.Shape != null && At(face.Opposite).Contains(e)) return true;
        return false;
    }

    /// <summary>The faces an entity of a type would cover, starting from the low face of <paramref name="cell"/>.</summary>
    public static void Faces(EntityDef def, Int3 cell, Axis axis, List<FaceRef> into)
    {
        int rows = axis == Axis.Y ? def.Size.Z : def.Size.Y;
        for (int j = 0; j < rows; j++)
        for (int i = 0; i < def.Size.X; i++)
        {
            var c = axis switch
            {
                Axis.X => new Int3(cell.X, cell.Y + j, cell.Z + i),
                Axis.Z => new Int3(cell.X + i, cell.Y + j, cell.Z),
                _ => new Int3(cell.X + i, cell.Y, cell.Z + j),
            };
            into.Add(new FaceRef(c, axis));
        }
    }

    /// <summary>
    /// Would the entity type fit with its lowest corner at <paramref name="origin"/>? Not inside
    /// full solids, and a type that blocks movement not where another such entity already is.
    /// </summary>
    public bool CanPlaceInCells(EntityDef def, Int3 origin, int rotation = 0, Entity? ignore = null) => CanPlaceInCells(def, origin, rotation, ignore, null);

    /// <param name="gone">Things taken to be there no more, for looking ahead.</param>
    internal bool CanPlaceInCells(EntityDef def, Int3 origin, int rotation, Entity? ignore, IReadOnlyCollection<Entity>? gone)
    {
        if (def.FaceMounted && !def.Carriable) return false;
        var cells = new List<Int3>();
        Footprint(def, origin, rotation, cells);
        if (def.Shape != null && IsCutThrough(cells)) return false;
        bool solid = def.BlocksMovement && !def.FaceMounted;
        foreach (var c in cells)
        {
            if (_world.IsFullSolid(c) || _world.ClaimedByMover(c)) return false;
            if (!solid || !_byCell.TryGetValue(c, out var list)) continue;
            foreach (var other in list)
                if (other != ignore && other.Def.BlocksMovement && !other.Def.FaceMounted && (gone == null || !gone.Contains(other))) return false;
        }
        return true;
    }

    /// <summary>
    /// Would the entity type fit on the low face of <paramref name="cell"/>? Two entities share a
    /// face only if they are on opposite sides of it. Whether there is a wall or an opening
    /// there is not checked: a door goes into a gap, a painting onto a wall.
    /// </summary>
    public bool CanPlaceOnFace(EntityDef def, Int3 cell, Axis axis, FaceSide side = FaceSide.Both, Entity? ignore = null)
    {
        if (!def.FaceMounted) return false;
        var faces = new List<FaceRef>();
        Faces(def, cell, axis, faces);
        foreach (var f in faces)
        {
            if (!_byFace.TryGetValue(f, out var list)) continue;
            foreach (var other in list)
                if (other != ignore && (side == FaceSide.Both || other.Side == FaceSide.Both || other.Side == side))
                    return false;
        }
        return true;
    }

    /// <summary>Puts an entity into cells, from wherever it was. Returns false and changes nothing if it does not fit.</summary>
    public bool PlaceInCells(Entity e, Int3 origin, int rotation = 0) => PlaceInCells(e, origin, rotation, quiet: false);

    /// <summary>With <paramref name="quiet"/> the caller raises the event itself (<see cref="RaiseMoved"/>), once all it has to change is changed.</summary>
    internal bool PlaceInCells(Entity e, Int3 origin, int rotation, bool quiet)
    {
        rotation &= 3;
        if (e.Store != this || !CanPlaceInCells(e.Def, origin, rotation, e)) return false;
        _world.BeginChange(); // nobody hears of it while it is nowhere
        try
        {
            Detach(e);
            e.Placement = EntityPlacement.Cells;
            e.Cell = origin;
            e.Rotation = rotation;
            Attach(e);
            if (!quiet) _world.Tell(World.Event.Moved, e);
        }
        finally { _world.EndChange(); }
        return true;
    }

    /// <summary>Puts an entity onto a face, from wherever it was. Returns false and changes nothing if it does not fit.</summary>
    public bool PlaceOnFace(Entity e, Int3 cell, Axis axis, FaceSide side = FaceSide.Both) =>
        PlaceOnFace(e, cell, axis, side, quiet: false);

    private bool PlaceOnFace(Entity e, Int3 cell, Axis axis, FaceSide side, bool quiet)
    {
        if (e.Store != this || !CanPlaceOnFace(e.Def, cell, axis, side, e)) return false;
        _world.BeginChange();
        try
        {
            Detach(e);
            e.Placement = EntityPlacement.Face;
            e.Cell = cell;
            e.Axis = axis;
            e.Side = side;
            e.Rotation = 0;
            Attach(e);
            if (!quiet) _world.Tell(World.Event.Moved, e);
        }
        finally { _world.EndChange(); }
        return true;
    }

    /// <summary>Takes an entity out of the world without removing it: it is nowhere until placed again.</summary>
    public void Unplace(Entity e) => Unplace(e, quiet: false);

    internal void Unplace(Entity e, bool quiet)
    {
        if (e.Store != this || e.Placement == EntityPlacement.None) return;
        _world.BeginChange();
        try
        {
            Detach(e);
            if (!quiet) _world.Tell(World.Event.Moved, e);
        }
        finally { _world.EndChange(); }
    }

    internal void RaiseMoved(Entity e) => _world.Tell(World.Event.Moved, e);
    internal void RaiseRemoved(Entity e) => _world.Tell(World.Event.Removed, e);

    /// <summary>As <see cref="Remove"/>, but only adds what was removed to a list, contents before their container; the caller raises the events.</summary>
    internal void RemoveQuietly(Entity e, List<Entity> removed)
    {
        if (e.Store != this || e.Removing) return;
        e.Removing = true;
        while (_inside.TryGetValue(e.Id, out var contents) && contents.Count > 0) RemoveQuietly(contents[^1], removed);
        Detach(e);
        _all.Remove(e.Id);
        e.Store = null;
        removed.Add(e);
    }

    /// <summary>The cells an entity occupies (in cells) or touches on either side (on a face); empty if it is carried.</summary>
    public List<Int3> CellsOf(Entity e)
    {
        var cells = new List<Int3>();
        if (e.Placement == EntityPlacement.Cells) Footprint(e.Def, e.Cell, e.Rotation, cells);
        else if (e.Placement == EntityPlacement.Face)
        {
            foreach (var f in FacesOf(e))
            {
                cells.Add(f.Opposite);
                cells.Add(f.Cell);
            }
        }
        return cells;
    }

    /// <summary>The faces an entity covers; empty unless it is on a face.</summary>
    public List<FaceRef> FacesOf(Entity e)
    {
        var faces = new List<FaceRef>();
        if (e.Placement == EntityPlacement.Face) Faces(e.Def, e.Cell, e.Axis, faces);
        return faces;
    }

    // ---- state ----

    internal void SetState(Entity e, string key, EntityValue value)
    {
        bool had = e.StateBag.TryGetValue(key, out var old);
        if (had ? old == value : value.Kind == EntityValueKind.None) return;
        bool was = e.Blocking;
        _world.BeginChange();
        try
        {
            if (value.Kind == EntityValueKind.None) e.StateBag.Remove(key);
            else e.StateBag[key] = value;
            if (was != e.Blocking && InWorld(e) && e.Def.CanBlock) RaiseBlockingChanged(e);
            if (was && !e.Blocking && e.Def.Carries) NoteOpened(e);
            _world.Tell(World.Event.State, e, key);
        }
        finally { _world.EndChange(); }
    }

    // ---- index ----

    private static bool InWorld(Entity e) => e.Placement is EntityPlacement.Cells or EntityPlacement.Face;

    /// <summary>Keeps a list ordered by id.</summary>
    private static void Insert(List<Entity> list, Entity e)
    {
        int i = list.Count;
        while (i > 0 && list[i - 1].Id > e.Id) i--;
        list.Insert(i, e);
    }

    private static void Add<TKey>(Dictionary<TKey, List<Entity>> index, TKey key, Entity e) where TKey : notnull
    {
        if (!index.TryGetValue(key, out var list)) index[key] = list = new List<Entity>(1);
        Insert(list, e);
    }

    private static void Drop<TKey>(Dictionary<TKey, List<Entity>> index, TKey key, Entity e) where TKey : notnull
    {
        if (!index.TryGetValue(key, out var list)) return;
        list.Remove(e);
        if (list.Count == 0) index.Remove(key);
    }

    // The faces have a map per chunk beside the index, in which those that a moving body claims are entered too.
    // These two are taken for them instead of the general ones above.
    private void Add(Dictionary<FaceRef, List<Entity>> index, FaceRef face, Entity e)
    {
        Add<FaceRef>(index, face, e);
        NoteFace(face, true);
    }

    private void Drop(Dictionary<FaceRef, List<Entity>> index, FaceRef face, Entity e)
    {
        Drop<FaceRef>(index, face, e);
        if (!index.ContainsKey(face)) NoteFace(face, _world.Claims?.Closes(face) == true);
    }

    /// <summary>A moving body has come to hold a face (<see cref="MoverClaims"/>), or nobody holds it any more.</summary>
    internal void NoteClaim(FaceRef face, bool claimed) => NoteFace(face, claimed || _byFace.ContainsKey(face));

    private readonly Dictionary<Int3, FaceMap> _faceMaps = new();
    /// <summary>Goes up when a chunk gets the first face for its map or loses the last.</summary>
    internal int FaceMapsVersion { get; private set; } = 1;

    private void NoteFace(FaceRef face, bool taken)
    {
        var cc = World.ChunkOf(face.Cell);
        if (!_faceMaps.TryGetValue(cc, out var map))
        {
            if (!taken) return;
            _faceMaps[cc] = map = new FaceMap();
            FaceMapsVersion++;
        }
        map.Set(World.LocalIndex(face.Cell), face.Axis, taken);
        if (map.Count > 0) return;
        _faceMaps.Remove(cc);
        FaceMapsVersion++;
    }

    /// <summary>Which faces in a chunk have an entity or the wall, floor or half block of a moving body on them; null if none. Lets a pass over many cells ask only where there is something.</summary>
    internal FaceMap? FacesIn(Chunk chunk)
    {
        if (chunk.FaceMapSeen != FaceMapsVersion)
        {
            chunk.FaceMap = FacesIn(chunk.Place);
            chunk.FaceMapSeen = FaceMapsVersion;
        }
        return chunk.FaceMap;
    }

    /// <summary>As <see cref="FacesIn(Chunk)"/>, for a chunk that need not exist.</summary>
    internal FaceMap? FacesIn(Int3 chunk) => _faceMaps.GetValueOrDefault(chunk);

    /// <summary>Enters an entity into the index that goes with its placement.</summary>
    private void Attach(Entity e, bool quiet = false)
    {
        switch (e.Placement)
        {
            case EntityPlacement.Cells:
                foreach (var c in CellsOf(e)) Add(_byCell, c, e);
                break;
            case EntityPlacement.Face:
                foreach (var f in FacesOf(e)) Add(_byFace, f, e);
                break;
            case EntityPlacement.Held:
                Add(_heldBy, e.HolderId, e);
                break;
            case EntityPlacement.Contained:
                Add(_inside, e.HolderId, e);
                break;
        }
        if (e.Def.Climb != null && InWorld(e)) NoteClimb(e, true);
        if (InWorld(e) && e.Def.CanBlock)
        {
            _blocking++;
            _world.Blockers = this;
            if (!quiet) RaiseBlockingChanged(e);
        }
    }

    /// <summary>Takes an entity out of wherever it is; it is nowhere afterwards.</summary>
    private void Detach(Entity e)
    {
        List<Int3>? touched = null;
        switch (e.Placement)
        {
            case EntityPlacement.Cells:
                foreach (var c in CellsOf(e)) Drop(_byCell, c, e);
                break;
            case EntityPlacement.Face:
                foreach (var f in FacesOf(e)) Drop(_byFace, f, e);
                break;
            case EntityPlacement.Held:
                Drop(_heldBy, e.HolderId, e);
                break;
            case EntityPlacement.Contained:
                Drop(_inside, e.HolderId, e);
                break;
        }
        if (e.Def.Climb != null && InWorld(e)) NoteClimb(e, false);
        if (e.Def.Carries && e.Blocking) NoteOpened(e);
        if (InWorld(e) && e.Def.CanBlock)
        {
            touched = CellsOf(e);
            _blocking--;
            RefreshBlockers();
        }
        e.Placement = EntityPlacement.None;
        e.HolderId = -1;
        if (touched != null)
            foreach (var c in touched) _world.Tell(World.Event.Blocking, c);
    }

    private void RaiseBlockingChanged(Entity e)
    {
        if (!_world.PuttingStateInPlace) BlockingVersion++;
        foreach (var c in CellsOf(e)) _world.Tell(World.Event.Blocking, c);
    }

    // ---- what is in the way (IWorldBlockers) ----

    public bool BlocksCellMovement(Int3 cell)
    {
        if (_world.ClaimedByMover(cell)) return true;
        if (!_byCell.TryGetValue(cell, out var list)) return false;
        foreach (var e in list)
            if (e.Def.BlocksMovement && !e.Def.FaceMounted && e.Blocking) return true;
        return false;
    }

    public bool BlocksCellSight(Int3 cell)
    {
        if (_world.Claims is { } claims && claims.Opaque(cell)) return true;
        if (!_byCell.TryGetValue(cell, out var list)) return false;
        foreach (var e in list)
            if (e.Def.BlocksSight && !e.Def.FaceMounted && e.Blocking) return true;
        return false;
    }

    public double CellSoundLoss(Int3 cell)
    {
        if (_world.Claims is { } claims && claims.Opaque(cell)) return double.PositiveInfinity;
        if (!_byCell.TryGetValue(cell, out var list)) return 0;
        double loss = 0;
        foreach (var e in list)
            if (e.Def.SoundLoss > 0 && !e.Def.FaceMounted && e.Blocking) loss += e.Def.SoundLoss;
        return loss;
    }

    public bool FacePassage(Int3 cell, Axis axis, Agent? mover, out float cost, out int points)
    {
        cost = 0;
        points = 0;
        if (_world.Claims is { } claims && claims.Face(new FaceRef(cell, axis))) return false;
        if (!_byFace.TryGetValue(new FaceRef(cell, axis), out var list)) return true;
        for (int i = 0; i < list.Count; i++) // the game's own rules are asked, and may change the list
        {
            var e = list[i];
            if (!e.Def.BlocksMovement || !e.Blocking) continue;
            if (!e.Def.PassableWhenOpen) return false; // a window, bars: never walked through
            if (e.IsLocked)
            {
                if (mover == null || !CanUnlock(mover, e) || PassagePoints(mover, e, VerbNames.Unlock) is not { } unlock) return false;
                points += unlock;
            }
            if (PassagePoints(mover, e, VerbNames.Open) is not { } open) return false;
            cost += e.Def.PassCost;
            points += open;
        }
        return true;
    }

    /// <summary>Action points an agent pays for a verb it carries out in walking through a door; null if it may not. Set once a game has terms for these verbs (<see cref="VerbTerms"/>).</summary>
    internal Func<Agent, Entity, string, int?>? PassageTerms;

    private int? PassagePoints(Agent? mover, Entity e, string verb) =>
        mover != null && PassageTerms != null ? _world.Ask(PassageTerms, mover, e, verb) : e.Def.Verb(verb)?.ActionPoints ?? 0;

    /// <summary>True if something on the face stops a body right now, openable or not.</summary>
    public bool FaceBlocksMovement(Int3 cell, Axis axis) => FaceBlocksMovement(new FaceRef(cell, axis));

    public bool FaceBlocksMovement(FaceRef face)
    {
        if (_world.Claims is { } claims && claims.Face(face)) return true;
        if (!_byFace.TryGetValue(face, out var list)) return false;
        foreach (var e in list)
            if (e.Def.BlocksMovement && e.Blocking) return true;
        return false;
    }

    /// <summary>The same for a reaching arm, and for fill: not by something low, as a railing (<see cref="EntityDef.ReachOver"/>).</summary>
    internal bool FaceShuts(FaceRef face)
    {
        if (_world.Claims is { } claims && claims.Face(face)) return true;
        if (!_byFace.TryGetValue(face, out var list)) return false;
        foreach (var e in list)
            if (e.Def.BlocksMovement && !e.Def.ReachOver && e.Blocking) return true;
        return false;
    }

    public bool BlocksFaceSight(Int3 cell, Axis axis)
    {
        if (_world.Claims is { } claims && claims.Face(new FaceRef(cell, axis))) return true;
        if (!_byFace.TryGetValue(new FaceRef(cell, axis), out var list)) return false;
        foreach (var e in list)
            if (e.Def.BlocksSight && e.Blocking) return true;
        return false;
    }

    public double FaceSoundLoss(Int3 cell, Axis axis)
    {
        if (_world.Claims is { } claims && claims.Face(new FaceRef(cell, axis))) return axis == Axis.Y ? SoundSettings.Default.FloorLoss : SoundSettings.Default.WallLoss;
        if (!_byFace.TryGetValue(new FaceRef(cell, axis), out var list)) return 0;
        double loss = 0;
        foreach (var e in list)
            if (e.Def.SoundLoss > 0 && e.Blocking) loss += e.Def.SoundLoss;
        return loss;
    }

    public int FaceGasPassage(Int3 cell, Axis axis)
    {
        if (_world.Claims is { } claims && claims.Closes(new FaceRef(cell, axis))) return 0;
        if (_byFace.Count == 0 || !_byFace.TryGetValue(new FaceRef(cell, axis), out var list)) return 256;
        int passage = 256;
        foreach (var e in list)
            if (e.Def.GasPassage < passage && e.Blocking) passage = Math.Max(e.Def.GasPassage, 0);
        return passage;
    }

    public int FaceHeatShare(Int3 cell, Axis axis)
    {
        var face = new FaceRef(cell, axis);
        int most = _world.Claims?.HeatShare(face, _world.Materials) ?? int.MaxValue;
        if (_byFace.Count == 0 || !_byFace.TryGetValue(face, out var list)) return most;
        foreach (var e in list)
            if (e.Def.HeatConductivity is { } k && e.Blocking) most = Math.Min(most, ThermalSim.ShareOf(k, e.Def.Insulation));
        return most;
    }

    // ---- doors ----

    /// <summary>
    /// Decides whether an agent can work a lock (lock it, unlock it, walk through the locked
    /// door). Null means <see cref="HasKeyFor"/>. A game sets this for lock-picking skills,
    /// master keys, monsters that cannot use doors and the like. Asked in the middle of searches and
    /// orders: it cannot load a file (that throws).
    /// </summary>
    public Func<Agent, Entity, bool>? UnlockRule { get; set; }

    public bool CanUnlock(Agent agent, Entity lockable) =>
        UnlockRule != null ? _world.Ask(UnlockRule, agent, lockable) : HasKeyFor(agent, lockable);

    /// <summary>
    /// The default lock rule: the agent carries, in hand, something whose "key" value is
    /// the same text as the lock's "key" value. A lock without one opens for nobody.
    /// </summary>
    public bool HasKeyFor(Agent agent, Entity lockable)
    {
        string wanted = lockable.Get(StateKeys.Key).AsText;
        if (wanted.Length == 0) return false;
        foreach (var item in HeldBy(agent))
            if (item.Get(StateKeys.Key).AsText == wanted) return true;
        return false;
    }

    /// <summary>
    /// Opens (and unlocks, if the agent can) whatever closed door stands between two
    /// neighbouring cells, for a body walking from one to the other. Returns false if
    /// something there cannot be opened by this agent.
    /// </summary>
    public bool OpenForPassage(Agent agent, Int3 from, Int3 to)
    {
        if (_byFace.Count == 0) return true;
        bool alongX = from.X != to.X;
        // Up or down a ladder: what is shut in the floor.
        bool upright = !alongX && from.Z == to.Z && _world.Climbs != null && !agent.OffTheGround;
        // Diagonal steps never lead through anything shut; if something was shut since the
        // route was made, the agent does not squeeze past its edge.
        if (alongX == (from.Z != to.Z) && !upright) return !alongX || Nav.Portal(_world, from, to, agent, out _, out _);
        int yLow = upright ? Math.Max(from.Y, to.Y) : Nav.LowestLevel(_world, from, to), yHigh = upright ? Math.Max(from.Y, to.Y) + 1 : Nav.HighestLevel(_world, from, to, agent);
        int loads = _world.LoadCount;
        using var acting = _world.As(agent);
        // The game's terms and handlers may take the agent away or send it elsewhere: then it opens nothing more.
        // (Told once more to go this way, it goes: asking again would only bring the same order again.)
        var (path, next, cell, atDoor) = (agent.Path, agent.Next, agent.Cell, agent.AtDoor);
        bool There() => _world.LoadCount == loads && agent.Present
            && ((agent.Path == path && agent.Next == next && agent.Cell == cell) || agent.SetsOut(from, to));
        int hatch = !upright && _world.Climbs != null && Nav.HatchOver(_world, to, agent, out _, out _) ? ++yHigh : int.MaxValue; // the last is what is right over the cell then
        for (int y = yLow; y <= yHigh; y++)
        {
            var face = upright ? new FaceRef(new Int3(from.X, y, from.Z), Axis.Y) : y >= hatch ? new FaceRef(to + Int3.Up, Axis.Y) : FaceRef.Between(new Int3(from.X, y, from.Z), new Int3(to.X, y, to.Z));
            if (!_byFace.TryGetValue(face, out var list)) continue;
            foreach (var e in list.ToArray())
            {
                if (!e.Def.BlocksMovement || !e.Blocking) continue;
                if (!e.Def.PassableWhenOpen) return false;
                if (e.IsLocked)
                {
                    if (!CanUnlock(agent, e) || PassagePoints(agent, e, VerbNames.Unlock) == null || !There()) return false;
                    if (!e.Alive) continue;
                    e.Set(StateKeys.Locked, false);
                    if (!There()) return false;
                    if (!e.Alive) continue;
                }
                if (PassagePoints(agent, e, VerbNames.Open) == null || !There()) return false;
                if (!e.Alive) continue;
                agent.AtDoor = false; // whoever hears of it finds the agent on its way
                e.Set(StateKeys.Open, true);
                agent.AtDoor = atDoor;
                if (!There()) return false; // (after a load these are not its doors either)
            }
        }
        return true;
    }

    // ---- save and load ----

    internal int NextId => _nextId;

    /// <summary>How often all entities have been replaced; counts on before anybody hears of it.</summary>
    internal long Replaced { get; private set; }

    internal void Clear()
    {
        if (_all.Count > 0 || _nextId != 1) Restore(new List<Entity>(), 1);
    }

    /// <summary>Replaces every entity with the given ones, as read from a save. Their placement is taken as it is.</summary>
    internal void Restore(List<Entity> entities, int nextId)
    {
        foreach (var old in _all.Values) old.Store = null;
        _all.Clear();
        _byCell.Clear();
        _byFace.Clear();
        _climbs.Clear();
        _climbLimits = null;
        _world.Climbs = null;
        _faceMaps.Clear();
        FaceMapsVersion++;
        if (_world.Claims is { } claims)
            foreach (var f in claims.Faces) NoteFace(f, true);
        _heldBy.Clear();
        _inside.Clear();
        _blocking = 0;
        RefreshBlockers();

        _nextId = Math.Max(nextId, 1);
        foreach (var e in entities.OrderBy(e => e.Id))
        {
            e.Store = this;
            _all.Add(e.Id, e);
            _nextId = Math.Max(_nextId, e.Id + 1);
            Attach(e, quiet: true);
        }
        // Nobody is told cell by cell what is in the way now. A handler of the game could take away a chest whose contents
        // are still to come; and the simulations start afresh with World.Reloaded or have their exact state in the
        // file: a note would only wake what was at rest, and make chunks around things at the edge.
        Replaced++;
        // Everybody hears of it, also after one that fails: the engine's own books hang on it, such as which lamps shine.
        List<Exception>? errors = null;
        TellAll(ResetNow, ref errors);
        TellAll(Reset, ref errors);
        World.Throw(errors);

        static void TellAll(Action? handlers, ref List<Exception>? errors)
        {
            foreach (var handler in Delegate.EnumerateInvocationList(handlers))
            {
                try { handler(); }
                catch (Exception e) { World.Note(e, ref errors); }
            }
        }
    }
}

/// <summary>For one chunk, the faces that have something on them that is not in the grid, an entity or a part of a moving body: a bit per cell for each axis, 16 cells along X in a row.</summary>
internal sealed class FaceMap
{
    private const int Rows = Chunk.Size * Chunk.Size;
    private readonly ushort[] _bits = new ushort[3 * Rows];

    public int Count { get; private set; }

    /// <summary>The cells of a row (<c>lz | ly &lt;&lt; Chunk.Bits</c>) with something on their low face along the axis, bit 0 for lx = 0.</summary>
    public uint Row(Axis axis, int row) => _bits[(int)axis * Rows + row];

    public void Set(int cell, Axis axis, bool taken)
    {
        ref ushort row = ref _bits[(int)axis * Rows + (cell >> Chunk.Bits)];
        ushort bit = (ushort)(1 << (cell & Chunk.Mask));
        if ((row & bit) != 0 == taken) return;
        row ^= bit;
        Count += taken ? 1 : -1;
    }
}
