namespace Sim;

// The step. In order:
//   1. open ends leak pipe content into the world,
//   2. intakes take from the world into their buffers,
//   3. every network with ports balances: producers and storage → pipes → consumers and storage,
//   4. nodes run their cycles (input buffers → output buffers) if they are warm enough, switch
//      their heat sources on or off, and outlets emit into the world.
// A node's buffers decouple it from its networks, so each network is solved on its own
// and the outcome does not depend on the order of networks. A chain of machines
// passes a change along at one machine per step.
public sealed partial class NetworkSim
{
    private struct Entry
    {
        public NetworkNode Node;
        public int Port;
        public int Net;
        /// <summary>0 producers, 1 storage, 2 consumers.</summary>
        public byte Group;
        public int Priority;
    }

    private static readonly Comparison<Entry> EntryOrder = static (a, b) =>
        a.Net != b.Net ? a.Net.CompareTo(b.Net)
        : a.Group != b.Group ? a.Group.CompareTo(b.Group)
        : a.Priority != b.Priority ? b.Priority.CompareTo(a.Priority)
        : a.Node.Id != b.Node.Id ? a.Node.Id.CompareTo(b.Node.Id)
        : a.Port.CompareTo(b.Port);

    private readonly List<Entry> _order = new();
    private readonly List<Net> _active = new();
    private readonly List<NetworkNode> _heaters = new(); // ascending id
    private readonly Dictionary<Int3, int> _heatSet = new();
    private long[] _want = Array.Empty<long>();
    private long[] _got = Array.Empty<long>();

    /// <summary>Advances every network and node by one step. Meant to run at the material cadence, 10 times a second.</summary>
    public void Step()
    {
        if (_pending != null) LoadPendingState();
        Tick++;
        if (_segCount == 0 && _nodes.Count == 0) return;
        _world?.BeginChange();
        _stepping = true;
        try { StepAll(); }
        finally
        {
            EndStep();
            _world?.EndChange();
        }
        TellDue(); // (as part of a step of the simulation: later, when that is whole)
    }

    private void StepAll()
    {
        if (_orderDirty) RebuildOrder();

        if (_leaks.Count > 0) StepLeaks();
        if (_ailing) StepAiling();
        if (Catalog.AnyVacuum) StepAir();
        if (_draughty.Count > 0) StepDraught();
        StepIntakes();
        foreach (var node in _links) StepLink(node);
        foreach (var net in _active)
            if (net.Fluid != null) SolveFluid(net);
            else if (net.Spins) SolveSpin(net);
            else Solve(net);
        StepNodes();
        if (_heaters.Count > 0) StepHeat();
        if (Catalog.AnyPhysical)
        {
            StepRoom();
            StepStrain();
        }
        if (_meters.Count > 0) StepMeters();
        if (_gauges.Count > 0) StepGauges();
    }

    /// <summary>
    /// Works out which port sits on which network and in what order they are served.
    /// Runs only after segments, valves, nodes or priorities changed, and looks at ports, not segments.
    /// </summary>
    private void RebuildOrder()
    {
        _orderDirty = false;
        foreach (var net in _active)
        {
            net.OutStart = net.StoStart = net.InStart = net.End = 0;
            net.ClearStats();
        }
        _active.Clear();
        _order.Clear();
        _heaters.Clear();
        _links.Clear();
        _openEnds.Clear();
        _draughty.Clear();
        if (Catalog.AnyPhysical)
            foreach (var net in _nets)
                if (net != null) net.Fly = 0;

        foreach (var node in _nodes)
        {
            if (node.Def.Link != null) _links.Add(node);
            if (node.Def.Link is { OpenEnd: true }) _openEnds.Add(node);
            if (node.Heating || node.Def.HeatsTo != null) _heaters.Add(node);
            for (int p = 0; p < node.Segs.Length; p++)
            {
                var port = node.Ports[p];
                node.Segs[p] = -1;
                node.Flows[p] = 0;
                if (port.World) continue;
                if (PortSegment(node, p) is var id && id >= 0)
                {
                    node.Segs[p] = id;
                    if (port.Flywheel > 0) _nets[_segs[id]!.Net]!.Fly += port.Flywheel;
                    if (port.Role == NetworkPortRole.Through) continue;
                    bool storage = port.Role == NetworkPortRole.Storage;
                    _order.Add(new Entry
                    {
                        Node = node,
                        Port = p,
                        Net = _segs[id]!.Net,
                        Group = (byte)(port.Role == NetworkPortRole.Output ? 0 : storage ? 1 : 2),
                        Priority = storage ? 0 : node.Priority,
                    });
                }
            }
        }
        _order.Sort(EntryOrder);
        if (Catalog.AnyFlue)
        {
            foreach (var node in _nodes) NoteDraught(node);
            _draughty.Sort(static (a, b) => a.Net != b.Net ? a.Net.CompareTo(b.Net) : a.Node.Id.CompareTo(b.Node.Id));
        }

        for (int i = 0; i < _order.Count;)
        {
            var net = _nets[_order[i].Net]!;
            int j = i;
            net.OutStart = i;
            while (j < _order.Count && _order[j].Net == net.Id && _order[j].Group == 0) j++;
            net.StoStart = j;
            while (j < _order.Count && _order[j].Net == net.Id && _order[j].Group == 1) j++;
            net.InStart = j;
            while (j < _order.Count && _order[j].Net == net.Id) j++;
            net.End = j;
            _active.Add(net);
            i = j;
        }

        if (_want.Length < _order.Count)
        {
            _want = new long[_order.Count];
            _got = new long[_order.Count];
            _asks = new int[_order.Count];
        }
    }

