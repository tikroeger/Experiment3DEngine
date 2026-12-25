namespace Sim;

// Pipes that can be emptier than the air around them: the condenser and what leads to it. DESIGN.md, section 29, "Vacuum".
//
// Beside its mass and heat such a network has some air in it, that neither boils nor condenses and only adds its pressure. Where steam turns to water
// nothing is left but that air and the little steam that goes with the temperature. So how empty it is follows from two things a
// player can do something about: how cold the condenser is, and how much air there is.
public sealed partial class NetworkSim
{
    private const int AirGrain = 1000;

    /// <summary>Room in it that is not taken by liquid.</summary>
    private long AirRoom(Net net)
    {
        long volume = Volume(net);
        return Math.Max(volume - PhaseOf(net).Liquid, Math.Max(volume / 64, 1));
    }

    /// <summary>Pressure of the air in it, in hundredths of a bar.</summary>
    private int AirIn(Net net) => net.Air == 0 ? 0 : (int)Math.Min(net.Air / AirGrain / AirRoom(net), 1_000_000);

    /// <summary>Through some hole, the more the emptier it is: in 1/1000 of a unit of volume at 1 bar a step, if there were nothing at all in it.</summary>
    private void LetAirIn(Net net, long thousandths)
    {
        int empty = -Gauge(net);
        if (empty <= 0 || thousandths <= 0 || !Catalog.Kinds[net.Kind].HoldsVacuum) return;
        // 1/1000 of a volume at 1 bar are 100 grains; and never more than makes it as full as the room outside.
        net.Air += Math.Min(thousandths * empty, empty * AirRoom(net) * AirGrain);
    }

    /// <summary>What gets in through the joints, and what steam blows out: above the pressure of the air outside the air goes first.</summary>
    private void StepAir()
    {
        foreach (var net in _nets)
        {
            if (net == null || Catalog.Kinds[net.Kind] is not { HoldsVacuum: true } kind) continue;
            int gauge = Gauge(net);
            if (gauge < 0) LetAirIn(net, (long)kind.AirLeak * net.Segs.Count);
            else if (gauge > 0 && net.Air > 0) net.Air -= Math.Min(net.Air, (gauge * AirRoom(net) * AirGrain + 3) / 4);
        }
    }

    /// <summary>Air through an open valve: evens out between two such pipes, and comes in from the open.</summary>
    private void MixAir(Net a, Net? b, NetworkNode node, NetworkLinkDef link, int reading)
    {
        if (b == null)
        {
            if (!link.OneWay && reading < 0) LetAirIn(a, (long)link.Rate * node.Opening / NetworkNode.Wide * a.Fluid!.Def.Thinness * 1000);
            return;
        }
        if (!Catalog.Kinds[a.Kind].HoldsVacuum || !Catalog.Kinds[b.Kind].HoldsVacuum) return;
        long roomA = AirRoom(a), roomB = AirRoom(b);
        long even = (long)(((Int128)a.Air * roomB - (Int128)b.Air * roomA) / (roomA + roomB)) / 2 * node.Opening / NetworkNode.Wide;
        if (even < 0 && link.OneWay) return;
        a.Air -= even;
        b.Air += even;
    }

    /// <summary>Draws the liquid that has come, and air with every stroke.</summary>
    private void RunAirPump(NetworkNode node, int cycles)
    {
        var pump = node.Def.AirPump!;
        int moves = (int)Math.Min((long)cycles * node.Ports[pump.In].Amount, node.Levels[pump.In]);
        if (node.Heats != null) node.Heats[pump.Out] += Draw(node, pump.In, moves);
        for (int p = 0; p < node.Ports.Length; p++)
        {
            int units = p == pump.In || p == pump.Out ? moves : cycles * node.Ports[p].Amount;
            if (node.Ports[p].Role == NetworkPortRole.Input) node.Levels[p] -= units;
            else if (node.Ports[p].Role == NetworkPortRole.Output) node.Levels[p] += units;
        }
        if (node.Segs[pump.In] < 0 || _nets[_segs[node.Segs[pump.In]]!.Net] is not { Air: > 0 } net) return;
        long room = AirRoom(net), swept = Math.Min(room, (long)cycles * pump.Air);
        net.Air -= (long)(((Int128)net.Air * swept + room - 1) / room);
    }

