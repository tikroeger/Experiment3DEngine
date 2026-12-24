using Sim;
using static Sim.Tests.EntityTestWorld;
using static Sim.Tests.AgentLeavingTests;

namespace Sim.Tests;

/// <summary>
/// Random play with terms of all kinds, in real time and in turns, saved again and again: the
/// loaded game goes on exactly as the one that was not. And while it goes on: nothing refused
/// is ever done, what is paid is what the order said, and every change is told as the doing of the right one.
/// </summary>
public class InteractionRandomPlayTests
{
    /// <summary>Everything goes by the saved state: who somebody is, how skilled (Initiative), what lies where.</summary>
    private static void Prepare(Simulation sim)
    {
        static Reason Limits(Simulation s, VerbUse use) =>
            use.Target.Get("taboo").AsNumber is > 0 and var taboo && use.Agent.Id % 3 == (int)taboo - 1 ? new Reason("taboo").Saying($"not for {use.Agent.Name}") : Reason.None;
        static WorkCost Price(Simulation s, VerbUse use, WorkCost usual) =>
            new(usual.Seconds * (1 + use.Agent.Initiative % 3), usual.ActionPoints + use.Agent.Initiative % 3 + s.Entities.HeldBy(use.Agent).Count);
        foreach (string verb in new[] { VerbNames.Open, VerbNames.Close, VerbNames.Lock, VerbNames.Unlock, VerbNames.Take, VerbNames.Put, VerbNames.Toggle, VerbNames.Use, "pray", "inspect" })
            sim.Verbs.SetTerms(verb, new VerbTerms { Refusal = Limits, Cost = Price });
        sim.Verbs.SetTerms("chest", VerbNames.Open, new VerbTerms { Cost = (_, use, usual) => usual with { Seconds = 0.1 * use.Agent.Initiative } });
        sim.Jobs.Register(new JobDef("throw")
        {
            Stance = JobStance.Anywhere,
            Cost = (_, agent, _) => new(0.3 + 0.1 * agent.Initiative, 1 + agent.Initiative),
            Check = (_, _, job, _) => job.With == null ? Reason.MissingItem : Reason.None,
            Effect = (_, _, job) => job.Target.Cell,
            Complete = (s, _, job) => s.Entities.PlaceInCells(job.With!, job.Target.Cell) ? JobResult.Finished : JobResult.Failed(Reason.NoRoom),
        });
    }

    private static Simulation Start()
    {
        var w = Walled();
        var door = Door(w);
        door.Set(StateKeys.Key, "k");
        door.Set("taboo", 2);
        var sim = NewSim(w);
        sim.RoundSettleSteps = 2;
        Prepare(sim);
        for (int i = 0; i < 4; i++) sim.Spawn($"p{i}", new(3 + 5 * i, 1, 8)).Initiative = i;
        w.Entities.Spawn("chest", new(5, 1, 5));
        w.Entities.Spawn("altar", new(14, 1, 5))!.Set("taboo", 1);
        w.Entities.Spawn("stove", new(7, 1, 12));
        foreach (string type in new[] { "coin", "coin", "bag", "anvil", "key" }) w.Entities.Spawn(type, new(4 + w.Entities.Count, 1, 10));
        w.Entities.All.Last().Set(StateKeys.Key, "k");
        return sim;
    }

