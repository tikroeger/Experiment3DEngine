using Sim.Levels;
using Sim.Scenarios;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>Forces, rooms and routes in the rules of a level, and rooms in its text.</summary>
public class HauntingRulesTests
{
    private const string Prefabs = """
        prefab open
        size 4 3 2
        object chest 0,0,0 name=box
        zone far 3,0,0..3,1,1
        end prefab
        prefab shut
        size 4 3 2
        wall brick 1,0,0..1,2,1 e
        end prefab

        """;
    private const string House = "level 1\nsize 16 6 16\nlegend\n# = solid stone\nend\nbox # 0,0,0..15,0,15\n" + Prefabs
        + "room niche 2,1,2 open=open shut=shut\nmarker here 8,1,8\nmarker there 12,2,8\nroute way 5,1,10 6,1,10:e @here\nroute ring 5,1,10 6,1,10 loop=true\n"
        + "object coin 7,1,8 name=a\nobject coin 9,1,8 name=a\nobject anvil 9,1,9\nobject chest 8,1,10 name=box\nobject coin 1,1,12 name=token\n";

    private static Simulation Make(string? rules = null)
    {
        var level = LevelReader.Read(House, new LevelReadOptions { NewWorld = m => new World(m, Defs()) });
        var sim = new Simulation(level.World);
        LevelEntities.Spawn(level);
        sim.Rooms.Define(level);
        if (rules?.Contains("\"forces\"") != true) sim.Forces.Register(new Force("unrest") { Lifts = 5, Reach = 5 });
        if (rules != null) sim.Scenario.LoadJson(rules);
        return sim;
    }

    private static string On(string name, string action) => $$"""{ "triggers": [ { "name": "{{name}}", "on": { "event": "go" }, "do": [ {{action}} ] } ] }""";

    private static Simulation Done(string action, int steps = 1)
    {
        var sim = Make(On("t", action));
        var w = sim.Spawn("w", new(8, 1, 6));
        sim.Scenario.State.Tag(w, "party");
        sim.Scenario.Raise("go");
        for (int i = 0; i < steps; i++) sim.Step();
        return sim;
    }

    private static List<Entity> Named(Simulation sim, string name) => sim.World.Entities.All.Where(e => Scenario.HandleOf(e) == name).ToList();

    [Fact]
    public void ARuleLetsAForceDoThings_ToAllOfANameOrToOne()
    {
        var sim = Done("""{ "force": "unrest", "lift": "a", "from": "here", "height": 2 }""", 200);
        Assert.All(Named(sim, "a"), e => Assert.Equal(3, e.Cell.Y));
        sim = Done("""{ "force": "unrest", "lift": "anvil", "by": "party" }""");
        Assert.Empty(sim.Forces.All); // too heavy
        sim = Done("""{ "force": "unrest", "lift": "token", "by": "party" }""");
        Assert.Empty(sim.Forces.All); // too far away
        sim = Done("""{ "force": "unrest", "lift": "token" }"""); // from where it is itself
        Assert.Single(sim.Forces.All);
        sim = Done("""{ "force": "unrest", "carry": "a", "from": "here", "to": "there" }""", 300);
        Assert.Equal([new Int3(12, 2, 8), new Int3(9, 1, 8)], Named(sim, "a").Select(e => e.Cell));
        sim = Done("""{ "force": "unrest", "shake": "box", "from": "here", "for": "2s" }""");
        Assert.Equal(new Int3(8, 1, 10), Assert.Single(sim.Forces.All).Thing.Cell); // the other box is out of reach
        sim = Done("""{ "force": "unrest", "use": "box", "verb": "open", "hard": true }""");
        Assert.All(Named(sim, "box"), e => Assert.True(e.IsOpen));
        sim = Done("""{ "force": "unrest", "throw": "a", "at": "party" }""");
        Assert.Single(sim.Flights.All);
        sim = Done("""{ "force": "unrest", "throw": "a", "to": "there" }, { "force": "unrest", "lift": "token" }, { "force": "unrest", "drop": "token" }""");
        Assert.Contains(sim.Flights.All, f => Scenario.HandleOf(f.Thing) == "a");
        Assert.Empty(sim.Forces.All);
    }