    private void StepLeaks()
    {
        if (_leaksChanged)
        {
            _leaksChanged = false;
            _leakOrder.Clear();
            _leakOrder.AddRange(_leaks);
        }
        foreach (int key in _leakOrder)
        {
            var seg = _segs[key >> 3]!;
            var net = _nets[seg.Net]!;
            if (net.LeakTick != Tick)
            {
                net.LeakTick = Tick;
                net.LeakAmount = 0;
            }
            if (net.Content == 0 && !Catalog.Kinds[net.Kind].HoldsVacuum) continue; // (into an empty one air comes)
            if (net.Spins) continue;
            var kind = Catalog.Kinds[seg.Kind];
            if (net.Fluid != null)
            {
                LeakFluid(net, kind, seg.Cell + Dirs[key & 7]);
                continue;
            }
            ushort medium = Catalog.MediumOfKind(seg.Kind);
            int amount = (int)Math.Min(kind.LeakRate, net.Content);
            int gone = Math.Clamp(Environment.Emit(seg.Cell + Dirs[key & 7], Catalog.Mediums[medium], amount), 0, amount);
            net.Content -= gone;
            net.LeakAmount += gone;
            TotalsFor(medium).Leaked += gone;
        }
    }

    private void StepIntakes()
    {
        foreach (var node in _nodes)
        {
            var ports = node.Ports;
            for (int p = 0; p < ports.Length; p++)
            {
                var port = ports[p];
                if (!port.World || port.Role != NetworkPortRole.Input) continue;
                int taken = 0;
                if (node.Enabled)
                {
                    int max = Limit(node.Caps[p] - node.Levels[p], port.MaxRate);
                    if (max > 0)
                    {
                        taken = Math.Clamp(Environment.Take(node.Cell + port.Offset, Catalog.Mediums[node.Mediums[p]], max), 0, max);
                        if (node.Heats != null)
                        {
                            var before = Sum();
                            BringIn(node, p, taken, node.Cell + port.Offset);
                            Enter(node, before);
                        }
                        node.Levels[p] += taken;
                        TotalsFor(node.Mediums[p]).Taken += taken;
                    }
                }
                node.Flows[p] = taken;
            }
        }
    }

