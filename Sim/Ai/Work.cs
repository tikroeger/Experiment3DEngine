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
    // The target of an Interact job and the item to use, by id (-1: none). By id and not by
    // object, so that a job whose thing has been used up or taken away is the same before
    // and after a save: the brain never has to ask whether the thing still exists to say what it was doing.
    private int _workEntity = -1, _workWith = -1;
    private string _workVerb = "";
    // Was a job asked for in the think under way? Only lives for the length of a think.
    private bool _workAsked;

    private void DropFinishedWork()
    {
        if (_work == WorkKind.Interact && _workStarted && _workProgress && Agent.Work == null) CancelWork();
    }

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
        _workAsked = true;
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

        if (agent.ShovelTarget == cell) return agent.Working ? WorkStatus.Working : WorkStatus.Moving;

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
                return agent.Working ? WorkStatus.Working : WorkStatus.Moving;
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

    /// <summary>The entity this brain has its agent doing something to (or heading for, or waiting to), if any and if it still exists.</summary>
    public Entity? InteractTarget => _work == WorkKind.Interact ? World.Entities.Get(_workEntity) : null;

    /// <summary>
    /// Asks to do something to an entity — open a door, pull a lever, take a thing — and says
    /// how that is going; called at every think like <see cref="Shovel"/>. The agent walks to
    /// the nearest spot within reach and spends the verb's time (<see cref="Simulation.OrderInteract"/>);
    /// the path search is rationed like any other in real time, and in turn-based mode the
    /// order is given at once on the NPC's own turn.
    ///
    /// <see cref="WorkStatus.Done"/> is reported once, when the verb has been carried out —
    /// also when carrying it out used up the entity or the item — and the job is over then;
    /// asking again asks for it again, so a behaviour looks at the entity (is the door open?)
    /// before it asks. <see cref="WorkStatus.Failed"/> means the entity or the item is gone or
    /// there is no such verb (then nothing is kept of the request), or it cannot be reached
    /// or refused (locked, already so; tried again after a pause).
    ///
    /// What a behaviour must do: ask at every think (every <c>Update</c>) from the first
    /// request until it is told <see cref="WorkStatus.Done"/> or gives the job up. A think in
    /// which nobody asks is taken as giving it up: a job under way is left to finish, but
    /// its "done" is then nobody's and is dropped, so that it is not handed to a later
    /// request for the same thing. A behaviour that asks only now and then will therefore
    /// miss the answer and have the verb carried out again; one that must pause looks at the
    /// entity itself before it asks again.
    /// </summary>
    public WorkStatus Interact(Entity target, string verb, Entity? with = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(verb);
        _workAsked = true;
        var agent = Agent;
        int withId = with?.Id ?? -1;
        if (_work != WorkKind.Interact || _workEntity != target.Id || _workVerb != verb || _workWith != withId)
        {
            Stop();
            // A request that cannot be: nothing of it is kept, so nothing saved names a thing that is not there.
            if (!Usable(target, verb, with)) return WorkStatus.Failed;
            _work = WorkKind.Interact;
            _workEntity = target.Id;
            _workVerb = verb;
            _workWith = withId;
        }
        else if (_moveGoal != null || _besideTarget != null)
        {
            CancelMove();
            _besideTarget = null;
        }

        if (agent.InteractTarget == target && agent.InteractVerb == verb) return agent.Working ? WorkStatus.Working : WorkStatus.Moving;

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
        if (!Usable(target, verb, with))
        {
            CancelWork(); // gone since it was asked for
            return WorkStatus.Failed;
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
            if (Sim.OrderInteract(agent, target, verb, with))
            {
                _workStarted = true;
                _workProgress = false;
                return agent.Working ? WorkStatus.Working : WorkStatus.Moving;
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

    /// <summary>Is there such a thing, such a verb and, if one is named, such an item in this world now?</summary>
    private bool Usable(Entity target, string verb, Entity? with) =>
        target.Alive && World.Entities.Get(target.Id) == target && target.Def.Verb(verb) != null
        && (with == null || (with.Alive && World.Entities.Get(with.Id) == with));

    /// <summary>
    /// This brain's agent carried out a verb: if that was the job, it is done. Told before the
    /// brain is next asked, so it holds also when the verb used up its target or its item.
    /// </summary>
    internal void NoteInteracted(Entity target, string verb)
    {
        if (_work == WorkKind.Interact && _workStarted && _workEntity == target.Id && _workVerb == verb) _workProgress = true;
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
                // Never carried out without the item it was asked with.
                var item = _workWith >= 0 ? World.Entities.Get(_workWith) : null;
                int loads = World.LoadCount;
                bool accepted;
                try { accepted = World.Entities.Get(_workEntity) is { } entity && (_workWith < 0 || item != null) && Sim.OrderInteract(Agent, entity, _workVerb, item); }
                catch when (World.LoadCount == loads) // the game's own terms for the verb
                {
                    _workFailed = true;
                    _workFailedAt = Director.Clock;
                    throw;
                }
                if (World.LoadCount != loads) break;
                if (accepted)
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
        _workEntity = _workWith = -1;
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
        if (Sim.UnderWayTo(Agent) != null || Agent.Work != null) Sim.Stop(Agent);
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
        using var telling = Sim.World.Telling(); // Exit is the game's code
        int epoch = ++_epoch; // whoever is in the middle of thinking with this brain stops there
        var old = Current;
        Current = null; // before its Exit is called, which may reset again
        old?.Exit(this);
        // An Exit that loaded a file or reset the brain itself has left nothing for this call to do.
        if (Removed || _epoch != epoch) return;
        Stop();
        RestoreGait();
        for (int i = 0; i < _behaviours.Count; i++) _behaviours[i] = Archetype.Behaviours[i].Instantiate();

        _percepts.Clear();
        Threat = null;
        Interest = null;
        _besideRejected = 0;
        _besideRetryAt = 0;
        ForgetKnowledge();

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
        int epoch = _epoch;
        using var telling = Sim.World.Telling();
        for (int i = 0; i < _behaviours.Count; i++)
        {
            _behaviours[i].Relocated(this);
            if (Removed || _epoch != epoch) return; // reset or removed by the behaviour's own code: nothing is left to tell
        }
    }

    /// <summary>Stops working and forgets the job, if this brain had ordered one. A walk that is not part of a job goes on.</summary>
    public void StopWorking()
    {
        bool mine = _work != WorkKind.None;
        CancelWork();
        if (mine && Agent.Work != null) Sim.Stop(Agent);
    }
}
