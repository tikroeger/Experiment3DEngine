using Sim;
using Steam;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>The steam game: that the first level can be won in more than one way and not by doing nothing, and that money, customers and saves are right.</summary>
public class SteamTests(ITestOutputHelper output)
{
    private static SteamGame Play(SteamBot.Plan plan, int lastDay, Action<SteamGame>? each = null)
    {
        var game = new SteamGame();
        var bot = new SteamBot(plan);
        while (game.Phase != SteamPhase.Lost)
        {
            each?.Invoke(game);
            if (game.Phase == SteamPhase.Night && (game.Praised || game.Day >= lastDay)) break;
            bot.Act(game);
            game.Step();
        }
        return game;
    }

    private static void Seconds(SteamGame game, int seconds, SteamBot? bot = null)
    {
        for (int i = 0; i < seconds * 60; i++)
        {
            bot?.Act(game);
            game.Step();
        }
    }

    private static byte[] Saved(SteamGame game)
    {
        using var file = new MemoryStream();
        game.Save(file);
        return file.ToArray();
    }

    public static TheoryData<string, int> Winners => new() { { "greedy", 4 }, { "thrifty", 4 }, { "cautious", 5 }, { "forgetful", 5 } };

    [Theory, MemberData(nameof(Winners))]
    public void TheYardCanBeWonInSeveralWays(string name, int lastDay)
    {
        var plan = new[] { SteamBot.Greedy, SteamBot.Thrifty, SteamBot.Cautious, SteamBot.Forgetful }.Single(p => p.Name == name);
        bool burst = false;
        var game = Play(plan, lastDay, g => burst |= g.Of("boiler").Any(b => b.Broken));
        output.WriteLine($"{name}: day {game.Day}, purse {game.Purse.Crowns}, moods {string.Join("/", game.Customers.Where(c => c.Signed).Select(c => c.Mood))}");
        Assert.True(game.Praised, $"{name} is not done on day {game.Day}");
        Assert.False(burst);
        Assert.False(game.Helped);
    }

    [Fact]
    public void GreedEarnsMoreAndThriftIsDoneSooner()
    {
        // One day alone says little, for each has its own rushes: so three days are counted, after both have bought what they wanted.
        (long Income, int DoneOn) Six(SteamBot.Plan plan)
        {
            var game = new SteamGame();
            var bot = new SteamBot(plan);
            long income = 0;
            int done = 0;
            while (true)
            {
                Assert.NotEqual(SteamPhase.Lost, game.Phase);
                if (game.Phase == SteamPhase.Night)
                {
                    if (game.Praised && done == 0) done = game.Day;
                    if (game.Day > 3) income += game.Page.Sold.Sum(s => s.Cents) + game.Page.Spent.Where(s => s.What is Entry.Coal or Entry.Wages or Entry.Rent).Sum(s => s.Cents);
                    if (game.Day == 6) return (income, done);
                }
                bot.Act(game);
                game.Step();
            }
        }
        var (greedy, thrifty) = (Six(SteamBot.Greedy), Six(SteamBot.Thrifty));
        output.WriteLine($"greedy {greedy}, thrifty {thrifty}");
        Assert.True(greedy.Income > thrifty.Income + 1000, $"{greedy.Income} against {thrifty.Income} cents in three days");
        Assert.InRange(thrifty.DoneOn, 1, greedy.DoneOn);
    }

    [Fact]
    public void WhoeverDoesOnlyWhatTheAdviceSaysGetsThrough()
    {
        var game = new SteamGame();
        var bot = new AdviceBot();
        while (game.Phase != SteamPhase.Lost && !(game.Phase == SteamPhase.Night && (game.Praised || game.Day >= 5)))
        {
            bot.Act(game);
            game.Step();
        }
        output.WriteLine($"day {game.Day}, purse {game.Purse.Crowns}\n" + string.Join("\n", bot.Did));
        Assert.True(game.Praised, $"not done on day {game.Day}");
        Assert.DoesNotContain(bot.Did, d => d.Contains(": no", StringComparison.Ordinal));
        Assert.True(bot.Did.Count(d => d == "Coal on the fire") <= 3, "more than three times the shovel");
    }

