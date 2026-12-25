namespace Sim.Ai;

/// <summary>
/// One thing an NPC can be doing. A brain holds a list of these; at every think it asks each
/// for a <see cref="Score"/> and runs the highest (the earlier one on a tie). The built-in
/// ones use fixed scores, <see cref="Priority"/>, that apply only when the behaviour has
/// something to do — so "pursue" beats "investigate" beats "patrol" without any wiring —
/// but a game's own behaviour may compute any utility it likes.
///
/// A behaviour object is both its configuration (the public init properties: plain data)
/// and the running state of one NPC. The objects in an <see cref="NpcArchetype"/> are
/// templates, copied field by field for each NPC, so state fields must be values or be
/// replaced wholesale, never shared objects that are modified.
/// </summary>
public abstract class Behaviour
{
    /// <summary>The score the built-in behaviours report when they apply.</summary>
    public double Priority { get; init; }

    public virtual string Name => GetType().Name;

    /// <summary>
    /// The gait the NPC is put into while this behaviour runs (a patrol that walks, a pursuit
    /// that runs, a search that sneaks); it walks again when the behaviour ends. Null leaves
    /// the gait alone, and the behaviour may still call <see cref="NpcBrain.SetGait"/> itself.
    /// </summary>
    public Gait? UseGait { get; init; }

    /// <summary>How much the NPC wants to do this now; 0 or less means not at all.</summary>
    public abstract double Score(NpcBrain brain);

    /// <summary>
    /// Called when the brain switches to this behaviour. The agent has just been told to stop:
    /// whatever walk or work the previous behaviour had ordered through the brain is over.
    /// </summary>
    public virtual void Enter(NpcBrain brain) { }

    /// <summary>
    /// Called at every think while this behaviour runs. <paramref name="dt"/> is the time to
    /// count off timers: the think interval in real time; in turn-based mode
    /// <see cref="NpcArchetype.TurnSeconds"/> at the first think of a turn and 0 at later ones.
    /// </summary>
    public abstract void Update(NpcBrain brain, double dt);

    public virtual void Exit(NpcBrain brain) { }

    /// <summary>
    /// The NPC was put somewhere else at once (<see cref="Simulation.Teleport"/>). Called on
    /// every behaviour of the brain, running or not: forget whatever was worked out for the
    /// place it stood before — a spot being headed for, ways that proved closed, a rest after
    /// failing. What the NPC knows and where it is in its routine stay.
    /// </summary>
    public virtual void Relocated(NpcBrain brain) { }

    /// <summary>What is wrong with its settings, or null. Asked when a kind of agent is defined (<see cref="AgentKinds.Define"/>), so that a mistake in a file is found there.</summary>
    protected internal virtual string? Problem() => null;

    /// <summary>For <see cref="Problem"/>: the first of these that is below 0 or no number.</summary>
    protected static string? NotBelowZero(params ReadOnlySpan<(string Name, double Value)> settings)
    {
        foreach (var (name, value) in settings)
            if (!(value >= 0) || !double.IsFinite(value)) return $"'{name}' must be 0 or more";
        return null;
    }

    /// <summary>
    /// Writes this behaviour's running state into a save. The default writes every non-public
    /// field of a simple type (numbers, bool, enums, strings, <see cref="Int3"/>, an
    /// <see cref="Agent"/> by id, and nullable versions of those) by name, which covers a
    /// behaviour that keeps its state as values. Configuration — public init properties — is
    /// not saved: it comes from the archetype. Override both methods for anything else.
    /// </summary>
    protected internal virtual void SaveState(BinaryWriter writer) => BehaviourState.Save(this, writer);

    /// <summary>Reads back what <see cref="SaveState"/> wrote. The brain's agents are in place by now.</summary>
    protected internal virtual void LoadState(BinaryReader reader, NpcBrain brain) => BehaviourState.Load(this, reader, brain);

    internal Behaviour Instantiate() => (Behaviour)MemberwiseClone();
}

