namespace Sim.Levels;

/// <summary>A part of a level that can be exchanged while playing, as a level file says it: <see cref="RoomSim.Define(Level)"/>. The first variant is the one built into the level.</summary>
public sealed record LevelRoom(string Name, Int3 At, LevelTransform Transform, IReadOnlyList<RoomVariant> Variants, bool SharedNames = false);

/// <summary>
/// A level, or a fragment of one (a prefab): a world together with what a game needs to find
/// its way around it. Zones, markers and routes live in the world (<see cref="World.Zones"/>,
/// <see cref="World.Markers"/>, <see cref="World.Routes"/>) and are saved with it. Objects, traps
/// and settings are read once, when a game sets the level up, and are not part of a save.
/// </summary>
public sealed class Level
{
    private readonly List<LevelObject> _objects = new();
    private readonly List<TrapDef> _traps = new();

    /// <summary>No cell of a level lies further from the origin than this on any axis, which leaves room to count past its edges.</summary>
    public const int MaxCoordinate = 2_000_000_000;

    public Level(World world, Box3 bounds)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!bounds.IsValid) throw new ArgumentException("The bounds of a level have their corners the wrong way round", nameof(bounds));
        if (!InRange(bounds))
            throw new ArgumentException($"The bounds of a level must stay within {-MaxCoordinate} to {MaxCoordinate} on every axis", nameof(bounds));
        // Its size is counted in whole numbers, so it must be one.
        if ((long)bounds.Max.X - bounds.Min.X >= int.MaxValue || (long)bounds.Max.Y - bounds.Min.Y >= int.MaxValue || (long)bounds.Max.Z - bounds.Min.Z >= int.MaxValue)
            throw new ArgumentException("The bounds of a level are wider than the number range (2,147,483,647 cells) on an axis", nameof(bounds));
        World = world;
        Bounds = bounds;
    }

    public string Name { get; set; } = "";
    public World World { get; }
    /// <summary>The cells the level may use.</summary>
    public Box3 Bounds { get; }
    public ZoneSet Zones => World.Zones;
    public MarkerSet Markers => World.Markers;
    public RouteSet Routes => World.Routes;
    /// <summary>In the order they were placed.</summary>
    public IReadOnlyList<LevelObject> Objects => _objects;
    /// <summary>In the order they were placed; no two of one name. <see cref="LevelTraps.Set"/> gives them to a simulation.</summary>
    public IReadOnlyList<TrapDef> Traps => _traps;
    /// <summary>The parts of it that can be exchanged while playing, in the order the file names them.</summary>
    public List<LevelRoom> Rooms { get; } = new();
    /// <summary>Free settings for the game: weather, look, music.</summary>
    public SortedDictionary<string, string> Settings { get; } = new(StringComparer.Ordinal);
    /// <summary>The symbols the level was written with, reused when it is written again.</summary>
    public Legend Legend { get; } = new();

    /// <summary>A level around whatever a world holds, its zones, markers and routes included, for writing it out.</summary>
    public static Level FromWorld(World world) => new(world, LevelWriter.ContentBounds(world));

    internal static bool InRange(Box3 b) =>
        b.Min.X >= -MaxCoordinate && b.Min.Y >= -MaxCoordinate && b.Min.Z >= -MaxCoordinate &&
        b.Max.X <= MaxCoordinate && b.Max.Y <= MaxCoordinate && b.Max.Z <= MaxCoordinate;

    public IEnumerable<LevelObject> ObjectsOfType(string type) => _objects.Where(o => o.Type == type);
    public void Add(LevelObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        _objects.Add(obj);
        _objectsVersion++;
    }

    /// <summary>Adds a trap. Throws <see cref="ArgumentException"/> if there is one of that name.</summary>
    public void Add(TrapDef trap)
    {
        ArgumentNullException.ThrowIfNull(trap);
        if (HasTrap(trap.Name)) throw new ArgumentException($"trap '{trap.Name}' already exists");
        if (TrapText.Clash(trap, _traps) is { } clash) throw new ArgumentException(clash);
        _traps.Add(trap);
    }

    public bool Remove(TrapDef trap) => _traps.Remove(trap);
    public bool HasTrap(string name) => _traps.Exists(t => t.Name == name);

    public bool Remove(LevelObject obj)
    {
        if (!_objects.Remove(obj)) return false;
        _objectsVersion++;
        return true;
    }

    private int _objectsVersion;

    /// <summary>
    /// The objects as they are now, each handed out only if it is still in the level when its
    /// turn comes: whoever works through them may add and remove objects on the way.
    /// </summary>
    internal IEnumerable<LevelObject> ObjectsToBuild()
    {
        var snapshot = _objects.ToArray();
        int version = _objectsVersion;
        foreach (var o in snapshot)
            if (version == _objectsVersion || _objects.Contains(o)) yield return o;
    }

    /// <summary>True if a marker, a zone, a route or an object (or what one holds) has this name: what a reference <c>@name</c> may point at.</summary>
    public bool HasName(string name) => HasPlace(name) || _objects.Exists(o => LevelTraps.Names(o).Contains(name));

    private bool HasPlace(string name) => Markers.Has(name) || Routes.Has(name) || Zones.Has(name);

    /// <summary>
    /// Every reference <c>@name</c> in the data of zones, markers, routes and objects that
    /// points at nothing, as "owner: key=@name". Empty for a level that hangs together.
    /// </summary>
    public List<string> BrokenReferences()
    {
        var broken = new List<string>();
        void Check(string owner, IReadOnlyDictionary<string, string> data)
        {
            foreach (var (key, value) in data)
            foreach (var name in NamedData.References(value))
                if (!HasName(name)) broken.Add($"{owner}: {key}=@{name}");
        }
        foreach (var z in Zones.All) Check($"zone {z.Name}", z.Data);
        foreach (var m in Markers.All) Check($"marker {m.Name}", m.Data);
        foreach (var r in Routes.All)
        {
            Check($"route {r.Name}", r.Data);
            foreach (var p in r.Points)
                if (p.Marker != null && !Markers.Has(p.Marker)) broken.Add($"route {r.Name}: @{p.Marker}");
        }
        foreach (var o in _objects) Check($"object {o.Type} at {CellText.Of(o.Cell)}", o.Data);
        return broken;
    }

    // ---- stamping ----

    /// <summary>
    /// Copies a fragment into this level with its lowest corner (after turning) at
    /// <paramref name="at"/>: cells, thin walls and floors, zones, markers, routes and
    /// objects, all turned alike. With a <paramref name="prefix"/>, every name the fragment
    /// brings becomes "prefix.name", and so do the references to them in its data: zones, markers,
    /// routes, traps, and the names of its objects and of what they hold (<c>name=</c>), with the traps that speak of them.
    /// With <paramref name="sharedNames"/> objects keep their names, for fragments that are to
    /// answer to the same rules: the lamps of two shapes of one room, switched by one name.
    ///
    /// The walls on the far sides of the fragment come with it, and so does a thin floor
    /// lying on top of its highest layer (a roof), wherever the fragment has one.
    /// Materials go by name, so a fragment with a material table of its own arrives as what
    /// it was. An object whose type is an entity type of this level's world and covers more
    /// than one cell keeps covering the turned cells, and so do the movers and hoists of <see cref="LevelMovers"/>;
    /// any other type the world does not know is taken to stand in one cell.
    ///
    /// Throws <see cref="ArgumentException"/> if it does not fit, a name is taken, a
    /// material is missing here or an object would come to lie outside the level; in that case nothing has been changed. Fill that would land
    /// inside a full block cannot be placed; the result says how often that happened.
    /// Events about the cells are raised once all cells are there, then zones, markers and
    /// routes follow; if a handler loads a file, the rest is left out.
    /// </summary>
    public StampResult Stamp(Level prefab, Int3 at, LevelTransform transform = default, StampMode mode = StampMode.Merge, string? prefix = null, bool sharedNames = false) =>
        Stamp(prefab, at, transform, mode, prefix, sharedNames, cells: true, owed: null);

    /// <summary>
    /// The same. Without the <paramref name="cells"/> only its zones, markers, routes and objects: for whoever puts other cells there. With a list
    /// <paramref name="owed"/> nobody is told of the zones, markers and routes: whoever makes a larger change of it does that when all is done.
    /// </summary>
    internal StampResult Stamp(Level prefab, Int3 at, LevelTransform transform, StampMode mode, string? prefix, bool sharedNames, bool cells, List<Action>? owed)
    {
        ArgumentNullException.ThrowIfNull(prefab);
        Int3 size = prefab.Bounds.Size, origin = prefab.Bounds.Min;
        Int3 turned = transform.MapSize(size);
        long maxX = (long)at.X + turned.X - 1, maxY = (long)at.Y + turned.Y - 1, maxZ = (long)at.Z + turned.Z - 1;
        if (maxX > Bounds.Max.X || maxY > Bounds.Max.Y || maxZ > Bounds.Max.Z || !Bounds.Contains(at))
            throw new ArgumentException($"it would cover {CellText.Of(at)}..{maxX},{maxY},{maxZ}, which is not inside the level ({CellText.Of(Bounds)})");

        string Rename(string name) => string.IsNullOrEmpty(prefix) ? name : prefix + "." + name;
        // In data: a reference to an object that keeps its name stays as well.
        string RenameRef(string name) => sharedNames && !prefab.HasPlace(name) && prefab.HasName(name) ? name : Rename(name);
        foreach (var z in prefab.Zones.All)
            if (Zones.Has(Rename(z.Name))) throw new ArgumentException($"zone '{Rename(z.Name)}' already exists; stamp under another name with as=<prefix>");
        foreach (var m in prefab.Markers.All)
            if (Markers.Has(Rename(m.Name))) throw new ArgumentException($"marker '{Rename(m.Name)}' already exists; stamp under another name with as=<prefix>");
        foreach (var r in prefab.Routes.All)
            if (Routes.Has(Rename(r.Name))) throw new ArgumentException($"route '{Rename(r.Name)}' already exists; stamp under another name with as=<prefix>");

        foreach (var t in prefab.Traps)
            if (HasTrap(Rename(t.Name))) throw new ArgumentException($"trap '{Rename(t.Name)}' already exists; stamp under another name with as=<prefix>");

        // With a prefix its objects get names of their own too, or rules and traps could not tell two copies apart.
        // One without a name is known by its type: it gets a name if a trap of the fragment speaks of it.
        var own = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(prefix) && !sharedNames)
        {
            foreach (var t in prefab.Traps) own.UnionWith(TrapText.Entities(t));
            own.IntersectWith(prefab.Objects.SelectMany(LevelTraps.Handles));
            own.UnionWith(prefab.Objects.SelectMany(LevelTraps.Names));
        }
        string RenameThing(string name) => own.Contains(name) ? Rename(name) : name;
        IEnumerable<KeyValuePair<string, string>> Data(LevelObject o)
        {
            var data = NamedData.Renamed(o.Data, RenameRef);
            if (transform.Mirror) LevelMovers.Mirror(o.Type, data);
            return own.Count == 0 ? data : LevelTraps.Renamed(o, data, RenameThing);
        }

        // Where its objects end up, before anything is changed: one that covers more than its
        // cell can reach out of the fragment, and turned, out of the level.
        var objects = new List<LevelObject>();
        foreach (var o in prefab.Objects)
        {
            // The object's cell is the lowest corner of what it covers; turned, another corner is the lowest.
            var (extent, turnsByDefault) = Extent(o);
            var covered = Box3.Of(TurnedCell(o.Cell), TurnedCell(o.Cell + extent));
            if (!Bounds.Contains(covered.Min))
                throw new ArgumentException($"its {o.Type} would come to lie at {CellText.Of(covered.Min)}, outside the level ({CellText.Of(Bounds)}); what it covers reaches out of the fragment");
            int? facing = o.Facing is { } given ? transform.MapFacing(given) : null;
            if (facing == null && turnsByDefault && transform.MapFacing(0) is var f and not 0) facing = f;
            objects.Add(new LevelObject(o.Type, covered.Min, facing, o.Face is { } s ? transform.MapSide(s) : null, Data(o)) { Line = o.Line });
        }
        var slides = prefab.Traps.SelectMany(TrapText.Slides).ToHashSet(StringComparer.Ordinal);
        var traps = prefab.Traps.Select(t => TrapText.Moved(t, Rename(t.Name),
            box => Box3.Of(TurnedCell(box.Min), TurnedCell(box.Max)), transform.MapFacing, transform.MapSide,
            RenameThing, name => prefab.HasTrap(name) ? Rename(name) : name, name => slides.Contains(name) ? Rename(name) : name) with { Data = NamedData.Renamed(t.Data, RenameRef) }).ToList();
        foreach (var t in traps)
            if (TrapText.Clash(t, _traps) is { } clash) throw new ArgumentException(clash + " (stamp the fragment with as=<prefix>)");
        Int3 TurnedCell(Int3 world) => transform.MapCell(world - origin, size) + at;

        World src = prefab.World, dst = World;
        ushort[]? ids = ReferenceEquals(src.Materials, dst.Materials) ? null : MaterialsByName(prefab, dst.Materials);
        ushort Mat(ushort id) => ids == null ? id : ids[id];

        Int3 Cell(Int3 world) => transform.MapCell(world - origin, size) + at;
        int? Turn(int? facing) => facing is { } f ? transform.MapFacing(f) : null;

        bool replace = mode == StampMode.Replace;
        int fillLost = 0;
        Int3? firstLost = null;
        int loads = dst.LoadCount;
        var say = owed ?? new List<Action>(); // cells first, then the names in them
        dst.ChangeAndTell(() => // nobody hears of it while half of it is there
        {
            for (int y = 0; y < size.Y && cells; y++)
            for (int z = 0; z <= size.Z; z++)
            for (int x = 0; x <= size.X; x++)
            {
                var local = new Int3(x, y, z);
                var from = origin + local;
                if (x < size.X && z < size.Z)
                {
                    var kind = CellKind.At(src, from);
                    kind = kind with { Solid = Mat(kind.Solid), FillMat = Mat(kind.FillMat), Floor = Mat(kind.Floor) };
                    var to = transform.MapCell(local, size) + at;
                    if (replace) LevelOps.SetCell(dst, to, kind);
                    else if (!kind.IsEmpty)
                    {
                        if (kind.Solid != MaterialTable.Air) LevelOps.SetSolid(dst, to, kind.Solid, kind.Shape);
                        if (kind.FillAmt != 0)
                        {
                            if (dst.IsFullSolid(to))
                            {
                                fillLost++;
                                firstLost ??= to;
                            }
                            else LevelOps.SetFill(dst, to, kind.FillMat, kind.FillAmt);
                        }
                        if (kind.Floor != MaterialTable.Air) LevelOps.SetFace(dst, to, Axis.Y, kind.Floor);
                    }
                }
                // Walls on the far sides of the box belong to cells just outside it.
                if (z < size.Z) CopyWall(Axis.X);
                if (x < size.X) CopyWall(Axis.Z);

                void CopyWall(Axis axis)
                {
                    ushort mat = Mat(src.GetFace(from, axis));
                    if (mat == MaterialTable.Air && !replace) return;
                    var (cell, turnedAxis) = transform.MapFace(local, axis, size);
                    LevelOps.SetFace(dst, cell + at, turnedAxis, mat);
                }
            }
            // A roof on the highest layer is the floor of the cells above the box. What the
            // fragment has there comes with it; where it has none, what lies above stays.
            for (int z = 0; z < size.Z && cells; z++)
            for (int x = 0; x < size.X; x++)
            {
                var local = new Int3(x, size.Y, z);
                ushort mat = Mat(src.GetFace(origin + local, Axis.Y));
                if (mat != MaterialTable.Air) LevelOps.SetFace(dst, transform.MapCell(local, size) + at, Axis.Y, mat);
            }

            foreach (var z in prefab.Zones.All)
            {
                string name = Rename(z.Name);
                Zones.Put(new Zone(name, z.Boxes.Select(b => Box3.Of(Cell(b.Min), Cell(b.Max))), z.Tags, NamedData.Renamed(z.Data, RenameRef)));
                say.Add(() => Zones.Tell(name));
            }
            foreach (var m in prefab.Markers.All)
            {
                string name = Rename(m.Name);
                Markers.Put(new Marker(name, Cell(m.Cell), Turn(m.Facing), NamedData.Renamed(m.Data, RenameRef)));
                say.Add(() => Markers.Tell(name));
            }
            foreach (var r in prefab.Routes.All)
            {
                string name = Rename(r.Name);
                Routes.Put(new Route(name,
                    r.Points.Select(p => new RoutePoint(Cell(p.Cell), Turn(p.Facing), p.Marker == null ? null : Rename(p.Marker))),
                    NamedData.Renamed(r.Data, RenameRef)));
                say.Add(() => Routes.Tell(name));
            }
            foreach (var o in objects) Add(o);
            foreach (var t in traps) Add(t);
        },
        () =>
        {
            if (owed == null) TellAll(dst, say, loads);
        });
        return new StampResult(fillLost, firstLost);
    }

    /// <summary>Says all that is owed, also if a listener fails. One of them may load a file, and then the rest is void.</summary>
    internal static void TellAll(World world, List<Action> say, int loads) => PlaceEvents.Finish(errors =>
    {
        foreach (var one in say)
        {
            if (world.LoadCount != loads) return;
            try { one(); }
            catch (Exception e) { errors.Add(e); }
        }
    });

    /// <summary>
    /// How far what an object stands for reaches from its cell, as the level's world knows
    /// the type; and whether it has a direction even when none is written.
    /// </summary>
    private (Int3 Extent, bool Turns) Extent(LevelObject o)
    {
        if (!World.EntityDefs.TryGet(o.Type, out var def)) return LevelMovers.Knows(o.Type) ? (LevelMovers.Extent(o), true) : (Int3.Zero, false);
        if (def.FaceMounted && o.Face is { } side)
        {
            // A row of faces from the object's cell on: along x on a north or south side, along z on an east or west one.
            int along = def.Size.X - 1;
            return (side switch
            {
                Side.North or Side.South => new Int3(along, 0, 0),
                Side.East or Side.West => new Int3(0, 0, along),
                _ => new Int3(along, 0, def.Size.Z - 1),
            }, false);
        }
        if (def.FaceMounted) return (Int3.Zero, false);
        var size = EntityStore.Turned(def, (o.Facing ?? 0) / 90);
        return (new Int3(size.X - 1, 0, size.Z - 1), true);
    }

    /// <summary>For each material id of a fragment's table that the fragment uses, the id of the material of that name here.</summary>
    private static ushort[] MaterialsByName(Level prefab, MaterialTable here)
    {
        var there = prefab.World.Materials;
        var ids = new ushort[there.Count];
        var seen = new bool[there.Count];
        void Use(ushort id)
        {
            if (id == MaterialTable.Air || seen[id]) return;
            seen[id] = true;
            var def = there[id];
            if (!here.TryId(def.Name, out ushort mine))
                throw new ArgumentException($"it uses the material '{def.Name}', which this level does not have");
            if (here[mine].Kind != def.Kind)
                throw new ArgumentException($"its material '{def.Name}' is {def.Kind.ToString().ToLowerInvariant()}, but here '{def.Name}' is {here[mine].Kind.ToString().ToLowerInvariant()}");
            ids[id] = mine;
        }
        var b = prefab.Bounds;
        var w = prefab.World;
        for (int y = b.Min.Y; y <= b.Max.Y + 1; y++)
        for (int z = b.Min.Z; z <= b.Max.Z + 1; z++)
        for (int x = b.Min.X; x <= b.Max.X + 1; x++)
        {
            var p = new Int3(x, y, z);
            bool inX = x <= b.Max.X, inY = y <= b.Max.Y, inZ = z <= b.Max.Z;
            if (inX && inZ) Use(w.GetFace(p, Axis.Y));
            if (!inY) continue;
            if (inX && inZ)
            {
                Use(w.GetSolid(p));
                var (mat, amt) = w.GetFill(p);
                if (amt != 0) Use(mat);
            }
            if (inZ) Use(w.GetFace(p, Axis.X));
            if (inX) Use(w.GetFace(p, Axis.Z));
        }
        return ids;
    }

    // ---- objects ----

    /// <summary>
    /// Hands every object to the factory registered for its type, in the order they are
    /// listed, and returns those no factory wanted, for the game to deal with or complain about.
    /// A factory may add and remove objects: one removed before its turn is skipped, and one
    /// added on the way waits for the next call. If one loads a file into the world, the rest are left.
    /// </summary>
    public List<LevelObject> Build(LevelObjectFactories factories)
    {
        var unhandled = new List<LevelObject>();
        int loads = World.LoadCount;
        using var building = World.Telling();
        foreach (var o in ObjectsToBuild())
        {
            if (World.LoadCount != loads) break;
            if (!factories.TryBuild(this, o)) unhandled.Add(o);
        }
        return unhandled;
    }
}

