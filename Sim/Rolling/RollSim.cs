namespace Sim;

/// <summary>Something on its way over the ground, for a view; also after a load.</summary>
public sealed class Roll
{
    internal RollSim.Body Body;
    internal readonly int ById;
    private readonly Simulation _sim;

    internal Roll(Simulation sim, Entity thing, int by) => (_sim, Thing, ById) = (sim, thing, by);

    public Entity Thing { get; }
    /// <summary>Who set it going, or null.</summary>
    public Agent? By => _sim.AgentById(ById);
    /// <summary>What else did, such as the name of a trap.</summary>
    public string? Cause { get; internal init; }

    /// <summary>The middle of its underside. (Its entity is in whole cells, and changes them halfway.)</summary>
    public Vec3d Position
    {
        get
        {
            var (x, y, z) = Body.Corner;
            var size = Thing.Size;
            var corner = FlightSim.Metres(x, y, z);
            return new Vec3d(corner.X + size.X / 2.0, corner.Y, corner.Z + size.Z / 2.0);
        }
    }

    /// <summary>One step along X or Z: where it rolls to. Zero while it only falls.</summary>
    public Int3 Direction => Body.Dir;
    /// <summary>Metres per second over the ground.</summary>
    public double Speed => Body.V / 60_000.0;
    /// <summary>Metres per second downwards.</summary>
    public double FallSpeed => Body.Vy / 60_000.0;
    public bool Falling => Body.Falling;
    /// <summary>
    /// How far it has rolled along X and along Z since it was set going, in metres (back counts back). Divided by half its
    /// height that is the angle it has turned by, in radians: about the Z axis for X, about X for Z.
    /// </summary>
    public (double X, double Z) Rolled => (Body.RolledX / (double)FlightSim.UnitsPerCell, Body.RolledZ / (double)FlightSim.UnitsPerCell);
    public int Ticks => Body.Ticks;
}

/// <summary>
/// Things that roll: boulders of one to three cells, barrels, logs. A placed entity whose type has
/// <see cref="EntityDef.Rolls"/> can be set going with <see cref="Push"/>; it starts by itself when what is under it goes, and
/// when what kept it on a slope goes. While its state "held" is true it is wedged and does not start by itself
/// (<see cref="Release"/> takes the wedge away).
///
/// It goes from cell to cell along X or Z, with an exact place in between, down stairs of half blocks gathering speed, up one if
/// it is fast enough, and falls down what is deeper. On level ground friction slows it, in snow, sand and water more
/// does. Where it is stopped it first deals its blow: to the building, to things, which break, are pushed on, or stop it. If the way
/// is still barred, a ball takes the one side that is open, which is how it follows a corridor, or else it comes back. At rest it is always in whole cells.
///
/// It runs as the system "rolling" in <see cref="StepPhase.AfterAgents"/> at order 40, after what flies. In
/// turn-based mode it moves only while somebody acts, and does not make time run by itself: one can think in front of it.
/// What happens is told when the step is complete (<see cref="Happened"/>). Saved in the middle of rolling;
/// a world in which nothing rolls holds nothing of it.
/// </summary>
public sealed partial class RollSim
{
    public const string SystemName = "rolling";
    public const int SystemOrder = 40;
    /// <summary>The state of an entity that is wedged.</summary>
    public const string HeldKey = "held";

    /// <summary>What a slope of half a metre a metre gives a rolling ball, in mm/s².</summary>
    private const int SlopePull = 3500;
    /// <summary>What a cell full of snow, sand or water takes, in mm/s².</summary>
    private const int FullDrag = 6000;
    private const long U = FlightSim.UnitsPerCell, Half = U / 2;
    /// <summary>It never creeps slower than this (0.1 m/s), starts by itself with 0.3 m/s, and falls at most this fast (50 m/s).</summary>
    private const long Creep = 6_000, FirstSpeed = 18_000, MostFall = 3_000_000;
    /// <summary>Slower than half a metre a second it hurts nobody.</summary>
    private const long HurtSpeed = 30_000;
    private const int PersonGrams = 75_000, NoiseTicks = 30;

    private static readonly Int3[] Around = { new(1, 0, 0), new(-1, 0, 0), new(0, 0, 1), new(0, 0, -1) };

