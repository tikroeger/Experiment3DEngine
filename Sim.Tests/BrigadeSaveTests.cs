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

        foreach (int length in new[] { 0, 3, 11, good.Length / 3, good.Length - 1 })
            Assert.ThrowsAny<Exception>(() => game.Load(new MemoryStream(good, 0, length)));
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
