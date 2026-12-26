using Sim;

namespace Steam;

/// <summary>What the player can do beside building, for which <see cref="Simulation.Building"/> is there.</summary>
public sealed partial class SteamGame
{
    public static readonly Reason NoPump = new("its boiler has no pump yet"), NoCoal = new("there is no coal in the box"), GrateFull = new("there is coal enough on it"), NotNow = new("not now"),
        NotOffered = new("nobody has offered that"), NoMoney = new("there is not enough money"), WaterEnough = new("there is water enough in the boiler; the pump does the rest");

    private readonly List<(int Agent, int Since)> _workers = new();

    /// <summary>Workers and the day they came. The first day is a trial and costs nothing.</summary>
    public IReadOnlyList<(int Agent, int Since)> Workers => _workers;

    // ---- by hand ----

    /// <summary>Scuttles that go on at once by hand: forty seconds of a full fire, so that three times is enough until somebody comes who does it.</summary>
    public const int ByHand = 4;
    /// <summary>And as long as the clock still waits for the first steam: whoever reads every word on the first morning is not to come back to a fire that is out.</summary>
    public const int FirstByHand = 8;

    /// <summary>Coal into a firebox, by hand.</summary>
    public Reason Stoke(Entity fire)
    {
        if (Phase != SteamPhase.Day) return NotNow;
        if (IsUnfed(fire)) return NoPump;
        var coal = World.EntityDefs["coal"];
        if (Sim.Machines.RoomFor(fire, coal) < ByHand || CoalOn(fire) > ByHand) return GrateFull;
        int some = Math.Min(Sim.Machines.RoomFor(fire, coal), Clock.Paused ? FirstByHand : ByHand);
        int taken = Find("coal") is { } box ? Sim.Machines.Take(box, coal, some) : 0;
        if (taken < 1) return NoCoal;
        Sim.Machines.Put(fire, coal, taken);
        return Reason.None;
    }

    /// <summary>How far a valve, a damper or an engine is to be open, 0 to 1000. A player alone sets it at once; later somebody goes there and does it (SteamGame.Errands.cs).</summary>
    public Reason SetOpening(Entity thing, int opening)
    {
        if (Sim.Machines.Of(thing)?.Node is not { } node || Customers.Any(c => c.Thing == thing)) return NotNow;
        // Cold water from the street into a boiler that is half full and hot would only kill the fire's work.
        if (thing.Def.Name == SteamDefs.SmallEngine && opening > 0 && OpeningAsked(thing) == 0 && WakesFor == null) _wokenOn = Day; // for a promise it is woken for so long only
        if (thing.Def.Name == SteamDefs.Cock && opening > 0 && WaterLevel > 550) return WaterEnough;
        if (_workers.Count > 0 && Phase == SteamPhase.Day) return Send(new(thing.Id, "", opening));
        // Somebody was still to go there when the day ended: they are told as well, or the old wish would come true in the morning.
        if (IsSent(thing)) Send(new(thing.Id, "", opening));
        node.Opening = opening;
        return Reason.None;
    }

    // ---- people ----

    /// <summary>Somebody can be hired as soon as the first money has come in.</summary>
    public bool CanHire => _workers.Count == 0 && _customers.Any(c => c.Served >= 60);
    /// <summary>A second one can be had from the second day on, and at once by whoever has a fire upstairs: one alone cannot feed both.</summary>
    public bool CanHireAnother => _workers.Count == 1 && (Day > 1 || FireUpstairs != null) && Phase == SteamPhase.Day;
    public const string Stoker = "Ada", Helper = "Emil";

    /// <summary>A stoker comes: from now on coal and ashes are carried without the player.</summary>
    public Reason Hire()
    {
        if (!CanHire && !CanHireAnother) return NotNow;
        bool first = _workers.Count == 0;
        var agent = Sim.Spawn(first ? Stoker : Helper, World.Markers[first ? "stoker" : "fitter"].Cell);
        Sim.Crew.Enlist(agent, first ? 0 : YardCrew);
        _workers.Add((agent.Id, Day));
        TendFires();
        Say(first ? "Ada takes the shovel. She stokes, carries the ashes and sets the valves for you: one thing after the other." : Level.Hired, agent.Cell);
        return Reason.None;
    }

    /// <summary>Nobody goes down into the yard for fewer scuttles of ash than this; a pan holds 20.</summary>
    private const int AshTrip = 8;

    /// <summary>
    /// The stoker puts on fresh coal when there is no more than this on the grate, and so many scuttles at once. That is half a minute of a full fire: whoever sends the only
    /// stoker down into the yard at a busy hour sees it on the needle.
    /// </summary>
    private const int LowFire = 1, FreshCoal = 2;
    /// <summary>
    /// For a fire on another floor than the coal the second hand leaves a bucket earlier: the way there and back takes as long as that bucket burns. Who is alone has the
    /// lower fire to feed as well, and would only climb more often.
    /// </summary>
    private int LowFor(Entity fire, Entity box) => Level.SecondIsUp && IsSeconds(fire) && fire.Cell.Y - box.Cell.Y >= Level.Storey - 1 ? LowFire + 1 : LowFire;

