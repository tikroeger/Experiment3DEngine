namespace Sim.Scenarios;

/// <summary>What kind of thing happened. Every kind can be the source of a <see cref="Trigger"/>.</summary>
public enum ScenarioEventKind : byte
{
    /// <summary>A named event raised by a game or by a trigger (<see cref="Scenario.Raise"/>).</summary>
    Game,
    RegionEnter,
    RegionLeave,
    /// <summary>A timer or scheduled event came due. Value is how often it has fired.</summary>
    Timer,
    /// <summary>A flag changed. Value and Old are 1 or 0.</summary>
    Flag,
    /// <summary>A counter changed. Value is the new amount, Old the one before.</summary>
    Counter,
    /// <summary>A text value changed. Text is the new value.</summary>
    Text,
    /// <summary>An agent got or lost a tag. Name is the tag, Value 1 or 0.</summary>
    Tag,
    TurnStart,
    TurnEnd,
    /// <summary>A turn-based round begins. Value is the round number.</summary>
    RoundStart,
    /// <summary>A turn-based round is over. Value is the number of the round that ended.</summary>
    RoundEnd,
    /// <summary>The time mode changed. Name is "turns" or "realtime".</summary>
    Mode,
    /// <summary>The calendar reached a new day. Value is the day number.</summary>
    Day,
    /// <summary>An objective changed state. Value is the new <see cref="ObjectiveState"/>, Old the one before, Text its name in lower case.</summary>
    Objective,
    /// <summary>A stage was entered. Name is the stage ("" once the last one is finished), Value its index.</summary>
    Stage,
    /// <summary>A probe counted a different number of unfinished cells. Value is the count, Old the one before.</summary>
    Probe,
    /// <summary>The scenario was won or lost. Name is "won" or "lost", Text the reason.</summary>
    Outcome,
    /// <summary>An entity changed: Name is "handle.what" (see Scenario.Entities.cs).</summary>
    Entity,
    /// <summary>The progress of an objective changed. Name is the objective, Value the progress, Old what it was.</summary>
    Progress,
    /// <summary>Something happened to a trap. Name is the trap, Value the <see cref="TrapNewsKind"/>, Text its name in lower case (see Scenario.Traps.cs).</summary>
    Trap,
    /// <summary>Something came into the sight of those who watch for it (Value 1, Agent who saw it) or went out of it (0). Name is the watch. See <see cref="SightSim"/>.</summary>
    Seen,
    /// <summary>A room has another variant now (<see cref="RoomSim"/>). Name is "corridor.long", Text the variant.</summary>
    Room,
}

/// <summary>Something that happened, with a small payload. Agent is an agent id, or -1.</summary>
public readonly record struct ScenarioEvent(ScenarioEventKind Kind, string Name, int Agent = -1, long Value = 0, long Old = 0, string? Text = null);

public enum ScenarioOutcome : byte { None, Won, Lost }

internal enum NameKind { Flag, Counter, Text, Zone, Probe, Timer, Trigger, Objective, Stage, Action, Condition, Evaluator, Good, Building, Trap, Watch, Marker, Route, Force, ForceVerb, Room, WholeRoom, Nerves, Kind, Fault }

/// <summary>Answers whether a name of some kind exists: the live scenario, or a scenario plus a file being checked.</summary>
internal interface INames
{
    bool Has(NameKind kind, string name);
    /// <summary>A condition reads the state of entities: their changes have to be noticed even if no rule listens for them.</summary>
    void UsesEntities();
}

internal sealed class NameScope(INames parent) : INames
{
    private readonly HashSet<(NameKind, string)> _own = new();
    public bool Add(NameKind kind, string name) => _own.Add((kind, name));
    public bool Has(NameKind kind, string name) => _own.Contains((kind, name)) || parent.Has(kind, name);
    public void UsesEntities() => parent.UsesEntities();
}

