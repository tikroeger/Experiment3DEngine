namespace Sim;

/// <summary>
/// Ready-made pieces of a steam plant: pipes, boilers, shafts and the machines between them, as
/// plain definitions. A game takes what it likes, changes a value with <c>with</c>, or writes its
/// own: nothing in the engine knows any of them. DESIGN.md, section 29, has a plant put together from them.
///
/// The scale: a unit of water is 1/255 of a cell of it and turns into 8 of steam; a unit of heat
/// warms a unit of water by 1 °C, and boiling it takes 200; coal gives 4000 a unit. A step is a tenth of a second.
///
/// Every machine has its own cell and its ports in the cells around it, for one that faces north;
/// <see cref="NetworkCatalog.Turned"/> turns it. "Left" and "right" are as seen from above, looking north.
/// </summary>
public static class PlantKit
{
    public const string Water = "water", Steam = "steam", Heat = "heat", Rotation = "rotation", Power = "power";

    // ---- kinds of segments ----

    /// <summary>A water pipe: stands 8 bar, freezes and bursts in the cold unless it is wrapped or kept warm.</summary>
    public static readonly NetworkKindDef WaterPipe = new("water_pipe", Water)
        { Substance = Water, VolumePerCell = 40, Capacity = 60, LeakRate = 12, HeatLoss = 4, Shell = 8, Stands = 800, StandsBlast = 250 };
    /// <summary>A thin one: a bottleneck.</summary>
    public static readonly NetworkKindDef ThinWaterPipe = WaterPipe with { Name = "thin_water_pipe", VolumePerCell = 10, Capacity = 10, LeakRate = 4, Shell = 3, StandsBlast = 150 };
    /// <summary>A water tank, open at the top.</summary>
    public static readonly NetworkKindDef Tank = new("tank", Water)
        { Substance = Water, VolumePerCell = 250, OpenTop = true, LeakRate = 30, HeatLoss = 2, Shell = 20, StandsFrost = true, StandsBlast = 300 };
    /// <summary>A bare steam pipe, that warms the rooms it runs through.</summary>
    public static readonly NetworkKindDef SteamPipe = new("steam_pipe", Steam)
        { Substance = Water, VolumePerCell = 40, Capacity = 400, LeakRate = 40, HeatLoss = 4, Shell = 8, Stands = 1200, StandsBlast = 250 };
    /// <summary>
    /// A wide, tight pipe for steam that has done its work, and the condenser it leads to: holds a vacuum, and stands next to no pressure. A little air always gets in at its joints.
    /// The more of it there is, the more steam it can turn to water at a time, and the longer it takes to fill when nobody pumps it out. It joins no other steam pipe; a valve does.
    /// </summary>
    public static readonly NetworkKindDef ExhaustPipe = SteamPipe with { Name = "exhaust_pipe", VolumePerCell = 160, Shell = 40, HeatLoss = 1, Stands = 150, HoldsVacuum = true, AirLeak = 40 };
    /// <summary>One that is wrapped up and loses a quarter of that. It joins the bare one.</summary>
    public static readonly NetworkKindDef WrappedSteamPipe = SteamPipe with { Name = "wrapped_steam_pipe", HeatLoss = 1, VariantOf = "steam_pipe" };
    /// <summary>A radiator: steam goes in through a <see cref="Fitting"/> and leaves as warmth, the water stays until a trap lets it out.</summary>
    public static readonly NetworkKindDef Radiator = SteamPipe with { Name = "radiator", VolumePerCell = 20, HeatLoss = 16, Stands = 600, LeakRate = 20 };
    /// <summary>
    /// A boiler, as many cells as one likes: stands 12 bar and 250 °C, and goes up with a blast. With water in it, it is as hot as steam of its pressure, 190 °C at most, and 250 it
    /// reaches only when it has run dry. What is made of it with <c>with</c> and stands more than 20 bar or makes superheated steam needs a higher <see cref="NetworkKindDef.StandsHeat"/>.
    /// </summary>
    public static readonly NetworkKindDef Boiler = new("boiler", Steam)
        { Substance = Water, VolumePerCell = 400, LeakRate = 80, HeatLoss = 1, Shell = 150, Stands = 1200, StandsHeat = 250, Blast = 600, BlastRadius = 5, StandsBlast = 450 };
    /// <summary>A shaft: 300 turns a minute, breaks beyond 450.</summary>
    public static readonly NetworkKindDef Shaft = new("shaft", Rotation)
        { VolumePerCell = 50, RatedSpeed = 300, Friction = 5, Stands = 450, StandsBlast = 400 };
    public static readonly NetworkKindDef Wire = new("wire", Power) { Embedded = true, LossPerCell = 2, StandsBlast = 200 };

    // ---- making heat and steam ----

