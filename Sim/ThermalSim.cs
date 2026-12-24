namespace Sim;

/// <summary>
/// Spreads heat between cells and applies the melting and boiling it causes.
///
/// Every cell has one temperature, stored as its difference from the world's ambient
/// temperature. Each step, heat is exchanged between neighbouring cells in proportion to
/// their difference and to how well the materials between them conduct; a thin wall or a
/// solid block lets through far less than open air. Cells open to the sky lose a share of
/// their difference to the air, so heat fades with distance from its source. Space beyond
/// the box around all existing chunks stays at ambient and swallows whatever heat reaches it.
///
/// Only cells near something that changed are looked at. With no heat source and nothing
/// away from ambient the step does nothing.
/// </summary>
public sealed class ThermalSim
{
    /// <summary>A registered heat source: see <see cref="SetSource"/>.</summary>
    /// <param name="TargetC">The temperature in °C the cell is moved towards.</param>
    /// <param name="MaxStepC">The most it is moved per step, in °C.</param>
    public readonly record struct HeatSource(Int3 Cell, int TargetC, int MaxStepC);

    /// <summary>Smallest difference (1/32 °C) that still moves heat when the proportional flow rounds to nothing.</summary>
    private const int MinFlowDiff = 8;
    /// <summary>Differences from ambient below this (1/32 °C) drain away by one unit a step, so everything ends at ambient exactly.</summary>
    private const int SmallDelta = World.TemperatureScale;
    private const int MaxDelta = World.MaxTemperatureDelta * World.TemperatureScale;

    private readonly World _world;
    private readonly ActiveFront _front;
    private ChunkCursor _cursor;
    private readonly SortedDictionary<long, (int TargetC, int MaxStepC)> _sources = new();
    private long _tick;

    public ThermalSim(World world)
    {
        _world = world;
        _front = new ActiveFront(world, gas: false);
        _cursor = new ChunkCursor(world);
        world.ChangedNow += OnWorldChanged;
        // A door or window opened, shut, put in or taken out: the same as a wall changing there.
        world.Entities.BlockingChangedNow += OnWorldChanged;
        world.TemperatureChangedNow += Wake;
        world.Reloaded += OnReloaded;
        _wakeDue = true; // a world built or loaded before this existed; saved state, if any, then replaces the guess
        world.AttachState("thermal", 2, SaveState, PrepareState);
    }

    // Clock, counters, work list and sources: with these a loaded world carries on exactly
    // as the saved one would have.
    private void SaveState(BinaryWriter w)
    {
        WakeIfDue();
        w.Write(_tick);
        w.Write(RemainderLost);
        w.Write(Evaporated);
        w.Write(_skyCarry);
        w.Write(_skyCarryDen);
        ActiveFront.Write(w, _front.Snapshot());
        w.Write(_sources.Count);
        foreach (var (key, source) in _sources)
        {
            w.Write(key);
            w.Write(source.TargetC);
            w.Write(source.MaxStepC);
        }
    }

    private Action PrepareState(BinaryReader r, int version)
    {
        long tick = r.ReadInt64(), lost = r.ReadInt64(), evaporated = r.ReadInt64();
        long carry = 0, carryDen = 1;
        if (version >= 2) // the weather's carry came with the ambient rate
        {
            carry = r.ReadInt64();
            carryDen = r.ReadInt64();
            if (carryDen < 1 || carry < 0 || carry >= carryDen) throw new InvalidDataException("Thermal state holds an impossible carry");
        }
        long[] keys = ActiveFront.Read(r);
        int count = r.ReadInt32();
        if (count < 0 || count > (r.BaseStream.Length - r.BaseStream.Position) / 16)
            throw new InvalidDataException("Thermal state lists more sources than it holds");
        var sources = new (long Key, int TargetC, int MaxStepC)[count];
        for (int n = 0; n < count; n++)
        {
            sources[n] = (r.ReadInt64(), r.ReadInt32(), r.ReadInt32());
            if (sources[n].MaxStepC <= 0) throw new InvalidDataException("Thermal state holds a source that cannot heat");
        }
        return () =>
        {
            _wakeDue = false;
            _tick = tick;
            RemainderLost = lost;
            Evaporated = evaporated;
            _skyCarry = carry;
            _skyCarryDen = carryDen;
            _cursor.Forget();
            _front.Restore(keys);
            _sources.Clear();
            foreach (var (key, targetC, maxStepC) in sources) _sources[key] = (targetC, maxStepC);
        };
    }

