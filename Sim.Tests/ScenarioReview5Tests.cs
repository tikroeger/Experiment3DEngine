using Sim;
using Sim.Scenarios;
using static Sim.Tests.LoadFixTests;

namespace Sim.Tests;

public class ScenarioReview5Tests
{
    static void Note(string s) { }
    static byte[] Raw(World w) => Unzip(Saved(w));
    static Simulation Make(string json, bool populate = true, int max = 1000)
    {
        var s = ScenarioKit.Flat(); s.Scenario.MaxEventsPerStep = max;
        s.Scenario.RegisterAction("wait", (sc, _, a) => sc.Clock.Advance(long.Parse(a!)));
        s.Scenario.RegisterAction("until", (sc, _, a) => { long d = ScenarioClock.ParseTime(a!) - sc.Clock.TimeOfDay; if (d <= 0) d += 86400; sc.Clock.Advance(d * 60 * sc.Clock.RateDen / sc.Clock.RateNum); });
        s.Scenario.RegisterAction("nextday", (sc, _, _) => sc.Clock.JumpTo(sc.Clock.Day + 1, 0));
        s.Scenario.LoadJson(json); if (populate) for (int i = 0; i < 4; i++) s.World.Entities.SpawnOnFace("lamp", new(4 + i * 3, 1, 9), Axis.Z)!.Set(StateKeys.On, false);
        return s;
    }

