using Sim.Rules;

namespace Tide;

/// <summary>The three questions of an evening: who called the tide, with what, and where it is bound.</summary>
public enum Question { Who, What, Where }

/// <summary>One possible answer: four people, four things, four places make 64 of them.</summary>
public readonly record struct Answer(int Who, int What, int Where)
{
    public const int Count = 64;
    public int Index => Who + 4 * What + 16 * Where;
    public static Answer At(int index) => new(index & 3, index >> 2 & 3, index >> 4 & 3);
    public int this[Question q] => q switch { Question.Who => Who, Question.What => What, _ => Where };

    public override string ToString() => $"{Lore.Name(Question.Who, Who)}, with {Lore.Name(Question.What, What)}, in {Lore.Name(Question.Where, Where)}";
}

/// <summary>What sort of thing a clue says.</summary>
public enum ClueKind
{
    /// <summary>One person, thing or place is out. The notebook crosses it out.</summary>
    Not,
    /// <summary>Something is known about the one looked for ("a small foot"), which two of the four have.</summary>
    Trait,
    /// <summary>Two questions hang together ("metal downstairs, bone and wax upstairs").</summary>
    Link,
}

/// <summary>What stands between finding a clue and knowing what it says.</summary>
public enum Hurdle { None, Learning, Strength, Calm }

/// <summary>One clue of an evening.</summary>
/// <param name="Allows">A bit for every <see cref="Answer.Index"/> the clue leaves possible.</param>
/// <param name="Look">How it looks: "letter", "diary", "prints", "box", "portrait", "book".</param>
public sealed record Clue(int Id, ClueKind Kind, ulong Allows, string Look, string Title, string Text, Hurdle Hurdle, int Difficulty)
{
    /// <summary>For <see cref="ClueKind.Not"/>: which question, and what is out.</summary>
    public (Question Question, int Out)? CrossesOut { get; init; }

    public bool Fits(Answer a) => (Allows >> a.Index & 1) != 0;
}

/// <summary>
/// The riddle of one evening, made from its seed: the answer, and ten clues that are all true. Together they leave
/// exactly that answer, also if any one of them is lost to the water; none says a third of it by itself, and fewer
/// than four never say it all. <see cref="Prove"/> is what every set of clues must pass before it is used.
/// </summary>
public sealed class Puzzle
{
    public const int Clues = 10;
    private const int Traits = 4, Links = 3;
    /// <summary>An order to read in that takes the longest should not take this many more than the usual one: of all ways to pick seven clues this share must do, in percent.</summary>
    private const int SevenOften = 60;

    public Answer Answer { get; }
    public IReadOnlyList<Clue> All { get; }
    /// <summary>How many sets of clues were tried before one passed.</summary>
    public int Tries { get; }

    private Puzzle(Answer answer, IReadOnlyList<Clue> all, int tries) => (Answer, All, Tries) = (answer, all, tries);

    /// <summary>The riddle of an evening. The stream's draws decide; <paramref name="answer"/> can be given for tests.</summary>
    public static Puzzle Make(RandomStream chance, Answer? answer = null)
    {
        var hidden = answer ?? Answer.At(chance.Next(Answer.Count));
        for (int tries = 1; ; tries++)
        {
            var clues = Propose(chance, hidden);
            if (Prove(clues, hidden)) return new(hidden, clues, tries);
            if (tries >= 100_000) throw new InvalidOperationException($"No clues for {hidden}");
        }
    }

    private static readonly (Question A, Question B)[] Pairs = [(Question.Who, Question.What), (Question.What, Question.Where), (Question.Who, Question.Where)];

