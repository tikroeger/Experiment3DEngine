using Sim;
using Xunit.Abstractions;

namespace Sim.Tests;

public class FaultTests(ITestOutputHelper output)
{
    /// <summary>A steam pump with steam at a pressure, a water supply that can be cut, and something to push against.</summary>
    internal static (NetworkSim Net, NetworkNode Pump, NetworkNode Steam, NetworkNode Water, NetworkNode Away) Pump(int steam = 400, int against = 0)
    {
        var net = new NetworkSim();
        PlantKit.AddTo(net.Catalog);
        ushort pipe = net.Catalog.KindId("wrapped_steam_pipe"), water = net.Catalog.KindId("water_pipe");
        foreach (var c in new Int3[] { new(0, 0, -1), new(0, 0, -2) }) net.AddSegment(c, pipe);
        foreach (var c in new Int3[] { new(-1, 0, 0), new(-2, 0, 0), new(1, 0, 0), new(2, 0, 0) }) net.AddSegment(c, water);
        var source = net.AddNode(new NetworkNodeDef("source", 40, NetworkPortDef.Out("steam", 1) with { UpTo = steam }), new(0, 0, -2));
        var well = net.AddNode(new NetworkNodeDef("supply", 40, NetworkPortDef.Out("water", 1) with { UpTo = 100 }), new(-2, 0, 0));
        var away = net.AddNode(new NetworkNodeDef("away", 40, NetworkPortDef.In("water", 1) with { From = against }), new(2, 0, 0));
        var pump = net.AddNode(net.Catalog.Nodes.First(n => n.Name == "steam_pump"), default);
        return (net, pump, source, well, away);
    }

    private static double PerSecond(NetworkSim net, NetworkNode pump, int steps = 100)
    {
        long before = pump.TotalCycles;
        for (int i = 0; i < steps; i++) net.Step();
        return (pump.TotalCycles - before) * 10.0 / steps / PlantKit.SteamPumpStroke;
    }

    /// <summary>What it has to do sets its speed: that is what one listens to.</summary>
    [Fact]
    public void ASteamPumpGoesSlowerWithLessSteamAndMorePressureAndRacesWithoutWater()
    {
        double Healthy(int steam, int against)
        {
            var (net, pump, _, _, _) = Pump(steam, against);
            PerSecond(net, pump);
            return PerSecond(net, pump);
        }
        double good = Healthy(400, 0), weak = Healthy(200, 0), labouring = Healthy(400, 550), stuck = Healthy(200, 550);
        output.WriteLine($"strokes a second: in good order {good:0.00}, weak steam {weak:0.00}, against 5.5 bar {labouring:0.00}, both {stuck:0.00}");
        Assert.InRange(good, 0.9, 1.2);
        Assert.InRange(weak, good * 0.4, good * 0.6);
        Assert.InRange(labouring, good * 0.3, good * 0.75);
        Assert.Equal(0, stuck);

        var (n, p, _, water, _) = Pump();
        PerSecond(n, p);
        Assert.InRange(p.RunsEmpty, 0, 50);
        water.Enabled = false;
        int until = 0;
        while (p.RunsEmpty < 300 && until < 100) { n.Step(); until++; }
        Assert.InRange(until, 3, 60); // the chamber and the pipe run dry first
        PerSecond(n, p);
        Assert.InRange(PerSecond(n, p), good * 1.4, 2);
        Assert.Equal((1000, 0), (p.RunsEmpty, p.Flow(2)));
        water.Enabled = true;
        PerSecond(n, p);
        Assert.Equal(good, PerSecond(n, p), 0.06);

        // Its steam valve, and the reserve it has.
        p.Opening = 500;
        PerSecond(n, p);
        Assert.Equal(good / 2, PerSecond(n, p), 0.06);
        p.Opening = 1000;
        Assert.InRange(n.CouldRun(p), 550, 620);
    }

