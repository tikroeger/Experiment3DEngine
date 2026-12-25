using System.Diagnostics;
using Sim;

/// <summary>
/// What gas and heat in the air cost per world step, in the cases that matter, on 128 × 128 × 32.
/// Alone: dotnet run -c Release --project Sim.Bench -- air [part of a case's name]
///
/// Every case is played several times from the start and does exactly the same each time, so
/// for every step the quickest of the runs counts: what else the machine does drops out, and
/// the worst step is the worst step of the simulation. The number at the end of a line is a
/// checksum of all gas and heat after every step; a change that is only meant to be faster
/// must not change it.
/// </summary>
public static class AirBench
{
    private const int Size = 128, Runs = 5;

    /// <param name="Before">What happens before a step, by its number: leaks, flames.</param>
    private sealed record Case(string Name, int Steps, Func<(Simulation Sim, Action<int>? Before)> Build);

    private static readonly Case[] Cases =
    {
        new("a leak fills a closed room", 400, Leak),
        new("smoke spreads in a large hall", 400, () => Hall("smoke", 20)),
        new("steam spreads and condenses in a hall", 400, () => Hall("steam", 20)),
        new("a hot room cools", 400, () => HotRoom()),
        new("64 fires and chimneys in a town", 300, () => Town(sources: true)),
        new("a cloud of 4 000 cells burns off", 150, BurningCloud),
        new("a big cloud at rest", 400, CloudAtRest),
        new("a town where nothing happens", 400, () => Town(sources: false)),
        new("a hot room behind insulated walls", 400, () => HotRoom(insulation: 20)),
        new("four big hot cabins side by side", 60, HotCabins),
    };

    public static void Run(string? only = null)
    {
        Console.WriteLine();
        Console.WriteLine($"{"heat and gas, ms per world step",-40}{"mean",8}{"worst",8}   {"heat",7}{"gas",8}   {"cells looked at",16}{"ns each",9}{"bytes",8}   {"and fill",8}  checksum");
        foreach (var c in Cases)
            if (only == null || c.Name.Contains(only, StringComparison.OrdinalIgnoreCase)) Measure(c);
    }

    private static void Measure(Case c)
    {
        var heat = new double[c.Steps];
        var gas = new double[c.Steps];
        var fill = new double[c.Steps];
        foreach (var times in new[] { heat, gas, fill }) Array.Fill(times, double.MaxValue);
        long cells = 0, bytes = 0;
        ulong sum = 0;
        for (int run = 0; run < Runs; run++)
        {
            var (sim, before) = c.Build();
            while (sim.Materials.AwakeCount > 0) sim.Materials.Step(); // what was built settles first
            cells = 0;
            bytes = 0;
            sum = 14695981039346656037;
            for (int i = 0; i < c.Steps; i++)
            {
                before?.Invoke(i);
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                long t0 = Stopwatch.GetTimestamp();
                sim.Materials.Step();
                long t1 = Stopwatch.GetTimestamp();
                int warm = sim.Air.Thermal.ActiveCount;
                long t2 = Stopwatch.GetTimestamp();
                sim.Air.Thermal.Step();
                long t3 = Stopwatch.GetTimestamp();
                int gassy = sim.Air.Gas.ActiveCount;
                long t4 = Stopwatch.GetTimestamp();
                sim.Air.Gas.Step();
                long t5 = Stopwatch.GetTimestamp();
                bytes += GC.GetAllocatedBytesForCurrentThread() - allocated;
                cells += warm + gassy;
                Least(ref fill[i], t1 - t0);
                Least(ref heat[i], t3 - t2);
                Least(ref gas[i], t5 - t4);
                // Comparing after every step is what the checksum is for; the whole world only now and then.
                sum = Mix(Mix(sum, (ulong)warm), (ulong)gassy);
                if (i % 50 == 49 || i == c.Steps - 1) sum = Mix(sum, Checksum(sim.World));
            }
        }
        var whole = new double[c.Steps];
        for (int i = 0; i < c.Steps; i++) whole[i] = heat[i] + gas[i];
        double each = cells == 0 ? 0 : (heat.Sum() + gas.Sum()) * 1e6 / cells;
        Console.WriteLine($"{c.Name,-40}{whole.Average(),8:0.000}{whole.Max(),8:0.000}   {heat.Average(),7:0.000}{gas.Average(),8:0.000}   {cells / c.Steps,16}{each,9:0.0}{bytes / c.Steps,8}   {fill.Average(),8:0.000}  {sum:x16}");

        static void Least(ref double best, long ticks) => best = Math.Min(best, ticks * 1000.0 / Stopwatch.Frequency);
    }

    private static ulong Mix(ulong h, ulong v) => (h ^ v) * 1099511628211;

