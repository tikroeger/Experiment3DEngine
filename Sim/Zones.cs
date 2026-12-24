namespace Sim;

/// <summary>A box of cells; both corners are part of it.</summary>
public readonly record struct Box3(Int3 Min, Int3 Max)
{
    /// <summary>The box spanned by two cells, in whatever order they are given.</summary>
    public static Box3 Of(Int3 a, Int3 b) => new(
        new Int3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z)),
        new Int3(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z)));

    public bool IsValid => Min.X <= Max.X && Min.Y <= Max.Y && Min.Z <= Max.Z;

    public bool Contains(Int3 c) =>
        c.X >= Min.X && c.X <= Max.X && c.Y >= Min.Y && c.Y <= Max.Y && c.Z >= Min.Z && c.Z <= Max.Z;

    public long CellCount => IsValid ? (long)(Max.X - Min.X + 1) * (Max.Y - Min.Y + 1) * (Max.Z - Min.Z + 1) : 0;

    /// <summary>Cells along each axis.</summary>
    public Int3 Size => new(Max.X - Min.X + 1, Max.Y - Min.Y + 1, Max.Z - Min.Z + 1);

    public bool Contains(Box3 b) => Contains(b.Min) && Contains(b.Max);

    public Box3 Union(Box3 b) => new(
        new Int3(Math.Min(Min.X, b.Min.X), Math.Min(Min.Y, b.Min.Y), Math.Min(Min.Z, b.Min.Z)),
        new Int3(Math.Max(Max.X, b.Max.X), Math.Max(Max.Y, b.Max.Y), Math.Max(Max.Z, b.Max.Z)));

    /// <summary>Every cell, by y, then z, then x.</summary>
    public IEnumerable<Int3> Cells()
    {
        for (int y = Min.Y; y <= Max.Y; y++)
        for (int z = Min.Z; z <= Max.Z; z++)
        for (int x = Min.X; x <= Max.X; x++)
            yield return new Int3(x, y, z);
    }
}

/// <summary>
/// A named part of the world: one or more boxes of cells, with tags and free extra data.
/// The engine attaches no meaning to a zone; levels define them and games, triggers and AI
/// refer to them by name (a room, a job area, a street, a trap's plate). This is the one
/// type for named regions: other subsystems refer to it and do not define their own.
/// A zone does not change once made; to change one, replace it in its <see cref="ZoneSet"/>.
/// </summary>
public sealed class Zone
{
    private readonly Box3[] _boxes;
    private readonly SortedSet<string> _tags;
    private readonly SortedDictionary<string, string> _data;

    public Zone(string name, IEnumerable<Box3> boxes, IEnumerable<string>? tags = null,
        IEnumerable<KeyValuePair<string, string>>? data = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(boxes);
        Name = name;
        _boxes = boxes.ToArray();
        if (_boxes.Length == 0) throw new ArgumentException("A zone needs at least one box", nameof(boxes));
        var min = _boxes[0].Min;
        var max = _boxes[0].Max;
        foreach (var b in _boxes)
        {
            if (!b.IsValid) throw new ArgumentException($"Zone '{name}' has a box whose corners are the wrong way round", nameof(boxes));
            min = new Int3(Math.Min(min.X, b.Min.X), Math.Min(min.Y, b.Min.Y), Math.Min(min.Z, b.Min.Z));
            max = new Int3(Math.Max(max.X, b.Max.X), Math.Max(max.Y, b.Max.Y), Math.Max(max.Z, b.Max.Z));
        }
        Bounds = new Box3(min, max);
        _tags = new SortedSet<string>(tags ?? [], StringComparer.Ordinal);
        _data = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (data != null)
            foreach (var pair in data) _data[pair.Key] = pair.Value;
    }

    public string Name { get; }
    /// <summary>The boxes, in the order given. They may overlap.</summary>
    public IReadOnlyList<Box3> Boxes => _boxes;
    /// <summary>The smallest box holding all of the zone.</summary>
    public Box3 Bounds { get; }
    /// <summary>Tags, in ordinal order.</summary>
    public IReadOnlyCollection<string> Tags => _tags;
    /// <summary>Free extra data, by key in ordinal order.</summary>
    public IReadOnlyDictionary<string, string> Data => _data;

