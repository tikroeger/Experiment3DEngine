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
        story.RegisterAction("lamps_lit", (_, _, name) =>
        {
            foreach (var lamp in World.Entities.All.Where(e => e.Def.LightRadius > 0 && (name is not { Length: > 0 } || e.Get(HauntKeys.Name).AsText == name)).ToArray()) Light(lamp);
        });
        story.RegisterCondition("laid", (_, _, _) => Find(HauntDefs.KitchenTable)?.Get(HauntKeys.OnTable).AsText == Table.Laid);
        story.RegisterCondition("played", (_, _, _) => Find(HauntDefs.Piano)?.Get("played").AsBool == true);
        story.RegisterCondition("fourth_coat", (_, _, _) => Find(HauntDefs.CoatStand)?.Get(HauntKeys.Coats).AsNumber >= 4);
        story.RegisterCondition("page_turned", (_, _, _) => Find(HauntDefs.Piano)?.Get(HauntKeys.Turned).AsBool == true);
        // His chair, on its way to hers.
        int Between() => Find("other_chair") is { } his && Find("her_chair") is { } hers ? Math.Abs(his.Cell.X - hers.Cell.X) + Math.Abs(his.Cell.Z - hers.Cell.Z) : 99;
        story.RegisterCondition("chair_nearer", (_, _, _) => Between() <= 3);
        story.RegisterCondition("chair_beside", (_, _, _) => Between() <= 2);
        story.RegisterCondition("key_taken", (_, _, _) => Visitors.Any(v => Has(v, HauntDefs.RoomKey)));
        story.EventRaised += e =>
        {
            if (e.Kind != ScenarioEventKind.Game) return;
            if (e.Name == "paper") PaperFound?.Invoke(e.Text ?? "");
            else if (e.Name == "look_at" && Find(e.Text ?? "") is { } thing) LookAt?.Invoke(thing);
        };
        Nerves.Reacts += (who, reaction, begins) =>
        {
            if (reaction.Name == Panicked && begins)
            {
                Say(who, "No. No, no. I am going to the fire.");
                if (Visitors.Where(v => v != who && !IsPanicked(v)).ToList() is [var last])
                    Say(last, "Two of us have lost their nerve. If I lose mine as well, we are gone.");
            }
            else if (reaction.Name == Panicked) Say(who, "I am all right. Give me a moment. I am all right.");
            else if (reaction.Name == Shaken && begins) Say(who, "My hands will not keep still. " + (Mood(who) is not { Worse: true, Words: var why } ? "" : why.Contains("dark") ? "It is too dark here. " : why.Contains("alone") ? "I do not like to be alone here. " : "")
                + "I should sit by the fire for a while.");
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

    /// <summary>
    /// What to try next: words for one of the three to say, and the name of the thing it is about ("" for none). There is
    /// always something, so that nobody is left standing in the dark for want of an idea.
    /// </summary>
    public (string Words, string Thing) Advice
    {
        get
        {
            bool Knows(string flag) => Story.State.Flag(flag);
            Entity table = Find(HauntDefs.KitchenTable)!, piano = Find(HauntDefs.Piano)!;
            bool crate = Visitors.Any(v => InHand(v)?.Def.Name == HauntDefs.Crate), laid = OnTable(table) == Table.Laid;
            bool mirror = Visitors.Any(v => Has(v, HauntDefs.HandMirror));
            // What was put down in his room is gone with it, and comes back with it.
            (string, string) Fetch(string thing, string words) => Find(thing) is { Placement: not EntityPlacement.None } ? (words, thing) : ("It lies in his room, and his room is gone. Everybody out of the passage, and then come back.", "");
            string glass = Find(HauntDefs.HandMirror)?.Placement == EntityPlacement.Contained ? "There is a hand mirror on the side table by the fire." : "The hand mirror was put down somewhere.";
            if (!Knows("seen_table"))
                return crate ? ("The crate goes to the things for the van, by the front door.", HauntDefs.Pile)
                    : !Knows("table_cleared") ? ("The china on the kitchen table first.", HauntDefs.KitchenTable)
                    : !Find(HauntDefs.Dresser)!.Get(HauntKeys.Empty).AsBool ? ("Now the dresser in the kitchen.", HauntDefs.Dresser)
                    : laid ? ("Let us have one last look round the kitchen.", HauntDefs.KitchenTable)
                    : ("Everybody out of the kitchen for a moment. Then one last look round it.", "");
            if (!Knows("book_read")) return ("Averil wrote everything down. Her desk is in the study, at the end of the back passage.", HauntDefs.Desk);
            if (Knows("key_left") && !Visitors.Any(v => Has(v, HauntDefs.RoomKey))) return Fetch(HauntDefs.RoomKey, "He put something down where he stood. A key, by the look of it.");
            if (!Knows("card_read"))
                return !mirror ? Fetch(HauntDefs.HandMirror, "Averil held his card to the glass. " + glass)
                    : laid ? ("The card on the kitchen table. Whoever has the mirror should look at it.", HauntDefs.KitchenTable)
                    : ("The table is laid when nobody is in the kitchen. Let us go out and come back.", "");
            if (!Knows("coat_found"))
                return Find(HauntDefs.CoatStand)!.Get(HauntKeys.Coats).AsNumber >= 4 ? ("Somebody should go through the coats on the stand.", HauntDefs.CoatStand)
                    : ("He hangs his coat with ours, but not while one of us looks. Everybody out of the hall.", "");
            if (!Knows("page_read"))
                return piano.Get(HauntKeys.Turned).AsBool ? ("The page on the piano has been turned. Somebody should read it.", HauntDefs.Piano)
                    : !piano.Get("played").AsBool ? ("He turns the pages for whoever plays. Somebody should play what is on the piano.", HauntDefs.Piano)
                    : ("He will not turn the page while one of us looks at the piano. Everybody out of the parlour.", "");
            if (!Knows("key_left"))
                return mirror ? ("Whoever has the mirror should walk about. Where a lamp trembles, he is near.", "")
                    : Fetch(HauntDefs.HandMirror, "Only a mirror shows him. " + glass);
            if (Sim.Rooms.Current("passage") == "let" && Knows("door_known")) return ("There, the fourth door. Whoever has the key should go in.", HauntDefs.LodgerTable);
            return ("There is no fourth door while we stand and count. Everybody out of the passage, and then come back.", "");
        }
    }

    /// <summary>Somebody other than <paramref name="but"/> who has a thing in view.</summary>
    private Agent? OnlookerAt(Entity thing, Agent but) => Visitors.FirstOrDefault(v => v != but && Sim.Sight.Sees(v, thing));

    /// <summary>How the night ended, by its name in <see cref="Papers.Endings"/>; "" before.</summary>
    public string Ending => Over ? Story.OutcomeReason : "";

    /// <summary>Does one of the three see a thing now?</summary>
    public bool Seen(Entity e) => Sim.Sight.AnyoneSees(Three, e);
    /// <summary>Does one of the three see him now, in the glass?</summary>
    public bool SeesLodger => Lodger is { TakenOut: false } he && Sim.Sight.AnyoneSees(Three, he);
}
