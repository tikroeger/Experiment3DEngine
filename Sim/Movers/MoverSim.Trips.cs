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
    /// <summary>In turn-based mode only: off the mover, or without the one it was going for. In its own turn it goes on towards the goal.</summary>
    GoingOn,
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
// An order to work or to use something goes the same way (Simulation.OrderWork asks WayToWork). The
// job stays with the agent all the while (Agent.Job; WorkOrder.Away tells that it is not at it yet),
// and at the other end the best place to do it from is looked for anew. The two live and end
// together: a trip whose job is taken away is over, and a trip that comes to nothing fails its job.
//
// Those who take turns make the same trips by rules of their own: see MoverSim.Turns.cs.
// Entering turn-based mode ends the trips, as it does all orders; leaving it, they go on.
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
    /// <summary>Where there is room on the deck but no way to it, it is tried again after this many ticks: each time the game's terms for a shut door are asked, once for each place on the deck.</summary>
    private const int AskAgain = 10;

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
        /// <summary>Ticks until it next looks for a way onto the deck; see <see cref="AskAgain"/>.</summary>
        public int Again;
        /// <summary>What it is on its way to do there; null if it only wants to get there.</summary>
        public WorkOrder? Job;
        /// <summary>Just read from a file: <see cref="Job"/> is the one the agent has, but is not known yet; see <see cref="Link"/>.</summary>
        public bool ForWork;
        /// <summary>In turns: the round in whose turn there was nothing more to do; the ride is paid for; how often it has set out since.</summary>
        public int DoneRound;
        public bool Paid;
        public int Tries;
        /// <summary>In turns: for how many of its turns in a row it has only waited, and the mover not moved since.</summary>
        public int Idle;
        /// <summary>In turns: in how many rounds the mover has stood here full while it waited, since somebody last got off it, and the last of them. See <see cref="NoteFull"/>.</summary>
        public int Full, FullRound;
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

    /// <summary>Where an agent on a trip wants to get to in the end, also when its mover is gone.</summary>
    internal Int3? GoalOf(Agent agent) => _trips.TryGetValue(agent.Id, out var t) ? t.Goal : null;

    /// <summary>The agent has been told something else.</summary>
    internal void Forget(Agent agent)
    {
        if (_trips.Count > 0 && _trips.Remove(agent.Id, out var t) && t.Job is { } job) job.Away = false;
    }

    /// <summary>The job is taken from the agent: a trip for it is over, one it has begun since is not.</summary>
    internal void Forget(Agent agent, WorkOrder job)
    {
        if (_trips.TryGetValue(agent.Id, out var t) && t.Job == job) Forget(agent);
    }

    private void Take(Agent agent, in Trip trip)
    {
        Forget(agent);
        _trips[agent.Id] = trip;
        if (trip.Job is { } job) job.Away = true;
    }

    /// <summary>Just read from a file: where those on foot were sent to in their turn (<see cref="Agent.SentTo"/>), for <see cref="Link"/>. Of no use after the load.</summary>
    private readonly List<(int Agent, Int3 To)> _sent = new();

    /// <summary>
    /// After loading, agents and trips come in one order or the other: which job a trip is for is
    /// seen when both are there.
    /// </summary>
    internal void Link()
    {
        foreach (var a in _sim.Agents) if (a.Work is { } work) work.Away = false;
        foreach (int id in _trips.Keys.ToArray())
        {
            var t = _trips[id];
            if (!t.ForWork && t.Job == null) continue;
            t.Job = _sim.AgentById(id)?.Work;
            t.ForWork = t.Job == null; // else it is as good as one that was never in a file, whatever becomes of it
            if (t.Job is { } job) job.Away = true;
            _trips[id] = t;
        }
        foreach (var (id, to) in _sent)
            if (_sim.AgentById(id) is { Path: not null } walker) walker.SentTo = to; // (called once more when the agents are there: Walk forgets it)
        for (int n = _failed.Count; n > 0; n--)
        {
            var f = _failed.Dequeue();
            if (f.ForWork)
            {
                f.Job = _sim.AgentById(f.Agent)?.Work;
                if (f.Job is { } job) job.Away = true;
            }
            _failed.Enqueue(f);
        }
    }

    /// <summary>
    /// An order to walk, in real time. Null if movers have nothing to do with it and the order is
    /// to be carried out as usual. If it is refused, a trip the agent is on goes on.
    /// <see cref="Preview"/> tells the same without doing it: what changes here changes there.
    /// </summary>
    internal OrderResult? Order(Agent agent, Int3 goal, int maxExpanded)
    {
        if (_movers.Count == 0 || agent.OffTheGround) return null;
        if (MoverUnder(agent) is { InGrid: false } under)
        {
            // Nobody walks on a moving mover: it does so at the next stop.
            if (agent.Cell == goal)
            {
                Forget(agent);
                return OrderResult.Ok;
            }
            GoOnAtNextStop(agent, under, goal, null);
            return OrderResult.Ok;
        }
        if (Routes() is not { } routes) return null; // no mover to ride on
        // As with every search for a way: the game's terms for doors may have done something with the agent meanwhile.
        var standing = _sim.StandingOf(agent);
        var way = routes.Find(agent, standing.Start, goal, maxExpanded);
        var why = _sim.After(agent, standing, way == null ? Reason.Unreachable : Reason.None);
        if (!why.IsNone) return why;
        SetOut(agent, goal, way!, null);
        return OrderResult.Ok;
    }

    /// <summary>A way to where a job can be done, or the mover the agent is riding on: then it will look for one at the next stop.</summary>
    internal readonly record struct ToWork(MoverRoutes.Way? Way, Mover? Under, Int3 Goal);

    /// <summary>
    /// The cheapest way to one of the places a job can be done from. Null if movers have nothing to do with it; with neither
    /// a way nor a mover if there is none. (The game's terms for doors may have done something with the agent meanwhile.)
    /// </summary>
    internal ToWork? WayToWork(Agent agent, Int3 start, List<Int3> spots, Mover? without = null)
    {
        if (_movers.Count == 0) return null;
        if (MoverUnder(agent) is { InGrid: false } under)
        {
            // Which of them it will be is seen at the stop. Until then it is said to go to the nearest.
            Int3 nearest = spots[0];
            foreach (var spot in spots)
                if (Nav.IsStandable(World, spot) && (Far(spot) < Far(nearest) || !Nav.IsStandable(World, nearest))) nearest = spot;
            return new ToWork(null, under, nearest);
        }
        if (Routes() is not { } routes) return null;
        var way = routes.Find(agent, start, spots, 20000, without);
        return new ToWork(way, null, way?.End ?? start);

        long Far(Int3 c) => Math.Abs((long)c.X - agent.Cell.X) + Math.Abs((long)c.Y - agent.Cell.Y) + Math.Abs((long)c.Z - agent.Cell.Z);
    }

    /// <summary>The way an order would take from a cell to the best of some others, on foot and with movers. False if there is nothing to ride on, and so nothing has been searched.</summary>
    internal bool FindWay(Agent agent, Int3 start, HashSet<Int3> goals, out MoverRoutes.Way? way, out Learned learned)
    {
        (way, learned) = (null, default);
        if (_movers.Count == 0 || Routes() is not { } routes) return false;
        way = routes.Find(agent, start, goals, TurnRoutes.MaxCells, out learned);
        return true;
    }

    /// <summary>Sends the agent on its way to a job it has been given.</summary>
    internal void SetOut(Agent agent, in ToWork to, WorkOrder job)
    {
        if (to.Under is { } under) GoOnAtNextStop(agent, under, to.Goal, job);
        else SetOut(agent, to.Goal, to.Way!, job);
    }

    private void GoOnAtNextStop(Agent agent, Mover under, Int3 goal, WorkOrder? job) =>
        Take(agent, new Trip { Agent = agent.Id, Mover = under.Id, From = -1, To = -1, Goal = goal, Stage = TripStage.Riding, Number = ++_tripNumber, Job = job });

    private void SetOut(Agent agent, Int3 goal, MoverRoutes.Way way, WorkOrder? job)
    {
        // Told the same way again on the point of getting on, it gets on.
        if (_trips.TryGetValue(agent.Id, out var on) && on.Stage == TripStage.Boarding && agent.Path != null && agent.Cell == on.Landing
            && way.Walk.Count == 1 && !way.OnDeck && (way.Mover?.Id, way.From, way.To) == (on.Mover, on.From, on.To))
        {
            Take(agent, on with { Goal = goal, Number = ++_tripNumber, Job = job });
            return;
        }
        Forget(agent);
        _sim.SendAlong(agent, way.Walk);
        if (way.Mover is not { } m) return;
        var trip = new Trip { Agent = agent.Id, Mover = m.Id, From = way.From, To = way.To, Goal = goal, Landing = way.Walk[^1], Stage = TripStage.Walking, Number = ++_tripNumber, Job = job };
        if (way.OnDeck && way.Walk.Count == 1 && agent.Path == null)
        {
            trip.Stage = TripStage.Riding;
            GoTo(m, way.To);
        }
        Take(agent, trip);
    }

    /// <summary>
    /// Somebody on the way on foot to where they were sent finds it cut off, and there is no other to walk: the deck that was part of it has
    /// left, say. As when they were sent, a mover will do. If none leads there either they stand where they are, and a job of theirs
    /// ends as out of reach.
    /// </summary>
    internal void RideInstead(Agent agent, Int3 goal)
    {
        if (_trips.ContainsKey(agent.Id) || Routes() == null) return; // a trip looks for another way itself
        var job = agent.Work;
        if (!_sim.TakesTurnsNow(agent))
        {
            if (job != null) _sim.WorkAgain(agent, job);
            else Order(agent, goal, 20000);
            return;
        }
        var why = _sim.GoOnInTurn(agent, goal, job, out _, out _, out var trip);
        if (!why.IsNone || trip is not { } ride || agent.Work != job || _trips.ContainsKey(agent.Id)) return;
        if (job != null) job.Short = false;
        SetOutInTurn(agent, ride, job);
    }

    /// <summary>Carried off in the middle of a walk: on to the goal from wherever the mover stops.</summary>
    private void CarryOnLater(Agent agent, Int3 goal)
    {
        int mover = _deckAt.GetValueOrDefault(agent.Path is { } path ? path[^1] : agent.Cell);
        if (mover == 0 || _trips.ContainsKey(agent.Id)) return;
        Take(agent, new Trip { Agent = agent.Id, Mover = mover, From = _movers[mover].At, To = -1, Goal = goal, Stage = TripStage.Riding, Number = ++_tripNumber, Job = agent.Work });
    }

    private void StepTrips(ref List<Exception>? errors)
    {
        if (_trips.Count == 0) return;
        _tripIds.Clear();
        _tripIds.AddRange(_trips.Keys);
        foreach (int id in _tripIds)
        {
            if (!_trips.TryGetValue(id, out var t)) continue;
            if (_sim.MoverAgent(id) is not { } agent) { _trips.Remove(id); continue; }
            if (t.Idle > 0 && Get(t.Mover) is { Running: true } m && (m.Velocity > 0 || (m.InGrid && m.Wait > 0)))
            {
                t.Idle = 0; // it is on its way, or will be
                _trips[id] = t;
            }
            if (!StillOn(agent, t) || (t.Stage is TripStage.Walking or TripStage.GoingOn && _sim.TakesTurnsNow(agent))) continue;
            See(agent, t, StepTrip, ref errors);
        }
    }

    /// <summary>False, and the trip is forgotten, if its job is not the agent's any more or it falls.</summary>
    private bool StillOn(Agent agent, in Trip t)
    {
        if (agent.Work == t.Job && !(t.ForWork && t.Job == null) && _sim.FallingIfAny?.IsFalling(agent) != true) return true;
        Forget(agent);
        return false;
    }

    private delegate bool Part(Agent agent, ref Trip t);

    /// <summary>Does a part of a trip and keeps what has come of it. If the game's functions fail in it, the trip is over.</summary>
    private void See(Agent agent, Trip t, Part part, ref List<Exception>? errors)
    {
        bool goesOn;
        try { goesOn = part(agent, ref t); }
        catch (Exception e)
        {
            World.Note(e, ref errors);
            goesOn = false; // or it would fail again in every step
            if (t.Job is { } job && agent.Work == job && On(t)) GiveUp(agent, t, Reason.Cancelled);
        }
        if (!On(t)) return; // over, or it has other orders by now
        if (goesOn) _trips[agent.Id] = t;
        else if (_failed.Any(f => f.Job != null && f.Job == t.Job)) _trips.Remove(agent.Id); // its job is told of first
        else Forget(agent);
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
                if (t.Waited % HeldUpWait == 0 && !Serves(m, agent, t.From, t.To)) return Replan(agent, ref t);
                if (!m.InGrid || m.At != t.From)
                {
                    t.Again = 0;
                    if (AnotherWay(agent, ref t, m)) return true;
                    GoTo(m, t.From);
                    return true;
                }
                if (t.Again > 0 && --t.Again > 0 && t.Waited % HeldUpWait != 0) return true;
                bool toWork = t.Job != null;
                var path = PlaceOnDeck(m, agent, agent.Cell, m.Points[t.To].Cell, t.Goal, out bool full, out bool shunned);
                // As at any door: what the game's terms have done with the agent holds, and if it is to get on here all the same, so does the answer.
                if (!agent.Present || agent.Path != null || (agent.Work is { Away: true }) != toWork || (agent.Work != null && !toWork) || agent.Cell != t.Landing || Get(t.Mover) != m) return true;
                if (!_trips.TryGetValue(agent.Id, out var now) || (now.Goal, now.Mover, now.From, now.To, now.Landing) != (t.Goal, t.Mover, t.From, t.To, t.Landing)) return true;
                bool toldAgain = now.Number != t.Number;
                (t.Number, t.Job) = (now.Number, now.Job);
                if (path == null && !full && toldAgain) return GiveUp(agent, t, Reason.Unreachable); // or it would be told so again without end
                if (path == null)
                {
                    // It waits for the next, or for the way on to be free.
                    if (!full) t.Again = AskAgain;
                    if (_sim.TakesTurnsNow(agent))
                    {
                        if (full) NoteFull(ref t, m);
                        else if (shunned) return Replan(agent, ref t); // rounds may go by without end before the ticks have
                    }
                    return full || t.Waited % HeldUpWait != 0 || Replan(agent, ref t);
                }
                if (_sim.TakesTurnsNow(agent)) _sim.SendFree(agent, path);
                else _sim.SendAlong(agent, path);
                (t.Stage, t.Full) = (TripStage.Boarding, 0);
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

            case TripStage.Riding:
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
                    if (t.Waited % HeldUpWait == 0 && !Serves(m, agent, m.At, t.To)) return Replan(agent, ref t);
                    if (AnotherWay(agent, ref t, m)) return true;
                    GoTo(m, t.To);
                    return true;
                }
                // It has not set out yet. If it does not get away, the agent walks after all.
                if (t.To < 0 && m.At == t.From && ++t.Waited <= CarriedOffWait) return true;
                // Carried off on the way to another place on the deck: that has come along too.
                if (t.Job == null && t.To < 0 && t.From >= 0 && m.DeckSet.Contains(t.Goal - m.Points[t.From].Cell)) t.Goal += m.Origin - m.Points[t.From].Cell;
                return _sim.TakesTurnsNow(agent) ? GetOff(agent, ref t, m) : Replan(agent, ref t);

            default: // it was going on by itself in turns, and turn-based mode is over
                return agent.Path != null || Replan(agent, ref t);
        }
    }

    /// <summary>On to the goal from here, as a fresh order. False (the old trip is done with) either way.</summary>
    private bool Replan(Agent agent, ref Trip t)
    {
        if (_sim.TakesTurnsNow(agent)) return LookAgain(agent, ref t);
        if (t.Replans >= MaxReplans) return GiveUp(agent, t, Reason.Unreachable);
        int replans = t.Stage == TripStage.Riding ? 0 : t.Replans + 1;
        // The trip is on while a way is looked for, so that whatever the game's terms for doors do to end it is noticed.
        var why = t.Job is { } job ? _sim.WorkAgain(agent, job) : _sim.MoveAgain(agent, t.Goal).Why;
        if (!why.IsNone) return On(t) && GiveUp(agent, t, why); // or the game has seen to the agent: that holds, and nothing was given up
        if (!_trips.TryGetValue(agent.Id, out var next)) return true; // nothing left to store; see StepTrips
        t = next with { Replans = replans };
        return true;
    }

    /// <summary>It stands at, or on, a mover that is held up: is there a way without that one? Then it takes it.</summary>
    private bool AnotherWay(Agent agent, ref Trip t, Mover m)
    {
        if (m.BlockedBy == null && m.Hoist?.OtherOf(m)?.BlockedBy == null || t.Replans >= MaxReplans) return false;
        if (t.Waited % HeldUpWait != 0 || !System.Numerics.BitOperations.IsPow2(t.Waited / HeldUpWait)) return false;
        var standing = _sim.StandingOf(agent);
        var spots = t.Job is { } job ? _sim.SpotsOf(agent, job) : null;
        if (!On(t)) return true;
        var way = spots is { Count: 0 } ? null : Routes()?.Find(agent, standing.Start, spots ?? new List<Int3> { t.Goal }, 20000, without: m);
        if (!On(t)) return true;
        if (way == null || !_sim.After(agent, standing, Reason.None).IsNone) return false;
        if (_sim.TakesTurnsNow(agent))
        {
            // It goes there when it is its turn.
            if (way.Mover is not { } other || way.OnDeck) return LookAgain(agent, ref t);
            (t.Mover, t.From, t.To, t.Landing, t.Goal, t.Stage) = (other.Id, way.From, way.To, way.Walk[^1], way.End, TripStage.Walking);
            (t.Waited, t.Again, t.DoneRound, t.Idle, t.Full, t.Paid, t.Replans) = (0, 0, 0, 0, 0, false, t.Replans + 1);
            return true;
        }
        int replans = t.Replans + 1;
        var forWhat = t.Job;
        Forget(agent);
        SetOut(agent, way.End, way, forWhat);
        if (_trips.TryGetValue(agent.Id, out var next)) t = next with { Replans = replans };
        return true;
    }

    /// <summary>The trip is over. What it was for stays with the agent, <see cref="WorkOrder.Away"/>, until that is told.</summary>
    private bool GiveUp(Agent agent, in Trip t, Reason why)
    {
        _failed.Enqueue(new GivenUp { Agent = agent.Id, Goal = t.Goal, Why = why, Job = t.Job, ForWork = t.Job != null });
        return false;
    }

    /// <summary>Something has happened to the agent that ends its trip. Told with <see cref="TripFailed"/>, unless it was for a job: the end of that is told by whoever takes it.</summary>
    internal void EndTrip(Agent agent, Reason why)
    {
        if (_trips.TryGetValue(agent.Id, out var t) && t.Job == null && !t.ForWork) GiveUp(agent, t, why);
        Forget(agent);
    }

    /// <summary>A trip that came to nothing, to be told: with <see cref="TripFailed"/>, or by the end of the job it was for.</summary>
    private struct GivenUp
    {
        public int Agent;
        public Int3 Goal;
        public Reason Why;
        public WorkOrder? Job;
        public bool ForWork;
    }

    /// <summary>
    /// The way onto the deck, to the place farthest in that nobody has taken, and none the agent knows to be dangerous if there is another. Null
    /// if it is full, or if there is room but no way to it, or only where the agent never goes (<paramref name="shunsAll"/>).
    /// </summary>
    /// <param name="from">The cell beside the deck it gets on from.</param>
    /// <param name="arrives">Where the mover will be when it gets off.</param>
    private List<Int3>? PlaceOnDeck(Mover m, Agent agent, Int3 from, Int3 arrives, Int3 goal, out bool full, out bool shunsAll)
    {
        var o = m.Origin;
        var free = new List<(float Danger, int Far, Int3 Cell)>();
        bool shunned = false, occupied = false;
        foreach (var k in m.Deck)
        {
            var c = o + k;
            if (!Nav.IsStandable(World, c, wadeBonus: agent.WadeBonus)) continue;
            bool taken = false;
            foreach (var a in _sim.Agents)
                taken |= a != agent && a.InTheWay && (a.Cell == c || (a.Path is { } p && p[^1] == c));
            float danger = 0;
            if (World.WayCost is { } ways && !Suits(ways, agent, from, c, arrives + k, goal, ref danger)) shunned = true;
            else if (taken) occupied = true;
            else free.Add((danger, Math.Abs(c.X - from.X) + Math.Abs(c.Z - from.Z) + 4 * Math.Abs(c.Y - from.Y), c));
        }
        shunsAll = shunned && !occupied && free.Count == 0;
        // Farthest first on the agent's own level, so that the entrance stays free. Not onto the roof.
        free.Sort((a, b) =>
        {
            bool la = Math.Abs(a.Cell.Y - from.Y) <= 1, lb = Math.Abs(b.Cell.Y - from.Y) <= 1;
            if (la != lb) return la ? -1 : 1;
            if (a.Danger != b.Danger) return a.Danger.CompareTo(b.Danger);
            return a.Far != b.Far ? b.Far.CompareTo(a.Far) : Compare(a.Cell, b.Cell);
        });
        full = (occupied || !shunned) && !free.Exists(f => Math.Abs(f.Cell.Y - from.Y) <= 1);
        Dictionary<Int3, (double Seconds, Int3? Before)>? across = null;
        for (int i = 0; i < free.Count && i < 8; i++)
        {
            if (Nav.FindPath(World, from, free[i].Cell, 400, wadeBonus: agent.WadeBonus, mover: agent) is { } path
                && path.TrueForAll(c => c == from || m.DeckSet.Contains(c - o))) return path;
            // Where cells count differently, a way round the outside may be no shorter than the one across the deck, or a dear cell have the
            // search look everywhere else first until it gives up. Then the way across is taken all the same, as the preview says.
            if (World.WayCost == null) continue;
            across ??= WayOnDeck(m, o, from, agent, gettingOn: true);
            if (!across.ContainsKey(free[i].Cell - o)) continue;
            var over = new List<Int3>();
            for (Int3? k = free[i].Cell - o; k is { } c; k = across[c].Before) over.Add(o + c);
            over.Add(from);
            over.Reverse();
            bool open = true;
            for (int j = 1; j < over.Count && open; j++) open = Nav.CanGo(World, over[j - 1], over[j], agent.WadeBonus, agent);
            if (open) return over;
        }
        return null;
    }

    /// <summary>May an agent take a place on a deck, for what is dangerous there and where the place will be when it gets off? The route (<see cref="MoverRoutes"/>) asks the same of the cells it steps over.</summary>
    private static bool Suits(Func<Agent, Int3, float> ways, Agent agent, Int3 landing, Int3 here, Int3 there, Int3 goal, ref float danger) =>
        Ways.Enters(ways, agent, landing, here, isGoal: false, ref danger) && (there == here || Ways.Enters(ways, agent, landing, there, there == goal, ref danger));
}
