namespace Sim;

/// <summary>The content of one network, for gauges, rules and views; right after a load as well. See <see cref="NetworkSim.TryGetState"/>.</summary>
/// <param name="Pressure">At its lowest point, in hundredths of a bar above the air. Kinds with a substance. Below 0 only for those that hold a vacuum (<see cref="NetworkKindDef.HoldsVacuum"/>).</param>
/// <param name="Celsius">Its temperature. Kinds with a substance.</param>
/// <param name="Speed">Kinds with a <see cref="NetworkKindDef.RatedSpeed"/>.</param>
/// <param name="Level">How much of its room is taken by liquid, 0–1000: the water glass of a boiler.</param>
/// <param name="Liquid">Units of liquid, frozen or not.</param>
/// <param name="Gas">Units of gas.</param>
/// <param name="Ice">Share of the liquid that is frozen, 0–1000.</param>
/// <param name="Stands">Pressure or speed it stands, worn as it is; 0 if it stands everything.</param>
/// <param name="Strain">Pressure or speed as a share of that, 1000 being the limit.</param>
/// <param name="Wear">Wear of its weakest segment, 0–999.</param>
/// <param name="WeakSpot">Where that is: where it creaks, and will burst.</param>
/// <param name="Creaking">It gives warning: near the limit, or wearing.</param>
/// <param name="Blocked">There is so much ice in it that nothing liquid flows (<see cref="NetworkSim.BlockedByIce"/>).</param>
/// <param name="Dry">A boiler that is hot and has next to no water in it (<see cref="NetworkAlarmKind.Dry"/>).</param>
/// <param name="Air">In a kind that holds a vacuum: how much of the pressure is that of air, 0-100. What an air pump has to deal with.</param>
public readonly record struct NetworkState(
    int Network, int Pressure, float Celsius, int Speed, int Level, long Liquid, long Gas, int Ice,
    int Stands, int Strain, int Wear, Int3 WeakSpot, bool Creaking, bool Blocked = false, bool Dry = false, int Air = 0);

/// <summary>Where heat came from and went; see <see cref="NetworkSim.HeatBooks"/>.</summary>
/// <param name="Held">In pipes and in the buffers of machines.</param>
/// <param name="Fired">Made by machines and brought as heat.</param>
/// <param name="Brought">Came along with what was taken from the world or filled in by hand.</param>
/// <param name="Worked">Used by machines, for rotation for instance, or drawn as heat.</param>
/// <param name="ToRooms">Given to the cells that pipes run through, less what they gave back.</param>
/// <param name="Vented">Gone with what leaked, was let out, used up or spilled.</param>
public readonly record struct NetworkHeatBooks(long Held, long Fired, long Brought, long Worked, long ToRooms, long Vented);

public enum NetworkAlarmKind : byte
{
    /// <summary>A network is near the limit of what it stands, or beyond. The cell is its weak spot, the value its strain; if it is the heat that is too much (<see cref="NetworkKindDef.StandsHeat"/>), its temperature as a share of that.</summary>
    Creaking,
    /// <summary>A segment has burst and is gone; of a boiler that is a machine the whole of it, told once (<see cref="MachineSim.CellsOf"/> has its cells). The value is the strain it burst at (1000 is the limit).</summary>
    Burst,
    /// <summary>So much ice in it that nothing flows.</summary>
    Frozen,
    Thawed,
    /// <summary>A safety valve has begun to blow; the value is the reading.</summary>
    ValveOpened,
    ValveShut,
    /// <summary>A gauge has passed one of its marks, upwards or downwards; the value is the reading.</summary>
    MarkReached,
    MarkLeft,
    /// <summary>
    /// Something that stands only so much heat (<see cref="NetworkKindDef.StandsHeat"/>), a boiler, has got to 100 °C with less than a tenth of
    /// its room filled with liquid: if the fire goes on it will glow and burst. The value is its temperature. Told once, until there is water in it again or it has cooled down.
    /// </summary>
    Dry,
}

