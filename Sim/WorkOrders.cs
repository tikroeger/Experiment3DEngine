namespace Sim;

/// <summary>What one unit of work came to.</summary>
internal enum WorkResult
{
    /// <summary>It could not be done; the job is dropped and nothing is charged.</summary>
    Failed,
    /// <summary>Done, and there is more of the same to do.</summary>
    Continue,
    /// <summary>Done, and that was the last of it.</summary>
    Finished,
}

/// <summary>
/// A work order: a job an agent walks to and then carries out in timed units — scoops of
/// a shovel, or the single act of opening a door. The simulation does the part that is
/// the same for every job (choosing the standing spot, walking there, timing, action
/// points in turn-based mode, giving up when the agent can no longer work); a subclass
/// says where one can stand, how long a unit takes and what it does.
/// </summary>
internal abstract class Work
{
    /// <summary>Cells the job can be done from, in order of preference among equally near ones. Need not be standable.</summary>
    public abstract void Spots(Simulation sim, Agent agent, List<Int3> into);

    /// <summary>Is the agent, where it stands now, able to do the job? Also turns it to face the work.</summary>
    public abstract bool InPosition(Simulation sim, Agent agent);

    /// <summary>Seconds one unit takes.</summary>
    public abstract double Seconds(Simulation sim, Agent agent);

    /// <summary>Action points one unit costs in turn-based mode.</summary>
    public abstract int Points(Simulation sim, Agent agent);

    /// <summary>Does one unit. The agent's job has already been cleared if the result is not Continue.</summary>
    public abstract WorkResult Perform(Simulation sim, Agent agent);

    /// <summary>Called after a unit was done and paid for; the place to raise events.</summary>
    public virtual void Done(Simulation sim, Agent agent) { }
}

