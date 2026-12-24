using Sim;

namespace Sim.Tests;

/// <summary>What happens where two fill materials meet: rain on snow, snow in water, meltwater on a slope.</summary>
public class MixedFillTests
{
    private static long Total(World w, ushort mat) => ThawTests.Total(w, mat);

    private static int Settle(MaterialSim sim, int maxSteps = 5000)
    {
        int steps = 0;
        while (sim.AwakeCount > 0 && steps < maxSteps) { sim.Step(); steps++; }
        Assert.True(sim.AwakeCount == 0, $"did not settle within {maxSteps} steps");
        return steps;
    }

    private static World Snowfield(int inner, byte depth)
    {
        var w = ThawTests.Basin(inner);
        ushort snow = w.Materials.Id("snow");
        for (int z = 1; z <= inner; z++)
        for (int x = 1; x <= inner; x++)
            w.SetFill(new(x, 1, z), snow, depth);
        return w;
    }

    [Fact]
    public void RainOnAColdSnowfieldFreezesIntoTheSnow()
    {
        var w = Snowfield(8, 100); // -5 °C
        ushort snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        var sim = new MaterialSim(w);
        long before = Total(w, snow), rained = 0;

        for (int i = 0; i < 200; i++)
        {
            int x = 1 + i * 5 % 8, z = 1 + i * 3 % 8;
            Assert.True(sim.Deposit(x, z, 8, water, 6), "rain lands on snow instead of being refused");
            rained += 6;
            sim.Step();
            // 1 unit of water freezes into 4 units of snow, the reverse of melting.
            Assert.Equal(before + 4 * rained, Total(w, snow) + 4 * Total(w, water));
        }
        Settle(sim);
        Assert.Equal(0, Total(w, water));
        Assert.Equal(before + 4 * rained, Total(w, snow));
    }

    [Fact]
    public void RainOnAWarmSnowfieldLiesOnTopAndComesToRest()
    {
        var w = Snowfield(8, 100);
        w.AmbientTemperature = 3; // no heat simulation and no thaw here: only what water does on snow
        ushort snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        var sim = new MaterialSim(w);
        long before = Total(w, snow);

        for (int i = 0; i < 300; i++)
        {
            Assert.True(sim.Deposit(1 + i * 5 % 8, 1 + i * 3 % 8, 8, water, 6));
            sim.Step();
        }
        Settle(sim); // the water does not wander about for ever
        Assert.Equal(before, Total(w, snow));
        Assert.Equal(300 * 6, Total(w, water));
        // It lies as a sheet on the snow, evened out like water on the ground.
        int min = 255, max = 0;
        for (int z = 1; z <= 8; z++)
        for (int x = 1; x <= 8; x++)
        {
            Assert.Equal((snow, (byte)100), w.GetFill(new(x, 1, z)));
            var (mat, amt) = w.GetFill(new(x, 2, z));
            Assert.True(amt == 0 || mat == water);
            min = Math.Min(min, amt);
            max = Math.Max(max, amt);
        }
        Assert.True(max - min <= 16, $"water on the snow ranges from {min} to {max}");
    }

    [Theory]
    [InlineData(3)]
    [InlineData(-5)]
    public void SnowFallingIntoAPondSinks(int ambient)
    {
        var w = ThawTests.Basin(4);
        w.AmbientTemperature = ambient;
        ushort snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        for (int z = 1; z <= 4; z++)
        for (int x = 1; x <= 4; x++)
        {
            w.SetFill(new(x, 1, z), water, 255);
            w.SetFill(new(x, 2, z), water, 120);
        }
        var sim = new MaterialSim(w);
        Settle(sim);
        long waterBefore = Total(w, water), snowed = 0;

        for (int i = 0; i < 40; i++)
        {
            Assert.True(sim.Deposit(2, 2, 8, snow, 10), "snow lands on water instead of being refused");
            snowed += 10;
            sim.Step();
            Assert.Equal(4 * waterBefore + snowed, Total(w, snow) + 4 * Total(w, water));
        }
        Settle(sim);

        Assert.Equal(snow, w.GetFill(new(2, 1, 2)).Mat); // on the bottom
        Assert.True(Total(w, water) > 0);
        Assert.Equal(4 * waterBefore + snowed, Total(w, snow) + 4 * Total(w, water));
        if (ambient > 0)
        {
            // Too warm to freeze anything: all the water is still there, on top of the snow.
            Assert.Equal(waterBefore, Total(w, water));
            Assert.Equal(snowed, Total(w, snow));
            for (int y = 1; y <= 3; y++)
                if (w.GetFill(new(2, y, 2)).Mat == water)
                    Assert.NotEqual(snow, w.GetFill(new(2, y + 1, 2)).Mat);
        }
    }

    [Fact]
    public void MeltwaterFromASnowbankRunsDownhill()
    {
        // A basin whose left half is a terrace one cell higher; the snowbank lies on the terrace.
        var w = ThawTests.Basin(10);
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        w.SetSolidBox(new(1, 1, 1), new(5, 1, 10), stone);
        for (int z = 1; z <= 10; z++)
        for (int x = 1; x <= 4; x++)
            w.SetFill(new(x, 2, z), snow, 200);
        long before = Total(w, snow);

        var sim = new Simulation(w) { WeatherArea = (1, 1, 10, 10, 8) };
        w.AmbientTemperature = 8;
        for (int i = 0; i < 4000 * Simulation.MaterialInterval && Total(w, snow) > 0; i++) sim.Step();
        for (int i = 0; i < 300 * Simulation.MaterialInterval; i++) sim.Step();

        Assert.Equal(0, Total(w, snow));
        long all = Total(w, water), low = 0;
        for (int z = 1; z <= 10; z++)
        for (int x = 6; x <= 10; x++)
            low += w.GetFill(new(x, 1, z)).Amt;
        Assert.Equal(before, 4 * all + sim.Air.Thermal.RemainderLost);
        Assert.True(low > all * 75 / 100, $"{low} of {all} water reached the low ground");
    }

    [Fact]
    public void WaterFreezesIntoColdSnowButNotIntoSnowThatIsWarm()
    {
        var w = Snowfield(4, 100);
        ushort snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        var sim = new MaterialSim(w);
        w.SetTemperature(new(3, 1, 3), 2); // one cell of snow warmed above freezing
        w.SetFill(new(1, 2, 1), water, 5);
        w.SetFill(new(3, 2, 3), water, 5);
        Settle(sim);

        Assert.Equal((snow, (byte)120), w.GetFill(new(1, 1, 1))); // 5 water became 20 snow
        Assert.Equal(0, w.GetFill(new(1, 2, 1)).Amt);
        Assert.Equal((snow, (byte)100), w.GetFill(new(3, 1, 3)));
        Assert.Equal((water, (byte)5), w.GetFill(new(3, 2, 3)));  // a puddle on the warm snow
    }

    [Fact]
    public void WaterOnSnowThatIsFullFreezesInPlace()
    {
        var w = Snowfield(3, 255);
        ushort snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        var sim = new MaterialSim(w);
        w.SetFill(new(2, 2, 2), water, 7);
        long before = Total(w, snow) + 4 * Total(w, water);
        Settle(sim);
        Assert.Equal(0, Total(w, water));
        Assert.Equal(before, Total(w, snow));
    }
}
