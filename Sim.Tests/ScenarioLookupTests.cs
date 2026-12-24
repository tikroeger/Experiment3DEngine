using Sim.Scenarios;
using Xunit;
using static Sim.Tests.LoadFixTests;

namespace Sim.Tests;

/// <summary>
/// Entities found by the name rules know them by, without looking through all of them with every
/// step; and what holds for stages that wait for a time while time passes in a wait.
/// </summary>
public class ScenarioLookupTests
{
    static Entity? Slowly(Simulation s, string handle) => s.World.Entities.All.FirstOrDefault(e => Scenario.HandleOf(e) == handle);

    [Fact]
    public void TheEntityFoundIsTheFirstByIdWhateverChanges()
    {
        var s = ScenarioKit.Flat();
        var sc = s.Scenario;
        var es = s.World.Entities;
        Assert.Null(sc.FindEntity("gate"));
        var a = es.SpawnOnFace("lamp", new(4, 1, 9), Axis.Z)!;
        var b = es.SpawnOnFace("lamp", new(7, 1, 9), Axis.Z)!;
        // Without a name of its own an entity goes by the name of its type.
        Assert.Same(a, sc.FindEntity("lamp"));
        b.Set(Scenario.EntityNameKey, "gate");
        Assert.Same(b, sc.FindEntity("gate"));
        a.Set(Scenario.EntityNameKey, "gate");
        Assert.Same(a, sc.FindEntity("gate"));
        Assert.Null(sc.FindEntity("lamp"));
        a.Set(Scenario.EntityNameKey, "other");
        Assert.Same(b, sc.FindEntity("gate"));
        a.Set(Scenario.EntityNameKey, "gate");
        es.Remove(a);
        Assert.Same(b, sc.FindEntity("gate"));
        es.Remove(b);
        Assert.Null(sc.FindEntity("gate"));
        var c = es.SpawnOnFace("lamp", new(10, 1, 9), Axis.Z)!;
        Assert.Null(sc.FindEntity("gate"));
        c.Set(Scenario.EntityNameKey, "gate");
        Assert.Same(c, sc.FindEntity("gate"));
        // After a load the entities are other objects: the one found is the loaded one, the same as a search finds.
        Load(s.World, Saved(s.World));
        Assert.NotSame(c, sc.FindEntity("gate"));
        Assert.Same(Slowly(s, "gate"), sc.FindEntity("gate"));
    }

