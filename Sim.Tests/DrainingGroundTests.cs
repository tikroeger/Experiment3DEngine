using Sim;

namespace Sim.Tests;

/// <summary>Ground that takes up liquid (<see cref="MaterialDef.Drain"/>): exact, slow, through snow, and not by default.</summary>
public class DrainingGroundTests
{
    private const int Size = 12;

    private static long Total(World w, string mat) => ThawTests.Total(w, w.Materials.Id(mat));

    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    /// <summary>A yard with a stone wall round it: nothing can run off.</summary>
    private static World Yard(string ground)
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 4, Size - 1), w.Materials.Id("stone"));
        w.SetSolidBox(new(1, 0, 1), new(Size - 2, 0, Size - 2), w.Materials.Id(ground));
        w.SetSolidBox(new(1, 1, 1), new(Size - 2, 4, Size - 2), MaterialTable.Air);
        return w;
    }

    private static void Fill(World w, int y, string mat, byte amount)
    {
        for (int z = 1; z < Size - 1; z++)
        for (int x = 1; x < Size - 1; x++)
            w.SetFill(new(x, y, z), w.Materials.Id(mat), amount);
    }

    [Fact]
    public void WaterSinksIntoSoilExactlyAndSlowlyAndThenAllIsAtRest()
    {
        var w = Yard("soil");
        var sim = new MaterialSim(w);
        Fill(w, 1, "water", 30);
        const long all = 30 * 100;
        for (int step = 1; sim.AwakeCount > 0; step++)
        {
            Assert.True(step < 400);
            sim.Step();
            Assert.Equal(all, Total(w, "water") + sim.Drained);
            // 3/32 of a unit a step from each cell, give or take the unit it is rounded to.
            if (step <= 200) Assert.InRange(sim.Drained, 100 * (step * 3 / 32 - 1), 100 * (step * 3 / 32 + 2));
        }
        Assert.Equal(all, sim.Drained);
    }

    [Fact]
    public void OtherGroundKeepsItsWater()
    {
        foreach (string ground in new[] { "stone", "grass", "wood" })
        {
            var w = Yard(ground);
            var sim = new MaterialSim(w);
            Fill(w, 1, "water", 30);
            for (int i = 0; i < 200; i++) sim.Step();
            Assert.Equal((3000, 0, 0), (Total(w, "water"), sim.Drained, sim.AwakeCount));
        }
    }

    [Theory]
    [InlineData("sand")]
    [InlineData("rubble")] // not cold snow, which takes the water up itself
    public void WaterOnTopOfGrainsReachesTheGround(string grains)
    {
        var w = Yard("soil");
        var sim = new MaterialSim(w);
        Fill(w, 1, grains, 255);
        Fill(w, 2, grains, 200);
        w.SetFill(new(5, 3, 5), w.Materials.Id("water"), 100);
        long before = Total(w, grains);
        for (int i = 0; i < 3000 && sim.AwakeCount > 0; i++) sim.Step();
        Assert.Equal((0, 0, 100), (sim.AwakeCount, Total(w, "water"), sim.Drained));
        Assert.Equal(before, Total(w, grains));
    }

    [Fact]
    public void AHalfBlockAndAThinFloorOfItDrainToo()
    {
        var w = Yard("stone");
        var sim = new MaterialSim(w);
        ushort soil = w.Materials.Id("soil"), water = w.Materials.Id("water");
        foreach (int z in new[] { 5, 10 }) // two basins
            w.SetSolidBox(new(1, 1, z), new(Size - 2, 2, z), w.Materials.Id("stone"));
        for (int z = 1; z < 5; z++)
        for (int x = 1; x < Size - 1; x++)
        {
            w.SetSolid(new(x, 1, z), soil, CellShape.Slab);
            w.SetFill(new(x, 1, z), water, 20);
            w.SetFace(new(x, 1, z + 5), Axis.Y, soil);
            w.SetFill(new(x, 1, z + 5), water, 20);
        }
        long all = Total(w, "water");
        for (int i = 0; i < 1000 && sim.AwakeCount > 0; i++) sim.Step();
        Assert.Equal((0, all), (Total(w, "water"), sim.Drained));
    }

    /// <summary>What asked for this: a closed yard full of snow thaws, and stands dry instead of under water.</summary>
    [Theory]
    [InlineData("soil", true)]
    [InlineData("stone", false)]
    public void AWalledYardThawsDryOnSoil(string ground, bool dry)
    {
        var w = Yard(ground);
        var sim = new Simulation(w) { WeatherArea = (1, 1, Size - 2, Size - 2, 8) };
        Fill(w, 1, "snow", 255);
        Fill(w, 2, "snow", 120);
        w.AmbientTemperatureUnits = 8 * World.TemperatureScale;
        for (int i = 0; i < 6 * 6000 && (Total(w, "snow") > 0 || sim.Materials.AwakeCount > 0); i++) sim.Step();
        Assert.Equal(0, Total(w, "snow"));
        if (dry) Assert.Equal(0, Total(w, "water"));
        else Assert.True(Total(w, "water") > 5000);
    }

    /// <summary>
    /// Snow thaws unevenly. The cells that are bare first must not become wells for the meltwater
    /// of all the snow round them, upright columns of water as high as the snow.
    /// </summary>
    [Fact]
    public void AThawInDeepSnowLeavesNoColumnsOfWater()
    {
        const int n = 40;
        var w = new World(MaterialTable.CreateDefault());
        ushort snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        w.SetSolidBox(new(0, 0, 0), new(n + 1, 3, n + 1), w.Materials.Id("stone"));
        w.SetSolidBox(new(1, 0, 1), new(n, 0, n), w.Materials.Id("soil"));
        w.SetSolidBox(new(1, 1, 1), new(n, 3, n), MaterialTable.Air);
        var sim = new Simulation(w) { WeatherArea = (1, 1, n, n, 8), AmbientRate = (8, 25) };
        for (int z = 1; z <= n; z++)
        for (int x = 1; x <= n; x++)
            w.SetFill(new(x, 1, z), snow, (byte)(150 + (x * 31 + z * 17) % 100));
        w.AmbientTemperatureUnits = 6 * World.TemperatureScale;
        int highest = 0;
        long most = 0;
        for (int step = 0; step < 40_000 && Total(w, "snow") > 0; step++)
        {
            for (int i = 0; i < Simulation.MaterialInterval; i++) sim.Step();
            if (step % 10 != 0) continue;
            most = Math.Max(most, Total(w, "water"));
            for (int z = 1; z <= n; z++)
            for (int x = 1; x <= n; x++)
                if (w.GetFill(new(x, 1, z)) is var (mat, amt) && mat == water) highest = Math.Max(highest, amt);
        }
        Assert.Equal(0, Total(w, "snow"));
        Assert.True(highest <= 64, $"water stood {highest} of 255 high in a cell, {most} units at most in all");
    }

    [Fact]
    public void ASaveInTheMiddleGoesOnExactlyAndKeepsTheCount()
    {
        var w = Yard("soil");
        var sim = new MaterialSim(w);
        Fill(w, 1, "sand", 90);
        Fill(w, 2, "water", 40);
        for (int i = 0; i < 37; i++) sim.Step();
        byte[] save = Saved(w);
        for (int i = 0; i < 90; i++) sim.Step();

        var again = new World(MaterialTable.CreateDefault());
        var other = new MaterialSim(again);
        WorldSerializer.LoadInto(again, new MemoryStream(save));
        Assert.True(other.Drained > 0);
        for (int i = 0; i < 90; i++) other.Step();
        Assert.Equal(sim.Drained, other.Drained);
        Assert.Equal(Saved(w), Saved(again));
    }
}