/// <summary>Stands still; with a <see cref="Post"/>, walks back to it first and turns to <see cref="Facing"/>.</summary>
public sealed class Idle : Behaviour
{
    public Idle() { Priority = 1; }

    public Int3? Post { get; init; }
    /// <summary>Heading to hold at the post (radians, 0 faces +Z).</summary>
    public double? Facing { get; init; }

    public override double Score(NpcBrain brain) => Priority;

    public override void Update(NpcBrain brain, double dt)
    {
        if ((brain.Parameters.Post ?? Post) is { } post && brain.MoveTo(post) != MoveStatus.Arrived) return;
        if ((brain.Parameters.PostFacing ?? Facing) is { } f) brain.Face(f);
    }
}

/// <summary>A stop on a patrol: where, how long to wait there (seconds) and which way to look meanwhile.</summary>
public readonly record struct Waypoint(Int3 Cell, double Wait = 0, double? Facing = null);

/// <summary>Walks a list of waypoints in order, round and round or back and forth. A waypoint that cannot be reached is skipped.</summary>
public sealed class Patrol : Behaviour
{
    private int _index, _direction = 1, _failures;
    private double _wait, _rest;
    private bool _there;

    public Patrol() { Priority = 2; }

    public IReadOnlyList<Waypoint> Waypoints { get; init; } = Array.Empty<Waypoint>();
    /// <summary>True: after the last waypoint comes the first. False: back the way it came.</summary>
    public bool Loop { get; init; } = true;
    /// <summary>Seconds to stand still after every waypoint in turn proved unreachable, before trying again.</summary>
    public double RestSeconds { get; init; } = 5;

    /// <summary>The waypoint the NPC is heading for or waiting at.</summary>
    public int Index => _index;

    /// <summary>The route this NPC walks: its own (<see cref="NpcParameters.Waypoints"/>) if it has one.</summary>
    public IReadOnlyList<Waypoint> RouteOf(NpcBrain brain) => brain.Parameters.Waypoints ?? Waypoints;

    public override double Score(NpcBrain brain) => RouteOf(brain).Count > 0 ? Priority : 0;

    public override void Enter(NpcBrain brain) => _there = false;

    public override void Relocated(NpcBrain brain)
    {
        _there = false;
        _failures = 0;
        _rest = 0;
    }

    public override void Update(NpcBrain brain, double dt)
    {
        var Waypoints = RouteOf(brain);
        if (Waypoints.Count == 0) return;
        if (_index < 0 || _index >= Waypoints.Count)
        {
            _index = 0; // the route was replaced by a shorter one, or the file was damaged
            _there = false;
        }
        _direction = _direction < 0 ? -1 : 1;
        _failures = Math.Clamp(_failures, 0, Waypoints.Count);
        if (_rest > 0)
        {
            _rest -= dt;
            if (_rest > 0) return;
        }
        // Twice round at most: leaving a waypoint whose wait is over sets off for the next at once.
        for (int pass = 0; pass < 2; pass++)
        {
            var wp = Waypoints[_index];
            var status = brain.MoveTo(wp.Cell);
            if (status == MoveStatus.Failed)
            {
                Advance(Waypoints.Count);
                if (++_failures >= Waypoints.Count)
                {
                    _failures = 0; // nowhere to go at present: do not keep searching
                    _rest = RestSeconds;
                }
                return;
            }
            if (status != MoveStatus.Arrived) return;
            _failures = 0;

            if (!_there)
            {
                _there = true;
                _wait = wp.Wait;
                brain.Director.RaiseWaypoint(brain.Agent, _index);
                if (!brain.IsRunning(this)) return; // a handler reset the brain or took the NPC over
            }
            else _wait -= dt;
            if (wp.Facing is { } f) brain.Face(f);
            if (_wait > 0 || Waypoints.Count == 1) return;
            Advance(Waypoints.Count);
        }
    }

