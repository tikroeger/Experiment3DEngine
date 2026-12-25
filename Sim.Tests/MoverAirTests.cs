using Sim;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>Gas and heat around bodies on the move: their thin walls, floors and half blocks hold gas back all the way, as they do at a stop.</summary>
public class MoverAirTests
{
    private const int Bottom = 6, Top = 16;

    private static World Empty()
    {
        var w = new World(Floor(1).Materials, Floor(1).EntityDefs) { AmbientTemperature = 10 };
        w.Materials.Add(new("even", MaterialKind.Gas, 1, 1, 1) { Dissipation = 0 }); // neither rises nor sinks, and is never lost
        return w;
    }

    /// <summary>A closed shaft of 2 by 2 cells in rock, with gas below a body that goes up and down in it.</summary>
    private static (Simulation Sim, Mover Lift) Shaft(Func<ushort, MoverBody> body, int speed = 300)
    {
        var w = Empty();
        w.SetSolidBox(new(0, 0, 0), new(6, 21, 6), w.Materials.Id("stone"));
        w.SetSolidBox(new(2, 1, 2), new(3, 20, 3), 0);
        var sim = new Simulation(w);
        var lift = sim.Movers.Add(new MoverSpec("lift", body(w.Materials.Id("wood")), new MoverPoint[] { new(new(2, Bottom, 2), "down"), new(new(2, Top, 2), "up") }) { Speed = speed })!;
        for (int y = 1; y < Bottom; y++)
        for (int i = 0; i < 4; i++) w.SetGas(new(2 + i % 2, y, 2 + i / 2), w.Materials.Id("even"), 200);
        return (sim, lift);
    }

    /// <summary>How much gas there is below a height and from there on. The cells tell whole units, so the sum is a little uncertain.</summary>
    private static (int Below, int Above) Gas(World w, int height)
    {
        int below = 0, above = 0;
        foreach (var (c, _, amount) in w.GasCells())
            if (c.Y < height) below += amount; else above += amount;
        return (below, above);
    }

    private static void AssertAllBelow(World w, Mover lift)
    {
        var (below, above) = Gas(w, lift.Origin.Y);
        Assert.True(above == 0 && below is > 3900 and <= 4000, $"{below} below and {above} above {lift.Position}");
    }

    private static MoverBody HalfBlocks(ushort material) =>
        new(from i in Enumerable.Range(0, 4) select new MoverCell(new(i % 2, 0, i / 2), material, CellShape.Slab));

    [Theory, InlineData(false), InlineData(true)]
    public void GasStaysUnderADeckAllTheWayUp(bool halfBlocks)
    {
        var (sim, lift) = Shaft(m => halfBlocks ? HalfBlocks(m) : MoverBody.Platform(2, 2, m));
        Assert.True(sim.Movers.GoTo(lift, "up"));
        int moving = 0;
        while (!(lift.InGrid && lift.Origin.Y == Top))
        {
            sim.Step();
            AssertAllBelow(sim.World, lift);
            if (!lift.InGrid) moving++;
        }
        Assert.True(moving > 1500);
        Assert.True(sim.World.GetGas(new(2, Top - 1, 2), sim.World.Materials.Id("even")) > 0); // it has come after
        Assert.True(sim.Movers.Remove(lift));
        for (int i = 0; i < 300; i++) sim.Step();
        Assert.True(Gas(sim.World, Top).Above > 0); // nothing is there any more to hold it
    }

    /// <summary>It stops between two stops and goes on again, and the game is saved and loaded in the middle of all that. (Downwards it would go through the gas: a body on its way moves none.)</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void GasStaysUnderADeckThatStopsAndStartsAndIsLoaded(bool halfBlocks)
    {
        var (sim, lift) = Shaft(m => halfBlocks ? HalfBlocks(m) : MoverBody.Platform(2, 2, m), speed: 700);
        var other = Load(Save(sim), Empty);
        sim.Movers.GoTo(lift, "up");
        other.Movers.GoTo(other.Movers.Find("lift")!, "up");
        int still = 0;
        for (int i = 0; i < 1500; i++)
        {
            foreach (var s in new[] { sim, other })
            {
                var m = s.Movers.Find("lift")!;
                switch (i % 170)
                {
                    case 40: s.Movers.Stop(m); break;
                    case 90: s.Movers.Start(m); break;
                }
                s.Step();
                AssertAllBelow(s.World, m);
                if (!m.InGrid && i % 170 is > 60 and < 90) still++;
            }
            if (i % 47 != 0) continue;
            var file = Save(other);
            Assert.Equal(Save(sim), file);
            // Into the same world, which has a body of its own on the way, or into a new one.
            if (i % 2 == 0) WorldSerializer.LoadInto(other.World, new MemoryStream(file));
            else other = Load(file, Empty);
        }
        Assert.True(still > 100);
    }

    /// <summary>A thin wall across a corridor goes along it, from one chunk into the next, and the gas stays on its side.</summary>
    [Fact]
    public void GasStaysBehindAWallThatGoesAlongACorridor()
    {
        var w = Empty();
        ushort even = w.Materials.Id("even"), wood = w.Materials.Id("wood");
        w.SetSolidBox(new(0, 0, 0), new(40, 5, 4), w.Materials.Id("stone"));
        w.SetSolidBox(new(1, 1, 1), new(39, 2, 2), 0);
        var sim = new Simulation(w);
        var wall = sim.Movers.Add(new MoverSpec("wall", new MoverBody(null, from y in Enumerable.Range(0, 2) from z in Enumerable.Range(0, 2) select new MoverFace(new(0, y, z), Axis.X, wood)),
            new MoverPoint[] { new(new(12, 1, 1), "a"), new(new(20, 1, 1), "b") }) { Speed = 400 })!;
        for (int x = 1; x < 12; x++) w.SetGas(new(x, 1, 1), even, 200);
        sim.Movers.GoTo(wall, "b");
        for (int i = 0; i < 3000 && !(wall.InGrid && wall.Origin.X == 20); i++)
        {
            sim.Step();
            foreach (var (c, _, _) in w.GasCells()) Assert.True(c.X < wall.Origin.X, $"gas at {c}, wall at {wall.Origin} in tick {i}");
        }
        Assert.Equal(20, wall.Origin.X);
    }

