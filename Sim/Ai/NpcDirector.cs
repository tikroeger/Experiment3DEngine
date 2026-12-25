namespace Sim.Ai;

/// <summary>
/// Runs every computer-controlled agent of a simulation: senses, hearing, brains, and the
/// rationing of path and sound searches. Created by <see cref="Simulation.EnableNpcs"/> and
/// stepped by the simulation once per tick.
///
/// Real time: each NPC looks and thinks every <see cref="NpcArchetype.ThinkInterval"/> ticks,
/// staggered by agent id so the work is spread evenly. Turn-based: NPCs keep watching while
/// anybody acts, but think only on their own turn, spend their action points and end the turn.
///
/// Everything is deterministic: NPCs are visited in order of agent id, requests are served
/// first come first served, and all randomness comes from one seeded generator.
/// </summary>
public sealed partial class NpcDirector
{
    /// <summary>Real time: ticks before a walk that found no route is tried again.</summary>
    public const int RetryTicks = 120;
    /// <summary>Turn-based: how often a brain may think again within one turn before the turn is ended for it.</summary>
    public const int MaxThinksPerTurn = 16;

    private readonly List<NpcBrain> _brains = new(); // ordered by agent id
    private readonly Queue<NpcBrain> _moves = new();
    private readonly List<Waiting> _noises = new(); // oldest first

    /// <summary>
    /// A noise nobody has heard yet; or, from a file saved while it was being heard, one that
    /// only those are still to hear whose ids are in <paramref name="For"/>, in order. With
    /// <paramref name="Told"/> the first of them had <see cref="NoiseHeard"/> raised already.
    /// </summary>
    private readonly record struct Waiting(Noise Noise, long Stamp, int[]? For = null, bool Told = false);

    // The noise being heard right now, for a file saved by a handler: the first _heardBy of
    // _listeners have had their turn, the last of these perhaps not to its end.
    private (Noise Noise, long Stamp)? _sounding;
    private int _heardBy;
    /// <summary>What the last of them heard does not show in its alert level yet.</summary>
    private bool _alertDue;
    /// <summary>How far the part of a step has got in which noises are made and heard; see <see cref="Owed"/>.</summary>
    private enum Stage : byte { Steps = 1, Hearing, TurnHearing }

    /// <summary>
    /// What a step still has to do from there on: so many of the noises waiting first, with so
    /// many searches, and then all that comes after hearing. Before that, the alert level of the
    /// NPC with this id, which has just heard something, if it was not brought up to date yet; or -1.
    /// </summary>
    private readonly record struct Rest(Simulation.Pace Pace, Stage Stage, int Due, int Budget, int AlertOf = -1);

    /// <summary>Of the step under way; null outside that part of it.</summary>
    private Rest? _under;
    /// <summary>Is a file saved right now one whose step is finished after loading?</summary>
    internal bool MakingOrHearing => _under != null;
    /// <summary>Of the step a loaded file was saved in.</summary>
    private Rest? _owed;

    /// <summary>
    /// Null unless a file was loaded that a handler had saved while noises were made or heard.
    /// The simulation then finishes that step before it begins the next, so that everybody
    /// hears from where they stood, and looks and thinks when they would have.
    /// </summary>
    internal Simulation.Pace? Owed => _owed?.Pace;
    private readonly List<NpcBrain> _listeners = new();
    /// <summary>The sound all of them are listening to: one spreading serves everybody.</summary>
    private readonly SoundSearch _sound = new();
    private readonly List<NpcBrain> _visit = new();
    private readonly List<Int3> _lastCell = new();
    private ulong _random;
    private readonly ulong _seedState;

    private TimeMode _mode;
    // After a file without NPC state was loaded: the mode is whatever the simulation has once
    // its own state is in place, which is after the director hears of the load.
    private bool _modeStale;
    // Counts the files loaded. Whatever was under way when one was loaded — a step, a round
    // of noises, a stimulus being passed round — belongs to the game that is gone and ends there.
    private int _world;
    // Counts turn starts, so a turn is known as new even when the same agent acts again in a
    // round with the same number (turn-based mode left and entered again in one go).
    private long _turnSerial, _turnSeen = -1, _turnHeard;
    private int _turnThinks;
    private bool _turnEnded;

