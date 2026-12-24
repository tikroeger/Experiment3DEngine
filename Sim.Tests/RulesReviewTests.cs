using Sim; using Sim.Rules; using Xunit.Abstractions;
namespace Sim.Tests;
/// <summary>The reviewer's cases for the rules toolkit: handlers that interfere, saves from inside handlers, bags, files without a rules block.</summary>
public class RulesReviewTests(ITestOutputHelper o)
{
    const long One = 1000;
    static World W() => new(MaterialTable.CreateDefault());
    static byte[] Saved(World w) => LoadFixTests.Saved(w);
    static void Load(World w, byte[] f) => LoadFixTests.Load(w, f);
    static void MustLoad(byte[] f) { var w = W(); _ = new RulesKit(w); Load(w, f); }

    [Fact] public void AFreshlyFilledBagIsRandom()
    {
        var firsts = new HashSet<string>(); var orders = new HashSet<string>();
        for (ulong seed = 0; seed < 50; seed++)
        {
            var bag = new RulesKit(W(), seed).Chance.CreateDeck("b", DrawOrder.Random).AddCopies("red", 0, 5).AddCopies("blue", 0, 5);
            string s = ""; while (bag.Draw() is { } p) s += p.Kind[0]; firsts.Add(s[..1]); orders.Add(s);
        }
       
        Assert.True(firsts.Count == 2, "every seed draws the same piece first: " + orders.First());
    }

    static RulesKit Dying(World w, Action<RulesKit, RuleOwner> onDepleted)
    {
        var kit = new RulesKit(w); var who = RuleOwner.Custom(1);
        kit.Stats.DefinePool(who, "health", 10 * One); kit.Stats.Define(who, "speed", 5 * One);
        kit.Effects.Define(new EffectDef { Name = "curse", Duration = Duration.Seconds(5), Modifiers = new[] { new EffectModifier("health", Modifier.Add(-10 * One)), new EffectModifier("speed", Modifier.Times(500)) } });
        kit.Stats.Depleted += _ => onDepleted(kit, who);
        return kit;
    }
    [Fact] public void AnEffectRemovedWhileBeingAppliedLeavesNothingBehind()
    {
        var w = W(); var kit = Dying(w, (k, who) => k.Effects.RemoveOwner(who)); var who = RuleOwner.Custom(1);
        kit.Effects.Apply(who, "curse");
        Assert.False(kit.Effects.Has(who, "curse"));
        kit.Advance(1000);
        long speed = kit.Stats.Get(who, "speed").Value; Exception? e = Record.Exception(() => MustLoad(Saved(w)));
       
        Assert.Equal(5 * One, speed); Assert.Null(e);
    }
    [Fact] public void SavingFromADepletedHandlerWhileApplyingLoads()
    {
        byte[]? f = null; var w = W(); var kit = Dying(w, (_, _) => f = Saved(w)); kit.Effects.Apply(RuleOwner.Custom(1), "curse"); MustLoad(f!);
    }
    [Fact] public void SavingFromTheLastPulseLoads()
    {
        var w = W(); var kit = new RulesKit(w); var who = RuleOwner.Game; var files = new List<byte[]>();
        kit.Effects.Define(new EffectDef { Name = "burn", Duration = Duration.Seconds(2), Period = Duration.Seconds(1) });
        kit.Effects.Ticked += _ => files.Add(Saved(w)); kit.Effects.Apply(who, "burn"); kit.Advance(200);
        Assert.Equal(2, files.Count); foreach (var f in files) MustLoad(f);
    }
    [Fact] public void SavingFromValueChangedLoads()
    {
        var w = W(); var kit = new RulesKit(w); var s = kit.Stats.DefinePool(RuleOwner.Game, "hp", 10 * One); byte[]? f = null;
        kit.Stats.ValueChanged += (_, _, _) => f = Saved(w); kit.Stats.SetBase(s, 4 * One); MustLoad(f!);
    }
    [Fact] public void AFileWithoutRulesGivesTheSameKitWhateverRanBefore()
    {
        var file = Saved(W()); // knows nothing of rules
        long[] After(int money) { var w = W(); var kit = new RulesKit(w); var s = kit.Stats.DefinePool(RuleOwner.Game, "money", 100 * One, start: money * One); kit.Advance(money); Load(w, file); return new[] { kit.Ticks, kit.Stats.Count, s.Current }; }
        var a = After(5); var b = After(70);
        Assert.Equal(a, b);
    }
    [Fact] public void AHandlerThatThrowsDoesNotBreakTheEffects()
    {
        var kit = new RulesKit(W()); kit.Effects.Define(new EffectDef { Name = "a", Duration = Duration.Ticks(1) }); bool once = true;
        kit.Effects.Expired += (_, _) => { if (once) { once = false; throw new Exception("game bug"); } };
        kit.Effects.Apply(RuleOwner.Game, "a"); Assert.ThrowsAny<Exception>(() => kit.Advance());
        for (int i = 0; i < 20; i++) { kit.Effects.Apply(RuleOwner.Game, "a"); kit.Advance(); }
        Assert.Empty(kit.Effects.Active);
    }

