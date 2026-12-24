using Sim;

namespace Sim.Tests;

/// <summary>
/// Liquid meeting snow or sand, one above the other. A cell holds one material, so each has
/// to end up lying on something: liquid runs out through grains, snow floats (and melts into
/// warm water), sand sinks once there is enough of it to take the liquid's place.
/// </summary>
public class LiquidAndGrainsTests
{
    private static long Total(World w, ushort mat) => ThawTests.Total(w, mat);

    private static int Settle(MaterialSim sim, int maxSteps = 5000)
    {
        int steps = 0;
        while (sim.AwakeCount > 0 && steps < maxSteps) { sim.Step(); steps++; }
        Assert.True(sim.AwakeCount == 0, $"did not settle within {maxSteps} steps");
        return steps;
    }

    /// <summary>Cells of liquid lying on a cell of snow or sand that is not full to the brim: liquid hanging in the air.</summary>
    private static int LiquidHanging(World w)
    {
        int count = 0;
        foreach (var (cc, chunk) in w.Chunks)
        for (int i = 0; i < Chunk.Volume; i++)
        {
            if (chunk.FillAmt[i] == 0 || w.Materials[chunk.FillMat[i]].Kind != MaterialKind.Liquid) continue;
            var c = World.CellAt(cc, i);
            if (w.HasFloorIn(c)) continue;
            var (mat, amt) = w.GetFill(c + Int3.Down);
            if (amt is > 0 and < 255 && w.Materials[mat].Kind == MaterialKind.Granular) count++;
        }
        return count;
    }

    /// <summary>Cells of liquid lying on snow or sand at all.</summary>
    private static int LiquidOnGrains(World w)
    {
        int count = 0;
        foreach (var (cc, chunk) in w.Chunks)
        for (int i = 0; i < Chunk.Volume; i++)
        {
            if (chunk.FillAmt[i] == 0 || w.Materials[chunk.FillMat[i]].Kind != MaterialKind.Liquid) continue;
            var c = World.CellAt(cc, i);
            if (w.HasFloorIn(c)) continue;
            var (mat, amt) = w.GetFill(c + Int3.Down);
            if (amt > 0 && w.Materials[mat].Kind == MaterialKind.Granular) count++;
        }
        return count;
    }

    // ---- snow and a pond ----

    private const int PondX0 = 24, PondX1 = 28, PondZ0 = 21, PondZ1 = 27, PondCells = 35;

    /// <summary>
    /// The defect this began with: a little snow on the pond lifted whole cells of water a
    /// level up. Now the water never leaves its level, at any step, and stays as it was.
    /// </summary>
    [Fact]
    public void ThePondInTheDemoWorldStaysLevelUnderSnowfall()
    {
        var w = DemoWorld.Create(); // -5 °C
        ushort water = w.Materials.Id("water"), snow = w.Materials.Id("snow");
        var sim = new Simulation(w) { WeatherArea = (0, 0, DemoWorld.Size - 1, DemoWorld.Size - 1, DemoWorld.TopY), Snowfall = 60 };
        long waterBefore = Total(w, water);
        Assert.Equal(PondCells * 200, waterBefore);

        void AssertLevel()
        {
            for (int z = PondZ0; z <= PondZ1; z++)
            for (int x = PondX0; x <= PondX1; x++)
            {
                Assert.Equal((water, (byte)200), w.GetFill(new(x, 0, z)));
                for (int y = 1; y <= 4; y++)
                    Assert.NotEqual(water, w.GetFill(new(x, y, z)).Mat);
            }
        }

        for (int tick = 0; tick < 60 * 60; tick++)
        {
            sim.Step();
            if (tick % Simulation.MaterialInterval == 0) AssertLevel();
        }
        Assert.True(w.GetFill(new(26, 1, 24)).Mat == snow, "snow lies on the pond");
        sim.Snowfall = 0;
        for (int i = 0; i < 60 * 60 && sim.Materials.AwakeCount > 0; i++) sim.Step();
        Assert.Equal(0, sim.Materials.AwakeCount);
        AssertLevel();
        Assert.Equal(waterBefore, Total(w, water));
    }

