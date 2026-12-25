using Sim;
using Sim.Levels;
using Sim.Scenarios;

namespace Sim.Tests;

/// <summary>Traps written in level files and in scenarios.</summary>
public class TrapLevelTests
{
    /// <summary>A small level with one of everything: a corridor with darts, a boulder over it, a gate held by a plate, an idol, blades in a rhythm.</summary>
    internal const string Temple = """
        level 1
        name "The small temple"
        size 24 8 12
        legend
          # = solid stone
        end
        box # 0,0,0..23,0,11
        marker shaft 3,5,2 facing=e
        zone hall 14,1,1..17,1,2
        zone pit 20,1,6

        object plate 8,1,2 name=p1
        object plate 8,1,3 name=p1
        object wire 12,1,2
        object boulder 1,1,2 name=ball held=true
        object door 12,1,8 face=w name=gate
        object plate 10,1,8 name=p2
        object pedestal 20,1,8 name=stand holds=idol
        object spikes 15,1,1 name=blades

        trap darts when=p1 delay=0.2s reset=2s hidden=true notice=2 data.find=12 // from both walls
          shoot dart 8,1,6;8,2,6 dir=n speed=18
          wait 0.5s
          noise 8,1,6 loudness=10
        end

        trap ball when=wire once=true area=2,1,2..14,1,2 avoid=never
          roll ball dir=e speed=3
          drop stone @shaft
        end

        trap gate when=p2 avoid=0
          set gate open=true
        back
          set gate open=false
        end

        trap blades every=3s phase=1s
          set blades out=true
          strike @hall strength=400 for=1s
          wait 1s
          set blades out=false
        end

        trap curse when=!stand once=true
          trap darts setoff
          gas smoke @pit amount=200
        end
        """;

    private static LevelReadOptions Options => new() { Materials = MaterialTables.CreateFlammable(), NewWorld = m => new World(m, TrapTests.Defs()) };

    private static (Level Level, Simulation Sim) Set(string text)
    {
        var level = LevelReader.Read(text, Options);
        Assert.Empty(LevelEntities.Spawn(level));
        var sim = new Simulation(level.World);
        LevelTraps.Set(level, sim);
        return (level, sim);
    }

