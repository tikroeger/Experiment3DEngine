using NoticeToQuit;
using Sim.Scenarios;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>
/// "Notice to Quit" played by people who know nothing: they wander about, try things, leave things lying, and now and then
/// do what the game advises. However they got to where they are, there has to be a way on.
/// </summary>
public class HauntAdviceTests(ITestOutputHelper output)
{
    private static readonly Int3[] Places = [new(24, 1, 7), new(12, 1, 8), new(8, 1, 5), new(18, 1, 10), new(23, 1, 13), new(15, 1, 6), new(12, 1, 10), new(19, 1, 6)];

    private sealed class Newcomers(int seed)
    {
        private readonly Random _random = new(seed);
        private int _place;
        public readonly List<string> Heard = new();

        /// <param name="sense">How many of a hundred orders follow the advice; the others are anything at all.</param>
        public void Act(HauntGame game, int sense)
        {
            if (game.Over || game.Sim.Time % 60 != 0) return;
            var (words, thing) = game.Advice;
            if (Heard.LastOrDefault() != words) Heard.Add(words);
            var free = game.Visitors.Where(v => !v.Moving && v.InteractTarget == null && !v.Working && !game.IsPanicked(v)).ToList();
            if (free.Count == 0) return;
            if (_random.Next(100) >= sense) Anything(game, free[_random.Next(free.Count)]);
            else if (thing == "")
            {
                // Everybody goes somewhere else together.
                if (free.Count < 3) return;
                _place++;
                foreach (var who in free) game.Sim.OrderMove(who, Places[_place % Places.Length] + new Int3(0, 0, free.IndexOf(who) == 1 ? 1 : 0));
            }
            else
            {
                var outer = game.World.Entities.Outermost(game.Find(thing)!);
                foreach (var who in free.OrderBy(v => game.Fear(v)))
                    if (game.ActionsFor(who, outer).FirstOrDefault(a => a.Possible && a.Verb != HauntVerbs.PutDown) is { } action && game.Order(who, action)) return;
            }
        }

        private void Anything(HauntGame game, Agent who)
        {
            if (_random.Next(4) == 0) game.OrderPutDown(who);
            else if (_random.Next(2) == 0) game.Sim.OrderMove(who, Places[_random.Next(Places.Length)]);
            else
            {
                var all = game.World.Entities.All.Where(e => e.Placement is EntityPlacement.Cells or EntityPlacement.Face).SelectMany(e => game.ActionsFor(who, e)).Where(a => a.Possible).ToList();
                if (all.Count > 0) game.Order(who, all[_random.Next(all.Count)]);
            }
        }
    }

    private static (HauntGame Game, Newcomers People) Play(int seed, int sense, double confusedFor)
    {
        var game = new HauntGame(new HauntOptions { Seed = (ulong)seed });
        var people = new Newcomers(seed);
        while (!game.Over && game.Seconds < 1300)
        {
            people.Act(game, game.Seconds < confusedFor ? sense : 100);
            game.Step();
        }
        return (game, people);
    }

    private void Tell(HauntGame game, Newcomers people, int seed) =>
        output.WriteLine($"{seed}: {game.Ending} at {game.Story.Clock.TimeText}, {game.Seconds:0} s; last heard: {people.Heard[^1]}");

    [Fact]
    public void WhoeverOnlyDoesWhatIsAdvisedGetsToTheEnd()
    {
        for (int seed = 1; seed <= 2; seed++)
        {
            var (game, people) = Play(seed, 100, 0);
            Tell(game, people, seed);
            if (seed == 1) output.WriteLine("   " + string.Join("\n   ", people.Heard));
            Assert.Equal("settled", game.Ending);
        }
    }

    [Fact]
    public void AfterMinutesOfConfusionThereIsStillAWayOn()
    {
        int settled = 0;
        for (int seed = 1; seed <= 5; seed++)
        {
            var (game, people) = Play(seed, 15, 420);
            Tell(game, people, seed);
            if (game.Ending == "settled") settled++;
        }
        Assert.Equal(5, settled);
    }
}
