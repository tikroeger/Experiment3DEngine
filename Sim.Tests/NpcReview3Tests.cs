using Sim; using Sim.Ai; using Xunit.Abstractions;
using static Sim.Tests.EntityTestWorld;
namespace Sim.Tests;
/// <summary>Third review of the NPC round: defects in or next to the fixes of the second.</summary>
public class NpcReview3Tests(ITestOutputHelper o)
{
    const double East = Math.PI / 2;
    void Say(string s) => o.WriteLine(s);
    static byte[] Saved(World w) => LoadFixTests.Saved(w);
    static void Load(World w, byte[] f) => LoadFixTests.Load(w, f);
    static (Simulation Sim, NpcDirector Npcs, int Guards) Flat(int size = 40, Action<Simulation>? first = null)
    {
        var w = new World(MaterialTable.CreateDefault(), Defs()); w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        var sim = new Simulation(w); first?.Invoke(sim); var npcs = sim.EnableNpcs(7);
        int g = sim.Factions.Define("guards"); sim.Factions.Set(g, 0, Relation.Hostile); return (sim, npcs, g);
    }
    static Agent Put(Simulation sim, int team, Int3 at, double facing = East) { var a = sim.Spawn("a" + sim.Agents.Count, at); a.Team = team; a.Facing = facing; return a; }
    static void Run(Simulation sim, int ticks) { for (int i = 0; i < ticks; i++) sim.Step(); }
    sealed class Do : Behaviour
    {
        public Do() { Priority = 10; }
        public Action<NpcBrain> What { get; init; } = _ => { }; public Func<NpcBrain, double> Want { get; init; } = _ => 10;
        public Action<NpcBrain>? OnEnter { get; init; } public Action<NpcBrain>? OnExit { get; init; } public Action<NpcBrain>? Moved { get; init; }
        public override double Score(NpcBrain b) => Want(b); public override void Update(NpcBrain b, double dt) => What(b);
        public override void Enter(NpcBrain b) => OnEnter?.Invoke(b); public override void Exit(NpcBrain b) => OnExit?.Invoke(b); public override void Relocated(NpcBrain b) => Moved?.Invoke(b);
    }

    // ---- 1. turn-based saves from the turn events ----
    [Theory] [InlineData("round started")] [InlineData("turn ended")] [InlineData("turn started")] [InlineData("turn started, told before the director")]
    public void AGameSavedInATurnEventGoesOnAfterLoading(string when)
    {
        var kind = new NpcArchetype { Name = "k", Behaviours = new Behaviour[] { new Patrol { Waypoints = new Waypoint[] { new(new(3, 1, 5)), new(new(12, 1, 5)) } } } };
        Simulation sim = null!; byte[]? file = null; bool arm = false; string at = "";
        void Save(string e) { if (e != when || !arm || file != null) return; if (when != "round started" && sim.ActiveAgent is not { Id: 1 }) return; file = Saved(sim.World); at = $"round {sim.Round} active {sim.ActiveAgent?.Id}"; }
        var (s, npcs, g) = Flat(first: x => x.TurnStarted += _ => Save("turn started, told before the director")); sim = s;
        Put(sim, 0, new(30, 1, 30)); npcs.Add(Put(sim, g, new(3, 1, 5)), kind); sim.Agents[1].Initiative = 5; npcs.Add(Put(sim, g, new(3, 1, 9)), kind);
        sim.RoundStarted += _ => Save("round started"); sim.TurnEnded += _ => Save("turn ended"); sim.TurnStarted += _ => Save("turn started");
        sim.EnterTurnMode();
        for (int i = 0; i < 3000 && file == null; i++) { if (sim.Round >= 3) arm = true; if (sim.ActiveAgent is { Id: 0 }) sim.EndTurn(); sim.Step(); }
        Assert.NotNull(file);
        int Turns(byte[] f) { var (b, nb, _) = Flat(); nb.Register(kind); Load(b.World, f); int n = 0; b.TurnStarted += _ => n++; for (int i = 0; i < 6000; i++) { if (b.ActiveAgent is { Id: 0 }) b.EndTurn(); b.Step(); } return n; }
        int turns = Turns(file!); Say($"{when} ({at}): {turns} turns started in 6000 ticks after loading");
        Assert.True(turns > 3, "the loaded game waits for ever on an NPC's turn");
    }

