using Tide;

namespace Sim.Tests;

/// <summary>Orders that come to nothing, two helpers at once, the boat, and what the screen is told of it.</summary>
public class TideOrderTests
{
    private static TideGame Quiet(Answer? answer = null) => new(new TideOptions { Seed = 7, Drowned = false, Answer = answer });

    private static void Run(TideGame game, double seconds)
    {
        for (int i = 0; i < 60 * seconds && !game.Over; i++) game.Step();
    }

    private static void RunUntil(TideGame game, Func<bool> done, double most)
    {
        for (int i = 0; i < 60 * most && !game.Over && !done(); i++) game.Step();
        Assert.True(!game.Over && done(), $"It did not come to that: {game.Seconds:0} s, {game.Result}");
    }

    private static List<string> Listen(TideGame game)
    {
        var said = new List<string>();
        game.Said += said.Add;
        return said;
    }

    /// <summary>Emlyn is down in the hall, with Ines and Berit beside.</summary>
    private static TideGame EmlynDown()
    {
        var game = Quiet();
        game.Sim.Teleport(game.Party[2].Agent, new Int3(20, 4, 14));
        game.Sim.Teleport(game.Party[1].Agent, new Int3(21, 4, 14));
        game.Sim.Teleport(game.Party[0].Agent, new Int3(19, 4, 14));
        for (int i = 0; i < 6; i++) game.Wound(game.Party[2], 1, "Ow");
        Assert.Equal(MemberState.Down, game.Party[2].State);
        return game;
    }

    private static TideAction Help(TideGame game, Member who, Member other, string verb) => game.ActionsFor(who, other).Single(a => a.Verb == verb);

    [Fact]
    public void Nobody_is_dressed_or_brought_round_while_somebody_carries_them()
    {
        var game = EmlynDown();
        var (ines, berit, emlyn) = (game.Party[0], game.Party[1], game.Party[2]);
        var failed = new List<string?>();
        game.Sim.WorkFailed += (agent, _, why) => failed.Add(game.WhyFailed(agent, why));
        var dress = Help(game, ines, emlyn, TideGame.Dress);
        int dressings = ines.Dressings;
        Assert.True(game.Order(ines, dress)); // four seconds
        Assert.True(game.Order(berit, Help(game, berit, emlyn, TideGame.Carry))); // one and a half
        Run(game, 10);
        Assert.Same(emlyn, berit.Carrying);
        Assert.Equal(MemberState.Down, emlyn.State);
        Assert.Equal(dressings, ines.Dressings);
        Assert.Equal(["Ines: somebody carries Emlyn already."], failed);
        // Neither offered nor taken from a menu that was open before.
        Assert.Empty(game.ActionsFor(ines, emlyn));
        Assert.True(game.OrderMove(berit, new Int3(20, 7, 14)));
        Run(game, 20);
        game.Order(ines, dress);
        Run(game, 10);
        Assert.Equal(MemberState.Down, emlyn.State);
        Assert.Equal(dressings, ines.Dressings);
        // Laid down again there is help.
        Assert.True(game.Order(berit, Help(game, berit, berit, TideGame.LayDown)));
        Assert.True(game.Order(ines, Help(game, ines, emlyn, TideGame.Dress)));
        Run(game, 25);
        Assert.Equal(MemberState.Well, emlyn.State);
        Assert.True(emlyn.Able);
    }

    [Fact]
    public void An_order_that_fails_on_arrival_says_why_and_one_given_up_says_nothing()
    {
        var game = Quiet();
        var (ines, emlyn) = (game.Party[0], game.Party[2]);
        var failed = new List<string?>();
        game.Sim.WorkFailed += (agent, _, why) => failed.Add(game.WhyFailed(agent, why));
        game.Sim.Teleport(emlyn.Agent, new Int3(16, 7, 12));
        game.Sim.Teleport(ines.Agent, new Int3(14, 7, 12));
        Run(game, 0.2);
        var desk = game.World.Entities.All.First(e => e.Def.Name == "study_desk");
        TideAction Search() => game.ActionsFor(emlyn, desk).Single(a => a.Verb == TideVerbs.Search);
        Assert.True(game.Order(emlyn, Search()));
        Assert.True(game.OrderMove(emlyn, new Int3(16, 7, 12))); // sent elsewhere: the first is replaced
        Assert.True(game.Order(emlyn, Search()));
        game.Sim.Stop(emlyn.Agent);
        Assert.Equal([null, null], failed);
        failed.Clear();
        Assert.True(game.Order(emlyn, Search()));
        game.LampOf(ines)!.Set(StateKeys.On, false);
        Run(game, 10);
        Assert.Contains("too dark", Assert.Single(failed));
        Assert.StartsWith("Emlyn: ", failed[0]);
    }

