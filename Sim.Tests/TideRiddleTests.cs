using Sim.Rules;
using Tide;
using Puzzle = Tide.Puzzle;

namespace Sim.Tests;

/// <summary>The riddle of Tern House: ten clues made up from the answer, which have to lead back to it and to nothing else.</summary>
public class TideRiddleTests
{
    private static RandomStream Stream(ulong seed) => new RulesKit(new World(MaterialTable.CreateDefault()), seed).Chance.Stream("riddle");

    public static TheoryData<int> Answers => new(Enumerable.Range(0, Answer.Count));

    [Theory]
    [MemberData(nameof(Answers))]
    public void All_clues_together_leave_the_answer_and_nothing_else(int index)
    {
        var answer = Answer.At(index);
        Assert.Equal(index, answer.Index);
        for (ulong seed = 1; seed <= 12; seed++)
        {
            var puzzle = Puzzle.Make(Stream(seed * 1000 + (ulong)index), answer);
            Assert.Equal(answer, puzzle.Answer);
            Assert.Equal(10, puzzle.All.Count);
            // Counted here by hand, and not with the puzzle's own means.
            var left = Enumerable.Range(0, Answer.Count).Where(i => puzzle.All.All(c => (c.Allows >> i & 1) != 0));
            Assert.Equal([index], left);
        }
    }

    [Fact]
    public void One_clue_may_be_missed_and_three_are_never_enough()
    {
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var clues = Puzzle.Make(Stream(seed)).All;
            for (int a = 0; a < 10; a++) Assert.Equal(1, Left(clues.Where(c => c.Id != a)));
            for (int a = 0; a < 10; a++)
            for (int b = a + 1; b < 10; b++)
            for (int c = b + 1; c < 10; c++) Assert.True(Left([clues[a], clues[b], clues[c]]) > 1, $"seed {seed}: {a}, {b} and {c} give it away");
        }

        static int Left(IEnumerable<Clue> known) => System.Numerics.BitOperations.PopCount(known.Aggregate(ulong.MaxValue, (left, c) => left & c.Allows));
    }

    [Fact]
    public void What_a_clue_crosses_out_is_what_it_says()
    {
        for (ulong seed = 1; seed <= 60; seed++)
            foreach (var clue in Puzzle.Make(Stream(seed)).All.Where(c => c.CrossesOut != null))
            {
                var (question, value) = clue.CrossesOut!.Value;
                for (int i = 0; i < Answer.Count; i++)
                {
                    var a = Answer.At(i);
                    int said = question switch { Question.Who => a.Who, Question.What => a.What, _ => a.Where };
                    Assert.Equal(said != value, (clue.Allows >> i & 1) != 0);
                }
            }
    }

    [Fact]
    public void The_seed_alone_decides_and_seeds_differ()
    {
        static string All(ulong seed) => string.Join("\n", Puzzle.Make(Stream(seed)).All.Select(c => c.Text));
        Assert.Equal(All(5), All(5));
        var answers = Enumerable.Range(1, 200).Select(s => Puzzle.Make(Stream((ulong)s)).Answer.Index).ToHashSet();
        Assert.True(answers.Count > 50, $"200 evenings had only {answers.Count} different answers");
    }
}
