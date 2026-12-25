namespace Sim;

/// <summary>
/// The part of a way that is ridden, after the cells of the <see cref="MoveRoute"/> it belongs to. Times are in
/// seconds of the simulation, and null where they cannot be known: see DESIGN.md, section 24.
/// </summary>
/// <param name="Mover">What is ridden on.</param>
/// <param name="From">The stop to get on at, beside which the walk ends. Null if the agent is on it and it is moving already.</param>
/// <param name="To">The stop to get off at. Null, with <paramref name="From"/>, for the next one, whichever that is.</param>
/// <param name="AtStop">Is it standing at <paramref name="From"/> now?</param>
/// <param name="Wait">How long the agent waits for it there.</param>
/// <param name="Travel">From then on until it can get off: getting on, until it leaves, and the ride.</param>
/// <param name="Then">
/// The way from there, first the place on the mover, as it looks now; it may hold another ride. The agent
/// searches anew when it gets there. Null in turn-based mode, and while riding already.
/// </param>
public sealed record RideAhead(Mover Mover, string? From, string? To, bool AtStop, double? Wait, double? Travel, MoveRoute? Then);

// What an order that leads through movers would do, told without giving it. The way comes from the
// same search the order uses. For how long it will take, copies of the movers are run ahead
// as StepMover runs the real ones, by themselves and without looking at the world.
public sealed partial class MoverSim
{
    /// <summary>No looking ahead beyond this many ticks: ten minutes.</summary>
    private const int MostForeseen = 36000;

    /// <summary>What <see cref="Order"/> would answer, null included, and the way. Changes nothing.</summary>
    internal OrderResult? Preview(Agent agent, Int3 goal, int maxExpanded, in Simulation.Standing standing, out MoveRoute? route)
    {
        route = null;
        if (_movers.Count == 0 || agent.OffTheGround) return null;
        if (MoverUnder(agent) is { InGrid: false } under)
        {
            route = agent.Cell == goal ? OnFoot(new List<Int3> { agent.Cell }, 0) : RidingOn(agent, under);
            return OrderResult.Ok;
        }
        if (Routes() is not { } routes) return null;
        var way = routes.Find(agent, standing.Start, goal, maxExpanded);
        var why = _sim.After(agent, standing, way == null ? Reason.Unreachable : Reason.None);
        if (!why.IsNone) return why;
        var found = Foretell(agent, way!); // asks about doors at the decks once more
        why = _sim.After(agent, standing, Reason.None);
        if (!why.IsNone) return why;
        route = found;
        return OrderResult.Ok;
    }

    /// <summary>The first ride of the way an agent would take in real time. Null if there is no way, or one without a ride.</summary>
    internal (Int3 Landing, RideAhead Ride)? FirstRide(Agent agent, Int3 start, Int3 goal)
    {
        if (_movers.Count == 0 || agent.OffTheGround) return null;
        if (Routes()?.Find(agent, start, goal, TurnRoutes.MaxCells) is not { Mover: { } m } way) return null;
        return (way.Walk[^1], Ahead(way, m, null, null, null));
    }

    private static MoveRoute OnFoot(List<Int3> cells, double seconds) => new(cells, new int[cells.Count], cells.Count - 1, seconds);

    /// <summary>For one on a mover on its way: it sees at the next stop.</summary>
    internal static MoveRoute RidingOn(Agent agent, Mover under) =>
        OnFoot(new List<Int3> { agent.Cell }, 0) with { Ride = new RideAhead(under, null, null, false, null, null, null) };

    private static RideAhead Ahead(MoverRoutes.Way way, Mover m, double? wait, double? travel, MoveRoute? then) =>
        new(m, m.Points[way.From].Stop, m.Points[way.To].Stop, m.InGrid && m.At == way.From, wait, travel, then);

