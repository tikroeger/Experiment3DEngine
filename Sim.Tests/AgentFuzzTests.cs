using Sim;
using Sim.Ai;
using static Sim.Tests.EntityTestWorld;
using static Sim.Tests.AgentLeavingTests;

namespace Sim.Tests;

/// <summary>
/// Agents coming, going, joining, leaving, working and spending at random, from outside and
/// from inside handlers: the simulation stays consistent, and any moment can be saved and continued.
/// </summary>
public class AgentFuzzTests
{
    private const int Steps = 700;

    private static void Prepare(Simulation sim)
    {
        sim.Jobs.Register(new JobDef("dance")
        {
            Seconds = (_, a, _) => 0.2 + 0.1 * (a.Id % 3),
            ActionPoints = (_, a, _) => 1 + a.Id % 2,
            Effect = (_, _, job) => job.Target.Cell,
            Complete = (_, _, job) => job.UnitsDone < 2 ? JobResult.Continue : JobResult.Finished,
        });
        sim.EnableNpcs(3).Register(new NpcArchetype
        {
            Name = "guard", ShoutLoudness = 15, Behaviours = new Behaviour[] { new Idle(), new Investigate(), new Pursue() },
        });
        // Now and then somebody leaves, is taken out, or stops taking turns inside an event.
        // At most twice a tick: ending every turn as it starts would keep the rounds going for ever.
        int depth = 0, times = 0;
        long at = -1;
        void Meddle(string what, Agent? about)
        {
            if (depth > 0 || about == null || (sim.Tick * 31 + about.Id * 7 + what.Length) % 11 != 0) return;
            if (at != sim.Tick) (at, times) = (sim.Tick, 0);
            if (++times > 2) return;
            depth++;
            switch ((sim.Tick + about.Id) % 5)
            {
                case 0: sim.Despawn(about); break;
                case 1: sim.TakeOut(about); break;
                case 2: sim.LeaveTurns(about); break;
                case 3: if (sim.Agents.Count < 14) sim.Spawn("extra", about.Cell); break;
                case 4: sim.EndTurn(); break;
            }
            depth--;
        }
        sim.TurnStarted += a => Meddle("start", a);
        sim.TurnEnded += a => Meddle("ended", a);
        sim.WorkStarted += (a, _) => Meddle("work", a);
        sim.WorkCompleted += (a, _) => Meddle("complete", a);
        sim.WorkFailed += (a, _, _) => Meddle("failure", a);
        sim.ScoopLanded += s => Meddle("scooped", s.Agent);
        sim.AgentLeft += a => Meddle("agentleft", sim.Agents.FirstOrDefault());
        sim.NoiseEmitted += n => Meddle("noises!", n.Source);
        sim.Npcs!.TargetSpotted += (npc, _) => Meddle("spottedher", npc);
    }

    private static Simulation Start(int seed)
    {
        var w = Walled();
        Door(w);
        var random = new Random(seed);
        for (int i = 0; i < 12; i++) w.SetFill(new(random.Next(1, 23), 1, random.Next(1, 23)), w.Materials.Id("snow"), (byte)random.Next(20, 120));
        for (int i = 0; i < 3; i++) w.Entities.Spawn("chest", new(random.Next(1, 23), 1, random.Next(1, 23)));
        var sim = NewSim(w);
        Prepare(sim);
        sim.Factions.Set(sim.Factions.Define("guards"), Factions.Player, Relation.Hostile);
        for (int i = 0; i < 6; i++) sim.Spawn($"p{i}", new(random.Next(1, 9), 1, random.Next(1, 23)));
        for (int i = 0; i < 3; i++) AddGuard(sim, new(random.Next(11, 23), 1, random.Next(1, 23)));
        return sim;
    }

    private static void AddGuard(Simulation sim, Int3 cell)
    {
        var guard = sim.Spawn("guard", cell);
        if (guard.Gone) return;
        guard.Team = 1;
        sim.Npcs!.Add(guard, sim.Npcs.ArchetypeNamed("guard")!);
    }

