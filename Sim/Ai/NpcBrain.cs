namespace Sim.Ai;

/// <summary>How worked up an NPC is. Games hang music, icons and rules on changes of it.</summary>
public enum AlertLevel
{
    /// <summary>Nothing noticed.</summary>
    Calm,
    /// <summary>Heard or glimpsed something and wants to know what.</summary>
    Suspicious,
    /// <summary>Knows of an enemy.</summary>
    Alert,
}

/// <summary>Who decides what an NPC does.</summary>
public enum BrainControl : byte
{
    /// <summary>Its brain: it senses, thinks and acts, and in turn-based mode takes and ends its own turns.</summary>
    Ai,
    /// <summary>Nobody (stunned, asleep): it neither senses nor acts, and in turn-based mode its turns are passed for it.</summary>
    Passes,
    /// <summary>
    /// The game (a scripted scene, a possessed guard): the brain neither senses nor acts and
    /// in turn-based mode does NOT end the agent's turn — the game gives the orders and calls
    /// <see cref="Simulation.EndTurn"/> itself, as for one of the player's agents.
    /// </summary>
    External,
}

/// <summary>What became of a request to walk somewhere.</summary>
public enum MoveStatus
{
    /// <summary>Standing on the cell.</summary>
    Arrived,
    /// <summary>On the way.</summary>
    Moving,
    /// <summary>Not walking yet: waiting for a path search, or (turn-based) out of action points.</summary>
    Pending,
    /// <summary>There is no route, or (turn-based) somebody else holds the cell.</summary>
    Failed,
}

public enum InterestKind : byte
{
    Noise,
    Glimpse,
    /// <summary>Something that is not as it should be: a stimulus the game raised, or an expectation that did not hold.</summary>
    Oddity,
}

internal static class Numbers
{
    /// <summary>A length of time as the AI counts with it: never negative, never not-a-number, never endless.</summary>
    public static double Seconds(double value) => value > 0 ? Math.Min(value, 1e12) : 0;

    public static double Finite(double value, string what) =>
        double.IsFinite(value) ? value : throw new ArgumentOutOfRangeException(what, value, "Must be a finite number");

    /// <summary>A loudness: any number, but a number. (0 or less is simply silent.)</summary>
    public static double Loudness(double value, string what) =>
        double.IsNaN(value) || double.IsPositiveInfinity(value)
            ? throw new ArgumentOutOfRangeException(what, value, "A loudness must be a finite number") : value;

    /// <summary>
    /// A name that goes into a save: text that comes back from a file as it went in. Half a
    /// surrogate pair does not — two such names would come back as one and the same.
    /// </summary>
    public static string Name(string value, string what)
    {
        ArgumentNullException.ThrowIfNull(value, what);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1])) i++;
            else if (char.IsSurrogate(c)) throw new ArgumentException("A name must be well-formed text (it holds half a surrogate pair)", what);
        }
        return value;
    }

    /// <summary>a + b for counts of ticks, stopping at the largest number instead of wrapping round.</summary>
    public static long Later(long a, long b) => b > 0 && a > long.MaxValue - b ? long.MaxValue : a + b;
}

/// <summary>A place an NPC wants to have a look at. <paramref name="Since"/> is the <see cref="NpcDirector.Clock"/> at which it took the interest.</summary>
public sealed record Interest(Int3 Cell, InterestKind Kind, Agent? Source, int Serial, long Since = 0);

/// <summary>Tuning of one NPC's eyes and ears.</summary>
public sealed record SenseConfig
{
    public static readonly SenseConfig Default = new();

    /// <summary>Width of the view wedge, radians.</summary>
    public double FovRadians { get; init; } = 110 * Math.PI / 180;
    /// <summary>How far the NPC sees, metres.</summary>
    public double ViewRange { get; init; } = 14;
    /// <summary>Within this distance an enemy in plain view is noticed whichever way the NPC faces. 0 turns it off.</summary>
    public double ProximityRange { get; init; } = 1.5;
    /// <summary>
    /// How much of an enemy's noticeability is left to this NPC in complete darkness, 0 to 1
    /// (see <see cref="Perception.Noticeability(double, double, byte, double)"/>): 0.1 for
    /// ordinary eyes, more for a cat or a guard with a lamp of its own, 0 for one who is blind without light.
    /// </summary>
    public double DarkNoticeability { get; init; } = Perception.DarkNoticeability;
    /// <summary>
    /// Light (0 to 255) below which this NPC sees nothing at all, however near; 0 (the default)
    /// for no such limit. Does not apply within <see cref="ProximityRange"/>.
    /// </summary>
    public int MinLight { get; init; }
    /// <summary>Awareness gained per second at noticeability 1 (awareness runs from 0 to 1).</summary>
    public double AwarenessGain { get; init; } = 2;
    /// <summary>Awareness lost per second while the target is out of sight.</summary>
    public double AwarenessDecay { get; init; } = 0.25;
    /// <summary>Awareness at which the NPC becomes suspicious and goes to look.</summary>
    public double SuspiciousAt { get; init; } = 0.4;
    /// <summary>
    /// How noticeable (0 to 1, conspicuousness × <see cref="NpcBrain.NoticeabilityOf(Int3)"/>) something out of
    /// place must be to catch this NPC's eye: stimuli and broken expectations. 0.2 sees a
    /// plain thing in full light to about nine tenths of the view range, and in the dark not at all.
    /// </summary>
    public double StimulusThreshold { get; init; } = 0.2;
    /// <summary>A noise must arrive louder than this to be heard.</summary>
    public double HearingThreshold { get; init; }
    /// <summary>Seconds after which a known enemy that was not seen again is forgotten, if no behaviour gave up earlier.</summary>
    public double MemorySeconds { get; init; } = 30;
}

/// <summary>What an NPC knows about one other agent.</summary>
public sealed class Percept
{
    internal Percept(Agent target) => Target = target;

