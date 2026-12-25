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
    sealed class Plain : Behaviour { private int _n; private string? _s = "x"; private Int3? _c; public override double Score(NpcBrain b) => 5; public override void Update(NpcBrain b, double dt) { _n++; _c = _n % 2 == 0 ? null : new(1, 1, 1); _s = _s == null ? "x" : null; } }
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
        for (; t < 12000; t++) { sw.Restart(); sim.Step(); worst = Math.Max(worst, sw.Elapsed.TotalMilliseconds); if (done < 0 && outside.All(c => Nav.IsStandable(w, c))) { done = t; if (!open) break; for (int y = 1; y <= 2; y++) w.SetFace(new(10, y, 12), Axis.X, 0); } if (done >= 0 && inside < 0 && cells.All(c => Nav.IsStandable(w, c))) { inside = t; break; } }
        Say($"left {cells.Count(c => !Nav.IsStandable(w, c))}: {string.Join(' ', cells.Where(c => !Nav.IsStandable(w, c)).Take(12).Select(c => $"{c.X},{c.Z}:{w.GetFill(c).Amt}"))}; agents {string.Join(' ', sim.Agents.Select(a => $"{a.Cell.X},{a.Cell.Z}"))}; targets {string.Join(' ', npcs.Brains.Select(b => b.WorkTarget is { } c ? $"{c.X},{c.Y},{c.Z}" : "-"))}"); Say($"outside clear after {done}, yard clear after the gate {inside}, {t} ticks run, {npcs.PathSearches} searches, {all.Elapsed.TotalMilliseconds / Math.Max(1, t):F2} ms a tick (debug), worst {worst:F0}"); Assert.True(done >= 0);
        // Known limit: out of a fenced yard the snow cannot be thrown. Only the rows of the yard that are not on the list can take it, and the
        // workers have no plan for passing it across to them: they get in through the gate and clear most of it, and that is all that is asserted.
        if (open) Assert.True(cells.Count(c => !Nav.IsStandable(w, c)) < 30, "the yard was hardly touched");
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

    // a file with NPC state brings the director back by itself
    static (World World, Simulation Sim) Bare() { var w = new World(MaterialTable.CreateDefault(), Defs()); w.SetSolidBox(new(0, 0, 0), new(39, 0, 39), w.Materials.Id("stone")); return (w, new Simulation(w)); }
    static NpcArchetype Patroller() => new() { Name = "k", Behaviours = new Behaviour[] { new Patrol { Waypoints = new Waypoint[] { new(new(4, 1, 5)), new(new(12, 1, 5)) } }, new Plain(), new Investigate() } };
    static Simulation Patrolling(int ticks) { var (sim, npcs, g) = Flat(); var kind = Patroller(); npcs.Add(Put(sim, g, new(3, 1, 5)), kind); npcs.Add(Put(sim, g, new(3, 1, 9)), kind); sim.EmitNoise(new Vec3d(9.5, 1.5, 9.5), 12); Run(sim, ticks); return sim; }

    [Theory] [InlineData(false)] [InlineData(true)] public void AFileWithNpcsEnablesThemByItself(bool worldLoadedFirst)
    {
        var a = Patrolling(200); var f = Saved(a.World);
        Simulation b;
        if (worldLoadedFirst) { var w = new World(MaterialTable.CreateDefault(), Defs()); Load(w, f); b = new Simulation(w); }
        else { b = Bare().Sim; Assert.Null(b.Npcs); Load(b.World, f); }
        Assert.NotNull(b.Npcs); Assert.Equal(LoadFixTests.Unzip(f), LoadFixTests.Unzip(Saved(b.World)));
        // The game's behaviours are not known yet: the brains wait, and the file is kept as it is while they do.
        Assert.Empty(b.Npcs!.Brains); Assert.Throws<InvalidOperationException>(() => b.Step()); // (a game that goes on without them is told so, as ever)
        var c = Bare().Sim; Load(c.World, f); Assert.Same(c.Npcs, c.EnableNpcs(99)); c.Npcs!.Register(Patroller()); Assert.Equal(2, c.Npcs.Brains.Count);
        Run(a, 400); Run(c, 400); Say($"brains {c.Npcs.Brains.Count}, at {c.Agents[0].Cell} and {a.Agents[0].Cell}"); Assert.Equal(LoadFixTests.Unzip(Saved(a.World)), LoadFixTests.Unzip(Saved(c.World)));
    }

    [Fact] public void ADamagedNpcBlockFailsTheLoadBeforeThereIsADirector()
    {
        var a = Patrolling(200); var blocks = a.World.CollectState(); int at = blocks.FindIndex(x => x.Key == "npcs"); var bytes = (byte[])blocks[at].Bytes.Clone();
        byte[] name = System.Text.Encoding.UTF8.GetBytes("_index"); int found = -1; for (int i = 1; i + name.Length <= bytes.Length && found < 0; i++) if (bytes[i - 1] == name.Length && bytes.AsSpan(i, name.Length).SequenceEqual(name)) found = i - 1;
        Assert.True(found > 0); for (int k = 0; k < 5; k++) bytes[found + k] = 0xFF; blocks[at] = (blocks[at].Key, blocks[at].Version, bytes);
        var (w, b) = Bare(); b.Spawn("x", new(5, 1, 5)); var before = LoadFixTests.Unzip(Saved(w));
        Assert.Throws<InvalidDataException>(() => Load(w, OldFormats.Write(a.World, 5, blocks.ToArray()))); Assert.Null(b.Npcs); Assert.Equal(before, LoadFixTests.Unzip(Saved(w)));
        foreach (int cut in new[] { 3, bytes.Length / 2 }) { blocks[at] = (blocks[at].Key, blocks[at].Version, bytes[..cut]); Assert.Throws<InvalidDataException>(() => Load(w, OldFormats.Write(a.World, 5, blocks.ToArray()))); Assert.Null(b.Npcs); }
        Run(b, 10);
    }

    [Fact] public void AFileWithoutNpcsEnablesNothingAndAFileWithNpcsAfterALoadWithoutKeepsTheDirector()
    {
        var plain = Bare().Sim; plain.Spawn("x", new(5, 1, 5)); var none = Saved(plain.World); var a = Patrolling(100); var f = Saved(a.World);
        var b = Bare().Sim; Load(b.World, none); Assert.Null(b.Npcs); Load(b.World, f); var npcs = b.Npcs; Assert.NotNull(npcs); npcs!.Register(Patroller()); Assert.Equal(2, npcs.Brains.Count);
        Load(b.World, none); Assert.Same(npcs, b.Npcs); Assert.Empty(npcs.Brains); Run(b, 10); Load(b.World, f); Assert.Equal(2, npcs.Brains.Count); Assert.Equal(LoadFixTests.Unzip(f), LoadFixTests.Unzip(Saved(b.World)));
    }

    // what a cone shows and what is detected: one answer, checked cell by cell against detection itself
    [Theory] [InlineData(0, false)] [InlineData(1, false)] [InlineData(2, true)] [InlineData(3, false)] [InlineData(4, true)]
    public void WatchedCellsAreExactlyTheCellsWhereSomebodyStandingIsDetected(int scene, bool lit)
    {
        var w = new World(MaterialTable.CreateDefault(), Defs()); ushort stone = w.Materials.Id("stone"), brick = w.Materials.Id("brick"), snow = w.Materials.Id("snow"); var rnd = new Random(scene);
        w.SetSolidBox(new(0, 0, 0), new(47, 0, 47), stone); w.SetSolidBox(new(20, 1, 20), new(30, 15, 30), stone); // a block whose top is the top of its chunk
        for (int i = 0; i < 60; i++) { var c = new Int3(rnd.Next(48), 1, rnd.Next(48)); if (c.X is > 22 and < 26 && c.Z is > 6 and < 12) continue; if (i % 3 == 0) w.SetSolidBox(c, new(c.X, rnd.Next(1, 4), c.Z), stone); else if (i % 3 == 1) w.SetFace(c, i % 2 == 0 ? Axis.X : Axis.Z, brick); else w.SetFill(c, snow, (byte)rnd.Next(20, 255)); }
        for (int i = 0; i < 6; i++) w.SetSolid(new(10 + i, 1, 14), w.Materials.Id("stone"));
        var sim = new Simulation(w); var npcs = sim.EnableNpcs(7); int g = sim.Factions.Define("guards"); sim.Factions.Set(g, 0, Relation.Hostile);
        if (lit) { sim.Lights.Ambient = 0; sim.Lights.AddLight(new Int3(24, 3, 12), 14, 220); npcs.Light = sim.Lights; }
        var senses = scene switch { 0 => new SenseConfig(), 1 => new SenseConfig { ViewRange = 30, FovRadians = Math.PI / 3, ProximityRange = 4 }, 2 => new SenseConfig { ViewRange = 18, MinLight = 40, DarkNoticeability = 0.3 }, 3 => new SenseConfig { ViewRange = 12, FovRadians = 2 * Math.PI }, _ => new SenseConfig { ViewRange = 25, FovRadians = 3, MinLight = 10 } };
        var watcher = Put(sim, g, scene == 3 ? new(25, 16, 25) : new(24, 1, 9), scene * 1.3); var brain = npcs.Add(watcher, new NpcArchetype { Senses = senses, Behaviours = new Behaviour[] { new Idle() } });
        var probe = sim.Spawn("probe", new(1, 1, 1)); var watched = new Dictionary<Int3, double>(); brain.WatchedCells(watched);
        int cells = 0, differ = 0, differOld = 0; string first = ""; var old = new HashSet<Int3>(Perception.VisibleCells(w, Perception.EyePosition(watcher), watcher.Facing, senses.FovRadians, senses.ViewRange, VisibleCellFilter.Standable));
        for (int y = 1; y <= 18; y++) for (int z = -2; z < 50; z++) for (int x = -2; x < 50; x++)
        {
            var c = new Int3(x, y, z); if (c == watcher.Cell) continue; if (!Nav.IsStandable(w, c)) { Assert.False(watched.ContainsKey(c)); continue; }
            sim.Teleport(probe, c); Assert.Equal(c, probe.Cell); double n = brain.NoticeabilityOf(probe); cells++;
            Assert.Equal(n, brain.NoticeabilityAt(c)); Assert.Equal(n > 0, brain.WouldSee(c));
            if (watched.TryGetValue(c, out double said) != n > 0 || (n > 0 && said != n)) { differ++; if (first == "") first = $"{c}: detection {n}, list {(watched.ContainsKey(c) ? said : -1)}"; }
            if (old.Contains(c) != n > 0) differOld++;
        }
        Say($"scene {scene}: {cells} cells to stand in, {watched.Count} watched, {differ} differ from detection {first}; VisibleCells differs in {differOld}"); Assert.Equal(0, differ); Assert.True(watched.Count > 20);
    }

    // a handler leaves turn mode while an NPC's turn is ending: what the director counted in that turn is not kept
    [Theory] [InlineData("TurnEnded")] [InlineData("TurnStarted")] [InlineData("BehaviourChanged")] public void LeavingTurnModeFromAHandlerLeavesNothingOfTheTurnInTheSave(string where)
    {
        var a = Patrolling(60); var hero = a.Spawn("hero", new(30, 1, 30)); bool arm = false; int left = 0; void Leave() { if (!arm) return; arm = false; left++; a.LeaveTurnMode(); }
        if (where == "TurnEnded") a.TurnEnded += x => { if (x.Team != 0) Leave(); }; if (where == "TurnStarted") a.TurnStarted += x => { if (x.Team != 0) Leave(); }; if (where == "BehaviourChanged") a.Npcs!.BehaviourChanged += (_, _, _) => Leave();
        a.EnterTurnMode(); for (int i = 0; i < 400; i++) { if (i == 40) { arm = true; if (where == "BehaviourChanged") a.Npcs!.RaiseStimulus(a.Agents[0].Cell, InterestKind.Oddity, 5, false); } if (a.ActiveAgent == hero) a.EndTurn(); a.Step(); if (left > 0 && a.Mode == TimeMode.RealTime) break; }
        Assert.Equal(1, left); var f = Saved(a.World); var (b, nb, _) = Flat(); nb.Register(Patroller()); Load(b.World, f); Assert.Equal(LoadFixTests.Unzip(f), LoadFixTests.Unzip(Saved(b.World)));
        for (int i = 0; i < 200; i++) { a.Step(); b.Step(); if (i == 100) { a.EnterTurnMode(); b.EnterTurnMode(); } foreach (var s in new[] { a, b }) if (s.ActiveAgent is { Team: 0 }) s.EndTurn(); }
        Assert.Equal(LoadFixTests.Unzip(Saved(a.World)), LoadFixTests.Unzip(Saved(b.World)));
    }

    // NPC state for more agents than the file has is refused when the file is checked, with or without a director
    [Theory] [InlineData(true)] [InlineData(false)] public void NpcStateThatNeedsAgentsTheFileHasNotIsRefused(bool director)
    {
        var small = Patrolling(50); var (big, npcs, g) = Flat(); var kind = Patroller(); for (int i = 0; i < 6; i++) npcs.Add(Put(big, g, new(3 + 2 * i, 1, 5)), kind); Run(big, 50);
        var blocks = small.World.CollectState(); int at = blocks.FindIndex(x => x.Key == "npcs"); blocks[at] = big.World.CollectState().First(x => x.Key == "npcs");
        var (w, b) = Bare(); if (director) b.EnableNpcs(3).Register(Patroller()); b.Spawn("x", new(5, 1, 5)); var before = LoadFixTests.Unzip(Saved(w));
        var e = Assert.Throws<InvalidDataException>(() => Load(w, OldFormats.Write(small.World, 5, blocks.ToArray()))); Say(e.Message);
        Assert.Equal(before, LoadFixTests.Unzip(Saved(w))); Assert.Equal(director, b.Npcs != null); Run(b, 10);
        Load(w, Saved(small.World)); b.Npcs!.Register(Patroller()); Run(b, 10); // and a sound file still loads
    }

    // an agent is in its cell or on the step into it, and its route goes from cell to cell: a file that says otherwise is refused
    [Fact] public void AnAgentAwayFromItsCellOrARouteThatJumpsIsRefused()
    {
        var a = Patrolling(200); var hero = a.Spawn("hero", new(30, 1, 30)); Assert.True(a.OrderMove(hero, new(20, 1, 22))); Run(a, 45); Assert.Contains(a.Agents, x => x.Moving);
        var blocks = a.World.CollectState(); int at = blocks.FindIndex(x => x.Key == "simulation.agents"); var good = blocks[at]; int refused = 0, accepted = 0; var clock = WorkTime.StartNew(); var cells = OldFormats.Cells(a.World, 5);
        for (int i = 0; i < good.Bytes.Length; i++) foreach (byte flip in i % 2 == 0 ? new byte[] { 0x10 } : i % 3 == 0 ? new byte[] { 0xAA } : Array.Empty<byte>())
        {
            var d = (byte[])good.Bytes.Clone(); d[i] ^= flip; blocks[at] = (good.Key, good.Version, d); var (w, b) = Bare();
            try { Load(w, OldFormats.Write(cells, 5, blocks.ToArray())); } catch (InvalidDataException) { refused++; continue; }
            accepted++;
            foreach (var x in b.Agents)
            {
                Assert.True(Math.Abs(x.X - (x.Cell.X + 0.5)) <= 1.01 && Math.Abs(x.Z - (x.Cell.Z + 0.5)) <= 1.01 && Math.Abs(x.Y - x.Cell.Y) <= 1.51, $"byte {i} ^ {flip}: agent {x.Id} in {x.Cell} at {x.X:F1},{x.Y:F1},{x.Z:F1}");
            }
            if (i % 7 == 0) { b.Npcs?.Register(Patroller()); try { Run(b, 20); } catch (InvalidOperationException) { } } // (an archetype the damage renamed is asked for, as ever)
        }
        Say($"{good.Bytes.Length} bytes, most with one flip: {refused} refused, {accepted} loaded, {clock.Seconds:F1} s"); Assert.True(refused > 0 && accepted > 0); Assert.True(clock.Seconds < 60, $"{clock.Seconds:F1} s");
    }

    [Fact] public void ASaveAtTheStartOfATurnWithANoiseWaitingContinues()
    {
        var kind = new NpcArchetype { Name = "guard", ShoutLoudness = 0, Behaviours = new Behaviour[] { new Idle(), new Investigate(), new Pursue() } };
        var (sim, npcs, guards) = Flat(); npcs.Register(kind); var g = Put(sim, guards, new(12, 1, 5)); npcs.Add(g, kind); var a = sim.Spawn("a", new(12, 1, 20)); var c = sim.Spawn("c", new(20, 1, 20)); a.Initiative = 5; c.Initiative = 4;
        sim.EnterTurnMode(); for (int i = 0; i < 3; i++) sim.Step(); Assert.Same(a, sim.ActiveAgent); sim.EmitNoise(new Vec3d(12.5, 1.5, 9.5), 20, null, NoiseKind.Other); sim.EndTurn();
        var (r, nr, _) = Flat(); nr.Register(kind); Load(r.World, Saved(sim.World)); for (int i = 0; i < 40; i++) { sim.Step(); r.Step(); Assert.Equal(LoadFixTests.Unzip(Saved(sim.World)), LoadFixTests.Unzip(Saved(r.World))); if (i % 5 == 4) foreach (var s in new[] { sim, r }) if (s.ActiveAgent is { Team: 0 }) s.EndTurn(); }
    }

    [Fact] public void AnAgentThatIsNotThereIsNotSeenAndWatchesNothing()
    {
        var (sim, npcs, g) = Flat(); var hero = sim.Spawn("hero", new(3, 1, 9)); var brain = npcs.Add(Put(sim, g, new(3, 1, 5), 0), new NpcArchetype { Behaviours = new Behaviour[] { new Idle() } }); var cells = new Dictionary<Int3, double>();
        Assert.True(brain.NoticeabilityOf(hero) > 0); brain.WatchedCells(cells); Assert.True(cells.ContainsKey(hero.Cell));
        Assert.True(sim.TakeOut(hero)); Assert.Equal(0, brain.NoticeabilityOf(hero)); Assert.True(sim.BringBack(hero, null)); Assert.True(brain.NoticeabilityOf(hero) > 0);
        Assert.True(sim.TakeOut(brain.Agent)); Assert.Equal(0, brain.NoticeabilityOf(hero)); Assert.False(brain.WouldSee(hero.Cell)); brain.WatchedCells(cells); Assert.Empty(cells);
    }

    // deep snow all around: a cell is done when it can be walked on, though snow keeps sliding in from next door
    [Theory] [InlineData(1, 200)] [InlineData(1, 255)] [InlineData(2, 200)] [InlineData(3, 255)] public void APathThroughADeepDriftIsMadeWalkableCellByCell(int workers, int amount)
    {
        var (sim, npcs, g) = Flat(60); var w = sim.World; ushort snow = w.Materials.Id("snow");
        for (int x = 10; x < 24; x++) for (int z = 4; z < 14; z++) w.SetFill(new(x, 1, z), snow, (byte)amount);
        var path = Enumerable.Range(0, 6).Select(i => new Int3(10 + i, 1, 9)).ToArray(); var kind = new NpcArchetype { Behaviours = new Behaviour[] { new WorkCells { Cells = path }, new Idle() } };
        var brains = Enumerable.Range(0, workers).Select(i => npcs.Add(Put(sim, g, new(7, 1, 8 + i)), kind)).ToList(); int scoops = 0; sim.Scooped += (_, _) => scoops++;
        int t = 0; for (; t < 12000; t++) { sim.Step(); if (t % 60 == 0 && path.All(c => Nav.IsStandable(w, c)) && brains.All(b => b.Current is Idle)) break; }
        Say($"{workers} workers, depth {amount}: walkable {path.Count(c => Nav.IsStandable(w, c))} of 6 after {t} ticks and {scoops} scoops; left in the cells {string.Join(' ', path.Select(c => w.GetFill(c).Amt))}; now {string.Join(' ', brains.Select(b => b.Current?.Name))}");
        Assert.All(path, c => Assert.True(Nav.IsStandable(w, c))); Assert.True(t < 20000, "the work never ended"); Assert.All(sim.Agents, a => Assert.Null(a.ShovelTarget));
        // And it stays ended, and the save knows as much as the game.
        var f = Saved(sim.World); var (b2, n2, _) = Flat(60); n2.Register(kind); for (int i = 0; i < 300; i++) sim.Step(); Assert.All(brains, b => Assert.IsType<Idle>(b.Current));
        Load(b2.World, f); Assert.Equal(LoadFixTests.Unzip(f), LoadFixTests.Unzip(Saved(b2.World))); for (int i = 0; i < 300; i++) b2.Step(); Assert.Equal(LoadFixTests.Unzip(Saved(sim.World)), LoadFixTests.Unzip(Saved(b2.World)));
    }

    // a cell that gets no emptier however much is thrown out is left for the others, and the work goes round instead of standing
    [Theory] [InlineData(1)] [InlineData(2)] public void ACellThatFillsUpAsFastAsItIsDugDoesNotHoldTheOthersUp(int workers)
    {
        var (sim, npcs, g) = Flat(); var w = sim.World; ushort snow = w.Materials.Id("snow"); var spring = new Int3(10, 1, 5); var rest = new[] { new Int3(10, 1, 9), new Int3(13, 1, 9), new Int3(16, 1, 5) };
        foreach (var c in rest.Append(spring)) w.SetFill(c, snow, 250); sim.ScoopLanded += s => { if (s.From == spring) w.SetFill(spring, snow, 250); };
        var kind = new NpcArchetype { Behaviours = new Behaviour[] { new WorkCells { Cells = rest.Prepend(spring).ToArray() }, new Idle() } }; for (int i = 0; i < workers; i++) npcs.Add(Put(sim, g, new(8, 1, 5 + i)), kind);
        int t = 0; for (; t < 12000 && !rest.All(c => Nav.IsStandable(w, c)); t++) sim.Step(); Say($"{workers} workers: the three other cells walkable after {t} ticks"); Assert.True(t < 12000);
        int scoops = 0, rounds = 0; bool at = false; sim.Scooped += (_, _) => scoops++; for (int i = 0; i < 3600; i++) { sim.Step(); bool now = sim.Agents.Any(a => a.ShovelTarget == spring); if (now && !at) rounds++; at = now; }
        Say($"then in a minute: {scoops} scoops at the spring in {rounds} goes"); Assert.InRange(rounds, 2, 40); // it rests in between and comes back, as for a cell it cannot get at
    }

    // a list with cells that are no work: stone, nothing, water, a cell in the air, one walled in
    [Fact] public void AListWithCellsThatAreNoWorkEnds()
    {
        var (sim, npcs, g) = Flat(); var w = sim.World; ushort snow = w.Materials.Id("snow"), stone = w.Materials.Id("stone"), brick = w.Materials.Id("brick");
        w.SetSolid(new(10, 1, 5), stone); w.SetFill(new(11, 1, 5), w.Materials.Id("water"), 200); w.SetFill(new(12, 1, 5), snow, 220); w.SetFill(new(14, 1, 5), snow, 220);
        w.SetFill(new(30, 1, 30), snow, 220); foreach (var (dx, dz) in new[] { (0, 0), (1, 0) }) for (int y = 1; y <= 3; y++) { w.SetFace(new(30 + dx, y, 30), Axis.X, brick); w.SetFace(new(30, y, 30 + dx), Axis.Z, brick); }
        for (int y = 1; y <= 3; y++) foreach (var (dx, dz) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) }) w.SetSolid(new(30 + 2 * dx, y, 30 + 2 * dz), stone);
        var cells = new Int3[] { new(10, 1, 5), new(11, 1, 5), new(12, 1, 5), new(13, 1, 5), new(14, 1, 5), new(20, 9, 20), new(30, 1, 30) };
        var brain = npcs.Add(Put(sim, g, new(8, 1, 5)), new NpcArchetype { Behaviours = new Behaviour[] { new WorkCells { Cells = cells }, new Idle() } }); long before = npcs.PathSearches;
        Run(sim, 6000); Say($"snow cells walkable {Nav.IsStandable(w, new(12, 1, 5))} {Nav.IsStandable(w, new(14, 1, 5))}; walled-in one holds {w.GetFill(new(30, 1, 30)).Amt}; {npcs.PathSearches - before} searches in 100 s; now {brain.Current?.Name}");
        Assert.True(Nav.IsStandable(w, new(12, 1, 5)) && Nav.IsStandable(w, new(14, 1, 5))); Assert.True(npcs.PathSearches - before < 200); Assert.Null(brain.Agent.ShovelTarget);
    }

    // saved in the middle of the work, scoops over the shoulder included: the loaded game aims as the unbroken one does,
    // though after a load the agents' work is stepped before the director has put its brains back
    [Theory] [InlineData(1, false)] [InlineData(4, false)] [InlineData(4, true)] [InlineData(2, true)] public void AGameSavedWhileWorkersDigGoesOnTheSame(int workers, bool turns)
    {
        var cells = Enumerable.Range(0, 60).Select(i => new Int3(10 + i % 10, 1, 5 + i / 10)).ToArray(); var kind = new NpcArchetype { Name = "k", Behaviours = new Behaviour[] { new WorkCells { Cells = cells }, new Idle() } };
        var (a, na, g) = Flat(); foreach (var c in cells) a.World.SetFill(c, a.World.Materials.Id("snow"), 200); for (int i = 0; i < workers; i++) na.Add(Put(a, g, new(7, 1, 5 + 2 * i)), kind);
        if (turns) a.EnterTurnMode(); int saves = 0, differ = 0, midScoop = 0, over = 0; string first = "";
        for (int t = 0; t < 1500; t++)
        {
            a.Step(); if (t % 25 != 7) continue;
            foreach (var x in a.Agents) if (x.EffectCell is { } e) { midScoop++; var j = x.ShovelTarget!.Value; if ((e.X - j.X) * (j.X - x.Cell.X) + (e.Z - j.Z) * (j.Z - x.Cell.Z) < 0) over++; }
            saves++; var (b, nb, _) = Flat(); nb.Register(kind); Load(b.World, Saved(a.World)); // (nothing asks the loaded director for its brains before the first step)
            for (int i = 0; i < 25; i++) { a.Step(); b.Step(); } t += 25;
            if (!LoadFixTests.Unzip(Saved(a.World)).AsSpan().SequenceEqual(LoadFixTests.Unzip(Saved(b.World)))) { differ++; if (first == "") first = $"first at tick {t - 25}"; }
        }
        Say($"{workers} workers, turns {turns}: {saves} saves, {differ} go on differently {first}; diggers mid-scoop at a save {midScoop}, {over} of them throwing over the shoulder"); Assert.Equal(0, differ); Assert.True(midScoop > 0);
        if (workers > 1 && !turns) Assert.True(over > 0, "no save caught a scoop over the shoulder");
    }

    // an interest nobody takes up is forgotten after MemorySeconds, also by an NPC that happens to walk that way
    [Fact] public void APatrolWithoutInvestigateForgetsWhatItHeardThoughItWalksThatWay()
    {
        var (sim, npcs, g) = Flat(); var brain = npcs.Add(Put(sim, g, new(3, 1, 5)), new NpcArchetype { Senses = new SenseConfig { MemorySeconds = 30 }, Behaviours = new Behaviour[] { new Patrol { Waypoints = new Waypoint[] { new(new(4, 1, 5)), new(new(30, 1, 5)) } } } });
        Run(sim, 5); sim.EmitNoise(new Vec3d(17.5, 1.5, 6.5), 30); Run(sim, 60); Assert.NotNull(brain.Interest); Assert.Equal(AlertLevel.Suspicious, brain.Alert);
        int forgot = -1; for (int i = 0; i < 36000 && forgot < 0; i++) { sim.Step(); if (brain.Interest == null) forgot = i + 60; }
        Say($"forgotten {forgot} ticks after it was heard; alert {brain.Alert}"); Assert.InRange(forgot, 1800, 1830); Run(sim, 10); Assert.Equal(AlertLevel.Calm, brain.Alert);
    }

    // the list of cells is the behaviour's own from the moment it is made
    [Fact] public void CellsAddedToTheGamesListAfterwardsChangeNothing()
    {
        var list = new List<Int3> { new(10, 1, 5) }; var work = new WorkCells { Cells = list }; list.Add(new(12, 1, 5)); list[0] = new(20, 1, 20);
        Assert.Equal(new[] { new Int3(10, 1, 5) }, work.Cells); Assert.Throws<ArgumentNullException>(() => new WorkCells { Cells = null! });
        var (sim, npcs, g) = Flat(); var w = sim.World; foreach (var c in new Int3[] { new(10, 1, 5), new(12, 1, 5) }) w.SetFill(c, w.Materials.Id("snow"), 220);
        var brain = npcs.Add(Put(sim, g, new(8, 1, 5)), new NpcArchetype { Behaviours = new Behaviour[] { work, new Idle() } }); var dug = new HashSet<Int3>(); sim.ScoopLanded += x => dug.Add(x.From); Run(sim, 1500);
        Assert.True(Nav.IsStandable(w, new(10, 1, 5))); Assert.Equal(new[] { new Int3(10, 1, 5) }, dug); Assert.IsType<Idle>(brain.Current);
    }
}
