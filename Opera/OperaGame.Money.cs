using Sim;

namespace Opera;

/// <summary>What an evening has brought and cost, and what the paper writes.</summary>
public sealed class Bill
{
    public int Evening { get; internal set; }
    public int Seats { get; internal set; }
    public int Came { get; internal set; }
    public int Fled { get; internal set; }
    public int Before { get; internal set; }
    public int After { get; internal set; }
    public int Tickets { get; internal set; }
    public int Subsidy { get; internal set; }
    public int Rent { get; internal set; }
    public int Wages { get; internal set; }
    public int Gas { get; internal set; }
    public int Repairs { get; internal set; }
    public int Applause { get; internal set; }
    public int ReputationBefore { get; internal set; }
    public int ReputationAfter { get; internal set; }
    public int Deeds { get; internal set; }
    public int Foiled { get; internal set; }
    public int Snuffed { get; internal set; }
    public int Mishaps { get; internal set; }
    public int Glimpsed { get; internal set; }
    /// <summary>It got what it wanted.</summary>
    public bool Purposed { get; internal set; }
    public string Purpose { get; internal set; } = "";
    public string Headline { get; internal set; } = "";
    public string Report { get; internal set; } = "";
    public int Total => Tickets + Subsidy - Rent - Wages - Gas - Repairs;
}

public sealed partial class OperaGame
{
    public const int StartMoney = 190, StartReputation = 42, StaffWages = 24, PatronPays = 60;

    private Bill? _bill;
    private readonly List<Bill> _bills = new();
    /// <summary>The evenings so far.</summary>
    public IReadOnlyList<Bill> Bills => _bills;

    public static int GasOf(HouseLight light) => light switch { HouseLight.Lit => 26, HouseLight.Half => 12, _ => 4 };

    /// <summary>What the evening will cost, whatever comes in.</summary>
    public (int Rent, int Wages, int Gas) Costs() =>
        (Tonight.Rent, StaffWages + OperaDefs.Upkeep(OperaDefs.Post) * Posts().Count(), GasOf(HouseLight) + OperaDefs.Upkeep(OperaDefs.Lamp) * LampCount);

    /// <summary>What the first morning finds: a small house with a few seats, some money, and something in it.</summary>
    private void SetUpSeason(ulong seed)
    {
        Seed = seed;
        Money = StartMoney;
        Reputation = StartReputation;
        foreach (int z in new[] { 15, 16 })
            for (int x = 11; x <= 20; x++)
                if (!IsAisle(x)) World.Entities.Spawn(OperaDefs.Seat, new Int3(x, FloorY, z));
        Heart = Relic.All[Npcs.NextRandom(Relic.All.Count)];
        BeginMorning();
    }

    private void BeginMorning()
    {
        Phase = Phase.Building;
        _notToUndo = Works.UndoCount(0);
        _stale = true;
        (_singerScared, _sated, _loomTicks) = (false, false, -1);
        foreach (string key in _things.Keys) if (IsBroken(key)) SetBroken(key, false);
        foreach (var e in World.Entities.All.Where(e => e.Def.Name == OperaDefs.Lamp && !e.IsOn).ToArray()) e.Set(StateKeys.On, true);
        PlaceHands();
        _rig.Set(Sim.Lights, HouseLight, LightRig.Pause);

        // What it is out for. The same thing twice running would be dull, and with the patron gone his box is of no interest.
        var last = _bills.Count > 0 ? _bills[^1].Purpose : "";
        var open = Tonight.Plots.Where(p => p != last && !(p == "box" && _patronLost)).ToArray();
        if (open.Length == 0) open = Tonight.Plots;
        Purpose = Plot.Of(open[Npcs.NextRandom(open.Length)]);
        var others = Tonight.Plots.Where(p => p != Purpose.Key && !(p == "box" && _patronLost)).ToArray();
        var suspected = new List<string> { Purpose.Key };
        if (others.Length > 0) suspected.Insert(Npcs.NextRandom(2), others[Npcs.NextRandom(others.Length)]);
        Suspected = suspected;
        Hints = suspected.Select(p => Plot.Of(p).Hints[Npcs.NextRandom(2)]).ToArray();
    }

    /// <summary>What was found out about what it is bound to, this morning. "" for nothing.</summary>
    public string Finding { get; private set; } = "";

