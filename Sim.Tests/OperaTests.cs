using Opera;
using Sim;

namespace Sim.Tests;

/// <summary>Full House: the one rule it hangs on, building, deeds, saving, and whole seasons played by bots.</summary>
public class OperaTests
{
    private static OperaGame New(ulong seed = 7, bool haunted = true) => new(new OperaOptions { Seed = seed, Haunted = haunted });

    private static void RunTo(OperaGame game, Part part, int ticksIn = 2)
    {
        for (int i = 0; i < 60 * 300 && (game.Part != part || game.PartTicks < ticksIn); i++) game.Step();
        Assert.Equal(part, game.Part);
    }

    private static int Hash(OperaGame game)
    {
        using var stream = new MemoryStream();
        game.Save(stream);
        var hash = new HashCode();
        hash.AddBytes(stream.ToArray());
        return hash.ToHashCode();
    }

    /// <summary>A house with something of everything in it.</summary>
    private static void Furnish(OperaGame game)
    {
        Assert.True(game.Build(OperaDefs.Post, new Int3(12, 1, 3), 1).Ok);
        Assert.True(game.Build(OperaDefs.Mirror, new Int3(4, 1, 7), 0).Ok);
        Assert.True(game.TakeAway(game.World.Entities.All.First(e => e.Def.Name == OperaDefs.Panel && e.Cell == new Int3(14, 1, 8))).IsNone);
        Assert.True(game.Build([new(OperaDefs.Seat, new Int3(9, 1, 17)), new(OperaDefs.Seat, new Int3(22, 1, 18)), new(OperaDefs.Seat, new Int3(18, 1, 20))]).Ok);
        Assert.True(game.Build(OperaDefs.Lamp, new Int3(14, 1, 3)).Ok);
    }

    // ---- the forecast ----

    [Theory]
    [InlineData(HouseLight.Dark)]
    [InlineData(HouseLight.Half)]
    [InlineData(HouseLight.Lit)]
    public void What_the_morning_promises_is_what_the_evening_shows(HouseLight light)
    {
        var game = New(haunted: false);
        Furnish(game);
        game.SetHouseLight(light);
        var forecast = game.Forecast;
        var promised = Enumerable.Range(0, 3).Select(act => Enumerable.Range(0, OperaGame.FloorCells).Select(i => (forecast.CountAt(act, OperaGame.FloorCell(i)), forecast.LightAt(act, OperaGame.FloorCell(i)))).ToArray()).ToArray();
        int people = forecast.Guests + game.Posts().Count(), seen = 0;
        game.StartShow();
        foreach (var part in new[] { Part.ActOne, Part.ActTwo, Part.ActThree })
        {
            RunTo(game, part);
            var watching = game.Guests.Select(g => g.AgentId).Concat(game.Ushers.Select(u => u.AgentId)).Select(id => game.Sim.AgentById(id)!).ToArray();
            Assert.Equal(people, watching.Length);
            Assert.All(game.Guests, g => Assert.True(g.Seated));
            for (int i = 0; i < OperaGame.FloorCells; i++)
            {
                var cell = OperaGame.FloorCell(i);
                if (!game.IsInside(cell)) continue;
                var (count, lit) = promised[game.Act - 1][i];
                Assert.True(lit == game.Sim.Lights.LightAt(cell), $"act {game.Act}: light {lit} was promised at {cell}, and it is {game.Sim.Lights.LightAt(cell)}");
                int now = watching.Count(a => game.Sees(a, cell));
                Assert.True(count == now, $"act {game.Act}: {count} were promised at {cell}, and {now} see it");
                seen += now;
            }
        }
        Assert.True(seen > 1000);
    }

    [Fact]
    public void A_mirror_shows_the_guests_what_they_cannot_see()
    {
        var game = New();
        int Before() => game.Forecast.CountAt(1, game.PlaceOf("hoist"));
        int without = Before();
        Assert.True(game.Build(OperaDefs.Mirror, new Int3(4, 1, 7), 0).Ok);
        Assert.True(Before() > without);
        Assert.True(game.Undo().IsNone);
        Assert.Equal(without, Before());
    }

    [Fact]
    public void A_gap_in_the_cloth_opens_the_trap_lever_to_the_hall()
    {
        var game = New();
        Assert.Equal(0, game.Forecast.CountAt(0, game.PlaceOf("trap")));
        Assert.True(game.TakeAway(game.World.Entities.All.First(e => e.Def.Name == OperaDefs.Panel && e.Cell == new Int3(14, 1, 8))).IsNone);
        Assert.True(game.Forecast.CountAt(0, game.PlaceOf("trap")) > 5);
    }