    [Fact]
    public void ABoilerThatHasBurstCanBeMendedEvenByAFirmInDebt()
    {
        var game = new SteamGame();
        Seconds(game, 60, new SteamBot(SteamBot.Idle));
        var boiler = game.Of("boiler").First();
        game.Sim.Machines.Hit(boiler.Entity!, 1000);
        Assert.True(boiler.Broken);
        game.Purse.Cents = -1000;
        var advice = game.Advise();
        Assert.True(advice.Urgent);
        Assert.True(advice.Do!().IsNone);
        Assert.False(boiler.Broken);
        Assert.Equal(-1000 - 100 * game.MendCost(boiler.Entity!), game.Purse.Cents);
        Assert.False(game.Mend(boiler.Entity!).IsNone);
    }

    [Fact]
    public void WhoeverDoesNothingAfterTheFirstDayIsNeverDone()
    {
        var game = Play(SteamBot.Idle, 7);
        Assert.False(game.Praised);
        Assert.Equal(7, game.Day);
    }

    [Fact]
    public void ThreeCustomersAreMoreThanOneFireCanDoAndThatShowsInTheShaft()
    {
        var game = Play(SteamBot.Thrifty with { Buys = ["regulators"] }, 3);
        Assert.False(game.Praised);
        var joinery = game.Page.Sold.Single(s => s.Title == "Printing-house");
        Assert.InRange(joinery.Share, 300, 940);
        Assert.DoesNotContain(game.Of("boiler"), b => b.Broken);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(17.5)]
    [InlineData(22)] // in the evening
    public void NobodyGetsByWithOneBareBoilerWheneverTheySign(double hour)
    {
        var game = new SteamGame();
        var bot = new SteamBot(SteamBot.Thrifty with { Signs = [], Buys = ["regulators"] });
        while (!(game.Phase == SteamPhase.Night && game.Day == 4))
        {
            if (game.Phase == SteamPhase.Night || game.Clock.TimeOfDay >= hour * 3600)
                foreach (var c in game.Customers.Where(c => c.Name != "fair" && game.IsOffered(c))) game.Accept(c);
            if (game.Phase == SteamPhase.Night && game.Day > 1) Assert.InRange(game.Page.Sold.Single(s => s.Title == "Printing-house").Share, 600, 930);
            bot.Act(game);
            game.Step();
        }
        Assert.False(game.Praised);
    }

    [Fact]
    public void OnTheFirstMorningTheClockWaitsForTheFirstSteam()
    {
        var game = new SteamGame();
        Seconds(game, 120);
        Assert.Equal("06:30", game.Clock.TimeText);
        Assert.Equal(0, game.Customer("joinery").Complaints);
        Assert.Equal(4000, game.Purse.Cents);
        game.SetOpening(game.Find("fire")!, 1000);
        game.Stoke(game.Find("fire")!);
        game.SetOpening(game.Find("main")!, 1000);
        Seconds(game, 60);
        Assert.False(game.Clock.Paused);
        Assert.True(game.Purse.Cents > 4000);
    }

    [Fact]
    public void ACustomerWhoGetsNothingComplainsAndIsAwayUntilTomorrow()
    {
        var game = new SteamGame();
        var bot = new SteamBot(SteamBot.Idle);
        Seconds(game, 120, bot);
        var joiners = game.Customer("joinery");
        int mood = joiners.Mood;
        game.SetOpening(game.Find("main")!, 0);
        Seconds(game, 60); // the wheels run on for a while
        Assert.Equal(1, joiners.Complaints);
        Assert.Equal(Service.Badly, joiners.Service);
        Seconds(game, 60);
        Assert.True(joiners.Away);
        Assert.True(joiners.Mood < mood);
        while (game.Phase == SteamPhase.Day) game.Step();
        Assert.True(game.NextMorning());
        Assert.False(joiners.Away);
        Assert.Equal(0, joiners.Complaints);
    }