    [Fact]
    public void RandomChangesFindWhatASearchFinds()
    {
        var s = ScenarioKit.Flat();
        s.World.EntityDefs.Add(new EntityDef("idol") { Carriable = true, Weight = 1 });
        var sc = s.Scenario;
        var es = s.World.Entities;
        var rng = new Random(11);
        string[] names = ["gate", "door", "idol", "lamp", "none", ""];
        var carrier = s.Spawn("carrier", new(2, 1, 2));
        for (int i = 0; i < 1500; i++)
        {
            var all = es.All.ToList();
            switch (rng.Next(9))
            {
                case 0: case 1: es.SpawnOnFace("lamp", new(1 + rng.Next(28), 1, 9 + rng.Next(10)), Axis.Z); break;
                case 2: es.Spawn("idol", new(1 + rng.Next(28), 1, 1 + rng.Next(6))); break;
                case 3: case 4: if (all.Count > 0) all[rng.Next(all.Count)].Set(Scenario.EntityNameKey, names[rng.Next(names.Length)]); break;
                case 5: if (all.Count > 0) es.Remove(all[rng.Next(all.Count)]); break;
                case 6: if (all.FirstOrDefault(e => e.Def.Name == "idol" && e.Placement != EntityPlacement.Held) is { } idol && !carrier.Gone) es.GiveTo(carrier, idol); break;
                // What an agent carries goes with it, without a word until the agent has gone.
                case 7: if (rng.Next(6) == 0 && !carrier.Gone) { s.Despawn(carrier, CarriedThings.Remove); carrier = s.Spawn("carrier", new(2, 1, 2)); } break;
                case 8: if (rng.Next(10) == 0) Load(s.World, Saved(s.World)); else s.Step(); break;
            }
            foreach (string name in names)
                if (name != "") Assert.Same(Slowly(s, name), sc.FindEntity(name));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStageThatNamesAnEntityAllocatesNothingPerStep(bool exists)
    {
        var s = ScenarioKit.Flat();
        var sc = s.Scenario;
        var es = s.World.Entities;
        for (int i = 0; i < 400; i++) es.SpawnOnFace("lamp", new(1 + i % 28, 1, 5 + i / 28), Axis.Z);
        Entity? gate = null;
        if (exists) (gate = es.SpawnOnFace("lamp", new(1, 1, 25), Axis.Z)!).Set(Scenario.EntityNameKey, "gate");
        gate?.Set(StateKeys.On, false);
        sc.LoadJson("""{ "stages":[{"name":"s0","advanceWhen":"entity_is(gate, on) or entity_value(gate, level) > 3"},{"name":"s1"}] }""");
        for (int i = 0; i < 500; i++) sc.Step(true);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) sc.Step(true);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal("s0", sc.Objectives.CurrentStage?.Name);
        // And what is kept is not out of date: the gate appears, or is switched, and the stage is left with that step.
        if (gate == null) (gate = es.SpawnOnFace("lamp", new(1, 1, 25), Axis.Z)!).Set(Scenario.EntityNameKey, "gate");
        gate.Set(StateKeys.On, true);
        sc.Step(true);
        Assert.Equal("s1", sc.Objectives.CurrentStage?.Name);
    }

    // ---- stages that wait for a time, while time passes in a wait ----

    static (Simulation Sim, List<string> Left) Night(string stages, string more = "")
    {
        var s = ScenarioKit.Flat();
        s.Scenario.RegisterAction("wait", (sc, _, a) => sc.Clock.Advance(long.Parse(a!)));
        s.Scenario.LoadJson($$"""{ "clock":{"rate":1,"time":"22:00"},"counters":{"n":0},"stages":[{{stages}}]{{more}} }""");
        var left = new List<string>();
        s.Scenario.Objectives.StageChanged += (_, to) => left.Add($"{to?.Name}@{s.Scenario.Clock.Ticks}");
        s.Step();
        left.Clear();
        return (s, left);
    }

    const string ByTicks = """{"name":"s0","advanceWhen":"ticks >= 50"},{"name":"s1"}""";
    const string ByTime = """{"name":"evening","advanceWhen":"time >= 23:00"},{"name":"night"}""";
    const string Eight = "1728000"; // eight hours, in ticks

    /// <summary>Step by step a stage is left in the step in which its condition comes true.</summary>
    [Fact]
    public void StepByStepAStageIsLeftWhenItsTimeComes()
    {
        var (s, left) = Night(ByTicks);
        for (int i = 0; i < 100; i++) s.Step();
        Assert.Equal(["s1@50"], left);
    }

    /// <summary>
    /// A wait is not stepped through: the stages are looked at where something comes due (a timer,
    /// midnight) and at its end. So a time that lies inside the wait is noticed late, and a time
    /// of day that is over again by the end is not noticed at all.
    /// </summary>
    [Fact]
    public void InAWaitTheStagesAreLookedAtWhereSomethingComesDue()
    {
        var (s, left) = Night(ByTicks);
        s.Scenario.Clock.Advance(1000);
        Assert.Equal(["s1@1001"], left);

        // With a timer on the way (nobody need listen to it): at its first beat after the time.
        (s, left) = Night(ByTicks, ""","timers":[{"name":"beat","after":"1s","every":"1s","start":true}]""");
        s.Scenario.Clock.Advance(1000);
        Assert.Equal(["s1@60"], left);

        // Slept from 22:00 to 06:00 over "time >= 23:00": at 06:00 it is not so, and nothing came due at 23:00.
        (s, left) = Night(ByTime);
        s.Scenario.Clock.Advance(long.Parse(Eight));
        for (int i = 0; i < 5; i++) s.Step();
        Assert.Empty(left);
    }

    /// <summary>What a level uses instead: a timer at that time of day, whose rule changes the stage. Time that passes does not miss it.</summary>
    [Theory]
    [InlineData("advance")]
    [InlineData("rule")]
    [InlineData("steps")]
    public void ATimerAtThatTimeIsNotMissedByAWait(string how)
    {
        const string timer = ""","timers":[{"name":"eleven","at":"23:00","daily":true}],"triggers":[{"name":"night","on":{"timer":"eleven"},"do":[{"stage":"night"}]},{"name":"bed","on":{"event":"sleep"},"do":[{"call":"wait","arg":"1728000"},{"add":"n"}]}]""";
        var (s, left) = Night("""{"name":"evening"},{"name":"night"}""", timer);
        long start = s.Scenario.Clock.Ticks;
        if (how == "advance") s.Scenario.Clock.Advance(long.Parse(Eight));
        else if (how == "rule") s.Scenario.Raise("sleep");
        else for (int i = 0; i < 3600 * 60 + 5; i++) s.Step();
        // From outside and step by step the stage changes at 23:00. Inside a rule's wait the timer fires at
        // 23:00 too, but what it sets off is told when the rule that waits has ended: at 06:00.
        long at = how == "rule" ? start + long.Parse(Eight) : start + 3600 * 60 - 1;
        Assert.Equal([$"night@{at}"], left);
    }

    /// <summary>A jump is not time passing: what lies between does not happen, a timer on the way included.</summary>
    [Fact]
    public void AJumpPassesOverTheTimerAndTheStage()
    {
        var (s, left) = Night(ByTime, ""","timers":[{"name":"eleven","at":"23:00","daily":true}],"triggers":[{"name":"t","on":{"timer":"eleven"},"do":[{"add":"n"}]}]""");
        s.Scenario.Clock.JumpTo(2, 6 * 3600);
        for (int i = 0; i < 5; i++) s.Step();
        Assert.Empty(left);
        Assert.Equal(0, s.Scenario.State.Counter("n"));
        // Jumped to a time at which the condition holds, it is seen at once.
        (s, left) = Night(ByTime);
        s.Scenario.Clock.JumpTo(1, 23 * 3600 + 1800);
        Assert.Single(left);
    }

    /// <summary>
    /// Stages in a circle: each must be left by something that stops being true once the next is
    /// entered. Two times of day that are both past for part of the day chase each other into the limit.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DayAndNightInACircle(bool rightly)
    {
        string day = rightly ? "time >= 22:00 or time < 06:00" : "time >= 22:00", night = rightly ? "time >= 06:00 and time < 22:00" : "time >= 06:00";
        var s = ScenarioKit.Flat();
        s.Scenario.LoadJson($$"""{ "clock":{"rate":216000,"time":"21:00"},"stages":[{"name":"day","advanceWhen":"{{day}}"},{"name":"night","advanceWhen":"{{night}}"},{"name":"over"}],"triggers":[{"name":"again","on":{"stage":"over"},"do":[{"stage":"day"}]}] }""");
        var entered = new List<string>();
        s.Scenario.Objectives.StageChanged += (_, to) => { if (to?.Name is "day" or "night") entered.Add($"{to.Name} {s.Scenario.Clock.TimeOfDay / 3600:00}h"); };
        // Three days at an hour a step.
        for (int i = 0; i < 72; i++) s.Step();
        if (rightly)
        {
            Assert.Equal(0, s.Scenario.Overflows);
            Assert.Equal(["day 22h", "night 22h", "day 06h", "night 22h", "day 06h", "night 22h", "day 06h"], entered);
        }
        else Assert.True(s.Scenario.Overflows > 0);
    }

    /// <summary>A condition of the game's in a stage is asked with every step in which the clock moves, and not while it stands.</summary>
    [Fact]
    public void AConditionOfTheGameIsAskedWithEveryStepOfTheClock()
    {
        int asked = 0;
        bool angry = false;
        var s = ScenarioKit.Flat();
        s.Scenario.RegisterCondition("ask", (_, _, _) => { asked++; return angry ? throw new ApplicationException("mine") : false; });
        s.Scenario.LoadJson("""{ "stages":[{"name":"s0","advanceWhen":"ask()"},{"name":"s1"}] }""");
        s.Step();
        int before = asked;
        for (int i = 0; i < 100; i++) s.Step();
        Assert.Equal(100, asked - before);
        s.Scenario.Clock.Paused = true;
        s.Step();
        before = asked;
        for (int i = 0; i < 100; i++) s.Step();
        Assert.Equal(0, asked - before);
        // One that throws does so with every step; the step is done whole all the same, and the stage stays.
        s.Scenario.Clock.Paused = false;
        angry = true;
        long ticks = s.Scenario.Clock.Ticks;
        int thrown = 0;
        for (int i = 0; i < 10; i++) try { s.Step(); } catch (ApplicationException) { thrown++; }
        Assert.Equal((10, ticks + 10, "s0"), (thrown, s.Scenario.Clock.Ticks, s.Scenario.Objectives.CurrentStage?.Name));
    }
}
