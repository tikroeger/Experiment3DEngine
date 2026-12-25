namespace Sim;

/// <summary>A network piece as a renderer or UI sees it.</summary>
/// <param name="Sides">The sides it may connect through.</param>
/// <param name="Links">The sides it is connected on right now.</param>
/// <param name="OpenEnds">Sides where a neighbour was destroyed; content leaks out there.</param>
/// <param name="Closed">A closed valve or switch: stays in place but connects to nothing.</param>
public readonly record struct NetworkSegment(
    int Id, Int3 Cell, ushort Kind, NetworkSides Sides, NetworkSides Links, NetworkSides OpenEnds, bool Closed, int Network);

/// <summary>What one network did on the last step. Amounts are units per step.</summary>
/// <param name="Content">Units in the pipes themselves, of <paramref name="Volume"/> possible.</param>
/// <param name="Stored">Units in attached storage ports, of <paramref name="StorageCapacity"/>.</param>
/// <param name="Offered">What producers had ready.</param>
/// <param name="Demand">What consumers asked for.</param>
/// <param name="Supplied">Taken from producers.</param>
/// <param name="Discharged">Taken from storage.</param>
/// <param name="Delivered">Handed to consumers.</param>
/// <param name="Charged">Put into storage.</param>
/// <param name="Lost">Loss along the segments.</param>
/// <param name="Leaked">Escaped through open ends.</param>
public readonly record struct NetworkStats(
    int Id, ushort Kind, int Segments, long Content, long Volume, long Stored, long StorageCapacity,
    long Offered, long Demand, long Supplied, long Discharged, long Delivered, long Charged, long Lost, long Leaked)
{
    /// <summary>Units that left the network for consumers and storage.</summary>
    public long Flow => Delivered + Charged;
    /// <summary>How full pipes and storage are together, 0–1000; 0 if there is nowhere to hold anything.</summary>
    public int Fill => Volume + StorageCapacity > 0 ? (int)((Content + Stored) * 1000 / (Volume + StorageCapacity)) : 0;
    /// <summary>Share of the demand that was met, 0–1000; 1000 if nothing was asked for.</summary>
    public int Satisfied => Demand > 0 ? (int)(Delivered * 1000 / Demand) : 1000;
    /// <summary>
    /// One number for a gauge, 0–1000: the fill level where the network can hold something,
    /// otherwise (wires, shafts) how well supply covers demand.
    /// </summary>
    public int Pressure =>
        Volume + StorageCapacity > 0 ? Fill
        : Demand > 0 ? Satisfied
        : Offered > 0 ? 1000 : 0;
}

/// <summary>Running totals per medium of everything that entered or left the networks other than through machines.</summary>
/// <param name="Lost">Loss along segments.</param>
/// <param name="Leaked">Escaped through open ends (into the world, or vented).</param>
/// <param name="Spilled">Gone with removed segments or nodes.</param>
/// <param name="Taken">Taken from the world by intakes.</param>
/// <param name="Emitted">Put into the world by outlets.</param>
public readonly record struct NetworkLedger(long Lost, long Leaked, long Spilled, long Taken, long Emitted);

/// <summary>A machine, tank, pump or lamp attached to the networks. Created by <see cref="NetworkSim.AddNode"/>.</summary>
public sealed class NetworkNode
{
    internal readonly int[] Levels;
    internal readonly int[] Caps;
    internal readonly ushort[] Mediums;
    internal readonly int[] Segs;
    internal readonly int[] Flows;
    internal readonly int[] Rates;
    internal readonly NetworkPortDef[] Ports;
    internal readonly bool HasCycle;
    // For ports of a medium that belongs to a substance: which form, and the heat of what is in the buffer. Null if there are none.
    internal readonly (Substance? Of, FluidPart Part)[]? Parts;
    internal readonly long[]? Heats;
    internal NetworkSim? Owner;
    private int _throttle, _opening = Wide;

    internal NetworkNode(int id, NetworkNodeDef def, Int3 cell, NetworkCatalog catalog)
    {
        Id = id;
        Def = def;
        Cell = cell;
        Priority = def.Priority;
        _throttle = def.MaxCycles;
        int n = def.Ports.Count;
        Levels = new int[n];
        Caps = new int[n];
        Mediums = new ushort[n];
        Segs = new int[n];
        Flows = new int[n];
        Rates = new int[n];
        Ports = def.Ports.ToArray();
        for (int i = 0; i < n; i++)
        {
            var p = def.Ports[i];
            Mediums[i] = catalog.MediumId(p.Medium);
            if (catalog.PartOf(Mediums[i]) is { Part: not FluidPart.None } part)
            {
                Parts ??= new (Substance?, FluidPart)[n];
                Heats ??= new long[n];
                Parts[i] = part;
            }
            Segs[i] = -1;
            Rates[i] = p.MaxRate;
            if (p.Role == NetworkPortRole.Through) Caps[i] = 0; // nothing stays in it
            else if (p.Role == NetworkPortRole.Storage) Caps[i] = p.Amount;
            else
            {
                HasCycle = true;
                long cap = p.Capacity > 0 ? p.Capacity : (long)p.Amount * Math.Max(1, def.MaxCycles);
                Caps[i] = (int)Math.Min(cap, int.MaxValue);
            }
        }
    }

