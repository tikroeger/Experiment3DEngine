namespace Sim.Scenarios;

/// <summary>A further test on an event's value, for sources that carry one.</summary>
public enum ValueTest : byte
{
    Any,
    /// <summary>The new value is exactly this.</summary>
    Becomes,
    /// <summary>The value was below this and is now at or above it.</summary>
    RisesTo,
    /// <summary>The value was above this and is now at or below it.</summary>
    FallsTo,
}

/// <summary>What a trigger listens for: a kind of event, optionally only of one name, optionally only when its value passes a test.</summary>
public readonly record struct TriggerSource(ScenarioEventKind Kind, string? Name = null, ValueTest Test = ValueTest.Any, long Value = 0)
{
    public static TriggerSource Enter(string? zone = null) => new(ScenarioEventKind.RegionEnter, zone);
    public static TriggerSource Leave(string? zone = null) => new(ScenarioEventKind.RegionLeave, zone);
    public static TriggerSource Timer(string? timer = null) => new(ScenarioEventKind.Timer, timer);
    public static TriggerSource Event(string? name = null) => new(ScenarioEventKind.Game, name);
    public static TriggerSource Flag(string? flag = null) => new(ScenarioEventKind.Flag, flag);
    public static TriggerSource FlagBecomes(string flag, bool value) => new(ScenarioEventKind.Flag, flag, ValueTest.Becomes, value ? 1 : 0);
    public static TriggerSource Counter(string? counter = null) => new(ScenarioEventKind.Counter, counter);
    public static TriggerSource CounterRisesTo(string counter, long value) => new(ScenarioEventKind.Counter, counter, ValueTest.RisesTo, value);
    public static TriggerSource CounterFallsTo(string counter, long value) => new(ScenarioEventKind.Counter, counter, ValueTest.FallsTo, value);
    public static TriggerSource Text(string? text = null) => new(ScenarioEventKind.Text, text);
    public static TriggerSource Tag(string? tag = null) => new(ScenarioEventKind.Tag, tag);
    /// <summary>Somebody got the tag (true) or lost it.</summary>
    public static TriggerSource TagBecomes(string tag, bool has) => new(ScenarioEventKind.Tag, tag, ValueTest.Becomes, has ? 1 : 0);
    public static TriggerSource TurnStart => new(ScenarioEventKind.TurnStart);
    public static TriggerSource TurnEnd => new(ScenarioEventKind.TurnEnd);
    public static TriggerSource RoundStart => new(ScenarioEventKind.RoundStart);
    public static TriggerSource RoundEnd => new(ScenarioEventKind.RoundEnd);
    public static TriggerSource Mode(string? mode = null) => new(ScenarioEventKind.Mode, mode);
    public static TriggerSource Day => new(ScenarioEventKind.Day);
    public static TriggerSource Objective(string? objective = null) => new(ScenarioEventKind.Objective, objective);
    public static TriggerSource ObjectiveBecomes(string objective, ObjectiveState state) => new(ScenarioEventKind.Objective, objective, ValueTest.Becomes, (long)state);
    /// <summary>The progress of an objective changed (Value is the progress).</summary>
    public static TriggerSource Progress(string? objective = null) => new(ScenarioEventKind.Progress, objective);
    public static TriggerSource Stage(string? stage = null) => new(ScenarioEventKind.Stage, stage);
    public static TriggerSource Probe(string? probe = null) => new(ScenarioEventKind.Probe, probe);
    /// <summary>What a watch (<see cref="Simulation.Sight"/>) waits for came into sight (Value 1) or went out of it (0).</summary>
    public static TriggerSource Seen(string? watch = null) => new(ScenarioEventKind.Seen, watch);
    public static TriggerSource SeenBecomes(string watch, bool seen) => new(ScenarioEventKind.Seen, watch, ValueTest.Becomes, seen ? 1 : 0);
    /// <summary>A room has got this variant (<see cref="Simulation.Rooms"/>).</summary>
    public static TriggerSource RoomBecomes(string room, string variant) => new(ScenarioEventKind.Room, room + "." + variant);
    public static TriggerSource Outcome(string? outcome = null) => new(ScenarioEventKind.Outcome, outcome);
    /// <summary>A state value of an entity changed ("open", "on"), or what = "placement" or "removed". See <see cref="Scenario.HandleOf"/> for the name.</summary>
    public static TriggerSource Entity(string handle, string what) => new(ScenarioEventKind.Entity, handle + "." + what);
    /// <summary>An agent did something to an entity: used a lever ("toggle"), opened a chest ("open").</summary>
    public static TriggerSource EntityUsed(string handle, string verb) => new(ScenarioEventKind.Entity, handle + ":" + verb);
    public static TriggerSource EntityBecomes(string handle, string key, bool value) => new(ScenarioEventKind.Entity, handle + "." + key, ValueTest.Becomes, value ? 1 : 0);
    /// <summary>An entity was put somewhere: taken by an agent is <see cref="EntityPlacement.Held"/>.</summary>
    public static TriggerSource EntityPlaced(string handle, EntityPlacement placement) => new(ScenarioEventKind.Entity, handle + ".placement", ValueTest.Becomes, (long)placement);
    /// <summary>Something happened to a trap (Value is the <see cref="TrapNewsKind"/>).</summary>
    public static TriggerSource Trap(string? trap = null) => new(ScenarioEventKind.Trap, trap);
    public static TriggerSource TrapBecomes(string trap, TrapNewsKind what) => new(ScenarioEventKind.Trap, trap, ValueTest.Becomes, (long)what);

    internal bool Passes(in ScenarioEvent e) => Test switch
    {
        // (A probe also reports when only the number of its cells changed.)
        ValueTest.Becomes => e.Value == Value && (e.Kind != ScenarioEventKind.Probe || e.Old != e.Value),
        ValueTest.RisesTo => e.Old < Value && e.Value >= Value,
        ValueTest.FallsTo => e.Old > Value && e.Value <= Value,
        _ => true,
    };

    /// <summary>The kind of name a source of this kind refers to, if any.</summary>
    internal static NameKind? NameKindOf(ScenarioEventKind kind) => kind switch
    {
        ScenarioEventKind.RegionEnter or ScenarioEventKind.RegionLeave => NameKind.Zone,
        ScenarioEventKind.Timer => NameKind.Timer,
        ScenarioEventKind.Flag => NameKind.Flag,
        ScenarioEventKind.Counter => NameKind.Counter,
        ScenarioEventKind.Text => NameKind.Text,
        ScenarioEventKind.Objective or ScenarioEventKind.Progress => NameKind.Objective,
        ScenarioEventKind.Stage => NameKind.Stage,
        ScenarioEventKind.Probe => NameKind.Probe,
        ScenarioEventKind.Trap => NameKind.Trap,
        ScenarioEventKind.Seen => NameKind.Watch,
        ScenarioEventKind.Room => NameKind.Room,
        _ => null,
    };
}

