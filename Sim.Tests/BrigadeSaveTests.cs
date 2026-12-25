using Brigade;
using Sim;

namespace Sim.Tests;

/// <summary>Saves of "Hold the Stairs": going on from one is the same as never having stopped, and a bad one changes nothing.</summary>
public class BrigadeSaveTests
{
    private static byte[] Saved(BrigadeGame game)
    {
        using var stream = new MemoryStream();
        game.Save(stream);
        return stream.ToArray();
    }

    /// <summary>
    /// The bot is not in the save, so its orders are written down while it plays, and given again to the loaded game: here
    /// it is enough to go on without any, for as long as the tasks that are under way take.
    /// </summary>
    [Fact]
    public void GoingOnFromASaveIsTheSameAsNotStopping()
    {
        var game = new BrigadeGame(new BrigadeOptions { Call = "easy", Seed = 5 });
        var bot = new BrigadeBot(BotStyle.Careful);
        int over = 0;
        for (int moment = 0; moment < 14; moment++)
        {
            for (int i = 0; i < 60 * 9 + moment * 7 && !game.Over; i++)
            {
                bot.Act(game);
                game.Step();
            }
            var save = Saved(game);
            var loaded = BrigadeGame.Open(new MemoryStream(save));
            Assert.Equal(save, Saved(loaded));
            Assert.Equal(game.Seconds, loaded.Seconds);
            // Both go on, the first from where it is and the other from the save.
            var twin = BrigadeGame.Open(new MemoryStream(save));
            for (int i = 0; i < 240; i++)
            {
                game.Step();
                loaded.Step();
            }
            for (int i = 0; i < 120; i++) twin.Step();
            twin.Load(new MemoryStream(Saved(twin)));
            for (int i = 0; i < 120; i++) twin.Step();
            var expected = Saved(game);
            Assert.True(expected.AsSpan().SequenceEqual(Saved(loaded)), $"moment {moment} at {game.Seconds:0.0} s went on differently after a load");
            Assert.True(expected.AsSpan().SequenceEqual(Saved(twin)), $"moment {moment} at {game.Seconds:0.0} s went on differently after two loads");
            if (game.Over && ++over > 1) break;
        }
    }

    /// <summary>
    /// From the first moment on, whatever the four are at: orders given at random, sensible or not, a bot in between, and saves
    /// at any time. The household is made anew on loading, so this also finds nights on which somebody would be missing.
    /// </summary>
    [Theory]
    [InlineData("easy", 11)]
    [InlineData("middle", 12)]
    [InlineData("middle", 13)]
    [InlineData("hard", 14)]
    public void AnyMomentOfARandomGameCanBeSaved(string call, int seed)
    {
        var dice = new Random(seed);
        var game = new BrigadeGame(new BrigadeOptions { Call = call, Seed = (ulong)seed });
        var bot = new BrigadeBot(BotStyle.All[1 + dice.Next(BotStyle.All.Count - 1)]);
        for (int moment = 0; moment < 24 && !game.Over; moment++)
        {
            var save = Saved(game);
            var loaded = BrigadeGame.Open(new MemoryStream(save));
            Assert.True(save.AsSpan().SequenceEqual(Saved(loaded)), $"{call} {seed}: the save at {game.Seconds:0.0} s is another after loading");
            int ticks = moment < 4 ? 1 + dice.Next(20) : 60 + dice.Next(500);
            bool played = moment % 3 == 2;
            for (int i = 0; i < ticks; i++)
            {
                if (!played && i % 40 == 0)
                {
                    int what = dice.Next(), whom = dice.Next(4);
                    Anything(game, whom, new Random(what));
                    Anything(loaded, whom, new Random(what));
                }
                game.Step();
                loaded.Step();
            }
            Assert.True(Saved(game).AsSpan().SequenceEqual(Saved(loaded)), $"{call} {seed}: went on differently after the save of moment {moment}, now {game.Seconds:0.0} s");
            if (played) for (int i = 0; i < 600; i++) { bot.Act(game); game.Step(); }
        }
        Assert.True(game.Seconds > 30, $"over after {game.Seconds:0} s");
    }

