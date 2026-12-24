using Sim;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>Scenes with things that burn, shared by the fire tests.</summary>
internal static class FireScenes
{
    public static EntityDefTable Defs()
    {
        var defs = EntityTestWorld.Defs();
        defs.Add(new EntityDef("chair") { BlocksMovement = true, Burn = Flammability.Wood with { BurnRate = 16 }, FuelUnits = 120 });
        defs.Add(new EntityDef("tapestry") { FaceMounted = true, Size = new(2, 2, 1), Burn = Flammability.Cloth, FuelUnits = 100 });
        return defs;
    }

    /// <summary>A stone floor, top at y = 1, under the open sky at 10 °C.</summary>
    public static Simulation Field(int size = 16, MaterialTable? table = null)
    {
        var w = new World(table ?? MaterialTables.CreateFlammable(), Defs()) { AmbientTemperature = 10 };
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        w.SetFace(new(0, 12, 0), Axis.Y, w.Materials.Id("stone")); // room for smoke above
        var sim = new Simulation(w) { WeatherArea = (0, 0, size - 1, size - 1, 14) };
        sim.Materials.Bounds = (0, 0, size - 1, size - 1);
        return sim;
    }

    /// <summary>
    /// A brick room with cells 1…sizeX, 1…height, 1…sizeZ inside, roofed over, on a field with
    /// open air around it, with a doorway two high in the wall x = 1 at z = 2.
    /// </summary>
    public static Simulation Room(int sizeX, int height, int sizeZ, out Entity door, MaterialTable? table = null)
    {
        var sim = Field(16, table);
        var w = sim.World;
        ushort brick = w.Materials.Id("brick");
        const int o = 4; // the room's low corner
        for (int y = 1; y <= height; y++)
        {
            for (int z = 0; z < sizeZ; z++)
            {
                if (!(z == 1 && y <= 2)) w.SetFace(new(o, y, o + z), Axis.X, brick);
                w.SetFace(new(o + sizeX, y, o + z), Axis.X, brick);
            }
            for (int x = 0; x < sizeX; x++)
            {
                w.SetFace(new(o + x, y, o), Axis.Z, brick);
                w.SetFace(new(o + x, y, o + sizeZ), Axis.Z, brick);
            }
        }
        for (int z = 0; z < sizeZ; z++)
        for (int x = 0; x < sizeX; x++)
            w.SetFace(new(o + x, height + 1, o + z), Axis.Y, brick);
        door = w.Entities.SpawnOnFace("door", new(o, 1, o + 1), Axis.X)!;
        return sim;
    }

    public static void Steps(Simulation sim, int worldSteps)
    {
        for (int i = 0; i < worldSteps * Simulation.MaterialInterval; i++) sim.Step();
    }

    /// <summary>Runs until nothing burns, is hot, or moves; fails if that does not happen.</summary>
    public static int Settle(Simulation sim, int max = 20000)
    {
        for (int i = 0; i < max; i++)
        {
            if (sim.Fire.AwakeCount == 0 && sim.Materials.AwakeCount == 0 && sim.Air.Thermal.ActiveCount == 0 && sim.Air.Gas.ActiveCount == 0) return i;
            Steps(sim, 1);
        }
        Assert.Fail($"not settled: fire {sim.Fire.AwakeCount}, materials {sim.Materials.AwakeCount}, heat {sim.Air.Thermal.ActiveCount}, gas {sim.Air.Gas.ActiveCount}");
        return max;
    }

    public static byte[] Save(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }
}

public class FireTests(ITestOutputHelper output)
{
    private static long Total(World w, string mat) => ThawTests.Total(w, w.Materials.Id(mat));

    /// <summary>A curtain across the room, four wide and two high, on the plane z = 7.</summary>
    private static List<FireTarget> Curtain(World w)
    {
        var parts = new List<FireTarget>();
        for (int y = 1; y <= 2; y++)
        for (int x = 4; x <= 7; x++)
        {
            w.SetFace(new(x, y, 7), Axis.Z, w.Materials.Id("cloth"));
            parts.Add(FireTarget.Face(new(x, y, 7), Axis.Z));
        }
        return parts;
    }

