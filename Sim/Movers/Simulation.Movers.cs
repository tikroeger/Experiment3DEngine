namespace Sim;

public sealed partial class Simulation
{
    private MoverSim? _movers;
    private FallSim? _falling;

    /// <summary>
    /// Lifts, platforms, sliding blocks, trapdoors and vehicles. Made at first use; a game
    /// without any pays nothing, and its saves hold nothing about them. Saved with the world:
    /// loading a file that has movers brings them back, moving on, without the game doing anything.
    /// </summary>
    public MoverSim Movers => _movers ?? CreateMovers();

    /// <summary>
    /// Falling of agents and entities that have lost what they stood on. Switched on by
    /// <see cref="FallSim.Enabled"/>, and by adding the first mover.
    /// </summary>
    public FallSim Falls => _falling ?? CreateFalls();

    /// <summary><see cref="Movers"/> if there are any yet, without making them.</summary>
    internal MoverSim? MoversIfAny => _movers;
    internal FallSim? FallingIfAny => _falling;

    // As with every system of the engine that exists on demand (see Simulation.OnDemand.cs), a
    // file that holds the block creates it, and its place in the step does not depend on when.
    // Unlike others, movers and falling write a block only once there is something in it.

    private MoverSim CreateMovers()
    {
        _movers = new MoverSim(this);
        AddEngineSystem(MoverSim.SystemName, StepPhase.AfterAgents, MoverSim.SystemOrder, rank: 0, _movers.Step);
        _movers.Attach();
        return _movers;
    }

    private FallSim CreateFalls()
    {
        _falling = new FallSim(this);
        AddEngineSystem(FallSim.SystemName, StepPhase.AfterAgents, FallSim.SystemOrder, rank: 0, _falling.Step);
        _falling.Attach();
        return _falling;
    }

    // ---- what movers and falling do to agents ----

    internal Agent? MoverAgent(int id)
    {
        if (id >= 0 && id < _agents.Count && _agents[id].Id == id) return _agents[id];
        foreach (var a in _agents) if (a.Id == id) return a;
        return null;
    }

    /// <summary>The agent stops on the cell it is stepping onto.</summary>
    internal void CutToStep(Agent agent)
    {
        agent.StepCosts = null;
        FinishStep(agent);
    }

    /// <summary>The agent walks to a cell beside it, or to the middle of its own, whatever it was doing; it costs nothing.</summary>
    internal void ForceStep(Agent agent, Int3 to)
    {
        agent.Work = null;
        agent.StepCosts = null;
        agent.FreeMove = true;
        agent.Path = new List<Int3> { to };
        agent.Next = 0;
        agent.Goal = to;
    }

    internal void DropPath(Agent agent)
    {
        agent.Path = null;
        agent.StepCosts = null;
        agent.Goal = null;
        agent.Work = null;
    }

    internal void Centre(Agent agent) => Place(agent, agent.Cell);

    internal void SendAlong(Agent agent, List<Int3> path)
    {
        agent.Work = null;
        Follow(agent, path);
    }

    internal Int3 RouteStartOf(Agent agent) => RouteStart(agent);
}

public sealed partial class World
{
    private readonly Dictionary<string, Func<bool>> _stateUsed = new();

    /// <summary>As <see cref="AttachState(string, int, Action{BinaryWriter}, Func{BinaryReader, int, Action})"/>, for a block that is left out of the file while its owner has nothing to say.</summary>
    internal void AttachStateIfUsed(string key, int version, Func<bool> used, Action<BinaryWriter> save, Func<BinaryReader, int, Action> prepare)
    {
        AttachState(key, version, save, prepare);
        _stateUsed[key] = used;
    }

    private bool StateUsed(string key) => !_stateUsed.TryGetValue(key, out var used) || used();
}
