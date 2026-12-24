using System.Diagnostics;
using System.Text;
using Sim;
using Xunit.Abstractions;

namespace Sim.Tests;

public class ThermalTests
{
    private readonly ITestOutputHelper _output;

    public ThermalTests(ITestOutputHelper output) { _output = output; }

    private static World Floor(int size = 16)
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        return w;
    }

    /// <summary>Closed stone box whose inside spans 1..inner in X and Z and 1..height in Y.</summary>
    internal static World Room(int inner, int height, MaterialTable? table = null)
    {
        var w = new World(table ?? MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(inner + 1, height + 1, inner + 1), w.Materials.Id("stone"));
        w.SetSolidBox(new(1, 1, 1), new(inner, height, inner), 0);
        return w;
    }

    private static long Total(World w, ushort mat)
    {
        long sum = 0;
        foreach (var chunk in w.Chunks.Values)
            for (int i = 0; i < Chunk.Volume; i++)
                if (chunk.FillMat[i] == mat) sum += chunk.FillAmt[i];
        return sum;
    }

    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    [Fact]
    public void HeatSpreadsFromASourceAndDecaysBackToAmbient()
    {
        var w = Floor();
        var sim = new ThermalSim(w);
        var fire = new Int3(8, 1, 8);
        sim.SetSource(fire, 200);
        for (int i = 0; i < 300; i++) sim.Step();

        Assert.Equal(200f, w.GetTemperature(fire), 1f);
        float near = w.GetTemperature(new(9, 1, 8)), mid = w.GetTemperature(new(11, 1, 8));
        Assert.True(near > w.AmbientTemperature + 20, $"next to the fire it is {near} °C");
        Assert.True(mid > w.AmbientTemperature && mid < near, $"three cells away it is {mid} °C");
        Assert.True(w.GetTemperature(new(8, 0, 8)) > w.AmbientTemperature, "the ground under the fire warms");
        Assert.Equal(w.AmbientTemperature, w.GetTemperature(new(1, 1, 1)), 0.5f);

        sim.RemoveSource(fire);
        int steps = 0;
        while (sim.ActiveCount > 0 && steps < 20000) { sim.Step(); steps++; }
        Assert.Equal(0, sim.ActiveCount);
        Assert.Empty(w.TemperatureCells());
        Assert.Equal((float)w.AmbientTemperature, w.GetTemperature(fire));
    }

    [Fact]
    public void AThinWallInsulates()
    {
        // A room with the fire in the middle and a wooden partition on one side only.
        var w = Room(9, 3);
        ushort wood = w.Materials.Id("wood");
        for (int z = 1; z <= 9; z++)
        for (int y = 1; y <= 3; y++)
            w.SetFace(new(7, y, z), Axis.X, wood);

        var sim = new ThermalSim(w);
        sim.SetSource(new(5, 1, 5), 60);
        for (int i = 0; i < 400; i++) sim.Step();

        float open = w.GetTemperature(new(3, 1, 5)), behindWall = w.GetTemperature(new(7, 1, 5));
        Assert.True(open > behindWall + 10, $"open side {open} °C, behind the wall {behindWall} °C");
        Assert.True(w.GetTemperature(new(6, 1, 5)) > open, "heat piles up in front of the wall");
    }

    [Fact]
    public void ARoomHoldsHeatThatTheOpenAirLoses()
    {
        var room = Room(5, 3);
        var outdoors = Floor();
        var a = new ThermalSim(room);
        var b = new ThermalSim(outdoors);
        a.SetSource(new(3, 1, 3), 40);
        b.SetSource(new(3, 1, 3), 40);
        for (int i = 0; i < 600; i++) { a.Step(); b.Step(); }
        float inside = room.GetTemperature(new(5, 1, 5)), outside = outdoors.GetTemperature(new(5, 1, 5));
        Assert.True(inside > 10 && outside < 0, $"corner of the room {inside} °C, same spot outdoors {outside} °C");
    }

    [Fact]
    public void SnowNextToAFireMeltsIntoAQuarterAsMuchWater()
    {
        // Open basin, so the meltwater cannot run off the edge of the world.
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        w.SetSolidBox(new(0, 0, 0), new(10, 3, 10), stone);
        w.SetSolidBox(new(1, 1, 1), new(9, 3, 9), 0);
        for (int z = 1; z <= 9; z++)
        for (int x = 1; x <= 9; x++)
            if (x != 5 || z != 5) w.SetFill(new(x, 1, z), snow, 150);
        long before = Total(w, snow);

        var materials = new MaterialSim(w);
        var thermal = new ThermalSim(w);
        thermal.SetSource(new(5, 1, 5), 150);
        for (int i = 0; i < 600; i++) { materials.Step(); thermal.Step(); }

        long snowLeft = Total(w, snow), waterNow = Total(w, water);
        Assert.True(snowLeft < before - 400, $"snow went from {before} to {snowLeft}");
        Assert.True(waterNow > 0);
        // 4 units of snow make 1 unit of water; only rests smaller than 4 units vanish, and are counted.
        Assert.Equal(before, snowLeft + 4 * waterNow + thermal.RemainderLost);
        Assert.True(thermal.RemainderLost < 3 * 81);
        Assert.Equal(0, w.GetFill(new(4, 1, 5)).Mat == snow ? w.GetFill(new(4, 1, 5)).Amt : 0);
        Assert.Equal((byte)150, w.GetFill(new(1, 1, 1)).Amt); // too far from the fire to melt
    }

    [Fact]
    public void NothingMeltsAtOrBelowFreezing()
    {
        var w = Floor();
        ushort snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        for (int x = 6; x <= 10; x++) w.SetFill(new(x, 1, 8), snow, 100);
        w.SetFill(new(8, 1, 8), MaterialTable.Air, 0);
        long before = Total(w, snow);

        var materials = new MaterialSim(w);
        var thermal = new ThermalSim(w);
        thermal.SetSource(new(8, 1, 8), 0); // warmer than the -5 °C outside, but not above freezing
        for (int i = 0; i < 400; i++) { materials.Step(); thermal.Step(); }

        Assert.True(w.GetTemperature(new(9, 1, 8)) > w.AmbientTemperature + 0.5f, $"{w.GetTemperature(new(9, 1, 8))} °C beside the source");
        Assert.Equal(before, Total(w, snow));
        Assert.Equal(0, Total(w, water));
    }

    [Fact]
    public void AGameCanThawSnowAnywhereOnAWarmDay()
    {
        var w = Floor();
        ushort snow = w.Materials.Id("snow"), water = w.Materials.Id("water");
        w.SetFill(new(3, 1, 3), snow, 40);
        var thermal = new ThermalSim(w);

        Assert.False(thermal.ApplyPhaseChange(new(3, 1, 3)));
        w.AmbientTemperature = 8;
        for (int i = 0; i < 2000 && w.GetFill(new(3, 1, 3)).Mat == snow; i++)
        {
            thermal.Step(); // advances the clock the melt rate is spread over; nothing else is active
            thermal.ApplyPhaseChange(new(3, 1, 3));
        }
        Assert.Equal(40, Total(w, snow) + 4 * Total(w, water));
        Assert.Equal(0, Total(w, snow));
    }

    [Fact]
    public void WaterBoilsIntoEightTimesAsMuchSteam()
    {
        var w = Room(3, 2);
        ushort water = w.Materials.Id("water"), steam = w.Materials.Id("steam");
        w.SetFill(new(2, 1, 2), water, 200);
        var thermal = new ThermalSim(w);
        thermal.SetSource(new(2, 1, 2), 300);

        for (int i = 0; i < 50; i++) thermal.Step();
        Assert.True(w.GetGas(new(2, 1, 2), steam) > 0);
        Assert.Equal(200 * 8 * 256, Total(w, water) * 8 * 256 + w.TotalGasFine(steam));

        // With the gas simulation the steam spreads through the room, making room for more.
        var gas = new GasSim(w);
        for (int i = 0; i < 400; i++) { thermal.Step(); gas.Step(); }
        Assert.True(Total(w, water) < 180);
        Assert.Equal(200 * 8 * 256, Total(w, water) * 8 * 256 + w.TotalGasFine(steam));
    }

    [Fact]
    public void AnInactiveWorldCostsNoWork()
    {
        var w = Floor(32);
        var sim = new Simulation(w) { Snowfall = 20, WeatherArea = (0, 0, 31, 31, 12) };
        for (int i = 0; i < 600; i++) sim.Step();

        Assert.True(sim.Air.Idle);
        Assert.Equal(0, sim.Air.Thermal.ActiveCount);
        Assert.Equal(0, sim.Air.Gas.ActiveCount);
        Assert.All(w.Chunks.Values, c => Assert.True(c.Temp == null && c.Gas == null));
        Assert.Equal(0, w.TemperatureVersion);
        Assert.Equal(0, w.GasVersion);
    }

    [Fact]
    public void TemperatureChangesDoNotDirtyChunks()
    {
        var w = Floor();
        var sim = new ThermalSim(w);
        w.TakeDirty();
        sim.SetSource(new(8, 1, 8), 100);
        long version = w.TemperatureVersion;
        for (int i = 0; i < 50; i++) sim.Step();
        Assert.Empty(w.TakeDirty());
        Assert.True(w.TemperatureVersion > version);
    }

    private static World FireAndSmokeScene(out Simulation sim)
    {
        var w = Floor(24);
        ushort snow = w.Materials.Id("snow"), wood = w.Materials.Id("wood");
        for (int z = 4; z <= 14; z++)
        for (int x = 4; x <= 14; x++)
            w.SetFill(new(x, 1, z), snow, (byte)(60 + (x * 7 + z * 13) % 90));
        for (int z = 6; z <= 9; z++) w.SetFace(new(11, 1, z), Axis.X, wood);
        w.SetFill(new(9, 1, 9), MaterialTable.Air, 0);

        sim = new Simulation(w) { Snowfall = 4, WeatherArea = (0, 0, 23, 23, 10) };
        sim.Materials.Bounds = (0, 0, 23, 23);
        sim.Air.Thermal.SetSource(new(9, 1, 9), 250);
        sim.Air.Gas.SetEmitter(new(9, 2, 9), w.Materials.Id("smoke"), 60);
        return w;
    }

    [Fact]
    public void TwoRunsGiveTheSameWorld()
    {
        var a = FireAndSmokeScene(out var simA);
        var b = FireAndSmokeScene(out var simB);
        for (int i = 0; i < 1500; i++) { simA.Step(); simB.Step(); }

        Assert.NotEmpty(a.TemperatureCells());
        Assert.NotEmpty(a.GasCells());
        Assert.Equal(a.TemperatureCells(), b.TemperatureCells());
        Assert.Equal(a.GasCells(), b.GasCells());
        Assert.Equal(Saved(a), Saved(b));
        Assert.Equal(Total(a, a.Materials.Id("snow")), Total(b, b.Materials.Id("snow")));
        Assert.Equal(Total(a, a.Materials.Id("water")), Total(b, b.Materials.Id("water")));
    }

    [Fact]
    public void TemperatureAndGasSurviveSaveAndLoad()
    {
        var original = FireAndSmokeScene(out var sim);
        original.AmbientTemperature = -12;
        for (int i = 0; i < 600; i++) sim.Step();
        Assert.NotEmpty(original.TemperatureCells());
        Assert.NotEmpty(original.GasCells());

        var copy = new World(MaterialTable.CreateDefault());
        var air = new Atmosphere(copy);
        WorldSerializer.LoadInto(copy, new MemoryStream(Saved(original)));

        Assert.Equal(-12, copy.AmbientTemperature);
        Assert.Equal(original.TemperatureCells().OrderBy(t => t.Cell.ToString()), copy.TemperatureCells().OrderBy(t => t.Cell.ToString()));
        Assert.Equal(original.GasCells().OrderBy(t => t.ToString()), copy.GasCells().OrderBy(t => t.ToString()));
        Assert.Equal(original.GetTemperatureUnits(new(9, 1, 9)), copy.GetTemperatureUnits(new(9, 1, 9)));
        // A simulation attached to the loaded world carries on from the loaded state.
        Assert.True(air.Thermal.ActiveCount > 0);
        Assert.True(air.Gas.ActiveCount > 0);
    }

    [Fact]
    public void SaveRemapsGasMaterialsByName()
    {
        var a = Floor();
        ushort smokeA = a.Materials.Id("smoke");
        a.SetGas(new(2, 1, 2), smokeA, 77);

        var table = new MaterialTable();
        table.Add(new("smoke", MaterialKind.Gas, 0, 0, 0));
        foreach (string name in new[] { "stone", "grass", "wood", "brick", "roof", "snow", "sand", "water", "steam" })
            table.Add(new(name, name == "steam" ? MaterialKind.Gas : MaterialKind.Solid, 0, 0, 0));
        var b = new World(table);
        WorldSerializer.LoadInto(b, new MemoryStream(Saved(a)));
        Assert.NotEqual(smokeA, table.Id("smoke"));
        Assert.Equal((byte)77, b.GetGas(new(2, 1, 2), table.Id("smoke")));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void WorldFilesFromBeforeTemperatureAndGasStillLoad(int version)
    {
        // The old layouts, written by hand: header, material names, then the chunk layers.
        // Version 1 has no thin faces; version 2 has them; neither has temperature or gas.
        var source = Floor();
        source.SetFill(new(4, 1, 4), source.Materials.Id("snow"), 90);
        source.SetFace(new(6, 1, 6), Axis.X, source.Materials.Id("wood"));
        using var ms = new MemoryStream();
        using (var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
        using (var bw = new BinaryWriter(gz, Encoding.UTF8))
        {
            bw.Write(0x57443345u);
            bw.Write(version);
            bw.Write(source.Materials.Count);
            for (ushort id = 0; id < source.Materials.Count; id++) bw.Write(source.Materials[id].Name);
            bw.Write(source.Chunks.Count);
            foreach (var (cc, chunk) in source.Chunks)
            {
                bw.Write(cc.X); bw.Write(cc.Y); bw.Write(cc.Z);
                foreach (ushort v in chunk.Solid) bw.Write(v);
                bw.Write(chunk.Shape);
                foreach (ushort v in chunk.FillMat) bw.Write(v);
                bw.Write(chunk.FillAmt);
                if (version < 2) continue;
                foreach (ushort v in chunk.FaceX) bw.Write(v);
                foreach (ushort v in chunk.FaceY) bw.Write(v);
                foreach (ushort v in chunk.FaceZ) bw.Write(v);
            }
        }
        ms.Position = 0;

        var w = new World(MaterialTable.CreateDefault()) { AmbientTemperature = 18 };
        w.SetTemperature(new(40, 1, 40), 90);
        WorldSerializer.LoadInto(w, ms);
        Assert.Equal(w.Materials.Id("stone"), w.GetSolid(new(3, 0, 3)));
        Assert.Equal((w.Materials.Id("snow"), (byte)90), w.GetFill(new(4, 1, 4)));
        Assert.Equal(version >= 2 ? w.Materials.Id("wood") : MaterialTable.Air, w.GetFace(new(6, 1, 6), Axis.X));
        Assert.Equal(18, w.AmbientTemperature);
        Assert.Empty(w.TemperatureCells());
        Assert.Empty(w.GasCells());
    }

    [Fact]
    public void ALargeWorldWithOneFireAndOneSmokeSourceStepsWellUnderAMillisecond()
    {
        // 128 × 128 × 32: ground, a layer of snow everywhere, a house with a fire and a smoking chimney.
        var w = new World(MaterialTable.CreateDefault());
        ushort stone = w.Materials.Id("stone"), brick = w.Materials.Id("brick"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(127, 3, 127), stone);
        for (int z = 0; z < 128; z++)
        for (int x = 0; x < 128; x++)
            w.SetFill(new(x, 4, z), snow, 80);
        w.SetSolidBox(new(60, 4, 60), new(68, 8, 68), brick);
        w.SetSolidBox(new(61, 4, 61), new(67, 7, 67), 0);
        w.SetSolidBox(new(64, 4, 60), new(64, 5, 60), 0); // doorway
        w.SetSolidBox(new(1, 31, 1), new(1, 31, 1), stone); // makes the world 32 high

        var sim = new Simulation(w);
        sim.Materials.Bounds = (0, 0, 127, 127);
        sim.Air.Thermal.SetSource(new(64, 4, 64), 300);
        sim.Air.Gas.SetEmitter(new(64, 9, 66), w.Materials.Id("smoke"), 80); // chimney top, outdoors
        sim.Air.Gas.SetEmitter(new(63, 4, 63), w.Materials.Id("smoke"), 4); // a little smoke indoors

        for (int i = 0; i < 400; i++) { sim.Materials.Step(); sim.Air.Step(); } // let it reach a steady state

        // Timed in batches, and the quietest batch counts: other tests run at the same time
        // and would otherwise make this a measure of how busy the machine is.
        const int Batches = 10, Steps = 50;
        int thermalCells = 0, gasCells = 0;
        double ms = double.MaxValue;
        for (int batch = 0; batch < Batches; batch++)
        {
            var clock = new Stopwatch();
            for (int i = 0; i < Steps; i++)
            {
                thermalCells += sim.Air.Thermal.ActiveCount;
                gasCells += sim.Air.Gas.ActiveCount;
                clock.Start();
                sim.Air.Step();
                clock.Stop();
                sim.Materials.Step();
            }
            ms = Math.Min(ms, clock.Elapsed.TotalMilliseconds / Steps);
        }
        _output.WriteLine($"atmosphere step: {ms:F4} ms on average in the quietest batch; {thermalCells / (Batches * Steps)} thermal and {gasCells / (Batches * Steps)} gas cells active");
        Assert.True(thermalCells > 0 && gasCells > 0);
#if DEBUG
        const double Limit = 10.0; // unoptimised build; the real budget is checked in Release
#else
        const double Limit = 1.0;
#endif
        Assert.True(ms < Limit, $"an atmosphere step took {ms:F3} ms on average");
    }
}
