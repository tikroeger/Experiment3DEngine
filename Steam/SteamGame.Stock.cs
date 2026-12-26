using Sim;
using Sim.Scenarios;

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

    /// <summary>What cutting them off does to the floor after them, for the card: "" if nobody lives on them.</summary>
    private string StarvesWhom(Customer c) => _customers.FirstOrDefault(o => o.Signed && o.Open && !o.Away && !o.CutOff && LivesOn(o) == c) is { } next
        ? $" {Short(next)} runs out of {next.Def.Stuff} at {ScenarioTime(Clock.TimeOfDay + next.Left * ClockRate)}." : "";

    /// <summary>"Carding" for the carding floor: on a button, and where there are few words.</summary>
    private static string Short(Customer c) => c.Def.Title.Replace(" floor", "");

    /// <summary>Somebody with a promise is about to stand because a floor before them is cut off: that one has to come back for a while.</summary>
    private Advice? StockRunsOut()
    {
        foreach (var who in _customers.Where(c => c.Signed && c.Open && !c.Away && !c.CutOff && WishOf(c) is { State: RushState.On or RushState.Agreed }))
        {
            // The floor before them has to run, and the one before that as well if nothing lies there any more.
            var back = new List<Customer>();
            int left = who.Left;
            for (var from = LivesOn(who); from != null; from = LivesOn(from))
            {
                if (from.CutOff) back.Add(from);
                if (from.Left > Steam.Customer.Begins * 2) break;
                if (back.Count == 0) left += from.Left;
            }
            if (back.Count == 0 || left > 10 || (WishOf(who)!.Def.EndsAt - Clock.TimeOfDay) / ClockRate <= left) continue; // it lasts for a while, or to the end
            string names = Words(back.Select(c => "the " + c.Def.Title.ToLowerInvariant())).Replace(" or ", " and ");
            // Is there still too little for all of them, then somebody else goes for them who is not needed so soon.
            bool all = _customers.Where(c => c.Open && !c.Away && (!c.Idles || back.Contains(c))).Sum(WantsNow) <= Makes;
            var other = all ? null : _customers.Where(c => c != who && !back.Contains(c) && c.Signed && c.Open && !c.Away && !c.Idles && WishOf(c) == null)
                .Where(c => (back.FirstOrDefault(b => LivesOn(b) == c) is { } next ? next.Left + who.Left : StarvesIn(c)) > 20).MinBy(WantsNow);
            return new($"{who.Def.Title}: no more {who.Def.Stuff}", $"{(left == 0 ? "They stand" : $"At {ScenarioTime(Clock.TimeOfDay + left * ClockRate + 299)} they stand")}, and you have promised them more until {WishOf(who)!.Def.To}. Let {names} on again{(other != null ? $", and {Short(other).ToLowerInvariant()} does without instead" : "")}.",
                back[0].Def.Cell, () => { foreach (var c in back) CutOff(c, false); if (other != null) CutOff(other, true); return Reason.None; }, Urgent: true, Act: other != null ? "Change them" : "Let them on", Holds: () => back.Any(c => c.CutOff));
        }
        return null;
    }

    /// <summary>
    /// When the shaft sags, and when a floor with a promise has nothing left to work on, if it goes on like this or if this one is cut off as well: boilers and wheels give what the works do not make, and a floor that has nothing left to
    /// work on takes nothing any more. Reckoned as in <see cref="Lasts"/>, second by second to the end of the promise.
    /// </summary>
    private (long Sags, long Starves) LastsUntil(Customer? cut, long ends)
    {
        long starves = ends;
        long held = (long)Held * Math.Clamp(Pressure - 100, 0, 150) / 150, full = held;
        var left = _customers.ToDictionary(c => c, c => c.Left);
        var bare = _customers.Where(c => c.Bare).ToHashSet();
        for (long at = Clock.TimeOfDay; at < ends; at += ClockRate)
        {
            int units = 0;
            foreach (var c in _customers)
            {
                if (!c.Signed || c.Away || !c.Def.OpenAt(at)) continue;
                bool off = c.CutOff || c == cut || bare.Contains(c);
                if (LivesOn(c) is { Away: false } from && from.Def.OpenAt(at))
                {
                    left[c] = from.CutOff || from == cut || bare.Contains(from) ? Math.Max(0, left[c] - (off ? 0 : 1)) : Math.Min(c.Def.StockSeconds, left[c] + 2);
                    if (left[c] == 0) bare.Add(c);
                    else if (left[c] >= Steam.Customer.Begins) bare.Remove(c);
                }
                var wish = _wishes.FirstOrDefault(w => w.State is RushState.On or RushState.Agreed && w.Def.Customer == c.Name && w.Def.BeginsAt <= at && at < w.Def.EndsAt);
                if (wish != null && bare.Contains(c)) starves = Math.Min(starves, at);
                if (!off || wish != null && !c.CutOff && c != cut) units += c.Def.Wants + (wish?.Def.Extra ?? 0);
            }
            held = Math.Min(full, held - (units * 10 - CouldMake * 9) * ClockRate / 60);
            if (held < 0) return (at, starves);
        }
        return (ends, starves);
    }

    private static string ScenarioTime(long second) => ScenarioClock.FormatTime(second / 300 * 300);
}
