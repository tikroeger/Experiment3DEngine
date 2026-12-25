namespace Sim;

/// <summary>How time passes in a <see cref="Simulation"/>.</summary>
public enum TimeMode
{
    /// <summary>Everybody acts at once and the world runs continuously.</summary>
    RealTime,
    /// <summary>Agents act one at a time, paying for what they do with action points.</summary>
    TurnBased,
}

/// <summary>What agents that take no turns (<see cref="Agent.TakesTurns"/>) do while the others act one at a time.</summary>
public enum BystanderRule : byte
{
    /// <summary>They finish the step they are on and stand still; they take no orders.</summary>
    StandStill,
    /// <summary>They live on as in real time, orders included and without action points, but only while time passes: that is, while somebody whose turn it is acts.</summary>
    CarryOn,
}

// Turn-based mode. The rules, in short:
//
// - A round gives every agent that takes turns (Agent.TakesTurns) one turn, in order of
//   Initiative (highest first), then of creation.
//   Agents spawned during a round join from the next one. One that leaves, or is taken out,
//   drops out of the round there and then; if it was its turn, the turn passes on.
//   JoinTurns and LeaveTurns do the same for agents that stay.
// - Those that take no turns stand still, or carry on while time passes, as Bystanders says.
// - At the start of a round every agent's ActionPoints are refilled to MaxActionPoints.
// - Only the agent whose turn it is accepts orders. A step costs Nav.StepPoints (2 orthogonal,
//   3 diagonal, times the wading cost of the cell entered); a scoop costs ShovelActionPoints.
// - An order is priced when it is given. A move, or the way to a job, that costs too much is
//   cut down to the part that can be paid for, and never ends on a cell another agent holds (walking through one is fine).
//   Points are taken off step by step as the agent sets out for each cell.
// - An order whose way leads through a lift goes on over the turns: see Movers/MoverSim.Turns.cs.
// - Step() still runs every frame, so motion plays out as in real time. Snow, sand, water and
//   weather advance only on ticks during which somebody is moving or shovelling, plus
//   RoundSettleSteps material steps between rounds. Idle ticks change nothing at all, so the
//   outcome depends on the orders given and not on how long the player thought about them.
public sealed partial class Simulation
{
    private readonly List<Agent> _order = new();
    private int _turnIndex;

    // Event handlers may call back in. Each stay in turn-based mode gets a session number so a
    // method can tell, after raising an event, that the mode was left (or left and re-entered)
    // under it. EndTurn() from inside a handler is queued and carried out once the method that
    // raised the event is done, so handlers that pass at once cannot recurse.
    private int _session;
    /// <summary>
    /// The world is settling between two rounds: the steps of that still to do, plus one for
    /// the start of the next round; 0 at any other time.
    /// </summary>
    private int _settleLeft;
    private bool _dispatching;
    private int _queuedEndTurns;
    private Agent? _ending;
    /// <summary>EndTurnNow has yet to tell that _ending's turn is over.</summary>
    private bool _endingUntold;
    // TurnStarted has been raised for the turn _turnIndex points at.
    private bool _turnOpen;
    // Whoever's turn it was has left it: the turn is nobody's until it is passed on, and
    // _turnIndex already points at the next in line.
    private bool _vacant;

    public TimeMode Mode { get; private set; } = TimeMode.RealTime;

    /// <summary>Counts rounds since turn-based mode was entered, starting at 1; 0 in real time.</summary>
    public int Round { get; private set; }

    /// <summary>The agents of this round in the order they act.</summary>
    public IReadOnlyList<Agent> TurnOrder => _order;

    /// <summary>The agent whose turn it is, or null in real time (and for the moment between an agent leaving in its own turn and the next turn).</summary>
    public Agent? ActiveAgent => Mode == TimeMode.TurnBased && !_vacant && _turnIndex < _order.Count ? _order[_turnIndex] : null;

    /// <summary>Action points one scoop of a shovel costs in turn-based mode.</summary>
    public int ShovelActionPoints { get; set; } = 4;

    /// <summary>Material steps (a tenth of a second each, weather included) the world runs between two rounds.</summary>
    public int RoundSettleSteps
    {
        get => _roundSettleSteps;
        set
        {
            if (value > MaxRoundSettleSteps) throw new ArgumentOutOfRangeException(nameof(value), $"At most {MaxRoundSettleSteps}: they are all done at once");
            _roundSettleSteps = value;
        }
    }
    private int _roundSettleSteps = 10;

