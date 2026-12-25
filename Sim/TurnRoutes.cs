namespace Sim;

/// <summary>
/// The way an order to move takes, as <see cref="Simulation.PreviewMove"/> and
/// <see cref="TurnRoutes.To"/> tell it before the order is given.
/// </summary>
/// <param name="Cells">Every cell walked through, first the one the agent starts from, last the one asked for or, if there is a <see cref="Ride"/>, the one beside the mover's stop.</param>
/// <param name="Points">Action points used up on reaching each of these cells. Zeros in real time, where walking costs none.</param>
/// <param name="Within">
/// Index of the cell an order given now would end on: in turn-based mode the last one the agent
/// can pay for that nobody else holds, 0 if it cannot even make a step; in real time the last.
/// </param>
/// <param name="Seconds">How long walking all of it takes, if nothing gets in the way or changes meanwhile.</param>
public sealed record MoveRoute(IReadOnlyList<Int3> Cells, IReadOnlyList<int> Points, int Within, double Seconds)
{
    /// <summary>
    /// What comes after these cells, if the way leads through a lift or another mover; null if one
    /// walks all of it. In turn-based mode it tells which lift leads to the goal and where it is boarded.
    /// </summary>
    public RideAhead? Ride { get; init; }
    /// <summary>
    /// In turn-based mode, with a <see cref="Ride"/>: the order does not get there in this turn, but goes on by itself in later ones, and
    /// arrives in one of those (<see cref="MoverTurnRules.OrderGoesOn"/>). An order that is only too far to walk does not: it ends at <see cref="Within"/>.
    /// </summary>
    public bool LaterTurn { get; init; }
    /// <summary>Seconds until the goal is reached, with all waiting and riding. Null if that cannot be known (<see cref="RideAhead"/>).</summary>
    public double? Expected => Ride == null ? Seconds : Seconds + Ride.Wait + Ride.Travel + Ride.Then?.Expected;
    /// <summary>Action points for all of it.</summary>
    public int Cost => Points[^1];
    /// <summary>Action points for the part up to <see cref="Within"/>.</summary>
    public int WithinCost => Points[Within];
    /// <summary>True if an order given now would walk all the way to the goal.</summary>
    public bool Complete => Ride == null && Within == Cells.Count - 1;
}

/// <summary>
/// The cheapest routes by action points from where an agent stands, found once for any number of
/// goals: for a view that shows the way to whatever is pointed at. The search spreads out from the
/// agent, is kept, and goes on from there when somewhere farther away is asked for; how it
/// is cut into parts makes no difference to the routes, and they are the ones orders take.
///
/// It says what held when it searched. Make a new one (<see cref="Simulation.SearchTurnRoutes"/>)
/// after the agent has moved or the world, a door or what the agent carries has changed. Who
/// stands where and how many points the agent has left are looked up anew each time.
///
/// Past traps the agent knows of (<see cref="TrapDef.Avoid"/>) and what the game says is bad to walk through (<see cref="Simulation.WayCost"/>) a longer way is taken, as in real time; the points told are those of that way.
/// </summary>
public sealed class TurnRoutes
{
    /// <summary>A search gives up after this many cells, as orders do.</summary>
    public const int MaxCells = 20000;

    private readonly Simulation _sim;
    private readonly int _wadeBonus;

    /// <summary>A cell that was reached.</summary>
    private struct Reached
    {
        public Int3 Cell;
        /// <summary>Action points for the best way there known so far, final once it is settled.</summary>
        public int Cost;
        /// <summary>What the search goes by: the points and, in points too, what it is worth not to walk into a cell. Without anything of the kind the points themselves.</summary>
        public int Rank;
        /// <summary>Which of the <see cref="_reached"/> that way comes from; -1 for the start.</summary>
        public int From;
        public bool Settled;
    }

    /// <summary>In the order in which they were first reached.</summary>
    private Reached[] _reached = new Reached[64];
    private int _count, _settled;
    private bool _running;
    private readonly PriorityQueue<int, int> _open = new();
    /// <summary>Where in the list a cell is, for the first <see cref="_listed"/> of them: brought up to date when somebody asks.</summary>
    private readonly Dictionary<Int3, int> _where = new();
    private int _listed;
    private readonly Func<Agent, Int3, float>? _ways;
    /// <summary>Where the agent would never go but is, if it is: from there it may go on until it is out.</summary>
    private HashSet<Int3>? _inside;
    private bool _insideKnown;

    internal TurnRoutes(Simulation sim, Int3 start, int wadeBonus, Agent? mover)
    {
        (_sim, Start, _wadeBonus, Agent) = (sim, start, wadeBonus, mover);
        _ways = mover == null ? null : sim.World.WayCost;
        if (mover?.Spirit == null && !Nav.IsStandable(sim.World, start, ignoreFill: true, mover: mover)) return;
        _reached[_count++] = new Reached { Cell = start, From = -1 };
        _open.Enqueue(0, 0);
    }

