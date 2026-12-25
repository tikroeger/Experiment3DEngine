using Sim;

// Not "Haunt", as the folder: that is a behaviour of the engine.
namespace NoticeToQuit;

/// <summary>What the three can do to things beyond the foundation's own verbs.</summary>
public static class HauntVerbs
{
    /// <summary>Takes something into the one free hand: a lamp, the mirror, a crate. What was in it is put down first.</summary>
    public const string Hold = "hold";
    /// <summary>Done to what one has in the hand: puts it down.</summary>
    public const string PutDown = "put_down";
    /// <summary>Clears the table or the dresser into a crate.</summary>
    public const string Pack = "pack";
    /// <summary>Puts a crate to the others by the front door.</summary>
    public const string Stack = "stack";
    /// <summary>Lights a lamp again that has gone out.</summary>
    public const string Relight = "relight";
    /// <summary>Goes through the coats on the stand.</summary>
    public const string LookThrough = "look_through";
    public const string Play = "play_piano";
    /// <summary>Reads what is open on the piano, or the card on the table.</summary>
    public const string Read = "read";
    /// <summary>Calls him by his name and lays the key on his table.</summary>
    public const string Settle = "settle";
    public const string Burn = "burn";
    public const string Leave = "leave";
}

/// <summary>State values of the game's own on things.</summary>
public static class HauntKeys
{
    public const string Name = "name", Label = "label";
    /// <summary>On a table or desk: the type of what lies on it, for drawing it; "" for nothing.</summary>
    public const string Shows = "shows";
    /// <summary>On the kitchen table: what is on it, see <see cref="Table"/>.</summary>
    public const string OnTable = "on_table";
    /// <summary>On the coat stand: how many coats hang there.</summary>
    public const string Coats = "coats";
    /// <summary>On the piano: somebody has turned the page.</summary>
    public const string Turned = "turned";
    /// <summary>On the pile by the door: how many crates; on the dresser: yes once it is empty.</summary>
    public const string Crates = "crates", Empty = "empty";
}

/// <summary>What the kitchen table can have on it.</summary>
public static class Table
{
    public const string China = "china", Bare = "bare", Laid = "laid";
}

/// <summary>The types of things there are in the house.</summary>
public static class HauntDefs
{
    public const string OilLamp = "oil_lamp", HandMirror = "hand_mirror", Crate = "china_crate", RentBook = "rent_book", RoomKey = "room_key",
        KitchenTable = "kitchen_table", Dresser = "dresser", Pile = "pile", CoatStand = "coat_stand", Piano = "piano", Hearth = "hearth",
        LodgerTable = "lodger_table", Door = "house_door", Desk = "desk", SideTable = "side_table";

    /// <summary>What needs the hand. Everything else that is carried goes into a pocket.</summary>
    public static bool NeedsHand(Entity e) => e.Def.Name is OilLamp or HandMirror or Crate;

    public static EntityDefTable Create()
    {
        var defs = EntityDefTable.CreateDefault();
        var t = new EntityDefTable();
        static IReadOnlyDictionary<string, EntityValue> Is(params (string Key, EntityValue Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value);
        static VerbDef Verb(string name, double seconds, int points) => new(name, seconds, points);

        t.Add(defs["door"] with { Name = Door, Verbs = [Verb(VerbNames.Open, 0.4, 1), Verb(VerbNames.Close, 0.4, 1), Verb(HauntVerbs.Leave, 1.5, 2)] });
        t.Add(defs["window"]);
        t.Add(defs["lamp"] with { LightRadius = 7, LightIntensity = 190, Verbs = [Verb(HauntVerbs.Relight, 1.2, 2)] });
        t.Add(new EntityDef(Hearth) { BlocksMovement = true, LightRadius = 7, LightIntensity = 210, Verbs = [Verb(HauntVerbs.Burn, 2, 3)] });

        // One hand each.
        VerbDef[] hold = [Verb(HauntVerbs.Hold, 0.6, 1), Verb(HauntVerbs.PutDown, 0.3, 1)];
        t.Add(new EntityDef(OilLamp) { Carriable = true, Weight = 1, LightRadius = 6, LightIntensity = 170, Verbs = hold, InitialState = Is((StateKeys.On, true)) });
        t.Add(new EntityDef(HandMirror) { Carriable = true, Weight = 1, Verbs = hold, Properties = Is((StateKeys.Reveals, "lodger")) });
        t.Add(new EntityDef(Crate) { Carriable = true, Weight = 6, Verbs = hold });
        // And pockets.
        VerbDef[] take = [Verb(VerbNames.Take, 0.6, 1)];
        t.Add(new EntityDef(RentBook) { Carriable = true, Weight = 0.3, Verbs = take });
        t.Add(new EntityDef(RoomKey) { Carriable = true, Weight = 0.1, Verbs = take });

        t.Add(new EntityDef(KitchenTable)
        {
            Size = new(2, 1, 2), BlocksMovement = true, InitialState = Is((HauntKeys.OnTable, Table.China)),
            Verbs = [Verb(HauntVerbs.Read, 1.5, 2), Verb(HauntVerbs.Pack, 6, 5)],
        });
        t.Add(new EntityDef(Dresser) { Size = new(2, 2, 1), BlocksMovement = true, Verbs = [Verb(HauntVerbs.Pack, 6, 5)] });
        t.Add(new EntityDef(Pile) { BlocksMovement = true, Verbs = [Verb(HauntVerbs.Stack, 0.8, 1)] });
        t.Add(new EntityDef(CoatStand) { BlocksMovement = true, Size = new(1, 2, 1), InitialState = Is((HauntKeys.Coats, 3)), Verbs = [Verb(HauntVerbs.LookThrough, 3, 3)] });
        t.Add(new EntityDef(Piano) { Size = new(2, 1, 1), BlocksMovement = true, Verbs = [Verb(HauntVerbs.Read, 1.5, 2), Verb(HauntVerbs.Play, 9, 7)] });
        t.Add(new EntityDef(LodgerTable) { BlocksMovement = true, Verbs = [Verb(HauntVerbs.Settle, 3, 4)] });
        t.Add(new EntityDef(Desk) { Size = new(2, 1, 1), BlocksMovement = true, Slots = 2 });
        t.Add(new EntityDef(SideTable) { BlocksMovement = true, Slots = 1 });

        t.Add(new EntityDef("wall_mirror") { FaceMounted = true, Size = new(1, 2, 1), Properties = Is((StateKeys.Mirror, true)) });
        foreach (string low in new[] { "stove", "sink", "armchair", "chair", "shrub" }) t.Add(new EntityDef(low) { BlocksMovement = true });
        foreach (string tall in new[] { "clock", "bookcase" }) t.Add(new EntityDef(tall) { Size = new(1, 2, 1), BlocksMovement = true, BlocksSight = true });
        t.Add(new EntityDef("bed") { Size = new(1, 1, 2), BlocksMovement = true });
        return t;
    }
}
