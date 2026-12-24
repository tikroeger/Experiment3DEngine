using Sim;
using Sim.Scenarios;

namespace Sim.Tests;

/// <summary>Levers, plates, doors, lamps and items wired together as data.</summary>
public class ScenarioEntityTests
{
    private const string Wiring = """
    {
      "counters": { "pulls": 0 },
      "flags": { "idol_gone": false },
      "triggers": [
        // A lever opens the vault door while it is on, and every pull flips the hall lamps.
        { "name": "lever_on", "on": { "entity": "lever", "state": "on", "becomes": true },
          "do": [ { "entity": "vault_door", "state": "locked", "to": false }, { "entity": "vault_door", "state": "open", "to": true } ] },
        { "name": "lever_off", "on": { "entity": "lever", "state": "on", "becomes": false },
          "do": [ { "entity": "vault_door", "state": "open", "to": false } ] },
        { "name": "lever_pulled", "on": { "entity": "lever", "used": "toggle" }, "if": "tagged('party')",
          "do": [ { "add": "pulls" }, { "entity": "lamp", "toggle": "on" } ] },
        // A pressure plate holds the side door open while somebody stands on it.
        { "name": "plate_down", "on": { "enter": "plate" }, "do": [ { "entity": "side_door", "state": "open", "to": true } ] },
        { "name": "plate_up", "on": { "leave": "plate" }, "if": "count(plate) == 0", "do": [ { "entity": "side_door", "state": "open", "to": false } ] },
        // Taking the idol is noticed; so is the vault door standing open.
        { "name": "idol_taken", "on": { "entity": "idol", "state": "placement", "becomes": "held" }, "once": true,
          "do": [ { "set": "idol_gone", "to": true }, { "raise": "alarm" }, { "entity": "vault_door", "state": "label", "to": "robbed" } ] },
        { "name": "door_seen_open", "on": { "entity": "vault_door", "state": "open", "becomes": true }, "do": [ { "raise": "door_open" } ] }
      ]
    }
    """;

    private static (Simulation Sim, Scenario Sc, Agent Thief, Dictionary<string, Entity> E, List<string> Events) Scene()
    {
        var sim = ScenarioKit.Flat();
        var world = sim.World;
        world.EntityDefs.Add(new EntityDef("idol") { Carriable = true, Weight = 1, Verbs = [new VerbDef(VerbNames.Take, 0.3, 1)] });
        sim.Zone("plate", new(10, 1, 4), new(10, 1, 4));
        var e = new Dictionary<string, Entity>
        {
            ["lever"] = world.Entities.SpawnOnFace("switch", new(4, 1, 4), Axis.X)!,
            ["vault_door"] = world.Entities.SpawnOnFace("door", new(8, 1, 8), Axis.X)!,
            ["side_door"] = world.Entities.SpawnOnFace("door", new(12, 1, 8), Axis.X)!,
            ["lamp1"] = world.Entities.SpawnOnFace("lamp", new(2, 1, 9), Axis.Z)!,
            ["lamp2"] = world.Entities.SpawnOnFace("lamp", new(6, 1, 9), Axis.Z)!,
            ["idol"] = world.Entities.Spawn("idol", new(20, 1, 20))!,
        };
        // Levels name the entities rules talk about; the lamps stay unnamed and answer to their type.
        foreach (var name in new[] { "lever", "vault_door", "side_door", "idol" }) e[name].Set(Scenario.EntityNameKey, name);
        e["vault_door"].Set(StateKeys.Locked, true);
        var thief = sim.Spawn("thief", new(4, 1, 4));
        var sc = sim.Scenario;
        sc.State.Tag(thief, "party");
        sc.LoadJson(Wiring);
        var events = new List<string>();
        sc.EventRaised += ev => { if (ev.Kind == ScenarioEventKind.Game) events.Add(ev.Name); };
        return (sim, sc, thief, e, events);
    }

