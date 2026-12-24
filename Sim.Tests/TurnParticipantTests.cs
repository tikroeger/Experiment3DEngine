using Sim;
using static Sim.Tests.EntityTestWorld;
using static Sim.Tests.AgentLeavingTests;

namespace Sim.Tests;

/// <summary>Who takes part in turn-based mode, joining and leaving a running round, and what the others do.</summary>
public class TurnParticipantTests
{
    private static Simulation Party(int count, out Agent[] all)
    {
        var sim = NewSim(Floor());
        all = Enumerable.Range(0, count).Select(i => sim.Spawn(((char)('a' + i)).ToString(), new(1 + 3 * i, 1, 1))).ToArray();
        return sim;
    }

    private static List<string> Log(Simulation sim)
    {
        var log = new List<string>();
        sim.TurnStarted += x => log.Add($"start {x.Name}");
        sim.TurnEnded += x => log.Add($"end {x.Name}");
        sim.RoundStarted += r => log.Add($"round {r}");
        return log;
    }

    private static void Run(Simulation sim, int ticks)
    {
        for (int i = 0; i < ticks; i++) sim.Step();
    }

    [Fact]
    public void OnlyTheChosenGetTurnsAndTheOthersStandStill()
    {
        var sim = Party(3, out var all);
        sim.OrderMove(all[1], new(4, 1, 12));
        Run(sim, 30);
        sim.EnterTurnMode(new[] { all[2], all[0] });
        Assert.Equal(new[] { all[0], all[2] }, sim.TurnOrder);
        Settle(sim); // the bystander finishes its step
        var cell = all[1].Cell;
        Assert.False(sim.OrderMove(all[1], new(4, 1, 12)));
        Assert.True(sim.OrderMove(all[0], new(1, 1, 6)));
        Settle(sim);
        Assert.Equal(cell, all[1].Cell);
        Assert.Same(all[1], sim.OccupantOf(cell)); // it holds its cell all the same
        sim.EndTurn();
        sim.EndTurn();
        Assert.Equal((2, all[0]), (sim.Round, sim.ActiveAgent));
        sim.LeaveTurnMode();
        Assert.True(sim.OrderMove(all[1], new(4, 1, 12)));

        sim.EnterTurnMode(a => a.Id != 0);
        Assert.Equal(new[] { all[1], all[2] }, sim.TurnOrder);
        sim.LeaveTurnMode();
        sim.EnterTurnMode(_ => true);
        Assert.Equal(all, sim.TurnOrder);
    }

    [Fact]
    public void AgentsJoinTheRunningRoundInTheirPlaceAndNotTwice()
    {
        var sim = Party(5, out var all);
        all[4].Initiative = 5;
        all[3].Initiative = 2;
        var log = Log(sim);
        sim.EnterTurnMode(new[] { all[0], all[2] });
        Assert.True(sim.JoinTurns(all[1]));
        Assert.True(sim.JoinTurns(all[4])); // first of those to come, though it would have been first of all
        Assert.True(sim.JoinTurns(all[3]));
        Assert.Equal(new[] { all[0], all[4], all[3], all[1], all[2] }, sim.TurnOrder);
        Assert.True(sim.LeaveTurns(all[0])); // its own turn
        Assert.False(sim.LeaveTurns(all[0]));
        Assert.Same(all[4], sim.ActiveAgent);
        Assert.False(sim.JoinTurns(all[0])); // has had its turn: next round
        Assert.True(sim.LeaveTurns(all[2])); // before it had its turn
        Assert.True(sim.JoinTurns(all[2]));
        for (int i = 0; i < 4; i++) sim.EndTurn();
        Assert.Equal(2, sim.Round);
        Assert.Equal(new[] { all[4], all[3], all[0], all[1], all[2] }, sim.TurnOrder);
        Assert.Equal(new[]
        {
            "round 1", "start a", "end a", "start e", "end e", "start d", "end d", "start b", "end b", "start c", "end c", "round 2", "start e",
        }, log);
    }

    [Fact]
    public void ARoundOfNobodyWaitsForSomebodyToJoin()
    {
        var sim = Party(2, out var all);
        var log = Log(sim);
        sim.EnterTurnMode(_ => false);
        Assert.Null(sim.ActiveAgent);
        Run(sim, 10);
        Assert.True(sim.JoinTurns(all[1]));
        Assert.Same(all[1], sim.ActiveAgent);
        Assert.True(sim.LeaveTurns(all[1]));
        Assert.Null(sim.ActiveAgent);
        Assert.Equal(new[] { "round 1", "start b", "end b", "round 2" }, log);
    }

    [Theory]
    [InlineData("round")]
    [InlineData("start")]
    [InlineData("end")]
    public void JoiningAndLeavingInsideATurnEventIsSafe(string when)
    {
        var sim = Party(3, out var all);
        bool done = false;
        void Swap()
        {
            if (done) return;
            done = true;
            sim.LeaveTurns(all[0]);
            sim.JoinTurns(all[2]);
        }
        var log = Log(sim);
        sim.RoundStarted += _ => { if (when == "round") Swap(); };
        sim.TurnStarted += _ => { if (when == "start") Swap(); };
        sim.TurnEnded += _ => { if (when == "end") Swap(); };
        sim.EnterTurnMode(new[] { all[0], all[1] });
        if (when == "end") sim.EndTurn();
        Assert.Same(all[1], sim.ActiveAgent);
        sim.EndTurn();
        Assert.Same(all[2], sim.ActiveAgent);
        sim.EndTurn();
        Assert.Equal((2, all[1]), (sim.Round, sim.ActiveAgent));
        Assert.Equal(log.Count(l => l.StartsWith("start")), log.Count(l => l.StartsWith("end")) + 1);
    }

