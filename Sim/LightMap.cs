namespace Sim;

/// <summary>
/// Sparse light levels: an ambient level plus point lights, each lighting the
/// cells within its radius that it has a clear line to. Light is blocked by
/// exactly what blocks sight.
///
/// Each light keeps its own small field. A change to the world near a light only
/// marks that light stale; the field is recomputed the next time it is asked for.
/// The map listens to <see cref="World.Changed"/>, so call <see cref="Dispose"/>
/// when it is no longer needed, and <see cref="InvalidateAll"/> after replacing
/// the world's content wholesale (loading a save does not raise Changed).
/// </summary>
public sealed class LightMap : IDisposable
{
    /// <summary>Largest radius a light may have, in cells.</summary>
    public const int MaxRadius = 32;

    private sealed class Light
    {
        public Int3 Cell;
        public int Radius;
        public byte Intensity;
        public byte[]? Field;
        public bool Stale = true;
    }

    private readonly World _world;
    private readonly Dictionary<int, Light> _lights = new();
    /// <summary>Lights whose reach (plus one cell) overlaps each chunk.</summary>
    private readonly Dictionary<Int3, List<Light>> _byChunk = new();
    private int _nextId = 1;
    /// <summary>Lamps count downwards, so that the ids a game gets do not depend on them.</summary>
    private int _nextLampId = -1;
    private byte _ambient;

    /// <param name="world">The world to light.</param>
    /// <param name="ambient">
    /// The light everywhere, 0 (dark) to 255. A map made here starts dark; the simulation's own,
    /// <see cref="Simulation.Lights"/>, starts at 255 so that placing a lamp does not darken a world.
    /// </param>
    public LightMap(World world, byte ambient = 0)
    {
        _world = world;
        _ambient = ambient;
        _world.ChangedNow += OnWorldChanged;
        // A door opening or closing changes what a light reaches just as a wall does.
        _world.Entities.BlockingChangedNow += OnWorldChanged;
        _world.Entities.Reset += InvalidateAll;
    }

    /// <summary>Light present everywhere, including inside closed rooms (0–255).</summary>
    public byte Ambient
    {
        get => _ambient;
        set
        {
            if (_ambient == value) return;
            _ambient = value;
            Version++;
        }
    }

    /// <summary>
    /// Goes up whenever a level read from this map before may no longer hold: a light added,
    /// moved or removed, the ambient level changed, or the world changed near a light. Whoever
    /// keeps levels (a view, say) compares it instead of asking for every cell again. It may
    /// go up although nothing looks different. Not saved.
    /// </summary>
    public long Version { get; private set; }

    public int Count => _lights.Count;

    /// <summary>How many light fields have been computed so far; for tests and profiling.</summary>
    public int Recomputes { get; private set; }

    /// <summary>
    /// Adds a point light at the centre of a cell and returns its id.
    /// It gives <paramref name="intensity"/> in its own cell, falling off linearly
    /// to nothing at <paramref name="radius"/> metres.
    /// </summary>
    public int AddLight(Int3 cell, int radius, byte intensity)
    {
        if (radius < 1 || radius > MaxRadius)
            throw new ArgumentOutOfRangeException(nameof(radius), $"Light radius must be 1..{MaxRadius}");
        return Add(_nextId++, cell, radius, intensity);
    }

    /// <summary>A light that follows from an entity: not saved here, and with an id below 0.</summary>
    internal int AddLamp(Int3 cell, int radius, byte intensity) => Add(_nextLampId--, cell, radius, intensity);

    private int Add(int id, Int3 cell, int radius, byte intensity)
    {
        var light = new Light { Cell = cell, Radius = radius, Intensity = intensity };
        _lights[id] = light;
        Index(light, add: true);
        Version++;
        return id;
    }

    public bool RemoveLight(int id)
    {
        if (!_lights.Remove(id, out var light)) return false;
        Index(light, add: false);
        Version++;
        return true;
    }

    /// <summary>Moves a light (a carried lantern). Returns false if there is no such light.</summary>
    public bool MoveLight(int id, Int3 cell)
    {
        if (!_lights.TryGetValue(id, out var light)) return false;
        if (light.Cell == cell) return true;
        Index(light, add: false);
        light.Cell = cell;
        light.Stale = true;
        Index(light, add: true);
        Version++;
        return true;
    }

    /// <summary>Marks every light stale, e.g. after a world was loaded.</summary>
    public void InvalidateAll()
    {
        foreach (var light in _lights.Values) light.Stale = true;
        Version++;
    }

    // ---- saving, for the simulation's own map ----

    /// <summary>What of a map is saved: the ambient level and the lights a game added, with their ids.</summary>
    internal sealed record Saved(byte Ambient, int NextId, List<(int Id, Int3 Cell, int Radius, byte Intensity)> Lights);

    internal void Save(BinaryWriter w)
    {
        w.Write(_ambient);
        w.Write(_nextId);
        var own = _lights.Where(l => l.Key > 0).OrderBy(l => l.Key).ToList();
        w.Write(own.Count);
        foreach (var (id, light) in own)
        {
            w.Write(id);
            w.Write(light.Cell.X); w.Write(light.Cell.Y); w.Write(light.Cell.Z);
            w.Write((byte)light.Radius);
            w.Write(light.Intensity);
        }
    }

