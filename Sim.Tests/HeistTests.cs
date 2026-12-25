using Heist;
using Sim;
using Sim.Ai;
using Sim.Rules;
using Sim.Scenarios;

namespace Sim.Tests;

/// <summary>The museum heist: its level, its rules one by one, and whole evenings played by bots.</summary>
public class HeistTests
{
    private static HeistGame Empty() => new(new HeistOptions { Guards = false });

    private static CrewMember Wren(HeistGame g) => g.Crew[0];
    private static CrewMember Bram(HeistGame g) => g.Crew[1];
    private static CrewMember Odile(HeistGame g) => g.Crew[2];

    private static void Run(HeistGame game, double seconds)
    {
        for (int i = 0; i < seconds * 60; i++) game.Step();
    }

    private static bool RunUntil(HeistGame game, Func<bool> done, double seconds = 60)
    {
        for (int i = 0; i < seconds * 60 && !done(); i++) game.Step();
        return done();
    }

    private static void Put(HeistGame game, CrewMember who, int x, int y, int z) => game.Sim.Teleport(who.Agent, new Int3(x, y, z));

    /// <summary>Ends the turn of whoever of the crew has it.</summary>
    private static void PassCrewTurn(HeistGame game)
    {
        if (game.Sim.Mode == TimeMode.TurnBased && game.MemberOf(game.Sim.ActiveAgent) != null && !game.Sim.ActionInProgress) game.Sim.EndTurn();
    }

    /// <summary>Has somebody caught for good: always back into the arms of the guard on the ground floor.</summary>
    private static void Catch(HeistGame game, CrewMember who)
    {
        for (int i = 0; i < 60 * 400 && !who.Caught; i++)
        {
            PassCrewTurn(game);
            var guard = game.Guards.First();
            if (i % 120 == 0) Put(game, who, guard.Cell.X + 1, 1, guard.Cell.Z);
            game.Step();
        }
        Assert.True(who.Caught);
    }

    /// <summary>Does something the way a click does it, and waits until it is done.</summary>
    private static void Do(HeistGame game, CrewMember who, string thing, string verb)
    {
        var action = game.ActionsFor(who, game.World.Entities.Outermost(game.Find(thing))).FirstOrDefault(a => a.Verb == verb && (a.Target == game.Find(thing) || verb != VerbNames.Take));
        Assert.True(action != null, $"{who.Name} is not offered to {verb} the {thing}");
        Assert.True(action.Possible, action.WhyNot);
        Assert.True(game.Order(who, action), $"{who.Name} cannot {verb} the {thing}");
        Assert.True(RunUntil(game, () => who.Agent is { Moving: false, InteractTarget: null }), $"{who.Name} never got to {verb} the {thing}");
    }

    private static HeistGame Play(HeistBot bot, ulong seed = 7, int maxTicks = 60 * 60 * 20)
    {
        var game = new HeistGame(new HeistOptions { Seed = seed });
        for (int i = 0; i < maxTicks && !game.Over; i++)
        {
            bot.Act(game);
            game.Step();
        }
        Assert.True(game.Over, $"the evening never ended; the bot is at {string.Join(",", bot.Progress)}");
        return game;
    }

    private static byte[] Saved(HeistGame game)
    {
        using var memory = new MemoryStream();
        game.Save(memory);
        return memory.ToArray();
    }

    // ---- whole evenings ----

    [Theory]
    [InlineData(1ul)]
    [InlineData(5ul)]
    [InlineData(20ul)]
    public void AQuietEveningIsWonUnseen(ulong seed)
    {
        var result = Play(HeistBot.Quiet(), seed).Result!;
        Assert.True(result.Won, result.ToString());
        Assert.Equal(["Comet Crown"], result.Loot);
        Assert.Equal(3, result.Escaped.Count);
        Assert.Equal((0, 0), (result.Sightings, result.Stage));
    }

    [Theory]
    [InlineData(1ul)]
    [InlineData(5ul)]
    [InlineData(23ul)]
    public void ACarelessNewcomerIsSeenAndStillWins(ulong seed)
    {
        var result = Play(HeistBot.Hasty(), seed).Result!;
        Assert.True(result.Won, result.ToString());
        Assert.InRange(result.Sightings, 1, 5);
        Assert.True(result.Score < Play(HeistBot.Quiet(), seed).Result!.Score);
    }

    [Theory]
    [InlineData(1ul)]
    [InlineData(7ul)]
    [InlineData(23ul)]
    public void WhoeverIgnoresTheGuardsIsCaught(ulong seed)
    {
        var game = Play(HeistBot.Reckless(), seed);
        var result = game.Result!;
        Assert.False(result.Won);
        Assert.Equal(3, result.Caught.Count);
        Assert.Equal(0, result.Score);
        Assert.True(result.Stage >= 2, result.ToString());
        Assert.Contains(game.Guards, g => HeistGame.TitleOf(g) == "Chief Dorn");
    }

    /// <summary>Being careful pays: over a few evenings whoever watches the guards makes far more than whoever just walks in and out.</summary>
    [Fact]
    public void WatchingTheGuardsPaysMoreThanHurrying()
    {
        int quiet = 0, hasty = 0;
        for (ulong seed = 1; seed <= 6; seed++)
        {
            quiet += Play(HeistBot.Quiet(), seed).Result!.Score;
            hasty += Play(HeistBot.Hasty(), seed).Result!.Score;
        }
        Assert.True(quiet > 1.5 * hasty, $"quiet {quiet}, hasty {hasty}");
    }

