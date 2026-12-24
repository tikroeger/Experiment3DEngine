using System.Numerics;
using System.Runtime.CompilerServices;

namespace Sim;

/// <summary>
/// Moves gas through open space. Each gas is a concentration of 0–255 per cell (held with
/// eight more bits of precision, see <see cref="GasLayer"/>), independent
/// of other gases and of the fill below it. Neighbouring cells even out, with a bias up or
/// down given by the gas's buoyancy; full solids, thin walls and thin floors block it, door
/// and window openings let it through — unless a door or window entity there is shut
/// (<see cref="EntityDef.GasPassage"/>). Amounts are integers that only move between cells,
/// so gas is conserved exactly, except where a rule removes it on purpose:
///
/// - a cell open to the sky loses a share each step (<see cref="MaterialDef.Dissipation"/>),
/// - gas outside <see cref="Bounds"/>, below <see cref="MaterialSim.KillY"/> or beyond the box
///   around all existing chunks is removed,
/// - a gas with a <see cref="MaterialDef.Decay"/> rate thins out everywhere, indoors too,
/// - a gas with a <see cref="MaterialDef.Condense"/> rule turns into fill where it is cold,
/// - building a full solid in a cell removes the gas in it.
///
/// Only cells near a recent change are looked at; settled gas costs nothing.
/// </summary>
public sealed class GasSim
{
    /// <summary>A registered emitter: see <see cref="SetEmitter"/>.</summary>
    /// <param name="Mat">The gas it emits.</param>
    /// <param name="PerStep">Units added to the cell per step, as far as there is room.</param>
    public readonly record struct GasEmitter(Int3 Cell, ushort Mat, int PerStep);

    /// <summary>
    /// A pair of cells is at rest when its (buoyancy-weighted) difference is below 8/256 of a
    /// unit; gas at rest can therefore be uneven by up to 1/32 of a unit per cell of distance.
    /// </summary>
    private const int RestImbalance = 8 * 256;

    private readonly World _world;
    private readonly MaterialSim? _materials;
    private readonly ActiveFront _front;
    private ChunkCursor _cursor;
    private readonly SortedDictionary<(long Cell, ushort Mat), int> _emitters = new();
    private (long Cell, ushort Mat, int PerStep)[]? _emitterList; // the same to go through in a step; null if it has to be made anew
    /// <summary>Every gas of the table; which of them there are in the row being looked at is noted in the first <see cref="_present"/> of <see cref="_flows"/>.</summary>
    private (ushort Id, MaterialDef Def)[] _gases = Array.Empty<(ushort, MaterialDef)>();
    private Flow[] _flows = Array.Empty<Flow>();
    private int _present;
    private int _knownMaterials;
    private (int MinX, int MinZ, int MaxX, int MaxZ)? _bounds;
    private long _tick;

    /// <param name="materials">If given, its <see cref="MaterialSim.Bounds"/> also limit the gas.</param>
    public GasSim(World world, MaterialSim? materials = null)
    {
        _world = world;
        _materials = materials;
        _front = new ActiveFront(world, gas: true);
        _cursor = new ChunkCursor(world);
        world.ChangedNow += OnWorldChanged;
        // A door or window opened, shut, put in or taken out: the same as a wall changing there.
        world.Entities.BlockingChangedNow += OnWorldChanged;
        world.GasChangedNow += Wake;
        world.Reloaded += OnReloaded;
        world.AmbientChanged += OnAmbientChanged;
        _wakeDue = true; // a world built or loaded before this existed; saved state, if any, then replaces the guess
        world.AttachState("gas", 1, SaveState, PrepareState);
    }

    // Clock, work list and emitters: with these a loaded world carries on exactly as the
    // saved one would have.
    private void SaveState(BinaryWriter w)
    {
        WakeIfDue();
        w.Write(_tick);
        ActiveFront.Write(w, _front.Snapshot());
        w.Write(_emitters.Count);
        foreach (var ((cell, mat), perStep) in _emitters)
        {
            w.Write(cell);
            w.Write(_world.Materials[mat].Name);
            w.Write(perStep);
        }
    }

