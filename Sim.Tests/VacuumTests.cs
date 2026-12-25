using Sim;
using Xunit.Abstractions;

namespace Sim.Tests;

public class VacuumTests(ITestOutputHelper output)
{
    /// <summary>Boiler steam, an engine with a shaft that takes all it gives, its exhaust in a condenser, cooling water and an air pump.</summary>
    internal sealed class House
    {
        public readonly NetworkSim Net;
        public readonly NetworkNode Engine, Steam, Load, Pump, Condenser, Cold;
        public readonly ushort Exhaust;
        public static readonly Int3 Behind = new(0, 1, 0);

        public House(string engine = "condensing_engine", int boils = 152, int cold = 15, World? world = null, NetworkSim? net = null)
        {
            Net = net ?? new NetworkSim();
            PlantKit.AddCondensingTo(Net.Catalog);
            var c = Net.Catalog;
            Exhaust = c.KindId("exhaust_pipe");
            ushort water = c.KindId("water_pipe"), shaft = c.KindId("shaft");
            if (!c.TryKindId("great_boiler", out ushort boiler)) boiler = c.AddKind(PlantKit.Boiler with { Name = "great_boiler", VolumePerCell = 20_000 });
            Net.AddSegment(new(-1, 0, 0), boiler);
            Net.Put(new(-1, 0, 0), boiler, "water", 15_000, boils);
            foreach (int x in new[] { 1, 2 }) Net.AddSegment(new(x, 0, 0), shaft);
            foreach (int x in new[] { 0, 1, 2, 3 }) Net.AddSegment(new(x, 1, 0), Exhaust);
            foreach (int z in new[] { 0, 1, 2, 3, 4, 5 }) Net.AddSegment(new(5, 1, z), water); // cooling water
            Net.AddSegment(new(3, 1, 2), water);                                             // the hot well
            Net.AddSegment(new(3, 1, 1), c.KindId("wire"));
            Steam = Net.AddNode(new NetworkNodeDef("fire", 20_000, NetworkPortDef.Out("heat", 1) with { UpTo = boils }), new(-1, 0, 0));
            Engine = Net.AddNode(Def(engine), default);
            Load = Net.AddNode(new NetworkNodeDef("load", 400, NetworkPortDef.In("rotation", 1) with { From = 250, Full = 300 }), new(2, 0, 0));
            Condenser = Net.AddNode(Def("surface_condenser"), new(4, 1, 0));
            Cold = Net.AddNode(new NetworkNodeDef("river", 2000, NetworkPortDef.In("heat", 1) with { From = cold, Full = cold + 10 }), new(5, 1, 1)); // keeps the water cold
            Net.Put(new(5, 1, 0), water, "water", 180, cold);
            // Looks along x; turned so that it draws from the pipe before it into the one behind.
            Pump = Net.AddNode(c.Turned(Def("electric_air_pump"), 1), new(3, 1, 1));
            Net.AddNode(new NetworkNodeDef("current", 20, NetworkPortDef.Out("power", 1)), new(3, 1, 1));
            Net.AddNode(new NetworkNodeDef("hot_well", 40, NetworkPortDef.In("water", 1)), new(3, 1, 2));
        }

        private NetworkNodeDef Def(string name) => Net.Catalog.Nodes.First(n => n.Name == name);
        public NetworkState State => Net.StateAt(Behind, Exhaust);
        public void Run(int steps) { for (int i = 0; i < steps; i++) Net.Step(); }
        /// <summary>Work and steam in so many steps.</summary>
        public (double Work, double Steam) Measure(int steps = 200)
        {
            long work = 0, steam = 0;
            for (int i = 0; i < steps; i++) { Net.Step(); work += Load.Flow(0); steam += Engine.LastCycles * 8; }
            return (work / (double)steps, steam / (double)steps);
        }
    }

    private static void Balanced(NetworkSim net)
    {
        var b = net.HeatBooks;
        Assert.Equal(b.Held, b.Fired + b.Brought - b.Worked - b.ToRooms - b.Vented);
    }

