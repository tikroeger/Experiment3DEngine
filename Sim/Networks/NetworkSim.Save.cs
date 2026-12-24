namespace Sim;

public sealed partial class NetworkSim
{
    /// <summary>Version of the block written by <see cref="Write"/>.</summary>
    public const int SaveVersion = 1;

    /// <summary>
    /// Writes the complete network state: segments with their ids, networks and what is in
    /// the pipes, open ends, nodes with their buffers, the step counter and the ledgers.
    /// Kinds, media and node definitions are written by name. The statistics of the last step are
    /// not saved; they are filled in again by the next step.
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
            w.Write(node.Levels.Length);
            foreach (int level in node.Levels) w.Write(level);
        }
    }

    /// <summary>
    /// Replaces the whole network state with what <see cref="Write"/> stored. The catalog must
    /// already hold every kind and node definition the save uses (looked up by name).
    /// Throws <see cref="InvalidDataException"/> and leaves the state as it was if the data does not fit.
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
                throw new InvalidDataException("Network save uses an unknown segment kind");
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
        var nodes = new NetworkNode[Count(r)];
        for (int i = 0; i < nodes.Length; i++)
        {
            int id = r.ReadInt32();
            string name = r.ReadString();
            if (!Catalog.TryNode(name, out var def) || def == null)
                throw new InvalidDataException($"Network save uses unknown node definition '{name}'");
            var node = new NetworkNode(id, def, new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32()), Catalog)
            {
                Enabled = r.ReadBoolean(),
                Throttle = r.ReadInt32(),
                Priority = r.ReadInt32(),
                LastCycles = r.ReadInt32(),
                TotalCycles = r.ReadInt64(),
            };
            int ports = r.ReadInt32();
            if (ports != node.Levels.Length)
                throw new InvalidDataException($"Node definition '{name}' has a different number of ports than the save");
            for (int p = 0; p < ports; p++) node.Levels[p] = Math.Clamp(r.ReadInt32(), 0, node.Caps[p]);
            if (id >= nextNodeId || (i > 0 && id <= nodes[i - 1].Id))
                throw new InvalidDataException("Network save has node ids out of order");
            nodes[i] = node;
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
        Tick = tick;
        _segs.Clear(); _segs.AddRange(segs);
        _freeSegs.Clear(); _freeSegs.AddRange(freeSegs);
        _nets.Clear(); _nets.AddRange(nets);
        _freeNets.Clear(); _freeNets.AddRange(freeNets);
        _nodes.Clear(); _nodes.AddRange(nodes);
        _nextNodeId = nextNodeId;
        _active.Clear();
        _order.Clear();
        _byCell.Clear();
        _leaks.Clear();
        _segCount = _netCount = _crushable = 0;
        _totals.Clear();
        foreach (var (medium, t) in totals)
        {
            var mine = TotalsFor(Catalog.MediumId(medium));
            mine.Lost = t.Lost; mine.Leaked = t.Leaked; mine.Spilled = t.Spilled; mine.Taken = t.Taken; mine.Emitted = t.Emitted;
        }

        foreach (var s in segs)
        {
            if (s == null) continue;
            _byCell[(s.Cell, s.Kind)] = s.Id;
            _segCount++;
            if (!Catalog.Kinds[s.Kind].Embedded) _crushable++;
            for (int d = 0; d < 6; d++)
                if ((s.OpenEnds & (1 << d)) != 0) _leaks.Add(s.Id * 8 + d);
        }
        foreach (var net in nets)
            if (net != null) _netCount++;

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

    private static int Count(BinaryReader r)
    {
        int n = r.ReadInt32();
        if (n is < 0 or > 1 << 24) throw new InvalidDataException("Network save is corrupt");
        return n;
    }
}
