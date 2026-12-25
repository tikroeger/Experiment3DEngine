using Sim;

namespace Sim.Tests;

/// <summary>Machines (section 30) whose node is one of the plant kit (section 29): what the two need of each other.</summary>
public class MachineNodeTests
{
    private static readonly Int3 Place = new(4, 1, 4), Elsewhere = new(6, 1, 4);

    /// <summary>A long boiler with water on a firebox that is a machine, and a gauge and a governor for its damper.</summary>
    private static Simulation Hearth()
    {
        var defs = EntityDefTable.CreateDefault();
        defs.Add(new EntityDef("hearth") { BlocksMovement = true });
        var w = new World(PlantTests.Materials(), defs);
        w.SetSolidBox(new(0, 0, 0), new(11, 0, 9), w.Materials.Id("stone"));
        var sim = new Simulation(w);
        Define(sim);
        var net = sim.Networks;
        for (int x = 3; x <= 7; x++) Assert.True(net.AddSegment(new(x, 2, 4), net.Catalog.KindId("boiler")));
        net.Put(new(3, 2, 4), net.Catalog.KindId("boiler"), "water", 1000, 20);
        Assert.NotNull(sim.Entities.Spawn("hearth", Place));
        return sim;
    }

    private static void Define(Simulation sim)
    {
        PlantKit.AddTo(sim.Networks.Catalog);
        sim.Machines.Add(new MachineDef("hearth") { Node = PlantKit.Firebox() });
    }

    private static void Steps(Simulation sim, int n)
    {
        for (int i = 0; i < n * Simulation.MaterialInterval; i++) sim.Step();
    }

    private static byte[] Save(Simulation sim)
    {
        using var file = new MemoryStream();
        WorldSerializer.Save(sim.World, file);
        return file.ToArray();
    }

    private static Simulation Load(byte[] file)
    {
        var defs = EntityDefTable.CreateDefault();
        defs.Add(new EntityDef("hearth") { BlocksMovement = true });
        var sim = new Simulation(new World(PlantTests.Materials(), defs));
        Define(sim);
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        return sim;
    }

    [Fact]
    public void AFireThatBurnsNowAndThenRunsAllTheTimeAndStopsAWhileAfterItsLastCoal()
    {
        var sim = Hearth();
        ushort coal = sim.World.Materials.Id("coal");
        sim.World.SetFill(Place, coal, 60);
        var hearth = Assert.Single(sim.Machines.All);
        var seen = new List<(int Step, MachineStatus Status, bool Cycle)>();
        for (int i = 0; i < 900; i++)
        {
            Steps(sim, 1);
            seen.Add((i, hearth.Status, hearth.Node!.LastCycles > 0));
        }
        int first = seen.FindIndex(s => s.Cycle), last = seen.FindLastIndex(s => s.Cycle);
        int ends = seen.FindLastIndex(s => s.Status == MachineStatus.Runs);
        Assert.True(last - first > 300 && last < 750, $"burnt from {first} to {last}");
        Assert.Contains(seen, s => s.Step > first && s.Step < last && !s.Cycle); // it does not burn on every step,
        Assert.All(seen.Where(s => s.Step >= first && s.Step <= last), s => Assert.Equal(MachineStatus.Runs, s.Status)); // and yet it runs
        Assert.InRange(ends - last, 40, 110); // five seconds of standing still, after what it takes to die down
        Assert.DoesNotContain(seen, s => s.Step > ends && s.Status == MachineStatus.Runs);
        Assert.Equal((MachineStatus.Waits, "coal"), (hearth.Status, hearth.For));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // moved before the first step after a load, when the networks have not read their file yet
    public void AMachineThatIsMovedKeepsHowItIsSetAndWhatGovernsIt(bool afterLoad)
    {
        var sim = Hearth();
        var net = sim.Networks;
        var node = sim.Machines.All[0].Node!;
        node.Name = "fire";
        node.Throttle = 1;
        net.SetPriority(node, 3);
        var glass = net.AddGauge("glass", NetworkQuantity.Level, new(3, 2, 4), net.Catalog.KindId("boiler"));
        Assert.True(net.Catalog.TryNode("hand_pump", out var kit));
        var pump = net.AddNode(kit!, new(9, 1, 8));
        var first = net.AddControl(glass, node, 100); // would shut it
        var other = net.AddControl(glass, pump, 1000);
        var second = net.AddControl(glass, node, 600, 200); // has the last word
        var off = net.AddControl(glass, node, 50);
        off.Enabled = false;
        Steps(sim, 2);
        Assert.InRange(glass.Value, 450, 550);
        int opening = (600 - glass.Value) * 5;
        Assert.Equal(opening, node.Opening);

        if (afterLoad)
        {
            sim = Load(Save(sim));
            net = sim.Networks;
        }
        Assert.True(sim.Entities.PlaceInCells(sim.Machines.All[0].Entity!, Elsewhere, 1));
        sim.Machines.Refresh();
        var moved = sim.Machines.All[0].Node!;
        Assert.Equal((Elsewhere, "fire", opening, 1, 3), (moved.Cell, moved.Name, moved.Opening, moved.Throttle, moved.Priority));
        Assert.Same(moved, net.FindNode("fire"));
        Assert.Equal(new[] { first.Id, other.Id, second.Id, off.Id }, net.Controls.Select(c => c.Id));
        Assert.Equal(new[] { true, false, true, true }, net.Controls.Select(c => c.Node == moved));
        Assert.Equal(new[] { true, true, true, false }, net.Controls.Select(c => c.Enabled));
        if (!afterLoad) Assert.Equal(new[] { first, other, second, off }, net.Controls); // whoever holds one still has it

        // It goes on governing, in the same order.
        net.Controls[2].Target = 700;
        Steps(sim, 2);
        Assert.Equal(Math.Min(1000, (700 - net.FindGauge("glass")!.Value) * 5), moved.Opening);
        net.Controls[2].Target = 560;
        Steps(sim, 2);
        Assert.Equal((560 - net.FindGauge("glass")!.Value) * 5, moved.Opening);

        // And a file made afterwards says the same.
        var twin = Load(Save(sim));
        foreach (var s in new[] { sim, twin }) Steps(s, 30);
        Assert.Equal(Save(sim), Save(twin));
    }
}