    [Fact]
    public void BystandersWhoCarryOnMoveOnlyWhileSomebodyActs()
    {
        var sim = Party(2, out var all);
        sim.Bystanders = BystanderRule.CarryOn;
        sim.OrderMove(all[1], new(4, 1, 15));
        Run(sim, 20);
        double z = all[1].Z;
        sim.EnterTurnMode(new[] { all[0] });
        Run(sim, 50); // the player thinks
        Assert.Equal(z, all[1].Z);
        Assert.False(sim.ActionInProgress);
        int points = all[1].ActionPoints;
        Assert.True(sim.OrderMove(all[0], new(1, 1, 6)));
        Settle(sim);
        Assert.True(all[1].Z > z + 2);
        Assert.Equal(points, all[1].ActionPoints);
        Assert.True(sim.OrderMove(all[1], new(8, 1, 8))); // takes orders whoever's turn it is
        z = all[1].Z;

        // Joining, it finishes its step and goes by the rules of turns.
        Assert.True(sim.JoinTurns(all[1]));
        Settle(sim);
        Assert.False(sim.OrderMove(all[1], new(8, 1, 8)));
        Assert.Equal(all[1].Cell.X + 0.5, all[1].X);
        sim.EndTurn();
        Assert.True(sim.OrderMove(all[1], new(4, 1, 1)));
        Settle(sim);
        Assert.True(all[1].ActionPoints < all[1].MaxActionPoints);
        sim.LeaveTurns(all[1]);
        Assert.True(sim.OrderMove(all[1], new(4, 1, 15)));
        sim.Bystanders = BystanderRule.StandStill;
        Settle(sim);
        Assert.False(sim.OrderMove(all[1], new(4, 1, 15)));
    }

    [Fact]
    public void ParticipationIsSavedAndContinuesExactly()
    {
        Simulation Start()
        {
            var sim = Party(4, out var all);
            sim.Bystanders = BystanderRule.CarryOn;
            sim.OrderMove(all[3], new(10, 1, 20));
            sim.EnterTurnMode(new[] { all[0], all[1] });
            sim.OrderMove(all[0], new(1, 1, 5));
            Run(sim, 40);
            sim.LeaveTurns(all[0]);
            return sim;
        }
        void Later(Simulation sim)
        {
            sim.JoinTurns(sim.Agents[0]);
            sim.JoinTurns(sim.Agents[2]);
            sim.OrderMove(sim.ActiveAgent!, new(5, 1, 5));
            Run(sim, 100);
            sim.EndTurn();
            sim.OrderMove(sim.ActiveAgent!, new(12, 1, 5));
            Run(sim, 100);
            sim.EndTurn();
            Run(sim, 10);
        }
        var straight = Start();
        byte[] save = Saved(straight.World);
        var resumed = Load(save);
        Assert.Equal(save, Saved(resumed.World));
        Assert.Equal(BystanderRule.CarryOn, resumed.Bystanders);
        Later(straight);
        Later(resumed);
        Assert.Equal((2, "a"), (straight.Round, straight.ActiveAgent!.Name));
        Assert.Equal(Saved(straight.World), Saved(resumed.World));
    }

    [Theory]
    [InlineData(StepPhase.BeforeAgents)]
    [InlineData(StepPhase.AfterAgents)]
    public void ASystemMayHaveAgentsLeaveAndJoin(StepPhase phase)
    {
        var sim = Party(3, out var all);
        var log = Log(sim);
        bool inside = false;
        sim.TurnStarted += _ => Assert.False(inside); // only when the phase is over
        Action? next = null;
        sim.AddSystem("test", phase, 0, _ =>
        {
            inside = true;
            next?.Invoke();
            next = null;
            inside = false;
        });
        sim.EnterTurnMode(new[] { all[0], all[1] });
        next = () => sim.Despawn(all[0]);
        sim.Step();
        Assert.Same(all[1], sim.ActiveAgent);
        next = () => { sim.LeaveTurns(all[1]); sim.EndTurn(); };
        sim.Step();
        Assert.Null(sim.ActiveAgent);
        next = () => sim.JoinTurns(all[2]);
        sim.Step();
        Assert.Same(all[2], sim.ActiveAgent);
        Assert.Equal(new[] { "round 1", "start a", "end a", "start b", "end b", "round 2", "start c" }, log);
        // Between two rounds.
        next = () => { sim.Despawn(all[2]); Assert.False(sim.JoinTurns(all[1])); };
        sim.EndTurn();
        Assert.Equal((3, all[1]), (sim.Round, sim.ActiveAgent));
    }

    [Fact]
    public void AnEmptyRoundIsStillEmptyAfterLoading()
    {
        var sim = Party(2, out _);
        sim.EnterTurnMode(_ => false);
        var resumed = Load(Saved(sim.World));
        var log = Log(resumed);
        Assert.True(resumed.JoinTurns(resumed.Agents[1]));
        Assert.Equal(new[] { "start b" }, log);
    }
}
