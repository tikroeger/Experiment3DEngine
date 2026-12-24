namespace Sim;

/// <summary>What form ice has that is not a fill of its own.</summary>
public enum IceForm : byte
{
    /// <summary>The frozen top of a cell of liquid; part of the liquid's amount.</summary>
    Lid,
    /// <summary>A thin sheet on the ground, under whatever fill the cell holds; not part of its amount.</summary>
    Sheet,
}

/// <summary>Ice in a cell, for drawing.</summary>
/// <param name="Units">How much, in 1/255 of a cell.</param>
/// <param name="Material">The material it is of.</param>
public readonly record struct IceCell(Int3 Cell, IceForm Form, int Units, ushort Material);

/// <summary>
/// Freezing and thawing. A cell holds one fill, so ice exists in three forms, between which
/// units pass one for one; nothing is ever made or lost:
///
/// - <b>Lid.</b> A cell of liquid freezes from the top; how many of its units are frozen is
///   kept here, beside the world. To everything else the cell is the liquid it was, except that the
///   frozen units do not flow, and that the lid carries grains and people. Its thickness is
///   that number.
/// - <b>A fill of ice.</b> When all of a cell is frozen, its fill becomes the ice material: a
///   rigid fill that falls if nothing holds it and does not spread. Then the liquid under it starts to freeze.
/// - <b>Sheet.</b> A film on the ground (up to <see cref="MaxSheet"/> units) leaves the fill
///   layer when it is frozen and lies on the ground of its cell. So snow and sand come to lie in the same cell, on
///   the ice, instead of a metre above it, and the pavement under them is as icy as before.
///
/// Thawing runs the same way back. The speed is the material's (<see cref="Freezing"/>) and
/// proportional to the distance from the freezing point; that is the latent heat. Under the open sky the
/// part of it that is the weather's is scaled by <see cref="Simulation.AmbientRate"/>, like the thaw of snow.
///
/// Only cells where something freezes or thaws are looked at; a frozen world is at rest.
/// </summary>
public sealed partial class IceSim
{
    /// <summary>The most ice, in 1/255 m, that lies on the ground as a sheet; more is a fill of ice.</summary>
    public const int MaxSheet = 32;
    /// <summary>The thinnest lid that snow and sand lie on.</summary>
    public const int CarriesGrains = 8;
    /// <summary>Steps for which ice that is too thin for who stands on it still holds.</summary>
    public const int CrackSteps = 10;
    /// <summary>Events of ice that may be raised inside one another; deeper down, <see cref="Break"/> returns 0.</summary>
    public const int MaxNesting = 16;

    private readonly World _world;
    private readonly MaterialSim _materials;
    private readonly Func<(int Num, int Den)> _ambientRate;
    private readonly Func<IReadOnlyList<Agent>> _agents;
    private readonly ThermalSim _thermal;

    /// <summary>Liquid and frozen units by cell.</summary>
    private readonly Dictionary<long, (ushort Liquid, byte Units)> _lids = new();
    private readonly Dictionary<long, (ushort Liquid, byte Units)> _sheets = new();
    private readonly HashSet<long> _active = new();
    /// <summary>Ice under too much weight, with the steps it has held.</summary>
    private readonly SortedDictionary<long, int> _cracks = new();
    private long _tick;
    /// <summary>Goes up when a load replaces everything, so that work under way when a handler loaded a file stops.</summary>
    private int _generation;
    /// <summary>Whether the step has changed the world at the cell just looked at.</summary>
    private bool _edited;
    /// <summary>The weather as it was when all cells were last looked at for it; null if that is still to be done.</summary>
    private (int Ambient, bool Acts)? _seen;

