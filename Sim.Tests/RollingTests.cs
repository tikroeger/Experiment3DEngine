using Sim;
using Sim.Ai;
using static Sim.Tests.EntityTestWorld;

namespace Sim.Tests;

/// <summary>Boulders, barrels and logs: down stairs, along corridors, against walls, over people, into pits and water.</summary>
public class RollingTests
{
    internal static EntityDefTable RollingDefs()
    {
        var defs = FlightTests.FlyingDefs();
        defs.Add(new EntityDef("boulder") { BlocksMovement = true, Weight = 1500, Rolls = new RollRules() });
        defs.Add(new EntityDef("rock") { BlocksMovement = true, Weight = 1500, Rolls = new RollRules { Fills = "stone" } });
        defs.Add(new EntityDef("giant") { Size = new(3, 3, 3), BlocksMovement = true, Weight = 40_000, Rolls = new RollRules { TopSpeed = 8000 } });
        defs.Add(new EntityDef("barrel")
        {
            BlocksMovement = true, Weight = 60, BreaksFrom = 5000, Rolls = new RollRules { Log = true, Floats = true, Friction = 200 },
            Verbs = new VerbDef[] { new(VerbNames.Push, 0.5, 2) },
        });
        defs.Add(new EntityDef("log") { Size = new(3, 1, 1), BlocksMovement = true, Weight = 300, Rolls = new RollRules { Log = true } });
        return defs;
    }

    internal static World Empty() => new(MaterialTables.CreateFlammable(), RollingDefs());

    private static Simulation Field(int size = Size, Action<World>? build = null)
    {
        var w = Empty();
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        build?.Invoke(w);
        return NewSim(w);
    }

    private static ushort Stone(World w) => w.Materials.Id("stone");

    /// <summary>Stairs of half blocks, from the height of <paramref name="top"/> blocks at x = 0 down to the floor, five cells wide.</summary>
    private static void Stairs(World w, int top)
    {
        for (int z = 0; z < 5; z++)
        {
            w.SetSolidBox(new(0, 1, z), new(1, top, z), Stone(w));
            for (int half = 2 * top - 1, x = 2; half > 0; half--, x++)
            {
                if (half / 2 > 0) w.SetSolidBox(new(x, 1, z), new(x, half / 2, z), Stone(w));
                if (half % 2 == 1) w.SetSolid(new(x, half / 2 + 1, z), Stone(w), CellShape.Slab);
            }
        }
    }

    internal static void Watch(Simulation sim, List<string> told) => sim.Rolling.Happened += n => told.Add(
        $"{sim.Tick} {n.Kind} {n.Type} {n.Thing?.Id} by {n.By?.Id} {n.Cause} at {n.Cell} s{n.Strength} hit {n.Agent?.Id} {n.StruckType} {n.Struck?.Id}");

    private static List<RollNews> News(Simulation sim)
    {
        var news = new List<RollNews>();
        sim.Rolling.Happened += news.Add;
        return news;
    }

    private static void LieStill(Simulation sim, int most = 6000)
    {
        sim.Step();
        for (int i = 0; i < most && sim.Rolling.Count > 0; i++) sim.Step();
        Assert.Equal(0, sim.Rolling.Count);
    }

    [Fact]
    public void Pushed_on_the_level_it_slows_down_and_rests_in_a_whole_cell()
    {
        var sim = Field();
        var news = News(sim);
        var boulder = sim.Entities.Spawn("boulder", new(3, 1, 3))!;
        var a = sim.Spawn("a", new(1, 1, 8));
        Assert.True(sim.Rolling.Push(boulder, new(1, 0, 0), 2000, a, "why"));
        double last = 3.5, speed = 9;
        sim.Step();
        var roll = sim.Rolling.Of(boulder)!;
        Assert.Equal((a, "why"), (roll.By, roll.Cause));
        while (sim.Rolling.Count > 0)
        {
            Assert.True(roll.Position.X > last && roll.Speed <= speed);
            (last, speed) = (roll.Position.X, roll.Speed);
            sim.Step();
        }
        // v²/2a = 5 m
        Assert.InRange(boulder.Cell.X, 7, 8);
        Assert.Equal(new[] { RollNewsKind.Started, RollNewsKind.Stopped }, news.Select(n => n.Kind));
        Assert.InRange(roll.Rolled.X, boulder.Cell.X - 3 - 0.01, boulder.Cell.X - 3 + 0.2);
    }

