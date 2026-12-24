using Sim;
using Sim.Rules;

namespace Sim.Tests;

/// <summary>Timed effects: durations in seconds and in turns, in both time modes; stacking; pulses.</summary>
public class RulesEffectsTests
{
    private const long One = Fixed.One;
    private static readonly RuleOwner Hero = RuleOwner.Agent(0);

    private static RulesKit Kit() => RulesStatsTests.Kit();

    private static Simulation Flat()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(11, 0, 11), w.Materials.Id("stone"));
        return new Simulation(w);
    }

    [Fact]
    public void AnEffectCarriesItsModifiersForItsDurationAndThenTakesThemAway()
    {
        var kit = Kit();
        var speed = kit.Stats.Define(Hero, "speed", 3 * One);
        var log = new List<string>();
        kit.Effects.Applied += (e, outcome) => log.Add($"{e.Name} {outcome}");
        kit.Effects.Expired += (e, reason) => log.Add($"{e.Name} {reason} speed {speed.Value}");
        kit.Effects.Define(new EffectDef
        {
            Name = "haste", Duration = Duration.Seconds(3),
            Modifiers = new[] { new EffectModifier("speed", Modifier.Times(2000)), new EffectModifier("no such stat", Modifier.Add(1)) },
        });

        var haste = kit.Effects.Apply(Hero, "haste");
        Assert.Equal(6 * One, speed.Value);
        Assert.Equal("haste", speed.Modifiers[0].Source);
        kit.Advance(179);
        Assert.True(haste.Active);
        Assert.Equal(1, haste.Remaining);
        kit.Advance(1);
        Assert.False(haste.Active);
        Assert.Equal(3 * One, speed.Value);
        Assert.Empty(kit.Effects.Active);
        Assert.Equal(new[] { "haste New", "haste TimedOut speed 3000" }, log);
    }

    [Fact]
    public void RefreshStackAndIgnoreDoWhatTheirNamesSay()
    {
        var kit = Kit();
        var armour = kit.Stats.Define(Hero, "armour", 10 * One);
        EffectDef Def(string name, Stacking rule, Modifier m) => kit.Effects.Define(new EffectDef
        {
            Name = name, Duration = Duration.Seconds(10), Stacking = rule, MaxStacks = 3, Modifiers = new[] { new EffectModifier("armour", m) },
        });
        Def("refresh", Stacking.Refresh, Modifier.Add(-1 * One));
        Def("stack", Stacking.Stack, Modifier.Add(-2 * One));
        Def("ignore", Stacking.Ignore, Modifier.Add(-4 * One));

        foreach (string name in new[] { "refresh", "stack", "ignore" }) kit.Effects.Apply(Hero, name);
        Assert.Equal(3 * One, armour.Value);
        kit.Advance(300);

        kit.Effects.Apply(Hero, "refresh", out var a);
        kit.Effects.Apply(Hero, "stack", out var b);
        kit.Effects.Apply(Hero, "ignore", out var c);
        Assert.Equal((ApplyOutcome.Refreshed, ApplyOutcome.Stacked, ApplyOutcome.Ignored), (a, b, c));
        Assert.Equal(1 * One, armour.Value); // 10 − 1 − 2×2 − 4
        Assert.Equal(600, kit.Effects.Find(Hero, "refresh")!.Remaining);
        Assert.Equal(600, kit.Effects.Find(Hero, "stack")!.Remaining);
        Assert.Equal(300, kit.Effects.Find(Hero, "ignore")!.Remaining);

        kit.Effects.Apply(Hero, "stack");
        kit.Effects.Apply(Hero, "stack", out var full);
        Assert.Equal(ApplyOutcome.Refreshed, full); // at the most stacks it only refreshes
        Assert.Equal(3, kit.Effects.Find(Hero, "stack")!.Stacks);
        Assert.Equal(-1 * One, armour.Value);

        kit.Advance(300);
        Assert.False(kit.Effects.Has(Hero, "ignore"));
        Assert.Equal(3 * One, armour.Value);
        kit.Advance(300);
        Assert.Equal(10 * One, armour.Value);
    }

    [Fact]
    public void MultiplyCompoundsPerStack()
    {
        var kit = Kit();
        var aim = kit.Stats.Define(Hero, "aim", 1000 * One);
        kit.Effects.Define(new EffectDef
        {
            Name = "dizzy", Stacking = Stacking.Stack, MaxStacks = 5, Modifiers = new[] { new EffectModifier("aim", Modifier.Times(900)) },
        });
        for (int i = 0; i < 3; i++) kit.Effects.Apply(Hero, "dizzy");
        Assert.Equal(729 * One, aim.Value);
        Assert.True(kit.Effects.Remove(Hero, "dizzy"));
        Assert.Equal(1000 * One, aim.Value);
    }

    [Fact]
    public void APulseChangesAPoolPerStackAndComesBeforeTheExpiryOnTheSameTick()
    {
        var kit = Kit();
        var hp = kit.Stats.DefinePool(Hero, "hp", 100 * One);
        var log = new List<string>();
        kit.Effects.Ticked += e => log.Add($"tick {kit.Ticks} hp {Fixed.Format(hp.Current)}");
        kit.Effects.Expired += (e, _) => log.Add($"over {kit.Ticks}");
        kit.Effects.Define(new EffectDef
        {
            Name = "burning", Duration = Duration.Seconds(3), Period = Duration.Seconds(1), Stacking = Stacking.Stack, MaxStacks = 2,
            TickStat = "hp", TickAmount = -5 * One,
        });
        kit.Effects.Apply(Hero, "burning");
        kit.Advance(90);
        kit.Effects.Apply(Hero, "burning"); // a second stack, and three seconds from now
        kit.Advance(600);
        Assert.Equal(new[] { "tick 60 hp 95", "tick 120 hp 85", "tick 180 hp 75", "tick 240 hp 65", "over 270" }, log);
    }

    [Fact]
    public void InRealTimeADurationInTurnsUsesTheStandInLengthOfATurn()
    {
        var kit = Kit();
        kit.TurnTicks = 90;
        kit.Effects.Define(new EffectDef { Name = "stunned", Duration = Duration.Turns(2) });
        var e = kit.Effects.Apply(Hero, "stunned");
        kit.Advance(179);
        Assert.True(e.Active);
        kit.Advance(1);
        Assert.False(e.Active);
    }

    [Fact]
    public void WithTurnsOfTheGamesOwnTheClockLeavesTurnDurationsAlone()
    {
        var kit = Kit();
        kit.TurnBased = true;
        var hp = kit.Stats.DefinePool(RuleOwner.Game, "boiler", 100, start: 50);
        kit.Effects.Define(new EffectDef { Name = "stunned", Duration = Duration.Turns(2) });
        kit.Effects.Define(new EffectDef { Name = "leak", Period = Duration.Turns(1), TickStat = "boiler", TickAmount = -10 });
        var hero = kit.Effects.Apply(Hero, "stunned");
        var other = kit.Effects.Apply(RuleOwner.Agent(1), "stunned");
        kit.Effects.Apply(RuleOwner.Game, "leak");
        kit.Advance(10_000);
        Assert.True(hero.Active);
        kit.Effects.EndTurn(Hero);
        kit.Effects.EndTurn(Hero);
        Assert.False(hero.Active);
        Assert.Equal(2, other.Remaining); // somebody else's turns do not count
        Assert.Equal(50, hp.Current);
        kit.Effects.EndRound(); // the game's own effects count rounds
        kit.Effects.EndRound();
        Assert.Equal(30, hp.Current);
        Assert.Equal(2, other.Remaining);
    }

    [Fact]
    public void OnASimulationSecondsRunOnlyWhileTimeAdvancesAndTurnsFollowTheTurnOrder()
    {
        var sim = Flat();
        var kit = new RulesKit(sim, seed: 5);
        Assert.Contains("rules", sim.SystemsIn(StepPhase.AfterAgents));
        var ann = sim.Spawn("ann", new(2, 1, 2));
        var bob = sim.Spawn("bob", new(6, 1, 6));
        var stamina = kit.Stats.DefinePool(RuleOwner.Of(ann), "stamina", 100 * One, start: 0, ratePerSecond: 1 * One);
        kit.Effects.Define(new EffectDef { Name = "chill", Duration = Duration.Seconds(20) });
        kit.Effects.Define(new EffectDef { Name = "dazed", Duration = Duration.Turns(2) });
        kit.Effects.Define(new EffectDef { Name = "omen", Duration = Duration.Turns(2) });

        for (int i = 0; i < 60; i++) sim.Step();
        Assert.Equal(1 * One, stamina.Current);
        Assert.Equal(60, kit.Ticks);

        sim.EnterTurnMode();
        var chill = kit.Effects.Apply(RuleOwner.Of(ann), "chill");
        var dazed = kit.Effects.Apply(RuleOwner.Of(ann), "dazed");
        var bobDazed = kit.Effects.Apply(RuleOwner.Of(bob), "dazed");
        var omen = kit.Effects.Apply(RuleOwner.Game, "omen");

        // Thinking: a thousand idle ticks change nothing at all.
        for (int i = 0; i < 1000; i++) sim.Step();
        Assert.Equal(60, kit.Ticks);
        Assert.Equal(1 * One, stamina.Current);
        Assert.Equal(1200, chill.Remaining);
        Assert.Equal(2, dazed.Remaining);

        // Acting: the clock runs for exactly as long as the walk takes.
        Assert.True(sim.OrderMove(ann, new(4, 1, 2)));
        int acted = 0;
        while (sim.ActionInProgress) { sim.Step(); acted++; }
        Assert.True(acted > 10);
        Assert.Equal(60 + acted, kit.Ticks);
        Assert.Equal(1200 - acted, chill.Remaining);
        Assert.Equal(2, dazed.Remaining);

        sim.EndTurn(); // ann's first turn ends
        Assert.Equal(1, dazed.Remaining);
        Assert.Equal(2, bobDazed.Remaining);
        Assert.Equal(2, omen.Remaining);
        sim.EndTurn(); // bob's; the round ends with it
        Assert.Equal(1, dazed.Remaining);
        Assert.Equal(1, bobDazed.Remaining);
        Assert.Equal(1, omen.Remaining);
        sim.EndTurn(); // ann's second
        Assert.False(dazed.Active);
        Assert.True(bobDazed.Active);
        sim.EndTurn();
        Assert.False(bobDazed.Active);
        Assert.False(omen.Active);
        Assert.True(chill.Active); // seconds do not care about turns
        // Two rounds ended; the world settled for a second after each, and that time counts.
        Assert.Equal(1200 - acted - 2 * sim.RoundSettleSteps * Simulation.MaterialInterval, chill.Remaining);
    }

    [Fact]
    public void TheRulesClockIsTheSimulationsTimeThroughRealTimeTurnsAndSettling()
    {
        var sim = Flat();
        var kit = new RulesKit(sim);
        var ann = sim.Spawn("ann", new(2, 1, 2));
        var bob = sim.Spawn("bob", new(6, 1, 6));
        var sand = kit.Stats.DefinePool(RuleOwner.Game, "sand", 1_000_000, start: 0, ratePerSecond: 60); // one a tick
        for (int i = 0; i < 100; i++) sim.Step();
        Assert.Equal(sim.Time, kit.Ticks);

        sim.EnterTurnMode();
        for (int round = 0; round < 4; round++)
        {
            for (int i = 0; i < 77; i++) sim.Step(); // thinking
            Assert.True(sim.OrderMove(ann, new(round % 2 == 0 ? 4 : 2, 1, 2)));
            while (sim.ActionInProgress) sim.Step();
            Assert.Equal(sim.Time, kit.Ticks);
            sim.EndTurn();
            Assert.True(sim.OrderMove(bob, new(6, 1, round % 2 == 0 ? 8 : 6)));
            while (sim.ActionInProgress) sim.Step();
            sim.EndTurn(); // the round ends and the world settles
            Assert.Equal(sim.Time, kit.Ticks);
        }
        sim.LeaveTurnMode();
        for (int i = 0; i < 100; i++) sim.Step();
        Assert.Equal(sim.Time, kit.Ticks);
        Assert.Equal(sim.Time, sand.Current);
        Assert.True(sim.Time > 200 + 4 * sim.RoundSettleSteps * Simulation.MaterialInterval);
        // Steps count the thinking and not the settling; time counts the settling and not the thinking.
        Assert.Equal(sim.Time - 4 * sim.RoundSettleSteps * Simulation.MaterialInterval + 4 * 77, sim.Tick);
    }

    [Fact]
    public void AStatDefinedLaterStillGetsTheEffectsModifiersAndRedefiningUpdatesEffectsInPlace()
    {
        var kit = Kit();
        kit.Effects.Define(new EffectDef { Name = "wet", Duration = Duration.Seconds(10), Modifiers = new[] { new EffectModifier("warmth", Modifier.Add(-2 * One)) } });
        var wet = kit.Effects.Apply(Hero, "wet");
        var warmth = kit.Stats.Define(Hero, "warmth", 5 * One);
        Assert.Equal(3 * One, warmth.Value);

        // The same definition again is fine; a different one must be asked for by name.
        kit.Effects.Define(new EffectDef { Name = "wet", Duration = Duration.Seconds(10), Modifiers = new[] { new EffectModifier("warmth", Modifier.Add(-2 * One)) } });
        var harsher = new EffectDef { Name = "wet", Duration = Duration.Seconds(4), Modifiers = new[] { new EffectModifier("warmth", Modifier.Add(-3 * One)) } };
        Assert.Throws<InvalidOperationException>(() => kit.Effects.Define(harsher));
        kit.Effects.Redefine(harsher);
        Assert.Equal(2 * One, warmth.Value);
        Assert.Equal(240, wet.Remaining);
        kit.Advance(240);
        Assert.Equal(5 * One, warmth.Value);
    }

    [Fact]
    public void ATimedModifierNeedsNoDefinitionByHand()
    {
        var kit = Kit();
        var sight = kit.Stats.Define(Hero, "sight", 10 * One);
        kit.Effects.ApplyModifier(Hero, "flare", "sight", Modifier.Add(5 * One), Duration.Seconds(1));
        Assert.Equal(15 * One, sight.Value);
        kit.Advance(30);
        kit.Effects.ApplyModifier(Hero, "flare", "sight", Modifier.Add(5 * One), Duration.Seconds(1)); // refreshes
        kit.Advance(59);
        Assert.Equal(15 * One, sight.Value);
        kit.Advance(1);
        Assert.Equal(10 * One, sight.Value);
    }

    [Fact]
    public void AHandlerMayApplyAndRemoveEffectsWhileTheyAreBeingCounted()
    {
        var kit = Kit();
        kit.Effects.Define(new EffectDef { Name = "fuse", Duration = Duration.Ticks(5) });
        kit.Effects.Define(new EffectDef { Name = "fire", Duration = Duration.Ticks(5) });
        kit.Effects.Define(new EffectDef { Name = "bystander", Duration = Duration.Ticks(50) });
        kit.Effects.Apply(Hero, "fuse");
        kit.Effects.Apply(Hero, "bystander");
        kit.Effects.Expired += (e, _) =>
        {
            if (e.Name != "fuse") return;
            kit.Effects.Remove(Hero, "bystander");
            kit.Effects.Apply(Hero, "fire");
        };
        kit.Advance(5);
        Assert.Equal(new[] { "fire" }, kit.Effects.Active.Select(e => e.Name));
        kit.Advance(5);
        Assert.Empty(kit.Effects.Active);
    }
}
