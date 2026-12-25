namespace Sim;

/// <summary>
/// How orders that lead through movers go in turn-based mode, all in one place for a game to decide
/// otherwise (<see cref="MoverSim.InTurns"/>). Not saved: a game sets it again before the first step after loading.
/// </summary>
public sealed class MoverTurnRules
{
    /// <summary>
    /// The order outlives the turn and goes on by itself in the agent's next one, until it is done, or replaced or
    /// stopped. Off: it ends with the turn, as every other does (a job with <see cref="Reason.TurnOver"/>).
    /// </summary>
    public bool OrderGoesOn { get; set; } = true;

    /// <summary>
    /// Once there is nothing for the agent to do but wait for the mover, or ride, its turn is over. Off: whoever
    /// plays it ends the turn. (Time passes only while somebody acts and between two rounds, so it is waiting in vain until then.) Without <see cref="OrderGoesOn"/> no turn is ended.
    /// </summary>
    public bool WaitingEndsTurn { get; set; } = true;

    /// <summary>
    /// Action points for one ride, taken when the agent calls the mover from beside its stop (or sends it, standing on it),
    /// in its own turn; if it has not enough left it does so in its next. Null: calling and riding are free. More than
    /// <see cref="Agent.MaxActionPoints"/> means that it cannot. It only answers: to load a file throws.
    /// </summary>
    public Func<Agent, Mover, int>? RidePoints { get; set; }

    /// <summary>
    /// An agent gives up (<see cref="MoverSim.TripFailed"/>, or its job fails, with <see cref="Reason.WaitedTooLong"/>) when it has
    /// only waited in so many of its turns in a row, or stood between two stops, without the mover having moved; or when the mover has
    /// stood at its stop in so many rounds and there was no room on it, with people who neither got on nor want to get off there.
    /// Rounds count here and not time, of which none may pass while everybody waits.
    /// </summary>
    public int RoundsToWait { get => _roundsToWait; set => _roundsToWait = value >= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value)); }
    private int _roundsToWait = 5;
}

// Trips of those who take turns. What an agent does by itself, walking, it does in its own turn and
// pays for as always. Everything that the mover's coming and going decides happens when it happens, whoever's
// turn it is, and is free: getting on when it is there, the ride, and getting off, as far as the first
// free cell beside it. So nobody misses a lift that comes by between two of their turns, and nobody holds one up until the next.
//
// StepOwnTurn does the first, in every step whether time passes or not, and StepTrip the second, tick by tick.
public sealed partial class MoverSim
{
    /// <summary>How orders through movers go in turn-based mode.</summary>
    public MoverTurnRules InTurns { get; } = new();

    /// <summary>So often an agent sets out anew within one turn. A door that is refused, say, would have it try for ever.</summary>
    private const int MostTries = 4;

    /// <summary>What an order in a turn comes to: the first part of the way, with the points there are, and the ride after it (null: it walks all the way).</summary>
    internal readonly record struct TurnTrip(List<Int3> Path, List<int> Costs, MoverRoutes.Way? Ride, Mover? Under, Int3 Goal);

    /// <summary>
    /// For an agent in its turn that cannot walk to any of the goals: how it gets there with movers. Changes nothing. Null if no
    /// mover leads there; <paramref name="why"/> then says so, or that what the game's terms for doors have done to the agent comes first.
    /// </summary>
    internal TurnTrip? RideInTurn(Agent agent, IReadOnlyList<Int3> goals, out Reason why)
    {
        why = Reason.Unreachable;
        if (_movers.Count == 0) return null;
        if (MoverUnder(agent) is { InGrid: false } under)
        {
            why = Reason.None;
            return new TurnTrip(new List<Int3> { agent.Cell }, new List<int> { 0 }, null, under, goals[0]);
        }
        var standing = _sim.StandingOf(agent);
        var way = Routes()?.Find(agent, standing.Start, goals, TurnRoutes.MaxCells);
        why = _sim.After(agent, standing, way?.Mover == null ? Reason.Unreachable : Reason.None);
        if (!why.IsNone || way!.Mover is not { } m) return null;
        if (PointsFor(agent, m) > agent.MaxActionPoints)
        {
            why = Reason.NotEnoughPoints;
            _sim.NeverEnoughPoints = true;
            return null;
        }
        // Somebody else may stand where one gets on: then it goes as near as it can and waits its turn.
        var landing = way.OnDeck ? standing.Start : way.Walk[^1];
        var walk = _sim.WalkInTurn(agent, standing.Start, landing);
        why = _sim.After(agent, standing, walk == null ? Reason.Unreachable : Reason.None);
        if (walk is not { } w || !why.IsNone) return null;
        return new TurnTrip(w.Path, w.Costs, way, null, way.End);
    }

