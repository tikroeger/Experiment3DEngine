namespace Sim;

public sealed partial class Simulation
{
    private FlightSim? _flights;

    /// <summary>
    /// What flies: thrown stones, darts, a vase. Created on first use, so a game in which nothing is thrown
    /// pays nothing. A file that holds something in flight brings it back by itself.
    /// </summary>
    public FlightSim Flights => _flights ??= CreateFlights();

    private FlightSim CreateFlights()
    {
        var flights = new FlightSim(this) { Entered = (flight, _) => RefreshFlying(flight.Thing) };
        AddEngineSystem(FlightSim.SystemName, StepPhase.AfterAgents, FlightSim.SystemOrder, rank: 0, flights.Step);
        flights.Attach();
        return flights;
    }

    /// <summary>Somebody has been hit by a thing. Only takes note.</summary>
    internal void StruckBy(Agent agent, int strength, Int3 from, Entity thing, Agent? by, string? cause) =>
        _hazards?.Struck(agent, strength, from, thing, by, cause);

    internal bool IsBodyIn(Int3 cell) => BodyIn(cell);

    /// <summary>Would a blow break a piece? For looking ahead: changes nothing, and does not bring the structure into being.</summary>
    internal bool WouldBreak(Piece piece, int amount) =>
        _structure != null ? _structure.WouldBreak(piece, amount, DamageKind.Blunt) : StructureSim.WouldBreakFresh(World, piece, amount, DamageKind.Blunt);

    /// <summary>
    /// Has an agent throw something it carries (in hand or in an open bag) into a cell, from where it stands: the job
    /// <see cref="JobNames.ThrowAt"/>. Refused with <see cref="Reason.OutOfReach"/> if it cannot throw that far;
    /// that something is in the way is no reason, and shown by <see cref="FlightSim.PlanThrow(Agent, Entity, Int3)"/>.
    /// </summary>
    public OrderResult OrderThrow(Agent agent, Entity item, Int3 target) => OrderWork(agent, JobNames.ThrowAt, target, item);

    /// <summary>Has an agent throw something at a thing in the world: a vase, a lever, a tripwire.</summary>
    public OrderResult OrderThrow(Agent agent, Entity item, Entity target) => OrderWork(agent, JobNames.ThrowAt, target, item);

    /// <summary>Has an agent throw something at somebody: at where they are when it leaves the hand.</summary>
    public OrderResult OrderThrow(Agent agent, Entity item, Agent target) => OrderWork(agent, JobNames.ThrowAt, target.Cell, item, target.Id);

    private static ThrowPlan? PlanThrow(Simulation sim, Agent agent, WorkOrder job)
    {
        if (job.With is not { } item) return null;
        if (job.Target.Entity is { } thing) return sim.Flights.PlanThrow(agent, item, thing);
        if (job.Data.Kind != EntityValueKind.Number) return sim.Flights.PlanThrow(agent, item, job.Target.Cell);
        return sim.AgentById((int)Math.Clamp(job.Data.AsNumber, -1, int.MaxValue)) is { } target ? sim.Flights.PlanThrow(agent, item, target) : null;
    }

    private static readonly JobDef ThrowJob = new(JobNames.ThrowAt)
    {
        Stance = JobStance.Anywhere,
        Cost = (sim, _, _) => sim.Flights.ThrowCost,
        Check = (sim, agent, job, _) =>
            job.With == null ? Reason.MissingItem
            : job.Target.Kind == JobTargetKind.Face ? Reason.Refused
            : PlanThrow(sim, agent, job) == null ? Reason.OutOfReach : Reason.None,
        Effect = (sim, _, job) => job.Target.Entity?.Cell ?? job.Target.Cell,
        Complete = (sim, agent, job) =>
            PlanThrow(sim, agent, job) is { } plan && sim.Flights.Throw(agent, job.With!, plan) != null ? JobResult.Finished : JobResult.Failed(Reason.OutOfReach),
    };
}
