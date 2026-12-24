namespace Sim.Levels;

/// <summary>
/// A level, or a fragment of one (a prefab): a world together with what a game needs to find
/// its way around it. Zones, markers and routes live in the world (<see cref="World.Zones"/>,
/// <see cref="World.Markers"/>, <see cref="World.Routes"/>) and are saved with it. Objects
/// and settings are read once, when a game sets the level up, and are not part of a save.
/// </summary>
public sealed class Level
{
    private readonly List<LevelObject> _objects = new();

    public Level(World world, Box3 bounds)
    {
        if (!bounds.IsValid) throw new ArgumentException("The bounds of a level have their corners the wrong way round", nameof(bounds));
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
    /// <summary>Free settings for the game: weather, look, music.</summary>
    public SortedDictionary<string, string> Settings { get; } = new(StringComparer.Ordinal);
    /// <summary>The symbols the level was written with, reused when it is written again.</summary>
    public Legend Legend { get; } = new();

    /// <summary>A level around whatever a world holds, for writing it out.</summary>
    public static Level FromWorld(World world) => new(world, LevelWriter.ContentBounds(world));

    public IEnumerable<LevelObject> ObjectsOfType(string type) => _objects.Where(o => o.Type == type);
    public void Add(LevelObject obj) => _objects.Add(obj);
    public bool Remove(LevelObject obj) => _objects.Remove(obj);

    /// <summary>True if a marker, a zone or a route has this name: what a reference <c>@name</c> may point at.</summary>
    public bool HasName(string name) => Markers.Has(name) || Routes.Has(name) || Zones.Has(name);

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
    /// brings becomes "prefix.name", and so do the references to them in its data.
    /// Throws <see cref="ArgumentException"/> if it does not fit or a name is taken; in that
    /// case nothing has been changed.
    /// </summary>
    public void Stamp(Level prefab, Int3 at, LevelTransform transform = default, StampMode mode = StampMode.Merge, string? prefix = null)
    {
        Int3 size = prefab.Bounds.Size, origin = prefab.Bounds.Min;
        Int3 turned = transform.MapSize(size);
        var target = new Box3(at, new(at.X + turned.X - 1, at.Y + turned.Y - 1, at.Z + turned.Z - 1));
        if (!Bounds.Contains(target))
            throw new ArgumentException($"it would cover {CellText.Of(target)}, which is not inside the level ({CellText.Of(Bounds)})");

        string Rename(string name) => string.IsNullOrEmpty(prefix) ? name : prefix + "." + name;
        foreach (var z in prefab.Zones.All)
            if (Zones.Has(Rename(z.Name))) throw new ArgumentException($"zone '{Rename(z.Name)}' already exists; stamp under another name with as=<prefix>");
        foreach (var m in prefab.Markers.All)
            if (Markers.Has(Rename(m.Name))) throw new ArgumentException($"marker '{Rename(m.Name)}' already exists; stamp under another name with as=<prefix>");
        foreach (var r in prefab.Routes.All)
            if (Routes.Has(Rename(r.Name))) throw new ArgumentException($"route '{Rename(r.Name)}' already exists; stamp under another name with as=<prefix>");

        Int3 Cell(Int3 world) => transform.MapCell(world - origin, size) + at;
        int? Turn(int? facing) => facing is { } f ? transform.MapFacing(f) : null;

        World src = prefab.World, dst = World;
        bool replace = mode == StampMode.Replace;
        for (int y = 0; y < size.Y; y++)
        for (int z = 0; z <= size.Z; z++)
        for (int x = 0; x <= size.X; x++)
        {
            var local = new Int3(x, y, z);
            var from = origin + local;
            if (x < size.X && z < size.Z)
            {
                var kind = CellKind.At(src, from);
                var to = transform.MapCell(local, size) + at;
                if (replace) LevelOps.SetCell(dst, to, kind);
                else if (!kind.IsEmpty)
                {
                    if (kind.Solid != MaterialTable.Air) LevelOps.SetSolid(dst, to, kind.Solid, kind.Shape);
                    if (kind.FillAmt != 0) LevelOps.SetFill(dst, to, kind.FillMat, kind.FillAmt);
                    if (kind.Floor != MaterialTable.Air) LevelOps.SetFace(dst, to, Axis.Y, kind.Floor);
                }
            }
            // Walls on the far sides of the box belong to cells just outside it.
            if (z < size.Z) CopyWall(Axis.X);
            if (x < size.X) CopyWall(Axis.Z);

            void CopyWall(Axis axis)
            {
                ushort mat = src.GetFace(from, axis);
                if (mat == MaterialTable.Air && !replace) return;
                var (cell, turnedAxis) = transform.MapFace(local, axis, size);
                LevelOps.SetFace(dst, cell + at, turnedAxis, mat);
            }
        }

        foreach (var z in prefab.Zones.All)
            Zones.Set(new Zone(Rename(z.Name), z.Boxes.Select(b => Box3.Of(Cell(b.Min), Cell(b.Max))), z.Tags, NamedData.Renamed(z.Data, Rename)));
        foreach (var m in prefab.Markers.All)
            Markers.Set(new Marker(Rename(m.Name), Cell(m.Cell), Turn(m.Facing), NamedData.Renamed(m.Data, Rename)));
        foreach (var r in prefab.Routes.All)
            Routes.Set(new Route(Rename(r.Name),
                r.Points.Select(p => new RoutePoint(Cell(p.Cell), Turn(p.Facing), p.Marker == null ? null : Rename(p.Marker))),
                NamedData.Renamed(r.Data, Rename)));
        foreach (var o in prefab.Objects)
            _objects.Add(new LevelObject(o.Type, Cell(o.Cell), Turn(o.Facing), o.Face is { } s ? transform.MapSide(s) : null, NamedData.Renamed(o.Data, Rename)) { Line = o.Line });
    }

    // ---- objects ----

    /// <summary>
    /// Hands every object to the factory registered for its type, in the order they are
    /// listed, and returns those no factory wanted, for the game to deal with or complain about.
    /// </summary>
    public List<LevelObject> Build(LevelObjectFactories factories)
    {
        var unhandled = new List<LevelObject>();
        foreach (var o in _objects)
            if (!factories.TryBuild(this, o)) unhandled.Add(o);
        return unhandled;
    }
}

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
