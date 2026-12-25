namespace Sim;

/// <summary>
/// Something on its way through the air. The thing itself is nowhere meanwhile
/// (<see cref="EntityPlacement.None"/>); where it is drawn is said here, also after a load.
/// </summary>
public sealed class Flight
{
    internal FlightSim.Body Body;
    internal readonly int ById;
    private readonly Simulation _sim;

    internal Flight(Simulation sim, Entity thing, int by) => (_sim, Thing, ById) = (sim, thing, by);

    public Entity Thing { get; }
    /// <summary>Who threw it: it does not hit them. Null for nobody, or if they have left.</summary>
    public Agent? By => _sim.AgentById(ById);
    /// <summary>What set it off otherwise, such as the name of a trap.</summary>
    public string? Cause { get; internal init; }

    /// <summary>Its middle.</summary>
    public Vec3d Position => FlightSim.Metres(Body.X, Body.Y, Body.Z);
    /// <summary>Metres per second.</summary>
    public Vec3d Velocity => new(Body.Vx / 60_000.0, Body.Vy / 60_000.0, Body.Vz / 60_000.0);
    public Int3 Cell => Body.Cell;
    /// <summary>For how many ticks it has been flying: for a view that lets it tumble.</summary>
    public int Ticks => Body.Ticks;
    /// <summary>It has hit something already and is falling down from it; it hurts nobody any more.</summary>
    public bool Spent => Body.Spent;
}

/// <summary>
/// Things that fly: thrown stones, darts and arrows, a vase that somebody or nobody hurls. Any
/// <see cref="Entity"/> that is not fixed can. It takes its way through the cells with its height, and is stopped by blocks,
/// thin walls and floors, shut doors and windows, things that block the way, and people. What
/// then becomes of it is data on its type: <see cref="EntityDef.Flies"/> and <see cref="EntityDef.BreaksFrom"/>.
///
/// Everything is reckoned in whole numbers, so the same throw flies the same way on every
/// machine, and <see cref="Preview"/>, which takes the same steps, is exact.
///
/// It runs as the system "flights" in <see cref="StepPhase.AfterAgents"/>, at order 30. In
/// turn-based mode a flight is an action: time runs until everything has come down. What
/// happens is told when all of the step is done (<see cref="Happened"/>), one item at a time;
/// handlers may do anything, and what they cause is told in the next step. Saved with the
/// world, in the middle of a flight too; without a flight a save holds nothing of it.
/// </summary>
public sealed partial class FlightSim
{
    public const string SystemName = "flights";
    public const int SystemOrder = 30;
    /// <summary>9.81 m/s², in mm/s².</summary>
    public const int StandardGravity = 9810;
    /// <summary>No faster than this, in mm/s: 200 m/s.</summary>
    public const int MaxSpeed = 200_000;
    /// <summary>After so many ticks (20 s) what flies without falling begins to fall.</summary>
    public const int MaxStraightTicks = 1200;

    /// <summary>Positions are whole numbers of this unit: 1 mm/s is 60 of them a tick, and 1 mm/s² one a tick per tick.</summary>
    internal const long UnitsPerCell = 3_600_000;
    internal const int UnitsPerMm = 3600;

    private readonly Simulation _sim;
    private readonly World _world;
    private readonly SortedDictionary<int, Flight> _flights = new(); // through InAir from outside
    private readonly List<int> _ids = new(); // of those, for going through them
    private readonly Queue<Due> _due = new();
    /// <summary>While things are told: how many of <see cref="_due"/> still belong to this time.</summary>
    private int _batch;
    private bool _telling;

    internal FlightSim(Simulation sim)
    {
        _sim = sim;
        _world = sim.World;
        _world.Reloaded += Reset;
        _world.Entities.Now += (what, e, _) =>
        {
            // Somebody has caught it, or put it somewhere, or it is gone: then it does not fly any more.
            if (InAir.Count == 0 || !_flights.ContainsKey(e.Id)) return;
            if (what == World.Event.Removed || what == World.Event.Moved && e.Placement != EntityPlacement.None) _flights.Remove(e.Id);
        };
    }

    /// <summary>Takes charge of the state block, and of one that is waiting for it. Once it is in the simulation, which that needs.</summary>
    internal void Attach() => _world.AttachOptionalState(StateKey, StateVersion, SaveState, (r, _) => PrepareState(r));

    /// <summary>Something has begun to fly, has hit something, or has come to rest.</summary>
    public event Action<FlightNews>? Happened;

    /// <summary>For the engine: a thing on its way has come into a cell. Only takes note.</summary>
    internal Action<Flight, Int3>? Entered;

    /// <summary>All that flies now, in order of the things' ids; also right after a load.</summary>
    public IReadOnlyCollection<Flight> All => InAir.Values;
    public int Count => InAir.Count;
    /// <summary>The flight of a thing; null if it does not fly.</summary>
    public Flight? Of(Entity thing) => InAir.GetValueOrDefault(thing.Id);
    internal Int3? CellOf(int id) => InAir.TryGetValue(id, out var flight) ? flight.Body.Cell : null;