/// <summary>What a stamp could not do.</summary>
/// <param name="FillLost">In how many cells the fragment's fill met a full block and was left out.</param>
/// <param name="FirstFillLost">The first such cell.</param>
public readonly record struct StampResult(int FillLost, Int3? FirstFillLost);

/// <summary>
/// Who makes what out of the objects of a level. A layer that knows how to make doors, lamps
/// or guards registers itself under the type names it understands, so the level code needs to
/// know none of them.
/// </summary>
public sealed class LevelObjectFactories
{
    private readonly Dictionary<string, Action<Level, LevelObject>> _byType = new(StringComparer.Ordinal);
    private Action<Level, LevelObject>? _fallback;

    public LevelObjectFactories Register(string type, Action<Level, LevelObject> build)
    {
        _byType[type] = build;
        return this;
    }

    /// <summary>A factory for every type nobody registered.</summary>
    public LevelObjectFactories RegisterFallback(Action<Level, LevelObject> build)
    {
        _fallback = build;
        return this;
    }

    public bool Handles(string type) => _fallback != null || _byType.ContainsKey(type);

    internal bool TryBuild(Level level, LevelObject obj)
    {
        if (_byType.TryGetValue(obj.Type, out var build)) build(level, obj);
        else if (_fallback != null) _fallback(level, obj);
        else return false;
        return true;
    }
}

/// <summary>Edits that only touch the world where something differs, so that empty space creates no chunks.</summary>
internal static class LevelOps
{
    public static void SetSolid(World w, Int3 p, ushort mat, CellShape shape)
    {
        if (mat == MaterialTable.Air) shape = CellShape.Full;
        if (w.GetSolid(p) == mat && w.GetShape(p) == shape) return;
        w.SetSolid(p, mat, shape);
    }

    public static void SetFace(World w, Int3 p, Axis axis, ushort mat)
    {
        if (w.GetFace(p, axis) != mat) w.SetFace(p, axis, mat);
    }

    public static void SetFill(World w, Int3 p, ushort mat, byte amt)
    {
        var (m, a) = w.GetFill(p);
        if (amt == 0 ? a == 0 : m == mat && a == amt) return;
        w.SetFill(p, mat, amt);
    }

    public static void SetCell(World w, Int3 p, CellKind kind)
    {
        SetSolid(w, p, kind.Solid, kind.Shape);
        SetFill(w, p, kind.FillMat, kind.FillAmt);
        SetFace(w, p, Axis.Y, kind.Floor);
    }
}
