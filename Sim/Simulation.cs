namespace Sim;

/// <summary>A character in the world. Moves continuously but always belongs to one cell.</summary>
public sealed class Agent
{
    internal List<Int3>? Path;
    internal int Next;

    /// <summary>
    /// Unique within its simulation, never reused, kept across save and load. Ids go up in the
    /// order agents are spawned; once one has left they are no longer positions in <see cref="Simulation.Agents"/>.
    /// </summary>
    public required int Id { get; init; }

    /// <summary>The agent has left the simulation for good (<see cref="Simulation.Despawn"/>, or a load that does not know it). It accepts no orders and nothing can be handed to it.</summary>
    public bool Gone { get; internal set; }
    /// <summary>
    /// Taken out for the time being (<see cref="Simulation.TakeOut"/>): still there, with what it
    /// carries, but it does nothing, gets no turns, holds no cell and is nobody's enemy.
    /// </summary>
    public bool TakenOut { get; internal set; }
    /// <summary>In the simulation and able to act.</summary>
    internal bool Present => !Gone && !TakenOut;

    /// <summary>The agent's name. Loading a save brings the name of the file.</summary>
    public required string Name { get => _name; init => _name = value; }
    internal string _name = "";

    /// <summary>Walking speed on clear ground, metres per second; 0 stands still.</summary>
    public float Speed
    {
        get => _speed;
        // What is not a number would make a save that does not load, and so would walking backwards away from the path.
        set => _speed = float.IsFinite(value) && value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "Speed must be a finite number, 0 or more");
    }
    private float _speed = 3.2f;

    /// <summary>The cell the agent currently counts as standing in.</summary>
    public Int3 Cell
    {
        get => _cell;
        internal set
        {
            if (_cell == value) return;
            _cell = value;
            Lamps?.MoveTo(value); // so that what it carries lights the place it is in, whoever moved it
        }
    }
    private Int3 _cell;
    /// <summary>The lights in the simulation's map that go where the agent goes; null while it never carried one.</summary>
    internal CarriedLamps? Lamps;
    /// <summary>What is different about its body; null for somebody ordinary.</summary>
    internal Spirit? Spirit;
    /// <summary>What it passes through, who sees it and what it is bound to, if it is not as others are; see <see cref="SpiritSim.SetBody"/>.</summary>
    public AgentBody? Body => Spirit?.Body;
    /// <summary>Does it make itself felt where it goes: with footsteps, prints, its weight on a plate? Everybody does but a body that is <see cref="AgentBody.Traceless"/>.</summary>
    public bool LeavesTraces => Spirit is not { Body.Traceless: true };
    /// <summary>Is it in the way of others who want its cell?</summary>
    internal bool InTheWay => !TakenOut && Spirit is not { Body.Things: true };
    /// <summary>It needs no ground: it does not fall, no lift carries it, and it takes none.</summary>
    internal bool OffTheGround => Spirit is { Body.Floats: true };
    public double X { get; internal set; }
    public double Y { get; internal set; }
    public double Z { get; internal set; }
    /// <summary>Heading in radians around the Y axis; 0 faces +Z.</summary>
    public double Facing { get; internal set; }
    /// <summary>What it has been told to look at (<see cref="Simulation.OrderLook"/>); null if walking and work turn it as they come.</summary>
    public LookTarget? Look { get; internal set; }
    /// <summary>It goes on looking there while it walks.</summary>
    public bool HoldsLook { get; internal set; }
    /// <summary>It has stood still since it was told to look there: setting out ends that.</summary>
    internal bool LookBegun;

    public Int3? Goal { get; internal set; }
    public bool Moving => Path != null;
    /// <summary>On its way, but standing for the moment until an ally ahead has made room; see <see cref="Simulation.AllySpacing"/>.</summary>
    public bool Waiting => Held > 0;
    /// <summary>For how many ticks it has been waiting so. While more than 0 it stands in the middle of <see cref="Cell"/>, and the step to the next cell of its path has not begun.</summary>
    internal int Held;
    /// <summary>
    /// Set while the game is asked whether the agent may go through a door that is still shut, if it
    /// stands in the middle of <see cref="Cell"/>: as with <see cref="Held"/> the step has not
    /// begun. An order given then starts from this cell and not from behind the door. Not saved.
    /// </summary>
    internal bool AtDoor;
    /// <summary>Is it about to go from one cell to another, whoever told it to?</summary>
    internal bool SetsOut(Int3 from, Int3 to) => Present && Cell == from && Path is { } path && path[Next] == to;

    /// <summary>How much one scoop of the shovel moves, in 1/255 of a cell.</summary>
    public int ShovelSize { get; set; } = 90;
    /// <summary>Seconds per scoop.</summary>
    public double ShovelSeconds { get; set; } = 0.5;

    /// <summary>The cell being shovelled, if any. The agent walks next to it first.</summary>
    public Int3? ShovelTarget => Work is { Name: JobNames.Shovel } job ? job.Target.Cell : null;
    /// <summary>The job the agent is walking to or carrying out: shovelling, an interaction, one of the game's own. See <see cref="JobDef"/>.</summary>
    public WorkOrder? Job => Work;
    /// <summary>
    /// Where the effect of what the agent is doing will land, known from the moment it begins:
    /// for shovelling the cell the scoop is going to come down in. Null while it is not at work, or if the job has no such place. See <see cref="JobDef.Effect"/>.
    /// </summary>
    public Int3? EffectCell => Work?.EffectCell;
    internal WorkOrder? Work;
    internal double WorkTimer;
    public bool Shovelling => ShovelTarget != null && Working;

    /// <summary>At its place of work and busy with it (not walking there any more, nor waiting for a lift or riding on one).</summary>
    public bool Working => Work is { Away: false } && !Moving;
    /// <summary>The entity the agent was ordered to interact with, if any, and with which verb.</summary>
    public Entity? InteractTarget => Work is { Name: JobNames.Interact } job ? job.Target.Entity : null;
    public string? InteractVerb => Work is { Name: JobNames.Interact } job ? job.Data.AsText : null;

    /// <summary>How many things the agent can carry in hand.</summary>
    public int CarrySlots { get; set; } = 8;
    /// <summary>Total weight the agent can carry.</summary>
    public double CarryCapacity { get; set; } = 30;

    /// <summary>Set to false by game rules (e.g. no energy left) to make the agent refuse and stop work.</summary>
    public bool CanWork { get; set; } = true;

    /// <summary>Action points the agent gets at the start of each turn-based round. See <see cref="Nav.StepPoints"/> for what a step costs.</summary>
    public int MaxActionPoints { get; set; } = 12;
    /// <summary>Action points left this round. Only spent in turn-based mode.</summary>
    public int ActionPoints { get; internal set; } = 12;
    /// <summary>Turn order: higher acts earlier in a round; ties go to the agent created first.</summary>
    public int Initiative { get; set; }
    /// <summary>
    /// Whether the agent gets turns in turn-based mode. Everybody does unless the game says
    /// otherwise: see <see cref="Simulation.EnterTurnMode(Func{Agent, bool})"/>,
    /// <see cref="Simulation.JoinTurns"/> and <see cref="Simulation.LeaveTurns"/>.
    /// </summary>
    public bool TakesTurns { get; internal set; } = true;
    /// <summary>The last round in which it had a turn; 0 for none since turn-based mode began.</summary>
    internal int LastTurnRound;

    /// <summary>
    /// Added to a fill material's wade limit for this agent, in 1/255 of a cell (boots).
    /// Lets it walk through snow or water too deep for others; it is no faster there, and
    /// a cell that is full to the top stays closed. See <see cref="Nav.IsStandable"/>.
    /// </summary>
    public int WadeBonus { get; set; }

    /// <summary>Action points to enter each cell of <see cref="Path"/>, fixed when a turn-based order was given.</summary>
    internal List<int>? StepCosts;

    /// <summary>
    /// In turns: where the order leads that this path belongs to, which may be farther than the points reach (<see cref="Goal"/> is the end of the
    /// path). Null if it has been stopped, is no order to move, or there are no movers: only they ask for it, and save it.
    /// </summary>
    internal Int3? SentTo;

    /// <summary>
    /// Puts the agent on a path, at a position in it, or on none. The only way the simulation
    /// changes these three: what the steps cost belongs to one path and must not outlive it (a
    /// save in which they do not match is refused).
    /// </summary>
    internal void Walk(List<Int3>? path, int next = 0, List<int>? costs = null)
    {
        Path = path;
        Next = path == null ? 0 : next;
        ThinksAgain = false;
        if (InLeap is { } leap && (path == null || path[next] != leap.To)) InLeap = null;
        // (Turned round in the middle of a ladder it is on it all the same.)
        if (InClimb is { } climb) InClimb = path == null ? null : path[next] == climb.To ? climb : path[next] == climb.From ? new(climb.To, climb.From) : null;
        StepCosts = path == null ? null : costs;
        SentTo = null;
    }

    /// <summary>Shortens the path: the position <paramref name="end"/> is the last.</summary>
    internal void CutAfter(int end)
    {
        Path!.RemoveRange(end + 1, Path.Count - end - 1);
        StepCosts?.RemoveRange(end + 1, StepCosts.Count - end - 1);
        Goal = Path[^1];
    }

    /// <summary>What ways cost has changed since it set out: on its next cell it looks for the best one again (<see cref="Simulation.WayCostsChanged"/>).</summary>
    internal bool ThinksAgain;

    /// <summary>
    /// How it leaps over a cell it cannot walk through, or had better not: null, the default, for not at all. A way then
    /// may lead from a cell to one two cells further, up or down a stair as well: <see cref="Nav.CanLeap"/>. Saved.
    /// </summary>
    public LeapRules? Leap { get; set; }
    /// <summary>The leap it is in the middle of, if it is.</summary>
    public LeapInProgress? InLeap { get; internal set; }
    /// <summary>Does it use ladders and steep stairs (<see cref="EntityDef.Climb"/>)? Everybody does unless the game says otherwise: a dog, somebody hurt. Saved.</summary>
    public bool CanClimb { get; set; } = true;
    /// <summary>
    /// How it gets through places only one cell high (<see cref="Nav.IsCrawlway"/>), on hands and knees: what a cell costs, and the most it may have with it. Null, the default: not at all, they
    /// are walls to it. Saved. <see cref="ClimbRules.Crawling"/> is a good one for people. Nobody goes there to stand about, but one works there.
    /// </summary>
    public ClimbRules? Crawl
    {
        get => _crawl;
        set
        {
            _crawl = value;
            Lamps?.MoveTo(_cell); // its head may be elsewhere now
        }
    }
    private ClimbRules? _crawl;
    /// <summary>The step on a ladder or steep stairs it is in the middle of, if it is. For a view: which way it faces the ladder is <see cref="Facing"/>.</summary>
    public ClimbInProgress? InClimb { get; internal set; }

    /// <summary>What it is taken to carry besides, while a way is looked for that it could take with that.</summary>
    internal (EntityDef Good, int Count)? Burden;

    /// <summary>Its next step is a leap that has not begun, and has not been paid for: it can still think better of it.</summary>
    internal bool Poised => Leap != null && InLeap == null && StepCosts == null && Path is { } path && Nav.IsLeap(Cell, path[Next]);

    /// <summary>Drops everything after the step in progress, at no cost.</summary>
    internal void FinishStep()
    {
        if (Path == null) return;
        Walk(new List<Int3> { Path[Next] });
        Goal = Path[0];
    }

    /// <summary>The current path is a free adjustment (finishing a step, making room), not paid for with action points.</summary>
    internal bool FreeMove;

    /// <summary>How many cells away a scoop can be thrown, 1 to <see cref="Simulation.MaxThrowReach"/>.</summary>
    public int ThrowReach { get; set; } = 2;

    /// <summary>The faction the agent belongs to (see <see cref="Ai.Factions"/>); 0 is the player's.</summary>
    public int Team { get; set; }
    /// <summary>How far the agent's footsteps carry, in metres of sound reach; 0 walks silently. Only heard where NPCs are enabled.</summary>
    public double FootstepLoudness { get; set; } = 5;

    /// <summary>
    /// How easily the agent is seen, as a factor on how noticeable it is to anybody: 1 as anybody,
    /// 0.5 half as fast, 0 not at all. One part of <see cref="Simulation.VisibilityOf"/>; the
    /// others are its gait and what it carries. The game's to set (a skill, a costume, a potion).
    /// </summary>
    public double Visibility { get => _visibility; set => _visibility = Factor(value, nameof(Visibility)); }
    /// <summary>
    /// How loud the agent is in all it does, as a factor on its footsteps and on what is made with
    /// <see cref="Simulation.MakeNoise"/>: 1 as anybody, 0 not to be heard. One part of
    /// <see cref="Simulation.LoudnessOf"/>, the other is what it carries. The game's to set (soft shoes, a limp).
    /// </summary>
    public double Loudness { get => _loudness; set => _loudness = Factor(value, nameof(Loudness)); }
    private double _visibility = 1, _loudness = 1;

    /// <summary>A factor that can be reckoned with, and saved: a number, not endless, not below 0.</summary>
    internal static bool IsFactor(double value) => value >= 0 && double.IsFinite(value);
    internal static double Factor(double value, string what) =>
        IsFactor(value) ? value : throw new ArgumentOutOfRangeException(what, value, "Must be a finite number, not below 0");
}

