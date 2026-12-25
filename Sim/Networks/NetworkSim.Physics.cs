namespace Sim;

// Kinds with a substance (pipes, tanks and boilers with a temperature and a pressure) and kinds
// with a speed (shafts with momentum). DESIGN.md, section 29.
//
// A network of such a kind is one body: one mass, one heat, everywhere the same temperature and
// pressure. What is in it follows from the two (Substance.Phase) and is worked out only when they
// changed. So a step costs a little per network and per port, whatever the number of segments;
// only the exchange of heat with the rooms goes from segment to segment, an eighth of them a step.
public sealed partial class NetworkSim
{
    /// <summary>
    /// From this share of ice on, 0–1000, nothing liquid gets through, if it fills a quarter of the pipe at
    /// least: a film of ice in an empty one stops nothing, and thaws in what comes.
    /// </summary>
    public const int BlockedByIce = 500;
    private bool Blocked(Net net, in FluidPhase phase) => phase.Ice >= BlockedByIce && phase.Liquid * 4 >= Volume(net);
    /// <summary>Hundredths of a bar per metre of height, for liquids.</summary>
    public const int PressurePerMetre = 10;
    private const int Air = 100; // its pressure
    /// <summary>What warms one cell by 1/32 °C: as much heat as one unit of water gives off in cooling by that.</summary>
    private const int CellHeat = 8;

    private readonly List<NetworkNode> _links = new(); // ascending id

    // ---- the books ----

    private long _fired, _brought, _worked, _room, _vented;

    /// <summary>
    /// Where the heat of the substances came from and went, in fine units (1/32 °C for the mass
    /// of one unit of gas; a unit of heat is 32 × <see cref="SubstanceDef.GasPerLiquid"/> of them).
    /// Always: <c>Held = Fired + Brought − Worked − ToRooms − Vented</c>, to the last unit.
    /// </summary>
    public NetworkHeatBooks HeatBooks
    {
        get
        {
            Settle();
            long held = 0;
            foreach (var net in _nets) held += net?.Heat ?? 0;
            foreach (var node in _nodes)
                if (node.Heats != null) foreach (long h in node.Heats) held += h;
            return new(held, _fired, _brought, _worked, _room, _vented);
        }
    }

    // ---- readings ----

    private int Outside => _world?.AmbientTemperatureUnits ?? 20 * World.TemperatureScale;

    private FluidPhase PhaseOf(Net net)
    {
        long shell = ShellOf(net);
        if (net.Content + shell == 0) return new(Outside, 0, 0, 0, 0);
        if (!net.Stale) return net.Phase;
        net.Stale = false;
        return net.Phase = net.Fluid!.Phase(net.Content, net.Heat, shell, Volume(net), 0);
    }

    private long ShellOf(Net net) => (long)net.Segs.Count * Catalog.Kinds[net.Kind].Shell * net.Fluid!.PerLiquid;
    private bool ForLiquid(Net net) => Catalog.PartOf(Catalog.MediumOfKind(net.Kind)).Part == FluidPart.Liquid;
    /// <summary>Units of the medium the kind is meant for.</summary>
    private long Own(Net net, in FluidPhase phase) => ForLiquid(net) ? phase.Liquid : phase.Gas;

    /// <summary>Looks up what depends on the segments one by one, after they changed: the most worn, the lowest and the highest.</summary>
    private void LookAtShape(Net net)
    {
        if (!net.ShapeStale) return;
        net.ShapeStale = false;
        net.Weakest = -1;
        net.Wear = 0;
        net.Bottom = int.MaxValue;
        net.Top = int.MinValue;
        uint best = 0;
        foreach (int id in net.Segs)
        {
            var seg = _segs[id]!;
            net.Bottom = Math.Min(net.Bottom, seg.Cell.Y);
            net.Top = Math.Max(net.Top, seg.Cell.Y);
            // Among equally worn ones some segment that is not always the first: a mix of its number, which is in the save.
            uint mix = (uint)id * 2654435761u;
            mix ^= mix >> 15;
            if (net.Weakest >= 0 && (seg.Wear < net.Wear || seg.Wear == net.Wear && (mix < best || mix == best && id > net.Weakest))) continue;
            (net.Weakest, net.Wear, best) = (id, seg.Wear, mix);
        }
    }

    /// <summary>What a gauge at the lowest point shows: hundredths of a bar above the air, 0 at least.</summary>
    private int Gauge(Net net)
    {
        var kind = Catalog.Kinds[net.Kind];
        var phase = PhaseOf(net);
        if (kind.HoldsVacuum) return phase.Absolute + AirIn(net) - Air;
        if (!ForLiquid(net)) return Math.Max(0, phase.Absolute - Air);
        long volume = Volume(net);
        if (kind.OpenTop)
        {
            LookAtShape(net);
            return (int)Math.Min(PressurePerMetre * (long)(net.Top - net.Bottom + 1) * phase.Liquid / volume, 1_000_000);
        }
        // The air in a closed pipe is pressed together as it fills.
        long cushion = Air * phase.Liquid / Cushion(volume, phase.Liquid);
        return (int)Math.Min(Math.Max(cushion, phase.Absolute - Air), 1_000_000);
    }

    private static long Cushion(long volume, long liquid) => Math.Max(volume - liquid, Math.Max(volume / 64, 1));

    /// <summary>Pressure at a height, for what moves there. Below that of the air it is negative.</summary>
    private int PressureAt(Net net, FluidPart part, int y)
    {
        if (ForLiquid(net))
        {
            LookAtShape(net);
            return Gauge(net) - PressurePerMetre * (y - net.Bottom);
        }
        return part == FluidPart.Gas && net.Air == 0 ? PhaseOf(net).Absolute - Air : Gauge(net);
    }

    /// <summary>The same for liquid, in 1/1024.</summary>
    private long Fine(Net net, int y)
    {
        if (!ForLiquid(net)) return 1024L * PressureAt(net, FluidPart.Liquid, y);
        LookAtShape(net);
        var phase = PhaseOf(net);
        long volume = Volume(net), height = 1024L * PressurePerMetre;
        long gauge = Catalog.Kinds[net.Kind].OpenTop ? height * (net.Top - net.Bottom + 1) * phase.Liquid / volume
            : Math.Max(1024L * Air * phase.Liquid / Cushion(volume, phase.Liquid), 1024L * (phase.Absolute - Air));
        return gauge - height * (y - net.Bottom);
    }

