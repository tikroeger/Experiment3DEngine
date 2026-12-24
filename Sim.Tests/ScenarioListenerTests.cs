using System.Text;
using System.Text.Json.Nodes;
using Sim.Scenarios;
using Xunit;
using static Sim.Tests.LoadFixTests;

namespace Sim.Tests;

/// <summary>
/// Whoever only listens never changes what happens: a game with a log, a UI or a replay
/// recorder plays byte for byte like one without. (Random levels and play after the reviewer's.)
/// </summary>
public class ScenarioListenerTests
{
    static byte[] Raw(World w) => Unzip(Saved(w));
    static string T(Random r, params string[] a) => a[r.Next(a.Length)];
    const bool Waits = true, Pres = true;
    static void Wait(Simulation s, long ticks) => s.Scenario.Clock.Advance(ticks);
    static Simulation Reg(Simulation s)
    {
        s.Scenario.RegisterAction("wait", (sc, _, arg) => Wait(s, long.Parse(arg!)));
        return s;
    }
    static void Moments(Simulation s) => s.Scenario.MaxMomentsPerStep = 700;
    static Agent Ag(Simulation s, int a) => s.Agents[a % s.Agents.Count];
    static void AgentOp(Simulation s, int k, int a, int b)
    {
        switch (k % 6)
        {
            case 0: case 1: s.TakeOut(Ag(s, a)); break;
            case 2: case 3: { var out1 = s.Agents.Where(x => x.TakenOut).ToList(); if (out1.Count > 0) s.BringBack(out1[a % out1.Count], b % 2 == 0 ? null : new(1 + b % 30, 1, 1 + b / 64 % 30)); break; }
            case 4: if (s.Agents.Count > 2) s.Despawn(Ag(s, a), b % 2 == 0 ? CarriedThings.PutDown : CarriedThings.Remove); break;
            case 5: if (s.Agents.Count < 8) s.Spawn("n" + a % 9, new(1 + b % 30, 1, 1 + b / 64 % 30)); break;
        }
    }
    static string Rules(int seed) { string j = RulesOld(seed); return Pres ? WithPresent(j, seed) : j; }
    static string WithPresent(string json, int seed)
    {
        var r = new Random(seed * 31 + 7); var root = JsonNode.Parse(json)!; string Z() => "z" + r.Next(4);
        string C() => T(r, $"count({Z()}, 'present') == 0", $"count({Z()}, 'present') > {r.Next(3)}", $"agents('present') < {r.Next(1, 5)}", "tagged('present')", "not tagged('present')", "event.value == 0", $"count({Z()}, 'present') < count({Z()})", "agents('present', 'tag') == 0");
        foreach (var t in root["triggers"]!.AsArray()) { if (r.Next(4) == 0) t!["on"] = JsonNode.Parse("""{"tag":"present"}"""); if (r.Next(3) == 0) t!["if"] = C(); }
        root["stages"]![0]!["advanceWhen"] = C(); return root.ToJsonString();
    }
    static string RulesOld(int seed)
    {
        Random r = new(seed); var sb = new StringBuilder();
        string[] c = ["c0", "c1", "c2"], f = ["f0", "f1"], z = ["z0", "z1", "z2", "z3"], t = ["t0", "t1", "t2", "t3", "t4", "t5"], o = ["o0", "o1", "o2", "o3", "o4"];
        string Cond() => T(r, $"{T(r, c)} {T(r, "<", ">=", "==", "!=")} {r.Next(6)}", T(r, f), $"not {T(r, f)}", $"count({T(r, z)}) > {r.Next(3)}", $"count({T(r, z)}, tag) == 0", "tagged(tag)",
            $"time < {r.Next(24):00}:30", $"running({T(r, t)})", $"left({T(r, t)}) > 1", $"fired(r{r.Next(20)}) < 5", $"done({T(r, o)})", "met(p0)", $"cells_left(p1) > {r.Next(9)}", $"entity_is(lamp, on)", "turn_based", $"day > {r.Next(3)}", "stage == 's1'", "event.value > event.old", $"({T(r, f)} or ticks > {r.Next(500)}) and x == 'a'", $"progress({T(r, o)}) >= 2");
        string Dur() => T(r, "1t", "7t", "0s", "1s", "2s", "90t");
        string Act() => Waits ? ActNew() : ActOld();
        string ActOld() => T(r, $$"""{"set":"{{T(r, f)}}","to":{{T(r, "true", "false")}}}""", $$"""{"add":"{{T(r, c)}}","by":{{r.Next(-2, 4)}}}""", $$"""{"set":"{{T(r, c)}}","to":{{r.Next(5)}}}""", $$"""{"set":"x","to":"{{T(r, "a", "b")}}"}""",
            $$"""{"start":"{{T(r, t)}}"}""", $$"""{"start":"{{T(r, t)}}","after":"{{Dur()}}"}""", $$"""{"stop":"{{T(r, t)}}"}""", $$"""{"pause":"{{T(r, t)}}"}""", $$"""{"resume":"{{T(r, t)}}"}""", $$"""{"raise":"{{T(r, "e0", "e1", "e2")}}","value":{{r.Next(3)}}}""",
            $$"""{"enable":"r{{r.Next(20)}}"}""", $$"""{"disable":"r{{r.Next(20)}}"}""", $$"""{"objective":"{{T(r, o)}}","state":"{{T(r, "hidden", "offered", "active", "done", "failed", "withdrawn")}}"}""", $$"""{"progress":"{{T(r, o)}}"}""",
            """{"stage":"next"}""", $$"""{"stage":"{{T(r, "s0", "s1", "s2")}}"}""", """{"tag":"tag"}""", """{"untag":"tag"}""", """{"entity":"lamp","toggle":"on"}""", $$"""{"entity":"switch","state":"on","to":{{T(r, "true", "false")}}}""");
        string ActNew() => T(r, $$"""{"set":"{{T(r, f)}}","to":{{T(r, "true", "false")}}}""", $$"""{"add":"{{T(r, c)}}","by":{{r.Next(-2, 4)}}}""", $$"""{"set":"{{T(r, c)}}","to":{{r.Next(5)}}}""", $$"""{"set":"x","to":"{{T(r, "a", "b")}}"}""",
            $$"""{"start":"{{T(r, t)}}"}""", $$"""{"start":"{{T(r, t)}}","after":"{{Dur()}}"}""", $$"""{"stop":"{{T(r, t)}}"}""", $$"""{"pause":"{{T(r, t)}}"}""", $$"""{"resume":"{{T(r, t)}}"}""", $$"""{"raise":"{{T(r, "e0", "e1", "e2")}}","value":{{r.Next(3)}}}""",
            $$"""{"enable":"r{{r.Next(20)}}"}""", $$"""{"disable":"r{{r.Next(20)}}"}""", $$"""{"objective":"{{T(r, o)}}","state":"{{T(r, "hidden", "offered", "active", "done", "failed", "withdrawn")}}"}""", $$"""{"progress":"{{T(r, o)}}"}""",
            """{"stage":"next"}""", $$"""{"stage":"{{T(r, "s0", "s1", "s2")}}"}""", """{"tag":"tag"}""", """{"untag":"tag"}""", """{"entity":"lamp","toggle":"on"}""", $$"""{"entity":"switch","state":"on","to":{{T(r, "true", "false")}}}""", Waits ? $$"""{"call":"wait","arg":"{{T(r, "1", "7", "60", "300", "600")}}"}""" : """{"entity":"lamp","toggle":"on"}""", """{"entity":"lamp","toggle":"on"}""");
        string On() => T(r, $$"""{"enter":"{{T(r, "*", "z0", "z1", "z2")}}"}""", $$"""{"leave":"{{T(r, z)}}"}""", $$"""{"timer":"{{T(r, t)}}"}""", $$"""{"timer":"{{T(r, t)}}"}""", $$"""{"event":"{{T(r, "e0", "e1", "e2")}}"}""", $$"""{"flag":"{{T(r, f)}}","becomes":true}""", $$"""{"counter":"{{T(r, c)}}"}""",
            $$"""{"counter":"{{T(r, c)}}","risesTo":3}""", $$"""{"counter":"{{T(r, c)}}","fallsTo":0}""", """{"text":"x"}""", """{"tag":"tag"}""", """{"objective":"*"}""", $$"""{"objective":"{{T(r, o)}}","becomes":"done"}""", """{"stage":"*"}""", """{"probe":"*"}""", """{"progress":"*"}""",
            """{"turn":"start"}""", """{"turn":"end"}""", """{"round":"start"}""", """{"round":"end"}""", """{"day":"start"}""", """{"mode":"*"}""", """{"entity":"lamp","state":"on"}""", """{"entity":"switch","state":"on","becomes":true}""", """{"outcome":"*"}""");
        sb.Append($$"""{"clock":{"rate":"{{T(r, "48/1", "4/3", "600/1", "7/5", "3600/1")}}","day":1,"time":"05:00"},"flags":{"f0":false,"f1":true},"counters":{"c0":0,"c1":2,"c2":0},"texts":{"x":"a"},""");
        sb.Append("""  "probes":[{"name":"p0","zone":"z0","test":"fill_below","material":"snow","limit":12},{"name":"p1","zone":"z3","test":"empty"}],""");
        sb.Append($$"""  "timers":[{"name":"t0","after":"{{Dur()}}","every":"{{T(r, "5t", "1s", "3s")}}","start":true},{"name":"t1","after":"{{Dur()}}"},{"name":"t2","at":"05:10","every":"00:07","until":"09:00","daily":true},{"name":"t3","at":"06:00","daily":true},{"name":"t4","at":"06:30"},{"name":"t5","after":"00:20","clock":true,"every":"00:50","start":true}],""");
        sb.Append($$"""  "stages":[{"name":"s0","advanceWhen":"{{Cond()}}"},{"name":"s1"},{"name":"s2","failWhen":"{{Cond()}}"}],"autoResolve":{{T(r, "true", "false")}},""");
        sb.Append("""  "objectives":[{"name":"o0","stage":"s0"},{"name":"o1","stage":"s1","counter":"c0","target":5},{"name":"o2","probe":"p0","required":false},{"name":"o3","daily":true,"required":false},{"name":"o4","stage":"s2","target":2}],"triggers":[""");
        for (int i = 0; i < 20; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append($$"""{"name":"r{{i}}","on":{{On()}},{{(r.Next(2) == 0 ? $"\"if\":\"{Cond()}\"," : "")}}"cooldown":"{{T(r, "0s", "5t", "1s")}}","max":{{T(r, "0", "0", "3")}},"priority":{{r.Next(3)}},"enabled":{{T(r, "true", "true", "false")}},"do":[{{Act()}},{{Act()}}]}""");
        }
        return sb.Append("]}").ToString();
    }

