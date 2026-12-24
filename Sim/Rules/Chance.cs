using System.Globalization;
using System.Text;

namespace Sim.Rules;

/// <summary>
/// One named source of random numbers. Its whole state is one number, saved with the kit.
/// Each stream starts from the kit's seed and its own name, so what one system draws never
/// changes what another gets.
/// </summary>
public sealed class RandomStream
{
    internal RandomStream(string name, ulong state)
    {
        Name = name;
        State = state;
    }

    public string Name { get; }
    /// <summary>The generator's state (SplitMix64: every value is a valid state).</summary>
    public ulong State { get; internal set; }
    /// <summary>How many numbers have been taken since the stream was created.</summary>
    public long Draws { get; internal set; }

    public ulong NextBits()
    {
        Draws++;
        ulong z = State += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>A whole number from 0 to <paramref name="bound"/> − 1, every one equally likely.</summary>
    public int Next(int bound)
    {
        if (bound <= 0) throw new ArgumentOutOfRangeException(nameof(bound));
        return (int)NextBelow((ulong)bound);
    }

    internal ulong NextBelow(ulong bound)
    {
        // Multiply and reject (Lemire): no bias, no division in the common case.
        UInt128 m = (UInt128)NextBits() * bound;
        ulong low = (ulong)m;
        if (low < bound)
        {
            ulong threshold = (0UL - bound) % bound;
            while (low < threshold)
            {
                m = (UInt128)NextBits() * bound;
                low = (ulong)m;
            }
        }
        return (ulong)(m >> 64);
    }

    /// <summary>A whole number from <paramref name="min"/> to <paramref name="max"/>, both included.</summary>
    public long Range(long min, long max)
    {
        if (max < min) throw new ArgumentException("max is below min");
        ulong span = (ulong)(max - min);
        return span == ulong.MaxValue ? (long)NextBits() : min + (long)NextBelow(span + 1);
    }

    /// <summary>True with probability <paramref name="num"/> in <paramref name="den"/>.</summary>
    public bool Chance(long num, long den)
    {
        if (den <= 0) throw new ArgumentOutOfRangeException(nameof(den));
        return num > 0 && (num >= den || (long)NextBelow((ulong)den) < num);
    }

    /// <summary>Puts a list in a random order, every order equally likely.</summary>
    public void Shuffle<T>(IList<T> items)
    {
        for (int i = items.Count - 1; i > 0; i--)
        {
            int k = Next(i + 1);
            (items[i], items[k]) = (items[k], items[i]);
        }
    }

    /// <summary>Rolls a dice expression.</summary>
    public DiceResult Roll(Dice dice) => dice.Roll(this);
    /// <summary>Rolls a dice expression such as "2d6+1" and gives the total.</summary>
    public long Roll(string dice) => Dice.Parse(dice).Roll(this).Total;
}

/// <summary>One die of a roll: which term it belongs to, what it showed, and whether it counts.</summary>
public readonly record struct DieRoll(int Term, int Sides, int Value, bool Kept);

/// <summary>What a dice expression came to, with every die.</summary>
public sealed class DiceResult
{
    internal DiceResult(Dice dice, long total, List<DieRoll> rolls)
    {
        Dice = dice;
        Total = total;
        Rolls = rolls;
    }

    public Dice Dice { get; }
    public long Total { get; }
    public IReadOnlyList<DieRoll> Rolls { get; }

    public override string ToString()
    {
        var sb = new StringBuilder();
        foreach (var d in Rolls) sb.Append(sb.Length == 0 ? "[" : ", ").Append(d.Kept ? d.Value.ToString(CultureInfo.InvariantCulture) : $"({d.Value})");
        if (sb.Length > 0) sb.Append("] ");
        return sb.Append("= ").Append(Total.ToString(CultureInfo.InvariantCulture)).ToString();
    }
}

/// <summary>
/// A dice expression: terms joined by + and −, each a number or <c>NdS</c> (N dice with S
/// sides; N defaults to 1), optionally followed by <c>khK</c> or <c>klK</c> to count only the
/// K highest or lowest. Examples: <c>d20</c>, <c>2d6+3</c>, <c>4d6kh3</c>, <c>1d8-1d4+2</c>.
/// </summary>
public sealed class Dice
{
    private readonly record struct Term(int Sign, int Count, int Sides, int Keep, bool Highest);

    private readonly List<Term> _terms = new();
    private readonly string _text;

    private Dice(string text) => _text = text;

    /// <summary>The least and the most the expression can come to.</summary>
    public long Min { get; private set; }
    public long Max { get; private set; }

    public override string ToString() => _text;

    public static Dice Parse(string text) =>
        TryParse(text, out var dice) ? dice! : throw new FormatException($"'{text}' is not a dice expression");

