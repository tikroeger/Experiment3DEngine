namespace Sim;

/// <summary>
/// Something that moves things without hands: a poltergeist, a magnet, a spell. A rule of the game, registered under its name
/// (<see cref="ForceSim.Register"/>). What it means, and who has it, is the game's business.
/// </summary>
public sealed record Force(string Name)
{
    /// <summary>The heaviest thing it can lift, with everything in it, in kg.</summary>
    public double Lifts { get; init; } = 10;
    /// <summary>How far from where it comes from it works, in metres. Through walls: what lets it act is where it comes from, not what it sees.</summary>
    public double Reach { get; init; } = 8;
    /// <summary>How fast it carries things, in mm/s.</summary>
    public int Speed { get; init; } = 1500;
    /// <summary>How fast it can throw something at most, in mm/s.</summary>
    public int Throws { get; init; } = 9000;
    /// <summary>How far one hears what it slams or shakes, in metres of reach (<see cref="Sound"/>).</summary>
    public double Noise { get; init; } = 14;

    internal string? Problem() =>
        string.IsNullOrEmpty(Name) ? "A force needs a name"
        : !(Lifts >= 0) || !(Reach >= 0) || !(Noise >= 0) || !double.IsFinite(Noise) ? "What a force lifts, its reach and its noise must be 0 or more"
        : Speed is < 1 or > 50_000 ? "A force carries at 1 to 50,000 mm/s"
        : Throws is < 0 or > FlightSim.MaxSpeed ? $"A force throws at 0 to {FlightSim.MaxSpeed} mm/s" : null;
}

/// <summary>Where a force comes from: somebody, a thing, or a place.</summary>
public readonly record struct ForceSource
{
    public Agent? Agent { get; private init; }
    public Entity? Thing { get; private init; }
    public Int3 Place { get; private init; }

    public static implicit operator ForceSource(Agent agent) => new() { Agent = agent ?? throw new ArgumentNullException(nameof(agent)) };
    public static implicit operator ForceSource(Entity thing) => new() { Thing = thing ?? throw new ArgumentNullException(nameof(thing)) };
    public static implicit operator ForceSource(Int3 place) => new() { Place = place };
}

public enum ForceNewsKind : byte
{
    /// <summary>It has taken hold of the thing.</summary>
    Lifted,
    /// <summary>The thing is where it was to be carried.</summary>
    Arrived,
    /// <summary>It can carry it no further: something is in the way. It holds it where it is.</summary>
    Stuck,
    /// <summary>It has let go; from here on the thing falls (<see cref="Simulation.Flights"/>).</summary>
    Dropped,
    Thrown,
    /// <summary>The thing has stopped shaking.</summary>
    Calmed,
    /// <summary>It lost its hold: the thing was taken, or got too heavy, or where the force comes from is gone or too far away.</summary>
    Lost,
    /// <summary>It has done something to a thing where it stands: <see cref="ForceNews.Verb"/>.</summary>
    Used,
}

public readonly record struct ForceNews(ForceNewsKind Kind, string Force, Entity Thing, Agent? By, string? Verb = null);

/// <summary>A thing a force has hold of: in the air, or shaking where it stands.</summary>
public sealed class ForceHold
{
    internal ForceHold(Entity thing, string force) => (Thing, Force) = (thing, force);

    public Entity Thing { get; }
    public string Force { get; }
    /// <summary>In the air; otherwise it only shakes where it stands.</summary>
    public bool Lifted { get; internal set; }
    /// <summary>Where it is being carried, or null while it hangs still.</summary>
    public Int3? Goal => Way.Count > 0 ? Way[^1] : null;
    /// <summary>Ticks it goes on shaking; 0 if it does not.</summary>
    public int Shakes { get; internal set; }

    internal int ByAgent = -1, ByThing = -1;
    internal Int3 Place;
    internal readonly List<Int3> Way = new();
    /// <summary>How much of the way to the next cell is done, in thousandths of a millimetre.</summary>
    internal long Done;

