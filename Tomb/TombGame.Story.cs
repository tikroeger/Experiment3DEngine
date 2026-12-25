using Sim;
using Sim.Scenarios;

namespace Tomb;

/// <summary>How the day ended, in numbers.</summary>
public sealed record TombResult(bool Won, string Reason, IReadOnlyList<string> Loot, IReadOnlyList<string> Home, IReadOnlyList<string> Lost,
    int Wounds, bool Woken, int Seconds, IReadOnlyList<(string What, int Points)> Lines)
{
    public int Score => Math.Max(0, Lines.Sum(l => l.Points));

    public string Rank => !Won ? "The Queen keeps what is hers" : Score switch
    {
        >= 4000 => "Weighed, and found perfect",
        >= 3000 => "The talk of the bazaar",
        >= 2000 => "Honest explorers",
        _ => "Home, and that is something",
    };

    public override string ToString() =>
        $"{(Won ? "WON" : "LOST")} {Score} points ({Rank}): {Reason} loot [{string.Join(", ", Loot)}] home [{string.Join(", ", Home)}] " +
        $"lost [{string.Join(", ", Lost)}] {Wounds} wounds, {(Woken ? "woken" : "not woken")}, {Seconds} s";
}

public sealed partial class TombGame
{
    private int _wounds;

    /// <summary>A line for the player.</summary>
    public event Action<string>? Said;
    public string LastSaid { get; private set; } = "";

    /// <summary>Seconds played.</summary>
    public double Seconds => Sim.Time * Simulation.TickSeconds;
    public double UntilDusk => Story.Timers.SecondsLeft("dusk");
    /// <summary>The Heart was taken without its weight, and the entrance is closing.</summary>
    public bool Closing => Story.Timers["closing"].Running;
    public double UntilClosed => Story.Timers.SecondsLeft("closing");
    public bool Woken => Sim.Traps.Find("wake") is { Fired: > 0 };
    public int Wounds => _wounds;
    /// <summary>Set once the day is over.</summary>
    public TombResult? Result => Over ? Summarise() : null;

    private void Say(string text)
    {
        LastSaid = text;
        Said?.Invoke(text);
    }

    private void SetUpStory()
    {
        var story = Story;
        story.RegisterAction("say", (_, _, text) => Say(text ?? ""));
        story.RegisterAction("stow", (s, _, _) => Stow(Of(s.EventAgent)));
        story.RegisterAction("heart_taken", (_, _, _) =>
        {
            var scale = Find("heart_stand");
            if (World.Entities.ContentWeight(scale) >= LimitOf(scale)) Say("Not a sound. The scale feels the sand and is content. Home with it, and quietly.");
        });
        story.RegisterAction("sealed", (_, _, _) => Seal());
        story.RegisterAction("dusk", (_, _, _) => Finish("The sun is down, and nobody stays here at night."));
        story.LoadJson(Resource("tomb.json"));
    }

    /// <summary>Back at the camp: what was carried out goes onto the camel.</summary>
    private void Stow(Explorer? who)
    {
        if (who is not { Down: false }) return;
        foreach (var item in Carried(who).Where(IsLoot).ToArray())
        {
            if (!World.Entities.PutInto(Find("camel"), item)) continue;
            Say($"{who.Name} puts the {Label(item)} on the camel.");
            if (item.Def.Name == TombDefs.Heart) Story.Objectives.Complete("bring_heart");
        }
    }

    public bool Aboard(Entity e) => World.Entities.Outermost(e).Def.Name == TombDefs.Camel;

    /// <summary>The entrance has shut for good. Whoever is inside stays there.</summary>
    private void Seal()
    {
        Say("The slab falls shut. Nobody will ever lift it again.");
        foreach (var who in Up.Where(IsInside).ToArray())
        {
            who.Hearts = 0;
            Lose(who);
            Say($"{who.Name} did not get out in time.");
        }
        var heart = World.Entities.Outermost(Find("heart"));
        bool inside = heart.Placement == EntityPlacement.Held ? Of(Sim.AgentById(heart.HolderId)) is not { Down: false } : heart.Placement != EntityPlacement.Cells || World.Zones.Contains("tomb", heart.Cell);
        if (!Over && inside) Story.Resolve(ScenarioOutcome.Lost, "The Heart is shut in, for good.");
    }