    // W1: an ordinary night: a bed, a one-second timer, daily alarms; nothing waits inside it
    [Fact]
    public void SleepUntilMorningPassesWholeAndFiresEverything()
    {
        var s = Make("""{ "clock":{"rate":1,"time":"22:00"},"counters":{"s":0,"a":0,"d":0},"timers":[{"name":"tick","after":"1s","every":"1s","start":true},{"name":"six","at":"06:00","daily":true},{"name":"mid","at":"23:30","daily":true}],"triggers":[{"name":"bed","on":{"event":"sleep"},"do":[{"call":"until","arg":"07:00"}]},{"name":"s","on":{"timer":"tick"},"do":[{"add":"s"}]},{"name":"a","on":{"timer":"six"},"do":[{"add":"a"}]},{"name":"m","on":{"timer":"mid"},"do":[{"add":"a"}]},{"name":"d","on":{"day":"start"},"do":[{"add":"d"}]}] }""");
        var w = System.Diagnostics.Stopwatch.StartNew(); s.Scenario.Raise("sleep"); var sc = s.Scenario; Note($"night: {w.ElapsedMilliseconds} ms");
        Assert.Equal((9 * 3600L, 2L, 1L, 0L, 2, 7 * 3600L, 9 * 3600 * 60L), (sc.State.Counter("s"), sc.State.Counter("a"), sc.State.Counter("d"), sc.Overflows, sc.Clock.Day, sc.Clock.TimeOfDay, sc.Clock.Ticks));
    }
    // W2: the alarm that rings in that night lets time pass itself (breakfast): two waits, no loop
    [Theory] [InlineData(true, 1800)] [InlineData(true, 900)] [InlineData(false, 1800)]
    public void ARuleSetOffInTheNightMayWaitToo(bool ticking, int seconds)
    {
        var s = Make($$"""{ "clock":{"rate":1,"time":"22:00"},"timers":[{"name":"tick","after":"1s","every":"1s","start":{{(ticking ? "true" : "false")}}},{"name":"six","at":"06:00","daily":true}],"triggers":[{"name":"bed","on":{"event":"sleep"},"do":[{"call":"until","arg":"06:00"}]},{"name":"breakfast","on":{"timer":"six"},"do":[{"call":"wait","arg":"{{seconds * 60}}"}]}] }""");
        s.Scenario.Raise("sleep"); var c = s.Scenario.Clock; Note($"breakfast ticking {ticking} {seconds} s: clock {c.Ticks / 60} s, {c.TimeOfDay - 21600} s of breakfast, overflows {s.Scenario.Overflows}, {s.Scenario.LastOverflow}");
        Assert.Equal((8 * 3600L + seconds, 0L), (c.Ticks / 60, s.Scenario.Overflows));
    }
    // W3: the same with JumpTo, whose limit is only looked at when the day is told
    [Fact]
    public void AJumpBeyondTheLimitPassesNoTime()
    {
        var s = Make("""{ "counters":{"d":0},"triggers":[{"name":"skip","on":{"day":"start"},"do":[{"add":"d"},{"call":"nextday"}]}] }""");
        var sc = s.Scenario; sc.Clock.JumpTo(2, 0); Note($"jump: day {sc.Clock.Day}, told {sc.State.Counter("d")}, overflows {sc.Overflows}, {sc.LastOverflow}");
        Assert.Equal(sc.Clock.Day - 1, sc.State.Counter("d"));
    }
    // W4: when the allowance runs out in the middle of a moment: is everything that counts as fired also told?
    [Fact]
    public void WhatHasFiredIsTold()
    {
        var s = Make("""{ "timers":[{"name":"a","after":"1s","every":"1s","start":true},{"name":"b","after":"1s","every":"1s","start":true},{"name":"c","after":"1s","every":"1s","start":true}], "triggers":[{"name":"doze","on":{"timer":"a"},"do":[{"call":"wait","arg":"600"}]}] }""", max: 10);
        var told = new Dictionary<string, long>(); s.Scenario.Timers.Fired += t => told[t.Name] = told.GetValueOrDefault(t.Name) + 1; for (int i = 0; i < 61; i++) s.Step();
        string line = string.Join(" ", s.Scenario.Timers.All.Select(t => $"{t.Name} fired {t.Fired} told {told.GetValueOrDefault(t.Name)}")); Note("moment: " + line);
        Assert.All(s.Scenario.Timers.All, t => Assert.Equal(t.Fired, told[t.Name]));
    }
    // W5: used up in one step; the next outside event has a fresh allowance
    [Fact]
    public void TheNextOutsideEventHasAFreshAllowance()
    {
        var s = Make("""{ "timers":[{"name":"t","after":"1s","every":"1s","start":true}],"triggers":[{"name":"doze","on":{"timer":"t"},"do":[{"call":"wait","arg":"600"}]}] }""", max: 10); var c = s.Scenario.Clock; var passed = new List<long>();
        for (int i = 0; i < 400; i++) { long t = c.Ticks; s.Step(); if (c.Ticks - t > 1) passed.Add(c.Ticks - t - 1); }
        Note("fresh: " + string.Join(" ", passed)); Assert.True(passed.Count > 3); Assert.Single(passed.Distinct());
    }
    // W6: two rules and a listener that wait about one event: each of the first waits is whole
    [Fact]
    public void SeveralWaitsAboutOneEventAreWhole()
    {
        var s = Make("""{ "timers":[{"name":"t","after":"1s","every":"1s","start":true}],"triggers":[{"name":"p","on":{"event":"x"},"do":[{"call":"wait","arg":"6000"},{"call":"wait","arg":"6000"}]},{"name":"q","on":{"event":"x"},"do":[{"call":"wait","arg":"6000"}]}] }""", max: 10);
        s.Scenario.EventRaised += e => { if (e.Name == "x") s.Scenario.Clock.Advance(6000); }; s.Scenario.Raise("x");
        Assert.Equal((24000L, 0L, 400L), (s.Scenario.Clock.Ticks, s.Scenario.Overflows, s.Scenario.Timers["t"].Fired));
    }
    // W7: a save about every event of a wait in a wait, played on
    public static readonly string[] Levels =
    [
        """{ "counters":{"n":0},"timers":[{"name":"t","after":"1s","every":"1s","start":true},{"name":"u","after":"2s","every":"2s","start":true}],"triggers":[{"name":"go","on":{"event":"go"},"do":[{"call":"wait","arg":"400"},{"add":"n"}]},{"name":"doze","on":{"timer":"t"},"do":[{"call":"wait","arg":"300"},{"entity":"lamp","toggle":"on"},{"add":"n"}]}] }""",
        """{ "counters":{"n":0},"timers":[{"name":"t","after":"1s","every":"1s","start":true}],"triggers":[{"name":"go","on":{"event":"go"},"do":[{"call":"wait","arg":"200"},{"raise":"go"}]},{"name":"a","on":{"timer":"t"},"do":[{"call":"wait","arg":"130"},{"add":"n"}]},{"name":"b","on":{"timer":"t"},"do":[{"call":"wait","arg":"70"},{"raise":"m"}]}] }""",
        """{ "counters":{"n":0},"timers":[{"name":"six","at":"06:00","daily":true}],"triggers":[{"name":"go","on":{"event":"go"},"do":[{"call":"nextday"}]},{"name":"skip","on":{"day":"start"},"do":[{"add":"n"},{"call":"nextday"},{"call":"until","arg":"07:00"}]},{"name":"six","on":{"timer":"six"},"do":[{"entity":"lamp","toggle":"on"},{"call":"wait","arg":"99999"}]}] }""",
    ];
    [Theory] [InlineData(0, "raised")] [InlineData(1, "raised")] [InlineData(2, "raised")] [InlineData(0, "fired")] [InlineData(1, "fired")] [InlineData(2, "fired")] [InlineData(0, "entity")] [InlineData(2, "entity")]
    public void ASaveAboutAnyEventOfAWaitGoesOnTheSame(int level, string where)
    {
        int saves = 0, bad = 0; string first = "";
        for (int k = 0; k < 2000; k++)
        {
            var a = Make(Levels[level], max: 12); byte[]? f = null; int seen = 0; void Save() { if (seen++ == k) f = Saved(a.World); }
            if (where == "raised") a.Scenario.EventRaised += _ => Save(); else if (where == "fired") a.Scenario.Triggers.Fired += (_, _) => Save(); else a.World.Entities.StateChanged += (_, _) => Save();
            a.Scenario.Raise("go"); if (f == null) break; saves++;
            var b = Make(Levels[level], false, 12); Load(b.World, f); if (!Unzip(f).AsSpan().SequenceEqual(Raw(b.World))) { bad++; first += $" {k}: resave"; continue; }
            for (int i = 0; i < 70; i++) { a.Step(); b.Step(); }
            if (!Raw(a.World).AsSpan().SequenceEqual(Raw(b.World))) { bad++; if (first.Length < 300) first += $" {k}: clock {a.Scenario.Clock.Ticks}/{b.Scenario.Clock.Ticks} over {a.Scenario.Overflows}/{b.Scenario.Overflows}"; }
        }
        Note($"level {level} {where}: {saves} saves, {bad} bad {first}"); Assert.True(bad == 0 && saves > 0, $"{bad} of {saves}: {first}");
    }
    // S2: two events wait about zones that are gone; a save about each, and a save in the loaded game
    [Fact]
    public void ZonesGoneWhileSpokenOfSurviveTwoSaves()
    {
        Simulation Make2() { var s = ScenarioKit.Flat(); s.Scenario.LoadJson("""{ "counters":{"n":0} }"""); return s; }
        var a = Make2(); foreach (var z in new[] { "a", "b", "c" }) a.Zone(z, new(2, 1, 2), new(5, 1, 5)); a.Spawn("x", new(3, 1, 3)); a.Step();
        string la = "", lb = ""; byte[]? fa = null, fb = null;
        a.Scenario.Zones.Left += (z, _) => { la += z.Name + z.Boxes.Count; }; a.Scenario.EventRaised += e => { if (e.Name == "a" && e.Kind == ScenarioEventKind.RegionLeave) { foreach (var z in new[] { "a", "b", "c" }) a.World.Zones.Remove(z); fa = Saved(a.World); } };
        a.Teleport(a.Agents[0], new(20, 1, 20)); a.Step(); string all = la;
        var b = Make2(); Load(b.World, fa!); b.Scenario.Zones.Left += (z, _) => lb += z.Name + z.Boxes.Count; b.Scenario.EventRaised += e => { if (e.Name == "b") fb = Saved(b.World); }; b.Step();
        string lc = ""; var c = Make2(); Load(c.World, fb!); c.Scenario.Zones.Left += (z, _) => lc += z.Name + z.Boxes.Count; c.Step();
        Assert.Equal(("a1b1c1", "a1b1c1", "b1c1"), (all, lb, lc)); // (c is a step ahead: the save was made at the start of b's)
    }
    // S5: a listener feeds the loop; a rule that only counts posts the event that is one too many
    [Theory] [InlineData(0)] [InlineData(1)]
    public void ALoopOfAListenersNamesNoBystander(int adds)
    {
        var s = Make("""{ "counters":{"n":0,"m":0},"triggers":[{"name":"bystander","on":{"event":"x"},"do":[{"add":"n"},{"add":"m"}]}] }"""); s.Scenario.MaxEventsPerStep = 1000 + adds;
        s.Scenario.EventRaised += e => { if (e.Name == "x") s.Scenario.Raise("x"); }; s.Scenario.Raise("x"); Note($"listener loop: {s.Scenario.LastOverflow}"); Assert.DoesNotContain("bystander", s.Scenario.LastOverflow);
    }
    // S6: where else a zone can be named
    [Theory]
    [InlineData("""{ "stages":[{"name":"s","advanceWhen":"count(hal) > 0"}] }""")] [InlineData("""{ "triggers":[{"name":"t","on":{"event":"x"},"if":"not (count(hal) > 0)","do":[]}] }""")] [InlineData("""{ "probes":[{"name":"p","zone":"hal","test":"empty"}] }""")]
    public void AWrongZoneIsListedOnceWhereverItStands(string rules)
    {
        var a = ScenarioKit.Flat(); a.Zone("hall", new(1, 1, 1), new(3, 1, 3)); _ = a.Scenario; a.Step(); var b = ScenarioKit.Flat(); _ = b.Scenario; Load(b.World, Saved(a.World)); b.Scenario.LoadJson(rules);
        Assert.Single(b.Scenario.FinishLoading(), m => m.Contains("'hal'"));
    }
    // B6: what a timer changed in code does in the running game and in the loaded one
    [Theory] [InlineData("at")] [InlineData("until")] [InlineData("daily")] [InlineData("clock on")] [InlineData("at off")]
    public void ATimerChangedInCodeRunsTheSameAfterALoad(string what)
    {
        const string J = """{ "clock":{"rate":60,"time":"05:00"},"timers":[{"name":"t","after":"5s","every":"3s","start":true},{"name":"u","at":"05:10","every":"00:10","until":"05:50","daily":true}] }""";
        void Change(Simulation s) { var t = s.Scenario.Timers["t"]; switch (what) { case "at": t.At = 6 * 3600 * 60; break; case "until": t.Until = 6 * 3600 * 60; break; case "daily": t.Daily = true; break; case "clock on": t.OnClock = true; break; case "at off": s.Scenario.Timers["u"].At = -1; break; } }
        var a = Make(J); for (int i = 0; i < 100; i++) a.Step(); Change(a); string first = a.Scenario.Timers["t"].Due + "/" + a.Scenario.Clock.Ticks + "/" + a.Scenario.Clock.ClockTicks; long before = a.Scenario.Timers["t"].Fired;
        var f = Saved(a.World); var b = Make(J, false); Change(b); Load(b.World, f); a.Step(); b.Step(); Note($"timer {what}: due/ticks/clock {first}; fired in the next step {a.Scenario.Timers["t"].Fired - before}");
        for (int i = 0; i < 4000; i++) { a.Step(); b.Step(); } Note($"   later t {a.Scenario.Timers["t"].Fired}/{b.Scenario.Timers["t"].Fired} u {a.Scenario.Timers["u"].Fired}/{b.Scenario.Timers["u"].Fired} mismatches {string.Join(";", b.Scenario.LoadMismatches)}");
        Assert.Equal(Raw(a.World), Raw(b.World));
    }
    // B4/B5 with a listener that throws as well, and Advance: the caller gets one clear exception
    [Fact]
    public void AJumpRefusedAfterWhatWaitedLeavesTheScenarioWorking()
    {
        var s = Make("""{ "counters":{"n":0},"triggers":[{"name":"k","on":{"event":"skip"},"do":[{"call":"nextday"},{"add":"n"}]}] }"""); s.Step(); Load(s.World, Saved(s.World)); s.Scenario.EventRaised += e => { if (e.Name == "skip") throw new ApplicationException("mine"); };
        s.Scenario.Raise("skip"); var ex = Record.Exception(() => s.Scenario.Clock.JumpTo(1, 3600)); Note($"jump refused: {ex?.GetType().Name} {ex?.Message}"); Assert.NotNull(ex);
        s.Step(); s.Scenario.Raise("y"); s.Scenario.Clock.JumpTo(5, 0); Assert.Equal((5, 1L, 0), (s.Scenario.Clock.Day, s.Scenario.State.Counter("n"), s.Scenario.QueueCount));
    }
    // the allowance itself, damaged in a block of either version (the author's test now hits the last field, a time allowance)
    [Fact]
    public void ADamagedAllowanceOfEitherFieldIsHeldToTheLimit()
    {
        const string J = """{ "triggers":[{"name":"l","on":{"event":"x"},"do":[{"raise":"x"}]}] }""";
        var a = ScenarioKit.Flat(); a.Scenario.LoadJson(J); byte[]? f = null; a.Scenario.EventRaised += _ => f ??= a.World.CollectState().First(b => b.Key == Scenario.StateKey).Bytes; a.Scenario.Raise("x");
        // (One allowance at the end of the block: 4 bytes left, 1 depth, 4 origin, 4 time, 4 moments, 4 for what the stages follow; the high bytes of moments, time and left.)
        foreach (int at in new[] { 5, 9, 18 }) { var bytes = (byte[])f!.Clone(); bytes[^at] = 0; bytes[^(at + 1)] = 0x7f; var w = new World(MaterialTable.CreateDefault()); w.AttachState(Scenario.StateKey, Scenario.StateVersion, x => x.Write(bytes), (r, _) => () => { }); var c = ScenarioKit.Flat(); c.Scenario.LoadJson(J); Load(c.World, Saved(w)); long n = 0; c.Scenario.EventRaised += _ => n++; c.Step(); Note($"allowance at {at}: {n} events"); Assert.InRange(n, 0, 1100); }
    }
}