    [Fact]
    public void Released_at_the_top_of_a_stair_it_gathers_speed_and_goes_on_along_the_floor()
    {
        var sim = Field(70, w => Stairs(w, 4));
        sim.Entities.Spawn("boulder", new(1, 5, 2))!.Set(RollSim.HeldKey, true);
        var boulder = sim.Entities.All.Single();
        for (int i = 0; i < 60; i++) sim.Step();
        Assert.Equal((0, new Int3(1, 5, 2)), (sim.Rolling.Count, boulder.Cell));
        Assert.True(sim.Rolling.Release(boulder));
        double top = 0;
        int ticks = 0;
        for (; ticks < 6000 && (sim.Rolling.Count > 0 || ticks == 0); ticks++)
        {
            sim.Step();
            top = Math.Max(top, sim.Rolling.Of(boulder)?.Speed ?? 0);
        }
        Assert.InRange(top, 5, 6); // no more than its type allows
        Assert.Equal(1, boulder.Cell.Y);
        Assert.InRange(boulder.Cell.X, 9 + 20, 9 + 45);
    }

    [Fact]
    public void It_starts_when_what_kept_it_goes_and_when_the_ground_goes()
    {
        var sim = Field(60, w =>
        {
            Stairs(w, 3);
            for (int z = 0; z < 5; z++) w.SetSolid(new(2, 4, z), w.Materials.Id("brick")); // a dam at the edge
        });
        var boulder = sim.Entities.Spawn("boulder", new(1, 4, 2))!;
        for (int i = 0; i < 30; i++) sim.Step();
        Assert.Equal(0, sim.Rolling.Count);
        sim.World.SetSolid(new(2, 4, 2), 0);
        LieStill(sim);
        Assert.Equal(1, boulder.Cell.Y);

        var other = sim.Entities.Spawn("boulder", new(12, 1, 12))!;
        sim.Step();
        sim.World.SetSolid(new(12, 0, 12), 0);
        var news = News(sim);
        for (int i = 0; i < 600; i++) sim.Step();
        Assert.False(other.Alive);
        Assert.Equal(RollNewsKind.Lost, news[^1].Kind);
    }

    [Fact]
    public void It_follows_a_corridor_round_a_corner()
    {
        // From (1,1,1) east to x = 8, then south to z = 9.
        var sim = Field(build: w =>
        {
            w.SetSolidBox(new(0, 1, 0), new(12, 3, 12), Stone(w));
            w.SetSolidBox(new(1, 1, 1), new(8, 3, 1), 0);
            w.SetSolidBox(new(8, 1, 1), new(8, 3, 9), 0);
        });
        var boulder = sim.Entities.Spawn("boulder", new(1, 1, 1))!;
        Assert.True(sim.Rolling.Push(boulder, new(1, 0, 0), 6000));
        LieStill(sim);
        Assert.Equal(8, boulder.Cell.X);
        Assert.True(boulder.Cell.Z > 5);
    }

