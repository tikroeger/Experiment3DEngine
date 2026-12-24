using Sim;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>Freezing and thawing: lids on ponds, sheets on pavements, what they carry, and that no unit goes missing.</summary>
public class IceTests(ITestOutputHelper output)
{
    internal static MaterialTable Table() => MaterialTables.Freezing(MaterialTables.CreateFlammable());

    /// <summary>All the water there is, liquid or frozen, in whatever form.</summary>
    internal static long AllWater(Simulation sim)
    {
        var w = sim.World;
        return ThawTests.Total(w, w.Materials.Id("water")) + ThawTests.Total(w, w.Materials.Id("ice")) + sim.Ice.TotalSheet(w.Materials.Id("water"));
    }

    /// <summary>A stone field with its surface at y = 1 and room for a pond of so many cells in depth below it.</summary>
    private static Simulation Ground(int ambient, int depth = 3)
    {
        var w = new World(Table(), FireScenes.Defs()) { AmbientTemperature = ambient };
        w.SetSolidBox(new(0, -depth, 0), new(15, 0, 15), w.Materials.Id("stone"));
        var sim = new Simulation(w) { WeatherArea = (0, 0, 15, 15, 8) };
        sim.Materials.Bounds = (0, 0, 15, 15);
        return sim;
    }

    /// <summary>A kerb around the field, so that no water runs off its edge.</summary>
    private static void Rim(World w, int size = 16)
    {
        for (int i = 0; i < size; i++)
            foreach (var c in new Int3[] { new(i, 1, 0), new(i, 1, size - 1), new(0, 1, i), new(size - 1, 1, i) })
                w.SetSolid(c, w.Materials.Id("stone"));
    }

    /// <summary>A pond from (4, 4) to (9, 9) whose top cells hold <paramref name="top"/> units.</summary>
    private static void Pond(Simulation sim, int depth, byte top = 220)
    {
        var w = sim.World;
        for (int z = 4; z <= 9; z++)
        for (int x = 4; x <= 9; x++)
        for (int y = 0; y > -depth; y--)
        {
            w.SetSolid(new(x, y, z), 0);
            w.SetFill(new(x, y, z), w.Materials.Id("water"), y == 0 ? top : (byte)255);
        }
    }

    private static void Rest(Simulation sim, int max = 20000)
    {
        int i = 0;
        for (; i < max && (sim.Ice.AwakeCount > 0 || sim.Materials.AwakeCount > 0 || sim.Air.Thermal.ActiveCount > 0 || i == 0); i++) FireScenes.Steps(sim, 1);
        Assert.True(i < max, $"not at rest: ice {sim.Ice.AwakeCount}, materials {sim.Materials.AwakeCount}, heat {sim.Air.Thermal.ActiveCount}");
    }

    [Fact]
    public void APondFreezesOvernightFromTheTopAndThawsAgainWithEveryUnitInPlace()
    {
        var sim = Ground(5);
        Pond(sim, 2);
        var w = sim.World;
        ushort water = w.Materials.Id("water"), ice = w.Materials.Id("ice");
        Rest(sim);
        long all = AllWater(sim);
        Assert.Equal(36 * (220 + 255), all);

        w.AmbientTemperature = -5;
        FireScenes.Steps(sim, 200);
        int lid = sim.Ice.LidIn(new(6, 0, 6));
        output.WriteLine($"after 200 steps at -5 °C the lid is {lid} thick");
        Assert.InRange(lid, 15, 50); // 200 × 5 / 32 ≈ 31
        Assert.Equal((water, (byte)220), w.GetFill(new(6, 0, 6)));
        Assert.Equal(0, sim.Ice.LidIn(new(6, -1, 6))); // not from below
        Assert.Equal(all, AllWater(sim));

        for (int i = 0; i < 3300; i++)
        {
            FireScenes.Steps(sim, 1);
            if (i % 100 == 0) Assert.Equal(all, AllWater(sim));
        }
        Rest(sim);
        Assert.Equal((ice, (byte)220), w.GetFill(new(6, 0, 6)));
        Assert.Equal((ice, (byte)255), w.GetFill(new(6, -1, 6)));
        Assert.Equal(all, AllWater(sim));
        Assert.Equal(all, sim.Ice.UnitsFrozen);
        Assert.Null(w.Ice); // blocks of ice through and through: nothing left to keep beside the world

        w.AmbientTemperature = 5;
        for (int i = 0; i < 3300; i++)
        {
            FireScenes.Steps(sim, 1);
            if (i % 100 == 0) Assert.Equal(all, AllWater(sim));
        }
        Rest(sim);
        Assert.Equal(all, ThawTests.Total(w, water));
        Assert.Equal((water, (byte)220), w.GetFill(new(6, 0, 6)));
        Assert.Equal(sim.Ice.UnitsFrozen, sim.Ice.UnitsThawed);
        Assert.Null(w.Ice);
    }