    [Fact]
    public void EverythingCanBeCarriedOffInOneEvening()
    {
        var game = Play(HeistBot.Everything(), seed: 5);
        Assert.True(game.Result!.Won, game.Result.ToString());
        Assert.Equal(4, game.Result.Loot.Count);
        Assert.Equal(3, game.Result.Escaped.Count);
        Assert.All(game.Story.Objectives.All, o => Assert.Equal(ObjectiveState.Done, o.State));
    }

    [Theory]
    [InlineData("quiet")]
    [InlineData("reckless")]
    public void TwoEveningsAlikeAreTheSameToTheLastByte(string kind)
    {
        HeistBot Bot() => kind == "quiet" ? HeistBot.Quiet() : HeistBot.Reckless();
        Assert.Equal(Saved(Play(Bot())), Saved(Play(Bot())));
    }

    [Fact]
    public void EveryEveningTheGuardsBeginElsewhereAndASaveKnowsItsEvening()
    {
        static (Int3, Int3) Starts(HeistGame g) => (g.Guards.First().Cell, g.Guards.Last().Cell);
        var games = Enumerable.Range(1, 40).Select(s => new HeistGame(new HeistOptions { Seed = (ulong)s })).ToList();
        Assert.True(games.Select(Starts).Distinct().Count() > 20);
        Assert.Equal(9, games.Select(g => Starts(g).Item1).Distinct().Count());
        Assert.Equal(Starts(games[11]), Starts(new HeistGame(new HeistOptions { Seed = 12 })));

        games[0].Load(new MemoryStream(Saved(games[11])));
        Assert.Equal(12ul, games[0].Seed);
        Assert.Equal(Starts(games[11]), Starts(games[0]));
    }

    // ---- saving ----

    /// <summary>Plays until something is the case, saves, and lets the game that was saved and one that loads it go on side by side.</summary>
    private static void SaveAndGoOn(HeistBot bot, Func<HeistGame, bool> when)
    {
        var game = new HeistGame();
        for (int i = 0; i < 60 * 600 && !when(game); i++)
        {
            Assert.False(game.Over, "the moment to save never came");
            bot.Act(game);
            game.Step();
        }
        Assert.True(when(game));
        byte[] save = Saved(game);
        var other = new HeistGame(new HeistOptions { Seed = 99 });
        Run(other, 3);
        other.Load(new MemoryStream(save));
        Assert.Equal(save, Saved(other));

        var twin = bot.Copy();
        for (int i = 0; i < 60 * 1000 && !game.Over; i++) // until dawn, if somebody waits in vain
        {
            bot.Act(game);
            game.Step();
            twin.Act(other);
            other.Step();
            if (i % 200 == 0) Assert.True(Saved(game).AsSpan().SequenceEqual(Saved(other)), $"apart after {i} ticks");
        }
        Assert.True(game.Over && other.Over);
        Assert.Equal(game.Result!.ToString(), other.Result!.ToString());
    }

    [Fact]
    public void ASaveInRealTimeGoesOnTheSame() => SaveAndGoOn(HeistBot.Quiet(), g => g.Seconds > 25);

    [Fact]
    public void ASaveWhilePickingALockGoesOnTheSame() =>
        SaveAndGoOn(HeistBot.Quiet(), g => Odile(g).Agent is { InteractVerb: HeistVerbs.BreakIn, Moving: false, InteractTarget: not null } && g.Sim.Tick % 60 == 30);

    [Fact]
    public void ASaveInTurnModeGoesOnTheSame() =>
        SaveAndGoOn(HeistBot.Hasty(), g => g.Sim.Mode == TimeMode.TurnBased && g.Sim.Round == 2);

    [Fact]
    public void ASaveWithSomebodyCaughtAndTheChiefInGoesOnTheSame() =>
        SaveAndGoOn(HeistBot.Reckless(), g => g.Crew.Any(c => c.Caught) && g.Guards.Count() == 3);

    /// <summary>
    /// Saves that players may still have: one taken in the second round of a chase, by the version named in the file name.
    /// If a change makes one unreadable on purpose, say so to whoever is playing and put a new file in its place.
    /// </summary>
    [Theory]
    [InlineData("heist-a6bbcf8.save")]
    [InlineData("heist-af21576.save")]
    public void ASaveOfAnEarlierVersionStillLoadsAndCanBeWon(string file)
    {
        var game = new HeistGame();
        using (var save = typeof(HeistTests).Assembly.GetManifestResourceStream(file)!) game.Load(save);
        Assert.Equal((TimeMode.TurnBased, 2, 1), (game.Sim.Mode, game.Sim.Round, game.Stage));
        Assert.Equal("Comet Crown", HeistGame.Label(Assert.Single(game.LootOf(Wren(game)))));
        Assert.Equal(3, game.Free.Count());

        // Wren runs for the van, the others wait there; then off.
        var bot = HeistBot.HomeAndAway();
        for (int i = 0; i < 60 * 600 && !game.Over; i++)
        {
            bot.Act(game);
            game.Step();
        }
        Assert.True(game.Over && game.Result!.Won, game.Result?.ToString() ?? "never ended");
    }

