namespace Sim;

// Saving, in two stages that match the two things a save depends on.
//
// 1. Structure. Parse reads a block into a SavedState and checks everything that can be
//    checked without the game's definitions: counts against the bytes there are, ids, free
//    lists, side masks, flags, amounts that must not be negative, and that segments and
//    networks agree (every network is one connected piece of one kind, and no two networks
//    touch where their segments would join). It changes nothing and throws
//    InvalidDataException on bad data. As part of a world file this runs before the world is
//    touched, so a damaged block fails the load and leaves everything as it was.
//
// 2. Definitions. Kinds, media and node definitions are stored by name, and the game's
//    catalog is usually filled only after the world has been loaded. The checked state is
//    therefore kept and put in place on the next Step, by the first question once the catalog has all it
//    names, or by LoadPendingState once the game has registered its definitions. That stage never fails; it adapts, and books every unit
//    that no longer fits as spilled:
//      - segments of a kind the catalog does not know are dropped, whole networks at a time
//        (SegmentsDroppedOnRead); what their pipes held is spilled,
//      - a node whose definition no longer exists is dropped with what it held (NodesDroppedOnRead),
//      - a pipe, buffer or store that now holds less is cut down to what fits,
//      - a port whose medium changed, or that no longer exists, loses what it held.
//    So a catalog that does not match a save can cost pipes and machines, but can never stop
//    the simulation from stepping.
//
// Layouts. The world file gives every block a version, and that is the layout number here:
//   1  the first layout: an inner version number (always 2), then the body without the
//      kinds' media.
//   2  never written as a block: 2 is the first layout's inner number, kept free so that the
//      number in front of a stream of its own (see below) means one thing.
//   3  no inner number; each kind is stored with the name of its medium, so that the
//      content of a dropped network can be booked to the right ledger.
// Write and Read, for a stream of their own, put the layout number in front: 2 for the first
// layout, 3 for this one.
public sealed partial class NetworkSim
{
    /// <summary>Layout written now; the version of the networks block in a world file.</summary>
    public const int SaveVersion = 3;

    /// <summary>The key of the networks block in a world file.</summary>
    public const string StateKey = "networks";

    private const int LegacyInnerVersion = 2;

    private sealed class SavedNode
    {
        public int Id, Throttle, Priority, LastCycles;
        public string Def = "";
        public Int3 Cell, HeatCell;
        public bool Enabled, Heating;
        public long TotalCycles;
        public (string Medium, int Level)[] Ports = Array.Empty<(string, int)>();
    }

    private struct SavedSeg
    {
        public bool Present, Closed;
        public Int3 Cell;
        public int Kind, Net;
        public byte Mask, OpenEnds;
    }

    /// <summary>A block as read and checked, or the live state on its way out: plain data, names not yet looked up.</summary>
    private sealed class SavedState
    {
        public long Tick;
        public string[] Kinds = Array.Empty<string>();
        /// <summary>Medium of each kind; empty where the layout did not store it.</summary>
        public string[] KindMedia = Array.Empty<string>();
        public (string Medium, long Lost, long Leaked, long Spilled, long Taken, long Emitted)[] Totals = Array.Empty<(string, long, long, long, long, long)>();
        public SavedSeg[] Segs = Array.Empty<SavedSeg>();
        public int[] FreeSegs = Array.Empty<int>();
        /// <summary>Content per network slot; -1 for an empty slot.</summary>
        public long[] Nets = Array.Empty<long>();
        public int[] FreeNets = Array.Empty<int>();
        public int NextNodeId;
        public SavedNode[] Nodes = Array.Empty<SavedNode>();
    }

    private SavedState? _pending;
    private readonly HashSet<int> _heated = new(); // while a save is put in place: nodes whose buffers have their heat from it