    private int Find(Int3 cell)
    {
        for (; _listed < _count; _listed++) _where.Add(_reached[_listed].Cell, _listed);
        return _where.GetValueOrDefault(cell, -1);
    }

    private bool IsSettled(Int3 cell) => Find(cell) is >= 0 and var i && _reached[i].Settled;

    public Agent? Agent { get; }
    /// <summary>Where the routes begin: the cell the agent is in or, while it is between two, the one it is about to reach.</summary>
    public Int3 Start { get; }
    /// <summary>Number of cells whose cheapest route is known.</summary>
    public int Searched => _settled;

    /// <summary>Everything seen so far, with a cost that is final for cells within the budget once <see cref="Run"/> has found no goal. A new one on every call.</summary>
    internal Dictionary<Int3, int> Costs()
    {
        var costs = new Dictionary<Int3, int>(_count);
        foreach (ref readonly var cell in _reached.AsSpan(0, _count)) costs.Add(cell.Cell, cell.Cost);
        return costs;
    }

    /// <summary>The same for one cell; null if it was not seen.</summary>
    internal int? CostSoFar(Int3 cell) => Find(cell) is >= 0 and var i ? _reached[i].Cost : null;
    /// <summary>The same with what is added for bad cells: what is better by this is better to go to.</summary>
    internal int? RankSoFar(Int3 cell) => Find(cell) is >= 0 and var i ? _reached[i].Rank : null;

    /// <summary>
    /// Searches on until the route to a cell is known, or until there turns out to be none. Looks at no
    /// more than <paramref name="cells"/> cells in this call. True once the answer is final,
    /// so that <see cref="CostTo"/> and <see cref="To"/> give it at once.
    /// </summary>
    public bool Search(Int3 goal, int cells = int.MaxValue)
    {
        if (IsSettled(goal) || Exhausted || CannotStand(goal)) return true;
        Run(int.MaxValue, new[] { goal }, MaxCells, cells);
        return IsSettled(goal) || Exhausted;
    }

    /// <summary>No route ends there, so there is no need to search the whole level for one. (The start may be snowed in deeper.)</summary>
    private bool CannotStand(Int3 goal) => goal != Start && !Nav.IsStandable(_sim.World, goal, wadeBonus: _wadeBonus, mover: Agent);

    /// <summary>It has looked at as many cells as it may, and there would be more.</summary>
    internal bool GaveUp => _settled >= MaxCells && _open.Count > 0;

    private bool Exhausted => _open.Count == 0 || _settled >= MaxCells;

    /// <summary>Action points for the cheapest route to a cell, whoever holds it and however many the agent has. Null if there is none.</summary>
    public int? CostTo(Int3 goal) => Search(goal) && IsSettled(goal) ? _reached[Find(goal)].Cost : null;

    /// <summary>The cheapest route to a cell, whoever holds it and however many points the agent has. Null if there is none.</summary>
    public MoveRoute? To(Int3 goal)
    {
        if (CostTo(goal) == null) return null;
        var cells = WayTo(goal);
        var points = new int[cells.Count];
        int within = 0;
        for (int i = 1; i < cells.Count; i++)
        {
            points[i] = _reached[Find(cells[i])].Cost;
            if (Agent != null && points[i] <= Agent.ActionPoints && !_sim.IsOccupied(cells[i], Agent)) within = i;
        }
        return new MoveRoute(cells, points, within, _sim.WalkingTime(Agent, cells));
    }

    /// <summary>
    /// For a goal nobody can walk to: the cheapest route to the lift or other mover that leads there, and which
    /// it is (<see cref="MoveRoute.Ride"/>). It is told as the search for orders in real time finds
    /// it now. When the mover comes is not told: others may call it first, and time
    /// passes only while somebody acts. Null if there is none, or none is needed.
    /// </summary>
    public MoveRoute? ToRide(Int3 goal)
    {
        if (Agent == null || _sim.MoversIfAny?.FirstRide(Agent, Start, goal) is not { } first) return null;
        return To(first.Landing) is { } route ? route with { Ride = first.Ride, LaterTurn = _sim.MoversIfAny!.InTurns.OrderGoesOn } : null;
    }

    internal List<Int3> WayTo(Int3 goal)
    {
        var cells = new List<Int3> { goal };
        if (Find(goal) is >= 0 and var i)
            while ((i = _reached[i].From) >= 0) cells.Add(_reached[i].Cell);
        cells.Reverse();
        return cells;
    }

