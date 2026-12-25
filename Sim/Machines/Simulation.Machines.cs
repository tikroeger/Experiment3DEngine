namespace Sim;

public sealed partial class Simulation
{
    /// <summary>Place of the machines among the systems of <see cref="StepPhase.AfterWorld"/>: after everything that may break or move them.</summary>
    public const int MachineOrder = 20;

    private MachineSim? _machines;

    /// <summary>
    /// Entities that make, hold and move goods: what a game defines with <see cref="MachineSim.Add"/>.
    /// Made at first use; a game without any pays nothing, and its saves hold nothing about them.
    /// </summary>
    public MachineSim Machines => _machines ?? CreateMachines();

    /// <summary><see cref="Machines"/> if there are any yet, without making them.</summary>
    public MachineSim? MachinesIfAny => _machines;

    // For the scenario, whichever of the two is made first.
    internal event Action<Machine>? MachineStatusNoted;
    internal event Action<EntityDef, long>? GoodsMadeNoted;
    internal event Action<Machine, FaultDef, FaultStage>? FaultNoted;

    private MachineSim CreateMachines()
    {
        var machines = _machines = new MachineSim(World, Materials, () => Networks, () => _belts)
        {
            StatusNoted = m => MachineStatusNoted?.Invoke(m),
            MadeNoted = (good, ever) => GoodsMadeNoted?.Invoke(good, ever),
        };
        machines.Faults.StageNoted = (m, fault, now) => FaultNoted?.Invoke(m, fault, now);
        // What changed in the middle of a handler that saved is put in order before anything else happens.
        AddEngineSystem("machines.begin", StepPhase.BeforeAgents, int.MinValue, rank: 0, _ => machines.Refresh());
        AddEngineSystem(MachineSim.StateKey, StepPhase.AfterWorld, MachineOrder, rank: 0, _ => machines.Step());
        return machines;
    }

    // ---- people at machines ----

    private Reason WhyNotLoad(Entity machine, Entity? stack)
    {
        if (stack == null) return Reason.MissingItem;
        if (_machines?.Of(machine) is not { Type: not null } m) return Reason.NoMachine;
        if (!World.Entities.IsPlainGoods(stack)) return Reason.WrongGoods;
        if (_machines.RoomFor(machine, stack.Def) > 0) return Reason.None;
        return m.Def!.Slots > 0 ? (m.Def.Accepts.Count == 0 || m.Def.Accepts.Contains(stack.Def.Name) ? Reason.NoRoom : Reason.WrongGoods)
            : m.Chosen?.In.Any(g => g.Good == stack.Def.Name) == true ? Reason.NoRoom : Reason.WrongGoods;
    }

    private void LoadGoods(Agent agent, Entity machine, Entity stack)
    {
        var good = stack.Def;
        Crew.Deliver(this, agent, machine, good, () =>
        {
            int n = Machines.Put(machine, good, World.Entities.CountOf(stack));
            if (n > 0) World.Entities.RemoveGoods(stack, n);
            return n;
        });
    }

    /// <summary>What an order to unload comes to: which goods and how many the agent can take now.</summary>
    private Reason WhatToUnload(Agent agent, Entity machine, string wanted, out EntityDef? good, out int count)
    {
        (good, count) = (null, 0);
        if (_machines?.Of(machine) is not { } m) return Reason.NoMachine;
        int most = int.MaxValue;
        if (wanted.Length > 0)
        {
            bool whole = GoodsAmount.TryParse(wanted, out var amount);
            if (whole && wanted.Contains(':')) most = amount.Count;
            if (!World.EntityDefs.TryGet(whole ? amount.Good : wanted, out good!)) return Reason.WrongGoods;
        }
        else if (m.Out.Kinds > 0) good = World.EntityDefs.All[m.Out[0].Good];
        if (good == null || (count = Math.Min(most, _machines.CountOf(machine, good))) == 0) return Reason.NothingToDo;
        int carried = MostToCarry(agent, good, out var why);
        count = Math.Min(count, carried);
        return why;
    }

    /// <summary>How many more of a kind of goods an agent can take in hand at once: into a stack it has already, or as one more.</summary>
    internal int MostToCarry(Agent agent, EntityDef good, out Reason why)
    {
        var store = World.Entities;
        int room = 0;
        foreach (var held in store.HeldBy(agent))
            if (held.Def == good && store.IsPlainGoods(held)) room = Math.Max(room, good.Stack - store.CountOf(held));
        if (store.HeldBy(agent).Count < agent.CarrySlots) room = good.Stack;
        why = room == 0 ? Reason.HandsFull : Reason.None;
        if (room == 0 || !(good.Weight > 0)) return room;
        double more = Math.Floor((agent.CarryCapacity - store.CarriedWeight(agent) + 1e-9) / good.Weight);
        if (more < 1) why = Reason.TooHeavy;
        return (int)Math.Clamp(more, 0, room);
    }

