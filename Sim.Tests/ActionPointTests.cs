using Sim;
using static Sim.Tests.EntityTestWorld;
using static Sim.Tests.AgentLeavingTests;

namespace Sim.Tests;

/// <summary>Points a game takes and gives, and jobs that are too far away for one turn.</summary>
public class ActionPointTests
{
    private static Simulation Two(out Agent a, out Agent b)
    {
        var sim = NewSim(Floor());
        a = sim.Spawn("a", new(1, 1, 1));
        b = sim.Spawn("b", new(1, 1, 3));
        return sim;
    }

    [Fact]
    public void PointsAreTakenAndGivenWithinTheRules()
    {
        var sim = Two(out var a, out var b);
        int full = a.MaxActionPoints;
        Assert.True(sim.SpendActionPoints(a, 1000)); // real time: free
        Assert.False(sim.GrantActionPoints(a, 5));
        Assert.Equal(full, a.ActionPoints);
        sim.EnterTurnMode(new[] { a });
        Assert.True(sim.SpendActionPoints(a, 5));
        Assert.False(sim.SpendActionPoints(a, full - 4));
        Assert.Equal(full - 5, a.ActionPoints);
        Assert.True(sim.GrantActionPoints(a, 100));
        Assert.Equal(full + 95, a.ActionPoints);
        Assert.True(sim.GrantActionPoints(a, int.MaxValue));
        Assert.Equal(int.MaxValue, a.ActionPoints);
        Assert.False(sim.SpendActionPoints(b, 0)); // takes no turns
        Assert.False(sim.GrantActionPoints(b, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => sim.SpendActionPoints(a, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => sim.GrantActionPoints(a, -1));
        Load(Saved(sim.World));
        sim.EndTurn();
        Assert.Equal(full, a.ActionPoints);
        sim.TakeOut(a);
        Assert.False(sim.SpendActionPoints(a, 1) || sim.GrantActionPoints(a, 1));
    }

    [Fact]
    public void SpendingOnTheWayShortensTheWay()
    {
        var sim = Two(out var a, out var b);
        sim.EnterTurnMode();
        Assert.True(sim.OrderMove(a, new(6, 1, 1)));
        for (int i = 0; i < 5; i++) sim.Step();
        Assert.Equal(a.MaxActionPoints - 2, a.ActionPoints);
        Assert.True(sim.SpendActionPoints(a, a.ActionPoints - 5));
        Settle(sim);
        Assert.Equal((new Int3(4, 1, 1), 1), (a.Cell, a.ActionPoints)); // one step paid, two more for 4 of the 5
        sim.EndTurn();
        sim.EndTurn();
        // Passing through a cell somebody holds it cannot stop there.
        sim.Teleport(b, new(5, 1, 1));
        Assert.True(sim.OrderMove(a, new(7, 1, 1)));
        int points = a.ActionPoints;
        Assert.Equal(b.Cell, a.Path![a.Next]);
        Assert.False(sim.SpendActionPoints(a, points));
        Assert.Equal(points, a.ActionPoints);
        Assert.True(sim.SpendActionPoints(a, points - 2));
        Settle(sim);
        Assert.Equal((new Int3(6, 1, 1), 0), (a.Cell, a.ActionPoints));
    }

    [Fact]
    public void AJobTooFarAwayIsWalkedTowardsAndDoneInALaterTurn()
    {
        var sim = Two(out var a, out _);
        var chest = sim.Entities.Spawn("chest", new(20, 1, 1))!;
        var failed = new List<Reason>();
        sim.WorkFailed += (_, _, why) => failed.Add(why);
        sim.EnterTurnMode();
        int turns = 1;
        for (; !chest.IsOpen && turns < 10; turns++)
        {
            Assert.True(sim.OrderInteract(a, chest, VerbNames.Open));
            Settle(sim);
            Assert.Null(a.Job);
            if (turns == 1) Assert.Equal(new Int3(1 + a.MaxActionPoints / 2, 1, 1), a.Cell);
            sim.EndTurn();
            sim.EndTurn();
        }
        Assert.True(chest.IsOpen);
        Assert.All(failed, why => Assert.Equal(Reason.NotEnoughPoints, why));
        Assert.Equal(turns - 2, failed.Count);

        // Not even a step: refused.
        a.ActionPoints = 1;
        Assert.Equal(Reason.NotEnoughPoints, sim.OrderInteract(a, sim.Entities.Spawn("chest", new(3, 1, 1))!, VerbNames.Open).Why);
    }

    [Fact]
    public void WhereThereIsNoWayOrNoRoomTheJobIsRefused()
    {
        var w = Walled();
        var sim = NewSim(w);
        var a = sim.Spawn("a", new(3, 1, 3));
        var b = sim.Spawn("b", new(3, 1, 9));
        w.SetFace(new(WallX, 1, DoorZ), Axis.X, w.Materials.Id("brick"));
        w.SetFace(new(WallX, 2, DoorZ), Axis.X, w.Materials.Id("brick"));
        var beyond = w.Entities.Spawn("chest", new(15, 1, 5))!;
        sim.Jobs.Register(new JobDef("stand") { Stance = JobStance.On, Complete = (_, _, _) => JobResult.Finished });
        sim.EnterTurnMode();
        Assert.Equal(Reason.Unreachable, sim.OrderInteract(a, beyond, VerbNames.Open).Why);
        Assert.Equal(Reason.Occupied, sim.OrderWork(a, "stand", b.Cell).Why);
        Assert.Equal(Reason.Unreachable, sim.OrderWork(a, "stand", beyond.Cell).Why);
        Assert.Equal(a.MaxActionPoints, a.ActionPoints);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AShortenedWayIsSavedAndGoesOnInRealTime(bool leave)
    {
        var straight = Two(out var a, out _);
        var chest = straight.Entities.Spawn("chest", new(20, 1, 1))!;
        straight.EnterTurnMode();
        Assert.True(straight.OrderInteract(a, chest, VerbNames.Open));
        for (int i = 0; i < 30; i++) straight.Step();
        byte[] save = Saved(straight.World);
        var resumed = Load(save);
        Assert.Equal(save, Saved(resumed.World));
        foreach (var sim in new[] { straight, resumed })
        {
            if (leave) sim.LeaveTurnMode();
            for (int i = 0; i < 600; i++) sim.Step();
            Assert.Null(sim.Agents[0].Job);
        }
        Assert.Equal(leave, chest.IsOpen);
        Assert.Equal(Saved(straight.World), Saved(resumed.World));
    }
}