    public Agent Target { get; }
    /// <summary>0 (unnoticed) to 1 (recognised). Fills with noticeability while in view, drains out of view.</summary>
    public double Awareness { get; internal set; }
    /// <summary>In view at the last look.</summary>
    public bool Visible { get; internal set; }
    /// <summary>Recognised as an enemy: awareness reached 1, or an ally raised the alarm. Stays until forgotten.</summary>
    public bool Detected { get; internal set; }
    /// <summary>
    /// The NPC has had this enemy in view itself while knowing it for one, at least once since
    /// it came to know of it. False for an enemy it has only been told about (a shout,
    /// <see cref="NpcBrain.Reveal"/>) and has not set eyes on yet; the first time it does,
    /// <see cref="NpcDirector.TargetSighted"/> is raised.
    /// </summary>
    public bool Sighted { get; internal set; }
    /// <summary>Known as an enemy from what others said only: <see cref="Detected"/> but never <see cref="Sighted"/>.</summary>
    public bool KnownByReportOnly => Detected && !Sighted;
    /// <summary>Where the target was when last seen (or reported).</summary>
    public Int3 LastKnownCell { get; internal set; }
    /// <summary><see cref="NpcDirector.Clock"/> at that moment.</summary>
    public long LastSeen { get; internal set; }
    /// <summary>
    /// Seconds still to pass before the NPC acts on having recognised this enemy: it starts at
    /// <see cref="NpcArchetype.ReactionSeconds"/> when the target becomes <see cref="Detected"/>
    /// and runs down at every look after that. While it is above 0 the built-in <see cref="Pursue"/>
    /// neither sets off nor raises <see cref="NpcDirector.Caught"/>.
    /// </summary>
    public double ReactionLeft { get; internal set; }
    /// <summary>The simulation's tick in which that reaction began, or -1. A look in that same tick does not count it down.</summary>
    internal long ReactionSince = -1;
}

/// <summary>
/// A kind of NPC as data: its senses and the behaviours its brain chooses between.
/// The behaviours listed are templates; every NPC gets its own copies.
/// </summary>
public sealed record NpcArchetype
{
    private readonly string _name = "npc";
    private readonly SenseConfig _senses = SenseConfig.Default;
    private readonly IReadOnlyList<Behaviour> _behaviours = Array.Empty<Behaviour>();
    private readonly double _shoutLoudness;

    /// <summary>What saved NPCs find their archetype by. Must be well-formed text.</summary>
    public string Name
    {
        get => _name;
        init => _name = Numbers.Name(value, nameof(Name));
    }
    public SenseConfig Senses
    {
        get => _senses;
        init => _senses = value ?? throw new ArgumentNullException(nameof(Senses));
    }
    /// <summary>The behaviours, as templates. The list is copied: changing the one given afterwards changes nothing.</summary>
    public IReadOnlyList<Behaviour> Behaviours
    {
        get => _behaviours;
        init
        {
            ArgumentNullException.ThrowIfNull(value, nameof(Behaviours));
            var copy = value.ToArray();
            if (Array.IndexOf(copy, null) >= 0) throw new ArgumentNullException(nameof(Behaviours), "A behaviour in the list is null");
            _behaviours = copy;
        }
    }
    /// <summary>
    /// On recognising an enemy by sight the NPC shouts this loud (metres of reach) to alert
    /// allies. 0 or less: stays quiet. Must be a finite number.
    /// </summary>
    public double ShoutLoudness
    {
        get => _shoutLoudness;
        init => _shoutLoudness = Numbers.Loudness(value, nameof(ShoutLoudness));
    }
    /// <summary>Real time: the NPC looks and thinks once every this many ticks.</summary>
    public int ThinkInterval { get; init; } = 6;
    /// <summary>Turn-based: how many seconds of waiting, looking and searching one of its turns stands for.</summary>
    public double TurnSeconds { get; init; } = 2;
    /// <summary>
    /// Seconds between recognising an enemy (or being told of one) and doing anything about it:
    /// the moment a player has to get away after being spotted. The enemy is known at once
    /// (<see cref="NpcDirector.TargetSpotted"/>, the alert level, the shout); only the hostile
    /// act waits. Counted at the NPC's looks, so it never ends in the tick it began. 0: none.
    /// </summary>
    public double ReactionSeconds { get; init; } = 0.5;
    /// <summary>
    /// How the NPC shares with its team what it finds out of order (<see cref="NpcBrain.Expect"/>), so that each
    /// thing is noticed and reported once: <see cref="Telling.ByRadio"/> is the simplest. Null, the
    /// default, keeps to itself: it tells nobody and is told nothing.
    /// </summary>
    public Telling? Tells { get; init; }
}

/// <summary>
/// What one NPC has of its own where its archetype leaves a choice: its route, its post, the
/// area it strolls in, whom it follows. Whatever is set here is used by that NPC's behaviours
/// in place of the value in the behaviour's own configuration; whatever is left null is not.
/// So one "guard" archetype serves any number of guards, each given its route when it is
/// added (<see cref="NpcDirector.Add"/>) or later (<see cref="NpcBrain.Parameters"/>). Saved with the brain.
/// </summary>
public sealed record NpcParameters
{
    public static readonly NpcParameters None = new();

    /// <summary>The route of <see cref="Patrol"/>.</summary>
    public IReadOnlyList<Waypoint>? Waypoints { get; init; }
    /// <summary>The post of <see cref="Idle"/>.</summary>
    public Int3? Post { get; init; }
    /// <summary>The heading held at the post (radians, 0 faces +Z).</summary>
    public double? PostFacing { get; init; }
    /// <summary>The middle of the region of <see cref="Wander"/>.</summary>
    public Int3? Centre { get; init; }
    /// <summary>Half the side of that region, in cells.</summary>
    public int? Radius { get; init; }
    /// <summary>The agent <see cref="Follow"/> stays near.</summary>
    public Agent? Leader { get; init; }
    /// <summary>Cells to work on, for behaviours that take a list of them.</summary>
    public IReadOnlyList<Int3>? Cells { get; init; }
    /// <summary>The agent a behaviour is about (whom to watch for, whom to greet), where it takes one.</summary>
    public Agent? Subject { get; init; }

