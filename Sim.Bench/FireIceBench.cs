using System.Diagnostics;
using Sim;

/// <summary>A two-storey wooden house burning down and a pond of 20 × 20 freezing and thawing, each in a world of 128 × 128 × 32.</summary>
public static class FireIceBench
{
    private const int Size = 128, Ground = 8;

    public static void Run()
    {
        Console.WriteLine();
        House(report: false); // once through unmeasured, for the JIT compiler
        House(report: true);
        Pond(report: false);
        Pond(report: true);
        Flood(report: false);
        Flood(report: true);
    }

    private static Simulation Flat(int ambient)
    {
        var world = new World(MaterialTables.Freezing(MaterialTables.CreateFlammable())) { AmbientTemperature = ambient };
        world.SetSolidBox(new Int3(0, 0, 0), new Int3(Size - 1, Ground - 1, Size - 1), world.Materials.Id("stone"));
        var sim = new Simulation(world) { WeatherArea = (0, 0, Size - 1, Size - 1, 31) };
        sim.Materials.Bounds = (0, 0, Size - 1, Size - 1);
        return sim;
    }

    /// <summary>World steps until <paramref name="done"/>, timing the whole step and one system in it.</summary>
    private static void Measure(Simulation sim, int order, string what, bool report, int max, Func<bool> done, Func<string> note)
    {
        long begun = 0;
        double own = 0;
        var owns = new List<double>();
        sim.AddSystem("bench before", StepPhase.AfterWorld, order - 1, _ => begun = Stopwatch.GetTimestamp());
        sim.AddSystem("bench after", StepPhase.AfterWorld, order + 1, _ => own = (Stopwatch.GetTimestamp() - begun) * 1000.0 / Stopwatch.Frequency);
        var steps = new List<double>();
        while (steps.Count < max && !done())
        {
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < Simulation.MaterialInterval; i++) sim.Step();
            steps.Add((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);
            owns.Add(own);
        }
        sim.RemoveSystem("bench before");
        sim.RemoveSystem("bench after");
        if (!report) return;
        Console.WriteLine($"{what,-46}{steps.Sum(),10:0.00} ms  {steps.Count} world steps{(steps.Count == max ? " (stopped there)" : "")}, {note()}");
        Console.WriteLine($"  per world step, everything: {Of(steps)}");
        Console.WriteLine($"  of that the {(order == Simulation.FireOrder ? "fire" : "ice"),-4} itself:     {Of(owns)}");

        static string Of(List<double> times)
        {
            var sorted = times.Order().ToList();
            return $"mean {sorted.Average():0.000} ms, median {sorted[sorted.Count / 2]:0.000} ms, p99 {sorted[(int)(sorted.Count * 0.99)]:0.000} ms, worst {sorted[^1]:0.000} ms";
        }
    }

