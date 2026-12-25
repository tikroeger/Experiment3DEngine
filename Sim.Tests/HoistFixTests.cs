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
        Assert.Equal(0, refused);
        Assert.True(Save(sim).AsSpan().SequenceEqual(Save(copy)));

        void Switch(bool on)
        {
            if (how == "off") winch.Enabled = on;
            else if (how == "source") source.Enabled = on;
            else Assert.True(on ? sim.Networks.AddSegment(cell, Wire(sim)) : sim.Networks.RemoveSegment(cell, Wire(sim)));
        }
    }

    /// <summary>However often and for however long it is switched off and cut: with all of it there, it has power as long as the source is at work.</summary>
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
        int asked = 0;
        for (int n = 0; n < 60; n++)
        {
            bool cut = rng.Next(2) == 0;
            int gap = rng.Next(1, 90), on = rng.Next(12, 200);
            foreach (var s in copies.Append(sim)) Switch(s, cut, false);
            Go(gap, false);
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
                if (!whole) continue;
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

    private static NetworkNode Beside(Simulation sim, NetworkNodeDef def, int x) => sim.Networks.AddNode(sim.Networks.Catalog.AddNode(def), new(x, 1, 15));

    /// <summary>A source that goes on slowly is power, whatever else feeds the wire now and then and stops again.</summary>
    [Theory]
    [InlineData("store", 1)]
    [InlineData("store", 5)]
    [InlineData("dynamo", 60)]
    [InlineData("dynamo", 6)]
    public void ASlowSourceIsNotForgottenForWhatComesBetween(string what, int number)
    {
        var (sim, h, _, _) = Electric(600);
        var nets = sim.Networks;
        nets.RemoveNode(nets.Nodes.Single(n => n.Def.Name == "source"));
        var source = Beside(sim, new("large source", 1, NetworkPortDef.Out(PlantKit.Power, 50)) { Period = 600 }, 2);
        NetworkNode? dynamo = null, filler = null;
        if (what == "store")
        {
            // Another fills it now and then, so that the last that feeds is the store.
            Beside(sim, new("store", 0, NetworkPortDef.Store(PlantKit.Power, 500)), 3);
            filler = Beside(sim, new("filler", 200, NetworkPortDef.Out(PlantKit.Power, 1)), 5);
            nets.Nodes.Single(n => n.Def.Name == "user").Throttle = number;
        }
        else dynamo = Beside(sim, new("small dynamo", 1, NetworkPortDef.Out(PlantKit.Power, 1)), 3);
        if (dynamo != null) dynamo.Enabled = false;
        Until(sim, () => source.TotalCycles > 0, 6 * 610);
        int refused = 0;
        for (int t = 0; t < 14_400; t++)
        {
            if (dynamo != null) dynamo.Enabled = t % 900 < number;
            if (filler != null) filler.Enabled = t % 1800 < 6;
            sim.Step();
            if (!sim.Hoists.CanGo(h, 1, 0)) refused++;
        }
        output.WriteLine($"refused for {refused} of 14400 ticks");
        Assert.Equal(0, refused);
    }

    /// <summary>Its coal is at an end, and it takes long to come to rest: it turns, but there will be no next cycle.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(30)]
    public void OneThatRunsDownWithoutFuelGivesNothingMore(int period)
    {
        var (sim, h, _, _) = Electric(600);
        var nets = sim.Networks;
        nets.RemoveNode(nets.Nodes.Single(n => n.Def.Name == "source"));
        var coal = new Coal { Left = 50 };
        nets.Environment = coal;
        var burner = Beside(sim, new("burner", 1, NetworkPortDef.Intake("coal", 1), NetworkPortDef.Out(PlantKit.Power, 1)) { Period = period, Falls = 400 }, 2);
        Run(sim, 6);
        for (int i = 0; coal.Left > 0 || burner.Level(0) > 0; i++)
        {
            Assert.True(i < 12_000 && sim.Hoists.CanGo(h, 1, 0), $"{i}");
            sim.Step();
        }
        int last = 0;
        for (int t = 1; t <= 6000; t++)
        {
            sim.Step();
            if (sim.Hoists.CanGo(h, 1, 0)) last = t;
        }
        output.WriteLine($"yes until tick {last}, it turns at {burner.Speed} of 1000");
        Assert.InRange(last, 48, 72);
    }

    private sealed class Coal : INetworkEnvironment
    {
        public int Left;
        public int Take(Int3 cell, NetworkMediumDef medium, int max)
        {
            int taken = Math.Min(Left, max);
            Left -= taken;
            return taken;
        }
        public int Emit(Int3 cell, NetworkMediumDef medium, int amount) => 0;
    }

    /// <summary>The slow one gave and goes off. What stays is quicker and gives nothing: that keeps nothing up either.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(30)]
    public void NorDoesAQuickOneThatGivesNothing(int period)
    {
        var (sim, h, _, source) = Electric(600);
        Beside(sim, new("idle", 1, NetworkPortDef.Intake("coal", 1), NetworkPortDef.Out(PlantKit.Power, 1)) { Period = period }, 3);
        Until(sim, () => source.TotalCycles > 0, 6 * 610);
        Run(sim, 6);
        source.Enabled = false;
        int last = 0;
        for (int t = 1; t <= 6000; t++)
        {
            sim.Step();
            if (sim.Hoists.CanGo(h, 1, 0)) last = t;
        }
        output.WriteLine($"yes until tick {last}");
        Assert.InRange(last, 48, 66);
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
