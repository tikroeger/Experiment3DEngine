namespace Sim;

/// <summary>Units of a network medium: water, steam, rotation.</summary>
public readonly record struct MediumAmount(string Medium, int Units);

/// <summary>What comes out of a run besides, or instead of, the main thing: only with every <paramref name="Every"/>-th run.</summary>
public readonly record struct GoodsYield(string Good, int Count, int Every = 1);

/// <summary>
/// One thing a machine can do, as data: goods and media in, time, goods and media out. The
/// ingredients are taken when a run begins and what it yields is there when it ends; a run only
/// begins when there will be room for that, so one that has begun can always be finished.
/// </summary>
public sealed record Recipe(string Name)
{
    /// <summary>Goods one run uses up.</summary>
    public IReadOnlyList<GoodsAmount> In { get; init; } = Array.Empty<GoodsAmount>();
    /// <summary>Goods one run makes. By-products are further entries, with <see cref="GoodsYield.Every"/> if they come more seldom.</summary>
    public IReadOnlyList<GoodsYield> Out { get; init; } = Array.Empty<GoodsYield>();
    /// <summary>Media one run uses up, taken at its beginning.</summary>
    public IReadOnlyList<MediumAmount> MediaIn { get; init; } = Array.Empty<MediumAmount>();
    /// <summary>Media one run makes, given at its end.</summary>
    public IReadOnlyList<MediumAmount> MediaOut { get; init; } = Array.Empty<MediumAmount>();
    /// <summary>What drives it: media used in every world step (a tenth of a second) of the run. Without them the run stands still until they are back.</summary>
    public IReadOnlyList<MediumAmount> Drive { get; init; } = Array.Empty<MediumAmount>();
    /// <summary>Media given off in every world step of the run: heat of a furnace, rotation of an engine. Without room for them the run stands still.</summary>
    public IReadOnlyList<MediumAmount> Gives { get; init; } = Array.Empty<MediumAmount>();
    /// <summary>How long one run takes, in tenths of a second at least one.</summary>
    public double Seconds { get; init; } = 1;
}

/// <summary>
/// Where a machine joins a network: a cell of its footprint and the sides of it, as the machine
/// stands at rotation 0, and the kind of pipe, wire or shaft. The machine lays a piece of that
/// kind into the cell itself, open only to those sides; it joins whatever meets it there.
/// </summary>
public sealed record MachineConnection(string Kind, Int3 Cell, NetworkSides Sides)
{
    /// <summary>In, out or a store. Only looked at if the machine has no <see cref="MachineDef.Node"/> of its own.</summary>
    public NetworkPortRole Role { get; init; } = NetworkPortRole.Input;
    /// <summary>How much of the medium the machine keeps for its recipes; 0 for twice what its hungriest recipe takes at once.</summary>
    public int Buffer { get; init; }
    /// <summary>Which port of <see cref="MachineDef.Node"/> this places, by its position there.</summary>
    public int Port { get; init; } = -1;
}

/// <summary>Takes a granular or liquid material from a cell, or puts it there, counting it as goods (<see cref="EntityDef.Bulk"/>).</summary>
/// <param name="Good">The kind of goods.</param>
/// <param name="Cell">The cell as the machine stands at rotation 0; it may lie outside its footprint, as in front of a chute. Things hold no material up, so what is poured onto a hopper lies in the hopper's own cell, and that is the one to name.</param>
/// <param name="UnitsPerStep">The most it moves in a world step; a cell holds 255.</param>
public sealed record BulkPort(string Good, Int3 Cell, int UnitsPerStep = 32)
{
    /// <summary>For a chute: it pours only as long as less than this lies in the cell, so that a grate is not buried. 0: until nothing more fits.</summary>
    public int UpTo { get; init; }
}

/// <summary>
/// Takes goods from one cell and puts them into another: out of a machine (what it has made), a box, a belt or a stack that lies there,
/// into a machine (what its recipe needs), a box or onto a belt. It takes only what there is room for on the other side. The cells are given for
/// rotation 0 and usually lie outside its footprint. The entity's state "filter" names the one kind it is to move.
/// </summary>
/// <param name="From">Where it takes.</param>
/// <param name="To">Where it puts.</param>
public sealed record ArmDef(Int3 From, Int3 To)
{
    /// <summary>The most it moves at once.</summary>
    public int Count { get; init; } = 1;
    /// <summary>For the way there and back, together.</summary>
    public double Seconds { get; init; } = 1;
    /// <summary>What it needs in every step of the world in which it moves.</summary>
    public IReadOnlyList<MediumAmount> Drive { get; init; } = Array.Empty<MediumAmount>();
}

/// <summary>
/// What an entity type can do as a machine or as a box of counted goods, as data. It belongs to the
/// entity type of the same name, which says how large it is, what it blocks and what can be done to it.
/// </summary>
public sealed record MachineDef(string Name)
{
    /// <summary>What it can make. With one recipe it works by that; with several by the one its "recipe" state names (<see cref="MachineSim.Choose"/>).</summary>
    public IReadOnlyList<Recipe> Recipes { get; init; } = Array.Empty<Recipe>();
    /// <summary>A box: slots for stacks of any goods, which can be put in and taken out. For a machine without recipes.</summary>
    public int Slots { get; init; }
    /// <summary>What a box accepts; empty for anything.</summary>
    public IReadOnlyList<string> Accepts { get; init; } = Array.Empty<string>();
    /// <summary>What comes to the end of a belt that runs against it, or drops onto it from above, goes in by itself if there is room: a hopper. Others need an arm.</summary>
    public bool FromBelts { get; init; }

