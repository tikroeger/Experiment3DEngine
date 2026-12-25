using System.Diagnostics;
using System.Security.Cryptography;
using Sim;

/// <summary>
/// Everything at once (<see cref="WholeWorld"/>): how long a tick takes and which part of it, what is allocated, how large a save is and how long it takes.
/// The same game is played several times and the shortest time of each tick counts, so that what else the machine does is left out; the sum over
/// the saves on the way must be the same each time, and after a change that is only to make things quicker.
/// <code>
/// dotnet run -c Release --project Sim.Bench -- whole             all parts together
/// dotnet run -c Release --project Sim.Bench -- whole alone       nothing, each part alone, all
/// dotnet run -c Release --project Sim.Bench -- whole Fire,Gas    these parts
/// </code>
/// </summary>
static class WholeBench
{
    private const int Ticks = 4800, Settled = 60;

    /// <summary>What one play tells: times in ms, for each tick and, by the names of the parts, for each part of it.</summary>
    private sealed class Play
    {
        public readonly double[] Tick = new double[Ticks];
        public readonly SortedDictionary<string, double[]> Laps = new(StringComparer.Ordinal);
        public readonly SortedDictionary<string, long> Bytes = new(StringComparer.Ordinal);
        public long BytesInAll;
        public string Sum = "";

        public void Best(Play other)
        {
            for (int i = 0; i < Ticks; i++) Tick[i] = Math.Min(Tick[i], other.Tick[i]);
            foreach (var (name, times) in other.Laps)
                for (int i = 0; i < Ticks; i++) Laps[name][i] = Math.Min(Laps[name][i], times[i]);
        }
    }

    public static void Run(string? what)
    {
        if (what == "alone")
        {
            Console.WriteLine($"{"",-10}{"tick: middle",14}{"99 %",8}{"worst",8}   {"world step: middle",18}{"99 %",8}{"worst",8}{"KB/tick",10}");
            var each = Enum.GetValues<Parts>().Where(p => p is not (Parts.None or Parts.All)).Select(p => p == Parts.Ghosts ? p | Parts.Lamps : p);
            foreach (var parts in each.Prepend(Parts.None).Append(Parts.All))
            {
                var play = Measure(parts, 3);
                var (tick, world) = (Spread(play.Tick, _ => true), Spread(play.Tick, IsWorldStep));
                Console.WriteLine($"{parts,-14}{tick.Middle,10:0.00}{tick.Most,8:0.00}{tick.Worst,8:0.00}   {world.Middle,18:0.00}{world.Most,8:0.00}{world.Worst,8:0.00}{play.BytesInAll / 1024.0 / Ticks,10:0.0}");
            }
            return;
        }
        Together(what == null ? Parts.All : Enum.Parse<Parts>(what));
    }

    private static bool IsWorldStep(int tick) => (tick + 1) % Simulation.MaterialInterval == 0;

    private static Play Measure(Parts parts, int runs)
    {
        PlayOnce(parts, bytes: false); // warms up
        var best = PlayOnce(parts, bytes: false);
        for (int i = 1; i < runs; i++)
        {
            var next = PlayOnce(parts, bytes: false);
            if (next.Sum != best.Sum) throw new InvalidOperationException("two plays of the same game differ");
            best.Best(next);
        }
        var counted = PlayOnce(parts, bytes: true);
        best.BytesInAll = counted.BytesInAll;
        foreach (var (name, n) in counted.Bytes) best.Bytes[name] = n;
        return best;
    }

    private static Play PlayOnce(Parts parts, bool bytes)
    {
        var whole = new WholeWorld(parts);
        var play = new Play();
        int tick = 0;
        long last = 0, lastBytes = 0;
        if (bytes)
            whole.Game.Lap = name =>
            {
                long now = GC.GetAllocatedBytesForCurrentThread();
                play.Bytes[name] = play.Bytes.GetValueOrDefault(name) + now - lastBytes;
                lastBytes = GC.GetAllocatedBytesForCurrentThread();
            };
        else
            whole.Game.Lap = name =>
            {
                long now = Stopwatch.GetTimestamp();
                if (!play.Laps.TryGetValue(name, out var times)) play.Laps[name] = times = new double[Ticks];
                times[tick] += (now - last) * 1000.0 / Stopwatch.Frequency;
                last = Stopwatch.GetTimestamp();
            };
        using var sum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        GC.Collect();
        for (; tick < Ticks; tick++)
        {
            whole.Before(tick);
            if (tick % 480 == 479) sum.AppendData(Save(whole.Game));
            long start = Stopwatch.GetTimestamp(), startBytes = GC.GetAllocatedBytesForCurrentThread();
            last = start;
            lastBytes = startBytes;
            whole.Game.Step();
            play.Tick[tick] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            play.BytesInAll += GC.GetAllocatedBytesForCurrentThread() - startBytes;
        }
        play.Sum = Convert.ToHexString(sum.GetHashAndReset())[..16];
        return play;
    }

