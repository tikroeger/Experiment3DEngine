namespace Sim;

/// <summary>The six sides of a cell a network segment can connect through.</summary>
[Flags]
public enum NetworkSides : byte
{
    None = 0,
    XPos = 1,
    XNeg = 2,
    YPos = 4,
    YNeg = 8,
    ZPos = 16,
    ZNeg = 32,
    All = 63,
    /// <summary>A straight run along X, Y or Z.</summary>
    AlongX = XPos | XNeg,
    AlongY = YPos | YNeg,
    AlongZ = ZPos | ZNeg,
}

/// <summary>
/// Something a network carries: water, steam, heat, rotation, electricity.
/// Amounts are whole units; what a unit means is up to the game.
/// </summary>
public sealed record NetworkMediumDef(string Name)
{
    /// <summary>
    /// Name of the material this medium is in the cell world, if any; intakes, outlets and
    /// leaks then move the real thing. A granular or liquid material ("water") lives in the
    /// fill layer, one unit being 1/255 of a cell; a gas ("steam", "smoke") lives in the gas
    /// layer, one unit being one unit of concentration.
    /// </summary>
    public string? Material { get; init; }
}

/// <summary>A kind of network piece: steam pipe, water pipe, wire, shaft, belt.</summary>
public sealed record NetworkKindDef(string Name, string Medium)
{
    /// <summary>Most units a network of this kind hands over per step; 0 = no limit.</summary>
    public int Capacity { get; init; }
    /// <summary>
    /// Units one segment holds. Pipes have volume, so a network buffers and has a level;
    /// wires and shafts have 0 and pass on only what is used in the same step.
    /// </summary>
    public int VolumePerCell { get; init; }
    /// <summary>
    /// Name of a kind added before that this is another make of: the same pipe wrapped up. The two join and are one
    /// network, a cell has room for one of them, and whoever asks for either at a cell finds the one that is there. They may differ only in
    /// <see cref="HeatLoss"/> and <see cref="StandsBlast"/>, which count for each segment by itself; everything else belongs to the network as a whole.
    /// </summary>
    public string? VariantOf { get; init; }
    /// <summary>Loss per segment per step in 1/1000 unit, charged while something is being drawn.</summary>
    public int LossPerCell { get; init; }
    /// <summary>Units per step that escape through each open end left by a destroyed segment; 0 = this kind does not leak.</summary>
    public int LeakRate { get; init; }
    /// <summary>True if segments may sit inside full solids (wires in a wall). Otherwise a solid placed in the cell destroys them.</summary>
    public bool Embedded { get; init; }

    // ---- temperature and pressure; see DESIGN.md, section 29 ----

    /// <summary>
    /// The substance (<see cref="SubstanceDef"/>, by name) it holds as liquid and gas, with a
    /// temperature and a pressure. <see cref="Medium"/> is then the form it is meant for: a
    /// kind for the liquid keeps a cushion of air, so that its pressure rises as it fills; one
    /// for the gas (steam pipes, boilers) lets the air out. <see cref="VolumePerCell"/> is the
    /// room in it, in units of liquid. Null, the default: only an amount, as ever.
    /// </summary>
    public string? Substance { get; init; }
    /// <summary>
    /// For a gas: a tight pipe that can be emptier than the air around it. It then has air in it until steam blows that out or an air pump draws it off
    /// (<see cref="NetworkNodeDef.AirPump"/>), its readings go below 0, down to -100, and what is open lets air in instead of steam out.
    /// </summary>
    public bool HoldsVacuum { get; init; }
    /// <summary>What gets in through the joints of a segment when it is quite empty: air at 1 bar, in 1/1000 of a unit of volume a step. In proportion with less of a vacuum.</summary>
    public int AirLeak { get; init; }
    /// <summary>
    /// A flue: what goes through it is air and smoke, driven by chimneys and fans (<see cref="NetworkNodeDef.Chimney"/>) and let in by fires (<see cref="NetworkNodeDef.Fire"/>).
    /// It has a heat and a temperature and no content. <see cref="LeakRate"/> is then the cold air each torn end lets in at a good draught, in 1/1000 of a unit a step.
    /// </summary>
    public bool IsFlue { get; init; }
    /// <summary>An open tank: the liquid in it is under no pressure but that of its height.</summary>
    public bool OpenTop { get; init; }
    /// <summary>
    /// How well heat passes between what is in it and the cell it runs through, 0 to 64: the
    /// share in 1/256 of the difference that the cell warms by per step. A bare pipe has about 4,
    /// a well wrapped one 1, a radiator 16. Beyond 16 each more counts for a quarter: 64 is not quite twice 16. 0 keeps all heat in.
    /// </summary>
    public int HeatLoss { get; init; }
    /// <summary>What the walls of a segment are worth in heat, as so many units of liquid: a boiler of thick iron stays hot when it has run dry.</summary>
    public int Shell { get; init; }
    /// <summary>
    /// The pressure it stands, in hundredths of a bar above that of the air; for a shaft
    /// (<see cref="RatedSpeed"/>) the speed. Beyond it the weakest segment wears and at last
    /// bursts. 0 stands everything.
    /// </summary>
    public int Stands { get; init; }
    /// <summary>The temperature in °C beyond which it wears, a boiler run dry for instance; 0 for none.</summary>
    public int StandsHeat { get; init; }
    /// <summary>Freezing through does it no harm. Otherwise ice breaks it if it is at least half full.</summary>
    public bool StandsFrost { get; init; }
    /// <summary>
    /// Power of the explosion (<see cref="StructureSim.Explode"/>) when it bursts at the pressure
    /// it stands; more pressure, more power. All that is in it then comes out at once. 0, the
    /// default: it only tears open.
    /// </summary>
    public int Blast { get; init; }
    public int BlastRadius { get; init; } = 3;
    /// <summary>
    /// The strength of an explosion nearby (<see cref="StructureSim.Explode"/>, whoever caused it) that breaks
    /// a segment that is whole; less wears it in proportion. For any kind, also without a substance. 0, the default: blasts do it no harm.
    /// </summary>
    public int StandsBlast { get; init; }

