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

    /// <summary>Forces, nerves and rooms, each on its own on top of the same house, so that what each costs can be read.</summary>
    [Fact]
    public void ForcesNervesAndRoomsStayInBudget()
    {
        const int People = 20, Things = 40;
        World Built()
        {
            var defs = Defs();
            defs.Add(new EntityDef("chair") { BlocksMovement = true, Weight = 6 });
            defs.Add(new EntityDef("doll"));
            defs.Add(new EntityDef("lamp1") { LightRadius = 6, LightIntensity = 220 });
            var w = new World(MaterialTable.CreateDefault(), defs);
            w.SetSolidBox(new(0, 0, 0), new(63, 0, 63), w.Materials.Id("stone"));
            for (int i = 0; i < Things; i++) w.Entities.Spawn("chair", new(2 + i % 10 * 6, 1, 2 + i / 10 * 6));
            for (int i = 0; i < 10; i++) w.Entities.Spawn("lamp1", new(4 + i * 6, 1, 40));
            for (int i = 0; i < 5; i++) w.Entities.Spawn("doll", new(6 + i * 12, 1, 44));
            return w;
        }
        Simulation House()
        {
            var sim = NewSim(Built());
            sim.Lights.Ambient = 20;
            for (int i = 0; i < People; i++) sim.Spawn("p" + i, new(3 + i * 3, 1, 48)).Facing = Math.PI;
            return sim;
        }
        static double PerStep(Simulation sim, Action<int>? before = null)
        {
            for (int i = 0; i < 120; i++) sim.Step();
            double best = double.MaxValue;
            for (int round = 0; round < 5; round++)
            {
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < 240; i++) { before?.Invoke(i); sim.Step(); }
                best = Math.Min(best, Stopwatch.GetElapsedTime(start).TotalMilliseconds / 240);
            }
            return best;
        }

        double plain = PerStep(House());

        // Forty chairs carried to and fro; every way is looked for again each second.
        var carried = House();
        carried.Forces.Register(new Force("unrest") { Lifts = 20, Reach = 100 });
        var chairs = carried.World.Entities.All.Where(e => e.Def.Name == "chair").ToList();
        double forces = PerStep(carried, i =>
        {
            if (i % 60 != 0) return;
            for (int k = 0; k < chairs.Count; k++) carried.Forces.Carry("unrest", new Int3(32, 1, 32), chairs[k], new(2 + k % 10 * 6 + i / 60 % 2 * 3, 3, 4 + k / 10 * 6));
        });
        Assert.NotEmpty(carried.Forces.All);

        // Twenty people with nerves, who look for one another, dolls and the light.
        var afraid = House();
        var nerves = new Rules.Nerves(afraid, new Rules.RulesKit(afraid));
        nerves.Register(new("visitor")
        {
            Sources = [new(Rules.NerveCause.Dark, 100) { Level = 60 }, new(Rules.NerveCause.Alone, 100), new(Rules.NerveCause.Sees, 200) { Thing = "doll", Within = 20 },
                new(Rules.NerveCause.Sees, 200) { Who = "team:0", Within = 20 }, new(Rules.NerveCause.Near, -100) { Thing = "lamp1" }, new(Rules.NerveCause.Hears) { Shock = 1000 }],
            Reactions = [new("shaken", 30_000, 10_000)],
        });
        foreach (var a in afraid.Agents) nerves.Add(a, "visitor");
        double fear = PerStep(afraid);
        Assert.Contains(afraid.Agents, a => nerves.FearOf(a) > 0);

        // One room after the other: a corridor, and a hall of ten thousand cells.
        double Exchange(Int3 size)
        {
            var sim = House();
            Levels.Level Variant(int wall) => Levels.LevelReader.Read($"level 1\nsize {size.X} {size.Y} {size.Z}\nwall brick {wall},0,0..{wall},{size.Y - 1},{size.Z - 1} e\n");
            sim.Rooms.Define("room", new(8, 1, 12), "short", [new("short", Variant(size.X / 2)), new("long", Variant(size.X - 1))]);
            double best = double.MaxValue;
            for (int i = 0; i < 12; i++)
            {
                long start = Stopwatch.GetTimestamp();
                Assert.Equal(Reason.None, sim.Rooms.Exchange("room", i % 2 == 0 ? "long" : "short", unseenBy: Viewers.Tagged("nobody")));
                best = Math.Min(best, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                sim.Step();
            }
            return best;
        }
        double corridor = Exchange(new(12, 3, 3)), hall = Exchange(new(40, 10, 25));

        output.WriteLine($"plain {plain:0.000}, with {Things} things carried {forces:0.000}, with nerves for {People} {fear:0.000} ms per step; exchanging 108 cells {corridor:0.00}, 10000 cells {hall:0.0} ms");
        Assert.True(forces - plain < 1.5, $"forces: {forces - plain} ms per step");
        Assert.True(fear - plain < 1, $"nerves: {fear - plain} ms per step");
        Assert.True(corridor < 5, $"a corridor: {corridor} ms");
        Assert.True(hall < 80, $"a hall: {hall} ms");
    }
}
