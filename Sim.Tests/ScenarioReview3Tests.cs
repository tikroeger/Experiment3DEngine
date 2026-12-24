using Sim;
using Sim.Scenarios;
using static Sim.Tests.LoadFixTests;

namespace Sim.Tests;

public class ScenarioReview3Tests
{
    static byte[] Raw(World w) => Unzip(Saved(w));

    // A1: a rule on a timer lets time pass in which that timer comes due again
    [Theory] [InlineData("rule", 60)] [InlineData("rule", 59)] [InlineData("rule", 600)] [InlineData("listener", 60)] [InlineData("day", 0)] [InlineData("sleep to 06:00, daily alarm 06:00", 0)]
    public void TimePassedByWhatATimerSetsOffEnds(string how, int ticks)
    {
        var s = ScenarioKit.Flat(); var sc = s.Scenario; long calls = 0; var clock = new System.Diagnostics.Stopwatch(); bool ended = true; long heap = 0;
        var file = Saved(s.World);
        void Wait()
        {
            calls++;
            if (calls >= 100_000 || clock.Elapsed.TotalSeconds > 10) { if (ended) { ended = false; heap = GC.GetTotalMemory(true); Load(s.World, file); } return; } // the only way out
            if (how == "day") sc.Clock.JumpTo(sc.Clock.Day + 1, 0); else if (how.StartsWith("sleep")) sc.Clock.Advance(24 * 3600); else sc.Clock.Advance(ticks);
        }
        sc.RegisterAction("wait", (_, _, _) => Wait());
        if (how == "rule") sc.LoadJson("""{ "timers":[{"name":"t","after":"1s","every":"1s","start":true}], "triggers":[{"name":"doze","on":{"timer":"t"},"do":[{"call":"wait"}]}] }""");
        else if (how == "listener") { sc.LoadJson("""{ "timers":[{"name":"t","after":"1s","every":"1s","start":true}] }"""); sc.Timers.Fired += _ => Wait(); }
        else if (how == "day") sc.LoadJson("""{ "triggers":[{"name":"skip","on":{"day":"start"},"do":[{"call":"wait"}]}] }""");
        else sc.LoadJson("""{ "clock":{"rate":60,"time":"05:59"}, "timers":[{"name":"t","at":"06:00","daily":true}], "triggers":[{"name":"skip","on":{"timer":"t"},"do":[{"call":"wait"}]}] }""");
        long before = GC.GetTotalMemory(true); clock.Start();
        if (how == "day") sc.Clock.JumpTo(2, 0); else for (int i = 0; i < 61 && ended; i++) s.Step();
        string line = $"{how} {ticks}: ended {ended}, {calls} calls, {clock.Elapsed.TotalMilliseconds:0} ms, held {(heap - before) / 1024} KiB, overflows {sc.Overflows}, clock {sc.Clock.Ticks} {sc.LastOverflow}\n";
        Assert.True(ended && calls <= 1100, line);
    }

