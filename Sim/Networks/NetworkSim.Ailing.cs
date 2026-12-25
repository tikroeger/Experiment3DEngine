namespace Sim;

// Pumps with a steam cylinder of their own, and machines that something ails: slower than they should be, hard to turn, or leaking where they meet
// their pipe. What ails them, why and since when is not known here (MachineFaults).
public sealed partial class NetworkSim
{
    // ---- rams ----

    /// <summary>How many cycles a port has enough for, or room for.</summary>
    private static int Able(NetworkNode node, int p)
    {
        int amount = node.Ports[p].Amount, level = node.Levels[p];
        if (OnFlue(node, p)) return int.MaxValue; // the flue is never what stops it
        if (node.Def.AirPump is { } pump && (pump.In == p || pump.Out == p && node.Levels[pump.In] <= node.Caps[p] - level)) return int.MaxValue;
        if (node.Ports[p].Role == NetworkPortRole.Input) return node.Def.Ram?.In == p ? int.MaxValue : level / amount;
        int room = node.Caps[p] - level;
        // What is not in the chamber needs no room.
        return node.Def.Ram is { } ram && ram.Out == p && node.Levels[ram.In] <= room ? int.MaxValue : room / amount;
    }

    /// <summary>How fast it goes by what drives it and what it has to push, as a share of how fast it could race, 0–1000.</summary>
    private int RamShare(NetworkNode node)
    {
        var ram = node.Def.Ram!;
        long drive = node.Segs[ram.Drive] < 0 ? 0 : ReadingAt(node, ram.Drive), force = drive * ram.Ratio / 1000;
        if (force <= 0) return 0;
        long wet = Wet(node), against = node.Segs[ram.Out] < 0 ? 0 : Math.Max(0, ReadingAt(node, ram.Out)) * wet / 1000;
        if (against >= force) return 0;
        long share = 1000 * Math.Min(drive, ram.Full) / ram.Full;
        share = share * (1000 - (1000 - ram.Loaded) * wet / 1000) / 1000;
        return (int)Math.Max(1, share * (force - against) / force);
    }

    /// <summary>How full its chamber is, 0–1000.</summary>
    private static int Wet(NetworkNode node) => (int)(node.Levels[node.Def.Ram!.In] * 1000L / node.Caps[node.Def.Ram.In]);

    private int RunRam(NetworkNode node, int able)
    {
        var ram = node.Def.Ram!;
        int wet = Wet(node), cycles = Paced(node, able);
        node.RunsEmpty = node.Pace > 0 ? 1000 - wet : 0;
        if (cycles == 0) return 0;
        int moves = (int)Math.Min((long)cycles * node.Ports[ram.In].Amount, node.Levels[ram.In]);
        if (node.Heats != null)
        {
            // What it pumps keeps its own heat; what is left of the steam's goes out with the exhaust.
            node.Heats[ram.Out] += Draw(node, ram.In, moves);
            long pool = 0, massOut = 0;
            int unit = 0;
            for (int p = 0; p < node.Ports.Length; p++)
            {
                if (p == ram.In || p == ram.Out || node.Parts![p] is not { Part: FluidPart.Liquid or FluidPart.Gas } part) continue;
                unit = part.Of!.HeatUnit;
                if (node.Ports[p].Role == NetworkPortRole.Input) pool += Draw(node, p, cycles * node.Ports[p].Amount);
                else massOut += cycles * node.Ports[p].Amount * PerUnit(node, p);
            }
            long used = Math.Min(Math.Max(pool, 0), (long)cycles * node.Def.UsesHeat * unit);
            _worked += used;
            pool -= used;
            if (massOut == 0) _vented += pool;
            for (int p = 0; p < node.Ports.Length && massOut > 0; p++)
            {
                if (p == ram.Out || node.Ports[p].Role != NetworkPortRole.Output || node.Parts![p].Part is not (FluidPart.Liquid or FluidPart.Gas)) continue;
                long mass = cycles * node.Ports[p].Amount * PerUnit(node, p), heat = mass == massOut ? pool : (long)((Int128)pool * mass / massOut);
                node.Heats[p] += heat;
                (pool, massOut) = (pool - heat, massOut - mass);
            }
        }
        for (int p = 0; p < node.Ports.Length; p++)
        {
            int units = p == ram.In || p == ram.Out ? moves : cycles * node.Ports[p].Amount;
            if (node.Ports[p].Role == NetworkPortRole.Input) node.Levels[p] -= units;
            else if (node.Ports[p].Role == NetworkPortRole.Output) node.Levels[p] += units;
        }
        return cycles;
    }

