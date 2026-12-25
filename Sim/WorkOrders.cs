namespace Sim;

// Work orders: an agent walks to where a job can be done and then does it in timed units —
// scoops of a shovel, the single act of opening a door, whatever a game defines (JobDef, see
// Jobs.cs). The part that is the same for every job is here: choosing the standing spot,
// walking there, timing, action points in turn-based mode, giving up when the agent can no
// longer work, and telling about all of it. Shovelling, at the end of this file, and
// interacting with entities (Interaction.cs) are two such jobs.
//
// A job a save names but nobody has registered fails with Reason.UnknownJob at the first step.
public sealed partial class Simulation
{
    /// <summary>The kinds of timed work agents can be given. See <see cref="JobDef"/>.</summary>
    public JobRegistry Jobs { get; } = BuiltInJobs();

    /// <summary>Raised when an agent has got to its place of work and begins. Once per job.</summary>
    public event Action<Agent, WorkOrder>? WorkStarted;
    /// <summary>Raised when a job is done: after its last unit, when the agent is free again.</summary>
    public event Action<Agent, WorkOrder>? WorkCompleted;
    /// <summary>
    /// Raised when a job that had been ordered ends without being done, on the way there or in
    /// the middle of it, and why: also when it was cancelled, or replaced by another order. The
    /// agent is free (or at its new order) by then. A job of many units may have done some; see <see cref="WorkOrder.UnitsDone"/>.
    /// </summary>
    public event Action<Agent, WorkOrder, Reason>? WorkFailed;

    /// <summary>How far an agent is with the unit of work it is at, 0 to 1. 0 while it is still on the way or has nothing to do.</summary>
    public double WorkProgress(Agent agent)
    {
        if (!agent.Working || Jobs.Find(agent.Work!.Name) is not { } def) return 0;
        // A cost not settled yet is not settled here: looking must not change the game.
        double seconds = agent.Work.Cost?.Seconds ?? def.Cost?.Invoke(this, agent, agent.Work).Bounded.Seconds ?? def.Seconds(this, agent, agent.Work);
        return seconds > 0 ? Math.Clamp(agent.WorkTimer / seconds, 0, 1) : 0;
    }

    /// <summary>
    /// Gives an agent a job to do: it walks to the nearest spot it can be done from, with a lift or another
    /// mover if that is quicker or the only way (section 24 of DESIGN.md), and does
    /// it there. In turn-based mode it walks as far as the action points left allow: if that is
    /// not all the way the job ends there with <see cref="Reason.NotEnoughPoints"/>, to be
    /// ordered again next turn. An agent already in place must be able to pay for one unit, and one that is not for a step. If refused, the answer says why and nothing has changed.
    /// </summary>
    /// <param name="job">Name of a job registered in <see cref="Jobs"/>.</param>
    /// <param name="target">A cell, a face or an entity.</param>
    /// <param name="with">Something the agent carries and uses for it.</param>
    /// <param name="data">Anything else the job needs to know. Saved with the order.</param>
    public OrderResult OrderWork(Agent agent, string job, JobTarget target, Entity? with = null, EntityValue data = default) =>
        StartWork(agent, new WorkOrder(job, target, with, data));

    // The functions of a job (and through the job "interact" the game's terms for verbs) are the
    // game's own. The five methods below ask them. After each, whoever goes on has to see whether
    // the job is still there: a file may have been loaded, the agent sent elsewhere, the target
    // removed. If one throws, the job is dropped, or it would throw again in every step and nobody after this agent would ever act.

    /// <summary>What speaks against a job at a moment, apart from the agent and the way there.</summary>
    private Reason Obstacle(Agent agent, WorkOrder job, JobDef def, JobPhase phase)
    {
        if (SomethingMissing(agent, job, def) is { IsNone: false } missing) return missing;
        try { return def.Check?.Invoke(this, agent, job, phase) ?? Reason.None; }
        catch { DropFailed(agent, job); throw; }
    }

    private int PointsFor(Agent agent, WorkOrder job, JobDef def)
    {
        try { return def.Cost != null ? SettledCost(agent, job, def).ActionPoints : Math.Max(0, def.ActionPoints(this, agent, job)); }
        catch { DropFailed(agent, job); throw; }
    }