    /// <summary>
    /// Throws for values that make no sense (and could not be saved): waits and headings that
    /// are not finite numbers, a negative radius. Returns a copy with lists of its own, so
    /// that what was checked is what stays: a list changed by its owner afterwards changes nothing here.
    /// </summary>
    internal NpcParameters Checked()
    {
        if (Waypoints != null)
            foreach (var wp in Waypoints)
            {
                Numbers.Finite(wp.Wait, nameof(Waypoints));
                if (wp.Facing is { } f) Numbers.Finite(f, nameof(Waypoints));
            }
        if (PostFacing is { } facing) Numbers.Finite(facing, nameof(PostFacing));
        if (Radius < 0) throw new ArgumentOutOfRangeException(nameof(Radius), Radius, "Must not be negative");
        // Agents are saved by id; one that was never spawned by a simulation has none to save.
        if (Leader is { Id: < 0 }) throw new ArgumentException("The leader is not an agent of a simulation", nameof(Leader));
        if (Subject is { Id: < 0 }) throw new ArgumentException("The subject is not an agent of a simulation", nameof(Subject));
        var kept = WithoutGone();
        if (Waypoints == null && Cells == null) return kept;
        return kept with { Waypoints = Waypoints?.ToArray(), Cells = Cells?.ToArray() };
    }

    /// <summary>
    /// Without agents that have left for good, as a save would bring it back: the behaviour
    /// then goes by what its archetype says, as if none had been given.
    /// </summary>
    internal NpcParameters WithoutGone() =>
        Leader is not { Gone: true } && Subject is not { Gone: true } ? this
        : this with { Leader = Leader is { Gone: true } ? null : Leader, Subject = Subject is { Gone: true } ? null : Subject };
}

/// <summary>
/// One NPC's mind: what it perceives, how alert it is and which behaviour is running.
/// Behaviours act through it (<see cref="MoveTo"/>, <see cref="Face"/>, …) and never order the agent directly.
/// </summary>
public sealed partial class NpcBrain
{
    private readonly List<Behaviour> _behaviours = new();
    private readonly List<Percept> _percepts = new();
    private int _interestSerial;

    private Int3? _moveGoal;
    internal bool MovePending, MoveQueued;
    private bool _moveFailed;
    private long _moveFailedAt;

    private NpcParameters _parameters = NpcParameters.None;

    /// <summary>
    /// This NPC's own settings, taking the place of what its archetype's behaviours are
    /// configured with. May be replaced at any time; behaviours read it at every think.
    /// </summary>
    public NpcParameters Parameters
    {
        get => _parameters;
        set => _parameters = (value ?? NpcParameters.None).Checked();
    }

    internal NpcBrain(NpcDirector director, Agent agent, NpcArchetype archetype, NpcParameters? parameters = null)
    {
        Director = director;
        Agent = agent;
        Archetype = archetype;
        _parameters = (parameters ?? NpcParameters.None).Checked();
        foreach (var b in archetype.Behaviours) _behaviours.Add(b.Instantiate());
    }

    public NpcDirector Director { get; }
    public Agent Agent { get; }
    public NpcArchetype Archetype { get; }
    public Simulation Sim => Director.Sim;
    public World World => Director.Sim.World;
    public SenseConfig Senses => Archetype.Senses;

    private BrainControl _control = BrainControl.Ai;
    private Int3? _besideTarget;
    private int _besideRejected;
    private long _besideRetryAt;

    /// <summary>The brain was taken off its agent; nothing may act through it any more.</summary>
    internal bool Removed;
    // Counts resets. With Removed and Driven it tells code that has just called out to the
    // game — an event, a behaviour's own function — whether the brain it was working on is
    // still the same and still in charge.
    private int _epoch;

    private bool Interrupted(int epoch) => Removed || !Driven || _epoch != epoch;

    /// <summary>
    /// Is this behaviour object the one this brain is running, with the brain in charge of its
    /// agent? A behaviour that raises an event or calls a function of the game in the middle
    /// of its <see cref="Sim.Ai.Behaviour.Update"/> asks this afterwards before it acts on:
    /// the handler may have reset the brain, removed it, loaded a file or taken the NPC over.
    /// </summary>
    public bool IsRunning(Behaviour behaviour) => !Removed && Driven && ReferenceEquals(Current, behaviour);

    /// <summary>
    /// Who drives the NPC. Taken out of the brain's hands (<see cref="BrainControl.Passes"/>,
    /// <see cref="BrainControl.External"/>) it stops sensing and deciding and any walk it had
    /// asked for but not begun is dropped; the agent keeps whatever order it is carrying out.
    /// What the brain knew stays as it was until it is in charge again.
    /// </summary>
    public BrainControl Control
    {
        get => _control;
        set
        {
            if (value > BrainControl.External) throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown kind of control");
            _control = value;
            if (value == BrainControl.Ai) return;
            CancelRequests();
            UpToDateWith = null; // what its team hears meanwhile it does not
        }
    }

    /// <summary>
    /// True while the brain is in charge (<see cref="BrainControl.Ai"/>). Setting it to false
    /// is <see cref="BrainControl.Passes"/>: in turn-based mode the NPC's turns are passed for
    /// it. To give the orders yourself there, set <see cref="Control"/> to <see cref="BrainControl.External"/>.
    /// </summary>
    public bool Enabled
    {
        get => _control == BrainControl.Ai;
        set => Control = value ? BrainControl.Ai : BrainControl.Passes;
    }

    /// <summary>Is this brain in charge? Never for an agent on the player's team.</summary>
    public bool Driven => Enabled && Agent.Present && Agent.Team != Factions.Player;

    public IReadOnlyList<Behaviour> Behaviours => _behaviours;
    /// <summary>The behaviour that ran at the last think.</summary>
    public Behaviour? Current { get; private set; }
    public AlertLevel Alert { get; internal set; }

    public IReadOnlyList<Percept> Percepts => _percepts;
    /// <summary>The recognised enemy the NPC is concerned with, if any.</summary>
    public Percept? Threat { get; private set; }
    /// <summary>True while the NPC has only just recognised its <see cref="Threat"/> and has not reacted yet. See <see cref="NpcArchetype.ReactionSeconds"/>.</summary>
    public bool Reacting => Threat is { ReactionLeft: > 0 };
    /// <summary>The place the NPC wants to look at, if any.</summary>
    public Interest? Interest { get; private set; }
    internal const InterestKind LastInterestKind = InterestKind.Oddity;

