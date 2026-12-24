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
    /// <summary>With more listeners than this in range, a noise is spread once for all of them instead of searched for each.</summary>
    private const int FieldListeners = 6;

    private readonly List<NpcBrain> _brains = new(); // ordered by agent id
    private readonly Queue<NpcBrain> _moves = new();
    private readonly Queue<Noise> _noises = new();
    private readonly List<NpcBrain> _listeners = new();
    private readonly List<Int3> _lastCell = new();
    private ulong _random;

    private TimeMode _mode;
    private Agent? _turnAgent;
    private int _turnRound, _turnThinks;
    private bool _turnEnded;

    internal NpcDirector(Simulation sim, ulong seed)
    {
        Sim = sim;
        _random = seed * 0x9E3779B97F4A7C15 + 0x2545F4914F6CDD1D;
        if (_random == 0) _random = 0x9E3779B97F4A7C15;
        _mode = sim.Mode;
        sim.World.AttachState(StateKey, SaveState, LoadState);
    }

    public Simulation Sim { get; }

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

    /// <summary>Real time: at most this many path searches per tick; further requests wait their turn.</summary>
    public int MaxPathsPerTick { get; set; } = 2;
    /// <summary>At most this many noises are spread through the world per tick; further ones wait.</summary>
    public int MaxSoundsPerTick { get; set; } = 4;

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
    /// <summary>An NPC recognised an enemy by sight: NPC, enemy.</summary>
    public event Action<Agent, Agent>? TargetSpotted;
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
    /// <summary>A patrolling NPC reached a waypoint: agent, index.</summary>
    public event Action<Agent, int>? WaypointReached;

    /// <summary>
    /// Gives an agent a brain of the given kind (replacing any it had). An agent on the
    /// player's team keeps the brain but is not driven by it.
    /// </summary>
    public NpcBrain Add(Agent agent, NpcArchetype archetype)
    {
        Remove(agent);
        _archetypes.TryAdd(archetype.Name, archetype);
        var brain = new NpcBrain(this, agent, archetype);
        int at = _brains.Count;
        while (at > 0 && _brains[at - 1].Agent.Id > agent.Id) at--;
        _brains.Insert(at, brain);
        return brain;
    }

    public bool Remove(Agent agent)
    {
        Resolve(must: false);
        for (int i = 0; i < _brains.Count; i++)
        {
            if (_brains[i].Agent != agent) continue;
            _brains[i].CancelMove();
            _brains.RemoveAt(i);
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

    /// <summary>An NPC calls out about an enemy: allies who hear it learn of the enemy and where it was.</summary>
    public void Shout(Agent from, double loudness, Agent? subject, Int3 about) =>
        Sim.EmitNoise(new Noise(new Vec3d(from.X, from.Y + Perception.EyeHeight, from.Z), loudness, NoiseKind.Alarm, from, subject, about));

    /// <summary>Are two agents close enough to touch: on the same cell, or on neighbouring cells with nothing between?</summary>
    public bool IsAdjacent(Agent a, Agent b)
    {
        Int3 ca = a.Cell, cb = b.Cell;
        if (ca == cb) return true;
        if (Math.Abs(ca.X - cb.X) > 1 || Math.Abs(ca.Y - cb.Y) > 1 || Math.Abs(ca.Z - cb.Z) > 1) return false;
        // A closed door between them counts as something between, though one could walk through it.
        return Nav.CanStep(Sim.World, ca, cb, ignoreFill: true) && Nav.Unobstructed(Sim.World, ca, cb);
    }

    /// <summary>
    /// The best cell to stand on to be next to a target cell: standable, not held by another
    /// agent, nothing between it and the target, and nearest to the mover (its own cell if
    /// that already qualifies). Null if there is none.
    /// </summary>
    public Int3? ApproachCell(Agent mover, Int3 target)
    {
        var world = Sim.World;
        int wade = mover.WadeBonus;
        bool walkIn = Nav.IsStandable(world, target, ignoreFill: true);
        Int3? best = null;
        double bestD = double.MaxValue;
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            if (dx == 0 && dz == 0) continue;
            for (int dy = -1; dy <= 1; dy++)
            {
                var c = new Int3(target.X + dx, target.Y + dy, target.Z + dz);
                if (!Nav.IsStandable(world, c, ignoreFill: c == mover.Cell, wade)) continue;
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
            if (a != mover && Simulation.OccupiedCell(a) == cell) return true;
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

    /// <summary>One tick. <paramref name="timePasses"/> is false on turn-based ticks during which nobody acts.</summary>
    internal void Step(bool timePasses)
    {
        var sim = Sim;
        Resolve(must: true);
        if (sim.Mode != _mode) OnModeChanged();
        TrackFootsteps();
        if (_brains.Count == 0)
        {
            _noises.Clear();
            return;
        }
        if (timePasses) Clock++;
        DeliverNoises();

        var mode = _mode;
        if (timePasses)
        {
            bool turns = mode == TimeMode.TurnBased;
            for (int i = 0; i < _brains.Count && sim.Mode == mode; i++)
            {
                var brain = _brains[i];
                if (!brain.Driven) continue;
                int interval = Math.Max(1, brain.Archetype.ThinkInterval);
                if ((Clock + brain.Agent.Id) % interval != 0) continue;
                double dt = interval * Simulation.TickSeconds;
                brain.Sense(dt);
                if (!turns && sim.Mode == mode) brain.Think(dt);
                RefreshAlert(brain);
            }
        }
        if (sim.Mode != mode) return; // a handler switched modes: start afresh next tick

        if (mode == TimeMode.TurnBased) StepTurn();
        else ServeMoves();
    }

    private void OnModeChanged()
    {
        _mode = Sim.Mode;
        _moves.Clear();
        foreach (var b in _brains)
        {
            b.MoveQueued = false;
            b.CancelMove();
        }
        _turnAgent = null;
    }

    private void RefreshAlert(NpcBrain brain)
    {
        var now = brain.ComputeAlert();
        if (now == brain.Alert) return;
        var old = brain.Alert;
        brain.Alert = now;
        AlertChanged?.Invoke(brain.Agent, old, now);
    }

    /// <summary>The brain of the agent whose turn it is acts until it has nothing left to do, then passes.</summary>
    private void StepTurn()
    {
        var sim = Sim;
        if (sim.ActiveAgent is not { } active) return;
        if (active != _turnAgent || sim.Round != _turnRound)
        {
            _turnAgent = active;
            _turnRound = sim.Round;
            _turnThinks = 0;
            _turnEnded = false;
        }
        if (_turnEnded) return;
        if (BrainOf(active) is not { Driven: true } brain) return;
        if (active.Moving || active.Work != null) return; // let the order play out

        if (_turnThinks < MaxThinksPerTurn)
        {
            brain.Sense(0);
            if (sim.Mode != TimeMode.TurnBased || sim.ActiveAgent != active) return;
            brain.Think(_turnThinks == 0 ? brain.Archetype.TurnSeconds : 0);
            _turnThinks++;
            RefreshAlert(brain);
            if (sim.Mode != TimeMode.TurnBased || sim.ActiveAgent != active || sim.Round != _turnRound) return;
            if (active.Moving || active.Work != null) return;
        }
        _turnEnded = true;
        sim.EndTurn();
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
        while (budget > 0 && _moves.Count > 0)
        {
            var brain = _moves.Dequeue();
            brain.MoveQueued = false;
            if (!brain.MovePending) continue;
            budget--;
            PathSearches++;
            brain.ExecuteMove();
        }
    }

    // ---- noise ----

    internal void Enqueue(in Noise noise) => _noises.Enqueue(noise);

    /// <summary>Every agent that entered a new cell on foot makes a footstep noise there.</summary>
    private void TrackFootsteps()
    {
        var agents = Sim.Agents;
        while (_lastCell.Count < agents.Count) _lastCell.Add(agents[_lastCell.Count].Cell);
        for (int i = 0; i < agents.Count; i++)
        {
            var a = agents[i];
            var c = a.Cell;
            var prev = _lastCell[i];
            if (c == prev) continue;
            _lastCell[i] = c;
            if (a.FootstepLoudness <= 0 || _brains.Count == 0) continue;
            if (Math.Abs(c.X - prev.X) > 1 || Math.Abs(c.Y - prev.Y) > 1 || Math.Abs(c.Z - prev.Z) > 1) continue; // teleported
            Sim.EmitNoise(new Noise(new Vec3d(a.X, a.Y + 1, a.Z), a.FootstepLoudness, NoiseKind.Footstep, a));
        }
    }

    private bool Listens(NpcBrain brain, in Noise noise)
    {
        var src = noise.Source;
        if (src == brain.Agent) return false;
        int team = brain.Agent.Team;
        return noise.Kind switch
        {
            NoiseKind.Alarm => src != null && Sim.Factions.Get(team, src.Team) == Relation.Ally,
            NoiseKind.Footstep => src != null && src.Team != team && Sim.Factions.Get(team, src.Team) == Relation.Hostile,
            _ => src == null || Sim.Factions.Get(team, src.Team) != Relation.Ally,
        };
    }

    private void DeliverNoises()
    {
        int budget = MaxSoundsPerTick;
        while (budget > 0 && _noises.Count > 0)
        {
            var noise = _noises.Dequeue();
            var source = noise.Position.Cell;

            // Sound never carries further than its loudness in a straight line, so most
            // noises are settled by distance alone and cost no search.
            _listeners.Clear();
            foreach (var brain in _brains)
            {
                if (!brain.Driven || !Listens(brain, noise)) continue;
                var ear = brain.Agent.Cell + Int3.Up;
                double dx = ear.X - source.X, dy = ear.Y - source.Y, dz = ear.Z - source.Z;
                double reach = noise.Loudness - brain.Senses.HearingThreshold;
                if (reach <= 0 || dx * dx + dy * dy + dz * dz >= reach * reach) continue;
                _listeners.Add(brain);
            }
            if (_listeners.Count == 0) continue;

            budget--;
            SoundSearches++;
            // A search aimed at one listener is far cheaper than spreading the sound everywhere,
            // so the whole field is only worth it for a crowd.
            var field = _listeners.Count > FieldListeners
                ? Sound.EmitSound(Sim.World, source, noise.Loudness, SoundSettings) : null;
            // A handler may add or remove brains; the list of listeners is ours.
            for (int i = 0; i < _listeners.Count; i++)
            {
                var brain = _listeners[i];
                var ear = brain.Agent.Cell + Int3.Up;
                double loud = field?.At(ear) ?? Sound.HearingAt(Sim.World, source, noise.Loudness, ear, SoundSettings);
                if (loud > brain.Senses.HearingThreshold) Deliver(brain, noise, loud);
            }
        }
    }

    private void Deliver(NpcBrain brain, in Noise noise, double loudness)
    {
        brain.Hear(noise, loudness);
        RefreshAlert(brain);
    }

    internal void RaiseSpotted(Agent npc, Agent target) => TargetSpotted?.Invoke(npc, target);
    internal void RaiseLost(Agent npc, Agent target) => TargetLost?.Invoke(npc, target);
    internal void RaiseGaveUp(Agent npc, Agent target) => GaveUp?.Invoke(npc, target);
    internal void RaiseCaught(Agent npc, Agent target) => Caught?.Invoke(npc, target);
    internal void RaiseHeard(Agent npc, in Noise noise, double loudness) => NoiseHeard?.Invoke(npc, noise, loudness);
    internal void RaiseBehaviourChanged(Agent npc, Behaviour? old, Behaviour? now) => BehaviourChanged?.Invoke(npc, old, now);
    internal void RaiseWaypoint(Agent npc, int index) => WaypointReached?.Invoke(npc, index);
}
