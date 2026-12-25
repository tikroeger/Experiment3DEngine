namespace Sim;

public sealed partial class Simulation
{
    /// <summary>Place of the plans among the systems of <see cref="StepPhase.AfterWorld"/>: after the machines.</summary>
    public const int BuildingOrder = 30;

    private Builder? _building;

    /// <summary>
    /// What players build, copy, move and take down, and the plans people carry out. Made at first use, together with
    /// <see cref="Structure"/>, which it builds walls and floors with; a game that does not build pays nothing.
    /// </summary>
    public Builder Building => _building ?? CreateBuilding();

    /// <summary><see cref="Building"/> if there is one yet, without making it.</summary>
    public Builder? BuildingIfAny => _building;

    internal event Action<string, long>? BuiltNoted;
    internal void NoteBuilt(string def, long ever) => BuiltNoted?.Invoke(def, ever);

    private Builder CreateBuilding()
    {
        _ = Structure;
        var building = _building = new Builder(this);
        AddEngineSystem(Builder.StateKey, StepPhase.AfterWorld, BuildingOrder, rank: 0, _ => building.Step());
        return building;
    }

    /// <summary>What speaks against an agent paying action points for something done at once. In real time nothing.</summary>
    internal Reason WhyNotPay(Agent agent, long points)
    {
        if (NotWorking(agent) is { IsNone: false } not) return not;
        return InTurns(agent) && agent.ActionPoints < points ? Reason.NotEnoughPoints : Reason.None;
    }

    internal void PayPoints(Agent agent, long points)
    {
        if (InTurns(agent)) agent.ActionPoints -= (int)points;
    }

    /// <summary>Has an agent bring a stack it carries to a plan; what is not needed it keeps.</summary>
    public OrderResult OrderSupply(Agent agent, BuildSite site, Entity stack) => OrderWork(agent, JobNames.Supply, site.Item.Cell, stack, site.Id);

    /// <summary>Has an agent work at a plan until it is carried out. Everything it needs has to be there by the time the agent is.</summary>
    public OrderResult OrderBuild(Agent agent, BuildSite site) => OrderWork(agent, JobNames.Build, site.Item.Cell, data: site.Id);

    private BuildSite? SiteOf(WorkOrder job) => _building?.SiteById((int)Math.Clamp(job.Data.AsNumber, 0, int.MaxValue));

    private static void SiteSpots(Simulation sim, Agent agent, WorkOrder job, List<Int3> into)
    {
        if (sim.SiteOf(job) is { } site) sim.Building.SpotsAt(site, into);
    }

    private static readonly JobDef SupplyJob = new(JobNames.Supply)
    {
        Spots = SiteSpots,
        Check = (sim, _, job, _) => sim.SiteOf(job) is not { } site ? Reason.TargetGone
            : job.With is not { } stack ? Reason.MissingItem
            : !sim.Entities.IsPlainGoods(stack) || site.Needs.Of(sim.World.EntityDefs.IndexOf(stack.Def.Name)) == 0 ? Reason.WrongGoods
            : site.MissingOf(sim.World.EntityDefs.IndexOf(stack.Def.Name)) == 0 ? Reason.NothingToDo : Reason.None,
        Complete = (sim, agent, job) =>
        {
            var good = job.With!.Def;
            int n = sim.Building.BringFrom(sim.SiteOf(job)!, job.With!);
            sim._crew?.Delivered(agent, job.Target.Cell, good, n);
            return JobResult.Finished;
        },
    };

    private static readonly JobDef BuildJob = new(JobNames.Build)
    {
        Spots = SiteSpots,
        Cost = (sim, _, job) => sim.SiteOf(job) is { } site && sim.Building.DefOf(site.Item.Def) is { } def ? def.Work : new WorkCost(1, 1),
        Check = (sim, _, job, phase) => sim.SiteOf(job) is not { } site ? Reason.TargetGone
            : sim.Building.WhyNotWork(site) is var why && phase == JobPhase.Order && why == BuildReason.NotSupplied ? Reason.None : why,
        Complete = (sim, agent, job) =>
        {
            var site = sim.SiteOf(job)!;
            sim._crew?.Built(agent);
            sim.Building.WorkAt(site);
            return sim.Building.SiteById(site.Id) == site && site.Done < site.Units ? JobResult.Continue : JobResult.Finished;
        },
    };
}
