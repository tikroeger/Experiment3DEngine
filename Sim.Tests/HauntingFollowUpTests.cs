using Sim.Ai;
using Sim.Levels;
using Sim.Rules;
using Sim.Scenarios;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>Kinds, rooms and routes of a haunted house where something is not as usual: a route that comes back, a listener that throws, rules after a load.</summary>
public class HauntingFollowUpTests
{
    private const string House = "level 1\nsize 16 6 16\nlegend\n# = solid stone\nend\nbox # 0,0,0..15,0,15\n"
        + "prefab open\nsize 4 3 2\nmarker mid 1,0,1\nzone far 3,0,0..3,1,1\nend prefab\nprefab shut\nsize 4 3 2\nwall brick 1,0,0..1,2,1 e\nmarker mid 3,0,0\nend prefab\n"
        + "room niche 2,1,2 open=open shut=shut\nmarker gate 4,1,6 facing=w\nroute rounds 1,1,8 5,1,8\n"
        + "route back 5,1,12 6,1,12 5,1,12 7,1,12\nroute closed 5,1,10 6,1,10 7,1,10 5,1,10 loop=true\nroute ends 5,1,10 6,1,10 7,1,10 5,1,10\nobject coin 12,1,9 name=token\n";

    private static (Simulation Sim, Level Level, Nerves Nerves) Make(string? json = null, string more = "", Func<string, string?>? prefabs = null)
    {
        var level = LevelReader.Read(House + more, new LevelReadOptions { NewWorld = m => new World(m, Defs()), Prefabs = prefabs });
        var sim = new Simulation(level.World);
        LevelEntities.Spawn(level);
        sim.Rooms.Define(level);
        sim.EnableNpcs(3);
        var nerves = new Nerves(sim, new RulesKit(sim, 3));
        if (json != null) sim.Scenario.LoadJson(json);
        return (sim, level, nerves);
    }

    [Theory]
    [InlineData("back", new[] { 5, 6, 5, 7, 7, 7 })]
    [InlineData("closed", new[] { 5, 6, 7, 5, 6, 7, 5, 6 })]
    [InlineData("ends", new[] { 5, 6, 7, 5, 5, 5 })]
    public void AThingGoesAlongARouteThatComesBack(string route, int[] expected)
    {
        var (sim, _, _) = Make();
        Assert.False(ScenarioKit.Saved(sim.World).AsSpan().IndexOf("scenario-ways"u8) >= 0);
        foreach (int x in expected)
        {
            // Every step in the game as it is and in one that was loaded just before; and in one saved while it was told of the step.
            byte[]? told = null;
            void Keep(Entity _) => told = ScenarioKit.Saved(sim.World);
            byte[] before = ScenarioKit.Saved(sim.World);
            sim.World.Entities.Moved += Keep;
            sim.Scenario.MoveEntityAlong("token", route);
            sim.World.Entities.Moved -= Keep;
            Assert.Equal(x, sim.Scenario.FindEntity("token")!.Cell.X);
            byte[] after = ScenarioKit.Saved(sim.World);
            if (told != null) Assert.Equal(after, told);
            var (other, _, _) = Make();
            _ = other.Scenario;
            WorldSerializer.LoadInto(other.World, new MemoryStream(before));
            other.Scenario.MoveEntityAlong("token", route);
            Assert.Equal(after, ScenarioKit.Saved(other.World));
        }
    }

    [Fact]
    public void WhatIsTakenOffItsWayBeginsAtTheFirstPointThere()
    {
        var (sim, _, _) = Make();
        var token = sim.Scenario.FindEntity("token")!;
        for (int i = 0; i < 3; i++) sim.Scenario.MoveEntityAlong("token", "back");
        Assert.True(BlockDamage.Try(sim.World, "scenario-ways") > 0);
        token = sim.Scenario.FindEntity("token")!;
        Assert.True(sim.World.Entities.PlaceInCells(token, new(9, 1, 9), 0));
        Assert.True(sim.World.Entities.PlaceInCells(token, new(5, 1, 12), 0));
        Assert.False(ScenarioKit.Saved(sim.World).AsSpan().IndexOf("scenario-ways"u8) >= 0);
        sim.Scenario.MoveEntityAlong("token", "back");
        Assert.Equal(6, token.Cell.X);
        // Where there is no room it stays, and still knows which time it is.
        sim.Scenario.MoveEntityAlong("token", "back");
        sim.World.SetSolid(new(7, 1, 12), sim.World.Materials.Id("stone"));
        Assert.False(sim.Scenario.MoveEntityAlong("token", "back"));
        sim.World.SetSolid(new(7, 1, 12), MaterialTable.Air);
        Assert.True(sim.Scenario.MoveEntityAlong("token", "back"));
        Assert.Equal(7, token.Cell.X);
    }

