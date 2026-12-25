using Sim.Ai;
using Sim.Levels;
using Sim.Rules;
using Sim.Scenarios;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>Forces, nerves and kinds of agents as data.</summary>
public class AgentKindTests
{
    private const string House = "level 1\nsize 16 6 16\nlegend\n# = solid stone\nend\nbox # 0,0,0..15,0,15\nzone attic 8,1,8..15,3,15\nzone grave 1,1,1..2,2,2\n"
        + "marker gate 4,1,4 facing=w\nroute rounds 1,1,8:e 5,1,8:n wait=2,3\nobject coin 9,1,9 name=ring\n";

    /// <summary>A behaviour of the game's own: settings a file may change, and something only code can say.</summary>
    private sealed class Sulk : Behaviour
    {
        public double Hours { get; init; } = 3;
        public required Func<NpcBrain, bool> When { get; init; }
        public override double Score(NpcBrain brain) => When(brain) ? Priority : 0;
        public override void Update(NpcBrain brain, double dt) { }
    }

    private static (Simulation Sim, Level Level, Nerves Nerves) Make(string? json = null, string people = "")
    {
        var level = LevelReader.Read(House + people, new LevelReadOptions { NewWorld = m => new World(m, Defs()) });
        var sim = new Simulation(level.World);
        LevelEntities.Spawn(level);
        sim.EnableNpcs(3);
        var nerves = new Nerves(sim, new RulesKit(sim, 3));
        sim.Kinds.RegisterBehaviour("sulk", () => new Sulk { When = b => b.Agent.Cell.X > 3 });
        if (json != null) sim.Scenario.LoadJson(json);
        return (sim, level, nerves);
    }

    private const string Everything = """
        {
          "forces": [ { "name": "wind", "lifts": 2.5, "reach": 4, "speed": 0.75, "throws": 3, "noise": 0 } ],
          "nerves": [ { "name": "guest", "capacity": 50,
              "sources": [ { "cause": "panic", "who": "guests", "reaction": "faint", "perSecond": 0.125 }, { "cause": "cold", "level": -5, "perSecond": 1 }, { "cause": "hears", "shock": 2.5, "again": "7s" } ],
              "reactions": [ { "name": "faint", "from": 40, "until": 12.5, "tag": "gone" } ] } ],
          "kinds": [
            { "name": "guest", "tags": [ "guests", "paying" ], "nerves": "guest", "stats": { "fearfulness": 1.25, "wits": 3 }, "carrySlots": 2, "carryCapacity": 7.5, "actionPoints": 9 },
            { "name": "shade", "team": "shades",
              "body": { "walls": true, "floors": true, "floats": true, "things": true, "traceless": true, "maxLight": 90, "stoppedBy": [ "salt", "iron" ],
                "seen": [ { "inMirror": true }, { "by": "guests", "through": "ghosts", "within": 6.5, "minLight": 3, "strength": 0.5 } ],
                "tie": { "thing": "ring", "reach": 5, "restsIn": "grave", "restsWithoutIt": true, "raises": "at_rest" } },
              "senses": { "fovDegrees": 200, "viewRange": 9.5, "minLight": 2 }, "reactionSeconds": 0.25, "thinkInterval": 12,
              "behaviours": [ { "name": "apparition", "people": "guests", "far": 8 }, { "name": "drawn", "light": -1, "priority": 6 }, { "name": "idle", "post": "gate", "facing": "w" }, "haunt" ] },
            { "name": "porter", "team": "staff", "behaviours": [ { "name": "patrol", "useGait": "sneak", "loop": false }, { "name": "sulk", "hours": 5, "priority": 40 } ] }
          ]
        }
        """;