    internal IceSim(World world, MaterialSim materials, ThermalSim thermal, Func<(int, int)> ambientRate, Func<IReadOnlyList<Agent>> agents)
    {
        _world = world;
        _materials = materials;
        _thermal = thermal;
        _ambientRate = ambientRate;
        _agents = agents;
        FindLiquids();
        _lookedWith = _knownTable;
        // These all only take note, for the next step: they may run in the middle of a change of the world.
        world.ChangedNow += OnChanged;
        world.TemperatureChangedNow += Wake;
        world.Entities.BlockingChangedNow += OnBlockingChanged;
        thermal.TableChanged += FindLiquids;
        world.Reloaded += OnReloaded;
        world.AttachOptionalState(StateKey, StateVersion, SaveState, PrepareState);
    }

    /// <summary>
    /// Raised when somebody stands on ice too thin to carry them (<see cref="MaterialDef.Bears"/>
    /// for each person on the cell), once for each time. They have <see cref="CrackSteps"/> steps to get off it.
    /// </summary>
    public event Action<Int3, Agent>? Cracking;
    /// <summary>
    /// Raised when ice has given way: its cell, now liquid, and how thick it was. The engine moves nobody: whoever stood
    /// there is over open water, and what comes of it is the game's rule (<see cref="Nav.SnapToStandable"/> finds the edge).
    /// </summary>
    public event Action<Int3, int>? Broke;

    /// <summary>Cells the next step will look at; 0 means that nothing is freezing or thawing.</summary>
    public int AwakeCount => _active.Count + _cracks.Count + _due.Count;
    /// <summary>Goes up whenever ice changes; lets a view know when to look again.</summary>
    public long Version { get; private set; }
    /// <summary>Units of liquid that have frozen so far.</summary>
    public long UnitsFrozen { get; private set; }
    /// <summary>Units of ice that have thawed or broken so far.</summary>
    public long UnitsThawed { get; private set; }
    /// <summary>Units of sheet ice that a block was built onto, which destroys it as it does fill.</summary>
    public long UnitsDestroyed { get; private set; }

    /// <summary>How many units of the liquid in a cell are frozen; 0 where there is none, or where all of it is ice.</summary>
    public int LidIn(Int3 cell) => _lids.Count > 0 && _lids.TryGetValue(CellKey.Pack(cell), out var lid) ? lid.Units : 0;

    /// <summary>Units of ice lying on the ground of a cell.</summary>
    public int SheetIn(Int3 cell) => _sheets.Count > 0 && _sheets.TryGetValue(CellKey.Pack(cell), out var sheet) ? sheet.Units : 0;

    /// <summary>As <see cref="SheetIn(Int3)"/>, with the ice material.</summary>
    public int SheetIn(Int3 cell, out ushort ice)
    {
        ice = 0;
        if (_sheets.Count == 0 || !_sheets.TryGetValue(CellKey.Pack(cell), out var sheet)) return 0;
        ice = IceOf(sheet.Liquid);
        return sheet.Units;
    }

    /// <summary>All ice that is not a fill of its own, in a fixed order (sheets after lids, each by height, then Z, then X). A new list on every call.</summary>
    public IReadOnlyList<IceCell> Cells
    {
        get
        {
            var list = new List<IceCell>(_lids.Count + _sheets.Count);
            foreach (var (key, lid) in _lids.OrderBy(p => p.Key)) list.Add(new(CellKey.Unpack(key), IceForm.Lid, lid.Units, IceOf(lid.Liquid)));
            foreach (var (key, sheet) in _sheets.OrderBy(p => p.Key)) list.Add(new(CellKey.Unpack(key), IceForm.Sheet, sheet.Units, IceOf(sheet.Liquid)));
            return list;
        }
    }

    /// <summary>Units of sheet ice of a liquid in the whole world; together with the fill of the liquid and of its ice, all there is.</summary>
    public long TotalSheet(ushort liquid)
    {
        long sum = 0;
        foreach (var sheet in _sheets.Values)
            if (sheet.Liquid == liquid) sum += sheet.Units;
        return sum;
    }

    // ---- which materials freeze ----

