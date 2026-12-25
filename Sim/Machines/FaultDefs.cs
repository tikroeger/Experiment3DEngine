namespace Sim;

/// <summary>How far a fault has come: what a player can notice of it.</summary>
public enum FaultStage : byte
{
    None,
    /// <summary>One can hear it, if one listens.</summary>
    Heard,
    /// <summary>One can see it: smoke, a plume, a shaking pipe.</summary>
    Seen,
    /// <summary>It has gone as far as it can.</summary>
    Broken,
}

public enum FaultCauseKind : byte
{
    /// <summary>The machine runs; in proportion to how fast (<see cref="MachineFaults.Pace"/>).</summary>
    Running,
    /// <summary>It stands still.</summary>
    Standing,
    /// <summary>All the time.</summary>
    Always,
    /// <summary>A steam pump runs with nothing to pump (<see cref="NetworkNode.RunsEmpty"/>).</summary>
    RunningEmpty,
    /// <summary>What a port of it is on has a reading beyond <see cref="FaultCause.At"/>.</summary>
    Reading,
    /// <summary>
    /// It is driven hard before it is warm. The steam at a port is hot at once, the iron around it takes <see cref="FaultCause.Warms"/> seconds, and as long as that
    /// lasts a valve should be open no more than <see cref="FaultCause.At"/>, and an engine run no faster. The colder it is, the more harm. See <see cref="MachineFaults.Warmth"/>.
    /// </summary>
    ColdStart,
    /// <summary>A belt slips; in proportion to how much (<see cref="NetworkNode.Slips"/>).</summary>
    Slipping,
    /// <summary>More is asked of the machine than <see cref="FaultCause.At"/> of the most it can do (<see cref="NetworkNode.Satisfied"/>).</summary>
    Loaded,
}

/// <summary>
/// One thing that brings a fault on, and how fast. Where several act at once they add up. There is no chance in any of them: a player who knows them can prevent all.
/// </summary>
/// <param name="Minutes">Minutes of the world's time from nothing to broken if it acts in full, alone.</param>
public sealed record FaultCause(FaultCauseKind Kind, double Minutes)
{
    /// <summary>Which port of the machine's node.</summary>
    public int Port { get; init; }
    public NetworkQuantity Quantity { get; init; }
    /// <summary>The reading (or opening or speed, 0–1000) at which it begins to act, and <see cref="Full"/> that at which it acts in full. With Full below At it acts when there is too little.</summary>
    public int At { get; init; }
    public int Full { get; init; }
    /// <summary>For <see cref="FaultCauseKind.ColdStart"/>: seconds until it is warm. It cools down again four times as slowly.</summary>
    public int Warms { get; init; } = 20;
    /// <summary>It acts only on a fault that has come this far, 0–1000: a leak that has begun grows. 0: also begins one.</summary>
    public int From { get; init; }
    /// <summary>It takes a fault no further than this. A shock starts a leak and does not tear the pipe off.</summary>
    public int UpTo { get; init; } = 1000;

    public static FaultCause Running(double minutes) => new(FaultCauseKind.Running, minutes);
    public static FaultCause Standing(double minutes) => new(FaultCauseKind.Standing, minutes);
    public static FaultCause Always(double minutes) => new(FaultCauseKind.Always, minutes);
    public static FaultCause RunningEmpty(double minutes) => new(FaultCauseKind.RunningEmpty, minutes);
    public static FaultCause Loaded(int at, double minutes) => new(FaultCauseKind.Loaded, minutes) { At = at, Full = 1000 };
    public static FaultCause Slipping(double minutes) => new(FaultCauseKind.Slipping, minutes);
    public static FaultCause Reading(NetworkQuantity quantity, int port, int at, int full, double minutes) => new(FaultCauseKind.Reading, minutes) { Quantity = quantity, Port = port, At = at, Full = full };
    public static FaultCause ColdStart(int port, int at, double minutes, int warms = 20) => new(FaultCauseKind.ColdStart, minutes) { Port = port, At = at, Full = 1000, Warms = warms };
}