    private double SecondsFor(Agent agent, WorkOrder job, JobDef def)
    {
        try { return def.Cost != null ? SettledCost(agent, job, def).Seconds : def.Seconds(this, agent, job); }
        catch { DropFailed(agent, job); throw; }
    }

    private void SpotsFor(Agent agent, WorkOrder job, JobDef def, List<Int3> into)
    {
        try { ListSpots(agent, job, def, into); }
        catch { DropFailed(agent, job); throw; }
    }

    private Int3? EffectFor(Agent agent, WorkOrder job, JobDef def)
    {
        try { return def.Effect?.Invoke(this, agent, job); }
        catch { DropFailed(agent, job); throw; }
    }

    private void DropFailed(Agent agent, WorkOrder job)
    {
        if (agent.Work != job) return;
        agent.Work = null;
        _movers?.Forget(agent, job);
    }

    /// <summary>Asked for once: when the order is accepted. (A job from an older save has none yet and gets it at its first step.)</summary>
    private WorkCost SettledCost(Agent agent, WorkOrder job, JobDef def) => job.Cost ??= def.Cost!(this, agent, job).Bounded;

    private Reason SomethingMissing(Agent agent, WorkOrder job, JobDef def)
    {
        if (job.Target.Entity is { } target && (!target.Alive || target.Store != World.Entities)) return Reason.TargetGone;
        if (job.With is not { } with) return Reason.None;
        return !with.Alive || with.Store != World.Entities || (!def.OwnItemRules && World.Entities.CarrierOf(with) != agent.Id) ? Reason.MissingItem : Reason.None;
    }

    private Reason NotWorking(Agent agent) =>
        !agent.Present ? Reason.AgentAway : _falling?.IsFalling(agent) == true ? Reason.Falling : InTurns(agent) && agent != ActiveAgent ? Reason.NotYourTurn : !agent.CanWork ? Reason.CannotWork : Reason.None;

    /// <summary>
    /// What an order to work comes to: the walk, or the way with movers; neither if there is nowhere to go for it.
    /// In turns also the place to work from, which the walk may not get to with the points left.
    /// </summary>
    private readonly record struct WorkPlan(List<Int3>? Path, List<int>? Costs, MoverSim.ToWork? Ride, Int3? Spot = null, MoverSim.TurnTrip? InTurn = null);

    private OrderResult StartWork(Agent agent, WorkOrder job)
    {
        if (PlanWork(agent, job, out var plan) is { IsNone: false } why) return why;
        if (plan is { Ride: null, InTurn: null, Path: null }) StopWalking(agent);
        // (Before the old job is taken: told the same again on the point of getting on a lift, it gets on.)
        SetOutToWork(agent, job, plan);
        var before = TakeWork(agent, Reason.Replaced);
        agent.Work = job;
        agent.WorkTimer = 0;
        TellFailed(agent, before, Reason.Replaced);
        return OrderResult.Ok;
    }

    private void SetOutToWork(Agent agent, WorkOrder job, in WorkPlan plan)
    {
        if (plan.Ride is { } ride)
        {
            _movers!.SetOut(agent, ride, job);
            return;
        }
        if (plan.InTurn is { } trip)
        {
            _movers!.SetOutInTurn(agent, trip, job);
            return;
        }
        _movers?.Forget(agent);
        if (plan.Costs != null) FollowTurn(agent, plan.Path!, plan.Costs);
        else if (plan.Path != null) Follow(agent, plan.Path);
    }

    /// <summary>All that an order to work asks and looks for, changing nothing but the job's own cost.</summary>
    private Reason PlanWork(Agent agent, WorkOrder job, out WorkPlan plan) => AtItsPlace(job, PlanWay(agent, job, out plan));

