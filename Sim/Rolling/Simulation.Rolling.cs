namespace Sim;

public sealed partial class Simulation
{
    private RollSim? _rolling;

    /// <summary>
    /// What rolls: boulders, barrels, logs. Comes into being with the first placed entity whose type has
    /// <see cref="EntityDef.Rolls"/>; a game without them pays nothing.
    /// </summary>
    public RollSim Rolling => _rolling ??= CreateRolling();

    private RollSim CreateRolling()
    {
        var rolling = new RollSim(this);
        AddEngineSystem(RollSim.SystemName, StepPhase.AfterAgents, RollSim.SystemOrder, rank: 0, rolling.Step);
        rolling.Attach();
        return rolling;
    }

    /// <summary>Is there something that could roll? Then there has to be somebody to see to it.</summary>
    private void WatchRolling()
    {
        var store = World.Entities;
        store.Now += (what, e, _) =>
        {
            if (_rolling != null || e.Def.Rolls == null || e.Placement != EntityPlacement.Cells) return;
            if (what is World.Event.Added or World.Event.Moved) Rolling.Noticed(e);
        };
        store.ResetNow += Search;
        Search();
        _rolling?.LookAtAll();

        void Search()
        {
            if (_rolling != null || !World.EntityDefs.AnyRolls) return;
            foreach (var e in store.All)
                if (e.Def.Rolls != null) { _ = Rolling; return; }
        }
    }

    /// <summary>
    /// How fast an agent gets a thing that rolls going by pushing it once, in mm/s: the verb "push". Null, the default, is <see cref="UsualPushSpeed"/>
    /// of its weight. Below 100 it is too heavy, unless it goes downhill. Not saved: a game sets it at every start.
    /// </summary>
    public Func<Agent, Entity, int>? PushSpeed { get; set; }

    /// <summary>What a grown person manages, in mm/s: 2.5 m/s with a barrel of up to 160 kg, 0.4 with a ton.</summary>
    public static int UsualPushSpeed(double weight) => (int)Math.Min(2500, 400_000 / Math.Clamp(weight, 1, 1e6));

    /// <summary>Away from whoever pushes: along the axis on which they stand further from it.</summary>
    private static Int3 PushDirection(Agent agent, Entity thing)
    {
        var size = thing.Size;
        double dx = thing.Cell.X + size.X / 2.0 - agent.X, dz = thing.Cell.Z + size.Z / 2.0 - agent.Z;
        double outX = Math.Abs(dx) - size.X / 2.0, outZ = Math.Abs(dz) - size.Z / 2.0;
        return outX >= outZ ? new Int3(dx >= 0 ? 1 : -1, 0, 0) : new Int3(0, 0, dz >= 0 ? 1 : -1);
    }

    private int SpeedOfPush(Agent agent, Entity thing) =>
        PushSpeed != null ? World.Ask(PushSpeed, agent, thing) : UsualPushSpeed(World.Entities.WeightOf(thing));

    private Reason WhyNotPush(Agent agent, Entity thing)
    {
        if (thing.Def.Rolls == null) return Reason.Refused;
        return Rolling.WhyNotPush(thing, PushDirection(agent, thing), SpeedOfPush(agent, thing));
    }

    private void PushAway(Agent agent, Entity thing) =>
        Rolling.Push(thing, PushDirection(agent, thing), Math.Max(100, SpeedOfPush(agent, thing)), agent);
}
