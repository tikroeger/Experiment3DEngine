using Sim;
using Sim.Ai;

namespace SnowDay;

/// <summary>Somebody who lives in the street and can be seen there.</summary>
/// <param name="Name">The same as the <see cref="JobSite.Client"/> of the job this neighbour offers.</param>
/// <param name="Home">Where the day starts and where the neighbour waits.</param>
/// <param name="Shelter">Where the neighbour sits out bad weather, away from the open door.</param>
/// <param name="Stroll">Where the neighbour likes to go once the way is free.</param>
public sealed record Neighbour(string Name, Int3 Home, Int3 Shelter, IReadOnlyList<Waypoint> Stroll);