    private Reason PlanWay(Agent agent, WorkOrder job, out WorkPlan plan)
    {
        plan = default;
        if (NotWorking(agent) is { IsNone: false } not) return not;
        if (Jobs.Find(job.Name) is not { } def) return Reason.UnknownJob;

        // First all that the game is asked, the cost included, which is settled with this.
        using var asking = World.Telling();
        int loads = World.LoadCount;
        var why = Obstacle(agent, job, def, JobPhase.Order);
        if (World.LoadCount != loads) return Reason.Cancelled;
        if (!why.IsNone) return why;
        List<Int3>? spots = null;
        if (!DoneAnywhere(agent, job, def))
        {
            spots = new List<Int3>(12);
            SpotsFor(agent, job, def, spots);
            if (World.LoadCount != loads) return Reason.Cancelled;
            if (spots.Count == 0) return Reason.OutOfReach;
        }
        int points = def.Cost != null || InTurns(agent) ? PointsFor(agent, job, def) : 0;
        if (World.LoadCount != loads) return Reason.Cancelled;
        why = NotWorking(agent); // the answers may have come with changes
        if (why.IsNone) why = SomethingMissing(agent, job, def);
        if (!why.IsNone) return why;

        if (spots == null)
        {
            // No walking, it just takes the time.
            NeverEnoughPoints |= InTurns(agent) && points > agent.MaxActionPoints;
            return InTurns(agent) && agent.ActionPoints < points ? Reason.NotEnoughPoints : Reason.None;
        }
        var standing = StandingOf(agent);
        if (standing.InTurns)
        {
            why = WayToWorkInTurn(agent, job, points, standing.Start, spots, out var path, out var costs, out var spot);
            plan = new WorkPlan(path, costs, null, spot);
            if (why == Reason.Unreachable && _movers != null && spots.Count > 0)
            {
                why = After(agent, standing, Reason.None);
                if (!why.IsNone) return why;
                var trip = _movers.RideInTurn(agent, spots, out why);
                if (trip is { } t) why = _movers.CannotBegin(agent, t);
                plan = new WorkPlan(null, null, null, null, trip);
            }
        }
        else why = WayToWork(agent, standing.Start, spots, out plan);
        // The game's terms for doors on the way may have come with changes too.
        var changed = NotWorking(agent);
        if (changed.IsNone) changed = SomethingMissing(agent, job, def);
        return changed.IsNone ? After(agent, standing, why) : changed;
    }

    /// <summary>An order has come upon something that costs more points than the agent ever has, so it is no use to wait for the next turn. Whoever wants to know sets it to false before (<see cref="Crew"/>).</summary>
    internal bool NeverEnoughPoints { get; set; }

    private Reason WayToWork(Agent agent, Int3 start, List<Int3> spots, out WorkPlan plan)
    {
        // Where there are lifts to ride, the way may lead through them (Sim/Movers/MoverSim.Trips.cs).
        if (_movers?.WayToWork(agent, start, spots) is { } found)
        {
            bool rides = found.Under != null || found.Way?.Mover != null;
            plan = rides ? new WorkPlan(null, null, found) : new WorkPlan(found.Way?.Walk, null, null);
            return rides || found.Way != null ? Reason.None : Reason.Unreachable;
        }
        plan = new WorkPlan(WayOnFoot(agent, start, spots, spot => Nav.FindPath(World, start, spot, wadeBonus: agent.WadeBonus, mover: agent)), null, null);
        return plan.Path == null ? Reason.Unreachable : Reason.None;
    }

    /// <summary>
    /// The shortest way to one of some cells, what the game adds to it included; among equals to the first of them. The nearest as the crow flies are looked
    /// at first: no way is shorter than that, so most of the others need no search.
    /// </summary>
    /// <param name="find">The way to one of them.</param>
    internal List<Int3>? WayOnFoot(Agent agent, Int3 start, IReadOnlyList<Int3> spots, Func<Int3, List<Int3>?> find)
    {
        List<Int3>? best = null;
        float shortest = 0;
        int chosen = -1;
        foreach (var (least, i) in spots.Select((s, i) => (Least: Math.Max(Math.Abs(s.X - start.X), Math.Abs(s.Z - start.Z)) + 1, i)).Order())
        {
            if (best != null && (least > shortest || (least == shortest && i > chosen))) continue;
            var spot = spots[i];
            // The cell the agent is already in will do even if snow has slid into it since.
            if (!Nav.IsStandable(World, spot, ignoreFill: spot == start, agent.WadeBonus, agent)) continue;
            if (find(spot) is not { } path) continue;
            float length = Ways.Length(World, agent, path);
            if (best == null || length < shortest || (length == shortest && i < chosen)) (best, shortest, chosen) = (path, length, i);
        }
        return best;
    }