    [Fact]
    public void ARoomChangesByARule_AndRulesHearOfIt()
    {
        const string rules = """
            { "counters": { "n": 0 }, "triggers": [
              { "name": "go", "on": { "event": "go" }, "do": [ { "room": "niche", "becomes": "shut", "unseenBy": "party" } ] },
              { "name": "back", "on": { "event": "back" }, "if": "room_is(niche, shut)", "do": [ { "room": "niche", "becomes": "open", "withPeople": true } ] },
              { "name": "shut", "on": { "room": "niche", "becomes": "shut" }, "do": [ { "add": "n" } ] },
              { "name": "open", "on": { "room": "niche", "becomes": "open" }, "do": [ { "add": "n", "by": 10 } ] } ] }
            """;
        var sim = Make(rules);
        Assert.Equal(sim.Scenario.ToJson(), Make(sim.Scenario.ToJson()).Scenario.ToJson());
        var w = sim.Spawn("w", new(8, 1, 6));
        sim.Scenario.State.Tag(w, "party");
        w.Facing = Math.Atan2(-4, -6); // whichever way angles go: looked at below
        bool sees = sim.Sight.SeesInto(w, sim.Rooms.BoxOf("niche"));
        sim.Scenario.Raise("back"); // it is open: nothing
        sim.Scenario.Raise("go");
        sim.Step();
        Assert.Equal(sees ? "open" : "shut", sim.Rooms.Current("niche"));
        Assert.True(sim.Despawn(w));
        sim.Scenario.Raise("go");
        sim.Step();
        Assert.Equal("shut", sim.Rooms.Current("niche"));
        Assert.Equal(1, sim.Scenario.State.Counter("n"));
        sim.Scenario.Raise("back");
        sim.Step();
        Assert.Equal(11, sim.Scenario.State.Counter("n"));
        Assert.False(sim.World.Zones.Has("niche.nothing"));
        Assert.True(sim.World.Zones.Has("niche.far"));
    }

    [Fact]
    public void AFileSavedWhileARoomIsBeingTold_HasTheNewsForTheRules()
    {
        const string rules = """{ "counters": { "n": 0 }, "triggers": [ { "name": "shut", "on": { "room": "niche", "becomes": "shut" }, "do": [ { "add": "n" } ] } ] }""";
        var sim = Make(rules);
        byte[]? file = null;
        sim.World.Zones.Changed += _ => file ??= ScenarioKit.Saved(sim.World);
        Assert.Equal(Reason.None, sim.Rooms.Exchange("niche", "shut"));
        Assert.Equal(1, sim.Scenario.State.Counter("n"));
        var other = Make(rules);
        WorldSerializer.LoadInto(other.World, new MemoryStream(file!));
        Assert.Equal("shut", other.Rooms.Current("niche"));
        other.Step();
        Assert.Equal(1, other.Scenario.State.Counter("n"));
    }

    [Fact]
    public void AThingGoesAlongARoute_OnePointEachTime()
    {
        var sim = Make();
        var token = sim.Scenario.FindEntity("token")!;
        var seen = new List<Int3>();
        for (int i = 0; i < 4; i++) { sim.Scenario.MoveEntityAlong("token", "way"); seen.Add(token.Cell); }
        Assert.Equal([new(5, 1, 10), new(6, 1, 10), new(8, 1, 8), new(8, 1, 8)], seen);
        Assert.False(sim.Scenario.MoveEntityAlong("token", "way"));
        seen.Clear();
        for (int i = 0; i < 3; i++) { sim.Scenario.MoveEntityAlong("token", "ring"); seen.Add(token.Cell); }
        Assert.Equal([new(5, 1, 10), new(6, 1, 10), new(5, 1, 10)], seen);
        Assert.False(sim.Scenario.MoveEntityAlong("token", "nowhere"));
    }

    [Theory]
    [InlineData("""{ "force": "calm", "lift": "a" }""", "unknown force 'calm'")]
    [InlineData("""{ "force": "unrest" }""", "what does the force do")]
    [InlineData("""{ "force": "unrest", "lift": "a", "drop": "a" }""", "one thing at a time")]
    [InlineData("""{ "force": "unrest", "lift": "a", "verb": "open" }""", "verb")]
    [InlineData("""{ "force": "unrest", "lift": "a", "height": 0 }""", "'height'")]
    [InlineData("""{ "force": "unrest", "lift": "a", "by": "x", "from": "here" }""", "not both")]
    [InlineData("""{ "force": "unrest", "throw": "a" }""", "either 'at'")]
    [InlineData("""{ "force": "unrest", "carry": "a", "to": "attic" }""", "unknown marker 'attic'")]
    [InlineData("""{ "force": "unrest", "use": "box", "verb": "sing" }""", "do not know the verb 'sing'")]
    [InlineData("""{ "room": "attic", "becomes": "shut" }""", "unknown room 'attic'")]
    [InlineData("""{ "room": "niche", "becomes": "gone" }""", "no variant 'gone'")]
    [InlineData("""{ "move": "a", "along": "path" }""", "unknown route 'path'")]
    [InlineData("""{ "move": "a", "along": "way", "to": "here" }""", "either 'to'")]
    public void MistakesInRulesAreNamed(string action, string message)
    {
        var ex = Assert.Throws<ScenarioDataException>(() => Make(On("t", action)));
        Assert.Contains(message, ex.Message);
        Assert.Contains("triggers[0] 't'", ex.Message);
    }

