using Sim;

namespace Opera;

/// <summary>State values and object data of the game's own.</summary>
public static class OperaKeys
{
    /// <summary>On a thing it can lay hands on: which one (<see cref="Weak"/>).</summary>
    public const string Thing = "thing";
    /// <summary>The evening from which on it does.</summary>
    public const string From = "from";
    /// <summary>On such a thing: it has been there and nobody has put it right yet.</summary>
    public const string Broken = "broken";
    /// <summary>On a thing it may be bound to: which one.</summary>
    public const string Relic = "relic";
    /// <summary>On a gas lamp the house always had.</summary>
    public const string Old = "old";
}

/// <summary>The types of things in the house, and what of it can be built.</summary>
public static class OperaDefs
{
    public const string Seat = "opera_seat", Post = "usher_post", Lamp = "gas_lamp", Mirror = "tall_mirror", Panel = "panel";
    /// <summary>What everything is paid in. No thing in the world: it is only counted.</summary>
    public const string Pounds = "pounds";
    public const int LampRadius = 8;
    public const byte LampLight = 170;

    public static EntityDefTable Entities()
    {
        var t = EntityDefTable.CreateDefault();
        static IReadOnlyDictionary<string, EntityValue> Is(params (string Key, EntityValue Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value);

        t.Add(new EntityDef(Seat));
        t.Add(new EntityDef(Post));
        t.Add(new EntityDef(Lamp) { LightRadius = LampRadius, LightIntensity = LampLight, InitialState = Is((StateKeys.On, true)) });
        t.Add(new EntityDef(Mirror) { FaceMounted = true, Size = new(3, 2, 1), Properties = Is((StateKeys.Mirror, true)) });
        t.Add(new EntityDef(Panel) { FaceMounted = true, Size = new(2, 3, 1), BlocksMovement = true, BlocksSight = true });
        foreach (string thing in new[] { "music_desk", "lime_light", "gas_cock", "trap_lever", "hoist", "box_bell", "stove", "portrait", "winch", "anchor", "counterweight", "dressing_glass", "call_board" })
            t.Add(new EntityDef(thing));
        foreach (string relic in new[] { "harp", "cello", "old_throne", "painted_moon", "painted_castle" }) t.Add(new EntityDef(relic));
        return t;
    }

    private static BuildDef Costs(string name, BuildForm form, int pounds) => new(name, form, name) { Cost = [new(Pounds, pounds)], Refund = 50 };

    /// <summary>In the order they are offered.</summary>
    public static readonly IReadOnlyList<BuildDef> Buildings =
    [
        Costs(Seat, BuildForm.Stands, 8),
        Costs(Post, BuildForm.Stands, 14),
        Costs(Lamp, BuildForm.Stands, 16),
        Costs(Mirror, BuildForm.OnWall, 24),
        Costs(Panel, BuildForm.InWall, 12),
    ];

    /// <summary>What it costs again every evening.</summary>
    public static int Upkeep(string building) => building switch { Post => 20, Lamp => 3, _ => 0 };
}

/// <summary>A thing it can lay hands on.</summary>
/// <param name="Key">The value of <see cref="OperaKeys.Thing"/>; "singer" is the singer herself.</param>
/// <param name="Name">With its article, as in "the winch".</param>
/// <param name="Sign">What one sees while it is at work there.</param>
/// <param name="Done">What has happened when it is through.</param>
/// <param name="Cue">What somebody has to do there when the piece asks for it, "" if it never does.</param>
public sealed record Weak(string Key, string Name, string Sign, string Done, string Mended, string Cue = "")
{
    public const string Singer = "singer";

    public static readonly IReadOnlyList<Weak> All =
    [
        new("desk", "the music desk", "the pages turn by themselves", "The last pages of the score are gone", "the score is whole again", "turn the pages"),
        new("lime", "the lime light", "the lime light hisses and sinks", "The lime light has gone out", "the lime light burns again", "follow her with the light"),
        new("gas", "the gas cock", "the gas cock creeps round", "Somebody has turned the gas down", "the gas is up again", "turn the gas for the storm"),
        new("trap", "the trap lever", "the trap lever trembles", "The trapdoor hangs loose", "the trapdoor is bolted again", "let the ghost of the play rise"),
        new("hoist", "the scenery hoist", "the ropes of the hoist sway", "The scenery hangs askew", "the scenery hangs straight again", "change the scenery"),
        new("bell", "the bell of the box", "the bell of the box twitches", "The bell of the box rings and rings", "the bell is still again"),
        new("stove", "the cloakroom stove", "the stove door swings", "The cloakroom is full of soot", "the stove draws again"),
        new("portrait", "the patron's portrait", "the portrait slides on its nail", "The patron's portrait hangs with its face to the wall", "the portrait hangs as it should"),
        new("winch", "the winch", "the winch ticks backwards", "The pawl of the winch is out", "the winch holds again"),
        new("anchor", "the guard rope", "the guard rope hums", "The guard rope is frayed through", "the guard rope is spliced"),
        new("weight", "the counterweight", "the counterweight knocks", "The counterweight is off its hook", "the counterweight is on its hook"),
        new("glass", "her dressing glass", "breath spreads over the dressing glass", "There is a word scratched into her dressing glass", "the scratched glass is covered up"),
        new("board", "the call board", "the slips on the call board flutter", "Her name is struck from the call board", "her name is on the call board again"),
        new(Singer, "Ilaria Fenn", "something whispers behind Ilaria", "Ilaria has heard her name whispered", "Ilaria has got her breath back"),
    ];

