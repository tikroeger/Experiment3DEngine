using Sim;
using Xunit;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>Dirt and wear: what makes a plant worse while it runs, and what puts it right.</summary>
public class WearTests(ITestOutputHelper output)
{
    /// <summary>A Lancashire boiler in a yard, with coal without end, a chimney, and a tap for its steam.</summary>
    private sealed class Works
    {
        public readonly Simulation Sim = PlantBuildTests.Yard();
        public readonly Entity Boiler;
        public readonly NetworkNode Fire;
        public readonly ushort Kind, Flue;
        public readonly Int3 End;
        private long _coal;

        public Works(int celsius = 150)
        {
            PlantMachines.AddTo(Sim, works: true);
            PlantFaults.AddTo(Sim);
            Sim.Building.Funds = null;
            Kind = Sim.Networks.Catalog.KindId("lancashire_boiler");
            Flue = Sim.Networks.Catalog.KindId("flue");
            Boiler = PlantBuildTests.Put(Sim, "lancashire_boiler", new(10, 1, 10));
            End = Sim.Building.Connections("lancashire_boiler", Boiler.Cell).First(c => c.Kind == "flue").Beyond;
            Sim.Networks.AddSegment(End, Flue);
            Sim.Networks.AddNode(PlantKit.Chimney("stack", 9, 10_000), End + new Int3(1, 0, 0));
            Sim.Networks.Put(Boiler.Cell, Kind, "water", 4500, celsius);
            // Who uses the steam, and gives the water back.
            Sim.Networks.AddNode(new NetworkNodeDef("town", 20_000, NetworkPortDef.In("heat", 1) with { From = 150, Full = 170 }), Boiler.Cell);
            Fire = Sim.Machines.Of(Boiler)!.Node!;
        }

        public void Run(double seconds)
        {
            for (int i = 0; i < seconds * 10; i++)
            {
                int before = Fire.Level(0);
                Fire.Add(0, 1000);
                _coal += Fire.Level(0) - before;
                Sim.Networks.Step();
            }
        }

        /// <summary>Heat that got into the water for a unit of coal.</summary>
        public double Yield(double seconds = 60)
        {
            int heat = Fire.Def.Fire!.Heat;
            long made = 0, coal = _coal;
            for (int i = 0; i < seconds * 10; i++) { Run(0.1); made -= Fire.Flow(heat); }
            return made / (double)Math.Max(1, _coal - coal);
        }

        public float Hot => Sim.Networks.StateAt(End, Flue).Celsius;
        public override string ToString() => $"air {Fire.Air}, smoke {Fire.Smoke}, flue {Hot:0} °C";
    }

    [Fact]
    public void ScaleSendsTheHeatUpTheChimneyAndIsChippedOffColdOnly()
    {
        var clean = new Works();
        var bad = new Works();
        var faults = bad.Sim.Machines.Faults;
        faults.Set(bad.Boiler, "scale", 1000);
        clean.Run(60);
        bad.Run(60);
        var (well, ill) = (clean.Yield(), bad.Yield());
        output.WriteLine($"clean {well:0}, {clean}; scale {ill:0}, {bad}");
        Assert.InRange(ill / well, 0.45, 0.65);
        Assert.True(bad.Hot > clean.Hot + 60);
        var b = bad.Sim.Networks.HeatBooks;
        Assert.Equal(b.Held, b.Fired + b.Brought - b.Worked - b.ToRooms - b.Vented);
        var machine = bad.Sim.Machines.Of(bad.Boiler)!;
        Assert.Equal(MachineReason.Running, faults.WhyNotMend(machine, "scale"));
        bad.Fire.Enabled = false;
        for (int i = 0; i < 200; i++) bad.Sim.Networks.Step();
        Assert.Equal(MachineReason.TooHot, faults.WhyNotMend(machine, "scale"));
        var cold = new Works(40);
        cold.Sim.Machines.Faults.Set(cold.Boiler, "scale", 1000);
        Assert.True(cold.Sim.Machines.Faults.WhyNotMend(cold.Sim.Machines.Of(cold.Boiler)!, "scale").IsNone);
    }

