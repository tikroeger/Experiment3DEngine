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
/// Unlike the engine's <see cref="WorkCells"/> it goes on to the next cell as soon as one can be
/// walked on: in deep snow the last of it slides in from next door for as long as one digs.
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