    static Simulation Build(int seed, bool populate)
    {
        var s = ScenarioKit.Flat(populate); s.Materials.Bounds = (0, 0, 31, 31); s.Snowfall = seed % 3;
        for (int i = 0; i < 4; i++) s.Zone("z" + i, new(i * 5, 1, i * 5), new(i * 5 + 8, 1, i * 5 + 8));
        Reg(s).Scenario.LoadJson(Rules(seed)); s.Scenario.MaxEventsPerStep = 200; Moments(s);
        if (populate)
        {
            for (int i = 0; i < 4; i++) s.Spawn("a" + i, new(3 + i * 6, 1, 4 + i * 3));
            for (int i = 0; i < (Waits ? 7 : 3); i++) s.World.Entities.SpawnOnFace(i == 2 ? "switch" : "lamp", new(4 + i * 3, 1, 9), Axis.Z);
        }
        return s;
    }

    static void OpK(Simulation s, Random r, int k)
    {
        var sc = s.Scenario; int a = r.Next(1 << 20), b = r.Next(1 << 20);
        string t = "t" + a % 6;
        switch (k)
        {
            case 0: case 1: case 2: s.Teleport(Ag(s, a), new(1 + b % 30, 1, 1 + b / 64 % 30)); break;
            case 3: case 4: s.OrderMove(Ag(s, a), new(1 + b % 30, 1, 1 + b / 64 % 30)); break;
            case 5: s.World.Zones.Remove("z" + a % 4); break;
            case 6: case 7: s.Zone("z" + a % 4, new(b % 20, 1, b / 64 % 20), new(b % 20 + 1 + b / 4096 % 10, 1, b / 64 % 20 + 5)); break;
            case 8: sc.Raise("e" + a % 3, Ag(s, b), b % 5); break;
            case 9: sc.State.SetFlag("f" + a % 2, b % 2 == 0); break;
            case 10: sc.State.Add("c" + a % 3, b % 5 - 2); break;
            case 11: sc.Timers.Start(t, b % 100); break;
            case 12: sc.Timers.Start(t); break;
            case 13: sc.Timers.Pause(t); break;
            case 14: sc.Timers.Resume(t); break;
            case 15: sc.Timers.Stop(t); break;
            case 16: sc.Clock.Advance(b % 300); break;
            case 17: if (sc.Clock.Day < 900000) sc.Clock.JumpToTime(b % Math.Min(86400, sc.Clock.DaySeconds)); break;
            case 18: sc.Clock.Paused = b % 3 == 0; break;
            case 19: sc.Objectives.Set("o" + a % 5, (ObjectiveState)(b % 6)); break;
            case 20: sc.Objectives.NextStage(); break;
            case 21: sc.Objectives.GoToStage("s" + b % 3); break;
            case 22: foreach (var e in s.World.Entities.All.ToList()) if (e.Id % 3 == a % 3) e.Set(StateKeys.On, b % 2 == 0); break;
            case 23: if (s.Mode == TimeMode.RealTime) s.EnterTurnMode(); else s.LeaveTurnMode(); break;
            case 24: case 25: s.EndTurn(); break;
            case 26: sc.Triggers.Rearm("r" + a % 20); break;
            case 27: sc.Triggers["r" + a % 20].Enabled = b % 2 == 0; break;
            case 28: s.World.SetFill(new(b % 32, 1, b / 64 % 32), s.World.Materials.Id("snow"), (byte)(a % 200)); break;
            case 29: sc.State.Tag(Ag(s, a), "tag"); break;
        }
    }

