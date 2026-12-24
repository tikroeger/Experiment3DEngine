using Sim;
using Sim.Ai;

namespace Sim.Tests;

/// <summary>Cases found in review of the NPC layer: stale enemies, alarms, turn mode, queues, handlers that change things mid-step.</summary>
public class NpcReviewTests
{
    private const double East = Math.PI / 2;

    private static (Simulation Sim, NpcDirector Npcs, int Guards) Flat(int size = 40, ulong seed = 7)
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var npcs = sim.EnableNpcs(seed);
        int guards = sim.Factions.Define("guards");
        sim.Factions.Set(guards, Factions.Player, Relation.Hostile);
        return (sim, npcs, guards);
    }

    private static Agent Npc(Simulation sim, int team, Int3 cell, params Behaviour[] b) => Npc(sim, team, cell, new NpcArchetype { Behaviours = b });
    private static Agent Npc(Simulation sim, int team, Int3 cell, NpcArchetype a)
    {
        var g = sim.Spawn("npc" + sim.Agents.Count, cell);
        g.Team = team;
        sim.Npcs!.Add(g, a);
        return g;
    }

    private static void Run(Simulation sim, double seconds)
    {
        for (int i = 0; i < seconds * 60; i++) sim.Step();
    }

    private static void WallX(World w, int x, int z0, int z1)
    {
        for (int y = 1; y <= 3; y++) for (int z = z0; z <= z1; z++) w.SetFace(new(x, y, z), Axis.X, w.Materials.Id("brick"));
    }
    private static void WallZ(World w, int z, int x0, int x1)
    {
        for (int y = 1; y <= 3; y++) for (int x = x0; x <= x1; x++) w.SetFace(new(x, y, z), Axis.Z, w.Materials.Id("brick"));
    }

    // ---- stale targets, factions ----

    [Fact]
    public void PeaceEndsAPursuitInProgress()
    {
        var (sim, npcs, guards) = Flat();
        var thief = sim.Spawn("thief", new(12, 1, 10));
        var guard = Npc(sim, guards, new(5, 1, 10), new Idle { Facing = East }, new Pursue());
        guard.Facing = East;
        int caught = 0;
        for (int i = 0; i < 300 && npcs.BrainOf(guard)!.Threat == null; i++) sim.Step();
        Assert.NotNull(npcs.BrainOf(guard)!.Threat);
        sim.Factions.Set(guards, Factions.Player, Relation.Neutral);
        npcs.Caught += (_, _) => caught++;
        Run(sim, 60);
        sim.OrderMove(thief, new(35, 1, 35));
        Run(sim, 60);
        var b = npcs.BrainOf(guard)!;
        Assert.Null(b.Threat);
    }

    [Fact]
    public void AnAlarmDoesNotTurnAnNpcAgainstItsOwnTeam()
    {
        var (sim, npcs, guards) = Flat();
        int staff = sim.Factions.Define("staff");
        sim.Factions.Set(staff, guards, Relation.Ally);   // staff are friends of the guards...
        var prankster = sim.Spawn("prankster", new(15, 1, 10)); prankster.Team = 3;
        var colleague = Npc(sim, staff, new(20, 1, 12), new Idle());
        var worker = Npc(sim, staff, new(5, 1, 20), new Idle(), new Pursue());
        sim.Factions.Set(guards, staff, Relation.Hostile, mutual: false); // ...one-way: the guards turned on them
        var guard = Npc(sim, guards, new(10, 1, 10), new Idle());
        npcs.Shout(guard, 25, colleague, colleague.Cell);
        Run(sim, 0.5);
        var b = npcs.BrainOf(worker)!;
        Assert.Null(b.Threat);
    }

    [Fact]
    public void AnAlarmDoesNotMakeANeutralAgentAnEnemy()
    {
        var (sim, npcs, guards) = Flat();
        int staff = sim.Factions.Define("staff");
        sim.Factions.Set(staff, guards, Relation.Ally); // and neutral to the player
        var hero = sim.Spawn("hero", new(14, 1, 10));
        var guard = Npc(sim, guards, new(8, 1, 10), new NpcArchetype { ShoutLoudness = 25, Behaviours = new Behaviour[] { new Idle { Facing = East } } });
        guard.Facing = East;
        var clerk = Npc(sim, staff, new(8, 1, 18), new Idle(), new Pursue());
        Run(sim, 3);
        var b = npcs.BrainOf(clerk)!;
        Assert.Null(b.Threat);
    }

    [Fact]
    public void AnAlarmAboutSomebodyHalfNoticedCounts()
    {
        var (sim, npcs, guards) = Flat();
        npcs.Light = new LightMap(sim.World, 0);
        var thief = sim.Spawn("thief", new(15, 1, 10));
        var guard = Npc(sim, guards, new(5, 1, 10), new Idle { Facing = East }, new Pursue());
        guard.Facing = East;
        Run(sim, 0.3);
        var b = npcs.BrainOf(guard)!;
        Assert.True(b.PerceptOf(thief) is { Visible: true, Detected: false });
        b.Reveal(thief, thief.Cell);
        Assert.True(b.PerceptOf(thief)!.Detected);
    }

    // ---- turn mode ----

    [Fact]
    public void RestartingTurnModeWhenAnNpcsTurnEndsDoesNotFreezeTheRound()
    {
        var (sim, npcs, guards) = Flat();
        var hero = sim.Spawn("hero", new(30, 1, 30));
        var guard = Npc(sim, guards, new(5, 1, 5), new Idle());
        guard.Initiative = 10;
        bool restarted = false;
        sim.TurnEnded += a =>
        {
            if (a != guard || restarted) return;
            restarted = true;
            sim.LeaveTurnMode();
            sim.EnterTurnMode();
        };
        sim.EnterTurnMode();
        Run(sim, 60);
        Assert.True(restarted);
        Assert.Same(hero, sim.ActiveAgent);
    }

    [Fact]
    public void AStunnedNpcDoesNotFreezeTheRound()
    {
        var (sim, npcs, guards) = Flat();
        var hero = sim.Spawn("hero", new(30, 1, 30));
        hero.Initiative = 10;
        var guard = Npc(sim, guards, new(5, 1, 5), new Idle());
        npcs.BrainOf(guard)!.Enabled = false;
        sim.EnterTurnMode();
        Run(sim, 0.1);
        sim.EndTurn();
        Run(sim, 60);
        Assert.Same(hero, sim.ActiveAgent);
    }

    [Fact]
    public void AnEnemyStandingInPlainViewIsNoticedAfterAFewRounds()
    {
        var (sim, npcs, guards) = Flat();
        var hero = sim.Spawn("hero", new(8, 1, 5));
        hero.Initiative = 10;
        var guard = Npc(sim, guards, new(5, 1, 5), new Idle { Facing = East }, new Investigate(), new Pursue());
        guard.Facing = East;
        sim.EnterTurnMode();
        for (int r = 0; r < 50; r++)
        {
            for (int i = 0; i < 600 && sim.ActiveAgent != hero; i++) sim.Step();
            sim.EndTurn();
        }
        var b = npcs.BrainOf(guard)!;
        Assert.Equal(AlertLevel.Alert, b.Alert);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(60)]
    public void IdleTicksDoNotChangeWhatAnNpcKnowsOnItsTurn(int idleTicks)
    {
        var (sim, npcs, guards) = Flat(120);
        var hero = sim.Spawn("hero", new(100, 1, 100));
        hero.Initiative = 10;
        var far = Npc(sim, guards, new(5, 1, 5), new Idle());
        var guard = Npc(sim, guards, new(60, 1, 60), new Idle(), new Investigate());
        guard.Initiative = 5;
        sim.EnterTurnMode();
        Run(sim, 0.1);
        for (int i = 0; i < 12; i++) sim.EmitNoise(new Vec3d(8.5, 1.5, 5.5 + i % 3), 8);
        sim.EmitNoise(new Vec3d(66.5, 1.5, 60.5), 10);
        for (int i = 0; i < idleTicks; i++) sim.Step(); // the player thinks
        sim.EndTurn();
        for (int i = 0; i < 1200 && sim.ActiveAgent != hero; i++) sim.Step();
        Assert.NotEqual(new Int3(60, 1, 60), guard.Cell);
    }

    // ---- budgets, queues ----

    [Fact]
    public void NoisesAreHeardWithinASecondWhenThereAreMany()
    {
        var (sim, npcs, guards) = Flat();
        Npc(sim, guards, new(5, 1, 5), new Idle());
        var made = new Dictionary<double, long>();
        long worst = 0;
        npcs.NoiseHeard += (_, n, _) => worst = Math.Max(worst, sim.Tick - made[n.Loudness]);
        double loud = 10;
        for (int t = 0; t < 1200; t++)
        {
            for (int k = 0; k < 8; k++) { loud += 1e-6; made[loud] = sim.Tick; sim.EmitNoise(new Vec3d(9.5, 1.5, 5.5), loud); }
            sim.Step();
        }
        Assert.True(worst <= 60);
    }

    [Fact]
    public void TwoCrowdsOnTheMoveAreHeardWithinASecond()
    {
        var (sim, npcs, guards) = Flat(100);
        for (int i = 0; i < 120; i++) Npc(sim, guards, new(5 + i % 12 * 7, 1, 5 + i / 12 * 8), new NpcArchetype { Senses = new() { ViewRange = 0.1, ProximityRange = 0 }, Behaviours = new Behaviour[] { new Idle() } });
        var walkers = new List<Agent>();
        for (int i = 0; i < 120; i++) walkers.Add(sim.Spawn("w" + i, new(8 + i % 12 * 7, 1, 8 + i / 12 * 8)));
        // A noise's age shows in how far its maker has moved on since.
        double worst = 0;
        npcs.NoiseHeard += (_, n, _) => worst = Math.Max(worst, Math.Sqrt(Math.Pow(n.Source!.X - n.Position.X, 2) + Math.Pow(n.Source.Z - n.Position.Z, 2)));
        for (int t = 0; t < 1800; t++)
        {
            foreach (var w in walkers)
                if (!w.Moving) sim.OrderMove(w, new(w.Cell.X, 1, w.Cell.Z < 50 ? 95 : 3));
            sim.Step();
        }
        Assert.True(worst < 3.2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMoveStillQueuedIsNotCarriedOutAfterTheBrainIsSwitchedOff(bool joinPlayer)
    {
        var (sim, npcs, guards) = Flat();
        for (int i = 0; i < 90; i++) // a crowd setting off fills the queue (default budget)
            Npc(sim, guards, new(i % 30, 1, 10 + i / 30), new Patrol { Waypoints = new[] { new Waypoint(new(i % 30, 1, 35)) } });
        var guard = Npc(sim, guards, new(5, 1, 5), new Patrol { Waypoints = new[] { new Waypoint(new(5, 1, 30)) } });
        Run(sim, 0.2);
        Assert.True(npcs.BrainOf(guard)!.Driven);
        Assert.False(guard.Moving); // still waiting its turn in the queue
        if (joinPlayer) guard.Team = Factions.Player; else npcs.BrainOf(guard)!.Enabled = false;
        Assert.True(sim.OrderMove(guard, new(20, 1, 5))); // the player or a cutscene takes over
        Run(sim, 1);
        Assert.Equal(new Int3(20, 1, 5), guard.Goal);
    }

    [Fact]
    public void AMoveQueueOfABusyCrowdKeepsServingEverybody()
    {
        var (sim, npcs, guards) = Flat(60);
        var arrived = new Dictionary<int, int>();
        npcs.WaypointReached += (a, _) => arrived[a.Id] = arrived.GetValueOrDefault(a.Id) + 1;
        for (int i = 0; i < 200; i++)
        {
            var c = new Int3(2 + i % 20 * 2, 1, 2 + i / 20 * 5);
            Npc(sim, guards, c, new Patrol { Waypoints = new[] { new Waypoint(c), new Waypoint(c + new Int3(1, 0, 0)) } });
        }
        Run(sim, 30);
        Assert.Equal(200, arrived.Count);
        Assert.True(arrived.Values.Min() * 2 >= arrived.Values.Max());
    }

    // ---- handlers, approach ----

    [Fact]
    public void AFootstepHandlerMaySpawnAnAgent()
    {
        var (sim, npcs, guards) = Flat();
        var hero = sim.Spawn("hero", new(5, 1, 5));
        Npc(sim, guards, new(30, 1, 30), new Idle());
        bool done = false;
        sim.NoiseEmitted += _ => { if (!done) { done = true; sim.Spawn("reinforcement", new(20, 1, 20)); } };
        sim.OrderMove(hero, new(10, 1, 5));
        var ex = Record.Exception(() => Run(sim, 2));
        Assert.True(done);
        Assert.Null(ex);
    }

    [Fact]
    public void AnNpcWalksRoundToTheSideOfATargetItCanReach()
    {
        var (sim, npcs, guards) = Flat();
        var w = sim.World;
        w.SetSolidBox(new(10, 1, 10), new(10, 2, 10), w.Materials.Id("stone")); // a machine
        // The cell north of it is a closed cupboard; the other three sides are open.
        WallX(w, 10, 11, 11); WallX(w, 11, 11, 11); WallZ(w, 12, 10, 10);
        int used = 0;
        var worker = Npc(sim, guards, new(10, 1, 20), new GoToAndInteract { Target = _ => new Int3(10, 1, 10), Interact = (_, _) => used++ });
        Assert.NotNull(Nav.FindPath(w, worker.Cell, new(10, 1, 9)));
        Run(sim, 60);
        Assert.True(used > 0);
    }

    // ---- one per topic the author is already reworking ----

    [Fact]
    public void FleeTriesMoreThanTwoUnreachableSpots()
    {
        var (sim, npcs, guards) = Flat();
        WallX(sim.World, 17, 0, 39);
        sim.Spawn("wolf", new(23, 1, 20));
        var sheep = Npc(sim, guards, new(19, 1, 20), new Idle { Facing = East }, new Flee());
        sheep.Facing = East;
        Run(sim, 20);
        Assert.NotEqual(new Int3(19, 1, 20), sheep.Cell);
    }

    [Fact]
    public void APatrolWithNoReachableWaypointDoesNotSearchAllTheTime()
    {
        var (sim, npcs, guards) = Flat();
        WallX(sim.World, 20, 0, 39);
        Npc(sim, guards, new(5, 1, 5), new Patrol { Waypoints = new[] { new Waypoint(new(30, 1, 5)), new Waypoint(new(30, 1, 30)) } });
        Run(sim, 20);
        Assert.True(npcs.PathSearches <= 20);
    }

    [Fact]
    public void ABootedPursuerFollowsIntoDeepSnow()
    {
        var (sim, npcs, guards) = Flat();
        ushort snow = sim.World.Materials.Id("snow");
        for (int x = 0; x < 40; x++) for (int z = 0; z < 40; z++) sim.World.SetFill(new(x, 1, z), snow, 130);
        var thief = sim.Spawn("thief", new(12, 1, 10));
        var guard = Npc(sim, guards, new(5, 1, 10), new Idle { Facing = East }, new Pursue());
        guard.WadeBonus = 100; guard.Facing = East;
        Assert.NotNull(Nav.FindPath(sim.World, guard.Cell, new(11, 1, 10), wadeBonus: 100));
        Run(sim, 20);
        Assert.True(guard.Cell.X > 8);
    }

    // ---- further cases of the same kinds ----

    [Fact]
    public void PeaceIsNoticedAsGivingUpAndAChangeOfSidesToo()
    {
        var (sim, npcs, guards) = Flat();
        var thief = sim.Spawn("thief", new(12, 1, 10));
        var guard = Npc(sim, guards, new(5, 1, 10), new Idle { Post = new Int3(5, 1, 10), Facing = East }, new Pursue());
        guard.Facing = East;
        var b = npcs.BrainOf(guard)!;
        var gaveUp = new List<Agent>();
        npcs.GaveUp += (_, t) => gaveUp.Add(t);
        for (int i = 0; i < 300 && b.Threat == null; i++) sim.Step();
        Assert.NotNull(b.Threat);

        thief.Team = guards; // the thief was a guard in disguise
        Run(sim, 0.5);
        Assert.Null(b.Threat);
        Assert.Null(b.PerceptOf(thief));
        Assert.Equal(AlertLevel.Calm, b.Alert);
        Assert.Equal(new[] { thief }, gaveUp);
        Run(sim, 5);
        Assert.IsType<Idle>(b.Current);
        Assert.Equal(new Int3(5, 1, 10), guard.Cell);
        Assert.False(b.Reveal(thief, thief.Cell));
        Assert.Null(b.Threat);
    }

    [Fact]
    public void WhatAnNpcNoticesOverTheRoundsDoesNotDependOnHowLongThePlayerThinks()
    {
        (double Awareness, long Clock) Play(int idle)
        {
            var (sim, npcs, guards) = Flat();
            npcs.Light = new LightMap(sim.World, 0);
            var hero = sim.Spawn("hero", new(13, 1, 5));
            hero.Initiative = 10;
            var guard = Npc(sim, guards, new(5, 1, 5), new Idle { Facing = East });
            guard.Facing = East;
            sim.EnterTurnMode();
            for (int r = 0; r < 3; r++)
            {
                for (int i = 0; i < idle; i++) sim.Step();
                sim.EndTurn();
                for (int i = 0; i < 600 && sim.ActiveAgent != hero; i++) sim.Step();
            }
            return (npcs.BrainOf(guard)!.AwarenessOf(hero), npcs.Clock);
        }

        var quick = Play(0);
        Assert.InRange(quick.Awareness, 0.1, 0.9); // three turns of two seconds each, in the dark
        Assert.Equal(0, quick.Clock);               // nobody ever moved
        Assert.Equal(quick, Play(1));
        Assert.Equal(quick, Play(137));
    }

    [Fact]
    public void FootstepsOfOneWalkerWaitingToBeHeardAreMergedAndOldNoisesExpire()
    {
        var (sim, npcs, guards) = Flat();
        var guard = Npc(sim, guards, new(10, 1, 13), new Idle { Facing = East });
        guard.Facing = East;
        var hero = sim.Spawn("hero", new(4, 1, 10));
        var heard = new List<Noise>();
        npcs.NoiseHeard += (_, n, _) => heard.Add(n);

        npcs.MaxSoundsPerTick = 0; // nothing gets through for now
        sim.OrderMove(hero, new(9, 1, 10));
        for (int i = 0; i < 600 && hero.Cell.X < 8; i++) sim.Step();
        npcs.MaxSoundsPerTick = 4;
        sim.Step();
        Assert.Single(heard);                       // four cells walked, one footstep heard:
        Assert.Equal(hero.Cell.X, heard[0].Position.Cell.X); // the latest
        Assert.Equal(0, npcs.NoisesDropped);

        Run(sim, 2);
        heard.Clear();
        npcs.MaxSoundsPerTick = 0;
        sim.EmitNoise(new Vec3d(10.5, 1.5, 10.5), 12);
        Run(sim, 1);
        npcs.MaxSoundsPerTick = 4;
        Run(sim, 0.2);
        Assert.Empty(heard);                        // a second old: nobody turns round for that
        Assert.Equal(1, npcs.NoisesDropped);

        npcs.MaxSoundsPerTick = 0;
        npcs.MaxQueuedNoises = 5;
        for (int i = 0; i < 20; i++) sim.EmitNoise(new Vec3d(10.5, 1.5, 10.5), 12 + i);
        npcs.MaxSoundsPerTick = 100;
        sim.Step();
        Assert.Equal(new[] { 27.0, 28, 29, 30, 31 }, heard.Select(n => n.Loudness)); // the newest five
        Assert.Equal(16, npcs.NoisesDropped);
    }

    [Fact]
    public void HandlersMayAddAndRemoveBrainsWhileTheDirectorGoesRound()
    {
        var (sim, npcs, guards) = Flat();
        var archetype = new NpcArchetype
        {
            ThinkInterval = 1,
            ShoutLoudness = 20,
            Behaviours = new Behaviour[] { new Wander { Centre = new(20, 1, 20), Radius = 10, PauseMin = 0, PauseMax = 0.2 }, new Investigate(), new Pursue() },
        };
        var all = new List<Agent>();
        for (int i = 0; i < 12; i++) all.Add(Npc(sim, guards, new(10 + i * 2, 1, 20), archetype));
        var hero = sim.Spawn("hero", new(20, 1, 16));
        int n = 0;
        void Shuffle(Agent a)
        {
            switch (n++ % 4)
            {
                case 0: npcs.Remove(a); break;
                case 1: npcs.Remove(all[n % all.Count]); break;
                case 2: npcs.Add(all[n % all.Count], archetype); break;
                case 3: all.Add(Npc(sim, guards, new(10 + n % 20, 1, 24), archetype)); break;
            }
        }
        npcs.BehaviourChanged += (a, _, _) => Shuffle(a);
        npcs.AlertChanged += (a, _, _) => Shuffle(a);
        npcs.TargetSpotted += (a, _) => Shuffle(a);
        npcs.NoiseHeard += (a, _, _) => Shuffle(a);
        npcs.WaypointReached += (a, _) => Shuffle(a);
        sim.NoiseEmitted += noise => { if (n % 7 == 0 && noise.Source != null) Shuffle(noise.Source); };

        var ex = Record.Exception(() =>
        {
            for (int t = 0; t < 1200; t++)
            {
                if (t % 120 == 0) sim.OrderMove(hero, new(10 + t / 120 * 2, 1, 16 + t / 120 % 3 * 4));
                if (t == 600) sim.EnterTurnMode();
                if (t > 600 && sim.ActiveAgent == hero && t % 30 == 0) sim.EndTurn();
                sim.Step();
            }
        });
        Assert.Null(ex);
        Assert.True(n > 50, $"only {n} changes made");
        // Brains stay in order of agent id, one per agent.
        Assert.Equal(npcs.Brains.Select(b => b.Agent.Id).OrderBy(i => i).Distinct(), npcs.Brains.Select(b => b.Agent.Id));
    }

    [Fact]
    public void ATargetWithNoSideThatCanBeReachedIsNotSearchedForAllTheTime()
    {
        var (sim, npcs, guards) = Flat();
        // A machine inside a sealed room.
        sim.World.SetSolid(new(20, 1, 20), sim.World.Materials.Id("stone"));
        WallX(sim.World, 18, 18, 22); WallX(sim.World, 23, 18, 22);
        WallZ(sim.World, 18, 18, 22); WallZ(sim.World, 23, 18, 22);
        int used = 0;
        var worker = Npc(sim, guards, new(10, 1, 20), new GoToAndInteract { Target = _ => new Int3(20, 1, 20), Interact = (_, _) => used++ });
        Run(sim, 20);
        Assert.Equal(0, used);
        Assert.Equal(new Int3(10, 1, 20), worker.Cell);
        Assert.InRange(npcs.PathSearches, 4, 4 * 10); // each of the four sides, once every two seconds or so
    }

    [Fact]
    public void ADisabledBrainDropsTheWalkItHadAskedForAndTakesNoMoreNotice()
    {
        var (sim, npcs, guards) = Flat();
        npcs.MaxPathsPerTick = 0;
        var guard = Npc(sim, guards, new(5, 1, 5), new Patrol { Waypoints = new[] { new Waypoint(new(5, 1, 30)) } });
        Run(sim, 0.5);
        npcs.BrainOf(guard)!.Enabled = false;
        npcs.MaxPathsPerTick = 2;
        Run(sim, 1);
        Assert.False(guard.Moving);
        Assert.Equal(0, npcs.PathSearches);

        npcs.BrainOf(guard)!.Enabled = true;
        Run(sim, 1);
        Assert.True(guard.Moving);

        // Taking the brain off altogether does the same.
        var other = Npc(sim, guards, new(8, 1, 5), new Patrol { Waypoints = new[] { new Waypoint(new(8, 1, 30)) } });
        npcs.MaxPathsPerTick = 0;
        Run(sim, 0.5);
        npcs.Remove(other);
        npcs.MaxPathsPerTick = 2;
        Run(sim, 1);
        Assert.False(other.Moving);
    }
}
