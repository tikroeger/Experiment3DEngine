using Sim.Scenarios;
using Tide;

namespace Sim.Tests;

/// <summary>The house as a level: the sea climbs through it, doors hold it, and people get up in time. And light, and what comes out of the water.</summary>
public class TideTests
{
    private static TideGame Quiet(ulong seed = 7) => new(new TideOptions { Seed = seed, Drowned = false });

    /// <summary>Everybody on the roof, where nothing happens to them.</summary>
    private static TideGame Empty(params string[] open)
    {
        var game = Quiet();
        foreach (string door in open) game.Find(door).Set(StateKeys.Open, true);
        foreach (var who in game.Party) game.Sim.Teleport(who.Agent, new Int3(20 + who.Index, 10, 20));
        return game;
    }

    private static void RunTo(TideGame game, double second)
    {
        while (game.Seconds < second && !game.Over) game.Step();
        Assert.False(game.Over, game.Story.OutcomeReason);
    }

    private static readonly Int3 Store = new(12, 1, 20), BoatCellar = new(25, 1, 14), Hall = new(20, 4, 20), Landing = new(20, 7, 12), Roof = new(20, 10, 20);

    [Fact]
    public void The_sea_climbs_floor_by_floor()
    {
        var game = Empty("cellar_door", "boat_door");
        RunTo(game, 30); // at 36 s the sea stands as high as the cellar floor
        Assert.Equal(0, game.DepthAt(BoatCellar));
        RunTo(game, 180);
        Assert.InRange(game.DepthAt(BoatCellar), 0.6, 1.0);
        Assert.InRange(game.DepthAt(Store), 0.6, 1.0);
        Assert.Equal(0, game.DepthAt(Hall));
        RunTo(game, 460);
        Assert.InRange(game.DepthAt(Hall), game.SeaLevel - 4.1, game.SeaLevel - 3.9);
        Assert.Equal(0, game.DepthAt(Landing));
        RunTo(game, 880);
        Assert.InRange(game.DepthAt(Landing), game.SeaLevel - 7.1, game.SeaLevel - 6.9);
        Assert.Equal(0, game.DepthAt(Roof));
        RunTo(game, 1240); // the tide table has it there from 1210 on
        Assert.True(game.DepthAt(Roof) > 0.1, "The sea never reached the roof");
    }

    [Fact]
    public void Shut_doors_hold_the_sea_until_it_is_too_much()
    {
        var game = Empty();
        RunTo(game, 200);
        Assert.True(game.DepthAt(BoatCellar) > 0.7);
        Assert.Equal(0, game.DepthAt(Store));
        // The ground floor stays dry for a while with the sea standing against its doors ...
        RunTo(game, 440);
        Assert.Equal(0, game.DepthAt(Hall));
        Assert.True(game.HeadAt(game.Find("front_door")) > 0.5);
        Assert.True(game.Pressed(game.Find("cellar_door")));
        // ... and then does not.
        RunTo(game, 640);
        Assert.True(game.Find("front_door").Get(TideKeys.Broken).AsBool || game.Find("cellar_door").Get(TideKeys.Broken).AsBool);
        Assert.True(game.DepthAt(Hall) > 1);
    }

    [Theory]
    [InlineData(150)]
    [InlineData(420)]
    [InlineData(740)]
    public void From_every_dry_room_there_is_a_way_to_the_roof(double second)
    {
        var game = Empty("cellar_door", "boat_door");
        foreach (var door in game.World.Entities.All.Where(e => e.Def.Name == TideDefs.Door)) door.Set(StateKeys.Open, true);
        RunTo(game, second);
        int asked = 0;
        foreach (var spot in game.World.Markers.All.Where(m => m.Name.StartsWith("clue_")))
        {
            if (!Nav.IsStandable(game.World, spot.Cell, wadeBonus: 60)) continue;
            asked++;
            Assert.True(Nav.FindPath(game.World, spot.Cell, Roof, wadeBonus: 60) != null, $"No way up from {spot.Name} after {second} s");
        }
        Assert.True(asked >= 5);
    }

