namespace Sim;

public sealed partial class Simulation
{
    /// <summary>Place of the crew among the systems of <see cref="StepPhase.AfterWorld"/>: after machines and plans, whose goods it sees to.</summary>
    public const int CrewOrder = 40;

    private Crew? _crew;

    /// <summary>People who carry goods and carry out plans by themselves. Made at first use; a game without pays nothing.</summary>
    public Crew Crew => _crew ?? CreateCrew();

    /// <summary><see cref="Crew"/> if there is one yet, without making it.</summary>
    public Crew? CrewIfAny => _crew;

    private Crew CreateCrew()
    {
        var crew = _crew = new Crew(this);
        AddEngineSystem(Crew.StateKey, StepPhase.AfterWorld, CrewOrder, rank: 0, _ => crew.Step());
        return crew;
    }

    internal bool GoesByTurns(Agent agent) => InTurns(agent);
    /// <summary>A brain decides what the agent does. One that is not driven, of the player's own people for instance, does not.</summary>
    internal bool HasBrain(Agent agent) => _npcs?.BrainOf(agent) is { Driven: true };

    // ---- picking up and putting down a part of a stack ----

    private Reason WhatToPickUp(Agent agent, WorkOrder job, out Entity? stack, out int count)
    {
        (stack, count) = (null, 0);
        string wanted = job.Data.AsText;
        int most = int.MaxValue;
        if (GoodsAmount.TryParse(wanted, out var amount) && wanted.Contains(':')) (wanted, most) = (amount.Good, amount.Count);
        foreach (var e in Entities.At(job.Target.Cell))
            if (e.Placement == EntityPlacement.Cells && Entities.IsPlainGoods(e) && (wanted.Length == 0 || e.Def.Name == wanted)) { stack = e; break; }
        if (stack == null) return Reason.NothingToDo;
        count = Math.Min(Math.Min(most, Entities.CountOf(stack)), MostToCarry(agent, stack.Def, out var why));
        return why;
    }

    private static readonly JobDef PickUpJob = new(JobNames.PickUp)
    {
        Seconds = (_, _, _) => 0.3,
        Check = (sim, agent, job, phase) => sim.WhatToPickUp(agent, job, out var _, out var _),
        Complete = (sim, agent, job) =>
        {
            if (!sim.WhatToPickUp(agent, job, out var stack, out int count).IsNone) return JobResult.Finished;
            var good = stack!.Def;
            sim._crew?.Fetched(agent, good);
            sim.World.InOneGo(() =>
            {
                sim.Entities.RemoveGoods(stack, count);
                sim.HandOver(agent, good, count);
            });
            return JobResult.Finished;
        },
    };

    private static readonly JobDef PutDownJob = new(JobNames.PutDown)
    {
        Seconds = (_, _, _) => 0.3,
        Check = (sim, _, job, _) => job.With is not { } stack ? Reason.MissingItem : !sim.Entities.IsPlainGoods(stack) ? Reason.WrongGoods
            : sim.Entities.CanPlaceInCells(stack.Def, job.Target.Cell) ? Reason.None : Reason.NoRoom,
        Complete = (sim, agent, job) =>
        {
            var (stack, cell) = (job.With!, job.Target.Cell);
            var good = stack.Def;
            int count = sim.Entities.CountOf(stack);
            sim.World.InOneGo(() =>
            {
                sim.Entities.RemoveGoods(stack, count);
                sim.Entities.LayDown(good, count, cell);
            });
            sim._crew?.Delivered(agent, cell, good, count);
            return JobResult.Finished;
        },
    };
}
