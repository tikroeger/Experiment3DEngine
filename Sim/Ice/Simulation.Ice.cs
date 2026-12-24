namespace Sim;

public sealed partial class Simulation
{
    /// <summary>Place of the ice among the systems of <see cref="StepPhase.AfterWorld"/>: after the fire, which may have warmed it.</summary>
    public const int IceOrder = -10;

    /// <summary>
    /// Freezing and thawing. Always there, and idle unless the material table has a liquid that
    /// freezes, which that of <see cref="MaterialTable.CreateDefault"/> does not (see
    /// <see cref="MaterialTables.Freezing"/>). Steps as the system "ice" and is saved with the world.
    /// </summary>
    public IceSim Ice { get; }

    private IceSim CreateIce()
    {
        var ice = new IceSim(World, Materials, Air.Thermal, () => _ambientRate, () => _agents);
        AddSystem("ice", StepPhase.AfterWorld, IceOrder, _ => ice.Step());
        return ice;
    }
}
