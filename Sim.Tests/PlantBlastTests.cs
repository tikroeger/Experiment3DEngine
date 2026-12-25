using Sim;

namespace Sim.Tests;

/// <summary>Explosions and the pipes, shafts and boilers near them.</summary>
public class PlantBlastTests
{
    private static Simulation Hall()
    {
        var w = new World(PlantTests.Materials()) { AmbientTemperature = 15 };
        w.SetSolidBox(new(-10, 0, -10), new(10, 0, 10), w.Materials.Id("stone"));
        return new Simulation(w);
    }

    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    [Fact]
    public void ABlastBreaksPipesNearItWearsThoseFartherOffAndSparesWhatAWallShields()
    {
        var sim = Hall();
        var net = sim.Networks;
        PlantKit.AddTo(net.Catalog);
        net.Catalog.AddKind(new NetworkKindDef("plain", "sand") { VolumePerCell = 5 });
        ushort pipe = net.Catalog.KindId("water_pipe"), plain = net.Catalog.KindId("plain");
        for (int x = 1; x <= 6; x++) { net.AddSegment(new(x, 1, 0), pipe); net.AddSegment(new(x, 1, 0), plain); }
        net.AddSegment(new(-3, 1, 0), pipe);
        for (int z = -3; z <= 3; z++)
        for (int y = 1; y <= 5; y++) sim.World.SetSolid(new(-2, y, z), sim.World.Materials.Id("stone"));
        net.Put(new(1, 1, 0), pipe, "water", 200);
        var told = new List<NetworkAlarm>();
        net.Alarm += told.Add;
        sim.Structure.Explode(new(0, 1, 0), 6, 400);
        Assert.Equal(6, Enumerable.Range(1, 6).Count(x => net.NetworkAt(new(x, 1, 0), plain) >= 0)); // did not ask for it
        Assert.Equal(new[] { false, false, true, true, true, true }, Enumerable.Range(1, 6).Select(x => net.NetworkAt(new(x, 1, 0), pipe) >= 0));
        Assert.InRange(net.WearOf(new(3, 1, 0), pipe), 700, 999);
        Assert.True(net.WearOf(new(4, 1, 0), pipe) < net.WearOf(new(3, 1, 0), pipe));
        Assert.Equal(0, net.WearOf(new(-3, 1, 0), pipe));
        Assert.Equal(1, net.LeakCount);
        for (int i = 0; i < Simulation.MaterialInterval; i++) sim.Step(); // told with the next step of the world
        Assert.Equal(new[] { new Int3(1, 1, 0), new Int3(2, 1, 0) }, told.Where(a => a.What == NetworkAlarmKind.Burst).Select(a => a.Cell));
        Assert.True(net.Ledger("water").Leaked > 0);
    }

    [Fact]
    public void ABoilerTakesThePipesBesideItWithItAndASaveInAnyTickOnTheWayGoesOnTheSame()
    {
        Simulation Scene()
        {
            var sim = Hall();
            var net = sim.Networks;
            PlantKit.AddTo(net.Catalog);
            ushort boiler = net.Catalog.KindId("boiler"), pipe = net.Catalog.KindId("steam_pipe");
            for (int x = 0; x < 3; x++) net.AddSegment(new(x, 1, 0), boiler);
            for (int x = -4; x < 6; x++) net.AddSegment(new(x, 2, 0), pipe);
            net.Put(new(0, 1, 0), boiler, "water", 400, 500, beyond: true) /* (the cold iron takes much of it) */;
            return sim;
        }
        var sim = Scene();
        ushort steam = sim.Networks.Catalog.KindId("steam_pipe");
        int ticks = 0;
        while (sim.Networks.SegmentCount == 13 && ticks < 6000) { sim.Step(); ticks++; }
        Assert.InRange(ticks, 1, 5999);
        int left = sim.Networks.SegmentCount;
        for (int i = 0; i < 12; i++) sim.Step();
        Assert.True(sim.Networks.SegmentCount < 10, $"{left} {sim.Networks.SegmentCount}");
        Assert.True(sim.Networks.NetworkAt(new(5, 2, 0), steam) >= 0 || sim.Networks.NetworkAt(new(-4, 2, 0), steam) >= 0);
        var end = Saved(sim.World);
        for (int at = ticks - 8; at < ticks + 3; at++)
        {
            var again = Scene();
            for (int i = 0; i < at; i++) again.Step();
            var w = new World(PlantTests.Materials());
            var loaded = new Simulation(w);
            WorldSerializer.LoadInto(w, new MemoryStream(Saved(again.World)));
            PlantKit.AddTo(loaded.Networks.Catalog);
            for (int i = at; i < ticks + 12; i++) loaded.Step();
            Assert.Equal(end, Saved(w));
        }
    }

    [Fact]
    public void AHandlerThatLoadsWhileAPipeBreaksEndsTheBlast()
    {
        var sim = Hall();
        var net = sim.Networks;
        PlantKit.AddTo(net.Catalog);
        ushort pipe = net.Catalog.KindId("water_pipe");
        net.AddSegment(new(1, 1, 0), pipe);
        net.Put(new(1, 1, 0), pipe, "water", 30);
        sim.World.SetSolid(new(0, 1, 2), sim.World.Materials.Id("wood"));
        _ = sim.Structure;
        var file = Saved(sim.World);
        bool once = false;
        sim.World.Changed += _ =>
        {
            if (once) return;
            once = true;
            WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        };
        sim.Structure.Explode(new(0, 1, 0), 4, 5000);
        Assert.True(once);
        net.LoadPendingState();
        Assert.True(net.NetworkAt(new(1, 1, 0), pipe) >= 0);
        Assert.Equal(sim.World.Materials.Id("wood"), sim.World.GetSolid(new(0, 1, 2)));
        Assert.Equal(file, Saved(sim.World));
    }
}