    public bool HasTag(string tag) => _tags.Contains(tag);

    public bool Contains(Int3 cell)
    {
        if (!Bounds.Contains(cell)) return false;
        foreach (var b in _boxes)
            if (b.Contains(cell)) return true;
        return false;
    }

    /// <summary>Every cell once, box by box in the order given.</summary>
    public IEnumerable<Int3> Cells()
    {
        for (int i = 0; i < _boxes.Length; i++)
            foreach (var c in _boxes[i].Cells())
            {
                bool earlier = false;
                for (int k = 0; k < i && !earlier; k++) earlier = _boxes[k].Contains(c);
                if (!earlier) yield return c;
            }
    }
}

/// <summary>
/// The zones of a world, by name. Everything it hands out is in ordinal order of the names,
/// so that whatever is built on it stays deterministic.
/// </summary>
public sealed class ZoneSet
{
    private readonly SortedDictionary<string, Zone> _byName = new(StringComparer.Ordinal);
    private Zone[]? _ordered;
    // Per chunk, the zones whose boxes touch it, by name. Built when a cell is first asked for.
    private Dictionary<Int3, Zone[]>? _byChunk;

    public int Count => _byName.Count;

    /// <summary>Raised after a zone was added, replaced or removed, with its name.</summary>
    public event Action<string>? Changed;

    /// <summary>All zones, by name.</summary>
    public IReadOnlyList<Zone> All => _ordered ??= _byName.Values.ToArray();

    /// <summary>Adds a zone, or replaces the one of the same name.</summary>
    public void Set(Zone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        _byName[zone.Name] = zone;
        Forget();
        Changed?.Invoke(zone.Name);
    }

    public bool Remove(string name)
    {
        if (!_byName.Remove(name)) return false;
        Forget();
        Changed?.Invoke(name);
        return true;
    }

    public void Clear()
    {
        if (_byName.Count == 0) return;
        var names = _byName.Keys.ToArray();
        _byName.Clear();
        Forget();
        foreach (var name in names) Changed?.Invoke(name);
    }

    public bool TryGet(string name, out Zone zone) => _byName.TryGetValue(name, out zone!);

    /// <summary>The zone of that name; throws if there is none.</summary>
    public Zone this[string name] =>
        _byName.TryGetValue(name, out var zone) ? zone : throw new KeyNotFoundException($"There is no zone named '{name}'");

    /// <summary>
    /// Adds every zone holding the cell to <paramref name="into"/>, by name. Allocates nothing
    /// itself, and looks only at the zones that touch the cell's chunk, so it can be asked for
    /// every agent on every tick.
    /// </summary>
    public void At(Int3 cell, List<Zone> into)
    {
        if (_byName.Count == 0) return;
        if (!(_byChunk ??= BuildIndex()).TryGetValue(World.ChunkOf(cell), out var near)) return;
        foreach (var zone in near)
            if (zone.Contains(cell)) into.Add(zone);
    }

    /// <summary>The first zone by name that has the tag and holds the cell, or null.</summary>
    public Zone? FirstAt(Int3 cell, string tag)
    {
        if (_byName.Count == 0) return null;
        if (!(_byChunk ??= BuildIndex()).TryGetValue(World.ChunkOf(cell), out var near)) return null;
        foreach (var zone in near)
            if (zone.HasTag(tag) && zone.Contains(cell)) return zone;
        return null;
    }

    public bool Has(string name) => _byName.ContainsKey(name);

    private void Forget()
    {
        _ordered = null;
        _byChunk = null;
    }