    public static Weak Of(string key) => All.First(w => w.Key == key);
}

/// <summary>What it is out for on an evening. It is there once enough of the things that belong to it are done and not put right.</summary>
/// <param name="Hints">What is found in the morning.</param>
/// <param name="Looms">What is seen when all is ready and nothing but the last moment is missing.</param>
/// <param name="Happens">What has happened when nobody put anything right in time.</param>
public sealed record Plot(string Key, string Name, IReadOnlyList<string> Things, IReadOnlyList<string> Hints, string Looms, string Happens)
{
    /// <summary>So many of the things are enough.</summary>
    public const int Enough = 3;

    public static readonly IReadOnlyList<Plot> All =
    [
        new("aria", "silence the last aria", ["desk", "lime", "gas", "trap", "hoist"],
            ["The cleaner found a page of the last aria in the stove. Every note was crossed out.", "Somebody has written 'not one more note' into the dust on the piano lid."],
            "The orchestra falters", "The orchestra stops in the middle of the aria. Half the house wants its money back."),
        new("box", "empty the patron's box", ["bell", "stove", "portrait", "desk", "gas"],
            ["The chairs in the patron's box stood on their heads this morning, all three.", "The patron's visiting card lay in the foyer, cut into very small pieces."],
            "It grows cold in the box", "Alderman Quill leaves the box without a word, and takes the subsidy along."),
        new("chandelier", "bring down the chandelier", ["winch", "anchor", "weight", "hoist", "gas"],
            ["There was a ring of fallen glass drops under the chandelier, laid out like a clock.", "The cleaner swept up rope yarn. It came from high above the hall."],
            "The chandelier swings", "The chandelier comes down."),
        new("singer", "drive out the singer", ["glass", "board", Weak.Singer, "lime", "trap"],
            ["Ilaria's shoes stood outside the stage door this morning, pointing away from the house.", "All the flowers in the dressing room had their heads cut off."],
            "Ilaria stands at the stage door with her coat on", "Ilaria Fenn has left the house for good."),
    ];

    public static Plot Of(string key) => All.First(p => p.Key == key);
}

/// <summary>A thing in the hall it may be bound to.</summary>
public sealed record Relic(string Key, string Name, string Not)
{
    public static readonly IReadOnlyList<Relic> All =
    [
        new("harp", "the harp", "A string of the harp broke at noon. It is only a harp: it did not mind."),
        new("cello", "the cello", "The cellist slept beside the cello and dreamt of nothing at all."),
        new("throne", "the old throne", "A cat has had kittens on the old throne. No cat would, if It lived there."),
        new("moon", "the painted moon", "They gave the painted moon a new coat of silver, and nothing stirred."),
        new("castle", "the painted castle", "The carpenter sawed a hand's breadth off the painted castle. Nobody screamed."),
    ];

    public static Relic Of(string key) => All.First(r => r.Key == key);
}

public enum HouseLight : byte { Dark, Half, Lit }

/// <summary>An evening: how hard it is, what is new.</summary>
/// <param name="WorkSeconds">How long it has to be unseen at a thing.</param>
/// <param name="VoiceSeconds">How long before it can throw its voice again.</param>
/// <param name="RestSeconds">How long it stays with what it is bound to after a deed.</param>
/// <param name="Cues">How often in an act the piece needs somebody at one of the machines.</param>
/// <param name="Places">In how many places it is at once.</param>
/// <param name="Prices">Factor on the price of a seat, in percent.</param>
public sealed record Evening(string Name, string News, double WorkSeconds, double VoiceSeconds, double RestSeconds, int Cues, int Places, int Rent, int Prices, params string[] Plots)
{
    public static readonly IReadOnlyList<Evening> All =
    [
        new("The opening night", "Five things in this house can be tampered with. Three of them are enough for It.", 10, 34, 9, 1, 1, 95, 100, "aria"),
        new("The patron's evening", "Alderman Quill has taken the box, and pays 60 pounds for every evening the party stays. Things in the bar, the cloakroom and the foyer are in play now.", 9, 26, 8, 1, 1, 115, 105, "box", "aria"),
        new("The new machinery", "The winch of the chandelier has been moved into the east wing, and Ilaria has a room of her own. If the chandelier falls or Ilaria goes, the house is lost.", 8.5, 18, 6, 2, 2, 140, 110, "chandelier", "singer"),
        new("The critic", "A critic sits in the hall tonight. What the town thinks of the house changes twice as much.", 7.5, 13, 5, 2, 2, 165, 115, "aria", "box", "chandelier", "singer"),
        new("The gala", "Everybody who counts will come, at gala prices. Get through this evening and the season is saved.", 7, 10, 4, 2, 3, 190, 150, "chandelier", "singer"),
    ];
}