    [Theory]
    [InlineData("room niche 2,1,2 open=open shut=flat", "of one size")]
    [InlineData("room niche 2,1,2", "no variants")]
    [InlineData("room niche 2,1,2 open=opened", "unknown prefab 'opened'")]
    [InlineData("room niche 2,1,2 a.b=open", "cannot contain a dot")]
    [InlineData("room niche 2,1,2 a=open\nroom niche 9,1,2 a=open", "already exists")]
    [InlineData("room niche 14,1,2 a=open", "cannot stamp")]
    public void MistakesInTheRoomsOfALevelAreNamed(string line, string message)
    {
        string text = "level 1\nsize 16 6 16\n" + Prefabs + "prefab flat\nsize 4 1 2\nend prefab\n" + line + "\n";
        Assert.Contains(message, Assert.Throws<LevelFormatException>(() => LevelReader.Read(text)).Message);
    }

    [Fact]
    public void ARoomInALevelMayBeTurned_AndIsNotLostUnheardWhenTheLevelIsWritten()
    {
        var level = LevelReader.Read("level 1\nsize 16 6 16\n" + Prefabs + "room niche 3,1,4 open=open shut=shut rot=90\n", new LevelReadOptions { NewWorld = m => new World(m, Defs()) });
        var sim = new Simulation(level.World);
        LevelEntities.Spawn(level);
        sim.Rooms.Define(level);
        Assert.Equal(new Box3(new(3, 1, 4), new(4, 3, 7)), sim.Rooms.BoxOf("niche"));
        Assert.Equal(Reason.None, sim.Rooms.Exchange("niche", "shut"));
        Assert.NotEqual(MaterialTable.Air, level.World.GetFace(new(3, 1, 6), Axis.Z));
        Assert.Contains("niche", Assert.Throws<ArgumentException>(() => LevelWriter.Write(level)).Message);
        Assert.NotEmpty(LevelWriter.Write(level.World));
    }

    private static (Simulation Sim, Agent Who) Watched(string? rules = null)
    {
        var sim = Make(rules);
        var who = sim.Spawn("w", new(4, 1, 8)); // looks at the niche, which is north of it
        who.Facing = Math.PI;
        sim.Scenario.State.Tag(who, "party");
        Assert.True(sim.Sight.SeesInto(who, sim.Rooms.BoxOf("niche")));
        return (sim, who);
    }

    private static void Steps(Simulation sim, int n) { for (int i = 0; i < n; i++) sim.Step(); }

    [Fact]
    public void ARoomWaitsUntilNobodyLooksOrStandsThere_AlsoInASave()
    {
        var (sim, who) = Watched();
        var party = Viewers.Tagged("party");
        Assert.Equal(Reason.InView, sim.Rooms.ExchangeWhenPossible("niche", "shut", unseenBy: party));
        Assert.Equal("shut", sim.Rooms.WaitsFor("niche"));
        Steps(sim, 60);
        Assert.Equal("open", sim.Rooms.Current("niche"));
        Assert.InRange(BlockDamage.Try(sim.World, "rooms"), 20, 10000);
        byte[] file = ScenarioKit.Saved(sim.World);
        var other = Make();
        _ = other.Scenario; // who belongs to the party is known there: a game that asks for tags has one
        WorldSerializer.LoadInto(other.World, new MemoryStream(file));
        Assert.Equal(file, ScenarioKit.Saved(other.World));
        foreach (var s in new[] { sim, other })
        {
            var w = s.Agents[0];
            Assert.Equal("shut", s.Rooms.WaitsFor("niche"));
            w.Facing = 0;
            Steps(s, 6);
            Assert.Equal("shut", s.Rooms.Current("niche"));
            Assert.Null(s.Rooms.WaitsFor("niche"));
        }
        Assert.Equal(ScenarioKit.Saved(sim.World), ScenarioKit.Saved(other.World));

        // Somebody in it is waited for as well; and the last word counts.
        sim.Teleport(sim.Agents[0], new(2, 1, 2));
        Assert.Equal(Reason.Occupied, sim.Rooms.ExchangeWhenPossible("niche", "open"));
        Steps(sim, 30);
        Assert.Equal(Reason.AlreadyDone, sim.Rooms.ExchangeWhenPossible("niche", "shut"));
        Assert.Null(sim.Rooms.WaitsFor("niche"));
        Assert.Equal(Reason.Occupied, sim.Rooms.ExchangeWhenPossible("niche", "open"));
        Assert.True(sim.Rooms.CallOff("niche"));
        Assert.False(sim.Rooms.CallOff("niche"));
        sim.Teleport(sim.Agents[0], new(8, 1, 12));
        Steps(sim, 30);
        Assert.Equal("shut", sim.Rooms.Current("niche"));
    }