    [Fact]
    public void NothingIsBoughtOnCreditAndWhatIsLockedSaysSo()
    {
        var game = new SteamGame();
        int cost = game.Things["slide_engine"].Cost;
        var engine = new BuildOrder(new BuildItem("slide_engine", new(15, 1, 10), 3));
        Assert.Equal(BuildReason.NotUnlocked, game.Sim.Building.Build(engine).First);
        Seconds(game, 400, new SteamBot(SteamBot.Idle));
        Assert.True(game.IsUnlocked("slide_engine"));
        if (game.Purse.Free < cost) Assert.False(game.Sim.Building.Build(engine).Ok);
        while (game.Purse.Free < cost) game.Step();
        long before = game.Purse.Cents;
        Assert.True(game.Sim.Building.Build(engine).Ok);
        Assert.Equal(before - 100 * cost, game.Purse.Cents);
        // What came with the works is not for sale.
        var boiler = game.Sim.Building.ThingOf(game.Of("boiler").First().Entity!);
        if (boiler != null) Assert.False(game.Sim.Building.TakeDown(new[] { boiler }).Ok);
    }

    [Fact]
    public void WhoeverSignsInTheMiddleOfADayDoesNotCountBeforeTheNext()
    {
        var game = new SteamGame();
        var bot = new SteamBot(SteamBot.Thrifty with { Signs = [] });
        var weavers = game.Customer("weavers");
        while (game.Phase == SteamPhase.Day)
        {
            if (game.Clock.TimeOfDay >= 17 * 3600 && game.IsOffered(weavers)) Assert.True(game.Accept(weavers).IsNone);
            bot.Act(game);
            game.Step();
        }
        Assert.True(weavers.Late && weavers.GotToday * 1000 >= weavers.WantedToday * Customer.Enough, "it was served well for its hour");
        Assert.False(weavers.GoodDay);
        var other = new SteamGame();
        other.Load(new MemoryStream(Saved(game)));
        Assert.False(other.Customer("weavers").GoodDay);
        // In the evening it is early for tomorrow.
        var printers = game.Customer("printers");
        Assert.True(game.Accept(printers).IsNone);
        Assert.False(printers.Late);
        Assert.DoesNotContain(game.Page.Sold, s => s.Title == printers.Def.Title);
        game.NextMorning();
        Assert.False(weavers.Late);
    }

    /// <summary>One can buy a thing that is joined to nothing, and it only stands there: this is about the places the fitter has chalked.</summary>
    [Fact]
    public void WhatIsBuiltWhereItIsChalkedWorks()
    {
        var game = new SteamGame();
        var bot = new SteamBot(SteamBot.Greedy with { Buys = ["heater", "boiler", "engine", "regulators", "third_regulator"] });
        game.Purse.Cents = 40_000;
        bool whole = false;
        for (int i = 0; i < 700 * 60; i++)
        {
            if (!whole || game.Phase == SteamPhase.Night) bot.Act(game);
            game.Step();
            if (whole || !game.Sets.All(game.IsBuilt)) continue;
            whole = true; // from here on the regulators do it, and the old engine is kept half open for the heater on top of it
            game.SetOpening(game.Of(SteamDefs.SmallEngine).First().Entity!, 500);
        }
        Assert.All(game.Sets, s => Assert.True(game.IsBuilt(s), s.Name));
        foreach (string thing in new[] { SteamDefs.SmallEngine, SteamDefs.NewEngine, SteamDefs.Heater }) Assert.All(game.Of(thing), m => Assert.True(m.Node!.TotalCycles > 1000, $"{thing}: {m.Node!.TotalCycles}"));
        Assert.All(game.Of("firebox"), f => Assert.True(game.HolderOf(f) != null && f.Node!.TotalCycles > 20));
        Assert.True(game.Peak() <= game.Makes);
        Assert.All(game.Customers.Where(c => c.Signed && c.Open), c => Assert.True(c.Share >= Customer.Enough, $"{c.Name} {c.Share}"));
    }

