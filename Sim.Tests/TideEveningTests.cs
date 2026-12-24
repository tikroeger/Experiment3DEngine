using System.IO.Compression;
using Tide;

namespace Sim.Tests;

/// <summary>Whole evenings, played by bots: won, lost, fled from, and saved in the middle.</summary>
public class TideEveningTests
{
    private static TideResult Play(BotStyle style, ulong seed)
    {
        var game = new TideGame(new TideOptions { Seed = seed });
        var bot = new TideBot(style);
        for (int i = 0; i < 60 * 1500 && !game.Over; i++)
        {
            bot.Act(game);
            game.Step();
        }
        return game.Result ?? throw new Xunit.Sdk.XunitException($"{style} with seed {seed} never came to an end");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void A_careful_party_turns_the_tide(ulong seed)
    {
        var result = Play(BotStyle.Careful, seed);
        Assert.True(result.Turned, result.ToString());
        Assert.Equal(0, result.WrongNames);
        Assert.True(result.Clues >= 5);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_careless_party_is_lost(ulong seed)
    {
        var result = Play(BotStyle.Hasty, seed);
        Assert.False(result.Won, result.ToString());
        Assert.Equal(0, result.Score);
    }

    [Fact]
    public void Whoever_only_wants_away_gets_away_with_half_a_victory()
    {
        var result = Play(BotStyle.Fleer, 1);
        Assert.True(result.Won && !result.Turned, result.ToString());
        Assert.NotEmpty(result.Alive);
        Assert.True(result.Score < Play(BotStyle.Careful, 1).Score / 2);
    }

    private static byte[] Save(TideGame game)
    {
        using var stream = new MemoryStream();
        game.Save(stream);
        return stream.ToArray();
    }

    [Theory]
    [InlineData(BotStyle.Careful, 4)]
    [InlineData(BotStyle.Hasty, 5)]
    [InlineData(BotStyle.Guesser, 6)]
    [InlineData(BotStyle.Fleer, 7)]
    public void A_save_at_any_moment_goes_on_byte_for_byte(BotStyle style, ulong seed)
    {
        var game = new TideGame(new TideOptions { Seed = seed });
        var bot = new TideBot(style);
        var other = new TideGame(new TideOptions { Seed = 99 }); // one that was in the middle of something else
        for (int i = 0; i < 400; i++) other.Step();
        int every = 60 * 41 + 7, compared = 0;
        for (int i = 1; i < 60 * 420 && !game.Over; i++)
        {
            bot.Act(game);
            game.Step();
            if (i % every != 0) continue;
            byte[] save = Save(game);
            other.Load(new MemoryStream(save));
            Assert.Equal(save, Save(other));
            Assert.Equal(game.Puzzle.Answer, other.Puzzle.Answer);
            var copy = bot.Copy();
            for (int k = 0; k < 500 && !game.Over; k++, i++)
            {
                bot.Act(game);
                game.Step();
                copy.Act(other);
                other.Step();
            }
            Assert.True(Save(game).AsSpan().SequenceEqual(Save(other)), $"{style}, seed {seed}: parted after a save at {game.Seconds:0} s");
            compared++;
        }
        Assert.True(compared >= 3);
    }

    [Fact]
    public void A_damaged_save_is_refused_and_the_game_goes_on_as_it_was()
    {
        var game = new TideGame(new TideOptions { Seed = 5 });
        var bot = new TideBot(BotStyle.Guesser);
        for (int i = 0; i < 60 * 150; i++)
        {
            bot.Act(game);
            game.Step();
        }
        byte[] good = Save(game), raw = Unpacked(good);
        var random = new Random(1);
        int refused = 0;
        for (int i = 0; i < 150; i++)
        {
            // Cut short, or a byte changed in the packed file or in what is in it, mostly towards the end: that is where the game's own things are.
            byte[] bad = (byte[])(i % 3 == 1 ? good : raw).Clone();
            if (i % 3 == 0) bad = bad[..random.Next(bad.Length)];
            else bad[i % 3 == 1 ? random.Next(bad.Length) : bad.Length - 1 - random.Next(Math.Min(bad.Length, 40000))] ^= (byte)(1 + random.Next(255));
            try { game.Load(new MemoryStream(i % 3 == 1 ? bad : Packed(bad))); }
            catch (Exception e) when (e is IOException or InvalidDataException)
            {
                refused++;
                Assert.Equal(good, Save(game));
                continue;
            }
            // A byte that does no harm, or one that means something else: then it is another game, and it runs.
            game.Step();
            game.Load(new MemoryStream(good));
        }
        Assert.True(refused > 80, $"only {refused} of 150 were refused");
        Assert.Equal(good, Save(game));
        game.Step();
    }

    private static byte[] Unpacked(byte[] save)
    {
        using var raw = new MemoryStream();
        using (var gz = new GZipStream(new MemoryStream(save), CompressionMode.Decompress)) gz.CopyTo(raw);
        return raw.ToArray();
    }

    private static byte[] Packed(byte[] raw)
    {
        using var packed = new MemoryStream();
        using (var gz = new GZipStream(packed, CompressionLevel.Fastest, leaveOpen: true)) gz.Write(raw);
        return packed.ToArray();
    }

    [Fact]
    public void The_block_of_the_evening_is_checked_value_by_value()
    {
        var game = new TideGame(new TideOptions { Seed = 5 });
        for (int i = 0; i < 500; i++) game.Step();
        byte[] before = Save(game), good = Unpacked(before);
        // The block begins with how long the tide has run.
        var ticks = BitConverter.GetBytes(game.Sim.Time / 6 * 6);
        int at = -1;
        for (int i = 0; i < good.Length - 40 && at < 0; i++)
            if (good.AsSpan(i, 8).SequenceEqual(ticks) && BitConverter.ToInt32(good, i + 8) == (int)Math.Round(game.SeaLevel * TideGame.Metre)) at = i;
        Assert.True(at > 0, "The block was not found");
        foreach (var (offset, value) in new[] { (0, long.MinValue), (8, int.MinValue), (12, -1L), (28, -5L), (32, 77L) })
        {
            byte[] bad = (byte[])good.Clone();
            if (offset == 0) BitConverter.GetBytes(value).CopyTo(bad, at);
            else if (offset == 32) bad[at + offset] = (byte)value;
            else BitConverter.GetBytes((int)value).CopyTo(bad, at + offset);
            Assert.Throws<InvalidDataException>(() => game.Load(new MemoryStream(Packed(bad))));
            Assert.Equal(before, Save(game));
        }
    }
}