    private Dictionary<Int3, Zone[]> BuildIndex()
    {
        var lists = new Dictionary<Int3, List<Zone>>();
        foreach (var zone in All)
        foreach (var box in zone.Boxes)
        {
            Int3 lo = World.ChunkOf(box.Min), hi = World.ChunkOf(box.Max);
            for (int y = lo.Y; y <= hi.Y; y++)
            for (int z = lo.Z; z <= hi.Z; z++)
            for (int x = lo.X; x <= hi.X; x++)
            {
                var key = new Int3(x, y, z);
                if (!lists.TryGetValue(key, out var list)) lists[key] = list = new List<Zone>();
                if (list.Count == 0 || !ReferenceEquals(list[^1], zone)) list.Add(zone);
            }
        }
        var index = new Dictionary<Int3, Zone[]>(lists.Count);
        foreach (var (key, list) in lists) index[key] = list.ToArray();
        return index;
    }

    /// <summary>Puts a loaded set in the place of this one.</summary>
    internal void ReplaceAll(IReadOnlyList<Zone> zones)
    {
        var names = new SortedSet<string>(_byName.Keys, StringComparer.Ordinal);
        _byName.Clear();
        foreach (var zone in zones)
        {
            _byName[zone.Name] = zone;
            names.Add(zone.Name);
        }
        Forget();
        foreach (var name in names) Changed?.Invoke(name);
    }

    /// <summary>Whether the named zone exists and holds the cell.</summary>
    public bool Contains(string name, Int3 cell) => _byName.TryGetValue(name, out var zone) && zone.Contains(cell);
}

/// <summary>
/// A named point of the world: a spawn point, a bed, a bus stop, with a direction if it has
/// one and free extra data. Like a <see cref="Zone"/> it means nothing to the engine and does
/// not change once made.
/// </summary>
public sealed class Marker
{
    private readonly SortedDictionary<string, string> _data;

    public Marker(string name, Int3 cell, int? facing = null, IEnumerable<KeyValuePair<string, string>>? data = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        Name = name;
        Cell = cell;
        Facing = facing is { } f ? Levels.Facing.Normalize(f) : null;
        _data = NamedData.Copy(data);
    }

    public string Name { get; }
    public Int3 Cell { get; }
    /// <summary>Whole degrees clockwise from north (−z) seen from above, as in <see cref="Levels.Facing"/>; null if the place has no direction.</summary>
    public int? Facing { get; }
    /// <summary>The direction the way <see cref="Agent.Facing"/> has it, or null.</summary>
    public double? FacingRadians => Facing is { } f ? Levels.Facing.ToRadians(f) : null;
    public IReadOnlyDictionary<string, string> Data => _data;
}

/// <summary>One stop of a <see cref="Route"/>.</summary>
/// <param name="Facing">Which way to look there, in degrees as in <see cref="Levels.Facing"/>, if it matters.</param>
/// <param name="Marker">The name of the marker the stop was taken from, if it was given as one.</param>
public readonly record struct RoutePoint(Int3 Cell, int? Facing = null, string? Marker = null)
{
    public double? FacingRadians => Facing is { } f ? Levels.Facing.ToRadians(f) : null;
}

/// <summary>A named, ordered list of points: a patrol, a stroll, a delivery round. Does not change once made.</summary>
public sealed class Route
{
    private readonly RoutePoint[] _points;
    private readonly SortedDictionary<string, string> _data;

    public Route(string name, IEnumerable<RoutePoint> points, IEnumerable<KeyValuePair<string, string>>? data = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(points);
        Name = name;
        _points = points.ToArray();
        if (_points.Length == 0) throw new ArgumentException("A route needs at least one point", nameof(points));
        _data = NamedData.Copy(data);
    }

    public string Name { get; }
    public IReadOnlyList<RoutePoint> Points => _points;
    public IEnumerable<Int3> Cells => _points.Select(p => p.Cell);
    public IReadOnlyDictionary<string, string> Data => _data;
}

/// <summary>Named things of one kind, by name in ordinal order: the shape <see cref="ZoneSet"/> has, for markers and routes.</summary>
public abstract class NamedSet<T> where T : class
{
    private readonly SortedDictionary<string, T> _byName = new(StringComparer.Ordinal);
    private T[]? _ordered;

    private protected abstract string NameOf(T item);
    private protected abstract string Kind { get; }

