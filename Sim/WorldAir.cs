namespace Sim;

// Temperature and gas layers of the world. Neither marks chunks dirty nor raises Changed:
// they do not alter the mesh. Views poll TemperatureVersion / GasVersion and read
// GasCells() or TemperatureCells() instead.
public sealed partial class World
{
    /// <summary>Temperature is stored in steps of 1/32 °C.</summary>
    public const int TemperatureScale = 32;
    /// <summary>Largest difference from ambient a cell can hold, in °C.</summary>
    public const int MaxTemperatureDelta = 1000;

    /// <summary>Gas is stored in steps of 1/256 of a concentration unit; see <see cref="GasLayer"/>.</summary>
    public const int GasScale = 256;
    /// <summary>Most gas a cell can hold, in 1/<see cref="GasScale"/> units (just under 256 units).</summary>
    public const int GasMax = ushort.MaxValue;

    private int _thermalChunks;
    private int _gasLayers;
    private SkyCover? _sky;

    /// <summary>
    /// Temperature in °C of every cell that nothing has heated or cooled. Cells store their
    /// difference from it, so changing it shifts the whole world at once.
    /// </summary>
    public int AmbientTemperature
    {
        get => (int)Math.Floor(_ambientUnits / (double)TemperatureScale);
        set => AmbientTemperatureUnits = value * TemperatureScale;
    }

    /// <summary>
    /// The ambient temperature in 1/<see cref="TemperatureScale"/> °C, for weather that needs
    /// fractions of a degree. <see cref="AmbientTemperature"/> reads it rounded down.
    /// </summary>
    public int AmbientTemperatureUnits
    {
        get => _ambientUnits;
        set
        {
            if (_ambientUnits == value) return;
            _ambientUnits = value;
            TemperatureVersion++;
            using (Telling()) AmbientChanged?.Invoke();
        }
    }
    private int _ambientUnits = DefaultAmbientUnits;

    /// <summary>The ambient temperature of a new world, and of one loaded from a file too old to hold one: −5 °C.</summary>
    public const int DefaultAmbientUnits = -5 * TemperatureScale;

    /// <summary>The ambient temperature in °C, fractions included.</summary>
    public float AmbientCelsius
    {
        get => _ambientUnits / (float)TemperatureScale;
        set => AmbientTemperatureUnits = (int)MathF.Round(value * TemperatureScale);
    }

    /// <summary>Raised when <see cref="AmbientTemperature"/> changes.</summary>
    public event Action? AmbientChanged;

    /// <summary>Goes up whenever any temperature changes; lets a view know when to look again.</summary>
    public long TemperatureVersion { get; internal set; }
    /// <summary>Goes up whenever any gas changes; lets a view know when to redraw gas.</summary>
    public long GasVersion { get; internal set; }

    /// <summary>Raised when temperature is set from outside the simulation (not for every diffusion step).</summary>
    public event Action<Int3>? TemperatureChanged;
    internal event Action<Int3>? TemperatureChangedNow; // see ChangedNow
    /// <summary>Raised when gas is set or added from outside the gas simulation (not for every flow).</summary>
    public event Action<Int3>? GasChanged;
    internal event Action<Int3>? GasChangedNow;
    /// <summary>
    /// Raised by loading a save once its cells are in place, but before any saved state is
    /// (<see cref="AttachState(string, int, Action{BinaryWriter}, Func{BinaryReader, int, Action})"/>):
    /// for whoever keeps something about the old content. See <see cref="Loaded"/> for afterwards.
    /// </summary>
    public event Action? Reloaded;
    /// <summary>
    /// Raised by loading a save when everything is in place: cells and every block of saved
    /// state, whatever the names of the blocks, so that agents, entities, turns and a game's
    /// own data can refer to each other. This is where a game whose block holds ids looks them
    /// up. If something could not be put in place the event is raised all the same, before
    /// loading throws. State attached only afterwards is not waited for.
    /// </summary>
    public event Action? Loaded;

    internal bool AnyTemperature => _thermalChunks > 0;
    internal bool AnyGas => _gasLayers > 0;

    /// <summary>Tells every subscriber, even if one of them fails; failures are added to the list.</summary>
    internal void RaiseReloaded(List<Exception> errors) => Raise(Reloaded, errors);