    /// <summary>
    /// A shaft with momentum: its content is energy, and it turns at this speed (in whatever unit
    /// the game likes, turns a minute for instance) when each segment holds <see cref="VolumePerCell"/>.
    /// Four times the energy is twice the speed. 0, the default: only an amount, as ever.
    /// </summary>
    public int RatedSpeed { get; init; }
    /// <summary>A shaft with momentum: share of its energy that friction takes per step, in 1/10000.</summary>
    public int Friction { get; init; }
}

public enum NetworkPortRole : byte
{
    /// <summary>Takes the medium in; a cycle of the node uses up <see cref="NetworkPortDef.Amount"/>.</summary>
    Input,
    /// <summary>Gives the medium out; a cycle of the node makes <see cref="NetworkPortDef.Amount"/>.</summary>
    Output,
    /// <summary>Holds up to <see cref="NetworkPortDef.Amount"/>: charged from surplus, drawn on in a shortage.</summary>
    Storage,
    /// <summary>One of the two ends of a <see cref="NetworkNodeDef.Link"/>: what flows there passes straight through.</summary>
    Through,
}

/// <summary>One connection of a node, and its line in the node's recipe.</summary>
public sealed record NetworkPortDef(NetworkPortRole Role, string Medium, int Amount)
{
    /// <summary>Buffer size of an input or output; 0 = one step's worth at full speed.</summary>
    public int Capacity { get; init; }
    /// <summary>Most units exchanged per step with the network or the world; 0 = no limit.</summary>
    public int MaxRate { get; init; }
    /// <summary>
    /// False: plugs into a segment carrying <see cref="Medium"/> in the port's cell.
    /// True: exchanges with the cell world through <see cref="INetworkEnvironment"/> (intake, outlet, heater).
    /// </summary>
    public bool World { get; init; }
    /// <summary>The port's cell relative to the node's cell.</summary>
    public Int3 Offset { get; init; }

    /// <summary>Plugs only into segments of this kind; null takes the first kind that carries the medium.</summary>
    public string? Kind { get; init; }
    /// <summary>
    /// The reading of its network an input needs to get anything at all: pressure in hundredths of
    /// a bar at the height of the port, the speed of a shaft, or °C for a port that takes heat out of a pipe.
    /// Counts only for kinds with a <see cref="NetworkKindDef.Substance"/> or a <see cref="NetworkKindDef.RatedSpeed"/>, like the next three.
    /// </summary>
    public int From { get; init; }
    /// <summary>The reading at which an input gets all it asks for; in between, its share. 0, or no more than <see cref="From"/>: all of it at once.</summary>
    public int Full { get; init; }
    /// <summary>An input for liquid: by how much below <see cref="From"/> the reading may be. A pump that sucks gets water out of a condenser, where there is less than no pressure.</summary>
    public int Lifts { get; init; }
    /// <summary>The reading an output can push against: what a pump reaches, how fast an engine turns, how hot a fire makes it. 0: water and steam as far as the pipe stands without creaking, heat without a limit, a shaft its rated speed.</summary>
    public int UpTo { get; init; }
    /// <summary>On a shaft: a flywheel that holds this much energy at the rated speed.</summary>
    public int Flywheel { get; init; }

    public static NetworkPortDef Through(string medium, Int3 offset = default) => new(NetworkPortRole.Through, medium, 1) { Offset = offset };
    /// <summary>The end of a link that lets out into the cell world.</summary>
    public static NetworkPortDef Vent(string medium, Int3 offset = default) => new(NetworkPortRole.Through, medium, 1) { Offset = offset, World = true };
    public static NetworkPortDef In(string medium, int perCycle) => new(NetworkPortRole.Input, medium, perCycle);
    public static NetworkPortDef Out(string medium, int perCycle) => new(NetworkPortRole.Output, medium, perCycle);
    public static NetworkPortDef Store(string medium, int capacity, int maxRate = 0) =>
        new(NetworkPortRole.Storage, medium, capacity) { MaxRate = maxRate };
    /// <summary>Takes the medium out of the cell world.</summary>
    public static NetworkPortDef Intake(string medium, int perCycle) => new(NetworkPortRole.Input, medium, perCycle) { World = true };
    /// <summary>Puts the medium into the cell world.</summary>
    public static NetworkPortDef Outlet(string medium, int perCycle) => new(NetworkPortRole.Output, medium, perCycle) { World = true };
}

