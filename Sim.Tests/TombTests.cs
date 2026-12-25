using Sim.Scenarios;
using Tomb;
using Xunit;

namespace Sim.Tests;

/// <summary>The tomb of the Weighing Queen: everything goes by weight, and it can be won, lost and saved at any moment.</summary>
public class TombTests
{
    private readonly List<string> _said = new();

    private TombGame NewGame()
    {
        var game = new TombGame();
        game.Said += _said.Add;
        return game;
    }

    private static Explorer Nessa(TombGame g) => g.Party[0];
    private static Explorer Bo(TombGame g) => g.Party[1];

    private static void Run(TombGame game, double seconds, TombBot? bot = null, Func<bool>? until = null)
    {
        for (int i = 0; i < seconds * 60 && !game.Over && until?.Invoke() != true; i++)
        {
            bot?.Act(game);
            game.Step();
        }
    }

    private static TombGame Play(TombBot bot, double seconds = 760)
    {
        var game = new TombGame();
        Run(game, seconds, bot);
        return game;
    }

    private static void Put(TombGame game, Explorer who, int x, int z) => game.Sim.Teleport(who.Agent, new Int3(x, 1, z));

    private static void Hold(TombGame game, Explorer who, params string[] names)
    {
        foreach (string name in names) Assert.True(game.World.Entities.GiveTo(who.Agent, game.Find(name)), $"{who.Name} cannot carry {name}");
    }

    private static VerbAction Offer(TombGame game, Explorer who, string thing, string verb) => game.ActionsFor(who, game.Find(thing)).First(a => a.Verb == verb);

    private static void Do(TombGame game, Explorer who, string thing, string verb, double seconds = 4)
    {
        Assert.True(game.Order(who, Offer(game, who, thing, verb)));
        Run(game, seconds, until: () => !who.Busy);
    }

    // ---- whole days ----

    [Fact]
    public void WithABagOfSandInThePlaceOfTheHeartTheTombSleepsOn()
    {
        var result = Play(TombBot.Careful()).Result!;
        Assert.True(result.Won, result.ToString());
        Assert.False(result.Woken);
        Assert.Equal(0, result.Wounds);
        Assert.Equal(["Queen's Heart"], result.Loot);
    }

    [Fact]
    public void NearlyEverythingCanBeHadWithoutWakingIt()
    {
        var result = Play(TombBot.Everything()).Result!;
        Assert.True(result.Won, result.ToString());
        Assert.False(result.Woken);
        Assert.Equal(8, result.Loot.Count);
        Assert.True(result.Score > 3500, result.ToString());
    }

    [Fact]
    public void WhoeverGrabsTheHeartHasToRunAndCanMakeIt()
    {
        var result = Play(TombBot.Greedy()).Result!;
        Assert.True(result.Won, result.ToString());
        Assert.True(result.Woken);
    }

    [Fact]
    public void WhoeverStrollsHomeTheWayOfTheBoulderDoesNot()
    {
        var result = Play(TombBot.Careless()).Result!;
        Assert.False(result.Won);
        Assert.True(result.Wounds >= 2, result.ToString());
        Assert.Equal(2, result.Lost.Count);
    }

    [Fact]
    public void WithoutTheHeartTheDayIsLostAtDusk()
    {
        var game = NewGame();
        Run(game, 800);
        Assert.Equal(ScenarioOutcome.Lost, game.Story.Outcome);
        Assert.InRange(game.Seconds, 500, 730);
    }

    [Fact]
    public void ASaveAtAnyMomentGoesOnTheSame()
    {
        foreach (int at in new[] { 60 * 9, 60 * 27, 60 * 44, 60 * 58, 60 * 90 })
        {
            var game = new TombGame();
            var bot = TombBot.Everything();
            for (int i = 0; i < at; i++) { bot.Act(game); game.Step(); }
            using var file = new MemoryStream();
            game.Save(file);
            file.Position = 0;
            var again = new TombGame();
            again.Load(file);
            var botAgain = bot.Copy();
            Run(game, 760, bot);
            Run(again, 760, botAgain);
            Assert.Equal(game.Result!.ToString(), again.Result!.ToString());
        }
    }

    [Fact]
    public void ASaveWhileTheBoulderRollsGoesOnTheSame()
    {
        var game = new TombGame();
        var bot = TombBot.Greedy();
        Run(game, 100, bot, until: () => game.Woken);
        Run(game, 3, bot);
        using var file = new MemoryStream();
        game.Save(file);
        file.Position = 0;
        var again = new TombGame();
        again.Load(file);
        Assert.True(again.Closing);
        var botAgain = bot.Copy();
        Run(game, 200, bot);
        Run(again, 200, botAgain);
        Assert.Equal(game.Result!.ToString(), again.Result!.ToString());
    }

