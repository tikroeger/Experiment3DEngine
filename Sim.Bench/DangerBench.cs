using System.Diagnostics;
using Sim;

/// <summary>What the dangers of DESIGN.md sections 25 and 26 cost: with nothing going on, and with a hall full of gas, on 128 × 128 × 32.</summary>
public static class DangerBench
{
    private const int Size = 128;

    public static void Run()
    {
        Console.WriteLine();
        Quiet("", hazards: true, gases: true, people: 20, report: false);
        Quiet("20 people, nobody told of anything", hazards: false, gases: false, people: 20);
        Quiet("  all of them people hazards are watched for", hazards: true, gases: false, people: 20);
        Quiet("  and 32 000 cells of gas that could burn", hazards: true, gases: true, people: 20);
        Gas("", 100, null, report: false);
        Gas("a cloud of 4 000 cells burns off", 60, null);
        Gas("  the same dense enough to explode", 220, 120);
    }

    private static Simulation Hall(bool gases, int people, bool hazards, int? explodesFrom = 120)
    {
        var table = MaterialTables.CreateFlammable();
        if (gases) MaterialTables.AddFuelGases(table);
        table = MaterialTables.With(table, d => d.Name == "fuelgas" ? d with { GasFire = d.GasFire! with { ExplodesFrom = explodesFrom } } : d);
        var world = new World(table) { AmbientTemperature = 15 };
        ushort stone = world.Materials.Id("stone");
        world.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), stone);
        world.SetSolidBox(new(0, 11, 0), new(Size - 1, 11, Size - 1), stone);
        var sim = new Simulation(world);
        if (hazards)
        {
            sim.Hazards.Define("person", new HazardLimits());
            sim.Hazards.Everyone = "person";
        }
        for (int i = 0; i < people; i++) sim.Spawn($"p{i}", new(4 + i * 6, 1, 4 + i * 5 % 110));
        return sim;
    }

    private static void Quiet(string what, bool hazards, bool gases, int people, bool report = true)
    {
        var sim = Hall(gases, people, hazards);
        var world = sim.World;
        if (gases)
            for (int x = 40; x < 104; x++)
            for (int z = 40; z < 90; z++)
            for (int y = 1; y < 11; y++) world.SetGas(new(x, y, z), world.Materials.Id("fuelgas"), 100);
        // The gas goes on spreading: what that costs is not the question here, so fire and burning gas are timed by themselves too.
        long begun = 0, own = 0;
        sim.AddSystem("bench before", StepPhase.AfterWorld, Simulation.FireOrder - 1, _ => begun = Stopwatch.GetTimestamp());
        sim.AddSystem("bench after", StepPhase.AfterWorld, Simulation.FireOrder, _ => own += Stopwatch.GetTimestamp() - begun);
        for (int i = 0; i < 600; i++) sim.Step();
        const int steps = 6000;
        own = 0;
        long bytes = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
        for (int i = 0; i < steps; i++) sim.Step();
        double us = (Stopwatch.GetTimestamp() - start) * 1e6 / Stopwatch.Frequency / steps;
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        if (report) Console.WriteLine($"{what,-52}{us,8:0.00} µs per tick, of that fire and burning gas {own * 1e6 / Stopwatch.Frequency / steps:0.00}, {bytes / (double)steps:0.0} bytes allocated, {sim.Air.Gas.ActiveCount} cells of gas awake");
    }

    private static void Gas(string what, byte dense, int? explodesFrom, bool report = true)
    {
        var sim = Hall(gases: true, people: 20, hazards: true, explodesFrom);
        var world = sim.World;
        ushort gas = world.Materials.Id("fuelgas");
        for (int x = 40; x < 60; x++)
        for (int z = 40; z < 60; z++)
        for (int y = 1; y < 11; y++) world.SetGas(new(x, y, z), gas, dense);
        int bangs = 0;
        sim.GasFire.Exploded += _ => bangs++;
        long begun = 0;
        double own = 0;
        sim.AddSystem("bench before", StepPhase.AfterWorld, Simulation.FireOrder - 1, _ => begun = Stopwatch.GetTimestamp());
        sim.AddSystem("bench after", StepPhase.AfterWorld, Simulation.FireOrder, _ => own = (Stopwatch.GetTimestamp() - begun) * 1000.0 / Stopwatch.Frequency);
        sim.GasFire.Ignite(new(50, 5, 50));
        var steps = new List<double>();
        var owns = new List<double>();
        int most = 0;
        while (steps.Count < 400 && (steps.Count < 3 || sim.GasFire.BurningCount > 0))
        {
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < Simulation.MaterialInterval; i++) sim.Step();
            steps.Add((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);
            owns.Add(own);
            most = Math.Max(most, sim.GasFire.BurningCount);
        }
        if (!report) return;
        Console.WriteLine($"{what,-52}{steps.Count} world steps, up to {most} cells burning, {bangs} explosions, {sim.GasFire.UnitsBurnt} units");
        Console.WriteLine($"  per world step, everything:    {Of(steps)}");
        Console.WriteLine($"  of that fire and burning gas:  {Of(owns)}");

        static string Of(List<double> times)
        {
            var sorted = times.Order().ToList();
            return $"mean {sorted.Average():0.000} ms, median {sorted[sorted.Count / 2]:0.000} ms, worst {sorted[^1]:0.000} ms";
        }
    }
}