    /// <summary>How much one more unit adds to the pressure, in 1/1024 of a hundredth of a bar; 0 if next to nothing.</summary>
    private long Slope(Net net, FluidPart part)
    {
        var phase = PhaseOf(net);
        long volume = Volume(net);
        if (part == FluidPart.Gas) return net.Fluid!.PressurePerGas1024(phase.Units, volume - phase.Liquid);
        if (!ForLiquid(net)) return 0;
        if (Catalog.Kinds[net.Kind].OpenTop) return 1024L * PressurePerMetre * (net.Top - net.Bottom + 1) / volume;
        long air = Cushion(volume, phase.Liquid);
        return 1024L * Air * volume / air / air;
    }

    /// <summary>Energy a shaft holds at its rated speed.</summary>
    private long Inertia(Net net) => Volume(net) + net.Fly;

    private int SpeedOf(Net net)
    {
        long rated = Catalog.Kinds[net.Kind].RatedSpeed, inertia = Inertia(net);
        return inertia == 0 ? 0 : (int)Math.Min(Root((Int128)net.Content * rated * rated / inertia), int.MaxValue);
    }

    /// <summary>The energy that goes with a speed.</summary>
    private long EnergyAt(Net net, long speed)
    {
        long rated = Catalog.Kinds[net.Kind].RatedSpeed;
        return (long)Int128.Min(((Int128)Inertia(net) * speed * speed + rated * rated - 1) / (rated * rated), long.MaxValue / 4);
    }

    private static long Root(Int128 value)
    {
        long v = (long)Int128.Min(value, long.MaxValue / 2), r = (long)Math.Sqrt(v);
        while (r > 0 && r > v / r) r--;
        while (r + 1 <= v / (r + 1)) r++;
        return r;
    }

    /// <summary>Everything there is to know about the content of one network: for gauges, rules and views. False if there is no such network.</summary>
    public bool TryGetState(int network, out NetworkState state)
    {
        state = default;
        Settle();
        if (network < 0 || network >= _nets.Count || _nets[network] is not { } net) return false;
        LookAtShape(net);
        var kind = Catalog.Kinds[net.Kind];
        var weakest = _segs[net.Weakest]!;
        if (net.Fluid != null)
        {
            var phase = PhaseOf(net);
            int gauge = Gauge(net), stands = Stands(net);
            state = new(net.Id, gauge, phase.Units / (float)World.TemperatureScale, 0, (int)(phase.Liquid * 1000 / Volume(net)), phase.Liquid, phase.Gas,
                phase.Ice, stands, Strain(gauge, stands), net.Wear, weakest.Cell, net.Creaks, Blocked(net, phase), net.Dry, AirIn(net));
        }
        else if (net.Spins)
        {
            if (_orderDirty) CountFlywheels();
            int speed = SpeedOf(net), stands = Stands(net);
            state = new(net.Id, 0, 0, speed, 0, 0, 0, 0, stands, Strain(speed, stands), net.Wear, weakest.Cell, net.Creaks);
        }
        else state = new(net.Id, 0, 0, 0, Stats(net).Fill, 0, 0, 0, 0, 0, net.Wear, weakest.Cell, false);
        return true;
    }

    /// <summary>What a boiler (a kind that stands only so much heat) has next to none of: the name of its liquid. Null if it has enough, or there is none, or the networks have yet to read their file.</summary>
    internal string? Lacks(Int3 cell, ushort kind)
    {
        if (_pending != null || Catalog.Kinds[kind].StandsHeat == 0 || !_byCell.TryGetValue(Key(cell, kind), out int id)) return null;
        var net = _nets[_segs[id]!.Net]!;
        return net.Fluid != null && (net.Dry || IsLow(net, PhaseOf(net))) ? net.Fluid.Def.Liquid : null;
    }

    private bool IsLow(Net net, in FluidPhase phase) => phase.Liquid * 1000 < Volume(net) * DryBelow;

    /// <summary>The state of the network a segment belongs to; one with Network -1 if there is none.</summary>
    public NetworkState StateAt(Int3 cell, ushort kind) =>
        TryGetState(NetworkAt(cell, kind), out var state) ? state : default(NetworkState) with { Network = -1 };

    private void CountFlywheels()
    {
        foreach (var net in _nets)
            if (net != null) net.Fly = 0;
        foreach (var node in _nodes)
            for (int p = 0; p < node.Ports.Length; p++)
                if (node.Ports[p].Flywheel > 0 && PortSegment(node, p) is var id && id >= 0) _nets[_segs[id]!.Net]!.Fly += node.Ports[p].Flywheel;
    }

    // ---- which segment a port plugs into ----

    /// <summary>
    /// The segment a port sits on, or -1: one of a kind that carries its medium, or else of a kind
    /// that holds the substance the medium belongs to, so that a boiler gives steam and takes water and heat.
    /// </summary>
    private int PortSegment(NetworkNode node, int p)
    {
        var port = node.Ports[p];
        if (port.World) return -1;
        var cell = node.Cell + port.Offset;
        ushort medium = node.Mediums[p];
        foreach (ushort kind in Catalog.KindsOfMedium(medium))
            if (Fits(kind) && _byCell.TryGetValue(Key(cell, kind), out int id)) return id;
        if (Catalog.PartOf(medium) is not { Part: not FluidPart.None } part) return -1;
        for (ushort kind = 0; kind < Catalog.Kinds.Count; kind++)
            if (Catalog.SubstanceOf(kind) is { } holds && (holds == part.Of || part.Part == FluidPart.Heat && holds.Def.Heat == port.Medium)
                && Fits(kind) && _byCell.TryGetValue(Key(cell, kind), out int id)) return id;
        return -1;

        bool Fits(ushort kind) => (port.Kind == null || Catalog.IsKin(kind, port.Kind))
            // Tanks of these kinds are segments, not stores of a node.
            && !(port.Role == NetworkPortRole.Storage && (Catalog.SubstanceOf(kind) != null || Catalog.Kinds[kind].RatedSpeed > 0));
    }

