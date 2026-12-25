using Sim;

namespace Heist;

/// <summary>What the crew can do to things beyond the foundation's own verbs.</summary>
public static class HeistVerbs
{
    /// <summary>
    /// Gets past a lock without a key, each in their own way: those who have learnt it pick it, which takes a while but
    /// hardly makes a sound; those who are strong enough break the lock or the pane, quick and loud.
    /// </summary>
    public const string BreakIn = "break_in";
    /// <summary>What it was called when these were two verbs, picking and breaking.</summary>
    internal const string OldPick = "pick", OldForce = "force";
    /// <summary>Throws the lever of the fuse box. For those who know about electrics.</summary>
    public const string Wire = "wire";
    /// <summary>Done to a carried coin: throws it at the spot the game was told, see <see cref="HeistGame.OrderThrow"/>.</summary>
    public const string Throw = "throw";
    /// <summary>Done to the van with the crown in it: the end of the evening, for better or worse.</summary>
    public const string DriveOff = "drive_off";
}

/// <summary>State values of the game's own on entities.</summary>
public static class HeistKeys
{
    public const string Name = "name", Label = "label", Circuit = "circuit";
    /// <summary>On a door or case: broken open, it can neither be shut nor locked again.</summary>
    public const string Broken = "broken";
    /// <summary>On a case or plinth: the type of what it shows, for drawing it; "" when empty.</summary>
    public const string Shows = "shows";
    /// <summary>A guard has found it open, dark or empty, and the alarm has risen for it.</summary>
    public const string Noted = "noted";
    /// <summary>On loot: what it adds to the score.</summary>
    public const string Worth = "worth";
}

/// <summary>The types of things there are in the museum.</summary>
public static class HeistDefs
{
    public const string Door = "museum_door", SteelDoor = "steel_door", Case = "display_case", Plinth = "plinth", Desk = "guard_desk",
        FuseBox = "fuse_box", Van = "van", Coin = "coin", Crown = "crown", Opal = "opal", Idol = "idol", Bust = "bust";

    /// <summary>What it takes to pick a lock.</summary>
    internal static readonly WorkCost Picking = new(4, 6);

    public static EntityDefTable Create()
    {
        var t = EntityDefTable.CreateDefault();
        static IReadOnlyDictionary<string, EntityValue> Is(params (string Key, EntityValue Value)[] values) =>
            values.ToDictionary(v => v.Key, v => v.Value);

        var openAndShut = new VerbDef[] { new(VerbNames.Open, 0.4, 1), new(VerbNames.Close, 0.4, 1), new(VerbNames.Unlock, 0.6, 1) };
        var breakIn = new VerbDef(HeistVerbs.BreakIn, Picking.Seconds, Picking.ActionPoints); // for whoever picks it; see HeistGame.SetTerms
        t.Add(t["door"] with { Name = Door, Verbs = [.. openAndShut, breakIn] });
        t.Add(t["door"] with { Name = SteelDoor, SoundLoss = 10, Verbs = openAndShut });

        // Lamps hang out of reach; the switches work them.
        t.Add(t["lamp"] with { Name = "ceiling_lamp", LightRadius = 9, LightIntensity = 225, Verbs = [] });
        t.Add(t["lamp"] with { Name = "night_lamp", LightRadius = 7, LightIntensity = 150, Verbs = [] });
        t.Add(new EntityDef("street_lamp") { BlocksMovement = true, LightRadius = 8, LightIntensity = 210 });
        t.Add(new EntityDef(FuseBox) { FaceMounted = true, Verbs = [new(HeistVerbs.Wire, 2, 3)] });

        t.Add(new EntityDef(Case) { BlocksMovement = true, Openable = true, Slots = 1, Verbs = [.. openAndShut, breakIn] });
        t.Add(new EntityDef(Plinth) { BlocksMovement = true, Slots = 1 });
        t.Add(new EntityDef(Desk) { Size = new(2, 1, 1), BlocksMovement = true, Slots = 4 });
        t.Add(new EntityDef(Van) { Size = new(2, 2, 4), BlocksMovement = true, BlocksSight = true, Slots = 8, Verbs = [new(HeistVerbs.DriveOff, 1, 2)] });

        VerbDef[] take = [new(VerbNames.Take, 0.5, 2)];
        t.Add(new EntityDef(Crown) { Carriable = true, Weight = 4, Verbs = take, Properties = Is((HeistKeys.Worth, 1000)) });
        t.Add(new EntityDef(Opal) { Carriable = true, Weight = 1, Verbs = take, Properties = Is((HeistKeys.Worth, 300)) });
        t.Add(new EntityDef(Idol) { Carriable = true, Weight = 3, Verbs = take, Properties = Is((HeistKeys.Worth, 350)) });
        t.Add(new EntityDef(Bust) { Carriable = true, Weight = 16, Verbs = [new(VerbNames.Take, 1.2, 4)], Properties = Is((HeistKeys.Worth, 500)) });
        t.Add(new EntityDef(Coin) { Carriable = true, Weight = 0.01, Verbs = [new(VerbNames.Take, 0.3, 1), new(HeistVerbs.Throw, 0.4, 2)] });

        // Furniture: in the way, and nothing to do with it.
        foreach (string low in new[] { "bench", "vase", "workbench", "crate", "study_desk" }) t.Add(new EntityDef(low) { BlocksMovement = true });
        foreach (string tall in new[] { "statue", "armour", "bookcase" }) t.Add(new EntityDef(tall) { Size = new(1, 2, 1), BlocksMovement = true, BlocksSight = true });
        t.Add(new EntityDef("painting") { FaceMounted = true });
        return t;
    }
}
