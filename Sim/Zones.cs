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

    public long CellCount => IsValid ? ((long)Max.X - Min.X + 1) * ((long)Max.Y - Min.Y + 1) * ((long)Max.Z - Min.Z + 1) : 0;

    /// <summary>Cells along each axis. Only for a box no wider than the number range (2,147,483,647 cells); see <see cref="CellCount"/> for any box.</summary>
    public Int3 Size => new(Max.X - Min.X + 1, Max.Y - Min.Y + 1, Max.Z - Min.Z + 1);

    public bool Contains(Box3 b) => Contains(b.Min) && Contains(b.Max);

    public Box3 Union(Box3 b) => new(
        new Int3(Math.Min(Min.X, b.Min.X), Math.Min(Min.Y, b.Min.Y), Math.Min(Min.Z, b.Min.Z)),
        new Int3(Math.Max(Max.X, b.Max.X), Math.Max(Max.Y, b.Max.Y), Math.Max(Max.Z, b.Max.Z)));

    /// <summary>What is left of the box without the cells of another: up to six boxes that have no cell in common. The world without the house is all round the house.</summary>
    public IEnumerable<Box3> Without(Box3 hole)
    {
        Int3 low = new(Math.Max(Min.X, hole.Min.X), Math.Max(Min.Y, hole.Min.Y), Math.Max(Min.Z, hole.Min.Z));
        Int3 high = new(Math.Min(Max.X, hole.Max.X), Math.Min(Max.Y, hole.Max.Y), Math.Min(Max.Z, hole.Max.Z));
        if (!new Box3(low, high).IsValid) { yield return this; yield break; }
        if (low.Y > Min.Y) yield return this with { Max = Max with { Y = low.Y - 1 } };
        if (high.Y < Max.Y) yield return this with { Min = Min with { Y = high.Y + 1 } };
        if (low.Z > Min.Z) yield return new(new(Min.X, low.Y, Min.Z), new(Max.X, high.Y, low.Z - 1));
        if (high.Z < Max.Z) yield return new(new(Min.X, low.Y, high.Z + 1), new(Max.X, high.Y, Max.Z));
        if (low.X > Min.X) yield return new(new(Min.X, low.Y, low.Z), new(low.X - 1, high.Y, high.Z));
        if (high.X < Max.X) yield return new(new(high.X + 1, low.Y, low.Z), new(Max.X, high.Y, high.Z));
    }

    /// <summary>Every cell, by y, then z, then x.</summary>
    public IEnumerable<Int3> Cells()
    {
        // Counted in long, so that a box reaching the end of the number range still ends.
        for (long y = Min.Y; y <= Max.Y; y++)
        for (long z = Min.Z; z <= Max.Z; z++)
        for (long x = Min.X; x <= Max.X; x++)
            yield return new Int3((int)x, (int)y, (int)z);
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
        _tags = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var tag in tags ?? [])
            _tags.Add(tag ?? throw new ArgumentException($"Zone '{name}' has a tag that is null", nameof(tags)));
        _data = NamedData.Copy(data);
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
    // Zones too large to list chunk by chunk ("the whole map"), by name; asked on every lookup.
    private Zone[] _wide = [];

    /// <summary>A zone touching more chunks than this is not indexed by chunk but looked at on every lookup.</summary>
    public const int MaxIndexedChunks = 512;

    public int Count => _byName.Count;

    /// <summary>Raised after a zone was added, replaced or removed, with its name.</summary>
    public event Action<string>? Changed;

    /// <summary>All zones, by name.</summary>
    public IReadOnlyList<Zone> All => _ordered ??= _byName.Values.ToArray();

    /// <summary>Adds a zone, or replaces the one of the same name.</summary>
    public void Set(Zone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        Put(zone);
        Tell(zone.Name);
    }

    /// <summary><see cref="Set"/> without telling anybody; <see cref="Tell"/> is then owed.</summary>
    internal void Put(Zone zone)
    {
        _byName[zone.Name] = zone;
        Forget();
    }

    internal void Tell(string name) { using (Of?.Telling()) Changed?.Invoke(name); }
    /// <summary>The world it belongs to.</summary>
    internal World? Of { private get; set; }

    public bool Remove(string name)
    {
        if (!_byName.Remove(name)) return false;
        Forget();
        Tell(name);
        return true;
    }

    /// <summary><see cref="Remove"/> without telling anybody; <see cref="Tell(string)"/> is then owed.</summary>
    internal bool Take(string name)
    {
        if (!_byName.Remove(name)) return false;
        Forget();
        return true;
    }

    /// <summary>Removes every zone, then tells of each; every listener hears every name even if one of them fails.</summary>
    public void Clear() => PlaceEvents.Finish(errors => Tell(Swap([]), errors));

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
        (_byChunk ??= BuildIndex()).TryGetValue(World.ChunkOf(cell), out var near);
        int i = 0, j = 0;
        while (Next(near, ref i, ref j) is { } zone)
            if (zone.Contains(cell)) into.Add(zone);
    }

    /// <summary>The first zone by name that has the tag and holds the cell, or null.</summary>
    public Zone? FirstAt(Int3 cell, string tag)
    {
        if (_byName.Count == 0) return null;
        (_byChunk ??= BuildIndex()).TryGetValue(World.ChunkOf(cell), out var near);
        int i = 0, j = 0;
        while (Next(near, ref i, ref j) is { } zone)
            if (zone.HasTag(tag) && zone.Contains(cell)) return zone;
        return null;
    }

    /// <summary>The zones of a chunk and the wide ones together, by name.</summary>
    private Zone? Next(Zone[]? near, ref int i, ref int j)
    {
        bool hasNear = near != null && i < near.Length, hasWide = j < _wide.Length;
        if (!hasNear && !hasWide) return null;
        if (hasNear && (!hasWide || string.CompareOrdinal(near![i].Name, _wide[j].Name) < 0)) return near![i++];
        return _wide[j++];
    }

    public bool Has(string name) => _byName.ContainsKey(name);

    private void Forget()
    {
        _ordered = null;
        _byChunk = null;
        _wide = [];
    }

    private Dictionary<Int3, Zone[]> BuildIndex()
    {
        var lists = new Dictionary<Int3, List<Zone>>();
        var wide = new List<Zone>();
        foreach (var zone in All)
        {
            long chunks = 0;
            foreach (var box in zone.Boxes)
            {
                Int3 lo = World.ChunkOf(box.Min), hi = World.ChunkOf(box.Max);
                chunks += ((long)hi.X - lo.X + 1) * ((long)hi.Y - lo.Y + 1) * ((long)hi.Z - lo.Z + 1);
                if (chunks > MaxIndexedChunks) break;
            }
            if (chunks > MaxIndexedChunks)
            {
                wide.Add(zone);
                continue;
            }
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
        }
        var index = new Dictionary<Int3, Zone[]>(lists.Count);
        foreach (var (key, list) in lists) index[key] = list.ToArray();
        _wide = wide.ToArray();
        return index;
    }

    /// <summary>
    /// Puts another set in the place of this one without telling anybody, and returns the
    /// names that <see cref="Tell"/> is then owed: every one that was there or is there now.
    /// </summary>
    internal SortedSet<string> Swap(IReadOnlyList<Zone> zones)
    {
        var names = new SortedSet<string>(_byName.Keys, StringComparer.Ordinal);
        _byName.Clear();
        foreach (var zone in zones)
        {
            _byName[zone.Name] = zone;
            names.Add(zone.Name);
        }
        Forget();
        return names;
    }

    internal void Tell(IEnumerable<string> names, List<Exception> errors) => PlaceEvents.Raise(Of, Changed, names, errors);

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
    // However a point is made, it holds a direction of 0 to 359 or none, and a marker name or none:
    // the forms a save can hold, so that every point comes back from a save equal to itself.
    public int? Facing { get; init => field = Normal(value); } = Normal(Facing);
    public string? Marker { get; init => field = string.IsNullOrEmpty(value) ? null : value; } = string.IsNullOrEmpty(Marker) ? null : Marker;

    private static int? Normal(int? degrees) => degrees is { } f ? Levels.Facing.Normalize(f) : null;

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
        Put(item);
        Tell(NameOf(item));
    }

    /// <summary><see cref="Set"/> without telling anybody; <see cref="Tell(string)"/> is then owed.</summary>
    internal void Put(T item)
    {
        _byName[NameOf(item)] = item;
        _ordered = null;
    }

    internal void Tell(string name) { using (Of?.Telling()) Changed?.Invoke(name); }
    /// <summary>The world it belongs to.</summary>
    internal World? Of { private get; set; }

    public bool Remove(string name)
    {
        if (!_byName.Remove(name)) return false;
        _ordered = null;
        Tell(name);
        return true;
    }

    /// <summary><see cref="Remove"/> without telling anybody; <see cref="Tell(string)"/> is then owed.</summary>
    internal bool Take(string name)
    {
        if (!_byName.Remove(name)) return false;
        _ordered = null;
        return true;
    }

    /// <summary>Removes every one, then tells of each; every listener hears every name even if one of them fails.</summary>
    public void Clear() => PlaceEvents.Finish(errors => Tell(Swap(Array.Empty<T>()), errors));

    public bool Has(string name) => _byName.ContainsKey(name);
    public bool TryGet(string name, out T item) => _byName.TryGetValue(name, out item!);

    /// <summary>The one of that name; throws if there is none.</summary>
    public T this[string name] =>
        _byName.TryGetValue(name, out var item) ? item : throw new KeyNotFoundException($"There is no {Kind} named '{name}'");

    /// <summary>
    /// Puts another set in the place of this one without telling anybody, and returns the
    /// names that <see cref="Tell"/> is then owed: every one that was there or is there now.
    /// </summary>
    internal SortedSet<string> Swap(IReadOnlyList<T> items)
    {
        var names = new SortedSet<string>(_byName.Keys, StringComparer.Ordinal);
        _byName.Clear();
        foreach (var item in items)
        {
            _byName[NameOf(item)] = item;
            names.Add(NameOf(item));
        }
        _ordered = null;
        return names;
    }

    internal void Tell(IEnumerable<string> names, List<Exception> errors) => PlaceEvents.Raise(Of, Changed, names, errors);
}