    private static byte[] Save(Simulation sim)
    {
        using var file = new MemoryStream();
        WorldSerializer.Save(sim.World, file);
        return file.ToArray();
    }

    /// <summary>The middle, the time that only one tick in a hundred is longer than, and the longest; the first second, in which all begins at once, is left out.</summary>
    private static (double Middle, double Most, double Worst) Spread(double[] times, Func<int, bool> which)
    {
        var sorted = times.Where((_, i) => i >= Settled && which(i)).Order().ToArray();
        if (sorted.Length == 0) return default; // a part that ran only in the first second
        return (sorted[sorted.Length / 2], sorted[(int)(sorted.Length * 0.99)], sorted[^1]);
    }

    private static void Together(Parts parts)
    {
        long empty = GC.GetTotalMemory(true);
        var start = Stopwatch.GetTimestamp();
        var whole = new WholeWorld(parts);
        Console.WriteLine($"{parts}: {Ticks} ticks. Built in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms, {(GC.GetTotalMemory(true) - empty) / 1048576.0:0.0} MB in memory");

        var play = Measure(parts, 5);
        void Line(string name, (double Middle, double Most, double Worst) t, string more = "") => Console.WriteLine($"{name,-24}{t.Middle,9:0.000}{t.Most,9:0.000}{t.Worst,9:0.000}{more}");
        Console.WriteLine($"sum over the saves {play.Sum}\n{"ms",-24}{"middle",9}{"99 %",9}{"worst",9}");
        Line("every tick", Spread(play.Tick, _ => true));
        Line("world step", Spread(play.Tick, IsWorldStep));
        Line("the ticks between", Spread(play.Tick, i => !IsWorldStep(i)));
        Console.WriteLine($"longer than 4 ms: {play.Tick.Skip(Settled).Count(t => t > 4)} ticks, than 8 ms: {play.Tick.Skip(Settled).Count(t => t > 8)}, than 16 ms: {play.Tick.Skip(Settled).Count(t => t > 16)}");

        Console.WriteLine($"\n{"part, when it runs",-24}{"middle",9}{"99 %",9}{"worst",9}{"share",8}{"bytes/tick",12}");
        double all = play.Tick.Sum();
        foreach (var (name, times) in play.Laps.OrderByDescending(l => l.Value.Sum()))
            Line(name, Spread(times, i => times[i] > 0), $"{times.Sum() / all,8:0.0%}{(double)play.Bytes.GetValueOrDefault(name) / Ticks,12:0}");
        Console.WriteLine($"allocated in all: {play.BytesInAll / (double)Ticks:0} bytes a tick");

        Console.WriteLine("\nthe longest ticks");
        foreach (int i in Enumerable.Range(Settled, Ticks - Settled).OrderByDescending(i => play.Tick[i]).Take(8))
            Console.WriteLine($"  {i,5}: {play.Tick[i],7:0.00} ms: {string.Join(", ", play.Laps.OrderByDescending(l => l.Value[i]).Take(4).Select(l => $"{l.Key} {l.Value[i]:0.00}"))}");

        // Saving and loading, in the middle of it all. Measured as a game does it: once, not warmed up; and at its best.
        for (int tick = 0; tick < Ticks; tick++)
        {
            whole.Before(tick);
            whole.Game.Step();
        }
        Console.WriteLine($"\nat the end {(GC.GetTotalMemory(true) - empty) / 1048576.0:0.0} MB in memory, {whole.Game.World.Chunks.Count} chunks, {whole.Game.World.Entities.All.Count()} entities");
        byte[] file = Array.Empty<byte>();
        long before = GC.GetAllocatedBytesForCurrentThread();
        var saves = Times(8, () => file = Save(whole.Game));
        long saved = GC.GetAllocatedBytesForCurrentThread() - before;
        Console.WriteLine($"save: {file.Length / 1024.0:0} KB, first {saves[0]:0.0} ms, best {saves.Min():0.0} ms, {saved / 8 / 1048576.0:0.0} MB allocated");
        var loads = Times(5, () => WholeWorld.Load(file, parts));
        Console.WriteLine($"load into a new game: first {loads[0]:0.0} ms, best {loads.Min():0.0} ms");
        var again = Times(5, () => WorldSerializer.LoadInto(whole.Game.World, new MemoryStream(file)));
        Console.WriteLine($"load into the running game: first {again[0]:0.0} ms, best {again.Min():0.0} ms");
    }

    private static double[] Times(int n, Action act)
    {
        var times = new double[n];
        for (int i = 0; i < n; i++)
        {
            long start = Stopwatch.GetTimestamp();
            act();
            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        return times;
    }
}