/// <summary>One fill material falling from the sky.</summary>
public sealed class Precipitation(string material)
{
    /// <summary>Name of the fill material, as in the world's material table.</summary>
    public string Material { get; } = material;
    /// <summary>How many columns of the weather area are hit on each material step. 0 turns it off.</summary>
    public int Rate { get; set; }
    /// <summary>Amount added to a column per hit, in 1/255 of a cell.</summary>
    public int PerHit { get; set; } = 8;
}

/// <summary>The world plus everything that acts in it, advanced in fixed ticks.</summary>
public sealed partial class Simulation
{
    public const double TickSeconds = 1.0 / 60.0;
    /// <summary>Snow, sand and water move once every this many ticks (10 times a second).</summary>
    public const int MaterialInterval = 6;
    /// <summary>The farthest any tool can throw, in cells.</summary>
    public const int MaxThrowReach = 6;
    /// <summary>How much higher a pile may be, per cell of extra distance, and still be the preferred place to throw onto.</summary>
    public const int FarThrowBonus = 250;

    private readonly List<Agent> _agents = new();

    private const ulong RandomSeed = 0x9E3779B97F4A7C15;
    private ulong _random = RandomSeed;

    public Simulation(World world)
    {
        World = world;
        Materials = new MaterialSim(world);
        if (!Materials.RestoredFromSave) Materials.WakeAll();
        Air = new Atmosphere(world, Materials);
        Fire = CreateFire();
        GasFire = CreateGasFire();
        Ice = CreateIce();
        // A file fully says what state the world is in: what it does not hold starts afresh,
        // rather than carrying on from whatever was running before the load.
        world.Reloaded += () =>
        {
            Tick = 0;
            Time = 0;
            ActionTicks = 0;
            _random = RandomSeed;
            _ambientRate = (1, 1);
            _endedJobs.Clear();
            _owed = null;
            // If the file holds agents, its block replaces those here once everybody has been told.
            if (!world.IsLoadingState(AgentStateKey)) ClearAgents();
        };
        Verbs.DoorTermsSet = () => world.Entities.PassageTerms = PassagePoints;
        WatchEntityEffects();
        WatchRolling();
        WatchTraps();
        world.AttachState(AgentStateKey, AgentStateVersion, SaveAgents, ReadAgents);
        AttachEndedJobs();
        AttachWays();
        AttachLooks();
        AttachLeaps();
        AttachClimbs();
        AttachCrawls();
        WatchBlocksThatReferToEachOther();
        WatchOnDemandSystems();
        // An order that names an entity dies with the entity, as part of the same change; its agent's
        // failure is told with the entity's end (see CancelOrdersFor).
        world.Entities.Now += (what, e, _) => { if (what == World.Event.Removed) CancelOrdersFor(e); };
        world.Entities.Removed += TellCancelled;
        world.Reloaded += _cancelled.Clear;
        // The clock and the random source, so weather after loading falls as it would have.
        world.AttachState("simulation", 4,
            w =>
            {
                w.Write(Tick); w.Write(ActionTicks); w.Write(_random); w.Write(_ambientRate.Num); w.Write(_ambientRate.Den); w.Write(Time);
                w.Write(_owed != null);
                if (_owed is { } owed) { w.Write(owed.After); w.Write(owed.Order); }
            },
            (r, version) =>
            {
                long tick = r.ReadInt64(), actionTicks = r.ReadInt64();
                ulong random = r.ReadUInt64();
                var rate = version >= 2 ? (r.ReadInt32(), r.ReadInt32()) : (1, 1); // before the rate existed it was 1
                long time = version >= 3 ? r.ReadInt64() : Math.Max(0, tick); // before it was kept, the nearest there is
                (string, int)? owed = version >= 4 && ReadFlag(r, "whether systems still have to run") ? (r.ReadString(), r.ReadInt32()) : null;
                if (time < 0) throw new InvalidDataException("Simulation state is damaged");
                if (random == 0 || rate.Item1 < 0 || rate.Item2 <= 0) throw new InvalidDataException("Simulation state is damaged");
                // A rate written before there were limits is kept as it is where it fits them,
                // so that such a save carries on exactly; one beyond them is brought within.
                if (rate.Item1 > MaxAmbientRatePart || rate.Item2 > MaxAmbientRatePart) rate = NormaliseRate(rate.Item1, rate.Item2);
                return () => { Tick = tick; Time = time; ActionTicks = actionTicks; _random = random; _ambientRate = rate; _owed = owed; };
            });
    }

