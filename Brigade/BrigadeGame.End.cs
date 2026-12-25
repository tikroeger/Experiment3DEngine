using Sim;

namespace Brigade;

/// <summary>What a call was worth.</summary>
/// <param name="Points">Of <paramref name="Best"/>.</param>
/// <param name="Standing">How much of the house can still be lived in, in percent: the share of its rooms that have not burnt out.</param>
public sealed record CallResult(string Title, string Why, int Saved, int People, int CrewLost, int Standing, int Soaked, int Points, int Best, int Seconds);

public sealed partial class BrigadeGame
{
    /// <summary>With less than this standing the house is given up.</summary>
    public const int LostBelow = 40;
    private const int QuietSteps = 50;

    /// <summary>A room in which it is hotter than this on the average has burnt out.</summary>
    private const int BurntOutC = 330;

    /// <summary>Rooms in which nothing is left.</summary>
    private readonly SortedSet<string> _burntOut = new(StringComparer.Ordinal);
    private List<Zone> _rooms = new();
    private int _quiet;

    /// <summary>Null while the call goes on.</summary>
    public CallResult? Result { get; private set; }
    public bool Over => Result != null;

    /// <summary>How much of the house is left, in percent of its rooms.</summary>
    public int Standing { get; private set; } = 100;

    public IReadOnlyCollection<string> BurntOut => _burntOut;

    private void SetUpEnd() => _rooms = World.Zones.All.Where(z => z.HasTag("room")).ToList();

    private void CountStanding()
    {
        foreach (var room in _rooms)
        {
            if (_burntOut.Contains(room.Name)) continue;
            long hot = 0;
            int cells = 0;
            foreach (var cell in room.Cells())
            {
                if (cell.Y != room.Bounds.Min.Y + 1) continue;
                hot += World.GetTemperatureUnits(cell);
                cells++;
            }
            if (cells > 0 && hot / cells >= BurntOutC * World.TemperatureScale) _burntOut.Add(room.Name);
        }
        Standing = ((_rooms.Count - _burntOut.Count) * 100 + _rooms.Count / 2) / _rooms.Count;
    }

    private void CheckEnd()
    {
        if (WorldSteps % 10 != 0) return;
        CountStanding();
        _quiet = Sim.Fire.BurningCount == 0 ? _quiet + 10 : 0;
        if (Crew.All(c => !c.OnFeet)) Finish("Nobody of the crew is left standing.");
        else if (Standing < LostBelow) Finish("The house is lost.");
        else if (_quiet >= QuietSteps && Options.Fire) Finish("The fire is out.");
    }

    /// <summary>Is everybody of the crew in the street, or beyond being ordered? Then the call can be ended.</summary>
    public bool CanEnd => !Over && Crew.All(c => c.State == PersonState.Dead || c.State != PersonState.Carried && Outside(c.Cell));

    /// <summary>Those of the house of whom the crew knows, by its own eyes or from the neighbours, and does not know that they are out, or dead.</summary>
    public IEnumerable<Person> StillInside => Residents.Where(r => (r.Found || r.Reported) && r.State != PersonState.Safe && (r.State != PersonState.Dead || !r.Found));

    /// <summary>Rooms nobody has looked through and in which somebody could still be alive.</summary>
    public int RoomsToSearch => _rooms.Count(z => !_searched.Contains(z.Name) && !_burntOut.Contains(z.Name));

    /// <summary>
    /// Has everybody been accounted for of whom the crew has heard: found, or not there though every room of the flat was searched? It goes by what
    /// can be known. Of somebody whom nobody has mentioned it says nothing: for that there is <see cref="RoomsToSearch"/>.
    /// </summary>
    public bool NobodyMissing => !StillInside.Any() && Setup.Words.All(w => w.Count <= Residents.Count(r => r.Flat == w.Flat && (r.Found || r.Reported))
        || _rooms.All(z => !z.Name.StartsWith(w.Flat + "_", StringComparison.Ordinal) || _searched.Contains(z.Name)));

    /// <summary>"Is everybody out?" The player says yes. Whoever is still in there is given up.</summary>
    public bool EndCall()
    {
        if (!CanEnd) return false;
        if (Dictated(new(null, WishKind.EndCall))) return true;
        CountStanding();
        Finish(Residents.All(r => r.Out) ? "Everybody is accounted for." : "The crew has left. Not everybody was out.");
        return true;
    }

    private void Finish(string why)
    {
        bool safeInside = Sim.Fire.BurningCount == 0; // then those who are left in there are fetched in peace
        int saved = Residents.Count(r => r.State == PersonState.Safe || safeInside && r.State != PersonState.Dead);
        int count = Residents.Count(), lost = Crew.Count(c => c.State == PersonState.Dead || c.State != PersonState.Dead && !safeInside && !Outside(c.Cell) && !c.OnFeet);
        int points = Residents.Where(r => r.State == PersonState.Safe || safeInside && r.State != PersonState.Dead).Sum(Worth) + Standing * 2 - lost * 150 - Math.Min(60, Soaked / 3);
        int best = Residents.Sum(Worth) + 200;
        string title = lost > 0 ? (saved == count ? $"Everybody but {Number(lost)} of us" : "A black night")
            : saved == count ? (Standing >= 80 ? "A night to be proud of" : "Everybody out")
            : saved * 2 >= count ? "Not everybody" : "Too late";
        Result = new(title, why, saved, count, lost, Standing, Soaked, Math.Max(0, points), best, (int)Seconds);

        static string Number(int n) => n switch { 1 => "one", 2 => "two", 3 => "three", _ => "four" };
        static int Worth(Person p) => p.Kind == PersonKind.Child ? 150 : 100;
    }
}