    /// <summary>
    /// A firebox: burns granular fuel that lies in its own cell and heats the boiler (or pipe)
    /// above it. The ash comes out in front, the smoke behind; where either is not carried off, the fire goes out.
    /// Its opening is the damper. A minute at full fire burns 60 units; it burns up in 10 s and down in 5.
    /// </summary>
    /// <param name="grates">So many times as large a fire, all in all.</param>
    public static NetworkNodeDef Firebox(string name = "firebox", string fuel = "coal", string? ash = "ash", string? smoke = "smoke", int heatPerFuel = 4000, int grates = 1)
    {
        var ports = new List<NetworkPortDef>
        {
            NetworkPortDef.Intake(fuel, 2) with { Capacity = 8 * grates },
            NetworkPortDef.Out(Heat, 2 * heatPerFuel) with { Capacity = 4 * heatPerFuel * grates, MaxRate = Math.Max(1, heatPerFuel / 8) * grates, Offset = new(0, 1, 0), UpTo = 900 },
        };
        if (ash != null) ports.Add(NetworkPortDef.Outlet(ash, 1) with { Capacity = 8 * grates, Offset = new(0, 0, -1) });
        if (smoke != null) ports.Add(NetworkPortDef.Outlet(smoke, 20) with { Capacity = 60 * grates, MaxRate = 4 * grates, Offset = new(0, 0, 1) });
        return new(name, grates, ports.ToArray()) { Period = 20, Rises = 100, Falls = 50 };
    }

    /// <summary>Warms the network in its cell with electricity.</summary>
    public static NetworkNodeDef ElectricHeater(string name = "electric_heater") =>
        new(name, 10, NetworkPortDef.In(Power, 1), NetworkPortDef.Out(Heat, 5) with { UpTo = 95 });

    // ---- fires that need a flue; for AddDraughtTo ----

    /// <summary>What <see cref="Flue"/> holds: hot gas, of which only the heat counts.</summary>
    public static readonly SubstanceDef FlueGas = new("flue_gas", "flue_tar", "flue_gas");
    /// <summary>A brick flue from a fire to its chimney. It takes half a minute to get warm, and until then it hardly draws.</summary>
    public static readonly NetworkKindDef Flue = new("flue", "flue_gas") { Substance = "flue_gas", IsFlue = true, VolumePerCell = 100, Shell = 25, HeatLoss = 1, LeakRate = 1500, StandsBlast = 250 };

    /// <summary>
    /// A furnace: a <see cref="Firebox"/> that burns well only on a <see cref="Flue"/>, which leads off at the back. The coal has more heat than that of a firebox, of which
    /// nearly three quarters get to the boiler if it has the right air, and as much as there. Its opening is its own damper; how hard the flue draws is a matter of the chimney.
    /// </summary>
    public static NetworkNodeDef Furnace(string name = "furnace", string fuel = "coal", string? ash = "ash", string? smoke = "smoke", int heatPerFuel = 5500)
    {
        var plain = Firebox(name, fuel, ash, smoke, heatPerFuel);
        var ports = plain.Ports.Select(p => p.Medium == smoke && p.World ? p with { Offset = new(0, 1, -1) } : p)
            .Append(NetworkPortDef.Out(Heat, 1) with { Kind = Flue.Name, Offset = new(0, 0, 1), Capacity = 4 * 2 * heatPerFuel, MaxRate = Math.Max(1, heatPerFuel / 10) }).ToArray();
        return new(name, 1, ports) { Period = plain.Period, Rises = plain.Rises, Falls = plain.Falls, Fire = new(1, ports.Length - 1, smoke == null ? -1 : ports.Length - 2) };
    }

    /// <summary>
    /// Where what a plant makes leaves it: a shaft through the wall, a line on a pole, a pipe under the street. Who uses it is nobody's business here. Its opening is how much is wanted just now, its flow what was
    /// delivered. From a shaft that turns too slowly it gets less, so demand that comes all at once is felt by the engine. For a game's own machines; in no set.
    /// </summary>
    /// <param name="most">What is wanted at most, a step.</param>
    public static NetworkNodeDef Demand(string name, string medium, int most) =>
        new(name, most, medium == Rotation ? NetworkPortDef.In(Rotation, 1) with { From = 200, Full = 280 } : NetworkPortDef.In(medium, 1));

    // ---- belts; for AddWorksTo ----

    /// <summary>
    /// A leather belt from one shaft to another, over pulleys. Cheap, quiet, and it reaches where no gear does; but it only holds by friction, so a machine that jams or is too much for it makes it slip and squeal and
    /// harms nothing else. How far it is open is how far it is on the fixed pulley: shut, the machine stands and the shaft turns on.
    /// </summary>
    /// <param name="rate">What it carries at full speed, in energy a step.</param>
    /// <param name="far">Where the shaft it takes from is, seen from its own cell. A belt runs across its two shafts: from the side the driven one goes on at the back, from above to the right.</param>
    public static NetworkNodeDef BeltDrive(string name, int rate, Int3 far, int to = 1, int from = 1) =>
        new(name, 0, NetworkPortDef.Through(Rotation, far), NetworkPortDef.Through(Rotation, far.X != 0 ? new(0, 0, 1) : new(1, 0, 0))) { Link = new(rate) { GearTo = to, GearFrom = from, Slips = true } };

