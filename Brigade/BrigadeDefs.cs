using Sim;

namespace Brigade;

/// <summary>State values of the game's own on entities.</summary>
public static class BrigadeKeys
{
    public const string Name = "name", Label = "label";
    /// <summary>On a door, window or skylight: broken open, it can never be shut again.</summary>
    public const string Broken = "broken";
    /// <summary>On a door: what a hand on it told last: "cold", "warm" or "hot"; and when, in ticks.</summary>
    public const string Felt = "felt", FeltAt = "felt_at";
}

/// <summary>
/// What the houses are built of and what stands in them. The pace of a fire is here and nowhere
/// else: how soon something catches, how long it lasts, how much it smokes. The numbers were found by
/// letting houses burn without anybody in them, see "Hold the Stairs" in DESIGN.md.
/// </summary>
public static class BrigadeDefs
{
    public const string FlatDoor = "flat_door", RoomDoor = "room_door", FrontDoor = "front_door", Window = "house_window", Skylight = "skylight";

    /// <summary>
    /// Old boards on beams, plastered below. The plaster keeps flames off them for minutes; when it gives, BrigadeGame.Smoulder
    /// lights them, and a good minute later there is a hole.
    /// </summary>
    private static readonly Flammability Boards = new(900) { BurnsThrough = 60, OutC = -50, BurnRate = 2, CatchSteps = 1700, HeatStepC = 4, FlameC = 650, Ash = "ash", UnitsPerAsh = 12, Gives = [new("smoke", 44)] };
    /// <summary>Lath and plaster: the walls inside a flat.</summary>
    private static readonly Flammability Lath = new(900) { BurnsThrough = 60, OutC = -50, BurnRate = 2, CatchSteps = 500, HeatStepC = 8, FlameC = 600, Gives = [new("smoke", 36)] };
    /// <summary>Stairs worn dry by a hundred years of boots.</summary>
    private static readonly Flammability Treads = new(600) { OutC = -50, BurnRate = 1, CatchSteps = 400, HeatStepC = 12, FlameC = 700, Ash = "ash", UnitsPerAsh = 12, Gives = [new("smoke", 20)] };
    private static readonly Flammability Rafters = new(600) { OutC = -50, BurnRate = 2, CatchSteps = 200, HeatStepC = 6, FlameC = 700, Gives = [new("smoke", 24)] };
    /// <summary>Beds, sofas, wardrobes: what a room fire lives on.</summary>
    private static readonly Flammability Furniture = new(240) { OutC = -50, BurnRate = 1, CatchSteps = 300, HeatStepC = 85, FlameC = 750, LightRadius = 7, LightIntensity = 230, Gives = [new("smoke", 430)] };
    private static readonly Flammability DoorWood = new(480) { BurnsThrough = 60, OutC = -50, BurnRate = 1, CatchSteps = 250, HeatStepC = 6, FlameC = 650, Gives = [new("smoke", 40)] };

    public static MaterialTable Materials()
    {
        var t = MaterialTables.With(MaterialTables.CreateFlammable(), d => d.Name switch
        {
            // Hangs in the rooms, thins slowly, and is soon gone in the open.
            "smoke" => d with { Buoyancy = 70, Dissipation = 4 },
            "steam" => d with { Decay = 3 },
            // On dark boards at night.
            "water" => d with { R = 0.10f, G = 0.17f, B = 0.26f, Shallow = (0.17f, 0.24f, 0.32f) },
            _ => d,
        });
        t.Add(new("masonry", MaterialKind.Solid, 0.46f, 0.27f, 0.23f) { Conductivity = 0 });
        t.Add(new("cellar", MaterialKind.Solid, 0.36f, 0.34f, 0.34f) { Conductivity = 0 });
        t.Add(new("lawn", MaterialKind.Solid, 0.17f, 0.25f, 0.17f) { Drain = 3 });
        t.Add(new("cobbles", MaterialKind.Solid, 0.20f, 0.21f, 0.24f) { Drain = 3 });
        t.Add(new("pavement", MaterialKind.Solid, 0.36f, 0.36f, 0.39f) { Drain = 3 });
        t.Add(new("boards", MaterialKind.Solid, 0.50f, 0.36f, 0.24f) { Conductivity = 1, Insulation = 20, HitPoints = 60, Span = 3, Burn = Boards });
        t.Add(new("lath", MaterialKind.Solid, 0.70f, 0.66f, 0.56f) { Conductivity = 1, Insulation = 20, HitPoints = 40, Span = 4, Burn = Lath });
        t.Add(new("treads", MaterialKind.Solid, 0.42f, 0.29f, 0.19f) { Conductivity = 0, HitPoints = 80, Span = 8, Burn = Treads });
        t.Add(new("rafters", MaterialKind.Solid, 0.27f, 0.28f, 0.33f) { Conductivity = 0, HitPoints = 40, Span = 6, Burn = Rafters });
        return t;
    }

    public static EntityDefTable Entities()
    {
        var t = EntityDefTable.CreateDefault();
        VerbDef[] openAndShut = [new(VerbNames.Open, 0.4), new(VerbNames.Close, 0.4), new(VerbNames.Unlock, 0.6)];
        // A shut door leaks a little smoke under its edge; it burns through in three to four minutes.
        t.Add(t["door"] with { Name = FlatDoor, GasPassage = 3, HeatConductivity = 0, Burn = DoorWood, FuelUnits = 165, Verbs = openAndShut });
        t.Add(t["door"] with { Name = RoomDoor, GasPassage = 6, HeatConductivity = 0, Burn = DoorWood, FuelUnits = 100, Verbs = openAndShut });
        t.Add(t["door"] with { Name = FrontDoor, GasPassage = 3, HeatConductivity = 0, Burn = DoorWood, FuelUnits = 165, Verbs = openAndShut });
        t.Add(t["window"] with { Name = Window, Openable = true, PassableWhenOpen = true, HeatConductivity = 2, SoundLoss = 2, Verbs = openAndShut });
        t.Add(new EntityDef(Skylight) { FaceMounted = true, BlocksMovement = true, Openable = true, PassableWhenOpen = true, GasPassage = 0, HeatConductivity = 2 });

        void Piece(string name, int fuel, Int3? size = null) =>
            t.Add(new EntityDef(name) { Size = size ?? new(1, 1, 1), BlocksMovement = true, Burn = Furniture, FuelUnits = fuel });
        Piece("bed", 230, new(1, 1, 2));
        Piece("cot", 130);
        Piece("wardrobe", 260, new(1, 2, 1));
        Piece("sofa", 220, new(2, 1, 1));
        Piece("dresser", 200);
        Piece("kitchen_table", 180);
        Piece("cupboard", 220);
        Piece("parlour_table", 140);
        Piece("stove", 240); // what stands on it and beside it: iron does not burn

        t.Add(new EntityDef("fire_engine") { Size = new(2, 2, 4), BlocksMovement = true, LightRadius = 6, LightIntensity = 170 });
        t.Add(new EntityDef("hydrant") { BlocksMovement = true });
        t.Add(new EntityDef("street_lamp") { BlocksMovement = true, LightRadius = 9, LightIntensity = 200 });
        return t;
    }
}