    private static ulong Checksum(World w)
    {
        // Order of chunks is order of creation, and part of what has to stay the same.
        ulong h = 14695981039346656037;
        foreach (var (cc, chunk) in w.Chunks)
        {
            h = Mix(h, (ulong)HashCodeOf(cc));
            if (chunk.Temp is { } temp)
                foreach (short t in temp) h = Mix(h, (ushort)t);
            foreach (byte f in chunk.FillAmt) h = Mix(h, f);
            foreach (var layer in chunk.Gas ?? Array.Empty<GasLayer>())
            {
                h = Mix(h, layer.Mat);
                foreach (ushort a in layer.Amt) h = Mix(h, a);
            }
        }
        return h;

        static uint HashCodeOf(Int3 c) => (uint)(c.X * 73856093 ^ c.Y * 19349663 ^ c.Z * 83492791);
    }

    // ---- the cases ----

    private static MaterialTable Table()
    {
        var t = MaterialTable.CreateDefault();
        t.Add(new("fuelgas", MaterialKind.Gas, 0.8f, 0.8f, 0.5f) { Buoyancy = 10 });
        t.Add(new("fumes", MaterialKind.Gas, 0.4f, 0.6f, 0.2f) { Buoyancy = -40, Decay = 1 });
        t.Add(new("haze", MaterialKind.Gas, 0.7f, 0.7f, 0.7f));
        return t;
    }