    /// <summary>The belts of <see cref="AddWorksTo"/>: to a shaft three cells away at the same height, and down from a line shaft under the ceiling, three metres up; a broad one for a great engine; and one from the storey above, if floors are four metres apart. That one asks for no hole in the floor: a level should leave one.</summary>
    public static readonly IReadOnlyList<NetworkNodeDef> Belts = new[]
        { BeltDrive("belt_drive", 120, new(-3, 0, 0)), BeltDrive("line_belt", 60, new(0, 3, 0)), BeltDrive("great_belt", 600, new(-5, 0, 0)), BeltDrive("storey_belt", 60, new(0, 4, 0)) };

    // ---- boilers and engines of the later years; for AddWorksTo ----

    /// <summary>What the boilers of the later years stand, in °C: more than the plain one, since steam that is heated beyond boiling is to come out of them one day.</summary>
    private const int LaterStandsHeat = 400;

    /// <summary>A steam pipe of drilled steel, for more than 12 bar. It joins the ordinary one only through a valve or a machine.</summary>
    public static readonly NetworkKindDef SteelSteamPipe = SteamPipe with { Name = "steel_steam_pipe", Stands = 2000, HeatLoss = 2 };
    /// <summary>The shell of a Cornish boiler, with one fire in a tube through its water: cheap, thrifty, weak.</summary>
    public static readonly NetworkKindDef CornishShell = Boiler with { Name = "cornish_boiler", VolumePerCell = 250, Stands = 500, StandsHeat = LaterStandsHeat };
    /// <summary>That of a Lancashire boiler, with two: so much hot water that it takes minutes to get up steam, and minutes to run short of it.</summary>
    public static readonly NetworkKindDef LancashireShell = Boiler with { Name = "lancashire_boiler", VolumePerCell = 300, Stands = 1000, StandsHeat = LaterStandsHeat, Blast = 800, BlastRadius = 6 };
    /// <summary>The drum and tubes of a water-tube boiler: high pressure in half a minute, but hardly any water, so the level runs away as fast. A burst is a tube and not the house.</summary>
    public static readonly NetworkKindDef WaterTubes = Boiler with { Name = "water_tube_boiler", VolumePerCell = 100, Shell = 60, Stands = 1800, StandsHeat = LaterStandsHeat, Blast = 200, BlastRadius = 2 };

    /// <summary>A boiler with its own fires inside it: a <see cref="Furnace"/> of so many grates that heats the vessel it is built into.</summary>
    /// <param name="shell">The kind that fills it.</param>
    public static NetworkNodeDef FiredBoiler(NetworkKindDef shell, int fires)
    {
        var one = Furnace(shell.Name);
        var fire = one.Fire!;
        var ports = one.Ports.Select((p, i) => p with
        {
            Capacity = p.Capacity * fires, MaxRate = p.MaxRate * fires, Kind = i == fire.Heat ? shell.Name : p.Kind, Offset = i == fire.Heat ? default : p.Offset,
        }).ToArray();
        return new(shell.Name, fires, ports) { Period = one.Period, Rises = one.Rises, Falls = one.Falls, Fire = fire with { Air = fire.Air * fires } };
    }

    /// <summary>What the steam can fall in one cylinder and still be of full use, in °C: from 4 bar to the open air, or from 14 bar to 3.</summary>
    private const int OneCylinder = 60;

    /// <summary>An engine with pistons: <see cref="ExpansionEngine"/> with a cylinder that wets its walls if the steam falls too far in it.</summary>
    /// <param name="wheel">What its flywheel holds: a heavy one runs evenly, and takes long to get going.</param>
    /// <param name="throttled">Its governor throttles the steam, so half the work costs far more than half the steam. One with trip gear (Corliss, drop valves) cuts it off early instead.</param>
    public static NetworkNodeDef PistonEngine(string name, int maxCycles, int from, int full, int quality, int wheel, int rises, bool throttled, int leastBehind = 50, int behind = 60)
    {
        var engine = ExpansionEngine(name, maxCycles, from, full, quality, leastBehind);
        return engine.With(1, engine.Ports[1] with { Flywheel = wheel }).With(2, engine.Ports[2] with { UpTo = behind })
            with { Rises = rises, Falls = rises * 2, Expansion = engine.Expansion! with { Span = OneCylinder, Throttled = throttled } };
    }

