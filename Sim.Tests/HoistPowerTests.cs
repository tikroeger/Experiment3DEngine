using Sim;
using static Sim.Tests.MoverTestWorld;
using static Sim.Tests.HoistTestWorld;

namespace Sim.Tests;

/// <summary>Whether a wire has power for a hoist: the same right after a load as before it, whoever else is on it, and whatever comes and goes.</summary>
public class HoistPowerTests
{
    private static readonly NetworkNodeDef Dynamo = new("dynamo", 10, NetworkPortDef.Out(PlantKit.Power, 1));
    /// <summary>A cycle every fourth step: in between there is nothing in its outlet when all is taken.</summary>
    private static readonly NetworkNodeDef Slow = new("slow dynamo", 1, NetworkPortDef.Out(PlantKit.Power, 4)) { Period = 4 };
    private static readonly NetworkNodeDef User = new("user", 1000, NetworkPortDef.In(PlantKit.Power, 1));
    private static readonly NetworkNodeDef Small = new("small store", 0, NetworkPortDef.Store(PlantKit.Power, 50));
    private static readonly NetworkNodeDef Large = new("large store", 0, NetworkPortDef.Store(PlantKit.Power, 1_000_000));
    private static readonly NetworkNodeDef Changer = new("changer", 20, NetworkPortDef.In(PlantKit.Power, 1), NetworkPortDef.Out(PlantKit.Power, 1) with { Offset = new(1, 0, 0) });

    private static Simulation Ready(Simulation sim)
    {
        Known(sim);
        foreach (var def in new[] { Dynamo, Slow, User, Small, Large, Changer })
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

    private static Reason Why(Simulation sim) => sim.OrderMove(sim.Agents[0], new(12, Top, 5)).Why;

    [Fact]
    public void RightAfterALoadItIsAsItWas()
    {
        var (sim, _, _) = Electric(Dynamo);
        sim.Spawn("a", new(3, 1, 5));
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
        // Between the two it is another matter, and at once.
        Assert.True(nets.RemoveSegment(new(5, 1, 15), wire));
        Assert.Equal(Reason.Unreachable, Why(sim));
        Wire(sim, 5, 5);
        Assert.Equal(Reason.None, Why(sim));
        nodes[0].Enabled = false;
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

    [Fact]
    public void ADynamoWhoseShaftStandsGivesNothingThoughSomethingIsLeftInIt()
    {
        var (sim, h, _) = Electric();
        var nets = sim.Networks;
        for (int x = 2; x < 5; x++) nets.AddSegment(new(x, 1, 15), nets.Catalog.KindId(PlantKit.Shaft.Name), NetworkSides.XNeg | NetworkSides.XPos);
        var motor = nets.AddNode(Motor, new(2, 1, 15));
        Assert.True(nets.Catalog.TryNode("generator", out var def));
        var dynamo = nets.AddNode(def!, new(4, 1, 15));
        sim.Spawn("a", new(3, 1, 5));
        Run(sim, 200);
        Assert.Equal(Reason.None, Why(sim));
        sim.Stop(sim.Agents[0]);
        motor.Enabled = false;
        Until(sim, () => nets.Reading(dynamo, 0) < 200, 60_000);
        Assert.True(dynamo.Level(1) > 0);
        sim.Movers.GoTo(h.Mover, "up");
        Assert.Equal((Reason.Unreachable, HoistState.NoPower), (Why(sim), sim.Hoists.StateOf(h)));
        Assert.Equal(Reason.Unreachable, Why(Load(Save(sim))));
        motor.Enabled = true;
        Until(sim, () => h.Mover.CurrentStop == "up");
    }

    [Fact]
    public void ThroughAMachineThatMakesCurrentOutOfCurrent()
    {
        // Two wires with a changer between them; and one that only feeds itself.
        var (sim, h, _) = Electric();
        var nets = sim.Networks;
        ushort wire = nets.Catalog.KindId(PlantKit.Wire.Name);
        sim.Spawn("a", new(3, 1, 5));
        Assert.True(nets.AddNode(Changer, new(6, 1, 15)).Enabled);
        Run(sim, 60);
        Assert.Equal(Reason.Unreachable, Why(sim)); // it goes round in a ring
        Assert.True(nets.RemoveSegment(new(6, 1, 15), wire));
        Assert.True(nets.AddSegment(new(6, 1, 15), wire, NetworkSides.XNeg));
        var source = nets.AddNode(Dynamo, new(2, 1, 15));
        Run(sim, 60);
        Assert.Equal((Reason.None, Reason.None), (Why(sim), Why(Load(Save(sim)))));
        source.Enabled = false;
        Assert.Equal(Reason.Unreachable, Why(sim));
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatGoesAwayWhileThereIsNoPowerIsForgotten(bool somebody)
    {
        var (sim, h, motor, told) = Pressing();
        var a = sim.Spawn("a", somebody ? new(6, 1, 5) : new(2, 1, 2));
        if (!somebody) sim.World.SetSolid(new(6, 2, 5), sim.World.Materials.Id("stone"));
        sim.Movers.GoTo(h.Mover, "down");
        Until(sim, () => told.Contains(MoverEventKind.Blocked));
        motor.Enabled = false;
        sim.Networks.FindNode("w")!.Enabled = false;
        (h.Paid, h.Pace) = (0, 0);
        Run(sim, 60);
        Assert.NotNull(h.Mover.BlockedBy);
        sim.Teleport(a, new(2, 1, 2));
        sim.World.SetSolid(new(6, 2, 5), MaterialTable.Air);
        Run(sim, 2);
        Assert.Equal((null, HoistState.NoPower), (h.Mover.BlockedBy, sim.Hoists.StateOf(h)));
    }
}