    private void StepNodes()
    {
        foreach (var node in _nodes)
        {
            var ports = node.Ports;
            var before = Sum();
            int cycles = 0;
            node.TooCold = false;
            if (node.Enabled && node.HasCycle)
            {
                cycles = node.Throttle;
                if (node.Def.NeedsHeat is { } needed && cycles > 0
                    && (_world == null || _world.GetTemperature(node.Cell + node.Def.HeatOffset) < needed))
                {
                    node.TooCold = true;
                    cycles = 0;
                }
                for (int p = 0; p < ports.Length && cycles > 0; p++)
                {
                    var port = ports[p];
                    if (port.Role is NetworkPortRole.Input or NetworkPortRole.Output) cycles = Math.Min(cycles, Able(node, p));
                }
            }
            if (node.HasCycle)
            {
                if (node.Def.Ram != null) cycles = RunRam(node, cycles);
                else if (node.Opening < NetworkNode.Wide || node.Slowed > 0 || node.Pace > 0 || node.Def.Rises > 0 || node.Def.Falls > 0 || node.Def.Period > 1) cycles = Paced(node, cycles);
                if (cycles > 0 && node.Def.AirPump != null) RunAirPump(node, cycles);
                else if (cycles > 0 && node.Def.Ram == null)
                {
                    _made = -1;
                    if (node.Heats != null) PassHeat(node, cycles);
                    for (int p = 0; p < ports.Length; p++)
                    {
                        var port = ports[p];
                        if (port.Role == NetworkPortRole.Input) node.Levels[p] -= OnFlue(node, p) ? 0 : cycles * port.Amount;
                        else if (port.Role == NetworkPortRole.Output) node.Levels[p] += _made >= 0 && node.Def.Expansion!.Work == p ? _made : node.Def.Fire != null ? FireMakes(node, p, cycles) : cycles * port.Amount;
                    }
                }
                node.TotalCycles += cycles;
            }
            node.LastCycles = cycles;

            for (int p = 0; p < ports.Length; p++)
            {
                var port = ports[p];
                if (!port.World || port.Role != NetworkPortRole.Output) continue;
                int gone = 0;
                if (node.Enabled)
                {
                    int amount = Limit(node.Levels[p], port.MaxRate);
                    if (amount > 0)
                    {
                        gone = Math.Clamp(Environment.Emit(node.Cell + port.Offset, Catalog.Mediums[node.Mediums[p]], amount), 0, amount);
                        if (node.Heats != null) WarmBy(node, p, gone, node.Cell + port.Offset);
                        node.Levels[p] -= gone;
                        TotalsFor(node.Mediums[p]).Emitted += gone;
                    }
                }
                node.Flows[p] = -gone;
            }
            Enter(node, before);
        }
    }

    /// <summary>
    /// Keeps the heat sources in step with which nodes ran. Idle heaters are stopped first and
    /// running ones set afterwards, so a cell shared by several heaters never loses its source
    /// while one of them still runs. Where their temperatures differ the highest wins.
    /// </summary>
    private void StepHeat()
    {
        foreach (var node in _heaters)
        {
            if (!node.Heating) continue;
            bool runs = node.LastCycles > 0 && Thermal != null && node.Def.HeatsTo != null;
            // Also stopped if the definition now puts the heat somewhere else than where the source is.
            if (!runs || node.HeatCell != node.Cell + node.Def.HeatOffset) StopHeating(node);
        }
        if (Thermal == null) return;
        _heatSet.Clear();
        foreach (var node in _heaters)
        {
            if (node.LastCycles <= 0 || node.Def.HeatsTo is not { } target) continue;
            node.HeatCell = node.Cell + node.Def.HeatOffset;
            node.Heating = true;
            if (_heatSet.TryGetValue(node.HeatCell, out int hottest) && hottest >= target) continue;
            _heatSet[node.HeatCell] = target;
            Thermal.SetSource(node.HeatCell, target);
        }
    }

    private static int Limit(int amount, int maxRate) => maxRate > 0 ? Math.Min(amount, maxRate) : amount;

