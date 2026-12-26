using Sim;

namespace Steam;

/// <summary>
/// Somebody who plays after a plan, only by what a player can do too. The plans differ in what they buy, whom they sign and how well they look after the fire,
/// so that a test can tell whether there is more than one way through the level.
/// </summary>
public sealed class SteamBot(SteamBot.Plan plan)
{
    /// <param name="Signs">Whom it signs, as soon as they offer.</param>
    /// <param name="Buys">The sets it buys, one after the other, each as soon as there is money for the whole of it.</param>
    /// <param name="Every">It looks at the gauges every so many seconds; 0: never.</param>
    /// <param name="Hires">It lets somebody else do the shovelling.</param>
    /// <param name="Forgets">On the first day, after so many seconds, it goes away until the next morning and leaves the fire to burn out.</param>
    /// <param name="Waits">It signs nobody for whom the works have no power yet.</param>
    /// <param name="LastDay">After this day it does nothing any more but turn the page.</param>
    public sealed record Plan(string Name, string[] Signs, string[] Buys, int Every = 4, bool Hires = true, int LastDay = int.MaxValue, int Forgets = 0, bool Waits = false);

    public static readonly Plan
        Greedy = new("greedy", ["weavers", "printers", "fair"], ["boiler", "engine", "regulators"]),
        Thrifty = new("thrifty", ["weavers", "printers", "fair"], ["heater", "engine", "regulators"]),
        Cautious = new("cautious", ["weavers", "printers", "fair"], ["regulators", "boiler", "engine"], Waits: true),
        Careless = new("careless", ["weavers", "printers", "fair"], ["boiler", "engine", "regulators"], Every: 25, Hires: false),
        Forgetful = new("forgetful", ["weavers", "printers", "fair"], ["heater", "engine", "regulators"], Hires: false, Forgets: 200),
        Idle = new("idle", ["weavers"], [], LastDay: 1);

    private int _bought;
    private long _second = -1;

    public int Bought => _bought;

    /// <summary>Call before every <see cref="SteamGame.Step"/>.</summary>
    public void Act(SteamGame game)
    {
        if (game.Phase == SteamPhase.Night) { Decide(game); game.NextMorning(); return; }
        long second = game.Sim.Tick / 60;
        if (game.Phase != SteamPhase.Day || second == _second) return;
        _second = second;
        if (game.Day > plan.LastDay || plan.Forgets > 0 && game.Day == 1 && second > plan.Forgets) return;
        if (plan.Every > 0 && second % plan.Every == 0) Look(game);
        Decide(game);
    }

    private void Decide(SteamGame game)
    {
        if (game.Day > plan.LastDay) return;
        if ((plan.Hires || plan.Forgets > 0 && game.Day > 1) && game.CanHire) game.Hire();
        // The named plans were made for the yard: in another level they sign whoever offers.
        var signs = game.Customers.Where(c => plan.Signs.Contains(c.Name)).ToList();
        foreach (var c in signs.Count > 0 || plan.Signs.Length == 0 ? signs : game.Customers)
        {
            if (game.IsOffered(c) && (!plan.Waits || game.Peak(c) <= game.Makes)) game.Accept(c);
        }
        if (_bought >= plan.Buys.Length) return;
        var sets = OfKind(game, plan.Buys[_bought]);
        if (sets.Count == 0 || sets.Any(game.IsBuilt) || sets.FirstOrDefault(game.IsOpen) is { } set && Buy(game, set)) _bought++;
    }

    /// <summary>The set of that name, or where there is none all of its kind: "engine" is a new engine on whichever floor has room. None if the level does not sell such a thing.</summary>
    private static List<SetDef> OfKind(SteamGame game, string name) =>
        game.Sets.Where(s => s.Name == name) is var one && one.Any() ? one.ToList() : game.Sets.Where(s => s.Name.StartsWith(name + "_", StringComparison.Ordinal)).ToList();