    private int _knownTable = -1, _lookedWith;
    /// <summary>Per material: how it freezes, or null.</summary>
    private Freezing?[] _rules = Array.Empty<Freezing?>();
    /// <summary>Per material: the ice it freezes into, or 0.</summary>
    private ushort[] _iceOf = Array.Empty<ushort>();
    /// <summary>Per material: the liquid it thaws into, or 0.</summary>
    private ushort[] _liquidOf = Array.Empty<ushort>();
    private bool _any;

    /// <summary>Called once there is a liquid that freezes: from then on the ice needs its steps.</summary>
    internal Action? Needed;
    internal bool IsNeeded => _any;

    private ushort IceOf(ushort liquid) => liquid < _iceOf.Length ? _iceOf[liquid] : (ushort)0;
    private ushort LiquidOf(ushort ice) => ice < _liquidOf.Length ? _liquidOf[ice] : (ushort)0;

    private void FindLiquids()
    {
        var materials = _world.Materials;
        if (_knownTable == materials.Version) return;
        _knownTable = materials.Version;
        _rules = new Freezing?[materials.Count];
        bool any = false;
        _iceOf = new ushort[materials.Count];
        _liquidOf = new ushort[materials.Count];
        for (ushort id = 1; id < materials.Count; id++)
        {
            var def = materials[id];
            if (def.Kind != MaterialKind.Liquid || def.Freeze is not { } freeze) continue;
            if (!materials.TryId(freeze.Into, out ushort ice) || materials[ice] is not { Kind: MaterialKind.Granular, Rigid: true }) continue;
            if (_liquidOf[ice] != 0) continue; // two liquids with one ice: it could not thaw back into both
            _iceOf[id] = ice;
            _rules[id] = freeze;
            _liquidOf[ice] = id;
            any = true;
        }
        _thermal.Looked = any ? Wake : null;
        bool first = any && !_any;
        _any = any;
        if (first) Needed?.Invoke();
    }

    /// <summary>What no longer freezes by the table has no ice: lids are liquid again, sheets are gone.</summary>
    private void ForgetOldLiquids()
    {
        foreach (var (key, lid) in _lids.ToArray())
        {
            if (IceOf(lid.Liquid) != 0) continue;
            SetLid(key, lid.Liquid, 0);
            _materials.Wake(CellKey.Unpack(key)); // it may flow now
        }
        foreach (var (key, sheet) in _sheets.ToArray())
        {
            if (IceOf(sheet.Liquid) != 0) continue;
            UnitsDestroyed += sheet.Units;
            SetSheet(key, sheet.Liquid, 0);
        }
        if (_any) return;
        _active.Clear();
        _cracks.Clear();
    }

    private Freezing Rule(ushort liquid) => _rules[liquid]!;

    // ---- waking ----

    /// <summary>How far below a new roof cells are looked at.</summary>
    private const int MaxRoof = 1024;
    private const int CellLimit = 1 << 20;
    private static bool InRange(Int3 c) =>
        c.X is > -CellLimit and < CellLimit && c.Y is > -CellLimit and < CellLimit && c.Z is > -CellLimit and < CellLimit;

    private void SetFill(Int3 c, ushort mat, int amount)
    {
        _edited = true;
        _world.SetFill(c, mat, (byte)amount);
    }

    /// <summary>Queues a cell if there is anything in it that could freeze or thaw at its temperature.</summary>
    private void Wake(Int3 c)
    {
        if (!_any || !InRange(c)) return;
        long key = CellKey.Pack(c);
        if (_sheets.Count > 0 && _sheets.ContainsKey(key) || _lids.Count > 0 && _lids.ContainsKey(key))
        {
            _active.Add(key);
            return;
        }
        var (mat, amt) = _world.GetFill(c);
        if (amt == 0) return;
        if (LiquidOf(mat) != 0) _active.Add(key);
        else if (IceOf(mat) != 0 && _world.GetTemperatureUnits(c) < Point(mat)) _active.Add(key);
    }