    [Fact]
    public void ANewPipeIsFullOfAirAndSteamBlowsItOut()
    {
        var net = new NetworkSim();
        PlantKit.AddCondensingTo(net.Catalog);
        ushort kind = net.Catalog.KindId("exhaust_pipe");
        for (int x = 0; x < 4; x++) net.AddSegment(new(x, 0, 0), kind);
        var s = net.StateAt(default, kind);
        Assert.Equal((0, 100), (s.Pressure, s.Air));
        for (int i = 0; i < 100; i++) net.Step();
        Assert.Equal((0, 100), (net.StateAt(default, kind).Pressure, net.StateAt(default, kind).Air));
        var source = net.AddNode(new NetworkNodeDef("source", 60, NetworkPortDef.Out("steam", 1) with { UpTo = 30 }), default);
        for (int i = 0; i < 100; i++) net.Step();
        s = net.StateAt(default, kind);
        output.WriteLine($"{s}");
        Assert.InRange(s.Pressure, 1, 40);
        Assert.Equal(0, s.Air);
    }

    [Theory]
    [InlineData("condensing_engine")] [InlineData("condensing_turbine")]
    public void AVacuumBehindTheEngineIsWorthAThirdAndToATurbineMore(string engine)
    {
        int steam = engine == "condensing_engine" ? 152 : 184;
        var house = new House(engine, steam);
        house.Run(1500);
        var state = house.State;
        var good = house.Measure();
        output.WriteLine($"{engine}: {state.Pressure} hundredths of a bar behind it, {state.Air} of air, {state.Celsius:0} °C, {state.Level} water; {good.Work:0.0} work from {good.Steam:0.0} steam = {good.Work / good.Steam:0.00}");
        output.WriteLine($"steam at {house.Net.StateAt(new(-1, 0, 0), house.Net.Catalog.KindId("great_boiler")).Pressure}, shaft {house.Net.StateAt(new(1, 0, 0), house.Net.Catalog.KindId("shaft")).Speed}, cooling water {house.Net.StateAt(new(5, 1, 0), house.Net.Catalog.KindId("water_pipe")).Celsius:0}");
        Assert.InRange(state.Pressure, -99, -70);

        // The same with nothing cooling it: the steam goes out into the open at a little more than the pressure of the air.
        var bad = new House(engine, steam);
        bad.Condenser.Enabled = false;
        bad.Net.AddNode(PlantKit.Whistle("vent", 200), new(2, 1, 0));
        bad.Run(1500);
        var open = bad.Measure();
        output.WriteLine($"into the open: {bad.State.Pressure}; {open.Work:0.0} work from {open.Steam:0.0} steam = {open.Work / open.Steam:0.00}");
        double gain = good.Work / good.Steam / (open.Work / open.Steam);
        output.WriteLine($"gain {gain:0.00}");
        if (engine == "condensing_engine") Assert.InRange(gain, 1.2, 1.6);
        else Assert.InRange(gain, 1.5, 2.2);
        Balanced(house.Net);
        Balanced(bad.Net);
    }

    [Fact]
    public void WithoutTheAirPumpTheVacuumGoesSlowlyAndWarmWaterMakesItWorse()
    {
        var house = new House();
        house.Run(1500);
        int good = house.State.Pressure;
        // Only the air pump: something else still takes the water.
        house.Pump.Enabled = false;
        var drain = house.Net.AddNode(new NetworkNodeDef("drain", 20, NetworkPortDef.In("water", 1) with { Lifts = 100 }), new(1, 1, 0));
        int until = 0;
        while (house.State.Pressure < -30 && until < 6000) { house.Run(1); until++; }
        output.WriteLine($"{good}; after {until / 10} s without the pump {house.State}");
        Assert.InRange(until, 600, 6000);
        house.Net.RemoveNode(drain);
        house.Pump.Enabled = true;
        house.Run(1500);
        Assert.InRange(house.State.Pressure, good - 4, good + 4);

        var warm = new House(cold: 45);
        warm.Run(1500);
        output.WriteLine($"with water of 45 °C {warm.State}");
        Assert.InRange(warm.State.Pressure, good + 5, -50);
    }