    /// <summary>Not a unit of water or heat is lost in it, and what it pumps does not get the heat of the steam.</summary>
    [Fact]
    public void ASteamPumpKeepsTheBooks()
    {
        var (net, pump, _, water, _) = Pump(against: 300);
        net.KeepsBooks = true;
        for (int i = 0; i < 1500; i++)
        {
            if (i is 500 or 900) water.Enabled = !water.Enabled;
            net.Step();
            var b = net.HeatBooks;
            Assert.Equal(b.Held, b.Fired + b.Brought - b.Worked - b.ToRooms - b.Vented);
        }
        var book = net.BookOf(pump);
        Assert.True(book.Worked > 0 && book.Away > 8 * book.Worked, $"{book}");
        Assert.InRange(net.StateAt(new(2, 0, 0), net.Catalog.KindId("water_pipe")).Celsius, 15, 25);
    }

    [Fact]
    public void ARamWithoutItsPortsIsRefused()
    {
        var c = new NetworkCatalog();
        PlantKit.AddTo(c);
        foreach (var ram in new NetworkRamDef[] { new(0, 0, 2), new(0, 2, 1), new(0, 1, 3), new(0, 1, 7), new(1, 0, 2), new(0, 1, 2) { Loaded = 0 } })
            Assert.Throws<ArgumentException>(() => c.AddNode(PlantKit.SteamPump("odd") with { Ram = ram }));
    }

    /// <summary>A boiler that is kept at a pressure, a steam valve (shut) and a cold pipe behind it.</summary>
    internal static (Simulation Sim, Entity Valve) Joint(int pressure = 500, int pipe = 8, Action<Simulation>? faults = null)
    {
        var sim = PlantBuildTests.Yard();
        (faults ?? PlantFaults.AddTo)(sim);
        for (int x = 2; x <= 4; x++) sim.Networks.AddSegment(new(x, 2, 5), sim.Networks.Catalog.KindId("wrapped_steam_pipe"));
        sim.Networks.AddNode(new NetworkNodeDef("source", 300, NetworkPortDef.Out("steam", 1) with { UpTo = pressure }), new(2, 2, 5)).Name = "source";
        sim.Networks.AddNode(new NetworkNodeDef("glow", 200, NetworkPortDef.Out("heat", 1) with { UpTo = 165 }), new(3, 2, 5));
        sim.Networks.AddNode(new NetworkNodeDef("drain", 200, NetworkPortDef.In("water", 1)), new(4, 2, 5));
        var valve = PlantBuildTests.Put(sim, "steam_valve", new(5, 2, 5));
        for (int x = 6; x < 6 + pipe; x++) sim.Networks.AddSegment(new(x, 2, 5), sim.Networks.Catalog.KindId("wrapped_steam_pipe"));
        sim.Steps(100);
        return (sim, valve);
    }

    private const string Leaking = "leaking_joint", Dry = "dry_bearing";

    private static void Open(Simulation sim, Entity valve, int by, int every, int steps)
    {
        var node = sim.Machines.Of(valve)!.Node!;
        for (int i = 0; i < steps; i++)
        {
            if (i % every == 0) node.Opening += by;
            sim.Steps(1);
        }
    }

    /// <summary>Silent is not mended: the news that nothing can be heard any more comes with the first unit of the job, and that it is mended with the last. Who stops in between has not cured anything.</summary>
    [Fact]
    public void AFaultIsMendedWhenTheJobIsDoneAndNotWhenItFallsSilent()
    {
        var sim = PlantBuildTests.Yard();
        PlantFaults.AddTo(sim);
        var faults = sim.Machines.Faults;
        faults.Add(new FaultDef("loose nut") { On = new[] { "generator" }, MendPerUnit = 50, MendCost = new(2, 2), Breaks = true });
        var dynamo = PlantBuildTests.Put(sim, "generator", new(5, 1, 5));
        var fitter = sim.Spawn("fitter", new(7, 1, 7));
        long start = 0;
        var told = new List<(string What, double After)>();
        faults.StageChanged += (_, f, before, now) => { if (f.Name == "loose nut") told.Add(($"{before}-{now}", (sim.Tick - start) / 60.0)); };
        faults.Mended += (m, f) => told.Add(($"{m.Entity!.Def.Name} {f.Name} mended", (sim.Tick - start) / 60.0));
        Assert.True(faults.Set(dynamo, "loose nut", 240));
        start = sim.Tick;
        Assert.True(sim.OrderWork(fitter, JobNames.Mend, dynamo, data: "loose nut"));
        for (int i = 0; i < 1800 && told.Count < 3; i++) sim.Step();
        Assert.Equal(new[] { "None-Heard", "Heard-None", "generator loose nut mended" }, told.Select(t => t.What));
        Assert.InRange(told[2].After - told[1].After, 7.9, 8.2); // 240, 190, 140, 90, 40, 0: four more of 2 s
        Assert.Equal(0, faults.Value(dynamo, "loose nut"));

        told.Clear();
        Assert.True(faults.Set(dynamo, "loose nut", 90)); // never heard
        Assert.Equal(90, faults.Mend(dynamo, "loose nut", 1000));
        Assert.Equal(new[] { "generator loose nut mended" }, told.Select(t => t.What));
        Assert.Equal(0, faults.Mend(dynamo, "loose nut", 1000)); // nothing to mend, no news
        Assert.True(faults.Set(dynamo, "loose nut", 90) && faults.Set(dynamo, "loose nut", 0)); // set and not mended
        Assert.Single(told);

        told.Clear();
        Assert.True(faults.Set(dynamo, "loose nut", 1000));
        Assert.True(sim.Machines.Of(dynamo)!.Broken);
        Assert.True(sim.Machines.Mend(dynamo, 100_000) > 0); // the repair does away with what broke it
        Assert.Equal(new[] { "None-Broken", "Broken-None", "generator loose nut mended" }, told.Select(t => t.What));
    }