    /// <summary>For drawing: how far it is from the cell it counts as being in (<see cref="Entity.Cell"/>) towards the next, in metres along each axis.</summary>
    public Vec3d Offset
    {
        get
        {
            if (Way.Count == 0) return default;
            double share = Done / (double)ForceSim.PerCell;
            var d = Way[0] - Thing.Cell;
            return new Vec3d(d.X * share, d.Y * share, d.Z * share);
        }
    }
}

/// <summary>
/// Things that move without anybody touching them. A <see cref="Force"/> that comes from somebody, something or a place takes hold
/// of things within its reach, carries them about, shakes, throws and drops them, and works doors, switches and whatever else the
/// game has taught it (<see cref="Teach"/>).
///
/// A thing in the air is in the cells it is in, like any other: it is seen, shines, blocks and can be grasped there. It goes from cell
/// to cell where there is room for it. Thrown and dropped things fly (<see cref="Simulation.Flights"/>).
///
/// Forces are rules of the game and are registered again after a load; what they hold is in the save. A hold whose force is not
/// registered keeps the thing where it is until it is. While a player thinks, everything hangs still.
/// </summary>
public sealed partial class ForceSim
{
    public const string SystemName = "forces";
    /// <summary>In <see cref="StepPhase.AfterAgents"/>: before falling (20), so that what it holds has been noticed.</summary>
    public const int SystemOrder = 15;
    internal const string StateKey = "forces";
    internal const int StateVersion = 1;
    internal const long PerCell = 1_000_000;
    /// <summary>How many cells a way through the air is looked for in.</summary>
    private const int MaxSearch = 4000;
    internal const int MaxShakes = 60 * 60 * 60;
    private const int RattleTicks = 30;

    private static readonly Int3[] Around = [new(1, 0, 0), new(-1, 0, 0), new(0, 0, 1), new(0, 0, -1), new(0, 1, 0), new(0, -1, 0)];

    private readonly Simulation _sim;
    private readonly Dictionary<string, Force> _forces = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<Simulation, Entity, bool>> _verbs = new(StringComparer.Ordinal);
    private readonly SortedDictionary<int, ForceHold> _holds = new();
    private readonly List<int> _ids = new();
    private readonly Queue<(ForceNewsKind Kind, string Force, int Thing, int By, string? Verb)> _news = new();
    private bool _telling;

    internal ForceSim(Simulation sim)
    {
        _sim = sim;
        Teach(VerbNames.Open, static (_, e) => e.Def.Openable && !e.IsOpen && !e.IsLocked && Set(e, StateKeys.Open, true));
        Teach(VerbNames.Close, static (_, e) => e.Def.Openable && e.IsOpen && Set(e, StateKeys.Open, false));
        Teach(VerbNames.Lock, static (_, e) => e.Def.Openable && !e.IsOpen && !e.IsLocked && Set(e, StateKeys.Locked, true));
        Teach(VerbNames.Unlock, static (_, e) => e.IsLocked && Set(e, StateKeys.Locked, false));
        Teach(VerbNames.Toggle, static (_, e) => Set(e, StateKeys.On, !e.IsOn));

        World.Reloaded += () =>
        {
            _holds.Clear();
            _news.Clear();
            _saved = null;
        };
        _ = sim.Flights; // what is let go flies; made only then, in the middle of a step, it would begin a tick later
        sim.AddForceSystem(Step);
        World.AttachOptionalState(StateKey, StateVersion, Save, (r, _) =>
        {
            var saved = Read(r);
            return () =>
            {
                _saved = saved.Holds;
                foreach (var n in saved.News) _news.Enqueue(n);
                Settle(whole: false);
            };
        });
    }

    private World World => _sim.World;

    private static bool Set(Entity e, string key, bool value)
    {
        e.Set(key, value);
        return true;
    }

    /// <summary>What forces have done, one after the other, each when all of it is in place.</summary>
    public event Action<ForceNews>? Happened;

    public void Register(Force force)
    {
        ArgumentNullException.ThrowIfNull(force);
        if (force.Problem() is { } problem) throw new ArgumentException(problem, nameof(force));
        _forces[force.Name] = force;
    }

    /// <summary>The forces there are, by name.</summary>
    public IReadOnlyList<Force> Registered => _forces.Values.OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
    public Force? Find(string name) => _forces.GetValueOrDefault(name);

