using Xunit.Abstractions;

namespace Sim.Tests;

public class DraughtTests(ITestOutputHelper output)
{
    /// <summary>Furnaces side by side under a boiler that is kept at a pressure, one flue behind them, and a chimney at its end.</summary>
    internal sealed class Row
    {
        public readonly NetworkSim Net;
        public readonly NetworkNode[] Fires;
        public readonly NetworkNode? Chimney;
        public readonly ushort Flue, Boiler;
        public readonly int End;

        public Row(int fires, string? chimney = "chimney", World? world = null, NetworkSim? net = null)
        {
            Net = net ?? new NetworkSim(world);
            PlantKit.AddDraughtTo(Net.Catalog);
            var c = Net.Catalog;
            (Flue, Boiler) = (c.KindId("flue"), c.KindId("boiler"));
            Fires = new NetworkNode[fires];
            for (int i = 0; i < fires; i++)
            {
                Net.AddSegment(new(i, 2, 1), Boiler);
                Net.AddSegment(new(i, 1, 2), Flue);
                Fires[i] = Net.AddNode(Def("furnace"), new(i, 1, 1));
            }
            Net.Put(new(0, 2, 1), Boiler, "water", 250 * fires, 140);
            End = fires + 1;
            Net.AddSegment(new(fires, 1, 2), Flue);
            Net.AddSegment(new(End, 1, 2), Flue);
            // What takes the steam away, so that the boiler never gets too hot for the fire.
            Net.AddNode(new NetworkNodeDef("cooler", 600 * fires, NetworkPortDef.In("heat", 1) with { From = 140, Full = 160 }), new(0, 2, 1));
            if (chimney != null) Chimney = Net.AddNode(Def(chimney), new(End + 1, 1, 2));
            Stoke();
        }

        public NetworkNodeDef Def(string name) => Net.Catalog.Nodes.First(n => n.Name == name);
        public void Stoke() { foreach (var fire in Fires) fire.Add(0, 1000); }
        public NetworkState Smoke => Net.StateAt(new(0, 1, 2), Flue);
        public int Draught => Net.Read(Gauge ??= Net.AddGauge("draught", NetworkQuantity.Draught, new(0, 1, 2), Flue));
        private NetworkGauge? Gauge;
        public void Run(double seconds) { for (int i = 0; i < seconds * 10; i++) { Stoke(); Net.Step(); } }

        /// <summary>Heat that got to the boiler for each unit of coal, over a minute.</summary>
        public double Yield(int fire = 0, int seconds = 60)
        {
            long heat = 0, coal = Fires[fire].TotalCycles;
            for (int i = 0; i < seconds * 10; i++) { Stoke(); Net.Step(); heat -= Fires[fire].Flow(1); }
            return heat / 2.0 / Math.Max(1, Fires[fire].TotalCycles - coal);
        }

        public string Now => $"flue {Smoke.Celsius:0} °C, draught {Draught}, air {string.Join(" ", Fires.Select(f => f.Air))}, pace {Fires[0].Speed}, smoke {Fires[0].Smoke}/{Chimney?.Smoke}";
    }

    private static void Balanced(NetworkSim net)
    {
        var b = net.HeatBooks;
        Assert.Equal(b.Held, b.Fired + b.Brought - b.Worked - b.ToRooms - b.Vented);
    }

    [Fact]
    public void ACoolChimneySmokesUntilItIsWarm()
    {
        var row = new Row(1, "short_chimney");
        row.Run(5);
        output.WriteLine($"after 5 s: {row.Now}");
        Assert.Equal((0, NetworkSim.Smoulders), (row.Draught, row.Fires[0].Air));
        row.Run(25);
        output.WriteLine($"after 30 s: {row.Now}");
        Assert.InRange(row.Fires[0].Air, 700, 1000);
        row.Run(60);
        output.WriteLine($"after 90 s: {row.Now}");
        Assert.InRange(row.Fires[0].Air, 950, 1100);
        Assert.InRange(row.Smoke.Celsius, 250, 450);
        Assert.InRange(row.Fires[0].Smoke, 0, 50);
        Assert.InRange(row.Yield(), 3700, 4200); // as much as a plain firebox makes
        Balanced(row.Net);
    }