public enum ActionKind : byte
{
    Set, Add, StartTimer, StopTimer, PauseTimer, ResumeTimer, Raise, Enable, Disable,
    Objective, Progress, NextStage, GoToStage, Tag, Untag, Call, Win, Lose,
    SetEntity, ToggleEntity, Trap, MoveEntity, PlayLights, MoveLevel, MoveAlong, ExchangeRoom, CallOffRoom, UseForce, Bring, TakeAway,
}

/// <summary>
/// One thing a trigger does. Made with the static methods; plain data, so it can be
/// written to a file and read back.
/// </summary>
public sealed class TriggerAction
{
    private TriggerAction(ActionKind kind, string target = "")
    {
        Kind = kind;
        Target = target;
    }

    public ActionKind Kind { get; }
    /// <summary>The name acted on: a flag, counter, text, timer, event, trigger, objective, stage, tag or registered action.</summary>
    public string Target { get; }
    public long Value { get; private init; }
    public string? Text { get; private init; }
    /// <summary>For <see cref="ActionKind.Set"/>: which kind of state the target is.</summary>
    public StateKind SetKind { get; private init; }
    /// <summary>For <see cref="ActionKind.MoveLevel"/>: how long it takes, in ticks.</summary>
    public long Over { get; private init; }
    /// <summary>For the entity actions: the state value acted on.</summary>
    public string? Key { get; private init; }
    /// <summary>For <see cref="ActionKind.UseForce"/>: what is to be done.</summary>
    public ForceOrder? Order { get; private init; }
    /// <summary>For <see cref="ActionKind.Bring"/>: what it is tied to, if not to what its kind says.</summary>
    public string? Tie { get; private init; }

