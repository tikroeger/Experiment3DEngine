namespace Sim;

/// <summary>
/// How things of a type fly and what becomes of them when they meet something: data on the type
/// (<see cref="EntityDef.Flies"/>). A type without it flies like a stone: it falls in an arc, drops
/// off what it hits and stays lying where it comes down.
/// </summary>
public sealed record FlightRules
{
    private readonly int _gravity = FlightSim.StandardGravity, _bounce = 15, _damage;
    private readonly double _noise = 8;

    /// <summary>A thing without rules of its own.</summary>
    public static readonly FlightRules Default = new();

    /// <summary>What pulls it down, in mm/s². 0 flies straight on: a dart out of a wall, a thing that a ghost carries.</summary>
    public int Gravity { get => _gravity; init => _gravity = value is >= 0 and <= 100_000 ? value : throw new ArgumentOutOfRangeException(nameof(Gravity), "Must be 0 to 100,000 mm/s²"); }
    /// <summary>How much of its speed it keeps where it bounces off something, in percent. It comes to rest where it would go up again with less than 1 m/s.</summary>
    public int Bounce { get => _bounce; init => _bounce = value is >= 0 and <= 95 ? value : throw new ArgumentOutOfRangeException(nameof(Bounce), "Must be 0 to 95 percent"); }
    /// <summary>Goes on through whoever it hits, and may hit the next one too.</summary>
    public bool Pierces { get; init; }
    /// <summary>
    /// From which strength on it stays in the wall or ceiling it hits, on that side of it; null, the default, never.
    /// Only for types that are mounted on faces and can be carried, which lie about as items otherwise. Where
    /// something is on that side of the wall already it drops.
    /// </summary>
    public int? SticksFrom { get; init; }
    /// <summary>
    /// Blunt damage it does to the block, thin wall or floor it hits (<see cref="StructureSim.Damage"/>), in
    /// percent of its strength. What breaks lets it through, at half its speed. 0, the default, harms no wall.
    /// </summary>
    public int Damage { get => _damage; init => _damage = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(Damage)); }
    /// <summary>How far one hears it hit something hard, in metres of reach (see <see cref="Sound"/>); a quarter of that where it falls into snow, sand or water. 0 is silent.</summary>
    public double Noise { get => _noise; init => _noise = value >= 0 && double.IsFinite(value) ? value : throw new ArgumentOutOfRangeException(nameof(Noise)); }
}

public enum FlightNewsKind : byte
{
    /// <summary>It has been thrown or shot.</summary>
    Launched,
    /// <summary>It has hit somebody: <see cref="FlightNews.Agent"/>.</summary>
    HitAgent,
    /// <summary>It has hit another thing: <see cref="FlightNews.Struck"/>.</summary>
    HitThing,
    /// <summary>It has hit a block, wall, floor or ceiling, and bounces off or goes through.</summary>
    HitWall,
    /// <summary>It has come to rest: lying in <see cref="FlightNews.Cell"/>.</summary>
    Landed,
    /// <summary>It has come to rest in a wall or ceiling.</summary>
    Stuck,
    /// <summary>It broke when it hit something, and is gone. What was in it lies in <see cref="FlightNews.Cell"/>.</summary>
    Broke,
    /// <summary>What it hit broke (<see cref="EntityDef.BreaksFrom"/>) and is gone: <see cref="FlightNews.StruckType"/>.</summary>
    BrokeThing,
    /// <summary>It has left the world, or there was no room for it where it came down, and is gone.</summary>
    Lost,
}

/// <summary>One thing that happened to something that flies.</summary>
/// <param name="Type">The name of its type, also when it is gone.</param>
/// <param name="Thing">The thing itself; null if it is gone by the time this is told.</param>
/// <param name="By">Who threw it, or null; also null if they have left since.</param>
/// <param name="Cause">What else set it off, as given at the launch: the name of a trap. Null for nothing.</param>
/// <param name="Point">Where exactly it happened.</param>
/// <param name="Cell">The cell it was in or came to lie in.</param>
/// <param name="Strength">How hard: ten times its weight in kg times its speed in m/s, at least 1 (see <see cref="FlightSim.StrengthOf"/>). 0 for a launch.</param>
public readonly record struct FlightNews(FlightNewsKind Kind, string Type, Entity? Thing, Agent? By, string? Cause, Vec3d Point, Int3 Cell, int Strength)
{
    /// <summary>Who was hit.</summary>
    public Agent? Agent { get; init; }
    /// <summary>What was hit; null if it is gone.</summary>
    public Entity? Struck { get; init; }
    /// <summary>The type of what was hit, also when it is gone.</summary>
    public string? StruckType { get; init; }
    /// <summary>For something that landed: the fill (snow, sand, water) it fell into, or null for hard ground.</summary>
    public string? Into { get; init; }
}

/// <summary>
/// Where something would fly, as <see cref="FlightSim.Preview"/> tells it. It is reckoned by the very
/// steps of the real flight, with everybody standing where they stand now.
/// </summary>
/// <param name="Points">Where it is at each tick, first the start, last where it comes to rest.</param>
/// <param name="End">How it ends: <see cref="FlightNewsKind.Landed"/>, <see cref="FlightNewsKind.Stuck"/>, <see cref="FlightNewsKind.Broke"/> or <see cref="FlightNewsKind.Lost"/>.</param>
/// <param name="Cell">Where it comes to lie, or the cell in which it breaks or sticks.</param>
/// <param name="FirstHit">Where in <paramref name="Points"/> it first meets something; the last if it meets nothing before.</param>
public sealed record FlightPath(IReadOnlyList<Vec3d> Points, FlightNewsKind End, Int3 Cell, int FirstHit)
{
    /// <summary>Whom it would hit, in that order.</summary>
    public IReadOnlyList<Agent> Agents { get; init; } = Array.Empty<Agent>();
    /// <summary>The first thing (a vase, a shut door) it would hit; null for none.</summary>
    public Entity? Struck { get; init; }
    /// <summary>How hard the first hit is.</summary>
    public int Strength { get; init; }
    /// <summary>For a throw at something: does it get there without hitting anything else before?</summary>
    public bool Reaches { get; init; }
    public double Seconds => (Points.Count - 1) * Simulation.TickSeconds;
}
