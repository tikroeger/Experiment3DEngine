using Sim;
using Xunit.Abstractions;
using static Sim.Tests.MoverTestWorld;
using static Sim.Tests.HoistTestWorld;

namespace Sim.Tests;

/// <summary>Hoists on drives that give little, seldom or nothing.</summary>
public class HoistFixTests(ITestOutputHelper output)
{
    private const long Strong = 15_000;
    private static readonly NetworkNodeDef User = new("user", 1000, NetworkPortDef.In(PlantKit.Power, 1));

    private static ushort Wire(Simulation sim) => sim.Networks.Catalog.KindId(PlantKit.Wire.Name);

    /// <summary>A cage of 200 kg with an electric winch, a source that gives one unit every so many steps, and somebody who takes everything.</summary>
    private static (Simulation Sim, Hoist Hoist, NetworkNode Winch, NetworkNode Source) Electric(int period, int cycles = 1, long crank = 0, int priority = 0)
    {
        var sim = Known(Gallery());
        Basket(sim, "cage", 5, up: false);
        var h = sim.Hoists.Add(new HoistSpec("coal", "cage") { Weight = 200_000, Node = "w", Crank = crank });
        var nets = sim.Networks;
        for (int x = 2; x <= 9; x++) Assert.True(nets.AddSegment(new(x, 1, 15), Wire(sim)));
        var winch = nets.AddNode(PlantKit.HoistMachines.Single(d => d.Name == "electric_winch"), new(9, 1, 15));
        (winch.Name, winch.Priority) = ("w", priority);
        var source = nets.AddNode(nets.Catalog.AddNode(new("source", cycles, NetworkPortDef.Out(PlantKit.Power, 1)) { Period = period }), new(2, 1, 15));
        nets.AddNode(nets.Catalog.AddNode(User), new(4, 1, 15)).Throttle = 1000;
        return (sim, h, winch, source);
    }

    private static Simulation Copy(Simulation sim)
    {
        var copy = Known(new Simulation(Floor(1)));
        foreach (var node in sim.Networks.Nodes)
            if (!copy.Networks.Catalog.TryNode(node.Def.Name, out _)) copy.Networks.Catalog.AddNode(node.Def);
        WorldSerializer.LoadInto(copy.World, new MemoryStream(Save(sim)));
        copy.Networks.LoadPendingState();
        return copy;
    }

    // ---- a short interruption ----

    [Theory]
    [InlineData(600, "off", 12)]
    [InlineData(600, "cut", 12)]
    [InlineData(600, "cut", 300)]
    [InlineData(30, "off", 12)]
    [InlineData(30, "cut", 12)]
    [InlineData(30, "source", 12)]
    public void AShortInterruptionIsForgotten(int period, string how, int ticks)
    {
        var (sim, h, winch, source) = Electric(period);
        Until(sim, () => source.TotalCycles > 0, 6 * 700);
        Run(sim, 60);
        Assert.True(sim.Hoists.CanGo(h, 1, 0));
        var cell = new Int3(6, 1, 15);
        Switch(false);
        Run(sim, ticks);
        if (how == "off" || ticks > 66) Assert.False(sim.Hoists.CanGo(h, 1, 0));
        var copy = Copy(sim);
        Switch(true);
        if (how == "off") copy.Networks.FindNode("w")!.Enabled = true;
        else if (how == "source") copy.Networks.NodeById(source.Id)!.Enabled = true;
        else Assert.True(copy.Networks.AddSegment(cell, Wire(copy)));
        int refused = 0;
        for (int t = 0; t < 6 * period + 600; t++)
        {
            sim.Step();
            copy.Step();
            if (!sim.Hoists.CanGo(h, 1, 0)) refused++;
            Assert.Equal(sim.Hoists.CanGo(h, 1, 0), copy.Hoists.CanGo(copy.Hoists.Find("coal")!, 1, 0));
        }
        output.WriteLine($"refused for {refused} ticks");
        // Until the next step of the world; and a source that stood still for two steps gives its next unit so much later.
        Assert.InRange(refused, 0, ticks > 66 || how == "source" ? 6 : 0);
        Assert.True(Save(sim).AsSpan().SequenceEqual(Save(copy)));

        void Switch(bool on)
        {
            if (how == "off") winch.Enabled = on;
            else if (how == "source") source.Enabled = on;
            else Assert.True(on ? sim.Networks.AddSegment(cell, Wire(sim)) : sim.Networks.RemoveSegment(cell, Wire(sim)));
        }
    }