    [Fact]
    public void Against_a_wall_it_breaks_what_is_weak_and_comes_back_from_what_is_not()
    {
        var sim = Field(build: w =>
        {
            for (int y = 1; y <= 3; y++)
            for (int z = 0; z < Size; z++) w.SetFace(new(8, y, z), Axis.X, w.Materials.Id("glass"));
            w.SetSolidBox(new(14, 1, 0), new(14, 3, Size - 1), w.Materials.Id("stone"));
        });
        foreach (var z in new[] { 0, 1 }) sim.Structure.Protect(new Int3(14, 1, 5 + z), true);
        var news = News(sim);
        var boulder = sim.Entities.Spawn("boulder", new(3, 1, 5))!;
        sim.Rolling.Push(boulder, new(1, 0, 0), 5000);
        LieStill(sim);
        Assert.Equal(MaterialTable.Air, sim.World.GetFace(new(8, 1, 5), Axis.X));
        Assert.NotEqual(MaterialTable.Air, sim.World.GetFace(new(8, 1, 4), Axis.X));
        Assert.InRange(boulder.Cell.X, 8, 13);
        Assert.Equal(2, news.Count(n => n.Kind == RollNewsKind.HitWall));
    }

    [Fact]
    public void People_are_run_over_once_and_thrown_clear_and_everybody_hears_it()
    {
        var sim = Field();
        sim.Hazards.Define("person", new HazardLimits());
        sim.Hazards.Everyone = "person";
        var hurt = new List<HazardEvent>();
        sim.Hazards.Exposed += hurt.Add;
        var noises = new List<Noise>();
        sim.NoiseEmitted += noises.Add;
        var giant = sim.Entities.Spawn("giant", new(1, 1, 5))!;
        var (a, b) = (sim.Spawn("a", new(9, 1, 6)), sim.Spawn("b", new(9, 1, 9)));
        sim.Rolling.Push(giant, new(1, 0, 0), 4000, b, "trap");
        LieStill(sim);
        var blow = Assert.Single(hurt);
        Assert.Equal((a, HazardKind.Impact, giant, b, "trap"), (blow.Agent, blow.Kind, blow.Thing, blow.By, blow.Cause));
        Assert.InRange(blow.Strength, 40_000 * 20, 40_000 * 40);
        Assert.DoesNotContain(a.Cell, sim.Entities.CellsOf(giant));
        Assert.Equal(new Int3(9, 1, 9), b.Cell);
        Assert.Contains(noises, n => n.Loudness > 5 && n.Source == null);
        Assert.True(sim.OrderMove(a, new(20, 1, 20)));
    }

    [Theory]
    [InlineData("vase", RollNewsKind.BrokeThing)]
    [InlineData("chair", RollNewsKind.HitThing)]
    [InlineData("machine", RollNewsKind.HitThing)]
    [InlineData("barrel", RollNewsKind.BrokeThing)]
    [InlineData("boulder", RollNewsKind.HitThing)]
    public void Things_in_its_way_break_are_pushed_on_or_stop_it(string type, RollNewsKind kind)
    {
        var sim = Field();
        var news = News(sim);
        var boulder = sim.Entities.Spawn("boulder", new(3, 1, 5))!;
        var thing = sim.Entities.Spawn(type, new(6, 1, 5))!;
        sim.Rolling.Push(boulder, new(1, 0, 0), 3000);
        LieStill(sim);
        Assert.Contains(news, n => n.Kind == kind && n.StruckType == type);
        Assert.Equal(kind == RollNewsKind.BrokeThing, !thing.Alive);
        if (type == "chair") Assert.True(thing.Cell.X > 8 && thing.Cell.X - boulder.Cell.X is 1 or 2);
        if (type == "boulder") Assert.True(thing.Cell.X > 8 && boulder.Cell.X is 5 or 6);
        if (type == "machine") Assert.True(thing.Cell.X == 6 && boulder.Cell.X <= 5); // it says nothing of its weight: fixed
    }

    [Fact]
    public void It_falls_into_a_pit_and_what_fills_it_can_be_walked_over()
    {
        var sim = Field(build: w =>
        {
            w.SetSolidBox(new(0, -3, 0), new(Size - 1, 0, Size - 1), Stone(w));
            w.SetSolidBox(new(8, 0, 0), new(8, 0, Size - 1), 0); // a ditch one deep
            w.SetSolidBox(new(8, 0, 0), new(8, 0, 4), Stone(w));
            w.SetSolidBox(new(8, 0, 6), new(8, 0, Size - 1), Stone(w));
        });
        var news = News(sim);
        var rock = sim.Entities.Spawn("rock", new(3, 1, 5))!;
        sim.Rolling.Push(rock, new(1, 0, 0), 3000);
        LieStill(sim);
        Assert.False(rock.Alive);
        Assert.True(sim.World.IsFullSolid(new(8, 0, 5)));
        Assert.Equal(new[] { RollNewsKind.Landed, RollNewsKind.Filled }, news.Select(n => n.Kind).Where(k => k is RollNewsKind.Landed or RollNewsKind.Filled));
    }

