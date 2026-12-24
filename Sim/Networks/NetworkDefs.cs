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
    /// <summary>Loss per segment per step in 1/1000 unit, charged while something is being drawn.</summary>
    public int LossPerCell { get; init; }
    /// <summary>Units per step that escape through each open end left by a destroyed segment; 0 = this kind does not leak.</summary>
    public int LeakRate { get; init; }
    /// <summary>True if segments may sit inside full solids (wires in a wall). Otherwise a solid placed in the cell destroys them.</summary>
    public bool Embedded { get; init; }
}

public enum NetworkPortRole : byte
{
    /// <summary>Takes the medium in; a cycle of the node uses up <see cref="NetworkPortDef.Amount"/>.</summary>
    Input,
    /// <summary>Gives the medium out; a cycle of the node makes <see cref="NetworkPortDef.Amount"/>.</summary>
    Output,
    /// <summary>Holds up to <see cref="NetworkPortDef.Amount"/>: charged from surplus, drawn on in a shortage.</summary>
    Storage,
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
/// A machine as data. Each step it runs up to <see cref="MaxCycles"/> cycles; one cycle
/// takes every input's amount and makes every output's amount, so the ratios are exact.
/// No inputs = producer, no outputs = consumer, only a storage port = tank or battery.
/// </summary>
public sealed record NetworkNodeDef
{
    public NetworkNodeDef(string name, int maxCycles, params NetworkPortDef[] ports)
    {
        if (maxCycles < 0) throw new ArgumentOutOfRangeException(nameof(maxCycles));
        foreach (var p in ports)
        {
            if (p.Amount <= 0) throw new ArgumentException($"Node '{name}': port amount must be positive");
            if (p.World && p.Role == NetworkPortRole.Storage) throw new ArgumentException($"Node '{name}': a storage port cannot face the world");
        }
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
}

/// <summary>The media, segment kinds and node definitions a game uses. Saved by name.</summary>
public sealed class NetworkCatalog
{
    private readonly List<NetworkMediumDef> _mediums = new();
    private readonly List<NetworkKindDef> _kinds = new();
    private readonly List<ushort> _kindMedium = new();
    private readonly List<List<ushort>> _kindsOfMedium = new();
    private readonly Dictionary<string, ushort> _mediumByName = new();
    private readonly Dictionary<string, ushort> _kindByName = new();
    private readonly Dictionary<string, NetworkNodeDef> _nodes = new();

    public IReadOnlyList<NetworkMediumDef> Mediums => _mediums;
    public IReadOnlyList<NetworkKindDef> Kinds => _kinds;
    public IReadOnlyCollection<NetworkNodeDef> Nodes => _nodes.Values;

    public ushort AddMedium(NetworkMediumDef def)
    {
        if (_mediumByName.ContainsKey(def.Name)) throw new ArgumentException($"Medium '{def.Name}' already exists");
        ushort id = (ushort)_mediums.Count;
        _mediums.Add(def);
        _kindsOfMedium.Add(new List<ushort>());
        _mediumByName[def.Name] = id;
        return id;
    }

    /// <summary>Adds a segment kind. Its medium is added too if it is not known yet.</summary>
    public ushort AddKind(NetworkKindDef def)
    {
        if (_kindByName.ContainsKey(def.Name)) throw new ArgumentException($"Network kind '{def.Name}' already exists");
        if (def.Capacity < 0 || def.VolumePerCell < 0 || def.LossPerCell < 0 || def.LeakRate < 0)
            throw new ArgumentException($"Network kind '{def.Name}' has a negative parameter");
        ushort medium = MediumId(def.Medium);
        ushort id = (ushort)_kinds.Count;
        _kinds.Add(def);
        _kindMedium.Add(medium);
        _kindsOfMedium[medium].Add(id);
        _kindByName[def.Name] = id;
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
        foreach (var p in def.Ports) MediumId(p.Medium);
        _nodes[def.Name] = def;
        return def;
    }

    /// <summary>Id of a medium, adding a plain one under that name if it is unknown.</summary>
    public ushort MediumId(string name) =>
        _mediumByName.TryGetValue(name, out ushort id) ? id : AddMedium(new NetworkMediumDef(name));

    public ushort KindId(string name) => _kindByName[name];
    public bool TryKindId(string name, out ushort id) => _kindByName.TryGetValue(name, out id);
    public bool TryNode(string name, out NetworkNodeDef? def) => _nodes.TryGetValue(name, out def);
    public ushort MediumOfKind(ushort kind) => _kindMedium[kind];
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
