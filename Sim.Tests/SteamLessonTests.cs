using Sim.Levels;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>What a level of the steam game teaches has to be so in the simulation. Each of these is something a player is to find out by themselves.</summary>
public class SteamLessonTests(ITestOutputHelper output)
{
    /// <summary>Fires on a chimney that is only so wide (of 1000), the last of them open so far: heat a step for the boiler, and coal burnt a second.</summary>
    private (double Heat, double Coal, int Smoke) Fires(int fires, int width, int last)
    {
        var row = new DraughtTests.Row(fires, "short_chimney");
        row.Chimney!.Opening = width;
        row.Fires[^1].Opening = last;
        row.Run(200);
        long heat = 0, coal = -row.Fires.Sum(f => f.TotalCycles);
        for (int i = 0; i < 3000; i++)
        {
            row.Stoke();
            row.Net.Step();
            heat -= row.Fires.Sum(f => (long)f.Flow(1));
        }
        coal += row.Fires.Sum(f => f.TotalCycles);
        output.WriteLine($"{fires} fires, chimney {width}, last {last}: heat {heat / 3000.0:0.0}, coal {coal / 300.0:0.00}; {row.Now}");
        return (heat / 3000.0, coal / 300.0, row.Fires[0].Smoke);
    }

    /// <summary>To shut one fire a little gives less steam and not more, but more of it for the coal, and less smoke.</summary>
    [Fact]
    public void ShuttingOneOfTwoFiresOnANarrowChimneySavesCoalAndCostsSteam()
    {
        var before = Fires(2, 500, 1000);
        foreach (int last in new[] { 700, 400, 100 })
        {
            var now = Fires(2, 500, last);
            Assert.True(now.Heat < before.Heat && now.Heat / now.Coal > before.Heat / before.Coal && now.Smoke < before.Smoke, $"{last}: {now} after {before}");
            before = now;
        }
    }

    /// <summary>On a chimney that is much too narrow the last fire burns its coal for next to nothing.</summary>
    [Fact]
    public void AFireTooManyBurnsCoalForNothing()
    {
        var all = Fires(4, 250, 1000);
        var three = Fires(4, 250, 0);
        Assert.InRange(three.Heat / all.Heat, 0.95, 1.02);
        Assert.InRange(three.Coal / all.Coal, 0.75, 0.90);
        Assert.True(three.Smoke < all.Smoke);
    }

    /// <summary>A governor gives way under load by as much as its band is wide, and one without a band hunts.</summary>
    [Fact]
    public void AGovernedEngineSagsByTheBandOfItsGovernor()
    {
        foreach (int band in new[] { 60, 30, 10 })
        {
            var (low, high) = Governed(band, 250);
            var (lowFull, highFull) = Governed(band, 1000);
            Assert.True(high - low <= 3 && highFull - lowFull <= 3, "it runs steadily");
            Assert.InRange(low - lowFull, band * 35 / 100, band * 70 / 100);
        }
        var hunts = Governed(0, 500);
        Assert.True(hunts.High - hunts.Low > 15);

        (int Low, int High) Governed(int band, int share)
        {
            var net = new NetworkSim();
            var c = net.Catalog;
            PlantKit.AddWorksTo(c);
            NetworkNodeDef Def(string name) => c.Nodes.First(n => n.Name == name);
            ushort boiler = c.AddKind(PlantKit.WaterTubes with { Name = "endless", VolumePerCell = 1_000_000, Stands = 9000 }), shaft = c.KindId("shaft");
            net.AddSegment(new(-1, 0, 0), boiler);
            net.AddSegment(new(1, 0, 0), shaft);
            net.AddSegment(new(0, 1, 0), c.KindId("exhaust_pipe"));
            net.AddNode(Def("exhaust_head"), new(0, 1, 0));
            var engine = net.AddNode(Def("slide_engine"), new(0, 0, 0));
            net.Put(new(-1, 0, 0), boiler, "water", 600_000, 160);
            net.AddNode(new NetworkNodeDef("fire", 200_000, NetworkPortDef.Out("heat", 1) with { UpTo = 160 }), new(-1, 0, 0));
            net.AddNode(new NetworkNodeDef("load", 70, NetworkPortDef.In("rotation", 1)), new(1, 0, 0)).Opening = share;
            net.AddControl(net.AddGauge("tacho", NetworkQuantity.Speed, new(1, 0, 0), shaft), engine, 300, band);
            int low = int.MaxValue, high = 0;
            for (int i = 0; i < 1800; i++)
            {
                net.Step();
                if (i < 1200) continue;
                int turns = net.StateAt(new(1, 0, 0), shaft).Speed;
                (low, high) = (Math.Min(low, turns), Math.Max(high, turns));
            }
            output.WriteLine($"band {band}, load {share}: {low} to {high}, opening {engine.Opening}");
            return (low, high);
        }
    }

    /// <summary>A belt in a level file from the line shaft of one floor to a machine on the floor below, turned to any side.</summary>
    [Theory]
    [InlineData("n", 1, 0)] [InlineData("e", 0, 1)] [InlineData("s", -1, 0)] [InlineData("w", 0, -1)]
    public void ABeltInALevelDrivesTheStoreyBelow(string facing, int x, int z)
    {
        string text = $"""
            level 1
            size 24 12 24
            legend
            # = solid stone
            end
            box # 0,0,0..23,0,23
            box # 0,4,0..23,4,9
            box # 0,4,11..23,4,23
            box # 0,4,10..9,4,10
            box # 11,4,10..23,4,10
            object storey_belt 10,1,10 facing={facing}
            """;
        var level = LevelReader.Read(text, new LevelReadOptions { Materials = MaterialTables.CreateFlammable(), NewWorld = m => new World(m, EntityDefTable.CreateDefault()) });
        var sim = new Simulation(level.World);
        PlantMachines.AddTo(sim, works: true, fuel: null, ash: null);
        Assert.Empty(LevelPlant.Spawn(sim, level));
        var nets = sim.Networks;
        ushort shaft = nets.Catalog.KindId("shaft");
        Int3 above = new(10, 5, 10), below = new(10 + x, 1, 10 + z);
        nets.AddSegment(above, shaft);
        nets.AddSegment(below, shaft);
        nets.AddNode(new NetworkNodeDef("motor", 300, NetworkPortDef.Out("rotation", 1) with { UpTo = 300, Flywheel = 4000 }), above);
        for (int i = 0; i < 1800; i++) sim.Step();
        Assert.InRange(nets.StateAt(below, shaft).Speed, 270, 300);
    }
}
