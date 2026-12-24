using Sim;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>Gas that burns, spreads its fire, explodes and is used up exactly.</summary>
public class GasFireTests(ITestOutputHelper output)
{
    private static MaterialTable Table()
    {
        var t = MaterialTables.CreateFlammable();
        MaterialTables.AddFuelGases(t);
        return t;
    }

    /// <summary>A sealed stone box with cells 1…x, 1…y, 1…z inside, at 10 °C.</summary>
    private static Simulation Box(int x, int y, int z, string wall = "stone")
    {
        var w = new World(Table(), FireScenes.Defs()) { AmbientTemperature = 10 };
        ushort stone = w.Materials.Id(wall);
        w.SetSolidBox(new(0, 0, 0), new(x + 1, y + 1, z + 1), stone);
        w.SetSolidBox(new(1, 1, 1), new(x, y, z), 0);
        return new Simulation(w);
    }

    private static void Fill(World w, string gas, byte amount, Int3 from, Int3 to)
    {
        for (int y = from.Y; y <= to.Y; y++)
        for (int z = from.Z; z <= to.Z; z++)
        for (int x = from.X; x <= to.X; x++)
            w.SetGas(new(x, y, z), w.Materials.Id(gas), amount);
    }

    private static long Units(World w, string gas) => w.TotalGasFine(w.Materials.Id(gas)) / World.GasScale;

    [Fact]
    public void AThinCloudBurnsFromTheSparkOutwardsAndEveryUnitIsAccountedFor()
    {
        var sim = Box(12, 2, 3);
        var w = sim.World;
        Fill(w, "vapour", 100, new(1, 1, 1), new(12, 2, 3));
        long before = w.TotalGasFine(w.Materials.Id("vapour"));
        FireScenes.Steps(sim, 5);
        Assert.Equal(0, sim.GasFire.BurningCount);
        var lit = new List<GasFlame>();
        sim.GasFire.Ignited += lit.Add;
        sim.GasFire.Exploded += _ => Assert.Fail("too thin");
        Assert.True(sim.GasFire.Ignite(new(1, 1, 1)));
        int reached = 0, steps = 0, most = 0;
        for (; steps < 200 && (steps < 3 || sim.GasFire.BurningCount > 0); steps++)
        {
            FireScenes.Steps(sim, 1);
            most = Math.Max(most, sim.GasFire.BurningCount);
            if (reached == 0 && sim.GasFire.Burning.Any(f => f.Cell.X == 12)) reached = steps;
        }
        output.WriteLine($"out after {steps} steps, at the far end after {reached}, at most {most} cells; {sim.GasFire.UnitsBurnt} units");
        Assert.InRange(reached, 15, 40); // eleven metres at five a second, a little more where it has thinned
        Assert.Equal(new Int3(1, 1, 1), lit[0].Cell);
        Assert.True(sim.GasFire.UnitsBurnt > 72 * 100 * 3 / 4);
        Assert.Equal(before, w.TotalGasFine(w.Materials.Id("vapour")) + sim.GasFire.UnitsBurnt * World.GasScale);
        Assert.Equal(sim.GasFire.UnitsBurnt, sim.GasFire.GasMade);
        Assert.Equal(sim.GasFire.GasMade - sim.GasFire.GasLost, Units(w, "smoke"));
        Assert.True(w.GetTemperature(new(6, 1, 2)) > 100);
    }

    [Fact]
    public void ADenseCloudExplodesOnceAndIsGone()
    {
        var sim = Box(6, 3, 4, "brick");
        var w = sim.World;
        for (int y = 1; y <= 3; y++)
        for (int z = 1; z <= 4; z++)
            w.SetSolid(new(7, y, z), w.Materials.Id("glass"));
        Fill(w, "fuelgas", 200, new(1, 1, 1), new(6, 3, 4));
        var agent = sim.Spawn("a", new(2, 1, 2));
        sim.Hazards.Define("person", new HazardLimits());
        sim.Hazards.Everyone = "person";
        var told = new List<object>();
        sim.GasFire.Exploded += e => told.Add(e);
        sim.Structure.Exploded += e => told.Add(e);
        sim.Hazards.Exposed += e => { if (e.Kind == HazardKind.Blast) told.Add(e); };
        Assert.True(sim.GasFire.Ignite(new(3, 2, 2)));
        FireScenes.Steps(sim, 1);
        var gas = Assert.IsType<GasExplosion>(told[0]);
        output.WriteLine(string.Join("\n", told));
        Assert.Equal((8, 320), (gas.Radius, gas.Power));
        Assert.InRange(gas.Units, 60 * 190, 72 * 200);
        Assert.Equal(gas.Centre, Assert.IsType<ExplodedEvent>(told[1]).Centre);
        Assert.Equal(agent, Assert.IsType<HazardEvent>(told[2]).Agent);
        Assert.Equal(0, w.GetSolid(new(7, 1, 1)));
        FireScenes.Steps(sim, 50);
        Assert.Equal(1, told.Count(e => e is GasExplosion));
    }

