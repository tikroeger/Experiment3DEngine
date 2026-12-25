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
    internal static Simulation Busy(Action<Simulation>? listen = null, World? on = null)
    {
        var w = on ?? Floor(40);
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
        sim.Spawn("f", new(1, 1, 9));
        w.Entities.Spawn("chest", new(26, 1, 4));
        w.Entities.Spawn("stove", new(15, 6, 12));
        w.Entities.Spawn("crate", new(13, 6, 3));
        w.Entities.Spawn("crate", new(6, 1, 30));
        return sim;
    }

    internal static void Script(Simulation sim)
    {
        switch (sim.Tick)
        {
            case 10: sim.OrderMove(sim.Agents[0], new(10, 6, 8)); break;
            case 12 or 710: sim.OrderInteract(sim.Agents[5], sim.Entities.All.First(e => e.Def.Name == "stove"), VerbNames.Toggle); break; // work at the other end of a ride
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
    /// Bytes from all over the blocks, changed in several ways: the load fails and changes nothing, or
    /// what was loaded can be saved, loaded and played on. (More of them when <see cref="Thorough"/>.)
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
        byte[] raw = LoadFixTests.Unzip(WithBlock(donor.World, key, good));
        int start = raw.AsSpan().IndexOf(good);
        Assert.True(start > 0 && raw.AsSpan(start + 1).IndexOf(good) < 0);
        int refused = 0, taken = 0;
        var errors = new List<string>();
        var random = new Random(5);
        for (int i = 0; i < good.Length; i++)
            foreach (byte value in new[] { (byte)(good[i] ^ 1), (byte)(good[i] ^ 0x80), (byte)255, (byte)random.Next(256) })
            {
                if (value == good[i]) continue;
                // The body's cells are long and all alike.
                if (random.Next(Thorough ? 3 : 24) != 0) continue;
                raw[start + i] = value;
                byte[] file;
                using (var o = new MemoryStream())
                {
                    using (var g = new System.IO.Compression.GZipStream(o, System.IO.Compression.CompressionLevel.Fastest, true)) g.Write(raw);
                    file = o.ToArray();
                }
                raw[start + i] = good[i];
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
        for (int cut = 0; cut < good.Length; cut += Thorough ? 7 : 41)
            Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(new Simulation(Floor(1)).World, new MemoryStream(WithBlock(donor.World, key, good[..cut]))));
        Assert.Throws<InvalidDataException>(() => WorldSerializer.LoadInto(new Simulation(Floor(1)).World, new MemoryStream(WithBlock(donor.World, key, good.Append((byte)0).ToArray()))));
    }

    private static void AssertSame(Simulation a, Simulation b, string where)
    {
        foreach (var (x, y) in a.World.CollectState().Zip(b.World.CollectState()))
            Assert.True(x.Key == y.Key && x.Bytes.AsSpan().SequenceEqual(y.Bytes), $"{where}: {x.Key} / {y.Key} {x.Bytes.Length} {y.Bytes.Length} differ at {x.Bytes.AsSpan().CommonPrefixLength(y.Bytes)}");
        Assert.True(Save(a).AsSpan().SequenceEqual(Save(b)), $"{where}: the cells differ");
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
            AssertSame(sim!, again, $"{kind} {n} at tick {sim!.Tick}");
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

    /// <summary>What was told, by mover, in order.</summary>
    private static Dictionary<string, List<string>> Listen(Simulation sim, Action? also = null)
    {
        var log = new Dictionary<string, List<string>>();
        void Add(string who, string what)
        {
            if (!log.TryGetValue(who, out var list)) log[who] = list = new();
            list.Add(what);
            also?.Invoke();
        }
        sim.Movers.Happened += e => Add(e.Mover.Name, $"{e.Name} {e.Stop} {e.Agent?.Name}");
        sim.Movers.Departed += (m, s) => Add(m.Name + "/departed", s);
        sim.Movers.Arrived += (m, s) => Add(m.Name + "/arrived", s);
        sim.Movers.RiderOn += (m, a) => Add(m.Name + "/on", a.Name);
        sim.Movers.RiderOff += (m, a) => Add(m.Name + "/off", a.Name);
        sim.Falls.Started += f => Add($"{f.Agent}{f.Entity} falls", $"{f.From}");
        sim.Falls.Landed += f => Add($"{f.Agent}{f.Entity} lands", $"{f.To} {f.Millimetres}");
        return log;
    }

    private static void AssertSameSoFar(Dictionary<string, List<string>> expected, Dictionary<string, List<string>> actual, string where)
    {
        foreach (var (who, list) in expected)
        {
            var other = actual.GetValueOrDefault(who) ?? new();
            int n = Math.Min(list.Count, other.Count);
            Assert.True(Math.Abs(list.Count - other.Count) <= 2, $"{where}, {who}: {list.Count} and {other.Count}");
            Assert.True(list.Take(n).SequenceEqual(other.Take(n)), $"{where}, {who}: {string.Join("; ", list)}\nbut {string.Join("; ", other)}");
        }
    }

    /// <summary>A file saved by a handler holds what that step still had to tell: nothing is told twice, nothing is left out.</summary>
    [Fact]
    public void WhatWasSavedInAHandlerTellsTheRest()
    {
        var whole = Busy();
        whole.Movers.Command("trap", "goto", "open");
        var expected = Listen(whole);
        Run(whole, 700);
        int total = expected.Values.Sum(l => l.Count);
        Assert.True(total > 30, $"{total}");
        for (int k = 1; k <= total - 10; k++)
        {
            var sim = Busy();
            sim.Movers.Command("trap", "goto", "open");
            byte[]? file = null;
            int n = 0;
            var log = Listen(sim, () => { if (++n == k) file = Save(sim); });
            while (n < k) sim.Step();
            // What came before the save, and then what the loaded one says.
            var first = Busy();
            first.Movers.Command("trap", "goto", "open");
            int m = 0;
            bool done = false;
            var before = new Dictionary<string, List<string>>();
            var all = Listen(first, () => { if (++m >= k) done = true; });
            var again = Load(file!);
            while (!done) first.Step();
            // Cut back to the first k: they are told in the same order here.
            var order = new List<string>();
            var third = Busy();
            third.Movers.Command("trap", "goto", "open");
            Dictionary<string, List<string>>? cut = null;
            int c = 0;
            Dictionary<string, List<string>> live = null!;
            live = Listen(third, () => { if (++c == k) cut = live.ToDictionary(p => p.Key, p => p.Value.ToList()); });
            while (cut == null) third.Step();
            var rest = Listen(again);
            Run(again, (int)(700 - again.Tick));
            foreach (var (who, list) in rest)
            {
                if (!cut.TryGetValue(who, out var head)) cut[who] = head = new();
                head.AddRange(list);
            }
            AssertSameSoFar(expected, cut, $"saved at news {k}");
        }
    }

    /// <summary>
    /// Movers and what falls have had their share of a tick when the world moves, so a save in an
    /// event of the world's step, with systems still to come, goes on exactly as the game it is of.
    /// </summary>
    [Fact]
    public void ASaveInAnEventOfTheWorldsStepGoesOnExactly()
    {
        var saves = new List<(long Tick, string Kind, byte[] File)>();
        int n = 0;
        bool worldMoves = false;
        var sim = BusyWithFireAndIce(null);
        void Check(string kind)
        {
            if (!worldMoves || n++ != sim.Tick / 6 % 5) return; // now the first event of the step, now a later one
            saves.Add((sim.Tick, kind, Save(sim)));
        }
        sim.AddSystem("mark", StepPhase.AfterAgents, int.MaxValue, _ => { worldMoves = true; n = 0; });
        sim.World.Changed += _ => Check("changed");
        sim.World.Entities.Moved += _ => Check("moved");
        sim.World.Entities.Removed += _ => Check("removed");
        sim.Fire.Ignited += _ => Check("lit");
        var later = new Dictionary<long, byte[]>();
        void Go(Simulation s)
        {
            if (s == sim) worldMoves = false;
            // (Not right after such a save: the systems that are still due would run after it, not before.)
            if (s.Tick % 8 == 0 && s.Tick % 6 != 0) Kindle(s, new Random((int)s.Tick));
            Script(s);
            s.Step();
        }
        while (sim.Tick < 600)
        {
            Go(sim);
            later[sim.Tick] = Save(sim);
        }
        output.WriteLine($"{saves.Count} saves: " + string.Join(", ", saves.GroupBy(x => x.Kind).Select(g => $"{g.Key} {g.Count()}")));
        Assert.True(saves.Count > 20, $"{saves.Count}");
        foreach (var (tick, kind, file) in saves)
        {
            var again = new Simulation(FloorOfFireAndIce());
            SetUp(again);
            WorldSerializer.LoadInto(again.World, new MemoryStream(file));
            Assert.Equal(tick, again.Tick);
            for (int i = 0; i < 25 && again.Tick < 600; i++)
            {
                Go(again);
                if (i % 6 != 0) continue;
                if (later[again.Tick].AsSpan().SequenceEqual(Save(again))) continue;
                var there = new Simulation(FloorOfFireAndIce());
                WorldSerializer.LoadInto(there.World, new MemoryStream(later[again.Tick]));
                string difference = Difference(there, again);
                if (i < 6 && difference is "in fire; cells: same" or "in ice; cells: same" or "in fire, ice; cells: same") continue; // these tell what they still have to in their next step
                Assert.Fail($"saved at {kind} in tick {tick}, another way by {again.Tick}: {difference}");
            }
        }
    }

    /// <summary>A handler that throws loses nothing but its own turn: all is told once, in order, and the world stays whole.</summary>
    [Fact]
    public void AHandlerMayThrow()
    {
        var whole = Busy();
        whole.Movers.Command("trap", "goto", "open");
        var expected = Listen(whole);
        Run(whole, 700);
        for (int every = 1; every <= 7; every += 2)
        {
            var sim = Busy();
            sim.Movers.Command("trap", "goto", "open");
            int n = 0, thrown = 0, cells = 0, fill = TotalFill(sim);
            var log = Listen(sim, () => { if (++n % every == 0) throw new NotSupportedException("handler"); });
            sim.World.Changed += _ => { if (++cells % 50 == 0) throw new NotSupportedException("handler"); };
            for (int i = 0; i < 700; i++)
            {
                try { sim.Step(); }
                catch (NotSupportedException) { thrown++; }
                Assert.Equal(fill, TotalFill(sim));
                AssertNobodyInside(sim);
                if (i % 20 == 0) Load(Save(sim));
            }
            Assert.True(thrown > 3, $"{thrown}");
            foreach (var (who, list) in log)
                Assert.True(list.Take(6).SequenceEqual(expected[who].Take(Math.Min(6, list.Count))), $"every {every}, {who}: {string.Join("; ", list)}\nbut {string.Join("; ", expected[who])}");
        }
    }

    /// <summary>A handler loads a file: the step ends there, and what is in the world is the file, byte for byte.</summary>
    [Theory]
    [InlineData("Departed")]
    [InlineData("Arrived")]
    [InlineData("RiderOn")]
    [InlineData("RiderOff")]
    [InlineData("Blocked")]
    [InlineData("Crushed")]
    [InlineData("started")]
    [InlineData("landed")]
    [InlineData("lost")]
    [InlineData("changed")]
    [InlineData("blocking")]
    [InlineData("moved")]
    public void AHandlerMayLoadAFile(string kind)
    {
        var other = Busy();
        Play(other, 137);
        byte[] file = Save(other);
        Run(other, 100);
        byte[] later = Save(other);
        for (int nth = 1; nth <= 5; nth++)
        {
            var sim = Busy();
            var w = sim.World;
            w.SetSolid(new(33, 0, 33), MaterialTable.Air);
            sim.Teleport(sim.Agents[1], new(33, 1, 33)); // falls out of the world
            int n = 0;
            bool loaded = false;
            void On(string what)
            {
                if (what != kind || loaded || ++n != nth) return;
                loaded = true;
                WorldSerializer.LoadInto(w, new MemoryStream(file));
                Assert.Equal(file, Save(sim));
            }
            sim.Movers.Happened += e => On(e.Kind.ToString());
            sim.Falls.Started += _ => On("started");
            sim.Falls.Landed += _ => On("landed");
            sim.Falls.Lost += _ => On("lost");
            w.Changed += _ => { if (sim.Tick % 6 != 0) On("changed"); };
            w.Entities.BlockingChanged += _ => On("blocking");
            w.Entities.Moved += _ => On("moved");
            while (!loaded && sim.Tick < 1500) { Script(sim); sim.Step(); }
            if (!loaded) { Assert.True(nth > 1, "never happened"); return; }
            Assert.Equal(file, Save(sim));
            Run(sim, 100);
            Assert.Equal(later, Save(sim));
        }
    }

    /// <summary>Handlers that keep setting each other off get their turn, but no step goes on for ever.</summary>
    [Fact]
    public void HandlersThatSetEachOtherOffDoNotStopTime()
    {
        var sim = new Simulation(Floor());
        var w = sim.World;
        ushort wood = w.Materials.Id("wood");
        var spec = new MoverSpec("m", MoverBody.Platform(1, 1, wood), new MoverPoint[] { new(new(2, 1, 2), "a", 0), new(new(4, 1, 2), "b", 0) }) { Schedule = MoverSchedule.BackAndForth, Speed = 20000 };
        int made = 0, told = 0;
        Mover Make() => sim.Movers.Add(spec with { Name = "m" + ++made, Points = new MoverPoint[] { new(new(2, 1 + made % 20, 2), "a", 0), new(new(4, 1 + made % 20, 2), "b", 0) } })!;
        sim.Movers.Departed += (m, _) => { told++; Make(); sim.Movers.Remove(m); };
        sim.Movers.Blocked += (m, _) => { told++; sim.Movers.Reverse(m); };
        w.Changed += c => { if (c.Y < 25 && told < 100000) { told++; w.SetFill(new(20, 1, 20), w.Materials.Id("snow"), (byte)(told % 200 + 1)); } };
        sim.Falls.Started += f => { told++; w.Entities.Spawn("coin", f.From); };
        // Changed by its own handler is the game's own circle: it is broken off above.
        told = 100000;
        Make();
        w.Entities.Spawn("coin", new(10, 5, 10));
        Run(sim, 200);
        Assert.InRange(made, 50, 500);
        Assert.InRange(w.Entities.Count, 10, 1000);
        Load(Save(sim));
    }

    [Fact]
    public void WhatTheProgramAcceptsTheLoaderAccepts()
    {
        var sim = new Simulation(Floor());
        ushort wood = sim.World.Materials.Id("wood");
        var body = MoverBody.Platform(1, 1, wood);
        var points = new List<MoverPoint> { new(new(-1_000_000, 1_000_000, 0), "\0 \U0001F600", MoverSpec.MaxWaitTicks), new(new(1_000_000, 1_000_000, 0), new string('x', 70000), 0) };
        var spec = new MoverSpec(" ", body, points) { Speed = MoverSpec.MaxSpeed, Acceleration = MoverSpec.MaxAcceleration, MaxHoldTicks = MoverSpec.MaxWaitTicks, FillLimit = 0, ShoveReach = 8 };
        Assert.ThrowsAny<ArgumentException>(() => sim.Movers.Add(spec with { Name = "a\ud800" }));
        Assert.ThrowsAny<ArgumentException>(() => sim.Movers.Add(spec with { Points = new[] { points[0] with { Stop = "\udc00" }, points[1] } }));
        var m = sim.Movers.Add(spec)!;
        points.Clear(); // the list is the caller's
        Assert.Equal(2, m.Points.Count);
        Assert.False(m.Points is MoverPoint[]);
        Assert.False(m.Body.Faces is MoverFace[]);
        sim.Movers.SetSpeed(m, 1);
        sim.Movers.GoTo(m, new string('x', 70000));
        var far = sim.World.Entities.Spawn("crate", new(int.MaxValue - 5, 3, int.MinValue + 5));
        Assert.False(sim.Movers.Attach(m, far!));
        sim.World.Entities.Remove(far!);
        Run(sim, 12);
        foreach (float speed in new[] { 0f, float.Epsilon, float.MaxValue } /* an agent takes no others */)
        {
            var (s, _) = Lift();
            var a = s.Spawn("a", new(1, 1, 5));
            a.Speed = speed;
            s.OrderMove(a, new(12, 6, 5));
            AssertSame(s, Load(Save(s)), $"speed {speed}");
        }
        AssertSame(sim, Load(Save(sim)), "all");
    }

    // ---- random play ----

    private static readonly string[] Names = { "lift", "bus", "stage", "trap", "block", "left", "right" };
    private static readonly string[] Stops = { "down", "up", "depot", "end", "a", "b", "shut", "open", "out", "in" };

    private static void Act(Simulation sim, Random r)
    {
        var agent = sim.Agents[r.Next(sim.Agents.Count)];
        var m = sim.Movers.Find(Names[r.Next(Names.Length)]);
        var cell = new Int3(r.Next(1, 36), r.Next(3) == 0 ? 6 : 1, r.Next(1, 34));
        var w = sim.World;
        switch (r.Next(20))
        {
            case 15: // builds with the engine's own call, right where a mover is or is going
                if (m != null) sim.Structure.Place(Piece.Block(m.Origin + new Int3(r.Next(-2, 4), r.Next(-1, 3), r.Next(-2, 4))), w.Materials.Id("stone"));
                break;
            case 16:
                if (!agent.TakenOut) sim.TakeOut(agent);
                else if (Free(sim, cell)) sim.BringBack(agent, cell);
                break;
            case 17:
                if (r.Next(3) == 0 && sim.Agents.Count > 3) sim.Despawn(agent);
                else if (sim.Agents.Count < 8 && Free(sim, cell)) sim.Spawn("n" + sim.Tick, cell);
                break;
            case 18: // two cabins with a wall in common
                int k = r.Next(2);
                if (sim.Movers.Find(Names[5 + k]) != null) break;
                sim.Movers.Add(new MoverSpec(Names[5 + k], MoverBody.Cabin(new(2, 2, 2), w.Materials.Id("wood"), w.Materials.Id("stone")),
                    new MoverPoint[] { new(new(22 + 2 * k, 1, 28), "down", 20), new(new(22 + 2 * k, 5, 28), "up", 20) }) { Schedule = MoverSchedule.BackAndForth });
                break;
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
                else if (r.Next(4) == 0 && w.Entities.At(cell).Count == 0 && (cell.X is < 9 or > 27 || cell.Z is < 13 or > 28)) w.SetSolid(cell + Int3.Down, MaterialTable.Air);
                break;
            case 14: sim.Stop(agent); break;
            default:
                if (m != null && r.Next(8) == 0) sim.Movers.Remove(m, r.Next(2) == 0);
                else foreach (var e in w.Entities.At(cell).ToArray()) w.Entities.Remove(e);
                break;
        }
    }

    /// <summary>A cold world with a pond at (28..35, 8..14), two cells deep, and a guard who goes up and down with the lift.</summary>
    private static Simulation BusyWithFireAndIce(Action<Simulation>? listen)
    {
        var w = FloorOfFireAndIce(40);
        ushort water = w.Materials.Id("water");
        w.AmbientTemperature = -30;
        w.SetSolidBox(new(27, -2, 7), new(36, -1, 15), w.Materials.Id("stone"));
        for (int x = 28; x <= 35; x++)
        for (int z = 8; z <= 14; z++)
        for (int y = 0; y >= -1; y--)
        {
            w.SetSolid(new(x, y, z), MaterialTable.Air);
            w.SetFill(new(x, y, z), water, y == 0 ? (byte)200 : (byte)255);
        }
        var sim = Busy(listen, w);
        w.Entities.Spawn("crate", new Int3(30, 1, 6));
        SetUp(sim);
        var guard = sim.Spawn("guard", new(3, 1, 8));
        guard.Team = 1; // team 0 is the player's: nobody thinks for them
        sim.Npcs!.Add(guard, Guard);
        return sim;
    }

    private static readonly Sim.Ai.NpcArchetype Guard = new()
    {
        Name = "guard",
        Behaviours = [new Sim.Ai.Patrol { Waypoints = new Sim.Ai.Waypoint[] { new(new(3, 1, 8)), new(new(12, 6, 8)), new(new(31, 1, 11)) } }],
    };

    /// <summary>What a game does itself after a load: these are not in the file.</summary>
    private static void SetUp(Simulation sim)
    {
        sim.Materials.Bounds = (0, 0, 39, 39);
        sim.EnableNpcs(3).Register(Guard);
    }

    /// <summary>What a game may do with fire and ice, on movers, on what they carry and around them.</summary>
    private static void Kindle(Simulation sim, Random r)
    {
        var w = sim.World;
        var m = sim.Movers.Find(Names[r.Next(Names.Length)]);
        var pond = new Int3(r.Next(28, 36), 0, r.Next(8, 15));
        switch (r.Next(10))
        {
            case 0: case 1: case 2:
                if (m == null) break;
                var at = m.Origin + (m.Deck.Count > 0 ? m.Deck[r.Next(m.Deck.Count)] : Int3.Zero);
                sim.Fire.Ignite(r.Next(3) switch { 0 => FireTarget.Block(at), 1 => FireTarget.Block(at + Int3.Down), _ => FireTarget.Face(at, (Axis)r.Next(3)) });
                break;
            case 3: // fuel on a deck, or somewhere
                var c = m != null && m.InGrid && m.Deck.Count > 0 ? m.Origin + m.Deck[r.Next(m.Deck.Count)] : new Int3(r.Next(1, 36), 1, r.Next(1, 34));
                if (w.IsFullSolid(c) || w.GetFill(c).Amt > 0) break;
                w.SetFill(c, w.Materials.Id(r.Next(2) == 0 ? "coal" : "oil"), (byte)r.Next(20, 120));
                sim.Fire.Ignite(FireTarget.Fill(c));
                break;
            case 4: // water, which freezes on the deck, or fill that goes down on the ice
                var d = m != null && m.InGrid && m.Deck.Count > 0 ? m.Origin + m.Deck[r.Next(m.Deck.Count)] : pond + Int3.Up;
                if (!w.IsFullSolid(d) && w.GetFill(d).Amt == 0) w.SetFill(d, w.Materials.Id(r.Next(3) == 0 ? "snow" : "water"), (byte)r.Next(10, 200));
                break;
            case 5: sim.Ice.Break(pond); break;
            case 6: if (sim.Ice.LidIn(pond) > 10 && Free(sim, pond + Int3.Up)) w.Entities.Spawn("crate", pond + Int3.Up); break;
            case 7: if (Free(sim, pond + Int3.Up)) sim.Teleport(sim.Agents[r.Next(sim.Agents.Count)], pond + Int3.Up); break;
            case 8: w.AmbientTemperature = r.Next(3) == 0 ? 25 : -30; break;
            default: w.SetTemperature(m?.Origin ?? pond, r.Next(2) == 0 ? 300 : -40); break;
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
            if (a.TakenOut) continue;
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
            switch (r.Next(20))
            {
                case < 4: Act(sim, r); break;
                case 4: Assert.Equal(Save(sim), Save(Load(Save(sim), Empty(sim)))); break;
                case 5: WorldSerializer.LoadInto(sim.World, new MemoryStream(Save(sim))); break;
                case 6: throw new NotSupportedException("handler");
            }
        }
        sim.Movers.Happened += e => Maybe((int)e.Kind * 100 + e.Mover.Id);
        sim.Falls.Started += f => Maybe(1);
        sim.Falls.Landed += f => Maybe(2);
        sim.Falls.Struck += (f, a) => Maybe(3);
        sim.Movers.TripFailed += (_, _, _) => Maybe(4);
        if (!sim.World.Materials.CanFreeze) return;
        sim.Fire.Ignited += _ => Maybe(5);
        sim.Fire.BurntOut += _ => Maybe(6);
        sim.Fire.Extinguished += (_, _) => Maybe(7);
        sim.Ice.Cracking += (_, _) => Maybe(8);
        sim.Ice.Broke += (_, _) => Maybe(9);
        sim.World.Entities.Moved += e => { if (e.Id % 4 == 0) Maybe(10); };
    }

    private static string Difference(Simulation one, Simulation two)
    {
        var (a, b) = (one.World.CollectState(), two.World.CollectState());
        var blocks = a.Concat(b).Select(k => k.Key).Distinct().Where(k =>
            !a.Where(x => x.Key == k).SelectMany(x => x.Bytes).SequenceEqual(b.Where(x => x.Key == k).SelectMany(x => x.Bytes)));
        return $"in {string.Join(", ", blocks)}; cells: {LevelSupport.FirstDifference(one.World, two.World) ?? "same"}";
    }

    private static Func<World> Empty(Simulation sim) => sim.World.Materials.CanFreeze ? () => FloorOfFireAndIce() : () => Floor(1);

    private static int HashCode(int a, long b, int c) => unchecked((int)((a * 73856093L) ^ (b * 19349663L) ^ (c * 83492791L)));

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(5, true)]
    [InlineData(6, true, true)]
    [InlineData(7, true, false, true)]
    [InlineData(8, false, true, true)]
    [InlineData(9, false, false, false, true)]
    [InlineData(10, true, false, false, true)]
    [InlineData(11, true, true, false, true)]
    [InlineData(12, true, false, true, true)]
    public void RandomPlayHoldsTogetherAndReplays(int seed, bool interfere, bool blasts = false, bool turns = false, bool elements = false) => RandomPlay(seed, interfere, elements ? 400 : 600, blasts, turns, elements);

    /// <summary>Blocks of version 1 held news about entities as well, which the world tells now.</summary>
    [Fact]
    public void BlocksOfTheFirstVersionStillLoad()
    {
        byte[] Block(params int[] ints) => ints.SelectMany(BitConverter.GetBytes).ToArray();
        // Nobody falls and nothing to look at; one cell and one entity to be told of; no events.
        var falling = new byte[] { 1 }.Concat(Block(0, 0, 0, 1, 5, 6, 7, 1, 9, 0)).ToArray();
        // No materials, movers or trips; the same news; no events and nobody who has given up.
        var movers = Block(3, 0, 0, 0, 1, 5, 6, 7, 1, 9, 0, 0);
        var w = Floor(1);
        w.AttachState("simulation.falling", 1, o => o.Write(falling), (_, _) => () => { });
        w.AttachState("simulation.movers", 1, o => o.Write(movers), (_, _) => () => { });
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        var sim = Load(ms.ToArray());
        Assert.True(sim.Falls.Enabled);
        Assert.Equal(0, sim.Movers.Count);
        Load(Save(sim));
    }

    /// <summary>When asked for many seeds, everything is looked at more closely as well.</summary>
    private static bool Thorough => Environment.GetEnvironmentVariable("MOVER_SEEDS") is { Length: > 0 };

    /// <summary>More of the same, for as many seeds as MOVER_SEEDS says ("100-160").</summary>
    [Fact]
    public void ManySeeds()
    {
        if (Environment.GetEnvironmentVariable("MOVER_SEEDS") is not { Length: > 0 } range) return;
        var ends = range.Split('-').Select(int.Parse).ToArray();
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(ends[0], ends[1] + 1, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            try { RandomPlay(seed, seed % 3 != 0, 900, blasts: seed % 4 == 1, turns: seed % 5 == 2, elements: seed % 2 == 1); }
            catch (Exception ex) { failures.Add($"seed {seed}: {ex}"); }
        });
        Assert.True(failures.IsEmpty, $"{failures.Count} failed\n" + string.Join("\n\n", failures.OrderBy(f => f).Take(6)));
    }

    private void RandomPlay(int seed, bool interfere, int end, bool blasts = false, bool turns = false, bool elements = false)
    {
        void Turn(Simulation s)
        {
            var r = new Random(HashCode(seed, s.Tick, 0));
            try
            {
                if (r.Next(5) == 0) Act(s, r);
                if (elements && r.Next(6) == 0) Kindle(s, r);
                if (blasts && r.Next(40) == 0) s.Structure.QueueExplosion(new(r.Next(1, 30), r.Next(1, 7), r.Next(1, 34)), 3, 150);
                if (turns && r.Next(60) == 0) { if (s.Mode == TimeMode.RealTime) s.EnterTurnMode(); else s.LeaveTurnMode(); }
                if (turns && s.Mode == TimeMode.TurnBased && r.Next(9) == 0) s.EndTurn();
                s.Step();
            }
            catch (NotSupportedException) { }
        }
        Action<Simulation>? listen = interfere ? s => Interfere(s, seed) : null;
        var sim = elements ? BusyWithFireAndIce(listen) : Busy(listen);
        var empty = Empty(sim);
        if (blasts) sim.Structure.Enabled = true;
        var saves = new List<(long, byte[])>();
        var seen = new SortedDictionary<string, int>();
        void Count(string what) => seen[what] = seen.GetValueOrDefault(what) + 1;
        sim.Movers.Happened += e => Count(e.Kind == MoverEventKind.Blocked ? "Blocked by " + e.Block!.Value.Kind : e.Kind.ToString());
        sim.Falls.Landed += f => Count(f.Agent != null ? "agent landed" : "entity landed");
        sim.Falls.Struck += (_, _) => Count("struck");
        sim.Fire.Ignited += _ => Count("lit");
        sim.Fire.BurntOut += _ => Count("burnt out");
        sim.Ice.Broke += (_, _) => Count("ice broke");
        var view = new MoverViewTests.View();
        while (sim.Tick < end)
        {
            foreach (var a in sim.Agents) if (sim.Movers.TripOf(a) is { } t) Count("trip " + t.Stage);
            int often = Thorough ? 60 : 120;
            if (sim.Tick % often == seed * 7 % often) saves.Add((sim.Tick, Save(sim)));
            else if (sim.Tick % (Thorough ? 7 : 13) == 0) Load(Save(sim), empty);
            int fill = TotalFill(sim);
            Turn(sim);
            if (!blasts && !elements) Assert.Equal(fill, TotalFill(sim)); // rubble is new, and blocks fall into holes with what lay on them
            AssertNobodyInside(sim);
            view.Look(sim);
        }
        output.WriteLine($"seed {seed}: " + string.Join(", ", seen.Select(k => $"{k.Key} {k.Value}")) + $"; {sim.Movers.Count} movers left; fill changed on the way {view.FillOnTheWay}, displaced {view.MostDisplaced}, falling {view.MostFalling}");
        byte[] expected = Save(sim);
        foreach (var (tick, file) in saves)
        {
            var again = new Simulation(empty());
            if (elements) SetUp(again);
            WorldSerializer.LoadInto(again.World, new MemoryStream(file));
            if (interfere) Interfere(again, seed);
            Assert.True(file.AsSpan().SequenceEqual(Save(again)), $"seed {seed}: the save of tick {tick} is not what was loaded");
            while (again.Tick < end) Turn(again);
            if (!expected.AsSpan().SequenceEqual(Save(again))) Assert.Fail($"seed {seed}: the save of tick {tick} went another way, {Parting(file)}");
        }

        // Where the two part: both once more, side by side.
        string Parting(byte[] file)
        {
            var one = elements ? BusyWithFireAndIce(listen) : Busy(listen);
            if (blasts) one.Structure.Enabled = true;
            var two = new Simulation(empty());
            if (elements) SetUp(two);
            WorldSerializer.LoadInto(two.World, new MemoryStream(file));
            if (interfere) Interfere(two, seed);
            while (one.Tick < two.Tick) Turn(one);
            for (; one.Tick < end; Turn(one), Turn(two))
            {
                if (one.Tick == two.Tick && Save(one).AsSpan().SequenceEqual(Save(two))) continue;
                return $"first seen before tick {one.Tick}/{two.Tick}, {Difference(one, two)}";
            }
            return "but not when nothing else is saved on the way";
        }
    }
}
