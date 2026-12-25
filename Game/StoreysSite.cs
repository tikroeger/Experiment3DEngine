using System;
using System.IO;
using System.Linq;
using Sim;
using Sim.Levels;

/// <summary>
/// The fixture for floors, walkways, large machines and tight places (Levels/storeys.level): what the level's names mean, and four people. Not a game; the tests use it, and
/// storeys.tscn shows it. Nothing here draws anything.
/// </summary>
public sealed class StoreysSite
{
    public const string LevelName = "storeys.level";

    public Level Level { get; }
    public Simulation Sim { get; }
    public World World => Sim.World;
    public Agent Fitter { get; }
    public Agent Stoker { get; }
    /// <summary>In the ship. The oiler crawls, the mate does not.</summary>
    public Agent Oiler { get; }
    public Agent Mate { get; }

    /// <param name="levelText">The text of the level file.</param>
    public StoreysSite(string levelText)
    {
        Level = LevelReader.Read(levelText, new LevelReadOptions { SourceName = LevelName, Materials = MaterialTables.CreateFlammable(), NewWorld = m => new World(m, Defs()) });
        Sim = new Simulation(Level.World);
        PlantMachines.AddTo(Sim);
        LargeMachines.AddTo(Sim);
        PlantFaults.AddTo(Sim);
        Sim.Machines.Add(new MachineDef("box") { Slots = 6 });
        // What is left of the steam goes into the open at the top of its pipe, and the water with it.
        var head = new NetworkNodeDef("exhaust_head", 0, NetworkPortDef.Through(PlantKit.Steam), NetworkPortDef.Vent(PlantKit.Steam, Int3.Up)) { Link = new(200) };
        Sim.Networks.Catalog.AddNode(head);
        Sim.Machines.Add(new MachineDef("exhaust_head") { Node = head });
        // Water for the large boiler comes from the town, so that the hall runs by itself.
        var mains = new NetworkNodeDef("town_water", 4, NetworkPortDef.Out(PlantKit.Water, 25) with { UpTo = 600, Kind = PlantKit.Boiler.Name });
        Sim.Networks.Catalog.AddNode(mains);
        if (LevelPlant.Spawn(Sim, Level) is { Count: > 0 } left) throw new InvalidDataException($"{LevelName}: nobody knows what a {left[0].Type} is");

        (Fitter, Stoker, Oiler, Mate) = (Person("fitter"), Person("stoker"), Person("oiler"), Person("mate"));
        Oiler.Crawl = ClimbRules.Crawling;
        Sim.Networks.Put(Find("boiler").Cell + new Int3(1, 8, 1), Sim.Networks.Catalog.KindId("boiler"), PlantKit.Water, 3600, 90);
        Sim.Networks.AddNode(mains, Find("boiler").Cell + new Int3(2, 8, 2));
        // A small fire and a little steam: enough to turn the wheel.
        Sim.Networks.LoadPendingState();
        Sim.Machines.Of(Find("boiler"))!.Node!.Opening = 300;
        Sim.Machines.Of(Find("main"))!.Node!.Opening = 300;
        Sim.Networks.Put(Find("ship_boiler").Cell, Sim.Networks.Catalog.KindId("boiler"), PlantKit.Water, 1000, 20);
        Sim.Crew.Enlist(Stoker);
        Sim.Crew.Add(World.EntityDefs["coal"], 20, Find("coal"), Find("boiler"), keep: true);
    }

    public Entity Find(string name) => World.Entities.All.First(e => e.Get(InstrumentKeys.Name).AsText == name);

    private Agent Person(string name) => Sim.Spawn(name, Level.Markers[name].Cell);

    private static EntityDefTable Defs()
    {
        var defs = EntityDefTable.CreateDefault();
        VerbDef[] take = { new(VerbNames.Take, 0.2, 1) }, box = { new(VerbNames.Load, 0.5, 1), new(VerbNames.Unload, 0.5, 1) };
        foreach (string good in new[] { "coal", "ash" }) defs.Add(new EntityDef(good) { Carriable = true, Weight = 1, Stack = 50, Bulk = good, BulkUnits = 51, Verbs = take });
        defs.Add(new EntityDef("iron") { Carriable = true, Weight = 1, Stack = 100, Verbs = take });
        defs.Add(new EntityDef("box") { BlocksMovement = true, Verbs = box });
        defs.Add(new EntityDef("exhaust_head"));
        defs.Add(new EntityDef("ladder") { Climb = ClimbRules.Ladder });
        defs.Add(new EntityDef("steep_stairs") { Climb = ClimbRules.SteepStairs });
        defs.Add(new EntityDef("railing") { FaceMounted = true, BlocksMovement = true, ReachOver = true });
        return defs;
    }
}
