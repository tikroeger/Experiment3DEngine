using Sim;

namespace Sim.Tests;

/// <summary>The speed of what the open sky does (thaw, evaporation) can be set exactly, without touching what fire does.</summary>
public class AmbientRateTests
{
    private const int Width = 7, Depth = 22; // 154 columns, not a multiple of the 32 sampled per step

    private static Simulation Yard(out long snowBefore)
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(Width + 1, 4, Depth + 1), stone);
        w.SetSolidBox(new(1, 1, 1), new(Width, 4, Depth), 0);
        for (int z = 1; z <= Depth; z++)
        for (int x = 1; x <= Width; x++)
        {
            w.SetFill(new(x, 1, z), snow, 255);
            w.SetFill(new(x, 2, z), snow, 255);
        }
        snowBefore = ThawTests.Total(w, snow);
        return new Simulation(w) { WeatherArea = (1, 1, Width, Depth, 9) };
    }

    private static void RunMaterialSteps(Simulation sim, int steps)
    {
        for (int i = 0; i < steps * Simulation.MaterialInterval; i++) sim.Step();
    }

    /// <summary>Snow melted per column, on average, after a number of material steps.</summary>
    private static double MeltedPerColumn(Simulation sim, long before) =>
        (before - ThawTests.Total(sim.World, sim.World.Materials.Id("snow"))) / (double)(Width * Depth);

    [Theory]
    [InlineData(1, 1, 400)]
    [InlineData(1, 3, 1200)]
    [InlineData(1, 20, 6000)]
    [InlineData(4, 1, 100)]
    [InlineData(2, 7, 1000)]
    public void TheLongRunMeltIsTheRateTimesTheBaseRate(int num, int den, int steps)
    {
        var sim = Yard(out long before);
        sim.AmbientRate = (num, den);
        sim.World.AmbientTemperature = 1;
        RunMaterialSteps(sim, steps);

        // Snow at 1 °C melts 2/32 of a quantum of 4 units per step: a quarter of a unit.
        double expected = 0.25 * steps * num / den;
        Assert.InRange(MeltedPerColumn(sim, before), expected - 1, expected + 1);
        Assert.Equal(before, ThawTests.Total(sim.World, sim.World.Materials.Id("snow"))
            + 4 * ThawTests.Total(sim.World, sim.World.Materials.Id("water")) + sim.Air.Thermal.RemainderLost);
    }

    [Fact]
    public void TheAmbientTemperatureCanBeAFractionOfADegree()
    {
        var sim = Yard(out long before);
        sim.World.AmbientCelsius = 0.25f;
        Assert.Equal(8, sim.World.AmbientTemperatureUnits);
        Assert.Equal(0, sim.World.AmbientTemperature); // whole degrees, rounded down
        RunMaterialSteps(sim, 1600);
        Assert.InRange(MeltedPerColumn(sim, before), 99, 101); // a quarter of the 1 °C rate

        sim.World.AmbientCelsius = -0.5f;
        Assert.Equal(-1, sim.World.AmbientTemperature);
        Assert.Equal(-0.5f, sim.World.GetTemperature(new(3, 8, 3)));
        Assert.False(sim.Air.Thermal.AmbientChangesFill);
    }

    [Fact]
    public void RateZeroStopsTheThawAndDrawsNoRandomNumbers()
    {
        var a = Yard(out long before);
        var b = Yard(out _);
        a.AmbientRate = (0, 1);
        a.World.AmbientTemperature = 6;
        a.Snowfall = b.Snowfall = 2; // b is freezing, so it does not thaw either
        RunMaterialSteps(a, 300);
        RunMaterialSteps(b, 300);

        ushort snow = a.World.Materials.Id("snow");
        Assert.Equal(0, ThawTests.Total(a.World, a.World.Materials.Id("water")));
        Assert.True(ThawTests.Total(a.World, snow) > before);
        Assert.Equal(ThawTests.Total(b.World, snow), ThawTests.Total(a.World, snow));
    }

    [Fact]
    public void TheRateDoesNotChangeWhatAFireMelts()
    {
        long Melted(int num, int den)
        {
            var w = ThermalTests.Room(5, 3); // indoors: no sky, only the fire
            ushort snow = w.Materials.Id("snow");
            for (int z = 1; z <= 5; z++) w.SetFill(new(4, 1, z), snow, 120);
            var sim = new Simulation(w) { WeatherArea = (1, 1, 5, 5, 3), AmbientRate = (num, den) };
            sim.Air.Thermal.SetSource(new(2, 1, 3), 120);
            RunMaterialSteps(sim, 300);
            return 5 * 120 - ThawTests.Total(w, snow);
        }
        long usual = Melted(1, 1);
        Assert.True(usual > 100);
        Assert.Equal(usual, Melted(1, 20));
        Assert.Equal(usual, Melted(0, 1));
        Assert.Equal(usual, Melted(4, 1));
    }

    [Fact]
    public void ANonDefaultRateIsSavedAndTheThawContinuesExactly()
    {
        static byte[] Saved(World w) { using var ms = new MemoryStream(); WorldSerializer.Save(w, ms); return ms.ToArray(); }

        var straight = Yard(out _);
        straight.AmbientRate = (1, 3);
        straight.World.AmbientCelsius = 1.5f;
        RunMaterialSteps(straight, 500);

        var first = Yard(out _);
        first.AmbientRate = (1, 3);
        first.World.AmbientCelsius = 1.5f;
        RunMaterialSteps(first, 173);
        var resumed = new Simulation(new World(MaterialTable.CreateDefault()));
        WorldSerializer.LoadInto(resumed.World, new MemoryStream(Saved(first.World)));
        resumed.WeatherArea = (1, 1, Width, Depth, 9);
        Assert.Equal((1, 3), resumed.AmbientRate);
        Assert.Equal(48, resumed.World.AmbientTemperatureUnits);
        RunMaterialSteps(resumed, 327);

        Assert.Equal(Saved(straight.World), Saved(resumed.World));
    }

    [Fact]
    public void ARateMustBeAProperFraction()
    {
        var sim = Yard(out _);
        Assert.Throws<ArgumentOutOfRangeException>(() => sim.AmbientRate = (1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => sim.AmbientRate = (-1, 2));
    }
}