    public int Id { get; }
    public NetworkNodeDef Def { get; }
    public Int3 Cell { get; }
    /// <summary>Off = cut off completely: no cycles, and its ports neither give nor take.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>Cycles per step the node may run, 0 to <see cref="NetworkNodeDef.MaxCycles"/>. For regulators and game rules.</summary>
    public int Throttle
    {
        get => _throttle;
        set => _throttle = Math.Clamp(value, 0, Def.MaxCycles);
    }
    /// <summary>
    /// How far a valve, damper or throttle is open, 0 to 1000. A link lets through that share, a
    /// machine runs at that share of <see cref="Throttle"/>. What handwheels and
    /// <see cref="NetworkControl"/>s turn. 1000 at first.
    /// </summary>
    public int Opening
    {
        get => _opening;
        set => _opening = Math.Clamp(value, 0, Wide);
    }
    internal const int Wide = 1000;
    /// <summary>A name to find it by (<see cref="NetworkSim.FindNode"/>), for levels, levers and gauges. Saved. Need not be unique: the oldest is found.</summary>
    public string? Name { get; set; }
    /// <summary>How far it has got up to speed, 0 to 1000, for machines that take time for it (<see cref="NetworkNodeDef.Rises"/>).</summary>
    public int Speed => Pace / 1000;
    /// <summary>In 1/1,000,000; and the part of a cycle that is due already, in the same measure.</summary>
    internal int Pace;
    internal long Due;
    /// <summary>In fine units; see <see cref="NetworkSim.KeepsBooks"/>.</summary>
    internal NodeBook Book;
    /// <summary>For one with a <see cref="NetworkNodeDef.Ram"/>, while it goes: how far its chamber stayed empty on the last step, 0–1000. From about 300 on it audibly races.</summary>
    public int RunsEmpty { get; internal set; }

    /// <summary>For a belt (<see cref="NetworkLinkDef.Slips"/>): by how much the slower shaft fell behind on the last step, 0–1000. Beyond some 100 one hears it.</summary>
    public int Slips { get; internal set; }

    // What ails it. Set by whoever keeps count of that (MachineFaults) and not saved here: they set it again after a load.
    /// <summary>By how much it is slower than it should be, 0–1000.</summary>
    public int Slowed { get; internal set; }
    /// <summary>What share of what it should make of its steam, coal or smoke is lost, 0–1000: worn valves, scale on the plates, soot on the tubes.</summary>
    public int Wasted { get; internal set; }
    /// <summary>For a fire: what share of the air does not get through its grate, 0–1000.</summary>
    public int Choked { get; internal set; }
    /// <summary>Energy a step that it takes out of its shaft at the rated speed, for nothing, in 1/1000.</summary>
    internal int Drag;
    /// <summary>What escapes from the pipe at one of its ports at a pressure of 1 bar, in 1/1000 of a unit a step.</summary>
    internal int Leak;
    internal int LeakPort;
    /// <summary>Units that escaped on the last step where it meets its pipe.</summary>
    public int Leaking { get; internal set; }

    /// <summary>
    /// A fire that needs a flue (<see cref="NetworkNodeDef.Fire"/>): the air it got on the last step as a share of what it needs, 1000 being just right. Below 700 it
    /// is short of air, from 1300 on it gets too much. <see cref="NetworkSim.Smoulders"/> at least. Not saved: right after a load 0, until the next step.
    /// </summary>
    public int Air { get; internal set; }
    /// <summary>A fire, or a chimney: how black its smoke is, 0 to 1000: the share of the coal that goes up unburnt, however fast it burns. 0 when it is out. As with <see cref="Air"/>.</summary>
    public int Smoke { get; internal set; }

    /// <summary>A safety valve that is blowing.</summary>
    public bool Blowing { get; internal set; }

    /// <summary>Change with <see cref="NetworkSim.SetPriority"/>.</summary>
    public int Priority { get; internal set; }
    /// <summary>Cycles run on the last step; compare with <see cref="NetworkNodeDef.MaxCycles"/> for "is it running".</summary>
    public int LastCycles { get; internal set; }
    public long TotalCycles { get; internal set; }
    /// <summary>True while the node is registered as a heat source (see <see cref="NetworkNodeDef.HeatsTo"/>).</summary>
    public bool Heating { get; internal set; }
    internal Int3 HeatCell;
    /// <summary>True if the node stood still on the last step for want of heat (see <see cref="NetworkNodeDef.NeedsHeat"/>).</summary>
    public bool TooCold { get; internal set; }
    /// <summary>Share of full speed on the last step, 0–1000.</summary>
    public int Satisfied => Def.MaxCycles > 0 ? LastCycles * 1000 / Def.MaxCycles : 0;

