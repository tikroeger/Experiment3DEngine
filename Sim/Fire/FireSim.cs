namespace Sim;

/// <summary>
/// Fire: which blocks, thin walls and floors, fills and entities burn, and what that does.
/// What can burn, and how, is data (<see cref="Flammability"/>); nothing in the default
/// material table does.
///
/// A fire is a small record for the thing that burns. Each step it
///
/// - heats the air at its surface (the temperature layer; <see cref="ThermalSim"/> does the rest),
/// - uses up fuel and gives off gas into the gas layer, in exact proportion,
/// - lights flammable things its flame touches, soonest what is above it,
/// - goes out if it has no air, is doused or stays too cold.
///
/// Apart from the flame, anything flammable catches fire where the air at its surface is hot
/// enough, whatever heated it.
///
/// <b>Air.</b> There is no oxygen layer. Gas in a cell displaces air
/// (<see cref="MaterialDef.Smothers"/>): from <see cref="Flammability.ChokeAt"/> on, fire has
/// none there. So a fire in a closed room chokes on its own smoke, and an open door that lets
/// the smoke out keeps it alive, with nothing else to simulate, store or save, and steam puts
/// fire out by the same rule.
///
/// <b>Order and handlers.</b> Everything runs in the order of <see cref="FireTarget"/>, with no
/// random numbers. A step is one change of the world: handlers of any event run when all of it
/// is done, those of cell events first and then those of the fire's own, in the order in which
/// things happened. They may light and put out fires and change the world; what comes of that is
/// told after what was due before. They may load a file: then the rest is void (see _generation).
/// What is still to be told is saved, and a handler that throws does not lose it. Handlers that
/// light things in answer to one another are cut off after <see cref="MaxNesting"/> events.
/// </summary>
public sealed partial class FireSim
{
    /// <summary>Steps without air, or in the cold, after which a fire is out.</summary>
    public const int StarveSteps = 20;
    /// <summary>Steps for which something that was put out does not catch fire again.</summary>
    public const int DampSteps = 100;
    /// <summary>Events of fire that may be raised inside one another; deeper down, Ignite returns false.</summary>
    public const int MaxNesting = 16;
    /// <summary>Default of <see cref="MaxBurning"/>.</summary>
    public const int DefaultMaxBurning = 512;
    /// <summary>Default of <see cref="MaxLights"/>.</summary>
    public const int DefaultMaxLights = 12;

    /// <summary>Contact and hot air are looked at on one step in this many.</summary>
    private const int LookInterval = 4;
    /// <summary>Temperature in °C to which water, snow or a command cools the air around what it puts out.</summary>
    private const int DousedC = 50;
    /// <summary>Amount of water, snow or sand lying on something that puts it out…</summary>
    private const int DouseOnTop = 4;
    /// <summary>…and standing against its side.</summary>
    private const int DouseBeside = 48;
    private const int MaxAge = 1_000_000_000, MaxBurnt = 1_000_000_000;

    private sealed class Flame
    {
        public ushort Mat;
        /// <summary>Where it burnt last; for an entity that is gone, the only thing left to say.</summary>
        public Int3 Cell;
        public int Age;
        /// <summary>Units burnt.</summary>
        public int Burnt;
        /// <summary>Sixteenths of a unit burnt on top of that.</summary>
        public int Sub;
        /// <summary>Steps without air or warmth in a row.</summary>
        public int Starved;
        public bool Choked;
        /// <summary>The side of a thin piece that burns; both once the fire has come through, and for everything else.</summary>
        public FaceSide Side;
        /// <summary>The chunks in which a change may matter to it, as counted in <see cref="_near"/>; none if <see cref="Counted"/> is not set.</summary>
        public Int3 From, To;
        public bool Counted;
    }

    private readonly World _world;
    private readonly ThermalSim _thermal;
    private readonly Func<LightMap?> _lightMap;
    private ChunkCursor _cursor;

    private readonly SortedDictionary<FireTarget, Flame> _flames = new();
    /// <summary>What has burnt in part and does not burn now, with how much of it is gone. Not for fill, whose amount says it.</summary>
    private readonly SortedDictionary<FireTarget, (ushort Mat, int Burnt, FaceSide Side)> _scorched = new();
    /// <summary>What was put out lately, with the steps for which it will not burn.</summary>
    private readonly SortedDictionary<FireTarget, int> _damp = new();
    /// <summary>Fires that water, snow or sand has come to since the last step.</summary>
    private readonly SortedSet<FireTarget> _doused = new();
    /// <summary>Cells hot enough to light something, to be looked at.</summary>
    private readonly HashSet<long> _hot = new();
    private readonly List<Box3> _fireproof = new();
    private int _maxBurning = DefaultMaxBurning, _maxLights = DefaultMaxLights;
    /// <summary>Counts steps while there is anything to do; back to 0 when there is not.</summary>
    private int _steps;
    /// <summary>Goes up when a load replaces everything, so that a loop that caused it stops.</summary>
    private int _generation;
    private bool _stepping, _lightsStale;

