using Sim;

namespace Sim.Tests;

/// <summary>Rooms full of traps and people who walk about in them, played with and without saves in between.</summary>
public class TrapFuzzTests
{
    private const int Size = 14;

    private static readonly string[] Definitions =
    {
        "trap darts when=p1,w delay=0.2s reset=1s hidden=true notice=2\nshoot dart 1,1,6 dir=e speed=15\nwait 0.3s\nshoot stone 12,2,6 to=2,1,3 speed=9\nend",
        "trap ball when=p2 reset=3s hidden=true avoid=never\nroll ball dir=e speed=4\ndrop boulder 3,5,9\nend",
        "trap door when=p1,p2 need=all\nset lamp out=true\nback\nwait 10t\nset lamp out=false\nend",
        "trap blades every=2s phase=20t area=6,1,1..8,1,2\nset lamp up=true\nstrike 6,1,1..8,1,2 strength=300 for=0.7s\nwait 0.7s\nset lamp up=false\nend",
        "trap sand when=w,!idol need=2 uses=3 known=1\npour sand 9,1,9..10,1,9 amount=30 for=1s\ngas smoke 4,1,4 amount=60\nnoise 4,1,4 loudness=12\nend",
        "trap thief when=idol:taken once=true\ntrap ball setoff\nignite 13,1,13\nwait 1s\nbreak 5,1,11 damage=20\ntrap thief arm\nend",
        "trap wall when=p3 reset=2s\nexplode 11,1,2 radius=2 power=40\ntrap darts jam\nwait 2s\ntrap darts arm\nend",
        "trap press when=p2 reset=1s\nslide press 3,1,-1..5,2,-1 by=0,0,5 speed=2\nback\nmove press home\nend",
        "trap hatch every=4s phase=1s area=8,1,8..9,1,9\nslide hatch 8,0,8..9,0,9 by=0,-3,0 drops=true\nwait 2s\nmove hatch home\nend",
    };

