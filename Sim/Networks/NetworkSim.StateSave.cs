namespace Sim;

// Saving what kinds with a substance or a speed, wear, gauges and controls add to a network: the
// state block "networks.state" beside "networks", written only if there is any of it, so that
// games without have the same saves as ever.
//
//   long × 5: the books of heat (fired, brought, worked, to rooms, vented)
//   networks:  int slot, long heat, byte flags (1 creaks, 2 frozen, from version 2 on 4 dry), byte mass (if it holds a substance, its content in the
//              other block is a mass, and this that of one unit of its own medium: 1 for a gas; otherwise 0)
//   wear:      int segment, ushort wear
//   nodes:     int id, int opening, int pace, long due, bool blowing, text name (empty: none), heat of every port's buffer
//   gauges:    name, byte quantity, cell, kind, int value; marks: int at, two texts (empty: none), bool above
//   int next control; controls: int id, int gauge (place in the list), int node, int target, int band, bool opens above, bool enabled
//   news still to be told: byte what, cell, kind, int value, int node, int gauge, int mark, byte sides, int segment
//   from version 2 on, variants: int segment, text name of its kind; the other block has them as the kind they are a variant of
//
// Each list begins with its length; networks, segments, nodes and controls are in ascending order. It is
// checked in the two stages of the other block (NetworkSim.Save.cs): what refers to a slot of it is
// checked against it when both have been read, and put in place with it.
public sealed partial class NetworkSim
{
    internal const string MoreStateKey = "networks.state";
    internal const int MoreStateVersion = 2;
    /// <summary>In a stream of its own: the layout number if the second part follows the first.</summary>
    private const int StreamWithMore = 4, StreamWithNewerMore = 5;
    private const byte CreaksFlag = 1, FrozenFlag = 2, DryFlag = 4;

    private sealed class SavedMore
    {
        public long Fired, Brought, Worked, Room, Vented;
        public (int Net, long Heat, byte Flags, byte Mass)[] Nets = Array.Empty<(int, long, byte, byte)>();
        public (int Seg, int Wear)[] Wear = Array.Empty<(int, int)>();
        public (int Id, int Opening, int Pace, long Due, bool Blowing, string Name, long[] Heats)[] Nodes = Array.Empty<(int, int, int, long, bool, string, long[])>();
        public (string Name, NetworkQuantity Quantity, Int3 Cell, string Kind, int Value, (NetworkMark Mark, bool Above)[] Marks)[] Gauges = Array.Empty<(string, NetworkQuantity, Int3, string, int, (NetworkMark, bool)[])>();
        public int NextControl;
        public (int Id, int Gauge, int Node, int Target, int Band, bool Above, bool Enabled)[] Controls = Array.Empty<(int, int, int, int, int, bool, bool)>();
        public (News News, string Kind)[] News = Array.Empty<(News, string)>();
        public (int Seg, string Kind)[] Variants = Array.Empty<(int, string)>();

        /// <summary>What it says of a network; nothing if it does not name it. (They are in ascending order.)</summary>
        public (long Heat, byte Flags, byte Mass) Of(int net)
        {
            int low = 0, high = Nets.Length - 1;
            while (low <= high)
            {
                int middle = (low + high) / 2;
                if (Nets[middle].Net == net) return (Nets[middle].Heat, Nets[middle].Flags, Nets[middle].Mass);
                if (Nets[middle].Net < net) low = middle + 1;
                else high = middle - 1;
            }
            return default;
        }

        public bool IsEmpty => (Fired | Brought | Worked | Room | Vented) == 0 && NextControl == 0
            && Nets.Length + Wear.Length + Nodes.Length + Gauges.Length + Controls.Length + News.Length + Variants.Length == 0;
    }

    private SavedMore? _pendingMore;
    // While a file is read: what its two blocks said, to be compared when both have been.
    private SavedState? _fileState;
    private SavedMore? _fileMore;

    private void AttachMore(World world)
    {
        world.StatePreparing += () => (_fileState, _fileMore) = (null, null);
        world.StatePrepared += CheckBoth;
        world.AttachOptionalState(MoreStateKey, MoreStateVersion,
            w =>
            {
                var more = _pending != null ? _pendingMore : SnapshotMore();
                if (more is { IsEmpty: false }) WriteMore(w, more);
            },
            (r, version) =>
            {
                var more = _fileMore = ParseMore(r, version);
                return () => _pendingMore = more;
            });
        CheckBoth(); // for blocks that were waiting
    }

    private void CheckBoth()
    {
        if (_fileMore != null) CheckAgainst(_fileState, _fileMore);
        (_fileState, _fileMore) = (null, null);
    }