    /// <summary>
    /// Nodes left out when the last save was put in place because their definition was not in the catalog.
    /// A game should check this (with <see cref="SegmentsDroppedOnRead"/> and <see cref="LoadProblem"/>)
    /// before it writes over the save it loaded: what was dropped is not in the next save, so
    /// saving after a catalog mismatch loses those nodes for good.
    /// </summary>
    public int NodesDroppedOnRead { get; private set; }

    /// <summary>
    /// Segments left out when the last save was put in place because their kind was not in the catalog.
    /// A game should check this (with <see cref="NodesDroppedOnRead"/> and <see cref="LoadProblem"/>)
    /// before it writes over the save it loaded: what was dropped is not in the next save, so
    /// saving after a catalog mismatch loses those pipes, and what they held, for good.
    /// </summary>
    public int SegmentsDroppedOnRead { get; private set; }

    /// <summary>
    /// Null normally. If putting a save in place failed in a way that should not be possible, the
    /// networks were emptied instead and this says why; stepping goes on regardless.
    /// A game should check this (with <see cref="SegmentsDroppedOnRead"/> and
    /// <see cref="NodesDroppedOnRead"/>) before it writes over the save it loaded: saving
    /// now would replace the networks in the file with the empty ones.
    /// </summary>
    public string? LoadProblem { get; private set; }

    /// <summary>True while a block loaded with the world is waiting to be put in place; see <see cref="LoadPendingState"/>.</summary>
    public bool HasPendingState => _pending != null;

    /// <summary>
    /// Makes the network state part of every save of <paramref name="world"/> (block
    /// <see cref="StateKey"/>). On loading, the block is checked before the world is touched; a
    /// damaged one fails the load. A good one empties the networks at once and waits until the
    /// next <see cref="Step"/> or <see cref="LoadPendingState"/>, or until somebody asks for something
    /// once the catalog holds all it names, so that the game can fill the catalog first. <see cref="Simulation.Networks"/> calls this. If the world already holds a
    /// networks block that nothing has claimed and that block is damaged, this throws
    /// <see cref="InvalidDataException"/>.
    /// </summary>
    public void AttachTo(World world)
    {
        CheckWaiting(world);
        world.Reloaded += () =>
        {
            _pending = null;
            _pendingMore = null;
            _pendingBooks = null;
            _pendingAir = null;
            Reset();
        };
        world.AttachState(StateKey, SaveVersion,
            w => WriteBody(w, _pending ?? Snapshot()), // a block not put in place yet is handed on as it is
            (r, version) =>
            {
                var state = _fileState = Parse(r, version);
                return () =>
                {
                    Reset();
                    _pending = state;
                };
            });
        AttachMore(world);
        AttachBooks(world);
        AttachAir(world);
    }

    /// <summary>
    /// Puts the block that came with a loaded world in place, if one is waiting. Call it once the
    /// catalog holds the game's kinds and node definitions and pipes are to be laid or changed before the
    /// next step; questions do it by themselves. Never throws; see
    /// <see cref="SegmentsDroppedOnRead"/>, <see cref="NodesDroppedOnRead"/> and <see cref="LoadProblem"/>.
    /// </summary>
    public void LoadPendingState()
    {
        if (_pending is not { } state) return;
        var more = _pendingMore;
        var books = _pendingBooks;
        var air = _pendingAir;
        _pending = null;
        _pendingMore = null;
        _pendingBooks = null;
        _pendingAir = null;
        Place(state, more);
        if (books != null) ResolveBooks(books);
        if (air != null) ResolveAir(air);
    }

    /// <summary>
    /// Writes the complete network state to a stream of its own: segments with their ids, networks
    /// and what is in the pipes, open ends, nodes with their buffers, the step counter and the
    /// ledgers. The statistics of the last step are not saved; the next step fills them in again. Meters, the books of single machines and how empty a condenser is are only in the file of a world.
    /// </summary>
    public void Write(BinaryWriter w)
    {
        var more = _pending != null ? _pendingMore : SnapshotMore();
        w.Write(more is { IsEmpty: false } ? StreamWithNewerMore : SaveVersion);
        WriteBody(w, _pending ?? Snapshot());
        if (more is { IsEmpty: false }) WriteMore(w, more);
    }