    [Fact]
    public void ALidCarriesPeopleOnceItIsThickEnough()
    {
        var sim = Ground(-5);
        Pond(sim, 2);
        var w = sim.World;
        var shore = new Int3(2, 1, 6);
        var middle = new Int3(6, 1, 6);
        Assert.Null(Nav.FindPath(w, shore, middle));
        while (sim.Ice.LidIn(new(6, 0, 6)) < 20) FireScenes.Steps(sim, 1);
        Assert.False(Nav.IsStandable(w, middle));
        FireScenes.Steps(sim, 400); // 62 units on average
        Assert.True(Nav.IsStandable(w, middle));
        Assert.NotNull(Nav.FindPath(w, shore, middle));
        Assert.Equal(80, w.SlipperyAt(middle));
        Assert.Equal(1.4f, Nav.MoveCost(w, middle), 3);
    }

    [Fact]
    public void ThinIceHoldsWhoIsTakenOutOrLeavesAsItCracks()
    {
        var sim = Ground(-5);
        Pond(sim, 2);
        FireScenes.Steps(sim, 300);
        Assert.InRange(sim.Ice.LidIn(new(6, 0, 6)), 30, 45);
        int cracks = 0, broke = 0;
        sim.Ice.Broke += (_, _) => broke++;
        sim.Ice.Cracking += (_, agent) => { cracks++; sim.Despawn(agent); };
        var a = sim.Spawn("a", new(6, 1, 6));
        sim.TakeOut(a);
        FireScenes.Steps(sim, 15);
        Assert.Equal((0, 0), (cracks, broke));
        sim.BringBack(a);
        FireScenes.Steps(sim, 15);
        Assert.Equal((1, 0), (cracks, broke));
    }

    [Fact]
    public void ThinIceCracksUnderWhoStaysOnItAndGivesWay()
    {
        var sim = Ground(-5);
        Pond(sim, 2);
        var w = sim.World;
        FireScenes.Steps(sim, 300);
        int thick = sim.Ice.LidIn(new(6, 0, 6));
        Assert.InRange(thick, 30, 59);
        long all = AllWater(sim);
        var agent = sim.Spawn("a", new(6, 1, 6));
        var told = new List<string>();
        sim.Ice.Cracking += (c, a) => { Assert.Same(agent, a); told.Add($"cracks {c.X},{c.Y},{c.Z}"); };
        sim.Ice.Broke += (c, units) =>
        {
            told.Add($"breaks {c.X},{c.Y},{c.Z}");
            Assert.True(units >= 30);
            Assert.Equal(0, sim.Ice.LidIn(c));
            sim.Teleport(agent, Nav.SnapToStandable(w, new(3, 1, 6))!.Value);
        };
        FireScenes.Steps(sim, IceSim.CrackSteps - 1);
        Assert.Equal(new[] { "cracks 6,0,6" }, told);
        FireScenes.Steps(sim, 1);
        Assert.Equal(new[] { "cracks 6,0,6", "breaks 6,0,6" }, told);
        Assert.False(Nav.IsStandable(w, new(6, 1, 6)));
        Assert.Equal(all, AllWater(sim));

        // Whoever walks on gets across, and one who comes back when it is thick is safe.
        FireScenes.Steps(sim, 600);
        sim.Teleport(agent, new(7, 1, 7));
        FireScenes.Steps(sim, 50);
        Assert.Equal(2, told.Count);
        // Two are too much for what carries one.
        Assert.InRange(sim.Ice.LidIn(new(7, 0, 7)), 60, 250);
    }