    static void Do(Simulation s, Random r)
    {
        int k = r.Next(46); var q = new Random(r.Next()); var sc = s.Scenario;
        switch (k)
        {
            case 16: sc.Clock.Advance(q.Next(1, 300)); break;
            case < 30: OpK(s, q, k); break;
            case 30: sc.Clock.SetDayLength(new long[] { 60, 3600, 40000, 86400, 1_000_000_000 }[q.Next(5)]); break;
            case 31: sc.Clock.SetRate(new[] { 0, 1, 48, 3600, int.MaxValue }[q.Next(5)], q.Next(1, 8)); break;
            case 32: sc.Timers.Start("t" + q.Next(6), new long[] { 0, 1, 5, ScenarioClock.MaxDuration }[q.Next(4)]); break;
            case 33: if (sc.Clock.Day < 900000) sc.Clock.JumpTo(sc.Clock.Day + q.Next(1, 90000), q.Next((int)Math.Min(int.MaxValue, sc.Clock.DaySeconds))); break;
            case 37: sc.Clock.Advance(1L << q.Next(20)); break;
            case > 37: AgentOp(s, k, q.Next(100), q.Next(1 << 16)); break;
        }
    }

    [Fact]
    public void ItPlaysTheSameWhoeverListens()
    {
        int bad = 0; var log = new StringBuilder();
        for (int seed = 1; seed <= 150; seed++)
        {
            var a = Build(seed, true); var b = Build(seed, true); long told = 0;
            b.Scenario.EventRaised += _ => told++; b.Scenario.Timers.Fired += _ => told++; b.Scenario.Triggers.Fired += (_, _) => told++;
            b.Scenario.State.FlagChanged += (_, _) => told++; b.Scenario.Zones.Entered += (_, _) => told++; b.Scenario.Objectives.StageChanged += (_, _) => told++;
            var r1 = new Random(seed); var r2 = new Random(seed);
            for (int i = 0; i < 80; i++) { if (r1.Next(3) == 0) Do(a, r1); a.Step(); if (r2.Next(3) == 0) Do(b, r2); b.Step(); }
            if (!Raw(a.World).AsSpan().SequenceEqual(Raw(b.World)))
            {
                bad++;
                if (bad < 6) log.AppendLine($"seed {seed}: ticks {a.Scenario.Clock.Ticks}/{b.Scenario.Clock.Ticks} overflows {a.Scenario.Overflows}/{b.Scenario.Overflows} stage {a.Scenario.Objectives.StageIndex}/{b.Scenario.Objectives.StageIndex}");
            }
        }
        Assert.True(bad == 0, $"{bad} of 150 differ\n{log}");
    }