    /// <summary>
    /// Replaces the whole network state with what <see cref="Write"/> stored, adapting it to the
    /// catalog as it is now (see the notes at the top of this file). Throws
    /// <see cref="InvalidDataException"/> and leaves the state as it was if the data is damaged.
    /// </summary>
    public void Read(BinaryReader r)
    {
        int version = r.ReadInt32();
        if (version is not (LegacyInnerVersion or SaveVersion or StreamWithMore or StreamWithNewerMore))
            throw new InvalidDataException($"Unsupported network save version {version}");
        SavedState state;
        SavedMore? more = null;
        try
        {
            state = ParseBody(r, version);
            if (version >= StreamWithMore) CheckAgainst(state, more = ParseMore(r, version == StreamWithMore ? 1 : MoreStateVersion));
        }
        catch (Exception ex) when (ex is not InvalidDataException)
        {
            throw new InvalidDataException("Network save is damaged", ex); // cut short, or text that is not text
        }
        _pending = null;
        _pendingMore = null;
        _pendingBooks = null;
        _pendingAir = null;
        Place(state, more);
    }

    /// <summary>
    /// Somebody asks: a block that waits is put in place first, so that the answer after a load is the one before it. Only if the catalog
    /// has everything the block names, or a question asked too early would cost pipes and machines; until then the networks are empty.
    /// </summary>
    private void Settle()
    {
        if (_pending is { } state && _world is not { BeingLoaded: true } && Knows(state)) LoadPendingState();
    }

    private bool Knows(SavedState state)
    {
        foreach (var node in state.Nodes)
            if (!Catalog.TryNode(node.Def, out _)) return false;
        foreach (var seg in state.Segs)
            if (seg.Present && !Catalog.TryKindId(state.Kinds[seg.Kind], out _)) return false;
        return true;
    }

    // ---- stage 1: structure ----

    private static SavedState Parse(BinaryReader r, int blockVersion)
    {
        if (blockVersion is not (1 or SaveVersion))
            throw new InvalidDataException($"Unsupported networks block version {blockVersion}");
        if (blockVersion == 1 && r.ReadInt32() != LegacyInnerVersion)
            throw new InvalidDataException("Networks block has an unknown inner version");
        return ParseBody(r, blockVersion);
    }

    private static void Bad(string what) => throw new InvalidDataException($"Network save is damaged: {what}");

    /// <summary>A count, checked against the bytes that are left so that a lying count cannot ask for gigabytes.</summary>
    private static int Count(BinaryReader r, int bytesEach)
    {
        int n = r.ReadInt32();
        long left = r.BaseStream.CanSeek ? r.BaseStream.Length - r.BaseStream.Position : int.MaxValue;
        if (n < 0 || (long)n * bytesEach > left) Bad("a count is larger than the data");
        return n;
    }

    private static bool Flag(BinaryReader r)
    {
        byte b = r.ReadByte();
        if (b > 1) Bad("a flag is neither 0 nor 1");
        return b == 1;
    }

    private static long Amount(BinaryReader r)
    {
        long v = r.ReadInt64();
        if (v < 0) Bad("a negative amount");
        if (v > MaxAmount) Bad("an amount beyond anything a run could reach");
        return v;
    }

    /// <summary>No counter gets near this, and below it the sums made while a save is put in place cannot wrap around.</summary>
    private const long MaxAmount = 1L << 56;

    /// <summary>Adds to a ledger without ever passing <see cref="MaxAmount"/>, beyond which the next load would reject it.</summary>
    private static void Spill(Totals t, long amount) => t.Spilled = amount > MaxAmount - t.Spilled ? MaxAmount : t.Spilled + amount;