    [Fact]
    public void WhatAFileSaysIsWhatCodeWouldSay()
    {
        var (sim, _, nerves) = Make(Everything);
        Assert.Equal(new Force("wind") { Lifts = 2.5, Reach = 4, Speed = 750, Throws = 3000, Noise = 0 }, sim.Forces.Find("wind"));
        var guest = nerves.ProfileNamed("guest")!;
        Assert.Equal(50_000, guest.Capacity);
        Assert.Equal([new(NerveCause.Panic, 125) { Who = "guests", Reaction = "faint" }, new(NerveCause.Cold, 1000) { Level = -5 }, new(NerveCause.Hears) { Shock = 2500, Again = 7 }], guest.Sources);
        Assert.Equal([new("faint", 40_000, 12_500) { Tag = "gone" }], guest.Reactions);
        var shade = sim.Kinds.Find("shade")!;
        Assert.Equal("ring", shade.TiedTo);
        Assert.Equal([new SeenIf { InMirror = true }, new SeenIf { By = "guests", Through = "ghosts", Within = 6.5, MinLight = 3, Strength = 0.5 }], shade.Body!.Seen!);
        Assert.Equal(["salt", "iron"], shade.Body.StoppedBy);
        Assert.Equal(200 * Math.PI / 180, shade.Mind.Senses.FovRadians);
        var idle = (Idle)shade.Behaviours[2].Behaviour;
        Assert.Equal((new Int3(4, 1, 4), -Math.PI / 2), (idle.Post!.Value, idle.Facing!.Value));
        Assert.Equal(-1, ((Drawn)shade.Behaviours[1].Behaviour).Light);
        Assert.Equal((Gait.Sneak, false), (sim.Kinds.Find("porter")!.Behaviours[0].Behaviour.UseGait!.Value, ((Patrol)sim.Kinds.Find("porter")!.Behaviours[0].Behaviour).Loop));
        // Written and read again it is the same.
        string json = sim.Scenario.ToJson();
        var (again, _, _) = Make(json);
        Assert.Equal(json, again.Scenario.ToJson());
        foreach (string part in new[] { "\"fovDegrees\": 200", "\"speed\": 0.75", "\"facing\": \"w\"", "\"again\": \"7s\"", "\"hours\": 5", "\"thing\": \"ring\"" }) Assert.Contains(part, json);
    }

    private const string People = "object guest 3,1,3 name=ann facing=s fearfulness=0.5\nobject guest 4,1,3 name=bo\nobject shade 9,1,8\nobject shade 12,1,12 name=other tie=attic\nobject porter 1,1,8 route=@rounds post=@gate\nobject sign 1,1,1\n";

    [Fact]
    public void ALevelSaysWhoIsThere()
    {
        var (sim, level, nerves) = Make(Everything, People);
        Assert.Equal("sign", Assert.Single(sim.Kinds.Spawn(level)).Type);
        Assert.Equal(["ann", "bo", "shade", "other", "porter"], sim.Agents.Select(a => a.Name));
        var (ann, bo, shade, other, porter) = (sim.Agents[0], sim.Agents[1], sim.Agents[2], sim.Agents[3], sim.Agents[4]);
        Assert.Equal((0, 2, 7.5, 9, 0.0), (ann.Team, ann.CarrySlots, ann.CarryCapacity, ann.MaxActionPoints, ann.Facing));
        var stats = sim.KitOfFiles!.Stats;
        Assert.Equal((500, 1250, 3000), (stats.Get(RuleOwner.Of(ann), "fearfulness").Value, stats.Get(RuleOwner.Of(bo), "fearfulness").Value, stats.Get(RuleOwner.Of(ann), "wits").Value));
        Assert.True(sim.Scenario.HasTag(bo, "paying") && nerves.Has(bo) && !nerves.Has(shade));
        Assert.Equal((sim.Scenario.FindEntity("ring")!.Id, (string?)null), (shade.Body!.Tie!.Thing!.Value, shade.Body.Tie.Zone));
        Assert.Equal(((int?)null, "attic", "grave"), (other.Body!.Tie!.Thing, other.Body.Tie.Zone, other.Body.Tie.RestsIn));
        Assert.True(sim.Factions.TryFind("shades", out int shades) && shade.Team == shades && other.Team == shades);
        var brain = sim.Npcs!.BrainOf(porter)!;
        Assert.Equal([new Waypoint(new(1, 1, 8), 2, Facing.ToRadians(90)), new Waypoint(new(5, 1, 8), 3, Facing.ToRadians(0))], brain.Parameters.Waypoints!);
        Assert.Equal(new Int3(4, 1, 4), brain.Parameters.Post);
        // The thing it is tied to comes to the grave: at rest.
        sim.World.Entities.PlaceInCells(sim.Scenario.FindEntity("ring")!, new(1, 1, 1));
        for (int i = 0; i < 60; i++) sim.Step();
        Assert.True(shade.Gone);
        Assert.False(other.Gone);
    }

