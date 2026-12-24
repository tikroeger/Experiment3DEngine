namespace Sim;

/// <summary>What becomes of the things an agent carries when it leaves.</summary>
public enum CarriedThings
{
    /// <summary>They are put down where it stood, or as near to that as there is room.</summary>
    PutDown,
    /// <summary>They are removed from the world with it, contents included.</summary>
    Remove,
}

// Agents coming, going and being taken out for a while.
//
// Ids are given out once and in ascending order, and the list of agents is in order of id, so
// "the agents in the order they were added" is the same whoever has left in between.
//
// Every one of these may be called from a handler of any event and from a system. Each first
// changes all it has to change and then raises its events one after the other, so that a
// handler may do anything: have others leave, give orders, save, fail, or load a file, after
// which no more is raised or changed (World.LoadCount). A game loaded from a save made in such
// a handler is not told again of what had happened by then. Loops over
// the agents that raise events therefore look, after each agent, whether the list still has
// that agent where it was, and otherwise go on with the next higher id (IndexFrom).
public sealed partial class Simulation
{
    private int _nextAgentId;

    /// <summary>One more than the highest id ever given out.</summary>
    internal int NextAgentId => _nextAgentId;

    /// <summary>
    /// Raised when an agent has come into being, before <see cref="Spawn"/> returns: name and
    /// cell are set, everything else is still at its defaults. Not raised for agents a save brings; see <see cref="AgentsRestored"/>.
    /// </summary>
    public event Action<Agent>? AgentSpawned;

    /// <summary>
    /// Raised when an agent has left for good (<see cref="Despawn"/>). It is out of <see cref="Agents"/>,
    /// the turn order and the NPCs' minds by then, and has nothing in its hands.
    /// Not raised for agents dropped by loading a save; see <see cref="AgentsRestored"/>.
    /// </summary>
    public event Action<Agent>? AgentLeft;

    /// <summary>Raised when an agent was taken out (true) or brought back (false).</summary>
    public event Action<Agent, bool>? AgentTakenOut;

    public Agent Spawn(string name, Int3 cell)
    {
        ArgumentNullException.ThrowIfNull(name);
        var agent = new Agent { Id = checked(_nextAgentId++), Name = name };
        Place(agent, cell);
        _agents.Add(agent);
        AgentSpawned?.Invoke(agent);
        return agent;
    }

    /// <summary>The agent with an id, or null if there is none (any more).</summary>
    public Agent? AgentById(int id)
    {
        int i = IndexFrom(id);
        return i < _agents.Count && _agents[i].Id == id ? _agents[i] : null;
    }

    /// <summary>Position of the first agent whose id is at least <paramref name="id"/>; the number of agents if there is none.</summary>
    internal int IndexFrom(int id)
    {
        int low = 0, high = _agents.Count;
        while (low < high)
        {
            int mid = (low + high) >> 1;
            if (_agents[mid].Id < id) low = mid + 1; else high = mid;
        }
        return low;
    }

    /// <summary>
    /// Takes an agent out of the simulation for good. False if it is not in it (any more).
    ///
    /// Its orders end; what it carries is put down or removed, as <paramref name="carried"/>
    /// says; it leaves the running round, and if it was its turn, <see cref="TurnEnded"/> is
    /// raised for it and the next turn starts (from inside a handler of a turn event: once that
    /// is dealt with). NPCs forget it, its own brain goes with it, and of noises it made that
    /// are still waiting to be heard only those that matter without it are kept. Its id is not used again.
    /// </summary>
    public bool Despawn(Agent agent, CarriedThings carried = CarriedThings.PutDown)
    {
        if (agent.Gone || AgentById(agent.Id) != agent) return false;

        _npcs?.BeforeLeaving();
        // First everything that has to agree with everything else, so that a handler of what
        // is raised below finds (and may even save) a simulation without the agent.
        int loads = World.LoadCount;
        WorkOrder? job = null;
        bool itsTurn = false;
        var moved = new List<Entity>();
        var removed = new List<Entity>();
        List<List<(Agent Agent, WorkOrder Job, Reason Why)>> others = null!;
        World.InOneGo(() =>
        {
            int index = IndexFrom(agent.Id);
            _agents.RemoveAt(index);
            agent.Gone = true;
            job = DropOrders(agent);
            _movers?.Leave(agent);
            _falling?.Forget(agent);
            itsTurn = TakeFromRound(agent);
            _npcs?.AgentLeft(agent, index);
            _scenario?.AgentLeft(agent);
            if (carried == CarriedThings.PutDown) PutDownQuietly(agent, moved);
            else
                foreach (var item in World.Entities.HeldBy(agent).ToArray()) World.Entities.RemoveQuietly(item, removed);
            foreach (var item in removed) World.Entities.Now?.Invoke(World.Event.Removed, item, null); // the engine's books are part of it
            others = removed.ConvertAll(TakeOrdersFor);
        });
        if (World.LoadCount != loads) return true;
        TellFailed(agent, job, Reason.AgentAway);
        RaiseMoved(moved, loads);
        for (int i = 0; i < removed.Count && World.LoadCount == loads; i++)
        {
            World.Entities.RaiseRemoved(removed[i]);
            if (World.LoadCount == loads) TellFailed(others[i]);
        }
        if (itsTurn && World.LoadCount == loads) TurnEnded?.Invoke(agent);
        if (World.LoadCount == loads) AgentLeft?.Invoke(agent);
        if (World.LoadCount == loads) PassOn();
        return true;
    }

