using Sim;

namespace Steam;

/// <summary>
/// One floor of a mill lives on another: the spinners on what is carded, the weavers on what is spun. Each has some of it lying by, and when the floor before it is cut off
/// for longer than that, it stands as well. So who does without is a question with more than one answer, and none lasts for ever.
/// </summary>
public sealed partial class SteamGame
{
    /// <summary>Whom they live on; null for whoever needs nobody, and for one who has not signed.</summary>
    public Customer? LivesOn(Customer c) => c.Def.On == "" ? null : _customers.FirstOrDefault(o => o.Name == c.Def.On && o.Signed);

    /// <summary>A second of work: it is used up while the floor before it stands, and comes back twice as quickly as soon as that runs.</summary>
    private void MindStock()
    {
        foreach (var c in _customers)
        {
            if (LivesOn(c) is not { Open: true, Away: false } from || !c.Open || c.Away) continue;
            if (!from.Idles) c.Left = Math.Min(c.Def.StockSeconds, c.Left + 2);
            else if (!c.Idles) c.Left = Math.Max(0, c.Left - 1);
            if (c.Left == 0 && !c.Bare)
            {
                (c.Bare, c.Steadily) = (true, 0);
                Record($"{c.Def.Title}: no more {c.Def.Stuff}, for the {from.Def.Title.ToLowerInvariant()} stands. So they stand as well.", c.Def.Cell, true);
            }
            else if (c.Bare && c.Left >= Steam.Customer.Begins)
            {
                c.Bare = false;
                if (ShaftTurns >= c.Def.From && !c.CutOff && c.Def.Thread > 0) c.Steadily = Steam.Customer.Steady + 1;
            }
        }
    }

    /// <summary>For how many seconds everybody with a promise still has what they work on if this one is cut off, or is so already.</summary>
    private int StarvesIn(Customer c)
    {
        int least = int.MaxValue;
        foreach (var next in _customers.Where(o => o.Signed && o.Open && !o.Away && LivesOn(o) == c))
        {
            if (WishOf(next) is { State: RushState.On or RushState.Agreed }) least = Math.Min(least, next.Left);
            if (StarvesIn(next) is < int.MaxValue and var later) least = Math.Min(least, next.Left + later);
        }
        return least;
    }

    /// <summary>What cutting them off does to the floors after them, for the card: "" if nobody lives on them.</summary>
    private string StarvesWhom(Customer c) => _customers.FirstOrDefault(o => o.Signed && o.Open && !o.Away && !o.CutOff && LivesOn(o) == c) is { } next
        ? $"; the {next.Def.Title.ToLowerInvariant()} then has {next.Def.Stuff} until {ScenarioTime(Clock.TimeOfDay + next.Left * ClockRate)}" : "";

    private static string ScenarioTime(long second) => Sim.Scenarios.ScenarioClock.FormatTime(second / 300 * 300);

    /// <summary>Somebody with a promise is about to stand because a floor before them is cut off: that one has to come back for a while.</summary>
    private Advice? StockRunsOut()
    {
        foreach (var off in _customers.Where(c => c.CutOff && c.Open && !c.Away))
        {
            int left = StarvesIn(off);
            if (left > 15) continue;
            var who = _customers.Where(c => c.Signed && c.Open && !c.Away && WishOf(c) is { State: RushState.On or RushState.Agreed } && (LivesOn(c) == off || LivesOn(c) is { } mid && LivesOn(mid) == off)).MinBy(c => c.Left)!;
            if ((WishOf(who)!.Def.EndsAt - Clock.TimeOfDay) / ClockRate <= left) continue; // it lasts to the end
            string name = off.Def.Title.ToLowerInvariant();
            return new($"{who.Def.Title}: no more {who.Def.Stuff}", $"{(left == 0 ? "They stand" : $"At {ScenarioTime(Clock.TimeOfDay + left * ClockRate + 299)} they stand")}, for the {name} is cut off, and you have promised them more until {WishOf(who)!.Def.To}. Let the {name} on; then somebody else can do without.",
                off.Def.Cell, () => { CutOff(off, false); return Reason.None; }, Act: "Let them on", Holds: () => off.CutOff);
        }
        return null;
    }
}
