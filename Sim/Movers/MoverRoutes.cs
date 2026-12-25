namespace Sim;

/// <summary>
/// Finds the cheapest way by foot and by mover: one A* over cells, as in <see cref="Nav"/>, in
/// which the cells beside a mover's stops are joined to those beside its other stops. Riding
/// costs what the agent could have walked in the time, waiting for the mover included as
/// things stand now, so a lift competes with the stairs next to it.
///
/// A shaft is never walked into: the deck is not there to stand on unless the mover is, and
/// what is joined are the cells outside. To stay cheap, the estimate of what is left takes the
/// movers into account (<see cref="Remaining"/>), so the search heads for the lift as straight
/// as for the goal. Whether there might be stairs somewhere it could only find out by looking
/// everywhere; so when it takes long, it looks from the goal's side whether the place can be
/// walked to at all (<see cref="Flood"/>), and if not, reckons with rides only.
/// </summary>
internal sealed class MoverRoutes(MoverSim movers, Simulation sim)
{
    /// <summary>Extra cost, in cells of walking, of getting on and off.</summary>
    private const float Boarding = 2f;
    /// <summary>
    /// The estimate counts this much more than what has been walked. Across open ground hundreds
    /// of ways are equally short; this makes the search finish one instead of trying them all.
    /// A way found is at most this much longer than the shortest.
    /// </summary>
    private const float Hurry = 1.002f;
    private const float Sqrt2 = 1.41421356f;

    private readonly record struct Node(Int3 Cell, int Hub);

    /// <summary>A stop of a mover, with the box around the cells one gets on from.</summary>
    private sealed class Hub
    {
        public required Mover Mover;
        public required int Index, Point;
        /// <summary>First of the hubs of the same mover; they are consecutive.</summary>
        public int First, Count;
        public Int3 Min, Max;
        /// <summary>Cells beside the deck, with the deck cell each leads to.</summary>
        public List<(Int3 Outside, Int3 Deck)> Doors = new();
        /// <summary>Lower bound of the cost to the goal, from inside the mover standing here, and from beside it.</summary>
        public float Inside, Beside;
    }

    /// <summary>A walk, and the ride at the end of it, if any, with the way from where one gets off.</summary>
    internal sealed record Way(List<Int3> Walk, Mover? Mover = null, int From = 0, int To = 0, bool OnDeck = false, Way? Then = null)
    {
        /// <summary>The cell it leads to in the end.</summary>
        public Int3 End => Then?.End ?? Walk[^1];
    }

    private readonly List<Hub> _hubs = new();
    private readonly Dictionary<Int3, List<(Hub Hub, Int3 Deck)>> _doors = new();
    private int _version = -1;
    private float[,] _ride = new float[0, 0];

    private World World => sim.World;