    /// <summary>The most <see cref="RoundSettleSteps"/> can be: a minute of the world's time.</summary>
    public const int MaxRoundSettleSteps = 600;

    /// <summary>Ticks of turn-based mode during which somebody was acting; the clock the material simulation runs on there.</summary>
    public long ActionTicks { get; private set; }

    /// <summary>Is anybody moving or shovelling right now, or falling, or something still in the air? (Not one who only waits for a lift or rides on one.) In turn-based mode the world only advances while this is true.</summary>
    public bool ActionInProgress
    {
        get
        {
            foreach (var a in _agents)
                if (!a.TakenOut && !IsFreeBystander(a) && (a.Path != null || a.Work is { Away: false })) return true;
            return _flights is { Active: true } || _falling is { Active: true };
        }
    }

    /// <summary>Raised after the mode has changed, with the new mode.</summary>
    public event Action<TimeMode>? ModeChanged;
    /// <summary>Raised when a round begins, after action points were refilled, with the round number.</summary>
    public event Action<int>? RoundStarted;
    /// <summary>Raised when an agent's turn begins.</summary>
    public event Action<Agent>? TurnStarted;
    /// <summary>Raised when an agent's turn is over, also when leaving turn-based mode ends it.</summary>
    public event Action<Agent>? TurnEnded;

    private BystanderRule _bystanders;

    /// <summary>What agents without turns do in turn-based mode. Saved with the turn state.</summary>
    public BystanderRule Bystanders
    {
        get => _bystanders;
        set
        {
            if (value > BystanderRule.CarryOn) throw new ArgumentOutOfRangeException(nameof(value));
            if (value == _bystanders) return;
            var free = _agents.FindAll(IsFreeBystander);
            _bystanders = value;
            var dropped = free.ConvertAll(agent => (agent, Halt(agent)));
            TellFailed(dropped, Reason.Cancelled);
        }
    }

    /// <summary>For several agents that lost their jobs together, for one reason.</summary>
    private void TellFailed(List<(Agent Agent, WorkOrder? Job)> dropped, Reason why)
    {
        var taken = new List<(Agent, WorkOrder, Reason)>();
        foreach (var (agent, job) in dropped)
            if (job != null) taken.Add((agent, job, why));
        TellFailed(taken);
    }

    /// <summary>Goes by the rules of turn-based mode: everybody while it lasts, except bystanders who carry on.</summary>
    internal bool InTurns(Agent agent) => Mode == TimeMode.TurnBased && (agent.TakesTurns || _bystanders == BystanderRule.StandStill);

    /// <summary>Lives on as in real time while others take turns.</summary>
    private bool IsFreeBystander(Agent agent) => Mode == TimeMode.TurnBased && !InTurns(agent);

    /// <summary>
    /// Drops the orders of an agent and lets it finish its step, on to the next cell nobody
    /// holds, free of charge. Returns the job it had, for <see cref="TellFailed"/>.
    /// </summary>
    private WorkOrder? Halt(Agent agent)
    {
        var job = TakeWork(agent, Reason.Cancelled);
        _movers?.Forget(agent);
        agent.FreeMove = true;
        EndWait(agent);
        if (agent.Path != null) StopTurn(agent);
        return job;
    }

    /// <summary>
    /// As <see cref="EnterTurnMode()"/>, choosing first who takes turns: the agents the
    /// function says yes to, and nobody else. The choice (<see cref="Agent.TakesTurns"/>) stays
    /// with the agents until it is changed; agents spawned later take turns.
    /// Does nothing if turn-based mode is on already.
    /// </summary>
    public void EnterTurnMode(Func<Agent, bool> takesPart)
    {
        ArgumentNullException.ThrowIfNull(takesPart);
        if (Mode == TimeMode.TurnBased) return;
        foreach (var agent in _agents) agent.TakesTurns = takesPart(agent);
        EnterTurnMode();
    }

    /// <summary>As <see cref="EnterTurnMode(Func{Agent, bool})"/>, for a given list of participants.</summary>
    public void EnterTurnMode(IEnumerable<Agent> participants)
    {
        var chosen = new HashSet<Agent>(participants);
        EnterTurnMode(chosen.Contains);
    }