    private void Advance(int n)
    {
        _there = false;
        if (n <= 1) return;
        if (Loop) _index = (_index + 1) % n;
        else
        {
            if (_index + _direction < 0 || _index + _direction >= n) _direction = -_direction;
            _index += _direction;
        }
    }
}

/// <summary>Strolls between random spots of a square region, pausing at each.</summary>
public sealed class Wander : Behaviour
{
    private Int3? _target;
    private double _pause;

    public Wander() { Priority = 2; }

    public Int3 Centre { get; init; }
    /// <summary>Half the side of the region, in cells.</summary>
    public int Radius { get; init; } = 6;
    public double PauseMin { get; init; } = 1;
    public double PauseMax { get; init; } = 4;

    protected internal override string? Problem() => NotBelowZero(("radius", Radius), ("pauseMin", PauseMin), ("pauseMax", PauseMax)) ?? (PauseMin > PauseMax ? "'pauseMin' is more than 'pauseMax'" : null);

    public override double Score(NpcBrain brain) => Priority;

    public override void Enter(NpcBrain brain) => _target = null;

    public override void Relocated(NpcBrain brain) => _target = null;

    public override void Update(NpcBrain brain, double dt)
    {
        if (_target == null)
        {
            _pause -= dt;
            if (_pause > 0) return;
            _target = brain.RandomCellNear(brain.Parameters.Centre ?? Centre, brain.Parameters.Radius ?? Radius);
            if (_target == null) return;
        }
        var status = brain.MoveTo(_target.Value);
        if (status is MoveStatus.Arrived or MoveStatus.Failed)
        {
            _target = null;
            _pause = PauseMin + (PauseMax - PauseMin) * brain.RandomDouble();
        }
    }
}

/// <summary>
/// Goes to the brain's <see cref="NpcBrain.Interest"/> (a noise, a glimpse), looks around
/// there for a while, then lets it go. Gives up if getting there takes too long; if there is
/// no way there at all, looks towards it from where it stands.
/// </summary>
public sealed class Investigate : Behaviour
{
    private int _serial = -1;
    private Int3? _destination;
    private bool _arrived;
    private double _elapsed, _look, _turn;

    public Investigate() { Priority = 50; }

    /// <summary>Seconds spent looking around at the spot.</summary>
    public double LookSeconds { get; init; } = 4;
    /// <summary>Seconds between changes of direction while looking around.</summary>
    public double TurnSeconds { get; init; } = 1;
    /// <summary>Seconds after which the walk there is abandoned.</summary>
    public double GiveUpSeconds { get; init; } = 20;

    protected internal override string? Problem() => NotBelowZero(("lookSeconds", LookSeconds), ("turnSeconds", TurnSeconds), ("giveUpSeconds", GiveUpSeconds));

    public override double Score(NpcBrain brain) => brain.Interest != null ? Priority : 0;

    public override void Enter(NpcBrain brain) => _serial = -1;

    public override void Relocated(NpcBrain brain) => _serial = -1; // works out again how to get there, and whether it has

    public override void Update(NpcBrain brain, double dt)
    {
        if (brain.Interest is not { } interest) return;
        brain.KeepInterest(); // it gives the place up by its own clocks (GiveUpSeconds, LookSeconds)
        if (interest.Serial != _serial)
        {
            _serial = interest.Serial;
            _destination = Nav.SnapToStandable(brain.World, interest.Cell, wadeBonus: brain.Agent.WadeBonus, mover: brain.Agent);
            _arrived = false;
            _elapsed = 0;
        }

        if (!_arrived)
        {
            _elapsed += dt;
            var status = _destination is { } d ? brain.MoveTo(d) : MoveStatus.Failed;
            if (status is not (MoveStatus.Arrived or MoveStatus.Failed) && _elapsed < GiveUpSeconds) return;
            brain.StopMoving();
            _arrived = true;
            _look = LookSeconds;
            _turn = TurnSeconds;
            if (status != MoveStatus.Arrived) brain.FaceCell(interest.Cell);
            return;
        }

        _look -= dt;
        if (_look <= 0)
        {
            brain.ClearInterest();
            return;
        }
        _turn -= dt;
        if (_turn <= 0)
        {
            _turn = TurnSeconds;
            brain.Face(brain.Agent.Facing + (brain.RandomDouble() * 2 - 1) * 2.2);
        }
    }
}