    [Fact]
    public void ASaveKeepsItsOwn_AndTheFileCountsForWhoComesLater()
    {
        var (sim, level, nerves) = Make(Everything, People);
        sim.Kinds.Spawn(level);
        for (int i = 0; i < 100; i++) sim.Step();
        nerves.Frighten(sim.Agents[0], 9000);
        byte[] file = ScenarioKit.Saved(sim.World);
        // The same rules, read before the file or after it: the same evening goes on.
        foreach (bool before in new[] { true, false })
        {
            var (other, _, _) = Make(before ? Everything : null);
            WorldSerializer.LoadInto(other.World, new MemoryStream(file));
            if (!before) other.Scenario.LoadJson(Everything);
            Assert.Equal(file, ScenarioKit.Saved(other.World));
            for (int i = 0; i < 200; i++) other.Step();
            var on = Make(Everything).Sim;
            WorldSerializer.LoadInto(on.World, new MemoryStream(file));
            for (int i = 0; i < 200; i++) on.Step();
            Assert.Equal(ScenarioKit.Saved(on.World), ScenarioKit.Saved(other.World));
        }
        // Another version of the file: who is there has the body it had, who comes now the new one.
        var (changed, _, _) = Make(Everything.Replace("\"maxLight\": 90", "\"maxLight\": 10"));
        WorldSerializer.LoadInto(changed.World, new MemoryStream(file));
        Assert.Equal(90, changed.Agents.First(a => a.Name == "shade").Body!.MaxLight);
        Assert.Equal(10, changed.Kinds.Spawn("shade", new(9, 1, 10))!.Body!.MaxLight);
    }

