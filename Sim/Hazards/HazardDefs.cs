namespace Sim;

/// <summary>What somebody can be exposed to. The strength is counted differently for each.</summary>
public enum HazardKind : byte
{
    /// <summary>In or beside a flame, or in burning gas. Strength: how many things burn there.</summary>
    Fire,
    /// <summary>Hot air. Strength: its temperature in °C.</summary>
    Heat,
    /// <summary>Cold air. Strength: its temperature in °C; the lower, the worse.</summary>
    Cold,
    /// <summary>A gas. Strength: its concentration, 0–255.</summary>
    Gas,
    /// <summary>An explosion. Strength: what <see cref="StructureSim.Explode"/> gives for the place, weakened by distance and stopped by walls.</summary>
    Blast,
    /// <summary>Something of the building came down from above. Strength: its size, 255 for a full block, 128 for a half one, 63 for a thin wall or floor; what falls together is added up.</summary>
    Debris,
    /// <summary>
    /// Hit by a thing that flew or rolled. Strength: ten times its weight in kg times its speed in m/s
    /// (<see cref="FlightSim.StrengthOf"/>). What it was and who threw it is said by <see cref="HazardEvent.Thing"/> and those after it.
    /// </summary>
    Impact,
}

public enum HazardPhase : byte
{
    /// <summary>It has reached the limit.</summary>
    Began,
    /// <summary>It still holds; told every <see cref="HazardLimits.Every"/> steps.</summary>
    GoesOn,
    /// <summary>It is over: below the limit for <see cref="HazardLimits.Linger"/> steps, or the agent was taken out.</summary>
    Ended,
    /// <summary>It happened once: a blast, debris, being hit by something.</summary>
    Struck,
}

/// <summary>From which concentration (1–255) a gas is noticed.</summary>
/// <param name="Breathed">Only what is at the head counts, not what lies on the ground.</param>
public sealed record GasLimit(string Gas, int From, bool Breathed = false);

/// <summary>
/// From when on a kind of agent is told of what it is exposed to: data, given a name with
/// <see cref="HazardSim.Define"/>. Null for any of them means that it is not noticed.
/// A step is a step of the world, ten a second.
/// </summary>
public sealed record HazardLimits
{
    private readonly int _every = 10, _linger = 5;

    /// <summary>So many flames in the cells of the body or bordering on them.</summary>
    public int? Flames { get; init; } = 1;
    /// <summary>Air at least this hot, in °C.</summary>
    public int? HotC { get; init; } = 60;
    /// <summary>Air at most this warm, in °C. Not noticed by default.</summary>
    public int? ColdC { get; init; }
    public IReadOnlyList<GasLimit> Gases { get; init; } = new[] { new GasLimit("smoke", 100) };
    public int? Blast { get; init; } = 1;
    public int? Debris { get; init; } = 1;
    public int? Impact { get; init; } = 1;

    /// <summary>What lasts is told again every so many steps: once a second by default. 0 tells only of its beginning and end.</summary>
    public int Every { get => _every; init => _every = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value)); }
    /// <summary>Steps it has to stay below the limit before it is over, so that air about as hot as the limit does not begin and end all the time.</summary>
    public int Linger { get => _linger; init => _linger = value >= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value)); }

    /// <summary>Notices nothing.</summary>
    public static readonly HazardLimits None = new() { Flames = null, HotC = null, Gases = Array.Empty<GasLimit>(), Blast = null, Debris = null, Impact = null };
}

/// <summary>Something an agent is exposed to at the moment.</summary>
/// <param name="Source">Where it comes from: the thing that burns, the cell of the body with the hot air or the gas.</param>
/// <param name="Gas">For <see cref="HazardKind.Gas"/> the gas, otherwise 0.</param>
/// <param name="Steps">For how many steps it has lasted.</param>
public readonly record struct Exposure(HazardKind Kind, int Strength, Int3 Source, ushort Gas, int Steps);

/// <summary>One thing that happens to an agent. What it does to it is the game's rule.</summary>
/// <param name="Strength">See <see cref="HazardKind"/>. When it has ended, the last before that.</param>
/// <param name="Source">As in <see cref="Exposure"/>; for a blast its centre, for debris the cell it came from, for something that hit the agent the cell it was in.</param>
public readonly record struct HazardEvent(Agent Agent, HazardKind Kind, HazardPhase Phase, int Strength, Int3 Source, ushort Gas, int Steps)
{
    /// <summary>It acts on the agent now: anything but the news that it is over.</summary>
    public bool Acts => Phase != HazardPhase.Ended;

    /// <summary>For <see cref="HazardKind.Impact"/>: what hit the agent; null if it broke or is gone since.</summary>
    public Entity? Thing { get; init; }
    /// <summary>For <see cref="HazardKind.Impact"/>: the type of what hit the agent; null for blades and spikes, which are no thing (<see cref="Cause"/> then names the trap).</summary>
    public string? ThingType { get; init; }
    /// <summary>For <see cref="HazardKind.Impact"/>: who threw it or set it going, or null.</summary>
    public Agent? By { get; init; }
    /// <summary>For <see cref="HazardKind.Impact"/>: what else set it off, such as the name of a trap.</summary>
    public string? Cause { get; init; }
}

/// <summary>An explosion reached an entity whose type has <see cref="EntityDef.FeelsBlast"/>.</summary>
/// <param name="Strength">The greatest at any of its cells.</param>
public readonly record struct EntityBlast(Entity Entity, int Strength, Int3 Centre);