    /// <summary>Of every ingredient it takes in enough for so many runs.</summary>
    public int HoldsRuns { get; init; } = 2;
    /// <summary>It stops when so many runs' worth of what it makes has not been taken away.</summary>
    public int KeepsRuns { get; init; } = 2;

    public IReadOnlyList<MachineConnection> Connections { get; init; } = Array.Empty<MachineConnection>();
    /// <summary>
    /// A network node with a recipe of its own (a boiler, an engine, a pump), which then has the
    /// machine's place, switch and damage. The <see cref="MachineConnection.Port"/> of the connections
    /// says which of its ports is where; the others, and its heat cell, keep their offsets and turn with it. A port
    /// outside the footprint plugs into whatever pipe, boiler or tank is in that cell.
    /// </summary>
    public NetworkNodeDef? Node { get; init; }

    /// <summary>How far its node is open when it is newly built, 0 to 1000 (<see cref="NetworkNode.Opening"/>).</summary>
    public int Opening { get; init; } = 1000;

    /// <summary>
    /// A kind of the networks that fills every cell of its footprint: a boiler, a tank. It is open to all sides, so
    /// ports of machines beside it plug straight in, and two side by side are one. Moved, it is emptied; bursts it, it is <see cref="MachineStatus.Broken"/>, and mending it closes it again.
    /// </summary>
    public string? Vessel { get; init; }

    /// <summary>The cells <see cref="Vessel"/> fills, as at rotation 0, if not all: the drum on top of a tall boiler, which has its fire in <see cref="Node"/>. Null: all.</summary>
    public IReadOnlyList<Int3>? VesselCells { get; init; }

    /// <summary>Takes loose material in: a hopper.</summary>
    public BulkPort? Intake { get; init; }
    /// <summary>Pours loose material out: a chute.</summary>
    public BulkPort? Outlet { get; init; }
    /// <summary>It is an arm, a loader, a crane: it moves goods and makes none.</summary>
    public ArmDef? Arm { get; init; }

    /// <summary>
    /// It is a gauge and shows this of the pipe, boiler or shaft in its own cell, or else in the cell it is turned to (<see cref="Machine.Gauge"/>). Rules
    /// ask for it by the entity's name, <c>reading('name')</c>. It can be nothing else besides.
    /// </summary>
    public NetworkQuantity? Reads { get; init; }
    /// <summary>It is a regulator: goes by a gauge and sets a machine or valve (<see cref="Machine.Control"/>), which its states name (<see cref="InstrumentKeys"/>) and <see cref="MachineSim.Point"/> chooses. It can be nothing else besides.</summary>
    public bool Regulates { get; init; }

    /// <summary>Damage it stands before it is broken; 0 for one that cannot be damaged.</summary>
    public int HitPoints { get; init; }
    /// <summary>It does not stay as a broken machine that can be mended: when the hit points are gone, so is it.</summary>
    public bool FallsApart { get; init; }
    /// <summary>What one unit of the job "repair" mends, and how long that takes.</summary>
    public int RepairPerUnit { get; init; } = 10;
    public WorkCost RepairCost { get; init; } = new(1, 2);
}

/// <summary>How a machine is doing.</summary>
public enum MachineStatus : byte
{
    /// <summary>Nothing to do: no recipe is chosen, or it is a box.</summary>
    Idle,
    Runs,
    /// <summary>Something it needs is not there; <see cref="Machine.For"/> says what.</summary>
    Waits,
    /// <summary>It cannot get rid of something; <see cref="Machine.For"/> says of what.</summary>
    Blocked,
    /// <summary>Its "on" state is off.</summary>
    Off,
    /// <summary>Out of order until it is repaired.</summary>
    Broken,
    /// <summary>It is not standing anywhere: carried, or taken up for the moment.</summary>
    Away,
}

/// <summary>Turning about the vertical by quarter turns, clockwise from above, as <see cref="Entity.Rotation"/> does.</summary>
public static class Turning
{
    /// <summary>Where a cell given for rotation 0 of something <paramref name="size"/> large is once that is turned, both from its lowest corner. Also for cells outside it.</summary>
    public static Int3 Cell(Int3 cell, Int3 size, int rotation) => (rotation & 3) switch
    {
        0 => cell,
        1 => new(size.Z - 1 - cell.Z, cell.Y, cell.X),
        2 => new(size.X - 1 - cell.X, cell.Y, size.Z - 1 - cell.Z),
        _ => new(cell.Z, cell.Y, size.X - 1 - cell.X),
    };

    public static NetworkSides Sides(NetworkSides sides, int rotation)
    {
        for (int i = rotation & 3; i > 0; i--)
            sides = (sides & NetworkSides.AlongY)
                | (Has(NetworkSides.ZNeg) ? NetworkSides.XPos : 0) | (Has(NetworkSides.XPos) ? NetworkSides.ZPos : 0)
                | (Has(NetworkSides.ZPos) ? NetworkSides.XNeg : 0) | (Has(NetworkSides.XNeg) ? NetworkSides.ZNeg : 0);
        return sides;

        bool Has(NetworkSides s) => (sides & s) != 0;
    }

    /// <summary>One step in the direction something faces: 0 north (−z), 1 east, 2 south, 3 west.</summary>
    public static Int3 Ahead(int rotation) => (rotation & 3) switch { 0 => new(0, 0, -1), 1 => new(1, 0, 0), 2 => new(0, 0, 1), _ => new(-1, 0, 0) };
}

/// <summary>What a machine has suffered: what is kept of it while it is not there, so that it comes back as it was.</summary>
/// <param name="Lost">Per part: has it burst? Empty if none has.</param>
internal sealed record MachineWear(int Damage, bool Broken, bool[] Lost);