    private int Point(ushort liquid) => Math.Clamp(Rule(liquid).PointC, -10_000, 10_000) * World.TemperatureScale;

    private void OnChanged(Int3 p)
    {
        if (_knownTable != _world.Materials.Version) FindLiquids(); // may be the first of a new material
        if (!_any || !InRange(p)) return;
        long key = CellKey.Pack(p);
        // What is kept here must fit the world at every moment, whoever changed it.
        if (_lids.Count > 0 && _lids.TryGetValue(key, out var lid))
        {
            var (mat, amt) = _world.GetFill(p);
            if (mat != lid.Liquid || amt == 0) SetLid(key, lid.Liquid, 0);
            else if (amt < lid.Units) SetLid(key, lid.Liquid, amt);
        }
        if (_sheets.Count > 0 && _sheets.TryGetValue(key, out var sheet) && _world.IsFullSolid(p))
        {
            UnitsDestroyed += sheet.Units;
            SetSheet(key, sheet.Liquid, 0);
        }
        Wake(p);
        Wake(p + Int3.Up);
        Wake(p + Int3.Down);
        // Where the weather does nothing, what lay idle under the sky freezes or thaws once it has a roof.
        if (_world.CoverAt(p) != ColumnCover.None && _ambientRate().Num == 0) WakeBelow(p);
        if (_sheets.Count > 0) WakeBeside(p);
    }

    private void WakeBelow(Int3 roof)
    {
        for (var c = _world.CoverAt(roof) == ColumnCover.Block ? roof + Int3.Down : roof; c.Y >= Math.Max(MaterialSim.KillY, roof.Y - MaxRoof); c += Int3.Down)
        {
            var cover = _world.CoverAt(c);
            if (cover == ColumnCover.Block) return;
            Wake(c);
            if (cover == ColumnCover.Floor && c != roof) return;
        }
    }

    /// <summary>A door or hatch has opened or shut: the water of a sheet may get out now.</summary>
    private void OnBlockingChanged(Int3 p)
    {
        if (_sheets.Count == 0) return;
        Wake(p);
        Wake(p + Int3.Down);
        WakeBeside(p);
    }

    private void WakeBeside(Int3 p)
    {
        // A sheet shut in under sand waits for room beside it.
        Wake(new Int3(p.X + 1, p.Y, p.Z));
        Wake(new Int3(p.X - 1, p.Y, p.Z));
        Wake(new Int3(p.X, p.Y, p.Z + 1));
        Wake(new Int3(p.X, p.Y, p.Z - 1));
    }

    /// <summary>The weather turned across a freezing point, or came to a stop or started: every cell is worth a look.</summary>
    private void LookAtWeather()
    {
        var now = (Ambient: _world.AmbientTemperatureUnits, Acts: _ambientRate().Num > 0);
        if (_seen is { } seen)
        {
            if (seen == now) return;
            bool turned = seen.Acts != now.Acts;
            for (ushort id = 1; id < _iceOf.Length && !turned; id++)
                if (_iceOf[id] != 0) turned = Math.Sign(seen.Ambient - Point(id)) != Math.Sign(now.Ambient - Point(id));
            _seen = now;
            if (!turned) return;
        }
        _seen = now;
        foreach (long key in _lids.Keys) _active.Add(key);
        foreach (long key in _sheets.Keys) _active.Add(key);
        foreach (var (cc, chunk) in _world.Chunks)
            for (int i = 0; i < Chunk.Volume; i++)
                if (chunk.FillAmt[i] != 0 && (IceOf(chunk.FillMat[i]) != 0 || LiquidOf(chunk.FillMat[i]) != 0)) Wake(World.CellAt(cc, i));
    }

    // ---- the books ----

    /// <summary>Told of a cell whose lid no longer carries anything. Only to take note: the world may be in the middle of a change.</summary>
    internal Action<Int3>? LidGone;

