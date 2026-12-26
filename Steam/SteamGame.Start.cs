using Sim;

namespace Steam;

/// <summary>
/// The first start of the tall engine. It is the dearest thing in the game, and it does not simply run once it is paid for: it comes cold and with its throttle shut, and drinks nothing while the rest of it is built.
/// A crack of steam for half an hour warms it and lets the water out; then it can have it all. When, is for the player to say: at noon nobody misses the steam. Whoever opens it cold hears the water strike in the cylinder.
/// All of it is kept on the engine itself. One from a save in which nobody had to do that has nothing of it, and simply runs.
/// </summary>
public sealed partial class SteamGame
{
    private const string StillCold = "cold", Unproved = "unproved", AskAgain = "ask_again";
    /// <summary>Seconds of steam that it takes: half an hour of the day. And how far the throttle may be open for it.</summary>
    public const int WarmsFor = 15, Crack = 250;
    /// <summary>Hundredths of a bar in its pipe, from which on there is steam enough to warm it, or to throw the water about.</summary>
    private const int SteamThere = 50;
    /// <summary>So dry is its bearing after the blow, in thousandths: it chirps, and wants oil.</summary>
    private const int Shaken = 300;

    /// <summary>Seconds for which it still has to be warmed; 0 for whatever is warm, or never had to be.</summary>
    public static int ColdFor(Entity engine) => (int)engine.Get(StillCold).AsNumber;
    /// <summary>Has it never yet had all its steam?</summary>
    public static bool IsUnproved(Entity engine) => engine.Get(Unproved).AsBool;

    private void ComesCold(BuiltThing built)
    {
        if (built.Entity is not { } e || e.Def.Name != LargeMachines.Upright) return;
        e.Set(StillCold, WarmsFor);
        e.Set(Unproved, true);
        if (Sim.Machines.Of(e)?.Node is { } node) node.Opening = 0;
    }

    /// <summary>At the end of every second, and once in each: what is called at its beginning is called in each of its first six ticks.</summary>
    private void WarmUp()
    {
        foreach (var m in Of(LargeMachines.Upright).Where(m => !m.Broken && IsUnproved(m.Entity!)).ToList())
        {
            var (e, node) = (m.Entity!, m.Node!);
            int cold = ColdFor(e);
            if (node.Opening == 0 || Sim.Networks.Reading(node, 0) < SteamThere) continue;
            if (cold == 0)
            {
                if (node.Opening <= Crack || Sim.Networks.Reading(node, 1) < 200) continue;
                e.Set(Unproved, false);
                Record($"The tall engine runs! The works make {CouldMake} units now.{(Pressure < GoodNeedle ? " It drinks: the needle will stand low for a while. Watch the shaft instead: its turns are what counts." : "")}", e.Cell); // "great" is only what the level is won with
            }
            else if (node.Opening > Crack)
            {
                node.Opening = 0;
                e.Set(StillCold, WarmsFor);
                Sim.Machines.Faults.Set(e, Bearing, Math.Max(Shaken, Sim.Machines.Faults.Value(e, Bearing)));
                const string blow = "A heavy thud! Water stood in the cold cylinder of the tall engine. The throttle is shut again, and the bearing wants oil.";
                if (_notes.Count < MostNotes) _notes.Add($"{Clock.TimeText}  {blow}");
                News?.Invoke(new(blow, e.Cell, Bad: true) { Knocks = true });
            }
            else
            {
                e.Set(StillCold, cold - 1);
                if (cold == 1) Say("The tall engine is warm, and no more water comes. Now it can have all the steam.", e.Cell);
            }
        }
    }

    /// <summary>Is there steam enough to ask? The needle may be low, for warming takes little, and what the engine gives then is worth more; but the question must not come and go with every breath of it.</summary>
    private bool _tallAsks;

