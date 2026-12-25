using Sim;
using Sim.Rules;
using Sim.Scenarios;

namespace Tide;

/// <summary>How it ended, in numbers.</summary>
public sealed record TideResult(bool Won, bool Turned, string Reason, Answer Answer, IReadOnlyList<string> Alive, IReadOnlyList<string> Gone,
    int Clues, int WrongNames, int Seconds, IReadOnlyList<(string What, int Points)> Lines)
{
    public int Score => Math.Max(0, Lines.Sum(l => l.Points));

    public string Rank => !Won ? "The sea keeps Tern House" : !Turned ? "They got away, and the sea came after" : Score switch
    {
        >= 2300 => "The tide does as it is told",
        >= 1900 => "A clear head in deep water",
        _ => "By the skin of their teeth",
    };

    public override string ToString() =>
        $"{(Turned ? "TURNED" : Won ? "ESCAPED" : "LOST")} {Score} points ({Rank}): {Reason} alive [{string.Join(", ", Alive)}] gone [{string.Join(", ", Gone)}] " +
        $"{Clues} clues, {WrongNames} wrong names, {Seconds} s; it was {Answer}";
}

public sealed partial class TideGame
{
    /// <summary>Set once the game is over.</summary>
    public TideResult? Result => Over ? Summarise() : null;

    /// <summary>Seconds until the boat is there; null if none is on its way.</summary>
    public double? BoatIn => Story.Timers["boat"].Running ? Story.Timers.SecondsLeft("boat") : null;
    public bool FlareFired => Story.State.Flag("flare");

    private void SetUpStory()
    {
        var story = Story;
        story.RegisterAction("say", (_, _, text) => Say(text ?? ""));
        story.RegisterAction("turns", (_, _, _) => Sim.EnterTurnMode());
        story.RegisterAction("real_time", (_, _, _) => Sim.LeaveTurnMode());
        story.RegisterAction("board", (_, _, _) => Board());
        story.RegisterCondition("threatened", (_, _, _) => Threatened());
        story.RegisterCondition("on_roof", (_, _, _) => OnRoof.Any());
        story.RegisterCondition("ebbing", (_, _, _) => _ebbing);
        story.RegisterCondition("nobody_left", (_, _, _) => !_party.Any(m => m.State is MemberState.Well or MemberState.Frightened));
        story.LoadJson(Resource("tern-house.json"));
        // How high the sea stands, in tenths of a metre, for the rules to speak about.
        Sim.AddSystem("tide.gauge", StepPhase.AfterWorld, 20, _ =>
        {
            int now = (int)Math.Floor(SeaLevel * 10);
            if (story.State.Counter("sea") != now) story.State.SetCounter("sea", now);
            LoseWhatIsUnderWater();
        });
    }

    /// <summary>Paper does not lie long under a metre of water.</summary>
    private void LoseWhatIsUnderWater()
    {
        if (Sim.Tick % 60 >= Simulation.MaterialInterval) return;
        foreach (var e in World.Entities.All)
        {
            bool inside = e.Get(TideKeys.Hides).AsText.StartsWith("clue_", StringComparison.Ordinal), lies = e.Def.Name == TideDefs.Clue && e.Placement == EntityPlacement.Cells && !e.Get(TideKeys.Known).AsBool;
            if (!inside && !lies || DepthAt(e.Cell) < 1) continue;
            Say($"The sea has taken something that was in the {RoomAt(e.Cell)}.");
            var clue = lies ? e : Find(e.Get(TideKeys.Hides).AsText);
            clue.Set(TideKeys.Lost, true);
            if (inside) e.Set(TideKeys.Hides, "");
            else World.Entities.Unplace(e);
            break; // the list has changed; the others follow
        }
    }

    /// <summary>Clues that are gone for good, without anybody having understood them.</summary>
    public int CluesLost => World.Entities.All.Count(e => e.Def.Name == TideDefs.Clue && e.Get(TideKeys.Lost).AsBool);

    /// <summary>Whoever is on the roof, or has just been taken off it: the boat did not come for nobody.</summary>
    public IEnumerable<Member> OnRoof => _party.Where(m => m.Alive && World.Zones.Contains("roof", (m.CarriedBy >= 0 ? _party[m.CarriedBy] : m).Agent.Cell));

    /// <summary>The boat is there: whoever is on the roof goes with it.</summary>
    private void Board()
    {
        foreach (var who in OnRoof.ToArray()) who.State = MemberState.Away;
    }

    private TideResult Summarise()
    {
        bool won = Story.Outcome == ScenarioOutcome.Won;
        bool turned = won && _ebbing;
        var alive = _party.Where(m => turned ? m.Alive : won && m.State == MemberState.Away).ToList();
        var gone = _party.Except(alive).ToList();
        int clues = Known.Count(), wrong = Tried.Count(), seconds = (int)Seconds;
        var lines = new List<(string, int)>();
        if (won)
        {
            lines.Add(turned ? ("The tide is turned", 1000) : ("Taken off by the boat", 200));
            lines.Add(($"{alive.Count} alive", (turned ? 200 : 100) * alive.Count));
            if (clues > 0) lines.Add(($"{clues} {(clues == 1 ? "clue" : "clues")} understood", 40 * clues));
            if (turned && Flasks > 0) lines.Add(($"{Flasks} {(Flasks == 1 ? "flask" : "flasks")} of oil left", 20 * Flasks));
            if (wrong > 0) lines.Add(($"{wrong} wrong name{(wrong == 1 ? "" : "s")}", -200 * wrong));
            int quick = turned ? Math.Max(0, (900 - seconds) / 2) : 0;
            if (quick > 0) lines.Add(("Before the water got high", quick));
        }
        return new(won, turned, Story.OutcomeReason, Puzzle.Answer, alive.Select(m => m.Name).ToList(), gone.Select(m => m.Name).ToList(), clues, wrong, seconds, lines);
    }
}