    internal MoveRoute Foretell(Agent agent, MoverRoutes.Way way)
    {
        var ghosts = new Dictionary<Mover, (Mover Ghost, long Now)>();
        double seconds = _sim.WalkingTime(agent, way.Walk);
        // Whoever stands on it already sends it off with the order itself; otherwise a step of the trip sees to it.
        bool off = way.OnDeck && way.Walk.Count == 1 && agent.Path == null;
        return Leg(way, way.Walk, seconds, off ? 0 : Math.Max(1, Ticks(seconds)));

        // arrived: the tick, counted from now, in which the agent has done this walk. Null if that is not known.
        MoveRoute Leg(MoverRoutes.Way w, List<Int3> cells, double walk, long? arrived)
        {
            var route = OnFoot(cells, walk);
            if (w.Mover is not { } m || w.Then is not { } next) return route;
            var landing = w.Walk[^1];
            (Int3 Place, double Seconds)? on = w.OnDeck ? (landing - m.Points[w.From].Cell, 0) : PlaceAhead(m, m.Points[w.From].Cell, m.Points[w.To].Cell, landing, way.End, agent);
            double? wait = null, travel = null;
            long? there = null;
            // On its way across the deck the agent itself would keep the mover from leaving on time.
            if (!w.OnDeck && (m.Spec.Schedule != MoverSchedule.OnDemand || m.Requests.Count > 0) && m.InGrid
                && (m.DeckSet.Contains(agent.Cell - m.Origin) || w.Walk.Exists(c => m.DeckSet.Contains(c - m.Origin)))) arrived = null;
            if (arrived is { } a && on is { } board && Foresee(m, agent, w.From, w.To, a, w.OnDeck, Math.Max(1, Ticks(board.Seconds)), ghosts) is { } t)
            {
                wait = (t.Come - a) * Simulation.TickSeconds;
                travel = (t.There - t.Come) * Simulation.TickSeconds;
                there = t.There;
            }

            // From the place on the deck to the cell beside it, and on.
            var on2 = new List<Int3>(next.Walk);
            double rest = _sim.WalkingTimeFrom(agent, next.Walk);
            if (on is { } p && WayOnDeck(m, m.Points[w.To].Cell, next.Walk[0], agent) is { } deck && deck.TryGetValue(p.Place, out var step))
            {
                rest += step.Seconds;
                var inside = new List<Int3>();
                for (Int3? k = p.Place; k is { } c; k = deck[c].Before) inside.Add(m.Points[w.To].Cell + c);
                on2.InsertRange(0, inside);
            }
            var then = Leg(next, on2, rest, there + Math.Max(1, Ticks(rest)));
            return route with { Ride = Ahead(w, m, wait, travel, then) };
        }

        static long Ticks(double seconds) => (long)Math.Ceiling(Math.Min(seconds, 1e6) / Simulation.TickSeconds - 1e-6);
    }

    // ---- on the deck ----

    /// <summary>Where <see cref="PlaceOnDeck"/> would send the agent once the mover is there, and how long it walks to it. Null if it is full.</summary>
    private (Int3 Place, double Seconds)? PlaceAhead(Mover m, Int3 at, Int3 arrives, Int3 landing, Int3 goal, Agent agent)
    {
        // Where cells are dear or forbidden, the way to a place counts as well. With the mover there it is looked for as it will be then.
        if (World.WayCost != null && m.InGrid && m.Origin == at)
            return PlaceOnDeck(m, agent, landing, arrives, goal, out _, out _) is { } path ? (path[^1] - at, _sim.WalkingTimeFrom(agent, path)) : null;
        (Int3 Place, double Seconds)? best = null;
        int most = -1;
        float least = 0;
        foreach (var (k, way) in WayOnDeck(m, at, landing, agent, gettingOn: true))
        {
            if (m.Agents.Exists(t => t.Offset == k && t.Id != agent.Id)) continue;
            var c = at + k;
            int far = Math.Abs(c.X - landing.X) + Math.Abs(c.Z - landing.Z) + 4 * Math.Abs(c.Y - landing.Y) + (Math.Abs(c.Y - landing.Y) <= 1 ? 1000 : 0);
            float danger = 0;
            if (World.WayCost is { } ways && !Suits(ways, agent, landing, c, arrives + k, goal, ref danger)) continue;
            bool level = far >= 1000;
            if (best is { } b && (level != most >= 1000 ? !level : danger != least ? danger > least : far < most || (far == most && Compare(k, b.Place) > 0))) continue;
            (most, least, best) = (far, danger, (k, way.Seconds));
        }
        return best;
    }

    /// <summary>Of two ways that are equally long the one that stays on the deck is taken.</summary>
    private const double LeavingTheDeck = 1e-4;

