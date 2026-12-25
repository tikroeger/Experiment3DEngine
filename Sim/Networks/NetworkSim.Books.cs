namespace Sim;

// What a customer wanted and got (meters), and where the heat of each machine came from and went (books). Both are
// for the rules of a game: what is paid, what a day's coal was spent on. Neither changes anything in how the networks run.
//
// Saved in a block of its own, "networks.books", only if there is a meter or the books are kept:
//   byte: are books kept?
//   meters:  int node, byte port, int good from, int good to, long × 5 (wanted, delivered, good, steps, short steps), int × 3 (the last step)
//   nodes:   int id, long × 5 (NodeBook)
//   gone:    text name of a definition, long × 5, long cycles, of machines that are no longer there
//   rooms:   text name of a kind, long
// It is checked by itself before the world is touched, and put in place after the networks; what refers to a node that did not come back goes with it.

/// <summary>
/// Counts what goes through one port of a machine: what it asked for, what it got, and how much of that was good enough.
/// Made by <see cref="NetworkSim.Meter"/> and saved. All totals only ever grow, so a day, a contract or a bill is the difference of two readings.
/// </summary>
public sealed class NetworkMeter
{
    internal NetworkMeter(NetworkNode node, int port) => (Node, Port) = (node, port);

    public NetworkNode Node { get; internal set; }
    public int Port { get; }

    /// <summary>
    /// The least reading of the network at the port (<see cref="NetworkSim.Reading"/>) at which what is delivered counts as
    /// <see cref="Good"/>: the speed a loom needs, the pressure a laundry needs. 0, the default: any.
    /// </summary>
    public int GoodFrom { get; set; }
    /// <summary>The highest such reading; 0, the default: no limit.</summary>
    public int GoodTo { get; set; }

    /// <summary>Units wanted since the beginning: for as long as the machine is switched on (<see cref="NetworkNode.Enabled"/>), its <see cref="NetworkNode.Throttle"/> and <see cref="NetworkNode.Opening"/>.</summary>
    public long Wanted { get; internal set; }
    /// <summary>Units that went through. For a port that gives something, what it gave.</summary>
    public long Delivered { get; internal set; }
    /// <summary>The part of <see cref="Delivered"/> for which the reading was from <see cref="GoodFrom"/> to <see cref="GoodTo"/>.</summary>
    public long Good { get; internal set; }
    /// <summary>Steps in which something was wanted.</summary>
    public long Steps { get; internal set; }
    /// <summary>Of these, those in which less than 95 % of it came.</summary>
    public long ShortSteps { get; internal set; }

    /// <summary>Units wanted in the last step.</summary>
    public int Asks { get; internal set; }
    /// <summary>Units that came in the last step.</summary>
    public int Gets { get; internal set; }
    /// <summary>The reading of its network in the last step.</summary>
    public int Reading { get; internal set; }
    /// <summary>How much of what was wanted in the last step came, 0–1000; 1000 if nothing was.</summary>
    public int Served => Asks > 0 ? (int)Math.Min(1000, Gets * 1000L / Asks) : 1000;
    /// <summary>Is the last reading one that counts as good?</summary>
    public bool IsGood => Reading >= GoodFrom && (GoodTo <= 0 || Reading <= GoodTo);
}

/// <summary>
/// What a machine has done with heat since the beginning, in units of heat (one warms a unit of water by 1 °C). See <see cref="NetworkSim.KeepsBooks"/>.
/// </summary>
/// <param name="Fired">Put into the networks as heat: a fire, a heater.</param>
/// <param name="Brought">Came in with water or steam it took from the world.</param>
/// <param name="Worked">Taken out for work: what became rotation in an engine, or heat a customer drew.</param>
/// <param name="Away">Left the networks through it: exhaust into the open, a safety valve, a tap, a cooling tower.</param>
/// <param name="Passed">Handed from one network to another: a condenser, a heater. Nothing is gained or lost by it.</param>
public readonly record struct NodeBook(long Fired, long Brought, long Worked, long Away, long Passed)
{
    public static NodeBook operator +(NodeBook a, NodeBook b) =>
        new(a.Fired + b.Fired, a.Brought + b.Brought, a.Worked + b.Worked, a.Away + b.Away, a.Passed + b.Passed);
    public static NodeBook operator -(NodeBook a, NodeBook b) =>
        new(a.Fired - b.Fired, a.Brought - b.Brought, a.Worked - b.Worked, a.Away - b.Away, a.Passed - b.Passed);
}

