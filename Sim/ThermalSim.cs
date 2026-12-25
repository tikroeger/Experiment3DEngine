using System.Numerics;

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
/// What insulates better than conductivity 1 (<see cref="MaterialDef.Insulation"/>) lets less than
/// one unit through on many steps. Such an amount is not lost but falls due on every so many-th
/// step, exactly as often as it takes, and the cells at such a wall are looked at until both
/// sides are a quarter of a degree apart or less.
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

    /// <summary>What heat shares are counted in where a wall may insulate: a conductivity of 1 is 256 of these.</summary>
    public const int Fine = 65536;
    /// <summary>The most <see cref="MaterialDef.Insulation"/> can be: with conductivity 1 that is one of <see cref="Fine"/>.</summary>
    public const int MaxInsulation = 256;

    internal static int CheckInsulation(int value) =>
        value is >= 1 and <= MaxInsulation ? value : throw new ArgumentOutOfRangeException(nameof(value), $"Must be 1 to {MaxInsulation}");

    /// <summary>A conductivity (1/256) divided by an insulation, in 1/<see cref="Fine"/>, rounded down.</summary>
    internal static int ShareOf(int conductivity, int insulation) => Math.Clamp(conductivity, 0, 256) * 256 / insulation;

    private readonly World _world;
    private readonly ActiveFront _front;
    private ChunkCursor _cursor;
    private readonly SortedDictionary<long, (int TargetC, int MaxStepC)> _sources = new();
    private (long Cell, int TargetC, int MaxStepC)[]? _sourceList; // the same to go through in a step; null if it has to be made anew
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
            _sourceList = null;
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
        _sourceList = null;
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
    internal Action<Chunk, int>? Cooled;

    /// <summary>Called for every cell looked at that is at least as hot as <see cref="HotUnits"/> (in 1/32 °C); lets things catch fire. The default never is.</summary>
    internal Action<Int3>? Hot;
    internal int HotUnits = int.MaxValue;
    /// <summary>Called for every cell looked at, if set, with its chunk and its index there; lets things freeze and thaw.</summary>
    internal Action<Chunk, int>? Looked;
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
            var cover = _world.SkyCoverAt(c);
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
        _sourceList = null;
    }

    /// <summary>Removes a heat source; the cell keeps its temperature and cools from there.</summary>
    public bool RemoveSource(Int3 cell)
    {
        _sourceList = null;
        return _sources.Remove(CellKey.Pack(cell));
    }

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
        if (_front.Empty) return;

        ReadShares();
        foreach (ref readonly var row in _front.Begin()) StepRow(row.Chunk, row.Row, row.Cells);
        // Again, so that a source cell reads its target and not what was left after it gave heat away.
        if (_sources.Count > 0) ApplySources();
        _world.TemperatureVersion++;
    }

    private void ApplySources()
    {
        int ambient = _world.AmbientTemperatureUnits;
        foreach (var source in _sourceList ??= _sources.Select(s => (s.Key, s.Value.TargetC, s.Value.MaxStepC)).ToArray())
        {
            var cell = CellKey.Unpack(source.Cell);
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

    /// <summary>
    /// How well what is in a cell conducts, in 1/<see cref="Fine"/>. A full solid conducts at most 127 of 256, so that a
    /// cell cannot give away more than it has; a thin wall is never the better of the two.
    /// </summary>
    private int ShareIn(Chunk? chunk, int i)
    {
        if (chunk == null) return AirConductivity * 256;
        ushort solid = chunk.Solid[i];
        if (solid == MaterialTable.Air || chunk.Shape[i] != (byte)CellShape.Full) return AirConductivity * 256;
        return Math.Min(_shares[solid], 127 * 256);
    }

    /// <summary>Share (in 1/<see cref="Fine"/>) of the difference that crosses from a cell to its neighbour <paramref name="n"/> one step up an axis, whatever is between them.</summary>
    /// <param name="door">There is an entity or a part of a moving body on the face between them.</param>
    private int ShareBetween(Chunk chunk, int i, Chunk? there, int j, Int3 n, Axis axis, bool door)
    {
        int k = Math.Min(ShareIn(chunk, i), ShareIn(there, j));
        if (there != null)
        {
            ushort face = there.Faces(axis)[j];
            if (_world.Materials.Closes(face)) k = Math.Min(k, _shares[face]);
            // A half block closes the bottom of its cell like a floor of its material.
            if (axis == Axis.Y && there.Solid[j] != MaterialTable.Air && there.Shape[j] == (byte)CellShape.Slab)
                k = Math.Min(k, _shares[there.Solid[j]]);
        }
        // A shut door or window in an opening holds heat back like a thin wall of its own, and so do the walls, floors and half blocks of a body on its way.
        if (door && _world.Blockers is { } blockers) k = Math.Min(k, blockers.FaceHeatShare(n, axis));
        return k;
    }

    // ShareOf by material, close together: it is asked for with every cell of rock.
    private int[] _shares = Array.Empty<int>();
    private int _sharesVersion;

    private void ReadShares()
    {
        var table = _world.Materials;
        if (_sharesVersion == table.Version) return;
        _sharesVersion = table.Version;
        _shares = new int[table.Count];
        for (int id = 0; id < _shares.Length; id++) _shares[id] = ShareOf(table[(ushort)id].Conductivity, table[(ushort)id].Insulation);
    }

    /// <summary>
    /// Looks at some cells of a row of 16 along X, from low to high. Between which of them and
    /// their upper neighbours there is nothing but air is worked out for all of them at once,
    /// and only the others are asked about one by one.
    /// </summary>
    private void StepRow(Chunk chunk, int row, uint cells)
    {
        const uint LastCell = 1u << Chunk.Mask;
        int first = row << Chunk.Bits, ly = row >> Chunk.Bits, lz = row & Chunk.Mask;
        // The chunk of the cells above the row and what to add to an index to get there; the same to the south.
        var above = ly < Chunk.Mask ? chunk : chunk.Above;
        var south = lz < Chunk.Mask ? chunk : chunk.South;
        var east = (cells & LastCell) != 0 ? chunk.East : null; // only the last cell has its neighbour in another chunk
        int toAbove = ly < Chunk.Mask ? 1 << 2 * Chunk.Bits : -(Chunk.Mask << 2 * Chunk.Bits);
        int toSouth = lz < Chunk.Mask ? 1 << Chunk.Bits : -(Chunk.Mask << Chunk.Bits);
        var place = chunk.Place;
        int x0 = place.X << Chunk.Bits, y = (place.Y << Chunk.Bits) + ly, z = (place.Z << Chunk.Bits) + lz;

        // Where something other than air has a say in what crosses to the upper neighbours. Nothing in a step changes that.
        uint solid = CellRows.FullSolid(chunk, first);
        uint wallX = solid | (solid | CellRows.Closed(chunk.FaceX, first, _world.Materials)) >> 1;
        if (east != null && (IsFullSolid(east, first) || _world.Materials.Closes(east.FaceX[first]))) wallX |= LastCell;
        uint wallY = solid | (above == null ? 0 : CellRows.NonZero(above.Solid, first + toAbove) | CellRows.Closed(above.FaceY, first + toAbove, _world.Materials));
        uint wallZ = solid | (south == null ? 0 : CellRows.FullSolid(south, first + toSouth) | CellRows.Closed(south.FaceZ, first + toSouth, _world.Materials));
        uint doorsX = 0, doorsY = 0, doorsZ = 0;
        if (_world.Blockers != null)
        {
            (doorsX, doorsY, doorsZ) = CellRows.Doors(_world, chunk, row, cells, above, south);
            wallX |= doorsX;
            wallY |= doorsY;
            wallZ |= doorsZ;
        }

        // The front is told of a whole row at once, unless that could create chunks, which has to
        // happen in order. What melts or boils may flow into a chunk that was not there, too.
        bool fill = chunk.FillAmt.AsSpan(first, Chunk.Size).ContainsAnyExcept((byte)0);
        bool oneByOne = fill || _front.CouldGrow(chunk, row, cells);
        int air = AirConductivity;
        uint changed = 0, changedAbove = 0, changedSouth = 0;
        int hot = HotUnits == int.MaxValue ? int.MaxValue : HotUnits - _world.AmbientTemperatureUnits;
        uint exposed = CellRows.Exposed(_world, chunk, row, cells & ~solid);

        for (uint left = cells; left != 0; left &= left - 1)
        {
            int lx = BitOperations.TrailingZeroCount(left), i = first + lx;
            uint bit = left & (uint)-(int)left;
            if (fill)
            {
                above = ly < Chunk.Mask ? chunk : chunk.Above;
                south = lz < Chunk.Mask ? chunk : chunk.South;
                if (lx == Chunk.Mask) east = chunk.East;
            }
            int own = chunk.Temp is { } temp ? temp[i] : 0;
            int start = own;
            bool waits = false; // for less than a unit to fall due

            // To the east.
            var there = lx < Chunk.Mask ? chunk : east;
            int j = lx < Chunk.Mask ? i + 1 : first;
            int other = there?.Temp is { } tempX ? tempX[j] : 0;
            if (own != other)
            {
                int flow = (wallX & bit) == 0 ? Flow(own - other, air)
                    : FlowThrough(own - other, ShareBetween(chunk, i, there, j, new Int3(x0 + lx + 1, y, z), Axis.X, (doorsX & bit) != 0), new Int3(x0 + lx + 1, y, z), Axis.X, ref waits);
                if (flow != 0)
                {
                    own -= flow;
                    there ??= _front.ChunkFor(new Int3(x0 + lx + 1, y, z)); // null beyond the world's extent: the heat is gone
                    if (there != null)
                    {
                        _world.TempOf(there)[j] = (short)(other + flow);
                        if (oneByOne || there != chunk) _front.MarkChanged(there, j);
                        else changed |= bit << 1;
                        if (flow < 0 && there.Gas != null) Cooled?.Invoke(there, j);
                    }
                }
            }
            // Upwards.
            j = i + toAbove;
            other = above?.Temp is { } tempY ? tempY[j] : 0;
            if (own != other)
            {
                int flow = (wallY & bit) == 0 ? Flow(own - other, air)
                    : FlowThrough(own - other, ShareBetween(chunk, i, above, j, new Int3(x0 + lx, y + 1, z), Axis.Y, (doorsY & bit) != 0), new Int3(x0 + lx, y + 1, z), Axis.Y, ref waits);
                if (flow != 0)
                {
                    own -= flow;
                    above ??= _front.ChunkFor(new Int3(x0 + lx, y + 1, z));
                    if (above != null)
                    {
                        _world.TempOf(above)[j] = (short)(other + flow);
                        if (oneByOne) _front.MarkChanged(above, j);
                        else changedAbove |= bit;
                        if (flow < 0 && above.Gas != null) Cooled?.Invoke(above, j);
                    }
                }
            }
            // To the south.
            j = i + toSouth;
            other = south?.Temp is { } tempZ ? tempZ[j] : 0;
            if (own != other)
            {
                int flow = (wallZ & bit) == 0 ? Flow(own - other, air)
                    : FlowThrough(own - other, ShareBetween(chunk, i, south, j, new Int3(x0 + lx, y, z + 1), Axis.Z, (doorsZ & bit) != 0), new Int3(x0 + lx, y, z + 1), Axis.Z, ref waits);
                if (flow != 0)
                {
                    own -= flow;
                    south ??= _front.ChunkFor(new Int3(x0 + lx, y, z + 1));
                    if (south != null)
                    {
                        _world.TempOf(south)[j] = (short)(other + flow);
                        if (oneByOne) _front.MarkChanged(south, j);
                        else changedSouth |= bit;
                        if (flow < 0 && south.Gas != null) Cooled?.Invoke(south, j);
                    }
                }
            }

            if (own != 0)
            {
                if ((exposed & bit) != 0)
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

            if (own != start || waits)
            {
                if (own != start) _world.TempOf(chunk)[i] = (short)own;
                if (oneByOne) _front.MarkChanged(chunk, i);
                else changed |= bit;
                if (own < start && chunk.Gas != null) Cooled?.Invoke(chunk, i);
            }
            if (own >= hot && hot != int.MaxValue) Hot?.Invoke(new Int3(x0 + lx, y, z));

            if (chunk.FillAmt[i] != 0)
            {
                var def = _world.Materials[chunk.FillMat[i]];
                if ((def.Melt != null || def.Boil != null) && Convert(new Int3(x0 + lx, y, z), 1, 1, openSky: false)) _front.MarkChanged(chunk, i);
            }
            Looked?.Invoke(chunk, i);
        }
        if (changed != 0) _front.MarkRow(chunk, row, changed);
        if (changedSouth != 0) _front.MarkRow(south!, first + toSouth >> Chunk.Bits, changedSouth);
        if (changedAbove != 0) _front.MarkRow(above!, first + toAbove >> Chunk.Bits, changedAbove);
    }

    /// <summary>What crosses at a difference that is not 0: a share of it, and the last of it one unit at a time.</summary>
    private static int Flow(int diff, int conductivity)
    {
        int flow = diff * conductivity / 256;
        if (flow != 0) return flow;
        return conductivity == 0 || Math.Abs(diff) < MinFlowDiff ? 0 : Math.Sign(diff);
    }

    /// <summary>
    /// <see cref="Flow"/> through a wall, with a share in 1/<see cref="Fine"/>. If that is no whole
    /// number of 1/256, the part below one unit is let through on some steps only, spread evenly and
    /// for a steady difference exact over 65536 steps; which steps those are goes by place and step.
    /// </summary>
    private int FlowThrough(int diff, int share, Int3 n, Axis axis, ref bool waits)
    {
        if ((share & 255) == 0) return Flow(diff, share >> 8);
        int size = Math.Abs(diff);
        if (size < MinFlowDiff) return 0;
        waits = true;
        long due = (long)size * share;
        // An odd factor meets every number below 65536 once before it repeats; this one, the golden ratio, in even strides.
        uint turn = (uint)(_tick * 40503 + n.X * 7919 + n.Y * 15731 + n.Z * 26947 + (int)axis * 21911) & (Fine - 1);
        int flow = (int)(due >> 16) + (turn < (due & (Fine - 1)) ? 1 : 0);
        return diff < 0 ? -flow : flow;
    }

    private static bool IsFullSolid(Chunk chunk, int i) =>
        chunk.Solid[i] != MaterialTable.Air && chunk.Shape[i] == (byte)CellShape.Full;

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
        if (_world.HoldsBack(from, to, mat)) return false;
        var (toMat, toAmt) = _world.GetFill(to);
        if (toAmt != 0 && toMat != mat) return false;
        int fits = Math.Min(quanta, (255 - toAmt) / yield);
        if (fits == 0) return false;
        quanta = fits;
        _world.SetFill(to, mat, (byte)(toAmt + fits * yield));
        return true;
    }
}
