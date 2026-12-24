using System.Globalization;
using System.Text;
using Sim;
using Sim.Ai;

namespace Sim.Tests;

public class NpcTests
{
    private const double East = Math.PI / 2;  // facing +X
    private const double West = -Math.PI / 2; // facing -X

    private sealed class Scene
    {
        public required Simulation Sim;
        public required NpcDirector Npcs;
        public int Guards;

        public Agent Guard(string name, Int3 cell, NpcArchetype archetype)
        {
            var a = Sim.Spawn(name, cell);
            a.Team = Guards;
            Npcs.Add(a, archetype);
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

    /// <summary>A flat stone floor with a guard faction hostile to the player.</summary>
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

    /// <summary>A thin wall three cells high on the plane x = <paramref name="x"/>, from z0 to z1.</summary>
    private static void WallX(World w, int x, int z0, int z1)
    {
        ushort brick = w.Materials.Id("brick");
        for (int y = 1; y <= 3; y++)
        for (int z = z0; z <= z1; z++)
            w.SetFace(new(x, y, z), Axis.X, brick);
    }

    private static void WallZ(World w, int z, int x0, int x1)
    {
        ushort brick = w.Materials.Id("brick");
        for (int y = 1; y <= 3; y++)
        for (int x = x0; x <= x1; x++)
            w.SetFace(new(x, y, z), Axis.Z, brick);
    }

    private static void DoorX(World w, int x, int z)
    {
        w.SetFace(new(x, 1, z), Axis.X, 0);
        w.SetFace(new(x, 2, z), Axis.X, 0);
    }

    private static NpcArchetype Sentry(Int3 post, double facing, SenseConfig? senses = null, double shout = 0) => new()
    {
        Name = "sentry",
        Senses = senses ?? SenseConfig.Default,
        ShoutLoudness = shout,
        Behaviours = new Behaviour[] { new Idle { Post = post, Facing = facing }, new Investigate(), new Pursue() },
    };

    private static double Distance(Agent a, Agent b) =>
        Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    // ---- factions ----

    [Fact]
    public void AgentsStartOnThePlayersTeamAndTeamsAreNeutralUntilSet()
    {
        var sim = new Simulation(new World(MaterialTable.CreateDefault()));
        Assert.Equal(Factions.Player, new Agent { Id = 0, Name = "a" }.Team);
        var f = sim.Factions;
        int guards = f.Define("guards"), staff = f.Define("staff");
        Assert.Equal(guards, f.Define("guards"));
        Assert.Equal("guards", f.NameOf(guards));
        Assert.Equal("player", f.NameOf(Factions.Player));
        Assert.Equal(Relation.Ally, f.Get(guards, guards));
        Assert.Equal(Relation.Neutral, f.Get(guards, staff));

        f.Set(guards, Factions.Player, Relation.Hostile);
        Assert.True(f.AreHostile(guards, Factions.Player));
        Assert.True(f.AreHostile(Factions.Player, guards));

        f.Set(staff, Factions.Player, Relation.Hostile, mutual: false);
        Assert.True(f.AreHostile(staff, Factions.Player));
        Assert.Equal(Relation.Neutral, f.Get(Factions.Player, staff));
    }

    // ---- patrol ----

    [Fact]
    public void PatrolVisitsWaypointsInOrder()
    {
        var s = Flat();
        var points = new[] { new Int3(5, 1, 5), new Int3(11, 1, 5), new Int3(11, 1, 10) };
        var visited = new List<int>();
        s.Npcs.WaypointReached += (_, i) => visited.Add(i);
        var guard = s.Guard("guard", points[0], new NpcArchetype
        {
            Behaviours = new Behaviour[] { new Patrol { Waypoints = points.Select(p => new Waypoint(p)).ToArray() } },
        });

        var seen = new List<Int3>();
        s.Run(20, () =>
        {
            if (!guard.Moving && points.Contains(guard.Cell) && (seen.Count == 0 || seen[^1] != guard.Cell)) seen.Add(guard.Cell);
        });

        Assert.True(visited.Count >= 7, $"only {visited.Count} waypoints reached");
        Assert.Equal(new[] { 0, 1, 2, 0, 1, 2, 0 }, visited.Take(7));
        Assert.Equal(new[] { points[0], points[1], points[2], points[0] }, seen.Take(4));
        Assert.Equal(AlertLevel.Calm, s.Npcs.BrainOf(guard)!.Alert);
    }

    [Fact]
    public void PatrolWaitsAtAWaypointFacingAsToldAndCanGoBackAndForth()
    {
        var s = Flat();
        var visited = new List<(int Index, long Tick)>();
        s.Npcs.WaypointReached += (_, i) => visited.Add((i, s.Sim.Tick));
        var guard = s.Guard("guard", new(5, 1, 5), new NpcArchetype
        {
            Behaviours = new Behaviour[]
            {
                new Patrol
                {
                    Loop = false,
                    Waypoints = new[]
                    {
                        new Waypoint(new(5, 1, 5)), new Waypoint(new(8, 1, 5), Wait: 2, Facing: 0), new Waypoint(new(11, 1, 5)),
                    },
                },
            },
        });

        s.RunUntil(() => visited.Count == 2, 10);
        s.Run(1);
        Assert.Equal(new Int3(8, 1, 5), guard.Cell);
        Assert.False(guard.Moving);
        Assert.Equal(0, guard.Facing, 6);

        s.RunUntil(() => visited.Count >= 6, 30);
        Assert.Equal(new[] { 0, 1, 2, 1, 0, 1 }, visited.Take(6).Select(v => v.Index));
        // Three cells take about a second; the two-second wait comes on top.
        Assert.True(visited[2].Tick - visited[1].Tick >= 170, $"left after {visited[2].Tick - visited[1].Tick} ticks");
    }

    // ---- sight ----

    /// <summary>A sentry at (10, 20) looking east while the player walks north to south past it at x = <paramref name="walkX"/>.</summary>
    private static (Scene S, Agent Guard, Agent Player, List<Agent> Spotted, double MaxAwareness) WalkPast(
        int walkX, bool wall = false, byte ambient = 0, bool lamp = true)
    {
        var s = Flat();
        if (wall) WallX(s.Sim.World, 13, 0, 39);
        var light = new LightMap(s.Sim.World, ambient);
        if (lamp) light.AddLight(new Int3(walkX, 3, 20), 12, 255);
        s.Npcs.Light = light;

        var guard = s.Guard("guard", new(10, 1, 20), Sentry(new(10, 1, 20), East));
        var player = s.Sim.Spawn("thief", new(walkX, 1, 13));
        player.FootstepLoudness = 0; // this is about eyes only
        var spotted = new List<Agent>();
        s.Npcs.TargetSpotted += (_, t) => spotted.Add(t);

        s.Run(0.5);
        Assert.True(s.Sim.OrderMove(player, new Int3(walkX, 1, 27)));
        double max = 0;
        s.Run(6, () => max = Math.Max(max, s.Npcs.BrainOf(guard)!.AwarenessOf(player)));
        Assert.Equal(new Int3(walkX, 1, 27), player.Cell);
        return (s, guard, player, spotted, max);
    }

    [Fact]
    public void GuardNoticesSomebodyWalkingThroughItsLitViewCone()
    {
        var (s, guard, player, spotted, _) = WalkPast(16);
        Assert.Equal(new[] { player }, spotted);
        var brain = s.Npcs.BrainOf(guard)!;
        Assert.Equal(AlertLevel.Alert, brain.Alert);
        Assert.True(brain.PerceptOf(player)!.Detected);
        Assert.IsType<Pursue>(brain.Current);
    }

    [Fact]
    public void GuardDoesNotNoticeSomebodyBehindAWall()
    {
        var (s, guard, _, spotted, max) = WalkPast(16, wall: true);
        Assert.Empty(spotted);
        Assert.Equal(0, max);
        Assert.Equal(AlertLevel.Calm, s.Npcs.BrainOf(guard)!.Alert);
        Assert.Equal(new Int3(10, 1, 20), guard.Cell);
    }

    [Fact]
    public void GuardDoesNotNoticeSomebodyBehindItsBack()
    {
        var (s, guard, _, spotted, max) = WalkPast(5);
        Assert.Empty(spotted);
        Assert.Equal(0, max);
        Assert.Equal(AlertLevel.Calm, s.Npcs.BrainOf(guard)!.Alert);
        Assert.Equal(East, guard.Facing, 6);
    }

    [Fact]
    public void GuardFeelsSomebodyRightBehindIt()
    {
        var s = Flat();
        var guard = s.Guard("guard", new(10, 1, 20), Sentry(new(10, 1, 20), East));
        var player = s.Sim.Spawn("thief", new(9, 1, 20));
        Assert.True(s.RunUntil(() => s.Npcs.BrainOf(guard)!.Threat?.Target == player, 3));
    }

    private static int TicksToDetect(int distance, byte ambient)
    {
        var s = Flat();
        s.Npcs.Light = new LightMap(s.Sim.World, ambient);
        var guard = s.Guard("guard", new(5, 1, 20), new NpcArchetype { Behaviours = new Behaviour[] { new Idle { Facing = East } } });
        s.Run(0.2); // let it turn to face east first
        var player = s.Sim.Spawn("thief", new(5 + distance, 1, 20));
        var brain = s.Npcs.BrainOf(guard)!;
        int start = (int)s.Sim.Tick;
        Assert.True(s.RunUntil(() => brain.PerceptOf(player) is { Detected: true }, 120), "never detected");
        return (int)s.Sim.Tick - start;
    }

    [Fact]
    public void AwarenessFillsMoreSlowlyInTheDarkAndAtRange()
    {
        int nearLit = TicksToDetect(4, 255), nearDark = TicksToDetect(4, 0);
        int farLit = TicksToDetect(12, 255), dim = TicksToDetect(4, 90);

        Assert.InRange(nearLit, 12, 60);         // about half a second: not instant, not slow
        Assert.True(dim > nearLit * 2, $"dim {dim} vs lit {nearLit}");
        Assert.True(nearDark > nearLit * 6, $"dark {nearDark} vs lit {nearLit}");
        Assert.True(farLit > nearLit * 2, $"far {farLit} vs near {nearLit}");
    }

    [Fact]
    public void AGlimpseInTheDarkIsNotDetectionAndFadesAgain()
    {
        var s = Flat();
        s.Npcs.Light = new LightMap(s.Sim.World, 0);
        var guard = s.Guard("guard", new(5, 1, 20), new NpcArchetype { Behaviours = new Behaviour[] { new Idle { Facing = East } } });
        s.Run(0.2);
        var player = s.Sim.Spawn("thief", new(11, 1, 20));
        var brain = s.Npcs.BrainOf(guard)!;

        s.Run(1);
        double glimpse = brain.AwarenessOf(player);
        Assert.InRange(glimpse, 0.05, 0.39);
        Assert.False(brain.PerceptOf(player)!.Detected);
        Assert.Equal(AlertLevel.Calm, brain.Alert);

        s.Sim.Teleport(player, new Int3(1, 1, 20)); // behind the guard
        s.Run(0.5);
        Assert.InRange(brain.AwarenessOf(player), 0.001, glimpse - 0.05);
        s.Run(3);
        Assert.Null(brain.PerceptOf(player));
    }

    [Fact]
    public void HalfNoticedSomebodyMakesAGuardSuspiciousAndGoLook()
    {
        var s = Flat();
        s.Npcs.Light = new LightMap(s.Sim.World, 0);
        var guard = s.Guard("guard", new(5, 1, 20), Sentry(new(5, 1, 20), East));
        s.Run(0.2);
        var player = s.Sim.Spawn("thief", new(11, 1, 20));
        var brain = s.Npcs.BrainOf(guard)!;
        var levels = new List<AlertLevel>();
        s.Npcs.AlertChanged += (_, _, now) => levels.Add(now);

        Assert.True(s.RunUntil(() => brain.Alert == AlertLevel.Suspicious, 10));
        Assert.Equal(InterestKind.Glimpse, brain.Interest!.Kind);
        Assert.Equal(player.Cell, brain.Interest.Cell);
        // Walking over to look brings it close enough to be sure.
        Assert.True(s.RunUntil(() => brain.Alert == AlertLevel.Alert, 10));
        Assert.Equal(new[] { AlertLevel.Suspicious, AlertLevel.Alert }, levels);
        Assert.True(guard.Cell.X > 5);
    }

    // ---- hearing ----

    [Fact]
    public void ANoiseDrawsAnInvestigationAndThenThePatrolResumes()
    {
        var s = Flat();
        var visited = new List<int>();
        s.Npcs.WaypointReached += (_, i) => visited.Add(i);
        var guard = s.Guard("guard", new(5, 1, 5), new NpcArchetype
        {
            Behaviours = new Behaviour[]
            {
                new Patrol { Waypoints = new[] { new Waypoint(new(5, 1, 5), 1), new Waypoint(new(12, 1, 5), 1) } },
                new Investigate { LookSeconds = 3 },
            },
        });
        var brain = s.Npcs.BrainOf(guard)!;
        var heard = new List<(Noise Noise, double Loudness)>();
        var levels = new List<AlertLevel>();
        s.Npcs.NoiseHeard += (_, n, l) => heard.Add((n, l));
        s.Npcs.AlertChanged += (_, _, now) => levels.Add(now);

        s.Run(1);
        var where = new Int3(8, 1, 16);
        s.Sim.EmitNoise(new Vec3d(8.5, 1.5, 16.5), 16);
        s.Run(0.2);
        Assert.Single(heard);
        Assert.Equal(where, heard[0].Noise.Position.Cell);
        Assert.InRange(heard[0].Loudness, 1, 8);
        Assert.Equal(AlertLevel.Suspicious, brain.Alert);
        Assert.IsType<Investigate>(brain.Current);
        Assert.Equal(where, brain.Interest!.Cell);

        Assert.True(s.RunUntil(() => guard.Cell == where && !guard.Moving, 10), "never got to the noise");
        double facing = guard.Facing;
        bool lookedAround = false;
        visited.Clear();
        Assert.True(s.RunUntil(() =>
        {
            lookedAround |= guard.Cell == where && Math.Abs(guard.Facing - facing) > 0.01;
            return brain.Current is Patrol;
        }, 6), "never went back to patrolling");
        Assert.True(lookedAround);
        Assert.Equal(AlertLevel.Calm, brain.Alert);
        Assert.Null(brain.Interest);
        Assert.Equal(new[] { AlertLevel.Suspicious, AlertLevel.Calm }, levels);

        Assert.True(s.RunUntil(() => visited.Count >= 2, 20), "patrol did not resume");
    }

    [Fact]
    public void NoiseOutOfEarshotOrFromAnAllyIsIgnored()
    {
        var s = Flat();
        var guard = s.Guard("guard", new(5, 1, 5), Sentry(new(5, 1, 5), East));
        var mate = s.Guard("mate", new(30, 1, 30), Sentry(new(30, 1, 30), East));
        int heard = 0;
        s.Npcs.NoiseHeard += (_, _, _) => heard++;

        s.Sim.EmitNoise(new Vec3d(20.5, 1.5, 5.5), 10);              // 15 m away
        s.Sim.EmitNoise(new Vec3d(8.5, 1.5, 5.5), 10, source: mate); // an ally dropping something
        s.Run(0.5);
        Assert.Equal(0, heard);
        Assert.Equal(0, s.Npcs.SoundSearches); // the far one was settled by distance alone
        Assert.Equal(AlertLevel.Calm, s.Npcs.BrainOf(guard)!.Alert);

        var emitted = new List<Noise>();
        s.Sim.NoiseEmitted += emitted.Add;
        s.Sim.EmitNoise(new Vec3d(8.5, 1.5, 5.5), 10);
        s.Run(0.1);
        Assert.Equal(1, heard);
        Assert.Single(emitted);
    }

    [Fact]
    public void FootstepsBehindAGuardAreHeardUnlessTheWalkerIsSilent()
    {
        foreach (double loudness in new[] { 5.0, 0.0 })
        {
            var s = Flat();
            var guard = s.Guard("guard", new(10, 1, 20), Sentry(new(10, 1, 20), East));
            var player = s.Sim.Spawn("thief", new(7, 1, 14));
            player.FootstepLoudness = loudness;
            var heard = new List<Noise>();
            s.Npcs.NoiseHeard += (_, n, _) => heard.Add(n);
            s.Run(0.3);
            s.Sim.OrderMove(player, new Int3(7, 1, 20));
            bool suspicious = s.RunUntil(() => s.Npcs.BrainOf(guard)!.Alert != AlertLevel.Calm, 2.2);

            if (loudness > 0)
            {
                Assert.True(suspicious);
                Assert.All(heard, n => Assert.Equal(NoiseKind.Footstep, n.Kind));
                Assert.Same(player, heard[0].Source);
            }
            else
            {
                Assert.False(suspicious);
                Assert.Empty(heard);
            }
        }
    }

    // ---- pursuit ----

    [Fact]
    public void PursuitFollowsThroughADoorwayThenSearchesAndGivesUp()
    {
        var s = Flat(60);
        WallX(s.Sim.World, 20, 0, 59);
        DoorX(s.Sim.World, 20, 20);
        var post = new Int3(10, 1, 20);
        var guard = s.Guard("guard", post, new NpcArchetype
        {
            Senses = new SenseConfig { ViewRange = 10 },
            ReactionSeconds = 0, // the thief gets no head start here
            Behaviours = new Behaviour[] { new Idle { Post = post, Facing = East }, new Pursue { SearchSeconds = 6 } },
        });
        var brain = s.Npcs.BrainOf(guard)!;
        var pursue = brain.Behaviour<Pursue>()!;
        var player = s.Sim.Spawn("thief", new(15, 1, 20));
        player.Speed = 4.5f;

        var events = new List<string>();
        s.Npcs.TargetSpotted += (_, _) => events.Add("spotted");
        s.Npcs.TargetLost += (_, _) => events.Add("lost");
        s.Npcs.GaveUp += (_, _) => events.Add("gave up");

        Assert.True(s.RunUntil(() => brain.Alert == AlertLevel.Alert, 3));
        Assert.True(s.Sim.OrderMove(player, new Int3(55, 1, 5)));

        var phases = new List<PursuitPhase>();
        int maxX = 0;
        bool throughDoor = false;
        Int3 lastKnown = default;
        Int3 searchedFrom = default;
        Assert.True(s.RunUntil(() =>
        {
            maxX = Math.Max(maxX, guard.Cell.X);
            throughDoor |= guard.Cell == new Int3(20, 1, 20);
            if (brain.Current is Pursue && (phases.Count == 0 || phases[^1] != pursue.Phase))
            {
                phases.Add(pursue.Phase);
                if (pursue.Phase == PursuitPhase.Search) (searchedFrom, lastKnown) = (guard.Cell, brain.Threat!.LastKnownCell);
            }
            return events.Contains("gave up");
        }, 60), "never gave up");

        Assert.True(throughDoor, "did not go through the doorway");
        Assert.True(lastKnown.X > 22, $"lost the thief at {lastKnown}");
        Assert.Equal(lastKnown, searchedFrom); // the search starts where the thief was last seen
        // Chase, then track to where it lost sight (it may catch sight again on the way), then search.
        Assert.Equal(PursuitPhase.Chase, phases[0]);
        Assert.Equal(new[] { PursuitPhase.Track, PursuitPhase.Search }, phases.TakeLast(2));
        Assert.Equal("spotted", events[0]);
        Assert.Equal(new[] { "lost", "gave up" }, events.TakeLast(2));
        Assert.Equal(1, events.Count(e => e == "spotted"));
        Assert.True(maxX >= lastKnown.X);
        Assert.Null(brain.Threat);

        // And back to the post, calm.
        Assert.True(s.RunUntil(() => guard.Cell == post && !guard.Moving, 30), "did not return to its post");
        s.Run(0.2);
        Assert.IsType<Idle>(brain.Current);
        Assert.Equal(AlertLevel.Calm, brain.Alert);
        Assert.Equal(East, guard.Facing, 6);
    }

    [Fact]
    public void APursuerNextToItsTargetRaisesCaughtAndKeepsOffItsCell()
    {
        var s = Flat();
        var guard = s.Guard("guard", new(5, 1, 10), Sentry(new(5, 1, 10), East));
        var player = s.Sim.Spawn("thief", new(12, 1, 10));
        var caught = new List<(Agent Npc, Agent Target, long Tick)>();
        s.Npcs.Caught += (n, t) => caught.Add((n, t, s.Sim.Tick));

        Assert.True(s.RunUntil(() => caught.Count >= 3, 12));
        Assert.All(caught, c => { Assert.Same(guard, c.Npc); Assert.Same(player, c.Target); });
        Assert.Equal(new Int3(11, 1, 10), guard.Cell);
        Assert.False(guard.Moving);
        Assert.InRange(caught[2].Tick - caught[1].Tick, 54, 66); // once a second while it lasts
    }

    [Fact]
    public void AShoutAlertsAnAllyWhoSawNothing()
    {
        var s = Flat();
        WallZ(s.Sim.World, 13, 0, 39);
        s.Sim.World.SetFace(new(2, 1, 13), Axis.Z, 0);
        s.Sim.World.SetFace(new(2, 2, 13), Axis.Z, 0);

        var watcher = s.Guard("watcher", new(10, 1, 10), Sentry(new(10, 1, 10), East, shout: 20));
        var mate = s.Guard("mate", new(6, 1, 16), Sentry(new(6, 1, 16), West, shout: 20));
        var deaf = s.Guard("far mate", new(36, 1, 36), Sentry(new(36, 1, 36), East, shout: 20));
        var player = s.Sim.Spawn("thief", new(14, 1, 10));

        var alarms = new List<Noise>();
        s.Sim.NoiseEmitted += n => { if (n.Kind == NoiseKind.Alarm) alarms.Add(n); };
        var spotted = new List<Agent>();
        s.Npcs.TargetSpotted += (npc, _) => spotted.Add(npc);
        var mateBrain = s.Npcs.BrainOf(mate)!;

        Assert.True(s.RunUntil(() => mateBrain.Alert == AlertLevel.Alert, 3), "the ally was not alerted");
        var percept = mateBrain.PerceptOf(player)!;
        Assert.True(percept.Detected);
        Assert.False(percept.Visible);
        Assert.Equal(0, percept.Awareness);
        Assert.Equal(player.Cell, percept.LastKnownCell);

        s.Run(0.3);
        Assert.IsType<Pursue>(mateBrain.Current);
        Assert.Equal(PursuitPhase.Track, mateBrain.Behaviour<Pursue>()!.Phase);
        Assert.Equal(new[] { watcher }, spotted);       // only the watcher saw anything
        Assert.Single(alarms);                           // and those told do not pass it on
        Assert.Same(player, alarms[0].Subject);
        Assert.Equal(AlertLevel.Calm, s.Npcs.BrainOf(deaf)!.Alert);

        // The ally comes round through the doorway and sees for itself.
        Assert.True(s.RunUntil(() => percept.Visible, 15), "the ally never found the thief");
        Assert.True(mate.Cell.Z < 13);
    }

    // ---- flee, follow, wander, interact ----

    [Fact]
    public void FleeKeepsItsDistanceAndCalmsDownOnceSafe()
    {
        var s = Flat(60);
        int civilians = s.Sim.Factions.Define("civilians");
        s.Sim.Factions.Set(civilians, Factions.Player, Relation.Hostile, mutual: false);
        var civ = s.Sim.Spawn("visitor", new(30, 1, 30));
        civ.Team = civilians;
        var brain = s.Npcs.Add(civ, new NpcArchetype
        {
            Senses = new SenseConfig { FovRadians = 2 * Math.PI },
            Behaviours = new Behaviour[] { new Idle(), new Flee { SafeDistance = 10 } },
        });
        var player = s.Sim.Spawn("monster", new(24, 1, 30));
        bool gaveUp = false;
        s.Npcs.GaveUp += (_, _) => gaveUp = true;

        double min = double.MaxValue;
        int tick = 0;
        s.Run(7, () =>
        {
            if (tick++ % 20 == 0) s.Sim.OrderMove(player, civ.Cell);
            min = Math.Min(min, Distance(civ, player));
        });
        Assert.IsType<Flee>(brain.Current);
        Assert.Equal(AlertLevel.Alert, brain.Alert);
        Assert.True(min > 3.5, $"let the monster get within {min:0.0} m");
        Assert.True(civ.Cell.X > 40, $"only got to {civ.Cell}");

        // The chaser stops: the visitor gets clear, then stands and watches from a safe distance.
        s.Sim.Stop(player);
        s.Run(6);
        Assert.True(Distance(civ, player) >= 10, $"stopped {Distance(civ, player):0.0} m away");
        Assert.False(civ.Moving);
        Assert.Equal(AlertLevel.Alert, brain.Alert);
        Assert.False(gaveUp);

        // Once the monster is gone from view for a while, it settles.
        s.Sim.Teleport(player, new Int3(2, 1, 2));
        Assert.True(s.RunUntil(() => gaveUp, 10), "never calmed down");
        s.Run(1);
        Assert.Equal(AlertLevel.Calm, brain.Alert);
        Assert.IsType<Idle>(brain.Current);
        Assert.False(civ.Moving);
    }

    [Fact]
    public void FollowStaysNearItsLeader()
    {
        var s = Flat();
        var player = s.Sim.Spawn("hero", new(5, 1, 5));
        var dog = s.Sim.Spawn("dog", new(6, 1, 5));
        dog.Team = s.Sim.Factions.Define("pets");
        s.Npcs.Add(dog, new NpcArchetype { Behaviours = new Behaviour[] { new Follow { Leader = player, Distance = 2 } } });

        s.Run(1);
        Assert.Equal(new Int3(6, 1, 5), dog.Cell); // near enough: stays

        s.Sim.OrderMove(player, new Int3(30, 1, 25));
        double max = 0;
        s.Run(14, () => max = Math.Max(max, Distance(dog, player)));
        Assert.Equal(new Int3(30, 1, 25), player.Cell);
        Assert.True(max < 6, $"fell {max:0.0} m behind");
        Assert.InRange(Distance(dog, player), 0.9, 2.9);
        Assert.False(dog.Moving);
        Assert.NotEqual(player.Cell, dog.Cell);
    }

    [Fact]
    public void WanderStaysInsideItsRegion()
    {
        var s = Flat();
        var centre = new Int3(20, 1, 20);
        var npc = s.Guard("stroller", centre, new NpcArchetype
        {
            Behaviours = new Behaviour[] { new Wander { Centre = centre, Radius = 4, PauseMin = 0.2, PauseMax = 0.6 } },
        });
        var cells = new HashSet<Int3>();
        s.Run(40, () =>
        {
            cells.Add(npc.Cell);
            Assert.InRange(npc.Cell.X, 16, 24);
            Assert.InRange(npc.Cell.Z, 16, 24);
        });
        Assert.True(cells.Count > 25, $"visited only {cells.Count} cells");
    }

    [Fact]
    public void GoToAndInteractWalksUpToTheGamesTargetAndCallsItsHook()
    {
        var s = Flat();
        var machine = new Int3(20, 1, 12);
        s.Sim.World.SetSolid(machine, s.Sim.World.Materials.Id("stone")); // something one cannot stand in
        Int3? job = machine;
        var used = new List<(Int3 From, Int3 Target)>();
        var worker = s.Guard("worker", new(10, 1, 12), new NpcArchetype
        {
            Behaviours = new Behaviour[]
            {
                new Idle { Post = new Int3(10, 1, 12) },
                new GoToAndInteract
                {
                    Target = _ => job,
                    Interact = (brain, cell) =>
                    {
                        used.Add((brain.Agent.Cell, cell));
                        if (used.Count == 3) job = null; // three goes and the job is done
                    },
                },
            },
        });

        Assert.True(s.RunUntil(() => job == null, 10));
        Assert.Equal(3, used.Count);
        Assert.All(used, u => { Assert.Equal(new Int3(19, 1, 12), u.From); Assert.Equal(machine, u.Target); });
        Assert.Equal(East, worker.Facing, 6);
        Assert.True(s.RunUntil(() => worker.Cell == new Int3(10, 1, 12) && !worker.Moving, 10));
        Assert.Equal(3, used.Count);
    }

    [Fact]
    public void FleeDoesNotRunIntoADeadEnd()
    {
        var s = Flat(60);
        // An alcove straight ahead of the visitor, open only towards the monster: rows 19..21, x 22..27.
        WallZ(s.Sim.World, 19, 22, 27);
        WallZ(s.Sim.World, 22, 22, 27);
        WallX(s.Sim.World, 28, 19, 21);
        int civilians = s.Sim.Factions.Define("civilians");
        s.Sim.Factions.Set(civilians, Factions.Player, Relation.Hostile, mutual: false);
        var civ = s.Sim.Spawn("visitor", new(20, 1, 20));
        civ.Team = civilians;
        s.Npcs.Add(civ, new NpcArchetype
        {
            Senses = new SenseConfig { FovRadians = 2 * Math.PI },
            Behaviours = new Behaviour[] { new Idle(), new Flee { SafeDistance = 12 } },
        });
        var player = s.Sim.Spawn("monster", new(13, 1, 20));

        double min = double.MaxValue;
        int tick = 0;
        s.Run(8, () =>
        {
            if (tick++ % 20 == 0) s.Sim.OrderMove(player, civ.Cell);
            min = Math.Min(min, Distance(civ, player));
            Assert.False(civ.Cell.X is >= 23 and <= 27 && civ.Cell.Z is >= 19 and <= 21, $"ran into the alcove at {civ.Cell}");
        });
        Assert.True(min > 3.5, $"let the monster get within {min:0.0} m");
        Assert.True(civ.Cell.X > 28, $"only got to {civ.Cell}");
    }

    [Fact]
    public void FleeCorneredStillPicksTheFarthestSpotItCanReach()
    {
        var s = Flat(60);
        // A closed room of 5 x 5 with the monster in the doorway.
        WallZ(s.Sim.World, 18, 20, 24);
        WallZ(s.Sim.World, 23, 20, 24);
        WallX(s.Sim.World, 25, 18, 22);
        WallX(s.Sim.World, 20, 18, 22);
        DoorX(s.Sim.World, 20, 20);
        int civilians = s.Sim.Factions.Define("civilians");
        s.Sim.Factions.Set(civilians, Factions.Player, Relation.Hostile, mutual: false);
        var civ = s.Sim.Spawn("visitor", new(21, 1, 20));
        civ.Team = civilians;
        s.Npcs.Add(civ, new NpcArchetype
        {
            Senses = new SenseConfig { FovRadians = 2 * Math.PI },
            Behaviours = new Behaviour[] { new Idle(), new Flee() },
        });
        s.Sim.Spawn("monster", new(18, 1, 20));
        s.Run(4);
        Assert.Equal(24, civ.Cell.X);
        Assert.False(civ.Moving);
    }

    [Fact]
    public void NpcsUseTheirAgentsWadeBonusWhenChoosingWhereToGo()
    {
        var s = Flat(20);
        ushort snow = s.Sim.World.Materials.Id("snow");
        for (int x = 4; x <= 14; x++)
        for (int z = 4; z <= 14; z++)
            s.Sim.World.SetFill(new(x, 1, z), snow, 130); // too deep to wade without help
        var archetype = new NpcArchetype { Behaviours = new Behaviour[] { new Idle() } };
        var walker = s.Guard("walker", new(2, 1, 9), archetype);
        var yeti = s.Guard("yeti", new(2, 1, 10), archetype);
        yeti.WadeBonus = 50;

        var target = new Int3(9, 1, 9);
        Assert.Null(s.Npcs.ApproachCell(walker, target));
        Assert.NotNull(s.Npcs.ApproachCell(yeti, target));
        Assert.Null(s.Npcs.BrainOf(walker)!.RandomCellNear(target, 2));
        Assert.NotNull(s.Npcs.BrainOf(yeti)!.RandomCellNear(target, 2));

        s.Npcs.Add(yeti, new NpcArchetype { Name = "curious", Behaviours = new Behaviour[] { new Idle(), new Investigate() } })
            .SetInterest(target, InterestKind.Noise);
        Assert.True(s.RunUntil(() => yeti.Cell == target, 20), $"the yeti stopped at {yeti.Cell}");
    }

    [Fact]
    public void AnUnreachableGoalCostsAnNpcOnlyASmallSearch()
    {
        var s = Flat(60);
        WallX(s.Sim.World, 30, 0, 59); // cuts the map in two: the far side is large, so not "penned in"
        var post = new Int3(33, 1, 30);
        var guard = s.Guard("guard", new(27, 1, 30), new NpcArchetype { Behaviours = new Behaviour[] { new Idle { Post = post } } });

        int budget = s.Npcs.PathBudget(guard, post);
        Assert.InRange(budget, 500, 600); // 400 + 4 × 6², against 20 000 by default
        s.Npcs.PathEffort = 8;
        Assert.InRange(s.Npcs.PathBudget(guard, post), 650, 700);
        Assert.Equal(20000, s.Npcs.PathBudget(guard, new Int3(1000, 1, 1000)));

        s.Run(1);
        Assert.Equal(1, s.Npcs.PathSearches);
        Assert.Equal(MoveStatus.Failed, s.Npcs.BrainOf(guard)!.MoveTo(post));
        s.Run(3);
        Assert.InRange(s.Npcs.PathSearches, 2, 3); // tried again after two seconds, not at every think
        Assert.Equal(new Int3(27, 1, 30), guard.Cell);
    }

    [Fact]
    public void OrderMoveCanBeGivenASmallerSearchLimit()
    {
        var s = Flat(40);
        WallX(s.Sim.World, 20, 0, 39);
        DoorX(s.Sim.World, 20, 38);
        var a = s.Sim.Spawn("a", new(18, 1, 2));
        var goal = new Int3(21, 1, 2); // three cells away, but round by the far doorway
        Assert.False(s.Sim.OrderMove(a, goal, maxExpanded: 300));
        Assert.False(a.Moving);
        Assert.True(s.Sim.OrderMove(a, goal));
        Assert.True(a.Moving);
    }

    // ---- turn-based ----

    [Fact]
    public void InTurnModeAnNpcTakesItsTurnSpendsItsPointsAndPassesBackToThePlayer()
    {
        var s = Flat(12);
        var player = s.Sim.Spawn("hero", new(2, 1, 2));
        player.Initiative = 10;
        var guard = s.Guard("guard", new(8, 1, 8), new NpcArchetype
        {
            Behaviours = new Behaviour[] { new Patrol { Waypoints = new[] { new Waypoint(new(8, 1, 8)), new Waypoint(new(8, 1, 2)) } } },
        });
        var log = new List<string>();
        s.Sim.TurnStarted += a => log.Add($"start {a.Name}");
        s.Sim.TurnEnded += a => log.Add($"end {a.Name} {a.ActionPoints}");

        s.Sim.EnterTurnMode();
        s.Run(2);
        Assert.Same(player, s.Sim.ActiveAgent);          // the brain waits for its turn
        Assert.Equal(new Int3(8, 1, 8), guard.Cell);

        s.Sim.EndTurn();
        Assert.Same(guard, s.Sim.ActiveAgent);
        Assert.True(s.RunUntil(() => s.Sim.ActiveAgent == player, 10), "the guard never ended its turn");

        Assert.Equal(2, s.Sim.Round);
        Assert.Equal(new Int3(8, 1, 2), guard.Cell);     // six steps: all twelve points
        Assert.False(guard.Moving);
        Assert.Equal(12, player.ActionPoints);
        Assert.Equal(new[] { "start hero", "end hero 12", "start guard", "end guard 0", "start hero" }, log);

        // Next round it walks back.
        s.Sim.EndTurn();
        Assert.True(s.RunUntil(() => s.Sim.ActiveAgent == player && s.Sim.Round == 3, 10));
        Assert.Equal(new Int3(8, 1, 8), guard.Cell);
    }

    [Fact]
    public void InTurnModeAPursuerClosesInAndCatches()
    {
        var s = Flat(12);
        var player = s.Sim.Spawn("thief", new(9, 1, 5));
        player.Initiative = 10;
        var guard = s.Guard("guard", new(5, 1, 5), Sentry(new(5, 1, 5), East));
        var caught = new List<Agent>();
        s.Npcs.Caught += (_, t) => caught.Add(t);

        Assert.True(s.RunUntil(() => s.Npcs.BrainOf(guard)!.Alert == AlertLevel.Alert, 2));
        s.Sim.EnterTurnMode();
        s.Run(1); // whatever step the guard was on is finished, free of charge
        var from = guard.Cell;
        int spent = -1;
        s.Sim.TurnEnded += a => { if (a == guard) spent = a.MaxActionPoints - a.ActionPoints; };
        s.Sim.EndTurn();
        Assert.True(s.RunUntil(() => s.Sim.ActiveAgent == player && s.Sim.Round == 2, 10));

        Assert.Equal(new Int3(8, 1, 5), guard.Cell);
        Assert.Equal(new[] { player }, caught);
        Assert.Equal((8 - from.X) * 2, spent);
    }

    [Fact]
    public void WatchingGoesOnDuringOtherTurnsButOnlyWhileSomebodyActs()
    {
        var s = Flat(24);
        var player = s.Sim.Spawn("thief", new(1, 1, 2)); // out of view to begin with
        player.Initiative = 10;
        player.FootstepLoudness = 0;
        var guard = s.Guard("guard", new(4, 1, 12), new NpcArchetype
        {
            Senses = new SenseConfig { AwarenessGain = 0.5 },
            Behaviours = new Behaviour[] { new Idle { Facing = East } },
        });
        s.Run(0.2);
        var brain = s.Npcs.BrainOf(guard)!;
        s.Sim.EnterTurnMode();

        s.Sim.Teleport(player, new Int3(10, 1, 12)); // now in plain view, but no time passes
        long clock = s.Npcs.Clock;
        s.Run(5);
        Assert.Equal(clock, s.Npcs.Clock);
        Assert.Equal(0, brain.AwarenessOf(player));

        Assert.True(s.Sim.OrderMove(player, new Int3(10, 1, 15)));
        s.RunUntil(() => !s.Sim.ActionInProgress, 5);
        double after = brain.AwarenessOf(player);
        Assert.InRange(after, 0.1, 0.9);
        s.Run(5);
        Assert.Equal(after, brain.AwarenessOf(player));
    }

    [Fact]
    public void APlayerTeamAgentIsNeverDrivenByABrain()
    {
        var s = Flat(12);
        var player = s.Sim.Spawn("hero", new(2, 1, 2));
        var brain = s.Npcs.Add(player, new NpcArchetype
        {
            Behaviours = new Behaviour[] { new Patrol { Waypoints = new[] { new Waypoint(new(8, 1, 8)), new Waypoint(new(8, 1, 2)) } } },
        });
        Assert.False(brain.Driven);

        s.Run(2);
        Assert.Equal(new Int3(2, 1, 2), player.Cell);
        Assert.Null(brain.Current);

        s.Sim.EnterTurnMode();
        s.Run(2);
        Assert.Same(player, s.Sim.ActiveAgent);
        Assert.Equal(1, s.Sim.Round);
        Assert.Equal(new Int3(2, 1, 2), player.Cell);

        // Hand the same agent to another team and the brain takes over.
        s.Sim.LeaveTurnMode();
        player.Team = s.Guards;
        Assert.True(s.RunUntil(() => player.Cell == new Int3(8, 1, 8), 10));
    }

    [Fact]
    public void BeingSpottedCanSwitchToTurnModeFromTheEventHandler()
    {
        var s = Flat(24);
        var player = s.Sim.Spawn("thief", new(10, 1, 12));
        player.Initiative = 10;
        var guard = s.Guard("guard", new(4, 1, 12), Sentry(new(4, 1, 12), East));
        var patroller = s.Guard("patroller", new(4, 1, 20), new NpcArchetype
        {
            Behaviours = new Behaviour[] { new Patrol { Waypoints = new[] { new Waypoint(new(4, 1, 20)), new Waypoint(new(20, 1, 20)) } } },
        });
        s.Npcs.TargetSpotted += (_, _) => s.Sim.EnterTurnMode();

        Assert.True(s.RunUntil(() => s.Sim.Mode == TimeMode.TurnBased, 5));
        s.Run(1);
        Assert.Same(player, s.Sim.ActiveAgent);
        Assert.False(patroller.Moving); // standing orders were dropped with the mode switch
        var at = patroller.Cell;
        int left = -1;
        s.Sim.TurnEnded += a => { if (a == patroller) left = a.ActionPoints; };

        s.Sim.EndTurn();
        Assert.True(s.RunUntil(() => s.Sim.ActiveAgent == player && s.Sim.Round == 2, 20));
        Assert.True(guard.Cell.X > 4);
        Assert.NotEqual(at, patroller.Cell);
        Assert.Equal(0, left);

        s.Sim.LeaveTurnMode();
        var before = patroller.Cell;
        s.Run(2);
        Assert.NotEqual(before, patroller.Cell); // and real time picks up again
    }

    // ---- no NPCs, determinism, budgets ----

    private static string WorldSignature(Simulation sim)
    {
        var sb = new StringBuilder();
        foreach (var a in sim.Agents)
            sb.Append(CultureInfo.InvariantCulture, $"{a.Id}:{a.Cell}:{a.X:R}:{a.Y:R}:{a.Z:R}:{a.Facing:R}:{a.ActionPoints};");
        long fill = 0;
        for (int x = 0; x < DemoWorld.Size; x++)
        for (int z = 0; z < DemoWorld.Size; z++)
        for (int y = 0; y < DemoWorld.TopY; y++)
            fill = fill * 31 + sim.World.GetFill(new Int3(x, y, z)).Amt;
        return sb.Append(fill).ToString();
    }

    [Fact]
    public void ASimulationWithoutNpcsIsUnchanged()
    {
        string Play(bool enable)
        {
            var sim = new Simulation(DemoWorld.Create())
            {
                Snowfall = 3,
                WeatherArea = (0, 0, DemoWorld.Size - 1, DemoWorld.Size - 1, DemoWorld.TopY),
            };
            if (enable) sim.EnableNpcs(99);
            var party = DemoWorld.PartyStart.Select((c, i) => sim.Spawn($"p{i}", c)).ToList();
            var sb = new StringBuilder();
            sim.OrderGroupMove(party, new Int3(14, 1, 12));
            for (int i = 0; i < 300; i++) sim.Step();
            sim.OrderShovel(party[0], new Int3(14, 1, 7));
            sim.OrderMove(party[1], new Int3(18, DemoWorld.UpperY, 12));
            for (int i = 0; i < 400; i++) sim.Step();
            sb.Append(WorldSignature(sim));
            sim.EnterTurnMode();
            sim.OrderMove(sim.ActiveAgent!, new Int3(12, 1, 12));
            for (int i = 0; i < 200; i++) sim.Step();
            sim.EndTurn();
            for (int i = 0; i < 50; i++) sim.Step();
            sb.Append(WorldSignature(sim)).Append(sim.ActiveAgent!.Id).Append(sim.Round);
            return sb.ToString();
        }

        var plain = new Simulation(new World(MaterialTable.CreateDefault()));
        Assert.Null(plain.Npcs);
        Assert.Equal(Play(false), Play(true));
    }

    private static string Scenario(ulong seed)
    {
        var s = Flat(48, seed);
        WallX(s.Sim.World, 24, 0, 47);
        DoorX(s.Sim.World, 24, 10);
        DoorX(s.Sim.World, 24, 36);
        s.Npcs.Light = new LightMap(s.Sim.World, 60);
        s.Npcs.Light.AddLight(new Int3(12, 3, 12), 10, 220);

        var rounds = new NpcArchetype
        {
            ShoutLoudness = 18,
            Behaviours = new Behaviour[]
            {
                new Patrol { Waypoints = new[] { new Waypoint(new(4, 1, 4), 0.5), new Waypoint(new(20, 1, 4)), new Waypoint(new(20, 1, 20), 1, 0), new Waypoint(new(4, 1, 20)) } },
                new Investigate(), new Pursue { SearchSeconds = 4 },
            },
        };
        s.Guard("g0", new(4, 1, 4), rounds);
        s.Guard("g1", new(20, 1, 20), rounds);
        for (int i = 0; i < 6; i++)
            s.Guard($"w{i}", new(30 + i * 2, 1, 30), new NpcArchetype
            {
                Behaviours = new Behaviour[] { new Wander { Centre = new(34, 1, 30), Radius = 8, PauseMin = 0.1, PauseMax = 1.5 }, new Investigate(), new Pursue() },
            });
        var thief = s.Sim.Spawn("thief", new(40, 1, 4));

        var sb = new StringBuilder();
        s.Npcs.AlertChanged += (a, _, now) => sb.Append(CultureInfo.InvariantCulture, $"[{s.Sim.Tick} {a.Name} {now}]");
        s.Npcs.Caught += (a, _) => sb.Append(CultureInfo.InvariantCulture, $"[{s.Sim.Tick} {a.Name} caught]");
        var route = new[] { new Int3(30, 1, 12), new Int3(12, 1, 12), new Int3(40, 1, 40), new Int3(6, 1, 30) };
        for (int tick = 0; tick < 2400; tick++)
        {
            if (tick % 500 == 0) s.Sim.OrderMove(thief, route[tick / 500 % route.Length]);
            if (tick == 700) s.Sim.EmitNoise(new Vec3d(34.5, 1.5, 22.5), 14);
            s.Sim.Step();
            if (tick % 60 != 0) continue;
            foreach (var a in s.Sim.Agents)
            {
                var b = s.Npcs.BrainOf(a);
                sb.Append(CultureInfo.InvariantCulture, $"{a.Id}:{a.X:R},{a.Z:R},{a.Facing:R},{b?.Alert},{b?.Current?.Name};");
            }
            sb.Append(s.Npcs.RandomState).Append('\n');
        }
        return sb.Append(s.Npcs.PathSearches).ToString();
    }

    [Fact]
    public void TwoRunsWithTheSameSeedAreIdenticalAndTheSeedMatters()
    {
        string a = Scenario(5), b = Scenario(5), c = Scenario(6);
        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
        // The scenario has to have exercised something for this to mean much.
        Assert.Contains("Alert]", a);
        Assert.Contains("Suspicious]", a);
        Assert.Contains("Wander", a);
    }

    [Fact]
    public void PathSearchesAreRationedPerTick()
    {
        var s = Flat(48);
        s.Npcs.MaxPathsPerTick = 2;
        var npcs = new List<Agent>();
        for (int i = 0; i < 30; i++)
            npcs.Add(s.Guard($"w{i}", new(4 + i, 1, 4), new NpcArchetype
            {
                ThinkInterval = 1,
                Behaviours = new Behaviour[] { new Wander { Centre = new(24, 1, 24), Radius = 20, PauseMin = 0, PauseMax = 0 } },
            }));

        long last = 0;
        int busiest = 0;
        for (int tick = 0; tick < 12; tick++)
        {
            s.Sim.Step();
            busiest = Math.Max(busiest, (int)(s.Npcs.PathSearches - last));
            last = s.Npcs.PathSearches;
        }
        Assert.Equal(2, busiest);
        Assert.Equal(24, s.Npcs.PathSearches);
        Assert.Equal(24, npcs.Count(n => n.Moving)); // first come, first served: the rest are still waiting

        s.Run(0.2);
        Assert.All(npcs, n => Assert.True(n.Moving || n.Cell != new Int3(4 + n.Id, 1, 4)));
    }

    [Fact]
    public void FiftyNpcsCostFarLessThanATickLasts()
    {
        var s = Flat(128);
        for (int x = 16; x < 128; x += 16)
        {
            WallX(s.Sim.World, x, 0, 127);
            for (int z = 8; z < 128; z += 16) DoorX(s.Sim.World, x, z);
        }
        s.Npcs.Light = new LightMap(s.Sim.World, 80);
        for (int i = 0; i < 50; i++)
        {
            int x = 4 + i % 10 * 12, z = 4 + i / 10 * 24;
            s.Guard($"g{i}", new(x, 1, z), new NpcArchetype
            {
                Behaviours = new Behaviour[]
                {
                    new Patrol { Waypoints = new[] { new Waypoint(new(x, 1, z)), new Waypoint(new(x + 6, 1, z + 14), 1), new Waypoint(new(x, 1, z + 20)) } },
                    new Investigate(), new Pursue(),
                },
            });
        }
        var thief = s.Sim.Spawn("thief", new(60, 1, 60));
        s.Sim.OrderMove(thief, new Int3(100, 1, 100));

        for (int i = 0; i < 120; i++) s.Sim.Step(); // warm up
        var watch = System.Diagnostics.Stopwatch.StartNew();
        const int ticks = 1200;
        for (int i = 0; i < ticks; i++) s.Sim.Step();
        double perTick = watch.Elapsed.TotalMilliseconds / ticks;
        // The real measurement is in Sim.Bench (release build: about 0.05 ms). This only guards against
        // something going badly wrong, with room for a debug build on a machine busy running other tests.
        Assert.True(perTick < 2.0, $"{perTick:0.000} ms per tick");
        Assert.True(s.Npcs.PathSearches > 100);
    }
}