    /// <summary>Whoever is alone and has been upstairs turns back a scuttle earlier: until they are down in the cellar it has burnt.</summary>
    private bool IsAloneUpstairs => _workers.Count == 1 && Level.SecondIsUp && Sim.AgentById(_workers[0].Agent) is { } alone && alone.Cell.Y >= Level.Storey;

    /// <summary>What the second hand hauls is a list of its own: each takes only what is on their side.</summary>
    private const int YardCrew = 1;
    /// <summary>With two, is this the second one's work? In the yard that is all below the platform, in a house with floors all above the cellar.</summary>
    private bool IsSeconds(Entity thing) => _workers.Count > 1 && thing.Cell.Y >= Level.Storey == Level.SecondIsUp;

    /// <summary>Whose work is it? With one, everything is theirs.</summary>
    private Agent? HandFor(Entity thing) => _workers.Count == 0 ? null : Sim.AgentById(_workers[IsSeconds(thing) ? 1 : 0].Agent);

    /// <summary>Every fire gets its coal and every pan is emptied, also those built later.</summary>
    private void TendFires()
    {
        if (_workers.Count == 0) return;
        if (_workers.Count > 1 && Sim.AgentById(_workers[1].Agent) is { } second) Sim.Crew.Enlist(second, YardCrew); // in saves from before there was a yard crew as well
        var (coal, ash) = (World.EntityDefs["coal"], World.EntityDefs["ash"]);
        if (Find("coal") is { } box)
            foreach (var fire in Of("firebox").ToList())
                if (!IsUnfed(fire.Entity!) && CoalOn(fire.Entity!) <= (GetsReady || IsAloneUpstairs ? LowFire + 1 : LowFor(fire.Entity!, box)) && !Sim.Crew.Hauls.Any(h => h.Good == coal.Name && h.To.EntityId == fire.Id)) Sim.Crew.Add(coal, FreshCoal, box, fire.Entity!, 2, IsSeconds(fire.Entity!) ? YardCrew : 0);
        if (Find("ashes") is { } heap)
            foreach (var pan in Of("ash_pan").ToList())
                if (Sim.Machines.CountOf(pan.Entity!, ash) is >= AshTrip and var lies && !Sim.Crew.Hauls.Any(h => h.Good == ash.Name && h.From.EntityId == pan.Id)) Sim.Crew.Add(ash, lies, pan.Entity!, heap, 1, IsSeconds(pan.Entity!) ? YardCrew : 0);
    }

    // ---- customers and the catalogue ----

    private bool Has(Dictionary<string, int>? after) => after == null || after.All(a => Customer(a.Key).Served >= a.Value);

    /// <summary>May this customer be signed now?</summary>
    public bool IsOffered(Customer c) => !c.Signed && Has(c.Offer.After);

    public Reason Accept(Customer c)
    {
        if (Phase == SteamPhase.Lost || !IsOffered(c)) return NotOffered;
        c.Signed = true;
        c.Late = Phase == SteamPhase.Day && Clock.TimeOfDay > c.Def.Hours[0].From;
        c.Waits = Steam.Customer.Grace;
        Say($"{c.Def.Title}: signed.", c.Def.Cell);
        return Reason.None;
    }

    /// <summary>
    /// Shuts a customer off, or on again. Whoever is let on again on a shaft that turns has threads running at once, and they do not hold for long yet: off and on again
    /// in one breath is no way to save them.
    /// </summary>
    public void CutOff(Customer c, bool off)
    {
        if (off && !c.CutOff) _cutAt = Sim.Tick;
        bool runs = !off && c.CutOff && c.Def.Thread > 0 && c.Open && !c.Away && ShaftTurns >= c.Def.From;
        if (off != c.CutOff) c.Steadily = runs ? Steam.Customer.Steady + 1 : 0;
        if (off != c.CutOff && c.Open && Phase == SteamPhase.Day) NoteCutOff(c, off);
        c.CutOff = off;
    }

    /// <summary>For the page of the evening: one line a day for each, with every time they were cut off and let on again.</summary>
    private void NoteCutOff(Customer c, bool off)
    {
        string what = $"  Cut off: {c.Def.Title}";
        int at = _notes.FindIndex(n => n.Contains(what));
        if (at < 0) { if (off && _notes.Count < MostNotes) _notes.Add($"{Clock.TimeText}{what}"); }
        else if (_notes[at].Length > 90) { if (off && !_notes[at].EndsWith("more", StringComparison.Ordinal)) _notes[at] += ", and more"; }
        else _notes[at] += off ? $", again at {Clock.TimeText}" : $" until {Clock.TimeText}";
    }
    /// <summary>When somebody was last cut off. Only for what is said: not in a save.</summary>
    private long _cutAt = long.MinValue / 2;

    /// <summary>Can it be built, apart from what it costs?</summary>
    public bool IsUnlocked(string thing) => Things.TryGetValue(thing, out var def) && Has(def.After) && (def.Drawing == 0 || _drawings.Contains(thing));

    /// <summary>Buys the drawing of a machine, once for good.</summary>
    public Reason BuyDrawing(string thing)
    {
        if (Phase == SteamPhase.Lost || !Things.TryGetValue(thing, out var def) || def.Drawing == 0 || _drawings.Contains(thing)) return NotNow;
        if (Purse.Free < def.Drawing) return NoMoney;
        Purse.Book(Entry.Drawings, -100L * def.Drawing);
        _drawings.Add(thing);
        return Reason.None;
    }
}