/// <summary>
/// What makes a node a passage between two networks, or from a network into the world: a valve,
/// a one-way valve, a safety valve, a clutch. What passes is driven by the difference in
/// pressure (heat: in temperature; shafts: in speed) and never more than evens it out.
/// </summary>
public sealed record NetworkLinkDef(int Rate)
{
    /// <summary>Units per step, wide open, at a difference of 1 bar and more; heat per 100 °C; energy of a shaft.</summary>
    public int Rate { get; init; } = Rate > 0 ? Rate : throw new ArgumentOutOfRangeException(nameof(Rate));
    /// <summary>Lets nothing back from the second port to the first.</summary>
    public bool OneWay { get; init; }
    /// <summary>A safety valve: blows once the first port has this reading, until it is down to <see cref="ShutsAt"/>. 0: always passable.</summary>
    public int OpensAt { get; init; }
    public int ShutsAt { get; init; }
    /// <summary>A reducing valve: lets nothing through once the second port has this reading. 0: no such limit.</summary>
    public int Holds { get; init; }
    /// <summary>Between shafts: the second turns this many times for <see cref="GearFrom"/> turns of the first.</summary>
    public int GearTo { get; init; } = 1;
    public int GearFrom { get; init; } = 1;
    /// <summary>
    /// A belt, not teeth: it holds by friction. <see cref="Rate"/> is what it carries at the rated speed of its shaft, at half the speed half of that. Asked for more it slips
    /// (<see cref="NetworkNode.Slips"/>): the shaft behind it falls back, and what the speeds then differ by is lost.
    /// </summary>
    public bool Slips { get; init; }
    /// <summary>
    /// The open end of a pipe for gas, with its second port in the world: what machines push into the pipe goes straight out there, up to <see cref="Rate"/>, however little the pipe holds.
    /// Without it a machine can push no more a step than fits into the pipe, and a very short one chokes it.
    /// </summary>
    public bool OpenEnd { get; init; }
}

/// <summary>
/// What makes a node a pump with a steam cylinder of its own: the pressure on one port pushes liquid from another into a third. Nothing sets its speed but
/// what it has to do: it slows down as the drive gets weak or the pressure it works against grows, stands when that is too much, and
/// races when nothing comes for it to pump (<see cref="NetworkNode.RunsEmpty"/>), which is no use to anybody and costs as much steam.
/// The recipe's amounts are those of a full stroke; with less in the chamber it moves less. Its chamber is the buffer of <paramref name="In"/>: a few steps' worth.
/// </summary>
/// <param name="Drive">The port that drives it, an input.</param>
/// <param name="In">The port the liquid comes in by, an input, which it also runs without.</param>
/// <param name="Out">The port it is pushed out by.</param>
public sealed record NetworkRamDef(int Drive, int In, int Out)
{
    /// <summary>The pressure it can push against, as a share of that which drives it: how much larger the steam piston is than the water piston, 1000 being the same.</summary>
    public int Ratio { get; init; } = 1500;
    /// <summary>The reading of the drive from which it goes as fast as it can; below in proportion.</summary>
    public int Full { get; init; } = 400;
    /// <summary>How fast it goes when it pumps against nothing, as a share of how fast it races when empty.</summary>
    public int Loaded { get; init; } = 600;
}

/// <summary>
/// What makes a node a pump that keeps a condenser empty: with every cycle it draws liquid and air out of the same pipe, whichever comes, and
/// goes on when there is none of either. The liquid keeps its heat. What drives it is an ordinary port.
/// </summary>
/// <param name="In">The port it draws by, an input for liquid.</param>
/// <param name="Out">The port the liquid goes out by, as much of it.</param>
/// <param name="Air">Units of volume it empties of air with a cycle. The thinner the air, the less there is in them.</param>
public sealed record NetworkAirPumpDef(int In, int Out, int Air);

/// <summary>
/// What makes a node an engine that lives by the fall of its steam: how much of the heat becomes work follows from the pressure it comes at and the pressure behind the engine,
/// as in nature. The recipe says the most a cycle can make, and by <see cref="NetworkNodeDef.UsesHeat"/> what that costs in heat; it makes less
/// with weak steam or much behind it, and takes that much less heat.
/// </summary>
/// <param name="Steam">The port the gas comes in by.</param>
/// <param name="Work">The port the work goes out by.</param>
/// <param name="Exhaust">The port the gas goes out by.</param>
public sealed record NetworkExpansionDef(int Steam, int Work, int Exhaust)
{
    /// <summary>How much it gets of what would be possible at best, 0-1000.</summary>
    public int Quality { get; init; } = 500;
    /// <summary>The pressure behind it, with nothing being 0 and ordinary air 100, below which it gains nothing more: a piston has no use for steam that thin, a turbine has.</summary>
    public int LeastBehind { get; init; } = 50;
    /// <summary>
    /// Over how many degrees the steam can fall in it, from boiling at the pressure before it to boiling at the one behind it; of what is beyond only half is of use. One cylinder that
    /// goes from very hot to very cold in every stroke wets its own walls; two or three in a row share the fall. 0 for no limit, as in a turbine.
    /// </summary>
    public int Span { get; init; }
    /// <summary>When it is to give less than it could, its steam is throttled, and so weaker: it needs more of it for the same work than an engine that lets in less at full pressure.</summary>
    public bool Throttled { get; init; }
}