    /// <summary>
    /// What <see cref="Use"/> does for a verb; open, close, lock, unlock and toggle are known. The function changes the thing and returns
    /// true, or false and changes nothing. A piano plays, a valve turns: the game's to say.
    /// </summary>
    public void Teach(string verb, Func<Simulation, Entity, bool> act)
    {
        if (string.IsNullOrEmpty(verb)) throw new ArgumentException("A verb needs a name", nameof(verb));
        _verbs[verb] = act ?? throw new ArgumentNullException(nameof(act));
    }

    /// <summary>What forces have hold of, by the id of the thing.</summary>
    public IReadOnlyCollection<ForceHold> All => _holds.Values;
    public ForceHold? Of(Entity thing) => _holds.GetValueOrDefault(thing.Id);
    /// <summary>Does something keep it up?</summary>
    internal bool KeepsUp(Entity thing) => _holds.TryGetValue(thing.Id, out var h) && h.Lifted;

    // ---- what it can do ----

    /// <summary>
    /// What keeps a force from lifting something; <see cref="Reason.None"/> if nothing does. Things in somebody's hands or in a chest, and
    /// what is fixed to a wall, it cannot lift.
    /// </summary>
    public Reason WhyNotLift(string force, ForceSource source, Entity thing)
    {
        var f = Known(force);
        if (!thing.Alive) return Reason.TargetGone;
        if (thing.Placement == EntityPlacement.Held) return Reason.HeldBySomebody;
        if (thing.Placement != EntityPlacement.Cells || thing.Def.FaceMounted && !thing.Def.Carriable) return Reason.Refused;
        if (!InReach(f, source, thing)) return Reason.OutOfReach;
        return World.Entities.WeightOf(thing) > f.Lifts ? Reason.TooHeavy : Reason.None;
    }

    /// <summary>Lifts a thing as many cells up as there is room for, at most <paramref name="height"/>, and holds it there.</summary>
    public Reason Lift(string force, ForceSource source, Entity thing, int height = 1)
    {
        if (WhyNotLift(force, source, thing) is { IsNone: false } why) return why;
        var hold = Take(force, source, thing);
        hold.Way.Clear();
        hold.Done = 0;
        var at = thing.Cell;
        for (int i = 0; i < height && Fits(thing, at, at + Int3.Up); i++) hold.Way.Add(at += Int3.Up);
        Tell();
        return Reason.None;
    }

    /// <summary>Carries a thing through the air to a cell, where it then hangs. It has to be there already or to be lifted for that; both in one is fine.</summary>
    public Reason Carry(string force, ForceSource source, Entity thing, Int3 to)
    {
        if (WhyNotLift(force, source, thing) is { IsNone: false } why) return why;
        if (WayTo(thing, to) is not { } way) return Reason.Unreachable;
        var hold = Take(force, source, thing);
        hold.Way.Clear();
        hold.Way.AddRange(way);
        hold.Done = 0;
        if (way.Count == 0) Note(ForceNewsKind.Arrived, hold);
        Tell();
        return Reason.None;
    }

    /// <summary>Shakes a thing for so many ticks, wherever it is: a rattling cupboard, a picture on the wall. One hears it.</summary>
    public Reason Shake(string force, ForceSource source, Entity thing, int ticks)
    {
        var f = Known(force);
        if (!thing.Alive) return Reason.TargetGone;
        if (thing.Placement is not (EntityPlacement.Cells or EntityPlacement.Face)) return Reason.Refused;
        if (!InReach(f, source, thing)) return Reason.OutOfReach;
        if (ticks < 1) return Reason.Refused;
        if (!_holds.TryGetValue(thing.Id, out var hold)) hold = _holds[thing.Id] = New(force, source, thing);
        hold.Shakes = Math.Min(ticks, MaxShakes);
        return Reason.None;
    }

    /// <summary>Lets go of a thing: it falls, or stops shaking. False if no force has hold of it.</summary>
    public bool Drop(Entity thing)
    {
        if (!_holds.Remove(thing.Id, out var hold)) return false;
        LetFall(hold, ForceNewsKind.Dropped);
        Tell();
        return true;
    }