    [Fact]
    public void SnowFallingIntoWarmWaterMeltsIntoItFourToOne()
    {
        var w = ThawTests.Basin(4);
        w.AmbientTemperature = 3;
        ushort snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        for (int z = 1; z <= 4; z++)
        for (int x = 1; x <= 4; x++)
            w.SetFill(new(x, 1, z), water, 120);
        var sim = new MaterialSim(w);
        Settle(sim);
        long waterBefore = Total(w, water), snowed = 0;

        for (int i = 0; i < 60; i++)
        {
            Assert.True(sim.Deposit(2, 2, 8, snow, 10), "snow lands on water instead of being refused");
            snowed += 10;
            sim.Step();
            sim.Step();
            Assert.Equal(4 * waterBefore + snowed, Total(w, snow) + 4 * Total(w, water));
            // 10 is two quanta of 4 and a rest of 2; the rests add up to whole quanta in turn.
            Assert.InRange(Total(w, snow), 0, 3);
            Assert.Equal(0, w.GetFill(new(2, 3, 2)).Amt);
        }
        Settle(sim);
        Assert.Equal(waterBefore + snowed / 4, Total(w, water));
        Assert.Equal(0, Total(w, snow));
        // The pond rose by the volume of the meltwater and is level.
        for (int z = 1; z <= 4; z++)
        for (int x = 1; x <= 4; x++)
            Assert.InRange(w.GetFill(new(x, 1, z)).Amt, 120 + 150 / 16 - 3, 120 + 150 / 16 + 4);
    }

    [Fact]
    public void SnowOnFreezingWaterLiesOnItAndTheWaterStaysPut()
    {
        var w = ThawTests.Basin(4); // -5 °C
        ushort snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        for (int z = 1; z <= 4; z++)
        for (int x = 1; x <= 4; x++)
            w.SetFill(new(x, 1, z), water, 120);
        var sim = new MaterialSim(w);
        Settle(sim);

        for (int i = 0; i < 100; i++)
        {
            Assert.True(sim.Deposit(2, 2, 8, snow, 10));
            sim.Step();
        }
        Settle(sim);
        Assert.Equal(1000, Total(w, snow));
        for (int z = 1; z <= 4; z++)
        for (int x = 1; x <= 4; x++)
        {
            Assert.Equal((water, (byte)120), w.GetFill(new(x, 1, z)));
            var (mat, amt) = w.GetFill(new(x, 2, z));
            Assert.True(amt == 0 || mat == snow);
        }
        Assert.True(w.GetFill(new(2, 2, 2)).Amt > 0);
    }

    [Fact]
    public void AFullCellOfSnowStillFloats()
    {
        var w = ThawTests.Basin(1);
        ushort snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        w.SetFill(new(1, 1, 1), water, 255);
        w.SetFill(new(1, 2, 1), snow, 255);
        var sim = new MaterialSim(w);
        Settle(sim);
        Assert.Equal((water, (byte)255), w.GetFill(new(1, 1, 1)));
        Assert.Equal((snow, (byte)255), w.GetFill(new(1, 2, 1)));
    }

    // ---- sand and water ----

    /// <summary>A basin 5 × 5 inside, with water of the same depth in every cell.</summary>
    private static World Pool(byte depth, int layers = 1)
    {
        var w = ThawTests.Basin(5);
        ushort water = w.Materials.Id("water");
        for (int z = 1; z <= 5; z++)
        for (int x = 1; x <= 5; x++)
        {
            for (int y = 1; y < layers; y++) w.SetFill(new(x, y, z), water, 255);
            w.SetFill(new(x, layers, z), water, depth);
        }
        return w;
    }

    [Fact]
    public void ALittleSandWaitsOnTheWaterAndMovesNothing()
    {
        var w = Pool(100);
        ushort sand = w.Materials.Id("sand"), water = w.Materials.Id("water");
        var sim = new MaterialSim(w);
        Settle(sim);
        Assert.True(sim.Deposit(3, 3, 8, sand, 60));
        Settle(sim);
        Assert.Equal((sand, (byte)60), w.GetFill(new(3, 2, 3))); // it has not spread over the water either
        Assert.Equal(60, Total(w, sand));
        for (int z = 1; z <= 5; z++)
        for (int x = 1; x <= 5; x++)
            Assert.Equal((water, (byte)100), w.GetFill(new(x, 1, z)));
    }