    public static TriggerAction SetFlag(string flag, bool value = true) => new(ActionKind.Set, flag) { SetKind = StateKind.Flag, Value = value ? 1 : 0 };
    public static TriggerAction SetCounter(string counter, long value) => new(ActionKind.Set, counter) { SetKind = StateKind.Counter, Value = value };
    public static TriggerAction SetText(string text, string value) => new(ActionKind.Set, text) { SetKind = StateKind.Text, Text = value };
    public static TriggerAction Add(string counter, long by = 1) => new(ActionKind.Add, counter) { Value = by };
    /// <summary>Starts a timer (over). <paramref name="delay"/>, in the timer's unit, replaces its own; -1 keeps it.</summary>
    public static TriggerAction StartTimer(string timer, long delay = -1) => new(ActionKind.StartTimer, timer) { Value = delay };
    public static TriggerAction StopTimer(string timer) => new(ActionKind.StopTimer, timer);
    public static TriggerAction PauseTimer(string timer) => new(ActionKind.PauseTimer, timer);
    public static TriggerAction ResumeTimer(string timer) => new(ActionKind.ResumeTimer, timer);
    /// <summary>Raises a named game event. The agent of the event being handled is passed along.</summary>
    public static TriggerAction Raise(string name, long value = 0, string? text = null) => new(ActionKind.Raise, name) { Value = value, Text = text };
    public static TriggerAction Enable(string trigger) => new(ActionKind.Enable, trigger);
    public static TriggerAction Disable(string trigger) => new(ActionKind.Disable, trigger);
    public static TriggerAction Objective(string objective, ObjectiveState state) => new(ActionKind.Objective, objective) { Value = (long)state };
    public static TriggerAction Progress(string objective, long by = 1) => new(ActionKind.Progress, objective) { Value = by };
    public static TriggerAction NextStage() => new(ActionKind.NextStage);
    public static TriggerAction GoToStage(string stage) => new(ActionKind.GoToStage, stage);
    /// <summary>Tags the agent of the event being handled.</summary>
    public static TriggerAction Tag(string tag) => new(ActionKind.Tag, tag);
    public static TriggerAction Untag(string tag) => new(ActionKind.Untag, tag);
    /// <summary>Calls an action a game registered with <see cref="Scenario.RegisterAction"/>.</summary>
    public static TriggerAction Call(string action, string? argument = null) => new(ActionKind.Call, action) { Text = argument };
    /// <summary>Sets a state value on every entity with the handle (see <see cref="Scenario.HandleOf"/>): opens a door, switches a lamp.</summary>
    public static TriggerAction SetEntity(string handle, string key, bool value) => new(ActionKind.SetEntity, handle) { Key = key, SetKind = StateKind.Flag, Value = value ? 1 : 0 };
    public static TriggerAction SetEntity(string handle, string key, long value) => new(ActionKind.SetEntity, handle) { Key = key, SetKind = StateKind.Counter, Value = value };
    public static TriggerAction SetEntity(string handle, string key, string value) => new(ActionKind.SetEntity, handle) { Key = key, SetKind = StateKind.Text, Text = value };
    /// <summary>Flips a yes-or-no state value on every entity with the handle.</summary>
    public static TriggerAction ToggleEntity(string handle, string key) => new(ActionKind.ToggleEntity, handle) { Key = key };
    /// <summary>What to do with a trap: "setoff", "arm", "disarm", "jam", "reveal" (to the agent of the event being handled) or "mark" (for everybody).</summary>
    public static TriggerAction Trap(string trap, string order) => new(ActionKind.Trap, trap) { Text = order };
    /// <summary>
    /// Puts the first entity of that name into the cell of a marker, turned as the marker says if it says so,
    /// from wherever it is. Nothing happens if there is no room. For things that stand in cells.
    /// </summary>
    public static TriggerAction MoveEntity(string handle, string marker) => new(ActionKind.MoveEntity, handle) { Text = marker };
    /// <summary>Puts the first entity of that name one point further along a route (<see cref="Scenario.MoveEntityAlong"/>): a thing that is nearer each time.</summary>
    public static TriggerAction MoveAlong(string handle, string route) => new(ActionKind.MoveAlong, handle) { Text = route };
    /// <summary>
    /// Gives a room another variant (<see cref="RoomSim.Exchange"/>), or not, if somebody is in the way. <paramref name="unseenBy"/> is a tag: not while one
    /// of those sees into it. <paramref name="waits"/>: then as soon as that is over (<see cref="RoomSim.ExchangeWhenPossible"/>). That it happened tells
    /// <see cref="TriggerSource.RoomBecomes"/>.
    /// </summary>
    public static TriggerAction ExchangeRoom(string room, string variant, bool withPeople = false, string? unseenBy = null, bool waits = false) =>
        new(ActionKind.ExchangeRoom, room) { Text = variant, Key = unseenBy, Value = (withPeople ? 1 : 0) | (waits ? 2 : 0) };
    /// <summary>A room that waits to be exchanged stays as it is.</summary>
    public static TriggerAction CallOffRoom(string room) => new(ActionKind.CallOffRoom, room);
    /// <summary>
    /// Brings somebody of a kind to a marker, or beside it if somebody is there (<see cref="AgentKinds.Bring"/>), under a name (null: that of the kind), and tied to
    /// another zone or thing than the kind says, if <paramref name="tie"/> names one.
    /// </summary>
    public static TriggerAction Bring(string kind, string marker, string? name = null, string? tie = null) => new(ActionKind.Bring, kind) { Key = marker, Text = name, Tie = tie };
    /// <summary>Takes everybody with a tag out of the game for good. What they carry is put down.</summary>
    public static TriggerAction TakeAway(string tag) => new(ActionKind.TakeAway, tag);
    /// <summary>Lets a force do something (<see cref="ForceSim.Do"/>).</summary>
    public static TriggerAction UseForce(ForceOrder order) => new(ActionKind.UseForce, (order ?? throw new ArgumentNullException(nameof(order))).Thing) { Order = order };
    /// <summary>
    /// Lets every lamp of a name follow a play (<see cref="LightPlays.PlayRow"/>), one after the other if they are to begin
    /// <paramref name="apart"/> ticks apart: the nearest to a marker first, if one is named.
    /// </summary>
    public static TriggerAction PlayLights(string lamps, string play, string? from = null, long apart = 0) =>
        new(ActionKind.PlayLights, lamps) { Text = play, Key = from, Value = apart };
    /// <summary>
    /// Lets a liquid source (<see cref="LiquidSources"/>) rise or sink to a height, in centimetres above the bottom of the cells with Y = 0,
    /// within so many ticks; 0 is at once. Nothing happens if there is no source of that name.
    /// </summary>
    public static TriggerAction MoveLevel(string source, long centimetres, long ticks = 0) => new(ActionKind.MoveLevel, source) { Value = centimetres, Over = ticks };
    public static TriggerAction Win(string reason = "") => new(ActionKind.Win) { Text = reason };
    public static TriggerAction Lose(string reason = "") => new(ActionKind.Lose) { Text = reason };