    /// <summary>Throws a thing at a point, from where it hangs or stands, as hard as the force can (or as gently as it takes).</summary>
    public Reason Throw(string force, ForceSource source, Entity thing, Vec3d at, bool gently = false)
    {
        if (WhyNotLift(force, source, thing) is { IsNone: false } why) return why;
        var f = Known(force);
        var from = Middle(thing);
        int gravity = (thing.Def.Flies ?? FlightRules.Default).Gravity;
        int least = FlightSim.LeastSpeed(from, at, gravity);
        if (least > f.Throws) return Reason.OutOfReach;
        if (FlightSim.Aim(from, at, gently ? Math.Min(f.Throws, least + least / 8) : f.Throws, gravity) is not { } velocity) return Reason.OutOfReach;
        _holds.Remove(thing.Id, out var hold);
        if (_sim.Flights.Launch(thing, from, velocity, source.Agent, force) == null)
        {
            if (hold != null) _holds[thing.Id] = hold;
            return Reason.Refused;
        }
        _news.Enqueue((ForceNewsKind.Thrown, force, thing.Id, source.Agent?.Id ?? -1, null));
        Tell();
        return Reason.None;
    }

    /// <summary>Throws it at somebody.</summary>
    public Reason Throw(string force, ForceSource source, Entity thing, Agent at) =>
        at.Present && at != source.Agent ? Throw(force, source, thing, _sim.FeetOf(at) is var p ? p with { Y = p.Y + _sim.HeightOn(at, FlightSim.ChestHeight, Simulation.LowHands) } : default) : Reason.AgentAway;

    /// <summary>
    /// Does something to a thing where it stands: opens it, slams it, switches it, or what the game has taught it. No key is asked for,
    /// but what is locked does not open. <paramref name="hard"/>: with a bang.
    /// </summary>
    public Reason Use(string force, ForceSource source, Entity thing, string verb, bool hard = false)
    {
        var f = Known(force);
        if (!_verbs.TryGetValue(verb, out var act)) return Reason.UnknownVerb;
        if (!thing.Alive) return Reason.TargetGone;
        if (thing.Placement is not (EntityPlacement.Cells or EntityPlacement.Face)) return Reason.Refused;
        if (!InReach(f, source, thing)) return Reason.OutOfReach;
        int loads = World.LoadCount;
        bool done;
        using (World.As(source.Agent)) done = act(_sim, thing);
        if (World.LoadCount != loads) return Reason.Cancelled;
        if (!done) return verb == VerbNames.Open && thing.IsLocked ? Reason.Locked : Reason.Refused;
        _news.Enqueue((ForceNewsKind.Used, force, thing.Id, source.Agent?.Id ?? -1, verb));
        if (hard) _news.Enqueue((Rattle, force, thing.Id, source.Agent?.Id ?? -1, null));
        Tell();
        return Reason.None;
    }

    private Force Known(string force) => Find(force) ?? throw new ArgumentException($"No force '{force}' is registered", nameof(force));

    private bool InReach(Force f, ForceSource source, Entity thing)
    {
        if (source.Agent is { Present: false } || source.Thing is { Alive: false }) return false;
        var from = source.Agent is { } a ? _sim.BodyOf(a) : Vec3d.CentreOf(source.Thing is { } t ? _sim.PlaceOf(t) : source.Place);
        return from.DistanceTo(Middle(thing)) <= f.Reach;
    }

    /// <summary>The middle of a thing where it is, a thing on its way included.</summary>
    private Vec3d Middle(Entity e)
    {
        if (e.Placement == EntityPlacement.Face) return Vec3d.CentreOf(e.Cell);
        var size = e.Size;
        var off = Of(e)?.Offset ?? default;
        return new Vec3d(e.Cell.X + size.X / 2.0 + off.X, e.Cell.Y + Math.Min(size.Y / 2.0, 0.5) + off.Y, e.Cell.Z + size.Z / 2.0 + off.Z);
    }

    // ---- ways through the air ----