    /// <summary>
    /// From a cell beside a stop to every cell of the deck, by offset: the time and the cell one comes
    /// from. What stands or lies on the deck counts while the mover is at some stop, where the world has it.
    /// Getting on where cells are dear or forbidden, it is the cheapest way that counts, as in <see cref="PlaceOnDeck"/>: never through a
    /// cell that the agent does not enter, and a place that is reached more cheaply round the outside of the deck is left out.
    /// </summary>
    private Dictionary<Int3, (double Seconds, Int3? Before)> WayOnDeck(Mover m, Int3 at, Int3 outside, Agent agent, bool gettingOn = false)
    {
        var o = m.Origin;
        var ways = gettingOn ? World.WayCost : null;
        var found = new Dictionary<Int3, (double Cost, double Seconds, Int3? Before, bool Round)>();
        var done = new HashSet<Int3> { outside - at };
        var open = new PriorityQueue<Int3, double>();
        Int3 min = outside - at, max = min;
        foreach (var k in m.Deck)
        {
            min = new(Math.Min(min.X, k.X), Math.Min(min.Y, k.Y), Math.Min(min.Z, k.Z));
            max = new(Math.Max(max.X, k.X), Math.Max(max.Y, k.Y), Math.Max(max.Z, k.Z));
        }
        bool Near(Int3 k) => ways != null && k.X >= min.X - 1 && k.X <= max.X + 1 && k.Y >= min.Y && k.Y <= max.Y && k.Z >= min.Z - 1 && k.Z <= max.Z + 1
            && !m.SolidAt.ContainsKey(k) && !m.SolidAt.ContainsKey(k + Int3.Up);
        double Feet(Int3 k) => m.DeckSet.Contains(k) ? k.Y + (m.SlabDeck.Contains(k) ? 0.5 : 0) : Nav.FeetHeight(World, at + k) - at.Y;
        bool Stand(Int3 k) => m.DeckSet.Contains(k)
            ? m.InGrid ? Nav.IsStandable(World, o + k, wadeBonus: agent.WadeBonus) : !m.SolidAt.ContainsKey(k) || m.SlabDeck.Contains(k)
            : Nav.IsStandable(World, at + k, wadeBonus: agent.WadeBonus);
        bool Open(Int3 a, Int3 b) => (m.DeckSet.Contains(a), m.DeckSet.Contains(b)) switch
        {
            (true, true) when m.InGrid => Nav.CanStep(World, o + a, o + b, false, agent.WadeBonus, agent),
            (false, false) => !Walled(m, a, b) && (ways == null || Nav.CanStep(World, at + a, at + b, false, agent.WadeBonus, agent)),
            _ => !Walled(m, a, b),
        };

        void From(Int3 a, double cost, double seconds, Int3? before, bool round)
        {
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (dx == 0 && dz == 0) continue;
                var b = a + new Int3(dx, dy, dz);
                bool deck = m.DeckSet.Contains(b);
                if (!(deck || Near(b)) || done.Contains(b) || !Stand(b) || Math.Abs(Feet(b) - Feet(a)) > Nav.MaxStep + 0.001) continue;
                if (dx == 0 || dz == 0) { if (!Open(a, b)) continue; }
                else
                {
                    var (p, q) = (a + new Int3(dx, 0, 0), a + new Int3(0, 0, dz));
                    if (dy != 0 || !Stand(p) || !Stand(q) || !Open(a, p) || !Open(a, q) || !Open(p, b) || !Open(q, b)) continue;
                }
                float extra = 0;
                if (ways != null && !Ways.Enters(ways, agent, at + a, at + b, isGoal: false, ref extra)) continue;
                double high = Feet(b) - Feet(a);
                double walk = Math.Sqrt(dx * dx + dz * dz + high * high) * (!deck ? Nav.MoveCost(World, at + b) : m.InGrid ? Nav.MoveCost(World, o + b) : 1);
                double total = cost + walk + extra + (deck || round ? 0 : LeavingTheDeck);
                if (found.TryGetValue(b, out var old) && old.Cost <= total) continue;
                found[b] = (total, seconds + walk / agent.Speed, before, round || !deck);
                open.Enqueue(b, total);
            }
        }