    internal void Run(Scenario s)
    {
        switch (Kind)
        {
            case ActionKind.Set:
                if (SetKind == StateKind.Flag) s.State.SetFlag(Target, Value != 0);
                else if (SetKind == StateKind.Counter) s.State.SetCounter(Target, Value);
                else s.State.SetText(Target, Text ?? "");
                break;
            case ActionKind.Add: s.State.Add(Target, Value); break;
            case ActionKind.StartTimer: if (s.Timers.Find(Target) is { } t) s.Timers.Start(t, Value); break;
            case ActionKind.StopTimer: if (s.Timers.Find(Target) != null) s.Timers.Stop(Target); break;
            case ActionKind.PauseTimer: if (s.Timers.Find(Target) != null) s.Timers.Pause(Target); break;
            case ActionKind.ResumeTimer: if (s.Timers.Find(Target) != null) s.Timers.Resume(Target); break;
            case ActionKind.Raise: s.Post(new ScenarioEvent(ScenarioEventKind.Game, Target, s.Current.Agent, Value, 0, Text)); break;
            case ActionKind.Enable: if (s.Triggers.Find(Target) is { } on) on.Enabled = true; break;
            case ActionKind.Disable: if (s.Triggers.Find(Target) is { } off) off.Enabled = false; break;
            case ActionKind.Objective: if (s.Objectives.Find(Target) is { } o) s.Objectives.Set(o, (ObjectiveState)Value); break;
            case ActionKind.Progress: if (s.Objectives.Find(Target) is { } p) s.Objectives.SetProgress(p, p.Progress + Value); break;
            case ActionKind.NextStage: s.Objectives.NextStage(); break;
            case ActionKind.GoToStage: s.Objectives.GoToStage(Target); break;
            case ActionKind.Tag: if (s.EventAgent is { } a) s.State.Tag(a, Target); break;
            case ActionKind.Untag: if (s.Current.Agent >= 0) s.State.SetTag(s.Current.Agent, Target, false); break;
            case ActionKind.Call: s.CallAction(Target, Text); break;
            case ActionKind.SetEntity:
                s.ChangeEntitiesByRule(Target, Key!, SetKind == StateKind.Flag ? EntityValue.Of(Value != 0) : SetKind == StateKind.Counter ? EntityValue.Of((double)Value) : EntityValue.Of(Text ?? ""), toggle: false);
                break;
            case ActionKind.ToggleEntity: s.ChangeEntitiesByRule(Target, Key!, default, toggle: true); break;
            case ActionKind.Trap: s.OrderTrap(Target, Text ?? ""); break;
            case ActionKind.MoveEntity: s.MoveEntity(Target, Text!); break;
            case ActionKind.MoveAlong: s.MoveEntityAlong(Target, Text!); break;
            case ActionKind.ExchangeRoom:
                var unseenBy = Key == null ? null : Viewers.Tagged(Key);
                if ((Value & 2) != 0) s.Sim.Rooms.ExchangeWhenPossible(Target, Text!, (Value & 1) != 0, unseenBy);
                else s.Sim.Rooms.Exchange(Target, Text!, (Value & 1) != 0, unseenBy);
                break;
            case ActionKind.CallOffRoom: s.Sim.Rooms.CallOff(Target); break;
            case ActionKind.UseForce: s.Sim.Forces.Do(Order!); break;
            case ActionKind.Bring: s.Sim.Kinds.Bring(Target, Key!, Text, Tie); break;
            case ActionKind.TakeAway: s.TakeAway(Target); break;
            case ActionKind.PlayLights:
                s.Sim.LightPlays.PlayRow(Target, Text!, Key != null && s.Sim.World.Markers.TryGet(Key, out var from) ? from.Cell : null, Value);
                break;
            case ActionKind.MoveLevel: s.Sim.LiquidsIfAny?.Find(Target)?.MoveTo(Value / 100.0, Over / 60.0); break;
            case ActionKind.Win: s.Resolve(ScenarioOutcome.Won, Text ?? ""); break;
            case ActionKind.Lose: s.Resolve(ScenarioOutcome.Lost, Text ?? ""); break;
        }
    }

