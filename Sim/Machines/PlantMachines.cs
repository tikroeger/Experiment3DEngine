namespace Sim;

/// <summary>
/// The machines of <see cref="PlantKit"/> as things that stand in the world: with a footprint, so that they can be built, turned,
/// moved, joined, damaged and mended like any other machine. Everything about how they work is taken from the kit as
/// it is; here is only how large they are and where their ports come out of them. A game changes a size by adding an
/// entity type of that name first, and sets prices with the last argument of <see cref="AddTo"/>.
///
/// For all of them, facing north: what goes in comes from the left (west), what comes out leaves on the right, in the front row at the bottom.
/// Valves and taps with a handwheel are built shut. Gauges and regulators are there too: a gauge reads what is in its cell or in front of it, a regulator is
/// pointed at a gauge and at what it is to set (<see cref="MachineSim.Point"/>).
/// Ports reach into the cell beside the footprint and take whatever pipe, boiler or tank is there. Wires and shafts
/// of what is driven are laid by the machine in its own first cell.
/// </summary>
public static class PlantMachines
{
    public const string Boiler = "boiler", Tank = "tank", Hopper = "coal_hopper", AshPan = "ash_pan";
    public const string PressureGauge = "pressure_gauge", WaterGlass = "water_glass", Thermometer = "thermometer", Tachometer = "tachometer", PowerMeter = "power_meter", DraughtGauge = "draught_gauge", Regulator = "regulator";

    /// <summary>They hang on or beside what they read, turned to it.</summary>
    private static readonly (string Name, NetworkQuantity Reads)[] Gauges =
    {
        (PressureGauge, NetworkQuantity.Pressure), (WaterGlass, NetworkQuantity.Level), (Thermometer, NetworkQuantity.Temperature), (Tachometer, NetworkQuantity.Speed), (PowerMeter, NetworkQuantity.Satisfied),
    };

    /// <summary>Sizes of those that are larger than one cell.</summary>
    private static readonly Dictionary<string, Int3> Sizes = new()
    {
        ["firebox"] = new(2, 1, 2), ["furnace"] = new(2, 1, 2), ["short_chimney"] = new(1, 4, 1), ["chimney"] = new(2, 9, 2), ["tall_chimney"] = new(3, 16, 3), [Boiler] = new(2, 1, 2), ["engine"] = new(2, 1, 1), ["open_engine"] = new(2, 1, 1), ["turbine"] = new(3, 1, 1),
        ["condenser"] = new(2, 1, 1), ["cooling_tower"] = new(2, 2, 2),
        ["condensing_engine"] = new(2, 1, 1), ["condensing_turbine"] = new(3, 1, 1), ["surface_condenser"] = new(2, 1, 1),
        ["cornish_boiler"] = new(2, 2, 4), ["lancashire_boiler"] = new(3, 2, 5), ["water_tube_boiler"] = new(2, 4, 3),
        ["slide_engine"] = new(3, 2, 1), ["mill_engine"] = new(5, 2, 2), ["fast_engine"] = new(1, 2, 1), ["high_cylinder"] = new(2, 2, 1), ["middle_cylinder"] = new(2, 2, 1), ["low_cylinder"] = new(2, 3, 2),
        ["great_turbine"] = new(5, 2, 2), ["great_generator"] = new(3, 2, 2),
    };

    /// <summary>
    /// Engines whose cylinder lies along X. Their crankshaft lies across it and so leaves at the side, along Z, from this cell of their length.
    /// Those that stand, or stand in a row along one shaft, and turbines hand on along X.
    /// </summary>
    private static readonly Dictionary<string, int> Cranks = new() { ["slide_engine"] = 1, ["mill_engine"] = 3 };

    /// <summary>
    /// Cylinders that stand in a row over one crankshaft, along X. The shaft runs through below each of them, open at both ends; the steam comes in on the left above it, and what is left goes out at the top
    /// over the last cell. With one piece of shaft between two of them there is room for the pipe that leads from the top of the one down to the side of the next, and it touches no other.
    /// </summary>
    private static readonly HashSet<string> InARow = new() { "high_cylinder", "middle_cylinder", "low_cylinder" };

    private static readonly HashSet<string> OnTop = new() { "safety_valve", "whistle", "electric_heater" };

    private static readonly string[] Boilers = PlantKit.WorksBoilers.Select(b => b.Shell.Name).Prepend(Boiler).ToArray();

