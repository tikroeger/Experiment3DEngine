using Sim;

namespace Steam;

/// <summary>Once in a while a customer wants more than usual for an hour, and asks beforehand, mostly in the morning. One may say no.</summary>
/// <param name="Day">On which day; after the last one they come again in the same order.</param>
/// <param name="Asks">When they ask, as "14:00". Whoever has not answered when it begins has said no.</param>
/// <param name="Extra">Units in each step beyond what they want anyway.</param>
/// <param name="Pays">So many times the usual price, for everything that arrives in that time.</param>
/// <param name="Why">What they say, with their name before it.</param>
/// <param name="Eve">Of a large one: said on the evening before. Such a wish is not lost to whoever signs its customer too late: it then comes on the next day.</param>
public sealed record RushDef(int Day, string Customer, string Asks, string From, string To, int Extra, double Pays, string Why, string? Eve = null, bool Wins = false)
{
    public long AsksAt { get; } = SteamLevel.TimeOf(Asks);
    public long BeginsAt { get; } = SteamLevel.TimeOf(From);
    public long EndsAt { get; } = SteamLevel.TimeOf(To);
}

public enum RushState : byte { None, Asked, Agreed, Refused, On }

/// <summary>A wish of today: what was answered, and how it went. Over is <see cref="RushState.None"/>.</summary>
public sealed class Wish(RushDef def)
{
    public RushDef Def => def;
    public RushState State { get; internal set; } = RushState.Asked;
    internal long Wanted, Got, Cents;
    /// <summary>When it was asked, as time of day: later than planned if they had not signed yet.</summary>
    public long Since { get; internal set; } = def.AsksAt;
    /// <summary>Seconds in which they got less than they were promised, those of them in which they were cut off, those with a low needle, those with a bearing so dry that it brakes the shaft, and the slowest shaft in that time. Not in a save: it is only for the words at the end.</summary>
    internal int Short, Off, Weak, Dragged, Slowest = int.MaxValue;
    /// <summary>What the glass showed when it began, in thousandths; whether the water sank to the red line since then, the seconds after that in which the needle was low and they got too little, and those in which they had nothing to work on. Not in a save either.</summary>
    internal int Glass = 1000, Parched, Bare;
    internal bool Warned, Dry;
    /// <summary>Still to be answered, to come or going on.</summary>
    public bool Stands => State is RushState.Asked or RushState.Agreed or RushState.On;
}

public sealed partial class SteamGame
{
    /// <summary>What a rush that went well adds to their mood, and one that was promised and missed takes from it.</summary>
    private const int Pleased = 8, LetDown = 15;
    private readonly List<Wish> _wishes = [];

    /// <summary>All that was asked for today, also what is over or was refused.</summary>
    public IReadOnlyList<Wish> Wishes => _wishes;
    /// <summary>What this customer asks for, has been promised or gets just now.</summary>
    public Wish? WishOf(Customer c) => _wishes.FirstOrDefault(w => w.Stands && w.Def.Customer == c.Name);
    /// <summary>The first that waits for an answer.</summary>
    public Wish? Asked => _wishes.FirstOrDefault(w => w.State == RushState.Asked);
    /// <summary>Does a promise run, or begin within the hour? Then the needle may stand higher than otherwise, and has to.</summary>
    private bool RushIsNear => _wishes.Any(w => w.State == RushState.On || w.State == RushState.Agreed && Clock.TimeOfDay > w.Def.BeginsAt - 3600);
    /// <summary>A promise, and more than one fire for it: whoever goes away with the oil can comes back to fires that are out. A single fire burns that long, and a bearing that is left alone would smoke.</summary>
    private bool NobodyCanLeave => RushIsNear && Fires > 1;
    private bool Rushes => _wishes.Any(w => w.State == RushState.On);

    /// <summary>Units a customer wants in a step just now.</summary>
    public int WantsNow(Customer c) => c.Def.Wants + (WishOf(c) is { State: RushState.On } wish ? wish.Def.Extra : 0);

