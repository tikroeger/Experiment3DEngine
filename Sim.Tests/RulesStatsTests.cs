using Sim;
using Sim.Rules;

namespace Sim.Tests;

/// <summary>Stats of the rules toolkit: values, modifiers in their fixed order, pools, rates, events.</summary>
public class RulesStatsTests
{
    private const long One = Fixed.One;
    private static readonly RuleOwner Hero = RuleOwner.Agent(0);

    internal static RulesKit Kit(ulong seed = 1) => new(new World(MaterialTable.CreateDefault()), seed);

    [Fact]
    public void FixedPointHelpersAreExact()
    {
        Assert.Equal(4500, Fixed.Mul(3 * One, 1500));
        Assert.Equal(-1, Fixed.Mul(-1, 500)); // rounds down, not towards zero
        Assert.Equal(333, Fixed.Ratio(1, 3));
        Assert.Equal(-334, Fixed.Ratio(-1, 3));
        Assert.Equal(-2, Fixed.Whole(-1500));
        Assert.Equal("4.5", Fixed.Format(4500));
        Assert.Equal("-0.25", Fixed.Format(-250));
        Assert.Equal("12", Fixed.Format(12000));
    }

    [Fact]
    public void ModifiersApplyInTheDocumentedOrderWhateverOrderTheyWereAddedIn()
    {
        // Set 10, +2 +3 = 15, +50 % +20 % = ×1.7 = 25.5, ×0.5 ×0.5 = 6.375, at most 6, at least 6.2 → 6.2
        Modifier[] mods =
        {
            Modifier.Times(500), Modifier.AtLeast(6200), Modifier.Add(2 * One), Modifier.Increase(500), Modifier.Set(10 * One),
            Modifier.AtMost(6 * One), Modifier.Add(3 * One), Modifier.Times(500), Modifier.Increase(200),
        };
        long? expected = null;
        for (int rotation = 0; rotation < mods.Length; rotation++)
        {
            var kit = Kit();
            var s = kit.Stats.Define(Hero, "x", 4 * One);
            for (int i = 0; i < mods.Length; i++) kit.Stats.AddModifier(s, "m" + i, mods[(i + rotation) % mods.Length]);
            expected ??= s.Value;
            Assert.Equal(expected, s.Value);
        }
        Assert.Equal(6200, expected);

        var k2 = Kit();
        var plain = k2.Stats.Define(Hero, "x", 4 * One);
        foreach (var m in mods.Where(m => m.Op is not (ModOp.AtMost or ModOp.AtLeast))) k2.Stats.AddModifier(plain, "m", m);
        Assert.Equal(6375, plain.Value);
        k2.Stats.AddModifier(plain, "cap", Modifier.AtMost(6 * One));
        Assert.Equal(6000, plain.Value);
    }

    [Fact]
    public void OfSeveralSetsTheHighestPriorityCountsAndTheNewestAmongEquals()
    {
        var kit = Kit();
        var s = kit.Stats.Define(Hero, "x", 1 * One);
        var low = kit.Stats.AddModifier(s, "low", Modifier.Set(5 * One, priority: 1));
        var high = kit.Stats.AddModifier(s, "high", Modifier.Set(7 * One, priority: 2));
        kit.Stats.AddModifier(s, "low2", Modifier.Set(6 * One, priority: 1));
        Assert.Equal(7 * One, s.Value);
        kit.Stats.RemoveModifier(s, high);
        Assert.Equal(6 * One, s.Value); // the newer of the two with priority 1
        kit.Stats.RemoveModifiers(s, "low2");
        Assert.Equal(5 * One, s.Value);
        kit.Stats.RemoveModifier(s, low);
        Assert.Equal(1 * One, s.Value);
    }