    [Fact]
    public void WaterFlowsOnUnderTheIce()
    {
        // A pond frozen over loses its water through a hole in its bed; the lid comes down with nothing to float on.
        var sim = Ground(-5, depth: 6);
        Pond(sim, 2);
        var w = sim.World;
        while (sim.Ice.LidIn(new(6, 0, 6)) < 40) FireScenes.Steps(sim, 1);
        long all = AllWater(sim);
        w.SetSolidBox(new(4, -5, 4), new(4, -2, 4), 0);
        w.SetSolidBox(new(4, -5, 4), new(9, -4, 9), 0);
        FireScenes.Steps(sim, 60);
        ushort water = w.Materials.Id("water"), ice = w.Materials.Id("ice");
        Assert.True(w.GetFill(new(9, -5, 9)).Amt > 50, "it ran down through the hole, from under the lid too");
        Assert.Equal(all, AllWater(sim));
        FireScenes.Steps(sim, 200);
        long lidUnits = ThawTests.Total(w, ice) + sim.Ice.Cells.Sum(c => c.Units);
        output.WriteLine($"{lidUnits} units of ice, {ThawTests.Total(w, water)} of water");
        Assert.True(lidUnits >= 36 * 30);
        Rest(sim);
        Assert.Equal(all, AllWater(sim));
    }

    [Fact]
    public void AnIcyPavementAfterAThawAndAFrost()
    {
        var sim = Ground(-5);
        var w = sim.World;
        ushort snow = w.Materials.Id("snow"), sand = w.Materials.Id("sand"), water = w.Materials.Id("water");
        Rim(w);
        for (int z = 1; z < 15; z++)
        for (int x = 1; x < 15; x++) w.SetFill(new(x, 1, z), snow, 24);
        Assert.Equal(0, w.SlipperyAt(new(6, 1, 6)));
        w.AmbientTemperature = 4;
        for (int i = 0; i < 4000 && ThawTests.Total(w, snow) > 0; i++) FireScenes.Steps(sim, 1);
        Assert.Equal(0, ThawTests.Total(w, snow));
        FireScenes.Steps(sim, 50);
        long melt = AllWater(sim);
        output.WriteLine($"{melt} units of meltwater");
        Assert.Equal(14 * 14 * 24 / 4, melt);

        w.AmbientTemperature = -5;
        Rest(sim);
        Assert.Equal(melt, AllWater(sim));
        Assert.Equal(0, ThawTests.Total(w, water));
        int icy = 0;
        var spot = default(Int3);
        for (int z = 0; z < 16; z++)
        for (int x = 0; x < 16; x++)
            if (w.SlipperyAt(new(x, 1, z)) > 0) { icy++; spot = new(x, 1, z); }
        output.WriteLine($"{icy} of 196 cells icy");
        Assert.True(icy > 100);
        Assert.True(Nav.IsStandable(w, spot));
        Assert.Equal(1.4f, Nav.MoveCost(w, spot), 3);

        // Snow falls into the same cell and hides the ice; sand gives a grip; cleared, it is icy again.
        Assert.True(sim.Materials.Deposit(spot.X, spot.Z, 6, snow, 30));
        Assert.Equal((snow, (byte)30), w.GetFill(spot));
        Assert.Equal(0, w.SlipperyAt(spot));
        w.SetFill(spot, sand, World.GripDepth);
        Assert.Equal(0, w.SlipperyAt(spot));
        w.SetFill(spot, 0, 0);
        Assert.Equal(80, w.SlipperyAt(spot));

        // And it thaws.
        w.AmbientTemperature = 4;
        Rest(sim);
        Assert.Equal(melt, AllWater(sim));
        Assert.Empty(sim.Ice.Cells);
        Assert.Equal(0, w.SlipperyAt(spot));
    }

    [Fact]
    public void SnowAndSandLieOnTheIceOfAPond()
    {
        var sim = Ground(-5);
        Pond(sim, 2);
        var w = sim.World;
        ushort snow = w.Materials.Id("snow"), sand = w.Materials.Id("sand");
        FireScenes.Steps(sim, 300);
        sim.Materials.Deposit(6, 6, 6, snow, 100);
        sim.Materials.Deposit(8, 8, 6, sand, 240); // enough to sink, were it open water
        FireScenes.Steps(sim, 20);
        Assert.Equal(snow, w.GetFill(new(6, 1, 6)).Mat);
        Assert.Equal(sand, w.GetFill(new(8, 1, 8)).Mat);
        // Once the ice is gone the sand goes to the bottom.
        w.AmbientTemperature = 6;
        Rest(sim);
        long sandInPond = 0;
        for (int z = 4; z <= 9; z++)
        for (int x = 4; x <= 9; x++)
        for (int y = -1; y <= 0; y++) if (w.GetFill(new(x, y, z)) is var f && f.Mat == sand) sandInPond += f.Amt;
        Assert.Equal(0, ThawTests.Total(w, snow));
        output.WriteLine($"{sandInPond} units of sand in the pond, {ThawTests.Total(w, sand)} in all");
        Assert.Equal(240, ThawTests.Total(w, sand));
    }

