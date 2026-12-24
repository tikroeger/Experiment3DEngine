using Sim;
using Sim.Scenarios;

namespace Sim.Tests;

/// <summary>
/// Rules that the games so far wrote by hand, said again as scenario data: a morning with
/// a bus to catch and jobs on offer, a heist, an adventure in three acts, a trap. The
/// games themselves are not touched; these tests only show that the rules fit.
/// </summary>
public class ScenarioGamesTests
{
    // ---- a morning with a deadline: the bus, later buses, jobs, the next day ----

    public const string MorningJson = """
    {
      // 0.8 game minutes per second.
      "clock": { "rate": 48, "day": 1, "time": "06:00" },
      "flags": { "missed": false, "at_work": false },
      "counters": { "late_days": 0, "arrived_at": 0 },
      "timers": [
        { "name": "bus", "at": "07:30", "daily": true },
        { "name": "later_bus", "at": "07:50", "every": "00:20", "until": "09:00", "daily": true },
        { "name": "stop_waiting", "at": "07:20", "daily": true }
      ],
      "probes": [
        { "name": "neighbour_path_clear", "zone": "neighbour_path", "test": "fill_below", "material": "snow", "limit": 40 },
        { "name": "post_office_clear", "zone": "post_office_steps", "test": "fill_below", "material": "snow", "limit": 40 }
      ],
      "objectives": [
        { "name": "catch_bus", "title": "Be at the stop when the 07:30 leaves" },
        { "name": "neighbour_job", "title": "Clear the neighbour's path", "probe": "neighbour_path_clear", "required": false, "daily": true, "state": "offered" },
        { "name": "post_office_job", "title": "Clear the post office steps this week", "probe": "post_office_clear", "required": false, "state": "offered" }
      ],
      "triggers": [
        { "name": "bus_caught", "on": { "timer": "bus" }, "if": "count(bus_stop, 'dad') > 0", "priority": 1,
          "do": [ { "objective": "catch_bus", "state": "done" }, { "set": "at_work", "to": true } ] },
        { "name": "bus_missed", "on": { "timer": "bus" }, "if": "not at_work",
          "do": [ { "set": "missed", "to": true }, { "add": "late_days" } ] },
        { "name": "later_bus_caught", "on": { "timer": "later_bus" }, "if": "missed and not at_work and count(bus_stop, 'dad') > 0",
          "do": [ { "set": "at_work", "to": true }, { "raise": "arrived_late" } ] },
        { "name": "neighbour_stops_waiting", "on": { "timer": "stop_waiting" }, "if": "offered(neighbour_job)",
          "do": [ { "objective": "neighbour_job", "state": "withdrawn" } ] },
        { "name": "new_day", "on": { "day": "start" },
          "do": [ { "set": "missed", "to": false }, { "set": "at_work", "to": false },
                  { "objective": "catch_bus", "state": "active" }, { "objective": "neighbour_job", "state": "offered" } ] }
      ]
    }
    """;

    private static readonly Int3 Home = new(3, 1, 3), Stop = new(24, 1, 3);
    private static readonly Int3[] NeighbourPits = [new(6, 0, 10), new(8, 0, 10), new(10, 0, 10), new(12, 0, 10)];
    private static readonly Int3[] PostPits = [new(6, 0, 16), new(8, 0, 16), new(10, 0, 16)];

