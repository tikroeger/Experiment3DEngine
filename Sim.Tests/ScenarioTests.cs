using Sim;
using Sim.Scenarios;

namespace Sim.Tests;

/// <summary>Shared set-up for the scenario tests: a flat stone floor, agents standing at y = 1.</summary>
internal static class ScenarioKit
{
    public const int Size = 32;

    public static Simulation Flat(bool populate = true)
    {
        var w = new World(MaterialTable.CreateDefault());
        if (populate) w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), w.Materials.Id("stone"));
        return new Simulation(w) { WeatherArea = (0, 0, Size - 1, Size - 1, 6) };
    }

    public static void Zone(this Simulation sim, string name, Int3 a, Int3 b, params string[] tags) =>
        sim.World.Zones.Set(new Zone(name, [Box3.Of(a, b)], tags));

    public static void Run(this Simulation sim, double seconds)
    {
        int ticks = (int)Math.Round(seconds * 60);
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    /// <summary>Takes out of a log that somebody who was spawned is present now (told with the next thing that happens): for tests about something else.</summary>
    public static void WithoutArrivals(this List<string> log) => log.RemoveAll(l => l.Contains(" Tag present ") && l.Contains(" 0>1 "));

    /// <summary>Every event the scenario handles, one per line.</summary>
    public static List<string> Log(this Scenario sc)
    {
        var log = new List<string>();
        sc.EventRaised += e => log.Add($"{sc.Clock.Ticks} {e.Kind} {e.Name} a{e.Agent} {e.Old}>{e.Value} {e.Text}");
        return log;
    }

    public static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }
}

public class ScenarioTests
{
    // ---- state ----

    [Fact]
    public void StateChangesRaiseEventsOnceAndOnlyWhenSomethingChanged()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        var log = sc.Log();
        sc.State.DefineFlag("alarm");
        sc.State.DefineCounter("alert", 2);
        sc.State.DefineText("culprit", "nobody");
        Assert.Empty(log);

