using System.Diagnostics;
using Sim;
using Xunit;
using Xunit.Abstractions;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>
/// What fifty movers cost, in a debug build and with room for a busy machine: idle next to
/// nothing, moving well under a millisecond of the 16.7 a tick has.
/// </summary>
[Collection("Timing")]
public class MoverTimingTests(ITestOutputHelper output)
{
    private const int Movers = 50;

    /// <summary>Fifty platforms of 3 x 3 with a person and a crate each, going up and down or waiting.</summary>
    private static Simulation Fifty(bool running)
    {
        var w = Floor(64);
        ushort stone = w.Materials.Id("stone");
        var sim = new Simulation(w);
        for (int i = 0; i < Movers; i++)
        {
            var at = new Int3(2 + i % 10 * 6, 1, 2 + i / 10 * 6);
            sim.Movers.Add(new MoverSpec("m" + i, MoverBody.Platform(3, 3, stone), new MoverPoint[] { new(at, "a", 0), new(at with { Y = 14 }, "b", 0) })
            { Schedule = MoverSchedule.BackAndForth, Running = running, Speed = 2000 + i * 40 });
            sim.Spawn("p" + i, at);
            w.Entities.Spawn("crate", at + new Int3(1, 0, 1));
        }
        return sim;
    }

    /// <summary>
    /// The best of several rounds of a second each: other programs only ever make it slower. On a
    /// busy machine it goes on for a while until one round is good enough.
    /// </summary>
    private static double PerTick(Simulation sim, double enough = double.MaxValue)
    {
        const int ticks = 60;
        Run(sim, 120);
        double best = double.MaxValue;
        for (int r = 0; r < 20 || (best > enough && r < 200); r++)
        {
            var clock = Stopwatch.StartNew();
            Run(sim, ticks);
            best = Math.Min(best, clock.Elapsed.TotalMilliseconds / ticks);
        }
        return best;
    }

    [Fact]
    public void FiftyMoversIdleAndMoving()
    {
        var bare = new Simulation(Floor(64));
        for (int i = 0; i < Movers; i++) bare.Spawn("p" + i, new(2 + i, 1, 2));
        double none = PerTick(bare), idle = PerTick(Fifty(false), 0.09), moving = PerTick(Fifty(true), 1.4);
        output.WriteLine($"per tick: without movers {none:0.0000} ms, {Movers} idle {idle:0.0000} ms, {Movers} moving {moving:0.0000} ms");
        Assert.True(idle - none < 0.1, $"idle {idle:0.000} ms against {none:0.000}");
        Assert.True(moving - none < 1.5, $"moving {moving:0.000} ms against {none:0.000}");
    }

    [Fact]
    public void AnOrderThroughALiftCostsLittleMoreThanAWalk()
    {
        var sim = Fifty(false);
        var w = sim.World;
        w.SetSolidBox(new(20, 24, 40), new(60, 24, 60), w.Materials.Id("stone"));
        sim.Movers.Add(new MoverSpec("lift", MoverBody.Platform(2, 2, w.Materials.Id("stone")), new MoverPoint[] { new(new(18, 1, 50), "a"), new(new(18, 25, 50), "b") }));
        var a = sim.Spawn("a", new(1, 1, 1));
        double Best(Func<bool> order, double enough = double.MaxValue)
        {
            double best = double.MaxValue;
            for (int i = 0; i < 30 || (best > enough && i < 200); i++)
            {
                var clock = Stopwatch.StartNew();
                Assert.True(order());
                best = Math.Min(best, clock.Elapsed.TotalMilliseconds);
            }
            return best;
        }
        double walk = Best(() => Nav.FindPath(w, a.Cell, new(17, 1, 50)) != null);
        double ride = Best(() => sim.OrderMove(a, new(55, 25, 55)), 9 * walk);
        Assert.Equal("lift", sim.Movers.TripOf(a)!.Value.Mover.Name);
        output.WriteLine($"walk to the lift alone {walk:0.00} ms, order through it {ride:0.00} ms, {sim.Movers.LastSearch} cells looked at");
        Assert.InRange(sim.Movers.LastSearch, 80, 1500); // the same on every machine
        Assert.True(ride < 10 * walk + 5, $"{ride:0.00} ms against {walk:0.00}");
    }
}
