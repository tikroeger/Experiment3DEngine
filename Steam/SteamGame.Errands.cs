using Sim;

namespace Steam;

/// <summary>
/// What somebody is sent to do. As long as the player is alone, valves and dampers are set by a click. From the first hand on they are set by whoever goes there, one after the
/// other, and in that time nobody stokes: so it matters what is upstairs, what is down in the yard, and what a regulator does by itself.
/// </summary>
public sealed partial class SteamGame
{
    /// <summary>The job of setting a valve; its data is how far it is to be open.</summary>
    private const string TurnJob = "steam_turn";
    private const int MostErrands = 12;

    /// <summary>Somebody is to go to a thing.</summary>
    /// <param name="Fault">The fault to put right there, or empty for setting it.</param>
    /// <param name="Opening">How far it is to be open.</param>
    public sealed record Errand(int Thing, string Fault, int Opening);

    private readonly List<Errand> _errands = [];

    /// <summary>What the hands have still to do, the next first; what somebody is at stands in it until it is done.</summary>
    public IReadOnlyList<Errand> Errands => _errands;

    private void SetUpErrands() => Sim.Jobs.Register(new JobDef(TurnJob)
    {
        Seconds = (_, _, _) => 0.6,
        // A handwheel can be reached over a pipe or a ledge, from next to it and one step lower. The old pump hangs over the yard behind the main valve and is set by a rod past that.
        Spots = (_, _, job, spots) =>
        {
            if (job.Target.Entity is not { } e) return;
            int far = e.Def.Name == SteamDefs.SteamPump ? 2 : 1;
            for (int down = 0; down <= 1; down++)
                for (int x = e.Cell.X - far; x < e.Cell.X + e.Size.X + far; x++)
                    for (int z = e.Cell.Z - far; z < e.Cell.Z + e.Size.Z + far; z++) spots.Add(new(x, e.Cell.Y - down, z));
        },
        Check = (_, _, job, _) => job.Target.Entity is { } e && Sim.Machines.Of(e)?.Node != null ? Reason.None : Reason.NoMachine,
        Complete = (_, _, job) =>
        {
            Sim.Machines.Of(job.Target.Entity!)!.Node!.Opening = (int)job.Data.AsNumber;
            return JobResult.Finished;
        },
    });

    /// <summary>How far a thing is or will be open, once everybody has done what they were told.</summary>
    public int OpeningAsked(Entity thing) => _errands.LastOrDefault(e => e.Thing == thing.Id && e.Fault == "")?.Opening ?? Sim.Machines.Of(thing)?.Node?.Opening ?? 0;

    /// <summary>Is somebody on the way to set it?</summary>
    public bool IsSent(Entity thing) => _errands.Any(e => e.Thing == thing.Id && e.Fault == "");

    /// <summary>Puts it at the end of what is to be done; what is asked of the same thing again only changes the old errand.</summary>
    private Reason Send(Errand errand)
    {
        int at = _errands.FindIndex(e => e.Thing == errand.Thing && e.Fault == errand.Fault);
        if (at >= 0)
        {
            if (_errands[at] == errand) return Reason.None;
            _errands[at] = errand;
            if (IsAt(errand) is { } busy) Sim.OrderWork(busy, TurnJob, Sim.Entities.Get(errand.Thing)!, data: errand.Opening);
            return Reason.None;
        }
        if (_errands.Count >= MostErrands) return NotNow;
        _errands.Add(errand);
        RunErrands();
        return Reason.None;
    }

    /// <summary>Whoever is at this errand just now.</summary>
    private Agent? IsAt(Errand errand) => Sim.Agents.FirstOrDefault(a => a.Job is { } job && job.Target.Entity?.Id == errand.Thing && (errand.Fault == "" ? job.Name == TurnJob : job.Name == JobNames.Mend && job.Data.AsText == errand.Fault));

    /// <summary>
    /// Whoever is alone puts on fresh coal before they climb to another floor: a scuttle burns for twenty minutes, and the way up and down with the oil can takes twice as long.
    /// Not if it smokes already, and not if there is no coal to put on.
    /// </summary>
    private bool StokesFirst(Entity thing, string fault) => _workers.Count == 1 && Level.SecondIsUp && thing.Cell.Y >= Level.Storey && fault == Bearing
        && !Ails().Any(a => a.Thing == thing && a.Fault.Name == fault && a.Fault.Stage >= FaultStage.Seen)
        && Find("coal") is { } box && Sim.Machines.CountOf(box, World.EntityDefs["coal"]) > 0
        && Of("firebox").Any(f => !f.Broken && !IsUnfed(f.Entity!) && f.Node!.Opening > Embers && CoalOn(f.Entity!) <= LowFire + 1);
    /// <summary>Does somebody get the fires ready before they go up with the oil can?</summary>
    private bool GetsReady => _errands.Any(e => e.Fault != "" && Sim.Entities.Get(e.Thing) is { Alive: true } thing && IsAt(e) == null && StokesFirst(thing, e.Fault));

    /// <summary>Ten times a second: strikes out what is done, and sends whoever it belongs to to what is next.</summary>
    private void RunErrands()
    {
        _errands.RemoveAll(e => Sim.Entities.Get(e.Thing) is not { Alive: true } thing || Sim.Machines.Of(thing) is not { Broken: false, Node: { } node } m
            || (e.Fault == "" ? node.Opening == e.Opening || HolderOf(m) != null : Sim.Machines.Faults.Value(thing, e.Fault) == 0 || WhyNotCare(thing, Sim.Machines.Faults.DefOf(e.Fault)!) == ShutItFirst));
        foreach (var errand in _errands.ToList())
        {
            if (IsAt(errand) != null) continue;
            var thing = Sim.Entities.Get(errand.Thing)!;
            // Nobody stands and waits for a pipe to empty: that one is gone to when it can be done.
            if (errand.Fault != "" && WhyNotCare(thing, Sim.Machines.Faults.DefOf(errand.Fault)!) is { IsNone: false }) continue;
            if (errand.Fault != "" && StokesFirst(thing, errand.Fault)) continue;
            if (HandFor(thing) is not { } free || free.Job?.Name is TurnJob or JobNames.Mend) continue;
            var sent = errand.Fault == "" ? Sim.OrderWork(free, TurnJob, thing, data: errand.Opening) : Sim.OrderWork(free, JobNames.Mend, thing, data: errand.Fault);
            if (sent.Accepted) continue;
            _errands.Remove(errand);
            Say($"{free.Name} does not get to the {SteamDefs.Title(thing.Def.Name)}.", thing.Cell, true);
        }
    }
}