    private void SetLid(long key, ushort liquid, int units)
    {
        if (units < CarriesGrains && LidGone != null) LidGone(CellKey.Unpack(key));
        if (units <= 0) _lids.Remove(key);
        else _lids[key] = (liquid, (byte)units);
        BooksChanged();
    }

    private void SetSheet(long key, ushort liquid, int units)
    {
        if (units <= 0) _sheets.Remove(key);
        else _sheets[key] = (liquid, (byte)units);
        BooksChanged();
    }

    private void BooksChanged()
    {
        Version++;
        _world.Ice = _lids.Count > 0 || _sheets.Count > 0 ? this : null;
    }

    // ---- the step ----

    internal void Step()
    {
        int generation = _generation;
        TellDue(); // what a handler that threw, or a save in the middle, has left
        if (generation != _generation) return;
        _world.BeginChange();
        try { StepAll(); }
        finally { _world.EndChange(); }
        // If a handler of a cell event has loaded a file, what is due is the file's, and for the next step.
        if (generation == _generation) TellDue();
    }

    private void StepAll()
    {
        FindLiquids();
        if (_lookedWith != _knownTable)
        {
            // New to the table since the last step, and may be lying about in the cold already.
            _lookedWith = _knownTable;
            _seen = null;
            ForgetOldLiquids();
        }
        if (!_any) return;
        LookAtWeather();
        if (_active.Count > 0)
        {
            _tick++;
            var cells = _active.ToArray();
            Array.Sort(cells);
            foreach (long key in cells)
            {
                // One that changed the world gets another look, since that may have woken it anew.
                _edited = false;
                if (!StepCell(key, CellKey.Unpack(key)) && !_edited) _active.Remove(key);
            }
        }
        if (_cracks.Count > 0 || _agents().Count > 0) Load();
        if (_active.Count + _cracks.Count == 0) _tick = 0;
    }

    /// <summary>
    /// How far beyond a freezing point a cell is, as a fraction: below 0 it freezes. Under the
    /// open sky what the weather does counts at its rate, and what a fire or a cooler does counts
    /// in full. A little heat in the cold leaves less for the weather to do; it thaws nothing
    /// before the cell itself is above the point.
    /// </summary>
    private long Excess(Int3 c, int point, out long den)
    {
        int ambient = Math.Clamp(_world.AmbientTemperatureUnits, -10_000 * World.TemperatureScale, 10_000 * World.TemperatureScale);
        int delta = _world.GetTemperatureUnits(c) - _world.AmbientTemperatureUnits;
        den = 1;
        if (!_world.IsExposedToSky(c)) return (long)ambient - point + delta;
        var rate = _ambientRate();
        den = rate.Den;
        long weather = (long)ambient - point, both = weather + delta;
        if (weather == 0 || delta == 0 || Math.Sign(weather) == Math.Sign(delta)) return weather * rate.Num + delta * den;
        return Math.Sign(both) == Math.Sign(weather) ? both * rate.Num : both * den;
    }

    /// <summary>Whole units for this step; the fraction becomes one more on some steps, by a hash of cell and step, so that the average is right.</summary>
    private int Units(long excess, long den, int rate, Int3 c)
    {
        Int128 due = (Int128)Math.Abs(excess) * rate;
        Int128 whole = 1024 * (Int128)den;
        int units = (int)Int128.Min(due / whole, 255);
        uint h = (uint)(c.X * 73856093) ^ (uint)(c.Y * 19349663) ^ (uint)(c.Z * 83492791) ^ (uint)(_tick * 2654435761L);
        h ^= h >> 15;
        h *= 0x2C1B3C6D;
        h ^= h >> 12;
        h *= 0x297A2D39;
        h ^= h >> 15;
        if (((h * whole) >> 32) < due % whole) units++;
        return units;
    }