    internal bool Active => InAir.Count > 0;

    /// <summary>
    /// How hard something hits: ten times its weight (contents included) in kg times its speed in
    /// m/s, at least 1. A dart comes to about 15, a thrown stone to 50, a chair to 400, a
    /// boulder a metre across to tens of thousands. The same measure for all that flies and rolls.
    /// </summary>
    public static int StrengthOf(double weight, double metresPerSecond)
    {
        double grams = Math.Round(Math.Clamp(weight, 0, 1e6) * 1000), speed = Math.Round(Math.Clamp(metresPerSecond, 0, 1000) * 1000);
        return (int)Math.Clamp(((long)grams * (long)speed + 99_999) / 100_000, 1, int.MaxValue);
    }

    private int StrengthOf(Entity thing, in Body b) => StrengthOf(_world.Entities.WeightOf(thing), b.Speed / 60_000.0);

    private static FlightRules RulesOf(EntityDef def) => def.Flies ?? FlightRules.Default;

    // ---- launching ----

    /// <summary>
    /// Lets a thing fly, from wherever it was: the ground, somebody's hands, a chest, nowhere.
    /// It is all there is to a throw, a shot from a trap, a poltergeist; for people see <see cref="Throw"/>.
    /// </summary>
    /// <param name="from">Where its middle starts. The cell must be open.</param>
    /// <param name="velocity">In mm/s along each axis; see <see cref="Aim"/>. Brought down to <see cref="MaxSpeed"/> if it is more.</param>
    /// <param name="by">Whose doing it is; it does not hit them.</param>
    /// <param name="cause">Whatever else to tell with it: the name of the trap.</param>
    /// <returns>Its flight, or null if it cannot start there: the cell is solid, or the thing is gone or is a fixed one.</returns>
    public Flight? Launch(Entity thing, Vec3d from, Int3 velocity, Agent? by = null, string? cause = null)
    {
        ArgumentNullException.ThrowIfNull(thing);
        if (!CanFly(thing) || Start(from, velocity) is not { } body) return null;
        var flight = new Flight(_sim, thing, by?.Id ?? -1) { Body = body, Cause = string.IsNullOrEmpty(cause) ? null : cause };
        _world.BeginChange();
        try
        {
            if (thing.Placement != EntityPlacement.None)
            {
                if (thing.Placement is EntityPlacement.Cells or EntityPlacement.Face) flight.Body.From = thing.Rotation;
                _flights[thing.Id] = flight; // first, so that a torch knows that it flies and is not gone
                _world.Entities.Unplace(thing);
            }
            _flights[thing.Id] = flight;
            _sim.RefreshFlying(thing);
            Note(new Due { Kind = FlightNewsKind.Launched }, flight, strength: 0);
        }
        finally { _world.EndChange(); }
        return flight;
    }

    /// <summary>Makes a new thing of a type and lets it fly; null, and nothing is made, if it cannot start there.</summary>
    public Flight? Launch(string type, Vec3d from, Int3 velocity, Agent? by = null, string? cause = null)
    {
        var def = _world.EntityDefs[type];
        if (def.FaceMounted && !def.Carriable || Start(from, velocity) == null) return null;
        _world.BeginChange();
        try { return Launch(_world.Entities.Create(def), from, velocity, by, cause); }
        finally { _world.EndChange(); }
    }

    /// <summary>Takes something out of the air: it is nowhere then, for the game to put somewhere. False if it did not fly.</summary>
    public bool Catch(Entity thing)
    {
        if (!InAir.Remove(thing.Id)) return false;
        _sim.RefreshFlying(thing);
        return true;
    }

    /// <summary>Things on faces that cannot be carried, such as doors, are part of the building.</summary>
    private static bool CanFly(Entity thing) => thing is { Alive: true, Removing: false } && (!thing.Def.FaceMounted || thing.Def.Carriable);

    private Body? Start(Vec3d from, Int3 velocity)
    {
        if (!(Math.Abs(from.X) < 2e9 && Math.Abs(from.Y) < 2e9 && Math.Abs(from.Z) < 2e9)) return null;
        var cell = from.Cell;
        if (cell.Y < MaterialSim.KillY || _world.IsFullSolid(cell)) return null;
        var b = new Body
        {
            X = Units(from.X), Y = Units(from.Y), Z = Units(from.Z), Cell = cell,
            Vx = velocity.X, Vy = velocity.Y, Vz = velocity.Z, From = -1,
        };
        double speed = Math.Sqrt((double)b.Vx * b.Vx + (double)b.Vy * b.Vy + (double)b.Vz * b.Vz);
        if (speed > MaxSpeed)
        {
            b.Vx = (long)(b.Vx * (MaxSpeed / speed));
            b.Vy = (long)(b.Vy * (MaxSpeed / speed));
            b.Vz = (long)(b.Vz * (MaxSpeed / speed));
        }
        b.Vx *= 60;
        b.Vy *= 60;
        b.Vz *= 60;
        b.KeepInCell();
        return b;
    }