    [Fact]
    public void ALogDoesNotChangeWhatHappens()
    {
        (long, long, string?) Play(bool log)
        {
            var s = ScenarioKit.Flat(); s.Scenario.RegisterAction("wait", (sc, _, a) => sc.Clock.Advance(long.Parse(a!)));
            s.Scenario.LoadJson("""{ "counters":{"n":0},"timers":[{"name":"beat","after":"1s","every":"1s","start":true}],"stages":[{"name":"s0","advanceWhen":"n >= 1"},{"name":"s1","advanceWhen":"n >= 2"},{"name":"s2","advanceWhen":"n >= 3"},{"name":"s3"}],"triggers":[{"name":"go","on":{"event":"go"},"do":[{"add":"n"},{"call":"wait","arg":"600"}]},{"name":"next","on":{"stage":"*"},"if":"n > 0","do":[{"add":"n"},{"call":"wait","arg":"600"}]}] }""");
            s.Step(); long t = s.Scenario.Clock.Ticks; if (log) s.Scenario.EventRaised += _ => { }; s.Scenario.Raise("go");
            return (s.Scenario.Clock.Ticks - t, s.Scenario.Overflows, s.Scenario.Objectives.CurrentStage?.Name);
        }
        Assert.Equal(Play(false), Play(true));
    }