    /// <summary>Balances one network for this step.</summary>
    private void Solve(Net net)
    {
        var kind = Catalog.Kinds[net.Kind];
        long volume = (long)net.Segs.Count * kind.VolumePerCell;
        long limit = kind.Capacity > 0 ? kind.Capacity : long.MaxValue;

        // What every port could give or take.
        long offered = 0, demand = 0, chargeRoom = 0, dischargeable = 0, stored = 0, storageCap = 0;
        for (int i = net.OutStart; i < net.StoStart; i++)
        {
            var e = _order[i];
            long w = e.Node.Enabled ? Limit(e.Node.Levels[e.Port], e.Node.Rates[e.Port]) : 0;
            _want[i] = w;
            offered += w;
        }
        for (int i = net.StoStart; i < net.InStart; i++)
        {
            var e = _order[i];
            if (!e.Node.Enabled) continue;
            int level = e.Node.Levels[e.Port], cap = e.Node.Caps[e.Port], rate = e.Node.Rates[e.Port];
            stored += level;
            storageCap += cap;
            dischargeable += Limit(level, rate);
            chargeRoom += Limit(cap - level, rate);
        }
        for (int i = net.InStart; i < net.End; i++)
        {
            var e = _order[i];
            long w = Room(e.Node, e.Port);
            _want[i] = w;
            demand += w;
        }

        long need = Math.Min(demand, limit);
        // Loss is a fixed amount per segment, in thousandths, handed out so that whole units add up exactly over time.
        long lossRate = (long)net.Segs.Count * kind.LossPerCell;
        long lossWanted = need > 0 ? Tick * lossRate / 1000 - (Tick - 1) * lossRate / 1000 : 0;

        // Producers fill what is asked for, then the pipes, then storage.
        long supplied = Math.Max(0, Math.Min(Math.Min(offered, limit), need + lossWanted + (volume - net.Content) + chargeRoom));
        Allot(net.OutStart, net.StoStart, supplied);
        for (int i = net.OutStart; i < net.StoStart; i++)
        {
            var e = _order[i];
            if (e.Node.Heats != null) LetOut(e.Node, e.Port, (int)_got[i]);
            e.Node.Levels[e.Port] -= (int)_got[i];
            e.Node.Flows[e.Port] = -(int)_got[i];
        }
        long pool = net.Content + supplied;

        // Storage makes up a shortfall.
        long discharged = 0;
        if (pool < need + lossWanted && dischargeable > 0)
        {
            discharged = Math.Min(Math.Min(need + lossWanted - pool, dischargeable), limit - supplied);
            pool += discharged;
        }

        long lost = Math.Min(lossWanted, pool);
        pool -= lost;
        long delivered = Math.Min(need, pool);
        pool -= delivered;
        Allot(net.InStart, net.End, delivered);
        for (int i = net.InStart; i < net.End; i++)
        {
            var e = _order[i];
            if (e.Node.Heats != null) BringIn(e.Node, e.Port, (int)_got[i], e.Node.Cell);
            e.Node.Levels[e.Port] += (int)_got[i];
            e.Node.Flows[e.Port] = (int)_got[i];
        }

        // What is left stays in the pipes; what they cannot hold charges storage.
        long content = Math.Min(pool, volume);
        long charged = pool - content;

        if (net.StoStart < net.InStart)
        {
            bool charging = charged > 0;
            for (int i = net.StoStart; i < net.InStart; i++)
            {
                var e = _order[i];
                int level = e.Node.Levels[e.Port], rate = e.Node.Rates[e.Port];
                _want[i] = !e.Node.Enabled ? 0 : charging ? Limit(e.Node.Caps[e.Port] - level, rate) : Limit(level, rate);
            }
            Allot(net.StoStart, net.InStart, charging ? charged : discharged);
            long moved = 0;
            for (int i = net.StoStart; i < net.InStart; i++)
            {
                var e = _order[i];
                moved += _got[i];
                int delta = charging ? (int)_got[i] : -(int)_got[i];
                if (e.Node.Heats != null && delta > 0) BringIn(e.Node, e.Port, delta, e.Node.Cell);
                else if (e.Node.Heats != null) LetOut(e.Node, e.Port, -delta);
                e.Node.Levels[e.Port] += delta;
                e.Node.Flows[e.Port] = delta;
            }
            if (charging && moved < charged)
            {
                // Cannot happen: producers were only asked for what fits. Counted rather than hidden if it ever does.
                lost += charged - moved;
                charged = moved;
            }
            stored += charged - discharged;
        }
        else if (charged > 0)
        {
            lost += charged; // as above
            charged = 0;
        }

        net.Content = content;
        net.Stored = stored;
        net.StorageCap = storageCap;
        net.Offered = offered;
        net.Demand = demand;
        net.Supplied = supplied;
        net.Discharged = discharged;
        net.Delivered = delivered;
        net.Charged = charged;
        net.Lost = lost;
        if (lost > 0) TotalsFor(Catalog.MediumOfKind(net.Kind)).Lost += lost;
    }

    /// <summary>
    /// Shares <paramref name="available"/> among the entries in a range according to <c>_want</c>,
    /// writing <c>_got</c>. Higher priority is served in full first; within one priority
    /// everybody gets the same proportion, and the odd units go to the earliest entries.
    /// </summary>
    private void Allot(int start, int end, long available)
    {
        for (int i = start; i < end;)
        {
            int priority = _order[i].Priority;
            int j = i;
            long sum = 0;
            while (j < end && _order[j].Priority == priority) sum += _want[j++];

            if (available >= sum)
            {
                for (int k = i; k < j; k++) _got[k] = _want[k];
                available -= sum;
            }
            else
            {
                long given = 0;
                for (int k = i; k < j; k++)
                {
                    _got[k] = _want[k] * available / sum;
                    given += _got[k];
                }
                for (int k = i; k < j && given < available; k++)
                {
                    if (_got[k] >= _want[k]) continue;
                    _got[k]++;
                    given++;
                }
                available = 0;
            }
            i = j;
        }
    }
}
