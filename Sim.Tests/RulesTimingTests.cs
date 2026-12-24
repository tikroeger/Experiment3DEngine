using System.Diagnostics;
using Sim;
using Sim.Rules;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>What the rules toolkit costs per tick.</summary>
[Collection("Timing")]
public class RulesTimingTests(ITestOutputHelper output)
{
    private const long One = Fixed.One;

    /// <summary>10 000 pools that all gain or lose every tick, a fifth of them under an effect's modifiers, 500 pulsing effects.</summary>
    private static RulesKit Crowd()
    {
        var kit = new RulesKit(new World(MaterialTable.CreateDefault()), seed: 3);
        kit.Effects.Define(new EffectDef
        {
            Name = "drip", Period = Duration.Ticks(7), TickStat = "pool", TickAmount = 1500,
            Modifiers = new[] { new EffectModifier("pool", Modifier.Add(5 * One)), new EffectModifier("pool", Modifier.Increase(250).OnRate()) },
        });
        for (int i = 0; i < 10_000; i++)
        {
            var owner = RuleOwner.Entity(i);
            // Rates that never let a pool rest for long: up to the top, then the handler below turns them round.
            var pool = kit.Stats.DefinePool(owner, "pool", (50 + i % 50) * One, start: (i % 40) * One, ratePerSecond: 2 * One + i % 1000);
            kit.Stats.AddThreshold(pool, 25 * One);
            if (i % 5 == 0) kit.Stats.AddModifier(pool, "gadget", Modifier.Times(1100));
            if (i % 20 == 0) kit.Effects.Apply(owner, "drip");
        }
        return kit;
    }

    [Fact]
    public void TenThousandStatsStepWithinTwoMillisecondsATick()
    {
        var kit = Crowd();
        long changed = 0;
        kit.Stats.Changed += (_, _, _) => changed++;
        kit.Stats.Filled += s => kit.Stats.SetBaseRate(s, -s.BaseRate);
        kit.Stats.Depleted += s => kit.Stats.SetBaseRate(s, -s.BaseRate);
        kit.Advance(600); // warm up

        // Many short runs and the best of them: other tests run at the same time, and a short
        // window is far more likely to get through undisturbed than a long one.
        const int Ticks = 60;
        double best = double.MaxValue;
        for (int round = 0; round < 100; round++)
        {
            long from = Stopwatch.GetTimestamp();
            kit.Advance(Ticks);
            best = Math.Min(best, (Stopwatch.GetTimestamp() - from) * 1000.0 / Stopwatch.Frequency / Ticks);
        }
        output.WriteLine($"10 000 pools, 500 effects: {best:F4} ms per tick (best of 100 runs of {Ticks}); {changed} changes in all");
        Assert.True(changed > 1_000_000, "the pools are not actually moving");
        // Stated budget: 2 ms per tick (an eighth of a 60 Hz tick) for 10 000 pools that every one change every
        // tick and report it, in a debug build with other tests running. Measured: about 1 ms debug.
        Assert.True(best < 2.0, $"{best:F3} ms per tick");
    }

    [Fact]
    public void ASteadyStateTickAllocatesNothing()
    {
        var kit = Crowd();
        var counts = new long[4];
        kit.Stats.Changed += (_, _, _) => counts[0]++;
        kit.Stats.ThresholdCrossed += (_, _, _) => counts[1]++;
        kit.Effects.Ticked += _ => counts[2]++;
        kit.Stats.Filled += s => { counts[3]++; kit.Stats.SetBaseRate(s, -s.BaseRate); };
        kit.Stats.Depleted += s => { counts[3]++; kit.Stats.SetBaseRate(s, -s.BaseRate); };
        kit.Advance(2000); // warm up: everything jitted, every list at its size

        Array.Clear(counts);
        long before = GC.GetAllocatedBytesForCurrentThread();
        kit.Advance(3000);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        output.WriteLine($"3000 ticks: {counts[0]} changes, {counts[1]} thresholds, {counts[2]} pulses, {counts[3]} turn-rounds, {allocated} bytes");
        Assert.Equal(0, allocated);
        Assert.True(counts[0] > 100_000 && counts[1] > 1000 && counts[2] > 100_000 && counts[3] > 1000, "not everything was exercised");
    }

    [Fact]
    public void AKitOnASimulationAllocatesNothingPerStepEither()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(7, 0, 7), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var kit = new RulesKit(sim);
        var hero = RuleOwner.Of(sim.Spawn("hero", new(2, 1, 2)));
        var hp = kit.Stats.DefinePool(hero, "hp", 100 * One, start: 0, ratePerSecond: 3 * One);
        kit.Effects.Define(new EffectDef { Name = "bleed", Period = Duration.Seconds(1), TickStat = "hp", TickAmount = -2 * One });
        kit.Effects.Apply(hero, "bleed");
        for (int i = 0; i < 600; i++) sim.Step();

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 600; i++) sim.Step();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(20 * One, hp.Current); // 3 − 2 a second for 20 seconds
    }
}
