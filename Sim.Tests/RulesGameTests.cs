using Sim;
using Sim.Rules;

namespace Sim.Tests;

/// <summary>
/// The toolkit put to the uses the games have for it, without touching the games: the snow
/// game's energy, a heist's alert meter, an investigation's skill test. The numbers are the
/// games' own where they have any.
/// </summary>
public class RulesGameTests
{
    private const long One = Fixed.One;

    private static Simulation Yard(bool snow)
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), w.Materials.Id("stone"));
        if (snow)
            for (int x = 4; x <= 12; x++)
            for (int z = 4; z <= 12; z++)
                w.SetFill(new(x, 1, z), w.Materials.Id("snow"), 250);
        return new Simulation(w);
    }

    // ---- (a) snow shovelling: energy per scoop, thermos, wet snow, boots, two ways of resting ----

    /// <summary>What the snow game keeps by hand, as data on the toolkit.</summary>
    private sealed class SnowRules
    {
        public readonly RulesKit Kit;
        public readonly RuleOwner Dad;
        public readonly Stat Energy, ScoopCost, Wade;
        public const long BreathLimit = 20 * One;

        public SnowRules(Simulation sim, Agent dad)
        {
            Kit = new RulesKit(sim, seed: 1);
            Dad = RuleOwner.Of(dad);
            Energy = Kit.Stats.DefinePool(Dad, "energy", 100 * One);
            ScoopCost = Kit.Stats.Define(Dad, "scoop cost", 4 * One, min: 0);
            Wade = Kit.Stats.Define(Dad, "wade", 0);
            // Thaw weather: wet snow is one and a half times as heavy.
            Kit.Effects.Define(new EffectDef { Name = "wet snow", Modifiers = new[] { new EffectModifier("scoop cost", Modifier.Times(1500)) } });
            // Two ways of getting energy back. Each SETS the rate, so together they do not add up: the better one counts.
            Kit.Effects.Define(new EffectDef { Name = "resting indoors", Modifiers = new[] { new EffectModifier("energy", Modifier.Set(1200, priority: 2).OnRate()) } });
            Kit.Effects.Define(new EffectDef { Name = "catching breath", Modifiers = new[] { new EffectModifier("energy", Modifier.Set(400, priority: 1).OnRate()) } });
            // Catching breath only helps up to a point.
            Kit.Stats.AddThreshold(Energy, BreathLimit);
            Kit.Stats.ThresholdCrossed += (stat, level, rising) =>
            {
                if (stat == Energy && rising && level == BreathLimit) Kit.Effects.Remove(Dad, "catching breath");
            };
            sim.Scooped += (agent, _) =>
            {
                Assert.True(Kit.Stats.TrySpend(Energy, ScoopCost));
                agent.CanWork = Kit.Stats.CanSpend(Energy, ScoopCost.Value);
            };
        }
    }

    [Fact]
    public void Snow_EveryScoopCostsEnergyUntilDadCanDoNoMore()
    {
        var sim = Yard(snow: true);
        var dad = sim.Spawn("dad", new(3, 1, 8));
        var rules = new SnowRules(sim, dad);
        int scoops = 0;
        sim.Scooped += (_, _) => scoops++;

        for (int tick = 0; tick < 60 * 120 && dad.CanWork; tick++)
        {
            if (!dad.Shovelling && !dad.Moving)
                for (int x = 4; x <= 12 && !sim.OrderShovel(dad, new(x, 1, 8)); x++) { }
            sim.Step();
        }
        Assert.Equal(25, scoops); // 100 energy at 4 a scoop, as in the game
        Assert.Equal(0, rules.Energy.Current);
        Assert.False(dad.CanWork);
    }

    [Fact]
    public void Snow_WetSnowMakesAScoopCostOneAndAHalfTimesAsMuchExactly()
    {
        var sim = Yard(snow: false);
        var rules = new SnowRules(sim, sim.Spawn("dad", new(3, 1, 8)));
        rules.Kit.Effects.Apply(RuleOwner.Game, "wet snow"); // on the wrong owner: changes nothing for Dad
        Assert.Equal(4 * One, rules.ScoopCost.Value);
        rules.Kit.Effects.Apply(rules.Dad, "wet snow");
        Assert.Equal(6 * One, rules.ScoopCost.Value);

        int scoops = 0;
        while (rules.Kit.Stats.TrySpend(rules.Energy, rules.ScoopCost)) scoops++;
        Assert.Equal(16, scoops); // 16 × 6 = 96
        Assert.Equal(4 * One, rules.Energy.Current); // not enough for a seventeenth

        // A lighter shovel takes a quarter off; the factors multiply: 4 × 1.5 × 0.75 = 4.5.
        rules.Kit.Stats.AddModifier(rules.ScoopCost, "light shovel", Modifier.Times(750));
        Assert.Equal(4500, rules.ScoopCost.Value);
        Assert.Equal(new[] { "base", "wet snow", "light shovel" }, rules.Kit.Stats.Explain(rules.ScoopCost).Select(l => l.Source));
        rules.Kit.Effects.Remove(rules.Dad, "wet snow");
        Assert.Equal(3 * One, rules.ScoopCost.Value);
    }

    [Fact]
    public void Snow_AThermosRaisesTheMostEnergyWithoutFillingItAndBootsAreAModifierToo()
    {
        var sim = Yard(snow: false);
        var dad = sim.Spawn("dad", new(3, 1, 8));
        var rules = new SnowRules(sim, dad);
        rules.Kit.Stats.Set(rules.Energy, 70 * One);

        // The game's thermos levels: 100, 140, 180.
        var thermos = rules.Kit.Stats.AddModifier(rules.Energy, "thermos", Modifier.Add(40 * One));
        Assert.Equal(140 * One, rules.Energy.Value);
        Assert.Equal(70 * One, rules.Energy.Current); // a bigger thermos is not a fuller one (the pool's rule is Keep)
        rules.Kit.Stats.RemoveModifier(rules.Energy, thermos);
        rules.Kit.Stats.AddModifier(rules.Energy, "thermos", Modifier.Add(80 * One));
        Assert.Equal(180 * One, rules.Energy.Value);

        // A new morning: full. Then the thermos is lost: what no longer fits is gone.
        rules.Kit.Stats.Set(rules.Energy, rules.Energy.Value);
        Assert.Equal(1, rules.Kit.Stats.RemoveModifiers(rules.Dad, "thermos"));
        Assert.Equal(100 * One, rules.Energy.Current);

        // Boots: the wade bonus in 1/255 of a cell, level 1 and 2 of the game.
        rules.Kit.Stats.ValueChanged += (stat, _, now) =>
        {
            if (stat == rules.Wade) dad.WadeBonus = (int)now;
        };
        var boots = rules.Kit.Stats.AddModifier(rules.Wade, "boots", Modifier.Add(40));
        Assert.Equal(40, dad.WadeBonus);
        rules.Kit.Stats.RemoveModifier(rules.Wade, boots);
        rules.Kit.Stats.AddModifier(rules.Wade, "boots", Modifier.Add(75));
        Assert.Equal(75, dad.WadeBonus);
    }

    [Fact]
    public void Snow_RestingIndoorsAndCatchingBreathRestoreAtTheirOwnRatesAndNeverAddUp()
    {
        var sim = Yard(snow: false);
        var rules = new SnowRules(sim, sim.Spawn("dad", new(3, 1, 8)));
        var (kit, energy) = (rules.Kit, rules.Energy);
        void Seconds(int s) { for (int i = 0; i < s * 60; i++) sim.Step(); }

        kit.Stats.Set(energy, 0);
        Seconds(5);
        Assert.Equal(0, energy.Current); // nothing comes back while working

        kit.Effects.Apply(rules.Dad, "catching breath");
        Assert.Equal(400, energy.Rate);
        Seconds(10);
        Assert.Equal(4 * One, energy.Current);

        kit.Effects.Apply(rules.Dad, "resting indoors"); // stepping inside while still out of breath
        Assert.Equal(1200, energy.Rate); // the better one, not 1600
        Seconds(10);
        Assert.Equal(16 * One, energy.Current);

        kit.Effects.Remove(rules.Dad, "resting indoors"); // back outside
        Assert.Equal(400, energy.Rate);
        Seconds(60);
        Assert.Equal(SnowRules.BreathLimit, energy.Current); // breath only gets him to 20
        Assert.False(kit.Effects.Has(rules.Dad, "catching breath"));
        Assert.Equal(0, energy.Rate);

        kit.Effects.Apply(rules.Dad, "resting indoors");
        Seconds(200);
        Assert.Equal(100 * One, energy.Current); // rest fills him up
        Assert.True(energy.IsFull);
    }

    // ---- (b) a heist's alert meter ----

    [Fact]
    public void Heist_AnAlertMeterRisesWithEventsDecaysWhenQuietAndTriggersAtItsThresholds()
    {
        var sim = Yard(snow: false);
        var thief = sim.Spawn("thief", new(2, 1, 2));
        var kit = new RulesKit(sim);
        var alert = kit.Stats.DefinePool(RuleOwner.Game, "alert", 100 * One, start: 0, ratePerSecond: -500); // decays by half a point a second
        kit.Stats.AddThreshold(alert, 50 * One);
        // While a guard is on somebody's heels the meter does not decay.
        kit.Effects.Define(new EffectDef { Name = "guards alert", Modifiers = new[] { new EffectModifier("alert", Modifier.Set(0, priority: 1).OnRate()) } });

        var log = new List<string>();
        bool lockdown = false;
        long peak = 0;
        kit.Stats.Changed += (s, _, now) => peak = Math.Max(peak, now);
        kit.Stats.ThresholdCrossed += (s, level, rising) => log.Add(rising ? "guards on edge" : "guards relax");
        kit.Stats.Filled += s => { lockdown = true; log.Add("lockdown"); };
        const long Suspicion = 8 * One, Detection = 35 * One, Noise = 4 * One;
        void Seconds(int s) { for (int i = 0; i < s * 60; i++) sim.Step(); }

        kit.Stats.Change(alert, Suspicion);
        kit.Stats.Change(alert, Noise);
        Seconds(4);
        Assert.Equal(10 * One, alert.Current);

        kit.Stats.Change(alert, Detection);
        kit.Stats.Change(alert, Suspicion);
        Assert.Equal(53 * One, alert.Current);
        kit.Effects.Apply(RuleOwner.Game, "guards alert");
        Seconds(30);
        Assert.Equal(53 * One, alert.Current); // held up while the chase is on
        kit.Effects.Remove(RuleOwner.Game, "guards alert");
        Seconds(10);
        Assert.Equal(48 * One, alert.Current);
        Assert.Equal(new[] { "guards on edge", "guards relax" }, log);

        // Turn-based: the meter only decays while somebody acts, however long the player thinks.
        sim.EnterTurnMode();
        Seconds(100);
        Assert.Equal(48 * One, alert.Current);
        Assert.True(sim.OrderMove(thief, new(5, 1, 2)));
        int acted = 0;
        while (sim.ActionInProgress) { sim.Step(); acted++; }
        Assert.Equal(48 * One - acted * 500 / 60, alert.Current);
        sim.LeaveTurnMode();

        kit.Stats.Change(alert, Detection);
        Assert.False(lockdown);
        kit.Stats.Change(alert, Detection);
        Assert.True(lockdown);
        Assert.Equal(100 * One, alert.Current);
        Assert.Equal(100 * One, peak);
        Assert.Equal(new[] { "guards on edge", "guards relax", "guards on edge", "lockdown" }, log);
    }

    // ---- (c) an investigation: a skill test against a bag of tokens, and a penalty for two turns ----

    [Fact]
    public void Investigation_ASkillTestDrawsATokenAndAFailureLeavesAPenaltyForTwoTurns()
    {
        var sim = Yard(snow: false);
        var ada = sim.Spawn("ada", new(2, 1, 2));
        sim.Spawn("ben", new(6, 1, 6));
        var kit = new RulesKit(sim, seed: 2026);
        var who = RuleOwner.Of(ada);

        // Whole numbers here: a point is a point.
        var lore = kit.Stats.Define(who, "lore", 3);
        var nerve = kit.Stats.DefinePool(who, "nerve", 5);
        kit.Effects.Define(new EffectDef
        {
            Name = "shaken", Duration = Duration.Turns(2), Stacking = Stacking.Refresh,
            Modifiers = new[] { new EffectModifier("lore", Modifier.Add(-1)) },
        });
        var bag = kit.Chance.CreateDeck("tokens", DrawOrder.Random);
        bag.AddCopies("steady", 1, 1).AddCopies("blank", 0, 2).AddCopies("slip", -1, 3).AddCopies("dread", -2, 2);
        bag.Add("collapse").Set(Check.ForceProperty, -1); // fails whatever the numbers say
        Assert.Equal(9, bag.DrawPile.Count);

        CheckResult Test(int difficulty, bool lantern)
        {
            var check = kit.Check(who, "lore").Against(difficulty);
            if (lantern) check.With("lantern", 1);
            var result = check.Draw(bag).Resolve();
            if (!result.Success)
            {
                kit.Stats.Change(nerve, -1);
                kit.Effects.Apply(who, "shaken");
            }
            bag.Return(result.Drawn!); // the token goes back into the bag
            return result;
        }

        sim.EnterTurnMode();
        Assert.Same(ada, sim.ActiveAgent);

        // The outcome can be shown piece by piece. (Rigged for the test: this token comes next.)
        DeckPiece Rig(string kind)
        {
            var piece = bag.DrawPile.First(p => p.Kind == kind);
            Assert.True(bag.Return(piece, Place.Top));
            return piece;
        }
        var known = Rig("dread");
        var first = Test(difficulty: 3, lantern: true);
        Assert.Same(known, first.Drawn);
        Assert.Equal((3, 1, -2, 2, -1, false), (first.SkillValue, first.Modifiers[0].Amount, first.DrawValue, first.Total, first.Margin, first.Success));
        Assert.Equal(4, nerve.Current);
        Assert.Equal(2, lore.Value);
        Assert.Equal(9, bag.DrawPile.Count);

        // While shaken, the penalty shows up in the next test's breakdown, with its source.
        Rig("steady");
        var second = Test(difficulty: 3, lantern: false);
        Assert.Equal(new[] { "base", "shaken" }, second.SkillLines.Select(l => l.Source));
        Assert.Equal((2, 1, 3, true), (second.SkillValue, second.DrawValue, second.Total, second.Success));

        // Two turns: this one and Ada's next. Ben's turn in between does not count, nor does thinking time.
        for (int i = 0; i < 500; i++) sim.Step();
        sim.EndTurn();
        Assert.Equal(2, lore.Value);
        sim.EndTurn(); // Ben
        Assert.Equal(2, lore.Value);
        Assert.Same(ada, sim.ActiveAgent);
        Assert.Equal(2, sim.Round);
        sim.EndTurn(); // Ada's second turn ends
        Assert.Equal(3, lore.Value);
        Assert.False(kit.Effects.Has(who, "shaken"));

        // The collapse token fails even a test that the numbers pass.
        Rig("collapse");
        var third = Test(difficulty: 1, lantern: true);
        Assert.Equal((CheckForce.Failure, false, 4), (third.Forced, third.Success, third.Total));
        Assert.Equal(3, nerve.Current);

        // And left to chance, the bag behaves like its contents: 1 pass in 9 at difficulty 4 without help.
        kit.Effects.Remove(who, "shaken");
        int passes = 0;
        for (int i = 0; i < 9000; i++)
        {
            var r = kit.Check(who, "lore").Against(4).Draw(bag).Resolve();
            if (r.Success) passes++;
            bag.Return(r.Drawn!);
        }
        Assert.InRange(passes, 850, 1150);
    }
}
