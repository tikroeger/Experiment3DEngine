using Sim;

namespace Sim.Tests;

/// <summary>A small works for the tests of machines, building and belts: goods, a few machines, and a hall to put them in.</summary>
internal static class PlantWorld
{
    public const int Size = 32;

    public static EntityDefTable Defs()
    {
        var defs = EntityDefTable.CreateDefault();
        EntityDef Goods(string name, double weight = 1, int stack = 20) => defs.Add(new EntityDef(name)
        {
            Carriable = true, Weight = weight, Stack = stack, Verbs = new VerbDef[] { new(VerbNames.Take, 0.2, 1) },
        });
        Goods("ore");
        Goods("plate");
        Goods("slag");
        Goods("gear", 2, 10);
        defs.Add(new EntityDef("coal") { Carriable = true, Weight = 1, Stack = 50, Bulk = "coal", BulkUnits = 51, Verbs = new VerbDef[] { new(VerbNames.Take, 0.2, 1) } });
        VerbDef[] verbs = { new(VerbNames.Load, 0.5, 1), new(VerbNames.Unload, 0.5, 1), new(VerbNames.Toggle, 0.2, 1) };
        defs.Add(new EntityDef("press") { Size = new(2, 2, 3), BlocksMovement = true, Verbs = verbs });
        defs.Add(new EntityDef("smelter") { Size = new(2, 1, 1), BlocksMovement = true, Verbs = verbs });
        defs.Add(new EntityDef("engine") { Size = new(3, 2, 2), BlocksMovement = true });
        defs.Add(new EntityDef("box") { BlocksMovement = true, Verbs = verbs });
        defs.Add(new EntityDef("crate") { Carriable = true, Weight = 2, Verbs = verbs.Append(new(VerbNames.Take, 0.2, 1)).ToArray() });
        defs.Add(new EntityDef("hopper") { BlocksMovement = true, Verbs = verbs });
        defs.Add(new EntityDef("chute") { BlocksMovement = true, Verbs = verbs });
        defs.Add(new EntityDef("arm") { BlocksMovement = true });
        defs.Add(new EntityDef("sofa") { Size = new(2, 1, 1), BlocksMovement = true });
        defs.Add(new EntityDef("picture") { FaceMounted = true });
        return defs;
    }

