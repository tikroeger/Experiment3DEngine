using Sim;

namespace Sim.Tests;

/// <summary>Ice and what is around it: sand, doors, roofs, heaters, pipes and tables that change.</summary>
public class IceSurroundingsTests
{
    private static readonly Int3 Pit = new(6, 0, 6);

    private static long AllWater(Simulation sim) => IceTests.AllWater(sim);

    [Theory]
    [InlineData("sand")]
    [InlineData("stone")]
    public void AFrozenPuddleOnFullGroundCarriesPeople(string ground)
    {
        var sim = FireIceYard.Ground(5);
        var w = sim.World;
        if (ground == "sand")
            for (int z = 4; z < 9; z++)
            for (int x = 4; x < 9; x++)
            {
                w.SetSolid(new(x, 0, z), 0);
                w.SetFill(new(x, 0, z), w.Materials.Id("sand"), 255);
            }
        w.SetFill(new(6, 1, 6), w.Materials.Id("water"), 250);
        FireScenes.Steps(sim, 100);
        w.AmbientTemperature = -5;
        FireScenes.Steps(sim, 1500);
        Assert.True(sim.Ice.Cells.Count > 0 || FireIceYard.Of(sim, "ice") > 0);

        int events = 0;
        sim.Ice.Broke += (_, _) => events++;
        sim.Ice.Cracking += (_, _) => events++;
        sim.Spawn("a", new(6, 1, 6));
        FireScenes.Steps(sim, 300);
        Assert.Equal(0, events);
    }

    /// <summary>A sheet under sand in a cell with three walls and a door.</summary>
    private static Simulation Closet(byte sand, bool lid, out Entity door)
    {
        var sim = FireIceYard.Ground(-5);
        var w = sim.World;
        ushort brick = w.Materials.Id("brick");
        foreach (int y in new[] { 1, 2 })
        {
            w.SetFace(new(7, y, 6), Axis.X, brick);
            w.SetFace(new(6, y, 6), Axis.Z, brick);
            w.SetFace(new(6, y, 7), Axis.Z, brick);
        }
        door = w.Entities.SpawnOnFace("door", new(6, 1, 6), Axis.X)!;
        w.SetFill(new(6, 1, 6), w.Materials.Id("water"), 30);
        FireScenes.Steps(sim, 800);
        w.SetFill(new(6, 1, 6), w.Materials.Id("sand"), sand);
        if (lid) w.SetFace(new(6, 2, 6), Axis.Y, brick);
        else w.SetFill(new(6, 2, 6), w.Materials.Id("sand"), sand);
        Assert.Equal(30, sim.Ice.SheetIn(new(6, 1, 6)));
        w.AmbientTemperature = 10;
        FireScenes.Steps(sim, 600);
        return sim;
    }

    [Fact]
    public void MeltwaterOfASheetStaysBehindAShutDoor()
    {
        var sim = Closet(255, lid: false, out var door);
        Assert.False(door.IsOpen);
        Assert.Equal(0, Water(sim, x => x < 6));
        Assert.Equal(30, AllWater(sim));
    }

    [Fact]
    public void AShutInSheetThawsOnceTheDoorOpens()
    {
        var sim = Closet(100, lid: true, out var door);
        Assert.False(door.IsOpen);
        Assert.Equal(30, sim.Ice.SheetIn(new(6, 1, 6)));
        Assert.Equal(0, sim.Ice.AwakeCount);

        door.Set(StateKeys.Open, true);
        FireScenes.Steps(sim, 600);
        Assert.Equal(0, sim.Ice.SheetIn(new(6, 1, 6)));
        Assert.Equal(30, AllWater(sim));
    }