    internal NpcDirector(Simulation sim, ulong seed)
    {
        Sim = sim;
        _random = seed * 0x9E3779B97F4A7C15 + 0x2545F4914F6CDD1D;
        if (_random == 0) _random = 0x9E3779B97F4A7C15;
        _mode = sim.Mode;
        sim.World.AttachState(StateKey, BlockVersion, SaveState, PrepareState);
        _seedState = _random;
        sim.World.Reloaded += OnWorldReloaded;
        sim.ListenFirst(
            _ => _turnSerial++,
            (agent, target, verb) =>
            {
                Resolve(must: false); // as in WorkListOf: an order may end before the director's first step after a load
                foreach (var brain in _brains)
                    if (brain.Agent == agent) brain.NoteInteracted(target, verb);
            },
            (agent, _) =>
            {
                Resolve(must: false);
                foreach (var brain in _brains)
                    if (brain.Agent == agent) brain.NoteScoop();
            });
    }

    public Simulation Sim { get; }

    /// <summary>
    /// A file has replaced the world. A file says completely what state the world is in, so
    /// whatever was going on here belongs to the game that is gone: the director goes back to
    /// how <see cref="Simulation.EnableNpcs"/> made it — no brains, clock at 0, the random
    /// state of its seed, nothing waiting to be heard or resolved, no gaits — and the file's
    /// "npcs" block, if it has one, is then put in place over that. What the game set up
    /// stays: registered archetypes, light, sound settings and budgets.
    /// </summary>
    private void OnWorldReloaded()
    {
        _world++; // stimuli still queued belong to the game that is gone: they carry its number
        foreach (var brain in _brains) brain.Removed = true;
        _brains.Clear();
        _moves.Clear();
        _noises.Clear();
        (_sounding, _under, _owed) = (null, null, null);
        _lastCell.Clear();
        _gaits.Clear();
        _loaded = null;
        Clock = 0;
        _random = _seedState;
        PathSearches = SoundSearches = NoisesDropped = 0;
        _modeStale = true;
        _turnSeen = -1;
        _turnHeard = _turnSerial;
        _turnThinks = 0;
        _turnEnded = false;
    }

    /// <summary>The time mode the director has taken note of.</summary>
    private TimeMode SeenMode => _modeStale ? Sim.Mode : _mode;

    private LightMap? _light;

    /// <summary>
    /// Light levels for sight: the simulation's own (<see cref="Simulation.Lights"/>, once
    /// that exists) unless another map is set here. Null means everything is fully lit.
    /// </summary>
    public LightMap? Light
    {
        get => _light ?? Sim.LightsIfAny;
        set => _light = value;
    }
    /// <summary>How sound travels for hearing.</summary>
    public SoundSettings SoundSettings { get; set; } = SoundSettings.Default;

    /// <summary>Real time: at most this many requests that need a path search — walks and jobs alike — are carried out per tick; further ones wait their turn.</summary>
    public int MaxPathsPerTick { get; set; } = 2;
    /// <summary>At most this many noises are spread through the world per tick; further ones wait.</summary>
    public int MaxSoundsPerTick { get; set; } = 4;

    /// <summary>At most this many noises wait to be spread. When full, the oldest footstep (failing that, the oldest noise) is dropped.</summary>
    public int MaxQueuedNoises { get; set; } = 64;
    /// <summary>A noise still waiting after this many ticks of the AI's clock is dropped: nobody reacts to old news.</summary>
    public int NoiseLifetimeTicks { get; set; } = 30;
    /// <summary>Noises dropped unheard because the queue was full or they had waited too long.</summary>
    public long NoisesDropped { get; private set; }

    /// <summary>
    /// How hard NPCs look for a route in real time: a search may look at this many cells per
    /// square cell of straight-line distance to the goal (plus a few hundred), up to the
    /// simulation's usual limit. 4 covers every cell nearer than the goal; raise it for mazes.
    /// </summary>
    public double PathEffort { get; set; } = 4;

    /// <summary>The cell limit for one NPC's path search to a goal. See <see cref="PathEffort"/>.</summary>
    public int PathBudget(Agent agent, Int3 goal)
    {
        double dx = goal.X + 0.5 - agent.X, dy = goal.Y - agent.Y, dz = goal.Z + 0.5 - agent.Z;
        double cells = 400 + PathEffort * (dx * dx + dy * dy + dz * dz);
        return (int)Math.Clamp(cells, 400, 20000);
    }

    /// <summary>The AI's clock in ticks. Runs with the simulation in real time, and only while somebody acts in turn-based mode.</summary>
    public long Clock { get; private set; }
    /// <summary>Path searches made so far, for tests and profiling.</summary>
    public long PathSearches { get; internal set; }
    /// <summary>Sound propagations made so far, for tests and profiling.</summary>
    public long SoundSearches { get; private set; }