    /// <summary>
    /// Settles cells in order of cost, none beyond the budget, until the first of the goals is
    /// reached, which it returns, or <paramref name="maxCells"/> are known in all.
    /// Other agents do not block the way. Later calls must not have a larger budget than the first.
    /// </summary>
    internal Int3? Run(int budget, IReadOnlyList<Int3>? goals, int maxCells = MaxCells, int cells = int.MaxValue)
    {
        if (_open.Count == 0) return null;
        if (_running) throw new InvalidOperationException("A rule of the game that is asked in the middle of a search for a way cannot use that same search; it needs one of its own");
        bool goesOn = _count > 1;
        if (goesOn) Find(Start); // brings the index up to date
        var world = NavCells.Open(_sim.World, ignoreFill: false, _wadeBonus, Agent);
        _running = true;
        try
        {
            if (_ways != null && !_insideKnown) FindInside(world);
            while (cells > 0 && _settled < maxCells && _open.TryDequeue(out int current, out int priority))
            {
                if (priority > _reached[current].Rank || _reached[current].Settled) continue; // stale queue entry
                _reached[current].Settled = true;
                _settled++;
                cells--;
                var at = _reached[current].Cell;
                try
                {
                    int from = world.NumberOf(at);
                    if (!goesOn) world.Note(from, current);
                    // Who is sent into what they never enter goes there, but nobody goes on through it.
                    bool inside = _inside?.Contains(at) == true;
                    bool ends = _ways != null && !inside && Never(at);
                    foreach (ref readonly var step in ends ? default : world.StepsFrom(from))
                    {
                        int points = world.PointsOf(from, step);
                        long total = (long)_reached[current].Cost + points;
                        if (total > budget) continue;
                        long rank = total;
                        if (_ways != null)
                        {
                            var to = world.CellOf(step.To);
                            if (!inside && _inside?.Contains(to) == true) continue; // out is out
                            rank = (long)priority + points + (long)MathF.Round(Math.Min(_ways(Agent!, to), Ways.Most) * Nav.OrthogonalStepPoints);
                            if (rank > int.MaxValue) continue;
                        }
                        int next = world.NoteOn(step.To);
                        if (next < 0 && goesOn)
                        {
                            next = _where.GetValueOrDefault(world.CellOf(step.To), -1); // an earlier call may have come by it
                            if (next >= 0) world.Note(step.To, next);
                        }
                        if (next < 0)
                        {
                            next = _count++;
                            if (next == _reached.Length) Array.Resize(ref _reached, 2 * next);
                            _reached[next] = new Reached { Cell = world.CellOf(step.To), Cost = (int)total, Rank = (int)rank, From = current };
                            world.Note(step.To, next);
                            _open.Enqueue(next, (int)rank);
                            continue;
                        }
                        if (_reached[next].Rank <= rank) continue;
                        (_reached[next].Cost, _reached[next].Rank, _reached[next].From) = ((int)total, (int)rank, current);
                        _open.Enqueue(next, (int)rank);
                    }
                }
                catch
                {
                    // The game's terms for a door failed. The search is kept, so the next call has to look at this cell again.
                    // (It may then come up with another of several ways that cost the same than an order does. The price is right.)
                    _reached[current].Settled = false;
                    _settled--;
                    _open.Enqueue(current, priority);
                    throw;
                }
                if (goals != null && goals.Contains(at)) return at;
            }
        }
        finally
        {
            _running = false;
            world.Close();
        }
        return null;
    }

    private bool Never(Int3 cell) => float.IsPositiveInfinity(_ways!(Agent!, cell));

    /// <summary>All cells it would never go into that hang together with the one it stands in.</summary>
    private void FindInside(NavCells world)
    {
        if (Never(Start))
        {
            var inside = new HashSet<Int3> { Start };
            var queue = new Queue<Int3>();
            queue.Enqueue(Start);
            while (inside.Count < MaxCells && queue.TryDequeue(out var c))
                foreach (ref readonly var step in world.StepsFrom(world.NumberOf(c)))
                    if (world.CellOf(step.To) is var next && Never(next) && inside.Add(next)) queue.Enqueue(next);
            _inside = inside;
        }
        _insideKnown = true;
    }
}

public sealed partial class Simulation
{
    /// <summary>
    /// The cheapest turn-based routes from where an agent stands, to be asked for many goals.
    /// Works in either mode and for anybody, whoever's turn it is.
    /// </summary>
    public TurnRoutes SearchTurnRoutes(Agent agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        return new TurnRoutes(this, RouteStart(agent), agent.WadeBonus, agent);
    }