    /// <summary>A hall of 128 × 128, ten cells high, with a door somewhere, as nearly every game has one.</summary>
    private static Simulation Hall(int ambient = 15)
    {
        var w = new World(Table()) { AmbientTemperature = ambient };
        ushort stone = w.Materials.Id("stone"), brick = w.Materials.Id("brick");
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), stone);
        w.SetSolidBox(new(0, 11, 0), new(Size - 1, 11, Size - 1), stone);
        w.SetSolidBox(new(1, 31, 1), new(1, 31, 1), stone); // makes the world 32 high
        for (int i = 0; i < Size; i++)
        for (int y = 1; y < 11; y++)
        {
            w.SetFace(new(0, y, i), Axis.X, brick);
            w.SetFace(new(i, y, 0), Axis.Z, brick);
            if (i < Size - 1) w.SetFace(new(Size - 1, y, i), Axis.X, brick);
            if (i < Size - 1) w.SetFace(new(i, y, Size - 1), Axis.Z, brick);
        }
        w.SetFace(new(0, 1, 9), Axis.X, 0);
        w.SetFace(new(0, 2, 9), Axis.X, 0);
        w.Entities.PlaceOnFace(w.Entities.Create("door"), new(0, 1, 9), Axis.X);
        return new Simulation(w);
    }

    private static (Simulation, Action<int>?) Hall(string gas, int side)
    {
        var sim = Hall();
        var w = sim.World;
        ushort mat = w.Materials.Id(gas);
        for (int y = 1; y < 11; y++)
        for (int z = 50; z < 50 + side; z++)
        for (int x = 50; x < 50 + side; x++) w.SetGas(new(x, y, z), mat, 255);
        return (sim, null);
    }

    /// <summary>A room of 24 × 24 × 6 with shut doors, in which a pipe leaks two gases.</summary>
    private static (Simulation, Action<int>?) Leak()
    {
        var sim = Hall();
        var w = sim.World;
        Room(w, new(30, 1, 30), 24, 6);
        var leak = new Int3(35, 2, 41);
        sim.Air.Gas.SetEmitter(leak, w.Materials.Id("fuelgas"), 200);
        sim.Air.Gas.SetEmitter(leak, w.Materials.Id("fumes"), 100);
        return (sim, null);
    }

    private static (Simulation, Action<int>?) HotRoom(int insulation = 0)
    {
        var sim = Hall();
        var w = sim.World;
        if (insulation > 0) w.Materials.Add(new("plaster", MaterialKind.Solid, 0.9f, 0.9f, 0.9f) { Conductivity = 1, Insulation = insulation });
        if (insulation > 0) Room(w, new(30, 1, 30), 24, 6, "plaster", "plaster");
        else Room(w, new(30, 1, 30), 24, 6);
        for (int y = 1; y < 7; y++)
        for (int z = 30; z < 54; z++)
        for (int x = 30; x < 54; x++) w.SetTemperature(new(x, y, z), 400);
        return (sim, null);
    }

    /// <summary>Four cabins of 18 × 10 × 18 in a row, halted between two stops: neighbours have a wall in common.</summary>
    private static (Simulation, Action<int>?) HotCabins()
    {
        var w = new World(Table()) { AmbientTemperature = 10 };
        ushort stone = w.Materials.Id("stone"), wood = w.Materials.Id("wood"), glass = w.Materials.Id("glass");
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 0, Size - 1), stone);
        w.SetSolidBox(new(1, 31, 1), new(1, 31, 1), stone); // makes the world 32 high
        var sim = new Simulation(w);
        for (int i = 0; i < 4; i++)
        {
            var at = new Int3(20 + 18 * i, 2, 40);
            var cabin = MoverBody.Cabin(new(18, 10, 18), wood, i % 2 == 0 ? wood : glass);
            sim.Movers.Add(new MoverSpec("cabin " + i, cabin, new MoverPoint[] { new(at, "down"), new(at with { Y = 14 }, "up") })
                { Schedule = MoverSchedule.BackAndForth, Speed = 1000 });
        }
        for (int i = 0; i < 90; i++) sim.Step(); // only the air goes on from here
        if (sim.Movers.All.Count(m => !m.InGrid) != 4) throw new InvalidOperationException("the cabins are not on their way");
        for (int y = 2; y < 16; y++)
        for (int z = 40; z < 58; z++)
        for (int x = 20; x < 92; x++) w.SetTemperature(new(x, y, z), 200 + (x * 7 + y * 13 + z * 29) % 41);
        return (sim, null);
    }

    /// <summary>A room of thin walls and a thin ceiling, with a shut door in the middle of each of two walls.</summary>
    private static void Room(World w, Int3 at, int side, int height, string walls = "brick", string ceiling = "wood")
    {
        ushort brick = w.Materials.Id(walls), wood = w.Materials.Id(ceiling);
        for (int i = 0; i < side; i++)
        for (int y = 0; y < height; y++)
        {
            bool door = i == side / 2 && y < 2;
            if (!door) w.SetFace(new(at.X, at.Y + y, at.Z + i), Axis.X, brick);
            w.SetFace(new(at.X + side, at.Y + y, at.Z + i), Axis.X, brick);
            if (!door) w.SetFace(new(at.X + i, at.Y + y, at.Z), Axis.Z, brick);
            w.SetFace(new(at.X + i, at.Y + y, at.Z + side), Axis.Z, brick);
        }
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++) w.SetFace(new(at.X + x, at.Y + height, at.Z + z), Axis.Y, wood);
        w.Entities.PlaceOnFace(w.Entities.Create("door"), new(at.X, at.Y, at.Z + side / 2), Axis.X);
        w.Entities.PlaceOnFace(w.Entities.Create("door"), new(at.X + side / 2, at.Y, at.Z), Axis.Z);
    }

    /// <summary>64 small houses under the open sky, each with a fire inside and a smoking chimney if asked for.</summary>
    private static (Simulation, Action<int>?) Town(bool sources)
    {
        var w = new World(Table()) { AmbientTemperature = -5 };
        ushort stone = w.Materials.Id("stone"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(0, 0, 0), new(Size - 1, 3, Size - 1), stone);
        for (int z = 0; z < Size; z++)
        for (int x = 0; x < Size; x++) w.SetFill(new(x, 4, z), snow, 80);
        w.SetSolidBox(new(1, 31, 1), new(1, 31, 1), stone);
        var sim = new Simulation(w);
        sim.Materials.Bounds = (0, 0, Size - 1, Size - 1);
        for (int hz = 0; hz < 8; hz++)
        for (int hx = 0; hx < 8; hx++)
        {
            int x = hx * 16 + 4, z = hz * 16 + 4;
            for (int cz = 0; cz < 7; cz++)
            for (int cx = 0; cx < 7; cx++) w.SetFill(new(x + cx, 4, z + cz), snow, 0);
            Room(w, new(x, 4, z), 7, 3);
            if (!sources) continue;
            sim.Air.Thermal.SetSource(new(x + 3, 4, z + 3), 300);
            sim.Air.Gas.SetEmitter(new(x + 2, 8, z + 2), w.Materials.Id("smoke"), 40);
        }
        return (sim, null);
    }

    /// <summary>
    /// What burning gas does to the air, without the part that burns it: a flame runs through a
    /// cloud of 20 × 20 × 10 cells, each in its turn hot for a few steps and its gas smoke.
    /// </summary>
    private static (Simulation, Action<int>?) BurningCloud()
    {
        var (sim, _) = Hall("fuelgas", 20);
        var w = sim.World;
        ushort fuel = w.Materials.Id("fuelgas"), smoke = w.Materials.Id("smoke");
        return (sim, step =>
        {
            for (int y = 1; y < 11; y++)
            for (int z = 45; z < 75; z++)
            for (int x = 45; x < 75; x++)
            {
                int age = step - (Math.Abs(x - 60) + Math.Abs(z - 60) + Math.Abs(y - 5));
                if (age is < 0 or > 5) continue;
                var c = new Int3(x, y, z);
                int left = w.GetGas(c, fuel);
                if (left < 2) continue;
                int burnt = Math.Max(1, left / 3);
                w.SetGas(c, fuel, (byte)(left - burnt));
                w.AddGas(c, smoke, Math.Max(1, burnt / 2));
                w.SetTemperature(c, 900);
            }
        });
    }

    private static (Simulation, Action<int>?) CloudAtRest()
    {
        var (sim, _) = Hall("haze", 40);
        var w = sim.World;
        ushort haze = w.Materials.Id("haze");
        for (int y = 1; y < 11; y++)
        for (int z = 0; z < Size; z++)
        for (int x = 0; x < Size; x++) w.SetGas(new(x, y, z), haze, 100);
        for (int i = 0; i < 20; i++) sim.Air.Step();
        return (sim, null);
    }
}
