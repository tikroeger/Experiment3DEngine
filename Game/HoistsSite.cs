using System;
using System.IO;
using System.Linq;
using Sim;
using Sim.Levels;

/// <summary>
/// The yard of <c>hoists.tscn</c>, without anything of Godot: a quay of six metres, two baskets over a wheel that go by the weight of who stands in them,
/// and two coal hoists on one shaft, alike but for the counterweight of the second. What stands where is in Levels/hoists.level.
/// </summary>
public sealed class HoistsSite
{
    public const string LevelName = "hoists.level";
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

    private static MaterialTable Materials(Action<MaterialTable>? more)
    {
        var table = MaterialTable.CreateDefault();
        more?.Invoke(table);
        return table;
    }

    private static EntityDefTable Defs()
    {
        var defs = EntityDefTable.CreateDefault();
        defs.Add(new EntityDef(Lever) { FaceMounted = true, Verbs = new VerbDef[] { new(HoistSim.BrakeVerb, 0.2, 1) } });
        defs.Add(new EntityDef(Tub) { BlocksMovement = true, Weight = 2000 });
        return defs;
    }

    /// <summary>Everybody and everything where the level has them.</summary>
    /// <param name="levelText">The text of the level file, <see cref="LevelName"/>.</param>
    /// <param name="materials">Adds materials of a game to those there are.</param>
    /// <param name="ground">What the yard is paved with; <paramref name="wall"/> what the quay is built of and <paramref name="deck"/> what one stands on in the baskets.</param>
    public static HoistsSite New(string levelText, Action<MaterialTable>? materials = null, string ground = "stone", string wall = "brick", string deck = "wood")
    {
        // The file says stone, brick and wood; in another look the same yard is built of something else.
        string text = levelText.Replace("solid stone", "solid " + ground).Replace("solid brick", "solid " + wall).Replace("solid wood", "solid " + deck).Replace("of=wood", "of=" + deck);
        var level = LevelReader.Read(text, new LevelReadOptions { SourceName = LevelName, Materials = Materials(materials), NewWorld = table => new World(table, Defs()) });
        var site = new HoistsSite(level.World);
        var sim = site.Sim;
        if (LevelPlant.Spawn(sim, level, others: LevelMovers.Register(LevelNetworks.Register(new(), sim), sim)) is { Count: > 0 } left)
            throw new InvalidDataException($"{LevelName}: nobody knows what a {left[0].Type} is");
        foreach (string name in new[] { "Ada", "Ben", "Cleo" }) sim.Spawn(name, level.Markers[name].Cell);
        return site;
    }

    public void Save(Stream to) => WorldSerializer.Save(World, to);

    /// <summary>Throws <see cref="InvalidDataException"/> if the file is damaged or from elsewhere.</summary>
    public static HoistsSite Load(Stream from, Action<MaterialTable>? materials = null)
    {
        var site = new HoistsSite(new World(Materials(materials), Defs()));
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
