using Sim;

namespace Sim.Tests;

/// <summary>Shared scenery for the tests of movers and falling.</summary>
internal static class MoverTestWorld
{
    /// <summary>A stone floor at y = 0 to walk on at y = 1, with the entity types of <see cref="EntityTestWorld"/> and a crate.</summary>
    public static World Floor(int size = 24) => Floor(size, MaterialTable.CreateDefault());

    /// <summary>The same with materials that burn and freeze.</summary>
    public static World FloorOfFireAndIce(int size = 1) => Floor(size, MaterialTables.Freezing(MaterialTables.CreateFlammable()));

    private static World Floor(int size, MaterialTable materials)
    {
        var defs = EntityTestWorld.Defs();
        defs.Add(new EntityDef("crate") { BlocksMovement = true });
        defs.Add(new EntityDef("lever") { FaceMounted = true, Verbs = new VerbDef[] { new(MoverSim.CallVerb, 0.2, 1) } });
        var w = new World(materials, defs);
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        return w;
    }

    public static Simulation Sim(World w) => new(w);

    /// <summary>
    /// An upper floor (feet at y = <paramref name="top"/>) for x from 8 on, with the platform of a
    /// lift, 2 by 2, in front of its edge at x 6..7, z 5..6.
    /// </summary>
    public static (Simulation Sim, Mover Lift) Lift(int top = 6, Func<MoverSpec, MoverSpec>? with = null)
    {
        var w = Floor();
        ushort stone = w.Materials.Id("stone");
        w.SetSolidBox(new(8, top - 1, 0), new(20, top - 1, 20), stone);
        var sim = new Simulation(w);
        return (sim, AddLift(sim, top, with));
    }

    public static Mover AddLift(Simulation sim, int top, Func<MoverSpec, MoverSpec>? with = null)
    {
        var spec = new MoverSpec("lift", MoverBody.Platform(2, 2, sim.World.Materials.Id("wood")),
            new MoverPoint[] { new(new(6, 1, 5), "down"), new(new(6, top, 5), "up") });
        return sim.Movers.Add(with == null ? spec : with(spec)) ?? throw new InvalidOperationException("no room");
    }

    public static byte[] Save(Simulation sim)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(sim.World, ms);
        return ms.ToArray();
    }

    /// <summary>A fresh program that loads the file, without ever naming movers.</summary>
    public static Simulation Load(byte[] file, Func<World>? empty = null)
    {
        var sim = new Simulation((empty ?? (() => Floor(1)))());
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        return sim;
    }

    public static int TotalFill(World w)
    {
        int sum = 0;
        for (int y = -20; y < 32; y++)
        for (int z = -8; z < 40; z++)
        for (int x = -8; x < 48; x++)
            sum += w.GetFill(new(x, y, z)).Amt;
        return sum;
    }

    public static int TotalFill(Simulation sim) => TotalFill(sim.World) + sim.Movers.All.Sum(m => m.CarriedFill.Sum(f => f.Amount));

    /// <summary>Runs until something is so, and says after how many ticks.</summary>
    public static int Until(Simulation sim, Func<bool> done, int max = 6000)
    {
        for (int i = 0; i < max; i++)
        {
            if (done()) return i;
            sim.Step();
        }
        throw new Xunit.Sdk.XunitException($"Not so after {max} ticks");
    }

    public static void Run(Simulation sim, int ticks) { for (int i = 0; i < ticks; i++) sim.Step(); }
}