    [Fact]
    public void AValveOpenedFastIntoAColdPipeStartsALeakThatGrowsAndOneOpenedSlowlyDoesNot()
    {
        var (gentle, good) = Joint();
        var faults = gentle.Machines.Faults;
        Assert.Equal(0, faults.Warmth(good));
        Open(gentle, good, 200, 1, 1);
        gentle.Steps(230);
        Assert.Equal(1000, faults.Warmth(good));
        Open(gentle, good, 200, 10, 300);
        gentle.Steps(6000);
        Assert.Equal((0, 0), (faults.Value(good, Leaking), gentle.Machines.Of(good)!.Node!.Leaking));

        var (rash, bad) = Joint();
        faults = rash.Machines.Faults;
        var told = new List<string>();
        faults.StageChanged += (m, f, before, now) => told.Add($"{m.Entity!.Def.Name} {f.Name} {before}-{now}");
        Open(rash, bad, 1000, 1, 250);
        int begun = faults.Value(bad, Leaking);
        output.WriteLine($"opened at once: {begun} after 25 s");
        Assert.InRange(begun, 220, 350);
        Assert.Equal(new[] { "steam_valve leaking_joint None-Heard" }, told);
        rash.Steps(1200);
        int later = faults.Value(bad, Leaking);
        Assert.InRange(later, begun + 30, begun + 120); // by itself, slowly
        var node = rash.Machines.Of(bad)!.Node!;
        long out0 = rash.Networks.Ledger("steam").Leaked;
        rash.Steps(100);
        output.WriteLine($"{later} two minutes later, {(rash.Networks.Ledger("steam").Leaked - out0) / 100.0} units of steam a step at {rash.Networks.Reading(node, 1)}");
        Assert.InRange(rash.Networks.Ledger("steam").Leaked - out0, 100, 300);
        Assert.True(rash.World.TotalGasFine(rash.World.Materials.Id("steam")) > 0);
        var b = rash.Networks.HeatBooks;
        Assert.Equal(b.Held, b.Fired + b.Brought - b.Worked - b.ToRooms - b.Vented);

        // Shut, it stops hissing once the pipe is empty, grows no more, and only then can be tightened.
        var fitter = rash.Spawn("fitter", new(5, 1, 8));
        Assert.True(rash.OrderWork(fitter, JobNames.Mend, bad, data: Leaking));
        for (int i = 0; i < 1200 && fitter.Job != null; i++) rash.Step();
        Assert.True(faults.Value(bad, Leaking) >= later, "mended under steam");
        node.Opening = 0;
        for (int i = 0; i < 3000 && rash.Networks.Reading(node, 1) > 20; i++) rash.Steps(1);
        Assert.Equal(0, rash.Networks.Reading(node, 1) / 21);
        int shut = faults.Value(bad, Leaking);
        rash.Steps(300);
        Assert.Equal(shut, faults.Value(bad, Leaking));
        Assert.True(rash.OrderWork(fitter, JobNames.Mend, bad, data: Leaking));
        for (int i = 0; i < 6000 && fitter.Job != null; i++) rash.Step();
        Assert.Equal((0, "steam_valve leaking_joint Heard-None"), (faults.Value(bad, Leaking), told[^1]));
        Assert.Equal(Reason.NothingToDo, rash.OrderWork(fitter, JobNames.Mend, bad, data: Leaking).Why);
    }

