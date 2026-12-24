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

    /// <summary>
    /// Where an agent is going, whatever part of the way it is on: also while it waits for a
    /// lift or rides on it, when <see cref="Agent.Moving"/> is false and <see cref="Agent.Goal"/>
    /// at most the stop. Null if it is under way to nowhere.
    /// </summary>
    public Int3? UnderWayTo(Agent agent) => _movers?.TripOf(agent)?.Goal ?? (agent.Path != null ? agent.Goal : null);

    /// <summary>
    /// Where the feet of an agent are for seeing and hearing. For one who rides on a mover on its
    /// way this is the middle of the cell it counts as being in, up to half a cell from where it is
    /// drawn: the walls of the body, too, block sight at the nearest cells, and only so does
    /// a cabin hide who is in it, and from them what is outside, over the whole ride.
    /// </summary>
    public Vec3d FeetOf(Agent agent) =>
        _movers?.Riding(agent) is { } y ? new Vec3d(agent.Cell.X + 0.5, y, agent.Cell.Z + 0.5) : new Vec3d(agent.X, agent.Y, agent.Z);

    /// <summary>The eyes that go with <see cref="FeetOf"/>.</summary>
    public Vec3d EyesOf(Agent agent) => FeetOf(agent) is var f ? new Vec3d(f.X, f.Y + Perception.EyeHeight, f.Z) : default;

    /// <summary>An agent that is there: not gone, and not taken out for the time being.</summary>
    internal Agent? MoverAgent(int id) => AgentById(id) is { TakenOut: false } a ? a : null;

    /// <summary>Goes by the rules of turns, under which nobody waits for a lift.</summary>
    internal bool TakesTurnsNow(Agent agent) => InTurns(agent);

    // Jobs that movers and falls have put an end to in the middle of their step. Told with
    // their other news, when the step is complete.
    private readonly Queue<(Agent Agent, WorkOrder Job)> _endedJobs = new();

    internal void EndJobQuietly(Agent agent)
    {
        if (TakeWork(agent, Reason.Cancelled) is { } job) _endedJobs.Enqueue((agent, job));
    }

    /// <summary>False if a handler loaded a file.</summary>
    internal bool TellEndedJobs()
    {
        int loads = World.LoadCount;
        for (int n = _endedJobs.Count; n > 0; n--)
        {
            var (agent, job) = _endedJobs.Dequeue();
            TellFailed(agent, job, Reason.Cancelled);
            if (World.LoadCount != loads) return false;
        }
        return true;
    }

    /// <summary>The agent stops on the cell it is stepping onto.</summary>
    internal void CutToStep(Agent agent)
    {
        EndWait(agent);
        agent.FinishStep();
    }

    /// <summary>The agent walks to a cell beside it, or to the middle of its own, whatever it was doing; it costs nothing.</summary>
    internal void ForceStep(Agent agent, Int3 to)
    {
        EndJobQuietly(agent);
        agent.Held = 0;
        agent.FreeMove = true;
        agent.Walk(new List<Int3> { to });
        agent.Goal = to;
    }

    internal void DropPath(Agent agent)
    {
        EndJobQuietly(agent);
        agent.Held = 0;
        agent.Walk(null);
        agent.Goal = null;
    }

    internal void Centre(Agent agent) => Place(agent, agent.Cell);

    internal void SendAlong(Agent agent, List<Int3> path) => Follow(agent, path);

    /// <summary>Ends an order without telling: no further than to the end of the step it is on.</summary>
    internal void HaltQuietly(Agent agent) => StopWalking(agent);

    /// <summary>The same order once more, by the ways there are now. Raises nothing: an agent on a trip has no job it could end.</summary>
    internal OrderResult MoveAgain(Agent agent, Int3 goal) => MoveQuietly(agent, goal, 20000, out _);

    internal Int3 RouteStartOf(Agent agent) => RouteStart(agent);
}
