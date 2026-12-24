using Sim;
using SnowDay;
using Xunit.Abstractions;

namespace Sim.Tests;

public class SnowDayTests
{
    internal static void PlayWithBot(SnowDayGame game, int maxTicks = 60 * 60 * 7, bool jobs = false)
    {
        for (int i = 0; i < maxTicks && game.Phase != Phase.DayEnd; i++)
        {
            SnowBot.Act(game, jobs);
            game.Step();
        }
    }

    private static long SnowOnRoute(SnowDayGame game)
    {
        long sum = 0;
        for (int z = SmallHouse.PavementZ + 1; z < SmallHouse.HouseZ0; z++)
            sum += game.World.GetFill(new Int3(SmallHouse.DoorX, 1, z)).Amt;
        return sum;
    }

    [Fact]
    public void FirstMorningStartsSnowedInWithAClearRoad()
    {
        var game = new SnowDayGame();
        Assert.Equal(Phase.Morning, game.Phase);
        Assert.Equal(1, game.Day);
        Assert.Equal(Home.Level.Bed, game.Dad.Cell);
        Assert.Equal(game.MaxEnergy, game.Energy);
        Assert.Equal("06:30", SnowDayGame.FormatClock(game.Clock));

        // No walking out without digging, but the route exists once the snow is gone.
        Assert.Null(Nav.FindPath(game.World, Home.Level.Bed, Home.Level.BusStop));
        Assert.NotNull(Nav.FindPath(game.World, Home.Level.Bed, Home.Level.BusStop, ignoreFill: true));

        // Road ploughed, pavement ridged, nothing indoors.
        Assert.Equal((byte)0, game.World.GetFill(new Int3(10, 1, 3)).Amt);
        Assert.True(game.World.GetFill(new Int3(10, 1, SmallHouse.PavementZ)).Amt > 150);
        Assert.Equal((byte)0, game.World.GetFill(Home.Level.Bed).Amt);
        Assert.Equal(0, game.Sim.Materials.AwakeCount);
    }

    [Fact]
    public void BotDigsOutAndCatchesTheBusOnDayOne()
    {
        var game = new SnowDayGame();
        PlayWithBot(game);

        Assert.Equal(Phase.DayEnd, game.Phase);
        var summary = game.Summary!.Value;
        Assert.True(summary.Arrived);
        Assert.True(summary.ArrivalClock < SnowDayGame.WorkStart, $"arrived at {SnowDayGame.FormatClock(summary.ArrivalClock)}");
        Assert.Equal(9.0, summary.HoursWorked, 6);
        Assert.Equal(90, summary.Wage);
        Assert.Equal(90 - SnowDayGame.Upkeep, game.Money);
        Assert.True(game.Energy < game.MaxEnergy); // it cost something
        Assert.True(Home.Level.IsBusStop(game.Dad.Cell));
    }

    [Fact]
    public void ScoopsCostEnergyAndAnExhaustedDadStopsUntilHeRests()
    {
        var game = new SnowDayGame();
        var snowAtDoor = new Int3(SmallHouse.DoorX, 1, SmallHouse.HouseZ0 - 1);
        Assert.True(game.World.GetFill(snowAtDoor).Amt > 0);
        Assert.True(game.Sim.OrderShovel(game.Dad, snowAtDoor));
        for (int i = 0; i < 60 * 20 && (game.Dad.Moving || game.Dad.ShovelTarget != null); i++) game.Step();
        Assert.True(game.Energy <= game.MaxEnergy - SnowDayGame.ScoopEnergy);

        // Dig until exhausted.
        for (int i = 0; i < 60 * 60 * 3 && game.Energy >= SnowDayGame.ScoopEnergy; i++)
        {
            if (!game.Dad.Moving && game.Dad.ShovelTarget == null) SnowBot.Act(game);
            if (game.Phase != Phase.Morning) return; // made it out before running dry: nothing more to check
            game.Step();
        }
        game.Step();
        Assert.False(game.Dad.CanWork);
        Assert.False(game.Sim.OrderShovel(game.Dad, snowAtDoor + new Int3(0, 0, -3)));

        // Rest indoors.
        game.Sim.Teleport(game.Dad, Home.Level.Bed);
        double before = game.Energy;
        for (int i = 0; i < 60 * 30; i++) game.Step();
        Assert.True(game.Energy > before + 10);
        Assert.True(game.Dad.CanWork);
    }

    [Fact]
    public void StayingInBedMeansNoWageButTheBillsStillCome()
    {
        var game = new SnowDayGame();
        for (int i = 0; i < 60 * 60 * 7 && game.Phase == Phase.Morning; i++) game.Step();
        var summary = game.Summary!.Value;
        Assert.False(summary.Arrived);
        Assert.Equal(0, summary.Wage);
        Assert.Equal(-SnowDayGame.Upkeep, game.Money);
        Assert.Equal("12:00", SnowDayGame.FormatClock(summary.ArrivalClock));
    }

