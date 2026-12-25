using Sim;
using Temple;

namespace Sim.Tests;

/// <summary>The temple of traps (Levels/trap-temple.level) played from one end to the other by orders, without a window.</summary>
public class TempleTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private TempleGame New()
    {
        var game = new TempleGame(File.ReadAllText(Path.Combine(LevelSupport.LevelsFolder(), TempleGame.LevelName)));
        game.Said += text => output.WriteLine($"{game.Sim.Tick / 60.0,6:0.0} {text}");
        return game;
    }

    private static int Until(TempleGame game, Func<bool> done, double seconds, string what)
    {
        for (int i = 0; i < seconds * 60; i++)
        {
            if (done()) return i;
            game.Step();
        }
        Assert.Fail($"waited {seconds} s for: {what}; " + string.Join(", ", game.Party.Select(w => $"{w.Name} at {w.Agent.Cell} hearts {w.Hearts}")));
        return 0;
    }

    private void Go(TempleGame game, int who, Int3 to, double seconds = 30)
    {
        var agent = game.Party[who].Agent;
        var result = game.Sim.OrderMove(agent, to);
        Assert.True(result, $"{game.Party[who].Name} from {agent.Cell} to {to}: {result.Why}");
        Until(game, () => agent.Cell == to && !agent.Moving, seconds, $"{game.Party[who].Name} at {to}");
    }

    private static void Use(TempleGame game, int who, string thing, string verb)
    {
        var agent = game.Party[who].Agent;
        var target = game.Find(thing)!;
        var result = game.Sim.OrderInteract(agent, target, verb);
        Assert.True(result, $"{game.Party[who].Name} at {agent.Cell} cannot {verb} {thing} at {target.Cell}: {result.Why}");
        Until(game, () => agent.InteractTarget == null, 30, $"{verb} {thing}");
    }

    /// <summary>Goes when the spikes have just gone down.</summary>
    private void PassSpikes(TempleGame game, int who, Int3 to)
    {
        var spikes = game.Sim.Traps.Find("spikes")!;
        int fired = spikes.Fired;
        Until(game, () => spikes.Fired > fired, 5, "the spikes");
        Until(game, () => game.Sim.Traps.Active.All(a => a.Trap != spikes), 5, "the spikes gone");
        Go(game, who, to, 60);
    }

    [Fact]
    public void Two_people_get_through_and_out_with_the_idol_unhurt()
    {
        var game = New();
        var sim = game.Sim;
        var (ilka, oren) = (game.Party[0], game.Party[1]);
        Go(game, 0, new(6, 3, 4));
        Go(game, 1, new(6, 3, 5));
        Assert.True(game.Search(ilka));
        var darts = sim.Traps.Find("darts")!;
        Assert.True(sim.Traps.Knows(oren.Agent, darts));
        Use(game, 1, "hall_plate", VerbNames.Disarm);
        Assert.Equal(TrapState.Disarmed, darts.State);

        foreach (int who in new[] { 0, 1 })
        {
            Go(game, who, new(15, 3, 4 + who));
            PassSpikes(game, who, new(19, 3, 5 - who));
        }

        // From the niche a stone goes through the wire.
        Go(game, 0, new(20, 3, 9));
        PassSpikes(game, 1, new(15, 3, 5));
        Assert.True(sim.OrderThrow(ilka.Agent, game.StoneOf(ilka)!, new Int3(18, 3, 10)));
        Until(game, () => sim.Rolling.Count > 0, 10, "the boulder");
        Until(game, () => sim.Rolling.Count == 0, 20, "the boulder at rest");
        Assert.Null(game.Find("boulder"));
        Assert.True(Nav.IsStandable(sim.World, new(18, 3, 16)));

        Go(game, 0, new(26, 3, 17));
        Assert.False(sim.OrderMove(oren.Agent, new(26, 3, 17)));
        Use(game, 0, "bridge_lever", VerbNames.Toggle);
        Until(game, () => sim.World.IsFullSolid(new(25, 2, 17)), 10, "the bridge");
        PassSpikes(game, 1, new(29, 3, 18));
        Until(game, () => sim.World.IsFullSolid(new(27, 6, 13)), 10, "the slab");
        Go(game, 0, new(27, 3, 12));
        Use(game, 0, "slab_lever", VerbNames.Toggle);
        Go(game, 1, new(32, 3, 9));
        Use(game, 0, "idol", VerbNames.Take);
        Use(game, 1, "gate_lever", VerbNames.Toggle);
        Go(game, 0, new(36, 3, 9));
        sim.OrderMove(oren.Agent, new(36, 3, 10));
        Until(game, () => game.Won, 20, "the end");
        Assert.All(game.Party, w => Assert.Equal(Explorer.MaxHearts, w.Hearts));
        output.WriteLine($"{sim.Tick / 60.0:0} seconds");
    }

    [Fact]
    public void Who_walks_in_blindly_is_hurt_comes_round_and_both_know_better_afterwards()
    {
        var game = New();
        var sim = game.Sim;
        Go(game, 0, new(13, 3, 4));
        Until(game, () => game.Sim.Flights.Count == 0, 5, "the darts");
        Assert.InRange(game.Party[0].Hearts, 0, 3);
        Assert.True(sim.Traps.Knows(game.Party[1].Agent, sim.Traps.Find("darts")!));
        Assert.Contains(sim.Entities.All, e => e.Def.Name == TempleGame.Dart && e.Placement == EntityPlacement.Face);
        int fired = sim.Traps.Find("darts")!.Fired;
        Go(game, 1, new(13, 3, 5)); // round the plates
        Assert.Equal(fired, sim.Traps.Find("darts")!.Fired);

        PassSpikes(game, 0, new(18, 3, 5));
        sim.OrderMove(game.Party[0].Agent, new(18, 3, 15)); // over the wire and straight on
        Until(game, () => game.Party[0].Down, 20, "the boulder");
        Until(game, () => !game.Party[0].Down, 10, "coming round");
        Assert.Equal((Explorer.MaxHearts, true), (game.Party[0].Hearts, game.Party[0].Agent.Cell.X < 14));
    }

    [Fact]
    public void Clumsy_hands_set_the_idol_off_and_the_wall_gives_the_room_free_again()
    {
        var game = New();
        var sim = game.Sim;
        var (ilka, oren) = (game.Party[0], game.Party[1]);
        sim.Teleport(ilka.Agent, new(26, 3, 9));
        sim.Teleport(oren.Agent, new(26, 3, 10));
        Assert.True(game.Search(oren));
        var curse = sim.Traps.Find("curse")!;
        Assert.Equal("it will go off!", sim.ActionOn(ilka.Agent, game.Find("pedestal")!, VerbNames.Disarm).Note);
        Assert.Equal("sure hands", sim.ActionOn(oren.Agent, game.Find("pedestal")!, VerbNames.Disarm).Note);
        Use(game, 0, "pedestal", VerbNames.Disarm);
        Assert.Equal(1, curse.Fired);
        bool ilkaHit = false, orenHit = false;
        Until(game, () => { ilkaHit |= ilka.Down; orenHit |= oren.Down; return ilkaHit && orenHit; }, 60, "the wall");
        Until(game, () => !ilka.Down && !oren.Down, 10, "both coming round, soon and not in the way of the wall");
        Assert.All(game.Party, w => Assert.True(w.Agent.Cell.Z > 13));
        Until(game, () => game.Find("idol")!.Placement == EntityPlacement.Cells, 90, "the wall at home and the idol");
        Assert.All(game.Party, w => Assert.False(w.Down));
        Assert.True(sim.World.IsFullSolid(new(22, 3, 7)));
        // Neither is shut out for good, and it can still be won. The sand behind the slab can be waded through.
        Go(game, 1, new(29, 3, 18));
        Until(game, () => sim.World.IsFullSolid(new(27, 6, 13)), 10, "the slab");
        Go(game, 0, new(27, 3, 12));
        Use(game, 0, "slab_lever", VerbNames.Toggle);
        Go(game, 1, new(26, 3, 9));
        Use(game, 0, "idol", VerbNames.Take);
        Use(game, 1, "gate_lever", VerbNames.Toggle);
        Go(game, 1, new(36, 3, 9));
        sim.OrderMove(ilka.Agent, new(36, 3, 10));
        Until(game, () => game.Won, 20, "the end");
    }

    [Fact]
    public void A_save_in_front_of_the_boulder_goes_on_the_same()
    {
        var game = New();
        game.Sim.Teleport(game.Party[0].Agent, new(18, 3, 8));
        game.Sim.OrderMove(game.Party[0].Agent, new(18, 3, 15));
        Until(game, () => game.Sim.Rolling.Count > 0, 10, "the boulder");
        for (int i = 0; i < 20; i++) game.Step();
        using var save = new MemoryStream();
        game.Save(save);
        var first = Play(game);
        save.Position = 0;
        game.Load(save);
        Assert.Equal(first, Play(game));
        save.Position = 0;
        var other = New();
        other.Load(save);
        Assert.Equal(first, Play(other));

        static List<string> Play(TempleGame g)
        {
            var seen = new List<string>();
            for (int i = 0; i < 900; i++)
            {
                g.Step();
                var a = g.Party[0];
                seen.Add($"{a.Agent.X} {a.Agent.Y} {a.Agent.Z} {a.Hearts} {string.Join(" ", g.Sim.Rolling.All.Select(r => r.Position))}");
            }
            return seen;
        }
    }

    [Fact]
    public void In_turn_mode_the_boulder_waits_while_one_thinks()
    {
        var game = New();
        var sim = game.Sim;
        var ilka = game.Party[0].Agent;
        sim.Teleport(ilka, new(18, 3, 8));
        sim.EnterTurnMode();
        Until(game, () => sim.ActiveAgent == ilka, 5, "the turn");
        Assert.True(sim.OrderMove(ilka, new(19, 3, 11)));
        Until(game, () => !sim.ActionInProgress, 20, "the walk");
        for (int i = 0; i < 10 && sim.Rolling.Count == 0; i++) { sim.EndTurn(); game.Step(); }
        output.WriteLine($"round {sim.Round}, rolling {sim.Rolling.Count}, {sim.Traps.Find("boulder")!.State}");
        Assert.Equal(1, sim.Traps.Find("boulder")!.Fired);
    }
}
