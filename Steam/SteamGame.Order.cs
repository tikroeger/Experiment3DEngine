namespace Steam;

/// <summary>What a level is won with: the great order of one day. It is known from the first morning, and comes again every second day until it has been kept.</summary>
/// <param name="Keep">So many of the wishes that are marked <see cref="RushDef.Wins"/> have to be kept, all on one day.</param>
/// <param name="Aim">In a sentence, for the card and the page: "Keep both orders from Paris."</param>
/// <param name="Heralded">On the evening of this day the page speaks of it for the first time, with <paramref name="Herald"/>; 0: only on the evening before.</param>
/// <param name="Again">What is said on the evening before it comes a second time, and every time after that.</param>
public sealed record OrderDef(int Keep, string Aim, int Heralded = 0, string Herald = "", string Again = "");

public sealed partial class SteamGame
{
    /// <summary>There has been a day on which as many were served well as the level asks for. In a level without a great order that is what wins it.</summary>
    public bool Praised { get; private set; }

    /// <summary>The day of the great order among the days of the level, or 0.</summary>
    private int OrderOn => Level.Order == null ? 0 : Level.Rushes.First(r => r.Wins).Day;

    /// <summary>
    /// Which day of the level's list a day is. After the last it begins again. As long as the great order has not been kept, it comes back every second day, and in between are two of the days before it, but not the last, for that one leads up to it.
    /// </summary>
    private int DayOfRushes(int day)
    {
        if (Level.Rushes.Length == 0) return 0;
        int order = OrderOn, past = day - order;
        if (order == 0 || Done || past <= 0) return (day - 1) % Level.Rushes.Max(r => r.Day) + 1;
        return past % 2 == 0 ? order : Math.Max(1, order - 2 - past / 2 % 2);
    }

    private static bool IsKept(Wish wish) => wish is { State: RushState.None, Wanted: > 0 } && wish.Got * 1000 >= wish.Wanted * 900;
    /// <summary>Has the great order been kept today?</summary>
    public bool OrderIsKept => Level.Order is { } order && _wishes.Count(w => w.Def.Wins && IsKept(w)) >= order.Keep;

    /// <summary>In how many days the great order comes, 0 for today; -1 if there is none or it has been kept. In the evening today is over.</summary>
    public int DaysToOrder
    {
        get
        {
            if (Level.Order == null || Done) return -1;
            int days = Phase == SteamPhase.Night || Clock.TimeOfDay >= Level.Rushes.Where(r => r.Wins).Max(r => r.EndsAt) ? 1 : 0;
            while (DayOfRushes(Day + days) != OrderOn) days++;
            return days;
        }
    }

    /// <summary>Units that all together will want at the worst moment of the great order, also those who have not signed yet.</summary>
    public int OrderWants
    {
        get
        {
            int most = 0;
            foreach (var one in Level.Rushes.Where(r => r.Wins))
                for (long at = one.BeginsAt; at < one.EndsAt; at += 900)
                    most = Math.Max(most, _customers.Where(c => c.Def.OpenAt(at)).Sum(c => c.Def.Wants) + Level.Rushes.Where(r => r.Wins && r.BeginsAt <= at && at < r.EndsAt).Sum(r => r.Extra));
            return most;
        }
    }

    /// <summary>What there is to win, when, and how far the works are from it.</summary>
    public string Aim()
    {
        if (Level.Order is not { } order) return $"A whole day in which {(Level.Goal == _customers.Count ? $"all {Level.Goal}" : $"any {Level.Goal}")} customers get 95 % of what they want.";
        if (Done) return Level.Won;
        string when = DaysToOrder switch { 0 => "Today", 1 => "Tomorrow", var days => $"In {days} days" };
        return $"{order.Aim} {when}: {OrderWants} units, and you make {Makes}.";
    }

    /// <summary>What the evening page says of the great order: when it is first heard of, on the evening before, and when it has been missed.</summary>
    private string OrderNews()
    {
        if (Level.Order is not { } order || Phase != SteamPhase.Night) return "";
        var ones = Level.Rushes.Where(r => r.Wins).ToList();
        string sum = $"From {ones.MinBy(r => r.BeginsAt)!.From} to {ones.MaxBy(r => r.EndsAt)!.To} all together will want up to {OrderWants} units of power, and the works make about {Makes}.";
        // Also for whoever has won and goes on: it comes round again, and is worth as much.
        if (DayOfRushes(Day + 1) == OrderOn) return $"{(Day < OrderOn ? ones.Select(r => r.Eve).FirstOrDefault(e => e != null) ?? order.Aim : order.Again)} {sum}";
        if (Done) return "";
        if (Day == order.Heralded) return $"{order.Herald} {sum}";
        return DayOfRushes(Day) == OrderOn ? $"They were not content today, but they will ask once more, in {DaysToOrder} days. {sum}" : "";
    }
}
