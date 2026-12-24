namespace Sim;

public sealed partial class Simulation
{
    private NetworkSim? _networks;

    /// <summary>
    /// Pipes, shafts and wires. Created on first use, so a game without networks pays
    /// nothing; stepped with the materials, 10 times a second.
    /// </summary>
    public NetworkSim Networks => _networks ??= new NetworkSim(World, Materials);
}