    public World World { get; }
    public MaterialSim Materials { get; }
    /// <summary>Temperature and gas; stepped together with <see cref="Materials"/>.</summary>
    public Atmosphere Air { get; }

    /// <summary>
    /// What is falling from the sky onto <see cref="WeatherArea"/>: any number of fill
    /// materials at once (snow, rain, ash, sand), in the order they were added.
    /// </summary>
    public List<Precipitation> Weather { get; } = new();

    /// <summary>The entry of <see cref="Weather"/> for a material, added on first use.</summary>
    public Precipitation Falling(string material)
    {
        foreach (var p in Weather)
            if (p.Material == material) return p;
        var added = new Precipitation(material);
        Weather.Add(added);
        return added;
    }

    /// <summary>Shorthand for <c>Falling("snow").Rate</c>.</summary>
    public int Snowfall
    {
        get => Falling("snow").Rate;
        set => Falling("snow").Rate = value;
    }
    /// <summary>Shorthand for <c>Falling("snow").PerHit</c>.</summary>
    public int SnowPerHit
    {
        get => Falling("snow").PerHit;
        set => Falling("snow").PerHit = value;
    }
    /// <summary>
    /// How many columns of <see cref="WeatherArea"/> the ambient temperature acts on per material
    /// step when it is warm enough to melt (or evaporate) a fill material: snow under the open
    /// sky thaws by itself. Each hit melts as much as the whole area's share of time, so the
    /// number sets how fine-grained the thaw is, not how fast. 0 turns it off.
    /// </summary>
    public int ThawColumns { get; set; } = 32;