    [Fact]
    public void A_barrel_floats_a_boulder_sinks_and_sand_slows_them()
    {
        var sim = Field(build: w =>
        {
            w.SetSolidBox(new(0, -4, 0), new(Size - 1, 0, Size - 1), Stone(w));
            w.SetSolidBox(new(8, -2, 1), new(14, 0, 10), 0);
            for (int x = 8; x <= 14; x++)
            for (int y = -2; y <= 0; y++)
            for (int z = 1; z <= 10; z++) w.SetFill(new(x, y, z), w.Materials.Id("water"), 255);
            for (int x = 3; x < 10; x++) w.SetFill(new(x, 1, 15), w.Materials.Id("sand"), 120);
        });
        var barrel = sim.Entities.Spawn("barrel", new(5, 1, 3), 1)!;
        var boulder = sim.Entities.Spawn("boulder", new(5, 1, 7))!;
        var slow = sim.Entities.Spawn("boulder", new(2, 1, 15))!;
        foreach (var e in new[] { barrel, boulder, slow }) Assert.True(sim.Rolling.Push(e, new(1, 0, 0), 3500));
        LieStill(sim);
        Assert.Equal((1, -2), (barrel.Cell.Y, boulder.Cell.Y));
        Assert.True(barrel.Cell.X > 8);
        Assert.InRange(slow.Cell.X, 3, 6);
    }

    [Fact]
    public void A_log_rolls_only_across_its_length()
    {
        var sim = Field();
        var log = sim.Entities.Spawn("log", new(5, 1, 5))!;
        Assert.False(sim.Rolling.Push(log, new(1, 0, 0), 2000));
        Assert.True(sim.Rolling.Push(log, new(0, 0, 1), 2000));
        LieStill(sim);
        Assert.Equal(5, log.Cell.X);
        Assert.True(log.Cell.Z > 8);
    }

    [Fact]
    public void Somebody_pushes_a_barrel_but_not_a_boulder_in_turn_mode_too()
    {
        var sim = Field();
        var a = sim.Spawn("a", new(4, 1, 5));
        var barrel = sim.Entities.Spawn("barrel", new(5, 1, 5), 1)!;
        sim.EnterTurnMode();
        Assert.True(sim.OrderInteract(a, barrel, VerbNames.Push));
        for (int i = 0; i < 200; i++) sim.Step();
        // It moves only while somebody acts, and nobody does now.
        var roll = sim.Rolling.Of(barrel)!;
        var at = roll.Position;
        sim.Step();
        Assert.Equal(at, roll.Position);
        Assert.False(sim.ActionInProgress);
        Assert.True(sim.OrderMove(a, new(4, 1, 7)));
        for (int i = 0; i < 60; i++) sim.Step();
        Assert.True(roll.Position.X > at.X);
        sim.LeaveTurnMode();
        LieStill(sim);
        Assert.True(barrel.Cell.X > 7);
    }