    private static (TideGame Game, List<string> Said) WithFlare(params Int3[] at)
    {
        var game = Quiet();
        for (int i = 0; i < 3; i++) game.Sim.Teleport(game.Party[i].Agent, at[i]);
        var said = Listen(game);
        game.Story.Raise("flare", game.Party[0].Agent);
        Run(game, 1);
        Assert.NotNull(game.BoatIn);
        return (game, said);
    }

    [Fact]
    public void The_boat_that_takes_everybody_off_does_not_say_that_nobody_is_there()
    {
        var (game, said) = WithFlare(new(20, 10, 20), new(21, 10, 20), new(22, 10, 20));
        Run(game, 200);
        Assert.True(game.Result is { Won: true, Turned: false, Alive.Count: 3 }, game.Result?.ToString());
        Assert.DoesNotContain(said, s => s.Contains("nobody is on the roof"));
        Assert.False(game.Story.Timers["boat_waits"].Running);
    }

    [Fact]
    public void The_boat_waits_a_little_and_takes_who_comes_or_turns_back()
    {
        foreach (bool comes in new[] { true, false })
        {
            var (game, said) = WithFlare(new(20, 7, 12), new(21, 7, 12), new(22, 7, 12));
            Run(game, 190);
            Assert.False(game.Over);
            Assert.Single(said, s => s.Contains("nobody is on the roof"));
            if (comes) game.Sim.Teleport(game.Party[1].Agent, new Int3(20, 10, 20));
            Run(game, 60);
            Assert.Equal(comes, game.Over);
            if (comes) Assert.Equal([game.Party[1].Name], game.Result!.Alive);
            Assert.Equal(comes ? 0 : 1, said.Count(s => s.Contains("turned back")));
        }
    }

    [Fact]
    public void Once_the_tide_turns_neither_the_boat_nor_a_fall_ends_the_evening_another_way()
    {
        foreach (bool boat in new[] { true, false })
        {
            var game = Quiet(new Answer(1, 2, 3));
            var berit = game.Party[1];
            Assert.True(game.World.Entities.GiveTo(berit.Agent, game.Find("relic_2")));
            game.Find("lamp_door").Set(TideKeys.Jammed, false);
            game.Sim.Teleport(berit.Agent, new Int3(27, 7, 20));
            foreach (int i in new[] { 0, 2 }) game.Sim.Teleport(game.Party[i].Agent, new Int3(20 + i, 10, 20));
            if (boat) game.Story.Raise("flare", game.Party[0].Agent);
            var name = game.ActionsFor(berit, game.Find("place_3")).Single(a => a.Verb == TideVerbs.NameOne + 1);
            // The name falls while the boat is a few seconds away.
            if (boat) RunUntil(game, () => game.BoatIn < name.Cost.Seconds + 5, 200);
            Assert.True(game.Order(berit, name));
            RunUntil(game, () => game.Ebbing, 60);
            if (boat) Assert.InRange(game.BoatIn!.Value, 0, 6.5);
            else
                foreach (var who in game.Party)
                    for (int i = 0; i < 8; i++) game.Wound(who, 1, "Ow");
            Run(game, 10);
            Assert.True(game.Result is { Turned: true }, game.Result?.ToString());
            Assert.Contains("goes out as it should", game.Result!.Reason);
        }
    }