    [Fact]
    public void ACurtainFireClimbsAndEatsTheCurtainWhileTheDoorIsOpen()
    {
        var sim = FireScenes.Room(4, 2, 5, out var door);
        door.Set(StateKeys.Open, true);
        var w = sim.World;
        var parts = Curtain(w);
        var litAt = new Dictionary<FireTarget, long>();
        var ends = new List<FireEnd>();
        int burntOut = 0;
        sim.Fire.Ignited += f => litAt.TryAdd(f.Target, sim.Tick);
        sim.Fire.Extinguished += (_, why) => ends.Add(why);
        sim.Fire.BurntOut += _ => burntOut++;

        Assert.True(sim.Fire.Ignite(FireTarget.Face(new(4, 1, 7), Axis.Z)));
        int steps = FireScenes.Settle(sim);
        output.WriteLine($"settled after {steps} steps; burnt out {burntOut}, went out {string.Join(",", ends)}");
        foreach (var (t, at) in litAt) output.WriteLine($"  {t} at {at / 6}");

        // Up its own column first, and only then across.
        long top = litAt[FireTarget.Face(new(4, 2, 7), Axis.Z)];
        Assert.True(top < litAt[FireTarget.Face(new(5, 1, 7), Axis.Z)]);
        Assert.Equal(parts.Count, burntOut);
        Assert.All(parts, p => Assert.Equal(MaterialTable.Air, w.GetFace(p.Cell, Axis.Z)));
        Assert.Equal(parts.Count * 63, sim.Fire.UnitsBurnt);
    }

    [Fact]
    public void WithTheDoorShutTheSameFireChokesOnItsSmoke()
    {
        var sim = FireScenes.Room(4, 2, 5, out _);
        var w = sim.World;
        var parts = Curtain(w);
        var ends = new List<FireEnd>();
        sim.Fire.Extinguished += (_, why) => ends.Add(why);
        Assert.True(sim.Fire.Ignite(FireTarget.Face(new(4, 1, 7), Axis.Z)));
        int until = 0;
        while (sim.Fire.BurningCount > 0 && until < 3000) { FireScenes.Steps(sim, 1); until++; }
        int left = parts.Count(p => w.GetFace(p.Cell, Axis.Z) != MaterialTable.Air);
        output.WriteLine($"out after {until} steps, {left} of {parts.Count} parts left, {string.Join(",", ends)}");
        Assert.True(left > 0, "part of the curtain is saved");
        Assert.Contains(FireEnd.NoAir, ends);
        Assert.Equal(0, sim.Fire.BurningCount);
    }

    [Fact]
    public void OilBurnsOnWaterAndTheWaterStays()
    {
        var sim = FireScenes.Field();
        var w = sim.World;
        ushort water = w.Materials.Id("water"), oil = w.Materials.Id("oil"), stone = w.Materials.Id("stone");
        // A basin brim-full of water, six by six, with a rim above it.
        w.SetSolidBox(new(3, 1, 3), new(10, 2, 10), stone);
        for (int z = 4; z <= 9; z++)
        for (int x = 4; x <= 9; x++)
        {
            w.SetSolid(new(x, 1, z), 0);
            w.SetSolid(new(x, 2, z), 0);
            w.SetFill(new(x, 1, z), water, 255);
        }
        w.SetFill(new(6, 2, 6), oil, 255);
        w.SetFill(new(7, 2, 6), oil, 255);
        FireScenes.Settle(sim);
        long waterBefore = Total(w, "water"), oilBefore = Total(w, "oil");
        Assert.Equal(510, oilBefore);
        int slick = Enumerable.Range(4, 6).Sum(x => Enumerable.Range(4, 6).Count(z => w.GetFill(new(x, 2, z)).Mat == oil));
        output.WriteLine($"slick of {slick} cells");
        Assert.True(slick > 25);

        Assert.True(sim.Fire.Ignite(FireTarget.Fill(new(6, 2, 6))));
        int most = 0;
        for (int i = 0; i < 100; i++) { FireScenes.Steps(sim, 1); most = Math.Max(most, sim.Fire.BurningCount); }
        FireScenes.Settle(sim);
        output.WriteLine($"at most {most} cells burning, oil left {Total(w, "oil")}, water {waterBefore} → {Total(w, "water")}");
        Assert.True(most > slick * 3 / 4, "the whole slick was alight at once");
        Assert.Equal(oilBefore, Total(w, "oil") + sim.Fire.UnitsBurnt);
        Assert.True(Total(w, "oil") < 30);
        Assert.True(Total(w, "water") >= waterBefore * 8 / 10, "only a little of the water boiled off");
    }