        Assert.True(sc.State.SetFlag("alarm", true));
        Assert.False(sc.State.SetFlag("alarm", true));
        Assert.Equal(5, sc.State.Add("alert", 3));
        Assert.True(sc.State.SetText("culprit", "the butler"));
        Assert.Equal(["0 Flag alarm a-1 0>1 ", "0 Counter alert a-1 2>5 ", "0 Text culprit a-1 0>0 the butler"], log);
        Assert.True(sc.State.Flag("alarm"));
        Assert.Equal("the butler", sc.State.Text("culprit"));
    }

    [Fact]
    public void ANameBelongsToOneKindAndBuiltInNamesAreTaken()
    {
        var sc = ScenarioKit.Flat().Scenario;
        sc.State.DefineFlag("alarm");
        Assert.Throws<ArgumentException>(() => sc.State.DefineCounter("alarm"));
        Assert.Throws<ArgumentException>(() => sc.State.DefineCounter("time"));
    }

    [Fact]
    public void TagsCountAgentsAndTeamsAreTags()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        var a = sim.Spawn("a", new(2, 1, 2));
        var b = sim.Spawn("b", new(3, 1, 2));
        var guard = sim.Spawn("guard", new(9, 1, 9));
        guard.Team = 1;
        sc.State.Tag(a, "party");
        sc.State.Tag(b, "party");
        sc.State.Tag(b, "caught");
        Assert.Equal(2, sc.State.CountTagged("party"));
        Assert.Equal(1, sc.State.CountTagged("party", "caught"));
        Assert.Equal(1, sc.State.CountTagged("team:1"));
        Assert.True(sc.HasTag(guard, "team:1"));
        Assert.Throws<ArgumentException>(() => sc.State.Tag(a, "team:3"));
    }

    // ---- the clock ----

    [Fact]
    public void InRealTimeEveryStepIsOneTickAndTheCalendarRunsAtItsRate()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        sc.Clock.SetRate(48); // 0.8 game minutes per second
        sc.Clock.SetTime(1, ScenarioClock.ParseTime("06:00"));
        sim.Run(75); // 75 s * 0.8 = one game hour
        Assert.Equal(75 * 60, sc.Clock.Ticks);
        Assert.Equal("07:00", sc.Clock.TimeText);
        Assert.Equal(1, sc.Clock.Day);
    }

    [Fact]
    public void AnAwkwardRateDoesNotDrift()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        sc.Clock.SetRate(7, 3); // 7 clock seconds per 3 simulated seconds
        sim.Run(3000);
        Assert.Equal(7000, sc.Clock.ClockSeconds);
        Assert.Equal(7000L * 60, sc.Clock.ClockTicks);
    }

    [Fact]
    public void DaysRollOverWithAConfigurableLength()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        var log = sc.Log();
        sc.Clock.SetDayLength(600); // a ten-minute day
        sc.Clock.SetRate(60);
        sim.Run(25); // 1500 clock seconds
        Assert.Equal(3, sc.Clock.Day);
        Assert.Equal(300, sc.Clock.TimeOfDay);
        Assert.Equal(["600 Day  a-1 1>2 ", "1200 Day  a-1 2>3 "], log);
    }

    [Fact]
    public void InTurnModeTheClockMovesWithActionAndRoundsNotWithThinking()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        var a = sim.Spawn("a", new(2, 1, 2));
        sim.Spawn("b", new(8, 1, 8));
        sim.EnterTurnMode();
        sim.Run(10); // ten seconds of thinking
        Assert.Equal(0, sc.Clock.Ticks);

        Assert.True(sim.OrderMove(a, new(5, 1, 2)));
        int acting = 0;
        while (sim.ActionInProgress) { sim.Step(); acting++; }
        Assert.True(acting > 30);
        Assert.Equal(acting, sc.Clock.Ticks);
        Assert.Equal(sim.ActionTicks, sc.Clock.Ticks);

        sim.Run(5);
        Assert.Equal(acting, sc.Clock.Ticks);

        // The round ends: the world settles for a second, and the clock counts it.
        sim.EndTurn();
        sim.EndTurn();
        Assert.Equal(2, sim.Round);
        Assert.Equal(acting + sim.RoundSettleSteps * Simulation.MaterialInterval, sc.Clock.Ticks);

        Assert.Equal(sim.Time, sc.Clock.Ticks);

        // Over a few more rounds of walking, waiting and ending turns, the scenario clock is the simulation's time.
        for (int round = 0; round < 4; round++)
        {
            Assert.True(sim.OrderMove(sim.ActiveAgent!, new(3 + round, 1, 2 + round)));
            while (sim.ActionInProgress) sim.Step();
            sim.Run(0.5);
            sim.EndTurn();
            sim.Step();
            sim.EndTurn();
            Assert.Equal(sim.Time, sc.Clock.Ticks);
        }
        Assert.Equal(6, sim.Round);
        sim.LeaveTurnMode();
        sim.Run(1);
        Assert.Equal(sim.Time, sc.Clock.Ticks);
    }

    [Fact]
    public void APausedClockStandsStill()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        sim.Run(1);
        sc.Clock.Paused = true;
        sim.Run(5);
        Assert.Equal(60, sc.Clock.Ticks);
    }

    // ---- timers ----

    [Fact]
    public void TimersFireOnceOrRepeatAndCanBePausedAndStopped()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        var log = sc.Log();
        sc.Timers.Add(ScenarioTimer.After("fuse", 2, start: true));
        sc.Timers.Add(ScenarioTimer.After("drip", 1, everySeconds: 0.5, start: true));
        sim.Run(1.5);
        Assert.Equal(["60 Timer drip a-1 0>1 ", "90 Timer drip a-1 0>2 "], log);
        Assert.Equal(30, sc.Timers.Left("fuse"));
        Assert.Equal(1, sc.Timers.SecondsLeft("fuse"));

        sc.Timers.Pause("fuse");
        sc.Timers.Stop("drip");
        sim.Run(10);
        Assert.Equal(2, log.Count);
        Assert.False(sc.Timers.IsRunning("fuse"));
        Assert.Equal(30, sc.Timers.Left("fuse"));

        sc.Timers.Resume("fuse");
        sim.Run(0.5);
        Assert.Equal("720 Timer fuse a-1 0>1 ", log[^1]);
        Assert.False(sc.Timers["fuse"].Running);
        sim.Run(5);
        Assert.Equal(3, log.Count);
    }

    [Fact]
    public void ScheduledEventsFireAtClockTimesSingleRepeatingUntilAnEndAndDaily()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        sc.Clock.SetRate(480); // eight game minutes a second, to keep the test short
        sc.Clock.SetTime(1, ScenarioClock.ParseTime("06:00"));
        var fired = new List<string>();
        sc.Timers.Fired += t => fired.Add($"{t.Name} day {sc.Clock.Day} {sc.Clock.TimeText}");
        sc.Timers.Add(ScenarioTimer.AtTime("give_up", "07:20"));
        sc.Timers.Add(ScenarioTimer.AtTime("bus", "07:30", every: "00:20", until: "08:30", daily: true));
        sc.Timers.Add(ScenarioTimer.AtTime("curtain", "20:00", daily: true));

        sim.Run(2 * 24 * 60 / 8.0); // two game days
        Assert.Equal(
        [
            "give_up day 1 07:20",
            "bus day 1 07:30", "bus day 1 07:50", "bus day 1 08:10", "bus day 1 08:30",
            "curtain day 1 20:00",
            "bus day 2 07:30", "bus day 2 07:50", "bus day 2 08:10", "bus day 2 08:30",
            "curtain day 2 20:00",
        ], fired);
        Assert.False(sc.Timers["give_up"].Running);
        Assert.True(sc.Timers["bus"].Running);
    }

    [Fact]
    public void ARepeatingScheduleStartedInsideItsWindowPicksUpAtTheNextBeat()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        sc.Clock.SetTime(1, ScenarioClock.ParseTime("07:45"));
        var bus = sc.Timers.Add(ScenarioTimer.AtTime("bus", "07:30", every: "00:20", until: "08:30"));
        Assert.Equal(ScenarioClock.ParseTime("07:50") * 60, bus.Due);
        var late = sc.Timers.Add(ScenarioTimer.AtTime("late", "07:30", every: "00:20", until: "07:40"));
        Assert.Equal((86400 + ScenarioClock.ParseTime("07:30")) * 60, late.Due);
    }

    [Fact]
    public void AdvancingTimeFiresEverythingOnTheWayInOrderEachAtItsOwnMoment()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        sc.Clock.SetRate(60);
        var log = sc.Log();
        sc.Timers.Add(ScenarioTimer.After("b", 30, start: true));
        sc.Timers.Add(ScenarioTimer.After("a", 10, everySeconds: 15, start: true));
        sc.Timers.Add(ScenarioTimer.AtTime("noonish", "00:20"));
        sc.Clock.Advance(40 * 60);
        Assert.Equal(["600 Timer a a-1 0>1 ", "1200 Timer noonish a-1 0>1 ", "1500 Timer a a-1 0>2 ", "1800 Timer b a-1 0>1 ", "2400 Timer a a-1 0>3 "], log);
        Assert.Equal(2400, sc.Clock.Ticks);
    }

    [Fact]
    public void JumpingTheCalendarSkipsWhatLiesBetweenAndStartsTheNextDay()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        sc.Clock.SetTime(1, ScenarioClock.ParseTime("08:00"));
        var log = sc.Log();
        sc.Timers.Add(ScenarioTimer.AtTime("single", "12:00"));
        sc.Timers.Add(ScenarioTimer.AtTime("bus", "07:30", every: "00:20", until: "09:00", daily: true));
        sc.Timers.Add(ScenarioTimer.AtTime("curtain", "20:00", daily: true));
        sc.Timers.Add(ScenarioTimer.After("fuse", 5, start: true));

        sc.Clock.JumpTo(2, ScenarioClock.ParseTime("06:00"));
        Assert.Equal(["0 Day  a-1 1>2 "], log);
        Assert.Equal(0, sc.Clock.Ticks);
        Assert.False(sc.Timers["single"].Running);
        Assert.Equal((86400 + ScenarioClock.ParseTime("07:30")) * 60, sc.Timers["bus"].Due);
        Assert.Equal((86400 + ScenarioClock.ParseTime("20:00")) * 60, sc.Timers["curtain"].Due);
        Assert.Equal(300, sc.Timers.Left("fuse")); // simulated time did not move
        Assert.Equal(3, sc.Timers.Skipped);
        Assert.Throws<ArgumentException>(() => sc.Clock.JumpTo(1, 0));
    }

    // ---- zones ----

    [Fact]
    public void AgentsEnterAndLeaveZonesInAFixedOrder()
    {
        var sim = ScenarioKit.Flat();
        sim.Zone("b_hall", new(0, 1, 0), new(9, 1, 9));
        sim.Zone("a_plate", new(4, 1, 4), new(4, 1, 4));
        sim.Zone("c_yard", new(10, 1, 0), new(19, 1, 9));
        var sc = sim.Scenario;
        var log = sc.Log();
        var one = sim.Spawn("one", new(4, 1, 4));
        var two = sim.Spawn("two", new(12, 1, 2));
        sim.Step();
        log.WithoutArrivals();
        Assert.Equal(["1 RegionEnter a_plate a0 0>0 ", "1 RegionEnter b_hall a0 0>0 ", "1 RegionEnter c_yard a1 0>0 "], log);
        log.Clear();

        sim.Step();
        Assert.Empty(log);
        sim.Teleport(two, new(2, 1, 2));
        sim.Teleport(one, new(12, 1, 4));
        sim.Step();
        Assert.Equal(
        [
            "3 RegionLeave a_plate a0 0>0 ", "3 RegionLeave b_hall a0 0>0 ", "3 RegionEnter c_yard a0 0>0 ",
            "3 RegionLeave c_yard a1 0>0 ", "3 RegionEnter b_hall a1 0>0 ",
        ], log);
        Assert.Equal(1, sc.Zones.Count("b_hall"));
        Assert.True(sc.Zones.IsInside(one, "c_yard"));
    }

    [Fact]
    public void WalkingAcrossAZoneEntersAndLeavesItOnce()
    {
        var sim = ScenarioKit.Flat();
        sim.Zone("strip", new(5, 1, 0), new(6, 1, 9));
        var sc = sim.Scenario;
        var log = sc.Log();
        var a = sim.Spawn("a", new(2, 1, 2));
        Assert.True(sim.OrderMove(a, new(9, 1, 2)));
        sim.Run(5);
        log.WithoutArrivals();
        Assert.Equal(2, log.Count);
        Assert.Contains("RegionEnter strip", log[0]);
        Assert.Contains("RegionLeave strip", log[1]);
    }

    [Fact]
    public void AZoneThatAppearsChangesOrGoesIsNoticedWithoutAnybodyMoving()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        var log = sc.Log();
        sim.Spawn("a", new(4, 1, 4));
        sim.Step();
        sim.Zone("room", new(0, 1, 0), new(9, 1, 9));
        sim.Step();
        sim.Zone("room", new(6, 1, 0), new(9, 1, 9)); // replaced: the agent is outside now
        sim.Step();
        sim.Zone("room", new(0, 1, 0), new(9, 1, 9));
        sim.Step();
        sim.World.Zones.Remove("room");
        sim.Step();
        log.WithoutArrivals();
        Assert.Equal(["2 RegionEnter room a0 0>0 ", "3 RegionLeave room a0 0>0 ", "4 RegionEnter room a0 0>0 ", "5 RegionLeave room a0 0>0 "], log);
    }

    // ---- probes ----

    [Fact]
    public void AProbeCountsCellsCheaplyFromChangeNotices()
    {
        var sim = ScenarioKit.Flat();
        var w = sim.World;
        ushort snow = w.Materials.Id("snow"), sand = w.Materials.Id("sand");
        // Ten separate pits, so that the snow in them lies still; the zone is their ten boxes.
        w.SetSolidBox(new(0, -1, 0), new(ScenarioKit.Size - 1, -1, ScenarioKit.Size - 1), w.Materials.Id("stone"));
        var pits = new List<Box3>();
        foreach (int x in new[] { 2, 4, 6, 8, 10 })
        {
            foreach (int z in new[] { 2, 4 })
            {
                var pit = new Int3(x, 0, z);
                w.SetSolid(pit, 0);
                w.SetFill(pit, snow, (byte)(z == 2 ? 100 : 30));
                pits.Add(new Box3(pit, pit));
            }
        }
        w.SetFill(new(2, 0, 4), sand, 200); // other material: does not count against a snow probe
        w.Zones.Set(new Zone("path", pits));

        var sc = sim.Scenario;
        int tests = 0;
        sc.Probes.RegisterEvaluator("counted_fill_below", (world, cell, p) =>
        {
            tests++;
            var (mat, amt) = world.GetFill(cell);
            return mat != p.MaterialId || amt < p.Limit;
        });
        var probe = sc.Probes.Add(new Probe("path_clear", "path", "counted_fill_below") { Material = "snow", Limit = 40 });
        var builtIn = sc.Probes.Add(new Probe("path_clear2", "path", "fill_below") { Material = "snow", Limit = 40 });
        var log = sc.Log();

        Assert.Equal(10, probe.Total);
        Assert.Equal(5, probe.Left);
        Assert.Equal(5, builtIn.Left);
        Assert.False(probe.Met);
        Assert.Equal(10, tests);

        sim.Step();
        Assert.Equal(["1 Probe path_clear a-1 -1>5 ", "1 Probe path_clear2 a-1 -1>5 "], log);
        for (int i = 0; i < 100; i++) sim.Step();
        Assert.Equal(10, tests); // nothing changed: nothing looked at

        w.SetFill(new(4, 0, 2), snow, 10);
        w.SetFill(new(20, 1, 20), snow, 2); // outside the zone
        Assert.Equal(4, probe.Left); // asked on demand
        Assert.Equal(11, tests);
        sim.Step();
        Assert.Equal("102 Probe path_clear a-1 5>4 ", log[^2]);

        foreach (int x in new[] { 2, 6, 8, 10 }) w.SetFill(new(x, 0, 2), 0, 0);
        sim.Step();
        Assert.True(probe.Met && builtIn.Met);
        Assert.Equal(15, tests);
        Assert.Equal("103 Probe path_clear2 a-1 4>0 ", log[^1]);
    }

    [Fact]
    public void OtherCellTestsAreBuiltInAndAProbeFollowsItsZone()
    {
        var sim = ScenarioKit.Flat();
        var w = sim.World;
        sim.Zone("pit", new(2, 1, 2), new(3, 1, 3));
        var sc = sim.Scenario;
        var flooded = sc.Probes.Add(new Probe("flooded", "pit", "fill_at_least") { Material = "water", Limit = 100 });
        var walled = sc.Probes.Add(new Probe("walled", "pit", "solid"));
        var empty = sc.Probes.Add(new Probe("empty", "pit", "empty"));
        Assert.True(empty.Met);
        Assert.Equal(4, flooded.Left);
        for (int x = 2; x <= 3; x++) for (int z = 2; z <= 3; z++) w.SetFill(new(x, 1, z), w.Materials.Id("water"), 120);
        Assert.True(flooded.Met);
        Assert.False(empty.Met);
        w.SetSolidBox(new(2, 1, 2), new(3, 1, 3), w.Materials.Id("stone"));
        Assert.True(walled.Met);

        sim.Zone("pit", new(2, 1, 2), new(4, 1, 3));
        Assert.Equal(6, walled.Total);
        Assert.Equal(2, walled.Left);
        sim.World.Zones.Remove("pit");
        Assert.Equal(0, walled.Total);
        Assert.False(walled.Met);
        Assert.Throws<ArgumentException>(() => sc.Probes.Add(new Probe("x", "pit", "no_such_test")));
    }

    // ---- conditions ----

    [Theory]
    [InlineData("alert >= 3", true)]
    [InlineData("alert > 3 or alarm", true)]
    [InlineData("alert > 3 || !alarm", false)]
    [InlineData("not (alert == 3 and alarm)", false)]
    [InlineData("culprit == 'the butler'", true)]
    [InlineData("culprit != \"the butler\"", false)]
    [InlineData("time >= 07:30 and time < 08:00", true)]
    [InlineData("day == 2", true)]
    [InlineData("seconds < 5m", true)]
    [InlineData("alarm == true and -1 < alert", true)]
    [InlineData("agents('party') == 2 and agents('party', 'caught') == 1", true)]
    [InlineData("count(hall) == 2 and count(hall, 'party', 'caught') == 0", true)]
    [InlineData("count(hall, 'team:1') == 1", true)]
    [InlineData("running(fuse) and left(fuse) == 30", true)]
    [InlineData("active(find) and progress(find) == 1 and state(find) == 'active'", true)]
    [InlineData("met(swept) and cells_left(swept) == 0 and cells(swept) == 4", true)]
    [InlineData("stage == 'act1' and outcome == ''", true)]
    [InlineData("is_tuesday() and not has_key('gold') and has_key('iron')", true)]
    [InlineData("fired(rule) == 0 and enabled(rule)", true)]
    [InlineData("turn_based", false)]
    public void ConditionsReadLikeTheRuleTheyState(string text, bool expected)
    {
        var (sim, sc) = ConditionWorld();
        sim.Step();
        Assert.Equal(expected, sc.Condition(text).Holds(sc));
    }

    private static (Simulation, Scenario) ConditionWorld()
    {
        var sim = ScenarioKit.Flat();
        sim.Zone("hall", new(0, 1, 0), new(9, 1, 9));
        sim.Zone("yard", new(10, 1, 0), new(19, 1, 9), "outdoors");
        var sc = sim.Scenario;
        var a = sim.Spawn("a", new(2, 1, 2));
        var b = sim.Spawn("b", new(12, 1, 2));
        var guard = sim.Spawn("guard", new(5, 1, 5));
        guard.Team = 1;
        sc.State.Tag(a, "party");
        sc.State.Tag(b, "party");
        sc.State.Tag(b, "caught");
        sc.State.DefineFlag("alarm", true);
        sc.State.DefineCounter("alert", 3);
        sc.State.DefineText("culprit", "the butler");
        sc.Clock.SetTime(2, ScenarioClock.ParseTime("07:45"));
        sc.Timers.Add(ScenarioTimer.After("fuse", 30, start: true));
        sc.Objectives.AddStage(new Stage("act1"));
        sc.Objectives.Add(new Objective("find") { Target = 3, Stage = "act1" });
        sc.Objectives.AddProgress("find");
        sim.Zone("corner", new(0, 1, 0), new(1, 1, 1));
        sc.Probes.Add(new Probe("swept", "corner", "empty"));
        sc.RegisterCondition("is_tuesday", (_, _, _) => true);
        sc.RegisterCondition("has_key", (_, _, key) => key == "iron");
        sc.Triggers.Add(new Trigger("rule", TriggerSource.Event("never")));
        return (sim, sc);
    }

    [Theory]
    [InlineData("alrt >= 3", "unknown name 'alrt'", 1)]
    [InlineData("alert >= ", "something is missing", 10)]
    [InlineData("alert", "a number is not a yes-or-no value", 1)]
    [InlineData("alarm and culprit", "a text is not a yes-or-no value", 11)]
    [InlineData("alert == 'three'", "cannot compare a number with a text", 7)]
    [InlineData("culprit < 'x'", "texts can only be compared with == and !=", 9)]
    [InlineData("inside(cellar)", "unknown zone 'cellar'", 8)]
    [InlineData("running(clock)", "unknown timer 'clock'", 9)]
    [InlineData("done(find, find)", "done() takes one objective", 1)]
    [InlineData("is_wednesday()", "unknown function 'is_wednesday'", 1)]
    [InlineData("(alarm", "missing ')'", 7)]
    [InlineData("alarm alarm", "unexpected 'a'", 7)]
    [InlineData("time < 7:3x", "is not a number, a time", 8)]
    [InlineData("culprit == 'open", "a text is not closed", 12)]
    [InlineData("inside", "needs an argument in brackets", 1)]
    public void ABadConditionSaysWhatIsWrongAndWhere(string text, string message, int column)
    {
        var (_, sc) = ConditionWorld();
        var ex = Assert.Throws<FormatException>(() => sc.Condition(text));
        Assert.Contains(message, ex.Message);
        Assert.Contains($"(column {column} of", ex.Message);
    }

    [Fact]
    public void ConditionsSeeTheAgentAndPayloadOfTheEventBeingHandled()
    {
        var sim = ScenarioKit.Flat();
        sim.Zone("vault", new(4, 1, 4), new(6, 1, 6));
        sim.Zone("shade", new(0, 1, 0), new(2, 1, 2), "dark");
        var sc = sim.Scenario;
        sc.State.DefineCounter("hits");
        var thief = sim.Spawn("thief", new(5, 1, 5));
        var guard = sim.Spawn("guard", new(1, 1, 1));
        guard.Team = 1;
        sc.State.Tag(thief, "party");
        sc.Triggers.Add(
            new Trigger("a", TriggerSource.Event("poke"), TriggerAction.Add("hits", 1)) { If = sc.Condition("inside(vault) and tagged('party') and agent.name == 'thief' and agent.team == 0") },
            new Trigger("b", TriggerSource.Event("poke"), TriggerAction.Add("hits", 10)) { If = sc.Condition("inside_tagged('dark') and tagged('team:1') and event.value == 7 and event.text == 'hey'") },
            new Trigger("c", TriggerSource.Event(), TriggerAction.Add("hits", 100)) { If = sc.Condition("event.name == 'other' and agent.id == -1") });
        sc.Raise("poke", thief);
        Assert.Equal(1, sc.State.Counter("hits"));
        sc.Raise("poke", guard, 7, "hey");
        Assert.Equal(11, sc.State.Counter("hits"));
        sc.Raise("other");
        Assert.Equal(111, sc.State.Counter("hits"));
    }

    // ---- triggers ----

    [Fact]
    public void TriggersRunByPriorityThenInTheOrderAddedAndEachSeesWhatTheOnesBeforeDid()
    {
        var sc = ScenarioKit.Flat().Scenario;
        sc.State.DefineText("order");
        sc.State.DefineCounter("n");
        var ran = new List<string>();
        sc.Triggers.Fired += (t, _) => ran.Add(t.Name);
        sc.Triggers.Add(
            new Trigger("late", TriggerSource.Event("go"), TriggerAction.Add("n", 100)) { If = sc.Condition("n == 11") },
            new Trigger("any-low", TriggerSource.Event(), TriggerAction.Add("n", 1000)) { Priority = -5 },
            new Trigger("first", TriggerSource.Event("go"), TriggerAction.Add("n", 1)) { Priority = 10 },
            new Trigger("any-high", TriggerSource.Event(), TriggerAction.Add("n", 10)) { Priority = 10, If = sc.Condition("n == 1") });
        sc.Raise("go");
        Assert.Equal(["first", "any-high", "late", "any-low"], ran);
        Assert.Equal(1111, sc.State.Counter("n"));
    }

    [Fact]
    public void WhatATriggerSetsOffIsQueuedBehindTheEventBeingHandled()
    {
        var sc = ScenarioKit.Flat().Scenario;
        sc.State.DefineCounter("n");
        var order = new List<string>();
        sc.EventRaised += e => order.Add(e.Name);
        sc.Triggers.Fired += (t, _) => order.Add("  " + t.Name);
        sc.Triggers.Add(
            new Trigger("one", TriggerSource.Event("start"), TriggerAction.Raise("chain"), TriggerAction.Add("n")),
            new Trigger("two", TriggerSource.Event("start"), TriggerAction.Raise("other")),
            new Trigger("three", TriggerSource.Event("chain"), TriggerAction.Raise("deep")));
        sc.Raise("start");
        Assert.Equal(["start", "  one", "  two", "chain", "  three", "n", "other", "deep"], order);
    }

    [Fact]
    public void RulesThatSetEachOtherOffAreCutShortAndCounted()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        sc.State.DefineCounter("n");
        sc.MaxEventsPerStep = 50;
        sc.Triggers.Add(
            new Trigger("ping", TriggerSource.Event("ping"), TriggerAction.Raise("pong"), TriggerAction.Add("n")),
            new Trigger("pong", TriggerSource.Event("pong"), TriggerAction.Raise("ping"), TriggerAction.Raise("ping")));
        sc.Raise("ping");
        Assert.True(sc.Overflows > 0);
        long handled = sc.State.Counter("n");
        Assert.InRange(handled, 1, 50);

        // Inside a step the same cap holds, and the step comes back.
        sc.Timers.Add(ScenarioTimer.After("kick", 0.1, start: true));
        sc.Triggers.Add(new Trigger("kick", TriggerSource.Timer("kick"), TriggerAction.Raise("ping")));
        long before = sc.Overflows;
        sim.Run(1);
        Assert.True(sc.Overflows > before);
        Assert.InRange(sc.State.Counter("n") - handled, 1, 50);

        // Afterwards everything works as before.
        sc.Triggers["pong"].Enabled = false;
        long n = sc.State.Counter("n"), overflows = sc.Overflows;
        sc.Raise("ping");
        Assert.Equal((n + 1, overflows), (sc.State.Counter("n"), sc.Overflows));
    }

    [Fact]
    public void OnceMaxCooldownAndEnablingLimitHowOftenATriggerFires()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        foreach (var c in new[] { "once", "thrice", "cool", "gated" }) sc.State.DefineCounter(c);
        sc.Triggers.Add(
            new Trigger("once", TriggerSource.Event("e"), TriggerAction.Add("once")) { MaxFires = 1 },
            new Trigger("thrice", TriggerSource.Event("e"), TriggerAction.Add("thrice")) { MaxFires = 3 },
            new Trigger("cool", TriggerSource.Event("e"), TriggerAction.Add("cool")) { Cooldown = 120 },
            new Trigger("gated", TriggerSource.Event("e"), TriggerAction.Add("gated")) { StartEnabled = false },
            new Trigger("open", TriggerSource.Event("open"), TriggerAction.Enable("gated"), TriggerAction.Disable("thrice")));
        for (int i = 0; i < 5; i++) { sc.Raise("e"); sim.Run(0.5); }
        Assert.Equal(1, sc.State.Counter("once"));
        Assert.Equal(3, sc.State.Counter("thrice"));
        Assert.Equal(2, sc.State.Counter("cool")); // at 0 s and at 2 s
        Assert.Equal(0, sc.State.Counter("gated"));
        sc.Raise("open");
        sc.Triggers.Rearm("thrice");
        sc.Triggers.Rearm("once");
        sc.Raise("e");
        Assert.Equal(1, sc.State.Counter("gated"));
        Assert.Equal(3, sc.State.Counter("thrice"));
        Assert.Equal(2, sc.State.Counter("once"));
    }

    [Fact]
    public void CountersCrossingThresholdsAndFlagsBecomingSetAreSources()
    {
        var sc = ScenarioKit.Flat().Scenario;
        sc.State.DefineCounter("alert");
        sc.State.DefineFlag("lockdown");
        sc.State.DefineText("seen");
        sc.Triggers.Add(
            new Trigger("up", TriggerSource.CounterRisesTo("alert", 50), TriggerAction.SetFlag("lockdown")),
            new Trigger("down", TriggerSource.CounterFallsTo("alert", 10), TriggerAction.SetFlag("lockdown", false)),
            new Trigger("on", TriggerSource.FlagBecomes("lockdown", true), TriggerAction.SetText("seen", "on")),
            new Trigger("off", TriggerSource.FlagBecomes("lockdown", false), TriggerAction.SetText("seen", "off")));
        sc.State.Add("alert", 49);
        Assert.False(sc.State.Flag("lockdown"));
        sc.State.Add("alert", 30);
        Assert.Equal("on", sc.State.Text("seen"));
        Assert.Equal(1, sc.Triggers["up"].Fired);
        sc.State.Add("alert", 30); // already above: no new crossing
        sc.State.Add("alert", -70);
        Assert.Equal(1, sc.Triggers["up"].Fired);
        Assert.True(sc.State.Flag("lockdown"));
        sc.State.Add("alert", -30);
        Assert.Equal("off", sc.State.Text("seen"));
    }

    [Fact]
    public void TurnsRoundsAndModeChangesAreSources()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        sim.Spawn("a", new(2, 1, 2));
        sim.Spawn("b", new(5, 1, 5));
        var log = sc.Log();
        sc.State.DefineCounter("turns");
        sc.Triggers.Add(new Trigger("t", TriggerSource.TurnStart, TriggerAction.Add("turns")) { If = sc.Condition("agent.name == 'b' and turn_based and round == 2") });
        sim.EnterTurnMode();
        sim.EndTurn();
        sim.EndTurn();
        sim.EndTurn();
        sim.LeaveTurnMode();
        log.WithoutArrivals();
        Assert.Equal(
        [
            "0 Mode turns a-1 0>1 ", "0 RoundStart  a-1 0>1 ", "0 TurnStart  a0 0>0 ",
            "0 TurnEnd  a0 0>0 ", "0 TurnStart  a1 0>0 ",
            "0 TurnEnd  a1 0>0 ", "60 RoundEnd  a-1 0>1 ", "60 RoundStart  a-1 0>2 ", "60 TurnStart  a0 0>0 ",
            "60 TurnEnd  a0 0>0 ", "60 TurnStart  a1 0>0 ", "60 Counter turns a1 0>1 ",
            "60 TurnEnd  a1 0>0 ", "60 Mode realtime a-1 0>0 ",
        ], log);
    }

    [Fact]
    public void GamesAddTheirOwnActions()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        var calls = new List<string>();
        sc.RegisterAction("say", (s, e, arg) => calls.Add($"{arg} to {s.EventAgent?.Name} because {e.Name}"));
        sc.RegisterAction("turns", (s, _, _) => s.Sim.EnterTurnMode());
        var thief = sim.Spawn("thief", new(2, 1, 2));
        sc.Triggers.Add(new Trigger("spot", TriggerSource.Event("spotted"), TriggerAction.Call("say", "halt"), TriggerAction.Call("turns")));
        sc.Raise("spotted", thief);
        Assert.Equal(["halt to thief because spotted"], calls);
        Assert.Equal(TimeMode.TurnBased, sim.Mode);
        Assert.Throws<ArgumentException>(() => sc.Triggers.Add(new Trigger("x", TriggerSource.Event("e"), TriggerAction.Call("nope"))));
    }

    [Fact]
    public void AddingATriggerWithUnknownNamesAddsNothingAndSaysWhy()
    {
        var sc = ScenarioKit.Flat().Scenario;
        var ex = Assert.Throws<ArgumentException>(() => sc.Triggers.Add(
            new Trigger("ok", TriggerSource.Event("e"), TriggerAction.Enable("bad")),
            new Trigger("bad", TriggerSource.Enter("nowhere"), TriggerAction.Add("ghost"), TriggerAction.StartTimer("none"))));
        Assert.Contains("unknown zone 'nowhere'", ex.Message);
        Assert.Contains("trigger 'bad'.do[0]: unknown counter 'ghost'", ex.Message);
        Assert.Contains("unknown timer 'none'", ex.Message);
        Assert.Empty(sc.Triggers.All);
    }

    // ---- objectives ----

    [Fact]
    public void ObjectivesMoveThroughTheirStatesAndTellTheUi()
    {
        var sc = ScenarioKit.Flat().Scenario;
        var seen = new List<string>();
        sc.Objectives.Changed += (o, old, now) => seen.Add($"{o.Name} {old}>{now}");
        sc.Objectives.ProgressChanged += o => seen.Add($"{o.Name} {o.Progress}/{o.Target}");
        sc.State.DefineCounter("keys");
        sc.Objectives.Add(new Objective("escape") { Title = "Get out" });
        sc.Objectives.Add(new Objective("keys") { Counter = "keys", Target = 2, Required = false });
        sc.Objectives.Add(new Objective("errand") { Initial = ObjectiveState.Hidden, Target = 3, Required = false });

        sc.State.Add("keys", 1);
        sc.State.Add("keys", 1);
        Assert.False(sc.Objectives.Accept("errand")); // not on offer
        Assert.True(sc.Objectives.Offer("errand"));
        Assert.True(sc.Objectives.Accept("errand"));
        sc.Objectives.AddProgress("errand", 2);
        Assert.True(sc.Objectives.Withdraw("errand"));
        Assert.False(sc.Objectives.Complete("errand")); // it is off the table
        Assert.Equal(ScenarioOutcome.None, sc.Objectives.Evaluate());
        Assert.True(sc.Objectives.Complete("escape"));
        Assert.Equal(ScenarioOutcome.Won, sc.Objectives.Evaluate());
        Assert.Equal(
        [
            "keys 1/2", "keys 2/2", "keys Active>Done",
            "errand Hidden>Offered", "errand Offered>Active", "errand 2/3", "errand Active>Withdrawn",
            "escape Active>Done",
        ], seen);
    }

    [Fact]
    public void TheOutcomeResolvesItselfFromRequiredObjectivesWhenAsked()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        var outcomes = new List<string>();
        sc.Resolved += (o, why) => outcomes.Add($"{o}: {why}");
        sc.Objectives.AutoResolve = true;
        sc.Objectives.Add(new Objective("a"));
        sc.Objectives.Add(new Objective("b"));
        sc.Objectives.Add(new Objective("side") { Required = false });
        sc.Objectives.Fail("side");
        sc.Objectives.Complete("a");
        Assert.Equal(ScenarioOutcome.None, sc.Outcome);
        sc.Objectives.Fail("b");
        Assert.Equal(ScenarioOutcome.Lost, sc.Outcome);
        sc.Resolve(ScenarioOutcome.Won, "too late");
        Assert.Equal(["Lost: an objective failed"], outcomes);
    }

    // ---- determinism ----

    [Fact]
    public void TheSameInputsGiveTheSameEventsEveryTime()
    {
        static List<string> Play()
        {
            var sim = ScenarioKit.Flat();
            sim.Zone("a", new(4, 1, 0), new(6, 1, 31));
            sim.Zone("b", new(5, 1, 0), new(12, 1, 31));
            var sc = sim.Scenario;
            var log = sc.Log();
            sc.State.DefineCounter("n");
            sc.Timers.Add(ScenarioTimer.After("beat", 0.7, everySeconds: 0.7, start: true));
            sc.Triggers.Add(
                new Trigger("in", TriggerSource.Enter(), TriggerAction.Add("n"), TriggerAction.Raise("stepped")) { Cooldown = 20 },
                new Trigger("beat", TriggerSource.Timer("beat"), TriggerAction.Add("n", 5)) { If = sc.Condition("count(b) > 0") });
            var agents = Enumerable.Range(0, 6).Select(i => sim.Spawn($"a{i}", new(1 + i % 2, 1, 2 + 3 * i))).ToList();
            for (int i = 0; i < 6; i++) sim.OrderMove(agents[i], new(15 + i % 3, 1, 20 - 3 * i));
            sim.Run(12);
            log.Add(Convert.ToHexString(ScenarioKit.Saved(sim.World)));
            return log;
        }
        var first = Play();
        Assert.True(first.Count > 30);
        Assert.Equal(first, Play());
    }
}
