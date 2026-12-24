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
    /// <summary>
    /// The agents come back with the save itself now (the block "simulation.agents"). This
    /// used to put them back by hand; what is left is the check that they are there. (Called
    /// before the load, as some tests do to have agents first, there is nothing to check yet.)
    /// </summary>
    private static void RestoreAgents(Simulation from, Simulation to)
    {
        if (to.Agents.Count == 0) return;
        Assert.Equal(from.Agents.Select(a => a.Name), to.Agents.Select(a => a.Name));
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

        // Factions come back at once; so do the agents (the simulation saves them), and the
        // brains are put together at the first look at them.
        Assert.Equal(first.Guards, resumed.Sim.Factions.Define("guards"));
        Assert.True(resumed.Sim.Factions.AreHostile(first.Guards, Factions.Player));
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

    /// <summary>The scene's save as a program that wrote an earlier layout of the "npcs" block left it.</summary>
    private static byte[] InLayout(Scene s, int layout)
    {
        var (version, bytes) = s.Npcs.BlockInLayout(layout);
        var blocks = s.World.CollectState().Where(b => b.Key != NpcDirector.StateKey).Append((NpcDirector.StateKey, version, bytes))
            .OrderBy(b => b.Item1, StringComparer.Ordinal).ToArray();
        return OldFormats.Write(s.World, 5, blocks);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ASaveInAnEarlierLayoutStillLoads(int layout)
    {
        var first = Build(populate: true);
        Run(first, 0, 705, null);
        byte[] old = InLayout(first, layout);
        Assert.NotEqual(old.Length, Saved(first.World).Length);

        var resumed = Build(populate: false);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(old));
        Assert.Equal(first.Npcs.Clock, resumed.Npcs.Clock); // in place at once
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
    public void AnEarlierLayoutLoadedBeforeNpcsAreEnabledIsPassedOnUntouched()
    {
        var first = Build(populate: true);
        Run(first, 0, 705, null);
        byte[] old = InLayout(first, 2);
        var world = new World(MaterialTable.CreateDefault());
        WorldSerializer.LoadInto(world, new MemoryStream(old));
        var (_, version, bytes) = world.CollectState().Single(b => b.Key == NpcDirector.StateKey);
        Assert.Equal(1, version);
        Assert.Equal(first.Npcs.BlockInLayout(2).Bytes, bytes);
    }

    // ---- consistent straight after a load ----

    [Theory]
    [InlineData(300, false)]
    [InlineData(702, false)] // with noises of the save still waiting
    [InlineData(702, true)]
    [InlineData(1000, true)]
    public void ANoiseMadeBetweenLoadingAndTheFirstStepIsHeardAsInAnUnbrokenGame(int before, bool agentsFirst)
    {
        const int after = 400;
        void Bang(Scene s)
        {
            s.Sim.EmitNoise(new Vec3d(10.5, 1.5, 10.5), 16);
            s.Sim.EmitNoise(new Noise(new Vec3d(30.5, 1.5, 28.5), 12, NoiseKind.Footstep, s.Sim.Agents.Count > 0 ? s.Sim.Agents[0] : null));
        }

        var straight = Build(populate: true);
        Run(straight, 0, before, null);
        var expected = new StringBuilder();
        Listen(straight, expected);
        Bang(straight);
        Run(straight, before, before + after, expected);
        // The noise is heard at the very first step: that is the one that used to be lost.
        Assert.Contains("hears Other", expected.ToString()[..expected.ToString().IndexOf('\n')]);

        var first = Build(populate: true);
        Run(first, 0, before, null);
        byte[] save = Saved(first.World);

        var resumed = Build(populate: false, seed: 999);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(save));
        resumed.Npcs.Light!.InvalidateAll();
        Assert.Equal(first.Npcs.Clock, resumed.Npcs.Clock); // not 0 until the first step
        Assert.Equal(first.Npcs.RandomState, resumed.Npcs.RandomState);
        if (agentsFirst) RestoreAgents(first.Sim, resumed.Sim);
        var actual = new StringBuilder();
        Listen(resumed, actual);
        // Without its agents the footstep has nobody to be the footstep of; leave it out on both sides then.
        if (agentsFirst) Bang(resumed);
        else
        {
            resumed.Sim.EmitNoise(new Vec3d(10.5, 1.5, 10.5), 16);
            RestoreAgents(first.Sim, resumed.Sim);
            resumed.Sim.EmitNoise(new Noise(new Vec3d(30.5, 1.5, 28.5), 12, NoiseKind.Footstep, resumed.Sim.Agents[0]));
        }
        Assert.True(resumed.Npcs.LoadPending);
        Run(resumed, before, before + after, actual);

        Assert.Equal(expected.ToString(), actual.ToString());
        Assert.Equal(Saved(straight.World), Saved(resumed.World));
    }

    [Fact]
    public void SavingAgainWithALoadStillPendingKeepsNoisesMadeSince()
    {
        var first = Build(populate: true);
        Run(first, 0, 702, null);
        byte[] save = Saved(first.World);
        first.Sim.EmitNoise(new Vec3d(10.5, 1.5, 10.5), 16);
        byte[] withNoise = Saved(first.World);
        Assert.NotEqual(save, withNoise);

        var resumed = Build(populate: false);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(save));
        resumed.Sim.EmitNoise(new Vec3d(10.5, 1.5, 10.5), 16);
        Assert.True(resumed.Npcs.LoadPending);
        Assert.Equal(withNoise, Saved(resumed.World));
    }

    // ---- a bad block changes nothing ----

    private static byte[] FileWithNpcBlock(Scene donor, int version, byte[] bytes)
    {
        var blocks = donor.World.CollectState().Where(b => b.Key != NpcDirector.StateKey).Append((NpcDirector.StateKey, version, bytes))
            .OrderBy(b => b.Item1, StringComparer.Ordinal).ToArray();
        return OldFormats.Write(donor.World, 5, blocks);
    }

    /// <summary>Where a brain's own fields start in the block: just after the second mention of its archetype's name.</summary>
    private static int AfterBrainName(byte[] block, string archetype)
    {
        byte[] name = Encoding.UTF8.GetBytes(archetype);
        int found = 0;
        for (int i = 1; i + name.Length <= block.Length; i++)
        {
            if (block[i - 1] != name.Length || !block.AsSpan(i, name.Length).SequenceEqual(name)) continue;
            if (++found == 2) return i + name.Length;
        }
        throw new InvalidOperationException("no brain of that archetype in the block");
    }

    public static IEnumerable<object[]> BadBlocks() => new[]
    {
        "empty", "cut in half", "one byte short", "three bytes too long", "newer version", "version zero",
        "relation out of range", "far too many teams", "negative count of teams", "alert level out of range",
        "enabled neither yes nor no", "inner length wrong", "far too many brains", "layout byte unknown", "old layout cut", "old layout cut to three bytes",
    }.Select(how => new object[] { how });

    [Theory]
    [MemberData(nameof(BadBlocks))]
    public void ABadNpcBlockFailsTheLoadAndChangesNothing(string how)
    {
        var donor = Build(populate: true, seed: 5);
        Run(donor, 0, 705, null);
        var (_, version, good) = donor.World.CollectState().Single(b => b.Key == NpcDirector.StateKey);
        Assert.Equal(NpcDirector.BlockVersion, version);
        byte[] bytes = (byte[])good.Clone();
        int brain = AfterBrainName(good, "rounds");
        // After the factions (default relation, team count, names, relation count, relations) comes the length of the rest.
        switch (how)
        {
            case "empty": bytes = Array.Empty<byte>(); break;
            case "cut in half": bytes = good[..(good.Length / 2)]; break;
            case "one byte short": bytes = good[..^1]; break;
            case "three bytes too long": bytes = good.Concat(new byte[3]).ToArray(); break;
            case "newer version": version++; break;
            case "version zero": version = 0; break;
            case "relation out of range": bytes[0] = 3; break;
            case "far too many teams": BitConverter.GetBytes(int.MaxValue).CopyTo(bytes, 1); break;
            case "negative count of teams": BitConverter.GetBytes(-2).CopyTo(bytes, 1); break;
            case "enabled neither yes nor no": bytes[brain] = 3; break; // from layout 4 on: who controls it, 0 to 2
            case "alert level out of range": bytes[brain + 1] = 3; break;
            case "inner length wrong":
            {
                // The last four bytes are the count of queued walks; adding one entry leaves the length before it wrong.
                bytes = good.Concat(new byte[4]).ToArray();
                break;
            }
            case "far too many brains":
            {
                // The count of brains sits just before the first brain: its agent id (4 bytes), then its archetype's name.
                int first = AfterBrainName(good, "rounds") - "rounds".Length - 1 - 4 - 4;
                BitConverter.GetBytes(int.MaxValue / 2).CopyTo(bytes, first);
                break;
            }
            case "layout byte unknown": (version, bytes) = donor.Npcs.BlockInLayout(2); bytes[0] = 3; break;
            case "old layout cut": (version, bytes) = donor.Npcs.BlockInLayout(1); bytes = bytes[..(bytes.Length - 7)]; break;
            case "old layout cut to three bytes": (version, bytes) = donor.Npcs.BlockInLayout(2); bytes = bytes[..3]; break;
            default: throw new ArgumentException(how);
        }
        byte[] file = FileWithNpcBlock(donor, version, bytes);

        var victim = Build(populate: true);
        var twin = Build(populate: true);
        Run(victim, 0, 702, null);
        Run(twin, 0, 702, null);
        byte[] before = Saved(victim.World);
        var brains = victim.Npcs.Brains.ToArray();
        var agents = victim.Sim.Agents.Select(a => (a.X, a.Y, a.Z, a.Facing, a.Goal, a.Moving, a.Team)).ToArray();
        int teams = victim.Sim.Factions.Count;

        var error = Record.Exception(() => WorldSerializer.LoadInto(victim.World, new MemoryStream(file)));
        Assert.IsType<InvalidDataException>(error);

        Assert.Equal(before, Saved(victim.World)); // cells and every block, the NPCs' included
        Assert.False(victim.Npcs.LoadPending);
        Assert.Equal(brains, victim.Npcs.Brains.ToArray()); // the very same brains
        Assert.Equal(agents, victim.Sim.Agents.Select(a => (a.X, a.Y, a.Z, a.Facing, a.Goal, a.Moving, a.Team)).ToArray());
        Assert.Equal(teams, victim.Sim.Factions.Count);
        Assert.Equal(twin.Npcs.Clock, victim.Npcs.Clock);
        Assert.Equal(twin.Npcs.RandomState, victim.Npcs.RandomState);

        StringBuilder expected = new(), actual = new();
        Listen(twin, expected);
        Listen(victim, actual);
        Run(twin, 702, 1100, expected);
        Run(victim, 702, 1100, actual);
        Assert.Equal(expected.ToString(), actual.ToString()); // and it carries on as if nothing had been tried
        Assert.Equal(Saved(twin.World), Saved(victim.World));
    }

    [Fact]
    public void TheUndamagedFixtureOfTheBadBlockTestLoads()
    {
        var donor = Build(populate: true, seed: 5);
        Run(donor, 0, 705, null);
        var (_, version, good) = donor.World.CollectState().Single(b => b.Key == NpcDirector.StateKey);
        var victim = Build(populate: true);
        WorldSerializer.LoadInto(victim.World, new MemoryStream(FileWithNpcBlock(donor, version, good)));
        Assert.Equal(donor.Npcs.Clock, victim.Npcs.Clock);
        Assert.Equal(Saved(donor.World), Saved(victim.World));
    }

    [Fact]
    public void ABlockDamagedAnywhereEitherLoadsOrChangesNothing()
    {
        var donor = Build(populate: true, seed: 5);
        Run(donor, 0, 705, null);
        var (_, version, good) = donor.World.CollectState().Single(b => b.Key == NpcDirector.StateKey);
        var victim = Build(populate: true);
        Run(victim, 0, 60, null);
        byte[] before = Saved(victim.World);
        var random = new Random(7);
        int failed = 0;
        for (int i = 0; i < 400; i++)
        {
            byte[] bytes = (byte[])good.Clone();
            int at = random.Next(bytes.Length);
            bytes[at] = (byte)(i % 3 == 0 ? 0xFF : i % 3 == 1 ? bytes[at] ^ (1 << random.Next(8)) : random.Next(256));
            var error = Record.Exception(() => WorldSerializer.LoadInto(victim.World, new MemoryStream(FileWithNpcBlock(donor, version, bytes))));
            if (error == null)
            {
                // Damage the checks cannot tell from a real save: start again from a clean game.
                victim = Build(populate: true);
                Run(victim, 0, 60, null);
                Assert.Equal(before, Saved(victim.World));
                continue;
            }
            failed++;
            Assert.IsType<InvalidDataException>(error);
            Assert.Equal(before, Saved(victim.World));
            Assert.False(victim.Npcs.LoadPending);
        }
        Assert.True(failed > 40, $"only {failed} of 400 damaged blocks were refused");
        Run(victim, 60, 200, null);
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