    [Fact]
    public void AWoodenFloorBurnsAway()
    {
        var sim = FireScenes.Field();
        var w = sim.World;
        ushort wood = w.Materials.Id("wood"), brick = w.Materials.Id("brick");
        // A deck of thin floors on brick walls, two metres up.
        for (int z = 4; z <= 9; z++)
        for (int x = 4; x <= 9; x++) w.SetFace(new(x, 3, z), Axis.Y, wood);
        for (int y = 1; y <= 2; y++)
        for (int i = 4; i <= 9; i++) w.SetFace(new(4, y, i), Axis.X, brick);
        Assert.True(Nav.IsStandable(w, new(6, 3, 6)));
        int gone = 0;
        sim.Fire.BurntOut += f =>
        {
            Assert.Equal(MaterialTable.Air, w.GetFace(f.Target.Cell, Axis.Y)); // the hole is there when it is told
            gone++;
        };
        Assert.True(sim.Fire.Ignite(FireTarget.Face(new(4, 3, 4), Axis.Y)));
        int steps = FireScenes.Settle(sim);
        output.WriteLine($"burnt for {steps} steps, ash {Total(w, "ash")}");
        Assert.Equal(36, gone);
        Assert.False(Nav.IsStandable(w, new(6, 3, 6)));
        Assert.Equal(36 * 63, sim.Fire.UnitsBurnt);
        Assert.Equal(36 * (63 / 12), sim.Fire.AshMade);
        Assert.Equal(sim.Fire.AshMade - sim.Fire.AshLost, Total(w, "ash"));
        Assert.Equal(brick, w.GetFace(new(4, 1, 6), Axis.X)); // the walls stand
    }

    [Fact]
    public void SnowThrownOnAFirePutsItOut()
    {
        var sim = FireScenes.Field();
        var w = sim.World;
        var log = new Int3(6, 1, 6);
        w.SetSolid(log, w.Materials.Id("wood"));
        Assert.True(sim.Fire.Ignite(FireTarget.Block(log)));
        FireScenes.Steps(sim, 50);
        Assert.True(sim.Fire.IsBurning(log));
        Assert.True(w.GetTemperature(new(6, 2, 6)) > 200, $"{w.GetTemperature(new(6, 2, 6))} °C above it");
        FireEnd? end = null;
        sim.Fire.Extinguished += (f, why) => end = why;
        Assert.True(sim.Materials.Deposit(6, 6, 5, w.Materials.Id("snow"), 60));
        FireScenes.Steps(sim, 1);
        Assert.Equal(FireEnd.Doused, end);
        FireScenes.Settle(sim);
        Assert.Equal(0, sim.Fire.BurningCount);
        Assert.NotEqual(MaterialTable.Air, w.GetSolid(log)); // charred, not gone
        int burnt = sim.Fire.BurntOf(FireTarget.Block(log));
        Assert.InRange(burnt, 10, 15);

        // Lit again it goes on from there.
        Assert.True(sim.Fire.Ignite(FireTarget.Block(log)));
        Assert.Equal(255 - burnt, sim.Fire.FireAt(FireTarget.Block(log))!.Value.Fuel);
        FireScenes.Settle(sim);
        Assert.Equal(MaterialTable.Air, w.GetSolid(log));
        Assert.Equal(255, sim.Fire.UnitsBurnt);
    }

