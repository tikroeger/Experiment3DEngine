using Sim;

namespace Steam;

/// <summary>What ails the machines, and who sees to it. How a fault grows stands in <see cref="SteamDefs.Faults"/>; here is what a game makes of it: what is said, who mends, what people learn.</summary>
public sealed partial class SteamGame
{
    public const string Joint = "leaking_joint", Bearing = "dry_bearing";
    /// <summary>A joint that was strained by a cold start has at least this; it cannot be heard yet.</summary>
    private const int Strained = 50;
    /// <summary>So much of a dry bearing a new engine comes with: it has stood in the maker's yard.</summary>
    private const int DryAtFirst = 80;
    /// <summary>Ticks between a sound that the player knows and the words for it.</summary>
    private const int Hush = 18 * 60;
    /// <summary>Until when nothing is said of a fault that can be heard.</summary>
    private readonly SortedDictionary<string, long> _hush = new(StringComparer.Ordinal);
    /// <summary>After somebody has been sent so often, they go by themselves.</summary>
    public const int Learnt = 2;

    public static readonly Reason ShutItFirst = new("shut the valve first"), NotEmpty = new("the pipe still has to empty");

    private readonly SortedDictionary<string, int> _cured = new(StringComparer.Ordinal);
    /// <summary>The cold start has been told; the engine has been seen at work.</summary>
    private bool _spat, _turned;
    /// <summary>The town's fitter is at it just now: nobody of the works has learnt anything by that.</summary>
    private bool _townMends;
    /// <summary>Faults the player has put an ear to.</summary>
    private readonly SortedSet<string> _listened = new(StringComparer.Ordinal);

    /// <summary>How often a fault has been put right. Whoever has done so once knows its sound.</summary>
    public int Cured(string fault) => _cured.GetValueOrDefault(fault);

    /// <summary>Ada has been sent often enough to know the squeak.</summary>
    public bool SeesToBearings => _workers.Count > 0 && Cured(Bearing) >= Learnt;

    /// <summary>Does the player know this fault by its name: from a cure, or because they have put an ear to it?</summary>
    public bool Knows(string fault) => Cured(fault) > 0 || _listened.Contains(fault);

    /// <summary>What can be heard or seen to be wrong, the worst first.</summary>
    public IEnumerable<(Entity Thing, MachineFault Fault)> Ails() => Sim.Machines.All
        .Where(m => m is { Broken: false, Entity.Placement: EntityPlacement.Cells })
        .SelectMany(m => Sim.Machines.Faults.Of(m.Entity!).Where(f => f.Stage != FaultStage.None).Select(f => (m.Entity!, f))).OrderByDescending(a => a.f.Value).ThenBy(a => a.Item1.Id);

    private void SetUpFaults()
    {
        SteamDefs.Faults(Sim);
        Sim.Machines.Faults.StageChanged += (m, fault, before, now) =>
        {
            if (m.Entity is not { } e) return;
            if (now == FaultStage.Heard && before == FaultStage.None && !(fault.Name == Bearing && (SeesToBearings || IsSeconds(e))))
            {
                // The first time it is said and explained at once. After that time only slows down: the player has some seconds to hear it before anybody says what it is.
                if (Cured(fault.Name) == 0) Say("Listen! Something is not as it was.", e.Cell, calls: true);
                else
                {
                    _hush[fault.Name] = Sim.Tick + Hush;
                    Say("", e.Cell, calls: true);
                }
            }
            if (now == FaultStage.Seen) Say(fault.Name == Joint ? $"Steam stands over the joint behind the {ValveName(e)}." : "The bearing smokes!", e.Cell, true);
            if (now == FaultStage.Broken) Record(fault.Name == Joint ? $"The joint behind the {ValveName(e)} has blown out: the valve is useless until it is mended." : $"The {SteamDefs.Title(e.Def.Name)} has seized: its bearing ran dry.", e.Cell, true);
        };
        // Only what is put right for good counts, not what can merely no longer be heard: that comes back within the hour.
        Sim.Machines.Faults.Mended += (m, fault) =>
        {
            if (m.Entity is not { } e || _townMends) return;
            _cured[fault.Name] = Cured(fault.Name) + 1;
            string who = Mending(e) is { } hand ? $"{hand.Name} has" : "You have", why = fault.Name == Joint && _spat ? " It had been strained: the valve was opened all at once while the pipe was still cold." : "";
            // Oil is daily work: once that is learnt it is said, and no longer fills the page of the evening.
            Action<string, Int3?, bool> tell = fault.Name == Bearing && Cured(Bearing) > Learnt ? (text, at, _) => Say(text, at) : Record;
            tell(fault.Name == Joint ? $"{who} tightened the joint.{why}" : Cured(fault.Name) == Learnt && _workers.Count == 1 ? $"{who} oiled the bearing. From now on somebody goes there without being told, when it is quiet; at a busy hour you still have to say so." : $"{who} oiled the bearing.", e.Cell, false);
            if (fault.Name == Joint) _spat = false;
        };
    }