    private static Int3 Cell(BinaryReader r) => new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());

    private static SavedState ParseBody(BinaryReader r, int layout)
    {
        var s = new SavedState { Tick = Amount(r) };

        int kinds = Count(r, 1);
        if (kinds > ushort.MaxValue) Bad("too many kinds");
        s.Kinds = new string[kinds];
        s.KindMedia = new string[kinds];
        var names = new HashSet<string>();
        for (int i = 0; i < kinds; i++)
        {
            s.Kinds[i] = r.ReadString();
            s.KindMedia[i] = layout >= 3 ? r.ReadString() : "";
            if (!names.Add(s.Kinds[i])) Bad("a kind is listed twice");
        }

        s.Totals = new (string, long, long, long, long, long)[Count(r, 41)];
        names.Clear();
        for (int i = 0; i < s.Totals.Length; i++)
        {
            s.Totals[i] = (r.ReadString(), Amount(r), Amount(r), Amount(r), Amount(r), Amount(r));
            if (!names.Add(s.Totals[i].Medium)) Bad("a medium has two ledgers");
        }

        s.Segs = new SavedSeg[Count(r, 1)];
        var cells = new Dictionary<(Int3, int), int>();
        int present = 0;
        for (int i = 0; i < s.Segs.Length; i++)
        {
            if (!Flag(r)) continue;
            var seg = new SavedSeg { Present = true, Cell = Cell(r), Kind = r.ReadUInt16(), Mask = r.ReadByte(), OpenEnds = r.ReadByte(), Closed = Flag(r), Net = r.ReadInt32() };
            if (seg.Kind >= kinds) Bad("a segment of a kind that is not listed");
            if (seg.Mask > 63 || (seg.OpenEnds & ~seg.Mask) != 0) Bad("a segment with impossible sides");
            if (!cells.TryAdd((seg.Cell, seg.Kind), i)) Bad("two segments of one kind in one cell");
            s.Segs[i] = seg;
            present++;
        }
        s.FreeSegs = FreeList(r, s.Segs.Length, present, i => s.Segs[i].Present);

        s.Nets = new long[Count(r, 1)];
        present = 0;
        for (int i = 0; i < s.Nets.Length; i++)
        {
            s.Nets[i] = -1;
            if (!Flag(r)) continue;
            s.Nets[i] = Amount(r);
            present++;
        }
        s.FreeNets = FreeList(r, s.Nets.Length, present, i => s.Nets[i] >= 0);
        CheckNetworks(s, cells);

        s.NextNodeId = r.ReadInt32();
        s.Nodes = new SavedNode[Count(r, 40)];
        int lastId = -1;
        for (int i = 0; i < s.Nodes.Length; i++)
        {
            var node = new SavedNode
            {
                Id = r.ReadInt32(), Def = r.ReadString(), Cell = Cell(r), Enabled = Flag(r),
                Throttle = r.ReadInt32(), Priority = r.ReadInt32(), LastCycles = r.ReadInt32(), TotalCycles = Amount(r),
                Heating = Flag(r),
            };
            if (node.Heating) node.HeatCell = Cell(r);
            if (node.Id <= lastId || node.Id >= s.NextNodeId) Bad("node ids out of order");
            if (node.Throttle < 0 || node.LastCycles < 0) Bad("a node with negative cycles");
            lastId = node.Id;
            node.Ports = new (string, int)[Count(r, 5)];
            for (int p = 0; p < node.Ports.Length; p++)
            {
                node.Ports[p] = (r.ReadString(), r.ReadInt32());
                if (node.Ports[p].Level < 0) Bad("a negative amount");
            }
            s.Nodes[i] = node;
        }
        if (s.NextNodeId < 0) Bad("a negative node counter");
        return s;
    }

    /// <summary>The free list must name every empty slot exactly once: ids are handed out from it.</summary>
    private static int[] FreeList(BinaryReader r, int slots, int present, Func<int, bool> used)
    {
        var free = new int[Count(r, 4)];
        if (free.Length != slots - present) Bad("a free list of the wrong length");
        var seen = new HashSet<int>();
        for (int i = 0; i < free.Length; i++)
        {
            free[i] = r.ReadInt32();
            if (free[i] < 0 || free[i] >= slots || used(free[i]) || !seen.Add(free[i])) Bad("a free list naming a slot that is not free");
        }
        return free;
    }

    /// <summary>Segments and networks must tell the same story: each network one connected piece of one kind.</summary>
    private static void CheckNetworks(SavedState s, Dictionary<(Int3, int), int> cells)
    {
        var kindOf = new int[s.Nets.Length];
        var size = new int[s.Nets.Length];
        var first = new int[s.Nets.Length];
        Array.Fill(kindOf, -1);
        for (int i = 0; i < s.Segs.Length; i++)
        {
            ref var seg = ref s.Segs[i];
            if (!seg.Present) continue;
            if (seg.Net < 0 || seg.Net >= s.Nets.Length || s.Nets[seg.Net] < 0) Bad("a segment without a network");
            if (kindOf[seg.Net] == -1)
            {
                kindOf[seg.Net] = seg.Kind;
                first[seg.Net] = i;
            }
            else if (kindOf[seg.Net] != seg.Kind) Bad("a network of mixed kinds");
            size[seg.Net]++;
        }
        for (int n = 0; n < s.Nets.Length; n++)
            if (s.Nets[n] >= 0 && size[n] == 0) Bad("a network without segments");

        // Walk each network from its first segment along the connections its segments allow.
        var seen = new bool[s.Segs.Length];
        var stack = new Stack<int>();
        for (int n = 0; n < s.Nets.Length; n++)
        {
            if (size[n] == 0) continue;
            int reached = 0;
            seen[first[n]] = true;
            stack.Push(first[n]);
            while (stack.Count > 0)
            {
                var seg = s.Segs[stack.Pop()];
                reached++;
                if (seg.Closed) continue;
                for (int d = 0; d < 6; d++)
                {
                    if ((seg.Mask & (1 << d)) == 0 || !cells.TryGetValue((seg.Cell + Dirs[d], seg.Kind), out int other)) continue;
                    var o = s.Segs[other];
                    if (o.Closed || (o.Mask & (1 << (d ^ 1))) == 0) continue;
                    if (o.Net != n) Bad("two networks that are joined");
                    if (seen[other]) continue;
                    seen[other] = true;
                    stack.Push(other);
                }
            }
            if (reached != size[n]) Bad("a network in separate pieces");
        }
    }

    // ---- writing ----

    private SavedState Snapshot()
    {
        var s = new SavedState { Tick = Tick, NextNodeId = _nextNodeId };
        s.Kinds = Catalog.Kinds.Select(k => k.Name).ToArray();
        s.KindMedia = Catalog.Kinds.Select(k => k.Medium).ToArray();
        s.Totals = new (string, long, long, long, long, long)[_totals.Count];
        for (int m = 0; m < _totals.Count; m++)
        {
            var t = _totals[m];
            s.Totals[m] = (Catalog.Mediums[m].Name, t.Lost, t.Leaked, t.Spilled, t.Taken, t.Emitted);
        }
        s.Segs = new SavedSeg[_segs.Count];
        for (int i = 0; i < _segs.Count; i++)
            if (_segs[i] is { } seg)
                s.Segs[i] = new SavedSeg { Present = true, Cell = seg.Cell, Kind = Catalog.RootOf(seg.Kind), Mask = seg.Mask, OpenEnds = seg.OpenEnds, Closed = seg.Closed, Net = seg.Net };
        s.FreeSegs = _freeSegs.ToArray();
        s.Nets = new long[_nets.Count];
        for (int i = 0; i < _nets.Count; i++) s.Nets[i] = _nets[i]?.Content ?? -1;
        s.FreeNets = _freeNets.ToArray();
        s.Nodes = new SavedNode[_nodes.Count];
        for (int i = 0; i < _nodes.Count; i++)
        {
            var node = _nodes[i];
            var saved = new SavedNode
            {
                Id = node.Id, Def = node.Def.Name, Cell = node.Cell, Enabled = node.Enabled, Throttle = node.Throttle,
                Priority = node.Priority, LastCycles = node.LastCycles, TotalCycles = node.TotalCycles,
                Heating = node.Heating, HeatCell = node.Heating ? node.HeatCell : default,
                Ports = new (string, int)[node.Levels.Length],
            };
            for (int p = 0; p < node.Levels.Length; p++) saved.Ports[p] = (Catalog.Mediums[node.Mediums[p]].Name, node.Levels[p]);
            s.Nodes[i] = saved;
        }
        return s;
    }

    private static void Write(BinaryWriter w, Int3 c)
    {
        w.Write(c.X); w.Write(c.Y); w.Write(c.Z);
    }

    /// <summary>Layout 3.</summary>
    private static void WriteBody(BinaryWriter w, SavedState s)
    {
        w.Write(s.Tick);
        w.Write(s.Kinds.Length);
        for (int i = 0; i < s.Kinds.Length; i++)
        {
            w.Write(s.Kinds[i]);
            w.Write(s.KindMedia[i]);
        }
        w.Write(s.Totals.Length);
        foreach (var t in s.Totals)
        {
            w.Write(t.Medium);
            w.Write(t.Lost); w.Write(t.Leaked); w.Write(t.Spilled); w.Write(t.Taken); w.Write(t.Emitted);
        }
        w.Write(s.Segs.Length);
        foreach (var seg in s.Segs)
        {
            w.Write(seg.Present);
            if (!seg.Present) continue;
            Write(w, seg.Cell);
            w.Write((ushort)seg.Kind);
            w.Write(seg.Mask);
            w.Write(seg.OpenEnds);
            w.Write(seg.Closed);
            w.Write(seg.Net);
        }
        w.Write(s.FreeSegs.Length);
        foreach (int id in s.FreeSegs) w.Write(id);
        w.Write(s.Nets.Length);
        foreach (long content in s.Nets)
        {
            w.Write(content >= 0);
            if (content >= 0) w.Write(content);
        }
        w.Write(s.FreeNets.Length);
        foreach (int id in s.FreeNets) w.Write(id);
        w.Write(s.NextNodeId);
        w.Write(s.Nodes.Length);
        foreach (var node in s.Nodes)
        {
            w.Write(node.Id);
            w.Write(node.Def);
            Write(w, node.Cell);
            w.Write(node.Enabled);
            w.Write(node.Throttle);
            w.Write(node.Priority);
            w.Write(node.LastCycles);
            w.Write(node.TotalCycles);
            w.Write(node.Heating);
            if (node.Heating) Write(w, node.HeatCell);
            w.Write(node.Ports.Length);
            foreach (var (medium, level) in node.Ports)
            {
                w.Write(medium);
                w.Write(level);
            }
        }
    }

    // ---- stage 2: definitions ----

    /// <summary>Replaces the state with a checked one, as far as the catalog knows what it names. Does not throw.</summary>
    private void Place(SavedState s, SavedMore? more)
    {
        try
        {
            Resolve(s, more);
        }
        catch (Exception ex)
        {
            // The checks of stage 1 are meant to rule this out. If they ever miss something, empty
            // networks are better than a simulation that throws on every step.
            Reset();
            LoadProblem = ex.Message;
        }
    }

    private void Resolve(SavedState s, SavedMore? more)
    {
        Reset();
        if (more != null) (_fired, _brought, _worked, _room, _vented) = (more.Fired, more.Brought, more.Worked, more.Room, more.Vented);
        Tick = s.Tick;
        _nextNodeId = s.NextNodeId;
        foreach (var t in s.Totals)
        {
            var mine = TotalsFor(Catalog.MediumId(t.Medium));
            mine.Lost = t.Lost; mine.Leaked = t.Leaked; mine.Spilled = t.Spilled; mine.Taken = t.Taken; mine.Emitted = t.Emitted;
        }

        var kindMap = new int[s.Kinds.Length];
        for (int i = 0; i < kindMap.Length; i++) kindMap[i] = Catalog.TryKindId(s.Kinds[i], out ushort id) ? id : -1;

        // Networks first, so that the segments know whether theirs survives.
        var netKind = new int[s.Nets.Length]; // index into the saved kinds
        Array.Fill(netKind, -1);
        foreach (var seg in s.Segs)
            if (seg.Present) netKind[seg.Net] = seg.Kind;
        // Of two in one cell that have become variants of one another since, only the first has room.
        var taken = new HashSet<(Int3, ushort)>();
        var crowded = new HashSet<int>();
        foreach (var seg in s.Segs)
            if (seg.Present && kindMap[seg.Kind] >= 0 && !taken.Add(Key(seg.Cell, (ushort)kindMap[seg.Kind]))) crowded.Add(seg.Net);
        var dropped = new List<int>();
        for (int n = 0; n < s.Nets.Length; n++)
        {
            Net? net = null;
            if (s.Nets[n] >= 0 && kindMap[netKind[n]] >= 0 && !crowded.Contains(n))
            {
                ushort kind = Catalog.RootOf((ushort)kindMap[netKind[n]]);
                net = new Net { Id = n, Kind = kind, Fluid = Catalog.SubstanceOf(kind), Spins = Catalog.Kinds[kind].RatedSpeed > 0 };
                ResolveContent(net, s.Nets[n], more);
            }
            else if (s.Nets[n] >= 0)
            {
                // A kind the catalog no longer has: the network goes, and what was in it is spilled
                // (where the save says what it carried; the first layout did not).
                dropped.Add(n);
                string medium = s.KindMedia[netKind[n]];
                if (medium.Length > 0) Spill(TotalsFor(Catalog.MediumId(medium)), s.Nets[n] / Math.Max((byte)1, more?.Of(n).Mass ?? 1));
                _vented += more?.Of(n).Heat ?? 0;
            }
            _nets.Add(net);
            if (net != null) _netCount++;
        }
        _freeNets.AddRange(s.FreeNets);
        _freeNets.AddRange(dropped);

        dropped.Clear();
        for (int i = 0; i < s.Segs.Length; i++)
        {
            var saved = s.Segs[i];
            Seg? seg = null;
            if (saved.Present && _nets[saved.Net] is { } net)
            {
                seg = new Seg { Id = i, Cell = saved.Cell, Kind = (ushort)kindMap[saved.Kind], Mask = saved.Mask, OpenEnds = saved.OpenEnds, Closed = saved.Closed, Net = net.Id, Index = net.Segs.Count };
                net.Segs.Add(i);
                _byCell[Key(seg.Cell, seg.Kind)] = i;
                _segCount++;
                if (!Catalog.Kinds[seg.Kind].Embedded) _crushable++;
                for (int d = 0; d < 6; d++)
                    if ((seg.OpenEnds & (1 << d)) != 0) _leaks.Add(i * 8 + d);
            }
            else if (saved.Present) dropped.Add(i);
            _segs.Add(seg);
        }
        _freeSegs.AddRange(s.FreeSegs);
        _freeSegs.AddRange(dropped);
        SegmentsDroppedOnRead = dropped.Count;
        _leaksChanged = true;

        // Connections follow from the segments, so they are worked out again rather than stored.
        foreach (var seg in _segs)
        {
            if (seg == null || seg.Closed) continue;
            for (int d = 0; d < 6; d++)
            {
                if ((seg.Mask & (1 << d)) == 0) continue;
                if (!_byCell.TryGetValue(Key(seg.Cell + Dirs[d], seg.Kind), out int other)) continue;
                var o = _segs[other]!;
                if (!o.Closed && (o.Mask & (1 << (d ^ 1))) != 0 && o.Net == seg.Net) seg.Links |= (byte)(1 << d);
            }
        }

        // Kinds that were strangers when this was saved and are variants of one another now join.
        foreach (var seg in _segs)
            if (seg != null && Catalog.RootOf(seg.Kind) != seg.Kind) Link(seg);
        if (more != null)
            foreach (var (id, name) in more.Variants)
                if (_segs[id] is { } seg && Catalog.TryKindId(name, out ushort kind) && Catalog.RootOf(kind) == Catalog.RootOf(seg.Kind)) seg.Kind = kind;

        foreach (var net in _nets)
        {
            if (net == null || net.Fluid != null || net.Spins) continue; // (these hold more under pressure, or turn faster)
            // The kind may hold less per cell than when this was saved.
            long content = Math.Min(net.Content, Volume(net));
            if (content < net.Content) Spill(TotalsFor(Catalog.MediumOfKind(net.Kind)), net.Content - content);
            net.Content = content;
        }

        foreach (var saved in s.Nodes)
        {
            NetworkNode? node = null;
            if (Catalog.TryNode(saved.Def, out var def) && def != null)
            {
                node = new NetworkNode(saved.Id, def, saved.Cell, Catalog)
                {
                    Enabled = saved.Enabled,
                    Throttle = saved.Throttle,
                    Priority = saved.Priority,
                    LastCycles = Math.Min(saved.LastCycles, def.MaxCycles),
                    TotalCycles = saved.TotalCycles,
                    Heating = saved.Heating,
                    HeatCell = saved.HeatCell,
                    Owner = this,
                };
                _nodes.Add(node);
            }
            else
            {
                NodesDroppedOnRead++;
                if (saved.Heating) Thermal?.RemoveSource(saved.HeatCell);
            }

            for (int p = 0; p < saved.Ports.Length; p++)
            {
                var (medium, level) = saved.Ports[p];
                // A port keeps what it held if it is still there and still carries the same medium.
                if (node != null && p < node.Levels.Length && node.Def.Ports[p].Medium == medium)
                {
                    node.Levels[p] = Math.Min(level, node.Caps[p]);
                    level -= node.Levels[p];
                }
                if (level > 0) Spill(TotalsFor(Catalog.MediumId(medium)), level);
            }
        }
        if (more != null) ResolveMore(more);
        foreach (var net in _converted) Convert(net);
        _converted.Clear();
        // Buffers without a word about their heat are from before their medium had a substance.
        foreach (var node in _nodes)
            if (node.Heats != null && !_heated.Contains(node.Id))
                for (int p = 0; p < node.Levels.Length; p++) BringIn(node, p, node.Levels[p], node.Cell);
        _heated.Clear();
        FillWithAir();
        Touch();
    }

    /// <summary>Removes every segment, network and node and zeroes the step counter and the ledgers.</summary>
    private void Reset()
    {
        foreach (var node in _nodes) StopHeating(node);
        ResetMore();
        ResetBooks();
        Tick = 0;
        _segs.Clear();
        _freeSegs.Clear();
        _nets.Clear();
        _freeNets.Clear();
        _nodes.Clear();
        _nextNodeId = 0;
        _active.Clear();
        _order.Clear();
        _heaters.Clear();
        _byCell.Clear();
        _leaks.Clear();
        _leaksChanged = true;
        _totals.Clear();
        _segCount = _netCount = _crushable = 0;
        NodesDroppedOnRead = SegmentsDroppedOnRead = 0;
        LoadProblem = null;
        Touch();
    }
}
