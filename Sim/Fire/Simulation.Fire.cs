namespace Sim;

public sealed partial class Simulation
{
    /// <summary>Place of the fire among the systems of <see cref="StepPhase.AfterWorld"/>: right after the air has moved.</summary>
    public const int FireOrder = -20;

    /// <summary>
    /// What burns. Always there, and idle until something flammable catches fire; no material
    /// of <see cref="MaterialTable.CreateDefault"/> does. Where something can, it steps as the
    /// system "fire" and is saved with the world.
    /// </summary>
    public FireSim Fire { get; }

    private FireSim CreateFire()
    {
        var fire = new FireSim(World, Air.Thermal, () => _lights)
        {
            // What stood on a wall that burnt away comes down like that on a wall that broke.
            StructureGone = cell =>
            {
                if (_structure is not { } structure) return;
                structure.Recheck(cell);
                structure.SettleEntities(cell);
            },
        };
        if (fire.IsNeeded) Join();
        else fire.Needed = Join;
        return fire;

        // In the step only where something can burn; its place there does not depend on when it comes.
        void Join()
        {
            fire.Needed = null;
            AddEngineSystem("fire", StepPhase.AfterWorld, FireOrder, rank: 0, _ => fire.Step());
        }
    }
}
