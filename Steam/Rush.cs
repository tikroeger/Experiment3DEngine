using Sim;

namespace Steam;

/// <summary>Once in a while a customer wants more than usual for an hour, and asks beforehand. One may say no.</summary>
/// <param name="Day">On which day; after the last one they come again in the same order.</param>
/// <param name="Asks">When they ask, as "14:00". Whoever has not answered when it begins has said no.</param>
/// <param name="Extra">Units in each step beyond what they want anyway.</param>
/// <param name="Pays">So many times the usual price, for everything that arrives in that time.</param>
/// <param name="Why">What they say, with their name before it.</param>
public sealed record RushDef(int Day, string Customer, string Asks, string From, string To, int Extra, double Pays, string Why)
{
    public long AsksAt { get; } = SteamLevel.TimeOf(Asks);
    public long BeginsAt { get; } = SteamLevel.TimeOf(From);
    public long EndsAt { get; } = SteamLevel.TimeOf(To);
}

public enum RushState : byte { None, Asked, Agreed, Refused, On }

public sealed partial class SteamGame
{
    /// <summary>What a rush that went well adds to their mood, and one that was promised and missed takes from it.</summary>
    private const int Pleased = 8, LetDown = 15;
    private RushState _rush;
    private int _rushOf = -1;
    private long _rushWanted, _rushGot, _rushCents;

    /// <summary>The rush that is asked for, agreed or going on; there is never more than one at a time.</summary>
    public RushDef? Rush => _rushOf < 0 ? null : Level.Rushes[_rushOf];
    public RushState RushIs => _rush;
    /// <summary>Units a customer wants in a step just now.</summary>
    public int WantsNow(Customer c) => c.Def.Wants + (_rush == RushState.On && Rush!.Customer == c.Name ? Rush.Extra : 0);

    public Reason AnswerRush(bool yes)
    {
        if (_rush != RushState.Asked || Rush is not { } rush) return NotNow;
        _rush = yes ? RushState.Agreed : RushState.Refused;
        Say(yes ? $"Agreed. Be ready at {rush.From}: pressure up, coal on, water in." : $"{Customer(rush.Customer).Def.Title}: another time, then.", Customer(rush.Customer).Def.Cell);
        return Reason.None;
    }

    private void ForgetRush() => (_rush, _rushOf) = (RushState.None, -1);

    /// <summary>Every second.</summary>
    private void HurryAlong()
    {
        long now = Clock.TimeOfDay;
        if (Rush is not { } rush)
        {
            int today = Level.Rushes.Length == 0 ? 0 : (Day - 1) % Level.Rushes.Max(r => r.Day) + 1;
            _rushOf = Array.FindIndex(Level.Rushes, r => r.Day == today && now >= r.AsksAt && now < r.BeginsAt && Customer(r.Customer) is { Signed: true, Away: false });
            if (Rush is not { } asked) return;
            _rush = RushState.Asked;
            var who = Customer(asked.Customer).Def;
            Say($"{who.Title}: {asked.Why}", who.Cell, calls: true);
            return;
        }
        var c = Customer(rush.Customer);
        if (now >= rush.EndsAt)
        {
            if (_rush == RushState.On)
            {
                bool well = _rushWanted > 0 && _rushGot * 1000 >= _rushWanted * 900;
                c.Mood = Math.Clamp(c.Mood + (well ? Pleased : -LetDown), 0, 100);
                Record(well ? $"{c.Def.Title}: well done! That rush brought {(c.CentsToday - _rushCents) / 100.0:0.0} crowns." : $"{c.Def.Title}: you had promised. Only {_rushGot * 100 / Math.Max(1, _rushWanted)} % of it came.", c.Def.Cell, !well);
            }
            ForgetRush();
        }
        // Whoever has walked off in the meantime wants nothing any more, and does not hold it against anybody.
        else if (now >= rush.BeginsAt && _rush == RushState.Asked || c.Away && _rush == RushState.Agreed) _rush = RushState.Refused;
        else if (now >= rush.BeginsAt && _rush == RushState.Agreed)
        {
            (_rush, _rushWanted, _rushGot, _rushCents) = (RushState.On, 0, 0, c.CentsToday);
            Say($"{c.Def.Title}: the rush begins, until {rush.To}.", c.Def.Cell);
        }
    }
}