    [Fact]
    public void ABurstPipePutsAFireOut()
    {
        var sim = FireScenes.Room(4, 3, 5, out var door);
        door.Set(StateKeys.Open, true);
        var w = sim.World;
        for (int z = 4; z <= 8; z++)
        for (int x = 4; x <= 7; x++) w.SetFace(new(x, 1, z), Axis.Y, w.Materials.Id("wood"));
        var net = sim.Networks;
        net.Catalog.AddMedium(new NetworkMediumDef("water") { Material = "water" });
        ushort pipe = net.Catalog.AddKind(new NetworkKindDef("water pipe", "water") { VolumePerCell = 40, LeakRate = 60 });
        for (int x = 4; x <= 7; x++) net.AddSegment(new(x, 3, 6), pipe);
        net.AddNode(new NetworkNodeDef("main", 60, NetworkPortDef.Out("water", 1)), new(4, 3, 6));
        Assert.Equal(1, sim.Fire.Ignite(new Int3(5, 1, 5)) > 0 ? 1 : 0);
        FireScenes.Steps(sim, 60);
        int before = sim.Fire.BurningCount;
        Assert.True(before > 0);
        var ends = new List<FireEnd>();
        sim.Fire.Extinguished += (_, why) => ends.Add(why);
        Assert.True(net.DestroySegment(new(6, 3, 6), pipe));
        FireScenes.Steps(sim, 300);
        output.WriteLine($"{before} burning when the pipe burst, then {string.Join(",", ends)}; left {sim.Fire.BurningCount}");
        Assert.Equal(0, sim.Fire.BurningCount);
        Assert.Contains(ends, e => e is FireEnd.Doused or FireEnd.NoAir);
    }

    [Fact]
    public void HeatAloneLightsAThingAndStoneNever()
    {
        var sim = FireScenes.Field();
        var w = sim.World;
        w.SetSolid(new(5, 1, 5), w.Materials.Id("wood"));
        w.SetSolid(new(9, 1, 9), w.Materials.Id("stone"));
        sim.Air.Thermal.SetSource(new(6, 1, 5), 250); // below the 300 °C of wood
        sim.Air.Thermal.SetSource(new(9, 1, 8), 900);
        FireScenes.Steps(sim, 200);
        Assert.Equal(0, sim.Fire.BurningCount);
        sim.Air.Thermal.SetSource(new(6, 1, 5), 320);
        FireScenes.Steps(sim, 8);
        Assert.True(sim.Fire.IsBurning(FireTarget.Block(new(5, 1, 5))));
        Assert.Equal(1, sim.Fire.BurningCount);
    }

    [Fact]
    public void SomethingFlammablePutWhereItIsHotCatchesFire()
    {
        var sim = FireScenes.Field();
        var w = sim.World;
        sim.Air.Thermal.SetSource(new(6, 1, 5), 500);
        FireScenes.Steps(sim, 50);
        w.SetFace(new(6, 1, 5), Axis.X, w.Materials.Id("cloth"));
        var chair = w.Entities.Spawn("chair", new(6, 1, 5))!;
        FireScenes.Steps(sim, 8);
        Assert.True(sim.Fire.IsBurning(FireTarget.Face(new(6, 1, 5), Axis.X)));
        Assert.True(sim.Fire.IsBurning(chair));
    }

