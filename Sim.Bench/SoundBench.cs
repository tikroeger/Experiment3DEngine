using System.Diagnostics;
using Sim;
using Sim.Ai;

/// <summary>A bang and the guards who hear it: what the one step costs in which all of them do.</summary>
public static class SoundBench
{
    private const int Size = 96;

    private enum Place { OpenSky, Rooms, Bunkers }

    public static void Run()
    {
        Console.WriteLine();
        Measure(Place.OpenSky, 9, 25, report: false);
        Measure(Place.Rooms, 9, 25, report: false);
        foreach (var place in new[] { Place.OpenSky, Place.Rooms, Place.Bunkers })
        foreach (double loudness in new[] { 14.0, 25, 40 })
        foreach (int guards in new[] { 1, 6, 9, 40 })
            Measure(place, guards, loudness);
    }

    private static void Measure(Place place, int guards, double loudness, bool report = true)
    {
        var world = new World(MaterialTable.CreateDefault());
        ushort stone = world.Materials.Id("stone"), brick = world.Materials.Id("brick");
        world.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), stone);
        if (place == Place.Rooms)
            for (int line = 8; line < Size; line += 8)
            for (int i = 0; i < Size; i++)
            for (int y = 1; y <= 3; y++)
            {
                if (i % 8 == 4 && y < 3) continue;
                world.SetFace(new(line, y, i), Axis.X, brick);
                world.SetFace(new(i, y, line), Axis.Z, brick);
            }
        var sim = new Simulation(world);
        var npcs = sim.EnableNpcs(3);
        int team = sim.Factions.Define("guards"), heard = 0;
        npcs.NoiseHeard += (_, _, _) => heard++;
        for (int i = 0; i < guards; i++)
        {
            // All round the middle, near and far.
            double angle = i * 2.4, far = 3 + i * 7 % 17;
            var cell = new Int3(48 + (int)(Math.Cos(angle) * far), 1, 48 + (int)(Math.Sin(angle) * far));
            if (place == Place.Bunkers)
            {
                // Shut in on all sides: the sound looks for a way in and finds none.
                world.SetSolidBox(cell - new Int3(1, 0, 1), cell + new Int3(1, 3, 1), stone);
                world.SetSolidBox(cell, cell + Int3.Up, MaterialTable.Air);
            }
            var agent = sim.Spawn($"g{i}", cell);
            agent.Team = team;
            npcs.Add(agent, new NpcArchetype { Name = $"g{i}", Behaviours = Array.Empty<Behaviour>() });
        }
        var times = new List<double>();
        for (int bang = 0; bang < 12; bang++)
        {
            for (int t = 0; t < 10; t++) sim.Step();
            if (bang == 0) heard = 0;
            sim.EmitNoise(new Vec3d(48.5, 1.5, 48.5), loudness);
            long start = Stopwatch.GetTimestamp();
            sim.Step();
            times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        times.Sort();
        if (report) Console.WriteLine($"{$"a noise of {loudness} m, {place}, {guards} guards",-50} {times[times.Count / 2],9:0.000} ms the step it is heard in, worst {times[^1]:0.000}; heard by {heard / 12.0:0.#}");
    }
}
