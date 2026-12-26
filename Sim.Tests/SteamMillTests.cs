using Sim;
using Steam;
using Xunit;

namespace Sim.Tests;

/// <summary>Level 2 of the steam game: a house of three floors, a mill that pays for even speed, and one free place on each floor.</summary>
public class SteamMillTests
{
    private const string Mill = "steam-mill";
    private static readonly string[] Floors = ["spinning", "weaving", "finishing"];

    /// <summary>Plays until something is so, with a bot and, if wanted, with the second hand as soon as there is one.</summary>
    private static SteamGame Play(string[] buys, Func<SteamGame, bool> until, bool emil = true, int days = 8)
    {
        var game = new SteamGame(Mill);
        var bot = new SteamBot(new("mill", Floors, buys));
        while (!until(game) && game.Day <= days && game.Phase != SteamPhase.Lost)
        {
            if (emil && game.CanHireAnother) game.Hire();
            bot.Act(game);
            game.Step();
        }
        return game;
    }

    /// <summary>Wherever the two big machines stand, the mill can be won, everybody gets to everything, and a save goes on.</summary>
    [Theory]
    [InlineData("engine_mid", "boiler")] [InlineData("engine_top", "boiler")] [InlineData("engine_low", "boiler_mid")]
    public void TheMillCanBeWonWithTheMachinesOnAnyFloor(string engine, string boiler)
    {
        var game = Play([engine, boiler, "regulators"], g => g.Praised);
        Assert.True(game.Praised, $"{engine}, {boiler}: not done on day {game.Day}");
        Assert.DoesNotContain(game.Sets, s => (s.Name.StartsWith("boiler") || s.Name.StartsWith("engine")) && !game.IsBuilt(s) && game.IsOpen(s));
        using var memory = new MemoryStream();
        game.Save(memory);
        memory.Position = 0;
        var again = new SteamGame(Mill);
        again.Load(memory);
        Assert.True(again.IsBuilt(again.Set(boiler)) && again.IsBuilt(again.Set(engine)));
        Assert.Equal(game.Customers.Select(c => (c.Steadily, c.Broken)), again.Customers.Select(c => (c.Steadily, c.Broken)));
    }

    /// <summary>Three things are wanted and there are two good places: with cheap coal in the cellar the boiler goes upstairs, and with a second pair of hands that wins as well.</summary>
    [Fact]
    public void WithTheStoreInTheCellarTheBoilerUpstairsWins()
    {
        var game = Play(["engine_top", "boiler_mid", "store", "regulators"], g => g.Praised);
        Assert.True(game.Praised, $"not done on day {game.Day}");
        Assert.True(game.IsBuilt(game.Set("store")));
        Assert.False(game.IsOpen(game.Set("boiler")) || game.IsOpen(game.Set("engine_low")));
        using var memory = new MemoryStream();
        game.Save(memory);
        memory.Position = 0;
        var again = new SteamGame(Mill);
        again.Load(memory);
        Assert.Equal(again.Level.Wagon, again.ScuttleCosts);
    }