/// <summary>
/// Scenario logic: the layer between what the simulation reports and what a game's rules
/// make of it. It holds named state (<see cref="State"/>), one clock with a calendar and
/// timers (<see cref="Clock"/>, <see cref="Timers"/>), a watch on the world's zones that notices agents
/// (<see cref="Zones"/>), probes that watch the cells of a region (<see cref="Probes"/>),
/// event–condition–action rules (<see cref="Triggers"/>) and objectives in stages
/// (<see cref="Objectives"/>). All of it can be written as data (<see cref="LoadJson"/>).
///
/// Events are never handled inside the call that caused them: they queue, and the queue
/// is emptied in order — at the end of the scenario's part of a simulation step, or at
/// once when something happens between steps. A trigger whose action sets off another
/// trigger therefore queues it.
///
/// What happens outside the rules (an agent enters a zone, a timer comes due, the game
/// raises an event) is always handled, however much of it there is. What rules and
/// listeners cause in turn is limited: one such outside event may set off at most
/// <see cref="MaxEventsPerStep"/> further events, all its consequences counted together.
/// Beyond that they are dropped, counted in <see cref="Overflows"/>, and
/// <see cref="LastOverflow"/> names the rule that ran over. Rules are data, and a level
/// author's mistake (two rules that set each other off) should cost one bounded step and
/// leave a note, not end the game; so this drops where code that loops would throw.
///
/// The same queue carries everything the scenario tells a game: every event of its parts
/// (<see cref="StateStore.FlagChanged"/>, <see cref="TimerSet.Fired"/>,
/// <see cref="ZoneWatch.Entered"/>, <see cref="ObjectiveSet.Changed"/> and the rest) is
/// raised from it, in the order things happened, when all state is in place. A listener
/// may therefore do anything — change what it is told about, start the timer that just
/// fired, reopen the objective, add rules, remove zones, save, load — and what that
/// causes waits its turn. Rules run whatever listeners do: if a listener, a registered
/// action, condition or cell test throws, everything else is still handled, and the first
/// such exception then reaches the caller (of the step, or of what was called between
/// steps). Events that are waiting are part of a save, and so is how far the handling of
/// the current one has got: a save made inside a listener continues where it was.
/// </summary>
public sealed partial class Scenario : INames
{
    /// <summary>An event that waits, or is being handled.</summary>
    internal struct Waiting
    {
        public ScenarioEvent Event;
        /// <summary>The timer, zone or objective it is about, if known (after a load it is looked up by name).</summary>
        public object? Subject;
        /// <summary>The outside event it follows from: an index into the allowances.</summary>
        public int Root;
        /// <summary>0 for an event not begun. From a save made while it was being handled: 1 listeners to EventRaised have heard it, 2 its part's listeners too, 3 the triggers were under way.</summary>
        public byte Resume;
        /// <summary>
        /// For listeners of the game only (<see cref="EventRaised"/> and the event of its part): no
        /// rule, objective or stage follows it. Such an event exists only because somebody listens,
        /// and whoever only listens must not change what happens.
        /// </summary>
        public bool Quiet;
        public string? ResumeTrigger;
        public int ResumePriority, ResumeAction;
        /// <summary>For an action of a rule that was changing several entities: the ids of those still to do.</summary>
        public int[]? ResumeIds;
        public long ResumeSequence;
    }

    internal const int ActionEvaluate = -1, ActionAfter = int.MaxValue;

    private readonly Queue<Waiting> _queue = new();
    // What each outside event may still set off (see MaxEventsPerStep); -1 once it has run over and that was noted.
    private readonly List<int> _roots = new();
    // For each: how deep it stands in time passed by rules (0: it simply happened).
    private readonly List<byte> _rootDepth = new();
    // For each: the outside event it goes back to, and (for that one) what time passed inside time may still set off.
    private readonly List<int> _rootOrigin = new(), _rootTime = new();
    // The moments that waits inside waits may still pass, per outside event (see MaxMomentsPerStep).
    private readonly List<int> _rootMoments = new();
    private int _rootGeneration;
    private long _listenersFedStamp = -1, _listenersFed;

    /// <summary>
    /// Asked by the clock before it lets time pass: is this a wait inside what a wait set off,
    /// with nothing left to spend? Then no time passes at all; that is counted, once.
    /// </summary>
    internal bool NoTimeLeft(long passed, long asked, bool free)
    {
        if (free || !(_handling || _settling) || _now.Root < 0 || _now.Root >= _roots.Count) return false;
        int depth = Depth(_now.Root) + 1, origin = _rootOrigin[_now.Root];
        // (A wait about the outside event itself, after the first: it meets no limit of events, only that of moments.)
        if (depth <= 1 ? _rootMoments[origin] > 0 : depth <= MaxTimeDepth && _rootTime[origin] > 0 && _rootMoments[origin] > 0) return false;
        TimeOverflow(passed, asked);
        return true;
    }

    /// <summary>The clock passes one moment: unless the wait is free, that counts against the cause.</summary>
    internal void MomentPassed(bool free, int fired)
    {
        if (free || !(_handling || _settling) || _now.Root < 0 || _now.Root >= _roots.Count) return;
        // (Once for the moment, and once for each timer in it beyond the first: a hundred timers at once cost a hundred.)
        int origin = _rootOrigin[_now.Root];
        _rootMoments[origin] = Math.Max(0, _rootMoments[origin] - Math.Max(1, fired));
    }

    /// <summary>
    /// Asked by the clock when a wait begins: is it free of every limit? Time passed outside the
    /// rules is, and the first wait made about an outside event itself. The waits about that
    /// event after the first (a rule that waits and raises its own event again, and so on) count
    /// their moments like the waits inside waits.
    /// </summary>
    internal bool BeginWait()
    {
        if (!(_handling || _settling) || _now.Root < 0 || _now.Root >= _roots.Count) return true;
        int root = _now.Root;
        if (Depth(root) > 0 || (_rootDepth[root] & HasWaited) != 0) return false;
        _rootDepth[root] |= HasWaited;
        return true;
    }

