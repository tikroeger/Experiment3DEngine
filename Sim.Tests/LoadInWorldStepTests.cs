using Sim;

namespace Sim.Tests;

/// <summary>
/// A handler of a cell event loads a file while weather, networks, fill, heat and gas are in
/// the middle of their step: what they were doing must not go on in the loaded world.
/// </summary>
public class LoadInWorldStepTests
{
    private static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }

    private static MaterialTable Materials()
    {
        var t = MaterialTable.CreateDefault();
        t.Add(new("bog", MaterialKind.Solid, 0.3f, 0.3f, 0.2f) { Drain = 20 });
        return t;
    }

    private static readonly NetworkNodeDef Well = new("well", 90, NetworkPortDef.Out("water", 1));
    private static readonly NetworkNodeDef Teller = new("teller", 1, NetworkPortDef.Intake("rumour", 3), NetworkPortDef.Outlet("rumour", 2));

    private static void Catalog(NetworkSim net, Action<string>? told)
    {
        var c = net.Catalog;
        c.AddMedium(new NetworkMediumDef("rumour"));
        c.AddMedium(new NetworkMediumDef("water") { Material = "water" });
        c.AddKind(new NetworkKindDef("pipe", "water") { VolumePerCell = 100, Capacity = 200, LeakRate = 9 });
        c.AddNode(Well);
        c.AddNode(Teller);
        var env = (WorldNetworkEnvironment)net.Environment;
        env.TakeOther = (_, _, max) => { told?.Invoke("Take"); return max; };
        env.EmitOther = (_, _, amount) => { told?.Invoke("Emit"); return amount; };
    }

    /// <summary>Everything a materials step can do, at once.</summary>
    private static Simulation Busy(Action<string>? told, bool early)
    {
        var w = new World(Materials()) { AmbientTemperature = 9 };
        ushort Id(string name) => w.Materials.Id(name);
        w.SetSolidBox(new(0, 0, 0), new(15, 0, 15), Id("stone"));
        w.SetSolidBox(new(0, 0, 0), new(4, 0, 15), Id("bog"));
        for (int x = 5; x < 15; x++)
            for (int z = 1; z < 15; z++) w.SetFill(new(x, 1, z), Id("snow"), 200);
        for (int x = 1; x < 5; x++) w.SetFill(new(x, 1, 8), Id("water"), 200);
        for (int x = 6; x < 9; x++)
        {
            w.SetFill(new(x, 1, 3), Id("water"), 90);
            w.SetFill(new(x, 2, 3), Id("sand"), 220);
            w.SetFill(new(x, 3, 6), Id("water"), 60);
            w.SetFill(new(x, 5, 9), Id("sand"), 120);
        }
        void Subscribe()
        {
            w.Changed += _ => told?.Invoke("Changed");
            w.GasChanged += _ => told?.Invoke("GasChanged");
            w.TemperatureChanged += _ => told?.Invoke("TemperatureChanged");
        }
        if (early) Subscribe(); // before the engine's own listeners
        var sim = new Simulation(w) { ThawColumns = 20 };
        sim.Falling("snow").Rate = 4;
        sim.Falling("snow").PerHit = 40;
        sim.Falling("water").Rate = 4;
        sim.Falling("water").PerHit = 30;
        for (int x = 11; x < 14; x++)
        {
            w.SetFill(new(x, 1, 12), Id("water"), 200);
            sim.Air.Thermal.SetSource(new(x, 1, 12), 400);
        }
        w.SetTemperature(new(3, 2, 3), -30);
        w.AddGas(new(3, 2, 3), Id("steam"), 250);
        sim.Air.Gas.SetEmitter(new(8, 3, 12), Id("steam"), 20);
        Catalog(sim.Networks, told);
        var net = sim.Networks;
        for (int x = 9; x < 13; x++) net.AddSegment(new(x, 4, 4), net.Catalog.KindId("pipe"));
        net.AddNode(Well, new(9, 4, 4));
        net.DestroySegment(new(12, 4, 4), net.Catalog.KindId("pipe"));
        net.AddNode(Teller, new(2, 3, 2));
        if (!early) Subscribe();
        return sim;
    }

    [Theory]
    [InlineData("Changed", false)]
    [InlineData("Changed", true)]
    [InlineData("GasChanged", false)]
    [InlineData("GasChanged", true)]
    [InlineData("Take", false)]
    [InlineData("Emit", false)]
    public void ItIsLeftAsItIs(string name, bool early)
    {
        var other = Busy(null, early);
        for (int i = 0; i < 90; i++) other.Step();
        byte[] file = Saved(other.World);

        const int Steps = 25 * Simulation.MaterialInterval;
        int total = 0;
        bool counting = false;
        var all = Busy(e => { if (counting && e == name) total++; }, early);
        counting = true;
        for (int i = 0; i < Steps; i++) all.Step();
        Assert.True(total > 20, $"{name} was raised {total} times only");

        for (int k = 0; k < 120 && k < total; k++)
        {
            int time = total <= 120 ? k : (int)((long)k * total / 120), n = 0;
            bool running = false, loaded = false;
            Simulation sim = null!;
            sim = Busy(e =>
            {
                if (!running || loaded || e != name || n++ != time) return;
                loaded = true;
                WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
            }, early);
            running = true;
            for (int i = 0; i < Steps && !loaded; i++) sim.Step();
            Assert.True(loaded);
            Assert.True(file.AsSpan().SequenceEqual(Saved(sim.World)), $"{name} {time} of {total}: the step went on in the loaded world");
        }
    }

    [Fact]
    public void AHandlerThatLoadsMayGoOnItself()
    {
        var other = Busy(null, false);
        for (int i = 0; i < 30; i++) other.Step();
        byte[] file = Saved(other.World);
        bool running = false, after = false;
        Simulation sim = null!;
        sim = Busy(e =>
        {
            if (!running || after || e != "Changed") return;
            running = false;
            WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
            sim.World.SetSolid(new(3, 9, 3), sim.World.Materials.Id("stone"));
            sim.World.SetSolid(new(4, 9, 3), sim.World.Materials.Id("stone"));
            after = true;
        }, false);
        running = true;
        for (int i = 0; i < 30 && !after; i++) sim.Step();
        Assert.True(after);
        Assert.Equal(sim.World.Materials.Id("stone"), sim.World.GetSolid(new(4, 9, 3)));
        for (int i = 0; i < 60; i++) sim.Step(); // and steps are whole again
        for (int i = 0; i < 60; i++) other.Step();
        Assert.Equal(other.Tick, sim.Tick);
    }
}