    /// <summary>One reads a fire by its chimney: the less air, the blacker, also when it hardly burns any more, and nothing once it is out.</summary>
    [Fact]
    public void TheWorseItBurnsTheBlackerTheSmoke()
    {
        int last = -1;
        foreach (int damper in new[] { 1000, 300, 150, 80, 30 })
        {
            var row = new Row(1, "short_chimney");
            row.Chimney!.Opening = damper;
            row.Run(120);
            var fire = row.Fires[0];
            output.WriteLine($"damper {damper}: {row.Now}");
            Assert.True(fire.Smoke >= last && Math.Abs(row.Chimney.Smoke - fire.Smoke) <= 1, $"{fire.Smoke} after {last}");
            last = fire.Smoke;
        }
        Assert.InRange(last, 600, 1000);
    }

    /// <summary>The trouble of the weaving mill, and what cures it.</summary>
    [Fact]
    public void TwoFiresOnAShortChimneyStarveAndAHigherOneOrAFanHelps()
    {
        double one = Settled(new Row(1, "short_chimney"), out var alone), two = Settled(new Row(2, "short_chimney"), out var both), three = Settled(new Row(3, "short_chimney"), out var crowd);
        Assert.True(both.Fires[0].Air < 900 && both.Fires[0].Smoke > 3 * alone.Fires[0].Smoke);
        Assert.True(crowd.Fires[0].Air < 700 && crowd.Fires[0].Speed < 1000);
        Assert.True(two < one * 0.95 && three < one * 0.85, $"{one} {two} {three}");
        Assert.All(crowd.Fires, f => Assert.Equal(crowd.Fires[0].Air, f.Air));

        var fan = new Row(3, "short_chimney");
        ushort wire = fan.Net.Catalog.KindId("wire");
        // The fan reaches the flue from its other side.
        fan.Net.AddSegment(new(fan.End, 2, 2), fan.Flue);
        fan.Net.AddSegment(new(fan.End + 1, 2, 2), wire);
        fan.Net.AddNode(new NetworkNodeDef("current", 20, NetworkPortDef.Out("power", 1)), new(fan.End + 1, 2, 2));
        var fans = fan.Net.AddNode(fan.Def("electric_flue_fan"), new(fan.End + 1, 2, 2));
        double helped = Settled(fan, out _);
        Assert.True(fans.Speed > 900);
        Assert.InRange(fan.Fires[0].Air, 900, 1500);
        Assert.True(helped > three * 1.1);
        Assert.InRange(Settled(new Row(4), out _), one * 0.98, one * 1.1);

        double Settled(Row row, out Row same)
        {
            row.Run(150);
            double yields = row.Yield();
            output.WriteLine($"{row.Now}: {yields:0}");
            Balanced(row.Net);
            same = row;
            return yields;
        }
    }

    [Fact]
    public void TooMuchDraughtHeatsTheSkyAndTheDamperPutsItRight()
    {
        var row = new Row(1);
        row.Run(150);
        double wild = row.Yield();
        output.WriteLine($"open: {row.Now}: {wild:0}");
        Assert.True(row.Fires[0].Air > 1400);
        // Set as a player would have a regulator do it: open while there is too little draught.
        var gauge = row.Net.AddGauge("on the flue", NetworkQuantity.Draught, new(0, 1, 2), row.Flue);
        row.Net.AddControl(gauge, row.Chimney!, 200, 160);
        row.Run(150);
        double tamed = row.Yield();
        output.WriteLine($"by a regulator: damper {row.Chimney!.Opening}, {row.Now}: {tamed:0}");
        Assert.InRange(row.Fires[0].Air, 1000, 1300);
        Assert.True(tamed > wild * 1.05);
        row.Net.RemoveControl(row.Net.Controls[0]);
        row.Chimney.Opening = 0;
        row.Run(60);
        output.WriteLine($"shut: {row.Now}");
        Assert.Equal((0, NetworkSim.Smoulders), (row.Draught, row.Fires[0].Air));
        Assert.True(row.Yield() < wild / 4);
    }

