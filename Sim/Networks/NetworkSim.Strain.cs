namespace Sim;

// What pipes, boilers and shafts stand, what becomes of them beyond it, gauges and controls, and
// telling about all of this.
public sealed partial class NetworkSim
{
    /// <summary>Wear at which a segment is gone.</summary>
    public const int Broken = 1000;
    /// <summary>Share of what it stands from which a network creaks, and below which it is quiet again, in thousandths.</summary>
    private const int CreaksFrom = 750, QuietBelow = 650;
    /// <summary>Something that stands only so much heat is dry with less liquid than this in it, in thousandths of its room, and no longer with that much.</summary>
    private const int DryBelow = 100, WetFrom = 150;

    /// <summary>Sets off the explosion of a boiler: cell, radius, power. <see cref="Simulation.Networks"/> hands it to the structure, where it goes off in the same step.</summary>
    public Action<Int3, int, int>? Explosion { get; set; }

    /// <summary>
    /// Which cells of a kind are one piece with this one, itself among them, always in the same order: the vessel of a machine. Null if it is no part of any.
    /// <see cref="Simulation.Networks"/> asks the machines. Networks alone know only what hangs together, and two boilers side by side do.
    /// </summary>
    internal Func<Int3, ushort, List<Int3>?>? BodyOf { get; set; }

    /// <summary>
    /// Warnings and what came of them: creaking, bursting, freezing, safety valves, marks of
    /// gauges. Raised when the step is whole, in the order in which things happened. Handlers may
    /// do anything. One that throws keeps nobody from hearing the rest; its exception comes out at the end.
    /// In a file saved by one is all that has not been told yet.
    /// </summary>
    public event Action<NetworkAlarm>? Alarm;

    private int Stands(Net net)
    {
        int stands = Catalog.Kinds[net.Kind].Stands;
        if (stands == 0) return 0;
        LookAtShape(net);
        return (int)Math.Max(1, (long)stands * (2 * Broken - net.Wear) / (2 * Broken)); // half of it when all but gone
    }

    private static int Strain(int reading, int stands) => stands == 0 || reading <= 0 ? 0 : (int)Math.Min(reading * 1000L / stands, 1_000_000);

    private void StepStrain()
    {
        int nets = _nets.Count; // what a burst leaves behind has its turn on the next step
        for (int n = 0; n < nets; n++)
        {
            if (_nets[n] is not { } net) continue;
            var kind = Catalog.Kinds[net.Kind];
            int reading, wear = 0, heat = 0;
            bool frost = false;
            if (net.Fluid != null)
            {
                var phase = PhaseOf(net);
                if (kind.OpenTop && phase.Gas > 0 && phase.Absolute > Air)
                {
                    // Nothing keeps steam in an open tank.
                    LookAtShape(net);
                    Release(net, FluidPart.Gas, phase.Gas, _segs[net.Weakest]!.Cell);
                    phase = PhaseOf(net);
                }
                bool blocked = Blocked(net, phase);
                if (blocked != net.Frozen)
                {
                    net.Frozen = blocked;
                    LookAtShape(net);
                    Note(new News(blocked ? NetworkAlarmKind.Frozen : NetworkAlarmKind.Thawed, _segs[net.Weakest]!.Cell, _segs[net.Weakest]!.Kind, phase.Ice));
                }
                reading = Gauge(net);
                if (kind.StandsHeat > 0)
                {
                    // Long before it glows: with water in it it never gets far beyond boiling.
                    if (!net.Dry && phase.Units >= 100 * World.TemperatureScale && IsLow(net, phase))
                    {
                        net.Dry = true;
                        LookAtShape(net);
                        Note(new News(NetworkAlarmKind.Dry, _segs[net.Weakest]!.Cell, _segs[net.Weakest]!.Kind, phase.Units / World.TemperatureScale));
                    }
                    else if (net.Dry && (phase.Units < 90 * World.TemperatureScale || phase.Liquid * 1000 >= Volume(net) * WetFrom)) net.Dry = false;
                    heat = Strain(Math.Max(0, phase.Units), kind.StandsHeat * World.TemperatureScale);
                    if (heat > 1000) wear += 1 + (phase.Units / World.TemperatureScale - kind.StandsHeat) / 8;
                }
                if (!kind.StandsFrost && phase.Ice >= 1000 && phase.Liquid * 2 >= Volume(net))
                {
                    frost = wear == 0;
                    wear += 10;
                }
            }
            else if (net.Spins)
            {
                // Friction last, so that what is asked for this step comes first.
                net.Lost = 0;
                if (net.Content > 0 && kind.Friction > 0)
                {
                    long lost = (long)(((Int128)net.Content * kind.Friction + 9_999) / 10_000);
                    net.Content -= lost;
                    net.Lost = lost;
                    TotalsFor(Catalog.MediumOfKind(net.Kind)).Lost += lost;
                }
                reading = kind.Stands > 0 ? SpeedOf(net) : 0;
            }
            else continue;

            int stands = Stands(net), strain = Strain(reading, stands);
            if (stands > 0 && reading > stands) wear += (int)Math.Min(2 + 50L * (reading - stands) / stands, Broken);
            if (wear > 0 || strain >= CreaksFrom || heat >= CreaksFrom)
            {
                LookAtShape(net);
                var seg = _segs[net.Weakest]!;
                if (!net.Creaks)
                {
                    net.Creaks = true;
                    Note(new News(NetworkAlarmKind.Creaking, seg.Cell, seg.Kind, Math.Max(strain, heat)));
                }
                if (wear > 0) WearDown(net, seg, wear, strain, frost);
            }
            // (With water in it, it is as hot as its pressure makes it, and that alone says how near the end it is.)
            else if (strain < QuietBelow && (heat < QuietBelow || !net.Dry)) net.Creaks = false;
        }
    }