    public static bool TryParse(string text, out Dice? dice)
    {
        dice = null;
        if (text == null) return false;
        string s = text.Replace(" ", "").ToLowerInvariant();
        var result = new Dice(s);
        int i = 0;
        if (s.Length == 0) return false;
        while (i < s.Length)
        {
            int sign = 1;
            if (s[i] == '+' || s[i] == '-')
            {
                sign = s[i] == '-' ? -1 : 1;
                i++;
            }
            else if (i > 0) return false;
            bool hasCount = Number(s, ref i, out int count);
            if (i < s.Length && s[i] == 'd')
            {
                i++;
                if (!hasCount) count = 1;
                if (!Number(s, ref i, out int sides) || count < 1 || count > 1000 || sides < 1) return false;
                int keep = count;
                bool highest = true;
                if (i + 1 < s.Length && s[i] == 'k' && (s[i + 1] == 'h' || s[i + 1] == 'l'))
                {
                    highest = s[i + 1] == 'h';
                    i += 2;
                    if (!Number(s, ref i, out keep) || keep < 1 || keep > count) return false;
                }
                result._terms.Add(new Term(sign, count, sides, keep, highest));
                long low = keep, high = (long)keep * sides;
                result.Min += sign > 0 ? low : -high;
                result.Max += sign > 0 ? high : -low;
            }
            else
            {
                if (!hasCount) return false;
                result._terms.Add(new Term(sign, count, 0, 0, true));
                result.Min += sign * count;
                result.Max += sign * count;
            }
        }
        dice = result;
        return true;
    }

    private static bool Number(string s, ref int i, out int value)
    {
        int start = i;
        long v = 0;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9' && v <= 1_000_000) v = v * 10 + (s[i++] - '0');
        value = (int)Math.Min(v, 1_000_000);
        return i > start && v <= 1_000_000;
    }

    public DiceResult Roll(RandomStream stream)
    {
        var rolls = new List<DieRoll>();
        long total = 0;
        for (int t = 0; t < _terms.Count; t++)
        {
            var term = _terms[t];
            if (term.Sides == 0)
            {
                total += term.Sign * term.Count;
                continue;
            }
            int first = rolls.Count;
            for (int k = 0; k < term.Count; k++) rolls.Add(new DieRoll(t, term.Sides, 1 + stream.Next(term.Sides), true));
            // Drop the lowest (or highest) until only the kept ones are left; of equals, the earliest goes.
            for (int drop = term.Count - term.Keep; drop > 0; drop--)
            {
                int worst = -1;
                for (int k = first; k < rolls.Count; k++)
                {
                    if (!rolls[k].Kept) continue;
                    if (worst < 0 || (term.Highest ? rolls[k].Value < rolls[worst].Value : rolls[k].Value > rolls[worst].Value)) worst = k;
                }
                rolls[worst] = rolls[worst] with { Kept = false };
            }
            for (int k = first; k < rolls.Count; k++)
                if (rolls[k].Kept) total += term.Sign * rolls[k].Value;
        }
        return new DiceResult(this, total, rolls);
    }
}

/// <summary>
/// A table of things with weights: loot, encounters, weather. Game data, not saved; which
/// entry comes up depends only on the stream it is picked with.
/// </summary>
public sealed class WeightedTable<T>
{
    private readonly List<(T Item, long Weight)> _entries = new();

    public long TotalWeight { get; private set; }
    public int Count => _entries.Count;

    public WeightedTable<T> Add(T item, long weight)
    {
        if (weight < 0 || weight > Fixed.Limit || TotalWeight + weight > Fixed.Limit) throw new ArgumentOutOfRangeException(nameof(weight));
        _entries.Add((item, weight));
        TotalWeight += weight;
        return this;
    }

    /// <summary>One entry, each with a chance in proportion to its weight. Entries of weight 0 never come up.</summary>
    public T Pick(RandomStream stream)
    {
        if (TotalWeight <= 0) throw new InvalidOperationException("The table is empty");
        long roll = (long)stream.NextBelow((ulong)TotalWeight);
        foreach (var (item, weight) in _entries)
        {
            if (roll < weight) return item;
            roll -= weight;
        }
        throw new InvalidOperationException("unreachable");
    }
}

/// <summary>The random streams and the decks of a <see cref="RulesKit"/>.</summary>
public sealed class Chance
{
    private readonly RulesKit _kit;
    private List<RandomStream> _streams = new();
    private readonly Dictionary<string, RandomStream> _streamByName = new();
    private List<Deck> _decks = new();
    private readonly Dictionary<string, Deck> _deckByName = new();
    /// <summary>The streams and decks there were before the last load emptied the kit; the file's block gives them back to those who hold them.</summary>
    private readonly Dictionary<string, RandomStream> _streamsBeforeLoad = new();
    private readonly Dictionary<string, Deck> _decksBeforeLoad = new();

    internal Chance(RulesKit kit) => _kit = kit;

    internal RulesKit Kit => _kit;

    public IReadOnlyList<RandomStream> Streams => _streams;
    public IReadOnlyList<Deck> Decks => _decks;

    /// <summary>The stream of that name, created on first use from the kit's seed and the name.</summary>
    public RandomStream Stream(string name)
    {
        if (_streamByName.TryGetValue(name, out var s)) return s;
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("A stream needs a name", nameof(name));
        s = new RandomStream(name, SeedFor(_kit.Seed, name));
        _streams.Add(s);
        _streamByName[name] = s;
        return s;
    }

