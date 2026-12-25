namespace Sim;

// Fires that need air, and the flue that draws it through them. DESIGN.md, section 29, "Draught".
//
// A flue is one body like any other network, with a heat and no content worth counting: what goes through it is gone in a second. How hard it
// draws is worked out anew in every step, from how warm it is, how high its chimneys are and how much air comes in through the fires. All
// fires on one flue have the same draught, so the second one takes away from the first, and one that is out but open lets in cold air for nothing.
// Nothing of this is saved: it follows from the heat of the flue and how far things are open.
public sealed partial class NetworkSim
{
    /// <summary>The draught, in tenths of a millimetre of water, at which a fire that is as far open as it burns gets just the air it needs.</summary>
    public const int GoodDraught = 100;
    /// <summary>What air a fire gets through the cracks when nothing draws, as a share of what it needs in 1/1000: it only smoulders.</summary>
    public const int Smoulders = 150;
    private const int MostAirThrough = 3000;
    /// <summary>Below this share of the air it needs its smoke comes out at the door.</summary>
    private const int SmokesBelow = 300;
    private const int ChimneyPull = 60;
    /// <summary>How far a regulator turns the damper of a chimney in a step: from shut to open in ten seconds.</summary>
    private const int DamperTurns = 10;
    private const int Finely = 64;

    /// <summary>What becomes of the coal by the share of air it gets, in 1/1000: how much of its heat is set free, and how much of that gets to the boiler. The rest goes up the chimney.</summary>
    private static readonly (int Air, int Burnt, int Used)[] FireCurve =
    {
        (0, 100, 30), (150, 200, 70), (250, 350, 210), (500, 620, 450), (750, 860, 640), (1000, 970, 720), (1200, 1000, 740), (1500, 1000, 690), (2000, 1000, 600), (3000, 1000, 450),
    };

    /// <summary>What there is on flues, by flue and in the order of their numbers.</summary>
    private readonly List<(int Net, NetworkNode Node)> _draughty = new();

    /// <summary>Is a port the one by which a fire, a chimney or a fan sits on its flue? What goes through there is no part of the recipe.</summary>
    private static bool OnFlue(NetworkNode node, int port) => node.Def.Fire?.Flue == port || node.Def.Chimney?.Flue == port;

    private void NoteDraught(NetworkNode node)
    {
        int port = node.Def.Fire?.Flue ?? node.Def.Chimney?.Flue ?? -1;
        if (port >= 0) _draughty.Add((node.Segs[port] is >= 0 and var id ? _segs[id]!.Net : -1, node));
    }

    internal static (int Burnt, int Used) FireAt(int air)
    {
        for (int i = 1; i < FireCurve.Length; i++)
        {
            var (a, b) = (FireCurve[i - 1], FireCurve[i]);
            if (air < b.Air) return (a.Burnt + (b.Burnt - a.Burnt) * (air - a.Air) / (b.Air - a.Air), a.Used + (b.Used - a.Used) * (air - a.Air) / (b.Air - a.Air));
        }
        return (FireCurve[^1].Burnt, FireCurve[^1].Used);
    }

    /// <summary>What a chimney could pull if no air went through, in 1/64 of a tenth of a millimetre.</summary>
    private static long PullOf(NetworkNode node, int units, int outside)
    {
        var chimney = node.Def.Chimney!;
        long warm = Math.Max(0, units - outside);
        return node.Enabled ? (long)chimney.Height * ChimneyPull * Finely * warm / (units + Substance.Zero) : 0;
    }

    private static long FanPull(NetworkNode node) => node.Def.Chimney!.Pulls == 0 || !node.Enabled ? 0 : (long)node.Def.Chimney.Pulls * Finely * node.Pace / FullPace;
    /// <summary>Air through a fire at a good draught, in 1/1000 of a unit a step.</summary>
    private static long OpeningOf(NetworkNode fire) => (long)fire.Def.Fire!.Air * Math.Max(NetworkNode.Wide / 32, fire.Enabled ? fire.Opening * (1000 - fire.Choked) / 1000 : 0) / NetworkNode.Wide;
    private static long Through(long opening, long draught) => draught <= 0 ? 0 : Root((Int128)opening * opening * draught / (GoodDraught * Finely));