    [Theory]
    [InlineData(OperaDefs.Post, 13, 4, 2)]
    [InlineData(OperaDefs.Lamp, 24, 11, 0)]
    [InlineData(OperaDefs.Seat, 22, 17, 0)]
    [InlineData(OperaDefs.Mirror, 4, 7, 0)]
    [InlineData(OperaDefs.Mirror, 23, 7, 0)]
    [InlineData(OperaDefs.Mirror, 2, 18, 3)]
    [InlineData(OperaDefs.Mirror, 29, 18, 1)]
    public void What_a_thing_in_the_hand_would_add_is_what_it_adds(string what, int x, int z, int rotation)
    {
        var game = New();
        var cell = new Int3(x, 1, z);
        // With seats for all, one more is one more guest.
        int[] Unseen(int act) => Enumerable.Range(0, OperaGame.FloorCells).Where(i => game.IsInside(OperaGame.FloorCell(i)) && game.Forecast.CountAt(act, OperaGame.FloorCell(i)) == 0).ToArray();
        for (int act = 0; act < 3; act++)
        {
            var before = Unseen(act);
            var promised = game.Forecast.Adds(act, what, cell, rotation).Select(OperaGame.FloorIndex).Order().ToArray();
            Assert.True(game.Build(what, cell, rotation).Ok);
            Assert.Equal(before.Except(Unseen(act)).Order(), promised);
            Assert.True(game.Undo().IsNone);
        }
    }

    // ---- building ----

    [Fact]
    public void Building_costs_and_taking_away_gives_half_back_and_undo_everything()
    {
        var game = New();
        int money = game.Money;
        Assert.True(game.Build(OperaDefs.Lamp, new Int3(14, 1, 3)).Ok);
        Assert.Equal(money - 16, game.Money);
        var lamp = game.World.Entities.At(new Int3(14, 1, 3)).Single();
        Assert.True(game.TakeAway(lamp).IsNone);
        Assert.Equal(money - 8, game.Money);
        while (game.UndoCount > 0) Assert.True(game.Undo().IsNone);
        Assert.Equal(money, game.Money);
        Assert.Empty(game.World.Entities.At(new Int3(14, 1, 3)));
    }

    [Fact]
    public void Nothing_is_built_where_it_does_not_belong()
    {
        var game = New();
        Assert.Equal(OperaGame.OnlyInTheHall, game.Check([new(OperaDefs.Seat, new Int3(12, 1, 9))]).First);
        Assert.Equal(OperaGame.KeepTheAisle, game.Check([new(OperaDefs.Seat, new Int3(15, 1, 18))]).First);
        Assert.False(game.Check([new(OperaDefs.Lamp, new Int3(0, 1, 0))]).Ok);
        Assert.False(game.Check([new(OperaDefs.Seat, new Int3(11, 1, 15))]).Ok);
        game.StartShow();
        Assert.False(game.Build(OperaDefs.Seat, new Int3(12, 1, 18)).Ok);
        Assert.Equal(0, game.UndoCount);
    }

    /// <summary>The three cells before a mirror, one storey of its two.</summary>
    private static Int3[] Before(Int3 cell, int rotation, int up) =>
        Enumerable.Range(0, 3).Select(i => cell + ((rotation & 1) == 0 ? new Int3(i, up, 0) : new Int3(0, up, i))).ToArray();