    /// <summary>An hour in which one can stop the works without making many angry.</summary>
    public bool Quiet => 2 * _customers.Where(c => c.Open && !c.Away).Sum(c => c.Def.Wants) <= Peak();

    /// <summary>The valves between the boilers and the engines' pipe: one for the cellar, and one of its own for a boiler upstairs.</summary>
    private IEnumerable<Entity> Mains => new[] { Find("main"), Find("main_2") }.OfType<Entity>();

    /// <summary>What stands before the upper boiler's valve, in hundredths of a bar; 0 without one.</summary>
    public int UpperPressure => Find("main_2") is { } valve && Sim.Machines.Of(valve)?.Node is { } node ? Math.Max(0, Sim.Networks.Reading(node, 0)) : 0;
    /// <summary>Can the upper boiler be joined to the others? A cold one swallows all the steam there is, and every floor stands still; it should have nearly as much as they, or plenty.</summary>
    public bool UpperIsReady => Find("main_2") != null && UpperPressure >= 100 && (UpperPressure >= Pressure - 50 || UpperPressure >= 200);

    /// <summary>What the glass of a boiler upstairs shows, in thousandths; null without one, or as long as it has neither water nor fire.</summary>
    public int? UpperWater => Of("firebox").FirstOrDefault(f => IsUp(f.Entity!.Cell) && !IsUnfed(f.Entity!)) is { Entity: { } fire } && Sim.Networks.FindGauge("glass_2") is { } glass && (glass.Value > 0 || CoalOn(fire) > 0) ? glass.Value : null;

    private string ValveName(Entity valve) => valve == Find("main_2") ? "upper main valve" : "main valve";

    /// <summary>What the pipe or shaft reads that a fault leaks into.</summary>
    private int Leaking(Entity thing, FaultDef fault) => Sim.Machines.Of(thing)?.Node is { } node ? Math.Max(0, Sim.Networks.Reading(node, fault.LeakPort)) : 0;

    /// <summary>Can it be put right now, and if not, why not?</summary>
    public Reason WhyNotCare(Entity thing, FaultDef fault)
    {
        if (Phase != SteamPhase.Day || Sim.Machines.Faults.Value(thing, fault.Name) == 0) return NotNow;
        if (fault.MendBelow < 0) return Reason.None;
        if (Sim.Machines.Of(thing)?.Node is { Opening: > 0 }) return ShutItFirst;
        return Leaking(thing, fault) > fault.MendBelow ? NotEmpty : Reason.None;
    }

    /// <summary>Is somebody on the way or at work there?</summary>
    public bool InCare(Entity thing) => _errands.Any(e => e.Thing == thing.Id && e.Fault != "");
    private Agent? Mending(Entity thing) => Sim.Agents.FirstOrDefault(a => a.Job is { } job && job.Name == JobNames.Mend && job.Target.Entity == thing);
    /// <summary>The player is still left to listen: nothing is said of it yet.</summary>
    public bool IsHushed(string fault) => _hush.ContainsKey(fault);