public enum PursuitPhase
{
    /// <summary>Target in view: running at it.</summary>
    Chase,
    /// <summary>Lost sight: heading for where it was last seen.</summary>
    Track,
    /// <summary>Got there and found nothing: looking around nearby.</summary>
    Search,
}

/// <summary>
/// Goes after the brain's <see cref="NpcBrain.Threat"/>. While the target is in view the route
/// is renewed as it moves; next to it, <see cref="NpcDirector.Caught"/> is raised. Nothing of
/// that happens before the NPC's reaction time is over (<see cref="NpcArchetype.ReactionSeconds"/>). Out of view,
/// the NPC goes to where it last saw the target, searches around that spot and then gives up
/// (forgets the target), which lets a lower behaviour such as a patrol resume.
/// </summary>
public sealed class Pursue : Behaviour
{
    private Agent? _target;
    private Int3? _spot;
    private double _repath, _search, _catch, _pause;

    public Pursue() { Priority = 100; }

    /// <summary>Seconds between route renewals while chasing.</summary>
    public double RepathSeconds { get; init; } = 0.5;
    /// <summary>Seconds spent searching around the last known position.</summary>
    public double SearchSeconds { get; init; } = 8;
    /// <summary>How far from the last known position the search goes, in cells.</summary>
    public int SearchRadius { get; init; } = 5;
    /// <summary>Seconds between <see cref="NpcDirector.Caught"/> events while next to the target.</summary>
    public double CatchCooldown { get; init; } = 1;

    public PursuitPhase Phase { get; private set; }

    protected internal override string? Problem() => NotBelowZero(("repathSeconds", RepathSeconds), ("searchSeconds", SearchSeconds), ("searchRadius", SearchRadius), ("catchCooldown", CatchCooldown));

    public override double Score(NpcBrain brain) => brain.Threat != null ? Priority : 0;

    public override void Enter(NpcBrain brain) => _target = null;

    public override void Relocated(NpcBrain brain)
    {
        _spot = null;
        _repath = 0;
    }

    public override void Update(NpcBrain brain, double dt)
    {
        if (brain.Threat is not { } threat) return;
        var target = threat.Target;
        if (target != _target)
        {
            _target = target;
            Phase = threat.Visible ? PursuitPhase.Chase : PursuitPhase.Track;
            _repath = _catch = 0;
        }
        if (threat.ReactionLeft > 0)
        {
            // Only just recognised: it looks, and does nothing yet.
            if (threat.Visible) brain.FaceTowards(target.X, target.Z);
            return;
        }
        _catch -= dt;

        if (threat.Visible)
        {
            Phase = PursuitPhase.Chase;
            if (brain.Director.IsAdjacent(brain.Agent, target))
            {
                brain.StopMoving();
                brain.FaceTowards(target.X, target.Z);
                if (_catch <= 0)
                {
                    _catch = CatchCooldown;
                    brain.Director.RaiseCaught(brain.Agent, target);
                }
                return;
            }
            _repath -= dt;
            if (_repath <= 0 || !brain.Agent.Moving)
            {
                _repath = RepathSeconds;
                brain.MoveBeside(target.Cell);
            }
            return;
        }

        if (Phase == PursuitPhase.Chase) Phase = PursuitPhase.Track;
        if (Phase == PursuitPhase.Track)
        {
            var status = brain.MoveTo(threat.LastKnownCell);
            if (status is not (MoveStatus.Arrived or MoveStatus.Failed)) return;
            Phase = PursuitPhase.Search;
            _search = SearchSeconds;
            _spot = null;
            _pause = 0;
            return;
        }

        _search -= dt;
        if (_search <= 0)
        {
            brain.Forget(target);
            return;
        }
        if (_spot == null)
        {
            _pause -= dt;
            if (_pause > 0) return;
            _spot = brain.RandomCellNear(threat.LastKnownCell, SearchRadius);
            if (_spot == null) return;
        }
        if (brain.MoveTo(_spot.Value) is MoveStatus.Arrived or MoveStatus.Failed)
        {
            _spot = null;
            _pause = 1;
            brain.Face(brain.Agent.Facing + (brain.RandomDouble() * 2 - 1) * 2.2);
        }
    }
}