    /// <summary>What somebody does who watches needle and glass: coal, damper, main valve, pump.</summary>
    private void Look(SteamGame game)
    {
        int pressure = game.Sim.Networks.FindGauge("boiler")?.Value ?? 0, level = game.Sim.Networks.FindGauge("glass")?.Value ?? 0;
        foreach (var fire in game.Of("firebox").ToList())
        {
            if (game.Workers.Count == 0) game.Stoke(fire.Entity!);
            if (game.HolderOf(fire) == null) Turn(game, fire.Entity!, Math.Clamp((340 - pressure) * 10, 0, 1000));
        }
        MindTheJoint(game, pressure);
        if (game.Asked is { } wish && game.Pressure > 0) game.Answer(game.Customer(wish.Def.Customer), pressure > 200 && game.PeakWith(wish) <= game.Makes);
        foreach (var (thing, fault) in game.Ails().Where(a => a.Fault.Name == SteamGame.Bearing).ToList()) game.Care(thing, fault.Name);
        // A better engine does it all with less steam.
        foreach (var old in game.Of(SteamDefs.SmallEngine).ToList())
            if (game.Modern.Any(m => !m.Broken && m.Node!.LastCycles > 0)) Turn(game, old.Entity!, 0);
        // The tall one wants a crack of steam first.
        foreach (var tall in game.Of(LargeMachines.Upright).Where(m => !m.Broken && SteamGame.IsUnproved(m.Entity!)).ToList())
            if (game.OpeningAsked(tall.Entity!) is var set && set != (SteamGame.ColdFor(tall.Entity!) > 0 ? SteamGame.Crack : 1000)) game.SetOpening(tall.Entity!, set == 0 ? SteamGame.Crack : 1000);
        if (game.Find("pump") is { } pump && game.HolderOf(game.Sim.Machines.Of(pump)!) == null) Turn(game, pump, Math.Clamp((680 - level) * 5, 50, 1000));
        if (game.Find("cock") is { } cock) Turn(game, cock, level < 350 && pressure < 100 ? 1000 : 0);
    }

    /// <summary>In quarters, as the buttons have it, and only if it is worth sending somebody.</summary>
    private static void Turn(SteamGame game, Entity thing, int opening)
    {
        opening = (opening + 125) / 250 * 250;
        if (game.OpeningAsked(thing) is var now && now != opening && (Math.Abs(now - opening) > 250 || opening is 0 or 1000 || thing.Get(InstrumentKeys.Name).AsText == "main")) game.SetOpening(thing, opening);
    }

    /// <summary>The main valve is open, but for a leak it is shut in a quiet hour, or when it gets bad; and then it is opened slowly.</summary>
    private static void MindTheJoint(SteamGame game, int pressure)
    {
        if (game.Find("main") is not { } main) return;
        if (game.Find("main_2") is { } upper && game.UpperIsReady && !game.InCare(main)) Turn(game, upper, 1000);
        int leaks = game.Sim.Machines.Faults.Value(main, SteamGame.Joint);
        if (leaks >= 200 && (game.Quiet || leaks > 800))
        {
            Turn(game, main, 0);
            game.Care(main, SteamGame.Joint);
        }
        else if (pressure > 120 && !game.InCare(main)) Turn(game, main, game.Cured(SteamGame.Joint) > 0 && game.Sim.Machines.Faults.Warmth(main) < 1000 ? 250 : 1000);
    }

    /// <summary>Buys the whole of it at once, or nothing. If somebody stands in the way of a piece, that one follows later.</summary>
    public static bool Buy(SteamGame game, SetDef set)
    {
        if (!game.IsOpen(set) || game.IsWaiting(set) || game.Purse.Free < game.CostOf(set)) return false;
        while (!game.IsBuilt(set) && !game.IsWaiting(set))
            if (game.Place(set) is { IsNone: false } not) throw new InvalidOperationException($"{set.Name}: {game.NextOf(set)!.Thing}: {not}");
        return game.IsBuilt(set);
    }
}

/// <summary>Somebody who does nothing but what the advice says, every so many seconds.</summary>
public sealed class AdviceBot(int every = 4)
{
    /// <summary>What was done, one after the other.</summary>
    public List<string> Did { get; } = new();

    public void Act(SteamGame game)
    {
        if (game.Phase == SteamPhase.Night) { game.NextMorning(); return; }
        if (game.Phase != SteamPhase.Day || game.Sim.Tick % (60 * every) != 0) return;
        var advice = game.Advise();
        if (advice.Do is { } act) Did.Add(act() is { IsNone: false } not ? $"{advice.Title}: {not}" : advice.Title);
    }
}
