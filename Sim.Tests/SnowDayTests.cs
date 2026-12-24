using Sim;
using SnowDay;

namespace Sim.Tests;

public class SnowDayTests
{
    private static void PlayWithBot(SnowDayGame game, int maxTicks = 60 * 60 * 7)
    {
        for (int i = 0; i < maxTicks && game.Phase == Phase.Morning; i++)
        {
            SnowBot.Act(game);
            game.Step();
        }
    }

    private static long SnowOnRoute(SnowDayGame game)
    {
        long sum = 0;
        for (int z = SnowLevel.PavementZ + 1; z < SnowLevel.HouseZ0; z++)
            sum += game.World.GetFill(new Int3(SnowLevel.DoorX, 1, z)).Amt;
        return sum;
    }

    [Fact]
    public void FirstMorningStartsSnowedInWithAClearRoad()
    {
        var game = new SnowDayGame();
        Assert.Equal(Phase.Morning, game.Phase);
        Assert.Equal(1, game.Day);
        Assert.Equal(SnowLevel.Bed, game.Dad.Cell);
        Assert.Equal(game.MaxEnergy, game.Energy);
        Assert.Equal("06:30", SnowDayGame.FormatClock(game.Clock));

        // No walking out without digging, but the route exists once the snow is gone.
        Assert.Null(Nav.FindPath(game.World, SnowLevel.Bed, SnowLevel.BusStop));
        Assert.NotNull(Nav.FindPath(game.World, SnowLevel.Bed, SnowLevel.BusStop, ignoreFill: true));

        // Road ploughed, pavement ridged, nothing indoors.
        Assert.Equal((byte)0, game.World.GetFill(new Int3(10, 1, 3)).Amt);
        Assert.True(game.World.GetFill(new Int3(10, 1, SnowLevel.PavementZ)).Amt > 150);
        Assert.Equal((byte)0, game.World.GetFill(SnowLevel.Bed).Amt);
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
        Assert.True(SnowLevel.IsBusStop(game.Dad.Cell));
    }

    [Fact]
    public void ScoopsCostEnergyAndAnExhaustedDadStopsUntilHeRests()
    {
        var game = new SnowDayGame();
        var snowAtDoor = new Int3(SnowLevel.DoorX, 1, SnowLevel.HouseZ0 - 1);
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
        game.Sim.Teleport(game.Dad, SnowLevel.Bed);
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
        for (int i = 0; i < 60 * 120; i++) game.Step(); // dawdle until 08:30
        PlayWithBot(game);
        var summary = game.Summary!.Value;
        Assert.True(summary.Arrived);
        Assert.InRange(summary.Wage, 60, 85);
    }

    [Fact]
    public void UpgradesAreBoughtBetweenDaysAndTakeEffect()
    {
        var game = new SnowDayGame();
        Assert.False(game.Buy(Upgrade.Shovel)); // not during the morning
        PlayWithBot(game);
        Assert.Equal(60, game.Money);

        Assert.Equal(60, game.NextCost(Upgrade.Shovel));
        Assert.False(game.Buy(Upgrade.Thermos)); // 70: too dear
        Assert.True(game.Buy(Upgrade.Shovel));
        Assert.Equal(0, game.Money);
        Assert.False(game.Buy(Upgrade.Shovel));

        game.Sleep();
        Assert.Equal(2, game.Day);
        Assert.Equal(Phase.Morning, game.Phase);
        Assert.Equal(SnowDayGame.ShovelSizes[1], game.Dad.ShovelSize);
        Assert.Equal(SnowLevel.Bed, game.Dad.Cell);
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
        Assert.Null(Nav.FindPath(game.World, SnowLevel.Bed, SnowLevel.BusStop));
    }

    [Fact]
    public void AWeekCanBePlayedThroughByTheBot()
    {
        var game = new SnowDayGame();
        int arrivals = 0;
        for (int day = 1; day <= 7; day++)
        {
            PlayWithBot(game);
            Assert.Equal(Phase.DayEnd, game.Phase);
            if (game.Summary!.Value.Arrived) arrivals++;
            // Spend on the shovel first, then the thermos.
            while (game.Buy(Upgrade.Shovel) || game.Buy(Upgrade.Thermos)) { }
            game.Sleep();
        }
        Assert.Equal(8, game.Day);
        Assert.True(arrivals >= 6, $"only {arrivals} of 7 days reached the bus");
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
