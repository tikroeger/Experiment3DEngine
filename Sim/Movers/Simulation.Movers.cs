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
    public Int3? UnderWayTo(Agent agent) => _movers?.GoalOf(agent) ?? (agent.Path != null ? agent.Goal : null);

    /// <summary>
    /// Where the feet of an agent are for seeing and hearing. For one who rides on a mover on its
    /// way this is the middle of the cell it counts as being in, up to half a cell from where it is
    /// drawn: the walls of the body, too, block sight at the nearest cells, and only so does
    /// a cabin hide who is in it, and from them what is outside, over the whole ride.
    /// </summary>
    public Vec3d FeetOf(Agent agent) =>
        _movers?.Riding(agent) is { } y ? new Vec3d(agent.Cell.X + 0.5, y, agent.Cell.Z + 0.5) : new Vec3d(agent.X, agent.Y, agent.Z);

    /// <summary>The eyes that go with <see cref="FeetOf"/>.</summary>
    public Vec3d EyesOf(Agent agent) => FeetOf(agent) is var f ? new Vec3d(f.X, f.Y + (IsCrawling(agent) ? LowEyes : Perception.EyeHeight), f.Z) : default;

    /// <summary>An agent that is there: not gone, and not taken out for the time being.</summary>
    internal Agent? MoverAgent(int id) => AgentById(id) is { TakenOut: false } a ? a : null;

    /// <summary>Goes by the rules of turns.</summary>
    internal bool TakesTurnsNow(Agent agent) => InTurns(agent);

    /// <summary>The agent whose turn it is, once that has been told and unless its end is already asked for.</summary>
    internal Agent? AgentWithTurn => _turnOpen && _queuedEndTurns == 0 ? ActiveAgent : null;

    /// <summary>In turns: as far towards a cell as the points go. Ends on no cell another holds, and stays where it is if there is no such step. Null if there is no way.</summary>
    internal (List<Int3> Path, List<int> Costs)? WalkInTurn(Agent agent, Int3 start, Int3 to)
    {
        if (to == start) return (new List<Int3> { start }, new List<int> { 0 });
        return PlanTurn(agent, start, to, agent.ActionPoints, out _, near: true);
    }

    /// <summary>Sets out on what <see cref="WalkInTurn"/> has found.</summary>
    internal void WalkOnInTurn(Agent agent, List<Int3> path, List<int> costs) => FollowTurn(agent, path, costs);

    /// <summary>In turns: onto a lift or off it, which costs nothing.</summary>
    internal void SendFree(Agent agent, List<Int3> path)
    {
        Follow(agent, path);
        agent.FreeMove = true;
    }

    /// <summary>
    /// An agent in its turn goes on with a trip, to its goal or its job: what it can walk now, or the next ride. Neither if it is
    /// there and can begin. A walk of one cell means that the points do not even reach for a step, or for the work. Moves nobody.
    /// </summary>
    internal Reason GoOnInTurn(Agent agent, Int3 goal, WorkOrder? job, out (List<Int3> Path, List<int> Costs)? walk, out Int3 to, out MoverSim.TurnTrip? trip)
    {
        (walk, to, trip) = (null, goal, null);
        var goals = new List<Int3> { goal };
        JobDef? def = null;
        if (job != null)
        {
            def = Jobs.Find(job.Name);
            if (def == null) return Reason.UnknownJob;
            if (SomethingMissing(agent, job, def) is { IsNone: false } missing) return missing;
            if (DoneAnywhere(agent, job, def)) goals = new List<Int3> { agent.Cell };
            else goals = SpotsOf(agent, job);
            if (agent.Work != job) return Reason.Cancelled;
            if (goals.Count == 0) return Reason.OutOfReach;
        }
        var standing = StandingOf(agent);
        if (goals.RemoveAll(c => c != standing.Start && IsOccupied(c, agent)) > 0 && goals.Count == 0) return Reason.Occupied;
        var reached = goals.Contains(standing.Start) ? standing.Start
            : TurnSearch(standing.Start, int.MaxValue, goals.FindAll(c => Nav.IsStandable(World, c, wadeBonus: agent.WadeBonus, mover: agent)) is { Count: > 0 } some ? some : new List<Int3> { standing.Start }, agent.WadeBonus, agent).Reached;
        if (reached is { } there && goals.Contains(there))
        {
            if (there == standing.Start)
            {
                if (job == null) return After(agent, standing, Reason.None);
                int points = PointsFor(agent, job, def!);
                if (points > agent.MaxActionPoints && points > agent.ActionPoints) return After(agent, standing, Reason.NotEnoughPoints);
                if (points <= agent.ActionPoints) return After(agent, standing, Reason.None);
            }
            to = there;
            walk = WalkInTurn(agent, standing.Start, there);
            return After(agent, standing, walk == null ? Reason.Unreachable : Reason.None);
        }
        var changed = After(agent, standing, Reason.None);
        if (!changed.IsNone) return changed;
        trip = _movers!.RideInTurn(agent, goals, out var why);
        return why;
    }

    // Jobs that movers and falls have put an end to in the middle of their step. Told with
    // their other news, when the step is complete. A save between two of them holds the rest, as
    // the block "simulation.endedjobs". Never one of an agent or for a thing that is gone: the
    // first is news of nobody, and the second is told with the end of the thing.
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
            if (!_endedJobs.TryDequeue(out var ended)) break; // fewer now than there were
            TellFailed(ended.Agent, ended.Job, Reason.Cancelled);
            if (World.LoadCount != loads) return false;
        }
        return true;
    }

    internal bool AnyEndedJobs => _endedJobs.Count > 0;

    /// <summary>Takes out those that are for something that is being removed, or of an agent that leaves.</summary>
    private List<WorkOrderOf> TakeEndedJobs(Func<Agent, WorkOrder, bool> which)
    {
        var taken = new List<WorkOrderOf>();
        for (int n = _endedJobs.Count; n > 0; n--)
        {
            var one = _endedJobs.Dequeue();
            if (which(one.Agent, one.Job)) taken.Add(new(one.Agent, one.Job));
            else _endedJobs.Enqueue(one);
        }
        return taken;
    }

    private readonly record struct WorkOrderOf(Agent Agent, WorkOrder Job);

    private const string EndedJobsKey = "simulation.endedjobs";

    private void AttachEndedJobs() => World.AttachOptionalState(EndedJobsKey, AgentStateVersion, // jobs are written as the agents' block writes them
        w =>
        {
            if (_endedJobs.Count == 0) return;
            w.Write(_endedJobs.Count);
            foreach (var (agent, job) in _endedJobs) { w.Write(agent.Id); WriteJob(w, job, AgentStateVersion); }
        },
        (r, version) =>
        {
            var jobs = new List<(int Agent, SavedJob Job)>();
            for (int n = ReadCount(r, 1); n > 0; n--)
            {
                int id = r.ReadInt32();
                if (id < 0 || ReadJob(r, version) is not { } job) throw Damaged("a job that has ended");
                jobs.Add((id, job));
            }
            // The agents and entities are in place by now: their keys come first.
            return () =>
            {
                foreach (var (id, saved) in jobs)
                    if (AgentById(id) is { } agent && saved.Restore(World.Entities) is { } job) _endedJobs.Enqueue((agent, job));
            };
        });

    /// <summary>The agent stops on the cell it is stepping onto.</summary>
    internal void CutToStep(Agent agent)
    {
        EndWait(agent);
        agent.FinishStep();
    }

    /// <summary>An agent in the middle of its cell stays there: the step it was about to take is off.</summary>
    internal static void StayPut(Agent agent)
    {
        agent.Held = 0;
        agent.Walk(null);
        agent.Goal = agent.Cell;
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
}