    internal static ulong SeedFor(ulong seed, string name)
    {
        ulong h = 0xCBF29CE484222325UL; // FNV-1a over the name's characters
        foreach (char c in name)
        {
            h = (h ^ (byte)c) * 0x100000001B3UL;
            h = (h ^ (byte)(c >> 8)) * 0x100000001B3UL;
        }
        ulong z = seed ^ h;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>
    /// A new deck or bag. It shuffles and draws with the stream "deck:" + its name unless
    /// another is named.
    /// </summary>
    public Deck CreateDeck(string name, DrawOrder order = DrawOrder.Top, WhenEmpty whenEmpty = WhenEmpty.Nothing, string? stream = null)
    {
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("A deck needs a name", nameof(name));
        if (_deckByName.ContainsKey(name)) throw new InvalidOperationException($"A deck '{name}' already exists");
        if (order > DrawOrder.Random || whenEmpty > WhenEmpty.ShuffleDiscards) throw new ArgumentOutOfRangeException(nameof(order));
        var deck = new Deck(this, name, stream ?? "deck:" + name) { Order = order, WhenEmpty = whenEmpty };
        _decks.Add(deck);
        _deckByName[name] = deck;
        return deck;
    }

    public Deck Deck(string name) => _deckByName.TryGetValue(name, out var d) ? d : throw new KeyNotFoundException($"No deck '{name}'");
    public Deck? FindDeck(string name) => _deckByName.GetValueOrDefault(name);

    public bool RemoveDeck(string name)
    {
        if (!_deckByName.Remove(name, out var deck)) return false;
        _decks.Remove(deck);
        deck.Exists = false;
        return true;
    }

    // ---- saving ----

    internal void Save(BinaryWriter w)
    {
        w.Write(_streams.Count);
        foreach (var s in _streams)
        {
            w.Write(s.Name); w.Write(s.State); w.Write(s.Draws);
        }
        w.Write(_decks.Count);
        foreach (var d in _decks) d.Save(w);
    }

    internal sealed record Loaded(List<RandomStream> Streams, List<Deck> Decks);

    internal Loaded Read(BinaryReader r)
    {
        int count = RulesKit.ReadCount(r, 17);
        var streams = new List<RandomStream>(count);
        var names = new HashSet<string>();
        for (int i = 0; i < count; i++)
        {
            var s = new RandomStream(RulesKit.ReadName(r), r.ReadUInt64()) { Draws = r.ReadInt64() };
            if (!names.Add(s.Name) || s.Draws < 0) throw new InvalidDataException($"The random stream '{s.Name}' is damaged");
            streams.Add(s);
        }
        count = RulesKit.ReadCount(r, 20);
        var decks = new List<Deck>(count);
        names.Clear();
        for (int i = 0; i < count; i++)
        {
            var d = Rules.Deck.Read(this, r);
            if (!names.Add(d.Name)) throw new InvalidDataException($"The deck '{d.Name}' appears twice");
            decks.Add(d);
        }
        return new Loaded(streams, decks);
    }

    /// <summary>A load begins: no streams, no decks.</summary>
    internal void Reset()
    {
        _streamsBeforeLoad.Clear();
        foreach (var s in _streams) _streamsBeforeLoad[s.Name] = s;
        _streams = new List<RandomStream>();
        _streamByName.Clear();
        _decksBeforeLoad.Clear();
        foreach (var d in _decks)
        {
            _decksBeforeLoad[d.Name] = d;
            d.Drop();
        }
        _decks = new List<Deck>();
        _deckByName.Clear();
    }

    /// <summary>Streams and decks a game already holds stay valid: same name, saved state.</summary>
    internal void Commit(Loaded loaded)
    {
        foreach (var s in _streams) _streamsBeforeLoad[s.Name] = s;
        foreach (var d in _decks) _decksBeforeLoad[d.Name] = d;
        var streams = new List<RandomStream>(loaded.Streams.Count);
        _streamByName.Clear();
        foreach (var s in loaded.Streams)
        {
            var keep = s;
            if (_streamsBeforeLoad.TryGetValue(s.Name, out var have))
            {
                have.State = s.State;
                have.Draws = s.Draws;
                keep = have;
            }
            streams.Add(keep);
            _streamByName[keep.Name] = keep;
        }
        _streamsBeforeLoad.Clear();
        _streams = streams;

        var decks = new List<Deck>(loaded.Decks.Count);
        _deckByName.Clear();
        foreach (var d in loaded.Decks)
        {
            var keep = d;
            if (_decksBeforeLoad.Remove(d.Name, out var have))
            {
                have.CopyFrom(d);
                keep = have;
            }
            decks.Add(keep);
            _deckByName[keep.Name] = keep;
        }
        foreach (var gone in _decksBeforeLoad.Values) gone.Drop();
        _decksBeforeLoad.Clear();
        _decks = decks;
    }
}
