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
            if (game.Phase == SteamPhase.Night && (game.Done || game.Day >= lastDay)) break;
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
    public void TheWashHouseCanBeWonInSeveralWays(string name, int lastDay)
    {
        var plan = new[] { SteamBot.Greedy, SteamBot.Thrifty, SteamBot.Cautious, SteamBot.Forgetful }.Single(p => p.Name == name);
        bool burst = false;
        var game = Play(plan, lastDay, g => burst |= g.Of("boiler").Any(b => b.Broken));
        output.WriteLine($"{name}: day {game.Day}, purse {game.Purse.Crowns}, moods {string.Join("/", game.Customers.Where(c => c.Signed).Select(c => c.Mood))}");
        Assert.True(game.Done, $"{name} is not done on day {game.Day}");
        Assert.False(burst);
        Assert.False(game.Helped);
    }

    [Fact]
    public void GreedEarnsMoreAndThriftIsDoneSooner()
    {
        var (greedy, thrifty) = (Play(SteamBot.Greedy, 5), Play(SteamBot.Thrifty, 5));
        long Income(SteamGame g) => g.Page.Sold.Sum(s => s.Cents) + g.Page.Spent.Where(s => s.What is Entry.Coal or Entry.Wages).Sum(s => s.Cents);
        Assert.True(Income(greedy) > Income(thrifty) + 1000, $"{Income(greedy)} against {Income(thrifty)} cents on the last day");
        Assert.True(thrifty.Day <= greedy.Day);
    }

    [Fact]
    public void WhoeverDoesOnlyWhatTheAdviceSaysGetsThrough()
    {
        var game = new SteamGame();
        var bot = new AdviceBot();
        while (game.Phase != SteamPhase.Lost && !(game.Phase == SteamPhase.Night && (game.Done || game.Day >= 5)))
        {
            bot.Act(game);
            game.Step();
        }
        output.WriteLine($"day {game.Day}, purse {game.Purse.Crowns}\n" + string.Join("\n", bot.Did));
        Assert.True(game.Done, $"not done on day {game.Day}");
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
        Assert.False(game.Done);
        Assert.Equal(7, game.Day);
    }

    [Fact]
    public void ThreeCustomersAreMoreThanOneFireCanDoAndThatShowsInTheMangles()
    {
        var game = Play(SteamBot.Thrifty with { Buys = ["engine", "regulators"] }, 3);
        Assert.False(game.Done);
        var mangles = game.Page.Sold.Single(s => s.Title == "Mangles");
        Assert.InRange(mangles.Share, 300, 940);
        Assert.DoesNotContain(game.Of("boiler"), b => b.Broken);
    }

    [Fact]
    public void OnTheFirstMorningTheClockWaitsForTheFirstSteam()
    {
        var game = new SteamGame();
        Seconds(game, 120);
        Assert.Equal("06:30", game.Clock.TimeText);
        Assert.Equal(0, game.Customer("copper_1").Complaints);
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
        var copper = game.Customer("copper_1");
        int mood = copper.Mood;
        game.SetOpening(game.Find("main")!, 0);
        Seconds(game, 40);
        Assert.Equal(1, copper.Complaints);
        Assert.Equal(Service.Badly, copper.Service);
        Seconds(game, 60);
        Assert.True(copper.Away);
        Assert.True(copper.Mood < mood);
        while (game.Phase == SteamPhase.Day) game.Step();
        Assert.True(game.NextMorning());
        Assert.False(copper.Away);
        Assert.Equal(0, copper.Complaints);
    }

    [Fact]
    public void NothingIsBoughtOnCreditAndWhatIsLockedSaysSo()
    {
        var game = new SteamGame();
        var engine = new BuildOrder(new BuildItem("small_engine", new(15, 1, 15), 0));
        Assert.Equal(BuildReason.NotUnlocked, game.Sim.Building.Build(engine).First);
        Seconds(game, 120, new SteamBot(SteamBot.Idle));
        Assert.True(game.IsUnlocked("small_engine"));
        if (game.Purse.Free < 45) Assert.False(game.Sim.Building.Build(engine).Ok);
        while (game.Purse.Free < 45) game.Step();
        long before = game.Purse.Cents;
        Assert.True(game.Sim.Building.Build(engine).Ok);
        Assert.Equal(before - 4500, game.Purse.Cents);
        Assert.Equal(SteamGame.NoMoney, game.BuyDrawing("exhaust_heater"));
        Assert.False(game.IsUnlocked("exhaust_heater"));
        // What came with the works is not for sale.
        var boiler = game.Sim.Building.ThingOf(game.Of("boiler").First().Entity!);
        if (boiler != null) Assert.False(game.Sim.Building.TakeDown(new[] { boiler }).Ok);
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