    /// <summary>The end of the day, whichever way it came: what counts is whether the Heart is on the camel.</summary>
    private void Finish(string why)
    {
        if (Aboard(Find("heart"))) Story.Resolve(ScenarioOutcome.Won, why);
        else Story.Resolve(ScenarioOutcome.Lost, $"{why} The Queen's Heart stays where it is.");
    }

    private TombResult Summarise()
    {
        var aboard = World.Entities.All.Where(e => IsLoot(e) && Aboard(e)).OrderByDescending(e => e.Get(TombKeys.Worth).AsNumber).ThenBy(e => e.Id).ToList();
        bool won = Story.Outcome == ScenarioOutcome.Won;
        var home = Up.Where(w => !IsInside(w)).Select(w => w.Name).ToList();
        var lost = _party.Select(w => w.Name).Except(home).ToList();
        var lines = new List<(string, int)>();
        if (won)
        {
            foreach (var kind in aboard.GroupBy(Label)) lines.Add((kind.Count() == 1 ? kind.Key : $"{kind.Count()} x {kind.Key}", (int)kind.Sum(e => e.Get(TombKeys.Worth).AsNumber)));
            foreach (string name in lost) lines.Add(($"{name} is lost", -500));
            if (!Woken) lines.Add(("The tomb never woke", 400));
            if (_wounds == 0) lines.Add(("Not a scratch", 300));
            int early = (int)(UntilDusk / 60);
            if (early > 0) lines.Add(($"{early} min before dusk", 25 * early));
        }
        return new(won, Story.OutcomeReason, aboard.Select(Label).ToList(), home, lost, _wounds, Woken, (int)Seconds, lines);
    }

    /// <summary>What to try next, and the thing it is about if there is one. It follows from where things stand alone, so it is right after a load as well.</summary>
    public (string Text, string? Thing) Advice()
    {
        if (Over) return ("", null);
        // Whoever is shut in with the sand has less time than anybody else.
        if (!Find("sand_gate").IsOpen && Up.Where(w => World.Zones.Contains("sand_room", w.Agent.Cell)).ToList() is { Count: > 0 } shut)
        {
            if (shut.Contains(Party[1])) return ("The sand rises! Bo can lift the gate from inside: click on it with him.", "sand_gate");
            return Party[1].Down ? ("The sand rises, and nobody is left outside to pull the bronze lever.", null)
                : ("The sand rises! Send Bo to the bronze lever, outside beside the gate of the Room of Sand.", "sand_lever");
        }
        var heart = Find("heart");
        if (Aboard(heart)) return Closing || !Find("slab").IsOpen ? ("The Heart is on the camel. Everybody out, and ride home!", "camel")
            : ("The Heart is on the camel. Ride home, or go back for more: the mask in the Room of Sand, the gold in the treasury, and what stands about in the other rooms.", "camel");
        if (Closing) return ("OUT! Out of the way of the boulder: it takes the way along the west side. Loads slow you down (T puts one down).", "slab");
        if (heart.Placement == EntityPlacement.Held) return ("Bring the Heart to the camel. Mind what it does to your weight: the plates of the West Way carry less than 100 kg.", "camel");
        if (!Find("hall_plate").IsOn && !Up.Any(BehindGate)) return Find("block").Placement == EntityPlacement.Held
            ? ("Set the granite block on the plate: click on the plate with Bo.", "hall_plate")
            : ("The plate by the columns opens the stone gate at 60 kg. Bo is heavy enough, but then he has to stay. The granite block in the store, west of the hall, weighs 60 kg.", "block");
        if (heart.Placement != EntityPlacement.Contained) return ("The Heart lies on the ground. Pick it up!", "heart");
        if (!Up.Any(w => Carried(w).Any(e => e.Def.Name == TombDefs.Sandbag)) && World.Entities.ContentsOf(Find("heart_stand")).All(e => e.Def.Name != TombDefs.Sandbag))
            return ("The Heart lies on a scale. Take a bag of sand from the store (west of the hall) along, to put in its place.", "bag1");
        if (Up.FirstOrDefault(w => World.Zones.Contains("burial", w.Agent.Cell) && Carried(w).Any(e => e.Def.Name == TombDefs.Sandbag)) is { } there)
            return ($"Click on the pedestal with {there.Name}: the bag of sand goes there, and the Heart comes along.", "heart_stand");
        return ("The Queen's Heart lies in the burial chamber. Through the gate, west along the gallery (walk, do not run), then south and round; or past the thorns in the east.", "heart_stand");
    }

    private bool BehindGate(Explorer who) => IsInside(who) && who.Agent.Cell.Z >= 19;
}
