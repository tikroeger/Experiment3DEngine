using Sim;

namespace Steam;

/// <summary>How a customer has been served, for the colour of their sign.</summary>
public enum Service { NotSigned, Closed, Well, Short, Badly, CutOff, Away, Ties, Bare }

/// <summary>Somebody who has signed or may sign: what they got today, what they owe for it, and what they think.</summary>
public sealed class Customer(CustomerDef def, OfferDef offer)
{
    /// <summary>From here on, in thousandths of what they want, all is well; below the other nothing is paid.</summary>
    public const int Enough = 950, Half = 500;
    /// <summary>Seconds of bad service before they complain, and how many complaints in a day are too many.</summary>
    public const int Patience = 20, TooMany = 3;
    /// <summary>Seconds after they have signed in which they do not complain yet: an engine has to be brought up to speed first.</summary>
    public const int Grace = 60;

    public CustomerDef Def => def;
    public OfferDef Offer => offer;
    public string Name => def.Name;

    public bool Signed { get; internal set; }
    /// <summary>The player has shut them off. They pay nothing and grumble, but take nothing either.</summary>
    public bool CutOff { get; internal set; }
    /// <summary>They have had enough for today.</summary>
    public bool Away { get; internal set; }
    public int Complaints { get; internal set; }
    /// <summary>0 to 100.</summary>
    public int Mood { get; internal set; } = 50;
    /// <summary>Seconds they were served well, ever.</summary>
    public int Served { get; internal set; }
    /// <summary>Units wanted and got today.</summary>
    public long WantedToday { get; internal set; }
    public long GotToday { get; internal set; }
    public long CentsToday { get; internal set; }
    public bool Open { get; internal set; }
    /// <summary>What they got in the last second of what they wanted, 0 to 1000.</summary>
    public int Share { get; internal set; } = 1000;

    internal long Wanted, Got, Unpaid;
    internal int BadFor, MoodFor;
    /// <summary>
    /// Seconds, up to <see cref="Steady"/>, for which the shaft has now had its full speed. Then the threads run, and from there on it counts the seconds, up to
    /// <see cref="Holds"/> more, which they still hold when the shaft sags. Never <see cref="Steady"/> itself: that is in saves from before they held for a while.
    /// </summary>
    public int Steadily { get; internal set; }
    public const int Steady = 3, Holds = 20;
    /// <summary>How often threads broke today.</summary>
    public int Broken { get; internal set; }
    /// <summary>Do threads run just now that can break?</summary>
    public bool Spins => def.Thread > 0 && Steadily >= Steady;
    /// <summary>Seconds that running threads still hold on a shaft that is too slow.</summary>
    public int HoldsFor => Spins ? Steadily - Steady : 0;
    /// <summary>The turns under which they strain.</summary>
    public int Breaks => def.Breaks > 0 ? def.Breaks : def.From;
    /// <summary>Seconds for which the floor still stands because broken threads are tied again. It wants its power all the same: the day and a promise go on without it.</summary>
    public int Ties { get; internal set; }
    /// <summary>Takes nothing from the shaft at the moment, although it is open.</summary>
    public bool Idles => CutOff || Ties > 0 || Bare;
    /// <summary>They stand because they have nothing to work on: the floor before them has been cut off for too long. It wants its power all the same, as with broken threads.</summary>
    public bool Bare { get; internal set; }
    /// <summary>Seconds for which they have something to work on without the floor before them.</summary>
    public int Left { get; internal set; } = def.StockSeconds;
    /// <summary>So much has to lie there before they begin again.</summary>
    internal const int Begins = 5;
    /// <summary>In a save the time for tying stands where the seconds of the running threads stand, which there are none of then.</summary>
    private const int Tying = 1000;
    /// <summary>Seconds of grace that are left.</summary>
    internal int Waits;
    internal Entity? Thing;
    internal NetworkNode? Node;

    /// <summary>They signed today after they had opened: the day does not count for the goal, which wants a whole one.</summary>
    public bool Late { get; internal set; }

    /// <summary>Has the day so far been a good one for them, and a whole one?</summary>
    public bool GoodDay => Signed && !Late && !Away && WantedToday > 0 && GotToday * 1000 >= WantedToday * Enough;

    public Service Service => !Signed ? Service.NotSigned : Away ? Service.Away : CutOff ? Service.CutOff : !Open ? Service.Closed : Ties > 0 ? Service.Ties : Bare ? Service.Bare : Share >= Enough ? Service.Well : Share >= Half ? Service.Short : Service.Badly;

    /// <summary>What a second of service at its best brings, in cents.</summary>
    public double CentsASecond => def.Wants * 10 * def.Price * 100 / def.Per;

    /// <summary>The same for an hour of their day.</summary>
    public double CrownsAnHour => CentsASecond * 3600 / SteamGame.ClockRate / 100;

    internal void NewDay()
    {
        Left = def.StockSeconds;
        Away = Open = Late = CutOff = Bare = false; // every morning they all begin joined to the shaft
        Complaints = BadFor = Steadily = Broken = Ties = 0;
        WantedToday = GotToday = CentsToday = 0;
        Share = 1000;
    }

    internal void Write(BinaryWriter w)
    {
        w.Write((byte)((Signed ? 1 : 0) | (CutOff ? 2 : 0) | (Away ? 4 : 0) | (Open ? 8 : 0) | (Late ? 16 : 0) | (Bare ? 32 : 0)));
        foreach (int n in new[] { Complaints, Mood, Served, Share, BadFor, MoodFor, Waits, Ties > 0 ? Tying + Ties : Steadily, Broken, Left }) w.Write(n);
        foreach (long n in new[] { WantedToday, GotToday, CentsToday, Wanted, Got, Unpaid }) w.Write(n);
    }

    internal static (int Flags, int[] Ints, long[] Longs) Read(BinaryReader r, int version)
    {
        var read = (Flags: (int)r.ReadByte(), Ints: Enumerable.Range(0, 10).Select(i => i < 7 || version >= (i == 9 ? 8 : 6) ? r.ReadInt32() : i == 9 ? int.MaxValue : 0).ToArray(), Longs: Enumerable.Range(0, 6).Select(_ => r.ReadInt64()).ToArray());
        if (read.Flags > (version >= 8 ? 63 : 31) || read.Ints.Any(n => n < 0) || read.Longs.Any(n => n < 0) || read.Ints[1] > 100 || read.Ints[3] > 1000) throw new InvalidDataException("The save is damaged: a customer");
        return read;
    }

    internal void Restore((int Flags, int[] Ints, long[] Longs) from)
    {
        (Late, Signed, CutOff, Away, Open) = ((from.Flags & 16) != 0, (from.Flags & 1) != 0, (from.Flags & 2) != 0, (from.Flags & 4) != 0, (from.Flags & 8) != 0);
        (Complaints, Mood, Served, Share, BadFor, MoodFor, Waits, Steadily, Broken) = (from.Ints[0], from.Ints[1], from.Ints[2], from.Ints[3], from.Ints[4], from.Ints[5], from.Ints[6], from.Ints[7] > Tying ? 0 : from.Ints[7] == Steady ? Steady + Holds : from.Ints[7], from.Ints[8]);
        Ties = Math.Max(0, from.Ints[7] - Tying);
        (Bare, Left) = ((from.Flags & 32) != 0, Math.Min(from.Ints[9], def.StockSeconds)); // before version 8 nobody lived on anybody
        (WantedToday, GotToday, CentsToday, Wanted, Got, Unpaid) = (from.Longs[0], from.Longs[1], from.Longs[2], from.Longs[3], from.Longs[4], from.Longs[5]);
    }
}