    [Fact]
    public void EntitiesBurnAndAreGone()
    {
        var sim = FireScenes.Field();
        var w = sim.World;
        w.SetFace(new(5, 1, 5), Axis.Z, w.Materials.Id("brick"));
        var chair = w.Entities.Spawn("chair", new(5, 1, 5))!;
        var chest = w.Entities.Spawn("chest", new(8, 1, 5))!;
        var cloth = w.Entities.SpawnOnFace("tapestry", new(5, 1, 5), Axis.Z, FaceSide.Positive)!;
        int gone = 0;
        sim.Fire.BurntOut += f => { gone++; Assert.Null(w.Entities.Get(f.Target.EntityId)); Assert.Equal(new Int3(5, 1, 5), f.Cell); };
        Assert.True(sim.Fire.Ignite(chair));
        Assert.False(sim.Fire.Ignite(chest)); // of iron, as far as its type says
        FireScenes.Settle(sim);
        Assert.Equal(2, gone);
        Assert.False(chair.Alive);
        Assert.False(cloth.Alive);
        Assert.True(chest.Alive);
        Assert.Equal(220, sim.Fire.UnitsBurnt);
        Assert.Equal(10, Total(w, "ash")); // of the chair: 120 / 12
    }

    [Fact]
    public void ABurningEntityThatIsTakenAwayStopsBurning()
    {
        var sim = FireScenes.Field();
        var chair = sim.World.Entities.Spawn("chair", new(5, 1, 5))!;
        sim.Fire.Ignite(chair);
        FireScenes.Steps(sim, 5);
        (FireInfo Info, FireEnd Why)? end = null;
        sim.Fire.Extinguished += (f, why) => end = (f, why);
        sim.World.Entities.Remove(chair);
        Assert.False(sim.Fire.IsBurning(chair));
        Assert.Empty(sim.Fire.Fires);
        FireScenes.Steps(sim, 1);
        Assert.Equal(FireEnd.Removed, end!.Value.Why);
        Assert.Equal(new Int3(5, 1, 5), end.Value.Info.Cell);
        FireScenes.Settle(sim);
    }

    [Fact]
    public void SteamAndColdPutFireOut()
    {
        var sim = FireScenes.Room(3, 3, 3, out _);
        var w = sim.World;
        w.SetSolid(new(5, 1, 5), w.Materials.Id("wood"));
        var ends = new List<FireEnd>();
        sim.Fire.Extinguished += (_, why) => ends.Add(why);
        sim.Fire.Ignite(FireTarget.Block(new(5, 1, 5)));
        FireScenes.Steps(sim, 10);
        // A steady jet of it: it condenses on the cold walls.
        for (int i = 0; i < FireSim.StarveSteps + 2; i++)
        {
            foreach (var x in new[] { 4, 5, 6 })
            foreach (var z in new[] { 4, 5, 6 })
            foreach (var y in new[] { 1, 2, 3 }) w.SetGas(new(x, y, z), w.Materials.Id("steam"), 250);
            FireScenes.Steps(sim, 1);
        }
        Assert.Equal(FireEnd.NoAir, Assert.Single(ends));

        var cold = FireScenes.Field();
        cold.World.SetSolid(new(5, 1, 5), cold.World.Materials.Id("wood"));
        ends.Clear();
        cold.Fire.Extinguished += (_, why) => ends.Add(why);
        for (int k = 0; k < 5; k++)
        {
            var (dx, dy, dz) = new[] { (1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1), (0, 1, 0) }[k];
            cold.Air.Thermal.SetSource(new(5 + dx, 1 + dy, 5 + dz), -150);
        }
        cold.Fire.Ignite(FireTarget.Block(new(5, 1, 5)));
        FireScenes.Steps(cold, FireSim.StarveSteps + 5);
        Assert.Equal(FireEnd.Cold, Assert.Single(ends));
    }