    [Fact]
    public void ALeverOpensADoorAndSwitchesTheLamps()
    {
        var (sim, sc, thief, e, events) = Scene();
        Assert.True(e["lamp1"].IsOn && e["lamp2"].IsOn && !e["vault_door"].IsOpen && e["vault_door"].IsLocked);

        Assert.Equal(InteractResult.Done, sim.Interact(thief, e["lever"], VerbNames.Toggle));
        Assert.True(e["lever"].IsOn);
        Assert.True(e["vault_door"].IsOpen && !e["vault_door"].IsLocked);
        Assert.False(e["lamp1"].IsOn || e["lamp2"].IsOn);
        Assert.Equal(1, sc.State.Counter("pulls"));
        Assert.Equal(["door_open"], events);
        Assert.True(sc.Condition("entity_is('vault_door', 'open') and not entity_is(lamp, on) and entity_value(lever, on) == 1").Holds(sc));

        Assert.Equal(InteractResult.Done, sim.Interact(thief, e["lever"], VerbNames.Toggle));
        Assert.False(e["vault_door"].IsOpen);
        Assert.True(e["lamp1"].IsOn && e["lamp2"].IsOn);
        Assert.Equal(2, sc.State.Counter("pulls"));

        // Something else flipping the lever (a rule, a machine) moves the door but is not a pull.
        e["lever"].Set(StateKeys.On, true);
        Assert.True(e["vault_door"].IsOpen);
        Assert.Equal(2, sc.State.Counter("pulls"));
    }

    [Fact]
    public void APressurePlateHoldsADoorOpenWhileSomebodyStandsOnIt()
    {
        var (sim, _, thief, e, _) = Scene();
        var second = sim.Spawn("second", new(11, 1, 4));
        sim.Step();
        Assert.False(e["side_door"].IsOpen);
        sim.Teleport(thief, new(10, 1, 4));
        sim.Step();
        Assert.True(e["side_door"].IsOpen);
        sim.Teleport(second, new(10, 1, 4));
        sim.Teleport(thief, new(9, 1, 4));
        sim.Step();
        Assert.True(e["side_door"].IsOpen); // the second one still holds it down
        sim.Teleport(second, new(11, 1, 4));
        sim.Step();
        Assert.False(e["side_door"].IsOpen);
    }

    [Fact]
    public void TakingAnItemSetsOffRulesOnceAndRulesMaySetAnyStateValue()
    {
        var (sim, sc, thief, e, events) = Scene();
        sim.Teleport(thief, new(20, 1, 20));
        Assert.Equal(InteractResult.Done, sim.Interact(thief, e["idol"], VerbNames.Take));
        Assert.Equal(EntityPlacement.Held, e["idol"].Placement);
        Assert.True(sc.State.Flag("idol_gone"));
        Assert.Equal(["alarm"], events);
        Assert.Equal("robbed", e["vault_door"].Get("label").AsText);
    }

    [Fact]
    public void EntityRulesSurviveBeingWrittenBackAndASaveContinuesExactly()
    {
        var (straight, _, _, _, _) = Scene();
        string written = straight.Scenario.ToJson();
        var (first, _, _, _, _) = Scene();
        Assert.Equal(written, first.Scenario.ToJson());
        Assert.Contains("\"used\": \"toggle\"", written);
        Assert.Contains("\"becomes\": \"held\"", written);

        static void Play(Simulation sim, int from, int to)
        {
            for (int t = from; t < to; t++)
            {
                var thief = sim.Agents[0];
                var lever = sim.Scenario.FindEntity("lever")!;
                if (t % 50 == 10) { sim.Teleport(thief, new(4, 1, 4)); sim.Interact(thief, lever, VerbNames.Toggle); }
                if (t % 80 == 30) sim.Teleport(thief, new(10, 1, 4));
                if (t % 80 == 60) sim.Teleport(thief, new(14, 1, 14));
                sim.Step();
            }
        }
        Play(straight, 0, 500);
        Play(first, 0, 230);
        var resumed = ScenarioKit.Flat(populate: false);
        resumed.World.EntityDefs.Add(new EntityDef("idol") { Carriable = true, Weight = 1, Verbs = [new VerbDef(VerbNames.Take, 0.3, 1)] });
        resumed.Zone("plate", new(10, 1, 4), new(10, 1, 4));
        resumed.Scenario.LoadJson(Wiring);
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(ScenarioKit.Saved(first.World)));
        Play(resumed, 230, 500);
        Assert.Empty(resumed.Scenario.LoadMismatches);
        Assert.True(straight.Scenario.State.Counter("pulls") >= 9);
        Assert.Equal(ScenarioKit.Saved(straight.World), ScenarioKit.Saved(resumed.World));
    }
}

