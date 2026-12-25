namespace Sim.Tests;

/// <summary>The rounds of the listening room: fair, never the same order, and the same again if asked for.</summary>
public class ListenTestTests
{
    [Fact]
    public void EveryOrderIsFair()
    {
        for (int seed = 0; seed < 500; seed++)
        {
            var rounds = new ListenTest(seed).Rounds;
            Assert.Equal(ListenTest.Count, rounds.Count);
            Assert.InRange(rounds.Count(r => r.Well), 2, 3);
            Assert.Contains(rounds, r => r.Well && r.Machine == "steam_pump");
            Assert.Contains(rounds, r => r.Well && r.Machine == "steam_engine");
            foreach (string fault in ListenTest.Answers.Where(a => a.Length > 0)) Assert.Contains(rounds, r => r.Condition == fault);
            foreach (int strength in ListenTest.Strengths) Assert.Contains(rounds, r => !r.Well && r.Strength == strength);
            Assert.All(rounds, r => Assert.Contains(r.Condition, ListenTest.Answers));
            Assert.DoesNotContain(rounds.Where(r => !r.Well).GroupBy(r => (r.Condition, r.Strength)), g => g.Count() > 1);
        }
    }

    [Fact]
    public void TheOrderDiffersFromRunToRunAndFollowsFromItsNumber()
    {
        static string Order(int seed) => string.Join(" ", new ListenTest(seed).Rounds.Select(r => $"{r.Machine}/{r.Condition}/{r.Strength}"));
        Assert.Equal(Order(7), Order(7));
        Assert.True(Enumerable.Range(0, 200).Select(Order).Distinct().Count() > 195);
        // No place in the order is always a healthy one, or ever safe from it.
        for (int i = 0; i < ListenTest.Count; i++)
            Assert.InRange(Enumerable.Range(0, 500).Count(s => new ListenTest(s).Rounds[i].Well), 90, 230);
    }

    [Fact]
    public void PracticeHasNoFaintFaultsAndOnlyOnesTheMachineCanHave()
    {
        for (int seed = 0; seed < 200; seed++)
        {
            var rounds = new ListenTest(seed, practice: true).Rounds;
            Assert.All(rounds, r => Assert.True(r.Well || r.Strength >= 450));
            Assert.All(rounds, r => Assert.True(ListenTest.CanBe(r.Machine, r.Condition)));
            Assert.DoesNotContain(rounds.Where(r => !r.Well).GroupBy(r => (r.Condition, r.Strength)), g => g.Count() > 1);
        }
    }

    [Fact]
    public void TheResultSaysWhatWasHeardAndHowToPlayTheSameAgain()
    {
        var test = new ListenTest(42);
        while (!test.Over) test.Answer(test.Rounds[test.Now].Condition, 2.5);
        test.Answer("knock", 1);
        Assert.StartsWith("8 of 8 right.", test.Summary());
        string report = test.Report(n => n.Length == 0 ? "Healthy" : n, new DateTime(2026, 12, 25));
        Assert.Contains("--seed=42", report);
        Assert.Equal(8, report.Split('\n').Count(l => l.Contains("right ") && l.Contains("2.5 s")));

        var worse = new ListenTest(42);
        while (!worse.Over) worse.Answer("", 4);
        Assert.StartsWith($"{worse.Rounds.Count(r => r.Well)} of 8 right.", worse.Summary());
        Assert.Contains("faint 0 of", worse.Summary());
    }

    [Fact]
    public void APumpThatDrawsAirRacesAndOneThatLaboursIsSlow()
    {
        static float Speed(string condition, int strength)
        {
            var pump = new ListenMachine("steam_pump");
            if (strength > 0) pump.Set(condition, strength);
            pump.Run(0.1);
            return pump.Speed;
        }
        Assert.InRange(Speed("", 0), 0.95f, 1.05f);
        Assert.InRange(Speed("draws_air", 300), 1.25f, 1.35f);
        Assert.InRange(Speed("draws_air", 1000), 1.9f, 2.1f);
        Assert.InRange(Speed("labours", 1000), 0.4f, 0.5f);
    }
}