    /// <summary>
    /// Where a rolling thing is: at a cell on a level, or between that and the next. Levels are in half cells,
    /// as half blocks make them: 2 is the ground of cells at height 1.
    /// </summary>
    internal struct Body
    {
        /// <summary>The place it comes from; Y is not used.</summary>
        public Int3 At;
        public int Level;
        public Int3 Dir;
        /// <summary>On the way to the next cell, which is on <see cref="NextLevel"/>.</summary>
        public bool Between;
        public int NextLevel;
        /// <summary>How far to the next cell, speed (units a tick) and what it gains a tick.</summary>
        public long P, V, A;
        public bool Falling;
        /// <summary>How far below its level it is while it falls, and how fast.</summary>
        public long Fallen, Vy;
        /// <summary>It has struck what bars its way and waits for that to break.</summary>
        public bool Waits;
        public long RolledX, RolledZ;
        public int Ticks;
        /// <summary>Whom it is just running over; null for nobody.</summary>
        public List<int>? Under;

        /// <summary>Its corner with the lowest coordinates.</summary>
        public readonly (long X, long Y, long Z) Corner =>
            (At.X * U + Dir.X * P, Level * Half + (NextLevel - Level) * (Between ? Half * (P / 1000) / (U / 1000) : 0) - Fallen, At.Z * U + Dir.Z * P);
        public readonly Int3 Cell => new(At.X, Level >> 1, At.Z);
        public readonly Int3 NextCell => new(At.X + Dir.X, NextLevel >> 1, At.Z + Dir.Z);
    }

    private readonly Simulation _sim;
    private readonly World _world;
    private readonly SortedDictionary<int, Roll> _rolls = new();
    /// <summary>All placed things that could roll, moving or not: not saved, but found again. In no order, so only to look things up or to fill <see cref="_look"/>; gone through for every cell that changes.</summary>
    private readonly Dictionary<int, Entity> _known = new();
    private bool _knownStale = true;
    /// <summary>Those near which something has changed: looked at in the next step.</summary>
    private readonly SortedSet<int> _look = new();
    private readonly List<int> _ids = new();
    private readonly Queue<Due> _due = new();
    private int _batch;
    private bool _telling;
    /// <summary>The one that is just being moved by this system: what it does to its own cells is no news to itself. (To those beside it and on top of it, it is.)</summary>
    private Entity? _own;
    /// <summary>Made for a world that had such things already: whether they lie well is looked at once. (Not saved: those of a file do.)</summary>
    private bool _lookAtAll;

    internal RollSim(Simulation sim)
    {
        _sim = sim;
        _world = sim.World;
        _world.Reloaded += Reset;
        _world.ChangedNow += Changed;
        _world.Entities.BlockingChangedNow += Changed;
        _world.Entities.Now += (what, e, _) =>
        {
            if (e.Def.Rolls == null || e == _own || _world.BeingLoaded) return;
            if (what == World.Event.State) { if (e.Placement == EntityPlacement.Cells) _look.Add(e.Id); }
            else Placed(e);
        };
    }

    internal void LookAtAll() => _lookAtAll = true;

    internal void Attach() => _world.AttachOptionalState(StateKey, StateVersion, SaveState, (r, _) => PrepareState(r));

    /// <summary>Something has begun to roll, has run into something, or has come to rest.</summary>
    public event Action<RollNews>? Happened;

    /// <summary>For the engine: a rolling thing has come into cells. Only takes note.</summary>
    internal Action<Roll>? Entered;

    /// <summary>All that rolls or falls now, in order of the things' ids.</summary>
    public IReadOnlyCollection<Roll> All => Moving.Values;
    public int Count => Moving.Count;
    /// <summary>The way of a thing that rolls; null if it lies still.</summary>
    public Roll? Of(Entity thing) => Moving.GetValueOrDefault(thing.Id);

    // ---- setting it going ----

