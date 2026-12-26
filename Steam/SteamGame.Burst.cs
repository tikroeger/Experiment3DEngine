using System.Globalization;
using Sim;

namespace Steam;

/// <summary>
/// When a boiler bursts: what is said about it, and what the town's fitter puts right again. The blast tears pipes that came with the works,
/// and nobody could know how they ran; so the fitter mends the boiler with all that it tore, and leaves some water in it, for the fire below is still burning.
/// </summary>
public sealed partial class SteamGame
{
    /// <summary>Written on a boiler: the pipes that burst near it, as "x,y,z,kind,sides;" each.</summary>
    private const string Torn = "torn";
    /// <summary>As far from the boiler as this, in cells along the three ways, the fitter looks at pipes and shafts.</summary>
    private const int BlastReach = 16;
    /// <summary>What the fitter pours into a boiler, about half of what it holds.</summary>
    private const int WaterFromTown = 500;

    private static string TornBy(Entity thing) => thing.Get(Torn).AsText ?? "";
    /// <summary>How many lengths of pipe have burst that this boiler is to be mended with.</summary>
    public static int TornPipes(Entity thing) => TornBy(thing).Count(c => c == ';');

    private bool IsUp(Int3 cell) => Level.SecondIsUp && cell.Y >= Level.Storey;

    /// <summary>Under a boiler upstairs that has no pump yet: it is still being built. A fire there would boil it dry and burst it, and everybody would wait for its coal; so nobody lights it.</summary>
    private bool IsUnfed(Entity fire) => IsUp(fire.Cell) && Find("pump_2") == null;
    /// <summary>"boiler" as long as there is only one, or both stand side by side.</summary>
    private string BoilerName(Int3 cell) => Of("boiler").Select(b => IsUp(b.Entity!.Cell)).Distinct().Count() < 2 ? "boiler" : IsUp(cell) ? "boiler upstairs" : "boiler in the cellar";

    private void Tear(NetworkSegment gone)
    {
        string kind = Sim.Networks.Catalog.Kinds[gone.Kind].Name;
        if (!kind.EndsWith("_pipe", StringComparison.Ordinal) && kind != PlantKit.Shaft.Name) return;
        if (Of("boiler").Select(m => m.Entity!).MinBy(e => Math.Abs(e.Cell.X - gone.Cell.X) + Math.Abs(e.Cell.Y - gone.Cell.Y) + Math.Abs(e.Cell.Z - gone.Cell.Z)) is not { } near) return;
        near.Set(Torn, TornBy(near) + string.Create(CultureInfo.InvariantCulture, $"{gone.Cell.X},{gone.Cell.Y},{gone.Cell.Z},{kind},{(int)gone.Sides};"));
    }

