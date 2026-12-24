using Sim;

namespace Sim.Tests;

/// <summary>What closes a column against the sky: full blocks, half blocks and thin floors, for everything that comes from above.</summary>
public class CoverTests
{
    private static long Total(World w, ushort mat) => ThawTests.Total(w, mat);

    /// <summary>
    /// A basin (inside 1..8) whose left half, x 1..4, has a roof at y = 3 of half blocks or
    /// thin floor; the right half is open to the sky.
    /// </summary>
    private static World HalfRoofed(bool slabs)
    {
        var w = ThawTests.Basin(8);
        ushort stone = w.Materials.Id("stone"), wood = w.Materials.Id("wood");
        for (int z = 1; z <= 8; z++)
        for (int x = 1; x <= 4; x++)
        {
            if (slabs) w.SetSolid(new(x, 3, z), stone, CellShape.Slab);
            else w.SetFace(new(x, 3, z), Axis.Y, wood);
        }
        return w;
    }

    [Fact]
    public void OneDefinitionOfCover()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone");
        w.SetSolid(new(0, 0, 0), stone);
        w.SetSolid(new(1, 5, 0), stone);
        w.SetSolid(new(2, 5, 0), stone, CellShape.Slab);
        w.SetFace(new(3, 5, 0), Axis.Y, stone);

        Assert.Equal(ColumnCover.Block, w.CoverAt(new(1, 5, 0)));
        Assert.Equal(ColumnCover.Floor, w.CoverAt(new(2, 5, 0)));
        Assert.Equal(ColumnCover.Floor, w.CoverAt(new(3, 5, 0)));
        Assert.Equal(ColumnCover.None, w.CoverAt(new(4, 5, 0)));

        for (int x = 1; x <= 3; x++)
        {
            Assert.False(w.IsExposedToSky(new(x, 4, 0)), $"under the cover at x = {x}");
            Assert.True(w.IsExposedToSky(new(x, 6, 0)));
        }
        Assert.False(w.IsExposedToSky(new(1, 5, 0))); // inside the block
        Assert.True(w.IsExposedToSky(new(2, 5, 0)));  // on the half block
        Assert.True(w.IsExposedToSky(new(3, 5, 0)));  // on the thin floor
        Assert.True(w.IsExposedToSky(new(4, 1, 0)));

