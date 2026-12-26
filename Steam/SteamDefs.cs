using Sim;

namespace Steam;

/// <summary>
/// What there is in the steam game: the machines of the engine's kit as they are, those of the game's own that are weaker, the places where power leaves
/// the works, and goods. One hour of the day is half a minute; 1 unit of coal is 2.5 kg, 8 units of steam 1 kg, 1 unit of rotation a step 3 kW.
/// </summary>
public static class SteamDefs
{
    /// <summary>What everything is paid in. No thing of that name exists: it is only counted (<see cref="Purse"/>).</summary>
    public const string Crowns = "crowns";
    /// <summary>Of the simulation's units of coal in a scuttle: 25 kg.</summary>
    public const int Scuttle = 10;
    /// <summary>The most any customer can want in a step. One number for all, and one by which a thousand can be divided: an opening of so many thousandths is then a whole number of units, and an order of another size moves nobody's rounding.</summary>
    public const int LargestDraw = 40;

    public const string SmallEngine = "small_engine", NewEngine = "slide_engine", TownMain = "town_main", SteamPump = "steam_pump", OldValve = "old_safety_valve", Heater = "exhaust_heater", CoalStore = "coal_store", Cock = "filling_cock";
    /// <summary>The most an engine drinks in a step, in units of steam; the old one makes as much power of it, the new one five of three.</summary>
    public const int OldDrinks = 14, NewDrinks = 18, TallDrinks = 24;
    /// <summary>What the heater wins for the water out of each unit of exhaust: about a fifth more steam, from an engine that is busy.</summary>
    public const int HeaterGives = 10;
    private const string Exhaust = "exhaust";

    /// <summary>The bearing that runs dry is the outer one, beyond the wheel at the far end: it is oiled from before or behind that, not from among the pipes at the other end.</summary>
    private static WorkPlace[] AtTheWheel(int end) => [new(LargeMachines.Bearing, new(end, 0, 0)) { From = [new(end, 0, -1), new(end, 0, 1)] }];

    public static EntityDefTable Entities()
    {
        var defs = EntityDefTable.CreateDefault();
        VerbDef[] take = { new(VerbNames.Take, 0.2, 1) }, box = { new(VerbNames.Load, 0.5, 1), new(VerbNames.Unload, 0.5, 1) };
        defs.Add(new EntityDef("coal") { Carriable = true, Weight = 1, Stack = 20, Bulk = "coal", BulkUnits = Scuttle, Verbs = take });
        defs.Add(new EntityDef("ash") { Carriable = true, Weight = 1, Stack = 20, Bulk = "ash", BulkUnits = Scuttle, Verbs = take });
        defs.Add(new EntityDef("box") { BlocksMovement = true, Verbs = box });
        defs.Add(new EntityDef(SmallEngine) { Size = new(2, 1, 1), WorkPlaces = AtTheWheel(1), BlocksMovement = true, Verbs = new VerbDef[] { new(PlantHands.OpenMore, 1, 1), new(PlantHands.OpenLess, 1, 1) } });
        defs.Add(new EntityDef(NewEngine) { Size = new(3, 2, 1), WorkPlaces = AtTheWheel(2), BlocksMovement = true, Verbs = new VerbDef[] { new(PlantHands.OpenMore, 1, 1), new(PlantHands.OpenLess, 1, 1) } });
        defs.Add(new EntityDef(CoalStore) { Size = new(5, 2, 2), BlocksMovement = true });
        defs.Add(new EntityDef(TownMain) { BlocksMovement = true });
        defs.Add(new EntityDef(SteamPump) { Verbs = new VerbDef[] { new(PlantHands.OpenMore, 1, 1), new(PlantHands.OpenLess, 1, 1) } });
        defs.Add(new EntityDef(Cock) { Verbs = new VerbDef[] { new(PlantHands.OpenMore, 1, 1), new(PlantHands.OpenLess, 1, 1) } });
        defs.Add(new EntityDef(OldValve));
        defs.Add(new EntityDef(Heater));
        // What is sold leaves the works through a wall; nobody sees what it is used for.
        defs.Add(new EntityDef("power_shaft") { Size = new(1, 2, 1), BlocksMovement = true });
        return defs;
    }

