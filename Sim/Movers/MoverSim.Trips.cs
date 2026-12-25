namespace Sim;

/// <summary>What an agent on its way with a lift is doing.</summary>
public enum TripStage : byte
{
    /// <summary>Walking to the stop.</summary>
    Walking,
    /// <summary>At the stop; the mover has been called.</summary>
    Waiting,
    /// <summary>The mover is there and the agent is walking onto it.</summary>
    Boarding,
    /// <summary>On it, until it reaches the stop to get off at.</summary>
    Riding,
}

/// <param name="Mover">The mover it uses next or is on.</param>
/// <param name="From">The stop it gets on at; null if it is on already.</param>
/// <param name="To">The stop it gets off at; null for the next one, whichever that is.</param>
public readonly record struct TripInfo(TripStage Stage, Int3 Goal, Mover Mover, string? From, string? To);

// One order that leads through a lift. Simulation.OrderMove asks Order below, which searches
// for the cheapest way by foot and by mover (MoverRoutes). If the way uses a mover, the
// agent is sent to the stop and a trip is noted, which sees it through: call, wait, walk
// on, ride, and at the other end a new OrderMove to the goal, which may use another
// mover. Any other order, Stop and Teleport end a trip.
//
// Not for those who take turns. There an order is priced when it is given and done within the
// turn, which a wait for a lift is not; an agent walks onto a platform by itself and the
// mover is sent by a lever. Entering turn-based mode ends the trips, as it does all orders.
public sealed partial class MoverSim
{
    /// <summary>An agent gives up after waiting this long for a mover, in ticks.</summary>
    public const int MaxTripWait = 7200;
    private const int MaxReplans = 4;
    private const int CarriedOffWait = 300;
    /// <summary>
    /// At a mover that is held up (<see cref="Mover.BlockedBy"/>) an agent looks for a way without it after
    /// this many ticks, and as long as there is none again after twice, four times as many and so on.
    /// </summary>
    private const int HeldUpWait = 300;

    internal struct Trip
    {
        public int Agent, Mover;
        /// <summary>
        /// Indices into the mover's points. To is -1 for "wherever it stops next"; From is then
        /// the stop it is being carried off from, or -1 if it is under way already.
        /// </summary>
        public int From, To;
        public Int3 Goal, Landing;
        public TripStage Stage;
        public int Waited, Replans;
        /// <summary>Tells an agent's trips apart; not saved.</summary>
        public long Number;
    }

    private long _tripNumber;
    /// <summary>Is the agent still on this trip? The game's functions that are asked about doors may have sent it elsewhere.</summary>
    internal long TripNumber(Agent agent) => _trips.TryGetValue(agent.Id, out var t) ? t.Number : -1;
    private bool On(in Trip t) => _trips.TryGetValue(t.Agent, out var now) && now.Number == t.Number;

    private readonly SortedDictionary<int, Trip> _trips = new();
    private readonly List<int> _tripIds = new();
    private MoverRoutes? _routes;

    /// <summary>The search for ways, up to date; null if there is nothing to ride on.</summary>
    private MoverRoutes? Routes()
    {
        // In the middle of a search the game may be asked about a door, and give an order there: that takes a search of its own.
        var routes = _routes is { Busy: true } ? new MoverRoutes(this, _sim) : _routes ??= new MoverRoutes(this, _sim);
        return routes.Refresh(_layout) ? routes : null;
    }

    /// <summary>Goes up when stops or decks change, which the route search keeps a table of.</summary>
    private int _layout;

    /// <summary>For tests: how much the last order that considered movers had to look at.</summary>
    internal int LastSearch => _routes?.Expanded ?? 0;

    /// <summary>The trip an agent is on, or null.</summary>
    public TripInfo? TripOf(Agent agent)
    {
        if (!_trips.TryGetValue(agent.Id, out var t) || Get(t.Mover) is not { } m) return null;
        return new TripInfo(t.Stage, t.Goal, m, t.From < 0 || t.To < 0 ? null : m.Points[t.From].Stop, t.To < 0 ? null : m.Points[t.To].Stop);
    }

