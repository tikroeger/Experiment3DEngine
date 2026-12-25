using Sim;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>What rolls and flies where movers are, and what rolls in a world where things fall.</summary>
public class RollingOnMoversTests
{
    private static World Floor(int size = 24)
    {
        var w = RollingTests.Empty();
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        return w;
    }

    private static Mover Add(Simulation sim, MoverBody body, Int3 from, Int3 to, Func<MoverSpec, MoverSpec>? with = null)
    {
        var spec = new MoverSpec("body", body, new MoverPoint[] { new(from, "from"), new(to, "to") });
        return sim.Movers.Add(with == null ? spec : with(spec)) ?? throw new InvalidOperationException("no room");
    }

    private static Entity Put(Simulation sim, string type, Int3 cell)
    {
        var e = sim.World.Entities.Create(type)!;
        Assert.True(sim.World.Entities.PlaceInCells(e, cell));
        return e;
    }

    [Fact]
    public void ABoulderWhoseFloorGoesFallsOnceAndOnlyAsSomethingThatRolls()
    {
        var w = Floor();
        w.SetSolidBox(new(4, 5, 4), new(4, 5, 4), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        sim.Falls.Enabled = true;
        var ball = Put(sim, "boulder", new(4, 6, 4));
        int fell = 0, landed = 0;
        sim.Falls.Started += _ => fell++;
        sim.Rolling.Happened += n => { if (n.Kind == RollNewsKind.Landed) landed++; };
        w.SetSolid(new(4, 5, 4), MaterialTable.Air);
        for (int i = 0; i < 300; i++) sim.Step();
        Assert.Equal((0, 1), (fell, landed));
        Assert.Equal(new Int3(4, 1, 4), ball.Cell);
    }

    [Fact]
    public void ABoulderRidesALiftAndLiesStillOnIt()
    {
        var sim = new Simulation(Floor());
        var lift = Add(sim, MoverBody.Platform(2, 2, sim.World.Materials.Id("wood")), new(6, 1, 5), new(6, 6, 5));
        MoverTestWorld.Until(sim, () => lift.InGrid);
        var ball = Put(sim, "boulder", lift.Deck0());
        sim.Movers.GoTo(lift, "to");
        for (int i = 0; i < 1200; i++)
        {
            sim.Step();
            Assert.Null(sim.Rolling.Of(ball));
        }
        Assert.Equal(lift.Deck0(), ball.Cell);
        Assert.True(ball.Cell.Y >= 6);
    }

    [Fact]
    public void AStoneBouncesOffAWallOnItsWay()
    {
        var sim = new Simulation(Floor());
        ushort stone = sim.World.Materials.Id("stone");
        var cells = new List<MoverCell>();
        for (int y = 0; y < 4; y++) for (int z = 0; z < 8; z++) cells.Add(new(new(0, y, z), stone));
        var wall = Add(sim, new MoverBody(cells), new(14, 1, 2), new(10, 1, 2), s => s with { Speed = 200 });
        sim.Movers.GoTo(wall, "to");
        MoverTestWorld.Until(sim, () => !wall.InGrid);
        double furthest = 0;
        var flight = sim.Flights.Launch("ball", new Vec3d(9.5, 3.2, 5.5), new Int3(20_000, 0, 0))!;
        var thing = flight.Thing;
        for (int i = 0; i < 25; i++)
        {
            sim.Step();
            foreach (var f in sim.Flights.All) furthest = Math.Max(furthest, f.Position.X);
        }
        Assert.InRange(furthest, 12.5, 14.01);
        MoverTestWorld.Until(sim, () => sim.Flights.Count == 0);
        Assert.True(thing.Cell.X < 14, $"{thing.Cell}");
    }

    /// <summary>A gate of thin walls holds the cells beside it only while it goes through them, so what rolls has to ask for its walls too.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    public void ABoulderDoesNotRollThroughAGateOnItsWay(int wait)
    {
        var w = Floor();
        ushort stone = w.Materials.Id("stone"), wood = w.Materials.Id("wood");
        w.SetSolidBox(new(0, 1, 4), new(20, 3, 4), stone);
        w.SetSolidBox(new(0, 1, 6), new(20, 3, 6), stone);
        var sim = new Simulation(w);
        var gate = Add(sim, new MoverBody(null, from y in Enumerable.Range(0, 4) select new MoverFace(new(0, y, 0), Axis.X, wood)), new(9, 1, 5), new(9, 6, 5), s => s with { Speed = 60 });
        MoverTestWorld.Until(sim, () => gate.InGrid);
        var ball = Put(sim, "boulder", new(3, 1, 5));
        sim.Movers.GoTo(gate, "to");
        MoverTestWorld.Until(sim, () => !gate.InGrid);
        for (int i = 0; i < wait; i++) sim.Step();
        Assert.True(sim.Rolling.Push(ball, new(1, 0, 0), 5000));
        int most = 0;
        for (int i = 0; i < 180; i++)
        {
            sim.Step();
            Assert.Equal((false, 1), (gate.InGrid, gate.Origin.Y));
            most = Math.Max(most, ball.Cell.X);
        }
        Assert.InRange(most, 6, 8);
    }

    [Fact]
    public void WhoKnowsATrapWalksRoundItOnTheWayToALift()
    {
        var w = Floor();
        w.SetSolidBox(new(12, 5, 0), new(20, 5, 20), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        Add(sim, MoverBody.Platform(2, 2, w.Materials.Id("wood")), new(10, 1, 5), new(10, 6, 5));
        sim.Traps.Add(TrapText.ReadTrap("trap pit every=1h area=5,1,3..5,1,7 avoid=never\nnoise 5,1,5 loudness=1\nend", default));
        var agent = sim.Spawn("a", new Int3(2, 1, 5));
        Assert.Equal(Reason.None, sim.OrderMove(agent, new Int3(14, 6, 5)).Why);
        MoverTestWorld.Until(sim, () =>
        {
            Assert.False(agent.Cell.X == 5 && agent.Cell.Z is >= 3 and <= 7, $"walked into it at {agent.Cell}");
            return agent.Cell == new Int3(14, 6, 5);
        });
    }

    [Theory]
    [InlineData(1), InlineData(2), InlineData(3), InlineData(4), InlineData(5), InlineData(6)]
    public void WithLiftsAndClosingWallsAGameLoadedInTheMiddleGoesOnTheSame(int seed)
    {
        var rng = new Random(seed);
        var a = Play(seed);
        for (int round = 0; round < 6; round++)
        {
            int ticks = rng.Next(1, 90);
            var b = MoverTestWorld.Load(MoverTestWorld.Save(a), RollingTests.Empty);
            for (int i = 0; i < ticks; i++) { a.Step(); b.Step(); }
            Assert.True(MoverTestWorld.Save(a).AsSpan().SequenceEqual(MoverTestWorld.Save(b)), $"round {round}");
            // Whatever has moved it: a thing is where its way says, from the middle of a step on in the next cell.
            foreach (var r in a.Rolling.All) Assert.Equal(r.Body.P >= FlightSim.UnitsPerCell / 2 && r.Body.Between ? r.Body.NextCell : r.Body.Cell, r.Thing.Cell);
            Act(a, rng);
        }
    }

    private static Simulation Play(int seed)
    {
        var w = Floor();
        ushort stone = w.Materials.Id("stone");
        var sim = new Simulation(w);
        Add(sim, MoverBody.Platform(3, 3, stone), new(4, 1, 4), new(4, 5, 4), s => s with { Schedule = MoverSchedule.BackAndForth });
        var cells = new List<MoverCell>();
        for (int y = 0; y < 3; y++) for (int z = 0; z < 6; z++) cells.Add(new(new(0, y, z), stone));
        sim.Movers.Add(new MoverSpec("wall", new MoverBody(cells), new MoverPoint[] { new(new(18, 1, 8), "from"), new(new(10, 1, 8), "to") })
            { Schedule = MoverSchedule.BackAndForth, OnAgent = MoverRule.PushOrCrush, OnEntity = MoverRule.PushOrCrush });
        var rng = new Random(seed * 77);
        for (int i = 0; i < 5; i++) Act(sim, rng);
        return sim;
    }

    private static void Act(Simulation sim, Random rng)
    {
        var at = new Int3(rng.Next(1, 20), rng.Next(1, 9), rng.Next(1, 20));
        var types = new[] { "boulder", "barrel", "rock" };
        var e = sim.World.Entities.Create(types[rng.Next(3)])!;
        if (!sim.World.Entities.PlaceInCells(e, at)) sim.World.Entities.Remove(e);
        foreach (var other in sim.World.Entities.All.ToArray())
            if (other.Def.Rolls != null && other.Placement == EntityPlacement.Cells && rng.Next(3) == 0)
                sim.Rolling.Push(other, new[] { new Int3(1, 0, 0), new Int3(-1, 0, 0), new Int3(0, 0, 1), new Int3(0, 0, -1) }[rng.Next(4)], rng.Next(500, 5000));
        sim.Flights.Launch("ball", new Vec3d(at.X + 0.5, 7.5, at.Z + 0.5), new Int3(rng.Next(-9000, 9000), 0, rng.Next(-9000, 9000)));
    }
}

internal static class MoverSpots
{
    /// <summary>The first cell of a mover's deck, where one stands.</summary>
    public static Int3 Deck0(this Mover m) => m.Origin + m.Deck[0];
}