    /// <summary>As <see cref="RaiseReloaded"/>.</summary>
    internal void RaiseLoaded(List<Exception> errors) => Raise(Loaded, errors);

    private static void Raise(Action? listeners, List<Exception> errors)
    {
        if (listeners == null) return;
        foreach (Action handler in listeners.GetInvocationList())
        {
            try { handler(); }
            catch (Exception ex) { errors.Add(ex); }
        }
    }

    private int _extentChunks = -1;
    private Int3 _extentMin, _extentMax;

    /// <summary>
    /// True if the cell lies inside the box around all existing chunks. Heat and gas spread
    /// into empty chunks of that box, creating them; beyond it they are lost, which keeps a
    /// chimney from building chunks into the sky.
    /// </summary>
    internal bool InExtent(Int3 p) => ChunkInExtent(ChunkOf(p));

    /// <summary><see cref="InExtent"/> for a chunk coordinate.</summary>
    internal bool ChunkInExtent(Int3 cc)
    {
        if (_extentChunks != _chunks.Count) FindExtent();
        return cc.X >= _extentMin.X && cc.X <= _extentMax.X
            && cc.Y >= _extentMin.Y && cc.Y <= _extentMax.Y
            && cc.Z >= _extentMin.Z && cc.Z <= _extentMax.Z;
    }

    private void FindExtent()
    {
        _extentChunks = _chunks.Count;
        var min = new Int3(int.MaxValue, int.MaxValue, int.MaxValue);
        var max = new Int3(int.MinValue, int.MinValue, int.MinValue);
        foreach (var cc in _chunks.Keys)
        {
            min = new Int3(Math.Min(min.X, cc.X), Math.Min(min.Y, cc.Y), Math.Min(min.Z, cc.Z));
            max = new Int3(Math.Max(max.X, cc.X), Math.Max(max.Y, cc.Y), Math.Max(max.Z, cc.Z));
        }
        _extentMin = min;
        _extentMax = max;
    }

    // ---- temperature ----

    /// <summary>Temperature of a cell in 1/<see cref="TemperatureScale"/> °C.</summary>
    public int GetTemperatureUnits(Int3 p)
    {
        int ambient = _ambientUnits;
        if (_thermalChunks == 0 || !_chunks.TryGetValue(ChunkOf(p), out var c) || c.Temp == null) return ambient;
        return ambient + c.Temp[LocalIndex(p)];
    }

    /// <summary>Temperature of a cell in °C.</summary>
    public float GetTemperature(Int3 p) => GetTemperatureUnits(p) / (float)TemperatureScale;

    /// <summary>Sets the temperature of a cell in 1/<see cref="TemperatureScale"/> °C; it then spreads and decays.</summary>
    public void SetTemperatureUnits(Int3 p, int units)
    {
        int limit = MaxTemperatureDelta * TemperatureScale;
        int delta = Math.Clamp(units - _ambientUnits, -limit, limit);
        if (delta == 0 && (!_chunks.TryGetValue(ChunkOf(p), out var existing) || existing.Temp == null)) return;
        var c = GetOrCreateChunk(ChunkOf(p));
        var temp = TempOf(c);
        int i = LocalIndex(p);
        if (temp[i] == delta) return;
        temp[i] = (short)delta;
        TemperatureVersion++;
        Tell(Event.Temperature, p);
    }

    /// <summary>Sets the temperature of a cell in °C.</summary>
    public void SetTemperature(Int3 p, float celsius) =>
        SetTemperatureUnits(p, (int)MathF.Round(celsius * TemperatureScale));

    /// <summary>Every cell whose temperature differs from ambient, in °C.</summary>
    public IEnumerable<(Int3 Cell, float Celsius)> TemperatureCells()
    {
        float ambient = AmbientCelsius;
        foreach (var (cc, chunk) in _chunks)
        {
            var temp = chunk.Temp;
            if (temp == null) continue;
            for (int i = 0; i < Chunk.Volume; i++)
                if (temp[i] != 0) yield return (CellAt(cc, i), ambient + temp[i] / (float)TemperatureScale);
        }
    }

    internal short[] TempOf(Chunk c)
    {
        if (c.Temp == null)
        {
            c.Temp = new short[Chunk.Volume];
            _thermalChunks++;
        }
        return c.Temp;
    }

    // ---- gas ----