/// <summary>
/// What makes a node a fire that needs air. It gets that through a flue; how much, as a share of what it needs, is <see cref="NetworkNode.Air"/>. With too little it smokes, burns low
/// and wastes coal, and with none to speak of the smoke comes out at its door; with too much it heats the chimney. How far it is open is how strongly it burns and how much air it lets through.
/// </summary>
/// <param name="Heat">The output for what is heated. Its amount is all the heat there is in the fuel of a cycle; what gets there is less.</param>
/// <param name="Flue">An output for heat as well, of kind flue: what goes up the chimney. Its amount means nothing.</param>
/// <param name="Smoke">The output into the room that only smokes when the flue does not take it; -1 for none.</param>
public sealed record NetworkFireDef(int Heat, int Flue, int Smoke = -1)
{
    /// <summary>The air it needs wide open and at full speed, in 1/1000 of a unit of volume a step.</summary>
    public int Air { get; init; } = 3200;
}

/// <summary>What makes a node a chimney, or a fan in a flue: it draws on the flue at one of its ports, an input for heat, of which it takes nothing by itself. Its opening is the damper.</summary>
public sealed record NetworkChimneyDef(int Flue)
{
    /// <summary>In metres: the higher and the hotter, the more it draws. 0: a fan, which helps the chimneys on its flue and does nothing without one.</summary>
    public int Height { get; init; }
    /// <summary>How wide it is: what goes up at a loss of 100, in 1/1000 of a unit a step. Twice that needs four times the draught.</summary>
    public int Draws { get; init; }
    /// <summary>What a fan adds to the draught at full speed, in tenths of a millimetre of water. It needs <see cref="NetworkNodeDef.Rises"/>.</summary>
    public int Pulls { get; init; }
}

/// <summary>
/// A machine as data. Each step it runs up to <see cref="MaxCycles"/> cycles; one cycle
/// takes every input's amount and makes every output's amount, so the ratios are exact.
/// No inputs = producer, no outputs = consumer, only a storage port = tank or battery.
/// </summary>
public sealed record NetworkNodeDef
{
    public NetworkNodeDef(string name, int maxCycles, params NetworkPortDef[] ports)
    {
        if (maxCycles < 0) throw new ArgumentOutOfRangeException(nameof(maxCycles));
        int through = 0;
        foreach (var p in ports)
        {
            if (p.From < 0 || p.Full < 0 || p.UpTo < 0 || p.Flywheel < 0 || p.Lifts < 0) throw new ArgumentException($"Node '{name}': a port with a negative reading");
            if (p.Role == NetworkPortRole.Through) through++;
            if (p.Amount <= 0) throw new ArgumentException($"Node '{name}': port amount must be positive");
            if (p.World && p.Role == NetworkPortRole.Storage) throw new ArgumentException($"Node '{name}': a storage port cannot face the world");
        }
        if (through != 0 && (through != 2 || ports.Length != 2 || ports[0].World)) throw new ArgumentException($"Node '{name}': a link has two ports, both to pass through, and only the second may face the world");
        Name = name;
        MaxCycles = maxCycles;
        Ports = ports;
    }

    public string Name { get; private init; }
    public int MaxCycles { get; }
    public IReadOnlyList<NetworkPortDef> Ports { get; private init; }

    /// <summary>The same node under another name with its ports and heat cell elsewhere: for a machine that is placed turned.</summary>
    internal NetworkNodeDef Relaid(string name, IReadOnlyList<NetworkPortDef> ports, Int3 heatOffset) =>
        this with { Name = name, Ports = ports, HeatOffset = heatOffset };

    /// <summary>The same with another definition for one of its ports.</summary>
    public NetworkNodeDef With(int port, NetworkPortDef def)
    {
        var ports = Ports.ToArray();
        ports[port] = def;
        _ = new NetworkNodeDef(Name, MaxCycles, ports); // refuses what the first one would have
        return this with { Ports = ports };
    }

    /// <summary>Default priority of new nodes: higher is served first in a shortage, and drawn from first as a producer.</summary>
    public int Priority { get; init; }

    /// <summary>
    /// If set, the node only runs while its heat cell is at least this warm, in °C: a boiler
    /// that needs a fire. Without a world it never runs.
    /// </summary>
    public int? NeedsHeat { get; init; }
    /// <summary>
    /// If set, the node is a heat source of this temperature in °C at its heat cell for as long
    /// as it runs, and stops being one when it idles or is removed: a radiator, a furnace.
    /// Several nodes may heat the same cell; it then gets the highest of their temperatures.
    /// Needs <see cref="NetworkSim.Thermal"/>.
    /// </summary>
    public int? HeatsTo { get; init; }
    /// <summary>The heat cell of <see cref="NeedsHeat"/> and <see cref="HeatsTo"/>, relative to the node's cell.</summary>
    public Int3 HeatOffset { get; init; }

    // ---- plants; see DESIGN.md, section 29 ----