    [Fact]
    public void EntityEventsToldToALogSetNothingOff()
    {
        // No rule and no condition follows entities here: their events exist only for the listener.
        // A stage whose condition came true by time alone is looked at when something happens, and
        // an event made for a listener is not something happening.
        string Play(bool log)
        {
            var s = ScenarioKit.Flat();
            var lamp = s.World.Entities.SpawnOnFace("lamp", new(4, 1, 9), Axis.Z)!;
            s.Scenario.RegisterAction("lamp", (_, _, _) => lamp.Set(StateKeys.On, !lamp.IsOn));
            s.Scenario.LoadJson("""{ "counters":{"n":0},"stages":[{"name":"s0","advanceWhen":"ticks >= 5"},{"name":"s1"}],"triggers":[{"name":"loop","on":{"event":"x"},"do":[{"call":"lamp"},{"add":"n"}]},{"name":"again","on":{"counter":"n"},"if":"n < 2000","do":[{"raise":"x"}]}] }""");
            var seen = new List<string>();
            if (log) s.Scenario.EventRaised += e => { if (e.Kind == ScenarioEventKind.Entity) seen.Add(e.Name); };
            for (int i = 0; i < 10; i++) { s.Step(); if (i == 6) lamp.Set(StateKeys.On, true); }
            string stage = s.Scenario.Objectives.CurrentStage!.Name;
            s.Scenario.Raise("x");
            if (log) Assert.NotEmpty(seen);
            return $"{stage} n {s.Scenario.State.Counter("n")} overflows {s.Scenario.Overflows} {Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Raw(s.World)))}";
        }
        Assert.Equal(Play(false), Play(true));
    }