    /// <summary>Would an order that comes to this be refused because it cannot even begin?</summary>
    internal Reason CannotBegin(Agent agent, in TurnTrip trip) =>
        trip.Ride is { } way && !way.OnDeck && trip.Path.Count == 1 && trip.Path[0] != way.Walk[^1] && !_sim.IsOccupied(way.Walk[^1], agent)
            ? Reason.NotEnoughPoints : Reason.None;

    internal void SetOutInTurn(Agent agent, in TurnTrip trip, WorkOrder? job)
    {
        if (trip.Under is { } under)
        {
            GoOnAtNextStop(agent, under, trip.Goal, job);
            return;
        }
        var way = trip.Ride!;
        var next = new Trip
        {
            Agent = agent.Id, Mover = way.Mover!.Id, From = way.From, To = way.To, Goal = trip.Goal, Landing = way.OnDeck ? trip.Path[0] : way.Walk[^1],
            Stage = TripStage.Walking, Number = ++_tripNumber, Job = job,
        };
        // Sent the same way again while it waits, it neither pays nor waits anew.
        if (_trips.TryGetValue(agent.Id, out var old) && (old.Mover, old.From, old.To, old.Landing) == (next.Mover, next.From, next.To, next.Landing))
            (next.Paid, next.DoneRound, next.Tries, next.Replans) = (old.Paid, old.DoneRound, old.Tries, old.Replans);
        if (agent.Cell != next.Landing || trip.Path.Count > 1) next.DoneRound = 0;
        Walk(agent, ref next, (trip.Path, trip.Costs), next.Landing);
        Take(agent, next);
    }

    /// <summary>Sets out on a walk. One that the points cut short is the last of the turn: with what is left it would go on another way than was shown.</summary>
    private void Walk(Agent agent, ref Trip t, (List<Int3> Path, List<int> Costs) walk, Int3 to)
    {
        if (walk.Path.Count > 1 && walk.Path[^1] != to && !_sim.IsOccupied(to, agent)) t.DoneRound = _sim.Round;
        _sim.WalkOnInTurn(agent, walk.Path, walk.Costs);
    }

    /// <summary>Is there a ride on the way that costs more than the agent ever has? Then it does not get there on its turn.</summary>
    internal bool TooDear(Agent agent, MoverRoutes.Way way)
    {
        for (MoverRoutes.Way? w = way; w != null; w = w.Then)
            if (w.Mover is { } m && PointsFor(agent, m) > agent.MaxActionPoints) return true;
        return false;
    }

    private int PointsFor(Agent agent, Mover m) => InTurns.RidePoints is { } ask ? Math.Max(0, World.Ask(ask, agent, m)) : 0;

    /// <summary>The way ahead, for a preview; as <see cref="FirstRide"/>.</summary>
    internal MoveRoute? RouteInTurn(Agent agent, in TurnTrip trip, TurnRoutes routes)
    {
        if (trip.Under is { } under) return RidingOn(agent, under) with { LaterTurn = InTurns.OrderGoesOn };
        var way = trip.Ride!;
        return routes.To(way.OnDeck ? trip.Path[0] : way.Walk[^1]) is { } route
            ? route with { Ride = Ahead(way, way.Mover!, null, null, null), LaterTurn = InTurns.OrderGoesOn } : null;
    }

    /// <summary>The turn is over: does the agent stay on its trip?</summary>
    internal bool OutlivesTurn(Agent agent) => InTurns.OrderGoesOn && _trips.ContainsKey(agent.Id);

    /// <summary>Is the agent on a mover on its way?</summary>
    internal bool IsCarried(Agent agent) => MoverUnder(agent) is { InGrid: false };

    /// <summary>
    /// For the agent whose turn it is: is it on a trip that will still do something in this turn, or end it? Between two parts of
    /// one it stands for a step of the simulation, and <see cref="Simulation.ActionInProgress"/> is false. For a game that
    /// ends turns by itself; ending it early does no harm, the trip goes on in the next.
    /// </summary>
    public bool HasPlansInTurn(Agent agent) => _trips.TryGetValue(agent.Id, out var t) && t.DoneRound != _sim.Round;