    /// <summary>What a machine works on right below it, or stands on in every plant: the building cursor finds the place by it. All but the boiler can do nothing elsewhere.</summary>
    private static readonly Dictionary<string, string[]> Below = new()
    {
        [Boiler] = new[] { "firebox", "furnace" }, ["safety_valve"] = Boilers.Append("steam_pipe").ToArray(), ["whistle"] = Boilers.Append("steam_pipe").ToArray(),
        ["electric_heater"] = new[] { Boiler, Tank, "water_pipe", "thin_water_pipe", "steam_pipe", "radiator" }, ["well"] = new[] { PlantKit.Water },
    };

    /// <summary>
    /// A machine out of a node whose ports are given for a single cell, as in <see cref="PlantKit"/>: ports in its own cell stay in the
    /// first cell of the footprint, those beside it move out to beside the footprint, however large that is.
    /// </summary>
    /// <param name="name">The entity type.</param>
    /// <param name="onTop">It sits on what it works on: what the node has in its own cell is reached for in the cell below, what it has above is in its own.</param>
    public static MachineDef Around(NetworkNodeDef node, string name, Int3 size, bool onTop = false)
    {
        var connections = new List<MachineConnection>();
        var ports = new NetworkPortDef[node.Ports.Count];
        for (int i = 0; i < ports.Length; i++)
        {
            var port = node.Ports[i];
            if (InARow.Contains(name))
            {
                if (port.Medium == PlantKit.Rotation) // from the last cell to the first, which is where the port is then
                    for (int x = size.X - 1; x >= 0; x--) connections.Add(new(PlantKit.Shaft.Name, new(x, 0, 0), NetworkSides.AlongX) { Port = i });
                ports[i] = port with { Offset = port.Medium == PlantKit.Rotation ? default : port.Role == NetworkPortRole.Input ? new(-1, 1, 0) : new(size.X - 1, size.Y, 0) };
                continue;
            }
            bool laid = !port.World && port.Offset == default && port.Kind == null && port.Role != NetworkPortRole.Through;
            if (laid && (port.Medium is PlantKit.Power or PlantKit.Rotation or PlantKit.Water))
                connections.Add(port.Medium switch
                {
                    PlantKit.Power => new MachineConnection(PlantKit.Wire.Name, default, NetworkSides.All) { Port = i },
                    // A shaft runs through from side to side; whoever puts two in a row turns both.
                    PlantKit.Rotation => new MachineConnection(PlantKit.Shaft.Name, default, size.X == 1 ? NetworkSides.XNeg | NetworkSides.XPos : NetworkSides.XNeg) { Port = i },
                    _ => new MachineConnection(PlantKit.WaterPipe.Name, default, NetworkSides.All) { Port = i },
                });
            var at = port.Offset;
            if (onTop && port.Medium != PlantKit.Power) at += Int3.Down;
            ports[i] = port with { Offset = port.Medium == PlantKit.Rotation && Cranks.TryGetValue(name, out int crank) ? new(crank, 0, size.Z) : Out(at, size) };
        }
        return new MachineDef(name) { Node = node.Relaid(node.Name, ports, Out(node.HeatOffset, size)), Connections = connections };
    }

    private static Int3 Out(Int3 o, Int3 size) => new(o.X > 0 ? o.X + size.X - 1 : o.X, o.Y > 0 ? o.Y + size.Y - 1 : o.Y, o.Z > 0 ? o.Z + size.Z - 1 : o.Z);