    [Fact]
    public void WhatIsOpenedLetsTheAirIn()
    {
        var house = new House();
        var cock = house.Net.AddNode(PlantKit.Whistle("cock", 20), new(2, 1, 0));
        cock.Opening = 0;
        house.Run(1500);
        Assert.InRange(house.State.Pressure, -99, -70);
        cock.Opening = 1000;
        house.Run(100);
        output.WriteLine($"{house.State}");
        Assert.InRange(house.State.Pressure, -25, 60);
    }

    [Fact]
    public void ColdWaterLetInIsAJetCondenserAndAPumpThatCannotSuckGetsNothingOutOfIt()
    {
        var net = new NetworkSim();
        PlantKit.AddCondensingTo(net.Catalog);
        ushort kind = net.Catalog.KindId("exhaust_pipe"), water = net.Catalog.KindId("water_pipe");
        for (int x = 0; x < 4; x++) net.AddSegment(new(x, 0, 0), kind);
        net.AddSegment(new(-2, 0, 0), water);
        net.AddSegment(new(5, 0, 0), water);
        var source = net.AddNode(new NetworkNodeDef("source", 30, NetworkPortDef.Out("steam", 1) with { UpTo = 30 }), new(2, 0, 0));
        net.AddNode(new NetworkNodeDef("supply", 60, NetworkPortDef.Out("water", 1) with { UpTo = 60 }), new(-2, 0, 0));
        net.AddNode(new NetworkNodeDef("away", 60, NetworkPortDef.In("water", 1)), new(5, 0, 0));
        var jet = net.AddNode(net.Catalog.Nodes.First(n => n.Name == "one_way_valve"), new(-1, 0, 0));
        jet.Opening = 0;
        for (int i = 0; i < 200; i++) net.Step();
        Assert.True(net.StateAt(default, kind).Pressure > 0);
        source.Enabled = false;
        jet.Opening = 200;
        for (int i = 0; i < 40; i++) net.Step();
        var s = net.StateAt(default, kind);
        output.WriteLine($"{s}");
        Assert.InRange(s.Pressure, -99, -60);
        jet.Opening = 0;
        var plain = net.AddNode(net.Catalog.AddNode(PlantKit.Pump("free_pump", null)), new(4, 0, 0));
        for (int i = 0; i < 20; i++) net.Step();
        Assert.Equal(0, plain.TotalCycles);
        net.RemoveNode(plain);
        var sucks = net.AddNode(net.Catalog.AddNode(PlantKit.Pump("sucking_pump", null) is var p ? p.With(0, p.Ports[0] with { Lifts = 100 }) : p), new(4, 0, 0));
        for (int i = 0; i < 20; i++) net.Step();
        Assert.True(sucks.TotalCycles > 0);
        Balanced(net);
    }

    [Fact]
    public void CuttingAndJoiningKeepsTheAir()
    {
        var net = new NetworkSim();
        PlantKit.AddCondensingTo(net.Catalog);
        ushort kind = net.Catalog.KindId("exhaust_pipe");
        for (int x = 0; x < 7; x++) net.AddSegment(new(x, 0, 0), kind);
        Assert.Equal(100, net.StateAt(default, kind).Air);
        net.RemoveSegment(new(3, 0, 0), kind);
        foreach (int x in new[] { 0, 6 }) Assert.Equal((0, 100), (net.StateAt(new(x, 0, 0), kind).Pressure, net.StateAt(new(x, 0, 0), kind).Air));
        net.AddSegment(new(3, 0, 0), kind);
        Assert.Equal((0, 100), (net.StateAt(default, kind).Pressure, net.StateAt(default, kind).Air));
        net.RemoveSegment(new(6, 0, 0), kind);
        Assert.Equal((0, 100), (net.StateAt(default, kind).Pressure, net.StateAt(default, kind).Air));
    }

    [Fact]
    public void ATornPipeLosesItsVacuumAtOnce()
    {
        var house = new House();
        house.Run(1500);
        Assert.True(house.Net.Damage(new(1, 1, 0), house.Exhaust, NetworkSim.Broken));
        house.Run(150);
        output.WriteLine($"{house.Net.StateAt(new(3, 1, 0), house.Exhaust)}");
        Assert.InRange(house.Net.StateAt(new(3, 1, 0), house.Exhaust).Pressure, -5, 5);
        Balanced(house.Net);
    }

