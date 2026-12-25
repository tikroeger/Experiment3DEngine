using Sim;
using Sim.Rules;

namespace Sim.Tests;

/// <summary>Random streams, dice, weighted tables, decks and bags, and the check helper.</summary>
public class RulesChanceTests
{
    private static RulesKit Kit(ulong seed = 1) => RulesStatsTests.Kit(seed);

    private static long[] Take(RandomStream s, int n) => Enumerable.Range(0, n).Select(_ => (long)s.Next(1_000_000)).ToArray();

    [Fact]
    public void StreamsDependOnSeedAndNameOnlySoOneNeverShiftsAnother()
    {
        var alone = Kit(42);
        long[] loot = Take(alone.Chance.Stream("loot"), 50);

        var busy = Kit(42);
        busy.Chance.Stream("weather").Next(6); // another system rolls first, and in between
        var stream = busy.Chance.Stream("loot");
        var mixed = new List<long>();
        for (int i = 0; i < 50; i++)
        {
            busy.Chance.Stream("combat").Roll("3d6");
            mixed.Add(stream.Next(1_000_000));
        }
        Assert.Equal(loot, mixed);

        Assert.NotEqual(loot, Take(Kit(42).Chance.Stream("Loot"), 50));
        Assert.NotEqual(loot, Take(Kit(43).Chance.Stream("loot"), 50));
        Assert.Equal(50, alone.Chance.Stream("loot").Draws);
    }

    [Fact]
    public void BoundedNumbersCoverTheirRangeEvenly()
    {
        var s = Kit().Chance.Stream("x");
        var counts = new int[6];
        for (int i = 0; i < 60_000; i++) counts[s.Next(6)]++;
        Assert.All(counts, c => Assert.InRange(c, 9_600, 10_400));
        for (int i = 0; i < 1000; i++) Assert.InRange(s.Range(-3, 3), -3, 3);
        Assert.Equal(7, s.Range(7, 7));
        Assert.True(s.Chance(1, 1));
        Assert.False(s.Chance(0, 5));
        int hits = 0;
        for (int i = 0; i < 10_000; i++) if (s.Chance(1, 4)) hits++;
        Assert.InRange(hits, 2_300, 2_700);
    }

    [Theory]
    [InlineData("d20", 1, 20)]
    [InlineData("2d6+3", 5, 15)]
    [InlineData("4d6kh3", 3, 18)]
    [InlineData("2d20kl1 - 1", 0, 19)]
    [InlineData("1d8-1d4+2", -1, 9)]
    [InlineData("7", 7, 7)]
    public void DiceExpressionsKnowTheirRangeAndStayInIt(string text, int min, int max)
    {
        var dice = Dice.Parse(text);
        Assert.Equal((min, max), (dice.Min, dice.Max));
        var s = Kit().Chance.Stream("dice");
        bool low = false, high = false;
        for (int i = 0; i < 20_000; i++)
        {
            var roll = s.Roll(dice);
            Assert.InRange(roll.Total, min, max);
            low |= roll.Total == min;
            high |= roll.Total == max;
        }
        Assert.True(low && high);
    }

