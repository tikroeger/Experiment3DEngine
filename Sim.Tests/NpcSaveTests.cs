using System.Globalization;
using System.Text;
using Sim;
using Sim.Ai;

namespace Sim.Tests;

/// <summary>NPC state is saved with the world and continues exactly after loading.</summary>
public class NpcSaveTests
{
    private const int Size = 48;

    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    /// <summary>A behaviour of the game's own, relying on the default way of saving state.</summary>
    private sealed class Sentinel : Behaviour
    {
        private int _thinks;
        private Int3? _mark;
        private Agent? _watched;
        private PursuitPhase _mood;
        private double _clock;

        public Sentinel() { Priority = 5; }

        public int Every { get; init; } = 3;
        public int Thinks => _thinks;
        public Int3? Mark => _mark;
        public Agent? Watched => _watched;
        public PursuitPhase Mood => _mood;
        public double Clock => _clock;

        public override double Score(NpcBrain brain) => Priority;

        public override void Update(NpcBrain brain, double dt)
        {
            _clock += dt;
            if (++_thinks % Every != 0) return;
            _mark = brain.Agent.Cell;
            _watched = brain.Sim.Agents[0];
            _mood = PursuitPhase.Search;
        }
    }

    private sealed class Scene
    {
        public required Simulation Sim;
        public required NpcDirector Npcs;
        public required NpcArchetype Rounds, Stroller, Worker;
        public int Used;
        public int Guards;
        public World World => Sim.World;
    }

