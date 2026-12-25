namespace Sim;

/// <summary>
/// What people do at a plant: turn a handwheel, throw a lever, mend a pipe. Entity types and a
/// job that a game may take over with <see cref="AddTo"/>; it can just as well set
/// <see cref="NetworkNode.Opening"/> from verbs of its own.
/// </summary>
public static class PlantHands
{
    /// <summary>State of a handwheel or lever: the name of the machine or valve it sets (<see cref="NetworkNode.Name"/>).</summary>
    public const string Sets = "sets";
    /// <summary>State of a handwheel: how much one turn changes, 1 to 1000. 250 if there is none.</summary>
    public const string Turn = "turn";
    public const string OpenMore = "open_more", OpenLess = "open_less";
    public const string Handwheel = "handwheel", Lever = "lever";
    /// <summary>
    /// The job: on a cell, takes <see cref="MendedPerUnit"/> of wear off every segment in it per unit, until none is
    /// left. Given the name of a segment kind as data it first puts a new segment of it there if there is none.
    /// </summary>
    public const string MendPipe = "mend_pipe";
    public const int MendedPerUnit = 250;
    /// <summary>There is no machine of the name a handwheel or lever says.</summary>
    public static readonly Reason NoMachine = new("no machine");

    /// <summary>Adds the entity types, unless there are some of their names, and registers verbs and job. After a load as well, like all definitions.</summary>
    public static void AddTo(Simulation sim)
    {
        AddTypes(sim.World.EntityDefs);
        sim.Verbs.Register(OpenMore, (s, _, wheel, _) => Set(s, wheel, StepOf(wheel)));
        sim.Verbs.Register(OpenLess, (s, _, wheel, _) => Set(s, wheel, -StepOf(wheel)));
        AddVerbs(sim);
        AddJob(sim);
    }

    internal static void AddTypes(EntityDefTable defs)
    {
        if (!defs.TryGet(Handwheel, out _))
            defs.Add(new EntityDef(Handwheel) { Verbs = new VerbDef[] { new(OpenMore, 1, 1), new(OpenLess, 1, 1) } });
        if (!defs.TryGet(Lever, out _))
            defs.Add(new EntityDef(Lever) { Verbs = new VerbDef[] { new(VerbNames.Toggle, 0.5, 1) } });
    }

    /// <summary>What the handwheel and the lever themselves do.</summary>
    internal static void AddVerbs(Simulation sim)
    {
        sim.Verbs.Register(Handwheel, OpenMore, (s, _, wheel, _) => Set(s, wheel, StepOf(wheel)));
        sim.Verbs.Register(Handwheel, OpenLess, (s, _, wheel, _) => Set(s, wheel, -StepOf(wheel)));
        sim.Verbs.Register(Lever, VerbNames.Toggle, (s, _, lever, _) =>
        {
            if (Machine(s, lever) is not { } node) return s.Refuse(NoMachine);
            node.Opening = node.Opening > 0 ? 0 : NetworkNode.Wide;
            if (lever.Alive) lever.Set(StateKeys.On, node.Opening > 0);
            return true;
        });
    }

    private static void AddJob(Simulation sim)
    {
        sim.Jobs.Register(new JobDef(MendPipe)
        {
            Seconds = (_, _, _) => 2,
            Stance = JobStance.Beside,
            Check = (s, _, order, _) => Worn(s, order) ? Reason.None : Reason.NothingToDo,
            Complete = (s, _, order) =>
            {
                var networks = s.Networks;
                var cell = order.Target.Cell;
                if (Missing(s, order, out ushort made)) networks.AddSegment(cell, made);
                else
                    for (ushort kind = 0; kind < networks.Catalog.Kinds.Count; kind++)
                        if (networks.Catalog.RootOf(kind) == kind) networks.Repair(cell, kind, MendedPerUnit);
                return Worn(s, order) ? JobResult.Continue : JobResult.Finished;
            },
        });
    }

    internal static int StepOf(Entity wheel) => wheel.Get(Turn).AsNumber is >= 1 and var step ? (int)Math.Min(step, NetworkNode.Wide) : 250;
    private static NetworkNode? Machine(Simulation sim, Entity control) => sim.Networks.FindNode(control.Get(Sets).AsText);

    private static bool Set(Simulation sim, Entity wheel, int by) => Open(sim, Machine(sim, wheel), by);

    internal static bool Open(Simulation sim, NetworkNode? node, int by)
    {
        if (node == null) return sim.Refuse(NoMachine);
        int before = node.Opening;
        node.Opening = before + by;
        return node.Opening != before || sim.Refuse(Reason.AlreadyDone);
    }

    private static bool Missing(Simulation sim, WorkOrder order, out ushort kind)
    {
        kind = 0;
        return order.Data.Kind == EntityValueKind.Text && sim.Networks.Catalog.TryKindId(order.Data.AsText, out kind)
            && sim.Networks.NetworkAt(order.Target.Cell, kind) < 0;
    }

    private static bool Worn(Simulation sim, WorkOrder order)
    {
        if (order.Target.Kind != JobTargetKind.Cell) return false;
        if (Missing(sim, order, out _)) return true;
        for (ushort kind = 0; kind < sim.Networks.Catalog.Kinds.Count; kind++)
            if (sim.Networks.WearOf(order.Target.Cell, kind) > 0) return true;
        return false;
    }
}