    [Fact]
    public void AnOpenFireThatIsOutCoolsTheFlueForTheOthersAndSoDoesAHole()
    {
        var row = new Row(2, "short_chimney");
        row.Run(150);
        int with = row.Fires[0].Air;
        row.Fires[1].Remove(0, 1000);
        void Burn(int seconds) { for (int i = 0; i < seconds * 10; i++) { row.Fires[0].Add(0, 1000); row.Net.Step(); } }
        Burn(150);
        output.WriteLine($"one is out, its door open: {row.Now}");
        int open = row.Fires[0].Air;
        float cold = row.Smoke.Celsius;
        row.Fires[1].Opening = 0;
        Burn(150);
        output.WriteLine($"and shut: {row.Now}");
        Assert.True(row.Fires[0].Air > open * 1.15);
        Assert.True(row.Smoke.Celsius > cold + 60);
        row.Net.AddSegment(new(1, 2, 2), row.Flue);
        Burn(100);
        int tight = row.Fires[0].Air;
        row.Net.Damage(new(1, 2, 2), row.Flue, NetworkSim.Broken);
        Burn(100);
        output.WriteLine($"a hole in the flue: {row.Now}");
        Assert.True(row.Fires[0].Air < tight * 0.95);
        Balanced(row.Net);
    }

    [Fact]
    public void AFireWithoutAFlueSmouldersAndSmokesIntoTheRoom()
    {
        var sim = PlantBuildTests.Yard();
        var row = new Row(1, null, sim.World, sim.Networks);
        ushort smoke = sim.World.Materials.Id("smoke");
        row.Run(40);
        int there = SmokeIn();
        output.WriteLine($"{row.Now}; {there} of smoke");
        Assert.True(there > 0);
        Assert.InRange(row.Fires[0].Speed, 200, 400);
        var good = PlantBuildTests.Yard();
        var other = new Row(1, "short_chimney", good.World, good.Networks);
        other.Run(60);
        long before = Out(good);
        other.Run(60);
        Assert.Equal(before, Out(good)); // up the chimney, all of it
        Balanced(row.Net);

        int SmokeIn() => (int)Out(sim);
        long Out(Simulation s) => s.Networks.Ledger("smoke").Emitted;
    }

    [Fact]
    public void AnEconomiserWarmsTheWaterForNothingAndCostsDraught()
    {
        var plain = new Row(4);
        var saves = new Row(4);
        ushort water = saves.Net.Catalog.KindId("water_pipe");
        for (int i = 0; i < 3; i++)
        {
            saves.Net.AddSegment(new(4 + i, 1, 4), water);
            if (i > 0) continue;
            saves.Net.AddSegment(new(4, 1, 3), saves.Flue);
        }
        saves.Net.AddSegment(new(6, 1, 3), water);
        saves.Net.AddNode(saves.Def("economiser"), new(5, 1, 3));
        saves.Net.Put(new(6, 1, 3), water, "water", 60, 15);
        long gained = 0;
        var draws = saves.Net.AddNode(new NetworkNodeDef("feed", 600, NetworkPortDef.In("heat", 1) with { From = 30, Full = 60 }), new(6, 1, 3));
        plain.Run(150);
        saves.Run(150);
        for (int i = 0; i < 600; i++) { saves.Run(0.1); gained += draws.Flow(0); }
        output.WriteLine($"without: {plain.Now}");
        output.WriteLine($"with: {saves.Now}; {gained / 600.0:0} heat a step into the feed water");
        Assert.InRange(gained / 600.0, 40, 200);
        Assert.True(saves.Smoke.Celsius < plain.Smoke.Celsius - 20);
        Assert.True(saves.Draught < plain.Draught);
        Balanced(saves.Net);
    }