    /// <summary>
    /// How fast the weather melts and evaporates, as a fraction of the materials' own rates:
    /// (1, 3) is a third as fast, (4, 1) four times, (0, 1) not at all. It is applied exactly;
    /// however small, whole units melt at the right average with nothing lost to rounding.
    /// Only what the open sky does is scaled. Snow by a fire melts by the heat it gets, as ever.
    /// Saved with the world.
    ///
    /// The rate is kept in lowest terms, so (2, 6) reads back as (1, 3) and no rate as (0, 1),
    /// with neither part above <see cref="MaxAmbientRatePart"/>: a fraction finer than that is
    /// rounded to the nearest that fits, which makes anything above a million times a million
    /// times and anything below about a millionth nothing. A negative numerator or a
    /// denominator below 1 is refused.
    /// </summary>
    public (int Num, int Den) AmbientRate
    {
        get => _ambientRate;
        set
        {
            if (value.Num < 0 || value.Den <= 0) throw new ArgumentOutOfRangeException(nameof(value));
            _ambientRate = NormaliseRate(value.Num, value.Den);
        }
    }
    private (int Num, int Den) _ambientRate = (1, 1);

    /// <summary>Largest numerator and denominator of <see cref="AmbientRate"/>.</summary>
    public const int MaxAmbientRatePart = 1_000_000;

    private static (int Num, int Den) NormaliseRate(long num, long den)
    {
        if (num == 0) return (0, 1);
        long g = Gcd(num, den);
        num /= g;
        den /= g;
        long largest = Math.Max(num, den);
        if (largest > MaxAmbientRatePart)
        {
            // Scale both so the larger part is the limit, rounding to nearest.
            num = (num * MaxAmbientRatePart + largest / 2) / largest;
            den = Math.Max(1, (den * MaxAmbientRatePart + largest / 2) / largest);
            if (num == 0) return (0, 1);
            g = Gcd(num, den);
            num /= g;
            den /= g;
        }
        return ((int)num, (int)den);
    }

    private static long Gcd(long a, long b)
    {
        while (b != 0) (a, b) = (b, a % b);
        return a;
    }
    /// <summary>The columns weather falls on, inclusive, and the height it falls from.</summary>
    public (int MinX, int MinZ, int MaxX, int MaxZ, int TopY) WeatherArea { get; set; }
    /// <summary>Every agent in the simulation, those taken out included, in order of id. Look one up with <see cref="AgentById"/>, not by position.</summary>
    public IReadOnlyList<Agent> Agents => _agents;
    /// <summary>Calls of <see cref="Step"/> so far, also while nothing moves in turn-based mode.</summary>
    public long Tick { get; private set; }
    /// <summary>
    /// Simulated time so far, in ticks: every tick in real time, in turn-based mode the ticks
    /// during which somebody acted and the time the world settled between rounds. This is the
    /// one clock for anything that takes time in the world; it never runs while a player thinks.
    /// Systems are given their share of it as <see cref="StepInfo.Elapsed"/>.
    /// </summary>
    public long Time { get; private set; }

    /// <summary>Raised after each scoop of a shovel, with the amount moved. Fires for every agent, NPCs included.</summary>
    public event Action<Agent, int>? Scooped;
    /// <summary>Raised after each scoop of a shovel, before <see cref="Scooped"/>, with all there is to know about it: what, how much, from where, and where it landed.</summary>
    public event Action<Scoop>? ScoopLanded;

    /// <summary>Puts an agent on a cell at once, dropping whatever it was doing.</summary>
    public void Teleport(Agent agent, Int3 cell)
    {
        if (agent.Gone) return;
        agent.Walk(null);
        agent.Held = 0;
        agent.Goal = null;
        _movers?.Forget(agent);
        _falling?.Forget(agent);
        Place(agent, cell);
        FailWork(agent, Reason.Cancelled);
    }

    private void Place(Agent agent, Int3 cell)
    {
        agent.Cell = cell;
        agent.X = cell.X + 0.5;
        agent.Y = Nav.FeetHeight(World, cell);
        agent.Z = cell.Z + 0.5;
    }

    /// <summary>
    /// Sends one agent to a cell, ending what it was doing. Refused, leaving it as it was, if there is no route.
    /// <paramref name="maxExpanded"/> limits how many cells the real-time search may look at
    /// before giving up; turn-based orders are not affected by it.
    /// </summary>
    public OrderResult OrderMove(Agent agent, Int3 goal, int maxExpanded = 20000)
    {
        var result = MoveQuietly(agent, goal, maxExpanded, out var before);
        TellFailed(agent, before, Reason.Replaced);
        return result;
    }

    /// <summary>As <see cref="OrderMove"/>, but leaves it to the caller to tell about the job this ends.</summary>
    private OrderResult MoveQuietly(Agent agent, Int3 goal, int maxExpanded, out WorkOrder? before)
    {
        before = null;
        if (!agent.Present) return Reason.AgentAway;
        if (_falling?.IsFalling(agent) == true) return Reason.Falling;
        if (InTurns(agent)) return OrderMoveTurn(agent, goal, out before);
        // Where there are lifts to ride, the way may lead through them (Sim/Movers/MoverSim.Trips.cs).
        if (_movers?.Order(agent, goal, maxExpanded) is { } ordered)
        {
            if (ordered) before = TakeWork(agent, Reason.Replaced);
            return ordered;
        }
        var standing = StandingOf(agent);
        var path = Nav.FindPath(World, standing.Start, goal, maxExpanded, wadeBonus: agent.WadeBonus, mover: agent);
        var why = After(agent, standing, path == null ? Reason.Unreachable : Reason.None);
        if (!why.IsNone) return why;
        _movers?.Forget(agent);
        Follow(agent, path!);
        before = TakeWork(agent, Reason.Replaced);
        return OrderResult.Ok;
    }

    /// <summary>An agent between two cells finishes its current step first, so routes start from there.</summary>
    internal static Int3 RouteStart(Agent agent) => agent.Path != null && !agent.Waiting && !agent.AtDoor && !agent.Poised ? agent.Path[agent.Next] : agent.Cell;

    private static void Follow(Agent agent, List<Int3> path)
    {
        agent.Goal = path[^1];
        // One that is waiting stands in a cell. It goes on counting, or an order repeated often would keep it there.
        bool inStep = agent.Path != null && !agent.Waiting && !agent.AtDoor && !agent.Poised;
        if (path.Count < 2) agent.Held = 0;
        if (inStep) agent.Walk(path, 0);
        else if (path.Count > 1) agent.Walk(path, 1);
        else agent.Walk(null);
    }