    public int PortCount => Levels.Length;
    /// <summary>Units in the port's buffer or store.</summary>
    public int Level(int port) => Levels[port];
    public int Capacity(int port) => Caps[port];
    /// <summary>Units through the port on the last step: positive into the node, negative out of it.</summary>
    public int Flow(int port) => Flows[port];
    /// <summary>Was the port plugged into a segment on the last step? Always false for world ports.</summary>
    public bool Connected(int port) => Segs[port] >= 0;

    /// <summary>Puts units into a port's buffer or store from outside (a pre-filled tank, a hand-fed boiler); returns how much fitted.</summary>
    public int Add(int port, int amount)
    {
        int fits = Math.Clamp(amount, 0, Caps[port] - Levels[port]);
        if (Heats != null) Owner?.BringIn(this, port, fits, Cell);
        Levels[port] += fits;
        return fits;
    }

    /// <summary>Takes units out of a port's buffer or store; returns how much there was.</summary>
    public int Remove(int port, int amount)
    {
        int taken = Math.Clamp(amount, 0, Levels[port]);
        if (Heats != null) Owner?.LetOut(this, port, taken);
        Levels[port] -= taken;
        return taken;
    }
}

/// <summary>
/// Pipes, shafts, belts and wires as graphs instead of cell fluids. Segments sit in
/// cells and join same-kind neighbours into networks; nodes (machines, tanks, pumps,
/// lamps) plug into segments. Each step every network balances what its nodes offer and
/// ask for. Whole numbers throughout, so nothing appears or vanishes except through the
/// counted losses in <see cref="Ledger"/>. Connectivity is kept up to date edit by
/// edit; a step never looks at segments at all.
/// </summary>
public sealed partial class NetworkSim
{
    internal sealed class Seg
    {
        public int Id;
        public Int3 Cell;
        public ushort Kind;
        public byte Mask, Links, OpenEnds;
        public bool Closed;
        public int Net;
        /// <summary>Position in its network's segment list.</summary>
        public int Index;
        public int Mark;
        /// <summary>How worn it is, 0 to 999; at <see cref="Broken"/> it is gone.</summary>
        public int Wear;
    }

    internal sealed class Net
    {
        public int Id;
        public ushort Kind;
        public List<int> Segs = new();
        public long Content;

        // Ranges of this network's ports in the solve order: producers, storage, consumers.
        public int OutStart, StoStart, InStart, End;

        public long Stored, StorageCap, Offered, Demand, Supplied, Discharged, Delivered, Charged, Lost;
        public long LeakAmount, LeakTick = -1;

        // Kinds with a substance: Content is the mass in units of the gas, and this the heat (see Substance).
        public Substance? Fluid;
        public long Heat;
        public bool Stale = true; // Phase is to be worked out again
        public FluidPhase Phase;
        /// <summary>Kinds that hold a vacuum: the air in it, in 1/1000 of what one unit of volume holds at 1/100 bar.</summary>
        public long Air;
        // Kinds with a speed: Content is the energy.
        public bool Spins;
        public long Fly; // what the flywheels on it hold at the rated speed
        // Both.
        public bool Creaks, Frozen, Dry;
        public long Out, OutTick = -1; // what has left it on this step, against the capacity of the kind
        public bool ShapeStale = true; // the next four are to be looked up again
        public int Weakest = -1, Wear, Bottom, Top;

        public void Changed(bool shape = false)
        {
            Stale = true;
            ShapeStale |= shape;
        }

        public void ClearStats() =>
            Stored = StorageCap = Offered = Demand = Supplied = Discharged = Delivered = Charged = Lost = 0;
    }

    private sealed class Totals
    {
        public long Lost, Leaked, Spilled, Taken, Emitted;
    }

