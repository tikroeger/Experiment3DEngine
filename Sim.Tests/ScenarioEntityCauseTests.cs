using Sim;
using Sim.Scenarios;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>
/// Entity events are told when a whole change is made, which can be after the rule that made it
/// has ended. The scenario still knows who set it off, and what it may set off in turn is limited.
/// </summary>
public class ScenarioEntityCauseTests
{
    private static Entity Named(Simulation sim, string type, Int3 cell, string name)
    {
        var e = sim.Entities.Spawn(type, cell)!;
        e.Set(Scenario.EntityNameKey, name);
        return e;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoRulesThatSetEachOtherOffThroughEntitiesEnd(bool inStep)
    {
        var sim = NewSim(Walled());
        var a = Named(sim, "stove", new(5, 1, 6), "a");
        Named(sim, "stove", new(5, 1, 9), "b");
        var sc = sim.Scenario;
        sc.LoadJson("""
            { "triggers": [
              { "name": "x", "on": { "entity": "a", "state": "on" }, "do": [ { "entity": "b", "toggle": "on" } ] },
              { "name": "y", "on": { "entity": "b", "state": "on" }, "do": [ { "entity": "a", "toggle": "on" } ] } ] }
            """);
        int told = 0;
        // (An exception would not end it: all events are told, also after one.)
        sim.Entities.StateChanged += (_, _) => { if (++told == 20_000) sc.Triggers.Find("x")!.Enabled = false; };
        if (inStep)
        {
            bool done = false;
            sim.AddSystem("set", StepPhase.BeforeAgents, 0, _ =>
            {
                if (done) return;
                done = true;
                a.Set(StateKeys.On, true);
            });
            sim.Step();
        }
        else a.Set(StateKeys.On, true);
        Assert.InRange(told, sc.MaxEventsPerStep - 100, sc.MaxEventsPerStep + 100);
        Assert.True(sc.Overflows > 0);
    }

    [Fact]
    public void WhatARuleChangesNamesTheAgentWhoSetItOff()
    {
        var sim = NewSim(Walled());
        var door = Door(sim.World);
        door.Set(Scenario.EntityNameKey, "door");
        var lever = Named(sim, "stove", new(5, 1, 6), "lever");
        sim.Spawn("bystander", new(5, 1, 5));
        var a = sim.Spawn("a", new(5, 1, 7));
        var sc = sim.Scenario;
        sc.LoadJson("""{ "triggers": [ { "name": "t", "on": { "event": "pulled" }, "do": [ { "entity": "door", "state": "open", "to": true } ] } ] }""");
        // The game raises its event while a change is being told: what the rule does is told after the rule has ended.
        sim.Entities.StateChanged += (e, _) => { if (e == lever) sc.Raise("pulled", a); };
        var told = new List<string>();
        sc.EventRaised += e => { if (e.Kind == ScenarioEventKind.Entity) told.Add($"{e.Name} {e.Agent}"); };
        lever.Set(StateKeys.On, true);
        Assert.True(door.IsOpen);
        Assert.Contains($"door.open {a.Id}", told);
    }

    [Fact]
    public void ASaveBeforeTheRulesHaveHeardOfAChangeStillSetsThemOff()
    {
        const string rules = """{ "triggers": [ { "name": "t", "on": { "entity": "lever", "state": "on" }, "do": [ { "entity": "door", "state": "open", "to": true } ] } ] }""";
        var sim = NewSim(Walled());
        byte[]? file = null;
        sim.Entities.StateChanged += (e, _) => // before the scenario listens
        {
            if (e.Def.Name != "stove" || !e.IsOn) return;
            using var ms = new MemoryStream();
            WorldSerializer.Save(sim.World, ms);
            file = ms.ToArray();
        };
        var door = Door(sim.World);
        door.Set(Scenario.EntityNameKey, "door");
        var lever = Named(sim, "stove", new(5, 1, 6), "lever");
        sim.Scenario.LoadJson(rules);
        lever.Set(StateKeys.On, true);
        Assert.True(door.IsOpen);

        var loaded = new World(MaterialTable.CreateDefault(), Defs());
        var again = NewSim(loaded);
        again.Scenario.LoadJson(rules);
        WorldSerializer.LoadInto(loaded, new MemoryStream(file!));
        Assert.False(loaded.Entities.Get(door.Id)!.IsOpen);
        again.Step();
        Assert.True(loaded.Entities.Get(door.Id)!.IsOpen);
    }
}