    /// <summary>Is this a jump made about an outside event itself (or outside the rules)? Those are not limited.</summary>
    internal bool JumpIsFree => !(_handling || _settling) || _now.Root < 0 || _now.Root >= _roots.Count || Depth(_now.Root) == 0;

    // With the depth of an allowance: a first wait about that outside event has been made.
    internal const byte HasWaited = 0x80;
    private int Depth(int root) => _rootDepth[root] & 0x7f;

    // A rule waits in one of its actions (or conditions); whoever listens to Triggers.Fired is the game.
    private bool ARuleActs => _phase == 3 && _cursor != null && _cursorAction != ActionAfter;

    private void TimeOverflow(long passed, long asked)
    {
        Overflows++;
        string who = ARuleActs ? $"trigger '{_cursor!.Name}'" : _phase == 3 && _cursor != null ? $"a listener to trigger '{_cursor.Name}'" : $"a listener to {_now.Event.Kind} '{_now.Event.Name}'";
        LastOverflow = $"{who} let time pass inside what passed time had set off, beyond {MaxTimeDepth} deep, {MaxEventsPerStep} events or {MaxMomentsPerStep} moments for one cause; {passed} of {asked} ticks passed";
    }

    /// <summary>How deep time passed by a rule may set off rules that let time pass.</summary>
    public const int MaxTimeDepth = 2;
    private Waiting _now;
    private bool _handling, _settling, _loading, _constructing = true;
    private byte _phase;
    private Trigger? _cursor;
    private int _cursorAction, _burstEpoch;
    private System.Runtime.ExceptionServices.ExceptionDispatchInfo? _thrown;
    private readonly Dictionary<string, Action<Scenario, ScenarioEvent, string?>> _actions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<Scenario, ScenarioEvent, string?, bool>> _conditions = new(StringComparer.Ordinal);
    private bool _busy;

    public Scenario(Simulation sim)
    {
        Sim = sim;
        State = new StateStore(this);
        Clock = new ScenarioClock(this);
        Timers = new TimerSet(this);
        Zones = new ZoneWatch(this);
        Probes = new ProbeSet(this);
        Triggers = new TriggerSet(this);
        Objectives = new ObjectiveSet(this);

        sim.TurnStarted += a => PostFromSim(new ScenarioEvent(ScenarioEventKind.TurnStart, "", a.Id));
        sim.TurnEnded += a => PostFromSim(new ScenarioEvent(ScenarioEventKind.TurnEnd, "", a.Id));
        sim.RoundStarted += OnRoundStarted;
        sim.ModeChanged += m => PostFromSim(new ScenarioEvent(ScenarioEventKind.Mode, m == TimeMode.TurnBased ? "turns" : "realtime", Value: m == TimeMode.TurnBased ? 1 : 0));
        AttachSave();
        AttachEntities();
        AttachTraps();
        sim.World.Reloaded += ResetRun;
        sim.World.Loaded += OnWorldLoaded;
        // The first step after a load is a step like any other: what waited is handled before anybody moves.
        // (What a listener throws about it comes with the scenario's own part of the step, which is done whole.)
        sim.AddSystem(SystemName + ".begin", StepPhase.BeforeAgents, int.MinValue, _ => { if (_loadPending || _queue.Count > 0) { _holding++; try { CatchUp(); } finally { _holding--; } } });
        sim.AddSystem(SystemName, StepPhase.AfterAgents, SystemOrder, info => Step(info.Elapsed));
        sim.AddSystem(SystemName + ".world", StepPhase.AfterWorld, SystemOrder, _ => AfterWorld());
        _constructing = false;
    }

    /// <summary>
    /// The scenario runs as a system of the simulation step (<see cref="Simulation.AddSystem"/>):
    /// in <see cref="StepPhase.AfterAgents"/> at this order, so it sees where agents and NPCs
    /// stand at the end of the tick, and once more after the world's own step under the
    /// name "scenario.world", only to let probes see what the world step changed.
    /// </summary>
    public const string SystemName = "scenario";
    public const int SystemOrder = 100;

    public Simulation Sim { get; }
    public StateStore State { get; }
    public ScenarioClock Clock { get; }
    public TimerSet Timers { get; }
    /// <summary>Notices agents entering and leaving the world's zones (<see cref="World.Zones"/>).</summary>
    public ZoneWatch Zones { get; }
    public ProbeSet Probes { get; }
    public TriggerSet Triggers { get; }
    public ObjectiveSet Objectives { get; }

    /// <summary>
    /// The most events one outside event may set off through rules and listeners, all its
    /// consequences together. What goes beyond is dropped. Events from outside the rules
    /// are not limited.
    /// </summary>
    public int MaxEventsPerStep { get => _maxEvents; set => _maxEvents = Math.Max(0, value); }
    private int _maxEvents = 1000, _maxMoments = 100_000;