    [Fact]
    public void HardLimitsBeatEveryModifierAndIncreaseNeverGoesBelowZeroTimes()
    {
        var kit = Kit();
        var s = kit.Stats.Define(Hero, "x", 5 * One, min: 1 * One, max: 9 * One);
        kit.Stats.AddModifier(s, "a", Modifier.Add(100 * One));
        Assert.Equal(9 * One, s.Value);
        kit.Stats.AddModifier(s, "b", Modifier.Increase(-5000));
        Assert.Equal(1 * One, s.Value); // ×0, then the hard minimum
        Assert.Throws<ArgumentException>(() => kit.Stats.AddModifier(s, "c", Modifier.Times(-1)));
        Assert.Throws<InvalidOperationException>(() => kit.Stats.AddModifier(s, "c", Modifier.Add(1).OnRate()));
    }

    [Fact]
    public void ExplainListsEveryStepForAUi()
    {
        var kit = Kit();
        var s = kit.Stats.Define(Hero, "x", 4 * One);
        kit.Stats.AddModifier(s, "ring", Modifier.Add(2 * One));
        kit.Stats.AddModifier(s, "rage", Modifier.Times(1500));
        kit.Stats.AddModifier(s, "curse", Modifier.AtMost(8 * One));
        var lines = kit.Stats.Explain(s);
        Assert.Equal(new[] { "base", "ring", "rage", "curse" }, lines.Select(l => l.Source));
        Assert.Equal(new long[] { 4000, 6000, 9000, 8000 }, lines.Select(l => l.After));
        Assert.True(lines[3].Counted);
        Assert.Equal(s.Value, lines[^1].After);
    }

    [Theory]
    [InlineData(CapacityChange.Keep, 60, 60)]
    [InlineData(CapacityChange.Shift, 100, 60)]
    [InlineData(CapacityChange.Scale, 84, 60)]
    public void WhatAPoolHoldsWhenItsCapacityRisesAndFallsFollowsItsRule(CapacityChange rule, int afterRise, int afterFall)
    {
        var kit = Kit();
        var energy = kit.Stats.DefinePool(Hero, "energy", 100 * One, start: 60 * One, onCapacityChange: rule);
        var flask = kit.Stats.AddModifier(energy, "flask", Modifier.Add(40 * One));
        Assert.Equal(140 * One, energy.Value);
        Assert.Equal(afterRise * One, energy.Current);
        kit.Stats.RemoveModifier(energy, flask);
        Assert.Equal(100 * One, energy.Value);
        Assert.Equal(afterFall * One, energy.Current);

        // Whatever the rule, the content never stays above a capacity that fell.
        kit.Stats.Set(energy, 100 * One);
        kit.Stats.AddModifier(energy, "wound", Modifier.Add(-70 * One));
        Assert.Equal(30 * One, energy.Value);
        Assert.Equal(30 * One, energy.Current);
    }

    [Fact]
    public void RatesAreExactOverTimeWithTheRemainderCarried()
    {
        var kit = Kit();
        var a = kit.Stats.DefinePool(Hero, "a", 1000 * One, start: 0, ratePerSecond: 1); // a thousandth a second
        var b = kit.Stats.DefinePool(Hero, "b", 1000 * One, start: 500 * One, ratePerSecond: -7);
        kit.Advance(59);
        Assert.Equal(0, a.Current);
        kit.Advance(1);
        Assert.Equal(1, a.Current);
        kit.Advance(60 * 60 - 60);
        Assert.Equal(60, a.Current);
        Assert.Equal(500 * One - 7 * 60, b.Current);
    }

    [Fact]
    public void APoolStopsAtItsLimitsAndNothingBuildsUpAgainstThem()
    {
        var kit = Kit();
        var p = kit.Stats.DefinePool(Hero, "p", 10, start: 9, ratePerSecond: 30);
        kit.Advance(600);
        Assert.Equal(10, p.Current);
        kit.Stats.SetBaseRate(p, -30);
        kit.Advance(1);
        Assert.Equal(10, p.Current); // half a unit is not yet a unit: no credit was saved up at the top
        kit.Advance(1);
        Assert.Equal(9, p.Current);
        Assert.Equal(-9, kit.Stats.Change(p, -500)); // reports what really happened
        Assert.Equal(0, p.Current);
    }