    /// <summary>
    /// Sand poured into shallow water: once as much has gathered as there is water in the
    /// cell, it stands on the bottom and the water it replaced, exactly that, has gone to the
    /// rest of the pool. No water is ever left standing on top of the sand.
    /// </summary>
    [Fact]
    public void SandPouredIntoShallowWaterTakesItsPlaceAndTheLevelRisesByWhatItDisplaced()
    {
        var w = Pool(100);
        ushort sand = w.Materials.Id("sand"), water = w.Materials.Id("water");
        var sim = new MaterialSim(w);
        Settle(sim);

        int poured = 0;
        for (int i = 0; i < 12; i++)
        {
            Assert.True(sim.Deposit(3, 3, 8, sand, 10));
            poured += 10;
            sim.Step();
            sim.Step();
            Assert.Equal(0, LiquidHanging(w));
            Assert.Equal(25 * 100, Total(w, water));
            Assert.Equal(poured, Total(w, sand));
        }
        Settle(sim);
        Assert.Equal((sand, (byte)120), w.GetFill(new(3, 1, 3)));
        Assert.Equal(0, w.GetFill(new(3, 2, 3)).Amt);
        // 100 units displaced, shared by the other 24 cells: 4 each and 4 over.
        long others = 0;
        for (int z = 1; z <= 5; z++)
        for (int x = 1; x <= 5; x++)
        {
            if (x == 3 && z == 3) continue;
            var (mat, amt) = w.GetFill(new(x, 1, z));
            Assert.Equal(water, mat);
            Assert.InRange(amt, 96, 112); // level, as far as water levels (within a few units from cell to cell)
            others += amt;
            Assert.Equal(0, w.GetFill(new(x, 2, z)).Amt);
        }
        Assert.Equal(24 * 100 + 100, others);
    }

    /// <summary>In deep water sand goes down a whole cell at a time, and the surface rises by exactly its volume.</summary>
    [Fact]
    public void SandPouredIntoDeepWaterPilesOnTheBottomAndRaisesTheSurfaceByItsVolume()
    {
        var w = Pool(40, layers: 2); // 255 + 40 deep
        ushort sand = w.Materials.Id("sand"), water = w.Materials.Id("water");
        var sim = new MaterialSim(w);
        Settle(sim);
        long waterBefore = Total(w, water);

        const int Poured = 2 * 255;
        for (int n = 0; n < Poured; n += 15)
        {
            Assert.True(sim.Deposit(3, 3, 8, sand, 15));
            for (int k = 0; k < 4; k++) sim.Step();
            Assert.Equal(waterBefore, Total(w, water));
            Assert.Equal(n + 15, Total(w, sand));
        }
        Settle(sim);
        // The sand stands on the bottom as a pillar, two cells high and so out of the water.
        Assert.Equal((sand, (byte)255), w.GetFill(new(3, 1, 3)));
        Assert.Equal((sand, (byte)255), w.GetFill(new(3, 2, 3)));
        Assert.Equal(0, w.GetFill(new(3, 3, 3)).Amt);
        Assert.Equal(0, LiquidHanging(w));
        // All the water is in the other 24 columns, level: it rose by exactly the volume of
        // the sand that is below the surface, which is the water that stood in that column.
        long others = 0;
        for (int z = 1; z <= 5; z++)
        for (int x = 1; x <= 5; x++)
        {
            if (x == 3 && z == 3) continue;
            Assert.Equal((water, (byte)255), w.GetFill(new(x, 1, z)));
            var (mat, amt) = w.GetFill(new(x, 2, z));
            Assert.Equal(water, mat);
            Assert.InRange(amt, 40 + 12 - 10, 40 + 12 + 10); // 295 more over 24 cells: 12 each and 7 over
            others += 255 + amt;
        }
        Assert.Equal(waterBefore, others);
    }

    [Fact]
    public void SandRainedIntoAPoolSettlesWithEverythingAccountedFor()
    {
        var w = Pool(180);
        ushort sand = w.Materials.Id("sand"), water = w.Materials.Id("water");
        var sim = new MaterialSim(w);
        Settle(sim);
        for (int i = 0; i < 800; i++) // 288 a cell: more than the water, and the basin does not overflow
        {
            Assert.True(sim.Deposit(1 + i * 3 % 5, 1 + i * 7 / 5 % 5, 8, sand, 9));
            sim.Step();
            Assert.Equal(25 * 180, Total(w, water));
        }
        Settle(sim);
        Assert.Equal(25 * 180, Total(w, water));
        Assert.Equal(800 * 9, Total(w, sand));
        // The pool has silted up: sand below, the water on top of it, level.
        for (int z = 1; z <= 5; z++)
        for (int x = 1; x <= 5; x++)
            Assert.Equal(sand, w.GetFill(new(x, 1, z)).Mat);
    }