    /// <summary>Set: the node is a passage between its two <see cref="NetworkPortRole.Through"/> ports and has no recipe.</summary>
    public NetworkLinkDef? Link { get; init; }
    /// <summary>Steps that <see cref="MaxCycles"/> cycles are spread over: 1 coal in 10 steps. 1 by default.</summary>
    public int Period { get; init; } = 1;
    /// <summary>Steps it takes from standstill to full speed, a fire to burn up or a turbine to get going. 0: at once.</summary>
    public int Rises { get; init; }
    /// <summary>Steps it goes on, ever slower, from full speed after it is throttled or runs out of something. 0: stops at once.</summary>
    public int Falls { get; init; }
    /// <summary>Heat a cycle takes out of the substance passing through (an engine: what became rotation). Less if there is less.</summary>
    public int UsesHeat { get; init; }
    /// <summary>
    /// How much of its heat above the temperature of its heat cell the substance passing through
    /// gives off there, in percent: a cooling tower. Under the open sky it is gone; under a roof it warms the cell, which takes far less.
    /// </summary>
    public int Cools { get; init; }
    /// <summary>
    /// Its inputs ask in each step only for what it is set to use in that step, not for what would fill their buffers. For customers: what they
    /// are short of is then seen in the same step (<see cref="NetworkMeter"/>), and one turned down asks for less at once.
    /// </summary>
    public bool OnDemand { get; init; }

    /// <summary>Set: a pump with a steam cylinder of its own.</summary>
    public NetworkRamDef? Ram { get; init; }
    /// <summary>Set: a pump that draws air as well.</summary>
    public NetworkAirPumpDef? AirPump { get; init; }
    /// <summary>Set: an engine whose work depends on the pressure before and behind it.</summary>
    public NetworkExpansionDef? Expansion { get; init; }
    /// <summary>Set: a fire that needs a flue.</summary>
    public NetworkFireDef? Fire { get; init; }
    /// <summary>Set: a chimney or a fan on a flue.</summary>
    public NetworkChimneyDef? Chimney { get; init; }

    /// <summary>
    /// A customer: something that uses up to so many units of a medium in a step, and as many as its <see cref="NetworkNode.Throttle"/> says at the moment, which a game
    /// sets as often as it likes. Switched off (<see cref="NetworkNode.Enabled"/>) it wants nothing; <see cref="NetworkNode.Priority"/> says who is served first.
    /// </summary>
    /// <param name="from">The reading below which it gets nothing (<see cref="NetworkPortDef.From"/>), and <paramref name="full"/> that from which it gets all.</param>
    public static NetworkNodeDef Load(string name, string medium, int most, int from = 0, int full = 0) =>
        new(name, most, NetworkPortDef.In(medium, 1) with { From = from, Full = full }) { OnDemand = true };

    /// <summary>
    /// The same machine turned clockwise, as seen from above, by quarter turns about its own cell. Named after it with "@1"
    /// to "@3"; a save that names one needs only the original in the catalog.
    /// </summary>
    public NetworkNodeDef Turned(int quarterTurns)
    {
        int turns = ((quarterTurns % 4) + 4) % 4;
        if (turns == 0) return this;
        if (Name.Contains('@')) throw new InvalidOperationException($"'{Name}' is turned already: turn the original");
        var ports = Ports.Select(p => p with { Offset = Turn(p.Offset, turns) }).ToArray();
        return new NetworkNodeDef($"{Name}@{turns}", MaxCycles, ports)
        {
            Priority = Priority, NeedsHeat = NeedsHeat, HeatsTo = HeatsTo, HeatOffset = Turn(HeatOffset, turns),
            Link = Link, Period = Period, Rises = Rises, Falls = Falls, UsesHeat = UsesHeat, Cools = Cools, OnDemand = OnDemand, Ram = Ram, AirPump = AirPump, Expansion = Expansion, Fire = Fire, Chimney = Chimney,
        };
    }

    /// <summary>An offset turned clockwise as seen from above: north (−z) becomes east (+x).</summary>
    internal static Int3 Turn(Int3 o, int turns)
    {
        for (; turns > 0; turns--) o = new Int3(-o.Z, o.Y, o.X);
        return o;
    }
}

/// <summary>What a medium is of a <see cref="SubstanceDef"/>.</summary>
internal enum FluidPart : byte { None, Liquid, Gas, Heat }

/// <summary>The media, segment kinds and node definitions a game uses. Saved by name.</summary>
public sealed class NetworkCatalog
{
    private readonly List<NetworkMediumDef> _mediums = new();
    private readonly List<NetworkKindDef> _kinds = new();
    private readonly List<ushort> _kindMedium = new();
    private readonly List<ushort> _root = new();
    private readonly List<List<ushort>> _kindsOfMedium = new();
    private readonly Dictionary<string, ushort> _mediumByName = new();
    private readonly Dictionary<string, ushort> _kindByName = new();
    private readonly Dictionary<string, NetworkNodeDef> _nodes = new();
    private readonly Dictionary<string, Substance> _substances = new();
    private readonly List<Substance?> _kindSubstance = new();
    private readonly List<(Substance? Of, FluidPart Part)> _mediumPart = new();

    public IReadOnlyList<NetworkMediumDef> Mediums => _mediums;
    public IReadOnlyList<NetworkKindDef> Kinds => _kinds;
    public IReadOnlyCollection<NetworkNodeDef> Nodes => _nodes.Values;

    /// <summary>Is there a kind whose content has a temperature, a pressure or a speed?</summary>
    public bool AnyPhysical { get; private set; }
    /// <summary>Is there a kind that can be emptier than the air around it?</summary>
    internal bool AnyVacuum { get; private set; }
    /// <summary>Is there a kind that draws air?</summary>
    internal bool AnyFlue { get; private set; }
    /// <summary>Is there a kind that explosions harm?</summary>
    internal bool FeelsBlasts { get; private set; }
    /// <summary>Called when the first such kind is added.</summary>
    internal Action? PhysicalAdded;

