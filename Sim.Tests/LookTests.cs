using Sim;
using Sim.Ai;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>Somebody turns to a cell, a thing or a person without walking (<see cref="Simulation.OrderLook"/>).</summary>
public class LookTests
{
    private const double North = Math.PI, East = Math.PI / 2, South = 0, West = -Math.PI / 2;

    private static World NewWorld() => new(MaterialTable.CreateDefault(), RollingTests.RollingDefs());

    private static Simulation Field(int size = 16)
    {
        var w = NewWorld();
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        return new Simulation(w);
    }

    private static void Run(Simulation sim, int ticks) { for (int i = 0; i < ticks; i++) sim.Step(); }

    private static void Faces(double angle, Agent a) => Assert.True(Math.Abs(Math.IEEERemainder(angle - a.Facing, 2 * Math.PI)) < 0.01, $"{a.Facing} and not {angle}");

    [Fact]
    public void TheyTurnAtOnceAndSetOutAsUsual()
    {
        var sim = Field();
        var a = sim.Spawn("a", new(5, 1, 5));
        foreach (var (cell, angle) in new[] { (new Int3(5, 1, 1), North), (new Int3(9, 4, 5), East), (new Int3(5, 1, 9), South), (new Int3(0, 1, 5), West) })
        {
            Assert.True(sim.OrderLook(a, cell).Accepted);
            Faces(angle, a);
            Run(sim, 10);
            Faces(angle, a);
            Assert.Equal(new Int3(5, 1, 5), a.Cell);
        }
        // Right above them there is no direction.
        sim.OrderLook(a, new Int3(5, 3, 5));
        Faces(West, a);
        sim.OrderLook(a, new Int3(5, 1, 1));
        sim.OrderMove(a, new(9, 1, 5));
        Run(sim, 200);
        Faces(East, a);
        Assert.Null(a.Look);
    }

    [Fact]
    public void ToldOnTheWayTheyTurnWhenTheyArrive()
    {
        var sim = Field();
        var a = sim.Spawn("a", new(2, 1, 5));
        sim.OrderMove(a, new(9, 1, 5));
        Run(sim, 20);
        sim.OrderLook(a, new Int3(9, 1, 1));
        Run(sim, 10);
        Faces(East, a);
        Run(sim, 200);
        Assert.Equal(new Int3(9, 1, 5), a.Cell);
        Faces(North, a);
    }

    [Fact]
    public void HeldItLastsWhileTheyWalkAndFollowsWhatMoves()
    {
        var sim = Field();
        var (a, b) = (sim.Spawn("a", new(2, 1, 5)), sim.Spawn("b", new(2, 1, 10)));
        sim.OrderLook(a, b, hold: true);
        Faces(South, a);
        sim.OrderMove(a, new(9, 1, 5));
        for (int i = 0; i < 200; i++)
        {
            sim.Step();
            Faces(Math.Atan2(b.X - a.X, b.Z - a.Z), a);
        }
        sim.OrderMove(b, new(14, 1, 5));
        Run(sim, 300);
        Faces(East, a);
        sim.LookAhead(a);
        Faces(East, a);
        sim.OrderMove(a, new(9, 1, 2));
        Run(sim, 100);
        Faces(North, a);
    }

    [Fact]
    public void TheyLookAwayFromTheirWorkAndGoOnWithIt()
    {
        var sim = Field();
        var altar = sim.Entities.Spawn("altar", new(6, 1, 5))!;
        var a = sim.Spawn("a", new(5, 1, 5));
        Assert.True(sim.OrderInteract(a, altar, "pray").Accepted); // lasts a second
        Run(sim, 20);
        Assert.True(a.Working);
        Faces(East, a);
        sim.OrderLook(a, new Int3(1, 1, 5));
        Run(sim, 20);
        Assert.True(a.Working);
        Faces(West, a);
        int done = 0;
        sim.Interacted += (_, _, _) => done++;
        Run(sim, 60);
        Assert.False(a.Working);
        Assert.Equal(1, done);
    }