    // ---- 2. Exit ----
    [Fact] public void ResetInExitEnds()
    {
        int exits = 0; var (sim, npcs, g) = Flat();
        npcs.Add(Put(sim, g, new(3, 1, 5)), new NpcArchetype { ThinkInterval = 1, Behaviours = new Behaviour[] { new Do { Want = b => b.Director.Clock < 30 ? 10 : 0, OnExit = b => { if (++exits < 2000) b.Reset(); } }, new Idle() } });
        Run(sim, 40); Say($"Exit called {exits} times"); Assert.True(exits < 10);
    }
    [Fact] public void ABehaviourThatHandsOverInExitIsLeftInTheEnd()
    {
        int exits = 0; var (sim, npcs, g) = Flat();
        var b = npcs.Add(Put(sim, g, new(3, 1, 5)), new NpcArchetype { ThinkInterval = 1, Behaviours = new Behaviour[] { new Do { Want = b => b.Director.Clock < 30 ? 10 : 0, OnExit = b => { exits++; b.Control = BrainControl.External; } }, new Idle() } });
        for (int i = 0; i < 400; i++) { sim.Step(); if (i % 50 == 49) b.Control = BrainControl.Ai; } // the scene is over: back to its brain
        Say($"Exit called {exits} times, current {b.Current?.Name}, control {b.Control}"); Assert.IsType<Idle>(b.Current);
    }
    [Fact] public void ResetWhoseExitLoadsAFileLeavesTheLoadedGameAlone()
    {
        var (sim, npcs, g) = Flat(); byte[]? file = null; bool did = false;
        var kind = new NpcArchetype { Name = "k", ThinkInterval = 1, Behaviours = new Behaviour[] { new Do { UseGait = Gait.Run, What = b => b.MoveTo(new(30, 1, 5)), OnExit = b => { if (file != null && !did) { did = true; Load(b.World, file); } } } } };
        var brain = npcs.Add(Put(sim, g, new(3, 1, 5)), kind); Run(sim, 40); file = Saved(sim.World); Run(sim, 20);
        brain.Reset(); bool same = LoadFixTests.Unzip(file).SequenceEqual(LoadFixTests.Unzip(Saved(sim.World)));
        Say($"same as the file {same}, moving {sim.Agents[0].Moving}, goal {sim.Agents[0].Goal}, gait {npcs.GaitOf(sim.Agents[0])}"); Assert.True(did); Assert.True(same);
    }

    // ---- 3. Relocated ----
    [Theory] [InlineData("reset")] [InlineData("remove")] public void ResetFromRelocatedWorks(string what)
    {
        var (sim, npcs, g) = Flat(); int n = 0; var a = Put(sim, g, new(3, 1, 5));
        npcs.Add(a, new NpcArchetype { Behaviours = new Behaviour[] { new Do { Moved = b => { n++; if (what == "reset") b.Reset(); else b.Director.Remove(b.Agent); } }, new Idle() } });
        Run(sim, 10); sim.Teleport(a, new(20, 1, 20)); var e = Record.Exception(() => Run(sim, 3)); Say($"{what}: called {n}, {e?.GetType().Name} {e?.Message}"); Assert.Null(e); Assert.Equal(1, n);
    }