    /// <summary>One cell freezes or thaws a little. True if there is more to do in it.</summary>
    private bool StepCell(long key, Int3 c)
    {
        var (mat, amt) = _world.GetFill(c);
        if (_sheets.TryGetValue(key, out var sheet) && StepSheet(key, c, sheet, mat, amt, out bool more)) return more;
        if (amt == 0) return false;

        ushort liquid = IceOf(mat) != 0 ? mat : LiquidOf(mat);
        if (liquid == 0) return false;
        ushort ice = IceOf(liquid);
        int frozen = mat == ice ? amt : _lids.TryGetValue(key, out var lid) ? lid.Units : 0;
        long excess = Excess(c, Point(liquid), out long den);
        var above = _world.HasFloorIn(c + Int3.Up) ? (Mat: (ushort)0, Amt: (byte)0) : _world.GetFill(c + Int3.Up);

        if (excess <= 0 && mat == liquid && frozen >= amt)
        {
            // The water ran off from under its lid.
            FreezeThrough(key, c, liquid, ice, amt);
            return true;
        }
        if (excess < 0)
        {
            if (mat == ice) return Settle(c, liquid, ice, amt);
            // From the top down: only where no liquid lies on it.
            if (above.Amt > 0 && above.Mat == liquid) return false;
            int more2 = Math.Min(Units(excess, den, Rule(liquid).Rate, c), amt - frozen);
            UnitsFrozen += more2;
            if (frozen + more2 < amt)
            {
                if (more2 > 0) SetLid(key, liquid, frozen + more2);
                return true;
            }
            FreezeThrough(key, c, liquid, ice, amt);
            return true;
        }

        if (excess == 0 || frozen == 0) return mat == ice && Settle(c, liquid, ice, amt);
        // From the top down as well, unless something is heating this very cell.
        if (above.Amt > 0 && above.Mat == ice && _world.GetTemperatureUnits(c) <= _world.AmbientTemperatureUnits) return false;
        int less = Math.Min(Units(excess, den, Rule(liquid).Rate, c), frozen);
        if (less == 0) return true;
        Thaw(key, c, liquid, mat, amt, frozen - less, less);
        return frozen > less;
    }

    private void Thaw(long key, Int3 c, ushort liquid, ushort mat, byte amt, int left, int units)
    {
        UnitsThawed += units;
        SetLid(key, liquid, left);
        if (mat != liquid) SetFill(c, liquid, amt); // was ice through and through: liquid with a lid now
        else _materials.Wake(c); // what the lid held back may flow
    }

    /// <summary>The whole cell is frozen: a film on the ground becomes a sheet, anything more a fill of ice.</summary>
    private void FreezeThrough(long key, Int3 c, ushort liquid, ushort ice, byte amt)
    {
        var sheet = _sheets.TryGetValue(key, out var s) && s.Liquid == liquid ? s.Units : 0;
        SetLid(key, liquid, 0);
        if (amt + sheet <= MaxSheet && OnGround(c) && (sheet > 0 || !_sheets.ContainsKey(key)))
        {
            SetSheet(key, liquid, amt + sheet);
            SetFill(c, MaterialTable.Air, 0);
        }
        else if (amt + sheet <= 255)
        {
            if (sheet > 0) SetSheet(key, liquid, 0);
            SetFill(c, ice, (byte)(amt + sheet));
        }
        else SetFill(c, ice, amt);
    }

    private bool OnGround(Int3 c) => _world.HasFloorIn(c) || _world.IsFullSolid(c + Int3.Down);

