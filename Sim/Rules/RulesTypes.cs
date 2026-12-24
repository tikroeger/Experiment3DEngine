namespace Sim.Rules;

/// <summary>What kind of thing a stat, an effect or a modifier belongs to.</summary>
public enum OwnerKind : byte
{
    /// <summary>The game as a whole: money, an alarm level, a countdown.</summary>
    Game,
    /// <summary>An <see cref="Sim.Agent"/>, by its id.</summary>
    Agent,
    /// <summary>An entity (machine, door, item), by its id.</summary>
    Entity,
    /// <summary>Anything else a game numbers itself: a room, a faction, a card.</summary>
    Custom,
}

/// <summary>Who a stat or an effect belongs to: a kind and an id. A plain value, saved as such.</summary>
public readonly record struct RuleOwner(OwnerKind Kind, int Id)
{
    /// <summary>The game itself.</summary>
    public static readonly RuleOwner Game = new(OwnerKind.Game, 0);
    public static RuleOwner Of(Sim.Agent agent) => new(OwnerKind.Agent, agent.Id);
    public static RuleOwner Of(Sim.Entity entity) => new(OwnerKind.Entity, entity.Id);
    public static RuleOwner Agent(int id) => new(OwnerKind.Agent, id);
    public static RuleOwner Entity(int id) => new(OwnerKind.Entity, id);
    public static RuleOwner Custom(int id) => new(OwnerKind.Custom, id);
    public override string ToString() => Kind == OwnerKind.Game ? "game" : $"{Kind.ToString().ToLowerInvariant()} {Id}";
}

/// <summary>
/// The number format of the rules toolkit: whole numbers of thousandths. 1 point is
/// <see cref="One"/> (1000), half a point 500, a factor of one and a half 1500. No floating
/// point anywhere, so results are the same on every machine and saves are exact.
/// Products and quotients round towards minus infinity.
/// </summary>
public static class Fixed
{
    /// <summary>One whole point, and the factor 1.</summary>
    public const long One = 1000;
    /// <summary>The largest magnitude any amount may have (about 4.5 million million points).</summary>
    public const long Limit = 1L << 52;

    /// <summary>A whole number of points.</summary>
    public static long Of(long points) => checked(points * One);
    /// <summary>The exact fraction <paramref name="num"/> / <paramref name="den"/> of a point, rounded down to a thousandth.</summary>
    public static long Ratio(long num, long den) => (long)FloorDiv((Int128)num * One, den);
    /// <summary><paramref name="amount"/> × <paramref name="factor"/>, both in thousandths, rounded down.</summary>
    public static long Mul(long amount, long factor) => Clamp(FloorDiv((Int128)amount * factor, One));
    /// <summary>The whole points in an amount, rounded down.</summary>
    public static long Whole(long amount) => (long)FloorDiv(amount, One);
    /// <summary>For display: "4.5", "-0.25", "12".</summary>
    public static string Format(long amount)
    {
        long abs = Math.Abs(amount), frac = abs % One;
        string text = (abs / One).ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (frac != 0) text += "." + frac.ToString("000", System.Globalization.CultureInfo.InvariantCulture).TrimEnd('0');
        return amount < 0 ? "-" + text : text;
    }

    internal static Int128 FloorDiv(Int128 a, Int128 b)
    {
        var q = a / b;
        if (a % b != 0 && (a < 0) != (b < 0)) q -= 1;
        return q;
    }

    internal static long Clamp(Int128 v) => v > Limit ? Limit : v < -Limit ? -Limit : (long)v;
    internal static bool InRange(long v) => v >= -Limit && v <= Limit;
    internal static long Checked(long v, string what)
    {
        if (!InRange(v)) throw new ArgumentOutOfRangeException(what, v, "Amounts must stay within ±Fixed.Limit");
        return v;
    }
}

/// <summary>What a duration is measured in.</summary>
public enum DurationKind : byte
{
    /// <summary>Until removed.</summary>
    Permanent,
    /// <summary>Ticks of the rules clock, 60 to a second.</summary>
    Ticks,
    /// <summary>Turns of the owner.</summary>
    Turns,
}

/// <summary>How long something lasts: for good, for a time on the rules clock, or for a number of turns.</summary>
public readonly record struct Duration(DurationKind Kind, long Amount)
{
    public static readonly Duration Permanent = new(DurationKind.Permanent, 0);
    public static Duration Seconds(long seconds) => new(DurationKind.Ticks, checked(seconds * RulesKit.TicksPerSecond));
    /// <summary>A time in thousandths of a second, rounded up to a whole tick.</summary>
    public static Duration Milliseconds(long ms) => new(DurationKind.Ticks, (checked(ms * RulesKit.TicksPerSecond) + 999) / 1000);
    public static Duration Ticks(long ticks) => new(DurationKind.Ticks, ticks);
    public static Duration Turns(int turns) => new(DurationKind.Turns, turns);

    internal bool Valid => Kind switch
    {
        DurationKind.Permanent => Amount == 0,
        DurationKind.Ticks or DurationKind.Turns => Amount >= 1 && Amount <= Fixed.Limit,
        _ => false,
    };
}