    [Fact]
    public void ArrivingLateEarnsLess()
    {
        var game = new SnowDayGame();
        while (game.Clock < 8 * 60 + 30) game.Step(); // dawdle
        PlayWithBot(game);
        var summary = game.Summary!.Value;
        Assert.True(summary.Arrived);
        Assert.InRange(summary.Wage, 60, 85);
    }

    [Fact]
    public void TheTimetableSaysWhichBusCanStillBeCaught()
    {
        Assert.Equal(480, BusService.Next(400));
        Assert.Equal(480, BusService.Next(480));
        Assert.Equal(480, BusService.Next(481)); // still standing there
        Assert.Equal(500, BusService.Next(481.1));
        Assert.Equal(520, BusService.Next(501.5));

        Assert.Null(BusService.Position(470));
        Assert.InRange(BusService.Position(478)!.Value, -1, -0.01);
        Assert.Equal(0, BusService.Position(480)!.Value, 6);
        Assert.InRange(BusService.Position(482)!.Value, 0.01, 1);
        Assert.Null(BusService.Position(490));
        Assert.InRange(BusService.Position(499)!.Value, -1, -0.01);
    }

    [Fact]
    public void AnEarlyDadWaitsForTheBusWithoutMuchDelay()
    {
        var game = new SnowDayGame();
        while (game.Phase == Phase.Morning) { SnowBot.Act(game); game.Step(); }
        Assert.Equal(Phase.Waiting, game.Phase);
        Assert.Equal(480, game.NextBus);
        Assert.False(game.Late);

        int ticks = 0;
        while (game.Phase == Phase.Waiting) { game.Step(); ticks++; }
        Assert.Equal(Phase.Riding, game.Phase);
        Assert.InRange(game.Clock, 480, 481);
        while (game.Phase == Phase.Riding) { game.Step(); ticks++; }
        Assert.InRange(ticks, 60, 60 * 12); // seconds, not the half hour on the clock
        Assert.Equal(480, game.Summary!.Value.Bus);
    }

    [Fact]
    public void MissingTheBusCostsWagesUntilTheNextOne()
    {
        var game = new SnowDayGame();
        while (game.Clock < 480) game.Step();
        Assert.False(game.Late);
        while (game.Clock < 482) game.Step();
        Assert.True(game.Late);
        Assert.Equal(500, game.NextBus);
        Assert.Equal(3, game.WagesLost);

        PlayWithBot(game);
        var summary = game.Summary!.Value;
        Assert.True(summary.Bus >= summary.ArrivalClock - BusService.Dwell);
        Assert.Equal(SnowDayGame.Wage(summary.Bus!.Value), summary.Wage);
        Assert.Equal(90 - game.WagesLost, summary.Wage);
    }

    [Fact]
    public void UpgradesAreBoughtBetweenDaysAndTakeEffect()
    {
        var game = new SnowDayGame();
        Assert.False(game.Buy(Upgrade.Shovel)); // not during the morning
        PlayWithBot(game);
        Assert.Equal(60, game.Money);

        Assert.Equal(60, game.NextCost(Upgrade.Shovel));
        Assert.False(game.Buy(Upgrade.Thermos)); // 90: too dear
        Assert.True(game.Buy(Upgrade.Shovel));
        Assert.Equal(0, game.Money);
        Assert.False(game.Buy(Upgrade.Shovel));

        game.Sleep();
        Assert.Equal(2, game.Day);
        Assert.Equal(Phase.Morning, game.Phase);
        Assert.Equal(SnowDayGame.ShovelSizes[1], game.Dad.ShovelSize);
        Assert.Equal(Home.Level.Bed, game.Dad.Cell);
        Assert.Equal(game.MaxEnergy, game.Energy);
    }

    [Fact]
    public void EachNightBuriesTheClearedPathAgain()
    {
        var game = new SnowDayGame();
        PlayWithBot(game);
        long cleared = SnowOnRoute(game);
        game.Sleep();
        Assert.True(SnowOnRoute(game) > cleared + 300);
        Assert.Null(Nav.FindPath(game.World, Home.Level.Bed, Home.Level.BusStop));
    }

    [Fact]
    public void AWeekCanBePlayedThroughByTheBot()
    {
        var game = new SnowDayGame();
        int arrivals = 0;
        for (int day = 1; day <= 7; day++)
        {
            PlayWithBot(game, jobs: true);
            Assert.Equal(Phase.DayEnd, game.Phase);
            if (game.Summary!.Value.Arrived) arrivals++;
            // Spend on the shovel first, then the thermos.
            while (game.Buy(Upgrade.Shovel) || game.Buy(Upgrade.Thermos)) { }
            game.Sleep();
        }
        Assert.Equal(8, game.Day);
        Assert.True(arrivals == 5, $"only {arrivals} of 5 working days reached the bus");
        Assert.True(game.ShovelLevel >= 2);
    }