    /// <summary>
    /// As above, but later in the evening: somebody is caught, the chief is there and everybody else is being chased. In these
    /// versions the caught were put into a gap in the hedge; whoever loads one finds them taken out like anybody else.
    /// </summary>
    [Theory]
    [InlineData("heist-a6bbcf8-caught.save", 0, 7)]
    [InlineData("heist-af21576-caught.save", 0, 6)]
    [InlineData("heist-17cb0d1-caught.save", 1, 4)]
    public void ASaveOfAnEarlierVersionWithSomebodyCaughtStillLoadsAndGoesOn(string file, int caught, int round)
    {
        var game = new HeistGame();
        using (var save = typeof(HeistTests).Assembly.GetManifestResourceStream(file)!) game.Load(save);
        Assert.Equal((TimeMode.TurnBased, round, 2), (game.Sim.Mode, game.Sim.Round, game.Stage));
        Assert.Equal([game.Crew[caught]], game.Crew.Where(c => c.Caught));
        Assert.True(game.Crew[caught].Agent is { TakenOut: true, CanWork: true, Team: Factions.Player });
        Assert.DoesNotContain(game.Crew[caught].Agent, game.Sim.TurnOrder);
        Assert.Equal(3, game.Guards.Count());
        byte[] before = Saved(game);
        var again = new HeistGame();
        again.Load(new MemoryStream(before));
        Assert.Equal(before, Saved(again));

        var bot = HeistBot.Reckless();
        for (int i = 0; i < 60 * 600 && !game.Over; i++)
        {
            bot.Act(game);
            game.Step();
        }
        Assert.True(game.Over);
        Assert.False(game.Result!.Won);
    }

    [Fact]
    public void ABrokenSaveChangesNothing()
    {
        var game = new HeistGame();
        Run(game, 5);
        byte[] before = Saved(game);
        Assert.ThrowsAny<IOException>(() => game.Load(new MemoryStream(before[..(before.Length / 2)])));
        Assert.Equal(before, Saved(game));
    }

    /// <summary>Whatever is wrong with a file, the scene only has to expect one kind of trouble.</summary>
    [Fact]
    public void EveryKindOfBrokenSaveIsRefusedInTheSameWay()
    {
        var game = new HeistGame();
        Run(game, 5);
        byte[] before = Saved(game);
        using var raw = new MemoryStream();
        using (var gz = new System.IO.Compression.GZipStream(new MemoryStream(before), System.IO.Compression.CompressionMode.Decompress)) gz.CopyTo(raw);
        MemoryStream Damaged(int at, params byte[] with)
        {
            byte[] bytes = raw.ToArray();
            with.CopyTo(bytes, at);
            var packed = new MemoryStream();
            using (var gz = new System.IO.Compression.GZipStream(packed, System.IO.Compression.CompressionMode.Compress, leaveOpen: true)) gz.Write(bytes);
            packed.Position = 0;
            return packed;
        }
        // The length of the first name, and the count of names before it.
        Assert.IsType<FormatException>(Assert.Throws<InvalidDataException>(() => game.Load(Damaged(12, 255, 255, 255, 255, 255))).InnerException);
        Assert.IsType<OverflowException>(Assert.Throws<InvalidDataException>(() => game.Load(Damaged(8, 255, 255, 255, 255))).InnerException);
        Assert.Equal(before, Saved(game));

        // Everything fits together, only the crown is called something else: nobody could ever carry it off.
        byte[] named = [4, .. "name"u8, (byte)EntityValueKind.Text, 5, .. "crown"u8];
        int at = raw.ToArray().AsSpan().IndexOf(named);
        Assert.True(at > 0);
        Assert.IsType<KeyNotFoundException>(Assert.Throws<InvalidDataException>(() => game.Load(Damaged(at + named.Length - 1, (byte)'m'))).InnerException);
        Assert.Equal(before, Saved(game));

        // The part with the agents is not known by its name, so nobody is there.
        at = raw.ToArray().AsSpan().IndexOf("simulation.agents"u8);
        Assert.True(at > 0);
        Assert.IsType<KeyNotFoundException>(Assert.Throws<InvalidDataException>(() => game.Load(Damaged(at, (byte)'t'))).InnerException);
        Assert.Equal(before, Saved(game));

        // Read without complaint, but somebody who listens fails: then the old game is put back.
        using var other = new MemoryStream();
        new HeistGame(new HeistOptions { Seed = 3 }).Save(other);
        other.Position = 0;
        bool fail = true;
        game.World.Loaded += () =>
        {
            if (!fail) return;
            fail = false;
            throw new InvalidOperationException("cannot follow");
        };
        Assert.IsType<AggregateException>(Assert.Throws<InvalidDataException>(() => game.Load(other)).InnerException);
        Assert.Equal(before, Saved(game));
        Run(game, 1);
    }

    // ---- the level ----

    [Fact]
    public void EveryRoomAndEveryPrizeCanBeReached()
    {
        var game = Empty();
        foreach (var door in game.World.Entities.All.Where(e => e.Def.PassableWhenOpen).ToArray())
        {
            door.Set(StateKeys.Locked, false);
            door.Set(StateKeys.Open, true);
        }
        var start = Wren(game).Agent.Cell;
        foreach (string name in new[] { "strongroom_key", "crown", "opal", "idol", "bust", "fuse_box", "hall_switch", "strongroom_switch", "office_switch", "archive_switch" })
        {
            var spots = game.Sim.InteractionSpots(game.World.Entities.Outermost(game.Find(name)));
            Assert.True(spots.Any(s => Nav.IsStandable(game.World, s) && Nav.FindPath(game.World, start, s) != null), $"nobody gets to the {name}");
        }
        foreach (string route in new[] { "ground_rounds", "upper_rounds", "chief_rounds" })
            Assert.All(game.World.Routes[route].Points, p => Assert.NotNull(Nav.FindPath(game.World, start, p.Cell)));
    }

