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
    /// <summary>On its turn, and rides may cost points: then the way makes a difference with any load, as there may be a ride it can never pay.</summary>
    private readonly bool _pays;
    /// <summary>The last question came upon something it can never pay.</summary>
    private bool _tooDear;
    private readonly List<Known> _known = new();

    /// <summary>
    /// What a search in vain has shown for whoever is allowed on so many kinds of ladders, or on fewer. Either all cells one gets to from where it began; or, if it is
    /// <paramref name="Around"/> the goals, all from which one gets to them. <paramref name="For"/>: only for goals among these, null for any.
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
        _pays = Pays(sim, agent);
    }

    private World World => _sim.World;

    /// <summary>May rides cost the agent action points now?</summary>
    public static bool Pays(Simulation sim, Agent agent) => sim.MoversIfAny?.InTurns.RidePoints != null && sim.GoesByTurns(agent);

    /// <summary>How many searches had to look at all there is to see, or as much as they may: those are the dear ones.</summary>
    public int Searched { get; private set; }
    /// <summary>How many of them have not seen everything, or found a ride that is too dear: they have shown nothing for other places.</summary>
    public int GaveUp { get; private set; }

    /// <summary>Is there a reason to ask for the way with so many of these? If not, nor is there with fewer.</summary>
    public bool Matters(EntityDef good, int count) => _walks && (_pays || Allowed(good, count) != _free);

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
        // If it gets there no better without the load, only what can never be paid is a reason to leave it.
        if (Allowed(good, count) == _free) return _tooDear ? 0 : count;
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
            (there, _tooDear) = (true, false);
            int allowed = Allowed(good, n);
            if (Knows(allowed, from, to)) return false;
            start ??= Start(from);
            if (start is not { } s) return there = false;
            _agent.Burden = (good, n);
            try { return Goes(s, to, allowed) != null; }
            finally { _agent.Burden = null; }
        }
    }

    /// <summary>Beside the goods, where it gets to without them.</summary>
    private Int3? Start(HashSet<Int3> from)
    {
        var at = Simulation.RouteStart(_agent);
        if (_sim.MoversIfAny?.MoverUnder(_agent) is { InGrid: false } && !from.Contains(at)) return from.MinBy(c => Nav.Heuristic(at, c)); // where it will get off is not known yet
        return Knows(_free, [at], from) ? null : Goes(at, from, _free);
    }

    /// <summary>Is it known that no way leads from any of some cells to any of the others?</summary>
    private bool Knows(int allowed, HashSet<Int3> from, HashSet<Int3> to)
    {
        // (Overlaps goes through the set it is given: that has to be the small one.)
        foreach (var k in _known)
            if (k.Allowed >= allowed && (k.For == null || to.IsSubsetOf(k.For))
                && (k.Around ? to.IsSubsetOf(k.Cells) && !k.Cells.Overlaps(from) : from.IsSubsetOf(k.Cells) && !k.Cells.Overlaps(to))) return true;
        return false;
    }

    /// <summary>
    /// Where an order to one of some cells would bring the agent from a cell; null if nowhere. These are the searches that orders use (<see cref="Simulation.OrderWork"/>), with
    /// the same limits: what is said here is what the order comes to.
    /// </summary>
    private Int3? Goes(Int3 start, HashSet<Int3> goals, int allowed)
    {
        if (goals.Contains(start)) return start;
        bool inTurns = _sim.GoesByTurns(_agent);
        Learned learned = default;
        var end = inTurns ? InTurn(start, goals, out learned) : null;
        if (end == null && !learned.TooDear)
        {
            if (_sim.MoversIfAny is { } movers && movers.FindWay(_agent, start, goals, out var way, out var seen))
            {
                learned = seen;
                end = way?.End;
                if (inTurns && way != null && (way.Mover == null || movers.TooDear(_agent, way))) (end, learned) = (null, new Learned { TooDear = true });
            }
            else if (!inTurns) end = OnFoot(start, goals, out learned);
        }
        if (end != null) return end;
        _tooDear = learned.TooDear;
        if (learned.Partly || learned.TooDear) GaveUp++;
        else if (learned.Cells is { } cells) _known.Add(new Known(allowed, cells, learned.For, learned.Around));
        if (learned.Partly || learned.TooDear || learned is { Cells: not null, Around: false })
        {
            Searched++;
            _sim.LongLoadSearches++;
        }
        return null;
    }

    private Int3? InTurn(Int3 start, HashSet<Int3> goals, out Learned learned)
    {
        learned = default;
        var cells = NavCells.Open(World, ignoreFill: false, _agent.WadeBonus, _agent);
        try
        {
            if (cells.ClosedOff(start, goals, Nav.PenCheckCells, out _))
            {
                learned = new(cells.Found(), null, Around: true, Partly: false);
                return null;
            }
        }
        finally { cells.Close(); }
        var (routes, reached) = _sim.TurnSearch(start, int.MaxValue, goals.ToArray(), _agent.WadeBonus, _agent);
        if (reached is not { } end)
        {
            learned = new(routes.Costs().Keys.ToHashSet(), World.WayCost != null ? goals : null, Around: false, routes.GaveUp);
            return null;
        }
        // A single step that takes more than it ever has it cannot take.
        var way = routes.WayTo(end);
        for (int i = 1; i < way.Count; i++)
            if (Nav.StepPoints(World, way[i - 1], way[i], _agent) > _agent.MaxActionPoints)
            {
                learned = new Learned { TooDear = true };
                return null;
            }
        return end;
    }

    /// <summary>
    /// So many cells one search for all goals may look at, where the order looks at <see cref="TurnRoutes.MaxCells"/> for each. It needs up to some 3 % more than the order's best.
    /// With much more than that it would find ways that the order then looks for in vain, once for each goal.
    /// </summary>
    private const int ForAllGoals = TurnRoutes.MaxCells + TurnRoutes.MaxCells / 25;

    private Int3? OnFoot(Int3 start, HashSet<Int3> goals, out Learned learned)
    {
        learned = default;
        if (_agent.Spirit == null && !Nav.IsStandable(World, start, ignoreFill: true, mover: _agent)) return null;
        // The order searches for each goal by itself, which is dear if there is no way. So first one search for all of them.
        var cells = NavCells.Open(World, ignoreFill: false, _agent.WadeBonus, _agent);
        try
        {
            if (cells.ClosedOff(start, goals, Nav.PenCheckCells, out _))
            {
                learned = new(cells.Found(), null, Around: true, Partly: false);
                return null;
            }
            if (!cells.Leads(start, goals, ForAllGoals))
            {
                // (Into some cells one goes only if one is sent there: for others of these it has shown nothing.)
                learned = cells.GaveUp ? new(null, null, Around: false, Partly: true) : new(cells.ComeTo(), World.WayCost != null ? goals : null, Around: false, Partly: false);
                return null;
            }
        }
        finally { cells.Close(); }
        // What counts is what the order says.
        var way = _sim.WayOnFoot(_agent, start, goals.ToArray(), goal => Nav.FindPath(World, start, goal, wadeBonus: _agent.WadeBonus, mover: _agent));
        if (way == null) learned = new(null, null, Around: false, Partly: true);
        return way?[^1];
    }
}

/// <summary>What there is to learn from a search that has found no way.</summary>
/// <param name="Cells">All cells it has come to; or if <paramref name="Around"/> all cells from which one gets to the goals, the start not among them. Null if there is nothing to learn.</param>
/// <param name="For">It holds only for goals among these; null: for any.</param>
/// <param name="Partly">It has given up before it had seen everything, so there may be a way after all, from the same place or from another.</param>
internal readonly record struct Learned(HashSet<Int3>? Cells, HashSet<Int3>? For, bool Around, bool Partly)
{
    /// <summary>There is a way, but on its turn the agent never has the points for some part of it.</summary>
    public bool TooDear { get; init; }
}