    /// <summary>What a fire costs that is nowhere near what moves: 96 × 96 cells of water in heaps run out into each other, with and without one burning block high above.</summary>
    private static void Flood(bool report)
    {
        const int rounds = 8, steps = 60;
        var times = new[] { new List<double>(), new List<double>() };
        long changes = 0;
        for (int round = 0; round < rounds; round++)
            foreach (int fires in new[] { 0, 1 })
            {
                var sim = Flat(10);
                var w = sim.World;
                ushort water = w.Materials.Id("water");
                for (int x = 1; x < 97; x++)
                for (int z = 1; z < 97; z++)
                for (int y = Ground; y < Ground + 3; y++)
                    if ((x / 3 + z / 3) % 2 == 0) w.SetFill(new Int3(x, y, z), water, 255);
                var post = new Int3(50, Ground + 9, 50);
                w.SetSolid(post, w.Materials.Id("wood"));
                if (fires > 0 && !sim.Fire.Ignite(FireTarget.Block(post))) throw new InvalidOperationException("does not burn");
                if (fires > 0) w.SetTemperature(post + Int3.Up, 300); // as it is above a fire
                changes = 0;
                w.Changed += _ => changes++;
                for (int i = 0; i < steps; i++)
                {
                    long start = Stopwatch.GetTimestamp();
                    sim.Materials.Step();
                    times[fires].Add((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);
                }
            }
        if (!report) return;
        foreach (int fires in new[] { 0, 1 })
        {
            var sorted = times[fires].Order().ToList();
            Console.WriteLine($"{(fires == 0 ? "a flood, nothing burns" : "  the same with one fire far off"),-46}{sorted[sorted.Count / 2],10:0.00} ms  median material step, best {sorted[0]:0.00} ms, {changes / steps} cells changed in each");
        }
    }

    private static void House(bool report)
    {
        var sim = Flat(10);
        var w = sim.World;
        ushort wood = w.Materials.Id("wood"), cloth = w.Materials.Id("cloth");
        const int o = 58, size = 12;
        for (int storey = 0; storey < 2; storey++)
        {
            int y0 = Ground + storey * 3;
            for (int y = y0; y < y0 + 3; y++)
                for (int i = 0; i < size; i++)
                {
                    bool opening = y == y0 + 1 && i % 4 == 2 || storey == 0 && i == 5 && y < y0 + 2;
                    if (!opening) w.SetFace(new Int3(o + i, y, o), Axis.Z, wood);
                    if (!opening) w.SetFace(new Int3(o + i, y, o + size), Axis.Z, wood);
                    w.SetFace(new Int3(o, y, o + i), Axis.X, wood);
                    w.SetFace(new Int3(o + size, y, o + i), Axis.X, wood);
                    if (i is not (2 or 3)) w.SetFace(new Int3(o + i, y, o + 6), Axis.Z, y == y0 + 2 ? wood : cloth);
                }
            for (int x = 0; x < size; x++)
                for (int z = 0; z < size; z++)
                    if (storey == 1 || x > 1 || z > 3) w.SetFace(new Int3(o + x, y0 + 3, o + z), Axis.Y, wood);
        }
        int pieces = 0, burnt = 0, most = 0;
        for (int y = Ground; y <= Ground + 6; y++)
        for (int z = o; z <= o + size; z++)
        for (int x = o; x <= o + size; x++)
        for (int a = 0; a < 3; a++)
            if (w.GetFace(new Int3(x, y, z), (Axis)a) != MaterialTable.Air) pieces++;
        sim.Fire.BurntOut += _ => burnt++;

        // The world at rest first: what fire costs where nothing burns.
        for (int i = 0; i < 60; i++) sim.Step();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < 60_000; i++) sim.Step();
        double idle = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        if (report) Console.WriteLine($"{"10 000 world steps, nothing burns or freezes",-46}{idle,10:0.00} ms  {idle / 10:0.00} µs per world step, {bytes} bytes allocated");

        sim.Fire.Ignite(FireTarget.Face(new Int3(o + 4, Ground, o + 6), Axis.Z));
        Measure(sim, Simulation.FireOrder, "a two-storey house burns down", report, 6000,
            () => { most = Math.Max(most, sim.Fire.BurningCount); return sim.Fire.AwakeCount == 0; },
            () => $"{burnt} of {pieces} pieces burnt, up to {most} at once, {sim.Fire.Lights.Count} lights left");
        Measure(sim, Simulation.FireOrder, "  until the world is at rest again", report, 6000,
            () => sim.Materials.AwakeCount == 0 && sim.Air.Thermal.ActiveCount == 0 && sim.Air.Gas.ActiveCount == 0, () => "smoke and heat going away");
    }

    private static void Pond(bool report)
    {
        var sim = Flat(-5);
        var w = sim.World;
        ushort water = w.Materials.Id("water");
        for (int z = 50; z < 70; z++)
        for (int x = 50; x < 70; x++)
        for (int y = Ground - 2; y < Ground; y++)
        {
            w.SetSolid(new Int3(x, y, z), 0);
            w.SetFill(new Int3(x, y, z), water, y == Ground - 1 ? (byte)220 : (byte)255);
        }
        Measure(sim, Simulation.IceOrder, "a pond of 20 × 20 × 2 freezes through at −5 °C", report, 6000, () => sim.Ice.AwakeCount == 0 && sim.Ice.UnitsFrozen > 0,
            () => $"{sim.Ice.UnitsFrozen} units frozen");
        w.AmbientTemperature = 5;
        Measure(sim, Simulation.IceOrder, "  and thaws at +5 °C", report, 6000, () => sim.Ice.AwakeCount == 0 && sim.Ice.UnitsThawed > 0,
            () => $"{sim.Ice.UnitsThawed} units thawed");
        if (sim.Ice.UnitsThawed != sim.Ice.UnitsFrozen) throw new InvalidOperationException("water went missing");
    }
}