    private const string Guests = """
        { "nerves": [ { "name": "guest", "reactions": [ { "name": "r", "from": 0, "until": -1, "tag": "nervous" } ] } ],
          "kinds": [ { "name": "guest", "tags": [ "guests" ], "nerves": "guest" } ],
          "triggers": [ { "name": "out", "on": { "event": "out" }, "do": [ { "takeAway": "guests" } ] } ] }
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AllAreTakenAwayAlsoIfAListenerThrows(bool rule)
    {
        var (sim, _, _) = Make();
        int told = 0;
        sim.AgentLeft += _ => { if (told++ < 2) throw new InvalidDataException("the game's own"); };
        // Nerves made later hear of it after the game.
        var nerves = new Nerves(sim, sim.KitOfFiles!, "second");
        sim.NervesOfFiles = nerves;
        sim.Scenario.LoadJson(Guests);
        for (int i = 0; i < 4; i++) sim.Kinds.Spawn("guest", new(4 + i, 1, 6));
        var guests = sim.Agents.ToArray();
        var error = Record.Exception(() =>
        {
            if (!rule) sim.Scenario.TakeAway("guests");
            else { sim.Scenario.Raise("out"); sim.Step(); }
        });
        Assert.Contains("the game's own", error!.ToString());
        Assert.Equal(4, told);
        Assert.Empty(sim.Agents);
        Assert.All(guests, g => Assert.False(nerves.Has(g)));
    }

    [Fact]
    public void RulesThatNameAMarkerOfARoomAreReadAfterALoadAsBefore()
    {
        const string rules = """{ "kinds": [ { "name": "k", "team": "t", "behaviours": [ { "name": "idle", "post": "niche.PLACE" } ] } ] }""";
        string json = rules.Replace("PLACE", "mid");
        var (sim, _, _) = Make(json);
        Assert.Equal(Reason.None, sim.Rooms.Exchange("niche", "shut"));
        var (other, _, _) = Make();
        WorldSerializer.LoadInto(other.World, new MemoryStream(ScenarioKit.Saved(sim.World)));
        other.Scenario.LoadJson(json);
        Assert.Equal(new Int3(3, 1, 3), ((Idle)sim.Kinds.Find("k")!.Behaviours[0].Behaviour).Post);
        Assert.Equal(new Int3(3, 1, 3), ((Idle)other.Kinds.Find("k")!.Behaviours[0].Behaviour).Post);
        var (third, _, _) = Make();
        WorldSerializer.LoadInto(third.World, new MemoryStream(ScenarioKit.Saved(sim.World)));
        Assert.Contains("unknown marker 'niche.nowhere'", Assert.Throws<ScenarioDataException>(() => third.Scenario.LoadJson(rules.Replace("PLACE", "nowhere"))).Message);
    }

    [Fact]
    public void ARoomInAPrefabFileIsRefused()
    {
        const string wing = "level 1\nsize 4 3 2\nprefab p\nsize 2 2 2\nend prefab\nroom inner 0,0,0 one=p two=p\n";
        LevelReader.Read(wing); // as a level of its own
        var error = Assert.Throws<LevelFormatException>(() => Make(null, "stamp wing 8,1,8\n", name => name == "wing" ? wing : null));
        Assert.Contains("'room' belongs to a level", error.Message);
        Assert.Contains("wing.level", error.Message);
    }

    [Theory]
    [InlineData("route=xrounds", "route= names a route, as @rounds")]
    [InlineData("route=rounds", "route= names a route, as @rounds")]
    [InlineData("post=xgate", "post= names a marker, as @gate")]
    public void ARouteOrPostWithoutItsSignIsRefused(string setting, string message)
    {
        const string rules = """{ "kinds": [ { "name": "porter", "team": "t", "behaviours": [ "patrol" ] } ] }""";
        var (sim, level, _) = Make(rules, $"object porter 1,1,8 {setting}\n");
        Assert.Contains(message, Assert.Throws<InvalidOperationException>(() => sim.Kinds.Spawn(level)).Message);
        Assert.Empty(sim.Agents);
    }

    [Fact]
    public void WhatIsCalledOffIsARoomNotAVariant()
    {
        static string On(string room) => $$"""{ "triggers": [ { "name": "t", "on": { "event": "x" }, "do": [ { "room": "{{room}}", "callOff": true } ] } ] }""";
        Make(On("niche"));
        Assert.Contains("'niche.shut' is a variant", Assert.Throws<ScenarioDataException>(() => Make(On("niche.shut"))).Message);
        Assert.Contains("unknown room 'niche.nix'", Assert.Throws<ScenarioDataException>(() => Make(On("niche.nix"))).Message);
    }

    [Theory]
    [InlineData("haunt")]
    [InlineData("drawn")]
    [InlineData("wander")]
    public void ARadiusMayBeAsLargeAsANumberCanBe(string behaviour)
    {
        string light = behaviour == "drawn" ? ", \"light\": 1, \"whom\": \"guests\", \"people\": 1" : "";
        var (sim, _, _) = Make($$"""{ "kinds": [ { "name": "k", "team": "t", "body": { "floats": true }, "behaviours": [ { "name": "{{behaviour}}", "radius": 2147483647{{light}}, "priority": 90 } ] } ] }""");
        sim.Kinds.Spawn("k", new(4, 1, 4));
        for (int i = 0; i < 400; i++) sim.Step();
        Assert.Single(sim.Agents);
    }
}