    private static void Act(Simulation sim, Random random)
    {
        var all = sim.Entities.All.ToList();
        Entity Thing() => all[random.Next(all.Count)];
        var agent = random.Next(3) > 0 && sim.ActiveAgent is { } active ? active : sim.Agents[random.Next(sim.Agents.Count)];
        var cell = new Int3(random.Next(Size), 1, random.Next(Size));
        var held = sim.Entities.HeldBy(agent);
        var with = held.Count > 0 && random.Next(2) == 0 ? held[random.Next(held.Count)] : null;
        switch (random.Next(16))
        {
            case < 7:
            {
                var target = Thing();
                if (target.Def.Verbs.Count == 0) break;
                string verb = target.Def.Verbs[random.Next(target.Def.Verbs.Count)].Name;
                if (random.Next(4) > 0) // mostly something that can be done
                {
                    var possible = all.SelectMany(e => sim.ActionsOn(agent, e, with)).Where(a => a.Possible).ToList();
                    if (possible.Count > 0) (target, verb) = possible[random.Next(possible.Count)] is var chosen ? (chosen.Target, chosen.Verb) : default;
                }
                if (random.Next(5) == 0)
                {
                    var shown = sim.ActionOn(agent, target, verb, with);
                    int points = agent.ActionPoints;
                    if (sim.Interact(agent, target, verb, with, out var why) == InteractResult.Done)
                    {
                        Assert.True(shown.Possible);
                        Assert.Equal(points - (sim.Mode == TimeMode.TurnBased ? shown.Cost.ActionPoints : 0), agent.ActionPoints);
                    }
                    else if (why == new Reason("taboo")) Assert.Equal(why, shown.Refusal);
                }
                else
                {
                    var shown = sim.ActionOn(agent, target, verb, with);
                    if (sim.OrderInteract(agent, target, verb, with)) Assert.Equal(shown.Cost, agent.Job!.Cost);
                }
                break;
            }
            case 7 or 8: sim.OrderWork(agent, "throw", cell, with); break;
            case 9 or 10: sim.OrderMove(agent, cell); break;
            case 11: if (with != null) sim.Drop(agent, with); break;
            case 12: agent.Initiative = random.Next(4); break;
            case 13: (agent.Job?.Target.Entity ?? Thing()).Set("taboo", random.Next(4)); break;
            case 14: if (sim.Mode == TimeMode.TurnBased) sim.EndTurn(); else sim.Stop(agent); break;
            case 15: if (random.Next(3) == 0) { if (sim.Mode == TimeMode.TurnBased) sim.LeaveTurnMode(); else sim.EnterTurnMode(); } break;
        }
    }

    [Fact]
    public void ALoadedGameGoesOnAsTheOneThatWasNot()
    {
        int done = 0, byAgents = 0, refused = 0, settled = 0;
        for (int seed = 0; seed < 5; seed++)
        {
            var sim = Start();
            var random = new Random(seed);
            bool acting = false; // in Act, where Set may be the test's own
            sim.Interacted += (a, e, verb) =>
            {
                done++;
                Assert.False(e.Get("taboo").AsNumber is > 0 and var t && a.Id % 3 == (int)t - 1, $"seed {seed}: {a.Name} did {verb}");
            };
            sim.WorkFailed += (_, _, why) => { if (why == new Reason("taboo")) refused++; };
            sim.Entities.Changed += c =>
            {
                if (c.By != null) byAgents++;
                else Assert.True(acting, $"seed {seed}: {c} is somebody's doing");
                if (c.Key == StateKeys.Open && c.Entity.IsOpen && c.Entity.Def.Name == "door")
                    Assert.InRange(Math.Abs(c.By!.Cell.X + 0.5 - WallX), 0, 1.5);
            };
            int next = 0;
            for (int part = 0; part < 9; part++)
            {
                byte[] save = Saved(sim.World);
                if (sim.Agents.Any(a => a.Job?.Cost != null)) settled++;
                var resumed = Load(save, Prepare);
                resumed.RoundSettleSteps = 2;
                Assert.Equal(save, Saved(resumed.World));
                int until = next + random.Next(40, 260), script = random.Next();
                var (mine, its) = (new Random(script), new Random(script));
                for (; next < until; next++)
                {
                    if (next % 25 == 0)
                    {
                        acting = true;
                        Act(sim, mine);
                        acting = false;
                        Act(resumed, its);
                    }
                    sim.Step();
                    resumed.Step();
                }
                Assert.True(Saved(sim.World).AsSpan().SequenceEqual(Saved(resumed.World)), $"seed {seed}, part {part}: they went apart");
            }
        }
        Assert.True(done > 15 && byAgents > 20 && refused > 0 && settled > 10, $"{done} {byAgents} {refused} {settled}");
    }
}