    [Fact]
    public void ADamagedSaveChangesNothing()
    {
        var game = new TombGame();
        Run(game, 20, TombBot.Careful());
        using var file = new MemoryStream();
        game.Save(file);
        var bytes = file.ToArray();
        var at = Nessa(game).Agent.Cell;
        Assert.ThrowsAny<IOException>(() => game.Load(new MemoryStream(bytes[..(bytes.Length / 2)])));
        Assert.Equal(at, Nessa(game).Agent.Cell);
        Run(game, 1);
    }

    // ---- weights ----

    [Fact]
    public void NessaIsTooLightForThePlateInTheHallAndBoIsNot()
    {
        var game = NewGame();
        Put(game, Nessa(game), 18, 15);
        Run(game, 1);
        Assert.False(game.Find("inner_gate").IsOpen);
        Hold(game, Nessa(game), "bag1");
        Run(game, 1);
        Assert.True(game.Find("inner_gate").IsOpen); // 62 kg
        Put(game, Nessa(game), 21, 12);
        Run(game, 1);
        Assert.False(game.Find("inner_gate").IsOpen);
        Put(game, Bo(game), 18, 15);
        Run(game, 1);
        Assert.True(game.Find("inner_gate").IsOpen);
    }

    [Fact]
    public void TheBlockKeepsTheGateOpenAlsoWhenBoStandsOnThePlateHimself()
    {
        var game = NewGame();
        Hold(game, Bo(game), "block");
        Put(game, Bo(game), 18, 15);
        Do(game, Bo(game), "hall_plate", TombVerbs.Weigh, 8);
        Run(game, 0.5);
        Assert.Equal(new Int3(18, 1, 15), game.Find("block").Cell);
        Assert.NotEqual(new Int3(18, 1, 15), Bo(game).Agent.Cell);
        Assert.True(game.Find("inner_gate").IsOpen);
    }

    [Fact]
    public void TheBlockIsTooHeavyForNessa()
    {
        var game = NewGame();
        var take = Offer(game, Nessa(game), "block", VerbNames.Take);
        Assert.False(take.Possible);
        Assert.Contains("too heavy for Nessa", take.Refusal.Text);
    }

    [Fact]
    public void LoadsSlowOneDown()
    {
        var game = NewGame();
        float free = game.SpeedOf(Bo(game));
        Hold(game, Bo(game), "block");
        Assert.InRange(game.SpeedOf(Bo(game)), free * 0.5f, free * 0.65f);
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(14, 2)]
    public void TheSpikesFeelWhoeverWeighsAHundred(int kilograms, int hearts)
    {
        var game = NewGame();
        Put(game, Bo(game), 5, 26);
        if (kilograms > 0) Hold(game, Bo(game), "heart");
        Run(game, 0.1);
        Assert.True(game.Go(Bo(game), new Int3(5, 1, 32)));
        Run(game, 6);
        Assert.Equal(hearts, Bo(game).Hearts);
    }

    [Fact]
    public void ASwapIsTheFirstThingOfferedAndTakingComesWithAWarning()
    {
        var game = NewGame();
        var swap = game.ActionsFor(Nessa(game), game.Find("heart_stand"));
        Assert.DoesNotContain(swap, a => a.Verb == TombVerbs.Swap && a.Possible); // nothing in hand
        Assert.Contains("SCALE", swap.First(a => a.Verb == VerbNames.Take).Note);
        Hold(game, Nessa(game), "bag1");
        var first = game.ActionsFor(Nessa(game), game.Find("heart_stand"))[0];
        Assert.Equal(TombVerbs.Swap, first.Verb);
        Assert.True(first.Possible);
    }

    [Fact]
    public void OneBagOfSandIsNotEnoughForTheMaskAndTwoAre()
    {
        var game = NewGame();
        Put(game, Bo(game), 33, 14);
        Hold(game, Bo(game), "bag1", "bag2");
        Assert.False(Offer(game, Bo(game), "mask_stand", TombVerbs.Swap).Possible);
        Do(game, Bo(game), "mask_stand", VerbNames.Put);
        Do(game, Bo(game), "mask_stand", TombVerbs.Swap);
        Run(game, 2);
        Assert.Equal(EntityPlacement.Held, game.Find("mask").Placement);
        Assert.True(game.Find("sand_gate").IsOpen);
    }

