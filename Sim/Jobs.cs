namespace Sim;

/// <summary>
/// Why an order was refused, a job failed or a verb did nothing. The foundation's own reasons
/// are listed here; a game makes its own with a name of its choosing (<c>new Reason("alarm")</c>).
/// Reasons are equal if their names are, whatever their <see cref="Text"/> and whether they are <see cref="Hidden"/>. The default value is
/// <see cref="None"/>: nothing is wrong.
/// </summary>
public readonly record struct Reason(string? Name)
{
    public static readonly Reason None = default;

    /// <summary>It was refused without saying why.</summary>
    public static readonly Reason Refused = new("refused");
    /// <summary>The agent has left, or is taken out.</summary>
    public static readonly Reason AgentAway = new("agent away");
    /// <summary><see cref="Agent.CanWork"/> is off.</summary>
    public static readonly Reason CannotWork = new("cannot work");
    /// <summary>Turn-based mode, and it is somebody else's turn (or the agent takes none).</summary>
    public static readonly Reason NotYourTurn = new("not your turn");
    /// <summary>It has lost its footing and is on its way down.</summary>
    public static readonly Reason Falling = new("falling");
    /// <summary>What it was waiting for did not come: a lift that is held up.</summary>
    public static readonly Reason WaitedTooLong = new("waited too long");
    /// <summary>What it works does not run: the lift this button calls is stopped, or there is none.</summary>
    public static readonly Reason OutOfService = new("out of service");
    public static readonly Reason NotEnoughPoints = new("not enough points");
    /// <summary>There is no way there.</summary>
    public static readonly Reason Unreachable = new("unreachable");
    /// <summary>Too far away from where the agent stands, or something is in between.</summary>
    public static readonly Reason OutOfReach = new("out of reach");
    /// <summary>The place of the thing where that is done (<see cref="WorkPlace"/>) cannot be got to: it wants a platform, or a ladder to it. <see cref="Simulation.WorkPlacesOf"/> says which.</summary>
    public static readonly Reason WorkPlaceOutOfReach = new("work place out of reach");
    /// <summary>Somebody else holds the cell.</summary>
    public static readonly Reason Occupied = new("occupied");
    /// <summary>Somebody would see it happen who must not.</summary>
    public static readonly Reason InView = new("in view");

    /// <summary>The target has nothing (left) to be worked on: no snow in the cell.</summary>
    public static readonly Reason NothingToDo = new("nothing to do");
    /// <summary>It is that way already: open, shut, locked.</summary>
    public static readonly Reason AlreadyDone = new("already done");
    public static readonly Reason UnknownVerb = new("unknown verb");
    /// <summary>No job of that name is registered in <see cref="Simulation.Jobs"/>.</summary>
    public static readonly Reason UnknownJob = new("unknown job");
    /// <summary>The entity to work on was removed.</summary>
    public static readonly Reason TargetGone = new("target gone");
    /// <summary>The item to use is not there or not carried.</summary>
    public static readonly Reason MissingItem = new("missing item");

    public static readonly Reason Locked = new("locked");
    public static readonly Reason NoKey = new("no key");
    /// <summary>A container around it, or the container itself, is shut.</summary>
    public static readonly Reason Shut = new("shut");
    /// <summary>It stands open, and would have to be shut.</summary>
    public static readonly Reason StandsOpen = new("stands open");
    /// <summary>Every slot of the agent is taken.</summary>
    public static readonly Reason HandsFull = new("hands full");
    public static readonly Reason TooHeavy = new("too heavy");
    /// <summary>It does not climb (<see cref="Agent.CanClimb"/>), and there is no other way.</summary>
    public static readonly Reason CannotClimb = new("cannot climb");
    /// <summary>The place is one cell high, and it does not crawl (<see cref="Agent.Crawl"/>).</summary>
    public static readonly Reason CannotCrawl = new("cannot crawl");
    public static readonly Reason NotCarriable = new("not carriable");
    /// <summary>Somebody has it in hand.</summary>
    public static readonly Reason HeldBySomebody = new("held by somebody");
    /// <summary>The container is full, or nowhere is left to put it.</summary>
    public static readonly Reason NoRoom = new("no room");
    /// <summary>A pipe, shaft or wire runs where something solid is to come, which would tear it.</summary>
    public static readonly Reason PipeInTheWay = new("pipe in the way");
    /// <summary>Something else has a name that is needed.</summary>
    public static readonly Reason NameTaken = new("name taken");

    /// <summary>The machine or box does not take goods of that kind.</summary>
    public static readonly Reason WrongGoods = new("wrong goods");
    /// <summary>The entity is no machine, as far as the game has said.</summary>
    public static readonly Reason NoMachine = new("no machine");

    /// <summary>The agent was told to stop, put somewhere else, or its turn-based round began.</summary>
    public static readonly Reason Cancelled = new("cancelled");
    /// <summary>The agent was given another order.</summary>
    public static readonly Reason Replaced = new("replaced");
    /// <summary>The agent's turn ended before it was done.</summary>
    public static readonly Reason TurnOver = new("turn over");

    public bool IsNone => string.IsNullOrEmpty(Name);

    /// <summary>The game's own words for it, to be shown to the player ("too heavy for her, but he can carry it"); null if nobody has found any. Not saved.</summary>
    public string? Text { get; private init; }
    /// <summary>The same reason in the game's own words: <c>Reason.TooHeavy.Saying("too heavy for her")</c>. Saying something about nothing makes it a refusal.</summary>
    public Reason Saying(string text) => (IsNone ? Refused : this) with { Text = text };

    /// <summary>Not to be shown to the player either: <see cref="Simulation.ActionsOn"/> leaves out what is refused for it. Not saved.</summary>
    public bool Hidden { get; private init; }
    /// <summary>The same reason, for something this agent is not even to be offered: <c>new Reason("no medic").Hiding()</c>. Like <see cref="Saying"/> it makes a refusal of <see cref="None"/>.</summary>
    public Reason Hiding() => (IsNone ? Refused : this) with { Hidden = true };

    public bool Equals(Reason other) => IsNone ? other.IsNone : Name == other.Name;
    public override int GetHashCode() => IsNone ? 0 : Name!.GetHashCode();
    public override string ToString() => IsNone ? "none" : Name!;
}