    // ---- 4. work cells ----
    static void Box(World w, Int3 x) { ushort brick = w.Materials.Id("brick"); for (int y = 1; y <= 2; y++) { w.SetFace(new(x.X, y, x.Z), Axis.X, brick); w.SetFace(new(x.X + 1, y, x.Z), Axis.X, brick); w.SetFace(new(x.X, y, x.Z), Axis.Z, brick); w.SetFace(new(x.X, y, x.Z + 1), Axis.Z, brick); } }
    [Theory] [InlineData(3, 6, 1)] [InlineData(16, 6, 1)] [InlineData(17, 6, 1)] [InlineData(25, 6, 1)] [InlineData(3, 60, 1)] [InlineData(5, 30, 1)] [InlineData(8, 6, 40)] [InlineData(12, 6, 30)]
    public void AWorkerGetsToTheCellBehindManyThatCannotBeGotAt(int walled, int think, int workers)
    {
        var (sim, npcs, g) = Flat(60); var w = sim.World; ushort snow = w.Materials.Id("snow"); var cells = new List<Int3>();
        for (int i = 0; i < walled; i++) { var c = new Int3(6 + 2 * (i % 5), 1, 4 + 2 * (i / 5)); cells.Add(c); w.SetFill(c, snow, 200); Box(w, c); }
        var far = new Int3(40, 1, 5); cells.Add(far); w.SetFill(far, snow, 200);
        for (int i = 0; i < workers; i++) npcs.Add(Put(sim, g, new(2, 1, 4 + i)), new NpcArchetype { ThinkInterval = think, Behaviours = new Behaviour[] { new WorkCells { Cells = cells.ToArray() } } });
        int done = -1; for (int i = 0; i < 7200 && done < 0; i++) { sim.Step(); if (Nav.IsStandable(w, far)) done = i; }
        Say($"{walled} walled in, think every {think}, {workers} workers: far cell clear after {done} ticks (-1: never in 2 minutes), {npcs.PathSearches} searches"); Assert.True(done >= 0);
    }

    // ---- 5. Interact ----
    [Fact] public void AJobDoneAndNotAskedAboutIsNotReportedDoneForTheNextRequest()
    {
        var (sim, npcs, g) = Flat(); var door = sim.Entities.SpawnOnFace("door", new(6, 1, 5), Axis.X)!; var log = new List<string>();
        npcs.Add(Put(sim, g, new(5, 1, 5)), new NpcArchetype { Behaviours = new Behaviour[] { new Do { What = b => { if (door.IsOpen) return; var s = b.Interact(door, VerbNames.Open); log.Add($"{s}{(door.IsOpen ? "" : " (shut)")}"); } } } });
        Run(sim, 120); Assert.True(door.IsOpen); int before = log.Count; door.Set(StateKeys.Open, false); Run(sim, 30);
        Say($"before {string.Join(",", log.Take(before).Distinct())}; after somebody shut it: {string.Join(",", log.Skip(before).Take(4))}"); Assert.NotEqual("Done (shut)", log[before]);
    }
    [Theory] [InlineData(false)] [InlineData(true)] public void AGameSavedWhenAVerbIsDoneDoesNotDoItAgain(bool subscribedFirst)
    {
        int prayed = 0; byte[]? file = null; Simulation sim = null!; void On() { prayed++; file ??= Saved(sim.World); }
        NpcArchetype Kind() { return new() { Name = "k", Behaviours = new Behaviour[] { new Praying() } }; }
        var (s, npcs, g) = Flat(first: x => { sim = x; if (subscribedFirst) x.Interacted += (_, _, _) => On(); }); if (!subscribedFirst) sim.Interacted += (_, _, _) => On();
        sim.Entities.Spawn("altar", new(6, 1, 5)); npcs.Add(Put(sim, g, new(3, 1, 5)), Kind()); Run(sim, 900); int unbroken = prayed;
        var (b, nb, _) = Flat(); nb.Register(Kind()); int again = 0; b.Interacted += (_, _, _) => again++; Load(b.World, file!); Run(b, 900);
        Say($"game listens first {subscribedFirst}: unbroken {unbroken} times; loaded from the save in the handler {again} more"); Assert.Equal(1, unbroken); Assert.Equal(0, again);
    }
    sealed class Praying : Behaviour { private bool _done; public override double Score(NpcBrain b) => 10; public override void Update(NpcBrain b, double dt) { if (!_done && b.Interact(b.World.Entities.All.First(), "pray") == WorkStatus.Done) _done = true; } }

