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
            if (game.Asked is { } wish) { game.Answer(game.Customer(wish.Def.Customer), game.Pressure > 220 && game.PeakWith(wish) <= game.Makes); _acted = game.Sim.Tick; return; }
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
        Until(game, reader, () => reader.Shown[^1].Title is "A hiss: do you hear it?" or "Tighten the joint"); // the second if it comes out only at noon; both teach the same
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
        while (game.Asked == null)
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
        var who = game.Customer(game.Asked!.Def.Customer);
        Assert.True(game.Answer(who, yes).IsNone);
        Assert.False(game.Answer(who, yes).IsNone); // once is enough
        To(game, bot, 15 * Hour - 60);
        int mood = who.Mood;
        long before = who.CentsToday;
        To(game, bot, 16 * Hour + 120);
        Assert.Null(game.WishOf(who));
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
        var who = game.Customer(game.Asked!.Def.Customer);
        game.Answer(game.Customer("joinery"), true);
        To(game, bot, 14 * Hour + 2400); // early enough for Ada to get there, and for the wheels to run down
        game.SetOpening(game.Find("main")!, 0);
        int mood = who.Mood;
        To(game, null, 16 * Hour + 60);
        Assert.True(who.Mood <= mood - 15, $"{mood}, then {who.Mood}");
        Assert.Contains(game.Page.Notes, n => n.Contains("you had promised"));
    }

    /// <summary>
    /// The fair of day 4 is a little more than the finished yard can do: whoever only says yes breaks the promise, whoever wakes the old engine for it keeps it.
    /// The card says so while there is still time, and what was missing at the end. In the evening nobody stays cut off.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCountyFairTakesMoreThanAYes(bool gives)
    {
        var game = new SteamGame();
        var bot = new SteamBot(new("yard", ["weavers", "printers", "fair"], ["regulators", "boiler", "engine"]));
        while (game.Day < 4)
        {
            bot.Act(game);
            game.Step();
        }
        var card = new AdviceBot();
        bool asked = false;
        while (game.Clock.TimeOfDay < 16 * Hour + 1860)
        {
            if (game.Asked is { } wish)
            {
                game.Answer(game.Customer(wish.Def.Customer), true);
            }
            if (game.Advise() is { Title: "Wake the old engine" } way)
            {
                asked = true;
                if (gives) way.Do!();
                else
                {
                    game.Step();
                    continue;
                }
            }
            card.Act(game);
            game.Step();
        }
        Assert.True(asked);
        Assert.Contains(game.Page.Notes, n => n.Contains(gives ? "Fairground: well done!" : "the needle was good, but the shaft sagged to"));
        Assert.All(game.Customers.Where(c => c.Signed), c => Assert.True(c.GoodDay)); // with both engines nobody has to do without for it
        while (game.Day < 5)
        {
            bot.Act(game);
            game.Step();
        }
        Assert.DoesNotContain(game.Customers, c => c.CutOff);
    }

    /// <summary>The county fair is told of on the evening before. Whoever signs the fairground too late to get ready for it gets the offer on another morning, also after a load; but not on the king's day, or his order for the same fairground would have no place.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCountyFairWaitsForWhoeverSignsLate(bool late)
    {
        var game = new SteamGame();
        var bot = new SteamBot(new("yard", ["weavers", "printers"], ["regulators", "boiler", "engine"]));
        void Until(int day, long time)
        {
            while (game.Day < day || game.Phase == SteamPhase.Night || game.Clock.TimeOfDay < time)
            {
                if (game.Phase == SteamPhase.Night && game.Day == 3) Assert.Contains("the fairground will want 24 units of power", game.Tidings());
                bot.Act(game);
                game.Step();
            }
        }
        var fair = game.Customer("fair");
        Until(4, late ? 14 * Hour + 600 : 7 * Hour);
        Assert.True(game.Accept(fair).IsNone);
        Until(4, late ? 14 * Hour + 1500 : 8 * Hour);
        Assert.Equal(!late, game.Wishes.Any(w => w.Def.Customer == "fair"));
        if (!late) return;
        using var file = new MemoryStream();
        game.Save(file);
        file.Position = 0;
        game = new SteamGame();
        game.Load(file);
        fair = game.Customer("fair");
        while (game.Phase == SteamPhase.Day) { bot.Act(game); game.Step(); }
        Assert.StartsWith("Tomorrow the king comes to town.", game.Tidings());
        Until(5, 7 * Hour);
        Assert.True(game.Wishes.Single(w => w.Def.Customer == "fair").Def.Wins);
        Assert.Contains("It had to wait, for nobody was there to turn it.", game.Tidings());
        Until(6, 6 * Hour + 1200);
        Assert.Equal(18, game.Wishes.Single(w => w.Def.Customer == "fair").Def.Extra);
        Until(6, 8 * Hour);
        Assert.Single(game.Wishes, w => w.Def.Customer == "fair"); // and not the one of that day as well
        Assert.Equal("", game.Tidings());
    }

    /// <summary>On the king's day the card says in time that the glass is too low for him, also to somebody who has opened the old engine's throttle on purpose; and whoever does not hear reads the true reason in the evening.</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public void TheGlassHasToBeFullForTheKing(bool hears)
    {
        var game = new SteamGame();
        var card = new AdviceBot(8); // whoever does not hear loses at 8 of 13 speeds from 4 to 16 s, whoever hears at none
        bool told = false;
        while (game.Day < 5 || game.Phase == SteamPhase.Day)
        {
            Assert.True(game.Day <= 5 && game.Phase != SteamPhase.Lost);
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), true);
            var advice = game.Phase == SteamPhase.Day ? game.Advise() : null;
            bool warns = advice?.How.StartsWith("The great order begins at 15:00", StringComparison.Ordinal) == true;
            told |= warns;
            if (advice?.Title != "Let the old engine rest" || hears && warns) card.Act(game);
            game.Step();
        }
        Assert.True(told);
        Assert.Equal(hears, game.Done);
        if (!hears) Assert.Contains(game.Page.Notes, n => n.Contains("the water ran short") && n.Contains("let the old engine rest until then"));
    }

    /// <summary>
    /// Two regulators that were lent to a low glass are off on the king's day. One press switches both on; and whoever leaves them off is still told in time to wake the old engine.
    /// </summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public void RegulatorsThatAreOffDoNotHideTheKing(bool switches)
    {
        var game = new SteamGame();
        var bot = new SteamBot(new("yard", ["weavers", "printers", "fair"], ["regulators", "boiler", "engine", "third_regulator"]));
        var card = new AdviceBot();
        int pressed = 0;
        bool lent = false, woken = false;
        while (game.Day < 5 || game.Phase == SteamPhase.Day)
        {
            Assert.True(game.Day <= 5 && game.Phase != SteamPhase.Lost);
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), true);
            if (!lent && game.Day == 5 && game.Clock.TimeOfDay > 14 * Hour)
            {
                var fires = game.Of("firebox").Select(f => f.Node).ToList();
                var held = game.Sim.Machines.All.Where(m => m.Control is { Enabled: true } c && fires.Contains(c.Node)).Select(m => m.Entity!).ToList();
                Assert.Equal(2, held.Count);
                foreach (var one in held) { game.Sim.Machines.Switch(one, false); one.Set("Lent", true); }
                lent = true;
            }
            var advice = game.Phase == SteamPhase.Day ? game.Advise() : null;
            if (advice?.Title.StartsWith("Switch the regulator", StringComparison.Ordinal) == true)
            {
                if (switches)
                {
                    Assert.Equal("Switch the regulators on", advice.Title);
                    Assert.True(advice.Do!().IsNone);
                    pressed++;
                }
            }
            else if (game.Day < 5) bot.Act(game);
            else card.Act(game);
            woken |= game.Day == 5 && game.Clock.TimeOfDay < 15 * Hour && card.Did.LastOrDefault() == "Wake the old engine";
            game.Step();
        }
        Assert.True(woken);
        Assert.Equal(switches ? 1 : 0, pressed);
        if (switches) Assert.True(game.Done, string.Join("; ", game.Page.Notes));
    }

    /// <summary>What somebody asks for is said on one card in few words, with both answers under it, and the answer holds. Whoever plays by the card alone is not answered for.</summary>
    [Theory]
    [InlineData("steam-yard", 5)] [InlineData("steam-mill", 6)]
    public void AnOfferCarriesItsAnswers(string level, int days)
    {
        var game = new SteamGame(level);
        var card = new AdviceBot();
        int said = 0;
        while (game.Day < days || game.Phase == SteamPhase.Day)
        {
            Assert.True(game.Day <= days && game.Phase != SteamPhase.Lost);
            if (game.Asked is { } wish && game.Advise() is var asks && asks.Title.StartsWith("Yes or no: ", StringComparison.Ordinal))
            {
                Assert.Null(asks.Do);
                Assert.Equal(["Yes", "No"], asks.Or!.Select(o => o.Label));
                Assert.True(asks.How.Length < 400, asks.How);
                Assert.Contains($"{wish.Def.From} to {wish.Def.To}", asks.How);
                bool yes = said++ % 3 != 1 || wish.Def.Wins;
                Assert.True(asks.Or![yes ? 0 : 1].Do().IsNone);
                Assert.Equal(yes ? RushState.Agreed : RushState.Refused, wish.State);
            }
            card.Act(game);
            game.Step();
        }
        Assert.True(said > 3);
    }

    /// <summary>A thing that was chosen in the shop waits as long as a promise is in danger.</summary>
    [Fact]
    public void APromiseInDangerComesBeforeWhatIsToBeBuilt()
    {
        var game = new SteamGame();
        var bot = new SteamBot(new("yard", ["weavers", "printers", "fair"], ["regulators", "boiler", "engine"]));
        bool told = false;
        while (game.Day < 4 || game.Phase == SteamPhase.Day)
        {
            Assert.True(game.Day <= 4);
            bot.Act(game);
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), wish.Def.Customer == "fair" || game.PeakWith(wish) <= game.Makes);
            game.Step();
            if (game.Day != 4 || game.Sim.Tick % 60 != 0 || game.WishOf(game.Customer("fair")) is not { State: RushState.On } || game.Customers.All(c => !c.Open || c.Share >= Customer.Enough)) continue;
            var card = game.Advise(game.Set("third_regulator"));
            Assert.DoesNotContain("build it", card.Title);
            told |= card.Title is "Fairground: your promise" or "Wake the old engine";
        }
        Assert.True(told);
    }

    /// <summary>Whoever reads every card for twelve seconds has a fire until the shaft turns, and is never told to shut the damper of one that is nearly out.</summary>
    [Theory]
    [InlineData("steam-yard", 4)] [InlineData("steam-yard", 12)] [InlineData("steam-mill", 4)] [InlineData("steam-mill", 12)]
    public void ASlowReaderDoesNotLoseTheFirstFire(string level, int seconds)
    {
        var game = new SteamGame(level);
        var card = new AdviceCard();
        string shown = "";
        long since = 0;
        while (game.Clock.Paused)
        {
            Assert.True(game.Sim.Tick < 60 * 120, "the shaft does not turn");
            var advice = card.Now(game);
            if (advice.Title != shown) (shown, since) = (advice.Title, game.Sim.Tick);
            Assert.NotEqual("The needle is high", advice.Title);
            Assert.True(game.CoalOn(game.Find("fire")!) > 0, $"the fire is out after {game.Sim.Tick / 60} seconds");
            if (advice is { Do: { } act, Buys: null } && game.Sim.Tick - since >= seconds * 60) { act(); card.Done(); shown = ""; }
            game.Step();
        }
    }

    /// <summary>Whoever does nothing once the works run, and takes on nobody: as long as the fire is out that is what the card says, whatever else could be had or goes wrong.</summary>
    [Theory]
    [InlineData("steam-yard")] [InlineData("steam-mill")]
    public void AFireThatIsOutComesBeforeEveryOffer(string level)
    {
        var game = new SteamGame(level);
        while (game.Clock.Paused) { if (game.Sim.Tick % 240 == 0 && game.Advise() is { Do: { } act }) act(); game.Step(); }
        int cold = 0;
        while (game.Phase == SteamPhase.Day && game.Clock.TimeOfDay < 10.5 * 3600)
        {
            if (game.Sim.Tick % 30 == 0 && game.CoalOn(game.Find("fire")!) == 0) { cold++; Assert.Equal("Coal on the fire", game.Advise().Title); }
            game.Step();
        }
        Assert.True(cold > 0);
        game.Stoke(game.Find("fire")!);
        Assert.NotEqual("Coal on the fire", game.Advise().Title);
    }

    /// <summary>A long card stands until it can have been read, and gives way at once to what cannot wait.</summary>
    [Fact]
    public void ACardStandsAsLongAsItTakesToReadIt()
    {
        var game = new SteamGame("steam-mill");
        var card = new AdviceCard();
        Advice? shown = null;
        long since = 0;
        int read = 0;
        while (game.Phase == SteamPhase.Day)
        {
            var now = card.Now(game);
            if (shown != null && now.Title != shown.Title)
            {
                bool done = shown.Holds?.Invoke() == false;
                if (!shown.Urgent && !now.Urgent && !done && shown.Where != now.Where && shown.How.Split(' ').Length >= 28)
                {
                    read++;
                    Assert.True(game.Sim.Tick - since >= AdviceCard.Reads * 60, $"\"{shown.Title}\" stood {(game.Sim.Tick - since) / 60.0:0.0} s, then came \"{now.Title}\"");
                }
            }
            if (now.Title != shown?.Title) since = game.Sim.Tick;
            shown = now;
            if (now is { Do: { } act, Buys: null } && game.Sim.Tick - since >= 10 * 60) { act(); card.Done(); shown = null; }
            game.Step();
        }
        Assert.True(read > 0);
    }

    /// <summary>The yard is won on the king's day, by both of his orders, and by nobody before; also by somebody slow, and by somebody who has said no to all the others.</summary>
    [Theory]
    [InlineData(4, true)] [InlineData(15, true)] [InlineData(4, false)]
    public void TheKingWinsTheYard(int every, bool others)
    {
        var game = new SteamGame();
        var hand = new AdviceBot(every);
        while (!(game.Day == 5 && game.Phase == SteamPhase.Night))
        {
            Assert.False(game.Done, $"won on day {game.Day}");
            if (game.Phase == SteamPhase.Night && game.Day == 4) Assert.Contains("Tomorrow the king comes to town", game.Tidings());
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), wish.Def.Wins || others && game.PeakWith(wish) <= game.Makes);
            hand.Act(game);
            game.Step();
        }
        Assert.True(game.Done, string.Join("; ", game.Page.Notes));
    }

    /// <summary>
    /// The works are kept by the card until the great order begins. From there on it wants a hand: whoever looks on loses it, and whoever does what the card says keeps both, also slowly.
    /// It was once won from there without a finger, for full boilers and heavy wheels carried two hours of it.
    /// </summary>
    [Theory]
    [InlineData("steam-yard", 4)] [InlineData("steam-yard", 12)] [InlineData("steam-mill", 4)] [InlineData("steam-mill", 12)]
    [InlineData("steam-yard", 4, true)] [InlineData("steam-yard", 12, true)]
    public void TheGreatOrderWantsAHand(string level, int every, bool runs = false)
    {
        var game = new SteamGame(level);
        var orders = game.Level.Rushes.Where(r => r.Wins).ToList();
        var hand = new AdviceBot(every);
        while (game.Day < orders[0].Day || game.Clock.TimeOfDay < orders.Min(r => r.BeginsAt) - 120)
        {
            Assert.True(game.Phase != SteamPhase.Lost && !game.Done);
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), true);
            // Whoever never lets the old engine rest has more engines, and less water.
            if (!runs || game.Phase != SteamPhase.Day || game.Advise().Title != "Let the old engine rest") hand.Act(game);
            game.Step();
        }
        using var file = new MemoryStream();
        game.Save(file);
        SteamGame Evening(int acts)
        {
            var works = new SteamGame(level);
            works.Load(new MemoryStream(file.ToArray()));
            var player = acts == 0 ? null : new AdviceBot(acts);
            string aim = "";
            while (works.Phase == SteamPhase.Day)
            {
                player?.Act(works);
                works.Step();
                if (works.Phase == SteamPhase.Day && works.OrderIsKept) aim = works.Aim();
            }
            Assert.Equal(works.Done ? "The great order is kept. The level is won!" : "", aim);
            return works;
        }
        var idle = Evening(0);
        Assert.False(idle.Done, string.Join("; ", idle.Page.Notes));
        Assert.Contains(" went short: ", idle.Tidings());
        if (runs) return; // the glass is half empty when the king comes: that may be too late for any hand
        foreach (int acts in new[] { 4, 15 }) Assert.True(Evening(acts) is { Done: true } won, $"every {acts} seconds");
    }

    /// <summary>A no to one half of the great order is a no to all of it, in the yard as in the mill, and the page names what was missing.</summary>
    [Fact]
    public void HalfAnOrderDoesNotWinTheYard()
    {
        var game = new SteamGame();
        var hand = new AdviceBot();
        while (!(game.Day == 5 && game.Phase == SteamPhase.Night))
        {
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), !(wish.Def.Wins && wish.Def.Customer == "fair"));
            hand.Act(game);
            game.Step();
        }
        Assert.False(game.Done);
        Assert.StartsWith("The king went short: the printing-house got ", game.Tidings());
        Assert.Contains("the fairground was told no. The king will ask once more, in 2 days.", game.Tidings());
        Assert.Contains("The engines could do more, but two fires boil too little for them.", game.Question());
    }

    /// <summary>Whoever cuts off the one they have promised is told so at once, and the page does not blame the works.</summary>
    [Fact]
    public void APromiseToSomebodyWhoIsCutOff()
    {
        var game = new SteamGame();
        var bot = new SteamBot(new("yard", ["weavers", "printers", "fair"], ["regulators", "boiler", "engine"]));
        bool told = false;
        while (game.Day < 4 || game.Clock.TimeOfDay < 16 * Hour + 1860)
        {
            bot.Act(game);
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), true);
            if (game.Day == 4 && game.Clock.TimeOfDay > 14 * Hour + 1860)
            {
                if (!game.Customer("fair").CutOff) game.CutOff(game.Customer("fair"), true);
                told |= game.Advise().Title == "Fairground: cut off, and promised";
            }
            game.Step();
        }
        Assert.True(told);
        string note = Assert.Single(game.Page.Notes, n => n.Contains("Fairground: you had promised"));
        Assert.Contains("you had cut them off. So they pay the usual price", note);
        Assert.DoesNotContain("want 0.0 crowns", note);
        Assert.Contains(game.Page.Notes, n => n.Contains("Cut off: Fairground"));
    }

    /// <summary>If a dry bearing braked the shaft while a promise ran, the page blames the bearing and not the engines.</summary>
    [Fact]
    public void ABrokenPromiseBlamesTheDryBearing()
    {
        var game = new SteamGame();
        var bot = new SteamBot(new("yard", ["weavers", "printers", "fair"], ["regulators", "boiler", "engine"]));
        while (game.Day < 4 || game.Clock.TimeOfDay < 16 * Hour + 1860)
        {
            bool rushes = game.Day == 4 && game.Clock.TimeOfDay > 14 * Hour;
            if (!rushes) bot.Act(game); // or somebody would go and oil it
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), true);
            if (rushes)
            {
                // Ada is down at the bearing all the time: the fires are kept up without them, so that nothing else is short.
                foreach (var fire in game.Of("firebox"))
                {
                    fire.Node!.Opening = game.Pressure < 385 ? 1000 : 100;
                    if (game.CoalOn(fire.Entity!) < 2) game.Sim.Machines.Put(fire.Entity!, game.World.EntityDefs["coal"], 1);
                }
                foreach (var engine in game.Of(SteamDefs.SmallEngine).Concat(game.Of(SteamDefs.NewEngine)))
                    game.Sim.Machines.Faults.Set(engine.Entity!, SteamGame.Bearing, 850);
            }
            game.Step();
        }
        Assert.Contains(game.Page.Notes, n => n.Contains("Fairground: you had promised") && n.Contains("a dry bearing braked the shaft down to"));
    }

    [Fact]
    public void ARushAFaultAndWhatWasLearntAreInTheSave()
    {
        var (game, bot) = Asked();
        game.Answer(game.Customer("joinery"), true);
        To(game, bot, 15 * Hour + 600);
        Assert.Equal(RushState.On, game.WishOf(game.Customer("joinery"))!.State);
        using var file = new MemoryStream();
        game.Save(file);
        file.Position = 0;
        var other = new SteamGame();
        other.Load(file);
        Assert.Equal(game.Wishes.Select(w => (w.Def, w.State)), other.Wishes.Select(w => (w.Def, w.State)));
        Assert.Equal(game.Page.Notes, other.Page.Notes);
        Assert.Equal(game.Cured(SteamGame.Joint), other.Cured(SteamGame.Joint));
        for (int i = 0; i < 60 * 60; i++) { game.Step(); other.Step(); }
        Assert.Equal(game.Purse.Cents, other.Purse.Cents);
        Assert.Equal(game.Page.Notes, other.Page.Notes);
        Assert.Equal(game.Page.Notes.Count, game.Page.Notes.Distinct().Count());
    }

    /// <summary>A save from the day when the largest wish was a smaller one: what an outlet can take at most stands in it, and must not hold anybody short.</summary>
    [Fact]
    public void AnOutletTakesAllThatIsWantedAlsoInAnOldSave()
    {
        var game = new SteamGame();
        var bot = new SteamBot(SteamBot.Thrifty with { Buys = [], Signs = [] });
        while (game.Customers[0].Served < 60) { bot.Act(game); game.Step(); }
        foreach (var c in game.Customers) game.Sim.Machines.Of(game.Find(c.Name)!)!.Node!.Throttle = 9;
        using var file = new MemoryStream();
        game.Save(file);
        file.Position = 0;
        var other = new SteamGame();
        other.Load(file);
        for (int i = 0; i < 60 * 10; i++) other.Step();
        Assert.InRange(other.Customers[0].Share, 990, 1000);
    }

    /// <summary>The new engine of the yard has moved on the plan. Whoever has it at the old place keeps it there: the card goes on by the old drawing, and nobody is sold a second one.</summary>
    [Fact]
    public void AnEngineAtItsOldPlaceIsFinishedThere()
    {
        var game = new SteamGame();
        var plan = game.Level.Sets.First(s => s.Name == "engine");
        var was = plan.Was![0];
        var bot = new AdviceBot(4);
        while (game.Day < 5 && !(game.IsUnlocked(SteamDefs.NewEngine) && game.Purse.Free >= game.Things[SteamDefs.NewEngine].Cost)) { bot.Act(game); game.Step(); }
        Assert.Empty(game.Of(SteamDefs.NewEngine));
        Assert.Equal(plan.Pieces[0].At, game.Set("engine").Pieces[0].At);

        Assert.True(game.Sim.Building.Build(new BuildOrder(game.ItemsOf(was[0]))).Ok);
        Assert.Equal(was[0].At, game.Set("engine").Pieces[0].At);
        for (int i = 0; i < 60 * 60 * 5 && !(game.IsBuilt(game.Set("engine")) && game.Of(SteamDefs.NewEngine).First().Node is { TotalCycles: > 0 }); i++) { bot.Act(game); game.Step(); }
        Assert.True(game.IsBuilt(game.Set("engine")));
        Assert.True(game.Of(SteamDefs.NewEngine).Single().Node!.TotalCycles > 0);
        Assert.DoesNotContain(game.Shop, s => s.Name == "engine");

        // Taken down, only the engine itself is missing: its pipe and its shaft still lie there.
        Assert.True(game.Sim.Building.TakeDown([game.Sim.Building.ThingOf(game.Of(SteamDefs.NewEngine).Single().Entity!)!]).Ok);
        game.Step();
        Assert.Equal(game.Things[SteamDefs.NewEngine].Cost, game.CostOf(game.Set("engine")));
    }

    /// <summary>Its pipe has moved since, and the engine has not: whoever has the old pipe is sold no second one, and whoever has only the engine gets the new pipe.</summary>
    [Fact]
    public void AnEngineWithItsOldPipeIsWholeAndOneWithoutGetsTheNewOne()
    {
        var game = new SteamGame();
        var plan = game.Level.Sets.First(s => s.Name == "engine");
        var was = plan.Was![1];
        var bot = new AdviceBot(4);
        while (!game.IsUnlocked(SteamDefs.NewEngine)) { bot.Act(game); game.Step(); }
        game.Purse.Cents = 20_000;
        Assert.True(game.Place(game.Set("engine")).IsNone);
        Assert.Equal(plan.Pieces[1].At, game.NextOf(game.Set("engine"))!.At);

        foreach (var piece in was.Skip(1)) Assert.True(game.Sim.Building.Build(new BuildOrder(game.ItemsOf(piece))).Ok);
        game.Step();
        Assert.True(game.IsBuilt(game.Set("engine")));
        Assert.Equal(was[1].At, game.Set("engine").Pieces[1].At);
        for (int i = 0; i < 60 * 60; i++) { bot.Act(game); game.Step(); }
        Assert.True(game.Of(SteamDefs.NewEngine).Single().Node!.TotalCycles > 0);
    }

    /// <summary>Whoever was cut off and has been promised something is let on again before the hour begins, also by somebody who looks at the card only every twelve seconds.</summary>
    [Fact]
    public void WhoeverHasAPromiseIsLetOnBeforeItBegins()
    {
        var game = new SteamGame();
        var bot = new AdviceBot(12);
        var begun = new HashSet<Wish>();
        while (game.Day < 3)
        {
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), true);
            bot.Act(game);
            game.Step();
            foreach (var on in game.Wishes.Where(w => w.State == RushState.On && begun.Add(w)))
                Assert.False(game.Customer(on.Def.Customer).CutOff, $"{on.Def.Customer} on day {game.Day} at {game.Clock.TimeText}");
        }
        Assert.True(begun.Count >= 4);
    }

    /// <summary>The storm's card names the boiler that would be enough, and goes on naming it while somebody reads: until half an hour before, when it would not get warm in time.</summary>
    [Fact]
    public void TheMachineThatWouldBeEnoughIsNamedUntilItIsTooLate()
    {
        var game = new SteamGame();
        var bot = new AdviceBot(8);
        while (!(game.Day == 3 && game.Asked is { Def: { Customer: "joinery" } }))
        {
            Assert.True(game.Day < 4);
            if (game.Asked is { } wish) game.Answer(game.Customer(wish.Def.Customer), true);
            if (game.Day == 2 && game.IsOpen(game.Set("engine")) && !game.IsBuilt(game.Set("engine")))
            {
                game.Purse.Cents = 10_000; // with the old one alone also two boilers would not be enough
                game.Place(game.Set("engine"));
            }
            if (game.Advise().Buys?.Name.StartsWith("boiler", StringComparison.Ordinal) != true) bot.Act(game);
            game.Step();
        }
        var storm = game.Asked!;
        game.Purse.Cents = 10_000;
        Assert.True(game.Clock.TimeOfDay < storm.Def.BeginsAt - 3600);
        Assert.Contains("Until 16:15 you have promised the printing-house more too.", game.SumOf(storm));
        while (game.Clock.TimeOfDay < storm.Def.BeginsAt - 1800)
        {
            Assert.Contains(" would be enough.", game.SumOf(storm));
            game.Step();
        }
        Assert.DoesNotContain(" would be enough.", game.SumOf(storm));
    }

    /// <summary>An engine that lacks only its pipe and its shaft is finished with an empty purse, and one that does not stand yet is not begun with one.</summary>
    [Fact]
    public void WhatIsBegunIsFinishedOnCredit()
    {
        var game = new SteamGame();
        var bot = new AdviceBot(4);
        var set = game.Set("engine");
        while (!game.IsOpen(set))
        {
            Assert.True(game.Day < 5);
            bot.Act(game);
            game.Step();
        }
        Assert.False(game.IsBegun(set));
        int first = game.CostOf(set.Pieces[0]), rest = game.CostOf(set) - first;
        Assert.True(rest > 0);
        game.Purse.Cents = 100 * (first - 1);
        Assert.False(game.CanPay(set, set.Pieces[0])); // no machine is begun on credit
        Assert.False(game.Place(set).IsNone);
        game.Purse.Cents = 100 * first;
        Assert.True(game.Place(set).IsNone);
        Assert.True(game.IsBegun(set));
        Assert.Equal(0, game.Purse.Cents);

        game.Purse.Cents = -game.Purse.Limit / 2; // too deep in debt already
        Assert.False(game.OnCredit(set));
        Assert.False(game.Place(set).IsNone);
        game.Purse.Cents = 0;
        Assert.True(game.OnCredit(set));
        var other = game.Shop.First(s => s != set && !game.IsBegun(s) && game.CostOf(s) > 0);
        Assert.False(game.CanPay(other, other.Pieces[0])); // nor anything else, while this one is
        while (!game.IsBuilt(set)) Assert.True(game.Place(set).IsNone);
        Assert.Equal(-100 * rest, game.Purse.Cents);
        Assert.False(game.OnCredit(set));
    }

    /// <summary>On the first morning the clock stands until the shaft turns. Whoever waits and looks around is told the same thing all the time: open the valve.</summary>
    [Theory]
    [InlineData("steam-yard")] [InlineData("steam-mill")]
    public void WhoeverTakesTheirTimeOnTheFirstMorningIsToldOfTheValve(string level)
    {
        var game = new SteamGame(level);
        while (game.Pressure < 130)
        {
            if (game.Advise() is { Do: { } act }) act();
            for (int i = 0; i < 60; i++) game.Step();
        }
        game.SetOpening(game.Find("main")!, 0);
        for (int s = 0; s < 120; s++)
        {
            Assert.Equal("Open the main valve", game.Advise().Title);
            for (int i = 0; i < 60; i++) game.Step();
            if (game.Pressure < 125) break; // the fire has burnt down in the meantime
        }
    }

    /// <summary>What a day brings is said in its first hour, and all of it: then the morning is there to get ready, or to say no.</summary>
    [Fact]
    public void WhatADayBringsIsSaidInTheMorning()
    {
        var game = new SteamGame();
        var bot = new SteamBot(SteamBot.Thrifty);
        while (game.Day < 3) { bot.Act(game); game.Step(); }
        while (game.Clock.TimeOfDay < 7 * Hour) game.Step();
        var asked = game.Wishes.Where(w => w.State == RushState.Asked).ToList();
        Assert.True(asked.Count >= 2, $"{asked.Count} wishes at seven");
        Assert.All(asked, w => Assert.True(w.Def.BeginsAt >= 9 * Hour));
        // An answer is one customer's, and the others wait for theirs.
        var first = game.Customer(asked[0].Def.Customer);
        Assert.True(game.Answer(first, true).IsNone);
        Assert.Equal(asked.Count - 1, game.Wishes.Count(w => w.State == RushState.Asked));
        using var file = new MemoryStream();
        game.Save(file);
        file.Position = 0;
        var other = new SteamGame();
        other.Load(file);
        Assert.Equal(game.Wishes.Select(w => (w.Def, w.State)), other.Wishes.Select(w => (w.Def, w.State)));
        // Whoever never answers has said no.
        while (game.Clock.TimeOfDay < 9 * Hour + 1800) game.Step();
        Assert.Equal(RushState.On, game.WishOf(first)!.State);
        Assert.DoesNotContain(game.Wishes, w => w.State == RushState.Asked && w.Def.BeginsAt < game.Clock.TimeOfDay);
    }

    /// <summary>An engine without steam and shaft, or a fire without a boiler, is no help: nobody is signed for its sake, and in the evening it is said what is missing.</summary>
    [Fact]
    public void WhatIsHalfBuiltDoesNotCount()
    {
        var game = new SteamGame();
        var bot = new SteamBot(SteamBot.Thrifty with { Buys = [], Signs = ["weavers", "printers"] });
        while (game.Purse.Free < 85 || !game.IsOpen(game.Set("engine")) || !game.IsOpen(game.Set("boiler"))) { bot.Act(game); game.Step(); }
        int before = game.Makes;
        Assert.True(game.Place(game.Set("engine")).IsNone);
        Assert.True(game.IsBegun(game.Set("engine")));
        for (int i = 0; i < 60 * 20; i++) game.Step();
        Assert.Equal(before, game.Makes);
        Assert.StartsWith("New engine: not finished.", game.Question());
        while (!game.IsBuilt(game.Set("engine"))) { game.Place(game.Set("engine")); for (int i = 0; i < 60; i++) game.Step(); }
        for (int i = 0; i < 60 * 40; i++) { bot.Act(game); game.Step(); }
        Assert.True(game.Makes > before);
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

    /// <summary>A regulator looks at the needle and not at the glass. The card takes the damper from it while the boiler fills up, and gives it back.</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ADamperOnItsRegulatorIsTakenFromItWhileTheBoilerFillsUp(bool openedByHand)
    {
        var game = Busy();
        var (pump, fire) = (game.Find("pump")!, game.Find("fire")!);
        Machine? Holder(Entity e) => game.HolderOf(game.Sim.Machines.Of(e)!);
        if (Holder(pump) is { } feeds) game.Sim.Machines.Switch(feeds.Entity!, false);
        var regulator = Holder(fire)!.Entity!;
        for (int i = 0; game.WaterLevel >= 100 || game.OpeningAsked(fire) <= 100; i++) { Assert.True(i < 60 * 600); game.SetOpening(pump, 0); game.Step(); }
        var card = game.Advise();
        Assert.Equal("The boiler runs dry!", card.Title);
        Assert.Contains("regulator is switched off", card.How);
        Assert.True(card.Do!().IsNone);
        for (int i = 0; i < 60; i++) game.Step();
        Assert.Null(Holder(fire));
        Assert.Equal((1000, 100), (game.OpeningAsked(pump), game.OpeningAsked(fire)));
        for (int i = 0; game.Advise() is var now && now.Title != "Switch the regulator on"; i++)
        {
            Assert.True(i < 60 * 600, $"{game.WaterLevel}, {now.Title}");
            if (openedByHand && game.WaterLevel >= 300) game.SetOpening(fire, 1000); // that must not hide the regulator for good
            // By hand only on a needle that cannot drive the pump.
            if (game.Pressure >= 100) Assert.NotEqual("Open the damper", now.Title);
            game.Step();
        }
        Assert.True(game.WaterLevel >= 400);
        Assert.True(game.Advise().Do!().IsNone);
        for (int i = 0; i < 60; i++) game.Step();
        Assert.Equal(regulator, Holder(fire)?.Entity);
        // One that the player has switched off is their own affair.
        game.Sim.Machines.Switch(regulator, false);
        game.SetOpening(fire, 500);
        for (int i = 0; i < 60; i++) { game.Step(); Assert.NotEqual("Switch the regulator on", game.Advise().Title); }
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
        while (!game.Praised)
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