    /// <summary>
    /// Makes a substance known, before the segment kinds that name it. It takes part only in
    /// those kinds: others that carry its media go on as plain amounts.
    /// </summary>
    public void AddSubstance(SubstanceDef def)
    {
        if (_substances.ContainsKey(def.Name)) throw new ArgumentException($"Substance '{def.Name}' already exists");
        var substance = new Substance(def);
        ushort liquid = MediumId(def.Liquid), gas = MediumId(def.Gas), heat = MediumId(def.Heat);
        if (_mediumPart[liquid].Of != null || _mediumPart[gas].Of != null) throw new ArgumentException($"A medium of '{def.Name}' belongs to another substance");
        _substances[def.Name] = substance;
        _mediumPart[liquid] = (substance, FluidPart.Liquid);
        _mediumPart[gas] = (substance, FluidPart.Gas);
        if (_mediumPart[heat].Part == FluidPart.None) _mediumPart[heat] = (substance, FluidPart.Heat);
    }

    /// <summary>What a medium is of which substance, if of any.</summary>
    internal (Substance? Of, FluidPart Part) PartOf(ushort medium) => _mediumPart[medium];
    internal Substance? SubstanceOf(ushort kind) => _kindSubstance[kind];

    public ushort AddMedium(NetworkMediumDef def)
    {
        if (_mediumByName.ContainsKey(def.Name)) throw new ArgumentException($"Medium '{def.Name}' already exists");
        ushort id = (ushort)_mediums.Count;
        _mediums.Add(def);
        _kindsOfMedium.Add(new List<ushort>());
        _mediumPart.Add((null, FluidPart.None));
        _mediumByName[def.Name] = id;
        return id;
    }

    /// <summary>Adds a segment kind. Its medium is added too if it is not known yet.</summary>
    public ushort AddKind(NetworkKindDef def)
    {
        if (_kindByName.ContainsKey(def.Name)) throw new ArgumentException($"Network kind '{def.Name}' already exists");
        if (def.Capacity < 0 || def.VolumePerCell < 0 || def.LossPerCell < 0 || def.LeakRate < 0)
            throw new ArgumentException($"Network kind '{def.Name}' has a negative parameter");
        if (def.HeatLoss is < 0 or > 64 || def.Shell is < 0 or > 1_000_000 || def.Stands < 0 || def.StandsHeat < 0 || def.StandsBlast < 0 || def.Blast < 0
            || def.BlastRadius is < 1 or > StructureSim.MaxBlastRadius || def.RatedSpeed is < 0 or > 100_000 || def.Friction is < 0 or > 10_000)
            throw new ArgumentException($"Network kind '{def.Name}' has a parameter out of range");
        bool physical = def.Substance != null || def.RatedSpeed > 0;
        if (physical && def.VolumePerCell is < 1 or > 1_000_000) throw new ArgumentException($"Network kind '{def.Name}' needs a volume from 1 to a million");
        if (def.Substance != null && def.RatedSpeed > 0) throw new ArgumentException($"Network kind '{def.Name}' is a pipe or a shaft, not both");
        if (def.AirLeak is < 0 or > 1_000_000 || def.HoldsVacuum && (def.Substance == null || def.OpenTop) || def.AirLeak > 0 && !def.HoldsVacuum)
            throw new ArgumentException($"Network kind '{def.Name}': only a closed pipe with a substance holds a vacuum, and only such a one lets air in");
        if (def.IsFlue && (def.Substance == null || def.HoldsVacuum || def.OpenTop || def.Shell < 1 || def.Stands > 0))
            throw new ArgumentException($"Network kind '{def.Name}': a flue has a substance, for its temperature, and walls that are worth some heat, and it stands every pressure");
        ushort medium = MediumId(def.Medium);
        Substance? substance = null;
        if (def.Substance != null)
        {
            if (!_substances.TryGetValue(def.Substance, out substance)) throw new ArgumentException($"Network kind '{def.Name}': there is no substance '{def.Substance}'; add it first");
            if (_mediumPart[medium].Of != substance || _mediumPart[medium].Part is not (FluidPart.Liquid or FluidPart.Gas))
                throw new ArgumentException($"Network kind '{def.Name}': '{def.Medium}' is not a form of '{def.Substance}'");
            if (def.HoldsVacuum && _mediumPart[medium].Part != FluidPart.Gas) throw new ArgumentException($"Network kind '{def.Name}': only one for a gas holds a vacuum");
        }
        ushort id = (ushort)_kinds.Count, root = id;
        if (def.VariantOf != null)
        {
            if (!_kindByName.TryGetValue(def.VariantOf, out root)) throw new ArgumentException($"Network kind '{def.Name}': there is no kind '{def.VariantOf}'; add it first");
            var of = _kinds[root];
            if (of.VariantOf != null) throw new ArgumentException($"Network kind '{def.Name}': '{of.Name}' is itself a variant of '{of.VariantOf}'; name that");
            if (!CanVary(def, of)) throw new ArgumentException($"Network kind '{def.Name}' differs from '{of.Name}' in more than HeatLoss and StandsBlast, so the two cannot be one network");
        }
        _root.Add(root);
        _kinds.Add(def);
        _kindMedium.Add(medium);
        _kindSubstance.Add(substance);
        _kindsOfMedium[medium].Add(id);
        _kindByName[def.Name] = id;
        FeelsBlasts |= def.StandsBlast > 0;
        AnyVacuum |= def.HoldsVacuum;
        AnyFlue |= def.IsFlue;
        if (physical && !AnyPhysical)
        {
            AnyPhysical = true;
            PhysicalAdded?.Invoke();
        }
        return id;
    }