    internal static long Units(double metres) => (long)Math.Round(metres * UnitsPerCell);
    internal static Vec3d Metres(long x, long y, long z) => new(x / (double)UnitsPerCell, y / (double)UnitsPerCell, z / (double)UnitsPerCell);

    // ---- the step ----

    internal void Step(StepInfo info)
    {
        int loads = _world.LoadCount;
        if (InAir.Count > 0 && info.Elapsed > 0) Move(info.Elapsed);
        if (_world.LoadCount != loads) return; // a handler has loaded a file: what that has to tell comes in its own next step
        // Only now, also of what was launched before: what a handler saves is then a step that is done.
        Tell();
    }

    private void Move(int ticks)
    {
        _world.BeginChange();
        try
        {
            _ids.Clear();
            _ids.AddRange(_flights.Keys);
            // One after the other for all of the time: they do not meet each other in the air.
            foreach (int id in _ids)
                for (int t = 0; t < ticks && _flights.TryGetValue(id, out var flight) && !(flight.Body.Waits && t > 0); t++)
                    Fly(flight);
        }
        finally
        {
            _world.EndChange();
        }
    }

    private void Reset()
    {
        _flights.Clear();
        _waiting = null;
        _due.Clear();
        _batch = 0;
    }

    // ---- telling ----

    private enum DueKind : byte { News, Noise, Blow }

    /// <summary>Something to be told, or done, when the step is complete: a piece of news, a noise or a blow against a wall.</summary>
    private struct Due
    {
        public DueKind What;
        public FlightNewsKind Kind;
        /// <summary>For a blow: what takes it. Its damage is <see cref="Strength"/>.</summary>
        public Piece Piece;
        public string Type;
        public int Thing, By, Agent, Struck, Strength;
        public string? Cause, StruckType, Into;
        public long X, Y, Z;
        public Int3 Cell;
        public double Noise;
    }

    /// <summary>News, and the noise of it as an item of its own: a handler may save between the two.</summary>
    private void Note(Due due, Flight flight, int strength)
    {
        ref var b = ref flight.Body;
        due.Type = flight.Thing.Def.Name;
        due.Thing = flight.Thing.Id;
        due.By = flight.ById;
        due.Cause = flight.Cause;
        due.Strength = strength;
        if (due.Agent == 0 && due.Kind != FlightNewsKind.HitAgent) due.Agent = -1;
        (due.X, due.Y, due.Z) = (b.X, b.Y, b.Z);
        if (due.Kind is not (FlightNewsKind.Landed or FlightNewsKind.Broke or FlightNewsKind.Lost)) due.Cell = b.Cell;
        double noise = due.Noise;
        due.Noise = 0;
        _due.Enqueue(due);
        if (noise > 0) _due.Enqueue(new Due { What = DueKind.Noise, Type = "", By = flight.ById, X = b.X, Y = b.Y, Z = b.Z, Noise = noise });
    }

    /// <summary>What waits, one item at a time, each to every listener. What handlers cause waits for the next step, so no chain of them runs within one.</summary>
    private void Tell()
    {
        if (_telling || _due.Count == 0) return;
        _batch = _due.Count;
        TellRest();
    }

    /// <summary>Was a save made in the middle of telling? Then the rest comes before anything else.</summary>
    internal bool HasRest => _batch > 0 && !_telling;

    internal void TellRest()
    {
        int loads = _world.LoadCount;
        List<Exception>? errors = null;
        _telling = true;
        try
        {
            while (_batch > 0)
            {
                _batch--;
                var due = _due.Dequeue();
                if (due.What == DueKind.News)
                {
                    if (Happened == null) continue;
                    var news = new FlightNews(due.Kind, due.Type, _world.Entities.Get(due.Thing), _sim.AgentById(due.By), due.Cause, Metres(due.X, due.Y, due.Z), due.Cell, due.Strength)
                    {
                        Agent = _sim.AgentById(due.Agent), Struck = _world.Entities.Get(due.Struck), StruckType = due.StruckType, Into = due.Into,
                    };
                    foreach (var handler in Delegate.EnumerateInvocationList(Happened))
                    {
                        try { using (_world.As(null)) handler(news); }
                        catch (Exception e) { World.Note(e, ref errors); }
                        if (_world.LoadCount != loads) return;
                    }
                    continue;
                }
                try
                {
                    if (due.What == DueKind.Blow) _sim.Structure.Damage(due.Piece, due.Strength, DamageKind.Blunt);
                    else _sim.EmitNoise(Metres(due.X, due.Y, due.Z), due.Noise, _sim.AgentById(due.By));
                }
                catch (Exception e) { World.Note(e, ref errors); }
                if (_world.LoadCount != loads) return;
            }
        }
        finally
        {
            _telling = false;
            World.Throw(errors);
        }
    }
}