    [Theory] [InlineData(true)] [InlineData(false)] public void AnEffectThatRenewsItselfOnExpiryRunsOncePerTickOrTurn(bool turns)
    {
        var kit = new RulesKit(W()) { TurnBased = turns }; int n = 0;
        kit.Effects.Define(new EffectDef { Name = "a", Duration = turns ? Duration.Turns(1) : Duration.Ticks(1) });
        kit.Effects.Expired += (_, _) => { if (++n < 5000) kit.Effects.Apply(RuleOwner.Game, "a"); };
        kit.Effects.Apply(RuleOwner.Game, "a");
        if (turns) kit.Effects.EndRound(); else kit.Advance();
        Assert.Equal(1, n);
    }
    /// <summary>Random play with handlers that interfere; saves at random moments must load, save the same bytes again, and go on equally.</summary>
    [Theory] [InlineData(false)] [InlineData(true)] public void RandomPlay(bool handlers)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew(); int rounds = 0, saves = 0; var problems = new Dictionary<string, int>();
        for (int seed = 1; seed <= 3000; seed++, rounds++)
        {
            var w = W(); var kit = Make(w, seed, handlers); var rnd = new Random(seed);
            for (int i = 0; i < 60; i++)
            {
                try { Do(kit, rnd.Next(), rnd.Next()); } catch (InvalidOperationException) { }
                if (rnd.Next(12) != 0) continue;
                saves++; var file = Saved(w); var w2 = W(); var kit2 = Make(w2, 999, handlers);
                try
                {
                    Load(w2, file); if (!Saved(w2).SequenceEqual(file)) throw new Exception("saved again differs");
                    int s2 = rnd.Next(); var ra = new Random(s2); var rb = new Random(s2);
                    for (int k = 0; k < 15; k++) { int a = ra.Next(), b = ra.Next(); string? ea = null, eb = null; try { Do(kit, a, b); } catch (InvalidOperationException e) { ea = e.Message; } try { Do(kit2, a, b); } catch (InvalidOperationException e) { eb = e.Message; } if (ea != eb) throw new Exception("one refused, the other not"); }
                    if (!Saved(w2).SequenceEqual(Saved(w))) throw new Exception("continues differently");
                }
                catch (Exception e) { string m = e.Message; problems[m] = problems.GetValueOrDefault(m) + 1; break; }
            }
        }
       