    private static readonly (int Dx, int Dz)[] Around = { (1, 0), (-1, 0), (0, 1), (0, -1) };

    /// <summary>
    /// Tells an agent to clear the snow or sand out of a cell: walk to the nearest spot
    /// beside it, then throw it scoop by scoop to one side. Refused if the
    /// cell holds nothing to shovel or no spot beside it can be reached.
    /// </summary>
    public OrderResult OrderShovel(Agent agent, Int3 target) => OrderWork(agent, JobNames.Shovel, target);

    /// <summary>
    /// Where a scoop out of the cell being cleared is to land. Away from it: sideways, as far out as
    /// <paramref name="reach"/> allows unless the pile there is much higher than one
    /// nearer by, so that it does not slide back into the hole. Failing that, straight ahead.
    /// A column <paramref name="chosen"/> before is kept for as long as it can take the scoop,
    /// even if another has become better: the digger has turned that way. Its height follows
    /// the pile. Null if there is nowhere to put it.
    ///
    /// A column that <paramref name="unwelcome"/> names — one somebody else is clearing, or one
    /// the digger itself still has to clear — is only thrown onto when there is no other
    /// landing; and before it comes to that the scoop goes over the digger's shoulder, behind
    /// it, which is the way out of a wide field where sideways and ahead is all work to do.
    /// </summary>
    private Int3? AimScoop(Int3 from, Int3 thrower, ushort mat, int amount, int reach, Int3? chosen, Func<Int3, bool>? unwelcome = null)
    {
        int dx = from.X - thrower.X, dz = from.Z - thrower.Z;
        reach = Math.Clamp(reach, 1, MaxThrowReach);
        Span<(Int3 Cell, int Score)> spots = stackalloc (Int3, int)[2 * MaxThrowReach];

        Int3? In(Int3 column) => Materials.LandingOf(column.X, column.Z, ThrowTop(from, thrower, column), mat, amount);

        if (chosen is { } kept)
        {
            long r = Math.Abs((long)kept.X - from.X) + Math.Abs((long)kept.Z - from.Z); // (it may come from a damaged file)
            foreach (var (sx, sz) in stackalloc[] { (dz, dx), (-dz, -dx), (dx, dz) })
                if (r >= 1 && r <= reach && kept.X == from.X + sx * r && kept.Z == from.Z + sz * r
                    && Landing(from, sx, sz, (int)r) is { } column && In(column) is { } still)
                    return still;
        }

        // Sideways first, then ahead; within each, lowest pile first. Where some columns are
        // unwelcome: first all that without them, then behind the digger, then as if none were.
        bool refused = false;
        for (int round = 0; round < 2; round++)
        {
            for (int pass = 0; pass < (round == 0 ? 3 : 2); pass++)
            {
                if (pass == 2 && !refused) break; // over the shoulder only when the usual ways are all unwelcome
                int count = 0;
                for (int r = 1; r <= reach; r++)
                {
                    if (pass == 0)
                    {
                        Consider(spots, ref count, from, dz, dx, r);
                        Consider(spots, ref count, from, -dz, -dx, r);
                    }
                    else if (pass == 1) Consider(spots, ref count, from, dx, dz, r);
                    else if (r >= 2) Consider(spots, ref count, from, -dx, -dz, r); // (one back is where the digger stands)
                }
                // Insertion sort: tiny, and stable so equal spots keep a fixed order.
                for (int i = 1; i < count; i++)
                    for (int j = i; j > 0 && spots[j].Score < spots[j - 1].Score; j--)
                        (spots[j], spots[j - 1]) = (spots[j - 1], spots[j]);

                for (int i = 0; i < count; i++)
                {
                    if (round == 0 && unwelcome != null && unwelcome(spots[i].Cell))
                    {
                        refused = true;
                        continue;
                    }
                    // A scoop can be heaved onto a bank up to two cells above where it was dug,
                    // but never through a ceiling onto the floor above.
                    if (In(spots[i].Cell) is { } landing) return landing;
                }
            }
            if (!refused) break;
        }
        return null;
    }

    /// <summary>The landing cell of the scoop an agent is taking, or null if it holds nothing or cannot be put anywhere.</summary>
    private Int3? AimScoop(Agent agent, WorkOrder job)
    {
        var from = job.Target.Cell;
        if (!HoldsGranular(from)) return null;
        var (mat, amt) = World.GetFill(from);
        return AimScoop(from, agent.Cell, mat, Math.Min(amt, agent.ShovelSize), agent.ThrowReach, job.EffectCell, UnwelcomeFor(agent));
    }

    private Func<Int3, bool>? _unwelcome;
    private Agent? _digger;
    private Ai.WorkCells? _diggersList;

    /// <summary>
    /// The columns this digger should not throw onto if it can help it: those another agent is
    /// shovelling out, and those on the list of cells its own brain is working through
    /// (<see cref="Ai.WorkCells"/>). Null when there are none, as for a lone digger.
    /// </summary>
    private Func<Int3, bool>? UnwelcomeFor(Agent agent)
    {
        _diggersList = _npcs?.WorkListOf(agent);
        if (_diggersList == null)
        {
            bool others = false;
            foreach (var a in _agents)
                if (a != agent && a.Present && a.Work is { Name: JobNames.Shovel }) { others = true; break; }
            if (!others) return null;
        }
        _digger = agent;
        return _unwelcome ??= column =>
        {
            if (_diggersList is { } list && list.Lists(_npcs!.BrainOf(_digger!)!, column)) return true;
            foreach (var a in _agents)
                if (a != _digger && a.Present && a.Work is { Name: JobNames.Shovel } work && work.Target.Cell.X == column.X && work.Target.Cell.Z == column.Z) return true;
            return false;
        };
    }

    /// <summary>
    /// The highest cell of a landing column a scoop can come down from: up to two above the
    /// level of the dig, and below anything that covers the column there, the column of the dig
    /// or the one the thrower stands in — a full block, a half block or a thin floor
    /// (<see cref="World.CoverAt"/>). A scoop neither passes through a ceiling nor arcs over one.
    /// </summary>
    private int ThrowTop(Int3 from, Int3 thrower, Int3 landing)
    {
        int y = from.Y;
        for (int up = 0; up < 2; up++)
        {
            if (World.CoverAt(new Int3(landing.X, y + 1, landing.Z)) != ColumnCover.None) break;
            if (World.CoverAt(new Int3(from.X, y + 1, from.Z)) != ColumnCover.None) break;
            if (World.CoverAt(new Int3(thrower.X, y + 1, thrower.Z)) != ColumnCover.None) break;
            y++;
        }
        return y;
    }