    /// <summary>
    /// Has an agent take turns. In a running round it gets its turn after the present one,
    /// where its initiative puts it among those still to come, with full action points; but if
    /// it has had a turn in this round already, from the next round. Returns true if it is part of the running round.
    /// </summary>
    public bool JoinTurns(Agent agent)
    {
        if (agent.Gone || AgentById(agent.Id) != agent) return false;
        bool wasFree = IsFreeBystander(agent);
        agent.TakesTurns = true;
        if (Mode != TimeMode.TurnBased || agent.TakenOut) return false;
        var job = wasFree ? Halt(agent) : null;
        bool joined = InsertIntoRound(agent);
        int loads = World.LoadCount;
        TellFailed(agent, job, Reason.Cancelled);
        if (World.LoadCount == loads) PassOn(); // if nobody was left it is its turn at once
        return joined;
    }

    private bool InsertIntoRound(Agent agent)
    {
        if (_order.Contains(agent)) return true;
        if (Round == 0 || _settleLeft > 0 || agent.LastTurnRound == Round) return false; // the next round takes everybody

        int at = Math.Min(_turnOpen ? _turnIndex + 1 : _turnIndex, _order.Count);
        while (at < _order.Count && (_order[at].Initiative, -_order[at].Id).CompareTo((agent.Initiative, -agent.Id)) > 0) at++;
        _order.Insert(at, agent);
        agent.ActionPoints = agent.MaxActionPoints;
        return true;
    }

    /// <summary>
    /// Has an agent take no more turns, from now on: it stops as at the end of a turn, and if it
    /// was its turn that ends and passes on. What it does then is up to <see cref="Bystanders"/>. False if it took none.
    /// </summary>
    public bool LeaveTurns(Agent agent)
    {
        if (agent.Gone || !agent.TakesTurns || AgentById(agent.Id) != agent) return false;
        if (Mode != TimeMode.TurnBased)
        {
            agent.TakesTurns = false;
            return true;
        }
        var job = Halt(agent);
        agent.TakesTurns = false;
        bool itsTurn = TakeFromRound(agent);
        int loads = World.LoadCount;
        TellFailed(agent, job, Reason.TurnOver);
        using var nobody = World.As(null);
        if (itsTurn && World.LoadCount == loads) TurnEnded?.Invoke(agent);
        if (World.LoadCount == loads) PassOn();
        return true;
    }

    /// <summary>
    /// Switches to turn-based mode and starts round 1. Standing orders are dropped: agents on
    /// the move finish the step they are on, and agents sharing a cell walk apart to cells of
    /// their own (lowest id keeps the cell). These adjustments cost no action points. Agents
    /// that take no turns and may carry on (<see cref="Bystanders"/>) are left to what they are doing.
    /// </summary>
    public void EnterTurnMode()
    {
        if (Mode == TimeMode.TurnBased) return;
        Mode = TimeMode.TurnBased;
        int session = ++_session;
        _queuedEndTurns = 0;
        _turnOpen = _vacant = false;
        _settleLeft = 0;
        ActionTicks = 0;

        var claimed = new HashSet<Int3>();
        var displaced = new List<Agent>();
        var dropped = new List<(Agent Agent, WorkOrder? Job)>();
        for (int i = 0; i < _agents.Count; i++)
        {
            var agent = _agents[i];
            agent.LastTurnRound = 0;
            if (agent.TakenOut) continue;
            if (IsFreeBystander(agent))
            {
                claimed.Add(OccupiedCell(agent));
                continue;
            }
            dropped.Add((agent, TakeWork(agent, Reason.Cancelled)));
            _movers?.Forget(agent);
            agent.Walk(agent.Path, agent.Next);
            agent.FreeMove = true;
            EndWait(agent);
            bool alone = claimed.Add(RouteStart(agent));
            agent.FinishStep(); // whatever becomes of making room: the old route is over
            if (!alone) displaced.Add(agent);
        }
        foreach (var agent in displaced)
        {
            if (!agent.Present) continue;
            var standing = StandingOf(agent);
            var at = standing.Start;
            var spot = FreeSpotNear(at, c => !claimed.Contains(c), agent);
            var path = spot is { } s ? Nav.FindPath(World, at, s, wadeBonus: agent.WadeBonus, mover: agent) : null;
            if (session != _session)
            {
                TellFailed(dropped, Reason.Cancelled); // the game's terms for a door have ended it again
                return;
            }
            if (StandingOf(agent) != standing) continue; // or have done something about this agent
            if (path == null) continue; // nowhere to go: the overlap stays
            claimed.Add(path[^1]);
            Follow(agent, path);
        }

        Round = 0;
        Dispatch(() =>
        {
            TellFailed(dropped, Reason.Cancelled);
            if (session != _session) return;
            ModeChanged?.Invoke(Mode);
            if (session == _session) NextRound();
        });
    }