    private void WearDown(Net net, Seg seg, int wear, int strain, bool frost)
    {
        seg.Wear = (int)Math.Min((long)seg.Wear + wear, Broken);
        net.ShapeStale = true;
        if (seg.Wear >= Broken) Burst(net, seg, strain, frost);
    }

    /// <summary>
    /// A segment gives way: what is in it comes out (all there is, if it is a boiler that explodes), and its neighbours are left open.
    /// Of a boiler that is a machine all goes at once, with one blast and told once, whatever piece was the first. Another one that touches it
    /// stands, open where they met, and all but empty, as the two were one vessel: it is broken only if the blast is too much for it.
    /// </summary>
    private void Burst(Net net, Seg seg, int strain, bool frost)
    {
        var kind = Catalog.Kinds[seg.Kind];
        bool explodes = kind.Blast > 0 && !frost && (net.Spins || net.Fluid != null && Gauge(net) > 0);
        _body.Clear();
        _body.Add(seg);
        if (kind.Blast > 0 && BodyOf?.Invoke(seg.Cell, seg.Kind) is { } cells)
            foreach (var cell in cells)
                if (cell != seg.Cell && _byCell.TryGetValue(Key(cell, seg.Kind), out int id)) _body.Add(_segs[id]!);
        Note(new News(NetworkAlarmKind.Burst, seg.Cell, seg.Kind, strain, Sides: seg.Mask, Segment: seg.Id));
        foreach (var part in _body) Note(new News(Gone, part.Cell, part.Kind, 0, Sides: part.Mask, Segment: part.Id));
        if (net.Fluid != null)
        {
            var phase = PhaseOf(net);
            int of = net.Segs.Count, share = explodes ? of : _body.Count(part => part.Net == seg.Net);
            PourOut(net, seg.Cell, (long)((Int128)phase.Gas * share / of), (long)((Int128)phase.Liquid * share / of));
        }
        using (_world?.Telling()) if (explodes) Explosion?.Invoke(seg.Cell, kind.BlastRadius, (int)Math.Clamp((long)kind.Blast * Math.Max(strain, 100) / 1000, 1, 1_000_000));
        foreach (var part in _body) Take(part.Cell, part.Kind, destroyed: true, out _);
        _body.Clear();
    }