    private void Consider(Span<(Int3 Cell, int Score)> spots, ref int count, Int3 from, int dx, int dz, int reach)
    {
        if (Landing(from, dx, dz, reach) is not { } c) return;
        // Height of what is piled there, around the level of the dig, less a bonus for distance.
        int pile = 0;
        for (int y = from.Y - 1; y <= from.Y + 2; y++)
        {
            var cell = new Int3(c.X, y, c.Z);
            pile += World.IsFullSolid(cell) ? 255 : World.GetFill(cell).Amt;
        }
        spots[count++] = (c, pile - reach * FarThrowBonus);
    }

    /// <summary>The cell a throw in a direction would land in, or null if a wall or block is in the way.</summary>
    private Int3? Landing(Int3 from, int dx, int dz, int reach)
    {
        var c = from;
        for (int i = 0; i < reach; i++)
        {
            var n = new Int3(c.X + dx, c.Y, c.Z + dz);
            if (World.WallBetween(c, n) || World.IsFullSolid(n)) return null;
            // A shut door or a window stops a scoop as a wall does.
            if (World.Blockers != null && World.Entities.FaceBlocksMovement(FaceRef.Between(c, n))) return null;
            c = n;
        }
        return c;
    }

    /// <summary>
    /// Sends a group towards a cell, each member to its own spot around it.
    /// Returns how many found a route.
    /// </summary>
    public int OrderGroupMove(IReadOnlyList<Agent> group, Int3 goal)
    {
        // In turn-based mode each member acts individually: only the one whose turn it is goes.
        if (Mode == TimeMode.TurnBased && !group.All(IsFreeBystander))
            return ActiveAgent is { } active && group.Contains(active) && OrderMove(active, goal) ? 1 : 0;
        var ordered = group.Where(a => a.Present).OrderBy(a => DistanceSquared(a, goal)).ThenBy(a => a.Id).ToList();
        if (ordered.Count == 0) return 0;

        // Each member picks from the spots it can stand on itself, nearest to the goal first.
        // Where only some can stand on the clicked cell (boots), the others gather around
        // the nearest cell they can stand on.
        int most = ordered.Max(a => a.WadeBonus);
        bool anyoneCan = Nav.IsStandable(World, goal, wadeBonus: most);
        var spotsFor = new Dictionary<int, List<Int3>>();
        var taken = new HashSet<Int3>();
        int moved = 0;
        var replaced = new List<(Agent, WorkOrder?)>();
        try
        {
            foreach (var agent in ordered)
            {
                // With doors about, what is near depends on who has which key: no sharing of lists then.
                if (World.Blockers != null || World.WayCost != null || agent.Spirit != null || !spotsFor.TryGetValue(agent.WadeBonus, out var spots))
                {
                    Int3? around = goal;
                    if (anyoneCan && !Nav.IsStandable(World, goal, wadeBonus: agent.WadeBonus, mover: agent))
                        around = Nav.SnapToStandable(World, goal, wadeBonus: agent.WadeBonus, mover: agent);
                    // Enough for everybody, in case the others took the nearer ones.
                    spots = around is { } c ? Nav.NearbyStandable(World, c, 2 * ordered.Count, agent.WadeBonus, agent) : new List<Int3>();
                    // Nobody is put where they would never go while there is room elsewhere.
                    if (World.WayCost != null) spots = spots.OrderBy(s => s != goal && Shuns(agent, s)).ToList();
                    if (agent.Spirit == null) spotsFor[agent.WadeBonus] = spots;
                }
                foreach (var spot in spots)
                {
                    if (!taken.Add(spot)) continue;
                    if (MoveQuietly(agent, spot, 20000, out var before)) moved++;
                    replaced.Add((agent, before));
                    break;
                }
            }
        }
        finally { TellFailed(replaced, Reason.Replaced); } // once all are on their way; or those before one for whom a function of the game has failed
        return moved;
    }

    private static double DistanceSquared(Agent a, Int3 c)
    {
        double dx = a.X - (c.X + 0.5), dy = a.Y - c.Y, dz = a.Z - (c.Z + 0.5);
        return dx * dx + dy * dy + dz * dz;
    }

    /// <summary>Tells an agent to stop: it drops its job and walks no further than to the end of the step it is on.</summary>
    public void Stop(Agent agent) => Stop(agent, Reason.Cancelled);

    private void Stop(Agent agent, Reason why)
    {
        var job = TakeWork(agent, why);
        StopWalking(agent);
        TellFailed(agent, job, why);
    }

    private void StopWalking(Agent agent)
    {
        _movers?.Forget(agent);
        EndWait(agent);
        if (agent.Path == null) return;
        if (InTurns(agent))
        {
            StopTurn(agent);
            return;
        }
        agent.FinishStep(); // so that it ends on a cell centre
    }

    public void Step()
    {
        if (_runningSystems) throw new InvalidOperationException("A system may not call Simulation.Step: it is running inside one");
        if (_atSavePoint) throw new InvalidOperationException("What is done at a save point may not call Simulation.Step");
        List<Exception>? errors = null;
        ReachSavePoint(ref errors); // asked for by handlers of what the game did since the last step
        bool inside = _stepping;
        _stepping = true;
        try { DoStep(); }
        catch (Exception e) { World.Note(e, ref errors); }
        finally { _stepping = inside; }
        ReachSavePoint(ref errors);
        World.Throw(errors);
    }