    [Fact]
    public void TheWeathersPartGoesAtTheAmbientRateAndAFireThawsInFull()
    {
        int LidAfter((int, int) rate)
        {
            var sim = Ground(-5);
            Pond(sim, 1);
            sim.AmbientRate = rate;
            FireScenes.Steps(sim, 160);
            return (int)sim.Ice.Cells.Average(c => c.Units);
        }
        int full = LidAfter((1, 1)), third = LidAfter((1, 3));
        output.WriteLine($"{full} at the full rate, {third} at a third");
        Assert.InRange(full, 23, 27); // 160 × 5 / 32 = 25
        Assert.InRange(third, 7, 10);

        // At rate 0 the sky does nothing, but a source of heat or cold still does.
        var still = Ground(-5);
        Pond(still, 1);
        still.AmbientRate = (0, 1);
        FireScenes.Steps(still, 100);
        Assert.Empty(still.Ice.Cells);
        still.AmbientRate = (1, 1);
        FireScenes.Steps(still, 200);
        Assert.Equal(36, still.Ice.Cells.Count);
        still.Air.Thermal.SetSource(new(6, 1, 6), 60);
        FireScenes.Steps(still, 200);
        Assert.Equal(0, still.Ice.LidIn(new(6, 0, 6)));
        Assert.True(still.Ice.LidIn(new(4, 0, 9)) > 0);
        Assert.Equal(36 * 220, AllWater(still));
    }

    [Fact]
    public void APoolBehindAShutDoorStaysLiquidAndFreezesWhenItIsOpened()
    {
        var sim = FireScenes.Room(4, 3, 5, out var door, Table());
        var w = sim.World;
        w.AmbientTemperature = -10;
        Rim(w);
        ushort water = w.Materials.Id("water");
        for (int z = 4; z <= 8; z++)
        for (int x = 4; x <= 7; x++) w.SetFill(new(x, 1, z), water, 40);
        sim.Air.Thermal.SetSource(new(7, 2, 8), 60);
        FireScenes.Steps(sim, 60); // it froze a little before the room was warm
        FireScenes.Steps(sim, 400);
        Assert.Empty(sim.Ice.Cells);
        long all = AllWater(sim);
        sim.Air.Thermal.RemoveSource(new(7, 2, 8));
        door.Set(StateKeys.Open, true);
        FireScenes.Steps(sim, 600);
        Assert.NotEqual(0, sim.Ice.UnitsFrozen);
        Assert.Equal(all, AllWater(sim));
        Assert.True(ThawTests.Total(w, w.Materials.Id("ice")) + sim.Ice.Cells.Sum(c => c.Units) > 0);
    }

    [Fact]
    public void IceThatLosesItsHoldFalls()
    {
        var sim = Ground(-5);
        var w = sim.World;
        ushort water = w.Materials.Id("water"), wood = w.Materials.Id("wood"), ice = w.Materials.Id("ice");
        for (int z = 5; z <= 7; z++)
        for (int x = 5; x <= 7; x++) w.SetFace(new(x, 4, z), Axis.Y, wood); // too little water to run to its edge
        w.SetFill(new(6, 4, 6), water, 6);
        Rest(sim);
        Assert.Equal(6, sim.Ice.SheetIn(new(6, 4, 6)));
        w.SetFace(new(6, 4, 6), Axis.Y, 0);
        Rest(sim);
        Assert.Equal(0, sim.Ice.SheetIn(new(6, 4, 6)));
        Assert.Equal(6, sim.Ice.SheetIn(new(6, 1, 6))); // lies on the ground, a sheet again
        w.SetSolid(new(6, 1, 6), wood); // built upon: gone, as fill would be, and counted
        Assert.Equal(6, sim.Ice.UnitsDestroyed);
        Assert.Equal(0, AllWater(sim));

        // A block of ice dropped into a pond floats in it.
        Pond(sim, 1, top: 100);
        long before = AllWater(sim);
        w.AmbientTemperature = 0;
        w.SetFill(new(5, 3, 5), ice, 90);
        Rest(sim);
        Assert.Equal(before + 90, AllWater(sim));
        Assert.True(sim.Ice.LidIn(new(5, 0, 5)) >= 90);
        Assert.Equal(0, w.GetFill(new(5, 1, 5)).Amt);
    }