    [Fact]
    public void OneBarOfGoldIsNotMissedAndTheSecondIs()
    {
        var game = NewGame();
        Put(game, Bo(game), 32, 30);
        Do(game, Bo(game), "gold1", VerbNames.Take);
        Run(game, 1);
        Assert.False(game.Woken);
        Do(game, Bo(game), "gold2", VerbNames.Take);
        Run(game, 1);
        Assert.True(game.Woken);
        Assert.True(game.Closing);
    }

    // ---- traps ----

    [Fact]
    public void WhoeverWalksSeesTheLooseSlabsAndWhoeverRunsPastThemIsHit()
    {
        var game = NewGame();
        Put(game, Nessa(game), 21, 20);
        Assert.True(game.Go(Nessa(game), new Int3(6, 1, 20)));
        Run(game, 15);
        Assert.Equal(3, Nessa(game).Hearts);

        // Sent right onto one, nothing helps.
        Put(game, Bo(game), 18, 20);
        Assert.True(game.Go(Bo(game), new Int3(17, 1, 20)));
        Run(game, 3);
        Assert.Equal(2, Bo(game).Hearts);
    }

    [Fact]
    public void AWedgedSlabCarriesAnybodyAndOnlyNessaCanWedgeIt()
    {
        var game = NewGame();
        Put(game, Nessa(game), 18, 21);
        Put(game, Bo(game), 19, 20);
        Run(game, 0.5);
        Assert.False(Offer(game, Bo(game), "darts1_slab", VerbNames.Disarm).Possible);
        Do(game, Nessa(game), "darts1_slab", VerbNames.Disarm, 8);
        Assert.Equal(TrapState.Disarmed, game.Sim.Traps.Find("darts1")!.State);
        Put(game, Bo(game), 17, 20);
        Run(game, 2);
        Assert.Equal(3, Bo(game).Hearts);
    }

    /// <summary>Takes the mask as it is, with Bo inside or outside.</summary>
    private TombGame Trapped(Func<TombGame, Explorer> who)
    {
        var game = NewGame();
        Put(game, who(game), 33, 14);
        Do(game, who(game), "mask", VerbNames.Take);
        Run(game, 1.5);
        Assert.False(game.Find("sand_gate").IsOpen);
        return game;
    }

    [Fact]
    public void FromInsideBoLiftsTheGateBeforeTheSandIsTooHigh()
    {
        var game = Trapped(Bo);
        Do(game, Bo(game), "sand_gate", TombVerbs.Heave, 30);
        Assert.True(game.Find("sand_gate").IsOpen);
        Assert.True(game.Go(Bo(game), new Int3(27, 1, 14)));
        Run(game, 10);
        Assert.Equal(27, Bo(game).Agent.Cell.X);
        Assert.Equal(3, Bo(game).Hearts);
    }

    [Fact]
    public void TheLeverInTheHallLetsNessaOut()
    {
        var game = Trapped(Nessa);
        Assert.False(Offer(game, Nessa(game), "sand_gate", TombVerbs.Heave).Possible);
        Put(game, Bo(game), 22, 16);
        Do(game, Bo(game), "sand_lever", VerbNames.Toggle, 10);
        Run(game, 0.5);
        Assert.True(game.Find("sand_gate").IsOpen);
        Assert.True(game.Go(Nessa(game), new Int3(27, 1, 14)));
        Run(game, 10);
        Assert.Equal(27, Nessa(game).Agent.Cell.X);
    }

    [Fact]
    public void WhoeverStaysInTheSandGetsNoAir()
    {
        var game = Trapped(Nessa);
        Put(game, Bo(game), 22, 6);
        Run(game, 90);
        Assert.True(Nessa(game).Down, $"{Nessa(game).Hearts} hearts, at {Nessa(game).Agent.Cell}: {string.Join(" | ", _said)}");
        Assert.Contains(_said, s => s.Contains("no air"));
    }

    [Fact]
    public void TheBoulderDoesNotReachWhoeverStandsInANiche()
    {
        foreach (var niche in new Int3[] { new(24, 1, 38), new(12, 1, 38), new(7, 1, 31), new(7, 1, 25) })
        {
            var game = NewGame();
            Put(game, Nessa(game), niche.X, niche.Z);
            Put(game, Bo(game), 22, 6);
            game.Sim.Traps.SetOff(game.Sim.Traps.Find("wake")!);
            Run(game, 40);
            Assert.True(Nessa(game).Hearts == 3, $"hit in the niche {niche}");
        }
    }

