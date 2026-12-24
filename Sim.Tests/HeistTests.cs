using Heist;
using Sim;
using Sim.Ai;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>The heist: a second game on the same foundation, played here by its bots.</summary>
public class HeistTests(ITestOutputHelper output)
{
    private const int Second = 60;

    private static byte[] Saved(HeistGame game)
    {
        using var ms = new MemoryStream();
        game.Save(ms);
        return ms.ToArray();
    }

    /// <summary>Plays until the game is over or the ticks run out; returns a log of what happened.</summary>
    private static string Play(HeistGame game, HeistBot bot, int ticks, Action<HeistGame>? eachTick = null)
    {
        var log = new System.Text.StringBuilder();
        int logged = game.Events.Count;
        for (int t = 0; t < ticks && !game.Over; t++)
        {
            bot.Act(game);
            game.Step();
            eachTick?.Invoke(game);
            for (; logged < game.Events.Count; logged++)
            {
                var e = game.Events[logged];
                if (e.Kind != HeistEventKind.NoiseHeard) log.AppendLine($"{e.Tick / 60.0,6:0.0}s  {e.Kind} {e.Who} {e.What}");
            }
            if (t % (5 * Second) != 0) continue;
            log.Append($"{game.Seconds,6:0.0}s  {game.Sim.Mode,-9} alert {game.Alert,3} |");
            foreach (var a in game.Sim.Agents) log.Append($" {a.Name}({a.Cell.X},{a.Cell.Y},{a.Cell.Z})");
            log.AppendLine();
        }
        log.AppendLine(game.Summary?.ToString() ?? "not over");
        return log.ToString();
    }

    private static readonly NpcArchetype Sentry = new()
    {
        Name = "test.sentry",
        Senses = new SenseConfig { ViewRange = 10, HearingThreshold = 0.5 },
        Behaviours = new Behaviour[] { new Idle(), new Investigate(), new Pursue() },
    };

    private static Agent Agent(HeistGame game, int member) => game.Party[member].Agent;
    private const int Sneak = 0, Lookout = 1, Porter = 2;

    // ---- the level ----

    [Fact]
    public void TheLevelHasEverythingTheRulesLookFor()
    {
        var game = new HeistGame();
        foreach (string tag in new[]
                 {
                     HeistLevel.ServiceDoor, HeistLevel.StorageDoor, HeistLevel.GuardDoor, HeistLevel.VaultDoor, HeistLevel.OfficeDoor,
                     HeistLevel.Desk, HeistLevel.VaultKey, HeistLevel.Case, HeistLevel.Artefact,
                     HeistLevel.HallSwitch, HeistLevel.GuardSwitch, HeistLevel.VaultSwitch,
                 })
            Assert.True(game.Find(tag).Alive, tag);

        Assert.Equal(3, game.Party.Count);
        Assert.Equal(3, game.Guards.Count());
        Assert.True(game.Find(HeistLevel.VaultDoor).IsLocked);
        Assert.True(game.Find(HeistLevel.Case).IsLocked);
        Assert.Same(game.Find(HeistLevel.Case), game.Sim.Entities.ContainerOf(game.Artefact));
        foreach (var cell in HeistLevel.Entry.Concat(HeistLevel.Exit).Concat(HeistLevel.Pens))
            Assert.True(Nav.IsStandable(game.World, cell), cell.ToString());
        Assert.All(HeistLevel.Exit, c => Assert.True(HeistLevel.IsExit(c)));

        // Night outside and on the landing, lamps in the hall and the strongroom.
        var lights = game.Sim.Lights;
        Assert.Equal(HeistLevel.NightLight, lights.LightAt(new Int3(10, 1, 2)));
        Assert.True(lights.LightAt(new Int3(19, 1, 10)) > 150);
        Assert.True(lights.LightAt(new Int3(12, 4, 19)) > 150);
        Assert.True(lights.LightAt(new Int3(20, 4, 10)) < 60);
    }