        o.WriteLine($"random play, handlers {handlers}: {rounds} rounds, {saves} saves, {clock.Elapsed.TotalSeconds:F1} s; {string.Join(" | ", problems.Select(p => p.Value + "x " + p.Key))}");
        Assert.Empty(problems);
    }
    static RulesKit Make(World w, int seed, bool handlers)
    {
        var kit = new RulesKit(w, (ulong)seed);
        if (handlers)
        {
            int depth = 0; void Guard(Action a) { if (depth > 3) return; depth++; try { a(); } finally { depth--; } }
            kit.Stats.Depleted += s => Guard(() => { if (s.Base % 3 == 0) kit.Effects.RemoveOwner(s.Owner); else kit.Stats.Change(s, 3000); });
            kit.Stats.ThresholdCrossed += (s, l, up) => Guard(() => { if (!up && kit.Effects.Definition("e1") != null) kit.Effects.Apply(s.Owner, "e1"); });
            kit.Effects.Expired += (e, _) => Guard(() => { if (e.Id % 4 == 0 && kit.Effects.Definition("e2") is { Duration.Amount: not 1 }) kit.Effects.Apply(e.Owner, "e2"); });
        }
        return kit;
    }
    static void Do(RulesKit kit, int op, int arg)
    {
        var r = new Random(arg); var who = RuleOwner.Custom(r.Next(3)); string stat = "s" + r.Next(4), eff = "e" + r.Next(4);
        Modifier Mod() { var ops = new[] { Modifier.Set(r.Next(20) * One, r.Next(3)), Modifier.Add(r.Next(-15, 15) * One), Modifier.Increase(r.Next(-900, 900)), Modifier.Times(r.Next(2500)), Modifier.AtMost(r.Next(20) * One), Modifier.AtLeast(r.Next(8) * One) }; var m = ops[r.Next(6)]; return r.Next(4) == 0 ? m.OnRate() : m; }
        Duration Dur() => r.Next(3) switch { 0 => Duration.Ticks(r.Next(1, 300)), 1 => Duration.Turns(r.Next(1, 5)), _ => Duration.Permanent };
        EffectDef Def() => new() { Name = eff, Duration = Dur(), Stacking = (Stacking)r.Next(3), MaxStacks = r.Next(1, 5), Period = r.Next(2) == 0 ? null : Dur() is { Kind: not DurationKind.Permanent } d ? d : Duration.Ticks(9), TickStat = "s" + r.Next(4), TickAmount = r.Next(-4000, 3000), Modifiers = Enumerable.Range(0, r.Next(4)).Select(_ => new EffectModifier("s" + r.Next(4), Mod())).ToArray() };
        var s = kit.Stats.Find(who, stat); var deck = kit.Chance.FindDeck("d");
        switch (op % 20)
        {
            case 0: case 1: if (s == null) { if (r.Next(4) == 0) kit.Stats.Define(who, stat, r.Next(20) * One); else kit.Stats.AddThreshold(kit.Stats.DefinePool(who, stat, r.Next(1, 40) * One, null, 0, r.Next(-3000, 3000), (CapacityChange)r.Next(3)), 5 * One); } break;
            case 2: if (s != null) kit.Stats.AddModifier(s, "g" + r.Next(3), Mod()); break;
            case 3: kit.Stats.RemoveModifiers(who, "g" + r.Next(3)); break;
            case 4: if (s is { IsPool: true }) kit.Stats.Change(s, r.Next(-20, 20) * One); break;
            case 5: if (s != null) kit.Stats.SetBase(s, r.Next(30) * One); break;
            case 6: if (r.Next(3) == 0 && s != null) kit.Stats.Remove(s); break;
            case 7: if (kit.Effects.Definition(eff) == null) kit.Effects.Define(Def()); else if (r.Next(3) == 0) kit.Effects.Redefine(Def()); break;
            case 8: case 9: case 10: if (kit.Effects.Definition(eff) != null) kit.Effects.Apply(who, eff); break;
            case 11: kit.Effects.Remove(who, eff); break;
            case 12: kit.Effects.EndTurn(who); break;
            case 13: kit.Effects.EndRound(); break;
            case 14: kit.TurnBased = r.Next(2) == 0; break;
            case 15: deck ??= kit.Chance.CreateDeck("d", (DrawOrder)r.Next(2), (WhenEmpty)r.Next(2)); for (int i = 0; i < 4; i++) deck.Add("k" + i, i, (Pile)r.Next(3), (Place)r.Next(3)); break;
            case 16: if (deck != null) { deck.Draw(); deck.Peek(r.Next(4)); if (deck.DrawPile.Count > 0) deck.Discard(deck.DrawPile[r.Next(deck.DrawPile.Count)]); } break;
            case 17: if (deck is { Count: > 0 } && deck.Held.Count > 0) deck.Return(deck.Held[r.Next(deck.Held.Count)], (Place)r.Next(3)); if (r.Next(5) == 0) deck?.Shuffle(); break;
            default: kit.Advance(r.Next(1, 90)); break;
        }
    }

    [Fact] public void ABagFilledInAnyOrderDrawsEveryKindInEveryPlaceEquallyOften()
    {
        const int Seeds = 4000;
        var redAt = new int[10];
        for (ulong seed = 0; seed < Seeds; seed++)
        {
            var bag = new RulesKit(W(), seed).Chance.CreateDeck("b", DrawOrder.Random).AddCopies("red", 0, 5).AddCopies("blue", 0, 5);
            for (int place = 0; bag.Draw() is { } p; place++) if (p.Kind == "red") redAt[place]++;
        }
        Assert.Equal(5 * Seeds, redAt.Sum());
        Assert.All(redAt, n => Assert.InRange(n, Seeds / 2 - 160, Seeds / 2 + 160)); // five standard deviations

        // Pieces added later, returned or discarded and shuffled back in are no more predictable.
        var firsts = new Dictionary<string, int>();
        for (ulong seed = 0; seed < Seeds; seed++)
        {
            var bag = new RulesKit(W(), seed).Chance.CreateDeck("b", DrawOrder.Random);
            bag.AddCopies("a", 0, 2);
            var drawn = bag.Draw()!;
            bag.Add("b"); bag.Add("b");
            bag.Return(drawn);
            bag.Discard(bag.Draw()!);
            bag.ShuffleDiscardsIn();
            string first = bag.Draw()!.Kind;
            firsts[first] = firsts.GetValueOrDefault(first) + 1;
        }
        Assert.InRange(firsts["a"], Seeds / 2 - 160, Seeds / 2 + 160);

        // Only an explicit "on top" is known to come next.
        var rigged = new RulesKit(W(), 1).Chance.CreateDeck("b", DrawOrder.Random).AddCopies("x", 0, 20);
        var top = rigged.Add("top", 0, place: Place.Top);
        Assert.Same(top, rigged.Draw());
    }

    [Fact] public void RedefiningAnEffectWhileAHandlerRemovesItLeavesNothingBehind()
    {
        var w = W(); var kit = Dying(w, (k, who) => k.Effects.RemoveOwner(who)); var who = RuleOwner.Custom(1);
        kit.Effects.Define(new EffectDef { Name = "mild", Modifiers = new[] { new EffectModifier("speed", Modifier.Add(-One)) } });
        kit.Effects.Apply(who, "mild");
        // The new definition empties health first and touches speed second; the handler removes the effect in between.
        kit.Effects.Redefine(new EffectDef { Name = "mild", Modifiers = new[] { new EffectModifier("health", Modifier.AtMost(0)), new EffectModifier("speed", Modifier.Times(500)) } });
        Assert.False(kit.Effects.Has(who, "mild"));
        Assert.Equal(5 * One, kit.Stats.Get(who, "speed").Value);
        Assert.Equal(10 * One, kit.Stats.Get(who, "health").Value);
        Assert.Empty(kit.Stats.Get(who, "speed").Modifiers);
        MustLoad(Saved(w));
    }

    [Fact] public void HandlersSeeTheWholeChangeAndTheNumbersOfTheMoment()
    {
        var kit = new RulesKit(W()); var who = RuleOwner.Game; var log = new List<string>();
        var hp = kit.Stats.DefinePool(who, "hp", 10 * One); var speed = kit.Stats.Define(who, "speed", 4 * One);
        kit.Effects.Define(new EffectDef { Name = "frost", Modifiers = new[] { new EffectModifier("hp", Modifier.Add(-4 * One)), new EffectModifier("speed", Modifier.Times(500)) } });
        kit.Stats.ValueChanged += (s, old, now) => log.Add($"{s.Name} {old}>{now}; hp {hp.Current}/{hp.Value} speed {speed.Value} frost {kit.Effects.Has(who, "frost")}");
        kit.Effects.Applied += (e, _) => log.Add("applied");
        kit.Effects.Apply(who, "frost");
        Assert.Equal(new[] { "hp 10000>6000; hp 6000/6000 speed 2000 frost True", "speed 4000>2000; hp 6000/6000 speed 2000 frost True", "applied" }, log);
    }

    [Fact] public void HandlersThatSetEachOtherOffForEverAreStoppedAndTheKitStaysSound()
    {
        var w = W(); var kit = new RulesKit(w); var who = RuleOwner.Game; int rounds = 0;
        kit.Stats.DefinePool(who, "hp", 10 * One, onCapacityChange: CapacityChange.Shift);
        kit.Effects.Define(new EffectDef { Name = "doom", Modifiers = new[] { new EffectModifier("hp", Modifier.AtMost(0)) } });
        kit.Stats.Depleted += _ => { rounds++; kit.Effects.Remove(who, "doom"); };   // cured as soon as it bites
        kit.Effects.Expired += (_, _) => kit.Effects.Apply(who, "doom");             // and back as soon as it is cured
        var e = Assert.Throws<InvalidOperationException>(() => kit.Effects.Apply(who, "doom"));
        Assert.Contains("setting each other off", e.Message);
        Assert.InRange(rounds, 10, RulesKit.MaxCascade);
        MustLoad(Saved(w));
        kit.Advance(10); // and it goes on
    }

    [Fact] public void AfterAFileWithoutRulesTheGameDefinesItsStatsAgain()
    {
        var file = Saved(W());
        var w = W(); var kit = new RulesKit(w, seed: 4);
        var money = kit.Stats.DefinePool(RuleOwner.Game, "money", 100 * One, start: 30 * One);
        kit.Effects.Define(new EffectDef { Name = "x", Duration = Duration.Seconds(1) }); kit.Effects.Apply(RuleOwner.Game, "x");
        var deck = kit.Chance.CreateDeck("d").AddCopies("c", 0, 3); long first = kit.Chance.Stream("s").Next(1000);
        Load(w, file);
        Assert.False(money.Exists); Assert.False(deck.Exists);
        Assert.Equal((0, 0, 0, 0, 0L), (kit.Stats.Count, kit.Effects.Active.Count, kit.Effects.Definitions.Count, kit.Chance.Decks.Count, kit.Ticks));
        Assert.Equal(1, kit.Loads);
        var again = kit.Stats.DefinePool(RuleOwner.Game, "money", 100 * One, start: 30 * One); // as for a new game
        Assert.NotSame(money, again);
        Assert.Equal(first, kit.Chance.Stream("s").Next(1000)); // streams start over from the kit's seed
        Assert.Equal(Saved(w), Saved(Fresh()));
        World Fresh() { var f = W(); var k = new RulesKit(f, seed: 4); k.Stats.DefinePool(RuleOwner.Game, "money", 100 * One, start: 30 * One); k.Chance.Stream("s").Next(1000); return f; }
    }
}