    [Fact]
    public void ASuperheaterMakesTheSteamHotterThanItBoils()
    {
        var row = new Row(2);
        ushort steam = row.Net.Catalog.KindId("steam_pipe");
        row.Net.AddSegment(new(4, 1, 3), steam);
        row.Net.AddSegment(new(5, 1, 3), steam);
        row.Net.AddSegment(new(2, 1, 3), row.Flue);
        row.Net.AddNode(row.Def("superheater"), new(3, 1, 3));
        row.Net.AddNode(new NetworkNodeDef("from_boiler", 20, NetworkPortDef.Out("steam", 1) with { UpTo = 400 }), new(4, 1, 3));
        row.Net.AddNode(new NetworkNodeDef("to_engine", 10, NetworkPortDef.In("steam", 1)), new(5, 1, 3));
        row.Net.AddNode(new NetworkNodeDef("trap", 4, NetworkPortDef.In("water", 1)), new(5, 1, 3));
        row.Run(200);
        var state = row.Net.StateAt(new(4, 1, 3), steam);
        output.WriteLine($"{state}; {row.Now}");
        Assert.InRange(state.Celsius, new Substance(SubstanceDef.Water).BoilsAt(state.Pressure + 100) / (float)World.TemperatureScale + 15, 331); // and it came at 100
        Assert.Equal(0, state.Liquid);
        Balanced(row.Net);
    }

    [Fact]
    public void GoesOnFromAFileToTheByteInTheMiddleOfKindling()
    {
        var sim = PlantBuildTests.Yard();
        var row = new Row(3, "short_chimney", sim.World, sim.Networks);
        row.Net.AddControl(row.Net.AddGauge("pull", NetworkQuantity.Draught, new(0, 1, 2), row.Flue), row.Chimney!, 60, 50);
        foreach (double seconds in new[] { 0.3, 9, 12, 80 })
        {
            row.Run(seconds);
            byte[] file = Save(sim.World);
            var again = PlantBuildTests.Yard();
            PlantKit.AddDraughtTo(again.Networks.Catalog);
            foreach (var def in sim.Networks.Catalog.Nodes) if (!again.Networks.Catalog.TryNode(def.Name, out _)) again.Networks.Catalog.AddNode(def);
            WorldSerializer.LoadInto(again.World, new MemoryStream(file));
            var gauge = again.Networks.FindGauge("pull")!;
            Assert.Equal(row.Net.Read(row.Net.FindGauge("pull")!), again.Networks.Read(gauge));
            for (int i = 0; i < 300; i++) { sim.Networks.Step(); again.Networks.Step(); }
            Assert.Equal(Save(sim.World), Save(again.World));
        }
    }

    private static byte[] Save(World world)
    {
        var stream = new MemoryStream();
        WorldSerializer.Save(world, stream);
        return stream.ToArray();
    }

    [Fact]
    public void CuttingAndJoiningAFlueKeepsTheHeatAndTheBooks()
    {
        var row = new Row(3);
        row.Run(60);
        row.Net.RemoveSegment(new(2, 1, 2), row.Flue);
        row.Run(30);
        output.WriteLine($"cut off from the chimney: {row.Now}");
        Assert.Equal(NetworkSim.Smoulders, row.Fires[0].Air);
        Assert.Equal(NetworkSim.Smoulders, row.Fires[2].Air); // its own piece is gone
        row.Net.AddSegment(new(2, 1, 2), row.Flue);
        row.Run(60);
        Assert.InRange(row.Fires[0].Air, 1000, 1700);
        row.Net.RemoveNode(row.Chimney!);
        row.Run(5);
        Assert.Equal(0, row.Draught);
        Balanced(row.Net);
    }

