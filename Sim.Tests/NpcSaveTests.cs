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

    /// <summary>
    /// Stands in for the entities save, which is a separate piece of work: agents are not in
    /// the world file yet, so the test puts each one back by hand, field for field.
    /// </summary>
    private static void RestoreAgents(Simulation from, Simulation to)
    {
        foreach (var a in from.Agents)
        {
            var b = to.Spawn(a.Name, a.Cell);
            Assert.Equal(a.Id, b.Id);
            b.Cell = a.Cell; b.X = a.X; b.Y = a.Y; b.Z = a.Z; b.Facing = a.Facing;
            b.Goal = a.Goal;
            b.Path = a.Path == null ? null : new List<Int3>(a.Path);
            b.Next = a.Next;
            b.Speed = a.Speed; b.Team = a.Team; b.FootstepLoudness = a.FootstepLoudness; b.WadeBonus = a.WadeBonus;
            b.ActionPoints = a.ActionPoints;
        }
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
        RestoreAgents(first.Sim, resumed.Sim);
        var actual = new StringBuilder();
        Listen(resumed, actual);
        Run(resumed, before, before + after, actual);

        Assert.False(resumed.Npcs.LoadPending);
        Assert.Equal(expected.ToString(), actual.ToString());
        Assert.Equal(straight.Npcs.Clock, resumed.Npcs.Clock);
        Assert.Equal(straight.Npcs.PathSearches, resumed.Npcs.PathSearches);
        Assert.Equal(Saved(straight.World), Saved(resumed.World)); // the NPC block included, byte for byte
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

        // Factions come back at once; brains wait for their agents.
        Assert.Equal(first.Guards, resumed.Sim.Factions.Define("guards"));
        Assert.True(resumed.Sim.Factions.AreHostile(first.Guards, Factions.Player));
        Assert.Empty(resumed.Npcs.Brains);
        Assert.True(resumed.Npcs.LoadPending);
        // Saving again before anything was restored loses nothing.
        Assert.Equal(Saved(first.World), Saved(resumed.World));

        RestoreAgents(first.Sim, resumed.Sim);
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
        first.Npcs.WriteVersion = 2;
        Assert.NotEqual(old.Length, Saved(first.World).Length);

        var resumed = Build(populate: false);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(old));
        Assert.Equal(old, Saved(resumed.World)); // passed on untouched while nothing has claimed it
        RestoreAgents(first.Sim, resumed.Sim);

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
        var sim = new Simulation(world);
        RestoreAgents(first.Sim, sim);
        var npcs = sim.EnableNpcs();                 // claims the block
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