    private void CloseEvening()
    {
        var b = Reckon();
        Phase = Phase.Bill;
        Money = b.After;
        Reputation = b.ReputationAfter;
        if (Money < 0) End(Ending.Broke);
        else if (EveningIndex == Evening.All.Count - 1) End(Ending.SeasonSaved);
    }

    private Bill Reckon()
    {
        var b = _bill!;
        _bill = null;
        b.Applause = Applause;
        b.Purpose = Purpose.Key;
        // Whoever left early wants the money back.
        b.Tickets = _guests.Where(g => !g.Leaving).Sum(g => g.Price) * (35 + 65 * Applause / 100) / 100;
        b.Subsidy = PatronHere ? PatronPays : 0;
        (b.Rent, b.Wages, b.Gas) = Costs();
        b.After = b.Before + b.Total;
        int change = (Applause - 58) * 2 / 5;
        if (Tonight.Plots.Length == 4) change *= 2; // the critic
        b.ReputationAfter = Math.Clamp(Reputation + change, 0, 100);
        (b.Headline, b.Report) = Paper(b);
        _bills.Add(b);
        return b;
    }

    private static (string, string) Paper(Bill b) => b switch
    {
        { Purposed: true, Purpose: "aria" } => ("SILENCE AT THE HALCYON", "The last aria ended before it began. The management speaks of the damp."),
        { Purposed: true, Purpose: "box" } => ("ALDERMAN LEAVES HIS BOX", "He was seen on the steps without his hat. He will not be back, he says."),
        { Purposed: true, Purpose: "chandelier" } => ("CHANDELIER FALLS ON FULL HOUSE", "The Halcyon is closed until further notice. There will be no further notice."),
        { Purposed: true, Purpose: "singer" } => ("ILARIA FENN GONE BY THE NIGHT TRAIN", "She has left her costumes, her flowers and the town. The Halcyon has no voice."),
        { Applause: >= 80 } => ("THEY STOOD ON THEIR SEATS", $"Even our man, who came to sleep, stayed awake. {b.Came} guests clapped until the lamps shook."),
        { Applause: >= 62, Deeds: 0 } => ("A PLEASANT EVENING", "Nothing whatever happened at the Halcyon, and it was very well sung."),
        { Applause: >= 62 } => ("GOOD SINGING, ODD NOISES", "A fine evening, if one does not ask what it was that moved behind the scenery."),
        { Fled: >= 4 } => ("LADIES RUN INTO THE STREET", $"{b.Fled} guests left before the end. None of them could say what they had seen."),
        { Applause: >= 40 } => ("A DRAUGHT, SAYS THE MANAGEMENT", "Lamps went out, ropes swung. The management blames the draught. There was no wind last night."),
        _ => ("STAY AT HOME", "Our critic recommends a good book, a warm stove and a street some way from the Halcyon."),
    };

    /// <summary>From the bill to the next morning.</summary>
    public void NextMorning()
    {
        if (Phase != Phase.Bill) return;
        var b = _bills[^1];
        ClearHouse();
        _cues.Clear();
        EveningIndex++;
        Finding = "";
        var open = Relic.All.Where(r => r != Heart && !_ruledOut.Contains(r.Key)).ToArray();
        // One thing is ruled out if it was glimpsed in a mirror, one if it did not get what it wanted.
        int found = Math.Min(open.Length, (b.Glimpsed > 0 ? 1 : 0) + (b.Purposed ? 0 : 1));
        for (int i = 0; i < found; i++)
        {
            open = Relic.All.Where(r => r != Heart && !_ruledOut.Contains(r.Key)).ToArray();
            var not = open[Npcs.NextRandom(open.Length)];
            _ruledOut.Add(not.Key);
            Finding += (Finding.Length > 0 ? " " : "") + not.Not;
        }
        BeginMorning();
    }

    private void End(Ending how)
    {
        if (_bill != null)
        {
            var b = Reckon();
            (Money, Reputation) = (b.After, b.ReputationAfter);
            if (how == Ending.LaidToRest) (b.Headline, b.Report) = ("QUIET AT THE HALCYON", "For the first time in years, says the cleaner, all the doors stayed as she had left them.");
        }
        Ending = how;
        Phase = Phase.Over;
    }
}