    public IReadOnlyList<NpcBrain> Brains
    {
        get
        {
            Resolve(must: false);
            return _brains;
        }
    }

    /// <summary>An NPC's alert level changed: agent, old level, new level.</summary>
    public event Action<Agent, AlertLevel, AlertLevel>? AlertChanged;
    /// <summary>An NPC recognised an enemy by sight: NPC, enemy. Not raised for an NPC that was told of the enemy; see <see cref="TargetSighted"/>.</summary>
    public event Action<Agent, Agent>? TargetSpotted;
    /// <summary>
    /// The first time an NPC has an enemy it knows of in view: NPC, enemy, and whether it had
    /// been told of that enemy before (true: a guard alerted by a shout or
    /// <see cref="NpcBrain.Reveal"/> now sees the intruder itself; false: it recognised the
    /// enemy by its own eyes, raised straight after <see cref="TargetSpotted"/>). Once per NPC
    /// and enemy until the enemy is forgotten.
    /// </summary>
    public event Action<Agent, Agent, bool>? TargetSighted;
    /// <summary>A recognised enemy went out of an NPC's sight: NPC, enemy.</summary>
    public event Action<Agent, Agent>? TargetLost;
    /// <summary>An NPC stopped caring about a recognised enemy (search over, or forgotten): NPC, enemy.</summary>
    public event Action<Agent, Agent>? GaveUp;
    /// <summary>A pursuer is next to its target. Raised again every <see cref="Pursue.CatchCooldown"/> seconds while that lasts. What happens is up to the game.</summary>
    public event Action<Agent, Agent>? Caught;
    /// <summary>An NPC heard a noise: NPC, the noise, how loud it arrived.</summary>
    public event Action<Agent, Noise, double>? NoiseHeard;
    /// <summary>An NPC switched behaviour: agent, old, new (either may be null).</summary>
    public event Action<Agent, Behaviour?, Behaviour?>? BehaviourChanged;
    /// <summary>An NPC turned to somebody who came near (<see cref="Acknowledge"/>): NPC, the other.</summary>
    public event Action<Agent, Agent>? Acknowledged;
    /// <summary>A patrolling NPC reached a waypoint: agent, index.</summary>
    public event Action<Agent, int>? WaypointReached;

    /// <summary>
    /// Gives an agent a brain of the given kind (replacing any it had). An agent on the
    /// player's team keeps the brain but is not driven by it. <paramref name="parameters"/>
    /// are this one NPC's own settings — its route, post, region, leader — used in place of
    /// those the archetype's behaviours carry, so one archetype serves many NPCs.
    /// </summary>
    public NpcBrain Add(Agent agent, NpcArchetype archetype, NpcParameters? parameters = null)
    {
        ArgumentNullException.ThrowIfNull(archetype);
        Own(agent);
        // Checked before anything is changed: a refused Add leaves the brain there was.
        parameters = (parameters ?? NpcParameters.None).Checked();
        Remove(agent);
        _archetypes.TryAdd(archetype.Name, archetype);
        var brain = new NpcBrain(this, agent, archetype, parameters);
        int at = _brains.Count;
        while (at > 0 && _brains[at - 1].Agent.Id > agent.Id) at--;
        _brains.Insert(at, brain);
        return brain;
    }

    /// <summary>Is the agent one of this simulation's? Not by its place in the list alone: that need not be its id.</summary>
    internal bool Owns(Agent agent)
    {
        return agent.Id >= 0 && Sim.AgentById(agent.Id) == agent;
    }

    /// <summary>Throws unless the agent is one of this simulation's: NPC state is kept, and saved, by agent id.</summary>
    private Agent Own(Agent agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        if (!Owns(agent))
            throw new ArgumentException($"Agent '{agent.Name}' is not one of this simulation's agents", nameof(agent));
        return agent;
    }

    public bool Remove(Agent agent)
    {
        Resolve(must: false);
        for (int i = 0; i < _brains.Count; i++)
        {
            var brain = _brains[i];
            if (brain.Agent != agent) continue;
            brain.CancelRequests();
            brain.RestoreGait();
            brain.Removed = true;
            _brains.RemoveAt(i);
            if (brain.MoveQueued)
            {
                // Out of the queue as well: nothing waits there for a brain that is gone.
                brain.MoveQueued = false;
                for (int n = _moves.Count; n > 0; n--)
                {
                    var queued = _moves.Dequeue();
                    if (queued != brain) _moves.Enqueue(queued);
                }
            }
            return true;
        }
        return false;
    }

