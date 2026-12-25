namespace Sim;

// Movers: lifts, platforms, sliding blocks, trapdoors, vehicles.
//
// Representation. A mover is at one of its stops or on the way.
//  - At a stop its body is written into the world as ordinary cells and faces, so that
//    everything that reads the world (navigation, light, sound, water, heat, structural
//    support, meshes) sees it without knowing about movers.
//  - When it sets out the body is taken out of the grid and lives on as an exact position on
//    its path. For as long as it touches a cell it claims it (MoverClaims), which keeps
//    agents, entities and fill out and sight and sound from passing through.
//
// Moving goes cell by cell. Whenever the body is exactly on cells, the cells it is about to
// enter are examined; only when all of them are clear, or have been cleared as its rules
// say, does it claim them and go on. In between nothing can get into its way, so nothing
// can ever end up inside it.
//
// Order. The system "movers" runs in StepPhase.AfterAgents at order 10, once per tick of
// simulated time (six times for a world step of settling between two rounds, not at all while
// a player thinks): first the agents on their way with a lift (MoverSim.Trips.cs), then every
// mover in order of id, then who is standing on what. "falling" (FallSim) follows at order 20.
//
// Events. All movers do all their work of the step in one go (World.BeginChange), and nothing
// calls out meanwhile; then come the events of the world's cells, those of its entities, and
// last those of the movers. So a handler always sees (and may save) a whole world in which
// every mover has done its step, and may command, add and remove movers, load a file or throw.
public sealed partial class MoverSim
{
    public const string SystemName = "movers";
    public const int SystemOrder = 10;