    [Fact]
    public void EventsTellOfChangesDepletionRefillAndThresholds()
    {
        var kit = Kit();
        var log = new List<string>();
        kit.Stats.Changed += (s, old, now) => log.Add($"{s.Name} {old}>{now}");
        kit.Stats.Depleted += s => log.Add($"{s.Name} depleted");
        kit.Stats.Restored += s => log.Add($"{s.Name} restored");
        kit.Stats.Filled += s => log.Add($"{s.Name} filled");
        kit.Stats.ThresholdCrossed += (s, level, rising) => log.Add($"{s.Name} {(rising ? "up" : "down")} {level}");
        kit.Stats.ValueChanged += (s, old, now) => log.Add($"{s.Name} value {old}>{now}");

        var hp = kit.Stats.DefinePool(Hero, "hp", 10, start: 10);
        kit.Stats.AddThreshold(hp, 7);
        kit.Stats.AddThreshold(hp, 3);
        kit.Stats.AddThreshold(hp, 3); // twice is once
        kit.Stats.Change(hp, -8);
        kit.Stats.Change(hp, -5);
        kit.Stats.Change(hp, 1);
        kit.Stats.Change(hp, 2);
        kit.Stats.Change(hp, 100);
        kit.Stats.AddModifier(hp, "armour", Modifier.Add(5));
        Assert.Equal(new[]
        {
            "hp 10>2", "hp down 7", "hp down 3",
            "hp 2>0", "hp depleted",
            "hp 0>1", "hp restored",
            "hp 1>3", "hp up 3", // reaching a level counts as rising to it
            "hp 3>10", "hp up 7", "hp filled",
            "hp value 10>15",
        }, log);
    }

    [Fact]
    public void SpendingIsAllOrNothingAndACostIsAStatWithItsOwnModifiers()
    {
        var kit = Kit();
        var mana = kit.Stats.DefinePool(Hero, "mana", 10 * One);
        var cost = kit.Stats.Define(Hero, "spell cost", 4 * One);
        Assert.True(kit.Stats.TrySpend(mana, cost));
        kit.Stats.AddModifier(cost, "heavy armour", Modifier.Times(1750));
        Assert.Equal(7 * One, cost.Value);
        Assert.False(kit.Stats.TrySpend(mana, cost));
        Assert.Equal(6 * One, mana.Current);
        Assert.True(kit.Stats.TrySpend(mana, 6 * One));
        Assert.True(mana.IsEmpty);
        Assert.False(kit.Stats.TrySpend(mana, -1));
    }

    [Fact]
    public void StatsBelongToOwnersAndCanBeRemoved()
    {
        var kit = Kit();
        kit.Stats.Define(Hero, "x", 1);
        kit.Stats.Define(RuleOwner.Game, "x", 2);
        kit.Stats.Define(RuleOwner.Entity(0), "x", 3);
        Assert.Throws<InvalidOperationException>(() => kit.Stats.Define(Hero, "x", 1));
        Assert.Equal(2, kit.Stats.Get(RuleOwner.Game, "x").Value);
        var gone = kit.Stats.Get(Hero, "x");
        kit.Stats.RemoveOwner(Hero);
        Assert.False(gone.Exists);
        Assert.Null(kit.Stats.Find(Hero, "x"));
        Assert.Equal(2, kit.Stats.Count);
        Assert.Throws<InvalidOperationException>(() => kit.Stats.SetBase(gone, 5));
    }

    [Fact]
    public void AHandlerMayRemoveAndDefineStatsWhileTheClockRuns()
    {
        var kit = Kit();
        var fuse = kit.Stats.DefinePool(Hero, "fuse", 60, ratePerSecond: -60);
        var other = kit.Stats.DefinePool(Hero, "other", 600, start: 0, ratePerSecond: 60);
        kit.Stats.Depleted += s =>
        {
            kit.Stats.Remove(s);
            kit.Stats.DefinePool(Hero, "smoke", 600, start: 0, ratePerSecond: 60);
        };
        kit.Advance(120);
        Assert.Equal(new[] { "other", "smoke" }, kit.Stats.All.Select(s => s.Name));
        Assert.Equal(120, other.Current);
        Assert.Equal(60, kit.Stats.Get(Hero, "smoke").Current); // the handler ran when tick 60 was complete; 61 to 120
        Assert.False(fuse.Exists);
    }
}