    /// <summary>
    /// An engine of the kit built smaller or larger, for a boiler of another size: every stroke takes and gives <paramref name="part"/> / <paramref name="of"/> as much, and its flywheel is that much
    /// lighter or heavier. Pressures, speeds, what it makes out of its steam and how long it takes to get going are as they were. (All goes by whole units: a very small one loses up to one of work in every step.) Give it to <see cref="NetworkCatalog.AddNode"/> before the kit, and the machine of that name is built with it.
    /// </summary>
    /// <param name="exhaustToWorld">Its steam goes out into the cell above it, without a pipe.</param>
    public static NetworkNodeDef InSize(NetworkNodeDef engine, int part, int of, bool exhaustToWorld = false)
    {
        if (part < 1 || of < 1) throw new ArgumentOutOfRangeException(nameof(part));
        int Scaled(int amount, string what) => (long)amount * part % of == 0 ? checked((int)((long)amount * part / of))
            : throw new ArgumentException($"{engine.Name} at {part}/{of}: {amount} {what} a stroke do not come out whole");
        var sized = engine with { UsesHeat = Scaled(engine.UsesHeat, "of heat") };
        for (int p = 0; p < engine.Ports.Count; p++)
        {
            var port = engine.Ports[p];
            port = port with { Amount = Scaled(port.Amount, port.Medium), Flywheel = (int)((long)port.Flywheel * part / of), Capacity = (int)((long)port.Capacity * part / of), MaxRate = port.MaxRate == 0 ? 0 : Math.Max(1, (int)((long)port.MaxRate * part / of)) };
            if (exhaustToWorld && port is { Role: NetworkPortRole.Output, Medium: Steam }) port = port with { World = true, UpTo = 0, Kind = null };
            sized = sized.With(p, port);
        }
        return sized;
    }

    /// <summary>
    /// The engines of <see cref="AddWorksTo"/>. A slide engine is small and cheap and wastes steam, most of all at half load. A mill engine is the thriftiest with one cylinder and at every load, large and slow. A fast
    /// engine is up to speed in two seconds, for lamps that all want light at once. The three cylinders are put in a row, each with its steam pipe to the next: high and low are a compound engine, with the middle one it is
    /// triple expansion, and that is what high pressure is for. A great turbine is for full load and a very good vacuum.
    /// </summary>
    public static readonly IReadOnlyList<NetworkNodeDef> WorksEngines = new[]
    {
        PistonEngine("slide_engine", 6, 60, 350, 520, 6_000, 50, true), PistonEngine("mill_engine", 16, 60, 400, 680, 30_000, 200, false), PistonEngine("fast_engine", 6, 100, 500, 560, 2_500, 20, true),
        PistonEngine("high_cylinder", 12, 400, 1000, 680, 15_000, 100, false, 100, 450), PistonEngine("middle_cylinder", 12, 120, 600, 680, 15_000, 100, false, 100, 300),
        PistonEngine("low_cylinder", 12, 10, 300, 680, 15_000, 100, false),
        ExpansionTurbine("great_turbine", 60) with { Rises = 600, Falls = 1200, Expansion = new(0, 1, 2) { Quality = 720, LeastBehind = 3, Throttled = true } },
    };

    /// <summary>The boilers of <see cref="AddWorksTo"/>, each with its fires in it.</summary>
    public static readonly IReadOnlyList<(NetworkKindDef Shell, NetworkNodeDef Fires)> WorksBoilers = new[]
        { (CornishShell, FiredBoiler(CornishShell, 1)), (LancashireShell, FiredBoiler(LancashireShell, 2)), (WaterTubes, FiredBoiler(WaterTubes, 2)) };

    /// <summary>Adds the boilers and engines of a real works, on top of <see cref="AddCondensingTo"/> and <see cref="AddDraughtTo"/>, which they need. By itself for the same reason as those.</summary>
    public static void AddWorksTo(NetworkCatalog catalog)
    {
        AddCondensingTo(catalog);
        AddDraughtTo(catalog);
        foreach (var kind in WorksBoilers.Select(b => b.Shell).Prepend(SteelSteamPipe))
            if (!catalog.TryKindId(kind.Name, out _)) catalog.AddKind(kind);
        foreach (var machine in WorksMachines)
            if (!catalog.TryNode(machine.Name, out _)) catalog.AddNode(machine);
    }

    /// <summary>All machines <see cref="AddWorksTo"/> adds.</summary>
    public static IEnumerable<NetworkNodeDef> WorksMachines => WorksBoilers.Select(b => b.Fires).Concat(WorksEngines).Append(Generator("great_generator", 400)).Concat(Belts).Append(ExhaustHead());

    /// <summary>The open end of an exhaust pipe, up on the roof: the steam of an engine goes straight out by it into the cell above, however short the pipe is. An engine without a condenser wants one.</summary>
    public static NetworkNodeDef ExhaustHead(string name = "exhaust_head", int rate = 1000) =>
        new(name, 0, NetworkPortDef.Through(Steam), NetworkPortDef.Vent(Steam, new(0, 1, 0))) { Link = new(rate) { OpenEnd = true } };

    /// <summary>A chimney at the end of a flue, which comes from the left. Its opening is the damper that all its fires share.</summary>
    public static NetworkNodeDef Chimney(string name, int height, int draws) =>
        new(name, 0, NetworkPortDef.In(Heat, 1) with { Kind = Flue.Name, Offset = new(-1, 0, 0) }) { Chimney = new(0) { Height = height, Draws = draws } };

    /// <summary>A fan beside a flue, on its left: it helps the chimney, also a cold one. By a shaft or a wire in its cell.</summary>
    public static NetworkNodeDef FlueFan(string name = "flue_fan", string drive = Rotation, int maxCycles = 2, int pulls = 150) =>
        new(name, maxCycles, NetworkPortDef.In(drive, 1), NetworkPortDef.In(Heat, 1) with { Kind = Flue.Name, Offset = new(-1, 0, 0) }) { Rises = 30, Falls = 50, Chimney = new(1) { Pulls = pulls } };