    /// <summary>What goes with the segment that bursts, that one first. Only while it does.</summary>
    private readonly List<Seg> _body = new();

    private readonly Queue<Int3> _pour = new();
    private readonly HashSet<Int3> _poured = new();

    /// <summary>Into the cell and on through open space to as many cells as it needs, at most 64; what finds no room is spilled.</summary>
    private void PourOut(Net net, Int3 from, long gas, long liquid)
    {
        _pour.Clear();
        _poured.Clear();
        _pour.Enqueue(from);
        _poured.Add(from);
        while ((gas > 0 || liquid > 0) && _pour.TryDequeue(out var cell))
        {
            // (The temperature falls as steam leaves, and part of it is water then.)
            if (gas > 0) gas -= Release(net, FluidPart.Gas, Math.Min(gas, PhaseOf(net).Gas), cell);
            if (liquid > 0) liquid -= Release(net, FluidPart.Liquid, Math.Min(liquid, PhaseOf(net).Liquid), cell);
            if (_world == null) break;
            foreach (var d in Dirs)
                if (_poured.Count < 64 && !_poured.Contains(cell + d) && _world.OpenBetween(cell, cell + d))
                {
                    _poured.Add(cell + d);
                    _pour.Enqueue(cell + d);
                }
        }
    }

    // ---- by hand ----

    /// <summary>
    /// Puts units of a medium into the network a segment belongs to, from outside its books: a boiler that is
    /// half full when the game begins. For kinds with a substance either form of it, at <paramref name="celsius"/>
    /// (without: liquid as warm as the cell, gas at 100 °C), as much as there is room for and as it stands without
    /// creaking. Returns how many went in.
    /// </summary>
    /// <param name="beyond">Also more than it stands: to burst it on purpose.</param>
    public int Put(Int3 cell, ushort kind, string medium, int units, int? celsius = null, bool beyond = false)
    {
        RequireLoaded();
        if (units <= 0 || !_byCell.TryGetValue(Key(cell, kind), out int id)) return 0;
        var net = _nets[_segs[id]!.Net]!;
        ushort m = Catalog.MediumId(medium);
        if (net.Fluid == null)
        {
            if (m != Catalog.MediumOfKind(kind)) return 0;
            if (net.Spins && _orderDirty) CountFlywheels();
            long most = !net.Spins ? Volume(net) : !beyond && Quiet(net) is > 0 and var speed ? Math.Min(Inertia(net) * 4, EnergyAt(net, speed)) : Inertia(net) * 4;
            int fits = (int)Math.Clamp(most - net.Content, 0, units);
            net.Content += fits;
            return fits;
        }
        var (of, part) = Catalog.PartOf(m);
        if (of != net.Fluid || part is not (FluidPart.Liquid or FluidPart.Gas)) return 0;
        int boiling = 100 * World.TemperatureScale;
        int warm = celsius is { } c ? Math.Clamp(c, 0, 1000) * World.TemperatureScale : part == FluidPart.Gas ? boiling : Math.Clamp(CellUnits(cell), 0, boiling);
        int goes = (int)MostToPut(net, part, units, warm, beyond);
        Pour(net, part, goes, warm);
        return goes;
    }

    private void Pour(Net net, FluidPart part, long units, int warm)
    {
        long heat = HeatOf(net.Fluid!, part, units, warm);
        PutIn(net, units * MassOf(net.Fluid!, part), heat);
        _brought += heat;
    }

    private static long MassOf(Substance of, FluidPart part) => part == FluidPart.Liquid ? of.PerLiquid : 1;
    private static long HeatOf(Substance of, FluidPart part, long units, int warm) => part == FluidPart.Liquid ? Substance.InLiquid(warm, units * of.PerLiquid) : units * of.InGas(warm);

    /// <summary>The highest reading at which a network does not creak yet; 0 if it stands everything.</summary>
    private int Quiet(Net net) => Stands(net) is > 0 and var stands ? (int)Math.Max(1, ((long)stands * CreaksFrom - 1) / Broken) : 0;

