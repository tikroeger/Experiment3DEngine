using Sim.Scenarios;
using Xunit;
using static Sim.Tests.LoadFixTests;

namespace Sim.Tests;

/// <summary>The built-in tag "present": every agent has it who is in play and not taken out.</summary>
public class ScenarioPresentTests
{
    const string Level = """
    { "counters": { "empty": 0, "lost": 0, "back": 0 },
      "triggers": [
        { "name": "hall_empty", "on": { "tag": "present" }, "if": "count(hall, 'present') == 0", "do": [ { "add": "empty" } ] },
        { "name": "any", "on": { "tag": "present" }, "if": "event.value == 0", "do": [ { "add": "lost" } ] },
        { "name": "again", "on": { "tag": "present" }, "if": "event.value == 1", "do": [ { "add": "back" } ] } ],
      "stages": [ { "name": "heist", "advanceWhen": "count(hall, 'present') == 0" }, { "name": "over" } ] }
    """;

    static (Simulation Sim, Agent A, Agent B) Make()
    {
        var sim = ScenarioKit.Flat();
        sim.Zone("hall", new(0, 1, 0), new(8, 3, 8));
        var a = sim.Spawn("a", new(2, 1, 2));
        var b = sim.Spawn("b", new(4, 1, 2));
        b.Team = 1;
        sim.Scenario.LoadJson(Level);
        return (sim, a, b);
    }

    [Fact]
    public void WhoIsTakenOutIsNotPresent()
    {
        var (sim, a, b) = Make();
        var sc = sim.Scenario;
        sim.Step();
        Assert.True(sc.HasTag(a, "present"));
        Assert.Equal(2, sc.State.CountTagged("present"));
        Assert.True(sc.Condition("count(hall) == 2 and count(hall, 'present') == 2 and agents('present', 'team:1') == 1").Holds(sc));

        Assert.True(sim.TakeOut(a));
        Assert.False(sc.HasTag(a, "present"));
        // Lying there, it still counts in the zone; it is the tag that tells them apart.
        Assert.True(sc.Condition("count(hall) == 2 and count(hall, 'present') == 1 and agents('present') == 1").Holds(sc));
        sim.Step();
        Assert.Equal((1L, 0L, "heist"), (sc.State.Counter("lost"), sc.State.Counter("empty"), sc.Objectives.CurrentStage?.Name));

        Assert.True(sim.TakeOut(b));
        sim.Step();
        // The rule looked at its condition again, and so did the stage.
        Assert.Equal((2L, 1L, "over"), (sc.State.Counter("lost"), sc.State.Counter("empty"), sc.Objectives.CurrentStage?.Name));

        Assert.True(sim.BringBack(a));
        sim.Step();
        Assert.True(sc.HasTag(a, "present"));
        Assert.Equal((1L, 1L), (sc.State.Counter("back"), sc.State.Counter("empty")));

        sim.Despawn(b);
        Assert.Equal(1, sc.State.CountTagged("present"));
    }

    [Fact]
    public void TheGameCannotSetOrRemoveIt()
    {
        var (sim, a, _) = Make();
        var sc = sim.Scenario;
        Assert.Throws<ArgumentException>(() => sc.State.Tag(a, "present"));
        Assert.Throws<ArgumentException>(() => sc.State.Untag(a, "present"));
        Assert.True(sc.HasTag(a, "present"));
        foreach (string action in new[] { "tag", "untag" })
        {
            var x = Assert.Throws<ScenarioDataException>(() => sc.LoadJson($$"""{ "triggers": [ { "name": "t", "on": { "event": "x" }, "do": [ { "{{action}}": "present" } ] } ] }"""));
            Assert.Contains("TakeOut", x.Message);
        }
        Assert.ThrowsAny<Exception>(() => sc.Triggers.Add(new Trigger("code", TriggerSource.Event("x"), TriggerAction.Tag("present"))));
        // Other tags that merely look like it are the game's as before.
        Assert.True(sc.State.Tag(a, "Present"));
        Assert.True(sc.State.Tag(a, "presently"));
    }

    [Fact]
    public void ASaveKeepsWhoIsPresent()
    {
        var (sim, a, b) = Make();
        sim.Step();
        sim.TakeOut(a);
        // Saved before the scenario has told anybody: the event waits in the file.
        var early = Saved(sim.World);
        sim.Step();
        var late = Saved(sim.World);
        for (int i = 0; i < 20; i++) sim.Step();
        sim.TakeOut(b);
        for (int i = 0; i < 20; i++) sim.Step();
        var end = Raw(sim.World);

        foreach (var file in new[] { early, late })
        {
            var (other, a2, b2) = Make();
            Load(other.World, file);
            var sc = other.Scenario;
            a2 = other.Agents.First(x => x.Id == a.Id);
            b2 = other.Agents.First(x => x.Id == b.Id);
            Assert.False(sc.HasTag(a2, "present"));
            Assert.True(sc.HasTag(b2, "present"));
            Assert.Equal(1, sc.State.CountTagged("present"));
            other.Step();
            Assert.Equal(1, sc.State.Counter("lost"));
            Assert.Empty(sc.LoadMismatches);
            for (int i = file == early ? 0 : 1; i < 20; i++) other.Step();
            other.TakeOut(b2);
            for (int i = 0; i < 20; i++) other.Step();
            Assert.Equal("over", sc.Objectives.CurrentStage?.Name);
            Assert.Equal(end, Raw(other.World));
        }
    }