    /// <summary>Runs something that raises events, then any EndTurn() calls its handlers made.</summary>
    private void Dispatch(Action body)
    {
        using var nobody = World.As(null);
        if (_dispatching)
        {
            body(); // already inside an event: whoever is outermost drains the queue
            return;
        }
        _dispatching = true;
        int loads = World.LoadCount;
        try
        {
            body();
            // What a file loaded by a handler has open waits for the next step; in a system (it
            // entered turn-based mode) all of it waits until the phase is over: see RunSystems.
            while (!_runningSystems && (_queuedEndTurns > 0 || _vacant) && Mode == TimeMode.TurnBased && World.LoadCount == loads)
            {
                if (!_vacant) _queuedEndTurns--;
                EndTurnNow();
            }
        }
        catch when (World.LoadCount == loads)
        {
            // A handler failed: whoever called learns of it. A turn that was ending is over all the same, from the next step on.
            _queuedEndTurns = 0;
            if (_ending != null && ActiveAgent == _ending)
            {
                if (_endingUntold) _queuedEndTurns = 1;
                else
                {
                    _turnIndex++;
                    _vacant = true;
                    _turnOpen = false;
                }
            }
            throw;
        }
        finally
        {
            _dispatching = false;
            _ending = null;
            _endingUntold = false;
        }
    }

    /// <summary>
    /// Returns to real time. A move or shovelling job in progress simply carries on.
    /// </summary>
    public void LeaveTurnMode()
    {
        if (Mode != TimeMode.TurnBased) return;
        using var nobody = World.As(null);
        // Not twice for an agent whose TurnEnded handler is what called this.
        var active = ActiveAgent == _ending && !_endingUntold ? null : ActiveAgent;
        (_ending, _endingUntold) = (null, false);
        Mode = TimeMode.RealTime;
        int session = ++_session;
        _queuedEndTurns = 0;
        _order.Clear();
        _turnIndex = 0;
        _turnOpen = _vacant = false;
        _settleLeft = 0;
        Round = 0;
        foreach (var agent in _agents)
        {
            agent.Walk(agent.Path, agent.Next); // without what the steps cost
            agent.FreeMove = false;
            agent.LastTurnRound = 0;
        }
        if (active != null) TurnEnded?.Invoke(active);
        if (session != _session) return; // a handler went straight back in
        ModeChanged?.Invoke(Mode);
    }

    /// <summary>
    /// Ends the current agent's turn and starts the next one. If the agent is still acting it
    /// stops at the next free cell on its way; an order that leads through a lift goes on in its next turn. After the last agent of a round the world
    /// settles for <see cref="RoundSettleSteps"/> material steps and a new round begins.
    /// Called from a handler of one of the turn events it is carried out after the event has
    /// been dealt with, not inside it; from a system, when its phase is over; while the world
    /// settles between two rounds it does nothing. At most as many endings wait as there are
    /// agents in the order: more in one go than a turn of everybody makes no sense, and calls beyond that do nothing. (A handler that ends every turn the moment it starts
    /// keeps the rounds going for as long as it does so.)
    /// </summary>
    public void EndTurn()
    {
        // Between two rounds it is nobody's turn, and one whose agent has left it passes on anyway.
        if (Mode != TimeMode.TurnBased || _settleLeft > 0 || _vacant) return;
        if (_dispatching || _runningSystems)
        {
            if (_queuedEndTurns < MostEndings) _queuedEndTurns++;
            return;
        }
        Dispatch(EndTurnNow);
        ReachSavePoint();
    }