    [Fact]
    public void EverythingIsReachableWithTheRightKeyAndNothingWithout()
    {
        var game = new HeistGame();
        var world = game.World;
        var lookout = Agent(game, Lookout);
        var guard = game.Guards.First();
        var start = HeistLevel.Entry[Lookout];
        Int3 insideVault = new(16, 4, 22), insideStorage = new(10, 1, 9), atCase = new(10, 4, 19);

        List<Int3>? Route(Int3 goal, Agent mover) => Nav.FindPath(world, mover.Cell, goal, mover: mover);

        // Open to anybody: the way in, the hall, both galleries, the guard room, the landing, the office, the way out.
        foreach (var goal in new Int3[] { new(19, 1, 8), new(10, 1, 18), new(28, 1, 18), new(29, 1, 9), HeistLevel.StairTop, new(20, 4, 8), new(28, 4, 17), HeistLevel.Exit[0] })
            Assert.NotNull(Route(goal, lookout));

        // Behind locks: the strongroom, and the store room whose key does not exist.
        Assert.True(Nav.IsStandable(world, insideVault) && Nav.IsStandable(world, insideStorage));
        Assert.Null(Route(insideVault, lookout));
        Assert.Null(Route(atCase, lookout));
        Assert.Null(Route(insideStorage, lookout));
        Assert.Null(Route(insideVault, guard));

        // The pens are closed to everybody, and so is every way out of one.
        foreach (var pen in HeistLevel.Pens)
        {
            Assert.Null(Route(pen, lookout));
            Assert.Null(Nav.FindPath(world, pen, start));
        }

        // Every stop of every guard can be walked to by that guard.
        foreach (var (post, agent) in HeistGame.GuardPosts.Zip(game.Guards))
        foreach (var behaviour in post.Kind.Behaviours)
        {
            if (behaviour is Patrol patrol) Assert.All(patrol.Waypoints, wp => Assert.NotNull(Route(wp.Cell, agent)));
            if (behaviour is Idle { Post: { } at }) Assert.NotNull(Route(at, agent));
        }

        // With the key from the guards' desk the strongroom opens; the store room still does not.
        Assert.True(game.Sim.Entities.GiveTo(lookout, game.Find(HeistLevel.VaultKey)));
        Assert.NotNull(Route(insideVault, lookout));
        Assert.NotNull(Route(atCase, lookout));
        Assert.Null(Route(insideStorage, lookout));
        Assert.Null(Route(insideVault, Agent(game, Porter)));

        // Everything the party has to touch can be got at from a cell it can walk to.
        foreach (string tag in new[] { HeistLevel.HallSwitch, HeistLevel.VaultSwitch, HeistLevel.GuardSwitch, HeistLevel.Desk, HeistLevel.Case, HeistLevel.VaultDoor })
            Assert.Contains(game.Sim.InteractionSpots(game.Find(tag)), spot => Nav.IsStandable(world, spot) && Route(spot, lookout) != null);
    }

    [Fact]
    public void TheArtefactStaysInItsCaseUntilTheCaseIsUnlockedAndOpened()
    {
        var game = new HeistGame(new HeistOptions { Guards = false });
        var sim = game.Sim;
        var porter = Agent(game, Porter);
        var display = game.Find(HeistLevel.Case);
        sim.Teleport(porter, new Int3(11, 4, 18));

        Assert.Equal(InteractResult.Refused, sim.Interact(porter, game.Artefact, VerbNames.Take));
        Assert.Equal(InteractResult.Refused, sim.Interact(porter, display, VerbNames.Open));
        Assert.Equal(InteractResult.Refused, sim.Interact(porter, display, VerbNames.Unlock)); // no key
        Assert.Equal(InteractResult.Refused, sim.Interact(porter, display, HeistVerbs.Pick)); // no skill

        sim.Entities.GiveTo(porter, game.Find(HeistLevel.VaultKey));
        Assert.Equal(InteractResult.Done, sim.Interact(porter, display, VerbNames.Unlock));
        Assert.Equal(InteractResult.Refused, sim.Interact(porter, game.Artefact, VerbNames.Take)); // still shut
        Assert.Equal(InteractResult.Done, sim.Interact(porter, display, VerbNames.Open));
        Assert.Equal(InteractResult.Done, sim.Interact(porter, game.Artefact, VerbNames.Take));
        Assert.Same(game.Party[Porter], game.Carrier);

        // It is too heavy for the one who picks the locks.
        var sneak = Agent(game, Sneak);
        sim.Teleport(sneak, new Int3(11, 4, 19));
        Assert.False(sim.Give(porter, sneak, game.Artefact));
        Assert.Same(game.Party[Porter], game.Carrier);
    }

