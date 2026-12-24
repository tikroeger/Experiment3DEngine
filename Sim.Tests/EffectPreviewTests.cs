using Sim;
using static Sim.Tests.EntityTestWorld;
using static Sim.Tests.AgentLeavingTests;

namespace Sim.Tests;

/// <summary>Where a scoop will land is known when the swing starts, and is where it lands.</summary>
public class EffectPreviewTests
{
    private static readonly Int3 Dig = new(8, 1, 8);

    private static Simulation Digger(out Agent agent, int amount = 200)
    {
        var w = Floor();
        w.SetFill(Dig, w.Materials.Id("snow"), (byte)amount);
        var sim = NewSim(w);
        agent = sim.Spawn("a", new(8, 1, 4));
        agent.ShovelSize = 40;
        Assert.True(sim.OrderShovel(agent, Dig));
        return sim;
    }

    private static void UntilAtWork(Simulation sim, Agent agent)
    {
        for (int i = 0; i < 500 && agent.EffectCell == null; i++) sim.Step();
        Assert.NotNull(agent.EffectCell);
    }

    [Fact]
    public void EveryScoopLandsWhereItWasAnnounced()
    {
        var sim = Digger(out var a);
        ushort snow = sim.World.Materials.Id("snow");
        Assert.Null(a.EffectCell);
        Int3? announced = null;
        int scoops = 0, swinging = 0;
        sim.ScoopLanded += s =>
        {
            scoops++;
            Assert.Equal(announced, s.Landing);
            Assert.Equal((a, Dig, snow), (s.Agent, s.From, s.Material));
            Assert.InRange(s.Amount, 1, 40);
            Assert.True(sim.World.GetFill(s.Landing).Amt > 0);
            announced = null;
        };
        while (a.Job != null)
        {
            Assert.Equal(a.Working && a.WorkTimer > 0, a.EffectCell != null);
            if (a.EffectCell is { } cell)
            {
                swinging++;
                if (announced != null) Assert.Equal(announced, cell); // it does not wander during a swing
                announced = cell;
            }
            sim.Step();
        }
        Assert.InRange(scoops, 3, 8); // some of it slides off by itself
        Assert.True(swinging > 20 * scoops);
        Assert.Null(a.EffectCell);
    }

    [Fact]
    public void TheChoiceIsKeptUntilItBecomesImpossible()
    {
        var sim = Digger(out var a);
        var w = sim.World;
        var landings = new List<Int3>();
        sim.ScoopLanded += s => landings.Add(s.Landing);
        UntilAtWork(sim, a);
        var first = a.EffectCell!.Value;
        // Something is put there: now another place would be better, but it still goes there, on top.
        w.SetFill(first, w.Materials.Id("snow"), 255);
        sim.Step();
        Assert.Equal(first + Int3.Up, a.EffectCell);
        // A block in the way: it has to be somewhere else.
        w.SetSolid(first, w.Materials.Id("stone"));
        sim.Step();
        var second = a.EffectCell!.Value;
        Assert.NotEqual((first.X, first.Z), (second.X, second.Z));
        while (landings.Count == 0) sim.Step();
        Assert.Equal(second, landings[0]);
    }

    [Fact]
    public void TheChoiceIsSavedInTheMiddleOfASwing()
    {
        var straight = Digger(out var a);
        UntilAtWork(straight, a);
        var chosen = a.EffectCell!.Value;
        // What has been chosen could not be found out again from the world: others are lower now.
        straight.World.SetFill(chosen, straight.World.Materials.Id("snow"), 180);
        for (int i = 0; i < 3; i++) straight.Step();
        byte[] save = Saved(straight.World);
        var resumed = Load(save);
        Assert.Equal(save, Saved(resumed.World));
        Assert.Equal(a.EffectCell, resumed.Agents[0].EffectCell);
        for (int i = 0; i < 400; i++) { straight.Step(); resumed.Step(); }
        Assert.Equal(Saved(straight.World), Saved(resumed.World));
    }

    [Fact]
    public void AGamesOwnJobAnnouncesItsEffectToo()
    {
        var sim = NewSim(Floor());
        var hit = new List<Int3>();
        sim.Jobs.Register(new JobDef("throw")
        {
            Stance = JobStance.Anywhere,
            Effect = (_, _, job) => job.Target.Cell + Int3.Up,
            Complete = (_, _, job) => { hit.Add(job.EffectCell!.Value); return JobResult.Finished; },
        });
        var a = sim.Spawn("a", new(3, 1, 3));
        Int3? seen = null;
        sim.WorkStarted += (who, _) => seen = who.EffectCell;
        Assert.True(sim.OrderWork(a, "throw", new Int3(9, 1, 9)));
        while (a.Job != null) sim.Step();
        Assert.Equal(new Int3(9, 2, 9), seen);
        Assert.Equal(new Int3(9, 2, 9), Assert.Single(hit));
    }
}
