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
        var flights = new FlightSim(this)
        {
            Entered = (flight, cell) =>
            {
                RefreshFlying(flight.Thing);
                _traps?.FlewInto(cell, flight.ById);
            },
        };
        AddEngineSystem(FlightSim.SystemName, StepPhase.AfterAgents, FlightSim.SystemOrder, rank: 0, flights.Step);
        flights.Attach();
        return flights;
    }

    /// <summary>Somebody has been hit, by a thing or by a blade that is part of the building (null). Only takes note.</summary>
    internal void StruckBy(Agent agent, int strength, Int3 from, Entity? thing, Agent? by, string? cause) =>
        _hazards?.Struck(agent, strength, from, thing, by, cause);

    internal bool IsBodyIn(Int3 cell) => BodyIn(cell);

    /// <summary>Would a blow break a piece? For looking ahead: changes nothing, and does not bring the structure into being.</summary>
    internal bool WouldBreak(Piece piece, int amount) =>
        _structure != null ? _structure.WouldBreak(piece, amount, DamageKind.Blunt) : StructureSim.WouldBreakFresh(World, piece, amount, DamageKind.Blunt);

    /// <summary>Removes a thing that breaks; what was in it lies in a cell or next to it.</summary>
    internal void Shatter(Entity thing, Int3 cell)
    {
        foreach (var inner in World.Entities.ContentsOf(thing).ToArray())
            if (!PutNear(inner, cell, 0)) World.Entities.Unplace(inner);
        World.Entities.Remove(thing);
    }

    /// <summary>Puts a thing into a cell or the nearest there is room in; false, and it stays where it is, if there is none.</summary>
    internal bool PutNear(Entity thing, Int3 cell, int rotation) =>
        FindRoom(thing.Def, thing, cell, rotation) is { } spot && World.Entities.PlaceInCells(thing, spot, rotation);

    /// <summary>The cell for something that comes down in a cell: that one, or for something that blocks the way the nearest with room and nobody in it.</summary>
    /// <param name="below">From the corner of its cells with the lowest coordinates to the one that comes down in the cell.</param>
    /// <param name="gone">Things taken to be there no more.</param>
    internal Int3? FindRoom(EntityDef def, Entity? thing, Int3 cell, int rotation, Int3 below = default, IReadOnlyCollection<Entity>? gone = null)
    {
        bool bulky = def.BlocksMovement && !def.FaceMounted;
        if (!bulky && World.Entities.CanPlaceInCells(def, cell - below, rotation, thing)) return cell - below;
        var cells = new List<Int3>();
        if (Fits(cell)) return cell - below;
        // It may have come down on a cell one cannot stand in; then those beside it are looked at.
        var from = Nav.IsStandable(World, cell) ? cell : Nav.SnapToStandable(World, cell);
        if (from is not { } start) return null;
        foreach (var spot in Nav.NearbyStandable(World, start, 64))
            if (Fits(spot)) return spot - below;
        return null;

        bool Fits(Int3 middle)
        {
            var at = middle - below;
            if (!World.Entities.CanPlaceInCells(def, at, rotation, thing, gone)) return false;
            if (!bulky) return true;
            cells.Clear();
            EntityStore.Footprint(def, at, rotation, cells);
            return !cells.Exists(BodyIn);
        }
    }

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