        w.SetSolid(new(2, 5, 0), MaterialTable.Air);
        Assert.True(w.IsExposedToSky(new(2, 4, 0)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SnowAndRainCollectOnARoofAndDoNotFallThrough(bool slabs)
    {
        var w = HalfRoofed(slabs);
        ushort snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        w.AmbientTemperature = 3; // so the rain stays rain
        for (int z = 1; z <= 8; z++)
        for (int y = 1; y <= 2; y++)
            w.SetFace(new(5, y, z), Axis.X, w.Materials.Id("wood")); // a wall, so nothing runs in from the open side
        var sim = new MaterialSim(w);

        long snowed = 0, rained = 0;
        for (int i = 0; i < 300; i++)
        {
            int x = 1 + i % 4, z = 1 + i * 3 % 8;
            if (i % 2 == 0) { Assert.True(sim.Deposit(x, z, 9, snow, 6)); snowed += 6; }
            else if (z > 4) { Assert.True(sim.Deposit(x, z, 9, water, 6)); rained += 6; }
            sim.Step();
        }
        for (int i = 0; i < 500; i++) sim.Step();

        for (int z = 1; z <= 8; z++)
        for (int x = 1; x <= 4; x++)
        for (int y = 1; y <= 2; y++)
            Assert.Equal(0, w.GetFill(new(x, y, z)).Amt); // dry under the roof
        Assert.Equal(snowed, Total(w, snow));
        Assert.Equal(rained, Total(w, water));
        Assert.True(w.GetFill(new(1, 3, 1)).Amt > 0, "snow lies on the roof, in the roof's own cell");
    }

    [Fact]
    public void FillOnAHalfBlockRestsOnIt()
    {
        var w = ThawTests.Basin(3);
        ushort stone = w.Materials.Id("stone"), sand = w.Materials.Id("sand");
        w.SetSolid(new(2, 2, 2), stone, CellShape.Slab);
        w.SetFill(new(2, 2, 2), sand, 60);
        w.SetFill(new(2, 3, 2), sand, 40); // falls onto it
        var sim = new MaterialSim(w);
        sim.WakeAll();
        for (int i = 0; i < 200 && sim.AwakeCount > 0; i++) sim.Step();
        Assert.Equal(0, sim.AwakeCount);
        Assert.Equal((sand, (byte)100), w.GetFill(new(2, 2, 2)));
        Assert.Equal(0, w.GetFill(new(2, 1, 2)).Amt);
    }

    [Fact]
    public void DepositDoesNotStackUpThroughAHalfBlock()
    {
        var w = ThawTests.Basin(3);
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
        w.SetFill(new(2, 1, 2), snow, 250);
        w.SetSolid(new(2, 2, 2), stone, CellShape.Slab);
        var sim = new MaterialSim(w);
        // From under the slab there is room for 5 more, not for 20.
        Assert.False(sim.Deposit(2, 2, 1, snow, 20));
        Assert.True(sim.Deposit(2, 2, 1, snow, 5));
        // From the sky it lands on the slab.
        Assert.True(sim.Deposit(2, 2, 9, snow, 20));
        Assert.Equal((snow, (byte)20), w.GetFill(new(2, 2, 2)));
        Assert.Equal((byte)255, w.GetFill(new(2, 1, 2)).Amt);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SnowUnderARoofDoesNotThawButSnowBesideItAndOnItDoes(bool slabs)
    {
        var w = HalfRoofed(slabs);
        ushort snow = w.Materials.Id("snow");
        for (int z = 1; z <= 8; z++)
        for (int x = 1; x <= 8; x++)
            w.SetFill(new(x, 1, z), snow, 60);
        for (int z = 1; z <= 8; z++) w.SetFill(new(2, 3, z), snow, 40); // a drift on the roof
        var sim = new Simulation(w) { WeatherArea = (1, 1, 8, 8, 9) };
        sim.Materials.Bounds = (0, 0, 9, 9);
        w.AmbientTemperature = 10;
        for (int i = 0; i < 3000 * Simulation.MaterialInterval; i++) sim.Step();

        Assert.False(w.IsExposedToSky(new(2, 1, 2)));
        for (int z = 1; z <= 8; z++)
        for (int x = 1; x <= 4; x++)
            Assert.Equal((snow, (byte)60), w.GetFill(new(x, 1, z))); // every unit under the roof is still there
        Assert.Equal(32 * 60, Total(w, snow)); // and nothing else: the open half and the drift on the roof are gone
    }

    [Fact]
    public void SmokeStaysUnderARoofOfHalfBlocks()
    {
        var w = ThermalTests.Room(4, 4);
        ushort stone = w.Materials.Id("stone"), smoke = w.Materials.Id("smoke");
        w.SetSolidBox(new(1, 4, 1), new(4, 5, 4), 0); // open the top of the room to the sky …
        for (int z = 1; z <= 4; z++)
        for (int x = 1; x <= 4; x++)
            w.SetSolid(new(x, 4, z), stone, CellShape.Slab); // … and roof it with half blocks
        var sim = new GasSim(w);
        w.SetGas(new(2, 1, 2), smoke, 250);
        for (int i = 0; i < 2000 && sim.ActiveCount > 0; i++) sim.Step();

        Assert.Equal(0, sim.ActiveCount);
        Assert.Equal(250L * World.GasScale, w.TotalGasFine(smoke)); // none got through or blew away
        Assert.DoesNotContain(w.GasCells(), g => g.Cell.Y >= 4);
    }
}
