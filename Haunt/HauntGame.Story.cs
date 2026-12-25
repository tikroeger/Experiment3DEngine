using Sim;
using Sim.Rules;
using Sim.Scenarios;

namespace NoticeToQuit;

public sealed partial class HauntGame
{
    /// <summary>A line for the player: who says it (null for nobody) and what.</summary>
    public event Action<Agent?, string>? Said;
    /// <summary>Something to read was found, by its name in <see cref="Papers"/>.</summary>
    public event Action<string>? PaperFound;
    /// <summary>Something happened to this thing that the player should not miss.</summary>
    public event Action<Entity>? LookAt;

    private static Viewers Three { get; } = Viewers.Tagged(Visitor);

    private void SetUpStory()
    {
        var story = Story;
        story.RegisterAction("say", (s, _, text) => Say(s.EventAgent, text ?? ""));
        story.RegisterAction("shock", (_, _, arg) =>
        {
            var parts = arg!.Split(' ');
            if (Find(parts[0]) is not { } thing) return;
            foreach (var who in Visitors)
                if (Sim.Sight.Sees(who, thing)) Nerves.Frighten(who, int.Parse(parts[1]) * Fixed.One);
        });
        story.RegisterAction("gets_key", (_, _, _) =>
        {
            if (Lodger is not { } he) return;
            var key = World.Entities.Create(HauntDefs.RoomKey);
            key.Set(HauntKeys.Name, HauntDefs.RoomKey);
            key.Set(HauntKeys.Label, "key with a brass tag");
            World.Entities.GiveTo(he, key);
        });
        story.RegisterAction("leaves_key", (_, _, _) =>
        {
            if (Lodger is { } he) Sim.PutDownEverything(he);
        });
        story.RegisterAction("lamps_lit", (_, _, _) =>
        {
            foreach (var lamp in World.Entities.All.Where(e => e.Def.LightRadius > 0).ToArray()) lamp.Set(StateKeys.Play, "");
        });
        story.RegisterCondition("laid", (_, _, _) => Find(HauntDefs.KitchenTable)?.Get(HauntKeys.OnTable).AsText == Table.Laid);
        story.RegisterCondition("played", (_, _, _) => Find(HauntDefs.Piano)?.Get("played").AsBool == true);
        story.RegisterCondition("key_taken", (_, _, _) => Visitors.Any(v => Has(v, HauntDefs.RoomKey)));
        story.EventRaised += e =>
        {
            if (e.Kind != ScenarioEventKind.Game) return;
            if (e.Name == "paper") PaperFound?.Invoke(e.Text ?? "");
            else if (e.Name == "look_at" && Find(e.Text ?? "") is { } thing) LookAt?.Invoke(thing);
        };
        Nerves.Reacts += (who, reaction, begins) =>
        {
            if (reaction.Name == Panicked && begins) Say(who, "No. No, no. I am going to the fire.");
            else if (reaction.Name == Panicked) Say(who, "I am all right. Give me a moment. I am all right.");
            else if (reaction.Name == Shaken && begins) Say(who, "My hands will not keep still.");
        };
        story.LoadJson(Resource(LevelName + ".json"));
    }


    /// <summary>"@thing words": whoever sees the thing says it, or else whoever is nearest to it.</summary>
    private void Say(Agent? who, string text)
    {
        if (text.StartsWith('@'))
        {
            int gap = text.IndexOf(' ');
            if (Find(text[1..gap]) is { } thing)
                who = Sim.Sight.WhoSees(Three, thing) ?? Visitors.MinBy(v => Math.Abs(v.X - thing.Cell.X) + Math.Abs(v.Z - thing.Cell.Z));
            text = text[(gap + 1)..];
        }
        if (!IsVisitor(who)) who = null;
        Said?.Invoke(who, text);
    }

    // ---- what is known ----

    /// <summary>The papers found so far, in the order of the story, for the notebook.</summary>
    public IEnumerable<string> Known
    {
        get
        {
            if (Story.State.Flag("book_read")) yield return "rent_book";
            if (Story.State.Flag("coat_found")) yield return "coat";
            if (Story.State.Flag("page_read")) yield return "page";
            if (Story.State.Flag("card_read")) yield return "card";
            if (Story.Objectives["key"].State == ObjectiveState.Done) yield return "key";
        }
    }

    /// <summary>His name as far as it is known: "Ansel ... Whitlow".</summary>
    public string HisName => string.Join(" ", Story.State.Flag("card_read") ? "Ansel" : "...", Story.State.Flag("page_read") ? "Corin" : "...", Story.State.Flag("coat_found") ? "Whitlow" : "...");
    public int PartsOfName => (Story.State.Flag("card_read") ? 1 : 0) + (Story.State.Flag("page_read") ? 1 : 0) + (Story.State.Flag("coat_found") ? 1 : 0);

    /// <summary>How the night ended, by its name in <see cref="Papers.Endings"/>; "" before.</summary>
    public string Ending => Over ? Story.OutcomeReason : "";

    /// <summary>Does one of the three see a thing now?</summary>
    public bool Seen(Entity e) => Sim.Sight.AnyoneSees(Three, e);
    /// <summary>Does one of the three see him now, in the glass?</summary>
    public bool SeesLodger => Lodger is { TakenOut: false } he && Sim.Sight.AnyoneSees(Three, he);
}