    /// <summary>The game's setup: everything that is not in the save. With <paramref name="populate"/>, the level's agents too.</summary>
    private static Scene Build(bool populate, ulong seed = 11)
    {
        var w = new World(MaterialTable.CreateDefault());
        if (populate)
        {
            w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), w.Materials.Id("stone"));
            ushort brick = w.Materials.Id("brick");
            for (int y = 1; y <= 3; y++)
            for (int z = 0; z < Size; z++)
                if (!((z == 10 || z == 36) && y < 3)) w.SetFace(new(24, y, z), Axis.X, brick);
            // A machine whose nearest side, seen from the worker, is a closed cupboard.
            w.SetSolidBox(Machine, Machine + Int3.Up, w.Materials.Id("stone"));
            for (int y = 1; y <= 3; y++)
            {
                w.SetFace(new(Machine.X, y, Machine.Z + 1), Axis.X, brick);
                w.SetFace(new(Machine.X + 1, y, Machine.Z + 1), Axis.X, brick);
                w.SetFace(new(Machine.X, y, Machine.Z + 2), Axis.Z, brick);
            }
        }
        var sim = new Simulation(w);
        var npcs = sim.EnableNpcs(seed);
        npcs.Light = new LightMap(w, 60);
        npcs.Light.AddLight(new Int3(12, 3, 12), 10, 220);

        Scene scene = null!;
        scene = new Scene
        {
            Sim = sim,
            Npcs = npcs,
            Rounds = npcs.Register(new NpcArchetype
            {
                Name = "rounds",
                ShoutLoudness = 18,
                Behaviours = new Behaviour[]
                {
                    new Patrol { Waypoints = new[] { new Waypoint(new(4, 1, 4), 0.5), new Waypoint(new(20, 1, 4)), new Waypoint(new(20, 1, 20), 1, 0), new Waypoint(new(4, 1, 20)) } },
                    new Investigate(), new Pursue { SearchSeconds = 4 },
                },
            }),
            Stroller = npcs.Register(new NpcArchetype
            {
                Name = "stroller",
                Behaviours = new Behaviour[] { new Wander { Centre = new(34, 1, 30), Radius = 8, PauseMin = 0.1, PauseMax = 1.5 }, new Investigate(), new Pursue() },
            }),
            Worker = npcs.Register(new NpcArchetype
            {
                Name = "worker",
                Senses = new SenseConfig { ViewRange = 3 },
                Behaviours = new Behaviour[]
                {
                    new Idle { Post = new Int3(44, 1, 30) },
                    new GoToAndInteract { Target = b => b.Director.Clock % 900 < 500 ? Machine : null, Interact = (_, _) => scene.Used++ },
                },
            }),
        };
        if (!populate) return scene;

        scene.Guards = sim.Factions.Define("guards");
        sim.Factions.Set(scene.Guards, Factions.Player, Relation.Hostile);
        void Npc(string name, Int3 cell, NpcArchetype archetype)
        {
            var a = sim.Spawn(name, cell);
            a.Team = scene.Guards;
            npcs.Add(a, archetype);
        }
        sim.Spawn("thief", new(40, 1, 4));
        Npc("g0", new(4, 1, 4), scene.Rounds);
        Npc("g1", new(20, 1, 20), scene.Rounds);
        for (int i = 0; i < 5; i++) Npc($"w{i}", new(30 + i * 2, 1, 30), scene.Stroller);
        Npc("worker", new(Machine.X, 1, Machine.Z + 4), scene.Worker);
        return scene;
    }

    private static readonly Int3 Machine = new(44, 1, 42);

    private static readonly Int3[] Route = { new(30, 1, 12), new(12, 1, 12), new(40, 1, 40), new(6, 1, 30) };

    /// <summary>The player's input, by tick, and a line per tick of where everybody is and how alert.</summary>
    private static void Run(Scene s, int from, int to, StringBuilder? log)
    {
        var thief = s.Sim.Agents[0];
        for (int tick = from; tick < to; tick++)
        {
            if (tick % 500 == 0) s.Sim.OrderMove(thief, Route[tick / 500 % Route.Length]);
            if (tick == 700) s.Sim.EmitNoise(new Vec3d(34.5, 1.5, 22.5), 14);
            s.Sim.Step();
            if (log == null) continue;
            foreach (var a in s.Sim.Agents)
            {
                var b = s.Npcs.BrainOf(a);
                log.Append(CultureInfo.InvariantCulture, $"{a.Id}:{a.X:R},{a.Z:R},{a.Facing:R},{b?.Alert},{b?.Current?.Name};");
            }
            log.Append(s.Npcs.RandomState).Append('\n');
        }
    }

    private static void Listen(Scene s, StringBuilder log)
    {
        s.Npcs.AlertChanged += (a, _, now) => log.Append(CultureInfo.InvariantCulture, $"[{a.Name} {now}]");
        s.Npcs.TargetSpotted += (a, t) => log.Append(CultureInfo.InvariantCulture, $"[{a.Name} spots {t.Name}]");
        s.Npcs.GaveUp += (a, _) => log.Append(CultureInfo.InvariantCulture, $"[{a.Name} gives up]");
        s.Npcs.NoiseHeard += (a, n, l) => log.Append(CultureInfo.InvariantCulture, $"[{a.Name} hears {n.Kind} {l:R}]");
    }

    [Theory]
    [InlineData(1, 300)]
    [InlineData(25, 200)]    // early on, while the worker is finding its way round its machine
    [InlineData(133, 900)]
    [InlineData(702, 700)]   // noise heard, investigations under way
    [InlineData(1000, 800)]
    [InlineData(1501, 899)]
    [InlineData(2000, 400)]
    public void LoadingASaveContinuesExactlyAsIfNothingHadHappened(int before, int after)
    {
        var straight = Build(populate: true);
        Run(straight, 0, before, null);
        var expected = new StringBuilder();
        Listen(straight, expected);
        Run(straight, before, before + after, expected);

        var first = Build(populate: true);
        Run(first, 0, before, null);
        byte[] save = Saved(first.World);

        var resumed = Build(populate: false, seed: 999); // the seed comes back from the save
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(save));
        resumed.Npcs.Light!.InvalidateAll();
        Assert.True(resumed.Npcs.LoadPending);
        Assert.Equal(first.Sim.Agents.Count, resumed.Sim.Agents.Count); // the agents came with the save
        var actual = new StringBuilder();
        Listen(resumed, actual);
        Run(resumed, before, before + after, actual);

        Assert.False(resumed.Npcs.LoadPending);
        Assert.Equal(expected.ToString(), actual.ToString());
        Assert.Equal(straight.Npcs.Clock, resumed.Npcs.Clock);
        Assert.Equal(straight.Npcs.PathSearches, resumed.Npcs.PathSearches);
        Assert.Equal(Saved(straight.World), Saved(resumed.World)); // the NPC block included, byte for byte
    }

    /// <summary>
    /// The same level played in turns from tick 200 on: the thief walks a little or passes
    /// whenever its turn comes round, the guards and strollers take theirs by themselves.
    /// </summary>
    private static void RunTurns(Scene s, int from, int to, StringBuilder? log)
    {
        var sim = s.Sim;
        var thief = sim.Agents[0];
        for (int tick = from; tick < to; tick++)
        {
            if (tick == 0) sim.OrderMove(thief, Route[0]);
            if (tick == 200) sim.EnterTurnMode();
            if (tick == 1500) sim.EmitNoise(new Vec3d(34.5, 1.5, 22.5), 14);
            if (tick > 200 && tick % 25 == 0 && sim.ActiveAgent == thief && !thief.Moving)
            {
                if (tick % 50 == 0 && thief.ActionPoints >= 6) sim.OrderMove(thief, Route[tick / 400 % Route.Length]);
                else sim.EndTurn();
            }
            sim.Step();
            if (log == null) continue;
            foreach (var a in sim.Agents)
            {
                var b = s.Npcs.BrainOf(a);
                log.Append(CultureInfo.InvariantCulture, $"{a.Id}:{a.X:R},{a.Z:R},{a.Facing:R},{a.ActionPoints},{b?.Alert},{b?.Current?.Name};");
            }
            log.Append(CultureInfo.InvariantCulture, $"{sim.Round}/{sim.ActiveAgent?.Name}/{s.Npcs.RandomState}\n");
        }
    }

    private const int TurnsEnd = 3200;

    [Fact]
    public void InTurnModeASaveTakenInTheMiddleOfAnNpcsTurnContinuesExactly()
    {
        // Find moments worth saving at: an NPC in the middle of walking on its own turn,
        // an NPC just become active, and the thief's turn.
        var probe = Build(populate: true);
        var points = new List<int>();
        bool walking = false, fresh = false, players = false;
        Agent? last = null;
        for (int tick = 0; tick < TurnsEnd - 400; tick++)
        {
            RunTurns(probe, tick, tick + 1, null);
            var active = probe.Sim.ActiveAgent;
            if (active == null) continue;
            bool npc = active.Team != Factions.Player;
            if (npc && active.Moving && !walking && tick > 600) { walking = true; points.Add(tick + 1); }
            else if (npc && active != last && !fresh && tick > 900) { fresh = true; points.Add(tick + 1); }
            else if (!npc && !players && tick > 300) { players = true; points.Add(tick + 1); }
            last = active;
        }
        Assert.True(walking && fresh && players, $"the scenario should offer all three kinds of moment: {walking} {fresh} {players} round {probe.Sim.Round} {probe.Sim.Mode} active {probe.Sim.ActiveAgent?.Name} ap {probe.Sim.Agents[0].ActionPoints}");
        Assert.True(probe.Sim.Round > 2);

        var straight = Build(populate: true);
        var whole = new StringBuilder();
        Listen(straight, whole);
        var marks = new Dictionary<int, int>();
        for (int tick = 0; tick < TurnsEnd; tick++)
        {
            if (points.Contains(tick)) marks[tick] = whole.Length;
            RunTurns(straight, tick, tick + 1, whole);
        }

        foreach (int before in points)
        {
            var first = Build(populate: true);
            RunTurns(first, 0, before, null);
            byte[] save = Saved(first.World);

            var resumed = Build(populate: false, seed: 999);
            WorldSerializer.LoadInto(resumed.World, new MemoryStream(save));
            resumed.Npcs.Light!.InvalidateAll();
            Assert.Equal(TimeMode.TurnBased, resumed.Sim.Mode);
            Assert.Equal(first.Sim.ActiveAgent!.Name, resumed.Sim.ActiveAgent!.Name);
            Assert.Equal(save, Saved(resumed.World));
            var actual = new StringBuilder();
            Listen(resumed, actual);
            RunTurns(resumed, before, TurnsEnd, actual);

            // The events of the straight run are in its log from the moment listening began,
            // so compare from the save point on, events left aside on both sides.
            Assert.Equal(Lines(whole.ToString(marks[before], whole.Length - marks[before])), Lines(actual.ToString()));
            Assert.Equal(Saved(straight.World), Saved(resumed.World));
        }

        static string Lines(string log) => System.Text.RegularExpressions.Regex.Replace(log, @"\[[^\]]*\]", "");
    }

    [Fact]
    public void FactionsAndTeamsAreSavedWithoutAnyNpcs()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        int cult = sim.Factions.Define("cult"), town = sim.Factions.Define("town");
        sim.Factions.Set(cult, town, Relation.Hostile);
        sim.Factions.Set(town, Factions.Player, Relation.Ally, mutual: false);
        sim.Factions.Default = Relation.Hostile;
        var monk = sim.Spawn("monk", new(2, 1, 2));
        monk.Team = cult;
        monk.FootstepLoudness = 1.5;
        Assert.Null(sim.Npcs);

        var other = new Simulation(new World(MaterialTable.CreateDefault()));
        WorldSerializer.LoadInto(other.World, new MemoryStream(Saved(w)));
        Assert.Equal(cult, other.Agents[0].Team);
        Assert.Equal(1.5, other.Agents[0].FootstepLoudness);
        Assert.Equal("cult", other.Factions.NameOf(cult));
        Assert.Equal(3, other.Factions.Count);
        Assert.True(other.Factions.AreHostile(cult, town));
        Assert.Equal(Relation.Ally, other.Factions.Get(town, Factions.Player));
        Assert.Equal(Relation.Hostile, other.Factions.Get(Factions.Player, town)); // the default
    }

    /// <summary>
    /// The layouts the "npcs" block has had: 1 and 2 with the factions inside, a short-lived
    /// 2 without them (and the body of 1), and 3, today's.
    /// </summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void AnNpcBlockInAnyEarlierLayoutStillLoads(byte layout, bool bare)
    {
        var first = Build(populate: true);
        Run(first, 0, 600, null);
        first.Npcs.WriteVersion = layout;
        first.Npcs.WriteBare = bare;
        byte[] old = Saved(first.World);
        first.Npcs.WriteVersion = 3;
        first.Npcs.WriteBare = false;
        Assert.NotEqual(old, Saved(first.World));

        var resumed = Build(populate: false);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(old));
        Assert.True(resumed.Sim.Factions.AreHostile(first.Guards, Factions.Player));
        Assert.Equal(first.Npcs.Brains.Count, resumed.Npcs.Brains.Count);
        Assert.Equal(first.Npcs.RandomState, resumed.Npcs.RandomState);
        for (int i = 0; i < first.Npcs.Brains.Count; i++)
        {
            Assert.Equal(first.Npcs.Brains[i].Alert, resumed.Npcs.Brains[i].Alert);
            Assert.Equal(first.Npcs.Brains[i].Current?.Name, resumed.Npcs.Brains[i].Current?.Name);
        }
        // Saved again it is in today's layout.
        // (The block is compared, not the file: the file is compressed, so its length says little.)
        static int NpcBlock(World w) => w.CollectState().Single(b => b.Key == NpcDirector.StateKey).Bytes.Length;
        Assert.Equal(NpcBlock(first.World), NpcBlock(resumed.World));
        Run(first, 600, 900, null);
        Run(resumed, 600, 900, null);
        // The body of layout 1 lacks what 2 added (when a waiting noise was made, the walk-beside
        // memory), so only a save with the body of 2 goes on exactly like the game it came from.
        if (layout == 2 && !bare) Assert.Equal(Saved(first.World), Saved(resumed.World));
    }

    [Fact]
    public void TheScenarioBehindTheReplayTestExercisesPatrolInvestigateAndPursue()
    {
        var s = Build(populate: true);
        var log = new StringBuilder();
        Listen(s, log);
        s.Npcs.BehaviourChanged += (a, _, now) => log.Append($"[{a.Name} -> {now?.Name}]");
        Run(s, 0, 2400, null);
        string text = log.ToString();
        foreach (string expected in new[] { "-> Patrol]", "-> Wander]", "-> Investigate]", "-> Pursue]", "spots thief]", "hears Other", "hears Alarm", "hears Footstep" })
            Assert.Contains(expected, text);
    }

    [Fact]
    public void WhatIsSavedComesBackFieldForField()
    {
        var first = Build(populate: true);
        Run(first, 0, 1000, null);
        var resumed = Build(populate: false);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(Saved(first.World)));

        // Factions and agents come back at once, teams included; brains are put together at first use.
        Assert.Equal(first.Guards, resumed.Sim.Factions.Define("guards"));
        Assert.True(resumed.Sim.Factions.AreHostile(first.Guards, Factions.Player));
        Assert.Equal(first.Sim.Agents.Select(a => (a.Name, a.Team, a.FootstepLoudness, a.Cell)),
            resumed.Sim.Agents.Select(a => (a.Name, a.Team, a.FootstepLoudness, a.Cell)));
        Assert.True(resumed.Npcs.LoadPending);
        // Saving again before the brains were restored loses nothing.
        Assert.Equal(Saved(first.World), Saved(resumed.World));

        Assert.Equal(first.Npcs.Brains.Count, resumed.Npcs.Brains.Count);
        Assert.False(resumed.Npcs.LoadPending);
        Assert.Equal(first.Npcs.Clock, resumed.Npcs.Clock);
        Assert.Equal(first.Npcs.RandomState, resumed.Npcs.RandomState);

        bool anyPercept = false, anyBusy = false;
        for (int i = 0; i < first.Npcs.Brains.Count; i++)
        {
            NpcBrain a = first.Npcs.Brains[i], b = resumed.Npcs.Brains[i];
            Assert.Same(resumed.Sim.Agents[a.Agent.Id], b.Agent);
            Assert.Same(resumed.Npcs.ArchetypeNamed(a.Archetype.Name), b.Archetype);
            Assert.Equal(a.Alert, b.Alert);
            Assert.Equal(a.Current?.Name, b.Current?.Name);
            Assert.Equal(a.Interest?.Cell, b.Interest?.Cell);
            Assert.Equal(a.Interest?.Serial, b.Interest?.Serial);
            Assert.Equal(a.Percepts.Count, b.Percepts.Count);
            for (int p = 0; p < a.Percepts.Count; p++)
            {
                anyPercept = true;
                Assert.Same(resumed.Sim.Agents[a.Percepts[p].Target.Id], b.Percepts[p].Target);
                Assert.Equal(a.Percepts[p].Awareness, b.Percepts[p].Awareness);
                Assert.Equal(a.Percepts[p].Detected, b.Percepts[p].Detected);
                Assert.Equal(a.Percepts[p].LastKnownCell, b.Percepts[p].LastKnownCell);
            }
            Assert.Equal(a.Threat?.Target.Id, b.Threat?.Target.Id);
            Assert.Equal(a.Behaviour<Patrol>()?.Index, b.Behaviour<Patrol>()?.Index);
            Assert.Equal(a.Behaviour<Pursue>()?.Phase, b.Behaviour<Pursue>()?.Phase);
            anyBusy |= a.Current is Investigate or Pursue;
        }
        Assert.True(anyPercept && anyBusy, "the moment saved should have something going on");
    }

    [Fact]
    public void TheWorkerInTheReplaySceneGetsRoundItsMachine()
    {
        var s = Build(populate: true);
        Run(s, 0, 25, null);
        Assert.True(s.Npcs.PathSearches >= 1);
        Assert.Equal(0, s.Used);
        Run(s, 25, 400, null);
        Assert.True(s.Used > 0, "never got to the machine");
    }

    [Fact]
    public void ASaveInThePreviousLayoutStillLoads()
    {
        var first = Build(populate: true);
        Run(first, 0, 705, null);
        first.Npcs.WriteVersion = 1;
        byte[] old = Saved(first.World);
        first.Npcs.WriteVersion = 3;
        Assert.NotEqual(old.Length, Saved(first.World).Length);

        var resumed = Build(populate: false);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(old));
        Assert.Equal(old, Saved(resumed.World)); // passed on untouched while nothing has claimed it

        Assert.Equal(first.Npcs.Brains.Count, resumed.Npcs.Brains.Count);
        for (int i = 0; i < first.Npcs.Brains.Count; i++)
        {
            Assert.Equal(first.Npcs.Brains[i].Alert, resumed.Npcs.Brains[i].Alert);
            Assert.Equal(first.Npcs.Brains[i].Current?.Name, resumed.Npcs.Brains[i].Current?.Name);
            Assert.Equal(first.Npcs.Brains[i].Interest?.Cell, resumed.Npcs.Brains[i].Interest?.Cell);
        }
        Assert.Equal(first.Npcs.RandomState, resumed.Npcs.RandomState);
        Run(resumed, 705, 1300, null);
        Assert.True(resumed.Used > 0);
        Assert.NotEqual(old.Length, Saved(resumed.World).Length); // and written in the current layout from now on
    }

    [Fact]
    public void ASaveLoadedBeforeNpcsAreEnabledWaitsForThem()
    {
        var first = Build(populate: true);
        Run(first, 0, 600, null);
        byte[] save = Saved(first.World);

        var world = new World(MaterialTable.CreateDefault());
        WorldSerializer.LoadInto(world, new MemoryStream(save));
        var sim = new Simulation(world);           // claims the agents and the factions
        Assert.Equal(first.Sim.Agents.Count, sim.Agents.Count);
        var npcs = sim.EnableNpcs();                 // claims the NPC block
        Assert.True(sim.Factions.AreHostile(first.Guards, Factions.Player));
        Assert.Empty(npcs.Brains);                   // archetypes are not known yet

        var error = Assert.Throws<InvalidOperationException>(sim.Step);
        Assert.Contains("rounds", error.Message);

        npcs.Register(first.Rounds);
        npcs.Register(first.Stroller);
        npcs.Register(first.Worker);
        Assert.Equal(first.Npcs.Brains.Count, npcs.Brains.Count);
        Assert.Equal(first.Npcs.RandomState, npcs.RandomState);
        sim.Step();
    }

    [Fact]
    public void ACustomBehaviourKeepsItsStateThroughTheDefaultHook()
    {
        NpcArchetype Watchman(int every) => new() { Name = "watchman", Behaviours = new Behaviour[] { new Sentinel { Every = every } } };
        (Simulation, NpcDirector, Agent) Game(int every, bool populate)
        {
            var w = new World(MaterialTable.CreateDefault());
            if (populate) w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), w.Materials.Id("stone"));
            var sim = new Simulation(w);
            var npcs = sim.EnableNpcs();
            npcs.Register(Watchman(every));
            sim.Spawn("hero", new(1, 1, 1));
            var agent = sim.Spawn("watchman", new(5, 1, 5));
            agent.Team = 1;
            if (populate) npcs.Add(agent, npcs.ArchetypeNamed("watchman")!);
            return (sim, npcs, agent);
        }

        var (sim, npcs, agent) = Game(3, populate: true);
        for (int i = 0; i < 100; i++) sim.Step();
        var before = npcs.BrainOf(agent)!.Behaviour<Sentinel>()!;
        Assert.True(before.Thinks > 10);

        // The game was re-tuned between saving and loading: configuration follows the archetype, state the save.
        var (sim2, npcs2, agent2) = Game(7, populate: false);
        WorldSerializer.LoadInto(sim2.World, new MemoryStream(Saved(sim.World)));
        var after = npcs2.BrainOf(agent2)!.Behaviour<Sentinel>()!;
        Assert.Equal(7, after.Every);
        Assert.Equal(before.Thinks, after.Thinks);
        Assert.Equal(before.Mark, after.Mark);
        Assert.Equal(new Int3(5, 1, 5), after.Mark);
        Assert.Same(sim2.Agents[0], after.Watched);
        Assert.Equal(PursuitPhase.Search, after.Mood);
        Assert.Equal(before.Clock, after.Clock);
        Assert.Same(after, npcs2.BrainOf(agent2)!.Current);
    }

    [Fact]
    public void TwoArchetypesInUseUnderOneNameCannotBeSaved()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var npcs = sim.EnableNpcs();
        npcs.Add(sim.Spawn("a", new(1, 1, 1)), new NpcArchetype { Behaviours = new Behaviour[] { new Idle() } });
        Saved(w); // one unnamed archetype is fine
        npcs.Add(sim.Spawn("b", new(3, 1, 3)), new NpcArchetype { Behaviours = new Behaviour[] { new Idle() } });
        var error = Assert.Throws<InvalidOperationException>(() => Saved(w));
        Assert.Contains("'npc'", error.Message);
    }
}
