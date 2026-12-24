using Sim;
using Sim.Scenarios;
using static Sim.Tests.LoadFixTests;

namespace Sim.Tests;

public class ScenarioReviewTests
{
    static byte[] Raw(World w) => Unzip(Saved(w));
    static Simulation Resume(Simulation from, Func<Simulation> make) { var s = make(); Load(s.World, Saved(from.World)); return s; }
    static void AssertLoads(Simulation sim) { var f = Saved(sim.World); var s = ScenarioKit.Flat(); _ = s.Scenario; Load(s.World, f); }

    // 1
    [Theory] [InlineData(0)] [InlineData(1)] [InlineData(5)] [InlineData(20)]
    public void LeverPulledInTheFirstStepAfterALoadIsHeard(int stepsBeforeEnd)
    {
        Simulation Make()
        {
            var s = ScenarioKit.Flat();
            s.Scenario.LoadJson("""{ "counters": {"pulls":0}, "triggers":[ {"name":"p","on":{"entity":"switch","used":"toggle"},"do":[{"add":"pulls"}]}, {"name":"q","on":{"entity":"switch","state":"on"},"do":[{"add":"pulls"}]} ] }""");
            return s;
        }
        Simulation Start()
        {
            var s = Make();
            var a = s.Spawn("a", new(4, 1, 4));
            var lever = s.World.Entities.SpawnOnFace("switch", new(4, 1, 4), Axis.X)!;
            s.Step();
            Assert.True(s.OrderInteract(a, lever, VerbNames.Toggle));
            return s;
        }
        var probe = Start(); int n = 0;
        while (probe.Scenario.State.Counter("pulls") == 0 && n < 600) { probe.Step(); n++; }
        Assert.InRange(n, 1, 599);
        var straight = Start();
        for (int i = 0; i < n - 1 - stepsBeforeEnd; i++) straight.Step();
        var resumed = Resume(straight, Make);
        for (int i = 0; i < stepsBeforeEnd + 1; i++) { straight.Step(); resumed.Step(); }
        Assert.Equal((n, straight.Scenario.State.Counter("pulls")), (n, resumed.Scenario.State.Counter("pulls")));
    }

    // 2
    [Theory] [InlineData("grow")] [InlineData("remove")] [InlineData("add")] [InlineData("shrink")]
    public void AZoneChangedBetweenTheLastStepAndTheSaveIsStillNoticed(string how)
    {
        Simulation Make()
        {
            var s = ScenarioKit.Flat();
            s.Zone("pad", new(10, 1, 10), new(11, 1, 11)); s.Zone("on", new(4, 1, 4), new(4, 1, 4));
            s.Scenario.LoadJson("""{ "counters": {"in":0,"out":0}, "triggers":[ {"name":"i","on":{"enter":"*"},"do":[{"add":"in"}]},{"name":"o","on":{"leave":"*"},"do":[{"add":"out"}]} ] }""");
            return s;
        }
        var a = Make(); a.Spawn("x", new(4, 1, 4)); a.Step(); a.Step();
        if (how == "grow") a.Zone("pad", new(2, 1, 2), new(11, 1, 11));
        else if (how == "remove") a.World.Zones.Remove("on");
        else if (how == "shrink") a.Zone("on", new(20, 1, 20), new(20, 1, 20));
        else a.Zone("new", new(2, 1, 2), new(11, 1, 11));
        var b = Resume(a, Make);
        a.Step(); b.Step();
        Assert.Equal((a.Scenario.State.Counter("in"), a.Scenario.State.Counter("out")), (b.Scenario.State.Counter("in"), b.Scenario.State.Counter("out")));
    }

    // 3
    [Fact]
    public void ASaveMadeInAHandlerKeepsTheRulesStillToRun()
    {
        Simulation Make()
        {
            var s = ScenarioKit.Flat();
            s.Scenario.LoadJson("""{ "flags": {"boss_dead":false,"exit_open":false}, "timers":[{"name":"t","after":"1s","start":true}], "triggers":[ {"name":"kill","on":{"timer":"t"},"do":[{"set":"boss_dead","to":true}]}, {"name":"open","on":{"flag":"boss_dead"},"do":[{"set":"exit_open","to":true}]} ] }""");
            return s;
        }
        var a = Make(); byte[]? auto = null;
        a.Scenario.State.FlagChanged += (n, v) => { if (n == "boss_dead") auto = Saved(a.World); };
        a.Run(2);
        Assert.True(a.Scenario.State.Flag("exit_open"));
        var b = Make(); Load(b.World, auto!); b.Run(5);
        Assert.True(b.Scenario.State.Flag("boss_dead"));
        Assert.True(b.Scenario.State.Flag("exit_open"), "exit never opens in the loaded game");
    }

