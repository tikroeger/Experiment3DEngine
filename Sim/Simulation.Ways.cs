namespace Sim;

/// <summary>What a step costs beyond the walking (<see cref="World.WayCost"/>), the same in every search for a way.</summary>
internal static class Ways
{
    /// <summary>The most that a cell counts for, in cells of walking: beyond that lengths could no longer be told apart. Also what a forbidden cell counts where it has to be entered.</summary>
    public const float Most = 10_000;

    /// <summary>
    /// May somebody go into a cell on their way, and what is added for it? Into one that is forbidden (infinite) only if it is
    /// where they are sent, or if they are in such a cell already and have not been out of it yet: whoever stands in the fire gets out by the shortest way.
    /// </summary>
    /// <param name="from">The cell before it, which the same way has led to; null if one does not walk there from a cell.</param>
    public static bool Enters(Func<Agent, Int3, float> cost, Agent who, Int3? from, Int3 to, bool isGoal, ref float total)
    {
        float extra = cost(who, to);
        if (extra == 0) return true;
        if (float.IsPositiveInfinity(extra))
        {
            // (A search goes on from a forbidden cell only if it began in one: see above.)
            if (!isGoal && !(from is { } inside && float.IsPositiveInfinity(cost(who, inside)))) return false;
            extra = Most;
        }
        total += extra;
        return true;
    }

    /// <summary>What a whole way counts: its cells and what is added for each but the first.</summary>
    public static float Length(World world, Agent who, List<Int3> path)
    {
        float total = path.Count;
        if (who.Leap is { } leap)
            for (int i = 1; i < path.Count; i++) if (Nav.IsLeap(path[i - 1], path[i])) total += leap.Cost - 1;
        if (world.Climbs != null || who.Crawl != null)
            for (int i = 1; i < path.Count; i++) if (Nav.ClimbOf(world, path[i - 1], path[i], who) is { } climb) total += climb.Cost - 1;
        if (world.WayCost is { } cost)
            for (int i = 1; i < path.Count; i++) total += Math.Min(cost(who, path[i]), Most);
        return total;
    }
}

public sealed partial class Simulation
{
    private Func<Agent, Int3, float>? _wayCost;

    /// <summary>
    /// The game's own cost of going into a cell, on top of the walking and in cells of walking: 5 for a room full of smoke
    /// means that a way round is taken if it is no more than five cells longer for each such cell.
    /// <see cref="float.PositiveInfinity"/>: they never go in, except to a place in it they are sent to, and to get out if they are in it already. 0 or less, and
    /// what is not a number, is nothing; more than 10,000 counts as that. It is added to what known traps cost (<see cref="TrapDef.Avoid"/>).
    ///
    /// Asked in every search for a way: orders and jobs, in real time and in turns, previews, groups, NPCs, the way to a lift. So it has to be quick,
    /// to change nothing (to load a file throws), and to give the same answer for the same state of the game. It changes where people walk,
    /// not how fast they are or what a step costs in action points.
    ///
    /// Before each step the next cell is asked for once more, also after waiting for somebody or something, and if it has become forbidden another way is looked for. For any other change call <see cref="WayCostsChanged"/>.
    /// Not saved: a game sets it at every start. Null, the default, costs nothing.
    /// </summary>
    public Func<Agent, Int3, float>? WayCost
    {
        get => _wayCost;
        set
        {
            _wayCost = value;
            JoinWayCosts();
        }
    }

    /// <summary>
    /// Everybody who is on their way looks for the best way anew when they reach their next cell, or set out if they stand waiting in one. For a game to call when
    /// <see cref="WayCost"/> has changed much: a room has caught fire, a street is safe again. Whoever finds no way any more stops there. One search for each of them, so not in every tick.
    /// </summary>
    public void WayCostsChanged()
    {
        foreach (var agent in _agents)
            if (agent.Path != null) agent.ThinksAgain = true;
    }

    /// <summary>Would somebody never go into a cell unless sent there?</summary>
    internal bool Shuns(Agent agent, Int3 cell) => World.WayCost is { } cost && float.IsPositiveInfinity(cost(agent, cell));

    /// <summary>One function for all searches, of the traps and the game; none if there is neither.</summary>
    private void JoinWayCosts()
    {
        var (traps, game) = (_traps, _wayCost);
        World.WayCost = (traps, game) switch
        {
            (null, null) => null,
            (not null, null) => OfTraps,
            (null, not null) => OfGame,
            _ => (agent, cell) => OfTraps(agent, cell) + OfGame(agent, cell),
        };

        float OfTraps(Agent agent, Int3 cell) => traps!.DangerFor(agent, cell) is var worth && worth == TrapDef.Never ? float.PositiveInfinity : Math.Min(worth, Ways.Most);
        float OfGame(Agent agent, Int3 cell)
        {
            float cost = World.Ask(game!, agent, cell);
            return cost > 0 ? float.IsPositiveInfinity(cost) ? cost : Math.Min(cost, Ways.Most) : 0; // not a number: 0
        }
    }

    /// <summary>On reaching a cell, and on setting out from one after a while: does the agent have to look for a way anew, because of a trap it has learnt of or costs that have changed?</summary>
    private bool LooksForAnotherWay(Agent agent, Int3 here, Int3 step, bool isGoal)
    {
        bool again = agent.ThinksAgain;
        agent.ThinksAgain = false;
        if (_traps?.ThinksAgain(agent) == true) again = true;
        if (again || World.WayCost is not { } cost) return again;
        float total = 0;
        return !Ways.Enters(cost, agent, here, step, isGoal && !(_movers?.GoalOf(agent) is { } end && end != step), ref total);
    }

    /// <summary>
    /// Is the agent only going there to get on a lift, and would not go there by itself any more? Nobody has sent it to that cell. It
    /// stops where it is, and the trip it is on looks for another way to where it was sent (Sim/Movers/MoverSim.Trips.cs).
    /// </summary>
    private bool NoLongerBoards(Agent agent, Int3 goal) => World.WayCost != null && _movers?.GoalOf(agent) is { } end && end != goal && Shuns(agent, goal);

    private const string WaysKey = "simulation.ways";

    private void AttachWays() => World.AttachOptionalState(WaysKey, 1,
        w =>
        {
            int count = 0;
            foreach (var a in _agents) if (a.ThinksAgain) count++;
            if (count == 0) return;
            w.Write(count);
            foreach (var a in _agents) if (a.ThinksAgain) w.Write(a.Id);
        },
        (r, _) =>
        {
            var ids = new List<int>();
            for (int n = ReadCount(r, 1); n > 0; n--)
            {
                int id = r.ReadInt32();
                if (id < 0 || ids.Count > 0 && id <= ids[^1]) throw Damaged("who looks for another way");
                ids.Add(id);
            }
            // The agents are in place by now: their key comes first.
            return () =>
            {
                foreach (int id in ids)
                    if (AgentById(id) is { Path: not null } agent) agent.ThinksAgain = true;
            };
        });
}