    public T? Behaviour<T>() where T : Behaviour
    {
        foreach (var b in _behaviours)
            if (b is T t) return t;
        return null;
    }

    public Percept? PerceptOf(Agent target)
    {
        foreach (var p in _percepts)
            if (p.Target == target) return p;
        return null;
    }

    public double AwarenessOf(Agent target) => PerceptOf(target)?.Awareness ?? 0;

    /// <summary>
    /// Gives the NPC somewhere to look. Has no effect while it knows of an enemy, nor while
    /// that place and kind is its interest already. An interest that nothing lets go of
    /// (<see cref="ClearInterest"/>; <see cref="Investigate"/> does when it has looked) is
    /// forgotten after <see cref="SenseConfig.MemorySeconds"/>, as an enemy not seen again is.
    /// </summary>
    public void SetInterest(Int3 cell, InterestKind kind, Agent? source = null)
    {
        if (kind > LastInterestKind) throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown kind of interest");
        if (Threat != null) return;
        if (Interest is { } i && i.Cell == cell && i.Kind == kind) return;
        if (source is { Gone: true }) source = null; // the place stays a place to look at
        Interest = new Interest(cell, kind, source, ++_interestSerial, Director.Clock);
    }

    /// <summary>
    /// Keeps the interest in mind for another <see cref="SenseConfig.MemorySeconds"/> from now.
    /// For a behaviour that is busy with it, called at every think for as long as it is
    /// (<see cref="Investigate"/> does, on the way there and while it looks around): a walk
    /// longer than the memory then does not end halfway. Nothing else renews it — an NPC that
    /// happens to walk that way for another reason forgets all the same.
    /// </summary>
    public void KeepInterest()
    {
        if (Interest is { } i && i.Since != Director.Clock) Interest = i with { Since = Director.Clock };
    }

    /// <summary>As <see cref="SetInterest"/>, but something new at the place of its present interest counts as new.</summary>
    internal bool TakeInterest(Int3 cell, InterestKind kind, Agent? source)
    {
        if (Threat != null) return false;
        if (source is { Gone: true }) source = null;
        Interest = new Interest(cell, kind, source, ++_interestSerial, Director.Clock);
        return true;
    }

    public void ClearInterest() => Interest = null;

    /// <summary>Does this NPC's team regard the other agent as an enemy?</summary>
    public bool IsEnemy(Agent other) =>
        other != Agent && other.Present && other.Team != Agent.Team && Sim.Factions.Get(Agent.Team, other.Team) == Relation.Hostile;

    /// <summary>
    /// Makes an enemy known to the NPC without it having recognised them itself (an alarm, a
    /// script). Returns false and does nothing if the NPC's team is not hostile to the target:
    /// being told about somebody does not make them an enemy.
    /// </summary>
    public bool Reveal(Agent target, Int3 lastKnownCell)
    {
        if (!IsEnemy(target)) return false;
        var p = PerceptOf(target);
        if (p == null) _percepts.Add(p = new Percept(target));
        if (p.Visible)
        {
            // It is looking at them already: now it knows what it is looking at.
            p.Awareness = 1;
        }
        else
        {
            p.LastKnownCell = lastKnownCell;
            p.LastSeen = Director.Clock;
        }
        if (!p.Detected)
        {
            p.ReactionLeft = Numbers.Seconds(Archetype.ReactionSeconds);
            p.ReactionSince = Sim.Tick;
        }
        p.Detected = true;
        Interest = null;
        PickThreat();
        if (p.Visible && !p.Sighted)
        {
            p.Sighted = true;
            Director.RaiseSighted(Agent, target, told: true);
        }
        return true;
    }

    /// <summary>Drops everything known about a target; the NPC calms down if that was its only worry.</summary>
    public void Forget(Agent target)
    {
        var p = PerceptOf(target);
        if (p == null) return;
        _percepts.Remove(p);
        bool known = p.Detected;
        if (Threat == p) Threat = null;
        PickThreat();
        if (known) Director.RaiseGaveUp(Agent, target);
    }

    // ---- acting ----

    /// <summary>
    /// Asks to walk to a cell and says how that is going. Meant to be called at every think for
    /// as long as the NPC should be heading there: repeating a request costs nothing. Path
    /// searches are rationed by the director in real time; in turn-based mode the order is given
    /// at once and reaches as far as the action points allow.
    /// </summary>
    public MoveStatus MoveTo(Int3 goal)
    {
        var agent = Agent;
        if (_work != WorkKind.None) StopWorking(); // walking somewhere else ends a job
        if (agent.Cell == goal && !agent.Moving)
        {
            CancelMove();
            return MoveStatus.Arrived;
        }

        bool turns = Sim.Mode == TimeMode.TurnBased;
        if (_moveGoal == goal && !turns)
        {
            if (_moveFailed)
            {
                if (Director.Clock - _moveFailedAt < NpcDirector.RetryTicks) return MoveStatus.Failed;
            }
            else if (MovePending) return MoveStatus.Pending;
            else if (Sim.UnderWayTo(agent) == goal) return MoveStatus.Moving;
        }

        _moveGoal = goal;
        _moveFailed = false;
        if (turns)
        {
            if (Sim.ActiveAgent != agent) return MoveStatus.Pending;
            if (agent.Moving && agent.Goal == goal) return MoveStatus.Moving;
            Director.PathSearches++;
            if (Sim.OrderMove(agent, goal)) return agent.Moving ? MoveStatus.Moving : MoveStatus.Pending;
            return Sim.PathCost(agent, goal) == null ? MoveStatus.Failed : MoveStatus.Pending;
        }

        MovePending = true;
        Director.QueueMove(this);
        return MoveStatus.Pending;
    }

    /// <summary>Carries out a queued request; called by the director within its path budget.</summary>
    internal void ExecuteMove()
    {
        MovePending = false;
        if (_moveGoal is not { } goal) return;
        if (!Sim.OrderMove(Agent, goal, Director.PathBudget(Agent, goal)))
        {
            _moveFailed = true;
            _moveFailedAt = Director.Clock;
        }
    }