    [Fact]
    public void WithoutAKeyOrToolsNobodyGetsIn()
    {
        var game = Empty();
        Assert.False(game.Sim.OrderMove(Wren(game).Agent, new Int3(24, 1, 14)));
        foreach (string door in new[] { "front_door", "service_door", "garden_door", "stair_door" })
        {
            Assert.True(game.Find(door).IsLocked);
            Assert.DoesNotContain(game.ActionsFor(Wren(game), game.Find(door)), a => a.Possible);
            Assert.Contains(game.ActionsFor(Bram(game), game.Find(door)), a => a is { Possible: true, Verb: HeistVerbs.BreakIn });
            Assert.Contains(game.ActionsFor(Odile(game), game.Find(door)), a => a is { Possible: true, Verb: HeistVerbs.BreakIn });
        }
        Assert.All(game.Crew, c => Assert.DoesNotContain(game.ActionsFor(c, game.Find("strongroom_door")), a => a.Possible));
    }

    [Theory]
    [InlineData("front_door")]
    [InlineData("service_door")]
    [InlineData("garden_door")]
    [InlineData("stair_door")]
    public void EveryWayInCanBePickedAndLeadsInside(string door)
    {
        var game = Empty();
        Do(game, Odile(game), door, HeistVerbs.BreakIn);
        Assert.True(game.Sim.OrderMove(Odile(game).Agent, new Int3(24, 1, 14)));
        Assert.True(RunUntil(game, () => game.Story.Objectives["get_in"].State == ObjectiveState.Done));
    }

    // ---- skills, locks and loot ----

    [Fact]
    public void PickingIsSlowAndQuietForcingIsQuickAndLoud()
    {
        (double Loudest, double Seconds, WorkCost Cost) Open(int who)
        {
            var game = Empty();
            double loudest = 0;
            game.Sim.NoiseEmitted += n => { if (n.Kind != NoiseKind.Footstep) loudest = Math.Max(loudest, n.Loudness); };
            Put(game, game.Crew[who], 9, 1, 12);
            double before = game.Seconds;
            var cost = game.ActionsFor(game.Crew[who], game.Find("service_door")).Single().Cost;
            Do(game, game.Crew[who], "service_door", HeistVerbs.BreakIn);
            Assert.False(game.Find("service_door").IsLocked);
            Assert.Equal(who == 1, game.Find("service_door").Get(HeistKeys.Broken).AsBool);
            return (loudest, game.Seconds - before, cost);
        }
        var picked = Open(2);
        var forced = Open(1);
        Assert.Equal(HeistGame.PickLoudness, picked.Loudest);
        Assert.Equal(HeistGame.BangLoudness, forced.Loudest);
        Assert.True(picked.Seconds > 2 * forced.Seconds);
        // One verb, and what it costs whom is known before the order.
        Assert.Equal((new WorkCost(4, 6), new WorkCost(1.2, 4)), (picked.Cost, forced.Cost));
    }

    /// <summary>What somebody may not do is refused by the engine, whoever gives the order, and in the game's words where there are any.</summary>
    [Fact]
    public void WhoeverHasNotLearntItIsRefusedWithTheReason()
    {
        var game = Empty();
        string? Why(CrewMember who, string thing, string verb)
        {
            var refused = game.Sim.OrderInteract(who.Agent, game.Find(thing), verb);
            Assert.False(refused);
            return refused.Why.Text;
        }
        Assert.Null(Why(Wren(game), "service_door", HeistVerbs.BreakIn));
        Assert.Equal("locked: Odile can pick it, Bram can break it", Why(Wren(game), "service_door", VerbNames.Open));
        Assert.Equal("locked, and too strong to break: find the key", Why(Bram(game), "strongroom_door", VerbNames.Open));
        Assert.Equal("that is a job for Odile", Why(Bram(game), "fuse_box", HeistVerbs.Wire));
        Assert.Equal("too heavy for Odile: 16 kg, Bram can", Why(Odile(game), "bust", VerbNames.Take));
        Assert.Equal("not without the Comet Crown", Why(Wren(game), "van", HeistVerbs.DriveOff));
        // Not up for discussion, so not in the menu.
        Assert.Equal([VerbNames.Open], game.ActionsFor(Wren(game), game.Find("service_door")).Select(a => a.Verb));
        Assert.Equal([HeistVerbs.BreakIn], game.ActionsFor(Odile(game), game.Find("service_door")).Select(a => a.Verb));
    }

    /// <summary>Whose doing an open door is does not depend on who happens to stand beside it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ItIsKnownWhoOpenedADoor(bool guardOpens)
    {
        var game = new HeistGame();
        var guard = game.Guards.First();
        var door = game.Find("workshop_door");
        game.Npcs.BrainOf(guard)!.Enabled = false;
        var spots = game.Sim.InteractionSpots(door);
        var (near, far) = guardOpens ? (Wren(game).Agent, guard) : (guard, Wren(game).Agent);
        game.Sim.Teleport(near, door.Cell);
        game.Sim.Teleport(far, spots.First(c => c != door.Cell && c.Y == door.Cell.Y));
        Assert.Equal(InteractResult.Done, game.Sim.Interact(far, door, VerbNames.Open));
        Assert.Equal(guardOpens, door.Get("guarded").AsBool);
    }