    /// <summary>Concentration of one gas in a cell, 0–255 (rounded down).</summary>
    public byte GetGas(Int3 p, ushort mat) => (byte)(GetGasFine(p, mat) / GasScale);

    /// <summary>Concentration of one gas in a cell in 1/<see cref="GasScale"/> units, 0–65535.</summary>
    public int GetGasFine(Int3 p, ushort mat)
    {
        if (_gasLayers == 0 || !_chunks.TryGetValue(ChunkOf(p), out var c)) return 0;
        return c.GasFor(mat)?.Amt[LocalIndex(p)] ?? 0;
    }

    /// <summary>Sets the concentration of one gas in a cell. Ignored if the cell is a full solid.</summary>
    public void SetGas(Int3 p, ushort mat, byte amt)
    {
        RequireGas(mat);
        if (amt == 0 && GetGasFine(p, mat) == 0) return;
        var c = GetOrCreateChunk(ChunkOf(p));
        int i = LocalIndex(p);
        if (c.Solid[i] != MaterialTable.Air && c.Shape[i] == (byte)CellShape.Full) return;
        var layer = GasLayerOf(c, mat);
        if (layer.Amt[i] == amt * GasScale) return;
        WriteGas(layer, i, amt * GasScale);
        GasVersion++;
        Tell(Event.Gas, p);
    }

    /// <summary>
    /// Emits gas into a cell, in whole units. Returns how much was added: a cell holds at
    /// most 255 of each gas, and a full solid holds none.
    /// </summary>
    public int AddGas(Int3 p, ushort mat, int amount)
    {
        RequireGas(mat);
        if (amount <= 0) return 0;
        var c = GetOrCreateChunk(ChunkOf(p));
        int i = LocalIndex(p);
        if (c.Solid[i] != MaterialTable.Air && c.Shape[i] == (byte)CellShape.Full) return 0;
        var layer = GasLayerOf(c, mat);
        int added = Math.Min(amount, (GasMax - layer.Amt[i]) / GasScale);
        if (added == 0) return 0;
        WriteGas(layer, i, layer.Amt[i] + added * GasScale);
        GasVersion++;
        Tell(Event.Gas, p);
        return added;
    }

    /// <summary>
    /// Every cell holding at least one unit of a gas, one entry per gas in it, with the
    /// concentration 1–255. For drawing gas as particles or volumes.
    /// </summary>
    public IEnumerable<(Int3 Cell, ushort Mat, byte Amt)> GasCells()
    {
        if (_gasLayers == 0) yield break;
        foreach (var (cc, chunk) in _chunks)
        {
            if (chunk.Gas == null) continue;
            foreach (var layer in chunk.Gas)
            {
                if (layer.Count == 0) continue;
                var amt = layer.Amt;
                for (int i = 0; i < Chunk.Volume; i++)
                    if (amt[i] >= GasScale) yield return (CellAt(cc, i), layer.Mat, (byte)(amt[i] / GasScale));
            }
        }
    }

    /// <summary>Exact sum of one gas over the whole world, in 1/<see cref="GasScale"/> units.</summary>
    public long TotalGasFine(ushort mat)
    {
        long sum = 0;
        if (_gasLayers == 0) return 0;
        foreach (var chunk in _chunks.Values)
        {
            if (chunk.GasFor(mat) is not { Count: > 0 } layer) continue;
            foreach (ushort a in layer.Amt) sum += a;
        }
        return sum;
    }

    internal GasLayer GasLayerOf(Chunk c, ushort mat)
    {
        if (c.GasFor(mat) is { } layer) return layer;
        _gasLayers++;
        return c.GasForOrCreate(mat);
    }

    internal static void WriteGas(GasLayer layer, int i, int amt)
    {
        int old = layer.Amt[i];
        if (old == amt) return;
        if (old == 0) layer.Count++;
        else if (amt == 0) layer.Count--;
        layer.Amt[i] = (ushort)amt;
    }

    private void ClearGas(Chunk c, int i)
    {
        bool any = false;
        foreach (var layer in c.Gas!)
        {
            if (layer.Amt[i] == 0) continue;
            WriteGas(layer, i, 0);
            any = true;
        }
        if (any) GasVersion++;
    }

    private void RequireGas(ushort mat)
    {
        if (Materials[mat].Kind != MaterialKind.Gas)
            throw new ArgumentException($"Material '{Materials[mat].Name}' is not a gas");
    }