    [Fact]
    public void AFireproofAreaStaysWhole()
    {
        var sim = FireScenes.Field();
        var w = sim.World;
        ushort wood = w.Materials.Id("wood");
        for (int x = 3; x <= 12; x++) w.SetFace(new(x, 1, 5), Axis.Z, wood);
        var area = Box3.Of(new(9, 0, 0), new(15, 8, 15));
        Assert.True(sim.Fire.SetFireproof(area));
        Assert.False(sim.Fire.SetFireproof(area));
        Assert.Throws<ArgumentException>(() => sim.Fire.SetFireproof(new Box3(new(1, 0, 0), new(0, 0, 0))));
        Assert.False(sim.Fire.Ignite(FireTarget.Face(new(10, 1, 5), Axis.Z)));
        Assert.True(sim.Fire.Ignite(FireTarget.Face(new(3, 1, 5), Axis.Z)));
        FireScenes.Settle(sim);
        for (int x = 3; x <= 12; x++) Assert.Equal(x < 9 ? MaterialTable.Air : wood, w.GetFace(new(x, 1, 5), Axis.Z));

        // Marking a place where it burns puts it out; unmarked, what is hot enough burns.
        Assert.True(sim.Fire.ClearFireproof(area));
        sim.Fire.Ignite(FireTarget.Face(new(10, 1, 5), Axis.Z));
        FireScenes.Steps(sim, 3);
        FireEnd? end = null;
        sim.Fire.Extinguished += (_, why) => end = why;
        sim.Fire.SetFireproof(area);
        FireScenes.Steps(sim, 1);
        Assert.Equal(FireEnd.Fireproof, end);
        sim.Air.Thermal.SetSource(new(12, 1, 5), 500);
        FireScenes.Steps(sim, 20);
        Assert.Equal(0, sim.Fire.BurningCount);
        sim.Fire.ClearFireproof(area);
        FireScenes.Steps(sim, 8);
        Assert.True(sim.Fire.BurningCount > 0);
    }

    [Fact]
    public void NoMoreBurnsAtOnceThanAllowedAndTheRestFollows()
    {
        var sim = FireScenes.Field();
        var w = sim.World;
        for (int x = 2; x <= 13; x++) w.SetFace(new(x, 1, 5), Axis.Z, w.Materials.Id("cloth"));
        sim.Fire.MaxBurning = 3;
        int most = 0, lit = 0;
        sim.Fire.Ignited += _ => { lit++; most = Math.Max(most, sim.Fire.BurningCount); };
        for (int x = 2; x <= 4; x++)
        {
            Assert.True(sim.Fire.Ignite(FireTarget.Face(new(x, 1, 5), Axis.Z)));
            if (x < 4) FireScenes.Steps(sim, 7);
        }
        Assert.False(sim.Fire.Ignite(FireTarget.Face(new(9, 1, 5), Axis.Z)));
        FireScenes.Settle(sim);
        Assert.Equal(3, most);
        Assert.True(lit > 3);
        Assert.Throws<ArgumentOutOfRangeException>(() => sim.Fire.MaxBurning = -1);
    }

    [Fact]
    public void NothingInTheDefaultTableBurns()
    {
        var sim = FireScenes.Field(16, MaterialTable.CreateDefault());
        var w = sim.World;
        for (ushort id = 1; id < w.Materials.Count; id++) Assert.Null(w.Materials[id].Burn);
        w.SetSolid(new(5, 1, 5), w.Materials.Id("wood"));
        sim.Air.Thermal.SetSource(new(6, 1, 5), 900);
        FireScenes.Steps(sim, 100);
        Assert.Equal(0, sim.Fire.Ignite(new Int3(6, 1, 5)));
        Assert.Equal(0, sim.Fire.AwakeCount);
        Assert.DoesNotContain(w.CollectState(), b => b.Key == "fire");
    }

