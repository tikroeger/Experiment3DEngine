namespace Sim;

/// <summary>
/// How much of some goods somebody gets from one place to another, where a load makes a difference to the way: on ladders and steep stairs and in low places
/// (<see cref="ClimbRules.MostWeight"/>, <see cref="EntityDef.Unwieldy"/>). Made for one who asks about many things at once, as the crew does (<see cref="Crew"/>): what one search
/// has found out answers for all that follow. Good only as long as nothing in the world changes, so not to be kept.
/// </summary>
internal sealed class LoadWays
{
    private readonly Simulation _sim;
    private readonly Agent _agent;
    /// <summary>What one may carry at most, each number once: on each kind of ladder and the like there is, and in low places.</summary>
    private readonly double[] _limits;
    private readonly double _has;
    /// <summary>In its hands is something unwieldy already.</summary>
    private readonly bool _full;
    private readonly int _free;
    private readonly bool _walks;
    private readonly List<Known> _known = new();

    /// <summary>
    /// What a search in vain has shown for whoever is allowed on so many kinds of ladders, or on fewer. Either all cells one gets to from where it began; or, if it is
    /// <paramref name="Around"/> the goals, all from which one gets to them. <paramref name="For"/>: only for these goals, null for any.
    /// </summary>
    private readonly record struct Known(int Allowed, HashSet<Int3> Cells, HashSet<Int3>? For, bool Around);

    public LoadWays(Simulation sim, Agent agent)
    {
        (_sim, _agent) = (sim, agent);
        var limits = sim.Entities.ClimbLimits;
        if (agent.Crawl is { } crawl && !limits.Contains(crawl.MostWeight)) limits = [.. limits, crawl.MostWeight];
        _limits = limits;
        foreach (var held in sim.Entities.HeldBy(agent)) _full |= held.Def.Unwieldy;
        _has = sim.Entities.CarriedWeight(agent);
        _free = Allowed(null, 0);
        _walks = !agent.OffTheGround;
    }

    private World World => _sim.World;

    /// <summary>How many searches had to look at all there is to see: those are the dear ones.</summary>
    public int Searched { get; private set; }

    /// <summary>Does it make a difference to the way whether the agent has so many of these with it? If not, nor do fewer.</summary>
    public bool Matters(EntityDef good, int count) => _walks && Allowed(good, count) != _free;

    /// <summary>On how many kinds of ladders and the like one may get with so many. Nothing else about a load makes a difference to the way.</summary>
    private int Allowed(EntityDef? good, int count)
    {
        if (_full || count > 0 && good!.Unwieldy) return 0;
        double weight = count > 0 ? _has + good!.Weight * count : _has;
        int allowed = 0;
        foreach (double limit in _limits) if (weight <= limit + 1e-9) allowed++;
        return allowed;
    }

    /// <summary>Of some cells those where the agent can work.</summary>
    public HashSet<Int3> Places(List<Int3> spots)
    {
        var places = new HashSet<Int3>(spots.Count);
        foreach (var c in spots)
            if (Nav.IsStandable(World, c, wadeBonus: _agent.WadeBonus, mover: _agent) && !Nav.IsPerch(World, c)) places.Add(c);
        return places;
    }

    /// <summary>
    /// How many of some goods the agent may take along at most, if it is to get with them, on foot or with lifts, from one of some places (<see cref="Places"/>) to one of others:
    /// fewer than it could lift if the way leads up a ladder or through a low place, 0 if there is none even with one. As many as asked for if it does not get to the goods at
    /// all: that is for whoever sends it there to find out.
    /// </summary>
    public int Most(EntityDef good, int count, HashSet<Int3> from, HashSet<Int3> to)
    {
        if (count <= 0 || from.Count == 0 || to.Count == 0 || !Matters(good, count)) return count;
        Int3? start = null;
        if (Gets(count, out bool there)) return count;
        if (!there) return count;
        if (good.Unwieldy || good.Weight <= 0) return 0;
        int tried = count;
        foreach (double limit in _limits.OrderDescending())
        {
            int n = (int)Math.Clamp(Math.Floor((limit - _has) / good.Weight + 1e-9), 0, count);
            if (n == 0 || n >= tried) continue;
            if (Gets(n, out _)) return n;
            tried = n;
        }
        return 0;

        bool Gets(int n, out bool there)
        {
            there = true;
            int allowed = Allowed(good, n);
            if (Knows(allowed, from, to)) return false;
            start ??= Start(from);
            if (start is not { } s) return there = false;
            _agent.Burden = (good, n);
            try { return Leads(s, to, allowed); }
            finally { _agent.Burden = null; }
        }
    }

    /// <summary>Beside the goods, where it gets to without them.</summary>
    private Int3? Start(HashSet<Int3> from)
    {
        var at = Simulation.RouteStart(_agent);
        if (from.Contains(at)) return at;
        var nearest = from.OrderBy(c => Nav.Heuristic(at, c));
        if (_sim.MoversIfAny?.MoverUnder(_agent) is { InGrid: false }) return nearest.First(); // where it will get off is not known yet
        foreach (var spot in nearest)
        {
            var one = new HashSet<Int3> { spot };
            if (!Knows(_free, [at], one) && Leads(at, one, _free)) return spot;
        }
        return null;
    }

    /// <summary>Is it known that no way leads from any of some cells to any of the others?</summary>
    private bool Knows(int allowed, HashSet<Int3> from, HashSet<Int3> to)
    {
        // (Overlaps goes through the set it is given: that has to be the small one.)
        foreach (var k in _known)
            if (k.Allowed >= allowed && (k.For == null || to.IsSubsetOf(k.For)) && (k.Around ? !k.Cells.Overlaps(from) : from.IsSubsetOf(k.Cells) && !k.Cells.Overlaps(to))) return true;
        return false;
    }

    private bool Leads(Int3 start, HashSet<Int3> goals, int allowed)
    {
        Learned learned = default;
        if (_sim.MoversIfAny?.Leads(_agent, start, goals, TurnRoutes.MaxCells, all: Searched > 0, out learned) is not { } leads)
        {
            var cells = NavCells.Open(World, ignoreFill: false, _agent.WadeBonus, _agent);
            try { leads = cells.Leads(start, goals, TurnRoutes.MaxCells, out learned); }
            finally { cells.Close(); }
        }
        if (learned.Cells is { } seen)
        {
            _known.Add(new Known(allowed, seen, learned.ForAll ? null : goals, learned.Around));
            if (!learned.Around)
            {
                Searched++;
                _sim.LongLoadSearches++;
            }
        }
        return leads;
    }
}

/// <summary>What there is to learn from a search that has found no way.</summary>
/// <param name="Cells">All cells it has come to; or if <paramref name="Around"/> all cells from which one gets to the goals, the start not among them. Null if there is nothing to learn.</param>
/// <param name="ForAll">It has come to all cells one can get to, so it has shown the same for every goal that is not among them. Else it looked for its own goals only.</param>
internal readonly record struct Learned(HashSet<Int3>? Cells, bool Around, bool ForAll);