    /// <summary>Would a port take a segment of a kind, if there is one in its cell? For whoever wants to know before a machine is there.</summary>
    internal bool Plugs(NetworkPortDef port, ushort kind)
    {
        if (port.World || (port.Kind != null && !Catalog.IsKin(kind, port.Kind)) || !Catalog.HasMedium(port.Medium)) return false;
        ushort medium = Catalog.MediumId(port.Medium);
        if (Catalog.MediumOfKind(kind) == medium) return true;
        return Catalog.PartOf(medium) is { Part: not FluidPart.None } part && Catalog.SubstanceOf(kind) is { } holds
            && (holds == part.Of || (part.Part == FluidPart.Heat && holds.Def.Heat == port.Medium));
    }

    // ---- moving the substance about ----

    private static long PerUnit(NetworkNode node, int p) => node.Parts![p].Part == FluidPart.Liquid ? node.Parts[p].Of!.PerLiquid : 1;

    /// <summary>Temperature of a cell, or what it is outside without a world.</summary>
    private int CellUnits(Int3 cell) => _world?.GetTemperatureUnits(cell) ?? Outside;

    /// <summary>Books the heat of units that come into a port's buffer from somewhere that knows no heat: liquid as warm as the cell, gas as it boils off. Before the level changes.</summary>
    internal void BringIn(NetworkNode node, int p, int units, Int3 from)
    {
        var (of, part) = node.Parts![p];
        if (units <= 0 || part is FluidPart.None or FluidPart.Heat) return;
        int boiling = 100 * World.TemperatureScale;
        long heat = part == FluidPart.Gas ? units * of!.InGas(boiling) : Substance.InLiquid(Math.Clamp(CellUnits(from), 0, boiling), units * (long)of!.PerLiquid);
        node.Heats![p] += heat;
        _brought += heat;
    }

    /// <summary>Takes the share of heat that goes with some units out of a port's buffer. Before the level changes.</summary>
    private static long Draw(NetworkNode node, int p, int units)
    {
        if (units <= 0 || node.Parts![p].Part is FluidPart.None or FluidPart.Heat) return 0;
        long heat = units >= node.Levels[p] ? node.Heats![p] : (long)((Int128)node.Heats![p] * units / node.Levels[p]);
        node.Heats[p] -= heat;
        return heat;
    }

    /// <summary>The same for units that leave for where no heat is counted.</summary>
    internal void LetOut(NetworkNode node, int p, int units) => _vented += Draw(node, p, units);

    /// <summary>For units an outlet has put into the world: they warm or cool the cell to between its temperature and theirs.</summary>
    private void WarmBy(NetworkNode node, int p, int units, Int3 cell)
    {
        var (of, part) = node.Parts![p];
        if (units <= 0 || part is FluidPart.None or FluidPart.Heat) return;
        long mass = units * PerUnit(node, p), heat = Draw(node, p, units);
        _vented += heat;
        Warm(cell, mass, (int)Math.Clamp((heat - (part == FluidPart.Gas ? of!.Latent * units : 0)) / mass, 0, Substance.Hottest));
    }

    private void Warm(Int3 cell, long mass, int units)
    {
        if (_world == null || mass <= 0) return;
        int now = _world.GetTemperatureUnits(cell);
        _world.SetTemperatureUnits(cell, (int)((now * (long)CellHeat + units * mass) / (CellHeat + mass)));
    }

    /// <summary>Takes units of one form out of a network; returns their heat. There must be that many.</summary>
    private long TakeOut(Net net, FluidPart part, long units)
    {
        if (units <= 0) return 0;
        var phase = PhaseOf(net);
        long mass = part == FluidPart.Liquid ? units * net.Fluid!.PerLiquid : units;
        long heat = part == FluidPart.Liquid ? Substance.InLiquid(phase.Units, mass) : units * net.Fluid!.InGas(phase.Units);
        if (heat > net.Heat) heat = Math.Max(net.Heat, 0); // the odd units of gas in cold liquid have none of the heat of gas
        net.Content -= mass;
        if (net.Content == 0 && ShellOf(net) == 0) heat = net.Heat;
        net.Heat -= heat;
        net.Stale = true;
        if (net.OutTick != Tick) (net.OutTick, net.Out) = (Tick, 0);
        net.Out += mass;
        return heat;
    }

    private void PutIn(Net net, long mass, long heat)
    {
        net.Content += mass;
        net.Heat += heat;
        net.Stale = true;
    }

    /// <summary>How many units of one form a network can let out now: what there is of it, and what its kind still lets pass in this step.</summary>
    private long CanLeave(Net net, FluidPart part)
    {
        var phase = PhaseOf(net);
        if (part == FluidPart.Liquid && Blocked(net, phase)) return 0;
        long there = part == FluidPart.Liquid ? phase.Liquid * (1000 - phase.Ice) / 1000 : phase.Units < 0 || phase.Ice > 0 ? 0 : phase.Gas;
        long capacity = Catalog.Kinds[net.Kind].Capacity;
        if (capacity == 0) return there;
        if (ForLiquid(net)) capacity *= net.Fluid!.PerLiquid;
        long left = Math.Max(0, capacity - (net.OutTick == Tick ? net.Out : 0));
        return Math.Min(there, part == FluidPart.Liquid ? left / net.Fluid!.PerLiquid : left);
    }

    /// <summary>How many units of one form go in against a pressure of at most <paramref name="upTo"/> at a height (0: whatever it is).</summary>
    private long CanEnter(Net net, FluidPart part, int upTo, int y)
    {
        var phase = PhaseOf(net);
        long volume = Volume(net);
        if (part == FluidPart.Gas)
        {
            if (phase.Liquid >= volume - volume / 32) return 0; // full of water: somebody has to let it out first
            if (upTo == 0) return long.MaxValue / 1024;
            int now = PressureAt(net, part, y);
            return now >= upTo ? 0 : ((long)upTo - now) * 1024 / Math.Max(1, Slope(net, part));
        }
        if (Blocked(net, phase)) return 0;
        bool open = Catalog.Kinds[net.Kind].OpenTop;
        long fits = (open ? volume : volume - volume / 32) - phase.Liquid;
        if (upTo > 0)
        {
            if (PressureAt(net, part, y) >= upTo) return 0;
            if (ForLiquid(net) && !open)
            {
                long at = upTo + PressurePerMetre * (long)(y - net.Bottom);
                fits = Math.Min(fits, volume * at / (Air + at) - phase.Liquid);
            }
        }
        return Math.Max(0, fits);
    }

