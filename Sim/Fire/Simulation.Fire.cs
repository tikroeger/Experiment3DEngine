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
            BearerCell = id => AgentById(id) is { Present: true } bearer ? bearer.Cell : null,
            BearerAway = id => AgentById(id) is { TakenOut: true },
            FlyingCell = id => _flights?.CellOf(id),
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

    /// <summary>
    /// Gas that burns and explodes. Always there, and idle until there is such a gas; none of
    /// <see cref="MaterialTable.CreateDefault"/> is. Where the table has one it steps as the system
    /// "gas fire", right after the fire, and is saved with the world.
    /// </summary>
    public GasFireSim GasFire { get; }

    private GasFireSim CreateGasFire()
    {
        var gas = new GasFireSim(World, Fire, Air.Thermal, (centre, radius, power) => Structure.QueueExplosion(centre, radius, power));
        Fire.Gas = gas;
        if (gas.IsNeeded) Join();
        else gas.Needed = Join;
        return gas;

        void Join()
        {
            gas.Needed = null;
            // It makes explosions. Were the structure created only for the first of them, that one would
            // go off a step later than after a load, which finds the structure there already.
            _ = Structure;
            AddEngineSystem("gas fire", StepPhase.AfterWorld, FireOrder, rank: 1, _ => gas.Step());
        }
    }
}
