using System.Diagnostics;
using Sim;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>Timing is only worth measuring while nothing else runs, so this collection has the machine to itself.</summary>
[CollectionDefinition("Timing", DisableParallelization = true)]
public class TimingCollection { }

[Collection("Timing")]
public class AtmosphereTimingTests
{
    private readonly ITestOutputHelper _output;

    public AtmosphereTimingTests(ITestOutputHelper output) { _output = output; }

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
