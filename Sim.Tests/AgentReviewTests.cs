using Sim;
using static Sim.Tests.EntityTestWorld;
using static Sim.Tests.AgentLeavingTests;

namespace Sim.Tests;

/// <summary>Cases a review of agents, turns and jobs found.</summary>
public class AgentReviewTests
{
    private static void Run(Simulation sim, int steps)
    {
        for (int i = 0; i < steps; i++) sim.Step();
    }

    /// <summary>What the steps of a turn cost stayed behind when the path was shortened in real time, and such a file does not load.</summary>
    [Theory]
    [InlineData("stop")]
    [InlineData("target gone")]
    [InlineData("work anywhere")]
    [InlineData("rule changes")]
    public void ASaveOfABystanderWhoWasStoppedLoads(string how)
    {
        var sim = NewSim(Floor());
        var a = sim.Spawn("a", new(3, 1, 5));
        sim.Spawn("b", new(3, 1, 9));
        sim.Jobs.Register(new JobDef("x") { Stance = JobStance.Anywhere, Complete = (_, _, _) => JobResult.Finished });
        if (how != "rule changes") sim.Bystanders = BystanderRule.CarryOn;
        sim.EnterTurnMode();
        Assert.Same(a, sim.ActiveAgent);
        Assert.True(sim.OrderMove(a, new(8, 1, 5)));
        Run(sim, 5);
        sim.LeaveTurns(a);
        Assert.True(a.Moving);
        if (how == "rule changes") sim.Bystanders = BystanderRule.CarryOn;

        if (how == "work anywhere") Assert.True(sim.OrderWork(a, "x", new Int3(1, 1, 1)));
        else if (how == "target gone")
        {
            var chest = sim.Entities.Spawn("chest", new(12, 1, 5))!;
            Assert.True(sim.OrderInteract(a, chest, VerbNames.Open));
            sim.Entities.Remove(chest);
        }
        else sim.Stop(a);

        byte[] save = Saved(sim.World);
        Assert.Equal(save, Saved(Load(save).World));
    }

    [Theory]
    [InlineData("face")]
    [InlineData("solid")]
    [InlineData("floor gone")]
    [InlineData("snow")]
    public void OneThatWaitedDoesNotWalkIntoWhatWasBuiltMeanwhile(string what)
    {
        var w = Floor();
        var sim = NewSim(w);
        sim.ThawColumns = 0;
        var ally = sim.Spawn("ally", new(7, 1, 5));
        var a = sim.Spawn("a", new(5, 1, 5));
        ushort stone = w.Materials.Id("stone");
        for (int x = 4; x <= 9; x++)
            for (int y = 1; y <= 3; y++)
            {
                w.SetSolid(new(x, y, 4), stone);
                w.SetSolid(new(x, y, 6), stone);
            }
        Assert.True(sim.OrderMove(a, new(9, 1, 5)));
        for (int i = 0; i < 100 && !a.Waiting; i++) sim.Step();
        Assert.True(a.Waiting);
        Assert.Equal(new Int3(6, 1, 5), a.Cell);

        sim.TakeOut(ally);
        for (int y = 1; y <= 3; y++)
        {
            if (what == "face") w.SetFace(new(7, y, 5), Axis.X, stone);
            if (what == "solid") w.SetSolid(new(7, y, 5), stone);
        }
        if (what == "floor gone") w.SetSolid(new(7, 0, 5), 0);
        if (what == "snow") w.SetFill(new(7, 1, 5), w.Materials.Id("snow"), 255);
        Assert.False(Nav.CanStep(w, new(6, 1, 5), new(7, 1, 5)));
        for (int i = 0; i < 400; i++)
        {
            sim.Step();
            Assert.True(a.Cell != new Int3(7, 1, 5), $"walked through {what}"); // round the outside is fine
        }
    }