    [Fact]
    public void ALockedDoorStopsWhoeverHasNoKeyAndOpensForWhoeverHasIt()
    {
        var game = new HeistGame(new HeistOptions { Guards = false });
        var sim = game.Sim;
        var lookout = Agent(game, Lookout);
        var door = game.Find(HeistLevel.VaultDoor);
        var inside = new Int3(15, 4, 22);
        sim.Teleport(lookout, HeistLevel.StairTop);

        Assert.False(sim.OrderMove(lookout, inside));
        Assert.Equal(InteractResult.Refused, sim.Interact(lookout, door, VerbNames.Open));

        sim.Entities.GiveTo(lookout, game.Find(HeistLevel.VaultKey));
        Assert.True(sim.OrderMove(lookout, inside));
        for (int i = 0; i < 3 * Second && lookout.Moving; i++) game.Step();
        Assert.Equal(inside, lookout.Cell);
        Assert.False(door.IsLocked);
        Assert.True(door.IsOpen);

        // Once it stands open, anybody walks through.
        var porter = Agent(game, Porter);
        sim.Teleport(porter, HeistLevel.StairTop);
        Assert.True(sim.OrderMove(porter, new Int3(16, 4, 22)));
    }

    // ---- the rules ----

    [Fact]
    public void AGuardHearsALockBeingPicked()
    {
        var game = new HeistGame();
        var sim = game.Sim;
        var sneak = Agent(game, Sneak);
        var landing = game.Guards.ElementAt(1);
        var door = game.Find(HeistLevel.VaultDoor);
        var heard = new List<(Agent Guard, Noise Noise)>();
        game.Npcs.NoiseHeard += (guard, noise, _) => heard.Add((guard, noise));

        // Somebody who never learnt it gets nowhere.
        sim.Teleport(Agent(game, Lookout), HeistLevel.StairTop);
        Assert.Equal(InteractResult.Refused, sim.Interact(Agent(game, Lookout), door, HeistVerbs.Pick));
        sim.Teleport(Agent(game, Lookout), HeistLevel.Entry[Lookout]);

        // The guard upstairs has walked to the near end of the landing, eight metres from the door.
        for (int i = 0; i < 10 * Second; i++) game.Step();
        Assert.Equal(new Int3(20, 4, 14), landing.Cell);
        Assert.Empty(heard);
        Assert.Equal(AlertLevel.Calm, game.Npcs.BrainOf(landing)!.Alert);

        sim.Teleport(sneak, HeistLevel.StairTop);
        Assert.True(sim.OrderInteract(sneak, door, HeistVerbs.Pick));
        for (int i = 0; i < 2 * Second; i++) game.Step();
        Assert.True(door.IsLocked); // it takes four seconds
        Assert.Contains(heard, h => h.Guard == landing && h.Noise.Source == sneak && h.Noise.Kind == NoiseKind.Other);
        Assert.NotEqual(AlertLevel.Calm, game.Npcs.BrainOf(landing)!.Alert);
        Assert.IsType<Investigate>(game.Npcs.BrainOf(landing)!.Current);
        Assert.True(game.Alert > 0);

        for (int i = 0; i < 3 * Second && door.IsLocked; i++) game.Step();
        Assert.False(door.IsLocked);
        Assert.False(door.IsOpen);
    }

