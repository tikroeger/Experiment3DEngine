using Sim; using Sim.Ai; using Xunit.Abstractions;
using static Sim.Tests.EntityTestWorld;
namespace Sim.Tests;
/// <summary>Follow-up to the NPC round: defects found in the fixes of its third review.</summary>
public class NpcFollowupTests(ITestOutputHelper o)
{
    void Say(string s) => o.WriteLine(s);
    static byte[] Saved(World w) => LoadFixTests.Saved(w); static void Load(World w, byte[] f) => LoadFixTests.Load(w, f);
    static (Simulation Sim, NpcDirector Npcs, int Guards) Flat(int size = 40) { var w = new World(MaterialTable.CreateDefault(), Defs()); w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone")); var sim = new Simulation(w); var npcs = sim.EnableNpcs(7); int g = sim.Factions.Define("guards"); sim.Factions.Set(g, 0, Relation.Hostile); return (sim, npcs, g); }
    static Agent Put(Simulation sim, int team, Int3 at, double facing = Math.PI / 2) { var a = sim.Spawn("a" + sim.Agents.Count, at); a.Team = team; a.Facing = facing; return a; }
    static void Run(Simulation sim, int ticks) { for (int i = 0; i < ticks; i++) sim.Step(); }

    // a game's behaviours and the new check of their state
    sealed class SavesNothing : Behaviour { private int _n; public override double Score(NpcBrain b) => 5; public override void Update(NpcBrain b, double dt) => _n++; protected internal override void SaveState(BinaryWriter w) { } }
    sealed class SavesMore : Behaviour { private int _n; public override double Score(NpcBrain b) => 5; public override void Update(NpcBrain b, double dt) => _n++; protected internal override void SaveState(BinaryWriter w) { base.SaveState(w); w.Write(_n); } }
    sealed class Generic<T> : Behaviour { private int _n; public override double Score(NpcBrain b) => 5; public override void Update(NpcBrain b, double dt) => _n++; }
    sealed class Plain : Behaviour { private int _n; private string? _s = "x"; private Int3? _c; public override double Score(NpcBrain b) => 5; public override void Update(NpcBrain b, double dt) { _n++; _c = _n % 2 == 0 ? null : new(1, 1, 1); } }
    [Theory] [InlineData("plain")] [InlineData("saves nothing")] [InlineData("saves more")] [InlineData("generic")] [InlineData("generic of its own")]
    public void ASaveWithAGamesOwnBehaviourLoads(string what)
    {
        Behaviour B() => what switch { "plain" => new Plain(), "saves nothing" => new SavesNothing(), "saves more" => new SavesMore(), "generic" => new Generic<int>(), _ => new Generic<Plain>() };
        var (sim, npcs, g) = Flat(); npcs.Add(Put(sim, g, new(3, 1, 5)), new NpcArchetype { Name = "k", Behaviours = new[] { B() } }); Run(sim, 20); var f = Saved(sim.World);
        var (s2, n2, _) = Flat(); n2.Register(new NpcArchetype { Name = "k", Behaviours = new[] { B() } }); var e = Record.Exception(() => { Load(s2.World, f); Run(s2, 20); }); Say($"{what}: {(e == null ? "loads" : e.GetType().Name + " " + e.Message + " / " + e.InnerException?.Message)}"); Assert.Null(e);
    }

    // a behaviour that does not ask at every think
    sealed class Now : Behaviour { public Action<NpcBrain> What { get; init; } = _ => { }; public override double Score(NpcBrain b) => 5; public override void Update(NpcBrain b, double dt) => What(b); }
    // Asked at every think the verb is done once. A behaviour that asks only at every fifth has given the job up in between
    // (see NpcBrain.Interact): the "done" it did not ask for is dropped and the verb is carried out again.
    [Theory] [InlineData(1, 1)] [InlineData(5, 2)] public void AJobIsDoneOnceForABehaviourThatAsksAtEveryThink(int every, int times)
    {
        var (sim, npcs, g) = Flat(); var altar = sim.Entities.Spawn("altar", new(6, 1, 5))!; int prayed = 0, n = 0; bool done = false; sim.Interacted += (_, _, _) => prayed++;
        npcs.Add(Put(sim, g, new(3, 1, 5)), new NpcArchetype { Behaviours = new Behaviour[] { new Now { What = b => { if (done || n++ % every != 0) return; done = b.Interact(altar, "pray") == WorkStatus.Done; } } } });
        Run(sim, 1800); Say($"asked every {every} thinks: prayed {prayed} times, told done {done}"); Assert.Equal(times, prayed); Assert.True(done);
    }

    // interests
    // (A noise carries no further than SoundSettings.MaxRadius, so the way is made long by walking slowly.)
    [Theory] [InlineData(30, 20, 3.2f)] [InlineData(5, 20, 1f)] [InlineData(0, 20, 1f)] [InlineData(1, 20, 1f)] [InlineData(30, 90, 0.5f)]
    public void AGuardGetsToTheNoiseHoweverShortItsMemory(double memory, double giveUp, float speed)
    {
        var (sim, npcs, g) = Flat(60); var a = Put(sim, g, new(3, 1, 5)); a.Speed = speed; string ch = "";
        npcs.BehaviourChanged += (_, x, y) => ch += $"{sim.Tick}:{x?.Name}>{y?.Name} ";
        npcs.Add(a, new NpcArchetype { Senses = new SenseConfig { MemorySeconds = memory }, Behaviours = new Behaviour[] { new Idle { Post = new(3, 1, 5) }, new Investigate { GiveUpSeconds = giveUp } } });
        sim.Step(); sim.EmitNoise(new Vec3d(20.5, 1.5, 5.5), 40); int far = 0; for (int i = 0; i < 7200; i++) { sim.Step(); far = Math.Max(far, a.Cell.X); }
        Say($"MemorySeconds {memory}, GiveUpSeconds {giveUp}, speed {speed}: got to x {far} of 20; {ch}"); Assert.Equal(20, far); Assert.Equal(new Int3(3, 1, 5), a.Cell);
    }
    [Fact] public void TwoNpcsCallingEachOther()
    {
        var (sim, npcs, g) = Flat(); int c = sim.Factions.Define("c"); var k = new NpcArchetype { Behaviours = new Behaviour[] { new Idle(), new Investigate() } }; npcs.Add(Put(sim, g, new(3, 1, 5)), k); npcs.Add(Put(sim, c, new(3, 1, 8)), k); int n = 0;
        npcs.StimulusNoticed += (w, cell, kind) => { n++; npcs.RaiseStimulus(cell, kind, 1, true, w); }; npcs.AlertChanged += (w, _, now) => { if (now == AlertLevel.Suspicious) npcs.RaiseStimulus(new(8, 1, 6), InterestKind.Oddity, 30, false, w); }; npcs.BehaviourChanged += (w, _, now) => { if (now is Investigate) npcs.RaiseStimulus(new(8, 1, 6), InterestKind.Oddity, 30, false, w); };
        npcs.RaiseStimulus(new(8, 1, 6), InterestKind.Oddity, 1, true); int first = n; Run(sim, 3600); int minute = n; Run(sim, 3600); Say($"noticed {first} at once, {minute} in a minute, {n - minute} in the second; still {npcs.Brains[0].Current?.Name}"); 
    }

    // a noise waiting when the round starts, saved from RoundStarted
    [Fact] public void ANoiseWaitingAtTheStartOfARoundIsHeardAsInTheUnbrokenGame()
    {
        var kind = new NpcArchetype { Name = "k", Behaviours = new Behaviour[] { new Idle(), new Investigate() } }; var (a, na, g) = Flat(); var hero = Put(a, 0, new(30, 1, 30)); var npc = Put(a, g, new(3, 1, 5)); npc.Initiative = 5; na.Add(npc, kind); byte[]? f = null; bool arm = false; a.RoundStarted += _ => { if (arm) f ??= Saved(a.World); }; a.EnterTurnMode();
        for (int i = 0; i < 20; i++) a.Step(); Assert.Same(hero, a.ActiveAgent); a.EmitNoise(new Vec3d(8.5, 1.5, 5.5), 15); arm = true; a.EndTurn(); Assert.NotNull(f);
        var (b, nb, _) = Flat(); nb.Register(kind); Load(b.World, f!); int[] at = { -1, -1 }; for (int i = 0; i < 300; i++) { int j = 0; foreach (var s in new[] { a, b }) { s.Step(); if (at[j] < 0 && s.Agents[1].Moving) at[j] = i; j++; } }
        Say($"the guard sets off: unbroken in step {at[0]}, loaded in step {at[1]} (-1: not on that turn), loaded game's turn now of {b.ActiveAgent?.Id}"); Assert.Equal(at[0], at[1]);
    }

    // handlers first
    [Fact] public void TheDirectorHearsFirstInEverySimulationAlsoWhenAHandlerThrows()
    {
        for (int k = 0; k < 3; k++)
        {
            var w = new World(MaterialTable.CreateDefault(), Defs()); w.SetSolidBox(new(0, 0, 0), new(39, 0, 39), w.Materials.Id("stone")); var sim = new Simulation(w); bool boom = true; int calls = 0;
            sim.Interacted += (_, _, _) => { calls++; if (boom) { boom = false; throw new InvalidOperationException("game"); } }; var npcs = sim.EnableNpcs(7); npcs = sim.EnableNpcs(8); int g = sim.Factions.Define("guards"); var altar = sim.Entities.Spawn("altar", new(6, 1, 5))!; int done = 0;
            npcs.Add(Put(sim, g, new(3, 1, 5)), new NpcArchetype { Name = "k", Behaviours = new Behaviour[] { new Now { What = b => { if (done == 0 && b.Interact(altar, "pray") == WorkStatus.Done) done++; } } } });
            int threw = 0; for (int i = 0; i < 900; i++) try { sim.Step(); } catch (InvalidOperationException) { threw++; } Say($"simulation {k}: threw {threw}, handler called {calls}, done {done}"); Assert.Equal((1, 1, 1), (threw, calls, done));
        }
    }

    // Exit
    [Fact] public void ReadsAndSavesInsideExit()
    {
        byte[]? f = null; bool running = true; string changes = ""; NpcArchetype Kind(bool act) => new() { Name = "k", ThinkInterval = 1, Behaviours = new Behaviour[] { new Leaving { UseGait = Gait.Run, Act = act ? (b, me) => { running = b.IsRunning(me); f = Saved(b.World); } : null }, new Patrol { Waypoints = new Waypoint[] { new(new(3, 1, 20)), new(new(9, 1, 20)) } } } };
        var (a, na, g) = Flat(); na.Add(Put(a, g, new(3, 1, 5)), Kind(true)); na.BehaviourChanged += (_, x, y) => changes += $"{x?.Name}>{y?.Name} "; for (int i = 0; i < 200 && f == null; i++) a.Step(); Assert.NotNull(f);
        var (b, nb, _) = Flat(); nb.Register(Kind(false)); Load(b.World, f!); bool same = LoadFixTests.Unzip(f!).SequenceEqual(LoadFixTests.Unzip(Saved(b.World))); Run(b, 5); Run(a, 4); Say($"running inside Exit {running}; changes {changes}; loaded: same bytes {same}, {nb.Brains[0].Current?.Name}, gait {nb.GaitOf(b.Agents[0])}, goal {b.Agents[0].Goal}"); Assert.True(same); Assert.Equal(Gait.Walk, nb.GaitOf(b.Agents[0])); Assert.IsType<Patrol>(nb.Brains[0].Current);
    }
    sealed class Leaving : Behaviour { public Action<NpcBrain, Behaviour>? Act { get; init; } public override double Score(NpcBrain b) => b.Director.Clock < 30 ? 10 : 0; public override void Update(NpcBrain b, double dt) => b.MoveTo(new(30, 1, 5)); public override void Exit(NpcBrain b) => Act?.Invoke(b, this); }
    [Fact] public void AResetInsideExitIsReported()
    {
        var (sim, npcs, g) = Flat(); string changes = ""; npcs.Add(Put(sim, g, new(3, 1, 5)), new NpcArchetype { Name = "k", ThinkInterval = 1, Behaviours = new Behaviour[] { new Leaving { Act = (b, _) => b.Reset() }, new Idle() } }); npcs.BehaviourChanged += (_, x, y) => changes += $"{x?.Name ?? "-"}>{y?.Name ?? "-"} "; Run(sim, 60); Say(changes); Assert.Contains("Leaving>", changes);
    }
    [Fact] public void AnNpcHandedBackWithNothingToDoWalksAgain()
    {
        var (sim, npcs, g) = Flat(); var b = npcs.Add(Put(sim, g, new(3, 1, 5)), new NpcArchetype { Name = "k", ThinkInterval = 1, Behaviours = new Behaviour[] { new Leaving { UseGait = Gait.Run, Act = (b, _) => b.Control = BrainControl.External } } }); Run(sim, 60); b.Control = BrainControl.Ai; Run(sim, 60); Say($"gait {b.Gait}, moving {b.Agent.Moving}, goal {b.Agent.Goal}, current {b.Current?.Name ?? "none"}"); Assert.Equal(Gait.Walk, b.Gait);
    }

    // work cells
    [Theory] [InlineData(false)] [InlineData(true)] public void AYardBehindAFenceAndCellsOutside(bool open)
    {
        // 10 x 10 cells fenced in, 60 of them with snow; 12 cells of snow beyond. Later the fence gets a gate.
        var (sim, npcs, g) = Flat(60); var w = sim.World; ushort snow = w.Materials.Id("snow"), brick = w.Materials.Id("brick"); var cells = new List<Int3>();
        for (int i = 0; i < 10; i++) for (int y = 1; y <= 3; y++) { w.SetFace(new(10, y, 5 + i), Axis.X, brick); w.SetFace(new(20, y, 5 + i), Axis.X, brick); w.SetFace(new(10 + i, y, 5), Axis.Z, brick); w.SetFace(new(10 + i, y, 15), Axis.Z, brick); }
        for (int i = 0; i < 60; i++) cells.Add(new(10 + i % 10, 1, 5 + i / 10)); var outside = Enumerable.Range(0, 12).Select(i => new Int3(24 + 2 * (i % 6), 1, 6 + 4 * (i / 6))).ToArray(); cells.AddRange(outside); foreach (var c in cells) w.SetFill(c, snow, 200);
        for (int i = 0; i < 4; i++) npcs.Add(Put(sim, g, new(7, 1, 5 + 2 * i)), new NpcArchetype { Behaviours = new Behaviour[] { new WorkCells { Cells = cells.ToArray() } } });
        int done = -1, inside = -1; double worst = 0; var sw = new System.Diagnostics.Stopwatch(); var all = System.Diagnostics.Stopwatch.StartNew(); int t = 0;
        for (; t < 30000; t++) { sw.Restart(); sim.Step(); worst = Math.Max(worst, sw.Elapsed.TotalMilliseconds); if (done < 0 && outside.All(c => Nav.IsStandable(w, c))) { done = t; if (!open) break; for (int y = 1; y <= 2; y++) w.SetFace(new(10, y, 12), Axis.X, 0); } if (done >= 0 && inside < 0 && cells.All(c => Nav.IsStandable(w, c))) { inside = t; break; } }
        Say($"left {cells.Count(c => !Nav.IsStandable(w, c))}: {string.Join(' ', cells.Where(c => !Nav.IsStandable(w, c)).Take(12).Select(c => $"{c.X},{c.Z}:{w.GetFill(c).Amt}"))}; agents {string.Join(' ', sim.Agents.Select(a => $"{a.Cell.X},{a.Cell.Z}"))}; targets {string.Join(' ', npcs.Brains.Select(b => b.WorkTarget is { } c ? $"{c.X},{c.Y},{c.Z}" : "-"))}"); Say($"outside clear after {done}, yard clear after the gate {inside}, {t} ticks run, {npcs.PathSearches} searches, {all.Elapsed.TotalMilliseconds / Math.Max(1, t):F2} ms a tick (debug), worst {worst:F0}"); Assert.True(done >= 0 && (!open || inside >= 0));
    }

    // deep snow: with two or four workers the field was never cleared, because all they could throw onto was each other's work
    [Theory] [InlineData(1, 90)] [InlineData(2, 140)] [InlineData(4, 140)] [InlineData(1, 200)] [InlineData(2, 200)] [InlineData(4, 200)] public void WorkersClearAFieldOfDeepSnow(int workers, int amount)
    {
        var (sim, npcs, g) = Flat(60); var w = sim.World; ushort snow = w.Materials.Id("snow"); var cells = new List<Int3>();
        for (int i = 0; i < 60; i++) cells.Add(new(10 + i % 10, 1, 5 + i / 10)); foreach (var c in cells) w.SetFill(c, snow, (byte)amount);
        int scoops = 0; sim.Scooped += (_, _) => scoops++; for (int i = 0; i < workers; i++) npcs.Add(Put(sim, g, new(7, 1, 5 + 2 * i)), new NpcArchetype { Behaviours = new Behaviour[] { new WorkCells { Cells = cells.ToArray() } } });
        int t = 0, left = 60; string s = ""; for (; t < 36000 && left > 0; t++) { sim.Step(); if (t % 600 == 599) left = cells.Count(c => !Nav.IsStandable(w, c)); if (t % 4000 == 3999) s += $"{left}/{scoops} "; }
        Say($"depth {amount}, {workers} workers: clear after {t} ticks and {scoops} scoops; cells left/scoops every 4000 ticks {s}"); Assert.Equal(0, left);
    }

    // a game saved around the end of a turn with a noise waiting goes on as the unbroken one does
    [Theory] [InlineData("RoundStarted", false)] [InlineData("TurnEnded", true)] [InlineData("TurnEnded", false)] [InlineData("TurnStarted", true)] [InlineData("TurnStarted", false)] [InlineData("before EndTurn", true)] [InlineData("after EndTurn", true)] [InlineData("after EndTurn", false)]
    public void AGameSavedAroundTheEndOfATurnReactsToAWaitingNoiseWhenTheUnbrokenOneDoes(string when, bool heroFirst)
    {
        NpcArchetype Kind() => new() { Name = "k", Behaviours = new Behaviour[] { new Idle(), new Investigate() } };
        Simulation Make() { var (s, n, _) = Flat(); n.Register(Kind()); return s; }
        var a = Make(); var hero = a.Spawn("hero", new(30, 1, 30)); hero.Initiative = heroFirst ? 5 : 1; var npc = a.Spawn("npc", new(3, 1, 5)); npc.Team = 1; npc.Initiative = heroFirst ? 1 : 5; a.Npcs!.Add(npc, a.Npcs.ArchetypeNamed("k")!);
        byte[]? f = null; bool arm = false; void S() { if (arm) f ??= Saved(a.World); }
        if (when == "RoundStarted") a.RoundStarted += _ => S(); if (when == "TurnEnded") a.TurnEnded += _ => S(); if (when == "TurnStarted") a.TurnStarted += _ => S();
        a.EnterTurnMode(); for (int i = 0; i < 400 && (a.ActiveAgent != hero || i < 20); i++) a.Step(); a.EmitNoise(new Vec3d(8.5, 1.5, 5.5), 15); arm = true; if (when == "before EndTurn") S(); a.EndTurn(); if (when == "after EndTurn") S();
        Assert.NotNull(f); var b = Make(); Load(b.World, f!); Assert.Equal(LoadFixTests.Unzip(f!), LoadFixTests.Unzip(Saved(b.World)));
        var moved = new List<int>();
        foreach (var s in new[] { a, b }) { int at = -1; for (int i = 0; i < 600; i++) { if (s.ActiveAgent?.Id == 0) s.EndTurn(); s.Step(); if (at < 0 && s.Agents[1].Moving) at = i; } moved.Add(at); }
        Say($"{when}, hero {(heroFirst ? "first" : "second")}: the guard sets off in step {moved[0]} unbroken, {moved[1]} loaded; rounds {a.Round} and {b.Round}"); Assert.True(moved[0] >= 0); Assert.Equal(moved[0], moved[1]); Assert.Equal(a.Round, b.Round);
        Assert.Equal(LoadFixTests.Unzip(Saved(a.World)), LoadFixTests.Unzip(Saved(b.World)));
    }
}