    /// <summary>How many of these units have room, and are stood without creaking. (Whoever fills a pipe does not mean to burst it.)</summary>
    private long MostToPut(Net net, FluidPart part, long units, int warm, bool beyond = false)
    {
        if (part == FluidPart.Liquid) units = Math.Clamp(Volume(net) - PhaseOf(net).Liquid, 0, units);
        int quiet = beyond ? 0 : Quiet(net);
        if (quiet == 0 || units == 0) return units;
        var (content, heat) = (net.Content, net.Heat);
        int most = Math.Max(quiet, Gauge(net)); // cold water into a boiler that creaks already does it good
        long low = Stood(units) ? units : 0, high = units;
        while (high - low > 1)
        {
            long middle = low + (high - low) / 2;
            if (Stood(middle)) low = middle;
            else high = middle;
        }
        (net.Content, net.Heat, net.Stale) = (content, heat, true);
        return low;

        bool Stood(long n)
        {
            net.Content = content + n * MassOf(net.Fluid!, part);
            net.Heat = heat + HeatOf(net.Fluid!, part, n, warm);
            net.Stale = true;
            return Gauge(net) <= most;
        }
    }

    /// <summary>
    /// Wears a segment down by a blow, a blast or whatever the game likes; <see cref="Broken"/> breaks
    /// any that is whole. Also for kinds without pressure. Returns whether it broke; it is told by <see cref="Alarm"/>.
    /// </summary>
    public bool Damage(Int3 cell, ushort kind, int wear)
    {
        RequireLoaded();
        if (wear <= 0 || !_byCell.TryGetValue(Key(cell, kind), out int id)) return false;
        var seg = _segs[id]!;
        var net = _nets[seg.Net]!;
        _world?.BeginChange();
        try { WearDown(net, seg, wear, StrainOf(net), frost: false); }
        finally { _world?.EndChange(); }
        bool broke = !_byCell.ContainsKey(Key(cell, kind));
        if (broke) TellDue();
        return broke;
    }

    /// <summary>
    /// An explosion has reached these cells: wears and breaks the segments in them whose kind says what they stand.
    /// What there is to tell waits until the networks have their turn.
    /// </summary>
    internal void TakeBlast(List<(Int3 Cell, int Strength)> cells)
    {
        if (!Catalog.FeelsBlasts) return;
        if (_pending != null) LoadPendingState(); // a blast on the very first tick after a load
        _world?.BeginChange();
        try
        {
            foreach (var (cell, strength) in cells)
                for (ushort kind = 0; kind < Catalog.Kinds.Count; kind++)
                {
                    if (Catalog.RootOf(kind) != kind || !_byCell.TryGetValue((cell, kind), out int id)) continue;
                    int stands = Catalog.Kinds[_segs[id]!.Kind].StandsBlast;
                    if (stands == 0) continue;
                    int wear = (int)Math.Min((long)strength * Broken / stands, Broken);
                    if (wear == 0) continue;
                    var net = _nets[_segs[id]!.Net]!;
                    WearDown(net, _segs[id]!, wear, StrainOf(net), frost: false);
                }
        }
        finally { _world?.EndChange(); }
    }

    private int StrainOf(Net net)
    {
        if (net.Spins && _orderDirty) CountFlywheels();
        return net.Fluid != null ? Strain(Gauge(net), Stands(net)) : net.Spins ? Strain(SpeedOf(net), Stands(net)) : 0;
    }

    /// <summary>Takes wear off a segment again; returns how much that was. One that is gone is put back with <see cref="AddSegment"/>.</summary>
    public int Repair(Int3 cell, ushort kind, int wear = Broken)
    {
        RequireLoaded();
        if (wear <= 0 || !_byCell.TryGetValue(Key(cell, kind), out int id)) return 0;
        var seg = _segs[id]!;
        int off = Math.Min(wear, seg.Wear);
        seg.Wear -= off;
        _nets[seg.Net]!.ShapeStale = true;
        return off;
    }

    /// <summary>Wear of a segment, 0–999; 0 if there is none.</summary>
    public int WearOf(Int3 cell, ushort kind)
    {
        Settle();
        return _byCell.TryGetValue(Key(cell, kind), out int id) ? _segs[id]!.Wear : 0;
    }

