using Sim.Scenarios;
using Xunit;
using static Sim.Tests.LoadFixTests;

namespace Sim.Tests;

/// <summary>The reviewer's tests of the built-in tag "present" (round 7).</summary>
public class ScenarioReview7PresentTests
{
    static void Note(string s) { }
    static byte[] Raw(World w) => Unzip(Saved(w));
    const string Hall = """{ "counters":{"empty":0,"lost":0,"back":0,"went":0},"flags":{"f":false},"triggers":[{"name":"e","on":{"tag":"present"},"if":"count(hall, 'present') == 0","do":[{"add":"empty"}]},{"name":"l","on":{"tag":"present"},"if":"event.value == 0","do":[{"add":"lost"}]},{"name":"b","on":{"tag":"present"},"if":"event.value == 1 and tagged('present')","do":[{"add":"back"}]},{"name":"g","on":{"leave":"hall"},"if":"count(hall, 'present') == 0","do":[{"add":"went"}]}] }""";
    static Simulation House(int n = 3, string json = Hall) { var s = ScenarioKit.Flat(); s.Zone("hall", new(0, 1, 0), new(8, 3, 8)); for (int i = 0; i < n; i++) s.Spawn("a" + i, new(1 + i % 7, 1, 1 + i / 7)); s.Scenario.LoadJson(json); return s; }
    static bool Is(Simulation s, string c) => s.Scenario.Condition(c).Holds(s.Scenario);
    [Fact]
    public void PresentFollowsEverybody()
    {
        var s = House(); var sc = s.Scenario; var c = sc.State; Assert.True(Is(s, "count(hall, 'present') == 3 and agents('present') == 3")); s.Step();
        s.TakeOut(s.Agents[0]); Assert.True(Is(s, "count(hall) == 3 and count(hall, 'present') == 2 and agents('present') == 2"));
        s.BringBack(s.Agents[0], new(20, 1, 20)); Assert.True(Is(s, "count(hall, 'present') == 2 and agents('present') == 3")); s.Step(); Assert.Equal((1L, 1L), (c.Counter("lost"), c.Counter("back")));
        var gone = s.Agents[1]; s.Despawn(gone); Assert.True(Is(s, "count(hall, 'present') == 1 and agents('present') == 2")); Assert.False(sc.HasTag(gone, "present")); Assert.False(s.TakeOut(gone)); Assert.False(s.BringBack(gone));
        var n = s.Spawn("n", new(3, 1, 3)); Assert.True(Is(s, "count(hall, 'present') == 2")); s.TakeOut(n); s.Despawn(n); s.TakeOut(s.Agents[1]); Assert.True(Is(s, "count(hall, 'present') == 0")); s.Step();
        // (Four have lost the tag: a0 taken out, a1 despawned while present, n taken out, and the one taken out last.)
        Assert.Equal((4L, 0L), (c.Counter("lost"), sc.Overflows)); Assert.True(c.Counter("empty") >= 1);
        // twice the same: nothing is told
        long lost = c.Counter("lost"); Assert.False(s.TakeOut(s.Agents[1])); s.Step(); Assert.Equal(lost, c.Counter("lost"));
    }
    // the last one on their feet leaves for good: in the hall (the leave rule hears), and outside every zone (who hears?)
    [Theory] [InlineData(true)] [InlineData(false)]
    public void AStageThatWaitsForNobodyToBePresentHearsOfADespawn(bool inZone)
    {
        var s = House(2, """{ "stages":[{"name":"s","advanceWhen":"agents('present') == 0"},{"name":"over"}] }"""); if (!inZone) foreach (var a in s.Agents.ToList()) s.Teleport(a, new(20, 1, 20 + a.Id)); s.Step(); s.TakeOut(s.Agents[0]); s.Step(); s.Despawn(s.Agents[1]); for (int i = 0; i < 100; i++) s.Step();
        Note($"despawn of the last present, in a zone {inZone}: stage {s.Scenario.Objectives.CurrentStage?.Name}"); Assert.Equal("over", s.Scenario.Objectives.CurrentStage?.Name);
    }
    // in the middle of a step, from every kind of place, and a save right there
    [Theory] [InlineData("before")] [InlineData("after")] [InlineData("world")] [InlineData("listener")] [InlineData("action")]
    public void TakenOutInTheMiddleOfAStepGoesOnTheSame(string where)
    {
        byte[]? f = null; Simulation? main = null;
        Simulation Make(bool act)
        {
            var s = ScenarioKit.Flat(); s.Zone("hall", new(0, 1, 0), new(8, 3, 8)); if (act) for (int i = 0; i < 3; i++) s.Spawn("a" + i, new(1 + i, 1, 1)); var sc = s.Scenario;
            void Out() { if (s.Tick == 18 && s == main) { s.TakeOut(s.Agents[1]); s.BringBack(s.Agents[1]); s.TakeOut(s.Agents[0]); s.TakeOut(s.Agents[2]); s.TakeOut(s.Agents[1]); } }
            sc.RegisterAction("out", (_, _, _) => Out()); sc.LoadJson(Hall); sc.LoadJson("""{ "timers":[{"name":"t","after":"1t","every":"1t","start":true}],"triggers":[{"name":"o","on":{"timer":"t"},"do":[{"call":"WHAT"}]}] }""".Replace("WHAT", "out").Replace("\"timer\":\"t\"", where == "action" ? "\"timer\":\"t\"" : "\"event\":\"never\""));
            s.AddSystem("b", StepPhase.BeforeAgents, 5, _ => { if (where == "before") Out(); }); s.AddSystem("a", StepPhase.AfterAgents, 200, _ => { if (where == "after") Out(); }); s.AddSystem("w", StepPhase.AfterWorld, 5, _ => { if (where == "world") Out(); });
            sc.Timers.Fired += _ => { if (where == "listener") Out(); }; return s;
        }
        var a = main = Make(true); for (int i = 0; i < 18; i++) a.Step(); f = Saved(a.World); var b = Make(false); Load(b.World, f); Assert.Equal(Unzip(f), Raw(b.World)); for (int i = 0; i < 20; i++) { a.Step(); b.Step(); }
        var c = a.Scenario.State; Assert.Equal((4L, where is "listener" or "action" ? 0L : 1L, 0L), (c.Counter("lost"), c.Counter("back"), a.Scenario.Overflows)); Assert.True(c.Counter("empty") >= 1); Assert.Equal(Raw(a.World), Raw(b.World));
    }
    // cost
    [Fact]
    public void CostWithFiftyAgents()
    {
        foreach (string tag in new[] { "", ", 'present'", ", 'team:0'" })
        {
            var s = House(50, "{ \"counters\":{\"n\":0},\"triggers\":[" + string.Join(",", Enumerable.Range(0, 100).Select(i => $$"""{"name":"t{{i}}","on":{"tag":"present"},"if":"count(hall{{tag}}) == 77","do":[{"add":"n"}]}""")) + "] }"); s.Step(); var a = s.Agents[7];
            void One() { s.TakeOut(a); s.BringBack(a); } for (int i = 0; i < 200; i++) One(); long al = GC.GetAllocatedBytesForCurrentThread(); var w = System.Diagnostics.Stopwatch.StartNew(); for (int i = 0; i < 500; i++) One(); Note($"50 agents, 100 rules count(hall{tag}), out and back: {w.Elapsed.TotalMicroseconds / 500:0.0} us, {(GC.GetAllocatedBytesForCurrentThread() - al) / 500} bytes");
        }
    }
}