    internal FireSim(World world, ThermalSim thermal, Func<LightMap?> lightMap)
    {
        _world = world;
        _thermal = thermal;
        _lightMap = lightMap;
        _cursor = new ChunkCursor(world);
        FindFuels();
        _noticedFrom = thermal.HotUnits; // a new simulation looks at every warm cell anyway
        thermal.Hot = c => _hot.Add(CellKey.Pack(c));
        // These all only take note, for the next step: they may run in the middle of a change of the world.
        world.ChangedNow += OnChanged;
        world.TemperatureChangedNow += OnTemperatureChanged;
        world.AmbientChanged += QueueHotCells;
        world.Entities.BlockingChangedNow += DouseAround; // a door between sand and a fire
        thermal.TableChanged += FindFuels;
        world.Entities.Now += (what, e, _) =>
        {
            if (what is World.Event.Added or World.Event.Moved) OnEntityMoved(e);
            else if (what == World.Event.Removed)
            {
                _scorched.Remove(FireTarget.Of(e));
                _damp.Remove(FireTarget.Of(e));
            }
        };
        world.Reloaded += OnReloaded;
        world.Loaded += () =>
        {
            _nearStale = true; // only now is every burning entity sure to be there
            SyncLights(); // and gas that burns
            _sidesInFile = null;
        };
        world.AttachOptionalState(StateKey, StateVersion, SaveState, PrepareState);
        world.AttachOptionalState(SidesKey, SidesVersion, SaveSides, PrepareSides);
    }

    /// <summary>Where the agent with an id is; null if there is none, or it is taken out.</summary>
    internal Func<int, Int3?>? BearerCell;
    /// <summary>Where the entity with an id flies; null if it does not.</summary>
    internal Func<int, Int3?>? FlyingCell;
    /// <summary>Is there an agent with this id that is taken out?</summary>
    internal Func<int, bool>? BearerAway;

    /// <summary>Told when something that shines as a lamp while it burns (<see cref="EntityDef.BurnsInHand"/>) has begun or ceased to burn.</summary>
    internal Action<Entity>? LampChanged;

    /// <summary>Told of every cell in which a block or thin wall has burnt away.</summary>
    internal Action<Int3>? StructureGone;

    /// <summary>Called once there is something in the tables that burns: from then on the fire needs its steps.</summary>
    internal Action? Needed;
    internal bool IsNeeded => _anyFuel;

    /// <summary>Raised when something has caught fire, by itself or by <see cref="Ignite(FireTarget)"/>.</summary>
    public event Action<FireInfo>? Ignited;
    /// <summary>Raised when something has burnt up, after it was taken out of the world and its ash put there.</summary>
    public event Action<FireInfo>? BurntOut;
    /// <summary>Raised when a fire has gone out with fuel left.</summary>
    public event Action<FireInfo, FireEnd>? Extinguished;