    [Fact]
    public void The_way_up_the_stairs_stays_open_until_the_landing_floods()
    {
        // The hall is deeper than anybody can stand in from here on, and its stairs are still the way for whoever is on them.
        var game = Empty("cellar_door", "boat_door", "front_door");
        RunTo(game, 600);
        Assert.True(game.DepthAt(Hall) > 1.3);
        Assert.False(Nav.IsStandable(game.World, Hall, wadeBonus: 114));
        Assert.NotNull(Nav.FindPath(game.World, Landing, Roof, wadeBonus: 60));
    }

    [Fact]
    public void Water_puts_out_a_lamp_and_dry_ones_go_out_by_themselves()
    {
        var game = Quiet();
        var ines = game.Party[0];
        var lamp = game.LampOf(ines)!;
        Assert.True(lamp.IsOn);
        Assert.True(game.IsLit(ines.Agent.Cell));
        game.Find("cellar_door").Set(StateKeys.Open, true);
        game.Sim.Teleport(ines.Agent, BoatCellar);
        RunTo(game, 100);
        Assert.True(lamp.IsOn);
        RunTo(game, 170);
        Assert.False(lamp.IsOn);
        Assert.True(TideGame.OilIn(lamp) > 0);
        Assert.False(game.Find("hall_lamp").IsOn && game.Seconds > 200);
        RunTo(game, 201);
        Assert.False(game.Find("hall_lamp").IsOn);
        Assert.Equal(0, TideGame.OilIn(game.Find("hall_lamp")));
    }

    [Fact]
    public void Nobody_reads_or_searches_in_the_dark()
    {
        var game = Quiet();
        var emlyn = game.Party[2];
        game.Sim.Teleport(emlyn.Agent, new Int3(13, 7, 12));
        var desk = game.World.Entities.All.First(e => e.Def.Name == "study_desk");
        Assert.False(game.IsLit(desk.Cell));
        var search = game.ActionsFor(emlyn, desk).Single(a => a.Verb == TideVerbs.Search);
        Assert.Contains("dark", search.WhyNot);
        Assert.False(game.Order(emlyn, search));
        game.Sim.Teleport(game.Party[0].Agent, new Int3(14, 7, 12));
        for (int i = 0; i < 10; i++) game.Step();
        search = game.ActionsFor(emlyn, desk).Single(a => a.Verb == TideVerbs.Search);
        Assert.Null(search.WhyNot);
        Assert.True(game.Order(emlyn, search));
    }

    [Fact]
    public void The_drowned_never_set_foot_in_the_light_of_their_own_accord()
    {
        // Three evenings with somebody careless in them, watched all the time.
        for (ulong seed = 1; seed <= 3; seed++)
        {
            var game = new TideGame(new TideOptions { Seed = seed });
            var bot = new TideBot(BotStyle.Hasty);
            var before = new Dictionary<int, (Int3 Cell, bool Lit)>();
            int steps = 0;
            for (int i = 0; i < 60 * 300 && !game.Over; i++)
            {
                bot.Act(game);
                game.Step();
                foreach (var d in game.Drowned)
                {
                    bool lit = game.IsLit(d.Cell);
                    if (before.TryGetValue(d.Id, out var was) && was.Cell != d.Cell && !was.Lit)
                    {
                        steps++;
                        // Somebody may bring the light to them while they are in the step.
                        Assert.True(!lit || LightHasMoved(game), $"seed {seed}, {game.Seconds:0} s: walked from {was.Cell} into the light at {d.Cell}");
                    }
                    before[d.Id] = (d.Cell, lit);
                }
            }
            Assert.True(steps > 5);
        }

        static bool LightHasMoved(TideGame game) => game.Party.Any(m => game.LampOf(m) is { IsOn: true });
    }

    [Fact]
    public void Light_takes_one_of_them_apart_if_it_cannot_get_away()
    {
        var game = new TideGame(new TideOptions { Seed = 7 });
        while (!game.Drowned.Any() && game.Seconds < 300) game.Step();
        var one = game.Drowned.First();
        // Into the kitchen, with its lamp lit and its door shut.
        game.Find("kitchen_lamp").Set(TideKeys.Oil, 200);
        game.Find("kitchen_lamp").Set(StateKeys.On, true);
        game.Find("kitchen_door").Set(StateKeys.Open, false);
        game.Sim.Teleport(one, new Int3(13, 4, 12));
        double at = game.Seconds;
        while (game.Drowned.Contains(one) && game.Seconds < at + 20) game.Step();
        Assert.DoesNotContain(one, game.Drowned);
    }

