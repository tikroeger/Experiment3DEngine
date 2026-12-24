namespace Sim;

public sealed partial class Simulation
{
    /// <summary>Place of the ice among the systems of <see cref="StepPhase.AfterWorld"/>: after the fire, which may have warmed it.</summary>
    public const int IceOrder = -10;

    /// <summary>
    /// Freezing and thawing. Always there, but it only takes part in the step (as the system
    /// "ice") and in saves once the material table has a liquid that freezes, which that of
    /// <see cref="MaterialTable.CreateDefault"/> does not (see <see cref="MaterialTables.Freezing"/>).
    /// </summary>
    public IceSim Ice { get; }

    private IceSim CreateIce()
    {
        var ice = new IceSim(World, Materials, Air.Thermal, () => _ambientRate, () => _agents);
        if (ice.IsNeeded) Join();
        else ice.Needed = Join;
        return ice;

        void Join()
        {
            ice.Needed = null;
            AddEngineSystem("ice", StepPhase.AfterWorld, IceOrder, rank: 0, _ => ice.Step());
        }
    }
}