    /// <summary>Can the thing go from one cell to the next: is there room, no wall, no shut door, and nobody in it if it is solid?</summary>
    private bool Fits(Entity e, Int3 a, Int3 b)
    {
        if (!World.Entities.CanPlaceInCells(e.Def, b, e.Rotation, e)) return false;
        _cells.Clear();
        EntityStore.Footprint(e.Def, a, e.Rotation, _cells);
        var d = b - a;
        foreach (var c in _cells)
        {
            var face = FaceRef.Between(c, c + d);
            if (World.GetFace(face.Cell, face.Axis) != MaterialTable.Air || World.Entities.FaceBlocksMovement(face)) return false;
            if (World.ClaimedByMover(c + d) || e.Def.BlocksMovement && _sim.IsBodyIn(c + d)) return false;
        }
        return true;
    }

    private readonly List<Int3> _cells = new();

    /// <summary>The shortest way for it, cell by cell; null if there is none (or none that is found soon).</summary>
    private List<Int3>? WayTo(Entity e, Int3 to)
    {
        if (e.Cell == to) return new();
        if (!World.Entities.CanPlaceInCells(e.Def, to, e.Rotation, e)) return null;
        var from = new Dictionary<Int3, Int3> { [e.Cell] = e.Cell };
        var open = new PriorityQueue<Int3, (int, int)>();
        var cost = new Dictionary<Int3, int> { [e.Cell] = 0 };
        int number = 0;
        open.Enqueue(e.Cell, (Far(e.Cell), 0));
        for (int looked = 0; looked < MaxSearch && open.TryDequeue(out var c, out _); looked++)
        {
            if (c == to)
            {
                var way = new List<Int3>();
                for (; c != e.Cell; c = from[c]) way.Add(c);
                way.Reverse();
                return way;
            }
            foreach (var d in Around)
            {
                var n = c + d;
                int far = cost[c] + 1;
                if (cost.TryGetValue(n, out int had) && had <= far || !Fits(e, c, n)) continue;
                cost[n] = far;
                from[n] = c;
                open.Enqueue(n, (far + Far(n), ++number));
            }
        }
        return null;

        int Far(Int3 c) => Math.Abs(c.X - to.X) + Math.Abs(c.Y - to.Y) + Math.Abs(c.Z - to.Z);
    }

    // ---- the step ----

    private ForceHold New(string force, ForceSource source, Entity thing) =>
        new(thing, force) { ByAgent = source.Agent?.Id ?? -1, ByThing = source.Thing?.Id ?? -1, Place = source.Place };

    private ForceHold Take(string force, ForceSource source, Entity thing)
    {
        if (_holds.TryGetValue(thing.Id, out var had) && had.Force == force && had.ByAgent == (source.Agent?.Id ?? -1)
            && had.ByThing == (source.Thing?.Id ?? -1) && had.Place == source.Place && had.Lifted) return had;
        var hold = _holds[thing.Id] = New(force, source, thing);
        hold.Shakes = had?.Shakes ?? 0;
        hold.Lifted = true;
        if (thing.Def.Rolls != null) _sim.Rolling.Taken(thing);
        Note(ForceNewsKind.Lifted, hold);
        return hold;
    }

    private void Step(StepInfo info)
    {
        Tell(); // what a file saved by a handler still had to tell
        if (_holds.Count == 0) return;
        World.BeginChange();
        try
        {
            _ids.Clear();
            _ids.AddRange(_holds.Keys);
            foreach (int id in _ids)
                if (_holds.TryGetValue(id, out var hold)) Work(hold, info.Elapsed);
        }
        finally { World.EndChange(); }
        Tell();
    }