    // 3b: events left waiting by a throwing handler are not in a save
    [Fact]
    public void EventsLeftWaitingByAThrowAreInTheSave()
    {
        Simulation Make()
        {
            var s = ScenarioKit.Flat();
            s.Scenario.LoadJson("""{ "counters": {"n":0}, "triggers":[ {"name":"go","on":{"event":"go"},"do":[{"raise":"a"},{"raise":"b"}]}, {"name":"b","on":{"event":"b"},"do":[{"add":"n"}]} ] }""");
            return s;
        }
        var a = Make(); a.Scenario.EventRaised += e => { if (e.Name == "a") throw new ApplicationException(); };
        Assert.Throws<ApplicationException>(() => a.Scenario.Raise("go"));
        var b = Resume(a, Make);
        a.Step(); b.Step();
        Assert.Equal(1, a.Scenario.State.Counter("n"));
        Assert.Equal(1, b.Scenario.State.Counter("n"));
    }

    // 4
    [Theory] [InlineData("flag")] [InlineData("raised")] [InlineData("fired")] [InlineData("action")]
    public void AThrowingListenerDoesNotCostTheRulesTheirEvent(string where)
    {
        var s = ScenarioKit.Flat(); var sc = s.Scenario;
        bool once = true;
        void Bang(string w) { if (w == where && once) { once = false; throw new ApplicationException(); } }
        sc.RegisterAction("act", (_, _, _) => Bang("action"));
        sc.LoadJson("""{ "flags": {"dead":false,"open":false}, "counters":{"n":0}, "triggers":[ {"name":"first","on":{"flag":"dead"},"do":[{"call":"act"},{"add":"n"}]}, {"name":"open","on":{"flag":"dead"},"do":[{"set":"open","to":true}]} ] }""");
        sc.State.FlagChanged += (_, _) => Bang("flag"); sc.EventRaised += _ => Bang("raised"); sc.Triggers.Fired += (_, _) => Bang("fired");
        try { sc.State.SetFlag("dead", true); } catch (ApplicationException) { }
        s.Run(1);
        Assert.Equal((true, true, 1L), (sc.State.Flag("dead"), sc.State.Flag("open"), sc.State.Counter("n")));
    }

    // 5
    [Fact]
    public void ShorterDayAfterATimerStillLoads()
    {
        var s = ScenarioKit.Flat(); s.Scenario.LoadJson("""{ "timers":[{"name":"night","at":"23:00"}] }""");
        s.Scenario.LoadJson("""{ "clock":{"dayLength":"20h"} }""");
        AssertLoads(s);
    }
    [Fact]
    public void AnOldSaveWithAShorterDayCanBeSavedAgain()
    {
        var old = ScenarioKit.Flat(); old.Scenario.LoadJson("""{ "clock":{"dayLength":"12h"} }""");
        var now = ScenarioKit.Flat(); now.Scenario.LoadJson("""{ "timers":[{"name":"night","at":"23:00"}] }""");
        Load(now.World, Saved(old.World)); now.Step();
        AssertLoads(now);
    }
    [Fact]
    public void RulesAddedAfterAnOldSaveWithAShorterDayAreAllOrNothing()
    {
        var old = ScenarioKit.Flat(); old.Scenario.LoadJson("""{ "clock":{"dayLength":"12h"} }""");
        var now = ScenarioKit.Flat(); _ = now.Scenario; Load(now.World, Saved(old.World));
        var ex = Record.Exception(() => now.Scenario.LoadJson("""{ "clock":{"dayLength":"24h"}, "flags":{"f":true}, "timers":[{"name":"night","at":"23:00"}] }"""));
        Assert.True(ex is null or ScenarioDataException, ex?.ToString());
        Assert.True(ex is null || !now.Scenario.State.HasFlag("f"), "half added");
    }

