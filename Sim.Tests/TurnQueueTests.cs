using Sim;
using static Sim.Tests.EntityTestWorld;
using static Sim.Tests.AgentLeavingTests;

namespace Sim.Tests;

/// <summary>What of a turn or round can wait to be done is bounded, by the calls that make it wait and by the loader alike.</summary>
public class TurnQueueTests
{
    private static Simulation Start(int agents = 3)
    {
        var sim = NewSim(Walled());
        for (int i = 0; i < agents; i++) sim.Spawn($"p{i}", new(3, 1, 4 + 4 * i));
        return sim;
    }

    private static Simulation Load(byte[] save) => AgentLeavingTests.Load(save, _ => { });

    private static byte[] Block(World w) => w.CollectState().Single(b => b.Key == "simulation.agents").Bytes;

    /// <summary>The agent block with two of its numbers changed. In front of them: used, mode, round, index, vacant, open.</summary>
    private static byte[] BlockWith(Simulation sim, int queued, int settle)
    {
        byte[] block = Block(sim.World);
        BitConverter.TryWriteBytes(block.AsSpan(12), queued);
        BitConverter.TryWriteBytes(block.AsSpan(16), settle);
        return block;
    }

    private static byte[] With(Simulation sim, int queued, int settle)
    {
        var blocks = sim.World.CollectState().Select(b => b.Key == "simulation.agents" ? (b.Key, b.Version, BlockWith(sim, queued, settle)) : b);
        return OldFormats.Write(sim.World, 5, blocks.ToArray());
    }

    [Fact]
    public void MoreEndedTurnsThanAgentsAreRefused()
    {
        var sim = Start();
        sim.EnterTurnMode();
        Assert.Equal(Block(sim.World), BlockWith(sim, 0, 0)); // these are the numbers meant
        foreach (int n in new[] { 4, 65_280, int.MaxValue, -1 })
            Assert.Throws<InvalidDataException>(() => Load(With(sim, n, 0)));

        var most = Load(With(sim, 3, 0));
        Assert.Equal(BlockWith(sim, 3, 0), Block(most.World));
        most.Step();
        Assert.Equal((2, 0), (most.Round, most.ActiveAgent!.Id)); // everybody's turn is over, once

        Assert.Throws<InvalidDataException>(() => Load(With(Start(), 1, 0))); // in real time no turn ends
    }

    [Fact]
    public void AVeryLongSettlingIsRefusedByTheSettingAndByTheLoader()
    {
        var sim = Start();
        sim.RoundSettleSteps = Simulation.MaxRoundSettleSteps;
        Assert.Throws<ArgumentOutOfRangeException>(() => sim.RoundSettleSteps = Simulation.MaxRoundSettleSteps + 1);
        Assert.Equal(Simulation.MaxRoundSettleSteps, sim.RoundSettleSteps);

        // The most there can be, as a system sees and saves it in the first of the steps.
        byte[]? save = null;
        sim.EnterTurnMode();
        sim.AddSystem("probe", StepPhase.BeforeAgents, 0, _ => save ??= Saved(sim.World));
        for (int i = 0; i < 3; i++) sim.EndTurn();
        var resumed = Load(save!);
        Assert.Equal(save, Saved(resumed.World));
        resumed.Step();
        Assert.Equal((2, 0), (resumed.Round, resumed.ActiveAgent!.Id));

        Load(With(sim, 0, Simulation.MaxRoundSettleSteps + 1));
        foreach (int n in new[] { Simulation.MaxRoundSettleSteps + 2, int.MaxValue, -1 })
            Assert.Throws<InvalidDataException>(() => Load(With(sim, 0, n)));
        Assert.Throws<InvalidDataException>(() => Load(With(Start(), 0, 1)));
    }

    /// <summary>Each place EndTurn is put off in: handlers before, in and after a turn, and a system.</summary>
    [Theory]
    [InlineData("ModeChanged")]
    [InlineData("RoundStarted")]
    [InlineData("TurnStarted")]
    [InlineData("TurnEnded")]
    [InlineData("WorkFailed")]
    [InlineData("System")]
    public void EndingTheTurnVeryOftenInOneEventEndsOneForEachAgent(string where)
    {
        var sim = Start();
        sim.Jobs.Register(new JobDef("wait") { Seconds = (_, _, _) => 100, Complete = (_, _, _) => JobResult.Finished });
        int ended = 0;
        bool done = false, armed = where is "ModeChanged" or "RoundStarted";
        var saves = new List<byte[]>();
        void Many(string at)
        {
            if (at != where || done || !armed) return;
            done = true;
            for (int i = 0; i < 100_000; i++) sim.EndTurn();
            saves.Add(Saved(sim.World));
            sim.Despawn(sim.Agents[^1]); // fewer agents than endings waiting
            saves.Add(Saved(sim.World));
        }
        sim.ModeChanged += _ => Many("ModeChanged");
        sim.RoundStarted += _ => Many("RoundStarted");
        sim.TurnStarted += _ => Many("TurnStarted");
        sim.TurnEnded += _ => { ended++; Many("TurnEnded"); };
        sim.WorkFailed += (_, _, _) => Many("WorkFailed");
        sim.AddSystem("many", StepPhase.BeforeAgents, 0, _ => Many("System"));

        sim.EnterTurnMode();
        armed = true;
        Assert.True(sim.OrderWork(sim.ActiveAgent!, "wait", sim.ActiveAgent!.Cell + new Int3(1, 0, 0)));
        sim.EndTurn();
        sim.Step();
        Assert.True(done);
        Assert.InRange(ended, 1, 6);
        Assert.InRange(sim.Round, 1, 3);
        Assert.NotNull(sim.ActiveAgent);

        Assert.Equal(2, saves.Count);
        foreach (byte[] save in saves)
        {
            var resumed = AgentLeavingTests.Load(save, s => s.Jobs.Register(new JobDef("wait") { Seconds = (_, _, _) => 100, Complete = (_, _, _) => JobResult.Finished }));
            Assert.Equal(save, Saved(resumed.World));
            resumed.Step();
            Assert.InRange(resumed.Round, 1, 3);
            Assert.NotNull(resumed.ActiveAgent);
        }
    }
}