    // ---- ailing ----

    /// <summary>How fast the shaft of a machine turns, as a share of its rated speed, 1000 at most; null if it has none.</summary>
    internal int? TurnsAt(NetworkNode node)
    {
        Settle();
        if (_orderDirty) RebuildOrder();
        for (int p = 0; p < node.Segs.Length; p++)
            if (node.Segs[p] >= 0 && _nets[_segs[node.Segs[p]]!.Net] is { Spins: true } net)
                return (int)Math.Min(1000, SpeedOf(net) * 1000L / Catalog.Kinds[net.Kind].RatedSpeed);
        return null;
    }

    /// <summary>Does anything ail any of them? (Or did a moment ago.)</summary>
    private bool _ailing;

    /// <summary>Says what ails a machine, in place of what did.</summary>
    /// <param name="slowed">0–1000: by how much slower it is.</param>
    /// <param name="drag">Energy a step it takes out of its shaft for nothing at the rated speed, in 1/1000.</param>
    /// <param name="leak">What escapes from the pipe at a port at 1 bar, in 1/1000 of a unit a step.</param>
    /// <param name="wasted">0–1000: what is lost of what it should make.</param>
    /// <param name="choked">0–1000: what a grate holds back of the air.</param>
    internal void SetAiling(NetworkNode node, int slowed, int drag, int leak, int leakPort, int wasted = 0, int choked = 0)
    {
        (node.Wasted, node.Choked) = (Math.Clamp(wasted, 0, 1000), Math.Clamp(choked, 0, 1000));
        (node.Slowed, node.Drag, node.Leak, node.LeakPort) = (Math.Clamp(slowed, 0, 1000), Math.Max(0, drag), Math.Max(0, leak), Math.Clamp(leakPort, 0, node.Ports.Length - 1));
        _ailing |= node.Drag > 0 || node.Leak > 0;
    }

    /// <summary>The whole units of so many thousandths a step, handed out so that they add up over time.</summary>
    private long Whole(long thousandths) => (long)((Int128)Tick * thousandths / 1000 - (Int128)(Tick - 1) * thousandths / 1000);

    private void StepAiling()
    {
        _ailing = false;
        foreach (var node in _nodes)
        {
            _ailing |= node.Drag > 0 || node.Leak > 0 || node.Leaking > 0;
            node.Leaking = 0;
            if (node.Leak == 0 || node.Segs[node.LeakPort] < 0) continue;
            var net = _nets[_segs[node.Segs[node.LeakPort]]!.Net]!;
            if (net.Fluid == null) continue;
            int gauge = Gauge(net);
            if (gauge < 0) LetAirIn(net, (long)node.Leak * net.Fluid.Def.Thinness);
            if (gauge <= 0) continue;
            var part = ForLiquid(net) ? FluidPart.Liquid : FluidPart.Gas;
            if (net.LeakTick != Tick) (net.LeakTick, net.LeakAmount) = (Tick, 0);
            var before = Sum();
            node.Leaking = (int)Release(net, part, Math.Min(Whole((long)node.Leak * gauge / 100), CanLeave(net, part)), node.Cell);
            net.LeakAmount += node.Leaking;
            Enter(node, before);
        }
    }

    /// <summary>What dry bearings and the like take out of a shaft, faster the faster it turns.</summary>
    private void DragDown(Net net)
    {
        long drag = 0;
        for (int i = net.OutStart; i < net.End; i++) drag += _order[i].Node.Drag;
        if (drag == 0 || net.Content == 0) return;
        long lost = Math.Min(net.Content, Whole(drag * SpeedOf(net) / Catalog.Kinds[net.Kind].RatedSpeed));
        net.Content -= lost;
        TotalsFor(Catalog.MediumOfKind(net.Kind)).Lost += lost;
    }
}