    /// <summary>Registers a node definition so saves can refer to it by name. Media it names are added if unknown.</summary>
    public NetworkNodeDef AddNode(NetworkNodeDef def)
    {
        if (_nodes.TryGetValue(def.Name, out var old))
        {
            if (!ReferenceEquals(old, def)) throw new ArgumentException($"Node definition '{def.Name}' already exists");
            return def;
        }
        if (def.Ram is { } ram && (Of(ram.Drive) != NetworkPortRole.Input || Of(ram.In) != NetworkPortRole.Input || Of(ram.Out) != NetworkPortRole.Output || ram.Drive == ram.In
            || def.Ports[ram.In].Medium != def.Ports[ram.Out].Medium || def.Ports[ram.In].Amount != def.Ports[ram.Out].Amount || ram.Ratio < 1 || ram.Full < 1 || ram.Loaded is < 1 or > 1000))
            throw new ArgumentException($"Node definition '{def.Name}': a ram has a driving input, another input, and an output of as much of the same");
        if (def.AirPump is { } pump && (def.Ram != null || Of(pump.In) != NetworkPortRole.Input || Of(pump.Out) != NetworkPortRole.Output || pump.Air is < 1 or > 1_000_000
            || def.Ports[pump.In].Medium != def.Ports[pump.Out].Medium || def.Ports[pump.In].Amount != def.Ports[pump.Out].Amount))
            throw new ArgumentException($"Node definition '{def.Name}': an air pump has an input, and an output of as much of the same");
        if (def.Expansion is { } fall && (def.Ram != null || def.AirPump != null || Of(fall.Steam) != NetworkPortRole.Input || Of(fall.Work) != NetworkPortRole.Output || Of(fall.Exhaust) != NetworkPortRole.Output
            || fall.Work == fall.Exhaust || def.Ports[fall.Steam].Medium != def.Ports[fall.Exhaust].Medium || def.UsesHeat < 1 || fall.Quality is < 1 or > 1000 || fall.LeastBehind is < 1 or > 100 || fall.Span is < 0 or > 1000))
            throw new ArgumentException($"Node definition '{def.Name}': an engine has an input for steam, an output for it and another for work, and says what heat the work costs");
        if (def.Fire is { } fire && (def.Ram != null || def.AirPump != null || def.Expansion != null || Of(fire.Heat) != NetworkPortRole.Output || Of(fire.Flue) != NetworkPortRole.Output || fire.Heat == fire.Flue
            || def.Ports[fire.Heat].Medium != def.Ports[fire.Flue].Medium || !FlueAt(fire.Flue) || fire.Air is < 1 or > 1_000_000 || def.Rises < 1
            || fire.Smoke != -1 && (Of(fire.Smoke) != NetworkPortRole.Output || !def.Ports[fire.Smoke].World)))
            throw new ArgumentException($"Node definition '{def.Name}': a fire has an output for heat, another on a flue, perhaps one for smoke into the room, and takes time to burn up");
        if (def.Chimney is { } chimney && (def.Fire != null || def.Ram != null || Of(chimney.Flue) != NetworkPortRole.Input || !FlueAt(chimney.Flue) || chimney.Height is < 0 or > 1000 || chimney.Draws is < 0 or > 100_000_000
            || chimney.Pulls is < 0 or > 10_000 || (chimney.Height > 0) != (chimney.Draws > 0) || (chimney.Height > 0) == (chimney.Pulls > 0) || chimney.Pulls > 0 && (def.MaxCycles < 1 || def.Rises < 1)))
            throw new ArgumentException($"Node definition '{def.Name}': a chimney has an input on a flue, a height and a width; a fan has instead what it pulls, runs, and takes time to get going");
        foreach (var p in def.Ports) MediumId(p.Medium);
        _nodes[def.Name] = def;
        return def;

        NetworkPortRole? Of(int port) => port >= 0 && port < def.Ports.Count ? def.Ports[port].Role : null;
        bool FlueAt(int port) => def.Ports[port] is { World: false, Kind: { } name } && _kindByName.TryGetValue(name, out ushort kind) && _kinds[kind].IsFlue;
    }

    /// <summary>Id of a medium, adding a plain one under that name if it is unknown.</summary>
    public ushort MediumId(string name) =>
        _mediumByName.TryGetValue(name, out ushort id) ? id : AddMedium(new NetworkMediumDef(name));