    /// <summary>A steam jet in the foot of the chimney: simple, strong, and hungry for steam, which comes from in front.</summary>
    public static NetworkNodeDef SteamJet(string name = "steam_jet", int maxCycles = 1, int pulls = 150) =>
        new(name, maxCycles, NetworkPortDef.In(Steam, 1) with { Offset = new(0, 0, -1), From = 50 }, NetworkPortDef.In(Heat, 1) with { Kind = Flue.Name, Offset = new(-1, 0, 0) }) { Rises = 10, Falls = 10, Chimney = new(1) { Pulls = pulls } };

    /// <summary>
    /// An economiser: iron tubes in the flue on its left that warm the feed water in the pipe on its right. Coal for nothing, but the chimney gets colder and draws less.
    /// </summary>
    public static NetworkNodeDef Economiser(string name = "economiser", int rate = 70) =>
        new(name, 0, NetworkPortDef.Through(Heat, new(-1, 0, 0)) with { Kind = Flue.Name }, NetworkPortDef.Through(Heat, new(1, 0, 0)) with { Kind = WaterPipe.Name }) { Link = new(rate) { OneWay = true, Holds = 95 } };

    /// <summary>A superheater: the same for the steam in the pipe on its right, so that it comes hot and dry to the engine.</summary>
    public static NetworkNodeDef Superheater(string name = "superheater", int rate = 100) =>
        new(name, 0, NetworkPortDef.Through(Heat, new(-1, 0, 0)) with { Kind = Flue.Name }, NetworkPortDef.Through(Heat, new(1, 0, 0)) with { Kind = SteamPipe.Name }) { Link = new(rate) { OneWay = true, Holds = 330 } };

    // ---- turning steam into work ----

    /// <summary>
    /// A steam engine: steam from the left, the shaft on the right, what is left of the steam goes up (into a pipe, or into the open if
    /// <paramref name="exhaustToWorld"/>). Begins to turn at <paramref name="from"/> and gives its best from
    /// <paramref name="full"/> on. Up to speed in 5 s, and 10 to run down. By itself it stops pushing at <paramref name="upTo"/> turns; set
    /// above what the shaft stands, it needs a governor: a control on its opening.
    /// </summary>
    public static NetworkNodeDef Engine(string name = "engine", int maxCycles = 4, int from = 100, int full = 500, int upTo = 330, bool exhaustToWorld = false) =>
        new(name, maxCycles,
            NetworkPortDef.In(Steam, 8) with { Offset = new(-1, 0, 0), From = from, Full = full },
            NetworkPortDef.Out(Rotation, 20) with { Offset = new(1, 0, 0), UpTo = upTo, Flywheel = 4000 },
            (exhaustToWorld ? NetworkPortDef.Outlet(Steam, 8) : NetworkPortDef.Out(Steam, 8) with { UpTo = from }) with { Offset = new(0, 1, 0) })
        { UsesHeat = 40, Rises = 50, Falls = 100 };

    /// <summary>
    /// An engine whose work depends on the pressure behind it as well: with its exhaust in the open it does as well as it can with what the boiler gives, and with a good vacuum there
    /// (<see cref="ExhaustPipe"/>, <see cref="SurfaceCondenser"/>, <see cref="AirPump"/>) it makes a third to a half more of the same steam. Ports as <see cref="Engine"/>.
    /// </summary>
    /// <param name="quality">How much it gets of what would be possible at best, 0-1000: better valves, more cylinders.</param>
    /// <param name="leastBehind">The emptiest that is still of use to it; 50 for one with pistons, 3 for a turbine.</param>
    public static NetworkNodeDef ExpansionEngine(string name = "condensing_engine", int maxCycles = 4, int from = 60, int full = 350, int quality = 600, int leastBehind = 50)
    {
        var engine = Engine(name, maxCycles, from, full) with { UsesHeat = 80, Expansion = new(0, 1, 2) { Quality = quality, LeastBehind = leastBehind, Span = leastBehind < 20 ? 0 : OneCylinder } };
        return engine.With(1, engine.Ports[1] with { Amount = 40 }).With(2, engine.Ports[2] with { UpTo = 60 });
    }

    /// <summary>A turbine that lives by the vacuum behind it: every bit more is worth having.</summary>
    public static NetworkNodeDef ExpansionTurbine(string name = "condensing_turbine", int maxCycles = 8, int quality = 700)
    {
        var turbine = ExpansionEngine(name, maxCycles, 300, 900, quality, 3) with { UsesHeat = 120, Rises = 200, Falls = 400 };
        return turbine.With(1, turbine.Ports[1] with { Amount = 60, Flywheel = 12_000 });
    }

