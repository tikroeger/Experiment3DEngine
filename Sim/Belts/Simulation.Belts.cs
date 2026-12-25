namespace Sim;

public sealed partial class Simulation
{
    /// <summary>Place of the belts among the systems of <see cref="StepPhase.AfterWorld"/>: before the machines, whose arms take things off them.</summary>
    public const int BeltOrder = 10;

    private BeltSim? _belts;

    /// <summary>Belts and what they carry. Made at first use; a game without any pays nothing, and its saves hold nothing about them.</summary>
    public BeltSim Belts => _belts ?? CreateBelts();

    /// <summary><see cref="Belts"/> if there are any yet, without making them.</summary>
    public BeltSim? BeltsIfAny => _belts;

    private BeltSim CreateBelts()
    {
        var belts = _belts = new BeltSim(World);
        AddEngineSystem(BeltSim.StateKey, StepPhase.AfterWorld, BeltOrder, rank: 0, _ => belts.Step());
        return belts;
    }

    private Reason WhyNotTakeOff(Agent agent, WorkOrder job, out EntityDef? good, out int count)
    {
        (good, count) = (null, 1);
        if (_belts is not { } belts || !belts.Has(job.Target.Cell)) return Reason.TargetGone;
        string wanted = job.Data.AsText;
        if (GoodsAmount.TryParse(wanted, out var amount) && wanted.Contains(':')) (wanted, count) = (amount.Good, amount.Count);
        if (wanted.Length > 0 && !World.EntityDefs.TryGet(wanted, out good!)) return Reason.WrongGoods;
        var there = belts.On(job.Target.Cell);
        good = good == null ? there.FirstOrDefault() : there.Contains(good) ? good : null;
        if (good == null) return Reason.NothingToDo;
        MostToCarry(agent, good, out var why);
        return why;
    }

    private static readonly JobDef TakeOffJob = new(JobNames.TakeOff)
    {
        Seconds = (_, _, _) => 0.3,
        // There may be something by the time one gets there.
        Check = (sim, agent, job, phase) => sim.WhyNotTakeOff(agent, job, out _, out _) is var why && phase == JobPhase.Order && why == Reason.NothingToDo ? Reason.None : why,
        Complete = (sim, agent, job) =>
        {
            if (!sim.WhyNotTakeOff(agent, job, out var good, out int count).IsNone || sim.Belts.Take(job.Target.Cell, good) == null) return JobResult.Finished;
            sim._crew?.Fetched(agent, good!);
            sim.World.InOneGo(() => sim.HandOver(agent, good!, 1));
            // More of them, as long as there are some within reach.
            return job.UnitsDone + 1 < count && sim.WhyNotTakeOff(agent, job, out _, out _).IsNone ? JobResult.Continue : JobResult.Finished;
        },
    };

    private static readonly JobDef PutOnJob = new(JobNames.PutOn)
    {
        Seconds = (_, _, _) => 0.3,
        Check = (sim, _, job, _) => sim._belts is not { } belts || !belts.Has(job.Target.Cell) ? Reason.TargetGone
            : job.With is not { } stack ? Reason.MissingItem : sim.Entities.IsPlainGoods(stack) ? Reason.None : Reason.WrongGoods,
        Complete = (sim, agent, job) =>
        {
            // Until the stack is gone; with something in the way it takes another try.
            var stack = job.With!;
            bool last = sim.Entities.CountOf(stack) == 1;
            var good = stack.Def;
            if (!sim.Belts.Put(job.Target.Cell, good)) return JobResult.Continue;
            Crew.Deliver(sim, agent, job.Target.Cell, good, () =>
            {
                sim.Entities.RemoveGoods(stack, 1);
                return 1;
            });
            return last ? JobResult.Finished : JobResult.Continue;
        },
    };
}