    /// <summary>What is wrong with this action given the names that exist, or null.</summary>
    internal string? Problem(INames names)
    {
        string? Need(NameKind kind, string what) => names.Has(kind, Target) ? null : $"unknown {what} '{Target}'";
        switch (Kind)
        {
            case ActionKind.Set:
                return SetKind switch
                {
                    StateKind.Flag => Need(NameKind.Flag, "flag"),
                    StateKind.Counter => Need(NameKind.Counter, "counter"),
                    _ => Need(NameKind.Text, "text"),
                };
            case ActionKind.Add: return Need(NameKind.Counter, "counter");
            case ActionKind.StartTimer: case ActionKind.StopTimer: case ActionKind.PauseTimer: case ActionKind.ResumeTimer:
                return Need(NameKind.Timer, "timer");
            case ActionKind.Enable: case ActionKind.Disable: return Need(NameKind.Trigger, "trigger");
            case ActionKind.Objective: case ActionKind.Progress: return Need(NameKind.Objective, "objective");
            case ActionKind.GoToStage: return Need(NameKind.Stage, "stage");
            case ActionKind.Call: return Need(NameKind.Action, "registered action");
            case ActionKind.Raise: return Target.Length == 0 ? "an event needs a name" : null;
            case ActionKind.SetEntity: case ActionKind.ToggleEntity:
                return Target.Length == 0 ? "an entity needs a name" : string.IsNullOrEmpty(Key) ? "which state value of the entity?" : null;
            case ActionKind.Trap:
                return Need(NameKind.Trap, "trap") ?? (Array.IndexOf(Scenario.TrapOrders, Text) < 0 ? $"a trap cannot be told to '{Text}' (known: {string.Join(", ", Scenario.TrapOrders)})" : null);
            case ActionKind.MoveEntity:
                return Target.Length == 0 ? "an entity needs a name" : names.Has(NameKind.Marker, Text ?? "") ? null : $"unknown marker '{Text}'";
            case ActionKind.MoveAlong:
                return Target.Length == 0 ? "an entity needs a name" : names.Has(NameKind.Route, Text ?? "") ? null : $"unknown route '{Text}'";
            case ActionKind.ExchangeRoom:
                return Need(NameKind.Room, "room") ?? (names.Has(NameKind.Room, Target + "." + Text) ? null : $"the room '{Target}' has no variant '{Text}'")
                    ?? (Key == null ? null : Scenario.NameProblem(Key, "tag"));
            case ActionKind.CallOffRoom:
                return Need(NameKind.Room, "room") ?? (names.Has(NameKind.WholeRoom, Target) ? null : $"'{Target}' is a variant: what is called off is whatever the room waits for, so name the room");
            case ActionKind.Bring:
                return Need(NameKind.Kind, "kind") ?? (names.Has(NameKind.Marker, Key ?? "") ? null : $"unknown marker '{Key}'") ?? (Text == null ? null : Scenario.NameProblem(Text, "person"));
            case ActionKind.TakeAway: return Target.Length == 0 ? "take whom away? A tag is needed" : null;
            case ActionKind.UseForce:
                if (Order!.Problem() is { } problem) return problem;
                if (!names.Has(NameKind.Force, Order.Force)) return $"unknown force '{Order.Force}'";
                if (Order.Verb != null && !names.Has(NameKind.ForceVerb, Order.Verb)) return $"forces do not know the verb '{Order.Verb}'";
                foreach (string? marker in (string?[])[Order.From, Order.To])
                    if (marker != null && !names.Has(NameKind.Marker, marker)) return $"unknown marker '{marker}'";
                return null;
            case ActionKind.PlayLights:
                return Target.Length == 0 ? "the lamps need a name"
                    : Key != null && !names.Has(NameKind.Marker, Key) ? $"unknown marker '{Key}'"
                    : Value is < 0 or > ScenarioClock.MaxDuration ? "'apart' must be a length of time" : null;
            case ActionKind.MoveLevel:
                return Target.Length == 0 ? "a liquid source needs a name"
                    : Math.Abs((decimal)Value) > LiquidSource.MaxHeight * 100 ? $"a level is at most {LiquidSource.MaxHeight * 100} cm from 0"
                    : Over is < 0 or > LiquidSource.MaxTicks ? "a level moves for a year at most" : null;
            case ActionKind.Tag: case ActionKind.Untag:
                return Target.Length == 0 ? "a tag needs a name" : Scenario.BuiltInTagProblem(Target);
            default: return null;
        }
    }
}