    [Fact]
    public void One_word_about_the_lanterns_reaches_the_one_that_needs_it()
    {
        // Ines's burns, Berit's is out, Emlyn has none.
        var game = Quiet();
        var (ines, berit, emlyn) = (game.Party[0], game.Party[1], game.Party[2]);
        (Member Who, TideAction Action)? L(params Member[] chosen) => game.WithLantern(chosen, TideVerbs.Light, TideVerbs.Douse);
        (Member Who, TideAction Action)? O(params Member[] chosen) => game.WithLantern(chosen, TideVerbs.Fill);
        Assert.Null(L(emlyn));
        Assert.Equal((ines, TideVerbs.Douse), (L(ines)!.Value.Who, L(ines)!.Value.Action.Verb));
        Assert.Equal((berit, TideVerbs.Light), (L([.. game.Party])!.Value.Who, L([.. game.Party])!.Value.Action.Verb));
        game.LampOf(berit)!.Set(StateKeys.On, true);
        Assert.Null(L([.. game.Party])); // both burn: none is put out
        Assert.Equal(TideVerbs.Douse, L(berit)!.Value.Action.Verb);
        // Oil to where the least is.
        game.LampOf(berit)!.Set(TideKeys.Oil, 20);
        Assert.True(O([.. game.Party]) is { Action.Possible: true } fill && fill.Who == berit);
        game.LampOf(ines)!.Set(TideKeys.Oil, 10);
        Assert.Same(ines, O([.. game.Party])!.Value.Who);
        // Dry: said, and not passed over.
        foreach (var who in new[] { ines, berit })
        {
            game.LampOf(who)!.Set(StateKeys.On, false);
            game.LampOf(who)!.Set(TideKeys.Oil, 0);
        }
        Assert.Contains("dry", L([.. game.Party])!.Value.Action.WhyNot);
    }

    /// <summary>Whoever is chosen counts, not whoever can do something just now.</summary>
    [Fact]
    public void With_several_chosen_the_only_lantern_is_not_put_out_when_the_others_are_terrified()
    {
        var game = Quiet();
        var (ines, berit, emlyn) = (game.Party[0], game.Party[1], game.Party[2]);
        foreach (var who in new[] { berit, emlyn }) game.Rules.Stats.Set(game.Rules.Stats.Get(Rules.RuleOwner.Of(who.Agent), "nerve"), 0);
        Assert.All([berit, emlyn], m => Assert.Equal(MemberState.Frightened, m.State));
        Assert.True(game.LampOf(ines)!.IsOn);
        Assert.Null(game.WithLantern(game.Party, TideVerbs.Light, TideVerbs.Douse));
        Assert.Null(game.WithLantern([ines, emlyn], TideVerbs.Light, TideVerbs.Douse));
        Assert.Equal(TideVerbs.Douse, game.WithLantern([ines], TideVerbs.Light, TideVerbs.Douse)!.Value.Action.Verb);
        // Light it still gives.
        game.LampOf(ines)!.Set(StateKeys.On, false);
        Assert.Equal(TideVerbs.Light, game.WithLantern(game.Party, TideVerbs.Light, TideVerbs.Douse)!.Value.Action.Verb);
    }

    [Fact]
    public void Whoever_stands_in_the_dark_is_told_what_helps_just_them()
    {
        var game = Quiet();
        foreach (var who in game.Party) game.Sim.Teleport(who.Agent, new Int3(25 + who.Index, 1, 14));
        foreach (var lamp in game.World.Entities.All.Where(TideGame.IsLamp)) lamp.Set(StateKeys.On, false);
        Run(game, 0.2);
        Assert.Equal("Ines stands in the dark and loses nerve: L lights the lantern", game.Advice());
        game.LampOf(game.Party[0])!.Set(TideKeys.Oil, 0);
        Assert.EndsWith("O fills and lights it", game.Advice());
        game.Sim.PutDownEverything(game.Party[0].Agent);
        Assert.Contains("without a lantern", game.Advice());
    }

