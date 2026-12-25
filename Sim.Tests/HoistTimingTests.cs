using System.Diagnostics;
using Sim;
using Xunit.Abstractions;
using static Sim.Tests.HoistTestWorld;

namespace Sim.Tests;

/// <summary>What hoists cost in a tick.</summary>
public class HoistTimingTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("driven, moving")]
    [InlineData("by weight, moving")]
    [InlineData("by weight, at a stop")]
    public void TwentyHoistsAndFiftyPeople(string what)
    {
        double with = Measure(20, out long bytes), without = Measure(0, out long bytesWithout);
        output.WriteLine($"{what}: {with - without:0.000} ms a tick more ({with:0.000} against {without:0.000}), {bytes - bytesWithout} bytes a tick more");
        Assert.True(with - without < 5, $"{with - without:0.000} ms");

        double Measure(int hoists, out long allocated)
        {
            var w = MoverTestWorld.Floor(64);
            var sim = Known(new Simulation(w));
            ushort wood = w.Materials.Id("wood");
            const int high = 40;
            for (int i = 0; i < 20; i++)
            {
                int z = 2 + 3 * i;
                for (int side = 0; side < 2; side++)
                    sim.Movers.Add(new MoverSpec($"{i}.{side}", MoverBody.Platform(2, 2, wood), new MoverPoint[] { new(new(4 + 4 * side, 1, z), "down"), new(new(4 + 4 * side, high, z), "up") })
                        { Start = side == 0 ? 1 : 0, Speed = what.Contains("moving") ? 600 : 1500 });
                if (hoists == 0) continue;
                sim.Hoists.Add(new HoistSpec($"{i}", $"{i}.0")
                {
                    Other = $"{i}.1", Weight = what == "by weight, at a stop" ? 0 : 200_000, Node = what.StartsWith("driven") ? $"n{i}" : null,
                });
                if (what.StartsWith("driven")) sim.Movers.GoTo(sim.Movers.Find($"{i}.0")!, "down"); // down it needs no shaft
            }
            for (int i = 0; i < 50; i++) sim.Spawn($"{i}", new(20 + i % 10, 1, 2 + 2 * (i / 10)));
            // On the one that goes down, or on the one that is down and keeps the other up.
            var on = what.Contains("moving") ? new Int3(4, high, 2) : new Int3(8, 1, 2);
            for (int i = 0; i < 40; i++) Put(sim, "iron", on + new Int3(i % 2, 0, 3 * (i / 2)));
            for (int i = 0; i < 200; i++) sim.Step();
            double best = double.MaxValue;
            allocated = long.MaxValue;
            for (int round = 0; round < 8; round++)
            {
                long bytesBefore = GC.GetAllocatedBytesForCurrentThread();
                var watch = Stopwatch.StartNew();
                for (int i = 0; i < 200; i++) sim.Step();
                best = Math.Min(best, watch.Elapsed.TotalMilliseconds / 200);
                allocated = Math.Min(allocated, (GC.GetAllocatedBytesForCurrentThread() - bytesBefore) / 200);
            }
            if (hoists > 0 && what.Contains("moving")) Assert.True(sim.Hoists.Find("0")!.Mover.Moving);
            return best;
        }
    }
}