    /// <summary>
    /// Heat goes through a body on the way as through air, and full blocks do not hold gas back between two
    /// stops: that is how it was before gas and heat went by rows, and saves of games depend on it.
    /// </summary>
    [Fact]
    public void HeatAndFullBlocksOnTheWayAreAsTheyWere()
    {
        var (sim, lift) = Shaft(m => MoverBody.Platform(2, 2, m));
        for (int i = 0; i < 4; i++) sim.World.SetTemperature(new(2 + i % 2, Bottom - 1, 2 + i / 2), 300);
        sim.Movers.GoTo(lift, "up");
        Until(sim, () => !lift.InGrid);
        Run(sim, 60);
        Assert.False(lift.InGrid);
        Assert.True(sim.World.GetTemperature(new(2, lift.Origin.Y + 1, 2)) > 12);

        (sim, lift) = Shaft(m => new MoverBody(from i in Enumerable.Range(0, 4) select new MoverCell(new(i % 2, 0, i / 2), m)));
        Run(sim, 60);
        Assert.Equal(0, Gas(sim.World, Bottom).Above); // at the stop it is a floor
        sim.Movers.GoTo(lift, "up");
        Run(sim, 400);
        Assert.False(lift.InGrid);
        Assert.True(Gas(sim.World, lift.Origin.Y + 1).Above > 0);
    }

    /// <summary>
    /// The passes for gas and heat ask what is on a face only where the map says there is something. So it must name each
    /// face that holds anything back, whether a door or a body on its way, whatever comes and goes on it.
    /// </summary>
    [Fact]
    public void TheMapOfFacesKnowsBodiesOnTheMoveAndDoors()
    {
        var random = new Random(4);
        for (int round = 0; round < 3; round++)
        {
            var w = Floor(24);
            ushort wood = w.Materials.Id("wood");
            var sim = new Simulation(w);
            for (int i = 0; i < 3; i++)
            {
                var at = new Int3(2 + 7 * i, 1, 10 + random.Next(5));
                var body = i == 0 ? round == 1 ? HalfBlocks(wood) : MoverBody.Platform(3, 3, wood) : MoverBody.Cabin(new(3, 2, 3), wood, wood);
                Assert.NotNull(sim.Movers.Add(new MoverSpec("m" + i, body, new MoverPoint[] { new(at, "a", 5), new(at + (i == 1 ? new Int3(0, 0, 5) : new Int3(0, 14, 0)), "b", 5) })
                    { Schedule = MoverSchedule.BackAndForth, Speed = random.Next(1000, 9000) }));
            }
            byte[]? file = null;
            int claimed = 0;
            for (int i = 0; i < 300; i++)
            {
                sim.Step();
                var c = new Int3(random.Next(24), random.Next(1, 17), random.Next(24));
                switch (random.Next(12))
                {
                    case 0: w.Entities.SpawnOnFace(random.Next(2) == 0 ? "door" : "window", c, random.Next(2) == 0 ? Axis.X : Axis.Z); break;
                    case 1 when w.Entities.All.LastOrDefault() is { } e: w.Entities.Remove(e); break;
                    case 2 when sim.Movers.Find("m" + random.Next(3)) is { } m:
                        if (random.Next(2) == 0) sim.Movers.Stop(m); else sim.Movers.Start(m);
                        break;
                    case 3 when random.Next(8) == 0 && sim.Movers.All.FirstOrDefault() is { } gone: sim.Movers.Remove(gone, leaveBody: random.Next(2) == 0); break;
                    case 4 when random.Next(3) == 0: file = Save(sim); break;
                    case 5 when file != null && random.Next(3) == 0: WorldSerializer.LoadInto(w, new MemoryStream(file)); break;
                }
                if (i % 12 == 0) claimed += CheckMap(w);
            }
            Assert.True(claimed > 100);
        }
    }

    /// <summary>Compares the map with what the faces themselves say; returns how many are held by bodies on the move.</summary>
    private static int CheckMap(World w)
    {
        int claimed = 0;
        for (int cy = 0; cy < 2; cy++)
        for (int cz = 0; cz < 2; cz++)
        for (int cx = 0; cx < 2; cx++)
        {
            var map = w.Entities.FacesIn(new Int3(cx, cy, cz));
            int count = 0;
            for (int i = 0; i < Chunk.Volume; i++)
            for (var axis = Axis.X; axis <= Axis.Z; axis++)
            {
                var c = World.CellAt(new(cx, cy, cz), i);
                bool body = w.Claims?.Closes(new(c, axis)) == true, there = body || w.Entities.OnFace(c, axis).Count > 0;
                if (body) claimed++;
                if (there) count++;
                bool known = ((map?.Row(axis, i >> Chunk.Bits) ?? 0) >> (i & Chunk.Mask) & 1) != 0;
                if (known != there) Assert.Fail($"{c} {axis}: on the map {known}, there {there}, a body {body}");
            }
            Assert.Equal(count, map?.Count ?? 0);
        }
        return claimed;
    }
}