    private static int Share(int want, int reading, NetworkPortDef port)
    {
        if (port.Full <= port.From || reading >= port.Full) return want;
        return (int)((long)want * Math.Max(0, reading - port.From) / (port.Full - port.From));
    }

    /// <summary>
    /// What <see cref="Share"/> rounds off where that is less than one a step: one unit every so many steps, by the count of the steps. For customers, who gather nothing: on a
    /// shaft that only just turns fast enough they get a little, not nothing.
    /// </summary>
    private int NowAndThen(int want, int reading, NetworkPortDef port)
    {
        long over = reading - port.From, of = port.Full - port.From;
        if (want <= 0 || over <= 0 || of <= 0) return 0;
        return (int)((Int128)Tick * want * over / of - (Int128)(Tick - 1) * want * over / of);
    }

    /// <summary>One network with a substance: machines push in, then machines draw.</summary>
    private void SolveFluid(Net net)
    {
        ushort own = Catalog.MediumOfKind(net.Kind);
        long offered = 0, demand = 0, supplied = 0, delivered = 0;
        for (int i = net.OutStart; i < net.StoStart; i++)
        {
            var (node, p) = (_order[i].Node, _order[i].Port);
            var port = node.Ports[p];
            var part = node.Parts![p].Part;
            int want = node.Enabled ? Limit(node.Levels[p], node.Rates[p]) : 0, goes;
            if (part == FluidPart.Heat)
            {
                goes = port.UpTo > 0 && PhaseOf(net).Units >= (long)port.UpTo * World.TemperatureScale || PhaseOf(net).Units >= Substance.Hottest - 1 ? 0 : want;
                PutIn(net, 0, goes * (long)net.Fluid!.HeatUnit);
                _fired += goes * (long)net.Fluid.HeatUnit;
                if (_keepsBooks) node.Book += new NodeBook(goes * (long)net.Fluid.HeatUnit, 0, 0, 0, 0);
            }
            else
            {
                int straight = part == FluidPart.Gas && _openEnds.Count > 0 && want > 0 ? StraightOut(net, node, p, want) : 0;
                want -= straight;
                // One that names no limit fills a pipe as far as it stands, not until it bursts.
                goes = (int)Math.Min(want, CanEnter(net, part, port.UpTo, node.Cell.Y + port.Offset.Y));
                if (goes > 0 && port.UpTo == 0)
                {
                    long each = node.Heats![p] / node.Levels[p];
                    goes = (int)MostToPut(net, part, goes, (int)Math.Clamp(part == FluidPart.Liquid ? each / net.Fluid!.PerLiquid : each - net.Fluid!.Latent, -Substance.Zero, Substance.Hottest));
                }
                PutIn(net, goes * PerUnit(node, p), Draw(node, p, goes));
                (goes, want) = (goes + straight, want + straight);
                node.Levels[p] += straight; // taken off already
            }
            node.Levels[p] -= goes;
            node.Flows[p] = -goes;
            if (node.Mediums[p] != own) continue;
            offered += want;
            supplied += goes;
        }

        int asked = 0; // the forms that are asked for
        for (int i = net.InStart; i < net.End; i++)
        {
            var (node, p) = (_order[i].Node, _order[i].Port);
            var port = node.Ports[p];
            var part = node.Parts![p].Part;
            int want = Room(node, p);
            node.Flows[p] = 0;
            if (node.Mediums[p] == own) demand += want;
            int reading = part == FluidPart.Heat ? PhaseOf(net).Units / World.TemperatureScale : PressureAt(net, part, node.Cell.Y + port.Offset.Y);
            if (reading < port.From - port.Lifts && (port.From > 0 || part == FluidPart.Liquid)) want = 0;
            _asks[i] = Share(want, reading, port);
            if (_asks[i] > 0) asked |= 1 << (int)part;
        }
        for (var part = FluidPart.Liquid; asked != 0 && part <= FluidPart.Heat; part++)
        {
            if ((asked & (1 << (int)part)) == 0) continue;
            long sum = 0;
            for (int i = net.InStart; i < net.End; i++)
                sum += _want[i] = _order[i].Node.Parts![_order[i].Port].Part == part ? _asks[i] : 0;
            long there = part != FluidPart.Heat ? CanLeave(net, part)
                : Math.Max(0, PhaseOf(net).Units) * (net.Content + ShellOf(net)) / net.Fluid!.HeatUnit / 4;
            Allot(net.InStart, net.End, Math.Min(sum, there));
            for (int i = net.InStart; i < net.End; i++)
            {
                if (_want[i] == 0) continue;
                var (node, p) = (_order[i].Node, _order[i].Port);
                int goes = (int)_got[i];
                if (part == FluidPart.Heat)
                {
                    PutIn(net, 0, -goes * (long)net.Fluid!.HeatUnit);
                    _worked += goes * (long)net.Fluid.HeatUnit;
                    if (_keepsBooks) node.Book += new NodeBook(0, 0, goes * (long)net.Fluid.HeatUnit, 0, 0);
                }
                else
                {
                    goes = (int)Math.Min(goes, CanLeave(net, part));
                    node.Heats![p] += TakeOut(net, part, goes);
                }
                node.Levels[p] += goes;
                node.Flows[p] = goes;
                if (node.Mediums[p] == own) delivered += goes;
            }
        }
        net.Offered = offered;
        net.Demand = demand;
        net.Supplied = supplied;
        net.Delivered = delivered;
    }

    private int[] _asks = Array.Empty<int>();