    /// <summary>Puts goods into an agent's hands that were counted elsewhere until now. The number has to be one <see cref="MostToCarry"/> allows.</summary>
    internal void HandOver(Agent agent, EntityDef good, int count)
    {
        var store = World.Entities;
        Entity? onto = null;
        foreach (var held in store.HeldBy(agent))
            if (held.Def == good && store.IsPlainGoods(held) && good.Stack - store.CountOf(held) >= count) { onto = held; break; }
        var stack = store.Create(good);
        if (count > 1) stack.Set(StateKeys.Count, count);
        if (onto != null) store.Merge(onto, stack);
        else if (!store.GiveTo(agent, stack)) throw new InvalidOperationException($"{agent.Name} cannot carry {count} of '{good.Name}'");
    }

    private Reason WhyNotUnload(Agent agent, Entity machine, string wanted) => WhatToUnload(agent, machine, wanted, out _, out _);

    private void UnloadGoods(Agent agent, Entity machine, string wanted)
    {
        if (!WhatToUnload(agent, machine, wanted, out var good, out int count).IsNone) return;
        _crew?.Fetched(agent, good!);
        World.InOneGo(() => HandOver(agent, good!, Machines.Take(machine, good!, count)));
    }

    private static readonly JobDef LoadJob = new(JobNames.Load)
    {
        Check = (sim, _, job, phase) => job.Target.Entity is not { } machine ? Reason.NoMachine
            : phase == JobPhase.Order && sim.WhyNotLoad(machine, job.With) == Reason.NoRoom ? Reason.None // there may be by the time one gets there
            : sim.WhyNotLoad(machine, job.With),
        Complete = (sim, agent, job) => { sim.LoadGoods(agent, job.Target.Entity!, job.With!); return JobResult.Finished; },
    };

    private static readonly JobDef UnloadJob = new(JobNames.Unload)
    {
        Check = (sim, agent, job, phase) =>
        {
            if (job.Target.Entity is not { } machine) return Reason.NoMachine;
            var why = sim.WhyNotUnload(agent, machine, job.Data.AsText);
            return phase == JobPhase.Order && why == Reason.NothingToDo ? Reason.None : why;
        },
        Complete = (sim, agent, job) => { sim.UnloadGoods(agent, job.Target.Entity!, job.Data.AsText); return JobResult.Finished; },
    };

    private static readonly JobDef RepairJob = new(JobNames.Repair)
    {
        Seconds = (sim, _, job) => sim.RepairOf(job)?.RepairCost.Bounded.Seconds ?? 1,
        ActionPoints = (sim, _, job) => sim.RepairOf(job)?.RepairCost.Bounded.ActionPoints ?? 1,
        Check = (sim, _, job, _) => job.Target.Entity is not { } e || sim._machines?.Of(e) is not { Def: not null } m ? Reason.NoMachine : m.Damage > 0 ? Reason.None : Reason.NothingToDo,
        Complete = (sim, _, job) =>
        {
            var m = sim.Machines.Of(job.Target.Entity!)!;
            sim.Machines.Mend(m.Entity!, m.Def!.RepairPerUnit);
            return m.Damage > 0 ? JobResult.Continue : JobResult.Finished;
        },
    };

    private static readonly JobDef MendJob = new(JobNames.Mend)
    {
        Seconds = (sim, _, job) => sim.FaultOf(job)?.MendCost.Bounded.Seconds ?? 1,
        ActionPoints = (sim, _, job) => sim.FaultOf(job)?.MendCost.Bounded.ActionPoints ?? 1,
        // Ordered it may be before the machine is stopped or the steam shut off: somebody can see to that on the way.
        Check = (sim, _, job, phase) => job.Target.Entity is not { } e || sim._machines?.Of(e) is not { Def: not null } m ? Reason.NoMachine
            : sim._machines.Faults.WhyNotMend(m, job.Data.AsText) is var why && phase == JobPhase.Order && why != Reason.NothingToDo ? Reason.None : why,
        Complete = (sim, _, job) =>
        {
            var (e, faults) = (job.Target.Entity!, sim.Machines.Faults);
            faults.Mend(e, job.Data.AsText, faults.DefOf(job.Data.AsText)!.MendPerUnit);
            return e.Alive && faults.Value(e, job.Data.AsText) > 0 ? JobResult.Continue : JobResult.Finished;
        },
    };

    private FaultDef? FaultOf(WorkOrder job) => _machines?.Faults.DefOf(job.Data.AsText);

    private MachineDef? RepairOf(WorkOrder job) => job.Target.Entity is { } e ? _machines?.Of(e)?.Def : null;
}
