using Sim;
using Sim.Ai;
using Xunit.Abstractions;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>
/// What the game's own code may do from inside the AI — an event handler, a behaviour's
/// function — and what may reach a save: handlers that take an NPC over, reset it, remove it or
/// load a file; things a handler adds; values the loader would refuse.
/// </summary>
public class NpcHandlerTests(ITestOutputHelper output)
{
    private const double East = Math.PI / 2;

    private static byte[] Saved(World w) => LoadFixTests.Saved(w);
    private static void Load(World w, byte[] f) => LoadFixTests.Load(w, f);
    private static byte[] NpcBlock(World w) => w.CollectState().Single(b => b.Key == NpcDirector.StateKey).Bytes;

    private static (Simulation Sim, NpcDirector Npcs, int Guards) Flat(int size = 40)
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var npcs = sim.EnableNpcs(7);
        int g = sim.Factions.Define("guards");
        sim.Factions.Set(g, Factions.Player, Relation.Hostile);
        return (sim, npcs, g);
    }

    private static Agent Put(Simulation sim, int team, Int3 at, double facing = East)
    {
        var a = sim.Spawn("a" + sim.Agents.Count, at);
        a.Team = team;
        a.Facing = facing;
        return a;
    }

    private static void Run(Simulation sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    private sealed class Do : Behaviour
    {
        public Do() { Priority = 10; }
        public Action<NpcBrain> What { get; init; } = _ => { };
        public Func<NpcBrain, double> Want { get; init; } = _ => 10;
        public Action<NpcBrain>? OnEnter { get; init; }
        public Action<NpcBrain>? OnExit { get; init; }
        public override double Score(NpcBrain b) => Want(b);
        public override void Enter(NpcBrain b) => OnEnter?.Invoke(b);
        public override void Exit(NpcBrain b) => OnExit?.Invoke(b);
        public override void Update(NpcBrain b, double dt) => What(b);
    }

    // ---- taking an NPC over ----

    [Theory]
    [InlineData("External")]
    [InlineData("Passes")]
    [InlineData("Player")]
    [InlineData("Removed")]
    public void AGameThatTakesAnNpcOverWhenItsBehaviourChangesKeepsItsOrder(string how)
    {
        var (sim, npcs, g) = Flat();
        Put(sim, 0, new(8, 1, 5));
        var guard = Put(sim, g, new(3, 1, 5));
        npcs.Add(guard, new NpcArchetype { ReactionSeconds = 0, Behaviours = new Behaviour[] { new Idle(), new Pursue() } });
        var mark = new Int3(3, 1, 20);
        bool taken = false;
        npcs.BehaviourChanged += (a, _, now) =>
        {
            if (taken || now is not Pursue) return;
            taken = true;
            if (how == "Player") a.Team = 0;
            else if (how == "Removed") npcs.Remove(a);
            else npcs.BrainOf(a)!.Control = Enum.Parse<BrainControl>(how);
            Assert.True(sim.OrderMove(a, mark));
        };
        Run(sim, 900);
        Assert.True(taken);
        Assert.Equal(mark, guard.Cell);
    }

    [Fact]
    public void AnNpcTakenOverInABehavioursOwnCodeIsLeftAlone()
    {
        foreach (string where in new[] { "score", "enter", "exit", "update" })
        {
            var (sim, npcs, g) = Flat();
            var npc = Put(sim, g, new(3, 1, 5));
            var mark = new Int3(3, 1, 20);
            bool taken = false;
            void Take(NpcBrain b)
            {
                if (taken || b.Director.Clock < 30) return;
                taken = true;
                b.Control = BrainControl.External;
                Assert.True(sim.OrderMove(b.Agent, mark));
            }
            var first = new Do
            {
                Want = b => { if (where == "score") Take(b); return b.Director.Clock < 30 ? 10 : 0; },
                OnExit = b => { if (where == "exit") Take(b); },
                What = b => b.MoveTo(new(9, 1, 9)),
            };
            var second = new Wander
            {
                Centre = new(20, 1, 20),
                PauseMin = 0,
                PauseMax = 0,
            };
            var third = new Do
            {
                Priority = 5,
                Want = b => b.Director.Clock >= 30 ? 20 : 0,
                OnEnter = b => { if (where == "enter") Take(b); },
                What = b => { if (where == "update") Take(b); else b.MoveTo(new(30, 1, 30)); },
            };
            npcs.Add(npc, new NpcArchetype { ThinkInterval = 1, Behaviours = new Behaviour[] { first, second, third } });
            Run(sim, 900);
            Assert.True(taken, where);
            Assert.True(mark == npc.Cell, $"taken over in {where}: ended at {npc.Cell}");
        }
    }

    // ---- resetting and removing from the game's own code ----

    [Fact]
    public void ResetOrRemoveFromAnywhereInAThinkDoesNotThrowAndLeavesNothingOrdered()
    {
        foreach (string what in new[] { "reset", "remove" })
        foreach (string where in new[] { "score", "enter", "exit", "update", "changed", "expectation", "asExpected" })
        {
            var (sim, npcs, g) = Flat();
            var npc = Put(sim, g, new(3, 1, 5));
            bool done = false;
            void Act(NpcBrain b)
            {
                if (done || b.Director.Clock < 30) return;
                done = true;
                if (what == "reset") b.Reset();
                else npcs.Remove(b.Agent);
            }
            var first = new Do { Want = b => { if (where == "score") Act(b); return b.Director.Clock < 30 ? 10 : 0; }, OnExit = b => { if (where == "exit") Act(b); } };
            var second = new Do
            {
                Want = b => b.Director.Clock >= 30 ? 20 : 0,
                OnEnter = b => { if (where == "enter") Act(b); },
                What = b => { if (where == "update") Act(b); if (b.IsRunning(b.Current!)) b.MoveTo(new(30, 1, 30)); },
            };
            var brain = npcs.Add(npc, new NpcArchetype { ThinkInterval = 1, Behaviours = new Behaviour[] { first, second } });
            npcs.BehaviourChanged += (a, _, _) => { if (where == "changed" && npcs.BrainOf(a) is { } b) Act(b); };
            npcs.ExpectationBroken += (a, _) => { if (where == "expectation" && npcs.BrainOf(a) is { } b) Act(b); };
            brain.Expect("there", new(6, 1, 5), () => { if (where == "asExpected") Act(brain); return npcs.Clock < 30; });
            for (int i = 0; i < 31 && !done; i++) sim.Step();
            Assert.True(done, $"{what} in {where}");
            Assert.True(npc.Goal == null || npc.Goal == npc.Path?[^1]);
            Run(sim, 200); // and the game goes on
            if (what == "remove") Assert.Null(npcs.BrainOf(npc));
            LoadFixTests.Load(Flat().Sim.World, Saved(sim.World)); // readable, whatever was going on (no brains to resolve without the archetype)
        }
    }

    // ---- loading from a handler ----

    [Theory]
    [InlineData("spotted")]
    [InlineData("heard")]
    [InlineData("changed")]
    [InlineData("waypoint")]
    [InlineData("stimulus")]
    [InlineData("broken")]
    [InlineData("alert")]
    [InlineData("noise")]
    [InlineData("score")]
    public void AFileLoadedFromAHandlerEndsWhatTheAiWasDoingInThatStep(string where)
    {
        var kind = new NpcArchetype
        {
            Name = "k",
            ThinkInterval = 1,
            ShoutLoudness = 12,
            Behaviours = new Behaviour[]
            {
                new Patrol { Waypoints = new Waypoint[] { new(new(4, 1, 5)), new(new(6, 1, 5)) } }, new Investigate(), new Pursue(),
                new Do { Want = b => { if (where == "score" && b.Director.Clock == 40) Again?.Invoke(); return 0; } },
            },
        };
        var (sim, npcs, g) = Flat();
        for (int i = 0; i < 4; i++) npcs.Add(Put(sim, g, new(3, 1, 5 + 3 * i)), kind);
        var hero = Put(sim, 0, new(30, 1, 30));
        foreach (var b in npcs.Brains) b.Expect("there", new(7, 1, 5), () => where == "waypoint" || npcs.Clock < 35);
        Run(sim, 20);
        byte[] file = Saved(sim.World);
        byte[] expected;
        {
            var (twin, n2, _) = Flat();
            n2.Register(kind);
            Load(twin.World, file);
            expected = NpcBlock(twin.World);
        }

        int loads = 0;
        void LoadIt()
        {
            if (loads > 0 || npcs.Clock < 30) return;
            loads++;
            Load(sim.World, file);
        }
        Again = where == "score" ? LoadIt : null;
        npcs.TargetSpotted += (_, _) => { if (where == "spotted") LoadIt(); };
        npcs.NoiseHeard += (_, _, _) => { if (where == "heard") LoadIt(); };
        npcs.BehaviourChanged += (_, _, _) => { if (where == "changed") LoadIt(); };
        npcs.WaypointReached += (_, _) => { if (where == "waypoint") LoadIt(); };
        npcs.StimulusNoticed += (_, _, _) => { if (where == "stimulus") LoadIt(); };
        npcs.ExpectationBroken += (_, _) => { if (where == "broken") LoadIt(); };
        npcs.AlertChanged += (_, _, _) => { if (where == "alert") LoadIt(); };
        sim.NoiseEmitted += _ => { if (where == "noise") LoadIt(); };

        for (int i = 0; i < 200 && loads == 0; i++)
        {
            if (i == 12 && where != "waypoint") sim.Teleport(hero, new(9, 1, 6)); // in view of the guards: spotted, shouted about, heard
            if (i == 14 && where != "waypoint") npcs.RaiseStimulus(new(8, 1, 8), InterestKind.Oddity, 1, true);
            if (loads == 0) sim.Step(); // (the stimulus may have been what loaded it)
            if (loads == 0) continue;
            // The step in which the file was loaded has done nothing more to the NPCs' state.
            Assert.Equal(expected, NpcBlock(sim.World));
        }
        Assert.Equal(1, loads);
        Again = null;
        foreach (var b in npcs.Brains) b.Expect("there", new(7, 1, 5), () => true);
        Run(sim, 300); // and it plays on from the file
        Assert.Equal(4, npcs.Brains.Count);
    }

    private static Action? Again;

    // ---- what a handler adds waits, and has a cap ----

    [Fact]
    public void AStimulusRaisedAtANewPlaceByEveryoneWhoNoticesOneEnds()
    {
        var (sim, npcs, g) = Flat();
        var quiet = new NpcArchetype { Behaviours = new Behaviour[] { new Investigate() } };
        for (int i = 0; i < 3; i++) npcs.Add(Put(sim, g, new(3, 1, 5 + 2 * i)), quiet);
        int noticed = 0, x = 8;
        int inside = -1;
        npcs.StimulusNoticed += (_, _, kind) =>
        {
            noticed++;
            inside = npcs.RaiseStimulus(new(++x % 6 + 8, 1, 6), kind, 1, true); // somewhere else every time
        };
        int first = npcs.RaiseStimulus(new(8, 1, 6), InterestKind.Oddity, 1, true);
        output.WriteLine($"{first} noticed the first, {noticed} notices in all");
        Assert.Equal(3, first);
        Assert.Equal(0, inside); // raised from a handler it waits, and says so
        Assert.True(noticed <= 3 * (1 + NpcDirector.MaxChainedStimuli));
        Assert.Equal(3, npcs.RaiseStimulus(new(20, 1, 6), InterestKind.Noise, 30, false)); // the next one starts afresh
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ANoiseMadeByWhoeverHearsOneIsHeardInTheNextRound(bool turns)
    {
        var (sim, npcs, g) = Flat();
        Put(sim, 0, new(30, 1, 30));
        var listener = Put(sim, g, new(3, 1, 5));
        npcs.Add(listener, new NpcArchetype { Behaviours = new Behaviour[] { new Idle() } });
        int heard = 0, most = 0, now = 0;
        long at = -1;
        npcs.NoiseHeard += (_, noise, _) =>
        {
            heard++;
            if (at != sim.Tick) (at, now) = (sim.Tick, 0);
            most = Math.Max(most, ++now);
            if (heard < 100000) sim.EmitNoise(noise.Position, noise.Loudness); // an echo, for ever
        };
        if (turns) sim.EnterTurnMode();
        sim.EmitNoise(new Vec3d(5.5, 1.5, 5.5), 10);
        if (turns) sim.EndTurn(); // the listener's turn: everything waiting is heard at its start
        Run(sim, 50);
        output.WriteLine($"heard {heard} times, at most {most} in one tick");
        Assert.True(heard >= 1);
        Assert.Equal(1, most);
    }

    // ---- values that must not reach a save ----

    [Fact]
    public void AnAgentOfAnotherSimulationIsRefused()
    {
        var (sim, npcs, g) = Flat();
        var (other, _, _) = Flat();
        Put(sim, g, new(3, 1, 5));
        var stranger = Put(other, g, new(3, 1, 5));
        var kind = new NpcArchetype { Behaviours = new Behaviour[] { new Idle() } };
        Assert.Throws<ArgumentException>(() => npcs.Add(stranger, kind));
        Assert.Throws<ArgumentException>(() => npcs.SetGait(stranger, Gait.Run));
        Assert.Throws<ArgumentException>(() => npcs.SetGaitProfile(stranger, GaitProfile.Around(3, 5)));
        Assert.Empty(npcs.Brains);
    }

    [Fact]
    public void AnAgentPutAbsurdlyFarAwayDoesNotStopTheGameAndItsSaveLoads()
    {
        var kind = new NpcArchetype { Name = "k", Behaviours = new Behaviour[] { new Wander { Centre = new(5, 1, 5) } } };
        foreach (var far in new[] { new Int3(int.MinValue, 1, 5), new Int3(5, int.MaxValue, 5), new Int3(int.MaxValue, 1, int.MinValue) })
        {
            var (sim, npcs, g) = Flat();
            var a = Put(sim, g, new(3, 1, 5));
            npcs.Add(a, kind);
            Run(sim, 5);
            try { sim.Teleport(a, far); }
            catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException) { a.Cell = far; } // however it got there
            Run(sim, 3);
            byte[] file = Saved(sim.World);
            sim.Teleport(a, new(3, 1, 5));
            Run(sim, 3);

            var (again, n2, _) = Flat();
            n2.Register(kind);
            Load(again.World, file);
            Run(again, 3);
        }
    }

    [Fact]
    public void AJobWithAVerbThereIsNoneOfLeavesNothingInTheSave()
    {
        var (sim, npcs, g) = Flat();
        var altar = sim.Entities.Spawn("altar", new(6, 1, 5))!;
        var statuses = new List<WorkStatus>();
        var kind = new NpcArchetype { Name = "k", Behaviours = new Behaviour[] { new Do { What = b => statuses.Add(b.Interact(altar, "no such \uD800 verb")) } } };
        var brain = npcs.Add(Put(sim, g, new(3, 1, 5)), kind);
        Run(sim, 30);
        Assert.All(statuses, s => Assert.Equal(WorkStatus.Failed, s));
        Assert.Null(brain.InteractTarget);
        byte[] file = Saved(sim.World);
        var (again, n2, _) = Flat();
        n2.Register(new NpcArchetype { Name = "k", Behaviours = new Behaviour[] { new Do() } });
        Load(again.World, file);
        _ = n2.Brains;
        Assert.Equal(LoadFixTests.Unzip(file), LoadFixTests.Unzip(Saved(again.World)));
    }

    // ---- saved exactly ----

    [Fact]
    public void GaitsAndWhoseTheSpeedIsAreSavedExactly()
    {
        var (sim, npcs, g) = Flat();
        Agent own = Put(sim, 0, new(3, 1, 3)), derived = Put(sim, 0, new(5, 1, 3)), walker = Put(sim, 0, new(7, 1, 3));
        npcs.SetGaitProfile(own, new GaitProfile(2, 4, 5, 9, 1, 0)); // walking, with a profile of its own
        derived.Speed = 3;
        npcs.SetGait(derived, Gait.Sneak);
        npcs.SetGait(walker, Gait.Run);
        npcs.SetGait(walker, Gait.Walk); // nothing is kept for it
        byte[] file = Saved(sim.World);

        var (again, n2, _) = Flat();
        Load(again.World, file);
        Assert.Equal(LoadFixTests.Unzip(file), LoadFixTests.Unzip(Saved(again.World)));
        Agent own2 = again.Agents[0], derived2 = again.Agents[1], walker2 = again.Agents[2];
        Assert.Equal(Gait.Sneak, n2.GaitOf(derived2));
        Assert.Equal(1.5f, derived2.Speed);
        n2.SetGait(derived2, Gait.Walk);
        Assert.Equal(3f, derived2.Speed);
        derived2.Speed = 2; // its own again
        n2.SetGait(derived2, Gait.Run);
        Assert.Equal(3.2f, derived2.Speed, 4);

        own2.Speed = 9; // the profile's, even at a walk
        n2.SetGait(own2, Gait.Run);
        n2.SetGait(own2, Gait.Walk);
        Assert.Equal(2f, own2.Speed);
        Assert.Equal(new GaitProfile(2, 4, 5, 9, 1, 0), n2.GaitProfileOf(own2));
        walker2.Speed = 1;
        Assert.Equal(GaitProfile.Around(1, walker2.FootstepLoudness), n2.GaitProfileOf(walker2));
    }

    /// <summary>The cells a worker could not get at, and when each may be tried again, survive a save at any moment.</summary>
    [Fact]
    public void WorkOnCellsSomeOfWhichCannotBeGotAtContinuesExactlyAfterALoad()
    {
        (Simulation, NpcDirector) Scene(bool populate)
        {
            var (sim, npcs, g) = Flat();
            var w = sim.World;
            ushort snow = w.Materials.Id("snow"), brick = w.Materials.Id("brick");
            Int3[] cells = { new(8, 1, 5), new(10, 1, 5), new(12, 1, 9), new(20, 1, 5), new(14, 1, 12) };
            npcs.Register(new NpcArchetype { Name = "digger", Behaviours = new Behaviour[] { new WorkCells { Cells = cells }, new Idle { Post = new(4, 1, 5) } } });
            if (!populate) return (sim, npcs);
            foreach (var x in cells) w.SetFill(x, snow, 200);
            foreach (var x in cells.Take(3))
                for (int y = 1; y <= 2; y++)
                {
                    w.SetFace(new(x.X, y, x.Z), Axis.X, brick);
                    w.SetFace(new(x.X + 1, y, x.Z), Axis.X, brick);
                    w.SetFace(new(x.X, y, x.Z), Axis.Z, brick);
                    w.SetFace(new(x.X, y, x.Z + 1), Axis.Z, brick);
                }
            npcs.Add(Put(sim, g, new(4, 1, 5)), npcs.ArchetypeNamed("digger")!);
            return (sim, npcs);
        }

        var (a, na) = Scene(true);
        int differ = 0;
        string first = "";
        for (int t = 0; t < 1500; t++)
        {
            a.Step();
            if (t % 97 != 13) continue;
            byte[] file = Saved(a.World);
            var (b, nb) = Scene(false);
            Load(b.World, file);
            _ = nb.Brains;
            if (!LoadFixTests.Unzip(file).SequenceEqual(LoadFixTests.Unzip(Saved(b.World)))) { differ++; if (first == "") first = $"saved again differs at {t}"; }
            var (c, _) = Scene(true);
            for (int i = 0; i <= t; i++) c.Step();
            for (int i = 0; i < 300; i++) { b.Step(); c.Step(); }
            if (!NpcBlock(b.World).SequenceEqual(NpcBlock(c.World)) || b.Agents[0].Cell != c.Agents[0].Cell) { differ++; if (first == "") first = $"continues differently from {t}"; }
        }
        output.WriteLine($"searches {na.PathSearches}; {first}");
        Assert.Equal(0, differ);
        Assert.True(Nav.IsStandable(a.World, new(20, 1, 5)) && Nav.IsStandable(a.World, new(14, 1, 12)));
        Assert.True(na.PathSearches < 400, $"{na.PathSearches} path searches in 25 seconds");
    }

    [Theory]
    [InlineData("turn begun")]
    [InlineData("turn heard")]
    [InlineData("walking without a profile")]
    [InlineData("gait unknown")]
    public void DamageToWhatTheSecondReviewAddedIsRefused(string how)
    {
        var (sim, npcs, g) = Flat();
        var a = Put(sim, 0, new(3, 1, 3));
        npcs.SetGait(a, Gait.Run);
        Run(sim, 3);
        var (key, version, good) = sim.World.CollectState().Single(b => b.Key == NpcDirector.StateKey);
        byte[] bytes = (byte[])good.Clone();
        int factions;
        using (var ms = new MemoryStream())
        {
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) sim.Factions.Capture().Write(w);
            factions = (int)ms.Length;
        }
        // After the factions: length of the rest, agents needed, no archetype names, clock, random, two counters, mode.
        int turn = factions + 4 + 4 + 4 + 8 + 8 + 8 + 8 + 1;
        Assert.Equal(0, BitConverter.ToInt32(bytes, turn));
        Assert.Equal(1, BitConverter.ToInt32(bytes, turn + 4));
        // The one gait is the last thing in the block: agent, gait, own, three speeds and loudnesses, three visibilities.
        int gait = bytes.Length - 66 + 4;
        Assert.Equal((byte)Gait.Run, bytes[gait]);
        switch (how)
        {
            case "turn begun": bytes[turn] = 2; break;
            case "turn heard": bytes[turn + 4] = 7; break;
            case "walking without a profile": bytes[gait] = (byte)Gait.Walk; break;
            case "gait unknown": bytes[gait] = 3; break;
        }
        var blocks = sim.World.CollectState().Where(b => b.Key != NpcDirector.StateKey).Append((key, version, bytes)).OrderBy(b => b.Item1, StringComparer.Ordinal).ToArray();
        byte[] file = OldFormats.Write(sim.World, 5, blocks);
        byte[] before = LoadFixTests.Unzip(Saved(sim.World));
        Assert.Throws<InvalidDataException>(() => Load(sim.World, file));
        Assert.Equal(before, LoadFixTests.Unzip(Saved(sim.World)));
    }

    /// <summary>An interest nothing lets go of — an NPC without Investigate — is forgotten after the time the NPC remembers things for, and that is saved exactly.</summary>
    [Fact]
    public void AnInterestNobodyTakesUpExpiresAndTheSaveKnowsWhen()
    {
        var kind = new NpcArchetype { Name = "k", Senses = new SenseConfig { MemorySeconds = 5 }, Behaviours = new Behaviour[] { new Idle() } };
        var (sim, npcs, g) = Flat();
        var brain = npcs.Add(Put(sim, g, new(3, 1, 5)), kind);
        var alerts = new List<AlertLevel>();
        npcs.AlertChanged += (_, _, now) => alerts.Add(now);
        Run(sim, 10);
        Assert.Equal(1, npcs.RaiseStimulus(new(8, 1, 6), InterestKind.Oddity, 1, true));
        Run(sim, 200);
        Assert.NotNull(brain.Interest);
        byte[] file = Saved(sim.World);
        var (again, n2, _) = Flat();
        n2.Register(kind);
        Load(again.World, file);
        int left = 0, leftAgain = 0;
        while (brain.Interest != null && left < 1000) { sim.Step(); left++; }
        while (n2.Brains[0].Interest != null && leftAgain < 1000) { again.Step(); leftAgain++; }
        output.WriteLine($"forgotten {200 + left} ticks after it was noticed; loaded game the same: {leftAgain == left}");
        Assert.InRange(200 + left, 300, 312);
        Assert.Equal(left, leftAgain);
        Assert.Equal(new[] { AlertLevel.Suspicious, AlertLevel.Calm }, alerts);
    }
}
