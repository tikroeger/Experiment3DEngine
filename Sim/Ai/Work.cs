namespace Sim.Ai;

/// <summary>What became of a request to work on a cell.</summary>
public enum WorkStatus
{
    /// <summary>There is nothing (left) to do there.</summary>
    Done,
    /// <summary>At it.</summary>
    Working,
    /// <summary>On the way to where the work can be done from.</summary>
    Moving,
    /// <summary>Not begun yet: waiting for a path search, or (turn-based) for the NPC's turn or its action points.</summary>
    Pending,
    /// <summary>Cannot be done: no way to a spot beside the cell, nowhere to put what is dug, or the agent may not work. Tried again after a pause.</summary>
    Failed,
}

/// <summary>The kinds of work a brain can have its agent do. Saved by number: add at the end.</summary>
internal enum WorkKind : byte
{
    None,
    Shovel,
    Interact,
    // A further kind of job goes here, with its target among the brain's work fields (saved
    // in NpcState.cs), a method like Shovel and Interact returning a WorkStatus, and a case
    // in ExecuteWork.
}

// Work as something a brain does. A behaviour asks through the brain — brain.Shovel(cell) —
// at every think, as it does for walking with MoveTo, and reads a status back. Because the
// brain knows what it ordered, it can undo it: whenever the running behaviour changes, the
// brain stops both the walk and the work the previous one had asked for.
public sealed partial class NpcBrain
{
    private WorkKind _work;
    private Int3 _workCell;
    private bool _workStarted, _workProgress, _workFailed;
    internal bool WorkPending;
    private long _workFailedAt;
    private Entity? _workEntity, _workWith;
    private string _workVerb = "";

    /// <summary>The cell this brain has its agent working on (or heading for, or waiting to), if any.</summary>
    public Int3? WorkTarget => _work == WorkKind.None ? null : _workCell;

    /// <summary>
    /// Asks to clear the snow or sand out of a cell and says how that is going. Meant to be
    /// called at every think for as long as the NPC should be at it, like <see cref="MoveTo"/>:
    /// repeating the request costs nothing. The agent walks to the nearest spot beside the
    /// cell and throws scoop by scoop (<see cref="Simulation.OrderShovel"/>); the path search
    /// that takes is rationed by the director like any other in real time, and in turn-based
    /// mode the order is given at once on the NPC's own turn.
    ///
    /// <see cref="WorkStatus.Done"/> means the cell holds nothing to shovel (any more). Asking
    /// for another cell, walking somewhere (<see cref="MoveTo"/>) or a change of behaviour ends the work.
    /// </summary>
    public WorkStatus Shovel(Int3 cell)
    {
        var agent = Agent;
        if (_work != WorkKind.Shovel || _workCell != cell)
        {
            Stop();
            _work = WorkKind.Shovel;
            _workCell = cell;
        }
        else if (_moveGoal != null || _besideTarget != null)
        {
            CancelMove();
            _besideTarget = null;
        }

        if (agent.ShovelTarget == cell) return agent.Moving ? WorkStatus.Moving : WorkStatus.Working;

        if (!HoldsLooseFill(cell))
        {
            CancelWork();
            return WorkStatus.Done;
        }

        if (_workStarted)
        {
            // The order ended with something still in the cell. If scoops were thrown, more has
            // slid in since: carry on. If none was, it could not be done from there at all.
            _workStarted = false;
            if (!_workProgress)
            {
                _workFailed = true;
                _workFailedAt = Director.Clock;
            }
        }

        bool turns = Sim.Mode == TimeMode.TurnBased;
        if (_workFailed)
        {
            if (!turns && Director.Clock - _workFailedAt < NpcDirector.RetryTicks) return WorkStatus.Failed;
            _workFailed = false;
        }

        if (turns)
        {
            if (Sim.ActiveAgent != agent) return WorkStatus.Pending;
            Director.PathSearches++;
            if (Sim.OrderShovel(agent, cell))
            {
                _workStarted = true;
                _workProgress = false;
                return agent.Moving ? WorkStatus.Moving : WorkStatus.Working;
            }
            // Refused: out of reach for the points left. With a full allowance that means not at all.
            return agent.ActionPoints < agent.MaxActionPoints ? WorkStatus.Pending : WorkStatus.Failed;
        }

        // Finding the way there is a path search like any other: it waits its turn in the
        // director's queue and counts against the tick's budget.
        if (!WorkPending)
        {
            WorkPending = true;
            Director.QueueMove(this);
        }
        return WorkStatus.Pending;
    }