    // ---- 6. smaller ----
    [Fact] public void AddWithBadParametersKeepsTheOldBrain()
    {
        var (sim, npcs, g) = Flat(); var a = Put(sim, g, new(3, 1, 5)); var k = new NpcArchetype { Behaviours = new Behaviour[] { new Idle() } }; npcs.Add(a, k);
        Assert.Throws<ArgumentOutOfRangeException>(() => npcs.Add(a, k, new NpcParameters { Radius = -1 })); Say($"brain after the refused Add: {(npcs.BrainOf(a) == null ? "none" : "kept")}"); Assert.NotNull(npcs.BrainOf(a));
    }
    [Fact] public void AnNpcTakenOverOrResetWhenItHearsSomethingTakesNoInterest()
    {
        var res = new List<string>();
        foreach (string how in new[] { "External", "reset", "removed" })
        {
            var (sim, npcs, g) = Flat(); var a = Put(sim, g, new(3, 1, 5)); var b = npcs.Add(a, new NpcArchetype { Behaviours = new Behaviour[] { new Idle() } }); int alerts = 0; npcs.AlertChanged += (_, _, _) => alerts++;
            npcs.NoiseHeard += (_, _, _) => { if (how == "External") b.Control = BrainControl.External; else if (how == "reset") b.Reset(); else npcs.Remove(a); };
            sim.EmitNoise(new Vec3d(6, 1.5, 5), 12); Run(sim, 2); res.Add($"{how}: interest {(b.Interest == null ? "none" : "set")}, alert {b.Alert}, alert events {alerts}");
        }
        Say(string.Join("; ", res)); Assert.DoesNotContain(res, r => r.Contains("interest set"));
    }
    [Fact] public void ALeaderOfAnotherSimulationIsRefusedOrLoads()
    {
        var (sim, npcs, g) = Flat(); var a = Put(sim, g, new(3, 1, 5)); var k = new NpcArchetype { Name = "k", Behaviours = new Behaviour[] { new Follow(), new Idle() } }; Agent stranger = new() { Id = -3, Name = "x" };
        string r; try { npcs.Add(a, k, new NpcParameters { Leader = stranger }); Run(sim, 3); var f = Saved(sim.World); var (s2, n2, _) = Flat(); n2.Register(k); Load(s2.World, f); r = "loads"; } catch (ArgumentException e) { r = "refused where set: " + e.GetType().Name; } catch (InvalidDataException e) { r = "UNLOADABLE " + e.Message; }
        Say(r); Assert.DoesNotContain("UNLOADABLE", r);
    }
    [Fact] public void AStimulusRaisedInTheGameLoadedByAHandlerIsNotLost()
    {
        var (sim, npcs, g) = Flat(); var k = new NpcArchetype { Name = "k", Behaviours = new Behaviour[] { new Idle() } }; npcs.Add(Put(sim, g, new(3, 1, 5)), k); Run(sim, 5); var file = Saved(sim.World); bool did = false;
        npcs.StimulusNoticed += (_, _, _) => { if (did) return; did = true; Load(sim.World, file); npcs.RaiseStimulus(new(9, 1, 5), InterestKind.Noise, 1, true); };
        npcs.RaiseStimulus(new(8, 1, 6), InterestKind.Oddity, 1, true); var i = npcs.Brains[0].Interest; Say($"interest in the loaded game: {i}"); Assert.NotNull(i);
    }
    [Fact] public void FollowingALeaderFarAway()
    {
        var (sim, npcs, g) = Flat(); var l = Put(sim, g, new(3, 1, 9)); npcs.Add(Put(sim, g, new(3, 1, 5)), new NpcArchetype { Behaviours = new Behaviour[] { new Follow { Leader = l } } }); Run(sim, 5);
        sim.Teleport(l, new(unchecked(3 - int.MinValue), 1, 5)); var e = Record.Exception(() => Run(sim, 60)); Say($"{e?.GetType().Name} {e?.StackTrace?.Split('\n').FirstOrDefault(x => x.Contains("Sim/"))}"); Assert.Null(e);
    }
    [Fact] public void EndlessFootstepsWithACrowdAreCheap()
    {
        foreach (double loud in new[] { 5, double.PositiveInfinity })
        {
            var (sim, npcs, g) = Flat(120); var hero = Put(sim, 0, new(100, 1, 100)); for (int i = 0; i < 12; i++) npcs.Add(Put(sim, g, new(3 + 3 * i, 1, 5), Math.PI), new NpcArchetype { Behaviours = new Behaviour[] { new Idle() } });
            hero.FootstepLoudness = loud; sim.OrderMove(hero, new(20, 1, 100)); Run(sim, 30); var c = System.Diagnostics.Stopwatch.StartNew(); double worst = 0; for (int i = 0; i < 120; i++) { var d = System.Diagnostics.Stopwatch.StartNew(); sim.Step(); worst = Math.Max(worst, d.Elapsed.TotalMilliseconds); }
            Say($"loudness {loud}: {c.Elapsed.TotalMilliseconds / 120:F2} ms a tick, worst {worst:F1}, sound searches {npcs.SoundSearches}");
        }
    }

