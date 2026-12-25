namespace Sim;

public sealed partial class Simulation
{
    private HoistSim? _hoists;

    /// <summary>
    /// Movers on ropes: pairs and counterweights that move by weight, and hoists that a shaft turns. Made at first use; a game without any
    /// pays nothing, and its saves hold nothing about them. Loading a file that has some brings them back, like the <see cref="Movers"/> themselves.
    /// </summary>
    public HoistSim Hoists => _hoists ?? CreateHoists();

    internal HoistSim? HoistsIfAny => _hoists;

    private HoistSim CreateHoists()
    {
        _hoists = new HoistSim(this);
        AddEngineSystem(HoistSim.SystemName, StepPhase.AfterWorld, HoistSim.SystemOrder, rank: 0, _ => _hoists!.Step());
        _hoists.Attach();
        return _hoists;
    }

    /// <summary>What a person weighs, in kg, with what they carry: one number for pressure plates and hoists, which a game sets with <see cref="TrapSim.BodyWeight"/>.</summary>
    public double WeightOf(Agent agent) =>
        _traps?.BodyWeight is { } rule ? World.Ask(rule, agent) : TrapSim.PersonWeight + World.Entities.CarriedWeight(agent);

    // While a file is read: what it says of movers and of hoists, to be compared when both have been read.
    internal List<Mover>? FileMovers;
    internal List<HoistSim.Saved>? FileHoists;

    private void WatchHoists()
    {
        World.StatePreparing += () => (FileMovers, FileHoists) = (null, null);
        World.StatePrepared += () =>
        {
            var (movers, hoists) = (FileMovers, FileHoists);
            (FileMovers, FileHoists) = (null, null);
            if (hoists != null) HoistSim.Check(hoists, movers);
        };
        OnDemand(HoistSim.StateKey, HoistSim.StateVersion, () => _hoists != null, () => _ = Hoists, (reader, version) => FileHoists = HoistSim.Read(reader, version));
    }
}
