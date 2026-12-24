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
}

/// <summary>
/// The zones of a world, by name. Everything it hands out is in ordinal order of the names,
/// so that whatever is built on it stays deterministic.
/// </summary>
public sealed class ZoneSet
{
    private readonly SortedDictionary<string, Zone> _byName = new(StringComparer.Ordinal);
    private Zone[]? _ordered;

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
        _ordered = null;
        Changed?.Invoke(zone.Name);
    }

    public bool Remove(string name)
    {
        if (!_byName.Remove(name)) return false;
        _ordered = null;
        Changed?.Invoke(name);
        return true;
    }

    public void Clear()
    {
        if (_byName.Count == 0) return;
        var names = _byName.Keys.ToArray();
        _byName.Clear();
        _ordered = null;
        foreach (var name in names) Changed?.Invoke(name);
    }

    public bool TryGet(string name, out Zone zone) => _byName.TryGetValue(name, out zone!);

    /// <summary>The zone of that name; throws if there is none.</summary>
    public Zone this[string name] =>
        _byName.TryGetValue(name, out var zone) ? zone : throw new KeyNotFoundException($"There is no zone named '{name}'");

    /// <summary>Adds every zone holding the cell to <paramref name="into"/>, by name. Allocates nothing itself.</summary>
    public void At(Int3 cell, List<Zone> into)
    {
        var all = All;
        for (int i = 0; i < all.Count; i++)
            if (all[i].Contains(cell)) into.Add(all[i]);
    }

    /// <summary>Whether the named zone exists and holds the cell.</summary>
    public bool Contains(string name, Int3 cell) => _byName.TryGetValue(name, out var zone) && zone.Contains(cell);
}

public sealed partial class World
{
    /// <summary>
    /// The named regions of this world. They are level data: not written into saves yet, so
    /// whoever builds the world sets them again after loading.
    /// </summary>
    public ZoneSet Zones { get; } = new();
}