    /// <summary>The same as a turbine: more for the steam, but only at high pressure, and slow to get going (20 s) and to stop (40 s).</summary>
    public static NetworkNodeDef Turbine(string name = "turbine", int maxCycles = 8, bool exhaustToWorld = false) =>
        new(name, maxCycles,
            NetworkPortDef.In(Steam, 8) with { Offset = new(-1, 0, 0), From = 400, Full = 900 },
            NetworkPortDef.Out(Rotation, 32) with { Offset = new(1, 0, 0), UpTo = 330, Flywheel = 12_000 },
            (exhaustToWorld ? NetworkPortDef.Outlet(Steam, 8) : NetworkPortDef.Out(Steam, 8) with { UpTo = 100 }) with { Offset = new(0, 1, 0) })
        { UsesHeat = 64, Rises = 200, Falls = 400 };

    /// <summary>Makes power from the shaft in its cell, from 200 turns on and in full from 280; the wire is in its cell too.</summary>
    public static NetworkNodeDef Generator(string name = "generator", int maxCycles = 40) =>
        new(name, maxCycles, NetworkPortDef.In(Rotation, 1) with { From = 200, Full = 280 }, NetworkPortDef.Out(Power, 1));

    /// <summary>
    /// What a hoist takes its force from (<see cref="HoistSpec.Node"/>): on the shaft in its cell, from 100 turns on and in full from 280. A cycle lifts
    /// <see cref="HoistSim.UnitLifts"/>; it asks only for what the hoist needs at the moment, and for nothing while that stands. <paramref name="maxCycles"/> is how strong
    /// it is: with more on the rope than that lifts at full speed it goes slower. With <see cref="Power"/> as its <paramref name="drive"/> it is an electric one.
    /// </summary>
    public static NetworkNodeDef Winch(string name = "winch", string drive = Rotation, int maxCycles = 8) =>
        drive == Rotation ? NetworkNodeDef.Load(name, drive, maxCycles, from: 100, full: 280) : NetworkNodeDef.Load(name, drive, maxCycles);

    // ---- moving water ----

    /// <summary>
    /// A pump: from the left to the right, against at most <paramref name="upTo"/>. Driven by <paramref name="drive"/> in its own cell;
    /// null for one worked by hand, with its opening. Takes water out of anything that holds it, so also the
    /// condensate out of a steam pipe, and gives it into a boiler as well.
    /// </summary>
    public static NetworkNodeDef Pump(string name = "pump", string? drive = Rotation, int maxCycles = 8, int upTo = 1100)
    {
        var from = NetworkPortDef.In(Water, 1) with { Offset = new(-1, 0, 0) };
        var to = NetworkPortDef.Out(Water, 1) with { Offset = new(1, 0, 0), UpTo = upTo };
        return drive == null ? new(name, maxCycles, from, to) : new(name, maxCycles, from, to, NetworkPortDef.In(drive, 1));
    }

    /// <summary>
    /// A steam pump, the kind that stands in the corner of every boiler house and beats: steam from in front, water from the left to the right, the spent steam goes
    /// up in puffs. It needs no shaft, and nothing sets its speed: slow when the steam is weak or the boiler it feeds strong, and racing when
    /// no water comes. Its opening is its steam valve. Ten cycles are a stroke (<see cref="SteamPumpStroke"/>), about one a second in good order.
    /// </summary>
    public static NetworkNodeDef SteamPump(string name = "steam_pump", int maxCycles = 2) =>
        new(name, maxCycles,
            NetworkPortDef.In(Steam, 1) with { Offset = new(0, 0, -1), From = 30, Capacity = 4 },
            NetworkPortDef.In(Water, 4) with { Offset = new(-1, 0, 0), Capacity = 40 },
            NetworkPortDef.Out(Water, 4) with { Offset = new(1, 0, 0), UpTo = 1100 },
            NetworkPortDef.Outlet(Steam, 1) with { Offset = new(0, 1, 0), Capacity = 8 })
        { Ram = new(0, 1, 2), UsesHeat = 4, Rises = 15, Falls = 15 };
    public const int SteamPumpStroke = 10;

    /// <summary>Takes water out of the world in the cell below it and lifts it into the pipe in its own.</summary>
    public static NetworkNodeDef Well(string name = "well", int maxCycles = 8, int upTo = 200) =>
        new(name, maxCycles, NetworkPortDef.Intake(Water, 1) with { Offset = new(0, -1, 0) }, NetworkPortDef.Out(Water, 1) with { UpTo = upTo });

    /// <summary>A tap: water out of the pipe in its cell into the world in front of it.</summary>
    public static NetworkNodeDef Tap(string name = "tap", int maxCycles = 8) =>
        new(name, maxCycles, NetworkPortDef.In(Water, 1), NetworkPortDef.Outlet(Water, 1) with { Offset = new(0, 0, -1) });

    // ---- getting rid of heat ----

    /// <summary>
    /// A condenser: passes heat from the steam on the left to the water on the right, up to 95 °C there. The two
    /// never mix; the steam becomes water in its own pipe, from where a <see cref="Pump"/> takes it.
    /// </summary>
    public static NetworkNodeDef Condenser(string name = "condenser", int rate = 600) =>
        new(name, 0, NetworkPortDef.Through(Heat, new(-1, 0, 0)), NetworkPortDef.Through(Heat, new(1, 0, 0))) { Link = new(rate) { OneWay = true, Holds = 95 } };

