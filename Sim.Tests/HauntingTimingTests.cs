using System.Diagnostics;
using Sim;
using Sim.Ai;
using Xunit.Abstractions;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

[Collection("Timing")]
public class HauntingTimingTests(ITestOutputHelper output)
{
    [Fact]
    public void AHouseFullOfWatchesFlickeringLampsAndGhostsStaysInBudget()
    {
        var defs = Defs();
        defs.Add(new EntityDef("lamp1") { LightRadius = 6, LightIntensity = 220 });
        var w = new World(MaterialTable.CreateDefault(), defs);
        w.SetSolidBox(new(0, 0, 0), new(63, 0, 63), w.Materials.Id("stone"));
        for (int x = 8; x < 64; x += 8)
        for (int z = 0; z < 64; z++)
        for (int y = 1; y < 4; y++)
            if (z % 8 != 4) w.SetFace(new(x, y, z), Axis.X, w.Materials.Id("brick"));
        var sim = NewSim(w);
        sim.Lights.Ambient = 20;
        for (int i = 0; i < 40; i++) sim.LightPlays.Play(w.Entities.Spawn("lamp1", new(2 + i % 8 * 8, 1, 3 + i / 8 * 12))!, "flicker");
        var npcs = sim.EnableNpcs();
        var ghosts = new NpcArchetype { Name = "ghost", Behaviours = [new Haunt { Centre = new(32, 1, 32), Radius = 25 }, new Stalk()] };
        for (int i = 0; i < 6; i++) sim.Spawn("p" + i, new(5 + 9 * i, 1, 30));
        for (int i = 0; i < 6; i++)
        {
            var g = sim.Spawn("g" + i, new(5 + 9 * i, 1, 50));
            g.Team = 5;
            sim.Spirits.SetBody(g, new AgentBody { Walls = true, Things = true, Floats = true, StoppedBy = ["salt"] });
            npcs.Add(g, ghosts);
        }
        for (int i = 0; i < 40; i++) sim.Sight.Watch(new("w" + i, Viewers.Team(0), new Int3(3 + i, 1, 40)));
        for (int i = 0; i < 300; i++) sim.Step();
        double best = double.MaxValue;
        for (int round = 0; round < 5; round++)
        {
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < 300; i++) sim.Step();
            best = Math.Min(best, Stopwatch.GetElapsedTime(start).TotalMilliseconds / 300);
        }
        output.WriteLine($"{best:0.000} ms per step");
        Assert.True(best < 2, $"{best} ms per step");
    }
}