    private static void Anything(BrigadeGame game, int whom, Random dice)
    {
        var p = game.People[whom];
        var things = game.World.Entities.All.Where(e => game.IsDoor(e) || game.IsWindow(e)).ToList();
        var rooms = game.World.Zones.All.Where(z => z.HasTag("room")).ToList();
        var thing = things[dice.Next(things.Count)];
        var room = rooms[dice.Next(rooms.Count)];
        var other = game.People[dice.Next(game.People.Count)];
        switch (dice.Next(16))
        {
            case 0: game.Open(p, thing); break;
            case 1: game.Shut(p, thing); break;
            case 2: game.Force(p, thing); break;
            case 3: game.FeelDoor(p, thing); break;
            case 4 or 5: game.Search(p, room); break;
            case 6 or 7: game.Take(p, other); break;
            case 8: game.TakeNozzle(p); break;
            case 9: game.HelpWithHose(p); break;
            case 10: game.Connect(p); break;
            case 11: game.OpenHatch(p); break;
            case 12: game.Spray(room.Bounds.Min); break;
            case 13: game.Go(p, room.Bounds.Min); break;
            case 14: if (game.Holder == p) game.DropNozzle(); else game.LetGo(p); break;
            default: game.GoOut(p); break;
        }
    }

    /// <summary>The first second of many nights, before anybody has been told anything: that is where the first quick save failed.</summary>
    [Fact]
    public void TheVeryFirstMomentOfManyNightsCanBeSaved()
    {
        for (ulong seed = 1; seed <= 24; seed++)
        {
            var game = new BrigadeGame(new BrigadeOptions { Call = seed % 3 == 0 ? "hard" : seed % 3 == 1 ? "middle" : "easy", Seed = seed });
            var save = Saved(game);
            Assert.True(save.AsSpan().SequenceEqual(Saved(BrigadeGame.Open(new MemoryStream(save)))), $"night {seed}");
        }
    }

    [Fact]
    public void ADamagedSaveIsRefusedAndChangesNothing()
    {
        var game = new BrigadeGame(new BrigadeOptions { Call = "easy", Seed = 5 });
        var bot = new BrigadeBot(BotStyle.Rush);
        for (int i = 0; i < 60 * 20; i++)
        {
            bot.Act(game);
            game.Step();
        }
        var good = Saved(game);
        for (int i = 0; i < 120; i++) game.Step();
        var before = Saved(game);
        int refused = 0;
        var where = Enumerable.Range(0, 60).Select(i => (int)((long)good.Length * i / 60)).Concat(Enumerable.Range(1, 60).Select(i => good.Length - i * 11));
        foreach (int at in where)
        {
            var bad = (byte[])good.Clone();
            for (int i = at; i < Math.Min(bad.Length, at + 5); i++) bad[i] ^= 0xA5;
            try
            {
                game.Load(new MemoryStream(bad));
                game.Load(new MemoryStream(before)); // a harmless spot: it could still be read
            }
            catch (Exception e) when (e is IOException or InvalidDataException) { refused++; }
            Assert.True(before.AsSpan().SequenceEqual(Saved(game)), $"a save damaged at {at} changed the game");
        }
        Assert.True(refused > 60, $"only {refused} of 120 were refused");

        // (The last bytes are only the check sum and the closing of the packed file: without them nothing of the game is missing.)
        foreach (int length in new[] { 0, 3, 11, good.Length / 3, good.Length - 40 })
            Assert.True(Record.Exception(() => game.Load(new MemoryStream(good, 0, length))) != null, $"a save cut off after {length} of {good.Length} bytes was taken");
        Assert.True(before.AsSpan().SequenceEqual(Saved(game)));
    }

    [Fact]
    public void ASaveOfAnotherNightIsNotTakenForThisOne()
    {
        var one = new BrigadeGame(new BrigadeOptions { Call = "easy", Seed = 1, Fire = false });
        var other = new BrigadeGame(new BrigadeOptions { Call = "easy", Seed = 2, Fire = false });
        var before = Saved(one);
        Assert.Throws<InvalidDataException>(() => one.Load(new MemoryStream(Saved(other))));
        Assert.Equal(before, Saved(one));
        Assert.Equal(2ul, BrigadeGame.Open(new MemoryStream(Saved(other))).Options.Seed);
    }
}