    /// <summary>
    /// The draught on a flue, in 1/64 of a tenth of a millimetre: that at which as much goes up the chimneys as comes in through the fires and the holes. And how much that is.
    /// </summary>
    private long Draught(Net net, out long flow)
    {
        flow = 0;
        int from = 0;
        while (from < _draughty.Count && _draughty[from].Net != net.Id) from++;
        int to = from;
        long opening = 0, fans = 0, most = 0;
        for (; to < _draughty.Count && _draughty[to].Net == net.Id; to++)
        {
            var node = _draughty[to].Node;
            if (node.Def.Fire != null) opening += OpeningOf(node);
            else fans += FanPull(node);
        }
        var kind = Catalog.Kinds[net.Kind];
        if (kind.LeakRate > 0 && _leaks.Count > 0)
            foreach (int key in _leaks)
                if (_segs[key >> 3]!.Net == net.Id) opening += kind.LeakRate;
        int units = PhaseOf(net).Units, outside = Outside;
        for (int i = from; i < to; i++)
            if (_draughty[i].Node.Def.Chimney is { Height: > 0 }) most = Math.Max(most, PullOf(_draughty[i].Node, units, outside) + fans);
        long low = 0, high = most;
        while (low < high)
        {
            long middle = low + (high - low + 1) / 2;
            if (Up(middle) >= Through(opening, middle)) low = middle;
            else high = middle - 1;
        }
        flow = Through(opening, low);
        return low;

        long Up(long draught)
        {
            long sum = 0;
            for (int i = from; i < to; i++)
                if (_draughty[i].Node is { Def.Chimney: { Height: > 0 } chimney } node)
                    sum += Through((long)chimney.Draws * node.Opening / NetworkNode.Wide, PullOf(node, units, outside) + fans - draught);
            return sum;
        }
    }

    /// <summary>What a gauge on a flue shows, in tenths of a millimetre of water.</summary>
    private int DraughtOn(Net net)
    {
        if (!Catalog.Kinds[net.Kind].IsFlue) return 0;
        if (_orderDirty) RebuildOrder();
        return (int)(Draught(net, out _) / Finely);
    }

    /// <summary>Every flue draws: each fire on it learns how much air it gets, and the heat that is left in the smoke goes up with it.</summary>
    private void StepDraught()
    {
        for (int i = 0; i < _draughty.Count;)
        {
            int id = _draughty[i].Net, end = i;
            while (end < _draughty.Count && _draughty[end].Net == id) end++;
            long draught = 0, flow = 0;
            var net = id < 0 ? null : _nets[id]!;
            if (net != null) draught = Draught(net, out flow);
            long smoke = 0, burns = 0;
            for (int k = i; k < end; k++)
            {
                if (_draughty[k].Node is not { Def.Fire: { } fire } node) continue;
                // As much as it is open for, against what it needs as fast as it burns.
                long needs = (long)fire.Air * Math.Max(node.Pace, FullPace / 20) / FullPace;
                node.Air = (int)Math.Clamp(Through(OpeningOf(node), draught) * 1000 / Math.Max(1, needs), Smoulders, MostAirThrough);
                // How badly it burns, and not how much smoke that is: a fire that smoulders is slow, and blackest of all.
                node.Smoke = node.Pace > 0 ? 1000 - FireAt(node.Air).Burnt : 0;
                smoke += (long)node.Smoke * fire.Air * node.Pace;
                burns += (long)fire.Air * node.Pace; // in the chimney the fast ones count for more
            }
            for (int k = i; k < end; k++)
                if (_draughty[k].Node is { Def.Chimney: not null } chimney) (chimney.Air, chimney.Smoke) = (0, burns == 0 || flow == 0 ? 0 : (int)(smoke / burns));
            if (net != null && flow > 0)
            {
                // The air came in as cold as it is outside, and leaves as warm as the flue.
                long warm = PhaseOf(net).Units - Outside, gone = Math.Min(flow * Math.Max(warm, 0) / 1000, Math.Max(warm, 0) * (net.Content + ShellOf(net)) / 2);
                PutIn(net, 0, -gone);
                _vented += gone;
            }
            i = end;
        }
    }

    /// <summary>What a fire makes of the coal of so many cycles, in place of the recipe: heat for what stands on it, heat for the flue, and smoke in the room if the flue does not take it.</summary>
    private static int FireMakes(NetworkNode node, int port, int cycles)
    {
        var fire = node.Def.Fire!;
        long all = (long)cycles * node.Ports[fire.Heat].Amount;
        var (burnt, used) = FireAt(node.Air);
        used = used * (1000 - node.Wasted) / 1000; // the rest goes up the chimney as well
        if (port == fire.Heat) return (int)(all * used / 1000);
        if (port == fire.Flue) return node.Segs[port] < 0 ? 0 : (int)Math.Min(all * (burnt - used) / 1000, node.Caps[port] - node.Levels[port]);
        return port == fire.Smoke && node.Air >= SmokesBelow ? 0 : cycles * node.Ports[port].Amount;
    }

    /// <summary>A fire that gets too little air burns lower than it was set to.</summary>
    private static int BurnShare(NetworkNode node) => node.Air >= 700 ? 1000 : 300 + 700 * (node.Air - Smoulders) / (700 - Smoulders);
}