/// <summary>The example in DESIGN.md is read from the file and played, so it cannot rot.</summary>
public class ScenarioDesignExampleTests
{
    private static string Example()
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "DESIGN.md"))) dir = Path.GetDirectoryName(dir) ?? throw new FileNotFoundException("DESIGN.md");
        string text = File.ReadAllText(Path.Combine(dir, "DESIGN.md"));
        int section = text.IndexOf(". Scenario logic: state, clock", StringComparison.Ordinal);
        Assert.True(section > 0);
        int start = text.IndexOf("```json", section, StringComparison.Ordinal) + "```json".Length;
        return text[start..text.IndexOf("```", start, StringComparison.Ordinal)];
    }

    [Fact]
    public void TheExampleInTheDesignDocumentLoadsAndPlays()
    {
        var sim = ScenarioKit.Flat();
        var w = sim.World;
        w.EntityDefs.Add(new EntityDef("idol") { Carriable = true, Weight = 1, Verbs = [new VerbDef(VerbNames.Take, 0.3, 1)] });
        sim.Zone("pit", new(14, 1, 14), new(15, 1, 15));
        sim.Zone("corridor", new(8, 1, 2), new(8, 1, 3));
        var lever = w.Entities.SpawnOnFace("switch", new(4, 1, 4), Axis.X)!;
        var gate = w.Entities.SpawnOnFace("door", new(6, 1, 4), Axis.X)!;
        var idol = w.Entities.Spawn("idol", new(20, 1, 20))!;
        lever.Set("name", "gate_lever");
        gate.Set("name", "gate");
        idol.Set("name", "idol");
        var raider = sim.Spawn("raider", new(4, 1, 4));
        var sc = sim.Scenario;
        sc.State.Tag(raider, "party");
        sc.LoadJson(Example());
        sim.Step();
        Assert.Equal("way_in", sc.Objectives.CurrentStage!.Name);

        Assert.Equal(InteractResult.Done, sim.Interact(raider, lever, VerbNames.Toggle));
        Assert.True(gate.IsOpen && sc.State.Flag("gate_open"));
        Assert.Equal("way_out", sc.Objectives.CurrentStage!.Name);
        sim.Run(20.1);
        Assert.False(gate.IsOpen || lever.IsOn || sc.State.Flag("gate_open"));

        sim.Teleport(raider, new(8, 1, 2));
        sim.Step();
        Assert.Equal(1, sc.State.Counter("alert"));
        sim.Run(31); // 23:00 plus 31 minutes at a minute a second
        Assert.Equal(1, sc.State.Counter("bells"));

        sim.Teleport(raider, new(20, 1, 20));
        Assert.Equal(InteractResult.Done, sim.Interact(raider, idol, VerbNames.Take));
        Assert.Equal((ScenarioOutcome.Won, "all stages complete"), (sc.Outcome, sc.OutcomeReason));
        Assert.Equal(ObjectiveState.Active, sc.Objectives["flood_pit"].State);
        Assert.Equal(sc.ToJson(), Reloaded(sc.ToJson()));

        string Reloaded(string json)
        {
            var again = ScenarioKit.Flat();
            again.Zone("pit", new(14, 1, 14), new(15, 1, 15));
            again.Zone("corridor", new(8, 1, 2), new(8, 1, 3));
            again.Scenario.LoadJson(json);
            return again.Scenario.ToJson();
        }
    }
}