    [Fact]
    public void TheGameIsDeterministic()
    {
        (int, double, int) Run()
        {
            var game = new SnowDayGame();
            PlayWithBot(game);
            game.Sleep();
            PlayWithBot(game);
            return (game.Money, game.Summary!.Value.ArrivalClock, game.Dad.Cell.X);
        }
        Assert.Equal(Run(), Run());
    }
}

/// <summary>
/// Measures the difficulty curve with the bot. The arrival time and scoops of each day are
/// written to the test output (`dotnet test --logger "console;verbosity=detailed"`).
/// </summary>
public abstract class SnowBalance(ITestOutputHelper output)
{
    protected ITestOutputHelper Output { get; } = output;

    protected static IEnumerable<DaySummary> WorkingDays(DaySummary[] days) => days.Where(d => !Calendar.IsWeekend(d.Day));

    protected DaySummary[] Play(int days, bool upgrades, bool jobs = false)
    {
        var game = new SnowDayGame();
        int scoops = 0;
        game.Sim.Scooped += (agent, _) => { if (agent == game.Dad) scoops++; };
        var result = new DaySummary[days];
        for (int day = 0; day < days; day++)
        {
            scoops = 0;
            double lowest = game.Energy;
            while (game.Phase != Phase.DayEnd)
            {
                SnowBot.Act(game, jobs);
                game.Step();
                lowest = Math.Min(lowest, game.Energy);
            }
            var s = result[day] = game.Summary!.Value;
            Output.WriteLine($"day {s.Day,2} {Calendar.Weekday(s.Day).ToString()[..3]} {Calendar.WeatherOn(s.Day),-8}  {(s.Arrived ? SnowDayGame.FormatClock(s.ArrivalClock) : Calendar.IsWeekend(s.Day) ? "free " : "never")}  scoops {scoops,3}  " +
                $"lowest energy {lowest,3:0}/{game.MaxEnergy:0}  jobs {s.JobPay,2}  money {game.Money,4}  shovel {game.ShovelLevel + 1}  thermos {game.ThermosLevel + 1}");
            while (upgrades && (game.Buy(Upgrade.Shovel) || game.Buy(Upgrade.Thermos))) { }
            game.Sleep();
        }
        return result;
    }
}

public class SnowBalanceWithoutUpgrades(ITestOutputHelper output) : SnowBalance(output)
{
    [Fact]
    public void StartsComfortableAndGetsTight()
    {
        var days = Play(14, upgrades: false);
        Assert.InRange(days[0].ArrivalClock, 7 * 60 + 15, 7 * 60 + 40);
        // From day 4 at least three working days are late, but never hopeless.
        Assert.True(WorkingDays(days).Count(d => d.Day >= 4 && d.ArrivalClock > SnowDayGame.WorkStart) >= 3);
        Assert.All(WorkingDays(days), d => Assert.True(d.Arrived, $"day {d.Day} never reached the bus"));
    }
}

public class SnowBalanceWithUpgrades(ITestOutputHelper output) : SnowBalance(output)
{
    [Fact]
    public void AlwaysLeaveAFairChanceToBeOnTime()
    {
        var days = Play(14, upgrades: true);
        Assert.All(WorkingDays(days), d => Assert.True(d.Arrived && d.ArrivalClock <= 7 * 60 + 50, $"day {d.Day}: {SnowDayGame.FormatClock(d.ArrivalClock)}"));
    }
}

public class SnowBalanceWithJobs(ITestOutputHelper output) : SnowBalance(output)
{
    [Fact]
    public void JobsAreWorthTheEffortButNotFree()
    {
        var days = Play(14, upgrades: true, jobs: true);
        Output.WriteLine($"earned with jobs: {days.Sum(d => d.JobPay)}");
        Assert.True(days.Count(d => d.JobPay > 0) >= 7, "hardly any job can be done");
        Assert.True(days.Count(d => d.JobPay == 0) >= 3, "every job can be done with ease");
        Assert.All(WorkingDays(days), d => Assert.True(d.Bus == SnowDayGame.WorkStart, $"day {d.Day}: late because of a job"));
    }
}

/// <summary>Gadgets and jobs; a class of its own so that it runs in parallel with the rest.</summary>
public class SnowGadgetAndJobTests
{
    private static void PlayWithBot(SnowDayGame game) => SnowDayTests.PlayWithBot(game);

    /// <summary>Plays days until there is money for something, buys it and goes to bed.</summary>
    private static SnowDayGame GameWith(Upgrade upgrade)
    {
        var game = new SnowDayGame();
        while (true)
        {
            PlayWithBot(game);
            bool bought = game.Buy(upgrade);
            game.Sleep();
            if (!bought) continue;
            while (game.Weekend || game.Weather != Weather.Calm) { PlayWithBot(game); game.Sleep(); }
            return game;
        }
    }