    [Fact]
    public void NothingFreezesUnlessTheTableSaysSo()
    {
        var w = new World(MaterialTable.CreateDefault()) { AmbientTemperature = -30 };
        w.SetSolidBox(new(0, 0, 0), new(7, 0, 7), w.Materials.Id("stone"));
        Rim(w, 8);
        w.SetFill(new(3, 1, 3), w.Materials.Id("water"), 200);
        var sim = new Simulation(w);
        FireScenes.Steps(sim, 300);
        Assert.False(w.Materials.CanFreeze);
        Assert.Equal(200, ThawTests.Total(w, w.Materials.Id("water")));
        Assert.Equal(0, sim.Ice.AwakeCount);
        Assert.DoesNotContain(w.CollectState(), b => b.Key == "ice");
    }

    [Fact]
    public void AFireThawsThePondBesideIt()
    {
        var sim = Ground(-3);
        Pond(sim, 1);
        var w = sim.World;
        w.SetSolid(new(3, 1, 6), w.Materials.Id("wood"));
        FireScenes.Steps(sim, 400);
        int far = sim.Ice.LidIn(new(9, 0, 6));
        long all = AllWater(sim);
        Assert.True(sim.Fire.Ignite(FireTarget.Block(new(3, 1, 6))));
        FireScenes.Steps(sim, 60);
        output.WriteLine($"far lid {far}, along the row now {string.Join(' ', Enumerable.Range(4, 6).Select(x => $"{sim.Ice.LidIn(new(x, 0, 6))}/{w.GetFill(new(x, 0, 6)).Amt} at {w.GetTemperature(new(x, 0, 6))}"))}");
        Assert.Equal(0, sim.Ice.LidIn(new(4, 0, 6)));
        Assert.InRange(sim.Ice.LidIn(new(9, 0, 6)), far / 2, 220); // the far side barely notices
        Assert.True(sim.Fire.IsBurning(new Int3(3, 1, 6)));
        Assert.True(AllWater(sim) >= all * 9 / 10);
    }

    [Fact]
    public void SteamThatCondensesInTheColdFreezesWhereItDrips()
    {
        var sim = FireScenes.Room(4, 2, 5, out _, Table());
        var w = sim.World;
        w.AmbientTemperature = -10;
        ushort steam = w.Materials.Id("steam");
        for (int z = 4; z <= 8; z++)
        for (int x = 4; x <= 7; x++) w.SetGas(new(x, 1, z), steam, 200);
        for (int i = 0; i < 3000 && sim.Ice.UnitsFrozen == 0; i++) FireScenes.Steps(sim, 1);
        Rest(sim);
        long water = AllWater(sim);
        output.WriteLine($"{water} units of ice from the steam");
        Assert.True(water > 50);
        Assert.Equal(0, ThawTests.Total(w, w.Materials.Id("water")));
        Assert.Equal(water, sim.Ice.UnitsFrozen - sim.Ice.UnitsThawed);
    }

    [Fact]
    public void AHeaterOfANetworkThawsTheIceBelowIt()
    {
        var sim = FireScenes.Room(4, 3, 5, out _, Table());
        var w = sim.World;
        w.AmbientTemperature = -10;
        for (int z = 4; z <= 8; z++)
        for (int x = 4; x <= 7; x++) w.SetFill(new(x, 1, z), w.Materials.Id("water"), 20);
        Rest(sim);
        Assert.Equal(400, sim.Ice.TotalSheet(w.Materials.Id("water")));
        var net = sim.Networks;
        ushort pipe = net.Catalog.AddKind(new NetworkKindDef("cold pipe", "tap water") { VolumePerCell = 5 });
        net.AddSegment(new(6, 3, 6), pipe);
        var tank = net.AddNode(new NetworkNodeDef("heater", 1, NetworkPortDef.In("tap water", 1)) { HeatsTo = 90 }, new(6, 3, 6));
        for (int i = 0; i < 300; i++)
        {
            Assert.True(tank.Add(0, 1) >= 0);
            FireScenes.Steps(sim, 1);
        }
        output.WriteLine($"ran {tank.TotalCycles} cycles, heating {tank.Heating}, sources {sim.Air.Thermal.SourceCount}, at the heater {w.GetTemperature(new(6, 3, 6))}, under it {w.GetTemperature(new(6, 1, 6))}");
        Assert.True(sim.Ice.UnitsThawed > 0);
        Assert.Equal(400, AllWater(sim));
    }

