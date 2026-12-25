namespace Sim;

/// <summary>
/// How things of a type roll: data on the type (<see cref="EntityDef.Rolls"/>). The size of the type is
/// that of the ball in cells (1×1×1 to 3×3×3), or of a log or barrel lying down (3×1×1).
/// </summary>
public sealed record RollRules
{
    private readonly int _friction = 400, _top = 6000, _bounce = 20, _damage = 100;
    private readonly double _noise = 20;

    /// <summary>Rolls only across its length, which is its X at rotation 0, and never turns a corner. False is a ball, which goes any way.</summary>
    public bool Log { get; init; }
    /// <summary>What it loses on level ground, in mm/s². With 400 a push of 2 m/s takes it five metres.</summary>
    public int Friction { get => _friction; init => _friction = value is >= 10 and <= 100_000 ? value : throw new ArgumentOutOfRangeException(nameof(Friction), "Must be 10 to 100,000 mm/s²"); }
    /// <summary>
    /// It gets no faster than this, in mm/s, which makes a chase something one can design: people walk at 3.2 m/s and
    /// run at 5.1 unless a game says otherwise.
    /// </summary>
    public int TopSpeed { get => _top; init => _top = value is >= 500 and <= 30_000 ? value : throw new ArgumentOutOfRangeException(nameof(TopSpeed), "Must be 500 to 30,000 mm/s"); }
    /// <summary>How much of its speed it has when it comes back off a wall, in percent.</summary>
    public int Bounce { get => _bounce; init => _bounce = value is >= 0 and <= 90 ? value : throw new ArgumentOutOfRangeException(nameof(Bounce), "Must be 0 to 90 percent"); }
    /// <summary>
    /// Blunt damage it does to the building at its top speed (<see cref="StructureSim.Damage"/>), less when it is slower, more when it falls
    /// faster; shared by all the pieces it runs against or falls onto at once. The 100 of the default go through glass and thin brick walls but not through a block of stone.
    /// </summary>
    public int Damage { get => _damage; init => _damage = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(Damage)); }
    /// <summary>Pushes things in its way along if they weigh no more than half of what it does and there is room behind them. Otherwise they stop it, unless they break (<see cref="EntityDef.BreaksFrom"/>).</summary>
    public bool Pushes { get; init; } = true;
    /// <summary>Stays on top of water. False sinks to the ground.</summary>
    public bool Floats { get; init; }
    /// <summary>
    /// The solid material it becomes where it comes to rest in a hole of its own size, so that one can walk over it. Null, the
    /// default: it stays what it is, and lies in the hole.
    /// </summary>
    public string? Fills { get; init; }
    /// <summary>How far one hears it roll at full speed, in metres of reach (see <see cref="Sound"/>), less when it is slower. Twice that when it runs against something. 0 is silent.</summary>
    public double Noise { get => _noise; init => _noise = value >= 0 && double.IsFinite(value) ? value : throw new ArgumentOutOfRangeException(nameof(Noise)); }
}

public enum RollNewsKind : byte
{
    /// <summary>It has begun to roll or to fall.</summary>
    Started,
    /// <summary>It has run somebody over: <see cref="RollNews.Agent"/>. Once each time it passes.</summary>
    HitAgent,
    /// <summary>It has run against a thing, and maybe pushed it on or set it rolling: <see cref="RollNews.Struck"/>.</summary>
    HitThing,
    /// <summary>What it ran against broke and is gone: <see cref="RollNews.StruckType"/>.</summary>
    BrokeThing,
    /// <summary>It has run against the building.</summary>
    HitWall,
    /// <summary>It has come down from a fall.</summary>
    Landed,
    /// <summary>It lies still.</summary>
    Stopped,
    /// <summary>It has filled the hole it fell into and is a part of the ground now (<see cref="RollRules.Fills"/>).</summary>
    Filled,
    /// <summary>It has left the world.</summary>
    Lost,
}

/// <summary>One thing that happened to something that rolls.</summary>
/// <param name="Type">The name of its type, also when it is gone.</param>
/// <param name="Thing">The thing itself; null if it is gone by the time this is told.</param>
/// <param name="By">Who set it going, or null.</param>
/// <param name="Cause">What else did, such as the name of a trap.</param>
/// <param name="Cell">Its cell with the lowest coordinates.</param>
/// <param name="Strength">How hard (<see cref="FlightSim.StrengthOf"/>); 0 for a start and a stop.</param>
public readonly record struct RollNews(RollNewsKind Kind, string Type, Entity? Thing, Agent? By, string? Cause, Int3 Cell, int Strength)
{
    public Agent? Agent { get; init; }
    public Entity? Struck { get; init; }
    public string? StruckType { get; init; }
}
