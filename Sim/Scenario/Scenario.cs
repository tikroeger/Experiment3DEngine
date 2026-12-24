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
}

/// <summary>Something that happened, with a small payload. Agent is an agent id, or -1.</summary>
public readonly record struct ScenarioEvent(ScenarioEventKind Kind, string Name, int Agent = -1, long Value = 0, long Old = 0, string? Text = null);

public enum ScenarioOutcome : byte { None, Won, Lost }

internal enum NameKind { Flag, Counter, Text, Zone, Probe, Timer, Trigger, Objective, Stage, Action, Condition, Evaluator }

/// <summary>Answers whether a name of some kind exists: the live scenario, or a scenario plus a file being checked.</summary>
internal interface INames
{
    bool Has(NameKind kind, string name);
}

internal sealed class NameScope(INames parent) : INames
{
    private readonly HashSet<(NameKind, string)> _own = new();
    public bool Add(NameKind kind, string name) => _own.Add((kind, name));
    public bool Has(NameKind kind, string name) => _own.Contains((kind, name)) || parent.Has(kind, name);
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
/// trigger therefore queues it. At most <see cref="MaxEventsPerStep"/> events are handled
/// per step; the rest are dropped and counted in <see cref="Overflows"/>.
///
/// The same holds for everything the scenario tells a game: every event of its parts
/// (<see cref="StateStore.FlagChanged"/>, <see cref="TimerSet.Fired"/>,
/// <see cref="ZoneWatch.Entered"/>, <see cref="ObjectiveSet.Changed"/> and the rest) is
/// raised from the queue, in the order things happened, when all state is in place. A
/// handler may therefore do anything — change what it is told about, start the timer
/// that just fired, reopen the objective, add rules, remove zones, save, load — and what
/// that causes waits its turn in the queue and counts against the same limit. If a
/// handler throws, the exception reaches the caller (of the step, or of whatever was
/// called between steps); the events still waiting are handled the next time.
/// </summary>
public sealed partial class Scenario : INames
{
    private readonly Queue<(ScenarioEvent Event, object? Subject)> _queue = new();
    private readonly Dictionary<string, Action<Scenario, ScenarioEvent, string?>> _actions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<Scenario, ScenarioEvent, string?, bool>> _conditions = new(StringComparer.Ordinal);
    private bool _busy;
    private int _budget;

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

        // What the simulation and the world do while a file is put in place is the load's doing, not play.
        sim.TurnStarted += a => { if (!_reloaded) Post(new ScenarioEvent(ScenarioEventKind.TurnStart, "", a.Id)); };
        sim.TurnEnded += a => { if (!_reloaded) Post(new ScenarioEvent(ScenarioEventKind.TurnEnd, "", a.Id)); };
        sim.RoundStarted += OnRoundStarted;
        sim.ModeChanged += m => { if (!_reloaded) Post(new ScenarioEvent(ScenarioEventKind.Mode, m == TimeMode.TurnBased ? "turns" : "realtime", Value: m == TimeMode.TurnBased ? 1 : 0)); };
        AttachSave();
        AttachEntities();
        sim.World.Reloaded += ResetRun;
        sim.AddSystem(SystemName, StepPhase.AfterAgents, SystemOrder, info => Step(info.Elapsed));
        sim.AddSystem(SystemName + ".world", StepPhase.AfterWorld, SystemOrder, _ => AfterWorld());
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

    /// <summary>The most events handled in one step (or in one burst between steps). What is left then is dropped.</summary>
    public int MaxEventsPerStep { get; set; } = 1000;
    /// <summary>Events dropped because a step ran into <see cref="MaxEventsPerStep"/>: a sign of rules that set each other off without end.</summary>
    public long Overflows { get; internal set; }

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
    /// <summary>Counts loads: what is being handled when the run-time state is replaced is abandoned.</summary>
    internal int Epoch { get; private set; }
    internal int QueueCount => _queue.Count;

    internal Agent? AgentById(int id) => id >= 0 && id < Sim.Agents.Count ? Sim.Agents[id] : null;

    /// <summary>
    /// Raises a named game event: triggers with that source run, and <see cref="EventRaised"/>
    /// reports it. This is how a game forwards anything the simulation tells it ("spotted",
    /// "lever-pulled") into its rules.
    /// </summary>
    public void Raise(string name, Agent? agent = null, long value = 0, string? text = null) =>
        Post(new ScenarioEvent(ScenarioEventKind.Game, name, agent?.Id ?? -1, value, 0, text));