    private void Work(ForceHold hold, int ticks)
    {
        var e = hold.Thing;
        if (!e.Alive)
        {
            _holds.Remove(e.Id);
            return;
        }
        if (e.Placement != EntityPlacement.Cells && (hold.Lifted || e.Placement != EntityPlacement.Face))
        {
            _holds.Remove(e.Id);
            Note(ForceNewsKind.Lost, hold);
            return;
        }
        if (Find(hold.Force) is not { } force) return;
        if (Source(hold) is not { } source || !InReach(force, source, e) || hold.Lifted && World.Entities.WeightOf(e) > force.Lifts)
        {
            _holds.Remove(e.Id);
            LetFall(hold, ForceNewsKind.Lost);
            return;
        }
        if (ticks <= 0) return;
        if (hold.Shakes > 0)
        {
            int before = hold.Shakes;
            hold.Shakes = Math.Max(0, before - ticks);
            if (force.Noise > 0 && before / RattleTicks != hold.Shakes / RattleTicks) Note(Rattle, hold);
            if (hold.Shakes == 0)
            {
                Note(ForceNewsKind.Calmed, hold);
                if (!hold.Lifted) { _holds.Remove(e.Id); return; }
            }
        }
        if (hold.Way.Count == 0) return;
        // (Somebody has put it elsewhere: it hangs there now.)
        if (Math.Abs(hold.Way[0].X - e.Cell.X) + Math.Abs(hold.Way[0].Y - e.Cell.Y) + Math.Abs(hold.Way[0].Z - e.Cell.Z) != 1)
        {
            Halt(hold);
            return;
        }
        hold.Done += force.Speed * (PerCell / 1000) * ticks / 60;
        while (hold.Done >= PerCell && hold.Way.Count > 0)
        {
            var to = hold.Way[0];
            if (!Fits(e, e.Cell, to) || !World.Entities.PlaceInCells(e, to, e.Rotation))
            {
                Halt(hold);
                return;
            }
            hold.Way.RemoveAt(0);
            hold.Done -= PerCell;
            if (hold.Way.Count > 0) continue;
            hold.Done = 0;
            Note(ForceNewsKind.Arrived, hold);
        }
    }

    private void Halt(ForceHold hold)
    {
        hold.Way.Clear();
        hold.Done = 0;
        Note(ForceNewsKind.Stuck, hold);
    }

    private ForceSource? Source(ForceHold hold) =>
        hold.ByAgent >= 0 ? _sim.AgentById(hold.ByAgent) is { } a ? (ForceSource?)a : null
        : hold.ByThing >= 0 ? World.Entities.Get(hold.ByThing) is { } t ? (ForceSource?)t : null
        : hold.Place;

    private void LetFall(ForceHold hold, ForceNewsKind kind)
    {
        var e = hold.Thing;
        Note(kind, hold);
        if (hold.Lifted && e.Alive && e.Placement == EntityPlacement.Cells) _sim.Flights.Launch(e, Middle(e), default, _sim.AgentById(hold.ByAgent), hold.Force);
    }

    // ---- telling ----

    /// <summary>Not news but a noise, that waits its turn among them.</summary>
    private const ForceNewsKind Rattle = (ForceNewsKind)255;

    private void Note(ForceNewsKind kind, ForceHold hold) => _news.Enqueue((kind, hold.Force, hold.Thing.Id, hold.ByAgent, null));

    private void Tell()
    {
        if (_telling || _news.Count == 0 || !World.IsWhole) return;
        _telling = true;
        int loads = World.LoadCount;
        try
        {
            // What handlers cause is told with the next step, so that two who undo each other's work do not hang the game.
            for (int left = _news.Count; left > 0 && World.LoadCount == loads && _news.TryDequeue(out var n); left--)
            {
                if (World.Entities.Get(n.Thing) is not { } thing) continue;
                var by = n.By >= 0 ? _sim.AgentById(n.By) : null;
                if (n.Kind != Rattle) { using (World.Telling()) Happened?.Invoke(new ForceNews(n.Kind, n.Force, thing, by, n.Verb)); }
                else if (Find(n.Force) is { Noise: > 0 } force) _sim.EmitNoise(Middle(thing), force.Noise, by);
            }
        }
        finally { _telling = false; }
    }

    // ---- saving ----

    private readonly record struct SavedHold(int Thing, string Force, bool Lifted, int Shakes, int ByAgent, int ByThing, Int3 Place, long Done, List<Int3> Way);

    /// <summary>From the file loaded last, until everything of it is in place: its things may come after this.</summary>
    private List<SavedHold>? _saved;

    internal void Settle(bool whole)
    {
        if (_saved == null) return;
        _holds.Clear();
        foreach (var h in _saved)
        {
            if (World.Entities.Get(h.Thing) is not { } thing) continue;
            var hold = _holds[h.Thing] = new ForceHold(thing, h.Force) { Lifted = h.Lifted, Shakes = h.Shakes, ByAgent = h.ByAgent, ByThing = h.ByThing, Place = h.Place, Done = h.Done };
            hold.Way.AddRange(h.Way);
        }
        if (whole) _saved = null;
    }

