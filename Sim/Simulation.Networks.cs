namespace Sim;

public sealed partial class Simulation
{
    /// <summary>
    /// Place of the networks' news among the systems of <see cref="StepPhase.AfterWorld"/>: when the step of the world is whole,
    /// before fire, ice and structure.
    /// </summary>
    public const int NetworkNewsOrder = -30;

    private NetworkSim? _networks;

    /// <summary>
    /// Pipes, shafts and wires. Created on first use, so a game without networks pays
    /// nothing; stepped with the materials, 10 times a second, and saved with the world.
    /// After loading a world, fill <see cref="NetworkSim.Catalog"/> as for a new game: the
    /// saved networks are read by the first question or on the next step (see <see cref="NetworkSim.AttachTo"/>).
    /// What they have to tell (<see cref="NetworkSim.Alarm"/>) comes as the system "networks",
    /// which is there once a kind has a pressure or a speed or there is a gauge. A boiler that
    /// explodes does so through <see cref="Structure"/>, in the same step.
    /// </summary>
    public NetworkSim Networks => _networks ??= Create();

    /// <summary><see cref="Networks"/> if there are any yet, without making them.</summary>
    public NetworkSim? NetworksIfAny => _networks;

    private NetworkSim Create()
    {
        NetworkSim.CheckWaiting(World); // before anything is attached: damaged blocks stay with the world
        var networks = new NetworkSim(World, Materials) { Thermal = Air.Thermal };
        networks.Explosion = (cell, radius, power) => Structure.QueueExplosion(cell, radius, power);
        networks.BodyOf = (cell, kind) => _machines?.VesselWith(cell, kind);
        networks.Catalog.PhysicalAdded = Join;
        networks.Needed = Join;
        networks.Alarm += alarm =>
        {
            var name = alarm.What == NetworkAlarmKind.MarkReached ? alarm.Mark?.Event : alarm.What == NetworkAlarmKind.MarkLeft ? alarm.Mark?.LeftEvent : null;
            if (name != null) _scenario?.Raise(name, null, alarm.Value, alarm.Gauge!.Name);
        };
        networks.AttachTo(World);
        LinkBlasts(_structure, networks);
        return networks;

        void Join()
        {
            if (networks.Catalog.PhysicalAdded == null) return;
            networks.Catalog.PhysicalAdded = networks.Needed = null;
            AddEngineSystem("networks", StepPhase.AfterWorld, NetworkNewsOrder, rank: 0, _ => TellOfNetworks(networks));
        }
    }

    internal bool TearsPipes(Int3 cell) => _networks?.WouldBeTorn(cell) ?? false;

    /// <summary>What a gauge showed at the end of the last step of the networks; 0 if there is none of that name. In conditions of a scenario: <c>reading('name')</c>.</summary>
    public int GaugeReading(string gauge) => _networks?.Shown(gauge) ?? 0;

    /// <summary>Whichever of the two comes second.</summary>
    private static void LinkBlasts(StructureSim? structure, NetworkSim? networks)
    {
        if (structure != null && networks != null) structure.BlastReached = networks.TakeBlast;
    }

    private void TellOfNetworks(NetworkSim networks)
    {
        networks.TellDue();
    }
}