    /// <summary>Share (in 1/256) of a temperature difference that crosses between two cells of open air per step. At most 127.</summary>
    public int AirConductivity { get; set; } = 40;

    /// <summary>Share (in 1/256) of its difference from ambient that a cell open to the sky loses per step.</summary>
    public int OutdoorLoss { get; set; } = 10;

    /// <summary>Number of cells that will be examined on the next step; 0 means nothing is changing.</summary>
    public int ActiveCount
    {
        get
        {
            WakeIfDue();
            return _front.Count;
        }
    }

    // After a load nothing is known about what is at rest, so everything warm or cold is to
    // be looked at. That is put off until the work list is first needed: a file that carries
    // the work list replaces the guess, and must find the world exactly as it was saved, with
    // no chunk created by queueing a cell at its edge.
    private bool _wakeDue;

    private void WakeIfDue()
    {
        if (!_wakeDue) return;
        _wakeDue = false;
        QueueAll();
    }

    /// <summary>The world was replaced by a load: back to a simulation that has just been made for it.</summary>
    private void OnReloaded()
    {
        _front.Reset();
        _cursor.Forget();
        _wakeDue = true;
        _tick = 0;
        RemainderLost = 0;
        Evaporated = 0;
        _skyCarry = 0;
        _skyCarryDen = 1;
        _sources.Clear();
    }

    public int SourceCount => _sources.Count;

    /// <summary>
    /// The heat sources as they are now, in a fixed order (by height, then Z, then X), so that
    /// a view can draw them without keeping a record of its own. A new list on every call.
    /// </summary>
    public IReadOnlyList<HeatSource> Sources
    {
        get
        {
            var list = new List<HeatSource>(_sources.Count);
            foreach (var (key, source) in _sources) list.Add(new HeatSource(CellKey.Unpack(key), source.TargetC, source.MaxStepC));
            return list;
        }
    }

    /// <summary>
    /// Fill, in units of the material that melted, that was removed because less than one
    /// quantum of it was left (see <see cref="PhaseChange"/>).
    /// </summary>
    public long RemainderLost { get; private set; }

    /// <summary>Fill removed by <see cref="MaterialDef.Evaporate"/> rules that name no result, in units of the fill.</summary>
    public long Evaporated { get; private set; }

    /// <summary>Called for a cell holding gas whose temperature dropped; lets resting steam condense.</summary>
    internal Action<Int3>? Cooled;

    /// <summary>Called for every cell looked at that is at least as hot as <see cref="HotUnits"/> (in 1/32 °C); lets things catch fire. The default never is.</summary>
    internal Action<Int3>? Hot;
    internal int HotUnits = int.MaxValue;
    /// <summary>Called for every cell looked at, if set; lets things freeze and thaw.</summary>
    internal Action<Int3>? Looked;
    /// <summary>Called at the start of a step if the material table has changed since the last, also with nothing warm anywhere.</summary>
    internal Action? TableChanged;
    private int _table;

    /// <summary>Largest denominator <see cref="WeatherColumn(int, int, int, long, long)"/> takes, so that the carry it keeps fits its 64 bits.</summary>
    public const long MaxStepsDen = long.MaxValue / 1024;

    private long _skyCarry, _skyCarryDen = 1;
    private int _weatherAmbient = int.MinValue, _weatherMaterials = -1;
    private bool _weatherActive;