/// <summary>Telling listeners of many changes at once, such that one failing does not keep the others from hearing.</summary>
internal static class PlaceEvents
{
    public static void Raise(World? of, Action<string>? changed, IEnumerable<string> names, List<Exception> errors)
    {
        if (changed == null) return;
        var handlers = changed.GetInvocationList();
        using var telling = of?.Telling();
        foreach (string name in names)
        foreach (Action<string> handler in handlers)
        {
            try { handler(name); }
            catch (Exception ex) { errors.Add(ex); }
        }
    }

    /// <summary>Runs something that collects failures and throws them once it is through: the one, or all of them together.</summary>
    public static void Finish(Action<List<Exception>> work)
    {
        var errors = new List<Exception>();
        work(errors);
        if (errors.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(errors[0]).Throw();
        if (errors.Count > 1) throw new AggregateException("Several listeners failed", errors);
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

    /// <summary>What a state value names, found by that name or, if it is written as a reference in a level (<c>hoist=@coal</c>), by the name it refers to.</summary>
    internal static T? Named<T>(string text, Func<string, T?> find) where T : class => find(text) ?? (text.StartsWith('@') ? find(text[1..]) : null);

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
            foreach (var pair in data)
                copy[pair.Key] = pair.Value ?? throw new ArgumentException($"The data value of '{pair.Key}' is null; use an empty text instead", nameof(data));
        return copy;
    }
}

public sealed partial class World
{
    /// <summary>Key and layout version of the state block that holds zones, markers and routes.</summary>
    public const string PlacesStateKey = "places";
    public const int PlacesLayoutVersion = 1;