    [Theory]
    [InlineData("""{ "forces": [ { "name": "w", "lifts": -1 } ] }""", "forces[0] 'w'", "0 or more")]
    [InlineData("""{ "forces": [ { "name": "w", "speed": 0 } ] }""", "forces[0] 'w'", "carries at")]
    [InlineData("""{ "forces": [ { "name": "w" }, { "name": "w" } ] }""", "forces[1] 'w'", "already a force")]
    [InlineData("""{ "nerves": [ { "name": "n", "sources": [ { "cause": "boredom" } ] } ] }""", "nerves[0] 'n'.sources[0]", "unknown cause 'boredom'")]
    [InlineData("""{ "nerves": [ { "name": "n", "sources": [ { "cause": "near", "perSecond": 1 } ] } ] }""", "nerves[0] 'n'.sources[0]", "near what?")]
    [InlineData("""{ "nerves": [ { "name": "n", "sources": [ { "cause": "always", "perSecond": 0.0001 } ] } ] }""", "nerves[0] 'n'.sources[0]", "three decimals")]
    [InlineData("""{ "nerves": [ { "name": "n", "sources": [ { "cause": "panic", "reaction": "fait" } ] } ] }""", "nerves[0] 'n'.sources[0]", "unknown reaction 'fait'")]
    [InlineData("""{ "nerves": [ { "name": "n", "reactions": [ { "name": "r", "from": 5, "until": 6 } ] } ] }""", "nerves[0] 'n'.reactions[0]", "end where it begins")]
    [InlineData("""{ "kinds": [ { "name": "k", "nerves": "steel" } ] }""", "kinds[0] 'k'", "unknown nerves 'steel'")]
    [InlineData("""{ "kinds": [ { "name": "chest" } ] }""", "kinds[0] 'chest'", "type of thing")]
    [InlineData("""{ "kinds": [ { "name": "k", "colour": 1 } ] }""", "kinds[0] 'k'", "unknown entry 'colour'")]
    [InlineData("""{ "kinds": [ { "name": "k", "behaviours": [ "haunt" ] } ] }""", "kinds[0] 'k'", "'team' is missing")]
    [InlineData("""{ "kinds": [ { "name": "k", "team": "t", "behaviours": [ "hunt" ] } ] }""", "kinds[0] 'k'.behaviours[0]", "unknown behaviour 'hunt'")]
    [InlineData("""{ "kinds": [ { "name": "k", "team": "t", "behaviours": [ { "name": "stalk", "near": 9, "far": 3 } ] } ] }""", "kinds[0] 'k'.behaviours[0]", "'near' is more than 'far'")]
    [InlineData("""{ "kinds": [ { "name": "k", "team": "t", "behaviours": [ { "name": "stalk", "nearer": 9 } ] } ] }""", "kinds[0] 'k'.behaviours[0]", "unknown entry 'nearer'")]
    [InlineData("""{ "kinds": [ { "name": "k", "team": "t", "behaviours": [ { "name": "haunt", "radius": -1 } ] } ] }""", "kinds[0] 'k'.behaviours[0]", "'radius' must be 0 or more")]
    [InlineData("""{ "kinds": [ { "name": "k", "team": "t", "behaviours": [ { "name": "idle", "post": "door" } ] } ] }""", "kinds[0] 'k'.behaviours[0]", "unknown marker 'door'")]
    [InlineData("""{ "kinds": [ { "name": "k", "body": { "tie": { "zone": "cellar" } } } ] }""", "kinds[0] 'k'.body.tie", "unknown zone 'cellar'")]
    [InlineData("""{ "kinds": [ { "name": "k", "body": { "tie": { "reach": 3 } } } ] }""", "kinds[0] 'k'.body.tie", "either to a 'thing' or to a 'zone'")]
    [InlineData("""{ "kinds": [ { "name": "k", "body": { "seen": [ { "maxLight": 300 } ] } } ] }""", "kinds[0] 'k'.body.seen[0]", "0 to 255")]
    [InlineData("""{ "kinds": [ { "name": "k", "body": { "walls": 1 } } ] }""", "kinds[0] 'k'.body", "true or false")]
    [InlineData("""{ "kinds": [ { "name": "k", "tags": [ "team:3" ] } ] }""", "kinds[0] 'k'", "cannot be set")]
    [InlineData("""{ "kinds": [ { "name": "k", "stats": { "fear": 3 } } ] }""", "kinds[0] 'k'", "belongs to the nerves")]
    [InlineData("""{ "triggers": [ { "name": "t", "on": { "event": "x" }, "do": [ { "bring": "k", "to": "gate" } ] } ] }""", "triggers[0] 't'.do[0]", "unknown kind 'k'")]
    [InlineData("""{ "kinds": [ { "name": "k" } ], "triggers": [ { "name": "t", "on": { "event": "x" }, "do": [ { "bring": "k", "to": "door" } ] } ] }""", "triggers[0] 't'.do[0]", "unknown marker 'door'")]
    [InlineData("""{ "kinds": [ { "name": "k" } ], "triggers": [ { "name": "t", "on": { "event": "x" }, "do": [ { "bring": "k", "to": "gate", "tie": "ring" } ] } ] }""", "triggers[0] 't'.do[0]", "no body that could be tied")]
    [InlineData("""{ "watches": [ { "name": "w", "by": "x", "thing": "ring", "neverSeenCounts": 1 } ] }""", "watches[0] 'w'", "'neverSeenCounts' must be true or false")]
    public void MistakesHaveTheirPlace_AndNothingIsAdded(string json, string where, string message)
    {
        var (sim, _, nerves) = Make();
        var ex = Assert.Throws<ScenarioDataException>(() => sim.Scenario.LoadJson(json));
        Assert.Contains(ex.Errors, e => e.StartsWith(where + ":", StringComparison.Ordinal) && e.Contains(message));
        Assert.Empty(sim.Kinds.All);
        Assert.Empty(nerves.Profiles);
        Assert.Empty(sim.Forces.Registered);
    }

