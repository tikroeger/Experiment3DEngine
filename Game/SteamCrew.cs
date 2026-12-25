using Godot;

/// <summary>
/// The people of the steam plant, each with a fixed look by name. They are told apart by the upper half alone, since machines hide the rest: by width, hat and one
/// light or dark colour. None of them wears red, blue, green or yellow: those are heat, water, machines and brass,
/// or the marks of customers.
/// </summary>
public static class SteamCrew
{
    private static readonly Color Leather = new(0.27f, 0.16f, 0.09f);

    /// <summary>The stoker: slight, in a cream blouse with the sleeves rolled up, a leather apron and a lilac headscarf against sparks, which is often all that shows over the boiler.</summary>
    public static readonly Outfit Ada = new()
    {
        Size = 0.96f, Girth = 0.90f,
        Skin = new(0.88f, 0.66f, 0.52f), Hair = HairStyle.Bun, HairColor = new(0.36f, 0.17f, 0.08f),
        Hat = HatStyle.Kerchief, HatColor = new(0.60f, 0.40f, 0.68f), HatTrim = new(0.74f, 0.56f, 0.80f),
        CoatColor = new(0.86f, 0.79f, 0.64f), CoatTrim = new(0.62f, 0.54f, 0.42f), RolledSleeves = true,
        Bib = BibStyle.Apron, BibColor = Leather, Trousers = new(0.24f, 0.20f, 0.18f), Gloves = new(0.46f, 0.30f, 0.17f),
    };

    /// <summary>The fitter: tall and broad, in brown canvas overalls over a white shirt, with a black cap and a grey moustache.</summary>
    public static readonly Outfit Emil = new()
    {
        Size = 1.07f, Girth = 1.20f,
        Skin = new(0.93f, 0.73f, 0.60f), Hair = HairStyle.Short, HairColor = new(0.66f, 0.62f, 0.57f), FaceHair = FaceHair.Moustache,
        Hat = HatStyle.FlatCap, HatColor = new(0.09f, 0.09f, 0.10f),
        CoatColor = new(0.84f, 0.83f, 0.79f), CoatTrim = new(0.60f, 0.58f, 0.54f), RolledSleeves = true,
        Bib = BibStyle.Overalls, BibColor = Canvas, Trousers = Canvas,
    };
    private static Color Canvas => new(0.46f, 0.42f, 0.36f);

    /// <summary>How somebody looks; people without a look of their own get plain dark clothes.</summary>
    public static Outfit Of(string name) => name switch
    {
        "Ada" => Ada,
        "Emil" => Emil,
        _ => Outfits.Plain(new(0.40f, 0.20f, 0.16f)) with { Hat = HatStyle.FlatCap, HatColor = new(0.22f, 0.11f, 0.09f), Gloves = new(0.40f, 0.30f, 0.20f), Trousers = new(0.24f, 0.22f, 0.22f) },
    };
}
