using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

/// <summary>
/// A machine that is only a few numbers: enough to be heard, for the listening room. How fast it goes follows from its pressure and from
/// what ails it, as it would in the simulation.
/// </summary>
public sealed class ListenMachine : IMachineSound
{
    private readonly MachineValues _values = new();
    /// <summary>A voice of voices.json.</summary>
    public string Voice { get; }
    /// <summary>Turns or strokes a second when all is well and the pressure is as usual.</summary>
    public float Pace { get; set; }
    /// <summary>Of the steam, 0 to 1000; 600 is usual.</summary>
    public int Pressure { get; set; } = 600;
    public double Phase { get; private set; }
    public float Speed { get; private set; }

    public ListenMachine(string voice)
    {
        Voice = voice;
        Pace = voice switch { "steam_pump" or "great_engine" => 1, "steam_engine" or "dynamo" or "turbine" or "shaft_pump" or "fan" or "belt" => 1.6f, _ => 0 };
        // What it takes for the thing to be heard at all when it is well.
        if (voice == "fire") Set("burning", 700);
        if (voice == "boiler") Set("boiling", 600);
    }

    public int Get(string name) => _values.Get(name);
    public void Set(string name, int value) => _values.Set(name, value);

    public void Run(double seconds)
    {
        float speed = Pace * Math.Clamp(0.25f + Pressure / 800f, 0.25f, 1.5f);
        if (Voice == "steam_pump") speed *= (1 + Get("draws_air") / 1000f) * (1 - 0.55f * Get("labours") / 1000f);
        // No engine of that time ran as even as a clock.
        Speed = speed * (1 + 0.012f * MathF.Sin((float)(Phase * 2.1 % (2 * Math.PI))));
        Phase += Speed * seconds;
    }
}

/// <summary>One machine to be judged by ear.</summary>
/// <param name="Condition">What ails it, or empty if it is well.</param>
/// <param name="Strength">0 to 1000.</param>
public sealed record ListenRound(string Machine, string Condition, int Strength)
{
    public bool Well => Condition.Length == 0;
    /// <summary>What was answered, "" for well, or null as long as nothing was; and after how many seconds.</summary>
    public string? Answer { get; set; }
    public double Seconds { get; set; }
    public bool Right => Answer == Condition;
}

/// <summary>
/// The listening test: eight machines in an order that is another one in every run, but follows from a number that is written down with the
/// result. Two or three of them are well, so that counting does not help. The answers are the same five in every round and stand in the same
/// order: nothing but the sound tells.
/// </summary>
public sealed class ListenTest
{
    public const int Count = 8;
    /// <summary>The answers in the order of the buttons; "" is a machine that is well.</summary>
    public static readonly IReadOnlyList<string> Answers = new[] { "", "draws_air", "dry_bearing", "leaking_joint", "knock" };
    /// <summary>The answer of someone who cannot tell. Never right, but no guess either.</summary>
    public const string Unsure = "unsure";
    /// <summary>Faint, clear and alarming. Each comes at least once.</summary>
    public static readonly IReadOnlyList<int> Strengths = new[] { 150, 450, 800 };

    public int Seed { get; }
    public IReadOnlyList<ListenRound> Rounds { get; }
    /// <summary>The round that is on; <see cref="Count"/> after the last.</summary>
    public int Now { get; private set; }
    public bool Over => Now >= Rounds.Count;

    /// <summary>Whether a machine can have this at all. The joint may sit beside either.</summary>
    public static bool CanBe(string machine, string condition) => condition switch { "draws_air" => machine == "steam_pump", "dry_bearing" or "knock" => machine == "steam_engine", _ => true };

    /// <param name="practice">Without the faint ones.</param>
    public ListenTest(int seed, bool practice = false)
    {
        Seed = seed;
        var random = new Random(seed);
        void Shuffle<T>(IList<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }
        string Either() => random.Next(2) == 0 ? "steam_pump" : "steam_engine";
        string On(string condition) => condition switch { "draws_air" => "steam_pump", "leaking_joint" => Either(), _ => "steam_engine" };

        var well = new List<string> { "steam_pump", "steam_engine" };
        if (random.Next(2) == 0) well.Add(Either());
        var faults = Answers.Where(a => a.Length > 0).ToList();
        var more = faults.ToList();
        Shuffle(more);
        faults.AddRange(more.Take(Count - well.Count - faults.Count));
        Shuffle(faults);
        // The same fault twice comes in two strengths, because their number runs on through the faults put in order.
        var strengths = Strengths.Skip(practice ? 1 : 0).ToList();
        Shuffle(strengths);
        var rounds = well.Select(m => new ListenRound(m, "", 0)).ToList();
        int n = 0;
        foreach (string fault in faults.OrderBy(f => f, StringComparer.Ordinal)) rounds.Add(new ListenRound(On(fault), fault, strengths[n++ % strengths.Count]));
        Shuffle(rounds);
        Rounds = rounds;
    }

    public void Answer(string condition, double seconds)
    {
        if (Over) return;
        (Rounds[Now].Answer, Rounds[Now].Seconds) = (condition, seconds);
        Now++;
    }

    public static string Word(int strength) => strength switch { 0 => "", < 300 => "faint", < 650 => "clear", _ => "alarming" };

    /// <summary>What came of it in a sentence or two.</summary>
    public string Summary()
    {
        var ill = Rounds.Where(r => !r.Well).ToList();
        var well = Rounds.Where(r => r.Well).ToList();
        var told = Strengths.Select(s => (Word: Word(s), All: ill.Count(r => r.Strength == s), Right: ill.Count(r => r.Strength == s && r.Right)));
        string text = $"{Rounds.Count(r => r.Right)} of {Rounds.Count} right. Healthy machines known as such: {well.Count(r => r.Right)} of {well.Count}. "
            + $"Faults: {string.Join(", ", told.Select(t => $"{t.Word} {t.Right} of {t.All}"))}.";
        var right = Rounds.Where(r => r.Right).Select(r => r.Seconds).OrderBy(s => s).ToList();
        int unsure = Rounds.Count(r => r.Answer == Unsure);
        if (unsure > 0) text += $" Could not tell: {unsure}.";
        if (right.Count > 0) text += string.Create(CultureInfo.InvariantCulture, $" Right answers took {right[right.Count / 2]:0.0} seconds as a rule.");
        return text;
    }

    /// <summary>The whole result, for a file.</summary>
    /// <param name="title">What a condition or a machine is called.</param>
    public string Report(Func<string, string> title, DateTime when)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Listening room, {when:yyyy-MM-dd HH:mm}. Order {Seed}: --seed={Seed} plays the same again.").AppendLine(Summary()).AppendLine();
        foreach (var (r, i) in Rounds.Select((r, i) => (r, i)))
            text.AppendLine(CultureInfo.InvariantCulture, $"{i + 1}  {title(r.Machine),-14} {title(r.Condition),-15} {r.Strength,4}   answered {(r.Answer == null ? "nothing" : title(r.Answer)),-15} {(r.Right ? "right" : "wrong")}  {r.Seconds,5:0.0} s");
        return text.ToString();
    }
}