    /// <summary>Where a job can be done from, for one on its way to it. Empty if nowhere, or if the agent has it no more.</summary>
    internal List<Int3> SpotsOf(Agent agent, WorkOrder job)
    {
        var spots = new List<Int3>(12);
        int loads = World.LoadCount;
        if (Jobs.Find(job.Name) is { } def) SpotsFor(agent, job, def, spots);
        if (World.LoadCount != loads || agent.Work != job) spots.Clear();
        return spots;
    }

    /// <summary>
    /// An agent on its way to a job looks for the way once more from where it is now: after a ride, or
    /// when the mover it waits for is gone. Raises nothing. If there is no way, the job is still the agent's: the caller sees to that.
    /// </summary>
    internal Reason WorkAgain(Agent agent, WorkOrder job)
    {
        if (Jobs.Find(job.Name) is not { } def) return Reason.UnknownJob;
        var plan = default(WorkPlan);
        if (SomethingMissing(agent, job, def) is { IsNone: false } missing) return missing;
        if (!DoneAnywhere(agent, job, def)) // (it may have come into the agent's hands)
        {
            var spots = SpotsOf(agent, job);
            if (agent.Work != job) return Reason.Cancelled;
            if (spots.Count == 0) return Reason.OutOfReach;
            var standing = StandingOf(agent);
            var why = WayToWork(agent, standing.Start, spots, out plan);
            why = After(agent, standing, why);
            if (!why.IsNone) return why;
        }
        SetOutToWork(agent, job, plan);
        return Reason.None;
    }

    /// <summary>The way to a job with a mover has come to nothing.</summary>
    internal void FailWorkOnTheWay(Agent agent, Reason why)
    {
        if (agent.Work is { } job) job.Away = false;
        FailWork(agent, why);
    }

    /// <summary>
    /// What <see cref="OrderWork"/> would answer, and the way the agent would take, without ordering
    /// anything: as <see cref="PreviewMove"/>, to whichever place the job would be done from, with rides
    /// (<see cref="MoveRoute.Ride"/>) and all. Null without a way, and also if the job is done wherever the agent
    /// is. What the work itself takes comes on top of the way; for a verb see <see cref="ActionOn"/>.
    /// In turn-based mode it is the whole way, also if the points left do not reach that far
    /// (<see cref="MoveRoute.Within"/>), and there is one with <see cref="Reason.NotEnoughPoints"/> too.
    /// </summary>
    public OrderResult PreviewWork(Agent agent, string job, JobTarget target, out MoveRoute? route, Entity? with = null, EntityValue data = default)
    {
        route = null;
        var order = new WorkOrder(job, target, with, data);
        var why = PlanWork(agent, order, out var plan);
        if (!why.IsNone && why != Reason.NotEnoughPoints) return why;
        if (plan.Spot is { } spot)
        {
            // The same search as the order's, so it is the way that will be walked.
            var standing = StandingOf(agent);
            var whole = new TurnRoutes(this, standing.Start, agent.WadeBonus, agent).To(spot);
            why = After(agent, standing, why);
            if (why.IsNone || why == Reason.NotEnoughPoints) route = whole;
            return why;
        }
        if (plan.InTurn is { } trip)
        {
            var standing = StandingOf(agent);
            var whole = _movers!.RouteInTurn(agent, trip, new TurnRoutes(this, standing.Start, agent.WadeBonus, agent));
            why = After(agent, standing, why);
            if (why.IsNone || why == Reason.NotEnoughPoints) route = whole;
            return why;
        }
        if (!why.IsNone) return why;
        if (plan.Path is { } path) route = new MoveRoute(path, new int[path.Count], path.Count - 1, WalkingTime(agent, path));
        else if (plan.Ride is { } ride)
        {
            var standing = StandingOf(agent);
            var found = ride.Under is { } under ? MoverSim.RidingOn(agent, under) : _movers!.Foretell(agent, ride.Way!); // asks about doors at the decks once more
            why = After(agent, standing, Reason.None);
            if (!why.IsNone) return why;
            route = found;
        }
        return OrderResult.Ok;
    }