    [Fact]
    public void WhatIsBoughtInTheEveningIsOnThePageOfThatDay()
    {
        var game = new SteamGame();
        Seconds(game, 120, new SteamBot(SteamBot.Idle));
        Assert.False(game.Clock.Paused);
        while (game.Phase == SteamPhase.Day) game.Step();
        long purse = game.Purse.Cents, built = game.Page.Spent.Where(s => s.What == Entry.Built).Sum(s => s.Cents);
        Assert.True(game.Sim.Building.Build(new BuildOrder(new BuildItem("whistle", new(8, 5, 7), 0))).Ok);
        Assert.Equal(built - 200, game.Page.Spent.Single(s => s.What == Entry.Built).Cents);
        Assert.Equal(purse - 200, game.Purse.Cents);
        var other = new SteamGame();
        other.Load(new MemoryStream(Saved(game)));
        Assert.Equal(game.Page.Spent, other.Page.Spent);
        game.NextMorning();
        Assert.Empty(game.Page.Spent);
    }

    [Fact]
    public void TheTownHelpsOnceAndIsPaidBackOutOfWhatIsEarned()
    {
        var game = new SteamGame();
        var bot = new SteamBot(SteamBot.Idle);
        Seconds(game, 60, bot);
        game.Purse.Cents = -9000;
        while (game.Phase == SteamPhase.Day) { bot.Act(game); game.Step(); }
        Assert.Equal(SteamPhase.Night, game.Phase);
        Assert.True(game.Helped && game.Purse.Cents == 0);
        long owed = game.Purse.Owed;
        Assert.True(owed > 6000);
        game.NextMorning();
        Seconds(game, 60);
        long earned = game.Customers.Sum(c => c.CentsToday);
        Assert.True(earned > 0);
        Assert.InRange(owed - game.Purse.Owed, earned / 3 - 60, earned / 3); // (paid cent by cent; no cent is split)
        game.Purse.Cents = -9000;
        while (game.Phase == SteamPhase.Day) game.Step();
        Assert.Equal(SteamPhase.Lost, game.Phase);
        Assert.False(game.NextMorning());
    }

    [Fact]
    public void TheSameDayIsTheSameDayAgain()
    {
        var (a, b) = (new SteamGame(), new SteamGame());
        Seconds(a, 300, new SteamBot(SteamBot.Greedy));
        Seconds(b, 300, new SteamBot(SteamBot.Greedy));
        Assert.Equal(Saved(a), Saved(b));
    }

    [Theory]
    [InlineData(20)]  // before the first steam
    [InlineData(250)] // with the engine
    [InlineData(400)] // the page of the first day
    public void ASavedDayGoesOnAsItWould(int seconds)
    {
        var game = new SteamGame();
        var bot = new SteamBot(SteamBot.Cautious);
        for (int i = 0; i < seconds * 60 && game.Phase == SteamPhase.Day; i++) { bot.Act(game); game.Step(); }
        byte[] file = Saved(game);
        var other = new SteamGame();
        other.Load(new MemoryStream(file));
        Assert.Equal(file, Saved(other));
        Assert.Equal(game.Phase, other.Phase);
        if (game.Phase == SteamPhase.Night)
        {
            Assert.Equal(game.Page.Sold, other.Page.Sold);
            Assert.Equal(game.Page.Heat, other.Page.Heat);
            Assert.True(game.NextMorning() && other.NextMorning());
        }
        Seconds(game, 60);
        Seconds(other, 60);
        Assert.Equal(Saved(game), Saved(other));
    }

    [Fact]
    public void ABadSaveLeavesTheDayAsItIs()
    {
        var game = new SteamGame();
        Seconds(game, 60, new SteamBot(SteamBot.Idle));
        byte[] file = Saved(game);
        Assert.ThrowsAny<IOException>(() => game.Load(new MemoryStream(file.AsSpan(0, file.Length / 2).ToArray())));
        Assert.Equal(file, Saved(game));
    }
}
