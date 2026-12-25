using Sim;

namespace Sim.Tests;

/// <summary>A gallery five cells up, with places for two movers in front of its edge, and a shaft that something turns.</summary>
internal static class HoistTestWorld
{
    public const int Top = 6;
    public const string Hoists = HoistSim.StateKey;

    public static Simulation Gallery()
    {
        var w = MoverTestWorld.Floor();
        w.SetSolidBox(new(8, Top - 1, 0), new(20, Top - 1, 20), w.Materials.Id("stone"));
        return Known(new Simulation(w));
    }

    /// <summary>With the definitions a game would add at every start.</summary>
    public static Simulation Known(Simulation sim)
    {
        var defs = sim.World.EntityDefs;
        if (!defs.TryGet("brake lever", out _)) defs.Add(new EntityDef("brake lever") { Verbs = new VerbDef[] { new(HoistSim.BrakeVerb, 0.2, 1) } });
        if (!defs.TryGet("iron", out _)) defs.Add(new EntityDef("iron") { Carriable = true, Weight = 100, Stack = 20 });
        var catalog = sim.Networks.Catalog;
        PlantKit.AddHoistsTo(catalog);
        foreach (var node in new[] { Motor, Weak(1), Weak(4) })
            if (!catalog.TryNode(node.Name, out _)) catalog.AddNode(node);
        return sim;
    }

    /// <summary>A fresh program with the same definitions that loads the file, without ever naming hoists.</summary>
    public static Simulation LoadKnown(byte[] file)
    {
        var sim = Known(new Simulation(MoverTestWorld.Floor(1)));
        WorldSerializer.LoadInto(sim.World, new MemoryStream(file));
        return sim;
    }

    /// <summary>Turns a shaft at 300 with at most 20 units a step, 60 kW.</summary>
    public static readonly NetworkNodeDef Motor = new("motor", 20, NetworkPortDef.Out(PlantKit.Rotation, 1) with { UpTo = 300 });

    private static NetworkNodeDef Weak(int strength) => PlantKit.Winch($"winch of {strength}", maxCycles: strength);

    public static Mover Basket(Simulation sim, string name, int z, bool up, Func<MoverSpec, MoverSpec>? with = null)
    {
        var spec = new MoverSpec(name, MoverBody.Platform(2, 2, sim.World.Materials.Id("wood")), new MoverPoint[] { new(new(6, 1, z), "down"), new(new(6, Top, z), "up") })
        {
            Start = up ? 1 : 0, Speed = 1000,
        };
        return sim.Movers.Add(with == null ? spec : with(spec)) ?? throw new InvalidOperationException("no room");
    }

    /// <summary>The first basket is up, the second down.</summary>
    public static (Simulation Sim, Hoist Hoist) Pair(Func<HoistSpec, HoistSpec>? with = null, Func<MoverSpec, MoverSpec>? movers = null)
    {
        var sim = Gallery();
        Basket(sim, "left", 5, up: true, movers);
        Basket(sim, "right", 9, up: false, movers);
        var spec = new HoistSpec("pair", "left") { Other = "right", Weight = 20_000, Counterweight = 20_000 };
        return (sim, sim.Hoists.Add(with == null ? spec : with(spec)));
    }

    /// <summary>One cage of 200 kg at the bottom, on a shaft of eight cells with a motor.</summary>
    public static (Simulation Sim, Hoist Hoist, NetworkNode Motor, NetworkNode Winch) Driven(long counterweight = 0, int strength = 8, bool turning = true)
    {
        var sim = Gallery();
        Basket(sim, "cage", 5, up: false);
        var hoist = sim.Hoists.Add(new HoistSpec("coal", "cage") { Weight = 200_000, Counterweight = counterweight, Node = "coal winch" });
        var (motor, winch) = Shaft(sim, "coal winch", strength);
        motor.Enabled = turning;
        MoverTestWorld.Run(sim, 120);
        return (sim, hoist, motor, winch);
    }

    public static (NetworkNode Motor, NetworkNode Winch) Shaft(Simulation sim, string name, int strength = 8, int z = 15)
    {
        var nets = sim.Networks;
        for (int x = 2; x < 10; x++) nets.AddSegment(new(x, 1, z), nets.Catalog.KindId(PlantKit.Shaft.Name), NetworkSides.XNeg | NetworkSides.XPos);
        var motor = nets.AddNode(HoistTestWorld.Motor, new(2, 1, z));
        Assert.True(nets.Catalog.TryNode(strength == 8 ? "winch" : $"winch of {strength}", out var def));
        var winch = nets.AddNode(def!, new(9, 1, z));
        winch.Name = name;
        motor.Name = "motor";
        return (motor, winch);
    }

    public static Entity Put(Simulation sim, string type, Int3 cell, int count = 1)
    {
        var def = sim.World.EntityDefs[type];
        return (count == 1 ? sim.World.Entities.Spawn(type, cell) : sim.World.Entities.SpawnStack(def, cell, count)) ?? throw new InvalidOperationException($"no room for {type}");
    }

    /// <summary>Both are equally far along, whatever happens.</summary>
    public static void InStep(Hoist h)
    {
        if (h.Other is { } other) Assert.Equal((Top - 1) * Mover.UnitsPerCell, Hoist.Height(h.Mover) + Hoist.Height(other));
    }
}
