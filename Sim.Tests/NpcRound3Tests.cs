using Sim;
using Sim.Ai;

namespace Sim.Tests;

/// <summary>Reaction time, sightings, per-NPC parameters, gaits, control, stimuli, work and resets.</summary>
public class NpcRound3Tests
{
    private const double East = Math.PI / 2;  // facing +X
    private const double West = -Math.PI / 2; // facing -X

    private sealed class Scene
    {
        public required Simulation Sim;
        public required NpcDirector Npcs;
        public int Guards;
        public World World => Sim.World;

        public Agent Guard(string name, Int3 cell, NpcArchetype archetype, double facing = East) => Guard(name, cell, archetype, null, facing);

        public Agent Guard(string name, Int3 cell, NpcArchetype archetype, NpcParameters? parameters, double facing = East)
        {
            var a = Sim.Spawn(name, cell);
            a.Team = Guards;
            a.Facing = facing;
            Npcs.Add(a, archetype, parameters);
            return a;
        }

        public void Run(double seconds, Action? eachTick = null)
        {
            int ticks = (int)Math.Round(seconds / Simulation.TickSeconds);
            for (int i = 0; i < ticks; i++)
            {
                Sim.Step();
                eachTick?.Invoke();
            }
        }

        public bool RunUntil(Func<bool> done, double maxSeconds)
        {
            int ticks = (int)Math.Round(maxSeconds / Simulation.TickSeconds);
            for (int i = 0; i < ticks; i++)
            {
                if (done()) return true;
                Sim.Step();
            }
            return done();
        }
    }