    public int Count => _byName.Count;
    /// <summary>Raised after one was added, replaced or removed, with its name.</summary>
    public event Action<string>? Changed;
    /// <summary>All of them, by name.</summary>
    public IReadOnlyList<T> All => _ordered ??= _byName.Values.ToArray();

    /// <summary>Adds one, or replaces the one of the same name.</summary>
    public void Set(T item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _byName[NameOf(item)] = item;
        _ordered = null;
        Changed?.Invoke(NameOf(item));
    }

    public bool Remove(string name)
    {
        if (!_byName.Remove(name)) return false;
        _ordered = null;
        Changed?.Invoke(name);
        return true;
    }

    public void Clear() => ReplaceAll(Array.Empty<T>());

    public bool Has(string name) => _byName.ContainsKey(name);
    public bool TryGet(string name, out T item) => _byName.TryGetValue(name, out item!);

    /// <summary>The one of that name; throws if there is none.</summary>
    public T this[string name] =>
        _byName.TryGetValue(name, out var item) ? item : throw new KeyNotFoundException($"There is no {Kind} named '{name}'");

    internal void ReplaceAll(IReadOnlyList<T> items)
    {
        var names = new SortedSet<string>(_byName.Keys, StringComparer.Ordinal);
        _byName.Clear();
        foreach (var item in items)
        {
            _byName[NameOf(item)] = item;
            names.Add(NameOf(item));
        }
        _ordered = null;
        foreach (var name in names) Changed?.Invoke(name);
    }
}

public sealed class MarkerSet : NamedSet<Marker>
{
    private protected override string NameOf(Marker item) => item.Name;
    private protected override string Kind => "marker";
}

public sealed class RouteSet : NamedSet<Route>
{
    private protected override string NameOf(Route item) => item.Name;
    private protected override string Kind => "route";
}

/// <summary>
/// Reading the free data of zones, markers, routes and level objects. Values are text. One
/// convention has a meaning: a value written <c>@name</c>, or a comma list of them, refers to
/// a marker, zone or route by name. Level files check such references when they are read.
/// </summary>
public static class NamedData
{
    public static string? Text(this IReadOnlyDictionary<string, string> data, string key) => data.TryGetValue(key, out var v) ? v : null;

    public static int Int(this IReadOnlyDictionary<string, string> data, string key, int fallback = 0) =>
        data.TryGetValue(key, out var v) && int.TryParse(v, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out int n) ? n : fallback;

    public static double Number(this IReadOnlyDictionary<string, string> data, string key, double fallback = 0) =>
        data.TryGetValue(key, out var v) && double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double n) ? n : fallback;

    public static bool Flag(this IReadOnlyDictionary<string, string> data, string key, bool fallback = false) =>
        data.TryGetValue(key, out var v) ? v is "true" or "yes" or "1" : fallback;

    /// <summary>A comma-separated value as its parts; empty if the key is missing.</summary>
    public static string[] List(this IReadOnlyDictionary<string, string> data, string key) =>
        data.TryGetValue(key, out var v) && v.Length > 0 ? v.Split(',') : Array.Empty<string>();

    /// <summary>A comma-separated list of whole numbers; parts that are not numbers count as 0.</summary>
    public static int[] Ints(this IReadOnlyDictionary<string, string> data, string key) =>
        Array.ConvertAll(data.List(key), s => int.TryParse(s, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out int n) ? n : 0);

    /// <summary>The name a value <c>@name</c> refers to, or null if the key is missing or is not one reference.</summary>
    public static string? Ref(this IReadOnlyDictionary<string, string> data, string key) =>
        data.TryGetValue(key, out var v) && References(v) is { Count: 1 } refs ? refs[0] : null;

    /// <summary>The names in a list of references <c>@a,@b</c>; empty if the value is not one.</summary>
    public static IReadOnlyList<string> Refs(this IReadOnlyDictionary<string, string> data, string key) =>
        data.TryGetValue(key, out var v) ? References(v) : Array.Empty<string>();

    /// <summary>The names a value refers to if every part of it is written <c>@name</c>; otherwise none.</summary>
    public static IReadOnlyList<string> References(string value)
    {
        if (value.Length < 2 || value[0] != '@') return Array.Empty<string>();
        var parts = value.Split(',');
        foreach (var p in parts)
            if (p.Length < 2 || p[0] != '@') return Array.Empty<string>();
        return Array.ConvertAll(parts, p => p[1..]);
    }

    /// <summary>The same data with every reference renamed.</summary>
    public static SortedDictionary<string, string> Renamed(IReadOnlyDictionary<string, string> data, Func<string, string> rename)
    {
        var copy = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in data)
        {
            var refs = References(value);
            copy[key] = refs.Count == 0 ? value : string.Join(",", refs.Select(r => "@" + rename(r)));
        }
        return copy;
    }

    internal static SortedDictionary<string, string> Copy(IEnumerable<KeyValuePair<string, string>>? data)
    {
        var copy = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (data != null)
            foreach (var pair in data) copy[pair.Key] = pair.Value;
        return copy;
    }
}

