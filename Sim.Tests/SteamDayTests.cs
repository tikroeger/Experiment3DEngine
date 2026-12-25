using Sim;
using Steam;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>What fills the days of the steam game: faults that are heard and put right, customers who ask for more, and advice that can be read.</summary>
public class SteamDayTests(ITestOutputHelper output)
{
    private const int Hour = 3600;

    /// <summary>Somebody who reads the card and does what it says, no faster than a hand can, and answers whoever asks.</summary>
    private sealed class Reader(SteamGame game, bool patient = true)
    {
        public readonly AdviceCard Card = new();
        public readonly List<(long Tick, string Title)> Shown = [];
        private long _acted;

        public void Act()
        {
            if (game.Phase == SteamPhase.Night) { game.NextMorning(); Card.Done(); return; }
            if (game.Sim.Tick % 12 != 0) return;
            var advice = Card.Now(game);
            if (Shown.Count == 0 || Shown[^1].Title != advice.Title) Shown.Add((game.Sim.Tick, advice.Title));
            if (game.Sim.Tick - _acted < 180 || game.Sim.Tick - Shown[^1].Tick < 90) return;
            if (game.RushIs == RushState.Asked) { game.AnswerRush(game.Pressure > 220); _acted = game.Sim.Tick; return; }
            if (!patient && advice.Title == "Open the main valve") { game.SetOpening(game.Find("main")!, 1000); _acted = game.Sim.Tick; return; }
            if (advice.Do == null) return;
            advice.Do();
            _acted = game.Sim.Tick;
            Card.Done();
        }
    }

    private static void Until(SteamGame game, Reader reader, Func<bool> done, int seconds = 600)
    {
        for (long end = game.Sim.Tick + seconds * 60L; !done();)
        {
            Assert.True(game.Sim.Tick < end, $"waited too long; it is day {game.Day}, {game.Clock.TimeText}, {game.Pressure / 100.0} bar");
            reader.Act();
            game.Step();
        }
    }

    private static int Joint(SteamGame game) => game.Sim.Machines.Faults.Value(game.Find("main")!, SteamGame.Joint);

    [Fact]
    public void WhoeverOpensAColdPipeAllAtOnceHasALeakToMendAtNoon()
    {
        var game = new SteamGame();
        var reader = new Reader(game, patient: false);
        var news = new List<string>();
        game.News += n => news.Add(n.Text);
        Until(game, reader, () => game.Clock.TimeOfDay >= 7 * Hour);
        Assert.Contains(news, n => n.Contains("cracks and spits"));
        Assert.True(Joint(game) >= 50);
        Until(game, reader, () => reader.Shown[^1].Title == "A hiss: do you hear it?");
        Assert.InRange(game.Clock.TimeOfDay, 10 * Hour, 12 * Hour + 1800);
        Assert.Contains("Listen! Something is not as it was.", news);
        Assert.InRange(Joint(game), 200, 499); // to be heard, and not to be seen yet
        Until(game, reader, () => Joint(game) == 0);
        Assert.InRange(game.Clock.TimeOfDay, 12 * Hour, 13 * Hour + 900);
        Assert.Contains(game.Page.Notes, n => n.Contains("opened all at once while the pipe was still cold"));
        // Once it is tight it stays tight, for the pipe is opened by somebody who knows better now.
        Until(game, reader, () => game.Day == 2 && game.Clock.TimeOfDay >= 11 * Hour);
        Assert.Equal(0, Joint(game));
    }

    [Fact]
    public void WhoeverIsPatientWithAColdPipeIsSpared()
    {
        var game = new SteamGame();
        var reader = new Reader(game);
        Until(game, reader, () => game.Day == 2);
        Assert.Equal(0, Joint(game));
        Assert.DoesNotContain(reader.Shown, s => s.Title == "A hiss: do you hear it?");
    }