public sealed partial class NetworkSim
{
    internal const string BooksKey = "networks.books";
    internal const int BooksVersion = 1;
    private const int ServedFrom = 950;

    private readonly List<NetworkMeter> _meters = new(); // by id of the node, then port
    private readonly SortedDictionary<string, (NodeBook Book, long Cycles)> _gone = new(StringComparer.Ordinal);
    private long[] _roomOf = Array.Empty<long>(); // by kind
    private bool _keepsBooks;

    // ---- meters ----

    public IReadOnlyList<NetworkMeter> Meters { get { Settle(); return _meters; } }

    /// <summary>The meter at a port of a machine, put there now if there is none. It counts from the next step on, and goes with the machine.</summary>
    /// <param name="port">Which of its ports; without it, the first that is not one to the world.</param>
    public NetworkMeter Meter(NetworkNode node, int port = -1)
    {
        RequireLoaded();
        if (node.Owner != this) throw new ArgumentException("The node is not one of these networks", nameof(node));
        if (port < 0) port = Math.Max(0, Array.FindIndex(node.Ports, p => !p.World));
        if (port >= node.Ports.Length || node.Ports[port].Role is not (NetworkPortRole.Input or NetworkPortRole.Output))
            throw new ArgumentOutOfRangeException(nameof(port), "Only a port that takes in or gives out can have a meter");
        if (MeterOf(node, port) is { } there) return there;
        var meter = new NetworkMeter(node, port);
        AddMeter(meter);
        return meter;
    }

    /// <summary>The meter at a port, if there is one; without a port the first of the machine.</summary>
    public NetworkMeter? MeterOf(NetworkNode node, int port = -1)
    {
        Settle();
        foreach (var meter in _meters)
            if (meter.Node == node && (port < 0 || meter.Port == port)) return meter;
        return null;
    }

    public bool RemoveMeter(NetworkMeter meter)
    {
        RequireLoaded();
        return _meters.Remove(meter);
    }

    private void AddMeter(NetworkMeter meter)
    {
        int at = _meters.Count;
        while (at > 0 && (_meters[at - 1].Node.Id > meter.Node.Id || _meters[at - 1].Node.Id == meter.Node.Id && _meters[at - 1].Port > meter.Port)) at--;
        _meters.Insert(at, meter);
    }

    private void StepMeters()
    {
        foreach (var m in _meters)
        {
            var node = m.Node;
            m.Asks = node.Enabled ? (int)Math.Min((long)Pull(node) * node.Ports[m.Port].Amount, int.MaxValue) : 0;
            m.Gets = Math.Abs(node.Flows[m.Port]);
            m.Reading = ReadingAt(node, m.Port);
            m.Wanted += m.Asks;
            m.Delivered += m.Gets;
            if (m.IsGood) m.Good += m.Gets;
            if (m.Asks == 0) continue;
            m.Steps++;
            if (m.Served < ServedFrom) m.ShortSteps++;
        }
    }

    /// <summary>Cycles a step that a machine is set to run.</summary>
    private static int Pull(NetworkNode node) => (int)(((long)node.Throttle * node.Opening + NetworkNode.Wide - 1) / NetworkNode.Wide);

    /// <summary>What an input still takes in this step.</summary>
    private static int Room(NetworkNode node, int p)
    {
        if (!node.Enabled || OnFlue(node, p)) return 0;
        int room = node.Caps[p] - node.Levels[p];
        // One that asks only for what it uses at once: neither a shortage nor its end is hidden by what waits in it.
        if (node.Def.OnDemand) room = (int)Math.Clamp((long)Pull(node) * node.Ports[p].Amount - node.Levels[p], 0, room);
        return Limit(room, node.Rates[p]);
    }

    // ---- what there is at a port ----

    /// <summary>
    /// What the network at a port shows there now: pressure in hundredths of a bar at the height of the port (for a port of heat °C), the speed of
    /// a shaft, and for a wire how much of what is asked for it gives, 0–1000. 0 if there is none.
    /// </summary>
    public int Reading(NetworkNode node, int port)
    {
        Settle();
        if (_orderDirty) RebuildOrder();
        return ReadingAt(node, port);
    }

