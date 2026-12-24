using Sim;
using Sim.Ai;

namespace SnowDay;

/// <summary>Somebody who lives in the street and can be seen there.</summary>
/// <param name="Name">The same as the <see cref="JobSite.Client"/> of the job this neighbour offers.</param>
/// <param name="Home">Where the day starts and where the neighbour waits.</param>
/// <param name="Shelter">Where the neighbour sits out bad weather, away from the open door.</param>
/// <param name="Stroll">Where the neighbour likes to go once the way is free.</param>
public sealed record Neighbour(string Name, Int3 Home, Int3 Shelter, IReadOnlyList<Waypoint> Stroll);

/// <summary>
/// Shovels a set of cells clear, nearest first, one scoop at a time. Knows nothing about whose
/// cells they are; <see cref="Allowed"/> says when to work.
/// </summary>
public sealed class ClearCells : Behaviour
{
    public ClearCells() { Priority = 10; }

    public required IReadOnlyList<Int3> Cells { get; init; }
    public required Func<bool> Allowed { get; init; }

    public override double Score(NpcBrain brain) => Allowed() && Next(brain) != null ? Priority : 0;

    public override void Update(NpcBrain brain, double dt)
    {
        var agent = brain.Agent;
        if (agent.Moving || agent.ShovelTarget != null || Next(brain) is not { } cell) return;
        // Two cells deep: once the lower one is clear, the rest has dropped into it.
        if (!brain.Sim.OrderShovel(agent, cell)) brain.Sim.OrderShovel(agent, cell + Int3.Up);
    }

    public override void Exit(NpcBrain brain) => brain.Sim.Stop(brain.Agent);

    private Int3? Next(NpcBrain brain)
    {
        Int3? best = null;
        double nearest = double.MaxValue;
        foreach (var cell in Cells)
        {
            if (Nav.IsStandable(brain.World, cell)) continue;
            double distance = brain.DistanceTo(cell);
            if (distance < nearest) (best, nearest) = (cell, distance);
        }
        return best;
    }
}

/// <summary>Goes to a place and stays there for as long as there is a reason to.</summary>
public sealed class TakeShelter : Behaviour
{
    public TakeShelter() { Priority = 15; }

    public required Int3 Place { get; init; }
    public required Func<bool> Needed { get; init; }

    public override double Score(NpcBrain brain) => Needed() ? Priority : 0;

    public override void Update(NpcBrain brain, double dt) => brain.MoveTo(Place);
}

/// <summary>Stops and turns to somebody who comes near, once a day, and then has something to say.</summary>
public sealed class Greet : Behaviour
{
    private long _until = -1;
    private int _greetedOn = -1;

    public Greet() { Priority = 20; }

    public required Agent Who { get; init; }
    public required Func<int> Today { get; init; }
    public required Action Say { get; init; }
    public double Range { get; init; } = 5;
    public double Seconds { get; init; } = 2.5;

    public override double Score(NpcBrain brain)
    {
        if (brain.Sim.Tick < _until) return Priority;
        return _greetedOn != Today() && brain.DistanceTo(Who) <= Range
            && Perception.HasLineOfSight(brain.World, Eyes(brain.Agent), Eyes(Who)) ? Priority : 0;
    }

    private static Vec3d Eyes(Agent a) => new(a.X, a.Y + 1.5, a.Z);

    public override void Enter(NpcBrain brain)
    {
        _greetedOn = Today();
        _until = brain.Sim.Tick + (long)(Seconds / Simulation.TickSeconds);
        Say();
    }

    public override void Update(NpcBrain brain, double dt) => brain.FaceTowards(Who.X, Who.Z);
}
