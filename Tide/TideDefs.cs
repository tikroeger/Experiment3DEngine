using Sim;

namespace Tide;

/// <summary>What people can do to things beyond the foundation's own verbs.</summary>
public static class TideVerbs
{
    /// <summary>Lights a lamp that has oil.</summary>
    public const string Light = "light";
    public const string Douse = "douse";
    /// <summary>Pours one flask of the party's oil into a lamp.</summary>
    public const string Fill = "fill";
    /// <summary>Puts something carried down where one stands.</summary>
    public const string SetDown = "set_down";
    /// <summary>Looks at a clue: reads it, forces it open, keeps looking at it.</summary>
    public const string Study = "study";
    /// <summary>Done to a place where the tide can be bound: names somebody, holding the thing. One verb for each of the four.</summary>
    public const string NameOne = "name_";
    /// <summary>Goes through a piece of furniture.</summary>
    public const string Search = "search";
    /// <summary>Puts a shoulder to a jammed door.</summary>
    public const string Force = "force";
    /// <summary>Fires the flare on the roof.</summary>
    public const string Flare = "flare";
}

/// <summary>State values of the game's own on entities.</summary>
public static class TideKeys
{
    public const string Name = "name", Label = "label";
    /// <summary>On a door: it is broken and can no longer be shut; it is jammed and must be forced; how often the Drowned have beaten on it.</summary>
    public const string Broken = "broken", Jammed = "jammed", Blows = "blows";
    /// <summary>On a door, 0 to 2: holds, groans, about to give.</summary>
    public const string Strain = "strain";
    /// <summary>On a door: how much higher the water may stand on one side than on the other, in centimetres.</summary>
    public const string Holds = "holds";
    /// <summary>On furniture: it can be searched, it has been, and what is in it ("clue_3", "oil", "dressing", "brandy").</summary>
    public const string Search = "search", Searched = "searched", Hides = "hides";
    /// <summary>On a lamp: seconds of light left in it.</summary>
    public const string Oil = "oil";
    /// <summary>On a clue: its <see cref="Clue.Id"/>; how it looks; whether it has been understood; whether the water has it.</summary>
    public const string Clue = "clue", Look = "look", Known = "known", Lost = "lost";
    /// <summary>On a clue: the lid is off or the drawer open, for drawing it.</summary>
    public const string Tried = "tried";
    /// <summary>On a thing or a place: which of the four it is.</summary>
    public const string Which = "which";
}

/// <summary>The types of things there are in Tern House.</summary>
public static class TideDefs
{
    public const string Door = "oak_door", GlassDoor = "glass_door", Lantern = "lantern", WallLamp = "wall_lamp", OilCan = "oil_can", Clue = "clue", Relic = "relic",
        Place = "binding_place", FlareBox = "flare_box";

    /// <summary>What a lantern and a wall lamp hold, in seconds of light.</summary>
    public const int LanternHolds = 240, WallLampHolds = 300;

    public static EntityDefTable Create()
    {
        var t = EntityDefTable.CreateDefault();
        static IReadOnlyDictionary<string, EntityValue> Is(params (string Key, EntityValue Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value);

        VerbDef[] door = [new(VerbNames.Open, 0.5, 1), new(VerbNames.Close, 0.5, 1), new(TideVerbs.Force, 4, 6)];
        t.Add(t["door"] with { Name = Door, Verbs = door, Properties = Is((TideKeys.Holds, 140)) });
        t.Add(t["door"] with { Name = GlassDoor, Verbs = door, BlocksSight = false, SoundLoss = 3, Properties = Is((TideKeys.Holds, 70)) });

        VerbDef[] lamp = [new(TideVerbs.Light, 0.8, 2), new(TideVerbs.Douse, 0.3, 1), new(TideVerbs.Fill, 1.5, 3)];
        t.Add(new EntityDef(Lantern)
        {
            Carriable = true, Weight = 1, LightRadius = 7, LightIntensity = 255, InitialState = Is((StateKeys.On, false)),
            Verbs = [new(VerbNames.Take, 0.4, 1), new(TideVerbs.SetDown, 0.3, 1), .. lamp],
        });
        t.Add(new EntityDef(WallLamp) { FaceMounted = true, LightRadius = 8, LightIntensity = 255, InitialState = Is((StateKeys.On, false)), Verbs = lamp });
        t.Add(new EntityDef(OilCan) { Verbs = [new(VerbNames.Take, 0.8, 2)] });

        t.Add(new EntityDef(Clue) { Verbs = [new(TideVerbs.Study, 10, 6)] });
        t.Add(new EntityDef(Relic) { Carriable = true, Weight = 1, Verbs = [new(VerbNames.Take, 0.5, 2), new(TideVerbs.SetDown, 0.3, 1)] });
        t.Add(new EntityDef(Place) { BlocksMovement = true, Verbs = [.. Enumerable.Range(0, 4).Select(i => new VerbDef(TideVerbs.NameOne + i, 10, 8))] });
        t.Add(new EntityDef(FlareBox) { BlocksMovement = true, Verbs = [new(TideVerbs.Flare, 2, 4)] });

        // Furniture: in the way, and some of it worth going through.
        VerbDef[] search = [new(TideVerbs.Search, 15, 6)];
        foreach (string low in new[] { "armchair", "crate", "barrel", "bed", "easel", "plant_pot", "lectern", "globe", "stove", "small_table", "rocking_horse", "candle_stand" })
            t.Add(new EntityDef(low) { BlocksMovement = true, Verbs = search });
        foreach (string wide in new[] { "study_desk", "long_table", "rowing_boat", "pew" }) t.Add(new EntityDef(wide) { Size = new(2, 1, 1), BlocksMovement = true, Verbs = search });
        foreach (string tall in new[] { "bookcase", "clock", "wine_rack", "wardrobe" }) t.Add(new EntityDef(tall) { Size = new(1, 2, 1), BlocksMovement = true, BlocksSight = true, Verbs = search });
        t.Add(new EntityDef("great_lamp") { Size = new(1, 2, 1), BlocksMovement = true });
        t.Add(new EntityDef("painting") { FaceMounted = true });
        // The sea goes on beyond the edge of the world; without something there it would run over it for ever.
        t.Add(new EntityDef("sea_edge_x") { FaceMounted = true, BlocksMovement = true, Size = new(42, 14, 1) });
        t.Add(new EntityDef("sea_edge_z") { FaceMounted = true, BlocksMovement = true, Size = new(41, 14, 1) });
        return t;
    }
}