    /// <summary>
    /// True if the ambient temperature alone melts or evaporates some fill material, so that
    /// the weather has work to do (see <see cref="WeatherColumn"/>).
    /// </summary>
    public bool AmbientChangesFill
    {
        get
        {
            if (_weatherAmbient != _world.AmbientTemperatureUnits || _weatherMaterials != _world.Materials.Count)
            {
                _weatherAmbient = _world.AmbientTemperatureUnits;
                _weatherMaterials = _world.Materials.Count;
                _weatherActive = false;
                for (ushort id = 1; id < _weatherMaterials; id++)
                {
                    var def = _world.Materials[id];
                    if (def.Kind is not (MaterialKind.Granular or MaterialKind.Liquid)) continue;
                    _weatherActive |= def.Melt is { } melt && _weatherAmbient > melt.Point * World.TemperatureScale;
                    _weatherActive |= def.Evaporate is { } dry && _weatherAmbient > dry.Point * World.TemperatureScale;
                }
            }
            return _weatherActive;
        }
    }

    /// <summary>
    /// Lets the weather act on one column: the highest fill under the open sky, looking down
    /// from <paramref name="topY"/>, melts or evaporates according to its temperature. Snow
    /// under a sheet of its own meltwater counts as the surface too. The
    /// simulation calls this for a few random columns each step and passes in
    /// <paramref name="steps"/> how many steps that stands for, so the speed of a thaw does
    /// not depend on how many columns are sampled. Returns true if a cell was found to act on.
    /// </summary>
    public bool WeatherColumn(int x, int z, int topY, int steps = 1) => WeatherColumn(x, z, topY, steps, 1);

    /// <summary>
    /// As <see cref="WeatherColumn(int, int, int, int)"/>, with the number of steps the hit
    /// stands for given as a fraction, so that any rate can be applied exactly. What a hit
    /// leaves over below one quantum is carried to the next hit (and saved), so the amount
    /// melted over time is the exact sum of what the hits were due, however small each is.
    /// <paramref name="stepsDen"/> may be at most <see cref="MaxStepsDen"/>.
    /// </summary>
    public bool WeatherColumn(int x, int z, int topY, long stepsNum, long stepsDen)
    {
        if (stepsNum < 0) throw new ArgumentOutOfRangeException(nameof(stepsNum));
        if (stepsDen <= 0 || stepsDen > MaxStepsDen) throw new ArgumentOutOfRangeException(nameof(stepsDen));
        for (int y = topY; y >= MaterialSim.KillY; y--)
        {
            var c = new Int3(x, y, z);
            var cover = _world.CoverAt(c);
            if (cover == ColumnCover.Block) return false;
            var (mat, amt) = _world.GetFill(c);
            if (amt != 0)
            {
                var def = _world.Materials[mat];
                // Liquid that the weather does nothing to does not shelter what lies under it.
                bool passes = def.Kind == MaterialKind.Liquid && def.Evaporate == null && def.Melt == null;
                if (!passes)
                {
                    _world.BeginChange();
                    try { Convert(c, stepsNum, stepsDen, openSky: true); }
                    finally { _world.EndChange(); }
                    return true;
                }
            }
            if (cover == ColumnCover.Floor) return false;
        }
        return false;
    }

    /// <summary>
    /// Registers (or replaces) a heat source: every step the cell is moved towards
    /// <paramref name="targetC"/> °C by at most <paramref name="maxStepC"/> °C. A target below
    /// ambient cools. Put a source in an open cell; inside a solid block its heat gets out slowly.
    /// Sources are saved with the world; registering one again after loading just replaces it.
    /// </summary>
    public void SetSource(Int3 cell, int targetC, int maxStepC = int.MaxValue)
    {
        if (maxStepC <= 0) throw new ArgumentOutOfRangeException(nameof(maxStepC));
        _sources[CellKey.Pack(cell)] = (targetC, maxStepC);
    }

    /// <summary>Removes a heat source; the cell keeps its temperature and cools from there.</summary>
    public bool RemoveSource(Int3 cell) => _sources.Remove(CellKey.Pack(cell));

    /// <summary>Makes the simulation look at a cell on the next step.</summary>
    public void Wake(Int3 c) => _front.MarkChanged(c);

    /// <summary>Queues every cell away from ambient, e.g. after loading a world.</summary>
    public void WakeAll()
    {
        _front.Reset();
        _cursor.Forget();
        _wakeDue = false;
        QueueAll();
    }

