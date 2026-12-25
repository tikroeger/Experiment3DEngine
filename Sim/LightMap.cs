namespace Sim;

/// <summary>
/// Sparse light levels: an ambient level plus point lights, each lighting the
/// cells within its radius that it has a clear line to. Light is blocked by
/// exactly what blocks sight.
///
/// Each light keeps its own small field. A change to the world near a light only
/// marks that light stale; the field is begun anew the next time it is asked for, and
/// each cell of it is worked out when somebody first asks about that cell. So a lamp in
/// falling snow costs a line of sight for each cell looked at, not one for each it lights.
/// The map listens to <see cref="World.Changed"/>, so call <see cref="Dispose"/>
/// when it is no longer needed, and <see cref="InvalidateAll"/> after replacing
/// the world's content wholesale (loading a save does not raise Changed).
///
/// A light somebody carries moves with every step. Its field is only begun when much of
/// it is asked for; until then each cell asked about is looked at by itself, with the same
/// result. So a guard's torch costs a few lines of sight per cell walked, not a field.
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
        /// <summary>A bit for each cell of the field that has been worked out since it was begun.</summary>
        public ulong[] Known = Array.Empty<ulong>();
        public bool Stale = true;
        /// <summary>Who carries it; null for one that stands where it was put.</summary>
        public Agent? Bearer;
        /// <summary>How it lives, if it does: the field is that of its full strength.</summary>
        public LightPlays.Playing? Play;
        /// <summary>While <see cref="Stale"/>: how many cells were looked at one by one since it was here.</summary>
        public int Asked;
    }

    private readonly World _world;
    private readonly Dictionary<int, Light> _lights = new();
    /// <summary>Lights whose reach (plus one cell) overlaps each chunk.</summary>
    private readonly Dictionary<Int3, List<Light>> _byChunk = new();
    /// <summary>Lists out of use, so that lights on the move need no new ones.</summary>
    private readonly Stack<List<Light>> _spare = new();
    /// <summary>Fields of lights that are gone, for the next of the same size: a lamp switched off and on, or taken down and put up, needs no new one.</summary>
    private readonly List<(byte[] Field, ulong[] Known)> _spareFields = new();
    private const int MostSpareFields = 8;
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
        _world.Entities.ResetNow += InvalidateAll;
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

    /// <summary>How many light fields have been begun so far; for tests and profiling.</summary>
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
    internal int AddLamp(Int3 cell, int radius, byte intensity, Agent? bearer = null) => Add(_nextLampId--, cell, radius, intensity, bearer);

    private int Add(int id, Int3 cell, int radius, byte intensity, Agent? bearer = null)
    {
        var light = new Light { Cell = cell, Radius = radius, Intensity = intensity, Bearer = bearer };
        _lights[id] = light;
        Index(light, add: true);
        Version++;
        return id;
    }

    /// <summary>Lets a lamp's light follow a play (null: burn steadily). No change of the map: a share is taken off when somebody asks.</summary>
    internal void Follow(int id, LightPlays.Playing? play)
    {
        if (_lights.TryGetValue(id, out var light)) light.Play = play;
    }

    private static int Now(Light light, int level) => light.Play == null || level == 0 ? level : level * light.Play.Share >> 8;

    public bool RemoveLight(int id)
    {
        if (!_lights.Remove(id, out var light)) return false;
        Index(light, add: false);
        if (light.Field != null)
        {
            if (_spareFields.Count == MostSpareFields) _spareFields.RemoveAt(0);
            _spareFields.Add((light.Field, light.Known));
        }
        Version++;
        return true;
    }

    /// <summary>Moves a light (a carried lantern). Returns false if there is no such light.</summary>
    public bool MoveLight(int id, Int3 cell)
    {
        if (!_lights.TryGetValue(id, out var light)) return false;
        if (light.Cell == cell) return true;
        var (from, to) = (Chunks(light.Cell, light.Radius), Chunks(cell, light.Radius));
        if (from != to) Index(light, add: false);
        light.Cell = cell;
        light.Stale = true;
        light.Asked = 0;
        if (from != to) Index(light, add: true);
        Version++;
        return true;
    }

    /// <summary>Marks every light stale, e.g. after a world was loaded.</summary>
    public void InvalidateAll()
    {
        foreach (var light in _lights.Values) (light.Stale, light.Asked) = (true, 0);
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
    public byte LightAt(Int3 cell) => (byte)Math.Min(Ambient + FromLights(cell, carried: true, null), 255);

    /// <summary>
    /// As <see cref="LightAt"/>, without the lights that somebody carries: how light a place is of
    /// itself, whoever happens to stand there with a lantern.
    /// </summary>
    public byte FixedLightAt(Int3 cell) => (byte)Math.Min(Ambient + FromLights(cell, carried: false, null), 255);

    /// <summary>What <see cref="LightAt"/> would say if this agent stood in the cell <paramref name="standing"/>, with the lights it carries.</summary>
    internal byte LightIfAt(Int3 cell, Agent who, Int3 standing)
    {
        if (who.Lamps is not { Ids.Count: > 0 } lamps || lamps.Map != this) return LightAt(cell);
        int total = Ambient + FromLights(cell, carried: true, who);
        var reader = new CellReader(_world);
        foreach (int id in lamps.Ids) total += Now(_lights[id], Level(ref reader, _lights[id], lamps.PlaceOf(standing), cell));
        return (byte)Math.Min(total, 255);
    }

    private int FromLights(Int3 cell, bool carried, Agent? but)
    {
        if (!_byChunk.TryGetValue(World.ChunkOf(cell), out var list)) return 0;
        int total = 0;
        foreach (var light in list)
        {
            if (light.Bearer != null && (!carried || light.Bearer == but)) continue;
            int r = light.Radius;
            int dx = cell.X - light.Cell.X, dy = cell.Y - light.Cell.Y, dz = cell.Z - light.Cell.Z;
            if (dx < -r || dx > r || dy < -r || dy > r || dz < -r || dz > r) continue;
            int side = 2 * r + 1;
            if (light.Stale || light.Field == null)
            {
                // One line costs about as much as each cell of the field does, of which there are some side³ / 2.
                if (light.Bearer != null && light.Asked < side * side)
                {
                    light.Asked++;
                    var reader = new CellReader(_world);
                    total += Now(light, Level(ref reader, light, light.Cell, cell));
                    continue;
                }
                Begin(light);
            }
            int i = (dx + r) + (dz + r) * side + (dy + r) * side * side;
            if ((light.Known[i >> 6] >> i & 1) == 0)
            {
                var reader = new CellReader(_world);
                light.Field![i] = Level(ref reader, light, light.Cell, cell);
                light.Known[i >> 6] |= 1UL << i;
            }
            total += Now(light, light.Field![i]);
        }
        return total;
    }

    public void Dispose()
    {
        _world.ChangedNow -= OnWorldChanged;
        _world.Entities.BlockingChangedNow -= OnWorldChanged;
        _world.Entities.ResetNow -= InvalidateAll;
    }

    private void OnWorldChanged(Int3 p)
    {
        if (!_byChunk.TryGetValue(World.ChunkOf(p), out var list)) return;
        foreach (var light in list)
        {
            if (light.Stale && light.Asked == 0) continue; // nobody has seen anything of it yet
            int r = light.Radius + 1; // a face on the far side of the outermost lit cell still matters
            if (Math.Abs(p.X - light.Cell.X) <= r && Math.Abs(p.Y - light.Cell.Y) <= r && Math.Abs(p.Z - light.Cell.Z) <= r)
            {
                light.Stale = true;
                light.Asked = 0;
                Version++;
            }
        }
    }

    /// <summary>The chunks a light's reach (plus one cell) overlaps: lowest and highest.</summary>
    private static (Int3 Low, Int3 High) Chunks(Int3 cell, int radius)
    {
        int r = radius + 1;
        return (World.ChunkOf(new Int3(cell.X - r, cell.Y - r, cell.Z - r)), World.ChunkOf(new Int3(cell.X + r, cell.Y + r, cell.Z + r)));
    }

    private void Index(Light light, bool add)
    {
        var (lo, hi) = Chunks(light.Cell, light.Radius);
        for (int cy = lo.Y; cy <= hi.Y; cy++)
        for (int cz = lo.Z; cz <= hi.Z; cz++)
        for (int cx = lo.X; cx <= hi.X; cx++)
        {
            var key = new Int3(cx, cy, cz);
            if (add)
            {
                if (!_byChunk.TryGetValue(key, out var list)) _byChunk[key] = list = _spare.Count > 0 ? _spare.Pop() : new List<Light>();
                list.Add(light);
            }
            else if (_byChunk.TryGetValue(key, out var list))
            {
                list.Remove(light);
                if (list.Count > 0) continue;
                _byChunk.Remove(key);
                _spare.Push(list);
            }
        }
    }

    /// <summary>A new field for a light, of which nothing is known yet.</summary>
    private void Begin(Light light)
    {
        int side = 2 * light.Radius + 1, cells = side * side * side;
        if (light.Field == null && _spareFields.FindIndex(f => f.Field.Length == cells) is >= 0 and var i)
        {
            (light.Field, light.Known) = _spareFields[i];
            _spareFields.RemoveAt(i);
        }
        if (light.Field == null) (light.Field, light.Known) = (new byte[cells], new ulong[cells + 63 >> 6]);
        else Array.Clear(light.Known);
        light.Stale = false;
        Recomputes++;
    }

    /// <summary>What a light gives in one cell if it is in the cell <paramref name="at"/>. The one rule, for fields and for single cells.</summary>
    private static byte Level(ref CellReader reader, Light light, Int3 at, Int3 cell)
    {
        int dx = cell.X - at.X, dy = cell.Y - at.Y, dz = cell.Z - at.Z;
        double d = Math.Sqrt((double)dx * dx + (double)dy * dy + (double)dz * dz);
        int level = (int)Math.Round(light.Intensity * (1 - d / light.Radius));
        if (level <= 0) return 0;
        if (reader.OpaqueHeight(cell.X, cell.Y, cell.Z) >= 1) return 0;
        return Occlusion.Clear(ref reader, at.X + 0.5, at.Y + 0.5, at.Z + 0.5, cell.X + 0.5, cell.Y + 0.5, cell.Z + 0.5, skipA: true, skipB: true)
            ? (byte)level : (byte)0;
    }
}

/// <summary>The lights one agent carries, as ids in the simulation's light map.</summary>
internal sealed class CarriedLamps(LightMap map, World world, Agent bearer)
{
    public LightMap Map { get; } = map;
    public List<int> Ids { get; } = new();

    /// <summary>The cell a carried light shines from: that of head and shoulders, so that it shines over whatever lies on the ground.</summary>
    public Int3 PlaceOf(Int3 standing) => Nav.HeadIn(world, standing, bearer);

    public void MoveTo(Int3 standing)
    {
        foreach (int id in Ids) Map.MoveLight(id, PlaceOf(standing));
    }
}