    public NpcBrain? BrainOf(Agent agent)
    {
        Resolve(must: false);
        foreach (var b in _brains)
            if (b.Agent == agent) return b;
        return null;
    }

    /// <summary>The list of cells this agent's brain is working through at the moment, if it is.</summary>
    internal WorkCells? WorkListOf(Agent agent) =>
        // Through BrainOf: the agents' work is stepped before the director is, so after a load
        // this may be the first thing to ask, and the brains of the file must be there for it.
        BrainOf(agent)?.Current as WorkCells;

    /// <summary>An NPC calls out about an enemy: allies who hear it learn of the enemy and where it was.</summary>
    public void Shout(Agent from, double loudness, Agent? subject, Int3 about) =>
        Sim.EmitNoise(new Noise(Sim.EyesOf(from), loudness, NoiseKind.Alarm, from, subject, about));

    /// <summary>Are two agents close enough to touch: on the same cell, or on neighbouring cells with nothing between?</summary>
    public bool IsAdjacent(Agent a, Agent b)
    {
        Int3 ca = a.Cell, cb = b.Cell;
        if (ca == cb) return true;
        if (Math.Abs((long)ca.X - cb.X) > 1 || Math.Abs((long)ca.Y - cb.Y) > 1 || Math.Abs((long)ca.Z - cb.Z) > 1) return false;
        // A closed door between them counts as something between, though one could walk through it.
        return Nav.CanStep(Sim.World, ca, cb, ignoreFill: true) && Nav.Unobstructed(Sim.World, ca, cb);
    }

    /// <summary>
    /// The best cell to stand on to be next to a target cell: standable, not held by another
    /// agent, nothing between it and the target, and nearest to the mover (its own cell if
    /// that already qualifies). Null if there is none.
    /// </summary>
    public Int3? ApproachCell(Agent mover, Int3 target) => ApproachCell(mover, target, 0);

    /// <summary>Which bit of a "sides already tried" mask stands for a neighbour of a target cell.</summary>
    internal static int SideBit(Int3 target, Int3 side) =>
        1 << ((side.X - target.X + 1) + 3 * (side.Z - target.Z + 1) + 9 * (side.Y - target.Y + 1));

