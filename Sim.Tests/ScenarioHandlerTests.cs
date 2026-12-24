using Sim;
using Sim.Scenarios;

namespace Sim.Tests;

/// <summary>
/// Handlers that interfere: start what just elapsed, reopen what just closed, remove what is
/// being looked at, save, load, throw. Everything the scenario tells a game comes from its
/// queue when all state is in place, so none of that can loop without end, leave something
/// half done or make a save that does not load.
/// </summary>
public class ScenarioHandlerTests
{
    private sealed class Interference() : Exception("a handler threw");

    private static void Idle(Scenario sc)
    {
        Assert.Equal(-1, sc.Current.Agent);
        Assert.Equal("", sc.Current.Name);
        Assert.Equal(0, sc.QueueCount);
    }

    // ---- 1. nothing loops inside its own event ----

    [Fact]
    public void ATimerStartedAgainByItsOwnHandlerWaitsForTheNextStep()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        sc.Timers.Add(ScenarioTimer.After("again", 0, start: true));
        int heard = 0;
        sc.Timers.Fired += t => { heard++; sc.Timers.Start(t, 0); };
        for (int i = 1; i <= 10; i++)
        {
            sim.Step();
            Assert.Equal((i, i), (heard, (int)sc.Timers["again"].Fired));
        }
        // Letting time pass in one go cannot hang either: once per tick at most.
        sc.Clock.Advance(100);
        Assert.InRange(heard, 11, 111);
        Assert.Equal(0, sc.Overflows);
        Idle(sc);
    }

    [Fact]
    public void ATimerStartedAgainByTheRuleItSetsOffWaitsForTheNextStep()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        sc.LoadJson("""
        { "counters": { "n": 0 },
          "timers": [ { "name": "a", "after": "0s", "start": true }, { "name": "b", "after": "0s" } ],
          "triggers": [
            { "name": "a", "on": { "timer": "a" }, "do": [ { "add": "n" }, { "start": "a", "after": 0 }, { "start": "b", "after": 0 } ] },
            { "name": "b", "on": { "timer": "b" }, "do": [ { "add": "n" }, { "start": "a", "after": 0 } ] } ] }
        """);
        sim.Step();
        Assert.Equal(1, sc.State.Counter("n"));
        sim.Step();
        Assert.Equal(3, sc.State.Counter("n"));
        sim.Run(1);
        Assert.Equal(3 + 2 * 60, sc.State.Counter("n"));
        Assert.Equal(0, sc.Overflows);
    }

    [Fact]
    public void ATriggerThatEnablesAndRearmsItselfFiresOncePerEvent()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        sc.State.DefineCounter("n");
        sc.RegisterAction("rearm", (s, _, name) => s.Triggers.Rearm(name!));
        sc.Triggers.Add(new Trigger("self", TriggerSource.Event("go"),
            TriggerAction.Add("n"), TriggerAction.Enable("self"), TriggerAction.Call("rearm", "self")) { MaxFires = 1, Cooldown = 600 });
        sc.Triggers.Fired += (t, _) => { sc.Triggers.Rearm(t.Name); t.Enabled = true; };
        sc.Raise("go");
        Assert.Equal(1, sc.State.Counter("n"));
        sc.Raise("go");
        Assert.Equal(2, sc.State.Counter("n"));
    }

    [Fact]
    public void AnObjectiveReopenedInItsOwnEventIsCappedAndCounted()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        sc.State.DefineCounter("coins", 3);
        var goal = sc.Objectives.Add(new Objective("goal") { Counter = "coins", Target = 3, Initial = ObjectiveState.Offered });
        int heard = 0;
        // Done at once whenever it is active: reopening it in the handler would never end.
        sc.Objectives.Changed += (o, _, now) => { heard++; if (now == ObjectiveState.Done) sc.Objectives.Set(o, ObjectiveState.Active); };
        sc.Objectives.Accept("goal");
        Assert.True(sc.Overflows > 0);
        // Accepting it and its being done at once are the two things that happened; what the handler set off after that is limited.
        Assert.Equal(sc.MaxEventsPerStep + 2, heard);
        Assert.Contains("a listener to Objective 'goal'", sc.LastOverflow);
        Assert.Equal(ObjectiveState.Done, goal.State);
        Idle(sc);
        // And the same once more inside a step: one capped step, then play goes on.
        long before = sc.Overflows;
        sim.Step();
        Assert.Equal(before, sc.Overflows);
        sc.Objectives.Set(goal, ObjectiveState.Offered);
        Idle(sc);
    }

    [Fact]
    public void HandlersThatUndoEachOtherAreCappedNotEndless()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        sc.State.DefineFlag("lamp");
        sc.State.DefineCounter("n");
        sc.State.FlagChanged += (name, value) => sc.State.SetFlag(name, !value);
        sc.State.CounterChanged += (name, value, _) => sc.State.SetCounter(name, value + 1);
        sc.Objectives.AddStage(new Stage("one"));
        sc.Objectives.AddStage(new Stage("two"));
        sc.Objectives.StageChanged += (_, now) => sc.Objectives.GoToStage(now?.Name == "one" ? "two" : "one");
        sim.Step();
        Assert.True(sc.Overflows > 0);
        sc.State.SetFlag("lamp", true);
        sc.State.Add("n", 1);
        Idle(sc);
        long overflows = sc.Overflows;
        sim.Step(); // nothing new happened: nothing to handle
        Assert.Equal(overflows, sc.Overflows);
    }

    // ---- 2. state is in place whenever somebody is told ----

    [Fact]
    public void WhoeverIsToldSeesTheStateAfterTheChange()
    {
        var sim = ScenarioKit.Flat();
        sim.Zone("pad", new(5, 1, 5), new(6, 1, 6));
        var a = sim.Spawn("a", new(2, 1, 2));
        var sc = sim.Scenario;
        sc.LoadJson("""
        { "counters": { "n": 0 }, "flags": { "f": false },
          "timers": [ { "name": "once", "after": "1t", "start": true }, { "name": "beat", "after": "2t", "every": "2t", "start": true } ],
          "stages": [ { "name": "one" }, { "name": "two" } ],
          "objectives": [ { "name": "count", "counter": "n", "target": 2, "stage": "one" } ] }
        """);
        var seen = new List<string>();
        sc.Timers.Fired += t => seen.Add($"timer {t.Name} running={t.Running} fired={t.Fired} left={sc.Timers.Left(t.Name)}");
        sc.State.CounterChanged += (name, value, old) => seen.Add($"counter {name} {old}>{value} is={sc.State.Counter(name)} progress={sc.Objectives["count"].Progress}");
        sc.Objectives.Changed += (o, old, now) => seen.Add($"objective {o.Name} {old}>{now} is={o.State}");
        sc.Objectives.ProgressChanged += o => seen.Add($"progress {o.Name} {o.Progress}");
        sc.Objectives.StageChanged += (old, now) => seen.Add($"stage {old?.Name}>{now?.Name} is={sc.Objectives.CurrentStage?.Name}");
        sc.Zones.Entered += (z, who) => seen.Add($"enter {z.Name} {who.Name} inside={sc.Zones.IsInside(who, z.Name)} count={sc.Zones.Count(z.Name)}");
        sc.Zones.Left += (z, who) => seen.Add($"leave {z.Name} {who.Name} inside={sc.Zones.IsInside(who, z.Name)}");
        sc.Resolved += (outcome, reason) => seen.Add($"resolved {outcome} {reason} is={sc.Outcome}");
        sc.Objectives.AutoResolve = true;

        sim.Step();
        Assert.Equal(["timer once running=False fired=1 left=0", "stage >one is=one", "objective count Hidden>Active is=Active"], seen);
        seen.Clear();
        sim.Teleport(a, new(5, 1, 5));
        sim.Step();
        Assert.Equal(["timer beat running=True fired=1 left=2", "enter pad a inside=True count=1"], seen);
        seen.Clear();
        sim.Teleport(a, new(9, 1, 9));
        sc.State.Add("n", 2); // between steps: told at once, and everything that follows from it
        Assert.Equal([
            "counter n 0>2 is=2 progress=0", // the counter is told first, then what follows from it, in order
            "progress count 2", "objective count Active>Done is=Done", "stage one>two is=two"], seen);
        seen.Clear();
        sim.Step();
        Assert.Equal(["leave pad a inside=False"], seen);
        seen.Clear();
        sc.Objectives.NextStage();
        Assert.Equal(["stage two> is=", "resolved Won all stages complete is=Won"], seen);
    }

    [Fact]
    public void AHandlerMayRemoveTheZoneOrMoveTheAgentItIsToldAbout()
    {
        var sim = ScenarioKit.Flat();
        sim.Zone("a", new(4, 1, 4), new(6, 1, 6));
        sim.Zone("b", new(4, 1, 4), new(8, 1, 8));
        sim.Zone("c", new(20, 1, 20), new(22, 1, 22));
        var one = sim.Spawn("one", new(5, 1, 5));
        var two = sim.Spawn("two", new(5, 1, 6));
        var sc = sim.Scenario;
        var log = new List<string>();
        sc.Zones.Entered += (z, who) =>
        {
            log.Add($"+{z.Name} {who.Name}");
            if (z.Name == "a") sim.World.Zones.Remove("a");          // gone while both agents are being told
            if (z.Name == "b" && who == one) sim.Teleport(one, new(21, 1, 21));
        };
        sc.Zones.Left += (z, who) => log.Add($"-{z.Name} {who.Name}");
        sim.Step();
        Assert.Equal(["+a one", "+b one", "+a two", "+b two"], log);
        log.Clear();
        sim.Step();
        // The zone that went is left by both; the one who was moved leaves b and enters c.
        Assert.Equal(["-a one", "-a two", "-b one", "+c one"], log);
        log.Clear();
        sim.Step();
        Assert.Empty(log);
        Idle(sc);
    }

    // ---- 3. a save made inside any handler loads and saves back to the same bytes ----

    private const string Extra = """
    {
      "counters": { "saves": 0 },
      "objectives": [ { "name": "bangs", "target": 2, "required": false } ],
      "triggers": [
        { "name": "called", "on": { "event": "bang" }, "if": "watching('x')", "do": [ { "call": "note", "arg": "x" }, { "progress": "bangs" } ] },
        { "name": "over", "on": { "counter": "laps", "risesTo": 2 }, "do": [ { "lose": "too slow" } ] }
      ]
    }
    """;

    /// <summary>The scene of the save tests with a subscriber on every event there is; each calls <paramref name="on"/> with its name.</summary>
    private static Simulation Wired(bool populate, Action<Simulation, string> on)
    {
        var sim = ScenarioSaveTests.Build(populate, rules: false);
        var sc = sim.Scenario;
        sc.RegisterAction("note", (_, _, _) => on(sim, "action"));
        sc.RegisterCondition("watching", (_, _, _) => { on(sim, "condition"); return true; });
        sc.Probes.RegisterEvaluator("watched_fill", (w, cell, p) => { on(sim, "cell test"); return w.GetFill(cell).Amt < p.Limit; });
        sc.LoadJson(ScenarioSaveTests.Rules.Replace("\"test\": \"fill_below\"", "\"test\": \"watched_fill\""));
        sc.LoadJson(Extra);
        sc.EventRaised += e => on(sim, "event " + e.Kind);
        sc.State.FlagChanged += (_, _) => on(sim, "FlagChanged");
        sc.State.CounterChanged += (_, _, _) => on(sim, "CounterChanged");
        sc.State.TextChanged += (_, _) => on(sim, "TextChanged");
        sc.Timers.Fired += _ => on(sim, "Timers.Fired");
        sc.Zones.Entered += (_, _) => on(sim, "Entered");
        sc.Zones.Left += (_, _) => on(sim, "Left");
        sc.Objectives.Changed += (_, _, _) => on(sim, "Objectives.Changed");
        sc.Objectives.ProgressChanged += _ => on(sim, "ProgressChanged");
        sc.Objectives.StageChanged += (_, _) => on(sim, "StageChanged");
        sc.Triggers.Fired += (_, _) => on(sim, "Triggers.Fired");
        sc.Resolved += (_, _) => on(sim, "Resolved");
        sc.Loaded += () => on(sim, "Loaded");
        return sim;
    }

    private static readonly string[] EveryHandler =
    [
        "action", "condition", "cell test", "FlagChanged", "CounterChanged", "TextChanged", "Timers.Fired", "Entered", "Left",
        "Objectives.Changed", "ProgressChanged", "StageChanged", "Triggers.Fired", "Resolved", "Loaded",
        "event Game", "event RegionEnter", "event RegionLeave", "event Timer", "event Flag", "event Counter", "event Text", "event Tag",
        "event TurnStart", "event TurnEnd", "event RoundStart", "event RoundEnd", "event Mode", "event Objective", "event Progress",
        "event Stage", "event Probe", "event Outcome",
    ];

    [Fact]
    public void ASaveMadeInsideAnyHandlerLoadsAndSavesBackTheSame()
    {
        var saves = new List<(string Where, byte[] File)>();
        var taken = new Dictionary<string, int>();
        void Save(Simulation sim, string where)
        {
            // The first few times each handler runs, and then now and again.
            int n = taken[where] = taken.GetValueOrDefault(where) + 1;
            if (n <= 3 || n % 97 == 0) saves.Add((where, ScenarioKit.Saved(sim.World)));
        }

        var sim = Wired(populate: true, Save);
        for (int i = 0; i < 900; i++) ScenarioSaveTests.Play(sim, turns: false);
        sim.EnterTurnMode();
        for (int i = 0; i < 900; i++) ScenarioSaveTests.Play(sim, turns: true);
        sim.LeaveTurnMode();
        // A load into the played game, so that Loaded is heard too.
        WorldSerializer.LoadInto(sim.World, new MemoryStream(saves[saves.Count / 2].File));
        sim.Step();

        Assert.True(!EveryHandler.Except(taken.Keys).Any(), "never heard: " + string.Join(", ", EveryHandler.Except(taken.Keys)));
        Assert.True(saves.Count > 80);
        foreach (var (where, file) in saves)
        {
            var again = Wired(populate: false, (_, _) => { });
            WorldSerializer.LoadInto(again.World, new MemoryStream(file));
            Assert.True(file.AsSpan().SequenceEqual(ScenarioKit.Saved(again.World)), $"a save made in '{where}' came back differently");
            // And it plays: nothing in it stops a step.
            for (int i = 0; i < 30; i++) again.Step();
            Idle(again.Scenario);
        }
    }

    /// <summary>
    /// A file loaded from inside a handler: when the call that led to the handler returns, the
    /// scenario is exactly what the file says. Nothing of what was going on is finished on the loaded game.
    /// </summary>
    [Fact]
    public void ALoadInsideAnyHandlerLeavesExactlyTheFile()
    {
        var donor = Wired(populate: true, (_, _) => { });
        for (int i = 0; i < 150; i++) ScenarioSaveTests.Play(donor, turns: false);
        byte[] file = ScenarioKit.Saved(donor.World);
        var twin = Wired(populate: false, (_, _) => { });
        WorldSerializer.LoadInto(twin.World, new MemoryStream(file));
        byte[] block = Block(twin), whole = ScenarioKit.Saved(twin.World);

        var done = new List<string>();
        foreach (string kind in EveryHandler)
        {
            if (kind == "Loaded") continue; // (that is the load itself; see ALoadInsideALoadedHandlerIsHarmless)
            Simulation sim = null!;
            // Checked where the scenario's own part ends: a call of the game's between steps, or the scenario's turn within a step.
            // (The end of a round is only ever told from the simulation's own event; that is checked right behind it.)
            bool inside = false, armed = false, loaded = false, roundEnd = kind == "event RoundEnd";
            sim = Wired(populate: true, (s, where) =>
            {
                if (where != kind || !(inside || roundEnd) || !armed) return;
                armed = false;
                loaded = true;
                WorldSerializer.LoadInto(s.World, new MemoryStream(file));
            });
            void Check()
            {
                inside = false;
                if (!loaded) return;
                loaded = false;
                Assert.True(block.AsSpan().SequenceEqual(Block(sim)), $"after a load inside '{kind}' the scenario is not what the file says");
                done.Add(kind);
            }
            void Do(Action act)
            {
                inside = true;
                try { act(); }
                finally { Check(); }
            }
            sim.AddSystem("test.before", StepPhase.AfterAgents, Scenario.SystemOrder - 1, _ => inside = true);
            sim.AddSystem("test.after", StepPhase.AfterAgents, Scenario.SystemOrder + 1, _ => Check());
            sim.AddSystem("test.world.before", StepPhase.AfterWorld, Scenario.SystemOrder - 1, _ => inside = true);
            sim.AddSystem("test.world.after", StepPhase.AfterWorld, Scenario.SystemOrder + 1, _ => Check());
            var sc = sim.Scenario;
            sim.RoundStarted += _ => { if (roundEnd) Check(); };
            for (int i = 0; i < 1500 && !done.Contains(kind); i++)
            {
                armed = i >= 30;
                bool turns = i >= 700;
                if (i == 700) Do(() => sim.EnterTurnMode());
                if (i % 7 == 0) Do(() => sc.Raise("bang", null, i));
                if (i % 11 == 0) Do(() => sc.State.SetFlag("hot", !sc.State.Flag("hot")));
                if (i % 13 == 0) Do(() => sc.State.SetText("last", "t" + i));
                if (i % 17 == 0) Do(() => sc.State.SetTag(0, "seen", !sc.State.IsTagged(0, "seen")));
                if (i % 19 == 0) Do(() => sc.Objectives.SetProgress(sc.Objectives["bangs"], i % 3));
                if (i % 23 == 0) Do(() => sc.Clock.Advance(30));
                if (i % 29 == 0) Do(() => sc.Objectives.Set(sc.Objectives["bangs"], (ObjectiveState)(i / 29 % 6)));
                if (i % 31 == 0) Do(() => sc.Objectives.GoToStage(i / 31 % 2 == 0 ? "late" : "early"));
                if (i == 40 && kind is "Resolved" or "event Outcome") Do(() => sc.Resolve(ScenarioOutcome.Lost, "time"));
                if (turns && i % 3 == 0 && sim.Mode == TimeMode.TurnBased && sim.ActiveAgent != null && !sim.ActionInProgress) Do(() => sim.EndTurn());
                if (sim.Agents.Count >= 2 && !turns) ScenarioSaveTests.Play(sim, turns: false);
                else sim.Step();
                // A file loaded in a handler ends the step, so no later system saw it; and then all of the world is the file.
                if (loaded) Assert.True(whole.AsSpan().SequenceEqual(ScenarioKit.Saved(sim.World)), $"after a load inside '{kind}' the world is not what the file says");
                Check();
            }
        }
        var never = EveryHandler.Except(done).Except(["Loaded"]).ToList();
        Assert.True(never.Count == 0, "no load was tried inside: " + string.Join(", ", never));
    }

    /// <summary>A Loaded or Reloaded handler that itself loads a file makes Loaded come twice for the same world; nothing minds.</summary>
    [Fact]
    public void ALoadInsideALoadedHandlerIsHarmless()
    {
        var donor = Wired(populate: true, (_, _) => { });
        for (int i = 0; i < 150; i++) ScenarioSaveTests.Play(donor, turns: false);
        byte[] early = ScenarioKit.Saved(donor.World);
        for (int i = 0; i < 150; i++) ScenarioSaveTests.Play(donor, turns: false);
        byte[] late = ScenarioKit.Saved(donor.World);

        // (Only from Loaded: a load from inside World.Reloaded does not get through the world's own loading.)
        foreach (bool reloaded in new[] { false })
        {
            var straight = Wired(populate: false, (_, _) => { });
            WorldSerializer.LoadInto(straight.World, new MemoryStream(late));

            int told = 0;
            bool again = true;
            var sim = Wired(populate: false, (_, _) => { });
            void LoadTheOther()
            {
                if (!again) return;
                again = false;
                WorldSerializer.LoadInto(sim.World, new MemoryStream(late));
            }
            sim.Scenario.Loaded += () => { told++; if (!reloaded) LoadTheOther(); };
            if (reloaded) sim.World.Reloaded += LoadTheOther;
            WorldSerializer.LoadInto(sim.World, new MemoryStream(early));

            Assert.True(told >= 1);
            Assert.Equal(ScenarioKit.Saved(straight.World), ScenarioKit.Saved(sim.World));
            // And the first step after it hears everything.
            int heard = 0;
            sim.Scenario.EventRaised += _ => heard++;
            sim.Scenario.Raise("bang");
            straight.Scenario.Raise("bang");
            for (int i = 0; i < 200; i++) { ScenarioSaveTests.Play(straight, turns: false); ScenarioSaveTests.Play(sim, turns: false); }
            Assert.True(heard > 0);
            Assert.Equal(ScenarioKit.Saved(straight.World), ScenarioKit.Saved(sim.World));
            Assert.Empty(sim.Scenario.LoadMismatches);
        }
    }

    // ---- 4. a file without scenario state takes the scenario back to its start ----

    private static byte[] Block(Simulation sim)
    {
        foreach (var (key, _, bytes) in sim.World.CollectState())
            if (key == Scenario.StateKey) return bytes;
        throw new InvalidOperationException("no scenario block");
    }

    /// <summary>What a timer is, the game says; a save only says how far it has run. So a save cannot change a definition for good.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASaveDoesNotReplaceWhatATimerIs(bool definedBeforeTheLoad)
    {
        var other = ScenarioKit.Flat();
        other.Scenario.Timers.Add(ScenarioTimer.After("fuse", 60, everySeconds: 7, start: true));
        other.Run(30);
        byte[] file = ScenarioKit.Saved(other.World);
        byte[] plain = ScenarioKit.Saved(ScenarioKit.Flat().World);

        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        if (definedBeforeTheLoad) sc.Timers.Add(ScenarioTimer.After("fuse", 5));
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        if (!definedBeforeTheLoad) sc.Timers.Add(ScenarioTimer.After("fuse", 5));
        var fuse = sc.Timers["fuse"];
        // It runs on as far as the save had it, and is what the game says it is.
        Assert.Equal((5 * 60L, 0L, true, 60 * 60L - other.Scenario.Clock.Ticks), (fuse.Delay, fuse.Every, fuse.Running, sc.Timers.Left("fuse")));
        Assert.Contains(sc.FinishLoading(), m => m.Contains("fuse") && m.Contains("differently"));

        // And a file without scenario state brings back exactly the game's own timer.
        WorldSerializer.LoadInto(sim.World, new MemoryStream(plain));
        Assert.Same(fuse, sc.Timers["fuse"]);
        Assert.Equal((5 * 60L, 0L, false, 0L), (fuse.Delay, fuse.Every, fuse.Running, fuse.Fired));
        sc.Timers.Start("fuse");
        Assert.Equal(5 * 60L, sc.Timers.Left("fuse"));
    }

    /// <summary>A listener that throws does not cost time: the step and a span of time are done whole, then the exception comes.</summary>
    [Fact]
    public void AListenerThatThrowsDoesNotCostTime()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        sc.LoadJson("""{ "counters": { "n": 0 }, "timers": [ { "name": "beat", "after": "10t", "every": "10t", "start": true } ], "triggers": [ { "name": "count", "on": { "timer": "beat" }, "do": [ { "add": "n" } ] } ] }""");
        sc.Timers.Fired += _ => throw new InvalidOperationException("view broke");
        Assert.Throws<InvalidOperationException>(() => sc.Clock.Advance(95));
        Assert.Equal((95L, 9L), (sc.Clock.Ticks, sc.State.Counter("n")));
        int thrown = 0;
        for (int i = 0; i < 20; i++)
        {
            try { sim.Step(); }
            catch (InvalidOperationException) { thrown++; }
        }
        Assert.Equal((115L, 11L, 2), (sc.Clock.Ticks, sc.State.Counter("n"), thrown));

        // What the simulation tells is not interrupted either: its other listeners hear it, and the exception comes with the step.
        int turns = 0;
        sc.EventRaised += e => { if (e.Kind == ScenarioEventKind.TurnStart) throw new InvalidOperationException("view broke"); };
        sim.TurnStarted += _ => turns++;
        sim.Spawn("a", new(3, 1, 3));
        sim.EnterTurnMode();
        Assert.True(turns > 0);
        Assert.Throws<InvalidOperationException>(() => sim.Step());
        sim.Step();
    }

    /// <summary>
    /// A rule on a repeating timer that lets time pass: the first wait fires everything on its way, and what
    /// those set off by waiting again draws on one allowance. However long the wait, the step ends quickly.
    /// </summary>
    [Theory]
    [InlineData(60)]
    [InlineData(600)]
    [InlineData(3600)]
    [InlineData(18000)]
    [InlineData(216000)]
    public void ALongWaitInsideARuleOnATimerEndsQuickly(int ticks)
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        long calls = 0;
        sc.RegisterAction("wait", (_, _, _) => { calls++; sc.Clock.Advance(ticks); });
        sc.LoadJson("""{ "timers":[{"name":"t","after":"1s","every":"1s","start":true}], "triggers":[{"name":"doze","on":{"timer":"t"},"do":[{"call":"wait"}]}] }""");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 61; i++) sim.Step();
        // The outside event, the timers of its one wait, and at most the limit of what those set off.
        Assert.InRange(calls, 2, 1 + ticks / 60 + sc.MaxEventsPerStep);
        Assert.True(ticks < 3600 || sc.Overflows > 0);
        Assert.True(sc.Overflows <= calls, $"{sc.Overflows} overflows for {calls} calls: counted per wait, not per timer");
        Assert.True(watch.Elapsed.TotalSeconds < 5, $"{watch.Elapsed.TotalSeconds:0.0} s");
        Assert.Equal(0, sc.QueueCount);
    }

    /// <summary>A block as version 1 wrote it (no zones kept for waiting events, nothing shared between allowances) still loads.</summary>
    [Fact]
    public void ABlockOfVersionOneStillLoads()
    {
        var donor = ScenarioSaveTests.Build(populate: true);
        for (int i = 0; i < 300; i++) ScenarioSaveTests.Play(donor, turns: false);
        byte[] now = Block(donor);
        byte[] old = ScenarioLeavingTests.Older(donor, now, 1);
        var world = new World(MaterialTable.CreateDefault());
        world.AttachState(Scenario.StateKey, 1, w => w.Write(old), (_, _) => () => { });
        var target = ScenarioSaveTests.Build(populate: false);
        WorldSerializer.LoadInto(target.World, new MemoryStream(ScenarioKit.Saved(world)));
        Assert.Equal(now, Block(target));
    }

    /// <summary>What goes over the limit is not only counted: the rule that did it is named.</summary>
    [Fact]
    public void WhatIsDroppedNamesTheRule()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        sc.LoadJson("""{ "counters": { "n": 0 }, "triggers": [ { "name": "echo", "on": { "event": "x" }, "do": [ { "add": "n" }, { "raise": "x" } ] }, { "name": "calm", "on": { "event": "y" }, "do": [ { "add": "n", "by": 1000000 } ] } ] }""");
        Assert.Null(sc.LastOverflow);
        sc.Raise("x");
        long dropped = sc.Overflows, n = sc.State.Counter("n");
        Assert.InRange(dropped, 1, 2);
        Assert.Contains("trigger 'echo'", sc.LastOverflow);
        // (Each round is two events, the counter's and the next "x".)
        Assert.InRange(n, sc.MaxEventsPerStep / 2, sc.MaxEventsPerStep / 2 + 1);
        // The next thing that happens has its own allowance.
        sc.Raise("y");
        Assert.Equal((dropped, n + 1000000L), (sc.Overflows, sc.State.Counter("n")));
    }

    [Fact]
    public void AFileWithoutScenarioStateTakesEverythingBackToItsStart()
    {
        // A file from a game that had no scenario: no block.
        var plain = ScenarioKit.Flat();
        plain.Spawn("walker", new(2, 1, 4));
        plain.Spawn("other", new(4, 1, 20));
        byte[] file = ScenarioKit.Saved(plain.World);

        // A scenario that was set up and nothing else.
        byte[] start = Block(ScenarioSaveTests.Build(populate: false));

        var played = ScenarioSaveTests.Build(populate: true);
        var sc = played.Scenario;
        for (int i = 0; i < 1500; i++) ScenarioSaveTests.Play(played, turns: false);
        sc.Resolve(ScenarioOutcome.Lost, "played");
        sc.Clock.Paused = true;
        Assert.True(sc.State.Counter("hits") > 0 && sc.Objectives.StageIndex == 1 && sc.Triggers["trap"].Fired > 0 && sc.Timers["bell"].Fired > 0);

        int loaded = 0;
        var log = sc.Log();
        sc.Loaded += () => loaded++;
        WorldSerializer.LoadInto(played.World, new MemoryStream(file));
        Assert.Empty(log);
        Assert.Empty(sc.LoadMismatches);
        Assert.False(sc.LoadPending);
        Assert.Equal((0L, "06:00", false), (sc.Clock.Ticks, sc.Clock.TimeText, sc.Clock.Paused));
        Assert.Equal((ScenarioOutcome.None, ""), (sc.Outcome, sc.OutcomeReason));
        Assert.All(sc.State.Counters, c => Assert.Equal(0, c.Value));
        Assert.Equal(0, sc.State.CountTagged("walker"));
        Assert.All(sc.Triggers.All, t => Assert.Equal((0L, 0L, true), (t.Fired, t.ReadyAt, t.Enabled)));
        Assert.Equal(-1, sc.Objectives.StageIndex);
        Assert.Equal(ObjectiveState.Hidden, sc.Objectives["walk"].State);
        Assert.Equal((true, 42L, 0L), (sc.Timers["beat"].Running, sc.Timers.Left("beat"), sc.Timers["beat"].Fired));
        Assert.False(sc.Timers.IsRunning("fuse"));

        Assert.Equal(start, Block(played));
        // (Zones are level data; where a load clears them, the game sets them again.)
        played.Zone("strip", new(8, 1, 0), new(10, 1, 31));
        played.Zone("yard", new(14, 1, 2), new(22, 1, 12));
        var fresh = ScenarioSaveTests.Build(populate: true);

        // Loaded was told when the file was in place, and from there the two play alike.
        Assert.Equal(1, loaded);
        played.Scenario.State.Tag(played.Agents[0], "walker");
        Assert.Equal(1, loaded);
        for (int i = 0; i < 300; i++) { played.Scenario.Sim.Step(); fresh.Step(); }
        Assert.Equal(Block(fresh), Block(played));
        Assert.True(sc.Clock.Ticks == 300 && sc.Objectives.StageIndex == 0);
    }

    [Fact]
    public void WhatTheWorldDoesWhileAFileIsPutInPlaceSetsOffNoRules()
    {
        Simulation Make()
        {
            var sim = ScenarioKit.Flat();
            var sc = sim.Scenario;
            sc.LoadJson("""
            { "counters": { "modes": 0, "lamps": 0, "turns": 0 },
              "triggers": [
                { "name": "mode", "on": { "mode": "*" }, "do": [ { "add": "modes" } ] },
                { "name": "turn", "on": { "turn": "start" }, "do": [ { "add": "turns" } ] },
                { "name": "lamp", "on": { "entity": "lamp", "state": "on" }, "do": [ { "add": "lamps" } ] } ] }
            """);
            return sim;
        }
        var first = Make();
        first.Spawn("a", new(2, 1, 2));
        var lamp = first.World.Entities.SpawnOnFace("lamp", new(2, 1, 9), Axis.Z)!;
        first.EnterTurnMode();
        lamp.Set(StateKeys.On, false);
        first.Step();
        Assert.Equal((1L, 1L, 1L), (first.Scenario.State.Counter("modes"), first.Scenario.State.Counter("turns"), first.Scenario.State.Counter("lamps")));
        byte[] file = ScenarioKit.Saved(first.World);

        var second = Make(); // in real time, no lamp: the load changes the mode and brings the lamp
        var log = second.Scenario.Log();
        WorldSerializer.LoadInto(second.World, new MemoryStream(file));
        Assert.Equal(TimeMode.TurnBased, second.Mode);
        Assert.Empty(log);
        Assert.True(file.AsSpan().SequenceEqual(ScenarioKit.Saved(second.World)));
        second.Step();
        Assert.Empty(log);
        // From here on it is play again.
        second.LeaveTurnMode();
        Assert.Equal(2, second.Scenario.State.Counter("modes"));
    }

    // ---- 5. a handler that throws leaves nothing stuck ----

    [Theory]
    [InlineData("FlagChanged")]
    [InlineData("CounterChanged")]
    [InlineData("Timers.Fired")]
    [InlineData("Entered")]
    [InlineData("Objectives.Changed")]
    [InlineData("StageChanged")]
    [InlineData("Triggers.Fired")]
    [InlineData("action")]
    [InlineData("condition")]
    [InlineData("cell test")]
    [InlineData("event Timer")]
    [InlineData("event Probe")]
    public void AfterAHandlerThrewTheScenarioCarriesOn(string where)
    {
        bool armed = false;
        int thrown = 0;
        var sim = Wired(populate: true, (_, at) =>
        {
            if (!armed || at != where) return;
            thrown++;
            throw new Interference();
        });
        var sc = sim.Scenario;
        var twin = Wired(populate: true, (_, _) => { });

        for (int i = 0; i < 200; i++) { ScenarioSaveTests.Play(sim, false); ScenarioSaveTests.Play(twin, false); }
        armed = true;
        int steps = 0;
        while (thrown < 5 && steps < 1500)
        {
            steps++;
            try { ScenarioSaveTests.Play(sim, false); }
            catch (Interference)
            {
                // Told to the caller; nothing is stuck: no event is "current", and the next thing is handled.
                Assert.Equal(-1, sc.Current.Agent);
                Assert.Equal("", sc.Current.Name);
            }
        }
        Assert.InRange(thrown, 1, 5);
        armed = false;

        // What was waiting when it threw is handled now; then the queue is empty and a save round-trips.
        sc.Raise("after");
        Idle(sc);
        long overflows = sc.Overflows;
        for (int i = 0; i < 600; i++) ScenarioSaveTests.Play(sim, false);
        Idle(sc);
        Assert.Equal(overflows, sc.Overflows);
        Assert.True(sc.Timers["beat"].Fired > twin.Scenario.Timers["beat"].Fired); // time went on
        byte[] file = ScenarioKit.Saved(sim.World);
        var again = Wired(populate: false, (_, _) => { });
        WorldSerializer.LoadInto(again.World, new MemoryStream(file));
        Assert.True(file.AsSpan().SequenceEqual(ScenarioKit.Saved(again.World)));
    }

    [Fact]
    public void ACellTestThatThrowsLeavesTheProbeToBeCountedAgain()
    {
        var sim = ScenarioKit.Flat();
        sim.Zone("pad", new(4, 1, 4), new(7, 1, 7));
        var sc = sim.Scenario;
        int calls = 0;
        bool broken = true;
        sc.Probes.RegisterEvaluator("fussy", (w, cell, _) =>
        {
            if (broken && ++calls == 7) throw new Interference();
            return w.GetFill(cell).Amt == 0;
        });
        var probe = sc.Probes.Add(new Probe("clear", "pad", "fussy"));
        Assert.Throws<Interference>(() => sim.Step());
        broken = false;
        sim.Step();
        Assert.Equal((16, 0, true), (probe.Total, probe.Left, probe.Met));
    }

    // ---- 6. random play with handlers that interfere ----

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void RandomPlayWithHandlersThatInterfere(int seed)
    {
        var first = Chaos(seed, out string summary);
        Assert.Equal(first, Chaos(seed, out string again)); // and it is the same every time
        Assert.Equal(summary, again);
    }

    private static byte[] Chaos(int seed, out string summary)
    {
        var random = new Random(seed);
        var files = new List<byte[]>();
        int made = 0, did = 0, threw = 0, saved = 0, loaded = 0, depth = 0;
        var inZone = new Dictionary<(string, int), bool>();
        var wrong = new List<string>(); // (a failed assertion inside a listener could hide behind an interference thrown before it)
        Simulation sim = null!;

        void Interfere(Simulation s, string where)
        {
            var sc = s.Scenario;
            if (where == "Loaded") inZone.Clear();
            // Tests and conditions are asked a lot; they interfere rarely.
            int odds = where is "cell test" or "condition" ? 300 : 4;
            if (depth > 0 || random.Next(odds) != 0) return;
            depth++;
            try
            {
                did++;
                string timer = sc.Timers.All[random.Next(sc.Timers.All.Count)].Name;
                var trigger = sc.Triggers.All[random.Next(sc.Triggers.All.Count)];
                var objective = sc.Objectives.All[random.Next(sc.Objectives.All.Count)];
                void ChangeAZone()
                {
                    string zone = random.Next(3) switch { 0 => "strip", 1 => "yard", _ => "extra" };
                    if (random.Next(2) == 0) s.World.Zones.Remove(zone);
                    else
                    {
                        int x = random.Next(0, 20), z = random.Next(0, 20);
                        s.Zone(zone, new(x, 1, z), new(x + random.Next(1, 10), 1, z + random.Next(1, 10)));
                    }
                }
                switch (random.Next(24))
                {
                    case 0: sc.State.SetFlag("hot", random.Next(2) == 0); break;
                    case 1: sc.State.Add(random.Next(2) == 0 ? "hits" : "wild" + random.Next(3), random.Next(-2, 3)); break;
                    case 2: sc.Timers.Start(timer, random.Next(0, 90)); break;
                    case 3: if (random.Next(2) == 0) sc.Timers.Stop(timer); else sc.Timers.Pause(timer); break;
                    case 4: sc.Timers.Resume(timer); break;
                    case 5: sc.Objectives.Set(objective, (ObjectiveState)random.Next(6)); break;
                    case 6: sc.Objectives.SetProgress(objective, random.Next(0, 6)); break;
                    case 7: if (random.Next(2) == 0) sc.Objectives.NextStage(); else sc.Objectives.GoToStage(random.Next(2) == 0 ? "early" : "late"); break;
                    case 8: sc.Raise(random.Next(2) == 0 ? "bang" : "noise", s.Agents.Count > 0 ? s.Agents[0] : null, random.Next(5)); break;
                    case 9: trigger.Enabled = !trigger.Enabled; break;
                    case 10: sc.Triggers.Rearm(trigger.Name); break;
                    case 11: // add rules while rules run
                        if (made < 40)
                        {
                            int n = made++;
                            sc.Timers.Add(ScenarioTimer.After("made" + n, random.Next(0, 3), everySeconds: random.Next(0, 2), start: true));
                            sc.Objectives.Add(new Objective("made" + n) { Target = random.Next(0, 4), Required = false, Initial = (ObjectiveState)random.Next(3) });
                            sc.Triggers.Add(new Trigger("made" + n, n % 2 == 0 ? TriggerSource.Timer("made" + n) : TriggerSource.Event("noise"),
                                TriggerAction.Add("wild" + n % 3), TriggerAction.Progress("made" + n), TriggerAction.Raise(n % 5 == 0 ? "noise" : "quiet"))
                                { Cooldown = random.Next(0, 30), MaxFires = random.Next(0, 4), Priority = random.Next(3) });
                        }
                        break;
                    case 12: // remove a zone, or put one (back) somewhere else
                        ChangeAZone();
                        break;
                    case 13: if (s.Agents.Count > 0) s.Teleport(s.Agents[random.Next(s.Agents.Count)], new(random.Next(1, 30), 1, random.Next(1, 30))); break;
                    case 14: if (s.Agents.Count > 0) sc.State.SetTag(random.Next(s.Agents.Count), "stung", random.Next(2) == 0); break;
                    case 15: sc.Clock.Advance(random.Next(1, 200)); break;
                    case 16: sc.Clock.JumpTo(sc.Clock.Day + 1, random.Next(0, 3600)); break;
                    case 17: sc.Clock.Paused = random.Next(4) == 0; break;
                    case 18: case 19: // save, from inside whatever is going on: it must load into a game set up afresh and save back the same
                        if (random.Next(3) == 0) ChangeAZone(); // a zone changed just before the save
                        byte[] file = ScenarioKit.Saved(s.World);
                        saved++;
                        if (files.Count < 12) files.Add(file); else files[random.Next(files.Count)] = file;
                        {
                            var copy = Wired(populate: false, (_, _) => { });
                            WorldSerializer.LoadInto(copy.World, new MemoryStream(file));
                            Assert.True(file.AsSpan().SequenceEqual(ScenarioKit.Saved(copy.World)), $"seed {seed}: save {saved}, made in '{where}', came back differently");
                        }
                        break;
                    case 20: // load, from inside whatever is going on
                        if (files.Count > 0)
                        {
                            loaded++;
                            WorldSerializer.LoadInto(s.World, new MemoryStream(files[random.Next(files.Count)]));
                            if (random.Next(3) == 0) ChangeAZone(); // and one changed between the load and the next step
                        }
                        break;
                    case 21: sc.MaxEventsPerStep = random.Next(2) == 0 ? 1000 : random.Next(1, 40); break;
                    case 22: if (s.Mode == TimeMode.RealTime) s.EnterTurnMode(); else if (random.Next(2) == 0) s.LeaveTurnMode(); else s.EndTurn(); break;
                    default: threw++; throw new Interference();
                }
            }
            finally { depth--; }
        }

        sim = Wired(populate: true, Interfere);
        var sc = sim.Scenario;
        sc.State.DefineCounter("wild0"); sc.State.DefineCounter("wild1"); sc.State.DefineCounter("wild2");
        sc.Zones.Entered += (z, a) =>
        {
            if (inZone.TryGetValue((z.Name, a.Id), out bool was) && was) wrong.Add($"seed {seed}: {a.Name} entered {z.Name} twice");
            inZone[(z.Name, a.Id)] = true;
        };
        sc.Zones.Left += (z, a) =>
        {
            if (inZone.TryGetValue((z.Name, a.Id), out bool was) && !was) wrong.Add($"seed {seed}: {a.Name} left {z.Name} twice");
            inZone[(z.Name, a.Id)] = false;
        };

        for (int step = 0; step < 1500; step++)
        {
            bool clean = true;
            try
            {
                // The player keeps things going whatever the handlers did.
                if (step % 5 == 0) sc.Raise("noise", null, step);
                if (step % 60 == 0) sc.Clock.Paused = false;
                if (step % 90 == 0) sim.Zone("strip", new(8, 1, 0), new(10, 1, 31));
                if (sim.Agents.Count >= 2) ScenarioSaveTests.Play(sim, sim.Mode == TimeMode.TurnBased);
                else sim.Step();
            }
            catch (Interference) { clean = false; }
            Assert.Empty(wrong);
            Assert.Equal(-1, sc.Current.Agent);
            // Whatever threw, everything was handled; only after a load do events wait, for the next step.
            if (clean || !sc.LoadPending) Assert.True(sc.QueueCount == 0 || sc.LoadPending, $"seed {seed}: {sc.QueueCount} events left waiting after step {step}");
            Assert.True(sc.Clock.Ticks >= 0 && sc.Clock.ClockTicks >= 0);
            if (step % 250 == 249)
            {
                byte[] file = ScenarioKit.Saved(sim.World);
                var copy = Wired(populate: false, (_, _) => { });
                WorldSerializer.LoadInto(copy.World, new MemoryStream(file));
                Assert.True(file.AsSpan().SequenceEqual(ScenarioKit.Saved(copy.World)), $"seed {seed}: the save after step {step} came back differently");
            }
        }
        summary = $"did {did}, threw {threw}, saved {saved}, loaded {loaded}, made {made}, overflows {sc.Overflows}, ticks {sc.Clock.Ticks}";
        Assert.True(did > 100 && threw > 0 && saved > 3, $"seed {seed}: {summary}");
        return ScenarioKit.Saved(sim.World);
    }
}