    [Fact]
    public void ARollShowsEveryDieAndWhichWereDropped()
    {
        var roll = Kit().Chance.Stream("dice").Roll(Dice.Parse("4d6kh3+2"));
        Assert.Equal(4, roll.Rolls.Count);
        Assert.Equal(3, roll.Rolls.Count(d => d.Kept));
        var dropped = roll.Rolls.Single(d => !d.Kept);
        Assert.All(roll.Rolls, d => Assert.True(d.Value >= dropped.Value));
        Assert.Equal(roll.Rolls.Where(d => d.Kept).Sum(d => d.Value) + 2, roll.Total);
        Assert.Contains("= " + roll.Total, roll.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("d")]
    [InlineData("2d")]
    [InlineData("2d6kh3")]
    [InlineData("2d6x3")]
    [InlineData("0d6")]
    [InlineData("x")]
    [InlineData("1d6++2")]
    public void BadDiceExpressionsAreRefused(string text)
    {
        Assert.False(Dice.TryParse(text, out _));
        Assert.Throws<FormatException>(() => Dice.Parse(text));
    }

    [Fact]
    public void AWeightedTablePicksInProportion()
    {
        var table = new WeightedTable<string>().Add("common", 70).Add("rare", 25).Add("never", 0).Add("epic", 5);
        var s = Kit().Chance.Stream("loot");
        var counts = new Dictionary<string, int> { ["common"] = 0, ["rare"] = 0, ["never"] = 0, ["epic"] = 0 };
        for (int i = 0; i < 20_000; i++) counts[table.Pick(s)]++;
        Assert.InRange(counts["common"], 13_500, 14_500);
        Assert.InRange(counts["rare"], 4_600, 5_400);
        Assert.InRange(counts["epic"], 800, 1_200);
        Assert.Equal(0, counts["never"]);
        Assert.Throws<InvalidOperationException>(() => new WeightedTable<int>().Pick(s));
    }

    [Fact]
    public void ADeckDrawsFromTheTopWithoutReplacementAndKeepsItsPiles()
    {
        var kit = Kit();
        var deck = kit.Chance.CreateDeck("events");
        for (int i = 1; i <= 5; i++) deck.Add("card", i);
        Assert.Equal(new long[] { 5, 4 }, deck.Peek(2).Select(p => p.Value));
        var first = deck.Draw()!;
        Assert.Equal(5, first.Value);
        Assert.Equal(Pile.Held, first.Where);
        var hand = new List<DeckPiece>();
        Assert.Equal(4, deck.Draw(10, hand));
        Assert.Null(deck.Draw());
        Assert.Equal(new long[] { 4, 3, 2, 1 }, hand.Select(p => p.Value));

        Assert.True(deck.Discard(first));
        Assert.False(deck.Discard(first));
        deck.DiscardHeld();
        Assert.Equal(5, deck.Discards.Count);
        Assert.Equal(first, deck.Discards[0]);

        Assert.True(deck.Return(hand[3], Place.Top));
        Assert.True(deck.Return(hand[2], Place.Bottom));
        Assert.Equal(new long[] { 2, 1 }, deck.DrawPile.Select(p => p.Value));
        Assert.True(deck.Remove(first));
        Assert.False(first.InDeck);
        Assert.Equal(4, deck.Count);
        Assert.Null(deck.Find(first.Id));
        Assert.Same(hand[0], deck.Find(hand[0].Id));
    }

    [Fact]
    public void ShufflingGivesEveryOrderAndTheSameOneForTheSameSeed()
    {
        string Order(ulong seed)
        {
            var deck = Kit(seed).Chance.CreateDeck("d");
            foreach (string k in new[] { "a", "b", "c" }) deck.Add(k);
            deck.Shuffle();
            return string.Concat(deck.DrawPile.Select(p => p.Kind));
        }
        Assert.Equal(Order(7), Order(7));
        var seen = new Dictionary<string, int>();
        for (ulong seed = 0; seed < 600; seed++) seen[Order(seed)] = seen.GetValueOrDefault(Order(seed)) + 1;
        Assert.Equal(6, seen.Count);
        Assert.All(seen.Values, n => Assert.InRange(n, 60, 140));
    }

    [Fact]
    public void ShufflingTheDiscardsInIsToldAtOnce()
    {
        var deck = Kit().Chance.CreateDeck("deck").AddCopies("card", 0, 3);
        int told = 0;
        deck.Reshuffled += d => { told++; Assert.Equal(3, d.Draw(3, new List<DeckPiece>())); };
        deck.Draw();
        deck.DiscardHeld();
        deck.ShuffleDiscardsIn();
        Assert.Equal(1, told);
    }

    [Fact]
    public void AnEmptyDeckCanShuffleItsDiscardsBackIn()
    {
        var kit = Kit();
        var deck = kit.Chance.CreateDeck("d", whenEmpty: WhenEmpty.ShuffleDiscards);
        int reshuffles = 0, drawn = 0;
        deck.Reshuffled += _ => reshuffles++;
        deck.Drawn += (_, _) => drawn++;
        deck.AddCopies("card", 1, 3);
        for (int i = 0; i < 7; i++)
        {
            var piece = deck.Draw()!;
            deck.Discard(piece);
        }
        Assert.Equal(2, reshuffles);
        Assert.Equal(7, drawn);
        Assert.Equal(3, deck.Count);

        var hand = new List<DeckPiece>();
        deck.ShuffleDiscardsIn();
        deck.Draw(3, hand);
        Assert.Null(deck.Draw()); // everything is held: nothing to shuffle in
    }

    [Fact]
    public void ABagDrawsAnyPieceAndAPeekFixesWhatComesNext()
    {
        var kit = Kit(3);
        var bag = kit.Chance.CreateDeck("bag", DrawOrder.Random);
        for (int i = 0; i < 6; i++) bag.Add("token", i);
        var counts = new int[6];
        for (int i = 0; i < 6000; i++)
        {
            var token = bag.Draw()!;
            counts[token.Value]++;
            bag.Return(token);
        }
        Assert.All(counts, c => Assert.InRange(c, 850, 1150));

        var seen = bag.Peek(2);
        Assert.Equal(seen, bag.Peek(2)); // looking again shows the same
        var special = bag.Add("special", 99, place: Place.Top); // put on top: comes first
        Assert.Same(special, bag.Draw());
        Assert.Same(seen[0], bag.Draw());
        Assert.Same(seen[1], bag.Draw());
        Assert.Equal(4, bag.DrawPile.Count);

        // A piece that was seen and then taken out is no longer promised.
        var next = bag.Peek(1)[0];
        bag.Remove(next);
        Assert.NotSame(next, bag.Draw());
    }

    [Fact]
    public void PiecesCarryNamedProperties()
    {
        var deck = Kit().Chance.CreateDeck("d");
        var card = deck.Add("ally", 2).Set("cost", 3).Set("uses", 2);
        card.Set("uses", 1);
        Assert.Equal(3, card.Get("cost"));
        Assert.Equal(1, card.Get("uses"));
        Assert.Equal(-1, card.Get("missing", -1));
        Assert.Equal(2, card.Properties.Count);
    }

    [Fact]
    public void ACheckAddsSkillModifiersAndADrawAndShowsItsWorking()
    {
        var kit = Kit();
        var hero = RuleOwner.Agent(0);
        var skill = kit.Stats.Define(hero, "climb", 3);
        kit.Stats.AddModifier(skill, "rope", Modifier.Add(2));
        var bag = kit.Chance.CreateDeck("bag", DrawOrder.Random);
        var minus = bag.Add("minus", -2, place: Place.Top);

        var result = kit.Check(hero, "climb").Against(4).With("rain", -1).With("help", 1).Draw(bag).Resolve();
        Assert.Equal("climb", result.Skill);
        Assert.Equal(5, result.SkillValue);
        Assert.Equal(new[] { "base", "rope" }, result.SkillLines.Select(l => l.Source));
        Assert.Equal(new[] { new CheckLine("rain", -1), new CheckLine("help", 1) }, result.Modifiers);
        Assert.Same(minus, result.Drawn);
        Assert.Equal((-2, 3, 4, -1, false), (result.DrawValue, result.Total, result.Difficulty, result.Margin, result.Success));
        Assert.Equal(Pile.Held, minus.Where);

        // A piece can decide the check alone, either way.
        bag.Return(minus);
        bag.Add("doom", 0, place: Place.Top).Set(Check.ForceProperty, -1);
        var doomed = kit.Check("anything", 100).Against(1).Draw(bag).Resolve();
        Assert.Equal((CheckForce.Failure, false, 99), (doomed.Forced, doomed.Success, doomed.Margin));
        bag.Add("grace", 0, place: Place.Top).Set(Check.ForceProperty, 1);
        Assert.True(kit.Check("anything", 0).Against(50).Draw(bag).Resolve().Success);

        // Dice count as whole points when stats are in thousandths.
        var rolled = kit.Check("lift", 2 * Fixed.One).Against(4 * Fixed.One).Roll(kit.Chance.Stream("dice"), "1d6").Resolve();
        Assert.InRange(rolled.DrawValue, 1 * Fixed.One, 6 * Fixed.One);
        Assert.Equal(rolled.Rolled!.Total * Fixed.One, rolled.DrawValue);
        Assert.Equal(rolled.Total >= rolled.Difficulty, rolled.Success);

        var check = kit.Check("once", 1);
        check.Resolve();
        Assert.Throws<InvalidOperationException>(() => check.Resolve());
    }
}
