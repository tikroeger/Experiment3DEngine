namespace Sim;

public sealed partial class Simulation
{
    private TrapSim? _traps;

    /// <summary>
    /// Traps, plates and wires. Comes into being on first use, or with the first placed entity whose type has
    /// <see cref="EntityDef.Senses"/>; a game without either pays nothing.
    /// </summary>
    public TrapSim Traps => _traps ??= CreateTraps();

    /// <summary>For the scenario, which hears of traps without bringing them into being.</summary>
    internal Action<TrapNews>? TrapTold;
    internal Trap? TrapNamed(string name) => _traps?.Find(name);
    /// <summary>Those there are, without bringing the traps into being.</summary>
    internal TrapSim? TrapsIfAny => _traps;

    private TrapSim CreateTraps()
    {
        var traps = new TrapSim(this);
        traps.Happened += news => TrapTold?.Invoke(news);
        AddEngineSystem(TrapSim.SystemName, StepPhase.AfterAgents, TrapSim.SystemOrder, rank: 0, traps.Step);
        traps.Attach();
        _traps = traps;
        JoinWayCosts();
        return traps;
    }

    /// <summary>Is there something that feels? Then there has to be somebody to see to it.</summary>
    private void WatchTraps()
    {
        var store = World.Entities;
        store.Now += (_, e, _) =>
        {
            if (_traps == null && e.Def.Senses != null && e.Placement is EntityPlacement.Cells or EntityPlacement.Face) _ = Traps;
        };
        store.ResetNow += Search;
        Search();

        void Search()
        {
            if (_traps != null || !World.EntityDefs.AnySenses) return;
            foreach (var e in store.All)
                if (e.Def.Senses != null) { _ = Traps; return; }
        }
    }
}