    private string WhyShort(Wish wish) => wish.Short == 0 ? "too little arrived" : wish.Off * 2 > wish.Short ? "you had cut them off" : wish.Bare * 2 > wish.Short ? $"they had no more {Customer(wish.Def.Customer).Def.Stuff}, for the {LivesOn(Customer(wish.Def.Customer))?.Def.Title.ToLowerInvariant()} stood" : wish.Parched * 2 > wish.Short ? RanDry(wish) : BrokeSince(Customer(wish.Def.Customer), wish.Def.From) ? "the shaft sagged, and their threads broke" : wish.Weak * 2 > wish.Short ? "the needle was too low" : wish.Dragged * 2 > wish.Short ? $"the needle was good, but a dry bearing braked the shaft down to {wish.Slowest} turns" : $"the needle was good, but the shaft sagged to {wish.Slowest} turns, for more was wanted than the works make";

    /// <summary>A boiler that is nearly empty has to be fired low, and then the needle falls: the cause lies hours before. With the old engine beside a new one the pump cannot keep up.</summary>
    private string RanDry(Wish wish) => "the water ran short, and the fires could not be kept high" + (wish.Glass < 450 ? $". The glass stood at only {wish.Glass / 10} % when it began" + (Modern.Any(Runs) && Of(SteamDefs.SmallEngine).Any(m => !m.Broken) ? ": let the old engine rest until then, for it drinks the most" : "") : "");

    /// <summary>What the glasses of all boilers show.</summary>
    private IEnumerable<int> Glasses => new[] { "glass", "glass_2" }.Select(g => Sim.Networks.FindGauge(g)).OfType<NetworkGauge>().Select(g => g.Value);

    /// <summary>Yes or no to a customer who waits for it.</summary>
    public Reason Answer(Customer c, bool yes)
    {
        if (WishOf(c) is not { State: RushState.Asked } wish) return NotNow;
        wish.State = yes ? RushState.Agreed : RushState.Refused;
        Say(yes ? $"Agreed. Be ready at {wish.Def.From}: pressure up, coal on, water in." : $"{c.Def.Title}: another time, then.", c.Def.Cell);
        return Reason.None;
    }

    /// <summary>A large wish that found its customer not signed in time. It is written on the coal box, which every level has, and so is in the save.</summary>
    private RushDef? PutOff
    {
        get => Find("coal")?.Get("PutOff") is { } kept && int.TryParse(kept.AsText, out int at) && at >= 0 && at < Level.Rushes.Length ? Level.Rushes[at] : null;
        set => Find("coal")?.Set("PutOff", value == null ? "-1" : $"{Array.IndexOf(Level.Rushes, value)}");
    }

    /// <summary>The day of the great order, as long as it is still to be kept: what was put off waits until it is over, or it would take the place of the very order the level is won with.</summary>
    private bool IsGreat(int day) => !Done && Level.Order != null && DayOfRushes(day) == OrderOn;

    /// <summary>On the evening before a large wish, also one that was put off: what is coming, so that one can buy for it or sign them in time; "" on others.</summary>
    public string Tidings() => string.Join(" ", new[] { TidingsOfAWish(), OrderNews() }.Where(t => t != ""));

    private string TidingsOfAWish()
    {
        if ((IsGreat(Day + 1) ? null : PutOff ?? Level.Rushes.FirstOrDefault(r => r.Eve != null && !r.Wins && r.Day == DayOfRushes(Day + 1))) is not { } rush) return "";
        var c = Customer(rush.Customer);
        if (PutOff == rush && !c.Signed && DayOfRushes(Day) != rush.Day) return ""; // said once; it still waits for them
        return $"{rush.Eve}{(PutOff == rush ? " It had to wait, for nobody was there to turn it." : "")} From {rush.From} to {rush.To} the {c.Def.Title.ToLowerInvariant()} will want {c.Def.Wants + rush.Extra} units of power, for {rush.Pays:0.#} times the pay."
            + (c.Signed ? "" : " They have not signed yet: who signs them in the morning gets the offer.");
    }

