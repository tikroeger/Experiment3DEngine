using Sim;

namespace Sim.Tests;

public class WeatherTests
{
    private static Simulation Basin()
    {
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(0, 0, 0), new(17, 4, 17), stone);
        w.SetSolidBox(new(1, 1, 1), new(16, 4, 16), 0);
        return new Simulation(w) { WeatherArea = (1, 1, 16, 16, 10) };
    }

    private static long Total(World w, string material)
    {
        ushort mat = w.Materials.Id(material);
        long sum = 0;
        foreach (var chunk in w.Chunks.Values)
            for (int i = 0; i < Chunk.Volume; i++)
                if (chunk.FillMat[i] == mat) sum += chunk.FillAmt[i];
        return sum;
    }

    [Fact]
    public void AnyFillMaterialCanFallFromTheSky()
    {
        var sim = Basin();
        var rain = sim.Falling("water");
        rain.Rate = 10;
        rain.PerHit = 4;
        for (int i = 0; i < Simulation.MaterialInterval * 50; i++) sim.Step();

        Assert.Equal(50 * 10 * 4, Total(sim.World, "water"));
        Assert.Equal(0, Total(sim.World, "snow"));
        rain.Rate = 0;
        for (int i = 0; i < 600; i++) sim.Step();
        Assert.Equal(50 * 10 * 4, Total(sim.World, "water")); // it stopped, and nothing leaked
    }

    [Fact]
    public void SnowfallIsShorthandForTheSnowEntry()
    {
        Simulation a = Basin(), b = Basin();
        a.Snowfall = 7;
        a.SnowPerHit = 5;
        b.Falling("snow").Rate = 7;
        b.Falling("snow").PerHit = 5;
        for (int i = 0; i < 300; i++) { a.Step(); b.Step(); }

        Assert.Equal(7, b.Snowfall);
        Assert.True(Total(a.World, "snow") > 0);
        foreach (var (key, chunk) in a.World.Chunks)
            Assert.Equal(chunk.FillAmt, b.World.Chunks[key].FillAmt);
    }

    [Fact]
    public void UnknownMaterialsAndZeroRatesAreIgnored()
    {
        var sim = Basin();
        sim.Falling("confetti").Rate = 50;
        sim.Falling("sand");
        for (int i = 0; i < 120; i++) sim.Step();
        Assert.Equal(0, Total(sim.World, "sand"));
        Assert.Equal(0, sim.Materials.AwakeCount);
    }
}
