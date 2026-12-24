using Sim;
using static Sim.Tests.EntityTestWorld;
using static Sim.Tests.AgentLeavingTests;

namespace Sim.Tests;

/// <summary>
/// Timed work on a cell with nothing in it, as DESIGN.md section 23 shows it: throwing something
/// one carries. A JobDef does it as it is; the order holds the target, so the game keeps nothing.
/// </summary>
public class ThrowingAtACellTests
{
    private const double Range = 8;
    private static readonly Reason TooFar = new("too far");

    private static void Prepare(Simulation sim) => sim.Jobs.Register(new JobDef("throw")
    {
        Stance = JobStance.Anywhere, // from where one stands
        Cost = (_, agent, _) => new WorkCost(0.8 - 0.1 * agent.Initiative, 3 - agent.Initiative),
        Check = (s, agent, job, _) =>
        {
            if (job.With == null) return Reason.MissingItem;
            var (dx, dz) = (job.Target.Cell.X - agent.Cell.X, job.Target.Cell.Z - agent.Cell.Z);
            return dx * dx + dz * dz > Range * Range ? TooFar.Saying("nobody throws that far")
                : s.Entities.CanPlaceInCells(job.With.Def, job.Target.Cell) ? Reason.None : Reason.NoRoom;
        },
        Effect = (_, _, job) => job.Target.Cell, // for the view to aim at
        Complete = (s, _, job) => s.Entities.PlaceInCells(job.With!, job.Target.Cell) ? JobResult.Finished : JobResult.Failed(Reason.NoRoom),
        Done = (s, agent, job) => s.EmitNoise(Vec3d.CentreOf(job.Target.Cell), 11, agent),
    });

    private static (Simulation Sim, Agent Thrower, Entity Coin) Scene(bool inBag)
    {
        var sim = NewSim(Walled());
        Prepare(sim);
        var a = sim.Spawn("a", new(3, 1, 5));
        var coin = sim.Entities.Create("coin");
        if (inBag)
        {
            var bag = sim.Entities.Create("bag");
            sim.Entities.GiveTo(a, bag);
            sim.Entities.PutInto(bag, coin);
        }
        else sim.Entities.GiveTo(a, coin);
        return (sim, a, coin);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void SomethingCarriedIsThrownAtACell(bool turns, bool inBag)
    {
        var (sim, a, coin) = Scene(inBag);
        var target = new Int3(7, 1, 8);
        var told = new List<string>();
        sim.Entities.Changed += c => told.Add($"{c.Kind} {c.Entity} by {c.By}");
        sim.NoiseEmitted += n => told.Add($"noise at {n.Position.X},{n.Position.Z}");
        if (turns) sim.EnterTurnMode();

        Assert.Equal("nobody throws that far", sim.OrderWork(a, "throw", new Int3(20, 1, 8), coin).Why.Text);
        Assert.Equal(Reason.MissingItem, sim.OrderWork(a, "throw", target).Why);
        Assert.True(sim.OrderWork(a, "throw", target, coin));
        Assert.Equal(target, a.Job!.Target.Cell);
        Assert.Equal(new WorkCost(0.8, 3), a.Job.Cost);

        for (int i = 0; i < 20; i++) sim.Step();
        Assert.Equal(target, a.EffectCell);
        Assert.Equal(new Int3(3, 1, 5), a.Cell);
        Assert.Equal(Math.Atan2(4, 3), a.Facing, 6); // turned to it
        Assert.Equal(a.Id, sim.Entities.CarrierOf(coin));
        Assert.Equal(20 / 48.0, sim.WorkProgress(a), 6);

        byte[] save = Saved(sim.World);
        var resumed = Load(save, Prepare);
        Assert.Equal(target, resumed.Agents[0].Job!.Target.Cell);
        for (int i = 0; i < 60; i++)
        {
            sim.Step();
            resumed.Step();
            Assert.Equal(Saved(sim.World), Saved(resumed.World));
        }
        Assert.Null(a.Job);
        Assert.Same(coin, Assert.Single(sim.Entities.At(target)));
        Assert.Equal(target, resumed.Entities.Get(coin.Id)!.Cell);
        Assert.Equal(a.MaxActionPoints - (turns ? 3 : 0), a.ActionPoints);
        Assert.Equal(new[] { $"Moved {coin} by {a}", "noise at 7.5,8.5" }, told);
    }

    [Fact]
    public void WhatComesInBetweenLeavesItInHand()
    {
        var (sim, a, coin) = Scene(false);
        var target = new Int3(7, 1, 8);
        var failed = new List<Reason>();
        sim.WorkFailed += (_, _, why) => failed.Add(why);
        Assert.True(sim.OrderWork(a, "throw", target, coin));
        sim.Step();
        sim.World.SetSolid(target, sim.World.Materials.Id("stone")); // somebody walls it up
        for (int i = 0; i < 60; i++) sim.Step();
        Assert.True(sim.OrderWork(a, "throw", target + new Int3(0, 0, 1), coin));
        sim.Entities.PlaceInCells(coin, a.Cell); // or it is no longer in hand
        for (int i = 0; i < 60; i++) sim.Step();
        Assert.Equal(new[] { Reason.NoRoom, Reason.MissingItem }, failed);
        Assert.Equal(a.Cell, coin.Cell);

        sim.Entities.GiveTo(a, coin);
        sim.EnterTurnMode();
        a.ActionPoints = 2;
        Assert.Equal(Reason.NotEnoughPoints, sim.OrderWork(a, "throw", target + new Int3(0, 0, 1), coin).Why);
        a.Initiative = 1; // a better thrower
        Assert.True(sim.OrderWork(a, "throw", target + new Int3(0, 0, 1), coin));
        for (int i = 0; i < 60; i++) sim.Step();
        Assert.Equal(0, a.ActionPoints);
        Assert.Equal(target + new Int3(0, 0, 1), coin.Cell);
    }
}
