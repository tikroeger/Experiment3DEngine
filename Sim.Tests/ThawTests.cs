using Sim;

namespace Sim.Tests;

/// <summary>Melting without a game picking cells: warm weather, a fire lit beside resting snow, and what cooling does to steam.</summary>
public class ThawTests
{
    /// <summary>Stone basin with an open top: the inside spans 1..inner, with walls 3 high so water stays in.</summary>
    internal static World Basin(int inner, MaterialTable? table = null)
    {
        var w = new World(table ?? MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(inner + 1, 3, inner + 1), w.Materials.Id("stone"));
        w.SetSolidBox(new(1, 1, 1), new(inner, 3, inner), 0);
        return w;
    }

    internal static long Total(World w, ushort mat)
    {
        long sum = 0;
        foreach (var chunk in w.Chunks.Values)
            for (int i = 0; i < Chunk.Volume; i++)
                if (chunk.FillMat[i] == mat) sum += chunk.FillAmt[i];
        return sum;
    }

    private static Simulation SnowyBasin(int inner, byte depth, out long snowBefore)
    {
        var w = Basin(inner);
        ushort snow = w.Materials.Id("snow");
        for (int z = 1; z <= inner; z++)
        for (int x = 1; x <= inner; x++)
            w.SetFill(new(x, 1, z), snow, depth);
        snowBefore = Total(w, snow);
        return new Simulation(w) { WeatherArea = (1, 1, inner, inner, 8) };
    }

    private static void RunMaterialSteps(Simulation sim, int steps)
    {
        for (int i = 0; i < steps * Simulation.MaterialInterval; i++) sim.Step();
    }

    [Fact]
    public void SnowUnderTheOpenSkyThawsOnAWarmDayByItself()
    {
        var sim = SnowyBasin(10, 60, out long before);
        var w = sim.World;
        ushort snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        w.AmbientTemperature = 6;

        RunMaterialSteps(sim, 20);
        long partly = Total(w, snow);
        Assert.True(partly < before && partly > 0, $"after a while {partly} of {before} snow is left");
        Assert.Equal(before, Total(w, snow) + 4 * Total(w, water) + sim.Air.Thermal.RemainderLost);

        RunMaterialSteps(sim, 3000);
        Assert.Equal(0, Total(w, snow));
        Assert.Equal(before, 4 * Total(w, water) + sim.Air.Thermal.RemainderLost);
        // The thaw is the weather's doing; no cell is away from ambient and the heat simulation has nothing to do.
        Assert.Equal(0, sim.Air.Thermal.ActiveCount);
        Assert.Empty(w.TemperatureCells());
    }

    [Fact]
    public void FrostLeavesSnowAloneAndDrawsNoRandomNumbers()
    {
        var a = SnowyBasin(10, 60, out long before);
        var b = SnowyBasin(10, 60, out _);
        b.ThawColumns = 0;
        a.Snowfall = b.Snowfall = 3;
        RunMaterialSteps(a, 200);
        RunMaterialSteps(b, 200);

        ushort snow = a.World.Materials.Id("snow");
        Assert.True(Total(a.World, snow) > before);
        Assert.Equal(0, Total(a.World, a.World.Materials.Id("water")));
        // Same snowfall in both: the thaw took nothing from the shared random source.
        for (int z = 1; z <= 10; z++)
        for (int x = 1; x <= 10; x++)
            Assert.Equal(a.World.GetFill(new(x, 1, z)), b.World.GetFill(new(x, 1, z)));
    }

    [Fact]
    public void SnowUnderARoofIsOutOfTheWeather()
    {
        var sim = SnowyBasin(8, 60, out _);
        var w = sim.World;
        ushort snow = w.Materials.Id("snow"), wood = w.Materials.Id("wood");
        for (int z = 1; z <= 8; z++)
        for (int x = 1; x <= 4; x++)
            w.SetFace(new(x, 3, z), Axis.Y, wood); // a roof over half of it
        w.AmbientTemperature = 6;
        RunMaterialSteps(sim, 2500);

        Assert.Equal((snow, (byte)60), w.GetFill(new(1, 1, 4)));
        Assert.Equal(0, Total(w, snow) - 4 * 8 * 60);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(100)]
    public void HowFastItThawsDoesNotDependOnHowManyColumnsAreSampled(int columns)
    {
        var sim = SnowyBasin(10, 200, out long before);
        sim.ThawColumns = columns;
        sim.World.AmbientTemperature = 4;
        // At 4 °C snow melts 4 × 2 / 32 quanta of 4 units a step: one unit a step, 200 steps for this layer.
        RunMaterialSteps(sim, 100);
        long left = Total(sim.World, sim.World.Materials.Id("snow"));
        Assert.InRange(left, before * 30 / 100, before * 70 / 100);
    }