    /// <summary>What <see cref="OrderInteract"/> would answer, and the way; see <see cref="PreviewWork"/>.</summary>
    public OrderResult PreviewInteract(Agent agent, Entity target, string verb, out MoveRoute? route, Entity? with = null) =>
        PreviewWork(agent, JobNames.Interact, target, out route, with, verb);

    private Reason WayToWorkInTurn(Agent agent, WorkOrder job, int points, Int3 start, List<Int3> spots, out List<Int3>? path, out List<int>? costs, out Int3? cheapest)
    {
        path = null;
        costs = null;
        cheapest = null;
        // One search from the agent, no further than its points reach, covers every spot.
        var (reach, _) = TurnSearch(start, agent.ActionPoints, null, agent.WadeBonus, agent);
        int bestCost = int.MaxValue;
        bool taken = false;
        spots.RemoveAll(spot =>
        {
            if (!Nav.IsStandable(World, spot, ignoreFill: spot == start, agent.WadeBonus, agent)) return true;
            bool held = IsOccupied(spot, agent);
            taken |= held;
            return held;
        });
        if (spots.Count == 0) return taken ? Reason.Occupied : Reason.Unreachable;
        foreach (var spot in spots)
            if (agent.ActionPoints >= 0 && reach.RankSoFar(spot) is { } rank && rank < bestCost) (cheapest, bestCost) = (spot, rank);
        // Too far for this turn: towards the nearest.
        cheapest ??= TurnSearch(start, int.MaxValue, spots, agent.WadeBonus, agent).Reached;
        if (cheapest is not { } chosen) return Reason.Unreachable;

        if (chosen == start)
        {
            NeverEnoughPoints |= points > agent.MaxActionPoints;
            if (agent.ActionPoints < points) return Reason.NotEnoughPoints;
            (path, costs) = (new List<Int3> { start }, new List<int> { 0 });
            return Reason.None;
        }
        if (PlanTurn(agent, start, chosen, agent.ActionPoints, out var why) is not { } plan) return why;
        job.Short = plan.Path[^1] != chosen;
        (path, costs) = plan;
        return Reason.None;
    }

    /// <summary>Nothing to walk to: the job says so, or its target is in the agent's own hands.</summary>
    private bool DoneAnywhere(Agent agent, WorkOrder job, JobDef def) =>
        job.Target.Entity is { } e ? World.Entities.CarrierOf(e) == agent.Id || (def.Stance == JobStance.Anywhere && def.Spots == null)
            : def.Stance == JobStance.Anywhere && def.Spots == null;

    private void ListSpots(Agent agent, WorkOrder job, JobDef def, List<Int3> into)
    {
        var target = job.Target;
        if (def.Spots != null) def.Spots(this, agent, job, into);
        else if (def.Stance == JobStance.On)
        {
            if (target.Entity is { } e) into.AddRange(World.Entities.CellsOf(World.Entities.Outermost(e)));
            else into.Add(target.Cell);
            if (target.Kind == JobTargetKind.Face) into.Add(target.Face.Opposite);
        }
        else if (target.Entity is { } e) into.AddRange(PlacesFor(job) == null ? InteractionSpots(e) : InteractionSpots(e, job.Name == JobNames.Interact ? job.Data.AsText : job.Name, job.Data.AsText));
        else if (target.Kind == JobTargetKind.Face) AddFaceSpots(target.Face, FaceSide.Both, into);
        else AddSpotsBeside(target.Cell, into);
        if (World.Climbs != null) LeaveOutPerches(job, into);
    }

    /// <summary>Nobody works hanging on a ladder, or on steep stairs. Something done in passing (<see cref="JobNames.Interact"/>) they do from there if there is no other place for it.</summary>
    private void LeaveOutPerches(WorkOrder job, List<Int3> spots)
    {
        if (job.Name == JobNames.Interact && !spots.Exists(c => !Nav.IsPerch(World, c) && Nav.IsStandable(World, c, ignoreFill: true))) return;
        spots.RemoveAll(c => Nav.IsPerch(World, c));
    }

