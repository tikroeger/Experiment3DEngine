using Sim;

namespace Brigade;

/// <summary>What a call was worth.</summary>
/// <param name="Points">Of <paramref name="Best"/>.</param>
/// <param name="Standing">How much of what can burn in the house is still there, in percent.</param>
public sealed record CallResult(string Title, string Why, int Saved, int People, int CrewLost, int Standing, int Soaked, int Points, int Best, int Seconds);

public sealed partial class BrigadeGame
{
    /// <summary>With less than this standing the house is given up.</summary>
    public const int LostBelow = 60;
    private const int QuietSteps = 50;

    private readonly List<(Int3 Cell, int Part)> _timber = new();
    private int _quiet;

    /// <summary>Null while the call goes on.</summary>
    public CallResult? Result { get; private set; }
    public bool Over => Result != null;

    /// <summary>How much of the wood of the house is still there, in percent.</summary>
    public int Standing { get; private set; } = 100;

    private void SetUpEnd()
    {
        // The list follows from the level, so it is not saved; what is left of it is counted.
        for (int y = House.Min.Y; y <= House.Max.Y + 1; y++)
        for (int z = House.Min.Z; z <= House.Max.Z; z++)
        for (int x = House.Min.X; x <= House.Max.X; x++)
        {
            var cell = new Int3(x, y, z);
            for (int part = 0; part < 4; part++) if (Burns(MaterialOf(cell, part))) _timber.Add((cell, part));
        }

        bool Burns(ushort mat) => mat != MaterialTable.Air && World.Materials[mat].Burn != null;
    }

    private ushort MaterialOf(Int3 cell, int part) => part == 3 ? World.GetSolid(cell) : World.GetFace(cell, (Axis)part);

    private void CountStanding()
    {
        int left = 0;
        foreach (var (cell, part) in _timber) if (MaterialOf(cell, part) is var mat && mat != MaterialTable.Air && World.Materials[mat].Burn != null) left++;
        Standing = _timber.Count == 0 ? 100 : (left * 100 + _timber.Count / 2) / _timber.Count;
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

    /// <summary>"Is everybody out?" The player says yes. Whoever is still in there is given up.</summary>
    public bool EndCall()
    {
        if (!CanEnd) return false;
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
        string title = lost > 0 ? (saved == count ? "Everybody but one of us" : "A black night")
            : saved == count ? (Standing >= 85 ? "A night to be proud of" : "Everybody out")
            : saved * 2 >= count ? "Not everybody" : "Too late";
        Result = new(title, why, saved, count, lost, Standing, Soaked, Math.Max(0, points), best, (int)Seconds);

        static int Worth(Person p) => p.Kind == PersonKind.Child ? 150 : 100;
    }
}
