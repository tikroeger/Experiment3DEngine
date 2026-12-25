namespace Sim;

/// <summary>
/// Gas that burns. How is data (<see cref="GasFlammability"/>); no gas of the default table does.
///
/// It is lit by what burns beside it (<see cref="FireSim"/>), by hot air, by an explosion that
/// reaches it, or by a spark the game sets (<see cref="Ignite"/>). Each step a burning cell uses
/// up some of its gas, heats its air, gives off other gases in exact proportion and, after a
/// moment, lights its neighbours. Where the gas is dense, everything as dense that is connected
/// goes off at once instead: an explosion like any other, which walls stop.
///
/// Every explosion uses up the gas it comes from, so that one setting off the next ends with
/// the gas. Work per step is bounded: <see cref="MaxBurning"/> cells, <see cref="MaxExplosions"/>
/// explosions of <see cref="MaxPocket"/> cells each, and a glance at a quarter of the chunks that
/// hold such a gas.
///
/// A step is one change of the world, in a fixed order and without random numbers. The events
/// come after it; what a handler lights burns from the next step on.
/// </summary>
public sealed partial class GasFireSim
{
    /// <summary>Default of <see cref="MaxBurning"/>.</summary>
    public const int DefaultMaxBurning = 256;
    /// <summary>Gas explosions in one step; more wait for the next.</summary>
    public const int MaxExplosions = 2;
    /// <summary>Cells of gas that go off in one explosion. What is left of a larger cloud follows a step later.</summary>
    public const int MaxPocket = 512;

    /// <summary>Hot air is looked for in one chunk in this many each step, in turn.</summary>
    private const int LookInterval = 4;

    private sealed record Due(bool Exploded, GasExplosion What);

    private readonly World _world;
    private readonly FireSim _fire;
    /// <summary>Has an explosion go off in this step.</summary>
    private readonly Action<Int3, int, int> _explode;

    /// <summary>What burns, by cell and gas, with its age.</summary>
    private readonly SortedDictionary<(long Cell, ushort Gas), int> _burning = new();
    /// <summary>Cells in which there was a spark since the last step.</summary>
    private readonly SortedSet<long> _sparks = new();
    private readonly Queue<Due> _due = new();
    private int _maxBurning = DefaultMaxBurning;
    /// <summary>Counts steps while there is such a gas anywhere.</summary>
    private int _steps;
    private int _generation, _exploded;
    private bool _telling;

    private GasFlammability?[] _fuels = Array.Empty<GasFlammability?>();
    private readonly List<ushort> _gases = new();
    private int _knownTable = -1;
    private readonly List<Int3> _chunks = new(), _cells = new();
    private readonly HashSet<Int3> _seen = new();

    internal GasFireSim(World world, FireSim fire, ThermalSim thermal, Action<Int3, int, int> explode)
    {
        _world = world;
        _fire = fire;
        _explode = explode;
        FindGases();
        thermal.TableChanged += FindGases;
        world.Reloaded += OnReloaded;
        world.AttachOptionalState(StateKey, StateVersion, SaveState, (r, _) => PrepareState(r));
    }

    /// <summary>Called once there is a gas in the table that burns: from then on this needs its steps.</summary>
    internal Action? Needed;
    internal bool IsNeeded => _gases.Count > 0;

    /// <summary>Gas has caught fire in a cell, by a flame, a spark or heat, and none burnt beside it. Not raised for the cells it spreads to: see <see cref="Burning"/>.</summary>
    public event Action<GasFlame>? Ignited;
    /// <summary>Gas has exploded.</summary>
    public event Action<GasExplosion>? Exploded;