    /// <summary>
    /// As <see cref="Reading"/>, but for a wire whether anything feeds it, 1000 or 0, also while nobody asks and however little is left over for one more. It goes by what
    /// the machines did on the last step and what is in them, which is saved, and foresees nothing: a dynamo that has stood still for long counts until what is left in its outlet is drawn.
    /// </summary>
    /// <param name="every">
    /// Of a wire: how many steps the slowest machine on it that is switched on and open takes from one cycle to the next, whether it feeds it just now or not; 0 if there
    /// is none. In between it may seem that there is nothing.
    /// </param>
    /// <param name="fed">The same of those that feed it just now.</param>
    internal int SupplyAt(NetworkNode node, int port, out int every, out int fed)
    {
        (every, fed) = (0, 0);
        Settle();
        if (_orderDirty) RebuildOrder();
        if (node.Segs[port] < 0 || _segs[node.Segs[port]] is not { } seg) return 0;
        if (_nets[seg.Net] is not { Spins: false, Fluid: null } wire) return ReadingAt(node, port);
        bool any = wire.Content > 0;
        for (int i = wire.OutStart; i < wire.InStart; i++)
        {
            var (feeds, p) = (_order[i].Node, _order[i].Port);
            if (!feeds.Enabled) continue;
            int steps = i < wire.StoStart ? StepsForOne(feeds) : 0;
            every = Math.Max(every, steps);
            if (feeds.Levels[p] == 0 && (i >= wire.StoStart || feeds.LastCycles == 0)) continue;
            any = true;
            fed = Math.Max(fed, steps);
        }
        return any ? 1000 : 0;
    }

    /// <summary>Is what a port sits on one that neither turns nor holds a substance? False if there is nothing.</summary>
    internal bool IsWire(NetworkNode node, int port)
    {
        Settle();
        if (_orderDirty) RebuildOrder();
        return node.Segs[port] >= 0 && _segs[node.Segs[port]] is { } seg && _nets[seg.Net] is { Spins: false, Fluid: null };
    }

    /// <summary>
    /// How many steps a machine takes from one cycle to the next, as it is set and as slow as faults make it; while it is still getting going, at most. 0 if it is shut. Faults are
    /// not in the save of the networks but set again before the first step after a load, so this is for the step only.
    /// </summary>
    private static int StepsForOne(NetworkNode node)
    {
        var def = node.Def;
        if (node.Throttle == 0 || node.Opening == 0) return 0;
        if (KeepsNoPace(node)) return 1;
        int aim = AimOf(node);
        long due = (long)aim * def.MaxCycles / Math.Max(1, def.Period); // what comes to it in a step; see Paced
        return due == 0 ? 0 : (int)((FullPace + due - 1) / due) + (node.Pace < aim ? def.Rises : 0);
    }

    private int ReadingAt(NetworkNode node, int p)
    {
        if (node.Segs[p] < 0 || _segs[node.Segs[p]] is not { } seg) return 0; // it may have burst in this very step
        var net = _nets[seg.Net]!;
        if (net.Spins) return SpeedOf(net);
        if (net.Fluid == null) return Stats(net).Satisfied;
        var part = node.Parts![p].Part;
        return part == FluidPart.Heat ? PhaseOf(net).Units / World.TemperatureScale : PressureAt(net, part, node.Cell.Y + node.Ports[p].Offset.Y);
    }

    /// <summary>
    /// How fast a machine could run at once if it were opened fully, as its networks stand, as a share of full speed, 0–1000: an engine by its
    /// steam, a generator by the speed of its shaft. Beside what its <see cref="Meter">meter</see> says it gives, that is what it has in reserve. It says nothing about
    /// how long: an engine may have steam for a minute and a fire that does not keep up. A fire counts in full while there is fuel on it.
    /// </summary>
    public int CouldRun(NetworkNode node)
    {
        Settle();
        if (!node.Enabled || node.Def.Link != null || node.TooCold || node.Def.MaxCycles == 0) return 0;
        if (_orderDirty) RebuildOrder();
        int most = (int)(1000L * node.Throttle / node.Def.MaxCycles);
        for (int p = 0; p < node.Ports.Length && most > 0; p++)
        {
            var port = node.Ports[p];
            if (port.World)
            {
                if (port.Role == NetworkPortRole.Input && node.Levels[p] < port.Amount) most = 0;
                continue;
            }
            if (node.Def.Ram?.In == p || node.Def.AirPump?.In == p || OnFlue(node, p)) continue; // it goes without
            if (node.Segs[p] < 0) return 0;
            int reading = ReadingAt(node, p);
            if (port.Role == NetworkPortRole.Input)
            {
                bool plain = _nets[_segs[node.Segs[p]]!.Net] is { Fluid: null, Spins: false };
                if (plain) most = most * reading / 1000; // how well those are served who are on it
                else if (port.From > 0 && reading < port.From - port.Lifts) most = 0;
                else most = Share(most, reading, port);
            }
            // (Not of a shaft: that it turns as fast as it should is no lack of strength.)
            else if (port.UpTo > 0 && node.Parts?[p].Part is FluidPart.Gas or FluidPart.Liquid && reading >= port.UpTo) most = 0;
        }
        if (node.Def.Ram != null) most = most * RamShare(node) / 1000;
        return Math.Max(0, most * (1000 - node.Slowed) / 1000);
    }