    /// <summary>
    /// However often and for however long it is switched off and cut: with all of it there, it has power as long as the source gives anything. Only what the source
    /// gave while the wire was cut nobody at the winch knows of: then it may be until the next time.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ManyInterruptions(int seed)
    {
        var rng = new Random(seed);
        var (sim, h, winch, source) = Electric(200);
        Until(sim, () => source.TotalCycles > 0, 6 * 210);
        var cell = new Int3(6, 1, 15);
        var copies = new Queue<Simulation>();
        long unseen = -1;
        int asked = 0;
        for (int n = 0; n < 60; n++)
        {
            bool cut = rng.Next(2) == 0;
            int gap = rng.Next(1, 90), on = rng.Next(12, 200);
            foreach (var s in copies.Append(sim)) Switch(s, cut, false);
            long given = source.TotalCycles;
            Go(gap, false);
            if (cut && source.TotalCycles > given) unseen = source.TotalCycles;
            foreach (var s in copies.Append(sim)) Switch(s, cut, true);
            Go(on, true);
            if (copies.Count == 3) Assert.True(Save(sim).AsSpan().SequenceEqual(Save(copies.Dequeue())), $"round {n}");
            copies.Enqueue(Copy(sim));
        }
        output.WriteLine($"{asked} times asked");
        Assert.True(asked > 4000);

        void Go(int ticks, bool whole)
        {
            for (int t = 0; t < ticks; t++)
            {
                sim.Step();
                foreach (var c in copies) c.Step();
                if (!whole || t < Simulation.MaterialInterval || source.TotalCycles == unseen) continue;
                asked++;
                Assert.True(sim.Hoists.CanGo(h, 1, 0));
            }
        }

        void Switch(Simulation s, bool cut, bool on)
        {
            if (!cut) s.Networks.FindNode("w")!.Enabled = on;
            else Assert.True(on ? s.Networks.AddSegment(cell, Wire(s)) : s.Networks.RemoveSegment(cell, Wire(s)));
        }
    }

    /// <summary>What feeds the wire goes, and something slow that gives nothing stays or comes: that is no power, and does not make it last longer.</summary>
    [Theory]
    [InlineData("nothing")]
    [InlineData("starved")]
    [InlineData("hardly open")]
    [InlineData("starved, later")]
    public void WhatGivesNothingKeepsNothingUp(string beside)
    {
        bool later = beside == "starved, later";
        var (sim, h, _, source) = Electric(later ? 30 : 1, later ? 1 : 10);
        var nets = sim.Networks;
        NetworkNode? idle = null;
        if (beside != "nothing")
        {
            // Of coal that nobody brings, or so little open that its first unit is hours away.
            var def = beside == "hardly open" ? new NetworkNodeDef("idle", 1, NetworkPortDef.Out(PlantKit.Power, 1)) { Period = 30 }
                : new NetworkNodeDef("idle", 1, NetworkPortDef.Intake("coal", 1), NetworkPortDef.Out(PlantKit.Power, 1)) { Period = 600 };
            idle = nets.AddNode(nets.Catalog.AddNode(def), new(3, 1, 15));
            if (beside == "hardly open") idle.Opening = 1;
            idle.Enabled = !later;
        }
        Run(sim, 1200);
        Until(sim, () => source.LastCycles > 0, 400);
        Assert.True(sim.Hoists.CanGo(h, 1, 0));
        source.Enabled = false;
        int yes = 0, last = 0;
        for (int t = 1; t <= 12_000; t++)
        {
            if (later && t == 3000) idle!.Enabled = true;
            sim.Step();
            if (!sim.Hoists.CanGo(h, 1, 0)) continue;
            yes++;
            last = t;
        }
        output.WriteLine($"yes for {yes} ticks, the last time in tick {last}");
        Assert.Equal(0, idle?.TotalCycles ?? 0);
        Assert.Equal(yes, last); // once it is no, it stays so
        Assert.InRange(last, 54, later ? 186 : 66);
    }

