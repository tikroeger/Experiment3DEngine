using Sim;
using Xunit;
using Xunit.Abstractions;
using static Sim.Tests.MoverTestWorld;

namespace Sim.Tests;

/// <summary>Movers and falling in world files: exact continuation, damaged blocks, saving at every moment, random play.</summary>
public class MoverSaveTests(ITestOutputHelper output)
{
    private const string Movers = "simulation.movers", Falling = "simulation.falling";

    /// <summary>
    /// Everything at once: a lift with people on their way with it, a bus in the snow, a stage going round
    /// with a chest and somebody, a trapdoor, a block that pushes in a corridor.
    /// </summary>
    internal static Simulation Busy(Action<Simulation>? listen = null)
    {
        var w = Floor(40);
        ushort stone = w.Materials.Id("stone"), wood = w.Materials.Id("wood"), snow = w.Materials.Id("snow");
        w.SetSolidBox(new(8, 5, 0), new(20, 5, 14), stone);
        w.SetSolidBox(new(12, 5, 2), new(13, 5, 3), MaterialTable.Air);
        for (int x = 14; x < 20; x++)
        for (int z = 18; z < 24; z++) w.SetFill(new(x, 1, z), snow, (byte)(90 + (x * 7 + z * 13) % 120));
        w.SetSolidBox(new(3, 1, 29), new(12, 3, 29), stone);
        w.SetSolidBox(new(3, 1, 31), new(12, 3, 31), stone);
        w.SetSolidBox(new(12, 1, 30), new(12, 3, 30), stone);
        var sim = new Simulation(w);
        listen?.Invoke(sim);
        AddLift(sim, 6);
        var slabs = from z in Enumerable.Range(0, 2) from x in Enumerable.Range(0, 5) select new MoverCell(new(x, 0, z), stone, CellShape.Slab);
        var front = from z in Enumerable.Range(0, 2) from y in Enumerable.Range(0, 2) from x in new[] { 0, 5 } select new MoverFace(new(x, y, z), Axis.X, stone);
        sim.Movers.Add(new MoverSpec("bus", new MoverBody(slabs, front), new MoverPoint[] { new(new(1, 1, 20), "depot"), new(new(26, 1, 20), "end", 100) })
        { Schedule = MoverSchedule.BackAndForth, Speed = 5000, Acceleration = 2000, ShoveReach = 3, OnAgent = MoverRule.Push });
        sim.Movers.Add(new MoverSpec("stage", MoverBody.Platform(3, 3, wood),
            new MoverPoint[] { new(new(24, 1, 2), "a", 30), new(new(24, 4, 2)), new(new(31, 4, 2), "b", 30), new(new(31, 1, 2)) }) { Schedule = MoverSchedule.Loop, Speed = 2700 });
        sim.Movers.Add(new MoverSpec("trap", MoverBody.Platform(2, 2, wood),
            new MoverPoint[] { new(new(12, 6, 2), "shut"), new(new(14, 6, 2), "open") }) { Carries = false, Speed = 6000 });
        sim.Movers.Add(new MoverSpec("block", MoverBody.Block(new(1, 2, 1), stone),
            new MoverPoint[] { new(new(2, 1, 30), "out", 20), new(new(11, 1, 30), "in", 20) }) { Schedule = MoverSchedule.BackAndForth, OnAgent = MoverRule.PushOrCrush, OnEntity = MoverRule.Push, Speed = 2300 });
        sim.Spawn("a", new(1, 1, 5));
        sim.Spawn("b", new(24, 1, 2));
        sim.Spawn("c", new(12, 6, 2));
        sim.Spawn("d", new(9, 1, 30));
        sim.Spawn("e", new(3, 1, 20));
        w.Entities.Spawn("chest", new(26, 1, 4));
        w.Entities.Spawn("crate", new(13, 6, 3));
        w.Entities.Spawn("crate", new(6, 1, 30));
        return sim;
    }