    [Fact]
    public void SaltMeltsAPatchOverTimeAndNothingElse()
    {
        var game = GameWith(Upgrade.Salt);
        Assert.Equal(1, game.Salt);
        var spot = new Int3(SmallHouse.DoorX, 1, SmallHouse.HouseZ0 - 2);
        Assert.False(game.ThrowSalt(spot.X, spot.Z)); // too far from the bed
        game.Sim.Teleport(game.Dad, new Int3(SmallHouse.DoorX, 1, SmallHouse.HouseZ0));
        Assert.False(game.ThrowSalt(SmallHouse.DoorX - 1, SmallHouse.HouseZ0 + 1)); // indoors
        game.Sim.Teleport(game.Dad, new Int3(18, 1, SmallHouse.HouseZ0));
        Assert.False(game.ThrowSalt(18, SmallHouse.HouseZ0 - 2)); // through the wall
        game.Sim.Teleport(game.Dad, new Int3(SmallHouse.DoorX, 1, SmallHouse.HouseZ0));
        Assert.Equal(1, game.Salt);

        long Snow() => Enumerable.Range(1, 4).Sum(y => (long)game.World.GetFill(new Int3(spot.X, y, spot.Z)).Amt);
        var far = new Int3(5, 1, 20);
        long before = Snow(), farBefore = game.World.GetFill(far).Amt;
        double energy = game.Energy;
        Assert.True(game.ThrowSalt(spot.X, spot.Z));
        Assert.Equal(0, game.Salt);
        Assert.False(game.ThrowSalt(spot.X, spot.Z)); // none left
        Assert.Equal(before, Snow()); // it takes time

        double start = game.Clock;
        while (game.Clock < start + SnowDayGame.SaltMinutes + 1) game.Step();
        Assert.True(Snow() < before - 60, $"{before} -> {Snow()}");
        Assert.Equal(farBefore, (long)game.World.GetFill(far).Amt);
        Assert.Equal(energy, game.Energy);
        Assert.Empty(game.Salted);
    }

    [Fact]
    public void BootsCrossDeeperSnowButItIsTiring()
    {
        var plain = new SnowDayGame();
        var booted = GameWith(Upgrade.Boots);
        Assert.Equal(SnowDayGame.BootsBonus[1], booted.Dad.WadeBonus);
        var next = Home.Level.Bed + new Int3(0, 0, -1);
        foreach (var game in new[] { plain, booted })
            game.World.SetFill(next, game.World.Materials.Id("snow"), 130);

        Assert.False(plain.Sim.OrderMove(plain.Dad, next));
        Assert.True(booted.Sim.OrderMove(booted.Dad, next));
        double energy = booted.Energy;
        while (booted.Dad.Moving) booted.Step();
        Assert.Equal(next, booted.Dad.Cell);
        Assert.Equal(energy - SnowDayGame.WadeEnergy, booted.Energy, 1);

        // They save digging, but the way to the bus is never free.
        int scoops = 0;
        booted.Sim.Scooped += (agent, _) => { if (agent == booted.Dad) scoops++; };
        PlayWithBot(booted);
        Assert.True(booted.Summary!.Value.Arrived);
        Assert.InRange(scoops, 5, 40);
    }

    [Fact]
    public void TheSnowBlowerIsFastButBurnsFuel()
    {
        var game = GameWith(Upgrade.Blower);
        Assert.Equal(SnowDayGame.FuelTank, game.Fuel);
        Assert.False(game.UsingBlower);
        while (game.Clock < SnowDayGame.QuietUntil) game.Step();
        Assert.True(game.UseBlower(true));
        Assert.Equal(SnowDayGame.BlowerReach, game.Dad.ThrowReach);

        int scoops = 0;
        game.Sim.Scooped += (agent, _) => { if (agent == game.Dad) scoops++; };
        PlayWithBot(game);
        Assert.InRange(scoops, 1, 20);
        Assert.Equal(SnowDayGame.FuelTank - scoops, game.Fuel);
        Assert.Equal(0, game.Fine);
        Assert.True(game.Summary!.Value.ArrivalClock < 7 * 60 + 30); // half an hour after switching it on

        Assert.True(game.Buy(Upgrade.Fuel));
        Assert.Equal(SnowDayGame.FuelTank, game.Fuel);
        Assert.False(game.Buy(Upgrade.Fuel));
        Assert.False(game.Buy(Upgrade.Blower));
    }