    // 6
    [Fact] public void EmptyTagLoads() { var s = ScenarioKit.Flat(); var a = s.Spawn("a", new(3, 1, 3)); try { s.Scenario.State.Tag(a, ""); } catch (ArgumentException) { } AssertLoads(s); }
    [Theory]
    [InlineData("""{ "timers":[{"name":"t","after":"10000000000000h","start":true}] }""")]
    [InlineData("""{ "timers":[{"name":"t","after":"10000000000000000000000000000h"}] }""")]
    [InlineData("""{ "clock":{"dayLength":"600000h"} }""")]
    [InlineData("""{ "clock":{"day":3000000000} }""")]
    [InlineData("""{ "clock":{"day":2000000000,"dayLength":"500000h"} }""")]
    [InlineData("""{ "timers":[{"name":"go","after":"1t","start":true}], "triggers":[{"name":"x","on":{"timer":"go"},"do":[],"cooldown":"10000000000000h"}] }""")]
    [InlineData("""{ "flags":{"\ud800":true} }""")]
    [InlineData("""{ "timers":[{"name":"\ud800","after":"1s"}] }""")]
    [InlineData("LONG")]
    public void WhatTheReaderAcceptsCanBeSavedAndLoaded(string json)
    {
        if (json == "LONG") json = "{ \"flags\": { \"" + new string('x', 5000) + "\": true } }";
        var s = ScenarioKit.Flat();
        try { s.Scenario.LoadJson(json); } catch (ScenarioDataException) { return; }
        s.Step(); s.Step();
        AssertLoads(s);
    }

    // 7
    [Fact]
    public void ADailyRepeatWithoutAnEndStartsOverAtItsTime()
    {
        var s = ScenarioKit.Flat(); var sc = s.Scenario;
        sc.LoadJson("""{ "clock":{"rate":3600,"time":"06:00"}, "timers":[{"name":"b","at":"07:00","every":"05:00","daily":true}] }""");
        var at = new List<string>(); sc.Timers.Fired += _ => at.Add($"{sc.Clock.Day} {sc.Clock.TimeText}");
        // (One tick short of 22:00 on the second day, which is due the moment the clock shows it.)
        sc.Clock.Advance(60 * 40 - 1);
        Assert.Equal("1 07:00,1 12:00,1 17:00,1 22:00,2 07:00,2 12:00,2 17:00", string.Join(",", at));
    }
    // 8
    [Fact]
    public void ARepeatWithoutAnEndGoesOnAfterAJump()
    {
        var s = ScenarioKit.Flat(); var sc = s.Scenario;
        sc.LoadJson("""{ "clock":{"time":"06:00"}, "timers":[{"name":"b","at":"07:00","every":"01:00"}] }""");
        sc.Clock.JumpTo(1, 8 * 3600 + 60); Assert.True(sc.Timers.IsRunning("b"));
        sc.Clock.JumpTo(2, 6 * 3600);
        Assert.True(sc.Timers.IsRunning("b"), "stopped by a jump over midnight");
    }
    // 12
    [Fact]
    public void ADailyTimerPausedOnceIsBackOnItsTimeTheNextDay()
    {
        var s = ScenarioKit.Flat(); var sc = s.Scenario;
        sc.LoadJson("""{ "clock":{"rate":3600,"time":"06:00"}, "timers":[{"name":"bus","at":"07:00","daily":true}] }""");
        var at = new List<string>(); sc.Timers.Fired += _ => at.Add($"{sc.Clock.Day} {sc.Clock.TimeText}");
        sc.Timers.Pause("bus"); sc.Clock.Advance(120); sc.Timers.Resume("bus"); sc.Clock.Advance(60 * 70);
        Assert.True(at.Contains("3 07:00"), string.Join(",", at));
    }

    // 9
    [Theory] [InlineData(false)] [InlineData(true)]
    public void AStageThatWaitsForADoorAdvances(bool listener)
    {
        var s = ScenarioKit.Flat(); var door = s.World.Entities.SpawnOnFace("door", new(8, 1, 8), Axis.X)!;
        var sc = s.Scenario;
        sc.LoadJson("""{ "stages":[{"name":"in","advanceWhen":"entity_is(door, open)"},{"name":"out"}] }""");
        if (listener) sc.EventRaised += _ => { };
        s.Step(); door.Set(StateKeys.Open, true); s.Run(2);
        Assert.Equal("out", sc.Objectives.CurrentStage?.Name);
    }

