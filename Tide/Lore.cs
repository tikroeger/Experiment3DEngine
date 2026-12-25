namespace Tide;

/// <summary>
/// The household, its things and its rooms, and what can be said about them. Each of the four in a group has three
/// traits, and each trait is shared by exactly two: so one trait halves the group, and two together name one.
/// </summary>
public static class Lore
{
    public sealed record Subject(string Name, string Short, string About);

    public static readonly IReadOnlyList<Subject> People =
    [
        new("Isaura Hale", "Isaura", "The widow. Paints all night. Small feet, left-handed, reads the tide script."),
        new("Nan Pellow", "Nan", "The housekeeper. Small feet, right-handed, cannot read the tide script."),
        new("Osric Hale", "Osric", "The old pilot. Large feet, left-handed, cannot read the tide script."),
        new("Tobit Finch", "Tobit", "The tutor. Large feet, right-handed, reads the tide script."),
    ];

    public static readonly IReadOnlyList<Subject> Things =
    [
        new("the iron bell", "iron bell", "Metal, makes a sound, dark."),
        new("the silver bowl", "silver bowl", "Metal, silent, pale."),
        new("the bone flute", "bone flute", "Not metal, makes a sound, pale."),
        new("the black candle", "black candle", "Not metal, silent, dark."),
    ];

    public static readonly IReadOnlyList<Subject> Places =
    [
        new("the chapel", "chapel", "Ground floor, west side. A flame is kept there."),
        new("the winter garden", "winter garden", "Ground floor, east side. Things were grown there."),
        new("the nursery", "nursery", "Upstairs, west side. Children were raised there."),
        new("the lamp room", "lamp room", "Upstairs, east side. A flame is kept there."),
    ];

    /// <summary>The three ways to halve a group of four: who has the trait.</summary>
    private static readonly int[] Halves = [0b0011, 0b0101, 0b1001];

    /// <summary>Has one of a group the trait? People: 0 small feet, 1 left-handed, 2 reads the script. Things: 0 metal, 1 sounds, 2 dark. Places: 0 ground floor, 1 west, 2 a flame.</summary>
    public static bool Has(Question q, int value, int trait) => (Halves[trait] >> value & 1) != 0;

    public static IReadOnlyList<Subject> Of(Question q) => q switch { Question.Who => People, Question.What => Things, _ => Places };
    public static string Name(Question q, int value) => Of(q)[value].Name;
    public static string Short(Question q, int value) => Of(q)[value].Short;

    // ---- what a trait gives away ----

    private static readonly string[] TraitLooks = ["prints", "portrait", "letter", "box", "diary", "prints", "diary", "letter", "portrait"];
    private static readonly string[] TraitTitles =
    [
        "Wet footprints", "A slashed canvas", "A torn page", "A charred box", "Nan's day book", "Smears on the floor",
        "A child's diary", "A letter never sent", "A picture turned to the wall",
    ];

    private static readonly (string Yes, string No)[] TraitTexts =
    [
        ("Bare feet, wet, coming up from the water and going back to it. They are SMALL.", "Bare feet, wet, coming up from the water and going back to it. They are LARGE."),
        ("Somebody took a knife to this picture. All cuts run from the upper right: a LEFT hand held the knife.", "Somebody took a knife to this picture. All cuts run from the upper left: a RIGHT hand held the knife."),
        ("The margin is full of tide script, fluent and without a slip. Whoever called the water READS THE SCRIPT.", "Tide script, copied sign by sign, one of them upside down. Whoever called the water CANNOT READ it."),
        ("The thing for the calling was kept in here. It has left scratches and a grey rubbing: it is of METAL.", "The thing for the calling was kept in here. It has left no scratch, only a trace of grease: it is NOT OF METAL."),
        ("\"Heard it again under the floor, the thing they call with. It has a voice. It SOUNDS.\"", "\"They held it up all night and it never made a sound. It is a SILENT thing.\""),
        ("Fingers were wiped here after holding the thing, and left black streaks. The thing is DARK.", "Fingers were wiped here after holding the thing. The streaks are white as chalk. The thing is PALE."),
        ("\"They think I am asleep. They are doing it DOWNSTAIRS, I hear it through my floor.\"", "\"They think I am asleep. They are doing it UPSTAIRS. The ceiling drips.\""),
        ("\"... I bound it on the side where the sun goes down.\" That is the WEST side of the house.", "\"... I bound it on the side where the sun comes up.\" That is the EAST side of the house."),
        ("On the back: \"Bound where A FLAME IS KEPT, so that it may never go out.\"", "On the back: \"Bound where SOMETHING WAS MEANT TO GROW, and did not.\""),
    ];