    internal void CancelMove()
    {
        MovePending = false;
        _moveGoal = null;
        _moveFailed = false;
    }

    /// <summary>
    /// Asks to walk up beside a cell (which need not be walkable itself: a machine, another
    /// agent's cell) and says how that is going; call it at every think like <see cref="MoveTo"/>.
    /// It heads for the nearest free side, and when there is no way to that one tries the
    /// next, so a target with one blocked side is still reached. <see cref="MoveStatus.Failed"/>
    /// means every side was tried in vain; they are tried again after a pause.
    /// </summary>
    public MoveStatus MoveBeside(Int3 target)
    {
        if (_besideTarget != target)
        {
            _besideTarget = target;
            _besideRejected = 0;
            _besideRetryAt = 0;
        }
        bool turns = Sim.Mode == TimeMode.TurnBased;
        if (!turns && Director.Clock < _besideRetryAt) return MoveStatus.Failed;

        if (Director.ApproachCell(Agent, target, _besideRejected) is not { } side)
        {
            if (_besideRejected != 0)
            {
                _besideRejected = 0; // all tried: start over, but not straight away
                _besideRetryAt = Director.Clock + NpcDirector.RetryTicks;
            }
            return MoveStatus.Failed;
        }
        var status = MoveTo(side);
        if (status != MoveStatus.Failed) return status;
        _besideRejected |= NpcDirector.SideBit(target, side);
        return MoveStatus.Pending; // another side at the next think
    }

    /// <summary>Stops walking (after the step in progress) and drops any request to walk. See <see cref="Stop"/> to end work as well.</summary>
    public void StopMoving()
    {
        CancelMove();
        _besideTarget = null;
        if (Sim.UnderWayTo(Agent) != null) Sim.Stop(Agent);
    }

    /// <summary>
    /// Turns to a heading (radians, 0 faces +Z). Ignored while walking, which sets the facing
    /// itself, for somebody who has been told what to look at (<see cref="Simulation.OrderLook"/>), and for a
    /// heading that is not a finite number: that is no direction to face.
    /// </summary>
    public void Face(double facing)
    {
        if (!Agent.Moving && Agent.Look == null && double.IsFinite(facing)) Agent.Facing = Math.IEEERemainder(facing, 2 * Math.PI);
    }

    public void FaceTowards(double x, double z)
    {
        double dx = x - Agent.X, dz = z - Agent.Z;
        if (dx * dx + dz * dz > 1e-8) Face(Math.Atan2(dx, dz));
    }

    public void FaceCell(Int3 cell) => FaceTowards(cell.X + 0.5, cell.Z + 0.5);

    /// <summary>Deterministic random number in [0, bound), from the director's seeded generator.</summary>
    public int Random(int bound) => Director.NextRandom(bound);
    /// <summary>Deterministic random number in [0, 1).</summary>
    public double RandomDouble() => Director.NextDouble();

    /// <summary>A random standable cell within <paramref name="radius"/> cells (a square) of a cell, or null if a few tries found none.</summary>
    public Int3? RandomCellNear(Int3 centre, int radius)
    {
        for (int i = 0; i < 4; i++)
        {
            int x = centre.X + Random(2 * radius + 1) - radius;
            int z = centre.Z + Random(2 * radius + 1) - radius;
            if (Nav.SnapToStandable(World, new Int3(x, centre.Y, z), 1, Agent.WadeBonus) is { } c
                && Math.Abs((long)c.X - centre.X) <= radius && Math.Abs((long)c.Z - centre.Z) <= radius) return c;
        }
        return null;
    }