    /// <summary>
    /// What <see cref="OrderMove"/> would answer, and the way the agent would take, without
    /// ordering anything. In turn-based mode there is a route also if it is not the agent's turn,
    /// or if its points do not get it anywhere; see <see cref="MoveRoute.Within"/>. Where the way leads through a lift,
    /// the route goes as far as the stop and <see cref="MoveRoute.Ride"/> says what comes then; in turns the goal is
    /// reached in a later turn (<see cref="MoveRoute.LaterTurn"/>). A lift is ridden in turns only if one cannot walk there.
    /// </summary>
    public OrderResult PreviewMove(Agent agent, Int3 goal, out MoveRoute? route, int maxExpanded = 20000)
    {
        route = null;
        if (!agent.Present) return Reason.AgentAway;
        if (_falling?.IsFalling(agent) == true) return Reason.Falling;
        var standing = StandingOf(agent);
        var start = standing.Start;
        if (InTurns(agent))
        {
            Reason why = agent != ActiveAgent ? Reason.NotYourTurn : Reason.None;
            if (IsOccupied(goal, agent)) return why.IsNone ? Reason.Occupied : why;
            var search = new TurnRoutes(this, start, agent.WadeBonus, agent);
            route = search.To(goal);
            var changed = After(agent, standing, Reason.None);
            if (changed.IsNone && route == null)
            {
                if (_movers == null) return why.IsNone ? Reason.Unreachable : why;
                if (goal == agent.Cell && _movers.IsCarried(agent)) route = new MoveRoute(new[] { goal }, new[] { 0 }, 0, 0); // it is riding, and stays
                else
                {
                    var trip = _movers.RideInTurn(agent, new[] { goal }, out var ride);
                    if (trip is { } t)
                    {
                        route = _movers.RouteInTurn(agent, t, search);
                        ride = After(agent, standing, _movers.CannotBegin(agent, t));
                        if (!ride.IsNone && ride != Reason.NotEnoughPoints) route = null;
                    }
                    return why.IsNone ? ride : why;
                }
            }
            if (!changed.IsNone)
            {
                route = null;
                return changed;
            }
            if (!why.IsNone) return why;
            if (route == null) return Reason.Unreachable;
            return route.Within == 0 && route.Cells.Count > 1 ? Reason.NotEnoughPoints : OrderResult.Ok;
        }
        if (_movers?.Preview(agent, goal, maxExpanded, standing, out route) is { } answer) return answer;
        var path = Nav.FindPath(World, start, goal, maxExpanded, wadeBonus: agent.WadeBonus, mover: agent);
        var other = After(agent, standing, path == null ? Reason.Unreachable : Reason.None);
        if (!other.IsNone) return other;
        route = new MoveRoute(path!, new int[path!.Count], path.Count - 1, WalkingTime(agent, path));
        return OrderResult.Ok;
    }

    /// <summary>Seconds to walk a route from its first cell, by the speeds of <see cref="StepAgent"/>. An agent between two cells has the rest of that step to go first.</summary>
    internal double WalkingTime(Agent? agent, IReadOnlyList<Int3> cells)
    {
        if (agent == null) return 0;
        if (agent.InLeap is { } leap && cells.Count > 0 && cells[0] == leap.To) return leap.Rules.Seconds - leap.Seconds + WalkingTimeFrom(agent, cells);
        return WalkingTime(agent, cells, agent.X, agent.Y, agent.Z);
    }

    /// <summary>The same from the middle of the first cell.</summary>
    internal double WalkingTimeFrom(Agent agent, IReadOnlyList<Int3> cells) =>
        WalkingTime(agent, cells, cells[0].X + 0.5, Nav.FeetHeight(World, cells[0]), cells[0].Z + 0.5);

    private double WalkingTime(Agent agent, IReadOnlyList<Int3> cells, double x, double y, double z)
    {
        double seconds = 0;
        var from = agent.InClimb is { } climb && cells.Count > 0 && cells[0] == climb.To ? climb.From : cells.Count > 0 ? cells[0] : default;
        for (int i = 0; i < cells.Count; i++)
        {
            if (i > 0 && agent.Leap is { } leap && Nav.IsLeap(cells[i - 1], cells[i]))
            {
                seconds += leap.Seconds;
                (x, y, z) = (cells[i].X + 0.5, Nav.FeetHeight(World, cells[i]), cells[i].Z + 0.5);
                continue;
            }
            double tx = cells[i].X + 0.5, ty = Nav.FeetHeight(World, cells[i]), tz = cells[i].Z + 0.5;
            double dx = tx - x, dy = ty - y, dz = tz - z;
            seconds += Math.Sqrt(dx * dx + dy * dy + dz * dz) * (World.Climbs == null && agent.Crawl == null ? Nav.MoveCost(World, cells[i], agent) : Nav.StepCost(World, i == 0 ? from : cells[i - 1], cells[i], agent)) / agent.Speed;
            (x, y, z) = (tx, ty, tz);
        }
        return seconds;
    }
}