    /// <summary>Ends the scenario. Only the first call counts.</summary>
    public void Resolve(ScenarioOutcome outcome, string reason = "")
    {
        if (outcome == ScenarioOutcome.None || Outcome != ScenarioOutcome.None) return;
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

    internal bool CallCondition(string name, string? arg) => _conditions.TryGetValue(name, out var test) && test(this, Current, arg);

    /// <summary>Does an agent carry a tag? "team:N" is a tag every agent of team N has.</summary>
    public bool HasTag(Agent agent, string tag)
    {
        if (tag.StartsWith("team:", StringComparison.Ordinal))
            return int.TryParse(tag.AsSpan(5), out int team) && agent.Team == team;
        return State.IsTagged(agent.Id, tag);
    }

    bool INames.Has(NameKind kind, string name) => kind switch
    {
        NameKind.Flag => State.HasFlag(name),
        NameKind.Counter => State.HasCounter(name),
        NameKind.Text => State.HasText(name),
        NameKind.Zone => Sim.World.Zones.TryGet(name, out _),
        NameKind.Probe => Probes.Find(name) != null,
        NameKind.Timer => Timers.Find(name) is { FromSave: false },
        NameKind.Trigger => Triggers.Find(name) != null,
        NameKind.Objective => Objectives.Find(name) != null,
        NameKind.Stage => Objectives.FindStage(name) != null,
        NameKind.Action => _actions.ContainsKey(name),
        NameKind.Condition => _conditions.ContainsKey(name),
        NameKind.Evaluator => Probes.HasEvaluator(name),
        _ => false,
    };

    // ---- the queue ----

    /// <summary>Starts collecting events without handling them. Returns whether the caller now owns the burst and has to <see cref="End"/> it.</summary>
    internal bool Begin()
    {
        if (_busy) return false;
        if (_reloaded) TellReloaded();
        _busy = true;
        _budget = MaxEventsPerStep;
        return true;
    }

    internal void End(bool own)
    {
        if (!own) return;
        try { Drain(); }
        finally { _busy = false; }
    }

    internal void Post(in ScenarioEvent e, object? subject = null)
    {
        _queue.Enqueue((e, subject));
        if (_busy) return;
        End(Begin());
    }

    private void Drain()
    {
        try
        {
            do
            {
                while (_queue.Count > 0)
                {
                    if (_budget <= 0)
                    {
                        Overflows += _queue.Count;
                        _queue.Clear();
                        return;
                    }
                    _budget--;
                    var (e, subject) = _queue.Dequeue();
                    Current = e;
                    Version++;
                    // A handler that loads a save replaces what this event was about: the rest of it is dropped.
                    int epoch = Epoch;
                    EventRaised?.Invoke(e);
                    if (epoch == Epoch) Tell(e, subject);
                    if (epoch != Epoch) continue;
                    Objectives.OnEvent(e);
                    Triggers.Dispatch(e);
                }
                Current = NoEvent;
            }
            while (Objectives.Settle());
        }
        finally { Current = NoEvent; }
    }

    /// <summary>Raises the event of the part an event belongs to.</summary>
    private void Tell(in ScenarioEvent e, object? subject)
    {
        switch (e.Kind)
        {
            case ScenarioEventKind.Flag: case ScenarioEventKind.Counter: case ScenarioEventKind.Text: State.Tell(e); break;
            case ScenarioEventKind.Timer: Timers.Tell((ScenarioTimer)subject!); break;
            case ScenarioEventKind.RegionEnter: case ScenarioEventKind.RegionLeave: Zones.Tell(e, (Zone)subject!); break;
            case ScenarioEventKind.Objective: case ScenarioEventKind.Progress: case ScenarioEventKind.Stage: Objectives.Tell(e, subject); break;
            case ScenarioEventKind.Outcome: Resolved?.Invoke(Outcome, OutcomeReason); break;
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
        if (_loadPending) FinishLoad();
        if (_reloaded) TellReloaded();
        bool own = Begin();
        try
        {
            if (elapsed == 1 && !Clock.Paused) Clock.TickOnce();
            else if (elapsed > 1 && !Clock.Paused) Clock.Advance(elapsed);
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
        if (_reloaded) return;
        bool own = Begin();
        try
        {
            // The world has settled between the two rounds by now (the clock counted that with
            // the steps of the settling): the old round ends and the new one starts at the same moment.
            if (round > 1) Post(new ScenarioEvent(ScenarioEventKind.RoundEnd, "", Value: round - 1));
            Post(new ScenarioEvent(ScenarioEventKind.RoundStart, "", Value: round));
        }
        finally { End(own); }
    }
}
