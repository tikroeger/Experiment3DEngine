namespace Sim.Rules;

/// <summary>One named amount that went into a check.</summary>
public readonly record struct CheckLine(string Source, long Amount);

/// <summary>Whether what was drawn decided a check by itself.</summary>
public enum CheckForce : byte { None, Success, Failure }

/// <summary>
/// Everything about a check that was made, for a UI to show: the skill and how it came about,
/// every modifier and its source, what was drawn or rolled, and by how much it passed or failed.
/// </summary>
public sealed class CheckResult
{
    /// <summary>The name of the skill tested.</summary>
    public required string Skill { get; init; }
    /// <summary>The skill's value, its own stat modifiers included.</summary>
    public required long SkillValue { get; init; }
    /// <summary>How the skill's value came about (see <see cref="Stats.Explain"/>); one "base" line for a plain number.</summary>
    public required IReadOnlyList<StatLine> SkillLines { get; init; }
    /// <summary>What was added for this check alone, in the order given.</summary>
    public required IReadOnlyList<CheckLine> Modifiers { get; init; }
    /// <summary>The piece drawn, if the check drew from a deck or bag. It is held; discarding or returning it is the game's call.</summary>
    public DeckPiece? Drawn { get; init; }
    /// <summary>The dice rolled, if the check rolled.</summary>
    public DiceResult? Rolled { get; init; }
    /// <summary>What the draw or roll added.</summary>
    public required long DrawValue { get; init; }
    /// <summary>Skill + modifiers + draw.</summary>
    public required long Total { get; init; }
    public required long Difficulty { get; init; }
    /// <summary>Total − difficulty: 0 or more passes, unless the draw forced the outcome.</summary>
    public long Margin => Total - Difficulty;
    public required CheckForce Forced { get; init; }
    public required bool Success { get; init; }
}

/// <summary>
/// A test of a skill against a difficulty: skill value + modifiers + a draw or a roll, passed
/// when the total reaches the difficulty. Build one with <see cref="RulesKit.Check(RuleOwner, string)"/>,
/// add to it, and <see cref="Resolve"/> it once. All amounts are thousandths like every stat;
/// a piece's value is taken as it is (times <c>scale</c>), dice count as whole points.
/// A drawn piece with the property <see cref="ForceProperty"/> decides the check alone:
/// above 0 it passes, below 0 it fails.
/// </summary>
public sealed class Check
{
    /// <summary>The piece property that makes a draw an automatic success (&gt; 0) or failure (&lt; 0).</summary>
    public const string ForceProperty = "check";

    private readonly string _skill;
    private readonly long _value;
    private readonly IReadOnlyList<StatLine> _lines;
    private readonly List<CheckLine> _mods = new();
    private long _difficulty;
    private Deck? _deck;
    private RandomStream? _stream;
    private Dice? _dice;
    private long _scale = 1;
    private bool _done;

    internal Check(string skill, long value, IReadOnlyList<StatLine> lines)
    {
        _skill = skill;
        _value = value;
        _lines = lines;
    }

    /// <summary>The total to reach.</summary>
    public Check Against(long difficulty)
    {
        _difficulty = difficulty;
        return this;
    }

    /// <summary>Adds an amount for this check only, with the name of where it comes from.</summary>
    public Check With(string source, long amount)
    {
        _mods.Add(new CheckLine(source, amount));
        return this;
    }

    /// <summary>The check draws one piece from a deck or bag and adds its value times <paramref name="scale"/>.</summary>
    public Check Draw(Deck deck, long scale = 1)
    {
        (_deck, _stream, _dice, _scale) = (deck, null, null, scale);
        return this;
    }

    /// <summary>The check rolls dice and adds the total times <paramref name="scale"/> (whole points by default).</summary>
    public Check Roll(RandomStream stream, Dice dice, long scale = Fixed.One)
    {
        (_deck, _stream, _dice, _scale) = (null, stream, dice, scale);
        return this;
    }

    public Check Roll(RandomStream stream, string dice, long scale = Fixed.One) => Roll(stream, Dice.Parse(dice), scale);

    /// <summary>Draws or rolls and gives the outcome. An empty deck adds nothing.</summary>
    public CheckResult Resolve()
    {
        if (_done) throw new InvalidOperationException("This check has been resolved already");
        _done = true;
        DeckPiece? piece = _deck?.Draw();
        DiceResult? rolled = _dice != null ? _stream!.Roll(_dice) : null;
        long draw = Fixed.Clamp((Int128)(piece?.Value ?? rolled?.Total ?? 0) * _scale);
        Int128 total = (Int128)_value + draw;
        foreach (var m in _mods) total += m.Amount;
        long force = piece?.Get(ForceProperty) ?? 0;
        var forced = force > 0 ? CheckForce.Success : force < 0 ? CheckForce.Failure : CheckForce.None;
        long sum = Fixed.Clamp(total);
        return new CheckResult
        {
            Skill = _skill, SkillValue = _value, SkillLines = _lines, Modifiers = _mods.ToArray(),
            Drawn = piece, Rolled = rolled, DrawValue = draw, Total = sum, Difficulty = _difficulty,
            Forced = forced, Success = forced == CheckForce.None ? sum >= _difficulty : forced == CheckForce.Success,
        };
    }
}