    /// <summary>The agent whose turn it is goes on with its trip. In every step, once whatever it does has come to an end.</summary>
    private void StepOwnTurn(ref List<Exception>? errors)
    {
        if (_trips.Count == 0 || _sim.AgentWithTurn is not { } agent || !_trips.TryGetValue(agent.Id, out var t)) return;
        if (agent.Path != null || t.DoneRound == _sim.Round || !StillOn(agent, t)) return;
        See(agent, t, OwnTurn, ref errors);
        // Nothing left to do but to wait. (Not if the walk ended for lack of points: the rest of them is the player's.)
        if (_sim.AgentWithTurn == agent && agent.Path == null && InTurns.OrderGoesOn && InTurns.WaitingEndsTurn
            && _trips.TryGetValue(agent.Id, out var now) && now.DoneRound == _sim.Round && now.Stage is TripStage.Waiting or TripStage.Riding or TripStage.Walking
            && (now.Stage != TripStage.Walking || agent.Cell == now.Landing || _sim.IsOccupied(now.Landing, agent)))
            _sim.EndTurn();
    }

    private bool OwnTurn(Agent agent, ref Trip t)
    {
        if (t.Stage == TripStage.GoingOn) return GoOnInTurn(agent, ref t);
        if (t.Stage == TripStage.Walking)
        {
            if (Get(t.Mover) is not { } m) return LookAgain(agent, ref t);
            if (agent.Cell != t.Landing)
            {
                // What it knows of the place has changed since its last turn: it was not sent there, only through there.
                if (_sim.Shuns(agent, t.Landing) && !_sim.Shuns(agent, agent.Cell)) return LookAgain(agent, ref t);
                if (TriedTooOften(agent, ref t, out bool over)) return !over;
                var standing = _sim.StandingOf(agent);
                var walk = _sim.WalkInTurn(agent, standing.Start, t.Landing);
                if (!On(t)) return true;
                if (!_sim.After(agent, standing, Reason.None).IsNone) return true;
                if (walk is not { } w) return LookAgain(agent, ref t);
                if (w.Path.Count == 1) return WaitOn(agent, ref t);
                t.Idle = 0;
                Walk(agent, ref t, w, t.Landing);
                return true;
            }
            if (!t.Paid)
            {
                int points = PointsFor(agent, m);
                if (!On(t)) return true;
                if (points > agent.MaxActionPoints) return GiveUp(agent, t, Reason.NotEnoughPoints);
                if (points > agent.ActionPoints)
                {
                    t.DoneRound = _sim.Round;
                    return true;
                }
                _sim.SpendActionPoints(agent, points);
                t.Paid = true;
            }
        }
        // It calls the mover, gets on if it is there, off if it has come to its stop; and that is all.
        bool goesOn = StepTrip(agent, ref t);
        if (goesOn && On(t) && agent.Path == null && t.Stage is not (TripStage.GoingOn or TripStage.Walking)) return WaitOn(agent, ref t);
        return goesOn;
    }

    /// <summary>There is nothing more it could do in this turn. False if there has not been for too long.</summary>
    private bool WaitOn(Agent agent, ref Trip t)
    {
        t.DoneRound = _sim.Round;
        return (++t.Idle <= InTurns.RoundsToWait && t.Full < InTurns.RoundsToWait) || GiveUp(agent, t, Reason.WaitedTooLong);
    }

    /// <summary>
    /// The mover stands at the agent's stop and is full. That counts once a round, however often it looks, and only if all who are on it are
    /// there to stay: while one of them is getting on or off or rides to somewhere, there will be room yet.
    /// </summary>
    private void NoteFull(ref Trip t, Mover m)
    {
        if (t.FullRound == _sim.Round) return;
        foreach (var a in _sim.Agents)
            if (a.Id != t.Agent && a.InTheWay && m.DeckSet.Contains(a.Cell - m.Origin) && WillGo(a)) return;
        t.FullRound = _sim.Round;
        t.Full++;
    }

    /// <summary>Has somebody on a deck something to do that will be over? Not if they wait there for another mover that is full itself: two might wait for each other.</summary>
    private bool WillGo(Agent a)
    {
        if (a.Path != null) return true;
        if (!_trips.TryGetValue(a.Id, out var t)) return false; // (a job is done in its own turn, in which no round goes by)
        return t.Stage != TripStage.Waiting || Get(t.Mover) is not { InGrid: true } other || other.At != t.From;
    }

