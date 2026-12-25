using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Sim;

/// <summary>
/// The yard of <c>hoists.tscn</c>, without anything of Godot: a quay of six metres, two baskets over a wheel that go by the weight of who stands in them,
/// and two coal hoists on one shaft, alike but for the counterweight of the second.
/// </summary>
public sealed class HoistsSite
{
    /// <summary>The level one stands on up there.</summary>
    public const int Top = 6;
    public const string Pair = "baskets", Plain = "plain", Balanced = "balanced", Engine = "yard_engine";
    public const string Lever = "brake lever", Tub = "coal tub";
    /// <summary>Nobody has to know more of the engine than that it turns the shaft: 36 kW at 300 turns a minute.</summary>
    private static readonly NetworkNodeDef EngineDef = new(Engine, 12, NetworkPortDef.Out(PlantKit.Rotation, 1) with { UpTo = 300 });

    public Simulation Sim { get; }
    public World World => Sim.World;
    public Hoist Baskets => Sim.Hoists.Find(Pair)!;
    public Hoist Coal(bool balanced) => Sim.Hoists.Find(balanced ? Balanced : Plain)!;
    public NetworkNode Motor => Sim.Networks.FindNode(Engine)!;
    /// <summary>What the winch of a coal hoist has taken off the shaft since the beginning, in kJ.</summary>
    public long Used(bool balanced) => Sim.Networks.FindNode(Coal(balanced).Spec.Node!)!.TotalCycles * 300 / 1000;

    private HoistsSite(World world)
    {
        Sim = new Simulation(world);
        PlantKit.AddHoistsTo(Sim.Networks.Catalog);
        Sim.Networks.Catalog.AddNode(EngineDef);
    }

    private static World Empty(Action<MaterialTable>? materials)
    {
        var table = MaterialTable.CreateDefault();
        materials?.Invoke(table);
        var defs = EntityDefTable.CreateDefault();
        defs.Add(new EntityDef(Lever) { FaceMounted = true, Verbs = new VerbDef[] { new(HoistSim.BrakeVerb, 0.2, 1) } });
        defs.Add(new EntityDef(Tub) { BlocksMovement = true, Weight = 2000 });
        return new World(table, defs);
    }

    /// <param name="materials">Adds materials of a game to those there are.</param>
    /// <param name="ground">What the yard is paved with; <paramref name="wall"/> what the quay is built of and <paramref name="deck"/> what one stands on in the baskets.</param>
    public static HoistsSite New(Action<MaterialTable>? materials = null, string ground = "stone", string wall = "brick", string deck = "wood")
    {
        var w = Empty(materials);
        ushort stone = w.Materials.Id(ground), brick = w.Materials.Id(wall), wood = w.Materials.Id(deck);
        w.SetSolidBox(new(0, 0, 0), new(17, 0, 21), stone);
        w.SetSolidBox(new(8, 1, 0), new(17, Top - 1, 21), brick);
        w.SetSolidBox(new(10, Top, 5), new(10, Top + 1, 5), wood); // the post with the lever
        var site = new HoistsSite(w);
        var sim = site.Sim;
        Basket("left basket", 2, up: true);
        Basket("right basket", 6, up: false);
        Basket("plain cage", 11, up: false);
        Basket("balanced cage", 15, up: false);

        sim.Hoists.Add(new HoistSpec(Pair, "left basket") { Other = "right basket", Weight = 40_000, Counterweight = 40_000, SpeedPerKg = 12, Braked = true });
        sim.Hoists.Add(new HoistSpec(Plain, "plain cage") { Weight = 200_000, Node = "plain winch" });
        // The cage and half of the load.
        sim.Hoists.Add(new HoistSpec(Balanced, "balanced cage") { Weight = 200_000, Counterweight = 1_200_000, Node = "balanced winch" });

        var nets = sim.Networks;
        for (int z = 11; z <= 19; z++) nets.AddSegment(new(12, Top, z), nets.Catalog.KindId(PlantKit.Shaft.Name), NetworkSides.ZNeg | NetworkSides.ZPos);
        nets.AddNode(EngineDef, new(12, Top, 19)).Name = Engine;
        nets.AddNode(PlantKit.HoistMachines[0], new(12, Top, 12)).Name = "plain winch";
        nets.AddNode(PlantKit.HoistMachines[0], new(12, Top, 16)).Name = "balanced winch";

        foreach (int z in new[] { 11, 15 }) Need(w.Entities.Spawn(Tub, new(7, 1, z)));
        Need(w.Entities.SpawnOnFace(Lever, new(10, Top, 5), Axis.X, FaceSide.Negative)).Set("hoist", Pair);

        sim.Spawn("Ada", new(9, Top, 2));
        sim.Spawn("Ben", new(9, Top, 3));
        sim.Spawn("Cleo", new(4, 1, 7));
        return site;

        void Basket(string name, int z, bool up) => Need(sim.Movers.Add(new MoverSpec(name, MoverBody.Platform(2, 2, wood), new MoverPoint[] { new(new(6, 1, z), "down"), new(new(6, Top, z), "up") })
            { Start = up ? 1 : 0, Speed = 1000, Acceleration = 1500 }));
    }

    private static T Need<T>(T? thing) where T : class => thing ?? throw new InvalidOperationException("no room in the yard");

    public void Save(Stream to) => WorldSerializer.Save(World, to);

    /// <summary>Throws <see cref="InvalidDataException"/> if the file is damaged or from elsewhere.</summary>
    public static HoistsSite Load(Stream from, Action<MaterialTable>? materials = null)
    {
        var site = new HoistsSite(Empty(materials));
        WorldSerializer.LoadInto(site.World, from);
        if (site.Sim.Hoists.Count != 3 || site.Sim.Agents.Count != 3 || site.Sim.Networks.FindNode(Engine) == null) throw new InvalidDataException("not a save of this yard");
        return site;
    }

    /// <summary>Sends both coal cages to the other end: up, unless both are up.</summary>
    public bool SendCoal()
    {
        var both = new[] { Coal(false), Coal(true) };
        string to = both.All(h => h.Mover.CurrentStop == "up") ? "down" : "up";
        bool any = false;
        foreach (var h in both) any |= Sim.Movers.GoTo(h.Mover, to);
        return any;
    }

    public bool TurnBrake() => Baskets.Braked ? Sim.Hoists.Release(Baskets) : Sim.Hoists.Brake(Baskets);
}