    /// <summary>Is the agent, where it stands now, able to do the job? Also turns it to face the work.</summary>
    private bool InPosition(Agent agent, WorkOrder job, JobDef def)
    {
        if (!DoneAnywhere(agent, job, def))
        {
            // Lent out while in use, in case a job's own functions lead back here.
            var spots = _spotsAtHand ?? new List<Int3>(12);
            _spotsAtHand = null;
            spots.Clear();
            int loads = World.LoadCount;
            SpotsFor(agent, job, def, spots);
            if (World.LoadCount != loads) return false;
            bool there = spots.Contains(agent.Cell);
            _spotsAtHand = spots;
            if (!there) return false;
        }
        if (CentreOf(job.Target) is (var x, var z))
        {
            double dx = x - agent.X, dz = z - agent.Z;
            if (dx * dx + dz * dz > 1e-8) agent.Facing = Math.Atan2(dx, dz);
        }
        return true;
    }

    private List<Int3>? _spotsAtHand;

    /// <summary>The middle of what is worked on, seen from above; null if it is not in the world but in somebody's hands.</summary>
    private (double X, double Z)? CentreOf(JobTarget target)
    {
        if (target.Kind == JobTargetKind.Cell) return (target.Cell.X + 0.5, target.Cell.Z + 0.5);
        if (target.Kind == JobTargetKind.Face) return OnFace(target.Face, 0.5, 0.5);

        var e = World.Entities.Outermost(target.Entity!);
        if (e.Placement == EntityPlacement.Cells)
        {
            var size = e.Def.FaceMounted ? new Int3(1, 1, 1) : e.Size;
            return (e.Cell.X + size.X / 2.0, e.Cell.Z + size.Z / 2.0);
        }
        return e.Placement == EntityPlacement.Face ? OnFace(new FaceRef(e.Cell, e.Axis), e.Def.Size.X / 2.0, e.Def.Size.Z / 2.0) : null;

        static (double, double) OnFace(FaceRef face, double halfWidth, double halfDepth) => face.Axis switch
        {
            Axis.X => (face.Cell.X, face.Cell.Z + halfWidth),
            Axis.Z => (face.Cell.X + halfWidth, face.Cell.Z),
            _ => (face.Cell.X + halfWidth, face.Cell.Z + halfDepth),
        };
    }

    /// <summary>Takes action points for something about to be done; see <see cref="Refund"/>.</summary>
    private (int Points, int Session, int Round) Charge(Agent agent, int points)
    {
        agent.ActionPoints -= points;
        return (points, _session, Round);
    }

    /// <summary>Gives the points back if it came to nothing — unless the round has moved on meanwhile and they were refilled anyway.</summary>
    private void Refund(Agent agent, (int Points, int Session, int Round) bill)
    {
        if (bill.Session == _session && bill.Round == Round) agent.ActionPoints += bill.Points;
    }

    /// <summary>
    /// Takes an agent's job away and returns it, for <see cref="TellFailed"/> once everything
    /// else is in order. Null if it had none, or if the job's effect is just happening: then the job itself sees how it ends.
    /// </summary>
    private WorkOrder? TakeWork(Agent agent, Reason why)
    {
        var job = agent.Work;
        agent.Work = null;
        if (job is { Away: true }) _movers?.Forget(agent, job);
        if (job is not { Completing: true }) return job;
        job.EndedBy = why;
        return null;
    }

    private void TellFailed(Agent agent, WorkOrder? job, Reason why)
    {
        if (job == null) return;
        _crew?.Interrupted(agent, why);
        using (World.As(null)) WorkFailed?.Invoke(agent, job, why);
    }

    private void FailWork(Agent agent, Reason why)
    {
        why = AtItsPlace(agent.Work, why);
        TellFailed(agent, TakeWork(agent, why), why);
    }