    /// <summary>Brings the table of stops up to date. False if there is nothing to ride on.</summary>
    public bool Refresh(int version)
    {
        if (version == _version) return _hubs.Count > 0;
        _version = version;
        _hubs.Clear();
        _doors.Clear();
        foreach (var m in movers.All)
        {
            if (!m.Spec.Rideable || !m.Spec.Carries || m.Deck.Count == 0) continue;
            var stops = Enumerable.Range(0, m.Points.Count).Where(i => m.Points[i].IsStop).ToArray();
            if (stops.Length < 2) continue;
            int first = _hubs.Count;
            foreach (int i in stops)
            {
                var hub = new Hub { Mover = m, Index = _hubs.Count, Point = i, First = first, Count = stops.Length };
                var o = m.Points[i].Cell;
                foreach (var k in m.Deck)
                foreach (var side in MoverSim.Directions)
                {
                    if (side.Y != 0) continue;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        var outside = k + side + new Int3(0, dy, 0);
                        if (m.DeckSet.Contains(outside) || m.SolidAt.ContainsKey(outside) || Walled(m, k, outside)) continue;
                        hub.Doors.Add((o + outside, o + k));
                    }
                }
                if (hub.Doors.Count == 0) { hub.Min = hub.Max = o; }
                else
                {
                    hub.Min = hub.Max = hub.Doors[0].Outside;
                    foreach (var (c, _) in hub.Doors)
                    {
                        hub.Min = new Int3(Math.Min(hub.Min.X, c.X), Math.Min(hub.Min.Y, c.Y), Math.Min(hub.Min.Z, c.Z));
                        hub.Max = new Int3(Math.Max(hub.Max.X, c.X), Math.Max(hub.Max.Y, c.Y), Math.Max(hub.Max.Z, c.Z));
                    }
                }
                foreach (var (c, deck) in hub.Doors)
                {
                    if (!_doors.TryGetValue(c, out var list)) _doors[c] = list = new();
                    list.Add((hub, deck));
                }
                _hubs.Add(hub);
            }
        }
        return _hubs.Count > 0;
    }

    /// <summary>A wall of the mover's own body between a deck cell and one beside it, at the height of a body in either.</summary>
    internal static bool Walled(Mover m, Int3 a, Int3 b)
    {
        int low = Math.Min(a.Y, b.Y), high = Math.Max(a.Y, b.Y) + 1;
        for (int y = low; y <= high; y++)
            if (m.FaceAt.ContainsKey(FaceRef.Between(a with { Y = y }, b with { Y = y }))) return true;
        return false;
    }

    /// <param name="without">A mover not to ride on.</param>
    public Way? Find(Agent agent, Int3 start, Int3 goal, int maxExpanded, Mover? without = null) => Find(agent, start, new[] { goal }, maxExpanded, without);

    /// <summary>To whichever of several cells is the cheapest to get to. Those that nobody can stand in do not count, unless the agent is there already.</summary>
    public Way? Find(Agent agent, Int3 start, IReadOnlyList<Int3> goals, int maxExpanded, Mover? without = null)
    {
        Busy = true;
        try { return Search(agent, start, goals, maxExpanded, without); }
        finally { Busy = false; }
    }

    /// <summary>In the middle of a search.</summary>
    internal bool Busy { get; private set; }

    private readonly HashSet<Int3> _goals = new();
    /// <summary>The box around the goals: what is left to go is reckoned to that. Not if they lie far apart, or the search would look at all there is between them.</summary>
    private Int3 _goalMin, _goalMax;
    private readonly List<Int3> _farGoals = new();
    /// <summary>Places round one thing are closer together than this.</summary>
    private const int Together = 12;

    private Way? Search(Agent agent, Int3 start, IReadOnlyList<Int3> goals, int maxExpanded, Mover? without)
    {
        _without = without;
        int wade = agent.WadeBonus;
        if (!Nav.IsStandable(World, start, ignoreFill: true)) return null;
        _goals.Clear();
        foreach (var goal in goals)
        {
            if (goal == start) return new Way(new List<Int3> { start });
            if (!Nav.IsStandable(World, goal, wadeBonus: wade)) continue;
            (_goalMin, _goalMax) = _goals.Count == 0 ? (goal, goal) : (Least(_goalMin, goal), Most(_goalMax, goal));
            _goals.Add(goal);
        }
        if (_goals.Count == 0) return null;
        _farGoals.Clear();
        if (_goalMax.X - _goalMin.X + _goalMax.Y - _goalMin.Y + _goalMax.Z - _goalMin.Z > Together)
        {
            foreach (var goal in goals) if (_goals.Contains(goal)) _farGoals.Add(goal);
            maxExpanded *= Math.Min(_farGoals.Count, 8); // each would have as much if it were the only one
        }
        Expanded = 0;
        _enclosed = null;
        bool closed = Flood(agent, start, Nav.PenCheckCells, out bool onFoot);
        if (closed && !AnyDoorInside()) return null;
        PriceRides(agent);

        var open = new PriorityQueue<Node, float>();
        var best = new Dictionary<Node, float>();
        var from = new Dictionary<Node, Node>();
        var boardedAt = new Dictionary<int, int>(); // hub one gets off at: hub one got on at
        var neighbours = new List<(Int3 Cell, float Cost)>(12);
        var first = new Node(start, -1);
        int expanded = 0;

        void Reach(Node to, Node via, float cost)
        {
            if (best.TryGetValue(to, out float old) && old <= cost) return;
            best[to] = cost;
            from[to] = via;
            if (to.Hub >= 0) boardedAt[to.Hub] = _lastBoard;
            open.Enqueue(to, cost + (to.Hub >= 0 ? _hubs[to.Hub].Inside : Remaining(to.Cell)) * Hurry);
        }

        void Begin()
        {
            best[first] = 0;
            open.Enqueue(first, Remaining(start) * Hurry);
            // Standing on a mover at a stop already: it can be ridden from here.
            if (movers.MoverAtStop(start) is { } under)
                foreach (var hub in _hubs)
                    if (hub.Mover == under && hub.Point == under.At && under.Running) Board(hub, first, 0);
        }

        Begin();

        while (open.TryDequeue(out var node, out float priority))
        {
            if (float.IsPositiveInfinity(priority)) return null; // nothing left that leads anywhere
            float g = best[node];
            float left = node.Hub >= 0 ? _hubs[node.Hub].Inside : Remaining(node.Cell);
            if (priority > g + left * Hurry + 0.0001f) continue; // stale queue entry
            if (node.Hub < 0 && _goals.Contains(node.Cell)) return Trace(node, from, boardedAt);
            Expanded++;
            if (++expanded > maxExpanded) return null;
            if (expanded == SecondThoughts && !closed && !onFoot)
            {
                // It takes long. If the goal can only be ridden to, begin again knowing that.
                closed = Flood(agent, start, EnclosedCells, out onFoot);
                if (closed)
                {
                    if (!AnyDoorInside()) return null;
                    PriceRides(agent);
                    open.Clear();
                    best.Clear();
                    from.Clear();
                    boardedAt.Clear();
                    Begin();
                    continue;
                }
            }

            if (node.Hub >= 0)
            {
                var hub = _hubs[node.Hub];
                foreach (var (outside, deck) in hub.Doors)
                    if (CanBoard(hub, outside, deck, agent, gettingOff: true)) Reach(new Node(outside, -1), node, g + Boarding / 2);
                continue;
            }
            Nav.Neighbours(World, node.Cell, neighbours, wadeBonus: wade, mover: agent);
            foreach (var (next, cost) in neighbours) Reach(new Node(next, -1), node, g + cost);
            if (!_doors.TryGetValue(node.Cell, out var doors)) continue;
            foreach (var (hub, deck) in doors)
                if (hub.Beside < float.PositiveInfinity && CanBoard(hub, node.Cell, deck, agent, gettingOff: false)) Board(hub, node, g + Boarding / 2);
        }
        return null;

        void Board(Hub hub, Node via, float g)
        {
            _lastBoard = hub.Index;
            for (int j = hub.First; j < hub.First + hub.Count; j++)
                if (j != hub.Index && _ride[hub.Index, j - hub.First] is var cost and < float.PositiveInfinity)
                    Reach(new Node(default, j), via, g + cost);
        }
    }

    private int _lastBoard;
    private Mover? _without;
    /// <summary>How many cells and stops the last search looked at.</summary>
    internal int Expanded { get; private set; }

    /// <summary>All of the way found, a walk and a ride at a time.</summary>
    private Way Trace(Node end, Dictionary<Node, Node> from, Dictionary<int, int> boardedAt)
    {
        var nodes = new List<Node> { end };
        for (var n = end; from.TryGetValue(n, out var via); n = via) nodes.Add(via);
        nodes.Reverse();
        return From(0);

        Way From(int i)
        {
            var walk = new List<Int3>();
            for (; i < nodes.Count; i++)
            {
                var n = nodes[i];
                if (n.Hub < 0) { walk.Add(n.Cell); continue; }
                var on = _hubs[boardedAt[n.Hub]];
                bool onDeck = movers.MoverAtStop(walk[^1]) == on.Mover;
                return new Way(walk, on.Mover, on.Point, _hubs[n.Hub].Point, onDeck, From(i + 1));
            }
            return new Way(walk);
        }
    }

    /// <summary>
    /// Could the agent step between a cell beside a stop and the deck, if the mover were there?
    /// When it is, this is the ordinary question; otherwise only what the world has there counts.
    /// </summary>
    private bool CanBoard(Hub hub, Int3 outside, Int3 deck, Agent agent, bool gettingOff)
    {
        var m = hub.Mover;
        int wade = agent.WadeBonus;
        if (!Nav.IsStandable(World, outside, ignoreFill: !gettingOff, wadeBonus: wade)) return false;
        if (m.InGrid && m.At == hub.Point)
            return gettingOff ? Nav.CanStep(World, deck, outside, false, wade, agent) : Nav.CanStep(World, outside, deck, false, wade, agent);

        float deckFeet = deck.Y + (m.SlabDeck.Contains(deck - m.Points[hub.Point].Cell) ? 0.5f : 0f);
        if (Math.Abs(Nav.FeetHeight(World, outside) - deckFeet) > Nav.MaxStep + 0.001f) return false;
        if (World.IsFullSolid(deck) || World.GetSolid(deck + Int3.Up) != MaterialTable.Air) return false;
        int low = Math.Min(outside.Y, deck.Y), high = Math.Max(outside.Y, deck.Y) + 1;
        for (int y = low; y <= high; y++)
            if (World.WallBetween(outside with { Y = y }, deck with { Y = y })) return false;
        return Nav.Portal(World, outside, deck, agent, out _, out _);
    }

    /// <summary>After looking at this many cells the search asks whether the goal can be walked to at all.</summary>
    private const int SecondThoughts = 400;
    /// <summary>The largest place, in cells, that is recognised as one that can only be ridden to.</summary>
    private const int EnclosedCells = 3000;

    /// <summary>All cells from which one can walk to a goal, if these are few and the start is not among them.</summary>
    private HashSet<Int3>? _enclosed;

    /// <summary>
    /// Walks backwards from the goals. True, and <see cref="_enclosed"/> set, if that comes to an
    /// end within so many cells without having met the start.
    /// </summary>
    private bool Flood(Agent agent, Int3 start, int most, out bool onFoot)
    {
        onFoot = false;
        var seen = new HashSet<Int3>(_goals);
        var queue = new Queue<Int3>(_goals);
        while (queue.TryDequeue(out var c))
        {
            for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
            {
                if ((dx == 0 && dz == 0) || (dy != 0 && dx != 0 && dz != 0)) continue;
                var n = new Int3(c.X + dx, c.Y + dy, c.Z + dz);
                if (seen.Contains(n) || !Nav.CanStep(World, n, c, false, agent.WadeBonus, agent)) continue;
                if (n == start) { onFoot = true; return false; }
                if (seen.Count >= most) return false;
                seen.Add(n);
                queue.Enqueue(n);
            }
        }
        _enclosed = seen;
        return true;
    }

    private bool AnyDoorInside()
    {
        foreach (var hub in _hubs) if (DoorInside(hub)) return true;
        return false;
    }

    private bool DoorInside(Hub hub)
    {
        foreach (var (outside, _) in hub.Doors) if (_enclosed == null || _enclosed.Contains(outside)) return true;
        return false;
    }

    // ---- what rides cost ----

    /// <summary>Fills in what riding from each stop to each other costs now, and the least that is left to the goal from every stop.</summary>
    private void PriceRides(Agent agent)
    {
        float pace = agent.Speed > 0.1f ? Math.Min(agent.Speed, 100f) : 0.1f; // cells per second; also for what is not a number
        int widest = 0;
        foreach (var hub in _hubs) widest = Math.Max(widest, hub.Count);
        if (_ride.GetLength(0) < _hubs.Count || _ride.GetLength(1) < widest) _ride = new float[_hubs.Count, widest];
        foreach (var hub in _hubs)
        {
            hub.Inside = !DoorInside(hub) ? float.PositiveInfinity : Boarding / 2 + ToGoal(hub.Min, hub.Max);
            for (int j = 0; j < hub.Count; j++)
            {
                long ticks = hub.Mover.Running && hub.Mover != _without ? MoverSim.RideTicks(hub.Mover, hub.Point, _hubs[hub.First + j].Point) : -1;
                _ride[hub.Index, j] = ticks < 0 || j == hub.Index - hub.First ? float.PositiveInfinity : ticks * pace / 60f;
            }
        }
        // Until nothing gets any shorter; more than a few rounds take a chain of as many movers.
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (var hub in _hubs)
            {
                hub.Beside = float.PositiveInfinity;
                for (int j = 0; j < hub.Count; j++) hub.Beside = Math.Min(hub.Beside, Boarding / 2 + _ride[hub.Index, j] + _hubs[hub.First + j].Inside);
            }
            foreach (var hub in _hubs)
            {
                if (hub.Doors.Count == 0) continue;
                foreach (var other in _hubs)
                {
                    if (other.Beside >= hub.Inside) continue;
                    float via = Boarding / 2 + Gap(hub, other) + other.Beside;
                    if (via < hub.Inside - 0.001f) { hub.Inside = via; changed = true; }
                }
            }
        }
    }

    /// <summary>No way from the cell to a goal is cheaper than this, by foot or with movers.</summary>
    private float Remaining(Int3 c)
    {
        float least = _enclosed == null || _enclosed.Contains(c) ? ToGoal(c, c) : float.PositiveInfinity;
        foreach (var hub in _hubs)
            if (hub.Beside < least) least = Math.Min(least, Distance(c, hub.Min, hub.Max) + hub.Beside);
        return least;
    }

    /// <summary>Lower bound of the walk from a box to the nearest goal.</summary>
    private float ToGoal(Int3 min, Int3 max)
    {
        if (_farGoals.Count == 0) return Gap(min, max, _goalMin, _goalMax);
        float least = float.PositiveInfinity;
        foreach (var goal in _farGoals) least = Math.Min(least, Gap(min, max, goal, goal));
        return least;
    }

    /// <summary>Lower bound of the walk from a cell to a box.</summary>
    private static float Distance(Int3 c, Int3 min, Int3 max) =>
        Walk(Outside(c.X, min.X, max.X), Outside(c.Y, min.Y, max.Y), Outside(c.Z, min.Z, max.Z));

    private static float Gap(Hub a, Hub b) => Gap(a.Min, a.Max, b.Min, b.Max);

    private static float Gap(Int3 aMin, Int3 aMax, Int3 bMin, Int3 bMax) =>
        Walk(Between(aMin.X, aMax.X, bMin.X, bMax.X), Between(aMin.Y, aMax.Y, bMin.Y, bMax.Y), Between(aMin.Z, aMax.Z, bMin.Z, bMax.Z));

    private static Int3 Least(Int3 a, Int3 b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
    private static Int3 Most(Int3 a, Int3 b) => new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));

    private static float Walk(int dx, int dy, int dz) => Math.Max(Math.Max(dx, dz) + (Sqrt2 - 1) * Math.Min(dx, dz), dy);
    private static int Outside(int v, int min, int max) => v < min ? min - v : v > max ? v - max : 0;
    private static int Between(int aMin, int aMax, int bMin, int bMax) => aMax < bMin ? bMin - aMax : bMax < aMin ? aMin - bMax : 0;
}