    // ---- water on snow and sand ----

    private static World Field(int size, string material, Func<int, int, int> depth, int margin = 8)
    {
        var w = new World(MaterialTable.CreateDefault());
        // Open ground all round, with a kerb far out so that what runs off can still be counted.
        w.SetSolidBox(new(-margin - 1, 0, -margin - 1), new(size + margin, 1, size + margin), w.Materials.Id("stone"));
        w.SetSolidBox(new(-margin, 1, -margin), new(size - 1 + margin, 1, size - 1 + margin), 0);
        ushort mat = w.Materials.Id(material);
        for (int z = 0; z < size; z++)
        for (int x = 0; x < size; x++)
            w.SetFill(new(x, 1, z), mat, (byte)depth(x, z));
        return w;
    }

    /// <summary>
    /// A snowfield thawing on flat open ground: the meltwater runs out through the snow to
    /// the ground around it. After no material step is any water lying on snow.
    /// </summary>
    [Fact]
    public void MeltwaterOfASnowfieldComesOutAtItsEdgeAndNeverStandsOnTheSnow()
    {
        var w = Field(16, "snow", (x, z) => 120 + (x * 7 + z * 13) % 60);
        ushort snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        long before = Total(w, snow);
        var sim = new Simulation(w) { WeatherArea = (-8, -8, 23, 23, 8), AmbientRate = (8, 25) };
        w.AmbientTemperature = 4;

        int steps = 0, halfway = 0;
        while (Total(w, snow) > 0)
        {
            sim.Step();
            if (sim.Tick % Simulation.MaterialInterval != 0) continue;
            Assert.True(++steps < 20000, "the snow does not go");
            // "Brief" is: not even until the end of the step in which it melted.
            Assert.Equal(0, LiquidOnGrains(w));
            Assert.Equal(before, Total(w, snow) + 4 * Total(w, water) + sim.Air.Thermal.RemainderLost);
            if (halfway == 0 && Total(w, snow) < before / 2)
            {
                halfway = steps;
                // Snow shrinking with the water around it: most of the water is outside the field
                // (the rest stands in holes where a cell of snow has gone altogether).
                long outside = 0;
                for (int z = -8; z < 24; z++)
                for (int x = -8; x < 24; x++)
                    if ((x < 0 || x > 15 || z < 0 || z > 15) && w.GetFill(new(x, 1, z)).Mat == water) outside += w.GetFill(new(x, 1, z)).Amt;
                Assert.True(outside * 4 > Total(w, water) * 3, $"{outside} of {Total(w, water)} water is outside the field");
            }
        }
        Assert.True(halfway > 0);
        for (int i = 0; i < 60 * 60 && sim.Materials.AwakeCount > 0; i++) sim.Step();
        Assert.Equal(0, sim.Materials.AwakeCount);
        Assert.Equal(before, 4 * Total(w, water) + sim.Air.Thermal.RemainderLost);
        Assert.True(sim.Air.Thermal.RemainderLost < 4 * 256, "only the last crumbs of each cell are written off");
    }

    [Theory]
    [InlineData("snow")]
    [InlineData("sand")]
    public void RainOnAHeapRunsThroughItToTheGround(string material)
    {
        var w = Field(6, material, (x, z) => 90 + 30 * ((x + z) % 3));
        ushort water = w.Materials.Id("water"), grains = w.Materials.Id(material);
        for (int z = 1; z < 5; z++)
        for (int x = 1; x < 5; x++)
        {
            w.SetFill(new(x, 1, z), grains, 255);
            w.SetFill(new(x, 2, z), grains, (byte)(60 + 20 * ((x * z) % 4)));
        }
        w.AmbientTemperature = 3; // too warm for the snow to freeze it, and nothing here melts
        var sim = new MaterialSim(w);
        Settle(sim);
        long heap = Total(w, grains);

        for (int i = 0; i < 400; i++)
        {
            Assert.True(sim.Deposit(i * 5 % 6, i * 7 / 6 % 6, 8, water, 6));
            sim.Step();
            // What fell in this step may still be on its way down the two layers; nothing older is.
            Assert.InRange(LiquidOnGrains(w), 0, 2);
        }
        Settle(sim);
        Assert.Equal(0, LiquidOnGrains(w));
        Assert.Equal(heap, Total(w, grains));
        Assert.Equal(400 * 6, Total(w, water));
        long onTheGround = 0;
        foreach (var (cc, chunk) in w.Chunks)
        for (int i = 0; i < Chunk.Volume; i++)
            if (chunk.FillMat[i] == water && World.CellAt(cc, i).Y == 1) onTheGround += chunk.FillAmt[i];
        Assert.Equal(400 * 6, onTheGround);
    }

