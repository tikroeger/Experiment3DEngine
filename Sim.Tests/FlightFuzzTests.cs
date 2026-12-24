using Sim;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>Things thrown about at random in a small house: every flight goes as its preview said, and saves in between change nothing.</summary>
public class FlightFuzzTests(ITestOutputHelper output)
{
    private const int Size = 12;
    private static readonly string[] Types = { "stone", "dart", "spear", "ball", "vase", "chair", "lantern", "torch", "coin" };

    private static World Empty() => new(MaterialTables.CreateFlammable(), FlightTests.FlyingDefs());

    private static Simulation New(int seed)
    {
        var random = new Random(seed);
        var w = Empty();
        ushort Mat(string name) => w.Materials.Id(name);
        w.SetSolidBox(new(-1, 0, -1), new(Size, 8, Size), Mat("stone"));
        w.SetSolidBox(new(0, 1, 0), new(Size - 1, 8, Size - 1), 0);
        foreach (string wall in new[] { "glass", "brick", "wood" })
            for (int n = 0; n < 12; n++) w.SetFace(new(random.Next(1, Size), random.Next(1, 4), random.Next(1, Size)), (Axis)random.Next(3), Mat(wall));
        w.SetSolidBox(new(2, 0, 2), new(3, 0, 3), 0); // a hole out of the world
        for (int n = 0; n < 12; n++) w.SetSolid(new(random.Next(Size), random.Next(1, 3), random.Next(Size)), Mat("stone"), (CellShape)random.Next(2));
        for (int n = 0; n < 8; n++)
        {
            var c = new Int3(random.Next(Size), 1, random.Next(Size));
            if (!w.IsFullSolid(c)) w.SetFill(c, Mat("snow"), (byte)random.Next(20, 250));
        }
        var sim = new Simulation(w);
        for (int i = 0; i < 4; i++) sim.Spawn("p", new(random.Next(Size), 1, random.Next(Size)));
        return sim;
    }

