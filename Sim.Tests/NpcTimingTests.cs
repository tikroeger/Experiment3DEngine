using System.Diagnostics;
using Sim;
using Sim.Ai;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>
/// What NPCs cost per tick, measured while nothing else runs (see <see cref="TimingCollection"/>)
/// and as the fastest of several short stretches, so that a busy machine does not fail them.
/// The real figures come from Sim.Bench (release build); the limits here only catch a blunder.
/// </summary>
[Collection("Timing")]
public class NpcTimingTests(ITestOutputHelper output)
{
    private const double LimitMs = 2.0;

    private static (Simulation Sim, NpcDirector Npcs, int Guards) Flat(int size)
    {
        var w = new World(MaterialTable.CreateDefault());
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var npcs = sim.EnableNpcs(7);
        int g = sim.Factions.Define("guards");
        sim.Factions.Set(g, Factions.Player, Relation.Hostile);
        return (sim, npcs, g);
    }

    /// <summary>Milliseconds per tick: the fastest of <paramref name="stretches"/> stretches of <paramref name="ticks"/> ticks, after a warm-up.</summary>
    private double FastestPerTick(Simulation sim, string what, int stretches = 8, int ticks = 120)
    {
        for (int i = 0; i < 120; i++) sim.Step(); // warm up
        double best = double.MaxValue, worst = 0;
        for (int s = 0; s < stretches; s++)
        {
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < ticks; i++) sim.Step();
            double perTick = Stopwatch.GetElapsedTime(start).TotalMilliseconds / ticks;
            best = Math.Min(best, perTick);
            worst = Math.Max(worst, perTick);
        }
        output.WriteLine($"{what}: {best:0.000} ms per tick at best, {worst:0.000} at worst, over {stretches} stretches of {ticks} ticks");
        return best;
    }

    [Fact]
    public void FiftyNpcsCostFarLessThanATickLasts()
    {
        var (sim, npcs, g) = Flat(128);
        var w = sim.World;
        ushort brick = w.Materials.Id("brick");
        for (int x = 16; x < 128; x += 16)
        {
            for (int y = 1; y <= 3; y++)
            for (int z = 0; z <= 127; z++)
                w.SetFace(new(x, y, z), Axis.X, brick);
            for (int z = 8; z < 128; z += 16)
            {
                w.SetFace(new(x, 1, z), Axis.X, 0);
                w.SetFace(new(x, 2, z), Axis.X, 0);
            }
        }
        npcs.Light = new LightMap(w, 80);
        for (int i = 0; i < 50; i++)
        {
            int x = 4 + i % 10 * 12, z = 4 + i / 10 * 24;
            var a = sim.Spawn($"g{i}", new(x, 1, z));
            a.Team = g;
            npcs.Add(a, new NpcArchetype
            {
                Behaviours = new Behaviour[]
                {
                    new Patrol { Waypoints = new[] { new Waypoint(new(x, 1, z)), new Waypoint(new(x + 6, 1, z + 14), 1), new Waypoint(new(x, 1, z + 20)) } },
                    new Investigate(), new Pursue(),
                },
            });
        }
        var thief = sim.Spawn("thief", new(60, 1, 60));
        sim.OrderMove(thief, new Int3(100, 1, 100));

        double perTick = FastestPerTick(sim, "50 patrolling guards");
        Assert.True(perTick < LimitMs, $"{perTick:0.000} ms per tick");
        Assert.True(npcs.PathSearches > 100);
    }

    /// <summary>Fifty guards on their rounds, each with twenty things it expects to find as they were.</summary>
    [Fact]
    public void AThousandExpectationsCostFarLessThanATickLasts()
    {
        var (sim, npcs, g) = Flat(128);
        int asked = 0, broken = 0;
        npcs.ExpectationBroken += (_, _) => broken++;
        for (int i = 0; i < 50; i++)
        {
            int x = 4 + i % 10 * 12, z = 4 + i / 10 * 24;
            var a = sim.Spawn($"g{i}", new(x, 1, z));
            a.Team = g;
            var brain = npcs.Add(a, new NpcArchetype
            {
                Name = "watchman",
                Behaviours = new Behaviour[] { new Patrol { Waypoints = new[] { new Waypoint(new(x, 1, z)), new Waypoint(new(x + 6, 1, z + 14), 1), new Waypoint(new(x, 1, z + 20)) } }, new Investigate { LookSeconds = 1 } },
            });
            for (int k = 0; k < 20; k++)
            {
                int n = i * 20 + k;
                brain.Expect("thing " + k, new(x - 3 + k % 5 * 2, 1, z + k / 5 * 6), () => { asked++; return (sim.Tick / 300 + n) % 40 != 0; }); // now and then one is not
            }
        }

        double perTick = FastestPerTick(sim, "50 guards with 20 expectations each");
        output.WriteLine($"{asked} questions asked, {broken} found broken");
        Assert.True(perTick < LimitMs, $"{perTick:0.000} ms per tick");
        Assert.True(asked > 1000 && broken > 0);
    }

    /// <summary>Fifty workers, each with forty cells of snow to clear, some of them walled in.</summary>
    [Fact]
    public void FiftyWorkersCostFarLessThanATickLasts()
    {
        var (sim, npcs, g) = Flat(128);
        var w = sim.World;
        ushort snow = w.Materials.Id("snow"), brick = w.Materials.Id("brick");
        int scoops = 0;
        sim.Scooped += (_, _) => scoops++;
        for (int i = 0; i < 50; i++)
        {
            int x = 4 + i % 10 * 12, z = 4 + i / 10 * 24;
            var cells = new List<Int3>();
            for (int k = 0; k < 40; k++)
            {
                var c = new Int3(x + 1 + k % 8, 1, z + 2 + k / 8 * 3);
                cells.Add(c);
                w.SetFill(c, snow, 220);
                if (k % 10 != 0) continue;
                for (int y = 1; y <= 2; y++) // one in ten cannot be got at
                {
                    w.SetFace(new(c.X, y, c.Z), Axis.X, brick);
                    w.SetFace(new(c.X + 1, y, c.Z), Axis.X, brick);
                    w.SetFace(new(c.X, y, c.Z), Axis.Z, brick);
                    w.SetFace(new(c.X, y, c.Z + 1), Axis.Z, brick);
                }
            }
            var a = sim.Spawn($"w{i}", new(x, 1, z));
            a.Team = g;
            npcs.Add(a, new NpcArchetype { Name = "worker", Behaviours = new Behaviour[] { new WorkCells(), new Idle() } }, new NpcParameters { Cells = cells });
        }

        double perTick = FastestPerTick(sim, "50 workers with 40 cells each");
        output.WriteLine($"{scoops} scoops, {npcs.PathSearches} path searches");
        Assert.True(perTick < LimitMs, $"{perTick:0.000} ms per tick");
        Assert.True(scoops > 100);
    }

    /// <summary>The cells an NPC watches, for a cone to draw: asked when it moves or turns, not at every tick, and cheap enough for a handful of NPCs at once.</summary>
    [Fact]
    public void TheCellsAnNpcWatchesCostAFewMilliseconds()
    {
        var w = new World(MaterialTable.CreateDefault(), EntityTestWorld.Defs());
        w.SetSolidBox(new(0, 0, 0), new(63, 0, 63), w.Materials.Id("stone"));
        for (int i = 0; i < 40; i++) w.SetSolidBox(new(5 + i * 7 % 50, 1, 5 + i * 11 % 50), new(5 + i * 7 % 50, 3, 5 + i * 11 % 50), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        var npcs = sim.EnableNpcs(3);
        var a = sim.Spawn("a", new(32, 1, 30));
        a.Team = sim.Factions.Define("guards");
        var brain = npcs.Add(a, new NpcArchetype { Senses = new SenseConfig { ViewRange = 20 }, Behaviours = new Behaviour[] { new Idle() } });
        var cells = new Dictionary<Int3, double>();
        double best = double.MaxValue;
        for (int i = 0; i < 12; i++)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            brain.WatchedCells(cells);
            best = Math.Min(best, clock.Elapsed.TotalMilliseconds);
        }
        output.WriteLine($"{cells.Count} cells watched at range 20: {best:F2} ms at best");
        Assert.True(cells.Count > 100);
        Assert.True(best < 15, $"{best:F2} ms");
    }
}