public sealed partial class Simulation
{
    /// <summary>
    /// Sends an agent off to do a job: to the nearest spot it can be done from (the one it
    /// is on, if that will do), where <see cref="StepWork"/> takes over. In turn-based mode
    /// the spot must be within reach of the agent's remaining action points, and an agent
    /// already in place must be able to pay for one unit. Returns false, changing nothing,
    /// if there is no such spot.
    /// </summary>
    private bool StartWork(Agent agent, Work work)
    {
        if (_falling?.IsFalling(agent) == true) return false;
        var start = RouteStart(agent);
        var spots = new List<Int3>(12);
        work.Spots(this, agent, spots);

        if (Mode == TimeMode.TurnBased)
        {
            if (agent != ActiveAgent) return false;
            // One search from the agent, no further than its points reach, covers every spot.
            var (reach, _, _) = TurnSearch(start, agent.ActionPoints, null, agent.WadeBonus, agent);
            Int3? cheapest = null;
            int bestCost = int.MaxValue;
            foreach (var spot in spots)
            {
                if (!reach.TryGetValue(spot, out int cost) || cost >= bestCost) continue;
                if (!Nav.IsStandable(World, spot, ignoreFill: spot == start, agent.WadeBonus)) continue;
                if (IsOccupied(spot, agent)) continue;
                (cheapest, bestCost) = (spot, cost);
            }
            if (cheapest is not { } chosen) return false;

            if (chosen == start)
            {
                if (agent.ActionPoints < work.Points(this, agent)) return false;
                FollowTurn(agent, new List<Int3> { start }, new List<int> { 0 });
            }
            else
            {
                if (PlanTurn(agent, start, chosen, agent.ActionPoints) is not { } plan || plan.Path[^1] != chosen) return false;
                FollowTurn(agent, plan.Path, plan.Costs);
            }
        }
        else
        {
            List<Int3>? best = null;
            foreach (var spot in spots)
            {
                // The cell the agent is already in will do even if snow has slid into it since.
                if (!Nav.IsStandable(World, spot, ignoreFill: spot == start, agent.WadeBonus)) continue;
                var path = Nav.FindPath(World, start, spot, wadeBonus: agent.WadeBonus, mover: agent);
                if (path != null && (best == null || path.Count < best.Count)) best = path;
            }
            if (best == null) return false;
            Follow(agent, best);
        }

        _movers?.Forget(agent);
        agent.Work = work;
        agent.WorkTimer = 0;
        return true;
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

    /// <summary>One tick of an agent that has arrived and is at its job.</summary>
    private void StepWork(Agent agent, Work work)
    {
        if (!work.InPosition(this, agent))
        {
            agent.Work = null; // ended up somewhere it cannot work from, e.g. the route was cut
            return;
        }
        if (!agent.CanWork)
        {
            agent.Work = null;
            return;
        }

        int points = Mode == TimeMode.TurnBased ? work.Points(this, agent) : 0;
        if (agent.ActionPoints < points)
        {
            agent.Work = null; // cannot afford another unit this turn
            return;
        }

        agent.WorkTimer += TickSeconds;
        if (agent.WorkTimer < work.Seconds(this, agent)) return;
        agent.WorkTimer = 0;

        // Paid first: what the unit does may end the turn, and the bill must not land in the next round.
        var bill = Charge(agent, points);
        var result = work.Perform(this, agent);
        if (result != WorkResult.Continue && agent.Work == work) agent.Work = null;
        if (result == WorkResult.Failed)
        {
            Refund(agent, bill);
            return;
        }
        work.Done(this, agent);
    }

    /// <summary>Clearing snow or sand out of a cell, scoop by scoop, from a cell beside it.</summary>
    internal sealed class ShovelWork(Int3 target) : Work
    {
        private int _scoop;

        public Int3 Target { get; } = target;

        public override void Spots(Simulation sim, Agent agent, List<Int3> into)
        {
            foreach (var (dx, dz) in Around)
            for (int dy = -1; dy <= 1; dy++)
            {
                var spot = new Int3(Target.X + dx, Target.Y + dy, Target.Z + dz);
                if (!Walled(sim.World, new Int3(spot.X, Target.Y, spot.Z), Target)) into.Add(spot);
            }
        }

        public override bool InPosition(Simulation sim, Agent agent)
        {
            int dx = Target.X - agent.Cell.X, dz = Target.Z - agent.Cell.Z;
            if (Math.Abs(dx) + Math.Abs(dz) != 1 || Math.Abs(Target.Y - agent.Cell.Y) > 1
                || Walled(sim.World, new Int3(agent.Cell.X, Target.Y, agent.Cell.Z), Target))
                return false;
            agent.Facing = Math.Atan2(dx, dz);
            return true;
        }

        /// <summary>A thin wall, a shut door or a window between the digger's column and the cell: no reaching through.</summary>
        private static bool Walled(World world, Int3 beside, Int3 target) =>
            world.WallBetween(beside, target) || (world.Blockers != null && world.Entities.FaceBlocksMovement(FaceRef.Between(beside, target)));

        public override double Seconds(Simulation sim, Agent agent) => agent.ShovelSeconds;

        public override int Points(Simulation sim, Agent agent) => sim.ShovelActionPoints;

        public override WorkResult Perform(Simulation sim, Agent agent)
        {
            var world = sim.World;
            var (mat, amt) = world.GetFill(Target);
            if (amt == 0 || world.Materials[mat].Kind != MaterialKind.Granular) return WorkResult.Failed;

            int dx = Target.X - agent.Cell.X, dz = Target.Z - agent.Cell.Z;
            _scoop = Math.Min(amt, agent.ShovelSize);
            if (!sim.Throw(Target, agent.Cell, dx, dz, mat, _scoop, agent.ThrowReach)) return WorkResult.Failed; // nowhere to put it
            world.SetFill(Target, mat, (byte)(amt - _scoop));
            return amt == _scoop ? WorkResult.Finished : WorkResult.Continue;
        }

        public override void Done(Simulation sim, Agent agent) => sim.Scooped?.Invoke(agent, _scoop);
    }
}