    private static void Launch(Simulation sim, int seed)
    {
        var random = new Random(unchecked(seed * 7919 + (int)sim.Tick));
        if (random.Next(3) == 0 && sim.Agents.Count > 0) sim.OrderMove(sim.Agents[random.Next(sim.Agents.Count)], new(random.Next(Size), 1, random.Next(Size)));
        var from = new Vec3d(random.NextDouble() * Size, 1 + random.NextDouble() * 3, random.NextDouble() * Size);
        var velocity = new Int3(random.Next(-20_000, 20_000), random.Next(-5000, 9000), random.Next(-20_000, 20_000));
        var lying = sim.Entities.All.Where(e => e.Placement == EntityPlacement.Cells && e.Def.Name != "door").ToList();
        if (lying.Count > 30) { sim.Entities.Remove(lying[random.Next(lying.Count)]); return; }
        string type = Types[random.Next(Types.Length)];
        var thing = lying.Count > 5 && random.Next(2) == 0 ? lying[random.Next(lying.Count)] : sim.Entities.Create(type);
        if (thing.Def.Slots > 0 && thing.Placement == EntityPlacement.None && random.Next(2) == 0) sim.Entities.PutInto(thing, sim.Entities.Create("coin"));
        var by = random.Next(2) == 0 && sim.Agents.Count > 0 ? sim.Agents[random.Next(sim.Agents.Count)] : null;
        if (sim.Flights.Launch(thing, from, velocity, by, random.Next(2) == 0 ? "trap" : null) == null) sim.Entities.Remove(thing);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Every_flight_goes_as_the_preview_said(int seed)
    {
        var random = new Random(seed);
        int flown = 0;
        var ends = new SortedDictionary<FlightNewsKind, int>();
        var sim = New(seed);
        for (int n = 0; n < 150; n++)
        {
            string type = Types[random.Next(Types.Length)];
            var from = new Vec3d(random.NextDouble() * Size, 1 + random.NextDouble() * 3, random.NextDouble() * Size);
            var velocity = new Int3(random.Next(-25_000, 25_000), random.Next(-5000, 12_000), random.Next(-25_000, 25_000));
            var before = FlightTests.Bytes(sim.World);
            var path = sim.Flights.Preview(type, from, velocity);
            Assert.Equal(before, FlightTests.Bytes(sim.World));
            var flight = sim.Flights.Launch(type, from, velocity);
            Assert.Equal(path == null, flight == null);
            if (flight == null) continue;
            FlightNews? last = null;
            var hit = new List<Agent>();
            void Hear(FlightNews news)
            {
                if (news.Kind == FlightNewsKind.HitAgent) hit.Add(news.Agent!);
                if (news.Kind is FlightNewsKind.Landed or FlightNewsKind.Stuck or FlightNewsKind.Broke or FlightNewsKind.Lost) last = news;
            }
            sim.Flights.Happened += Hear;
            int at = 0;
            while (sim.Flights.Count > 0)
            {
                Assert.Equal(path!.Points[at], flight.Position);
                sim.Step();
                at++;
            }
            sim.Flights.Happened -= Hear;
            Assert.Equal((path!.End, path.Cell, path.Points[^1]), (last!.Value.Kind, last.Value.Cell, last.Value.Point));
            Assert.Equal(path.Points.Count - 1, at);
            Assert.Equal(path.Agents, hit);
            ends[path.End] = ends.GetValueOrDefault(path.End) + 1;
            flown++;
            if (sim.Entities.Count > 25) foreach (var e in sim.Entities.All.ToArray()) sim.Entities.Remove(e);
        }
        output.WriteLine($"{flown} flights: {string.Join(", ", ends)}");
        Assert.True(flown > 80 && ends.Count >= 3);
    }

    [Theory]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    public void Saved_and_loaded_over_and_over_it_comes_out_the_same(int seed)
    {
        var (whole, broken) = (Play(seed, every: 0), Play(seed, every: 7));
        Assert.Equal(whole.Told, broken.Told);
        Assert.Equal(whole.End, broken.End);
        output.WriteLine($"{whole.Told.Count} told");
        Assert.True(whole.Told.Count > 100);
    }

    private static (List<string> Told, byte[] End) Play(int seed, int every)
    {
        var told = new List<string>();
        var sim = New(seed);
        FlightTests.Watch(sim, told);
        for (int tick = 0; tick < 1200; tick++)
        {
            if (tick % 9 == 0) Launch(sim, seed);
            sim.Step();
            if (every == 0 || tick % every != 0) continue;
            var bytes = FlightTests.Bytes(sim.World);
            var world = Empty();
            sim = new Simulation(world);
            if (tick % 2 == 0) FlightTests.Watch(sim, told);
            WorldSerializer.LoadInto(world, new MemoryStream(bytes));
            if (tick % 2 != 0) FlightTests.Watch(sim, told); // as with a game that has not touched it before the load
            Assert.Equal(bytes, FlightTests.Bytes(world));
        }
        return (told, FlightTests.Bytes(sim.World));
    }

    [Theory]
    [InlineData(21)]
    [InlineData(22)]
    public void A_file_saved_by_a_handler_tells_the_rest_first_and_goes_on_the_same(int seed)
    {
        // Each time something is told, the game saves. From every tenth of these files on it goes as it went.
        var sim = New(seed);
        var files = new List<(byte[] File, int Told, long Tick)>();
        var told = new List<string>();
        FlightTests.Watch(sim, told);
        int heard = 0;
        sim.Flights.Happened += _ => { if (++heard % 10 == 0) files.Add((FlightTests.Bytes(sim.World), told.Count, sim.Tick)); };
        void Play(Simulation s) { while (s.Tick < 400) { if (s.Tick % 5 == 0) Launch(s, seed); s.Step(); } }
        Play(sim);
        var end = FlightTests.Bytes(sim.World);
        Assert.True(files.Count > 8);
        foreach (var (file, before, tick) in files)
        {
            var world = Empty();
            var again = new Simulation(world);
            var rest = new List<string>();
            FlightTests.Watch(again, rest);
            WorldSerializer.LoadInto(world, new MemoryStream(file));
            // What was left to be told of that step comes first. (A step of the world in the same tick is still ahead of the
            // handler, and not owed by the file: that holds for every handler of the agents' part of a step.)
            Play(again);
            Assert.Equal(told.Skip(before), rest);
            if (tick % Simulation.MaterialInterval != 0) Assert.Equal(end, FlightTests.Bytes(world));
        }
    }

    [Fact]
    public void A_damaged_file_is_refused_and_changes_nothing()
    {
        var sim = New(5);
        for (int i = 0; i < 40; i++)
        {
            Launch(sim, 5);
            sim.Step();
        }
        Assert.True(sim.Flights.Count > 2);
        var good = sim.World.CollectState().Single(b => b.Key == FlightSim.StateKey).Bytes;
        FlightSim.Check(new BinaryReader(new MemoryStream(good)));
        var random = new Random(3);
        int refused = 0;
        for (int i = 0; i < 2000; i++)
        {
            var bad = (byte[])good.Clone();
            bad[random.Next(bad.Length)] ^= (byte)(1 << random.Next(8));
            if (i % 5 == 0) bad = bad[..random.Next(bad.Length)];
            try { FlightSim.Check(new BinaryReader(new MemoryStream(bad))); }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException or FormatException) { refused++; }
        }
        Assert.True(refused > 500);
    }
}
