using System.Text;
using Sim;
using Sim.Rules;

namespace Sim.Tests;

/// <summary>The rules block: a save continues exactly, and a damaged block changes nothing.</summary>
public class RulesSaveTests
{
    private const long One = Fixed.One;
    private static readonly RuleOwner Hero = RuleOwner.Agent(0), Foe = RuleOwner.Agent(1);

    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    private static Simulation Flat()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(7, 0, 7), w.Materials.Id("stone"));
        return new Simulation(w);
    }

    /// <summary>What a game does once, at the start of a new game.</summary>
    private static void NewGame(RulesKit kit)
    {
        var s = kit.Stats;
        s.DefinePool(Hero, "hp", 40 * One, ratePerSecond: 250, onCapacityChange: CapacityChange.Shift);
        s.DefinePool(Hero, "heat", 100 * One, start: 20 * One, floor: -10 * One, ratePerSecond: -333, onCapacityChange: CapacityChange.Scale);
        s.DefinePool(Foe, "hp", 30 * One);
        s.DefinePool(RuleOwner.Game, "alert", 100 * One, start: 0, ratePerSecond: -700);
        s.Define(Hero, "aim", 5 * One, min: 0, max: 9 * One);
        s.Define(RuleOwner.Entity(4), "pressure", 12 * One);
        s.AddThreshold(s.Get(Hero, "hp"), 10 * One);
        s.AddThreshold(s.Get(Hero, "hp"), 25 * One);
        s.AddThreshold(s.Get(RuleOwner.Game, "alert"), 50 * One);
        s.AddModifier(s.Get(Hero, "aim"), "scope", Modifier.Add(1500));
        DefineEffects(kit);
        var deck = kit.Chance.CreateDeck("events", whenEmpty: WhenEmpty.ShuffleDiscards);
        for (int i = 0; i < 12; i++) deck.Add("event", i).Set("cost", i % 3);
        deck.Shuffle();
        var bag = kit.Chance.CreateDeck("bag", DrawOrder.Random);
        bag.AddCopies("plus", 1, 3).AddCopies("minus", -1, 4).Add("skull", -3).Set(Check.ForceProperty, -1);
    }

    /// <summary>What a game does at every start, new or loaded: its effect definitions.</summary>
    private static void DefineEffects(RulesKit kit)
    {
        var e = kit.Effects;
        e.Define(new EffectDef
        {
            Name = "poison", Duration = Duration.Seconds(7), Period = Duration.Milliseconds(700), Stacking = Stacking.Stack, MaxStacks = 4,
            TickStat = "hp", TickAmount = -1300, Modifiers = new[] { new EffectModifier("aim", Modifier.Times(900)) },
        });
        e.Define(new EffectDef
        {
            Name = "fever", Duration = Duration.Turns(3), Period = Duration.Turns(1), TickStat = "heat", TickAmount = 4 * One,
            Modifiers = new[] { new EffectModifier("hp", Modifier.Add(-6 * One)), new EffectModifier("heat", Modifier.Set(900, 2).OnRate()) },
        });
        e.Define(new EffectDef { Name = "shield", Duration = Duration.Seconds(4), Stacking = Stacking.Ignore, Modifiers = new[] { new EffectModifier("hp", Modifier.Increase(500)) } });
        e.Define(new EffectDef { Name = "alarm", Stacking = Stacking.Refresh, Modifiers = new[] { new EffectModifier("alert", Modifier.Set(0, 1).OnRate()) } });
    }

    private static void Subscribe(RulesKit kit, List<string> log)
    {
        kit.Stats.Changed += (s, old, now) => { if (s.Name != "alert") log.Add($"{kit.Ticks} {s.Owner} {s.Name} {old}>{now}"); };
        kit.Stats.ThresholdCrossed += (s, level, up) => log.Add($"{kit.Ticks} {s.Name} {(up ? "up" : "down")} {level}");
        kit.Stats.Depleted += s => log.Add($"{kit.Ticks} {s.Name} empty");
        kit.Stats.Filled += s => log.Add($"{kit.Ticks} {s.Name} full");
        kit.Effects.Applied += (e, o) => log.Add($"{kit.Ticks} {e.Owner} {e.Name} {o} x{e.Stacks}");
        kit.Effects.Expired += (e, r) => log.Add($"{kit.Ticks} {e.Owner} {e.Name} {r}");
        kit.Effects.Ticked += e => log.Add($"{kit.Ticks} {e.Name} pulse");
    }

    /// <summary>The game's moves, decided by the clock and by its own dice; everything is looked up by name.</summary>
    private static void Play(RulesKit kit, long tick, List<string> log)
    {
        var s = kit.Stats;
        var dice = kit.Chance.Stream("play");
        if (tick % 37 == 0)
        {
            string effect = new[] { "poison", "fever", "shield", "alarm", "poison" }[dice.Next(5)];
            kit.Effects.Apply(dice.Chance(2, 3) ? Hero : Foe, effect);
        }
        if (tick % 53 == 0) s.Change(s.Get(RuleOwner.Game, "alert"), dice.Roll("2d6") * One);
        if (tick % 211 == 0) kit.Effects.Remove(RuleOwner.Game, "alarm");
        if (tick % 173 == 0) kit.Effects.Apply(RuleOwner.Game, "alarm");
        if (tick % 97 == 0) s.Change(s.Get(Foe, "hp"), -kit.Chance.Stream("combat").Roll("1d8") * One);
        if (tick % 61 == 0)
        {
            var deck = kit.Chance.Deck("events");
            var card = deck.Draw()!;
            log.Add($"{tick} drew {card.Value}");
            if (deck.Held.Count > 3) deck.Discard(deck.Held[0]);
            if (card.Get("cost") == 0) deck.Return(card, Place.Random);
            if (card.Value == 7) deck.Add("extra", 100 + tick, place: Place.Bottom);
        }
        if (tick % 89 == 0)
        {
            var bag = kit.Chance.Deck("bag");
            log.Add($"{tick} sees {string.Join(",", bag.Peek(2).Select(p => p.Kind))}");
            var check = kit.Check(Hero, "aim").Against(5 * One).With("wind", -500).Draw(bag, One).Resolve();
            log.Add($"{tick} check {check.Total} {check.Success} {check.Drawn!.Kind}");
            if (check.Drawn.Kind == "skull") bag.Discard(check.Drawn);
            else bag.Return(check.Drawn);
            if (bag.DrawPile.Count < 4) bag.ShuffleDiscardsIn();
        }
        if (tick % 131 == 0)
        {
            var aim = s.Get(Hero, "aim");
            if (s.RemoveModifiers(aim, "scope") == 0) s.AddModifier(aim, "scope", Modifier.Add(1500));
        }
        if (tick % 150 == 0) kit.Effects.EndTurn(Hero); // this game has turns of its own on top of real time
    }

    private static void Run(Simulation sim, RulesKit kit, long from, long to, List<string> log)
    {
        for (long tick = from; tick < to; tick++)
        {
            Play(kit, tick, log);
            sim.Step();
        }
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(100, 500)]
    [InlineData(333, 1000)]
    [InlineData(1000, 777)]
    [InlineData(2222, 3000)]
    public void NStepsSaveLoadMStepsIsNPlusMSteps(int before, int after)
    {
        var straight = Flat();
        var straightKit = new RulesKit(straight, seed: 99);
        NewGame(straightKit);
        var straightLog = new List<string>();
        Run(straight, straightKit, 0, before, new List<string>());
        Subscribe(straightKit, straightLog);
        Run(straight, straightKit, before, before + after, straightLog);

        var first = Flat();
        var firstKit = new RulesKit(first, seed: 99);
        NewGame(firstKit);
        Run(first, firstKit, 0, before, new List<string>());
        byte[] save = Saved(first.World);

        // A fresh program: another seed, nothing defined but what a game defines at every start.
        var resumed = Flat();
        var resumedKit = new RulesKit(resumed, seed: 12345);
        DefineEffects(resumedKit);
        var resumedLog = new List<string>();
        Subscribe(resumedKit, resumedLog);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(save));
        Assert.Equal(save, Saved(resumed.World)); // nothing lost or reordered by loading
        DefineEffects(resumedKit); // and again after the load: the same definitions are accepted
        Run(resumed, resumedKit, before, before + after, resumedLog);

        Assert.Equal(straightLog, resumedLog);
        Assert.Equal(Saved(straight.World), Saved(resumed.World));
        Assert.Equal(straightKit.Ticks, resumedKit.Ticks);
        if (before >= 333)
        {
            // The save really was mid-effect and mid-deck.
            Assert.NotEmpty(firstKit.Effects.Active);
            Assert.NotEmpty(firstKit.Chance.Deck("events").Held);
            Assert.Contains(firstKit.Stats.All, s => s.Modifiers.Any(m => m.EffectId != 0));
        }
    }

    [Fact]
    public void TwoRunsOfTheSameGameAreIdentical()
    {
        byte[] Once()
        {
            var sim = Flat();
            var kit = new RulesKit(sim, seed: 5);
            NewGame(kit);
            Run(sim, kit, 0, 3000, new List<string>());
            return Saved(sim.World);
        }
        Assert.Equal(Once(), Once());
    }

    [Fact]
    public void ABlockLoadedBeforeTheKitExistsIsDeliveredWhenItIsMade()
    {
        var first = Flat();
        var firstKit = new RulesKit(first, seed: 99);
        NewGame(firstKit);
        Run(first, firstKit, 0, 700, new List<string>());
        byte[] save = Saved(first.World);

        var world = new World(MaterialTable.CreateDefault());
        WorldSerializer.LoadInto(world, new MemoryStream(save));
        Assert.Equal(save, Saved(world));
        var sim = new Simulation(world);
        var kit = new RulesKit(sim);
        Assert.Equal(700, kit.Ticks);
        Assert.Equal(save, Saved(world));
        Run(first, firstKit, 700, 1500, new List<string>());
        Run(sim, kit, 700, 1500, new List<string>());
        Assert.Equal(Saved(first.World), Saved(world));
    }

    [Fact]
    public void WhatAGameHoldsStaysValidAcrossALoadWhereTheSaveHasIt()
    {
        var sim = Flat();
        var kit = new RulesKit(sim, seed: 99);
        NewGame(kit);
        var hp = kit.Stats.Get(Hero, "hp");
        var stream = kit.Chance.Stream("play");
        var deck = kit.Chance.Deck("events");
        Run(sim, kit, 0, 400, new List<string>());
        byte[] save = Saved(sim.World);
        long hpThen = hp.Current, drawsThen = stream.Draws;
        int heldThen = deck.Held.Count;

        Run(sim, kit, 400, 900, new List<string>());
        var later = kit.Stats.Define(Hero, "made after the save", 1);
        var lateDeck = kit.Chance.CreateDeck("late");
        var effect = kit.Effects.Apply(Hero, "shield");
        var card = deck.DrawPile[0];
        WorldSerializer.LoadInto(sim.World, new MemoryStream(save));

        Assert.Equal(1, kit.Loads);
        Assert.Same(hp, kit.Stats.Get(Hero, "hp"));
        Assert.Equal(hpThen, hp.Current);
        Assert.Same(stream, kit.Chance.Stream("play"));
        Assert.Equal(drawsThen, stream.Draws);
        Assert.Same(deck, kit.Chance.Deck("events"));
        Assert.Equal(heldThen, deck.Held.Count);
        Assert.False(later.Exists);
        Assert.False(lateDeck.Exists);
        Assert.False(effect.Active);
        Assert.False(card.InDeck);
        Assert.Equal(save, Saved(sim.World));
    }

    [Fact]
    public void AKitSteppedByHandSavesItsTurnsToo()
    {
        static void Script(RulesKit kit, int from, int to)
        {
            for (int i = from; i < to; i++)
            {
                if (i == 3) kit.Effects.Apply(Hero, "fever");
                if (i == 5) kit.Effects.Apply(RuleOwner.Game, "fever");
                kit.Advance(7);
                if (i % 2 == 0) kit.Effects.EndTurn(Hero);
                if (i % 5 == 4) kit.Effects.EndRound();
            }
        }
        RulesKit Start(out World world)
        {
            world = new World(MaterialTable.CreateDefault());
            var kit = new RulesKit(world, seed: 8) { TurnBased = true, TurnTicks = 45 };
            NewGame(kit);
            kit.Stats.DefinePool(RuleOwner.Game, "heat", 50 * One, start: 0);
            return kit;
        }
        var straight = Start(out var straightWorld);
        Script(straight, 0, 22);

        var first = Start(out var firstWorld);
        Script(first, 0, 6);
        Assert.Equal(2, first.Effects.Active.Count);
        var world = new World(MaterialTable.CreateDefault());
        var resumed = new RulesKit(world);
        WorldSerializer.LoadInto(world, new MemoryStream(Saved(firstWorld)));
        Assert.True(resumed.TurnBased);
        Assert.Equal(45, resumed.TurnTicks);
        Script(resumed, 6, 22);
        Assert.Equal(Saved(straightWorld), Saved(world));
        Assert.Empty(resumed.Effects.Active);
    }

    [Fact]
    public void ASaveInTheMiddleOfATurnBasedRoundContinuesExactly()
    {
        // Part 0: into turn-based mode, a two-turn penalty, half a walk. Part 1: the rest of the walk and three turns.
        static void Part(Simulation sim, RulesKit kit, int part)
        {
            var ann = RuleOwner.Agent(0);
            if (part == 0)
            {
                for (int i = 0; i < 90; i++) sim.Step();
                sim.EnterTurnMode();
                kit.Effects.Apply(ann, "fever");
                kit.Effects.Apply(ann, "poison");
                kit.Effects.Apply(RuleOwner.Game, "fever");
                Assert.True(sim.OrderMove(sim.Agents[0], new(5, 1, 2)));
                for (int i = 0; i < 25; i++) sim.Step();
                Assert.True(sim.ActionInProgress);
                return;
            }
            for (int i = 0; i < 400; i++) sim.Step(); // the walk ends; the rest is thinking
            for (int turn = 0; turn < 5; turn++)
            {
                sim.EndTurn();
                for (int i = 0; i < 30; i++) sim.Step();
            }
            sim.LeaveTurnMode();
            for (int i = 0; i < 200; i++) sim.Step();
        }
        (Simulation, RulesKit) Start(bool newGame)
        {
            var sim = Flat();
            var kit = new RulesKit(sim, seed: newGame ? 99UL : 1UL);
            if (!newGame) return (sim, kit);
            sim.Spawn("ann", new(2, 1, 2));
            sim.Spawn("bob", new(6, 1, 6));
            NewGame(kit);
            kit.Stats.DefinePool(RuleOwner.Game, "heat", 50 * One, start: 0);
            return (sim, kit);
        }

        var (straight, straightKit) = Start(newGame: true);
        Part(straight, straightKit, 0);
        Part(straight, straightKit, 1);

        var (first, firstKit) = Start(newGame: true);
        Part(first, firstKit, 0);
        var (resumed, resumedKit) = Start(newGame: false);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(Saved(first.World)));
        Assert.Equal(TimeMode.TurnBased, resumed.Mode);
        Assert.True(resumedKit.TurnBased);
        Assert.Equal(3, resumedKit.Effects.Active.Count);
        Part(resumed, resumedKit, 1);

        Assert.Equal(Saved(straight.World), Saved(resumed.World));
        Assert.Equal(straightKit.Ticks, resumedKit.Ticks);
        Assert.False(resumedKit.Effects.Has(RuleOwner.Agent(0), "fever")); // two of Ann's turns ended
        Assert.False(resumedKit.Effects.Has(RuleOwner.Game, "fever")); // two rounds, and one stand-in turn back in real time
    }

    [Fact]
    public void ASaveTakenInsideAnyEventHandlerLoadsAndSavesTheSameBytesAgain()
    {
        var sim = Flat();
        var kit = new RulesKit(sim, seed: 99);
        NewGame(kit);
        var seen = new Dictionary<string, int>();
        void Autosave(string from)
        {
            seen[from] = seen.GetValueOrDefault(from) + 1;
            if (seen[from] > 40) return; // enough of each kind
            byte[] file = Saved(sim.World);
            var world = new World(MaterialTable.CreateDefault());
            var other = new RulesKit(world);
            WorldSerializer.LoadInto(world, new MemoryStream(file));
            Assert.Equal(RulesBlock(sim.World), RulesBlock(world));
            other.Advance(5); // and it runs
        }
        kit.Stats.Changed += (_, _, _) => Autosave("Changed");
        kit.Stats.ValueChanged += (_, _, _) => Autosave("ValueChanged");
        kit.Stats.Depleted += _ => Autosave("Depleted");
        kit.Stats.Restored += _ => Autosave("Restored");
        kit.Stats.Filled += _ => Autosave("Filled");
        kit.Stats.ThresholdCrossed += (_, _, _) => Autosave("ThresholdCrossed");
        kit.Effects.Applied += (_, _) => Autosave("Applied");
        kit.Effects.Expired += (_, _) => Autosave("Expired");
        kit.Effects.Ticked += _ => Autosave("Ticked");
        foreach (var deck in kit.Chance.Decks)
        {
            deck.Drawn += (_, _) => Autosave("Drawn");
            deck.Reshuffled += _ => Autosave("Reshuffled");
        }
        Run(sim, kit, 0, 6000, new List<string>());
        // Things the script does not do by itself: a capacity falling under the content, an effect on its last pulse.
        var hp = kit.Stats.Get(Foe, "hp");
        kit.Stats.Set(hp, hp.Value);
        kit.Stats.SetBase(hp, 2 * One);
        kit.Stats.Change(hp, -5 * One);
        kit.Stats.Change(hp, 1);
        kit.Effects.Remove(Hero, "poison");
        kit.Effects.Apply(Hero, "poison");
        kit.Advance(7 * 60);
        var events = kit.Chance.Deck("events"); // run it dry twice, so that a draw shuffles the discards back in
        for (int i = 0; i < 2 * events.Count + 2; i++) events.Discard(events.Draw()!);
        Assert.Equal("Applied Changed Depleted Drawn Expired Filled Reshuffled Restored ThresholdCrossed Ticked ValueChanged", string.Join(" ", seen.Keys.Order()));
        Assert.All(seen, kind => Assert.True(kind.Value >= 1, kind.Key));
    }

    // ---- damaged blocks ----

    private static (Simulation Sim, RulesKit Kit) Busy(int ticks)
    {
        var sim = Flat();
        var kit = new RulesKit(sim, seed: 99);
        NewGame(kit);
        Run(sim, kit, 0, ticks, new List<string>());
        return (sim, kit);
    }

    private static byte[] RulesBlock(World w) => w.CollectState().Single(b => b.Key == RulesKit.DefaultKey).Bytes;

    private static byte[] FileWith(World donor, byte[] block, int version = 1)
    {
        var blocks = donor.CollectState().Where(b => b.Key != RulesKit.DefaultKey).Append((RulesKit.DefaultKey, version, block)).ToArray();
        return OldFormats.Write(donor, 5, blocks);
    }

    [Fact]
    public void TheBlockRoundTripsThroughTheFixtureWriter()
    {
        var (donor, _) = Busy(900);
        var (sim, kit) = Busy(300);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(FileWith(donor.World, RulesBlock(donor.World))));
        Assert.Equal(RulesBlock(donor.World), RulesBlock(sim.World));
        Assert.Equal(900, kit.Ticks);
    }

    [Fact]
    public void ABlockCutShortAnywhereOrTooLongOrFromANewerProgramFailsAndChangesNothing()
    {
        var (donor, _) = Busy(900);
        byte[] block = RulesBlock(donor.World);
        Assert.True(block.Length > 1500, $"block is only {block.Length} bytes");
        var (sim, kit) = Busy(300);
        var (twin, twinKit) = Busy(300);
        byte[] before = Saved(sim.World);

        var bad = new List<byte[]>();
        for (int length = 0; length < block.Length; length += length < 200 ? 1 : 7) bad.Add(block[..length]);
        bad.Add(block.Append((byte)0).ToArray());
        foreach (byte[] damaged in bad)
        {
            Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(sim.World, new MemoryStream(FileWith(donor.World, damaged))));
            Assert.Equal(before, Saved(sim.World));
        }
        Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(sim.World, new MemoryStream(FileWith(donor.World, block, version: 2))));
        Assert.Equal(before, Saved(sim.World));
        Assert.Equal(0, kit.Loads);

        // And it carries on exactly as if nothing had been tried.
        Run(sim, kit, 300, 900, new List<string>());
        Run(twin, twinKit, 300, 900, new List<string>());
        Assert.Equal(Saved(twin.World), Saved(sim.World));
    }

    [Fact]
    public void AnyDamagedByteEitherFailsTheLoadCleanlyOrGivesAStateThatRunsAndSavesAgain()
    {
        var (donor, _) = Busy(900);
        byte[] block = RulesBlock(donor.World);
        var (sim, kit) = Busy(300);
        byte[] before = Saved(sim.World);
        int refused = 0, accepted = 0;
        foreach (byte flip in new byte[] { 0xFF, 0x01, 0x80 })
        for (int at = 0; at < block.Length; at += flip == 0xFF ? 1 : 3)
        {
            byte[] damaged = (byte[])block.Clone();
            damaged[at] ^= flip;
            byte[] file = FileWith(donor.World, damaged);
            try
            {
                WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
            }
            catch (InvalidDataException)
            {
                refused++;
                Assert.Equal(before, Saved(sim.World));
                continue;
            }
            // A change the checks cannot tell from a real save (an amount, a name): it must still be a sound state.
            accepted++;
            byte[] loaded = Saved(sim.World);
            var world = new World(MaterialTable.CreateDefault());
            var other = new RulesKit(world);
            WorldSerializer.LoadInto(world, new MemoryStream(loaded)); // what it saves, it loads again
            Assert.Equal(RulesBlock(sim.World), RulesBlock(world));
            for (int i = 0; i < 400; i++) sim.Step();
            foreach (var s in kit.Stats.All)
                if (s.IsPool) Assert.InRange(s.Current, s.Floor, s.Value);
            WorldSerializer.LoadInto(sim.World, new MemoryStream(before));
            Assert.Equal(before, Saved(sim.World));
        }
        Assert.True(refused > 300, $"only {refused} refused, {accepted} accepted");
    }

    [Theory]
    [InlineData("a pool above its capacity")]
    [InlineData("a modifier of an effect that is not there")]
    [InlineData("an effect that is not defined")]
    [InlineData("more stacks than allowed")]
    [InlineData("two stats of one name")]
    [InlineData("a piece twice")]
    [InlineData("a count in the billions")]
    public void BlocksThatAreWellFormedButImpossibleAreRefused(string what)
    {
        var world = new World(MaterialTable.CreateDefault());
        var kit = new RulesKit(world, seed: 1);
        var hp = kit.Stats.DefinePool(Hero, "hp", 40 * One);
        kit.Stats.DefinePool(Foe, "hp", 40 * One);
        kit.Effects.Define(new EffectDef { Name = "frail", Stacking = Stacking.Stack, MaxStacks = 2, Modifiers = new[] { new EffectModifier("hp", Modifier.Add(-5 * One)) } });
        kit.Effects.Apply(Hero, "frail");
        var deck = kit.Chance.CreateDeck("d");
        deck.Add("a");
        deck.Add("b");
        byte[] block = RulesBlock(world);

        // Find a value's bytes by a marker and overwrite them.
        void Replace(byte[] find, byte[] with, int occurrence = 0)
        {
            for (int i = 0; i + find.Length <= block.Length; i++)
                if (block.AsSpan(i, find.Length).SequenceEqual(find) && occurrence-- == 0)
                {
                    with.CopyTo(block, i);
                    return;
                }
            Assert.Fail("marker not found");
        }
        byte[] L(long v) => BitConverter.GetBytes(v);
        byte[] I(int v) => BitConverter.GetBytes(v);
        switch (what)
        {
            case "a pool above its capacity": Replace(L(35 * One), L(36 * One)); break; // hp holds 35 of 35
            case "a modifier of an effect that is not there": Replace(L(-5 * One).Concat(I(0)).Concat(L(1)).ToArray(), L(-5 * One).Concat(I(0)).Concat(L(2)).ToArray()); break; // effect 1 becomes 2, which is no effect
            case "an effect that is not defined": Replace(Encoding.UTF8.GetBytes("frail"), Encoding.UTF8.GetBytes("frali"), occurrence: 2); break;
            case "more stacks than allowed": Replace(Encoding.UTF8.GetBytes("frail").Concat(I(1)).ToArray(), Encoding.UTF8.GetBytes("frail").Concat(I(3)).ToArray()); break;
            case "two stats of one name": Replace(new byte[] { 1, 1, 0, 0, 0, 2, (byte)'h', (byte)'p' }, new byte[] { 1, 0, 0, 0, 0, 2, (byte)'h', (byte)'p' }); break;
            case "a piece twice": Replace(I(2).Concat(new byte[] { 1, (byte)'b' }).ToArray(), I(1).Concat(new byte[] { 1, (byte)'b' }).ToArray()); break;
            case "a count in the billions": I(2_000_000_000).CopyTo(block, 8 + 8 + 4 + 1 + 8); break; // the number of stats
        }
        Assert.NotEqual(block, RulesBlock(world));

        var target = new World(MaterialTable.CreateDefault());
        var targetKit = new RulesKit(target);
        Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(target, new MemoryStream(FileWith(world, block))));
        Assert.Equal(0, targetKit.Stats.Count);
        Assert.Equal(35 * One, hp.Current);
    }
}