    // 10
    [Fact]
    public void ALoadDuringAdvanceEndsTheAdvance()
    {
        var s = ScenarioKit.Flat(); var sc = s.Scenario; sc.Timers.Add(ScenarioTimer.After("t", 1, start: true));
        s.Step(); byte[] f = Saved(s.World); bool done = false;
        sc.Timers.Fired += _ => { if (!done) { done = true; Load(s.World, f); } };
        sc.Clock.Advance(6000);
        Assert.Equal(1, sc.Clock.Ticks);
    }
    // 11
    [Fact]
    public void GoToStageAfterLoadingAFinishedScenarioHolds()
    {
        Simulation Make() { var s = ScenarioKit.Flat(); s.Scenario.LoadJson("""{ "stages":[{"name":"a"},{"name":"b"}] }"""); return s; }
        var x = Make(); x.Step(); x.Scenario.Objectives.NextStage(); x.Scenario.Objectives.NextStage(); x.Step();
        var y = Resume(x, Make);
        x.Scenario.Objectives.GoToStage("a"); y.Scenario.Objectives.GoToStage("a");
        x.Step(); y.Step();
        Assert.Equal((x.Scenario.Objectives.StageIndex, "a"), (y.Scenario.Objectives.StageIndex, x.Scenario.Objectives.CurrentStage?.Name));
    }
    // 13
    [Fact]
    public void AProbeWhoseZoneIsGoneIsNotFulfilled()
    {
        var s = ScenarioKit.Flat(); s.Zone("path", new(3, 1, 3), new(5, 1, 3));
        for (int x = 3; x <= 5; x++) s.World.SetFill(new(x, 1, 3), s.World.Materials.Id("snow"), 200);
        s.Scenario.LoadJson("""{ "flags":{"paid":false}, "probes":[{"name":"clear","zone":"path","test":"fill_below","limit":40}], "triggers":[{"name":"pay","on":{"probe":"clear","becomes":0},"do":[{"set":"paid","to":true}]}] }""");
        s.Step(); Assert.False(s.Scenario.State.Flag("paid"));
        s.World.Zones.Remove("path"); s.Step();
        Assert.False(s.Scenario.Probes["clear"].Met);
        Assert.False(s.Scenario.State.Flag("paid"), "paid for a path that is gone");
    }
    // 14
    [Fact]
    public void ALoopOfTwoRulesDoesNotCostOthersTheirEvents()
    {
        var s = ScenarioKit.Flat(); var sc = s.Scenario;
        sc.LoadJson("""{ "flags":{"dawn":false}, "timers":[{"name":"a_tick","after":"1t","every":"1t","start":true},{"name":"dawn","after":"10t","start":true}], "triggers":[{"name":"l0","on":{"timer":"a_tick"},"do":[{"raise":"x"},{"raise":"x"}]},{"name":"l","on":{"event":"x"},"do":[{"raise":"x"},{"raise":"x"}]}, {"name":"d","on":{"timer":"dawn"},"do":[{"raise":"lose"}]},{"name":"e","on":{"event":"lose"},"do":[{"set":"dawn","to":true}]}] }""");
        s.Run(1);
        Assert.True(sc.Timers["dawn"].Fired == 1 && sc.State.Flag("dawn"), $"fired {sc.Timers["dawn"].Fired}, overflows {sc.Overflows}");
    }
    // 15
    [Fact]
    public void NextStageWithoutStagesDoesNotWin()
    {
        var s = ScenarioKit.Flat();
        s.Scenario.LoadJson("""{ "autoResolve":true, "objectives":[{"name":"o"}], "triggers":[{"name":"n","on":{"event":"go"},"do":[{"stage":"next"}]}] }""");
        s.Scenario.Raise("go"); Assert.Equal(ScenarioOutcome.None, s.Scenario.Outcome);
    }
    // 16/17
    [Theory]
    [InlineData("""{ "triggers":[{"name":"x","on":{"entity":"a:b","state":"on","becomes":true},"do":[]}] }""")]
    [InlineData("""{ "triggers":[{"name":"x","on":{"entity":"a","used":"open","becomes":true},"do":[]}] }""")]
    [InlineData("""{ "timers":[{"name":"x","at":"07:30","every":"90t"}] }""")]
    public void RoundTripKeepsTheRule(string json)
    {
        var a = ScenarioKit.Flat().Scenario; a.LoadJson(json); var b = ScenarioKit.Flat().Scenario; b.LoadJson(a.ToJson());
        Assert.Equal(a.ToJson(), b.ToJson());
        for (int i = 0; i < a.Triggers.All.Count; i++) Assert.Equal(a.Triggers.All[i].On, b.Triggers.All[i].On);
    }
    [Fact]
    public void ASectionWrittenTwiceIsAnError()
    {
        var a = ScenarioKit.Flat().Scenario;
        var ex = Record.Exception(() => a.LoadJson("""{ "triggers":[{"name":"x","on":{"event":"e"},"do":[]}], "triggers":[{"name":"y","on":{"event":"e"},"do":[]}] }"""));
        Assert.True(ex is ScenarioDataException || a.Triggers.All.Count == 2, $"{a.Triggers.All.Count} trigger(s), no error");
    }
    [Fact]
    public void AFlagOnlyTheSaveKnowsIsNotAKnownName()
    {
        var a = ScenarioKit.Flat(); a.Scenario.State.SetFlag("made", true);
        var b = ScenarioKit.Flat(); _ = b.Scenario; Load(b.World, Saved(a.World));
        Assert.ThrowsAny<Exception>(() => b.Scenario.LoadJson("""{ "triggers":[{"name":"x","on":{"flag":"made"},"do":[]}] }"""));
    }
    // 22
    [Fact]
    public void LoadedIsNotToldWhileTheFileIsPutInPlace()
    {
        var s = ScenarioKit.Flat(); var a = s.Spawn("a", new(3, 1, 3)); var sc = s.Scenario; sc.State.SetCounter("c", 7); s.Step();
        byte[] f = Saved(s.World); var seen = new List<long>();
        sc.Loaded += () => seen.Add(sc.State.Counter("c"));
        s.World.Reloaded += () => sc.State.SetFlag("reloaded", true);
        Load(s.World, f); s.Step();
        Assert.Equal([7L], seen);
    }
    // turn-based: long settling and moments
    [Fact]
    public void AChainOfTimersRunsTheSameWhileTheWorldSettles()
    {
        Simulation Make() { var s = ScenarioKit.Flat(); s.Spawn("a", new(3, 1, 3)); s.Scenario.LoadJson("""{ "counters":{"n":0}, "timers":[{"name":"c","after":"1t","start":true}], "triggers":[{"name":"t","on":{"timer":"c"},"do":[{"add":"n"},{"start":"c"}]}] }"""); return s; }
        var real = Make(); for (int i = 0; i < 60; i++) real.Step();
        var turn = Make(); turn.EnterTurnMode(); long before = turn.Scenario.Clock.Ticks; turn.EndTurn();
        Assert.Equal(60, turn.Scenario.Clock.Ticks - before);
        Assert.Equal(real.Scenario.State.Counter("n"), turn.Scenario.State.Counter("n"));
    }

