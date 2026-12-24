using System.Diagnostics;
using Sim;
using Sim.Ai;

/// <summary>Fifty NPCs in a 128 × 128 building: what the behaviour layer costs per tick.</summary>
public static class NpcBench
{
    private const int Size = 128;

    public static void Run()
    {
        Console.WriteLine();
        // Once through unmeasured, so the numbers below are not mostly the JIT compiler's.
        Measure("", pursue: false, npcs: true, report: false);
        Measure("", pursue: true, npcs: true, report: false);
        Measure("50 NPCs patrolling, 4 intruders about", pursue: false, npcs: true);
        Measure("  the same walking without brains", pursue: false, npcs: false);
        Measure("50 NPCs all hunting 4 intruders", pursue: true, npcs: true);
    }

    private static void Measure(string what, bool pursue, bool npcs, bool report = true)
    {
        var world = new World(MaterialTable.CreateDefault());
        ushort stone = world.Materials.Id("stone"), brick = world.Materials.Id("brick");
        world.SetSolidBox(new Int3(0, 0, 0), new Int3(Size - 1, 0, Size - 1), stone);
        // Rooms of 16 × 16 with a doorway in every wall.
        for (int line = 16; line < Size; line += 16)
        for (int i = 0; i < Size; i++)
        for (int y = 1; y <= 3; y++)
        {
            bool door = i % 16 == 8 && y < 3;
            if (door) continue;
            world.SetFace(new Int3(line, y, i), Axis.X, brick);
            world.SetFace(new Int3(i, y, line), Axis.Z, brick);
        }

        var sim = new Simulation(world);
        var director = npcs ? sim.EnableNpcs(3) : null;
        int guards = sim.Factions.Define("guards");
        sim.Factions.Set(guards, Factions.Player, Relation.Hostile);
        if (director != null)
        {
            director.Light = new LightMap(world, 70);
            for (int x = 8; x < Size; x += 32)
            for (int z = 8; z < Size; z += 32)
                director.Light.AddLight(new Int3(x, 3, z), 10, 200);
        }

        var walkers = new List<(Agent Agent, Int3[] Route)>();
        for (int i = 0; i < 50; i++)
        {
            int x = 4 + i % 10 * 12, z = 4 + i / 10 * 24;
            var route = new[] { new Int3(x, 1, z), new Int3(x + 6, 1, z + 14), new Int3(x - 2, 1, z + 20), new Int3(x + 4, 1, z + 4) };
            var agent = sim.Spawn($"g{i}", route[0]);
            agent.Team = guards;
            walkers.Add((agent, route));
            director?.Add(agent, new NpcArchetype
            {
                ShoutLoudness = pursue ? 0 : 16,
                Behaviours = new Behaviour[]
                {
                    new Patrol { Waypoints = route.Select(c => new Waypoint(c, 0.5)).ToArray() },
                    new Investigate(),
                    new Pursue(),
                },
            });
        }
        var intruders = new List<Agent>();
        for (int i = 0; i < 4; i++) intruders.Add(sim.Spawn($"p{i}", new Int3(20 + i * 28, 1, 60)));
        if (pursue && director != null)
            foreach (var brain in director.Brains)
                brain.Reveal(intruders[brain.Agent.Id % 4], intruders[brain.Agent.Id % 4].Cell);

        var times = new List<double>();
        var legs = new int[walkers.Count];
        const int ticks = 60 * 60;
        for (int t = 0; t < ticks; t++)
        {
            if (t % 240 == 0)
                for (int i = 0; i < intruders.Count; i++)
                    sim.OrderMove(intruders[i], new Int3(10 + (t / 240 * 37 + i * 29) % 108, 1, 10 + (t / 240 * 53 + i * 17) % 108));
            if (director == null)
                for (int i = 0; i < walkers.Count; i++)
                    if (!walkers[i].Agent.Moving) sim.OrderMove(walkers[i].Agent, walkers[i].Route[++legs[i] % 4]);
            long start = Stopwatch.GetTimestamp();
            sim.Step();
            times.Add((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);
        }
        if (!report) return;
        double total = times.Sum();
        times.Sort();
        string note = $"per tick: mean {times.Average():0.0000}, p99 {times[(int)(times.Count * 0.99)]:0.000}, worst {times[^1]:0.00} ms";
        if (director != null)
            note += $"; {director.PathSearches} path and {director.SoundSearches} sound searches, {director.Brains.Count(b => b.Alert == AlertLevel.Alert)} alert at the end";
        Console.WriteLine($"{what,-46}{total,10:0.00} ms  {note}");
    }
}