    /// <summary>
    /// Sets a thing rolling, held or not. If it rolls already it gets the speed on top (in the same direction) or loses it.
    /// </summary>
    /// <param name="direction">One step along X or Z.</param>
    /// <param name="speed">In mm/s; no more than its <see cref="RollRules.TopSpeed"/> counts.</param>
    /// <param name="by">Whose doing it is.</param>
    /// <param name="cause">What else to tell with it: the name of a trap.</param>
    /// <returns>False if it does not roll, not that way (a log along its length), or is nowhere in the world.</returns>
    public bool Push(Entity thing, Int3 direction, int speed, Agent? by = null, string? cause = null)
    {
        ArgumentNullException.ThrowIfNull(thing);
        if (Array.IndexOf(Around, direction) < 0) throw new ArgumentException("One step along X or Z", nameof(direction));
        if (speed <= 0 || thing.Def.Rolls is not { } rules || !Rollable(thing) || Hangs(thing) || !Goes(thing, rules, direction)) return false;
        long v = Math.Min(speed, rules.TopSpeed) * 60L;
        if (Moving.TryGetValue(thing.Id, out var roll))
        {
            ref var b = ref roll.Body;
            if (b.Dir == direction) b.V = Math.Min(b.V + v, rules.TopSpeed * 60L);
            else if (b.Dir + direction == Int3.Zero && b.V > v) b.V -= v;
            else if (!b.Between) (b.Dir, b.V) = (direction, v);
            else b.V = Creep; // it goes on to the end of its step
            return true;
        }
        Start(thing, direction, v, by?.Id ?? -1, cause);
        return true;
    }

    /// <summary>
    /// Takes the wedge away (sets the state "held" to false): what lies on a slope then rolls down it, what is over a hole falls.
    /// With a direction it gets a push as well. False if it cannot roll.
    /// </summary>
    public bool Release(Entity thing, Int3? direction = null, int speed = 1000, Agent? by = null, string? cause = null)
    {
        if (thing.Def.Rolls == null || !Rollable(thing)) return false;
        thing.Set(HeldKey, false);
        if (direction is { } way) return Push(thing, way, speed, by, cause);
        if (Moving.ContainsKey(thing.Id)) return true; // it is on its way already, by whom and why is known
        _releasedBy[thing.Id] = (by?.Id ?? -1, cause);
        _look.Add(thing.Id);
        return true;
    }

    /// <summary>Lets it lie where it is, on the nearest whole cell. False if it did not roll.</summary>
    public bool Stop(Entity thing)
    {
        if (!Moving.TryGetValue(thing.Id, out var roll)) return false;
        Rest(roll);
        return true;
    }

    /// <summary>A force has hold of it (<see cref="ForceSim"/>) and sees to where it is.</summary>
    private bool Hangs(Entity e) => _sim.ForcesIfAny?.KeepsUp(e) == true;

    /// <summary>A force takes hold of it: its way is over.</summary>
    internal void Taken(Entity e)
    {
        if (Moving.Remove(e.Id, out var roll)) Note(new Due { Kind = RollNewsKind.Stopped }, roll, 0);
    }

    private static bool Rollable(Entity e) => e is { Alive: true, Removing: false, Placement: EntityPlacement.Cells };

    /// <summary>A ball goes any way, a log across its length.</summary>
    private static bool Goes(Entity e, RollRules rules, Int3 direction) => !rules.Log || (direction.X != 0) == ((e.Rotation & 1) != 0);

    private readonly SortedDictionary<int, (int By, string? Cause)> _releasedBy = new();

    private Roll Start(Entity thing, Int3 direction, long v, int by, string? cause)
    {
        if (string.IsNullOrEmpty(cause)) cause = null;
        var roll = new Roll(_sim, thing, by) { Cause = cause };
        roll.Body = new Body { At = thing.Cell, Level = LevelOf(thing), Dir = direction, V = v };
        roll.Body.NextLevel = roll.Body.Level;
        Moving[thing.Id] = roll;
        _look.Remove(thing.Id);
        _releasedBy.Remove(thing.Id);
        Note(new Due { Kind = RollNewsKind.Started }, roll, 0);
        return roll;
    }

    private int LevelOf(Entity e)
    {
        int whole = 2 * e.Cell.Y, ground = Ground(e, e.Cell, whole + 1);
        return Math.Max(whole, ground);
    }

    // ---- what changes around those at rest ----

    /// <summary>The first one, which is what brought this into being.</summary>
    internal void Noticed(Entity e)
    {
        if (!_world.BeingLoaded) Placed(e);
    }

    /// <summary>For the verb: would a push at a speed move it that way at all?</summary>
    internal Reason WhyNotPush(Entity thing, Int3 way, int speed)
    {
        var rules = thing.Def.Rolls!;
        if (!Rollable(thing) || Hangs(thing) || !Goes(thing, rules, way)) return Reason.Refused;
        int level = LevelOf(thing);
        if (!Look(thing, thing.Cell, way, level, null, null, out int next)) return Reason.NoRoom;
        if (next < level) return speed > 0 ? Reason.None : Reason.TooHeavy;
        // It has to get at least a cell far.
        long v = Math.Min(speed, rules.TopSpeed) * 60L, a = rules.Friction + Drag(thing, thing.Cell, level, rules) + (next > level ? SlopePull : 0);
        return v * v < 2 * a * U ? Reason.TooHeavy : Reason.None;
    }