    [Fact]
    public void BlowingSnowTooEarlyCostsOneFine()
    {
        var game = GameWith(Upgrade.Blower);
        int money = game.Money;
        Assert.True(game.UseBlower(true));
        PlayWithBot(game);
        Assert.Equal(SnowDayGame.NoiseFine, game.Fine);
        Assert.Equal(money + game.Summary!.Value.Wage - SnowDayGame.Upkeep - SnowDayGame.NoiseFine, game.Money);
        game.Sleep();
        Assert.Equal(0, game.Fine);
        Assert.False(game.UsingBlower);
        Assert.Equal(SnowDayGame.ShovelSizes[0], game.Dad.ShovelSize);
        Assert.Equal(SnowDayGame.ShovelReach, game.Dad.ThrowReach);
    }

    [Fact]
    public void AJobPaysOnceWhenItsPlaceIsClearAndCocoaHelps()
    {
        var game = new SnowDayGame();
        Assert.Empty(game.Board.Jobs); // the first day is for learning
        PlayWithBot(game);
        game.Sleep();

        var job = Assert.Single(game.Board.Jobs);
        Assert.Equal(0, job.CellsDone);
        Assert.True(game.Board.Accept(job));
        Assert.False(game.Board.Accept(job));
        Assert.Equal([job], game.Board.Unfinished);
        foreach (var cell in job.Place)
        {
            game.World.SetFill(cell, 0, 0);
            game.World.SetFill(cell + Int3.Up, 0, 0);
        }
        int money = game.Money;
        Assert.Empty(game.Board.Unfinished);
        for (int i = 0; i < 60; i++) game.Step();
        Assert.Equal(JobState.Done, job.State);
        Assert.Equal(money + job.Pay, game.Money);
        Assert.Equal(game.MaxEnergy, game.Energy); // cocoa never overfills
        for (int i = 0; i < 600; i++) game.Step();
        Assert.Equal(money + job.Pay, game.Money);
        PlayWithBot(game);
        Assert.Equal(job.Pay, game.Summary!.Value.JobPay);
    }

    [Fact]
    public void ABrokenPromiseIsRememberedButAnIgnoredOfferIsNot()
    {
        (Job, SnowDayGame) DayTwo()
        {
            var game = new SnowDayGame();
            PlayWithBot(game);
            game.Sleep();
            return (Assert.Single(game.Board.Jobs), game);
        }
        void NextDays(SnowDayGame game, int days)
        {
            for (int i = 0; i < days; i++) { PlayWithBot(game); game.Sleep(); }
        }

        var (ignored, relaxed) = DayTwo();
        NextDays(relaxed, 2);
        Assert.Equal(ignored.Client, Assert.Single(relaxed.Board.Jobs).Client);

        var (promised, careless) = DayTwo();
        careless.Board.Accept(promised);
        PlayWithBot(careless); // goes straight to the bus
        Assert.Equal(JobState.Broken, promised.State);
        Assert.Equal(0, careless.Summary!.Value.JobPay);
        careless.Sleep();
        NextDays(careless, 1);
        Assert.Empty(careless.Board.Jobs); // day 4: still cross
        NextDays(careless, 2);
        Assert.Contains(careless.Board.Jobs, j => j.Client == promised.Client); // day 6, a Saturday
    }
}

public class SnowWeatherTests
{
    private static SnowDayGame OnDay(int day)
    {
        var game = new SnowDayGame();
        while (game.Day < day) { SnowDayTests.PlayWithBot(game); game.Sleep(); }
        return game;
    }

    private static long OpenSnow(SnowDayGame game)
    {
        long sum = 0;
        for (int z = 6; z < 28; z++)
        for (int x = 4; x < 11; x++)
        for (int y = 1; y <= 4; y++)
            sum += game.World.GetFill(new Int3(x, y, z)).Amt;
        return sum;
    }

    private static void Wait(SnowDayGame game, double minutes)
    {
        double until = game.Clock + minutes;
        while (game.Clock < until) game.Step();
    }

    [Fact]
    public void TheWeekHasFiveWorkingDays()
    {
        Assert.Equal(DayOfWeek.Monday, Calendar.Weekday(1));
        Assert.Equal([6, 7, 13, 14], Enumerable.Range(1, 14).Where(Calendar.IsWeekend));
        Assert.All(Enumerable.Range(1, 60).Where(Calendar.IsWeekend), d => Assert.Equal(Weather.Calm, Calendar.WeatherOn(d)));
    }