    /// <summary>
    /// How many moments (points in time at which something may come due) all the waits inside
    /// waits about one outside event may pass together, and the waits about that event itself
    /// after the first. Not saved: set it like the rules. (Less than nothing counts as nothing, for both limits.)
    /// </summary>
    public int MaxMomentsPerStep { get => _maxMoments; set => _maxMoments = Math.Max(0, value); }
    /// <summary>Events dropped because rules ran over <see cref="MaxEventsPerStep"/>: a sign of rules that set each other off without end.</summary>
    public long Overflows { get; internal set; }
    /// <summary>Who ran over the limit the last time, and with what; null if it never happened. Not saved.</summary>
    public string? LastOverflow { get; private set; }

    public ScenarioOutcome Outcome { get; internal set; }
    /// <summary>Why the scenario was won or lost, as given to <see cref="Resolve"/>.</summary>
    public string OutcomeReason { get; internal set; } = "";

    /// <summary>Raised for every event as it is handled, before the triggers that listen for it.</summary>
    public event Action<ScenarioEvent>? EventRaised;
    /// <summary>Raised when the scenario is won or lost.</summary>
    public event Action<ScenarioOutcome, string>? Resolved;

    /// <summary>The event being handled right now; conditions and actions refer to it.</summary>
    public ScenarioEvent Current { get; private set; } = NoEvent;
    private static readonly ScenarioEvent NoEvent = new(ScenarioEventKind.Game, "");
    /// <summary>The agent of the event being handled, if it has one.</summary>
    public Agent? EventAgent => AgentById(Current.Agent);

    internal long Version { get; private set; }

    /// <summary>
    /// The clock has moved. That is something happening: a stage that waits for a time, or for
    /// anything else no event tells (who stands where), is looked at with the step, whoever listens.
    /// </summary>
    internal void TimePassed() => Version++;
    /// <summary>Counts loads: what is being handled when the run-time state is replaced is abandoned.</summary>
    internal int Epoch { get; private set; }
    internal int QueueCount => _queue.Count;

    /// <summary>The agent with an id, or null if it has left (its events may still be waiting then).</summary>
    internal Agent? AgentById(int id) => Sim.AgentById(id);

    /// <summary>An agent has left for good: its tags go with it, without events. That it left its zones is told in the next step.</summary>
    internal void AgentLeft(Agent agent) => State.Forget(agent.Id);

    /// <summary>
    /// Raises a named game event: triggers with that source run, and <see cref="EventRaised"/>
    /// reports it. This is how a game forwards anything the simulation tells it ("spotted",
    /// "lever-pulled") into its rules.
    /// </summary>
    public void Raise(string name, Agent? agent = null, long value = 0, string? text = null) =>
        Post(new ScenarioEvent(ScenarioEventKind.Game, name ?? "", agent?.Id ?? -1, value, 0, text));

    /// <summary>Ends the scenario. Only the first call counts.</summary>
    public void Resolve(ScenarioOutcome outcome, string reason = "")
    {
        if (outcome == ScenarioOutcome.None || Outcome != ScenarioOutcome.None) return;
        ArgumentNullException.ThrowIfNull(reason);
        Outcome = outcome;
        OutcomeReason = reason;
        Post(new ScenarioEvent(ScenarioEventKind.Outcome, outcome == ScenarioOutcome.Won ? "won" : "lost", Text: reason));
    }

    /// <summary>Makes an action available to triggers under a name ("call"). It gets the scenario, the event and the argument written in the rule.</summary>
    public void RegisterAction(string name, Action<Scenario, ScenarioEvent, string?> action) => _actions[name] = action;

    /// <summary>Makes a test available to conditions under a name, used like a function: <c>name()</c> or <c>name('argument')</c>.</summary>
    public void RegisterCondition(string name, Func<Scenario, ScenarioEvent, string?, bool> test)
    {
        if (ConditionParser.IsReserved(name)) throw new ArgumentException($"'{name}' is a built-in name", nameof(name));
        _conditions[name] = test;
    }

    /// <summary>Parses a condition against the names this scenario knows. Throws <see cref="FormatException"/> with the column of the fault.</summary>
    public Condition Condition(string text) => Scenarios.Condition.Parse(text, this);

    internal void CallAction(string name, string? arg)
    {
        if (_actions.TryGetValue(name, out var action)) action(this, Current, arg);
    }

    // Zones that rules read after a load named and the loaded world does not have: said when the load is finished.
    private readonly HashSet<string> _zonesNamedWhilePending = new(StringComparer.Ordinal);
    private bool _entityConditions;
    void INames.UsesEntities() => _entityConditions = true;

    /// <summary>The longest name of anything in a scenario.</summary>
    public const int MaxNameLength = 200;