    private void Placed(Entity e)
    {
        Moving.Remove(e.Id); // whoever puts it somewhere else ends its way
        _releasedBy.Remove(e.Id);
        if (Rollable(e))
        {
            _known[e.Id] = e;
            _look.Add(e.Id);
        }
        else
        {
            _known.Remove(e.Id);
            _look.Remove(e.Id);
        }
    }

    private void Changed(Int3 c)
    {
        if (_world.BeingLoaded || Known.Count == 0) return;
        foreach (var (id, e) in _known)
        {
            if (e == _own) continue;
            var (at, size) = (e.Cell, e.Size);
            if (c.X >= at.X - 1 && c.X <= at.X + size.X && c.Z >= at.Z - 1 && c.Z <= at.Z + size.Z && c.Y >= at.Y - 1 && c.Y <= at.Y + size.Y) _look.Add(id);
        }
    }

    private Dictionary<int, Entity> Known
    {
        get
        {
            if (!_knownStale || _world.BeingLoaded) return _known;
            _knownStale = false;
            _known.Clear();
            foreach (var e in _world.Entities.All)
                if (e.Def.Rolls != null && Rollable(e)) _known[e.Id] = e;
            return _known;
        }
    }

    private void Reset()
    {
        _rolls.Clear();
        _waiting = null;
        _known.Clear();
        _knownStale = true;
        _look.Clear();
        _lookAtAll = false;
        _releasedBy.Clear();
        _due.Clear();
        _batch = 0;
    }

    // ---- the step ----

    internal void Step(StepInfo info)
    {
        int loads = _world.LoadCount;
        if (_lookAtAll)
        {
            _lookAtAll = false;
            foreach (int id in Known.Keys) _look.Add(id);
        }
        if (info.Elapsed > 0 && (Moving.Count > 0 || _look.Count > 0))
        {
            _ = Known;
            _world.BeginChange();
            try
            {
                foreach (int id in _look.ToArray())
                    if (_known.TryGetValue(id, out var e) && !_rolls.ContainsKey(id)) LookAt(e);
                _look.Clear();
                _ids.Clear();
                _ids.AddRange(_rolls.Keys);
                foreach (int id in _ids)
                    if (_rolls.TryGetValue(id, out var roll)) Advance(roll);
            }
            finally { _world.EndChange(); }
        }
        if (_world.LoadCount != loads) return; // a handler has loaded a file: what that has to tell comes in its own next step
        Tell();
    }

    /// <summary>Does something at rest begin to move by itself: is nothing under it, or is it on a slope with nothing before it?</summary>
    private void LookAt(Entity e)
    {
        if (e.Get(HeldKey).AsBool || Rides(e) || Hangs(e)) return;
        var rules = e.Def.Rolls!;
        var (by, cause) = _releasedBy.TryGetValue(e.Id, out var who) ? who : (-1, null);
        int level = LevelOf(e);
        if (Ground(e, e.Cell, level) < level)
        {
            Start(e, Int3.Zero, 0, by, cause);
            return;
        }
        if (Downhill(e, rules, e.Cell, level) is { } way) Start(e, way, FirstSpeed, by, cause);
        else _releasedBy.Remove(e.Id);
    }

    /// <summary>Is it on something that is moving? Then it stays there until that has arrived, which is a change of its own.</summary>
    private bool Rides(Entity e)
    {
        if (_world.Claims == null) return false;
        for (int x = 0; x < e.Size.X; x++)
        for (int z = 0; z < e.Size.Z; z++)
        {
            var c = e.Cell + new Int3(x, 0, z);
            if (_world.ClaimedByMover(c) || _world.ClaimedByMover(c + Int3.Down)) return true;
        }
        return false;
    }

    private Int3? Downhill(Entity e, RollRules rules, Int3 at, int level)
    {
        foreach (var way in Around)
            if (Goes(e, rules, way) && Look(e, at, way, level, null, null, out int next) && next == level - 1) return way;
        return null;
    }