    private static readonly Int3[] Dirs =
    {
        new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1),
    };

    private readonly World? _world;
    private readonly List<Seg?> _segs = new();
    private readonly List<int> _freeSegs = new();
    private readonly Dictionary<(Int3 Cell, ushort Root), int> _byCell = new();
    private (Int3, ushort) Key(Int3 cell, ushort kind) => (cell, Catalog.RootOf(kind));
    private readonly List<Net?> _nets = new();
    private readonly List<int> _freeNets = new();
    private readonly List<NetworkNode> _nodes = new(); // ascending id
    private readonly SortedSet<int> _leaks = new(); // segment id * 8 + side
    private readonly List<int> _leakOrder = new();  // the same, as a list the step can walk without allocating
    private bool _leaksChanged;
    private readonly List<Totals> _totals = new();
    private readonly Stack<int> _stack = new();
    private readonly List<List<int>> _parts = new();
    private int _segCount, _netCount, _crushable, _nextNodeId, _stamp;
    private bool _orderDirty = true;

    /// <param name="world">Optional. With a world, full solids destroy the segments they are placed on (unless the kind is embedded).</param>
    /// <param name="materials">Optional. With world and materials, intakes, outlets and leaks move real fill.</param>
    public NetworkSim(World? world = null, MaterialSim? materials = null, NetworkCatalog? catalog = null)
    {
        _world = world;
        Catalog = catalog ?? new NetworkCatalog();
        Environment = world != null && materials != null ? new WorldNetworkEnvironment(world, materials) : new VentEnvironment();
        if (world == null) return;
        world.ChangedNow += CrushAt; // part of the change, so that nobody saves a pipe inside a rock
        world.Changed += TellCrushed;
        world.Reloaded += _crushed.Clear;
    }

    public NetworkCatalog Catalog { get; }

    /// <summary>
    /// Where intakes take from and outlets and leaks emit to. Replace it, or set the
    /// callbacks of the default <see cref="WorldNetworkEnvironment"/>, to connect gas and heat.
    /// </summary>
    public INetworkEnvironment Environment { get; set; }

    /// <summary>
    /// The heat simulation that nodes with <see cref="NetworkNodeDef.HeatsTo"/> register their
    /// sources with. Optional; <see cref="Simulation.Networks"/> sets it.
    /// </summary>
    public ThermalSim? Thermal { get; set; }

    /// <summary>Steps taken so far.</summary>
    public long Tick { get { Settle(); return _tick; } private set => _tick = value; }
    private long _tick;
    public int SegmentCount { get { Settle(); return _segCount; } }
    public int NetworkCount { get { Settle(); return _netCount; } }
    public IReadOnlyList<NetworkNode> Nodes { get { Settle(); return _nodes; } }
    /// <summary>Goes up whenever segments, connections or leaks change, so a view knows when to redraw.</summary>
    public int TopologyRevision { get { Settle(); return _topology; } }
    private int _topology;

    /// <summary>Raised when a segment is broken by <see cref="DestroySegment"/> or by a solid placed on it. The segment is already gone.</summary>
    public event Action<NetworkSegment>? SegmentDestroyed;

    // ---- segments ----

    /// <summary>
    /// Places a segment. It joins every neighbour of the same kind, or of a variant of it, on a side that both allow.
    /// Returns false if the cell already has such a segment, or is a full solid
    /// and the kind is not embedded.
    /// </summary>
    public bool AddSegment(Int3 cell, ushort kind, NetworkSides sides = NetworkSides.All)
    {
        RequireLoaded();
        var def = Catalog.Kinds[kind];
        if (_byCell.ContainsKey(Key(cell, kind))) return false;
        if (!def.Embedded && _world != null && _world.IsFullSolid(cell)) return false;

        var seg = new Seg { Cell = cell, Kind = kind, Mask = (byte)(sides & NetworkSides.All) };
        if (_freeSegs.Count > 0)
        {
            seg.Id = _freeSegs[^1];
            _freeSegs.RemoveAt(_freeSegs.Count - 1);
            _segs[seg.Id] = seg;
        }
        else
        {
            seg.Id = _segs.Count;
            _segs.Add(seg);
        }
        _byCell[Key(cell, kind)] = seg.Id;
        _segCount++;
        if (!def.Embedded) _crushable++;

        var net = NewNet(Catalog.RootOf(kind));
        net.Segs.Add(seg.Id);
        if (net.Fluid != null && def.Shell > 0) BringShell(net, cell);
        if (def.HoldsVacuum) net.Air += (long)def.VolumePerCell * Air * AirGrain; // it is open while it is being fitted
        seg.Net = net.Id;
        Link(seg);
        Touch();
        return true;
    }

    /// <summary>Takes a segment out cleanly: its neighbours are capped, nothing leaks. What was in it is lost (counted as spilled).</summary>
    public bool RemoveSegment(Int3 cell, ushort kind)
    {
        RequireLoaded();
        return Remove(cell, kind, destroyed: false);
    }

    /// <summary>Breaks a segment: its neighbours are left with open ends that leak until a segment is put back or <see cref="SealLeaks"/> is called.</summary>
    public bool DestroySegment(Int3 cell, ushort kind)
    {
        RequireLoaded();
        return Remove(cell, kind, destroyed: true);
    }

    /// <summary>Changes which sides a segment may connect through, joining or splitting networks as needed.</summary>
    public bool SetSides(Int3 cell, ushort kind, NetworkSides sides)
    {
        RequireLoaded();
        if (!_byCell.TryGetValue(Key(cell, kind), out int id)) return false;
        var seg = _segs[id]!;
        byte mask = (byte)(sides & NetworkSides.All);
        if (mask == seg.Mask) return true;
        seg.Mask = mask;
        Unlink(seg, seg.Links & ~mask, leak: false);
        for (int d = 0; d < 6; d++)
            if ((mask & (1 << d)) == 0) ClearLeak(seg, d);
        Link(seg);
        Touch();
        return true;
    }

    /// <summary>
    /// Closes or opens a valve or switch. Any segment can act as one: closed, it stays
    /// where it is but connects to nothing, so the network falls apart there and
    /// comes back together when it opens.
    /// </summary>
    public bool SetClosed(Int3 cell, ushort kind, bool closed)
    {
        RequireLoaded();
        if (!_byCell.TryGetValue(Key(cell, kind), out int id)) return false;
        var seg = _segs[id]!;
        if (seg.Closed == closed) return true;
        seg.Closed = closed;
        if (closed) Unlink(seg, seg.Links, leak: false);
        else Link(seg);
        Touch();
        return true;
    }

    /// <summary>Caps the open ends of a segment without replacing what was destroyed next to it.</summary>
    public bool SealLeaks(Int3 cell, ushort kind)
    {
        RequireLoaded();
        if (!_byCell.TryGetValue(Key(cell, kind), out int id)) return false;
        var seg = _segs[id]!;
        if (seg.OpenEnds == 0) return true;
        for (int d = 0; d < 6; d++) ClearLeak(seg, d);
        Touch();
        return true;
    }

    public bool TryGetSegment(Int3 cell, ushort kind, out NetworkSegment segment)
    {
        Settle();
        if (_byCell.TryGetValue(Key(cell, kind), out int id))
        {
            segment = View(_segs[id]!);
            return true;
        }
        segment = default;
        return false;
    }

    /// <summary>All segments in order of id.</summary>
    public IEnumerable<NetworkSegment> Segments
    {
        get
        {
            Settle();
            for (int i = 0; i < _segs.Count; i++)
                if (_segs[i] is { } s) yield return View(s);
        }
    }

    /// <summary>Number of open ends that are leaking or would leak.</summary>
    public int LeakCount { get { Settle(); return _leaks.Count; } }

    // ---- networks ----

    /// <summary>Id of the network a segment belongs to, or -1 if there is no such segment.</summary>
    public int NetworkAt(Int3 cell, ushort kind)
    {
        Settle();
        return _byCell.TryGetValue(Key(cell, kind), out int id) ? _segs[id]!.Net : -1;
    }

    public bool TryGetNetwork(int id, out NetworkStats stats)
    {
        Settle();
        if (id >= 0 && id < _nets.Count && _nets[id] is { } net)
        {
            stats = Stats(net);
            return true;
        }
        stats = default;
        return false;
    }

    /// <summary>Stats of the network a segment belongs to; an all-zero value with Id -1 if there is none.</summary>
    public NetworkStats NetworkStatsAt(Int3 cell, ushort kind) =>
        TryGetNetwork(NetworkAt(cell, kind), out var stats) ? stats : default(NetworkStats) with { Id = -1 };

    /// <summary>All networks in order of id.</summary>
    public IEnumerable<NetworkStats> Networks
    {
        get
        {
            Settle();
            for (int i = 0; i < _nets.Count; i++)
                if (_nets[i] is { } n) yield return Stats(n);
        }
    }

    /// <summary>The segments of one network.</summary>
    public IEnumerable<NetworkSegment> SegmentsOf(int network)
    {
        Settle();
        if (network < 0 || network >= _nets.Count || _nets[network] is not { } net) yield break;
        foreach (int id in net.Segs) yield return View(_segs[id]!);
    }

    /// <summary>Units of a medium held right now in pipes and in node buffers and stores.</summary>
    public long Held(string medium)
    {
        Settle();
        ushort m = Catalog.MediumId(medium);
        long sum = 0;
        var part = Catalog.PartOf(m);
        foreach (var net in _nets)
            if (net == null) continue;
            else if (net.Fluid != null)
            {
                if (net.Fluid == part.Of) sum += part.Part == FluidPart.Liquid ? PhaseOf(net).Liquid : part.Part == FluidPart.Gas ? PhaseOf(net).Gas : 0;
            }
            else if (Catalog.MediumOfKind(net.Kind) == m) sum += net.Content;
        foreach (var node in _nodes)
            for (int p = 0; p < node.Levels.Length; p++)
                if (node.Mediums[p] == m) sum += node.Levels[p];
        return sum;
    }

    /// <summary>Running totals for a medium since the start.</summary>
    public NetworkLedger Ledger(string medium)
    {
        Settle();
        var t = TotalsFor(Catalog.MediumId(medium));
        return new NetworkLedger(t.Lost, t.Leaked, t.Spilled, t.Taken, t.Emitted);
    }

    // ---- nodes ----

    /// <summary>
    /// Adds a node at a cell. Each of its network ports plugs into a segment carrying the
    /// port's medium in the port's cell, whenever there is one; ports follow along
    /// by themselves as segments come and go.
    /// </summary>
    public NetworkNode AddNode(NetworkNodeDef def, Int3 cell)
    {
        RequireLoaded();
        Catalog.AddNode(def);
        var node = new NetworkNode(_nextNodeId++, def, cell, Catalog) { Owner = this };
        _nodes.Add(node);
        _orderDirty = true;
        return node;
    }

    /// <summary>Removes a node. What its buffers held is lost (counted as spilled).</summary>
    public bool RemoveNode(NetworkNode node)
    {
        RequireLoaded();
        if (!_nodes.Remove(node)) return false;
        StopHeating(node);
        for (int p = 0; p < node.Levels.Length; p++)
        {
            TotalsFor(node.Mediums[p]).Spilled += node.Levels[p];
            if (node.Heats != null) LetOut(node, p, node.Levels[p]);
            node.Levels[p] = 0;
        }
        node.Owner = null;
        Retire(node);
        DropControlsOf(node);
        _orderDirty = true;
        return true;
    }

    private void StopHeating(NetworkNode node)
    {
        if (!node.Heating) return;
        node.Heating = false;
        if (Thermal == null) return;
        // Another node may still be heating the same cell: the source stays, at the hottest of what is left.
        int? hottest = null;
        foreach (var other in _nodes)
        {
            if (!other.Heating || other.HeatCell != node.HeatCell || other.Def.HeatsTo is not { } target) continue;
            if (hottest == null || target > hottest) hottest = target;
        }
        if (hottest is { } keep) Thermal.SetSource(node.HeatCell, keep);
        else Thermal.RemoveSource(node.HeatCell);
    }

    public void SetPriority(NetworkNode node, int priority)
    {
        if (node.Priority == priority) return;
        node.Priority = priority;
        _orderDirty = true;
    }

    // ---- connectivity ----

    /// <summary>Edits made while a loaded block is still waiting would be wiped out when it is read.</summary>
    private void RequireLoaded()
    {
        if (_pending != null)
            throw new InvalidOperationException("Saved networks are waiting to be read: fill the catalog, then call LoadPendingState() before editing.");
    }

    private void Touch()
    {
        _orderDirty = true;
        _topology++;
    }

    private NetworkSegment View(Seg s) => new(
        s.Id, s.Cell, s.Kind, (NetworkSides)s.Mask, (NetworkSides)s.Links, (NetworkSides)s.OpenEnds, s.Closed, s.Net);

    private NetworkStats Stats(Net n) => new(
        n.Id, n.Kind, n.Segs.Count, n.Fluid == null ? n.Content : Own(n, PhaseOf(n)), Volume(n), n.Stored, n.StorageCap,
        n.Offered, n.Demand, n.Supplied, n.Discharged, n.Delivered, n.Charged, n.Lost,
        n.LeakTick == Tick ? n.LeakAmount : 0);

    private long Volume(Net n) => (long)n.Segs.Count * Catalog.Kinds[n.Kind].VolumePerCell;

    private Totals TotalsFor(ushort medium)
    {
        while (_totals.Count <= medium) _totals.Add(new Totals());
        return _totals[medium];
    }

    private Net NewNet(ushort kind)
    {
        var net = new Net { Kind = kind, Fluid = Catalog.SubstanceOf(kind), Spins = Catalog.Kinds[kind].RatedSpeed > 0 };
        if (_freeNets.Count > 0)
        {
            net.Id = _freeNets[^1];
            _freeNets.RemoveAt(_freeNets.Count - 1);
            _nets[net.Id] = net;
        }
        else
        {
            net.Id = _nets.Count;
            _nets.Add(net);
        }
        _netCount++;
        return net;
    }

    private void FreeNet(Net net)
    {
        _nets[net.Id] = null;
        _freeNets.Add(net.Id);
        _netCount--;
    }

    /// <summary>Connects a segment on every side where it and the neighbour both allow it, merging networks.</summary>
    private void Link(Seg s)
    {
        if (s.Closed) return;
        for (int d = 0; d < 6; d++)
        {
            int bit = 1 << d, back = 1 << (d ^ 1);
            if ((s.Mask & bit) == 0 || (s.Links & bit) != 0) continue;
            if (!_byCell.TryGetValue(Key(s.Cell + Dirs[d], s.Kind), out int nid)) continue;
            var n = _segs[nid]!;
            if (n.Closed || (n.Mask & back) == 0) continue;
            s.Links |= (byte)bit;
            n.Links |= (byte)back;
            ClearLeak(s, d);
            ClearLeak(n, d ^ 1);
            if (n.Net != s.Net) Merge(_nets[s.Net]!, _nets[n.Net]!);
        }
    }

    /// <summary>Folds the smaller network into the larger one.</summary>
    private void Merge(Net a, Net b)
    {
        if (b.Segs.Count > a.Segs.Count || (b.Segs.Count == a.Segs.Count && b.Id < a.Id)) (a, b) = (b, a);
        foreach (int id in b.Segs)
        {
            var seg = _segs[id]!;
            seg.Net = a.Id;
            seg.Index = a.Segs.Count;
            a.Segs.Add(id);
        }
        a.Content += b.Content;
        a.Heat += b.Heat;
        a.Air += b.Air;
        a.Creaks |= b.Creaks;
        a.Frozen |= b.Frozen;
        a.Dry |= b.Dry;
        a.Changed(shape: true);
        FreeNet(b);
    }

    /// <summary>Cuts a segment's connections on the given sides and splits its network if that separated it.</summary>
    private void Unlink(Seg s, int sides, bool leak)
    {
        sides &= s.Links;
        if (sides == 0) return;
        Span<int> seeds = stackalloc int[7];
        int count = 0;
        bool leaks = leak && Catalog.Kinds[s.Kind].LeakRate > 0;
        for (int d = 0; d < 6; d++)
        {
            int bit = 1 << d;
            if ((sides & bit) == 0) continue;
            var n = _segs[_byCell[Key(s.Cell + Dirs[d], s.Kind)]]!;
            s.Links &= (byte)~bit;
            n.Links &= (byte)~(1 << (d ^ 1));
            if (leaks) AddLeak(n, d ^ 1);
            seeds[count++] = n.Id;
        }

        var net = _nets[s.Net]!;
        if (s.Links == 0 && count == 1)
        {
            // The end of a run: the rest is still in one piece, so no search is needed.
            Carve(s, net);
            return;
        }
        seeds[count++] = s.Id;
        Split(net, seeds[..count]);
    }

    /// <summary>Moves a segment that has no connections left out of its network into one of its own.</summary>
    private void Carve(Seg s, Net net)
    {
        // (What flywheels hold stays with the rest, or goes with the piece they sit on.)
        long share = net.Spins ? SpinShare(net, s) : net.Content / net.Segs.Count, heat = net.Heat / net.Segs.Count;
        int last = net.Segs[^1];
        net.Segs[s.Index] = last;
        _segs[last]!.Index = s.Index;
        net.Segs.RemoveAt(net.Segs.Count - 1);
        net.Content -= share;

        var own = NewNet(net.Kind);
        own.Segs.Add(s.Id);
        own.Content = share;
        own.Heat = heat;
        net.Heat -= heat;
        own.Air = net.Air / (net.Segs.Count + 1);
        net.Air -= own.Air;
        net.Changed(shape: true);
        s.Net = own.Id;
        s.Index = 0;
    }

    /// <summary>
    /// Finds the pieces a network has fallen into, searching only that network. The piece
    /// holding the first seed keeps the id; the content is shared out by size.
    /// </summary>
    private void Split(Net net, ReadOnlySpan<int> seeds)
    {
        _stamp++;
        _parts.Clear();
        foreach (int seed in seeds)
        {
            if (_segs[seed]!.Mark == _stamp) continue;
            var part = new List<int>();
            _segs[seed]!.Mark = _stamp;
            _stack.Push(seed);
            while (_stack.Count > 0)
            {
                var s = _segs[_stack.Pop()]!;
                part.Add(s.Id);
                for (int d = 0; d < 6; d++)
                {
                    if ((s.Links & (1 << d)) == 0) continue;
                    var n = _segs[_byCell[Key(s.Cell + Dirs[d], s.Kind)]]!;
                    if (n.Mark == _stamp) continue;
                    n.Mark = _stamp;
                    _stack.Push(n.Id);
                }
            }
            _parts.Add(part);
        }
        if (_parts.Count == 1) return;

        long content = net.Content, given = 0;
        if (net.Fluid != null || net.Spins)
        {
            SplitPhysical(net);
            return;
        }
        int total = net.Segs.Count;
        long perCell = Catalog.Kinds[net.Kind].VolumePerCell;
        Span<int> ids = stackalloc int[_parts.Count];
        for (int i = 0; i < _parts.Count; i++)
        {
            var part = _parts[i];
            var target = i == 0 ? net : NewNet(net.Kind);
            ids[i] = target.Id;
            target.Segs = part;
            for (int j = 0; j < part.Count; j++)
            {
                var seg = _segs[part[j]]!;
                seg.Net = target.Id;
                seg.Index = j;
            }
            target.Content = content * part.Count / total;
            target.Changed(shape: true);
            given += target.Content;
        }
        // Whatever rounding left over goes to the first pieces that still have room.
        for (int i = 0; i < ids.Length && given < content; i++)
        {
            var target = _nets[ids[i]]!;
            long extra = Math.Min(content - given, perCell * target.Segs.Count - target.Content);
            target.Content += extra;
            given += extra;
        }
        _parts.Clear();
    }

    private bool Remove(Int3 cell, ushort kind, bool destroyed)
    {
        if (!Take(cell, kind, destroyed, out var gone)) return false;
        using (_world?.Telling()) if (destroyed) SegmentDestroyed?.Invoke(gone);
        return true;
    }

    /// <summary>As <see cref="DestroySegment"/>, for one that goes with a larger change: whoever makes that tells of it afterwards (<see cref="TellDestroyed"/>).</summary>
    internal bool TearOut(Int3 cell, ushort kind, out NetworkSegment gone)
    {
        RequireLoaded();
        return Take(cell, kind, destroyed: true, out gone);
    }

    internal void TellDestroyed(NetworkSegment gone) { using (_world?.Telling()) SegmentDestroyed?.Invoke(gone); }

    /// <summary><see cref="Remove(Int3, ushort, bool)"/> without telling anybody.</summary>
    private bool Take(Int3 cell, ushort kind, bool destroyed, out NetworkSegment gone)
    {
        gone = default;
        if (!_byCell.TryGetValue(Key(cell, kind), out int id)) return false;
        var seg = _segs[id]!;
        Unlink(seg, seg.Links, destroyed);

        // The segment is now alone in a network holding its share of the content.
        var net = _nets[seg.Net]!;
        if (net.Fluid != null) SpillAll(net);
        else TotalsFor(Catalog.MediumOfKind(kind)).Spilled += net.Content;
        FreeNet(net);
        for (int d = 0; d < 6; d++) ClearLeak(seg, d);
        _byCell.Remove(Key(cell, kind));
        _segs[id] = null;
        _freeSegs.Add(id);
        _segCount--;
        if (!Catalog.Kinds[kind].Embedded) _crushable--;
        Touch();
        gone = View(seg) with { Network = -1 };
        return true;
    }

    private void AddLeak(Seg s, int side)
    {
        s.OpenEnds |= (byte)(1 << side);
        _leaks.Add(s.Id * 8 + side);
        _leaksChanged = true;
    }

    private void ClearLeak(Seg s, int side)
    {
        if ((s.OpenEnds & (1 << side)) == 0) return;
        s.OpenEnds &= (byte)~(1 << side);
        _leaks.Remove(s.Id * 8 + side);
        _leaksChanged = true;
    }

    private readonly Dictionary<Int3, List<NetworkSegment>> _crushed = new(); // gone, but nobody has been told yet
    private readonly List<Int3> _crushAfterStep = new();
    private bool _stepping;

    /// <summary>A full solid placed on a segment breaks it, unless its kind may be embedded.</summary>
    private void CrushAt(Int3 cell)
    {
        if (_crushable == 0 || !_world!.IsFullSolid(cell)) return;
        // Put there by the game from the middle of the networks' own step (see INetworkEnvironment),
        // which is walking over the segments: they go at its end, still as part of it.
        if (_stepping)
        {
            _crushAfterStep.Add(cell);
            return;
        }
        for (ushort kind = 0; kind < Catalog.Kinds.Count; kind++)
        {
            if (Catalog.Kinds[kind].Embedded || !Take(cell, kind, destroyed: true, out var gone)) continue;
            if (!_crushed.TryGetValue(cell, out var here)) _crushed[cell] = here = new List<NetworkSegment>();
            here.Add(gone);
        }
    }

    /// <summary>Would something solid put into this cell tear a segment?</summary>
    internal bool WouldBeTorn(Int3 cell)
    {
        if (_crushable == 0) return false;
        for (ushort kind = 0; kind < Catalog.Kinds.Count; kind++)
            if (!Catalog.Kinds[kind].Embedded && _byCell.ContainsKey((cell, kind))) return true;
        return false;
    }

    private void EndStep()
    {
        _stepping = false;
        foreach (var cell in _crushAfterStep) CrushAt(cell);
        _crushAfterStep.Clear();
    }

    private void TellCrushed(Int3 cell)
    {
        if (_crushed.Count == 0 || !_crushed.Remove(cell, out var here)) return;
        int loads = _world!.LoadCount;
        using var telling = _world.Telling();
        foreach (var gone in here)
        {
            if (_world.LoadCount != loads) return;
            SegmentDestroyed?.Invoke(gone);
        }
    }
}