    /// <summary>What is wrong with a name, or null: it must not be empty, too long, or text that cannot be written to a file.</summary>
    internal static string? NameProblem(string? name, string what)
    {
        if (string.IsNullOrEmpty(name)) return $"a {what} needs a name";
        if (name.Length > MaxNameLength) return $"the name of a {what} can have {MaxNameLength} characters at most";
        for (int i = 0; i < name.Length; i++)
        {
            if (char.IsHighSurrogate(name[i]) && i + 1 < name.Length && char.IsLowSurrogate(name[i + 1])) i++;
            else if (char.IsSurrogate(name[i])) return $"the name of a {what} is not proper text";
        }
        return null;
    }

    /// <summary>Remembers the first exception of code that is not the scenario's, to hand it on when everything is handled.</summary>
    internal void Caught(Exception x) => _thrown ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(x);

    /// <summary>A condition's answer; one that throws counts as not holding.</summary>
    internal bool Holds(Condition condition)
    {
        try { return condition.Holds(this); }
        catch (Exception x)
        {
            Caught(x);
            return false;
        }
    }

    /// <summary>Where the handling of the current event's triggers has got to; part of a save made at this point.</summary>
    internal void Cursor(Trigger? trigger, int action)
    {
        _cursor = trigger;
        _cursorAction = action;
    }

    internal bool CallCondition(string name, string? arg) => _conditions.TryGetValue(name, out var test) && test(this, Current, arg);

    /// <summary>The tag every agent has that is in play and not taken out (<see cref="Simulation.TakeOut"/>).</summary>
    public const string PresentTag = "present";

    /// <summary>Why a game cannot set or remove this tag, if it is one the scenario keeps itself; otherwise null.</summary>
    internal static string? BuiltInTagProblem(string tag) =>
        tag.StartsWith("team:", StringComparison.Ordinal) ? "\"team:N\" tags follow the agent's team and cannot be set"
        : tag == PresentTag ? "the tag \"present\" follows Simulation.TakeOut and BringBack and cannot be set"
        : null;

    /// <summary>
    /// Does an agent carry a tag? "team:N" is a tag every agent of team N has, "present" one
    /// that every agent has who is in play and not taken out.
    /// </summary>
    public bool HasTag(Agent agent, string tag) => BuiltInTag(agent, tag) ?? State.IsTagged(agent.Id, tag);

    /// <summary>Whether an agent has one of the tags nobody sets; null for any other tag.</summary>
    internal static bool? BuiltInTag(Agent agent, string tag)
    {
        if (tag == PresentTag) return agent.Present;
        if (tag.StartsWith("team:", StringComparison.Ordinal))
            return int.TryParse(tag.AsSpan(5), out int team) && agent.Team == team;
        return null;
    }

    bool INames.Has(NameKind kind, string name) => kind switch
    {
        NameKind.Flag => State.IsDeclared(name, StateKind.Flag),
        NameKind.Counter => State.IsDeclared(name, StateKind.Counter),
        NameKind.Text => State.IsDeclared(name, StateKind.Text),
        // After a load the world is the save's: a zone may have gone in play, and the rules about it are set up all the same.
        NameKind.Zone => Sim.World.Zones.Has(name) || (_loadPending && _zonesNamedWhilePending.Add(name) | true),
        NameKind.Probe => Probes.Find(name) != null,
        NameKind.Watch => Sim.SightIfAny?.Knows(name) ?? false,
        NameKind.Marker => Sim.World.Markers.Has(name) || _loadPending,
        NameKind.Route => Sim.World.Routes.Has(name) || _loadPending,
        NameKind.Force => Sim.ForcesIfAny?.Find(name) != null,
        NameKind.Nerves => Sim.NervesOfFiles?.ProfileNamed(name) != null,
        NameKind.Kind => Sim.KindsIfAny?.Find(name) != null,
        NameKind.ForceVerb => Sim.Forces.Knows(name),
        NameKind.WholeRoom => Sim.RoomsIfAny?.Has(name) ?? false,
        // A room, or one of its variants: "corridor" or "corridor.long".
        NameKind.Room => Sim.RoomsIfAny is { } rooms && (rooms.Has(name) || name.LastIndexOf('.') is > 0 and var dot && rooms.Has(name[..dot], name[(dot + 1)..])),
        NameKind.Timer => Timers.Find(name) is { FromSave: false },
        NameKind.Trigger => Triggers.Find(name) != null,
        NameKind.Objective => Objectives.Find(name) != null,
        NameKind.Stage => Objectives.FindStage(name) != null,
        NameKind.Action => _actions.ContainsKey(name),
        NameKind.Condition => _conditions.ContainsKey(name),
        NameKind.Evaluator => Probes.HasEvaluator(name),
        NameKind.Building => Sim.BuildingIfAny?.DefOf(name) != null,
        NameKind.Good => Sim.World.EntityDefs.TryGet(name, out var good) && good.Carriable,
        NameKind.Fault => Sim.MachinesIfAny?.Faults.DefOf(name) != null,
        NameKind.Trap => Sim.TrapNamed(name) != null || _loadPending,
        _ => false,
    };