    /// <summary>Clicks on somebody who is down every second and a half, as whoever is afraid for them does.</summary>
    [Theory]
    [InlineData(TideGame.Dress, 0)]
    [InlineData(TideGame.Carry, 1)]
    public void Impatient_clicks_do_not_begin_the_help_anew(string verb, int helper)
    {
        var game = EmlynDown();
        var (who, emlyn) = (game.Party[helper], game.Party[2]);
        var failed = new List<Reason>();
        game.Sim.WorkFailed += (_, _, why) => failed.Add(why);
        for (int click = 0; click < 8 && emlyn is { State: MemberState.Down, CarriedBy: < 0 }; click++)
        {
            Assert.True(game.Order(who, Help(game, who, emlyn, verb)));
            Assert.Same(who, game.HelperOf(emlyn));
            Assert.Equal($"Emlyn is down: {who.First} is helping", game.Emergency()); // and no word of clicking
            Run(game, 0.9);
        }
        Assert.True(verb == TideGame.Dress ? emlyn.Able : who.Carrying == emlyn);
        Assert.Empty(failed);
        Assert.Null(game.HelperOf(emlyn));
        Assert.Null(game.Emergency());
    }

    [Fact]
    public void Another_order_still_takes_the_place_of_the_help()
    {
        var game = EmlynDown();
        var (ines, berit, emlyn) = (game.Party[0], game.Party[1], game.Party[2]);
        Assert.True(game.Order(ines, Help(game, ines, emlyn, TideGame.Dress)));
        for (int i = 0; i < 6; i++) game.Wound(berit, 1, "Ow");
        // Whoever has no help comes first.
        Assert.Equal("Berit is down: click on Berit or the card to help", game.Emergency());
        Run(game, 1);
        Assert.True(game.Order(ines, Help(game, ines, berit, TideGame.Dress)));
        Assert.Same(ines, game.HelperOf(berit));
        Assert.Null(game.HelperOf(emlyn));
        Assert.True(game.Order(ines, Help(game, ines, berit, TideGame.Carry)));
        Assert.StartsWith(TideGame.Carry, ines.Agent.Job!.Data.AsText);
        game.Sim.Stop(ines.Agent);
        Assert.StartsWith("Berit is down: click", game.Emergency());
    }

    [Theory]
    [InlineData(TideVerbs.Search)]
    [InlineData(TideVerbs.Study)]
    [InlineData(TideVerbs.Fill)]
    [InlineData(TideVerbs.Light)]
    public void Impatient_clicks_do_not_begin_any_other_work_anew(string verb)
    {
        var game = Quiet();
        var ines = game.Party[0];
        Entity thing;
        if (verb is TideVerbs.Fill or TideVerbs.Light)
        {
            thing = game.LampOf(ines)!;
            thing.Set(TideKeys.Oil, 60);
            thing.Set(StateKeys.On, verb == TideVerbs.Fill);
        }
        else
        {
            thing = game.World.Entities.All.First(e => verb == TideVerbs.Search ? e.Get(TideKeys.Search).AsBool && e.Cell.Y >= 4 : e.Def.Name == TideDefs.Clue);
            game.Sim.Teleport(ines.Agent, game.Sim.InteractionSpots(thing).First(c => Nav.IsStandable(game.World, c)));
            game.LampOf(ines)!.Set(StateKeys.On, true);
            Run(game, 0.1);
        }
        bool done = false;
        game.Sim.WorkCompleted += (agent, _) => done |= agent == ines.Agent;
        var action = game.ActionsFor(ines, thing).Single(a => a.Verb == verb);
        Assert.True(action.Possible, action.WhyNot);
        Assert.True(game.Order(ines, action));
        var job = ines.Agent.Job;
        double most = action.Cost.Seconds + 3; // the way there is a step at the most
        for (double at = 0; at < most && !done; at += 0.2)
        {
            Assert.True(game.Order(ines, action));
            Assert.Same(job, ines.Agent.Job);
            Run(game, 0.2);
        }
        Assert.True(done, $"{verb} of {action.Cost.Seconds} s never came to an end");
    }

