using Godot;

public enum HairStyle { None, Short, Bob, Bun }
public enum HatStyle { None, Bobble, FlatCap, Fedora, Cloche }
public enum CoatStyle { Jacket, LongCoat }
public enum FaceHair { None, Moustache, Beard }

/// <summary>Everything that makes one character look different from another. Pure data; <see cref="CharacterModel"/> draws it.</summary>
public sealed record Outfit
{
    /// <summary>Overall size; 1 is a 1.7 m tall adult.</summary>
    public float Size { get; init; } = 1f;
    /// <summary>Body width; around 0.85 is slim, 1.2 stout.</summary>
    public float Girth { get; init; } = 1f;

    public Color Skin { get; init; } = new(0.93f, 0.74f, 0.61f);
    public HairStyle Hair { get; init; } = HairStyle.Short;
    public Color HairColor { get; init; } = new(0.30f, 0.20f, 0.14f);
    public FaceHair FaceHair { get; init; }

    public HatStyle Hat { get; init; }
    public Color HatColor { get; init; } = new(0.35f, 0.30f, 0.26f);
    /// <summary>Hat band, cuff and bobble.</summary>
    public Color HatTrim { get; init; } = new(0.93f, 0.90f, 0.83f);

    public CoatStyle Coat { get; init; }
    public Color CoatColor { get; init; } = new(0.45f, 0.48f, 0.52f);
    /// <summary>Collar, cuffs, hem or belt.</summary>
    public Color CoatTrim { get; init; } = new(0.28f, 0.27f, 0.28f);

    public Color Trousers { get; init; } = new(0.26f, 0.28f, 0.34f);
    public Color Shoes { get; init; } = new(0.26f, 0.18f, 0.13f);
    /// <summary>Null means bare hands.</summary>
    public Color? Gloves { get; init; }

    /// <summary>Null means no scarf.</summary>
    public Color? Scarf { get; init; }
    public Color ScarfStripe { get; init; } = new(0.93f, 0.90f, 0.83f);

    /// <summary>What is carried; null for empty hands. See <see cref="HeldTools"/>.</summary>
    public HeldTool? Tool { get; init; }
}

/// <summary>Ready-made outfits.</summary>
public static class Outfits
{
    /// <summary>For characters without an outfit of their own: ordinary clothes with a coat in the given colour.</summary>
    public static Outfit Plain(Color coat) => new() { CoatColor = coat, CoatTrim = coat.Darkened(0.35f) };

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

    public static readonly Outfit Explorer = new()
    {
        Girth = 0.94f,
        Skin = new(0.72f, 0.49f, 0.35f),
        Hair = HairStyle.Bun,
        HairColor = new(0.13f, 0.09f, 0.08f),
        Hat = HatStyle.Fedora,
        HatColor = new(0.50f, 0.34f, 0.20f),
        HatTrim = new(0.22f, 0.14f, 0.10f),
        CoatColor = new(0.80f, 0.34f, 0.24f),
        CoatTrim = new(0.36f, 0.22f, 0.14f),
        Trousers = new(0.72f, 0.62f, 0.44f),
        Tool = HeldTools.Torch,
    };

    public static readonly Outfit Watchman = new()
    {
        Size = 1.05f,
        Girth = 1.18f,
        Hair = HairStyle.Short,
        HairColor = new(0.62f, 0.60f, 0.58f),
        FaceHair = FaceHair.Moustache,
        Hat = HatStyle.FlatCap,
        HatColor = new(0.30f, 0.32f, 0.38f),
        Coat = CoatStyle.LongCoat,
        CoatColor = new(0.20f, 0.38f, 0.66f),
        CoatTrim = new(0.13f, 0.17f, 0.27f),
        Trousers = new(0.23f, 0.23f, 0.27f),
        Tool = HeldTools.Lantern,
    };

    public static readonly Outfit Reporter = new()
    {
        Size = 0.93f,
        Girth = 0.88f,
        Skin = new(0.97f, 0.81f, 0.70f),
        Hair = HairStyle.Bob,
        HairColor = new(0.74f, 0.33f, 0.13f),
        Hat = HatStyle.Cloche,
        HatColor = new(0.93f, 0.82f, 0.55f),
        HatTrim = new(0.26f, 0.42f, 0.26f),
        CoatColor = new(0.36f, 0.62f, 0.34f),
        CoatTrim = new(0.22f, 0.38f, 0.23f),
        Trousers = new(0.40f, 0.27f, 0.36f),
        Scarf = new(0.95f, 0.76f, 0.28f),
        ScarfStripe = new(0.88f, 0.48f, 0.22f),
    };
}