    /// <summary>Somebody is not on the mover any more: it does what it is for, and those who wait for it count from the start.</summary>
    private void NoteRoom(Mover m)
    {
        if (_trips.Count == 0) return;
        List<int>? waiting = null;
        foreach (var t in _trips.Values)
            if (t.Mover == m.Id && t.Full > 0) (waiting ??= new()).Add(t.Agent);
        if (waiting == null) return;
        foreach (int id in waiting) _trips[id] = _trips[id] with { Full = 0 };
    }

    /// <summary>Not waiting for a mover nor on one: on to the goal, all of it on foot if that is possible.</summary>
    private bool GoOnInTurn(Agent agent, ref Trip t)
    {
        if (TriedTooOften(agent, ref t, out bool over)) return !over;
        var job = t.Job;
        var why = _sim.GoOnInTurn(agent, t.Goal, job, out var walk, out var to, out var trip);
        if (!On(t)) return true; // the game's terms have seen to the agent
        if (!why.IsNone) return GiveUp(agent, t, why);
        if (trip is { } ride)
        {
            var (tries, replans, paid) = (t.Tries, t.Replans, t.Paid && ride.Ride?.Mover?.Id == t.Mover);
            SetOutInTurn(agent, ride, job);
            t = _trips[agent.Id];
            (t.Tries, t.Replans, t.Paid) = (tries, replans, paid);
            return true;
        }
        if (walk is not { } w) return false; // it is there: the trip is over, and its job can begin
        if (w.Path.Count == 1) t.DoneRound = _sim.Round; // not enough points for a step, or for the work
        else Walk(agent, ref t, w, to);
        return true;
    }

    private bool TriedTooOften(Agent agent, ref Trip t, out bool over)
    {
        over = false;
        if (++t.Tries <= MostTries) return false;
        t.Tries = 0;
        t.DoneRound = _sim.Round;
        if (++t.Replans <= MaxReplans) return true;
        t.Replans = MaxReplans;
        over = !GiveUp(agent, t, Reason.Unreachable);
        return true;
    }

    /// <summary>Its mover is gone or stopped, or the agent has been pushed aside: it looks for the way anew when it is its turn.</summary>
    private bool LookAgain(Agent agent, ref Trip t)
    {
        if (t.Replans >= MaxReplans) return GiveUp(agent, t, Reason.Unreachable);
        t.Replans++;
        t.Stage = TripStage.GoingOn;
        (t.Waited, t.Again, t.DoneRound, t.Idle, t.Full) = (0, 0, 0, 0, 0);
        return true;
    }

    /// <summary>The mover has come to a stop: on with it, or off it as far as the first free cell on the way on.</summary>
    private bool GetOff(Agent agent, ref Trip t, Mover m)
    {
        if (t.Again > 0 && --t.Again > 0) return true;
        var standing = _sim.StandingOf(agent);
        var goals = t.Job is { } job ? _sim.SpotsOf(agent, job) : new List<Int3> { t.Goal };
        if (!On(t)) return true;
        if (goals.Count == 0) return GiveUp(agent, t, Reason.OutOfReach);
        var way = Routes()?.Find(agent, standing.Start, goals, TurnRoutes.MaxCells);
        if (!On(t)) return true;
        var why = _sim.After(agent, standing, way == null ? Reason.Unreachable : Reason.None);
        if (!why.IsNone) return GiveUp(agent, t, why);
        (t.Goal, t.Waited, t.Replans, t.Tries) = (way!.End, 0, 0, 0);
        if (way.OnDeck && way.Mover == m)
        {
            // (To the next stop it was carried off to, whichever; now it knows which it wants.)
            (t.From, t.To, t.Landing) = (way.From, way.To, agent.Cell);
            GoTo(m, t.To);
            return true;
        }
        int off = way.Walk.FindIndex(c => !m.DeckSet.Contains(c - m.Origin));
        while (off >= 0 && off < way.Walk.Count && _sim.IsOccupied(way.Walk[off], agent)) off++;
        if (off == way.Walk.Count)
        {
            t.Again = AskAgain; // everything is taken; it stays on until there is room
            return true;
        }
        t.Stage = TripStage.GoingOn;
        (t.DoneRound, t.Paid) = (0, false);
        if (off < 0) return true; // it is going to a place on the deck
        _sim.SendFree(agent, way.Walk.GetRange(0, off + 1));
        return t.Job != null || way.Mover != null || off < way.Walk.Count - 1;
    }
}