    private Action PrepareState(BinaryReader r, int version)
    {
        long tick = r.ReadInt64();
        long[] keys = ActiveFront.Read(r);
        int count = r.ReadInt32();
        if (count < 0 || count > (r.BaseStream.Length - r.BaseStream.Position) / 13)
            throw new InvalidDataException("Gas state lists more emitters than it holds");
        var emitters = new List<((long, ushort), int)>(count);
        for (int n = 0; n < count; n++)
        {
            long cell = r.ReadInt64();
            string name = r.ReadString();
            int perStep = r.ReadInt32();
            if (perStep <= 0) throw new InvalidDataException("Gas state holds an emitter that emits nothing");
            // An emitter of a gas this table lacks is dropped, like any unused unknown material.
            if (_world.Materials.TryId(name, out ushort mat) && _world.Materials[mat].Kind == MaterialKind.Gas)
                emitters.Add(((cell, mat), perStep));
        }
        return () =>
        {
            _wakeDue = false;
            _tick = tick;
            _cursor.Forget();
            _front.Restore(keys);
            _emitters.Clear();
            _emitterList = null;
            foreach (var (key, perStep) in emitters) _emitters[key] = perStep;
        };
    }

    /// <summary>Share of the difference between two cells that moves per step, in 1/512 (at most 256, which evens a pair out at once).</summary>
    public int SpreadRate { get; set; } = 192;

    /// <summary>
    /// Horizontal extent of the simulated area, inclusive; gas that leaves it is removed.
    /// Defaults to the bounds of the material simulation.
    /// </summary>
    public (int MinX, int MinZ, int MaxX, int MaxZ)? Bounds
    {
        get => _bounds ?? _materials?.Bounds;
        set => _bounds = value;
    }

    /// <summary>Number of cells that will be examined on the next step; 0 means all gas is at rest.</summary>
    public int ActiveCount
    {
        get
        {
            WakeIfDue();
            return _front.Count;
        }
    }

    public int EmitterCount => _emitters.Count;

    /// <summary>
    /// The emitters as they are now, in a fixed order (by height, then Z, then X, then gas),
    /// so that a view can draw them without keeping a record of its own. A new list on every call.
    /// </summary>
    public IReadOnlyList<GasEmitter> Emitters
    {
        get
        {
            var list = new List<GasEmitter>(_emitters.Count);
            foreach (var ((cell, mat), perStep) in _emitters) list.Add(new GasEmitter(CellKey.Unpack(cell), mat, perStep));
            return list;
        }
    }

    /// <summary>
    /// Registers (or replaces) a steady source that adds <paramref name="perStep"/> of a gas to
    /// a cell every step, as far as there is room. Emitters are saved with the world.
    /// </summary>
    public void SetEmitter(Int3 cell, ushort mat, int perStep)
    {
        if (_world.Materials[mat].Kind != MaterialKind.Gas)
            throw new ArgumentException($"Material '{_world.Materials[mat].Name}' is not a gas");
        if (perStep <= 0) throw new ArgumentOutOfRangeException(nameof(perStep));
        _emitters[(CellKey.Pack(cell), mat)] = perStep;
        _emitterList = null;
    }

    public bool RemoveEmitter(Int3 cell, ushort mat)
    {
        _emitterList = null;
        return _emitters.Remove((CellKey.Pack(cell), mat));
    }

    /// <summary>Makes the simulation look at a cell on the next step.</summary>
    public void Wake(Int3 c) => _front.MarkChanged(c);

    /// <summary>Queues every cell holding gas, e.g. after loading a world.</summary>
    public void WakeAll()
    {
        _front.Reset();
        _cursor.Forget();
        _wakeDue = false;
        QueueAll();
    }

