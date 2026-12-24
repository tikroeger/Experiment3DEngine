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
    private (ushort Id, MaterialDef Def)[] _gases = Array.Empty<(ushort, MaterialDef)>();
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
    }

    public bool RemoveEmitter(Int3 cell, ushort mat) => _emitters.Remove((CellKey.Pack(cell), mat));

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
    internal void OnCooled(Int3 c)
    {
        var layers = _cursor.Find(c)?.Gas;
        if (layers == null) return;
        int i = World.LocalIndex(c);
        foreach (var layer in layers)
        {
            if (layer.Amt[i] == 0 || _world.Materials[layer.Mat].Condense is not { } condense) continue;
            if (_world.GetTemperatureUnits(c) >= condense.Point * World.TemperatureScale) continue;
            _front.MarkChanged(c);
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
            foreach (var ((cell, mat), perStep) in _emitters)
                _world.AddGas(CellKey.Unpack(cell), mat, perStep); // raises GasChanged, which wakes the cell
        }
        if (_front.Count == 0) return;

        if (_knownMaterials != _world.Materials.Count) FindGases();
        var bounds = Bounds;
        foreach (long key in _front.Begin()) StepCell(CellKey.Unpack(key), bounds);
        _world.GasVersion++;
    }

    private void FindGases()
    {
        _knownMaterials = _world.Materials.Count;
        var list = new List<(ushort, MaterialDef)>();
        for (ushort id = 0; id < _knownMaterials; id++)
            if (_world.Materials[id].Kind == MaterialKind.Gas) list.Add((id, _world.Materials[id]));
        _gases = list.ToArray();
    }

    private static bool IsFullSolid(Chunk? chunk, int i) =>
        chunk != null && chunk.Solid[i] != MaterialTable.Air && chunk.Shape[i] == (byte)CellShape.Full;

    private void StepCell(Int3 c, (int MinX, int MinZ, int MaxX, int MaxZ)? bounds)
    {
        var chunk = _cursor.Find(c);
        if (chunk == null) return;
        int i = World.LocalIndex(c);

        if (IsFullSolid(chunk, i)) return;
        // A cell outside the simulated area keeps nothing, but still draws gas out of its neighbours.
        bool outside = c.Y < MaterialSim.KillY
            || bounds is { } area && (c.X < area.MinX || c.X > area.MaxX || c.Z < area.MinZ || c.Z > area.MaxZ);

        var nx = new Int3(c.X + 1, c.Y, c.Z);
        var ny = new Int3(c.X, c.Y + 1, c.Z);
        var nz = new Int3(c.X, c.Y, c.Z + 1);
        var chunkX = _cursor.Find(nx);
        var chunkY = _cursor.Find(ny);
        var chunkZ = _cursor.Find(nz);
        int ix = World.LocalIndex(nx), iy = World.LocalIndex(ny), iz = World.LocalIndex(nz);
        bool openX = !IsFullSolid(chunkX, ix) && (chunkX == null || chunkX.FaceX[ix] == MaterialTable.Air);
        // Upwards, a half block closes the bottom of its cell just as a thin floor does.
        bool openY = chunkY == null || (chunkY.Solid[iy] == MaterialTable.Air && chunkY.FaceY[iy] == MaterialTable.Air);
        bool openZ = !IsFullSolid(chunkZ, iz) && (chunkZ == null || chunkZ.FaceZ[iz] == MaterialTable.Air);
        // Doors and windows on those faces: shut ones let through a share of the flow, or none.
        int passX = 256, passY = 256, passZ = 256;
        if (_world.Blockers is { } blockers)
        {
            if (openX) openX = (passX = blockers.FaceGasPassage(nx, Axis.X)) != 0;
            if (openY) openY = (passY = blockers.FaceGasPassage(ny, Axis.Y)) != 0;
            if (openZ) openZ = (passZ = blockers.FaceGasPassage(nz, Axis.Z)) != 0;
        }
        // A cell brim-full of snow, sand or water has no room: gas can leave it but not enter.
        bool room = chunk.FillAmt[i] != 255;
        bool roomX = chunkX == null || chunkX.FillAmt[ix] != 255;
        bool roomY = chunkY == null || chunkY.FillAmt[iy] != 255;
        bool roomZ = chunkZ == null || chunkZ.FillAmt[iz] != 255;

        foreach (var (gas, def) in _gases)
        {
            int own = chunk.GasFor(gas)?.Amt[i] ?? 0;
            int start = own;
            if (outside) own = 0;
            if (openX) Exchange(nx, chunkX, ix, gas, 0, room, roomX, passX, ref own);
            if (openZ) Exchange(nz, chunkZ, iz, gas, 0, room, roomZ, passZ, ref own);
            if (openY) Exchange(ny, chunkY, iy, gas, Math.Clamp((int)def.Buoyancy, -120, 120), room, roomY, passY, ref own);

            bool pending = false;
            if (outside)
            {
                pending = own > 0;
                own = 0;
            }
            else if (own > 0)
            {
                // Under the open sky a share blows away each step, and less than one unit is gone at once.
                if (def.Dissipation > 0 && _world.IsExposedToSky(c))
                    own = own < World.GasScale ? 0 : own - own * def.Dissipation / 256;
                // Gas with a decay rate thins everywhere, so it stays in the work list until it is gone.
                if (own > 0 && def.Decay > 0) own -= Math.Max(1, own * def.Decay / 256);
                if (own > 0 && def.Condense is { } condense) pending = Condensing(c, condense, ref own);
            }

            if (own != start)
            {
                World.WriteGas(_world.GasLayerOf(chunk, gas), i, own);
                _front.MarkChanged(c);
            }
            else if (pending) _front.MarkChanged(c);
        }
    }

    /// <summary>
    /// Evens out one gas between a cell and its neighbour one step up an axis. With buoyancy b
    /// the pair is at rest when upper × (128 − b) = lower × (128 + b); b = 0 is plain levelling.
    /// A move never overshoots that balance, so the gas comes to rest instead of sloshing.
    /// </summary>
    private void Exchange(Int3 n, Chunk? chunk, int i, ushort gas, int buoyancy, bool room, bool roomN, int passage, ref int own)
    {
        int other = chunk?.GasFor(gas)?.Amt[i] ?? 0;
        if (own == 0 && other == 0) return;

        int imbalance = own * (128 + buoyancy) - other * (128 - buoyancy);
        if (imbalance is > -RestImbalance and < RestImbalance) return;

        int moved = Math.Max(1, (int)((long)Math.Abs(imbalance) * SpreadRate >> 16));
        if (passage != 256) moved = Math.Max(1, moved * passage >> 8); // squeezing past a shut door
        if (imbalance > 0)
        {
            if (!roomN) return;
            moved = Math.Min(moved, Math.Min(own, World.GasMax - other));
        }
        else
        {
            if (!room) return;
            moved = -Math.Min(moved, Math.Min(other, World.GasMax - own));
        }
        if (moved == 0) return;

        own -= moved;
        chunk ??= _front.ChunkFor(n);
        if (chunk == null) return; // beyond the world's extent: the gas is gone
        World.WriteGas(_world.GasLayerOf(chunk, gas), i, other + moved);
        _front.MarkChanged(n);
    }

    /// <summary>Turns gas into fill in a cold cell. Returns true while more is due to condense here.</summary>
    private bool Condensing(Int3 c, PhaseChange change, ref int own)
    {
        int deficit = change.Point * World.TemperatureScale - _world.GetTemperatureUnits(c);
        int units = change.Units * World.GasScale;
        if (deficit <= 0 || own < units) return false;
        if (!_world.Materials.TryId(change.Into, out ushort into)) return false;

        var (fillMat, fillAmt) = _world.GetFill(c);
        if (fillAmt != 0 && fillMat != into) return false;
        int quanta = Math.Min(PhaseMath.Quanta(deficit, change.Rate, c, _tick), own / units);
        quanta = Math.Min(quanta, (255 - fillAmt) / change.Yield);
        if (quanta == 0) return fillAmt + change.Yield <= 255;

        own -= quanta * units;
        _world.SetFill(c, into, (byte)(fillAmt + quanta * change.Yield));
        return true;
    }
}
