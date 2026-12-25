using Sim;
using static Sim.Tests.MoverTestWorld;
using static Sim.Tests.HoistTestWorld;

namespace Sim.Tests;

/// <summary>Whether a wire has power for a hoist: the same right after a load as before it, whoever else is on it, and whatever comes and goes.</summary>
public class HoistPowerTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly NetworkNodeDef Dynamo = new("dynamo", 10, NetworkPortDef.Out(PlantKit.Power, 1));
    /// <summary>A cycle every fourth step: in between there is nothing in its outlet when all is taken.</summary>
    private static readonly NetworkNodeDef Slow = new("slow dynamo", 1, NetworkPortDef.Out(PlantKit.Power, 4)) { Period = 4 };
    private static readonly NetworkNodeDef User = new("user", 1000, NetworkPortDef.In(PlantKit.Power, 1));
    private static readonly NetworkNodeDef Small = new("small store", 0, NetworkPortDef.Store(PlantKit.Power, 50));
    private static readonly NetworkNodeDef Large = new("large store", 0, NetworkPortDef.Store(PlantKit.Power, 1_000_000));
    private static readonly NetworkNodeDef Changer = new("changer", 20, NetworkPortDef.In(PlantKit.Power, 1), NetworkPortDef.Out(PlantKit.Power, 1) with { Offset = new(1, 0, 0) });

    private static readonly NetworkNodeDef Heavy = new("heavy motor", 20, NetworkPortDef.Out(PlantKit.Rotation, 1) with { UpTo = 300, Flywheel = 4000 });
    private static readonly NetworkNodeDef Coupling = new("coupling", 0, NetworkPortDef.Through(PlantKit.Rotation, new(0, 0, -3)), NetworkPortDef.Through(PlantKit.Rotation)) { Link = new(60) };
    private static readonly NetworkNodeDef Belt = new("belt", 0, Coupling.Ports.ToArray()) { Link = new(60) { Slips = true } };
    /// <summary>A little, every four seconds.</summary>
    private static readonly NetworkNodeDef Rare = new("rare", 1, NetworkPortDef.Out(PlantKit.Power, 4)) { Period = 40 };
    /// <summary>Burns what it gathers, four units at a time.</summary>
    private static readonly NetworkNodeDef Burner = new("burner", 1, NetworkPortDef.Intake("coal", 4), NetworkPortDef.Out(PlantKit.Power, 8));

    private static Simulation Ready(Simulation sim)
    {
        Known(sim);
        foreach (var def in new[] { Dynamo, Slow, User, Small, Large, Changer, Heavy, Belt, Coupling, Rare, Burner })
            if (!sim.Networks.Catalog.TryNode(def.Name, out _)) sim.Networks.Catalog.AddNode(def);
        return sim;
    }

    private static Simulation Load(byte[] file)
    {
        var sim = Ready(new Simulation(Floor(1)));
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        return sim;
    }

    private static void Wire(Simulation sim, int from, int to, int y = 1)
    {
        for (int x = from; x <= to; x++) Assert.True(sim.Networks.AddSegment(new(x, y, 15), sim.Networks.Catalog.KindId(PlantKit.Wire.Name)));
    }

    /// <summary>A cage with an electric winch at the end of a wire, and at the other end what is said.</summary>
    private static (Simulation Sim, Hoist Hoist, NetworkNode[] Nodes) Electric(params NetworkNodeDef[] others)
    {
        var sim = Ready(Gallery());
        Basket(sim, "cage", 5, up: false);
        var h = sim.Hoists.Add(new HoistSpec("lift", "cage") { Weight = 200_000, Node = "w" });
        Wire(sim, 2, 9);
        sim.Networks.AddNode(PlantKit.HoistMachines.Single(d => d.Name == "electric_winch"), new(9, 1, 15)).Name = "w";
        var nodes = others.Select((def, i) => sim.Networks.AddNode(def, new(2 + i, 1, 15))).ToArray();
        foreach (var node in nodes) node.Name = node.Def.Name;
        return (sim, h, nodes);
    }

    private static NetworkStats OnWire(Simulation sim) => sim.Networks.NetworkStatsAt(new(9, 1, 15), sim.Networks.Catalog.KindId(PlantKit.Wire.Name));

    /// <summary>After so many ticks nobody remembers that there was power.</summary>
    private const int Second = 66;

    /// <summary>What somebody down there is told who wants up. They stay where they are.</summary>
    private static Reason Why(Simulation sim)
    {
        var a = sim.Agents[0];
        var why = sim.OrderMove(a, new(12, Top, 5)).Why;
        sim.Stop(a);
        sim.Teleport(a, new(3, 1, 5));
        return why;
    }

    [Fact]
    public void RightAfterALoadItIsAsItWas()
    {
        var (sim, _, _) = Electric(Dynamo);
        sim.Spawn("a", new(3, 1, 5));
        Run(sim, 6); // the dynamo's first step
        for (int t = 0; t < 40; t++)
        {
            sim.Step();
            var copy = Load(Save(sim));
            Assert.Equal((sim.Hoists.StateOf(sim.Hoists.Find("lift")!), Reason.None), (copy.Hoists.StateOf(copy.Hoists.Find("lift")!), Why(copy)));
        }
    }

    [Fact]
    public void SomebodyWhoWaitsGoesTheSameWayInACopy()
    {
        var (sim, h, _) = Electric(Dynamo);
        var a = sim.Spawn("a", new(3, 1, 5));
        sim.Movers.GoTo(h.Mover, "up");
        Until(sim, () => h.Mover.CurrentStop == "up");
        sim.World.SetSolid(new(6, 3, 5), sim.World.Materials.Id("stone")); // it does not come
        Run(sim, 60);
        Assert.True(sim.OrderMove(a, new(12, Top, 5)));
        var copies = new Queue<Simulation>();
        for (int t = 0; t < 1000; t++)
        {
            sim.Step();
            foreach (var copy in copies) copy.Step();
            byte[] file = Save(sim);
            if (copies.Count == 8) Assert.True(file.AsSpan().SequenceEqual(Save(copies.Dequeue())), $"tick {t}");
            copies.Enqueue(Load(file));
        }
    }

    [Fact]
    public void AWireThatIsJoinedOrCutElsewhereKeepsItsPower()
    {
        var (sim, h, nodes) = Electric(Dynamo);
        sim.Spawn("a", new(3, 1, 5));
        Run(sim, 60);
        Wire(sim, 10, 10);
        Assert.Equal((Reason.None, HoistState.Resting), (Why(sim), sim.Hoists.StateOf(h)));
        Run(sim, 1);
        var nets = sim.Networks;
        ushort wire = nets.Catalog.KindId(PlantKit.Wire.Name);
        Assert.True(nets.RemoveSegment(new(10, 1, 15), wire));
        Assert.Equal(Reason.None, Why(sim));
        // Between the two it is another matter, after a second.
        Assert.True(nets.RemoveSegment(new(5, 1, 15), wire));
        Assert.Equal(Reason.None, Why(sim));
        Run(sim, Second);
        Assert.Equal(Reason.Unreachable, Why(sim));
        Wire(sim, 5, 5);
        Assert.Equal(Reason.None, Why(sim));
        Run(sim, 60);
        nodes[0].Enabled = false; // though it ran on its last step, and there is something in it
        Run(sim, Second);
        Assert.Equal(Reason.Unreachable, Why(sim));
    }

    /// <summary>How long it takes up, and what the winch got for it.</summary>
    private static (int Ticks, long Got) Up(Simulation sim, Hoist h)
    {
        sim.Movers.GoTo(h.Mover, "up");
        int ticks = Until(sim, () => h.Mover.CurrentStop == "up");
        return (ticks, sim.Networks.FindNode("w")!.TotalCycles);
    }

    [Fact]
    public void AStoreOnTheWireDoesNotSlowItDown()
    {
        var (plain, h, _) = Electric(Dynamo);
        Run(plain, 60);
        var (stored, h2, nodes) = Electric(Dynamo, Large);
        Run(stored, 60);
        Assert.InRange(OnWire(stored).Fill, 0, 1);
        Assert.Equal(Up(plain, h), Up(stored, h2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithADrainedStoreAndOthersWhoTakeAllItGetsItsShare(bool slow)
    {
        var (sim, h, nodes) = Electric(slow ? Slow : Dynamo, Small, User);
        var user = nodes[2];
        user.Throttle = 40; // more than there is
        sim.Spawn("a", new(3, 1, 5));
        Run(sim, 600);
        Assert.Equal(0, OnWire(sim).Stored);
        for (int t = 0; t < 60; t++)
        {
            Assert.Equal((Reason.None, HoistState.Resting), (Why(sim), sim.Hoists.StateOf(h)));
            sim.Stop(sim.Agents[0]);
            sim.Step();
        }
        sim.Movers.GoTo(h.Mover, "up");
        var winch = sim.Networks.FindNode("w")!;
        for (int t = 0; t < 1200 && h.Mover.CurrentStop != "up"; t++)
        {
            sim.Step();
            Assert.NotEqual(HoistState.NoPower, sim.Hoists.StateOf(h));
        }
        Assert.True(winch.TotalCycles > 0);
    }

    [Fact]
    public void AStoreAloneIsPowerUntilItIsEmpty()
    {
        var (sim, h, nodes) = Electric(Small, Dynamo);
        sim.Spawn("a", new(3, 1, 5));
        Put(sim, "iron", new(7, 1, 6), 4); // more than the store has power for
        Run(sim, 60);
        nodes[1].Enabled = false;
        Assert.Equal(Reason.None, Why(sim));
        sim.Stop(sim.Agents[0]);
        Run(sim, 30);
        sim.Movers.GoTo(h.Mover, "up");
        Until(sim, () => sim.Hoists.StateOf(h) == HoistState.NoPower);
        Assert.Equal(0, nodes[0].Level(0));
        for (int t = 0; t < 100; t++)
        {
            sim.Step();
            Assert.Equal(HoistState.NoPower, sim.Hoists.StateOf(h));
        }
    }

    /// <summary>
    /// What is left in its outlet counts until somebody draws it: nobody foresees that nothing comes after it. Whoever is on their way up then
    /// hangs there, as whenever power fails; the next is told.
    /// </summary>
    [Fact]
    public void ADynamoWhoseShaftStandsIsFoundOutByTheFirstWhoDraws()
    {
        var (sim, h, _) = Electric();
        var nets = sim.Networks;
        Shafts(sim, 2, 4);
        var motor = nets.AddNode(Motor, new(2, 1, 15));
        var dynamo = nets.AddNode(Generator(sim), new(4, 1, 15));
        var a = sim.Spawn("a", new(3, 1, 5));
        Put(sim, "iron", new(7, 1, 6), 6); // too much for what is left
        Run(sim, 200);
        motor.Enabled = false;
        Until(sim, () => nets.Reading(dynamo, 0) == 0, 60_000);
        Assert.True(dynamo.Level(1) > 0);
        Assert.Equal((Reason.None, Reason.None), (Why(sim), Why(Load(Save(sim)))));
        Assert.True(sim.OrderMove(a, new(12, Top, 5)));
        int after = Until(sim, () => sim.Hoists.StateOf(h) == HoistState.NoPower, 2000);
        output.WriteLine($"no power after {after} ticks, the cage at {h.Mover.Y:0.00}");
        Assert.Equal(0, dynamo.Level(1));
        Assert.Equal(Reason.Unreachable, sim.OrderMove(sim.Spawn("b", new(2, 1, 2)), new(12, Top, 5)).Why);
        // Down it goes without.
        sim.Movers.Reverse(h.Mover);
        Until(sim, () => h.Mover.CurrentStop == "down");
        Until(sim, () => sim.Movers.TripOf(a) == null, 400);
        Assert.Equal(1, a.Cell.Y);
        motor.Enabled = true;
        Run(sim, 200);
        Assert.Equal(Reason.None, Why(sim));
    }

    /// <summary>The power goes while somebody is on their way to the cage: in it they wait no longer than until they look again.</summary>
    [Fact]
    public void WhoWaitsForItIsToldWithinFiveSeconds()
    {
        var (sim, h, nodes) = Electric(Dynamo, User);
        var a = sim.Spawn("a", new(3, 1, 5));
        Run(sim, 60);
        Assert.True(sim.OrderMove(a, new(12, Top, 5)));
        nodes[0].Enabled = false; // what is in it does not count
        int told = Until(sim, () => sim.Movers.TripOf(a) == null, 1000);
        output.WriteLine($"told after {told} ticks");
        Assert.InRange(told, 1, 600);
        Assert.Equal(("down", 1), (h.Mover.CurrentStop, a.Cell.Y));
    }

    private static void Shafts(Simulation sim, int from, int to)
    {
        for (int x = from; x <= to; x++) Assert.True(sim.Networks.AddSegment(new(x, 1, 15), sim.Networks.Catalog.KindId(PlantKit.Shaft.Name), NetworkSides.XNeg | NetworkSides.XPos));
    }

    private static NetworkNodeDef Generator(Simulation sim) => sim.Networks.Catalog.TryNode("generator", out var def) ? def! : throw new InvalidOperationException();

    /// <summary>Lamps take more than it can make, so its shaft turns too slowly whenever one looks; but it makes something in every step.</summary>
    [Theory]
    [InlineData("clutch", 1)]
    [InlineData("clutch", 2)]
    [InlineData("belt", 1)]
    [InlineData("belt", 2)]
    [InlineData("", 1)]
    [InlineData("", 2)]
    public void AGeneratorAtItsLimit(string link, int cells)
    {
        var (sim, h, _) = Electric();
        var nets = sim.Networks;
        // The wire comes to the generator from the right, its shaft from the left.
        int at = 2;
        Shafts(sim, at - cells + 1, at);
        var generator = nets.AddNode(Generator(sim), new(at, 1, 15));
        if (link == "") nets.AddNode(Motor, new(at - cells + 1, 1, 15));
        else
        {
            for (int z = 11; z <= 12; z++) Assert.True(nets.AddSegment(new(at, 1, z), nets.Catalog.KindId(PlantKit.Shaft.Name), NetworkSides.ZNeg | NetworkSides.ZPos));
            nets.AddNode(Heavy, new(at, 1, 11));
            nets.AddNode(link == "belt" ? Belt : Coupling, new(at, 1, 15));
        }
        var lamps = nets.AddNode(User, new(4, 1, 15));
        lamps.Throttle = 40;
        sim.Spawn("a", new(3, 1, 5));
        Run(sim, 1200);
        long made = generator.TotalCycles;
        int slow = 0;
        for (int t = 0; t < 600; t++)
        {
            sim.Step();
            if (nets.Reading(generator, 0) < 200) slow++;
            Assert.Equal((Reason.None, HoistState.Resting), (Why(sim), sim.Hoists.StateOf(h)));
            sim.Stop(sim.Agents[0]);
        }
        output.WriteLine($"{generator.TotalCycles - made} units in 100 steps, {slow} of 600 ticks below 200 turns");
        Assert.True(generator.TotalCycles - made > 500);
        Assert.True(slow > 0);
        int ticks = Up(sim, h).Ticks;
        output.WriteLine($"up after {ticks}");
        Assert.InRange(ticks, 300, 1500);
    }

    /// <summary>Two cycles are further apart than a second, and in between nothing is left: as long as it goes on, that is power.</summary>
    [Theory]
    [InlineData(1000, 1)]
    [InlineData(500, 1)]
    [InlineData(1000, 6)]
    public void SomethingThatMakesALittleEveryFewSeconds(int opening, int changers)
    {
        var (sim, h, _) = Electric();
        var nets = sim.Networks;
        var source = nets.AddNode(Rare, new(2, 1, 15));
        source.Opening = opening;
        nets.AddNode(User, new(3, 1, 15)).Throttle = 1000;
        sim.Spawn("a", new(3, 1, 5));
        Assert.True(changers > 0);
        Run(sim, 6 * 90);
        int without = 0;
        for (int t = 0; t < 600; t++)
        {
            sim.Step();
            if (source.LastCycles == 0 && source.Level(0) == 0) without++;
            Assert.Equal((Reason.None, HoistState.Resting), (Why(sim), sim.Hoists.StateOf(h)));
            sim.Stop(sim.Agents[0]);
        }
        Assert.True(without > 400);
        source.Enabled = false;
        Run(sim, 6 * 82);
        Assert.Equal(Reason.Unreachable, Why(sim));
    }

    /// <summary>A fault makes it slower, or it takes time to get going: that too lengthens what lies between two cycles.</summary>
    [Theory]
    [InlineData(15, 0, 1000, 0)]
    [InlineData(15, 0, 1000, 500)]
    [InlineData(15, 0, 1000, 900)]
    [InlineData(1, 20, 500, 0)]
    [InlineData(1, 20, 30, 0)]
    [InlineData(1, 0, 1000, 950)]
    [InlineData(7, 20, 300, 400)]
    public void OneThatIsSlowed(int period, int rises, int opening, int slowed)
    {
        var (sim, h, _) = Electric();
        var nets = sim.Networks;
        var source = nets.AddNode(nets.Catalog.AddNode(new("ill dynamo", 1, NetworkPortDef.Out(PlantKit.Power, 4)) { Period = period, Rises = rises }), new(2, 1, 15));
        source.Opening = opening;
        nets.SetAiling(source, slowed, 0, 0, 0);
        nets.AddNode(User, new(3, 1, 15)).Throttle = 1000;
        Until(sim, () => source.TotalCycles > 1, 6000);
        for (int t = 0; t < 3000; t++)
        {
            sim.Step();
            Assert.True(sim.Hoists.CanGo(h, 1, 0), $"tick {t}");
        }
    }

    /// <summary>The networks do not save what a fault does to a machine. The hoist asks for it in the step only, when it has been set again.</summary>
    [Fact]
    public void ACopyOfOneWithAFaultGoesOnTheSame()
    {
        static Simulation Made(Simulation sim)
        {
            Ready(sim);
            if (!sim.World.EntityDefs.TryGet("ill dynamo", out _)) sim.World.EntityDefs.Add(new EntityDef("ill dynamo") { BlocksMovement = true });
            sim.Machines.Add(new MachineDef("ill dynamo") { Node = new("ill dynamo", 1, NetworkPortDef.Out(PlantKit.Power, 4)) { Period = 15 } });
            sim.Machines.Faults.Add(new FaultDef("dry bearing") { On = new[] { "ill dynamo" }, Slows = 1000 });
            return sim;
        }

        var (sim, h, _) = Electric();
        Made(sim);
        var machine = sim.World.Entities.Spawn("ill dynamo", new(2, 1, 15))!;
        sim.Networks.AddNode(User, new(3, 1, 15)).Throttle = 1000;
        sim.Machines.Faults.Set(machine, "dry bearing", 800);
        var source = sim.Networks.Nodes.Single(n => n.Ports.Any(p => p.Role == NetworkPortRole.Output));
        Until(sim, () => source.TotalCycles > 1, 6000);
        Assert.Equal(800, source.Slowed);
        for (int n = 0; n < 40; n++)
        {
            Run(sim, 41);
            byte[] file = Save(sim);
            var copy = Made(new Simulation(Floor(1)));
            WorldSerializer.LoadInto(copy.World, new MemoryStream(file));
            Assert.True(copy.Hoists.CanGo(copy.Hoists.Find("lift")!, 1, 0)); // before anything else is asked
            for (int t = 0; t < 41; t++)
            {
                copy.Step();
                Assert.True(copy.Hoists.CanGo(copy.Hoists.Find("lift")!, 1, 0));
            }
            var on = Made(new Simulation(Floor(1)));
            WorldSerializer.LoadInto(on.World, new MemoryStream(file));
            Run(on, 41);
            Assert.True(Save(on).AsSpan().SequenceEqual(Save(copy)));
            var whole = Save(sim);
            Assert.Equal(file, whole);
            if (n % 8 != 0) continue;
            Run(sim, 41);
            Assert.True(Save(sim).AsSpan().SequenceEqual(Save(copy)), $"after save {n}");
        }
        Assert.True(sim.Hoists.CanGo(h, 1, 0));
    }

    /// <summary>However rarely it ran: when it is off, shut or cut from the wire it is remembered for a second, and one that is left for as long as that one takes.</summary>
    [Theory]
    [InlineData("off", false)]
    [InlineData("shut", false)]
    [InlineData("cut", false)]
    [InlineData("gone", false)]
    [InlineData("off", true)]
    public void ALongMemoryDoesNotOutliveItsSource(string how, bool another)
    {
        var (sim, h, _) = Electric();
        var nets = sim.Networks;
        var source = nets.AddNode(nets.Catalog.AddNode(new("rarest", 1, NetworkPortDef.Out(PlantKit.Power, 1)) { Period = 600 }), new(2, 1, 15));
        source.Opening = 100;
        nets.AddNode(User, new(4, 1, 15)).Throttle = 1000;
        if (another) nets.AddNode(Rare, new(3, 1, 15)).Opening = 1000;
        Until(sim, () => source.TotalCycles > 0, 60_000);
        Run(sim, 600);
        Assert.True(sim.Hoists.CanGo(h, 1, 0));
        ushort wire = nets.Catalog.KindId(PlantKit.Wire.Name);
        if (how == "off") source.Enabled = false;
        else if (how == "shut") source.Opening = 0;
        else if (how == "cut") Assert.True(nets.RemoveSegment(new(3, 1, 15), wire));
        else nets.RemoveNode(source);
        int yes = 0;
        for (int t = 0; t < 1200; t++)
        {
            sim.Step();
            if (sim.Hoists.CanGo(h, 1, 0)) yes++;
        }
        Assert.InRange(yes, another ? 1200 : 54, another ? 1200 : 72);
    }

    [Fact]
    public void SomethingThatGathersItsFuelSlowly()
    {
        var env = new TrickleEnvironment();
        var (sim, h, _) = Electric();
        sim.Networks.Environment = env;
        var burner = sim.Networks.AddNode(Burner, new(2, 1, 15));
        sim.Networks.AddNode(User, new(3, 1, 15)).Throttle = 1000;
        sim.Spawn("a", new(3, 1, 5));
        Run(sim, 120);
        long made = burner.TotalCycles;
        for (int t = 0; t < 600; t++)
        {
            sim.Step();
            Assert.Equal((Reason.None, HoistState.Resting), (Why(sim), sim.Hoists.StateOf(h)));
            sim.Stop(sim.Agents[0]);
        }
        Assert.InRange(burner.TotalCycles - made, 20, 30);
    }

    /// <summary>One unit of fuel a step, whatever is asked.</summary>
    private sealed class TrickleEnvironment : INetworkEnvironment
    {
        public int Take(Int3 cell, NetworkMediumDef medium, int max) => Math.Min(1, max);
        public int Emit(Int3 cell, NetworkMediumDef medium, int amount) => 0;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    public void ThroughMachinesThatMakeCurrentOutOfCurrent(int inARow)
    {
        var sim = Ready(Gallery());
        Basket(sim, "cage", 5, up: false);
        sim.Hoists.Add(new HoistSpec("lift", "cage") { Weight = 200_000, Node = "w" });
        var nets = sim.Networks;
        ushort wire = nets.Catalog.KindId(PlantKit.Wire.Name);
        // Each takes in its own cell and gives in the next one, and the pieces of wire do not touch.
        for (int x = 0; x <= inARow; x++) Assert.True(nets.AddSegment(new(2 + x, 1, 15), wire, NetworkSides.None));
        for (int x = 0; x < inARow; x++) nets.AddNode(Changer, new(2 + x, 1, 15));
        nets.AddNode(PlantKit.HoistMachines.Single(d => d.Name == "electric_winch"), new(2 + inARow, 1, 15)).Name = "w";
        sim.Spawn("a", new(3, 1, 5));
        Run(sim, 60);
        Assert.Equal(Reason.Unreachable, Why(sim));
        var source = nets.AddNode(Dynamo, new(2, 1, 15));
        Run(sim, 60);
        Assert.Equal((Reason.None, Reason.None), (Why(sim), Why(Load(Save(sim)))));
        sim.Stop(sim.Agents[0]);
        var h = sim.Hoists.Find("lift")!;
        Up(sim, h);
        sim.Movers.GoTo(h.Mover, "down");
        Until(sim, () => h.Mover.CurrentStop == "down");
        // Without it the first who draws empties what is left in them.
        source.Enabled = false;
        sim.Networks.AddNode(User, new(2 + inARow, 1, 15)).Throttle = 1000;
        Run(sim, 60 + Second);
        Assert.Equal(Reason.Unreachable, Why(sim));
    }

    [Fact]
    public void OneMadeAnewHasPowerBeforeAnythingIsRemembered()
    {
        var (sim, h, nodes) = Electric(Dynamo);
        sim.Spawn("a", new(3, 1, 5));
        Run(sim, 60);
        // The hoist, then the winch: no step in between.
        sim.Hoists.Remove(h);
        h = sim.Hoists.Add(new HoistSpec("lift", "cage") { Weight = 200_000, Node = "w" });
        Assert.Equal((0, Reason.None), (h.PowerLasts, Why(sim)));
        sim.Stop(sim.Agents[0]);
        Run(sim, 12);
        Assert.Equal(10, h.PowerLasts);
        var nets = sim.Networks;
        var winch = nets.FindNode("w")!;
        nets.RemoveNode(winch);
        nodes[0].Enabled = false;
        nets.AddNode(winch.Def, new(7, 1, 15)).Name = "w";
        Assert.Equal(Reason.Unreachable, Why(sim)); // that there was power was said of the other one
        nodes[0].Enabled = true;
        Assert.Equal(Reason.None, Why(sim));
    }

    [Fact]
    public void AskingChangesNothing()
    {
        var (asked, h, nodes) = Electric(Slow, Small, User);
        var (alone, _, others) = Electric(Slow, Small, User);
        foreach (var sim in new[] { asked, alone }) sim.Spawn("a", new(3, 1, 5));
        nodes[2].Throttle = others[2].Throttle = 40;
        for (int t = 0; t < 900; t++)
        {
            if (t == 300) nodes[0].Enabled = others[0].Enabled = false;
            if (t == 500) nodes[0].Enabled = others[0].Enabled = true;
            if (t == 600) { asked.Movers.GoTo(h.Mover, "up"); alone.Movers.GoTo(alone.Hoists.Find("lift")!.Mover, "up"); }
            for (int i = 0; i < 3; i++) _ = (asked.Hoists.StateOf(h), h.Comes(h.Mover, "up"), h.Takes(h.Mover, asked.Agents[0], 0, 1));
            asked.Step();
            alone.Step();
            Assert.True(Save(asked).AsSpan().SequenceEqual(Save(alone)), $"tick {t}");
        }
    }

    [Fact]
    public void ACopyRemembersAsLong()
    {
        var (sim, h, nodes) = Electric(Dynamo);
        sim.Spawn("a", new(3, 1, 5));
        Run(sim, 60);
        nodes[0].Enabled = false;
        int yes = 0;
        var copies = new List<Simulation>();
        for (int t = 0; t < 90; t++)
        {
            sim.Step();
            foreach (var c in copies) c.Step();
            var state = sim.Hoists.CanGo(h, 1, 0);
            if (state) yes++;
            Assert.All(copies, c => Assert.Equal(state, c.Hoists.CanGo(c.Hoists.Find("lift")!, 1, 0)));
            if (t % 7 == 0) copies.Add(Load(Save(sim)));
        }
        Assert.InRange(yes, 54, 66);
        Assert.Equal(h.PowerLasts, copies[0].Hoists.Find("lift")!.PowerLasts);
    }

    /// <summary>A cage that wants down, with something under it, and power for 6 of every 12 ticks: it is heavier on the other end, so down takes power.</summary>
    private static (Simulation Sim, Hoist Hoist, NetworkNode Motor, List<MoverEventKind> Told) Pressing()
    {
        var sim = Gallery();
        Basket(sim, "cage", 5, up: true, m => m with { OnAgent = MoverRule.Crush });
        var h = sim.Hoists.Add(new HoistSpec("coal", "cage") { Weight = 200_000, Counterweight = 400_000, Node = "w" });
        var (motor, _) = Shaft(sim, "w");
        Run(sim, 120);
        var told = new List<MoverEventKind>();
        sim.Movers.Happened += e => { if (e.Kind is MoverEventKind.Blocked or MoverEventKind.Crushed) told.Add(e.Kind); };
        return (sim, h, motor, told);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PowerThatComesAndGoesMakesNothingNewOfABlock(bool somebody)
    {
        var (sim, h, _, told) = Pressing();
        var winch = sim.Networks.FindNode("w")!;
        if (somebody) sim.Spawn("a", new(6, 1, 5));
        else sim.World.SetSolid(new(6, 2, 5), sim.World.Materials.Id("stone"));
        sim.Movers.GoTo(h.Mover, "down");
        Until(sim, () => told.Contains(MoverEventKind.Blocked));
        told.Clear();
        int without = 0;
        for (int t = 0; t < 1200; t++)
        {
            winch.Enabled = t % 12 >= 6;
            sim.Step();
            without += h.Pace == 0 ? 1 : 0;
            Assert.Equal(HoistState.Blocked, sim.Hoists.StateOf(h));
        }
        Assert.InRange(without, 500, 700);
        Assert.DoesNotContain(MoverEventKind.Blocked, told);
        Assert.InRange(told.Count, somebody ? 15 : 0, somebody ? 21 : 0);
    }

    [Fact]
    public void NorOfWhatThoseOnItWouldRunInto()
    {
        var (sim, h, _, _) = Driven();
        var winch = sim.Networks.FindNode("coal winch")!;
        Put(sim, "crate", new(6, 1, 5));
        Put(sim, "crate", new(6, 2, 5));
        sim.World.SetSolid(new(6, 3, 5), sim.World.Materials.Id("stone"));
        var told = new List<MoverEventKind>();
        sim.Movers.Happened += e => { if (e.Kind is MoverEventKind.Blocked or MoverEventKind.Crushed) told.Add(e.Kind); };
        sim.Movers.GoTo(h.Mover, "up");
        Until(sim, () => told.Count > 0);
        for (int t = 0; t < 1200; t++)
        {
            winch.Enabled = t % 12 >= 6;
            sim.Step();
            Assert.Equal(HoistState.Blocked, sim.Hoists.StateOf(h));
        }
        Assert.Single(told);
    }

    /// <summary>What was in the way is forgotten after a second without power; when it last pressed on somebody is not.</summary>
    [Theory]
    [InlineData(90)]
    [InlineData(150)]
    public void ALongerGapPressesNoSooner(int without)
    {
        var (sim, h, _, told) = Pressing();
        var winch = sim.Networks.FindNode("w")!;
        sim.Spawn("a", new(6, 1, 5));
        sim.Movers.GoTo(h.Mover, "down");
        Until(sim, () => told.Contains(MoverEventKind.Crushed));
        var at = new List<int>();
        sim.Movers.Happened += e => { if (e.Kind == MoverEventKind.Crushed) at.Add((int)sim.Tick); };
        var copies = new Queue<Simulation>();
        for (int t = 0; t < 1200; t++)
        {
            bool on = t % (without + 12) >= without;
            winch.Enabled = on;
            foreach (var c in copies) c.Networks.FindNode("w")!.Enabled = on;
            sim.Step();
            foreach (var c in copies) c.Step();
            if (t % 5 != 0) continue;
            byte[] file = Save(sim);
            if (copies.Count == 6) Assert.True(file.AsSpan().SequenceEqual(Save(copies.Dequeue())), $"tick {t}");
            copies.Enqueue(Load(file));
        }
        Assert.True(at.Count >= 5);
        for (int i = 1; i < at.Count; i++) Assert.True(at[i] - at[i - 1] >= 60, $"{at[i - 1]}, {at[i]}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatWasInTheWayIsForgottenAfterASecondWithoutPower(bool somebody)
    {
        var (sim, h, motor, told) = Pressing();
        var a = sim.Spawn("a", somebody ? new(6, 1, 5) : new(2, 1, 2));
        if (!somebody) sim.World.SetSolid(new(6, 2, 5), sim.World.Materials.Id("stone"));
        sim.Movers.GoTo(h.Mover, "down");
        Until(sim, () => told.Contains(MoverEventKind.Blocked));
        motor.Enabled = false;
        sim.Networks.FindNode("w")!.Enabled = false;
        Run(sim, 40);
        Assert.NotNull(h.Mover.BlockedBy);
        sim.Teleport(a, new(2, 1, 2));
        sim.World.SetSolid(new(6, 2, 5), MaterialTable.Air);
        Run(sim, 40);
        Assert.Equal((null, HoistState.NoPower), (h.Mover.BlockedBy, sim.Hoists.StateOf(h)));
    }
}