    /// <summary>The agent has been told something else.</summary>
    internal void Forget(Agent agent) => _trips.Remove(agent.Id);

    /// <summary>
    /// An order to walk, in real time. Null if movers have nothing to do with it and the order is
    /// to be carried out as usual. If it is refused, a trip the agent is on goes on.
    /// <see cref="Preview"/> tells the same without doing it: what changes here changes there.
    /// </summary>
    internal OrderResult? Order(Agent agent, Int3 goal, int maxExpanded)
    {
        if (_movers.Count == 0) return null;
        if (MoverUnder(agent) is { InGrid: false } under)
        {
            // Nobody walks on a moving mover: it does so at the next stop.
            if (agent.Cell == goal)
            {
                Forget(agent);
                return OrderResult.Ok;
            }
            _trips[agent.Id] = new Trip { Agent = agent.Id, Mover = under.Id, From = -1, To = -1, Goal = goal, Stage = TripStage.Riding, Number = ++_tripNumber };
            return OrderResult.Ok;
        }
        if (Routes() is not { } routes) return null; // no mover to ride on
        // As with every search for a way: the game's terms for doors may have done something with the agent meanwhile.
        var standing = _sim.StandingOf(agent);
        var way = routes.Find(agent, standing.Start, goal, maxExpanded);
        var why = _sim.After(agent, standing, way == null ? Reason.Unreachable : Reason.None);
        if (!why.IsNone) return why;
        // Told the same way again on the point of getting on, it gets on.
        if (_trips.TryGetValue(agent.Id, out var t) && t.Stage == TripStage.Boarding && agent.Path != null && agent.Cell == t.Landing
            && way!.Walk.Count == 1 && !way.OnDeck && (way.Mover?.Id, way.From, way.To) == (t.Mover, t.From, t.To))
        {
            _trips[agent.Id] = t with { Goal = goal, Number = ++_tripNumber };
            return OrderResult.Ok;
        }
        SetOut(agent, goal, way!);
        return OrderResult.Ok;
    }

    private void SetOut(Agent agent, Int3 goal, MoverRoutes.Way way)
    {
        Forget(agent);
        _sim.SendAlong(agent, way.Walk);
        if (way.Mover is not { } m) return;
        var trip = new Trip { Agent = agent.Id, Mover = m.Id, From = way.From, To = way.To, Goal = goal, Landing = way.Walk[^1], Stage = TripStage.Walking, Number = ++_tripNumber };
        if (way.OnDeck && way.Walk.Count == 1 && agent.Path == null)
        {
            trip.Stage = TripStage.Riding;
            GoTo(m, way.To);
        }
        _trips[agent.Id] = trip;
    }

    /// <summary>Carried off in the middle of a walk: on to the goal from wherever the mover stops.</summary>
    private void CarryOnLater(Agent agent, Int3 goal)
    {
        int mover = _deckAt.GetValueOrDefault(agent.Path is { } path ? path[^1] : agent.Cell);
        if (mover == 0 || _trips.ContainsKey(agent.Id)) return;
        _trips[agent.Id] = new Trip { Agent = agent.Id, Mover = mover, From = _movers[mover].At, To = -1, Goal = goal, Stage = TripStage.Riding, Number = ++_tripNumber };
    }

    private void StepTrips(ref List<Exception>? errors)
    {
        if (_trips.Count == 0) return;
        _tripIds.Clear();
        _tripIds.AddRange(_trips.Keys);
        foreach (int id in _tripIds)
        {
            if (!_trips.TryGetValue(id, out var t)) continue;
            if (_sim.MoverAgent(id) is not { } agent || agent.Work != null || _sim.TakesTurnsNow(agent) || _sim.FallingIfAny?.IsFalling(agent) == true) { _trips.Remove(id); continue; }
            bool goesOn;
            try { goesOn = StepTrip(agent, ref t); }
            catch (Exception e)
            {
                World.Note(e, ref errors);
                goesOn = false; // or it would fail again in every step
            }
            if (!On(t)) continue; // over, or it has other orders by now
            if (goesOn) _trips[id] = t;
            else _trips.Remove(id);
        }
    }