    /// <summary>+X, -X, +Y, -Y, +Z, -Z.</summary>
    internal static readonly Int3[] Directions =
    {
        new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1),
    };
    private static readonly Int3[] Sideways = { new(1, 0, 0), new(-1, 0, 0), new(0, 0, 1), new(0, 0, -1) };

    private readonly Simulation _sim;
    private readonly SortedDictionary<int, Mover> _movers = new();
    /// <summary>The ids in <see cref="_movers"/>, ascending.</summary>
    private readonly List<int> _ids = new();
    private readonly Dictionary<string, Mover> _byName = new(StringComparer.Ordinal);
    private int _nextId = 1;

    // Which mover's deck a cell is, for movers at a stop, and which mover an agent is on.
    private readonly Dictionary<Int3, int> _deckAt = new();
    private readonly Dictionary<int, int> _agentOn = new();

    // What has happened and not been told yet; saved with everything else.
    private readonly Queue<Told> _events = new();
    private readonly Queue<GivenUp> _failed = new();
    private bool _telling;

    /// <summary>An event on its way to the listeners: first to those of its own kind, then to those of <see cref="Happened"/>.</summary>
    private readonly record struct Told(MoverEventKind Kind, Mover Mover, string? Stop, int AgentId, MoverBlock? Block, bool General);

    internal MoverSim(Simulation sim)
    {
        _sim = sim;
        sim.World.Reloaded += Reset; // the file's own block follows, if it has one
        sim.AgentsRestored += Link;
        sim.World.ChangedNow += NoteBuilt;
        // An entity that calls a lift says so in its data: "mover" and "stop" name where to.
        if (sim.Verbs.Find(new EntityDef(""), CallVerb) == null) sim.Verbs.BuiltIn(CallVerb, WhyNoCall, CallFor);
    }

    /// <summary>Takes charge of the state block, and of one that is waiting for it. Once it is in the simulation, which that needs.</summary>
    internal void Attach() => World.AttachOptionalState(StateKey, StateVersion, w => { if (Used) Save(w); }, Prepare);

    private World World => _sim.World;

    /// <summary>Every mover, in order of id.</summary>
    public IReadOnlyCollection<Mover> All => _movers.Values;
    public int Count => _movers.Count;
    public Mover? Get(int id) => _movers.GetValueOrDefault(id);
    public Mover? Find(string name) => _byName.GetValueOrDefault(name);

    /// <summary>A mover has left a stop: its body is out of the grid.</summary>
    public event Action<Mover, string>? Departed;
    /// <summary>A mover has reached a stop: its body is in the grid.</summary>
    public event Action<Mover, string>? Arrived;
    /// <summary>Something is in a mover's way. Raised once for each thing that holds it up; it goes on by itself when the way is clear.</summary>
    public event Action<Mover, MoverBlock>? Blocked;
    /// <summary>An agent has stepped (or fallen) onto a mover.</summary>
    public event Action<Mover, Agent>? RiderOn;
    /// <summary>An agent is no longer on a mover. Not raised for one that leaves the simulation or is taken out: that is news of its own.</summary>
    public event Action<Mover, Agent>? RiderOff;
    /// <summary>
    /// A mover presses on an agent or an entity that cannot or need not give way: the game
    /// decides what that does to it. It is never moved into the thing; it stays where it
    /// is, and this is raised again every second, until the thing is gone or out of the way.
    /// </summary>
    public event Action<Mover, MoverBlock>? Crushed;
    /// <summary>All of the above in one, with names (<see cref="MoverEvent.Name"/>) for rules written as data.</summary>
    public event Action<MoverEvent>? Happened;
    /// <summary>
    /// An agent whose order led through a mover has given it up on the way, without another order:
    /// where it was going, and why. <see cref="Reason.WaitedTooLong"/>, that there is no way (any more), or <see cref="Reason.Falling"/>.
    /// Of an agent on its way to a job <see cref="Simulation.WorkFailed"/> tells the same.
    /// </summary>
    public event Action<Agent, Int3, Reason>? TripFailed;

    // ---- adding and removing ----

    /// <summary>
    /// Puts a mover into the world, at its starting stop. Null, changing nothing, if there is no
    /// room: a solid, fill, an agent, an entity that blocks movement, a belt or another mover where
    /// its solid cells go, or the floor of another where its own goes. Throws if the spec makes no sense or the name is taken.
    /// </summary>
    public Mover? Add(MoverSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        // A copy of the points: what the caller does to its list later is its own business.
        if (spec.Points != null) spec = spec with { Points = Array.AsReadOnly(spec.Points.ToArray()) };
        spec.Validate(World.Materials);
        if (_byName.ContainsKey(spec.Name)) throw new ArgumentException($"A mover named '{spec.Name}' already exists");

        var origin = spec.Points![spec.Start].Cell;
        var m = new Mover(_nextId, spec) { Running = spec.Running };
        if (InPlaceOfAnother(m, origin) != null) return null;
        foreach (var c in spec.Body.Cells)
        {
            var at = origin + c.Offset;
            if (World.GetSolid(at) != MaterialTable.Air || World.ClaimedByMover(at)) return null;
            if (c.Shape == CellShape.Full && World.GetFill(at).Amt > 0) return null;
            if (World.Entities.BlocksCellMovement(at) || BeltIn(at)) return null;
            foreach (var a in _sim.Agents) if (c.Shape == CellShape.Full && Touches(a, at)) return null;
        }
        if (_nextId == 1) _sim.Falls.Enabled = true; // with the first one; a game may switch it off again
        checked { _nextId++; }
        _movers.Add(m.Id, m);
        _ids.Add(m.Id);
        _byName.Add(m.Name, m);
        _layout++;
        m.Wait = m.WaitAt(m.At);
        World.BeginChange();
        try { PutIntoGrid(m); }
        finally { World.EndChange(); }
        Tell();
        return m;
    }

    /// <summary>
    /// Takes a mover out. At a stop its body can be left behind as ordinary structure
    /// (<paramref name="leaveBody"/>); otherwise the body goes, and what it carried is left
    /// without a floor and falls. Fill it carried is put back into the grid.
    /// </summary>
    public bool Remove(Mover m, bool leaveBody = false)
    {
        if (!Holds(m)) return false;
        World.BeginChange();
        try { TakeAway(m, leaveBody); }
        finally { World.EndChange(); }
        Tell();
        return true;
    }

    private void TakeAway(Mover m, bool leaveBody)
    {
        LetGoOfPushed(m);
        if (m.InGrid)
        {
            NoticeBroken(m);
            if (!leaveBody) TakeOutOfGrid(m, withFill: false);
            else SetDeck(m, false);
        }
        else
        {
            SetClaims(m, claimed: false);
            var o = m.Origin;
            foreach (var (offset, mat, amt) in m.Fill) PutFill(o + offset, mat, amt);
            if (m.Fill.Count > 0) m.Version++;
            m.Fill.Clear();
        }
        foreach (var rider in m.Agents.ToArray()) DropAgent(m, rider.Id);
        m.Entities.Clear();
        m.InGrid = false;
        m.Docking = false;
        m.Running = false;
        m.Velocity = 0;
        m.BlockedBy = null;
        m.Attached.Clear();
        m.BuiltInto.Clear();
        for (int i = 0; i < m.FaceState.Length; i++) if (m.FaceState[i] == Mover.Owned) m.FaceState[i] = Mover.Whole;
        m.Alive = false;
        _sim.HoistsIfAny?.Lose(m);
        _movers.Remove(m.Id);
        _ids.Remove(m.Id);
        _byName.Remove(m.Name);
        _layout++;
    }

    /// <summary>
    /// Fixes an entity to a mover, wherever it is placed now: the door of a cabin, a lamp on its
    /// wall, a lever inside. It then goes where the mover goes and is never in its way. (What
    /// merely stands on the deck rides along without this.) But it needs room as what rides does,
    /// and holds the mover up where there is none. False if the mover is not at a stop, or the
    /// entity is not placed on the mover or right beside its body, or fixed to one already, or on its way with another.
    /// </summary>
    public bool Attach(Mover m, Entity e)
    {
        if (!Holds(m) || !m.InGrid || !e.Alive || World.Entities.Get(e.Id) != e) return false;
        if (e.Placement is not (EntityPlacement.Cells or EntityPlacement.Face) || AttachedTo(e.Id) != null || CarriedByOther(m, e)) return false;
        NoticeBroken(m);
        if (!Beside(m, e, m.Origin)) return false;
        m.Attached.Add(e.Id);
        return true;
    }

    /// <summary>Undoes <see cref="Attach"/>.</summary>
    public bool Detach(Mover m, Entity e)
    {
        if (!Holds(m) || !m.InGrid || !m.Attached.Remove(e.Id)) return false;
        return true;
    }

    /// <summary>Is an entity in the body or on the deck of a mover, or in a cell next to them?</summary>
    private bool Beside(Mover m, Entity e, Int3 o)
    {
        if (!Near(e.Cell - o)) return false;
        bool Part(Int3 k) => m.SolidAt.ContainsKey(k) || m.DeckSet.Contains(k);
        foreach (var c in World.Entities.CellsOf(e))
        {
            var k = c - o;
            if (Part(k)) return true;
            foreach (var d in Directions)
                if (Part(k + d) || m.FaceAt.ContainsKey(FaceRef.Between(k, k + d))) return true;
        }
        return false;
    }

    private Mover? AttachedTo(int entity)
    {
        foreach (var m in _movers.Values) if (m.Attached.Contains(entity)) return m;
        return null;
    }

    private bool Holds(Mover m) => m.Alive && _movers.TryGetValue(m.Id, out var held) && held == m;

    // ---- commands ----

    /// <summary>
    /// Sends (or calls: it is the same) a mover to a stop. One that runs to a schedule comes by
    /// anyway, so nothing changes for it. False if there is no such stop or the mover is stopped.
    /// </summary>
    public bool GoTo(Mover m, string stop)
    {
        if (!Holds(m) || !m.Running || m.Hoist is { ByWeight: true }) return false;
        int i = m.StopIndex(stop);
        if (i < 0) return false;
        GoTo(m, i);
        return true;
    }

    private void GoTo(Mover m, int point)
    {
        if (m.Spec.Schedule != MoverSchedule.OnDemand || m.Hoist is { ByWeight: true }) return;
        if (m.InGrid && m.At == point) return;
        if (m.Requests.Contains(point)) return;
        m.Requests.Add(point);
        m.Retry = 0;
        m.Hoist?.CallOther(m);
    }

    /// <summary>Sets a stopped mover going again.</summary>
    public bool Start(Mover m)
    {
        if (!Holds(m) || m.Running) return false;
        m.Running = true;
        m.Retry = 0;
        return true;
    }

    /// <summary>
    /// Stops a mover at once and where it is, between two stops and between two cells if that
    /// is where it is: what it carries stays on it and nobody can get on or off. It stays
    /// until <see cref="Start"/> or <see cref="Reverse"/>.
    /// </summary>
    public bool Stop(Mover m)
    {
        if (!Holds(m) || !m.Running) return false;
        m.Running = false;
        m.Velocity = 0;
        m.BlockedBy = null;
        return true;
    }

    /// <summary>
    /// Turns a mover round. On the way it goes back to the stop it came from last (one that is
    /// called on demand forgets its other calls); at a stop, one on a schedule sets out the other
    /// way next. It starts from standstill, and runs afterwards even if it was stopped. False
    /// if it is called on demand and at a stop, or hangs on a rope where the weight decides (<see cref="Sim.Hoist.ByWeight"/>).
    /// </summary>
    public bool Reverse(Mover m)
    {
        if (!Holds(m) || m.Hoist is { ByWeight: true }) return false;
        bool onDemand = m.Spec.Schedule == MoverSchedule.OnDemand;
        if (m.InGrid && onDemand) return false;
        // In the middle of a cell what it pushes stays with it until it is on whole cells again:
        // it may be turned round once more before that, and does not look ahead in between.
        if (!m.BetweenCells) LetGoOfPushed(m);
        m.Running = true;
        bool jammed = m.Docking;
        TurnRound(m);
        if (!m.InGrid && onDemand)
        {
            m.Requests.Clear();
            int k = m.Offset > 0 ? m.Toward : m.At;
            if (jammed && m.Next(k, m.Heading) is var back and >= 0) k = back;
            while (!m.Points[k].IsStop) k = m.Next(k, m.Heading);
            m.Requests.Add(k);
            m.Hoist?.CallOther(m);
        }
        Tell();
        return true;
    }

    /// <summary>The other way from here, from standstill, wherever it is; it looks at its way anew.</summary>
    private void TurnRound(Mover m)
    {
        m.Heading = -m.Heading;
        m.Velocity = 0;
        m.Retry = 0;
        m.BlockedBy = null;
        m.CrushWait = 0;
        _sim.TrapsIfAny?.ClosesAnew(m);
        m.Looked = (-1, -1);
        m.Docking = false;
        if (m.InGrid || m.Offset == 0) return;
        long length = m.SegmentLength;
        bool aligned = !m.BetweenCells;
        var before = m.Origin;
        (m.At, m.Toward) = (m.Toward, m.At);
        m.Offset = length - m.Offset;
        // Exactly half way the nearest cell is the one ahead, which is now the other one.
        if (m.Origin != before) Hop(m, m.Origin - before);
        else if (!aligned) Reclaim(m);
    }

    /// <summary>Changes the top speed, in mm/s (1 to <see cref="MoverSpec.MaxSpeed"/>).</summary>
    public void SetSpeed(Mover m, int speed)
    {
        if (speed is < 1 or > MoverSpec.MaxSpeed) throw new ArgumentOutOfRangeException(nameof(speed));
        if (!Holds(m)) return;
        m.Speed = speed;
        m.Velocity = Math.Min(m.Velocity, speed * 60L);
    }

    /// <summary>
    /// A command by names, for triggers and rules written as data: "goto" (with a stop),
    /// "start", "stop", "reverse". False if there is no such mover or it cannot do that now.
    /// </summary>
    public bool Command(string mover, string command, string? stop = null)
    {
        if (Find(mover) is not { } m) return false;
        return command switch
        {
            "goto" or "call" => stop != null && GoTo(m, stop),
            "start" => Start(m),
            "stop" => Stop(m),
            "reverse" => Reverse(m),
            _ => false,
        };
    }

    /// <summary>
    /// The verb for buttons and levers. An entity type that lists it, with the values "mover"
    /// and "stop" on the type or the instance, sends that mover there. Without "stop" the mover
    /// goes to its next stop (from the last back to the first). A game may register its own handler for it,
    /// and set terms for it (<see cref="VerbTerms"/>) as for every verb. What the mover does then is nobody's doing.
    /// </summary>
    public const string CallVerb = "call";

    private static Reason WhyNoCall(Simulation sim, Agent agent, Entity target, Entity? with) =>
        CalledBy(sim, target) is { Mover.Running: true } call && call.Mover.Hoist?.Comes(call.Mover, call.Stop) != false ? Reason.None : Reason.OutOfService;

    private static void CallFor(Simulation sim, Agent agent, Entity target, Entity? with)
    {
        if (CalledBy(sim, target) is { } call) sim.Movers.GoTo(call.Mover, call.Stop);
    }

    private static (Mover Mover, string Stop)? CalledBy(Simulation sim, Entity target)
    {
        if (NamedData.Named(target.Get("mover").AsText, sim.Movers.Find) is not { } m) return null;
        string stop = target.Get("stop").AsText;
        if (stop.Length > 0) return m.StopIndex(stop) >= 0 ? (m, stop) : null;
        for (int k = 1; k <= m.Points.Count; k++)
            if (m.Points[(m.At + k) % m.Points.Count].Stop is { } next) return (m, next);
        return null;
    }

    // ---- reading ----

    /// <summary>The mover an agent is on, at a stop or on the way; null if it stands on firm ground.</summary>
    public Mover? MoverUnder(Agent agent) => 
        _agentOn.TryGetValue(agent.Id, out int id) && Get(id) is { } m && !m.Agents.Exists(t => t.Pushed && t.Id == agent.Id) ? m : null;

    /// <summary>How high the feet of an agent are that a mover on the way carries or pushes along, by the cell it counts as being in. Null for everybody else.</summary>
    internal double? Riding(Agent agent)
    {
        if (!_agentOn.TryGetValue(agent.Id, out int id) || Get(id) is not { InGrid: false } m) return null;
        return DeckFeet(m, agent.Cell) ?? agent.Cell.Y;
    }

    /// <summary>The same for the cell of a deck on the way, where nobody can walk but somebody may ride. Null if it is none.</summary>
    internal double? DeckFeet(Int3 cell) => World.Claims?.OwnerOf(cell) is int id and > 0 && Get(id) is { InGrid: false, Spec.Carries: true } m ? DeckFeet(m, cell) : null;

    private static double? DeckFeet(Mover m, Int3 cell)
    {
        var k = cell - m.Origin;
        return m.DeckSet.Contains(k) ? cell.Y + (m.SlabDeck.Contains(k) ? 0.5 : 0) : null;
    }

    /// <summary>
    /// Where to draw an entity that a mover is carrying or pushing: how far it is, in metres,
    /// from the cells it counts as being in. Zero for everything else.
    /// </summary>
    public (double X, double Y, double Z) EntityOffset(Entity e)
    {
        foreach (var m in _movers.Values)
        {
            if (m.InGrid) continue;
            foreach (var t in m.Entities)
                if (t.Id == e.Id && e.Cell == m.Origin + t.Offset) return m.Displacement;
        }
        return default;
    }

    /// <summary>
    /// Every entity that is not to be drawn in its cells because a mover on its way carries it, has it
    /// fixed to it or pushes it along, with that mover: <see cref="EntityOffset"/> is the mover's
    /// <see cref="Mover.Displacement"/>. For a view, once a frame: the list is emptied first, and
    /// nothing is allocated once it is long enough. In order of the movers' ids, then the entities'.
    /// What falls is not in it: see <see cref="FallSim.ListFalling"/>.
    /// </summary>
    public void ListDisplaced(List<(int EntityId, Mover Mover)> into)
    {
        into.Clear();
        foreach (int id in _ids)
        {
            var m = _movers[id];
            if (m.InGrid) continue;
            foreach (var t in m.Entities)
                if (World.Entities.Get(t.Id) is { } e && e.Cell == m.Origin + t.Offset) into.Add((t.Id, m));
        }
    }

    /// <summary>The mover at a stop of whose body the block in a cell is, or null: the building's, or what somebody has put where a part of it has broken off.</summary>
    internal Mover? OwnerOfBlock(Int3 cell)
    {
        foreach (var m in _movers.Values)
            if (m.InGrid && m.SolidAt.TryGetValue(cell - m.Origin, out int i) && m.Body.Cells[i] is var c && World.GetSolid(cell) == c.Material && World.GetShape(cell) == c.Shape) return m;
        return null;
    }

    /// <summary>The same of a thin wall or floor. One that a mover only shares with the building is the building's.</summary>
    internal Mover? OwnerOfFace(FaceRef f)
    {
        foreach (var m in _movers.Values)
            if (m.InGrid && m.FaceAt.TryGetValue(new FaceRef(f.Cell - m.Origin, f.Axis), out int i) && m.FaceState[i] == Mover.Owned && World.GetFace(f.Cell, f.Axis) == m.Body.Faces[i].Material) return m;
        return null;
    }

    /// <summary>The mover whose body on the way claims a cell, or null.</summary>
    public Mover? MoverIn(Int3 cell) => World.Claims?.OwnerOf(cell) is int id and > 0 ? Get(id) : null;

    /// <summary>
    /// Is a cell taken up by a mover on its way: does its body hold it, or is somebody or
    /// something riding on it there or being carried into it? Nothing is to be built there.
    /// </summary>
    internal bool Sweeps(Int3 cell)
    {
        if (World.Claims == null) return false;
        if (World.ClaimedByMover(cell)) return true;
        foreach (var m in _movers.Values)
        {
            if (m.InGrid || m.Agents.Count + m.Entities.Count == 0) continue;
            var o = m.BaseCell;
            for (int k = 0; k < (m.BetweenCells ? 2 : 1); k++)
            {
                var at = k == 0 ? o : o + m.Direction;
                foreach (var t in m.Agents)
                {
                    var feet = at + t.Offset;
                    int tall = m.SlabDeck.Contains(t.Offset) ? 3 : 2;
                    if (cell.X == feet.X && cell.Z == feet.Z && cell.Y >= feet.Y && cell.Y < feet.Y + tall) return true;
                }
                foreach (var t in m.Entities)
                    if (World.Entities.Get(t.Id) is { } e && World.Entities.CellsOf(e).Contains(cell - at + m.Origin)) return true;
            }
        }
        return false;
    }

    // ---- the step ----

    internal void Step(StepInfo info)
    {
        int loads = World.LoadCount;
        Tell(); // what handlers caused last time, or what a file saved by one still had to tell
        if (loads != World.LoadCount || _movers.Count + _trips.Count + _agentOn.Count == 0) return;
        // The game's terms for a door and its lock rule are asked while an agent looks for its way. If they
        // fail, that agent's trip is over; everybody else's tick goes on, and the exception comes at the end.
        List<Exception>? errors = null;
        World.BeginChange();
        try
        {
            StepOwnTurn(ref errors);
            for (int i = 0; i < info.Elapsed; i++)
            {
                StepTrips(ref errors);
                _anyInsists = false;
                foreach (var m in _movers.Values) // nothing calls out, so they stay the same
                {
                    if (m.Hoist is { } hoist)
                    {
                        if (hoist.First == m) StepHoist(hoist, ref errors); // both ends of the rope at once
                        continue;
                    }
                    _insisted = m.Insists;
                    m.Insists = 0;
                    if (!Resting(m)) StepMover(m);
                    if (m.Insists > 0) _anyInsists = true;
                    else KeepNothingClear(m);
                }
                TrackAgents();
            }
        }
        finally
        {
            try { World.EndChange(); }
            catch (Exception e) when (errors != null) { World.Note(e, ref errors); }
        }
        // If a handler has loaded a file, what is here now was not in this tick, and has nothing to tell.
        try { if (loads == World.LoadCount) Tell(); }
        catch (Exception e) when (errors != null) { World.Note(e, ref errors); }
        World.Throw(errors);
    }

    /// <summary>At a stop with nothing to do: called on demand and nobody calls, or stopped.</summary>
    private static bool Resting(Mover m) =>
        m.InGrid && m.Wait == 0 && (!m.Running || (m.Spec.Schedule == MoverSchedule.OnDemand && m.Requests.Count == 0));

    /// <summary>Notices who has stepped on or off a mover standing at a stop.</summary>
    private void TrackAgents()
    {
        if (_deckAt.Count == 0 && _agentOn.Count == 0) return;
        var agents = _sim.Agents;
        for (int i = 0; i < agents.Count; i++)
        {
            var a = agents[i];
            if (a.TakenOut || a.OffTheGround) continue;
            _agentOn.TryGetValue(a.Id, out int was);
            if (was != 0 && _movers.TryGetValue(was, out var on) && !on.InGrid) continue; // on the way: see Carry
            int now = _deckAt.GetValueOrDefault(a.Cell);
            if (now != 0 && _sim.FallingIfAny?.IsFalling(a) == true) now = 0;
            if (now != was)
            {
                if (was != 0) DropAgent(Get(was), a.Id);
                if (now != 0) SeatAgent(_movers[now], a, a.Cell - _movers[now].Origin);
            }
            else if (now != 0) Reseat(_movers[now], a);
        }
        // Agents that are not in the simulation any more.
        if (_agentOn.Count == 0) return;
        List<int>? gone = null;
        foreach (int id in _agentOn.Keys)
            if (_sim.MoverAgent(id) == null) (gone ??= new()).Add(id);
        if (gone == null) return;
        gone.Sort();
        foreach (int id in gone) DropAgent(Get(_agentOn[id]), id);
    }

    private static void Reseat(Mover m, Agent a)
    {
        var offset = a.Cell - m.Origin;
        for (int i = 0; i < m.Agents.Count; i++)
            if (m.Agents[i].Id == a.Id)
            {
                if (m.Agents[i].Offset != offset) m.Agents[i] = m.Agents[i] with { Offset = offset };
                return;
            }
    }

    internal void SeatAgent(Mover m, Agent a, Int3 offset)
    {
        int at = m.Agents.Count;
        while (at > 0 && m.Agents[at - 1].Id > a.Id) at--;
        m.Agents.Insert(at, new Mover.Thing { Id = a.Id, Offset = offset });
        _agentOn[a.Id] = m.Id;
        Note(m, MoverEventKind.RiderOn, agent: a.Id);
    }

    private void DropAgent(Mover? m, int id)
    {
        _agentOn.Remove(id);
        if (m == null) return;
        m.Agents.RemoveAll(t => t.Id == id);
        NoteRoom(m);
        if (_sim.MoverAgent(id) != null) Note(m, MoverEventKind.RiderOff, agent: id);
    }

    /// <summary>
    /// The agent leaves the simulation, or is taken out for a while: not on a mover, not in the
    /// way of one, not on a trip. <see cref="RiderOff"/> is not raised: that it is gone is news of its own.
    /// </summary>
    internal void Leave(Agent agent)
    {
        Forget(agent);
        if (!_agentOn.Remove(agent.Id, out int on) || Get(on) is not { } m) return;
        m.Agents.RemoveAll(t => t.Id == agent.Id);
        NoteRoom(m);
    }

    private void Note(Mover m, MoverEventKind kind, string? stop = null, int agent = -1, MoverBlock? block = null)
    {
        if (_sim.TrapsIfAny is { } traps)
        {
            if (kind is MoverEventKind.Departed or MoverEventKind.Arrived) traps.ClosesAnew(m);
            else if (kind == MoverEventKind.Crushed && !traps.PressesFirst(m, block!.Value)) return;
        }
        var e = new Told(kind, m, stop, agent, block, General: false);
        _events.Enqueue(e);
        _events.Enqueue(e with { General = true });
    }

    /// <summary>
    /// Tells the world and the listeners what has happened. Everything is in place by now, and
    /// a handler may do as it likes: command, add and remove movers, save, load, throw. What it
    /// causes is told in the next round, at the latest in the next tick, so handlers that set each
    /// other off never keep one round going for ever. Every item leaves its queue just before it
    /// is told, and what is left is saved.
    /// </summary>
    internal void Tell()
    {
        if (_telling || !World.IsWhole) return; // in the middle of somebody else's change: in the next tick
        _telling = true;
        using var telling = World.Telling();
        try
        {
            int loads = World.LoadCount, events = _events.Count, failed = _failed.Count;
            if (!_sim.TellEndedJobs()) return;
            for (; events > 0 && loads == World.LoadCount; events--) Raise(_events.Dequeue());
            for (; failed > 0 && loads == World.LoadCount; failed--)
            {
                var f = _failed.Dequeue();
                if (_sim.MoverAgent(f.Agent) is not { } agent) continue;
                if (!f.ForWork) TripFailed?.Invoke(agent, f.Goal, f.Why);
                else if (f.Job != null && agent.Work == f.Job) _sim.FailWorkOnTheWay(agent, f.Why);
            }
        }
        finally { _telling = false; }
    }

    private void Raise(Told t)
    {
        // Whom it is about may be gone by the time it is told.
        int id = t.AgentId >= 0 ? t.AgentId : t.Block?.AgentId ?? -1;
        var agent = id >= 0 ? _sim.MoverAgent(id) : null;
        var entity = t.Block is { EntityId: >= 0 } b ? World.Entities.Get(b.EntityId) : null;
        if (t.Kind is MoverEventKind.RiderOn or MoverEventKind.RiderOff && agent == null) return;
        if (t.General) { Happened?.Invoke(new MoverEvent(t.Kind, t.Mover, t.Stop, agent, entity, t.Block)); return; }
        switch (t.Kind)
        {
            case MoverEventKind.Departed: Departed?.Invoke(t.Mover, t.Stop!); break;
            case MoverEventKind.Arrived: Arrived?.Invoke(t.Mover, t.Stop!); break;
            case MoverEventKind.Blocked: Blocked?.Invoke(t.Mover, t.Block!.Value); break;
            case MoverEventKind.RiderOn: RiderOn?.Invoke(t.Mover, agent!); break;
            case MoverEventKind.RiderOff: RiderOff?.Invoke(t.Mover, agent!); break;
            default: Crushed?.Invoke(t.Mover, t.Block!.Value); break;
        }
    }

    private static bool Touches(Agent a, Int3 cell) => Sweep.Of(a).Contains(cell);
}