    /// <summary>A block as it was written before it said how long ago there was power.</summary>
    [Theory]
    [InlineData(1, 7, 0, 7)]
    [InlineData(2, 7, 0, 7)]
    [InlineData(2, 0, 6000, 0)]
    [InlineData(3, 7, 43, 50)]
    public void AnOlderBlockIsRead(int version, int lasts, int without, int every)
    {
        var saved = Assert.Single(HoistSim.Read(new BinaryReader(new MemoryStream(Block(version, lasts, 43, 50))), version));
        Assert.Equal((lasts, 5, without, every, 11L), (saved.PowerLasts, saved.BlockLasts, saved.Without, saved.Every, saved.Paid));
    }

    [Fact]
    public void ADamagedOneIsNot()
    {
        foreach (var (without, every) in new[] { (-1, 1), (6001, 1), (1, -1), (1, 6001) })
            Assert.Throws<InvalidDataException>(() => HoistSim.Read(new BinaryReader(new MemoryStream(Block(3, 7, without, every))), 3));
        byte[] good = Block(3, 7, 6000, 6000);
        Assert.Single(HoistSim.Read(new BinaryReader(new MemoryStream(good)), 3));
        for (int n = 0; n < good.Length; n++)
            Assert.True(Record.Exception(() => HoistSim.Read(new BinaryReader(new MemoryStream(good[..n])), 3)) is EndOfStreamException or InvalidDataException, $"cut at {n}");
    }

    private static byte[] Block(int version, int lasts, int without, int every)
    {
        var file = new MemoryStream();
        var w = new BinaryWriter(file);
        w.Write(1); w.Write("coal"); w.Write("cage"); w.Write(false);
        w.Write(60_000L); w.Write(0L); w.Write(5_000L); w.Write(20); w.Write(false); w.Write(true); w.Write("w");
        if (version >= 2) w.Write(0L);
        w.Write(false);
        w.Write(11L); w.Write(2L); w.Write(4); w.Write(9L); w.Write(lasts); w.Write(5);
        if (version >= 3) { w.Write(without); w.Write(every); }
        return file.ToArray();
    }

    // ---- the crank beside a drive that gives nothing ----

    private static Entity Crank(Simulation sim)
    {
        HoistCrankTests.AddCrank(sim);
        var crank = Put(sim, "crank", new(4, 1, 9));
        crank.Set("hoist", "coal");
        return crank;
    }

    [Theory]
    [InlineData("others first", false)]
    [InlineData("others first", true)]
    [InlineData("slow", false)]
    [InlineData("slow", true)]
    [InlineData("shaft", false)]
    [InlineData("shaft", true)]
    public void SomebodyCanWindItWhereTheDriveGivesNothing(string how, bool called)
    {
        Simulation sim;
        Hoist h;
        NetworkNode winch;
        if (how == "shaft") (sim, h, winch) = Slow(105, 200_000, Strong);
        else (sim, h, winch, _) = how == "slow" ? Electric(600, crank: Strong) : Electric(1, 20, Strong, -1);
        var crank = Crank(sim);
        var a = sim.Spawn("a", new(3, 1, 9));
        Run(sim, 4200);
        if (called)
        {
            sim.Movers.GoTo(h.Mover, "up");
            Run(sim, 300);
        }
        var why = Reason.None;
        sim.WorkFailed += (_, _, w) => why = w;
        Assert.True(h.Mover.CurrentStop == "up" || sim.OrderInteract(a, crank, HoistSim.CrankVerb));
        int ticks = Until(sim, () => h.Mover.CurrentStop == "up", 12_000);
        output.WriteLine($"up after {ticks} ticks, {winch.TotalCycles} units, {why}");
        // (Of a slow source it may have got one of the 35 units that it takes.)
        if (how != "shaft") Assert.Equal((true, Reason.None), (winch.TotalCycles <= (how == "slow" ? 1 : 0), why));
    }