/// <summary>
/// The answer to an order: accepted, or refused with a reason. Reads as a bool wherever one is wanted.
/// </summary>
public readonly record struct OrderResult(Reason Why)
{
    public static readonly OrderResult Ok = default;
    public bool Accepted => Why.IsNone;

    public static implicit operator bool(OrderResult result) => result.Accepted;
    public static implicit operator OrderResult(Reason why) => new(why);
    public override string ToString() => Accepted ? "accepted" : $"refused: {Why}";
}

public enum JobTargetKind : byte { Cell, Face, Entity }

/// <summary>What a job is done to: a cell, a face between cells, or an entity. Converts from each of them.</summary>
public readonly record struct JobTarget
{
    private JobTarget(JobTargetKind kind, Int3 cell, Axis axis, Entity? entity) => (Kind, Cell, Axis, Entity) = (kind, cell, axis, entity);

    public JobTargetKind Kind { get; }
    /// <summary>The cell, or the cell that owns the face. Not used for an entity, which may move.</summary>
    public Int3 Cell { get; }
    public Axis Axis { get; }
    public Entity? Entity { get; }
    public FaceRef Face => new(Cell, Axis);

    public static implicit operator JobTarget(Int3 cell) => new(JobTargetKind.Cell, cell, default, null);
    public static implicit operator JobTarget(FaceRef face) => new(JobTargetKind.Face, face.Cell, face.Axis, null);
    public static implicit operator JobTarget(Entity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return new(JobTargetKind.Entity, default, default, entity);
    }

    public override string ToString() => Kind switch { JobTargetKind.Cell => $"{Cell}", JobTargetKind.Face => $"{Face}", _ => $"{Entity}" };
}

/// <summary>Where one has to stand to do a job, unless its definition lists the spots itself.</summary>
public enum JobStance : byte
{
    /// <summary>
    /// Within reach: beside a cell with nothing solid between, up to one level higher or lower;
    /// on either side of a face; where an entity can be interacted with (<see cref="Simulation.InteractionSpots"/>).
    /// </summary>
    Beside,
    /// <summary>In the cell itself; on either side of the face, level with it; in a cell the entity occupies.</summary>
    On,
    /// <summary>Wherever the agent is: it stops and does it there. <see cref="JobDef.Check"/> can ask for a clear view and the like.</summary>
    Anywhere,
}

/// <summary>The moments at which a job's conditions are looked at.</summary>
public enum JobPhase : byte
{
    /// <summary>The order is being given; the agent may still be far away. A reason refuses the order.</summary>
    Order,
    /// <summary>In place and about to start a unit of the work. From here on a reason fails the job.</summary>
    Start,
    /// <summary>The time of the unit is over and the effect is about to happen. Nothing is paid if it does not.</summary>
    Finish,
}

/// <summary>What one unit of a job came to.</summary>
public readonly record struct JobResult
{
    /// <summary>Done, and there is more of the same to do: another unit starts.</summary>
    public bool More { get; private init; }
    /// <summary>Set if it could not be done; nothing may have changed then, and nothing is paid.</summary>
    public Reason Failure { get; private init; }

    /// <summary>Done, and that was the last of it.</summary>
    public static readonly JobResult Finished = default;
    public static readonly JobResult Continue = new() { More = true };
    public static JobResult Failed(Reason why) => new() { Failure = why.IsNone ? Reason.Refused : why };
}