    /// <summary>How many ended turns may wait: one for each agent in the order (before the first round, that will be in it), counting the one just ending.</summary>
    private int MostEndings =>
        (Round == 0 ? _agents.Count(a => a.TakesTurns && !a.TakenOut) : _order.Count) - (_endingUntold && ActiveAgent == _ending ? 1 : 0);

    private void EndTurnNow()
    {
        int session = _session;
        if (ActiveAgent is { } agent)
        {
            bool paying = agent.StepCosts != null;
            agent.FreeMove = true; // whatever is left of its last step is not charged to the next round
            (_ending, _endingUntold) = (agent, true);
            if (_movers?.OutlivesTurn(agent) == true)
            {
                // Its order leads through a lift and goes on next turn. It stops walking for now, but not in getting on or off.
                EndWait(agent);
                if (agent.Path != null && paying) StopTurn(agent);
            }
            else Stop(agent, Reason.TurnOver);
            if (session != _session) return;
            _endingUntold = false;
            if (ActiveAgent == agent) // still, whatever a handler of its job ending did
            {
                TurnEnded?.Invoke(agent);
                if (session != _session) return; // a handler left turn-based mode
            }
            _ending = null;
        }

        // If the agent left in its own turn the index already points at the next one.
        if (_vacant) _vacant = false;
        else if (_turnIndex < _order.Count) _turnIndex++; // else there is nobody in the round
        _turnOpen = false;
        if (_turnIndex < _order.Count)
        {
            BeginTurn();
            return;
        }
        _settleLeft = Math.Max(0, RoundSettleSteps) + 1;
        FinishRound();
    }

    private void FinishRound()
    {
        if (Settle()) NextRound();
    }

    private void NextRound()
    {
        int session = _session;
        StartRound();
        if (session == _session) BeginTurn();
    }

    private void BeginTurn()
    {
        if (ActiveAgent is not { } next) return;
        _turnOpen = true;
        next.LastTurnRound = Round;
        TurnStarted?.Invoke(next);
    }

    /// <summary>
    /// Takes an agent out of the running round, without raising anything. Returns true if it
    /// was its turn: then the turn is nobody's until <see cref="PassOn"/>, and the caller has
    /// to raise TurnEnded.
    /// </summary>
    private bool TakeFromRound(Agent agent)
    {
        int at = _order.IndexOf(agent);
        if (at >= 0) _order.RemoveAt(at);
        _queuedEndTurns = Math.Min(_queuedEndTurns, Math.Max(0, MostEndings));
        if (at < 0) return false;
        if (at < _turnIndex) _turnIndex--;
        else if (at == _turnIndex && _turnOpen && !_vacant)
        {
            _vacant = true;
            _turnOpen = false;
            return _ending != agent || _endingUntold; // in its own TurnEnded handler it has been told already
        }
        return false;
    }

    /// <summary>
    /// Goes on with whatever of the course of turns is still open: turns that have been ended,
    /// or are nobody's any more; the turn of the first to join an empty round, or the next
    /// round when somebody is there again after all had left; and, after
    /// loading a save made inside a handler or after a handler failed, a round about to start
    /// or a world still settling. Inside an event or a system that waits until it has been dealt with.
    /// </summary>
    private void PassOn()
    {
        if (Mode != TimeMode.TurnBased || _dispatching || _runningSystems) return;
        if (_settleLeft > 0) Dispatch(FinishRound);
        else if (Round == 0) Dispatch(NextRound);
        else if (!_turnOpen && ActiveAgent != null) Dispatch(BeginTurn);
        else if (_vacant || _queuedEndTurns > 0) Dispatch(() => { });
        else if (_order.Count == 0 && _agents.Exists(a => a.TakesTurns && !a.TakenOut)) Dispatch(NextRound);
    }

    /// <summary>
    /// The world and the systems run on between two rounds, without agents. False if a system
    /// left turn-based mode meanwhile.
    /// </summary>
    private bool Settle()
    {
        int session = _session;
        while (_settleLeft > 1)
        {
            _settleLeft--; // this one is under way: it is not done again
            Time += MaterialInterval;
            RunSystems(StepPhase.BeforeAgents, MaterialInterval);
            if (session != _session) return false;
            RunSystems(StepPhase.AfterAgents, MaterialInterval);
            if (session != _session) return false;
            StepWorld();
            if (session != _session) return false;
        }
        return true;
    }

