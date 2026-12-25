using Sim;

namespace Tomb;

/// <summary>What the two can do to things beyond the foundation's own verbs.</summary>
public static class TombVerbs
{
    /// <summary>Puts something of the right weight in the place of what lies on a scale, in one go.</summary>
    public const string Swap = "swap";
    /// <summary>Sets something heavy down on a floor plate (the "with" of the interaction).</summary>
    public const string Weigh = "weigh";
    /// <summary>Lifts a shut gate with the shoulder. For the strong, and not quick.</summary>
    public const string Heave = "heave";
    /// <summary>Done to the camel: the end of the day, with what is on its back.</summary>
    public const string Depart = "depart";
}

/// <summary>State values of the game's own on things.</summary>
public static class TombKeys
{
    public const string Name = "name", Label = "label";
    /// <summary>On loot: what it adds to the score.</summary>
    public const string Worth = "worth";
    /// <summary>On a floor plate: the kilograms its strokes say, for the player to read.</summary>
    public const string Limit = "limit";
}

/// <summary>The types of things there are in the tomb and before it.</summary>
public static class TombDefs
{
    public const string Camel = "camel", Slab = "slab", Gate = "stone_gate", LowGate = "low_gate", Plate = "weight_plate", LooseSlab = "loose_slab",
        Pedestal = "pedestal", Shelf = "shelf", Lever = "lever", Coffer = "coffer", Blade = "blade", Dart = "dart", Boulder = "boulder",
        Sandbag = "sandbag", Block = "block",
        Heart = "heart", Mask = "mask", Cat = "cat", Sistrum = "sistrum", Jar = "jar", GoldBar = "gold_bar", Amulet = "amulet";

    /// <summary>Everything there is to carry home, with what it weighs in kg and what it is worth.</summary>
    public static readonly IReadOnlyList<(string Type, double Weight, int Worth)> Loot =
        [(Heart, 14, 1000), (Mask, 18, 600), (Cat, 8, 350), (GoldBar, 20, 300), (Sistrum, 2, 250), (Amulet, 1, 200), (Jar, 6, 150)];

    public static EntityDefTable Create()
    {
        var t = EntityDefTable.CreateDefault();
        VerbDef[] take = [new(VerbNames.Take, 0.5, 2)];
        foreach (var (type, weight, worth) in Loot)
            t.Add(new EntityDef(type) { Carriable = true, Weight = weight, Verbs = take, Properties = new Dictionary<string, EntityValue> { [TombKeys.Worth] = worth } });
        t.Add(new EntityDef(Sandbag) { Carriable = true, Weight = 12, Verbs = take });
        t.Add(new EntityDef(Block) { Carriable = true, Weight = 60, BlocksMovement = true, Verbs = [new(VerbNames.Take, 1.5, 4)] });

        // What feels a weight. How much is in the level ("senses"), since every one is set differently.
        VerbDef[] onto = [new(TombVerbs.Swap, 1.2, 3), new(VerbNames.Put, 0.6, 2)];
        t.Add(new EntityDef(Plate) { Senses = new SenseRules { Weight = 60 }, Verbs = [new(TombVerbs.Weigh, 1, 3)] });
        t.Add(new EntityDef(LooseSlab) { Senses = new SenseRules { Weight = 20 }, Verbs = [new(VerbNames.Disarm, 3, 5)] });
        t.Add(new EntityDef(Pedestal) { BlocksMovement = true, Slots = 4, Senses = new SenseRules { Weight = 1, People = false }, Verbs = onto });
        t.Add(new EntityDef(Shelf) { Size = new(2, 1, 1), BlocksMovement = true, Slots = 6, Senses = new SenseRules { Weight = 1, People = false }, Verbs = onto });

        var gate = new EntityDef(Gate) { FaceMounted = true, Size = new(2, 2, 1), BlocksMovement = true, BlocksSight = true, SoundLoss = 12, Openable = true, PassableWhenOpen = true };
        t.Add(gate);
        t.Add(gate with { Name = Slab });
        t.Add(gate with { Name = LowGate, Size = new(1, 2, 1), Verbs = [new(TombVerbs.Heave, 10, 12)] });
        t.Add(new EntityDef(Lever) { FaceMounted = true, Verbs = [new(VerbNames.Toggle, 0.5, 2)] });
        t.Add(new EntityDef(Coffer) { BlocksMovement = true, Openable = true, Slots = 4, Verbs = [new(VerbNames.Open, 0.8, 2)] });
        t.Add(new EntityDef(Camel) { Size = new(1, 2, 2), BlocksMovement = true, Slots = 40, Verbs = [new(TombVerbs.Depart, 1, 2)] });

        t.Add(new EntityDef(Dart)
        {
            FaceMounted = true, Carriable = true, Weight = 0.2, // They stay in the wall: nobody goes home with an armful of darts.
            Flies = new FlightRules { Gravity = 0, Bounce = 0, SticksFrom = 10, Noise = 5 },
        });
        t.Add(new EntityDef(Boulder)
        {
            Size = new(2, 2, 2), BlocksMovement = true, BlocksSight = true, Weight = 9000,
            Rolls = new RollRules { Friction = 40, TopSpeed = 4200 }, // about as fast as Nessa runs with the Heart in her arms
        });
        t.Add(new EntityDef(Blade) { Size = new(2, 1, 1), StopsThrown = false });

        // Furniture: in the way or on a wall, and nothing to do with it.
        t.Add(new EntityDef("dart_mouth") { FaceMounted = true });
        t.Add(new EntityDef("torch") { FaceMounted = true, LightRadius = 8, LightIntensity = 215 });
        t.Add(new EntityDef("skeleton"));
        t.Add(new EntityDef("brazier") { BlocksMovement = true, LightRadius = 9, LightIntensity = 235 });
        t.Add(new EntityDef("campfire") { BlocksMovement = true, LightRadius = 8, LightIntensity = 220 });
        foreach (string low in new[] { "urn", "canopic" }) t.Add(new EntityDef(low) { BlocksMovement = true });
        t.Add(new EntityDef("altar") { Size = new(2, 1, 1), BlocksMovement = true });
        t.Add(new EntityDef("tent") { Size = new(3, 2, 3), BlocksMovement = true, BlocksSight = true });
        t.Add(new EntityDef("sarcophagus") { Size = new(2, 1, 3), BlocksMovement = true });
        t.Add(new EntityDef("column") { Size = new(1, 3, 1), BlocksMovement = true, BlocksSight = true });
        foreach (string tall in new[] { "obelisk", "palm" }) t.Add(new EntityDef(tall) { Size = new(1, 3, 1), BlocksMovement = true });
        t.Add(new EntityDef("guardian") { Size = new(1, 2, 1), BlocksMovement = true });
        return t;
    }
}