    [Fact]
    public void RainOnSnowThatFloatsOnAPondGoesThroughItIntoThePond()
    {
        var w = ThawTests.Basin(4); // -5 °C: the snow floats and stays snow; it is full, so nothing freezes into it
        ushort snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        for (int z = 1; z <= 4; z++)
        for (int x = 1; x <= 4; x++)
        {
            w.SetFill(new(x, 1, z), water, 100);
            w.SetFill(new(x, 2, z), snow, 255);
        }
        var sim = new MaterialSim(w);
        Settle(sim);
        Assert.Equal(1600, Total(w, water));
        for (int i = 0; i < 160; i++)
        {
            w.SetFill(new(1 + i % 4, 3, 1 + i / 4 % 4), water, 7);
            w.SetTemperature(new(1 + i % 4, 2, 1 + i / 4 % 4), 1); // this cell of snow is not cold, so it freezes nothing
            sim.Step();
            Assert.Equal(0, LiquidOnGrains(w));
        }
        Settle(sim);
        Assert.Equal(1600 + 160 * 7, Total(w, water));
        Assert.Equal(16 * 255, Total(w, snow));
        for (int z = 1; z <= 4; z++)
        for (int x = 1; x <= 4; x++)
        {
            Assert.Equal(water, w.GetFill(new(x, 1, z)).Mat);
            Assert.InRange(w.GetFill(new(x, 1, z)).Amt, 170 - 8, 170 + 8);
            Assert.Equal((snow, (byte)255), w.GetFill(new(x, 2, z)));
        }
    }

    [Fact]
    public void WaterWithNoWayOutOfTheSnowStaysOnTopAndComesToRest()
    {
        // A basin filled with snow from wall to wall: a hollow that is full.
        var w = ThawTests.Basin(6);
        w.AmbientTemperature = 3;
        ushort snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        for (int z = 1; z <= 6; z++)
        for (int x = 1; x <= 6; x++)
            w.SetFill(new(x, 1, z), snow, 150);
        var sim = new MaterialSim(w);
        for (int i = 0; i < 100; i++)
        {
            Assert.True(sim.Deposit(1 + i % 6, 1 + i / 6 % 6, 8, water, 12));
            sim.Step();
        }
        Settle(sim);
        Assert.Equal(1200, Total(w, water));
        Assert.Equal(36 * 150, Total(w, snow));
        Assert.Equal(1200, Enumerable.Range(0, 36).Sum(i => (int)w.GetFill(new(1 + i % 6, 2, 1 + i / 6)).Amt));
    }

    /// <summary>
    /// A cool room, snow on most of the floor, steam let in above it. The water that condenses
    /// used to stay on the snow in sheets and columns; now it runs through to the bare floor.
    /// </summary>
    [Fact]
    public void WaterCondensingOverSnowRunsThroughItToTheFloor()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow"), water = w.Materials.Id("water"), steam = w.Materials.Id("steam");
        w.AmbientTemperature = 5;
        w.SetSolidBox(new(0, 0, 0), new(11, 7, 11), stone);
        w.SetSolidBox(new(1, 1, 1), new(10, 6, 10), 0);
        for (int z = 1; z <= 10; z++)
        for (int x = 1; x <= 8; x++)
            w.SetFill(new(x, 1, z), snow, (byte)(100 + (x * 7 + z * 13) % 80));
        long snowBefore = Total(w, snow);
        var sim = new Simulation(w);
        sim.Air.Gas.SetEmitter(new(5, 5, 5), steam, 40);

