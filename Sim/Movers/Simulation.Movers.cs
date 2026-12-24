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
    public MoverSim Movers => _movers ??= new MoverSim(this);

    /// <summary>
    /// Falling of agents and entities that have lost what they stood on. Switched on by
    /// <see cref="FallSim.Enabled"/>, and by adding the first mover.
    /// </summary>
    public FallSim Falls => _falling ??= new FallSim(this);

    /// <summary><see cref="Movers"/> if there are any yet, without making them.</summary>
    internal MoverSim? MoversIfAny => _movers;
    internal FallSim? FallingIfAny => _falling;

    /// <summary>
    /// Called at the end of the constructor. The blocks have owners from the start, so that a
    /// damaged one fails the load before anything is touched, but are written only once there
    /// is something to write.
    /// </summary>
    private void AttachMovers()
    {
        World.Reloaded += () =>
        {
            // The file's own block follows, if it has one. Until then nothing moves and nothing falls.
            _movers?.Reset();
            _falling?.Reset();
        };
        World.AttachStateIfUsed(FallSim.StateKey, FallSim.StateVersion, () => _falling is { Used: true },
            w => _falling!.Save(w), (r, version) => FallSim.Prepare(this, r));
        World.AttachStateIfUsed(MoverSim.StateKey, MoverSim.StateVersion, () => _movers is { Used: true },
            w => _movers!.Save(w), (r, version) => MoverSim.Prepare(this, r));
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