    const string Room = """{ "counters":{"gold":0}, "triggers":[{"name":"p","on":{"event":"x"},"do":[{"entity":"lamp","TOGGLE"}]},{"name":"q","on":{"event":"y"},"do":[{"call":"pay"}]}] }""";
    static Simulation Lamps(bool ent, bool toggle)
    {
        var s = ScenarioKit.Flat();
        s.Scenario.RegisterAction("pay", (sc, _, _) => { sc.State.Add("gold", 10); if (toggle) sc.ToggleEntityState("lamp", StateKeys.On); else sc.SetEntityState("lamp", StateKeys.On, EntityValue.Of(true)); });
        s.Scenario.LoadJson(Room.Replace("\"TOGGLE\"", toggle ? "\"toggle\":\"on\"" : "\"state\":\"on\",\"to\":true"));
        // a switch with a lower id than every lamp, then four lamps
        if (ent) for (int i = 0; i < 5; i++) s.World.Entities.SpawnOnFace(i == 0 ? "switch" : "lamp", new(4 + i * 3, 1, 9), Axis.Z)!.Set(StateKeys.On, false);
        return s;
    }
    static string Lit(Simulation s) => string.Join(" ", s.World.Entities.All.Select(e => $"{e.Id}{(e.Get(StateKeys.On).AsBool ? "+" : "-")}"));
    // B: a save half way through an action about several entities, after a listener has changed which they are
    [Theory]
    [InlineData("nothing", false)] [InlineData("nothing", true)] [InlineData("remove done", false)] [InlineData("remove done", true)] [InlineData("remove next", false)] [InlineData("remove next", true)]
    [InlineData("rename lower", false)] [InlineData("rename lower", true)] [InlineData("rename done", false)] [InlineData("spawn", true)] [InlineData("switch another", false)] [InlineData("switch another", true)]
    public void ASaveHalfWayThroughAnActionGoesOnWithTheNext(string how, bool toggle)
    {
        var a = Lamps(true, toggle); byte[]? auto = null; bool once = true; var es = a.World.Entities;
        es.StateChanged += (e, k) =>
        {
            if (k != StateKeys.On || e.Def.Name != "lamp" || !once) return; once = false;
            var all = es.All.ToList(); int at = all.IndexOf(e);
            switch (how)
            {
                case "remove done": es.Remove(e); break;
                case "remove next": es.Remove(all[at + 1]); break;
                case "rename lower": all[0].Set(Scenario.EntityNameKey, "lamp"); break;
                case "rename done": e.Set(Scenario.EntityNameKey, "broken"); break;
                case "spawn": es.SpawnOnFace("lamp", new(25, 1, 9), Axis.Z); break;
                case "switch another": a.Scenario.SetEntityState("switch", StateKeys.On, EntityValue.Of(true)); break;
            }
            auto = Saved(a.World);
        };
        a.Scenario.Raise("x"); var b = Lamps(false, toggle); Load(b.World, auto!); a.Step(); b.Step();
        Assert.Equal(Lit(a), Lit(b));
    }
    // B1: a registered action that switches entities itself, saved half way
    [Theory] [InlineData(false)] [InlineData(true)]
    public void ASaveInsideARegisteredActionThatSwitchesLampsDoesNotRunItAgain(bool toggle)
    {
        var a = Lamps(true, toggle); byte[]? auto = null; a.World.Entities.StateChanged += (_, _) => auto ??= Saved(a.World); a.Scenario.Raise("y");
        var b = Lamps(false, toggle); Load(b.World, auto!); b.Step();
        Assert.Equal((10L, 10L), (a.Scenario.State.Counter("gold"), b.Scenario.State.Counter("gold")));
    }