    /// <summary>One shaft with momentum: engines push while it turns slower than they do, loads draw, friction takes its share.</summary>
    private void SolveSpin(Net net)
    {
        var kind = Catalog.Kinds[net.Kind];
        long offered = 0, demand = 0, supplied = 0;
        for (int i = net.OutStart; i < net.StoStart; i++)
        {
            var (node, p) = (_order[i].Node, _order[i].Port);
            int want = node.Enabled ? Limit(node.Levels[p], node.Rates[p]) : 0, upTo = node.Ports[p].UpTo;
            int goes = (int)Math.Clamp(EnergyAt(net, upTo > 0 ? upTo : kind.RatedSpeed) - net.Content, 0, want);
            net.Content += goes;
            node.Levels[p] -= goes;
            node.Flows[p] = -goes;
            offered += want;
            supplied += goes;
        }
        if (_ailing) DragDown(net);
        int speed = SpeedOf(net);
        long asked = 0;
        for (int i = net.InStart; i < net.End; i++)
        {
            var (node, p) = (_order[i].Node, _order[i].Port);
            int want = Room(node, p);
            demand += want;
            int share = speed < node.Ports[p].From ? 0 : Share(want, speed, node.Ports[p]);
            if (share == 0 && node.Def.OnDemand) share = NowAndThen(want, speed, node.Ports[p]);
            asked += _want[i] = share;
        }
        long given = Math.Min(asked, net.Content);
        if (kind.Capacity > 0) given = Math.Min(given, kind.Capacity);
        Allot(net.InStart, net.End, given);
        for (int i = net.InStart; i < net.End; i++)
        {
            var (node, p) = (_order[i].Node, _order[i].Port);
            node.Levels[p] += (int)_got[i];
            node.Flows[p] = (int)_got[i];
        }
        net.Content -= given;
        net.Offered = offered;
        net.Demand = demand;
        net.Supplied = supplied;
        net.Delivered = given;
    }

    /// <summary>Nodes with a link that is an <see cref="NetworkLinkDef.OpenEnd"/>, in the order of their ids.</summary>
    private readonly List<NetworkNode> _openEnds = new();

    /// <summary>Hundredths of a bar an open pipe is filled to before the rest goes straight out: enough for what is warmed by it.</summary>
    private const int OpenEndFills = 5;

    /// <summary>
    /// What a machine pushes into a pipe with an open end, beyond what fills it: that goes straight out there, without having to find room in the pipe first, and takes water along that lies in it.
    /// Taken off the machine already; returns how much. Not if the pipe is full of water or ice.
    /// </summary>
    private int StraightOut(Net net, NetworkNode node, int p, int want)
    {
        var phase = PhaseOf(net);
        long volume = Volume(net);
        if (phase.Liquid >= volume - volume / 32 || phase.Ice > 0) return 0;
        int gone = 0;
        ushort gas = Catalog.MediumId(net.Fluid!.Def.Gas);
        foreach (var end in _openEnds)
        {
            if (!end.Enabled || end.Segs[0] < 0 || _segs[end.Segs[0]]!.Net != net.Id) continue;
            int most = (int)Math.Clamp((long)end.Def.Link!.Rate * end.Opening / NetworkNode.Wide - end.Flows[0], 0, want - gone - Math.Min(want - gone, CanEnter(net, FluidPart.Gas, OpenEndFills, node.Cell.Y)));
            if (most == 0) continue;
            var before = Sum();
            var cell = end.Cell + end.Ports[1].Offset;
            int goes = Math.Clamp(Environment.Emit(cell, Catalog.Mediums[gas], most), 0, most);
            if (goes == 0) continue;
            _vented += Draw(node, p, goes);
            node.Levels[p] -= goes;
            TotalsFor(gas).Leaked += goes;
            Warm(cell, goes, phase.Units);
            long along = Math.Min(goes / 16 / net.Fluid.PerLiquid, CanLeave(net, FluidPart.Liquid));
            if (along > 0)
            {
                TotalsFor(gas).Leaked += along * net.Fluid.PerLiquid; // as spray, not as a puddle
                _vented += TakeOut(net, FluidPart.Liquid, along);
            }
            Enter(end, before);
            end.Flows[0] += goes;
            end.Flows[1] -= goes;
            gone += goes;
        }
        return gone;
    }

    // ---- links: valves, clutches, heat exchangers ----