    private void DoStep()
    {
        int loads = World.LoadCount;
        using var nobody = World.As(null);
        EndOwedStep();
        if (World.LoadCount != loads) return;
        // Something of the last world step or of the course of turns is still open here only
        // after an exception, or after loading a save made inside a handler.
        RunOwedSystems();
        if (World.LoadCount != loads) return;
        PassOn();
        if (World.LoadCount != loads) return; // see World.LoadCount; so at every turn below
        if (_climbsGone.Count > 0 && !LetGoOfClimbs()) return;
        Tick++;
        bool turnBased = Mode == TimeMode.TurnBased;
        bool acting = turnBased && ActionInProgress;
        bool timeAdvances = !turnBased || acting;
        int elapsed = timeAdvances ? 1 : 0;
        Time += elapsed;
        RunSystems(StepPhase.BeforeAgents, elapsed);
        if (World.LoadCount != loads) return;
        // A handler of anything raised on the way (a door opening, a scoop, a verb) may spawn
        // agents, which join at the end of the list and take this step too, or have some leave.
        for (int i = 0; i < _agents.Count; i++)
        {
            var agent = _agents[i];
            if (agent.TakenOut || (!timeAdvances && IsFreeBystander(agent))) continue;
            if (agent.Crawl != null) agent.Lamps?.MoveTo(agent.Cell); // something may have been shut over it, or opened
            World.AnswerFailed = false;
            try { StepAgent(agent); }
            catch when (World.AnswerFailed && World.LoadCount == loads)
            {
                TurnBack(agent); // or it would fail again in every step, and nobody after it would ever act
                throw;
            }
            if (World.LoadCount != loads) return;
            if (agent.Path == null && agent.Work is { } work) StepWork(agent, work);
            if (World.LoadCount != loads) return;
            if (i >= _agents.Count || _agents[i] != agent) i = IndexFrom(agent.Id + 1) - 1;
        }
        if (_anyLooks) TurnToLooks();
        EndStep(!turnBased ? Pace.RealTime : acting ? Pace.Acting : Pace.Still);
    }

    /// <summary>
    /// After loading a file that a handler saved while noises were made or heard: the rest of the
    /// step it was saved in, before anybody walks on. A step begins with it by itself.
    /// </summary>
    internal void EndOwedStep()
    {
        if (_npcs?.Owed is { } pace) EndStep(pace);
    }

    /// <summary>What time does in a step: it runs, it runs because somebody acts in turn-based mode, or it stands still there.</summary>
    internal enum Pace : byte { RealTime, Acting, Still }

    /// <summary>The part of a step that comes after everybody has walked: the NPCs, the systems, the world.</summary>
    private void EndStep(Pace pace)
    {
        int loads = World.LoadCount;
        bool timeAdvances = pace != Pace.Still, acting = pace == Pace.Acting, turnBased = pace != Pace.RealTime;
        _npcs?.Step(pace);
        if (World.LoadCount != loads) return;
        RunSystems(StepPhase.AfterAgents, timeAdvances ? 1 : 0);
        if (World.LoadCount != loads) return;

        // In turn-based mode the world only moves while somebody acts, counted on its own clock so
        // that the time a player spends thinking makes no difference to the outcome.
        if (acting) ActionTicks++;
        if (timeAdvances && (turnBased ? ActionTicks : Tick) % MaterialInterval == 0) StepWorld();
        else TellBlows(); // the very last of a tick, so that a save made meanwhile, or an exception, loses nothing of it
    }

    /// <summary>
    /// One step of the world and of the systems that go with it. A handler of the world's events
    /// that fails holds up neither: that comes out at the end.
    /// </summary>
    private void StepWorld()
    {
        int loads = World.LoadCount;
        RunOwedSystems();
        if (World.LoadCount != loads) return;
        List<Exception>? errors = null;
        _owed = ("", 0);
        try { StepMaterials(); }
        catch (Exception e) { World.Note(e, ref errors); }
        if (World.LoadCount == loads)
            try { RunSystems(StepPhase.AfterWorld, MaterialInterval); }
            catch (Exception e) { World.Note(e, ref errors); }
        World.Throw(errors);
    }

    /// <summary>One step of weather and of snow, sand and water settling. Its cell events are raised when it is complete.</summary>
    private void StepMaterials()
    {
        World.BeginChange();
        try { StepMaterialsNow(); }
        finally { World.EndChange(); }
    }

    private void StepMaterialsNow()
    {
        var area = WeatherArea;
        foreach (var falling in Weather)
        {
            if (falling.Rate <= 0 || !World.Materials.TryId(falling.Material, out ushort mat)) continue;
            for (int i = 0; i < falling.Rate; i++)
            {
                int x = area.MinX + NextRandom(area.MaxX - area.MinX + 1);
                int z = area.MinZ + NextRandom(area.MaxZ - area.MinZ + 1);
                Materials.Deposit(x, z, area.TopY, mat, falling.PerHit);
            }
        }
        // A thaw: the same few random columns a step that precipitation uses, so the cost does
        // not grow with the world. Nothing is drawn from the random source unless it is warm enough.
        if (ThawColumns > 0 && _ambientRate.Num > 0 && Air.Thermal.AmbientChangesFill)
        {
            // Each hit stands for columns / ThawColumns steps of its column, times the rate.
            long columns = (long)(area.MaxX - area.MinX + 1) * (area.MaxZ - area.MinZ + 1);
            long stepsNum = columns * _ambientRate.Num, stepsDen = (long)ThawColumns * _ambientRate.Den;
            for (int i = 0; i < ThawColumns; i++)
            {
                int x = area.MinX + NextRandom(area.MaxX - area.MinX + 1);
                int z = area.MinZ + NextRandom(area.MaxZ - area.MinZ + 1);
                Air.Thermal.WeatherColumn(x, z, area.TopY, stepsNum, stepsDen);
            }
        }
        _networks?.Step();
        _liquids?.Step(MaterialInterval);
        Materials.Step();
        Air.Step();
    }

    /// <summary>Deterministic random number in [0, bound).</summary>
    private int NextRandom(int bound)
    {
        _random ^= _random << 13;
        _random ^= _random >> 7;
        _random ^= _random << 17;
        return (int)(_random % (ulong)bound);
    }

    /// <summary>How often in a row an agent may be about to do something in one tick without getting anywhere.</summary>
    private const int MostIdle = 12;
    /// <summary>How often its route may change in one tick.</summary>
    private const int MostRoutes = 64;