    [Fact]
    public void ALeakThatIsLeftAloneIsAlmostBearableOnTheFirstDay()
    {
        var game = new SteamGame();
        var bot = new SteamBot(SteamBot.Thrifty with { Buys = [], Signs = ["weavers"] });
        while (game.Phase == SteamPhase.Day)
        {
            bot.Act(game);
            if (game.OpeningOfMain() is > 0 and < 1000 || game.Pressure > 120) game.SetOpening(game.Find("main")!, 1000);
            game.Step();
        }
        Assert.True(Joint(game) is >= 200 and < 1000, $"{Joint(game)}");
        Assert.All(game.Page.Sold, s => Assert.True(s.Share >= 900, $"{s.Title} {s.Share}"));
    }

    [Fact]
    public void AdaLearnsToOilABearing()
    {
        var game = new SteamGame();
        var bot = new SteamBot(SteamBot.Thrifty);
        int sent = 0;
        while (game.Cured(SteamGame.Bearing) < 4)
        {
            Assert.True(game.Day < 8 && game.Phase != SteamPhase.Lost, "the bearing should have run dry four times by now");
            if (game.Ails().Any(a => a.Fault.Name == SteamGame.Bearing && !game.InCare(a.Thing))) sent++;
            bot.Act(game);
            game.Step();
        }
        Assert.True(game.SeesToBearings);
        Assert.True(sent > 0);
        Assert.DoesNotContain(game.Of(SteamDefs.SmallEngine), e => e.Broken);
    }

    /// <summary>To the moment at which the first rush is asked for.</summary>
    private static (SteamGame, SteamBot) Asked()
    {
        var game = new SteamGame();
        var bot = new SteamBot(SteamBot.Thrifty with { Buys = ["regulators"], Signs = [] });
        while (game.RushIs != RushState.Asked)
        {
            Assert.Equal(1, game.Day);
            bot.Act(game);
            game.Step();
        }
        return (game, bot);
    }