/// <summary>Something a network has to tell; see <see cref="NetworkSim.Alarm"/>.</summary>
/// <param name="Kind">The segment kind; for a mark that of its gauge.</param>
/// <param name="Node">The valve, if it is about one and it is still there.</param>
/// <param name="Mark">The mark, if it is about one.</param>
public readonly record struct NetworkAlarm(NetworkAlarmKind What, Int3 Cell, ushort Kind, int Value, NetworkNode? Node = null, NetworkGauge? Gauge = null, NetworkMark? Mark = null);

/// <summary>What a gauge shows.</summary>
public enum NetworkQuantity : byte
{
    /// <summary>Hundredths of a bar above the air, at the height of the gauge.</summary>
    Pressure,
    /// <summary>Whole °C.</summary>
    Temperature,
    /// <summary>Speed of a shaft.</summary>
    Speed,
    /// <summary>How far it is filled with liquid, 0–1000; for kinds without a substance <see cref="NetworkStats.Fill"/>.</summary>
    Level,
    /// <summary>Share of what it stands, 0–1000 and beyond.</summary>
    Strain,
    /// <summary>Share of the demand that is met, 0–1000.</summary>
    Satisfied,
    /// <summary>Units handed to machines on the last step.</summary>
    Flow,
    /// <summary>How hard a flue draws, in tenths of a millimetre of water; <see cref="NetworkSim.GoodDraught"/> is right.</summary>
    Draught,
}

/// <summary>A reading at which something is told: when the gauge comes up to it (<see cref="NetworkAlarmKind.MarkReached"/>) and when it has fallen a twentieth below it again.</summary>
/// <param name="Event">Name of the scenario event raised when it is reached; null for none.</param>
/// <param name="LeftEvent">The same for when it falls below.</param>
public sealed record NetworkMark(int At, string? Event = null, string? LeftEvent = null);

/// <summary>
/// A gauge with a name on a segment: rules ask it, controls go by it, a view draws it. Made by
/// <see cref="NetworkSim.AddGauge"/> and saved. It stays if its segment goes, and shows 0.
/// </summary>
public sealed class NetworkGauge
{
    internal NetworkGauge(string name, NetworkQuantity quantity, Int3 cell, string kind, IReadOnlyList<NetworkMark> marks) =>
        (Name, Quantity, Cell, Kind, Marks, Above) = (name, quantity, cell, kind, marks, new bool[marks.Count]);

    public string Name { get; }
    public NetworkQuantity Quantity { get; }
    public Int3 Cell { get; }
    /// <summary>Name of the segment kind.</summary>
    public string Kind { get; }
    public IReadOnlyList<NetworkMark> Marks { get; }
    /// <summary>What it showed at the end of the last step.</summary>
    public int Value { get; internal set; }
    internal readonly bool[] Above;
}

/// <summary>
/// Automatic regulation: sets how far a machine or valve is open (<see cref="NetworkNode.Opening"/>)
/// by a gauge, every step. A governor, a float valve, the damper of a fire. Made by <see cref="NetworkSim.AddControl"/> and saved.
/// </summary>
public sealed class NetworkControl
{
    internal NetworkControl(int id, NetworkGauge gauge, NetworkNode node) => (Id, Gauge, Node) = (id, gauge, node);

    public int Id { get; }
    public NetworkGauge Gauge { get; internal set; }
    public NetworkNode Node { get; internal set; }
    /// <summary>At this reading and above it is shut.</summary>
    public int Target { get; set; }
    /// <summary>This far below <see cref="Target"/> it is wide open, in between in proportion. 0 or less: open or shut.</summary>
    public int Band { get; set; }
    /// <summary>The other way round: shut up to <see cref="Target"/>, and wide open from <see cref="Band"/> above it.</summary>
    public bool OpensAbove { get; set; }
    /// <summary>Off: the machine stays as it is, for somebody to set by hand.</summary>
    public bool Enabled { get; set; } = true;

    internal int Opening(int reading)
    {
        long off = OpensAbove ? (long)reading - Target : (long)Target - reading;
        return off <= 0 ? 0 : Band <= 0 ? NetworkNode.Wide : (int)Math.Min(NetworkNode.Wide, off * NetworkNode.Wide / Band);
    }
}