    // ---- the queue ----

    /// <summary>Starts collecting events without handling them. Returns whether the caller now owns the burst and has to <see cref="End"/> it.</summary>
    internal bool Begin()
    {
        if (_busy) return false;
        _busy = true;
        _burstEpoch = Epoch;
        return true;
    }

    internal void End(bool own)
    {
        if (!own) return;
        try
        {
            // After a load nothing is handled before the first step: rules may still be on their way.
            // And what was begun before a load has no business with what was loaded.
            if (Epoch == _burstEpoch && !_loadPending) Drain();
        }
        finally
        {
            _busy = false;
            if (_queue.Count == 0) { _roots.Clear(); _rootDepth.Clear(); _rootOrigin.Clear(); _rootTime.Clear(); _rootMoments.Clear(); _rootGeneration++; if (!_loadPending) Zones.ForgetGone(); }
        }
        if (_holding == 0) Rethrow();
    }

    // While above 0, what is posted is not the doing of the rule being handled: time passing inside an action.
    private int _outside;
    internal void Outside(bool begin) => _outside += begin ? 1 : -1;

    /// <summary>After a load: takes up the save's state for good and handles what has waited since. Before anything else that happens.</summary>
    internal void CatchUp()
    {
        if (_busy) return;
        if (_loadPending) FinishLoad();
        if (_queue.Count > 0) End(Begin());
    }

    // While above 0, what a listener threw is kept: the work in hand is finished first.
    private int _holding;

    private void Rethrow()
    {
        if (_thrown is not { } thrown) return;
        _thrown = null;
        thrown.Throw();
    }

    /// <summary>Keeps what listeners throw until <see cref="Release"/>, so that a piece of work (a step, time passing) is done whole.</summary>
    internal void Hold() => _holding++;

    internal void Release()
    {
        if (--_holding == 0 && !_busy) Rethrow();
    }

    /// <summary>
    /// An event the simulation tells. What a listener of the scenario throws about it is not
    /// thrown into the simulation's own telling (others listen there too): it reaches the game
    /// from the scenario's part of the step, or from the next call into the scenario.
    /// </summary>
    private void PostFromSim(in ScenarioEvent e)
    {
        // While a file is put in place what the simulation does is the load's doing, not play.
        // (What the game itself raises or sets then, in a World.Loaded listener of its own, counts.)
        if (_loading) return;
        _holding++;
        try { Post(e); }
        finally { _holding--; }
    }

    // The next event posted is for listeners only (see Waiting.Quiet); taken at once by Enqueue.
    private bool _quietNext;
    // What the stages follow when they are next looked at: the allowance of the last event handled
    // since then that was not for listeners only. NothingHandled if no event was handled at all
    // (they are looked at with every step); OnlyQuiet if all were for listeners only: then they
    // are not looked at, as they would not be without the listener.
    private int _settleRoot = NothingHandled;
    internal const int NothingHandled = -1, OnlyQuiet = -2;

    /// <summary>Puts an event of the simulation in the queue without handling anything: a change of the world is under way.</summary>
    private void Note(in ScenarioEvent e)
    {
        if (!_loading) Enqueue(e);
        _quietNext = false;
    }

    /// <summary>A watch of <see cref="Simulation.Sight"/> has something to tell.</summary>
    internal void Saw(SightWatch watch, bool seen) =>
        PostFromSim(new ScenarioEvent(ScenarioEventKind.Seen, watch.Name, watch.By, seen ? 1 : 0, seen ? 0 : 1));

    internal void NoteRoom(string room, string variant) => Note(new ScenarioEvent(ScenarioEventKind.Room, room + "." + variant, Text: variant));

    internal void TellNoted() => HandleNoted();

    /// <summary>What was noted is being told now.</summary>
    private void HandleNoted()
    {
        if (_busy || _loadPending || _loading || _queue.Count == 0) return;
        _holding++; // see PostFromSim
        try { End(Begin()); }
        finally { _holding--; }
    }

    internal void Post(in ScenarioEvent e, object? subject = null)
    {
        Enqueue(e, subject);
        // (While a file is put in place nothing runs: what the game sets then waits for the next thing that happens.)
        if (_busy || _loadPending || _loading || _queue.Count == 0) return;
        End(Begin());
    }

