/// <summary>How the people of the snow game are dressed.</summary>
public static class SnowOutfits
{
    public static readonly Outfit Dad = new()
    {
        Girth = 1.14f,
        HairColor = new(0.36f, 0.22f, 0.13f),
        FaceHair = FaceHair.Beard,
        Hat = HatStyle.Bobble,
        HatColor = new(0.13f, 0.42f, 0.27f),
        CoatColor = new(0.80f, 0.13f, 0.11f),
        CoatTrim = new(0.95f, 0.91f, 0.83f),
        Trousers = new(0.19f, 0.23f, 0.34f),
        Shoes = new(0.36f, 0.22f, 0.13f),
        Gloves = new(0.13f, 0.42f, 0.27f),
        Scarf = new(0.95f, 0.70f, 0.18f),
        Tool = HeldTools.Shovel,
    };

    public static readonly Outfit MrsLindqvist = new()
    {
        Size = 0.92f,
        Girth = 1.08f,
        Hair = HairStyle.Bun,
        HairColor = new(0.84f, 0.84f, 0.86f),
        Coat = CoatStyle.LongCoat,
        CoatColor = new(0.45f, 0.27f, 0.55f),
        CoatTrim = new(0.90f, 0.86f, 0.92f),
        Gloves = new(0.85f, 0.35f, 0.45f),
        Scarf = new(0.85f, 0.35f, 0.45f),
        Tool = HeldTools.Shovel,
    };

    public static readonly Outfit MrOkafor = new()
    {
        Size = 1.04f,
        Skin = new(0.40f, 0.26f, 0.18f),
        HairColor = new(0.10f, 0.08f, 0.08f),
        FaceHair = FaceHair.Moustache,
        Hat = HatStyle.FlatCap,
        HatColor = new(0.52f, 0.36f, 0.20f),
        CoatColor = new(0.15f, 0.50f, 0.52f),
        CoatTrim = new(0.93f, 0.78f, 0.32f),
        Scarf = new(0.93f, 0.78f, 0.32f),
        Tool = HeldTools.Shovel,
    };

    /// <summary>The outfit of a neighbour by name; plain clothes for anybody not listed here.</summary>
    public static Outfit Of(string neighbour) => neighbour switch
    {
        "Mrs Lindqvist" => MrsLindqvist,
        "Mr Okafor" => MrOkafor,
        _ => Outfits.Plain(new(0.45f, 0.48f, 0.52f)),
    };
}