        From(outside - at, 0, 0, null, false);
        while (open.TryDequeue(out var k, out double t))
            if (found[k] is var f && t <= f.Cost && done.Add(k)) From(k, f.Cost, f.Seconds, k, f.Round);
        var on = new Dictionary<Int3, (double Seconds, Int3? Before)>();
        foreach (var (k, f) in found)
            if (!f.Round) on[k] = (f.Seconds, f.Before);
        return on;
    }

    private static bool Walled(Mover m, Int3 a, Int3 b) => MoverRoutes.Walled(m, a, b);

    // ---- running ahead ----

    /// <summary>
    /// When, in ticks from now, a mover will have come for an agent that is at the stop from tick
    /// <paramref name="arrived"/> on (or, if <paramref name="onDeck"/>, has finished its step on the mover, which waits for that), and when it will be where the agent gets off. Null if it cannot be known: it is stopped or held
    /// up, hangs on a rope, or somebody else is about to send it somewhere.
    /// </summary>
    private (long Come, long There)? Foresee(Mover m, Agent agent, int from, int to, long arrived, bool onDeck, long boarding, Dictionary<Mover, (Mover Ghost, long Now)> ghosts)
    {
        if (!m.Running || m.BlockedBy != null || m.Docking || arrived > MostForeseen || m.Hoist != null) return null; // (how fast a hoist goes depends on what will be on it)
        bool called = m.Spec.Schedule == MoverSchedule.OnDemand;
        if (called)
            foreach (var t in _trips.Values)
                if (t.Mover == m.Id && t.Agent != agent.Id) return null;
        var (g, now) = ghosts.TryGetValue(m, out var kept) ? kept : (Ghost(m), 0L);

        // In each tick the trips are seen to first, and then the movers move.
        for (; now + 1 < arrived; now++) StepAlone(g, held: onDeck);
        long tick = arrived;
        for (; !(g.InGrid && g.At == from); tick++)
        {
            if (tick - arrived > MaxTripWait) return null;
            if (called) Ask(from);
            if (tick > now) { StepAlone(g, held: false); now = tick; }
        }
        long come = tick, aboard = onDeck ? come : come + boarding;
        for (tick = Math.Max(come, now + 1); tick < aboard; tick++) { StepAlone(g, held: true); now = tick; }
        for (tick = aboard; !(g.InGrid && g.At == to); tick++)
        {
            if (tick - aboard > MostForeseen) return null;
            if (called) Ask(to);
            if (tick > now) { StepAlone(g, held: false); now = tick; }
        }
        ghosts[m] = (g, now);
        return (come, tick);

        void Ask(int point)
        {
            if (!(g.InGrid && g.At == point) && !g.Requests.Contains(point)) { g.Requests.Add(point); g.Retry = 0; }
        }
    }

    private static Mover Ghost(Mover m)
    {
        var g = new Mover(m.Id, m.Spec)
        {
            At = m.At, Toward = m.Toward, Heading = m.Heading, Offset = m.Offset, Velocity = m.Velocity,
            InGrid = m.InGrid, Speed = m.Speed, Wait = m.Wait, Retry = m.Retry,
        };
        g.Requests.AddRange(m.Requests);
        return g;
    }

    /// <summary>What <see cref="StepMover"/> does to a mover's place and speed when nothing is in its way.</summary>
    /// <param name="held">Somebody is getting on: it does not leave.</param>
    private static void StepAlone(Mover g, bool held)
    {
        if (Resting(g)) return;
        if (g.InGrid)
        {
            if (g.Wait > 0) { g.Wait--; return; }
            if (!ChooseNext(g)) return;
            if (g.Retry > 0) { g.Retry--; return; }
            if (held) return;
            g.Velocity = 0;
            g.InGrid = false;
        }
        else
        {
            if (g.Retry > 0) { g.Retry--; return; }
            if (g.Offset == 0 && !ChooseNext(g)) { Dock(); return; }
        }
        for (long left = NextVelocity(g); left > 0;)
        {
            long take = Math.Min(left, g.SegmentLength - g.Offset);
            g.Offset += take;
            left -= take;
            if (g.Offset < g.SegmentLength) continue;
            g.At = g.Toward;
            g.Offset = 0;
            if (!g.StopsAt(g.At) && ChooseNext(g)) continue;
            Dock();
            return;
        }

        void Dock()
        {
            g.InGrid = true;
            g.Velocity = 0;
            g.Requests.Remove(g.At);
            g.Wait = g.WaitAt(g.At);
        }
    }
}