    private void StepLink(NetworkNode node)
    {
        node.Flows[0] = node.Flows[1] = node.Slips = 0;
        var link = node.Def.Link!;
        if (node.Segs[0] < 0 || !node.Enabled) return;
        var a = _nets[_segs[node.Segs[0]]!.Net]!;
        var b = node.Segs[1] >= 0 ? _nets[_segs[node.Segs[1]]!.Net]! : null;
        var part = node.Parts?[0].Part ?? FluidPart.None;
        int y = node.Cell.Y + node.Ports[0].Offset.Y;
        int reading = a.Spins ? SpeedOf(a) : a.Fluid == null ? 0 : part == FluidPart.Heat ? PhaseOf(a).Units / World.TemperatureScale : PressureAt(a, part, y);
        if (link.OpensAt > 0)
        {
            bool blows = node.Blowing ? reading > Math.Min(link.ShutsAt, link.OpensAt - 1) : reading >= link.OpensAt;
            if (blows != node.Blowing)
            {
                node.Blowing = blows;
                Note(new News(blows ? NetworkAlarmKind.ValveOpened : NetworkAlarmKind.ValveShut, node.Cell, a.Kind, reading, node.Id));
            }
            if (!blows) return;
        }
        if (a == b || node.Opening == 0) return;
        long most = Math.Max(1, (long)link.Rate * (1000 - node.Wasted) / 1000 * node.Opening / NetworkNode.Wide), flow = 0;
        if (a.Spins)
        {
            if (b is not { Spins: true }) return;
            // Energy goes with the square of the speed; at the end the speeds have the ratio of the gears.
            Int128 forA = Square(a, link.GearFrom) , forB = Square(b, link.GearTo);
            if (forA + forB == 0) return;
            flow = (long)((Int128)(a.Content + b.Content) * forB / (forA + forB)) - b.Content;
            if (link.Slips)
            {
                Belt(flow);
                return;
            }
            flow = Math.Clamp(flow, link.OneWay ? 0 : -Math.Min(most, b.Content), Math.Min(most, a.Content));
            if (link.Holds > 0) flow = Math.Min(flow, Math.Max(0, EnergyAt(b, link.Holds) - b.Content));
            a.Content -= flow;
            b.Content += flow;
        }
        else if (part == FluidPart.Heat)
        {
            if (a.Fluid == null || b?.Fluid == null) return;
            long difference = PhaseOf(a).Units - PhaseOf(b).Units;
            if (difference < 0 && link.OneWay || link.Holds > 0 && PhaseOf(b).Units >= (long)link.Holds * World.TemperatureScale) return;
            // Half of what would make them equal; condensing steam counts for more than its mass.
            Int128 holdsA = HeatHeldPerUnit(a), holdsB = HeatHeldPerUnit(b);
            if (holdsA == 0 || holdsB == 0) return;
            long even = (long)(Math.Abs(difference) * holdsA * holdsB / (holdsA + holdsB) / 2 / a.Fluid.HeatUnit);
            flow = Math.Sign(difference) * Math.Min(even, most * Math.Abs(difference) / (100 * World.TemperatureScale));
            PutIn(a, 0, -flow * a.Fluid.HeatUnit);
            PutIn(b, 0, flow * a.Fluid.HeatUnit);
            if (_keepsBooks) node.Book += new NodeBook(0, 0, 0, 0, Math.Abs(flow) * a.Fluid.HeatUnit);
        }
        else if (part != FluidPart.None && a.Fluid != null && (b?.Fluid != null || node.Ports[1].World))
        {
            int yB = node.Cell.Y + node.Ports[1].Offset.Y;
            int other = b != null ? PressureAt(b, part, yB) : 0;
            if (link.Holds > 0 && other >= link.Holds) return;
            if (part == FluidPart.Liquid && b != null) other += PressurePerMetre * (yB - y); // it has to be lifted there
            var (from, to) = reading >= other ? (a, b) : (b!, a);
            if (part == FluidPart.Gas && a.Air + (b?.Air ?? 0) > 0) MixAir(a, b, node, link, reading);
            int drop = Math.Abs(reading - other);
            if (b == null && part == FluidPart.Liquid) drop = Math.Max(drop, PressurePerMetre); // it runs out by its weight
            if (drop == 0 || to == a && (link.OneWay || b == null)) return;
            flow = Math.Min((most * Math.Min(drop, 100) + 99) / 100, CanLeave(from, part));
            if (to != null)
            {
                // Not beyond where both have the same. (For a liquid half the way: its pressure climbs ever steeper.)
                long slope = Slope(from, part) + Slope(to, part);
                if (slope > 0) flow = Math.Min(flow, drop * 1024L / slope / (part == FluidPart.Gas ? 1 : 2));
                flow = Math.Min(flow, CanEnter(to, part, to == b ? link.Holds : 0, to == b ? yB : y));
                if (part == FluidPart.Liquid) flow = Pass(from, to, flow, from == b ? yB : y, to == b ? yB : y);
                else PutIn(to, flow * PerUnit(node, 0), TakeOut(from, part, flow));
                if (to == a) flow = -flow;
            }
            else
            {
                var before = Sum();
                flow = Release(a, part, flow, node.Cell + node.Ports[1].Offset);
                Enter(node, before);
            }
        }
        node.Flows[0] = (int)flow;
        node.Flows[1] = -(int)flow;

        // A belt pulls with a force and not with a power: what goes in is the force times the speed of the one shaft, what comes out times that of the other.
        void Belt(long wanted)
        {
            if (wanted == 0 || wanted < 0 && link.OneWay) return;
            var (from, to) = wanted > 0 ? (a, b!) : (b!, a);
            var (turnsFrom, turnsTo) = wanted > 0 ? (link.GearTo, link.GearFrom) : (link.GearFrom, link.GearTo);
            long asked = Math.Abs(wanted), speed = SpeedOf(from), rated = Catalog.Kinds[from.Kind].RatedSpeed;
            long grip = Math.Max(1, most * speed / rated), taken = Math.Min(Math.Min(asked, grip), from.Content), given = taken;
            if (taken < asked && speed > 0)
            {
                // From a standstill as well something arrives, or nothing would ever start.
                long keeps = Math.Clamp((long)SpeedOf(to) * turnsTo * 1000 / (speed * turnsFrom), 100, 1000);
                node.Slips = (int)(1000 - keeps);
                given = (taken * keeps + 999) / 1000;
            }
            if (link.Holds > 0 && to == b) given = Math.Min(given, Math.Max(0, EnergyAt(b, link.Holds) - b.Content));
            from.Content -= taken;
            to.Content += given;
            (node.Flows[0], node.Flows[1]) = wanted > 0 ? ((int)taken, -(int)given) : (-(int)given, (int)taken);
        }

        Int128 Square(Net net, long turns)
        {
            long rated = Catalog.Kinds[net.Kind].RatedSpeed;
            return (Int128)Inertia(net) * turns * turns * 1_000_000 / (rated * rated);
        }
    }

    /// <summary>
    /// Lets liquid from one network into another, but no more than leaves the pressure where it comes from at least
    /// as high as where it goes; else water would run round a ring of valves for ever. That is tried out: in a hot pipe that is nearly
    /// empty a single unit may turn to steam and raise the pressure a lot. Returns how much went.
    /// </summary>
    private long Pass(Net from, Net to, long flow, int yFrom, int yTo)
    {
        for (; flow > 0; flow /= 2)
        {
            var (contentA, heatA, contentB, heatB) = (from.Content, from.Heat, to.Content, to.Heat);
            PutIn(to, flow * from.Fluid!.PerLiquid, TakeOut(from, FluidPart.Liquid, flow));
            if (Fine(from, yFrom) + 1024L * PressurePerMetre * (yFrom - yTo) >= Fine(to, yTo)) break;
            (from.Content, from.Heat, to.Content, to.Heat) = (contentA, heatA, contentB, heatB);
            from.Out -= flow * from.Fluid.PerLiquid;
            from.Stale = to.Stale = true;
        }
        return flow;
    }

    private long HeatHeldPerUnit(Net net)
    {
        var phase = PhaseOf(net);
        return net.Content + ShellOf(net) + (phase.Liquid + phase.Gas > 0 ? phase.Gas * net.Fluid!.Latent / (20 * World.TemperatureScale) : 0);
    }

    /// <summary>Lets units of one form out into a cell; returns how many there was room for.</summary>
    private long Release(Net net, FluidPart part, long units, Int3 cell)
    {
        if (units <= 0) return 0;
        ushort medium = Catalog.MediumId(part == FluidPart.Liquid ? net.Fluid!.Def.Liquid : net.Fluid!.Def.Gas);
        int amount = (int)Math.Min(units, int.MaxValue);
        int gone = Math.Clamp(Environment.Emit(cell, Catalog.Mediums[medium], amount), 0, amount);
        if (gone == 0) return 0;
        int warm = PhaseOf(net).Units;
        _vented += TakeOut(net, part, gone);
        TotalsFor(medium).Leaked += gone;
        Warm(cell, part == FluidPart.Liquid ? gone * (long)net.Fluid.PerLiquid : gone, warm);
        return gone;
    }