    internal static Int3 CellAt(Int3 cc, int i) => new(
        (cc.X << Chunk.Bits) + (i & Chunk.Mask),
        (cc.Y << Chunk.Bits) + (i >> (2 * Chunk.Bits)),
        (cc.Z << Chunk.Bits) + ((i >> Chunk.Bits) & Chunk.Mask));

    // ---- sky ----

    /// <summary>
    /// The one definition of what closes a column against the sky, used by everything that
    /// comes down from above (precipitation, thaw, evaporation) or asks whether a cell is
    /// outdoors. A full block closes its own cell: what falls lands in the cell above it. A
    /// half block and a thin floor close everything below but leave their own cell open: what
    /// falls lands in that cell, on top of them.
    /// </summary>
    public ColumnCover CoverAt(Int3 p)
    {
        if (!_chunks.TryGetValue(ChunkOf(p), out var c)) return ColumnCover.None;
        int i = LocalIndex(p);
        if (c.Solid[i] != MaterialTable.Air)
            return c.Shape[i] == (byte)CellShape.Full ? ColumnCover.Block : ColumnCover.Floor;
        return c.FaceY[i] != MaterialTable.Air ? ColumnCover.Floor : ColumnCover.None;
    }

    /// <summary>What a cell does to what comes down from the sky: as <see cref="CoverAt"/>, but a grating (<see cref="MaterialDef.Grated"/>) covers nothing.</summary>
    internal ColumnCover SkyCoverAt(Int3 p)
    {
        var cover = CoverAt(p);
        return cover == ColumnCover.Floor && Materials.AnyGrated && GetSolid(p) == MaterialTable.Air && !Materials.Closes(GetFace(p, Axis.Y)) ? ColumnCover.None : cover;
    }

    /// <summary>
    /// How high something thrown up from a cell can get in that cell's column: the height of
    /// the highest cell it can enter without passing through cover (see <see cref="CoverAt"/>),
    /// at most <paramref name="rise"/> cells above <paramref name="from"/>. A full block, a
    /// half block or a thin floor in the cell above stops it, since each closes that cell's
    /// underside; under the open sky the answer is <c>from.Y + rise</c>. What is in
    /// <paramref name="from"/> itself does not count: the throw starts there.
    /// A throw into a neighbouring column passes over at this height, so
    /// <see cref="MaterialSim.Deposit"/> from it lands nothing on a roof from underneath.
    /// </summary>
    public int HighestOpenAbove(Int3 from, int rise)
    {
        int y = from.Y;
        for (int top = from.Y + Math.Max(rise, 0); y < top; y++)
            if (CoverAt(new Int3(from.X, y + 1, from.Z)) != ColumnCover.None) break;
        return y;
    }

    /// <summary>True if fill in the cell rests on something in the cell itself: a half block or a thin floor.</summary>
    public bool HasFloorIn(Int3 p) => CoverAt(p) == ColumnCover.Floor;

    /// <summary>
    /// True if fill in the cell cannot fall out of it: it has a floor (<see cref="HasFloorIn"/>), or a shut hatch lies in
    /// the opening. Nothing comes up through that either.
    /// </summary>
    public bool HoldsFillUp(Int3 p) => HasFloorIn(p) || Blockers != null && Entities.FaceBlocksMovement(p, Axis.Y);

    /// <summary>The same for one sort of fill: a grating holds only what is too coarse for it.</summary>
    internal bool HoldsFillUp(Int3 p, ushort fill) =>
        HasFloorIn(p) && (GetSolid(p) != MaterialTable.Air || Materials.Holds(GetFace(p, Axis.Y), fill)) || Blockers != null && Entities.FaceBlocksMovement(p, Axis.Y);

    /// <summary>Is there a thin wall, or going up or down a floor, between two neighbouring cells that holds a fill back?</summary>
    internal bool HoldsBack(Int3 a, Int3 b, ushort fill)
    {
        if (a.Y == b.Y) return Materials.Holds(GetFace(b.X != a.X ? b.X > a.X ? b : a : b.Z > a.Z ? b : a, b.X != a.X ? Axis.X : Axis.Z), fill);
        var upper = a.Y > b.Y ? a : b;
        return HasFloorIn(upper) && (GetSolid(upper) != MaterialTable.Air || Materials.Holds(GetFace(upper, Axis.Y), fill));
    }

