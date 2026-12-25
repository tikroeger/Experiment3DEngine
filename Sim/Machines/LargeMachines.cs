namespace Sim;

/// <summary>
/// Machines so large that they go from storey to storey, as examples of <see cref="EntityDef.Shape"/> and <see cref="EntityDef.WorkPlaces"/>. They are not part of
/// <see cref="PlantMachines.AddTo"/>, since every save names all types there are; a game that wants them says so after it (<see cref="AddTo"/>), and before
/// <see cref="PlantFaults.AddTo"/>, so that the bearing can run dry. All reckon with storeys of 4 m. The upright engine is asked for by itself (<see cref="AddUprightTo"/>), for the same reason.
/// </summary>
public static class LargeMachines
{
    public const string Engine = "flywheel_engine", Boiler = "tall_boiler", Upright = "upright_engine";
    /// <summary>The work places of all of them. "bearing" is the one <see cref="PlantFaults.DryBearing"/> is oiled at.</summary>
    public const string Bearing = "bearing", Cylinder = "cylinder", Throttle = "throttle", FireDoor = "fire door", Drum = "drum";

    /// <summary>
    /// An upright engine with a flywheel of 6 m, which stands beside it in a slot one cell wide: at the bottom in a pit one cell deep, at the top one cell through the floor above. Its bed,
    /// one up from its lowest corner, stands on the floor. The bearing is 2 m above that floor and wants a platform; the top of the cylinder is reached from the storey above.
    /// Steam comes from the left at the cylinder, leaves on the right, and the shaft goes out in front at 1 m.
    /// </summary>
    public static readonly EntityDef EngineType = new(Engine)
    {
        Size = new(6, 6, 3), BlocksMovement = true,
        Shape = Cells(new(0, 1, 0), new(5, 4, 0)).Concat(Cells(new(1, 0, 0), new(4, 0, 0))).Concat(Cells(new(1, 5, 0), new(4, 5, 0))) // the wheel
            .Concat(Cells(new(1, 1, 1), new(4, 1, 2))).Concat(Cells(new(2, 2, 1), new(3, 5, 2))).ToArray(),
        Foundation = Cells(new(1, 1, 1), new(4, 1, 2)),
        WorkPlaces = new WorkPlace[]
        {
            new(Bearing, new(2, 3, 2)),
            new(Cylinder, new(3, 5, 2)) { For = new[] { JobNames.Repair } },
            new(Throttle, new(4, 1, 2)) { For = new[] { VerbNames.Toggle, PlantHands.OpenMore, PlantHands.OpenLess } },
        },
        Verbs = new VerbDef[] { new(VerbNames.Toggle, 0.2, 1), new(PlantHands.OpenMore, 1, 1), new(PlantHands.OpenLess, 1, 1) },
    };

    /// <summary>
    /// A water-tube boiler of 9 m: fire and ash at the bottom, the drum with the water and the steam on top, two storeys up, where it is mended and where its valves go. It has its own fire, four times that of a
    /// firebox. The ash comes out in front on the left, the smoke at the top.
    /// </summary>
    public static readonly EntityDef BoilerType = new(Boiler)
    {
        Size = new(3, 9, 3), BlocksMovement = true,
        Shape = Cells(new(0, 0, 0), new(2, 1, 2)).Concat(Cells(new(0, 2, 1), new(2, 7, 2))).Concat(Cells(new(0, 8, 0), new(2, 8, 2))).ToArray(),
        WorkPlaces = new WorkPlace[]
        {
            new(FireDoor, new(1, 0, 0)) { For = new[] { VerbNames.Load, VerbNames.Unload, VerbNames.Toggle, PlantHands.OpenMore, PlantHands.OpenLess } },
            new(Drum, new(1, 8, 0)) { For = new[] { JobNames.Repair } },
        },
        Verbs = new VerbDef[]
        {
            new(VerbNames.Toggle, 0.2, 1), new(PlantHands.OpenMore, 1, 1), new(PlantHands.OpenLess, 1, 1), new(VerbNames.Load, 0.5, 1), new(VerbNames.Unload, 0.5, 1),
        },
    };

    /// <summary>
    /// An engine of 6 m that stands on a low floor right in front of a higher one, 4 m up, and is oiled from there: the cylinder at the bottom, over it the crank, and on the shaft on top a wheel of 3 m.
    /// The front bearing sits on a bracket that reaches one cell forward (-Z), 4 m over the ground, so that one walks through under it; whoever stands before it on the high floor
    /// oils it. The throttle is worked on the low floor. On the ground it takes 3 by 2 cells. Steam comes in on the right, at 1 m, and the exhaust puffs beside the cylinder. A pair of bevel wheels at
    /// the front bearing hands on to a shaft that goes straight up from it, along the wall, as in the mills.
    /// </summary>
    public static readonly EntityDef UprightType = new(Upright)
    {
        Size = new(3, 6, 3), BlocksMovement = true,
        Shape = Cells(new(0, 0, 1), new(2, 0, 2)).Concat(Cells(new(0, 1, 1), new(2, 1, 1))).Concat(Cells(new(1, 2, 1), new(1, 5, 1))) // bed, cylinder, frame with the crank
            .Concat(Cells(new(0, 3, 2), new(2, 5, 2))).Append(new(1, 4, 0)).ToArray(), // the wheel, and the front bearing
        Foundation = Cells(new(0, 0, 1), new(2, 0, 2)),
        WorkPlaces = new WorkPlace[]
        {
            new(Bearing, new(1, 4, 0)) { From = new Int3[] { new(1, 4, -1) } },
            new(Throttle, new(0, 0, 2)) { For = new[] { VerbNames.Toggle, PlantHands.OpenMore, PlantHands.OpenLess } },
        },
        Verbs = new VerbDef[] { new(VerbNames.Toggle, 0.2, 1), new(PlantHands.OpenMore, 1, 1), new(PlantHands.OpenLess, 1, 1) },
    };

