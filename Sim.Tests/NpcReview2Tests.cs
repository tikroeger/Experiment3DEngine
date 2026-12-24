using Sim; using Sim.Ai; using Xunit.Abstractions;
using static Sim.Tests.EntityTestWorld;
namespace Sim.Tests;
/// <summary>Second review of the NPC round: one small test per defect found.</summary>
public class NpcReview2Tests(ITestOutputHelper o)
{
    const double East = Math.PI / 2, West = -Math.PI / 2;
    static byte[] Saved(World w) => LoadFixTests.Saved(w);
    static void Load(World w, byte[] f) => LoadFixTests.Load(w, f);
    static byte[] Raw(World w) => LoadFixTests.Unzip(Saved(w));

    static (Simulation Sim, NpcDirector Npcs, int Guards) Flat(int size = 40)
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        var sim = new Simulation(w); var npcs = sim.EnableNpcs(7);
        int g = sim.Factions.Define("guards"); sim.Factions.Set(g, Factions.Player, Relation.Hostile);
        return (sim, npcs, g);
    }
    static Agent Put(Simulation sim, int team, Int3 at, double facing = East) { var a = sim.Spawn("a" + sim.Agents.Count, at); a.Team = team; a.Facing = facing; return a; }
    static void Run(Simulation sim, int ticks) { for (int i = 0; i < ticks; i++) sim.Step(); }
    static void MustLoad(byte[] f, params NpcArchetype[] kinds) { var (s, n, _) = Flat(); foreach (var k in kinds) n.Register(k); Load(s.World, f); s.Step(); }

    sealed class Do : Behaviour
    {
        public Do() { Priority = 10; }
        public Action<NpcBrain> What { get; init; } = _ => { };
        public Func<NpcBrain, double> Want { get; init; } = _ => 10;
        public override double Score(NpcBrain b) => Want(b);
        public override void Update(NpcBrain b, double dt) => What(b);
    }

    // ---- unloadable saves ----
    [Theory] [InlineData(false)] [InlineData(true)] public void SavingAfterRemovingOrReplacingAnNpcWhoseWalkIsStillQueuedLoads(bool replace)
    {
        var (sim, npcs, g) = Flat();
        var kind = new NpcArchetype { Name = "walker", ThinkInterval = 1, Behaviours = new Behaviour[] { new Patrol { Waypoints = new Waypoint[] { new(new(20, 1, 20)), new(new(5, 1, 5)) } } } };
        for (int i = 0; i < 8; i++) npcs.Add(Put(sim, g, new(2 + 2 * i, 1, 2)), kind);
        sim.Step(); // two are served, six wait
        var last = sim.Agents[7];
        npcs.Remove(last); if (replace) { npcs.Add(last, kind); npcs.BrainOf(last)!.MoveTo(new(9, 1, 9)); }
        MustLoad(Saved(sim.World), kind);
    }
    [Fact] public void ParametersChangedInPlaceStillSaveAndLoad()
    {
        var (sim, npcs, g) = Flat(); var route = new List<Waypoint> { new(new(5, 1, 5)) };
        var kind = new NpcArchetype { Name = "k", Behaviours = new Behaviour[] { new Patrol() } };
        npcs.Add(Put(sim, g, new(2, 1, 2)), kind, new NpcParameters { Waypoints = route });
        route.Add(new Waypoint(new(9, 1, 9), double.PositiveInfinity)); // refused by Checked(), had it been there before
        MustLoad(Saved(sim.World), kind);
    }
    [Theory] [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)] public void AFacingThatIsNoNumberIsRefusedOrLoads(double facing)
    {
        var (sim, npcs, g) = Flat(); var kind = new NpcArchetype { Name = "k", Behaviours = new Behaviour[] { new StayWhile { Place = new(2, 1, 2), Facing = facing, Needed = _ => true } } };
        npcs.Add(Put(sim, g, new(2, 1, 2)), kind); Run(sim, 20);
        MustLoad(Saved(sim.World), kind);
    }
    /// <summary>Two names that are each half a surrogate pair come back from a file as one and the same: such names are refused where they are given.</summary>
    [Fact] public void NamesThatAreNotWellFormedTextAreRefused()
    {
        var (sim, npcs, g) = Flat(); var kind = new NpcArchetype { Name = "k", Behaviours = new Behaviour[] { new Idle() } };
        var b = npcs.Add(Put(sim, g, new(2, 1, 2)), kind);
        Assert.Throws<ArgumentException>(() => b.Expect("\uD800", new(5, 1, 2), () => false));
        Assert.Throws<ArgumentException>(() => b.Expect("a\uDC00b", new(5, 1, 2), () => false));
        Assert.Throws<ArgumentException>(() => new NpcArchetype { Name = "\uD801" });
        Assert.Throws<ArgumentException>(() => sim.Factions.Define("\uD801"));
        b.Expect("\U0001F600 fine", new(5, 1, 2), () => false); b.Expect("", new(6, 1, 2), () => false); Run(sim, 20);
        Assert.All(b.Expectations, e => Assert.True(e.Noticed));
        MustLoad(Saved(sim.World), kind);
    }

    // ---- control given away inside a handler ----
    [Theory] [InlineData("External")] [InlineData("Passes")] [InlineData("Player")] public void AGameThatTakesOverAnNpcWhenItSpotsSomebodyKeepsItsOrder(string how)
    {
        var (sim, npcs, g) = Flat(); var hero = Put(sim, 0, new(8, 1, 5)); var guard = Put(sim, g, new(3, 1, 5));
        npcs.Add(guard, new NpcArchetype { Behaviours = new Behaviour[] { new Idle(), new Pursue() } });
        var mark = new Int3(3, 1, 20); int changes = 0; bool taken = false;
        npcs.BehaviourChanged += (_, _, _) => { if (taken) changes++; };
        npcs.TargetSpotted += (a, _) =>
        {
            taken = true;
            if (how == "Player") a.Team = 0; else npcs.BrainOf(a)!.Control = Enum.Parse<BrainControl>(how);
            Assert.True(sim.OrderMove(a, mark)); // the scripted scene begins
        };
        for (int i = 0; i < 300 && !taken; i++) sim.Step();
        Assert.True(taken);
        o.WriteLine($"{how}: goal after the tick {guard.Goal}, ordered {mark}, behaviour changes after taking over {changes}");
        Run(sim, 900);
        Assert.Equal(mark, guard.Cell);
    }
    [Theory] [InlineData("External")] [InlineData("Player")] public void InTurnModeAnNpcTakenOverInItsTurnKeepsItsTurn(string how)
    {
        var (sim, npcs, g) = Flat(); var hero = Put(sim, 0, new(8, 1, 5)); var guard = Put(sim, g, new(3, 1, 5), West); guard.Initiative = 5;
        npcs.Add(guard, new NpcArchetype { Behaviours = new Behaviour[] { new Idle(), new Pursue() } });
        bool taken = false; int ended = 0;
        npcs.TargetSpotted += (a, _) => { taken = true; if (how == "Player") a.Team = 0; else npcs.BrainOf(a)!.Control = BrainControl.External; };
        sim.TurnEnded += a => { if (taken && a == guard) ended++; };
        sim.EnterTurnMode();
        guard.Facing = East;
        Run(sim, 60);
        Assert.True(taken);
        Assert.Equal(0, ended); // nobody but the game may end it now
        Assert.Same(guard, sim.ActiveAgent);
    }

    // ---- work on things that are used up ----
    [Fact] public void AVerbThatUsesUpItsTargetIsReportedDone()
    {
        var (sim, npcs, g) = Flat(); var seen = new List<WorkStatus>(); int eaten = 0;
        sim.Verbs.Register("coin", VerbNames.Take, (s, a, t, _) => { eaten++; return s.Entities.Remove(t); });
        var coin = sim.Entities.Spawn("coin", new(6, 1, 5))!;
        npcs.Add(Put(sim, g, new(3, 1, 5)), new NpcArchetype { Behaviours = new Behaviour[] { new Do { What = b => { var s = b.Interact(coin, VerbNames.Take); if (seen.Count == 0 || seen[^1] != s) seen.Add(s); } } } });
        Run(sim, 600); o.WriteLine($"eaten {eaten}, statuses {string.Join(",", seen)}");
        Assert.Equal(1, eaten); Assert.Contains(WorkStatus.Done, seen);
    }
    [Fact] public void AVerbThatUsesUpTheItemIsReportedDoneAndNotRepeatedWithoutIt()
    {
        var (sim, npcs, g) = Flat(); var seen = new List<WorkStatus>(); var with = new List<string>(); bool done = false;
        sim.Verbs.Register("altar", "pray", (s, a, t, w) => { with.Add(w == null ? "nothing" : w.Def.Name); if (w != null) s.Entities.Remove(w); return true; });
        var altar = sim.Entities.Spawn("altar", new(6, 1, 5))!; var npc = Put(sim, g, new(3, 1, 5));
        var coin = sim.Entities.Spawn("coin", new(3, 1, 5))!; Assert.True(sim.Entities.GiveTo(npc, coin));
        npcs.Add(npc, new NpcArchetype { Behaviours = new Behaviour[] { new Do { What = b => { if (done) return; var s = b.Interact(altar, "pray", coin); if (seen.Count == 0 || seen[^1] != s) seen.Add(s); done = s == WorkStatus.Done; } } } });
        Run(sim, 1200); o.WriteLine($"carried out with {string.Join(",", with)}; statuses {string.Join(",", seen)}");
        Assert.Equal(new[] { "coin" }, with); Assert.Contains(WorkStatus.Done, seen);
    }
    [Theory] [InlineData(false)] [InlineData(true)] public void AJobOnSomethingGoneSavesTheSameAfterLoading(bool item)
    {
        NpcArchetype Kind(Func<World, Entity?> target, Func<World, Entity?> with) => new() { Name = "k", Behaviours = new Behaviour[] { new Do { What = b => { if (target(b.World) is { } t) b.Interact(t, "pray", with(b.World)); } } } };
        var (sim, npcs, g) = Flat(); var altar = sim.Entities.Spawn("altar", new(6, 1, 5))!; var npc = Put(sim, g, new(3, 1, 5));
        var coin = sim.Entities.Spawn("coin", new(3, 1, 5))!; Assert.True(sim.Entities.GiveTo(npc, coin));
        npcs.Add(npc, Kind(_ => altar, _ => item ? coin : null));
        Run(sim, 10); sim.Entities.Remove(item ? coin : altar); Run(sim, 30);
        var file = Saved(sim.World);
        var (s2, n2, _) = Flat(); n2.Register(Kind(w => w.Entities.All.FirstOrDefault(e => e.Def.Name == "altar"), _ => null)); Load(s2.World, file); _ = n2.Brains;
        Assert.Equal(LoadFixTests.Unzip(file), Raw(s2.World));
    }

    // ---- gaits ----
    [Fact] public void AnAgentWhoseSpeedChangesBetweenGaitsRunsFromItsNewSpeed()
    {
        var (sim, npcs, _) = Flat(); var a = Put(sim, 0, new(3, 1, 3));
        a.Speed = 3; npcs.SetGait(a, Gait.Run); npcs.SetGait(a, Gait.Walk); Assert.Equal(3, a.Speed);
        a.Speed = 1.5f; // wounded, while walking and without a profile of its own
        npcs.SetGait(a, Gait.Run); float run = a.Speed; npcs.SetGait(a, Gait.Walk);
        o.WriteLine($"runs at {run}, walks at {a.Speed} afterwards");
        Assert.Equal(2.4f, run, 3); Assert.Equal(1.5f, a.Speed);
    }
    [Theory] [InlineData("speed 0")] [InlineData("loudness inf")] [InlineData("loudness nan")] public void AnOddAgentDoesNotStopTheGame(string what)
    {
        var (sim, npcs, g) = Flat(); Put(sim, 0, new(9, 1, 5)); var a = Put(sim, g, new(3, 1, 5));
        if (what == "speed 0") a.Speed = 0; else if (what == "loudness inf") a.FootstepLoudness = double.PositiveInfinity; else if (what == "loudness nan") a.FootstepLoudness = double.NaN;
        npcs.Add(a, new NpcArchetype { Name = "k", Behaviours = new Behaviour[] { new Pursue { UseGait = what == "speed 0" ? Gait.Run : null } } });
        Run(sim, 300);
        if (what != "speed 0") MustLoad(Saved(sim.World), npcs.ArchetypeNamed("k")!); // the footsteps waiting to be heard included
    }
    /// <summary>A shout that is no number is refused where the archetype is made, not in the step that would shout it.</summary>
    [Theory] [InlineData(double.PositiveInfinity)] [InlineData(double.NaN)] public void AShoutLoudnessThatIsNoNumberIsRefused(double loudness)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new NpcArchetype { ShoutLoudness = loudness });
        var (sim, npcs, g) = Flat(); var a = Put(sim, g, new(3, 1, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => npcs.Shout(a, loudness, null, new(1, 1, 1)));
        Assert.True(new NpcArchetype { ShoutLoudness = double.NegativeInfinity }.ShoutLoudness < 0); // below 0 is simply quiet
    }

    // ---- reaction time ----
    [Theory] [InlineData(true)] [InlineData(false)] public void AGuardToldByAShoutDoesNotActInTheTickItHearsIt(bool turns)
    {
        var (sim, npcs, g) = Flat(); var hero = Put(sim, 0, new(20, 1, 5)); hero.Initiative = 9;
        var guard = Put(sim, g, new(3, 1, 5), West); var caller = Put(sim, g, new(3, 1, 12), West);
        npcs.Add(guard, new NpcArchetype { ThinkInterval = turns ? 6 : 45, Behaviours = new Behaviour[] { new Idle(), new Pursue() } });
        long heard = -1, moved = -1; npcs.NoiseHeard += (_, _, _) => heard = sim.Tick;
        if (turns) sim.EnterTurnMode();
        Run(sim, 45 - 1 - guard.Id); // real time: its next look is in the coming tick
        npcs.Shout(caller, 30, hero, new(15, 1, 8)); // where it was seen a moment ago
        if (turns) sim.EndTurn();
        // The caller has no brain: its turns are the game's to end. A guard that has not reacted by the end of its turn does so on its next.
        for (int i = 0; i < 200 && moved < 0; i++) { if (turns && sim.ActiveAgent != guard) sim.EndTurn(); sim.Step(); if (guard.Moving) moved = sim.Tick; }
        o.WriteLine($"turns {turns}: heard at {heard}, set off at {moved}; reaction time 30 ticks");
        Assert.True(heard > 0 && moved > 0); Assert.True(moved > heard, "heard and acted in one tick");
    }

    // ---- routines ----
    [Fact] public void TwoCellsThatCannotBeGotAtDoNotKeepWorkCellsFromTheThird()
    {
        var (sim, npcs, g) = Flat(); var w = sim.World; ushort snow = w.Materials.Id("snow"), brick = w.Materials.Id("brick");
        Int3 a = new(8, 1, 5), b = new(10, 1, 5), c = new(20, 1, 5);
        foreach (var x in new[] { a, b, c }) w.SetFill(x, snow, 200);
        foreach (var x in new[] { a, b }) for (int y = 1; y <= 2; y++) { w.SetFace(new(x.X, y, x.Z), Axis.X, brick); w.SetFace(new(x.X + 1, y, x.Z), Axis.X, brick); w.SetFace(new(x.X, y, x.Z), Axis.Z, brick); w.SetFace(new(x.X, y, x.Z + 1), Axis.Z, brick); }
        npcs.Add(Put(sim, g, new(4, 1, 5)), new NpcArchetype { Behaviours = new Behaviour[] { new WorkCells { Cells = new[] { a, b, c } } } });
        Run(sim, 3600); o.WriteLine($"after a minute the third holds {w.GetFill(c).Amt} of 200, path searches {npcs.PathSearches}, digger at {sim.Agents[0].Cell}");
        Assert.True(Nav.IsStandable(w, c), "never got to the third cell");
    }
    [Fact] public void ControlForTheAboveWithOneCellThatCannotBeGotAt()
    {
        var (sim, npcs, g) = Flat(); var w = sim.World; ushort snow = w.Materials.Id("snow"), brick = w.Materials.Id("brick"); Int3 a = new(8, 1, 5), c = new(20, 1, 5);
        foreach (var x in new[] { a, c }) w.SetFill(x, snow, 200);
        for (int y = 1; y <= 2; y++) { w.SetFace(new(a.X, y, a.Z), Axis.X, brick); w.SetFace(new(a.X + 1, y, a.Z), Axis.X, brick); w.SetFace(new(a.X, y, a.Z), Axis.Z, brick); w.SetFace(new(a.X, y, a.Z + 1), Axis.Z, brick); }
        npcs.Add(Put(sim, g, new(4, 1, 5)), new NpcArchetype { Behaviours = new Behaviour[] { new WorkCells { Cells = new[] { a, c } } } });
        Run(sim, 3600); o.WriteLine($"path searches {npcs.PathSearches}"); Assert.True(Nav.IsStandable(w, c));
    }
    [Fact] public void AnAcknowledgementWithoutEndHolds()
    {
        var (sim, npcs, g) = Flat(); var hero = Put(sim, 0, new(6, 1, 5)); sim.Factions.Set(g, 0, Relation.Neutral); int n = 0; npcs.Acknowledged += (_, _) => n++;
        Run(sim, 10); var b = npcs.Add(Put(sim, g, new(3, 1, 5)), new NpcArchetype { Behaviours = new Behaviour[] { new Idle(), new Acknowledge { Who = hero, Seconds = double.PositiveInfinity } } });
        Run(sim, 20); Assert.IsType<Acknowledge>(b.Current); 
        for (int i = 0; i < 5; i++) { sim.Teleport(hero, new(30, 1, 30)); Run(sim, 20); sim.Teleport(hero, new(6, 1, 5)); Run(sim, 20); }
        o.WriteLine($"acknowledged {n} times, current {b.Current?.Name}"); Assert.Equal(1, n);
    }

    // ---- reset and handlers ----
    [Fact] public void ResetFromABehavioursConditionWorks()
    {
        var (sim, npcs, g) = Flat(); bool reset = false;
        npcs.Add(Put(sim, g, new(3, 1, 5)), new NpcArchetype { Behaviours = new Behaviour[] { new WorkCells { Cells = new[] { new Int3(5, 1, 5) }, Allowed = b => { if (!reset && b.Director.Clock > 30) { reset = true; b.Reset(); } return true; } }, new Idle() } });
        Run(sim, 60); Assert.True(reset);
    }
    [Fact] public void ResetFromAWaypointHandlerLeavesNothingOrdered()
    {
        var (sim, npcs, g) = Flat(); bool reset = false;
        var b = npcs.Add(Put(sim, g, new(3, 1, 5)), new NpcArchetype { ThinkInterval = 60, Behaviours = new Behaviour[] { new Patrol { Waypoints = new Waypoint[] { new(new(3, 1, 5)), new(new(9, 1, 5)) } } } });
        npcs.WaypointReached += (_, _) => { if (!reset) { reset = true; b.Reset(); } };
        for (int i = 0; i < 100 && !reset; i++) sim.Step();
        Run(sim, 5); o.WriteLine($"current {b.Current?.Name ?? "none"}, walking {b.Agent.Moving} to {b.Agent.Goal}");
        Assert.True(reset); Assert.Null(b.Current); Assert.False(b.Agent.Moving);
    }
    [Fact] public void AStimulusRaisedAgainByWhoNoticedItDoesNotGoRoundForEver()
    {
        var (sim, npcs, g) = Flat(); int c = sim.Factions.Define("civilians"); var quiet = new NpcArchetype { Behaviours = new Behaviour[] { new Investigate() } };
        npcs.Add(Put(sim, g, new(3, 1, 5)), quiet); npcs.Add(Put(sim, c, new(3, 1, 7)), quiet); int n = 0;
        // Whoever sees the body points it out to everybody else.
        npcs.StimulusNoticed += (who, cell, kind) => { if (++n < 1000) npcs.RaiseStimulus(cell, kind, 1, true, who); };
        npcs.RaiseStimulus(new(8, 1, 6), InterestKind.Oddity, 1, true); o.WriteLine($"noticed {n} times by 2 NPCs"); Assert.True(n <= 4);
    }
    [Fact] public void AnExpectationStatedInTheHandlerOfABrokenOneIsNotAskedForEverInOneLook()
    {
        var (sim, npcs, g) = Flat(); var b = npcs.Add(Put(sim, g, new(3, 1, 5)), new NpcArchetype { Behaviours = new Behaviour[] { new Idle() } }); int n = 0; long at = 0; int most = 0, now = 0;
        npcs.ExpectationBroken += (_, e) => { if (at != sim.Tick) (at, now) = (sim.Tick, 0); most = Math.Max(most, ++now); if (++n < 1000) b.Expect("x" + n, new(6, 1, 5), () => false); };
        b.Expect("x", new(6, 1, 5), () => false); Run(sim, 12); o.WriteLine($"most in one tick {most}"); Assert.True(most < 5);
    }

    // ---- files ----
    [Fact] public void AFileWithoutNpcsGivesTheSameStateWhateverRanBefore()
    {
        byte[] file; { var w = new World(MaterialTable.CreateDefault(), Defs()); w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), w.Materials.Id("stone")); var s = new Simulation(w); s.Spawn("p", new(2, 1, 2)); file = Saved(w); }
        byte[] After(bool turns) { var (sim, npcs, g) = Flat(); npcs.Add(Put(sim, g, new(3, 1, 5)), new NpcArchetype { Behaviours = new Behaviour[] { new Wander { Centre = new(3, 1, 5) } } }); if (turns) sim.EnterTurnMode(); Run(sim, 100); Load(sim.World, file); return Raw(sim.World); }
        Assert.Equal(After(false), After(true));
    }
    [Fact] public void AGaitDoesNotOutliveALoadedFileWithoutOne()
    {
        var (sim, npcs, g) = Flat(); var a = Put(sim, 0, new(3, 1, 5)); var before = Saved(sim.World); npcs.SetGait(a, Gait.Run); Load(sim.World, before);
        Assert.Equal(Gait.Walk, npcs.GaitOf(sim.Agents[0])); Assert.Equal(3.2f, sim.Agents[0].Speed); Assert.Equal(LoadFixTests.Unzip(before), Raw(sim.World));
    }
    [Fact] public void LoadingACheckpointWhenCaughtCarriesOnAsAFreshLoad()
    {
        var kind = new NpcArchetype { Name = "k", Behaviours = new Behaviour[] { new Idle(), new Pursue() } };
        var (sim, npcs, g) = Flat(); Put(sim, 0, new(9, 1, 5)); npcs.Add(Put(sim, g, new(3, 1, 5)), kind); Run(sim, 20); var file = Saved(sim.World); int caught = 0;
        npcs.Caught += (_, _) => { if (++caught < 3) Load(sim.World, file); }; Run(sim, 2000); Assert.True(caught >= 3); MustLoad(Saved(sim.World), kind);
    }
    [Fact] public void HugeLoudnessIsCheapEnough()
    {
        var (sim, npcs, g) = Flat(); npcs.Add(Put(sim, g, new(3, 1, 5)), new NpcArchetype { Behaviours = new Behaviour[] { new Investigate() } });
        var c = System.Diagnostics.Stopwatch.StartNew(); npcs.RaiseStimulus(new(35, 1, 35), InterestKind.Oddity, 1e300, false); sim.EmitNoise(new Vec3d(35.5, 1, 35.5), 1e300); sim.Step(); o.WriteLine($"{c.ElapsedMilliseconds} ms");
    }
}
