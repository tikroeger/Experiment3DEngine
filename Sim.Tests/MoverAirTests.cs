using Sim;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>Gas and heat around bodies on the move: their thin walls, floors and half blocks hold both back all the way, as they do at a stop.</summary>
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
    /// Full blocks do not hold gas back between two stops: that is how it was before gas and heat went by rows.
    /// </summary>
    [Fact]
    public void FullBlocksOnTheWayLetGasPass()
    {
        var (sim, lift) = Shaft(m => new MoverBody(from i in Enumerable.Range(0, 4) select new MoverCell(new(i % 2, 0, i / 2), m)));
        Run(sim, 60);
        Assert.Equal(0, Gas(sim.World, Bottom).Above); // at the stop it is a floor
        sim.Movers.GoTo(lift, "up");
        Run(sim, 400);
        Assert.False(lift.InGrid);
        Assert.True(Gas(sim.World, lift.Origin.Y + 1).Above > 0);
    }

    // ---- heat ----

    /// <summary>A closed hall in rock, with materials that let much, little and very little heat through.</summary>
    private static World Hall()
    {
        var w = Empty();
        w.Materials.Add(new("iron", MaterialKind.Solid, 0.5f, 0.5f, 0.5f) { Conductivity = 30 });
        w.Materials.Add(new("plaster", MaterialKind.Solid, 0.9f, 0.9f, 0.9f) { Conductivity = 1, Insulation = 20 });
        w.SetSolidBox(new(0, 0, 0), new(12, 24, 8), w.Materials.Id("stone"));
        w.SetSolidBox(new(1, 1, 1), new(11, 23, 7), 0);
        return w;
    }

    private static Mover SendUp(Simulation sim, string name, MoverBody body, Int3 at)
    {
        var m = sim.Movers.Add(new MoverSpec(name, body, new MoverPoint[] { new(at, "down"), new(at + new Int3(0, 14, 0), "up") }) { Speed = 900 })!;
        Assert.True(sim.Movers.GoTo(m, "up"));
        return m;
    }

    /// <summary>What a body looks like in the grid where it is now. A face that has something on it already keeps what holds heat better.</summary>
    private static void Build(World w, Mover m)
    {
        int Conducts(ushort id) => ThermalSim.ShareOf(w.Materials[id].Conductivity, w.Materials[id].Insulation);
        foreach (var c in m.Body.Cells) w.SetSolid(m.Origin + c.Offset, c.Material, c.Shape);
        foreach (var f in m.Body.Faces)
            if (w.GetFace(m.Origin + f.Offset, f.Axis) is var there && (there == 0 || Conducts(f.Material) < Conducts(there))) w.SetFace(m.Origin + f.Offset, f.Axis, f.Material);
    }

    private static void AssertSameHeat(World a, World b, int tick)
    {
        for (int y = 0; y <= 24; y++)
        for (int z = 0; z <= 8; z++)
        for (int x = 0; x <= 12; x++)
            if (a.GetTemperatureUnits(new(x, y, z)) != b.GetTemperatureUnits(new(x, y, z)))
                Assert.Fail($"({x}, {y}, {z}) in tick {tick}: {a.GetTemperature(new(x, y, z))} on the way, {b.GetTemperature(new(x, y, z))} in the grid");
    }

    /// <summary>
    /// A cabin that has been halted between two stops and the same cabin built into the grid: every cell has the same
    /// temperature all the time, whatever the cabin is made of, and also when the game is loaded in the middle.
    /// </summary>
    [Theory, InlineData("wood", "wood", false), InlineData("plaster", "iron", false), InlineData("iron", "plaster", false), InlineData("plaster", "wood", true), InlineData("iron", "iron", true)]
    public void ACabinOnTheWayKeepsHeatAsAtAStop(string floor, string wall, bool halfBlocks)
    {
        var w = Hall();
        ushort below = w.Materials.Id(floor);
        var body = MoverBody.Cabin(new(3, 2, 3), below, w.Materials.Id(wall));
        if (halfBlocks)
            body = new(from i in Enumerable.Range(0, 9) select new MoverCell(new(i % 3, 0, i / 3), below, CellShape.Slab), body.Faces.Where(f => f.Axis != Axis.Y || f.Offset.Y != 0));
        var sim = new Simulation(w);
        var cabin = SendUp(sim, "cabin", body, new(4, 2, 3));
        Run(sim, 350);
        sim.Movers.Stop(cabin);
        Assert.False(cabin.InGrid);
        var built = new Simulation(Hall());
        Run(built, 350);
        Build(built.World, cabin);
        foreach (var s in new[] { sim, built })
        for (int i = 0; i < 18; i++) s.World.SetTemperature(cabin.Origin + new Int3(i % 3, i / 9, i / 3 % 3), 700);

        for (int i = 0; i < 600; i++)
        {
            sim.Step();
            built.Step();
            if (i % 6 == 0) AssertSameHeat(sim.World, built.World, i);
            if (i == 301) sim = Load(Save(sim), Hall);
        }
        Assert.False(sim.Movers.Find("cabin")!.InGrid);
        float inside = sim.World.GetTemperature(cabin.Origin + new Int3(1, 0, 1));
        if ((floor, wall) == ("wood", "wood")) Assert.True(inside > 200, $"{inside}");
        if ((floor, wall) == ("iron", "iron")) Assert.True(inside < 150, $"{inside}");
    }

    /// <summary>Two cabins side by side have a wall in common: the better one counts, whoever came first, and when one of them goes it is the other's.</summary>
    [Theory, InlineData(true, true), InlineData(true, false), InlineData(false, true), InlineData(false, false)]
    public void OfTwoWallsOnOneFaceTheBetterOneCounts(bool ironFirst, bool ironGoes)
    {
        var w = Hall();
        var sim = new Simulation(w);
        void Send(string wall, int x) => SendUp(sim, wall, MoverBody.Cabin(new(2, 2, 2), w.Materials.Id(wall), w.Materials.Id(wall)), new(x, 2, 3));
        if (ironFirst) { Send("iron", 3); Send("plaster", 5); }
        else { Send("plaster", 5); Send("iron", 3); }
        Mover iron = sim.Movers.Find("iron")!, plaster = sim.Movers.Find("plaster")!;
        Run(sim, 350);
        sim.Movers.Stop(iron);
        sim.Movers.Stop(plaster);
        Assert.False(iron.InGrid || plaster.InGrid);
        Assert.Equal(iron.Origin.Y, plaster.Origin.Y);

        var built = new Simulation(Hall());
        Run(built, 350);
        Build(built.World, iron);
        Build(built.World, plaster);
        foreach (var s in new[] { sim, built })
        for (int i = 0; i < 8; i++) s.World.SetTemperature(iron.Origin + new Int3(i % 2, i / 4, i / 2 % 2), 700);
        for (int i = 0; i < 400; i++)
        {
            sim.Step();
            built.Step();
            if (i % 6 == 0) AssertSameHeat(sim.World, built.World, i);
            if (i != 200) continue;
            var (goes, stays) = ironGoes ? (iron, plaster) : (plaster, iron);
            Assert.True(sim.Movers.Remove(goes));
            foreach (var f in goes.Body.Faces) built.World.SetFace(goes.Origin + f.Offset, f.Axis, 0);
            Build(built.World, stays);
        }
    }

    /// <summary>
    /// Many faces with two walls on them, of bodies that start, stop, go for good and are loaded: every face lets through
    /// what the best of all that hold it at the moment does, as the bodies themselves say.
    /// </summary>
    [Fact]
    public void EveryFaceKnowsTheBestOfAllBodiesThatHoldIt()
    {
        var random = new Random(8);
        int common = 0, unlike = 0;
        for (int round = 0; round < 4; round++)
        {
            var w = Hall();
            var sim = new Simulation(w);
            string[] kinds = { "wood", "plaster", "iron", "glass" };
            for (int i = 0; i < 5; i++)
            {
                var at = new Int3(1 + 2 * i, 2, 2);
                Assert.NotNull(sim.Movers.Add(new MoverSpec("m" + i, MoverBody.Cabin(new(2, 3, 4), w.Materials.Id(kinds[random.Next(4)]), w.Materials.Id(kinds[(i + round) % 4])),
                    new MoverPoint[] { new(at, "down", 12), new(at with { Y = 18 }, "up", 12) }) { Schedule = MoverSchedule.BackAndForth, Speed = 4000 }));
            }
            for (int i = 0; i < 240; i++)
            {
                sim.Step();
                if (random.Next(15) == 0 && sim.Movers.Find("m" + random.Next(5)) is { } m)
                {
                    if (random.Next(6) == 0) sim.Movers.Remove(m, leaveBody: false);
                    else if (random.Next(3) == 0) sim.Movers.Stop(m);
                    else sim.Movers.Start(m);
                }
                if (i % 100 == 60) sim = Load(Save(sim), Hall);
                Check(sim);
            }
        }
        Assert.True(common > 1000 && unlike > 500, $"{common} faces in common, {unlike} of them of two materials");

        void Check(Simulation sim)
        {
            var w = sim.World;
            var held = new Dictionary<FaceRef, List<ushort>>();
            foreach (var m in sim.Movers.All)
                foreach (var (f, material) in m.ClaimedFaces.Concat(m.ClaimedHalfBlocks.Select(h => (new FaceRef(h.Cell, Axis.Y), h.Material))))
                    (held.TryGetValue(f, out var list) ? list : held[f] = new()).Add(material);
            for (int y = 1; y <= 23; y++)
            for (int z = 1; z <= 7; z++)
            for (int x = 1; x <= 12; x++)
            for (var axis = Axis.X; axis <= Axis.Z; axis++)
            {
                var f = new FaceRef(new(x, y, z), axis);
                int best = int.MaxValue;
                if (held.TryGetValue(f, out var by))
                {
                    best = by.Min(id => ThermalSim.ShareOf(w.Materials[id].Conductivity, w.Materials[id].Insulation));
                    if (by.Count > 1) common++;
                    if (by.Distinct().Count() > 1) unlike++;
                }
                Assert.Equal(best, w.Claims?.HeatShare(f, w.Materials) ?? int.MaxValue);
                Assert.Equal(by != null, w.Claims?.Closes(f) == true);
            }
        }
    }

    /// <summary>A fire under a lift does not warm what is above its deck while it goes up, no more than at a stop.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void HeatStaysUnderADeckOnItsWay(bool halfBlocks)
    {
        var (sim, lift) = Shaft(m => halfBlocks ? HalfBlocks(m) : MoverBody.Platform(2, 2, m));
        for (int i = 0; i < 4; i++) sim.World.SetTemperature(new(2 + i % 2, Bottom - 1, 2 + i / 2), 300);
        sim.Movers.GoTo(lift, "up");
        Until(sim, () => !lift.InGrid);
        Run(sim, 60);
        Assert.False(lift.InGrid);
        Assert.True(sim.World.GetTemperature(new(2, lift.Origin.Y - 1, 2)) > 50);
        Assert.True(sim.World.GetTemperature(new(2, lift.Origin.Y + 1, 2)) < 12);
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