    [Fact]
    public void SnowFallsAllMorningInABlizzardAndSinksInAThaw()
    {
        var calm = OnDay(3);
        long before = OpenSnow(calm);
        Wait(calm, 60);
        Assert.Equal(before, OpenSnow(calm));

        const int columns = 7 * 22;
        var blizzard = OnDay(4);
        Assert.Equal(Weather.Blizzard, blizzard.Weather);
        before = OpenSnow(blizzard);
        Wait(blizzard, 60);
        Assert.InRange((OpenSnow(blizzard) - before) / columns, 30, 80);
        Assert.Equal((byte)0, blizzard.World.GetFill(Home.Level.Bed).Amt); // not indoors

        var thaw = OnDay(9);
        Assert.Equal(Weather.Thaw, thaw.Weather);
        Assert.Equal(SnowDayGame.ScoopEnergy * SnowDayGame.WetSnowFactor, thaw.ScoopCost);
        before = OpenSnow(thaw);
        Wait(thaw, 60);
        Assert.InRange((before - OpenSnow(thaw)) / columns, 45, 65);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AThawFloodsNothingAndDadStillGetsToWork(bool cornerHouse)
    {
        var game = cornerHouse ? SnowDayGame.StartAtCornerHouse() : new SnowDayGame();
        while (game.Weather != Weather.Thaw) { SnowDayTests.PlayWithBot(game); game.Sleep(); }
        SnowDayTests.PlayWithBot(game);

        Assert.True(game.Summary!.Value.Arrived);
        var world = game.World;
        long water = 0;
        for (int x = 0; x < game.Level.SizeX; x++)
        for (int z = 0; z < game.Level.SizeZ; z++)
        for (int y = 0; y < 12; y++)
            if (world.GetFill(new(x, y, z)) is { Amt: > 0 } fill && world.Materials[fill.Mat].Kind == MaterialKind.Liquid) water += fill.Amt;
        Assert.Equal(0, water);
    }

    [Fact]
    public void ThePloughKeepsTheRoadOpenInABlizzard()
    {
        var game = OnDay(4);
        for (int i = 0; i < 9; i++)
        {
            Wait(game, 10);
            for (int x = 0; x < Home.Level.SizeX; x++)
                Assert.True(Nav.IsStandable(game.World, new Int3(x, 1, 2)), $"road blocked at {x}, {SnowDayGame.FormatClock(game.Clock)}");
        }
    }

    [Fact]
    public void AnExhaustedDadCatchesALittleBreathOutdoors()
    {
        var game = new SnowDayGame();
        while (game.Energy >= SnowDayGame.ScoopEnergy && game.Phase == Phase.Morning)
        {
            SnowBot.Act(game);
            game.Step();
        }
        game.Sim.Teleport(game.Dad, new Int3(10, 1, 2)); // on the road, far from the fire
        double before = game.Energy;
        Wait(game, 20);
        Assert.Equal(before + 20 * SnowDayGame.BreathPerMinute, game.Energy, 0.2);
        Wait(game, 60);
        Assert.Equal(SnowDayGame.BreathLimit, game.Energy, 3);
    }

    [Fact]
    public void AWeekendHasNoBusAndBothJobs()
    {
        var game = OnDay(5);
        Assert.False(game.CallItADay()); // a working day
        SnowDayTests.PlayWithBot(game);
        game.Sleep();
        Assert.True(game.Weekend);
        Assert.Equal(2, game.Board.Jobs.Count);
        Assert.False(game.Late);

        game.Sim.Teleport(game.Dad, Home.Level.BusStop);
        Wait(game, 120);
        Assert.Equal(Phase.Morning, game.Phase); // no bus comes
        Assert.False(game.Late);
        int money = game.Money;
        Assert.True(game.CallItADay());
        Assert.Equal(money - SnowDayGame.Upkeep, game.Money);
        Assert.Equal(0, game.Summary!.Value.Wage);
    }
}

/// <summary>The corner house: a long front drive, or a side gate onto a street that is ploughed late.</summary>
public class CornerHouseTests
{
    [Fact]
    public void BothWaysToTheBusExistButAreSnowedShut()
    {
        var game = SnowDayGame.StartAtCornerHouse();
        var level = game.Level;
        foreach (var goal in new[] { level.BusStop, CornerHouse.SideStreet })
        {
            Assert.Null(Nav.FindPath(game.World, level.Bed, goal));
            Assert.NotNull(Nav.FindPath(game.World, level.Bed, goal, ignoreFill: true));
        }
        foreach (var site in level.Jobs)
        foreach (var cell in site.Place)
            Assert.NotNull(Nav.FindPath(game.World, level.Bed, cell, ignoreFill: true));
    }