    /// <summary>A dry bearing makes the engine work for nothing, slows it and at last stops it for good, with time enough to notice.</summary>
    [Fact]
    public void ABearingRunsDryCostsSteamAndSeizes()
    {
        (long Steam, int Speed) Try(int dry)
        {
            var site = PlantSite.Finished();
            site.Sim.Machines.Faults.Add(PlantFaults.DryBearing);
            site.Run(60);
            var engine = site.Named("engine");
            Assert.True(site.Sim.Machines.Faults.Set(engine, Dry, dry));
            var node = site.Sim.Machines.Of(engine)!.Node!;
            site.Run(20);
            long before = node.TotalCycles;
            site.Run(20);
            var b = site.Sim.Networks.HeatBooks;
            Assert.Equal(b.Held, b.Fired + b.Brought - b.Worked - b.ToRooms - b.Vented);
            return (node.TotalCycles - before, site.Sim.Networks.Reading(node, 1));
        }
        var (good, half) = (Try(0), Try(600));
        output.WriteLine($"good: {good}, half dry: {half}");
        Assert.True(half.Steam > good.Steam * 5 / 4, $"{good} {half}");

        var plant = PlantSite.Finished();
        var sim = plant.Sim;
        sim.Machines.Faults.Add(PlantFaults.DryBearing);
        plant.Run(60);
        var (e, faults) = (plant.Named("engine"), sim.Machines.Faults);
        Assert.InRange(faults.Value(e, Dry), 3, 12);
        faults.Set(e, Dry, 195);
        var at = new Dictionary<FaultStage, long>();
        faults.StageChanged += (m, _, _, now) => { if (m.Entity == e) at[now] = sim.Tick; };
        for (int i = 0; i < 4000 && !at.ContainsKey(FaultStage.Broken); i++)
        {
            if (i % 60 == 0) sim.Machines.Put(plant.Named("coal"), sim.World.EntityDefs["coal"], 50); // enough for an hour
            plant.Run(1);
        }
        output.WriteLine(string.Join(", ", at.Select(x => $"{x.Key} after {(x.Value - at[FaultStage.Heard]) / 60} s")));
        Assert.True(at[FaultStage.Seen] - at[FaultStage.Heard] >= 60 * 60 && at[FaultStage.Broken] - at[FaultStage.Seen] >= 60 * 60);
        Assert.Equal(MachineStatus.Broken, sim.Machines.Of(e)!.Status);
        plant.Run(5);
        Assert.Equal(1000, faults.Value(e, Dry));

        sim.Machines.Mend(e, 1000);
        Assert.Equal((0, FaultStage.None), (faults.Value(e, Dry), faults.Of(e).Single().Stage));
        Assert.Equal(0, sim.Machines.Of(e)!.Node!.Slowed);
    }

    [Fact]
    public void AMachineThatIsSlowedRunsSlowerAndThenAsBefore()
    {
        var sim = PlantBuildTests.Yard();
        PlantFaults.AddTo(sim);
        var pump = PlantBuildTests.Put(sim, "generator", new(5, 1, 5));
        sim.Networks.AddNode(new NetworkNodeDef("motor", 1, NetworkPortDef.Out("rotation", 200) with { UpTo = 300 }), new(5, 1, 5));
        sim.Networks.AddNode(NetworkNodeDef.Load("lamps", "power", 100), new(5, 1, 5));
        sim.Steps(200);
        var node = sim.Machines.Of(pump)!.Node!;
        long Ran() { long before = node.TotalCycles; sim.Steps(100); return node.TotalCycles - before; }
        long whole = Ran();
        sim.Machines.Faults.Set(pump, Dry, 500);
        Assert.InRange(Ran(), whole * 6 / 10, whole * 9 / 10); // slower itself, and so is the shaft
        sim.Machines.Faults.Set(pump, Dry, 0);
        Ran();
        Assert.Equal(whole, Ran(), 60d);
    }

