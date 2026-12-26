using Sim;

namespace Steam;

/// <summary>What money came from or went to, for the page of the day.</summary>
public enum Entry { Sold, Coal, Wages, Built, Refunds, Drawings, Town, Rent, Threads }

/// <summary>
/// The money of a level, in hundredths of a crown and never in fractions of them. Coal and wages may take it below zero, as far as its limit; nothing is bought on credit but the last pieces of a machine that stands already.
/// </summary>
public sealed class Purse : IBuildFunds
{
    private readonly long[] _today = new long[Enum.GetValues<Entry>().Length];

    public long Cents { get; internal set; }
    public long Limit { get; internal init; }
    /// <summary>What the town has paid for the firm and wants back out of what is earned.</summary>
    public long Owed { get; internal set; }

    public double Crowns => Cents / 100.0;
    /// <summary>What can still be spent, in whole crowns.</summary>
    public long Free => Math.Max(0, Cents / 100);
    /// <summary>What has come in for this today, or gone out (then below zero).</summary>
    public long Today(Entry what) => _today[(int)what];

    internal void Book(Entry what, long cents)
    {
        Cents += cents;
        _today[(int)what] += cents;
        if (what != Entry.Sold || cents <= 0 || Owed == 0) return;
        long back = Math.Min(Owed, cents / 3);
        Owed -= back;
        Cents -= back;
        _today[(int)Entry.Town] -= back;
    }

    internal void NewDay() => Array.Clear(_today);

    /// <summary>So many cents below zero may be spent just now (<see cref="SteamGame.OnCredit"/>).</summary>
    internal long Credit { get; set; }

    long IBuildFunds.Has(int player, string good) => good == SteamDefs.Crowns ? Math.Max(Free, (Cents + Credit) / 100) : 0;
    void IBuildFunds.Take(int player, string good, int count) => Book(Entry.Built, -100L * count);
    int IBuildFunds.Give(int player, string good, int count)
    {
        if (good != SteamDefs.Crowns) return 0;
        Book(Entry.Refunds, 100L * count);
        return count;
    }

    internal void Write(BinaryWriter w)
    {
        w.Write(Cents);
        w.Write(Owed);
        foreach (long c in _today) w.Write(c);
    }

    /// <param name="entries">So many kinds of entry there were when it was written; new ones only ever come at the end.</param>
    internal static (long Cents, long Owed, long[] Today) Read(BinaryReader r, int entries) =>
        (r.ReadInt64(), r.ReadInt64(), Enumerable.Range(0, entries).Select(_ => r.ReadInt64()).ToArray());

    internal void Restore((long Cents, long Owed, long[] Today) from)
    {
        (Cents, Owed) = (from.Cents, from.Owed);
        from.Today.CopyTo(_today, 0);
    }
}