    internal static void Script(Simulation sim)
    {
        switch (sim.Tick)
        {
            case 10: sim.OrderMove(sim.Agents[0], new(10, 6, 8)); break;
            case 90: sim.Movers.Command("trap", "goto", "open"); break;
            case 700: sim.OrderMove(sim.Agents[2], new(15, 6, 9)); break;
            case 720: sim.OrderMove(sim.Agents[0], new(2, 1, 9)); break;
            case 800: sim.Movers.Command("trap", "goto", "shut"); break;
            case 805: sim.Movers.Command("bus", "stop"); break;
            case 860: sim.Movers.Command("bus", "reverse"); break;
        }
    }

    private static void Play(Simulation sim, long until) { while (sim.Tick < until) { Script(sim); sim.Step(); } }

    [Fact]
    public void ASaveAtAnyTickGoesOnExactly()
    {
        const int end = 1500;
        var sim = Busy();
        var saves = new List<(long, byte[])>();
        while (sim.Tick < end)
        {
            if (sim.Tick % 23 == 0) saves.Add((sim.Tick, Save(sim)));
            Script(sim);
            sim.Step();
        }
        byte[] expected = Save(sim);
        Parallel.ForEach(saves, new ParallelOptions { MaxDegreeOfParallelism = 4 }, s =>
        {
            var again = Load(s.Item2);
            Assert.Equal(s.Item2, Save(again));
            Play(again, end);
            Assert.True(expected.AsSpan().SequenceEqual(Save(again)), $"the save of tick {s.Item1} went another way");
        });
    }

    [Fact]
    public void AWorldWithoutMoversSaysNothingAboutThem()
    {
        var sim = new Simulation(Floor());
        sim.Spawn("a", new(1, 1, 1));
        byte[] before = Save(sim);
        Assert.DoesNotContain(sim.World.CollectState(), b => b.Key is Movers or Falling);
        _ = sim.Movers;
        _ = sim.Falls;
        Assert.Equal(before, Save(sim));
        AddLift(sim, 6);
        Assert.Contains(sim.World.CollectState(), b => b.Key == Movers);
        Assert.Contains(sim.World.CollectState(), b => b.Key == Falling);
    }

    [Fact]
    public void AFileWithoutTheBlockLeavesNoMovers()
    {
        var sim = Busy();
        Play(sim, 200);
        Assert.NotNull(sim.World.Claims);
        var mover = sim.Movers.Find("bus")!;
        WorldSerializer.LoadInto(sim.World, new MemoryStream(Save(new Simulation(Floor()))));
        Assert.Equal(0, sim.Movers.Count);
        Assert.False(mover.Alive);
        Assert.False(sim.Movers.GoTo(mover, "end"));
        Assert.Null(sim.World.Claims);
        Assert.Null(sim.World.Blockers);
        Assert.False(sim.Falls.Enabled);
        Run(sim, 50);
        Assert.NotNull(sim.Movers.Add(new MoverSpec("bus", MoverBody.Platform(1, 1, sim.World.Materials.Id("wood")), new MoverPoint[] { new(new(1, 1, 1), "a"), new(new(2, 1, 1), "b") })));
    }

    private static byte[] WithBlock(World donor, string key, byte[] bytes) =>
        OldFormats.Write(donor, 5, donor.CollectState().Select(b => b.Key == key ? (b.Key, b.Version, bytes) : b).ToArray());

