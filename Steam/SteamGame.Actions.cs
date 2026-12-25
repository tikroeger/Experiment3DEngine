using Sim;

namespace Steam;

/// <summary>What the player can do beside building, for which <see cref="Simulation.Building"/> is there.</summary>
public sealed partial class SteamGame
{
    public static readonly Reason NoCoal = new("there is no coal in the box"), GrateFull = new("there is coal enough on it"), NotNow = new("not now"),
        NotOffered = new("nobody has offered that"), NoMoney = new("there is not enough money");

    private readonly List<(int Agent, int Since)> _workers = new();

    /// <summary>Workers and the day they came. The first day is a trial and costs nothing.</summary>
    public IReadOnlyList<(int Agent, int Since)> Workers => _workers;

    // ---- by hand ----

    /// <summary>Scuttles that go on at once by hand: forty seconds of a full fire, so that three times is enough until somebody comes who does it.</summary>
    public const int ByHand = 4;

    /// <summary>Coal into a firebox, by hand.</summary>
    public Reason Stoke(Entity fire)
    {
        if (Phase != SteamPhase.Day) return NotNow;
        var coal = World.EntityDefs["coal"];
        if (Sim.Machines.RoomFor(fire, coal) < ByHand || CoalOn(fire) > ByHand) return GrateFull;
        int taken = Find("coal") is { } box ? Sim.Machines.Take(box, coal, ByHand) : 0;
        if (taken < 1) return NoCoal;
        Sim.Machines.Put(fire, coal, taken);
        return Reason.None;
    }

    /// <summary>How far a valve, a damper or an engine is open, 0 to 1000.</summary>
    public Reason SetOpening(Entity thing, int opening)
    {
        if (Sim.Machines.Of(thing)?.Node is not { } node || Customers.Any(c => c.Thing == thing)) return NotNow;
        node.Opening = opening;
        return Reason.None;
    }

    // ---- people ----

    /// <summary>Somebody can be hired as soon as the first money has come in.</summary>
    public bool CanHire => _workers.Count == 0 && _customers.Any(c => c.Served >= 60);

    /// <summary>A stoker comes: from now on coal and ashes are carried without the player.</summary>
    public Reason Hire()
    {
        if (!CanHire) return NotNow;
        var agent = Sim.Spawn("Ada", World.Markers["stoker"].Cell);
        Sim.Crew.Enlist(agent);
        _workers.Add((agent.Id, Day));
        TendFires();
        Say("Ada takes the shovel. Coal and ashes look after themselves from now on.", agent.Cell);
        return Reason.None;
    }

    /// <summary>Nobody goes down into the yard for fewer scuttles of ash than this; a pan holds 20.</summary>
    private const int AshTrip = 8;

    /// <summary>Every fire gets its coal and every pan is emptied, also those built later.</summary>
    private void TendFires()
    {
        if (_workers.Count == 0) return;
        var (coal, ash) = (World.EntityDefs["coal"], World.EntityDefs["ash"]);
        if (Find("coal") is { } box)
            foreach (var fire in Of("firebox").ToList())
                if (!Sim.Crew.Hauls.Any(h => h.Good == coal.Name && h.To.EntityId == fire.Id)) Sim.Crew.Add(coal, 3, box, fire.Entity!, 2, keep: true);
        if (Find("ashes") is { } heap)
            foreach (var pan in Of("ash_pan").ToList())
                if (Sim.Machines.CountOf(pan.Entity!, ash) is >= AshTrip and var lies && !Sim.Crew.Hauls.Any(h => h.Good == ash.Name && h.From.EntityId == pan.Id)) Sim.Crew.Add(ash, lies, pan.Entity!, heap, 1);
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

    /// <summary>Shuts a customer off, or on again.</summary>
    public void CutOff(Customer c, bool off) => c.CutOff = off;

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