    static byte[] Raw(World w) => Unzip(Saved(w));

    [Fact]
    public void AFileWithATagOfThatNameLoadsAndTheTagIsDropped()
    {
        // A game from before the tag was built in had a tag "present" of its own. Such a file is made
        // here from one with a tag of the same length, renamed in the block.
        var (sim, a, b) = Make();
        sim.Scenario.State.Tag(b, "presenu");
        sim.Scenario.State.Tag(a, "party");
        sim.Step();
        sim.TakeOut(b);
        sim.Step();
        byte[] block = sim.World.CollectState().First(x => x.Key == Scenario.StateKey).Bytes;
        int at = block.AsSpan().IndexOf("presenu"u8);
        Assert.True(at > 0);
        block[at + 6] = (byte)'t';
        var w = new World(MaterialTable.CreateDefault());
        var blocks = sim.World.CollectState().ToList();
        foreach (var x in blocks)
        {
            byte[] bytes = x.Key == Scenario.StateKey ? block : x.Bytes;
            w.AttachState(x.Key, x.Version, o => o.Write(bytes), (_, _) => () => { });
        }

        var (other, _, _) = Make();
        Load(other.World, Saved(w));
        var sc = other.Scenario;
        Assert.Contains(sc.LoadMismatches, m => m.Contains("'present'"));
        Assert.False(sc.State.IsTagged(b.Id, "present"));
        // Who is present is what the simulation says: b was taken out, whatever the game's old tag said.
        Assert.False(sc.HasTag(other.Agents.First(x => x.Id == b.Id), "present"));
        Assert.True(sc.HasTag(other.Agents.First(x => x.Id == a.Id), "present"));
        // What is written from now on does not hold it, and the other tags are as they were.
        Assert.True(sc.State.IsTagged(a.Id, "party"));
        byte[] again = other.World.CollectState().First(x => x.Key == Scenario.StateKey).Bytes;
        Assert.True(again.AsSpan().IndexOf("present"u8) < 0 && again.AsSpan().IndexOf("party"u8) > 0);
        other.Step();
        Load(other.World, Saved(other.World));
        Assert.Empty(other.Scenario.LoadMismatches);
    }

    const string Crowd = """
    { "counters": { "came": 0, "guards": 0, "went": 0 },
      "triggers": [
        { "name": "came", "on": { "tag": "present" }, "if": "event.value == 1", "do": [ { "add": "came" } ] },
        { "name": "guard", "on": { "tag": "present" }, "if": "event.value == 1 and tagged('team:1')", "do": [ { "add": "guards" } ] },
        { "name": "went", "on": { "tag": "present" }, "if": "event.value == 0", "do": [ { "add": "went" } ] } ],
      "stages": [ { "name": "wait", "advanceWhen": "agents('present') >= 2" }, { "name": "full", "advanceWhen": "agents('present') == 0" }, { "name": "empty" } ] }
    """;

    [Fact]
    public void ComingAndGoingForGoodAreToldLikeTakingOutAndBringingBack()
    {
        var sim = ScenarioKit.Flat();
        var sc = sim.Scenario;
        sc.LoadJson(Crowd);
        sim.Step();
        Assert.Equal("wait", sc.Objectives.CurrentStage?.Name);

        // Told with the next thing that happens, not from inside Spawn: the rule sees the team the game then set.
        var a = sim.Spawn("a", new(20, 1, 20));
        var guard = sim.Spawn("guard", new(22, 1, 20));
        guard.Team = 1;
        Assert.Equal(0, sc.State.Counter("came"));
        // A save in between holds the two events that wait.
        var file = Saved(sim.World);
        sim.Step();
        Assert.Equal((2L, 1L, "full"), (sc.State.Counter("came"), sc.State.Counter("guards"), sc.Objectives.CurrentStage?.Name));

        var other = ScenarioKit.Flat();
        other.Scenario.LoadJson(Crowd);
        Load(other.World, file);
        other.Step();
        Assert.Equal(Raw(sim.World), Raw(other.World));

        // Outside every zone, nobody moving: the stage hears of the last one leaving.
        sim.TakeOut(a);
        sim.Step();
        sim.Despawn(guard);
        Assert.Equal((2L, "empty"), (sc.State.Counter("went"), sc.Objectives.CurrentStage?.Name));
        // Who was taken out had lost the tag already: leaving for good tells nothing more.
        sim.Despawn(a);
        sim.Step();
        Assert.Equal(2, sc.State.Counter("went"));
    }
}
