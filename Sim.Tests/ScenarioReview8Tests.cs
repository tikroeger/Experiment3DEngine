using System.Text;
using Sim;
using Sim.Scenarios;
using static Sim.Tests.LoadFixTests;
namespace Sim.Tests;
public class ScenarioReview8Tests
{
    static void Note(string s) { }
    static byte[] Raw(World w) => Unzip(Saved(w));
    static void Listen(Simulation s, string who)
    {
        if (who == "log") s.Scenario.EventRaised += _ => { };
        if (who == "timers") s.Scenario.Timers.Fired += _ => { };
    }
    // a beat nobody but a listener hears, and a stage that waits for something no event tells
    [Theory]
    [InlineData("1t", "ticks >= 5", "log")] [InlineData("1t", "ticks >= 5", "timers")] [InlineData("1t", "count(hall) > 0", "log")] [InlineData("1s", "ticks >= 60", "log")] [InlineData("1s", "ticks >= 60", "timers")] [InlineData("1s", "time >= 05:01", "log")]
    public void AStageByTimeWithABeatNobodyHears(string beat, string when, string who)
    {
        string Play(string l)
        {
            var s = ScenarioKit.Flat(); s.Zone("hall", new(0, 1, 0), new(8, 3, 8)); var a = s.Spawn("a", new(20, 1, 20));
            s.Scenario.LoadJson($$"""{ "clock":{"rate":1,"time":"05:00"},"timers":[{"name":"beat","after":"{{beat}}","every":"{{beat}}","start":true}],"stages":[{"name":"s0","advanceWhen":"{{when}}"},{"name":"s1"}] }""");
            Listen(s, l); int at = -1; for (int i = 1; i <= 4000; i++) { if (i == 10) s.Teleport(a, new(2, 1, 2)); s.Step(); if (at < 0 && s.Scenario.Objectives.CurrentStage?.Name == "s1") at = i; }
            return $"s1 at step {at}";
        }
        string x = Play("none"), y = Play(who); Note($"beat {beat}, {when}, {who}: without {x}, with {y}"); Assert.Equal(x, y);
    }
    // an entity changes with no rule about entities; a stage waits for time
    [Fact]
    public void AStageByTimeAndALampSwitched()
    {
        string Play(string l)
        {
            var s = ScenarioKit.Flat(); var lamp = s.World.Entities.SpawnOnFace("lamp", new(4, 1, 9), Axis.Z)!;
            s.Scenario.LoadJson("""{ "stages":[{"name":"s0","advanceWhen":"ticks >= 50"},{"name":"s1"}] }"""); Listen(s, l); int at = -1;
            for (int i = 1; i <= 300; i++) { s.Step(); if (i == 100) lamp.Set(StateKeys.On, !lamp.IsOn); if (at < 0 && s.Scenario.Objectives.CurrentStage?.Name == "s1") at = i; }
            return $"s1 at step {at}";
        }
        string x = Play("none"), y = Play("log"); Note($"lamp: without {x}, with {y}"); Assert.Equal(x, y);
    }
    // an autosave from a listener that hears of somebody; the loaded game is stepped as often as the first
    // (Not the cases "spawn", "spawn, settling", "raise in AfterAgents 50" and "raise in BeforeAgents": a save made by a
    // listener in the middle of a step, before the scenario's clock has ticked, goes on with the next step. DESIGN.md says so.)
    [Theory] [InlineData("take out between steps")] [InlineData("timer")]
    public void AnAutosaveInAListenerInTheStepLosesNoTime(string how)
    {
        bool present = !how.StartsWith("raise") && how != "timer";
        Simulation Make(bool agents)
        {
            var s = ScenarioKit.Flat(); if (agents) { s.Spawn("a", new(1, 1, 1)); s.Spawn("b", new(3, 1, 3)); }
            s.Scenario.LoadJson("""{ "counters":{"n":0},"timers":[{"name":"t","after":"13t"},{"name":"beat","after":"1s","every":"1s","start":true}],"triggers":[{"name":"r","on":{"tag":"present"},"do":[{"add":"n"}]},{"name":"q","on":{"event":"x"},"do":[{"add":"n"}]}] }"""); return s;
        }
        var a = Make(true); byte[]? f = null; bool on = false; a.AddSystem("m", how == "raise in BeforeAgents" ? StepPhase.BeforeAgents : StepPhase.AfterAgents, 50, _ => { if (on && how.StartsWith("raise")) { on = false; a.Scenario.Raise("x"); } });
        for (int i = 0; i < 20; i++) a.Step(); if (how.EndsWith("settling")) { a.EnterTurnMode(); }
        a.Scenario.EventRaised += e => { if (e.Name is "present" or "x" or "t") f ??= Saved(a.World); };
        if (how == "timer") a.Scenario.Timers.Start("t", 1); on = true; bool between = false; if (how.StartsWith("spawn")) a.Spawn("n", new(5, 1, 5)); if (how.StartsWith("take")) { a.TakeOut(a.Agents[0]); between = f != null; }
        if (how.EndsWith("settling")) a.EndTurn(); a.Step(); if (f == null) { a.Step(); } Assert.NotNull(f); var b = Make(false); Load(b.World, f!); if (between) b.Step();
        for (int i = 0; i < 30; i++) { a.Step(); b.Step(); } Note($"autosave, {how}: tick {a.Tick}/{b.Tick}, scenario clock {a.Scenario.Clock.Ticks}/{b.Scenario.Clock.Ticks}, n {a.Scenario.State.Counter("n")}/{b.Scenario.State.Counter("n")}");
        Assert.Equal((a.Tick, a.Scenario.Clock.Ticks, a.Scenario.State.Counter("n")), (b.Tick, b.Scenario.Clock.Ticks, b.Scenario.State.Counter("n")));
    }
    [Theory] [InlineData(5, 6)] [InlineData(5, 7)] [InlineData(6, 7)] [InlineData(6, 9)] [InlineData(7, 9)] [InlineData(12, 20)]
    public void TheAuthorsLevelWithOtherTimes(int ticks, int lampAt)
    {
        string Play(string l)
        {
            var s = ScenarioKit.Flat(); var lamp = s.World.Entities.SpawnOnFace("lamp", new(4, 1, 9), Axis.Z)!; s.Scenario.RegisterAction("lamp", (_, _, _) => lamp.Set(StateKeys.On, !lamp.IsOn));
            s.Scenario.LoadJson("""{ "counters":{"n":0},"stages":[{"name":"s0","advanceWhen":"ticks >= TT"},{"name":"s1"}],"triggers":[{"name":"loop","on":{"event":"x"},"do":[{"call":"lamp"},{"add":"n"}]}] }""".Replace("TT", ticks.ToString())); Listen(s, l); int at = -1; bool was = lamp.IsOn;
            for (int i = 1; i <= 30; i++) { s.Step(); if (i == lampAt) lamp.Set(StateKeys.On, true); if (at < 0 && s.Scenario.Objectives.CurrentStage?.Name == "s1") at = i; } return $"s1 at step {at}, lamp was {was}";
        }
        string x = Play("none"), y = Play("log"); Note($"ticks {ticks}, lamp at {lampAt}: without {x}, with {y}"); Assert.Equal(x, y);
    }
    // a newcomer is noted; a verb is told to a listener only; then a flag is set, before the next step
    [Fact]
    public void ANewcomerAndAVerb()
    {
        string Play(bool log)
        {
            var s = ScenarioKit.Flat(); var sc = s.Scenario; var a = s.Spawn("a", new(4, 1, 8)); var lever = s.World.Entities.SpawnOnFace("lamp", new(4, 1, 9), Axis.Z)!;
            sc.LoadJson("""{ "flags":{"ready":false},"counters":{"early":0,"late":0},"triggers":[{"name":"e","on":{"tag":"present"},"if":"not ready","do":[{"add":"early"}]},{"name":"l","on":{"tag":"present"},"if":"ready","do":[{"add":"late"}]}] }"""); if (log) sc.EventRaised += _ => { }; s.Step();
            long e0 = sc.State.Counter("early"); s.Spawn("n", new(6, 1, 6));
            var ev = (Action<Agent, Entity, string>?)typeof(Simulation).GetField("Interacted", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(s); ev?.Invoke(a, lever, "look");
            sc.State.SetFlag("ready", true); s.Step(); return $"early {sc.State.Counter("early") - e0} late {sc.State.Counter("late")}";
        }
        string x = Play(false), y = Play(true); Note($"newcomer and verb: without {x}, with {y}"); Assert.Equal(x, y);
    }
    // ---- present, told once ----
    static Simulation Hall(List<string>? told, bool agents = true)
    {
        var s = ScenarioKit.Flat(); s.Zone("hall", new(0, 1, 0), new(8, 3, 8)); if (agents) { s.Spawn("a", new(1, 1, 1)); s.Spawn("b", new(2, 1, 1)); }
        s.Scenario.LoadJson("""{ "counters":{"back":0,"lost":0,"red":0},"triggers":[{"name":"b","on":{"tag":"present"},"if":"event.value == 1","do":[{"add":"back"}]},{"name":"l","on":{"tag":"present"},"if":"event.value == 0","do":[{"add":"lost"}]},{"name":"r","on":{"tag":"present"},"if":"event.value == 1 and tagged('red')","do":[{"add":"red"}]}] }""");
        if (told != null) s.Scenario.EventRaised += e => { if (e.Kind == ScenarioEventKind.Tag && e.Name == "present") told.Add($"{e.Agent}:{e.Value}"); }; return s;
    }
    static (long, long, long) C(Simulation s) => (s.Scenario.State.Counter("back"), s.Scenario.State.Counter("lost"), s.Scenario.State.Counter("red"));
    [Theory] [InlineData(false)] [InlineData(true)]
    public void PresentIsToldOnce(bool save)
    {
        var told = new List<string>(); var s = Hall(told); s.Step(); s.Step(); told.Clear(); var c0 = C(s);
        Simulation Again() { if (!save) return s; var f = Saved(s.World); var t = Hall(told, false); int n = told.Count; Load(t.World, f); Assert.Equal(n, told.Count); Assert.Equal(Unzip(f), Raw(t.World)); return t; }
        var x = s.Spawn("n", new(5, 1, 5)); Assert.Empty(told); s = Again(); x = s.AgentById(x.Id)!; s.Scenario.State.Tag(x, "red"); s.Step(); s.Step(); Assert.Equal([$"{x.Id}:1"], told);
        s = Again(); s.Step(); s.Despawn(s.AgentById(x.Id)!); s = Again(); s.Step(); s.Step(); Assert.Equal([$"{x.Id}:1", $"{x.Id}:0"], told);
        told.Clear(); var y = s.Spawn("y", new(5, 1, 5)); s = Again(); y = s.AgentById(y.Id)!; s.Despawn(y); s = Again(); s.Step(); Assert.Equal([$"{y.Id}:1", $"{y.Id}:0"], told);
        told.Clear(); var z = s.Spawn("z", new(5, 1, 5)); s.TakeOut(z); s = Again(); s.Despawn(s.AgentById(z.Id)!); s = Again(); s.Step(); Assert.Equal([$"{z.Id}:1", $"{z.Id}:0"], told);
        var c = C(s); Note($"told once, save {save}: back {c.Item1 - c0.Item1} lost {c.Item2 - c0.Item2} red {c.Item3 - c0.Item3}"); Assert.Equal((3L, 3L), (c.Item1 - c0.Item1, c.Item2 - c0.Item2));
    }
    // spawned from inside: a rule, a listener, a system of the step, AgentSpawned itself
    [Theory] [InlineData("rule")] [InlineData("listener")] [InlineData("before")] [InlineData("after")] [InlineData("world")] [InlineData("spawned")]
    public void PresentIsToldOnceFromInside(string where)
    {
        var told = new List<string>(); int k = 0; Simulation s = null!; Agent? n = null;
        void Both() { n = s.Spawn("n", new(5, 1, 5)); if (k == 0) s.Despawn(n); }
        for (k = 0; k < 2; k++)
        {
            s = Hall(told); bool on = false; s.Scenario.RegisterAction("both", (_, _, _) => Both()); s.Scenario.LoadJson("""{ "triggers":[{"name":"x","on":{"event":"x"},"do":[{"call":"both"}]}] }"""); s.Step(); told.Clear();
            s.Scenario.EventRaised += e => { if (where == "listener" && e.Name == "x") Both(); };
            void At(string w, StepPhase p, int o) => s.AddSystem(w, p, o, _ => { if (on && where == w) { on = false; Both(); } });
            At("before", StepPhase.BeforeAgents, 5); At("after", StepPhase.AfterAgents, 200); At("world", StepPhase.AfterWorld, 200); s.AgentSpawned += a => { if (on && where == "spawned") { on = false; Both(); } };
            on = true; if (where == "rule") s.Scenario.Raise("x"); if (where == "listener") { s.Scenario.LoadJson("""{ "flags":{"q":false} }"""); s.Scenario.Raise("x"); if (told.Count == 0 && n == null) Both(); } if (where == "spawned") s.Spawn("first", new(6, 1, 6));
            for (int i = 0; i < 12; i++) s.Step(); var mine = told.Where(t => t.StartsWith(n!.Id + ":")).ToList(); Note($"{where} gone {k == 0}: {string.Join(" ", told)} (n {n!.Id})");
            Assert.Equal(k == 0 ? [$"{n!.Id}:1", $"{n.Id}:0"] : [$"{n!.Id}:1"], mine); Assert.Equal(told.Count, told.Distinct().Count());
        }
    }
    [Fact]
    public void SpawningAThousandBeforeTheFirstStep()
    {
        var s = ScenarioKit.Flat(); var sc = s.Scenario; sc.LoadJson("""{ "counters":{"n":0},"triggers":[{"name":"b","on":{"tag":"present"},"do":[{"add":"n"}]}] }"""); for (int i = 0; i < 3000; i++) s.Spawn("a", new(1 + i % 28, 1, 1 + i / 28 % 28));
        var f = Saved(s.World); var w = System.Diagnostics.Stopwatch.StartNew(); s.Step(); Note($"3000 newcomers told in {w.ElapsedMilliseconds} ms, n {sc.State.Counter("n")}, overflows {sc.Overflows}"); Assert.Equal((3000L, 0L), (sc.State.Counter("n"), sc.Overflows));
        var t = ScenarioKit.Flat(); t.Scenario.LoadJson("""{ "counters":{"n":0},"triggers":[{"name":"b","on":{"tag":"present"},"do":[{"add":"n"}]}] }"""); Load(t.World, f); t.Step(); Assert.Equal(3000L, t.Scenario.State.Counter("n"));
    }
    // a listener attached or removed between the noting of a change and its telling, and a save there
    [Theory] [InlineData("attach", false)] [InlineData("remove", false)] [InlineData("attach", true)] [InlineData("remove", true)] [InlineData("rule", false)] [InlineData("rule", true)]
    public void BetweenNotingAndTelling(string what, bool rules)
    {
        (string, byte[], byte[]) Play(bool act)
        {
            var s = ScenarioKit.Flat(); Action<ScenarioEvent> l = _ => { }; byte[]? mid = null; bool armed = false; var es = s.World.Entities; Entity lamp = es.SpawnOnFace("lamp", new(4, 1, 9), Axis.Z)!; lamp.Set(StateKeys.On, false);
            // the game's own, heard before the scenario's telling
            es.StateChanged += (_, _) => { if (!armed) return; armed = false; if (act) { if (what == "attach") s.Scenario.EventRaised += l; if (what == "remove") s.Scenario.EventRaised -= l; } if (what == "rule") s.Scenario.LoadJson("""{ "triggers":[{"name":"new","on":{"entity":"lamp","state":"on"},"do":[{"add":"m"}]}] }"""); mid = Saved(s.World); };
            string json = """{ "counters":{"n":0,"m":0},"stages":[{"name":"s0","advanceWhen":"ticks >= 5"},{"name":"s1"}],"triggers":[{"name":"x","on":{"event":"x"},"do":[{"add":"n"}]}RULE] }""".Replace("RULE", rules ? """,{"name":"r","on":{"entity":"lamp","state":"on"},"do":[{"add":"m"}]}""" : "");
            s.Scenario.LoadJson(json); if (act && what is "remove" or "rule") { if (act) s.Scenario.EventRaised += l; }
            for (int i = 0; i < 7; i++) s.Step(); armed = true; lamp.Set(StateKeys.On, true); s.Scenario.Raise("x"); s.Step(); s.Step(); var sc = s.Scenario;
            string end = $"n {sc.State.Counter("n")} m {sc.State.Counter("m")} stage {sc.Objectives.CurrentStage?.Name}"; var t = ScenarioKit.Flat(); t.Scenario.LoadJson(json); if (what == "rule") t.Scenario.LoadJson("""{ "triggers":[{"name":"new","on":{"entity":"lamp","state":"on"},"do":[{"add":"m"}]}] }"""); Load(t.World, mid!); t.Scenario.Clock.Advance(0); t.Scenario.Raise("x"); t.Step(); t.Step();
            return (end, Raw(s.World), Raw(t.World));
        }
        var a = Play(false); var b = Play(true); Note($"{what}, rules {rules}: {a.Item1} | {b.Item1} | same {a.Item2.AsSpan().SequenceEqual(b.Item2)} after a load {a.Item3.AsSpan().SequenceEqual(a.Item2)} {b.Item3.AsSpan().SequenceEqual(b.Item2)}");
        Assert.Equal(a.Item1, b.Item1); Assert.Equal(a.Item2, b.Item2); Assert.Equal(a.Item2, a.Item3); Assert.Equal(b.Item2, b.Item3);
    }

    // ---- not the reviewer's ----

    /// <summary>A stage that waits for a time is left at that time, whoever listens and whatever else happens.</summary>
    [Theory]
    [InlineData("ticks >= 50", 50)]
    [InlineData("seconds >= 2", 120)]
    [InlineData("time >= 05:01", 60)]
    [InlineData("left(fuse) <= 1", 120)]
    [InlineData("count(hall) > 0", 31)]
    public void AStageThatWaitsForATimeIsLeftAtThatTime(string when, int step)
    {
        foreach (string who in new[] { "none", "log", "timers" })
        {
            var s = ScenarioKit.Flat(); s.Zone("hall", new(0, 1, 0), new(8, 3, 8)); var a = s.Spawn("a", new(20, 1, 20));
            s.Scenario.LoadJson($$"""{ "clock":{"rate":60,"time":"05:00"},"timers":[{"name":"fuse","after":"3s","start":true}],"stages":[{"name":"s0","advanceWhen":"{{when}}"},{"name":"s1"}] }""");
            Listen(s, who); int at = -1;
            for (int i = 1; i <= 300; i++) { if (i == 31) s.Teleport(a, new(2, 1, 2)); s.Step(); if (at < 0 && s.Scenario.Objectives.CurrentStage?.Name == "s1") at = i; }
            Assert.Equal((who, step), (who, at));
        }
    }

    /// <summary>While the clock stands and nothing happens, the stages are not looked at; a save in between plays on the same.</summary>
    [Fact]
    public void AStageByTimeAfterASaveAndWithThePausedClock()
    {
        const string J = """{ "stages":[{"name":"s0","advanceWhen":"ticks >= 50"},{"name":"s1"}] }""";
        var a = ScenarioKit.Flat(); a.Scenario.LoadJson(J); for (int i = 0; i < 49; i++) a.Step();
        var b = ScenarioKit.Flat(); b.Scenario.LoadJson(J); Load(b.World, Saved(a.World));
        a.Scenario.Clock.Paused = b.Scenario.Clock.Paused = true; for (int i = 0; i < 5; i++) { a.Step(); b.Step(); }
        Assert.Equal("s0", a.Scenario.Objectives.CurrentStage?.Name);
        a.Scenario.Clock.Paused = b.Scenario.Clock.Paused = false; a.Step(); b.Step();
        Assert.Equal(("s1", "s1"), (a.Scenario.Objectives.CurrentStage?.Name, b.Scenario.Objectives.CurrentStage?.Name));
        Assert.Equal(Raw(a.World), Raw(b.World));
    }

    /// <summary>I4: what a newcomer sets off lets time pass beyond the target of a jump made right after the spawn.</summary>
    [Theory] [InlineData(false)] [InlineData(true)]
    public void AJumpWhoseTargetHasPassedMeanwhileDoesNothing(bool beyond)
    {
        var s = ScenarioKit.Flat(); var sc = s.Scenario; sc.RegisterAction("wait", (x, _, a) => x.Clock.Advance(long.Parse(a!)));
        sc.LoadJson("""{ "clock":{"rate":60,"time":"05:00"},"counters":{"days":0},"triggers":[{"name":"greet","on":{"tag":"present"},"if":"event.value == 1","do":[{"call":"wait","arg":"600"}]},{"name":"day","on":{"day":"start"},"do":[{"add":"days"}]}] }""");
        s.Step(); long before = sc.Clock.TimeOfDay;
        s.Spawn("n", new(5, 1, 5));
        // The greeting takes ten clock minutes. A jump to five minutes from now has passed by then; one to an hour from now has not.
        long target = before + (beyond ? 300 : 3600);
        sc.Clock.JumpTo(1, target);
        Assert.Equal(beyond ? before + 600 : target, sc.Clock.TimeOfDay);
        // A time that lies behind when it is asked for is still the caller's mistake.
        Assert.Throws<ArgumentException>(() => sc.Clock.JumpTo(1, before));
        sc.Clock.JumpTo(2, 0);
        Assert.Equal((2, 1L), (sc.Clock.Day, sc.State.Counter("days")));
    }
}