/// <summary>
/// What something costs the one doing it: seconds, and action points in turn-based mode. Less
/// than 0, or not a number, counts as 0; more than <see cref="MostPoints"/> as that many.
/// </summary>
public readonly record struct WorkCost(double Seconds, int ActionPoints)
{
    /// <summary>More action points than anybody has.</summary>
    public const int MostPoints = 1_000_000;

    /// <summary>Within these limits, so that it can be reckoned with and saved.</summary>
    internal WorkCost Bounded => new(Seconds > 0 ? Seconds : 0, Math.Clamp(ActionPoints, 0, MostPoints));
}

/// <summary>
/// A kind of timed work, as data and functions: go to where it can be done, spend the time,
/// pay the action points, and then something happens. Registered by name in
/// <see cref="Simulation.Jobs"/> and ordered with <see cref="Simulation.OrderWork"/>; a save
/// names the job, so a game registers the same ones when it is started again, before the first step.
///
/// Every function is given the simulation, the agent and the job at hand, so that time and
/// price can depend on who does it. They are asked at every tick of the work (except
/// <see cref="Cost"/>, once) and must depend on the state of the game only. All but
/// <see cref="Complete"/> and <see cref="Done"/> should change nothing. If one of them throws while
/// the agent is at work, the job is dropped and whoever called <see cref="Simulation.Step"/> gets the exception.
/// </summary>
public sealed class JobDef(string name)
{
    public string Name { get; } = name;

    /// <summary>Seconds one unit takes this agent.</summary>
    public Func<Simulation, Agent, WorkOrder, double> Seconds { get; init; } = (_, _, _) => 1;
    /// <summary>Action points one unit costs this agent in turn-based mode. Less than 0 counts as 0.</summary>
    public Func<Simulation, Agent, WorkOrder, int> ActionPoints { get; init; } = (_, _, _) => 1;

    /// <summary>
    /// Seconds and action points of one unit in one, in place of <see cref="Seconds"/> and
    /// <see cref="ActionPoints"/>, and settled in advance: asked once, when the order is accepted, and
    /// kept with it (<see cref="WorkOrder.Cost"/>) and in the save, whatever changes before it is done.
    /// </summary>
    public Func<Simulation, Agent, WorkOrder, WorkCost>? Cost { get; init; }

    public JobStance Stance { get; init; } = JobStance.Beside;
    /// <summary>Lists the cells it can be done from in place of <see cref="Stance"/>. They need not be walkable; the nearest that is gets chosen, the first listed of equally near ones.</summary>
    public Action<Simulation, Agent, WorkOrder, List<Int3>>? Spots { get; init; }

    /// <summary>
    /// What stands in the way of the job at a given moment; <see cref="Reason.None"/> if
    /// nothing. That the target and the item to use are still there (and the item carried) is seen to already.
    /// </summary>
    public Func<Simulation, Agent, WorkOrder, JobPhase, Reason>? Check { get; init; }

    /// <summary>
    /// Does one unit: the effect. What it changes is told as the agent's doing (<see cref="EntityChange.By"/>). A save made while this runs (by a handler of something it
    /// changes) takes the unit for done and the job for finished; events of one's own that
    /// somebody might save in belong into <see cref="Done"/>.
    /// </summary>
    public required Func<Simulation, Agent, WorkOrder, JobResult> Complete { get; init; }
    /// <summary>
    /// Called when a unit was done and paid for, and after the last one when the agent is free
    /// again: the place to raise events of one's own. <see cref="Simulation.WorkCompleted"/> follows.
    /// </summary>
    public Action<Simulation, Agent, WorkOrder>? Done { get; init; }

    /// <summary>
    /// Where the effect of the unit at work will land, for a view to aim at: asked at every tick
    /// from the start of a unit on and kept in <see cref="WorkOrder.EffectCell"/>, which holds the
    /// earlier answer when this is called (null at the start of a unit). Give that one again
    /// for as long as it is still possible. <see cref="Complete"/> should then use it.
    /// </summary>
    public Func<Simulation, Agent, WorkOrder, Int3?>? Effect { get; init; }

    /// <summary>For interactions, where the verb looks after its item itself.</summary>
    internal bool OwnItemRules { get; init; }
}

/// <summary>One piece of work an agent has been given: which job, on what, with what, and how far it is.</summary>
public sealed class WorkOrder
{
    internal WorkOrder(string name, JobTarget target, Entity? with = null, EntityValue data = default) =>
        (Name, Target, With, Data) = (name, target, with, data);

