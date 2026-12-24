namespace Sim;

public sealed partial class Simulation
{
    /// <summary>Place of the fire among the systems of <see cref="StepPhase.AfterWorld"/>: right after the air has moved.</summary>
    public const int FireOrder = -20;

    /// <summary>
    /// What burns. Always there, and idle until something flammable catches fire; no material
    /// of <see cref="MaterialTable.CreateDefault"/> does. Steps as the system "fire" and is saved with the world.
    /// </summary>
    public FireSim Fire { get; }

    private FireSim CreateFire()
    {
        var fire = new FireSim(World, Air.Thermal, () => _lights);
        AddSystem("fire", StepPhase.AfterWorld, FireOrder, _ => fire.Step());
        return fire;
    }
}