    /// <summary>
    /// A fill of ice finds its place: fallen into water it floats as a lid on it, a little of it on
    /// the ground is a sheet. True if that changed something.
    /// </summary>
    private bool Settle(Int3 c, ushort liquid, ushort ice, byte amt)
    {
        long key = CellKey.Pack(c);
        if (OnGround(c))
        {
            int there = 0;
            if (_sheets.TryGetValue(key, out var sheet))
            {
                if (sheet.Liquid != liquid) return false;
                there = sheet.Units;
            }
            if (amt + there > MaxSheet || _world.GetFill(c + Int3.Up).Amt > 0) return false;
            SetSheet(key, liquid, amt + there);
            SetFill(c, MaterialTable.Air, 0);
            return true;
        }
        var below = c + Int3.Down;
        var (belowMat, belowAmt) = _world.GetFill(below);
        if (belowMat != liquid || belowAmt is 0 or 255) return false;
        int moved = Math.Min(amt, 255 - belowAmt);
        long belowKey = CellKey.Pack(below);
        int lid = _lids.TryGetValue(belowKey, out var l) ? l.Units : 0;
        SetLid(belowKey, liquid, lid + moved);
        SetFill(below, liquid, (byte)(belowAmt + moved));
        SetFill(c, ice, (byte)(amt - moved));
        return true;
    }

    /// <summary>
    /// A sheet thaws, or loses the ground under it. True if that settles what happens to the
    /// cell in this step; a sheet that has nothing to do leaves the step to the fill above it.
    /// </summary>
    private bool StepSheet(long key, Int3 c, (ushort Liquid, byte Units) sheet, ushort mat, byte amt, out bool more)
    {
        more = false;
        ushort ice = IceOf(sheet.Liquid);
        if (!OnGround(c))
        {
            // It falls, as a fill of ice, if it is free to.
            if (amt != 0) return false;
            SetSheet(key, sheet.Liquid, 0);
            SetFill(c, ice, sheet.Units);
            return true;
        }
        long excess = Excess(c, Point(sheet.Liquid), out long den);
        if (excess <= 0 || mat == ice) return false;
        int less = Math.Min(Units(excess, den, Rule(sheet.Liquid).Rate, c), sheet.Units);
        more = true;
        if (less == 0) return true;

        // The water stays in the cell, or gets out from under what lies on the ice.
        for (int k = -1; k < 5; k++)
        {
            var to = k switch
            {
                < 0 => c,
                0 => c + Int3.Up,
                1 => new Int3(c.X + 1, c.Y, c.Z),
                2 => new Int3(c.X, c.Y, c.Z + 1),
                3 => new Int3(c.X - 1, c.Y, c.Z),
                _ => new Int3(c.X, c.Y, c.Z - 1),
            };
            if (k >= 0 && _world.IsFullSolid(to)) continue;
            if (k == 0 && (_world.HasFloorIn(to) || _world.Blockers != null && _world.Entities.FaceBlocksMovement(to, Axis.Y))) continue;
            if (k > 0 && _materials.Walled(c, to)) continue;
            var (toMat, toAmt) = _world.GetFill(to);
            if (toAmt != 0 && toMat != sheet.Liquid) continue;
            int fits = Math.Min(less, 255 - toAmt);
            if (fits == 0) continue;
            UnitsThawed += fits;
            SetSheet(key, sheet.Liquid, sheet.Units - fits);
            SetFill(to, sheet.Liquid, (byte)(toAmt + fits));
            more = sheet.Units > fits;
            return true;
        }
        more = false; // shut in: until something around it changes
        return false;
    }

    // ---- weight ----

    private readonly SortedDictionary<long, (int Count, Agent First)> _load = new();