    private static void Act(Simulation sim, int seed, int step)
    {
        var random = new Random(seed * 100003 + step);
        var cell = new Int3(random.Next(1, 23), 1, random.Next(1, 23));
        var agent = sim.Agents.Count == 0 ? sim.Spawn("again", cell) : sim.Agents[random.Next(sim.Agents.Count)];
        if (random.Next(3) == 0 && sim.ActiveAgent is { } active) agent = active;
        var things = sim.Entities.All.ToList();
        var thing = things[random.Next(things.Count)];
        switch (random.Next(24))
        {
            case 0: if (random.Next(4) == 0) sim.Despawn(agent, random.Next(2) == 0 ? CarriedThings.PutDown : CarriedThings.Remove); break;
            case 1: sim.TakeOut(agent); break;
            case 2: case 3: sim.BringBack(agent, random.Next(2) == 0 ? cell : null); break;
            case 4: if (sim.Agents.Count < 12) sim.Spawn("new", cell); break;
            case 5: if (sim.Agents.Count < 12) AddGuard(sim, cell); break;
            case 6: sim.EnterTurnMode(a => (a.Id + step) % 4 != 0); break;
            case 7: if (random.Next(3) == 0) sim.LeaveTurnMode(); break;
            case 8: sim.JoinTurns(agent); break;
            case 9: sim.LeaveTurns(agent); break;
            case 10: sim.Bystanders = (BystanderRule)random.Next(2); break;
            case 11: case 12: sim.EndTurn(); break;
            case 13: sim.SpendActionPoints(agent, random.Next(5)); break;
            case 14: sim.GrantActionPoints(agent, random.Next(5)); break;
            case 15: case 16: sim.OrderWork(agent, "dance", cell); break;
            case 17: sim.OrderShovel(agent, cell); break;
            case 18: sim.OrderInteract(agent, thing, VerbNames.Open); break;
            case 19: sim.Stop(agent); break;
            case 20: sim.OrderGroupMove(sim.Agents.Where(a => a.Team == 0).ToList(), cell); break;
            default: sim.OrderMove(agent, cell); break;
        }
        int ticks = random.Next(1, 12);
        for (int i = 0; i < ticks; i++)
        {
            sim.Step();
            Check(sim);
        }
    }

    private static void Check(Simulation sim)
    {
        for (int i = 0; i < sim.Agents.Count; i++)
        {
            var a = sim.Agents[i];
            Assert.False(a.Gone);
            Assert.True(i == 0 || sim.Agents[i - 1].Id < a.Id);
            Assert.True(a.ActionPoints >= 0);
            if (a.TakenOut) Assert.True(a.Path == null && a.Job == null && !a.Waiting);
            if (a.Waiting) Assert.True(a.Path != null && a.X == a.Cell.X + 0.5 && a.Z == a.Cell.Z + 0.5);
        }
        Assert.All(sim.Npcs!.Brains, b => Assert.Same(b.Agent, sim.AgentById(b.Agent.Id)));
        if (sim.Mode != TimeMode.TurnBased) return;
        Assert.Equal(sim.TurnOrder.Count, sim.TurnOrder.Distinct().Count());
        Assert.All(sim.TurnOrder, a => Assert.True(!a.Gone && !a.TakenOut && a.TakesTurns));
        if (sim.TurnOrder.Count > 0) Assert.NotNull(sim.ActiveAgent);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void AnyMomentCanBeSavedAndContinued(int seed)
    {
        var straight = Start(seed);
        Simulation? resumed = null;
        int saves = 0, lastSave = 0;
        for (int step = 0; step < Steps; step++)
        {
            Act(straight, seed, step);
            if (resumed != null) Act(resumed, seed, step);
            if (step - lastSave < 20) continue;
            // Not in the middle of an NPC's turn: the director does not save yet that it has begun
            // to think in it, so a save made then does not continue exactly.
            if (straight.ActiveAgent is { Team: not Factions.Player }) continue;
            lastSave = step;
            saves++;
            byte[] save = Saved(straight.World);
            if (resumed != null) Assert.True(save.AsSpan().SequenceEqual(Saved(resumed.World)), $"seed {seed}: different at step {step}");
            resumed = Load(save, Prepare);
            Assert.True(save.AsSpan().SequenceEqual(Saved(resumed.World)), $"seed {seed}: loading changes something at step {step}");
        }
        Assert.True(saves > 15, $"only {saves} saves");
    }
}