    private static (Simulation Sim, Scenario Sc, Agent Dad) Morning()
    {
        var sim = ScenarioKit.Flat();
        var w = sim.World;
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, -1, 0), new(ScenarioKit.Size - 1, -1, ScenarioKit.Size - 1), stone);
        // Snow lying in separate pits stays where it is, so the test decides when it goes.
        foreach (var pit in NeighbourPits.Concat(PostPits))
        {
            w.SetSolid(pit, 0);
            w.SetFill(pit, snow, 120);
        }
        sim.Zone("bus_stop", new(24, 1, 2), new(25, 1, 4));
        w.Zones.Set(new Zone("neighbour_path", NeighbourPits.Select(p => new Box3(p, p))));
        w.Zones.Set(new Zone("post_office_steps", PostPits.Select(p => new Box3(p, p))));
        var dad = sim.Spawn("Dad", Home);
        var sc = sim.Scenario;
        sc.State.Tag(dad, "dad");
        sc.LoadJson(MorningJson);
        return (sim, sc, dad);
    }

    private static void RunUntil(Simulation sim, string time, int day = -1)
    {
        var clock = sim.Scenario.Clock;
        long target = ScenarioClock.ParseTime(time);
        for (int i = 0; i < 2_000_000 && !(clock.TimeOfDay >= target && (day < 0 || clock.Day == day)); i++) sim.Step();
        Assert.True(clock.TimeOfDay >= target, $"never got to {time}");
    }

    [Fact]
    public void ReachingTheStopBeforeTheDeadlineCatchesTheBus()
    {
        var (sim, sc, dad) = Morning();
        Assert.True(sim.OrderMove(dad, Stop));
        RunUntil(sim, "07:29");
        Assert.Equal(ObjectiveState.Active, sc.Objectives["catch_bus"].State);
        Assert.True(sc.Zones.IsInside(dad, "bus_stop"));
        RunUntil(sim, "07:30");
        Assert.Equal(ObjectiveState.Done, sc.Objectives["catch_bus"].State);
        Assert.True(sc.State.Flag("at_work"));
        Assert.False(sc.State.Flag("missed"));
        Assert.Equal(0, sc.State.Counter("late_days"));
        // 90 game minutes at 0.8 a second.
        Assert.Equal(90 * 60 * 60 / 48, sc.Clock.Ticks);
    }

    [Fact]
    public void MissingItMeansALaterBusEveryTwentyMinutesUntilTheMorningEnds()
    {
        var (sim, sc, dad) = Morning();
        var buses = new List<string>();
        sc.Timers.Fired += t => { if (t.Name != "stop_waiting") buses.Add($"{t.Name} {sc.Clock.TimeText}"); };
        var late = new List<string>();
        sc.EventRaised += e => { if (e.Name == "arrived_late") late.Add(sc.Clock.TimeText); };

        RunUntil(sim, "07:31");
        Assert.True(sc.State.Flag("missed"));
        Assert.Equal(1, sc.State.Counter("late_days"));
        Assert.Equal(ObjectiveState.Active, sc.Objectives["catch_bus"].State);

        RunUntil(sim, "07:55"); // the 07:50 leaves without him too
        Assert.Empty(late);
        Assert.True(sim.OrderMove(dad, Stop));
        RunUntil(sim, "09:30");
        Assert.Equal(["08:10"], late);
        Assert.Equal(["bus 07:30", "later_bus 07:50", "later_bus 08:10", "later_bus 08:30", "later_bus 08:50"], buses);
    }

    [Fact]
    public void TheNextDayStartsOverAndCountsOn()
    {
        var (sim, sc, dad) = Morning();
        var days = new List<long>();
        sc.EventRaised += e => { if (e.Kind == ScenarioEventKind.Day) days.Add(e.Value); };
        RunUntil(sim, "07:31"); // missed
        long simulated = sc.Clock.Ticks;

        // The game ends the day and starts the next morning: the night does not happen.
        sc.Clock.JumpTo(2, ScenarioClock.ParseTime("06:00"));
        sim.Teleport(dad, Home);
        Assert.Equal([2L], days);
        Assert.Equal(2, sc.Clock.Day);
        Assert.Equal("06:00", sc.Clock.TimeText);
        Assert.Equal(simulated, sc.Clock.Ticks);
        Assert.False(sc.State.Flag("missed"));
        Assert.Equal(1, sc.State.Counter("late_days"));
        Assert.Equal(ObjectiveState.Active, sc.Objectives["catch_bus"].State);

        Assert.True(sim.OrderMove(dad, Stop));
        RunUntil(sim, "07:30", day: 2);
        Assert.Equal(ObjectiveState.Done, sc.Objectives["catch_bus"].State);
        Assert.Equal(2, sc.Timers["bus"].Fired);

        // Left running, the calendar gets to day 3 by itself and the rules start over again.
        RunUntil(sim, "00:01", day: 3);
        Assert.Equal([2L, 3L], days);
        Assert.Equal(ObjectiveState.Active, sc.Objectives["catch_bus"].State);
    }

    private static void Clear(Simulation sim, IEnumerable<Int3> pits)
    {
        foreach (var pit in pits) sim.World.SetFill(pit, 0, 0);
    }

    [Fact]
    public void AJobIsAnObjectiveOverTheCellsOfAZone()
    {
        var (sim, sc, _) = Morning();
        var job = sc.Objectives["neighbour_job"];
        var progress = new List<string>();
        sc.Objectives.ProgressChanged += o => progress.Add($"{o.Name} {o.Progress}/{o.Target}");
        sim.Step();
        Assert.Equal(ObjectiveState.Offered, job.State);

        // Clearing cells of a job that was not taken on does not complete it.
        Clear(sim, NeighbourPits.Take(1));
        sim.Step();
        Assert.Equal(ObjectiveState.Offered, job.State);
        Assert.True(sc.Objectives.Accept("neighbour_job"));
        Assert.Equal(ObjectiveState.Active, job.State);

        Clear(sim, NeighbourPits.Skip(1).Take(2));
        sim.Step();
        Assert.Equal((3, 4), (job.Progress, job.Target));
        sim.World.SetFill(NeighbourPits[3], sim.World.Materials.Id("snow"), 39); // below the limit is clear enough
        sim.Step();
        Assert.Equal(ObjectiveState.Done, job.State);
        Assert.Contains("neighbour_job 3/4", progress);
        Assert.Contains("neighbour_job 4/4", progress);
    }

    [Fact]
    public void AJobThatIsAlreadyDoneWhenTakenOnCompletesAtOnce()
    {
        var (sim, sc, _) = Morning();
        Clear(sim, PostPits);
        Assert.True(sc.Objectives.Accept("post_office_job"));
        Assert.Equal(ObjectiveState.Done, sc.Objectives["post_office_job"].State);
    }

    [Fact]
    public void AnOfferIsWithdrawnWhenNobodyTookItInTime()
    {
        var (sim, sc, _) = Morning();
        Assert.True(sc.Objectives.Accept("post_office_job"));
        RunUntil(sim, "07:21");
        Assert.Equal(ObjectiveState.Withdrawn, sc.Objectives["neighbour_job"].State);
        Assert.False(sc.Objectives.Accept("neighbour_job"));
        Assert.Equal(ObjectiveState.Active, sc.Objectives["post_office_job"].State); // taken on: no longer waiting
    }

    [Fact]
    public void AtDayEndADailyPromiseIsBrokenAndALongerOneCarriesOver()
    {
        var (sim, sc, _) = Morning();
        var changes = new List<string>();
        sc.Objectives.Changed += (o, old, now) => changes.Add($"{o.Name} {old}>{now}");
        sc.Objectives.Accept("neighbour_job");
        sc.Objectives.Accept("post_office_job");
        Clear(sim, PostPits.Take(1));
        Clear(sim, NeighbourPits.Take(3));
        RunUntil(sim, "09:00");
        changes.Clear();

        sc.Clock.JumpTo(2, ScenarioClock.ParseTime("06:00"));
        // The daily job failed with the day and is offered anew; the weekly one is as it was.
        Assert.Equal(["neighbour_job Active>Failed", "neighbour_job Failed>Offered"], changes);
        var post = sc.Objectives["post_office_job"];
        Assert.Equal((ObjectiveState.Active, 1L, 3L), (post.State, post.Progress, post.Target));

        Clear(sim, PostPits.Skip(1));
        sim.Step();
        Assert.Equal(ObjectiveState.Done, post.State);
        sc.Clock.JumpTo(3, ScenarioClock.ParseTime("06:00"));
        Assert.Equal(ObjectiveState.Done, post.State);
    }

    // ---- a heist ----

    public const string HeistJson = """
    {
      "flags": { "lockdown": false, "escaped": false },
      "counters": { "alert": 0, "alarms": 0 },
      "timers": [ { "name": "dawn", "after": "90s", "start": true } ],
      "objectives": [
        { "name": "take_idol", "title": "Take the idol" },
        { "name": "stay_free", "title": "Do not all get caught" }
      ],
      "triggers": [
        { "name": "pressure_plate", "on": { "enter": "plate" }, "if": "tagged('party')", "once": true,
          "do": [ { "raise": "alarm" }, { "add": "alert", "by": 35 } ] },
        { "name": "alarm_rings", "on": { "event": "alarm" }, "do": [ { "add": "alarms" } ] },
        { "name": "spotted", "on": { "event": "spotted" }, "do": [ { "add": "alert", "by": 35 }, { "call": "turn_based" } ] },
        { "name": "lockdown", "on": { "counter": "alert", "risesTo": 50 },
          "do": [ { "set": "lockdown", "to": true }, { "raise": "doors_lock" } ] },
        { "name": "full_alert", "on": { "counter": "alert", "risesTo": 100 }, "do": [ { "raise": "reinforcements" } ] },
        { "name": "caught", "on": { "event": "caught" }, "priority": 10, "do": [ { "tag": "caught" } ] },
        { "name": "all_caught", "on": { "event": "caught" }, "if": "agents('party', 'caught') == agents('party')",
          "do": [ { "objective": "stay_free", "state": "failed" }, { "lose": "everyone was caught" } ] },
        { "name": "idol_taken", "on": { "event": "idol_taken" }, "do": [ { "objective": "take_idol", "state": "done" } ] },
        { "name": "dawn", "on": { "timer": "dawn" }, "if": "not escaped", "do": [ { "lose": "dawn broke" } ] },
        { "name": "out", "on": { "enter": "exit" }, "if": "tagged('party') and done(take_idol)",
          "do": [ { "set": "escaped", "to": true }, { "win": "got away with it" } ] }
      ]
    }
    """;

    private static (Simulation Sim, Scenario Sc, Agent Ada, Agent Ben, Agent Guard, List<string> Events) Heist()
    {
        var sim = ScenarioKit.Flat();
        sim.Zone("plate", new(8, 1, 8), new(8, 1, 8));
        sim.Zone("exit", new(0, 1, 0), new(1, 1, 1));
        var ada = sim.Spawn("Ada", new(4, 1, 4));
        var ben = sim.Spawn("Ben", new(5, 1, 4));
        var guard = sim.Spawn("Guard", new(15, 1, 15));
        guard.Team = 1;
        var sc = sim.Scenario;
        sc.State.Tag(ada, "party");
        sc.State.Tag(ben, "party");
        sc.RegisterAction("turn_based", (s, _, _) => s.Sim.EnterTurnMode());
        sc.LoadJson(HeistJson);
        var events = new List<string>();
        sc.EventRaised += e => { if (e.Kind == ScenarioEventKind.Game) events.Add(e.Name); };
        return (sim, sc, ada, ben, guard, events);
    }

    [Fact]
    public void APressurePlateRaisesTheAlarmOnceAndOnlyForIntruders()
    {
        var (sim, sc, ada, ben, guard, events) = Heist();
        sim.Teleport(guard, new(8, 1, 8));
        sim.Step();
        Assert.Empty(events);
        sim.Teleport(guard, new(15, 1, 15));
        sim.Teleport(ada, new(8, 1, 8));
        sim.Step();
        Assert.Equal(["alarm"], events);
        sim.Teleport(ada, new(4, 1, 4));
        sim.Step();
        sim.Teleport(ben, new(8, 1, 8));
        sim.Step();
        Assert.Equal(["alarm"], events);
        Assert.Equal((1L, 35L), (sc.State.Counter("alarms"), sc.State.Counter("alert")));
    }

    [Fact]
    public void TheAlertCounterCrossesItsThresholdsOnceEach()
    {
        var (sim, sc, ada, _, guard, events) = Heist();
        sim.Teleport(ada, new(8, 1, 8));
        sim.Step();
        Assert.False(sc.State.Flag("lockdown"));
        sc.Raise("spotted", ada); // forwarded by the game from the NPC director
        Assert.True(sc.State.Flag("lockdown"));
        Assert.Equal(TimeMode.TurnBased, sim.Mode); // real time until spotted
        sc.Raise("spotted", ada);
        sc.Raise("spotted", ada);
        Assert.Equal(140, sc.State.Counter("alert"));
        Assert.Equal(["alarm", "spotted", "doors_lock", "spotted", "reinforcements", "spotted"], events);
        _ = guard;
    }

    [Fact]
    public void TheHeistIsLostWhenEverybodyIsCaught()
    {
        var (_, sc, ada, ben, guard, _) = Heist();
        sc.Raise("caught", guard); // a guard is not one of the party, tagged or not
        sc.Raise("caught", ada);
        Assert.Equal(ScenarioOutcome.None, sc.Outcome);
        Assert.Equal(ObjectiveState.Active, sc.Objectives["stay_free"].State);
        sc.Raise("caught", ben);
        Assert.Equal(ScenarioOutcome.Lost, sc.Outcome);
        Assert.Equal("everyone was caught", sc.OutcomeReason);
        Assert.Equal(ObjectiveState.Failed, sc.Objectives["stay_free"].State);
    }

    [Fact]
    public void DawnEndsItUnlessTheyGotOutAndThinkingInTurnModeDoesNotBringDawnCloser()
    {
        var (sim, sc, ada, _, _, _) = Heist();
        sim.Run(30);
        sc.Raise("spotted", ada);
        sim.Run(300); // five minutes of thinking about the first turn
        Assert.Equal(ScenarioOutcome.None, sc.Outcome);
        Assert.Equal(60, sc.Timers.SecondsLeft("dawn"));

        // Twenty rounds of passing: a second each.
        for (int i = 0; i < 20 * 3; i++) sim.EndTurn();
        Assert.Equal(40, sc.Timers.SecondsLeft("dawn"));

        sim.LeaveTurnMode();
        sim.Run(39.9);
        Assert.Equal(ScenarioOutcome.None, sc.Outcome);
        sim.Run(0.2);
        Assert.Equal((ScenarioOutcome.Lost, "dawn broke"), (sc.Outcome, sc.OutcomeReason));
    }

    [Fact]
    public void GettingOutWithTheIdolWins()
    {
        var (sim, sc, ada, _, _, _) = Heist();
        sim.Teleport(ada, new(1, 1, 1));
        sim.Step();
        Assert.Equal(ScenarioOutcome.None, sc.Outcome); // not without the idol
        sim.Teleport(ada, new(4, 1, 4));
        sim.Step();
        sc.Raise("idol_taken", ada);
        sim.Teleport(ada, new(1, 1, 1));
        sim.Step();
        Assert.Equal((ScenarioOutcome.Won, "got away with it"), (sc.Outcome, sc.OutcomeReason));
        sim.Run(120);
        Assert.Equal(ScenarioOutcome.Won, sc.Outcome); // dawn changes nothing now
    }

    // ---- an adventure in three acts ----

    public const string ActsJson = """
    {
      "flags": { "ritual_stopped": false },
      "counters": { "clues": 0, "doom": 0 },
      "timers": [ { "name": "doom", "after": "10s", "every": "10s" } ],
      "stages": [
        { "name": "arrival", "title": "A town with a secret" },
        { "name": "investigation", "title": "What the librarian knew", "advanceWhen": "clues >= 3 and done(find_library)" },
        { "name": "ritual", "title": "Midnight on the hill", "failWhen": "doom >= 3" }
      ],
      "objectives": [
        { "name": "ask_innkeeper", "title": "Ask the innkeeper", "stage": "arrival" },
        { "name": "find_library", "title": "Find the library", "stage": "investigation" },
        { "name": "gather_clues", "title": "Gather three clues", "stage": "investigation", "counter": "clues", "target": 3 },
        { "name": "feed_cat", "title": "Feed the cat", "stage": "investigation", "required": false },
        { "name": "stop_ritual", "title": "Stop the ritual", "stage": "ritual" }
      ],
      "autoResolve": true,
      "triggers": [
        { "name": "innkeeper", "on": { "event": "talked" }, "if": "event.text == 'innkeeper'", "do": [ { "objective": "ask_innkeeper", "state": "done" } ] },
        { "name": "library", "on": { "enter": "library" }, "if": "active(find_library)", "do": [ { "objective": "find_library", "state": "done" } ] },
        { "name": "clue", "on": { "event": "clue" }, "do": [ { "add": "clues" } ] },
        { "name": "midnight", "on": { "stage": "ritual" }, "do": [ { "start": "doom" } ] },
        { "name": "doom", "on": { "timer": "doom" }, "do": [ { "add": "doom" } ] },
        { "name": "stopped", "on": { "flag": "ritual_stopped", "becomes": true }, "do": [ { "objective": "stop_ritual", "state": "done" }, { "stop": "doom" } ] }
      ]
    }
    """;

    private static (Simulation Sim, Scenario Sc, Agent Hero, List<string> Story) Acts()
    {
        var sim = ScenarioKit.Flat();
        sim.Zone("library", new(20, 1, 20), new(24, 1, 24));
        var hero = sim.Spawn("Hero", new(2, 1, 2));
        var sc = sim.Scenario;
        sc.LoadJson(ActsJson);
        var story = new List<string>();
        sc.Objectives.StageChanged += (old, now) => story.Add($"stage {old?.Name ?? "-"} > {now?.Name ?? "-"}");
        sc.Objectives.Changed += (o, _, now) => story.Add($"{o.Name} {ObjectiveSet.StateName(now)}");
        sc.Resolved += (o, why) => story.Add($"{o}: {why}");
        return (sim, sc, hero, story);
    }

    [Fact]
    public void ThreeActsAdvanceOnTheirObjectives()
    {
        var (sim, sc, hero, story) = Acts();
        Assert.Equal(ObjectiveState.Hidden, sc.Objectives["ask_innkeeper"].State);
        sim.Step();
        Assert.Equal("arrival", sc.Objectives.CurrentStage!.Name);
        Assert.Equal(ObjectiveState.Hidden, sc.Objectives["find_library"].State);

        sim.Teleport(hero, new(21, 1, 21)); // too early: the library is not a goal yet
        sim.Step();
        sim.Teleport(hero, new(2, 1, 2));
        sc.Raise("clue");
        sc.Raise("talked", hero, text: "baker");
        sc.Raise("talked", hero, text: "innkeeper");
        Assert.Equal("investigation", sc.Objectives.CurrentStage!.Name);
        Assert.Equal(1, sc.Objectives["gather_clues"].Progress);

        sc.Raise("clue");
        sc.Raise("clue");
        Assert.Equal(ObjectiveState.Done, sc.Objectives["gather_clues"].State);
        Assert.Equal("investigation", sc.Objectives.CurrentStage!.Name);
        sim.Step();
        sim.Teleport(hero, new(21, 1, 21));
        sim.Step();
        Assert.Equal("ritual", sc.Objectives.CurrentStage!.Name);
        Assert.True(sc.Timers.IsRunning("doom"));

        sim.Run(15);
        Assert.Equal(1, sc.State.Counter("doom"));
        sc.State.SetFlag("ritual_stopped", true);
        Assert.Null(sc.Objectives.CurrentStage);
        Assert.Equal(ScenarioOutcome.Won, sc.Outcome);
        Assert.Equal(
        [
            "stage - > arrival", "ask_innkeeper active",
            "ask_innkeeper done",
            "stage arrival > investigation", "find_library active", "gather_clues active", "feed_cat active",
            "gather_clues done", "find_library done",
            "stage investigation > ritual", "stop_ritual active",
            "stop_ritual done",
            "stage ritual > -", "Won: all stages complete",
        ], story);
        Assert.Equal(ObjectiveState.Active, sc.Objectives["feed_cat"].State); // optional: never in the way
    }

    [Fact]
    public void AnActCanFailOnACondition()
    {
        var (sim, sc, _, story) = Acts();
        sim.Step();
        sc.Objectives.GoToStage("ritual");
        sim.Run(29);
        Assert.Equal(ScenarioOutcome.None, sc.Outcome);
        sim.Run(2);
        Assert.Equal((ScenarioOutcome.Lost, "stage 'ritual' failed"), (sc.Outcome, sc.OutcomeReason));
        Assert.Contains("stage arrival > ritual", story);
    }

    // ---- a trap ----

    [Fact]
    public void ATrapFiresAndReArmsAfterItsCooldown()
    {
        var sim = ScenarioKit.Flat();
        sim.Zone("corridor_plate", new(6, 1, 6), new(6, 1, 7));
        var raider = sim.Spawn("Raider", new(2, 1, 6));
        var sc = sim.Scenario;
        sc.LoadJson("""
        {
          "counters": { "darts": 0 },
          "triggers": [
            { "name": "dart_trap", "on": { "enter": "corridor_plate" }, "cooldown": "5s",
              "do": [ { "raise": "darts" }, { "add": "darts" } ] }
          ]
        }
        """);
        void StepOnAndOff()
        {
            sim.Teleport(raider, new(6, 1, 6));
            sim.Step();
            sim.Teleport(raider, new(2, 1, 6));
            sim.Step();
        }
        StepOnAndOff();
        Assert.Equal(1, sc.State.Counter("darts"));
        sim.Run(2);
        StepOnAndOff();
        Assert.Equal(1, sc.State.Counter("darts")); // still re-arming
        sim.Run(2.9);
        StepOnAndOff(); // 4.97 s after it fired
        Assert.Equal(1, sc.State.Counter("darts"));
        StepOnAndOff(); // 5 s
        Assert.Equal(2, sc.State.Counter("darts"));
        Assert.Equal(sc.Clock.Ticks - 1 + 300, sc.Triggers["dart_trap"].ReadyAt);
    }

    // ---- the data form ----

    [Fact]
    public void WhatIsWrittenBackReadsAsTheSameScenario()
    {
        foreach (var json in new[] { MorningJson, HeistJson, ActsJson })
        {
            string once = Reload(json), twice = Reload(once);
            Assert.Equal(once, twice);
            Assert.Contains("\"triggers\"", once);
        }

        static string Reload(string json)
        {
            var sim = ScenarioKit.Flat();
            foreach (var zone in new[] { "bus_stop", "neighbour_path", "post_office_steps", "plate", "exit", "library" })
                sim.Zone(zone, new(1, 1, 1), new(2, 1, 2));
            sim.Scenario.RegisterAction("turn_based", (_, _, _) => { });
            sim.Scenario.LoadJson(json);
            return sim.Scenario.ToJson();
        }
    }

    [Fact]
    public void RulesBuiltInCodeAndRulesReadFromDataAreTheSameThing()
    {
        var a = ScenarioKit.Flat();
        a.Zone("plate", new(8, 1, 8), new(8, 1, 8));
        var sc = a.Scenario;
        sc.Clock.SetRate(4, 3);
        sc.Clock.SetTime(2, ScenarioClock.ParseTime("21:15"));
        sc.Clock.RoundTicks = 120;
        sc.State.DefineFlag("armed", true);
        sc.State.DefineCounter("alert", 5);
        sc.State.DefineText("note", "hello");
        sc.Probes.Add(new Probe("dry", "plate", "fill_below") { Material = "water", Limit = 10 });
        sc.Timers.Add(ScenarioTimer.After("fuse", 2.5, everySeconds: 1));
        sc.Timers.Add(ScenarioTimer.AtTime("curtain", "20:00", every: "00:30", until: "22:00", daily: true));
        sc.Timers.Add(new ScenarioTimer("tide") { OnClock = true, Delay = 3600 * 60, AutoStart = true });
        sc.Objectives.AddStage(new Stage("one") { Title = "One", AdvanceWhen = sc.Condition("alert >= 9"), FailWhen = sc.Condition("not armed") });
        sc.Objectives.Add(new Objective("goal") { Title = "Goal", Stage = "one", Target = 3, Required = false });
        sc.Objectives.Add(new Objective("job") { Probe = "dry", Daily = true, Initial = ObjectiveState.Offered });
        sc.Objectives.AutoResolve = true;
        sc.Triggers.Add(
            new Trigger("everything", TriggerSource.CounterRisesTo("alert", 9),
                TriggerAction.SetFlag("armed", false), TriggerAction.SetCounter("alert", 0), TriggerAction.SetText("note", "bye"),
                TriggerAction.Add("alert", 2), TriggerAction.StartTimer("fuse", 90), TriggerAction.StopTimer("fuse"),
                TriggerAction.PauseTimer("fuse"), TriggerAction.ResumeTimer("fuse"), TriggerAction.Raise("boom", 3, "loud"),
                TriggerAction.Enable("other"), TriggerAction.Disable("other"), TriggerAction.Objective("goal", ObjectiveState.Failed),
                TriggerAction.Progress("goal", 2), TriggerAction.NextStage(), TriggerAction.GoToStage("one"),
                TriggerAction.Tag("seen"), TriggerAction.Untag("seen"), TriggerAction.Win("yes"), TriggerAction.Lose("no"))
            { If = sc.Condition("armed and time > 21:00"), Priority = 3, MaxFires = 4, Cooldown = 90 },
            new Trigger("other", TriggerSource.ObjectiveBecomes("goal", ObjectiveState.Done), TriggerAction.Raise("x")) { StartEnabled = false, MaxFires = 1 },
            new Trigger("s1", TriggerSource.Leave(), TriggerAction.Raise("x")),
            new Trigger("s2", TriggerSource.FlagBecomes("armed", false), TriggerAction.Raise("x")),
            new Trigger("s3", TriggerSource.TurnEnd, TriggerAction.Raise("x")),
            new Trigger("s4", TriggerSource.RoundStart, TriggerAction.Raise("x")),
            new Trigger("s5", TriggerSource.Mode("turns"), TriggerAction.Raise("x")),
            new Trigger("s6", new TriggerSource(ScenarioEventKind.Probe, "dry", ValueTest.FallsTo, 0), TriggerAction.Raise("x")),
            new Trigger("s7", TriggerSource.Tag("seen"), TriggerAction.Raise("x")),
            new Trigger("s8", TriggerSource.Outcome("lost"), TriggerAction.Raise("x")),
            new Trigger("s9", TriggerSource.Day, TriggerAction.Raise("x")),
            new Trigger("s10", TriggerSource.Text("note"), TriggerAction.Raise("x")),
            new Trigger("s11", TriggerSource.Stage("one"), TriggerAction.Raise("x")));
        string written = sc.ToJson();

        var b = ScenarioKit.Flat();
        b.Zone("plate", new(8, 1, 8), new(8, 1, 8));
        b.Scenario.LoadJson(written);
        Assert.Equal(written, b.Scenario.ToJson());

        // And they behave the same: the same save after the same events.
        foreach (var sim in new[] { a, b })
        {
            sim.Run(3);
            sim.Scenario.State.Add("alert", 4);
            sim.Run(3);
        }
        Assert.Equal(ScenarioKit.Saved(a.World), ScenarioKit.Saved(b.World));
        Assert.True(a.Scenario.Triggers["everything"].Fired == 1 && a.Scenario.Outcome == ScenarioOutcome.Won);
    }

    [Fact]
    public void ABrokenDescriptionListsEveryFaultWithItsPlaceAndAddsNothing()
    {
        var sim = ScenarioKit.Flat();
        sim.Zone("plate", new(8, 1, 8), new(8, 1, 8));
        var sc = sim.Scenario;
        var ex = Assert.Throws<ScenarioDataException>(() => sc.LoadJson("""
        {
          "clock": { "rate": 0.8, "time": "25:00", "speed": 2 },
          "flags": { "alarm": false, "lamp": "no", "time": false },
          "counters": { "alert": 0, "alarm": 1 },
          "probes": [ { "name": "p", "zone": "cellar", "test": "fill_under", "material": "cheese" } ],
          "timers": [
            { "name": "dawn" },
            { "name": "bus", "at": "07:30", "until": "07:00", "every": "00:20" },
            { "name": "bus", "after": "soon" }
          ],
          "stages": [ { "name": "one", "advanceWhen": "alrt > 3" } ],
          "objectives": [ { "name": "goal", "stage": "two", "counter": "missing", "state": "pending", "required": "yes" } ],
          "triggers": [
            { "name": "a", "on": { "enter": "plat" }, "do": [ { "raise": "x" } ] },
            { "name": "b", "on": { "counter": "alert", "becomes": "high" }, "do": [ { "add": "alarm" }, { "set": "alert", "to": true }, { "explode": "now" } ] },
            { "name": "c", "on": { "event": "x", "timer": "dawn" }, "if": "alert >", "do": [ { "start": "noon" }, { "enable": "z" }, { "call": "nothing" } ], "once": true, "max": 2 },
            { "name": "d", "do": "nothing", "cooldown": "a while", "colour": "red" },
            { "name": "e", "on": { "flag": "alarm", "risesTo": 3 }, "do": [ { "objective": "goal", "state": "finished" }, { "stage": "three" } ] }
          ],
          "extras": []
        }
        """));
        string[] expected =
        [
            "the description: unknown entry 'extras'",
            "clock: unknown entry 'speed'",
            "clock: 'rate' is clock seconds per simulated second",
            "clock: 'time' is beyond the length of a day",
            "flags.lamp: a flag starts as true or false, not a text",
            "counters.alarm: 'alarm' is already a flag",
            "flags.time: 'time' is a built-in name of conditions",
            "probes[0] 'p'.zone: unknown zone 'cellar'",
            "probes[0] 'p'.test: unknown cell test 'fill_under' (registered: empty, fill_at_least, fill_below, solid)",
            "probes[0] 'p'.material: unknown material 'cheese'",
            "timers[0] 'dawn': needs 'at' (a time of day) or 'after' (a delay)",
            "timers[1] 'bus': 'until' must be a time of day at or after the start",
            "timers[2] 'bus': there is already a timer named 'bus'",
            "timers[2] 'bus': 'after' must be a length of time",
            "stages[0] 'one'.advanceWhen: unknown name 'alrt': no flag, counter or text is called that (column 1 of \"alrt > 3\")",
            "objectives[0] 'goal': 'state' must be one of hidden, offered, active, done, failed, withdrawn; not 'pending'",
            "objectives[0] 'goal': 'required' must be true or false, not a text",
            "objectives[0] 'goal'.counter: unknown counter 'missing'",
            "objectives[0] 'goal'.stage: unknown stage 'two'",
            "triggers[0] 'a'.on: unknown zone 'plat'",
            "triggers[1] 'b'.on: 'becomes' of a counter or probe is a whole number",
            "triggers[1] 'b'.do[0]: unknown counter 'alarm'",
            "triggers[1] 'b'.do[1]: 'alert' is a counter: 'to' must be a whole number, not true/false",
            "triggers[1] 'b'.do[2]: names no action (one of: set, add,",
            "triggers[2] 'c'.on: names two sources, 'timer' and 'event'",
            "triggers[2] 'c'.if: something is missing at the end (column 8 of \"alert >\")",
            "triggers[2] 'c'.do[0]: unknown timer 'noon'",
            "triggers[2] 'c'.do[1]: unknown trigger 'z'",
            "triggers[2] 'c'.do[2]: unknown registered action 'nothing'",
            "triggers[2] 'c': give either 'once' or 'max', not both",
            "triggers[3] 'd': unknown entry 'colour'",
            "triggers[3] 'd': 'on' is missing",
            "triggers[3] 'd'.do: must be a list of actions, not a text",
            "triggers[3] 'd': 'cooldown' must be a length of time",
            "triggers[4] 'e'.on: 'risesTo' goes with counter or probe, not with 'flag'",
            "triggers[4] 'e'.do[0]: 'state' must be one of",
            "triggers[4] 'e'.do[1]: unknown stage 'three'",
        ];
        foreach (var line in expected) Assert.True(ex.Errors.Any(e => e.StartsWith(line, StringComparison.Ordinal)), "missing: " + line + "\ngot:\n" + string.Join("\n", ex.Errors));
        Assert.Equal(expected.Length, ex.Errors.Count);

        Assert.Empty(sc.Triggers.All);
        Assert.Empty(sc.Timers.All);
        Assert.Empty(sc.State.Declared);
        Assert.Empty(sc.Objectives.All);
        Assert.Empty(sc.Objectives.Stages);
        Assert.Empty(sc.Probes.All);
        Assert.Equal((1, 1), sc.Clock.Rate);
    }

    [Fact]
    public void JsonThatDoesNotParseSaysWhichLine()
    {
        var sc = ScenarioKit.Flat().Scenario;
        var ex = Assert.Throws<ScenarioDataException>(() => sc.LoadJson("{\n  \"flags\": { \"a\": true },\n  \"counters\": { \"b\": }\n}"));
        Assert.StartsWith("line 3, column", ex.Errors[0]);
    }

    [Fact]
    public void ASecondFileMayBuildOnWhatIsThereButNotRedefineIt()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        sc.LoadJson("""{ "counters": { "alert": 0 }, "triggers": [ { "name": "a", "on": { "event": "x" }, "do": [ { "add": "alert" } ] } ] }""");
        sc.LoadJson("""{ "counters": { "alert": 0 }, "triggers": [ { "name": "b", "on": { "event": "x" }, "do": [ { "add": "alert" }, { "disable": "a" } ] } ] }""");
        sc.Raise("x");
        sc.Raise("x");
        Assert.Equal(3, sc.State.Counter("alert"));
        var ex = Assert.Throws<ScenarioDataException>(() => sc.LoadJson("""{ "flags": { "alert": true }, "triggers": [ { "name": "a", "on": { "event": "x" }, "do": [] } ] }"""));
        Assert.Equal(["flags.alert: 'alert' is already a counter", "triggers[0] 'a': there is already a trigger named 'a'"], ex.Errors);
    }
}