    private void StartRound()
    {
        _settleLeft = 0;
        Round++;
        _order.Clear();
        _order.AddRange(_agents.Where(a => a.TakesTurns && !a.TakenOut).OrderByDescending(a => a.Initiative).ThenBy(a => a.Id));
        foreach (var agent in _order) agent.ActionPoints = agent.MaxActionPoints;
        _turnIndex = 0;
        RoundStarted?.Invoke(Round);
    }

    /// <summary>The cell an agent holds: where it stands, or where it is going to stop.</summary>
    public static Int3 OccupiedCell(Agent agent) => agent.Path != null ? agent.Path[^1] : agent.Cell;

    /// <summary>The agent holding a cell (see <see cref="OccupiedCell"/>), or null. With several, the one created first.</summary>
    public Agent? OccupantOf(Int3 cell)
    {
        foreach (var a in _agents)
            if (a.InTheWay && OccupiedCell(a) == cell) return a;
        return null;
    }

    internal bool IsOccupied(Int3 cell, Agent except)
    {
        if (!except.InTheWay) return false; // nobody is in the way of one who is in nobody's
        foreach (var a in _agents)
            if (a != except && a.InTheWay && OccupiedCell(a) == cell) return true;
        return false;
    }

    /// <summary>
    /// The cells an agent can end a move on with the action points it has left, and what each
    /// costs to reach. Includes the cell it is on (0); leaves out cells held by other agents,
    /// though routes may lead through them.
    /// </summary>
    public Dictionary<Int3, int> ReachableCells(Agent agent) => ReachableCells(agent, agent.ActionPoints);

    /// <summary>As <see cref="ReachableCells(Agent)"/>, for a given number of action points.</summary>
    public Dictionary<Int3, int> ReachableCells(Agent agent, int actionPoints)
    {
        var (routes, _) = TurnSearch(RouteStart(agent), actionPoints, null, agent.WadeBonus, agent);
        var cost = actionPoints < 0 ? new() : routes.Costs();
        foreach (var other in _agents)
            if (other != agent && !other.TakenOut) cost.Remove(OccupiedCell(other));
        return cost;
    }

    /// <summary>
    /// Action points the cheapest route from an agent to a cell costs, however many the agent
    /// has. Null if there is no route or another agent holds the cell. For the route itself see
    /// <see cref="PreviewMove"/>; for many cells, <see cref="SearchTurnRoutes"/>.
    /// </summary>
    public int? PathCost(Agent agent, Int3 goal)
    {
        if (IsOccupied(goal, agent)) return null;
        var (routes, reached) = TurnSearch(RouteStart(agent), int.MaxValue, new[] { goal }, agent.WadeBonus, agent);
        return reached is { } end ? routes.CostSoFar(end) : null;
    }