    private void Save(BinaryWriter w)
    {
        if (_holds.Count == 0 && _news.Count == 0) return;
        w.Write(_holds.Count);
        foreach (var (id, h) in _holds)
        {
            w.Write(id); w.Write(h.Force); w.Write(h.Lifted); w.Write(h.Shakes); w.Write(h.ByAgent); w.Write(h.ByThing);
            Write(w, h.Place);
            w.Write(h.Done);
            w.Write(h.Way.Count);
            foreach (var c in h.Way) Write(w, c);
        }
        w.Write(_news.Count);
        foreach (var n in _news)
        {
            w.Write((byte)n.Kind); w.Write(n.Force); w.Write(n.Thing); w.Write(n.By); w.Write(n.Verb ?? "");
        }
    }

    private static void Write(BinaryWriter w, Int3 c)
    {
        w.Write(c.X); w.Write(c.Y); w.Write(c.Z);
    }

    internal static void Check(BinaryReader r) => Read(r);

    private static (List<SavedHold> Holds, List<(ForceNewsKind, string, int, int, string?)> News) Read(BinaryReader r)
    {
        var holds = new List<SavedHold>();
        for (int n = Count(), last = -1; n > 0; n--)
        {
            int id = r.ReadInt32();
            string force = r.ReadString();
            byte lifted = r.ReadByte();
            int shakes = r.ReadInt32(), byAgent = r.ReadInt32(), byThing = r.ReadInt32();
            var place = Cell();
            long done = r.ReadInt64();
            var way = new List<Int3>();
            for (int k = Count(); k > 0; k--) way.Add(Cell());
            for (int k = 1; k < way.Count; k++)
                if (Math.Abs((long)way[k].X - way[k - 1].X) + Math.Abs((long)way[k].Y - way[k - 1].Y) + Math.Abs((long)way[k].Z - way[k - 1].Z) != 1) throw Damaged();
            if (id <= last || force.Length == 0 || lifted > 1 || shakes is < 0 or > MaxShakes || byAgent < -1 || byThing < -1 || byAgent >= 0 && byThing >= 0
                || done is < 0 or >= PerCell || way.Count == 0 && done != 0 || lifted == 0 && (shakes == 0 || way.Count > 0)) throw Damaged();
            last = id;
            holds.Add(new SavedHold(id, force, lifted == 1, shakes, byAgent, byThing, place, done, way));
        }
        var news = new List<(ForceNewsKind, string, int, int, string?)>();
        for (int n = Count(); n > 0; n--)
        {
            var kind = (ForceNewsKind)r.ReadByte();
            string force = r.ReadString();
            int thing = r.ReadInt32(), by = r.ReadInt32();
            string verb = r.ReadString();
            if (kind > ForceNewsKind.Used && kind != Rattle || force.Length == 0 || thing < 0 || by < -1 || (kind == ForceNewsKind.Used) != verb.Length > 0) throw Damaged();
            news.Add((kind, force, thing, by, verb.Length > 0 ? verb : null));
        }
        return (holds, news);

        int Count() => r.ReadInt32() is var n && n >= 0 && n <= r.BaseStream.Length ? n : throw Damaged();
        Int3 Cell() => new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
        static InvalidDataException Damaged() => new("What forces hold is damaged");
    }
}

public sealed partial class Simulation
{
    private ForceSim? _forces;

    /// <summary>Forces that move things without hands. Made at first use, or by a file in which something hangs in the air.</summary>
    public ForceSim Forces => _forces ??= new ForceSim(this);

    internal ForceSim? ForcesIfAny => _forces;
    internal void AddForceSystem(Action<StepInfo> run) => AddEngineSystem(ForceSim.SystemName, StepPhase.AfterAgents, ForceSim.SystemOrder, rank: 0, run);

    private void WatchForces()
    {
        OnDemand(ForceSim.StateKey, ForceSim.StateVersion, () => _forces != null, () => _ = Forces, static (r, _) => ForceSim.Check(r));
        World.Loaded += () => _forces?.Settle(whole: true);
    }
}