    /// <summary>The most cells of gas that burn at once. While that many do, nothing else catches fire; what is lit waits. Saved with the world.</summary>
    public int MaxBurning
    {
        get => _maxBurning;
        set => _maxBurning = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    public int BurningCount => _burning.Count;
    /// <summary>Goes up whenever gas starts to burn, burns on or goes out; lets a view know when to look again.</summary>
    public long Version { get; private set; }

    /// <summary>Units of gas burnt so far, exploded ones included.</summary>
    public long UnitsBurnt { get; private set; }
    /// <summary>Units of other gases that came of it: <see cref="GasFlammability.Gives"/> times the units burnt.</summary>
    public long GasMade { get; private set; }
    /// <summary>The part of <see cref="GasMade"/> for which there was no room.</summary>
    public long GasLost { get; private set; }

    /// <summary>The cells in which gas burns, by height, then Z, then X, then gas. A new list on every call.</summary>
    public IReadOnlyList<GasFlame> Burning
    {
        get
        {
            var list = new List<GasFlame>(_burning.Count);
            foreach (var ((cell, gas), age) in _burning) list.Add(new GasFlame(CellKey.Unpack(cell), gas, age));
            return list;
        }
    }

    public bool IsBurning(Int3 cell)
    {
        if (_burning.Count == 0) return false;
        foreach (ushort gas in _gases)
            if (_burning.ContainsKey((CellKey.Pack(cell), gas))) return true;
        return false;
    }

    /// <summary>
    /// A spark in a cell: gas that is dense enough there burns or explodes in the next step of the
    /// world. False if there is none, or none that can burn.
    /// </summary>
    public bool Ignite(Int3 cell)
    {
        if (_knownTable != _world.Materials.Version) FindGases();
        if (!_world.AnyGas || !FireSim.InRange(cell)) return false;
        bool any = false;
        foreach (ushort gas in _gases) any |= CanBurn(cell, gas);
        if (any) _sparks.Add(CellKey.Pack(cell));
        return any;
    }

    private void FindGases()
    {
        if (_knownTable == _world.Materials.Version) return;
        _knownTable = _world.Materials.Version;
        bool before = _gases.Count > 0;
        _gases.Clear();
        _fuels = new GasFlammability?[_world.Materials.Count];
        for (ushort id = 1; id < _fuels.Length; id++)
        {
            if (_world.Materials[id] is not { Kind: MaterialKind.Gas, GasFire: { } fuel }) continue;
            _fuels[id] = fuel;
            _gases.Add(id);
        }
        if (!before && _gases.Count > 0) Needed?.Invoke();
    }

    private GasFlammability? FuelOf(ushort gas) => gas < _fuels.Length ? _fuels[gas] : null;

    private bool CanBurn(Int3 cell, ushort gas) =>
        _world.GetGas(cell, gas) >= _fuels[gas]!.From && HasAir(cell, _fuels[gas]!) && !_fire.IsFireproof(cell);

    /// <summary>Is there not too much smoke, steam or the like for it to burn?</summary>
    private bool HasAir(Int3 cell, GasFlammability fuel)
    {
        if (!_world.Chunks.TryGetValue(World.ChunkOf(cell), out var chunk) || chunk.Gas == null) return true;
        int i = World.LocalIndex(cell);
        long displaced = 0;
        foreach (var layer in chunk.Gas)
            if (layer.Amt[i] != 0 && FuelOf(layer.Mat) == null) displaced += (long)layer.Amt[i] * _world.Materials[layer.Mat].Smothers / 100;
        return displaced < fuel.ChokeAt * World.GasScale;
    }

    // ---- the step ----

    internal void Step()
    {
        if (_knownTable != _world.Materials.Version) FindGases();
        FindChunks();
        if (_chunks.Count == 0 && _burning.Count == 0)
        {
            _steps = 0;
            _sparks.Clear();
            return;
        }
        int generation = _generation;
        List<Exception>? errors = null;
        _world.BeginChange();
        try { StepAll(); }
        finally
        {
            try { _world.EndChange(); }
            catch (Exception e) { World.Note(e, ref errors); }
        }
        if (generation == _generation)
            try { TellRest(); }
            catch (Exception e) { World.Note(e, ref errors); }
        World.Throw(errors);
    }

    /// <summary>The chunks that hold a gas that burns, in a fixed order.</summary>
    private void FindChunks()
    {
        _chunks.Clear();
        if (!_world.AnyGas || _gases.Count == 0) return;
        foreach (var (cc, chunk) in _world.ChunksByPlace)
        {
            if (chunk.Gas == null) continue;
            foreach (var layer in chunk.Gas)
                if (layer.Count > 0 && FuelOf(layer.Mat) != null)
                {
                    _chunks.Add(cc);
                    break;
                }
        }
        _chunks.Sort(static (a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.X.CompareTo(b.X));
    }

    private void StepAll()
    {
        _steps = (_steps + 1) & int.MaxValue;
        _exploded = 0;
        bool changed = _burning.Count > 0;
        if (changed)
            foreach (var key in _burning.Keys.ToArray()) StepCell(key);

        // Flames of things that burn, then sparks, then hot air.
        _cells.Clear();
        _fire.FlameCells(_cells);
        foreach (var c in _cells) Light(c);
        if (_sparks.Count > 0)
            foreach (long key in _sparks.ToArray())
                if (!Light(CellKey.Unpack(key))) _sparks.Remove(key);
        LightHotGas();

        if (!changed && _burning.Count == 0) return;
        Version++;
        _fire.SyncLights();
    }

    private void StepCell((long Cell, ushort Gas) key)
    {
        if (!_burning.TryGetValue(key, out int age)) return; // gone off in the meantime
        var cell = CellKey.Unpack(key.Cell);
        int units = _world.GetGas(cell, key.Gas);
        if (FuelOf(key.Gas) is not { } fuel || units == 0 || !HasAir(cell, fuel) || _fire.IsFireproof(cell))
        {
            _burning.Remove(key);
            return;
        }
        Use(cell, key.Gas, fuel, Math.Min(units, fuel.BurnRate));
        if (age < int.MaxValue) _burning[key] = ++age;
        if (age < fuel.SpreadSteps) return;
        for (int k = 0; k < 6; k++)
        {
            var n = FireSim.Neighbour(cell, k);
            if (_world.GetGas(n, key.Gas) >= fuel.From && _fire.Passage(cell, n)) TryLight(n, key.Gas, spreading: true);
        }
    }

    /// <summary>So much gas burns up in a cell: it is gone, the air gets hot, and what it turns into is there.</summary>
    private void Use(Int3 cell, ushort gas, GasFlammability fuel, int units)
    {
        units = _world.RemoveGas(cell, gas, units);
        UnitsBurnt += units;
        int now = _world.GetTemperatureUnits(cell);
        long flame = (long)fuel.FlameC * World.TemperatureScale;
        if (now < flame && fuel.HeatC > 0) _world.SetTemperatureUnits(cell, (int)Math.Min(flame, now + (long)units * fuel.HeatC * World.TemperatureScale));
        foreach (var give in fuel.Gives)
        {
            if (give.PerUnit <= 0 || !_world.Materials.TryId(give.Gas, out ushort made) || _world.Materials[made].Kind != MaterialKind.Gas) continue;
            long left = (long)units * give.PerUnit;
            GasMade += left;
            left -= Put(cell, left);
            for (int k = 0; k < 6 && left > 0; k++)
            {
                var n = FireSim.Neighbour(cell, k);
                if (_fire.Passage(cell, n)) left -= Put(n, left);
            }
            GasLost += left;

            int Put(Int3 c, long amount) => _world.AddGas(c, made, (int)Math.Min(amount, 255));
        }
    }

    // ---- catching fire ----

    /// <summary>A flame or spark in a cell. True if something in it could burn but has to wait for its turn.</summary>
    private bool Light(Int3 cell)
    {
        bool wait = false;
        foreach (ushort gas in _gases)
            if (_world.GetGas(cell, gas) >= _fuels[gas]!.From) wait |= !TryLight(cell, gas, spreading: false);
        return wait;
    }

    /// <summary>False if it could burn, but too much does already.</summary>
    private bool TryLight(Int3 cell, ushort gas, bool spreading)
    {
        var key = (CellKey.Pack(cell), gas);
        if (_burning.ContainsKey(key) || !CanBurn(cell, gas)) return true;
        var fuel = _fuels[gas]!;
        if (_world.GetGas(cell, gas) >= fuel.ExplodesFrom)
        {
            if (_exploded >= MaxExplosions) return false;
            _exploded++;
            Explode(cell, gas, fuel, fuel.ExplodesFrom.Value);
            return true;
        }
        if (_burning.Count >= _maxBurning) return false;
        for (int k = 0; k < 6 && !spreading; k++) spreading = _burning.ContainsKey((CellKey.Pack(FireSim.Neighbour(cell, k)), gas));
        _burning[key] = 0;
        if (!spreading) _due.Enqueue(new Due(false, new GasExplosion(cell, gas, 0, 0, 0, 0)));
        return true;
    }

    /// <summary>All gas around a cell that is as dense goes at once, the nearest first.</summary>
    private void Explode(Int3 start, ushort gas, GasFlammability fuel, int from)
    {
        var pocket = new List<Int3> { start };
        _seen.Clear();
        _seen.Add(start);
        for (int i = 0; i < pocket.Count; i++)
            for (int k = 0; k < 6 && pocket.Count < MaxPocket; k++)
            {
                var n = FireSim.Neighbour(pocket[i], k);
                if (_world.GetGas(n, gas) >= from && _fire.Passage(pocket[i], n) && CanBurn(n, gas) && _seen.Add(n)) pocket.Add(n);
            }

        int units = 0;
        long x = 0, y = 0, z = 0;
        foreach (var c in pocket)
        {
            units += _world.GetGas(c, gas);
            x += c.X;
            y += c.Y;
            z += c.Z;
        }
        foreach (var c in pocket)
        {
            Use(c, gas, fuel, _world.GetGas(c, gas));
            _burning.Remove((CellKey.Pack(c), gas));
        }

        // From the cell of it nearest to the middle, which itself may lie in a wall.
        var centre = start;
        long best = long.MaxValue;
        foreach (var c in pocket)
        {
            long dx = c.X * (long)pocket.Count - x, dy = c.Y * (long)pocket.Count - y, dz = c.Z * (long)pocket.Count - z;
            long d = dx * dx + dy * dy + dz * dz;
            if (d >= best) continue;
            best = d;
            centre = c;
        }
        int radius = 2;
        while (radius < StructureSim.MaxBlastRadius && 255L * radius * radius * radius < 8L * units) radius++;
        int power = (int)Math.Min((long)fuel.BlastPower * radius, int.MaxValue);
        if (power > 0) _explode(centre, radius, power);
        _due.Enqueue(new Due(true, new GasExplosion(centre, gas, pocket.Count, units, radius, power)));
    }

    /// <summary>Gas that has come to where it is hot enough, or whose place has become so.</summary>
    private void LightHotGas()
    {
        if (!_world.AnyTemperature) return;
        foreach (var cc in _chunks)
        {
            if (((cc.X + cc.Y + cc.Z + _steps) & (LookInterval - 1)) != 0) continue;
            var chunk = _world.Chunks[cc];
            if (chunk.Temp is not { } temp) continue;
            foreach (ushort gas in _gases)
            {
                if (chunk.GasFor(gas) is not { Count: > 0 } layer) continue;
                var amt = layer.Amt;
                int least = _fuels[gas]!.From * World.GasScale;
                long hot = (long)_fuels[gas]!.IgniteC * World.TemperatureScale - _world.AmbientTemperatureUnits;
                for (int i = 0; i < Chunk.Volume; i++)
                    if (amt[i] >= least && temp[i] >= hot) TryLight(World.CellAt(cc, i), gas, spreading: false);
            }
        }
    }

    /// <summary>
    /// An explosion has spread: what burns nearest to its centre, of each gas it reached, is lit in
    /// the next step. The rest catches fire from that. Only takes note.
    /// </summary>
    internal void Blast(StructureSim structure, Int3 centre)
    {
        if (!_world.AnyGas) return;
        foreach (ushort gas in _gases)
        {
            (long Distance, long Key) nearest = (long.MaxValue, 0);
            foreach (var c in structure.BlastCells)
            {
                if (_world.GetGas(c, gas) < _fuels[gas]!.From || !FireSim.InRange(c)) continue;
                long dx = c.X - centre.X, dy = c.Y - centre.Y, dz = c.Z - centre.Z;
                var here = (dx * dx + dy * dy + dz * dz, CellKey.Pack(c));
                if (here.CompareTo(nearest) < 0) nearest = here;
            }
            if (nearest.Distance != long.MaxValue) _sparks.Add(nearest.Key);
        }
    }

    // ---- telling ----

    /// <summary>Is something still to be told: after a load, if the save was made while it was?</summary>
    internal bool HasRest => _due.Count > 0 && !_telling;

    internal void TellRest()
    {
        int generation = _generation;
        List<Exception>? errors = null;
        _telling = true;
        using var telling = _world.Telling();
        try
        {
            while (_due.TryDequeue(out var due))
            {
                if (due.Exploded) Raise(Exploded, due.What);
                else Raise(Ignited, new GasFlame(due.What.Centre, due.What.Gas, 0));
                if (generation != _generation) return;
            }
        }
        finally
        {
            _telling = false;
            World.Throw(errors);
        }

        void Raise<T>(Action<T>? handlers, T what)
        {
            foreach (var handler in Delegate.EnumerateInvocationList(handlers))
            {
                try { handler(what); }
                catch (Exception e) { World.Note(e, ref errors); }
                if (generation != _generation) return;
            }
        }
    }
}