    /// <summary>As the public one, leaving out the sides whose bit is set in <paramref name="rejected"/>.</summary>
    internal Int3? ApproachCell(Agent mover, Int3 target, int rejected)
    {
        var world = Sim.World;
        int wade = mover.WadeBonus;
        bool walkIn = Nav.IsStandable(world, target, ignoreFill: true, mover: mover);
        bool onLadder = walkIn && world.Climbs != null && Nav.IsPerch(world, target); // then it is approached on that, too
        Int3? best = null;
        double bestD = double.MaxValue;
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            if (dx == 0 && dz == 0 && !onLadder) continue;
            for (int dy = -1; dy <= 1; dy++)
            {
                if (dx == 0 && dz == 0 && dy == 0) continue;
                var c = new Int3(target.X + dx, target.Y + dy, target.Z + dz);
                if ((rejected & SideBit(target, c)) != 0) continue;
                if (!Nav.IsStandable(world, c, ignoreFill: c == mover.Cell, wade, mover)) continue;
                if (!onLadder && world.Climbs != null && Nav.IsPerch(world, c)) continue;
                if (walkIn)
                {
                    if (!Nav.CanStep(world, c, target, ignoreFill: true, mover: mover) || !Nav.Unobstructed(world, c, target)) continue;
                }
                else if ((dx != 0 && dz != 0) || world.WallBetween(new Int3(c.X, target.Y, c.Z), target)
                    || world.Entities.FaceBlocksMovement(FaceRef.Between(new Int3(c.X, target.Y, c.Z), target))) continue;
                if (HeldByOther(c, mover)) continue;
                double ex = c.X + 0.5 - mover.X, ey = c.Y - mover.Y, ez = c.Z + 0.5 - mover.Z;
                double d = ex * ex + ey * ey + ez * ez;
                if (d < bestD) (best, bestD) = (c, d);
            }
        }
        return best;
    }

    private bool HeldByOther(Int3 cell, Agent mover)
    {
        foreach (var a in Sim.Agents)
            if (a != mover && a.InTheWay && mover.InTheWay && Simulation.OccupiedCell(a) == cell) return true;
        return false;
    }

    // ---- random ----

    /// <summary>Deterministic random number in [0, bound).</summary>
    public int NextRandom(int bound) => bound <= 1 ? 0 : (int)(NextBits() % (ulong)bound);

    /// <summary>Deterministic random number in [0, 1).</summary>
    public double NextDouble() => (NextBits() >> 11) * (1.0 / (1UL << 53));

    private ulong NextBits()
    {
        _random ^= _random << 13;
        _random ^= _random >> 7;
        _random ^= _random << 17;
        return _random;
    }

    /// <summary>The generator's state, so tests and saves can compare or restore it.</summary>
    public ulong RandomState
    {
        get => _random;
        set => _random = value == 0 ? 0x9E3779B97F4A7C15 : value;
    }

    // ---- the tick ----

    /// <summary>One tick, or the rest of the one a file was saved in (<see cref="Owed"/>).</summary>
    internal void Step(Simulation.Pace pace)
    {
        var sim = Sim;
        Resolve(must: true);
        if (_modeStale) (_mode, _modeStale) = (sim.Mode, false);
        var owed = _owed;
        _owed = null;
        if (owed == null && sim.Mode != _mode) OnModeChanged();
        // A handler of anything raised below may load a file: then this step is over.
        int world = _world;
        // Until the last noise is heard, a file saved by a handler says how far this has got.
        try { if (!MakeAndHear(owed ?? new Rest(pace, Stage.Steps, 0, 0)) || world != _world) return; }
        finally { _under = null; }
        bool timePasses = pace != Simulation.Pace.Still, turns = _mode == TimeMode.TurnBased;

        var mode = _mode;
        if (timePasses && sim.Mode == mode)
        {
            // Handlers may add and remove brains while we go round: visit those there were.
            _visit.Clear();
            _visit.AddRange(_brains);
            for (int i = 0; i < _visit.Count && sim.Mode == mode && world == _world; i++)
            {
                var brain = _visit[i];
                if (brain.Removed || !brain.Driven) continue;
                int interval = Math.Max(1, brain.Archetype.ThinkInterval);
                if ((Clock + brain.Agent.Id) % interval != 0) continue;
                double dt = interval * Simulation.TickSeconds;
                brain.Sense(dt);
                // A handler of what it saw may have taken the NPC over, or away: then it does not act on it.
                if (!turns && sim.Mode == mode && !brain.Removed && brain.Driven) brain.Think(dt);
                if (!brain.Removed) RefreshAlert(brain);
            }
            _visit.Clear();
        }
        if (sim.Mode != mode || world != _world) return; // a handler switched modes or loaded a file: start afresh next tick

        if (mode == TimeMode.TurnBased) StepTurn();
        else ServeMoves();
    }

    /// <summary>Everybody's footsteps, and then whatever is to be heard in this tick, from the given place on. False if there is nobody to think afterwards.</summary>
    private bool MakeAndHear(Rest rest)
    {
        int world = _world;
        bool timePasses = rest.Pace != Simulation.Pace.Still;
        if (rest.Stage == Stage.Steps)
        {
            _under = rest;
            TrackFootsteps();
            if (world != _world) return false;
            if (_brains.Count == 0)
            {
                _noises.Clear();
                return false;
            }
            if (timePasses) Clock++;
            rest = rest with { Stage = Stage.Hearing, Due = timePasses ? _noises.Count : 0, Budget = Math.Max(MaxSoundsPerTick, 0) };
        }

        // Hearing runs on the same clock as seeing. In turn-based mode that clock stands still
        // while nobody acts, so whatever is still waiting is heard when the next turn starts:
        // how long a player thinks must not decide what an NPC knows on its turn.
        int late = rest.AlertOf;
        rest = rest with { AlertOf = -1 };
        _under = rest;
        if (late >= 0 && Sim.AgentById(late) is { } heard && BrainOf(heard) is { } brain) RefreshAlert(brain);
        if (world == _world) DeliverNoises(rest);
        if (world != _world) return false;
        if (rest.Stage == Stage.Hearing && _mode == TimeMode.TurnBased && _turnHeard != _turnSerial)
        {
            _turnHeard = _turnSerial;
            DeliverNoises(rest with { Stage = Stage.TurnHearing, Due = _noises.Count, Budget = int.MaxValue });
        }
        return world == _world;
    }

    private void OnModeChanged()
    {
        _mode = Sim.Mode;
        _moves.Clear();
        foreach (var b in _brains)
        {
            b.MoveQueued = false;
            b.CancelRequests();
        }
        _turnSeen = -1;
    }

    internal void RefreshAlert(NpcBrain brain)
    {
        var now = brain.ComputeAlert();
        if (now == brain.Alert) return;
        var old = brain.Alert;
        brain.Alert = now;
        using (Sim.World.Telling()) AlertChanged?.Invoke(brain.Agent, old, now);
    }

    /// <summary>The brain of the agent whose turn it is acts until it has nothing left to do, then passes.</summary>
    private void StepTurn()
    {
        var sim = Sim;
        if (sim.ActiveAgent is not { } active) return;
        long turn = _turnSerial;
        int world = _world;
        if (turn != _turnSeen)
        {
            _turnSeen = turn;
            _turnThinks = 0;
            _turnEnded = false;
        }
        if (_turnEnded) return;
        if (active.Team == Factions.Player || BrainOf(active) is not { } brain) return; // the player's, or the game's
        if (brain.Control == BrainControl.External) return; // the game gives the orders and ends the turn
        if (active.Moving || active.Working) return; // let the order play out

        // A brain that is switched off (stunned, asleep) passes; otherwise the round would wait for ever.
        if (brain.Enabled && _turnThinks < MaxThinksPerTurn)
        {
            // The first look of a turn counts for the whole turn: an enemy standing in view is
            // noticed over the rounds even if nobody ever moves.
            brain.Sense(_turnThinks == 0 ? brain.Archetype.TurnSeconds : 0);
            if (Taken()) return;
            if (brain.Enabled)
            {
                try { brain.Think(_turnThinks == 0 ? brain.Archetype.TurnSeconds : 0); }
                catch when (world == _world)
                {
                    _turnThinks++; // or one whose thinking always fails would keep its turn for ever
                    throw;
                }
                if (world != _world) return;
                _turnThinks++;
                if (!brain.Removed) RefreshAlert(brain);
                if (Taken()) return;
            }
            if (active.Moving || active.Working) return;
        }
        // On its way with a lift: it walks as far as it can in this turn, and only then passes.
        if (sim.MoversIfAny?.HasPlansInTurn(active) == true) return;
        _turnEnded = true;
        sim.EndTurn();

        // The turn is no longer this brain's to end: it is over, the file was replaced, or a
        // handler took the NPC away from its brain (removed it, gave it to the player or to the game).
        bool Taken() => world != _world || sim.Mode != TimeMode.TurnBased || sim.ActiveAgent != active || _turnSerial != turn
            || brain.Removed || active.Team == Factions.Player || brain.Control == BrainControl.External;
    }

    internal void QueueMove(NpcBrain brain)
    {
        if (brain.MoveQueued) return;
        brain.MoveQueued = true;
        _moves.Enqueue(brain);
    }

    private void ServeMoves()
    {
        int budget = MaxPathsPerTick;
        int world = _world;
        while (budget > 0 && _moves.Count > 0 && world == _world)
        {
            var brain = _moves.Dequeue();
            brain.MoveQueued = false;
            if (!brain.MovePending && !brain.WorkPending) continue;
            if (brain.Removed || !brain.Driven)
            {
                brain.CancelRequests(); // switched off or handed to the player since it asked
                continue;
            }
            budget--;
            PathSearches++;
            if (brain.MovePending) brain.ExecuteMove();
            else brain.ExecuteWork();
        }
    }

    // ---- noise ----

    internal void Enqueue(in Noise made)
    {
        if (WithoutGone(made) is not { } noise) return;
        // One footstep per walker is enough: a newer one takes the place of one still waiting.
        // (And one report per caller: whoever hears it learns all the caller knows.)
        if (noise.Kind is NoiseKind.Footstep or NoiseKind.Report && noise.Source != null)
            for (int i = 0; i < _noises.Count; i++)
                if (_noises[i].Noise.Kind == noise.Kind && _noises[i].Noise.Source == noise.Source && _noises[i].For == null)
                {
                    _noises[i] = new(noise, Clock);
                    return;
                }

        if (_noises.Count >= Math.Max(1, MaxQueuedNoises))
        {
            int drop = 0;
            for (int i = 0; i < _noises.Count; i++)
                if (_noises[i].Noise.Kind == NoiseKind.Footstep) { drop = i; break; }
            _noises.RemoveAt(drop);
            NoisesDropped++;
        }
        _noises.Add(new(noise, Clock));
    }

    /// <summary>
    /// Every agent that entered a new cell on foot makes a footstep noise there. An agent found
    /// more than one cell from where it was a tick ago was teleported, which costs nothing to
    /// notice here; a teleport to a neighbouring cell cannot be told from a step and counts as one.
    /// </summary>
    private void TrackFootsteps()
    {
        var agents = Sim.Agents;
        // Loading a save may leave fewer agents than there were.
        if (_lastCell.Count > agents.Count) _lastCell.RemoveRange(agents.Count, _lastCell.Count - agents.Count);
        while (_lastCell.Count < agents.Count) _lastCell.Add(agents[_lastCell.Count].Cell);
        // A handler of NoiseEmitted may spawn agents, who have no last cell yet and are looked at
        // next time, or have some leave, whose last cell goes with them.
        bool anyone = _brains.Count > 0;
        int world = _world;
        for (int i = 0; i < _lastCell.Count && world == _world && i < agents.Count; i++)
        {
            var a = agents[i];
            var c = a.Cell;
            var prev = _lastCell[i];
            if (c == prev) continue;
            _lastCell[i] = c;
            if (a.InLeap?.To == c) continue; // heard when they land
            // In long: a cell may be anywhere an int reaches (Simulation.Teleport takes any).
            if (Math.Abs((long)c.X - prev.X) > 1 || Math.Abs((long)c.Y - prev.Y) > 1 || Math.Abs((long)c.Z - prev.Z) > 1)
            {
                // Teleported: no footstep, and its brain lets go of what belonged to the old place.
                if (anyone) BrainOf(a)?.Teleported();
                continue;
            }
            // A loudness that is no number makes no noise; an endless one is as loud as a number gets.
            double loudness = Math.Min(Sim.FootstepsOf(a), double.MaxValue);
            if (!(loudness > 0) || !anyone) continue;
            Sim.EmitNoise(new Noise(Sim.BodyOf(a), loudness, NoiseKind.Footstep, a));
            if (world == _world && (i >= agents.Count || agents[i] != a)) i = Sim.IndexFrom(a.Id + 1) - 1;
        }
    }

    /// <summary>Somebody has come down after a leap.</summary>
    internal void Landed(Agent agent, double louder)
    {
        Resolve(must: false); // agents move before the director's first step after a load
        int i = Sim.IndexFrom(agent.Id);
        if (i < _lastCell.Count && Sim.Agents[i] == agent) _lastCell[i] = agent.Cell;
        double loudness = Math.Min(Sim.FootstepsOf(agent) * louder, double.MaxValue);
        if (loudness > 0 && _brains.Count > 0) Sim.EmitNoise(new Noise(Sim.BodyOf(agent), loudness, NoiseKind.Footstep, agent));
    }

    /// <summary>A mover has carried an agent along by so much: that is no step of its own, and makes no noise.</summary>
    internal void Carried(Agent agent, Int3 by)
    {
        int i = Sim.IndexFrom(agent.Id);
        if (i < _lastCell.Count && Sim.Agents[i] == agent) _lastCell[i] += by;
    }

    private bool Listens(NpcBrain brain, in Noise noise)
    {
        var src = noise.Source;
        if (src == brain.Agent) return false;
        int team = brain.Agent.Team;
        return noise.Kind switch
        {
            NoiseKind.Alarm => src != null && Sim.Factions.Get(team, src.Team) == Relation.Ally,
            NoiseKind.Report => src != null && src.Team == team && brain.Archetype.Tells != null,
            NoiseKind.Footstep => src != null && src.Team != team && Sim.Factions.Get(team, src.Team) == Relation.Hostile,
            _ => src == null || Sim.Factions.Get(team, src.Team) != Relation.Ally,
        };
    }

    private void DeliverNoises(Rest round)
    {
        // Those due are the ones that waited when the round began: what a handler emits on hearing one waits for the next.
        int world = _world;
        while (round.Due > 0 && _noises.Count > 0 && (round.Budget > 0 || _noises[0].For != null))
        {
            round = round with { Due = round.Due - 1 };
            // Taken off the queue first: handlers below may emit more.
            var (noise, stamp, only, told) = _noises[0];
            _noises.RemoveAt(0);
            if (Clock - stamp > NoiseLifetimeTicks && only == null)
            {
                NoisesDropped++;
                continue;
            }
            var source = noise.Position.Cell;

            // Sound never carries further than its loudness in a straight line, so most
            // noises are settled by distance alone and cost no search.
            _listeners.Clear();
            foreach (var brain in _brains)
            {
                if (!brain.Driven) continue;
                if (only != null)
                {
                    // Who listens was settled when it began to be heard, in the game this one was saved in.
                    if (Array.BinarySearch(only, brain.Agent.Id) >= 0) _listeners.Add(brain);
                    continue;
                }
                if (!Listens(brain, noise)) continue;
                var ear = brain.Agent.Cell + Int3.Up;
                double dx = ear.X - source.X, dy = ear.Y - source.Y, dz = ear.Z - source.Z;
                double reach = noise.Loudness - brain.Senses.HearingThreshold;
                if (reach <= 0 || dx * dx + dy * dy + dz * dz >= reach * reach) continue;
                _listeners.Add(brain);
            }
            if (_listeners.Count == 0) continue;

            // (Of one half heard when the game was saved, the search was counted then.)
            if (only == null)
            {
                round = round with { Budget = round.Budget - 1 };
                SoundSearches++;
            }
            _under = round;
            _sound.Forget();
            // A handler may add or remove brains; the list of listeners is ours.
            try
            {
                for (int i = 0; i < _listeners.Count; i++)
                {
                    var brain = _listeners[i];
                    if (brain.Removed || !brain.Driven) continue;
                    // Or have whoever made the noise leave, and the others then hear it as nobody's, or not at all.
                    if (WithoutGone(noise) is not { } still) break;
                    noise = still;
                    (_sounding, _heardBy) = ((noise, stamp), i + 1);
                    // Told before the game was saved, and only to take note: how loud it was has been settled,
                    // and the handler that saved may have moved it out of earshot.
                    if (told && brain.Agent.Id == only![0]) Deliver(brain, noise, 0, told: true);
                    else
                    {
                        var ear = brain.Agent.Cell + Int3.Up;
                        double loud = _sound.At(Sim.World, source, noise.Loudness, ear, SoundSettings);
                        if (loud > brain.Senses.HearingThreshold) Deliver(brain, noise, loud, told: false);
                    }
                    if (world != _world) return; // a handler loaded a file
                }
            }
            finally { _sounding = null; }
        }
    }

    /// <summary>The noise that is being heard, for those of its listeners who have not heard it to the end; null if there is none.</summary>
    private Waiting? StillSounding()
    {
        if (_sounding is not { } now || WithoutGone(now.Noise) is not { } noise) return null;
        var left = new List<int>();
        bool told = _listeners[_heardBy - 1].TakingNote;
        for (int i = told ? _heardBy - 1 : _heardBy; i < _listeners.Count; i++)
            if (!_listeners[i].Removed) left.Add(_listeners[i].Agent.Id);
        return left.Count > 0 ? new Waiting(noise, now.Stamp, left.ToArray(), told) : null;
    }

    private void Deliver(NpcBrain brain, in Noise noise, double loudness, bool told)
    {
        _alertDue = true;
        try { brain.Hear(noise, loudness, told); }
        finally { _alertDue = false; }
        if (!brain.Removed) RefreshAlert(brain);
    }

    internal void RaiseSpotted(Agent npc, Agent target) { using (Sim.World.Telling()) TargetSpotted?.Invoke(npc, target); }
    internal void RaiseSighted(Agent npc, Agent target, bool told) { using (Sim.World.Telling()) TargetSighted?.Invoke(npc, target, told); }
    internal void RaiseLost(Agent npc, Agent target) { using (Sim.World.Telling()) TargetLost?.Invoke(npc, target); }
    internal void RaiseGaveUp(Agent npc, Agent target) { using (Sim.World.Telling()) GaveUp?.Invoke(npc, target); }
    internal void RaiseCaught(Agent npc, Agent target) { using (Sim.World.Telling()) Caught?.Invoke(npc, target); }
    internal void RaiseHeard(Agent npc, in Noise noise, double loudness) { using (Sim.World.Telling()) NoiseHeard?.Invoke(npc, noise, loudness); }
    internal void RaiseBehaviourChanged(Agent npc, Behaviour? old, Behaviour? now) { using (Sim.World.Telling()) BehaviourChanged?.Invoke(npc, old, now); }
    internal void RaiseAcknowledged(Agent npc, Agent who) { using (Sim.World.Telling()) Acknowledged?.Invoke(npc, who); }
    internal void RaiseWaypoint(Agent npc, int index) { using (Sim.World.Telling()) WaypointReached?.Invoke(npc, index); }
}
