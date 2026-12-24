using Sim;
using Sim.Scenarios;
using static Sim.Tests.LoadFixTests;

namespace Sim.Tests;

public class ScenarioReview7Tests
{
    static void Note(string s) { }
    static byte[] Raw(World w) => Unzip(Saved(w));
    // a "wait" that gives up after 8 s or 3 GiB allocated by its own thread, and what it cost
    sealed class Meter
    {
        public System.Diagnostics.Stopwatch W = new(); public bool Cut; public long Calls, Peak, Before;
        public Simulation Make(string json, bool listener)
        {
            var s = ScenarioKit.Flat(); s.Scenario.RegisterAction("wait", (sc, _, a) => { Calls++; if (Calls % 20 == 0) Peak = Math.Max(Peak, GC.GetAllocatedBytesForCurrentThread()); Cut |= W.Elapsed.TotalSeconds > 8 || Peak - Before > 3L << 30; if (!Cut) sc.Clock.Advance(long.Parse(a!)); });
            s.Scenario.LoadJson(json); if (listener) { long n = 0; s.Scenario.EventRaised += _ => n++; } return s;
        }
        public void Run(string what, Simulation s, Action go)
        {
            Before = GC.GetAllocatedBytesForCurrentThread(); W.Start(); go(); W.Stop(); Peak = Math.Max(Peak, GC.GetAllocatedBytesForCurrentThread());
            string line = $"{what}: {(Cut ? "CUT OFF" : "ended")} after {Calls} waits, {W.ElapsedMilliseconds} ms, allocated {Math.Max(0, Peak - Before) >> 20} MiB, clock {s.Scenario.Clock.Ticks / 216000.0:0.0} h, overflows {s.Scenario.Overflows}"; Note(line);
            Assert.True(!Cut && W.Elapsed.TotalSeconds < 2, line);
        }
    }
    [Theory]
    [InlineData(600, 600, false)] [InlineData(1800, 1800, false)] [InlineData(3600, 3600, false)] [InlineData(28800, 3600, false)] [InlineData(3600, 3600, true)] [InlineData(28800, 3600, true)]
    public void G1StopAndWait(int night, int wait, bool listener)
    {
        var m = new Meter(); var s = m.Make($$"""{ "timers":[{"name":"tick","after":"1s","every":"1s","start":true},{"name":"beat","after":"1s","every":"1s","start":true}],"triggers":[{"name":"bed","on":{"event":"sleep"},"do":[{"call":"wait","arg":"{{night * 60}}"}]},{"name":"r","on":{"timer":"tick"},"do":[{"stop":"tick"},{"call":"wait","arg":"{{wait * 60}}"}]}] }""", listener);
        m.Run($"G1 night {night} wait {wait} listener {listener}", s, () => s.Scenario.Raise("sleep"));
    }
    [Theory] [InlineData("00:05", "0.1s", false)] [InlineData("00:01", "0.1s", false)] [InlineData("00:05", "0.1s", true)] [InlineData("00:01", "0.1s", true)]
    public void G1WithoutStop(string every, string beat, bool listener)
    {
        var m = new Meter(); var s = m.Make($$"""{ "clock":{"rate":1,"time":"22:00"},"timers":[{"name":"rounds","at":"00:00","every":"{{every}}","until":"06:00","daily":true},{"name":"beat","after":"1s","every":"{{beat}}","start":true}],"triggers":[{"name":"bed","on":{"event":"sleep"},"do":[{"call":"wait","arg":"1944000"}]},{"name":"r","on":{"timer":"rounds"},"do":[{"call":"wait","arg":"216000"}]}] }""", listener);
        m.Run($"G1 without stop, every {every}, beat {beat}, listener {listener}", s, () => s.Scenario.Raise("sleep"));
    }
    [Theory] [InlineData(false)] [InlineData(true)]
    public void BreakfastIsWhole(bool listener)
    {
        var m = new Meter(); var s = m.Make("""{ "clock":{"rate":1,"time":"22:00"},"timers":[{"name":"tick","after":"1s","every":"1s","start":true},{"name":"six","at":"06:00","daily":true}],"triggers":[{"name":"bed","on":{"event":"sleep"},"do":[{"call":"wait","arg":"1728000"}]},{"name":"breakfast","on":{"timer":"six"},"do":[{"call":"wait","arg":"108000"}]}] }""", listener);
        m.Run($"breakfast, listener {listener}", s, () => s.Scenario.Raise("sleep")); Assert.Equal((8 * 3600 + 1800L, 0L), (s.Scenario.Clock.Ticks / 60, s.Scenario.Overflows));
    }
    // another way past both allowances: the rule waits and then raises its own event; every wait is a first one, about the outside event itself
    [Theory] [InlineData(60, "1s", false)] [InlineData(3600, "1s", false)] [InlineData(3600, "0.1s", false)] [InlineData(3600, "1s", true)] [InlineData(3600, "0.1s", true)]
    public void ARuleThatWaitsAndRaisesItselfAgainIsBounded(int wait, string beat, bool listener)
    {
        var m = new Meter(); var s = m.Make($$"""{ "timers":[{"name":"beat","after":"1s","every":"{{beat}}","start":true}],"triggers":[{"name":"hourly","on":{"event":"hour"},"do":[{"call":"wait","arg":"{{wait * 60}}"},{"raise":"hour"}]}] }""", listener);
        m.Run($"wait {wait} s and raise again, beat {beat}, listener {listener}", s, () => s.Scenario.Raise("hour"));
    }
    // many timers at once: a moment is one, whatever comes due in it
    [Theory] [InlineData(100, false)] [InlineData(100, true)]
    public void ManyTimersAMoment(int timers, bool listener)
    {
        var m = new Meter(); var s = m.Make("{ \"timers\":[{\"name\":\"tick\",\"after\":\"1s\",\"every\":\"1s\",\"start\":true}," + string.Join(",", Enumerable.Range(0, timers).Select(i => $$"""{"name":"b{{i}}","after":"1s","every":"0.1s","start":true}""")) + """],"triggers":[{"name":"bed","on":{"event":"sleep"},"do":[{"call":"wait","arg":"3600"}]},{"name":"r","on":{"timer":"tick"},"do":[{"stop":"tick"},{"call":"wait","arg":"216000"}]}] }""", listener);
        m.Run($"{timers} timers at every 0.1 s, listener {listener}", s, () => s.Scenario.Raise("sleep"));
    }
    // a limit that means "none" or "nothing"
    [Theory] [InlineData(-1, false)] [InlineData(0, false)] [InlineData(-1, true)] [InlineData(0, true)]
    public void ASaveWithAnOddLimitLoads(int limit, bool events)
    {
        Simulation Make() { var s = ScenarioKit.Flat(); if (events) s.Scenario.MaxEventsPerStep = limit; else typeof(Scenario).GetProperty("MaxMomentsPerStep")?.SetValue(s.Scenario, limit); s.Scenario.LoadJson("""{ "counters":{"n":0},"triggers":[{"name":"t","on":{"event":"x"},"do":[{"add":"n"}]}] }"""); return s; }
        var a = Make(); byte[]? f = null; a.Scenario.EventRaised += _ => f ??= Saved(a.World); a.Scenario.Raise("x"); var b = Make(); Load(b.World, f!); b.Step(); Assert.Equal(1, b.Scenario.State.Counter("n"));
    }

