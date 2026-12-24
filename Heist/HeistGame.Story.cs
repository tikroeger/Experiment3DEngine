using Sim;
using Sim.Rules;
using Sim.Scenarios;

namespace Heist;

/// <summary>How it ended, in numbers.</summary>
public sealed record HeistResult(bool Won, string Reason, IReadOnlyList<string> Loot, IReadOnlyList<string> Escaped, IReadOnlyList<string> Caught,
    int Sightings, int Stage, int Seconds, IReadOnlyList<(string What, int Points)> Lines)
{
    public int Score => Math.Max(0, Lines.Sum(l => l.Points));

    public string Rank => !Won ? "Back to the drawing board" : Score switch
    {
        >= 2700 => "Legends of Lantern Street",
        >= 2000 => "Masters of the night",
        >= 1300 => "Professionals",
        _ => "Lucky amateurs",
    };

    public override string ToString() =>
        $"{(Won ? "WON" : "LOST")} {Score} points ({Rank}): {Reason} loot [{string.Join(", ", Loot)}] escaped [{string.Join(", ", Escaped)}] " +
        $"caught [{string.Join(", ", Caught)}] seen {Sightings}x, alarm stage {Stage}, {Seconds} s";
}

public sealed partial class HeistGame
{
    /// <summary>What the alarm must reach for each stage, in points of 100.</summary>
    public static readonly int[] StageAt = [30, 60, 100];
    public static readonly string[] StageNames = ["Quiet", "Wary", "Alarm", "Police"];
    /// <summary>Points of alarm that fade each second, down to the start of the stage.</summary>
    private const double AlarmFade = 0.35;

    private Stat _alarm = null!;

    /// <summary>A line for the player.</summary>
    public event Action<string>? Said;
    /// <summary>The last line said, and the scenario time it was said at.</summary>
    public (string Text, double At) LastSaid { get; private set; } = ("", 0);

    public double Alarm => _alarm.Current / (double)Fixed.One;
    /// <summary>Seconds played; while somebody thinks about a turn none pass.</summary>
    public double Seconds => Sim.Time * Simulation.TickSeconds;
    public int Stage => (int)Story.State.Counter("alarm_stage");
    /// <summary>Seconds until there is no more night, or the police are there.</summary>
    public double SecondsLeft => Story.Timers.SecondsLeft(PoliceFirst ? "police" : "dawn");
    public bool PoliceComing => Story.Timers["police"].Running;
    /// <summary>Do the police get there before the sun is up? Then theirs is the time that counts.</summary>
    public bool PoliceFirst => PoliceComing && Story.Timers.SecondsLeft("police") <= Story.Timers.SecondsLeft("dawn");
    /// <summary>Set once the game is over.</summary>
    public HeistResult? Result => Over ? Summarise() : null;

    private void Say(string text)
    {
        LastSaid = (text, Seconds);
        Said?.Invoke(text);
    }

    private void SetUpStory()
    {
        DefineAlarm();
        var story = Story;
        story.RegisterAction("say", (_, _, text) => Say(text ?? ""));
        story.RegisterAction("alarm", (_, _, points) => RaiseAlarm(int.Parse(points!)));
        story.RegisterAction("ring", (_, _, name) => MakeNoise(Find(name!).Cell, BellLoudness));
        story.RegisterAction("stow", (s, _, _) => Stow(s.EventAgent));
        story.RegisterAction("tread", (_, _, _) =>
        {
            foreach (var who in _crew) SetTread(who);
        });
        story.RegisterAction("turns", (_, _, _) => Sim.EnterTurnMode());
        story.RegisterAction("real_time", (_, _, _) => Sim.LeaveTurnMode());
        story.RegisterAction("guards_pace", (_, _, pace) =>
        {
            foreach (var guard in Guards.ToArray()) SetPace(guard, pace == "running" ? 2.4f : 1.9f);
        });
        story.RegisterAction("reinforce", (_, _, _) =>
        {
            if (!_options.Guards) return;
            var chief = AddGuard("Chief Dorn", "chief_rounds");
            Sim.Teleport(chief, World.Markers["reinforcement"].Cell);
            SetPace(chief, 1.9f);
            StateExpectations(Npcs.BrainOf(chief)!);
        });
        story.RegisterAction("deadline", (s, _, why) =>
        {
            Say(why ?? "");
            s.Raise("deadline", text: why);
        });
        story.RegisterAction("too_late", (s, e, _) => s.Resolve(ScenarioOutcome.Lost, e.Text ?? ""));
        story.RegisterCondition("watched", (_, _, _) => Watched());
        story.RegisterCondition("hunted", (_, _, _) => Hunted());
        story.RegisterCondition("aboard", (_, _, name) => Aboard(Find(name!)));
        story.LoadJson(Resource("heist-night.json"));
    }