    /// <summary>Where the winch does it, whoever begins at the crank is told so and has done no harm.</summary>
    [Fact]
    public void WhereTheWinchGivesItTakesOver()
    {
        var (sim, h, winch, _) = Electric(1, 1000, Strong, 1);
        var crank = Crank(sim);
        var a = sim.Spawn("a", new(3, 1, 9));
        Run(sim, 60);
        var why = Reason.None;
        sim.WorkFailed += (_, _, w) => why = w;
        Assert.True(sim.OrderInteract(a, crank, HoistSim.CrankVerb));
        int ticks = Until(sim, () => h.Mover.CurrentStop == "up", 900);
        output.WriteLine($"up after {ticks}, {winch.TotalCycles} units");
        Assert.Equal(Reason.NothingToDo, why);
        Assert.True(winch.TotalCycles > 25);
    }

    // ---- a slow shaft ----

    /// <summary>A shaft that a motor turns so fast and no faster.</summary>
    private static (Simulation Sim, Hoist Hoist, NetworkNode Winch) Slow(int turns, long weight, long crank = 0)
    {
        var sim = Known(Gallery());
        Basket(sim, "cage", 5, up: false);
        var h = sim.Hoists.Add(new HoistSpec("coal", "cage") { Weight = weight, Node = "w", Crank = crank });
        var (motor, winch) = Shaft(sim, "w");
        sim.Networks.RemoveNode(motor);
        sim.Networks.AddNode(sim.Networks.Catalog.AddNode(new("slow motor", 20, NetworkPortDef.Out(PlantKit.Rotation, 1) with { UpTo = turns })), new(2, 1, 15));
        Run(sim, 600);
        return (sim, h, winch);
    }

    public static TheoryData<int, long> SlowShafts()
    {
        var data = new TheoryData<int, long>();
        foreach (int turns in new[] { 101, 102, 103, 105, 110, 115, 119, 123, 130, 200 })
            foreach (long weight in new[] { 60_000L, 200_000, 2_000_000 }) data.Add(turns, weight);
        return data;
    }

    [Theory]
    [MemberData(nameof(SlowShafts))]
    public void WhateverCountsAsPowerLifts(int turns, long weight)
    {
        var (sim, h, winch) = Slow(turns, weight);
        Assert.InRange(sim.Networks.Reading(winch, 0), 100, turns + 2);
        if (sim.Networks.Reading(winch, 0) == 100)
        {
            Assert.False(sim.Hoists.CanGo(h, 1, 0)); // from there on it begins to give
            return;
        }
        Assert.True(sim.Hoists.CanGo(h, 1, 0));
        sim.Movers.GoTo(h.Mover, "up");
        long lift = weight + h.Spec.Friction;
        int ticks = 0;
        for (; h.Mover.CurrentStop != "up" && ticks < 200_000; ticks++)
        {
            sim.Step();
            // Nothing is lifted that was not paid for, and nothing is lost.
            if (sim.Tick % Simulation.MaterialInterval == 0) Assert.Equal(winch.TotalCycles * HoistSim.UnitLifts * Mover.UnitsPerCell, Hoist.Height(h.Mover) * lift + h.Paid);
        }
        output.WriteLine($"{turns} turns, {weight / 1000} kg: up after {ticks} ticks, {winch.TotalCycles} units");
        Assert.Equal("up", h.Mover.CurrentStop);
    }

    [Fact]
    public void ACopyOnASlowShaftGoesOnTheSame()
    {
        var (sim, h, _) = Slow(105, 200_000, Strong);
        sim.Movers.GoTo(h.Mover, "up");
        for (int n = 0; n < 12; n++)
        {
            Run(sim, 37);
            var copy = Copy(sim);
            Run(sim, 61);
            Run(copy, 61);
            Assert.True(Save(sim).AsSpan().SequenceEqual(Save(copy)), $"after save {n}");
        }
    }
}