    /// <summary>One tick of an agent that has arrived and is at its job.</summary>
    private void StepWork(Agent agent, WorkOrder job)
    {
        if (job.Away) return; // waits for a lift or rides on one
        if (Jobs.Find(job.Name) is not { } def)
        {
            FailWork(agent, Reason.UnknownJob);
            return;
        }
        int loads = World.LoadCount;
        // To be seen after each call of a function of the game or a handler: they may have had other plans.
        bool Over() => World.LoadCount != loads || agent.Work != job || agent.Path != null;

        if (job.Short)
        {
            // This is as far as the points went. Real time has come since: on it goes.
            job.Short = false;
            var spots = new List<Int3>(12);
            SpotsFor(agent, job, def, spots);
            if (Over()) return;
            var why = Reason.NotEnoughPoints;
            if (!InTurns(agent))
            {
                var standing = StandingOf(agent);
                why = After(agent, standing, WayToWork(agent, agent.Cell, spots, out var plan));
                if (Over()) return;
                if (why.IsNone) SetOutToWork(agent, job, plan);
            }
            if (!why.IsNone) FailWork(agent, why);
            if (!why.IsNone || agent.Path != null || job.Away) return;
        }
        bool inPosition = InPosition(agent, job, def);
        if (Over()) return;
        if (!inPosition)
        {
            FailWork(agent, Reason.OutOfReach); // ended up somewhere it cannot work from, e.g. the route was cut
            return;
        }
        if (!agent.CanWork)
        {
            FailWork(agent, Reason.CannotWork);
            return;
        }
        int points = InTurns(agent) ? PointsFor(agent, job, def) : 0;
        if (Over()) return;
        if (agent.ActionPoints < points)
        {
            FailWork(agent, Reason.NotEnoughPoints); // cannot afford another unit this turn
            return;
        }

        if (agent.WorkTimer == 0)
        {
            var obstacle = Obstacle(agent, job, def, JobPhase.Start);
            if (Over()) return;
            if (!obstacle.IsNone)
            {
                FailWork(agent, obstacle);
                return;
            }
        }
        var effect = EffectFor(agent, job, def);
        if (Over()) return;
        job.EffectCell = effect;
        if (!job.Started)
        {
            job.Started = true;
            using (World.Telling()) WorkStarted?.Invoke(agent, job);
            if (Over()) return;
            points = InTurns(agent) ? PointsFor(agent, job, def) : 0;
            if (Over()) return;
            if (agent.ActionPoints < points) // or spent them on something else
            {
                FailWork(agent, Reason.NotEnoughPoints);
                return;
            }
        }

        agent.WorkTimer += TickSeconds;
        double seconds = SecondsFor(agent, job, def);
        if (Over() || agent.WorkTimer < seconds) return;
        agent.WorkTimer = 0;
        var late = Obstacle(agent, job, def, JobPhase.Finish);
        if (Over()) return;
        if (!late.IsNone)
        {
            FailWork(agent, late);
            return;
        }

        // Paid first: what the unit does may end the turn, and the bill must not land in the next round.
        var bill = Charge(agent, points);
        job.Completing = true;
        JobResult result;
        try
        {
            using (World.As(agent)) result = def.Complete(this, agent, job);
        }
        catch
        {
            // Something listening to the effect failed. The unit is not done a second time.
            if (agent.Work == job) agent.Work = null;
            throw;
        }
        finally { job.Completing = false; }
        if (World.LoadCount != loads) return;
        bool failed = !result.Failure.IsNone;
        if ((failed || !result.More) && agent.Work == job) agent.Work = null;
        if (failed)
        {
            Refund(agent, bill);
            using (World.Telling()) WorkFailed?.Invoke(agent, job, result.Failure);
            return;
        }
        job.UnitsDone++;
        job.EffectCell = null; // the next unit chooses anew
        using (World.As(agent)) def.Done?.Invoke(this, agent, job);
        if (World.LoadCount != loads) return;
        using var telling = World.Telling();
        if (!result.More) WorkCompleted?.Invoke(agent, job);
        else if (!job.EndedBy.IsNone) WorkFailed?.Invoke(agent, job, job.EndedBy);
    }

    // ---- shovelling ----