    /// <summary>A large condenser for the exhaust of an engine. The steam goes to water in the <see cref="ExhaustPipe"/> on its left; the colder the water on its right, the emptier it gets there.</summary>
    public static NetworkNodeDef SurfaceCondenser(string name = "surface_condenser", int rate = 5000) => Condenser(name, rate);

    /// <summary>
    /// An air pump: draws condensate and air out of the condenser on its left and gives the water, still warm, to the pipe on its right. Without it air gathers, and the vacuum is gone in a minute or two.
    /// </summary>
    public static NetworkNodeDef AirPump(string name = "air_pump", string drive = Rotation, int maxCycles = 8) =>
        new(name, maxCycles,
            NetworkPortDef.In(Water, 1) with { Offset = new(-1, 0, 0), Lifts = 100 },
            NetworkPortDef.Out(Water, 1) with { Offset = new(1, 0, 0), UpTo = 200 },
            NetworkPortDef.In(drive, 1)) { AirPump = new(0, 1, 1) };

    /// <summary>A cooling tower: warm water from the left comes out cooler on the right. Needs the open sky above it.</summary>
    public static NetworkNodeDef CoolingTower(string name = "cooling_tower", int maxCycles = 40) =>
        new(name, maxCycles, NetworkPortDef.In(Water, 1) with { Offset = new(-1, 0, 0) }, NetworkPortDef.Out(Water, 1) with { Offset = new(1, 0, 0), UpTo = 300 }) { Cools = 60 };

    // ---- valves ----

    /// <summary>A valve between what is on its left and what is on its right. How far it is open is its opening.</summary>
    public static NetworkNodeDef Valve(string name, string medium, int rate, bool oneWay = false) =>
        new(name, 0, NetworkPortDef.Through(medium, new(-1, 0, 0)), NetworkPortDef.Through(medium, new(1, 0, 0))) { Link = new(rate) { OneWay = oneWay } };

    /// <summary>Lets through from left to right only as long as there is less than <paramref name="holds"/> on the right.</summary>
    public static NetworkNodeDef ReducingValve(string name, string medium, int rate, int holds) =>
        new(name, 0, NetworkPortDef.Through(medium, new(-1, 0, 0)), NetworkPortDef.Through(medium, new(1, 0, 0))) { Link = new(rate) { OneWay = true, Holds = holds } };

    /// <summary>Joins two kinds of segment that share its cell: a thin pipe to a thick one, a radiator to its pipe.</summary>
    public static NetworkNodeDef Fitting(string name, string medium, string kindA, string kindB, int rate) =>
        new(name, 0, NetworkPortDef.Through(medium) with { Kind = kindA }, NetworkPortDef.Through(medium) with { Kind = kindB }) { Link = new(rate) };

    /// <summary>A safety valve on the steam in its cell: blows into the cell above from <paramref name="opensAt"/> until it is down to <paramref name="shutsAt"/>.
    /// One is enough for one firebox (which makes about 15 of steam a step); a bigger boiler needs several.</summary>
    public static NetworkNodeDef SafetyValve(string name = "safety_valve", int opensAt = 850, int shutsAt = 750, int rate = 30) =>
        new(name, 0, NetworkPortDef.Through(Steam), NetworkPortDef.Vent(Steam, new(0, 1, 0))) { Link = new(rate) { OpensAt = opensAt, ShutsAt = shutsAt } };

    /// <summary>A whistle (or a blow-off): lets steam into the cell above while it is open. Set its opening to 0 to begin with; it sounds while <see cref="NetworkNode.Flow"/> of port 0 is not 0.</summary>
    public static NetworkNodeDef Whistle(string name = "whistle", int rate = 6) =>
        new(name, 0, NetworkPortDef.Through(Steam), NetworkPortDef.Vent(Steam, new(0, 1, 0))) { Link = new(rate) };

    // ---- shafts ----

    /// <summary>A clutch between the shafts left and right: its opening is how firmly it grips.</summary>
    public static NetworkNodeDef Clutch(string name = "clutch", int rate = 400) => Gearbox(name, 1, 1, rate);

    /// <summary>A gearbox: the shaft on the right turns <paramref name="to"/> times for <paramref name="from"/> turns of the one on the left.</summary>
    public static NetworkNodeDef Gearbox(string name, int to, int from, int rate = 400) =>
        new(name, 0, NetworkPortDef.Through(Rotation, new(-1, 0, 0)), NetworkPortDef.Through(Rotation, new(1, 0, 0))) { Link = new(rate) { GearTo = to, GearFrom = from } };