    private static Scene Flat(int size = 40, ulong seed = 7)
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var scene = new Scene { Sim = sim, Npcs = sim.EnableNpcs(seed) };
        scene.Guards = sim.Factions.Define("guards");
        sim.Factions.Set(scene.Guards, Factions.Player, Relation.Hostile);
        return scene;
    }

    private static void WallX(World w, int x, int z0, int z1)
    {
        ushort brick = w.Materials.Id("brick");
        for (int y = 1; y <= 3; y++)
        for (int z = z0; z <= z1; z++)
            w.SetFace(new(x, y, z), Axis.X, brick);
    }

    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    /// <summary>Agents come back with the world; this only checks that they did.</summary>
    private static void RestoreAgents(Simulation from, Simulation to) =>
        Assert.Equal(from.Agents.Select(a => (a.Name, a.Cell, a.Team)), to.Agents.Select(a => (a.Name, a.Cell, a.Team)));

    private static string Where(Simulation sim) =>
        string.Join(";", sim.Agents.Select(a => FormattableString.Invariant($"{a.Id}:{a.X:R},{a.Y:R},{a.Z:R},{a.Facing:R},{a.Speed:R},{a.FootstepLoudness:R}")));

    private static NpcArchetype Hunter(double reaction, string name = "hunter") => new()
    {
        Name = name,
        ReactionSeconds = reaction,
        Behaviours = new Behaviour[] { new Idle(), new Pursue() },
    };

    // ---- reaction time ----

    [Theory]
    [InlineData(0.5, 30)]
    [InlineData(1.0, 60)]
    [InlineData(0.01, 1)]
    public void AnEnemyStandingNextToAGuardIsCaughtOnlyAfterTheReactionTime(double reaction, int atLeastTicks)
    {
        var s = Flat();
        var guard = s.Guard("guard", new(10, 1, 10), Hunter(reaction));
        s.Sim.Spawn("thief", new(11, 1, 10));
        long spotted = -1, caught = -1;
        s.Npcs.TargetSpotted += (_, _) => spotted = s.Sim.Tick;
        s.Npcs.Caught += (_, _) => { if (caught < 0) caught = s.Sim.Tick; };

        Assert.True(s.RunUntil(() => caught >= 0, 5));
        Assert.True(spotted >= 0);
        Assert.True(caught - spotted >= atLeastTicks, $"spotted at {spotted}, caught at {caught}");
        Assert.True(caught - spotted <= atLeastTicks + 2 * guard.Speed + 12, $"spotted at {spotted}, caught at {caught}");
        Assert.False(s.Npcs.BrainOf(guard)!.Reacting);
    }

    [Fact]
    public void WithNoReactionTimeAnEnemyIsCaughtInTheTickItIsSpotted()
    {
        var s = Flat();
        s.Guard("guard", new(10, 1, 10), Hunter(0));
        s.Sim.Spawn("thief", new(11, 1, 10));
        long spotted = -1, caught = -1;
        s.Npcs.TargetSpotted += (_, _) => spotted = s.Sim.Tick;
        s.Npcs.Caught += (_, _) => { if (caught < 0) caught = s.Sim.Tick; };
        Assert.True(s.RunUntil(() => caught >= 0, 5));
        Assert.Equal(spotted, caught);
    }

    [Fact]
    public void WhileReactingAGuardIsAlertButStaysWhereItIs()
    {
        var s = Flat();
        var guard = s.Guard("guard", new(10, 1, 10), Hunter(2));
        var thief = s.Sim.Spawn("thief", new(16, 1, 10));
        var brain = s.Npcs.BrainOf(guard)!;
        Assert.True(s.RunUntil(() => brain.Threat != null, 5));
        Assert.True(brain.Reacting);
        Assert.Equal(AlertLevel.Alert, brain.Alert);
        Assert.InRange(brain.Threat!.ReactionLeft, 1.8, 2.0);
        s.Run(1.5);
        Assert.True(brain.Reacting);
        Assert.Equal(new Int3(10, 1, 10), guard.Cell);
        Assert.False(guard.Moving);
        s.Run(1);
        Assert.False(brain.Reacting);
        Assert.True(guard.Moving || s.Npcs.IsAdjacent(guard, thief));
    }

    [Fact]
    public void InTurnBasedModeAnEnemySpottedOnAGuardsTurnIsNotCaughtOnThatTurn()
    {
        var s = Flat();
        var guard = s.Guard("guard", new(10, 1, 10), Hunter(0.5) with { Senses = new SenseConfig { AwarenessGain = 50 } });
        var thief = s.Sim.Spawn("thief", new(11, 1, 10));
        thief.Initiative = 1;
        var log = new List<string>();
        s.Sim.TurnStarted += a => log.Add($"turn {a.Name}");
        s.Npcs.TargetSpotted += (_, _) => log.Add("spotted");
        s.Npcs.Caught += (_, _) => log.Add("caught");
        s.Sim.EnterTurnMode();
        for (int round = 0; round < 3; round++)
        {
            Assert.Same(thief, s.Sim.ActiveAgent);
            s.Sim.EndTurn();
            Assert.True(s.RunUntil(() => s.Sim.ActiveAgent == thief && log[^1] == "turn thief", 5));
        }
        int spotted = log.IndexOf("spotted"), caught = log.IndexOf("caught");
        Assert.True(spotted >= 0 && caught > spotted, string.Join(", ", log));
        Assert.Contains("turn guard", log.GetRange(spotted, caught - spotted)); // a turn started in between
    }

    [Fact]
    public void AGuardToldOfAnEnemyTakesItsReactionTimeToo()
    {
        var s = Flat();
        var guard = s.Guard("guard", new(10, 1, 10), Hunter(1), facing: West);
        var thief = s.Sim.Spawn("thief", new(20, 1, 10));
        var brain = s.Npcs.BrainOf(guard)!;
        Assert.True(brain.Reveal(thief, thief.Cell));
        Assert.True(brain.Reacting);
        s.Run(0.8);
        Assert.False(guard.Moving);
        s.Run(0.6);
        Assert.True(guard.Moving);
        // Telling it again does not start the wait again.
        Assert.True(brain.Reveal(thief, thief.Cell));
        Assert.False(brain.Reacting);
    }

    // ---- told of, or seen ----

    private static (Scene, Agent Lookout, Agent Guard, Agent Thief) Barracks(bool populate = true)
    {
        // The lookout stands in the open; the second guard behind a wall with a doorway, facing away.
        var s = Flat();
        WallX(s.World, 15, 0, 39);
        for (int y = 1; y <= 2; y++) s.World.SetFace(new(15, y, 12), Axis.X, 0);
        var shouter = s.Npcs.Register(new NpcArchetype { Name = "lookout", ShoutLoudness = 25, Behaviours = new Behaviour[] { new Idle() } });
        var sleeper = s.Npcs.Register(new NpcArchetype { Name = "sleeper", ReactionSeconds = 0, Behaviours = new Behaviour[] { new Idle(), new Pursue() } });
        var lookout = s.Sim.Spawn("lookout", new(20, 1, 20));
        var guard = s.Sim.Spawn("guard", new(10, 1, 20));
        lookout.Team = guard.Team = s.Guards;
        lookout.Facing = East;
        guard.Facing = West;
        if (populate)
        {
            s.Npcs.Add(lookout, shouter);
            s.Npcs.Add(guard, sleeper);
        }
        var thief = s.Sim.Spawn("thief", new(24, 1, 20));
        thief.FootstepLoudness = 0;
        return (s, lookout, guard, thief);
    }

    [Fact]
    public void AGuardToldOfAnEnemyReportsTheFirstTimeItSeesThatEnemyItself()
    {
        var (s, lookout, guard, thief) = Barracks();
        var log = new List<string>();
        s.Npcs.TargetSpotted += (a, _) => log.Add($"{a.Name} spotted");
        s.Npcs.TargetSighted += (a, _, told) => log.Add($"{a.Name} sighted{(told ? " (told)" : "")}");
        var brain = s.Npcs.BrainOf(guard)!;

        Assert.True(s.RunUntil(() => brain.Threat != null, 5));
        Assert.Equal(new[] { "lookout spotted", "lookout sighted" }, log);
        var percept = brain.PerceptOf(thief)!;
        Assert.True(percept.Detected);
        Assert.False(percept.Visible);
        Assert.False(percept.Sighted);
        Assert.True(percept.KnownByReportOnly);
        Assert.True(s.Npcs.BrainOf(lookout)!.PerceptOf(thief)!.Sighted);

        // It goes to look, comes through the doorway and sees the thief: once, and never "spotted".
        Assert.True(s.RunUntil(() => percept.Sighted, 20));
        Assert.True(percept.Visible);
        Assert.False(percept.KnownByReportOnly);
        s.Run(3);
        Assert.Equal(new[] { "lookout spotted", "lookout sighted", "guard sighted (told)" }, log);
    }

    [Fact]
    public void ForgettingAnEnemyMakesTheNextSightingCountAgain()
    {
        var (s, _, guard, thief) = Barracks();
        int sightings = 0;
        s.Npcs.TargetSighted += (a, _, _) => { if (a == guard) sightings++; };
        var brain = s.Npcs.BrainOf(guard)!;
        s.Sim.Teleport(thief, new(5, 1, 20)); // in front of the guard, out of the lookout's sight
        Assert.True(s.RunUntil(() => sightings == 1, 5));
        brain.Forget(thief);
        Assert.True(s.RunUntil(() => sightings == 2, 5));
    }

    [Fact]
    public void RevealingAnEnemyThatIsInViewCountsAsSeeingIt()
    {
        var s = Flat();
        var guard = s.Guard("guard", new(10, 1, 10), new NpcArchetype { Senses = new SenseConfig { AwarenessGain = 0.01 }, Behaviours = new Behaviour[] { new Idle() } });
        var thief = s.Sim.Spawn("thief", new(14, 1, 10));
        var told = new List<bool>();
        s.Npcs.TargetSighted += (_, _, t) => told.Add(t);
        s.Run(0.5);
        var brain = s.Npcs.BrainOf(guard)!;
        Assert.True(brain.PerceptOf(thief) is { Visible: true, Detected: false });
        brain.Reveal(thief, thief.Cell);
        Assert.Equal(new[] { true }, told);
        Assert.True(brain.PerceptOf(thief)!.Sighted);
        s.Run(1);
        Assert.Single(told);
    }

    [Fact]
    public void WhetherAnEnemyWasSeenIsSaved()
    {
        var (a, _, guardA, thiefA) = Barracks();
        Assert.True(a.RunUntil(() => a.Npcs.BrainOf(guardA)!.Threat != null, 5));
        Assert.False(a.Npcs.BrainOf(guardA)!.PerceptOf(thiefA)!.Sighted);

        var (b, lookoutB, guardB, thiefB) = Barracks(populate: false);
        WorldSerializer.LoadInto(b.World, new MemoryStream(Saved(a.World)));
        Assert.False(b.Npcs.BrainOf(guardB)!.PerceptOf(thiefB)!.Sighted);
        Assert.True(b.Npcs.BrainOf(lookoutB)!.PerceptOf(thiefB)!.Sighted);
        Assert.Equal(Saved(a.World), Saved(b.World));
    }

    [Fact]
    public void ReactionTimeLeftIsSavedExactly()
    {
        (Scene, Agent) Game(bool populate)
        {
            var s = Flat();
            s.Npcs.Register(Hunter(2));
            var guard = s.Sim.Spawn("guard", new(10, 1, 10));
            guard.Team = s.Guards;
            guard.Facing = East;
            s.Sim.Spawn("thief", new(16, 1, 10));
            if (populate) s.Npcs.Add(guard, s.Npcs.ArchetypeNamed("hunter")!);
            return (s, guard);
        }
        var (a, guardA) = Game(true);
        Assert.True(a.RunUntil(() => a.Npcs.BrainOf(guardA)!.Reacting, 5));
        a.Run(0.3);
        double left = a.Npcs.BrainOf(guardA)!.Threat!.ReactionLeft;
        Assert.InRange(left, 0.1, 1.9);

        var (b, guardB) = Game(false);
        WorldSerializer.LoadInto(b.World, new MemoryStream(Saved(a.World)));
        Assert.Equal(left, b.Npcs.BrainOf(guardB)!.Threat!.ReactionLeft);
        Assert.Equal(Saved(a.World), Saved(b.World));
    }

    // ---- per-NPC parameters ----

    private static readonly NpcArchetype GuardKind = new()
    {
        Name = "guard",
        Behaviours = new Behaviour[] { new Idle(), new Patrol(), new Investigate(), new Pursue() },
    };

    private static Waypoint[] Square(int x, int z, int side) => new[]
    {
        new Waypoint(new(x, 1, z), 0.3), new Waypoint(new(x + side, 1, z)), new Waypoint(new(x + side, 1, z + side), 0.2, 0), new Waypoint(new(x, 1, z + side)),
    };

    private static Scene TwoGuards(bool populate)
    {
        var s = Flat();
        s.Npcs.Register(GuardKind);
        if (!populate) return s;
        s.Guard("north", new(4, 1, 4), GuardKind, new NpcParameters { Waypoints = Square(4, 4, 6) });
        s.Guard("south", new(20, 1, 24), GuardKind, new NpcParameters { Waypoints = Square(20, 24, 9) });
        s.Guard("post", new(30, 1, 5), GuardKind, new NpcParameters { Post = new Int3(33, 1, 8), PostFacing = West });
        return s;
    }

    [Fact]
    public void OneArchetypeServesGuardsOnDifferentRoutes()
    {
        var s = TwoGuards(true);
        var reached = new List<string>();
        s.Npcs.WaypointReached += (a, i) => reached.Add($"{a.Name}{i}");
        var (north, south, post) = (s.Sim.Agents[0], s.Sim.Agents[1], s.Sim.Agents[2]);
        Assert.Same(s.Npcs.BrainOf(north)!.Archetype, s.Npcs.BrainOf(south)!.Archetype);
        bool northOut = false, southOut = false;
        s.Run(30, () =>
        {
            northOut |= north.Cell.X is < 4 or > 10 || north.Cell.Z is < 4 or > 10;
            southOut |= south.Cell.X is < 20 or > 29 || south.Cell.Z is < 24 or > 33;
        });
        Assert.False(northOut || southOut);
        foreach (string stop in new[] { "north0", "north1", "north2", "north3", "south0", "south1", "south2", "south3" })
            Assert.Contains(stop, reached);
        Assert.Equal(new Int3(33, 1, 8), post.Cell);
        Assert.Equal(West, post.Facing, 6);
        Assert.IsType<Idle>(s.Npcs.BrainOf(post)!.Current); // no route of its own: the patrol has nothing to do
    }

    [Theory]
    [InlineData(1)]
    [InlineData(200)]
    [InlineData(777)]
    public void TwoGuardsOfOneArchetypeKeepTheirOwnRoutesThroughASave(int before)
    {
        var straight = TwoGuards(true);
        for (int i = 0; i < before; i++) straight.Sim.Step();
        byte[] save = Saved(straight.World);

        var resumed = TwoGuards(false);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(save));
        RestoreAgents(straight.Sim, resumed.Sim);
        var a = resumed.Npcs.BrainOf(resumed.Sim.Agents[0])!;
        var b = resumed.Npcs.BrainOf(resumed.Sim.Agents[1])!;
        Assert.Equal(Square(4, 4, 6), a.Parameters.Waypoints);
        Assert.Equal(Square(20, 24, 9), b.Parameters.Waypoints);
        Assert.Null(a.Parameters.Post);
        var c = resumed.Npcs.BrainOf(resumed.Sim.Agents[2])!.Parameters;
        Assert.Equal((new Int3(33, 1, 8), West), (c.Post!.Value, c.PostFacing!.Value));
        Assert.Null(c.Waypoints);
        Assert.Equal(save, Saved(resumed.World));

        for (int i = 0; i < 900; i++)
        {
            straight.Sim.Step();
            resumed.Sim.Step();
            Assert.Equal(Where(straight.Sim), Where(resumed.Sim));
        }
        Assert.Equal(Saved(straight.World), Saved(resumed.World));
    }

    [Fact]
    public void ParametersCanBeReplacedWhileTheNpcRuns()
    {
        var s = Flat();
        var leader = s.Sim.Spawn("leader", new(30, 1, 30));
        var kind = new NpcArchetype { Behaviours = new Behaviour[] { new Idle(), new Wander { Centre = new(5, 1, 5), Radius = 2, PauseMin = 0.1, PauseMax = 0.3 }, new Follow() } };
        var npc = s.Sim.Spawn("npc", new(5, 1, 5));
        npc.Team = s.Sim.Factions.Define("friends");
        var brain = s.Npcs.Add(npc, kind);
        s.Run(10, () => Assert.True(npc.Cell.X <= 7 && npc.Cell.Z <= 7));
        Assert.IsType<Wander>(brain.Current);

        brain.Parameters = new NpcParameters { Centre = new Int3(20, 1, 10), Radius = 1 };
        s.Run(15);
        Assert.InRange(npc.Cell.X, 19, 21);
        Assert.InRange(npc.Cell.Z, 9, 11);

        brain.Parameters = brain.Parameters with { Leader = leader };
        Assert.True(s.RunUntil(() => brain.Current is Follow && !npc.Moving && brain.DistanceTo(leader) < 3.5, 20));

        // A leader is saved by id, like every agent a brain refers to.
        var other = Flat();
        other.Npcs.Register(kind);
        WorldSerializer.LoadInto(other.World, new MemoryStream(Saved(s.World)));
        RestoreAgents(s.Sim, other.Sim);
        Assert.Same(other.Sim.Agents[leader.Id], other.Npcs.BrainOf(other.Sim.Agents[npc.Id])!.Parameters.Leader);

        brain.Parameters = null!;
        Assert.Same(NpcParameters.None, brain.Parameters);
    }

    [Fact]
    public void ARouteReplacedByAShorterOneStartsAtItsFirstStop()
    {
        var s = Flat();
        var guard = s.Guard("guard", new(4, 1, 4), GuardKind, new NpcParameters { Waypoints = Square(4, 4, 6) });
        var brain = s.Npcs.BrainOf(guard)!;
        Assert.True(s.RunUntil(() => brain.Behaviour<Patrol>()!.Index == 3, 30));
        brain.Parameters = new NpcParameters { Waypoints = new[] { new Waypoint(new(15, 1, 15)), new Waypoint(new(18, 1, 15)) } };
        Assert.True(s.RunUntil(() => guard.Cell == new Int3(15, 1, 15), 20));
        Assert.Equal(0, brain.Behaviour<Patrol>()!.Index);
    }

    // ---- whatever can be saved must load ----

    private static void AssertSavesAndLoads(World w)
    {
        byte[] bytes = Saved(w);
        WorldSerializer.LoadInto(w, new MemoryStream(bytes));
        Assert.Equal(bytes, Saved(w));
    }

    [Theory]
    [InlineData(double.PositiveInfinity)]
    [InlineData(1e300)]
    [InlineData(-5.0)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(double.NaN)]
    public void ASaveWithAnOddNoiseLoadsAgain(double loudness)
    {
        var s = Flat(16);
        try { s.Sim.EmitNoise(new Vec3d(5, 1, 5), loudness); }
        catch (ArgumentException) { } // refused up front is fine too
        AssertSavesAndLoads(s.World);
    }

    [Fact]
    public void ANoiseThatCouldNotBeSavedIsRefused()
    {
        var s = Flat(16);
        Assert.Throws<ArgumentOutOfRangeException>(() => s.Sim.EmitNoise(new Vec3d(5, 1, 5), double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => s.Sim.EmitNoise(new Vec3d(5, 1, 5), double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => s.Sim.EmitNoise(new Vec3d(double.NaN, 1, 5), 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => s.Sim.EmitNoise(new Vec3d(5, double.PositiveInfinity, 5), 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => s.Sim.EmitNoise(new Noise(new Vec3d(5, 1, 5), 5, (NoiseKind)9)));
        int heard = 0;
        s.Sim.NoiseEmitted += _ => heard++;
        s.Sim.EmitNoise(new Vec3d(5, 1, 5), -3); // no noise at all
        s.Sim.EmitNoise(new Vec3d(5, 1, 5), 1e300);
        Assert.Equal(1, heard);
        AssertSavesAndLoads(s.World);
    }

    [Fact]
    public void SettingsThatCouldNotBeSavedAreRefusedOrMadeHarmless()
    {
        var s = Flat(16);
        Assert.Throws<ArgumentOutOfRangeException>(() => s.Sim.Factions.Default = (Relation)7);
        Assert.Throws<ArgumentOutOfRangeException>(() => s.Sim.Factions.Set(1, 2, (Relation)3));
        Assert.Throws<ArgumentOutOfRangeException>(() => new NpcParameters { Waypoints = new[] { new Waypoint(default, double.NaN) } }.Checked());

        // An archetype with numbers that make no sense: nothing of it reaches the save.
        var odd = new NpcArchetype
        {
            Name = "odd", ReactionSeconds = double.NaN, TurnSeconds = double.PositiveInfinity,
            Senses = new SenseConfig { AwarenessGain = double.PositiveInfinity, AwarenessDecay = double.NaN },
            Behaviours = new Behaviour[] { new Idle(), new Investigate(), new Pursue() },
        };
        var guard = s.Guard("guard", new(5, 1, 5), odd);
        var brain = s.Npcs.BrainOf(guard)!;
        Assert.Throws<ArgumentOutOfRangeException>(() => brain.Parameters = new NpcParameters { PostFacing = double.NaN });
        Assert.Throws<ArgumentOutOfRangeException>(() => brain.Parameters = new NpcParameters { Radius = -1 });
        Assert.Throws<ArgumentOutOfRangeException>(() => brain.SetInterest(new(3, 1, 3), (InterestKind)40));
        var thief = s.Sim.Spawn("thief", new(9, 1, 5));
        s.Run(1);
        Assert.True(brain.PerceptOf(thief)!.Detected);
        s.Sim.Teleport(thief, new(5, 1, 14));
        s.Sim.Teleport(guard, new(5, 1, 2));
        s.Run(1);
        Assert.InRange(brain.PerceptOf(thief)!.Awareness, 0, 1);
        byte[] bytes = Saved(s.World);
        var other = Flat(16);
        other.Npcs.Register(odd);
        WorldSerializer.LoadInto(other.World, new MemoryStream(bytes));
        Assert.Equal(bytes, Saved(other.World));

        var infinite = s.Guard("forever", new(12, 1, 12), odd with { Name = "forever", ReactionSeconds = double.PositiveInfinity });
        s.Sim.Teleport(thief, new(13, 1, 12));
        s.Run(1);
        Assert.True(s.Npcs.BrainOf(infinite)!.Reacting);
        AssertSavesAndLoads(s.World);
    }

    // ---- gaits ----

    [Fact]
    public void AGaitSetsSpeedAndFootstepLoudnessForAnyAgent()
    {
        var s = Flat();
        var hero = s.Sim.Spawn("hero", new(5, 1, 5)); // the player's own
        Assert.Equal(Gait.Walk, s.Npcs.GaitOf(hero));
        Assert.Equal(GaitProfile.Around(3.2f, 5), s.Npcs.GaitProfileOf(hero));

        s.Npcs.SetGait(hero, Gait.Run);
        Assert.Equal(((float)(3.2f * 1.6), 8.0), (hero.Speed, hero.FootstepLoudness));
        s.Npcs.SetGait(hero, Gait.Sneak);
        Assert.Equal((1.6f, 1.5), (hero.Speed, hero.FootstepLoudness));
        s.Npcs.SetGait(hero, Gait.Walk);
        Assert.Equal((3.2f, 5.0), (hero.Speed, hero.FootstepLoudness));

        s.Npcs.SetGaitProfile(hero, new GaitProfile(3, 4, 7, 9, 1, 0));
        Assert.Equal((3f, 4.0), (hero.Speed, hero.FootstepLoudness));
        s.Npcs.SetGait(hero, Gait.Sneak);
        Assert.Equal((1f, 0.0), (hero.Speed, hero.FootstepLoudness));

        Assert.Throws<ArgumentOutOfRangeException>(() => s.Npcs.SetGait(hero, (Gait)3));
        Assert.Throws<ArgumentOutOfRangeException>(() => s.Npcs.SetGaitProfile(hero, new GaitProfile(0, 4, 7, 9, 1, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => s.Npcs.SetGaitProfile(hero, new GaitProfile(3, double.NaN, 7, 9, 1, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => s.Npcs.SetGaitProfile(hero, new GaitProfile(3, 4, float.PositiveInfinity, 9, 1, 0)));
        Assert.Equal(Gait.Sneak, s.Npcs.GaitOf(hero));
    }

    [Fact]
    public void RunningCoversMoreGroundAndIsHeardFurtherThanSneaking()
    {
        double Distance(Gait gait, out double loudest)
        {
            var s = Flat();
            s.Guard("listener", new(30, 1, 30), GuardKind); // somebody has to be there for footsteps to be made
            var hero = s.Sim.Spawn("hero", new(2, 1, 5));
            s.Npcs.SetGait(hero, gait);
            double loud = 0;
            s.Sim.NoiseEmitted += n => { if (n.Source == hero) loud = Math.Max(loud, n.Loudness); };
            s.Sim.OrderMove(hero, new(38, 1, 5));
            s.Run(3);
            loudest = loud;
            return hero.X - 2.5;
        }
        double walk = Distance(Gait.Walk, out double walkLoud), run = Distance(Gait.Run, out double runLoud), sneak = Distance(Gait.Sneak, out double sneakLoud);
        Assert.Equal(3.2 * 3, walk, 1);
        Assert.Equal(walk * 1.6, run, 1);
        Assert.Equal(walk * 0.5, sneak, 1);
        Assert.Equal((5.0, 8.0, 1.5), (walkLoud, runLoud, sneakLoud));
    }

    private static readonly NpcArchetype Runner = new()
    {
        Name = "runner",
        ReactionSeconds = 0.2,
        Senses = new SenseConfig { ViewRange = 12 },
        Behaviours = new Behaviour[] { new Patrol { UseGait = Gait.Sneak }, new Pursue { UseGait = Gait.Run, SearchSeconds = 2 } },
    };

    private static Scene Chase(bool populate)
    {
        var s = Flat();
        WallX(s.World, 20, 0, 30);
        s.Npcs.Register(Runner);
        if (!populate) return s;
        s.Guard("runner", new(4, 1, 10), Runner, new NpcParameters { Waypoints = new[] { new Waypoint(new(4, 1, 10)), new Waypoint(new(14, 1, 10)) } });
        s.Sim.Spawn("thief", new(18, 1, 10)).FootstepLoudness = 0;
        return s;
    }

    [Fact]
    public void ABehavioursGaitLastsWhileItRunsAndIsUndoneAfter()
    {
        var s = Chase(true);
        var (guard, thief) = (s.Sim.Agents[0], s.Sim.Agents[1]);
        var brain = s.Npcs.BrainOf(guard)!;
        s.Run(0.5);
        Assert.IsType<Patrol>(brain.Current);
        Assert.Equal(Gait.Sneak, brain.Gait);
        Assert.Equal(1.6f, guard.Speed);

        Assert.True(s.RunUntil(() => brain.Current is Pursue, 10));
        Assert.Equal(Gait.Run, s.Npcs.GaitOf(guard));
        Assert.Equal(((float)(3.2f * 1.6), 8.0), (guard.Speed, guard.FootstepLoudness));

        // The thief is gone: once the guard gives up it patrols again, sneaking as before.
        s.Sim.Teleport(thief, new(35, 1, 35));
        Assert.True(s.RunUntil(() => brain.Current is Patrol, 30));
        Assert.Equal((Gait.Sneak, 1.6f, 1.5), (brain.Gait, guard.Speed, guard.FootstepLoudness));

        // Taking the brain away gives the agent its walk back.
        s.Npcs.Remove(guard);
        Assert.Equal((Gait.Walk, 3.2f, 5.0), (s.Npcs.GaitOf(guard), guard.Speed, guard.FootstepLoudness));
    }

    [Fact]
    public void ABehaviourMayChooseItsGaitAsItGoes()
    {
        var s = Flat();
        var sprinter = new Sprinter();
        var guard = s.Guard("guard", new(5, 1, 5), new NpcArchetype { Behaviours = new Behaviour[] { new Idle(), sprinter } });
        var brain = s.Npcs.BrainOf(guard)!;
        Sprinter.On = true;
        s.Run(0.5);
        Assert.Equal(Gait.Run, brain.Gait);
        Sprinter.On = false;
        s.Run(0.5);
        Assert.IsType<Idle>(brain.Current);
        Assert.Equal((Gait.Walk, 3.2f), (brain.Gait, guard.Speed));
    }

    private sealed class Sprinter : Behaviour
    {
        [ThreadStatic] public static bool On;
        public override double Score(NpcBrain brain) => On ? 5 : 0;
        public override void Update(NpcBrain brain, double dt) => brain.SetGait(Gait.Run);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(130)]
    [InlineData(400)]
    public void GaitsAreSavedExactly(int before)
    {
        bool ran = false;
        void Play(Scene s, int tick)
        {
            var hero = s.Sim.Agents[1];
            if (tick == 5) s.Npcs.SetGaitProfile(hero, new GaitProfile(2.5f, 3, 6.25f, 7.5, 0.7f, 0.1));
            if (tick == 150) { s.Npcs.SetGait(hero, Gait.Run); s.Sim.OrderMove(hero, new(18, 1, 25)); }
            if (tick == 300) s.Npcs.SetGait(hero, Gait.Sneak);
            s.Sim.Step();
            ran |= s.Npcs.GaitOf(s.Sim.Agents[0]) == Gait.Run;
        }
        var straight = Chase(true);
        for (int i = 0; i < before; i++) Play(straight, i);
        byte[] save = Saved(straight.World);

        var resumed = Chase(false);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(save));
        RestoreAgents(straight.Sim, resumed.Sim);
        for (int id = 0; id < 2; id++)
        {
            Assert.Equal(straight.Npcs.GaitOf(straight.Sim.Agents[id]), resumed.Npcs.GaitOf(resumed.Sim.Agents[id]));
            Assert.Equal(straight.Npcs.GaitProfileOf(straight.Sim.Agents[id]), resumed.Npcs.GaitProfileOf(resumed.Sim.Agents[id]));
        }
        Assert.Equal(save, Saved(resumed.World));
        for (int i = before; i < before + 900; i++)
        {
            Play(straight, i);
            Play(resumed, i);
            Assert.Equal(Where(straight.Sim), Where(resumed.Sim));
        }
        Assert.True(ran, "the guard never ran");
        Assert.Equal(Saved(straight.World), Saved(resumed.World));
    }

    // ---- eyes for the dark ----

    [Fact]
    public void HowWellAnNpcSeesInTheDarkIsItsOwn()
    {
        Assert.Equal(Perception.Noticeability(4, 10, 0), Perception.Noticeability(4, 10, 0, Perception.DarkNoticeability));
        Assert.Equal(Perception.Noticeability(4, 10, 99), Perception.Noticeability(4, 10, 99, 0.1));
        Assert.Equal(0, Perception.Noticeability(4, 10, 0, 0));
        Assert.Equal(Perception.Noticeability(4, 10, 255), Perception.Noticeability(4, 10, 0, 1));
        Assert.Equal(Perception.Noticeability(4, 10, 0, 1), Perception.Noticeability(4, 10, 0, 7));
        Assert.Equal(0, Perception.Noticeability(4, 10, 0, double.NaN));

        double SecondsToDetect(SenseConfig senses, byte ambient)
        {
            var s = Flat();
            s.Npcs.Light = new LightMap(s.World, ambient);
            var guard = s.Guard("guard", new(10, 1, 10), new NpcArchetype { Senses = senses, Behaviours = new Behaviour[] { new Idle() } });
            var thief = s.Sim.Spawn("thief", new(14, 1, 10));
            var brain = s.Npcs.BrainOf(guard)!;
            long start = s.Sim.Tick;
            return s.RunUntil(() => brain.PerceptOf(thief) is { Detected: true }, 30) ? (s.Sim.Tick - start) * Simulation.TickSeconds : double.PositiveInfinity;
        }
        double usual = SecondsToDetect(new SenseConfig(), 0);
        Assert.Equal(SecondsToDetect(new SenseConfig { DarkNoticeability = 0.1 }, 0), usual);
        Assert.InRange(usual, 4, 8);                                                       // ten times as long as in the light
        Assert.InRange(SecondsToDetect(new SenseConfig { DarkNoticeability = 1 }, 0), 0.4, 0.8); // a cat
        Assert.Equal(SecondsToDetect(new SenseConfig(), 255), SecondsToDetect(new SenseConfig { DarkNoticeability = 1 }, 0));
        Assert.Equal(double.PositiveInfinity, SecondsToDetect(new SenseConfig { DarkNoticeability = 0 }, 0));
        Assert.Equal(double.PositiveInfinity, SecondsToDetect(new SenseConfig { MinLight = 40 }, 39));
        Assert.Equal(SecondsToDetect(new SenseConfig(), 40), SecondsToDetect(new SenseConfig { MinLight = 40 }, 40));
        // Right next to it even the night-blind notice somebody.
        var near = new SenseConfig { MinLight = 40, ProximityRange = 5 };
        Assert.True(SecondsToDetect(near, 0) < 30);
    }

    // ---- who is in control ----

    private static (Scene, Agent Hero, Agent Guard, NpcBrain Brain) TurnScene()
    {
        var s = Flat();
        var hero = s.Sim.Spawn("hero", new(30, 1, 30));
        hero.Initiative = 1;
        var guard = s.Guard("guard", new(5, 1, 5), GuardKind, new NpcParameters { Waypoints = Square(5, 5, 4) });
        return (s, hero, guard, s.Npcs.BrainOf(guard)!);
    }

    [Fact]
    public void AnExternallyControlledNpcKeepsItsTurnUntilTheGameEndsIt()
    {
        var (s, hero, guard, brain) = TurnScene();
        brain.Control = BrainControl.External;
        Assert.False(brain.Enabled);
        Assert.False(brain.Driven);
        s.Sim.EnterTurnMode();
        s.Sim.EndTurn();
        Assert.Same(guard, s.Sim.ActiveAgent);
        s.Run(2);
        Assert.Same(guard, s.Sim.ActiveAgent); // nobody passed for it
        Assert.Equal(new Int3(5, 1, 5), guard.Cell);
        Assert.Null(brain.Current);

        // The game scripts it: an order, played out, and the turn ended by the game.
        Assert.True(s.Sim.OrderMove(guard, new(7, 1, 5)));
        Assert.True(s.RunUntil(() => !guard.Moving, 5));
        Assert.Equal(new Int3(7, 1, 5), guard.Cell);
        Assert.Same(guard, s.Sim.ActiveAgent);
        s.Sim.EndTurn();
        Assert.Same(hero, s.Sim.ActiveAgent);
    }

    [Fact]
    public void ASwitchedOffNpcPassesItsTurnsAndABrainInChargeTakesThem()
    {
        var (s, hero, guard, brain) = TurnScene();
        brain.Enabled = false;
        Assert.Equal(BrainControl.Passes, brain.Control);
        s.Sim.EnterTurnMode();
        s.Sim.EndTurn();
        Assert.True(s.RunUntil(() => s.Sim.ActiveAgent == hero, 2));
        Assert.Equal(new Int3(5, 1, 5), guard.Cell);

        brain.Enabled = true;
        Assert.Equal(BrainControl.Ai, brain.Control);
        for (int round = 3; round <= 5; round++) // its first turn goes on the wait at its first stop
        {
            s.Sim.EndTurn();
            Assert.True(s.RunUntil(() => s.Sim.ActiveAgent == hero && s.Sim.Round == round, 10));
        }
        Assert.NotEqual(new Int3(5, 1, 5), guard.Cell); // it walked its route on its own turn
    }

    [Fact]
    public void InRealTimeAnExternallyControlledNpcIsLeftToTheGame()
    {
        var (s, _, guard, brain) = TurnScene();
        s.Run(1);
        Assert.True(guard.Moving);
        brain.Control = BrainControl.External;
        Assert.True(s.Sim.OrderMove(guard, new(20, 1, 20)));
        s.Run(12);
        Assert.Equal(new Int3(20, 1, 20), guard.Cell); // the brain did not call it back to its route
        brain.Control = BrainControl.Ai;
        Assert.True(s.RunUntil(() => guard.Moving, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => brain.Control = (BrainControl)3);
    }

    [Theory]
    [InlineData(BrainControl.Ai)]
    [InlineData(BrainControl.Passes)]
    [InlineData(BrainControl.External)]
    public void WhoControlsAnNpcIsSaved(BrainControl control)
    {
        var a = Flat();
        a.Npcs.Register(GuardKind);
        a.Npcs.BrainOf(a.Guard("guard", new(5, 1, 5), GuardKind))!.Control = control;
        var b = Flat();
        b.Npcs.Register(GuardKind);
        WorldSerializer.LoadInto(b.World, new MemoryStream(Saved(a.World)));
        RestoreAgents(a.Sim, b.Sim);
        Assert.Equal(control, b.Npcs.BrainOf(b.Sim.Agents[0])!.Control);
        Assert.Equal(Saved(a.World), Saved(b.World));

        // A save from before there were three kinds knew only on and off.
        var (version, bytes) = a.Npcs.BlockInLayout(3);
        var c = Flat();
        c.Npcs.Register(GuardKind);
        var blocks = a.World.CollectState().Where(x => x.Key != NpcDirector.StateKey).Append((NpcDirector.StateKey, version, bytes))
            .OrderBy(x => x.Item1, StringComparer.Ordinal).ToArray();
        WorldSerializer.LoadInto(c.World, new MemoryStream(OldFormats.Write(a.World, 5, blocks)));
        RestoreAgents(a.Sim, c.Sim);
        Assert.Equal(control == BrainControl.Ai ? BrainControl.Ai : BrainControl.Passes, c.Npcs.BrainOf(c.Sim.Agents[0])!.Control);
    }

    // ---- factions ----

    [Fact]
    public void TeamsCanBeLookedUpAndListedWithoutCreatingAny()
    {
        var f = new Simulation(new World(MaterialTable.CreateDefault())).Factions;
        Assert.True(f.TryFind("player", out int player));
        Assert.Equal(Factions.Player, player);
        Assert.False(f.TryFind("guards", out int none));
        Assert.Equal(-1, none);
        Assert.Equal(1, f.Count); // asking created nothing

        int guards = f.Define("guards"), cats = f.Define("cats");
        Assert.True(f.TryFind("cats", out int found));
        Assert.Equal(cats, found);
        Assert.Equal(new[] { "player", "guards", "cats" }, f.Names);
        Assert.Empty(f.Relations);

        f.Set(guards, Factions.Player, Relation.Hostile);
        f.Set(cats, guards, Relation.Ally, mutual: false);
        Assert.Equal(new[]
        {
            (Factions.Player, guards, Relation.Hostile), (guards, Factions.Player, Relation.Hostile), (cats, guards, Relation.Ally),
        }, f.Relations);
        // The list is a copy: changing relations while going through it is allowed.
        foreach (var (from, to, _) in f.Relations) f.Set(from, to, Relation.Neutral);
        Assert.All(f.Relations, r => Assert.Equal(Relation.Neutral, r.Relation));
    }

    // ---- stimuli and expectations ----

    private static readonly NpcArchetype Watchman = new()
    {
        Name = "watchman",
        Behaviours = new Behaviour[] { new Idle(), new Investigate { LookSeconds = 1 } },
    };

    /// <summary>A thing at (20, 10); one guard looking at it, one behind a wall, one with its back to it.</summary>
    private static (Scene, Agent Sees, Agent Walled, Agent Turned) Gallery(bool populate = true)
    {
        var s = Flat();
        WallX(s.World, 24, 0, 39);
        s.Npcs.Register(Watchman);
        if (!populate) return (s, null!, null!, null!);
        var sees = s.Guard("sees", new(14, 1, 10), Watchman, East);
        var walled = s.Guard("walled", new(27, 1, 10), Watchman, West);
        var turned = s.Guard("turned", new(14, 1, 16), Watchman, West);
        return (s, sees, walled, turned);
    }

    private static readonly Int3 Thing = new(20, 1, 10);

    [Fact]
    public void AStimulusIsInvestigatedByAGuardWithLineOfSightAndNotByOneWithout()
    {
        var (s, sees, walled, turned) = Gallery();
        var noticed = new List<string>();
        s.Npcs.StimulusNoticed += (a, cell, kind) => noticed.Add($"{a.Name} {cell.X},{cell.Z} {kind}");
        s.Run(0.2);

        Assert.Equal(1, s.Npcs.RaiseStimulus(Thing, InterestKind.Oddity, 1, sightRequired: true));
        Assert.Equal(new[] { "sees 20,10 Oddity" }, noticed);
        var brain = s.Npcs.BrainOf(sees)!;
        Assert.Equal((Thing, InterestKind.Oddity), (brain.Interest!.Cell, brain.Interest.Kind));
        Assert.Equal(AlertLevel.Suspicious, brain.Alert);
        Assert.Null(s.Npcs.BrainOf(walled)!.Interest);
        Assert.Null(s.Npcs.BrainOf(turned)!.Interest);

        Assert.True(s.RunUntil(() => sees.Cell == Thing, 10));
        Assert.IsType<Investigate>(brain.Current);
        Assert.Equal(new Int3(27, 1, 10), walled.Cell);
        Assert.Equal(new Int3(14, 1, 16), turned.Cell);
        Assert.True(s.RunUntil(() => brain.Interest == null, 5));
    }

    [Fact]
    public void AStimulusThatMayBeHeardReachesThoseWhoCannotSeeIt()
    {
        var (s, sees, walled, turned) = Gallery();
        s.Run(0.2);
        long searches = s.Npcs.SoundSearches;
        Assert.Equal(3, s.Npcs.RaiseStimulus(Thing, InterestKind.Noise, 12, sightRequired: false));
        Assert.Equal(2, s.Npcs.SoundSearches - searches); // the one who saw it needed no ear
        foreach (var a in new[] { sees, walled, turned }) Assert.Equal(Thing, s.Npcs.BrainOf(a)!.Interest!.Cell);

        // Too faint to carry through the wall and round the corner, and nothing to look at either.
        var (quiet, _, walledQuiet, turnedQuiet) = Gallery();
        quiet.Run(0.2);
        Assert.Equal(1, quiet.Npcs.RaiseStimulus(Thing, InterestKind.Noise, 3, sightRequired: false));
        Assert.Null(quiet.Npcs.BrainOf(walledQuiet)!.Interest);
        Assert.Null(quiet.Npcs.BrainOf(turnedQuiet)!.Interest);
    }

    [Fact]
    public void WhoNoticesAStimulusDependsOnLightStrengthAndWhoMadeIt()
    {
        int Noticed(byte ambient, double strength, Action<Scene, Agent>? prepare = null, Func<Scene, Agent?>? source = null)
        {
            var (s, sees, _, _) = Gallery();
            s.Npcs.Light = new LightMap(s.World, ambient);
            prepare?.Invoke(s, sees);
            s.Run(0.2);
            return s.Npcs.RaiseStimulus(Thing, InterestKind.Oddity, strength, sightRequired: true, source?.Invoke(s));
        }
        Assert.Equal(1, Noticed(255, 1));
        Assert.Equal(0, Noticed(0, 1));        // too dark to see across the room
        Assert.Equal(1, Noticed(255, 0.4));
        Assert.Equal(0, Noticed(255, 0.1));    // too slight a thing
        Assert.Equal(0, Noticed(255, 0));
        Assert.Equal(0, Noticed(255, -1));
        Assert.Equal(1, Noticed(255, 50));     // no more than plain to see
        Assert.Equal(0, Noticed(255, 1, (s, g) => s.Npcs.BrainOf(g)!.Enabled = false));
        Assert.Equal(0, Noticed(255, 1, source: s => s.Sim.Agents[1])); // a fellow guard's doing
        Assert.Equal(1, Noticed(255, 1, source: s => s.Sim.Spawn("stranger", new(30, 1, 30))));
        Assert.Equal(0, Noticed(255, 1, (s, g) => s.Npcs.BrainOf(g)!.Reveal(s.Sim.Spawn("thief", new(2, 1, 30)), new(2, 1, 30)))); // it has an enemy to think of

        var (scene, _, _, _) = Gallery();
        Assert.Throws<ArgumentOutOfRangeException>(() => scene.Npcs.RaiseStimulus(Thing, InterestKind.Oddity, double.NaN, true));
        Assert.Throws<ArgumentOutOfRangeException>(() => scene.Npcs.RaiseStimulus(Thing, InterestKind.Oddity, double.PositiveInfinity, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => scene.Npcs.RaiseStimulus(Thing, (InterestKind)9, 1, true));
        AssertSavesAndLoads(scene.World);
    }

    [Fact]
    public void AnNpcThatSeesSomethingOtherThanItExpectsGoesToLook()
    {
        var (s, sees, walled, turned) = Gallery();
        bool doorShut = true;
        var broken = new List<string>();
        s.Npcs.ExpectationBroken += (a, e) => broken.Add($"{a.Name}: {e.Name}");
        foreach (var a in new[] { sees, walled, turned }) s.Npcs.BrainOf(a)!.Expect("door", Thing, () => doorShut);
        var brain = s.Npcs.BrainOf(sees)!;

        s.Run(2);
        Assert.Empty(broken);
        Assert.Equal(AlertLevel.Calm, brain.Alert);

        doorShut = false; // nobody is told; the one who can see the door finds out at its next look
        s.Run(0.2);
        Assert.Equal(new[] { "sees: door" }, broken);
        Assert.True(brain.Expectations[0].Noticed);
        Assert.Equal((Thing, InterestKind.Oddity), (brain.Interest!.Cell, brain.Interest.Kind));
        Assert.True(s.RunUntil(() => sees.Cell == Thing, 10));

        // It has had its look; the door still being open is no news.
        s.Run(6);
        Assert.Single(broken);
        Assert.Null(brain.Interest);

        // The guard with its back to the door finds out when it turns round.
        s.Npcs.BrainOf(turned)!.Face(Math.Atan2(Thing.X - 14, Thing.Z - 16));
        s.Run(0.2);
        Assert.Equal(new[] { "sees: door", "turned: door" }, broken);

        // Seen shut again, the next opening is news again.
        doorShut = true;
        s.Run(0.5);
        Assert.False(brain.Expectations[0].Noticed);
        doorShut = false;
        s.Run(0.5);
        Assert.Equal(new[] { "sees: door", "sees: door", "turned: door", "turned: door" }, broken.Order()); // both who can see it
        Assert.DoesNotContain("walled: door", broken);

        Assert.True(brain.StopExpecting("door"));
        Assert.False(brain.StopExpecting("door"));
        Assert.Empty(brain.Expectations);
    }

    [Fact]
    public void WhatAnNpcHasNoticedAboutItsExpectationsIsSaved()
    {
        var (a, sees, _, _) = Gallery();
        bool lit = false;
        var first = a.Npcs.BrainOf(sees)!;
        first.Expect("lamp", Thing, () => !lit);
        first.Expect("vase", new(18, 1, 10), () => true);
        lit = true;
        a.Run(10); // noticed, looked at, done with
        Assert.True(first.Expectations[0].Noticed);
        Assert.Null(first.Interest);
        byte[] save = Saved(a.World);

        var (b, _, _, _) = Gallery(populate: false);
        WorldSerializer.LoadInto(b.World, new MemoryStream(save));
        RestoreAgents(a.Sim, b.Sim);
        Assert.Equal(save, Saved(b.World)); // kept until the game states its expectations again
        int news = 0;
        b.Npcs.ExpectationBroken += (_, _) => news++;
        var second = b.Npcs.BrainOf(b.Sim.Agents[sees.Id])!;
        Assert.True(second.Expect("lamp", Thing, () => !lit).Noticed);
        Assert.False(second.Expect("vase", new(18, 1, 10), () => true).Noticed);
        Assert.Equal(save, Saved(b.World));
        b.Run(3);
        Assert.Equal(0, news); // old news
        Assert.Null(second.Interest);
        Assert.Equal(sees.Cell, b.Sim.Agents[sees.Id].Cell);
    }

    // ---- work ----

    /// <summary>Shovels one cell while its switch is on; the game's own behaviour, acting through the brain.</summary>
    private sealed class Dig : Behaviour
    {
        public Dig() { Priority = 10; }
        public Func<bool> On { get; init; } = () => true;
        public Int3 Cell { get; init; }
        /// <summary>True: orders the simulation directly, as a behaviour written before brains could work did.</summary>
        public bool Direct { get; init; }
        private WorkStatus _last;
        private int _changes;
        public WorkStatus Last => _last;
        public List<WorkStatus> Seen { get; } = new();

        public override double Score(NpcBrain brain) => On() ? Priority : 0;

        public override void Update(NpcBrain brain, double dt)
        {
            if (Direct)
            {
                if (!brain.Agent.Moving && brain.Agent.ShovelTarget == null) brain.Sim.OrderShovel(brain.Agent, Cell);
                return;
            }
            var status = brain.Shovel(Cell);
            if (_changes == 0 || status != _last) { _changes++; Seen.Add(status); }
            _last = status;
        }
    }

    private static readonly Int3 Drift = new(12, 1, 10);

    private static (Scene, Agent Digger, NpcBrain Brain, Dig Dig) Yard(Func<bool>? on = null, bool direct = false, int snowAt = 240, bool populate = true)
    {
        var s = Flat();
        if (populate) s.World.SetFill(Drift, s.World.Materials.Id("snow"), (byte)snowAt);
        var kind = s.Npcs.Register(new NpcArchetype
        {
            Name = "digger",
            Behaviours = new Behaviour[] { new Idle(), new Dig { Cell = Drift, On = on ?? (() => true), Direct = direct } },
        });
        if (!populate) return (s, null!, null!, null!);
        var digger = s.Guard("digger", new(6, 1, 10), kind);
        digger.ShovelSize = 40;
        var brain = s.Npcs.BrainOf(digger)!;
        return (s, digger, brain, brain.Behaviour<Dig>()!);
    }

    [Fact]
    public void ABrainShovelsACellAndReportsHowItIsGoing()
    {
        var (s, digger, brain, dig) = Yard();
        Assert.True(s.RunUntil(() => dig.Last == WorkStatus.Moving, 1));
        Assert.Equal(Drift, brain.WorkTarget);
        Assert.Equal(Drift, digger.ShovelTarget);
        Assert.True(s.RunUntil(() => dig.Last == WorkStatus.Working, 10));
        Assert.True(digger.Shovelling);
        Assert.True(s.RunUntil(() => dig.Last == WorkStatus.Done, 30));
        Assert.Equal((byte)0, s.World.GetFill(Drift).Amt);
        Assert.Null(brain.WorkTarget);
        Assert.Null(digger.ShovelTarget);
        Assert.Equal(new[] { WorkStatus.Pending, WorkStatus.Moving }, dig.Seen.Take(2));
        Assert.Equal(WorkStatus.Done, dig.Seen[^1]);
        Assert.DoesNotContain(WorkStatus.Failed, dig.Seen);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // also work a behaviour ordered behind the brain's back
    public void WhenTheBehaviourChangesTheWorkItOrderedStops(bool direct)
    {
        bool on = true;
        var (s, digger, brain, _) = Yard(() => on, direct);
        Assert.True(s.RunUntil(() => digger.Shovelling, 10));
        s.Run(0.7); // a scoop or so
        on = false;
        s.Run(0.2);
        Assert.IsType<Idle>(brain.Current);
        Assert.Null(digger.ShovelTarget);
        Assert.Null(brain.WorkTarget);
        Assert.False(digger.Moving);
        int left = s.World.GetFill(Drift).Amt;
        Assert.InRange(left, 1, 239);
        int scoops = 0;
        s.Sim.Scooped += (_, _) => scoops++;
        s.Run(5);
        Assert.Equal(0, scoops); // and it stays stopped

        on = true; // back to it
        Assert.True(s.RunUntil(() => s.World.GetFill(Drift).Amt == 0, 30));
    }

    [Fact]
    public void WalkingSomewhereElseEndsAJobAndStopWorkingLeavesAWalkAlone()
    {
        var (s, digger, brain, _) = Yard(() => false);
        s.Run(0.2);
        Assert.Equal(WorkStatus.Pending, brain.Shovel(Drift));
        s.Run(0.5);
        Assert.Equal(WorkStatus.Moving, brain.Shovel(Drift));
        Assert.Equal(MoveStatus.Pending, brain.MoveTo(new(6, 1, 20)));
        Assert.Null(brain.WorkTarget);
        Assert.Null(digger.ShovelTarget);
        s.Run(0.5);
        Assert.Equal(new Int3(6, 1, 20), digger.Goal);
        brain.StopWorking(); // there is no job: nothing happens
        Assert.True(digger.Moving);

        Assert.Equal(WorkStatus.Pending, brain.Shovel(Drift));
        Assert.Null(digger.ShovelTarget); // asked for, not begun
        Assert.True(s.RunUntil(() => digger.Shovelling, 10));
        brain.StopWorking();
        Assert.Null(digger.ShovelTarget);
        Assert.Equal(WorkStatus.Done, brain.Shovel(new(30, 1, 30))); // nothing there to shovel
    }

    [Fact]
    public void WorkThatCannotBeDoneFailsAndIsNotTriedAgainAtEveryThink()
    {
        var (s, digger, brain, dig) = Yard();
        // The drift is walled in on every side.
        ushort brick = s.World.Materials.Id("brick");
        for (int y = 1; y <= 3; y++)
        {
            s.World.SetFace(Drift, Axis.X, brick); s.World.SetFace(Drift + new Int3(1, 0, 0), Axis.X, brick);
            s.World.SetFace(new(Drift.X, y, Drift.Z), Axis.Z, brick); s.World.SetFace(new(Drift.X, y, Drift.Z + 1), Axis.Z, brick);
            s.World.SetFace(new(Drift.X, y, Drift.Z), Axis.X, brick); s.World.SetFace(new(Drift.X + 1, y, Drift.Z), Axis.X, brick);
        }
        s.Run(0.5);
        Assert.Equal(WorkStatus.Failed, dig.Last);
        long searches = s.Npcs.PathSearches;
        s.Run(1.5);
        Assert.Equal(searches, s.Npcs.PathSearches);
        Assert.Equal(new Int3(6, 1, 10), digger.Cell);
        s.Run(1);
        Assert.True(s.Npcs.PathSearches > searches); // after the pause it tries once more

        // An agent that may not work: the order is refused, and the brain says so.
        var (t, tired, _, tiredDig) = Yard();
        tired.CanWork = false;
        t.Run(0.5);
        Assert.Equal(WorkStatus.Failed, tiredDig.Last);
        tired.CanWork = true;
        Assert.True(t.RunUntil(() => tiredDig.Last == WorkStatus.Working, 15));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(60)]   // on the way
    [InlineData(200)]  // shovelling
    [InlineData(420)]
    public void AJobInProgressIsSavedExactly(int before)
    {
        var (straight, _, _, _) = Yard(snowAt: 250);
        straight.World.SetFill(Drift + Int3.Up, straight.World.Materials.Id("snow"), 120);
        for (int i = 0; i < before; i++) straight.Sim.Step();
        byte[] save = Saved(straight.World);

        var (resumed, _, _, _) = Yard(populate: false);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(save));
        RestoreAgents(straight.Sim, resumed.Sim);
        Assert.Equal(straight.Npcs.BrainOf(straight.Sim.Agents[0])!.WorkTarget, resumed.Npcs.BrainOf(resumed.Sim.Agents[0])!.WorkTarget);
        Assert.Equal(save, Saved(resumed.World));
        for (int i = 0; i < 1200; i++)
        {
            straight.Sim.Step();
            resumed.Sim.Step();
            Assert.Equal(Where(straight.Sim), Where(resumed.Sim));
            Assert.Equal(straight.Sim.Agents[0].ShovelTarget, resumed.Sim.Agents[0].ShovelTarget);
        }
        Assert.Equal(Saved(straight.World), Saved(resumed.World));
        Assert.Equal((byte)0, resumed.World.GetFill(Drift).Amt);
    }

    [Fact]
    public void InTurnBasedModeAnNpcShovelsOnItsOwnTurns()
    {
        var (s, digger, brain, dig) = Yard();
        var hero = s.Sim.Spawn("hero", new(30, 1, 30));
        hero.Initiative = 1;
        s.Sim.EnterTurnMode();
        int scoops = 0, onOwnTurn = 0;
        s.Sim.Scooped += (a, _) => { scoops++; if (s.Sim.ActiveAgent == a) onOwnTurn++; };
        for (int round = 2; round <= 12 && s.World.GetFill(Drift).Amt > 0; round++)
        {
            Assert.Same(hero, s.Sim.ActiveAgent);
            s.Sim.EndTurn();
            Assert.True(s.RunUntil(() => s.Sim.ActiveAgent == hero && s.Sim.Round == round, 20), $"round {round} never came");
        }
        Assert.Equal((byte)0, s.World.GetFill(Drift).Amt);
        Assert.True(scoops >= 3, $"{scoops} scoops");
        Assert.Equal(scoops, onOwnTurn);
        Assert.Contains(WorkStatus.Working, dig.Seen);
    }

    [Fact]
    public void JobsWaitTheirTurnInThePathBudgetLikeWalks()
    {
        var s = Flat(60);
        ushort snow = s.World.Materials.Id("snow");
        var kinds = new List<NpcArchetype>();
        var diggers = new List<(Agent Agent, Dig Dig)>();
        for (int i = 0; i < 12; i++)
        {
            var cell = new Int3(10 + 4 * i, 1, 30);
            s.World.SetFill(cell, snow, 200);
            var kind = new NpcArchetype { Name = $"digger{i}", ThinkInterval = 1, Behaviours = new Behaviour[] { new Dig { Cell = cell } } };
            var agent = s.Guard($"d{i}", new(10 + 4 * i, 1, 10), kind);
            diggers.Add((agent, s.Npcs.BrainOf(agent)!.Behaviour<Dig>()!));
        }
        s.Npcs.MaxPathsPerTick = 2;

        // All twelve ask in the first tick; two are served per tick, in the order they asked.
        for (int tick = 1; tick <= 6; tick++)
        {
            s.Sim.Step();
            Assert.Equal(2 * tick, s.Npcs.PathSearches);
            Assert.Equal(2 * tick, diggers.Count(d => d.Agent.ShovelTarget != null));
            for (int i = 0; i < 12; i++) Assert.Equal(i < 2 * tick, diggers[i].Agent.ShovelTarget != null);
        }
        s.Sim.Step();
        Assert.Equal(12, s.Npcs.PathSearches);
        Assert.All(diggers, d => Assert.Equal(WorkStatus.Moving, d.Dig.Last));

        // A brain taken out of charge while it waits loses its place and its request.
        var late = s.Guard("late", new(5, 1, 50), new NpcArchetype { Name = "late", ThinkInterval = 1, Behaviours = new Behaviour[] { new Dig { Cell = new(10, 1, 30) } } });
        s.Npcs.MaxPathsPerTick = 0;
        s.Sim.Step();
        Assert.Equal(WorkStatus.Pending, s.Npcs.BrainOf(late)!.Behaviour<Dig>()!.Last);
        s.Npcs.BrainOf(late)!.Control = BrainControl.External;
        s.Npcs.MaxPathsPerTick = 2;
        s.Run(0.5);
        Assert.Null(late.ShovelTarget);
        Assert.Equal(12, s.Npcs.PathSearches);
    }

    // ---- starting afresh ----

    [Fact]
    public void ResetMakesABrainAsNew()
    {
        var s = Flat();
        var guard = s.Guard("guard", new(4, 1, 4), GuardKind with { Name = "resettable", ReactionSeconds = 0 },
            new NpcParameters { Waypoints = Square(4, 4, 6) });
        var brain = s.Npcs.BrainOf(guard)!;
        bool lampOff = true;
        brain.Expect("lamp", new(8, 1, 4), () => lampOff);
        Assert.True(s.RunUntil(() => brain.Behaviour<Patrol>()!.Index == 2, 30));
        lampOff = false;
        var thief = s.Sim.Spawn("thief", guard.Cell + new Int3(3, 0, 0));
        brain.Reveal(thief, thief.Cell);
        s.Npcs.SetGaitProfile(guard, GaitProfile.Around(3.2f, 5));
        Assert.True(s.RunUntil(() => brain.Current is Pursue && guard.Moving, 5));
        brain.SetGait(Gait.Run);
        var patrolBefore = brain.Behaviour<Patrol>()!;

        var log = new List<string>();
        s.Npcs.AlertChanged += (_, _, now) => log.Add($"alert {now}");
        s.Npcs.BehaviourChanged += (_, old, now) => log.Add($"{old?.Name} -> {now?.Name}");
        s.Npcs.GaveUp += (_, _) => log.Add("gave up");
        brain.Reset();

        Assert.Equal(new[] { "Pursue -> ", "alert Calm" }, log);
        Assert.Empty(brain.Percepts);
        Assert.Null(brain.Threat);
        Assert.Null(brain.Interest);
        Assert.Null(brain.Current);
        Assert.Null(brain.WorkTarget);
        Assert.Equal(AlertLevel.Calm, brain.Alert);
        Assert.Equal(Gait.Walk, brain.Gait);
        Assert.NotSame(patrolBefore, brain.Behaviour<Patrol>());
        Assert.Equal(0, brain.Behaviour<Patrol>()!.Index);
        Assert.Equal(Square(4, 4, 6), brain.Parameters.Waypoints); // what it was given stays
        Assert.Single(brain.Expectations);
        Assert.False(brain.Expectations[0].Noticed);
        s.Run(0.05);
        Assert.False(guard.Moving && guard.Goal == thief.Cell);

        // It is a working brain still: it takes up its route from the start.
        s.Sim.Teleport(thief, new(38, 1, 38));
        Assert.True(s.RunUntil(() => brain.Current is Patrol && guard.Cell == new Int3(4, 1, 4), 30));
        byte[] save = Saved(s.World);
        WorldSerializer.LoadInto(s.World, new MemoryStream(save));
        Assert.Equal(save, Saved(s.World));
    }

    [Fact]
    public void ResetDropsAJobAndARequestStillWaiting()
    {
        var (s, digger, brain, _) = Yard();
        Assert.True(s.RunUntil(() => digger.Shovelling, 10));
        brain.Reset();
        Assert.Null(digger.ShovelTarget);
        Assert.Null(brain.WorkTarget);

        s.Npcs.MaxPathsPerTick = 0;
        s.Run(0.2);
        Assert.Equal(WorkStatus.Pending, brain.Behaviour<Dig>()!.Last);
        Assert.True(brain.WorkPending);
        brain.Reset();
        Assert.False(brain.WorkPending || brain.MovePending); // the request it had made is gone
        Assert.Null(brain.WorkTarget);
    }

    [Fact]
    public void ATeleportedNpcForgetsWhatBelongedToTheOldPlace()
    {
        // Shut in: its one stop cannot be reached, and it rests five seconds between tries.
        var s = Flat();
        ushort brick = s.World.Materials.Id("brick");
        for (int y = 1; y <= 3; y++)
        {
            s.World.SetFace(new(5, y, 5), Axis.X, brick); s.World.SetFace(new(6, y, 5), Axis.X, brick);
            s.World.SetFace(new(5, y, 5), Axis.Z, brick); s.World.SetFace(new(5, y, 6), Axis.Z, brick);
        }
        var stop = new Int3(20, 1, 20);
        var guard = s.Guard("guard", new(5, 1, 5), GuardKind, new NpcParameters { Waypoints = new[] { new Waypoint(stop) } });
        var brain = s.Npcs.BrainOf(guard)!;
        s.Run(1);
        Assert.False(guard.Moving);
        long searches = s.Npcs.PathSearches;
        Assert.True(searches >= 1);
        s.Run(1);
        Assert.Equal(searches, s.Npcs.PathSearches); // resting

        s.Sim.Teleport(guard, new(12, 1, 20));
        s.Run(0.2);
        Assert.True(guard.Moving, "still resting from the failure in the place it was taken out of");
        Assert.True(s.RunUntil(() => guard.Cell == stop, 10));
    }

    [Fact]
    public void ATeleportedNpcDropsTheWalkItHadAskedForAndKeepsWhatItKnows()
    {
        var s = Flat();
        var guard = s.Guard("guard", new(4, 1, 4), GuardKind with { Name = "hunter2" });
        var brain = s.Npcs.BrainOf(guard)!;
        var thief = s.Sim.Spawn("thief", new(30, 1, 30));
        brain.Reveal(thief, thief.Cell);
        s.Npcs.MaxPathsPerTick = 0;
        s.Run(1);
        Assert.True(brain.MovePending);
        s.Sim.Teleport(guard, new(20, 1, 4));
        s.Sim.Step();
        Assert.Same(thief, brain.Threat?.Target); // knowledge is not a matter of place
        Assert.IsType<Pursue>(brain.Current);
        s.Npcs.MaxPathsPerTick = 2;
        Assert.True(s.RunUntil(() => guard.Moving, 1)); // asked again from where it now stands
    }

    // ---- everyday routines ----

    private static readonly Int3[] Path = { new(10, 1, 10), new(11, 1, 10), new(12, 1, 10), new(13, 1, 10) };

    private static (Scene, Agent Worker, NpcBrain Brain) Street(Func<bool>? allowed = null, bool populate = true, bool own = false)
    {
        var s = Flat();
        ushort snow = s.World.Materials.Id("snow");
        if (populate)
            foreach (var cell in Path)
            {
                s.World.SetFill(cell, snow, 255);
                s.World.SetFill(cell + Int3.Up, snow, 60);
            }
        var kind = s.Npcs.Register(new NpcArchetype
        {
            Name = "neighbour",
            Behaviours = new Behaviour[]
            {
                new Idle(),
                new WorkCells { Cells = own ? Array.Empty<Int3>() : Path, Allowed = allowed == null ? null : _ => allowed() },
            },
        });
        if (!populate) return (s, null!, null!);
        var worker = s.Guard("worker", new(5, 1, 10), kind, own ? new NpcParameters { Cells = Path } : null);
        worker.ShovelSize = 120;
        worker.ShovelSeconds = 0.25;
        return (s, worker, s.Npcs.BrainOf(worker)!);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // the cells are the NPC's own, the archetype lists none
    public void WorkCellsClearsEveryCellNearestFirstAndThenRests(bool own)
    {
        var (s, worker, brain) = Street(own: own);
        var order = new List<Int3>();
        s.Run(90, () =>
        {
            if (brain.Behaviour<WorkCells>()!.Target is { } t && (order.Count == 0 || order[^1] != new Int3(t.X, 1, t.Z))) order.Add(new Int3(t.X, 1, t.Z));
        });
        foreach (var cell in Path) Assert.True(Nav.IsStandable(s.World, cell), $"{cell} is not clear");
        Assert.Equal(Path[0], order[0]);
        Assert.Equal(Path, order.Distinct());
        Assert.IsType<Idle>(brain.Current);
        Assert.Null(worker.ShovelTarget);
        Assert.Null(brain.WorkTarget);
    }

    [Fact]
    public void WorkCellsWorksOnlyWhileAllowedAndPutsTheShovelDownAtOnce()
    {
        bool allowed = false;
        var (s, worker, brain) = Street(() => allowed);
        s.Run(2);
        Assert.IsType<Idle>(brain.Current);
        Assert.Equal(new Int3(5, 1, 10), worker.Cell);
        allowed = true;
        Assert.True(s.RunUntil(() => worker.Shovelling, 10));
        allowed = false;
        s.Run(0.2);
        Assert.Null(worker.ShovelTarget);
        Assert.IsType<Idle>(brain.Current);
        Assert.False(Nav.IsStandable(s.World, Path[^1]));
    }

    [Fact]
    public void WorkCellsLeavesACellItCannotGetAtAndGoesOnWithTheNext()
    {
        var (s, worker, brain) = Street();
        // The nearest cell is boxed in by walls: no side to shovel it from.
        ushort brick = s.World.Materials.Id("brick");
        var shut = new Int3(7, 1, 14);
        s.World.SetFill(shut, s.World.Materials.Id("snow"), 255);
        for (int y = 1; y <= 3; y++)
        {
            s.World.SetFace(new(7, y, 14), Axis.X, brick); s.World.SetFace(new(8, y, 14), Axis.X, brick);
            s.World.SetFace(new(7, y, 14), Axis.Z, brick); s.World.SetFace(new(7, y, 15), Axis.Z, brick);
        }
        brain.Parameters = new NpcParameters { Cells = new[] { shut }.Concat(Path).ToArray() };
        s.Run(90);
        foreach (var cell in Path) Assert.True(Nav.IsStandable(s.World, cell), $"{cell} is not clear");
        Assert.False(Nav.IsStandable(s.World, shut));
    }

    [Theory]
    [InlineData(100)]
    [InlineData(500)]
    public void WorkCellsCarriesOnExactlyAfterASave(int before)
    {
        var (straight, _, _) = Street();
        for (int i = 0; i < before; i++) straight.Sim.Step();
        byte[] save = Saved(straight.World);
        var (resumed, _, _) = Street(populate: false);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(save));
        Assert.Equal(straight.Npcs.Brains[0].Behaviour<WorkCells>()!.Target, resumed.Npcs.Brains[0].Behaviour<WorkCells>()!.Target);
        for (int i = 0; i < 1500; i++)
        {
            straight.Sim.Step();
            resumed.Sim.Step();
            Assert.Equal(Where(straight.Sim), Where(resumed.Sim));
        }
        Assert.Equal(Saved(straight.World), Saved(resumed.World));
    }

    [Fact]
    public void StayWhileGoesToItsPlaceAndStaysWhileThereIsAReason()
    {
        bool storm = false;
        var s = Flat();
        var kind = s.Npcs.Register(new NpcArchetype
        {
            Name = "stroller",
            Behaviours = new Behaviour[]
            {
                new Patrol(), new StayWhile { Place = new Int3(30, 1, 30), Facing = West, Needed = _ => storm },
            },
        });
        var a = s.Guard("a", new(4, 1, 4), kind, new NpcParameters { Waypoints = Square(4, 4, 6) });
        var b = s.Guard("b", new(20, 1, 4), kind, new NpcParameters { Waypoints = Square(20, 4, 6), Post = new Int3(34, 1, 12) }); // a shelter of its own
        var (brainA, brainB) = (s.Npcs.BrainOf(a)!, s.Npcs.BrainOf(b)!);
        s.Run(3);
        Assert.IsType<Patrol>(brainA.Current);

        storm = true;
        Assert.True(s.RunUntil(() => brainA.Behaviour<StayWhile>()!.There && brainB.Behaviour<StayWhile>()!.There, 30));
        Assert.Equal((new Int3(30, 1, 30), new Int3(34, 1, 12)), (a.Cell, b.Cell));
        s.Run(5);
        Assert.Equal((new Int3(30, 1, 30), new Int3(34, 1, 12)), (a.Cell, b.Cell));
        Assert.Equal(West, a.Facing, 6);

        // Saved while sheltering: it is still sheltering after the load, and leaves when the storm is over.
        byte[] save = Saved(s.World);
        WorldSerializer.LoadInto(s.World, new MemoryStream(save));
        Assert.Equal(save, Saved(s.World));
        brainA = s.Npcs.BrainOf(a)!;
        Assert.True(brainA.Behaviour<StayWhile>()!.There);
        Assert.IsType<StayWhile>(brainA.Current);

        storm = false;
        Assert.True(s.RunUntil(() => brainA.Current is Patrol && a.Moving, 2));
        Assert.False(brainA.Behaviour<StayWhile>()!.There);
    }

    [Fact]
    public void AcknowledgeTurnsToSomebodyWhoComesNearOnceInAWhile()
    {
        var s = Flat();
        WallX(s.World, 20, 0, 39);
        var hero = s.Sim.Spawn("hero", new(30, 1, 10));
        int said = 0;
        bool inTheMood = true;
        var kind = s.Npcs.Register(new NpcArchetype
        {
            Name = "neighbour",
            Behaviours = new Behaviour[]
            {
                new Patrol(),
                new Acknowledge { Who = hero, Range = 5, Seconds = 2, CooldownSeconds = 10, When = (_, _) => inTheMood, OnAcknowledge = (_, _) => said++ },
            },
        });
        var npc = s.Sim.Spawn("npc", new(10, 1, 10));
        npc.Team = s.Sim.Factions.Define("street");
        var brain = s.Npcs.Add(npc, kind, new NpcParameters { Waypoints = new[] { new Waypoint(new(10, 1, 10)), new Waypoint(new(10, 1, 16)) } });
        var events = new List<string>();
        s.Npcs.Acknowledged += (a, who) => events.Add($"{a.Name} to {who.Name}");

        s.Run(3);
        Assert.Equal(0, said); // far away

        s.Sim.Teleport(hero, new(22, 1, 12));
        s.Run(1);
        Assert.Equal(0, said); // near enough, but behind the wall

        s.Sim.Teleport(hero, new(13, 1, 13));
        Assert.True(s.RunUntil(() => brain.Current is Acknowledge, 1));
        Assert.Equal(1, said);
        Assert.Equal(new[] { "npc to hero" }, events);
        s.Run(1);
        Assert.False(npc.Moving);
        Assert.Equal(Math.Atan2(hero.X - npc.X, hero.Z - npc.Z), npc.Facing, 6);

        // Saved in the middle of it: the moment and the pause after it are in the save.
        byte[] save = Saved(s.World);
        WorldSerializer.LoadInto(s.World, new MemoryStream(save));
        Assert.Equal(save, Saved(s.World));
        brain = s.Npcs.BrainOf(npc)!;
        Assert.IsType<Acknowledge>(brain.Current);

        Assert.True(s.RunUntil(() => brain.Current is Patrol, 2));
        s.Run(6);
        Assert.Equal(1, said); // the hero is still standing there; once was enough for now
        inTheMood = false;
        s.Run(6);
        Assert.Equal(1, said); // the pause is over, but the game says no
        inTheMood = true;
        Assert.True(s.RunUntil(() => said == 2, 1));

        // The same archetype, greeting whoever each NPC is given.
        var other = s.Sim.Spawn("other", new(30, 1, 30));
        var second = s.Sim.Spawn("second", new(32, 1, 30));
        second.Team = npc.Team;
        s.Npcs.Add(second, kind, new NpcParameters { Subject = other });
        Assert.True(s.RunUntil(() => events.Contains("second to other"), 1));
    }
}
