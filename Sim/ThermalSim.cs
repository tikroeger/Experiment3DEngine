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
        world.Changed += OnWorldChanged;
        world.TemperatureChanged += Wake;
        world.Reloaded += WakeAll;
    }

    /// <summary>Share (in 1/256) of a temperature difference that crosses between two cells of open air per step. At most 127.</summary>
    public int AirConductivity { get; set; } = 40;

    /// <summary>Share (in 1/256) of its difference from ambient that a cell open to the sky loses per step.</summary>
    public int OutdoorLoss { get; set; } = 10;

    /// <summary>Number of cells that will be examined on the next step; 0 means nothing is changing.</summary>
    public int ActiveCount => _front.Count;

    public int SourceCount => _sources.Count;

    /// <summary>
    /// Fill, in units of the material that melted, that was removed because less than one
    /// quantum of it was left (see <see cref="PhaseChange"/>).
    /// </summary>
    public long RemainderLost { get; private set; }

    /// <summary>
    /// Registers (or replaces) a heat source: every step the cell is moved towards
    /// <paramref name="targetC"/> °C by at most <paramref name="maxStepC"/> °C. A target below
    /// ambient cools. Put a source in an open cell; inside a solid block its heat gets out slowly.
    /// Sources are not saved with the world; whoever owns the fireplace registers it again.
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
        int ambient = _world.AmbientTemperature * World.TemperatureScale;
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
        }

        if (chunk.FillAmt[i] != 0)
        {
            var def = _world.Materials[chunk.FillMat[i]];
            if ((def.Melt != null || def.Boil != null) && ApplyPhaseChange(c)) _front.MarkChanged(c);
        }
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
        }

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
        var (mat, amt) = _world.GetFill(c);
        if (amt == 0) return false;
        var def = _world.Materials[mat];
        int temp = _world.GetTemperatureUnits(c);

        PhaseChange change;
        if (def.Boil is { } boil && temp > boil.Point * World.TemperatureScale) change = boil;
        else if (def.Melt is { } melt && temp > melt.Point * World.TemperatureScale) change = melt;
        else return false;

        if (!_world.Materials.TryId(change.Into, out ushort into)) return false;
        int quanta = PhaseMath.Quanta(temp - change.Point * World.TemperatureScale, change.Rate, c, _tick);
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

        if (_world.Materials[into].Kind == MaterialKind.Gas)
        {
            quanta = Math.Min(quanta, (World.GasMax - _world.GetGasFine(c, into)) / (change.Yield * World.GasScale));
            if (quanta == 0) return true; // no room for more gas yet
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
        if (to.Y != from.Y ? _world.GetFace(to, Axis.Y) != MaterialTable.Air : _world.WallBetween(from, to)) return false;
        var (toMat, toAmt) = _world.GetFill(to);
        if (toAmt != 0 && toMat != mat) return false;
        int fits = Math.Min(quanta, (255 - toAmt) / yield);
        if (fits == 0) return false;
        quanta = fits;
        _world.SetFill(to, mat, (byte)(toAmt + fits * yield));
        return true;
    }
}