/// <summary>
/// A rule: when <see cref="On"/> happens and <see cref="If"/> holds, do <see cref="Do"/>.
/// The definition is fixed once added; what changes while playing (and is saved) is
/// <see cref="Enabled"/>, <see cref="Fired"/> and the end of the cooldown.
/// </summary>
public sealed class Trigger
{
    public Trigger(string name, TriggerSource on, params TriggerAction[] actions)
    {
        Name = name;
        On = on;
        Do = actions;
    }

    public string Name { get; }
    public TriggerSource On { get; }
    public Condition? If { get; init; }
    public IReadOnlyList<TriggerAction> Do { get; }
    /// <summary>Of the triggers listening for one event, higher runs first; equal ones run in the order they were added.</summary>
    public int Priority { get; init; }
    /// <summary>How often it may fire in all; 0 for no limit, 1 for once.</summary>
    public int MaxFires { get; init; }
    /// <summary>After firing it stays quiet for this long, in ticks of scenario time.</summary>
    public long Cooldown { get; init; }
    /// <summary>Whether it is enabled to begin with.</summary>
    public bool StartEnabled { get; init; } = true;

    public bool Enabled { get; set; } = true;
    /// <summary>How often it has fired.</summary>
    public long Fired { get; internal set; }
    /// <summary>The scenario tick from which it may fire again.</summary>
    public long ReadyAt { get; internal set; }
    internal long Sequence;

    // How many events that rules listen for it has posted for one cause (see Scenario.LastOverflow). Not saved.
    internal long FedStamp = -1, Fed;