    // does it matter to the play whether anybody listens (a log, a UI, a replay without one)?
    [Fact]
    public void ALogDoesNotChangeWhatHappens()
    {
        (long, long) Play(bool log)
        {
            var s = ScenarioKit.Flat(); s.Scenario.RegisterAction("wait", (sc, _, a) => sc.Clock.Advance(long.Parse(a!)));
            s.Scenario.LoadJson("""{ "counters":{"n":0},"timers":[{"name":"beat","after":"1s","every":"1s","start":true}],"stages":[{"name":"s0","advanceWhen":"n >= 1"},{"name":"s1","advanceWhen":"n >= 2"},{"name":"s2","advanceWhen":"n >= 3"},{"name":"s3"}],"triggers":[{"name":"go","on":{"event":"go"},"do":[{"add":"n"},{"call":"wait","arg":"600"}]},{"name":"next","on":{"stage":"*"},"if":"n > 0","do":[{"add":"n"},{"call":"wait","arg":"600"}]}] }""");
            s.Step(); long t = s.Scenario.Clock.Ticks; if (log) s.Scenario.EventRaised += _ => { }; s.Scenario.Raise("go"); Note($"log {log}: {s.Scenario.Clock.Ticks - t} ticks passed, stage {s.Scenario.Objectives.CurrentStage?.Name}, overflows {s.Scenario.Overflows}, {s.Scenario.LastOverflow}"); return (s.Scenario.Clock.Ticks - t, s.Scenario.Overflows);
        }
        Assert.Equal(Play(false), Play(true));
    }
}