    /// <summary>
    /// Makes all of it known to a simulation: the kit itself (<see cref="PlantKit.AddTo"/>), entity types, machines and what can be built, also
    /// the pipes, shafts and wires. Names that are there already are left alone. Like all definitions at every start, before the first step and before a file is loaded.
    /// </summary>
    /// <param name="fuel">Goods that are a measure of the coal (<see cref="EntityDef.Bulk"/>): people and belts can then bring them to the firebox and to hoppers. Null if there are none.</param>
    /// <param name="ash">The same for the ash, which a pan in front of the firebox gathers.</param>
    /// <param name="build">Changes what can be built, above all what it costs; null to leave something out.</param>
    /// <param name="condensing">Also what a plant with a vacuum needs (<see cref="PlantKit.AddCondensingTo"/>).</param>
    /// <param name="draught">Also furnaces that need a flue, with chimneys, fans, and what takes heat out of the smoke (<see cref="PlantKit.AddDraughtTo"/>).</param>
    /// <param name="works">Also the boilers and engines of later years (<see cref="PlantKit.AddWorksTo"/>), and with them the two sets before.</param>
    /// <param name="hoists">Also the winches that turn the wheel of a hoist (<see cref="PlantKit.AddHoistsTo"/>); its <see cref="HoistSpec.Node"/> is the name such a machine has in its state.</param>
    public static void AddTo(Simulation sim, string? fuel = "coal", string? ash = "ash", Func<BuildDef, BuildDef?>? build = null, bool condensing = false, bool draught = false, bool works = false, bool hoists = false)
    {
        var catalog = sim.Networks.Catalog;
        PlantKit.AddTo(catalog);
        (condensing, draught) = (condensing || works, draught || works);
        if (condensing) PlantKit.AddCondensingTo(catalog);
        if (draught) PlantKit.AddDraughtTo(catalog);
        if (works) PlantKit.AddWorksTo(catalog);
        if (hoists) PlantKit.AddHoistsTo(catalog);
        IEnumerable<NetworkNodeDef> nodes = PlantKit.Machines;
        if (condensing) nodes = nodes.Concat(PlantKit.CondensingMachines);
        if (draught) nodes = nodes.Concat(PlantKit.DraughtMachines);
        if (works) nodes = nodes.Concat(PlantKit.WorksMachines);
        if (hoists) nodes = nodes.Concat(PlantKit.HoistMachines);
        foreach (var node in nodes)
        {
            var type = TypeOf(sim, node.Name, node.Ports.All(p => p.Kind == null) || node.Ports.Any(p => p.Kind == PlantKit.Flue.Name), Opens(node));
            if (sim.Machines.DefOf(node.Name) == null)
            {
                catalog.TryNode(node.Name, out var known); // a game's own of that name
                var def = Around(known ?? node, node.Name, type.Size, OnTop.Contains(node.Name)) with { HitPoints = 100, Opening = IsShut(node) ? 0 : 1000, Vessel = Boilers.Contains(node.Name) ? node.Name : null };
                // Its coal lies on the grate in its first cell. What people bring waits in the machine and slides down as it burns.
                if (Burns(node) && fuel != null)
                    def = def with { Slots = 1, Accepts = new[] { fuel }, FromBelts = true, Outlet = new BulkPort(fuel, default, 32) { UpTo = 100 } };
                sim.Machines.Add(def);
            }
            // What sits in a line of pipe hangs in it.
            bool hangs = type.Size == new Int3(1, 1, 1) && node.Name is not ("generator" or "fast_engine");
            Offer(new BuildDef(node.Name, BuildForm.Stands, node.Name) { Floats = hangs, AllowsFill = Burns(node) || node.Name == "well" });
            if (Opens(node))
            {
                sim.Verbs.Register(node.Name, PlantHands.OpenMore, (s, _, e, _) => PlantHands.Open(s, NodeOf(s, e), PlantHands.StepOf(e)));
                sim.Verbs.Register(node.Name, PlantHands.OpenLess, (s, _, e, _) => PlantHands.Open(s, NodeOf(s, e), -PlantHands.StepOf(e)));
            }
        }
        foreach (string vessel in new[] { Boiler, Tank })
        {
            TypeOf(sim, vessel, true, false);
            if (sim.Machines.DefOf(vessel) == null) sim.Machines.Add(new MachineDef(vessel) { Vessel = vessel, HitPoints = 100 });
            Offer(new BuildDef(vessel, BuildForm.Stands, vessel));
        }
        if (fuel != null)
        {
            TypeOf(sim, Hopper, true, false);
            if (sim.Machines.DefOf(Hopper) == null)
                sim.Machines.Add(new MachineDef(Hopper) { Slots = 2, Accepts = new[] { fuel }, FromBelts = true, Outlet = new BulkPort(fuel, new(0, 0, -1), 32) { UpTo = 150 }, HitPoints = 100 });
            Offer(new BuildDef(Hopper, BuildForm.Stands, Hopper));
        }
        if (ash != null)
        {
            TypeOf(sim, AshPan, true, false);
            if (sim.Machines.DefOf(AshPan) == null)
                sim.Machines.Add(new MachineDef(AshPan) { Slots = 1, Accepts = new[] { ash }, Intake = new BulkPort(ash, default, 32), HitPoints = 100 });
            Offer(new BuildDef(AshPan, BuildForm.Stands, AshPan) { AllowsFill = true });
        }
        PlantHands.AddTypes(sim.World.EntityDefs);
        PlantHands.AddVerbs(sim);
        foreach (string hand in new[] { PlantHands.Handwheel, PlantHands.Lever })
            Offer(new BuildDef(hand, BuildForm.Stands, hand) { Floats = true });
        foreach (var (name, reads) in draught ? Gauges.Append((DraughtGauge, NetworkQuantity.Draught)) : Gauges)
        {
            TypeOf(sim, name, false, false);
            if (sim.Machines.DefOf(name) == null) sim.Machines.Add(new MachineDef(name) { Reads = reads });
            Offer(new BuildDef(name, BuildForm.Stands, name) { Floats = true });
        }
        TypeOf(sim, Regulator, false, true);
        if (sim.Machines.DefOf(Regulator) == null) sim.Machines.Add(new MachineDef(Regulator) { Regulates = true });
        Offer(new BuildDef(Regulator, BuildForm.Stands, Regulator) { Floats = true });
        // By hand a regulator is set to hold more or less: by its state "turn", or a twentieth.
        sim.Verbs.Register(Regulator, PlantHands.OpenMore, (s, _, e, _) => Shift(s, e, 1));
        sim.Verbs.Register(Regulator, PlantHands.OpenLess, (s, _, e, _) => Shift(s, e, -1));
        foreach (var kind in new[] { PlantKit.WaterPipe, PlantKit.ThinWaterPipe, PlantKit.SteamPipe, PlantKit.WrappedSteamPipe, PlantKit.Radiator, PlantKit.Shaft, PlantKit.Wire })
            Offer(new BuildDef(kind.Name, BuildForm.Pipe, kind.Name));
        if (condensing) Offer(new BuildDef(PlantKit.ExhaustPipe.Name, BuildForm.Pipe, PlantKit.ExhaustPipe.Name));
        if (draught) Offer(new BuildDef(PlantKit.Flue.Name, BuildForm.Pipe, PlantKit.Flue.Name));
        if (works) Offer(new BuildDef(PlantKit.SteelSteamPipe.Name, BuildForm.Pipe, PlantKit.SteelSteamPipe.Name));

        void Offer(BuildDef def)
        {
            if (def.Form == BuildForm.Stands) def = def with { Keeps = Kept };
            if (Below.TryGetValue(def.Name, out var below)) def = def with { SitsOn = below, OnlyThere = def.Name != Boiler };
            if (sim.Building.DefOf(def.Name) == null && (build == null ? def : build(def)) is { } made) sim.Building.Add(made);
        }
    }