    /// <summary>
    /// The large order of day 6 is more than two boilers and two engines give, whoever stokes. The tall engine with its third boiler keeps it, from either of the two houses, and without it neither can.
    /// </summary>
    [Theory]
    [InlineData("boiler_mid", "tall", true)] [InlineData("boiler", "tall_up", true)] [InlineData("boiler", "tall_up", false)]
    public void ParisWantsTheTallEngine(string boiler, string tall, bool buys)
    {
        var game = new SteamGame(Mill);
        var bot = new SteamBot(new("mill", ["carding", "spinning", "weaving", "finishing"], buys ? [boiler, "engine_top", "regulators", tall] : [boiler, "engine_top", "regulators"]));
        var hand = new AdviceBot();
        var sums = new List<string>();
        double promised = 0;
        while (game.Day < 6 || game.Phase != SteamPhase.Night)
        {
            Assert.True(game.Day <= 6 && game.Phase != SteamPhase.Lost, $"day {game.Day}, {game.Phase}");
            if (game.CanHireAnother) game.Hire();
            if (buys && game.Day == 6 && game.Phase == SteamPhase.Day) hand.Act(game); // the great order wants somebody who is awake
            else bot.Act(game);
            if (game.Day == 6 && game.Asked is { } order) { sums.Add(game.SumOf(order)); promised += game.Brings(order).Rush; }
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), game.Day == 6 || game.PeakWith(wish) <= game.Makes);
            game.Step();
        }
        Assert.Equal(buys, game.IsBuilt(game.Set(tall)));
        // What the card had said of it in the morning.
        Assert.Equal(2, sums.Count);
        Assert.Contains(buys ? "only just, with a fast shaft" : "A tall engine with a third boiler at once (212) would be enough.", sums[0]);
        Assert.Contains("goes short", sums[1]);
        var kept = game.Page.Notes.Where(n => n.Contains("well done")).ToList();
        string all = string.Join("; ", game.Page.Notes);
        Assert.True(buys ? kept.Count == 2 : kept.Count == 0, all);
        if (!buys) return;
        // Both ways share most of their pieces, and nobody is to be sold the rest of the other one.
        Assert.DoesNotContain(game.Shop, set => set.Name.StartsWith("tall", StringComparison.Ordinal));
        Assert.True(game.Makes >= 50, $"{game.Makes}");
        double paid = kept.Sum(n => double.Parse(n.Split("brought ")[1].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture));
        Assert.InRange(paid, promised * 0.9, promised * 1.02);
        Assert.True(game.Done);
        using var memory = new MemoryStream();
        game.Save(memory);
        memory.Position = 0;
        var again = new SteamGame(Mill);
        again.Load(memory);
        Assert.True(again.IsBuilt(again.Set(tall)));
        Assert.Equal(game.Makes, again.Makes);
    }

    /// <summary>The blast of the boiler upstairs tears and wears the shaft of the tall engine as well. One visit of the fitter is enough, and nothing breaks later that nobody could see coming.</summary>
    [Theory]
    [InlineData("boiler_mid", "tall")] [InlineData("boiler", "tall_up")]
    public void TheFitterMendsTheShaftsAsWell(string boiler, string tall)
    {
        var game = Play([boiler, "engine_top", "regulators", tall], g => g.IsBuilt(g.Set(tall)) && g.Phase == SteamPhase.Day && g.Clock.TimeOfDay is > 10 * 3600 and < 11 * 3600);
        HashSet<(Int3, ushort, NetworkSides)> Laid() => game.Sim.Networks.Segments.Select(s => (s.Cell, s.Kind, s.Sides)).ToHashSet();
        var before = Laid();
        for (int i = 0; !game.Of("boiler").Any(b => b.Broken); i++)
        {
            Assert.True(i < 60 * 400 && game.Phase == SteamPhase.Day);
            game.Sim.Machines.Of(game.Find("pump_2")!)!.Node!.Opening = 0;
            foreach (var fire in game.Of("firebox")) fire.Node!.Opening = 1000;
            game.Step();
        }
        for (int i = 0; i < 60; i++) game.Step();
        Assert.NotEqual(before.Count, Laid().Count);
        Assert.True(game.Advise().Do!().IsNone);
        Assert.Equal(before, Laid());
        ushort shaft = game.Sim.Networks.Catalog.KindId("shaft");
        Assert.All(game.Sim.Networks.Segments.Where(s => s.Kind == shaft).ToList(), s => Assert.Equal(0, game.Sim.Networks.WearOf(s.Cell, shaft)));
    }

    /// <summary>
    /// The mill is won with Paris. Whoever does what the card says, and says yes to what fits, buys the tall engine in time and keeps both orders; a good day before that is praised and wins nothing.
    /// </summary>
    [Fact]
    public void ParisWinsTheMill()
    {
        var game = new SteamGame(Mill);
        var hand = new AdviceBot();
        int praised = 0;
        var evenings = new List<string>();
        while (!(game.Phase == SteamPhase.Night && game.Day == 6))
        {
            Assert.False(game.Done, $"won on day {game.Day}");
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), wish.Def.Wins || game.PeakWith(wish) <= game.Makes);
            if (game.Phase == SteamPhase.Night) evenings.Add(game.Tidings());
            hand.Act(game);
            game.Step();
            if (praised == 0 && game.Praised) praised = game.Day;
        }
        Assert.InRange(praised, 2, 5);
        Assert.StartsWith("A buyer from Paris", evenings[2]);
        Assert.Contains("68 units", evenings[2]);
        Assert.Equal("", evenings[3]);
        Assert.StartsWith("The exhibition was a triumph", evenings[4]);
        Assert.True(game.Done, string.Join("; ", game.Page.Notes));
        Assert.Contains(game.Page.Notes, n => n.Contains("The level is won!"));
        Assert.Equal(-1, game.DaysToOrder);
    }

    /// <summary>Whoever says no, or fails, is asked again two days later, and in between comes a day before the great one.</summary>
    [Fact]
    public void AMissedOrderComesAgain()
    {
        var game = new SteamGame(Mill);
        var bot = new SteamBot(new("mill", ["carding", "spinning", "weaving", "finishing"], ["boiler_mid", "engine_top", "regulators"]));
        var asked = new Dictionary<int, int>();
        while (game.Day < 9)
        {
            Assert.NotEqual(SteamPhase.Lost, game.Phase);
            if (game.Phase == SteamPhase.Night && game.Day == 6) { Assert.StartsWith("Paris went short: the finishing floor was told no; the weaving floor was told no. Paris will ask once more, in 2 days.", game.Tidings()); Assert.Contains("the great order is still to come. What could give 36 units more?", game.Question()); Assert.Equal(2, game.DaysToOrder); }
            if (game.Phase == SteamPhase.Night && game.Day == 7) Assert.StartsWith("Tomorrow Paris asks once more.", game.Tidings());
            if (game.CanHireAnother) game.Hire();
            bot.Act(game);
            if (game.Asked is { } wish)
            {
                if (wish.Def.Wins) asked[game.Day] = asked.GetValueOrDefault(game.Day) + 1;
                game.Answer(game.Customer(wish.Def.Customer), false);
            }
            game.Step();
        }
        Assert.Equal([(6, 2), (8, 2)], asked.Select(a => (a.Key, a.Value)));
        Assert.False(game.Done);
        Assert.True(game.Praised);
        using var memory = new MemoryStream();
        game.Save(memory);
        memory.Position = 0;
        var again = new SteamGame(Mill);
        again.Load(memory);
        Assert.Equal((game.Done, game.Praised, game.DaysToOrder), (again.Done, again.Praised, again.DaysToOrder));
    }

    /// <summary>In two of the four houses the new engine stands where the tall one or its boiler would. That is said on the evening on which Paris is first heard of, and whoever moves it wins with the second order at the latest.</summary>
    [Theory]
    [InlineData("boiler", "engine_mid", "tall_up")] [InlineData("boiler_mid", "engine_low", "tall")]
    public void AHouseWithoutRoomForTheTallEngineCanBeRebuilt(string boiler, string engine, string tall)
    {
        var game = new SteamGame(Mill);
        var bot = new SteamBot(new("mill", ["carding", "spinning", "weaving", "finishing"], [boiler, engine, "regulators"]));
        var hand = new AdviceBot();
        bool moved = false, told = false;
        while (!game.Done)
        {
            Assert.True(game.Day <= 8 && game.Phase != SteamPhase.Lost, $"day {game.Day}, {game.Phase}");
            if (game.CanHireAnother) game.Hire();
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), wish.Def.Wins || game.PeakWith(wish) <= game.Makes);
            if (game.Phase == SteamPhase.Night) told |= game.Question().Contains("did not stand in its place");
            if (!moved && game.Day >= 3 && game.Phase == SteamPhase.Night && game.Purse.Free > 120)
            {
                var stands = game.Of(SteamDefs.NewEngine).First().Entity!;
                Assert.True(game.Sim.Building.TakeDown([game.Sim.Building.At(stands.Cell).First(t => t.Entity == stands)]).Ok);
                bot = new SteamBot(new("mill", [], [tall, "engine_top"]));
                moved = true;
            }
            if (game.DaysToOrder == 0 && game.Phase == SteamPhase.Day) hand.Act(game);
            else bot.Act(game);
            game.Step();
        }
        Assert.True(moved && told);
        Assert.InRange(game.Day, 6, 8);
        while (game.Phase != SteamPhase.Night || game.Day < 11) { bot.Act(game); game.Step(); }
        Assert.StartsWith("Tomorrow Paris asks once more.", game.Tidings()); // also for whoever has won and goes on
    }

    /// <summary>Whoever has missed the order in a house without room is told on every evening after what stands in the way, whatever else went wrong that day.</summary>
    [Fact]
    public void AfterAMissedOrderThePageSaysWhatStandsInTheWay()
    {
        var game = new SteamGame(Mill);
        var bot = new SteamBot(new("mill", ["carding", "spinning", "weaving", "finishing"], ["boiler_mid", "engine_top", "store", "regulators"]));
        while (game.Day < 9)
        {
            Assert.NotEqual(SteamPhase.Lost, game.Phase);
            if (game.Phase == SteamPhase.Night && game.Day >= 6) Assert.Contains("if the coal store in the cellar did not stand in its place", game.Question());
            if (game.CanHireAnother) game.Hire();
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), true);
            bot.Act(game);
            game.Step();
        }
        Assert.True(game.IsBuilt(game.Set("store")));
    }

    /// <summary>A save that was won with a good day, as it was before there were great orders, stays won; one in the middle of its first good day goes on to be praised, and has the great order before it.</summary>
    [Fact]
    public void OldSavesKnowWhatTheyHaveWon()
    {
        static SteamGame Reloaded(SteamGame game)
        {
            using var memory = new MemoryStream();
            game.Save(memory);
            memory.Position = 0;
            var again = new SteamGame(Mill);
            again.Load(memory);
            return again;
        }
        string[] buys = ["boiler", "engine_top", "regulators"];
        int first = Play(buys, g => g.Praised, emil: false).Day; // the first good day, to come back to its afternoon
        var game = new SteamGame(Mill);
        var bot = new SteamBot(new("mill", ["carding", "spinning", "weaving", "finishing"], buys));
        while (!(game.Day == first && game.Phase == SteamPhase.Day && game.Clock.TimeOfDay > 15 * 3600)) { bot.Act(game); game.Step(); }
        Assert.False(game.Praised);
        var again = Reloaded(game);
        var other = new SteamBot(new("mill", ["carding", "spinning", "weaving", "finishing"], []));
        while (again.Phase == SteamPhase.Day) { other.Act(again); again.Step(); }
        Assert.Equal((true, false, (first <= 6 ? 6 : 8) - first), (again.Praised, again.Done, again.DaysToOrder)); // the order comes again two days after it was missed
        // As an older build has written it: won, and nothing known of praise.
        typeof(SteamGame).GetProperty(nameof(SteamGame.Praised))!.SetValue(again, false);
        typeof(SteamGame).GetProperty(nameof(SteamGame.Done))!.SetValue(again, true);
        var won = Reloaded(again);
        Assert.Equal((true, true, -1), (won.Praised, won.Done, won.DaysToOrder));
        while (won.Day < 7) { other.Act(won); won.Step(); }
        Assert.True(won.Done);
    }

    /// <summary>Whoever says yes to everything and does what the card says: it never cuts off somebody with a promise while there is anybody without one, and the great order is told once, as such.</summary>
    [Fact]
    public void TheCardCutsOffWhoeverHasNoPromise()
    {
        var game = new SteamGame(Mill);
        var hand = new AdviceBot();
        int great = 0, strained = 0;
        game.News += n => great += n.Great ? 1 : 0;
        while (!(game.Phase == SteamPhase.Night && game.Day == 6))
        {
            Assert.NotEqual(SteamPhase.Lost, game.Phase);
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), true);
            if (game.Sim.Tick % 60 == 0 && game.ThreadsStrain && game.Advise() is { Title: "The threads strain", Act: not null } card)
            {
                var on = game.Customers.Where(c => c.Signed && c.Open && !c.Away && !c.Idles).ToList(); // who stands anyway, for lack of wool, takes nothing: cutting them off saves nobody
                bool Promised(Customer c) => game.WishOf(c)?.State == RushState.On;
                if (on.Any(Promised) && !on.All(Promised))
                {
                    strained++;
                    Assert.All(on.Where(Promised), c => Assert.DoesNotContain("the " + c.Def.Title.ToLowerInvariant(), card.How.Split("Cut off")[^1]));
                }
            }
            hand.Act(game);
            game.Step();
        }
        Assert.True(strained > 0, "nothing ever strained while a promise ran");
        Assert.Equal((true, 1), (game.Done, great));
    }

    /// <summary>In the hour before a promise and while it runs nobody is sent away from the fires to oil what does not smoke yet: two of them once went out as the order from Paris began.</summary>
    [Fact]
    public void NobodyIsSentToOilJustBeforeAPromise()
    {
        var game = Play(["boiler", "engine_top", "regulators"], g => g.Day >= 3 && g.Phase == SteamPhase.Day && g.Wishes.Any(w => w.State == RushState.Agreed && g.Clock.TimeOfDay > w.Def.BeginsAt - 3000 && g.Clock.TimeOfDay < w.Def.BeginsAt - 2000));
        var wish = game.Wishes.First(w => w.State == RushState.Agreed && game.Clock.TimeOfDay > w.Def.BeginsAt - 3000);
        var engine = game.Of(SteamDefs.NewEngine).First().Entity!;
        game.Sim.Machines.Faults.Set(engine, SteamGame.Bearing, 350);
        int chirps = 0;
        while (game.Clock.TimeOfDay < wish.Def.EndsAt - 300)
        {
            if (game.Ails().FirstOrDefault(a => a.Thing == engine) is { Fault.Stage: < FaultStage.Seen }) { chirps++; Assert.NotEqual("Oil it", game.Advise().Act); }
            game.Step();
        }
        Assert.True(chirps > 0);
    }

    /// <summary>One pair of hands: coal before oil, or whoever comes back with the can comes back to two cold fires.</summary>
    [Fact]
    public void NobodyIsSentToOilWhileAFireIsOut()
    {
        var game = Play(["boiler", "engine_top"], g => g.IsBuilt(g.Set("boiler")) && g.IsBuilt(g.Set("engine_top")) && g.Phase == SteamPhase.Day && g.Clock.TimeOfDay > 17.5 * 3600, emil: false);
        var engine = game.Of(SteamDefs.SmallEngine).First().Entity!;
        while (game.Sim.Machines.Faults.Value(engine, SteamGame.Bearing) < 350) game.Sim.Machines.Faults.Set(engine, SteamGame.Bearing, 350);
        var fire = game.Of("firebox").First();
        for (int i = 0; i < 60 * 200 && game.Of("firebox").All(f => game.CoalOn(f.Entity!) > 0); i++) game.Step();
        Assert.Contains(game.Of("firebox"), f => game.CoalOn(f.Entity!) == 0);
        Assert.NotEqual("Oil it", game.Advise().Act);
    }

    /// <summary>Whoever has bought half of a boiler upstairs goes on in peace: nobody lights a fire under it before it has a pump. It once burst every morning, and the works went under with it.</summary>
    [Fact]
    public void NobodyLightsAFireUnderABoilerWithoutAPump()
    {
        var game = Play(["engine_low", "regulators"], g => g.IsBuilt(g.Set("engine_low")) && g.Purse.Free > 150 && g.Phase == SteamPhase.Day);
        while (game.NextOf(game.Set("boiler_mid")) is { Thing: not "steam_pump" }) { Assert.True(game.Place(game.Set("boiler_mid")).IsNone); for (int i = 0; i < 120; i++) game.Step(); }
        var fire = game.Of("firebox").Single(f => f.Entity!.Cell.Y >= 5).Entity!;
        Assert.Equal(SteamGame.NoPump, game.Stoke(fire));
        int day = game.Day;
        var bot = new SteamBot(new("mill", Floors, []));
        while (game.Day < day + 2)
        {
            Assert.NotEqual(SteamPhase.Lost, game.Phase);
            Assert.Equal(0, game.CoalOn(fire));
            Assert.False(game.Sim.Machines.Of(game.World.Entities.At(fire.Cell + Int3.Up).First(e => e.Def.Name == "boiler"))!.Broken);
            bot.Act(game);
            game.Step();
        }
        // With the pump it is a boiler like any other.
        while (!game.IsBuilt(game.Set("boiler_mid"))) { if (game.Phase == SteamPhase.Day) game.Place(game.Set("boiler_mid")); bot.Act(game); game.Step(); Assert.True(game.Day < day + 4); }
        for (int i = 0; i < 60 * 90 && game.CoalOn(fire) == 0; i++) { bot.Act(game); game.Step(); }
        Assert.True(game.CoalOn(fire) > 0);
    }

    /// <summary>A quarter of a glass, no steam to pump with and every fire low: that stood for days, with a card that said to wait. Now there is a way out, and following the card is enough.</summary>
    [Fact]
    public void WaitingForWaterComesToAnEnd()
    {
        var game = Play(["boiler", "engine_top"], g => g.IsBuilt(g.Set("boiler")) && g.IsBuilt(g.Set("engine_top")) && g.Phase == SteamPhase.Day && g.Clock.TimeOfDay is > 8 * 3600 and < 9 * 3600);
        var pump = game.Sim.Machines.Of(game.Find("pump")!)!.Node!;
        void Set(int water, int damper) { pump.Opening = water; foreach (var fire in game.Of("firebox")) fire.Node!.Opening = damper; }
        for (int i = 0; game.WaterLevel > 350; i++) { Assert.True(i < 60 * 300 && game.Phase == SteamPhase.Day, $"{game.WaterLevel}"); Set(0, 1000); game.Step(); }
        for (int i = 0; game.Pressure >= 45; i++) { Assert.True(i < 60 * 300 && game.Phase == SteamPhase.Day, $"{game.Pressure}"); Set(0, 0); game.Step(); }
        Set(1000, 100);
        Assert.InRange(game.WaterLevel, 120, 249);
        var hand = new AdviceBot();
        bool told = false;
        for (int i = 0; game.WaterLevel < 280 || game.Pressure < 180; i++) // out of the red, and steam to work with
        {
            Assert.True(i < 60 * 240, $"{game.WaterLevel}, {game.Pressure}: {game.Advise().Title}");
            told |= game.Advise().Title == "The pump has no steam";
            hand.Act(game);
            game.Step();
        }
        Assert.True(told);
    }

    /// <summary>Once it has been taken down there are two ways back to the same machine. The shop names it once.</summary>
    [Fact]
    public void TheShopNamesEachThingOnce()
    {
        var game = Play(["boiler_mid", "engine_top", "regulators", "tall"], g => g.IsBuilt(g.Set("tall")) && g.Phase == SteamPhase.Day);
        var engine = game.Of("upright_engine").Single().Entity!;
        Assert.True(game.Sim.Building.TakeDown([game.Sim.Building.ThingOf(engine)!]).Ok);
        Assert.Single(game.Shop, s => s.Title.StartsWith("Tall engine", StringComparison.Ordinal));
        Assert.Equal(game.Shop.Count(), game.Shop.Select(s => s.Title).Distinct().Count());
    }

    /// <summary>It stands in the cellar, and whoever oils it stands a floor higher.</summary>
    [Fact]
    public void TheTallEngineIsOiledFromTheEngineFloor()
    {
        var game = Play(["regulators", "boiler_mid", "engine_top", "tall"], g => g.IsBuilt(g.Set("tall")) && g.Clock.TimeOfDay is > 9 * 3600 and < 11 * 3600 && g.Phase == SteamPhase.Day);
        var engine = game.Of("upright_engine").Single().Entity!;
        Assert.Equal(1, engine.Cell.Y);
        game.Sim.Machines.Faults.Set(engine, SteamGame.Bearing, 400);
        Assert.True(game.Care(engine, SteamGame.Bearing).IsNone);
        int cured = game.Cured(SteamGame.Bearing), seen = 0;
        for (int i = 0; i < 60 * 60 && game.Cured(SteamGame.Bearing) == cured; i++)
        {
            game.Step();
            seen = game.Sim.Agents.Where(a => a.Job is { } job && job.Name == JobNames.Mend && job.Target.Entity == engine).Select(a => a.Cell.Y).DefaultIfEmpty(seen).Max();
        }
        Assert.True(game.Cured(SteamGame.Bearing) > cured, "nobody could oil it");
        Assert.Equal(5, seen);
    }

    /// <summary>Whoever has the new engine where the third boiler would stand is told so as soon as the shop has nothing more that gives power, though a regulator for ten crowns can still be had.</summary>
    [Fact]
    public void WhatStandsInTheWayOfTheTallEngineIsSaid()
    {
        var game = Play(["engine_mid", "boiler"], g => g.Praised);
        Assert.False(game.IsOpen(game.Set("tall_up")));
        Assert.Contains(game.Shop, s => s.Name.StartsWith("regulator"));
        var told = new List<string>();
        var hand = new AdviceBot();
        for (int i = 0; i < 60 * 60 * 14 && !told.Any(t => t.Contains("did not stand in its place")); i++)
        {
            hand.Act(game);
            if (i % 30 == 0 && game.Advise() is { Title: "No room for what is missing" or "What to buy first?" } card) told.Add(card.How);
            game.Step();
        }
        Assert.True(told.Any(t => t.Contains("if the new engine on the engine floor did not stand in its place")), string.Join("; ", told.Distinct()));
        Assert.DoesNotContain(told, t => t.Contains("You can pay for"));
    }

    /// <summary>While one floor is cut off for another's rush, a promise for the afternoon does not call it back at ten.</summary>
    [Fact]
    public void APromiseForTheAfternoonDoesNotCallAFloorBackInTheMorning()
    {
        var game = Play(["engine_low", "boiler_mid"], g => g.Day == 4 && g.Phase == SteamPhase.Day && g.Clock.TimeOfDay > 10 * 3600);
        var spinning = game.Customers.Single(c => c.Name == "spinning");
        var wish = game.WishOf(spinning)!;
        Assert.True(wish is { State: RushState.Asked or RushState.Agreed } && wish.Def.BeginsAt > 14 * 3600, $"{wish?.Def.From} {wish?.State}");
        if (wish!.State == RushState.Asked) game.Answer(spinning, true);
        game.CutOff(game.Customers.Single(c => c.Name == "carding"), true);
        var hand = new AdviceBot(4);
        int stood = 0;
        for (; game.Clock.TimeOfDay < 13 * 3600; game.Step())
        {
            // Fire, water and oil are minded; who has been cut off stays so.
            var card = game.Advise();
            Assert.False(card.Title == "Spinning floor: no more carded wool", game.Clock.TimeText);
            if (spinning.Bare) stood++;
            if (card.Act != "Cut them off" && !card.Title.StartsWith("Let them on again")) hand.Act(game);
        }
        Assert.True(stood > 0, "they never ran out");
    }

    /// <summary>Store below, engine on the engine floor: then no boiler has a place. That may happen, but it is said before, and afterwards what would have to come down.</summary>
    [Fact]
    public void WhoeverBuildsTheHouseFullIsToldBeforeAndAfter()
    {
        var game = Play(["store"], g => g.Phase == SteamPhase.Day && g.IsBuilt(g.Set("store")) && g.IsOpen(g.Set("engine_mid")), emil: false);
        Assert.Equal("second boiler", game.TakesTheLastPlaceOf(game.Set("engine_mid")));
        Assert.Equal("", game.TakesTheLastPlaceOf(game.Set("engine_top")));
        game = Play(["store", "engine_mid"], g => g.Phase == SteamPhase.Day && g.Advise().How.Contains("no place left for a second boiler: take down"), emil: false);
        Assert.True(game.IsBuilt(game.Set("engine_mid")), "never told");
        Assert.Contains("the new engine or the coal store, and half of its price comes back", game.Advise().How);
    }

    /// <summary>A cold boiler swallows all the steam there is. So the one upstairs comes with its valve shut, the works go on, and the card has it opened when it has steam of its own.</summary>
    [Fact]
    public void TheUpperBoilerIsJoinedOnlyWhenItHasSteam()
    {
        var game = Play(["boiler_mid"], g => g.Phase == SteamPhase.Day && g.IsBuilt(g.Set("boiler_mid")));
        var valve = game.Find("main_2")!;
        Assert.Equal(0, game.OpeningAsked(valve));
        var card = new AdviceBot();
        int lowest = game.Pressure, seconds = 0;
        for (; seconds < 240 && game.OpeningAsked(valve) == 0; seconds++)
        {
            Assert.False(game.Advise().Title is "Open the main valve" or "Main valve: all the way", "it is open");
            for (int i = 0; i < 60; i++) { card.Act(game); game.Step(); }
            lowest = Math.Min(lowest, game.Pressure);
        }
        Assert.InRange(seconds, 10, 200);
        Assert.True(game.UpperPressure >= 100 && lowest >= 60, $"{game.UpperPressure}, {lowest}");
        for (int i = 0; i < 30 * 60; i++) { card.Act(game); game.Step(); lowest = Math.Min(lowest, game.Pressure); }
        Assert.True(lowest >= 60, $"{lowest}");
    }

    /// <summary>
    /// The upper boiler has steam, its main valve is shut, and the needle hangs. That valve is named before anything about waiting, coal or dampers, and by one card that stays:
    /// it once cost a whole day in which the card said "now it needs time", or that and "Open the damper" in turn. Whoever does what it says has a good needle again.
    /// </summary>
    [Fact]
    public void AShutValveUpstairsIsNamedBeforeAnyWaiting()
    {
        var game = Play(["boiler_mid", "engine_top", "regulators"], g => g.Day == 4 && g.Phase == SteamPhase.Day && g.Clock.TimeOfDay > 8 * 3600);
        var valve = game.Find("main_2")!;
        Assert.True(game.SetOpening(valve, 0).IsNone);
        int named = 0;
        string before = "";
        int changes = 0;
        for (int i = 0; i < 3 * 30 * 60; i++)
        {
            game.Step();
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), false);
            if (game.OpeningAsked(valve) > 0 || game.Pressure >= SteamGame.GoodNeedle || !game.UpperIsReady || game.UpperPressure <= game.Pressure + 20) continue;
            string title = game.Advise().Title;
            Assert.DoesNotContain(title, new[] { "The needle is low", "Open the damper", "Keep it steady", "What to buy first?" });
            if (title == "Open the upper main valve") named++;
            if (title != before) changes++;
            before = title;
        }
        Assert.True(named > 600, $"{named}");
        Assert.True(changes <= 6, $"{changes} cards in three hours");
        var hand = new AdviceBot();
        for (int i = 0; i < 3 * 30 * 60 && game.Phase == SteamPhase.Day; i++) { hand.Act(game); game.Step(); }
        Assert.Equal(1000, game.OpeningAsked(valve));
        Assert.True(game.Pressure >= SteamGame.GoodNeedle, $"{game.Pressure}");
    }

    private static SteamGame AtTheGreatOrder()
    {
        var game = new SteamGame(Mill);
        var card = new AdviceBot();
        while (game.Day < 6 || game.Clock.TimeOfDay < 14 * 3600 - 120)
        {
            Assert.True(game.Day <= 6 && game.Phase != SteamPhase.Lost);
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), true);
            card.Act(game);
            game.Step();
        }
        return game;
    }

    /// <summary>
    /// Who does without for the great order is the player's to say: the card names both small floors with what each brings, and neither answer lasts to the end. The spinners live
    /// on the carders and the weavers on the spinners; whoever cuts one off and leaves it at that loses, whoever comes back to it wins, with either.
    /// </summary>
    [Theory]
    [InlineData("Carding", false)] [InlineData("Carding", true)] [InlineData("Spinning", false)] [InlineData("Spinning", true)]
    public void WhoDoesWithoutIsAQuestion(string first, bool stays)
    {
        var game = AtTheGreatOrder();
        var card = new AdviceBot();
        bool chosen = false;
        while (game.Phase == SteamPhase.Day)
        {
            if (!chosen && game.Advise() is { Or: { } or } asks)
            {
                Assert.Equal(["Carding", "Spinning"], or.Select(o => o.Label).Order());
                Assert.Contains("Spinning runs out of carded wool at", asks.How);
                Assert.Contains("Weaving runs out of yarn at", asks.How);
                Assert.True(or.Single(o => o.Label == first).Do().IsNone);
                chosen = true;
            }
            else if (!chosen || stays) card.Act(game);
            game.Step();
        }
        Assert.True(chosen);
        Assert.Equal(stays, game.Done);
        if (!stays && first == "Spinning") Assert.Contains(game.Page.Notes, n => n.Contains("they had no more yarn, for the spinning floor stood"));
    }

    /// <summary>On the great day of either level no answer to "who does without" keeps fewer promises than leaving the question, nor does cutting off the only one who can be spared; and a question has more than one answer.</summary>
    [Theory]
    [InlineData("steam-yard", 4)] [InlineData("steam-yard", 15)] [InlineData(Mill, 4)] [InlineData(Mill, 15)]
    public void NoAnswerIsWorseThanNone(string level, int every)
    {
        var game = new SteamGame(level);
        var card = new AdviceBot(every);
        int great = level == Mill ? 6 : 5, asked = 0;
        string before = "";
        while (game.Day < great || game.Phase == SteamPhase.Day)
        {
            Assert.True(game.Day <= great && game.Phase != SteamPhase.Lost);
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), true);
            if (game.Day == great && game.Sim.Tick % 60 == 0 && game.Advise() is { Act: "Cut them off", Do: not null } asks && asks.Title.EndsWith("your promise"))
            {
                Assert.NotEqual(1, asks.Or?.Count);
                var or = asks.Or?.Select(o => o.Label).ToList() ?? [game.Customers.Single(c => c.Def.Cell == asks.Where).Def.Title.Replace(" floor", "")];
                string all = string.Join(",", or);
                if (all != before)
                {
                    (before, asked) = (all, asked + 1);
                    int left = Kept("");
                    foreach (var answer in or) Assert.True(Kept(answer) >= left, $"{game.Clock.TimeText} {answer}: {asks.How}");
                }
            }
            card.Act(game);
            game.Step();
        }
        Assert.True(asked > 0);

        // How many promises are kept if this one goes, or if the question is left and all the rest done.
        int Kept(string who)
        {
            using var file = new MemoryStream();
            game.Save(file);
            file.Position = 0;
            var other = new SteamGame(level);
            other.Load(file);
            int kept = 0;
            other.News += n => { if (n.Text.Contains("well done")) kept++; };
            if (who != "") other.CutOff(other.Customers.Single(c => c.Def.Title.Replace(" floor", "") == who), true);
            var hand = new AdviceBot(6);
            while (other.Phase == SteamPhase.Day)
            {
                if (who != "" || other.Advise() is not { Act: "Cut them off" }) hand.Act(other);
                other.Step();
            }
            return kept;
        }
    }

    /// <summary>
    /// Day 2, one fire in the cellar and the engines upstairs, more promised to the weavers from 15:00. Whoever follows the card takes on Emil in the morning and keeps it. Whoever
    /// does not want him keeps it as well: Ada puts on coal before she climbs, and never leaves the cellar with less than three scuttles in the fire.
    /// </summary>
    [Theory] [InlineData(true, 4)] [InlineData(true, 12)] [InlineData(false, 4)] [InlineData(false, 12)]
    public void TheOilCanDoesNotCostThePromiseOfDayTwo(bool emil, int every)
    {
        var game = Play(["engine_top"], g => g.Day == 2 && g.Phase == SteamPhase.Day, emil: false);
        var hand = new AdviceBot(every);
        bool kept = false, offered = false;
        int climbs = 0;
        bool up = false;
        game.News += n => kept |= n.Text.Contains("Weaving floor: well done");
        while (game.Day == 2 && game.Phase == SteamPhase.Day)
        {
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), true);
            bool hire = game.Advise().Title == "Take on Emil";
            offered |= hire;
            if (emil || !hire) hand.Act(game);
            game.Step();
            bool now = game.Sim.Agents.Any(a => a.Name == SteamGame.Stoker && a.Job?.Name == JobNames.Mend), below = game.Sim.Agents.Any(a => a.Name == SteamGame.Stoker && a.Cell.Y < 2);
            if (now && !up && below && game.Workers.Count == 1)
            {
                climbs++;
                Assert.True(game.Of("firebox").All(f => game.CoalOn(f.Entity!) >= 3), $"{game.Clock.TimeText}: Ada goes, and there is little in the fire");
            }
            up = now;
        }
        Assert.True(offered, "nobody spoke of Emil");
        Assert.True(kept, "the promise of the weaving floor");
        if (!emil) Assert.True(climbs > 0, "she never had to climb");
    }

    /// <summary>Yes and No stand in the row from the moment somebody asks, so the card with what it brings is there as well, unless something breaks or a promise runs.</summary>
    [Theory] [InlineData("steam-yard")] [InlineData(Mill)]
    public void AnOfferHasItsSumsAtOnce(string level)
    {
        var game = new SteamGame(level);
        var hand = new AdviceBot(6);
        var card = new AdviceCard();
        Wish? open = null;
        long since = 0;
        int seen = 0;
        game.News += n => { if (n.Calls) card.Done(); };
        while (game.Day < 6 && game.Phase != SteamPhase.Lost)
        {
            if (game.Asked is { } wish && wish != open) (open, since) = (wish, game.Sim.Tick);
            if (open != null && game.Sim.Tick == since + 15)
            {
                var now = card.Now(game);
                bool near = game.Customers.Any(c => game.WishOf(c) is { State: RushState.On or RushState.Agreed } w && game.Clock.TimeOfDay > w.Def.BeginsAt - 3600);
                Assert.True(now.Title.StartsWith("Yes or no") || now.Urgent || near, $"day {game.Day} {game.Clock.TimeText}: {now.Title}");
                seen++;
                game.Answer(game.Customer(open.Def.Customer), true);
            }
            hand.Act(game);
            game.Step();
        }
        Assert.True(seen > 5, $"{seen}");
    }

    /// <summary>The moment the whole level was for: for twelve seconds only a boiler that runs dry, or something broken, talks over it. In the yard the king leaves the glass low, and that is not enough.</summary>
    [Theory] [InlineData("steam-yard")] [InlineData(Mill)]
    public void TheWinIsSaidFirst(string level)
    {
        var game = new SteamGame(level);
        var hand = new AdviceBot(8);
        long won = -1;
        game.News += n => { if (n.Great) won = game.Sim.Tick; };
        while (won < 0 || game.Sim.Tick < won + 11 * 60)
        {
            Assert.True(game.Day < 7 && game.Phase != SteamPhase.Lost, "never won");
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), true);
            if (won >= 0 && game.WaterLevel > 125) Assert.Equal("The great order is kept!", game.Advise().Title);
            hand.Act(game);
            game.Step();
        }
    }

    /// <summary>What a floor has lying by, and that it stands for want of it, is in the save; it comes back when the floor before it runs again.</summary>
    [Fact]
    public void AFloorWithoutYarnWaitsAlsoAfterALoad()
    {
        var game = AtTheGreatOrder();
        var (spinning, weaving) = (game.Customer("spinning"), game.Customer("weaving"));
        game.CutOff(spinning, true);
        for (int i = 0; i < 20 * 60; i++) game.Step();
        int left = weaving.Left;
        Assert.InRange(left, 1, weaving.Def.StockSeconds - 15);
        while (!weaving.Bare) { Assert.True(game.Clock.TimeOfDay < 16 * 3600); game.Step(); }
        using var file = new MemoryStream();
        game.Save(file);
        file.Position = 0;
        var again = new SteamGame(Mill);
        again.Load(file);
        weaving = again.Customer("weaving");
        Assert.True(weaving.Bare);
        Assert.Equal(Service.Bare, weaving.Service);
        again.CutOff(again.Customer("spinning"), false);
        for (int i = 0; i < 5 * 60; i++) again.Step();
        Assert.False(weaving.Bare);
        Assert.True(weaving.Left > 0);
    }

    /// <summary>After a missed order the page says what still fits into the house, and "nothing more" only when that is true: neither an engine nor a boiler is for sale then, and none can be put down by hand where one more would have its place.</summary>
    [Theory]
    [InlineData("boiler_mid", "tall")] [InlineData("boiler", "tall_up")]
    public void ThePageSaysWhatStillFits(string boiler, string tall)
    {
        var game = new SteamGame(Mill);
        var bot = new SteamBot(new("mill", ["carding", "spinning", "weaving", "finishing"], [boiler, "engine_top", "regulators", tall]));
        while (game.Day < 6 || game.Phase != SteamPhase.Night)
        {
            Assert.True(game.Day <= 6 && game.Phase != SteamPhase.Lost);
            if (game.CanHireAnother) game.Hire();
            bot.Act(game);
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), false);
            game.Step();
        }
        Assert.False(game.Done);
        Assert.DoesNotContain(game.Shop, s => s.Name.Split('_')[0] is "engine" or "boiler" or "tall");
        Assert.DoesNotContain("does not fit", game.Question());
        Assert.Contains("There is room for one more boiler in the cellar", game.Question() + game.RoomForMore());
        int made = game.CouldMake;
        game.NextMorning();
        foreach (var (thing, cell) in new[] { ("firebox", new Int3(7, 1, 14)), ("boiler", new Int3(7, 2, 14)) })
        {
            var order = new BuildOrder([new(thing, cell, 0)]);
            for (int i = 0; i < 60 * 60 && game.Sim.Building.Check(order).First == BuildReason.AgentInTheWay; i++) game.Step(); // somebody walks by
            Assert.True(game.Sim.Building.Build(order).Ok, thing);
        }
        Assert.Equal("", game.RoomForMore());
        Assert.True(game.CouldMake > made, $"{made} -> {game.CouldMake}");
    }

    /// <summary>With a boiler on two floors the pipe has steam from both sides. Whoever follows the card gets a leaking joint tight all the same, and both valves are open again afterwards.</summary>
    [Fact]
    public void AJointIsTightenedWithTwoBoilersOnThePipe()
    {
        var game = Play(["engine_top", "boiler_mid", "regulators"], g => g.IsBuilt(g.Set("boiler_mid")) && g.IsBuilt(g.Set("regulators")) && g.Phase == SteamPhase.Day && g.Clock.TimeOfDay < 7 * 3600);
        var (main, second) = (game.Find("main")!, game.Find("main_2")!);
        var card = new AdviceBot();
        for (int s = 0; s < 200 * 60 && game.OpeningAsked(second) < 1000; s++) { card.Act(game); game.Step(); }
        // Whoever warms everything patiently never strains a joint; this one was not so patient.
        Assert.True(game.Sim.Machines.Faults.Set(second, SteamGame.Joint, 400));
        // By the card alone, until a joint has been tightened once more.
        int cured = game.Cured(SteamGame.Joint);
        for (int s = 0; s < 3 * 900 * 60 && game.Phase != SteamPhase.Lost && game.Cured(SteamGame.Joint) == cured; s++) { card.Act(game); game.Step(); }
        Assert.True(game.Cured(SteamGame.Joint) > cured, string.Join("; ", card.Did.TakeLast(8)));
        for (int s = 0; s < 120 * 60 && (game.OpeningAsked(main) < 1000 || game.OpeningAsked(second) < 1000); s++) { card.Act(game); game.Step(); }
        Assert.Equal((1000, 1000), (game.OpeningAsked(main), game.OpeningAsked(second)));
        // Tightened for good, not only until it could no longer be heard.
        Assert.Contains(new[] { main, second }, v => game.Sim.Machines.Faults.Value(v, SteamGame.Joint) < 50);
        Assert.DoesNotContain(new[] { main, second }, v => game.Sim.Machines.Faults.Value(v, SteamGame.Joint) is > 100 and < 200);
    }

    /// <summary>Coal by the wagon costs half as long as the store stands, and no longer.</summary>
    [Fact]
    public void TheStoreHalvesThePriceOfCoal()
    {
        var game = Play(["store"], g => g.IsBuilt(g.Set("store")), emil: false);
        Assert.Equal(game.Level.Scuttle / 2, game.ScuttleCosts);
        Assert.Equal(new SteamGame(Mill).ScuttleCosts, game.Level.Scuttle);
        Assert.Equal(new SteamGame("steam-yard").ScuttleCosts, new SteamGame("steam-yard").Level.Scuttle);
        Assert.Equal((1050, 0), (game.StoreSaved(-1050), new SteamGame(Mill).StoreSaved(-1050)));
        // Whoever buys it knows what a boiler costs then: both are offered together, and its text has the prices as they are.
        var fresh = new SteamGame(Mill);
        Assert.Equal(fresh.Things["boiler"].After!["carding"], fresh.Things["coal_store"].After!["carding"]);
        Assert.Contains($"for {fresh.CostOf(fresh.Set("boiler_mid"))} crowns instead of {fresh.CostOf(fresh.Set("boiler"))}", fresh.AboutOf(fresh.Set("store")));
        // Once there is a second boiler it is no use to anybody.
        var two = Play(["boiler_mid"], g => g.IsBuilt(g.Set("boiler_mid")));
        Assert.DoesNotContain("second boiler", two.AboutOf(two.Set("store")));
    }

    /// <summary>While threads strain the card speaks of nothing else, and a rush that runs is the last to be cut off. The needle may stand as high as it likes.</summary>
    [Fact]
    public void WhileThreadsStrainTheCardStaysWithThem()
    {
        var game = new SteamGame(Mill);
        var card = new AdviceBot();
        int strained = 0;
        while (game.Day < 3)
        {
            if (game.ThreadsStrain)
            {
                strained++;
                foreach (var fire in game.Of("firebox")) fire.Node!.Opening = 1000;
                if (game.WaterLevel >= 350 && !game.Of("boiler").Any(b => b.Broken)) Assert.Equal("The threads strain", game.Advise().Title);
            }
            else card.Act(game);
            game.Step();
            if (strained > 600) return;
        }
        Assert.True(strained > 0);
    }

    /// <summary>A damper that was shut because the needle stood high is opened again before a promise, without waiting until the needle is low.</summary>
    [Fact]
    public void APromiseWantsAFullFire()
    {
        var game = new SteamGame(Mill);
        // Follows the card, but buys nothing: with regulators nobody has a damper in hand.
        void Act()
        {
            if (game.Phase == SteamPhase.Night) game.NextMorning();
            else if (game.Sim.Tick % 240 == 0 && game.Advise() is { Buys: null, Do: { } act }) act();
        }
        while (game.Asked == null && game.Day < 5)
        {
            Act();
            game.Step();
        }
        var wish = game.Asked!;
        game.Answer(game.Customer(wish.Def.Customer), true);
        while (game.Clock.TimeOfDay < wish.Def.BeginsAt - 1800)
        {
            Act();
            game.Step();
        }
        var fire = game.Of("firebox").First(f => !f.Broken);
        for (int i = 0; i < 60 * 60 && game.Clock.TimeOfDay < wish.Def.EndsAt; i++)
        {
            fire.Node!.Opening = 500;
            Assert.NotEqual("The needle is high", game.Advise().Title);
            if (game.Advise().Title == "Open the damper") return;
            Act(); // whatever else it wants first
            game.Step();
        }
        Assert.Fail($"never told to open it; {game.Clock.TimeText}, {game.Pressure / 100.0} bar, {game.Advise().Title}");
    }

    /// <summary>Every time somebody was cut off stands on the page, and until when.</summary>
    [Fact]
    public void ThePageTellsEveryCutOff()
    {
        var game = new SteamGame(Mill);
        var card = new AdviceBot();
        while (game.Clock.Paused || game.Clock.TimeOfDay < 8 * 3600)
        {
            card.Act(game);
            game.Step();
        }
        var floor = game.Customer("carding");
        foreach (bool off in new[] { true, false, true, false })
        {
            game.CutOff(floor, off);
            for (int i = 0; i < 240; i++) game.Step();
        }
        string note = Assert.Single(game.Page.Notes, n => n.Contains("Cut off: Carding floor"));
        Assert.Matches(@"^\d\d:\d\d  Cut off: Carding floor until \d\d:\d\d, again at \d\d:\d\d until \d\d:\d\d$", note);
    }

    [Fact]
    public void AWishThatNobodyAnswersIsOnThePage()
    {
        var game = new SteamGame(Mill);
        var card = new AdviceBot();
        while (game.Asked == null && game.Day < 5)
        {
            card.Act(game);
            game.Step();
        }
        var wish = game.Asked!;
        while (game.Clock.TimeOfDay < wish.Def.BeginsAt + 60)
        {
            card.Act(game);
            game.Step();
        }
        Assert.Contains(game.Page.Notes, n => n.Contains($"{game.Customer(wish.Def.Customer).Def.Title}: nobody answered them"));
    }

    [Fact]
    public void NobodyIsToldThatTheyCannotGetSomewhere()
    {
        foreach (string[] buys in new[] { new[] { "engine_top", "boiler_mid", "regulators" }, ["engine_low", "boiler_mid"], ["engine_mid", "boiler"] })
        {
            var game = new SteamGame(Mill);
            var bot = new SteamBot(new("mill", Floors, buys));
            var said = new List<string>();
            game.News += n => said.Add(n.Text);
            while (game.Day < 5 && game.Phase != SteamPhase.Lost)
            {
                if (game.CanHireAnother) game.Hire();
                bot.Act(game);
                game.Step();
            }
            Assert.DoesNotContain(said, t => t.Contains("does not get to"));
        }
    }

    /// <summary>The shaft is one for all: when it sags, the threads break on every floor that runs, and each then stands for half an hour. A floor that was cut off before has none to lose.</summary>
    [Fact]
    public void WhenTheShaftSagsThreadsBreakOnEveryFloorThatRuns()
    {
        var game = Play([], g => g.Day == 2 && g.Customers.Count(c => c.Spins) >= 2 && g.Clock.TimeOfDay > 10 * 3600, emil: false);
        var (first, second) = (game.Customer("carding"), game.Customer("spinning"));
        Assert.True(first.Spins && second.Spins);
        game.CutOff(second, true);
        Assert.False(second.Spins);
        int before = first.Broken, other = second.Broken;
        game.Sim.Machines.Of(game.Find("main")!)!.Node!.Opening = 0;
        for (int i = 0; i < 60 * 60 && first.Broken == before; i++)
        {
            game.Sim.Machines.Of(game.Find("main")!)!.Node!.Opening = 0;
            game.Step();
        }
        Assert.Equal((before + 1, other), (first.Broken, second.Broken));
        int broken = game.Customers.Count(c => c.Signed && c.Broken > 0);
        Assert.Equal((Service.Ties, first.Def.Thread * 60 / SteamGame.ClockRate, false), (first.Service, first.Ties, first.Spins));
        Assert.Contains(game.Page.Notes, n => n.Contains($"The floor stands until {game.TiedAt(first)}."));
        // It is in the save, takes nothing from the shaft and is paid for nothing, and wants its power all the same.
        using var memory = new MemoryStream();
        game.Save(memory);
        memory.Position = 0;
        var again = new SteamGame(Mill);
        again.Load(memory);
        Assert.Equal((first.Ties, 0), (again.Customer("carding").Ties, again.Customer("carding").Steadily));
        var (wanted, got, cents, ties) = (first.WantedToday, first.GotToday, first.CentsToday, first.Ties);
        string until = game.TiedAt(first);
        for (int i = 0; i < 60 * (ties - 2); i++) { game.Step(); Assert.Equal(0, first.Steadily); Assert.InRange(first.Ties, ties - 2 - i / 60, ties - i / 60); }
        Assert.InRange(Sim.Scenarios.ScenarioClock.ParseTime(until) - Sim.Scenarios.ScenarioClock.ParseTime(game.TiedAt(first)), -120, 120);
        Assert.True(first.WantedToday > wanted);
        Assert.InRange(first.GotToday - got, 0, first.Def.Wants * 10);
        Assert.InRange(first.CentsToday - cents, 0, 20);
        for (int i = 0; i < 60 * 4; i++) game.Step();
        Assert.Equal(0, first.Ties);
        // Once is once: a shaft that stands breaks nothing more.
        int all = game.Customers.Sum(c => c.Broken);
        for (int i = 0; i < 60 * 10; i++) game.Step();
        Assert.InRange(game.Customers.Sum(c => c.Broken), all, all + broken + 1);
    }

    /// <summary>Under the mark the threads hold for some seconds: whoever cuts one floor off in that time, as the card says, loses none. Whoever does nothing loses them on every floor.</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public void ThreadsStrainBeforeTheyBreak(bool cuts)
    {
        // Four floors on the old engine: too many.
        var game = Play([], g => g.Day >= 2 && g.ThreadsStrain && g.Customers.Count(c => c.Spins) >= 3 && g.Pressure >= 120, emil: false);
        Assert.True(game.ThreadsStrain && game.ShaftTurns < 200, $"day {game.Day}, {game.ShaftTurns}");
        int before = game.Customers.Sum(c => c.Broken);
        for (int s = 0; s < 40; s++)
        {
            if (cuts && game.Advise() is { Title: "The threads strain", Do: { } cut }) cut();
            for (int i = 0; i < 60; i++) game.Step();
            if (s == 5) Assert.Equal(before, game.Customers.Sum(c => c.Broken)); // so long they hold in any case
        }
        if (cuts) Assert.Equal(before, game.Customers.Sum(c => c.Broken));
        else Assert.True(game.Customers.Sum(c => c.Broken) >= before + 3);
    }

    /// <summary>Off and on again in one breath saves nobody, and whoever clicks what the card says is not told to cut the next floor while the shaft is coming back.</summary>
    [Fact]
    public void OneCutIsEnoughAndOffAndOnIsNoTrick()
    {
        SteamGame Strained() => Play([], g => g.Day >= 2 && g.ThreadsStrain && g.Customers.Count(c => c.Spins) >= 3 && g.Pressure >= 120, emil: false);
        var trick = Strained();
        int before = trick.Customers.Sum(c => c.Broken);
        foreach (var c in trick.Customers.Where(c => c.Spins).ToList()) { trick.CutOff(c, true); trick.CutOff(c, false); }
        for (int i = 0; i < 5 * 60; i++) trick.Step();
        Assert.True(trick.Customers.Sum(c => c.Broken) >= before + 3);

        // Two floors are more than the old engine makes at such a pressure: the card names two, once, and then the shaft comes back.
        var card = Strained();
        before = card.Customers.Sum(c => c.Broken);
        card.Advise().Do!();
        int off = card.Customers.Count(c => c.CutOff), on = card.Customers.Count(c => c.Signed && c.Open && !c.CutOff);
        Assert.True(off >= 1 && on >= 1);
        for (int s = 0; s < 10; s++)
        {
            Assert.Null(card.Advise() is { Title: "The threads strain" } again ? again.Do : null);
            for (int i = 0; i < 60; i++) card.Step();
        }
        Assert.Equal((before, off), (card.Customers.Sum(c => c.Broken), card.Customers.Count(c => c.CutOff)));
        Assert.True(card.ShaftTurns >= 206, $"{card.ShaftTurns}"); // well above the 200 at which they strain; with one floor off it stays at 197 to 204
        // Cutting off what is cut off already, and the like, changes nothing.
        var spins = card.Customers.First(c => c.Spins);
        int holds = spins.HoldsFor;
        card.CutOff(spins, false);
        Assert.Equal(holds, spins.HoldsFor);
    }

    /// <summary>What the level gives one to begin with is enough for the first two floors, day after day: only who takes on a third strains the threads.</summary>
    [Fact]
    public void TwoFloorsRunOnTheFirstBoilerWithoutStrain()
    {
        var game = new SteamGame(Mill);
        var bot = new SteamBot(new("mill", ["spinning"], ["regulators"]));
        while (game.Day <= 3)
        {
            bot.Act(game);
            game.Step();
            Assert.False(game.ThreadsStrain, $"day {game.Day} {game.Clock.TimeText}: {game.ShaftTurns} turns at {game.Pressure}");
        }
    }

    /// <summary>The card cuts off whoever signed today and counts from tomorrow, before those who can still have a good day; and the strain is news once, not once for each floor.</summary>
    [Fact]
    public void WhoCountsTodayStaysOn()
    {
        var news = new List<string>();
        var game = new SteamGame(Mill);
        game.News += n => news.Add(n.Text);
        var bot = new SteamBot(new("mill", Floors, ["regulators"]));
        while (!(game.ThreadsStrain && game.Customers.Any(c => c.Spins && c.Late) && game.Customers.Any(c => c.Spins && !c.Late && c.GoodDay)))
        {
            Assert.True(game.Day == 1, "no such moment on the first day");
            bot.Act(game);
            game.Step();
        }
        news.Clear();
        var good = game.Customers.Where(c => c.Spins && c.GoodDay).ToList();
        for (int i = 0; i < 4 * 60; i++) game.Step();
        Assert.Single(news, n => n.StartsWith("The threads strain!"));
        game.Advise().Do!();
        Assert.Contains(good, c => !c.CutOff);
        Assert.All(game.Customers.Where(c => c.Signed && c.Late), c => Assert.True(c.CutOff));
    }

    /// <summary>
    /// Two boilers and only the old engine: the needle is good and the shaft too weak for all. After the rescue the works are not to stand about for the
    /// rest of the day; it carries 14 then, and two floors go on working.
    /// </summary>
    [Fact]
    public void AtAGoodNeedleTwoFloorsGoOnAfterTheRescue()
    {
        var game = Play(["boiler"], g => g.Day >= 2 && g.ThreadsStrain && g.Customers.Count(c => c.Spins) >= 3 && g.Pressure >= 220 && g.Clock.TimeOfDay < 10 * 3600);
        Assert.True(game.ThreadsStrain);
        var card = new AdviceBot();
        while (game.Clock.TimeOfDay < 11 * 3600 + 1800)
        {
            if (game.Advise().Buys == null) card.Act(game); // with a new engine it would be another question
            game.Step();
        }
        Assert.True(game.Customers.Count(c => c.Spins) >= 2, string.Join(", ", game.Customers.Select(c => $"{c.Name} {(c.CutOff ? "cut off" : c.Spins ? "runs" : "stands")}")));
        Assert.InRange(game.MakesNow, 12, 14);
    }

    /// <summary>
    /// Once all is built, the wishes are what is left to do. One that the works can keep up brings its price, one beyond them only the usual one:
    /// so a yes to everything is no plan, and saying no all the time is a slow one.
    /// </summary>
    [Fact]
    public void AWishTooManyPaysTheUsualPrice()
    {
        var game = Play(["boiler", "engine_mid", "regulators"], g => g.Day == 4 && g.Clock.TimeOfDay > 6 * 3600 + 600);
        Assert.All(game.Customers, c => Assert.True(c.Signed));
        var bot = new SteamBot(new("mill", Floors, ["boiler", "engine_mid", "regulators"]));
        var finishing = game.Customer("finishing");
        long sold = 0;
        while (game.Clock.TimeOfDay < 11 * 3600 + 1800 + 120)
        {
            while (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), true);
            sold = Math.Max(sold, finishing.CentsToday);
            bot.Act(game);
            game.Step();
        }
        Assert.Contains(game.Page.Notes, n => n.Contains("Weaving floor: well done!"));
        Assert.Contains(game.Page.Notes, n => n.Contains("Finishing floor: you had promised."));
        Assert.True(finishing.CentsToday < sold - 1000, $"{sold} -> {finishing.CentsToday}");
    }

    /// <summary>The shop and the card must not say different things about the same purse: what is paid for with the money owed tonight is called that in both.</summary>
    [Fact]
    public void WhatIsBoughtWithTonightsMoneyIsCalledThat()
    {
        int seen = 0;
        foreach (int every in new[] { 4, 8, 12, 16 })
        {
            var game = new SteamGame("steam-mill");
            var bot = new AdviceBot(every);
            for (int i = 0; i < 60 * 60 * 12 && game.Day < 3; i++)
            {
                if (game.Phase == SteamPhase.Day && game.Advise() is { Title: "What to buy first?" } card)
                    foreach (var set in game.Shop.Where(game.BringsDebt))
                    {
                        seen++;
                        Assert.True(game.CostOf(set) <= game.Purse.Free && 100L * game.CostOf(set) > game.Purse.Cents - game.DueTonight);
                        Assert.Contains("in debt", game.AboutOf(set));
                        Assert.True(card.How.Contains("orange") || card.How.Contains(set.Title.Split(": ")[0].ToLowerInvariant()), card.How); // or another place for the same is named
                    }
                bot.Act(game);
                game.Step();
            }
        }
        Assert.True(seen > 0);
    }

    /// <summary>A card that complains for hours while all floors have what they want teaches nobody anything, and hides what there is to do.</summary>
    [Theory]
    [InlineData("steam-yard")]
    [InlineData("steam-mill")]
    public void ALowNeedleThatIsEnoughIsNotComplainedAbout(string level)
    {
        var game = new SteamGame(level);
        var bot = new AdviceBot(12);
        var card = new AdviceCard();
        int calm = 0, complains = 0;
        for (int i = 0; i < 60 * 60 * 20 && game.Day < 5; i++)
        {
            bot.Act(game);
            game.Step();
            if (i % 60 != 0 || game.Phase != SteamPhase.Day) continue;
            bool complaint = card.Now(game).Title == "The needle is low";
            var open = game.Customers.Where(c => c.Signed && c.Open && !c.Away).ToList();
            if (open.Count == 0 || game.Customers.Any(c => game.WishOf(c) is { State: RushState.Agreed or RushState.On }) || game.Pressure is < 120 or >= 170 || open.Any(c => c.Service != Service.Well)) complains = 0;
            else
            {
                calm++;
                complains = complaint ? complains + 1 : 0;
            }
            Assert.True(complains < 10, $"day {game.Day} {game.Clock.TimeText}: {game.Pressure / 100.0:0.0} bar"); // a card just shown may be read to its end
        }
        Assert.True(calm > 10, $"{calm}");
    }

    /// <summary>Whoever is sent up to the engine again and again lets the fire go out. That is what the page of the day has to say then, and not that it was the oil can.</summary>
    [Fact]
    public void AFireThatWentOutIsBlamedOnWhatItWas()
    {
        var game = new SteamGame("steam-mill");
        var bot = new AdviceBot();
        while (game.Workers.Count == 0 || game.Pressure < 180 || game.Customers.All(c => !c.Spins)) { bot.Act(game); game.Step(); }
        var engine = game.Sim.Entities.All.First(e => e.Def.Name == SteamDefs.SmallEngine);
        Assert.Single(game.Workers);
        bool out_ = false;
        for (int i = 0; i < 60 * 60 * 6 && !out_ && game.Phase == SteamPhase.Day; i++)
        {
            if (game.Errands.Count == 0) game.SetOpening(engine, game.OpeningAsked(engine) == 500 ? 600 : 500);
            game.Step();
            out_ = game.Page.Notes.Any(n => n.Contains("A fire has burnt down"));
        }
        Assert.True(out_);
        Assert.Contains(game.Page.Notes, n => n.Contains("A fire has burnt down: Ada was on another errand"));
        Assert.DoesNotContain("oil can", game.Question());
        Assert.Contains("another errand", game.Question());
    }

    /// <summary>On day 2 the shaft loses a turn a second at the best of needles. Whoever reads the card hears of it well before the threads strain, whatever else there is to buy or to sign.</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(9)]
    [InlineData(16)]
    public void ThereIsAWordBeforeTheThreadsStrain(int every)
    {
        var game = new SteamGame("steam-mill");
        var bot = new AdviceBot(every);
        int warned = -1, strained = 0;
        for (int i = 0; i < 60 * 60 * 12 && game.Day < 3; i++)
        {
            bot.Act(game);
            game.Step();
            if (i % 60 != 0 || game.Phase != SteamPhase.Day || game.Day != 2) continue;
            if (warned >= 0) warned++;
            if (game.Advise().Title == "The shaft slows down") warned = Math.Max(warned, 0);
            if (!game.ThreadsStrain || strained > 0) continue;
            strained = i;
            Assert.True(warned >= 15, $"{game.Clock.TimeText}: {warned}");
        }
        Assert.True(strained > 0);
    }

    /// <summary>With an empty shop the card says when the dealer comes and with what, and it has to be true to the quarter of an hour, or it is worse than nothing.</summary>
    [Fact]
    public void TheDealerComesWhenTheCardSaid()
    {
        var game = new SteamGame("steam-mill");
        var bot = new AdviceBot(8);
        string said = "";
        while (game.Day == 1 && !game.Shop.Any(s => s.Name == "boiler"))
        {
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), true);
            bot.Act(game);
            game.Step();
            if (said == "" && game.Phase == SteamPhase.Day && game.Clock.TimeOfDay > 9 * 3600 && game.Advise().How is var how && how.StartsWith("From about ")) said = how;
        }
        Assert.Matches(@"a second boiler \((from )?\d+\), a new engine \((from )?\d+\) and a coal store \(\d+\)", said);
        var at = said["From about ".Length..].Split(' ')[0].Split(':').Select(int.Parse).ToArray();
        Assert.InRange(game.Clock.TimeOfDay - (at[0] * 3600 + at[1] * 60), -1200, 1200);
    }

    /// <summary>While somebody waits to be taken on, a glass or a needle that is only a little high does not push in: from 4 bar on, or nearly full, it does.</summary>
    [Theory] [InlineData("steam-yard")] [InlineData(Mill)]
    public void SmallCareDoesNotInterruptADecision(string level)
    {
        int waited = 0;
        foreach (int every in new[] { 4, 9, 14, 20 })
        {
            var game = new SteamGame(level);
            var bot = new AdviceBot(every);
            for (int i = 0; i < 60 * 60 * 6 && game.Day == 1; i++)
            {
                if (game.CanHire && game.Pressure is >= 200 and <= 400)
                {
                    waited++;
                    Assert.DoesNotContain(game.Advise().Title, new[] { "The needle is high" });
                    if (game.Sim.Networks.FindGauge("glass")!.Value <= 900) Assert.NotEqual("Less water", game.Advise().Title);
                }
                bot.Act(game);
                game.Step();
            }
        }
        Assert.True(waited > 0);
    }

    /// <summary>When the shaft slows down while somebody asks for more, the card says what a yes would come to; once the question is answered it says no more of it.</summary>
    [Fact]
    public void ASlowShaftAndAnOpenQuestionAreSaidTogether()
    {
        var game = new SteamGame(Mill);
        var bot = new AdviceBot(8);
        while (game.Day < 4 && !(game.Asked != null && game.Advise().Title == "The shaft slows down")) { bot.Act(game); game.Step(); }
        var wish = game.Asked!;
        Assert.NotNull(wish);
        Assert.Contains($"still asks: a yes makes it {game.PeakWith(wish)} units from {wish.Def.From} on.", game.Advise().How);
        Assert.True(game.Advise().Wants); // it has no button, but the pace that runs through quiet hours must stop at it
        game.Answer(game.Customer(wish.Def.Customer), false);
        Assert.DoesNotContain("still asks", game.Advise().How);
    }

    /// <summary>Engines are oiled at the outer bearing beyond the wheel, where it smokes; and wherever one can be bought there is room to stand for that, before it or behind it.</summary>
    [Theory] [InlineData(Mill, "engine_low")] [InlineData(Mill, "engine_mid")] [InlineData(Mill, "engine_top")] [InlineData("steam-yard", "engine")]
    public void TheBearingByTheWheelCanBeReached(string level, string bought)
    {
        var game = new SteamGame(level);
        var bot = new AdviceBot();
        while (game.Day < 8 && !game.IsBuilt(game.Set(bought)))
        {
            Assert.NotEqual(SteamPhase.Lost, game.Phase);
            if (game.Advise() is { Title: var title } && title != "What to buy first?" && !title.Contains(": buy it now?")) bot.Act(game);
            if (game.Phase == SteamPhase.Night) game.NextMorning();
            SteamBot.Buy(game, game.Set(bought));
            game.Step();
        }
        Assert.True(game.IsBuilt(game.Set(bought)));
        foreach (var engine in game.Of(SteamDefs.SmallEngine).Concat(game.Of(SteamDefs.NewEngine)))
        {
            var place = Assert.Single(game.Sim.WorkPlacesOf(engine.Entity!));
            Assert.True(place.State == WorkPlaceState.Reached, $"{engine.Def!.Name} at {engine.Entity!.Cell}: {place.State}");
            Assert.All(place.From, from => Assert.DoesNotContain(game.World.Entities.At(from), e => e.Def.Name.EndsWith("pipe")));
        }
    }

    /// <summary>A question that waits for an answer is never hidden behind a card on which there is nothing to press.</summary>
    [Theory] [InlineData("steam-yard", 6)] [InlineData("steam-yard", 14)] [InlineData(Mill, 6)] [InlineData(Mill, 14)]
    public void AnOpenQuestionGoesBeforeWaiting(string level, int every)
    {
        var game = new SteamGame(level);
        var bot = new AdviceBot(every);
        int open = 0;
        while (game.Day < 6)
        {
            bot.Act(game); // which leaves every question open
            game.Step();
            if (game.Sim.Tick % 30 != 0 || game.Phase != SteamPhase.Day || game.Asked == null) continue;
            open++;
            var card = game.Advise();
            Assert.False(card.Title is "Keep it steady" or "The needle is low" || card.Title.EndsWith("too much for now"), $"day {game.Day} {game.Clock.TimeText}: {card.Title}");
        }
        Assert.True(open > 100);
    }

    /// <summary>Whoever signs late is asked late: the question is new from then on, not from the hour that was planned, and also after loading.</summary>
    [Fact]
    public void AQuestionIsNewFromWhenItWasAsked()
    {
        var game = new SteamGame("steam-yard");
        var bot = new AdviceBot(4);
        // The card is followed, only the printers are not signed before ten on the second day.
        while (game.Day < 2 || game.Clock.TimeOfDay < 10 * 3600) { if (game.Advise().Title != "Sign: Printing-house") bot.Act(game); game.Step(); }
        var late = game.Customer("printers");
        Assert.True(!late.Signed && game.IsOffered(late));
        Assert.True(game.Accept(late).IsNone);
        for (int i = 0; i < 60 * 10 && game.WishOf(late) == null; i++) game.Step();
        var wish = game.WishOf(late)!;
        Assert.InRange(wish.Since, 10 * 3600, 11 * 3600);
        Assert.True(wish.Def.AsksAt < 9 * 3600);
        using var file = new MemoryStream();
        game.Save(file);
        file.Position = 0;
        var other = new SteamGame("steam-yard");
        other.Load(file);
        Assert.Equal(wish.Since, other.WishOf(other.Customer(late.Name))!.Since);
    }

    /// <summary>
    /// All who run have a promise, and the threads strain: if the first promise is over before they break, nobody is to be cut off for it. On day 3 a card had said "cut off the finishing floor" thirteen minutes before the end,
    /// and that cost the promise. Also if the other one goes on for longer: then it is the one that is over that can be cut off afterwards.
    /// </summary>
    [Theory]
    [InlineData("16:30")] [InlineData("17:30")]
    public void NobodyIsCutOffForAPromiseThatIsNearlyOver(string weavingUntil)
    {
        int seen = 0;
        for (int every = 4; every <= 20 && seen < 3; every += 2)
        {
            var game = new SteamGame(Mill);
            int circus = Array.FindIndex(game.Level.Rushes, r => r.Day == 3 && r.Customer == "weaving");
            var old = game.Level.Rushes[circus];
            game.Level.Rushes[circus] = new(old.Day, old.Customer, old.Asks, old.From, weavingUntil, old.Extra, old.Pays, old.Why);
            var bot = new AdviceBot(every);
            string kept = "";
            bool broke = false;
            game.News += n =>
            {
                if (n.Text.Contains("well done")) kept += n.Text;
                broke |= n.Text.Contains("threads broke");
            };
            while (game.Day < 3 || game.Day == 3 && game.Clock.TimeOfDay < 16.4 * 3600 && !game.Advise().How.StartsWith("Hold on!", StringComparison.Ordinal))
            {
                if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), true);
                bot.Act(game);
                game.Step();
            }
            var card = game.Advise();
            if (!card.How.StartsWith("Hold on!", StringComparison.Ordinal)) continue;
            seen++;
            Assert.Null(card.Do);
            Assert.Contains(weavingUntil == "16:30" ? "last until 16:30, and then your promises are over" : "last until 16:30, and then the finishing floor's promise is over", card.How);
            Assert.All(game.Customers, c => Assert.True(!c.CutOff || game.WishOf(c) is not { State: RushState.On }));
            (kept, broke) = ("", false);
            while (game.Clock.TimeOfDay < 16.5 * 3600) game.Step();
            for (int i = 0; i < 60; i++) game.Step();
            Assert.Contains("Finishing floor: well done", kept);
            Assert.False(broke);
            if (weavingUntil == "16:30") continue;
            if (game.Advise() is { Title: "The threads strain", Do: { } cut }) cut();
            Assert.False(game.Customer("weaving").CutOff); // theirs goes on
        }
        Assert.True(seen > 0);
    }

    /// <summary>Weavers without yarn take no power. On a low needle they used to keep the place of the spinners, who alone can help them, and no card came until everybody shut.</summary>
    [Fact]
    public void WhoeverStandsWithoutWorkKeepsNobodyOut()
    {
        var game = new SteamGame(Mill);
        var bot = new AdviceBot(8);
        while (!(game.Day == 3 && game.Clock.TimeOfDay > 14 * 3600)) // a day without a promise: nobody answers
        {
            Assert.True(game.Day < 4);
            bot.Act(game);
            game.Step();
        }
        var (carding, spinning, weaving, finishing) = (game.Customer("carding"), game.Customer("spinning"), game.Customer("weaving"), game.Customer("finishing"));
        Assert.DoesNotContain(game.Wishes, w => w.State is RushState.Agreed or RushState.On);
        game.CutOff(carding, true);
        game.CutOff(spinning, true);
        game.CutOff(weaving, false);
        game.CutOff(finishing, false);
        // Only the old engine turns: as little as the new one gives on a low needle.
        foreach (var engine in game.Of(SteamDefs.NewEngine)) engine.Node!.Opening = 0;
        foreach (var engine in game.Of(SteamDefs.SmallEngine)) engine.Node!.Opening = 1000;
        int all = game.WantsNow(weaving) + game.WantsNow(finishing) + game.WantsNow(carding), room = game.WantsNow(finishing) + game.WantsNow(carding);
        while (!(weaving.Bare && game.MakesNow >= room && game.MakesNow < all))
        {
            Assert.True(game.Clock.TimeOfDay < 18 * 3600, $"bare {weaving.Bare}, makes {game.MakesNow}, wanted {room} to {all}");
            game.Step();
        }
        Advice card = game.Advise();
        for (int i = 0; i < 60 * 20 && !card.Title.StartsWith("Let them on again", StringComparison.Ordinal); i++)
        {
            game.Step();
            card = game.Advise();
        }
        Assert.Equal("Let them on again: Carding floor", card.Title); // the spinners have no wool without them
        Assert.Contains("stands for want of yarn", card.How);
        Assert.True(card.Do!().IsNone);
        Assert.Equal("Swap them", card.Act); // for it does both
        Assert.Equal((false, true), (carding.CutOff, weaving.CutOff));

        // Nobody is sent for a floor that shuts in a quarter of an hour, nor for one without yarn while the spinners stand, or when they have gone home.
        game.CutOff(carding, true);
        while (game.Clock.TimeOfDay < 18 * 3600 + 3000)
        {
            if (game.Clock.TimeOfDay > 18 * 3600 - 1200) Assert.False(game.Advise().Title is "Let them on again: Carding floor" or "Let them on again: Spinning floor" or "Let them on again: Weaving floor", $"{game.Clock.TimeText} {game.Advise().Title}");
            game.Step();
        }
        Assert.True(weaving is { Bare: true, Open: true } && !carding.Open && !spinning.Open);
    }

    /// <summary>A mill in which the tall engine has just been finished, bought all at once in a quiet hour.</summary>
    private static (SteamGame Game, Machine Tall) WithATallEngine()
    {
        var game = new SteamGame(Mill);
        var bot = new AdviceBot(8);
        var set = game.Level.Sets.First(s => s.Name == "tall_up");
        while (!(game.Day >= 3 && game.IsOpen(game.Set(set.Name)) && game.Quiet && game.Pressure > 200 && game.Workers.Count > 0))
        {
            Assert.True(game.Day < 5);
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), wish.Def.Extra < 6);
            if (game.Advise().Buys?.Name.StartsWith("tall", StringComparison.Ordinal) != true) bot.Act(game);
            game.Step();
        }
        game.Purse.Cents = 40_000;
        for (int i = 0; i < 60 * 60 && !game.IsBuilt(game.Set(set.Name)); i++)
        {
            if (!game.IsWaiting(game.Set(set.Name))) game.Place(game.Set(set.Name));
            game.Step();
        }
        Assert.True(game.IsBuilt(game.Set(set.Name)));
        return (game, game.Of(LargeMachines.Upright).Single());
    }

    /// <summary>The tall engine does not simply run: it comes shut, wants a crack of steam until it is warm, and only then counts.</summary>
    [Fact]
    public void TheTallEngineIsWarmedAndThenStarted()
    {
        var (game, tall) = WithATallEngine();
        for (int i = 0; i < 60 * 10; i++) game.Step();
        Assert.Equal(0, tall.Node!.TotalCycles); // it drinks nothing before somebody lets it
        int without = game.CouldMake;
        Assert.True(game.SetOpening(tall.Entity!, SteamGame.Crack).IsNone);
        while (tall.Node.Opening == 0) game.Step(); // somebody has to go there
        long from = game.Clock.TimeOfDay;
        int said = 0;
        var instead = new Dictionary<string, int>();
        for (int i = 0; i < 60 * 60 && SteamGame.ColdFor(tall.Entity!) > 0; i++)
        {
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), false); // an offer goes first
            if (game.Advise().Title == "The tall engine warms up") said++; // the boiler upstairs is cold as well, but this is what one waits for
            else instead[game.Advise().Title] = instead.GetValueOrDefault(game.Advise().Title) + 1;
            game.Step();
        }
        Assert.True(said > 60 * 10, $"the card spoke of it for {said / 60} seconds, instead of it {string.Join(", ", instead)}");
        Assert.InRange((game.Clock.TimeOfDay - from) / 60, 28, 34); // half an hour of the day, however fast the day goes by
        Assert.Equal(without, game.CouldMake);

        // Half warm it is half warm in a save as well.
        using var file = new MemoryStream();
        game.Save(file);
        file.Position = 0;
        var other = new SteamGame(Mill);
        other.Load(file);
        Assert.True(SteamGame.IsUnproved(other.Of(LargeMachines.Upright).Single().Entity!));

        string news = "";
        game.News += n => news += n.Text;
        Assert.True(game.SetOpening(tall.Entity!, 1000).IsNone);
        for (int i = 0; i < 60 * 40 && SteamGame.IsUnproved(tall.Entity!); i++) game.Step();
        Assert.Contains("The tall engine runs!", news);
        Assert.DoesNotContain("heavy thud", news);
        Assert.True(game.CouldMake >= without + 8, $"{without} and then {game.CouldMake}"); // its boiler alone already gives the old engine work
    }

    /// <summary>Opened all the way while it is cold it knocks: nothing breaks, but the throttle is shut again and the bearing wants oil.</summary>
    [Fact]
    public void AColdTallEngineKnocks()
    {
        var (game, tall) = WithATallEngine();
        string news = "";
        game.News += n => news += n.Text;
        Assert.True(game.SetOpening(tall.Entity!, 1000).IsNone);
        // While somebody is on the way there it is not too late.
        var card = game.Advise();
        Assert.Equal(("Too far: the tall engine is cold", true), (card.Title, card.Urgent));
        Assert.True(card.Do!().IsNone);
        for (int i = 0; i < 60 * 30 && tall.Node!.Opening == 0; i++) game.Step();
        Assert.Equal(SteamGame.Crack, tall.Node!.Opening);
        Assert.True(game.SetOpening(tall.Entity!, 0).IsNone);
        for (int i = 0; i < 60 * 10 && tall.Node.Opening > 0; i++) game.Step();
        Assert.DoesNotContain("heavy thud", news);
        Assert.True(SteamGame.ColdFor(tall.Entity!) > 0, "warm before it could knock");

        Assert.True(game.SetOpening(tall.Entity!, 1000).IsNone);
        for (int i = 0; i < 60 * 60 && !news.Contains("heavy thud"); i++) game.Step();
        Assert.Contains("A heavy thud!", news);
        Assert.False(tall.Broken);
        Assert.Equal(0, tall.Node!.Opening);
        Assert.Equal(SteamGame.WarmsFor, SteamGame.ColdFor(tall.Entity!));
        Assert.Contains(game.Ails(), a => a.Thing == tall.Entity && a.Fault.Name == SteamGame.Bearing);
    }

    /// <summary>With an engine that drinks the needle stands low while the shaft makes all its turns. That is no reason to ring in the middle of a promise.</summary>
    [Theory] [InlineData(4)] [InlineData(8)]
    public void NobodyRingsForTheNeedleWhileTheShaftIsWellUp(int every)
    {
        var game = new SteamGame(Mill);
        var bot = new AdviceBot(every);
        int rung = 0, spared = 0;
        game.News += n =>
        {
            if (!n.Text.StartsWith("The needle is down", StringComparison.Ordinal)) return;
            rung++;
            Assert.True(game.ShaftTurns < 260, $"day {game.Day} {game.Clock.TimeText}: {game.ShaftTurns} turns");
        };
        while (game.Day < 5)
        {
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), true);
            if (game.Pressure < SteamGame.GoodNeedle && game.ShaftTurns >= 290 && game.Wishes.Any(w => w.State == RushState.On)) spared++;
            bot.Act(game);
            game.Step();
        }
        Assert.True(rung > 0 && spared > 0, $"rung {rung}, spared {spared}");
    }

    /// <summary>Bought at noon it stood there without a word until the evening, for the needle was low; and then the card wanted somebody cut off for want of power.</summary>
    [Fact]
    public void ALowNeedleDoesNotHideTheColdEngine()
    {
        var (game, tall) = WithATallEngine();
        foreach (var w in game.Wishes.Where(w => w.State == RushState.Asked).ToList()) game.Answer(game.Customer(w.Def.Customer), false);
        var bot = new AdviceBot(4);
        bool asked = false;
        for (int i = 0; i < 60 * 60 * 8 && !asked; i++)
        {
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), false);
            foreach (var fire in game.Of("firebox")) fire.Node!.Opening = Math.Min(fire.Node.Opening, game.Pressure > 160 ? 0 : 1000);
            asked = game.Advise() is { Title: "Start the tall engine?" } && game.Pressure < SteamGame.GoodNeedle;
            if (game.Advise().Title != "Start the tall engine?") bot.Act(game);
            game.Step();
        }
        Assert.True(asked, "never asked below the good needle");
        Assert.Equal(0, tall.Node!.TotalCycles);
    }

    /// <summary>The card asks when somebody could do it, and whoever says "Ask me at noon" or "tomorrow" is asked then.</summary>
    [Fact]
    public void WhoeverSaysLaterIsAskedAgainLater()
    {
        var (game, tall) = WithATallEngine();
        Advice? card = null;
        var bot = new AdviceBot(4);
        for (int i = 0; i < 60 * 60 * 10 && card == null; i++)
        {
            if (game.Advise() is { Title: "Start the tall engine?" } asks) card = asks;
            else bot.Act(game);
            game.Step();
        }
        Assert.NotNull(card);
        Assert.Equal(2, card.Or!.Count);
        var (day, hour) = (game.Day, game.Clock.TimeOfDay);
        Assert.True(card.Or[1].Do().IsNone);
        for (int i = 0; i < 60 * 60 * 10 && game.Advise().Title != "Start the tall engine?"; i++)
        {
            bot.Act(game);
            game.Step();
        }
        Assert.Equal("Start the tall engine?", game.Advise().Title);
        Assert.True(game.Day > day || hour < 12 * 3600 && game.Clock.TimeOfDay >= 12 * 3600, $"asked on day {day} at {hour / 3600}, and again on day {game.Day} at {game.Clock.TimeText}");
        Assert.Equal(0, tall.Node!.TotalCycles);
    }

    /// <summary>Threads go four times as fast on a shaft under the slowest speed of their floor, and one that is short of steam sinks that far.</summary>
    [Theory]
    [InlineData(6, 188, 13, 0.5, true)] // the evening of day 3
    [InlineData(12, 188, 13, 0.5, false)] // no time left to do anything afterwards
    [InlineData(6, 165, 13, 0.5, false)] // under 170 already
    [InlineData(2, 165, 13, 0.5, true)]
    [InlineData(6, 180, 13, 5, false)] // under it in two seconds
    [InlineData(6, 180, 20, 5, false)]
    [InlineData(6, 180, 13, 0, true)]
    public void ThreadsHoldOutOrNot(double seconds, int turns, int holds, double sinks, bool holdsOut) => Assert.Equal(holdsOut, SteamGame.HoldOut(seconds, turns, 170, holds, sinks));

    /// <summary>An offer for hours that somebody else has been promised says so by name, and only then.</summary>
    [Fact]
    public void AnOfferNamesWhoWasPromisedTheSameHours()
    {
        var game = new SteamGame(Mill);
        var bot = new AdviceBot(8);
        int same = 0, free = 0;
        while (game.Day < 5)
        {
            if (game.Asked is { } wish)
            {
                bool clashes = game.Wishes.Any(w => w != wish && w.State is RushState.Agreed or RushState.On && w.Def.BeginsAt < wish.Def.EndsAt && wish.Def.BeginsAt < w.Def.EndsAt);
                Assert.Equal(clashes, game.SumOf(wish).Contains("ou have promised the "));
                if (clashes) same++;
                else free++;
                game.Answer(game.Customer(wish.Def.Customer), true);
            }
            bot.Act(game);
            game.Step();
        }
        Assert.True(same > 0 && free > 0);
    }

    /// <summary>The threads have begun to strain in this second, and not a while ago with another needle.</summary>
    private static bool JustStrains(SteamGame game) => game.ThreadsStrain && game.Customers.Where(c => c.Spins).Min(c => c.HoldsFor) >= 19;

    /// <summary>Whoever reads the card first and clicks after some seconds still saves every thread, with one click.</summary>
    [Theory]
    [InlineData("", 100, 165)]
    [InlineData("engine_mid", 100, 165)]
    [InlineData("", 166, 260)]
    public void ThereIsTimeToReadTheCard(string buys, int low, int high)
    {
        var strained = Play(buys == "" ? [] : [buys], g => g.Day >= 2 && JustStrains(g) && g.Customers.Count(c => c.Spins) >= 3 && g.Pressure >= low && g.Pressure <= high, emil: false);
        Assert.True(strained.ThreadsStrain);
        using var kept = new MemoryStream();
        strained.Save(kept);
        foreach (int reads in new[] { 0, 3, 6 })
        {
            var game = new SteamGame("steam-mill");
            game.Load(new MemoryStream(kept.ToArray()));
            int before = game.Customers.Sum(c => c.Broken), waited = 0;
            for (int s = 0; s < 40; s++)
            {
                if (game.Advise() is { Title: "The threads strain", Do: { } cut } && waited++ >= reads)
                {
                    cut();
                    waited = 0;
                }
                for (int i = 0; i < 60; i++) game.Step();
            }
            Assert.True(game.Customers.Sum(c => c.Broken) == before, $"after {reads} s of reading {game.Customers.Sum(c => c.Broken) - before} threads broke");
        }
    }

    /// <summary>At noon the floors shut, and nothing runs that could break: whoever mends the joint then, and is late with the steam at one, has lost time but no threads.</summary>
    [Fact]
    public void NoThreadBreaksThatDidNotRun()
    {
        var game = Play(["boiler", "engine_mid"], g => g.Customers.Count(c => c.Spins) >= 3 && g.Clock.TimeOfDay is > 11 * 3600 and < 12 * 3600, emil: false);
        while (game.Clock.TimeOfDay < 12 * 3600 + 120) game.Step();
        Assert.DoesNotContain(game.Customers, c => c.Spins);
        int before = game.Customers.Sum(c => c.Broken);
        while (game.Clock.TimeOfDay < 13 * 3600 + 1200)
        {
            game.Sim.Machines.Of(game.Find("main")!)!.Node!.Opening = 0;
            game.Step();
        }
        Assert.True(game.Customers[0].Open);
        Assert.Equal(before, game.Customers.Sum(c => c.Broken));
    }

    /// <summary>With two, each stays on their floors: Ada in the cellar, Emil above it, also when he has a fire to stoke there and the coal is down in the cellar.</summary>
    [Fact]
    public void EmilStokesTheFireUpstairs()
    {
        var game = Play(["boiler_mid"], g => g.Workers.Count == 2 && g.IsBuilt(g.Set("boiler_mid")));
        var (ada, emil) = (game.Sim.Agents.Single(a => a.Name == SteamGame.Stoker), game.Sim.Agents.Single(a => a.Name == SteamGame.Helper));
        var fire = game.Find("fire_2")!;
        game.SetOpening(fire, 1000);
        for (int i = 0; i < 60 * 20; i++) game.Step(); // whatever was begun before
        bool stoked = false;
        for (int i = 0; i < 60 * 60; i++)
        {
            game.Step();
            stoked |= game.CoalOn(fire) > 0;
            Assert.True(ada.Cell.Y < 5, $"Ada is up at {ada.Cell}");
        }
        Assert.True(stoked);
    }

    /// <summary>Moving a machine costs half of it, and what is in the way of another is the machine itself, not a valve that was left behind.</summary>
    [Fact]
    public void AMachineTakenDownMakesRoomAndGivesBackHalf()
    {
        var game = Play(["boiler_mid"], g => g.IsBuilt(g.Set("boiler_mid")));
        Assert.False(game.IsOpen(game.Set("boiler")) || game.IsOpen(game.Set("engine_mid")));
        Assert.True(game.IsOpen(game.Set("engine_low")) && game.IsOpen(game.Set("engine_top")));
        long before = game.Purse.Cents;
        foreach (var name in new[] { "boiler", "firebox" })
        {
            var thing = game.Of(name).Select(m => m.Entity!).Single(e => e.Cell.Y >= 5);
            Assert.True(game.Sim.Building.TakeDown([game.Sim.Building.At(thing.Cell).First(t => t.Entity == thing)]).Ok);
        }
        Assert.Equal(before + 50 * (game.Things["boiler"].Cost + game.Things["firebox"].Cost), game.Purse.Cents, 50.0);
        Assert.NotNull(game.Find("main_2"));
        Assert.True(game.IsOpen(game.Set("boiler")) && game.IsOpen(game.Set("engine_mid")));
        Assert.False(game.IsOpen(game.Set("third_regulator")));
    }

    /// <summary>The named plans, which know the yard by its names, can play here as well: a window with <c>--level=mill --bot=greedy</c> is watched by people and by the gate.</summary>
    [Theory]
    [InlineData("greedy")] [InlineData("thrifty")] [InlineData("cautious")]
    public void TheNamedPlansPlayTheMillToo(string name)
    {
        var game = new SteamGame(Mill);
        var bot = new SteamBot(new[] { SteamBot.Greedy, SteamBot.Thrifty, SteamBot.Cautious }.Single(p => p.Name == name));
        while (game.Day < 6 && game.Phase != SteamPhase.Lost) { bot.Act(game); game.Step(); }
        Assert.NotEqual(SteamPhase.Lost, game.Phase);
        Assert.Equal(3, bot.Bought);
        Assert.Single(game.Sets, s => s.Name.StartsWith("engine") && game.IsBuilt(s));
        Assert.True(game.Customers.Count(c => c.Signed) >= 3);
    }

    [Fact]
    public void WhoeverDoesOnlyWhatTheAdviceSaysGetsThroughTheMill()
    {
        var game = new SteamGame(Mill);
        var bot = new AdviceBot();
        while (game.Phase != SteamPhase.Lost && !(game.Phase == SteamPhase.Night && (game.Praised || game.Day >= 9)))
        {
            bot.Act(game);
            game.Step();
        }
        Assert.True(game.Praised, $"not done on day {game.Day}, {game.Purse.Crowns} crowns, {string.Join("/", game.Customers.Select(c => c.GotToday * 100 / Math.Max(1, c.WantedToday)))}: {string.Join("; ", bot.Did.TakeLast(12))}");
    }

    /// <summary>The shaft turns as fast after loading as before, already before the first step: the first card reckons with it.</summary>
    [Theory]
    [InlineData("steam-yard")] [InlineData(Mill)]
    public void ALoadedGameKnowsItsShaftAtOnce(string level)
    {
        var game = new SteamGame(level);
        var hand = new AdviceBot();
        while (game.Clock.TimeOfDay < 8 * 3600)
        {
            hand.Act(game);
            game.Step();
        }
        Assert.True(game.ShaftTurns > 0);
        using var memory = new MemoryStream();
        game.Save(memory);
        memory.Position = 0;
        var again = new SteamGame(level);
        again.Load(memory);
        Assert.Equal(game.ShaftTurns, again.ShaftTurns);
        Assert.Equal(game.Advise().Title, again.Advise().Title);
    }
}