    /// <summary>
    /// Every byte of the blocks, changed in several ways: the load fails and changes nothing, or
    /// what was loaded can be saved, loaded and played on.
    /// </summary>
    [Theory]
    [InlineData(Movers, 60)]
    [InlineData(Movers, 130)]
    [InlineData(Movers, 400)]
    [InlineData(Falling, 130)]
    public void ADamagedBlockFailsTheLoadOrCanBePlayed(string key, int tick)
    {
        var donor = Busy();
        Play(donor, tick);
        byte[] good = donor.World.CollectState().Single(b => b.Key == key).Bytes;
        var target = new Simulation(Floor());
        AddLift(target, 6);
        target.Movers.GoTo(target.Movers.Find("lift")!, "up");
        Run(target, 100);
        byte[] before = Save(target);
        int refused = 0, taken = 0;
        var errors = new List<string>();
        var random = new Random(5);
        for (int i = 0; i < good.Length; i++)
            foreach (byte value in new[] { (byte)(good[i] ^ 1), (byte)(good[i] ^ 0x80), (byte)255, (byte)random.Next(256) })
            {
                if (value == good[i]) continue;
                // The body's cells are long and all alike.
                if (random.Next(3) != 0) continue;
                var bytes = (byte[])good.Clone();
                bytes[i] = value;
                byte[] file = WithBlock(donor.World, key, bytes);
                bool fails = false;
                var sim = refused == 0 || random.Next(50) == 0 ? target : new Simulation(Floor(1));
                try { WorldSerializer.LoadInto(sim.World, new MemoryStream(file)); }
                catch (InvalidDataException) { fails = true; }
                catch (Exception ex) { errors.Add($"byte {i} = {value}: load threw {ex.GetType().Name} {ex.Message} {ex.InnerException}"); continue; }
                if (fails)
                {
                    refused++;
                    if (sim == target) Assert.Equal(before, Save(sim));
                    continue;
                }
                taken++;
                if (sim == target)
                {
                    target = new Simulation(Floor(1));
                    WorldSerializer.LoadInto(target.World, new MemoryStream(before));
                }
                try
                {
                    byte[] saved = Save(sim);
                    var again = Load(saved);
                    Run(sim, 40);
                    Run(again, 40);
                    if (!Save(sim).AsSpan().SequenceEqual(Save(again))) errors.Add($"byte {i} = {value}: went another way after loading");
                    Load(Save(sim));
                }
                catch (Exception ex) { errors.Add($"byte {i} = {value}: {ex}"); }
            }
        output.WriteLine($"{key} at {tick}: {good.Length} bytes, {refused} refused, {taken} played");
        Assert.True(errors.Count == 0, $"{errors.Count} bad\n" + string.Join("\n", errors.Take(5)));
        Assert.True(refused > 0);
        for (int cut = 0; cut < good.Length; cut += 7)
            Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(new Simulation(Floor(1)).World, new MemoryStream(WithBlock(donor.World, key, good[..cut]))));
        Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(new Simulation(Floor(1)).World, new MemoryStream(WithBlock(donor.World, key, good.Append((byte)0).ToArray()))));
    }

    /// <summary>Whatever is told, at that moment the world can be saved, and the file loads and plays on.</summary>
    [Fact]
    public void AnyHandlerMaySave()
    {
        var kinds = new SortedDictionary<string, int>();
        Simulation? sim = null;
        void Check(string kind)
        {
            int n = kinds[kind] = kinds.GetValueOrDefault(kind) + 1;
            if (n > 25 && n % 97 != 0) return;
            byte[] file = Save(sim!);
            var again = Load(file);
            Assert.Equal(file, Save(again));
            Run(again, 30);
        }
        sim = Busy(s =>
        {
            s.Movers.Happened += e => Check(e.Kind.ToString());
            s.Falls.Started += _ => Check("fall");
            s.Falls.Landed += _ => Check("landed");
            s.Falls.Struck += (_, _) => Check("struck");
            s.World.Changed += _ => { if (s.Tick > 0) Check("changed"); };
            s.World.Entities.BlockingChanged += _ => { if (s.Tick > 0) Check("blocking"); };
            s.World.Entities.Moved += _ => { if (s.Tick > 0) Check("moved"); };
        });
        Play(sim, 1000);
        output.WriteLine(string.Join(", ", kinds.Select(k => $"{k.Key} {k.Value}")));
        foreach (string k in new[] { "Departed", "Arrived", "RiderOn", "RiderOff", "fall", "landed", "changed", "blocking", "moved" }) Assert.True(kinds.ContainsKey(k), k);
    }

    // ---- random play ----

    private static readonly string[] Names = { "lift", "bus", "stage", "trap", "block" };
    private static readonly string[] Stops = { "down", "up", "depot", "end", "a", "b", "shut", "open", "out", "in" };

    private static void Act(Simulation sim, Random r)
    {
        var agent = sim.Agents[r.Next(sim.Agents.Count)];
        var m = sim.Movers.Find(Names[r.Next(Names.Length)]);
        var cell = new Int3(r.Next(1, 36), r.Next(3) == 0 ? 6 : 1, r.Next(1, 34));
        var w = sim.World;
        switch (r.Next(16))
        {
            case 0: case 1: case 2: case 3: sim.OrderMove(agent, cell, 4000); break;
            case 4: case 5: case 6: if (m != null) sim.Movers.GoTo(m, Stops[r.Next(Stops.Length)]); break;
            case 7: if (m != null) sim.Movers.Stop(m); break;
            case 8: if (m != null) sim.Movers.Start(m); break;
            case 9: if (m != null) sim.Movers.Reverse(m); break;
            case 10: if (m != null) sim.Movers.SetSpeed(m, r.Next(1, 20001)); break;
            case 11: if (Free(sim, cell)) w.Entities.Spawn("crate", cell); break;
            case 12: if (Free(sim, cell)) sim.Teleport(agent, cell); break;
            case 13: // digs out or builds something where nobody is
                if (Free(sim, cell)) w.SetSolid(cell, r.Next(2) == 0 ? w.Materials.Id("stone") : MaterialTable.Air);
                else if (r.Next(4) == 0 && w.Entities.At(cell).Count == 0) w.SetSolid(cell + Int3.Down, MaterialTable.Air);
                break;
            case 14: sim.Stop(agent); break;
            default:
                if (m != null && r.Next(8) == 0) sim.Movers.Remove(m, r.Next(2) == 0);
                else foreach (var e in w.Entities.At(cell).ToArray()) w.Entities.Remove(e);
                break;
        }
    }

    private static bool Free(Simulation sim, Int3 c)
    {
        var w = sim.World;
        if (w.IsFullSolid(c) || w.IsFullSolid(c + Int3.Up) || w.GetFill(c).Amt > 0 || w.GetSolid(c) != 0) return false;
        for (int dy = -1; dy <= 2; dy++)
            if (w.ClaimedByMover(c with { Y = c.Y + dy }) || w.Entities.At(c with { Y = c.Y + dy }).Count > 0) return false;
        foreach (var a in sim.Agents)
            if (Math.Abs(a.Cell.X - c.X) <= 1 && Math.Abs(a.Cell.Z - c.Z) <= 1 && Math.Abs(a.Cell.Y - c.Y) <= 2) return false;
        return true;
    }

    /// <summary>Nobody is inside anything solid, on the grid or on the way.</summary>
    private static void AssertNobodyInside(Simulation sim)
    {
        var w = sim.World;
        foreach (var a in sim.Agents)
        {
            Assert.False(w.IsFullSolid(a.Cell), $"{a.Name} at {a.Cell} is in a block at tick {sim.Tick}");
            Assert.False(w.IsFullSolid(a.Cell + Int3.Up), $"{a.Name}'s head at {a.Cell} is in a block at tick {sim.Tick}");
            foreach (var m in sim.Movers.All)
            {
                if (m.InGrid) continue;
                for (int i = 0; i < m.Body.Cells.Count; i++)
                {
                    var c = m.Body.Cells[i];
                    if (m.CellBroken(i)) continue;
                    double x = m.X + c.Offset.X, y = m.Y + c.Offset.Y, z = m.Z + c.Offset.Z, high = c.Shape == CellShape.Slab ? 0.5 : 1;
                    const double r = 0.2, e = 1e-6;
                    bool inside = a.X + r > x + e && a.X - r < x + 1 - e && a.Z + r > z + e && a.Z - r < z + 1 - e && a.Y + 1.8 > y + e && a.Y < y + high - e;
                    Assert.False(inside, $"{a.Name} at {a.X:0.00} {a.Y:0.00} {a.Z:0.00} is in {m.Name} at {m.X:0.00} {m.Y:0.00} {m.Z:0.00}, tick {sim.Tick}");
                }
            }
        }
        foreach (var e in w.Entities.All)
            if (e.Placement == EntityPlacement.Cells)
                foreach (var c in w.Entities.CellsOf(e)) Assert.False(w.IsFullSolid(c), $"{e} is in a block at tick {sim.Tick}");
    }

    private static void Interfere(Simulation sim, int seed)
    {
        void Maybe(int what)
        {
            var r = new Random(HashCode(seed, sim.Tick, what));
            if (r.Next(6) == 0) Act(sim, r);
        }
        sim.Movers.Happened += e => Maybe((int)e.Kind * 100 + e.Mover.Id);
        sim.Falls.Started += f => Maybe(1);
        sim.Falls.Landed += f => Maybe(2);
        sim.Falls.Struck += (f, a) => Maybe(3);
    }

    private static int HashCode(int a, long b, int c) => unchecked((int)((a * 73856093L) ^ (b * 19349663L) ^ (c * 83492791L)));

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(5, true)]
    [InlineData(6, true)]
    public void RandomPlayHoldsTogetherAndReplays(int seed, bool interfere) => RandomPlay(seed, interfere, 1500);

    /// <summary>More of the same, for as many seeds as MOVER_SEEDS says ("100-160").</summary>
    [Fact]
    public void ManySeeds()
    {
        if (Environment.GetEnvironmentVariable("MOVER_SEEDS") is not { Length: > 0 } range) return;
        var ends = range.Split('-').Select(int.Parse).ToArray();
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(ends[0], ends[1] + 1, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            try { RandomPlay(seed, seed % 3 != 0, 1500); }
            catch (Exception ex) { failures.Add($"seed {seed}: {ex}"); }
        });
        Assert.True(failures.IsEmpty, $"{failures.Count} failed\n" + string.Join("\n\n", failures.OrderBy(f => f).Take(6)));
    }

    private void RandomPlay(int seed, bool interfere, int end)
    {
        void Turn(Simulation s)
        {
            var r = new Random(HashCode(seed, s.Tick, 0));
            if (r.Next(12) == 0) Act(s, r);
            s.Step();
        }
        var sim = Busy(interfere ? s => Interfere(s, seed) : null);
        var saves = new List<(long, byte[])>();
        var seen = new SortedDictionary<string, int>();
        void Count(string what) => seen[what] = seen.GetValueOrDefault(what) + 1;
        sim.Movers.Happened += e => Count(e.Kind == MoverEventKind.Blocked ? "Blocked by " + e.Block!.Value.Kind : e.Kind.ToString());
        sim.Falls.Landed += f => Count(f.Agent != null ? "agent landed" : "entity landed");
        sim.Falls.Struck += (_, _) => Count("struck");
        while (sim.Tick < end)
        {
            foreach (var a in sim.Agents) if (sim.Movers.TripOf(a) is { } t) Count("trip " + t.Stage);
            byte[] file = Save(sim);
            if (sim.Tick % 60 == seed % 60) saves.Add((sim.Tick, file));
            else if (sim.Tick % 3 == 0) Load(file);
            int fill = TotalFill(sim);
            Turn(sim);
            Assert.Equal(fill, TotalFill(sim));
            AssertNobodyInside(sim);
        }
        output.WriteLine($"seed {seed}: " + string.Join(", ", seen.Select(k => $"{k.Key} {k.Value}")) + $"; {sim.Movers.Count} movers left");
        byte[] expected = Save(sim);
        foreach (var (tick, file) in saves)
        {
            var again = new Simulation(Floor(1));
            WorldSerializer.LoadInto(again.World, new MemoryStream(file));
            if (interfere) Interfere(again, seed);
            Assert.True(file.AsSpan().SequenceEqual(Save(again)), $"seed {seed}: the save of tick {tick} is not what was loaded");
            while (again.Tick < end) Turn(again);
            Assert.True(expected.AsSpan().SequenceEqual(Save(again)), $"seed {seed}: the save of tick {tick} went another way");
        }
    }
}