    /// <summary>An open end: the more pressure, the more comes out.</summary>
    private void LeakFluid(Net net, NetworkKindDef kind, Int3 into)
    {
        long gauge = Gauge(net);
        if (gauge < 0) LetAirIn(net, 1000L * kind.LeakRate * net.Fluid!.Def.Thinness);
        if (gauge > 0) net.LeakAmount += Release(net, FluidPart.Gas, Math.Min(Math.Max(1, kind.LeakRate * gauge / 100), CanLeave(net, FluidPart.Gas)), into);
        net.LeakAmount += Release(net, FluidPart.Liquid, Math.Min(kind.LeakRate * (100 + Math.Max(gauge, 0)) / 100, CanLeave(net, FluidPart.Liquid)), into);
    }

    /// <summary>What a segment that is taken away held: gone, and booked by form.</summary>
    private void SpillAll(Net net)
    {
        var phase = PhaseOf(net);
        TotalsFor(Catalog.MediumId(net.Fluid!.Def.Liquid)).Spilled += phase.Liquid;
        TotalsFor(Catalog.MediumId(net.Fluid.Def.Gas)).Spilled += phase.Gas;
        _vented += net.Heat;
        net.Content = net.Heat = 0;
        net.Stale = true;
    }

    // ---- edits ----

    /// <summary>The walls of a new segment are as warm as the cell.</summary>
    private void BringShell(Net net, Int3 cell)
    {
        long heat = ShellOf(net) * Math.Max(CellUnits(cell), -Substance.Zero);
        net.Heat += heat;
        _brought += heat;
    }

    /// <summary>Energy that goes with one segment of a shaft: its own part, and that of the flywheels on it.</summary>
    private long SpinShare(Net net, Seg seg)
    {
        long all = Volume(net), mine = Catalog.Kinds[net.Kind].VolumePerCell;
        foreach (var node in _nodes)
            for (int p = 0; p < node.Ports.Length; p++)
            {
                if (node.Ports[p].Flywheel == 0 || PortSegment(node, p) is var id && id < 0 || _segs[id]!.Net != net.Id) continue;
                all += node.Ports[p].Flywheel;
                if (id == seg.Id) mine += node.Ports[p].Flywheel;
            }
        return (long)((Int128)net.Content * mine / all);
    }

    /// <summary>The end of <see cref="Split"/> for these kinds: heat goes with the mass, and speed stays what it was in every piece.</summary>
    private void SplitPhysical(Net net)
    {
        long content = net.Content, heat = net.Heat, contentLeft = content, heatLeft = heat, air = net.Air, airLeft = air;
        int total = net.Segs.Count;
        long perCell = Catalog.Kinds[net.Kind].VolumePerCell;
        var weights = new long[_parts.Count];
        for (int i = 0; i < weights.Length; i++) weights[i] = net.Spins ? _parts[i].Count * perCell : _parts[i].Count;
        for (int i = 1; i < _parts.Count; i++)
        {
            var target = NewNet(net.Kind);
            target.Creaks = net.Creaks;
            target.Frozen = net.Frozen;
            target.Dry = net.Dry;
            Fill(target, _parts[i]);
            _splitInto.Add(target);
        }
        Fill(net, _parts[0]);
        _splitInto.Insert(0, net);
        if (net.Spins)
            foreach (var node in _nodes)
                for (int p = 0; p < node.Ports.Length; p++)
                    if (node.Ports[p].Flywheel > 0 && PortSegment(node, p) is var id && id >= 0 && _splitInto.IndexOf(_nets[_segs[id]!.Net]!) is var at && at >= 0)
                        weights[at] += node.Ports[p].Flywheel;
        long all = net.Spins ? weights.Sum() : total;
        for (int i = weights.Length - 1; i >= 0; i--)
        {
            var target = _splitInto[i];
            target.Content = i == 0 ? contentLeft : (long)((Int128)content * weights[i] / all);
            target.Heat = i == 0 ? heatLeft : (long)((Int128)heat * weights[i] / all);
            target.Air = i == 0 ? airLeft : (long)((Int128)air * weights[i] / all);
            airLeft -= target.Air;
            contentLeft -= target.Content;
            heatLeft -= target.Heat;
            target.Changed(shape: true);
        }
        _splitInto.Clear();
        _parts.Clear();

        void Fill(Net target, List<int> part)
        {
            target.Segs = part;
            for (int j = 0; j < part.Count; j++)
            {
                var seg = _segs[part[j]]!;
                seg.Net = target.Id;
                seg.Index = j;
            }
        }
    }

    private readonly List<Net> _splitInto = new();

    // ---- machines ----

    private const int FullPace = 1_000_000;

    /// <summary>Does it run as many cycles in every step as it is open for?</summary>
    private static bool KeepsNoPace(NetworkNode node) =>
        node.Def is { Rises: 0, Falls: 0, Period: <= 1, Ram: null } && node.Slowed == 0;

    /// <summary>The pace it is set to, less what faults take of it.</summary>
    private static int AimOf(NetworkNode node)
    {
        int aim = (int)((long)FullPace * node.Throttle / Math.Max(1, node.Def.MaxCycles) * node.Opening / NetworkNode.Wide);
        return node.Slowed > 0 ? (int)((long)aim * (1000 - node.Slowed) / 1000) : aim;
    }