    /// <summary>At every start, before the first step and before a load.</summary>
    /// <param name="level">For what its customers want.</param>
    /// <param name="price">What a thing costs, or null if it is not in the catalogue.</param>
    public static void AddTo(Simulation sim, SteamLevel level, Func<string, int?> price)
    {
        // An old boiler: seven bar and not twelve, and a valve that has long lost count and wheezes at four.
        sim.Networks.Catalog.AddSubstance(SubstanceDef.Water);
        sim.Networks.Catalog.AddKind(PlantKit.Boiler with { Stands = 700 });
        // A new valve opens at four and a half: for a boiler of seven the one of the kit would come too late.
        sim.Networks.Catalog.AddNode(PlantKit.SafetyValve(opensAt: 450, shutsAt: 390));
        PlantKit.AddTo(sim.Networks.Catalog);
        sim.Machines.Add(PlantMachines.Around(PlantKit.SafetyValve(OldValve, 400, 330), OldValve, new(1, 1, 1), onTop: true) with { HitPoints = 100 });
        // Its steam comes out of the boiler it feeds. At its fastest it gives more than one fire can boil, but not so much cold water that it kills its own steam. It beats as fast as there is pressure for, and as it is opened.
        sim.Machines.Add(PlantMachines.Around(new NetworkNodeDef(SteamPump, 1,
            NetworkPortDef.In(PlantKit.Water, 2) with { Offset = new(-1, 0, 0) },
            NetworkPortDef.Out(PlantKit.Water, 2) with { Offset = new(1, 0, 0), UpTo = 600 },
            NetworkPortDef.In(PlantKit.Steam, 1) with { Offset = new(1, 0, 0), From = 5, Full = 40 }) { Rises = 20, Falls = 20 }, SteamPump, new(1, 1, 1)) with { HitPoints = 100, Opening = 400 });
        sim.Machines.Add(PlantMachines.Around(PlantKit.Valve(Cock, PlantKit.Water, 12, oneWay: true), Cock, new(1, 1, 1)) with { Opening = 0 });
        // Sits where the small engine puffs and warms the water in its own piece of pipe. What the engine under it gives it, the game says (SteamGame.WarmFeed):
        // no pipe carries it, and an engine that nobody listens to must not stop for that.
        sim.Networks.Catalog.AddMedium(new(Exhaust));
        sim.Machines.Add(PlantMachines.Around(new NetworkNodeDef(Heater, OldDrinks + NewDrinks,
            NetworkPortDef.In(Exhaust, 1) with { Offset = new(0, -1, 0), Capacity = 2 * (OldDrinks + NewDrinks) }, NetworkPortDef.Out(PlantKit.Heat, HeaterGives) with { UpTo = 95 }), Heater, new(1, 1, 1)) with
        {
            Connections = [new(PlantKit.WaterPipe.Name, default, NetworkSides.All) { Port = 1 }], HitPoints = 100,
        });
        sim.Machines.Add(new MachineDef("box") { Slots = 40 });
        sim.Machines.Add(new MachineDef(CoalStore) { HitPoints = 100 });
        // The old engine makes one of power out of one of steam, and one fire boils nine: so two customers are easy and three are too much, not even on a day that begins with a full boiler.
        sim.Machines.Add(Engine(SmallEngine, new(2, 1, 1), OldDrinks, 1, 1, wheel: 1600));
        // The slide engine of the kit is for boilers five times as large; this is a small one of the same build, with its shaft at the side.
        sim.Machines.Add(Engine(NewEngine, new(3, 2, 1), NewDrinks / 3, 3, 5, wheel: 2000));
        // Water from the street, at two bar: it fills no boiler that is under steam.
        sim.Machines.Add(PlantMachines.Around(new NetworkNodeDef(TownMain, 40, NetworkPortDef.Out(PlantKit.Water, 1) with { UpTo = 200 }), TownMain, new(1, 1, 1)));
        foreach (var kind in level.Customers.GroupBy(c => c.Type))
        {
            // One of a type is as another; how much of it a customer uses is its opening.
            int from = kind.First().From, most = LargestDraw;
            if (kind.Any(c => c.Wants + level.Rushes.Where(r => r.Customer == c.Name).Select(r => r.Extra).DefaultIfEmpty(0).Max() > most)) throw new InvalidDataException($"No customer can want more than {most} units");
            if (kind.Any(c => c.From != from || c.Sold != "power")) throw new InvalidDataException($"The customers with a '{kind.Key}' should all want power, and the same speed");
            sim.Machines.Add(new MachineDef(kind.Key) { Node = new NetworkNodeDef(kind.Key, most, NetworkPortDef.In(PlantKit.Rotation, 1) with { Offset = new(-1, 0, 0), From = from, Full = from * 4 / 3 }), Opening = 0 });
        }
        PlantMachines.AddTo(sim, build: d => price(d.Name) is { } cost ? d with { Cost = [new(Crowns, cost)], Refund = level.Refund } : null);
        if (price(NewEngine) is { } engine) sim.Building.Add(new BuildDef(NewEngine, BuildForm.Stands, NewEngine) { Cost = [new(Crowns, engine)], Refund = level.Refund, Keeps = [InstrumentKeys.Name] });
        if (price(Heater) is { } heater) sim.Building.Add(new BuildDef(Heater, BuildForm.Stands, Heater) { Cost = [new(Crowns, heater)], Refund = level.Refund, Floats = true, Keeps = [InstrumentKeys.Name] });
        if (price(LargeMachines.Upright) is { } upright) LargeMachines.AddUprightTo(sim, d => d with { Cost = [new(Crowns, upright)], Refund = level.Refund }); // only where it is sold: every save names all types there are
        if (price(CoalStore) is { } store) sim.Building.Add(new BuildDef(CoalStore, BuildForm.Stands, CoalStore) { Cost = [new(Crowns, store)], Refund = level.Refund });
        PlantHands.AddTo(sim);
    }