    /// <summary>False when the trip is over. (A new order it gave may have begun another: that one is kept.)</summary>
    private bool StepTrip(Agent agent, ref Trip t)
    {
        if (Get(t.Mover) is not { } m) return Replan(agent, ref t);
        switch (t.Stage)
        {
            case TripStage.Walking:
                if (agent.Path != null) return true;
                if (agent.Cell != t.Landing) return Replan(agent, ref t);
                t.Waited = 0;
                if (m.DeckSet.Contains(agent.Cell - m.Origin) && m.InGrid && m.At == t.From)
                {
                    t.Stage = TripStage.Riding;
                    GoTo(m, t.To);
                    return true;
                }
                t.Stage = TripStage.Waiting;
                goto case TripStage.Waiting;

            case TripStage.Waiting:
                if (agent.Path != null || agent.Cell != t.Landing) return Replan(agent, ref t); // pushed aside
                if (!m.Running) return Replan(agent, ref t);
                if (++t.Waited > MaxTripWait) return GiveUp(agent, t, Reason.WaitedTooLong);
                if (!m.InGrid || m.At != t.From)
                {
                    if (AnotherWay(agent, ref t, m)) return true;
                    GoTo(m, t.From);
                    return true;
                }
                var path = PlaceOnDeck(m, agent, out bool full);
                // As at any door: what the game's terms have done with the agent holds, and if it is to get on here all the same, so does the answer.
                if (!agent.Present || agent.Path != null || agent.Work != null || agent.Cell != t.Landing || Get(t.Mover) != m) return true;
                if (!_trips.TryGetValue(agent.Id, out var now) || (now.Goal, now.Mover, now.From, now.To, now.Landing) != (t.Goal, t.Mover, t.From, t.To, t.Landing)) return true;
                bool toldAgain = now.Number != t.Number;
                t.Number = now.Number;
                if (path == null && !full && toldAgain) return GiveUp(agent, t, Reason.Unreachable); // or it would be told so again without end
                if (path == null) return full || t.Waited % HeldUpWait != 0 || Replan(agent, ref t); // it waits for the next, or for the way on to be free
                _sim.SendAlong(agent, path);
                t.Stage = TripStage.Boarding;
                return true;

            case TripStage.Boarding:
                if (agent.Path != null) return true;
                if (m.InGrid && m.At == t.From && m.DeckSet.Contains(agent.Cell - m.Origin))
                {
                    t.Stage = TripStage.Riding;
                    t.Waited = 0;
                    GoTo(m, t.To);
                    return true;
                }
                if (agent.Cell != t.Landing) return Replan(agent, ref t);
                t.Stage = TripStage.Waiting;
                return true;

            default:
                if (agent.Path != null) return true; // still stepping onto it
                if (MoverUnder(agent) != m && !(m.InGrid && m.DeckSet.Contains(agent.Cell - m.Origin))) return Replan(agent, ref t);
                if (!m.InGrid)
                {
                    // However long the ride is: only while it stands between two stops, stopped or held up, does this count. It gives
                    // up its order then, and stays where it is.
                    t.Waited = m.Running && m.Velocity > 0 ? 0 : t.Waited + 1;
                    return t.Waited <= MaxTripWait || GiveUp(agent, t, Reason.WaitedTooLong);
                }
                if (t.To >= 0 && m.At != t.To)
                {
                    if (!m.Running) return Replan(agent, ref t);
                    if (++t.Waited > MaxTripWait) return GiveUp(agent, t, Reason.WaitedTooLong);
                    if (AnotherWay(agent, ref t, m)) return true;
                    GoTo(m, t.To);
                    return true;
                }
                // It has not set out yet. If it does not get away, the agent walks after all.
                if (t.To < 0 && m.At == t.From && ++t.Waited <= CarriedOffWait) return true;
                // Carried off on the way to another place on the deck: that has come along too.
                if (t.To < 0 && t.From >= 0 && m.DeckSet.Contains(t.Goal - m.Points[t.From].Cell)) t.Goal += m.Origin - m.Points[t.From].Cell;
                return Replan(agent, ref t);
        }
    }