    // ---- books ----

    /// <summary>
    /// Counts for every machine what heat it brought, worked with and let go (<see cref="BookOf(NetworkNode)"/>), and for every kind of pipe what it gave to
    /// the rooms (<see cref="RoomHeat"/>). Off by default; from then on it is in the save. Together with <see cref="HeatBooks"/> it says
    /// where the coal went: what is vented there and is in no machine's book has leaked, burst or been taken away with a pipe.
    /// </summary>
    public bool KeepsBooks
    {
        get { Settle(); return _keepsBooks; }
        set
        {
            RequireLoaded();
            _keepsBooks = value;
            if (value) return;
            _gone.Clear();
            Array.Clear(_roomOf);
            foreach (var node in _nodes) node.Book = default;
        }
    }

    /// <summary>What one machine has done with heat since it has stood there.</summary>
    public NodeBook BookOf(NetworkNode node) => Whole(node.Book, node.Def.Ports);

    /// <summary>What all machines of a definition have done, however they stand, with those that are no longer there.</summary>
    /// <param name="cycles">Cycles they ran since they were built, also before <see cref="KeepsBooks"/> was switched on; times the amount of a port, what went through it: the coal of all fires. For a day, take the difference of two.</param>
    public NodeBook BookOf(string machine, out long cycles)
    {
        Settle();
        cycles = 0;
        NodeBook sum = default;
        if (_gone.TryGetValue(machine, out var gone)) (sum, cycles) = gone;
        foreach (var node in _nodes)
        {
            if (!node.Def.Name.AsSpan().StartsWith(machine) || NameOf(node.Def) != machine) continue;
            sum += node.Book;
            cycles += node.TotalCycles;
        }
        return Catalog.TryNode(machine, out var def) ? Whole(sum, def!.Ports) : Whole(sum, Array.Empty<NetworkPortDef>());
    }

    public NodeBook BookOf(string machine) => BookOf(machine, out _);

    /// <summary>The names of all machines there are or have been since <see cref="KeepsBooks"/>, in alphabetical order.</summary>
    public IReadOnlyList<string> BookedMachines
    {
        get
        {
            Settle();
            var names = new SortedSet<string>(_gone.Keys, StringComparer.Ordinal);
            foreach (var node in _nodes) names.Add(NameOf(node.Def));
            return names.ToArray();
        }
    }

    /// <summary>Heat that the pipes of a kind have given to the rooms, less what they took from them.</summary>
    public long RoomHeat(ushort kind)
    {
        Settle();
        return kind < _roomOf.Length && Catalog.SubstanceOf(kind) is { } of ? _roomOf[kind] / of.HeatUnit : 0;
    }

    /// <summary>The name of a definition without how it is turned.</summary>
    private static string NameOf(NetworkNodeDef def) => def.Name.IndexOf('@') is > 0 and var at ? def.Name[..at] : def.Name;

    /// <summary>Fine units into whole units of heat, by the substance the machine works with.</summary>
    private NodeBook Whole(NodeBook b, IReadOnlyList<NetworkPortDef> ports)
    {
        long unit = SubstanceDef.Water.GasPerLiquid * World.TemperatureScale;
        foreach (var port in ports)
            if (Catalog.HasMedium(port.Medium) && Catalog.PartOf(Catalog.MediumId(port.Medium)).Of is { } of)
            {
                unit = of.HeatUnit;
                break;
            }
        return new(b.Fired / unit, b.Brought / unit, b.Worked / unit, b.Away / unit, b.Passed / unit);
    }