    [Fact]
    public void TheSideStreetIsPloughedLater()
    {
        var game = SnowDayGame.StartAtCornerHouse();
        while (game.Clock < CornerHouse.SidePloughAt - 1) game.Step();
        Assert.False(game.IsClear(CornerHouse.SideStreet));
        Assert.True(game.IsClear(new Int3(10, 1, 2)));
        while (game.Clock < CornerHouse.SidePloughAt + 1) game.Step();
        Assert.NotNull(Nav.FindPath(game.World, CornerHouse.SideStreet, game.Level.BusStop));
    }
}

// The long playthroughs are classes of their own so that they run at the same time.
public class MovingHouseTests
{
    [Fact]
    public void TheFamilyMovesAfterTwoWeeksAndTakesEverythingAlong()
    {
        var game = new SnowDayGame();
        while (!game.MovesTonight)
        {
            Home.PlayMorning(game);
            while (game.Phase == Phase.DayEnd && !game.MovesTonight)
            {
                while (game.Buy(Upgrade.Shovel) || game.Buy(Upgrade.Salt)) { }
                Assert.Same(game, game.GoOn());
            }
        }
        Assert.Equal(14, game.Day);
        Assert.Same(game, game.GoOn()); // not before the day is over
        Home.PlayMorning(game);
        var next = game.GoOn();
        Assert.IsType<CornerHouse>(next.Level);
        Assert.Equal((15, game.Money, game.ShovelLevel, game.ThermosLevel, game.Salt), (next.Day, next.Money, next.ShovelLevel, next.ThermosLevel, next.Salt));
        Assert.Equal(next.Level.Bed, next.Dad.Cell);
        Assert.False(next.MovesTonight);
    }

}

public class MovingHouseWithGadgetsTests
{
    [Fact]
    public void GadgetsAndBrokenPromisesComeAlongToo()
    {
        var game = new SnowDayGame();
        while (!game.MovesTonight || game.Phase != Phase.DayEnd)
        {
            if (game.Day == 14) // a promise on the last Sunday, not kept
            {
                Assert.True(game.Board.Accept(game.Board.Jobs.Single(j => j.Client == "Post office")));
                Assert.True(game.CallItADay());
                break;
            }
            Home.PlayMorning(game, jobs: true);
            while (game.Buy(Upgrade.Blower) || game.HasBlower && (game.Buy(Upgrade.Fuel) || game.Buy(Upgrade.Boots))) { }
            game.GoOn();
        }
        var next = game.GoOn();
        Assert.IsType<CornerHouse>(next.Level);
        Assert.True(next.HasBlower && next.Fuel > 0 && next.BootsLevel > 0, "the test should have bought these");
        Assert.Equal((game.HasBlower, game.Fuel, game.BootsLevel), (next.HasBlower, next.Fuel, next.BootsLevel));

        // The post office is let down on day 14 and asks nothing for three days, here too.
        Job Ask() => new() { Client = "Post office", Task = "", Pay = 1, Place = [next.Level.BusStop], IsCellDone = _ => false };
        Assert.False(next.Board.Offer(Ask(), 16));
        Assert.True(next.Board.Offer(Ask(), 18));
    }
}

public abstract class CornerHousePlaythrough
{
    private readonly ITestOutputHelper _output;
    protected CornerHousePlaythrough(ITestOutputHelper output) => _output = output;

    protected void PlayTwoWeeks(bool jobs)
    {
        var game = SnowDayGame.StartAtCornerHouse();
        for (int i = 0; i < 14; i++)
        {
            int scoops = 0;
            void Count(Agent agent, int units) { if (agent == game.Dad) scoops++; }
            game.Sim.Scooped += Count;
            Home.PlayMorning(game, jobs);
            game.Sim.Scooped -= Count;
            var s = game.Summary!.Value;
            _output.WriteLine($" day {game.Day,2} {Calendar.Weekday(game.Day).ToString()[..3]} {game.Weather,-8}  {(s.Arrived ? SnowDayGame.FormatClock(s.ArrivalClock) : game.Weekend ? "free " : "never")}  scoops {scoops,3}  money {game.Money,4}  shovel {game.ShovelLevel + 1}  thermos {game.ThermosLevel + 1}");
            if (!game.Weekend) Assert.True(s.Arrived, $"day {game.Day}");
            while (game.Buy(Upgrade.Shovel) || game.Buy(Upgrade.Thermos)) { }
            game.GoOn();
        }
    }
}

public class CornerHouseWithoutJobs : CornerHousePlaythrough
{
    public CornerHouseWithoutJobs(ITestOutputHelper output) : base(output) { }

    [Fact]
    public void EveryWorkingDayCanBeReached() => PlayTwoWeeks(jobs: false);
}

public class CornerHouseWithJobs : CornerHousePlaythrough
{
    public CornerHouseWithJobs(ITestOutputHelper output) : base(output) { }

    [Fact]
    public void EveryWorkingDayCanBeReached() => PlayTwoWeeks(jobs: true);
}

/// <summary>The neighbours have a life of their own.</summary>
public class NeighbourTests
{
    /// <summary>Waits indoors until a day begins, buying nothing.</summary>
    private static SnowDayGame OnDay(int day)
    {
        var game = new SnowDayGame();
        while (game.Day < day)
        {
            Home.PlayMorning(game);
            game.GoOn();
        }
        return game;
    }

    private static void WaitUntil(SnowDayGame game, double clock)
    {
        while (game.Clock < clock && game.Phase == Phase.Morning) game.Step();
    }

    private static int Cleared(SnowDayGame game) => game.Level.Jobs[1].Place.Count(game.IsClear);

