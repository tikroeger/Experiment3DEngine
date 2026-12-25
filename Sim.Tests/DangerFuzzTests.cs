using Sim;
using Xunit.Abstractions;

namespace Sim.Tests;

/// <summary>
/// Random play with torches, gas, fire, explosions and people in it, once in one go and once saved and loaded
/// over and over: the same is told and the same comes out, and no gas is lost or made up.
/// </summary>
public class DangerFuzzTests(ITestOutputHelper output)
{
    private const int SizeX = 14, SizeZ = 10, Height = 4;

    private static Simulation New()
    {
        var table = MaterialTables.CreateFlammable();
        MaterialTables.AddFuelGases(table);
        var defs = FireScenes.Defs();
        defs.Add(new EntityDef("torch") { Carriable = true, Weight = 1, Burn = Flammability.Torch with { BurnRate = 8 }, FuelUnits = 60, BurnsInHand = true, FeelsBlast = 30 });
        var w = new World(table, defs) { AmbientTemperature = 10 };
        ushort stone = w.Materials.Id("stone"), wood = w.Materials.Id("wood");
        w.SetSolidBox(new(0, 0, 0), new(SizeX + 1, Height + 1, SizeZ + 1), stone);
        w.SetSolidBox(new(1, 1, 1), new(SizeX, Height, SizeZ), 0);
        for (int z = 1; z <= SizeZ; z++)
        for (int y = 1; y <= Height; y++)
            if (z != 5 || y > 2) w.SetFace(new(8, y, z), Axis.X, wood);
        w.SetSolidBox(new(10, 3, 3), new(13, 3, 3), wood);
        var sim = new Simulation(w);
        Listen(sim);
        return sim;
    }

    /// <summary>What a game sets at every start.</summary>
    private static void Listen(Simulation sim)
    {
        sim.Hazards.Define("person", new HazardLimits { HotC = 45, Gases = new[] { new GasLimit("smoke", 20, Breathed: true), new GasLimit("vapour", 10) } });
        sim.Hazards.Everyone = "person";
        sim.Hazards.EntityBlasted += e => sim.World.Entities.Remove(e.Entity);
        sim.Structure.Enabled = true;
    }

    private static void Log(Simulation sim, List<string> told)
    {
        sim.Hazards.Exposed += e => told.Add($"{sim.Tick} {e.Agent.Id} {e.Kind} {e.Phase} {e.Strength} {e.Source} {e.Gas} {e.Steps}");
        sim.GasFire.Ignited += f => told.Add($"{sim.Tick} gas {f}");
        sim.GasFire.Exploded += e => told.Add($"{sim.Tick} {e}");
        sim.Fire.Ignited += f => told.Add($"{sim.Tick} lit {f}");
        sim.Fire.BurntOut += f => told.Add($"{sim.Tick} burnt {f}");
        sim.Fire.Extinguished += (f, why) => told.Add($"{sim.Tick} out {f} {why}");
    }

    private static long Act(Simulation sim, int seed)
    {
        var random = new Random(HashCodeOf(seed, (int)sim.Tick));
        var w = sim.World;
        Int3 Any(int height = Height) => new(random.Next(1, SizeX + 1), random.Next(1, height + 1), random.Next(1, SizeZ + 1));
        Agent? Somebody() => sim.Agents.Count == 0 ? null : sim.Agents[random.Next(sim.Agents.Count)];
        Entity? Torch()
        {
            var all = w.Entities.All.Where(e => e.Def.Name == "torch").ToList();
            return all.Count == 0 ? null : all[random.Next(all.Count)];
        }
        long added = 0;
        switch (random.Next(12))
        {
            case 0 or 1 or 2:
                ushort gas = w.Materials.Id(random.Next(2) == 0 ? "vapour" : "fuelgas");
                var at = Any(3);
                for (int i = 0; i < 8; i++) added += w.AddGas(at + new Int3(i & 1, (i >> 1) & 1, i >> 2), gas, random.Next(20, 250));
                break;
            case 3:
                if (sim.Agents.Count < 5) sim.Spawn("p", Any(1));
                else if (random.Next(3) == 0) sim.Despawn(Somebody()!);
                break;
            case 4 or 5:
                if (Somebody() is { } walker) sim.OrderMove(walker, Any(1));
                break;
            case 6:
                if (w.Entities.All.Count() < 8) w.Entities.Spawn("torch", Any(1));
                break;
            case 7:
                if (Torch() is { } torch && Somebody() is { } bearer) w.Entities.GiveTo(bearer, torch);
                break;
            case 8:
                if (Torch() is { } lit) sim.Fire.Ignite(lit);
                break;
            case 9:
                if (Torch() is { } laid) w.Entities.PlaceInCells(laid, Any(1));
                break;
            case 10:
                sim.GasFire.Ignite(Any());
                break;
            default:
                if (Torch() is { } flame) sim.Fire.IgniteWith(flame, Any());
                else if (random.Next(3) == 0) sim.Structure.Explode(Any(), 3, 60);
                break;
        }
        return added;
    }

    private static int HashCodeOf(int seed, int tick) => unchecked(seed * 486187739 + tick * 16777619);

    private static long BurnableFine(World w) =>
        w.TotalGasFine(w.Materials.Id("vapour")) + w.TotalGasFine(w.Materials.Id("fuelgas"));

    private static (byte[] End, List<string> Told, GasFireSim Gas) Play(int seed, bool load)
    {
        var sim = New();
        var w = sim.World;
        for (int y = 0; y <= Height + 1; y++)
        for (int z = 0; z <= SizeZ + 1; z++)
        for (int x = 0; x <= SizeX + 1; x++)
            if (w.IsFullSolid(new(x, y, z)) && (x is 0 or SizeX + 1 || y is 0 or Height + 1 || z is 0 or SizeZ + 1)) sim.Structure.Protect(new(x, y, z));
        var told = new List<string>();
        Log(sim, told);
        _ = sim.Lights;
        var random = new Random(seed);
        long added = 0;
        for (int i = 0; i < 1500; i++)
        {
            if (i % 5 == 0) added += Act(sim, seed);
            sim.Step();
            Assert.Equal(added * World.GasScale, BurnableFine(sim.World) + sim.GasFire.UnitsBurnt * World.GasScale);
            if (!load || random.Next(40) != 0) continue;
            var file = FireScenes.Save(sim.World);
            sim = New();
            Log(sim, told);
            _ = sim.Lights;
            WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
            Assert.Equal(file, FireScenes.Save(sim.World));
        }
        return (FireScenes.Save(sim.World), told, sim.GasFire);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void SavingAndLoadingInBetweenChangesNothing(int seed)
    {
        var (end, told, gas) = Play(seed, load: false);
        var (again, toldAgain, _) = Play(seed, load: true);
        output.WriteLine($"{told.Count} events, {gas.UnitsBurnt} units burnt, " + string.Join(", ",
            told.GroupBy(t => t.Contains("GasExplosion") ? "bang" : t.Split(' ')[2]).Select(g => $"{g.Key} {g.Count()}").Take(20)));
        Assert.Equal(told, toldAgain);
        Assert.Equal(end, again);
        Assert.True(gas.UnitsBurnt > 1000);
        Assert.Contains(told, t => t.Contains("Blast"));
    }
}