    internal void Problems(INames names, List<string> into, string where)
    {
        if (Scenario.NameProblem(Name, "trigger") is { } name) into.Add($"{where}: {name}");
        if (MaxFires < 0 || Cooldown < 0) into.Add($"{where}: 'max' and 'cooldown' cannot be negative");
        if (Cooldown > ScenarioClock.MaxDuration) into.Add($"{where}: 'cooldown' is longer than any game");
        if (On.Name != null && TriggerSource.NameKindOf(On.Kind) is { } kind && !names.Has(kind, On.Name))
            into.Add($"{where}.on: unknown {kind.ToString().ToLowerInvariant()} '{On.Name}'");
        for (int i = 0; i < Do.Count; i++)
            if (Do[i].Problem(names) is { } problem) into.Add($"{where}.do[{i}]: {problem}");
    }
}

/// <summary>
/// The rules of a scenario. For one event the triggers listening for it are tried in
/// order of priority (highest first), then in the order they were added; each sees what
/// the ones before it changed. Their actions never run other triggers directly: what
/// they cause is queued behind the events already waiting.
/// </summary>
public sealed class TriggerSet
{
    private readonly Scenario _s;
    private readonly List<Trigger> _all = new();
    private readonly Dictionary<string, Trigger> _byName = new(StringComparer.Ordinal);
    private Dictionary<(ScenarioEventKind, string), List<Trigger>> _named = new();
    private List<Trigger>?[] _any = new List<Trigger>?[Enum.GetValues<ScenarioEventKind>().Length];
    private bool _indexStale;
    private readonly int[] _perKind = new int[Enum.GetValues<ScenarioEventKind>().Length];

    internal bool ListensFor(ScenarioEventKind kind) => _perKind[(int)kind] > 0;

    /// <summary>Is there a trigger that an event of this kind and name could set off?</summary>
    internal bool AnyoneListensFor(in ScenarioEvent e)
    {
        if (_perKind[(int)e.Kind] == 0) return false;
        if (_indexStale) Reindex();
        return _any[(int)e.Kind] is { Count: > 0 } || (e.Name != null && _named.ContainsKey((e.Kind, e.Name)));
    }

    /// <summary>The trigger that has posted most of what rules listen for, for one cause; the given one if none has.</summary>
    internal Trigger? BusiestFor(long stamp, Trigger? otherwise)
    {
        var best = otherwise;
        long most = otherwise != null && otherwise.FedStamp == stamp ? otherwise.Fed : 0;
        foreach (var t in _all)
            if (t.FedStamp == stamp && t.Fed > most) { best = t; most = t.Fed; }
        return best;
    }

    internal TriggerSet(Scenario s) => _s = s;

    /// <summary>All triggers, in the order they were added.</summary>
    public IReadOnlyList<Trigger> All => _all;
    public Trigger this[string name] => _byName.TryGetValue(name, out var t) ? t : throw new KeyNotFoundException($"No trigger '{name}'");
    public Trigger? Find(string name) => _byName.GetValueOrDefault(name);

    /// <summary>Raised after a trigger has fired and its actions have run, with the event that set it off.</summary>
    public event Action<Trigger, ScenarioEvent>? Fired;

    /// <summary>
    /// Adds triggers. Every name they use (zones, timers, state, objectives, other triggers,
    /// registered actions) must exist, among what is already there or in the same call;
    /// otherwise nothing is added and an <see cref="ArgumentException"/> lists what is wrong.
    /// </summary>
    public void Add(params Trigger[] triggers)
    {
        var scope = new NameScope(_s);
        var problems = new List<string>();
        foreach (var t in triggers)
            if (!string.IsNullOrEmpty(t.Name) && (_byName.ContainsKey(t.Name) || !scope.Add(NameKind.Trigger, t.Name)))
                problems.Add($"trigger '{t.Name}': there is already a trigger of that name");
        foreach (var t in triggers) t.Problems(scope, problems, $"trigger '{t.Name}'");
        if (problems.Count > 0) throw new ArgumentException(string.Join("; ", problems));
        foreach (var t in triggers) AddChecked(t);
    }

    internal void AddChecked(Trigger t)
    {
        t.Sequence = _all.Count;
        t.Enabled = t.StartEnabled;
        t.Fired = 0;
        t.ReadyAt = 0;
        _all.Add(t);
        _byName[t.Name] = t;
        _indexStale = true;
        _perKind[(int)t.On.Kind]++;
        _s.ClaimPending(t);
    }

    /// <summary>Lets a trigger that has used up its fires or is cooling down fire again.</summary>
    public void Rearm(string name)
    {
        var t = this[name];
        t.Fired = 0;
        t.ReadyAt = 0;
    }