    /// <summary>The same walk across the hall and out of it, six metres in front of a guard, with the lamps on and with them off.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DarknessDecidesWhetherAWalkAcrossTheHallIsNoticed(bool lampsOn)
    {
        var game = new HeistGame(new HeistOptions { Guards = false });
        var sim = game.Sim;
        var guard = game.AddGuard("Sentry", new Int3(20, 1, 12), Sentry);
        var sneak = Agent(game, Sneak);
        sim.Teleport(sneak, new Int3(18, 1, 18));
        if (!lampsOn)
        {
            // From behind the guard's back, by the service door.
            sim.Teleport(Agent(game, Lookout), new Int3(17, 1, 7));
            Assert.Equal(InteractResult.Done, sim.Interact(Agent(game, Lookout), game.Find(HeistLevel.HallSwitch), HeistVerbs.Switch));
            sim.Teleport(Agent(game, Lookout), HeistLevel.Entry[Lookout]);
        }
        Assert.Equal(lampsOn, game.CircuitOn(HeistLevel.HallCircuit));
        Assert.Equal(lampsOn, sim.Lights.LightAt(new Int3(20, 1, 18)) > 100);

        // Along the far end of the hall and through the doorway into the east gallery.
        var gallery = new Int3(26, 1, 18);
        Assert.True(sim.OrderMove(sneak, gallery));
        double most = 0;
        for (int i = 0; i < 4 * Second && sim.Mode == TimeMode.RealTime; i++)
        {
            game.Step();
            most = Math.Max(most, game.Npcs.BrainOf(guard)!.AwarenessOf(sneak));
        }

        output.WriteLine($"lamps {(lampsOn ? "on" : "off")}: awareness reached {most:0.00}");
        if (lampsOn)
        {
            Assert.Equal(1, game.Detections);
            Assert.Equal(TimeMode.TurnBased, sim.Mode);
        }
        else
        {
            Assert.Equal(gallery, sneak.Cell);
            Assert.Equal(0, game.Detections);
            Assert.Equal(0, game.Suspicions);
            Assert.True(most < 0.4);
            Assert.Equal(TimeMode.RealTime, sim.Mode);
        }
    }

    [Fact]
    public void AThrownCoinDrawsAGuardToWhereItLands()
    {
        var game = new HeistGame(new HeistOptions { Guards = false });
        var sim = game.Sim;
        var guard = game.AddGuard("Sentry", new Int3(28, 1, 19), Sentry);
        var who = game.Party[Sneak];
        sim.Teleport(who.Agent, new Int3(21, 1, 18));
        var target = new Int3(31, 1, 21);

        Assert.False(game.ThrowCoin(who, new Int3(28, 1, 10))); // the guard room: a wall is in the way
        Assert.False(game.ThrowCoin(who, new Int3(21, 1, 6))); // too far
        Assert.False(game.ThrowCoin(game.Party[Porter], new Int3(12, 1, 3))); // has no coins

        Assert.True(game.ThrowCoin(who, target));
        for (int i = 0; i < Second; i++) game.Step();
        Assert.Contains(sim.Entities.At(target), e => e.Def.Name == HeistLevel.CoinDef);
        Assert.Single(sim.Entities.HeldBy(who.Agent));
        Assert.Null(who.CoinTarget);
        var brain = game.Npcs.BrainOf(guard)!;
        Assert.Equal(target, brain.Interest?.Cell);
        for (int i = 0; i < 3 * Second; i++) game.Step();
        Assert.Equal(target, guard.Cell);
        Assert.Equal(0, game.Detections);

        Assert.True(game.ThrowCoin(who, new Int3(29, 1, 18)));
        for (int i = 0; i < Second; i++) game.Step();
        Assert.False(game.ThrowCoin(who, target)); // both coins are gone
    }

    [Fact]
    public void SneakingIsSlowerAndQuieter()
    {
        var game = new HeistGame(new HeistOptions { Guards = false });
        foreach (var who in game.Party)
        {
            Assert.Equal(who.Def.WalkSpeed, who.Agent.Speed);
            game.SetSneaking(who, true);
            Assert.Equal(who.Def.SneakSpeed, who.Agent.Speed);
            Assert.Equal(who.Def.SneakLoudness, who.Agent.FootstepLoudness);
            Assert.True(who.Def.SneakSpeed < who.Def.WalkSpeed && who.Def.SneakLoudness < who.Def.WalkLoudness);
        }
        // The party is three different people.
        Assert.Equal(3, game.Party.Select(c => (c.Def.WalkSpeed, c.Def.ActionPoints, c.Def.CarryCapacity, c.Def.WalkLoudness)).Distinct().Count());
        Assert.Equal(game.Party[Sneak].Def.ActionPoints, Agent(game, Sneak).MaxActionPoints);
    }