    public double DistanceTo(Agent other)
    {
        double dx = other.X - Agent.X, dy = other.Y - Agent.Y, dz = other.Z - Agent.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    public double DistanceTo(Int3 cell)
    {
        double dx = cell.X + 0.5 - Agent.X, dy = cell.Y - Agent.Y, dz = cell.Z + 0.5 - Agent.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    // ---- sensing ----

    /// <summary>
    /// How noticeable another agent is to this NPC right now, 0 to 1: inside the view wedge (or
    /// very close), with a clear line to its head or body, scaled by distance, by the light it
    /// stands in and by how easily it is seen (<see cref="Simulation.VisibilityOf"/>).
    /// </summary>
    public double NoticeabilityOf(Agent other)
    {
        if (!other.Present) return 0; // nobody sees one who is not there
        double n = NoticeabilityAt(Sim.FeetOf(other));
        return n > 0 ? Seen(n, Sim.VisibilityOf(other)) : 0;
    }

    /// <summary>Noticeability of anybody, made that of somebody who is seen more or less easily.</summary>
    private static double Seen(double noticeability, double visibility) => Math.Min(noticeability * visibility, 1);

    /// <summary>
    /// How noticeable somebody standing in the middle of a cell would be to this NPC right
    /// now, 0 to 1; above 0 it would see them. This is <see cref="NoticeabilityOf"/> asked
    /// about a place instead of an agent, by the very same points and rules: an agent that
    /// stands there (feet at <see cref="Nav.FeetHeight"/>, in the middle) gets this answer, if it
    /// is seen as easily as anybody; for a certain one ask <see cref="NoticeabilityAt(Int3, Agent)"/>.
    /// Whether one can stand in the cell is not looked at.
    /// </summary>
    public double NoticeabilityAt(Int3 cell) => NoticeabilityAt(FeetIn(cell));

    /// <summary>Where the feet are of somebody who stands in the middle of a cell, or rides there on a mover.</summary>
    private Vec3d FeetIn(Int3 cell) => new(cell.X + 0.5, Sim.MoversIfAny?.DeckFeet(cell) ?? Nav.FeetHeight(World, cell), cell.Z + 0.5);

    /// <summary>
    /// How noticeable <paramref name="who"/> would be to this NPC if it stood in the middle of
    /// that cell just as it is now: in its gait, with what it carries, and lit by the lantern in its hand there. Where it does stand there,
    /// this is <see cref="NoticeabilityOf(Agent)"/>.
    /// </summary>
    public double NoticeabilityAt(Int3 cell, Agent who)
    {
        double n = NoticeabilityAt(FeetIn(cell), who, cell);
        return n > 0 ? Seen(n, Sim.VisibilityOf(who)) : 0;
    }

    /// <summary>Would this NPC see somebody standing in the middle of this cell right now? See <see cref="NoticeabilityAt(Int3)"/>.</summary>
    public bool WouldSee(Int3 cell) => NoticeabilityAt(cell) > 0;

    /// <summary>Would this NPC see <paramref name="who"/> standing in the middle of this cell right now? See <see cref="NoticeabilityAt(Int3, Agent)"/>.</summary>
    public bool WouldSee(Int3 cell, Agent who) => NoticeabilityAt(cell, who) > 0;

    /// <summary>
    /// Every cell one can stand in, or ride in on a mover, where this NPC would see somebody standing right now, with
    /// how noticeable they would be there (<see cref="NoticeabilityAt(Int3)"/>): what a drawn
    /// vision cone has to show to agree with detection cell for cell. The collection is
    /// emptied first; the order is the same for the same world and NPC.
    /// <paramref name="wadeBonus"/> is that of whoever might stand there (<see cref="Agent.WadeBonus"/>).
    /// (<see cref="Perception.VisibleCells(World, Vec3d, double, double, double, VisibleCellFilter)"/>
    /// answers another question — which cells' middles an eye sees — and is right for fog of war.)
    /// This is about anybody; what it would be for a certain agent says the overload that takes one.
    /// </summary>
    public void WatchedCells(ICollection<KeyValuePair<Int3, double>> result, int wadeBonus = 0) => WatchedCells(result, wadeBonus, null);

    /// <summary>
    /// The cells <paramref name="who"/> could stand in where this NPC would see it, with how
    /// noticeable it would be there (<see cref="NoticeabilityAt(Int3, Agent)"/>): the cone to
    /// draw while the player moves this one.
    /// </summary>
    public void WatchedCells(ICollection<KeyValuePair<Int3, double>> result, Agent who) => WatchedCells(result, who.WadeBonus, who);

    private void WatchedCells(ICollection<KeyValuePair<Int3, double>> result, int wadeBonus, Agent? who)
    {
        result.Clear();
        var world = World;
        var cfg = Senses;
        var me = Agent;
        double range = cfg.ViewRange;
        if (!(range > 0) || !me.Present) return;
        double visibility = who == null ? 1 : Sim.VisibilityOf(who);
        if (visibility <= 0) return;
        double near = cfg.ProximityRange * cfg.ProximityRange;
        var from = Sim.FeetOf(me);
        // The ground plan of the rule in NoticeabilityAt, a shade generous: what it lets through is asked properly.
        double alongX = Math.Sin(me.Facing), alongZ = Math.Cos(me.Facing);
        double narrow = cfg.FovRadians >= 2 * Math.PI ? -2 : Math.Cos(Math.Max(cfg.FovRadians, 0) / 2) - 1e-6;
        int reach = (int)Math.Min(Math.Ceiling(range), 1 << 20) + 1;
        Int3 at = me.Cell;
        Int3 low = World.ChunkOf(new(at.X - reach, at.Y - reach, at.Z - reach)), high = World.ChunkOf(new(at.X + reach, at.Y + reach, at.Z + reach));
        // A view far wider than the world: go by the chunks there are instead of by the box.
        long box = ((long)high.X - low.X + 1) * ((long)high.Y - low.Y + 1) * ((long)high.Z - low.Z + 1);
        if (box > world.Chunks.Count)
        {
            _chunkScratch ??= new List<Int3>();
            _chunkScratch.Clear();
            foreach (var key in world.Chunks.Keys)
                if (key.X >= low.X && key.X <= high.X && key.Y >= low.Y && key.Y <= high.Y && key.Z >= low.Z && key.Z <= high.Z) _chunkScratch.Add(key);
            _chunkScratch.Sort(static (a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.X.CompareTo(b.X));
            foreach (var key in _chunkScratch) ScanWithTop(key);
        }
        else
        {
            for (int cy = low.Y; cy <= high.Y; cy++)
            for (int cz = low.Z; cz <= high.Z; cz++)
            for (int cx = low.X; cx <= high.X; cx++)
                if (world.Chunks.ContainsKey(new Int3(cx, cy, cz))) ScanWithTop(new Int3(cx, cy, cz));
        }

        // Nobody can walk onto the deck of a mover on its way, but somebody may be riding there.
        if (Sim.MoversIfAny is { } movers)
            foreach (var m in movers.All)
            {
                if (m.InGrid || !m.Spec.Carries) continue;
                foreach (var k in m.Deck)
                {
                    var cell = m.Origin + k;
                    if (Nav.IsStandable(world, cell, wadeBonus: wadeBonus)) continue; // in the list already
                    double n = Seen(NoticeabilityAt(FeetIn(cell), who, cell), visibility);
                    if (n > 0) result.Add(new KeyValuePair<Int3, double>(cell, n));
                }
            }

        // What can hold somebody up, there or in the cell above: blocks, slabs, packed fill, and ice, which is in cells with fill.
        static bool MayCarry(Chunk c, int i) => c.Solid[i] != MaterialTable.Air || c.FillAmt[i] > 0;

        // One can stand on top of the highest block of a chunk, in a part of the world that holds nothing itself.
        void ScanWithTop(Int3 chunk)
        {
            Scan(chunk, Chunk.Size);
            var above = new Int3(chunk.X, chunk.Y + 1, chunk.Z);
            if (!world.Chunks.ContainsKey(above)) Scan(above, 1);
        }

        void Scan(Int3 chunk, int levels)
        {
            var here = world.Chunks.GetValueOrDefault(chunk);
            var under = world.Chunks.GetValueOrDefault(chunk with { Y = chunk.Y - 1 });
            for (int z = 0; z < Chunk.Size; z++)
            for (int x = 0; x < Chunk.Size; x++)
            {
                int wx = (chunk.X << Chunk.Bits) + x, wz = (chunk.Z << Chunk.Bits) + z;
                double dx = wx + 0.5 - from.X, dz = wz + 0.5 - from.Z, flat = dx * dx + dz * dz;
                if (flat >= range * range) continue;
                if (flat > near && dx * alongX + dz * alongZ < narrow * Math.Sqrt(flat)) continue;
                for (int y = 0; y < levels; y++)
                {
                    // Most cells are air above air: one look at the arrays tells that nobody stands there.
                    int i = Chunk.Index(x, y, z);
                    if (!(here != null && (here.FaceY[i] != MaterialTable.Air || MayCarry(here, i))
                        || (y > 0 ? here != null && MayCarry(here, Chunk.Index(x, y - 1, z)) : under != null && MayCarry(under, Chunk.Index(x, Chunk.Mask, z))))) continue;
                    var cell = new Int3(wx, (chunk.Y << Chunk.Bits) + y, wz);
                    if (!Nav.IsStandable(world, cell, wadeBonus: wadeBonus)) continue;
                    double n = Seen(NoticeabilityAt(FeetIn(cell), who, cell), visibility);
                    if (n > 0) result.Add(new KeyValuePair<Int3, double>(cell, n));
                }
            }
        }
    }

    private List<Int3>? _chunkScratch;

    /// <param name="who">Who is thought to stand in <paramref name="standing"/>, with the lights it carries; null for things as they are.</param>
    private double NoticeabilityAt(Vec3d feet, Agent? who = null, Int3 standing = default)
    {
        var (x, y, z) = feet;
        var cfg = Senses;
        var me = Agent;
        if (!me.Present) return 0; // taken out or gone: it watches nothing
        var (from, eye) = (Sim.FeetOf(me), Sim.EyesOf(me));
        double dx = x - from.X, dy = y - from.Y, dz = z - from.Z;
        double d2 = dx * dx + dy * dy + dz * dz;
        if (d2 >= cfg.ViewRange * cfg.ViewRange) return 0;
        double fov = d2 <= cfg.ProximityRange * cfg.ProximityRange ? 2 * Math.PI : cfg.FovRadians;

        var head = new Vec3d(x, y + Perception.EyeHeight, z);
        if (!Perception.InViewCone(eye, me.Facing, fov, cfg.ViewRange, head)) return 0;
        var seen = head;
        if (!Perception.HasLineOfSight(World, eye, head))
        {
            seen = new Vec3d(x, y + 0.8, z);
            if (!Perception.HasLineOfSight(World, eye, seen)) return 0;
        }
        var map = Director.Light;
        byte light = map == null ? (byte)255 : who == null ? map.LightAt(seen.Cell) : map.LightIfAt(seen.Cell, who, standing);
        if (light < cfg.MinLight && d2 > cfg.ProximityRange * cfg.ProximityRange) return 0;
        return Perception.Noticeability(eye.DistanceTo(seen), cfg.ViewRange, light, cfg.DarkNoticeability);
    }

    /// <summary>Looks around: updates what is known about every enemy. <paramref name="dt"/> is the time since the last look.</summary>
    internal void Sense(double dt)
    {
        dt = Numbers.Seconds(dt);
        var cfg = Senses;
        var me = Agent;
        var factions = Sim.Factions;
        var agents = Sim.Agents;
        int epoch = _epoch;
        long tick = Sim.Tick;
        // Before anybody can be recognised at this look, and not for an enemy it was told of
        // in this very tick: a reaction never ends in the tick it began.
        foreach (var known in _percepts)
            if (known.ReactionLeft > 0 && known.ReactionSince != tick) known.ReactionLeft = Math.Max(0, known.ReactionLeft - dt);
        for (int i = 0; i < agents.Count; i++)
        {
            // A handler of what was seen so far may have reset, removed or taken over the brain, or loaded a file.
            if (Interrupted(epoch)) return;
            var other = agents[i];
            if (other == me || other.TakenOut || other.Team == me.Team || factions.Get(me.Team, other.Team) != Relation.Hostile) continue;
            var p = PerceptOf(other);
            double n = NoticeabilityOf(other);
            if (n > 0)
            {
                if (p == null) _percepts.Add(p = new Percept(other));
                p.Visible = true;
                p.LastKnownCell = other.Cell;
                p.LastSeen = Director.Clock;
                if (p.Detected)
                {
                    p.Awareness = 1;
                    if (!p.Sighted)
                    {
                        // Told of this enemy before; now it sees for itself.
                        p.Sighted = true;
                        Director.RaiseSighted(me, other, told: true);
                    }
                }
                else
                {
                    p.Awareness = Unit(p.Awareness + n * cfg.AwarenessGain * dt);
                    if (p.Awareness >= 1)
                    {
                        p.Detected = true;
                        p.ReactionLeft = Numbers.Seconds(Archetype.ReactionSeconds);
                        p.ReactionSince = tick;
                        Interest = null;
                        PickThreat();
                        p.Sighted = true;
                        Director.RaiseSpotted(me, other);
                        if (Removed || _epoch != epoch) return;
                        // (A handler may have had the enemy leave: then there is nobody to see or to shout about.)
                        if (other.Present) Director.RaiseSighted(me, other, told: false);
                        if (Interrupted(epoch)) return; // taken over, reset or gone: it does not shout
                        if (other.Present && Archetype.ShoutLoudness > 0) Director.Shout(me, Archetype.ShoutLoudness, other, p.LastKnownCell);
                    }
                    else if (p.Awareness >= cfg.SuspiciousAt) SetInterest(other.Cell, InterestKind.Glimpse, other);
                }
            }
            else if (p != null)
            {
                if (p.Visible)
                {
                    p.Visible = false;
                    if (p.Detected) Director.RaiseLost(me, other);
                }
                p.Awareness = Unit(p.Awareness - cfg.AwarenessDecay * dt);
            }
            // A handler had somebody leave: go on with whoever comes after this one.
            if (i >= agents.Count || agents[i] != other) i = Sim.IndexFrom(other.Id + 1) - 1;
        }

        if (Interrupted(epoch)) return;
        for (int i = _percepts.Count - 1; i >= 0; i--)
        {
            if (Interrupted(epoch)) return;
            if (i >= _percepts.Count) continue; // a handler dropped some meanwhile
            var p = _percepts[i];
            if (!IsEnemy(p.Target))
            {
                Forget(p.Target); // peace was made, or the target changed sides
                continue;
            }
            if (p.Visible) continue;
            if (!p.Detected && p.Awareness <= 0) _percepts.RemoveAt(i);
            else if (p.Detected && (Director.Clock - p.LastSeen) * Simulation.TickSeconds > cfg.MemorySeconds) Forget(p.Target);
        }
        PickThreat();
        if (Interrupted(epoch)) return;
        if (Archetype.Tells != null) Director.HearNews(this); // before it looks for itself: what it is told is no discovery
        if (_expectations.Count > 0 && !Interrupted(epoch)) CheckExpectations();
    }

    /// <summary>Awareness stays between 0 and 1 whatever a game's settings make of the sum.</summary>
    private static double Unit(double value) => value >= 1 ? 1 : value > 0 ? value : 0;

    /// <summary>Keeps the current threat unless it is gone or out of sight while another enemy is in view; then the nearest.</summary>
    private void PickThreat()
    {
        if (Threat is { } current && (!current.Detected || !_percepts.Contains(current))) Threat = null;
        Percept? best = Threat;
        foreach (var p in _percepts)
        {
            if (!p.Detected || p == best) continue;
            if (best == null) { best = p; continue; }
            if (p.Visible != best.Visible)
            {
                if (p.Visible) best = p;
                continue;
            }
            if (best == Threat) continue; // no better than what it is already after
            double dp = DistanceTo(p.LastKnownCell), db = DistanceTo(best.LastKnownCell);
            if (dp < db || (dp == db && p.Target.Id < best.Target.Id)) best = p;
        }
        Threat = best;
    }

    /// <param name="told"><see cref="NpcDirector.NoiseHeard"/> was raised already, before the game was saved: only what follows from it is left, for which the loudness does not matter.</param>
    internal void Hear(in Noise heard, double loudness, bool told)
    {
        if (heard.Kind == NoiseKind.Report)
        {
            Director.HearReport(this, heard, loudness);
            return;
        }
        int epoch = _epoch;
        if (!told)
        {
            _takingNote = epoch;
            try { Director.RaiseHeard(Agent, heard, loudness); }
            finally { _takingNote = null; }
        }
        if (Interrupted(epoch)) return; // a handler took the NPC over, reset or removed it: what it heard is no longer its business
        // Or had whoever made the noise leave: treated like a noise still waiting then.
        if (NpcDirector.WithoutGone(heard) is not { } noise) return;
        var cell = noise.About ?? noise.Position.Cell;
        // An alarm about somebody this NPC has no quarrel with is not its business.
        if (noise.Kind == NoiseKind.Alarm && noise.Subject is { } subject) Reveal(subject, cell);
        else SetInterest(cell, InterestKind.Noise, noise.Source);
    }

    /// <summary>
    /// The game is just being told of a noise this NPC will take an interest in as soon as
    /// that is over, unless a handler has taken it over or reset it by now: for a file saved in between.
    /// </summary>
    internal bool TakingNote => _takingNote is { } epoch && !Interrupted(epoch);
    private int? _takingNote;

    // ---- deciding ----

    /// <summary>Picks the behaviour with the highest score (the earlier one on a tie) and runs it.</summary>
    internal void Think(double dt)
    {
        _workAsked = false;
        int epoch = _epoch;
        ThinkOn(dt);
        // A job that is finished and that nobody asked about in this think is over: its
        // "done" is not kept for whoever asks for the same thing some other time.
        if (!_workAsked && !Removed && _epoch == epoch) DropFinishedWork();
        if (Removed || _epoch != epoch) return;
        // After the behaviours have had their say, so that one busy with it can keep it.
        // Forgotten like an enemy not seen again, unless a behaviour busy with it has kept it at this think.
        if (Interest is { } mind && (Director.Clock - mind.Since) * Simulation.TickSeconds > Senses.MemorySeconds) Interest = null;
    }

    private void ThinkOn(double dt)
    {
        // Scores, Enter, Exit and Update are the game's code as much as any event handler is,
        // and may reset the brain, remove it, load a file or take the NPC over: after each of
        // them the think goes on only if the brain is still the same and still in charge.
        int epoch = _epoch, loads = Sim.World.LoadCount;
        Behaviour? best = null;
        double bestScore = 0;
        for (int i = 0; i < _behaviours.Count; i++)
        {
            var b = _behaviours[i];
            double s = b.Score(this);
            if (Interrupted(epoch)) return;
            if (s > bestScore) (best, bestScore) = (b, s);
        }

        if (best != Current)
        {
            var old = Current;
            // Left before it is told: whatever its Exit does — hand the NPC over, reset the
            // brain — it is not the running behaviour any more and is not exited twice.
            Current = null;
            old?.Exit(this);
            if (Interrupted(epoch))
            {
                // Its Exit took the NPC over or reset the brain. Left it is all the same, and
                // that is told; a file loaded there has put another game in this one's place.
                if (old == null || Removed || Sim.World.LoadCount != loads || Current != null) return;
                // The gait was the behaviour's and goes with it. The walk is left alone: whoever
                // took the NPC over gives its orders now, and may have given one already.
                if (_epoch == epoch) RestoreGait();
                Director.RaiseBehaviourChanged(Agent, old, null);
                return;
            }
            Stop(); // the walk and the work the old behaviour had ordered
            RestoreGait();
            Current = best;
            if (best?.UseGait is { } gait) SetGait(gait);
            best?.Enter(this);
            if (Removed || _epoch != epoch) return;
            Director.RaiseBehaviourChanged(Agent, old, best);
            if (Interrupted(epoch)) return;
        }
        Current?.Update(this, dt);
    }

    internal AlertLevel ComputeAlert()
    {
        if (Threat != null) return AlertLevel.Alert;
        if (Interest != null) return AlertLevel.Suspicious;
        foreach (var p in _percepts)
            if (p.Awareness >= Senses.SuspiciousAt) return AlertLevel.Suspicious;
        return AlertLevel.Calm;
    }
}