    [Fact]
    public void PuddlesDryUpWhereAMaterialSaysSo()
    {
        var table = new MaterialTable();
        table.Add(new("stone", MaterialKind.Solid, 0.5f, 0.5f, 0.5f));
        table.Add(new("water", MaterialKind.Liquid, 0, 0, 1) { Evaporate = new(10, "", Rate: 4) });
        var w = Basin(6, table);
        ushort water = table.Id("water");
        for (int z = 1; z <= 6; z++)
        for (int x = 1; x <= 6; x++)
            w.SetFill(new(x, 1, z), water, 20);
        var sim = new Simulation(w) { WeatherArea = (1, 1, 6, 6, 8) };

        w.AmbientTemperature = 8; // not warm enough
        RunMaterialSteps(sim, 300);
        Assert.Equal(36 * 20, Total(w, water));

        w.AmbientTemperature = 25;
        RunMaterialSteps(sim, 3000);
        Assert.Equal(0, Total(w, water));
        Assert.Equal(36 * 20, sim.Air.Thermal.Evaporated);
    }

    [Fact]
    public void SnowAtRestIndoorsStartsMeltingWhenAFireIsLitBesideIt()
    {
        var w = ThermalTests.Room(5, 3);
        ushort snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        for (int z = 1; z <= 5; z++) w.SetFill(new(4, 1, z), snow, 120);
        long before = Total(w, snow);
        var sim = new Simulation(w) { WeatherArea = (1, 1, 5, 5, 3) };
        RunMaterialSteps(sim, 100);
        Assert.Equal(0, sim.Materials.AwakeCount);
        Assert.True(sim.Air.Idle);
        Assert.Equal(before, Total(w, snow));

        sim.Air.Thermal.SetSource(new(2, 1, 3), 120);
        RunMaterialSteps(sim, 600);
        Assert.True(Total(w, snow) < before / 2, $"{Total(w, snow)} of {before} snow left");
        Assert.True(Total(w, water) > 0);
        Assert.Equal(before, Total(w, snow) + 4 * Total(w, water) + sim.Air.Thermal.RemainderLost);
    }

    [Fact]
    public void SteamAtRestCondensesWhenTheRoomCools()
    {
        var w = ThermalTests.Room(3, 2);
        ushort steam = w.Materials.Id("steam"), water = w.Materials.Id("water");
        var air = new Atmosphere(w);
        var materials = new MaterialSim(w);
        air.Thermal.SetSource(new(2, 1, 2), 400);
        for (int i = 0; i < 1500; i++) air.Step();
        for (int y = 1; y <= 2; y++)
        for (int z = 1; z <= 3; z++)
        for (int x = 1; x <= 3; x++)
            Assert.True(w.GetTemperature(new(x, y, z)) > 70, $"{w.GetTemperature(new(x, y, z))} °C at {x},{y},{z}");

        w.SetGas(new(1, 2, 1), steam, 250);
        w.SetGas(new(3, 2, 3), steam, 250);
        long before = w.TotalGasFine(steam);
        for (int i = 0; i < 400; i++) { air.Step(); materials.Step(); }
        Assert.Equal(before, w.TotalGasFine(steam)); // hot room: it stays steam
        Assert.Equal(0, air.Gas.ActiveCount);        // and has come to rest

        air.Thermal.RemoveSource(new(2, 1, 2));
        for (int i = 0; i < 6000; i++) { air.Step(); materials.Step(); }
        Assert.True(Total(w, water) > 0, "the steam rained out as the room cooled");
        Assert.True(w.TotalGasFine(steam) < before / 4);
        Assert.Equal(before, w.TotalGasFine(steam) + 8L * World.GasScale * Total(w, water));
    }

    [Fact]
    public void SteamAtRestCondensesWhenTheWeatherTurnsCold()
    {
        var w = ThermalTests.Room(3, 2);
        ushort steam = w.Materials.Id("steam"), water = w.Materials.Id("water");
        w.AmbientTemperature = 90;
        var air = new Atmosphere(w);
        w.SetGas(new(2, 2, 2), steam, 250);
        for (int i = 0; i < 300; i++) air.Step();
        Assert.Equal(0, air.Gas.ActiveCount);
        Assert.Equal(250L * World.GasScale, w.TotalGasFine(steam));

        w.AmbientTemperature = 5;
        Assert.True(air.Gas.ActiveCount > 0);
        for (int i = 0; i < 600; i++) air.Step();
        Assert.True(Total(w, water) > 20);
        Assert.Equal(250L * World.GasScale, w.TotalGasFine(steam) + 8L * World.GasScale * Total(w, water));
    }

    [Fact]
    public void AGasWithADecayRateClearsFromAClosedRoom()
    {
        var table = MaterialTable.CreateDefault();
        table.Add(new("haze", MaterialKind.Gas, 0.7f, 0.7f, 0.6f) { Decay = 6 });
        var w = ThermalTests.Room(4, 3, table);
        ushort haze = table.Id("haze"), smoke = table.Id("smoke");
        var sim = new GasSim(w);
        w.SetGas(new(2, 1, 2), haze, 255);
        w.SetGas(new(3, 1, 3), smoke, 255);

        for (int i = 0; i < 60; i++) sim.Step();
        long midway = w.TotalGasFine(haze);
        Assert.InRange(midway, 1, 254L * World.GasScale);

        int steps = 0;
        while (sim.ActiveCount > 0 && steps++ < 5000) sim.Step();
        Assert.Equal(0, sim.ActiveCount);
        Assert.Equal(0, w.TotalGasFine(haze));
        Assert.Equal(255L * World.GasScale, w.TotalGasFine(smoke)); // smoke has no decay rate and stays
    }
}
