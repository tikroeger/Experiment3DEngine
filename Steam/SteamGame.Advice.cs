using Sim;

namespace Steam;

/// <summary>What is worth doing next.</summary>
/// <param name="How">How to do it, or why.</param>
/// <param name="Do">Does it for the player; null if there is nothing to do but to wait or to choose.</param>
/// <param name="Urgent">Something breaks if nobody does it.</param>
public sealed record Advice(string Title, string How, Int3? Where = null, Func<Reason>? Do = null, bool Urgent = false);

public sealed partial class SteamGame
{
    /// <summary>What the gauges on the boiler show: hundredths of a bar, and thousandths of full.</summary>
    public int Pressure => Sim.Networks.FindGauge("boiler")?.Value ?? 0;
    public int WaterLevel => Sim.Networks.FindGauge("glass")?.Value ?? 0;
    /// <summary>Scuttles in a firebox, any that is begun counted whole: those waiting, and the loose coal on the grate.</summary>
    public int CoalOn(Entity fire)
    {
        int loose = Sim.Machines.Of(fire)?.Node?.Level(0) ?? 0;
        // It lies in one corner of the firebox; which one depends on how that is turned.
        foreach (var cell in World.Entities.CellsOf(fire))
            if (World.GetFill(cell) is var fill && World.Materials[fill.Mat].Name == "coal") loose += fill.Amt;
        return Sim.Machines.CountOf(fire, World.EntityDefs["coal"]) + (loose + SteamDefs.Scuttle - 1) / SteamDefs.Scuttle;
    }

    /// <summary>What mending costs: a third of a new one, and at least two crowns. The town's fitter does it at once, also for a firm in debt.</summary>
    public int MendCost(Entity thing) => Math.Max(2, (Things.TryGetValue(thing.Def.Name, out var def) ? def.Cost : 12) / 3);

    public Reason Mend(Entity thing)
    {
        if (Phase == SteamPhase.Lost || Sim.Machines.Of(thing) is not { Def: { } def } m || !m.Broken && m.Damage == 0) return NotNow;
        Purse.Book(Entry.Built, -100L * MendCost(thing));
        Sim.Machines.Mend(thing, def.HitPoints);
        return Reason.None;
    }

    private Func<Reason> Opens(string name, int to) => () => Find(name) is { } e ? SetOpening(e, to) : NotNow;
    private int OpeningOf(string name) => Find(name) is { } e ? Sim.Machines.Of(e)?.Node?.Opening ?? 0 : 0;
    private bool IsHeld(string name) => Find(name) is { } e && Sim.Machines.Of(e) is { } m && HolderOf(m) != null;

