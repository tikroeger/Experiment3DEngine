using Sim;
using Xunit;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>Leather belts between shafts: they hold by friction, slip when too much is asked of them, and shield what drives them.</summary>
public class BeltDriveTests(ITestOutputHelper output)
{
    /// <summary>A shaft that is driven, a second one behind a belt or a gear, and something to drive on it.</summary>
    private sealed class Bench
    {
        public readonly NetworkSim Net = new();
        public readonly NetworkNode Motor, Join, Load;
        private readonly ushort _shaft;

        public Bench(NetworkNodeDef join, int drives, int load, int wheel = 4000)
        {
            var c = Net.Catalog;
            PlantKit.AddWorksTo(c);
            _shaft = c.KindId("shaft");
            Net.AddSegment(new(-3, 0, 0), _shaft);
            Net.AddSegment(new(0, 0, 1), _shaft);
            Motor = Net.AddNode(new NetworkNodeDef("motor", drives, NetworkPortDef.Out("rotation", 1) with { UpTo = 300, Flywheel = wheel }), new(-3, 0, 0));
            Join = Net.AddNode(join, new(0, 0, 0));
            Load = Net.AddNode(new NetworkNodeDef("lathe", load, NetworkPortDef.In("rotation", 1) with { From = 100, Full = 300, Flywheel = 1000 }), new(0, 0, 1));
        }

        public int Drives => Net.StateAt(new(-3, 0, 0), _shaft).Speed;
        public int Driven => Net.StateAt(new(0, 0, 1), _shaft).Speed;
        public void Run(int steps) { for (int i = 0; i < steps; i++) Net.Step(); }
        public override string ToString() => $"{Drives} drives {Driven}, slips {Join.Slips}, in {Join.Flow(0)}, out {-Join.Flow(1)}";
    }

    private static NetworkNodeDef Belt(int rate = 100, int to = 1, int from = 1) => PlantKit.BeltDrive("belt", rate, new(-3, 0, 0), to, from);

    [Fact]
    public void ABeltCarriesWhatItCanWithoutLossAndStartsWhatStands()
    {
        var bench = new Bench(Belt(), 200, 60);
        bench.Run(3);
        Assert.True(bench.Join.Slips > 100, "a shaft that stands is not taken along at once");
        bench.Run(1500);
        output.WriteLine($"{bench}");
        Assert.InRange(bench.Driven, 285, 305);
        Assert.InRange(bench.Join.Slips, 0, 30);
        Assert.InRange(-bench.Join.Flow(1), bench.Join.Flow(0) * 97 / 100, bench.Join.Flow(0));
    }

    [Fact]
    public void TooMuchMakesItSlipAndTheEngineBehindItHardlyNotices()
    {
        var belt = new Bench(Belt(), 200, 180);
        var gear = new Bench(PlantKit.BeltDrive("gear", 1000, new(-3, 0, 0)) with { Link = new(1000) }, 140, 180);
        belt.Run(1500);
        gear.Run(1500);
        output.WriteLine($"belt: {belt}; gear: {gear}");
        Assert.InRange(belt.Join.Slips, 150, 900);
        Assert.True(belt.Drives > 285 && belt.Driven < 260);
        // Over a gear the engine is dragged down with it.
        Assert.True(gear.Drives < 260 && gear.Driven > gear.Drives * 4 / 5);
        // What is lost is lost at the belt: it takes more than it gives.
        Assert.True(belt.Join.Flow(0) > -belt.Join.Flow(1) * 115 / 100);
        // Less to do is not enough: what slips has hardly any pull. Taken off for a moment, it holds again.
        belt.Load.Opening = 300;
        belt.Run(300);
        Assert.True(belt.Join.Slips > 100);
        belt.Load.Enabled = false;
        belt.Run(100);
        belt.Load.Enabled = true;
        belt.Run(300);
        output.WriteLine($"with a third of the load: {belt}");
        Assert.InRange(belt.Join.Slips, 0, 30);
    }

    [Fact]
    public void PulleysOfTwoSizesChangeTheSpeedAndAShutBeltLetsTheMachineStand()
    {
        var slow = new Bench(Belt(200, 1, 2), 200, 30);
        slow.Run(1500);
        output.WriteLine($"one to two: {slow}");
        Assert.InRange(slow.Driven, slow.Drives * 45 / 100, slow.Drives * 52 / 100);
        slow.Join.Opening = 0;
        slow.Run(1500);
        Assert.True(slow.Driven < 10 && slow.Drives > 285);
        Assert.Equal(0, slow.Join.Slips);
    }

    [Fact]
    public void ADemandTakesWhatIsWantedAndLessFromAShaftThatIsDraggedDown()
    {
        var bench = new Bench(Belt(1000), 100, 1);
        var town = bench.Net.AddNode(PlantKit.Demand("town", "rotation", 200), new(0, 0, 1));
        foreach (int wanted in new[] { 0, 60, 80, 150, 200 })
        {
            town.Opening = wanted * 5;
            bench.Run(1500);
            output.WriteLine($"wanted {wanted}: got {town.Flow(0)} at {bench.Driven}");
            Assert.InRange(town.Flow(0), Math.Min(wanted, 90) - 8, Math.Min(wanted, 100) + 2);
        }
        Assert.InRange(bench.Driven, 200, 270);
    }

    [Fact]
    public void AStretchedBeltSlipsUnderALoadItCarriedAndBurnsTheFasterForIt()
    {
        var sim = PlantBuildTests.Yard();
        PlantMachines.AddTo(sim, works: true);
        PlantFaults.AddTo(sim);
        sim.Building.Funds = null;
        var nets = sim.Networks;
        ushort shaft = nets.Catalog.KindId("shaft");
        var belt = PlantBuildTests.Put(sim, "belt_drive", new(10, 1, 10));
        nets.AddSegment(new(7, 1, 10), shaft);
        nets.AddSegment(new(10, 1, 11), shaft);
        nets.AddNode(new NetworkNodeDef("motor", 300, NetworkPortDef.Out("rotation", 1) with { UpTo = 300, Flywheel = 4000 }), new(7, 1, 10));
        nets.AddNode(new NetworkNodeDef("lathe", 80, NetworkPortDef.In("rotation", 1) with { From = 100, Full = 300, Flywheel = 1000 }), new(10, 1, 11));
        var node = sim.Machines.Of(belt)!.Node!;
        var faults = sim.Machines.Faults;
        void Run(int seconds) { for (int i = 0; i < seconds * 60; i++) sim.Step(); }
        Run(60);
        int before = faults.Value(belt, "slipping_belt");
        Run(60);
        int slow = faults.Value(belt, "slipping_belt") - before;
        Assert.InRange(node.Slips, 0, 40);
        faults.Set(belt, "slipping_belt", 700);
        Run(20);
        int slips = node.Slips, from = faults.Value(belt, "slipping_belt");
        Run(40);
        int fast = (faults.Value(belt, "slipping_belt") - from) * 60 / 40;
        output.WriteLine($"in a minute {slow} when it holds, {fast} when it slips by {slips}");
        Assert.True(slips > 100);
        Assert.True(fast > 3 * slow && slow is > 5 and < 20);
        Assert.Equal(MachineReason.Running, faults.WhyNotMend(sim.Machines.Of(belt)!, "slipping_belt"));
    }
}