    [Theory]
    [InlineData("fire")]
    [InlineData("heat")]
    [InlineData("blast")]
    public void FireHotAirAndExplosionsLightIt(string how)
    {
        var sim = Box(8, 2, 3);
        var w = sim.World;
        w.SetFill(new(8, 1, 2), w.Materials.Id("oil"), 200);
        FireScenes.Steps(sim, 2);
        Fill(w, "vapour", 90, new(1, 1, 1), new(4, 2, 3));
        if (how == "fire") Assert.True(sim.Fire.Ignite(FireTarget.Fill(new(8, 1, 2))));
        if (how == "heat") sim.Air.Thermal.SetSource(new(2, 1, 2), 300);
        if (how == "blast") sim.Structure.Explode(new(6, 1, 2), 5, 10);
        for (int i = 0; i < 100 && sim.GasFire.UnitsBurnt == 0; i++) FireScenes.Steps(sim, 1);
        Assert.True(sim.GasFire.UnitsBurnt > 0);
    }

    [Fact]
    public void TooThinSmotheredOrFireproofItDoesNotBurn()
    {
        var sim = Box(4, 2, 4);
        var w = sim.World;
        Fill(w, "vapour", 9, new(1, 1, 1), new(4, 2, 4));
        Assert.False(sim.GasFire.Ignite(new(2, 1, 2)));
        Fill(w, "vapour", 250, new(1, 1, 1), new(4, 2, 4));
        Fill(w, "smoke", 200, new(1, 1, 1), new(4, 2, 4));
        Assert.False(sim.GasFire.Ignite(new(2, 1, 2)));
        Fill(w, "smoke", 0, new(1, 1, 1), new(4, 2, 4));
        Assert.True(sim.GasFire.Ignite(new(2, 1, 2)));
        sim.Fire.SetFireproof(new Box3(new(0, 0, 0), new(5, 5, 5)));
        Assert.False(sim.GasFire.Ignite(new(2, 1, 2)));
        FireScenes.Steps(sim, 3);
        Assert.Equal(0, sim.GasFire.UnitsBurnt);
    }

    [Fact]
    public void ALeakThatBurnsGoesOnBurningAndDoesNotExplode()
    {
        var sim = FireScenes.Field(16, Table());
        var w = sim.World;
        sim.Air.Gas.SetEmitter(new(8, 1, 8), w.Materials.Id("fuelgas"), 130);
        sim.GasFire.Exploded += _ => Assert.Fail("it burns as it comes");
        for (int i = 0; i < 20 && !sim.GasFire.Ignite(new(8, 1, 8)); i++) FireScenes.Steps(sim, 1);
        _ = sim.Lights;
        FireScenes.Steps(sim, 300);
        Assert.True(sim.GasFire.IsBurning(new(8, 1, 8)));
        Assert.NotEmpty(sim.Fire.Lights);
        Assert.True(sim.Hazards.StrengthAt(new(8, 1, 8), HazardKind.Fire) > 0);
        Assert.InRange(sim.GasFire.BurningCount, 1, 30);
        sim.Air.Gas.RemoveEmitter(new(8, 1, 8), w.Materials.Id("fuelgas"));
        FireScenes.Steps(sim, 40);
        Assert.Equal(0, sim.GasFire.BurningCount);
    }

    [Fact]
    public void AHallFullOfItIsWorkedOffWithinTheLimits()
    {
        var table = MaterialTables.With(Table(), d => d.Name == "fuelgas" ? d with { GasFire = d.GasFire! with { ExplodesFrom = 60 } } : d);
        var w = new World(table) { AmbientTemperature = 10 };
        w.SetSolidBox(new(0, 0, 0), new(31, 0, 31), w.Materials.Id("stone"));
        w.SetSolidBox(new(0, 6, 0), new(31, 6, 31), w.Materials.Id("stone"));
        Fill(w, "fuelgas", 220, new(8, 1, 8), new(27, 5, 27));
        var sim = new Simulation(w);
        int bangs = 0, most = 0;
        sim.GasFire.Exploded += _ => bangs++;
        // Blasts do nothing here but answer with another spark each: it ends with the gas.
        sim.Structure.Exploded += e => sim.GasFire.Ignite(e.Centre);
        sim.GasFire.Ignite(new(16, 2, 16));
        int step = 0;
        for (; step < 120; step++)
        {
            int before = bangs;
            FireScenes.Steps(sim, 1);
            Assert.InRange(bangs - before, 0, GasFireSim.MaxExplosions);
            Assert.InRange(sim.GasFire.BurningCount, 0, GasFireSim.DefaultMaxBurning);
            Assert.True(sim.Structure.QueuedExplosions.Count <= GasFireSim.MaxExplosions);
            most = Math.Max(most, sim.GasFire.BurningCount);
            if (step > 5 && sim.GasFire.BurningCount == 0 && bangs == before) break;
        }
        output.WriteLine($"{bangs} explosions, at most {most} cells burning, {step} steps, {sim.GasFire.UnitsBurnt} units burnt, {Units(w, "fuelgas")} left");
        Assert.InRange(bangs, 3, 100);
        Assert.True(most > 20);
    }