    /// <summary>
    /// Takes action points for something a game does itself. False, with nothing taken, if the
    /// agent has not got that many, is away or takes no turns. In real time nothing costs
    /// anything: true, and nothing is taken. Whose turn it is does not matter.
    ///
    /// An agent on its way walks only as far as the points left will take it; where that is
    /// nowhere it could stop, because others hold those cells, the points are refused.
    /// </summary>
    public bool SpendActionPoints(Agent agent, int points)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(points);
        if (!agent.Present) return false;
        if (Mode != TimeMode.TurnBased || IsFreeBystander(agent)) return true;
        if (!agent.TakesTurns || agent.ActionPoints < points) return false;
        if (agent.Path is { } path && agent.StepCosts is { } costs && !agent.FreeMove)
        {
            // The step in progress is paid for.
            int end = -1, ahead = 0;
            for (int i = agent.Next; i < path.Count; i++)
            {
                if (i > agent.Next) ahead += costs[i];
                if (ahead > agent.ActionPoints - points) break;
                if (!IsOccupied(path[i], agent)) end = i;
            }
            if (end < 0) return false;
            if (end < path.Count - 1)
            {
                agent.CutAfter(end);
                if (agent.Work is { Away: false } work) work.Short = true;
            }
        }
        agent.ActionPoints -= points;
        return true;
    }

    /// <summary>
    /// Gives an agent that takes turns more action points for this round, also beyond
    /// <see cref="Agent.MaxActionPoints"/>. In the next round it has the usual number again.
    /// False, with nothing given, in real time or if it is away or takes no turns.
    /// </summary>
    public bool GrantActionPoints(Agent agent, int points)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(points);
        if (!agent.Present || !agent.TakesTurns || Mode != TimeMode.TurnBased) return false;
        agent.ActionPoints = (int)Math.Min(int.MaxValue, (long)agent.ActionPoints + points);
        return true;
    }

    /// <summary>
    /// Cheapest routes by action points from a cell: to everything within the budget, or
    /// until the first of the goals is reached if any are given. Other agents do not block the way.
    /// </summary>
    internal (TurnRoutes Routes, Int3? Reached) TurnSearch(
        Int3 start, int budget, IReadOnlyList<Int3>? goals, int wadeBonus, Agent? mover, int maxExpanded = 20000)
    {
        var search = new TurnRoutes(this, start, wadeBonus, mover);
        return (search, budget < 0 ? null : search.Run(budget, goals, maxExpanded));
    }

    /// <summary>
    /// The route towards a goal an agent can pay for: the cheapest route, cut back to the
    /// last cell that is within the budget and not held by somebody else. Null if the goal is
    /// held or unreachable, or if not even one step can be made; <paramref name="why"/> says which.
    /// With <paramref name="near"/> it comes as close as it can: null only if there is no way.
    /// </summary>
    private (List<Int3> Path, List<int> Costs)? PlanTurn(Agent agent, Int3 start, Int3 goal, int budget, out Reason why, bool near = false)
    {
        why = Reason.Occupied;
        if (!near && IsOccupied(goal, agent)) return null;
        why = Reason.Unreachable;
        if (goal != start && !Nav.IsStandable(World, goal, wadeBonus: agent.WadeBonus, mover: agent)) return null; // or the whole level is searched
        var (routes, reached) = TurnSearch(start, int.MaxValue, new[] { goal }, agent.WadeBonus, agent);
        if (reached == null) return null;
        why = Reason.NotEnoughPoints;

        var path = routes.WayTo(goal);
        var costs = new List<int>(path.Count) { 0 };
        int spent = 0, last = 0;
        for (int i = 1; i < path.Count; i++)
        {
            int step = Nav.StepPoints(World, path[i - 1], path[i], agent);
            spent += step;
            if (spent > budget)
            {
                NeverEnoughPoints |= i == 1 && step > agent.MaxActionPoints;
                break;
            }
            costs.Add(step);
            if (!IsOccupied(path[i], agent)) last = i;
        }
        if (last == 0 && path.Count > 1 && !near) return null;

        path.RemoveRange(last + 1, path.Count - last - 1);
        costs.RemoveRange(last + 1, costs.Count - last - 1);
        why = Reason.None;
        return (path, costs);
    }

    private OrderResult OrderMoveTurn(Agent agent, Int3 goal, out WorkOrder? before)
    {
        before = null;
        if (agent != ActiveAgent) return Reason.NotYourTurn;
        var standing = StandingOf(agent);
        var plan = PlanTurn(agent, standing.Start, goal, agent.ActionPoints, out var why);
        why = After(agent, standing, why);
        if (why == Reason.Unreachable && _movers != null)
        {
            // Nobody can walk there, but a lift may lead there (Sim/Movers/MoverSim.Turns.cs).
            if (goal == agent.Cell && _movers.IsCarried(agent)) plan = (new List<Int3> { goal }, new List<int> { 0 }); // it is riding, and stays
            else
            {
                if (_movers.RideInTurn(agent, new[] { goal }, out why) is not { } trip) return why;
                if (_movers.CannotBegin(agent, trip) is { IsNone: false } not) return not;
                _movers.SetOutInTurn(agent, trip, null);
                before = TakeWork(agent, Reason.Replaced);
                return OrderResult.Ok;
            }
        }
        else if (!why.IsNone) return why;
        _movers?.Forget(agent);
        FollowTurn(agent, plan!.Value.Path, plan.Value.Costs);
        if (agent.Path != null && _movers is { Used: true }) agent.SentTo = goal;
        before = TakeWork(agent, Reason.Replaced);
        return OrderResult.Ok;
    }

    private void FollowTurn(Agent agent, List<Int3> path, List<int> costs)
    {
        agent.Goal = path[^1];
        agent.FreeMove = false;
        if (agent.Path != null && !agent.AtDoor)
        {
            // Between two cells: the step in progress is paid for and becomes the start of the route.
            agent.Walk(path, 0, costs);
        }
        else if (path.Count > 1)
        {
            // (Sent elsewhere from before a shut door, it does not get back what the step through it cost, as when it is turned back there.)
            agent.Walk(path, 1, costs);
            ChargeStep(agent);
        }
        else agent.Walk(null);
    }

    /// <summary>Takes the price of the step the agent is setting out on off its action points.</summary>
    private static void ChargeStep(Agent agent)
    {
        if (agent.FreeMove || agent.StepCosts == null) return;
        agent.ActionPoints = Math.Max(0, agent.ActionPoints - agent.StepCosts[agent.Next]);
    }

    /// <summary>The opposite of <see cref="ChargeStep"/>, for a step that has not begun and never will.</summary>
    private static void GiveBackStep(Agent agent)
    {
        if (agent.FreeMove || agent.StepCosts == null) return;
        agent.ActionPoints = (int)Math.Min(int.MaxValue, (long)agent.ActionPoints + agent.StepCosts[agent.Next]);
    }

    /// <summary>Cuts a route short after the step in progress, or after the first later cell nobody else holds.</summary>
    private void StopTurn(Agent agent)
    {
        var path = agent.Path!;
        int end = agent.Next;
        while (end < path.Count - 1 && IsOccupied(path[end], agent)) end++;
        agent.CutAfter(end);
        agent.SentTo = null; // it is over
    }

    /// <summary>
    /// The way ahead closed while walking in turn-based mode: go round if the points allow, else with a lift to where it was sent, which may be
    /// farther than this turn's walk, or stop.
    /// </summary>
    private void ReplanTurn(Agent agent)
    {
        List<Int3>? path = null;
        List<int>? costs = null;
        var standing = StandingOf(agent);
        var sentTo = agent.FreeMove ? null : agent.SentTo;
        var workFrom = agent.FreeMove || agent.Work == null ? null : agent.Goal;
        if (agent.Goal is { } goal && !NoLongerBoards(agent, goal))
        {
            if (agent.FreeMove) path = Nav.FindPath(World, agent.Cell, goal, wadeBonus: agent.WadeBonus, mover: agent);
            else if (PlanTurn(agent, agent.Cell, goal, agent.ActionPoints, out _) is { } plan) (path, costs) = plan;
        }

        if (agent.Path != standing.Path) return; // the game's terms for a door have other plans for it
        if (path is { Count: > 1 } && StandingOf(agent) == standing)
        {
            agent.Walk(path, 1, costs);
            agent.Goal = path[^1];
            agent.SentTo = sentTo;
            ChargeStep(agent);
            return;
        }

        bool same = StandingOf(agent) == standing;
        agent.Walk(null);
        if (!InTurns(agent)) return;
        if (!IsOccupied(agent.Cell, agent))
        {
            if (path == null && same && (sentTo ?? workFrom) is { } to) _movers?.RideInstead(agent, to);
            return;
        }

        // Stranded on somebody else's cell: step aside for free.
        standing = StandingOf(agent);
        var spot = FreeSpotNear(agent.Cell, c => !IsOccupied(c, agent), agent);
        if (spot is { } s && Nav.FindPath(World, agent.Cell, s, wadeBonus: agent.WadeBonus, mover: agent) is { Count: > 1 } aside
            && StandingOf(agent) == standing)
        {
            agent.Walk(aside, 1);
            agent.Goal = s;
            agent.FreeMove = true;
        }
    }

    /// <summary>The nearest standable cell to a cell, by walking, that passes the test.</summary>
    private Int3? FreeSpotNear(Int3 around, Func<Int3, bool> free, Agent mover)
    {
        int wadeBonus = mover.WadeBonus;
        var origin = Nav.IsStandable(World, around, wadeBonus: wadeBonus, mover: mover) ? around : Nav.SnapToStandable(World, around, wadeBonus: wadeBonus, mover: mover);
        if (origin is not { } o) return null;
        foreach (var c in Nav.NearbyStandable(World, o, 2 * _agents.Count + 1, wadeBonus, mover))
            if (free(c)) return c;
        return null;
    }
}