    private static bool InOnePiece(OperaGame game, Int3 cell, int rotation) => Enumerable.Range(0, 2).All(up =>
    {
        var c = Before(cell, rotation, up);
        return Perception.HasLineOfSight(game.World, Vec3d.CentreOf(c[0]), Vec3d.CentreOf(c[1])) && Perception.HasLineOfSight(game.World, Vec3d.CentreOf(c[1]), Vec3d.CentreOf(c[2]));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void No_mirror_hangs_through_a_wall_and_every_room_keeps_places_for_one(bool open)
    {
        var game = New();
        if (open) Assert.True(game.TakeAway(game.World.Entities.All.Where(e => e.Def.Name == OperaDefs.Panel).ToArray()).IsNone);
        var good = OperaGame.Rooms.ToDictionary(r => r, _ => 0);
        var had = OperaGame.Rooms.ToDictionary(r => r, _ => 0);
        int through = 0;
        for (int i = 0; i < OperaGame.FloorCells; i++)
            for (int r = 0; r < 4; r++)
            {
                var cell = OperaGame.FloorCell(i);
                if (!game.IsInside(cell)) continue;
                var why = game.Check([new(OperaDefs.Mirror, cell, r)]).First;
                bool whole = InOnePiece(game, cell, r);
                string? room = OperaGame.Rooms.FirstOrDefault(z => game.World.Zones.Contains(z, Before(cell, r, 0)[1]));
                if (why.IsNone)
                {
                    Assert.True(whole, $"a mirror at {cell}, turned {r}, runs through a wall");
                    if (room != null) good[room]++;
                }
                else if (why == OperaGame.WallAcross) Assert.False(whole, $"no wall is in the way at {cell}, turned {r}");
                // What the engine alone would allow: a wall behind it and nothing in its place.
                if (!game.Sim.Building.Check(new BuildOrder(new BuildItem(OperaDefs.Mirror, cell, r)) { Quiet = true }).Ok) continue;
                if (room != null) had[room]++;
                if (!why.IsNone) through++;
            }
        Assert.True(through > 90, $"only {through}");
        Assert.All(had.Where(h => h.Value > 0), h => Assert.True(good[h.Key] >= 5 && good[h.Key] * 5 >= h.Value * 2, $"{h.Key}: {good[h.Key]} of {h.Value} are left"));
        Assert.Equal(OperaGame.WallAcross, game.Check([new(OperaDefs.Mirror, new Int3(28, 1, 2), 0)]).First);
    }

    [Fact]
    public void A_gap_is_not_closed_through_a_mirror()
    {
        var game = New();
        var panel = game.World.Entities.All.Single(e => e.Def.Name == OperaDefs.Panel && e.Cell == new Int3(7, 1, 13));
        var across = new BuildItem(OperaDefs.Mirror, new Int3(8, 1, 12), 3);
        Assert.Equal(OperaGame.WallAcross, game.Check([across]).First);
        Assert.True(game.TakeAway(panel).IsNone);
        Assert.True(game.Build([across]).Ok);
        Assert.Equal(OperaGame.MirrorAcross, game.Build(OperaDefs.Panel, new Int3(7, 1, 13)).First);
        Assert.True(game.Undo().IsNone);
        Assert.True(game.Build(OperaDefs.Panel, new Int3(7, 1, 13)).Ok);
    }

    [Fact]
    public void A_save_from_before_with_a_mirror_through_a_wall_still_loads()
    {
        var game = New();
        // As it could be built when nobody asked for walls across.
        var rule = game.Sim.Building.Rule;
        game.Sim.Building.Rule = null;
        Assert.True(game.Build(OperaDefs.Mirror, new Int3(28, 1, 2), 0).Ok);
        game.Sim.Building.Rule = rule;
        using var stream = new MemoryStream();
        game.Save(stream);
        stream.Position = 0;
        var other = New(6);
        other.Load(stream);
        Assert.Single(other.Mirrors());
        Assert.Equal(Hash(game), Hash(other));
        Assert.True(other.CanTakeAway(other.World.Entities.All.Single(e => e.Def.Name == OperaDefs.Mirror)));
        other.StartShow();
        for (int i = 0; i < 600; i++) other.Step();
    }

    [Fact]
    public void Two_things_of_one_order_do_not_share_a_cell()
    {
        var game = New();
        int money = game.Money;
        var cell = new Int3(12, 1, 18);
        var check = game.Build([new(OperaDefs.Seat, cell), new(OperaDefs.Seat, cell), new(OperaDefs.Lamp, cell), new(OperaDefs.Seat, new Int3(13, 1, 18))]);
        Assert.Equal([Reason.None, OperaGame.Taken, OperaGame.Taken, Reason.None], check.Why);
        Assert.Equal(2, game.Seats().Count(e => e.Cell.Z == 18 && e.Cell.X is 12 or 13));
        Assert.Equal(money - 16, game.Money);
    }

    // ---- It ----

    /// <summary>The rule of the game, held against whole evenings: nobody sees a deed, everybody could have seen it coming, and it is said why.</summary>
    [Theory]
    [InlineData(BotStyle.Nothing, 3)]
    [InlineData(BotStyle.Lights, 4)]
    [InlineData(BotStyle.Bright, 5)]
    [InlineData(BotStyle.Ushers, 6)]
    public void Every_deed_is_unseen_announced_and_explained(BotStyle style, ulong seed)
    {
        var game = New(seed);
        var signs = new Dictionary<Int3, long>();
        int deeds = 0;
        long lamps = (long)(3.9 * 60), things = (long)(OperaGame.SignSeconds * 60) - 6;
        game.News += n =>
        {
            // It may be looked at for a moment without letting go; the sign that counts is the first.
            if (n.Kind == NewsKind.Sign) signs.TryAdd(n.Cell!.Value, game.Sim.Time);
            if (n.Kind == NewsKind.DrivenOff) signs.Remove(n.Cell!.Value);
            if (n.Kind != NewsKind.Deed) return;
            deeds++;
            Assert.NotNull(n.Why);
            Assert.False(string.IsNullOrEmpty(n.Why.Text));
            bool singer = n.Text.StartsWith("Ilaria");
            if (singer)
            {
                Assert.Null(game.WhoSees(Weak.Singer));
                return;
            }
            Assert.True(signs.Remove(n.Cell!.Value, out long since), $"nothing announced: {n.Text}");
            Assert.True(game.Sim.Time - since >= (n.Text.StartsWith("A lamp") ? lamps : things), $"{n.Text} came {(game.Sim.Time - since) / 60.0} s after its sign");
            Assert.DoesNotContain(game.Sim.Agents, a => a.Name != "It" && !a.TakenOut && !a.Gone && game.Sees(a, n.Cell.Value));
        };
        new OperaBot(style).Play(game);
        Assert.True(deeds >= 4, $"only {deeds} deeds");
    }

    [Fact]
    public void Whoever_stands_beside_a_thing_keeps_it_safe()
    {
        var game = New(3);
        game.StartShow();
        Assert.True(game.SendToThing(game.Hands[0], "gas").IsNone);
        Assert.True(game.SendToThing(game.Hands[1], "trap").IsNone);
        for (int i = 0; i < 60 * 600 && game.Phase == Phase.Show; i++)
        {
            game.Step();
            if (game.Part >= Part.ActOne) Assert.False(game.IsBroken("gas") && game.IsThere(game.Hands[0]) && game.NoiseAt == null && game.Hands[0].Done == 0 && game.WhoSees("gas") == null);
        }
        Assert.Equal(Phase.Bill, game.Phase);
    }

    [Fact]
    public void Whoever_comes_too_late_leaves_the_spare_part_to_the_player()
    {
        var game = New(3);
        string? late = null;
        long sign = 0;
        game.News += n =>
        {
            if (n.Kind == NewsKind.Sign && late == null && game.Signs.FirstOrDefault() is { } key) (late, sign) = (key, game.Sim.Time);
        };
        game.StartShow();
        void Run(double seconds, Func<bool>? until = null)
        {
            for (int i = 0; i < seconds * 60 && until?.Invoke() != true; i++) game.Step();
        }
        Run(120, () => late != null && game.Sim.Time >= sign + 4.8 * 60);
        Assert.NotNull(late);
        var hand = game.Hands.OrderByDescending(h => Math.Abs(game.AgentOf(h).Cell.X - game.PlaceOf(late).X) + Math.Abs(game.AgentOf(h).Cell.Z - game.PlaceOf(late).Z)).First();
        Assert.False(game.IsBroken(late));
        Assert.True(game.SendToThing(hand, late).IsNone);
        Run(OperaGame.MendSeconds + 14);
        Assert.True(game.IsThere(hand));
        Assert.True(game.IsBroken(late), "it was mended without an order");
        Assert.Equal(OperaGame.SparesEachEvening, game.Spares);
        // The player's click on what is broken is the order to put it right.
        Assert.True(game.SendToThing(hand, late).IsNone);
        Run(OperaGame.MendSeconds + 2);
        Assert.False(game.IsBroken(late));
        Assert.Equal(OperaGame.SparesEachEvening - 1, game.Spares);
    }

    /// <summary>"Put one of the things right" is said only when that can be done, and whoever does it in time is spared.</summary>
    [Fact]
    public void The_last_moment_can_be_averted()
    {
        int looms = 0, averted = 0;
        for (ulong seed = 1; seed <= 4; seed++)
        {
            var game = New(seed);
            var bot = new OperaBot(BotStyle.Nothing);
            game.News += n =>
            {
                if (n.Kind == NewsKind.Averted) averted++;
                if (n.Kind != NewsKind.Looms) return;
                looms++;
                Assert.Equal(game.CanAvert, n.Text.Contains("Put one of the things right"));
            };
            bot.Play(game);
        }
        Assert.True(looms >= 4, $"it loomed only {looms} times");
        Assert.True(averted * 3 >= looms, $"averted {averted} of {looms}");
    }

    [Fact]
    public void The_piece_asks_only_for_what_is_shown()
    {
        int cues = 0, late = 0;
        for (ulong seed = 1; seed <= 4; seed++)
        {
            var game = New(seed);
            game.News += n =>
            {
                if (n.Kind != NewsKind.Cue) return;
                cues++;
                if (game.EveningIndex >= 2) late++;
                Assert.All(game.Cues, c => Assert.True(game.InPlay.Contains(c.Cue.Thing), $"evening {game.EveningIndex + 1}: {c.Cue.Thing} is asked for and neither ringed nor listed"));
            };
            new OperaBot(BotStyle.Ushers).Play(game);
        }
        Assert.True(cues > 20 && late > 10, $"{cues} cues, {late} of them from the third evening on");
    }

    [Fact]
    public void With_all_eyes_on_it_in_the_last_act_it_is_laid_to_rest()
    {
        // Whoever clears the season with ushers and finds the right thing out ends it for good, now and then.
        for (ulong seed = 1; seed < 40; seed++)
        {
            var game = New(seed);
            string said = "";
            game.News += n => { if (n.Kind == NewsKind.Rested) said = n.Text; };
            if (new OperaBot(BotStyle.Ushers).Play(game) != Ending.LaidToRest) continue;
            Assert.Contains(game.Heart.Name, said);
            Assert.True(game.Won);
            return;
        }
        Assert.Fail("it was never laid to rest");
    }

    // ---- whole seasons ----

    [Fact]
    public void Covering_what_nobody_sees_decides_the_season()
    {
        int Won(BotStyle style) => Enumerable.Range(1, 6).Count(s => { var g = New((ulong)s); new OperaBot(style).Play(g); return g.Won; });
        Assert.InRange(Won(BotStyle.Nothing), 0, 1);
        Assert.InRange(Won(BotStyle.Seats), 0, 1);
        Assert.InRange(Won(BotStyle.Ushers), 4, 6);
    }

    [Fact]
    public void The_same_season_goes_the_same_way()
    {
        var (a, b) = (New(11), New(11));
        new OperaBot(BotStyle.Ushers).Play(a);
        new OperaBot(BotStyle.Ushers).Play(b);
        Assert.Equal(a.Ending, b.Ending);
        Assert.Equal(Hash(a), Hash(b));
    }

    // ---- saving ----

    /// <summary>Saves at many moments, in every phase, loads into another game and plays both on: they stay the same.</summary>
    [Theory]
    [InlineData(BotStyle.Ushers, 21, 2203)]
    [InlineData(BotStyle.Lights, 22, 1709)]
    [InlineData(BotStyle.Bright, 23, 2503)]
    public void Any_moment_can_be_saved_and_gone_on_from(BotStyle style, ulong seed, int every)
    {
        var game = New(seed);
        var bot = new OperaBot(style);
        var other = New(99);
        int saves = 0, at = every / 2;
        // Orders come from the clock alone, so that both games are given the same.
        for (int i = 1; !game.Over && i < 60 * 60 * 25; i++)
        {
            Drive(game, bot);
            if (i != at) continue;
            at += every;
            using var stream = new MemoryStream();
            game.Save(stream);
            stream.Position = 0;
            other.Load(stream);
            Assert.Equal(Hash(game), Hash(other));
            using var again = new MemoryStream(stream.ToArray());
            var ahead = New(5);
            ahead.Load(again);
            for (int k = 0; k < 400; k++)
            {
                Order(other, k);
                Order(ahead, k);
            }
            Assert.Equal(Hash(other), Hash(ahead));
            // And the same as the one that never was in a file.
            using var back = new MemoryStream(stream.ToArray());
            for (int k = 0; k < 400; k++) Order(game, k);
            Assert.Equal(Hash(game), Hash(other));
            game.Load(back);
            saves++;
        }
        Assert.True(saves >= 10, $"only {saves} saves");

        static void Drive(OperaGame g, OperaBot b)
        {
            if (g.Phase == Phase.Building) { b.Morning(g); g.StartShow(); }
            else if (g.Phase == Phase.Show) { b.Act(g); g.Step(); }
            else g.NextMorning();
        }

        static void Order(OperaGame g, int k)
        {
            if (g.Phase == Phase.Building && k % 100 == 50)
            {
                g.Build(OperaDefs.Seat, new Int3(9 + k / 50 % 5, 1, 21));
                g.StartShow();
            }
            else if (g.Phase == Phase.Bill && k % 100 == 0) g.NextMorning();
            if (k == 60) g.SendToThing(g.Hands[1], "trap");
            if (k == 90) g.PointLime(new Int3(12, 1, 13));
            if (k == 120) g.SendToThing(g.Hands[2], "gas");
            g.Step();
        }
    }

    /// <summary>Whoever saves because of something that is told, the game's news or an event of the engine, asks for the next save point and gets a whole tick.</summary>
    [Theory]
    [InlineData(BotStyle.Nothing, 3)]
    [InlineData(BotStyle.Ushers, 11)]
    public void What_is_saved_because_of_the_news_goes_on_the_same(BotStyle style, ulong seed)
    {
        var game = New(seed);
        var bot = new OperaBot(style);
        var other = New(99);
        var saves = new List<(string Why, byte[] File)>();
        var had = new Dictionary<string, int>();
        void Save(string why)
        {
            had[why] = had.GetValueOrDefault(why) + 1;
            if (had[why] > 3) return;
            game.Sim.AtSavePoint(() =>
            {
                using var file = new MemoryStream();
                game.Save(file);
                saves.Add((why, file.ToArray()));
            });
        }
        game.News += n => Save($"news {n.Kind}");
        game.World.Entities.Changed += _ => Save("a thing changed");
        game.World.Entities.BlockingChanged += _ => Save("a way changed");
        for (int i = 0; !game.Over && game.EveningIndex < 3 && i < 60 * 60 * 25; i++)
        {
            if (game.Phase == Phase.Building) { bot.Morning(game); saves.Clear(); game.StartShow(); }
            else if (game.Phase == Phase.Show) { bot.Act(game); saves.Clear(); game.Step(); }
            else { game.NextMorning(); saves.Clear(); }
            foreach (var (why, file) in saves)
            {
                other.Load(new MemoryStream(file));
                Assert.True(Hash(other) == Hash(game), $"saved because of {why}, evening {game.EveningIndex + 1}, {game.Part} {game.PartTicks}: not the game that went on");
            }
            saves.Clear();
        }
        Assert.True(had.Count >= 8, $"only {string.Join(", ", had.Keys)}");
    }

    [Fact]
    public void In_the_morning_saving_keeps_what_was_built_and_what_can_be_undone()
    {
        var game = New(5);
        Furnish(game);
        game.SetHouseLight(HouseLight.Half);
        using var stream = new MemoryStream();
        game.Save(stream);
        stream.Position = 0;
        var other = New(6);
        other.Load(stream);
        Assert.Equal(game.Money, other.Money);
        Assert.Equal(game.UndoCount, other.UndoCount);
        Assert.Equal(game.Hints, other.Hints);
        Assert.Equal(game.Forecast.Takings, other.Forecast.Takings);
        for (int i = 0; i < OperaGame.FloorCells; i++) Assert.Equal(game.Forecast.CountAt(2, OperaGame.FloorCell(i)), other.Forecast.CountAt(2, OperaGame.FloorCell(i)));
        Assert.True(other.Undo().IsNone);
    }

    [Fact]
    public void A_damaged_save_is_refused_and_the_game_goes_on()
    {
        var game = New(8);
        game.StartShow();
        for (int i = 0; i < 2000; i++) game.Step();
        using var stream = new MemoryStream();
        game.Save(stream);
        byte[] good = stream.ToArray();
        int before = Hash(game), refused = 0;
        for (int k = 0; k < 40; k++)
        {
            byte[] bad = (byte[])good.Clone();
            if (k % 2 == 0) bad = bad[..(bad.Length * (k + 1) / 42)];
            else bad[bad.Length * k / 41] ^= 0x5A;
            try { game.Load(new MemoryStream(bad)); }
            catch (Exception e) when (e is IOException or InvalidDataException) { refused++; Assert.Equal(before, Hash(game)); continue; }
            game.Load(new MemoryStream(good));
        }
        Assert.True(refused >= 20);
        game.Step();
    }
}
