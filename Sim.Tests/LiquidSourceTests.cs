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
        defs.Add(new EntityDef("firewood") { Burn = Flammability.Wood, FuelUnits = 100_000 });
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
        LevelIn(sim, new(5, 1, 1), new(20, 6, 7), 0); // to the last drop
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
            LevelIn(sim, new(5, 1, 1), new(9, 6, 7), 0);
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

    /// <summary>Tide, surge and ebb are a sum, and the sum moves in ripples like a course alone.</summary>
    [Fact]
    public void WhatIsAddedOnTopGoesWithTheCourseAndIsSavedOnTheWay()
    {
        var sim = House();
        var sea = sim.Liquids.Add("sea", "water", Sea, 1.2);
        sea.Follow([(0, 1.2), (60, 2.2), (120, 1.2)], repeats: true);
        sea.AddOnTop(2, seconds: 20);
        Run(sim, 600);
        Assert.Equal((M, 2 * M), (sea.Added, sea.AddedTarget));
        Assert.Equal(1.2 + 10 / 60.0 + 1, sea.Metres, 1);
        Assert.InRange(sea.Shown, sea.Level - LiquidSource.Ripple, sea.Level);
        Assert.False(sim.Liquids.Settled);
        // Both go on as they would have.
        var again = LoadHouse(Save(sim));
        Assert.Equal((sea.Level, sea.Added, sea.AddedTarget), (again.Liquids["sea"].Level, again.Liquids["sea"].Added, again.Liquids["sea"].AddedTarget));
        foreach (var s in new[] { sim, again })
        {
            Run(s, 900);
            Assert.Equal((2 * M, 1.2 + 25 / 60.0 + 2), (s.Liquids["sea"].Added, Math.Round(s.Liquids["sea"].Metres, 2)), (a, b) => a.Item1 == b.Item1 && Math.Abs(a.Item2 - b.Item2) < 0.02);
            s.Liquids["sea"].AddOnTop(-0.5, 10); // from where it is
            Run(s, 300);
            Assert.InRange(s.Liquids["sea"].Added, 190, 192);
        }
        Assert.Equal(Save(sim), Save(again));
        // The course ends, what is added stays, and the other way round.
        Run(sim, 300);
        sea.SetLevel(2);
        Assert.Equal(2 * M - 128, sea.Level);
        Calm(sim);
        Assert.Equal(sea.Level, sea.Shown);
        LevelIn(sim, new(5, 1, 1), new(9, 6, 7), sea.Level);
        sea.AddOnTop(0);
        Assert.Equal((0, 2 * M), (sea.Added, sea.Level));
        sea.MoveTo(3, 5);
        sea.AddOnTop(LiquidSource.MaxHeight);
        Run(sim, 300);
        Assert.Equal(LiquidSource.MaxHeight * M, sea.Level);
        Assert.Equal(Save(sim), Save(LoadHouse(Save(sim))));
        Assert.Throws<ArgumentOutOfRangeException>(() => sea.AddOnTop(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => sea.AddOnTop(1, -1));
        sea.AddOnTop(0);
        Calm(sim);
        Assert.Equal((3 * M, 3 * M), (sea.Level, sea.Shown));
    }

    [Fact]
    public void ABoxWithoutAnotherIsAllThatIsLeft()
    {
        var random = new Random(3);
        for (int i = 0; i < 300; i++)
        {
            Box3 all = Any(), hole = Any();
            var left = all.Without(hole).ToArray();
            Assert.InRange(left.Length, 0, 6);
            Assert.All(left, b => Assert.True(b.IsValid));
            var cells = left.SelectMany(b => b.Cells()).ToArray();
            Assert.Equal(cells.Length, cells.Distinct().Count());
            Assert.True(cells.ToHashSet().SetEquals(all.Cells().Where(c => !hole.Contains(c))));
        }
        Box3 Any() => Box3.Of(new(random.Next(6), random.Next(6), random.Next(6)), new(random.Next(6), random.Next(6), random.Next(6)));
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
            long poured = Total(sim);
            var sea = sim.Liquids.Add("sea", "water", Sea, 1 + random.NextDouble() * 4);
            sea.Speed = 1 + random.Next(12);
            if (random.Next(3) == 0) sim.Liquids.Add("spring", "water", new Box3(new(20, -3, 7), new(20, -3, 7)), sea.Metres);
            for (int i = 0; i < 40; i++)
            {
                switch (random.Next(9))
                {
                    case 0: Open(Door(sim), !Door(sim).IsOpen); break;
                    case 1: sea.MoveTo(random.NextDouble() * 5, random.Next(12)); break;
                    case 2: Change(c => sim.World.SetSolid(c, 0)); break;
                    case 3: Change(c => sim.World.SetSolid(c, stone)); break;
                    case 4: Change(c => sim.World.SetFill(c, water, (byte)random.Next(256))); break;
                    case 5: Change(c => sim.World.SetFace(c, Axis.Y, random.Next(2) == 0 ? stone : (ushort)0)); break;
                    case 6: sea.Open = random.Next(3) > 0; break;
                    case 7: sea.AddOnTop(random.NextDouble() * 3 - 1, random.Next(12)); break;
                    case 8: if (sim.Liquids.Find("spring") is { } other) other.Open = !other.Open; break;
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
            sea.AddOnTop(0);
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

    // ---- what it meets ----

    [Fact]
    public void ABulkheadThatMovesWithWaterAtItHoldsItWhenShutAndLetsItGoWhenOpen()
    {
        var sim = House(door: false);
        sim.World.SetSolidBox(new(4, 3, 4), new(4, 4, 4), 0);
        var gate = sim.Movers.Add(new MoverSpec("gate", MoverBody.Block(new(1, 2, 1), sim.World.Materials.Id("wood")),
            new MoverPoint[] { new(new(4, 3, 4), "open"), new(new(4, 1, 4), "shut") }))!;
        var sea = sim.Liquids.Add("sea", "water", Sea, 2.5);
        Calm(sim);
        LevelIn(sim, new(5, 1, 1), new(20, 6, 7), sea.Level);
        sim.Movers.GoTo(gate, "shut");
        Saved(sim, () => gate.InGrid && gate.At == 1);
        Calm(sim);
        sea.SetLevel(0);
        Calm(sim);
        Assert.InRange(new Box3(new(5, 1, 1), new(15, 6, 7)).Cells().Sum(c => Water(sim, c)), 1.5 * M * 77 - M, double.MaxValue);
        sim.Movers.GoTo(gate, "open");
        Until(sim, () => Water(sim, new(3, 1, 4)) > 0 || Water(sim, Room) < 200); // it comes out while the gate is on its way
        Calm(sim);
        LevelIn(sim, new(5, 1, 1), new(20, 6, 7), 0);
        Assert.Equal(sea.Given - sea.Taken, TotalFill(sim));
    }

    [Fact]
    public void ALiftGoesDownIntoTheWaterAndComesUpAgain()
    {
        var sim = House(door: false);
        var lift = sim.Movers.Add(new MoverSpec("lift", MoverBody.Platform(2, 3, sim.World.Materials.Id("wood")),
            new MoverPoint[] { new(new(16, 3, 3), "up"), new(new(16, -3, 3), "down") }))!;
        var sea = sim.Liquids.Add("sea", "water", Sea, 2.5);
        Calm(sim);
        for (int i = 0; i < 2; i++)
        {
            sim.Movers.GoTo(lift, i == 0 ? "down" : "up");
            Saved(sim, () => lift.InGrid && lift.At == 1 - i);
            Calm(sim);
            LevelIn(sim, new(5, 1, 1), new(15, 6, 7), sea.Level);
            LevelIn(sim, new(12, -3, 1), new(20, -1, 2), sea.Level);
            Assert.Equal(sea.Given - sea.Taken, TotalFill(sim));
        }
    }

    /// <summary>Runs until something is so; what is saved on the way ends the same.</summary>
    private static void Saved(Simulation sim, Func<bool> done)
    {
        var kept = new List<(long Tick, byte[] File)>();
        for (int i = 0; !done(); i++)
        {
            Assert.True(i < 4000, $"never came: {string.Join(", ", sim.Movers.All.Select(m => $"{m.BlockedBy} {m.Origin} {m.At}"))}");
            if (i % 37 == 0) kept.Add((sim.Tick, Save(sim)));
            sim.Step();
        }
        var end = Save(sim);
        foreach (var (tick, file) in kept)
        {
            var again = LoadHouse(file);
            Run(again, (int)(sim.Tick - tick));
            Assert.True(end.AsSpan().SequenceEqual(Save(again)), $"saved at {tick}");
        }
    }

    [Fact]
    public void GroundThatTakesUpWaterTakesNoneFromASourceButWhatIsCutOff()
    {
        var sim = House();
        sim.World.Materials.Override(sim.World.Materials[sim.World.Materials.Id("soil")] with { Drain = 64 });
        sim.World.SetSolidBox(new(0, 0, 0), new(9, 0, 8), sim.World.Materials.Id("soil"));
        var sea = sim.Liquids.Add("sea", "water", Sea, 2.2);
        Calm(sim); // though all of it lies on soil
        Assert.Equal(0, sim.Materials.Drained);
        LevelIn(sim, new(5, 1, 1), new(9, 6, 7), sea.Level);
        sim.World.SetSolidBox(new(4, 1, 4), new(4, 2, 4), sim.World.Materials.Id("stone"));
        var again = LoadHouse(Save(sim));
        again.World.Materials.Override(sim.World.Materials[sim.World.Materials.Id("soil")]);
        Run(sim, 3000);
        Run(again, 3000);
        Assert.Equal(Save(sim), Save(again));
        LevelIn(sim, new(5, 1, 1), new(9, 6, 7), 0);
        long drained = sim.Materials.Drained;
        Assert.Equal((int)(1.2 * M) * 35, drained);
        sea.Open = false;
        Run(sim, 6000);
        LevelIn(sim, Sea.Min, Sea.Max, 0);
        Assert.Equal(sea.Given - sea.Taken - sim.Materials.Drained - (int)(1.2 * M), Total(sim)); // (the stone took the place of the rest)
    }

    [Fact]
    public void IceHoldsTheWaterUnderItAndFloatsWhileThereIsRoom()
    {
        var sim = House(door: false, materials: MaterialTables.Freezing(MaterialTable.CreateDefault()));
        sim.World.AmbientTemperature = 0; // neither freezes nor thaws by itself
        sim.World.SetSolidBox(new(4, 1, 4), new(4, 2, 4), sim.World.Materials.Id("stone")); // (or it would come up in the house)
        var sea = sim.Liquids.Add("sea", "water", Sea, 1.5);
        Calm(sim);
        for (int z = 0; z <= 8; z++)
            for (int x = 0; x <= 3; x++) Assert.Equal(40, sim.Ice.Freeze(new(x, 1, z), 40));
        sea.SetLevel(3.5);
        Run(sim, 600);
        Assert.Equal((M, 40, 0), (Water(sim, new(1, 1, 1)), sim.Ice.LidIn(new(1, 1, 1)), Water(sim, new(1, 2, 1)))); // up to the top of its cell, and no further
        sea.SetLevel(1);
        Run(sim, 600);
        ushort ice = sim.World.Materials.Id("ice");
        Assert.Equal((ice, (byte)40), sim.World.GetFill(new(1, 1, 1))); // the ice stays, and lies on the ground
        sim.World.SetSolidBox(new(4, 1, 4), new(4, 2, 4), 0);
        sea.SetLevel(3.5);
        Calm(sim);
        Assert.Equal((ice, (byte)40), sim.World.GetFill(new(1, 1, 1)));
        LevelIn(sim, new(0, 2, 0), new(3, 7, 8), sea.Level); // over it as over any ground
        LevelIn(sim, new(5, 1, 1), new(20, 6, 7), sea.Level);
        for (int z = 0; z <= 8; z++)
            for (int x = 0; x <= 3; x++) Assert.Equal(40, sim.Ice.Thaw(new(x, 1, z), 255));
        Calm(sim);
        LevelIn(sim, Sea.Min, Sea.Max, sea.Level);
        Assert.Equal(sea.Given - sea.Taken, Total(sim));
    }

    [Fact]
    public void AWorldWithoutSourcesSavesNothingAboutThemAndADamagedBlockChangesNothing()
    {
        var plain = House();
        plain.World.SetFill(new(6, 1, 4), plain.World.Materials.Id("water"), 200);
        Run(plain, 100);
        byte[] before = Save(plain);
        _ = plain.Liquids;
        Assert.Equal(before, Save(plain));
        Assert.DoesNotContain(plain.World.CollectState(), b => b.Key == LiquidSources.StateKey);

        var sim = House();
        sim.Liquids.Add("sea", "water", Sea, 2).Follow([(0, 2.0), (30, 3.0), (60, 1.0)], repeats: true);
        sim.Liquids["sea"].AddOnTop(0.5, 100);
        Run(sim, 700);
        byte[] good = sim.World.CollectState().Single(b => b.Key == LiquidSources.StateKey).Bytes;
        int damaged = 0;
        for (int i = 0; i <= good.Length; i++)
        {
            var bad = i < good.Length ? good.ToArray() : [.. good, 0];
            if (i < good.Length) bad[i] ^= 0x81;
            foreach (bool known in new[] { false, true })
            {
                var target = House();
                if (known) target.Liquids.Add("other", "water", Sea, 1);
                byte[] was = Save(target);
                try { WorldSerializer.LoadInto(target.World, new MemoryStream(WithBlock(sim.World, bad))); }
                catch (InvalidDataException)
                {
                    damaged++;
                    Assert.Equal(was, Save(target));
                    continue;
                }
                Run(target, 6); // it is another value that could have been there
            }
        }
        Assert.True(damaged > 100, $"{damaged}");
        // A file without them leaves none.
        WorldSerializer.LoadInto(sim.World, new MemoryStream(before));
        Assert.Empty(sim.Liquids.All);
    }

    private static byte[] WithBlock(World donor, byte[] bytes) =>
        OldFormats.Write(donor, 5, donor.CollectState().Select(b => b.Key == LiquidSources.StateKey ? (b.Key, b.Version, bytes) : b).ToArray());

    [Fact]
    public void InTurnModeTheSeaRisesWhileTimePassesAndBetweenRounds()
    {
        var sim = House(door: false);
        var one = sim.Spawn("one", new(19, 1, 1));
        var sea = sim.Liquids.Add("sea", "water", Sea, 1.3);
        long mouth = Total(sim);
        Assert.Equal(sea.Given, mouth);
        sim.EnterTurnMode();
        Run(sim, 600);
        Assert.Equal((mouth, mouth), (sea.Given, Total(sim))); // a player thinks
        for (int i = 0; i < 400 && !(sim.Liquids.Settled && sim.Materials.AwakeCount == 0); i++)
        {
            var again = LoadHouse(Save(sim));
            foreach (var s in new[] { sim, again }) { s.EndTurn(); Run(s, 3); }
            Assert.Equal(Save(sim), Save(again));
        }
        Assert.True(sim.Liquids.Settled);
        LevelIn(sim, new(5, 1, 1), new(15, 6, 7), sea.Level);
        Assert.Equal(new Int3(19, 1, 1), one.Cell);
    }

    [Fact]
    public void WhatIsSavedInsideAHandlerGoesOnTheSame()
    {
        var kept = new List<(long Tick, byte[] File)>();
        var sim = House();
        sim.AddSystem("keep", StepPhase.AfterWorld, 0, _ => { if (sim.Tick % 90 == 0) kept.Add((sim.Tick, Save(sim))); });
        var sea = sim.Liquids.Add("sea", "water", Sea, 1);
        sea.Follow([(0, 1.0), (10, 2.6), (20, 1.2)], repeats: true);
        Run(sim, 400);
        Open(Door(sim), true);
        Run(sim, 1400);
        Assert.True(kept.Count > 15, $"{kept.Count}");
        foreach (var (tick, file) in kept.Where(k => k.Tick > 400 && k.Tick < sim.Tick))
        {
            var again = LoadHouse(file);
            again.AddSystem("keep", StepPhase.AfterWorld, 0, _ => { });
            Run(again, (int)(sim.Tick - tick));
            Assert.True(Save(sim).AsSpan().SequenceEqual(Save(again)), $"saved at {tick}");
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OfTwoConnectedSourcesTheHigherHoldsWhatItReaches(bool seaFirst)
    {
        var sim = House(door: false);
        sim.World.SetSolidBox(new(4, 1, 4), new(4, 2, 4), sim.World.Materials.Id("stone"));
        void AddSea() => sim.Liquids.Add("sea", "water", Sea, 3.2);
        if (seaFirst) AddSea();
        var well = sim.Liquids.Add("well", "water", new Box3(new(18, -3, 3), new(20, -1, 5)), 1.6);
        sim.Liquids.Add("spring", "water", new Box3(new(0, 1, 0), new(1, 7, 8)), 2); // lies in the sea, and lower
        if (!seaFirst) AddSea();
        var sea = sim.Liquids["sea"];
        for (int round = 0; round < 2; round++)
        {
            Calm(sim);
            LevelIn(sim, Sea.Min, Sea.Max, sea.Level);
            LevelIn(sim, new(5, 1, 1), new(15, 6, 7), well.Level);
            sim.World.SetSolidBox(new(4, 1, 4), new(4, 2, 4), 0);
            Calm(sim);
            LevelIn(sim, new(5, 1, 1), new(15, 6, 7), sea.Level);
            Assert.Equal(sim.Liquids.All.Sum(x => x.Given - x.Taken), Total(sim) + 2 * M * round); // (the stone took the place of two cells)
            sim.World.SetSolidBox(new(4, 1, 4), new(4, 2, 4), sim.World.Materials.Id("stone"));
        }
        // A lower mouth beside the higher water is a weir, which never rests.
        sim.World.SetSolidBox(new(4, 1, 4), new(4, 2, 4), 0);
        sim.Liquids.Remove("spring");
        sea.SetLevel(1.2);
        Run(sim, 6000);
        long taken = sea.Taken;
        Run(sim, 600);
        Assert.False(sim.Liquids.Settled);
        Assert.True(sea.Taken > taken);
        Assert.True(sim.Liquids.Remove("sea"));
        Calm(sim);
        LevelIn(sim, new(5, 1, 1), new(15, 6, 7), well.Level);
    }

    /// <summary>A source that gives nothing is no wall to the water of another: a drain that is shut, in a doorway or a whole room.</summary>
    [Theory]
    [InlineData(5, 1, 1, 9, 6, 7)]
    [InlineData(10, 1, 4, 10, 2, 4)]
    [InlineData(16, -1, 3, 17, 0, 5)]
    public void TheMouthOfAShutSourceLetsTheWaterOfAnotherThrough(int x0, int y0, int z0, int x1, int y1, int z1)
    {
        var sim = House(door: false);
        var drain = sim.Liquids.Add("drain", "water", new Box3(new(x0, y0, z0), new(x1, y1, z1)), -4);
        drain.Open = false;
        var sea = sim.Liquids.Add("sea", "water", Sea, 3.2);
        Calm(sim);
        LevelIn(sim, new(5, 1, 1), new(20, 6, 7), sea.Level);
        LevelIn(sim, new(12, -3, 1), new(20, -1, 7), sea.Level);
        sea.SetLevel(2.4); // and back through it
        Calm(sim);
        LevelIn(sim, new(5, 1, 1), new(20, 6, 7), sea.Level);
        drain.Open = true;
        Run(sim, 600);
        Assert.True(drain.Taken > 0);
        drain.Open = false;
        Calm(sim);
        LevelIn(sim, new(5, 1, 1), new(20, 6, 7), sea.Level);
        Assert.Equal(sim.Liquids.All.Sum(x => x.Given - x.Taken), Total(sim));
    }

    /// <summary>A file knows the liquid by its name: a table in which others stand before it, or two have changed places, is no other sea.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASeaStaysWhatItIsWhenTheMaterialsComeInAnotherOrder(bool water)
    {
        static MaterialTable Table(params string[] liquids)
        {
            var t = new MaterialTable();
            t.Add(new("stone", MaterialKind.Solid, 0.5f, 0.5f, 0.5f));
            foreach (string name in liquids) t.Add(new(name, MaterialKind.Liquid, 0.2f, 0.3f, 0.6f));
            return t;
        }
        var sim = House(door: false, materials: Table("water", "oil"));
        sim.Liquids.Add("sea", water ? "water" : "oil", Sea, 2.5);
        Calm(sim);
        foreach (var table in new[] { Table("oil", "water"), Table("tar", "water", "oil") })
        {
            var again = House(door: false, materials: table);
            WorldSerializer.LoadInto(again.World, new MemoryStream(Save(sim)));
            var sea = again.Liquids["sea"];
            Assert.Equal(water ? "water" : "oil", table[sea.Liquid].Name);
            sea.SetLevel(3.5);
            Calm(again);
            LevelIn(again, Sea.Min, Sea.Max, sea.Level);
            Assert.All(new Box3(Sea.Min, new(20, 3, 7)).Cells().Where(c => Water(again, c) > 0), c => Assert.Equal(sea.Liquid, again.World.GetFill(c).Mat));
            again.Liquids.Remove("sea");
        }
        // One it does not know, or that is no liquid, is refused.
        foreach (var table in new[] { Table("tar"), Table() })
            Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(House(door: false, materials: table).World, new MemoryStream(Save(sim))));
    }

    /// <summary>What of a mouth lies outside the bounds was emptied and filled again in every step.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMouthThatReachesOutOfTheWorldEndsAtItsEdge(bool boundsLater)
    {
        var sim = House(door: false);
        var bounds = sim.Materials.Bounds;
        if (boundsLater) sim.Materials.Bounds = null;
        var sea = sim.Liquids.Add("sea", "water", [new Box3(new(-20, 1, -9), new(-3, 7, 20)), new Box3(new(-5, 1, -30), new(3, 7, 40))], 2.5);
        sim.Materials.Bounds = bounds;
        Calm(sim);
        LevelIn(sim, Sea.Min, Sea.Max, sea.Level);
        LevelIn(sim, new(5, 1, 1), new(15, 6, 7), sea.Level);
        Assert.Equal(0, Water(sim, new(-1, 1, 4)));
        if (!boundsLater) Assert.Equal(sea.Given, Total(sim));
        Assert.Equal(2, sea.Mouth.Count);
        Assert.Equal(-30, sea.Mouth.Min(b => b.Min.Z));
        var again = LoadHouse(Save(sim));
        foreach (var s in new[] { sim, again })
        {
            s.Liquids["sea"].SetLevel(3.5);
            Run(s, 300);
        }
        Assert.Equal(Save(sim), Save(again));
        Calm(again);
        // A world that grows is filled up to its new edge, and one that lies wholly elsewhere holds nothing of it.
        again.World.SetSolidBox(new(-3, 0, 0), new(-1, 0, 8), again.World.Materials.Id("stone"));
        again.Materials.Bounds = (-3, 0, 21, 8);
        Calm(again);
        LevelIn(again, new(-3, 1, 0), Sea.Max, again.Liquids["sea"].Level);
        again.Liquids.Add("lake", "water", new Box3(new(50, 1, 50), new(60, 3, 60)), 2);
        Calm(again);
        Assert.Equal(0, again.Liquids["lake"].Given);
    }

    /// <summary>The first picture of a game shows its sea.</summary>
    [Fact]
    public void ANewSourceFillsItsMouthAtOnceAndTheNextStepGoesOnFromThere()
    {
        var sim = House(door: false);
        int told = 0;
        bool whole = true;
        byte[]? inside = null;
        sim.World.Changed += _ =>
        {
            if (sim.Tick > 0) return;
            if (told++ == 0) sim.AtSavePoint(() => inside = Save(sim));
            whole &= Water(sim, Sea.Min) == M && Water(sim, new(3, 2, 8)) == 128 && sim.UnderWay;
        };
        var sea = sim.Liquids.Add("sea", "water", Sea, 2.5);
        LevelIn(sim, Sea.Min, Sea.Max, sea.Level);
        Assert.Equal(0, Water(sim, Room));
        Assert.Equal(sea.Given, Total(sim));
        Assert.Equal(2 * 4 * 9, told);
        Assert.True(whole);
        var again = LoadHouse(Save(sim));
        foreach (var s in new[] { sim, again }) Run(s, 600);
        Assert.NotNull(inside); // once the next step is over
        Assert.Equal(Save(sim), Save(again));
        Calm(sim);
        LevelIn(sim, new(5, 1, 1), new(15, 6, 7), sea.Level);

        // One that is shut gives nothing until it is opened, and one that lies in a higher one takes nothing from it.
        long before = Total(sim);
        var spring = sim.Liquids.Add("spring", "water", new Box3(new(18, 4, 4), new(18, 4, 4)), 5, open: false);
        sim.Liquids.Add("low", "water", new Box3(new(0, 1, 0), new(1, 7, 8)), 1.5);
        Assert.Equal(before, Total(sim));
        Run(sim, 60);
        Assert.Equal(0, spring.Given);
        spring.Open = true;
        Run(sim, 60);
        Assert.True(spring.Given > 0);
    }

    /// <summary>What hears of the new water may do away with the source, or load a file.</summary>
    [Fact]
    public void AHandlerOfTheFirstWaterMayDoAnything()
    {
        var sim = House();
        byte[] empty = Save(sim);
        bool load = false;
        Action<Int3> meddle = _ =>
        {
            if (load) WorldSerializer.LoadInto(sim.World, new MemoryStream(empty));
            else sim.Liquids.Remove("sea");
        };
        sim.World.Changed += meddle;
        sim.Liquids.Add("sea", "water", Sea, 2);
        Assert.Empty(sim.Liquids.All);
        Assert.True(Total(sim) > 0);
        load = true;
        sim.Liquids.Add("sea", "water", Sea, 3);
        Assert.Empty(sim.Liquids.All);
        Assert.Equal(0, Total(sim));
        sim.World.Changed -= meddle;
        Run(sim, 60);
        Assert.Equal(0, Total(sim));
    }

    /// <summary>The source is there like any other change of the world that somebody could not bear to hear of, and whoever hears of it finds it complete.</summary>
    [Fact]
    public void ASourceOfALevelIsCompleteWhenItsFirstWaterIsToldAndStaysIfAHandlerThrows()
    {
        var level = Levels.LevelReader.Read(Text);
        var sim = new Simulation(level.World);
        var seen = new HashSet<(int, int, bool)>();
        int heard = 0;
        level.World.Changed += _ =>
        {
            var s = sim.Liquids["sea"];
            seen.Add((s.Speed, s.Course.Count, s.Repeats));
            throw new InvalidTimeZoneException();
        };
        level.World.Changed += _ => heard++;
        var thrown = Assert.ThrowsAny<Exception>(() => level.Build(Levels.LevelLiquids.Register(new Levels.LevelObjectFactories(), sim)));
        Assert.Contains(nameof(InvalidTimeZoneException), thrown.ToString());
        Assert.Equal([(5, 3, true)], seen);
        var sea = Assert.Single(sim.Liquids.All);
        Assert.Equal((5, 3, true, LiquidSource.Units(1.5)), (sea.Speed, sea.Course.Count, sea.Repeats, sea.Level));
        Assert.Equal(4 * 5, heard); // the one layer that is wet
        Assert.Equal(sea.Given, Total(sim));
    }

    /// <summary>A game that waits for calm does not wait for ever when there is no sea, or none any more.</summary>
    [Fact]
    public void WithoutASourceItIsSettled()
    {
        var sim = House();
        Assert.True(sim.Liquids.Settled);
        sim.Step();
        Assert.True(sim.Liquids.Settled);
        sim.Liquids.Add("sea", "water", Sea, 2.5);
        Assert.False(sim.Liquids.Settled);
        Run(sim, 60);
        Assert.False(sim.Liquids.Settled); // on its way through the gate
        sim.Liquids.Remove("sea");
        Until(sim, () => sim.Liquids.Settled && sim.Materials.AwakeCount == 0, 40_000);
        sim.Liquids.Add("sea", "water", Sea, 2.5);
        Assert.False(sim.Liquids.Settled);
        Calm(sim);
    }

    [Fact]
    public void WaterThatRisesPutsAFireOutAndIsTooDeepToWalkThrough()
    {
        var sim = House(door: false);
        var post = sim.World.Entities.Spawn("firewood", Room)!;
        var ends = new List<FireEnd>();
        sim.Fire.Extinguished += (_, why) => ends.Add(why);
        Assert.True(sim.Fire.Ignite(post));
        var sea = sim.Liquids.Add("sea", "water", Sea, 1.3);
        Until(sim, () => ends.Count > 0);
        Assert.Equal(FireEnd.Doused, Assert.Single(ends));
        Calm(sim);
        Assert.True(Nav.IsStandable(sim.World, Behind)); // 0.3 m deep
        sea.SetLevel(1.8);
        Calm(sim);
        Assert.False(Nav.IsStandable(sim.World, Behind));
    }

    [Fact]
    public void AJumpOfTheLevelGoesLayerByLayerAndASaveOnTheWayGoesOnTheSame()
    {
        var sim = House(door: false);
        var sea = sim.Liquids.Add("sea", "water", Sea, 1.4);
        Calm(sim);
        foreach (var (to, way) in new[] { (4.2, new[] { 2 * M, 3 * M, 4 * M }), (1.5, new[] { 4 * M, 3 * M, 2 * M }) })
        {
            sea.SetLevel(to);
            foreach (int level in way)
            {
                Run(sim, 6);
                Assert.Equal(level, sea.Shown);
                Assert.False(sim.Liquids.Settled);
                Assert.Equal(sea.Amount(3), Water(sim, new(0, 3, 0)));
            }
            var again = LoadHouse(Save(sim));
            Run(sim, 6);
            Assert.Equal(sea.Level, sea.Shown);
            Run(sim, 300);
            Run(again, 306);
            Assert.Equal(Save(sim), Save(again));
            Calm(sim);
            LevelIn(sim, Sea.Min, Sea.Max, sea.Level);
            LevelIn(sim, new(5, 1, 1), new(15, 6, 7), sea.Level);
        }
    }

    /// <summary>Rows of cells are dealt with at once, but not where something is in the way.</summary>
    [Fact]
    public void AWideSeaWithThingsInItIsLevelAfterEveryStepItMoves()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), sand = w.Materials.Id("sand");
        w.SetSolidBox(new(-20, -1, -20), new(59, 0, 59), stone);
        w.SetSolidBox(new(3, 1, 5), new(9, 2, 30), stone);
        for (int i = 0; i < 40; i++) w.SetSolid(new(i, 1, i), stone);
        for (int i = 0; i < 10; i++) w.SetFill(new(-10 + i, 1, 40), sand, 255);
        var sim = new Simulation(w);
        sim.Materials.Bounds = (-20, -20, 59, 59);
        sim.Materials.LiquidWalls = WorldSides.All;
        var sea = sim.Liquids.Add("sea", "water", new Box3(new(-20, 1, -20), new(59, 5, 59)), 1.6);
        Run(sim, 60);
        foreach (double to in new[] { 3.3, 0.7, 2 })
        {
            sea.MoveTo(to, 4);
            for (int i = 0; i < 45; i++)
            {
                Run(sim, 6);
                foreach (var c in new Box3(new(-20, 1, -20), new(59, 5, 59)).Cells())
                    if (!w.IsFullSolid(c) && w.GetFill(c) is var (mat, amount) && mat != sand)
                        Assert.True(amount == sea.Amount(c.Y), $"{c}: {amount} at {sea.Shown}");
            }
            Assert.Equal(sea.Given - sea.Taken, TotalFill(sim) - 10 * M);
        }
        Until(sim, () => sim.Liquids.Settled && sim.Materials.AwakeCount == 0);
    }

    [Fact]
    public void ACalmSeaCostsNothing()
    {
        var sim = House();
        sim.Liquids.Add("sea", "water", Sea, 2.5);
        Calm(sim);
        for (int i = 0; i < 20; i++) sim.Step();
        Assert.Equal(0, Allocations.Of(() => { for (int i = 0; i < 60; i++) sim.Step(); }));
    }

    // ---- levels and scenarios ----

    private const string Text = """
        level 1
        size 12 5 5
        legend
        # = solid stone
        end
        box # 0,0,0..11,0,4
        box # 4,1,0..4,4,4
        wall none 4,1,2..4,1,2 around
        zone sea 0,1,0..3,4,4
        object source 0,0,0 name=sea liquid=water zone=@sea course=0:1.5,10:2.5,20:1.5 speed=5 repeat=true
        object edge 0,0,0
        """;

    private static Simulation Build(string text)
    {
        var level = Levels.LevelReader.Read(text);
        var sim = new Simulation(level.World);
        Assert.Empty(level.Build(Levels.LevelLiquids.Register(new Levels.LevelObjectFactories(), sim)));
        return sim;
    }

    [Fact]
    public void ALevelSaysWhereTheSeaIsAndWhatItsEdgeIs()
    {
        var sim = Build(Text);
        var sea = sim.Liquids["sea"];
        Assert.Equal((5, true, 3), (sea.Speed, sea.Repeats, sea.Course.Count));
        Assert.Equal(((0, 0, 11, 4), WorldSides.All), (sim.Materials.Bounds!.Value, sim.Materials.LiquidWalls));
        Run(sim, 600);
        Assert.Equal(2.5, sea.Metres, 2);
        Assert.Equal(M, Water(sim, new(0, 1, 0)));
        Assert.Equal(WorldSides.North | WorldSides.East, Build(Text.Replace("object edge 0,0,0", "object edge 0,0,0 walls=n,e")).Materials.LiquidWalls);
        // All round the house, and shut until the game opens it.
        var round = Build(Text.Replace("0,1,0..3,4,4", "0,1,0..11,4,4\nzone house 4,1,1..8,4,3").Replace("zone=@sea", "zone=@sea without=@house closed=true"));
        Assert.Equal(12 * 5 * 4 - 5 * 3 * 4, round.Liquids["sea"].Mouth.Sum(b => b.CellCount));
        Assert.Equal((false, 0), (round.Liquids["sea"].Open, Total(round)));
        Assert.True(Total(sim) > 0);
        foreach (var (from, to, says) in new[]
        {
            ("liquid=water", "liquid=stone", "no liquid 'stone'"), ("name=sea ", "", "needs name="), ("speed=5", "speed=0", "speed=0"), ("speed=5", "level=2", "either"),
            ("course=0:1.5,10:2.5,20:1.5", "", "either"), ("10:2.5", "10", "second:metres"), ("10:2.5", "0:2.5", "one another"), ("10:2.5", "10:9e9", "number"), ("speed=5", "spede=5", "no spede="),
            ("speed=5", "without=@house", "'@house'"), ("speed=5", "without=house", "without=@"), ("speed=5", "without=@sea", "1 to 1024 boxes"),
            ("object edge 0,0,0", "object edge 0,0,0 walls=x", "'x'"),
        })
        {
            Assert.Contains(from, Text);
            Assert.Contains(says, Assert.ThrowsAny<Exception>(() => Build(Text.Replace(from, to))).ToString());
        }
    }

    [Fact]
    public void AScenarioMovesTheLevelAndAsksForIt()
    {
        const string json = """
            {
              "flags": { "flooded": false },
              "timers": [ { "name": "look", "after": "1s", "every": "1s", "start": true } ],
              "triggers": [
                { "name": "tide", "on": { "event": "storm" }, "do": [ { "level": "sea", "to": 310, "over": "20s" }, { "level": "nowhere", "to": 5 } ] },
                { "name": "seen", "on": { "timer": "look" }, "if": "level('sea') >= 310", "do": [ { "set": "flooded", "to": true } ] }
              ]
            }
            """;
        var sim = House();
        var sea = sim.Liquids.Add("sea", "water", Sea, 1.5);
        sim.Scenario.LoadJson(json);
        string written = sim.Scenario.ToJson();
        var other = House();
        other.Scenario.LoadJson(written);
        Assert.Equal(written, other.Scenario.ToJson());
        Assert.Contains("\"over\"", written);
        sim.Scenario.Raise("storm");
        Run(sim, 660);
        Assert.Equal(2.38, sea.Metres, 2);
        Assert.False(sim.Scenario.State.Flag("flooded"));
        Run(sim, 700);
        Assert.Equal(3.1, sea.Metres, 2);
        Assert.True(sim.Scenario.State.Flag("flooded"));
        Assert.ThrowsAny<Exception>(() => House().Scenario.LoadJson(json.Replace("310, \"over\"", "3100000, \"over\"")));
        Assert.ThrowsAny<Exception>(() => House().Scenario.LoadJson(json.Replace("\"to\": 5", "\"too\": 5")));
    }
}