    private static int Row(Question q, int trait) => 3 * (int)q + trait;
    public static string TraitLook(Question q, int trait) => TraitLooks[Row(q, trait)];
    public static string TraitTitle(Question q, int trait) => TraitTitles[Row(q, trait)];
    public static string TraitText(Question q, int trait, bool yes) => yes ? TraitTexts[Row(q, trait)].Yes : TraitTexts[Row(q, trait)].No;

    // ---- one is out ----

    private static readonly string[][] Out =
    [
        [
            "A boat ticket, stamped that night on the mainland. ISAURA was not in the house when the tide was called.",
            "The doctor's bill: NAN lay in a fever that night and was watched until morning. It was not her.",
            "The harbour log has OSRIC at the signal mast that whole night, in his own hand and the watchman's.",
            "TOBIT was locked in the coal shed that night, the constable writes, \"for his own good\". It was not the tutor.",
        ],
        [
            "A pawn ticket: THE IRON BELL was out of the house that night and came back a day later.",
            "\"The bowl leaks,\" somebody writes, \"it holds no water and will hold no tide.\" It was not THE SILVER BOWL.",
            "\"The flute has been cracked since spring and gives no note.\" It was not THE BONE FLUTE.",
            "The candle's wick is white and has never been lit. It was not THE BLACK CANDLE.",
        ],
        [
            "The salt line across the door of THE CHAPEL is unbroken. Nothing was bound there.",
            "The dust on the tiles of THE WINTER GARDEN shows no step but the gardener's. Nothing was bound there.",
            "THE NURSERY has been nailed up since the summer, says a carpenter's bill. Nothing was bound there.",
            "The glazier worked in THE LAMP ROOM all that night, and was paid for it. Nothing was bound there.",
        ],
    ];

    public static string NotLook(Question q) => q switch { Question.Who => "letter", Question.What => "box", _ => "book" };
    public static string NotTitle(Question q) => q switch { Question.Who => "An alibi", Question.What => "A note in a drawer", _ => "The house book" };
    public static string NotText(Question q, int value) => Out[(int)q][value];

    // ---- two questions hang together ----

    private static readonly (string Yes, string No)[][] Phrases =
    [
        [("small feet", "large feet"), ("a left hand", "a right hand"), ("one who reads the script", "one who cannot read it")],
        [("metal", "what is not metal"), ("what sounds", "what is silent"), ("what is dark", "what is pale")],
        [("on the ground floor", "upstairs"), ("in the west", "in the east"), ("where a flame is kept", "where something was meant to grow")],
    ];

    public static string Phrase(Question q, int trait, bool yes) => yes ? Phrases[(int)q][trait].Yes : Phrases[(int)q][trait].No;

    public static string LinkLook(Question a, Question b) => (a, b) switch { (Question.Who, Question.What) => "diary", (Question.What, _) => "book", _ => "letter" };

    public static string LinkTitle(Question a, Question b) => (a, b) switch
    {
        (Question.Who, Question.What) => "A rule learnt by heart",
        (Question.What, _) => "The book of tides",
        _ => "A warning",
    };

    /// <param name="same">Does the one have its trait exactly if the other has?</param>
    public static string LinkText(Question a, int ta, Question b, int tb, bool same)
    {
        string a1 = Phrase(a, ta, true), a2 = Phrase(a, ta, false), b1 = Phrase(b, tb, same), b2 = Phrase(b, tb, !same);
        return (a, b) switch
        {
            (Question.Who, Question.What) => $"\"It answers to {a1} only through {b1}, and to {a2} only through {b2}.\"",
            (Question.What, _) => $"\"{Capital(a1)} is bound {b1}. {Capital(a2)} is bound {b2}. It has never been otherwise.\"",
            _ => $"\"{Capital(a1)}: then it is done {b1}. {Capital(a2)}: then {b2}. Trust nobody who tells you different.\"",
        };
    }

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];
}