    [Fact]
    public void A_wrong_name_raises_the_sea_and_is_ruled_out_and_the_right_one_turns_the_tide()
    {
        var answer = new Answer(1, 2, 3);
        var game = new TideGame(new TideOptions { Seed = 3, Drowned = false, Answer = answer });
        Assert.Equal(answer, game.Puzzle.Answer);
        var berit = game.Party[1];
        var relic = game.Find("relic_2");
        var place = game.Find("place_3");
        Assert.True(game.World.Entities.GiveTo(berit.Agent, relic));
        game.Find("lamp_door").Set(TideKeys.Jammed, false);
        game.Sim.Teleport(berit.Agent, new Int3(27, 7, 20));
        double sea = game.SeaLevel;
        Name(0);
        Assert.Equal([answer with { Who = 0 }], game.Tried);
        for (int i = 0; i < 60 * 40; i++) game.Step();
        Assert.True(game.SeaLevel > TideGame.LevelAfter(game.Seconds) + 0.9);
        Assert.Contains("tried", game.ActionsFor(berit, place).Single(a => a.Verb == TideVerbs.NameOne + 0).WhyNot);
        Name(1);
        Assert.True(game.Ebbing);
        while (!game.Over) game.Step();
        Assert.True(game.Result!.Turned);
        Assert.Equal(1, game.Result.WrongNames);
        Assert.Contains(game.Result.Lines, l => l.Points < 0);

        void Name(int who)
        {
            Assert.True(game.Order(berit, game.ActionsFor(berit, place).Single(a => a.Verb == TideVerbs.NameOne + who)));
            for (int i = 0; i < 60 * 12; i++) game.Step();
        }
    }

    [Fact]
    public void The_chance_shown_is_the_chance_there_is()
    {
        var game = Quiet();
        var who = game.Party[2];
        var clue = game.World.Entities.All.First(e => e.Def.Name == TideDefs.Clue && game.ClueOf(e).Hurdle != Hurdle.None);
        int ahead = who.Skill(game.ClueOf(clue).Hurdle) - game.ClueOf(clue).Difficulty;
        for (int i = 0; i < 3; i++, ahead++)
        {
            clue.Set(TideKeys.Tried, i);
            game.Sim.Teleport(who.Agent, new Int3(27, 4, 20)); // away from the others: no help
            var bag = TideGame.Bag.SelectMany(t => Enumerable.Repeat(t, t.Count)).ToList();
            int good = bag.Count(t => t.Token == "gull" || t.Token != "undertow" && t.Value + ahead >= 0);
            Assert.InRange(game.Odds(who, clue), 100.0 * good / bag.Count - 1, 100.0 * good / bag.Count + 1);
        }
    }

    [Fact]
    public void Somebody_down_can_be_carried_out_of_the_water_and_brought_round()
    {
        var game = Quiet();
        var (ines, berit, emlyn) = (game.Party[0], game.Party[1], game.Party[2]);
        game.Sim.Teleport(emlyn.Agent, new Int3(20, 4, 14));
        game.Sim.Teleport(berit.Agent, new Int3(21, 4, 14));
        game.Sim.Teleport(ines.Agent, new Int3(21, 7, 14));
        for (int i = 0; i < 6; i++) game.Wound(emlyn, 1, "Ow");
        Assert.Equal(MemberState.Down, emlyn.State);
        Assert.Empty(game.ActionsFor(emlyn, berit));
        Do(berit, emlyn, TideGame.Carry);
        Assert.Same(emlyn, berit.Carrying);
        game.OrderMove(berit, new Int3(20, 7, 14));
        for (int i = 0; i < 60 * 20; i++) game.Step();
        Assert.True(game.Order(berit, game.ActionsFor(berit, berit).Single(a => a.Verb == TideGame.LayDown)));
        Assert.Equal(7, emlyn.Agent.Cell.Y);
        Do(ines, emlyn, TideGame.Dress);
        Assert.Equal(MemberState.Well, emlyn.State);
        Assert.Equal(2, emlyn.Wounds);
        Assert.Equal(3, ines.Dressings);

        void Do(Member who, Member other, string verb)
        {
            Assert.True(game.Order(who, game.ActionsFor(who, other).Single(a => a.Verb == verb)));
            for (int i = 0; i < 60 * 12; i++) game.Step();
        }
    }
}