    [Fact]
    public void WhatBurnsAndWhatItGivesOffAddUp()
    {
        // A closed cellar and a gas that neither fades nor condenses: every unit can be counted.
        var table = MaterialTables.With(MaterialTables.CreateFlammable(), d => d.Name switch
        {
            "coal" => d with { Burn = Flammability.Coal with { BurnRate = 16, CatchSteps = 10, Gives = new[] { new GasYield("smoke", 5), new GasYield("fume", 2) } } },
            "smoke" => d with { Smothers = 0 },
            _ => d,
        });
        table.Add(new("fume", MaterialKind.Gas, 0.5f, 0.6f, 0.2f) { Smothers = 0 });
        var sim = FireScenes.Field(16, table);
        var w = sim.World;
        w.SetSolidBox(new(0, 0, 0), new(8, 8, 8), w.Materials.Id("stone"));
        w.SetSolidBox(new(2, 2, 2), new(6, 6, 6), 0);
        w.SetFill(new(3, 2, 3), w.Materials.Id("coal"), 250);
        w.SetFill(new(4, 2, 3), w.Materials.Id("coal"), 201);
        Assert.True(sim.Fire.Ignite(FireTarget.Fill(new(3, 2, 3))));
        int burning = 0;
        for (int i = 0; i < 3000 && sim.Fire.AwakeCount > 0; i++)
        {
            FireScenes.Steps(sim, 1);
            burning = Math.Max(burning, sim.Fire.BurningCount);
            Assert.Equal(451, Total(w, "coal") + sim.Fire.UnitsBurnt);
            Assert.Equal(7 * sim.Fire.UnitsBurnt, sim.Fire.GasMade);
            Assert.Equal(sim.Fire.GasMade - sim.Fire.GasLost,
                (w.TotalGasFine(w.Materials.Id("smoke")) + w.TotalGasFine(w.Materials.Id("fume"))) / World.GasScale);
        }
        Assert.True(burning >= 2);
        Assert.Equal(451, sim.Fire.UnitsBurnt);
        Assert.Equal(sim.Fire.AshMade - sim.Fire.AshLost, Total(w, "ash"));
        Assert.InRange(sim.Fire.AshMade, 451 / 8 - burning, 451 / 8); // each fire rounds down
    }

    [Fact]
    public void ABodyNearAFireLearnsHowHotItIs()
    {
        var sim = FireScenes.Field();
        var w = sim.World;
        w.SetSolid(new(5, 1, 5), w.Materials.Id("wood"));
        var agent = sim.Spawn("a", new(6, 1, 5));
        var before = sim.Fire.ExposureOf(agent);
        Assert.Equal((10f, 0), (before.Celsius, before.Flames));
        sim.Fire.Ignite(FireTarget.Block(new(5, 1, 5)));
        FireScenes.Steps(sim, 10);
        var beside = sim.Fire.ExposureOf(agent);
        Assert.True(beside.Celsius > 150);
        Assert.Equal(1, beside.Flames);
        sim.Teleport(agent, new(12, 1, 12));
        var away = sim.Fire.ExposureOf(agent);
        Assert.True(away.Celsius < 30);
        Assert.Equal(0, away.Flames);
    }

    [Fact]
    public void FireGivesLightWithinALimit()
    {
        var sim = FireScenes.Field(32);
        var w = sim.World;
        for (int x = 0; x < 32; x++)
        for (int z = 0; z < 32; z += 4) w.SetFace(new(x, 1, z), Axis.Z, w.Materials.Id("cloth"));
        sim.Fire.MaxLights = 5;
        sim.Lights.Ambient = 0;
        Assert.Equal(0, sim.Lights.LightAt(new(2, 1, 1)));
        sim.Fire.Ignite(FireTarget.Face(new(2, 1, 0), Axis.Z));
        Assert.Single(sim.Fire.Lights);
        Assert.Equal(1, sim.Lights.Count);
        Assert.True(sim.Lights.LightAt(new(2, 1, 1)) > 100); // at once
        for (int x = 0; x < 32; x++)
        for (int z = 0; z < 32; z += 4) sim.Fire.Ignite(FireTarget.Face(new(x, 1, z), Axis.Z));
        Assert.Equal(5, sim.Fire.Lights.Count);
        Assert.Equal(5, sim.Lights.Count);
        FireScenes.Settle(sim);
        Assert.Empty(sim.Fire.Lights);
        Assert.Equal(0, sim.Lights.Count);
        Assert.Equal(0, sim.Lights.LightAt(new(2, 1, 1)));

        // A map made while it burns has the light too.
        var late = FireScenes.Field();
        late.World.SetSolid(new(5, 1, 5), late.World.Materials.Id("wood"));
        late.Fire.Ignite(FireTarget.Block(new(5, 1, 5)));
        Assert.Null(late.LightsIfAny);
        late.Lights.Ambient = 0;
        Assert.True(late.Lights.LightAt(new(6, 1, 5)) > 100);
    }