    private void QueueAll()
    {
        if (!_world.AnyTemperature) return;
        var cells = new List<Int3>();
        foreach (var (cell, _) in _world.TemperatureCells()) cells.Add(cell);
        foreach (var cell in cells) _front.MarkChanged(cell);
    }

    private void OnWorldChanged(Int3 p)
    {
        if (!_world.AnyTemperature) return;
        int lx = p.X & Chunk.Mask, ly = p.Y & Chunk.Mask, lz = p.Z & Chunk.Mask;
        if (lx is > 0 and < Chunk.Mask && ly is > 0 and < Chunk.Mask && lz is > 0 and < Chunk.Mask
            && _cursor.Find(p)?.Temp == null) return;
        // A new opening, wall or fill only matters where some temperature differs.
        if (Delta(p) != 0
            || Delta(new Int3(p.X + 1, p.Y, p.Z)) != 0 || Delta(new Int3(p.X - 1, p.Y, p.Z)) != 0
            || Delta(new Int3(p.X, p.Y + 1, p.Z)) != 0 || Delta(new Int3(p.X, p.Y - 1, p.Z)) != 0
            || Delta(new Int3(p.X, p.Y, p.Z + 1)) != 0 || Delta(new Int3(p.X, p.Y, p.Z - 1)) != 0)
            _front.MarkChanged(p);
    }

    private int Delta(Int3 p) => _cursor.Find(p)?.Temp is { } temp ? temp[World.LocalIndex(p)] : 0;

    public void Step()
    {
        _world.BeginChange();
        try { StepAll(); }
        finally { _world.EndChange(); }
    }

    private void StepAll()
    {
        if (_table != _world.Materials.Version)
        {
            _table = _world.Materials.Version;
            TableChanged?.Invoke();
        }
        WakeIfDue();
        _tick++;
        if (_sources.Count > 0) ApplySources();
        if (_front.Count == 0) return;

        foreach (long key in _front.Begin()) StepCell(CellKey.Unpack(key));
        // Again, so that a source cell reads its target and not what was left after it gave heat away.
        if (_sources.Count > 0) ApplySources();
        _world.TemperatureVersion++;
    }

    private void ApplySources()
    {
        int ambient = _world.AmbientTemperatureUnits;
        foreach (var (key, source) in _sources)
        {
            var cell = CellKey.Unpack(key);
            int target = Math.Clamp(source.TargetC * World.TemperatureScale - ambient, -MaxDelta, MaxDelta);
            int current = Delta(cell);
            if (current == target) continue;
            long maxStep = (long)source.MaxStepC * World.TemperatureScale;
            int next = (int)Math.Clamp(target, current - maxStep, current + maxStep);
            _world.TempOf(_cursor.Require(cell))[World.LocalIndex(cell)] = (short)next;
            _front.MarkChanged(cell);
            if (HotUnits != int.MaxValue && ambient + next >= HotUnits) Hot?.Invoke(cell);
        }
    }

    private int Conductivity(Chunk? chunk, int i)
    {
        if (chunk == null) return AirConductivity;
        ushort solid = chunk.Solid[i];
        if (solid == MaterialTable.Air || chunk.Shape[i] != (byte)CellShape.Full) return AirConductivity;
        return Math.Min(_world.Materials[solid].Conductivity, (byte)127);
    }

