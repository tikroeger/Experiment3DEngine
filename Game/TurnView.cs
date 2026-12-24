using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Sim;
using Sim.Ai;

/// <summary>Colours of <see cref="TurnView"/>, as data.</summary>
public sealed record TurnStyle
{
    /// <summary>The cells the active character can walk to; the low colour is where all its points would be spent.</summary>
    public OverlayStyle Reachable { get; init; } = new(new Color(0.02f, 0.52f, 0.92f))
    {
        LowColor = new Color(0.08f, 0.33f, 0.85f), LineColor = new Color(0.16f, 0.74f, 1.0f), Fill = 0.44f, LowFill = 0.36f,
    };
    public Color Route { get; init; } = new(1.0f, 0.86f, 0.30f);
    /// <summary>The part of a route there are not enough points for.</summary>
    public Color TooFar { get; init; } = new(1.0f, 0.36f, 0.26f);
}

/// <summary>
/// Shows turn-based mode in the world, for any game: the cells the active character can reach, and the way to the cell the
/// game says is pointed at (<see cref="PointAt"/>), with its price. <see cref="TurnHud"/> shows the rest on the screen.
///
/// What is shown follows from the state of the simulation alone, so it is right at once after a load or when the view is made
/// in the middle of a round. It is worked out again only when something it depends on has changed.
/// </summary>
public partial class TurnView : Node3D
{
    /// <summary>How many cells the search for a way looks at before it looks at the clock.</summary>
    private const int Portion = 16;

    private WorldView? _view;
    private TurnStyle _style = new();
    private CellOverlay _reach = null!;
    private GroundRoute _way = null!;
    private bool _stale = true, _routeStale = true, _tell = true;
    private (int Agent, int Points, Int3 Cell, bool Acting) _seen;
    private Int3? _pointed;
    private Dictionary<Int3, int> _costs = new();
    /// <summary>All ways from where the character stands, as far as they were asked for until now.</summary>
    private TurnRoutes? _search;

    public Simulation Sim { get; private set; } = null!;

    /// <summary>Whose cells and routes are shown when it is their turn; by default those of the player's team.</summary>
    public Func<Agent, bool> Controls { get; set; } = a => a.Team == Factions.Player;

    /// <summary>
    /// Cells the player is not to know about: they are not shown as reachable, no way to them is offered, and a way through them
    /// is drawn only from where it comes out again. Null for none; with fog of war, what <see cref="FogView.Knows"/> denies.
    /// Call <see cref="Refresh"/> when the answers change.
    /// </summary>
    public Func<Int3, bool>? Conceals { get => _way.Conceals; set { _way.Conceals = value; Refresh(); } }

    /// <summary>Works everything out again, after something changed that the simulation knows nothing of.</summary>
    public void Refresh() => _stale = _tell = true;

    /// <summary>The character the player is to give orders to now: it is its turn, and it is not doing anything yet. Null otherwise.</summary>
    public Agent? Waiting { get; private set; }

    /// <summary>What <see cref="Simulation.ReachableCells(Agent)"/> says for <see cref="Waiting"/>, without concealed cells; empty if there is nobody.</summary>
    public IReadOnlyDictionary<Int3, int> Reachable => _costs;

    /// <summary>The way to the cell pointed at, or null if there is none or nobody to walk it.</summary>
    public MoveRoute? Route { get; private set; }

    /// <summary>Raised when anything here has changed, for whoever draws it.</summary>
    public event Action? Changed;

    public CellOverlay ReachOverlay => _reach;

    /// <summary>Milliseconds per frame for looking for a way; one to a far-off cell may take several frames to appear.</summary>
    public double BudgetMs { get; set; } = 2;

    /// <summary>Time spent here in the last frame; how often the reachable cells and routes were worked out so far.</summary>
    public double LastFrameMs { get; private set; }
    public int Searches { get; private set; }
    public int RouteSearches { get; private set; }

    public static TurnView Create(Simulation sim, WorldView? view, TurnStyle? style = null)
    {
        var turns = new TurnView { Name = "TurnView", Sim = sim, _view = view, _style = style ?? new TurnStyle(), ProcessPriority = 15 };
        turns._reach = CellOverlay.Create(sim.World, view, turns._style.Reachable);
        turns.AddChild(turns._reach);
        turns._way = GroundRoute.Create(sim.World, view, turns._style.Route, turns._style.TooFar);
        turns.AddChild(turns._way);

        sim.ModeChanged += turns.OnMode;
        sim.TurnStarted += turns.OnTurn;
        sim.TurnEnded += turns.OnTurn;
        sim.AgentsRestored += turns.OnAny;
        sim.AgentLeft += turns.OnTurn;
        sim.AgentTakenOut += turns.OnTakenOut;
        sim.World.Changed += turns.OnCell;
        sim.World.Reloaded += turns.OnAny;
        // Doors, and keys that change hands.
        sim.World.Entities.BlockingChanged += turns.OnCell;
        sim.World.Entities.StateChanged += turns.OnState;
        sim.World.Entities.Moved += turns.OnEntity;
        return turns;
    }

