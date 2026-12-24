namespace Sim;

// Saving. Write/Read handle one self-contained block; AttachTo makes it part of the world file.
//
// Kinds, media and node definitions are stored by name and looked up in the catalog on
// reading, so the catalog has to be filled first. Inside a world file that is a question of
// order: the block arrives when the world is loaded, usually before the game has
// registered anything. It is therefore only kept, and read on the next Step (or by
// LoadPendingState), by which time the game has set up its catalog as it does for a new world.
//
// Definitions may have changed since the save (rebalancing, a removed machine). Reading
// adapts instead of failing, and every unit that no longer fits is booked as spilled:
//   - a pipe holding more than its kind's volume now allows is cut down to that volume,
//   - a buffer or store above its capacity now is cut down to the capacity,
//   - a port whose medium changed, or that no longer exists, loses what it held,
//   - a node whose definition no longer exists is dropped, with what it held (NodesDroppedOnRead).
// Only a segment of a kind the catalog does not know makes reading fail: a hole in a pipe
// run is not something to paper over.
public sealed partial class NetworkSim
{
    /// <summary>Version of the block written by <see cref="Write"/>. 2 added port media and heat sources to the node records.</summary>
    public const int SaveVersion = 2;

    /// <summary>The key of the networks block in a world file.</summary>
    public const string StateKey = "networks";

    private byte[]? _pendingState;

    /// <summary>Nodes left out by the last <see cref="Read"/> because their definition was not in the catalog.</summary>
    public int NodesDroppedOnRead { get; private set; }

    /// <summary>True while a block loaded with the world is waiting to be read; see <see cref="LoadPendingState"/>.</summary>
    public bool HasPendingState => _pendingState != null;

    /// <summary>
    /// Makes the network state part of every save of <paramref name="world"/> (block
    /// <see cref="StateKey"/>). On loading, the networks are emptied at once and the saved block
    /// is kept until the next <see cref="Step"/> or <see cref="LoadPendingState"/>, so that the
    /// game can fill the catalog first. <see cref="Simulation.Networks"/> calls this.
    /// </summary>
    public void AttachTo(World world)
    {
        world.Reloaded += () =>
        {
            _pendingState = null;
            Reset();
        };
        world.AttachState(StateKey,
            w =>
            {
                if (_pendingState != null) w.Write(_pendingState); // not read yet: hand it on unchanged
                else Write(w);
            },
            r => _pendingState = r.ReadBytes((int)(r.BaseStream.Length - r.BaseStream.Position)));
    }

    /// <summary>
    /// Reads the block that came with a loaded world, if one is waiting. Call it once the catalog
    /// holds the game's kinds and node definitions and the state is wanted before the next step,
    /// e.g. to draw the pipes of a paused game. If reading fails the block is kept.
    /// </summary>
    public void LoadPendingState()
    {
        if (_pendingState == null) return;
        using var r = new BinaryReader(new MemoryStream(_pendingState), System.Text.Encoding.UTF8);
        Read(r);
        _pendingState = null;
    }

    /// <summary>
    /// Writes the complete network state: segments with their ids, networks and what is in
    /// the pipes, open ends, nodes with their buffers, the step counter and the ledgers.
    /// The statistics of the last step are not saved; the next step fills them in again.
    /// </summary>
    public void Write(BinaryWriter w)
    {
        w.Write(SaveVersion);
        w.Write(Tick);

        w.Write(Catalog.Kinds.Count);
        foreach (var kind in Catalog.Kinds) w.Write(kind.Name);

        w.Write(_totals.Count);
        for (int m = 0; m < _totals.Count; m++)
        {
            var t = _totals[m];
            w.Write(Catalog.Mediums[m].Name);
            w.Write(t.Lost); w.Write(t.Leaked); w.Write(t.Spilled); w.Write(t.Taken); w.Write(t.Emitted);
        }

        w.Write(_segs.Count);
        foreach (var s in _segs)
        {
            w.Write(s != null);
            if (s == null) continue;
            w.Write(s.Cell.X); w.Write(s.Cell.Y); w.Write(s.Cell.Z);
            w.Write(s.Kind);
            w.Write(s.Mask);
            w.Write(s.OpenEnds);
            w.Write(s.Closed);
            w.Write(s.Net);
        }
        w.Write(_freeSegs.Count);
        foreach (int id in _freeSegs) w.Write(id);

        w.Write(_nets.Count);
        foreach (var n in _nets)
        {
            w.Write(n != null);
            if (n != null) w.Write(n.Content);
        }
        w.Write(_freeNets.Count);
        foreach (int id in _freeNets) w.Write(id);

        w.Write(_nextNodeId);
        w.Write(_nodes.Count);
        foreach (var node in _nodes)
        {
            w.Write(node.Id);
            w.Write(node.Def.Name);
            w.Write(node.Cell.X); w.Write(node.Cell.Y); w.Write(node.Cell.Z);
            w.Write(node.Enabled);
            w.Write(node.Throttle);
            w.Write(node.Priority);
            w.Write(node.LastCycles);
            w.Write(node.TotalCycles);
            w.Write(node.Heating);
            if (node.Heating) { w.Write(node.HeatCell.X); w.Write(node.HeatCell.Y); w.Write(node.HeatCell.Z); }
            w.Write(node.Levels.Length);
            for (int p = 0; p < node.Levels.Length; p++)
            {
                w.Write(Catalog.Mediums[node.Mediums[p]].Name);
                w.Write(node.Levels[p]);
            }
        }
    }