    private static long Water(Simulation sim, Func<int, bool> column)
    {
        ushort water = sim.World.Materials.Id("water");
        long sum = 0;
        for (int y = 1; y < 5; y++)
        for (int z = 1; z < 15; z++)
        for (int x = 1; x < 15; x++)
            if (column(x) && sim.World.GetFill(new(x, y, z)) is var f && f.Mat == water) sum += f.Amt;
        return sum;
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 20)]
    [InlineData(0, 1)]
    public void IceInACellBelowThePointIsNotThawedByALittleHeat(int num, int den)
    {
        var sim = FireIceYard.Ground(-15);
        var w = sim.World;
        sim.AmbientRate = (num, den);
        w.SetSolid(Pit, 0);
        w.SetFill(Pit, w.Materials.Id("ice"), 200);
        for (int i = 0; i < 2000; i++)
        {
            w.SetTemperature(Pit, -10);
            FireScenes.Steps(sim, 1);
        }
        Assert.Equal(200, FireIceYard.Of(sim, "ice") + sim.Ice.LidIn(Pit));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APondThatGetsItsRoofLaterFreezesToo(bool roofFirst)
    {
        var sim = FireIceYard.Ground(-10);
        var w = sim.World;
        sim.AmbientRate = (0, 1);
        w.SetSolid(Pit, 0);
        w.SetFill(Pit, w.Materials.Id("water"), 200);
        void Roof()
        {
            for (int x = 0; x < 16; x++)
            for (int z = 0; z < 16; z++) w.SetFace(new(x, 6, z), Axis.Y, w.Materials.Id("brick"));
        }
        if (roofFirst) Roof();
        FireScenes.Steps(sim, 50);
        if (!roofFirst)
        {
            Assert.Equal(0, sim.Ice.LidIn(Pit) + FireIceYard.Of(sim, "ice"));
            Roof();
        }
        FireScenes.Steps(sim, 2000);
        Assert.Equal(200, sim.Ice.LidIn(Pit) + FireIceYard.Of(sim, "ice"));
    }

    [Fact]
    public void ColderWeatherFreezesWhatAHeaterKeptOpen()
    {
        var sim = FireIceYard.Ground(-5, 16);
        var w = sim.World;
        for (int x = 2; x < 14; x++)
        for (int z = 2; z < 14; z++)
        {
            w.SetSolid(new(x, 0, z), 0);
            w.SetFill(new(x, 0, z), w.Materials.Id("water"), 200);
        }
        for (int x = 0; x < 16; x++)
        for (int z = 0; z < 16; z++) w.SetFace(new(x, 5, z), Axis.Y, w.Materials.Id("brick"));
        sim.Air.Thermal.SetSource(new(8, 1, 8), 60);
        FireScenes.Steps(sim, 2000);
        long before = Frozen(sim), all = AllWater(sim);
        w.AmbientTemperature = -25;
        FireScenes.Steps(sim, 2000);
        Assert.True(Frozen(sim) > before);
        Assert.Equal(all, AllWater(sim));
        Assert.True(Frozen(sim) < all); // the heater still keeps its own cell open
    }

    private static long Frozen(Simulation sim) => sim.Ice.Cells.Sum(c => (long)c.Units) + FireIceYard.Of(sim, "ice");

    // ---- tables that change ----

    private static MaterialTable Brine()
    {
        var table = IceTests.Table();
        table.Add(new("brine", MaterialKind.Liquid, 0, 0, 0) { Freeze = new("brineice", -3) });
        return table;
    }

    private static void AddBrineIce(MaterialTable table) =>
        table.Add(new("brineice", MaterialKind.Granular, 1, 1, 1, Repose: 255) { Rigid = true, Bears = 60 });

    private static Simulation Basin(MaterialTable table, string liquid)
    {
        var w = new World(table, FireScenes.Defs()) { AmbientTemperature = -10 };
        w.SetSolidBox(new(0, 0, 0), new(5, 1, 5), w.Materials.Id("stone"));
        w.SetSolid(new(2, 1, 2), 0);
        w.SetFill(new(2, 1, 2), w.Materials.Id(liquid), 200);
        w.SetSolid(new(2, 3, 2), w.Materials.Id("wood"));
        return new Simulation(w);
    }

    [Fact]
    public void AMaterialAddedJustBeforeASaveIsNoticedAfterLoadingToo()
    {
        var sim = Basin(Brine(), "brine");
        FireScenes.Steps(sim, 50);
        AddBrineIce(sim.World.Materials);
        var file = FireIceYard.Saved(sim);

        var table = Brine();
        AddBrineIce(table);
        var loaded = new Simulation(new World(table, FireScenes.Defs()));
        FireIceYard.Load(loaded, file);
        FireScenes.Steps(sim, 300);
        FireScenes.Steps(loaded, 300);

        Assert.True(sim.Ice.LidIn(new(2, 1, 2)) > 0);
        Assert.Equal(FireIceYard.Saved(sim), FireIceYard.Saved(loaded));
    }

    [Fact]
    public void AFuelAddedJustBeforeASaveIsNoticedAfterLoadingToo()
    {
        static void AddTinder(MaterialTable t) => t.Override(t[t.Id("snow")] with { Burn = null, Name = "snow" });
        static MaterialTable Table(bool tinder)
        {
            var t = MaterialTables.CreateFlammable();
            t.Add(new("fluff", MaterialKind.Solid, 1, 1, 1, false) { Burn = tinder ? Flammability.Cloth with { IgniteC = 60, OutC = 30 } : null });
            AddTinder(t);
            return t;
        }
        Simulation Make(bool tinder)
        {
            var w = new World(Table(tinder), FireScenes.Defs()) { AmbientTemperature = 10 };
            return new Simulation(w);
        }
        var sim = Make(false);
        var world = sim.World;
        world.SetSolidBox(new(0, 0, 0), new(6, 0, 6), world.Materials.Id("stone"));
        world.SetSolid(new(3, 1, 3), world.Materials.Id("fluff"));
        world.SetSolidBox(new(0, 5, 0), new(6, 5, 6), world.Materials.Id("stone"));
        sim.Air.Thermal.SetSource(new(4, 1, 3), 120);
        FireScenes.Steps(sim, 200);
        Assert.Equal(0, sim.Fire.BurningCount);

        world.Materials.Override(world.Materials[world.Materials.Id("fluff")] with { Burn = Flammability.Cloth with { IgniteC = 60, OutC = 30 } });
        var loaded = Make(true);
        FireIceYard.Load(loaded, FireIceYard.Saved(sim));
        loaded.Air.Thermal.SetSource(new(4, 1, 3), 120); // sources belong to the game
        FireScenes.Steps(sim, 20);
        FireScenes.Steps(loaded, 20);
        Assert.Equal(1, sim.Fire.BurningCount);
        Assert.Equal(FireIceYard.Saved(sim), FireIceYard.Saved(loaded));
    }

    [Fact]
    public void FreezingGivenToARunningWorldIsNoticedAndCanBeTakenBack()
    {
        var table = MaterialTables.Freezing(MaterialTable.CreateDefault());
        var freezes = table[table.Id("water")];
        table.Override(freezes with { Freeze = null });
        var sim = Basin(table, "water");
        var cell = new Int3(2, 1, 2);
        FireScenes.Steps(sim, 10);
        table.Override(freezes);
        FireScenes.Steps(sim, 100);
        Assert.True(sim.Ice.LidIn(cell) > 0);

        table.Override(freezes with { Freeze = null });
        FireScenes.Steps(sim, 10);
        Assert.Equal(0, sim.Ice.LidIn(cell));
        Assert.Equal(200, sim.World.GetFill(cell).Amt);
        Assert.Equal(0, sim.Ice.AwakeCount);
        var file = FireIceYard.Saved(sim);
        FireIceYard.Load(sim, file);
        Assert.Equal(file, FireIceYard.Saved(sim));
    }

    [Fact]
    public void BurningGivenToARunningWorldIsNoticed()
    {
        var table = MaterialTables.Freezing(MaterialTable.CreateDefault());
        var sim = Basin(table, "water");
        FireScenes.Steps(sim, 10);
        table.Override(table[table.Id("wood")] with { Burn = Flammability.Wood });
        Assert.True(sim.Fire.Ignite(FireTarget.Block(new(2, 3, 2))));
        FireScenes.Steps(sim, 60);
        Assert.True(sim.Fire.UnitsBurnt > 0);
    }

    // ---- heat ----

    [Fact]
    public void BoilingInAHotClimateKeepsTemperaturesInBounds()
    {
        var sim = FireIceYard.Ground(10);
        var w = sim.World;
        w.AmbientTemperature = 1500;
        for (int x = 4; x < 9; x++)
        for (int z = 4; z < 9; z++) w.SetFill(new(x, 1, z), w.Materials.Id("water"), 200);
        w.SetTemperature(new(6, 1, 6), 1600);
        for (int i = 0; i < 200; i++)
        {
            FireScenes.Steps(sim, 1);
            foreach (var (_, t) in w.TemperatureCells()) Assert.InRange(t, 99, 1601);
        }
    }

    // ---- saves in the middle ----

    [Fact(Skip = "IceSim.Settle still writes two cells with an event in between; waits for the World method that writes both first")]
    public void ASaveInsideAFloeSettlingHoldsItsWaterOnce()
    {
        var sim = FireIceYard.Ground(-5);
        var w = sim.World;
        w.SetSolid(Pit, 0);
        w.SetFill(Pit, w.Materials.Id("water"), 100);
        w.SetFill(new(6, 1, 6), w.Materials.Id("ice"), 90);
        long all = AllWater(sim);
        int files = 0;
        w.Changed += _ =>
        {
            files++;
            Assert.Equal(all, AllWater(FireIceYard.Loaded(FireIceYard.Saved(sim))));
        };
        FireScenes.Steps(sim, 5);
        Assert.True(files > 0);
        Assert.Equal(all, AllWater(sim));
    }

    // ---- networks ----

    /// <summary>A pond beside a closed water main, with a heater on a wire at its edge.</summary>
    private static Simulation Works(out NetworkSim net, out ushort pipe)
    {
        var sim = FireIceYard.Ground(-8);
        var w = sim.World;
        for (int x = 3; x < 9; x++)
        for (int z = 3; z < 9; z++)
        {
            w.SetSolid(new(x, 0, z), 0);
            w.SetFill(new(x, 0, z), w.Materials.Id("water"), 150);
        }
        net = sim.Networks;
        net.Catalog.AddMedium(new NetworkMediumDef("water") { Material = "water" });
        pipe = net.Catalog.AddKind(new NetworkKindDef("main", "water") { Capacity = 200, VolumePerCell = 200, LeakRate = 40 });
        for (int x = 3; x < 9; x++) net.AddSegment(new(x, 1, 4), pipe, NetworkSides.XNeg | NetworkSides.XPos);
        return sim;
    }

    [Fact]
    public void WaterFromABurstPipeFreezesOnTheIceAndNoneIsLost()
    {
        var sim = Works(out var net, out ushort pipe);
        net.AddNode(new NetworkNodeDef("well", 10, NetworkPortDef.Out("water", 1)), new(3, 1, 4));
        FireScenes.Steps(sim, 200);
        Assert.True(sim.Ice.Cells.Count > 0);
        long pond = AllWater(sim);
        Assert.True(net.DestroySegment(new(6, 1, 4), pipe));
        for (int i = 0; i < 600; i++)
        {
            FireScenes.Steps(sim, 1);
            Assert.Equal(pond + net.Ledger("water").Leaked, AllWater(sim));
        }
        Assert.True(net.Ledger("water").Leaked > 500);
        Assert.True(sim.Ice.UnitsFrozen > 0);

        var loaded = FireIceYard.Loaded(FireIceYard.Saved(sim));
        Assert.Equal(AllWater(sim), AllWater(loaded));
    }

    [Fact]
    public void APumpInAFrozenPondKeepsTheBooksOfTheIce()
    {
        var sim = Works(out var net, out _);
        FireScenes.Steps(sim, 300);
        long all = AllWater(sim);
        var pump = net.AddNode(new NetworkNodeDef("pump", 0, NetworkPortDef.Store("water", 5000) with { World = true, Role = NetworkPortRole.Input, MaxRate = 5 }), new(5, 0, 5));
        for (int i = 0; i < 300; i++)
        {
            FireScenes.Steps(sim, 1);
            Assert.Equal(all, AllWater(sim) + net.Held("water"));
            foreach (var c in sim.Ice.Cells) Assert.True(c.Units <= 255 && sim.Ice.LidIn(c.Cell) <= sim.World.GetFill(c.Cell).Amt);
        }
        Assert.True(net.Held("water") > 0);
    }

    [Fact]
    public void AHeaterOnTheNetworkThawsThePondAndItFreezesAgainWithoutPower()
    {
        var sim = Works(out var net, out _);
        var w = sim.World;
        for (int x = 0; x < 16; x++)
        for (int z = 0; z < 16; z++) w.SetFace(new(x, 4, z), Axis.Y, w.Materials.Id("brick"));
        var spot = new Int3(6, 0, 6);
        long all = AllWater(sim);
        FireScenes.Steps(sim, 1500);
        Assert.True(IceAt(sim, spot) > 0);

        ushort wire = net.Catalog.AddKind(new NetworkKindDef("wire", "electricity"));
        net.AddSegment(new(6, 1, 6), wire);
        net.AddSegment(new(7, 1, 6), wire);
        var power = net.AddNode(new NetworkNodeDef("power", 4, NetworkPortDef.Out("electricity", 1)), new(7, 1, 6));
        net.AddNode(new NetworkNodeDef("heater", 4, NetworkPortDef.In("electricity", 1)) { HeatsTo = 80 }, new(6, 1, 6));
        FireScenes.Steps(sim, 1500);
        Assert.Equal(0, IceAt(sim, spot));
        Assert.Equal(all, AllWater(sim));

        power.Enabled = false;
        FireScenes.Steps(sim, 4000);
        Assert.True(IceAt(sim, spot) > 0);
        Assert.Equal(all, AllWater(sim));
    }

    private static int IceAt(Simulation sim, Int3 c) =>
        sim.Ice.LidIn(c) + (sim.World.GetFill(c) is var f && f.Mat == sim.World.Materials.Id("ice") ? f.Amt : 0);
}