    /// <summary>The books of the whole as they stand, for finding what one machine adds to them.</summary>
    private NodeBook Sum() => new(_fired, _brought, _worked, _vented + _room, 0);

    private void Enter(NetworkNode node, in NodeBook before)
    {
        if (_keepsBooks) node.Book += Sum() - before;
    }

    private void Retire(NetworkNode node)
    {
        _meters.RemoveAll(m => m.Node == node);
        if (!_keepsBooks) return;
        string name = NameOf(node.Def);
        var (book, cycles) = _gone.GetValueOrDefault(name);
        _gone[name] = (book + node.Book, cycles + node.TotalCycles);
    }

    /// <summary>The meters of a machine that is about to be put elsewhere.</summary>
    internal NetworkMeter[] MetersOf(NetworkNode node) => _meters.Count == 0 ? Array.Empty<NetworkMeter>() : _meters.FindAll(m => m.Node == node).ToArray();

    /// <summary>They go on counting at the new node of the same machine: the same objects.</summary>
    internal void HandOn(NetworkMeter[] meters, NetworkNode node)
    {
        foreach (var meter in meters)
        {
            if (_meters.Contains(meter) || meter.Port >= node.Ports.Length) continue;
            meter.Node = node;
            AddMeter(meter);
        }
    }

    // ---- saving ----

    private sealed class SavedBooks
    {
        public bool Keeps;
        public (int Node, byte Port, int From, int To, long[] Totals, int Asks, int Gets, int Reading)[] Meters = Array.Empty<(int, byte, int, int, long[], int, int, int)>();
        public (int Node, NodeBook Book)[] Nodes = Array.Empty<(int, NodeBook)>();
        public (string Name, NodeBook Book, long Cycles)[] Gone = Array.Empty<(string, NodeBook, long)>();
        public (string Kind, long Heat)[] Rooms = Array.Empty<(string, long)>();
    }

    private SavedBooks? _pendingBooks;

    private void AttachBooks(World world) => world.AttachOptionalState(BooksKey, BooksVersion,
        w =>
        {
            var books = _pending != null ? _pendingBooks : SnapshotBooks();
            if (books != null) WriteBooks(w, books);
        },
        (r, _) =>
        {
            var books = ParseBooks(r);
            return () => _pendingBooks = books;
        });

    private SavedBooks? SnapshotBooks()
    {
        if (!_keepsBooks && _meters.Count == 0) return null;
        var s = new SavedBooks
        {
            Keeps = _keepsBooks,
            Meters = _meters.Select(m => (m.Node.Id, (byte)m.Port, m.GoodFrom, m.GoodTo, new[] { m.Wanted, m.Delivered, m.Good, m.Steps, m.ShortSteps }, m.Asks, m.Gets, m.Reading)).ToArray(),
        };
        if (!_keepsBooks) return s;
        s.Nodes = _nodes.Where(n => n.Book != default).Select(n => (n.Id, n.Book)).ToArray();
        s.Gone = _gone.Select(g => (g.Key, g.Value.Book, g.Value.Cycles)).ToArray();
        s.Rooms = _roomOf.Select((heat, kind) => (kind, heat)).Where(r => r.heat != 0).Select(r => (Catalog.Kinds[r.kind].Name, r.heat)).OrderBy(r => r.Name, StringComparer.Ordinal).ToArray();
        return s;
    }

    private static void WriteBooks(BinaryWriter w, SavedBooks s)
    {
        w.Write(s.Keeps);
        w.Write(s.Meters.Length);
        foreach (var m in s.Meters)
        {
            w.Write(m.Node); w.Write(m.Port); w.Write(m.From); w.Write(m.To);
            foreach (long total in m.Totals) w.Write(total);
            w.Write(m.Asks); w.Write(m.Gets); w.Write(m.Reading);
        }
        w.Write(s.Nodes.Length);
        foreach (var (node, book) in s.Nodes) { w.Write(node); Write(w, book); }
        w.Write(s.Gone.Length);
        foreach (var (name, book, cycles) in s.Gone) { w.Write(name); Write(w, book); w.Write(cycles); }
        w.Write(s.Rooms.Length);
        foreach (var (kind, heat) in s.Rooms) { w.Write(kind); w.Write(heat); }

        static void Write(BinaryWriter w, NodeBook b) { w.Write(b.Fired); w.Write(b.Brought); w.Write(b.Worked); w.Write(b.Away); w.Write(b.Passed); }
    }