    private void StepCell(Int3 c)
    {
        var chunk = _cursor.Find(c);
        if (chunk == null) return;
        int i = World.LocalIndex(c);
        int own = chunk.Temp is { } t ? t[i] : 0;
        int start = own;
        int conductivity = Conductivity(chunk, i);

        Exchange(c, new Int3(c.X + 1, c.Y, c.Z), Axis.X, conductivity, ref own);
        Exchange(c, new Int3(c.X, c.Y + 1, c.Z), Axis.Y, conductivity, ref own);
        Exchange(c, new Int3(c.X, c.Y, c.Z + 1), Axis.Z, conductivity, ref own);

        if (own != 0)
        {
            bool solid = chunk.Solid[i] != MaterialTable.Air && chunk.Shape[i] == (byte)CellShape.Full;
            if (!solid && _world.IsExposedToSky(c))
            {
                int loss = own * OutdoorLoss / 256;
                if (loss == 0) loss = Math.Sign(own);
                own -= loss;
            }
            else if (own is > -SmallDelta and < SmallDelta)
            {
                own -= Math.Sign(own);
            }
        }

        if (own != start)
        {
            _world.TempOf(chunk)[i] = (short)own;
            _front.MarkChanged(c);
            if (own < start && chunk.Gas != null) Cooled?.Invoke(c);
        }
        if (HotUnits != int.MaxValue && _world.AmbientTemperatureUnits + own >= HotUnits) Hot?.Invoke(c);

        if (chunk.FillAmt[i] != 0)
        {
            var def = _world.Materials[chunk.FillMat[i]];
            if ((def.Melt != null || def.Boil != null) && Convert(c, 1, 1, openSky: false)) _front.MarkChanged(c);
        }
        Looked?.Invoke(c);
    }

    /// <summary>Moves heat between a cell and its neighbour one step up an axis.</summary>
    private void Exchange(Int3 c, Int3 n, Axis axis, int conductivity, ref int own)
    {
        var chunk = _cursor.Find(n);
        int i = World.LocalIndex(n);
        int other = chunk?.Temp is { } t ? t[i] : 0;
        int diff = own - other;
        if (diff == 0) return;

        int k = Math.Min(conductivity, Conductivity(chunk, i));
        if (chunk != null)
        {
            ushort face = chunk.Faces(axis)[i];
            if (face != MaterialTable.Air) k = Math.Min(k, _world.Materials[face].Conductivity);
            // A half block closes the bottom of its cell like a floor of its material.
            if (axis == Axis.Y && chunk.Solid[i] != MaterialTable.Air && chunk.Shape[i] == (byte)CellShape.Slab)
                k = Math.Min(k, _world.Materials[chunk.Solid[i]].Conductivity);
        }
        // A shut door or window in an opening holds heat back like a thin wall of its own.
        if (_world.Blockers is { } blockers) k = Math.Min(k, blockers.FaceHeatConductivity(n, axis));

        int flow = diff * k / 256;
        if (flow == 0)
        {
            if (k == 0 || Math.Abs(diff) < MinFlowDiff) return;
            flow = Math.Sign(diff);
        }

        own -= flow;
        chunk ??= _front.ChunkFor(n);
        if (chunk == null) return; // beyond the world's extent: the heat is gone
        _world.TempOf(chunk)[i] = (short)(other + flow);
        _front.MarkChanged(n);
        if (flow < 0 && chunk.Gas != null) Cooled?.Invoke(n);
    }

    /// <summary>
    /// Melts or boils the fill of one cell according to the cell's temperature, by the amount
    /// due for one step. The simulation calls this for the cells it is looking at; a game can
    /// call it for cells of its choosing, for instance a few random columns per step to thaw
    /// snow everywhere when the ambient temperature is above freezing.
    /// Returns true while the fill is beyond a phase point, i.e. while there is more to do.
    /// </summary>
    public bool ApplyPhaseChange(Int3 c)
    {
        _world.BeginChange();
        try { return Convert(c, 1, 1, openSky: false); }
        finally { _world.EndChange(); }
    }