    private static JobRegistry BuiltInJobs()
    {
        var jobs = new JobRegistry();
        jobs.Register(ShovelJob);
        jobs.Register(InteractJob);
        jobs.Register(LoadJob);
        jobs.Register(UnloadJob);
        jobs.Register(RepairJob);
        jobs.Register(MendJob);
        jobs.Register(TakeOffJob);
        jobs.Register(PickUpJob);
        jobs.Register(PutDownJob);
        jobs.Register(PutOnJob);
        jobs.Register(SupplyJob);
        jobs.Register(BuildJob);
        jobs.Register(ThrowJob);
        return jobs;
    }

    /// <summary>Clearing snow or sand out of a cell, scoop by scoop, from a cell beside it.</summary>
    private static readonly JobDef ShovelJob = new(JobNames.Shovel)
    {
        Seconds = (_, agent, _) => agent.ShovelSeconds,
        ActionPoints = (sim, _, _) => sim.ShovelActionPoints,
        Spots = (sim, _, job, into) =>
        {
            var target = job.Target.Cell;
            foreach (var (dx, dz) in Around)
            for (int dy = -1; dy <= 1; dy++)
            {
                var spot = new Int3(target.X + dx, target.Y + dy, target.Z + dz);
                if (!sim.Walled(new Int3(spot.X, target.Y, spot.Z), target)) into.Add(spot);
            }
        },
        // Not at the start of a scoop: a swing at what has just slid away comes to nothing at its end.
        Check = (sim, _, job, phase) => phase == JobPhase.Start || sim.HoldsGranular(job.Target.Cell) ? Reason.None : Reason.NothingToDo,
        Complete = (sim, agent, job) =>
        {
            var target = job.Target.Cell;
            var (mat, amt) = sim.World.GetFill(target);
            int moved = Math.Min(amt, agent.ShovelSize);
            if (sim.AimScoop(agent, job) is not { } landing) return JobResult.Failed(Reason.NoRoom);
            bool thrown = false;
            sim.World.InOneGo(() =>
            {
                if (!sim.Materials.Deposit(landing.X, landing.Z, sim.ThrowTop(target, agent.Cell, landing), mat, moved)) return;
                thrown = true;
                sim.World.SetFill(target, mat, (byte)(amt - moved));
                job.Scoop = new Scoop(agent, target, landing, mat, moved);
            });
            if (!thrown) return JobResult.Failed(Reason.NoRoom);
            return amt == moved ? JobResult.Finished : JobResult.Continue;
        },
        Effect = (sim, agent, job) => sim.AimScoop(agent, job),
        Done = (sim, agent, job) =>
        {
            int loads = sim.World.LoadCount;
            using var nobody = sim.World.As(null);
            sim.ScoopLanded?.Invoke(job.Scoop);
            if (sim.World.LoadCount == loads) sim.Scooped?.Invoke(agent, job.Scoop.Amount);
        },
    };

    private bool HoldsGranular(Int3 cell)
    {
        var (mat, amt) = World.GetFill(cell);
        return amt > 0 && World.Materials[mat].Kind == MaterialKind.Granular;
    }

    /// <summary>A thin wall, a shut door or a window between two neighbouring cells: no reaching through.</summary>
    private bool Walled(Int3 beside, Int3 target) =>
        World.WallBetween(beside, target) || (World.Blockers != null && World.Entities.FaceShuts(FaceRef.Between(beside, target)));

    /// <summary>The cells from which one reaches a cell: beside it, at most one level up or down, with nothing solid between.</summary>
    internal List<Int3> SpotsBeside(Int3 cell)
    {
        var spots = new List<Int3>();
        AddSpotsBeside(cell, spots);
        return spots;
    }

    /// <summary>The same, added to a list.</summary>
    private void AddSpotsBeside(Int3 cell, List<Int3> into)
    {
        foreach (var (dx, dz) in Around)
        {
            var beside = new Int3(cell.X + dx, cell.Y, cell.Z + dz);
            if (Walled(beside, cell)) continue;
            foreach (int dy in stackalloc[] { 0, -1, 1 })
            {
                var spot = new Int3(beside.X, cell.Y + dy, beside.Z);
                if (dy > 0 && World.HasFloorIn(spot)) continue; // not through the floor one stands on
                into.Add(spot);
            }
        }
    }
}