    // See ThermalSim: waking after a load waits until the work list is first needed.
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
        _emitters.Clear();
        _emitterList = null;
    }

    private void QueueAll()
    {
        if (!_world.AnyGas) return;
        var cells = new List<Int3>();
        foreach (var (cc, chunk) in _world.Chunks)
        {
            if (chunk.Gas == null) continue;
            for (int i = 0; i < Chunk.Volume; i++)
            {
                bool any = false;
                foreach (var layer in chunk.Gas) any |= layer.Amt[i] != 0;
                if (any) cells.Add(World.CellAt(cc, i));
            }
        }
        foreach (var cell in cells) _front.MarkChanged(cell);
    }

    private void OnWorldChanged(Int3 p)
    {
        if (!_world.AnyGas) return;
        int lx = p.X & Chunk.Mask, ly = p.Y & Chunk.Mask, lz = p.Z & Chunk.Mask;
        if (lx is > 0 and < Chunk.Mask && ly is > 0 and < Chunk.Mask && lz is > 0 and < Chunk.Mask
            && _cursor.Find(p)?.Gas == null) return;
        // An opening, a wall or fill only matters where there is gas to move.
        if (AnyGasAt(p)
            || AnyGasAt(new Int3(p.X + 1, p.Y, p.Z)) || AnyGasAt(new Int3(p.X - 1, p.Y, p.Z))
            || AnyGasAt(new Int3(p.X, p.Y + 1, p.Z)) || AnyGasAt(new Int3(p.X, p.Y - 1, p.Z))
            || AnyGasAt(new Int3(p.X, p.Y, p.Z + 1)) || AnyGasAt(new Int3(p.X, p.Y, p.Z - 1)))
            _front.MarkChanged(p);
    }

    /// <summary>A cell got colder: if it holds gas that condenses at its new temperature, look at it again.</summary>
    internal void OnCooled(Chunk chunk, int i)
    {
        if (chunk.Gas is not { } layers) return;
        foreach (var layer in layers)
        {
            if (layer.Amt[i] == 0 || _world.Materials[layer.Mat].Condense is not { } condense) continue;
            if (_world.AmbientTemperatureUnits + (chunk.Temp?[i] ?? 0) >= condense.Point * World.TemperatureScale) continue;
            _front.MarkChanged(chunk, i);
            return;
        }
    }

    /// <summary>The weather turned: every cell of a gas that can condense is worth another look.</summary>
    private void OnAmbientChanged()
    {
        if (!_world.AnyGas) return;
        var cells = new List<Int3>();
        foreach (var (cc, chunk) in _world.Chunks)
        {
            if (chunk.Gas == null) continue;
            foreach (var layer in chunk.Gas)
            {
                if (layer.Count == 0 || _world.Materials[layer.Mat].Condense == null) continue;
                for (int i = 0; i < Chunk.Volume; i++)
                    if (layer.Amt[i] != 0) cells.Add(World.CellAt(cc, i));
            }
        }
        foreach (var cell in cells) _front.MarkChanged(cell);
    }

    private bool AnyGasAt(Int3 p)
    {
        var layers = _cursor.Find(p)?.Gas;
        if (layers == null) return false;
        int i = World.LocalIndex(p);
        foreach (var layer in layers)
            if (layer.Amt[i] != 0) return true;
        return false;
    }

    public void Step()
    {
        _world.BeginChange();
        try { StepAll(); }
        finally { _world.EndChange(); }
    }

    private void StepAll()
    {
        WakeIfDue();
        _tick++;
        if (_emitters.Count > 0)
        {
            foreach (var (cell, mat, perStep) in _emitterList ??= _emitters.Select(e => (e.Key.Cell, e.Key.Mat, e.Value)).ToArray())
                _world.AddGas(CellKey.Unpack(cell), mat, perStep); // raises GasChanged, which wakes the cell
        }
        if (_front.Empty) return;

        if (_knownMaterials != _world.Materials.Count) FindGases();
        var bounds = Bounds;
        foreach (ref readonly var row in _front.Begin()) StepRow(row.Chunk, row.Row, row.Cells, bounds);
        _world.GasVersion++;
    }

    private void FindGases()
    {
        _knownMaterials = _world.Materials.Count;
        var list = new List<(ushort, MaterialDef)>();
        for (ushort id = 0; id < _knownMaterials; id++)
            if (_world.Materials[id].Kind == MaterialKind.Gas) list.Add((id, _world.Materials[id]));
        _gases = list.ToArray();
        _flows = new Flow[_gases.Length];
    }

    /// <summary>One gas in the row being looked at: its layer here and in the chunks the upper neighbours of the row are in. Null where there is none.</summary>
    private struct Flow
    {
        public ushort Gas;
        public int Buoyancy;
        public MaterialDef Def;
        public GasLayer? Own, East, Above, South;

        public void Find(Chunk chunk, Chunk? east, Chunk? above, Chunk? south)
        {
            Own = chunk.GasFor(Gas);
            Above = above == chunk ? Own : above?.GasFor(Gas);
            South = south == chunk ? Own : south?.GasFor(Gas);
            East = east?.GasFor(Gas);
        }

        /// <summary>A layer that is there but holds nothing any more moves nothing either.</summary>
        public readonly bool Any =>
            Own is { Count: > 0 } || Above is { Count: > 0 } || South is { Count: > 0 } || East is { Count: > 0 };
    }

    /// <summary>
    /// Looks at some cells of a row of 16 along X, from low to high. What does not change on the
    /// way is worked out for all of them at once: which of their faces are open, whether there
    /// is room beyond, which gases there are at all.
    /// </summary>
    private void StepRow(Chunk chunk, int row, uint cells, (int MinX, int MinZ, int MaxX, int MaxZ)? bounds)
    {
        const uint LastCell = 1u << Chunk.Mask;
        int first = row << Chunk.Bits, ly = row >> Chunk.Bits, lz = row & Chunk.Mask;
        // The chunk of the cells above the row and what to add to an index to get there; the same to the south.
        var above = ly < Chunk.Mask ? chunk : chunk.Above;
        var south = lz < Chunk.Mask ? chunk : chunk.South;
        var east = (cells & LastCell) != 0 ? chunk.East : null; // only the last cell has its neighbour in another chunk
        int toAbove = ly < Chunk.Mask ? 1 << 2 * Chunk.Bits : -(Chunk.Mask << 2 * Chunk.Bits);
        int toSouth = lz < Chunk.Mask ? 1 << Chunk.Bits : -(Chunk.Mask << Chunk.Bits);

        _present = 0;
        foreach (var (gas, def) in _gases)
        {
            ref var flow = ref _flows[_present];
            flow.Gas = gas;
            flow.Find(chunk, east, above, south);
            if (!flow.Any) continue;
            flow.Def = def;
            flow.Buoyancy = Math.Clamp((int)def.Buoyancy, -120, 120);
            _present++;
        }
        if (_present == 0) return;

        uint solid = CellRows.FullSolid(chunk, first);
        cells &= ~solid;
        if (cells == 0) return;

        // The faces to the upper neighbours. Upwards, a half block closes the bottom of its cell just as a thin floor does.
        uint openX = ~((solid | CellRows.NonZero(chunk.FaceX, first)) >> 1);
        if (east != null && (IsFullSolid(east, first) || east.FaceX[first] != MaterialTable.Air)) openX &= ~LastCell;
        uint openY = above == null ? ~0u : ~(CellRows.NonZero(above.Solid, first + toAbove) | CellRows.NonZero(above.FaceY, first + toAbove));
        uint openZ = south == null ? ~0u : ~(CellRows.FullSolid(south, first + toSouth) | CellRows.NonZero(south.FaceZ, first + toSouth));
        // A cell brim-full of snow, sand or water has no room: gas can leave it but not enter.
        uint room = ~CellRows.Are(chunk.FillAmt, first, 255) & 0xFFFF;
        uint roomX = room >> 1 | (east == null || east.FillAmt[first] != 255 ? LastCell : 0);
        uint roomY = above == null ? ~0u : ~CellRows.Are(above.FillAmt, first + toAbove, 255);
        uint roomZ = south == null ? ~0u : ~CellRows.Are(south.FillAmt, first + toSouth, 255);

        var place = chunk.Place;
        int x0 = place.X << Chunk.Bits, y = (place.Y << Chunk.Bits) + ly, z = (place.Z << Chunk.Bits) + lz;
        // A cell outside the simulated area keeps nothing, but still draws gas out of its neighbours.
        uint outside = 0;
        if (y < MaterialSim.KillY) outside = ~0u;
        else if (bounds is { } area && (x0 < area.MinX || x0 + Chunk.Mask > area.MaxX || z < area.MinZ || z > area.MaxZ))
            for (int lx = 0; lx < Chunk.Size; lx++)
                if (x0 + lx < area.MinX || x0 + lx > area.MaxX || z < area.MinZ || z > area.MaxZ) outside |= 1u << lx;

        // Doors and windows on those faces: shut ones let through a share of the flow, or none.
        uint doorsX = 0, doorsY = 0, doorsZ = 0;
        var blockers = _world.Blockers;
        if (blockers != null)
        {
            var store = _world.Entities;
            doorsX = (store.FacesIn(chunk)?.Row(Axis.X, row) ?? 0) >> 1;
            if ((cells & LastCell) != 0 && store.FacesIn(place + new Int3(1, 0, 0)) is { } mapX) doorsX |= mapX.Row(Axis.X, row) << Chunk.Mask;
            doorsY = (above != null ? store.FacesIn(above) : store.FacesIn(place + Int3.Up))?.Row(Axis.Y, first + toAbove >> Chunk.Bits) ?? 0;
            doorsZ = (south != null ? store.FacesIn(south) : store.FacesIn(place + new Int3(0, 0, 1)))?.Row(Axis.Z, first + toSouth >> Chunk.Bits) ?? 0;
        }

        // Which cells changed, here and in the rows above and to the south; the front is told of a
        // whole row at once, unless that could create chunks, which has to happen in order.
        bool oneByOne = _front.CouldGrow(chunk, row, cells);
        uint changed = 0, changedAbove = 0, changedSouth = 0;
        int rate = SpreadRate;
        int[]? cover = null;

        for (uint left = cells; left != 0; left &= left - 1)
        {
            int lx = BitOperations.TrailingZeroCount(left), i = first + lx;
            uint bit = left & (uint)-(int)left;
            int passX = (openX & bit) != 0 ? 256 : 0, passY = (openY & bit) != 0 ? 256 : 0, passZ = (openZ & bit) != 0 ? 256 : 0;
            if (((doorsX | doorsY | doorsZ) & bit) != 0)
            {
                if ((doorsX & bit) != 0 && passX != 0) passX = blockers!.FaceGasPassage(new Int3(x0 + lx + 1, y, z), Axis.X);
                if ((doorsY & bit) != 0 && passY != 0) passY = blockers!.FaceGasPassage(new Int3(x0 + lx, y + 1, z), Axis.Y);
                if ((doorsZ & bit) != 0 && passZ != 0) passZ = blockers!.FaceGasPassage(new Int3(x0 + lx, y, z + 1), Axis.Z);
            }
            bool isOutside = (outside & bit) != 0, hasRoom = (room & bit) != 0;

            for (int n = 0; n < _present; n++)
            {
                ref var flow = ref _flows[n];
                int own = flow.Own != null ? flow.Own.Amt[i] : 0;
                int start = own;
                if (isOutside) own = 0;

                if (passX != 0)
                {
                    bool last = lx == Chunk.Mask;
                    int there = last ? first : i + 1;
                    var layer = last ? flow.East : flow.Own;
                    int other = layer != null ? layer.Amt[there] : 0;
                    int moved = Moved(own, other, 0, rate, passX, hasRoom, (roomX & bit) != 0);
                    if (moved != 0)
                    {
                        own -= moved;
                        if (last)
                        {
                            east ??= _front.ChunkFor(new Int3(x0 + lx + 1, y, z)); // null beyond the world's extent: the gas is gone
                            if (east != null)
                            {
                                World.WriteGas(layer ?? NewLayer(ref flow, east, chunk, east, above, south), there, other + moved);
                                _front.MarkChanged(east, there);
                            }
                        }
                        else
                        {
                            World.WriteGas(layer ?? NewLayer(ref flow, chunk, chunk, east, above, south), there, other + moved);
                            if (oneByOne) _front.MarkChanged(chunk, there);
                            else changed |= bit << 1;
                        }
                    }
                }
                if (passZ != 0)
                {
                    int there = i + toSouth;
                    int other = flow.South != null ? flow.South.Amt[there] : 0;
                    int moved = Moved(own, other, 0, rate, passZ, hasRoom, (roomZ & bit) != 0);
                    if (moved != 0)
                    {
                        own -= moved;
                        south ??= _front.ChunkFor(new Int3(x0 + lx, y, z + 1));
                        if (south != null)
                        {
                            World.WriteGas(flow.South ?? NewLayer(ref flow, south, chunk, east, above, south), there, other + moved);
                            if (oneByOne) _front.MarkChanged(south, there);
                            else changedSouth |= bit;
                        }
                    }
                }
                if (passY != 0)
                {
                    int there = i + toAbove;
                    int other = flow.Above != null ? flow.Above.Amt[there] : 0;
                    int moved = Moved(own, other, flow.Buoyancy, rate, passY, hasRoom, (roomY & bit) != 0);
                    if (moved != 0)
                    {
                        own -= moved;
                        above ??= _front.ChunkFor(new Int3(x0 + lx, y + 1, z));
                        if (above != null)
                        {
                            World.WriteGas(flow.Above ?? NewLayer(ref flow, above, chunk, east, above, south), there, other + moved);
                            if (oneByOne) _front.MarkChanged(above, there);
                            else changedAbove |= bit;
                        }
                    }
                }

                bool pending = false;
                if (isOutside)
                {
                    pending = own > 0;
                    own = 0;
                }
                else if (own > 0)
                {
                    var def = flow.Def;
                    // Under the open sky a share blows away each step, and less than one unit is gone at once.
                    if (def.Dissipation > 0 && IsExposed(cover ??= _world.CoverOf(chunk), lx, lz, x0, y, z))
                        own = own < World.GasScale ? 0 : own - own * def.Dissipation / 256;
                    // Gas with a decay rate thins everywhere, so it stays in the work list until it is gone.
                    if (own > 0 && def.Decay > 0) own -= Math.Max(1, own * def.Decay / 256);
                    if (own > 0 && def.Condense is { } condense) pending = Condensing(chunk, i, condense, ref own);
                }

                if (own != start) World.WriteGas(flow.Own ?? NewLayer(ref flow, chunk, chunk, east, above, south), i, own);
                else if (!pending) continue;
                if (oneByOne) _front.MarkChanged(chunk, i);
                else changed |= bit;
            }
        }
        if (changed != 0) _front.MarkRow(chunk, row, changed);
        if (changedSouth != 0) _front.MarkRow(south!, first + toSouth >> Chunk.Bits, changedSouth);
        if (changedAbove != 0) _front.MarkRow(above!, first + toAbove >> Chunk.Bits, changedAbove);
    }

    private bool IsExposed(int[] cover, int lx, int lz, int x0, int y, int z)
    {
        int height = cover[lx | lz << Chunk.Bits];
        return height == World.CoverUnknown ? _world.IsExposedToSky(new Int3(x0 + lx, y, z)) : y >= height;
    }

    /// <summary>The first gas of its kind in a chunk; the flow then knows of the new layer, in whichever of its places the chunk is.</summary>
    private GasLayer NewLayer(ref Flow flow, Chunk where, Chunk chunk, Chunk? east, Chunk? above, Chunk? south)
    {
        var layer = _world.GasLayerOf(where, flow.Gas);
        flow.Find(chunk, east, above, south);
        return layer;
    }

    private static bool IsFullSolid(Chunk chunk, int i) =>
        chunk.Solid[i] != MaterialTable.Air && chunk.Shape[i] == (byte)CellShape.Full;

    /// <summary>
    /// How much of one gas goes from a cell to its neighbour one step up an axis (negative: the
    /// other way) to even them out. With buoyancy b
    /// the pair is at rest when upper × (128 − b) = lower × (128 + b); b = 0 is plain levelling.
    /// A move never overshoots that balance, so the gas comes to rest instead of sloshing.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Moved(int own, int other, int buoyancy, int rate, int passage, bool room, bool roomThere)
    {
        int imbalance = own * (128 + buoyancy) - other * (128 - buoyancy);
        if (imbalance is > -RestImbalance and < RestImbalance) return 0; // so it is with no gas in either

        int moved = Math.Max(1, (int)((long)Math.Abs(imbalance) * rate >> 16));
        if (passage != 256) moved = Math.Max(1, moved * passage >> 8); // squeezing past a shut door
        if (imbalance > 0) return roomThere ? Math.Min(moved, Math.Min(own, World.GasMax - other)) : 0;
        return room ? -Math.Min(moved, Math.Min(other, World.GasMax - own)) : 0;
    }

    /// <summary>Turns gas into fill in a cold cell. Returns true while more is due to condense here.</summary>
    private bool Condensing(Chunk chunk, int i, PhaseChange change, ref int own)
    {
        int deficit = change.Point * World.TemperatureScale - _world.AmbientTemperatureUnits - (chunk.Temp?[i] ?? 0);
        int units = change.Units * World.GasScale;
        if (deficit <= 0 || own < units) return false;
        if (!_world.Materials.TryId(change.Into, out ushort into)) return false;

        ushort fillMat = chunk.FillMat[i];
        byte fillAmt = chunk.FillAmt[i];
        if (fillAmt != 0 && fillMat != into) return false;
        var c = World.CellAt(chunk.Place, i);
        int quanta = Math.Min(PhaseMath.Quanta(deficit, change.Rate, c, _tick), own / units);
        quanta = Math.Min(quanta, (255 - fillAmt) / change.Yield);
        if (quanta == 0) return fillAmt + change.Yield <= 255;

        own -= quanta * units;
        _world.SetFill(c, into, (byte)(fillAmt + quanta * change.Yield));
        return true;
    }
}