    private static SavedBooks ParseBooks(BinaryReader r)
    {
        var s = new SavedBooks { Keeps = Flag(r) };
        s.Meters = new (int, byte, int, int, long[], int, int, int)[Count(r, 65)];
        for (int i = 0; i < s.Meters.Length; i++)
        {
            var m = s.Meters[i] = (r.ReadInt32(), r.ReadByte(), r.ReadInt32(), r.ReadInt32(), new[] { Amount(r), Amount(r), Amount(r), Amount(r), Amount(r) }, r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
            if (m.Node < 0 || i > 0 && (m.Node, m.Port).CompareTo((s.Meters[i - 1].Node, s.Meters[i - 1].Port)) <= 0) Bad("meters out of order");
            if (m.Asks < 0 || m.Gets < 0 || m.Totals[2] > m.Totals[1] || m.Totals[4] > m.Totals[3]) Bad("a meter that contradicts itself");
        }
        s.Nodes = new (int, NodeBook)[Count(r, 44)];
        for (int i = 0; i < s.Nodes.Length; i++)
        {
            s.Nodes[i] = (r.ReadInt32(), Book());
            if (s.Nodes[i].Node < 0 || i > 0 && s.Nodes[i].Node <= s.Nodes[i - 1].Node) Bad("books of machines out of order");
        }
        s.Gone = new (string, NodeBook, long)[Count(r, 49)];
        for (int i = 0; i < s.Gone.Length; i++)
        {
            s.Gone[i] = (r.ReadString(), Book(), Amount(r));
            if (s.Gone[i].Name.Length == 0 || i > 0 && string.CompareOrdinal(s.Gone[i].Name, s.Gone[i - 1].Name) <= 0) Bad("books of former machines out of order");
        }
        s.Rooms = new (string, long)[Count(r, 9)];
        for (int i = 0; i < s.Rooms.Length; i++)
        {
            s.Rooms[i] = (r.ReadString(), Any());
            if (s.Rooms[i].Kind.Length == 0 || i > 0 && string.CompareOrdinal(s.Rooms[i].Kind, s.Rooms[i - 1].Kind) <= 0) Bad("books of pipes out of order");
        }
        if (!s.Keeps && (s.Meters.Length == 0 || s.Nodes.Length + s.Gone.Length + s.Rooms.Length > 0)) Bad("books that nobody keeps");
        return s;

        NodeBook Book() => new(Any(), Any(), Any(), Any(), Any());
        long Any()
        {
            long v = r.ReadInt64();
            if (v is < -(1L << 60) or > 1L << 60) Bad("an amount of heat beyond anything a run could reach");
            return v;
        }
    }

    /// <summary>After the networks have been put in place: what it says of a machine that did not come back goes with that.</summary>
    private void ResolveBooks(SavedBooks s)
    {
        _keepsBooks = s.Keeps;
        foreach (var m in s.Meters)
        {
            if (NodeById(m.Node) is not { } node || m.Port >= node.Ports.Length || node.Ports[m.Port].Role is not (NetworkPortRole.Input or NetworkPortRole.Output)) continue;
            _meters.Add(new NetworkMeter(node, m.Port)
            {
                GoodFrom = m.From, GoodTo = m.To, Wanted = m.Totals[0], Delivered = m.Totals[1], Good = m.Totals[2], Steps = m.Totals[3], ShortSteps = m.Totals[4],
                Asks = m.Asks, Gets = m.Gets, Reading = m.Reading,
            });
        }
        foreach (var (id, book) in s.Nodes)
            if (NodeById(id) is { } node) node.Book = book;
        foreach (var (name, book, cycles) in s.Gone) _gone[name] = (book, cycles);
        foreach (var (kind, heat) in s.Rooms)
            if (Catalog.TryKindId(kind, out ushort id)) RoomBook(id) = heat;
    }

    private ref long RoomBook(ushort kind)
    {
        if (_roomOf.Length <= kind) Array.Resize(ref _roomOf, Catalog.Kinds.Count);
        return ref _roomOf[kind];
    }

    private void ResetBooks()
    {
        _keepsBooks = false;
        _meters.Clear();
        _gone.Clear();
        Array.Clear(_roomOf);
    }
}
