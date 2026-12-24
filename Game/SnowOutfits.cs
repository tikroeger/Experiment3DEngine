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
}
