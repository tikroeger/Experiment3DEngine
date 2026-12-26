using Sim;

namespace Steam;

/// <summary>What a level is won with: the great order of one day. It is known from the first morning, and comes again every second day until it has been kept.</summary>
/// <param name="Keep">So many of the wishes that are marked <see cref="RushDef.Wins"/> have to be kept, all on one day.</param>
/// <param name="Aim">In a sentence, for the card and the page: "Keep both orders from Paris."</param>
/// <param name="Heralded">On the evening of this day the page speaks of it for the first time, with <paramref name="Herald"/>; 0: only on the evening before.</param>
/// <param name="Room">Where a further boiler would fit that the shop does not sell as a whole, said when steam is what is missing; and RoomAt, the cell of its fire: once something stands there it is not said any more.</param>
/// <param name="Who">Who orders: "Paris".</param>
/// <param name="Again">What is said on the evening before it comes a second time, and every time after that.</param>
public sealed record OrderDef(int Keep, string Aim, int Heralded = 0, string Herald = "", string Again = "", string Who = "They", string Room = "", string RoomAt = "");

public sealed partial class SteamGame
{
    /// <summary>There has been a day on which as many were served well as the level asks for. In a level without a great order that is what wins it.</summary>
    public bool Praised { get; private set; }

    /// <summary>When the great order was kept. Only for what is said: not in a save.</summary>
    private long _keptAt = long.MinValue / 2;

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
        if (OrderIsKept) return "The great order is kept. The level is won!";
        var ones = Level.Rushes.Where(r => r.Wins).ToList();
        string when = DaysToOrder switch { 0 => "Today", 1 => "Tomorrow", var days => $"In {days} days" };
        return $"{order.Aim} {when}, {ones.MinBy(r => r.BeginsAt)!.From} to {ones.MaxBy(r => r.EndsAt)!.To}: {OrderWants} units, and you make {CouldMake}.";
    }

    /// <summary>Each part of the great order, and what became of it: whoever has all four content reads here what was missing all the same.</summary>
    private string HowTheOrderWent()
    {
        string Part(RushDef r)
        {
            string name = "the " + Customer(r.Customer).Def.Title.ToLowerInvariant();
            if (!Customer(r.Customer).Signed) return $"{name} has not signed yet";
            return _wishes.FirstOrDefault(w => w.Def == r) is not { Wanted: > 0 } w ? $"{name} was told no" : $"{name} got {w.Got * 100 / w.Wanted} %{(IsKept(w) ? "" : ", and 90 are promised")}";
        }
        return string.Join("; ", Level.Rushes.Where(r => r.Wins).Select(Part));
    }

    /// <summary>More engines than steam, or the other way round: what is short, in words, for whoever buys piece by piece.</summary>
    private string WhatIsShort()
    {
        int drink = Modern.Where(Runs).Sum(Drinks) + Of(SteamDefs.SmallEngine).Count(m => !m.Broken) * SteamDefs.OldDrinks, boils = FireBoils * Fires;
        if (Level.SecondIsUp) return ""; // a narrow house: what fits stands in the shop, or InTheWay names it
        if (drink > boils) return $" The engines could do more, but {(Fires == 1 ? "one fire boils" : $"{Fires switch { 2 => "two", 3 => "three", _ => $"{Fires}" }} fires boil")} too little for them." + RoomForMore();
        return boils > drink ? " The fires could give more, but the engines cannot use it." : "";
    }

    /// <summary>The place for one more boiler, with the price of all that belongs to it. Not a finished parcel in the shop: whoever puts it there has found it.</summary>
    public string RoomForMore()
    {
        if (Level.Order is not { Room.Length: > 0 } order || Shop.Any(GivesPower) || Modern.Where(Runs).Sum(Drinks) + SteamDefs.OldDrinks <= FireBoils * Fires || !Modern.Any(Runs) 
            || Sim.Building.Check("firebox", SteamLevel.CellOf(order.RoomAt)) is { Ok: false } no && no.First != BuildReason.AgentInTheWay) return "";
        return $" {order.Room.Replace("{price}", $"{new[] { "firebox", "boiler", "safety_valve", "ash_pan" }.Sum(t => Things[t].Cost)}")}";
    }

    /// <summary>What the evening page says of the great order: when it is first heard of, on the evening before, and when it has been missed.</summary>
    private string OrderNews()
    {
        if (Level.Order is not { } order || Phase != SteamPhase.Night) return "";
        var ones = Level.Rushes.Where(r => r.Wins).ToList();
        string sum = $"From {ones.MinBy(r => r.BeginsAt)!.From} to {ones.MaxBy(r => r.EndsAt)!.To} all together will want up to {OrderWants} units of power, and the works make about {CouldMake}.";
        // Also for whoever has won and goes on: it comes round again, and is worth as much.
        var strangers = ones.Select(r => Customer(r.Customer)).Where(c => !c.Signed).Select(c => "the " + c.Def.Title.ToLowerInvariant()).Distinct().ToList();
        if (strangers.Count > 0 && !Done && DaysToOrder <= 2) sum += $" {Capital(Words(strangers).Replace(" or ", " and "))} {(strangers.Count == 1 ? "has" : "have")} not signed yet, and without them it cannot be kept.";
        if (DayOfRushes(Day + 1) == OrderOn) return $"{(Day < OrderOn ? ones.Select(r => r.Eve).FirstOrDefault(e => e != null) ?? order.Aim : order.Again)} {sum}";
        if (Done) return "";
        if (Day == order.Heralded) return $"{order.Herald} {sum}";
        return DayOfRushes(Day) == OrderOn ? $"{order.Who} went short: {HowTheOrderWent()}. {order.Who} will ask once more, in {DaysToOrder} days. {sum}" : "";
    }
}