    private void Enqueue(in ScenarioEvent e, object? subject = null)
    {
        int root;
        bool quiet = _quietNext;
        _quietNext = false;
        bool caused = (_handling || _settling) && _now.Root >= 0 && _now.Root < _roots.Count;
        if (caused && _outside > 0)
        {
            // Time that a rule or a listener lets pass: what comes due is time's doing and has its
            // own allowance. But time set off by what time set off, and so on, has to end.
            // The first such wait fires everything on its way. What those events set off by letting
            // time pass again all draws on one allowance, that of the outside event it began with.
            int depth = Depth(_now.Root) + 1, origin = _rootOrigin[_now.Root];
            if (depth > MaxTimeDepth)
            {
                // (Not reached through the clock, which asks before it lets time pass.)
                TimeOverflow(0, 0);
                return;
            }
            // What no rule listens to costs nothing when a rule waits: a level's ticking clock does not
            // shorten a night's sleep. (By the rules alone, so that a game plays the same whoever else
            // listens. A wait of the game's own listeners is charged for everything: they hear everything.)
            // Never dropped here: the clock stops between two moments, so whatever has fired is also told.
            bool byRule = ARuleActs, heard = Triggers.AnyoneListensFor(e);
            if (depth > 1 && (!byRule || heard) && _rootTime[origin] > 0) _rootTime[origin]--;
            // A beat that no rule hears (and objectives do not follow timers) has happened and is counted.
            // It is for listeners of the game only: with none it needs no place in the queue, and with
            // one it is told and nothing else, so that who listens never changes what happens.
            if (!heard && e.Kind == ScenarioEventKind.Timer)
            {
                if (EventRaised == null && !Timers.Heard)
                {
                    Version++;
                    return;
                }
                quiet = true;
            }
            root = _roots.Count;
            _roots.Add(MaxEventsPerStep);
            _rootDepth.Add((byte)depth);
            _rootOrigin.Add(origin);
            _rootTime.Add(0);
            _rootMoments.Add(0);
        }
        else if (caused && quiet)
        {
            // For listeners only: it sets nothing off and costs its cause nothing.
            root = _now.Root;
        }
        else if (caused)
        {
            // Who feeds the rules: counted, so that what runs over can name the rule that loops and not a bystander.
            if (Triggers.AnyoneListensFor(e))
            {
                long stamp = ((long)_rootGeneration << 32) | (uint)_now.Root;
                if (_phase == 3 && _cursor != null)
                {
                    if (_cursor.FedStamp != stamp) { _cursor.FedStamp = stamp; _cursor.Fed = 0; }
                    _cursor.Fed++;
                }
                else if (!_settling)
                {
                    if (_listenersFedStamp != stamp) { _listenersFedStamp = stamp; _listenersFed = 0; }
                    _listenersFed++;
                }
            }
            // Set off by a rule or a listener: it counts against what its cause may set off.
            root = _now.Root;
            if (_roots[root] <= 0)
            {
                Overflows++;
                if (_roots[root] == 0)
                {
                    _roots[root] = -1;
                    long cause = ((long)_rootGeneration << 32) | (uint)_now.Root;
                    var busiest = Triggers.BusiestFor(cause, _phase == 3 ? _cursor : null);
                    // (Listeners of the game can keep a loop going as well as rules can.)
                    bool listeners = _listenersFedStamp == cause && _listenersFed > (busiest?.FedStamp == cause ? busiest.Fed : 0);
                    string who = _settling ? "the stages" : busiest != null && !listeners ? $"trigger '{busiest.Name}'" : listeners ? "a listener of the game" : $"a listener to {_now.Event.Kind} '{_now.Event.Name}'";
                    LastOverflow = $"{who} went over the limit of {MaxEventsPerStep} events that one cause may set off; dropped from {e.Kind} '{e.Name}' on";
                }
                return;
            }
            _roots[root]--;
        }
        else
        {
            root = _roots.Count;
            _roots.Add(MaxEventsPerStep);
            _rootDepth.Add(0);
            _rootOrigin.Add(root);
            _rootTime.Add(MaxEventsPerStep);
            _rootMoments.Add(MaxMomentsPerStep);
        }
        _queue.Enqueue(new Waiting { Event = e, Subject = subject, Root = root, Quiet = quiet });
    }

    private void Drain()
    {
        int epoch = Epoch;
        using var nobody = Sim.World.As(null); // what a rule does is not the doing of whoever set it off
        try
        {
            bool more;
            do
            {
                while (_queue.Count > 0)
                {
                    _now = _queue.Dequeue();
                    if (!_now.Quiet) _settleRoot = _now.Root;
                    else if (_settleRoot == NothingHandled) _settleRoot = OnlyQuiet;
                    Handle(epoch);
                    // A load inside a listener: what was loaded waits for the next step, as after any load.
                    if (epoch != Epoch) return;
                }
                _handling = false;
                Current = NoEvent;
                // Only what was told to listeners alone: nothing has happened that the stages could follow.
                if (_settleRoot == OnlyQuiet)
                {
                    _settleRoot = NothingHandled;
                    break;
                }
                // What the stages set off follows from the last event that was more than that.
                _now = new Waiting { Event = NoEvent, Root = _settleRoot };
                _settleRoot = NothingHandled;
                _settling = true;
                try { more = Objectives.Settle(epoch); }
                catch (Exception x)
                {
                    Caught(x);
                    more = false;
                }
                _settling = false;
                if (epoch != Epoch) return;
            }
            while (more);
        }
        finally
        {
            _handling = _settling = false;
            _cursor = null;
            Current = NoEvent;
        }
    }