    /// <summary>
    /// Replaces the whole network state with what <see cref="Write"/> stored, adapting it to the
    /// catalog as it is now (see the notes at the top of this file). Throws
    /// <see cref="InvalidDataException"/> and leaves the state as it was if the data is damaged
    /// or uses a segment kind the catalog does not have.
    /// </summary>
    public void Read(BinaryReader r)
    {
        int version = r.ReadInt32();
        if (version != SaveVersion) throw new InvalidDataException($"Unsupported network save version {version}");
        long tick = r.ReadInt64();

        var kindMap = new ushort[Count(r)];
        for (int i = 0; i < kindMap.Length; i++)
        {
            string name = r.ReadString();
            if (!Catalog.TryKindId(name, out kindMap[i])) kindMap[i] = ushort.MaxValue; // only an error if a segment uses it
        }

        var totals = new (string Medium, Totals T)[Count(r)];
        for (int i = 0; i < totals.Length; i++)
        {
            totals[i] = (r.ReadString(), new Totals
            {
                Lost = r.ReadInt64(), Leaked = r.ReadInt64(), Spilled = r.ReadInt64(), Taken = r.ReadInt64(), Emitted = r.ReadInt64(),
            });
        }

        var segs = new Seg?[Count(r)];
        for (int i = 0; i < segs.Length; i++)
        {
            if (!r.ReadBoolean()) continue;
            var s = new Seg { Id = i, Cell = new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32()) };
            int kind = r.ReadUInt16();
            if (kind >= kindMap.Length || kindMap[kind] == ushort.MaxValue)
                throw new InvalidDataException("Network save uses a segment kind that is not in the catalog");
            s.Kind = kindMap[kind];
            s.Mask = (byte)(r.ReadByte() & 63);
            s.OpenEnds = (byte)(r.ReadByte() & 63);
            s.Closed = r.ReadBoolean();
            s.Net = r.ReadInt32();
            segs[i] = s;
        }
        var freeSegs = new int[Count(r)];
        for (int i = 0; i < freeSegs.Length; i++) freeSegs[i] = r.ReadInt32();

        var nets = new Net?[Count(r)];
        for (int i = 0; i < nets.Length; i++)
            if (r.ReadBoolean()) nets[i] = new Net { Id = i, Content = r.ReadInt64() };
        var freeNets = new int[Count(r)];
        for (int i = 0; i < freeNets.Length; i++) freeNets[i] = r.ReadInt32();

        int nextNodeId = r.ReadInt32();
        int nodeCount = Count(r);
        var nodes = new List<NetworkNode>(nodeCount);
        var spills = new List<(string Medium, long Amount)>();
        var staleSources = new List<Int3>();
        int dropped = 0, lastId = -1;
        for (int i = 0; i < nodeCount; i++)
        {
            int id = r.ReadInt32();
            string name = r.ReadString();
            var cell = new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
            bool enabled = r.ReadBoolean();
            int throttle = r.ReadInt32(), priority = r.ReadInt32(), lastCycles = r.ReadInt32();
            long totalCycles = r.ReadInt64();
            bool heating = r.ReadBoolean();
            Int3 heatCell = heating ? new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32()) : default;
            if (id >= nextNodeId || id <= lastId) throw new InvalidDataException("Network save has node ids out of order");
            lastId = id;

            NetworkNode? node = null;
            if (Catalog.TryNode(name, out var def) && def != null)
            {
                node = new NetworkNode(id, def, cell, Catalog)
                {
                    Enabled = enabled,
                    Throttle = throttle,
                    Priority = priority,
                    LastCycles = Math.Clamp(lastCycles, 0, def.MaxCycles),
                    TotalCycles = totalCycles,
                    Heating = heating,
                    HeatCell = heatCell,
                };
                nodes.Add(node);
            }
            else
            {
                dropped++;
                if (heating) staleSources.Add(heatCell);
            }