    [Fact]
    public void ManyAgentsEnteringZonesAtOnceAreAllHeard()
    {
        var s = ScenarioKit.Flat(); for (int i = 0; i < 3; i++) s.Zone("z" + i, new(0, 1, 0), new(31, 1, 31));
        for (int i = 0; i < 400; i++) s.Spawn("a" + i, new(i % 32, 1, i / 32));
        s.Scenario.LoadJson("""{ "counters":{"n":0}, "triggers":[{"name":"t","on":{"enter":"*"},"do":[{"add":"n"}]}] }""");
        s.Run(1);
        Assert.Equal((1200L, 0L), (s.Scenario.State.Counter("n"), s.Scenario.Overflows));
    }
    [Fact]
    public void TurnEndedInTheFirstStepAfterALoadIsHeard()
    {
        Simulation Make()
        {
            var s = ScenarioKit.Flat();
            s.Scenario.LoadJson("""{ "counters":{"ends":0}, "triggers":[{"name":"t","on":{"turn":"end"},"do":[{"add":"ends"}]}] }""");
            s.AddSystem("pass", StepPhase.BeforeAgents, 0, i => { if (i.Tick == 5) s.EndTurn(); });
            return s;
        }
        var a = Make(); a.Spawn("a", new(3, 1, 3)); a.Spawn("b", new(6, 1, 3)); a.EnterTurnMode(); for (int i = 0; i < 4; i++) a.Step();
        var b = Resume(a, Make); for (int i = 0; i < 3; i++) { a.Step(); b.Step(); }
        Assert.Equal((1L, 1L), (a.Scenario.State.Counter("ends"), b.Scenario.State.Counter("ends")));
    }