    private bool Convert(Int3 c, long stepsNum, long stepsDen, bool openSky)
    {
        var (mat, amt) = _world.GetFill(c);
        if (amt == 0) return false;
        var def = _world.Materials[mat];
        int temp = _world.GetTemperatureUnits(c);

        PhaseChange change;
        if (def.Boil is { } boil && temp > boil.Point * World.TemperatureScale) change = boil;
        else if (def.Melt is { } melt && temp > melt.Point * World.TemperatureScale) change = melt;
        else if (openSky && def.Evaporate is { } dry && temp > dry.Point * World.TemperatureScale) change = dry;
        else return false;

        bool vanishes = change.Into.Length == 0;
        ushort into = MaterialTable.Air;
        if (!vanishes && !_world.Materials.TryId(change.Into, out into)) return false;
        int excess = temp - change.Point * World.TemperatureScale;
        int quanta;
        if (openSky)
        {
            // The weather keeps exact books: what is due is a fraction of a quantum, and the
            // part below a whole one is carried over to the next hit instead of being diced for.
            long den = 1024 * stepsDen;
            if (_skyCarryDen != den)
            {
                _skyCarry = (long)((Int128)_skyCarry * den / _skyCarryDen);
                _skyCarryDen = den;
            }
            // 128 bits: a hot day over a large area at a high rate is far beyond 64.
            Int128 due = (Int128)excess * change.Rate * stepsNum + _skyCarry;
            quanta = (int)Int128.Min(due / den, int.MaxValue);
            _skyCarry = (long)(due % den);
        }
        else quanta = PhaseMath.Quanta(excess, change.Rate, c, _tick);
        if (quanta == 0) return true;

        int available = amt / change.Units;
        if (available == 0)
        {
            // Less than one quantum left: it can never convert, so it goes.
            RemainderLost += amt;
            _world.SetFill(c, MaterialTable.Air, 0);
            return false;
        }
        quanta = Math.Min(quanta, available);

        if (vanishes)
        {
            Evaporated += quanta * change.Units;
            _world.SetFill(c, mat, (byte)(amt - quanta * change.Units));
            return true;
        }

        if (_world.Materials[into].Kind == MaterialKind.Gas)
        {
            quanta = Math.Min(quanta, (World.GasMax - _world.GetGasFine(c, into)) / (change.Yield * World.GasScale));
            if (quanta == 0) return true; // no room for more gas yet
            if (change.LatentC > 0 && !openSky)
            {
                // The heat for it comes out of the cell: no more turns than there is heat for (or one, for the last of it).
                long each = (long)change.LatentC * World.TemperatureScale;
                quanta = (int)Math.Min(quanta, 1 + excess / each);
                // Not below the boiling point, nor below what a cell can hold in a hot climate.
                ref short own = ref _world.TempOf(_cursor.Require(c))[World.LocalIndex(c)];
                own = (short)Math.Max(own - Math.Min(excess, quanta * each), -MaxDelta);
                _front.MarkChanged(c);
            }
            _world.AddGas(c, into, quanta * change.Yield);
            _world.SetFill(c, mat, (byte)(amt - quanta * change.Units));
            return true;
        }

        // The last of it turns into the result in place.
        if (quanta == available && quanta * change.Yield <= 255)
        {
            RemainderLost += amt - quanta * change.Units;
            _world.SetFill(c, into, (byte)(quanta * change.Yield));
            return false;
        }

        // Otherwise the result needs a cell of its own: on top, or else beside.
        if (!TryPlace(c, c + Int3.Up, into, change.Yield, ref quanta)
            && !TryPlace(c, new Int3(c.X + 1, c.Y, c.Z), into, change.Yield, ref quanta)
            && !TryPlace(c, new Int3(c.X, c.Y, c.Z + 1), into, change.Yield, ref quanta)
            && !TryPlace(c, new Int3(c.X - 1, c.Y, c.Z), into, change.Yield, ref quanta)
            && !TryPlace(c, new Int3(c.X, c.Y, c.Z - 1), into, change.Yield, ref quanta))
            return false; // buried: nowhere for the result to go until something moves
        _world.SetFill(c, mat, (byte)(amt - quanta * change.Units));
        return true;
    }

    private bool TryPlace(Int3 from, Int3 to, ushort mat, int yield, ref int quanta)
    {
        if (_world.IsFullSolid(to)) return false;
        if (to.Y != from.Y ? _world.HasFloorIn(to) : _world.WallBetween(from, to)) return false;
        var (toMat, toAmt) = _world.GetFill(to);
        if (toAmt != 0 && toMat != mat) return false;
        int fits = Math.Min(quanta, (255 - toAmt) / yield);
        if (fits == 0) return false;
        quanta = fits;
        _world.SetFill(to, mat, (byte)(toAmt + fits * yield));
        return true;
    }
}