    [Fact]
    public void Nothing_that_rolls_nothing_to_pay()
    {
        var w = Empty();
        w.SetSolidBox(new(0, 0, 0), new(9, 0, 9), Stone(w));
        var sim = NewSim(w);
        sim.Entities.Spawn("chair", new(3, 1, 3));
        sim.Step();
        Assert.DoesNotContain(RollSim.SystemName, sim.SystemsIn(StepPhase.AfterAgents));
        var boulder = sim.Entities.Spawn("boulder", new(5, 1, 5))!;
        sim.Step();
        Assert.Contains(RollSim.SystemName, sim.SystemsIn(StepPhase.AfterAgents));
        Assert.DoesNotContain(sim.World.CollectState(), b => b.Key == RollSim.StateKey);
        Assert.Equal(0, Allocations.Of(() => { for (int i = 0; i < 50; i++) sim.Rolling.Step(new StepInfo(1, 1, false)); }));
        Assert.Equal(new Int3(5, 1, 5), boulder.Cell);
        // Nor does it cost anything that far from it one cell after the other changes, as when snow falls or water flows.
        sim.World.SetFill(new(1, 1, 1), sim.World.Materials.Id("snow"), 1);
        Assert.Equal(0, Allocations.Of(() => { for (int i = 0; i < 100; i++) sim.World.SetFill(new(1, 1, 1), sim.World.Materials.Id("snow"), (byte)(1 + i % 2)); }));
    }
}

/// <summary>Boulders, barrels and logs let loose at random between people, stairs, walls and water, with files saved in between.</summary>
public class RollingFuzzTests
{
    private const int Size = 14;

    private static Simulation New(int seed)
    {
        var random = new Random(seed);
        var w = RollingTests.Empty();
        ushort Mat(string name) => w.Materials.Id(name);
        w.SetSolidBox(new(-1, -3, -1), new(Size, 7, Size), Mat("stone"));
        w.SetSolidBox(new(0, 1, 0), new(Size - 1, 7, Size - 1), 0);
        for (int n = 0; n < 30; n++)
        {
            var c = new Int3(random.Next(Size), 1, random.Next(Size));
            switch (random.Next(5))
            {
                case 0: w.SetSolid(c, Mat("brick")); break;
                case 1 or 2: w.SetSolid(c, Mat("stone"), CellShape.Slab); break;
                case 3: w.SetSolidBox(c + new Int3(0, -1 - random.Next(2), 0), c + new Int3(0, -1, 0), 0); break;
                default: w.SetFace(c, random.Next(2) == 0 ? Axis.X : Axis.Z, Mat(random.Next(2) == 0 ? "glass" : "brick")); break;
            }
        }
        for (int n = 0; n < 8; n++)
        {
            var c = new Int3(random.Next(Size), random.Next(-1, 2), random.Next(Size));
            if (!w.IsFullSolid(c)) w.SetFill(c, Mat(random.Next(2) == 0 ? "sand" : "water"), (byte)random.Next(20, 256));
        }
        var sim = new Simulation(w);
        for (int i = 0; i < 3; i++) sim.Spawn("p", new(random.Next(Size), 1, random.Next(Size)));
        return sim;
    }

    private static readonly string[] Types = { "boulder", "rock", "giant", "barrel", "log", "chair", "vase" };