    public bool HasMedium(string name) => _mediumByName.ContainsKey(name);
    public bool HasSubstance(string name) => _substances.ContainsKey(name);
    public ushort KindId(string name) => _kindByName[name];
    public bool TryKindId(string name, out ushort id) => _kindByName.TryGetValue(name, out id);
    /// <summary>Finds a definition by name; a turned one ("pump@1") also if only the original is known.</summary>
    public bool TryNode(string name, out NetworkNodeDef? def)
    {
        if (_nodes.TryGetValue(name, out def)) return true;
        if (name.Length < 3 || name[^2] != '@' || name[^1] is < '1' or > '3' || !_nodes.TryGetValue(name[..^2], out var original)) return false;
        def = AddNode(original.Turned(name[^1] - '0'));
        return true;
    }

    /// <summary>A registered machine turned by quarter turns (see <see cref="NetworkNodeDef.Turned"/>), registered as well; the same one every time.</summary>
    public NetworkNodeDef Turned(NetworkNodeDef def, int quarterTurns)
    {
        int turns = ((quarterTurns % 4) + 4) % 4;
        AddNode(def);
        return turns == 0 ? def : TryNode($"{def.Name}@{turns}", out var turned) ? turned! : def;
    }
    public ushort MediumOfKind(ushort kind) => _kindMedium[kind];
    /// <summary>The kind this one is a variant of (<see cref="NetworkKindDef.VariantOf"/>), or itself. Whoever goes through all kinds of a cell looks only at those that are their own root, or meets a segment twice.</summary>
    public ushort RootOf(ushort kind) => _root[kind];
    /// <summary>Would a kind do as a variant of another?</summary>
    internal static bool CanVary(NetworkKindDef def, NetworkKindDef of) =>
        def with { Name = of.Name, VariantOf = of.VariantOf, HeatLoss = of.HeatLoss, StandsBlast = of.StandsBlast } == of;
    /// <summary>Is a kind the one of that name, or do both have the same root?</summary>
    internal bool IsKin(ushort kind, string name) => _kindByName.TryGetValue(name, out ushort other) && _root[kind] == _root[other];
    /// <summary>The kinds that carry a medium, in the order they were added.</summary>
    public IReadOnlyList<ushort> KindsOfMedium(ushort medium) => _kindsOfMedium[medium];
}

/// <summary>
/// The only way networks touch the cell world, and the place to wire in layers this
/// library does not know about (gas, temperature). "Emit steam here" and "heat here"
/// are both <see cref="Emit"/> with a different medium.
/// </summary>
public interface INetworkEnvironment
{
    /// <summary>Removes up to <paramref name="max"/> units of a medium from a cell; returns how much was taken.</summary>
    int Take(Int3 cell, NetworkMediumDef medium, int max);
    /// <summary>Puts units of a medium into a cell; returns how much went in. The rest stays where it came from.</summary>
    int Emit(Int3 cell, NetworkMediumDef medium, int amount);
}

/// <summary>
/// Default environment: a medium whose <see cref="NetworkMediumDef.Material"/> is a fill is taken
/// from and deposited into the fill layer, one that is a gas is taken from and added to the
/// gas layer; what does not fit is not accepted. Everything else (anything a game
/// invents) goes to the two callbacks. Without callbacks, such media cannot be taken and
/// vanish when emitted (vented to the open air).
/// </summary>
public sealed class WorldNetworkEnvironment : INetworkEnvironment
{
    private readonly World _world;
    private readonly MaterialSim _materials;

    public WorldNetworkEnvironment(World world, MaterialSim materials)
    {
        _world = world;
        _materials = materials;
    }

    /// <summary>Take for media without a world material: (cell, medium, max) → amount taken.</summary>
    public Func<Int3, NetworkMediumDef, int, int>? TakeOther { get; set; }
    /// <summary>Emit for media without a world material: (cell, medium, amount) → amount accepted.</summary>
    public Func<Int3, NetworkMediumDef, int, int>? EmitOther { get; set; }

    public int Take(Int3 cell, NetworkMediumDef medium, int max)
    {
        if (max <= 0) return 0;
        if (medium.Material == null || !_world.Materials.TryId(medium.Material, out ushort mat))
            return TakeOther?.Invoke(cell, medium, max) ?? 0;
        if (_world.Materials[mat].Kind == MaterialKind.Gas) return _world.RemoveGas(cell, mat, max);
        var (cellMat, amt) = _world.GetFill(cell);
        if (amt == 0 || cellMat != mat) return 0;
        int taken = Math.Min(amt, max);
        _world.SetFill(cell, mat, (byte)(amt - taken));
        return taken;
    }

    public int Emit(Int3 cell, NetworkMediumDef medium, int amount)
    {
        if (amount <= 0) return 0;
        if (medium.Material == null || !_world.Materials.TryId(medium.Material, out ushort mat))
            return EmitOther?.Invoke(cell, medium, amount) ?? amount;
        if (_world.Materials[mat].Kind == MaterialKind.Gas) return _world.AddGas(cell, mat, amount);
        // Deposit is all or nothing, so a nearly full spot gets what still fits by halving.
        for (int n = amount; n > 0; n /= 2)
            if (_materials.Deposit(cell.X, cell.Z, cell.Y, mat, n)) return n;
        return 0;
    }
}

/// <summary>Used when a <see cref="NetworkSim"/> has no world: nothing to take, everything emitted is vented.</summary>
internal sealed class VentEnvironment : INetworkEnvironment
{
    public int Take(Int3 cell, NetworkMediumDef medium, int max) => 0;
    public int Emit(Int3 cell, NetworkMediumDef medium, int amount) => amount;
}