    /// <summary>Reads and checks what <see cref="Save"/> wrote; changes nothing.</summary>
    internal static Saved Read(BinaryReader r)
    {
        byte ambient = r.ReadByte();
        int nextId = r.ReadInt32(), count = r.ReadInt32();
        if (nextId < 1 || count < 0 || count >= nextId) throw new InvalidDataException("The lights are damaged");
        var lights = new List<(int, Int3, int, byte)>();
        for (int i = 0, last = 0; i < count; i++)
        {
            int id = r.ReadInt32();
            var cell = new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
            int radius = r.ReadByte();
            byte intensity = r.ReadByte();
            if (id <= last || id >= nextId || radius < 1 || radius > MaxRadius) throw new InvalidDataException("A light is damaged");
            lights.Add((id, cell, radius, intensity));
            last = id;
        }
        return new Saved(ambient, nextId, lights);
    }

    /// <summary>Puts saved lights in place of those a game added. Lamps are left alone.</summary>
    internal void Restore(Saved saved)
    {
        foreach (int id in _lights.Keys.Where(id => id > 0).ToList()) RemoveLight(id);
        Ambient = saved.Ambient;
        _nextId = saved.NextId;
        foreach (var (id, cell, radius, intensity) in saved.Lights) Add(id, cell, radius, intensity);
    }

    /// <summary>
    /// Light level in a cell, 0–255: ambient plus every light that reaches it, capped.
    /// Full solids only ever have the ambient level.
    /// </summary>
    public byte LightAt(Int3 cell)
    {
        int total = Ambient;
        if (_byChunk.TryGetValue(World.ChunkOf(cell), out var list))
        {
            foreach (var light in list)
            {
                int r = light.Radius;
                int dx = cell.X - light.Cell.X, dy = cell.Y - light.Cell.Y, dz = cell.Z - light.Cell.Z;
                if (dx < -r || dx > r || dy < -r || dy > r || dz < -r || dz > r) continue;
                if (light.Stale || light.Field == null) Compute(light);
                int side = 2 * r + 1;
                total += light.Field![(dx + r) + (dz + r) * side + (dy + r) * side * side];
            }
        }
        return (byte)Math.Min(total, 255);
    }

    public void Dispose()
    {
        _world.ChangedNow -= OnWorldChanged;
        _world.Entities.BlockingChangedNow -= OnWorldChanged;
        _world.Entities.Reset -= InvalidateAll;
    }

    private void OnWorldChanged(Int3 p)
    {
        if (!_byChunk.TryGetValue(World.ChunkOf(p), out var list)) return;
        foreach (var light in list)
        {
            if (light.Stale) continue;
            int r = light.Radius + 1; // a face on the far side of the outermost lit cell still matters
            if (Math.Abs(p.X - light.Cell.X) <= r && Math.Abs(p.Y - light.Cell.Y) <= r && Math.Abs(p.Z - light.Cell.Z) <= r)
            {
                light.Stale = true;
                Version++;
            }
        }
    }

    private void Index(Light light, bool add)
    {
        int r = light.Radius + 1;
        var lo = World.ChunkOf(new Int3(light.Cell.X - r, light.Cell.Y - r, light.Cell.Z - r));
        var hi = World.ChunkOf(new Int3(light.Cell.X + r, light.Cell.Y + r, light.Cell.Z + r));
        for (int cy = lo.Y; cy <= hi.Y; cy++)
        for (int cz = lo.Z; cz <= hi.Z; cz++)
        for (int cx = lo.X; cx <= hi.X; cx++)
        {
            var key = new Int3(cx, cy, cz);
            if (add)
            {
                if (!_byChunk.TryGetValue(key, out var list)) _byChunk[key] = list = new List<Light>();
                list.Add(light);
            }
            else if (_byChunk.TryGetValue(key, out var list))
            {
                list.Remove(light);
                if (list.Count == 0) _byChunk.Remove(key);
            }
        }
    }

    private void Compute(Light light)
    {
        int r = light.Radius, side = 2 * r + 1;
        var field = light.Field;
        if (field == null || field.Length != side * side * side) field = new byte[side * side * side];
        else Array.Clear(field);

        var reader = new CellReader(_world);
        var c = light.Cell;
        double lx = c.X + 0.5, ly = c.Y + 0.5, lz = c.Z + 0.5;
        for (int dy = -r; dy <= r; dy++)
        for (int dz = -r; dz <= r; dz++)
        for (int dx = -r; dx <= r; dx++)
        {
            double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            int level = (int)Math.Round(light.Intensity * (1 - d / r));
            if (level <= 0) continue;
            int x = c.X + dx, y = c.Y + dy, z = c.Z + dz;
            if (reader.OpaqueHeight(x, y, z) >= 1) continue;
            if (!Occlusion.Clear(ref reader, lx, ly, lz, x + 0.5, y + 0.5, z + 0.5, skipA: true, skipB: true)) continue;
            field[(dx + r) + (dz + r) * side + (dy + r) * side * side] = (byte)level;
        }

        light.Field = field;
        light.Stale = false;
        Recomputes++;
    }
}