    /// <summary>
    /// The same with an entity that a handler of the game changes while events are being told: that
    /// change is noted at once and told later. With rules that follow entities and without.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALogDoesNotChangeWhatAHandlersEntityChangeSetsOff(bool rulesFollowEntities)
    {
        string Play(bool log)
        {
            var s = ScenarioKit.Flat();
            var lamp = s.World.Entities.SpawnOnFace("lamp", new(4, 1, 9), Axis.Z)!;
            var other = s.World.Entities.SpawnOnFace("lamp", new(7, 1, 9), Axis.Z)!;
            lamp.Set(Scenario.EntityNameKey, "lamp");
            other.Set(Scenario.EntityNameKey, "other");
            // The game's own handler, there in both plays: one lamp follows the other, the opposite way.
            s.World.Entities.StateChanged += (e, key) => { if (e == lamp && key == StateKeys.On) other.Set(StateKeys.On, !lamp.IsOn); };
            lamp.Set(StateKeys.On, false);
            other.Set(StateKeys.On, false);
            s.Scenario.RegisterAction("lamp", (_, _, _) => lamp.Set(StateKeys.On, !lamp.IsOn));
            s.Scenario.RegisterAction("wait", (sc, _, a) => sc.Clock.Advance(long.Parse(a!)));
            string follow = rulesFollowEntities ? """,{"name":"seen","on":{"entity":"other","state":"on"},"do":[{"add":"m"}]}""" : "";
            s.Scenario.LoadJson("""{ "counters":{"n":0,"m":0},"timers":[{"name":"beat","after":"1s","every":"1s","start":true}],"stages":[{"name":"s0","advanceWhen":"n >= 3"},{"name":"s1","advanceWhen":"m >= 2 or n >= 400"},{"name":"s2"}],"triggers":[{"name":"loop","on":{"event":"x"},"do":[{"call":"lamp"},{"add":"n"}]},{"name":"again","on":{"counter":"n"},"if":"n < 2000","do":[{"raise":"x"}]},{"name":"stage","on":{"stage":"*"},"do":[{"call":"lamp"},{"call":"wait","arg":"300"}]}FOLLOW] }""".Replace("FOLLOW", follow));
            var seen = new List<string>();
            if (log)
            {
                s.Scenario.EventRaised += e => { if (e.Kind == ScenarioEventKind.Entity) seen.Add(e.Name); };
                s.Scenario.Timers.Fired += _ => { };
            }
            for (int i = 0; i < 5; i++) s.Step();
            // From outside, with nothing else going on: told to the log (if there is one) and nothing more.
            lamp.Set(StateKeys.On, true);
            string before = $"{s.Scenario.Objectives.CurrentStage?.Name} n {s.Scenario.State.Counter("n")}";
            s.Scenario.Raise("x");
            for (int i = 0; i < 5; i++) s.Step();
            if (log) Assert.Contains("other.on", seen);
            var sc = s.Scenario;
            return $"{before} | {sc.Objectives.CurrentStage?.Name} n {sc.State.Counter("n")} m {sc.State.Counter("m")} ticks {sc.Clock.Ticks} overflows {sc.Overflows} lamps {lamp.IsOn}{other.IsOn} {Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Raw(s.World)))}";
        }
        string without = Play(false);
        Assert.Equal(without, Play(true));
        Assert.DoesNotContain("| s0 n 0 ", without); // (the loop ran: something happened to compare)
    }

    /// <summary>Told when a change of the world is told, with only events for listeners waiting: they are told, and nothing else happens.</summary>
    [Fact]
    public void AnEntityEventForListenersOnlyIsToldAndNothingElse()
    {
        var s = ScenarioKit.Flat();
        var lamp = s.World.Entities.SpawnOnFace("lamp", new(4, 1, 9), Axis.Z)!;
        lamp.Set(Scenario.EntityNameKey, "lamp");
        lamp.Set(StateKeys.On, false);
        var sc = s.Scenario;
        s.Zone("hall", new(0, 1, 0), new(8, 3, 8));
        var a = s.Spawn("a", new(20, 1, 20));
        sc.LoadJson("""{ "flags":{"f":false},"stages":[{"name":"s0","advanceWhen":"count(hall) > 0"},{"name":"s1"}],"triggers":[{"name":"late","on":{"event":"x"},"do":[{"set":"f","to":true}]}] }""");
        s.Step();
        // The stage's condition comes true without an event (the zones are looked at with the step):
        // it is looked at when something happens, and an event for listeners only is not that.
        s.Teleport(a, new(2, 1, 2));
        var seen = new List<string>();
        sc.EventRaised += e => seen.Add($"{e.Kind} {e.Name}");
        long fired = 0;
        sc.Triggers.Fired += (_, _) => fired++;
        long version = sc.Version;
        lamp.Set(StateKeys.On, true);
        Assert.Equal(["Entity lamp.on"], seen);
        Assert.Equal((0L, 0, "s0"), (fired, sc.QueueCount, sc.Objectives.CurrentStage?.Name));
        Assert.Equal(version, sc.Version); // (nothing has happened: the stages are not looked at with the next step either)
        // A rule about entities added afterwards makes the next such event one like any other.
        sc.LoadJson("""{ "triggers":[{"name":"on","on":{"entity":"lamp","state":"on"},"do":[{"raise":"x"}]}] }""");
        lamp.Set(StateKeys.On, false);
        lamp.Set(StateKeys.On, true);
        Assert.True(fired >= 2);
        Assert.Equal("s1", sc.Objectives.CurrentStage?.Name);
    }
}