    /// <summary>
    /// Up to 17cb0d1 picking and breaking were verbs of their own; whoever was at it when the game was saved finishes it, in the
    /// time it took then. (The saves of a6bbcf8 do not say how long that is.)
    /// </summary>
    [Theory]
    [InlineData("heist-17cb0d1-picking.save", 2, 140)]
    [InlineData("heist-a6bbcf8-picking.save", 2, 140)]
    [InlineData("heist-a6bbcf8-forcing.save", 1, 42)]
    public void ALockBeingOpenedInAnEarlierVersionIsOpenedInItsTime(string file, int who, int ticksLeft)
    {
        var game = new HeistGame();
        using (var save = typeof(HeistTests).Assembly.GetManifestResourceStream(file)!) game.Load(save);
        var door = game.Find("service_door");
        Assert.Equal(who == 2, game.IsPicking(game.Crew[who]));
        int ticks = 0;
        for (; door.IsLocked && ticks < 600; ticks++) game.Step();
        Assert.InRange(ticks, ticksLeft - 1, ticksLeft + 1);
        Assert.Equal(who == 1, door.Get(HeistKeys.Broken).AsBool);
        if (who == 2) Assert.Contains(game.ActionsFor(Wren(game), door), a => a is { Verb: VerbNames.Open, Possible: true });
    }

    /// <summary>Two at one lock: when it gives way to one of them, the other stops at once, and is not heard any longer.</summary>
    [Fact]
    public void NobodyGoesOnPickingALockThatIsOpen()
    {
        var game = Empty();
        var (odile, bram, door) = (Odile(game), Bram(game), game.Find("service_door"));
        Put(game, odile, 9, 1, 12);
        Put(game, bram, 9, 1, 11);
        Assert.True(game.Sim.OrderInteract(odile.Agent, door, HeistVerbs.BreakIn));
        Assert.True(RunUntil(game, () => game.IsPicking(odile)));
        Assert.True(game.Sim.OrderInteract(bram.Agent, door, HeistVerbs.BreakIn));
        Assert.True(RunUntil(game, () => !door.IsLocked, 3));
        Assert.True(door.Get(HeistKeys.Broken).AsBool && !game.IsPicking(odile) && odile.Agent.InteractTarget == null);
        int scratches = 0;
        game.Sim.NoiseEmitted += n => { if (n.Loudness == HeistGame.PickLoudness) scratches++; };
        Run(game, 5);
        Assert.Equal(0, scratches);
    }

    [Fact]
    public void OnlyBramCarriesTheBust()
    {
        var game = Empty();
        var plinth = game.Find("bust_plinth");
        Assert.Contains("too heavy", Assert.Single(game.ActionsFor(Wren(game), plinth)).WhyNot);
        Assert.Contains("too heavy", Assert.Single(game.ActionsFor(Odile(game), plinth)).WhyNot);
        Put(game, Bram(game), 34, 1, 22);
        Do(game, Bram(game), "bust", VerbNames.Take);
        Assert.Contains(game.Find("bust"), game.LootOf(Bram(game)));
        Assert.Equal("", plinth.Get(HeistKeys.Shows).AsText);
    }