    private void Reindex()
    {
        // New lists every time: a dispatch that is under way keeps walking the old ones.
        _indexStale = false;
        _named = new Dictionary<(ScenarioEventKind, string), List<Trigger>>();
        _any = new List<Trigger>?[_any.Length];
        foreach (var t in _all.OrderByDescending(t => t.Priority).ThenBy(t => t.Sequence))
        {
            if (t.On.Name == null) (_any[(int)t.On.Kind] ??= new List<Trigger>()).Add(t);
            else
            {
                if (!_named.TryGetValue((t.On.Kind, t.On.Name), out var list)) _named[(t.On.Kind, t.On.Name)] = list = new List<Trigger>();
                list.Add(t);
            }
        }
    }

    /// <summary>Every trigger as it was defined: enabled or not, never fired.</summary>
    internal void Reset()
    {
        foreach (var t in _all) (t.Enabled, t.Fired, t.ReadyAt) = (t.StartEnabled, 0, 0);
    }

    internal void Dispatch(in Scenario.Waiting waiting, int epoch)
    {
        var e = waiting.Event;
        if (_indexStale) Reindex();
        var any = _any[(int)e.Kind];
        List<Trigger>? named = null;
        if (e.Name != null) _named.TryGetValue((e.Kind, e.Name), out named);
        // From a save made while this event's triggers were under way: go on where that was.
        bool resuming = waiting.Resume == 3 && waiting.ResumeTrigger != null;
        int i = 0, j = 0, anyCount = any?.Count ?? 0, namedCount = named?.Count ?? 0;
        while (i < anyCount || j < namedCount)
        {
            Trigger t;
            if (j >= namedCount) t = any![i++];
            else if (i >= anyCount) t = named![j++];
            else
            {
                Trigger a = any![i], b = named![j];
                if (a.Priority > b.Priority || (a.Priority == b.Priority && a.Sequence < b.Sequence)) { t = a; i++; }
                else { t = b; j++; }
            }
            if (resuming)
            {
                if (t.Name == waiting.ResumeTrigger)
                {
                    resuming = false;
                    if (waiting.ResumeAction == Scenario.ActionEvaluate) Try(t, e, epoch);
                    else if (waiting.ResumeAction != Scenario.ActionAfter)
                    {
                        _s.ResumeWith(waiting.ResumeIds);
                        Run(t, waiting.ResumeAction, e, epoch);
                        _s.ResumeWith(null);
                    }
                }
                else if (t.Priority > waiting.ResumePriority || (t.Priority == waiting.ResumePriority && t.Sequence < waiting.ResumeSequence)) continue; // had its turn
                else
                {
                    resuming = false; // the one it stopped at is not defined any more
                    Try(t, e, epoch);
                }
            }
            else Try(t, e, epoch);
            if (epoch != _s.Epoch) return; // a save was loaded: this event belongs to what was replaced
        }
        _s.Cursor(null, 0);
    }

    private void Try(Trigger t, in ScenarioEvent e, int epoch)
    {
        if (!t.Enabled || (t.MaxFires > 0 && t.Fired >= t.MaxFires)) return;
        long now = _s.Clock.Ticks;
        if (now < t.ReadyAt || !t.On.Passes(e)) return;
        _s.Cursor(t, Scenario.ActionEvaluate);
        if (t.If != null)
        {
            bool holds = _s.Holds(t.If);
            if (epoch != _s.Epoch || !holds) return;
        }
        t.Fired++;
        t.ReadyAt = now + t.Cooldown;
        Run(t, 0, e, epoch);
    }

    /// <summary>The actions of a trigger that has fired, from one of them on. One that throws does not cost the others their turn.</summary>
    private void Run(Trigger t, int from, in ScenarioEvent e, int epoch)
    {
        var actions = t.Do;
        for (int a = from; a < actions.Count; a++)
        {
            _s.Cursor(t, a);
            try { actions[a].Run(_s); }
            catch (Exception x) { _s.Caught(x); }
            if (epoch != _s.Epoch) return;
        }
        _s.Cursor(t, Scenario.ActionAfter);
        foreach (var hear in Delegate.EnumerateInvocationList(Fired))
        {
            try { hear(t, e); }
            catch (Exception x) { _s.Caught(x); }
            if (epoch != _s.Epoch) return;
        }
    }
}
