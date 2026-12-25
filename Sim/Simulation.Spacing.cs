using Sim.Ai;

namespace Sim;

// Allies keep off each other while walking in real time.
//
// Before an agent sets out from the middle of its cell it looks at the next one. If an ally is
// in there or on its way into it, it holds back and looks again at every tick, so that a party
// goes in file through a door and up a staircase. In turn-based mode only one agent moves at a
// time and nothing of this applies.
//
// It cannot deadlock, because every wait has an end, after which it walks on through the ally:
// - after a short wait if waiting is no use: the ally stands there for good (it has arrived, it
//   works), or waits itself to come the other way. Two groups that meet in a corridor pass
//   through each other so, one step apart; and once one of a pair has set out the other goes at once;
// - after a long one if the ally is only being held up by others. That unties a ring of agents
//   each waiting for the next;
// - after one as long as it takes to climb a few storeys if an ally is on the ladder or the steep
//   stairs that it is about to get on, and comes the other way. Who is on it goes first.
//
// Whoever is in the way of a mover that waits only for that, or under something that falls, does not hold back for allies
// at all when stepping out of it. They would be asked again at every tick, and each time their patience would begin anew.
//
// The rule looks at the agents and their next cells only: one pass over the list for each step
// and each tick of waiting, and never a search for another way.
public sealed partial class Simulation
{
    /// <summary>
    /// Whether allies (<see cref="Factions"/>) keep off each other while walking in real time:
    /// one holds back rather than entering a cell another is in or about to enter, though never
    /// for long. On unless a game turns it off; not saved, being a rule of the game.
    /// </summary>
    public bool AllySpacing { get; set; } = true;

    /// <summary>Ticks an agent waits for an ally that is not going to make room by itself.</summary>
    internal const int ShortWait = 24;
    /// <summary>Ticks it waits for one that wants to move on.</summary>
    internal const int LongWait = 180;

    internal static bool InMiddleOfCell(Agent a) => a.X == a.Cell.X + 0.5 && a.Z == a.Cell.Z + 0.5 && a.InClimb == null;

    /// <summary>Is the agent between two cells, on the way to the next one of its path?</summary>
    internal static bool InStep(Agent a) => a.Path != null && !InMiddleOfCell(a);

    /// <summary>Called at every tick of a walk: does the agent stay where it is because of an ally ahead? Counts how long it has.</summary>
    private bool HoldsBack(Agent agent, Int3 next)
    {
        if (agent.Cell == next || !InMiddleOfCell(agent) || InTurns(agent) || !agent.InTheWay) return false;

        int patience = 0;
        foreach (var other in _agents)
        {
            if (other == agent || !other.InTheWay) continue;
            Int3? heading = other.Path?[other.Next];
            bool inStep = InStep(other);
            if (other.Cell != next && !(inStep && heading == next)) continue;
            if (Factions.Get(agent.Team, other.Team) != Relation.Ally) continue;

            bool comingHere = heading == agent.Cell;
            if (inStep && comingHere) continue; // it is walking through here already: past it
            patience = Math.Max(patience, heading == null || comingHere ? ShortWait : LongWait);
        }
        if ((World.Climbs != null || agent.Crawl != null) && MeetsOnClimb(agent, next)) patience = LadderWait;
        if (agent.Held >= patience || GetsOutOfTheWay(agent, next))
        {
            agent.Held = 0;
            return false;
        }
        agent.Held++;
        double dx = next.X - agent.Cell.X, dz = next.Z - agent.Cell.Z;
        if (dx != 0 || dz != 0) agent.Facing = Math.Atan2(dx, dz);
        return true;
    }

    /// <summary>Would the step take an agent out from before a mover, or from under something that falls?</summary>
    private bool GetsOutOfTheWay(Agent agent, Int3 next) =>
        _movers?.GetsOutOfTheWay(agent, next) == true || _falling?.GetsOutOfTheWay(agent, next) == true;

    /// <summary>
    /// An agent that is waiting, or before a door that is still shut, stands in a cell and has no
    /// step to finish: it is on its way no longer. (In turns it cannot stay in a cell somebody else holds, and goes on through the door.)
    /// </summary>
    private void EndWait(Agent agent)
    {
        if (!agent.Waiting && !((agent.AtDoor || agent.Poised) && !(InTurns(agent) && IsOccupied(agent.Cell, agent)))) return;
        agent.Held = 0;
        agent.Walk(null);
        agent.Goal = agent.Cell;
    }
}