    [Fact]
    public void AChokedGrateStarvesTheFireThoughTheChimneyDrawsAsEver()
    {
        var works = new Works();
        works.Run(60);
        int air = works.Fire.Air;
        double well = works.Yield();
        string before = works.ToString();
        works.Sim.Machines.Faults.Set(works.Boiler, "choked_grate", 1000);
        works.Run(60);
        double ill = works.Yield();
        output.WriteLine($"clean {well:0}, {before}; choked {ill:0}, {works}");
        Assert.True(works.Fire.Air < air / 2 && works.Fire.Smoke > 150);
        Assert.True(ill < well * 0.85);
        works.Sim.Machines.Faults.Set(works.Boiler, "choked_grate", 0);
        works.Run(60);
        Assert.InRange(works.Fire.Air, air * 0.9, air * 1.1);
    }

    [Fact]
    public void EveryFaultComesByItselfInTheTimeItSaysAndIsHeardLongBefore()
    {
        var works = new Works();
        var heard = new List<string>();
        works.Sim.Machines.Faults.StageNoted = (_, def, stage) => heard.Add($"{def.Name} {stage}");
        for (int i = 0; i < 60 * 60 * 9; i++)
        {
            works.Fire.Add(0, 1000);
            works.Sim.Step();
        }
        var faults = works.Sim.Machines.Faults;
        output.WriteLine($"after nine minutes: clinker {faults.Value(works.Boiler, "choked_grate")}, scale {faults.Value(works.Boiler, "scale")}; {string.Join(", ", heard)}");
        Assert.InRange(faults.Value(works.Boiler, "choked_grate"), 350, 560);
        Assert.InRange(faults.Value(works.Boiler, "scale"), 10, 40);
        Assert.Equal(new[] { "choked_grate Heard" }, heard);
    }

    [Fact]
    public void SootKeepsTheHeatFromTheFeedWaterAndAKnockCostsSteam()
    {
        // An economiser between a flue that is kept hot and a pipe that is kept cold.
        long Saved(int soot)
        {
            var sim = PlantBuildTests.Yard();
            PlantMachines.AddTo(sim, works: true);
            PlantFaults.AddTo(sim);
            sim.Building.Funds = null;
            var nets = sim.Networks;
            ushort flue = nets.Catalog.KindId("flue"), water = nets.Catalog.KindId("water_pipe");
            var it = PlantBuildTests.Put(sim, "economiser", new(10, 1, 10));
            nets.AddSegment(new(9, 1, 10), flue);
            nets.AddSegment(new(11, 1, 10), water);
            nets.Put(new(11, 1, 10), water, "water", 30, 15);
            nets.AddNode(new NetworkNodeDef("smoke", 5000, NetworkPortDef.Out("heat", 1) with { UpTo = 300 }), new(9, 1, 10));
            var feed = nets.AddNode(new NetworkNodeDef("feed", 5000, NetworkPortDef.In("heat", 1) with { From = 20, Full = 30 }), new(11, 1, 10));
            sim.Machines.Faults.Set(it, "soot", soot);
            long gained = 0;
            for (int i = 0; i < 600; i++) { nets.Step(); if (i >= 300) gained += feed.Flow(0); }
            return gained / 300;
        }
        long clean = Saved(0), half = Saved(500), black = Saved(1000);
        output.WriteLine($"clean tubes save {clean} a step, half sooted {half}, black {black}");
        Assert.InRange(half / (double)clean, 0.6, 0.7);
        Assert.InRange(black / (double)clean, 0.25, 0.35);

        var engines = new[] { 0, 1000 }.Select(ill =>
        {
            var house = new VacuumTests.House("slide_engine", net: Fresh());
            house.Net.SetAiling(house.Engine, 0, 0, 0, 0, wasted: PlantFaults.Knock.Wastes * ill / 1000);
            house.Run(1500);
            var (work, steam) = house.Measure();
            return work / steam;
        }).ToArray();
        output.WriteLine($"work for a unit of steam {engines[0]:0.00}, with a knock {engines[1]:0.00}");
        Assert.InRange(engines[1] / engines[0], 0.78, 0.92);

        static NetworkSim Fresh()
        {
            var made = new NetworkSim();
            PlantKit.AddWorksTo(made.Catalog);
            return made;
        }
    }