    [Fact]
    public void WhatAGameHasNotMadeIsAskedFor()
    {
        var sim = new Simulation(Floor());
        string Error(string json) => Assert.Throws<ScenarioDataException>(() => sim.Scenario.LoadJson(json)).Message;
        Assert.Contains("new Nerves", Error("""{ "nerves": [ { "name": "n" } ] }"""));
        Assert.Contains("EnableNpcs", Error("""{ "kinds": [ { "name": "k", "team": "t", "behaviours": [ "idle" ] } ] }"""));
        Assert.Contains("RulesKit", Error("""{ "kinds": [ { "name": "k", "stats": { "wits": 1 } } ] }"""));
    }

    [Theory]
    [InlineData("object guest 3,0,3\n", "nobody can stand there")]
    [InlineData("object guest 3,1,3 courage=3\n", "unknown setting 'courage'")]
    [InlineData("object guest 3,1,3 wits=high\n", "up to three decimals")]
    [InlineData("object guest 3,1,3 face=n\n", "drop face=")]
    [InlineData("object guest 3,1,3 tie=ring\n", "no body")]
    [InlineData("object shade 3,1,3 tie=crown\n", "tied to 'crown', which is not there")]
    [InlineData("object porter 3,1,3 route=@walk\n", "route= names a route")]
    public void MistakesInALevelNameTheObject(string line, string message)
    {
        // (A reference to nothing is found by the level reader itself.)
        if (line.Contains("@walk")) { Assert.Contains("@walk", Assert.Throws<LevelFormatException>(() => Make(Everything, line)).Message); return; }
        var (sim, level, _) = Make(Everything, line);
        var ex = Assert.Throws<InvalidOperationException>(() => sim.Kinds.Spawn(level));
        Assert.Contains(message, ex.Message);
        Assert.Contains("line ", ex.Message);
        Assert.Empty(sim.Agents);
    }

    [Fact]
    public void RulesBringSomebodyAndTakeThemAway()
    {
        const string rules = """
            , "triggers": [
              { "name": "come", "on": { "event": "come" }, "do": [ { "bring": "shade", "to": "gate", "name": "lodger", "tie": "attic" }, { "bring": "guest", "to": "gate" }, { "bring": "guest", "to": "gate", "name": "second" } ] },
              { "name": "seen", "on": { "tag": "paying", "becomes": true }, "do": [ { "raise": "arrived" } ] },
              { "name": "go", "on": { "event": "go" }, "do": [ { "takeAway": "guests" } ] } ] }
            """;
        string json = Everything.TrimEnd()[..^1] + rules;
        var (sim, _, nerves) = Make(json);
        Assert.Equal(sim.Scenario.ToJson(), Make(sim.Scenario.ToJson()).Sim.Scenario.ToJson());
        int arrived = 0;
        sim.Scenario.EventRaised += e => { if (e.Name == "arrived") arrived++; };
        sim.Scenario.Raise("come");
        sim.Step();
        Assert.Equal(["lodger", "guest", "second"], sim.Agents.Select(a => a.Name));
        var (lodger, guest, second) = (sim.Agents[0], sim.Agents[1], sim.Agents[2]);
        Assert.Equal((new Int3(4, 1, 4), "attic", -Math.PI / 2), (lodger.Cell, lodger.Body!.Tie!.Zone, lodger.Facing));
        Assert.NotEqual(guest.Cell, second.Cell); // one place each
        Assert.True(nerves.Has(second));
        for (int i = 0; i < 10; i++) sim.Step();
        Assert.Equal(2, arrived);
        // In a save as anybody else.
        var (other, _, _) = Make(json);
        WorldSerializer.LoadInto(other.World, new MemoryStream(ScenarioKit.Saved(sim.World)));
        foreach (var s in new[] { sim, other })
        {
            s.Scenario.Raise("go");
            for (int i = 0; i < 100; i++) s.Step();
            Assert.Equal("lodger", Assert.Single(s.Agents).Name);
        }
        Assert.Equal(ScenarioKit.Saved(sim.World), ScenarioKit.Saved(other.World));
        // What it would be tied to is not there: nobody comes.
        sim.World.Entities.Remove(sim.Scenario.FindEntity("ring")!);
        Assert.Null(sim.Kinds.Bring("shade", "gate"));
    }