    [Fact]
    public void AThingInTheAirIsFollowedAndOneThatIsGoneIsForgotten()
    {
        var sim = Field();
        var a = sim.Spawn("a", new(8, 1, 12));
        var ball = sim.Flights.Launch("ball", new Vec3d(1.5, 4, 5.5), new Int3(8000, 2000, 0))!.Thing;
        Assert.True(sim.OrderLook(a, ball).Accepted);
        double first = a.Facing;
        for (int i = 0; i < 40; i++)
        {
            sim.Step();
            if (sim.Flights.Of(ball) is not { } flight) break;
            Assert.True(Math.Abs(Math.IEEERemainder(Math.Atan2(flight.Position.X - a.X, flight.Position.Z - a.Z) - a.Facing, 2 * Math.PI)) < 0.1);
        }
        Assert.NotEqual(first, a.Facing);
        sim.Entities.Remove(ball);
        sim.Step();
        Assert.Null(a.Look);
        Assert.Equal(Reason.TargetGone, sim.OrderLook(a, ball).Why);
        Assert.Equal(Reason.Refused, sim.OrderLook(a, a).Why);
        // What somebody carries is where they are.
        var b = sim.Spawn("b", new(12, 1, 12));
        var coin = sim.Entities.Create("coin");
        sim.Entities.GiveTo(b, coin);
        sim.OrderLook(a, coin);
        Faces(East, a);
    }

    [Fact]
    public void WhatTheyNoticeGoesWithIt()
    {
        var sim = Field();
        var npcs = sim.EnableNpcs(1);
        var guard = npcs.Add(sim.Spawn("g", new(8, 1, 8)), new NpcArchetype { Name = "guard", Behaviours = new Behaviour[] { new Idle { Post = new(8, 1, 8), Facing = North } } });
        guard.Agent.Team = 1; // (the player's own are not led by their brains)
        var a = sim.Spawn("a", new(8, 1, 13));
        Run(sim, 60);
        Faces(North, guard.Agent);
        Assert.False(Seen());
        sim.OrderLook(guard.Agent, new Int3(8, 1, 12));
        Run(sim, 60);
        Faces(South, guard.Agent); // though its post says north
        Assert.True(Seen());

        bool Seen() => guard.NoticeabilityOf(a) > 0;
    }

    [Fact]
    public void InTurnsItCostsNothingAndNobodyHasToBeOnTurn()
    {
        var sim = Field();
        var (a, b) = (sim.Spawn("a", new(2, 1, 5)), sim.Spawn("b", new(2, 1, 10)));
        sim.EnterTurnMode();
        int points = b.ActionPoints;
        Assert.True(sim.OrderLook(b, new Int3(9, 1, 10)).Accepted);
        Assert.True(sim.OrderLook(a, new Int3(9, 1, 5)).Accepted);
        Run(sim, 5);
        Faces(East, a);
        Faces(East, b);
        Assert.Equal(points, b.ActionPoints);
        Assert.False(sim.ActionInProgress);
    }

    [Fact]
    public void SavedAtAnyMomentItGoesOnTheSame()
    {
        for (int at = 0; at < 160; at += 9)
        {
            var sim = Field();
            var (a, b, c) = (sim.Spawn("a", new(2, 1, 5)), sim.Spawn("b", new(2, 1, 10)), sim.Spawn("c", new(12, 1, 12)));
            sim.OrderMove(a, new(9, 1, 5));
            sim.OrderMove(b, new(12, 1, 3));
            sim.OrderLook(a, new Int3(2, 1, 1));
            sim.OrderLook(b, a, hold: true);
            sim.OrderLook(c, b);
            Run(sim, at);
            var other = MoverTestWorld.Load(MoverTestWorld.Save(sim), NewWorld);
            Assert.Equal(sim.Agents.Select(x => x.Look), other.Agents.Select(x => x.Look));
            for (int i = 0; i < 200; i++)
            {
                sim.Step();
                other.Step();
                Assert.Equal(sim.Agents.Select(x => x.Facing), other.Agents.Select(x => x.Facing));
            }
            Assert.Equal(MoverTestWorld.Save(sim), MoverTestWorld.Save(other));
        }
    }

    [Fact]
    public void WhoIsNotToldAnythingPaysNothing()
    {
        var sim = Field();
        var a = sim.Spawn("a", new(2, 1, 5));
        Assert.DoesNotContain(sim.World.CollectState(), b => b.Key == "simulation.looks");
        sim.OrderLook(a, new Int3(2, 1, 1));
        Assert.Contains(sim.World.CollectState(), b => b.Key == "simulation.looks");
        Run(sim, 5);
        Assert.Equal(0, Allocations.Of(() => Run(sim, 60)));
        sim.LookAhead(a);
        Run(sim, 5);
        Assert.DoesNotContain(sim.World.CollectState(), b => b.Key == "simulation.looks");
    }
}