    /// <summary>
    /// The named regions of this world. Together with <see cref="Markers"/> and
    /// <see cref="Routes"/> they are part of every save, in the state block <c>places</c>. A
    /// loaded file says all of them: its block is checked before the load changes anything,
    /// and a file without one (from before the block existed) leaves none.
    /// </summary>
    public ZoneSet Zones { get; } = new();

    /// <summary>The named points of this world. Saved as <see cref="Zones"/> are.</summary>
    public MarkerSet Markers { get; } = new();

    /// <summary>The named routes of this world. Saved as <see cref="Zones"/> are.</summary>
    public RouteSet Routes { get; } = new();

    private void AttachPlaces()
    {
        Zones.Of = Markers.Of = Routes.Of = this;
        // A file with a block leaves the change to the block; a file without one leaves no places.
        Reloaded += () =>
        {
            if (!IsLoadingState(PlacesStateKey)) PutPlaces([], [], []);
        };
        AttachState(PlacesStateKey, PlacesLayoutVersion,
            w => PlacesBlock.Save(w, Zones, Markers, Routes),
            (r, version) =>
            {
                var (zones, markers, routes) = PlacesBlock.Read(r, version);
                return () => PutPlaces(zones, markers, routes);
            });
        Loaded += TellOfPlaces;
    }

    // The names a load has changed and not yet told of, per kind.
    private (SortedSet<string> Zones, SortedSet<string> Markers, SortedSet<string> Routes)? _placesToTell;

    /// <summary>
    /// Replaces all places at once and without a word. The listeners are told on
    /// <see cref="Loaded"/>, when everything else of the file is in place too.
    /// </summary>
    private void PutPlaces(List<Zone> zones, List<Marker> markers, List<Route> routes)
    {
        var names = (Zones.Swap(zones), Markers.Swap(markers), Routes.Swap(routes));
        if (_placesToTell is { } owed)
        {
            names.Item1.UnionWith(owed.Zones);
            names.Item2.UnionWith(owed.Markers);
            names.Item3.UnionWith(owed.Routes);
        }
        _placesToTell = names;
    }