/// <summary>
/// Keeps away from the brain's <see cref="NpcBrain.Threat"/>: while the enemy is nearer than
/// <see cref="SafeDistance"/> it heads for the spot around it that is farthest from the enemy.
/// Once far enough and out of sight for <see cref="CalmSeconds"/> it forgets the enemy.
/// </summary>
public sealed class Flee : Behaviour
{
    private Int3? _destination, _dead;
    private double _repick, _calm;

    public Flee() { Priority = 120; }

    /// <summary>The distance to the enemy it tries to keep, metres.</summary>
    public double SafeDistance { get; init; } = 10;
    /// <summary>How far ahead it picks a spot to run to, cells.</summary>
    public int StepDistance { get; init; } = 6;
    /// <summary>Seconds between reconsidering where to run.</summary>
    public double RepickSeconds { get; init; } = 1;
    public double CalmSeconds { get; init; } = 5;

    protected internal override string? Problem() => NotBelowZero(("safeDistance", SafeDistance), ("stepDistance", StepDistance), ("repickSeconds", RepickSeconds), ("calmSeconds", CalmSeconds));

    public override double Score(NpcBrain brain) => brain.Threat != null ? Priority : 0;

    public override void Enter(NpcBrain brain)
    {
        _destination = _dead = null;
        _repick = _calm = 0;
    }

    public override void Relocated(NpcBrain brain)
    {
        _destination = _dead = null;
        _repick = 0;
    }

    public override void Update(NpcBrain brain, double dt)
    {
        if (brain.Threat is not { } threat) return;
        var me = brain.Agent;
        double tx, tz;
        if (threat.Visible) (tx, tz) = (threat.Target.X, threat.Target.Z);
        else (tx, tz) = (threat.LastKnownCell.X + 0.5, threat.LastKnownCell.Z + 0.5);
        double distance = Math.Sqrt((tx - me.X) * (tx - me.X) + (tz - me.Z) * (tz - me.Z));

        if (distance >= SafeDistance)
        {
            if (threat.Visible) _calm = 0;
            else if ((_calm += dt) >= CalmSeconds) brain.Forget(threat.Target);
            return;
        }
        _calm = 0;

        _repick -= dt;
        if (_destination == null || _repick <= 0)
        {
            _repick = RepickSeconds;
            _destination = Pick(brain, tx, tz, distance);
        }
        if (_destination is not { } goal) return;
        var status = brain.MoveTo(goal);
        if (status == MoveStatus.Failed) _dead = goal;
        if (status is MoveStatus.Failed or MoveStatus.Arrived) _destination = null;
    }