    // A probe zone that grows by cells already in order: what the objective shows stays behind.
    [Fact]
    public void AnObjectiveFollowsAProbeWhoseZoneGrows()
    {
        var s = ScenarioKit.Flat(); s.Zone("path", new(3, 1, 3), new(5, 1, 3)); s.World.SetFill(new(3, 1, 3), s.World.Materials.Id("snow"), 200);
        s.Scenario.LoadJson("""{ "probes":[{"name":"clear","zone":"path","test":"fill_below","limit":40}], "objectives":[{"name":"job","probe":"clear"}] }""");
        s.Step(); s.Step(); var o = s.Scenario.Objectives["job"]; Assert.Equal((2L, 3L), (o.Progress, o.Target));
        s.Zone("path", new(3, 1, 3), new(12, 1, 3)); s.Step(); s.Step();
        Assert.Equal((9L, 10L), (o.Progress, o.Target));
    }
    [Theory] [InlineData("deep-not")] [InlineData("deep-brackets")]
    public void DeepConditionIsRefused(string how)
    {
        string c = how == "deep-not" ? string.Concat(Enumerable.Repeat("not ", 100000)) + "true" : new string('(', 100000) + "true" + new string(')', 100000);
        var sc = ScenarioKit.Flat().Scenario; Assert.Throws<ScenarioDataException>(() => sc.LoadJson("{ \"triggers\":[{\"name\":\"x\",\"on\":{\"event\":\"e\"},\"if\":\"" + c + "\",\"do\":[]}] }"));
    }
    // A daily timer long overdue on a very short day.
    [Fact]
    public void AStepAfterABigRateDoesNotWalkDayByDay()
    {
        var s = ScenarioKit.Flat(); s.Scenario.LoadJson("""{ "clock":{"dayLength":"1s","rate":2000000000}, "timers":[{"name":"d","at":"00:00","daily":true}] }""");
        var t = System.Diagnostics.Stopwatch.StartNew(); for (int i = 0; i < 20; i++) s.Step();
        Assert.True(t.Elapsed.TotalMilliseconds < 200, $"{t.Elapsed.TotalMilliseconds / 20:0} ms a step");
    }
    // Old events of a zone after the load in the first step: change between load and step
    [Fact]
    public void AZoneChangedAfterTheLoadBeforeTheFirstStepIsNoticed()
    {
        Simulation Make() { var s = ScenarioKit.Flat(); s.Zone("pad", new(10, 1, 10), new(11, 1, 11)); s.Scenario.LoadJson("""{ "counters":{"in":0}, "triggers":[{"name":"i","on":{"enter":"pad"},"do":[{"add":"in"}]}] }"""); return s; }
        var a = Make(); a.Spawn("x", new(4, 1, 4)); a.Step(); var b = Resume(a, Make);
        foreach (var s in new[] { a, b }) { s.Zone("pad", new(3, 1, 3), new(5, 1, 5)); s.Step(); }
        Assert.Equal((1L, 1L), (a.Scenario.State.Counter("in"), b.Scenario.State.Counter("in")));
    }

    // One damaged number, otherwise a good block: the clock 2^52 ticks on, a daily timer due on day 1.
    [Fact]
    public void ADamagedClockIsRefusedOrStepsQuickly()
    {
        Simulation Make() { var s = ScenarioKit.Flat(); s.Scenario.LoadJson("""{ "timers":[{"name":"d","at":"06:00","daily":true}] }"""); return s; }
        var a = Make(); a.Step(); var w = new World(MaterialTable.CreateDefault()); Load(w, Saved(a.World));
        byte[] b = a.World.CollectState().First(x => x.Key == Scenario.StateKey).Bytes; b[14] = 16; // ClockTicks |= 2^52
        w.AttachState(Scenario.StateKey, Scenario.StateVersion, x => x.Write(b), (r, _) => { r.ReadBytes(b.Length); return () => { }; });
        var c = Make(); try { Load(c.World, Saved(w)); } catch (InvalidDataException) { return; }
        var t = System.Diagnostics.Stopwatch.StartNew(); c.Step();
        Assert.True(t.Elapsed.TotalSeconds < 1, $"one step took {t.Elapsed.TotalSeconds:0.0} s");
    }
    // A handler that loads: rules after the load.
    [Fact]
    public void LoadInsideAHandlerThenPlayEqualsLoadOutside()
    {
        Simulation Make() { var s = ScenarioKit.Flat(); s.Zone("pad", new(4, 1, 4), new(5, 1, 5)); s.Scenario.LoadJson(ScenarioSaveTests.Rules.Replace("strip", "pad").Replace("yard\"", "pad\"").Replace("count(yard)", "count(pad)")); s.Spawn("a", new(4, 1, 4)); return s; }
        var src = Make(); for (int i = 0; i < 100; i++) src.Step(); byte[] f = Saved(src.World);
        var outside = Make(); outside.Step(); Load(outside.World, f);
        var inside = Make(); inside.Step(); bool once = true;
        inside.Scenario.EventRaised += e => { if (e.Name == "go" && once) { once = false; Load(inside.World, f); } };
        inside.Scenario.Raise("go");
        for (int i = 0; i < 300; i++) { outside.Step(); inside.Step(); }
        Assert.Equal(Raw(outside.World), Raw(inside.World));
    }