    [Fact]
    public void ARuleLetsARoomWait_AndCallsItOff()
    {
        const string rules = """
            { "triggers": [
              { "name": "go", "on": { "event": "go" }, "do": [ { "room": "niche", "becomes": "shut", "unseenBy": "party", "waits": true } ] },
              { "name": "no", "on": { "event": "no" }, "do": [ { "room": "niche", "callOff": true } ] } ] }
            """;
        var (sim, who) = Watched(rules);
        Assert.Equal(sim.Scenario.ToJson(), Make(sim.Scenario.ToJson()).Scenario.ToJson());
        sim.Scenario.Raise("go");
        Steps(sim, 12);
        Assert.Equal("shut", sim.Rooms.WaitsFor("niche"));
        sim.Scenario.Raise("no");
        Steps(sim, 1);
        who.Facing = 0;
        Steps(sim, 60);
        Assert.Equal("open", sim.Rooms.Current("niche"));
        sim.Scenario.Raise("go");
        Steps(sim, 1);
        Assert.Equal("shut", sim.Rooms.Current("niche"));
    }

    [Fact]
    public void WhilePlayersThinkARoomWaits()
    {
        var (sim, who) = Watched();
        sim.EnterTurnMode();
        Steps(sim, 5);
        sim.Rooms.ExchangeWhenPossible("niche", "shut", unseenBy: Viewers.Tagged("party"));
        who.Facing = 0;
        Steps(sim, 300);
        Assert.Equal("open", sim.Rooms.Current("niche"));
        sim.EndTurn();
        Steps(sim, 60);
        Assert.Equal("shut", sim.Rooms.Current("niche"));
    }

    [Fact]
    public void AGameSavedBecauseARoomHasChangedGoesOnTheSame()
    {
        const string rules = """
            { "counters": { "n": 0 }, "triggers": [
              { "name": "go", "on": { "event": "go" }, "do": [ { "room": "niche", "becomes": "shut", "unseenBy": "party", "waits": true } ] },
              { "name": "shut", "on": { "room": "niche", "becomes": "shut" }, "do": [ { "add": "n", "by": 1 }, { "room": "niche", "becomes": "open", "unseenBy": "party", "waits": true } ] } ] }
            """;
        var (sim, who) = Watched(rules);
        byte[]? file = null;
        sim.Rooms.Exchanged += (_, v) => { if (v == "shut") sim.AtSavePoint(() => file = ScenarioKit.Saved(sim.World)); };
        sim.Scenario.Raise("go");
        Steps(sim, 9);
        who.Facing = 0;
        while (file == null) Steps(sim, 1);
        var other = Make(rules);
        WorldSerializer.LoadInto(other.World, new MemoryStream(file));
        for (int i = 0; i < 40; i++)
        {
            Assert.Equal(ScenarioKit.Saved(sim.World), ScenarioKit.Saved(other.World));
            Steps(sim, 1);
            Steps(other, 1);
        }
        Assert.Equal(1, other.Scenario.State.Counter("n"));
        Assert.Equal("open", other.Rooms.Current("niche"));
    }

    [Theory]
    [InlineData("", "niche.box")]
    [InlineData(" names=own", "niche.box")]
    [InlineData(" names=shared", "box")]
    public void ThingsInARoomAreNamedAfterItUnlessTheyShareTheirNames(string names, string name)
    {
        var level = LevelReader.Read(House.Replace("open=open shut=shut", "shut=shut open=open" + names), new LevelReadOptions { NewWorld = m => new World(m, Defs()) });
        var sim = new Simulation(level.World);
        LevelEntities.Spawn(level);
        sim.Rooms.Define(level);
        int before = Named(sim, name).Count;
        Assert.Equal(Reason.None, sim.Rooms.Exchange("niche", "open"));
        Assert.Equal(before + 1, Named(sim, name).Count);
        Assert.True(sim.World.Zones.Has("niche.far"));
    }

    [Fact]
    public void ATrapInTheFirstShapeOfARoomIsCheckedLikeOthers()
    {
        string With(string plate) => House.Replace("object chest 0,0,0 name=box\n", $"object chest 0,0,0 name=box\ntrap pit when={plate}\nnoise 1,1,1 loudness=1\nend\n");
        var options = new LevelReadOptions { NewWorld = m => new World(m, Defs()) };
        Assert.Single(LevelReader.Read(With("box"), options).Traps);
        Assert.Contains("nothing_there", Assert.Throws<LevelFormatException>(() => LevelReader.Read(With("nothing_there"), options)).Message);
    }
}
