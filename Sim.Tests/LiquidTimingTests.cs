using System.Diagnostics;
using Sim;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

[Collection("Timing")]
public class LiquidTimingTests
{
    /// <summary>A flood of 1 m in 10 s over a sea of 16,000 columns: not a step that a player would notice. (Release about 1.5 ms.)</summary>
    [Fact]
    public void AWideSeaThatRisesFastIsCheap()
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(127, 0, 127), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        sim.Materials.Bounds = (0, 0, 127, 127);
        sim.Materials.LiquidWalls = WorldSides.All;
        var sea = sim.Liquids.Add("sea", "water", new Box3(new(0, 1, 0), new(127, 8, 127)), 1.5);
        Run(sim, 60);
        var times = new List<double>();
        sea.MoveTo(5.5, 40);
        for (int i = 0; i < 300; i++)
        {
            Run(sim, 5);
            int before = sea.Shown;
            long start = Stopwatch.GetTimestamp();
            sim.Step();
            if (sea.Shown != before) times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        Assert.True(times.Count > 100, $"{times.Count}");
        times.Sort();
        // The quickest tenth, so that a busy machine does not fail it. Debug build: about 10 ms; 35 with the sea looked at cell by cell.
        Assert.True(times[times.Count / 10] < 20, $"{times[times.Count / 10]:0.0} ms, {times[times.Count / 2]:0.0} ms in the middle, {times[^1]:0.0} ms at most");
    }
}