public sealed partial class World
{
    /// <summary>Key and layout version of the state block that holds zones, markers and routes.</summary>
    public const string PlacesStateKey = "places";
    public const int PlacesLayoutVersion = 1;

    private ZoneSet? _zones;
    private MarkerSet? _markers;
    private RouteSet? _routes;

    /// <summary>
    /// The named regions of this world. Together with <see cref="Markers"/> and
    /// <see cref="Routes"/> they are saved with the world, in the state block <c>places</c>,
    /// from the moment any of the three is first asked for; a world that never asks pays
    /// nothing and its saves hold no such block. A save made before this block existed leaves
    /// all three as they were, so whoever built the world sets them again after loading it.
    /// </summary>
    public ZoneSet Zones { get { AttachPlaces(); return _zones!; } }

    /// <summary>The named points of this world. Saved as <see cref="Zones"/> are.</summary>
    public MarkerSet Markers { get { AttachPlaces(); return _markers!; } }

    /// <summary>The named routes of this world. Saved as <see cref="Zones"/> are.</summary>
    public RouteSet Routes { get { AttachPlaces(); return _routes!; } }

    private void AttachPlaces()
    {
        if (_zones != null) return;
        ZoneSet zones = new();
        MarkerSet markers = new();
        RouteSet routes = new();
        // A block loaded before anybody asked is checked and put in place right here; if it is
        // bad this throws, and nothing has been set.
        AttachState(PlacesStateKey, PlacesLayoutVersion,
            w => PlacesBlock.Save(w, zones, markers, routes),
            (r, version) => PlacesBlock.Prepare(r, version, zones, markers, routes));
        _markers = markers;
        _routes = routes;
        _zones = zones;
    }
}

/// <summary>The layout of the <c>places</c> state block.</summary>
internal static class PlacesBlock
{
    public static void Save(BinaryWriter w, ZoneSet zones, MarkerSet markers, RouteSet routes)
    {
        w.Write(zones.Count);
        foreach (var zone in zones.All)
        {
            w.Write(zone.Name);
            w.Write(zone.Tags.Count);
            foreach (var tag in zone.Tags) w.Write(tag);
            WriteData(w, zone.Data);
            w.Write(zone.Boxes.Count);
            foreach (var b in zone.Boxes)
            {
                WriteCell(w, b.Min);
                WriteCell(w, b.Max);
            }
        }
        w.Write(markers.Count);
        foreach (var m in markers.All)
        {
            w.Write(m.Name);
            WriteCell(w, m.Cell);
            w.Write(m.Facing ?? -1);
            WriteData(w, m.Data);
        }
        w.Write(routes.Count);
        foreach (var route in routes.All)
        {
            w.Write(route.Name);
            WriteData(w, route.Data);
            w.Write(route.Points.Count);
            foreach (var p in route.Points)
            {
                WriteCell(w, p.Cell);
                w.Write(p.Facing ?? -1);
                w.Write(p.Marker ?? "");
            }
        }
    }