    /// <summary>Why the dearest thing in the works does nothing, for a card that speaks of too little power; "" if it runs, or is not there.</summary>
    private string TallIsCold => Of(LargeMachines.Upright).Any(m => !m.Broken && ColdFor(m.Entity!) > 0 && OpeningAsked(m.Entity!) == 0) && !Sets.Any(s => IsBegun(s) && s.Pieces.Any(p => p.Thing == LargeMachines.Upright))
        ? $" The tall engine stands cold: with half an hour of a crack of steam and then all of it, the works make {WithIt}." : "";

    /// <summary>What the works make once it runs.</summary>
    private int WithIt => MakesWith(Fires, Of(SteamDefs.Heater).Any(m => !m.Broken) && Of(SteamDefs.SmallEngine).Any(m => !m.Broken), Modern.Where(Runs).Sum(Drinks) + SteamDefs.TallDrinks);

    /// <summary>What there is to do for it; null if there is none, if it runs, or if this is no hour for it.</summary>
    private Advice? FirstStart()
    {
        if (Of(LargeMachines.Upright).FirstOrDefault(m => !m.Broken && IsUnproved(m.Entity!)) is not { Entity: { } tall } || Sets.Any(s => IsBegun(s) && s.Pieces.Any(p => p.Thing == LargeMachines.Upright))) return null;
        int cold = ColdFor(tall), asked = OpeningAsked(tall);
        if (cold == 0)
            return asked > Crack ? null : new("The tall engine is warm", $"The water is out. Now open the throttle all the way: from then on the works make {WithIt} units.", tall.Cell, () => SetOpening(tall, 1000), Act: "Open it all the way", Holds: () => IsUnproved(tall) && OpeningAsked(tall) <= Crack);
        if (asked > Crack)
            return new("Too far: the tall engine is cold", "Somebody is on the way to open it all the way. Cold as it is, water would strike in its cylinder and hurt the bearing. There is still time: only a crack, until it is warm.", tall.Cell, () => SetOpening(tall, Crack), Urgent: true, Act: "Back to a crack", Holds: () => ColdFor(tall) > 0 && OpeningAsked(tall) > Crack);
        if (asked > 0)
            return new("The tall engine warms up", $"About {Math.Max(5, (cold * ClockRate / 60 + 4) / 5 * 5)} minutes more, then the water is out of its cylinder. Leave the throttle as it is until then.", tall.Cell);
        // Not in the middle of a promise, nor with hardly any steam. Whoever wants to can do it all the same, at the engine.
        // On the last days before the great order it is asked whatever the needle says: that may be low just because this engine stands.
        _tallAsks = Pressure >= (_tallAsks ? 95 : 120) || DaysToOrder <= 1;
        if (RushIsNear || !_tallAsks || Day * 86400L + Clock.TimeOfDay < tall.Get(AskAgain).AsNumber) return null;
        var needs = _wishes.Where(w => w.State == RushState.Agreed && PeakWith(w) > CouldMake).MinBy(w => w.Def.BeginsAt);
        bool morning = Clock.TimeOfDay < 12 * 3600;
        return new("Start the tall engine?", "It is cold. Open the throttle a crack for half an hour, until it is warm and the water is out, and then all the way. If you open it all the way while it is cold, water strikes in the cylinder, and that hurts its bearing.\n"
            + (Quiet ? "Now is a good hour: nobody needs the steam." : $"Warming takes steam that the floors need now. {(morning ? "At noon" : "Early tomorrow")} nobody needs it.")
            + (needs == null ? "" : $" But the {Customer(needs.Def.Customer).Def.Title.ToLowerInvariant()} makes it {PeakWith(needs)} units from {needs.Def.From} on, and without the tall engine you make {CouldMake}."), tall.Cell,
            () => SetOpening(tall, Crack), Holds: () => ColdFor(tall) > 0 && OpeningAsked(tall) == 0,
            Or: [new("Open it a crack", () => SetOpening(tall, Crack)), new(morning ? "Ask me at noon" : "Ask me tomorrow", () => { tall.Set(AskAgain, (int)(Day * 86400L + (morning ? 12 * 3600 : 86400 + Dawn))); return Reason.None; })]);
    }
}