    /// <summary>
    /// Makes the upright engine known; a name that is there already is left alone. For small boilers: it begins to turn at half a bar, is at its best from 1.8 on, and makes 40 of rotation out of 24 of steam,
    /// 300 turns fast. Its wheel is as heavy for what it gives as that of a small engine.
    /// </summary>
    public static void AddUprightTo(Simulation sim, Func<BuildDef, BuildDef?>? build = null)
    {
        PlantKit.AddTo(sim.Networks.Catalog);
        var node = new NetworkNodeDef(Upright, 8,
            NetworkPortDef.In(PlantKit.Steam, 3) with { Offset = new(3, 1, 1), From = 50, Full = 180 },
            NetworkPortDef.Out(PlantKit.Rotation, 5) with { Offset = new(1, 5, 0), UpTo = 300, Flywheel = 2700 },
            NetworkPortDef.Outlet(PlantKit.Steam, 3) with { Offset = new(0, 2, 1) }) { UsesHeat = 10, Rises = 50, Falls = 100 };
        Add(sim, UprightType, new MachineDef(Upright) { Node = node, HitPoints = 200 }, fills: false, build);
    }

    /// <summary>Makes the flywheel engine and the tall boiler known, as <see cref="PlantMachines.AddTo"/> does the others; names that are there already are left alone.</summary>
    public static void AddTo(Simulation sim, string? fuel = "coal", string? ash = "ash", Func<BuildDef, BuildDef?>? build = null)
    {
        PlantKit.AddTo(sim.Networks.Catalog);
        var engine = PlantKit.Engine(Engine, maxCycles: 8) with { Rises = 150, Falls = 400 };
        engine = engine.With(0, engine.Ports[0] with { Offset = new(1, 4, 1) }).With(1, engine.Ports[1] with { Offset = new(2, 2, 3), Flywheel = 40_000 }).With(2, engine.Ports[2] with { Offset = new(4, 4, 1) });
        Add(sim, EngineType, new MachineDef(Engine) { Node = engine, HitPoints = 300 }, fills: false, build);

        var fire = PlantKit.Firebox(Boiler, fuel ?? "coal", ash, grates: 4);
        for (int i = 0; i < fire.Ports.Count; i++)
        {
            var port = fire.Ports[i];
            fire = fire.With(i, port with { Offset = port.Role == NetworkPortRole.Input ? new(1, 0, 0) : port.Medium == PlantKit.Heat ? new(1, 7, 1) : port.Medium == ash ? new(0, 0, -1) : new(1, 9, 2) });
        }
        var boiler = new MachineDef(Boiler) { Node = fire, HitPoints = 300, Vessel = PlantKit.Boiler.Name, VesselCells = Cells(new(0, 7, 1), new(2, 7, 2)).Concat(Cells(new(0, 8, 0), new(2, 8, 2))).ToArray() };
        if (fuel != null) boiler = boiler with { Slots = 1, Accepts = new[] { fuel }, FromBelts = true, Outlet = new BulkPort(fuel, new(1, 0, 0), 64) { UpTo = 200 } };
        Add(sim, BoilerType, boiler, fills: true, build);
    }

    private static void Add(Simulation sim, EntityDef type, MachineDef machine, bool fills, Func<BuildDef, BuildDef?>? build)
    {
        if (!sim.World.EntityDefs.TryGet(type.Name, out _)) sim.World.EntityDefs.Add(type);
        if (sim.Machines.DefOf(type.Name) == null) sim.Machines.Add(machine);
        sim.Verbs.Register(type.Name, PlantHands.OpenMore, (s, _, e, _) => PlantHands.Open(s, PlantMachines.NodeOf(s, e), PlantHands.StepOf(e)));
        sim.Verbs.Register(type.Name, PlantHands.OpenLess, (s, _, e, _) => PlantHands.Open(s, PlantMachines.NodeOf(s, e), -PlantHands.StepOf(e)));
        var def = new BuildDef(type.Name, BuildForm.Stands, type.Name) { AllowsFill = fills, Keeps = PlantMachines.Kept };
        if (sim.Building.DefOf(type.Name) == null && (build == null ? def : build(def)) is { } made) sim.Building.Add(made);
    }

    private static Int3[] Cells(Int3 from, Int3 to)
    {
        var cells = new List<Int3>();
        for (int y = from.Y; y <= to.Y; y++)
            for (int z = from.Z; z <= to.Z; z++)
                for (int x = from.X; x <= to.X; x++) cells.Add(new(x, y, z));
        return cells.ToArray();
    }
}