    private static Simulation New(int seed)
    {
        var random = new Random(seed);
        var w = Empty();
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(-1, 0, -1), new(Size, 4, Size), stone);
        w.SetSolidBox(new(0, 1, 0), new(Size - 1, 4, Size - 1), 0);
        for (int n = 0; n < 12; n++) w.SetSolid(new(random.Next(Size), 1, random.Next(Size)), w.Materials.Id(random.Next(2) == 0 ? "brick" : "wood"), random.Next(3) == 0 ? CellShape.Slab : CellShape.Full);
        var sim = new Simulation(w);
        foreach (var (type, name) in new[] { ("plate", "p1"), ("plate", "p1"), ("plate", "p2"), ("plate", "p3"), ("wire", "w"), ("thread", "w"), ("wire", "w"), ("idol", "idol"), ("boulder", "ball"), ("spikes", "lamp") })
            for (int tries = 0; tries < 50; tries++)
                if (sim.Entities.Spawn(type, new(random.Next(Size), 1, random.Next(Size))) is { } e) { e.Set("name", name); break; }
        foreach (string text in Definitions) sim.Traps.Add(TrapText.ReadTrap(text, default));
        for (int i = 0; i < 4; i++) sim.Spawn("p", new(random.Next(Size), 1, random.Next(Size))).Team = i % 2;
        return Ruled(sim);
    }

    /// <summary>What people bear is the game's to say each time, also before a load.</summary>
    private static Simulation Ruled(Simulation sim)
    {
        sim.Hazards.Define("person", new HazardLimits());
        sim.Hazards.Everyone = "person";
        return sim;
    }

    private static World Empty() => new(MaterialTables.CreateFlammable(), TrapTests.Defs());

    private static void Act(Simulation sim, int seed)
    {
        var random = new Random(unchecked(seed * 6007 + (int)sim.Tick));
        Int3 Any() => new(random.Next(Size), 1, random.Next(Size));
        var agent = sim.Agents[random.Next(sim.Agents.Count)];
        var trap = sim.Traps.All.ElementAt(random.Next(sim.Traps.Count));
        switch (random.Next(14))
        {
            case 0: sim.Traps.SetOff(trap, random.Next(2) == 0 ? agent : null); break;
            case 1: sim.Traps.Disarm(trap, agent); break;
            case 2: sim.Traps.Jam(trap); break;
            case 3 or 4: sim.Traps.Arm(trap); break;
            case 5: sim.Traps.Reveal(trap, agent); break;
            case 6: sim.Traps.Mark(trap, random.Next(3) == 0); break;
            case 7: sim.Flights.Launch("stone", new Vec3d(random.NextDouble() * Size, 2.5, random.NextDouble() * Size), new Int3(random.Next(-9000, 9000), 0, random.Next(-9000, 9000)), agent); break;
            case 8 when sim.Traps.Find("thief") is { } thief && sim.Entities.All.FirstOrDefault(e => e.Def.Name == "idol") is { } idol:
                if (idol.Placement == EntityPlacement.Held) sim.Entities.PlaceInCells(idol, Any());
                else sim.Entities.GiveTo(agent, idol);
                _ = thief;
                break;
            default: sim.OrderMove(agent, Any()); break;
        }
    }

    internal static void Watch(Simulation sim, List<string> told)
    {
        sim.Traps.Happened += n => told.Add($"{sim.Tick} trap {n.Kind} {n.Trap.Name} {n.Trap.State} {n.Agent?.Id}");
        sim.Movers.Happened += n => told.Add($"{sim.Tick} mover {n.Name} {n.Stop} {n.Agent?.Id} {n.Entity?.Id} {n.Block}");
        sim.Falls.Landed += f => told.Add($"{sim.Tick} landed {f.Agent?.Id} {f.Entity?.Id} {f.Millimetres}");
        RollingTests.Watch(sim, told);
        FlightTests.Watch(sim, told);
        sim.Hazards.Exposed += e => { if (e.Kind == HazardKind.Impact) told.Add($"{sim.Tick} hit {e.Agent.Id} {e.Cause} {e.ThingType} {e.Strength}"); };
        sim.Entities.StateChanged += (e, key) => told.Add($"{sim.Tick} state {e.Id} {key} {e.Get(key)}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Saved_and_loaded_over_and_over_it_comes_out_the_same(int seed)
    {
        var (whole, broken) = (Play(seed, 0), Play(seed, 7));
        for (int i = 0; i < Math.Min(whole.Told.Count, broken.Told.Count); i++) Assert.Equal(whole.Told[i], broken.Told[i]);
        Assert.Equal(whole.Told.Count, broken.Told.Count);
        Assert.Equal(whole.End, broken.End);
        Assert.True(whole.Told.Where(t => t.Contains(" trap ")).Select(t => t.Split(' ')[2]).Distinct().Count() >= 7);
    }

    private static (List<string> Told, byte[] End) Play(int seed, int every)
    {
        var told = new List<string>();
        var sim = New(seed);
        Watch(sim, told);
        for (int tick = 0; tick < 2400; tick++)
        {
            if (tick % 13 == 0) Act(sim, seed);
            sim.Step();
            if (every == 0 || tick % every != 0) continue;
            var bytes = FlightTests.Bytes(sim.World);
            var world = Empty();
            sim = Ruled(new Simulation(world));
            if (tick % 2 == 0) Watch(sim, told);
            WorldSerializer.LoadInto(world, new MemoryStream(bytes));
            if (tick % 2 != 0) Watch(sim, told);
            // Looking changes nothing.
            foreach (var trap in sim.Traps.All) { _ = sim.Traps.CellsOf(trap); foreach (var a in sim.Agents) _ = sim.Traps.DangerFor(a, a.Cell); }
            Assert.Equal(bytes, FlightTests.Bytes(world));
        }
        return (told, FlightTests.Bytes(sim.World));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_file_saved_by_a_handler_goes_on_with_what_was_still_to_do(int seed)
    {
        // A twin is loaded from what a handler of the news saves, and plays on beside the first.
        var sim = New(seed);
        var random = new Random(seed);
        int tried = 0;
        for (int round = 0; round < 40; round++)
        {
            for (int i = random.Next(30); i > 0; i--)
            {
                if (sim.Tick % 13 == 0) Act(sim, seed);
                sim.Step();
            }
            var told = new List<string>();
            byte[]? saved = null;
            void Save(TrapNews _)
            {
                // (Not in a tick in which the world steps as well: that step is lost with any handler of the agents' part.)
                if (saved != null || sim.Time % Simulation.MaterialInterval == 0) return;
                saved = FlightTests.Bytes(sim.World);
                told.Clear();
            }
            sim.Traps.Happened += Save;
            void Note(TrapNews n) => told.Add($"{n.Kind} {n.Trap.Name} {n.Agent?.Id}");
            sim.Traps.Happened += Note;
            sim.Traps.SetOff(sim.Traps.All.ElementAt(random.Next(sim.Traps.Count)));
            for (int i = 0; i < 60 && saved == null; i++) sim.Step();
            sim.Traps.Happened -= Save;
            if (saved == null) { sim.Traps.Happened -= Note; continue; }
            tried++;
            var world = Empty();
            var twin = Ruled(new Simulation(world));
            var again = new List<string>();
            twin.Traps.Happened += n => again.Add($"{n.Kind} {n.Trap.Name} {n.Agent?.Id}");
            WorldSerializer.LoadInto(world, new MemoryStream(saved));
            // (The news during which it was saved has been told to those before; the rest follows.)
            for (int i = 0; i < 50; i++) sim.Step();
            while (twin.Tick < sim.Tick) twin.Step();
            twin.Step();
            sim.Step();
            sim.Traps.Happened -= Note;
            Assert.Equal(told.Skip(1), again);
            Assert.Equal(FlightTests.Bytes(sim.World), FlightTests.Bytes(world));
        }
        Assert.True(tried > 20);
    }

    [Fact]
    public void A_damaged_file_is_refused()
    {
        var sim = New(2);
        byte[]? good = null;
        for (int i = 0; i < 600; i++)
        {
            if (i % 13 == 0) Act(sim, 2);
            sim.Step();
            if (sim.Traps.Active.Any()) good = sim.World.CollectState().Single(b => b.Key == TrapSim.StateKey).Bytes;
        }
        TrapSim.Check(new BinaryReader(new MemoryStream(good!)));
        var random = new Random(3);
        int refused = 0;
        for (int i = 0; i < 3000; i++)
        {
            var bad = (byte[])good!.Clone();
            bad[random.Next(bad.Length)] ^= (byte)(1 << random.Next(8));
            if (i % 5 == 0) bad = bad[..random.Next(bad.Length)];
            try { TrapSim.Check(new BinaryReader(new MemoryStream(bad))); }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException or FormatException) { refused++; }
        }
        Assert.True(refused > 1000);
    }

    [Fact]
    public void A_world_without_traps_holds_nothing_of_them()
    {
        var sim = new Simulation(TrapTests.Room());
        var a = sim.Spawn("a", new(1, 1, 1));
        sim.OrderMove(a, new(5, 1, 5));
        for (int i = 0; i < 60; i++) sim.Step();
        Assert.DoesNotContain(sim.World.CollectState(), b => b.Key == TrapSim.StateKey);
        Assert.Null(sim.World.DangerFor);
        // A plate alone needs no block either.
        sim.Entities.Spawn("plate", new(8, 1, 8));
        sim.Step();
        Assert.DoesNotContain(sim.World.CollectState(), b => b.Key == TrapSim.StateKey);
        Assert.Throws<InvalidDataException>(() => TrapSim.Check(new BinaryReader(new MemoryStream(BitConverter.GetBytes(int.MaxValue)))));
    }
}