    /// <summary>
    /// Adds the substance, the kinds and one of each machine to a catalog, leaving out names it has
    /// already: put your own "boiler" in first to have that one. Fuel, ash, smoke, water and steam are the materials of those names.
    /// </summary>
    public static void AddTo(NetworkCatalog catalog)
    {
        foreach (string medium in new[] { Water, Steam, "coal", "ash", "smoke" })
            if (!catalog.HasMedium(medium)) catalog.AddMedium(new(medium) { Material = medium });
        if (!catalog.HasSubstance(Water)) catalog.AddSubstance(SubstanceDef.Water);
        foreach (var kind in new[] { WaterPipe, ThinWaterPipe, Tank, SteamPipe, WrappedSteamPipe, Radiator, Boiler, Shaft, Wire })
        {
            if (catalog.TryKindId(kind.Name, out _)) continue;
            // Around a steam pipe of the game's own there is wrapping of its own.
            bool own = kind.VariantOf != null && !NetworkCatalog.CanVary(kind, catalog.Kinds[catalog.KindId(kind.VariantOf)]);
            catalog.AddKind(own ? catalog.Kinds[catalog.KindId(kind.VariantOf!)] with { Name = kind.Name, HeatLoss = kind.HeatLoss, VariantOf = kind.VariantOf } : kind);
        }
        foreach (var machine in Machines)
            if (!catalog.TryNode(machine.Name, out _)) catalog.AddNode(machine);
    }

    /// <summary>
    /// Adds what a plant with a vacuum needs, on top of <see cref="AddTo"/>: the <see cref="ExhaustPipe"/> and the <see cref="CondensingMachines"/>. By itself, because
    /// every save names all kinds of pipe there are.
    /// </summary>
    public static void AddCondensingTo(NetworkCatalog catalog)
    {
        AddTo(catalog);
        if (!catalog.TryKindId(ExhaustPipe.Name, out _)) catalog.AddKind(ExhaustPipe);
        foreach (var machine in CondensingMachines)
            if (!catalog.TryNode(machine.Name, out _)) catalog.AddNode(machine);
    }

    /// <summary>Adds what a plant with real fires needs, on top of <see cref="AddTo"/>: the <see cref="Flue"/> and the <see cref="DraughtMachines"/>. By itself for the same reason.</summary>
    public static void AddDraughtTo(NetworkCatalog catalog)
    {
        AddTo(catalog);
        if (!catalog.HasSubstance(FlueGas.Name)) catalog.AddSubstance(FlueGas);
        if (!catalog.TryKindId(Flue.Name, out _)) catalog.AddKind(Flue);
        foreach (var machine in DraughtMachines)
            if (!catalog.TryNode(machine.Name, out _)) catalog.AddNode(machine);
    }

    /// <summary>Adds what hoists are driven by, on top of <see cref="AddTo"/>: the <see cref="HoistMachines"/>. By itself, for games that have hoists.</summary>
    public static void AddHoistsTo(NetworkCatalog catalog)
    {
        AddTo(catalog);
        foreach (var machine in HoistMachines)
            if (!catalog.TryNode(machine.Name, out _)) catalog.AddNode(machine);
    }

    /// <summary>The machines <see cref="AddHoistsTo"/> adds.</summary>
    public static readonly IReadOnlyList<NetworkNodeDef> HoistMachines = new[] { Winch(), Winch("electric_winch", Power) };

    /// <summary>The machines <see cref="AddDraughtTo"/> adds. A short chimney serves one furnace, a chimney four to six, a tall one twenty.</summary>
    public static readonly IReadOnlyList<NetworkNodeDef> DraughtMachines = new[]
    {
        Furnace(), Chimney("short_chimney", 4, 6_400), Chimney("chimney", 9, 16_000), Chimney("tall_chimney", 16, 40_000),
        FlueFan(), FlueFan("electric_flue_fan", Power), SteamJet(), Economiser(), Superheater(),
    };

    /// <summary>The machines <see cref="AddCondensingTo"/> adds.</summary>
    public static readonly IReadOnlyList<NetworkNodeDef> CondensingMachines = new[]
        { ExpansionEngine(), ExpansionTurbine(), SurfaceCondenser(), AirPump(), AirPump("electric_air_pump", Power) };

    /// <summary>The machines <see cref="AddTo"/> adds.</summary>
    public static readonly IReadOnlyList<NetworkNodeDef> Machines = new[]
    {
        Firebox(), ElectricHeater(), Engine(), Engine("open_engine", exhaustToWorld: true), Turbine(), Generator(),
        Pump(), Pump("electric_pump", Power), Pump("hand_pump", null, 3, 400), SteamPump(), Well(), Tap(), Condenser(), CoolingTower(),
        Valve("steam_valve", Steam, 200), Valve("water_valve", Water, 40), Valve("one_way_valve", Water, 40, oneWay: true),
        ReducingValve("reducing_valve", Steam, 200, 200), Fitting("radiator_valve", Steam, "steam_pipe", "radiator", 20),
        Fitting("thin_fitting", Water, "water_pipe", "thin_water_pipe", 40),
        new NetworkNodeDef("steam_trap", 0, NetworkPortDef.Through(Water, new(-1, 0, 0)), NetworkPortDef.Vent(Water, new(1, 0, 0))) { Link = new(8) },
        SafetyValve(), Whistle(), Clutch(), Gearbox("gearbox_up", 2, 1), Gearbox("gearbox_down", 1, 2),
    };
}
