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

    private string _advice = "";
    private int _waiting;

    /// <summary>One tick, and a look at what the player is told to try: until it is won there is always something.</summary>
    private void Step(TempleGame game)
    {
        game.Step();
        string now = game.Advice();
        Assert.Equal(game.Won, now == "");
        _waiting = now.Contains("wait until") ? _waiting + 1 : 0;
        Assert.True(_waiting < 120 * 60, $"told for two minutes: {now}");
        if (now != _advice) output.WriteLine($"{game.Sim.Tick / 60.0,6:0.0}     -> {_advice = now}");
    }

    private int Until(TempleGame game, Func<bool> done, double seconds, string what)
    {
        for (int i = 0; i < seconds * 60; i++)
        {
            if (done()) return i;
            Step(game);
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

    private void Use(TempleGame game, int who, string thing, string verb)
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
        Until(game, () => sim.Traps.Find("curse")!.Fired == 1 && game.WallIsOut, 3, "the wall");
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
    public void Clumsy_hands_set_the_darts_off()
    {
        var game = New();
        var sim = game.Sim;
        Go(game, 0, new(7, 3, 4));
        Assert.True(game.Search(game.Party[0]));
        var plate = game.Find("hall_plate")!;
        Assert.Equal("it will go off!", sim.ActionOn(game.Party[0].Agent, plate, VerbNames.Disarm).Note);
        Assert.Equal("sure hands", sim.ActionOn(game.Party[1].Agent, plate, VerbNames.Disarm).Note);
        Use(game, 0, "hall_plate", VerbNames.Disarm);
        Assert.Equal(1, sim.Traps.Find("darts")!.Fired);
    }

    [Fact]
    public void Two_who_stay_with_the_idol_are_caught_and_the_wall_gives_the_room_free_again()
    {
        var game = New();
        var sim = game.Sim;
        var (ilka, oren) = (game.Party[0], game.Party[1]);
        sim.Teleport(ilka.Agent, new(29, 3, 9));
        sim.Teleport(oren.Agent, new(29, 3, 10));
        Assert.True(game.Search(oren));
        var curse = sim.Traps.Find("curse")!;
        for (int i = 0; i < 60; i++) Step(game);
        Assert.Equal(0, curse.Fired);
        Use(game, 0, "idol", VerbNames.Take);
        Until(game, () => curse.Fired == 1, 2, "the spring");
        bool ilkaHit = false, orenHit = false;
        Until(game, () => { ilkaHit |= ilka.Down; orenHit |= oren.Down; return ilkaHit && orenHit; }, 60, "the wall");
        Until(game, () => !ilka.Down && !oren.Down, 10, "both coming round, soon and not in the way of the wall");
        Assert.All(game.Party, w => Assert.True(w.Agent.Cell.Z > 13));
        Until(game, () => curse.Fired == 1 && !game.WallIsOut, 90, "the wall at home");
        Assert.All(game.Party, w => Assert.False(w.Down));
        Assert.True(sim.World.IsFullSolid(new(22, 3, 7)));
        // Neither is shut out for good, and it can still be won. The sand behind the slab can be waded through.
        Go(game, 1, new(29, 3, 18));
        Until(game, () => sim.World.IsFullSolid(new(27, 6, 13)), 10, "the slab");
        Go(game, 0, new(27, 3, 12));
        Use(game, 0, "slab_lever", VerbNames.Toggle);
        Go(game, 1, new(29, 3, 9));
        output.WriteLine($"the idol: {game.Find("idol")!.Placement}");
        if (game.Find("idol")!.Placement == EntityPlacement.Cells) Use(game, 0, "idol", VerbNames.Take);
        Use(game, 1, "gate_lever", VerbNames.Toggle);
        Go(game, 1, new(36, 3, 9));
        sim.OrderMove(ilka.Agent, new(36, 3, 10));
        Until(game, () => game.Won, 20, "the end");
    }

    /// <summary>
    /// While the slab is up, sand runs into the room of the idol. Whenever somebody leaves the plate, the closing wall is not held by it for good.
    /// </summary>
    [Fact]
    public void Sand_under_the_slab_does_not_hold_the_wall()
    {
        int held = 0;
        foreach (double after in new[] { 0, 2, 4, 5, 6.5, 8, 10, 12, 13.5, 15, 20, 30 })
        {
            var game = New();
            var sim = game.Sim;
            var (ilka, oren) = (game.Party[0], game.Party[1]);
            sim.Teleport(oren.Agent, new(28, 3, 17));
            sim.Teleport(ilka.Agent, new(29, 3, 9));
            Go(game, 1, new(29, 3, 18));
            Until(game, () => sim.World.IsFullSolid(new(27, 6, 13)), 10, "the slab");
            Use(game, 0, "idol", VerbNames.Take);
            Until(game, () => sim.Traps.Find("curse")!.Fired == 1, 2, "the spring");
            for (int i = 0; i < after * 60; i++) Step(game);
            Go(game, 1, new(28, 3, 17));
            bool stuck = false;
            Until(game, () =>
            {
                stuck |= sim.Movers.Find("press") is { BlockedBy.Kind: MoverObstacle.Fill };
                return !game.WallIsOut && sim.Traps.Find("curse")!.State != TrapState.Acting;
            }, 120, $"the wall at home, off the plate after {after} s");
            Assert.True(sim.World.IsFullSolid(new(22, 3, 7)));
            if (stuck) held++;
        }
        Assert.True(held > 0, "the sand was never in the way, so this test says nothing");
        output.WriteLine($"held for a moment in {held} of 12");
    }

    /// <summary>One got out, the other was caught and lies behind the slab: with the gate open and with it shut there is a way back, and it is told.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_is_shut_in_alone_can_be_fetched_from_outside(bool gateOpen)
    {
        var game = New();
        var sim = game.Sim;
        var (ilka, oren) = (game.Party[0], game.Party[1]);
        // As it stands once both have come that far: the hole is filled and the bridge is up.
        sim.Teleport(ilka.Agent, new(20, 3, 9));
        Assert.True(sim.OrderThrow(ilka.Agent, game.StoneOf(ilka)!, new Int3(18, 3, 10)));
        Until(game, () => game.Find("boulder") == null, 30, "the hole filled");
        sim.Teleport(ilka.Agent, new(28, 3, 17));
        Use(game, 0, "bridge_lever", VerbNames.Toggle);
        sim.Teleport(ilka.Agent, new(29, 3, 9));
        sim.Teleport(oren.Agent, new(32, 3, 10));
        if (!gateOpen)
        {
            Use(game, 1, "gate_lever", VerbNames.Toggle);
            Go(game, 1, new(36, 3, 9));
        }
        Use(game, 0, "idol", VerbNames.Take);
        Until(game, () => sim.Traps.Find("curse")!.Fired == 1, 2, "the spring");
        if (gateOpen)
        {
            Use(game, 1, "gate_lever", VerbNames.Toggle);
            Go(game, 1, new(36, 3, 9));
        }
        Go(game, 0, new(29, 3, 8)); // not in line with the gate, or the wall would only push Ilka out
        Until(game, () => ilka.Down, 60, "the wall");
        Until(game, () => !ilka.Down && !game.WallIsOut && sim.Traps.Find("curse")!.State != TrapState.Acting, 120, "Ilka up, the wall at home");
        Step(game);
        Assert.Equal(gateOpen, game.Find("east_gate")!.IsOpen);
        if (!gateOpen) Assert.False(sim.OrderMove(ilka.Agent, new(27, 3, 12))); // with the gate open there would be the long way round
        Assert.Contains(gateOpen ? "lever beside the doorway" : "Once round the temple", game.Advice());
        if (gateOpen) Use(game, 1, "slab_lever", VerbNames.Toggle);
        else
        {
            // Round the temple and through all of it once more.
            Go(game, 1, new(3, 3, 5), 60);
            Go(game, 1, new(15, 3, 5), 60);
            PassSpikes(game, 1, new(29, 3, 18));
            Until(game, () => sim.World.IsFullSolid(new(27, 6, 13)), 10, "the slab");
            Go(game, 0, new(27, 3, 12));
            Use(game, 0, "slab_lever", VerbNames.Toggle);
        }
        Until(game, () => sim.World.IsFullSolid(new(27, 6, 13)), 10, "the slab");
        Go(game, 0, new(29, 3, 9));
        if (game.Find("idol")!.Placement == EntityPlacement.Cells) Use(game, 0, "idol", VerbNames.Take);
        if (!gateOpen) Use(game, 0, "gate_lever", VerbNames.Toggle);
        Go(game, 0, new(36, 3, 9));
        Go(game, 1, new(36, 3, 10), 60);
        Until(game, () => game.Won, 20, "the end");
    }

    /// <summary>
    /// Whatever two people do in there who do not know what they are doing, it can be won afterwards: some way in by reason, then a while of
    /// orders at random, then to the end by reason again.
    /// </summary>
    [Theory]
    [InlineData(119)]
    [InlineData(2)]
    [InlineData(163)]
    [InlineData(98)]
    [InlineData(66)]
    [InlineData(198)]
    public void Nothing_one_can_do_leaves_no_way_out(int seed)
    {
        var game = New();
        var dice = new Random(seed);
        Reason(game, dice.Next(48) * 60);
        for (int i = 0; i < 80 && !game.Won; i++)
        {
            Nonsense(game, dice);
            for (int t = dice.Next(20, 240); t > 0; t--) Step(game);
        }
        output.WriteLine("---- and now by reason ----");
        Reason(game, 900 * 60);
        Assert.True(game.Won, string.Join(", ", game.Party.Select(w => $"{w.Name} at {w.Agent.Cell}")) + "; idol " + game.Find("idol")!.Placement + "; " + game.Advice());
    }

    private static void Nonsense(TempleGame game, Random dice)
    {
        var sim = game.Sim;
        var who = game.Party[dice.Next(2)];
        if (who.Down) return;
        switch (dice.Next(10))
        {
            case < 5:
                sim.OrderMove(who.Agent, new(dice.Next(0, 40), 3, dice.Next(0, 21)));
                break;
            case < 7:
                var all = sim.Entities.All.SelectMany(e => sim.ActionsOn(who.Agent, e)).Where(a => a.Possible).ToArray();
                if (all.Length > 0 && all[dice.Next(all.Length)] is var any) sim.OrderInteract(who.Agent, any.Target, any.Verb);
                break;
            case 7:
                game.Search(who);
                break;
            default:
                var near = who.Agent.Cell + new Int3(dice.Next(-6, 7), 0, dice.Next(-6, 7));
                if (game.StoneOf(who) is { } stone) sim.OrderThrow(who.Agent, stone, near);
                break;
        }
    }

    /// <summary>Plays towards the end from wherever things stand, for so many ticks or until it is won. Care is not taken: who is hurt goes on.</summary>
    private void Reason(TempleGame game, int ticks)
    {
        var sim = game.Sim;
        for (int t = 0; t < ticks && !game.Won; t++)
        {
            Step(game);
            if (t % 20 != 0) continue;
            foreach (var who in game.Party)
            {
                if (who.Down || who.Agent.Moving || who.Agent.InteractTarget != null || who.Agent.InLeap != null) continue;
                var mate = game.Party[1 - who.Index];
                bool On(string name) => game.Find(name)!.IsOn;
                bool In(Explorer w) => w.Agent.Cell is { X: > 21 and < 34, Z: > 6 and < 13 };
                bool Behind(Explorer w) => w.Agent.Cell is { X: > 25 and < 30, Z: > 12 and < 20 };
                bool Out(Explorer w) => w.Agent.Cell.X > 33;
                bool Move(int x, int z) => who.Agent.Cell == new Int3(x, 3, z) || sim.OrderMove(who.Agent, new(x, 3, z));
                bool Do(string name, string verb) => sim.OrderInteract(who.Agent, game.Find(name)!, verb);
                bool closing = game.WallIsOut || sim.Traps.Find("curse")!.State == TrapState.Acting;
                bool gate = game.Find("east_gate")!.IsOpen;
                bool idol = game.Party.SelectMany(w => sim.Entities.HeldBy(w.Agent)).Any(e => e.Def.Name == TempleGame.Idol);

                if (closing)
                {
                    if (In(who) && !gate) Do("gate_lever", VerbNames.Toggle);
                    else if (In(who)) Move(36, 9 + who.Index);
                }
                else if (game.Find("boulder") != null) Move(18, 11); // over the wire
                else if (In(who) || Out(who) && gate)
                {
                    if (!On("slab_lever") && !In(mate) && !(Out(mate) && gate)) Do("slab_lever", VerbNames.Toggle);
                    else if (!idol && In(mate) | Out(mate)) { if (!Do("idol", VerbNames.Take)) Move(29, 9 + who.Index); }
                    else if (idol && !gate) Do("gate_lever", VerbNames.Toggle);
                    else if (idol) Move(36, 9 + who.Index);
                }
                else if (!On("bridge_lever") && who.Index == 0) Do("bridge_lever", VerbNames.Toggle);
                else if (On("slab_lever")) Move(29, 9 + who.Index);
                // One on the plate, the other under the slab.
                else if (Behind(who) && Behind(mate) && who.Index == 0) { if (!Move(27, 12)) Move(28, 17); }
                else Move(who.Index == 0 ? 28 : 29, who.Index == 0 ? 17 : 18);
            }
        }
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

    [Fact]
    public void Turn_by_turn_both_can_go_down_and_come_round()
    {
        var game = New();
        var sim = game.Sim;
        sim.EnterTurnMode();
        Until(game, () => sim.ActiveAgent != null, 5, "the turn");
        for (int i = 0; i < 5; i++)
            foreach (var who in game.Party.Where(w => !w.Down))
            {
                sim.Flights.Launch(TempleGame.Stone, new Vec3d(who.Agent.X - 0.8, who.Agent.Y + 1, who.Agent.Z), new Int3(9000, 0, 0));
                for (int t = 0; t < 30; t++) Step(game);
            }
        Assert.All(game.Party, w => Assert.True(w.Down));
        Until(game, () => game.Party.All(w => !w.Down) && sim.ActiveAgent != null, 20, "both up and one of them to act");
    }
}
