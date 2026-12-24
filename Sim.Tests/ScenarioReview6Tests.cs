using Sim;
using Sim.Scenarios;
using static Sim.Tests.LoadFixTests;

namespace Sim.Tests;

public class ScenarioReview6Tests
{
    static void Note(string s) { }
    static byte[] Raw(World w) => Unzip(Saved(w));
    static Simulation Make(string json, int max = 1000, Func<bool>? cut = null)
    {
        var s = ScenarioKit.Flat(); s.Scenario.MaxEventsPerStep = max;
        s.Scenario.RegisterAction("wait", (sc, _, a) => { if (cut?.Invoke() != true) sc.Clock.Advance(long.Parse(a!)); });
        s.Scenario.RegisterAction("hear", (sc, _, _) => Hear(s));
        s.Scenario.LoadJson(json); return s;
    }
    const string Late = """{ "triggers":[{"name":"late","on":{"timer":"beat"},"do":[{"add":"n"}]}] }""";
    static void Hear(Simulation s) { if (s.Scenario.Triggers.Find("late") == null) s.Scenario.LoadJson(Late); }

    // A1: the rule silences its own timer before it waits, so nothing it waits over is heard; every firing that waited does so again
    [Theory] [InlineData(600, 600)] [InlineData(1800, 1800)] [InlineData(3600, 3600)] [InlineData(28800, 3600)]
    public void ARuleThatStopsItsTimerAndWaitsIsBounded(int night, int wait)
    {
        var w = new System.Diagnostics.Stopwatch(); bool cut = false; long calls = 0, peak = 0, before = 0;
        var s = Make($$"""{ "timers":[{"name":"tick","after":"1s","every":"1s","start":true},{"name":"beat","after":"1s","every":"1s","start":true}],"triggers":[{"name":"bed","on":{"event":"sleep"},"do":[{"call":"wait","arg":"{{night * 60}}"}]},{"name":"r","on":{"timer":"tick"},"do":[{"stop":"tick"},{"call":"wait","arg":"{{wait * 60}}"}]}] }""",
            cut: () => { calls++; if (calls % 100 == 0) peak = Math.Max(peak, GC.GetAllocatedBytesForCurrentThread()); return cut |= w.Elapsed.TotalSeconds > 8 || peak - before > 3L << 30; });
        before = GC.GetAllocatedBytesForCurrentThread(); w.Start(); s.Scenario.Raise("sleep");
        string line = $"stop+wait, night {night} s, wait {wait} s: {(cut ? "CUT OFF" : "ended")} after {calls} waits, {w.ElapsedMilliseconds} ms, allocated {(peak - before) >> 20} MiB, clock {s.Scenario.Clock.Ticks / 3600 / 60} h, overflows {s.Scenario.Overflows}"; Note(line);
        Assert.True(!cut && w.Elapsed.TotalSeconds < 2, line);
    }
    // A1b: without the trick: a timer with an end of its day (every minute until 06:00), a night's sleep past that end, and its rule waits an hour
    [Theory] [InlineData("00:05", "1s")] [InlineData("00:01", "1s")] [InlineData("00:05", "0.1s")] [InlineData("00:01", "0.1s")]
    public void ARuleOnATimerThatHasEndedForTodayIsBounded(string every, string beat)
    {
        var w = new System.Diagnostics.Stopwatch(); bool cut = false; long calls = 0, peak = 0, before = 0;
        var s = Make($$"""{ "clock":{"rate":1,"time":"22:00"},"timers":[{"name":"rounds","at":"00:00","every":"{{every}}","until":"06:00","daily":true},{"name":"beat","after":"1s","every":"{{beat}}","start":true}],"triggers":[{"name":"bed","on":{"event":"sleep"},"do":[{"call":"wait","arg":"1944000"}]},{"name":"r","on":{"timer":"rounds"},"do":[{"call":"wait","arg":"216000"}]}] }""",
            cut: () => { calls++; peak = Math.Max(peak, GC.GetAllocatedBytesForCurrentThread()); return cut |= w.Elapsed.TotalSeconds > 8 || peak - before > 3L << 30; });
        before = GC.GetAllocatedBytesForCurrentThread(); w.Start(); s.Scenario.Raise("sleep"); peak = Math.Max(peak, GC.GetAllocatedBytesForCurrentThread());
        string line = $"rounds every {every} until 06:00, slept to 07:00, rule waits 1 h, unheard beat {beat}: {(cut ? "CUT OFF" : "ended")} after {calls} waits, {w.ElapsedMilliseconds} ms, allocated {(peak - before) >> 20} MiB, clock {s.Scenario.Clock.Ticks / 3600 / 60} h, overflows {s.Scenario.Overflows}"; Note(line);
        Assert.True(!cut && w.Elapsed.TotalSeconds < 2, line);
    }
    // A2: the same without the trick: a rule that waits a little less than its timer's period, all night
    [Theory] [InlineData("60s", 59, "1s")] [InlineData("60s", 59, "0.1s")] [InlineData("300s", 299, "0.1s")]
    public void ARuleThatWaitsLessThanItsPeriodAllNight(string period, int wait, string beat)
    {
        var s = Make($$"""{ "timers":[{"name":"tick","after":"{{period}}","every":"{{period}}","start":true},{"name":"beat","after":"1s","every":"{{beat}}","start":true}],"triggers":[{"name":"bed","on":{"event":"sleep"},"do":[{"call":"wait","arg":"1728000"}]},{"name":"r","on":{"timer":"tick"},"do":[{"call":"wait","arg":"{{wait * 60}}"}]}] }""");
        var w = System.Diagnostics.Stopwatch.StartNew(); s.Scenario.Raise("sleep"); Note($"night of 8 h, every {period} wait {wait} s, beat {beat}: {w.ElapsedMilliseconds} ms, clock {s.Scenario.Clock.Ticks / 3600.0 / 60:0.0} h, overflows {s.Scenario.Overflows}");
        Assert.True(w.Elapsed.TotalSeconds < 2);
    }
    // A3: a rule on any timer hears the beat, so the wait is charged for it
    [Fact]
    public void ARuleOnAnyTimerIsCharged()
    {
        var s = Make("""{ "counters":{"n":0},"timers":[{"name":"beat","after":"1s","every":"1s","start":true},{"name":"six","after":"100s","start":true}],"triggers":[{"name":"any","enabled":false,"on":{"timer":"*"},"do":[{"add":"n"}]},{"name":"bed","on":{"event":"sleep"},"do":[{"call":"wait","arg":"6000"}]},{"name":"six","on":{"timer":"six"},"do":[{"call":"wait","arg":"120000"}]}] }""");
        s.Scenario.Raise("sleep"); Note($"any timer, disabled rule: {s.Scenario.Clock.Ticks - 6000} of 120000 ticks passed; {s.Scenario.LastOverflow}"); Assert.Equal(6000 + 60000, s.Scenario.Clock.Ticks);
    }
    // B: who hears what changes in the middle of the waits; a save about every event, played on
    static readonly string[] Levels =
    [
        """{ "counters":{"n":0},"timers":[{"name":"t","after":"2s","every":"2s","start":true},{"name":"beat","after":"1s","every":"1s","start":true}],"triggers":[{"name":"go","on":{"event":"go"},"do":[{"call":"wait","arg":"600"}]},{"name":"r","on":{"timer":"t"},"do":[{"call":"wait","arg":"1000"},{"call":"hear"},{"add":"n"},{"call":"wait","arg":"500"}]}] }""",
        """{ "counters":{"n":0},"timers":[{"name":"t","after":"2s","every":"2s","start":true},{"name":"beat","after":"1s","every":"1s","start":true}],"triggers":[{"name":"b","enabled":false,"on":{"timer":"beat"},"do":[{"add":"n"},{"disable":"b"}]},{"name":"go","on":{"event":"go"},"do":[{"call":"wait","arg":"600"}]},{"name":"r","on":{"timer":"t"},"do":[{"enable":"b"},{"call":"wait","arg":"400"},{"stop":"t"},{"call":"wait","arg":"400"},{"start":"t"}]}] }""",
    ];
    [Theory] [InlineData(0, false)] [InlineData(1, false)] [InlineData(0, true)] [InlineData(1, true)]
    public void ASaveWhileWhoHearsChangesGoesOnTheSame(int level, bool listener)
    {
        int saves = 0, bad = 0; string first = ""; long overs = 0;
        void Wire(Simulation s) { if (listener) s.Scenario.Timers.Fired += t => { if (t.Name == "beat" && t.Fired % 7 == 3) s.Scenario.Clock.Advance(130); if (t.Name == "beat" && t.Fired == 12) Hear(s); }; }
        for (int k = 0; k < 400; k++)
        {
            var a = Make(Levels[level], 15); Wire(a); byte[]? f = null; int seen = 0; bool late = false; a.Scenario.Triggers.Fired += (_, _) => { if (seen++ == k) { f = Saved(a.World); late = a.Scenario.Triggers.Find("late") != null; } };
            a.Scenario.Raise("go"); if (f == null) break; saves++; overs = Math.Max(overs, a.Scenario.Overflows);
            var b = Make(Levels[level], 15); Load(b.World, f); if (late) Hear(b); if (!Unzip(f).AsSpan().SequenceEqual(Raw(b.World))) { bad++; first += $" {k}: resave"; continue; } Wire(b);
            for (int i = 0; i < 200; i++) { a.Step(); b.Step(); }
            if (!Raw(a.World).AsSpan().SequenceEqual(Raw(b.World))) { bad++; if (first.Length < 300) first += $" {k}: clock {a.Scenario.Clock.Ticks}/{b.Scenario.Clock.Ticks} over {a.Scenario.Overflows}/{b.Scenario.Overflows} n {a.Scenario.State.Counter("n")}/{b.Scenario.State.Counter("n")}"; }
        }
        Note($"heard changes, level {level} listener {listener}: {saves} saves, {bad} bad, overflows {overs} {first}"); Assert.True(bad == 0 && saves > 3, first);
    }
    // C: what At, OnClock and Daily do to a running timer: when does it fire next?
    [Theory] [InlineData("at")] [InlineData("clock on")] [InlineData("clock off")] [InlineData("at later")]
    public void ARunningTimerPutOnATimeOfDayFiresAtThatTime(string what)
    {
        var s = Make("""{ "clock":{"rate":60,"time":"05:00"},"timers":[{"name":"t","after":"600s","start":true},{"name":"c","after":"00:30","clock":true,"start":true},{"name":"u","at":"07:00","daily":true}] }"""); for (int i = 0; i < 100; i++) s.Step();
        var sc = s.Scenario; string name = what == "clock off" ? "c" : what == "at later" ? "u" : "t"; var t = sc.Timers[name]; string fired = "never"; sc.Timers.Fired += x => { if (x == t && fired == "never") fired = $"{sc.Clock.TimeOfDay / 3600:00}:{sc.Clock.TimeOfDay / 60 % 60:00}"; };
        switch (what) { case "at": t.At = 6 * 3600 * 60; break; case "clock on": t.OnClock = true; break; case "clock off": t.OnClock = false; break; case "at later": t.At = 8 * 3600 * 60; break; }
        sc.Clock.Advance(5 * 3600); Note($"running timer, {what}: fires at {fired} (clock was 05:01, five hours looked at)");
        if (what == "at") Assert.Equal("06:00", fired); if (what == "at later") Assert.Equal("08:00", fired);
    }
    // D: timers changed by a listener in the middle of a wait: it ends, and whatever fired is told
    [Fact]
    public void ATimerChangedInTheMiddleOfAWaitEnds()
    {
        var s = Make("""{ "clock":{"rate":60,"time":"05:00"},"timers":[{"name":"t","after":"1s","every":"1s","start":true},{"name":"u","after":"3s","every":"2s","start":true}],"triggers":[{"name":"r","on":{"timer":"t"},"do":[{"call":"wait","arg":"600"}]}] }""", 20); var sc = s.Scenario; long told = 0;
        sc.Timers.Fired += t => { told++; if (told < 200) { sc.Timers["u"].OnClock = told % 3 == 0; sc.Timers["t"].At = told % 5 == 0 ? 6 * 3600 * 60 : -1; sc.Timers["u"].Daily = told % 2 == 0; } };
        long got = sc.Clock.Advance(3000); Note($"changed in a wait: {got} of 3000, told {told}, fired {sc.Timers.All.Sum(t => t.Fired)}"); Assert.Equal((3000L, sc.Timers.All.Sum(t => t.Fired)), (got, told));
        var b = Raw(s.World); Load(s.World, Saved(s.World)); Assert.Equal(b, Raw(s.World));
    }
    // E: a load in the middle of a wait
    [Theory] [InlineData(false)] [InlineData(true)]
    public void ALoadInTheMiddleOfAWait(bool inRule)
    {
        var s = Make("""{ "timers":[{"name":"t","after":"1s","every":"1s","start":true}],"triggers":[{"name":"go","on":{"event":"go"},"do":[{"call":"wait","arg":"600"}]}] }"""); var f = Saved(s.World); bool once = false; int heard = 0;
        s.Scenario.Timers.Fired += t => { if (++heard == 3 && !once) { once = true; Load(s.World, f); } };
        long got = -1; if (inRule) s.Scenario.Raise("go"); else got = s.Scenario.Clock.Advance(600); Note($"load in a wait, in a rule {inRule}: returned {got}"); { var x = ScenarioKit.Flat(); _ = x.Scenario; Load(x.World, f); foreach (var (p, q) in x.World.CollectState().Zip(s.World.CollectState())) if (!p.Bytes.AsSpan().SequenceEqual(q.Bytes)) Note($"   block {p.Key} {p.Bytes.Length}/{q.Bytes.Length} {Convert.ToHexString(p.Bytes)} | {Convert.ToHexString(q.Bytes)}"); Note($"   ticks {s.Scenario.Clock.Ticks} fired {s.Scenario.Timers["t"].Fired} queue {s.Scenario.QueueCount} pending {s.Scenario.LoadPending}"); }
        Assert.Equal(Unzip(f), Raw(s.World)); if (!inRule) Assert.Equal(180, got);
        Assert.Equal(60, s.Scenario.Clock.Advance(60)); Assert.Equal(1, s.Scenario.Timers["t"].Fired);
    }
    // F: jumps at and beyond the limit
    [Fact]
    public void AJumpBeyondTheLimitChangesNothingAndTheNextOneWorks()
    {
        var s = Make("""{ "timers":[{"name":"six","at":"06:00","daily":true}] }"""); var sc = s.Scenario; var days = new List<int>(); sc.EventRaised += e => { if (e.Kind == ScenarioEventKind.Day) { days.Add(sc.Clock.Day); sc.Clock.JumpTo(sc.Clock.Day + 1, 0); } };
        sc.Clock.JumpTo(2, 0); long over = sc.Overflows; int d = sc.Clock.Day; sc.Clock.JumpTo(10, 0); Note($"jumps: told {string.Join(" ", days)}, overflows {over} then {sc.Overflows}, skipped {sc.Timers.Skipped}; {sc.LastOverflow}"); Assert.Equal((4, 1L, 12), (d, over, sc.Clock.Day));
    }
}