    /// <summary>On to the goal from here, as a fresh order. False (the old trip is done with) either way.</summary>
    private bool Replan(Agent agent, ref Trip t)
    {
        if (t.Replans >= MaxReplans) return GiveUp(agent, t, Reason.Unreachable);
        int replans = t.Stage == TripStage.Riding ? 0 : t.Replans + 1;
        // The trip is on while a way is looked for, so that whatever the game's terms for doors do to end it is noticed.
        var again = _sim.MoveAgain(agent, t.Goal);
        if (!again) return On(t) && GiveUp(agent, t, again.Why); // or the game has seen to the agent: that holds, and nothing was given up
        if (!_trips.TryGetValue(agent.Id, out var next)) return true; // nothing left to store; see StepTrips
        t = next with { Replans = replans };
        return true;
    }

    /// <summary>It stands at, or on, a mover that is held up: is there a way without that one? Then it takes it.</summary>
    private bool AnotherWay(Agent agent, ref Trip t, Mover m)
    {
        if (m.BlockedBy == null || t.Replans >= MaxReplans) return false;
        if (t.Waited % HeldUpWait != 0 || !System.Numerics.BitOperations.IsPow2(t.Waited / HeldUpWait)) return false;
        var standing = _sim.StandingOf(agent);
        var way = Routes()?.Find(agent, standing.Start, t.Goal, 20000, without: m);
        if (!On(t)) return true;
        if (way == null || !_sim.After(agent, standing, Reason.None).IsNone) return false;
        int replans = t.Replans + 1;
        _trips.Remove(agent.Id);
        SetOut(agent, t.Goal, way);
        if (_trips.TryGetValue(agent.Id, out var next)) t = next with { Replans = replans };
        return true;
    }

    private bool GiveUp(Agent agent, in Trip t, Reason why)
    {
        _failed.Enqueue((agent.Id, t.Goal, why));
        return false;
    }

    /// <summary>The way onto the deck, to the place farthest in that nobody has taken. Null if it is full, or if there is room but no way to it.</summary>
    private List<Int3>? PlaceOnDeck(Mover m, Agent agent, out bool full)
    {
        var o = m.Origin;
        var free = new List<(int Far, Int3 Cell)>();
        foreach (var k in m.Deck)
        {
            var c = o + k;
            if (!Nav.IsStandable(World, c, wadeBonus: agent.WadeBonus)) continue;
            bool taken = false;
            foreach (var a in _sim.Agents)
                taken |= a != agent && !a.TakenOut && (a.Cell == c || (a.Path is { } p && p[^1] == c));
            if (!taken) free.Add((Math.Abs(c.X - agent.Cell.X) + Math.Abs(c.Z - agent.Cell.Z) + 4 * Math.Abs(c.Y - agent.Cell.Y), c));
        }
        // Farthest first on the agent's own level, so that the entrance stays free. Not onto the roof.
        free.Sort((a, b) =>
        {
            bool la = Math.Abs(a.Cell.Y - agent.Cell.Y) <= 1, lb = Math.Abs(b.Cell.Y - agent.Cell.Y) <= 1;
            if (la != lb) return la ? -1 : 1;
            return a.Far != b.Far ? b.Far.CompareTo(a.Far) : Compare(a.Cell, b.Cell);
        });
        full = !free.Exists(f => Math.Abs(f.Cell.Y - agent.Cell.Y) <= 1);
        for (int i = 0; i < free.Count && i < 8; i++)
            if (Nav.FindPath(World, agent.Cell, free[i].Cell, 400, wadeBonus: agent.WadeBonus, mover: agent) is { } path && path.TrueForAll(c => c == agent.Cell || m.DeckSet.Contains(c - o)))
                return path;
        return null;
    }
}