    /// <summary>
    /// Tells of every name a load took away or brought: zones, then markers, then routes.
    /// Whoever hears of one finds everything of the file in place, and may load another.
    /// Every listener hears every name, even if one of them fails; what failed is thrown at
    /// the end.
    /// </summary>
    private void TellOfPlaces()
    {
        if (_placesToTell is not { } names) return;
        _placesToTell = null;
        PlaceEvents.Finish(errors =>
        {
            Zones.Tell(names.Zones, errors);
            Markers.Tell(names.Markers, errors);
            Routes.Tell(names.Routes, errors);
        });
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
            Write(w, zone.Name);
            w.Write(zone.Tags.Count);
            foreach (var tag in zone.Tags) Write(w, tag);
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
            Write(w, m.Name);
            WriteCell(w, m.Cell);
            w.Write(m.Facing ?? -1);
            WriteData(w, m.Data);
        }
        w.Write(routes.Count);
        foreach (var route in routes.All)
        {
            Write(w, route.Name);
            WriteData(w, route.Data);
            w.Write(route.Points.Count);
            foreach (var p in route.Points)
            {
                WriteCell(w, p.Cell);
                w.Write(p.Facing ?? -1);
                Write(w, p.Marker ?? "");
            }
        }
    }

    /// <summary>Reads and checks the whole block without changing anything.</summary>
    public static (List<Zone> Zones, List<Marker> Markers, List<Route> Routes) Read(BinaryReader r, int version)
    {
        _ = version; // one layout so far
        var newZones = new List<Zone>();
        // Everything is in the order a save writes it, so a block that is accepted is saved again as it was.
        string? last = null;
        int count = Count(r, 18, "zones");
        for (int i = 0; i < count; i++)
        {
            string name = Name(r, ref last, "zone");
            var tags = new string[Count(r, 4, "tags")];
            for (int k = 0; k < tags.Length; k++)
            {
                tags[k] = Text(r);
                if (k > 0 && string.CompareOrdinal(tags[k - 1], tags[k]) >= 0)
                    throw new InvalidDataException($"Places block: the tags of zone '{name}' are out of order");
            }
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
        last = null;
        count = Count(r, 21, "markers");
        for (int i = 0; i < count; i++)
        {
            string name = Name(r, ref last, "marker");
            var cell = ReadCell(r);
            int? facing = ReadFacing(r);
            newMarkers.Add(new Marker(name, cell, facing, ReadData(r)));
        }

        var newRoutes = new List<Route>();
        last = null;
        count = Count(r, 9, "routes");
        for (int i = 0; i < count; i++)
        {
            string name = Name(r, ref last, "route");
            var data = ReadData(r);
            var points = new RoutePoint[Count(r, 17, "route points")];
            if (points.Length == 0) throw new InvalidDataException($"Places block: route '{name}' has no point");
            for (int k = 0; k < points.Length; k++)
            {
                var cell = ReadCell(r);
                int? facing = ReadFacing(r);
                string marker = Text(r);
                points[k] = new RoutePoint(cell, facing, marker.Length == 0 ? null : marker);
            }
            newRoutes.Add(new Route(name, points, data));
        }

        return (newZones, newMarkers, newRoutes);
    }

    // Text is stored as its UTF-16 units, so that any string a name or value can be comes
    // back as it was: an encoding would turn a broken surrogate pair into something else.
    private static void Write(BinaryWriter w, string text)
    {
        w.Write(text.Length);
        foreach (char c in text) w.Write((ushort)c);
    }

    private static string Text(BinaryReader r)
    {
        int n = r.ReadInt32();
        if (n < 0 || (long)n * 2 > r.BaseStream.Length - r.BaseStream.Position)
            throw new InvalidDataException($"Places block: impossible length of a text ({n})");
        return string.Create(n, r, static (span, reader) =>
        {
            for (int i = 0; i < span.Length; i++) span[i] = (char)reader.ReadUInt16();
        });
    }

    private static int Count(BinaryReader r, int bytesEach, string what)
    {
        int n = r.ReadInt32();
        if (n < 0 || (long)n * bytesEach > r.BaseStream.Length - r.BaseStream.Position)
            throw new InvalidDataException($"Places block: impossible number of {what} ({n})");
        return n;
    }

    private static string Name(BinaryReader r, ref string? last, string what)
    {
        string name = Text(r);
        if (name.Length == 0) throw new InvalidDataException($"Places block: a {what} without a name");
        if (last != null && string.CompareOrdinal(last, name) >= 0)
            throw new InvalidDataException($"Places block: {what} '{name}' appears twice or out of order");
        return last = name;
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
            Write(w, key);
            Write(w, value);
        }
    }

    private static SortedDictionary<string, string> ReadData(BinaryReader r)
    {
        var data = new SortedDictionary<string, string>(StringComparer.Ordinal);
        int n = Count(r, 8, "data entries");
        string? last = null;
        for (int i = 0; i < n; i++)
        {
            string key = Text(r);
            if (last != null && string.CompareOrdinal(last, key) >= 0)
                throw new InvalidDataException($"Places block: data key '{key}' appears twice or out of order");
            data[last = key] = Text(r);
        }
        return data;
    }
}
