using Sim;

namespace Tide;

/// <summary>What the game tells somebody who plays for the first time. It changes nothing.</summary>
public sealed partial class TideGame
{
    /// <summary>
    /// What somebody who plays for the first time would want to be told just now; null if nothing. It says what can be done
    /// and why, not what the answer is.
    /// </summary>
    public string? Advice()
    {
        var able = Able.ToList();
        if (able.Count == 0) return null;
        bool Inside(Member m) => World.Zones.Contains("house", m.Agent.Cell);
        if (!able.Any(Inside)) return Seconds < 60 ? "Go in by the front door: click the floor behind it" : null;
        if (able.FirstOrDefault(MustGoUp) is { } late) return $"{late.First} must go up now: soon the water is too deep to get out";
        if (Sim.Mode == TimeMode.TurnBased) return able.All(m => IsLit(m.Agent.Cell)) ? "In the light they cannot touch you. Enter ends the turn" : "Into the light, or away from them: L lights a lantern. Enter ends the turn";
        var lamps = able.Select(m => (Who: m, Lamp: LampOf(m))).Where(l => l.Lamp != null).ToList();
        if (lamps.Where(l => l.Lamp!.IsOn && OilIn(l.Lamp) < 30).Select(l => l.Who).FirstOrDefault() is { } low)
            return Flasks > 0 ? $"{low.First}'s lantern burns low: O pours in a flask of oil" : $"{low.First}'s lantern burns low and there is no oil: look for a can, or light a lamp on a wall";
        if (able.FirstOrDefault(m => Inside(m) && !IsLit(m.Agent.Cell)) is { } dark)
            return $"{dark.First} stands in the dark and loses nerve" + (LampOf(dark) is not { } lamp ? $", without a lantern: bring {dark.First} to somebody who has light"
                : Drowns(lamp) ? ", and the water keeps the lantern out: go where it is less deep"
                : OilIn(lamp) > 0 ? ": L lights the lantern"
                : Flasks > 0 ? ": the lantern is dry, O fills and lights it" : $": the lantern is dry and there is no oil. Bring {dark.First} to somebody who has light");
        int done = World.Entities.All.Count(e => e.Get(TideKeys.Searched).AsBool) + Known.Count();
        if (done == 0) return SeaLevel < 1.4 && Party.All(m => m.Agent.Cell.Y >= 4) ? "The cellar goes under first, so look there first: click the cellar door" : "Click on furniture to search it, and on what you find to read it";
        if (Known.Count() is > 0 and < 4 && SeaLevel < 4 && Party.All(m => m.Agent.Cell.Y >= 4) && Find("cellar_door").IsOpen && SeaLevel > 2)
            return "The sea comes up the cellar stairs next. A shut cellar door holds it for a while";
        return null;
    }

    /// <summary>Somebody is down and nobody carries them: what to do, or who is helping already; null if not. Whoever has no help comes first. Stands beside the advice, and does not hide it.</summary>
    public string? Emergency()
    {
        if (Party.Where(m => m.State == MemberState.Down && m.CarriedBy < 0).OrderBy(m => HelperOf(m) != null).FirstOrDefault() is not { } down) return null;
        if (HelperOf(down) is { } helper) return $"{down.First} is down: {helper.First} is helping";
        bool close = SeaLevel > 1 + 3 * FloorOf(down.Agent.Cell.Y) - 1;
        return $"{down.First} is down: click on {down.First} or the card to help{(close ? ", the water is close!" : "")}";
    }

    /// <summary>What the party is after: clues first, then the thing, then its place.</summary>
    public string NextGoal()
    {
        if (Known.Count() < 6) return "Search the house for clues";
        if (Able.Select(m => RelicOf(m.Agent)).FirstOrDefault(r => r != null) is not { } relic)
            return $"Ring your answer in the notebook (N), then fetch the thing: {List(Lore.Things.Select(t => t.Short))}";
        return $"Take the {Label(relic)} to its place and click there: {List(Places())}";
    }

    /// <summary>The four places as one finds them: "altar (chapel)".</summary>
    public IEnumerable<string> Places() => Lore.Places.Select((p, i) => $"{Label(Find($"place_{i}"))} ({p.Short})");

    public static string List(IEnumerable<string> four) => four.ToList() is var all ? $"{string.Join(", ", all.SkipLast(1))} or {all[^1]}" : "";

    /// <summary>Is the way up about to be cut off for somebody? Out of the cellar Ines and Emlyn get until the sea stands at 1.8 m, over the ground floor until 4.8 m.</summary>
    private bool MustGoUp(Member who) => who.Agent.Cell.Y is var y && (y < 4 ? SeaLevel >= 1.5 : y < 7 && DepthAt(who.Agent.Cell) > 0.4);
}