    /// <summary>What an engine with an expansion has made with the cycles of this step; -1 for any other machine. From <see cref="PassHeat"/> to the levels.</summary>
    private int _made;

    /// <summary>
    /// The heat that becomes work: of what there is, the share that the fall in temperature allows, from boiling at the pressure before the engine to boiling at the one behind it, and of that
    /// what the engine is good for. In whole units of work, so that nothing has to be kept for later.
    /// </summary>
    private long Expand(NetworkNode node, int cycles, long pool, int unit)
    {
        var fall = node.Def.Expansion!;
        _made = 0;
        if (pool <= 0 || node.Parts![fall.Steam].Of is not { } of || node.Segs[fall.Steam] < 0 || _nets[_segs[node.Segs[fall.Steam]]!.Net] is not { Fluid: not null } before) return 0;
        var phase = PhaseOf(before);
        long pressure = phase.Absolute;
        if (fall.Throttled)
        {
            int could = Share(node.Def.MaxCycles, Gauge(before), node.Ports[fall.Steam]);
            if (cycles < could) pressure = Math.Max(Air, pressure * Math.Max(cycles * 1000L / could, 250) / 1000);
        }
        int boils = of.BoilsAt(pressure);
        int hot = boils + Math.Max(0, phase.Units - boils) / 4; // hotter than it need be helps, but little of the heat is taken in there
        long behind = Air;
        if (node.Segs[fall.Exhaust] >= 0 && _nets[_segs[node.Segs[fall.Exhaust]]!.Net] is { Fluid: not null } after)
            behind = Catalog.Kinds[after.Kind].HoldsVacuum ? Gauge(after) + Air : Math.Max(Air, PhaseOf(after).Absolute);
        int cold = of.BoilsAt(Math.Max(behind, fall.LeastBehind));
        if (hot <= cold) return 0;
        int over = fall.Span == 0 ? 0 : Math.Max(0, hot - cold - fall.Span * World.TemperatureScale);
        long can = (long)((Int128)pool * (fall.Quality * (1000 - node.Wasted) / 1000) * (hot - cold - over + over / 2) / (hot + Substance.Zero) / 1000);
        long amount = node.Ports[fall.Work].Amount, cost = (long)node.Def.UsesHeat * unit;
        _made = (int)Math.Min(can * amount / cost, cycles * amount);
        return Math.Min(pool, _made * cost / amount);
    }

    // ---- saving: networks, each with its air, in ascending order; only if there are any that hold a vacuum ----

    internal const string AirKey = "networks.air";
    internal const int AirVersion = 1;
    private const long MostAir = 1L << 55;
    private (int Net, long Air)[]? _pendingAir;

    private void AttachAir(World world) => world.AttachOptionalState(AirKey, AirVersion,
        w =>
        {
            var air = _pending != null ? _pendingAir : !Catalog.AnyVacuum ? null
                : _nets.Where(n => n != null && Catalog.Kinds[n.Kind].HoldsVacuum).Select(n => (n!.Id, n.Air)).ToArray();
            if (air is not { Length: > 0 }) return;
            w.Write(air.Length);
            foreach (var (net, grains) in air) { w.Write(net); w.Write(grains); }
        },
        (r, _) =>
        {
            var air = ParseAir(r);
            return () => _pendingAir = air;
        });

    internal static (int Net, long Air)[] ParseAir(BinaryReader r)
    {
        var air = new (int Net, long Air)[Count(r, 12)];
        for (int i = 0; i < air.Length; i++)
        {
            air[i] = (r.ReadInt32(), r.ReadInt64());
            if (air[i].Net < 0 || i > 0 && air[i].Net <= air[i - 1].Net || air[i].Air is < 0 or > MostAir) Bad("impossible air");
        }
        if (air.Length == 0) Bad("a block of air that says nothing");
        return air;
    }

    /// <summary>What no file speaks of is as full of air as the room it stands in.</summary>
    private void FillWithAir()
    {
        if (!Catalog.AnyVacuum) return;
        foreach (var net in _nets)
            if (net != null && Catalog.Kinds[net.Kind].HoldsVacuum) net.Air = AirRoom(net) * Air * AirGrain;
    }

    private void ResolveAir((int Net, long Air)[] air)
    {
        foreach (var (id, grains) in air)
            if (id < _nets.Count && _nets[id] is { } net && Catalog.Kinds[net.Kind].HoldsVacuum) net.Air = grains;
    }
}