    private void StepAgent(Agent agent)
    {
        double budget = TickSeconds; // time left to spend this tick
        // The game's terms for a door and handlers may send the agent elsewhere each time they are
        // called, and no time passes with that. A walk does not get near these limits by itself.
        int idle = 0, routes = 0;
        // Whoever stood in a cell when the tick began was asked about the next one some time ago.
        bool ask = agent.Path != null && InMiddleOfCell(agent);
        var last = agent.Path;
        while (agent.Path != null && budget > 1e-9)
        {
            if (agent.Path != last) routes++;
            last = agent.Path;
            if (++idle > MostIdle || routes > MostRoutes)
            {
                // It cannot be told where to go: it stops here, and its job, if it has one, ends.
                TurnBack(agent);
                FailWork(agent, Reason.Cancelled);
                return;
            }
            var target = agent.Path[agent.Next];
            if (_movers != null && InMiddleOfCell(agent) && _movers.KeepsOut(agent, target))
            {
                agent.Held++; // it waits, as for somebody ahead, and looks again then whether the way is still open
                return;
            }
            if (agent.Waiting)
            {
                if (AllySpacing && HoldsBack(agent, target)) return;
                agent.Held = 0;
                // What was open when it arrived here may have been closed while it stood.
                bool replanned = false;
                var from = agent.Cell;
                agent.AtDoor = true;
                try
                {
                    bool free = !(ask && LooksForAnotherWay(agent, from, target, agent.Next + 1 == agent.Path.Count))
                        && Nav.CanGo(World, from, target, agent.WadeBonus, agent);
                    ask = false;
                    if (!agent.SetsOut(from, target)) continue; // sent elsewhere by the game's terms for a door
                    if (!free)
                    {
                        GoAnotherWay(agent);
                        replanned = true;
                    }
                }
                finally { agent.AtDoor = false; }
                if (replanned) continue;
            }
            else if (AllySpacing && HoldsBack(agent, target)) return;
            else if (ask && agent.Cell != target)
            {
                ask = false;
                bool another = LooksForAnotherWay(agent, agent.Cell, target, agent.Next + 1 == agent.Path.Count);
                if (agent.Path != last) continue; // WayCost is only to answer, but this one has stopped the agent or sent it elsewhere
                if (another)
                {
                    agent.AtDoor = true; // it stands, as above
                    try { GoAnotherWay(agent); }
                    finally { agent.AtDoor = false; }
                    continue;
                }
            }
            if (agent.InLeap != null || Nav.IsLeap(agent.Cell, target))
            {
                if (StepLeap(agent, target)) return;
                continue;
            }
            // Doors on the way are opened as the agent sets out through them.
            if (World.Blockers != null && agent.Cell != target && agent.Spirit is not { Body.Things: true } && (agent.Cell.X != target.X || agent.Cell.Z != target.Z || World.Climbs != null))
            {
                var path = agent.Path;
                int next = agent.Next, loads = World.LoadCount;
                var from = agent.Cell;
                bool open;
                agent.AtDoor = InMiddleOfCell(agent);
                try { open = World.Entities.OpenForPassage(agent, from, target); }
                finally { agent.AtDoor = false; }
                if (World.LoadCount != loads) return;
                // A handler of the door's events or the game's terms may have sent the agent elsewhere:
                // start over from what holds now. If it is to go through this door all the same, a no still counts.
                bool changed = !ReferenceEquals(agent.Path, path) || agent.Next != next;
                if (changed && (open || !agent.SetsOut(from, target))) continue;
                if (!open)
                {
                    TurnBack(agent);
                    continue;
                }
            }
            double tx = target.X + 0.5, ty = Nav.FeetHeight(World, target), tz = target.Z + 0.5;
            double dx = tx - agent.X, dy = ty - agent.Y, dz = tz - agent.Z;
            double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (dx * dx + dz * dz > 1e-8) agent.Facing = Math.Atan2(dx, dz);
            double speed = agent.Speed / (World.Climbs == null && agent.Crawl == null ? Nav.MoveCost(World, target, agent) : Nav.StepCost(World, NoteClimb(agent, target), target, agent));

            if (dist > speed * budget)
            {
                double f = speed * budget / dist;
                agent.X += dx * f; agent.Y += dy * f; agent.Z += dz * f;
                if (dist - speed * budget < 0.5) agent.Cell = target;
                return;
            }

            budget -= dist / speed;
            if (dist > 0) idle = 0;
            agent.X = tx; agent.Y = ty; agent.Z = tz;
            agent.Cell = target;
            agent.InClimb = null;
            Advance(agent);
        }
    }

    /// <summary>The door ahead was shut in the agent's face: back to the middle of its cell, and stop there.</summary>
    private static void TurnBack(Agent agent)
    {
        agent.Walk(new List<Int3> { agent.Cell });
        agent.Goal = agent.Cell;
    }

    /// <summary>Picks the next waypoint after arriving on one, re-planning if the world changed.</summary>
    private void Advance(Agent agent)
    {
        var path = agent.Path!;
        if (agent.Next + 1 >= path.Count)
        {
            agent.Walk(null);
            return;
        }

        var (here, step) = (path[agent.Next], path[agent.Next + 1]);
        bool open = !LooksForAnotherWay(agent, here, step, agent.Next + 2 == path.Count) && Nav.CanGo(World, here, step, agent.WadeBonus, agent);
        // The game's terms for a door may have told it to stop here or sent it elsewhere. If the
        // next step is the same all the same, the answer is about that.
        if (!agent.SetsOut(here, here) || agent.Next + 1 >= agent.Path!.Count || agent.Path[agent.Next + 1] != step) return;
        if (open)
        {
            agent.Next++;
            if (InTurns(agent)) ChargeStep(agent);
            return;
        }

        if (InTurns(agent)) ReplanTurn(agent);
        else Replan(agent);
    }

    /// <summary>The next step cannot be taken after all, and has not begun: another way from here, or none. In turns it has been paid for, and nothing has come of it.</summary>
    private void GoAnotherWay(Agent agent)
    {
        if (InTurns(agent))
        {
            GiveBackStep(agent);
            ReplanTurn(agent);
        }
        else Replan(agent);
    }

    /// <summary>The way ahead is no longer passable, in real time: try another route from this cell, on foot or else with a lift, or give up here.</summary>
    private void Replan(Agent agent)
    {
        var standing = StandingOf(agent);
        var farther = agent.SentTo; // set out in turns, and only as far as the points went
        var sentTo = agent.Path is { Count: > 1 } ? farther ?? agent.Goal : null; // a single cell is a step aside (ForceStep), not an order
        var path = agent.Goal is { } goal && !NoLongerBoards(agent, goal) ? Nav.FindPath(World, agent.Cell, goal, wadeBonus: agent.WadeBonus, mover: agent) : null;
        if (agent.Path != standing.Path) return; // the game's terms for a door have other plans for it
        bool same = StandingOf(agent) == standing;
        if (path is { Count: > 1 } && same)
        {
            agent.Walk(path, 1);
            agent.SentTo = farther;
        }
        else
        {
            agent.Walk(null);
            if (path == null && same && sentTo is { } to) _movers?.RideInstead(agent, to);
        }
    }
}
