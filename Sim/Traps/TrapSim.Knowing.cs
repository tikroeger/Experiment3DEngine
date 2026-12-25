using Sim.Scenarios;

namespace Sim;

// Who knows of a trap, and what that means for where they walk.
public sealed partial class TrapSim
{
    private readonly Dictionary<Int3, List<Trap>> _danger = new();
    private bool _dangerStale = true;
    /// <summary>Who has to think again about the way they are on, having learnt of a trap on it.</summary>
    private readonly SortedSet<int> _rethink = new();

    /// <summary>Does an agent know of a trap: because it is not hidden, is marked, was found by the agent or is known to their team?</summary>
    public bool Knows(Agent agent, Trap trap) =>
        !trap.Def.Hidden || trap.Marked || trap.KnownBy.Contains(agent.Id) || trap.KnownTo.Contains(agent.Team);

    /// <summary>Is a thing part of a trap that somebody knows nothing of, so that it should not be shown to them? With nobody given: of one that not everybody knows.</summary>
    public bool IsConcealed(Entity thing, Agent? from)
    {
        if (thing.Def.Senses == null || _traps.Count == 0) return false;
        bool any = false;
        foreach (var trap in TrapsAt(thing))
        {
            if (!trap.Def.Hidden || trap.Marked || from != null && Knows(from, trap)) return false;
            any = true;
        }
        return any;
    }

    /// <summary>An agent has found a trap, or been told of it. False if they knew it.</summary>
    public bool Reveal(Trap trap, Agent agent)
    {
        if (Knows(agent, trap)) return false;
        trap.KnownBy.Add(agent.Id);
        Tell(TrapNewsKind.Found, trap, agent.Id);
        Rethink(trap);
        return true;
    }

    /// <summary>A whole team knows it from now on.</summary>
    public void RevealTo(Trap trap, int team)
    {
        if (trap.KnownTo.Add(team)) Rethink(trap);
    }

    /// <summary>Marked with chalk or a flag, for everybody to see, or not any more.</summary>
    public void Mark(Trap trap, bool on = true)
    {
        if (trap.Marked == on) return;
        trap.Marked = on;
        if (on) Rethink(trap);
    }

    /// <summary>Whoever has set it off knows it.</summary>
    private void Learn(Trap trap, int agent)
    {
        if (_sim.AgentById(agent) is { } who) Reveal(trap, who);
    }

    /// <summary>
    /// The traps an agent does not know but could see something of from where it stands, one of whose cells is that
    /// near (in metres): what a game's own check for finding traps is made against.
    /// </summary>
    public IReadOnlyList<Trap> Unnoticed(Agent agent, double within)
    {
        var list = new List<Trap>();
        if (!agent.Present) return list;
        foreach (var trap in _traps.Values)
            if (!Knows(agent, trap) && Sees(agent, trap, within)) list.Add(trap);
        return list;
    }

    private bool Sees(Agent agent, Trap trap, double within)
    {
        var eye = Perception.EyePosition(agent);
        Dangers();
        foreach (var c in trap.Cells)
            if (eye.DistanceTo(Vec3d.CentreOf(c)) <= within && Perception.CanSeeCell(_world, eye, c)) return true;
        return false;
    }

    /// <summary>Traps that are found by seeing them from near by.</summary>
    private void Look()
    {
        var agents = _sim.Agents; // (by index: an enumerator for every trap and tick would be a good deal of memory)
        foreach (var trap in _list)
        {
            if (trap.Def is not { Hidden: true, Notice: > 0 } || trap.Marked) continue;
            for (int i = 0; i < agents.Count; i++)
                if (agents[i] is { Present: true } agent && !Knows(agent, trap) && Sees(agent, trap, trap.Def.Notice)) Reveal(trap, agent);
        }
    }

    // ---- where it is dangerous ----

    /// <summary>The cells of a trap: what sets it off by weight or by crossing, and its <see cref="TrapDef.Area"/>. For marking them.</summary>
    public IReadOnlyList<Int3> CellsOf(Trap trap)
    {
        Dangers();
        return trap.Cells;
    }

    private List<Int3> FindCells(Trap trap)
    {
        var cells = new List<Int3>();
        foreach (var sign in trap.Def.When)
        {
            if (sign.Not || sign.Key != StateKeys.On || !_named.TryGetValue(sign.Handle, out var entities)) continue;
            foreach (var e in entities.Values)
                if (e.Def.Senses is { People: true } rules && (rules.Weight != null || rules.Crossed) && e.Placement is EntityPlacement.Cells or EntityPlacement.Face)
                    Spots(e, cells);
        }
        foreach (var box in trap.Def.Area) cells.AddRange(box.Cells());
        return cells;
    }

    private void Dangers()
    {
        if (!_dangerStale) return;
        _dangerStale = false;
        _danger.Clear();
        Watch();
        foreach (var trap in _list)
        {
            trap.Cells = FindCells(trap).ToArray();
            if (trap.Def.Avoid == 0) continue;
            foreach (var c in trap.Cells)
            {
                if (!_danger.TryGetValue(c, out var list)) _danger[c] = list = new List<Trap>();
                if (!list.Contains(trap)) list.Add(trap);
            }
        }
    }

    /// <summary>What it costs an agent, in cells of walking, to go into a cell in spite of the traps it knows of there; <see cref="TrapDef.Never"/> if it does not.</summary>
    public int DangerFor(Agent agent, Int3 cell)
    {
        Dangers();
        if (_danger.Count == 0 || !_danger.TryGetValue(cell, out var traps)) return 0;
        int cost = 0;
        foreach (var trap in traps)
            if (trap.Dangerous && Knows(agent, trap)) cost = Math.Max(cost, trap.Def.Avoid);
        return cost;
    }

    /// <summary>A trap has become known, or dangerous again: whoever is walking into it knowing it looks for another way.</summary>
    private void Rethink(Trap trap)
    {
        if (trap.Def.Avoid == 0 || !trap.Dangerous) return;
        foreach (var agent in _sim.Agents)
        {
            if (agent.Path is not { } path || !Knows(agent, trap)) continue;
            // The step somebody is in the middle of they finish; whoever still stands before it need not take it.
            for (int i = Simulation.InStep(agent) ? agent.Next + 1 : agent.Next; i < path.Count; i++)
                if (DangerFor(agent, path[i]) > 0) { _rethink.Add(agent.Id); break; }
        }
    }

    /// <summary>Asked when an agent goes on from a cell of its way, or sets out from one it has waited in.</summary>
    internal bool ThinksAgain(Agent agent) => _rethink.Count > 0 && _rethink.Remove(agent.Id);
}