/// <summary>
/// Something that can go wrong with machines, as data: a dry bearing, a leaking joint, scale. It grows from 0 to 1000 by its <see cref="Causes"/>, is
/// heard, then seen, and at last the machine is broken; <see cref="JobNames.Mend"/> takes it off again. What it does grows with it. Whoever draws, sounds or
/// explains a machine goes by the same name and number (<see cref="MachineFaults.Of"/>). DESIGN.md, section 29.
/// </summary>
public sealed record FaultDef(string Name)
{
    /// <summary>The machines it befalls, by entity type.</summary>
    public IReadOnlyList<string> On { get; init; } = Array.Empty<string>();
    /// <summary>What brings it on. None: only rules and scripts do (<see cref="MachineFaults.Set"/>).</summary>
    public IReadOnlyList<FaultCause> Causes { get; init; } = Array.Empty<FaultCause>();
    /// <summary>From where on it is <see cref="FaultStage.Heard"/> and <see cref="FaultStage.Seen"/>; at 1000 it is broken.</summary>
    public int HeardAt { get; init; } = 200;
    public int SeenAt { get; init; } = 500;

    // ---- what it does, at 1000; before that in proportion ----

    /// <summary>By how much the machine is slower, 0–1000.</summary>
    public int Slows { get; init; }
    /// <summary>Energy a step that it takes out of the machine's shaft at its rated speed: the engine has to work for it.</summary>
    public int Drags { get; init; }
    /// <summary>What share is lost of what the machine makes of its steam, of the heat of its fire or of the smoke, 0–1000. For engines with an expansion, fires on a flue, and what passes heat on; no other knows what that is.</summary>
    public int Wastes { get; init; }
    /// <summary>What share of the air a fire's grate holds back, 0–1000. Only for fires on a flue: another is <see cref="Slows"/>.</summary>
    public int Chokes { get; init; }
    /// <summary>Units a step that escape at a pressure of 1 bar from the pipe at <see cref="LeakPort"/>.</summary>
    public int Leaks { get; init; }
    public int LeakPort { get; init; }
    /// <summary>At 1000 the machine is broken and stands still until it is repaired (<see cref="JobNames.Repair"/>), which does away with the fault too. Otherwise it goes on as badly as that.</summary>
    public bool Breaks { get; init; }

    /// <summary>Minutes in which it goes away by itself from the worst to nothing, while no cause acts: what is hot cools down. 0: it stays until somebody mends it. What is broken stays broken.</summary>
    public double Heals { get; init; }

    // ---- mending ----

    /// <summary>The <see cref="WorkPlace"/> of the machine where it is mended, by name. Machines that have none of that name are mended from anywhere around them. Null, the default: all are, or where they say for <see cref="JobNames.Mend"/>.</summary>
    public string? Place { get; init; }

    /// <summary>What one unit of the job takes off, and how long that takes.</summary>
    public int MendPerUnit { get; init; } = 250;
    public WorkCost MendCost { get; init; } = new(2, 2);
    /// <summary>The machine has to stand still for it.</summary>
    public bool MendStanding { get; init; }
    /// <summary>The pressure where it leaks (<see cref="LeakPort"/>) has to be down to this, or the temperature if that port is one for heat; -1: may be anything. Nobody opens a joint under steam, or climbs into a hot boiler.</summary>
    public int MendBelow { get; init; } = -1;

    /// <summary>
    /// Between being heard and being broken there may be less than <see cref="MachineFaults.LeastWarning"/> seconds. Without this a fault that could be so fast is refused: what a player cannot hear in time is no fault of theirs.
    /// </summary>
    public bool Sudden { get; init; }

    /// <summary>How far a fault of so much has come.</summary>
    public FaultStage StageAt(int value) => value >= MachineFaults.Most ? FaultStage.Broken : value >= SeenAt ? FaultStage.Seen : value >= HeardAt ? FaultStage.Heard : FaultStage.None;
}

/// <summary>A fault of one machine as it is now.</summary>
/// <param name="Value">0–1000.</param>
public readonly record struct MachineFault(FaultDef Def, int Value)
{
    public string Name => Def.Name;
    public FaultStage Stage => Def.StageAt(Value);
}