    const string OneShot = """{ "counters":{"n":0}, "triggers":[{"name":"trap","on":{"enter":"pit"},"do":[{"add":"n"}]},{"name":"other","on":{"event":"e"},"do":[{"add":"n"}]}] }""";
    [Fact]
    public void RulesCanBeSetUpAfterLoadingASaveWhoseZoneWasRemovedInPlay()
    {
        var a = ScenarioKit.Flat(); a.Zone("pit", new(4, 1, 4), new(4, 1, 4)); a.Scenario.LoadJson(OneShot); a.Spawn("x", new(4, 1, 4)); a.Step();
        a.World.Zones.Remove("pit"); a.Step();
        var b = ScenarioKit.Flat(); _ = b.Scenario; Load(b.World, Saved(a.World));
        Assert.Null(Record.Exception(() => b.Scenario.LoadJson(OneShot)));
    }
    [Fact]
    public void ARuleWhoseZoneTheLoadedFileDoesNotHaveIsReported()
    {
        var a = ScenarioKit.Flat(); a.Zone("lobby", new(4, 1, 4), new(4, 1, 4)); _ = a.Scenario; a.Step();
        var b = ScenarioKit.Flat(); b.Zone("pit", new(4, 1, 4), new(4, 1, 4)); b.Scenario.LoadJson(OneShot); Load(b.World, Saved(a.World)); b.Step();
        Assert.False(b.World.Zones.Has("pit"));
        Assert.True(b.Scenario.LoadMismatches.Any(m => m.Contains("pit")), string.Join(";", b.Scenario.LoadMismatches));
    }
    [Fact]
    public void AProbeWhoseZoneTheLoadedFileDoesNotHaveDoesNotPay()
    {
        var a = ScenarioKit.Flat(); _ = a.Scenario; a.Step();
        var b = ScenarioKit.Flat(); b.Zone("path", new(3, 1, 3), new(5, 1, 3)); b.World.SetFill(new(3, 1, 3), b.World.Materials.Id("snow"), 200);
        b.Scenario.LoadJson("""{ "flags":{"paid":false}, "probes":[{"name":"clear","zone":"path","test":"fill_below","limit":40}], "triggers":[{"name":"pay","on":{"probe":"clear","becomes":0},"do":[{"set":"paid","to":true}]}] }""");
        Load(b.World, Saved(a.World)); b.Step();
        Assert.False(b.Scenario.State.Flag("paid"));
    }
    [Fact]
    public void ZonesOfAStampedPrefabWorkInRules()
    {
        var level = Sim.Levels.LevelReader.Read("""
level 1
size 12 4 12
legend
# = solid stone
end
box # 0,0,0..11,0,11
prefab hut
size 3 3 3
zone room 0,0,0..2,2,2
end prefab
stamp hut 4,1,4 as=west
""");
        var s = new Simulation(level.World); var a = s.Spawn("a", new(1, 1, 1));
        s.Scenario.LoadJson("""{ "counters":{"n":0}, "triggers":[{"name":"t","on":{"enter":"west.room"},"if":"inside(west.room) and count(west.room) == 1","do":[{"add":"n"}]}] }""");
        s.Step(); s.Teleport(a, new(5, 1, 5)); s.Step(); Assert.Equal(1, s.Scenario.State.Counter("n"));
        var b = new Simulation(new World(MaterialTable.CreateDefault())); Load(b.World, Saved(s.World)); b.Scenario.LoadJson(s.Scenario.ToJson());
        s.Teleport(s.Agents[0], new(1, 1, 1)); b.Teleport(b.Agents[0], new(1, 1, 1)); s.Step(); b.Step(); Assert.Equal(Raw(s.World), Raw(b.World));
    }
}