    /// <summary>Every second. What a day brings is said in its first hour, so that there is time to get ready for it, or to say no.</summary>
    private void HurryAlong()
    {
        long now = Clock.TimeOfDay;
        int today = DayOfRushes(Day);
        foreach (var asks in Level.Rushes)
        {
            bool late = now > asks.BeginsAt - (asks.Eve != null ? 2 * 3600 : 2700); // nobody can get ready for it any more
            if (late && asks is { Eve: not null, Wins: false } && asks.Day == today && now < asks.BeginsAt && _wishes.All(w => w.Def != asks)) PutOff = asks;
            if (asks.Day != today && (PutOff != asks || IsGreat(Day)) || now < asks.AsksAt || late || _wishes.Any(w => w.Def == asks || w.Def.Customer == asks.Customer && (w.Stands || w.Def.Eve != null && !w.Def.Wins)) || Customer(asks.Customer) is not { Signed: true, Away: false } who) continue;
            _wishes.Add(new(asks) { Since = now });
            if (PutOff == asks) PutOff = null;
            Say($"{who.Def.Title}: {asks.Why}", who.Def.Cell, calls: true);
            break; // one after the other
        }
        foreach (var wish in _wishes)
        {
            var c = Customer(wish.Def.Customer);
            if (now >= wish.Def.EndsAt)
            {
                if (wish.State == RushState.On)
                {
                    bool well = wish.Wanted > 0 && wish.Got * 1000 >= wish.Wanted * 900;
                    c.Mood = Math.Clamp(c.Mood + (well ? Pleased : -LetDown), 0, 100);
                    // The higher price is for the whole of it: whoever says yes to everything is to think about it first.
                    long came = c.CentsToday - wish.Cents, back = well ? 0 : (long)Math.Round(came * (1 - 1 / wish.Def.Pays));
                    if (back > 0)
                    {
                        c.CentsToday -= back;
                        Purse.Book(Entry.Sold, -back);
                    }
                    if (well) RushDone?.Invoke(c, came);
                    Record(well ? $"{c.Def.Title}: well done! That rush brought {came / 100.0:0.0} crowns."
                        : $"{c.Def.Title}: you had promised. Only {wish.Got * 100 / Math.Max(1, wish.Wanted)} % of it came: {WhyShort(wish)}. So they pay the usual price{(back > 0 ? $" and want {back / 100.0:0.0} crowns back" : "")}.", c.Def.Cell, !well);
                }
                bool kept = OrderIsKept;
                wish.State = RushState.None;
                if (!kept && !Done && OrderIsKept) _keptAt = Sim.Tick;
                if (!kept && !Done && OrderIsKept) Record("That was the great order. The level is won!", c.Def.Cell, false, great: true);
            }
            else if (now >= wish.Def.BeginsAt && wish.State == RushState.Asked)
            {
                wish.State = RushState.Refused;
                Record($"{c.Def.Title}: nobody answered them, so they went elsewhere with it.", c.Def.Cell);
            }
            // Whoever has walked off in the meantime wants nothing any more, and does not hold it against anybody.
            else if (c.Away && wish.State == RushState.Agreed) wish.State = RushState.Refused;
            else if (now >= wish.Def.BeginsAt && wish.State == RushState.Agreed)
            {
                (wish.State, wish.Wanted, wish.Got, wish.Cents) = (RushState.On, 0, 0, c.CentsToday);
                wish.Glass = Glasses.DefaultIfEmpty(1000).Min();
                Say($"{c.Def.Title}: the rush begins, until {wish.Def.To}.", c.Def.Cell);
            }
            else if (wish.State == RushState.On && !wish.Warned && Pressure < GoodNeedle && ShaftTurns < WellUp(c) && Sim.Tick % 60 == 0 && PromiseInDanger() == null) // that card says it already, and asks; once a second, for it looks far ahead
            {
                // Not as long as the shaft is well up, for the needle only tells what is still to come. Once, and once for all that run: it rings, and ends the fast time.
                var run = _wishes.Where(w => w.State == RushState.On && !w.Warned).ToList();
                foreach (var w in run) w.Warned = true;
                string whom = Words(run.Select(w => "the " + Customer(w.Def.Customer).Def.Title.ToLowerInvariant())).Replace(" or ", " and ");
                Say($"The needle is down to {Pressure / 100.0:0.0} bar, and you have promised {whom} more until {run.MaxBy(w => w.Def.EndsAt)!.Def.To}!", c.Def.Cell, bad: true);
            }
        }
    }
}