    /// <summary>
    /// The most things that may burn at once. When that many do, nothing else catches fire:
    /// <see cref="Ignite(FireTarget)"/> returns false, and what is hot or in the flames waits
    /// until one has gone out; those waiting get their turn in the fixed order (fires that touch
    /// them from low to high, then hot cells). Lowering it puts nothing out. Saved with the world.
    /// </summary>
    public int MaxBurning
    {
        get => _maxBurning;
        set => _maxBurning = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    /// <summary>The most lights that <see cref="Lights"/> stands for all fires with. Saved with the world.</summary>
    public int MaxLights
    {
        get => _maxLights;
        set
        {
            _maxLights = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
            FlamesChanged();
        }
    }

    /// <summary>Number of fires. (Something burning that was just taken away counts until the next step, and a torch for as long as its bearer is taken out.)</summary>
    public int BurningCount => _flames.Count;
    /// <summary>Fires, hot cells and wet things that the next step will look at; 0 means there is nothing to do.</summary>
    public int AwakeCount => _flames.Count + _hot.Count + _damp.Count + _doused.Count + _due.Count;
    /// <summary>Goes up whenever a fire starts, burns on or ends; lets a view know when to look again.</summary>
    public long Version { get; private set; }

    /// <summary>Units burnt so far, over everything.</summary>
    public long UnitsBurnt { get; private set; }
    /// <summary>Units of gas given off: <see cref="Flammability.Gives"/> times the units burnt.</summary>
    public long GasMade { get; private set; }
    /// <summary>The part of <see cref="GasMade"/> for which no cell at the fire had room.</summary>
    public long GasLost { get; private set; }
    /// <summary>Units of ash left.</summary>
    public long AshMade { get; private set; }
    /// <summary>The part of <see cref="AshMade"/> for which there was no room.</summary>
    public long AshLost { get; private set; }

    // ---- what can burn ----

    private Flammability?[] _fuels = Array.Empty<Flammability?>();
    private int _knownTable = -1, _knownEntityDefs = -1;
    private bool _anyFuel, _entityFuel;
    /// <summary>The heat from which cells have been noticed up to now.</summary>
    private int _noticedFrom;

    /// <summary>Reads the material and entity tables again if something was added to them.</summary>
    private void FindFuels()
    {
        int materials = _world.Materials.Count, defs = _world.EntityDefs.Count;
        if (_knownTable == _world.Materials.Version && _knownEntityDefs == defs) return;
        _knownTable = _world.Materials.Version;
        var fuels = new Flammability?[materials];
        int lowest = int.MaxValue;
        for (ushort id = 1; id < materials; id++)
        {
            var def = _world.Materials[id];
            if (def.Kind == MaterialKind.Gas || def.Burn == null) continue;
            fuels[id] = def.Burn;
            lowest = Math.Min(lowest, Units(def.Burn.IgniteC));
        }
        bool any = lowest != int.MaxValue;
        _entityFuel = false;
        foreach (var def in _world.EntityDefs.All)
        {
            if (def.Burn == null || def.FuelUnits <= 0) continue;
            _entityFuel = any = true;
            lowest = Math.Min(lowest, Units(def.Burn.IgniteC));
        }
        _fuels = fuels;
        _knownEntityDefs = defs;
        _thermal.HotUnits = lowest;
        bool first = any && !_anyFuel;
        _anyFuel = any;
        if (first) Needed?.Invoke();
    }

    /// <summary>°C as 1/32 °C, kept clear of overflow and of the value that stands for "never".</summary>
    private static int Units(int celsius) => Math.Clamp(celsius, -10_000_000, 10_000_000) * World.TemperatureScale;

    private const int CellLimit = 1 << 20;
    internal static bool InRange(Int3 c) =>
        c.X is > -CellLimit and < CellLimit && c.Y is > -CellLimit and < CellLimit && c.Z is > -CellLimit and < CellLimit;

    /// <summary>What a target is right now; false if there is nothing there that can burn.</summary>
    private bool Resolve(FireTarget t, out Flammability burn, out ushort mat, out int units, out Entity? entity)
    {
        burn = null!;
        mat = 0;
        units = 0;
        entity = null;
        if (t.Part == FirePart.Entity)
        {
            entity = _world.Entities.Get(t.EntityId);
            if (entity == null || entity.Removing || entity.Def.Burn is not { } own || entity.Def.FuelUnits <= 0) return false;
            if (IsHeld(entity))
            {
                if (!entity.Def.BurnsInHand || CarriedTo(entity) is not { } at || !InRange(at)) return false;
            }
            else if (entity.Placement is not (EntityPlacement.Cells or EntityPlacement.Face) || !InRange(entity.Cell)) return false;
            burn = own;
            units = Math.Min(entity.Def.FuelUnits, MaxBurnt);
            return true;
        }
        if (!InRange(t.Cell) || _cursor.Find(t.Cell) is not { } chunk) return false;
        int i = World.LocalIndex(t.Cell);
        switch (t.Part)
        {
            case FirePart.Block:
                mat = chunk.Solid[i];
                units = chunk.Shape[i] == (byte)CellShape.Full ? 255 : 128;
                break;
            case FirePart.Fill:
                mat = chunk.FillMat[i];
                units = chunk.FillAmt[i];
                break;
            default:
                mat = chunk.Faces(t.Axis)[i];
                units = 63;
                break;
        }
        if (mat >= _fuels.Length) FindFuels(); // a material added since the last look
        if (mat == MaterialTable.Air || units == 0 || _fuels[mat] is not { } fuel) return false;
        burn = fuel;
        return true;
    }

    /// <summary>In somebody's hand, or in the air on its way somewhere: it burns on if it is of a kind that does in the hand.</summary>
    private bool IsHeld(Entity? entity) => entity is { Placement: EntityPlacement.Held } || IsFlying(entity);
    private bool IsFlying(Entity? entity) => entity is { Placement: EntityPlacement.None } && FlyingCell?.Invoke(entity.Id) != null;
    private Int3? CarriedTo(Entity entity) =>
        entity.Placement == EntityPlacement.Held ? BearerCell?.Invoke(entity.HolderId) : FlyingCell?.Invoke(entity.Id);

    /// <summary>Burns in the hand of somebody who is taken out: it is not there, uses no fuel, and goes on when its bearer is back or somebody else has it.</summary>
    private bool IsPaused(FireTarget t) =>
        t.Part == FirePart.Entity && _world.Entities.Get(t.EntityId) is { Placement: EntityPlacement.Held, Removing: false, Def.BurnsInHand: true } e
        && BearerAway?.Invoke(e.HolderId) == true;

    /// <summary>Where it is: for what somebody carries, the cell the bearer stands in.</summary>
    private Int3 PlaceOf(FireTarget t, Entity? entity)
    {
        if (entity == null) return t.Cell;
        if (IsHeld(entity)) return CarriedTo(entity) ?? entity.Cell;
        return entity.Placement == EntityPlacement.Face && entity.Side == FaceSide.Negative
            ? new FaceRef(entity.Cell, entity.Axis).Opposite : entity.Cell;
    }

    // ---- asking ----

    /// <summary>Is this burning? Not what somebody holds who is taken out: that goes on when they are back.</summary>
    public bool IsBurning(FireTarget target) => FireAt(target) != null;
    public bool IsBurning(Entity entity) => FireAt(FireTarget.Of(entity)) != null;

    /// <summary>Does anything burn in this cell: its block, fill, one of its six faces or an entity in it or on them? What somebody carries does not count.</summary>
    public bool IsBurning(Int3 cell)
    {
        if (_flames.Count == 0) return false;
        var found = RentTargets();
        Exposed(cell, found, neighbours: false);
        bool any = false;
        foreach (var t in found) any |= IsBurning(t);
        ReturnTargets(found);
        return any;
    }

    /// <summary>The fire of one thing, or null if it does not burn.</summary>
    public FireInfo? FireAt(FireTarget target)
    {
        if (!_flames.TryGetValue(target, out var f)) return null;
        if (!Resolve(target, out _, out ushort mat, out int units, out var entity) || mat != f.Mat) return null;
        return Info(target, f, units, CellOf(target, f, entity), entity);
    }

    /// <summary>Every fire, in the order of <see cref="FireTarget"/>. A new list on every call.</summary>
    public IReadOnlyList<FireInfo> Fires
    {
        get
        {
            var list = new List<FireInfo>(_flames.Count);
            foreach (var target in _flames.Keys)
                if (FireAt(target) is { } info) list.Add(info);
            return list;
        }
    }

    private FireInfo Info(FireTarget t, Flame f, int units, Int3 cell, Entity? entity) =>
        new(t, cell, f.Mat, f.Age, f.Burnt, Math.Max(0, t.Part == FirePart.Fill ? units : units - f.Burnt), f.Choked) { Side = SideNow(t, f, entity) };

    /// <summary>How much of a block, thin wall or entity has burnt away, in units; for showing it charred. 0 for fill.</summary>
    public int BurntOf(FireTarget target)
    {
        if (target.Part == FirePart.Fill) return 0;
        if (FireAt(target) is { } info) return info.Burnt;
        if (IsPaused(target) && _flames.TryGetValue(target, out var paused)) return paused.Burnt;
        return _scorched.TryGetValue(target, out var s) && Resolve(target, out _, out ushort mat, out _, out _) && mat == s.Mat ? s.Burnt : 0;
    }

    /// <summary>
    /// Everything that has burnt in part and does not burn now, in the order of <see cref="FireTarget"/>, so
    /// that a view finds after a load what is charred. A thing that somebody carries is among them, though <see cref="BurntOf"/>
    /// gives 0 for it until it is put down. Fill is not: its amount says what is left. A new list on every call, unless it is empty.
    /// </summary>
    public IReadOnlyList<Charred> Charred
    {
        get
        {
            if (_scorched.Count == 0) return Array.Empty<Charred>();
            var list = new List<Charred>(_scorched.Count);
            foreach (var (t, s) in _scorched)
            {
                bool there = t.Part == FirePart.Entity
                    ? _world.Entities.Get(t.EntityId) is { Removing: false }
                    : Resolve(t, out _, out ushort mat, out _, out _) && mat == s.Mat;
                if (there) list.Add(new(t, s.Burnt) { Side = s.Side });
            }
            return list;
        }
    }

    /// <summary>
    /// How hot it is in a cell, and how many burning things are in it or border on it. The
    /// engine hurts nobody: a game asks this for the cells of a body, as often as it likes.
    /// </summary>
    public HeatExposure ExposureAt(Int3 cell)
    {
        var source = cell;
        return new HeatExposure(_world.GetTemperature(cell), FlamesAt(cell, ref source));
    }

    private bool IsGuarded(FireTarget t) => Resolve(t, out var burn, out _, out _, out _) && burn.Guarded;

    /// <summary>
    /// The number of things that burn with an open flame in a cell or bordering on it, without what
    /// is carried: a torch does not burn its bearer. If there are any, <paramref name="source"/> is where the first of them is.
    /// </summary>
    internal int FlamesAt(Int3 cell, ref Int3 source)
    {
        if (_flames.Count == 0 || !InRange(cell) || !IsNearFire(cell)) return 0;
        int flames = 0;
        var found = RentTargets();
        Exposed(cell, found, neighbours: true);
        foreach (var t in found)
            if (FireAt(t) is { Choked: false } info && Faces(t, info.Side, cell) && !IsGuarded(t) && flames++ == 0) source = info.Cell;
        ReturnTargets(found);
        return flames;
    }

    /// <summary>What an agent is exposed to: the hotter of the two cells its body is in (one while it crawls), and the flames at either.</summary>
    public HeatExposure ExposureOf(Agent agent)
    {
        var feet = ExposureAt(agent.Cell);
        var head = ExposureAt(Nav.HeadIn(_world, agent.Cell, agent));
        return new HeatExposure(Math.Max(feet.Celsius, head.Celsius), Math.Max(feet.Flames, head.Flames));
    }

    // ---- fireproof areas ----

    /// <summary>Boxes in which nothing burns, in the order they were marked. Saved with the world.</summary>
    public IReadOnlyList<Box3> FireproofAreas => _fireproof;

    /// <summary>Marks a box of cells as fireproof: nothing in it catches fire, and what burns in it goes out on the next step. False if it was marked already.</summary>
    public bool SetFireproof(Box3 area)
    {
        if (!area.IsValid) throw new ArgumentException("The corners of the box are the wrong way round", nameof(area));
        if (_fireproof.Contains(area)) return false;
        _fireproof.Add(area);
        return true;
    }

    /// <summary>Marks every box of a zone as fireproof.</summary>
    public void SetFireproof(Zone zone)
    {
        foreach (var box in zone.Boxes) SetFireproof(box);
    }

    /// <summary>Takes the mark off a box that was given to <see cref="SetFireproof(Box3)"/>. False if there is no such box.</summary>
    public bool ClearFireproof(Box3 area)
    {
        if (!_fireproof.Remove(area)) return false;
        QueueHotCells();
        return true;
    }

    public bool IsFireproof(Int3 cell)
    {
        foreach (var box in _fireproof)
            if (box.Contains(cell)) return true;
        return false;
    }

    /// <summary>A thin wall is fireproof if the cell on either side is.</summary>
    private bool IsFireproof(FireTarget t, Entity? entity)
    {
        if (_fireproof.Count == 0) return false;
        if (IsHeld(entity)) return IsFireproof(PlaceOf(t, entity));
        if (entity != null)
        {
            foreach (var c in _world.Entities.CellsOf(entity))
                if (IsFireproof(c)) return true;
            return false;
        }
        return IsFireproof(t.Cell) || (t.IsFace && IsFireproof(new FaceRef(t.Cell, t.Axis).Opposite));
    }

    // ---- lighting and putting out ----

    /// <summary>
    /// Sets something on fire. False if it cannot burn, burns already, is fireproof, wet, has no
    /// air, or <see cref="MaxBurning"/> things burn. A thin piece is lit on both sides.
    /// </summary>
    public bool Ignite(FireTarget target) => Light(target, null);

    /// <summary>The same from a cell: of a thin piece that has to burn through (<see cref="Flammability.BurnsThrough"/>) only the side towards it.</summary>
    public bool Ignite(FireTarget target, Int3 from) => Light(target, from);

    private bool Light(FireTarget target, Int3? from)
    {
        FindFuels();
        bool lit = TryIgnite(target, from) == Try.Lit;
        TellDue();
        return lit;
    }

    public bool Ignite(Entity entity) => Ignite(FireTarget.Of(entity));

    /// <summary>
    /// Holds a flame into a cell: sets everything flammable on fire that is in it or borders on
    /// it (fill, thin walls and floors, blocks, entities). Returns how many things caught fire.
    /// </summary>
    public int Ignite(Int3 cell)
    {
        FindFuels();
        if (!_anyFuel || !InRange(cell)) return 0;
        var found = RentTargets();
        Exposed(cell, found, neighbours: true);
        int lit = 0, generation = _generation;
        for (int i = 0; i < found.Count && generation == _generation; i++)
        {
            if (TryIgnite(found[i], cell) == Try.Lit) lit++;
            TellDue();
        }
        ReturnTargets(found);
        return lit;
    }

    /// <summary>
    /// Holds a burning thing, such as the torch in somebody's hand, to something. False if that
    /// does not burn, has no flame for lack of air, or the other thing cannot be lit (see
    /// <see cref="Ignite(FireTarget)"/>). Who may reach what is the game's rule.
    /// </summary>
    public bool IgniteWith(Entity flame, FireTarget target) => FireAt(FireTarget.Of(flame)) is { Choked: false } info && Light(target, info.Cell);

    /// <summary>Holds a burning thing into a cell, as <see cref="Ignite(Int3)"/> does. Returns how many things caught fire.</summary>
    public int IgniteWith(Entity flame, Int3 cell) => FireAt(FireTarget.Of(flame)) is { Choked: false } ? Ignite(cell) : 0;

    private enum Try { Lit, Never, NotNow }

    /// <param name="from">The cell the fire comes from; null for all round.</param>
    private Try TryIgnite(FireTarget t, Int3? from)
    {
        if (_flames.ContainsKey(t) || !Resolve(t, out var burn, out ushort mat, out int units, out var entity)) return Try.Never;
        if (IsFireproof(t, entity)) return Try.Never;
        if (_depth >= MaxNesting || _flames.Count >= _maxBurning || _damp.ContainsKey(t) || IsBeingTaken(t) || Quenched(t, burn, entity)) return Try.NotNow;

        var flame = new Flame { Mat = mat };
        if (_scorched.TryGetValue(t, out var before) && before.Mat == mat) flame.Burnt = before.Burnt;
        if (from is { } cell && HasTwoSides(t, burn, entity) && !IsThrough(flame, burn, units)) flame.Side = SideTowards(t, entity, cell);
        if (!HasAir(t, burn, entity, SideNow(t, flame, entity))) return Try.NotNow;
        flame.Cell = CellOf(t, flame, entity);
        _scorched.Remove(t);
        _flames[t] = flame;
        CountNear(t, flame);
        FlamesChanged();
        TellLamp(t);
        Announce(Tell.Ignited, Info(t, flame, units, flame.Cell, entity));
        return Try.Lit;
    }

    /// <summary>Counts on, up to a limit that is never reached in earnest, so that no yield can make a counter overflow.</summary>
    private static long Sum(long counter, long more) => more > long.MaxValue - counter ? long.MaxValue : counter + more;

    /// <summary>Puts one fire out, as water would: it is cooled and does not catch fire again for <see cref="DampSteps"/> steps. False if it does not burn.</summary>
    public bool Extinguish(FireTarget target)
    {
        if (!CanPutOut(target)) return false;
        int generation = _generation;
        _world.BeginChange();
        try { End(target, FireEnd.Command); }
        finally { _world.EndChange(); }
        if (generation == _generation) TellDue();
        return true;
    }

    public bool Extinguish(Entity entity) => Extinguish(FireTarget.Of(entity));

    /// <summary>Puts out everything that burns in a cell or borders on it. Returns how many fires that were.</summary>
    public int Extinguish(Int3 cell)
    {
        if (_flames.Count == 0) return 0;
        var found = RentTargets();
        Exposed(cell, found, neighbours: true);
        int count = PutOut(found);
        ReturnTargets(found);
        return count;
    }

    /// <summary>Puts everything out. Handlers hear of it when all of it is out.</summary>
    public int ExtinguishAll() => _flames.Count == 0 ? 0 : PutOut(_flames.Keys.ToList());

    /// <summary>It burns, or waits for its bearer to be back (<see cref="IsPaused"/>).</summary>
    private bool CanPutOut(FireTarget target) => IsBurning(target) || _flames.ContainsKey(target) && IsPaused(target);

    /// <summary>All of them in one change of the world, so that a game saved in an event of the first has none of them burning.</summary>
    private int PutOut(List<FireTarget> targets)
    {
        int count = 0, generation = _generation;
        _world.BeginChange();
        try
        {
            foreach (var target in targets)
            {
                if (!CanPutOut(target)) continue;
                End(target, FireEnd.Command);
                count++;
            }
        }
        finally { _world.EndChange(); }
        if (count > 0 && generation == _generation) TellDue();
        return count;
    }

    /// <summary>A fire goes out. What is left of the thing remembers how much of it has burnt. Only within a change of the world.</summary>
    private void End(FireTarget t, FireEnd why)
    {
        if (!_flames.Remove(t, out var f)) return;
        ForgetNear(f);
        _doused.Remove(t);
        bool there = Resolve(t, out _, out ushort mat, out int units, out var entity) && mat == f.Mat;
        var info = Info(t, f, there ? units : 0, there ? CellOf(t, f, entity) : f.Cell, entity);
        // A thing that somebody has picked up is not there to burn, but it is as charred as before.
        bool kept = there || t.Part == FirePart.Entity && _world.Entities.Get(t.EntityId) is { Removing: false };
        if (kept && t.Part != FirePart.Fill && f.Burnt > 0) _scorched[t] = (f.Mat, f.Burnt, info.Side);
        bool held = there && IsHeld(entity);
        // In the hand nothing around it is hot: put out by command, it may be lit again at once.
        if (held && why == FireEnd.Doused) _damp[t] = DampSteps;
        if (there && !held && why is FireEnd.Doused or FireEnd.Command)
        {
            _damp[t] = DampSteps;
            var air = Rent();
            AirCells(t, entity, air);
            foreach (var c in air)
                if (_world.GetTemperatureUnits(c) > Units(DousedC)) _world.SetTemperatureUnits(c, Units(DousedC));
            Return(air);
        }
        // Fill that burnt in part leaves the ash of that part.
        if (t.Part == FirePart.Fill && f.Mat < _fuels.Length && _fuels[f.Mat] is { } fuel) LeaveAsh(info.Cell, fuel, f.Burnt);
        Announce(Tell.Extinguished, info, why);
        FlamesChanged();
        TellLamp(t);
    }

    private void TellLamp(FireTarget t)
    {
        if (t.Part == FirePart.Entity && _world.Entities.Get(t.EntityId) is { Def.ShinesAsItBurns: true } lamp) LampChanged?.Invoke(lamp);
    }

    // ---- the step ----

    internal void Step()
    {
        FindFuels();
        if (_noticedFrom != _thermal.HotUnits)
        {
            // Something was added to the tables: cells that were not hot enough for anything may be now.
            if (_thermal.HotUnits < _noticedFrom) QueueHotCells();
            _noticedFrom = _thermal.HotUnits;
        }
        if (AwakeCount == 0) return;
        int generation = _generation;
        TellDue(); // what a handler that threw, or a save in the middle, has left
        if (generation != _generation) return;
        _stepping = true;
        _world.BeginChange();
        try { StepAll(); }
        finally
        {
            _stepping = false;
            if (_lightsStale) SyncLights();
            _world.EndChange();
        }
        // If a handler of a cell event has loaded a file, what is due is the file's, and for the next step.
        if (generation == _generation) TellDue();
    }

    private void StepAll()
    {
        _steps = (_steps + 1) & int.MaxValue;

        if (_damp.Count > 0)
            foreach (var t in _damp.Keys.ToArray())
                if (--_damp[t] <= 0) _damp.Remove(t);

        if (_doused.Count > 0)
            foreach (var t in _doused.ToArray())
            {
                _doused.Remove(t);
                End(t, FireEnd.Doused);
            }

        if (_flames.Count > 0)
        {
            Version++;
            foreach (var t in _flames.Keys.ToArray()) StepFlame(t);
        }

        if (_steps % LookInterval == 0 && _hot.Count > 0) LightHotThings();
        if (_flames.Count + _hot.Count + _damp.Count + _doused.Count == 0) _steps = 0;
    }

    private void StepFlame(FireTarget t)
    {
        if (!_flames.TryGetValue(t, out var f) || IsPaused(t)) return;
        if (!Resolve(t, out var burn, out ushort mat, out int units, out var entity) || mat != f.Mat)
        {
            End(t, FireEnd.Removed);
            return;
        }
        if (IsFireproof(t, entity))
        {
            End(t, FireEnd.Fireproof);
            return;
        }

        bool held = IsHeld(entity);
        if (held && Quenched(t, burn, entity)) // its bearer has waded into it
        {
            End(t, FireEnd.Doused);
            return;
        }
        f.Cell = CellOf(t, f, entity);
        var air = Rent();
        try
        {
            var side = SideNow(t, f, entity);
            AirCells(t, entity, air, side);
            int hottest = int.MinValue;
            int breathing = 0;
            for (int i = 0; i < air.Count; i++)
            {
                hottest = Math.Max(hottest, _world.GetTemperatureUnits(air[i]));
                if (Displaced(air[i]) < burn.ChokeAt * World.GasScale) air[breathing++] = air[i];
            }
            air.RemoveRange(breathing, air.Count - breathing);

            f.Choked = breathing == 0;
            bool cold = !held && hottest < Units(burn.OutC); // (in the hand it does not heat the air either)
            if (!f.Choked && !cold) f.Starved = 0;
            else if (f.Starved + 1 >= StarveSteps)
            {
                End(t, f.Choked ? FireEnd.NoAir : FireEnd.Cold);
                return;
            }
            else f.Starved++;
            if (f.Choked) return;

            if (f.Age < MaxAge) f.Age++;
            int left = t.Part == FirePart.Fill ? units : units - f.Burnt;
            f.Sub += burn.BurnRate;
            int used = Math.Clamp(f.Sub >> 4, 0, Math.Max(left, 0));
            f.Sub &= 15;
            f.Burnt = Math.Min(f.Burnt + used, MaxBurnt);
            UnitsBurnt = Sum(UnitsBurnt, used);
            if (used > 0 && t.Part == FirePart.Fill) _world.SetFill(t.Cell, f.Mat, (byte)(units - used));
            if (!held) Heat(burn, air);
            if (f.Side != FaceSide.Both) BurnThrough(t, f, burn, units, entity, side);
            GiveOff(burn, used, air);
            if (used < left)
            {
                if (f.Age % LookInterval == 0 && !held && !burn.Guarded) LightNeighbours(t, f, entity, air);
                return;
            }

            // Burnt up.
            _flames.Remove(t);
            ForgetNear(f);
            _doused.Remove(t);
            _scorched.Remove(t);
            bool clear = TakeAway(t, burn);
            LeaveAsh(f.Cell, burn, f.Burnt);
            Announce(Tell.BurntOut, Info(t, f, 0, f.Cell, entity) with { Fuel = 0 }, clear: clear);
            FlamesChanged();
            TellLamp(t);
        }
        finally { Return(air); }
    }

    private void Heat(Flammability burn, List<Int3> air)
    {
        int flame = Units(burn.FlameC), step = burn.HeatStepC * World.TemperatureScale;
        foreach (var c in air)
        {
            int now = _world.GetTemperatureUnits(c);
            if (now < flame) _world.SetTemperatureUnits(c, Math.Min(flame, now + step));
        }
    }

    // ---- spreading ----

    /// <summary>Height of a thing for comparing it with another, in half cells.</summary>
    private static int Level(FireTarget t, Entity? entity) => t.Part switch
    {
        FirePart.Entity => 2 * entity!.Cell.Y + 1,
        FirePart.FaceY or FirePart.Fill => 2 * t.Cell.Y,
        _ => 2 * t.Cell.Y + 1,
    };

    /// <summary>
    /// The flame fills the air at the burning surface and reaches one cell further, upwards and
    /// sideways. Whatever borders on that catches fire once the flame has burnt long enough for
    /// it. The time varies by up to a quarter from thing to thing, always the same for each, so
    /// that a front does not advance as a ruler-drawn diamond.
    /// </summary>
    private void LightNeighbours(FireTarget t, Flame f, Entity? entity, List<Int3> air)
    {
        var reach = Rent();
        var found = RentTargets();
        var from = Rent(); // the cell each of them was found from
        foreach (var c in air)
        {
            if (!reach.Contains(c)) reach.Add(c);
            for (int k = 0; k < 5; k++)
            {
                var n = Neighbour(c, k);
                if (!reach.Contains(n) && Passage(c, n)) reach.Add(n);
            }
        }
        foreach (var c in reach)
        {
            Exposed(c, found, neighbours: true);
            while (from.Count < found.Count) from.Add(c);
        }
        int level = Level(t, entity);
        for (int i = 0; i < found.Count; i++)
        {
            var other = found[i];
            bool behind = _flames.TryGetValue(other, out var burning); // on its other side it may not burn yet
            if (behind && burning!.Side == FaceSide.Both || !Resolve(other, out var burn, out _, out _, out var otherEntity)) continue;
            if (behind && SideTowards(other, otherEntity, from[i]) == burning!.Side) continue;
            int otherLevel = Level(other, otherEntity);
            int factor = otherLevel > level ? 1 : otherLevel == level ? 4 : 12;
            if (f.Age < (long)burn.CatchSteps * factor * (96 + Jitter(other)) / 128) continue;
            if (behind) ComeThrough(other, burning!, otherEntity);
            else TryIgnite(other, from[i]);
        }
        Return(from);
        ReturnTargets(found);
        Return(reach);
    }

    private static int Jitter(FireTarget t)
    {
        uint h = (uint)(t.Cell.X * 73856093) ^ (uint)(t.Cell.Y * 19349663) ^ (uint)(t.Cell.Z * 83492791) ^ (uint)(t.EntityId * 39916801 + (int)t.Part);
        h ^= h >> 15;
        h *= 0x2C1B3C6D;
        return (int)((h ^ (h >> 12)) & 63);
    }

    /// <summary>Hot air lights what borders on it. What is hot enough but cannot burn just now is looked at again.</summary>
    private void LightHotThings()
    {
        var cells = _hot.ToArray();
        Array.Sort(cells);
        var found = RentTargets();
        foreach (long key in cells)
        {
            var c = CellKey.Unpack(key);
            int temp = _world.GetTemperatureUnits(c);
            if (temp < _thermal.HotUnits)
            {
                _hot.Remove(key);
                continue;
            }
            bool again = false;
            found.Clear();
            Exposed(c, found, neighbours: true);
            for (int i = 0; i < found.Count; i++)
            {
                if (_flames.ContainsKey(found[i])) continue;
                if (!Resolve(found[i], out var burn, out _, out _, out _) || temp < Units(burn.IgniteC)) continue;
                again |= TryIgnite(found[i], c) == Try.NotNow;
            }
            if (!again) _hot.Remove(key);
        }
        ReturnTargets(found);
    }

    private void QueueHotCells() => FindHotCells(_hot);

    private void FindHotCells(HashSet<long> into)
    {
        if (!_anyFuel || !_world.AnyTemperature) return;
        float hot = _thermal.HotUnits / (float)World.TemperatureScale;
        foreach (var (cell, celsius) in _world.TemperatureCells())
            if (celsius >= hot && InRange(cell)) into.Add(CellKey.Pack(cell));
    }

    // ---- what the world tells ----

    private void OnTemperatureChanged(Int3 p)
    {
        if (_anyFuel && _world.GetTemperatureUnits(p) >= _thermal.HotUnits && InRange(p)) _hot.Add(CellKey.Pack(p));
    }

    private void OnChanged(Int3 p)
    {
        if (_knownTable != _world.Materials.Version) FindFuels(); // may be the first thing of a new material
        if (!_anyFuel && _flames.Count == 0) return;
        if (_scorched.Count > 0) ForgetScorched(p);
        // Something may have been put where it is hot. The cell itself and its neighbours: a block shows its surface to those.
        if (_anyFuel && _world.AnyTemperature) NoteHotAround(p);
        DouseAround(p);
    }

    /// <summary>As <see cref="OnTemperatureChanged"/> for a cell and its six neighbours, but quick where the whole chunk is as warm as the surroundings.</summary>
    private void NoteHotAround(Int3 p)
    {
        bool plain = _cursor.Find(p)?.Temp == null && _world.AmbientTemperatureUnits < _thermal.HotUnits;
        if (plain && Inside(p.X) && Inside(p.Y) && Inside(p.Z)) return;
        var cc = World.ChunkOf(p);
        if (!plain) OnTemperatureChanged(p);
        for (int k = 0; k < 6; k++)
        {
            var n = Neighbour(p, k);
            if (!plain || World.ChunkOf(n) != cc) OnTemperatureChanged(n);
        }

        // Neither the first nor the last of its chunk, so that both neighbours are in it too.
        static bool Inside(int x) => ((x + 1) & (Chunk.Size - 1)) > 1;
    }

    /// <summary>
    /// Something in or around a cell has changed: water, snow or sand may have come to a fire,
    /// or what kept them from it may have gone. Or a door that burns on one side was opened or shut
    /// (or its doorway walled up), and now shines on both sides or on one.
    /// </summary>
    private void DouseAround(Int3 p)
    {
        if (_flames.Count == 0 || !IsNearFire(p) || !InRange(p)) return;
        var found = RentTargets();
        Exposed(p, found, neighbours: true);
        // The faces of a cell also part its neighbours from what is in it.
        found.Add(FireTarget.Block(p));
        for (int k = 0; k < 6; k++) found.Add(FireTarget.Block(Neighbour(p, k)));
        found.Add(FireTarget.Fill(p + Int3.Down));
        bool shines = false;
        foreach (var t in found)
        {
            if (!_flames.TryGetValue(t, out var f) || !Resolve(t, out var burn, out _, out _, out var entity)) continue;
            if (Quenched(t, burn, entity)) _doused.Add(t);
            // (Only if its light is somewhere else now: whoever lays sand beside a door does not have all lights gathered anew for each cell.)
            if (entity == null || f.Side == FaceSide.Both || CellOf(t, f, entity) is var at && at == f.Cell) continue;
            f.Cell = at;
            shines = true;
        }
        ReturnTargets(found);
        if (shines) FlamesChanged();
    }

    // Most cells that change are nowhere near a fire. So the fires are counted by chunk, each in
    // all chunks that hold a cell of it or a neighbour of one: DouseAround finds no fire further away.

    private readonly Dictionary<Int3, int> _near = new();
    /// <summary>After a load <see cref="_near"/> is made anew when it is first asked for.</summary>
    private bool _nearStale;
    /// <summary>The chunk last asked for and the answer: what changes in a row is mostly in one chunk.</summary>
    private (Int3 Chunk, bool Near)? _asked;

    private bool IsNearFire(Int3 p)
    {
        if (_nearStale)
        {
            _nearStale = false;
            _asked = null;
            _near.Clear();
            foreach (var (t, f) in _flames)
            {
                f.Counted = false;
                CountNear(t, f);
            }
        }
        var cc = World.ChunkOf(p);
        if (_asked is { } last && last.Chunk == cc) return last.Near;
        bool near = _near.ContainsKey(cc);
        _asked = (cc, near);
        return near;
    }

    /// <summary>Counts a fire where it is now, and no longer where it was.</summary>
    private void CountNear(FireTarget t, Flame f)
    {
        if (_nearStale) return;
        Int3 min = t.Cell, max = t.Cell;
        if (t.Part == FirePart.Entity)
        {
            // Taken out of the world it has no cells. It stays counted where it was until it is put somewhere or goes out.
            if (_world.Entities.Get(t.EntityId) is not { } entity) return;
            if (IsHeld(entity)) // it is looked at in every step, wherever it goes
            {
                ForgetNear(f);
                return;
            }
            if (_world.Entities.CellsOf(entity) is not { Count: > 0 } cells) return;
            min = max = cells[0];
            foreach (var c in cells)
            {
                min = new Int3(Math.Min(min.X, c.X), Math.Min(min.Y, c.Y), Math.Min(min.Z, c.Z));
                max = new Int3(Math.Max(max.X, c.X), Math.Max(max.Y, c.Y), Math.Max(max.Z, c.Z));
            }
        }
        else if (t.Part is not (FirePart.Block or FirePart.Fill)) min = new FaceRef(t.Cell, t.Axis).Opposite;
        ForgetNear(f);
        f.From = World.ChunkOf(new Int3(min.X - 1, min.Y - 1, min.Z - 1));
        f.To = World.ChunkOf(new Int3(max.X + 1, max.Y + 1, max.Z + 1));
        f.Counted = true;
        AddNear(f, 1);
    }

    private void ForgetNear(Flame f)
    {
        if (f.Counted && !_nearStale) AddNear(f, -1);
        f.Counted = false;
    }

    private void AddNear(Flame f, int by)
    {
        _asked = null;
        for (int y = f.From.Y; y <= f.To.Y; y++)
        for (int z = f.From.Z; z <= f.To.Z; z++)
        for (int x = f.From.X; x <= f.To.X; x++)
        {
            var key = new Int3(x, y, z);
            int count = _near.GetValueOrDefault(key) + by;
            if (count > 0) _near[key] = count;
            else _near.Remove(key);
        }
    }

    /// <summary>What was charred and has been replaced starts afresh.</summary>
    private void ForgetScorched(Int3 p)
    {
        Check(FireTarget.Block(p));
        Check(FireTarget.Face(p, Axis.X));
        Check(FireTarget.Face(p, Axis.Y));
        Check(FireTarget.Face(p, Axis.Z));

        void Check(FireTarget t)
        {
            if (_scorched.TryGetValue(t, out var s) && (!Resolve(t, out _, out ushort mat, out _, out _) || mat != s.Mat)) _scorched.Remove(t);
        }
    }

    private void OnEntityMoved(Entity e)
    {
        if (e.Def.Burn == null) return;
        FindFuels();
        var t = FireTarget.Of(e);
        if (_flames.TryGetValue(t, out var f))
        {
            CountNear(t, f);
            if (Resolve(t, out _, out _, out _, out _)) f.Cell = CellOf(t, f, e);
            // It may have been put into water, or into sand.
            if (Resolve(t, out var burn, out _, out _, out var entity) && Quenched(t, burn, entity)) _doused.Add(t);
            FlamesChanged();
        }
        if (_world.AnyTemperature)
            foreach (var c in _world.Entities.CellsOf(e)) OnTemperatureChanged(c);
    }
}