        // Water keeps arriving under the steam, and each drop is on the snow for the step in which
        // it lands. So there is always a little there, but it does not gather: never more than
        // a few steps' worth, while what has come through grows into the thousands.
        int most = 0;
        for (int tick = 0; tick < 60 * 60; tick++)
        {
            sim.Step();
            if (sim.Tick % Simulation.MaterialInterval != 0) continue;
            int onSnow = 0;
            for (int z = 1; z <= 10; z++)
            for (int x = 1; x <= 8; x++)
            for (int y = 2; y <= 6; y++)
                if (w.GetFill(new(x, y, z)).Mat == water && w.GetFill(new(x, y - 1, z)).Mat == snow) onSnow += w.GetFill(new(x, y, z)).Amt;
            most = Math.Max(most, onSnow);
        }
        Assert.True(most <= 40, $"up to {most} units of water on the snow at once");
        Assert.True(Total(w, water) > 2000);
        sim.Air.Gas.RemoveEmitter(new(5, 5, 5), steam);
        for (int i = 0; i < 60 * 240 && (sim.Materials.AwakeCount > 0 || sim.Air.Gas.ActiveCount > 0); i++) sim.Step();
        Assert.Equal(0, sim.Materials.AwakeCount);
        Assert.Equal(0, LiquidOnGrains(w));
        Assert.True(Total(w, water) > 1000, "steam did condense");
        Assert.Equal(snowBefore, Total(w, snow)); // nothing here is warm or cold enough to change the snow
        // All of it is on the strip of bare floor.
        long onBareFloor = 0;
        for (int z = 1; z <= 10; z++)
        for (int x = 9; x <= 10; x++)
            for (int y = 1; y <= 6; y++)
                if (w.GetFill(new(x, y, z)).Mat == water) onBareFloor += w.GetFill(new(x, y, z)).Amt;
        Assert.Equal(Total(w, water), onBareFloor);
    }

    // ---- everything together ----

    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    private static void Configure(Simulation sim)
    {
        sim.WeatherArea = (0, 0, DemoWorld.Size - 1, DemoWorld.Size - 1, DemoWorld.TopY);
        sim.Materials.Bounds = (0, 0, DemoWorld.Size - 1, DemoWorld.Size - 1);
        sim.Snowfall = 20;
        sim.Falling("sand").Rate = 6;
        sim.Falling("water").Rate = 6;
        sim.AmbientRate = (1, 2);
    }

    private static void Run(Simulation sim, int from, int to)
    {
        for (int step = from; step < to; step++)
        {
            if (step % 120 == 0) sim.World.AmbientTemperature = step / 120 % 2 == 0 ? -5 : 4; // frost and thaw by turns
            for (int i = 0; i < Simulation.MaterialInterval; i++) sim.Step();
        }
    }

    [Theory]
    [InlineData(70)]
    [InlineData(200)]
    [InlineData(330)]
    public void ARunWithSnowSandAndRainOverThePondContinuesExactlyFromASave(int split)
    {
        const int End = 420;
        var whole = new Simulation(DemoWorld.Create());
        Configure(whole);
        Run(whole, 0, End);

        var first = new Simulation(DemoWorld.Create());
        Configure(first);
        Run(first, 0, split);
        var second = new Simulation(new World(MaterialTable.CreateDefault()));
        WorldSerializer.LoadInto(second.World, new MemoryStream(Saved(first.World)));
        Configure(second);
        Run(second, split, End);

        Assert.Equal(Saved(whole.World), Saved(second.World));
        // And the same run twice is the same.
        var again = new Simulation(DemoWorld.Create());
        Configure(again);
        Run(again, 0, End);
        Assert.Equal(Saved(whole.World), Saved(again.World));
    }

    [Fact]
    public void ALongRunOfMixedWeatherComesToRestWithEverythingAccountedFor()
    {
        var w = DemoWorld.Create();
        ushort snow = w.Materials.Id("snow"), sand = w.Materials.Id("sand"), water = w.Materials.Id("water");
        // Walls round the edge, so nothing leaves and the sums can be checked.
        for (int i = 0; i < DemoWorld.Size; i++)
        for (int y = 1; y <= DemoWorld.TopY; y++)
        {
            w.SetFace(new(i, y, 0), Axis.Z, 1);
            w.SetFace(new(i, y, DemoWorld.Size), Axis.Z, 1);
            w.SetFace(new(0, y, i), Axis.X, 1);
            w.SetFace(new(DemoWorld.Size, y, i), Axis.X, 1);
        }
        var sim = new Simulation(w);
        Configure(sim);
        sim.Materials.Bounds = null;
        sim.ThawColumns = 0; // the conversions are tested elsewhere; here it is what moves
        sim.World.AmbientTemperature = 3;
        long snowBefore = Total(w, snow), sandBefore = Total(w, sand), waterBefore = Total(w, water);
        long snowFell = 0, sandFell = 0, rain = 0;
        // Precipitation by hand, to know exactly how much came down.
        sim.Weather.Clear();
        var r = new Random(3);
        for (int step = 0; step < 1500; step++)
        {
            for (int n = 0; n < 12; n++)
            {
                int x = r.Next(DemoWorld.Size), z = r.Next(DemoWorld.Size);
                switch (n % 3)
                {
                    case 0: if (sim.Materials.Deposit(x, z, DemoWorld.TopY, snow, 8)) snowFell += 8; break;
                    case 1: if (sim.Materials.Deposit(x, z, DemoWorld.TopY, sand, 8)) sandFell += 8; break;
                    default: if (sim.Materials.Deposit(x, z, DemoWorld.TopY, water, 8)) rain += 8; break;
                }
            }
            for (int i = 0; i < Simulation.MaterialInterval; i++) sim.Step();
            // Snow that touches the warm pond melts into it; nothing else is converted.
            Assert.Equal(sandBefore + sandFell, Total(w, sand));
            Assert.Equal(snowBefore + snowFell + 4 * (waterBefore + rain), Total(w, snow) + 4 * Total(w, water));
        }
        for (int i = 0; i < 60 * 600 && sim.Materials.AwakeCount > 0; i++) sim.Step();
        Assert.Equal(0, sim.Materials.AwakeCount);
        Assert.Equal(sandBefore + sandFell, Total(w, sand));
        Assert.Equal(snowBefore + snowFell + 4 * (waterBefore + rain), Total(w, snow) + 4 * Total(w, water));
    }

    // ---- what a viewer can read ----

    [Fact]
    public void HeatSourcesAndGasEmittersCanBeListed()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort smoke = w.Materials.Id("smoke"), steam = w.Materials.Id("steam");
        var sim = new Simulation(w);
        Assert.Empty(sim.Air.Thermal.Sources);
        Assert.Empty(sim.Air.Gas.Emitters);

        sim.Air.Thermal.SetSource(new(3, 2, 1), 400);
        sim.Air.Thermal.SetSource(new(-4, 1, 9), -20, maxStepC: 5);
        sim.Air.Gas.SetEmitter(new(3, 2, 1), steam, 7);
        sim.Air.Gas.SetEmitter(new(3, 2, 1), smoke, 40);
        sim.Air.Gas.SetEmitter(new(0, 0, 0), smoke, 1);

        Assert.Equal(
            new[] { new ThermalSim.HeatSource(new(-4, 1, 9), -20, 5), new ThermalSim.HeatSource(new(3, 2, 1), 400, int.MaxValue) },
            sim.Air.Thermal.Sources);
        Assert.Equal(
            new[] { new GasSim.GasEmitter(new(0, 0, 0), smoke, 1), new GasSim.GasEmitter(new(3, 2, 1), steam, 7), new GasSim.GasEmitter(new(3, 2, 1), smoke, 40) }
                .OrderBy(e => (e.Cell.Y, e.Cell.Z, e.Cell.X, e.Mat)),
            sim.Air.Gas.Emitters);

        // After loading, the lists are those of the file.
        var copy = new Simulation(new World(MaterialTable.CreateDefault()));
        WorldSerializer.LoadInto(copy.World, new MemoryStream(Saved(w)));
        Assert.Equal(sim.Air.Thermal.Sources, copy.Air.Thermal.Sources);
        Assert.Equal(sim.Air.Gas.Emitters, copy.Air.Gas.Emitters);

        sim.Air.Thermal.RemoveSource(new(3, 2, 1));
        sim.Air.Gas.RemoveEmitter(new(3, 2, 1), smoke);
        Assert.Single(sim.Air.Thermal.Sources);
        Assert.Equal(2, sim.Air.Gas.Emitters.Count);
    }
}