    private const string Comers = """
        { "nerves": [ { "name": "guest", "reactions": [ { "name": "r", "from": 0, "until": -1, "tag": "nervous" }, { "name": "q", "from": 0, "until": -1, "tag": "quiet" } ] } ],
          "kinds": [ { "name": "guest", "team": "visitors", "tags": [ "guests", "paying" ], "nerves": "guest", "stats": { "wits": 2 }, "body": { "things": true }, "behaviours": [ "wander" ] } ],
          "triggers": [ { "name": "in", "on": { "event": "in" }, "do": [ { "bring": "guest", "to": "gate" } ] }, { "name": "out", "on": { "event": "out" }, "do": [ { "takeAway": "guests" } ] } ] }
        """;

    [Theory]
    [InlineData("comes", "spawn")]
    [InlineData("comes", "bring")]
    [InlineData("comes", "rule")]
    [InlineData("comes", "level")]
    [InlineData("nerves", "spawn")]
    [InlineData("nerves", "level")]
    [InlineData("tag", "spawn")]
    [InlineData("tag", "rule")]
    public void AListenerThatThrowsLeavesNobodyHalfMade(string when, string way)
    {
        var (sim, level, nerves) = Make(Comers, way == "level" ? "object guest 3,1,3 name=wren\nobject guest 6,1,6 name=osk\n" : "");
        int thrown = 0;
        bool coming = true;
        void Fail() { if (!coming) return; thrown++; throw new InvalidDataException("the game's own"); }
        if (when == "comes") sim.AgentSpawned += _ => Fail();
        if (when == "nerves") nerves.Reacts += (_, _, _) => Fail();
        if (when == "tag") sim.Scenario.EventRaised += e => { if (e.Kind == ScenarioEventKind.Tag && e.Name == "guests") Fail(); };
        var error = Record.Exception(() =>
        {
            if (way == "spawn") sim.Kinds.Spawn("guest", new(4, 1, 6));
            else if (way == "bring") sim.Kinds.Bring("guest", "gate");
            else if (way == "level") sim.Kinds.Spawn(level);
            else { sim.Scenario.Raise("in"); sim.Step(); }
        });
        Assert.NotNull(error);
        Assert.Contains("the game's own", error.ToString());
        Assert.True(thrown > 0);
        coming = false;
        Assert.Equal(way == "level" ? 2 : 1, sim.Agents.Count);
        foreach (var a in sim.Agents)
        {
            Assert.Equal(sim.Factions.Define("visitors"), a.Team);
            Assert.NotNull(sim.Npcs!.BrainOf(a));
            Assert.NotNull(a.Body);
            Assert.Equal(["r", "q"], nerves.ReactionsOf(a));
            foreach (string tag in new[] { "guests", "paying", "nervous", "quiet" }) Assert.True(sim.Scenario.HasTag(a, tag), tag);
        }
        Assert.Equal(sim.Agents.Count, sim.Scenario.TakeAway("guests"));
        Assert.Empty(sim.Agents);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TagsOfKindsInCodeAreThereAfterALoad(bool scenario)
    {
        Simulation New(bool asked)
        {
            var level = LevelReader.Read(House + "prefab open\nsize 3 3 2\nend prefab\nprefab shut\nsize 3 3 2\nwall brick 1,0,0..1,2,1 e\nend prefab\nroom niche 2,1,2 open=open shut=shut\n",
                new LevelReadOptions { NewWorld = m => new World(m, Defs()) });
            var s = new Simulation(level.World);
            LevelEntities.Spawn(level);
            s.Rooms.Define(level);
            s.Kinds.Define(new AgentKind("guest") { Tags = ["guests"] });
            if (asked) _ = s.Scenario;
            return s;
        }
        var sim = New(true);
        sim.Kinds.Spawn("guest", new(3, 1, 8), facing: Math.PI);
        Assert.NotEqual(Reason.None, sim.Rooms.ExchangeWhenPossible("niche", "shut", unseenBy: Viewers.Tagged("guests")));
        var other = New(scenario);
        WorldSerializer.LoadInto(other.World, new MemoryStream(ScenarioKit.Saved(sim.World)));
        foreach (var s in new[] { sim, other })
        {
            for (int i = 0; i < 30; i++) s.Step();
            Assert.Equal("open", s.Rooms.Current("niche")); // somebody looks
            Assert.True(s.Scenario.HasTag(s.Agents[0], "guests"));
        }
    }

    [Fact]
    public void WhatAGameMakesInCodeItDoesNotFindInItsFile()
    {
        static (Simulation Sim, Nerves Nerves) Game()
        {
            var (s, _, n) = Make();
            s.Forces.Register(new Force("storm") { Lifts = double.PositiveInfinity });
            s.Forces.Register(new Force("breeze"));
            n.Register(new NerveProfile("lonely") { Sources = [new(NerveCause.Alone, 5) { Within = double.PositiveInfinity }] });
            s.Kinds.Define(new AgentKind("keeper") { Tags = ["staff"], Nerves = "lonely" });
            return (s, n);
        }
        const string rules = """
            , "triggers": [ { "name": "t", "on": { "event": "x" }, "do": [ { "bring": "keeper", "to": "gate" }, { "force": "breeze", "lift": "ring" } ] } ] }
            """;
        var (sim, _) = Game();
        sim.Scenario.LoadJson(Everything.TrimEnd()[..^1] + rules);
        string json = sim.Scenario.ToJson();
        Assert.DoesNotContain("storm", json);
        var (again, nerves) = Game();
        again.Scenario.LoadJson(json);
        Assert.Equal(json, again.Scenario.ToJson());
        Assert.NotNull(again.Forces.Find("wind"));
        Assert.NotNull(nerves.ProfileNamed("guest"));
        Assert.Equal(4, again.Kinds.All.Count);
    }

    [Fact]
    public void WhoSavesBecauseSomebodyCameHasThemWhole()
    {
        var (sim, level, nerves) = Make(Everything, "object guest 3,1,3 name=wren\nobject guest 6,1,6 name=osk\n");
        var files = new List<byte[]>();
        void Keep() => sim.AtSavePoint(() => files.Add(ScenarioKit.Saved(sim.World)));
        sim.AgentSpawned += _ => Keep();
        sim.AgentLeft += _ => Keep();
        // Of a level, all; of a rule or a call, that one; and all who are taken away.
        sim.Kinds.Spawn(level);
        Same(2);
        sim.Kinds.Spawn("guest", new(8, 1, 3));
        Same(1);
        Assert.NotNull(sim.Kinds.Bring("porter", "gate"));
        Same(1);
        Assert.Equal(3, sim.Scenario.TakeAway("guests"));
        Same(3);

        void Same(int times)
        {
            byte[] now = ScenarioKit.Saved(sim.World);
            sim.Step(); // the save point comes before anything else of it
            Assert.Equal(times, files.Count);
            Assert.All(files, f => Assert.True(now.AsSpan().SequenceEqual(f), "saved half way"));
            var (other, _, _) = Make(Everything);
            WorldSerializer.LoadInto(other.World, new MemoryStream(files[0]));
            Assert.Equal(sim.Agents.Select(a => (a.Name, sim.Scenario.HasTag(a, "guests"))), other.Agents.Select(a => (a.Name, other.Scenario.HasTag(a, "guests"))));
            other.Step();
            Assert.Equal(ScenarioKit.Saved(sim.World), ScenarioKit.Saved(other.World));
            files.Clear();
        }
    }
}