    /// <summary>The entity this brain has its agent doing something to (or heading for, or waiting to), if any.</summary>
    public Entity? InteractTarget => _work == WorkKind.Interact ? _workEntity : null;

    /// <summary>
    /// Asks to do something to an entity — open a door, pull a lever, take a thing — and says
    /// how that is going; called at every think like <see cref="Shovel"/>. The agent walks to
    /// the nearest spot within reach and spends the verb's time (<see cref="Simulation.OrderInteract"/>);
    /// the path search is rationed like any other in real time, and in turn-based mode the
    /// order is given at once on the NPC's own turn.
    ///
    /// <see cref="WorkStatus.Done"/> is reported once, when the verb has been carried out; the
    /// job is over then, and asking again asks for it again — so a behaviour looks at the
    /// entity (is the door open?) before it asks. <see cref="WorkStatus.Failed"/> means the
    /// entity is gone or has no such verb, cannot be reached, or refused (locked, already so).
    /// </summary>
    public WorkStatus Interact(Entity target, string verb, Entity? with = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(verb);
        var agent = Agent;
        if (_work != WorkKind.Interact || _workEntity != target || _workVerb != verb || _workWith != with)
        {
            Stop();
            _work = WorkKind.Interact;
            _workEntity = target;
            _workVerb = verb;
            _workWith = with;
        }
        else if (_moveGoal != null || _besideTarget != null)
        {
            CancelMove();
            _besideTarget = null;
        }

        if (agent.InteractTarget == target && agent.InteractVerb == verb) return agent.Moving ? WorkStatus.Moving : WorkStatus.Working;

        if (_workStarted)
        {
            // The order is over: either the verb was carried out, or it came to nothing.
            if (_workProgress)
            {
                CancelWork();
                return WorkStatus.Done;
            }
            _workStarted = false;
            _workFailed = true;
            _workFailedAt = Director.Clock;
        }
        if (!target.Alive || target.Def.Verb(verb) == null) return WorkStatus.Failed;

        bool turns = Sim.Mode == TimeMode.TurnBased;
        if (_workFailed)
        {
            if (!turns && Director.Clock - _workFailedAt < NpcDirector.RetryTicks) return WorkStatus.Failed;
            _workFailed = false;
        }
        if (turns)
        {
            if (Sim.ActiveAgent != agent) return WorkStatus.Pending;
            Director.PathSearches++;
            if (Sim.OrderInteract(agent, target, verb, with))
            {
                _workStarted = true;
                _workProgress = false;
                return agent.Moving ? WorkStatus.Moving : WorkStatus.Working;
            }
            return agent.ActionPoints < agent.MaxActionPoints ? WorkStatus.Pending : WorkStatus.Failed;
        }
        if (!WorkPending)
        {
            WorkPending = true;
            Director.QueueMove(this);
        }
        return WorkStatus.Pending;
    }

    /// <summary>This brain's agent carried out a verb: if that was the job, it is done.</summary>
    internal void NoteInteracted(Entity target, string verb)
    {
        if (_work == WorkKind.Interact && _workStarted && _workEntity == target && _workVerb == verb) _workProgress = true;
    }

    internal void EntityGone(Entity entity)
    {
        if (_work == WorkKind.Interact && (_workEntity == entity || _workWith == entity)) CancelWork();
    }

    /// <summary>Does a cell hold snow, sand or the like — something <see cref="Shovel"/> could move?</summary>
    public bool HoldsLooseFill(Int3 cell)
    {
        var (material, amount) = World.GetFill(cell);
        return amount != 0 && World.Materials[material].Kind == MaterialKind.Granular;
    }