    [Fact]
    public void NothingIsAllocatedWhileItDraws()
    {
        var row = new Row(6);
        row.Run(30);
        for (int i = 0; i < 6; i++) row.Fires[i].Add(0, 1000);
        for (int i = 0; i < 20; i++) row.Net.Step();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50; i++) row.Net.Step();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void DefinitionsThatMakeNoSenseAreRefused()
    {
        var c = new NetworkCatalog();
        PlantKit.AddDraughtTo(c);
        foreach (var kind in new[]
        {
            PlantKit.Flue with { Name = "a", Shell = 0 }, PlantKit.Flue with { Name = "b", HoldsVacuum = true }, PlantKit.Flue with { Name = "c", OpenTop = true },
            PlantKit.Flue with { Name = "d", Stands = 100 }, PlantKit.Shaft with { Name = "e", IsFlue = true },
        })
            Assert.Throws<ArgumentException>(() => c.AddKind(kind));
        foreach (var fire in new NetworkFireDef[] { new(0, 4), new(1, 1), new(4, 1), new(1, 9), new(-1, 4), new(1, 4, 0), new(1, 4, 9), new(1, 4) { Air = 0 } })
            Assert.Throws<ArgumentException>(() => c.AddNode(PlantKit.Furnace("odd") with { Fire = fire }));
        Assert.Throws<ArgumentException>(() => c.AddNode(PlantKit.Furnace("odd") with { Rises = 0 }));
        foreach (var chimney in new NetworkChimneyDef[]
            { new(0), new(1) { Height = 4, Draws = 10 }, new(0) { Height = 4 }, new(0) { Draws = 4 }, new(0) { Height = 4, Draws = 9, Pulls = 5 }, new(0) { Pulls = 5 }, new(0) { Height = -1, Draws = 4 } })
            Assert.Throws<ArgumentException>(() => c.AddNode(PlantKit.Chimney("odd", 4, 10) with { Chimney = chimney }));
        Assert.Throws<ArgumentException>(() => c.AddNode(PlantKit.Chimney("odd", 4, 10).With(0, NetworkPortDef.In("heat", 1))));
    }

    /// <summary>All of it built by hand in a yard, turned to every side, as a player would.</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public void AFurnaceWithItsChimneyCanBeBuiltTurnedToEverySide(int rotation)
    {
        var sim = PlantBuildTests.Yard();
        PlantMachines.AddTo(sim, draught: true);
        sim.Building.Funds = null;
        Assert.DoesNotContain(sim.Building.Defs, d => d.Name == "surface_condenser");
        var at = new Int3(12, 1, 12);
        var furnace = PlantBuildTests.Put(sim, "furnace", at, rotation);
        var boiler = PlantBuildTests.Put(sim, "boiler", at + Int3.Up, rotation);
        var flue = sim.Building.Connections("furnace", at, rotation).First(c => c.Kind == "flue").Beyond;
        Assert.True(sim.Building.Build(new BuildOrder(new BuildItem("flue", flue))).Ok);
        // The chimney goes wherever its end meets that piece of flue.
        Entity? chimney = null;
        for (int turn = 0; turn < 4 && chimney == null; turn++)
            foreach (var cell in from x in Enumerable.Range(-2, 5) from z in Enumerable.Range(-2, 5) select flue + new Int3(x, 0, z))
            {
                if (!sim.Building.Connections("short_chimney", cell, turn).Any(c => c.Beyond == flue)) continue;
                var order = new BuildOrder(new BuildItem("short_chimney", cell, turn));
                if (!sim.Building.Check(order).Ok) continue;
                sim.Building.Build(order);
                chimney = sim.Entities.All.Last(e => e.Def.Name == "short_chimney");
                break;
            }
        Assert.NotNull(chimney);
        sim.Networks.Put(boiler.Cell, sim.Networks.Catalog.KindId("boiler"), "water", 400, 100);
        var fire = sim.Machines.Of(furnace)!.Node!;
        for (int i = 0; i < 600; i++) { fire.Add(0, 100); sim.Networks.Step(); }
        output.WriteLine($"air {fire.Air}, smoke {fire.Smoke}, chimney {sim.Machines.Of(chimney)!.Node!.Smoke}, boiler {sim.Networks.StateAt(boiler.Cell, sim.Networks.Catalog.KindId("boiler")).Celsius:0} °C");
        Assert.InRange(fire.Air, 800, 1200);
        Assert.True(sim.Networks.StateAt(boiler.Cell, sim.Networks.Catalog.KindId("boiler")).Celsius > 105);
    }
}