    /// <summary>The oldest node of that name.</summary>
    public NetworkNode? FindNode(string name)
    {
        Settle();
        foreach (var node in _nodes)
            if (node.Name == name) return node;
        return null;
    }

    /// <summary>The node with an id, if it is there.</summary>
    public NetworkNode? NodeById(int id)
    {
        Settle();
        int low = 0, high = _nodes.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (_nodes[middle].Id == id) return _nodes[middle];
            if (_nodes[middle].Id < id) low = middle + 1;
            else high = middle - 1;
        }
        return null;
    }

    // ---- gauges and controls ----

    private readonly List<NetworkGauge> _gauges = new(); // in the order they were added
    private readonly List<NetworkControl> _controls = new(); // ascending id
    private int _nextControlId;

    public IReadOnlyList<NetworkGauge> Gauges { get { Settle(); return _gauges; } }

    /// <summary>Goes up whenever a gauge is added or taken away. Not saved.</summary>
    internal int GaugeRevision { get; private set; }
    public IReadOnlyList<NetworkControl> Controls { get { Settle(); return _controls; } }

    /// <summary>
    /// Puts a gauge on a segment. The name must be new. Its marks are taken as reached or not from
    /// what it shows now, so nothing is told until that changes.
    /// </summary>
    public NetworkGauge AddGauge(string name, NetworkQuantity quantity, Int3 cell, ushort kind, params ReadOnlySpan<NetworkMark> marks)
    {
        RequireLoaded();
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (FindGauge(name) != null) throw new ArgumentException($"There is already a gauge '{name}'");
        if (marks.Length > 1000) throw new ArgumentException("A gauge can have 1000 marks at most");
        var gauge = new NetworkGauge(name, quantity, cell, Catalog.Kinds[kind].Name, marks.ToArray());
        gauge.Value = Read(gauge);
        for (int i = 0; i < gauge.Above.Length; i++) gauge.Above[i] = gauge.Value >= gauge.Marks[i].At;
        _gauges.Add(gauge);
        GaugeRevision++;
        Needed?.Invoke();
        return gauge;
    }

    /// <summary>A gauge that is hung elsewhere or renamed: a new one in its place, with its marks and with the controls that go by it.</summary>
    internal NetworkGauge Regauge(NetworkGauge old, string name, Int3 cell, ushort kind)
    {
        var gauge = new NetworkGauge(name, old.Quantity, cell, Catalog.Kinds[kind].Name, old.Marks);
        gauge.Value = Read(gauge);
        for (int i = 0; i < gauge.Above.Length; i++) gauge.Above[i] = gauge.Value >= gauge.Marks[i].At;
        _gauges[_gauges.IndexOf(old)] = gauge;
        foreach (var control in _controls) if (control.Gauge == old) control.Gauge = gauge;
        return gauge;
    }

    public NetworkGauge? FindGauge(string name)
    {
        Settle();
        foreach (var gauge in _gauges)
            if (gauge.Name == name) return gauge;
        return null;
    }

    /// <summary>What a gauge of that name shows; 0 if there is none. From the file as long as that waits for the catalog.</summary>
    internal int Shown(string name)
    {
        if (FindGauge(name) is { } gauge) return gauge.Value;
        if (_pending != null && _pendingMore is { } more)
            foreach (var saved in more.Gauges)
                if (saved.Name == name) return saved.Value;
        return 0;
    }

    /// <summary>Takes a gauge away, and the controls that go by it.</summary>
    public bool RemoveGauge(NetworkGauge gauge)
    {
        RequireLoaded();
        int place = _gauges.IndexOf(gauge);
        if (place < 0) return false;
        _gauges.RemoveAt(place);
        GaugeRevision++;
        for (int n = _news.Count; n > 0; n--) // what waits names gauges by their place
            if (_news.Dequeue() is var news && news.Gauge != place) _news.Enqueue(news.Gauge > place ? news with { Gauge = news.Gauge - 1 } : news);
        _controls.RemoveAll(c => c.Gauge == gauge);
        return true;
    }

    /// <summary>What a gauge shows at this moment.</summary>
    public int Read(NetworkGauge gauge)
    {
        Settle();
        if (!Catalog.TryKindId(gauge.Kind, out ushort kind) || !_byCell.TryGetValue(Key(gauge.Cell, kind), out int id)) return 0;
        return Read(_nets[_segs[id]!.Net]!, gauge.Quantity, gauge.Cell.Y);
    }

    /// <summary>What a gauge at a port of a machine would show at this moment; null if the port is on nothing.</summary>
    internal int? ReadingOf(NetworkNode node, int port, NetworkQuantity quantity)
    {
        Settle();
        if (_orderDirty) RebuildOrder();
        return node.Segs[port] < 0 ? null : Read(_nets[_segs[node.Segs[port]]!.Net]!, quantity, node.Cell.Y + node.Ports[port].Offset.Y);
    }

    private int Read(Net net, NetworkQuantity quantity, int y)
    {
        switch (quantity)
        {
            case NetworkQuantity.Pressure: return net.Fluid == null ? 0 : Catalog.Kinds[net.Kind].HoldsVacuum ? Gauge(net) : Math.Max(0, PressureAt(net, FluidPart.Liquid, y));
            case NetworkQuantity.Temperature: return net.Fluid != null ? (int)Math.Floor(PhaseOf(net).Units / (double)World.TemperatureScale) : 0;
            case NetworkQuantity.Satisfied: return Stats(net).Satisfied;
            case NetworkQuantity.Flow: return (int)Math.Min(net.Delivered, int.MaxValue);
            case NetworkQuantity.Draught: return DraughtOn(net);
        }
        TryGetState(net.Id, out var state);
        return quantity switch { NetworkQuantity.Speed => state.Speed, NetworkQuantity.Level => state.Level, _ => state.Strain };
    }

    /// <summary>Has a gauge set a machine or valve from the next step on. Several controls on one node: the last added has its way.</summary>
    /// <param name="target">Shut from this reading on.</param>
    /// <param name="band">Wide open so far below it; 0 for just open or shut.</param>
    /// <param name="opensAbove">The other way round; see <see cref="NetworkControl.OpensAbove"/>.</param>
    public NetworkControl AddControl(NetworkGauge gauge, NetworkNode node, int target, int band = 0, bool opensAbove = false)
    {
        RequireLoaded();
        if (!_gauges.Contains(gauge)) throw new ArgumentException("The gauge is not one of these networks", nameof(gauge));
        if (node.Owner != this) throw new ArgumentException("The node is not one of these networks", nameof(node));
        var control = new NetworkControl(_nextControlId++, gauge, node) { Target = target, Band = band, OpensAbove = opensAbove };
        _controls.Add(control);
        return control;
    }

    public bool RemoveControl(NetworkControl control)
    {
        RequireLoaded();
        return _controls.Remove(control);
    }

    /// <summary>What governs a node, in order.</summary>
    internal NetworkControl[] ControlsOf(NetworkNode node) => _controls.Count == 0 ? Array.Empty<NetworkControl>() : _controls.FindAll(c => c.Node == node).ToArray();

    /// <summary>A machine that is put elsewhere gets a new node. The controls of the old one, dropped with it, go on with the new one: the same objects, in the same place among the others.</summary>
    internal void HandOn(NetworkControl[] controls, NetworkNode node)
    {
        foreach (var control in controls)
        {
            if (!_gauges.Contains(control.Gauge) || _controls.Contains(control)) continue;
            control.Node = node;
            int at = _controls.Count;
            while (at > 0 && _controls[at - 1].Id > control.Id) at--;
            _controls.Insert(at, control);
        }
    }

    private void DropControlsOf(NetworkNode node)
    {
        if (_controls.Count > 0) _controls.RemoveAll(c => c.Node == node);
    }

    private void StepGauges()
    {
        for (int g = 0; g < _gauges.Count; g++)
        {
            var gauge = _gauges[g];
            gauge.Value = Read(gauge);
            for (int i = 0; i < gauge.Above.Length; i++)
            {
                int at = gauge.Marks[i].At;
                bool above = gauge.Value >= (gauge.Above[i] ? at - Math.Max(at, at < 0 && gauge.Quantity == NetworkQuantity.Pressure ? -at : 0) / 20 : at); // a needle that trembles rings once
                if (above == gauge.Above[i]) continue;
                gauge.Above[i] = above;
                ushort kind = Catalog.TryKindId(gauge.Kind, out ushort id) ? id : (ushort)0;
                Note(new News(above ? NetworkAlarmKind.MarkReached : NetworkAlarmKind.MarkLeft, gauge.Cell, kind, gauge.Value, Gauge: g, Mark: i));
            }
        }
        foreach (var control in _controls)
        {
            if (!control.Enabled) continue;
            int goal = control.Opening(control.Gauge.Value), now = control.Node.Opening;
            // A flue answers to its damper at once, so that has to be turned slowly, or the two would chase each other.
            control.Node.Opening = control.Node.Def.Chimney is { Height: > 0 } ? Math.Clamp(goal, now - DamperTurns, now + DamperTurns) : goal;
        }
    }

    // ---- telling ----

    /// <summary>Something to be told. Gauges by their place in the list, nodes by id, so that it can be saved.</summary>
    private readonly record struct News(NetworkAlarmKind What, Int3 Cell, ushort Kind, int Value, int Node = -1, int Gauge = -1, int Mark = -1, byte Sides = 0, int Segment = -1);

    /// <summary>Not an alarm but <see cref="SegmentDestroyed"/>, that comes after the news of a burst: one of its own, so that a file saved by who hears the first still has the second.</summary>
    private const NetworkAlarmKind Gone = (NetworkAlarmKind)255;

    private readonly Queue<News> _news = new();
    private const int MostToldAtOnce = 2000;
    private bool _telling;
    private int _generation;
    /// <summary>Called when there is something that will have to be told outside the step of the world; see <see cref="Simulation.Networks"/>.</summary>
    internal Action? Needed;

    private void Note(News news)
    {
        _news.Enqueue(news);
        Needed?.Invoke();
    }

    /// <summary>Not in the middle of a change of the world, nor inside itself: what a handler sets off is told after what was due before it.</summary>
    internal void TellDue()
    {
        if (_telling || _news.Count == 0 || _world is { IsWhole: false }) return;
        int generation = _generation;
        List<Exception>? errors = null;
        _telling = true;
        using var telling = _world?.Telling();
        try
        {
            // (A handler that breaks something at every news would have no end: the rest is told at the next step.)
            for (int told = 0; told < MostToldAtOnce && generation == _generation && _news.TryDequeue(out var news); told++)
            {
                if (news.What == Gone)
                {
                    var gone = new NetworkSegment(news.Segment, news.Cell, news.Kind, (NetworkSides)news.Sides, NetworkSides.None, NetworkSides.None, false, -1);
                    foreach (var handler in Delegate.EnumerateInvocationList(SegmentDestroyed))
                    {
                        try { handler(gone); }
                        catch (Exception e) { World.Note(e, ref errors); }
                        if (generation != _generation) break; // it has loaded another state
                    }
                    continue;
                }
                var gauge = news.Gauge >= 0 && news.Gauge < _gauges.Count ? _gauges[news.Gauge] : null;
                var mark = gauge != null && news.Mark >= 0 && news.Mark < gauge.Marks.Count ? gauge.Marks[news.Mark] : null;
                if (news.Gauge >= 0 && mark == null) continue; // taken away by a handler before
                var alarm = new NetworkAlarm(news.What, news.Cell, news.Kind, news.Value, news.Node >= 0 ? NodeById(news.Node) : null, gauge, mark);
                foreach (var handler in Delegate.EnumerateInvocationList(Alarm))
                {
                    // One that throws keeps nobody from hearing.
                    try { handler(alarm); }
                    catch (Exception e) { World.Note(e, ref errors); }
                    if (generation != _generation) break;
                }
            }
        }
        finally { _telling = false; }
        World.Throw(errors);
    }
}
