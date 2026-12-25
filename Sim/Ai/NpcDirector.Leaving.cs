namespace Sim.Ai;

// What agents leaving the simulation, or being taken out of it for a while, mean for the
// NPCs. Called by the simulation (Simulation.Despawn, TakeOut, loading), never by a game.
//
// Whoever leaves takes its brain along, and nobody remembers it: percepts of it go, without
// GaveUp being raised, and what behaviours were keeping about it is cleared, so that a game
// that went on and one that was loaded are the same. A place somebody wanted to look at
// because of it stays a place to look at.
public sealed partial class NpcDirector
{
    /// <summary>
    /// Before an agent leaves or is taken out: a load that was waiting for this director to be
    /// needed is put in place, so that what its NPCs knew of the agent can be forgotten. One
    /// still waiting for archetypes goes on waiting, and leaves the agent out when its time comes.
    /// </summary>
    internal void BeforeLeaving() => Resolve(must: false);

    /// <summary>An agent has left, from the given position in the list of agents.</summary>
    internal void AgentLeft(Agent agent, int index)
    {
        if (index < _lastCell.Count) _lastCell.RemoveAt(index);
        _gaits.Remove(agent.Id);
        AgentDropped(agent);
    }

    /// <summary>An agent is not among those a save brought. Where the others were last is the save's to say.</summary>
    internal void AgentDropped(Agent agent)
    {
        for (int i = _brains.Count - 1; i >= 0; i--)
        {
            var brain = _brains[i];
            if (brain.Agent != agent) continue;
            brain.CancelMove();
            brain.Removed = true;
            _brains.RemoveAt(i);
        }
        foreach (var brain in _brains) brain.Drop(agent, forGood: true);
        for (int i = _noises.Count - 1; i >= 0; i--)
        {
            if (WithoutGone(_noises[i].Noise) is { } left) _noises[i] = _noises[i] with { Noise = left };
            else _noises.RemoveAt(i);
        }
    }

    internal void AgentTakenOut(Agent agent)
    {
        foreach (var brain in _brains)
            if (brain.Agent != agent) brain.Drop(agent, forGood: false);
            else
            {
                brain.CancelMove();
                brain.UpToDateWith = null; // what its team hears meanwhile it does not
            }
    }

    /// <summary>
    /// A noise without the agents in it that have left. What was thrown or broken is still
    /// heard, by everybody; a footstep or a call for help, which matter only for who made them, is not.
    /// </summary>
    internal static Noise? WithoutGone(Noise noise)
    {
        if (noise.Source is { Gone: true })
        {
            if (noise.Kind != NoiseKind.Other) return null;
            noise = noise with { Source = null };
        }
        return noise.Subject is { Gone: true } ? noise with { Subject = null } : noise;
    }
}

public sealed partial class NpcBrain
{
    /// <summary>Lets go of an agent that left or was taken out: nothing is known about it any more and nobody is told.</summary>
    internal void Drop(Agent agent, bool forGood)
    {
        if (PerceptOf(agent) is { } p)
        {
            _percepts.Remove(p);
            if (Threat == p) Threat = null;
            PickThreat();
        }
        if (!forGood) return;
        if (Interest is { } interest && interest.Source == agent) Interest = interest with { Source = null };
        _parameters = _parameters.WithoutGone();
        foreach (var behaviour in _behaviours) BehaviourState.Forget(behaviour, agent);
    }
}