    /// <summary>After the boiler itself: its pipes, some water, and a look at the others, which the same fire may have worn.</summary>
    private void MendAround(Entity boiler, bool burst)
    {
        foreach (string piece in TornBy(boiler).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] p = piece.Split(',');
            int At(int i) => int.Parse(p[i], CultureInfo.InvariantCulture);
            Sim.Networks.AddSegment(new(At(0), At(1), At(2)), Sim.Networks.Catalog.KindId(p[3]), (NetworkSides)At(4)); // unless somebody has laid one there
        }
        boiler.Set(Torn, "");
        ushort shell = Sim.Networks.Catalog.KindId("boiler");
        // What the blast has only worn would break by itself an hour later, and nobody could know why.
        if (burst)
            foreach (var near in Sim.Networks.Segments.Where(s => Sim.Networks.WearOf(s.Cell, s.Kind) > 0 && Math.Abs(s.Cell.X - boiler.Cell.X) + Math.Abs(s.Cell.Y - boiler.Cell.Y) + Math.Abs(s.Cell.Z - boiler.Cell.Z) <= BlastReach).ToList())
                Sim.Networks.Repair(near.Cell, near.Kind);
        foreach (var other in Of("boiler").Where(m => !m.Broken).Select(m => m.Entity!))
            foreach (var cell in World.Entities.CellsOf(other)) Sim.Networks.Repair(cell, shell);
        // Those side by side are one vessel, and all of them are as empty as this one.
        if (burst) Sim.Networks.Put(boiler.Cell, shell, PlantKit.Water, WaterFromTown * Of("boiler").Count(m => !m.Broken && IsUp(m.Entity!.Cell) == IsUp(boiler.Cell)), Cold);
    }

    private void TellBurst(NetworkAlarm alarm, string kind)
    {
        if (kind == "boiler")
            Record($"The {BoilerName(alarm.Cell)} has burst! {(alarm.Value < 1000 || Sim.Networks.FindGauge(IsUp(alarm.Cell) ? "glass_2" : "glass") is { Value: < 20 } ? "It was fired without water" : "There was too much pressure in it")}. The town's fitter can mend it.", alarm.Cell, true);
        else if (!Of("boiler").Any(b => b.Broken)) Record($"The {kind} has burst! The town's fitter can put it back.", alarm.Cell, true); // else it is part of the same mishap, and the card counts them
    }

    private Advice? MendWhatBroke()
    {
        if (Sim.Machines.All.FirstOrDefault(m => m.Broken && m.Entity is { Placement: EntityPlacement.Cells }) is { Entity: { } wreck })
        {
            bool boiler = wreck.Def.Name == "boiler";
            int pipes = TornPipes(wreck);
            return new($"Mend the {(boiler ? BoilerName(wreck.Cell) : SteamDefs.Title(wreck.Def.Name))}",
                $"The town's fitter does it for {MendCost(wreck)} crowns{(pipes > 0 ? $", with {(pipes == 1 ? "the piece" : $"the {pipes} pieces of pipe and shaft")} that the blast tore" : "")}. "
                + (boiler ? "It comes back half full. " : "") + "Click it, then \"Mend\".", wreck.Cell, () => Mend(wreck), true, Act: $"Mend it, {MendCost(wreck)} crowns");
        }
        if (Of("boiler").Select(m => m.Entity!).FirstOrDefault(e => TornPipes(e) > 0) is { } near)
            return new("Mend the pipes", $"{(TornPipes(near) == 1 ? "A piece of pipe or shaft has" : $"{TornPipes(near)} pieces of pipe and shaft have")} burst near the {BoilerName(near.Cell)}. The town's fitter puts them back for {MendCost(near)} crowns.",
                near.Cell, () => Mend(near), true, Act: $"Mend them, {MendCost(near)} crowns");
        return null;
    }

    /// <summary>The mark of a regulator that the card has switched off: only such a one is offered to be switched on again.</summary>
    private const string Lent = "Lent";

    /// <summary>Shuts a damper, and takes it from its regulator for as long, if it has one.</summary>
    private Reason Shut(Entity fire, int opening)
    {
        if (Sim.Machines.Of(fire) is { } m && HolderOf(m)?.Entity is { } regulator)
        {
            Sim.Machines.Switch(regulator, false);
            regulator.Set(Lent, true);
        }
        return SetOpening(fire, opening);
    }

    /// <summary>The regulator that was switched off so that this fire could be kept low.</summary>
    private Entity? LentBy(Entity fire) => Sim.Machines.Of(fire)?.Node is not { } node ? null
        : Sim.Machines.All.FirstOrDefault(m => m.Control is { Enabled: false } c && c.Node == node && !m.Broken && m.Entity!.Get(Lent).AsBool)?.Entity;

    /// <summary>What each glass showed in the last seconds, the oldest first: only to tell how fast it sinks, so it is not in a save.</summary>
    private readonly Dictionary<string, Queue<int>> _glassWas = new();
    /// <summary>So many seconds are looked back on, and so many at least: a glass goes up and down with every bucket of coal.</summary>
    private const int LooksBack = 30, AtLeast = 12;

    private void WatchGlasses()
    {
        foreach (string glass in new[] { "glass", "glass_2" })
        {
            if (Sim.Networks.FindGauge(glass) is not { } gauge) continue;
            if (!_glassWas.TryGetValue(glass, out var was)) _glassWas[glass] = was = new();
            was.Enqueue(gauge.Value);
            if (was.Count > LooksBack) was.Dequeue();
        }
    }

    /// <summary>The time of day at which this glass shows a dry boiler if it goes on sinking as it does; 0 if it does not sink, or nobody can say yet.</summary>
    internal long DryAt(string glass)
    {
        if (!_glassWas.TryGetValue(glass, out var was) || was.Count < AtLeast || was.Peek() - was.Last() is not (> 0 and var sank)) return 0;
        return Clock.TimeOfDay + (long)Math.Max(0, was.Last() - Dry) * (was.Count - 1) * ClockRate / sank;
    }

    /// <summary>Water in a boiler before anything else: each has its own glass, its own pump and its own fire, if they stand on different floors.</summary>
    private Advice? WaterFor(string glass, string pump, List<Entity> fires, int pressure)
    {
        if (Sim.Networks.FindGauge(glass) is not { } gauge || Find(pump) is not { } feeds) return null;
        int level = gauge.Value;
        bool alone = Find("glass_2") == null;
        string which = alone ? "boiler" : BoilerName(Find(glass)?.Cell ?? feeds.Cell);
        var hot = fires.Where(f => OpeningAsked(f) > Embers).ToList();
        // A regulator looks at the needle and not at the glass: it opens the damper again as long as it is on.
        string held = hot.Any(IsHeldAt) ? " Its regulator is switched off for that, or it would open it again." : "";
        // Without pressure it is no less in danger as long as there is a fire below: the plates glow all the sooner.
        if (level < Dry && (pressure >= 25 || hot.Any(f => CoalOn(f) > 0)))
        {
            // One order, the same as the news gives: less fire and more water, both at once.
            bool thirsty = OpeningOf(pump) < 1000 && !IsHeld(pump);
            if (hot.Count > 0 || thirsty)
                return new($"The {which} runs dry!", $"It bursts if it is fired without water. Shut the damper of {(alone ? "the" : "its")} firebox and open {(alone ? "the" : "its")} pump all the way.{held}", feeds.Cell, () =>
                {
                    if (thirsty && Opens(pump, 1000)() is { IsNone: false } not) return not;
                    foreach (var fire in hot)
                        if (Shut(fire, Embers) is { IsNone: false } no) return no;
                    return Reason.None;
                }, true, Act: "Do both");
            return new("Wait for water", $"The glass{(alone ? "" : $" of the {which}")} shows {level / 10} %. The pump gives all it has: leave the fire low until a quarter is there again.", Find(glass)?.Cell, Urgent: true);
        }
        if (level < 250 && !IsHeld(pump) && OpeningOf(pump) < 1000 && pressure >= 25)
            return new("Water!", $"The {which} is nearly empty, and it will burst if it runs dry. Open {(alone ? "the" : "its")} pump all the way.", feeds.Cell, Opens(pump, 1000), true);
        // One of them, and not the other as well: two at a half are no more than a single fire.
        if (level < 250 && pressure >= 150 && fires.Count > 1 && OpeningOf(pump) >= 1000 && fires.Sum(OpeningAsked) > (level < 180 && pressure >= 220 ? 1000 : 1500) && fires.Where(f => OpeningAsked(f) > 500).MaxBy(OpeningAsked) is { } wide)
            return new("The pump cannot keep up", $"The glass shows {level / 10} %, and the pump gives all it has: {fires.Count} fires boil away more than it brings. Shut the damper of one to a half until it shows 40 %.{(_wishes.Where(w => w.State == RushState.On).MaxBy(w => w.Def.EndsAt) is { } runs ? $" The needle sinks a little for it; but the water has to last beyond {runs.Def.To}, until which you have promised more." : "")}{(IsHeldAt(wide) ? " Its regulator is switched off as long." : "")}", wide.Cell, () => Shut(wide, 500), Act: "Shut it to a half");
        // The pump is driven by the steam it is to make possible. Under this it only just holds the glass, and whoever waits then waits for ever.
        if (level is >= Dry and < 250 && pressure is >= 25 and < 80 && OpeningOf(pump) >= 1000 && fires.All(f => OpeningAsked(f) <= Embers) && fires.FirstOrDefault(f => CoalOn(f) > 0) is { } low)
            return new("The pump has no steam", $"The glass{(alone ? "" : $" of the {which}")} shows {level / 10} %, and at {pressure / 100.0:0.0} bar the pump cannot bring more. A little more fire: open the damper to a half, and watch the glass.", low.Cell, () => Shut(low, 500), Act: "Open it to a half");
        if (level < 250 && pressure >= 25 && fires.All(f => OpeningAsked(f) <= Embers))
            return new("Wait for water", $"The glass{(alone ? "" : $" of the {which}")} shows {level / 10} %. The pump gives all it has: leave the fire low until a quarter is there again.", Find(glass)?.Cell);
        return null;
    }
}
