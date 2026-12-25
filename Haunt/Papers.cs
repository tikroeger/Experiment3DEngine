namespace NoticeToQuit;

/// <summary>What can be read in the house, and how the night can end.</summary>
public static class Papers
{
    public sealed record Paper(string Title, string Text);

    public static readonly IReadOnlyDictionary<string, Paper> All = new Dictionary<string, Paper>
    {
        ["rent_book"] = new("Averil's rent book",
            "Forty years of Fridays, all in the same hand. \"Back passage, fourth door. Paid.\"\n\n"
            + "Between the figures she kept notes:\n\n"
            + "\"He hangs his coat with ours.\"\n"
            + "\"He turns the pages when I play, if I do not look round.\"\n"
            + "\"I lay his place with his card. One has to hold it to the glass.\"\n"
            + "\"The flame of a lamp goes small when he walks by.\"\n"
            + "\"He has his key on him, always. I have only ever seen him in the mirror.\"\n\n"
            + "And the last line, from the week she died:\n\n"
            + "\"Nobody will give him notice when I am gone. They must call him by his whole name and hand him back his key, or he will go on staying.\""),
        ["coat"] = new("The fourth coat",
            "Three coats, and you know whose they are. Behind them hangs a fourth. It is an old one, and it is dry, although it rains.\n\n"
            + "A laundry label is sewn into the collar: WHITLOW."),
        ["page"] = new("The last page",
            "Somebody has turned to the last page. Nobody was near the piano.\n\n"
            + "Under the final bar, in ink: \"For Corin, who never misses the place. A. T.\""),
        ["card"] = new("The card at the fourth place",
            "The card is blank. In the mirror it is not.\n\n"
            + "In Averil's hand, the right way round: \"Ansel\"."),
        ["key"] = new("His key", "It is warm. The brass tag says 4."),
    };

    /// <summary>The endings, by what the rules call them.</summary>
    public static readonly IReadOnlyDictionary<string, Paper> Endings = new Dictionary<string, Paper>
    {
        ["settled"] = new("Settled",
            "\"Mr Ansel Corin Whitlow,\" you say, and lay the key on the table under the lamp. \"The rent is paid. You need not stay.\"\n\n"
            + "For a while nothing happens. Then every lamp in the house is lit.\n\n"
            + "In the passage there are three doors. When the van comes at six, there are three coats on the stand and three cups on the table, and the tea in them is hot."),
        ["morning"] = new("Nobody stayed",
            "The van is here. You carry out what there is to carry, and nobody talks much.\n\n"
            + "The new people move in in spring. They write to ask who the fourth key is for."),
        ["fled"] = new("Nobody stayed",
            "Nobody decides it. All at once the three of you are in the street, and the front door is shut, and none of you shut it.\n\n"
            + "Through the kitchen window you see that the table is laid. For one."),
    };
}