    /// <summary>For a file loaded while nobody uses networks: damage is found before the world is touched.</summary>
    internal static void CheckMoreState(BinaryReader r, int version) => ParseMore(r, version);

    private static SavedMore ParseMore(BinaryReader r, int version)
    {
        const long most = 1L << 60;
        var s = new SavedMore { Fired = Signed(), Brought = Signed(), Worked = Signed(), Room = Signed(), Vented = Signed() };
        s.Nets = new (int, long, byte, byte)[Count(r, 14)];
        for (int i = 0; i < s.Nets.Length; i++)
        {
            s.Nets[i] = (r.ReadInt32(), Signed(), r.ReadByte(), r.ReadByte());
            var (net, heat, flags, mass) = s.Nets[i];
            if (net < 0 || i > 0 && net <= s.Nets[i - 1].Net) Bad("heat of networks out of order");
            if (flags > (version == 1 ? 3 : 7) || flags + mass == 0 || heat != 0 && mass == 0) Bad("a network with impossible flags");
        }
        s.Wear = new (int, int)[Count(r, 6)];
        for (int i = 0; i < s.Wear.Length; i++)
        {
            s.Wear[i] = (r.ReadInt32(), r.ReadUInt16());
            if (s.Wear[i].Seg < 0 || i > 0 && s.Wear[i].Seg <= s.Wear[i - 1].Seg || s.Wear[i].Wear is 0 or >= Broken) Bad("impossible wear");
        }
        s.Nodes = new (int, int, int, long, bool, string, long[])[Count(r, 26)];
        for (int i = 0; i < s.Nodes.Length; i++)
        {
            int id = r.ReadInt32(), opening = r.ReadInt32(), pace = r.ReadInt32();
            long due = r.ReadInt64();
            bool blowing = Flag(r);
            string name = r.ReadString();
            var heats = new long[Count(r, 8)];
            for (int p = 0; p < heats.Length; p++) heats[p] = Signed();
            if (id < 0 || i > 0 && id <= s.Nodes[i - 1].Id) Bad("nodes out of order");
            if (opening is < 0 or > NetworkNode.Wide || pace is < 0 or > FullPace || due is < 0 or >= FullPace) Bad("a node opened or running beyond its range");
            s.Nodes[i] = (id, opening, pace, due, blowing, name, heats);
        }
        s.Gauges = new (string, NetworkQuantity, Int3, string, int, (NetworkMark, bool)[])[Count(r, 23)];
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < s.Gauges.Length; i++)
        {
            string name = r.ReadString();
            byte quantity = r.ReadByte();
            var cell = Cell(r);
            string kind = r.ReadString();
            int value = r.ReadInt32();
            var marks = new (NetworkMark, bool)[Count(r, 7)];
            for (int m = 0; m < marks.Length; m++) marks[m] = (new NetworkMark(r.ReadInt32(), Text(), Text()), Flag(r));
            if (name.Length == 0 || !names.Add(name) || quantity > (byte)NetworkQuantity.Flow || marks.Length > 1000) Bad("an impossible gauge");
            s.Gauges[i] = (name, (NetworkQuantity)quantity, cell, kind, value, marks);
        }
        s.NextControl = r.ReadInt32();
        s.Controls = new (int, int, int, int, int, bool, bool)[Count(r, 22)];
        for (int i = 0; i < s.Controls.Length; i++)
        {
            var c = s.Controls[i] = (r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), Flag(r), Flag(r));
            if (c.Id < 0 || c.Id >= s.NextControl || i > 0 && c.Id <= s.Controls[i - 1].Id || c.Gauge < 0 || c.Gauge >= s.Gauges.Length) Bad("an impossible control");
        }
        if (s.NextControl < 0) Bad("a negative counter of controls");
        s.News = new (News, string)[Count(r, 39)];
        for (int i = 0; i < s.News.Length; i++)
        {
            byte what = r.ReadByte();
            var cell = Cell(r);
            string kind = r.ReadString();
            var news = new News((NetworkAlarmKind)what, cell, 0, r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadByte(), r.ReadInt32());
            bool mark = news.What is NetworkAlarmKind.MarkReached or NetworkAlarmKind.MarkLeft;
            if (what > (byte)(version == 1 ? NetworkAlarmKind.MarkLeft : NetworkAlarmKind.Dry) || news.Node < -1 || news.Segment < -1 || news.Sides > 63
                || (mark ? news.Gauge < 0 || news.Gauge >= s.Gauges.Length || news.Mark < 0 || news.Mark >= s.Gauges[news.Gauge].Marks.Length : news.Gauge != -1 || news.Mark != -1))
                Bad("impossible news");
            s.News[i] = (news, kind);
        }
        if (version > 1)
        {
            s.Variants = new (int, string)[Count(r, 5)];
            for (int i = 0; i < s.Variants.Length; i++)
            {
                s.Variants[i] = (r.ReadInt32(), r.ReadString());
                if (s.Variants[i].Seg < 0 || i > 0 && s.Variants[i].Seg <= s.Variants[i - 1].Seg || s.Variants[i].Kind.Length == 0) Bad("variants out of order");
            }
        }
        if (s.IsEmpty) Bad("a block that says nothing");
        return s;

        long Signed()
        {
            long v = r.ReadInt64();
            if (v is < -most or > most) Bad("an amount of heat beyond anything a run could reach");
            return v;
        }

        string? Text() => r.ReadString() is { Length: > 0 } text ? text : null;
    }

    private static void CheckAgainst(SavedState? s, SavedMore more)
    {
        if (s == null)
        {
            Bad("heat without networks");
            return;
        }
        foreach (var (net, _, _, _) in more.Nets)
            if (net >= s.Nets.Length || s.Nets[net] < 0) Bad("heat of a network that is not there");
        foreach (var (seg, _) in more.Wear)
            if (seg >= s.Segs.Length || !s.Segs[seg].Present) Bad("wear of a segment that is not there");
        foreach (var (seg, _) in more.Variants)
            if (seg >= s.Segs.Length || !s.Segs[seg].Present) Bad("the kind of a segment that is not there");
        var ports = s.Nodes.ToDictionary(n => n.Id, n => n.Ports.Length);
        foreach (var node in more.Nodes)
            if (!ports.TryGetValue(node.Id, out int count) || node.Heats.Length != 0 && node.Heats.Length != count) Bad("a node that is not there, or has other ports");
        foreach (var control in more.Controls)
            if (!ports.ContainsKey(control.Node)) Bad("a control of a node that is not there");
    }

    private SavedMore SnapshotMore()
    {
        var s = new SavedMore { Fired = _fired, Brought = _brought, Worked = _worked, Room = _room, Vented = _vented, NextControl = _nextControlId };
        if (Catalog.AnyPhysical)
            s.Nets = _nets.Where(n => n != null && (n.Fluid != null || n.Creaks || n.Frozen))
                .Select(n => (n!.Id, n.Heat, (byte)((n.Creaks ? CreaksFlag : 0) | (n.Frozen ? FrozenFlag : 0) | (n.Dry ? DryFlag : 0)),
                    (byte)(n.Fluid == null ? 0 : ForLiquid(n) ? n.Fluid.PerLiquid : 1))).ToArray();
        s.Wear = _segs.Where(g => g is { Wear: > 0 }).Select(g => (g!.Id, g.Wear)).ToArray();
        s.Nodes = _nodes.Where(n => n.Opening != NetworkNode.Wide || n.Pace != 0 || n.Due != 0 || n.Blowing || !string.IsNullOrEmpty(n.Name) || n.Heats != null && Array.Exists(n.Heats, static h => h != 0))
            .Select(n => (n.Id, n.Opening, n.Pace, n.Due, n.Blowing, n.Name ?? "", n.Heats ?? Array.Empty<long>())).ToArray();
        s.Gauges = _gauges.Select(g => (g.Name, g.Quantity, g.Cell, g.Kind, g.Value, g.Marks.Select((m, i) => (m, g.Above[i])).ToArray())).ToArray();
        s.Controls = _controls.Select(c => (c.Id, _gauges.IndexOf(c.Gauge), c.Node.Id, c.Target, c.Band, c.OpensAbove, c.Enabled)).ToArray();
        s.News = _news.Select(n => (n, Catalog.Kinds[n.Kind].Name)).ToArray();
        s.Variants = _segs.Where(g => g != null && Catalog.RootOf(g.Kind) != g.Kind).Select(g => (g!.Id, Catalog.Kinds[g.Kind].Name)).ToArray();
        return s;
    }

    private static void WriteMore(BinaryWriter w, SavedMore s)
    {
        w.Write(s.Fired); w.Write(s.Brought); w.Write(s.Worked); w.Write(s.Room); w.Write(s.Vented);
        w.Write(s.Nets.Length);
        foreach (var (net, heat, flags, mass) in s.Nets) { w.Write(net); w.Write(heat); w.Write(flags); w.Write(mass); }
        w.Write(s.Wear.Length);
        foreach (var (seg, wear) in s.Wear) { w.Write(seg); w.Write((ushort)wear); }
        w.Write(s.Nodes.Length);
        foreach (var n in s.Nodes)
        {
            w.Write(n.Id); w.Write(n.Opening); w.Write(n.Pace); w.Write(n.Due); w.Write(n.Blowing); w.Write(n.Name);
            w.Write(n.Heats.Length);
            foreach (long heat in n.Heats) w.Write(heat);
        }
        w.Write(s.Gauges.Length);
        foreach (var g in s.Gauges)
        {
            w.Write(g.Name); w.Write((byte)g.Quantity); Write(w, g.Cell); w.Write(g.Kind); w.Write(g.Value);
            w.Write(g.Marks.Length);
            foreach (var (mark, above) in g.Marks) { w.Write(mark.At); w.Write(mark.Event ?? ""); w.Write(mark.LeftEvent ?? ""); w.Write(above); }
        }
        w.Write(s.NextControl);
        w.Write(s.Controls.Length);
        foreach (var c in s.Controls) { w.Write(c.Id); w.Write(c.Gauge); w.Write(c.Node); w.Write(c.Target); w.Write(c.Band); w.Write(c.Above); w.Write(c.Enabled); }
        w.Write(s.News.Length);
        foreach (var (n, kind) in s.News)
        {
            w.Write((byte)n.What); Write(w, n.Cell); w.Write(kind);
            w.Write(n.Value); w.Write(n.Node); w.Write(n.Gauge); w.Write(n.Mark); w.Write(n.Sides); w.Write(n.Segment);
        }
        w.Write(s.Variants.Length);
        foreach (var (seg, kind) in s.Variants) { w.Write(seg); w.Write(kind); }
    }

    // ---- putting it in place, from Resolve ----

    /// <summary>The content of a network as the catalog has its kind now: a mass with heat, or only an amount.</summary>
    private void ResolveContent(Net net, long saved, SavedMore? more)
    {
        var (heat, flags, mass) = more?.Of(net.Id) ?? default;
        net.Creaks = (flags & CreaksFlag) != 0;
        net.Frozen = (flags & FrozenFlag) != 0;
        net.Dry = (flags & DryFlag) != 0;
        net.Content = saved;
        if (net.Fluid != null && mass > 0) net.Heat = heat;
        else if (net.Fluid != null)
        {
            // From before the kind had a substance: liquid at the temperature outside, or gas that has just boiled off.
            int boiling = 100 * World.TemperatureScale;
            if (ForLiquid(net))
            {
                net.Content = saved * net.Fluid.PerLiquid;
                net.Heat = Substance.InLiquid(Math.Clamp(Outside, 0, boiling), net.Content);
            }
            else net.Heat = saved * net.Fluid.InGas(boiling);
            _brought += net.Heat;
        }
        else if (mass > 0)
        {
            net.Content /= mass;
            _vented += heat;
        }
    }

    private void ResolveMore(SavedMore more)
    {
        foreach (var (seg, wear) in more.Wear)
            if (_segs[seg] is { } there) there.Wear = wear;
        foreach (var saved in more.Nodes)
        {
            var node = NodeById(saved.Id);
            for (int p = 0; p < saved.Heats.Length; p++)
            {
                // What was cut from a buffer that is smaller now, or carries something else, is gone with its heat.
                if (node?.Heats != null && p < node.Heats.Length && node.Levels[p] > 0 && node.Parts![p].Part is FluidPart.Liquid or FluidPart.Gas) node.Heats[p] = saved.Heats[p];
                else _vented += saved.Heats[p];
            }
            if (node == null) continue;
            node.Opening = saved.Opening;
            node.Pace = saved.Pace;
            node.Due = saved.Due;
            node.Blowing = saved.Blowing && node.Def.Link != null;
            node.Name = saved.Name.Length > 0 ? saved.Name : null;
        }
        foreach (var g in more.Gauges)
        {
            var gauge = new NetworkGauge(g.Name, g.Quantity, g.Cell, g.Kind, g.Marks.Select(m => m.Mark).ToArray()) { Value = g.Value };
            for (int i = 0; i < gauge.Above.Length; i++) gauge.Above[i] = g.Marks[i].Above;
            _gauges.Add(gauge);
        }
        _nextControlId = more.NextControl;
        foreach (var c in more.Controls)
            if (NodeById(c.Node) is { } node)
                _controls.Add(new NetworkControl(c.Id, _gauges[c.Gauge], node) { Target = c.Target, Band = c.Band, OpensAbove = c.Above, Enabled = c.Enabled });
        foreach (var (news, kind) in more.News)
            if (Catalog.TryKindId(kind, out ushort id)) _news.Enqueue(news with { Kind = id });
        if (_gauges.Count + _news.Count > 0) Needed?.Invoke();
    }

    private void ResetMore()
    {
        _generation++;
        _fired = _brought = _worked = _room = _vented = 0;
        _links.Clear();
        _gauges.Clear();
        _controls.Clear();
        _nextControlId = 0;
        _news.Clear();
        foreach (var node in _nodes) node.Owner = null;
    }
}