    // ---- (b) ----
    [Fact] public void AGuardTakenOverWhenItSpotsSomebodyDoesNotShout()
    {
        var (sim, npcs, g) = Flat(); Put(sim, 0, new(8, 1, 5)); var a = Put(sim, g, new(3, 1, 5)); npcs.Add(a, new NpcArchetype { ShoutLoudness = 20, Behaviours = new Behaviour[] { new Idle() } }); int shouts = 0, after = 0; bool taken = false;
        sim.NoiseEmitted += n => { if (n.Kind == NoiseKind.Alarm) { shouts++; if (taken) after++; } }; npcs.TargetSpotted += (x, _) => { taken = true; npcs.BrainOf(x)!.Control = BrainControl.External; }; Run(sim, 200); Say($"taken {taken}, shouts after being taken over {after}"); Assert.Equal(0, after);
    }
    [Fact] public void AStimulusAtThePlaceOfAnOldOneIsNoticedAgain()
    {
        var (sim, npcs, g) = Flat(); npcs.Add(Put(sim, g, new(3, 1, 5)), new NpcArchetype { Behaviours = new Behaviour[] { new Idle() } }); int n = 0; npcs.StimulusNoticed += (_, _, _) => n++;
        for (int i = 0; i < 3; i++) { npcs.RaiseStimulus(new(8, 1, 6), InterestKind.Oddity, 1, true); Run(sim, 3600); } Say($"an NPC without Investigate notices 3 stimuli a minute apart at one place {n} times"); Assert.Equal(3, n);
    }
    [Fact] public void ATurnWithAPassingNpcAndAFileFromAnEarlierDraftOfTheBranch()
    {
        var (sim, npcs, g) = Flat(); npcs.Add(Put(sim, g, new(3, 1, 5)), new NpcArchetype { Name = "k", Behaviours = new Behaviour[] { new Idle() } }); Run(sim, 5);
        var blocks = sim.World.CollectState(); int at = blocks.FindIndex(b => b.Key == "npcs"); var bytes = (byte[])blocks[at].Bytes.Clone(); int f; using (var ms = new MemoryStream()) { using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true)) sim.Factions.Capture().Write(w); f = (int)ms.Length; }
        int turn = f + 4 + 4 + 4 + 2 + 8 + 8 + 8 + 8 + 1; BitConverter.GetBytes(-1).CopyTo(bytes, turn); BitConverter.GetBytes(0).CopyTo(bytes, turn + 4); blocks[at] = ("npcs", 3, bytes);
        var e = Record.Exception(() => sim.World.PrepareState(blocks)); Say($"block 3 as the first draft wrote its turn numbers: {e?.Message}"); Assert.IsType<InvalidDataException>(e);
    }
}