    [Fact]
    public void ASaveMadeInAnyOfItsEventsGoesOnExactly()
    {
        Simulation New()
        {
            var sim = Box(9, 3, 9);
            sim.World.SetFill(new(8, 1, 8), sim.World.Materials.Id("oil"), 120);
            return sim;
        }
        void Act(Simulation s, Int3 cell) => s.World.AddGas(cell, s.World.Materials.Id("vapour"), 3);

        var sim = New();
        _ = sim.Lights;
        var files = new List<(byte[] File, long Tick)>();
        void Note() { if (files.Count(f => f.Tick == sim.Tick) < 2) files.Add((FireScenes.Save(sim.World), sim.Tick)); }
        sim.GasFire.Ignited += f => { Act(sim, f.Cell); Note(); };
        sim.GasFire.Exploded += e => { Act(sim, e.Centre); Note(); };
        sim.World.GasChanged += c => { if (c == new Int3(5, 1, 5)) Note(); };
        sim.Air.Gas.SetEmitter(new(5, 1, 5), sim.World.Materials.Id("vapour"), 90);
        FireScenes.Steps(sim, 12);
        Fill(sim.World, "fuelgas", 200, new(1, 2, 1), new(2, 3, 3));
        sim.Fire.Ignite(FireTarget.Fill(new(8, 1, 8)));
        FireScenes.Steps(sim, 25);
        output.WriteLine($"{files.Count} files, {sim.GasFire.UnitsBurnt} units burnt");
        Assert.True(sim.GasFire.UnitsBurnt > 1000);
        var expected = FireScenes.Save(sim.World);
        int light = sim.Lights.LightAt(new(4, 1, 4));
        int compared = 0;
        foreach (var (file, tick) in files.Where((f, i) => f.Tick > 12 * 6 && f.Tick < sim.Tick && // (one made in the last step still has the rest of it to do)
             (f.Tick < 20 * 6 || i % 4 == 0)))
        {
            var again = New();
            again.GasFire.Ignited += f => Act(again, f.Cell);
            again.GasFire.Exploded += e => Act(again, e.Centre);
            WorldSerializer.LoadInto(again.World, new MemoryStream(file));
            Assert.Equal(file, FireScenes.Save(again.World));
            while (again.Tick < sim.Tick) again.Step();
            Assert.Equal(expected, FireScenes.Save(again.World));
            Assert.Equal(light, again.Lights.LightAt(new(4, 1, 4)));
            compared++;
        }
        Assert.True(compared > 5);
    }

    [Fact]
    public void AGasThatCouldBurnAndDoesNotCostsNoMemoryAndLeavesNoTrace()
    {
        var plain = FireScenes.Field();
        FireScenes.Steps(plain, 3);
        var never = FireScenes.Field(16, Table());
        FireScenes.Steps(never, 3);
        Assert.DoesNotContain(never.World.CollectState(), b => b.Key == GasFireSim.StateKey);
        Assert.DoesNotContain(plain.SystemsIn(StepPhase.AfterWorld), s => s == "gas fire");
        Assert.DoesNotContain(plain.World.CollectState(), b => b.Key is GasFireSim.StateKey or StructureSim.StateKey);

        var sim = Box(8, 3, 8);
        Fill(sim.World, "vapour", 180, new(1, 1, 1), new(8, 3, 8));
        for (int i = 0; i < 600 && sim.Air.Gas.ActiveCount > 0; i++) FireScenes.Steps(sim, 1);
        Assert.Equal(0, Allocations.Of(() => FireScenes.Steps(sim, 20)));
        Assert.Equal(0, sim.GasFire.UnitsBurnt);
    }

    [Fact]
    public void HandlersMayFailAndLoad()
    {
        var sim = Box(6, 2, 6);
        Fill(sim.World, "vapour", 60, new(1, 1, 1), new(6, 2, 6)); // thin enough not to explode where it gathers
        sim.GasFire.Ignite(new(3, 1, 3));
        var file = FireScenes.Save(sim.World);
        int heard = 0;
        Action<GasFlame> faulty = _ => throw new InvalidOperationException("faulty");
        sim.GasFire.Ignited += faulty;
        sim.GasFire.Ignited += _ => heard++;
        Assert.ThrowsAny<InvalidOperationException>(() => FireScenes.Steps(sim, 1));
        Assert.Equal(1, heard);
        sim.GasFire.Ignited -= faulty;
        sim.GasFire.Ignited += _ => WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        while (sim.GasFire.UnitsBurnt == 0 && heard < 2) sim.Step();
        Assert.Equal(file, FireScenes.Save(sim.World));

        var block = Burning(file).World.CollectState().Single(b => b.Key == GasFireSim.StateKey).Bytes;
        Assert.True(block.Length > 60);

        Simulation Burning(byte[] from)
        {
            var other = Box(6, 2, 6);
            WorldSerializer.LoadInto(other.World, new MemoryStream(from));
            FireScenes.Steps(other, 4);
            Assert.True(other.GasFire.BurningCount > 0);
            return other;
        }
    }
}