    /// <summary>Cycles of a machine that is throttled, takes time to get going, or needs several steps for one.</summary>
    private int Paced(NetworkNode node, int unhurried)
    {
        var def = node.Def;
        if (KeepsNoPace(node))
        {
            node.Pace = 0; // (it was slowed by something, and is not any more)
            return Math.Min(unhurried, (int)(((long)node.Throttle * node.Opening + NetworkNode.Wide - 1) / NetworkNode.Wide));
        }

        int able = node.Enabled && !node.TooCold ? def.MaxCycles : 0;
        for (int p = 0; p < node.Ports.Length && able > 0; p++)
        {
            if (node.Ports[p].Role is NetworkPortRole.Input or NetworkPortRole.Output) able = Math.Min(able, Able(node, p));
        }
        int aim = able == 0 ? 0 : AimOf(node);
        if (def.Ram != null) aim = (int)((long)aim * RamShare(node) / 1000);
        if (def.Fire != null) aim = (int)((long)aim * BurnShare(node) / 1000);
        if (aim > node.Pace) node.Pace = def.Rises == 0 ? aim : Math.Min(aim, node.Pace + Math.Max(1, FullPace / def.Rises));
        else if (aim < node.Pace) node.Pace = def.Falls == 0 ? aim : Math.Max(aim, node.Pace - Math.Max(1, FullPace / def.Falls));
        node.Due += (long)node.Pace * def.MaxCycles / Math.Max(1, def.Period);
        int cycles = (int)Math.Min(able, node.Due / FullPace);
        node.Due = Math.Min(node.Due - (long)cycles * FullPace, FullPace - 1);
        return cycles;
    }

    /// <summary>Carries the heat of what a machine takes in over to what it gives out. Before the levels change.</summary>
    private void PassHeat(NetworkNode node, int cycles)
    {
        long pool = 0, massOut = 0;
        int unit = 0;
        bool fed = false;
        var ports = node.Ports;
        for (int p = 0; p < ports.Length; p++) fed |= ports[p].Role == NetworkPortRole.Input && node.Parts![p].Part != FluidPart.None;
        if (!fed)
        {
            // Water or steam out of nothing, or out of electricity: it brings its heat along, as what comes from the world does.
            for (int p = 0; p < ports.Length; p++)
                if (ports[p].Role == NetworkPortRole.Output) BringIn(node, p, cycles * ports[p].Amount, node.Cell);
            return;
        }
        for (int p = 0; p < ports.Length; p++)
        {
            var (of, part) = node.Parts![p];
            if (part is FluidPart.None or FluidPart.Heat) continue;
            unit = of!.HeatUnit;
            if (ports[p].Role == NetworkPortRole.Input) pool += Draw(node, p, cycles * ports[p].Amount);
            else if (ports[p].Role == NetworkPortRole.Output) massOut += cycles * ports[p].Amount * PerUnit(node, p);
        }
        if (unit == 0) return; // heat alone, a fire: only an amount
        if (massOut > 0)
            for (int p = 0; p < ports.Length; p++)
                if (ports[p].Role == NetworkPortRole.Input && node.Parts![p].Part == FluidPart.Heat && !OnFlue(node, p))
                {
                    long heated = (long)cycles * ports[p].Amount * unit;
                    pool += heated;
                    _fired += heated;
                }
        long used = Math.Min(Math.Max(pool, 0), (long)cycles * node.Def.UsesHeat * unit);
        if (node.Def.Expansion != null) used = Expand(node, cycles, pool, unit);
        _worked += used;
        pool -= used;
        if (massOut == 0)
        {
            _vented += pool;
            return;
        }
        if (node.Def.Cools > 0) pool -= CoolOff(node, pool, massOut);
        long left = pool, massLeft = massOut;
        for (int p = 0; p < ports.Length; p++)
        {
            if (ports[p].Role != NetworkPortRole.Output || node.Parts![p].Part is FluidPart.None or FluidPart.Heat) continue;
            long mass = cycles * ports[p].Amount * PerUnit(node, p);
            long heat = mass == massLeft ? left : (long)((Int128)pool * mass / massOut);
            node.Heats![p] += heat;
            left -= heat;
            massLeft -= mass;
        }
    }

    private long CoolOff(NetworkNode node, long pool, long mass)
    {
        var cell = node.Cell + node.Def.HeatOffset;
        int air = CellUnits(cell);
        long gone = (pool - Math.Max(air, 0) * mass) * Math.Min(node.Def.Cools, 100) / 100;
        if (gone <= 0) return 0;
        if (_world == null || _world.IsExposedToSky(cell))
        {
            _vented += gone;
            return gone;
        }
        // Indoors the air has to take it, and gets no more than halfway as warm.
        long warm = Math.Min(pool / mass, 100 * World.TemperatureScale), rise = Math.Min(gone / CellHeat, (warm - air) / 2);
        return rise <= 0 ? 0 : GiveToCell(cell, (int)rise);
    }

    /// <summary>Warms a cell by so many 1/32 °C (or cools it); returns the heat that took, booked as gone to the rooms.</summary>
    private long GiveToCell(Int3 cell, int rise)
    {
        int before = _world!.GetTemperatureUnits(cell);
        _world.SetTemperatureUnits(cell, before + rise);
        long heat = (long)(_world.GetTemperatureUnits(cell) - before) * CellHeat;
        _room += heat;
        return heat;
    }

    // ---- heat between pipes and rooms ----

    /// <summary>A segment meets the air of its cell every so many steps.</summary>
    private const int RoomEvery = 8;

    /// <summary>
    /// Pipes and the cells they run through share their heat, both ways. By number of segment, so
    /// that the order is the same after a load, and a different eighth of them every step.
    /// </summary>
    private void StepRoom()
    {
        if (_world == null) return;
        for (int id = (int)(Tick % RoomEvery); id < _segs.Count; id += RoomEvery)
        {
            if (_segs[id] is not { } seg) continue;
            var kind = Catalog.Kinds[seg.Kind];
            if (kind.HeatLoss == 0 || kind.Substance == null) continue;
            var net = _nets[seg.Net]!;
            long holds = net.Content + ShellOf(net);
            if (holds == 0) continue;
            long difference = PhaseOf(net).Units - _world.GetTemperatureUnits(seg.Cell);
            // (Up to 16 in proportion; from there on more slowly, or the cell would be warmer than the pipe.)
            long rise = difference * (kind.HeatLoss <= 16 ? kind.HeatLoss * RoomEvery : 96 + 2 * kind.HeatLoss) / 256;
            // Nor more than half of what the content of this one segment could give before it is as cold as the cell.
            long most = Math.Abs(difference) * holds / net.Segs.Count / 2 / CellHeat;
            rise = Math.Clamp(rise, -most, most);
            if (rise == 0) continue;
            long gave = GiveToCell(seg.Cell, (int)rise);
            PutIn(net, 0, -gave);
            if (_keepsBooks) RoomBook(seg.Kind) += gave;
        }
    }
}
