using System.Diagnostics;
using Sim;

namespace Sim.Tests;

/// <summary>What traps cost while nothing happens to them.</summary>
[Collection("Timing")]
public class TrapTimingTests
{
    [Fact]
    public void A_hundred_traps_cost_little_and_no_memory_while_nobody_is_near()
    {
        var sim = new Simulation(TrapTests.Room(64));
        for (int i = 0; i < 200; i++) sim.Entities.Spawn("plate", new(i % 50 + 5, 1, i / 50 * 3 + 5))!.Set("name", "p" + i / 2);
        for (int i = 0; i < 100; i++) sim.Traps.Add(TrapText.ReadTrap($"trap t{i} when=p{i} hidden=true notice=2\nshoot dart 1,1,1 dir=n\nend", default));
        for (int i = 0; i < 20; i++) sim.Spawn("a", new(i * 3, 1, 50));
        for (int i = 0; i < 30; i++) sim.Step();
        var step = new StepInfo(sim.Tick, 1, false);
        Assert.Equal(0, Allocations.Of(() => { for (int i = 0; i < 60; i++) sim.Traps.Step(step); }));
        double best = double.MaxValue;
        for (int round = 0; round < 20; round++)
        {
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < 60; i++) sim.Traps.Step(step);
            best = Math.Min(best, clock.Elapsed.TotalMilliseconds / 60);
        }
        Assert.True(best < 0.5, $"{best:0.0000} ms a tick");
        Console.WriteLine($"traps idle: {best:0.0000} ms a tick");
    }
}
