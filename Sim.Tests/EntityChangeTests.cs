using Sim;
using Sim.Ai;
using Sim.Scenarios;
using static Sim.Tests.EntityTestWorld;
using static Sim.Tests.AgentLeavingTests;

namespace Sim.Tests;

/// <summary>News about entities says whose doing it was, or that it was nobody's (EntityStore.Changed).</summary>
public class EntityChangeTests
{
    private static void Run(Simulation sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    /// <summary>"door open by a" for everything told.</summary>
    private static List<string> Log(Simulation sim)
    {
        var log = new List<string>();
        sim.Entities.Changed += c => log.Add($"{c.Entity.Def.Name} {(c.Kind == EntityChangeKind.State ? c.Key : c.Kind.ToString().ToLowerInvariant())} by {c.By?.Name ?? "nobody"}");
        return log;
    }

    /// <summary>In any order: whether what a handler changes is told before or after the rest of the news it answers to is not the point here.</summary>
    private static void AssertSame(IEnumerable<string> expected, IEnumerable<string> told) =>
        Assert.Equal(expected.Order(StringComparer.Ordinal), told.Order(StringComparer.Ordinal));

    private static List<string> Taken(List<string> log)
    {
        var copy = log.ToList();
        log.Clear();
        return copy;
    }

    [Fact]
    public void WhateverAnAgentDoesIsItsDoingAndNothingElseIs()
    {
        var w = Walled();
        var door = Door(w);
        var sim = NewSim(w);
        var store = w.Entities;
        Agent near = sim.Spawn("near", new(9, 1, 5)), a = sim.Spawn("a", new(4, 1, 5));
        var log = Log(sim);

        // The game itself, whoever stands beside it.
        door.Set(StateKeys.Locked, true);
        var key = store.Create("key");
        key.Set(StateKeys.Key, "k");
        store.GiveTo(a, key);
        door.Set(StateKeys.Key, "k");
        Assert.Equal(new[] { "door locked by nobody", "key added by nobody", "key key by nobody", "key moved by nobody", "door key by nobody" }, Taken(log));

        // Walking through a door.
        Assert.True(sim.OrderMove(a, new(12, 1, 5)));
        Run(sim, 300);
        Assert.Equal(new[] { "door locked by a", "door open by a" }, Taken(log));

        // A verb, ordered and at once; a job; dropping and giving.
        Assert.True(sim.OrderInteract(a, door, VerbNames.Close));
        Run(sim, 200);
        Assert.Equal(InteractResult.Done, sim.Interact(near, door, VerbNames.Open));
        Assert.True(sim.Drop(a, key));
        sim.Teleport(near, a.Cell);
        Assert.Equal(InteractResult.Done, sim.Interact(near, key, VerbNames.Take));
        Assert.True(sim.Give(near, a, key));
        sim.Jobs.Register(new JobDef("smash")
        {
            Seconds = (_, _, _) => 0.1,
            Complete = (s, _, job) => { s.Entities.Remove(job.Target.Entity!); return JobResult.Finished; },
            Done = (s, _, _) => s.Entities.Create("coin"),
        });
        var chest = store.Spawn("chest", new(13, 1, 7))!;
        store.PutInto(chest, store.Create("coin"));
        Taken(log);
        Assert.True(sim.OrderWork(a, "smash", chest));
        // The job ends with the target it removes itself: its own Done is still called, being its last act.
        Run(sim, 200);
        Assert.Equal(new[] { "coin removed by a", "chest removed by a", "coin added by a" }, Taken(log));
        sim.Despawn(a);
        Assert.Equal(new[] { "key moved by nobody" }, Taken(log));
    }

    [Fact]
    public void WhatAHandlerChangesIsNobodysUnlessItSaysSo()
    {
        var w = Floor();
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(5, 1, 5));
        var b = sim.Spawn("b", new(8, 1, 5));
        var store = w.Entities;
        var stove = store.Spawn("stove", new(5, 1, 6))!;
        var lamp = store.SpawnOnFace("lamp", new(9, 1, 9), Axis.X)!;
        var other = store.SpawnOnFace("lamp", new(9, 1, 5), Axis.X)!;
        var chest = store.Spawn("chest", new(8, 1, 6))!;
        string how = "";
        // The older event comes first and must not spoil who is told in the new one.
        store.StateChanged += (e, _) =>
        {
            if (e != stove) return;
            if (how == "handler") lamp.Set(StateKeys.On, !lamp.IsOn);
            if (how == "named") w.DoAs(b, () => lamp.Set(StateKeys.On, !lamp.IsOn));
            if (how == "nested") Assert.Equal(InteractResult.Done, sim.Interact(b, chest, chest.IsOpen ? VerbNames.Close : VerbNames.Open));
        };
        var log = Log(sim);
        store.Changed += c => { if (c.Entity == stove && how == "passed on") w.DoAs(c.By, () => lamp.Set(StateKeys.On, !lamp.IsOn)); };
        sim.Interacted += (_, e, _) => { if (e == stove && how == "interacted") lamp.Set(StateKeys.On, !lamp.IsOn); };
        // A verb that does several things, one of them after a handler was at work.
        sim.Verbs.Register("stove", VerbNames.Toggle, (_, _, e, _) =>
        {
            e.Set(StateKeys.On, !e.IsOn);
            other.Set(StateKeys.On, !other.IsOn);
            return true;
        });
        foreach (var (what, expected) in new[]
        {
            ("handler", new[] { "lamp on by nobody", "stove on by a", "lamp on by a" }),
            ("named", new[] { "lamp on by b", "stove on by a", "lamp on by a" }),
            ("nested", new[] { "chest open by b", "stove on by a", "lamp on by a" }),
            ("passed on", new[] { "stove on by a", "lamp on by a", "lamp on by a" }),
            ("interacted", new[] { "stove on by a", "lamp on by a", "lamp on by nobody" }),
        })
        {
            how = what;
            Assert.Equal(InteractResult.Done, sim.Interact(a, stove, VerbNames.Toggle));
            AssertSame(expected, Taken(log));
            how = "";
            Assert.True(sim.OrderInteract(a, stove, VerbNames.Toggle));
            how = what;
            Run(sim, 60);
            AssertSame(expected, Taken(log));
        }
    }