    private static void To(SteamGame game, SteamBot? bot, int time)
    {
        while (game.Clock.TimeOfDay < time)
        {
            bot?.Act(game);
            game.Step();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARushIsAnsweredByThePlayerAndAnHonestNoCostsNothing(bool yes)
    {
        var (game, bot) = Asked();
        var who = game.Customer(game.Rush!.Customer);
        Assert.True(game.AnswerRush(yes).IsNone);
        Assert.False(game.AnswerRush(yes).IsNone); // once is enough
        To(game, bot, 15 * Hour - 60);
        int mood = who.Mood;
        long before = who.CentsToday;
        To(game, bot, 16 * Hour + 120);
        Assert.Equal(RushState.None, game.RushIs);
        double hours = 1 + 180.0 / 3600, usual = who.CrownsAnHour * hours;
        double earned = (who.CentsToday - before) / 100.0;
        if (yes) Assert.InRange(earned, usual * 2.6, usual * 3.1); // half as much again, for double pay
        else Assert.InRange(earned, usual * 0.9, usual * 1.05);
        Assert.True(who.Mood >= mood);
        if (yes) Assert.Contains(game.Page.Notes, n => n.Contains("well done"));
        To(game, bot, 18 * Hour);
        Assert.True(who.GotToday <= who.WantedToday);
        Assert.InRange(who.GotToday * 100 / who.WantedToday, 95, 100);
    }

    [Fact]
    public void APromiseThatIsBrokenIsHeldAgainstOne()
    {
        var (game, bot) = Asked();
        var who = game.Customer(game.Rush!.Customer);
        game.AnswerRush(true);
        To(game, bot, 14 * Hour + 2400); // early enough for Ada to get there, and for the wheels to run down
        game.SetOpening(game.Find("main")!, 0);
        int mood = who.Mood;
        To(game, null, 16 * Hour + 60);
        Assert.True(who.Mood <= mood - 15, $"{mood}, then {who.Mood}");
        Assert.Contains(game.Page.Notes, n => n.Contains("you had promised"));
    }

    [Fact]
    public void ARushAFaultAndWhatWasLearntAreInTheSave()
    {
        var (game, bot) = Asked();
        game.AnswerRush(true);
        To(game, bot, 15 * Hour + 600);
        Assert.Equal(RushState.On, game.RushIs);
        using var file = new MemoryStream();
        game.Save(file);
        file.Position = 0;
        var other = new SteamGame();
        other.Load(file);
        Assert.Equal(game.Rush, other.Rush);
        Assert.Equal(game.Page.Notes, other.Page.Notes);
        Assert.Equal(game.Cured(SteamGame.Joint), other.Cured(SteamGame.Joint));
        for (int i = 0; i < 60 * 60; i++) { game.Step(); other.Step(); }
        Assert.Equal(game.Purse.Cents, other.Purse.Cents);
        Assert.Equal(game.Page.Notes, other.Page.Notes);
        Assert.Equal(game.Page.Notes.Count, game.Page.Notes.Distinct().Count());
    }

    private static int WaterInThePipe(SteamGame game)
    {
        Assert.True(game.Sim.Networks.TryGetState(game.Sim.Networks.NetworkAt(new Int3(12, 2, 7), game.Sim.Networks.Catalog.KindId("steam_pipe")), out var pipe));
        return pipe.Level;
    }

    /// <summary>Most bots are done after three days. What goes wrong slowly shows only later: once the pipe filled with water, and on the fourth day all stood still.</summary>
    [Fact]
    public void TheWorksStillRunAfterAWeek()
    {
        var game = new SteamGame();
        var bot = new SteamBot(SteamBot.Greedy);
        while (game.Day < 7 || game.Phase != SteamPhase.Night)
        {
            Assert.NotEqual(SteamPhase.Lost, game.Phase);
            bot.Act(game);
            game.Step();
        }
        Assert.All(game.Customers, c => Assert.True(c.GoodDay, $"{c.Name} {c.GotToday * 100 / Math.Max(1, c.WantedToday)} %"));
        Assert.InRange(WaterInThePipe(game), 0, 200);
    }

    [Fact]
    public void ATrapThatStandsTheWrongWayInAnOldSaveIsTurned()
    {
        var game = new SteamGame();
        var bot = new SteamBot(SteamBot.Thrifty);
        var trap = game.Find("trap")!;
        int right = trap.Rotation;
        Assert.True(game.World.Entities.PlaceInCells(trap, trap.Cell, 0));
        while (game.Day < 3) { bot.Act(game); game.Step(); }
        Assert.True(WaterInThePipe(game) > 300, "without a trap the pipe fills");
        using var file = new MemoryStream();
        game.Save(file);
        file.Position = 0;
        var other = new SteamGame();
        other.Load(file);
        Assert.Equal(right, other.Find("trap")!.Rotation);
        for (int i = 0; i < 120 * 60; i++) { bot.Act(other); other.Step(); }
        Assert.InRange(WaterInThePipe(other), 0, 200);
    }

    /// <summary>The trial of two places: whichever one is chosen, the yard can be won, and the other place is then no longer offered.</summary>
    [Theory]
    [InlineData("boiler", "engine")] [InlineData("boiler_down", "engine_up")] [InlineData("boiler_down", "engine")]
    public void EveryLayoutOfTheTrialReachesTheGoal(string boiler, string engine)
    {
        var game = new SteamGame("steam-places");
        var bot = new SteamBot(new("layout", ["weavers", "printers", "fair"], [boiler, engine, "regulators"]));
        while (!game.Done && game.Day < 6)
        {
            bot.Act(game);
            game.Step();
        }
        Assert.True(game.Done, $"{boiler}, {engine}: not done on day {game.Day}");
        Assert.All(new[] { ("boiler", "boiler_down"), ("boiler", "engine_up"), ("engine", "engine_up") }, p => Assert.False(game.IsBuilt(game.Set(p.Item1)) && game.IsBuilt(game.Set(p.Item2))));
        Assert.DoesNotContain(game.Sets, s => (s.Name.StartsWith("boiler") || s.Name.StartsWith("engine")) && !game.IsBuilt(s) && game.IsOpen(s));
        using var memory = new MemoryStream();
        game.Save(memory);
        memory.Position = 0;
        var again = new SteamGame("steam-places");
        again.Load(memory);
        Assert.True(again.IsBuilt(again.Set(boiler)) && again.IsBuilt(again.Set(engine)));
    }

    /// <summary>A works with heater and regulators and three customers at the busiest hour of day 2: nothing to do for the player but to send Ada.</summary>
    private static SteamGame Busy()
    {
        var game = new SteamGame();
        var bot = new SteamBot(SteamBot.Thrifty with { Buys = ["heater", "regulators"], Signs = ["weavers", "printers"] });
        while (game.Day < 2 || game.Clock.TimeOfDay < 9 * Hour || game.CoalOn(game.Find("fire")!) != 1 || game.Errands.Count > 0) { bot.Act(game); game.Step(); }
        return game;
    }

    [Fact]
    public void WhileAdaIsDownInTheYardNobodyStokesAndTheNeedleShowsIt()
    {
        int Lowest(bool sent, bool two)
        {
            var game = Busy();
            if (two) Assert.True(game.Hire().IsNone);
            var engine = game.Find("engine")!;
            game.Sim.Machines.Faults.Set(engine, SteamGame.Bearing, 250);
            if (sent) Assert.True(game.Care(engine, SteamGame.Bearing).IsNone);
            int lowest = 1000;
            for (int i = 0; i < 40 * 60; i++) { game.Step(); lowest = Math.Min(lowest, game.Pressure); }
            Assert.Equal(sent, game.Sim.Machines.Faults.Value(engine, SteamGame.Bearing) < 200);
            return lowest;
        }
        int stays = Lowest(sent: false, two: false), goes = Lowest(sent: true, two: false), helped = Lowest(sent: true, two: true);
        output.WriteLine($"stays {stays}, goes {goes}, two of them {helped}");
        Assert.True(goes < stays - 50, $"{stays}, then {goes}");
        Assert.True(helped > goes + 30, $"alone {goes}, two of them {helped}");
    }

    [Fact]
    public void ValvesAreSetByWhoeverGoesThereOneAfterTheOther()
    {
        var game = Busy();
        foreach (var regulator in game.Of("regulator").ToList()) game.Sim.Machines.Switch(regulator.Entity!, false);
        string[] names = ["engine", "main", "pump", "fire"];
        var said = new List<string>();
        game.News += n => said.Add(n.Text);
        foreach (string name in names) Assert.True(game.SetOpening(game.Find(name)!, 500).IsNone);
        Assert.Equal(4, game.Errands.Count);
        Assert.All(names, n => Assert.Equal(500, game.OpeningAsked(game.Find(n)!)));
        Assert.NotEqual(500, game.OpeningOfMain());
        Assert.True(game.SetOpening(game.Find("main")!, 750).IsNone); // another thought only changes the errand
        Assert.Equal(4, game.Errands.Count);
        using var file = new MemoryStream();
        game.Save(file);
        file.Position = 0;
        var other = new SteamGame();
        other.Load(file);
        Assert.Equal(game.Errands, other.Errands);
        foreach (var g in new[] { game, other })
        {
            int ticks = 0;
            for (; g.Errands.Count > 0; ticks++) { Assert.True(ticks < 60 * 60, "a minute is enough for four valves"); g.Step(); }
            Assert.True(ticks > 3 * 60, "it takes a while");
            Assert.Equal([500, 750, 500, 500], names.Select(n => g.Sim.Machines.Of(g.Find(n)!)!.Node!.Opening));
        }
        Assert.DoesNotContain(said, t => t.Contains("does not get"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // somebody is already on the way when the day ends
    public void WhatIsSetAtNightIsNotUndoneByAnOldErrandInTheMorning(bool under)
    {
        var game = Busy();
        foreach (var regulator in game.Of("regulator").ToList()) game.Sim.Machines.Switch(regulator.Entity!, false);
        var main = game.Find("main")!;
        while (game.Clock.TimeOfDay < game.Closing - 60) game.Step();
        for (int i = 0; game.Phase == SteamPhase.Day; i++)
        {
            Assert.True(i < 60 * 60);
            if (!game.IsSent(main))
            {
                if (!under) Assert.True(game.SetOpening(game.Find("engine")!, game.OpeningAsked(game.Find("engine")!) == 750 ? 1000 : 750).IsNone);
                Assert.True(game.SetOpening(main, game.OpeningOfMain() == 500 ? 250 : 500).IsNone);
            }
            game.Step();
        }
        Assert.True(game.IsSent(main));
        foreach (int to in new[] { 1000, 750 })
        {
            Assert.True(game.SetOpening(main, to).IsNone);
            Assert.Equal(to, game.OpeningAsked(main));
            Assert.Equal(to, game.OpeningOfMain());
        }
        game.NextMorning();
        for (int i = 0; i < 30 * 60; i++)
        {
            game.Step();
            Assert.Equal(750, game.OpeningOfMain());
        }
        Assert.False(game.IsSent(main));
    }

    [Fact]
    public void AFireThatIsOutWhenOneSavesIsSpokenOfAfterTheLoadAsWell()
    {
        var game = new SteamGame();
        var bot = new SteamBot(SteamBot.Greedy);
        while (game.Sim.Agents.Count == 0 || game.CoalOn(game.Find("fire")!) > 0) { bot.Act(game); game.Step(); }
        for (int i = 0; i < 60; i++) game.Step();
        using var file = new MemoryStream();
        game.Save(file);
        file.Position = 0;
        var other = new SteamGame();
        other.Load(file);
        foreach (var g in new[] { game, other })
        {
            var said = new List<string>();
            g.News += n => said.Add(n.Text);
            for (int i = 0; i < 5 * 60; i++) g.Step();
            Assert.Contains(said, t => t.StartsWith("A fire has burnt down"));
        }
        Assert.Equal(game.Page.Notes, other.Page.Notes);
    }

    [Fact]
    public void AJointTakesLongerTheLongerItWasLeftAndCountsOnlyWhenItIsTight()
    {
        (int Seconds, int Said) Tighten(int value)
        {
            var game = Busy();
            var main = game.Find("main")!;
            game.SetOpening(main, 0);
            for (int i = 0; game.OpeningOfMain() > 0 || game.IsSent(main); i++) { Assert.True(i < 3600); game.Step(); }
            game.Sim.Machines.Faults.Set(main, SteamGame.Joint, value);
            var def = game.Sim.Machines.Faults.DefOf(SteamGame.Joint)!;
            for (int i = 0; !game.WhyNotCare(main, def).IsNone; i++) { Assert.True(i < 3600 * 2, game.WhyNotCare(main, def).ToString()); game.Step(); }
            int said = SteamGame.SecondsToMend(game.Sim.Machines.Faults.Of(main).Single(f => f.Name == SteamGame.Joint)), cured = game.Cured(SteamGame.Joint), ticks = 0;
            Assert.True(game.Care(main, SteamGame.Joint).IsNone);
            for (; Joint(game) > 0; ticks++)
            {
                Assert.True(ticks < 3600 * 3);
                Assert.Equal(cured, game.Cured(SteamGame.Joint));
                game.Step();
            }
            Assert.Equal(cured + 1, game.Cured(SteamGame.Joint));
            return (ticks / 60, said);
        }
        var (first, saidFirst) = Tighten(230);
        var (late, saidLate) = Tighten(700);
        output.WriteLine($"{first} s, said {saidFirst}; {late} s, said {saidLate}");
        Assert.InRange(saidFirst, 18, 25);
        Assert.InRange(first, saidFirst - 1, saidFirst + 12); // and the way there
        Assert.True(late > 2 * first);
        Assert.InRange(late, saidLate - 1, saidLate + 12);
    }

    [Fact]
    public void WhatTheTownsFitterRepairsTeachesNobody()
    {
        var game = Busy();
        var engine = game.Find("engine")!;
        int cured = game.Cured(SteamGame.Bearing);
        game.Sim.Machines.Faults.Set(engine, SteamGame.Bearing, 1000);
        for (int i = 0; i < 60; i++) game.Step();
        Assert.True(game.Sim.Machines.Of(engine)!.Broken);
        Assert.True(game.Mend(engine).IsNone);
        for (int i = 0; i < 60; i++) game.Step();
        Assert.False(game.Sim.Machines.Of(engine)!.Broken);
        Assert.InRange(game.Sim.Machines.Faults.Value(engine, SteamGame.Bearing), 0, 20);
        Assert.Equal(cured, game.Cured(SteamGame.Bearing));
    }

    [Fact]
    public void ABoilerThatRunsDryIsSavedByDoingWhatTheCardSays()
    {
        var game = Busy();
        foreach (var regulator in game.Of("regulator").ToList()) game.Sim.Machines.Switch(regulator.Entity!, false);
        var (pump, fire) = (game.Find("pump")!, game.Find("fire")!);
        game.SetOpening(pump, 0);
        game.SetOpening(fire, 1000);
        for (int i = 0; game.WaterLevel >= 100; i++) { Assert.True(i < 60 * 600); game.Step(); }
        var card = game.Advise();
        Assert.Equal("The boiler runs dry!", card.Title);
        Assert.True(card.Urgent);
        Assert.True(card.Do!().IsNone);
        Assert.Equal((1000, 100), (game.OpeningAsked(pump), game.OpeningAsked(fire)));
        for (int i = 0; game.WaterLevel < 240; i++)
        {
            Assert.True(i < 60 * 300, $"{game.WaterLevel} after five minutes");
            game.Step();
            var now = game.Advise();
            // Nothing else is said meanwhile that would undo it.
            Assert.DoesNotContain(now.Title, new[] { "Open the damper", "Keep it steady", "The needle is high" });
            Assert.False(game.Find("boiler") is { } b && game.Sim.Machines.Of(b)!.Broken);
        }
    }

    [Fact]
    public void WithTwoTheYardIsTheSecondOnesAndThePlatformTheFirstOnes()
    {
        var game = Busy();
        Assert.True(game.Hire().IsNone);
        foreach (var regulator in game.Of("regulator").ToList()) game.Sim.Machines.Switch(regulator.Entity!, false);
        var (ada, emil) = (game.Sim.Agents.Single(a => a.Name == SteamGame.Stoker), game.Sim.Agents.Single(a => a.Name == SteamGame.Helper));
        using var file = new MemoryStream();
        long ash = 0, carried = 0;
        for (int i = 0; i < 60 * 240; i++)
        {
            if (i % (60 * 20) == 0) foreach (string thing in new[] { "main", "engine", "pump" }) game.SetOpening(game.Find(thing)!, i / 1200 % 2 == 0 ? 750 : 1000);
            game.Step();
            if (i < 60 * 15) continue; // whatever was begun before
            Assert.True(ada.Cell.Y >= 3, $"Ada is down at {ada.Cell} after {i / 60} s, {ada.Job}");
            Assert.True(emil.Cell.Y <= 2, $"Emil is up at {emil.Cell} after {i / 60} s, {emil.Job}");
            long now = game.Sim.Machines.CountOf(game.Find("ashes")!, game.World.EntityDefs["ash"]);
            if (now > ash) carried += now - ash;
            ash = now;
        }
        Assert.True(carried > 0, "nobody has carried ash");
        Assert.True(game.Errands.Count <= 1);
    }

    /// <summary>The second hand is there for the yard: a bearing down there is oiled at the busiest hour and untold, and neither the ear nor the card is troubled with it.</summary>
    [Fact]
    public void EmilOilsTheBearingAtABusyHourWithoutBeingTold()
    {
        var game = Busy();
        Assert.True(game.Hire().IsNone);
        for (int i = 0; i < 60 * 15; i++) game.Step();
        while (game.Quiet && game.Phase == SteamPhase.Day) game.Step();
        Assert.False(game.Quiet);
        var engine = game.Find("engine")!;
        int before = game.Cured(SteamGame.Bearing);
        game.Sim.Machines.Faults.Set(engine, SteamGame.Bearing, 260);
        for (int i = 0; i < 60 * 40 && game.Cured(SteamGame.Bearing) == before; i++) game.Step();
        Assert.Equal(before + 1, game.Cured(SteamGame.Bearing));
        Assert.False(game.Quiet);
    }

    /// <summary>A heater lives on the exhaust of the old engine: when that rests for good, neither the shop nor the evening offers one.</summary>
    [Fact]
    public void NobodyIsSoldAHeaterForAnEngineThatRests()
    {
        var game = new SteamGame();
        var bot = new SteamBot(SteamBot.Greedy);
        bool before = false;
        while (!game.Done)
        {
            before |= game.Shop.Any(s => s.Name == "heater");
            bot.Act(game);
            game.Step();
        }
        Assert.True(before);
        Assert.Equal(0, game.OpeningAsked(game.Find("engine")!));
        Assert.DoesNotContain(game.Shop, s => s.Name == "heater");
        Assert.DoesNotContain("heater", game.Question());
        game.SetOpening(game.Find("engine")!, 1000);
        Assert.Contains(game.Shop, s => s.Name == "heater");
    }

    /// <summary>What stands in the way of the other place is the machine itself, not a valve that was left behind; and a regulator is sold only for what is there.</summary>
    [Fact]
    public void AMachineTakenDownMakesRoomAtOnce()
    {
        var game = new SteamGame("steam-places");
        var bot = new SteamBot(new("up", ["weavers", "printers", "fair"], ["engine_up"]));
        while (game.Phase == SteamPhase.Lost || !game.IsBuilt(game.Set("engine_up")))
        {
            Assert.True(game.Day < 5);
            Assert.False(game.IsOpen(game.Set("third_regulator")));
            bot.Act(game);
            game.Step();
        }
        Assert.False(game.IsOpen(game.Set("boiler")));
        var up = game.Find("engine_2")!;
        Assert.True(game.Sim.Building.TakeDown([game.Sim.Building.At(up.Cell).First(t => t.Entity == up)]).Ok);
        Assert.NotNull(game.Find("engine_valve"));
        Assert.True(game.IsOpen(game.Set("boiler")) && game.IsOpen(game.Set("engine")));
    }

    [Fact]
    public void TheCockIsNotOpenedWhenThereIsWaterEnough()
    {
        var game = new SteamGame();
        for (int i = 0; i < 60; i++) game.Step();
        Assert.Equal(SteamGame.WaterEnough, game.SetOpening(game.Find("cock")!, 1000));
    }

    [Fact]
    public void AFaultOneKnowsIsHeardSomeTimeBeforeItIsSpokenOf()
    {
        var game = Busy();
        var engine = game.Find("engine")!;
        if (game.Cured(SteamGame.Bearing) == 0)
        {
            game.Sim.Machines.Faults.Set(engine, SteamGame.Bearing, 250);
            game.Care(engine, SteamGame.Bearing);
            for (int i = 0; i < 60 * 60 && game.Cured(SteamGame.Bearing) == 0; i++) game.Step();
        }
        Assert.Equal(1, game.Cured(SteamGame.Bearing));
        var said = new List<(long Tick, SteamNews News)>();
        game.News += n => { if (n.Text == "" || n.Text.Contains("chirps")) said.Add((game.Sim.Tick, n)); };
        game.Sim.Machines.Faults.Set(engine, SteamGame.Bearing, 199);
        long heard = 0;
        for (int i = 0; i < 90 * 60 && said.Count < 2; i++)
        {
            game.Step();
            if (heard == 0 && said.Count == 1) heard = game.Sim.Tick;
            if (heard > 0 && said.Count == 1) Assert.DoesNotContain("bearing", game.Advise().Title);
        }
        Assert.Equal(["", "The bearing chirps again."], said.Select(s => s.News.Text));
        Assert.All(said, s => Assert.True(s.News.Calls));
        Assert.InRange((said[1].Tick - said[0].Tick) / 60, 15, 20);
        Assert.Contains("bearing", game.Advise().Title);
    }

    [Fact]
    public void WhatIsDueTonightIsWhatTheEveningTakes()
    {
        var game = new SteamGame();
        var bot = new SteamBot(SteamBot.Thrifty);
        while (game.Day < 3)
        {
            if (game.Phase == SteamPhase.Night) { game.NextMorning(); continue; }
            long due = game.DueTonight;
            bot.Act(game);
            game.Step();
            if (game.Phase != SteamPhase.Night) continue;
            long paid = -game.Page.Spent.Where(s => s.What is Entry.Coal or Entry.Wages or Entry.Rent).Sum(s => s.Cents);
            Assert.InRange(paid, due - 100, due + 100); // a scuttle may have been taken in the last moment
        }
    }

    [Fact]
    public void TheAdviceStandsLongEnoughToBeReadAndSomethingHappensAllTheTime()
    {
        var game = new SteamGame();
        var reader = new Reader(game);
        var heard = new List<(long Tick, int Day, string Time)>();
        int alarms = 0;
        game.News += n =>
        {
            heard.Add((game.Sim.Tick, game.Day, game.Clock.TimeText));
            if (n.Bad) { alarms++; output.WriteLine($"day {game.Day} {game.Clock.TimeText}: {n.Text}"); }
        };
        while (game.Day < 4 && game.Phase != SteamPhase.Lost)
        {
            int day = game.Day;
            reader.Act();
            if (game.Day != day) heard.Add((game.Sim.Tick, game.Day, "dawn"));
            game.Step();
        }
        var events = heard.Concat(reader.Shown.Select(s => (s.Tick, 0, s.Title))).OrderBy(e => e.Item1).ToList();
        var gaps = events.Zip(events.Skip(1), (a, b) => (Seconds: (b.Item1 - a.Item1) / 60, b)).OrderByDescending(g => g.Seconds).ToList();
        output.WriteLine(string.Join("\n", gaps.Take(6).Select(g => $"{g.Seconds} s until second {g.b.Item1 / 60}, day {g.b.Item2} {g.b.Item3}")));
        Assert.True(gaps[0].Seconds <= 90, // 60 is the aim; the morning of day 2 has too little in it for somebody who says no to a rush
             $"{gaps[0].Seconds} s in which nothing happens");
        Assert.Equal(0, alarms); // whoever follows it does not run into trouble by that
        int gone = reader.Shown.Zip(reader.Shown.Skip(1), (a, b) => b.Tick - a.Tick).Count(t => t < 60);
        Assert.True(gone <= reader.Shown.Count / 20, $"{gone} of {reader.Shown.Count} advices were gone within a second");
    }
}

internal static class SteamDayTestHelp
{
    public static int OpeningOfMain(this SteamGame game) => game.Sim.Machines.Of(game.Find("main")!)!.Node!.Opening;
}