    /// <summary>An engine that puffs into the open: a stroke of steam at -X, turning at +X, the exhaust straight up. It wants half a bar at least and is at its best from two on.</summary>
    private static MachineDef Engine(string name, Int3 size, int strokes, int drinks, int gives, int wheel) => PlantMachines.Around(new NetworkNodeDef(name, strokes,
        NetworkPortDef.In(PlantKit.Steam, drinks) with { Offset = new(-1, 0, 0), From = 50, Full = 180 },
        NetworkPortDef.Out(PlantKit.Rotation, gives) with { Offset = new(1, 0, 0), UpTo = 300, Flywheel = wheel },
        NetworkPortDef.Outlet(PlantKit.Steam, drinks) with { Offset = new(0, 1, 0) }) { UsesHeat = 2 * gives, Rises = 50, Falls = 100 }, name, size) with { HitPoints = 100 };

    /// <summary>
    /// What goes wrong in the yard, and how fast. A joint is strained when steam rushes into a cold pipe: then it can be heard after some five hours of the day and seen some
    /// four later, and costs a little more steam all the time. A bearing can be heard once in a good day of work, half a day later it smokes, and in the end it seizes.
    /// </summary>
    public static void Faults(Simulation sim)
    {
        sim.Machines.Faults.Add(PlantFaults.LeakingJoint with
        {
            On = ["steam_valve"], MendBelow = 60, MendCost = new(5, 2), MendPerUnit = 60, // some 20 s when it is first heard: longer than the wheels run on by themselves, so that a quiet hour matters
            Causes =
            [
                FaultCause.ColdStart(port: 1, at: 300, minutes: 0.6) with { UpTo = 100 },
                FaultCause.Reading(NetworkQuantity.Pressure, port: 1, at: 50, full: 150, minutes: 25) with { From = 50 },
                FaultCause.Reading(NetworkQuantity.Pressure, port: 1, at: 50, full: 150, minutes: 12) with { From = 200 },
            ],
        });
        sim.Machines.Faults.Add(PlantFaults.DryBearing with { On = sim.Machines.DefOf(LargeMachines.Upright) == null ? [SmallEngine, NewEngine] : [SmallEngine, NewEngine, LargeMachines.Upright], Slows = 60, Drags = 1, Causes = [FaultCause.Running(20), FaultCause.Running(10) with { From = 200 }] });
    }

    /// <summary>A name for people: "steam_valve" is a steam valve.</summary>
    public static string Title(string name) => name switch { "wrapped_steam_pipe" => "wrapped pipe", "pump" => "shaft pump", SmallEngine => "old engine", CoalStore => "coal store", NewEngine => "new engine", LargeMachines.Upright => "tall engine", _ => name.Replace('_', ' ') };
}