            int ports = Count(r);
            for (int p = 0; p < ports; p++)
            {
                string medium = r.ReadString();
                long level = Math.Max(0, r.ReadInt32());
                // A port keeps what it held if it is still there and still carries the same medium.
                if (node != null && p < node.Levels.Length && node.Def.Ports[p].Medium == medium)
                {
                    node.Levels[p] = (int)Math.Min(level, node.Caps[p]);
                    level -= node.Levels[p];
                }
                if (level > 0) spills.Add((medium, level));
            }
        }

        // Check that segments and networks agree before anything is replaced.
        foreach (var s in segs)
        {
            if (s == null) continue;
            if (s.Net < 0 || s.Net >= nets.Length || nets[s.Net] is not { } net)
                throw new InvalidDataException("Network save has a segment without a network");
            if (net.Segs.Count > 0 && net.Kind != s.Kind)
                throw new InvalidDataException("Network save mixes kinds in one network");
            net.Kind = s.Kind;
            s.Index = net.Segs.Count;
            net.Segs.Add(s.Id);
        }
        foreach (var net in nets)
            if (net != null && net.Segs.Count == 0) throw new InvalidDataException("Network save has an empty network");

        // Everything fits: replace the state.
        Reset();
        Tick = tick;
        _segs.AddRange(segs);
        _freeSegs.AddRange(freeSegs);
        _nets.AddRange(nets);
        _freeNets.AddRange(freeNets);
        _nodes.AddRange(nodes);
        _nextNodeId = nextNodeId;
        NodesDroppedOnRead = dropped;
        foreach (var (medium, t) in totals)
        {
            var mine = TotalsFor(Catalog.MediumId(medium));
            mine.Lost = t.Lost; mine.Leaked = t.Leaked; mine.Spilled = t.Spilled; mine.Taken = t.Taken; mine.Emitted = t.Emitted;
        }
        foreach (var (medium, amount) in spills) TotalsFor(Catalog.MediumId(medium)).Spilled += amount;
        foreach (var cell in staleSources) Thermal?.RemoveSource(cell);

        foreach (var s in segs)
        {
            if (s == null) continue;
            _byCell[(s.Cell, s.Kind)] = s.Id;
            _segCount++;
            if (!Catalog.Kinds[s.Kind].Embedded) _crushable++;
            for (int d = 0; d < 6; d++)
                if ((s.OpenEnds & (1 << d)) != 0) _leaks.Add(s.Id * 8 + d);
            _leaksChanged = true;
        }
        foreach (var net in nets)
        {
            if (net == null) continue;
            _netCount++;
            // The kind may hold less per cell than when this was saved.
            long content = Math.Clamp(net.Content, 0, Volume(net));
            if (content < net.Content) TotalsFor(Catalog.MediumOfKind(net.Kind)).Spilled += net.Content - content;
            net.Content = content;
        }

        // Connections follow from the segments, so they are worked out again rather than trusted.
        foreach (var s in segs)
        {
            if (s == null || s.Closed) continue;
            for (int d = 0; d < 6; d++)
            {
                if ((s.Mask & (1 << d)) == 0) continue;
                if (!_byCell.TryGetValue((s.Cell + Dirs[d], s.Kind), out int nid)) continue;
                var n = segs[nid]!;
                if (!n.Closed && (n.Mask & (1 << (d ^ 1))) != 0 && n.Net == s.Net) s.Links |= (byte)(1 << d);
            }
        }
        Touch();
    }

    /// <summary>Removes every segment, network and node and zeroes the step counter and the ledgers.</summary>
    private void Reset()
    {
        foreach (var node in _nodes) StopHeating(node);
        Tick = 0;
        _segs.Clear();
        _freeSegs.Clear();
        _nets.Clear();
        _freeNets.Clear();
        _nodes.Clear();
        _nextNodeId = 0;
        _active.Clear();
        _order.Clear();
        _byCell.Clear();
        _leaks.Clear();
        _leaksChanged = true;
        _totals.Clear();
        _segCount = _netCount = _crushable = 0;
        NodesDroppedOnRead = 0;
        Touch();
    }

    private static int Count(BinaryReader r)
    {
        int n = r.ReadInt32();
        if (n is < 0 or > 1 << 24) throw new InvalidDataException("Network save is corrupt");
        return n;
    }
}