    internal static readonly string[] Kept = { StateKeys.Recipe, StateKeys.On, InstrumentKeys.Name, InstrumentKeys.Gauge, InstrumentKeys.Sets, InstrumentKeys.Target, InstrumentKeys.Band, InstrumentKeys.Above, PlantHands.Turn };

    private static bool Shift(Simulation sim, Entity regulator, int way)
    {
        if (regulator.Get(InstrumentKeys.Target).Kind != EntityValueKind.Number) return sim.Refuse(PlantHands.NoMachine);
        double target = regulator.Get(InstrumentKeys.Target).AsNumber, step = regulator.Get(PlantHands.Turn).AsNumber is >= 1 and var turn ? Math.Floor(turn) : Math.Max(1, Math.Floor(Math.Abs(target) / 20));
        regulator.Set(InstrumentKeys.Target, Math.Clamp(target + way * step, 0, 1_000_000));
        return true;
    }

    /// <summary>A valve or tap that one opens by hand is built shut. What has no handwheel (one-way, safety valve, trap) would never open, and machines have their valves for that.</summary>
    private static bool IsShut(NetworkNodeDef node) => node.Name is "steam_valve" or "water_valve" or "reducing_valve" or "radiator_valve" or "tap" or "whistle";

    /// <summary>Is there a grate in it, with coal on it?</summary>
    private static bool Burns(NetworkNodeDef node) => node.Name == "firebox" || node.Fire != null;

    /// <summary>Is there something to open and shut by hand?</summary>
    private static bool Opens(NetworkNodeDef node) => node.Name is not ("safety_valve" or "steam_trap" or "condenser" or "well" or "generator" or "great_generator" or "one_way_valve" or "cooling_tower" or "economiser" or "superheater" or "exhaust_head");

    private static EntityDef TypeOf(Simulation sim, string name, bool blocks, bool opens)
    {
        var defs = sim.World.EntityDefs;
        if (defs.TryGet(name, out var type)) return type;
        var verbs = new List<VerbDef> { new(VerbNames.Toggle, 0.2, 1) };
        if (opens) verbs.AddRange(new VerbDef[] { new(PlantHands.OpenMore, 1, 1), new(PlantHands.OpenLess, 1, 1) });
        if (name is "firebox" or "furnace" or Hopper or AshPan) verbs.AddRange(new VerbDef[] { new(VerbNames.Load, 0.5, 1), new(VerbNames.Unload, 0.5, 1) });
        return defs.Add(new EntityDef(name) { Size = Sizes.GetValueOrDefault(name, new(1, 1, 1)), BlocksMovement = blocks, Verbs = verbs });
    }

    internal static NetworkNode? NodeOf(Simulation sim, Entity e)
    {
        sim.Networks.LoadPendingState();
        return sim.Machines.Of(e)?.Node;
    }
}