    [Fact]
    public void ADynamoMayBeOverloadedForAWhileAndCoolsDownAgain()
    {
        var sim = PlantBuildTests.Yard();
        PlantMachines.AddTo(sim, works: true);
        PlantFaults.AddTo(sim);
        sim.Building.Funds = null;
        var nets = sim.Networks;
        var it = PlantBuildTests.Put(sim, "generator", new(10, 1, 10));
        var node = sim.Machines.Of(it)!.Node!;
        for (int p = 0; p < 2; p++)
        {
            var at = node.Cell + node.Def.Ports[p].Offset;
            ushort kind = nets.Catalog.KindId(p == 0 ? "shaft" : "wire");
            if (nets.NetworkAt(at, kind) < 0) nets.AddSegment(at, kind);
            nets.AddNode(p == 0 ? new NetworkNodeDef("motor", 400, NetworkPortDef.Out("rotation", 1) with { UpTo = 300, Flywheel = 5000 }) : PlantKit.Demand("line", "power", 100), at);
        }
        var line = nets.Nodes.First(n => n.Def.Name == "line");
        var faults = sim.Machines.Faults;
        var told = new List<FaultStage>();
        faults.StageNoted = (_, def, stage) => { if (def.Name == "hot_windings") told.Add(stage); };
        int Hot(double minutes)
        {
            for (int i = 0; i < minutes * 3600; i++) sim.Step();
            return faults.Value(it, "hot_windings");
        }
        line.Opening = 300; // 30 of the 40 it can
        Assert.Equal(0, Hot(2));
        line.Opening = 1000;
        int after = Hot(2);
        output.WriteLine($"gives {node.Satisfied}, after two minutes {after}");
        Assert.InRange(after, 420, 580);
        line.Opening = 300;
        Assert.InRange(Hot(1), after - 200, after - 130);
        Assert.Equal(0, Hot(4));
        Assert.Equal(new[] { FaultStage.Heard, FaultStage.None }, told.Where(s => s != FaultStage.Seen).Distinct());
        line.Opening = 1000;
        Hot(5);
        Assert.True(sim.Machines.Of(it)!.Broken);
        line.Opening = 0;
        Assert.True(Hot(1) >= 1000 && sim.Machines.Of(it)!.Broken);
    }

    [Fact]
    public void AFaultThatCouldDoNothingIsRefused()
    {
        var sim = PlantBuildTests.Yard();
        PlantMachines.AddTo(sim, works: true);
        var faults = sim.Machines.Faults;
        Assert.Throws<ArgumentException>(() => faults.Add(new FaultDef("odd") { On = new[] { "generator" }, Wastes = 100 }));
        Assert.Throws<ArgumentException>(() => faults.Add(new FaultDef("odd") { On = new[] { "firebox" }, Chokes = 100 }));
        Assert.Throws<ArgumentException>(() => faults.Add(new FaultDef("odd") { On = new[] { "furnace" }, Chokes = 1001 }));
        PlantFaults.AddTo(sim);
        Assert.Equal(PlantFaults.All.Count, faults.Defs.Count);
        // A plant without the later machines has only what its own can have.
        var plain = PlantBuildTests.Yard();
        PlantFaults.AddTo(plain);
        Assert.Equal(new[] { "dry_bearing", "leaking_joint", "hot_windings" }, plain.Machines.Faults.Defs.Select(d => d.Name));
    }
}