    [Fact]
    public void WhoeverCarriesTheBustIsHeardFarther()
    {
        var game = Empty();
        var bram = Bram(game);
        double before = bram.Agent.FootstepLoudness;
        Put(game, bram, 34, 1, 22);
        game.SetSneaking(bram, true);
        double sneaking = bram.Agent.FootstepLoudness;
        Do(game, bram, "bust", VerbNames.Take);
        Run(game, 0.1);
        Assert.Equal(sneaking * HeistGame.HeavyTread, bram.Agent.FootstepLoudness, 6);
        game.SetSneaking(bram, false);
        Assert.Equal(before * HeistGame.HeavyTread, bram.Agent.FootstepLoudness, 6);
        // In the van it weighs on nobody.
        Put(game, bram, 12, 1, 6);
        Run(game, 0.1);
        game.Sim.OrderMove(bram.Agent, new Int3(8, 1, 5));
        Assert.True(RunUntil(game, () => game.Aboard(game.Find("bust"))));
        Run(game, 0.1);
        Assert.Equal(before, bram.Agent.FootstepLoudness, 6);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheCrownRingsUnlessThePowerIsCut(bool power)
    {
        var game = Empty();
        double loudest = 0;
        game.Sim.NoiseEmitted += n => loudest = Math.Max(loudest, n.Loudness);
        Put(game, Odile(game), 16, 1, 13);
        if (!power) Do(game, Odile(game), "fuse_box", HeistVerbs.Wire);
        Put(game, Odile(game), 14, 4, 21);
        Do(game, Odile(game), "crown_case", HeistVerbs.BreakIn);
        double before = game.Alarm;
        Do(game, Odile(game), "crown", VerbNames.Take);
        Assert.Equal(power, loudest >= HeistGame.BellLoudness);
        Assert.Equal(power, game.Alarm > before + 10);
        Assert.Equal(ObjectiveState.Done, game.Story.Objectives["get_crown"].State);
    }

    /// <summary>Taken in the dark, dropped by whoever is caught with it, and picked up again when the light is back: the wire is on the case.</summary>
    [Fact]
    public void TheBellRingsForTheCaseAndNotForACrownOnTheFloor()
    {
        var game = new HeistGame();
        double loudest = 0;
        var odile = Odile(game);
        game.Find("fuse_box").Set(StateKeys.On, false);
        Put(game, odile, 14, 4, 21);
        Do(game, odile, "crown_case", HeistVerbs.BreakIn);
        Do(game, odile, "crown", VerbNames.Take);
        Catch(game, odile);
        Assert.Equal(EntityPlacement.Cells, game.Find("crown").Placement);
        Assert.True(RunUntil(game, () =>
        {
            PassCrewTurn(game);
            return game.Find("fuse_box").IsOn && game.Sim.Mode == TimeMode.RealTime;
        }, 300), "no guard put the fuses back in");

        game.Sim.NoiseEmitted += n => loudest = Math.Max(loudest, n.Loudness);
        var at = game.Find("crown").Cell;
        Put(game, Bram(game), at.X, at.Y, at.Z);
        Do(game, Bram(game), "crown", VerbNames.Take);
        Assert.Contains(game.Find("crown"), game.LootOf(Bram(game)));
        Assert.True(loudest < HeistGame.BellLoudness, "the bell in the strongroom rings");
    }

    [Fact]
    public void LootGoesIntoTheVanAndTheVanWaitsForTheCrown()
    {
        var game = Empty();
        var van = game.Find("van");
        Assert.False(Assert.Single(game.ActionsFor(Wren(game), van)).Possible);
        Assert.True(game.World.Entities.GiveTo(Wren(game).Agent, game.Find("opal")));
        Put(game, Wren(game), 12, 1, 6);
        Run(game, 0.1);
        game.Sim.OrderMove(Wren(game).Agent, new Int3(7, 1, 5));
        Assert.True(RunUntil(game, () => game.Aboard(game.Find("opal"))));
        Assert.Equal(ObjectiveState.Done, game.Story.Objectives["opal"].State);
        Assert.False(game.Over);

        // With the crown one may go; whoever is not there stays behind.
        Put(game, Odile(game), 12, 1, 20);
        Assert.True(game.World.Entities.PutInto(van, game.Find("crown")));
        Assert.Contains("Odile", Assert.Single(game.ActionsFor(Wren(game), van)).Note);
        Do(game, Wren(game), "van", HeistVerbs.DriveOff);
        Assert.True(game.Result!.Won);
        Assert.Equal(["Wren", "Bram"], game.Result.Escaped);
        Assert.Equal(2, game.Result.Loot.Count);
    }

    /// <summary>The carrier was caught beside the van, or one step short of it: whoever picks it up need not walk out and in again.</summary>
    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    public void ACrownPickedUpBesideTheVanGoesIn(int x)
    {
        var game = Empty();
        Assert.True(game.World.Entities.PlaceInCells(game.Find("crown"), new Int3(x, 1, 5)));
        Do(game, Wren(game), "crown", VerbNames.Take);
        Run(game, 0.1);
        Assert.True(game.AtVan(Wren(game)));
        Assert.True(game.Aboard(game.Find("crown")));
        Assert.Equal(ObjectiveState.Done, game.Story.Objectives["get_out"].State);
        Do(game, Wren(game), "van", HeistVerbs.DriveOff);
        Run(game, 0.1);
        Assert.True(game.Result is { Won: true }, "drive off did nothing");
    }

    // ---- light, noise and guards ----

    [Fact]
    public void SwitchesAndFusesMakeItDark()
    {
        var game = Empty();
        Put(game, Wren(game), 27, 1, 14);
        Assert.False(game.Hidden(Wren(game)));
        Do(game, Wren(game), "hall_switch", VerbNames.Toggle);
        Assert.True(game.Hidden(Wren(game)));
        Do(game, Wren(game), "hall_switch", VerbNames.Toggle);
        Assert.False(game.Hidden(Wren(game)));
        Put(game, Odile(game), 16, 1, 13);
        Do(game, Odile(game), "fuse_box", HeistVerbs.Wire);
        Assert.True(game.Hidden(Wren(game)));
        Assert.Equal(1, game.Stage); // that does not go unnoticed
        Do(game, Odile(game), "fuse_box", HeistVerbs.Wire);
        Assert.False(game.Hidden(Wren(game)));
    }

    [Fact]
    public void AGuardPutsTheFusesBackIn()
    {
        var game = new HeistGame();
        game.Find("fuse_box").Set(StateKeys.On, false);
        Assert.True(RunUntil(game, () => game.Find("fuse_box").IsOn, 90));
        Assert.True(game.Alarm > 0 || game.Stage > 0);
    }

    [Fact]
    public void AGuardShutsADoorLeftOpenAndWorries()
    {
        var game = new HeistGame();
        var door = game.Find("garden_door");
        door.Set(StateKeys.Locked, false);
        Put(game, Wren(game), 14, 1, 27);
        Do(game, Wren(game), "garden_door", VerbNames.Open);
        Put(game, Wren(game), 7, 1, 5);
        Assert.True(RunUntil(game, () => !door.IsOpen, 60));
        Assert.True(game.Alarm > 0);
    }

    /// <summary>What the words beside the mouse say about every door is true.</summary>
    [Theory]
    [InlineData("workshop_door", 21, 1, 14)]
    [InlineData("guard_door", 28, 1, 12)]
    [InlineData("office_door", 28, 4, 12)]
    [InlineData("archive_door", 21, 4, 12)]
    public void GuardsNoticeInsideDoorsLeftOpenToo(string door, int x, int y, int z)
    {
        var game = new HeistGame();
        Put(game, Wren(game), x, y, z);
        Do(game, Wren(game), door, VerbNames.Open);
        Assert.Contains("guards notice", game.ActionsFor(Wren(game), game.Find(door)).Single(a => a.Verb == VerbNames.Close).Note);
        Put(game, Wren(game), 7, 1, 5);
        Assert.True(RunUntil(game, () => !game.Find(door).IsOpen, 180), "nobody shut it");
        Assert.True(game.Alarm > 0);
    }

    [Fact]
    public void ACoinDrawsAGuardToWhereItLands()
    {
        var game = new HeistGame();
        var guard = game.Guards.First();
        Assert.True(RunUntil(game, () => game.World.Zones.Contains("guardroom", guard.Cell) && !guard.Moving, 120));
        var target = new Int3(30, 1, 12); // through the door the guard left open
        Put(game, Odile(game), 23, 1, 12);
        Assert.False(game.CanThrowTo(Odile(game), new Int3(15, 1, 12)), "through walls");
        Assert.True(game.OrderThrow(Odile(game), target));
        Assert.True(RunUntil(game, () => game.CoinsOf(Odile(game)).Count() == 1, 5));
        Assert.True(RunUntil(game, () => game.Npcs.BrainOf(guard)!.Alert == AlertLevel.Suspicious, 2));
        Put(game, Odile(game), 7, 1, 5);
        Assert.True(RunUntil(game, () => (guard.Cell - target) is var off && Math.Abs(off.X) + Math.Abs(off.Z) <= 3, 30), $"the guard is at {guard.Cell}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LightDecidesWhetherAGuardSeesSomebodyAcrossTheHall(bool lit)
    {
        var game = new HeistGame();
        var guard = game.Guards.First();
        game.Sim.Teleport(guard, new Int3(24, 1, 14)); // the first stop of the round, with a pause
        if (!lit)
            foreach (var lamp in game.World.Entities.All.Where(e => e.Get(HeistKeys.Circuit).AsText.Length > 0 && e.Def.Verb(VerbNames.Toggle) != null).ToArray()) lamp.Set(StateKeys.On, false);
        Put(game, Wren(game), 26, 1, 19); // the statue is not in between
        double most = 0;
        for (int i = 0; i < 90; i++) // the guard starts with a pause at the front of the hall
        {
            guard.Facing = 0;
            game.Step();
            most = Math.Max(most, game.Noticed(Wren(game)));
        }
        Assert.Equal(!lit, game.Hidden(Wren(game)));
        Assert.Equal(lit, most > 0);
    }

    /// <summary>Somebody who comes into view when their turn of the round is over gets one of their own before a guard can lay hands on them.</summary>
    [Fact]
    public void NobodyIsCaughtWithoutATurnToGetAway()
    {
        var game = new HeistGame();
        var guard = game.Guards.First();
        var brain = game.Npcs.BrainOf(guard)!;
        game.Sim.EnterTurnMode();
        Assert.True(RunUntil(game, () =>
        {
            if (game.Sim.ActiveAgent == Odile(game).Agent) return true;
            PassCrewTurn(game);
            return false;
        }));
        Put(game, Bram(game), guard.Cell.X + 1, 1, guard.Cell.Z);
        Assert.True(brain.Reveal(Bram(game).Agent, Bram(game).Agent.Cell));
        int round = game.Sim.Round;
        game.Sim.EndTurn();
        Assert.True(RunUntil(game, () => game.Sim.Round > round));
        Assert.True(game.Npcs.IsAdjacent(guard, Bram(game).Agent));
        Assert.Equal(1, game.SlipsLeft(Bram(game)));
        // He stays where he is all the same.
        Assert.True(RunUntil(game, () =>
        {
            PassCrewTurn(game);
            return game.Sim.Round > round + 1;
        }));
        Assert.Equal(0, game.SlipsLeft(Bram(game)));
    }

    [Fact]
    public void AGuardWhoHuntsIsFasterThanAnybody()
    {
        var game = new HeistGame();
        var guard = game.Guards.First();
        Assert.True(guard.MaxActionPoints < game.Crew.Min(c => c.Agent.MaxActionPoints));
        Put(game, Wren(game), guard.Cell.X + 2, 1, guard.Cell.Z);
        Assert.True(RunUntil(game, () => game.Npcs.BrainOf(guard)!.Alert == AlertLevel.Alert, 10));
        Assert.True(guard.MaxActionPoints > game.Crew.Max(c => c.Agent.MaxActionPoints));
        Put(game, Wren(game), 7, 1, 5);
        Assert.True(RunUntil(game, () =>
        {
            PassCrewTurn(game);
            return game.Npcs.BrainOf(guard)!.Alert != AlertLevel.Alert;
        }, 120));
        Assert.Equal(HeistGame.RoundsPoints, guard.MaxActionPoints);
    }

    [Fact]
    public void WrenSlipsFreeTwiceAndIsThenTakenAway()
    {
        var game = new HeistGame();
        var wren = Wren(game);
        var slips = new List<int>();
        Put(game, wren, 12, 1, 12); // at the van it would go into the van
        Assert.True(game.World.Entities.GiveTo(wren.Agent, game.Find("opal")));
        for (int i = 0; i < 60 * 300 && !wren.Caught; i++)
        {
            // Always back into the nearest guard's arms, without ending the turns of the others by hand.
            if (game.Sim.Mode == TimeMode.TurnBased && game.MemberOf(game.Sim.ActiveAgent) != null && !game.Sim.ActionInProgress) game.Sim.EndTurn();
            if (i % 120 == 0) Put(game, wren, game.Guards.First().Cell.X + 1, 1, game.Guards.First().Cell.Z);
            if (slips.Count == 0 || slips[^1] != game.SlipsLeft(wren)) slips.Add(game.SlipsLeft(wren));
            game.Step();
        }
        Assert.True(wren.Caught);
        Assert.True(wren.Agent.TakenOut);
        Assert.Empty(game.World.Entities.HeldBy(wren.Agent));
        Assert.Equal([2, 1, 0], slips);
        Assert.Equal(EntityPlacement.Cells, game.Find("opal").Placement); // for the others to pick up
        Assert.False(game.Over);
        Assert.Equal(2, game.Free.Count());
        Assert.Empty(game.ActionsFor(wren, game.Find("van")));
    }

    // ---- alarm and time ----

    [Fact]
    public void TheAlarmBringsTheChiefThenThePoliceThenTheEnd()
    {
        var game = new HeistGame();
        for (int i = 0; i < 4; i++) game.Story.Raise("theft", game.Guards.First());
        Run(game, 0.1);
        Assert.Equal(2, game.Stage);
        Assert.Equal(3, game.Guards.Count());
        Assert.False(game.PoliceComing);
        for (int i = 0; i < 2; i++) game.Story.Raise("theft", game.Guards.First());
        Run(game, 0.1);
        Assert.Equal(3, game.Stage);
        Assert.True(game.PoliceComing);
        Assert.InRange(game.SecondsLeft, 118, 120);
        Run(game, 121);
        Assert.False(game.Result!.Won);
        Assert.Contains("police", game.Result.Reason);
    }

    [Fact]
    public void TheAlarmFadesButTheStageStays()
    {
        var game = Empty();
        game.Story.Raise("theft", Wren(game).Agent);
        game.Story.Raise("theft", Wren(game).Agent);
        Run(game, 0.1);
        Assert.Equal(1, game.Stage);
        Run(game, 60);
        Assert.InRange(game.Alarm, 29, 31);
        Assert.Equal(1, game.Stage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AtDawnOnlyTheCrownInTheVanCounts(bool aboard)
    {
        var game = Empty();
        if (aboard) game.World.Entities.PutInto(game.Find("van"), game.Find("crown"));
        Run(game, 15 * 60 + 1);
        Assert.Equal(aboard, game.Result!.Won);
    }

    /// <summary>The crown in the van is no use with the whole crew still in the hall.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AtTheDeadlineSomebodyMustBeThereToDrive(bool there)
    {
        var game = Empty();
        game.World.Entities.PutInto(game.Find("van"), game.Find("crown"));
        for (int i = there ? 1 : 0; i < 3; i++) Put(game, game.Crew[i], 24, 1, 12 + i);
        for (int i = 0; i < 6; i++) game.Story.Raise("theft", Wren(game).Agent);
        Run(game, 125);
        Assert.Equal(there, game.Result!.Won);
        Assert.Equal(there ? ["Wren"] : [], game.Result.Escaped);
    }

    [Fact]
    public void TheClockShowsWhicheverEndComesFirst()
    {
        var game = Empty();
        Run(game, 14 * 60 + 30);
        for (int i = 0; i < 6; i++) game.Story.Raise("theft", Wren(game).Agent);
        Run(game, 0.1);
        Assert.True(game.PoliceComing);
        Assert.False(game.PoliceFirst);
        double left = game.SecondsLeft, now = game.Seconds;
        Assert.True(RunUntil(game, () => game.Over, 200));
        Assert.InRange(game.Seconds - now, left - 1, left + 1);
    }

    [Fact]
    public void TheDriverIsNotAmongThoseLeftBehind()
    {
        var game = Empty();
        game.World.Entities.PutInto(game.Find("van"), game.Find("crown"));
        string Note() => Assert.Single(game.ActionsFor(Wren(game), game.Find("van"))).Note;
        Put(game, Wren(game), 12, 1, 5);
        Assert.Equal("everybody is here", Note());
        Put(game, Bram(game), 12, 1, 20);
        Assert.Equal("LEAVES Bram BEHIND", Note());
    }

    /// <summary>Nobody else is coming: then everybody is back.</summary>
    [Fact]
    public void WhenTheLastOneMissingIsCaughtThoseInTheVanMayGo()
    {
        var game = new HeistGame();
        game.World.Entities.PutInto(game.Find("van"), game.Find("crown"));
        Assert.Equal(ObjectiveState.Active, game.Story.Objectives["get_out"].State);
        Catch(game, Bram(game));
        Run(game, 0.1);
        Assert.Equal(2, game.Free.Count(game.AtVan));
        Assert.Equal(ObjectiveState.Done, game.Story.Objectives["get_out"].State);
    }
}