    /// <summary>The name of its <see cref="JobDef"/>.</summary>
    public string Name { get; }
    public JobTarget Target { get; }
    /// <summary>A second entity, carried by the agent and used for the job: a tool, a key, what is to be thrown.</summary>
    public Entity? With { get; }
    /// <summary>Anything else the job needs to know, as given with the order.</summary>
    public EntityValue Data { get; }

    /// <summary>What one unit of it costs, settled when the order was accepted. Null if its <see cref="JobDef"/> has no <see cref="JobDef.Cost"/>, and until the first step of a job from an old save.</summary>
    public WorkCost? Cost { get; internal set; }

    /// <summary>The agent has got there and begun.</summary>
    public bool Started { get; internal set; }
    /// <summary>Where the unit at work will take effect; see <see cref="JobDef.Effect"/>. Null between units and on the way.</summary>
    public Int3? EffectCell { get; internal set; }
    /// <summary>Units done so far.</summary>
    public int UnitsDone { get; internal set; }

    /// <summary>The way ends before the place of work, because the action points do.</summary>
    internal bool Short;
    /// <summary>On its way there with a lift or another mover, also while it stands waiting for it or rides: see <see cref="Simulation.Movers"/> and <see cref="MoverSim.TripOf"/>.</summary>
    public bool Away { get; internal set; }
    /// <summary>Its effect is happening right now: whatever ends the job meanwhile is not a failure of it.</summary>
    internal bool Completing;
    /// <summary>Why it was ended while <see cref="Completing"/>.</summary>
    internal Reason EndedBy;
    /// <summary>Shovelling: the last scoop.</summary>
    internal Scoop Scoop;

    internal bool Concerns(Entity entity) => Target.Entity == entity || With == entity;

    public override string ToString() => $"{Name} {Target}";
}

/// <summary>One scoop of a shovel.</summary>
/// <param name="From">The cell it was dug out of.</param>
/// <param name="Landing">The cell it came to lie in; what did not fit there is in the cells above.</param>
public readonly record struct Scoop(Agent Agent, Int3 From, Int3 Landing, ushort Material, int Amount);

/// <summary>Names of the jobs the foundation brings along.</summary>
public static class JobNames
{
    /// <summary>Clearing snow or sand out of a cell; see <see cref="Simulation.OrderShovel"/>.</summary>
    public const string Shovel = "shovel";
    /// <summary>Doing a verb to an entity; the job's data is the verb. See <see cref="Simulation.OrderInteract"/>.</summary>
    public const string Interact = "interact";
    /// <summary>Putting a stack one carries (the order's "with") into a machine or box of counted goods, as much as there is room for.</summary>
    public const string Load = "load";
    /// <summary>Taking goods out of a machine or box into one's hands. The order's data is what, as "plate:5", "plate" for as many as one can carry, or nothing for the first there is.</summary>
    public const string Unload = "unload";
    /// <summary>Mending a damaged machine until it is whole.</summary>
    public const string Repair = "repair";
    /// <summary>Taking a fault (<see cref="FaultDef"/>) off a machine: oiling a bearing, tightening a joint. The order's data is its name.</summary>
    public const string Mend = "mend";
    /// <summary>Taking one item off a piece of belt, the order's target cell. The data is the kind, or nothing for any; with a number (<c>"plate:5"</c>) as many as pass by.</summary>
    public const string TakeOff = "take off";
    /// <summary>Putting a stack one carries (the order's "with") on a piece of belt, one after the other.</summary>
    public const string PutOn = "put on";
    /// <summary>Taking plain goods up from the order's target cell, as many as one can carry or the data says (<c>"plate:5"</c>), also off a larger stack.</summary>
    public const string PickUp = "pick up";
    /// <summary>Putting a stack one carries (the order's "with") down in the target cell, on top of what lies there.</summary>
    public const string PutDown = "put down";
    /// <summary>Bringing a stack one carries (the order's "with") to a planned building, whose number is the order's data. See <see cref="Simulation.OrderSupply"/>.</summary>
    public const string Supply = "supply";
    /// <summary>Working at a planned building until it stands, or at one that is to be taken down until it is gone. See <see cref="Simulation.OrderBuild"/>.</summary>
    public const string Build = "build";
    /// <summary>Throwing something one carries at a cell, a thing or somebody (whose id is the job's data); see <see cref="Simulation.OrderThrow(Agent, Entity, Int3)"/>.</summary>
    public const string ThrowAt = "throw at";
}

/// <summary>The kinds of work a simulation knows, by name.</summary>
public sealed class JobRegistry
{
    private readonly Dictionary<string, JobDef> _byName = new(StringComparer.Ordinal);

    /// <summary>Makes a job known, in place of one with the same name.</summary>
    public JobDef Register(JobDef def)
    {
        ArgumentException.ThrowIfNullOrEmpty(def.Name);
        return _byName[def.Name] = def;
    }

    public JobDef? Find(string name) => _byName.GetValueOrDefault(name);
}