    [Fact]
    public void ANeighbourWithoutAnOfferDigsAndThenGoesForAStroll()
    {
        var game = OnDay(2); // the post office's turn to ask
        var lady = game.Neighbours[0];
        double energy = game.Energy;
        bool strolled = false;
        while (game.Clock < 9 * 60)
        {
            game.Step();
            strolled |= lady.Cell.X < 38;
        }
        Assert.Equal(game.Level.Jobs[1].Place.Length, Cleared(game));
        Assert.True(strolled);
        Assert.Equal(energy, game.Energy, 3); // it is not Dad who gets tired
    }

    /// <summary>A week's snow lies deep, and slides into the cell being dug: she must not dig there for ever.</summary>
    [Fact]
    public void SheAlsoGetsThroughDeepSnow()
    {
        var game = OnDay(8);
        WaitUntil(game, 9 * 60);
        Assert.Equal(game.Level.Jobs[1].Place.Length, Cleared(game));
    }

    [Fact]
    public void WithAnOfferSheWaitsButNotForever()
    {
        var game = OnDay(3);
        var offer = Assert.Single(game.Board.Jobs);
        WaitUntil(game, SnowDayGame.GiveUpWaitingAt - 1);
        Assert.Equal(0, Cleared(game));
        WaitUntil(game, SnowDayGame.GiveUpWaitingAt + 1);
        Assert.Empty(game.Board.Jobs);
        Assert.False(game.Board.Accept(offer));
        Assert.NotNull(game.SaidBy(game.Neighbours[0]));
        WaitUntil(game, 9 * 60);
        Assert.True(Cleared(game) > 0);
    }

    [Fact]
    public void NobodyWaitsForDadOnceHeIsAtTheBusStop()
    {
        var game = OnDay(3);
        Assert.Single(game.Board.Jobs);
        game.Sim.Teleport(game.Dad, game.Level.BusStop);
        game.Step();
        Assert.Equal(Phase.Waiting, game.Phase);
        while (game.Phase != Phase.DayEnd && game.Clock < SnowDayGame.GiveUpWaitingAt + 1)
        {
            Assert.True(game.Clock >= SnowDayGame.GiveUpWaitingAt || game.Board.Jobs.Count == 1);
            game.Step();
        }
        Assert.True(game.Clock >= SnowDayGame.GiveUpWaitingAt);
        Assert.Empty(game.Board.Jobs);
    }

    [Fact]
    public void APromiseIsLeftToDad()
    {
        var game = OnDay(3);
        Assert.True(game.Board.Accept(game.Board.Jobs[0]));
        WaitUntil(game, 9 * 60);
        Assert.Equal(0, Cleared(game));
        Assert.Equal(game.Level.Neighbours[0].Home, game.Neighbours[0].Cell);
    }

    [Fact]
    public void SheGreetsDadOnceADay()
    {
        var game = OnDay(2);
        var lady = game.Neighbours[0];
        Assert.Null(game.SaidBy(lady));
        game.Sim.Teleport(game.Dad, lady.Cell + new Int3(1, 0, 2));
        for (int i = 0; i < 30; i++) game.Step();
        Assert.Equal("Good morning!", game.SaidBy(lady));
        for (int i = 0; i < 600; i++) game.Step();
        Assert.Null(game.SaidBy(lady));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void NobodyIsBuriedInABlizzard(int level)
    {
        var game = level == 1 ? OnDay(4) : SnowDayGame.StartAtCornerHouse();
        while (game.Weather != Weather.Blizzard)
        {
            Home.PlayMorning(game);
            game.GoOn();
        }
        var person = game.Neighbours[0];
        double buriedSince = -1;
        while (game.Phase == Phase.Morning) // Dad stays in bed until noon
        {
            game.Step();
            if (Nav.IsStandable(game.World, person.Cell)) buriedSince = -1;
            else if (buriedSince < 0) buriedSince = game.Clock;
            else Assert.True(game.Clock - buriedSince < 3, $"{person.Name} buried at {SnowDayGame.FormatClock(game.Clock)}");
        }
        Assert.Equal(game.Level.Neighbours[0].Shelter, person.Cell);
    }

    [Fact]
    public void TheKioskOwnerDigsHisFrontToo()
    {
        var game = SnowDayGame.StartAtCornerHouse(); // day 15: he asks, and gives up at 07:20
        while (game.Clock < 10 * 60) game.Step();
        Assert.Equal(game.Level.Jobs[1].Place.Length, Cleared(game));
    }
}

internal static class Home
{
    /// <summary>The level a new game starts in.</summary>
    public static readonly SnowLevel Level = new SmallHouse();

    public static void PlayMorning(SnowDayGame game, bool jobs = false)
    {
        while (game.Phase != Phase.DayEnd)
        {
            SnowBot.Act(game, jobs);
            game.Step();
        }
    }
}
