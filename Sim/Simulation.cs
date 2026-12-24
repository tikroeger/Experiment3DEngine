namespace Sim;

/// <summary>A character in the world. Moves continuously but always belongs to one cell.</summary>
public sealed class Agent
{
    internal List<Int3>? Path;
    internal int Next;

    public required int Id { get; init; }
    public required string Name { get; init; }

    /// <summary>Walking speed on clear ground, metres per second.</summary>
    public float Speed { get; set; } = 3.2f;

    /// <summary>The cell the agent currently counts as standing in.</summary>
    public Int3 Cell { get; internal set; }
    public double X { get; internal set; }
    public double Y { get; internal set; }
    public double Z { get; internal set; }
    /// <summary>Heading in radians around the Y axis; 0 faces +Z.</summary>
    public double Facing { get; internal set; }

    public Int3? Goal { get; internal set; }
    public bool Moving => Path != null;
}

/// <summary>The world plus everything that acts in it, advanced in fixed ticks.</summary>
public sealed class Simulation
{
    public const double TickSeconds = 1.0 / 60.0;

    private readonly List<Agent> _agents = new();

    public Simulation(World world)
    {
        World = world;
    }

    public World World { get; }
    public IReadOnlyList<Agent> Agents => _agents;
    public long Tick { get; private set; }

    public Agent Spawn(string name, Int3 cell)
    {
        var agent = new Agent { Id = _agents.Count, Name = name };
        Place(agent, cell);
        _agents.Add(agent);
        return agent;
    }

    private void Place(Agent agent, Int3 cell)
    {
        agent.Cell = cell;
        agent.X = cell.X + 0.5;
        agent.Y = Nav.FeetHeight(World, cell);
        agent.Z = cell.Z + 0.5;
    }

    /// <summary>Sends one agent to a cell. Returns false (and leaves it as it was) if there is no route.</summary>
    public bool OrderMove(Agent agent, Int3 goal)
    {
        // An agent between two cells finishes its current step first.
        var start = agent.Path != null ? agent.Path[agent.Next] : agent.Cell;
        var path = Nav.FindPath(World, start, goal);
        if (path == null) return false;

        agent.Goal = goal;
        if (agent.Path != null)
        {
            agent.Path = path;
            agent.Next = 0;
        }
        else if (path.Count > 1)
        {
            agent.Path = path;
            agent.Next = 1;
        }
        return true;
    }

    /// <summary>
    /// Sends a group towards a cell, each member to its own spot around it.
    /// Returns how many found a route.
    /// </summary>
    public int OrderGroupMove(IReadOnlyList<Agent> group, Int3 goal)
    {
        var spots = Nav.NearbyStandable(World, goal, group.Count);
        var ordered = group.OrderBy(a => DistanceSquared(a, goal)).ThenBy(a => a.Id).ToList();
        int moved = 0;
        for (int i = 0; i < ordered.Count && i < spots.Count; i++)
            if (OrderMove(ordered[i], spots[i])) moved++;
        return moved;
    }

    private static double DistanceSquared(Agent a, Int3 c)
    {
        double dx = a.X - (c.X + 0.5), dy = a.Y - c.Y, dz = a.Z - (c.Z + 0.5);
        return dx * dx + dy * dy + dz * dz;
    }

    public void Stop(Agent agent)
    {
        if (agent.Path == null) return;
        // Finish the step in progress so the agent ends on a cell centre.
        agent.Path = new List<Int3> { agent.Path[agent.Next] };
        agent.Next = 0;
        agent.Goal = agent.Path[0];
    }

    public void Step()
    {
        Tick++;
        foreach (var agent in _agents) StepAgent(agent);
    }

    private void StepAgent(Agent agent)
    {
        double budget = TickSeconds; // time left to spend this tick
        while (agent.Path != null && budget > 1e-9)
        {
            var target = agent.Path[agent.Next];
            double tx = target.X + 0.5, ty = Nav.FeetHeight(World, target), tz = target.Z + 0.5;
            double dx = tx - agent.X, dy = ty - agent.Y, dz = tz - agent.Z;
            double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            double speed = agent.Speed / Nav.MoveCost(World, target);

            if (dx * dx + dz * dz > 1e-8) agent.Facing = Math.Atan2(dx, dz);

            if (dist > speed * budget)
            {
                double f = speed * budget / dist;
                agent.X += dx * f; agent.Y += dy * f; agent.Z += dz * f;
                if (dist - speed * budget < 0.5) agent.Cell = target;
                return;
            }

            budget -= dist / speed;
            agent.X = tx; agent.Y = ty; agent.Z = tz;
            agent.Cell = target;
            Advance(agent);
        }
    }

    /// <summary>Picks the next waypoint after arriving on one, re-planning if the world changed.</summary>
    private void Advance(Agent agent)
    {
        var path = agent.Path!;
        if (agent.Next + 1 >= path.Count)
        {
            agent.Path = null;
            return;
        }

        if (Nav.CanStep(World, path[agent.Next], path[agent.Next + 1]))
        {
            agent.Next++;
            return;
        }

        // The way ahead is no longer passable: try another route, or give up here.
        var replanned = agent.Goal is { } goal ? Nav.FindPath(World, agent.Cell, goal) : null;
        if (replanned is { Count: > 1 })
        {
            agent.Path = replanned;
            agent.Next = 1;
        }
        else
        {
            agent.Path = null;
        }
    }
}