    public static World Hall(int size = Size)
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        w.Materials.Add(new("coal", MaterialKind.Granular, 0.11f, 0.11f, 0.12f, Repose: 170));
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        return w;
    }

    public static Simulation New(World? world = null)
    {
        var sim = new Simulation(world ?? Hall()) { WeatherArea = (0, 0, Size - 1, Size - 1, 6) };
        Define(sim);
        return sim;
    }

    /// <summary>What a game does at every start.</summary>
    public static void Define(Simulation sim)
    {
        var c = sim.Networks.Catalog;
        c.AddMedium(new NetworkMediumDef("steam") { Material = "steam" });
        c.AddKind(new NetworkKindDef("steam pipe", "steam") { VolumePerCell = 10, LeakRate = 10 });
        c.AddKind(new NetworkKindDef("shaft", "rotation"));
        c.AddKind(new NetworkKindDef("wire", "electricity") { Embedded = true });
        c.AddNode(BoilerNode);
        c.AddNode(MotorNode);

        var m = sim.Machines;
        m.Add(new MachineDef("press")
        {
            // Its shaft comes in low at the middle of the west side.
            Connections = new MachineConnection[]
            {
                new("shaft", new(0, 0, 1), NetworkSides.XNeg) { Role = NetworkPortRole.Input },
            },
            Recipes = new Recipe[]
            {
                new("plates") { In = new GoodsAmount[] { new("ore", 2) }, Out = new GoodsYield[] { new("plate", 1), new("slag", 1, Every: 3) }, Drive = new MediumAmount[] { new("rotation", 5) }, Seconds = 1 },
                new("gears") { In = new GoodsAmount[] { new("plate", 3) }, Out = new GoodsYield[] { new("gear", 1) }, Drive = new MediumAmount[] { new("rotation", 5) }, Seconds = 2 },
            },
            HitPoints = 40, RepairPerUnit = 15, RepairCost = new(0.5, 2),
        });
        m.Add(new MachineDef("smelter")
        {
            Recipes = new Recipe[] { new("smelt") { In = new GoodsAmount[] { new("ore", 1), new("coal", 1) }, Out = new GoodsYield[] { new("plate", 1) }, Seconds = 0.5 } },
            HitPoints = 10, FallsApart = true,
        });
        m.Add(new MachineDef("engine")
        {
            Node = new NetworkNodeDef("engine", 10, NetworkPortDef.In("steam", 4), NetworkPortDef.Out("rotation", 3)),
            Connections = new MachineConnection[]
            {
                new("steam pipe", new(0, 0, 0), NetworkSides.ZNeg) { Port = 0 },
                new("shaft", new(2, 0, 1), NetworkSides.XPos) { Port = 1 },
            },
            HitPoints = 100,
        });
        m.Add(new MachineDef("box") { Slots = 4 });
        m.Add(new MachineDef("crate") { Slots = 2 });
        m.Add(new MachineDef("hopper") { Slots = 2, Intake = new BulkPort("coal", new(0, 0, 0), 40), Accepts = new[] { "coal" } });
        m.Add(new MachineDef("chute") { Slots = 2, Outlet = new BulkPort("coal", new(0, 0, -1), 30), Accepts = new[] { "coal" } });
        m.Add(new MachineDef("arm") { Arm = new ArmDef(new(0, 0, 1), new(0, 0, -1)) { Count = 2, Seconds = 0.6 } });
        sim.Belts.AddKind(new BeltDef("belt"));
        sim.Belts.AddKind(new BeltDef("fast belt") { Speed = 250 });
        DefineBuildings(sim.Building);
    }

    /// <summary>What can be built in the works.</summary>
    private static void DefineBuildings(Builder b)
    {
        var press = new BuildDef("press", BuildForm.Stands, "press") { Cost = new GoodsAmount[] { new("plate", 10), new("gear", 1) }, Refund = 50, Units = 3 };
        b.Add(press);
        b.Add(press with { Name = "wired press", NeedsConnection = true });
        b.Add(new BuildDef("sofa", BuildForm.Stands, "sofa"));
        b.Add(new BuildDef("box", BuildForm.Stands, "box"));
        b.Add(new BuildDef("arm", BuildForm.Stands, "arm") { Keeps = new[] { StateKeys.Filter } });
        b.Add(new BuildDef("shaft", BuildForm.Pipe, "shaft"));
        b.Add(new BuildDef("steam pipe", BuildForm.Pipe, "steam pipe"));
        b.Add(new BuildDef("belt", BuildForm.Belt, "belt"));
        b.Add(new BuildDef("belt up", BuildForm.Belt, "belt") { Way = BeltWay.Up });
        b.Add(new BuildDef("splitter", BuildForm.Belt, "belt") { Splits = true });
        b.Add(new BuildDef("block", BuildForm.Block, "brick") { Cost = new GoodsAmount[] { new("ore", 4) } });
        b.Add(new BuildDef("slab", BuildForm.Slab, "brick"));
        b.Add(new BuildDef("wall", BuildForm.Wall, "brick"));
        b.Add(new BuildDef("planks", BuildForm.Floor, "wood"));
        b.Add(new BuildDef("door", BuildForm.InWall, "door"));
        b.Add(new BuildDef("picture", BuildForm.OnWall, "picture"));
    }

    public static readonly NetworkNodeDef BoilerNode = new("steam source", 40, NetworkPortDef.Out("steam", 1));
    public static readonly NetworkNodeDef MotorNode = new("motor", 20, NetworkPortDef.Out("rotation", 1));

    public static EntityDef Good(this Simulation sim, string name) => sim.World.EntityDefs[name];

    public static void Steps(this Simulation sim, int worldSteps)
    {
        for (int i = 0; i < worldSteps * Simulation.MaterialInterval; i++) sim.Step();
    }

    public static byte[] Bytes(Simulation sim)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(sim.World, ms);
        return ms.ToArray();
    }

    /// <summary>Two worlds are the same to the last byte; otherwise says which block of the file is not.</summary>
    public static void Same(Simulation a, Simulation b)
    {
        if (Bytes(a).AsSpan().SequenceEqual(Bytes(b))) return;
        var other = b.World.CollectState().ToDictionary(x => x.Key, x => x.Bytes);
        foreach (var block in a.World.CollectState())
        {
            Assert.True(other.ContainsKey(block.Key), $"block '{block.Key}' is missing");
            int at = block.Bytes.AsSpan().CommonPrefixLength(other[block.Key]);
            Assert.True(at == block.Bytes.Length && at == other[block.Key].Length,
                $"block '{block.Key}' differs from byte {at} on ({block.Bytes.Length} and {other[block.Key].Length}):\n{string.Join("\n", a.Machines.All)}\n---\n{string.Join("\n", b.Machines.All)}");
        }
        Assert.Equal(Bytes(a), Bytes(b));
    }

    /// <summary>Another run of the same game, continued from a file.</summary>
    public static Simulation Load(byte[] file)
    {
        var sim = New();
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        return sim;
    }

    /// <summary>All there is of a kind of goods, wherever it is.</summary>
    public static long All(Simulation sim, string good)
    {
        long sum = sim.Machines.Held(sim.Good(good)) + (sim.BeltsIfAny?.Held(sim.Good(good)) ?? 0);
        foreach (var e in sim.Entities.All)
            if (e.Def.Name == good) sum += sim.Entities.CountOf(e);
        return sum;
    }
}
