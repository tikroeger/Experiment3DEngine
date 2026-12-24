namespace Sim;

public sealed partial class Simulation
{
    private NetworkSim? _networks;

    /// <summary>
    /// Pipes, shafts and wires. Created on first use, so a game without networks pays
    /// nothing; stepped with the materials, 10 times a second, and saved with the world.
    /// After loading a world, fill <see cref="NetworkSim.Catalog"/> as for a new game: the
    /// saved networks are read on the next step (see <see cref="NetworkSim.AttachTo"/>).
    /// </summary>
    public NetworkSim Networks => _networks ??= Create();

    /// <summary><see cref="Networks"/> if there are any yet, without making them.</summary>
    public NetworkSim? NetworksIfAny => _networks;

    private NetworkSim Create()
    {
        var networks = new NetworkSim(World, Materials) { Thermal = Air.Thermal };
        networks.AttachTo(World);
        return networks;
    }
}