    [Fact]
    public void Somebody_down_is_told_beside_the_advice_and_the_water_only_when_it_is_close()
    {
        var game = EmlynDown();
        Assert.Equal("Emlyn is down: click on Emlyn or the card to help", game.Emergency());
        Assert.DoesNotContain("is down", game.Advice() ?? "");
        RunUntil(game, () => game.SeaLevel > 3.1, 300);
        Assert.EndsWith("the water is close!", game.Emergency());
        Assert.True(game.Order(game.Party[1], Help(game, game.Party[1], game.Party[2], TideGame.Carry)));
        Run(game, 5);
        Assert.Null(game.Emergency());
    }

    [Fact]
    public void After_the_clues_come_the_thing_and_its_place()
    {
        var game = Quiet();
        Assert.Equal("Search the house for clues", game.NextGoal());
        foreach (var clue in game.World.Entities.All.Where(e => e.Def.Name == TideDefs.Clue).Take(6)) clue.Set(TideKeys.Known, true);
        Assert.EndsWith("fetch the thing: iron bell, silver bowl, bone flute or black candle", game.NextGoal());
        Assert.True(game.World.Entities.GiveTo(game.Party[1].Agent, game.Find("relic_2")));
        Assert.Equal("Take the bone flute to its place and click there: altar (chapel), dry fountain (winter garden), cradle (nursery) or great lamp (lamp room)", game.NextGoal());
    }

    [Fact]
    public void The_warnings_come_while_there_is_still_a_way_up()
    {
        // The doors stand open: the way out is as short as it can be.
        var game = Quiet();
        foreach (string door in new[] { "cellar_door", "boat_door", "front_door" }) game.Find(door).Set(StateKeys.Open, true);
        var said = new List<(double At, string Text)>();
        game.Said += t => said.Add((game.Seconds, t));
        Int3 landing = new(20, 7, 12), boatCellar = new(25, 1, 14), hall = new(20, 4, 20);
        foreach (var who in game.Party) game.Sim.Teleport(who.Agent, new Int3(20 + who.Index, 10, 20));
        double cellar = LastWayUp(boatCellar), ground = LastWayUp(hall);
        double Warned(string text) => said.Single(s => s.Text.StartsWith(text)).At;
        Assert.InRange(cellar - Warned("Come up out of the cellar"), 30, 60);
        Assert.InRange(ground - Warned("The ground floor goes next"), 60, 110);

        double LastWayUp(Int3 from)
        {
            for (int i = 0; i < 600 && Nav.FindPath(game.World, from, landing, wadeBonus: 60) != null; i++) Run(game, 1);
            return game.Seconds;
        }
    }

    [Fact]
    public void Whoever_lingers_below_is_told_to_go_up_before_it_is_too_late()
    {
        var game = Quiet();
        game.Find("cellar_door").Set(StateKeys.Open, true);
        foreach (var who in game.Party) game.Sim.Teleport(who.Agent, new Int3(20 + who.Index, 7, 12));
        var emlyn = game.Party[2];
        game.Sim.Teleport(emlyn.Agent, new Int3(12, 1, 20));
        Run(game, 60);
        // There already: not sent there once more.
        Assert.DoesNotContain("must go up", game.Advice() ?? "");
        Assert.DoesNotContain("cellar door", game.Advice() ?? "");
        RunUntil(game, () => game.SeaLevel > 1.55, 200);
        Assert.StartsWith("Emlyn must go up now", game.Advice());
        game.Sim.Teleport(emlyn.Agent, new Int3(23, 7, 12));
        Run(game, 1);
        Assert.DoesNotContain("must go up", game.Advice() ?? "");
    }

    [Fact]
    public void Whoever_holds_two_of_the_four_things_is_told_which_one_counts()
    {
        var game = Quiet();
        var berit = game.Party[1];
        var place = game.Find("place_3");
        string Note() => game.ActionsFor(berit, place).First(a => a.Verb.StartsWith(TideVerbs.NameOne)).Note;
        Assert.True(game.World.Entities.GiveTo(berit.Agent, game.Find("relic_2")));
        Assert.DoesNotContain("down first", Note());
        Assert.True(game.World.Entities.GiveTo(berit.Agent, game.Find("relic_0")));
        var counts = game.RelicOf(berit.Agent)!;
        Assert.Contains($"set the {game.Label(counts)} down first", Note());
    }
}
