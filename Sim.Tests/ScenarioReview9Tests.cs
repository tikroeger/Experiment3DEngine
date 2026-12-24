using System.Diagnostics;
using Sim;
using Sim.Scenarios;
using static Sim.Tests.LoadFixTests;
namespace Sim.Tests;
public class ScenarioReview9Tests
{
    const string Who = "new";
    static void Note(string s) { }
    static byte[] Raw(World w) => Unzip(Saved(w));
    static Simulation Make(string json, bool log = false, int agents = 0)
    {
        var s = ScenarioKit.Flat(); s.Zone("hall", new(0, 1, 0), new(8, 3, 8)); s.Scenario.RegisterAction("wait", (sc, _, a) => sc.Clock.Advance(long.Parse(a!)));
        for (int i = 0; i < agents; i++) s.Spawn("a" + i, new(20, 1, 1 + i)); s.Scenario.LoadJson(json); if (log) s.Scenario.EventRaised += _ => { }; return s;
    }
    static List<string> Stages(Simulation s) { var l = new List<string>(); s.Scenario.Objectives.StageChanged += (a, b) => l.Add($"{b?.Name ?? "end"}@{s.Scenario.Clock.Ticks}/{s.Scenario.Clock.TimeText}"); return l; }

    [Fact]
    public void Cost()
    {
        foreach (var (name, when, fail) in new[] {
            ("none", "", ""), ("ticks", "ticks >= 100000000", ""), ("count zone", "count(hall, 'party') > 60", ""),
            ("several", "count(hall, 'party') > 60 and agents('present') < 2 or count(yard) > 70 or count(hall, 'present', 'party') > 80", "agents('party', 'present') == 0 or time >= 23:59 and count(yard, 'team:1') > 60"),
            ("entities", "entity_is(door, open) or entity_value(gate, level) > 3", ""), ("tagged zone, flags, text", "x == 'b' or c > 9 and f or done(o1) or fired(t) > 3 or running(far)", "") })
        {
            var w = new World(MaterialTable.CreateDefault()); w.SetSolidBox(new(0, 0, 0), new(127, 0, 127), w.Materials.Id("stone")); var s = ScenarioKit.Flat(); var sc = s.Scenario;
            s.World.Zones.Set(new Zone("hall", Enumerable.Range(0, 12).Select(i => Box3.Of(new(i * 2, 1, 0), new(i * 2 + 1, 6, 31))).ToArray())); s.Zone("yard", new(0, 1, 0), new(31, 5, 31));
            for (int i = 0; i < 50; i++) { var a = s.Spawn("a" + i, new(1 + i % 25, 1, 3 + i / 25)); if (i % 2 == 0) sc.State.Tag(a, "party"); }
            for (int i = 0; i < 200; i++) s.World.Entities.SpawnOnFace("lamp", new(1 + i % 28, 1, 5 + i / 28), Axis.Z);
            string st(int i) => $$"""{"name":"s{{i}}"{{(when != "" ? $",\"advanceWhen\":\"{when}\"" : "")}}{{(fail != "" ? $",\"failWhen\":\"{fail}\"" : "")}}}""";
            sc.LoadJson($$"""{ "flags":{"f":false},"counters":{"c":0},"texts":{"x":"a"},"objectives":[{"name":"o1","required":false}],"timers":[{"name":"far","after":"9000s"}],"triggers":[{"name":"t","on":{"event":"x"},"do":[{"add":"c"}]}],"stages":[{{string.Join(",", Enumerable.Range(0, 5).Select(st))}}] }""");
            for (int i = 0; i < 2000; i++) sc.Step(true); double best = 1e9; long al = GC.GetAllocatedBytesForCurrentThread(); for (int k = 0; k < 7; k++) { long t = Stopwatch.GetTimestamp(); for (int i = 0; i < 3000; i++) sc.Step(true); best = Math.Min(best, Stopwatch.GetElapsedTime(t).TotalMicroseconds / 3000); }
            Note($"cost {name}: {best:0.00} us per step, {(GC.GetAllocatedBytesForCurrentThread() - al) / 21000.0:0.#} bytes");
        }
    }
    [Theory] [InlineData(200)] [InlineData(3000)]
    public void CostOfNamingAnEntity(int n)
    {
        var s = ScenarioKit.Flat(); var sc = s.Scenario; int k = 0; for (int y = 0; k < n; y++) for (int x = 1; x < 30 && k < n; x++) for (int z = 1; z < 30 && k < n; z++) if (s.World.Entities.Spawn("key", new(x, 1, z)) != null) k++; else { n = k; break; }
        sc.LoadJson("""{ "stages":[{"name":"s0","advanceWhen":"entity_is(gate, open)"},{"name":"s1"}] }"""); for (int i = 0; i < 2000; i++) sc.Step(true); double best = 1e9; long al = GC.GetAllocatedBytesForCurrentThread(); for (int j = 0; j < 7; j++) { long t = Stopwatch.GetTimestamp(); for (int i = 0; i < 500; i++) sc.Step(true); best = Math.Min(best, Stopwatch.GetElapsedTime(t).TotalMicroseconds / 500); }
        Note($"entity_is(gate, open) among {s.World.Entities.All.Count()} entities: {best:0.0} us per step, {(GC.GetAllocatedBytesForCurrentThread() - al) / 3500.0:0.#} bytes");
    }
    [Fact]
    public void WhichStep()
    {
        void Do(string what, string json, Action<Simulation> go) { foreach (bool log in new[] { false, true }) { var s = Make(json, log, 2); var l = Stages(s); s.Step(); go(s); Note($"{what}{(log ? " (log)" : "")}: {string.Join(" ", l.TakeLast(12))} n {s.Scenario.State.Counter("n")} ticks {s.Scenario.Clock.Ticks} {s.Scenario.Clock.TimeText} day {s.Scenario.Clock.Day} over {s.Scenario.Overflows}"); } }
        void Steps(Simulation s, int n) { for (int i = 0; i < n; i++) s.Step(); }
        const string head = "\"clock\":{\"rate\":1,\"time\":\"22:00\"},\"counters\":{\"n\":0}";
        string S(string a, string extra = "", string b = "") => $$"""{ {{head}},"stages":[{"name":"s0","advanceWhen":"{{a}}"},{"name":"s1"{{(b == "" ? "" : $",\"advanceWhen\":\"{b}\"")}}},{"name":"s2"}]{{extra}} }""";
        Do("steps, ticks >= 50", S("ticks >= 50"), s => Steps(s, 100));
        Do("timer in the same step, rule asks the stage", S("ticks >= 60", ""","timers":[{"name":"t","after":"60t","start":true}],"triggers":[{"name":"r","on":{"timer":"t"},"if":"stage == 's0'","do":[{"add":"n"}]},{"name":"q","on":{"stage":"s1"},"do":[{"add":"n","by":10}]}]"""), s => Steps(s, 100));
        Do("timer whose rule moves the stage itself", S("ticks >= 60", ""","timers":[{"name":"t","after":"60t","start":true}],"triggers":[{"name":"r","on":{"timer":"t"},"do":[{"stage":"next"}]}]"""), s => Steps(s, 100));
        Do("Advance(1000) past 50", S("ticks >= 50"), s => s.Scenario.Clock.Advance(1000));
        Do("Advance(1000) past 50, unheard beat 1s", S("ticks >= 50", ""","timers":[{"name":"b","after":"1s","every":"1s","start":true}]"""), s => s.Scenario.Clock.Advance(1000));
        Do("wait 1000 in a rule past 50, beat 1s", S("ticks >= 50", ""","timers":[{"name":"b","after":"1s","every":"1s","start":true}],"triggers":[{"name":"r","on":{"event":"x"},"do":[{"call":"wait","arg":"1000"},{"add":"n"}]}]"""), s => s.Scenario.Raise("x"));
        Do("window 23:00 slept over with Advance", S("time >= 23:00"), s => { s.Scenario.Clock.Advance(8 * 216000); Steps(s, 5); });
        Do("window 23:00 slept over with JumpTo", S("time >= 23:00"), s => { s.Scenario.Clock.JumpTo(2, 6 * 3600); Steps(s, 5); });
        Do("JumpTo past 23:00", S("time >= 23:00"), s => { s.Scenario.Clock.JumpTo(1, 23 * 3600 + 1800); });
        Do("day >= 2 with JumpTo", S("day >= 2"), s => { s.Scenario.Clock.JumpTo(2, 6 * 3600); });
        Do("both by time at once", S("ticks >= 50", "", "ticks >= 50"), s => Steps(s, 100));
        Do("the second was true before", S("ticks >= 50", "", "ticks >= 20"), s => Steps(s, 100));
        Do("paused", S("ticks >= 50"), s => { s.Scenario.Clock.Paused = true; Steps(s, 100); s.Scenario.Clock.Paused = false; Steps(s, 100); });
        Do("turns: thinking, then rounds", S("ticks >= 50"), s => { s.EnterTurnMode(); Steps(s, 200); for (int i = 0; i < 6; i++) { s.EndTurn(); s.Step(); } });
        Do("time runs fast, seen by step", S("time >= 23:00").Replace("\"rate\":1", "\"rate\":3600000"), s => Steps(s, 20));
        Do("failWhen by time, resolves", $$"""{ {{head}},"autoResolve":true,"stages":[{"name":"s0","failWhen":"ticks >= 50"},{"name":"s1"}],"triggers":[{"name":"l","on":{"outcome":"*"},"do":[{"add":"n"}]}] }""", s => { Steps(s, 100); Note("   outcome " + s.Scenario.Outcome); });
    }
    [Fact]
    public void AStoodStillClockAsksNobody()
    {
        int asked = 0; var s = ScenarioKit.Flat(); s.Spawn("a", new(3, 1, 3)); s.Spawn("b", new(5, 1, 3)); s.Scenario.RegisterCondition("ask", (_, _, _) => { asked++; return false; }); s.Scenario.LoadJson("""{ "stages":[{"name":"s0","advanceWhen":"ask()"},{"name":"s1"}] }"""); s.Step(); int a0 = asked;
        for (int i = 0; i < 100; i++) s.Step(); int real = asked - a0; s.Scenario.Clock.Paused = true; s.Step(); a0 = asked; for (int i = 0; i < 100; i++) s.Step(); int paused = asked - a0; s.Scenario.Clock.Paused = false; s.EnterTurnMode(); s.Step(); s.Step(); a0 = asked; for (int i = 0; i < 100; i++) s.Step();
        Note($"asked per 100 steps: real time {real}, paused {paused}, thinking {asked - a0}"); if (Who == "new") Assert.Equal((100, 0, 0), (real, paused, asked - a0));
    }
    [Theory] [InlineData("rule")] [InlineData("day and night")] [InlineData("rule and wait")] [InlineData("listener")]
    public void InACircle(string how)
    {
        string json = how switch
        {
            "day and night" => """{ "clock":{"rate":60,"time":"21:59"},"counters":{"n":0},"stages":[{"name":"day","advanceWhen":"time >= 22:00"},{"name":"night","advanceWhen":"time >= 06:00"},{"name":"over"}],"triggers":[{"name":"again","on":{"stage":"over"},"do":[{"stage":"day"}]}] }""",
            "rule and wait" => """{ "counters":{"n":0},"timers":[{"name":"b","after":"1s","every":"0.1s","start":true}],"stages":[{"name":"s0","advanceWhen":"ticks >= 50"},{"name":"s1"}],"triggers":[{"name":"again","on":{"stage":"s1"},"do":[{"call":"wait","arg":"600"},{"stage":"s0"}]}] }""",
            "listener" => """{ "counters":{"n":0},"stages":[{"name":"s0","advanceWhen":"ticks >= 50"},{"name":"s1"}] }""",
            _ => """{ "counters":{"n":0},"stages":[{"name":"s0","advanceWhen":"ticks >= 50"},{"name":"s1"}],"triggers":[{"name":"again","on":{"stage":"s1"},"do":[{"stage":"s0"}]}] }""",
        };
        var s = Make(json); if (how == "listener") s.Scenario.Objectives.StageChanged += (_, n) => { if (n?.Name == "s1") s.Scenario.Objectives.GoToStage("s0"); };
        for (int i = 0; i < 70; i++) s.Step(); long e = 0; s.Scenario.EventRaised += _ => e++; var w = Stopwatch.StartNew(); int n = 0; double worst = 0; while (n < 300 && w.Elapsed.TotalSeconds < 20) { var t = Stopwatch.StartNew(); s.Step(); worst = Math.Max(worst, t.Elapsed.TotalMilliseconds); n++; }
        var sc = s.Scenario; Note($"circle {how}: {n} steps, {w.Elapsed.TotalMilliseconds / n:0.000} ms each, worst {worst:0.0}, events per step {e / (double)n:0}, overflows {sc.Overflows}, stage {sc.Objectives.CurrentStage?.Name}, clock {sc.Clock.Ticks}, {sc.LastOverflow}");
        var f = Saved(s.World); var b = Make(json); if (how != "listener") { Load(b.World, f); s.Step(); b.Step(); s.Step(); b.Step(); Assert.Equal(Raw(s.World), Raw(b.World)); }
    }
    // what no event tells; without and with a listener, and saved and loaded just before it is noticed
    [Theory] [InlineData("count(hall) > 0", "teleport")] [InlineData("count(hall, 'team:3') > 0", "team")] [InlineData("agents('team:3') > 0", "team")] [InlineData("count(hall) > 1", "zone")] [InlineData("enabled(r)", "enable")] [InlineData("left(t) <= 3", "none")] [InlineData("running(t)", "start")] [InlineData("entity_is(lamp, on)", "lamp")] [InlineData("cells_left(p) > 5", "snow")] [InlineData("ticks >= 20", "none")]
    public void WhatNoEventTells(string when, string act)
    {
        string json = $$"""{ "probes":[{"name":"p","zone":"hall","test":"empty"}],"timers":[{"name":"t","after":"10s"STARTED}],"triggers":[{"name":"r","on":{"event":"x"},"enabled":false,"do":[]}],"stages":[{"name":"s0","advanceWhen":"{{when}}"},{"name":"s1"}] }""".Replace(",\"do\":[]", ",\"do\":[{\"raise\":\"y\"}]").Replace("STARTED", act == "none" ? ",\"start\":true" : "");
        string One(bool log, bool save)
        {
            var s = Make(json, log, 3); int at = -1; string during = "";
            void Lamp() => s.World.Entities.SpawnOnFace("lamp", new(4, 1, 9), Axis.Z)!.Set(StateKeys.On, false); Lamp(); if (act == "zone") s.Scenario.Sim.Teleport(s.Agents[0], new(12, 1, 3)); if (act == "team") s.Teleport(s.Agents[1], new(3, 1, 3));
            for (int i = 1; i <= 700; i++)
            {
                if (i == 10) switch (act)
                {
                    case "teleport": s.Teleport(s.Agents[0], new(3, 1, 3)); break; case "team": s.Agents[1].Team = 3; break; case "zone": s.Zone("hall", new(0, 1, 0), new(31, 3, 31)); break; case "enable": s.Scenario.Triggers["r"].Enabled = true; break; case "start": s.Scenario.Timers.Start("t"); break;
                    case "lamp": s.World.Entities.All.First().Set(StateKeys.On, true); break; case "snow": for (int x = 0; x < 8; x++) for (int z = 0; z < 8; z++) for (int y = 1; y < 4; y++) s.World.SetFill(new(x, y, z), s.World.Materials.Id("snow"), 200); break;
                }
                if (i == 10 && s.Scenario.Objectives.CurrentStage?.Name == "s1") during = " in the call itself";
                if (save && i is 10 or 11) { var f = Saved(s.World); s = Make(json, log); Load(s.World, f); }
                s.Step(); if (at < 0 && s.Scenario.Objectives.CurrentStage?.Name == "s1") at = i;
            }
            return at + during;
        }
        var r = new[] { One(false, false), One(true, false), One(false, true), One(true, true) }; Note($"untold {when} [{act}]: {string.Join(" | ", r)}"); if (Who == "new") Assert.Single(r.Distinct());
    }
    // I4: does a level feel it? somebody spawned whose rule waits past the target
    [Theory] [InlineData(false)] [InlineData(true)]
    public void AJumpPassedMeanwhile(bool log)
    {
        var s = Make("""{ "clock":{"rate":1,"time":"05:00"},"counters":{"days":0,"six":0},"timers":[{"name":"six","at":"06:00","daily":true}],"stages":[{"name":"s0","advanceWhen":"time >= 06:00"},{"name":"s1","advanceWhen":"day >= 2"},{"name":"s2"}],"triggers":[{"name":"w","on":{"tag":"present"},"if":"event.value == 1","do":[{"call":"wait","arg":"432000"}]},{"name":"d","on":{"day":"start"},"do":[{"add":"days"}]},{"name":"x","on":{"timer":"six"},"do":[{"add":"six"}]}] }""", log);
        s.Step(); var l = Stages(s); s.Spawn("n", new(4, 1, 4)); s.Scenario.Clock.JumpToTime(6 * 3600); var c = s.Scenario; string one = $"{c.Clock.Day} {c.Clock.TimeText} six {c.State.Counter("six")} {string.Join(" ", l)}";
        c.Clock.JumpToTime(6 * 3600); s.Step(); Note($"jump passed: {one}; again: {c.Clock.Day} {c.Clock.TimeText} six {c.State.Counter("six")} days {c.State.Counter("days")} {string.Join(" ", l)}"); Assert.Throws<ArgumentException>(() => c.Clock.JumpTo(1, 3600));
    }
    // a condition of the game's that throws, or lets time pass, is now asked with every step
    [Theory] [InlineData("throws")] [InlineData("waits")] [InlineData("raises")]
    public void AnOddConditionOfTheGame(string how)
    {
        int asked = 0; var s = ScenarioKit.Flat(); s.Scenario.RegisterCondition("ask", (sc, _, _) => { asked++; if (how == "throws") throw new ApplicationException("mine"); if (how == "waits") sc.Clock.Advance(1); else sc.Raise("x"); return false; }); s.Scenario.LoadJson("""{ "stages":[{"name":"s0","advanceWhen":"ask()"},{"name":"s1"}] }""");
        int threw = 0; var w = Stopwatch.StartNew(); for (int i = 0; i < 100; i++) try { s.Step(); } catch (ApplicationException) { threw++; } Note($"condition {how}: asked {asked}, thrown from {threw} of 100 steps, clock {s.Scenario.Clock.Ticks}, overflows {s.Scenario.Overflows}, {w.ElapsedMilliseconds} ms");
    }
}