    [Fact]
    public void TheBoulderComesThroughBothWaysAndLeavesTheWayOutFree()
    {
        var game = NewGame();
        Run(game, 0.1);
        Put(game, Nessa(game), 21, 6);
        Put(game, Bo(game), 18, 15); // the plate: the gate is open
        Run(game, 0.5);
        Assert.True(game.Find("inner_gate").IsOpen);
        game.Sim.Traps.SetOff(game.Sim.Traps.Find("wake")!);
        var seen = new HashSet<string>();
        for (int i = 0; i < 45 * 60; i++)
        {
            game.Step();
            foreach (var zone in new[] { "procession", "west_way", "gallery" })
                if (game.World.Zones.Contains(zone, game.Find("boulder").Cell)) seen.Add(zone);
        }
        Assert.Equal(["gallery", "procession", "west_way"], seen.Order());
        var end = game.Find("boulder").Cell;
        // From the burial chamber by the thorns to the gate one still gets out.
        Put(game, Nessa(game), 27, 28);
        Assert.True(game.Go(Nessa(game), new Int3(21, 1, 12)), $"the boulder lies at {end}");
    }

    [Fact]
    public void WhoeverIsInsideWhenTheSlabFallsIsLostAndTheOtherCanStillRideHome()
    {
        var game = NewGame();
        Assert.True(game.World.Entities.PutInto(game.Find("camel"), game.Find("heart")));
        Put(game, Nessa(game), 9, 13);
        Put(game, Bo(game), 22, 6);
        game.Sim.Traps.SetOff(game.Sim.Traps.Find("wake")!);
        Run(game, 80);
        Assert.False(game.Find("slab").IsOpen);
        Assert.True(Nessa(game).Down);
        Assert.False(game.Over);
        Do(game, Bo(game), "camel", TombVerbs.Depart, 10);
        Assert.True(game.Result!.Won);
        Assert.Equal(["Nessa"], game.Result.Lost);
    }

    [Fact]
    public void TheCamelWaitsForWhoeverIsStillInTheTomb()
    {
        var game = NewGame();
        Assert.False(Offer(game, Nessa(game), "camel", TombVerbs.Depart).Possible); // no Heart
        Assert.True(game.World.Entities.PutInto(game.Find("camel"), game.Find("heart")));
        Put(game, Bo(game), 21, 14);
        Assert.Contains("Bo", Offer(game, Nessa(game), "camel", TombVerbs.Depart).Refusal.Text);
        Put(game, Bo(game), 22, 6);
        Assert.True(Offer(game, Nessa(game), "camel", TombVerbs.Depart).Possible);
    }

    [Theory]
    [InlineData(0, "sand_lever")]
    [InlineData(1, "sand_gate")]
    public void AdviceIsAboutTheSandWhileSomebodyIsShutInWithIt(int who, string thing)
    {
        var game = NewGame();
        Put(game, game.Party[who], 33, 13);
        Assert.NotEqual(thing, game.Advice().Thing);
        game.World.Entities.SetState(game.Find("sand_gate"), StateKeys.Open, false);
        Assert.Equal(thing, game.Advice().Thing);
        Put(game, game.Party[who], 21, 6);
        Assert.NotEqual(thing, game.Advice().Thing);
    }

    [Fact]
    public void WhatSomebodyCarriedCanBeFetchedWhenTheyFall()
    {
        var game = NewGame();
        Put(game, Nessa(game), 24, 14);
        Hold(game, Nessa(game), "heart");
        for (int i = 0; i < 3; i++)
        {
            game.Sim.Teleport(Nessa(game).Agent, new Int3(18, 1, 20));
            game.Go(Nessa(game), new Int3(17, 1, 20));
            Run(game, 5);
        }
        Assert.True(Nessa(game).Down);
        Assert.Equal(EntityPlacement.Cells, game.Find("heart").Placement);
        Assert.False(game.Over);
    }

    [Fact]
    public void TeaAtTheCampHeals()
    {
        var game = NewGame();
        Put(game, Bo(game), 18, 20);
        game.Go(Bo(game), new Int3(17, 1, 20));
        Run(game, 3);
        Assert.Equal(2, Bo(game).Hearts);
        Put(game, Bo(game), 22, 6);
        Run(game, 21);
        Assert.Equal(3, Bo(game).Hearts);
    }

    [Fact]
    public void ThereIsAlwaysSomethingToTryNext()
    {
        var game = NewGame();
        var bot = TombBot.Everything();
        while (!game.Over && game.Seconds < 760)
        {
            bot.Act(game);
            game.Step();
            if (game.Sim.Tick % 60 != 0 || game.Over) continue;
            var (text, thing) = game.Advice();
            Assert.NotEqual("", text);
            if (thing != null) game.Find(thing);
        }
        Assert.True(game.Over);
    }
}