    [Fact]
    public void WhoeverIsCaughtIsOutOfTheGameAndLeavesTheArtefactBehind()
    {
        var game = new HeistGame(new HeistOptions { Guards = false });
        var sim = game.Sim;
        var porter = game.Party[Porter];
        var where = new Int3(20, 1, 12);
        sim.Teleport(porter.Agent, where);
        sim.Entities.GiveTo(porter.Agent, game.Artefact);
        var guard = game.AddGuard("Sentry", new Int3(20, 1, 9), Sentry);

        bool turns = false;
        for (int i = 0; i < 20 * Second && !porter.Captured; i++)
        {
            // Nobody gives any orders: everybody of the party just passes.
            if (sim.Mode == TimeMode.TurnBased && sim.ActiveAgent is { } active && game.CharacterOf(active) != null) sim.EndTurn();
            turns |= sim.Mode == TimeMode.TurnBased;
            game.Step();
        }

        Assert.True(turns);
        Assert.True(porter.Captured);
        Assert.False(game.Over); // two are still free
        Assert.Equal(HeistLevel.Pens[Porter], porter.Agent.Cell);
        Assert.NotEqual(Factions.Player, porter.Agent.Team);
        Assert.Null(game.Carrier);
        Assert.Equal(EntityPlacement.Cells, game.Artefact.Placement);
        Assert.Equal(where, game.Artefact.Cell);
        Assert.Null(game.Npcs.BrainOf(guard)!.Threat);
        Assert.Null(game.Npcs.BrainOf(guard)!.PerceptOf(porter.Agent));

        // The game goes on without them: rounds pass, real time comes back, and they stay put.
        for (int i = 0; i < 20 * Second && sim.Mode == TimeMode.TurnBased; i++)
        {
            if (sim.ActiveAgent is { } active && game.CharacterOf(active) is { Captured: false }) sim.EndTurn();
            game.Step();
        }
        Assert.Equal(TimeMode.RealTime, sim.Mode);
        Assert.False(sim.OrderInteract(porter.Agent, game.Artefact, VerbNames.Take));
        Assert.Equal(HeistLevel.Pens[Porter], porter.Agent.Cell);
    }

    [Fact]
    public void TheHeistEndsAtDawn()
    {
        var game = new HeistGame(new HeistOptions { TimeLimit = 3 });
        for (int i = 0; i < 4 * Second; i++) game.Step();
        Assert.True(game.Over);
        Assert.Equal(new HeistSummary(false, 0, 0, 3, 0, 0, 0, false, -1), game.Summary);
    }

    // ---- the bots ----

    [Fact]
    public void TheStealthBotWinsWithoutBeingDetected()
    {
        var game = new HeistGame();
        bool turns = false;
        output.WriteLine(Play(game, HeistBot.Stealth(), 200 * Second, g => turns |= g.Sim.Mode == TimeMode.TurnBased));

        Assert.True(game.Over);
        var s = game.Summary!.Value;
        Assert.True(s.ArtefactSecured);
        Assert.Equal(3, s.Escaped);
        Assert.Equal(0, s.Caught);
        Assert.Equal(0, s.Detections);
        Assert.Equal(0, game.Alarms);
        Assert.False(turns);
        Assert.False(s.Lockdown);
        Assert.True(s.Seconds < 120, $"took {s.Seconds:0} s");
        Assert.True(s.Score > 1000);

        // It did it the careful way: lights out, the key and not a pick, and a coin for the guard.
        Assert.False(game.CircuitOn(HeistLevel.HallCircuit));
        Assert.False(game.CircuitOn(HeistLevel.VaultCircuit));
        Assert.Equal(game.Party[Lookout].Agent.Id, game.Sim.Entities.CarrierOf(game.Find(HeistLevel.VaultKey)));
        Assert.Same(game.Party[Porter], game.Carrier);
        Assert.Contains(game.Sim.Entities.All, e => e.Def.Name == HeistLevel.CoinDef && e.Placement == EntityPlacement.Cells);
        Assert.DoesNotContain(game.Events, e => e.Kind is HeistEventKind.Detection or HeistEventKind.Caught or HeistEventKind.TurnsBegan);
    }