    // C1: what waited since a load loads another file; the time asked for belonged to the game before
    [Theory(Skip = "Left for the follow-up branch foundation/scenario-followup (B4)")] [InlineData("advance")] [InlineData("jump")]
    public void ALoadFromWhatWaitedEndsTheTimeToo(string how)
    {
        var s = ScenarioKit.Flat(); var sc = s.Scenario; s.Step(); var early = Saved(s.World); for (int i = 0; i < 9; i++) s.Step(); var late = Saved(s.World);
        bool once = false; sc.EventRaised += e => { if (e.Name == "restart" && !once) { once = true; Load(s.World, early); } };
        Load(s.World, late); sc.Raise("restart");
        if (how == "advance") sc.Clock.Advance(600); else sc.Clock.JumpTo(3, 0);
        Assert.Equal((1L, 1), (sc.Clock.Ticks, sc.Clock.Day));
    }
    // C2: what waited moves the calendar on; then the jump asked for lies behind
    [Fact(Skip = "Left for the follow-up branch foundation/scenario-followup (B5)")]
    public void AJumpRightAfterALoadDoesNotGoBack()
    {
        Simulation Make() { var s = ScenarioKit.Flat(); s.Scenario.RegisterAction("skip", (c, _, _) => c.Clock.JumpTo(5, 0)); s.Scenario.LoadJson("""{ "triggers":[{"name":"k","on":{"event":"skip"},"do":[{"call":"skip"}]}] }"""); return s; }
        var a = Make(); a.Step(); var b = Make(); Load(b.World, Saved(a.World));
        foreach (var s in new[] { a, b }) { s.Scenario.Raise("skip"); try { s.Scenario.Clock.JumpTo(2, 0); } catch (ArgumentException) { } }
        Assert.Equal((5, 5), (a.Scenario.Clock.Day, b.Scenario.Clock.Day));
    }
    [Fact]
    public void AThrowAboutWhatWaitedDoesNotCostTheJump()
    {
        var s = ScenarioKit.Flat(); _ = s.Scenario; s.Step(); Load(s.World, Saved(s.World)); s.Scenario.EventRaised += e => { if (e.Name == "x") throw new ApplicationException(); };
        s.Scenario.Raise("x"); try { s.Scenario.Clock.JumpTo(3, 0); } catch (ApplicationException) { }
        Assert.Equal(3, s.Scenario.Clock.Day);
    }
    // D1: what the game does with the simulation in World.Loaded
    // (Only with the scenario made before the game subscribes: otherwise the game's listener runs while the
    // scenario still takes what the simulation does for the load's doing. See DESIGN.md, section 22.)
    [Theory] [InlineData(false, "entity")] [InlineData(false, "turns")]
    public void WhatTheGameDoesToTheSimulationInWorldLoadedCounts(bool subscribedFirst, string what)
    {
        Simulation Make(bool ent)
        {
            var s = ScenarioKit.Flat(); if (!subscribedFirst) _ = s.Scenario;
            s.World.Loaded += () => { if (what == "turns") s.EnterTurnMode(); else s.World.Entities.All.First().Set(StateKeys.On, true); };
            s.Scenario.LoadJson("""{ "counters":{"n":0}, "triggers":[{"name":"t","on":{"entity":"lamp","state":"on"},"do":[{"add":"n"}]},{"name":"m","on":{"mode":"turns"},"do":[{"add":"n"}]}] }""");
            if (ent) { s.Spawn("a", new(3, 1, 3)); s.World.Entities.SpawnOnFace("lamp", new(4, 1, 9), Axis.Z)!.Set(StateKeys.On, false); s.Scenario.State.SetCounter("n", 0); }
            return s;
        }
        var a = Make(true); a.Step(); var b = Make(false); Load(b.World, Saved(a.World)); b.Step();
        Assert.Equal(1, b.Scenario.State.Counter("n"));
    }
    // D2: a file without the block; a game's Reloaded listener sets a flag while the file is put in place
    [Fact]
    public void NothingRunsWhileAFileIsPutInPlace()
    {
        var plain = ScenarioKit.Flat(); var f = Saved(plain.World);
        var s = ScenarioKit.Flat(); var sc = s.Scenario; bool loaded = false; var ran = new List<bool>();
        sc.RegisterAction("look", (_, _, _) => ran.Add(loaded)); sc.LoadJson("""{ "flags":{"back":false}, "triggers":[{"name":"t","on":{"flag":"back"},"do":[{"call":"look"}]}] }""");
        s.World.Reloaded += () => sc.State.SetFlag("back", true); s.World.Loaded += () => loaded = true;
        Load(s.World, f); s.Step();
        Assert.DoesNotContain(false, ran);
    }
    // E: fields of a timer that do not go together, set after it was added
    [Theory(Skip = "Left for the follow-up branch foundation/scenario-followup (B6)")] [InlineData("daily")] [InlineData("at")] [InlineData("until")] [InlineData("clock")]
    public void WhatCodeMaySetOnATimerCanBeLoaded(string what)
    {
        var s = ScenarioKit.Flat(); var t = s.Scenario.Timers.Add(what == "clock" ? ScenarioTimer.AtTime("t", "07:00") : ScenarioTimer.After("t", 5));
        try { switch (what) { case "daily": t.Daily = true; break; case "at": t.At = 600; break; case "until": t.Until = 600; break; case "clock": t.OnClock = false; break; } } catch (ArgumentException) { return; }
        var f = Saved(s.World); var b = ScenarioKit.Flat(); _ = b.Scenario; Load(b.World, f);
    }
    // F: a system of the game's that runs before scenario.begin raises an event in the first step
    [Fact]
    public void AnEventRaisedBeforeTheAgentsInTheFirstStepIsTheSame()
    {
        Simulation Make()
        {
            var s = ScenarioKit.Flat(); var sc = s.Scenario; sc.LoadJson("""{ "counters":{"n":0,"seen":0}, "triggers":[{"name":"t","on":{"event":"go"},"do":[{"add":"n"}]}] }""");
            s.AddSystem("director", StepPhase.BeforeAgents, 0, i => { sc.Raise("go"); sc.State.SetCounter("seen", sc.State.Counter("n")); }); return s;
        }
        var a = Make(); a.Step(); a.Step(); var b = Make(); Load(b.World, Saved(a.World));
        a.Step(); b.Step(); Assert.Equal(a.Scenario.State.Counter("seen"), b.Scenario.State.Counter("seen"));
    }
    // H: a listener that throws about what waited costs the first step after a load nothing
    [Fact]
    public void AThrowAboutWhatWaitedDoesNotCostTheFirstStep()
    {
        var s = ScenarioKit.Flat(); _ = s.Scenario; s.Spawn("a", new(3, 1, 3)); s.Step(); s.OrderMove(s.Agents[0], new(9, 1, 3)); Load(s.World, Saved(s.World)); double x = s.Agents[0].X; long t = s.Scenario.Clock.Ticks, time = s.Time;
        s.Scenario.EventRaised += e => { if (e.Name == "x") throw new ApplicationException(); };
        s.Scenario.Raise("x"); Assert.Throws<ApplicationException>(() => s.Step());
        Assert.Equal((s.Time, true), (s.Scenario.Clock.Ticks, s.Agents[0].X > x));
    }
    [Fact]
    public void ANegativeTargetInADescriptionIsReportedWithItsPlace()
    {
        var ex = Record.Exception(() => ScenarioKit.Flat().Scenario.LoadJson("""{ "objectives":[{"name":"o","target":-1}] }"""));
        Assert.IsType<ScenarioDataException>(ex);
    }
}