    [Fact]
    public void GoesOnFromAFileToTheByteAndAWorldWithoutSuchPipesHasNoBlock()
    {
        var sim = PlantBuildTests.Yard();
        sim.World.SetSolidBox(new(0, 0, 0), new(2, 0, 0), MaterialTable.Air); // room for the engine and its shaft
        var house = new House(net: sim.Networks);
        house.Run(700);
        byte[] file = Save(sim.World);
        var again = PlantBuildTests.Yard();
        PlantKit.AddCondensingTo(again.Networks.Catalog);
        again.Networks.Catalog.AddKind(sim.Networks.Catalog.Kinds.First(k => k.Name == "great_boiler"));
        Load(again.World, file);
        foreach (var def in sim.Networks.Catalog.Nodes) if (!again.Networks.Catalog.TryNode(def.Name, out _)) again.Networks.Catalog.AddNode(def);
        Assert.Equal(sim.Networks.StateAt(House.Behind, house.Exhaust), again.Networks.StateAt(House.Behind, house.Exhaust));
        for (int i = 0; i < 500; i++) { sim.Networks.Step(); again.Networks.Step(); }
        Assert.Equal(Save(sim.World), Save(again.World));

        Assert.True(HasAir(file));
        var none = PlantBuildTests.Yard();
        none.Networks.AddSegment(new(1, 0, 1), none.Networks.Catalog.KindId("steam_pipe"));
        Assert.False(HasAir(Save(none.World)));

        static bool HasAir(byte[] file)
        {
            var bare = PlantBuildTests.BareWorld();
            Load(bare, file);
            return bare.UnclaimedState("networks.air") != null;
        }
    }

    private static byte[] Save(World world)
    {
        var stream = new MemoryStream();
        WorldSerializer.Save(world, stream);
        return stream.ToArray();
    }

    private static void Load(World world, byte[] file) => WorldSerializer.LoadInto(world, new MemoryStream(file));

    [Fact]
    public void DefinitionsThatMakeNoSenseAreRefused()
    {
        var c = new NetworkCatalog();
        PlantKit.AddCondensingTo(c);
        foreach (var kind in new[]
        {
            PlantKit.WaterPipe with { Name = "a", HoldsVacuum = true }, PlantKit.Tank with { Name = "b", HoldsVacuum = true }, PlantKit.Shaft with { Name = "c", HoldsVacuum = true },
            PlantKit.SteamPipe with { Name = "d", AirLeak = 5 }, PlantKit.ExhaustPipe with { Name = "e", AirLeak = -1 }, PlantKit.ExhaustPipe with { Name = "f", OpenTop = true },
        })
            Assert.Throws<ArgumentException>(() => c.AddKind(kind));
        foreach (var pump in new NetworkAirPumpDef[] { new(0, 0, 1), new(1, 0, 1), new(0, 2, 1), new(0, 1, 0), new(0, 9, 1) })
            Assert.Throws<ArgumentException>(() => c.AddNode(PlantKit.AirPump("odd") with { AirPump = pump }));
        foreach (var fall in new NetworkExpansionDef[] { new(1, 0, 2), new(0, 1, 1), new(0, 2, 1), new(0, 1, 7), new(0, 1, 2) { Quality = 0 }, new(0, 1, 2) { LeastBehind = 0 } })
            Assert.Throws<ArgumentException>(() => c.AddNode(PlantKit.ExpansionEngine("odd") with { Expansion = fall }));
    }

    [Fact]
    public void AMachineWithAFaultIsNotPlainGoods()
    {
        var sim = PlantBuildTests.Yard();
        sim.World.EntityDefs.Add(new EntityDef("test_lamp") { Carriable = true });
        sim.Machines.Add(new MachineDef("test_lamp") { HitPoints = 10 });
        sim.Machines.Faults.Add(new FaultDef("bent wick") { On = new[] { "test_lamp" } });
        var lamp = sim.World.Entities.Spawn("test_lamp", new(5, 1, 5));
        Assert.NotNull(lamp);
        Assert.True(sim.World.Entities.IsPlainGoods(lamp));
        sim.Machines.Faults.Set(lamp, "bent wick", 100);
        Assert.False(sim.World.Entities.IsPlainGoods(lamp));
    }