    /// <summary>
    /// True if no full block, half block or thin floor lies above the cell (see
    /// <see cref="CoverAt"/>), so it is outdoors: heat there is lost to the air and gas blows
    /// away. Fill lying on a roof of half blocks is outdoors; the room under it is not.
    /// Cached per column.
    /// </summary>
    public bool IsExposedToSky(Int3 p) => Sky.Exposed(p);

    private SkyCover Sky => _sky ??= new SkyCover(this);

    /// <summary>
    /// For a pass over many cells of a chunk: the height below which cells are under cover, for
    /// each of its columns (index <c>lx | lz &lt;&lt; Chunk.Bits</c>), or <see cref="CoverUnknown"/>
    /// where nobody has asked <see cref="IsExposedToSky"/> yet. Always up to date.
    /// </summary>
    internal int[] CoverOf(Chunk c) => c.Cover ??= Sky.ColumnsOf(c.Place.X, c.Place.Z);

    internal const int CoverUnknown = int.MaxValue;

    /// <summary>
    /// For each column that was asked about, the height below which cells are under cover.
    /// Kept up to date from world changes; columns nobody asked about cost nothing.
    /// </summary>
    private sealed class SkyCover
    {
        private readonly World _world;
        /// <summary>By chunk coordinate (Y is 0), one height per column. An array stays as long as there are chunks in its column: they hold on to it.</summary>
        private readonly Dictionary<Int3, int[]> _cover = new();

        public SkyCover(World world)
        {
            _world = world;
            world.ChangedNow += OnChanged;
            world.Reloaded += Forget;
        }

        private void Forget()
        {
            // Chunks of the new world may hold on to their columns already; those of the old one alone go.
            var there = new HashSet<Int3>();
            foreach (var cc in _world._chunks.Keys) there.Add(new Int3(cc.X, 0, cc.Z));
            foreach (var (place, columns) in _cover)
                if (there.Contains(place)) Array.Fill(columns, CoverUnknown);
                else _cover.Remove(place);
        }

        public int[] ColumnsOf(int cx, int cz)
        {
            var key = new Int3(cx, 0, cz);
            if (!_cover.TryGetValue(key, out var columns))
            {
                _cover[key] = columns = new int[Chunk.Size * Chunk.Size];
                Array.Fill(columns, CoverUnknown);
            }
            return columns;
        }

        private static int Index(int x, int z) => (x & Chunk.Mask) | (z & Chunk.Mask) << Chunk.Bits;

        public bool Exposed(Int3 p)
        {
            ref int cover = ref ColumnsOf(p.X >> Chunk.Bits, p.Z >> Chunk.Bits)[Index(p.X, p.Z)];
            if (cover == CoverUnknown) cover = Scan(p.X, p.Z);
            return p.Y >= cover;
        }

        /// <summary>What a single cell contributes: the height below which it puts cells under cover.</summary>
        private int CoverOf(Int3 p) => _world.SkyCoverAt(p) switch
        {
            ColumnCover.Block => p.Y + 1,
            ColumnCover.Floor => p.Y,
            _ => int.MinValue,
        };

        private int Scan(int x, int z)
        {
            if (_world._chunks.Count == 0) return int.MinValue;
            if (_world._extentChunks != _world._chunks.Count) _world.FindExtent();
            int top = (_world._extentMax.Y << Chunk.Bits) + Chunk.Mask, bottom = _world._extentMin.Y << Chunk.Bits;
            for (int y = top; y >= bottom; y--)
            {
                int cover = CoverOf(new Int3(x, y, z));
                if (cover != int.MinValue) return cover;
            }
            return int.MinValue;
        }

        private void OnChanged(Int3 p)
        {
            if (!_cover.TryGetValue(new Int3(p.X >> Chunk.Bits, 0, p.Z >> Chunk.Bits), out var columns)) return;
            ref int cover = ref columns[Index(p.X, p.Z)];
            if (cover == CoverUnknown) return;
            if (p.Y + 1 < cover) return; // below the cover: cannot change it
            int here = CoverOf(p);
            if (here > cover) cover = here;
            else if (here < cover && (cover == p.Y || cover == p.Y + 1)) cover = CoverUnknown; // the cover itself went; rescan on demand
        }
    }
}
