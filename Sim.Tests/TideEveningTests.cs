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

    /// <summary>The copied bot remembers things of the first game; it has to know them again in the other. In this evening that decided what it did.</summary>
    [Fact]
    public void A_copied_bot_decides_in_the_loaded_game_as_the_first_does_in_its_own()
    {
        var game = new TideGame(new TideOptions { Seed = 15 });
        var other = new TideGame(new TideOptions { Seed = 99 });
        var bot = new TideBot(BotStyle.Careful);
        for (int i = 1; i < 60 * 420 && !game.Over; i++)
        {
            bot.Act(game);
            game.Step();
            if (i % 967 != 0) continue;
            double at = game.Seconds;
            other.Load(new MemoryStream(Save(game)));
            var copy = bot.Copy();
            for (int k = 0; k < 900 && !game.Over; k++, i++)
            {
                bot.Act(game);
                game.Step();
                copy.Act(other);
                other.Step();
            }
            Assert.True(Save(game).AsSpan().SequenceEqual(Save(other)), $"parted after a save at {at:0} s");
        }
    }

    /// <summary>
    /// Whenever two of them are about the same stuck door, turns begin. The orders are partly from before the save and partly
    /// from after it; the copy must still see that they are the same, and leave the door to the same one as the first bot does.
    /// </summary>
    [Fact]
    public void A_copied_bot_knows_that_two_are_about_the_same()
    {
        var game = new TideGame(new TideOptions { Seed = 7, Drowned = false });
        for (int i = 0; i < 3; i++) game.Sim.Teleport(game.Party[i].Agent, new Int3(19 + i, 4, 14));
        foreach (string room in new[] { "library", "kitchen", "chapel", "garden", "cellar", "nursery", "studio", "study", "lamp" }) game.Find(room + "_door").Set(TideKeys.Jammed, true);
        for (int i = 0; i < 60; i++) game.Step();
        var other = new TideGame(new TideOptions { Seed = 99, Drowned = false });
        var (bot, copy) = (new TideBot(BotStyle.Guesser), new TideBot(BotStyle.Guesser));
        int met = 0;
        for (int i = 0; i < 60 * 120; i++)
        {
            if (i % 60 == 0)
            {
                Assert.True(i == 0 || Save(game).AsSpan().SequenceEqual(Save(other)), $"parted at {game.Seconds:0} s: {Doing(bot)} and {Doing(copy)}");
                if (i % 300 == 0)
                {
                    other.Load(new MemoryStream(Save(game)));
                    copy = bot.Copy();
                }
            }
            if (game.Sim.Mode == TimeMode.RealTime && SameJob())
            {
                met++;
                foreach (var g in new[] { game, other })
                {
                    foreach (var who in g.Party) g.Sim.Stop(who.Agent);
                    g.Sim.EnterTurnMode();
                }
            }
            bot.Act(game);
            game.Step();
            copy.Act(other);
            other.Step();
        }
        Assert.True(met > 0, "no two were ever about the same");

        bool SameJob() => game.Party.Select(bot.Doing).Where(d => d != "").GroupBy(d => d).Any(d => d.Count() > 1);
        string Doing(TideBot b) => string.Join(", ", game.Party.Select(b.Doing));
    }

    /// <summary>
    /// Somebody who clicks about without a plan. What it does hangs on the evening's seed and the tick alone, so two games
    /// that are the same get the same orders, and nothing has to be remembered across a save.
    /// </summary>
    private static void Fumble(TideGame game, int seed)
    {
        if (game.Sim.Tick % 20 != 0) return;
        var random = new Random(seed * 7919 ^ (int)game.Sim.Tick);
        bool turns = game.Sim.Mode == TimeMode.TurnBased;
        foreach (var who in game.Able.ToArray())
        {
            if (turns && game.Sim.ActiveAgent != who.Agent || who.Agent.Moving || who.Agent.InteractTarget != null || who.Agent.Job != null || random.Next(3) == 0) continue;
            int what = random.Next(10);
            if (what < 5)
            {
                var things = game.World.Entities.All.Where(e => e.Placement is EntityPlacement.Cells or EntityPlacement.Face && Math.Abs(e.Cell.Y - who.Agent.Cell.Y) < 4).ToList();
                var can = things.Count == 0 ? [] : game.ActionsFor(who, things[random.Next(things.Count)]).Where(a => a.Possible).ToList();
                if (can.Count > 0 && game.Order(who, can[random.Next(can.Count)]) && random.Next(2) == 0) game.GoWith(game.Able, who);
            }
            else if (what < 7)
            {
                var can = game.ActionsFor(who, game.Party[random.Next(3)]).Where(a => a.Possible).ToList();
                if (can.Count > 0) game.Order(who, can[random.Next(can.Count)]);
            }
            else game.OrderMove(who, new Int3(random.Next(10, 32), random.Next(4) * 3 + 1, random.Next(9, 25)));
        }
        if (turns && !game.Sim.ActionInProgress && game.MemberOf(game.Sim.ActiveAgent) != null && random.Next(2) == 0) game.Sim.EndTurn();
        if (random.Next(40) == 0) game.SetMark((Question)random.Next(3), random.Next(4), random.Next(3));
    }

    [Theory]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    public void Random_evenings_saved_again_and_again_go_on_the_same_to_their_end(int seed)
    {
        // The first is never loaded; the second goes on from a save of the first every few seconds.
        var game = new TideGame(new TideOptions { Seed = (ulong)seed });
        var other = new TideGame(new TideOptions { Seed = 98 });
        var when = new Random(seed);
        int saves = 0, inTurns = 0, next = when.Next(60, 900);
        bool parallel = false;
        for (int i = 1; i < 60 * 1500 && !game.Over; i++)
        {
            Fumble(game, seed);
            game.Step();
            if (parallel)
            {
                Fumble(other, seed);
                other.Step();
            }
            if (i < next && !game.Over) continue;
            next = i + when.Next(60, 1800);
            byte[] save = Save(game);
            if (parallel) Assert.True(save.AsSpan().SequenceEqual(Save(other)), $"seed {seed}: parted before {game.Seconds:0} s, {game.Sim.Mode}, save {saves}");
            other.Load(new MemoryStream(save));
            Assert.True(save.AsSpan().SequenceEqual(Save(other)), $"seed {seed}: not the same after loading at {game.Seconds:0} s");
            parallel = true;
            saves++;
            if (game.Sim.Mode == TimeMode.TurnBased) inTurns++;
        }
        Assert.True(game.Over, $"seed {seed} never came to an end");
        Assert.Equal(game.Result!.ToString(), other.Result!.ToString());
        Assert.True(saves > 10, $"{saves} saves, {inTurns} of them in turns");
    }

    [Fact]
    public void Whoever_is_chosen_with_somebody_comes_along()
    {
        var game = new TideGame(new TideOptions { Seed = 3, Drowned = false });
        var pantry = game.Find("cellar_door");
        var berit = game.Party[1];
        Assert.True(game.Order(berit, game.ActionsFor(berit, pantry).First(a => a.Possible)));
        Assert.Equal(2, game.GoWith(game.Party, berit));
        for (int i = 0; i < 60 * 20; i++) game.Step();
        Assert.All(game.Party, m => Assert.True(Math.Abs(m.Agent.X - berit.Agent.X) + Math.Abs(m.Agent.Z - berit.Agent.Z) < 5, m.First));
        // Who is near stays where they are.
        Assert.True(game.Order(berit, game.ActionsFor(berit, pantry).First(a => a.Possible)));
        Assert.Equal(0, game.GoWith(game.Party, berit));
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