    /// <summary>What the player sees of it: the engine asks for more and more steam, and nothing drips anywhere.</summary>
    [Fact]
    public void AJointThatLetsAirInSpoilsTheVacuumAndCanBeTightened()
    {
        var sim = PlantBuildTests.Yard();
        PlantMachines.AddTo(sim, condensing: true);
        PlantFaults.AddTo(sim);
        sim.World.SetSolidBox(new(0, 0, 0), new(2, 0, 0), MaterialTable.Air); // room for the engine and its shaft
        var house = new House(net: sim.Networks);
        house.Net.RemoveNode(house.Condenser);
        // The machine is two cells long, so the cooling water begins one further on.
        foreach (int z in new[] { 0, 1, 2, 3, 4, 5 }) house.Net.RemoveSegment(new(5, 1, z), house.Net.Catalog.KindId("water_pipe"));
        house.Net.RemoveNode(house.Cold);
        ushort water = house.Net.Catalog.KindId("water_pipe");
        foreach (int z in new[] { 0, 1, 2, 3, 4, 5 }) house.Net.AddSegment(new(6, 1, z), water);
        house.Net.Put(new(6, 1, 0), water, "water", 180, 15);
        house.Net.AddNode(new NetworkNodeDef("canal", 2000, NetworkPortDef.In("heat", 1) with { From = 15, Full = 25 }), new(6, 1, 1));
        var condenser = PlantBuildTests.Put(sim, "surface_condenser", new(4, 1, 0));
        sim.Steps(1500);
        var faults = sim.Machines.Faults;
        int tight = house.State.Pressure;
        double work = Work();
        Assert.InRange(tight, -99, -80);
        Assert.InRange(faults.Value(condenser, "air_leak"), 1, 100); // it comes by itself, as long as there is a vacuum
        faults.Set(condenser, "air_leak", 700);
        sim.Steps(1500);
        double spoiled = Work();
        output.WriteLine($"tight {tight}, {work:0.0} work a step; leaking {house.State.Pressure} with {house.State.Air} of air, {spoiled:0.0}; shaft {house.Net.StateAt(new(1, 0, 0), house.Net.Catalog.KindId("shaft")).Speed}");
        Assert.InRange(house.State.Pressure, -45, 20);
        Assert.True(spoiled < work * 0.95);
        Assert.Equal(faults.Value(condenser, "air_leak"), faults.Mend(condenser, "air_leak", 1000));
        sim.Steps(1500);
        Assert.InRange(house.State.Pressure, tight - 5, tight + 5);

        double Work() { long sum = 0; for (int i = 0; i < 200; i++) { sim.Steps(1); sum += house.Load.Flow(0); } return sum / 200.0; }
    }

    [Fact]
    public void ADamagedBlockOfAirIsRefusedOrHarmless()
    {
        var sim = PlantBuildTests.Yard();
        var house = new House(net: sim.Networks);
        house.Net.AddSegment(new(0, 3, 0), house.Exhaust);
        house.Run(300);
        byte[] block = sim.World.CollectState().Single(b => b.Key == "networks.air").Bytes;
        Assert.Equal(2, Read(block).Length);
        for (int cut = 0; cut < block.Length; cut++) Assert.ThrowsAny<Exception>(() => Read(block[..cut]));
        for (int at = 0; at < block.Length; at++)
            for (int bit = 0; bit < 8; bit++)
            {
                var bad = (byte[])block.Clone();
                bad[at] ^= (byte)(1 << bit);
                try { Assert.All(Read(bad), a => Assert.True(a.Net >= 0 && a.Air >= 0)); }
                catch (Exception e) when (e is InvalidDataException or EndOfStreamException) { }
            }

        static (int Net, long Air)[] Read(byte[] bytes) => NetworkSim.ParseAir(new BinaryReader(new MemoryStream(bytes)));
    }
}