    private static List<Clue> Propose(RandomStream chance, Answer hidden)
    {
        var drafts = new List<(ClueKind Kind, ulong Allows, (Question, int)? Out, string Look, string Title, string Text)>();
        var traits = new List<(Question Q, int Trait)>();
        foreach (var q in Enum.GetValues<Question>())
            for (int t = 0; t < 3; t++) traits.Add((q, t));
        chance.Shuffle(traits);
        foreach (var (q, t) in traits.Take(Traits))
        {
            bool side = Lore.Has(q, hidden[q], t);
            drafts.Add((ClueKind.Trait, Where(a => Lore.Has(q, a[q], t) == side), null, Lore.TraitLook(q, t), Lore.TraitTitle(q, t), Lore.TraitText(q, t, side)));
        }

        var pairs = Pairs.ToList();
        chance.Shuffle(pairs);
        for (int i = 0; i < Links; i++)
        {
            var (a, b) = pairs[i % pairs.Count];
            int ta = chance.Next(3), tb = chance.Next(3);
            bool same = Lore.Has(a, hidden[a], ta) == Lore.Has(b, hidden[b], tb);
            drafts.Add((ClueKind.Link, Where(x => Lore.Has(a, x[a], ta) == Lore.Has(b, x[b], tb) == same), null, Lore.LinkLook(a, b), Lore.LinkTitle(a, b), Lore.LinkText(a, ta, b, tb, same)));
        }

        var wrong = new List<(Question Q, int Value)>();
        foreach (var q in Enum.GetValues<Question>())
            for (int v = 0; v < 4; v++)
                if (v != hidden[q]) wrong.Add((q, v));
        chance.Shuffle(wrong);
        foreach (var (q, v) in wrong.Take(Clues - Traits - Links))
            drafts.Add((ClueKind.Not, Where(a => a[q] != v), (q, v), Lore.NotLook(q), Lore.NotTitle(q), Lore.NotText(q, v)));

        // What they say and how hard they are to get at have nothing to do with each other, except that a page can be
        // hard to read, a box hard to open and a thing hard to look at.
        chance.Shuffle(drafts);
        return drafts.Select((d, i) =>
        {
            var hurdle = d.Look switch { "book" or "letter" => Hurdle.Learning, "box" => Hurdle.Strength, "prints" or "portrait" => Hurdle.Calm, _ => Hurdle.None };
            if (hurdle != Hurdle.None && chance.Chance(1, 3)) hurdle = Hurdle.None;
            return new Clue(i, d.Kind, d.Allows, d.Look, d.Title, d.Text, hurdle, hurdle == Hurdle.None ? 0 : chance.Next(2) + 3) { CrossesOut = d.Out };
        }).ToList();
    }

    private static ulong Where(Func<Answer, bool> fits)
    {
        ulong set = 0;
        for (int i = 0; i < Answer.Count; i++)
            if (fits(Answer.At(i))) set |= 1ul << i;
        return set;
    }

    /// <summary>
    /// Are these clues fair? Every one is true; no two say the same; all together, and any nine of them, leave only the
    /// answer; no three do; and most ways of picking seven do.
    /// </summary>
    public static bool Prove(IReadOnlyList<Clue> clues, Answer hidden)
    {
        ulong only = 1ul << hidden.Index;
        if (clues.Any(c => !c.Fits(hidden)) || clues.Select(c => c.Allows).Distinct().Count() < clues.Count) return false;
        int seven = 0, sevens = 0;
        for (int pick = 1; pick < 1 << clues.Count; pick++)
        {
            int n = System.Numerics.BitOperations.PopCount((uint)pick);
            if (n is not (3 or 7) && n < clues.Count - 1) continue;
            bool solved = Left(clues, pick) == only;
            if (n >= clues.Count - 1 && !solved || n == 3 && solved) return false;
            if (n != 7) continue;
            sevens++;
            if (solved) seven++;
        }
        return seven * 100 >= sevens * SevenOften;
    }

    /// <summary>The answers left by some of the clues, one bit for each clue picked.</summary>
    public static ulong Left(IReadOnlyList<Clue> clues, int pick)
    {
        ulong left = ulong.MaxValue;
        for (int i = 0; i < clues.Count; i++)
            if ((pick >> i & 1) != 0) left &= clues[i].Allows;
        return left;
    }
}
