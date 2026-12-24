using Sim;
using Sim.Ai;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>Agents that leave for good or are taken out for a while: ids, turns, things carried, NPCs, handlers, saves.</summary>
public class AgentLeavingTests
{
    internal static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    internal static Simulation Load(byte[] save, Action<Simulation>? prepare = null)
    {
        var sim = NewSim(new World(MaterialTable.CreateDefault(), Defs()));
        prepare?.Invoke(sim);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(save));
        return sim;
    }

    private static void Run(Simulation sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    [Fact]
    public void IdsAreNeverUsedAgainAndLookupGoesById()
    {
        var sim = NewSim(Floor());
        var log = new List<string>();
        sim.AgentSpawned += a => log.Add($"+{a.Id}{a.Name}");
        sim.AgentLeft += a => log.Add($"-{a.Id}{a.Name} of {sim.Agents.Count}");
        var a = sim.Spawn("a", new(1, 1, 1));
        var b = sim.Spawn("b", new(3, 1, 1));
        var c = sim.Spawn("c", new(5, 1, 1));
        Assert.True(sim.Despawn(b));
        Assert.False(sim.Despawn(b));
        Assert.True(b.Gone);
        Assert.Equal(new[] { a, c }, sim.Agents);
        Assert.Null(sim.AgentById(1));
        Assert.Same(c, sim.AgentById(2));
        Assert.True(sim.Despawn(c));
        Assert.Equal(3, sim.Spawn("d", new(5, 1, 1)).Id); // not 2, though c was the last
        Assert.Equal(new[] { "+0a", "+1b", "+2c", "-1b of 2", "-2c of 1", "+3d" }, log);

        // One that is gone takes no orders and nothing can be handed to it.
        Assert.False(sim.OrderMove(b, new(9, 1, 9)));
        Assert.False(sim.Entities.GiveTo(b, sim.Entities.Create("coin")));
        // Nor one of another simulation.
        Assert.False(sim.Despawn(NewSim(Floor()).Spawn("x", new(1, 1, 1))));
    }

    [Fact]
    public void WhatItCarriedIsPutDownNearbyOrRemoved()
    {
        var w = Floor();
        w.EntityDefs.Add(new EntityDef("crate") { Carriable = true, Weight = 5, BlocksMovement = true });
        var sim = NewSim(w);
        var store = sim.Entities;
        var a = sim.Spawn("a", new(5, 1, 5));
        var other = sim.Spawn("b", new(5, 1, 5));
        var bag = store.Create("bag");
        var coin = store.Create("coin");
        var crate = store.Create("crate");
        store.PutInto(bag, coin);
        Assert.True(store.GiveTo(a, bag) && store.GiveTo(a, crate));
        sim.Despawn(a);
        Assert.Equal((EntityPlacement.Cells, new Int3(5, 1, 5)), (bag.Placement, bag.Cell));
        Assert.Same(bag, store.ContainerOf(coin));
        Assert.Equal(EntityPlacement.Cells, crate.Placement); // beside, not on top of b
        Assert.Equal(1, Math.Max(Math.Abs(crate.Cell.X - 5), Math.Abs(crate.Cell.Z - 5)));

        Assert.True(store.GiveTo(other, bag));
        sim.Despawn(other, CarriedThings.Remove);
        Assert.False(bag.Alive || coin.Alive);
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public void TheTurnOfOneThatLeavesPassesOnOnce()
    {
        var sim = NewSim(Floor());
        var log = new List<string>();
        var all = "abcd".Select((n, i) => sim.Spawn(n.ToString(), new(1 + 2 * i, 1, 1))).ToArray();
        sim.TurnStarted += x => log.Add($"start {x.Name}");
        sim.TurnEnded += x => log.Add($"end {x.Name}");
        sim.AgentLeft += x => log.Add($"left {x.Name}");
        sim.RoundStarted += r => log.Add($"round {r}");
        sim.EnterTurnMode();
        sim.EndTurn();
        Assert.Same(all[1], sim.ActiveAgent);
        sim.Despawn(all[0]); // has had its turn
        Assert.Same(all[1], sim.ActiveAgent);
        sim.Despawn(all[1]); // in the middle of its own
        Assert.Same(all[2], sim.ActiveAgent);
        sim.TakeOut(all[3]); // still to come
        sim.EndTurn();
        Assert.Equal((2, all[2]), (sim.Round, sim.ActiveAgent));
        Assert.True(sim.BringBack(all[3]));
        sim.Despawn(all[2]); // the last one of its round
        Assert.Equal((3, all[3]), (sim.Round, sim.ActiveAgent));
        sim.Despawn(all[3]);
        Assert.Null(sim.ActiveAgent);
        Run(sim, 5);
        Assert.Equal(new[]
        {
            "round 1", "start a", "end a", "start b", "left a", "end b", "left b", "start c",
            "end c", "round 2", "start c", "end c", "left c", "round 3", "start d", "end d", "left d", "round 4",
        }, log);
    }

    [Theory]
    [InlineData("start")]
    [InlineData("end")]
    [InlineData("round")]
    [InlineData("start and end turn")]
    public void LeavingInsideATurnEventIsSafe(string when)
    {
        var sim = NewSim(Floor());
        var a = sim.Spawn("a", new(1, 1, 1));
        var b = sim.Spawn("b", new(3, 1, 1));
        var c = sim.Spawn("c", new(5, 1, 1));
        var starts = new List<string>();
        void Leave() { if (!b.Gone) sim.Despawn(b); }
        sim.TurnStarted += x =>
        {
            starts.Add(x.Name);
            if (x != b || !when.StartsWith("start")) return;
            Leave();
            if (when != "start") sim.EndTurn(); // out of habit: passes the one turn, not two
        };
        sim.TurnEnded += x => { if (x == b && when == "end") Leave(); };
        sim.RoundStarted += r => { if (r == 1 && when == "round") { sim.Despawn(a); } };
        sim.EnterTurnMode();
        if (when == "round")
        {
            Assert.Equal(new[] { "b" }, starts);
            Assert.Same(b, sim.ActiveAgent);
            return;
        }
        sim.EndTurn(); // a's
        if (when == "end") sim.EndTurn();
        Assert.Equal(new[] { "a", "b", "c" }, starts);
        Assert.Same(c, sim.ActiveAgent);
        Assert.Equal(new[] { a, c }, sim.TurnOrder);
    }

    [Fact]
    public void LeavingInsideTheAgentLoopSkipsNobody()
    {
        var w = Floor();
        var sim = NewSim(w);
        // Everyone opens a chest in the same tick; the second one's makes the first two vanish.
        var agents = Enumerable.Range(0, 5).Select(i => sim.Spawn($"a{i}", new(2 + 3 * i, 1, 5))).ToArray();
        var chests = agents.Select(a => w.Entities.Spawn("chest", a.Cell + new Int3(0, 0, 1))!).ToArray();
        for (int i = 0; i < 5; i++) Assert.True(sim.OrderInteract(agents[i], chests[i], VerbNames.Open));
        var opened = new List<int>();
        sim.Interacted += (a, _, _) =>
        {
            opened.Add(a.Id);
            if (a.Id != 1) return;
            sim.Despawn(agents[0]);
            sim.Despawn(a);
            sim.Spawn("new", new(1, 1, 1));
        };
        Run(sim, 60);
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, opened);
        Assert.Equal(new[] { 2, 3, 4, 5 }, sim.Agents.Select(a => a.Id));
    }

    [Fact]
    public void OneTakenOutDoesNothingAndIsInNobodysWay()
    {
        var w = Floor();
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(2, 1, 5));
        var b = sim.Spawn("b", new(9, 1, 5));
        var coin = w.Entities.Create("coin");
        w.Entities.GiveTo(a, coin);
        sim.OrderMove(a, new(8, 1, 5));
        Run(sim, 25);
        Assert.True(sim.TakeOut(a));
        Assert.False(sim.TakeOut(a));
        double x = a.X;
        Run(sim, 60);
        Assert.Equal(x, a.X);
        Assert.False(a.Moving);
        Assert.False(sim.OrderMove(a, new(8, 1, 5)));
        Assert.Equal(InteractResult.CannotWork, sim.Interact(a, coin, VerbNames.Take));
        Assert.Equal(a.Id, w.Entities.CarrierOf(coin));

        sim.EnterTurnMode();
        Assert.Equal(new[] { b }, sim.TurnOrder);
        Assert.Null(sim.OccupantOf(a.Cell));
        Assert.True(sim.OrderMove(b, a.Cell));
        Settle(sim);
        Assert.Equal(a.Cell, b.Cell);
        sim.LeaveTurnMode();

        Assert.True(sim.BringBack(a));
        Run(sim, 60);
        Assert.Equal(a.Cell.X + 0.5, a.X); // taken out in mid-step: now in the middle of its cell
        Assert.True(sim.OrderMove(a, new(2, 1, 5)));
    }

    // ---- NPCs ----

    private static NpcArchetype Guard => new()
    {
        Name = "guard", ShoutLoudness = 20,
        Behaviours = new Behaviour[] { new Idle(), new Investigate(), new Pursue() },
    };

    /// <summary>Two guards after a thief in an open room.</summary>
    private static Simulation Chase()
    {
        var sim = NewSim(Floor());
        int guards = sim.Factions.Define("guards");
        sim.Factions.Set(guards, Factions.Player, Relation.Hostile);
        var npcs = sim.EnableNpcs(3);
        var kind = Guard;
        sim.Spawn("bystander", new(20, 1, 20));
        sim.Spawn("thief", new(12, 1, 5));
        for (int i = 0; i < 2; i++)
        {
            var guard = sim.Spawn($"guard{i}", new(3, 1, 4 + 2 * i));
            guard.Team = guards;
            npcs.Add(guard, kind);
            npcs.BrainOf(guard)!.FaceCell(new(12, 1, 5));
        }
        return sim;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GuardsForgetWhoeverTheyHaveCaught(bool forGood)
    {
        var sim = Chase();
        var thief = sim.AgentById(1)!;
        int caught = 0;
        sim.Npcs!.Caught += (_, target) =>
        {
            caught++;
            if (forGood) sim.Despawn(target); else sim.TakeOut(target);
        };
        for (int i = 0; i < 900 && caught == 0; i++) sim.Step();
        Assert.Equal(1, caught);
        foreach (var brain in sim.Npcs.Brains)
        {
            Assert.Null(brain.PerceptOf(thief));
            Assert.Null(brain.Threat);
        }
        Run(sim, 600);
        Assert.Equal(1, caught);
        Assert.All(sim.Npcs.Brains, b => Assert.Equal(AlertLevel.Calm, b.Alert));
        if (forGood) return;
        sim.BringBack(thief, new(12, 1, 5));
        foreach (var brain in sim.Npcs.Brains) brain.FaceCell(thief.Cell);
        Run(sim, 900);
        Assert.True(caught > 1);
    }

    [Theory]
    [InlineData("spotted, target")]
    [InlineData("spotted, npc")]
    [InlineData("spotted, everybody")]
    [InlineData("footstep")]
    [InlineData("heard")]
    [InlineData("behaviour")]
    public void LeavingInsideAnyNpcEventIsSafe(string when)
    {
        var sim = Chase();
        var npcs = sim.Npcs!;
        sim.OrderMove(sim.AgentById(1)!, new(5, 1, 12));
        bool done = false;
        void Once(Action act) { if (!done) { done = true; act(); } }
        void All() { while (sim.Agents.Count > 0) sim.Despawn(sim.Agents[0]); }
        if (when.StartsWith("spotted")) npcs.TargetSpotted += (npc, target) => Once(() =>
        {
            if (when.EndsWith("target")) sim.Despawn(target);
            else if (when.EndsWith("npc")) sim.Despawn(npc);
            else All();
        });
        if (when == "footstep") sim.NoiseEmitted += n => { if (n.Source?.Id == 1) Once(() => sim.Despawn(n.Source)); };
        if (when == "heard") npcs.NoiseHeard += (npc, n, _) => Once(() => { sim.Despawn(npc); sim.Despawn(n.Source!); });
        if (when == "behaviour") npcs.BehaviourChanged += (npc, _, now) => { if (now is Pursue) Once(() => sim.Despawn(npc)); };
        Run(sim, 300);
        Assert.True(done);
        Assert.All(npcs.Brains, b => Assert.Same(b.Agent, sim.AgentById(b.Agent.Id)));
        Assert.All(npcs.Brains, b => Assert.All(b.Percepts, p => Assert.False(p.Target.Gone)));
        byte[] save = Saved(sim.World);
        var resumed = Load(save, s => s.EnableNpcs(3).Register(npcs.ArchetypeNamed("guard")!));
        Run(resumed, 1);
        Run(sim, 1);
        Assert.Equal(Saved(sim.World), Saved(resumed.World));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void LeavingRightAfterALoadIsForgottenToo(bool forGood, bool registered)
    {
        var sim = Chase();
        for (int i = 0; i < 900 && sim.Npcs!.Brains.All(b => b.PerceptOf(sim.AgentById(1)!) == null); i++) sim.Step();
        var kind = sim.Npcs!.ArchetypeNamed("guard")!;
        // The NPCs of a save are put together when they are first needed, or their archetypes known.
        var resumed = Load(Saved(sim.World), s => { s.EnableNpcs(3); if (registered) s.Npcs!.Register(kind); });
        var thief = resumed.AgentById(1)!;
        if (forGood) resumed.Despawn(thief); else resumed.TakeOut(thief);
        if (!registered) resumed.Npcs!.Register(kind);
        Assert.Equal(2, resumed.Npcs!.Brains.Count);
        Assert.All(resumed.Npcs.Brains, b => Assert.True(b.PerceptOf(thief) == null && b.Threat == null));
        Run(resumed, 60);
    }

    [Fact]
    public void AGuardThatIsTakenOutRestsAndOneThatLeavesOnItsTurnPassesIt()
    {
        var sim = Chase();
        sim.EnterTurnMode();
        for (int i = 0; i < 40; i++)
        {
            if (sim.ActiveAgent?.Team == 0) sim.EndTurn();
            Run(sim, 5);
        }
        var g = sim.AgentById(2)!;
        sim.TakeOut(g);
        var cell = g.Cell;
        for (int i = 0; i < 60; i++)
        {
            Assert.NotSame(g, sim.ActiveAgent);
            if (sim.ActiveAgent?.Team == 0) sim.EndTurn();
            Run(sim, 5);
        }
        Assert.Equal(cell, g.Cell);
        var last = sim.AgentById(3)!;
        for (int i = 0; i < 1000 && sim.ActiveAgent != last; i++)
        {
            if (sim.ActiveAgent?.Team == 0) sim.EndTurn();
            sim.Step();
        }
        sim.Despawn(last);
        Assert.Equal(0, sim.ActiveAgent!.Id);
    }

    // ---- saving ----

    [Fact]
    public void ASaveWithGapsInTheIdsContinuesExactly()
    {
        Simulation Start()
        {
            var sim = Chase();
            var gone = sim.Agents[0];
            Run(sim, 20);
            sim.Despawn(gone);
            sim.TakeOut(sim.Spawn("sleeper", new(20, 1, 2)));
            sim.OrderMove(sim.AgentById(1)!, new(18, 1, 18));
            Run(sim, 37);
            return sim;
        }
        void Later(Simulation sim)
        {
            Run(sim, 60);
            sim.BringBack(sim.AgentById(4)!);
            sim.OrderMove(sim.AgentById(4)!, new(15, 1, 5));
            Run(sim, 60);
            sim.Despawn(sim.AgentById(2)!);
            Assert.Equal(5, sim.Spawn("late", new(1, 1, 1)).Id);
            Run(sim, 200);
        }
        var straight = Start();
        byte[] save = Saved(straight.World);
        var resumed = Load(save, s => s.EnableNpcs(3).Register(straight.Npcs!.ArchetypeNamed("guard")!));
        Assert.Equal(save, Saved(resumed.World));
        Assert.Equal(new[] { 1, 2, 3, 4 }, resumed.Agents.Select(a => a.Id));
        Later(straight);
        Later(resumed);
        Assert.Equal(Saved(straight.World), Saved(resumed.World));
    }

    [Fact]
    public void ASaveMadeInAnyHandlerOfAnAgentLeavingLoads()
    {
        var sim = NewSim(Floor());
        for (int i = 0; i < 4; i++) sim.Spawn($"a{i}", new(1 + 3 * i, 1, 1));
        foreach (var a in sim.Agents) sim.Entities.GiveTo(a, sim.Entities.Create("coin"));
        int saves = 0;
        void Check()
        {
            byte[] save = Saved(sim.World);
            var resumed = Load(save);
            Assert.Equal(save, Saved(resumed.World));
            resumed.Step();
            if (sim.Mode == TimeMode.TurnBased && resumed.Agents.Count > 0) Assert.NotNull(resumed.ActiveAgent);
            saves++;
        }
        sim.EnterTurnMode();
        sim.Entities.Moved += _ => Check();
        sim.TurnEnded += _ => Check();
        sim.AgentLeft += _ => Check();
        sim.TurnStarted += _ => Check();
        while (sim.Agents.Count > 0) sim.Despawn(sim.ActiveAgent!);
        Assert.True(saves >= 12, $"{saves}");
        // All gone, but their ids stay used.
        Assert.Equal(4, Load(Saved(sim.World)).Spawn("next", new(1, 1, 1)).Id);
    }

    [Fact]
    public void LoadingMatchesAgentsByIdAndDropsThoseItDoesNotKnow()
    {
        var sim = NewSim(Floor());
        Agent a = sim.Spawn("a", new(1, 1, 1)), b = sim.Spawn("b", new(3, 1, 1)), c = sim.Spawn("c", new(5, 1, 1));
        sim.Despawn(a);
        sim.Despawn(b);
        byte[] save = Saved(sim.World);
        var other = NewSim(Floor());
        var held = Enumerable.Range(0, 4).Select(i => other.Spawn($"o{i}", new(1, 1, 1 + i))).ToArray();
        WorldSerializer.LoadInto(other.World, new MemoryStream(save));
        Assert.Same(held[2], Assert.Single(other.Agents));
        Assert.Equal("c", held[2].Name);
        Assert.Equal(new[] { true, true, false, true }, held.Select(x => x.Gone));
        Assert.Equal(3, other.Spawn("d", new(1, 1, 1)).Id);
    }

    [Fact]
    public void ABlockFromBeforeAgentsCouldLeaveStillLoads()
    {
        var sim = NewSim(Floor());
        for (int i = 0; i < 3; i++) sim.Spawn($"a{i}", new(1 + 3 * i, 1, 1)).Initiative = i;
        sim.EnterTurnMode();
        sim.OrderMove(sim.ActiveAgent!, new(7, 1, 4));
        Run(sim, 10);
        var blocks = sim.World.CollectState().Select(b => b.Key == Simulation.AgentStateKey ? (b.Key, 1, sim.AgentBlockInLayout(1)) : b).ToArray();
        var old = Load(OldFormats.Write(sim.World, 5, blocks));
        Assert.Equal(Saved(sim.World), Saved(old.World));
        Assert.Equal(3, old.Spawn("next", new(1, 1, 1)).Id);
    }

    [Fact]
    public void ABlockWithImpossibleIdsIsRefused()
    {
        byte[] With(Action<Simulation> damage)
        {
            var sim = NewSim(Floor());
            sim.Spawn("a", new(1, 1, 1));
            sim.Spawn("b", new(3, 1, 1));
            damage(sim);
            return Saved(sim.World);
        }
        void Set(Simulation sim, int next) =>
            typeof(Simulation).GetField("_nextAgentId", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(sim, next);
        Load(With(_ => { }));
        Assert.Throws<InvalidDataException>(() => Load(With(s => Set(s, 1))));
        var swapped = With(s =>
        {
            var list = (List<Agent>)s.Agents;
            list.Reverse();
        });
        Assert.Throws<InvalidDataException>(() => Load(swapped));
        Assert.Throws<ArgumentOutOfRangeException>(() => With(s => s.Agents[0].Speed = float.NaN));
    }
}