    /// <summary>
    /// Takes an agent out for the time being: knocked out, arrested, asleep, in a vehicle. It
    /// stays in <see cref="Agents"/> where it is and keeps what it carries (see
    /// <see cref="PutDownEverything"/>), but it takes no orders, gets no turns, holds no cell
    /// that others could want, and NPCs neither notice nor remember it; its own brain rests. If
    /// it was its turn, the turn passes on as with <see cref="Despawn"/>. False if it is out already or gone.
    /// </summary>
    public bool TakeOut(Agent agent)
    {
        if (!agent.Present || AgentById(agent.Id) != agent) return false;
        _npcs?.BeforeLeaving();
        agent.TakenOut = true;
        var job = DropOrders(agent);
        _movers?.Leave(agent);
        _falling?.Forget(agent);
        bool itsTurn = TakeFromRound(agent);
        _npcs?.AgentTakenOut(agent);
        int loads = World.LoadCount;
        TellFailed(agent, job, Reason.AgentAway);
        if (itsTurn && World.LoadCount == loads) TurnEnded?.Invoke(agent);
        if (World.LoadCount == loads) AgentTakenOut?.Invoke(agent, true);
        if (World.LoadCount == loads) PassOn();
        return true;
    }

    /// <summary>
    /// Ends <see cref="TakeOut"/>, where the agent is or on another cell. In turn-based mode
    /// it is in again from the next round; if nobody was left in the present one, that begins
    /// with the next <see cref="Step"/>. False if it was not taken out.
    /// </summary>
    public bool BringBack(Agent agent, Int3? cell = null)
    {
        if (agent.Gone || !agent.TakenOut) return false;
        agent.TakenOut = false;
        if (cell is { } c) Place(agent, c);
        else if (agent.X != agent.Cell.X + 0.5 || agent.Z != agent.Cell.Z + 0.5)
        {
            // Taken out between two cells: it goes to the middle of its own first.
            agent.Walk(new List<Int3> { agent.Cell });
            agent.Goal = agent.Cell;
            agent.FreeMove = true;
        }
        AgentTakenOut?.Invoke(agent, false);
        return true;
    }

    /// <summary>Whatever the agent was doing is over, at once and in the middle of a step. Returns the job it had.</summary>
    private static WorkOrder? DropOrders(Agent agent)
    {
        agent.Walk(null);
        agent.Held = 0;
        agent.Goal = null;
        return TakeWork(agent, Reason.AgentAway);
    }

    /// <summary>
    /// Puts down all an agent carries, free of charge and whatever state it is in: on the cell
    /// it stands in, and things that block movement on the nearest cell with room for them that
    /// nobody is in. What fits nowhere near is left nowhere (<see cref="EntityPlacement.None"/>), not lost.
    /// </summary>
    public void PutDownEverything(Agent agent)
    {
        int loads = World.LoadCount;
        var moved = new List<Entity>();
        World.InOneGo(() => PutDownQuietly(agent, moved));
        RaiseMoved(moved, loads);
    }

    private void PutDownQuietly(Agent agent, List<Entity> moved)
    {
        foreach (var item in World.Entities.HeldBy(agent).ToArray())
        {
            PutDownNear(agent, item);
            World.Entities.Now?.Invoke(World.Event.Moved, item, null);
            moved.Add(item);
        }
    }

    private void RaiseMoved(List<Entity> moved, int loads)
    {
        foreach (var item in moved)
            if (World.LoadCount == loads && item.Alive) World.Entities.RaiseMoved(item);
    }

    private void PutDownNear(Agent agent, Entity item)
    {
        var store = World.Entities;
        bool bulky = item.Def.BlocksMovement && !item.Def.FaceMounted;
        if (!bulky && store.PlaceInCells(item, agent.Cell, 0, quiet: true)) return;

        var cells = new List<Int3>();
        var start = Nav.IsStandable(World, agent.Cell, wadeBonus: agent.WadeBonus) ? agent.Cell : Nav.SnapToStandable(World, agent.Cell, wadeBonus: agent.WadeBonus);
        if (start is { } from)
            foreach (var spot in Nav.NearbyStandable(World, from, 64, agent.WadeBonus))
            {
                if (bulky)
                {
                    cells.Clear();
                    EntityStore.Footprint(item.Def, spot, 0, cells);
                    if (cells.Exists(BodyIn)) continue; // the rule for building something there
                }
                if (store.PlaceInCells(item, spot, 0, quiet: true)) return;
            }
        store.Unplace(item, quiet: true);
    }
}