    private void Handle(int epoch)
    {
        var e = _now.Event;
        Current = e;
        _handling = true;
        _cursor = null;
        // (An entity event made for listeners only is nothing happening: without the listener it would
        // not be there, and the stages must not be looked at on its account, now or with the next step.
        // A beat for listeners only has happened either way: time has passed.)
        if (!(_now.Quiet && e.Kind == ScenarioEventKind.Entity)) Version++;
        int from = _now.Resume;
        if (from < 1)
        {
            _phase = 0;
            foreach (var hear in Delegate.EnumerateInvocationList(EventRaised))
            {
                // Every listener hears it, also when one before it throws; one that loads a file is the last to hear it.
                try { hear(e); }
                catch (Exception x) { Caught(x); }
                if (epoch != Epoch) return;
            }
        }
        if (from < 2)
        {
            _phase = 1;
            try { Tell(e, _now.Subject); }
            catch (Exception x) { Caught(x); }
            if (epoch != Epoch) return;
        }
        if (from < 3)
        {
            _phase = 2;
            // (An objective that follows a probe asks its cell test, which is the game's.)
            try { if (!_now.Quiet) Objectives.OnEvent(e); }
            catch (Exception x) { Caught(x); }
            if (epoch != Epoch) return;
        }
        _phase = 3;
        if (!_now.Quiet) Triggers.Dispatch(_now, epoch);
        if (epoch == Epoch) _handling = false;
    }

    /// <summary>Raises the event of the part an event belongs to.</summary>
    private void Tell(in ScenarioEvent e, object? subject)
    {
        switch (e.Kind)
        {
            case ScenarioEventKind.Flag: case ScenarioEventKind.Counter: case ScenarioEventKind.Text: State.Tell(e); break;
            case ScenarioEventKind.Timer: if ((subject as ScenarioTimer ?? Timers.Find(e.Name)) is { } timer) Timers.Tell(timer); break;
            case ScenarioEventKind.RegionEnter: case ScenarioEventKind.RegionLeave: Zones.Tell(e, subject as Zone); break;
            case ScenarioEventKind.Objective: case ScenarioEventKind.Progress: if ((subject as Objective ?? Objectives.Find(e.Name)) is { } o) Objectives.Tell(e, o); break;
            case ScenarioEventKind.Stage: Objectives.Tell(e, null); break;
            case ScenarioEventKind.Outcome:
            {
                int epoch = Epoch;
                foreach (var hear in Delegate.EnumerateInvocationList(Resolved))
                {
                    try { hear(Outcome, OutcomeReason); }
                    catch (Exception x) { Caught(x); }
                    if (epoch != Epoch) return;
                }
                break;
            }
        }
    }

    internal void Step(bool timePasses) => Step(timePasses ? 1 : 0);

    /// <summary>
    /// The scenario's part of a simulation step. <paramref name="elapsed"/> is the simulated
    /// time that has passed, in ticks (<see cref="StepInfo.Elapsed"/>): 0 while a player of
    /// turn-based mode thinks, when the clock stands still; more than 1 for each step the
    /// world settles between two rounds.
    /// </summary>
    internal void Step(int elapsed)
    {
        Hold();
        try { StepNow(elapsed); }
        finally { Release(); }
    }

    private void StepNow(int elapsed)
    {
        if (_loadPending) FinishLoad();
        // What waited for the rules after a load (events from the save, and what has happened since) comes first.
        // (A listener that loads a file ends this step's part: the rest would be done to the loaded game.)
        int epoch = Epoch;
        if (_queue.Count > 0) End(Begin());
        if (epoch != Epoch) return;
        // While the world settles between rounds several ticks pass at once: each moment at
        // which a timer is due is handled by itself, as it would be tick by tick.
        if (elapsed > 1 && !Clock.Paused) Clock.Advance(elapsed);
        if (epoch != Epoch) return;
        bool own = Begin();
        try
        {
            if (elapsed == 1 && !Clock.Paused) Clock.TickOnce();
            Zones.Track();
            Probes.Update();
        }
        finally { End(own); }
    }

    private void AfterWorld()
    {
        if (Probes.All.Count == 0) return;
        bool own = Begin();
        try { Probes.Update(); }
        finally { End(own); }
    }

    private void OnRoundStarted(int round)
    {
        if (_loading) return;
        bool own = Begin();
        _holding++;
        try
        {
            // The world has settled between the two rounds by now (the clock counted that with
            // the steps of the settling): the old round ends and the new one starts at the same moment.
            if (round > 1) Post(new ScenarioEvent(ScenarioEventKind.RoundEnd, "", Value: round - 1));
            Post(new ScenarioEvent(ScenarioEventKind.RoundStart, "", Value: round));
        }
        finally
        {
            try { End(own); }
            finally { _holding--; }
        }
    }
}