    /// <summary>Seconds of work, without the way there, until a fault as bad as this one is gone.</summary>
    public static int SecondsToMend(MachineFault fault) => (int)Math.Ceiling((fault.Value + fault.Def.MendPerUnit - 1) / fault.Def.MendPerUnit * fault.Def.MendCost.Seconds);

    /// <summary>Has a fault put right: by the stoker, or by the player as long as there is none.</summary>
    public Reason Care(Entity thing, string fault)
    {
        if (Sim.Machines.Faults.DefOf(fault) is not { } def) return NotNow;
        if (WhyNotCare(thing, def) is { IsNone: false } not) return not;
        if (InCare(thing)) return Reason.None;
        _hush.Remove(fault);
        if (_workers.Count > 0) return Send(new(thing.Id, fault, 0));
        Sim.Machines.Faults.Mend(thing, fault, MachineFaults.Most);
        return Reason.None;
    }

    /// <summary>The player puts an ear to a machine.</summary>
    public Reason Listen(Entity thing)
    {
        foreach (var (at, fault) in Ails())
            if (at == thing) _listened.Add(fault.Name);
        return Reason.None;
    }

    /// <summary>Turns a minute of the line shaft, now and a second ago. Only for what is said: not in a save.</summary>
    private int _turns, _turnsBefore;
    /// <summary>When threads last strained. Only for what is said: not in a save.</summary>
    private long _strainedAt = long.MinValue / 2;

    /// <summary>Every second: signs that are given at once, and what people do without being told.</summary>
    private void Watch()
    {
        if (ThreadsStrain) _strainedAt = Sim.Tick;
        (_turnsBefore, _turns) = (_turns, _customers[0].Node is { } outlet ? Math.Max(0, Sim.Networks.Reading(outlet, 0)) : 0);
        if (!_spat && Find("main") is { } main && Sim.Machines.Faults.Value(main, Joint) >= Strained && Sim.Machines.Faults.Warmth(main) < 1000)
        {
            _spat = true;
            Say("The joint behind the main valve cracks and spits: the pipe was still cold.", main.Cell);
        }
        foreach (string fault in _hush.Where(h => Sim.Tick >= h.Value).Select(h => h.Key).ToList())
        {
            _hush.Remove(fault);
            if (Ails().Where(a => a.Fault.Name == fault).Select(a => a.Thing).FirstOrDefault() is { } ails && !InCare(ails))
                Say(fault == Joint ? $"The joint behind the {ValveName(ails)} hisses again." : "The bearing chirps again.", ails.Cell, calls: true);
        }
        // Not in the hour before a promise and while it runs, unless it smokes: whoever oils does not stoke, and a fire that goes out then costs the promise.
        foreach (var (thing, fault) in Ails().Where(a => a.Fault.Name == Bearing && IsSeconds(a.Thing) && (!NobodyCanLeave || a.Fault.Stage >= FaultStage.Seen)).ToList()) Care(thing, fault.Name);
        if (SeesToBearings && _errands.Count == 0)
            foreach (var (thing, fault) in Ails().Where(a => a.Fault.Name == Bearing).ToList())
                if (Quiet && !NobodyCanLeave || fault.Stage >= FaultStage.Seen) Care(thing, fault.Name);
        if (!_turned && _customers.FirstOrDefault(c => c.Served > 0) is { } turns)
        {
            _turned = true;
            Say($"The engine is up to speed, and the {turns.Def.Title.ToLowerInvariant()} has its power!", turns.Def.Cell);
        }
    }

    /// <summary>Turns a minute of the shaft while it still gains speed, and what this customer needs for the whole of their power; null if it does not.</summary>
    public (int Turns, int Needs)? ComingUp(Customer c)
    {
        if (!c.Open || c.Away || c.Idles || c.Share >= Steam.Customer.Enough || c.Node == null || _turnsBefore == 0 || _turns <= _turnsBefore) return null;
        return (_turns, c.Def.From * 4 / 3);
    }
}