    /// <summary>
    /// The one thing that is most worth doing: first what breaks, then what a customer goes without, then what earns more.
    /// Whoever does only this gets through the level (a test does).
    /// </summary>
    public Advice Advise()
    {
        if (Phase == SteamPhase.Night) return new("Turn the page", "Read what the day brought, then go on to the next one.");
        var fires = Of("firebox").Select(m => m.Entity!).ToList();
        int pressure = Pressure, level = WaterLevel;
        bool open = _customers.Any(c => c.Open && !c.Away), started = !Clock.Paused;
        Int3? At(string name) => Find(name)?.Cell;

        // ---- what breaks ----
        if (Sim.Machines.All.FirstOrDefault(m => m.Broken && m.Entity is { Placement: EntityPlacement.Cells }) is { Entity: { } wreck })
            return new($"Mend the {SteamDefs.Title(wreck.Def.Name)}", $"The town's fitter does it for {MendCost(wreck)} crowns. Click it, then \"Mend\".", wreck.Cell, () => Mend(wreck), true);
        if (Sim.Networks.Tick == 0) return new("Coal on the fire", "Click the firebox, then \"Shovel coal\".", At("fire"), () => Stoke(Find("fire")!)); // the gauges have not moved yet
        if (level < 200 && pressure < 25 && OpeningOf("cock") == 0)
            return new("Fill the boiler by hand", "There is no steam to drive the pump. Open the filling cock: the town main fills a boiler that has no pressure.", At("cock"), Opens("cock", 1000), true);
        if (OpeningOf("cock") > 0 && (level > 550 || pressure > 150)) return new("Shut the filling cock", "The pump can do it again.", At("cock"), Opens("cock", 0));
        if (level < 250 && !IsHeld("pump") && OpeningOf("pump") < 1000 && pressure >= 25)
            return new("Water!", "The boiler is nearly empty, and it will burst if it runs dry. Open the pump all the way.", At("pump"), Opens("pump", 1000), true);
        foreach (var fire in fires)
            if (pressure > 400 && Sim.Machines.Of(fire) is { Node: { Opening: > 100 } } m && HolderOf(m) == null)
                return new("Too much steam", "The safety valve blows, and that is coal thrown away. Shut the damper of the firebox.", fire.Cell, () => SetOpening(fire, 100));

        // ---- fire, water, steam ----
        if (_workers.Count == 0 && fires.FirstOrDefault(f => CoalOn(f) < 2) is { } hungry)
            return new("Coal on the fire", "Click the firebox, then \"Shovel coal\".", hungry.Cell, () => Stoke(hungry));
        if (open)
            foreach (var fire in fires)
                if (pressure < 250 && Sim.Machines.Of(fire) is { Node: { Opening: < 1000 } } m && HolderOf(m) == null)
                    return new("Open the damper", "More air, more fire. Click the firebox and open it all the way.", fire.Cell, () => SetOpening(fire, 1000));
        if (OpeningOf("main") < 1000 && pressure >= 120) return new("Open the main valve", "There is steam enough. Click the valve on the boiler: behind it the first copper is waiting, and pays.", At("main"), Opens("main", 1000));
        if (!IsHeld("pump"))
        {
            if (level < 500 && OpeningOf("pump") < 800) return new("More water", "The glass sinks. Open the pump further.", At("pump"), Opens("pump", 800));
            if (level > 850 && OpeningOf("pump") > 200) return new("Less water", "The boiler is full, and cold water costs heat. Shut the pump to a quarter.", At("pump"), Opens("pump", 200));
        }
        if (!started) return new("Wait for the needle", $"The water has to boil first. At 1.2 bar there is steam to give; now it is {pressure / 100.0:0.0}. Time does not run yet.", At("boiler"));

        // ---- what earns more ----
        if (CanHire) return new("Take on a stoker", "Ada shovels coal and carries ashes from now on. Today is a trial and costs nothing, then it is 6 crowns a day.", World.Markers["stoker"].Cell, Hire);
        if (_customers.FirstOrDefault(c => IsOffered(c) && Powered(c)) is { } next)
            return new($"Sign: {next.Def.Title}", $"They pay up to {next.CrownsAnHour:0.0} crowns an hour. Click \"Sign\" on their card.", next.Def.Cell, () => Accept(next));
        if (Level.Sets.FirstOrDefault(s => IsOpen(s) && IsBegun(s)) is { } begun)
            return Purse.Free >= CostOf(NextOf(begun)!)
                ? new($"{begun.Title}: go on building", $"Next is the {SteamDefs.Title(NextOf(begun)!.Thing)}, chalked on the ground.", NextOf(begun)!.Corners[0], () => Place(begun))
                : new($"{begun.Title}: save up", $"The next piece costs {CostOf(NextOf(begun)!)} crowns.", NextOf(begun)!.Corners[0]);
        var shop = Level.Sets.Where(s => IsOpen(s) && !IsBuilt(s)).ToList();
        var pays = shop.Where(s => CostOf(s) <= Purse.Free).ToList();
        if (pays.Count > 0)
            return new(pays.Count == 1 ? $"You can pay for: {pays[0].Title}" : "Money to spend", pays.Count == 1 ? pays[0].About : $"You can pay for {Words(pays.Select(s => s.Title.ToLowerInvariant()))}, one at a time. Read what each is good for.",
                pays[0].Pieces[0].Corners[0], () => Place(pays[0]));
        if (_customers.FirstOrDefault(c => c is { Signed: true, Open: true, Away: false } && c.Share < Steam.Customer.Enough && c.WantedToday > 10 * StepsASecond * c.Def.Wants) is { } less)
            return new($"{less.Def.Title}: not enough", pressure < 200 ? "The pressure is low: together they want more than the fire gives. A second boiler gives more, a heater saves some." : "It needs a moment.", less.Def.Cell);
        if (shop.Count > 0) return new("Keep it steady", $"Next thing to save for: {shop[0].Title.ToLowerInvariant()}, {CostOf(shop[0])} crowns.");
        return new("Keep it steady", Done ? "The wash-house is yours. Go on for as long as you like." : $"Serve any {Level.Goal} customers well for one whole day.");
    }

    /// <summary>What to think about for tomorrow, for the page of the day: what was short today, or what is new.</summary>
    public string Question()
    {
        if (Done) return "All of them are content. How long can you keep it so, and what is left over at the end of a day?";
        if (_customers.Where(c => c.Signed && !c.Late && !c.GoodDay && c.WantedToday > 0).MinBy(c => c.GotToday * 1000 / c.WantedToday) is { } worst)
            return worst.GotToday * 1000 < worst.WantedToday * 900 && IsBuiltAny("engine") && !IsBuiltAny("boiler") && !IsBuiltAny("heater")
                ? $"{worst.Def.Title}: only {worst.GotToday * 100 / worst.WantedToday} % of what they wanted. One fire is not enough for all of them. More fire, or less waste?"
                : $"{worst.Def.Title}: {worst.GotToday * 100 / worst.WantedToday} %, and 95 make a good day. When did the needle fall, and why?";
        if (_customers.FirstOrDefault(IsOffered) is { } next) return $"{next.Def.Title}: they would like to sign. Is there steam enough for them?";
        return Level.Sets.FirstOrDefault(s => IsOpen(s) && !IsBuilt(s)) is { } set ? $"{set.Title}, {CostOf(set)} crowns: is it worth it?" : "Can tomorrow do with less coal?";
        bool IsBuiltAny(string name) => Level.Sets.Any(s => s.Name == name && IsBuilt(s));
    }

    /// <summary>Whoever wants a shaft turned is no use before there is an engine.</summary>
    private bool Powered(Customer c) => c.Def.Sold != "power" || Level.Sets.Where(s => s.Pieces.Any(p => p.Thing == SteamDefs.SmallEngine)).Any(IsBuilt);

    private static string Words(IEnumerable<string> list) => list.ToList() is var all && all.Count < 2 ? string.Concat(all) : string.Join(", ", all[..^1]) + " or " + all[^1];
}
