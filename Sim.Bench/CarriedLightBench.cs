using System.Diagnostics;
using Sim;
using Sim.Ai;

/// <summary>Twenty guards with torches walking about a building of 128 × 128 × 32: what the light in their hands costs per tick.</summary>
public static class CarriedLightBench
{
    private const int Size = 128;

    public static void Run()
    {
        Console.WriteLine();
        Measure("", torches: 20, read: true, report: false);
        Measure("20 guards on their rounds, no torches", torches: 0, read: false);
        Measure("  one of them with a torch", torches: 1, read: false);
        Measure("  all of them with torches", torches: 20, read: false);
        Measure("  and every level near them read whenever it changed", torches: 20, read: true);
    }

    private static void Measure(string what, int torches, bool read, bool report = true)
    {
        var defs = EntityDefTable.CreateDefault();
        defs.Add(new EntityDef("torch") { Carriable = true, LightRadius = 10, LightIntensity = 220 });
        var world = new World(MaterialTable.CreateDefault(), defs);
        ushort stone = world.Materials.Id("stone"), brick = world.Materials.Id("brick");
        world.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), stone);
        world.SetSolidBox(new(0, 31, 0), new(Size - 1, 31, Size - 1), stone);
        for (int line = 16; line < Size; line += 16)
        for (int i = 0; i < Size; i++)
        for (int y = 1; y <= 3; y++)
        {
            if (i % 16 == 8 && y < 3) continue;
            world.SetFace(new(line, y, i), Axis.X, brick);
            world.SetFace(new(i, y, line), Axis.Z, brick);
        }
        var sim = new Simulation(world);
        var npcs = sim.EnableNpcs(3);
        int guards = sim.Factions.Define("guards");
        sim.Factions.Set(guards, Factions.Player, Relation.Hostile);
        sim.Lights.Ambient = 20;
        for (int i = 0; i < 20; i++)
        {
            int x = 4 + i % 5 * 24, z = 4 + i / 5 * 30;
            var route = new[] { new Int3(x, 1, z), new Int3(x + 6, 1, z + 14), new Int3(x + 14, 1, z + 20), new Int3(x + 4, 1, z + 4) };
            var agent = sim.Spawn($"g{i}", route[0]);
            agent.Team = guards;
            if (i < torches) world.Entities.GiveTo(agent, world.Entities.Create("torch"));
            npcs.Add(agent, new NpcArchetype { Name = $"g{i}", Behaviours = new Behaviour[] { new Patrol { Waypoints = route.Select(c => new Waypoint(c, 0.2)).ToArray() } } });
        }
        var thieves = new List<Agent>();
        for (int i = 0; i < 4; i++) thieves.Add(sim.Spawn($"t{i}", new(20 + i * 28, 1, 60)));

        var times = new List<double>();
        long seen = 0;
        for (int t = 0; t < 60 * 60; t++)
        {
            if (t % 240 == 0)
                for (int i = 0; i < thieves.Count; i++)
                    sim.OrderMove(thieves[i], new(10 + (t / 240 * 37 + i * 29) % 108, 1, 10 + (t / 240 * 53 + i * 17) % 108));
            long version = sim.Lights.Version, start = Stopwatch.GetTimestamp();
            sim.Step();
            if (read && version != sim.Lights.Version)
                foreach (var agent in sim.Agents)
                    for (int dz = -10; dz <= 10; dz++)
                    for (int dx = -10; dx <= 10; dx++) seen += sim.Lights.LightAt(new(agent.Cell.X + dx, 2, agent.Cell.Z + dz));
            times.Add((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);
        }
        if (!report) return;
        double mean = times.Average();
        times.Sort();
        Console.WriteLine($"{what,-58} mean {mean:F4} ms   median {times[times.Count / 2]:F4}   99% {times[times.Count * 99 / 100]:F3}   worst {times[^1]:F2}   {sim.Lights.Recomputes} fields{(seen == 1 ? "." : "")}");
    }
}