    /// <summary>Ice under more people than it carries holds for a moment and then gives way.</summary>
    private void Load()
    {
        var agents = _agents();
        _load.Clear();
        for (int i = 0; i < agents.Count; i++)
        {
            if (agents[i].TakenOut) continue; // holds no cell, as for navigation and construction
            if (!_world.IceUnder(agents[i].Cell, out var cell, out int thickness, out _) || thickness is < CarriesGrains or int.MaxValue) continue;
            long key = CellKey.Pack(cell);
            _load[key] = _load.TryGetValue(key, out var l) ? (l.Count + 1, l.First) : (1, agents[i]);
        }
        if (_load.Count == 0 && _cracks.Count == 0) return;

        foreach (long key in _cracks.Keys.ToArray())
            if (!_load.ContainsKey(key)) _cracks.Remove(key);
        foreach (var (key, load) in _load)
        {
            // Looked at afresh: ice that gave way just now may have been part of this.
            if (!_world.IceUnder(load.First.Cell, out var now, out int thickness, out int bears) || CellKey.Pack(now) != key || thickness >= (long)bears * load.Count)
            {
                _cracks.Remove(key);
                continue;
            }
            int held = _cracks.GetValueOrDefault(key);
            if (held + 1 < CrackSteps)
            {
                _cracks[key] = held + 1;
                if (held == 0) _due.Enqueue((key, 0, load.First.Id, 1));
            }
            else
            {
                _cracks.Remove(key);
                BreakIce(now);
            }
        }
    }

    /// <summary>
    /// Breaks the ice in a cell, whatever it carries: its lid, or the cell of ice, is liquid
    /// again. Returns how many units that were; 0 if there was no ice over liquid. For blows, ice axes and heavy things.
    /// </summary>
    public int Break(Int3 cell)
    {
        if (_depth >= MaxNesting || !InRange(cell)) return 0;
        FindLiquids();
        int units, generation = _generation;
        _world.BeginChange();
        try { units = BreakIce(cell); }
        finally { _world.EndChange(); }
        if (generation == _generation) TellDue();
        return units;
    }

    /// <summary>Only within a change of the world.</summary>
    private int BreakIce(Int3 cell)
    {
        var (mat, amt) = _world.GetFill(cell);
        long key = CellKey.Pack(cell);
        ushort liquid = LiquidOf(mat);
        int units;
        if (amt > 0 && liquid != 0 && !_world.OnFirmGround(cell)) units = amt;
        else if (_lids.TryGetValue(key, out var lid)) (liquid, units) = (lid.Liquid, lid.Units);
        else return 0;
        Thaw(key, cell, liquid, mat, amt, 0, units);
        _due.Enqueue((key, units, -1, _depth + 1));
        return units;
    }

    // ---- telling ----

    /// <summary>
    /// What is still to be told, in order: <see cref="Broke"/> with its units, or, with 0 units,
    /// <see cref="Cracking"/> under an agent. A step is one change of the world, so its events
    /// wait here until all of it is done. The list is in the save; what a handler that throws has
    /// cut short is told at the start of the next step. Depth is how many of these events it came
    /// about inside of, and is not saved.
    /// </summary>
    private readonly Queue<(long Key, int Units, int Agent, int Depth)> _due = new();
    private bool _telling;
    private int _depth;

    /// <summary>Not in the middle of a change of the world, nor inside itself: what a handler breaks is told after what was due before it.</summary>
    private void TellDue()
    {
        if (_telling || !_world.IsWhole) return;
        int generation = _generation;
        _telling = true;
        try
        {
            while (_due.TryDequeue(out var due))
            {
                _depth = due.Depth;
                var cell = CellKey.Unpack(due.Key);
                if (due.Units > 0) Broke?.Invoke(cell, due.Units);
                else if (OnCrack(due.Key, due.Agent) is { } agent) Cracking?.Invoke(cell, agent);
                if (generation != _generation) return;
                _depth = 0;
            }
        }
        finally
        {
            _telling = false;
            _depth = 0;
        }
    }

    /// <summary>The agent, if they still stand on that cracking ice, or whoever else does: a handler before may have moved them.</summary>
    private Agent? OnCrack(long key, int id)
    {
        if (!_cracks.ContainsKey(key)) return null;
        Agent? other = null;
        foreach (var agent in _agents())
        {
            if (agent.TakenOut || !_world.IceUnder(agent.Cell, out var cell, out _, out _) || CellKey.Pack(cell) != key) continue;
            if (agent.Id == id) return agent;
            other ??= agent;
        }
        return other;
    }
}