    [Fact]
    public void AFrozenWorldIsAtRest()
    {
        var sim = Ground(-5);
        Pond(sim, 1);
        Rest(sim);
        Assert.Equal(0, sim.Ice.AwakeCount);
        long version = sim.Ice.Version;
        FireScenes.Steps(sim, 100);
        Assert.Equal(version, sim.Ice.Version);
        // A little warmer, still freezing: nothing to look at either.
        sim.World.AmbientTemperature = -1;
        FireScenes.Steps(sim, 1);
        Assert.Equal(0, sim.Ice.AwakeCount);
    }

    [Fact]
    public void AMaterialAddedLaterFreezesAndOneThatBurnsBringsTheFireIn()
    {
        var w = new World(MaterialTable.CreateDefault(), EntityTestWorld.Defs()) { AmbientTemperature = -5 };
        w.SetSolidBox(new(0, 0, 0), new(7, 0, 7), w.Materials.Id("stone"));
        Rim(w, 8);
        var sim = new Simulation(w);
        Assert.Empty(sim.SystemsIn(StepPhase.AfterWorld)); // nothing here burns or freezes: no part in the step
        w.Materials.Add(new("rime", MaterialKind.Granular, 1, 1, 1, Repose: 255) { Rigid = true, Slippery = 50, Bears = 60 });
        ushort brine = w.Materials.Add(new("brine", MaterialKind.Liquid, 0, 0, 1) { Freeze = new Freezing("rime", PointC: -3) });
        ushort peat = w.Materials.Add(new("peat", MaterialKind.Solid, 0, 0, 0) { Burn = Flammability.Wood });
        w.SetFill(new(3, 1, 3), brine, 7);
        w.SetSolid(new(5, 1, 5), peat);
        Assert.Equal(new[] { "fire", "ice" }, sim.SystemsIn(StepPhase.AfterWorld));
        FireScenes.Steps(sim, 200);
        Assert.Equal(7, sim.Ice.SheetIn(new(3, 1, 3)));
        Assert.Equal(50, w.SlipperyAt(new(3, 1, 3)));
        Assert.True(sim.Fire.Ignite(FireTarget.Block(new(5, 1, 5))));
    }

    [Fact]
    public void SoilTakesUpWaterButNotIceNorThroughIt()
    {
        var sim = Ground(-5);
        var w = sim.World;
        ushort soil = w.Materials.Id("soil"), water = w.Materials.Id("water");
        w.SetSolidBox(new(4, 0, 4), new(9, 0, 9), soil);
        for (int i = 3; i <= 10; i++)
            foreach (var c in new Int3[] { new(i, 1, 3), new(i, 1, 10), new(3, 1, i), new(10, 1, i) }) w.SetSolid(c, w.Materials.Id("stone"));
        for (int z = 4; z <= 9; z++)
        for (int x = 4; x <= 9; x++) w.SetFill(new(x, 1, z), water, 100);
        long before = AllWater(sim);
        Rest(sim);
        long ice = AllWater(sim);
        output.WriteLine($"{sim.Materials.Drained} of {before} went into the soil before the rest was ice");
        Assert.True(sim.Materials.Drained > 0 && ice > 0);
        Assert.Equal(before, ice + sim.Materials.Drained);
        Assert.Equal(0, ThawTests.Total(w, water));

        // Frozen soil holds water; thawed, it takes all of it.
        long drained = sim.Materials.Drained;
        w.AmbientTemperature = 0;
        w.SetFill(new(6, 1, 6), 0, 0);
        w.SetFill(new(6, 1, 6), w.Materials.Id("ice"), 20);
        FireScenes.Steps(sim, 3);
        Assert.Equal(20, sim.Ice.SheetIn(new(6, 1, 6)));
        w.SetFill(new(6, 1, 6), water, 5);
        FireScenes.Steps(sim, 50);
        Assert.Equal(drained, sim.Materials.Drained);
        w.AmbientTemperature = 5;
        Rest(sim);
        Assert.Equal(0, AllWater(sim));
    }

    [Fact]
    public void ADefinitionPutInPlaceOfAnotherCountsForWhatTheTableCanDo()
    {
        var table = MaterialTables.Freezing(MaterialTable.CreateDefault());
        Assert.True(table.CanFreeze && table.AnySlippery);
        table.Override(table[table.Id("water")] with { Freeze = null });
        table.Override(table[table.Id("ice")] with { Slippery = 0 });
        Assert.False(table.CanFreeze || table.AnySlippery);
        table.Override(table[table.Id("water")] with { Freeze = new Freezing("ice") });
        Assert.True(table.CanFreeze);
    }
}
