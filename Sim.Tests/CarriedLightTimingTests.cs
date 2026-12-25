using System.Diagnostics;
using Sim;
using Sim.Ai;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>What twenty guards with torches cost, walking about a building of 128 × 128 × 32.</summary>
[Collection("Timing")]
public class CarriedLightTimingTests(ITestOutputHelper output)
{
    [Fact]
    public void TwentyGuardsWithTorchesAreCheap()
    {
        var without = Measure(torches: false);
        var with = Measure(torches: true);
        output.WriteLine($"a tick without torches {without.Best:F3} ms, with them {with.Best:F3} ms, {with.Fields} fields, light changed in {with.Changes} ticks of {Ticks}");
        Assert.True(with.Changes > 100);
        // (The real figures are Sim.Bench's, about a hundredth of this. It is to catch a field worked out for every step.)
        Assert.True(with.Best - without.Best < 1, $"{with.Best - without.Best:F2} ms a tick for the torches");
    }

    private const int Size = 128, Ticks = 1200;

    /// <summary>Best: the mean of the quickest of several stretches, so that a busy machine does not fail it.</summary>
    private static (double Best, int Fields, int Changes) Measure(bool torches)
    {
        var defs = EntityDefTable.CreateDefault();
        defs.Add(new EntityDef("torch") { Carriable = true, LightRadius = 10, LightIntensity = 220 });
        var w = new World(MaterialTable.CreateDefault(), defs);
        ushort stone = w.Materials.Id("stone"), brick = w.Materials.Id("brick");
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), stone);
        w.SetSolidBox(new(0, 31, 0), new(Size - 1, 31, Size - 1), stone);
        for (int line = 16; line < Size; line += 16)
        for (int i = 0; i < Size; i++)
        for (int y = 1; y <= 3; y++)
        {
            if (i % 16 == 8 && y < 3) continue; // a doorway in every wall
            w.SetFace(new(line, y, i), Axis.X, brick);
            w.SetFace(new(i, y, line), Axis.Z, brick);
        }
        var sim = new Simulation(w);
        var npcs = sim.EnableNpcs(3);
        int guards = sim.Factions.Define("guards");
        sim.Factions.Set(guards, Factions.Player, Relation.Hostile);
        sim.Lights.Ambient = 20;
        for (int i = 0; i < 20; i++)
        {
            int x = 4 + i % 5 * 24, z = 4 + i / 5 * 30;
            var route = new[] { new Int3(x, 1, z), new Int3(x + 6, 1, z + 14), new Int3(x + 14, 1, z + 20), new Int3(x + 4, 1, z + 4) };
            var a = sim.Spawn($"g{i}", route[0]);
            a.Team = guards;
            if (torches) w.Entities.GiveTo(a, w.Entities.Create("torch"));
            npcs.Add(a, new NpcArchetype { Name = $"g{i}", Behaviours = new Behaviour[] { new Patrol { Waypoints = route.Select(c => new Waypoint(c, 0.2)).ToArray() } } }); // they see, but do not run after anybody: the same walks with and without torches
        }
        var thieves = new List<Agent>();
        for (int i = 0; i < 4; i++) thieves.Add(sim.Spawn($"t{i}", new(20 + i * 28, 1, 60)));
        var times = new List<double>();
        int changes = 0;
        for (int t = 0; t < Ticks + 120; t++)
        {
            if (t % 240 == 0)
                for (int i = 0; i < thieves.Count; i++)
                    sim.OrderMove(thieves[i], new(10 + (t / 240 * 37 + i * 29) % 108, 1, 10 + (t / 240 * 53 + i * 17) % 108));
            long version = sim.Lights.Version, start = Stopwatch.GetTimestamp();
            sim.Step();
            if (t < 120) continue; // the compiler's, not ours
            times.Add((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);
            if (sim.Lights.Version != version) changes++;
        }
        return (times.Chunk(Ticks / 5).Min(stretch => stretch.Average()), sim.Lights.Recomputes, changes);
    }
}