    [Fact]
    public void AFaultNobodyCouldHearInTimeIsRefused()
    {
        var sim = PlantBuildTests.Yard();
        var faults = sim.Machines.Faults;
        FaultDef Of(params FaultCause[] causes) => new("x") { On = new[] { "engine" }, Causes = causes };
        Assert.Throws<ArgumentException>(() => faults.Add(Of(FaultCause.Running(0.5))));
        Assert.Throws<ArgumentException>(() => faults.Add(Of(FaultCause.Running(1), FaultCause.Always(1))));
        Assert.Throws<ArgumentException>(() => faults.Add(Of(FaultCause.Reading(NetworkQuantity.Pressure, 7, 0, 10, 10))));
        Assert.Throws<ArgumentException>(() => faults.Add(Of(FaultCause.Always(5)) with { On = new[] { "no such machine" } }));
        faults.Add(Of(FaultCause.Running(1), FaultCause.Running(0.01) with { UpTo = 200 }));
        faults.Add(Of(FaultCause.Running(0.5)) with { Name = "y", Sudden = true });
        Assert.Throws<ArgumentException>(() => faults.Add(new FaultDef("y") { On = new[] { "engine" } }));
        foreach (var def in PlantFaults.All) Assert.True(MachineFaults.Warning(def) >= MachineFaults.LeastWarning);
        output.WriteLine(string.Join(", ", PlantFaults.All.Select(d => $"{d.Name}: {MachineFaults.Warning(d):0} s")));
    }

    [Fact]
    public void ItGoesOnFromAFileAsIfNothingHadBeenAlsoIfTheFaultsAreDefinedAfterwards()
    {
        var (sim, valve) = Joint();
        Open(sim, valve, 1000, 1, 90); // half warm, and leaking
        var pump = PlantBuildTests.Put(sim, "steam_pump", new(12, 1, 5));
        sim.Networks.AddSegment(new(12, 1, 4), sim.Networks.Catalog.KindId("wrapped_steam_pipe"));
        sim.Machines.Faults.Set(pump, Dry, 400);
        sim.Steps(37);
        byte[] file = PlantWorld.Bytes(sim);
        foreach (bool late in new[] { false, true })
        {
            var twin = PlantBuildTests.Yard();
            if (!late) PlantFaults.AddTo(twin);
            WorldSerializer.LoadInto(twin.World, new MemoryStream(file));
            if (late) PlantFaults.AddTo(twin);
            foreach (var def in sim.Networks.Catalog.Nodes) if (!twin.Networks.Catalog.TryNode(def.Name, out _)) twin.Networks.Catalog.AddNode(def);
            Assert.Equal(file, PlantWorld.Bytes(twin));
            var (a, b) = (sim, twin);
            if (!late) continue;
            for (int i = 0; i < 20; i++)
            {
                a.Steps(25);
                b.Steps(25);
                PlantWorld.Same(a, b);
            }
            Assert.True(b.Machines.Faults.Value(b.Entities.Get(valve.Id)!, Leaking) > 200);
        }

        // A game that no longer knows them keeps what the file says, and nothing ails anybody.
        var other = PlantBuildTests.Yard();
        WorldSerializer.LoadInto(other.World, new MemoryStream(file));
        foreach (var def in sim.Networks.Catalog.Nodes) if (!other.Networks.Catalog.TryNode(def.Name, out _)) other.Networks.Catalog.AddNode(def);
        other.Steps(10);
        Assert.Equal((0, 0), (other.Machines.Faults.Value(other.Entities.Get(pump.Id)!, Dry), other.Machines.Of(other.Entities.Get(pump.Id)!)!.Node!.Slowed));
        PlantFaults.AddTo(other);
        Assert.Equal(sim.Machines.Faults.DefOf(Dry), other.Machines.Faults.DefOf(Dry)! with { On = sim.Machines.Faults.DefOf(Dry)!.On, Causes = sim.Machines.Faults.DefOf(Dry)!.Causes });
        Assert.InRange(other.Machines.Faults.Value(other.Entities.Get(pump.Id)!, Dry), 400, 410);
    }