    /// <summary>
    /// Where to run: among the cells that can be walked to with a small budget, one that is
    /// clearly farther from the enemy than here and that the enemy could not reach first even
    /// in a straight line. Cells at the edge of the budget — from where the way goes on —
    /// are preferred, which keeps it out of alcoves and blind corridors shorter than the budget.
    /// </summary>
    private Int3? Pick(NpcBrain brain, double tx, double tz, double distance)
    {
        var me = brain.Agent;
        // In action points: StepDistance straight steps, and half as much again for going round things.
        int budget = StepDistance * (Nav.OrthogonalStepPoints + 1);
        var costs = brain.Sim.WalkCosts(me.Cell, budget, me, maxExpanded: 600);

        Int3? best = null;
        double bestDistance = distance + 0.5; // only somewhere clearly better than staying put
        bool bestOpen = false;
        int bestCost = 0;
        foreach (var (c, cost) in costs)
        {
            if (cost == 0 || c == _dead) continue;
            double d = Math.Sqrt((c.X + 0.5 - tx) * (c.X + 0.5 - tx) + (c.Z + 0.5 - tz) * (c.Z + 0.5 - tz));
            if (d <= distance + 0.5 || d * Nav.OrthogonalStepPoints <= cost || brain.Sim.Shuns(me, c)) continue;
            bool open = cost > budget - Nav.DiagonalStepPoints;
            if (best is { } b)
            {
                if (open != bestOpen)
                {
                    if (!open) continue;
                }
                else if (d != bestDistance)
                {
                    if (d < bestDistance) continue;
                }
                else if (cost != bestCost)
                {
                    if (cost > bestCost) continue;
                }
                // The order cells come out of the search in must not matter.
                else if ((c.Y, c.Z, c.X).CompareTo((b.Y, b.Z, b.X)) >= 0) continue;
            }
            (best, bestDistance, bestOpen, bestCost) = (c, d, open, cost);
        }
        return best;
    }
}

/// <summary>Stays near another agent: when further than <see cref="Distance"/> cells away, walks up beside it.</summary>
public sealed class Follow : Behaviour
{
    private double _repath;

    public Follow() { Priority = 3; }

    public Agent? Leader { get; init; }
    public int Distance { get; init; } = 2;
    public double RepathSeconds { get; init; } = 0.5;

    protected internal override string? Problem() => NotBelowZero(("distance", Distance), ("repathSeconds", RepathSeconds));

    public override double Score(NpcBrain brain) => (brain.Parameters.Leader ?? Leader) is { Gone: false } ? Priority : 0;

    public override void Enter(NpcBrain brain) => _repath = 0;

    public override void Update(NpcBrain brain, double dt)
    {
        if ((brain.Parameters.Leader ?? Leader) is not { } leader) return;
        Int3 a = brain.Agent.Cell, b = leader.Cell;
        long apart = Math.Max(Math.Max(Math.Abs((long)a.X - b.X), Math.Abs((long)a.Z - b.Z)), Math.Abs((long)a.Y - b.Y));
        _repath -= dt;
        if (apart <= Distance)
        {
            if (!brain.Agent.Moving) brain.FaceTowards(leader.X, leader.Z);
            return;
        }
        if (_repath > 0 && brain.Agent.Moving) return;
        _repath = RepathSeconds;
        brain.MoveBeside(Simulation.OccupiedCell(leader));
    }
}

/// <summary>
/// The hook for whatever a game lets NPCs use: goes to a cell supplied by the game and, once
/// within reach, calls the game's <see cref="Interact"/> at every think until
/// <see cref="Target"/> returns null or another cell. The engine knows nothing about what is
/// there: a door, a lever, a machine, a seat.
/// </summary>
public sealed class GoToAndInteract : Behaviour
{
    private Int3? _target;

    public GoToAndInteract() { Priority = 10; }

    /// <summary>Where this NPC wants to do something now, or null for nowhere. Asked at every think.</summary>
    public Func<NpcBrain, Int3?> Target { get; init; } = _ => null;
    /// <summary>Called with the target cell while the NPC stands within reach of it.</summary>
    public Action<NpcBrain, Int3> Interact { get; init; } = (_, _) => { };
    /// <summary>1: from a neighbouring cell with nothing in between (the target need not be walkable). 0: standing on the cell.</summary>
    public int Reach { get; init; } = 1;

    public override double Score(NpcBrain brain) => (_target = Target(brain)) != null ? Priority : 0;

    public override void Update(NpcBrain brain, double dt)
    {
        if (_target is not { } target) return;
        var status = Reach <= 0 ? brain.MoveTo(target) : brain.MoveBeside(target);
        if (status != MoveStatus.Arrived) return;
        if (Reach > 0) brain.FaceCell(target);
        Interact(brain, target);
    }
}