    [Fact]
    public void OneThatWaitedGoesRoundWhatWasBuiltMeanwhile()
    {
        var w = Floor();
        var sim = NewSim(w);
        sim.Spawn("ally", new(7, 1, 5));
        var a = sim.Spawn("a", new(5, 1, 5));
        Assert.True(sim.OrderMove(a, new(9, 1, 5)));
        for (int i = 0; i < 100 && !a.Waiting; i++) sim.Step();
        Assert.True(a.Waiting);
        for (int y = 1; y <= 3; y++) w.SetFace(new(7, y, 5), Axis.X, w.Materials.Id("stone"));
        for (int i = 0; i < 400 && a.Moving; i++) sim.Step();
        Assert.Equal(new Int3(9, 1, 5), a.Cell);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LeavingTurnModeWhenTheJobOfAnEndingTurnFailsStillTellsTheTurnIsOver(bool andBack)
    {
        var sim = NewSim(Floor());
        var a = sim.Spawn("a", new(5, 1, 5));
        sim.Jobs.Register(new JobDef("dance") { Seconds = (_, _, _) => 5, Complete = (_, _, _) => JobResult.Finished });
        var log = new List<string>();
        sim.TurnStarted += _ => log.Add("start");
        sim.TurnEnded += _ => log.Add("end");
        sim.ModeChanged += m => log.Add(m.ToString());
        sim.EnterTurnMode();
        Assert.True(sim.OrderWork(a, "dance", new Int3(6, 1, 5)));
        sim.WorkFailed += (_, _, _) =>
        {
            sim.LeaveTurnMode();
            if (andBack) sim.EnterTurnMode();
        };
        sim.EndTurn();
        var once = new[] { "TurnBased", "start", "end", "RealTime" };
        Assert.Equal(andBack ? once.Concat(new[] { "TurnBased", "start" }) : once, log);
        sim.EndTurn();
        Assert.Equal(andBack ? 2 : 1, log.Count(x => x == "end"));
    }

    [Fact]
    public void WhenAllWereTakenOutAndOneIsBroughtBackTheNextRoundBegins()
    {
        var sim = NewSim(Floor());
        var a = sim.Spawn("a", new(5, 1, 5));
        var b = sim.Spawn("b", new(7, 1, 5));
        sim.EnterTurnMode();
        sim.TakeOut(a);
        sim.TakeOut(b);
        int round = sim.Round;
        Run(sim, 5);
        Assert.Equal(round, sim.Round); // nobody there, nothing happens
        sim.BringBack(a);
        var copy = Load(Saved(sim.World));
        sim.Step();
        copy.Step();
        Assert.Same(a, sim.ActiveAgent);
        Assert.Equal(round + 1, sim.Round);
        Assert.Equal(Saved(sim.World), Saved(copy.World));
        sim.BringBack(b);
        Run(sim, 5);
        Assert.Same(a, sim.ActiveAgent); // the other one waits for its round
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OneSpawnedIntoAnEmptyRoundGetsATurn(bool neverAnybody)
    {
        var sim = NewSim(Floor());
        var a = neverAnybody ? null : sim.Spawn("a", new(5, 1, 5));
        sim.EnterTurnMode();
        if (a != null) sim.Despawn(a);
        var b = sim.Spawn("b", new(7, 1, 5));
        Assert.Null(sim.ActiveAgent); // the game sets it up first
        b.MaxActionPoints = 7;
        sim.Step();
        Assert.Same(b, sim.ActiveAgent);
        Assert.Equal(7, b.ActionPoints);
    }

    [Fact]
    public void WhatBystandersDoIsSavedBeforeThereAreAgents()
    {
        var sim = NewSim(Floor());
        sim.Bystanders = BystanderRule.CarryOn;
        Assert.Equal(BystanderRule.CarryOn, Load(Saved(sim.World)).Bystanders);
    }

    [Fact]
    public void PointsSpentWhenWorkStartsDoNotGoBelowNothing()
    {
        var sim = NewSim(Floor());
        var a = sim.Spawn("a", new(5, 1, 5));
        int done = 0;
        Reason why = default;
        sim.Jobs.Register(new JobDef("snap") { Seconds = (_, _, _) => 0, ActionPoints = (_, _, _) => 5, Complete = (_, _, _) => { done++; return JobResult.Finished; } });
        sim.WorkStarted += (x, _) => sim.SpendActionPoints(x, x.ActionPoints - 1);
        sim.WorkFailed += (_, _, r) => why = r;
        sim.EnterTurnMode();
        Assert.True(sim.OrderWork(a, "snap", new Int3(6, 1, 5)));
        Run(sim, 3);
        Assert.Equal((1, 0, Reason.NotEnoughPoints), (a.ActionPoints, done, why));
    }

    [Fact]
    public void SystemsAreNotRunInsideOneAnother()
    {
        var sim = NewSim(Floor());
        sim.Spawn("a", new(5, 1, 5));
        int depth = 0, most = 0, first = 0, second = 0, started = 0;
        sim.AddSystem("one", StepPhase.BeforeAgents, 0, _ =>
        {
            most = Math.Max(most, ++depth);
            if (first++ == 0) sim.EnterTurnMode();
            depth--;
        });
        sim.AddSystem("two", StepPhase.BeforeAgents, 1, _ => second++);
        sim.TurnStarted += _ => { if (started++ < 1) sim.EndTurn(); };
        sim.Step();
        Assert.Equal((1, first), (most, second));
        Assert.Equal((2, 2), (started, sim.Round)); // the turn did end, after the phase
    }
}
