using Sim;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>Liquid that stands at a level: a sea beside a house with two rooms, a door between them, and a cellar.</summary>
public class LiquidSourceTests
{
    private const int M = LiquidSource.Metre;
    /// <summary>The open sea: x 0..3 along the whole west side.</summary>
    private static readonly Box3 Sea = new(new(0, 1, 0), new(3, 7, 8));
    private static readonly Int3 Room = new(6, 1, 4), Behind = new(12, 1, 4), Cellar = new(18, -3, 4);

    /// <summary>
    /// Ground up to y = 0; a wall at x = 4 with a gate 2 high; a room x 5..9; a thin wall with a door at x = 10; a room x 10..20, and
    /// from it a hole at x 16..17 into a cellar y -3..-1 under it.
    /// </summary>
    private static Simulation House(bool door = true, bool walls = true, MaterialTable? materials = null)
    {
        var defs = EntityTestWorld.Defs();
        defs.Add(new EntityDef("hatch") { FaceMounted = true, BlocksMovement = true, Openable = true, PassableWhenOpen = true, GasPassage = 0, HeatConductivity = 3 });
        var w = new World(materials ?? MaterialTable.CreateDefault(), defs);
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, -4, 0), new(21, 0, 8), stone);
        w.SetSolidBox(new(4, 1, 0), new(21, 7, 8), stone);
        w.SetSolidBox(new(4, 1, 4), new(4, 2, 4), 0);
        w.SetSolidBox(new(5, 1, 1), new(20, 6, 7), 0);
        w.SetSolidBox(new(12, -3, 1), new(20, -1, 7), 0);
        w.SetSolidBox(new(16, 0, 3), new(17, 0, 5), 0);
        for (int z = 1; z <= 7; z++)
            for (int y = 1; y <= 6; y++)
                if (z != 4 || y > 2) w.SetFace(new(10, y, z), Axis.X, stone);
        var sim = new Simulation(w);
        sim.Materials.Bounds = (0, 0, 21, 8);
        if (walls) sim.Materials.LiquidWalls = WorldSides.All;
        if (door) Assert.NotNull(w.Entities.SpawnOnFace("door", new(10, 1, 4), Axis.X));
        return sim;
    }

    private static Simulation LoadHouse(byte[] file)
    {
        var sim = House();
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        return sim;
    }

    private static Entity Door(Simulation sim) => sim.World.Entities.All.Single(e => e.Def.Name == "door");

    private static void Open(Entity e, bool open) => e.Set(StateKeys.Open, open);

    private static int Water(Simulation sim, Int3 c) => sim.World.GetFill(c).Amt;
    private static int Total(Simulation sim) => TotalFill(sim.World);

    private static void Calm(Simulation sim, int max = 20_000)
    {
        Until(sim, () => sim.Liquids.Settled && sim.Materials.AwakeCount == 0, max);
        var before = Save(sim);
        long given = sim.Liquids.All.Sum(s => s.Given), taken = sim.Liquids.All.Sum(s => s.Taken);
        Run(sim, 60);
        Assert.Equal((given, taken), (sim.Liquids.All.Sum(s => s.Given), sim.Liquids.All.Sum(s => s.Taken)));
        Assert.Equal(0, sim.Materials.AwakeCount);
    }

    /// <summary>Every open cell of a box holds what a level says.</summary>
    private static void LevelIn(Simulation sim, Int3 min, Int3 max, int level)
    {
        foreach (var c in new Box3(min, max).Cells())
            if (!sim.World.IsFullSolid(c)) Assert.True(Water(sim, c) == Math.Clamp(level - c.Y * M, 0, M), $"{c}: {Water(sim, c)} at a level of {level}");
    }

    [Theory]
    [InlineData(M + 3)]
    [InlineData(M + 9)]
    [InlineData(2 * M)]
    [InlineData(3 * M + 101)]
    [InlineData(7 * M - 1)]
    public void TheSeaFillsRoomAfterRoomAndThenAllIsLevelAndCalm(int level)
    {
        var sim = House();
        Open(Door(sim), true);
        var sea = sim.Liquids.Add("sea", "water", Sea, level / (double)M);
        Assert.Equal(level, sea.Level);
        Run(sim, Simulation.MaterialInterval);
        Assert.Equal(Math.Min(level - M, M), Water(sim, new(0, 1, 0))); // the mouth is there at once
        int room = Until(sim, () => Water(sim, Room) > 0), behind = Until(sim, () => Water(sim, Behind) > 0), cellar = level >= M + 8 ? Until(sim, () => Water(sim, Cellar) > 0) : 0;
        if (level >= M + 9) Assert.True(room < 400 && behind > 10 && cellar > 10, $"{room} {behind} {cellar}");
        Calm(sim);
        LevelIn(sim, new(0, 1, 0), new(3, 7, 8), level);
        LevelIn(sim, new(5, 1, 1), new(15, 6, 7), level);
        if (level >= M + 8) LevelIn(sim, new(12, -3, 1), new(20, 6, 7), level);
        Assert.Equal(sea.Given - sea.Taken, Total(sim));
    }

    [Fact]
    public void ItSinksWithTheSeaAndWhatASillCutsOffStays()
    {
        var sim = House();
        Open(Door(sim), true);
        var sea = sim.Liquids.Add("sea", "water", Sea, 3.5);
        Calm(sim);
        sea.SetLevel(1.5);
        Calm(sim);
        LevelIn(sim, new(0, 1, 0), new(15, 6, 7), sea.Level);
        sea.SetLevel(0.5);
        Calm(sim);
        LevelIn(sim, Sea.Min, Sea.Max, 0);
        for (int x = 5; x <= 15; x++) Assert.InRange(Water(sim, new(x, 1, 4)), 0, MaterialSim.LiquidMinSpread + 3); // puddles
        LevelIn(sim, new(12, -3, 1), new(20, -1, 7), M); // full to the brim, and nothing pumps it out
        Assert.Equal(sea.Given - sea.Taken, Total(sim));
    }

    [Fact]
    public void AShutDoorHoldsItUntilItOpensOrBreaks()
    {
        foreach (bool breaks in new[] { false, true })
        {
            var sim = House();
            var sea = sim.Liquids.Add("sea", "water", Sea, 2.75);
            Calm(sim);
            LevelIn(sim, new(5, 1, 1), new(9, 6, 7), sea.Level);
            LevelIn(sim, new(10, 1, 1), new(20, 6, 7), 0);
            if (breaks) sim.World.Entities.Remove(Door(sim));
            else Open(Door(sim), true);
            Run(sim, 30);
            Assert.True(Water(sim, new(10, 1, 4)) > 0);
            Calm(sim);
            LevelIn(sim, new(5, 1, 1), new(20, 6, 7), sea.Level);
            if (breaks) continue;
            // Shut again it keeps what is behind it, whatever the sea does.
            Open(Door(sim), false);
            sea.SetLevel(0);
            Calm(sim);
            LevelIn(sim, new(10, 1, 1), new(20, 6, 7), (int)Math.Round(2.75 * M));
            Assert.InRange(Water(sim, Room), 0, MaterialSim.LiquidMinSpread + 3);
        }
    }

    [Theory]
    [InlineData("water")]
    [InlineData("snow")]
    [InlineData("sand")]
    public void AShutHatchHoldsWhatLiesOnItAndLetsNothingUp(string fill)
    {
        var sim = House();
        ushort what = sim.World.Materials.Id(fill);
        for (int x = 16; x <= 17; x++)
            for (int z = 3; z <= 5; z++) Assert.NotNull(sim.World.Entities.SpawnOnFace("hatch", new(x, 1, z), Axis.Y));
        for (int x = 14; x <= 19; x++)
            for (int z = 1; z <= 7; z++) sim.World.SetFill(new(x, 1, z), what, 200);
        int all = Total(sim);
        Run(sim, 1200);
        Assert.Equal(all, Enumerable.Range(11, 10).Sum(x => Enumerable.Range(1, 7).Sum(z => Water(sim, new(x, 1, z)) + Water(sim, new(x, 2, z)))) + Enumerable.Range(1, 7).Sum(z => Water(sim, new(10, 1, z))));
        Assert.True(sim.Materials.LandingOf(16, 4, 6, what, 10)!.Value.Y >= 1);
        foreach (var e in sim.World.Entities.All.Where(e => e.Def.Name == "hatch").ToArray()) Open(e, true);
        Run(sim, 600);
        Assert.True(Water(sim, new(16, -3, 4)) > 0);
        Assert.Equal(all, Total(sim));
    }

    [Fact]
    public void AHatchKeepsTheSeaDownInTheCellarAndGasAndHeatWithIt()
    {
        var sim = House(door: false);
        for (int x = 16; x <= 17; x++)
            for (int z = 3; z <= 5; z++) sim.World.Entities.SpawnOnFace("hatch", new(x, 1, z), Axis.Y);
        // A spring in the cellar.
        var spring = sim.Liquids.Add("spring", "water", new Box3(new(12, -3, 1), new(12, -3, 1)), 1.5);
        ushort smoke = sim.World.Materials.Id("smoke");
        Calm(sim);
        LevelIn(sim, new(12, -3, 1), new(20, -1, 7), spring.Level);
        LevelIn(sim, new(10, 1, 1), new(20, 6, 7), 0);
        spring.SetLevel(-3);
        spring.Speed = 50;
        Calm(sim);
        sim.World.AddGas(new(16, -1, 4), smoke, 200);
        Run(sim, 1200);
        Assert.Equal(0, new Box3(new(10, 1, 1), new(20, 6, 7)).Cells().Sum(c => sim.World.GetGasFine(c, smoke)));
        Open(sim.World.Entities.All.First(e => e.Def.Name == "hatch"), true);
        Run(sim, 600);
        Assert.True(new Box3(new(10, 1, 1), new(20, 6, 7)).Cells().Sum(c => sim.World.GetGasFine(c, smoke)) > 0);
        spring.SetLevel(1.5);
        Calm(sim);
        LevelIn(sim, new(5, 1, 1), new(20, 6, 7), spring.Level);
    }

    [Fact]
    public void ALevelMovesInTimeAndATideComesAgain()
    {
        var sim = House();
        var sea = sim.Liquids.Add("sea", "water", Sea, 1);
        sea.MoveTo(3, seconds: 20);
        Run(sim, 600);
        Assert.Equal(2, sea.Metres, 1);
        Assert.InRange(sea.Shown, sea.Level - LiquidSource.Ripple, sea.Level);
        Run(sim, 600);
        Assert.Equal((3 * M, 3 * M, 0), (sea.Level, sea.Shown, sea.Course.Count));
        sea.Follow([(0, 1.0), (10, 2.0), (15, 2.0), (30, 1.0)], repeats: true);
        Run(sim, 600);
        Assert.Equal(2 * M, sea.Level);
        Run(sim, 300);
        Assert.Equal(2 * M, sea.Shown);
        Run(sim, 900);
        Assert.Equal(M, sea.Level);
        Run(sim, 1800 + 300);
        Assert.Equal(1.5, sea.Metres, 1);
        Assert.Equal(sea.Given - sea.Taken, Total(sim));
        Assert.Throws<ArgumentException>(() => sea.Follow([(5, 1.0), (5, 2.0)]));
        Assert.Throws<ArgumentException>(() => sea.Follow([(0, 1.0)], repeats: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => sea.SetLevel(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => sea.Speed = 0);
        Assert.Throws<ArgumentException>(() => sim.Liquids.Add("sea", "water", Sea, 1));
        Assert.Throws<ArgumentException>(() => sim.Liquids.Add("beach", "sand", Sea, 1));
    }

    [Fact]
    public void TheEdgeOfTheWorldIsAWallWhereItIsSaidToBeOne()
    {
        // Without sources: a pond that reaches the edge.
        foreach (bool walls in new[] { false, true })
        {
            var sim = House(walls: walls);
            ushort water = sim.World.Materials.Id("water");
            foreach (var c in new Box3(new(0, 1, 0), new(3, 1, 8)).Cells()) sim.World.SetFill(c, water, 200);
            int all = Total(sim);
            Run(sim, 3000);
            Assert.Equal(0, sim.Materials.AwakeCount);
            if (walls) Assert.Equal(all, Total(sim));
            else Assert.True(Total(sim) < all / 4);
        }
        // One side only; and snow slides off as ever.
        var one = House(walls: false);
        one.Materials.LiquidWalls = WorldSides.West;
        one.Liquids.Add("sea", "water", new Box3(new(0, 1, 3), new(3, 3, 5)), 2);
        Run(one, 600);
        Assert.NotEqual(0, one.Materials.AwakeCount); // off to the north and south
        one.Materials.LiquidWalls = WorldSides.West | WorldSides.North | WorldSides.South;
        Calm(one);
        LevelIn(one, new(0, 1, 0), new(3, 7, 8), 2 * M);
        var snowy = House();
        snowy.World.SetFill(new(0, 2, 0), snowy.World.Materials.Id("snow"), 255);
        snowy.World.SetFill(new(0, 1, 0), snowy.World.Materials.Id("snow"), 255);
        Run(snowy, 600);
        Assert.True(Total(snowy) < 510);
    }

    /// <summary>What hangs together with the sea, worked out in the plainest way.</summary>
    private static HashSet<Int3> HangsTogether(Simulation sim, LiquidSource sea)
    {
        var found = new HashSet<Int3>(sea.Mouth.SelectMany(b => b.Cells()).Where(c => c.Y * M < sea.Level && !sim.World.IsFullSolid(c)));
        var open = new Queue<Int3>(found);
        while (open.TryDequeue(out var c))
            foreach (var to in new[] { c + Int3.Up, c + Int3.Down, c + new Int3(1, 0, 0), c - new Int3(1, 0, 0), c + new Int3(0, 0, 1), c - new Int3(0, 0, 1) })
            {
                if (to.X is < 0 or > 21 || to.Z is < 0 or > 8 || to.Y < -4 || to.Y * M >= sea.Level) continue;
                var face = FaceRef.Between(c, to);
                if (sim.World.IsFullSolid(to) || sim.World.GetFace(face.Cell, face.Axis) != 0 || sim.World.Entities.FaceBlocksMovement(face)) continue;
                if (found.Add(to)) open.Enqueue(to);
            }
        return found;
    }

    [Fact]
    public void WhateverHappensItEndsLevelNothingIsLostAndEverySaveGoesOnTheSame()
    {
        var (from, count) = Environment.GetEnvironmentVariable("SEEDS")?.Split(',') is { Length: 2 } wide ? (int.Parse(wide[0]), int.Parse(wide[1])) : (0, 8);
        for (int seed = from; seed < from + count; seed++)
        {
            var random = new Random(seed);
            var sim = House();
            ushort stone = sim.World.Materials.Id("stone"), water = sim.World.Materials.Id("water");
            for (int i = 0; i < 25; i++)
                if (Somewhere() is var c && random.Next(2) == 0) sim.World.SetSolid(c, stone);
                else sim.World.SetFace(c, (Axis)random.Next(3), stone);
            var sea = sim.Liquids.Add("sea", "water", Sea, 1 + random.NextDouble() * 4);
            sea.Speed = 1 + random.Next(12);
            if (random.Next(3) == 0) sim.Liquids.Add("spring", "water", new Box3(new(20, -3, 7), new(20, -3, 7)), sea.Metres);
            long poured = Total(sim);
            for (int i = 0; i < 40; i++)
            {
                switch (random.Next(7))
                {
                    case 0: Open(Door(sim), !Door(sim).IsOpen); break;
                    case 1: sea.MoveTo(random.NextDouble() * 5, random.Next(12)); break;
                    case 2: Change(c => sim.World.SetSolid(c, 0)); break;
                    case 3: Change(c => sim.World.SetSolid(c, stone)); break;
                    case 4: Change(c => sim.World.SetFill(c, water, (byte)random.Next(256))); break;
                    case 5: Change(c => sim.World.SetFace(c, Axis.Y, random.Next(2) == 0 ? stone : (ushort)0)); break;
                    case 6: sea.Open = random.Next(3) > 0; break;
                }
                Run(sim, random.Next(40));
                if (i % 8 != 0) continue;
                var again = LoadHouse(Save(sim));
                Assert.Equal(Save(sim), Save(again));
                for (int k = 0; k < 8; k++)
                {
                    Run(sim, 7);
                    Run(again, 7);
                    Assert.True(Save(sim).AsSpan().SequenceEqual(Save(again)), $"seed {seed}, act {i}, {k}");
                }
            }
            Assert.Equal(poured, Total(sim) - sim.Liquids.All.Sum(s => s.Given - s.Taken));
            sea.Open = true;
            sea.SetLevel(4.6);
            if (sim.Liquids.Find("spring") is { } spring) spring.SetLevel(4.6);
            Open(Door(sim), true);
            Until(sim, () => sim.Liquids.Settled && sim.Materials.AwakeCount == 0, 40_000);
            foreach (var c in HangsTogether(sim, sea))
                Assert.True(Water(sim, c) == sea.Amount(c.Y), $"seed {seed}: {c} holds {Water(sim, c)}, not {sea.Amount(c.Y)}");

            Int3 Somewhere() => new(random.Next(5, 21), random.Next(-3, 6), random.Next(1, 8));
            void Change(Action<Int3> change)
            {
                int before = Total(sim);
                change(Somewhere());
                poured += Total(sim) - before;
            }
        }
    }
}