    [Fact]
    public void CharredBeamsStand()
    {
        var table = MaterialTables.With(MaterialTables.CreateFlammable(),
            d => d.Name == "wood" ? d with { Burn = Flammability.Wood with { Becomes = "charred", BurnRate = 100 } } : d);
        table.Add(new("charred", MaterialKind.Solid, 0.1f, 0.1f, 0.1f));
        var sim = FireScenes.Field(16, table);
        var w = sim.World;
        w.SetSolid(new(5, 1, 5), w.Materials.Id("wood"), CellShape.Slab);
        w.SetFace(new(5, 1, 5), Axis.X, w.Materials.Id("wood"));
        Assert.Equal(2, sim.Fire.Ignite(new Int3(5, 1, 5)));
        FireScenes.Settle(sim);
        Assert.Equal(w.Materials.Id("charred"), w.GetSolid(new(5, 1, 5)));
        Assert.Equal(CellShape.Slab, w.GetShape(new(5, 1, 5)));
        Assert.Equal(w.Materials.Id("charred"), w.GetFace(new(5, 1, 5), Axis.X));
        Assert.Equal(128 + 63, sim.Fire.UnitsBurnt);
    }

    [Fact]
    public void TimeStandsStillForFireWhileAPlayerThinks()
    {
        var sim = FireScenes.Field();
        sim.World.SetSolid(new(5, 1, 5), sim.World.Materials.Id("wood"));
        sim.Spawn("a", new(12, 1, 12));
        sim.Fire.Ignite(FireTarget.Block(new(5, 1, 5)));
        FireScenes.Steps(sim, 10);
        sim.EnterTurnMode();
        var before = sim.Fire.Fires.Single();
        for (int i = 0; i < 600; i++) sim.Step();
        Assert.Equal(before, sim.Fire.Fires.Single());
        sim.EndTurn(); // the world settles between rounds
        Assert.Equal(before.Age + sim.RoundSettleSteps, sim.Fire.Fires.Single().Age);
    }

    [Fact]
    public void WhatAWoodenPostCarriedComesDownWhenItHasBurntAway()
    {
        // A stone beam's worth of brick on one wooden post, a lamp on the post.
        var table = MaterialTables.With(MaterialTables.CreateFlammable(), d => d.Name is "wood" or "brick" ? d with { Span = 2 } : d);
        var sim = FireScenes.Field(16, table);
        var w = sim.World;
        sim.Structure.Enabled = true;
        w.SetSolid(new(6, 1, 6), w.Materials.Id("wood"));
        w.SetSolid(new(6, 2, 6), w.Materials.Id("brick"));
        var fallen = new List<Piece>();
        sim.Structure.Broken += e => { Assert.Equal(BreakCause.Collapse, e.Cause); fallen.Add(e.Piece); };
        var chest = w.Entities.Spawn("chair", new(6, 3, 6))!;
        sim.Fire.SetFireproof(Box3.Of(chest.Cell, chest.Cell));
        sim.Fire.Ignite(FireTarget.Block(new(6, 1, 6)));
        FireScenes.Settle(sim);
        FireScenes.Steps(sim, 10);
        Assert.Equal(new[] { Piece.Block(new(6, 2, 6)) }, fallen);
        Assert.Equal(1, chest.Cell.Y);
    }
}