    public override void _ExitTree()
    {
        Sim.ModeChanged -= OnMode;
        Sim.TurnStarted -= OnTurn;
        Sim.TurnEnded -= OnTurn;
        Sim.AgentsRestored -= OnAny;
        Sim.AgentLeft -= OnTurn;
        Sim.AgentTakenOut -= OnTakenOut;
        Sim.World.Changed -= OnCell;
        Sim.World.Reloaded -= OnAny;
        Sim.World.Entities.BlockingChanged -= OnCell;
        Sim.World.Entities.StateChanged -= OnState;
        Sim.World.Entities.Moved -= OnEntity;
    }

    // The events only take note; the work is done once per frame, when nobody is acting.
    private void OnMode(TimeMode mode) => _stale = _tell = true;
    private void OnTurn(Agent agent) => _stale = _tell = true;
    private void OnTakenOut(Agent agent, bool taken) => _stale = _tell = true;
    private void OnAny() => _stale = _tell = true;
    private void OnCell(Int3 cell) => _stale = true;
    private void OnState(Entity e, string key) => _stale = true;
    private void OnEntity(Entity e) => _stale = true;

    /// <summary>Says which cell the player points at: one a character could stand in, or null. Cheap to call every frame.</summary>
    public void PointAt(Int3? cell)
    {
        if (cell == _pointed) return;
        _pointed = cell;
        _routeStale = true;
    }

    /// <summary>Sends the active character towards the cell pointed at, as far as its points go. False if nobody can go there.</summary>
    public bool GoThere() => Waiting is { } agent && Route is { } route && Sim.OrderMove(agent, route.Cells[^1]);

    public override void _Process(double delta)
    {
        long start = Stopwatch.GetTimestamp();
        Update();
        LastFrameMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    private void Update()
    {
        var active = Sim.ActiveAgent;
        bool acting = active != null && Sim.ActionInProgress;
        var now = (active?.Id ?? -1, active?.ActionPoints ?? 0, active?.Cell ?? Int3.Zero, acting);
        if (now != _seen)
        {
            _seen = now;
            _stale = _tell = true;
        }
        if (_stale)
        {
            // While somebody walks, the way it was sent stays on the ground and the cells go; they are worked out on arrival.
            if (!acting) _stale = false;
            var waiting = active != null && !acting && Controls(active) ? active : null;
            if (waiting != null)
            {
                Searches++;
                _costs = Sim.ReachableCells(waiting);
                if (Conceals is { } conceals)
                    foreach (var cell in _costs.Keys)
                        if (cell != waiting.Cell && conceals(cell)) _costs.Remove(cell);
                _reach.Show(Values(_costs, waiting.ActionPoints));
                _reach.Refresh(); // the snow may be another height
            }
            else if (Waiting != null)
            {
                _costs = new();
                _reach.Clear();
            }
            _search = null;
            _routeStale |= waiting != null || Waiting != null;
            _tell |= waiting != Waiting;
            Waiting = waiting;
        }
        UpdateRoute(acting);
        if (!_tell) return;
        _tell = false;
        Changed?.Invoke();
    }

    private void UpdateRoute(bool acting)
    {
        if (!_routeStale || acting) return;
        bool later = false;
        var before = Route;
        Route = Waiting is { } agent && _pointed is { } goal ? FindRoute(agent, goal, out later) : null;
        _routeStale = later;
        if (Route is { } route)
        {
            _way.Show(route.Cells, route.Within);
            if (Conceals != null) _way.Refresh();
        }
        else _way.Clear();
        _reach.Focus = Waiting != null && _pointed is { } p ? new Vector3(p.X + 0.5f, Nav.FeetHeight(Sim.World, p), p.Z + 0.5f) : null;
        _tell |= before != Route;
    }

    private static IEnumerable<KeyValuePair<Int3, float>> Values(Dictionary<Int3, int> costs, int points)
    {
        foreach (var (cell, cost) in costs) yield return new(cell, points > 0 ? 1 - cost / (float)points : 1);
    }

    /// <summary>The way an order to a cell would take, if there is one. Null as well while the search is not that far yet.</summary>
    private MoveRoute? FindRoute(Agent agent, Int3 goal, out bool later)
    {
        later = false;
        if (goal == agent.Cell || Conceals?.Invoke(goal) == true || Sim.OccupantOf(goal) is { } holder && holder != agent) return null;
        // To find that there is no way would take a search of everything within reach.
        if (!Nav.IsStandable(Sim.World, goal, wadeBonus: agent.WadeBonus)) return null;
        _search ??= Sim.SearchTurnRoutes(agent);
        long start = Stopwatch.GetTimestamp();
        while (!_search.Search(goal, Portion))
            if (Stopwatch.GetElapsedTime(start).TotalMilliseconds > BudgetMs)
            {
                later = true;
                return null;
            }
        RouteSearches++;
        return _search.To(goal);
    }
}