    private static void Run(Simulation sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    [Fact]
    public void A_level_brings_its_traps_and_they_play()
    {
        var (level, sim) = Set(Temple);
        Assert.Equal(new[] { "darts", "ball", "gate", "blades", "curse" }, level.Traps.Select(t => t.Name));
        Assert.Equal("12", sim.Traps.Find("darts")!.Def.Data["find"]);
        var a = sim.Spawn("a", new(4, 1, 8));
        var gate = sim.Entities.All.Single(e => e.Get("name").AsText == "gate");
        sim.OrderMove(a, new(10, 1, 8));
        Run(sim, 200);
        Assert.True(gate.IsOpen);
        sim.OrderMove(a, new(4, 1, 8)); // (through the gate they would open it themselves)
        Run(sim, 300);
        Assert.False(gate.IsOpen);
        var stand = sim.Entities.All.Single(e => e.Def.Name == "pedestal");
        sim.Entities.Unplace(sim.Entities.ContentsOf(stand)[0]);
        Run(sim, 2);
        Assert.Equal((1, a), (sim.Traps.Find("darts")!.Fired, sim.Traps.Find("darts")!.LastBy ?? a));
        sim.OrderMove(a, new(12, 1, 2)); // sent right onto it
        Run(sim, 400);
        Assert.Equal(1, sim.Traps.Find("ball")!.Fired);
        Assert.True(sim.Traps.Find("blades")!.Fired > 3);
        Assert.Throws<InvalidOperationException>(() => LevelTraps.Set(level, sim));
    }

    [Fact]
    public void Written_and_read_again_it_is_the_same()
    {
        var level = LevelReader.Read(Temple, Options);
        string text = LevelWriter.Write(level);
        var again = LevelReader.Read(text, Options);
        Assert.Equal(text, LevelWriter.Write(again));
        Assert.Equal(level.Traps.Select(t => t.ToString()), again.Traps.Select(t => t.ToString()));
    }

    [Fact]
    public void A_prefab_takes_its_traps_along_turned_and_with_names_of_their_own()
    {
        const string text = """
            level 1
            size 30 4 30
            legend
              # = solid stone
            end
            box # 0,0,0..29,0,29
            object door 25,1,25 face=w name=gate
            prefab cell
            size 6 3 4
            object plate 1,1,1
            object boulder 5,1,1 name=ball
            marker post 0,1,0
            trap t when=plate area=1,1,1..3,1,1 data.where=@post
              shoot dart 1,1,3 dir=n
              shoot dart 1,1,3 to=1,1,0
              break 4,1,2 side=e
              roll ball dir=w
              set gate open=true
              trap t disarm
            end
            end prefab
            stamp cell 2,0,2 as=one
            stamp cell 10,0,2 as=two rot=90
            """;
        var (level, sim) = Set(text);
        Assert.Equal(new[] { "one.t", "two.t" }, level.Traps.Select(t => t.Name));
        Assert.Equal("""
            trap two.t when=two.plate area=12,1,3..12,1,5 data.where=@two.post
              shoot dart 10,1,3 dir=e speed=20
              shoot dart 10,1,3 to=13,1,3 speed=20
              break 11,1,6 side=s
              roll two.ball dir=n speed=1
              set gate open=true
              trap two.t disarm
            end

            """, level.Traps[1].ToString());
        var a = sim.Spawn("a", new(3, 1, 5));
        Run(sim, 2);
        sim.OrderMove(a, new(3, 1, 3));
        Run(sim, 100);
        Assert.Equal((1, 0), (sim.Traps.Find("one.t")!.Fired, sim.Traps.Find("two.t")!.Fired));
        Assert.Throws<LevelFormatException>(() => LevelReader.Read(text + "\nstamp cell 20,0,2 as=one", Options));
    }

    [Theory]
    [InlineData("trap t when=plaet\nend", 4, 1, "speaks of 'plaet'")]
    [InlineData("trap t when=plate delay=soon\nend", 4, 19, "length of time")]
    [InlineData("trap t\n  shoot lance 1,1,1 dir=n\nend", 5, 9, "no entity type 'lance'")]
    [InlineData("trap t\n  strike 1,1,99 strength=5\nend", 5, 10, "outside the level")]
    [InlineData("trap t\n  strike @hall strength=5\nend", 5, 10, "no marker or zone named 'hall'")]
    [InlineData("trap t\n  pour smoke 1,1,1 amount=5\nend", 5, 8, "is a gas")]
    [InlineData("trap t\n  strike 1,1,1 strength=5 // hurts", 4, 1, "never closed")]
    [InlineData("trap t\nobject plate 1,1,1", 5, 1, "is its 'end' missing?")]
    [InlineData("trap t\nend\ntrap t\nend", 6, 6, "already exists")]
    [InlineData("trap t\n  trap u setoff\nend", 4, 1, "speaks of trap 'u'")]
    [InlineData("trap t\nback\n  wait 1s\nend", 4, 1, "needs 'when='")]
    [InlineData("trap t data.a=@nowhere\nend", 4, 1, "refers to nothing")]
    [InlineData("trap", 4, 5, "expected 'trap <name>")]
    public void Mistakes_are_named_with_line_and_column(string text, int line, int column, string problem)
    {
        var e = Assert.Throws<LevelFormatException>(() => LevelReader.Read("level 1\nsize 8 4 8\nobject plate 3,1,3\n" + text, Options));
        Assert.Contains(problem, e.Problem);
        Assert.Equal((line, column), (e.Line, e.Column));
    }

    // ---- scenarios ----

    private const string Rules = """
        {
          "counters": { "shots": 0 },
          "timers": [ { "name": "late", "after": "2s", "start": true } ],
          "traps": [
            { "name": "darts", "when": ["p1", "!lever:on"], "need": "all", "delay": 0.5, "hidden": true, "known": [3], "area": ["8,1,3..8,1,4", "9,1,3"],
              "data": { "find": 12 }, "do": ["shoot dart 8,1,6 dir=n speed=18"], "back": ["wait 1s"] },
            { "name": "gas", "avoid": "never", "once": true, "do": ["gas smoke 2,1,9 amount=100"] }
          ],
          "triggers": [
            { "name": "count", "on": { "trap": "darts", "becomes": "setoff" }, "do": [ { "add": "shots" }, { "trap": "gas", "order": "disarm" } ] },
            { "name": "any", "on": { "trap": "*" }, "if": "trap_is(gas, disarmed) and shots >= 1", "do": [ { "raise": "seen" } ] },
            { "name": "late", "on": { "timer": "late" }, "do": [ { "trap": "darts", "order": "setoff" }, { "trap": "darts", "order": "mark" } ] }
          ]
        }
        """;

    private static (Simulation, Scenario) Game()
    {
        var sim = new Simulation(TrapTests.Room());
        return (sim, new Scenario(sim));
    }

    [Fact]
    public void A_scenario_defines_traps_sets_them_off_and_hears_of_them()
    {
        var (sim, scenario) = Game();
        scenario.LoadJson(Rules);
        var seen = new List<string>();
        scenario.EventRaised += e => { if (e.Kind is ScenarioEventKind.Trap or ScenarioEventKind.Game) seen.Add($"{e.Name} {e.Text}"); };
        Run(sim, 200);
        Assert.Equal(1, scenario.State.Counter("shots"));
        Assert.Equal(TrapState.Disarmed, sim.Traps.Find("gas")!.State);
        Assert.Contains("seen ", seen);
        Assert.Equal("darts setoff", seen[0]);
        // Written and read again it is the same.
        string json = scenario.ToJson();
        var (_, other) = Game();
        other.LoadJson(json);
        Assert.Equal(json, other.ToJson());
        Assert.Contains("\"need\": \"all\"", json);
    }

    [Fact]
    public void A_save_holds_the_traps_whether_the_rules_come_before_or_after_the_load()
    {
        var (sim, scenario) = Game();
        scenario.LoadJson(Rules);
        Run(sim, 130);
        Assert.Equal(1, sim.Traps.Find("darts")!.Fired);
        var bytes = FlightTests.Bytes(sim.World);
        foreach (bool before in new[] { true, false })
        {
            var (again, rules) = Game();
            if (before) rules.LoadJson(Rules);
            WorldSerializer.LoadInto(again.World, new MemoryStream(bytes));
            if (!before) rules.LoadJson(Rules);
            Assert.Equal(1, again.Traps.Find("darts")!.Fired);
            Run(again, 100);
            Assert.Equal(1, rules.State.Counter("shots"));
            Assert.Empty(rules.LoadMismatches);
        }
        // A save that knows nothing of them yet gets them as they are at the start.
        var (old, _) = Game();
        var (later, late) = Game();
        late.LoadJson(Rules);
        WorldSerializer.LoadInto(later.World, new MemoryStream(FlightTests.Bytes(old.World)));
        Assert.Equal(TrapState.Ready, later.Traps.Find("darts")!.State);
    }

    [Theory]
    [InlineData("""{ "traps": [ { "name": "a", "delay": "soon" } ] }""", "traps[0] 'a': expected a length of time")]
    [InlineData("""{ "traps": [ { "name": "a", "do": ["shoot lance 1,1,1 dir=n"] } ] }""", "traps[0] 'a'.do[0]: column 7: there is no entity type 'lance'")]
    [InlineData("""{ "traps": [ { "name": "a" }, { "name": "a" } ] }""", "already a trap named 'a'")]
    [InlineData("""{ "traps": [ { "when": "p" } ] }""", "'name' is missing")]
    [InlineData("""{ "traps": [ { "name": "a", "when": 3, "wen": true } ] }""", "unknown trap setting 'wen'")]
    [InlineData("""{ "triggers": [ { "name": "t", "on": { "trap": "b" }, "do": [] } ] }""", "unknown trap 'b'")]
    [InlineData("""{ "traps": [ { "name": "b" } ], "triggers": [ { "name": "t", "on": { "trap": "b", "becomes": "wet" }, "do": [] } ] }""", "'becomes' of a trap is one of setoff")]
    [InlineData("""{ "traps": [ { "name": "b" } ], "triggers": [ { "name": "t", "on": { "day": "start" }, "do": [ { "trap": "b", "order": "sing" } ] } ] }""", "cannot be told to 'sing'")]
    [InlineData("""{ "traps": [ { "name": "b" } ], "triggers": [ { "name": "t", "on": { "day": "start" }, "if": "trap_is(b, wet)", "do": [] } ] }""", "never 'wet'")]
    public void Mistakes_in_a_scenario_are_named_and_nothing_is_added(string json, string problem)
    {
        var (sim, scenario) = Game();
        var e = Assert.Throws<ScenarioDataException>(() => scenario.LoadJson(json));
        Assert.Contains(e.Errors, x => x.Contains(problem));
        Assert.Equal(0, sim.Traps.Count);
    }
}