    private static void Act(Simulation sim, int seed)
    {
        var random = new Random(unchecked(seed * 7919 + (int)sim.Tick));
        var all = sim.Entities.All.Where(e => e.Placement == EntityPlacement.Cells).ToList();
        Int3 Any(int y) => new(random.Next(Size), y, random.Next(Size));
        if (sim.Agents.Count > 0 && random.Next(3) == 0) sim.OrderMove(sim.Agents[random.Next(sim.Agents.Count)], Any(1));
        switch (random.Next(8))
        {
            case 0 or 1:
                if (all.Count < 14) sim.Entities.Spawn(Types[random.Next(Types.Length)], Any(random.Next(1, 5)), random.Next(4))?.Set(RollSim.HeldKey, random.Next(4) == 0);
                else sim.Entities.Remove(all[random.Next(all.Count)]);
                break;
            case 2 or 3 or 4 when all.Count > 0:
                var way = new Int3[] { new(1, 0, 0), new(-1, 0, 0), new(0, 0, 1), new(0, 0, -1) }[random.Next(4)];
                sim.Rolling.Push(all[random.Next(all.Count)], way, random.Next(500, 9000), random.Next(2) == 0 && sim.Agents.Count > 0 ? sim.Agents[0] : null, random.Next(2) == 0 ? "trap" : null);
                break;
            case 5 when all.Count > 0: sim.Rolling.Release(all[random.Next(all.Count)], cause: "let go"); break;
            case 6 when all.Count > 0: sim.Rolling.Stop(all[random.Next(all.Count)]); break;
            case 7 when all.Count > 0: sim.Flights.Launch(all[random.Next(all.Count)], new Vec3d(random.NextDouble() * Size, 4, random.NextDouble() * Size), new Int3(random.Next(-9000, 9000), 0, random.Next(-9000, 9000))); break;
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Saved_and_loaded_over_and_over_it_comes_out_the_same(int seed)
    {
        var (whole, broken) = (Play(seed, 0), Play(seed, 7));
        Assert.Equal(whole.Told, broken.Told);
        Assert.Equal(whole.End, broken.End);
        Assert.True(whole.Told.Count > 100);
        Assert.True(whole.Told.Select(t => t.Split(' ')[1]).Distinct().Count() > 6);
    }

    private static (List<string> Told, byte[] End) Play(int seed, int every)
    {
        var told = new List<string>();
        var sim = New(seed);
        void Watch()
        {
            RollingTests.Watch(sim, told);
            FlightTests.Watch(sim, told);
        }
        Watch();
        var last = new Dictionary<int, Vec3d>();
        for (int tick = 0; tick < 2400; tick++)
        {
            if (tick % 11 == 0) { Act(sim, seed); last.Clear(); }
            sim.Step();
            foreach (var roll in sim.Rolling.All)
            {
                // It never jumps, its entity is within half a cell of it, and nothing full is inside it.
                var at = roll.Position;
                if (last.TryGetValue(roll.Thing.Id, out var before))
                    Assert.True(Math.Abs(at.X - before.X) + Math.Abs(at.Z - before.Z) < 0.2 && Math.Abs(at.Y - before.Y) < 1, $"{seed} {tick}: {before} {at}");
                last[roll.Thing.Id] = at;
                var size = roll.Thing.Size;
                Assert.InRange(at.X - size.X / 2.0 - roll.Thing.Cell.X, -0.65, 0.65);
                Assert.InRange(at.Z - size.Z / 2.0 - roll.Thing.Cell.Z, -0.65, 0.65);
                foreach (var c in sim.Entities.CellsOf(roll.Thing)) Assert.False(sim.World.IsFullSolid(c));
            }
            if (every == 0 || tick % every != 0) continue;
            var bytes = FlightTests.Bytes(sim.World);
            var world = RollingTests.Empty();
            sim = new Simulation(world);
            if (tick % 2 == 0) Watch();
            WorldSerializer.LoadInto(world, new MemoryStream(bytes));
            if (tick % 2 != 0) Watch();
            Assert.Equal(bytes, FlightTests.Bytes(world));
        }
        return (told, FlightTests.Bytes(sim.World));
    }

    [Fact]
    public void A_damaged_file_is_refused()
    {
        var sim = New(2);
        RollingTests.Watch(sim, new List<string>());
        byte[]? good = null;
        for (int i = 0; i < 1500; i++)
        {
            if (i % 11 == 0) Act(sim, 2);
            sim.Step();
            if (sim.Rolling.Count > 2) good = sim.World.CollectState().Single(b => b.Key == RollSim.StateKey).Bytes;
        }
        RollSim.Check(new BinaryReader(new MemoryStream(good!)));
        var random = new Random(3);
        int refused = 0;
        for (int i = 0; i < 2000; i++)
        {
            var bad = (byte[])good!.Clone();
            bad[random.Next(bad.Length)] ^= (byte)(1 << random.Next(8));
            if (i % 5 == 0) bad = bad[..random.Next(bad.Length)];
            try { RollSim.Check(new BinaryReader(new MemoryStream(bad))); }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException or FormatException) { refused++; }
        }
        Assert.True(refused > 500);
    }
}