    private void DefineAlarm()
    {
        _alarm = Rules.Stats.DefinePool(RuleOwner.Game, "alarm", Fixed.Of(100), start: 0);
        foreach (int level in StageAt) Rules.Stats.AddThreshold(_alarm, Fixed.Of(level));
        Rules.Stats.ThresholdCrossed += (stat, level, up) =>
        {
            if (stat != _alarm) return;
            int stage = Array.IndexOf(StageAt, (int)Fixed.Whole(level)) + 1;
            if (up)
            {
                if (stage > Stage) Story.State.SetCounter("alarm_stage", stage);
            }
            // It fades, but what the guards have made up their minds about they do not take back.
            else if (stage == Stage) Rules.Stats.SetBaseRate(_alarm, 0);
        };
    }

    private void RaiseAlarm(int points)
    {
        Rules.Stats.Change(_alarm, Fixed.Of(points));
        Rules.Stats.SetBaseRate(_alarm, Alarm >= 100 ? 0 : -(long)(AlarmFade * Fixed.One));
    }

    /// <summary>Back at the van: what was carried off goes in.</summary>
    private void Stow(Agent? agent)
    {
        if (MemberOf(agent) is not { Caught: false } who) return;
        foreach (var item in LootOf(who).ToArray())
        {
            if (!World.Entities.PutInto(Find("van"), item)) continue;
            Say($"{who.Name} puts the {Label(item)} into the van.");
            string name = item.Get(HeistKeys.Name).AsText;
            if (Story.Objectives.Find(name) != null) Story.Objectives.Complete(name);
        }
    }

    public bool Aboard(Entity e) => World.Entities.Outermost(e).Def.Name == HeistDefs.Van;

    private HeistResult Summarise()
    {
        var aboard = World.Entities.All.Where(e => IsLoot(e) && Aboard(e)).ToList();
        bool won = Story.Outcome == ScenarioOutcome.Won;
        // Whoever is not at the van when it leaves stays behind.
        var escaped = Free.Where(c => won && AtVan(c)).Select(c => c.Name).ToList();
        var caught = _crew.Where(c => !escaped.Contains(c.Name)).Select(c => c.Name).ToList();
        int sightings = (int)Story.State.Counter("sightings"), seconds = (int)Seconds;
        var lines = new List<(string, int)>();
        if (won)
        {
            foreach (var e in aboard) lines.Add((Label(e), (int)e.Get(HeistKeys.Worth).AsNumber));
            lines.Add(($"{escaped.Count} got away", 150 * escaped.Count));
            if (sightings == 0) lines.Add(("Never seen", 400));
            else lines.Add(($"Seen {sightings} time{(sightings == 1 ? "" : "s")}", -50 * sightings));
            if (Stage > 0) lines.Add(($"Alarm: {StageNames[Stage]}", -100 * Stage));
            int quick = Math.Max(0, (600 - seconds) / 2);
            if (quick > 0) lines.Add(("Quick work", quick));
        }
        return new(won, Story.OutcomeReason, aboard.Select(Label).ToList(), escaped, caught, sightings, Stage, seconds, lines);
    }
}