    [Fact]
    public void WithoutAnyFaultThereIsNothingOfItInTheFile()
    {
        var sim = PlantBuildTests.Yard();
        PlantBuildTests.Put(sim, "engine", new(5, 1, 5));
        sim.Steps(20);
        Assert.DoesNotContain(sim.World.CollectState(), b => b.Key == "machines.faults");
        PlantFaults.AddTo(sim);
        sim.Steps(20);
        Assert.DoesNotContain(sim.World.CollectState(), b => b.Key == "machines.faults");
    }

    [Fact]
    public void ADamagedBlockIsRefusedBeforeAnythingChanges()
    {
        var (sim, valve) = Joint();
        Open(sim, valve, 1000, 1, 120);
        var pump = PlantBuildTests.Put(sim, "steam_pump", new(12, 1, 5));
        sim.Machines.Faults.Set(pump, Dry, 700);
        Assert.True(sim.Building.TakeDown(new[] { sim.Building.ThingOf(pump)! }).Ok);
        byte[] block = sim.World.CollectState().Single(b => b.Key == "machines.faults").Bytes;
        for (int cut = 0; cut < block.Length; cut++) Try(block[..cut], mustFail: true);
        for (int at = 0; at < block.Length; at++)
            for (int bit = 0; bit < 8; bit++)
            {
                var bad = (byte[])block.Clone();
                bad[at] ^= (byte)(1 << bit);
                Try(bad, mustFail: false);
            }

        static void Try(byte[] bytes, bool mustFail)
        {
            using var r = new BinaryReader(new MemoryStream(bytes));
            try
            {
                MachineFaults.Check(r);
                Assert.False(mustFail);
            }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException or ArgumentException or FormatException) { }
        }
    }

    [Fact]
    public void MovedOrTakenDownAndPutBackItIsNoBetter()
    {
        var sim = PlantBuildTests.Yard();
        PlantFaults.AddTo(sim);
        var pump = PlantBuildTests.Put(sim, "steam_pump", new(12, 1, 5));
        sim.Machines.Faults.Set(pump, Dry, 700);
        Assert.True(sim.Entities.PlaceInCells(pump, new(8, 1, 8), 1));
        Assert.Equal((700, 210), (sim.Machines.Faults.Value(pump, Dry), sim.Machines.Of(pump)!.Node!.Slowed));

        Assert.True(sim.Building.TakeDown(new[] { sim.Building.ThingOf(pump)! }).Ok);
        sim.Steps(3);
        var file = PlantWorld.Bytes(sim);
        var twin = PlantBuildTests.Yard();
        PlantFaults.AddTo(twin);
        WorldSerializer.LoadInto(twin.World, new MemoryStream(file));
        foreach (var s in new[] { sim, twin })
        {
            Assert.True(s.Building.Undo().IsNone);
            var again = s.Entities.All.Single(e => e.Def.Name == "steam_pump");
            Assert.Equal((700, 210), (s.Machines.Faults.Value(again, Dry), s.Machines.Of(again)!.Node!.Slowed));
        }
        // A new one is a new one.
        var other = PlantBuildTests.Put(sim, "steam_pump", new(15, 1, 5));
        Assert.Equal(0, sim.Machines.Faults.Value(other, Dry));
    }

    [Fact]
    public void RulesHearOfItAndAskForIt()
    {
        var sim = PlantBuildTests.Yard();
        PlantFaults.AddTo(sim);
        var pump = PlantBuildTests.Put(sim, "steam_pump", new(12, 1, 5));
        pump.Set("name", "old_faithful");
        var scenario = new Scenarios.Scenario(sim);
        var heard = new List<string>();
        scenario.EventRaised += e => { if (e.Name.EndsWith(".fault")) heard.Add($"{e.Name} {e.Text} {e.Value}"); };
        var worn = Scenarios.Condition.Parse("fault('old_faithful', 'dry_bearing') >= 500", scenario);
        Assert.False(worn.Holds(scenario));
        sim.Machines.Faults.Set(pump, Dry, 600);
        sim.Steps(2);
        Assert.True(worn.Holds(scenario));
        Assert.Equal(new[] { "old_faithful.fault dry_bearing 2" }, heard);
        Assert.ThrowsAny<Exception>(() => Scenarios.Condition.Parse("fault('old_faithful', 'measles') > 0", scenario));
    }
}
