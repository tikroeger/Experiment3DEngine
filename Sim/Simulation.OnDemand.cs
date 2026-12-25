namespace Sim;

// Engine-owned systems that exist only once somebody uses them, so that a game without them
// pays nothing. Two things would otherwise go wrong silently:
//
//  - A file holding such a system's state, loaded by a game that has not touched the system
//    yet, would keep the block and never run it. So each on-demand system is listed here with
//    the key of its state block, and is created by the simulation itself whenever that block
//    arrives without an owner: during a load, or at construction on a world loaded before.
//    The block is checked before the world is touched even while the system does not exist.
//
//  - A system created by a load would be added to the step later (or earlier) than in the run
//    that was saved, and so run on the other side of a game's system of the same phase and
//    order. So engine systems do not take a place in the game's sequence at all: within a
//    phase and an order number they run before every system added with AddSystem, among
//    themselves by a fixed rank. Where a system stands in the step therefore never depends on
//    when it was created.
public sealed partial class Simulation
{
    private readonly List<(string StateKey, Func<bool> Exists, Action Create)> _onDemand = new();

    private void WatchOnDemandSystems()
    {
        OnDemand(StructureSim.StateKey, StructureSim.StateVersion, () => _structure != null, () => _ = Structure,
            (reader, version) => StructureSim.CheckState(World, reader, version));
        OnDemand(HazardSim.StateKey, HazardSim.StateVersion, () => _hazards != null, () => _ = Hazards, (reader, version) => HazardSim.Check(World, reader, version));
        OnDemand(FlightSim.StateKey, FlightSim.StateVersion, () => _flights != null, () => _ = Flights, static (reader, _) => FlightSim.Check(reader));
        OnDemand(RollSim.StateKey, RollSim.StateVersion, () => _rolling != null, () => _ = Rolling, static (reader, _) => RollSim.Check(reader));
        OnDemand(TrapSim.StateKey, TrapSim.StateVersion, () => _traps != null, () => _ = Traps, static (reader, _) => TrapSim.Check(reader));
        OnDemand(MachineSim.StateKey, MachineSim.StateVersion, () => _machines != null, () => _ = Machines, (reader, version) => MachineSim.Check(World, reader, version));
        World.CheckStateWithoutOwner(MachineFaults.StateKey, MachineFaults.StateVersion, static (reader, _) => MachineFaults.Check(reader));
        OnDemand(BeltSim.StateKey, BeltSim.StateVersion, () => _belts != null, () => _ = Belts, (reader, version) => BeltSim.Check(World, reader, version));
        OnDemand(Builder.StateKey, Builder.StateVersion, () => _building != null, () => _ = Building, (reader, version) => Builder.Check(World, reader, version));
        OnDemand(Crew.StateKey, Crew.StateVersion, () => _crew != null, () => _ = Crew, (reader, version) => Crew.Check(World, reader, version));
        OnDemand(LiquidSources.StateKey, LiquidSources.StateVersion, () => _liquids != null, () => _ = Liquids, (reader, _) => LiquidSources.Check(World.Materials, reader));
        OnDemand(FallSim.StateKey, FallSim.StateVersion, () => _falling != null, () => _ = Falls, FallSim.Check);
        OnDemand(MoverSim.StateKey, MoverSim.StateVersion, () => _movers != null, () => _ = Movers, (reader, version) => FileMovers = MoverSim.Check(World.Materials, reader, version));
        WatchHoists();
        OnDemand(LightStateKey, LightStateVersion, () => _lights != null, () => _ = Lights, static (reader, _) => LightMap.Read(reader));
        // NPCs: the file's block holds the director's random state, so the seed given here never shows.
        // Brains of archetypes the game has not registered yet wait in the director until it has.
        OnDemand(Ai.NpcDirector.StateKey, Ai.NpcDirector.BlockVersion, () => _npcs != null, () => EnableNpcs(),
            (reader, version) => NoteNpcAgentsInFile(Ai.NpcDirector.CheckState(reader, version)));
        WatchSight();
        WatchLightPlays();
        WatchSpirits();
        WatchForces();
        WatchRooms();
        // The scenario is made by the game's first use of it; a damaged block fails the load before that too.
        World.CheckStateWithoutOwner(Scenarios.Scenario.StateKey, Scenarios.Scenario.StateVersion, Scenarios.Scenario.CheckState);
        World.CheckStateWithoutOwner(Scenarios.Scenario.WaysKey, 1, (r, _) => Scenarios.Scenario.ReadWays(r));
        NetworkSim.CheckWithoutOwner(World);
        World.Reloaded += CreateSystemsWithWaitingState;
        CreateSystemsWithWaitingState();
        _hoists?.DropUnlinked();
    }

    private void OnDemand(string stateKey, int stateVersion, Func<bool> exists, Action create, Action<BinaryReader, int> check)
    {
        _onDemand.Add((stateKey, exists, create));
        World.CheckStateWithoutOwner(stateKey, stateVersion, check);
    }

    private void CreateSystemsWithWaitingState()
    {
        foreach (var (key, exists, create) in _onDemand)
            if (!exists() && World.HasUnclaimedState(key)) create();
    }

    /// <summary>
    /// Adds a system of the engine's own. Within its phase and order number it runs before
    /// every system added with <see cref="AddSystem"/> and after engine systems of a lower
    /// <paramref name="rank"/>, whenever it is added.
    /// </summary>
    private void AddEngineSystem(string name, StepPhase phase, int order, int rank, Action<StepInfo> run)
    {
        foreach (var list in _systems)
            foreach (var s in list)
                if (s.Name == name) throw new ArgumentException($"A system named '{name}' is already added", nameof(name));
        var entry = new SystemEntry(name, order, long.MinValue + rank, run);
        var target = _systems[(int)phase];
        int at = 0;
        while (at < target.Count && (target[at].Order < order || (target[at].Order == order && target[at].Sequence < entry.Sequence))) at++;
        target.Insert(at, entry);
    }
}