    // ---- telling ----

    private enum DueKind : byte { News, Noise, Blow, Aside }

    private struct Due
    {
        public DueKind What;
        public RollNewsKind Kind;
        public Piece Piece;
        public string Type;
        public int Thing, By, Agent, Struck, Strength;
        public string? Cause, StruckType;
        public Int3 Cell;
        public Vec3d Point;
        public double Noise;
    }

    private void Note(Due due, Roll roll, int strength)
    {
        due.Type = roll.Thing.Def.Name;
        due.Thing = roll.Thing.Id;
        due.By = roll.ById;
        due.Cause = roll.Cause;
        due.Strength = strength;
        if (due.Kind != RollNewsKind.HitAgent) due.Agent = -1;
        due.Cell = roll.Thing.Alive ? roll.Thing.Cell : roll.Body.Cell;
        _due.Enqueue(due);
    }

    /// <summary>A noise is nobody's: whoever set it going, their friends do well to hear it coming too.</summary>
    private void Sound(Roll roll, double loudness)
    {
        if (!(loudness > 0)) return;
        var at = roll.Position;
        _due.Enqueue(new Due { What = DueKind.Noise, Type = "", Point = at with { Y = at.Y + roll.Thing.Size.Y / 2.0 }, Noise = loudness });
    }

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
                    var news = new RollNews(due.Kind, due.Type, _world.Entities.Get(due.Thing), _sim.AgentById(due.By), due.Cause, due.Cell, due.Strength)
                    {
                        Agent = _sim.AgentById(due.Agent), Struck = _world.Entities.Get(due.Struck), StruckType = due.StruckType,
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
                    else if (due.What == DueKind.Noise) _sim.EmitNoise(due.Point, due.Noise);
                    else if (_sim.AgentById(due.Agent) is { Present: true } agent && _world.Entities.Get(due.Thing) is { } thing) Aside(agent, thing);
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

    /// <summary>
    /// Somebody is in the cells a rolling thing has come into, and the game has left them there: they are thrown
    /// clear, to the nearest place one can stand beside or behind it, else ahead, or they would be stuck in it. Where there is none they stay.
    /// </summary>
    private void Aside(Agent agent, Entity thing)
    {
        var cells = _world.Entities.CellsOf(thing);
        if (!cells.Contains(agent.Cell) && !cells.Contains(agent.Cell + Int3.Up)) return;
        Int3? best = null;
        double least = double.MaxValue;
        int reach = Math.Max(thing.Size.X, thing.Size.Z) + 1;
        var way = Moving.TryGetValue(thing.Id, out var roll) ? roll.Body.Dir : Int3.Zero;
        var (at, size) = (thing.Cell, thing.Size);
        for (int y = -1; y <= 1; y++)
        for (int z = -reach; z <= reach; z++)
        for (int x = -reach; x <= reach; x++)
        {
            var spot = agent.Cell + new Int3(x, y, z);
            double far = x * x + z * z + 2 * y * y;
            bool ahead = way.X != 0 ? spot.Z >= at.Z && spot.Z < at.Z + size.Z && (spot.X - at.X) * way.X > 0
                : way.Z != 0 && spot.X >= at.X && spot.X < at.X + size.X && (spot.Z - at.Z) * way.Z > 0;
            if (ahead) far += 10_000;
            if (far >= least || cells.Contains(spot) || cells.Contains(spot + Int3.Up) || !Nav.IsStandable(_world, spot) || _sim.IsBodyIn(spot)) continue;
            if (!Clear(agent.Cell, spot)) continue;
            (best, least) = (spot, far);
        }
        if (best is { } free) _sim.Teleport(agent, free);
    }

    /// <summary>Is there no wall between two places close to each other? Things in between do not count: the one that rolls is one of them.</summary>
    private bool Clear(Int3 from, Int3 to)
    {
        var at = new Int3(from.X, Math.Max(from.Y, to.Y), from.Z);
        while (at.X != to.X || at.Z != to.Z)
        {
            int dx = to.X - at.X, dz = to.Z - at.Z;
            var next = Math.Abs(dx) >= Math.Abs(dz) ? at + new Int3(Math.Sign(dx), 0, 0) : at + new Int3(0, 0, Math.Sign(dz));
            if (_world.IsFullSolid(next) || _world.WallBetween(at, next)) return false;
            at = next;
        }
        return true;
    }
}