    [Fact]
    public void AfterAFailureNobodyIsLeftActing()
    {
        var w = Walled();
        var door = Door(w);
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(8, 1, 5));
        var chest = w.Entities.Spawn("chest", new(8, 1, 6))!;
        var log = Log(sim);
        bool fail = true;
        w.Entities.StateChanged += (_, _) => { if (fail) throw new NotSupportedException(); };
        Assert.Throws<NotSupportedException>(() => sim.Interact(a, chest, VerbNames.Open));
        Assert.True(sim.OrderInteract(a, chest, VerbNames.Close));
        Assert.Throws<NotSupportedException>(() => Run(sim, 100));
        Assert.True(sim.OrderMove(a, new(12, 1, 5)));
        Assert.Throws<NotSupportedException>(() => Run(sim, 300));
        Assert.Throws<NotSupportedException>(() => w.DoAs(a, () => door.Set("x", 1)));
        fail = false;
        Taken(log);
        door.Set("y", 1);
        Assert.Equal(new[] { "door y by nobody" }, Taken(log));
        fail = true;
        Assert.Throws<NotSupportedException>(() => door.Set("z", 1));
        fail = false;
        w.DoAs(a, () => { w.DoAs(null, () => door.Set("y", 2)); door.Set("y", 3); });
        Assert.Equal(new[] { "door z by nobody", "door y by nobody", "door y by a" }, Taken(log)); // z: told although another listener failed
    }

    [Fact]
    public void AfterALoadNoMoreIsToldOfTheOldGame()
    {
        var sim = NewSim(Floor());
        var a = sim.Spawn("a", new(5, 1, 5));
        var chest = sim.Entities.Spawn("chest", new(5, 1, 6))!;
        byte[] file = Saved(sim.World);
        int later = 0;
        bool load = true;
        sim.Entities.Changed += _ => { if (load) WorldSerializer.LoadInto(sim.World, new MemoryStream(file)); };
        sim.Entities.Changed += _ => later++;
        sim.Interact(a, chest, VerbNames.Open);
        Assert.Equal(0, later);
        Assert.Equal(file, Saved(sim.World));
        load = false;
        Agent? by = a;
        sim.Entities.Changed += c => by = c.By;
        sim.Entities.All.First().Set("x", 1);
        Assert.Null(by);
    }

    private sealed class OpenUp : Behaviour
    {
        public OpenUp() { Priority = 10; }
        public override double Score(NpcBrain brain) => Priority;
        public override void Update(NpcBrain brain, double dt)
        {
            if (brain.World.Entities.All.FirstOrDefault(e => e.Def.Name == "chest" && !e.IsOpen) is { } chest) brain.Interact(chest, VerbNames.Open);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NpcsAreNamedAndSystemsAreNobody(bool turns)
    {
        var sim = NewSim(Floor());
        var npcs = sim.EnableNpcs(3);
        npcs.Register(new NpcArchetype { Name = "guard", Behaviours = new Behaviour[] { new OpenUp() } });
        var player = sim.Spawn("player", new(5, 1, 9)); // much nearer
        var guard = sim.Spawn("guard", new(5, 1, 3));
        guard.Team = sim.Factions.Define("guards");
        npcs.Add(guard, npcs.ArchetypeNamed("guard")!);
        var chest = sim.Entities.Spawn("chest", new(5, 1, 8))!;
        var log = Log(sim);
        sim.AddSystem("clock", StepPhase.AfterAgents, 0, s => { if (chest.IsOpen && !chest.Get("seen").AsBool) chest.Set("seen", true); });
        if (turns) sim.EnterTurnMode();
        for (int i = 0; i < 600; i++)
        {
            if (sim.ActiveAgent == player) sim.EndTurn();
            sim.Step();
        }
        Assert.Equal(new[] { "chest open by guard", "chest seen by nobody" }, log);
    }

    [Fact]
    public void ARuleIsNobodyAndItsEventsNameWhoSetItOff()
    {
        var sim = NewSim(Walled());
        var door = Door(sim.World);
        door.Set(Scenario.EntityNameKey, "door");
        var lever = sim.Entities.Spawn("stove", new(5, 1, 6))!;
        lever.Set(Scenario.EntityNameKey, "lever");
        var sc = sim.Scenario;
        sc.LoadJson("""{ "triggers": [ { "name": "t", "on": { "entity": "lever", "state": "on" }, "do": [ { "entity": "door", "state": "open", "to": true } ] } ] }""");
        var told = new List<string>();
        sc.EventRaised += e => { if (e.Kind == ScenarioEventKind.Entity) told.Add($"{e.Name} {e.Agent}"); };
        Agent bystander = sim.Spawn("bystander", new(5, 1, 5)), a = sim.Spawn("a", new(5, 1, 7));
        var log = Log(sim);
        Assert.Equal(InteractResult.Done, sim.Interact(a, lever, VerbNames.Toggle));
        Run(sim, 2);
        AssertSame(new[] { "door open by nobody", "stove on by a" }, log);
        // The scenario knows now who pulled the lever, and goes on naming it for what its rules do.
        Assert.Equal(new[] { $"lever.on {a.Id}", $"lever:toggle {a.Id}", $"door.open {a.Id}" }, told.OrderBy(t => t.StartsWith("door")));
        told.Clear();
        lever.Set(StateKeys.On, false);
        Run(sim, 2);
        Assert.Equal("lever.on -1", told[0]);
    }

    [Fact]
    public void NewsToldLaterStillNamesWhoeverMadeTheChange()
    {
        var sim = NewSim(Floor());
        Agent a = sim.Spawn("a", new(5, 1, 5)), b = sim.Spawn("b", new(6, 1, 5));
        var stove = sim.Entities.Spawn("stove", new(5, 1, 6))!;
        var coin = sim.Entities.Spawn("coin", new(7, 1, 7))!;
        var key = sim.Entities.Spawn("key", new(8, 1, 7))!;
        foreach (var e in new[] { stove, coin, key }) e.Set(Scenario.EntityNameKey, e.Def.Name);
        var events = new List<string>();
        sim.Scenario.EventRaised += e => { if (e.Kind == ScenarioEventKind.Entity) events.Add($"{e.Name} {e.Agent}"); };
        sim.Entities.StateChanged += (e, k) => { if (k == "x") e.Set("h", 1); };
        var log = Log(sim);
        // Held back until the outermost change is whole, when b is the one acting.
        sim.World.DoAs(b, () => sim.World.InOneGo(() =>
        {
            sim.World.DoAs(a, () =>
            {
                stove.Set("x", 1);
                Assert.True(sim.Entities.PlaceInCells(coin, new(9, 1, 9)));
            });
            sim.Entities.Remove(key);
            sim.World.DoAs(null, () => stove.Set("z", 1));
            Assert.Empty(log);
            Assert.Empty(events);
        }));
        AssertSame(new[] { "stove x by a", "stove h by nobody", "coin moved by a", "key removed by b", "stove z by nobody" }, log);
        AssertSame(new[] { $"stove.x {a.Id}", "stove.h -1", $"coin.placement {a.Id}", $"key.removed {b.Id}", "stove.z -1" }, events);
    }

    [Fact]
    public void WhoMakesAnAgentLeaveIsBehindWhatBecomesOfItsThings()
    {
        foreach (var carried in new[] { CarriedThings.PutDown, CarriedThings.Remove })
            foreach (string how in new[] { "game", "verb", "handler" })
            {
                var sim = NewSim(Floor());
                Agent a = sim.Spawn("a", new(5, 1, 5)), b = sim.Spawn("b", new(9, 1, 9)), c = sim.Spawn("c", new(8, 1, 12));
                var stove = sim.Entities.Spawn("stove", new(5, 1, 6))!;
                var coin = sim.Entities.Create("coin");
                sim.Entities.GiveTo(b, coin);
                sim.Jobs.Register(new JobDef("want") { Stance = JobStance.Anywhere, OwnItemRules = true, Seconds = (_, _, _) => 9, Complete = (_, _, _) => JobResult.Finished });
                Assert.True(sim.OrderWork(c, "want", c.Cell, coin));
                sim.Verbs.Register("stove", VerbNames.Toggle, (s, _, e, _) => how == "handler" ? Set(e) : s.Despawn(b, carried));
                sim.Entities.StateChanged += (_, key) => { if (key == "x") sim.Despawn(b, carried); };
                // What is told besides is nobody's as well: the order for the coin that ends, and that b has left.
                sim.WorkFailed += (_, _, _) => stove.Set("failed", 1);
                sim.AgentLeft += _ => stove.Set("left", 1);
                var log = Log(sim);
                if (how == "game") Assert.True(sim.Despawn(b, carried));
                else Assert.Equal(InteractResult.Done, sim.Interact(a, stove, VerbNames.Toggle));
                var expected = new List<string> { $"coin {(carried == CarriedThings.Remove ? "removed" : "moved")} by {(how == "verb" ? "a" : "nobody")}", "stove left by nobody" };
                if (carried == CarriedThings.Remove) expected.Add("stove failed by nobody");
                if (how == "handler") expected.Add("stove x by a");
                AssertSame(expected, log);
            }

        static bool Set(Entity e)
        {
            e.Set("x", 1);
            return true;
        }
    }

    [Fact]
    public void WhatHandlersOfHandlersDoIsNobodysAndPassedOnOnlyWhereTheySaySo()
    {
        var sim = NewSim(Floor());
        Agent a = sim.Spawn("a", new(5, 1, 5)), b = sim.Spawn("b", new(8, 1, 5));
        var stove = sim.Entities.Spawn("stove", new(5, 1, 6))!;
        var chest = sim.Entities.Spawn("chest", new(8, 1, 6))!;
        // Each answers the one before, and all are told one after another when the first handler is long done.
        sim.Entities.Changed += c =>
        {
            if (c.Key == StateKeys.On) stove.Set("one", 1);
            if (c.Key == "one") sim.World.DoAs(a, () => stove.Set("two", 1));
            if (c.Key == "two") sim.World.DoAs(c.By, () => stove.Set("three", 1));
            if (c.Key == "three") Assert.Equal(InteractResult.Done, sim.Interact(b, chest, VerbNames.Open));
            if (c.Key == StateKeys.Open) stove.Set("four", 1);
        };
        var log = Log(sim);
        Assert.Equal(InteractResult.Done, sim.Interact(a, stove, VerbNames.Toggle));
        Assert.Equal(new[] { "stove on by a", "stove one by nobody", "stove two by a", "stove three by a", "chest open by b", "stove four by nobody" }, log);
    }

    [Fact]
    public void WhoFailsKeepsNobodyFromHearingWhoDidIt()
    {
        var sim = NewSim(Floor());
        var a = sim.Spawn("a", new(5, 1, 5));
        var chest = sim.Entities.Spawn("chest", new(5, 1, 6))!;
        sim.Entities.StateChanged += (_, _) => throw new NotSupportedException("named");
        sim.Entities.Changed += _ => throw new NotSupportedException("changed");
        var log = Log(sim);
        var both = Assert.Throws<AggregateException>(() => sim.Interact(a, chest, VerbNames.Open));
        Assert.Equal(new[] { "named", "changed" }, both.InnerExceptions.Select(e => e.Message));
        Assert.Equal(new[] { "chest open by a" }, log);
    }

    [Fact]
    public void WhatAnswersALoadIsNobodysAlsoIfAVerbLoadsTheFile()
    {
        var sim = NewSim(Floor());
        var a = sim.Spawn("a", new(5, 1, 5));
        var lever = sim.Entities.Spawn("stove", new(5, 1, 6))!;
        sim.EnterTurnMode();
        byte[] file = Saved(sim.World);
        sim.LeaveTurnMode();
        sim.Verbs.Register("stove", VerbNames.Toggle, (s, _, _, _) =>
        {
            WorldSerializer.LoadInto(s.World, new MemoryStream(file));
            s.Entities.All.First().Set("after", 1); // the verb goes on
            return true;
        });
        sim.World.Loaded += () => sim.Entities.All.First().Set("loaded", 1);
        sim.AgentsRestored += () => sim.Entities.All.First().Set("restored", 1);
        sim.ModeChanged += _ => sim.Entities.All.First().Set("mode", 1);
        var log = Log(sim);
        sim.Interact(a, lever, VerbNames.Toggle);
        Assert.Contains("stove loaded by nobody", log);
        Assert.Contains("stove restored by nobody", log);
        Assert.Equal("stove after by a", log[^1]);
        Assert.All(log.SkipLast(1), l => Assert.EndsWith("by nobody", l));
    }
}