    /// <summary>Carries out the work asked for; called by the director within its path budget.</summary>
    internal void ExecuteWork()
    {
        WorkPending = false;
        switch (_work)
        {
            case WorkKind.Shovel:
                if (Sim.OrderShovel(Agent, _workCell))
                {
                    _workStarted = true;
                    _workProgress = false;
                }
                else
                {
                    _workFailed = true;
                    _workFailedAt = Director.Clock;
                }
                break;
            case WorkKind.Interact:
                if (_workEntity is { Alive: true } entity && Sim.OrderInteract(Agent, entity, _workVerb, _workWith is { Alive: true } ? _workWith : null))
                {
                    _workStarted = true;
                    _workProgress = false;
                }
                else
                {
                    _workFailed = true;
                    _workFailedAt = Director.Clock;
                }
                break;
        }
    }

    /// <summary>A scoop was thrown by this brain's agent: the work it ordered is getting somewhere.</summary>
    internal void NoteScoop()
    {
        if (_work == WorkKind.Shovel && _workStarted) _workProgress = true;
    }

    /// <summary>Forgets the work asked for, without touching what the agent is doing.</summary>
    internal void CancelWork()
    {
        _work = WorkKind.None;
        _workCell = default;
        _workEntity = _workWith = null;
        _workVerb = "";
        WorkPending = false;
        _workStarted = _workProgress = _workFailed = false;
        _workFailedAt = 0;
    }

    /// <summary>Drops whatever this brain has asked for and not yet begun: a walk, a job.</summary>
    internal void CancelRequests()
    {
        CancelMove();
        WorkPending = false;
    }

    /// <summary>
    /// Stops whatever the agent is doing — walking (after the step in progress) and working —
    /// and drops every request. The brain does this itself whenever it switches behaviour.
    /// </summary>
    public void Stop()
    {
        CancelMove();
        _besideTarget = null;
        CancelWork();
        if (Agent.Moving || Agent.Work != null) Sim.Stop(Agent);
    }

    /// <summary>
    /// Makes the NPC as it was when it was added: nothing perceived, no interest, calm, no
    /// behaviour running and every behaviour's own state fresh (so <see cref="Behaviour{T}"/>
    /// returns new objects afterwards), whatever it had ordered or asked for stopped and
    /// dropped, walking again if a behaviour had it in another gait, and nothing noticed about
    /// its expectations. What it was given stays: archetype, <see cref="Parameters"/>,
    /// <see cref="Control"/>, the expectations themselves. <see cref="NpcDirector.BehaviourChanged"/>
    /// and <see cref="NpcDirector.AlertChanged"/> are raised if those change; enemies are dropped
    /// without <see cref="NpcDirector.GaveUp"/>. For a new day, a respawn, the end of a scene.
    /// </summary>
    public void Reset()
    {
        var old = Current;
        old?.Exit(this);
        Stop();
        RestoreGait();
        Current = null;
        for (int i = 0; i < _behaviours.Count; i++) _behaviours[i] = Archetype.Behaviours[i].Instantiate();

        _percepts.Clear();
        Threat = null;
        Interest = null;
        _besideRejected = 0;
        _besideRetryAt = 0;
        _noticedBefore.Clear();
        foreach (var e in _expectations) e.Noticed = false;

        if (old != null) Director.RaiseBehaviourChanged(Agent, old, null);
        if (!Removed) Director.RefreshAlert(this);
    }

    /// <summary>
    /// The agent was put somewhere else at once. Requests and memories that were about getting
    /// from where it stood are dropped — a walk or job asked for, the sides of a target that
    /// proved closed — and every behaviour is told (<see cref="Behaviour.Relocated"/>). What
    /// it perceives is brought up to date at its next look.
    /// </summary>
    internal void Teleported()
    {
        CancelMove();
        CancelWork();
        _besideTarget = null;
        _besideRejected = 0;
        _besideRetryAt = 0;
        foreach (var b in _behaviours) b.Relocated(this);
    }

    /// <summary>Stops working and forgets the job, if this brain had ordered one. A walk that is not part of a job goes on.</summary>
    public void StopWorking()
    {
        bool mine = _work != WorkKind.None;
        CancelWork();
        if (mine && Agent.Work != null) Sim.Stop(Agent);
    }
}