    [Fact]
    public void TheClumsyBotIsDetectedAndTheGameGoesTurnBased()
    {
        var game = new HeistGame();
        var modes = new List<TimeMode> { TimeMode.RealTime };
        int partyTurns = 0, guardTurns = 0;
        game.Sim.TurnStarted += a => _ = game.CharacterOf(a) != null ? partyTurns++ : guardTurns++;
        output.WriteLine(Play(game, HeistBot.Clumsy(), 200 * Second, g =>
        {
            if (g.Sim.Mode != modes[^1]) modes.Add(g.Sim.Mode);
        }));

        Assert.True(game.Detections > 0);
        Assert.True(game.Alarms > 0);
        Assert.Contains(TimeMode.TurnBased, modes);
        Assert.True(partyTurns > 3 && guardTurns > 3, $"{partyTurns} party turns, {guardTurns} guard turns");
        Assert.Contains(game.Events, e => e.Kind == HeistEventKind.NoiseHeard && e.What == "Sneak");

        // It ends one way or the other: caught, or out of sight long enough for real time to come back.
        bool cameBack = modes.Count >= 3;
        Assert.True(game.Over);
        var s = game.Summary!.Value;
        Assert.True(s.Caught > 0 || cameBack);
        Assert.Equal(TimeMode.RealTime, game.Sim.Mode);
        Assert.Equal(3, s.Caught + s.Escaped);
        Assert.True(s.Score < 1000);
        foreach (var who in game.Party.Where(c => c.Captured))
            Assert.Equal(HeistLevel.Pens[who.Index], who.Agent.Cell);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoRunsAreTheSame(bool clumsy)
    {
        byte[] Run()
        {
            var game = new HeistGame();
            var bot = clumsy ? HeistBot.Clumsy() : HeistBot.Stealth();
            for (int t = 0; t < 30 * Second && !game.Over; t++)
            {
                bot.Act(game);
                game.Step();
            }
            return Saved(game);
        }

        Assert.Equal(Run(), Run());
    }

    /// <summary>
    /// N ticks, save, load, M ticks is the same as N + M ticks, for the game's own state too.
    /// The bot is the player and goes on from where it was; everything else comes out of the file.
    /// </summary>
    [Theory]
    [InlineData(false, 1, 300)] // before anything happened
    [InlineData(false, 1290, 900)] // a switch flipped, somebody on the stairs, somebody at the desk
    [InlineData(false, 4250, 700)] // a coin in the air
    [InlineData(true, 600, 600)] // a lock half picked, a guard coming to look
    [InlineData(true, 760, 900)] // turn-based, just after the alarm
    [InlineData(true, 1500, 1000)] // turn-based, one caught
    public void LoadingASaveMidHeistContinuesExactly(bool clumsy, int before, int after)
    {
        HeistBot Bot() => clumsy ? HeistBot.Clumsy() : HeistBot.Stealth();
        static void Run(ref HeistGame game, HeistBot bot, int ticks)
        {
            for (int t = 0; t < ticks; t++)
            {
                bot.Act(game);
                game.Step();
            }
        }

        var straight = new HeistGame();
        Run(ref straight, Bot(), before + after);

        var first = new HeistGame();
        var bot = Bot();
        Run(ref first, bot, before);
        var resumed = HeistGame.Load(new MemoryStream(Saved(first)));
        Assert.Equal(Saved(first), Saved(resumed));
        Run(ref resumed, bot, after);

        Assert.Equal(straight.Seconds, resumed.Seconds);
        Assert.Equal(straight.Alert, resumed.Alert);
        Assert.Equal(straight.Sim.Mode, resumed.Sim.Mode);
        Assert.Equal(straight.Detections, resumed.Detections);
        Assert.Equal(straight.Summary, resumed.Summary);
        Assert.Equal(straight.Party.Select(c => (c.Captured, c.Sneaking, c.Agent.Cell)), resumed.Party.Select(c => (c.Captured, c.Sneaking, c.Agent.Cell)));
        Assert.Equal(Saved(straight), Saved(resumed));
    }
}