public sealed partial class MoverSim
{
    /// <summary>The mover at a stop whose deck a cell is.</summary>
    internal Mover? MoverAtStop(Int3 cell) => _deckAt.TryGetValue(cell, out int id) ? Get(id) : null;

    /// <summary>
    /// How long it takes, in ticks and as things stand now, until a mover has come to one stop
    /// and gone on to another. -1 if it never does. An estimate: it assumes that nothing gets in the way.
    /// </summary>
    internal static long RideTicks(Mover m, int from, int to)
    {
        long top = m.Speed * 60L;
        long starting = m.Spec.Acceleration > 0 ? top / m.Spec.Acceleration : 0;
        long Leg(int a, int b) => Mover.Distance(m.Points[a].Cell, m.Points[b].Cell) / top;

        if (m.Spec.Schedule == MoverSchedule.OnDemand)
        {
            long Travel(int a, int b)
            {
                long sum = a == b ? 0 : starting;
                for (int s = Math.Sign(b - a), k = a; k != b; k += s) sum += Leg(k, k + s);
                return sum;
            }
            long here = m.Offset == 0 ? Travel(m.At, from) : Travel(m.Toward, from) + (m.SegmentLength - m.Offset) / top;
            return here + Travel(from, to) + m.Points[from].WaitTicks;
        }

        // On a schedule: follow it until it has been to both.
        long time = 0;
        int at = m.At, heading = m.Heading;
        bool been = m.InGrid && at == from;
        if (been) time += m.Wait;
        else if (m.InGrid) time += m.Wait;
        for (int i = 0; i < 4 * m.Points.Count + 4; i++)
        {
            int next = m.Next(at, heading);
            if (next < 0) { heading = -heading; next = m.Next(at, heading); }
            long leg = Leg(at, next);
            if (i == 0 && m.Offset > 0) leg = Math.Max(0, leg - m.Offset / top);
            time += leg;
            at = next;
            if (!m.Points[at].IsStop) continue;
            if (been && at == to) return time;
            been |= at == from;
            time += m.Points[at].WaitTicks + starting;
        }
        return -1;
    }
}