    /// <summary>Reads and checks the whole block without changing anything; the result puts it in place and cannot fail.</summary>
    public static Action Prepare(BinaryReader r, int version, ZoneSet zones, MarkerSet markers, RouteSet routes)
    {
        _ = version; // one layout so far
        var newZones = new List<Zone>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        int count = Count(r, 13, "zones");
        for (int i = 0; i < count; i++)
        {
            string name = Name(r, names, "zone");
            var tags = new string[Count(r, 1, "tags")];
            for (int k = 0; k < tags.Length; k++) tags[k] = r.ReadString();
            var data = ReadData(r);
            var boxes = new Box3[Count(r, 24, "boxes")];
            if (boxes.Length == 0) throw new InvalidDataException($"Places block: zone '{name}' has no box");
            for (int k = 0; k < boxes.Length; k++)
            {
                boxes[k] = new Box3(ReadCell(r), ReadCell(r));
                if (!boxes[k].IsValid) throw new InvalidDataException($"Places block: zone '{name}' has a box whose corners are the wrong way round");
            }
            newZones.Add(new Zone(name, boxes, tags, data));
        }

        var newMarkers = new List<Marker>();
        names.Clear();
        count = Count(r, 21, "markers");
        for (int i = 0; i < count; i++)
        {
            string name = Name(r, names, "marker");
            var cell = ReadCell(r);
            int? facing = ReadFacing(r);
            newMarkers.Add(new Marker(name, cell, facing, ReadData(r)));
        }

        var newRoutes = new List<Route>();
        names.Clear();
        count = Count(r, 9, "routes");
        for (int i = 0; i < count; i++)
        {
            string name = Name(r, names, "route");
            var data = ReadData(r);
            var points = new RoutePoint[Count(r, 17, "route points")];
            if (points.Length == 0) throw new InvalidDataException($"Places block: route '{name}' has no point");
            for (int k = 0; k < points.Length; k++)
            {
                var cell = ReadCell(r);
                int? facing = ReadFacing(r);
                string marker = r.ReadString();
                points[k] = new RoutePoint(cell, facing, marker.Length == 0 ? null : marker);
            }
            newRoutes.Add(new Route(name, points, data));
        }

        return () =>
        {
            zones.ReplaceAll(newZones);
            markers.ReplaceAll(newMarkers);
            routes.ReplaceAll(newRoutes);
        };
    }

    private static int Count(BinaryReader r, int bytesEach, string what)
    {
        int n = r.ReadInt32();
        if (n < 0 || (long)n * bytesEach > r.BaseStream.Length - r.BaseStream.Position)
            throw new InvalidDataException($"Places block: impossible number of {what} ({n})");
        return n;
    }

    private static string Name(BinaryReader r, HashSet<string> names, string what)
    {
        string name = r.ReadString();
        if (name.Length == 0) throw new InvalidDataException($"Places block: a {what} without a name");
        if (!names.Add(name)) throw new InvalidDataException($"Places block: {what} '{name}' appears twice");
        return name;
    }

    private static int? ReadFacing(BinaryReader r)
    {
        int f = r.ReadInt32();
        if (f is < -1 or >= 360) throw new InvalidDataException($"Places block: impossible direction ({f})");
        return f < 0 ? null : f;
    }

    private static void WriteCell(BinaryWriter w, Int3 c)
    {
        w.Write(c.X);
        w.Write(c.Y);
        w.Write(c.Z);
    }

    private static Int3 ReadCell(BinaryReader r) => new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());

    private static void WriteData(BinaryWriter w, IReadOnlyDictionary<string, string> data)
    {
        w.Write(data.Count);
        foreach (var (key, value) in data)
        {
            w.Write(key);
            w.Write(value);
        }
    }

    private static SortedDictionary<string, string> ReadData(BinaryReader r)
    {
        var data = new SortedDictionary<string, string>(StringComparer.Ordinal);
        int n = Count(r, 2, "data entries");
        for (int i = 0; i < n; i++)
        {
            string key = r.ReadString();
            if (!data.TryAdd(key, r.ReadString())) throw new InvalidDataException($"Places block: data key '{key}' appears twice");
        }
        return data;
    }
}
