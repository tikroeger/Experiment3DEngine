using Sim;

namespace Heist;

/// <summary>Names of the verbs the heist adds to the foundation's.</summary>
public static class HeistVerbs
{
    /// <summary>Work a lock open without its key: slow and noisy, and only for somebody who knows how.</summary>
    public const string Pick = "pick";
    /// <summary>Flip a light switch: every lamp on its circuit goes off (or on again).</summary>
    public const string Switch = "switch";
    /// <summary>Throw a carried coin at the cell the thrower chose; it lands with a noise.</summary>
    public const string Throw = "throw";
}

/// <summary>
/// The fixed level of the heist: a small museum of two storeys at night, standing in its
/// grounds. A hall with the staircase runs through the middle; left and right of it are a
/// store room and a gallery, and the guard room and a second gallery. Upstairs the landing
/// leads to the locked strongroom with the display case, and to an office.
///
/// Everything a rule or a bot needs to find again carries a "tag" in its state, so that it
/// can be looked up after a save was loaded (see <see cref="HeistGame.Find"/>).
/// </summary>
public static class HeistLevel
{
    public const int SizeX = 40, SizeZ = 30;
    /// <summary>The building, inclusive.</summary>
    public const int X0 = 6, X1 = 33, Z0 = 6, Z1 = 23;
    /// <summary>The hall between the two wings, inclusive, and the wall across each wing.</summary>
    public const int HallX0 = 17, HallX1 = 22, CrossZ = 13;
    public const int GroundY = 1, UpperY = 4, RoofY = 7;
    /// <summary>The staircase: half-metre steps going north along the hall's west wall.</summary>
    public const int StairX = 17, StairZ0 = 17, StairSteps = 6;

    public const string DoorDef = "heist.door", CaseDef = "heist.case", DeskDef = "heist.desk", ArtefactDef = "heist.artefact";
    public const string CoinDef = "heist.coin", LampDef = "heist.lamp", SwitchDef = "heist.switch";

    /// <summary>State values of the level's own.</summary>
    public const string Tag = "tag", Circuit = "circuit";

    public const string ServiceDoor = "door.service", StorageDoor = "door.storage", GuardDoor = "door.guard";
    public const string VaultDoor = "door.vault", OfficeDoor = "door.office";
    public const string Desk = "desk", VaultKey = "key.vault", Case = "case", Artefact = "artefact";
    public const string HallSwitch = "switch.hall", GuardSwitch = "switch.guard", VaultSwitch = "switch.vault";
    public const string HallCircuit = "hall", GuardCircuit = "guard", VaultCircuit = "vault", OfficeCircuit = "office";

    /// <summary>Light everywhere at night, out of 255.</summary>
    public const byte NightLight = 12;

    /// <summary>Where the party comes over the wall, one cell each.</summary>
    public static readonly Int3[] Entry = { new(9, 1, 2), new(10, 1, 2), new(11, 1, 2) };
    /// <summary>A cell to aim for in the exit zone, one each.</summary>
    public static readonly Int3[] Exit = { new(35, 1, 2), new(36, 1, 2), new(37, 1, 2) };
    /// <summary>Where somebody who was caught is kept: fenced cells nobody can walk into, one each.</summary>
    public static readonly Int3[] Pens = { new(2, 1, 27), new(4, 1, 27), new(6, 1, 27) };

    /// <summary>The top of the stairs, in front of the strongroom door.</summary>
    public static readonly Int3 StairTop = new(StairX, UpperY, StairZ0 + StairSteps - 1);
    public static readonly Int3 StairFoot = new(StairX, GroundY, StairZ0 - 1);

    /// <summary>Standing here, by the getaway van, a character has left.</summary>
    public static bool IsExit(Int3 c) => c.Y == GroundY && c.X >= 34 && c.X <= 38 && c.Z >= 1 && c.Z <= 4;

    public static bool IsInside(Int3 c) => c.X >= X0 && c.X <= X1 && c.Z >= Z0 && c.Z <= Z1 && c.Y >= GroundY && c.Y < RoofY;

    /// <summary>The strongroom upstairs.</summary>
    public static bool IsVault(Int3 c) => c.Y >= UpperY && c.Y < RoofY && c.X >= X0 && c.X < HallX0 && c.Z >= CrossZ && c.Z <= Z1;

    /// <summary>The store room on the ground floor, whose key nobody has.</summary>
    public static bool IsStorage(Int3 c) => c.Y >= GroundY && c.Y < UpperY && c.X >= X0 && c.X < HallX0 && c.Z >= Z0 && c.Z < CrossZ;

    public static MaterialTable CreateMaterials()
    {
        var t = MaterialTable.CreateDefault();
        t.Add(new("marble", MaterialKind.Solid, 0.82f, 0.80f, 0.76f));
        t.Add(new("plaster", MaterialKind.Solid, 0.70f, 0.66f, 0.58f));
        t.Add(new("railing", MaterialKind.Solid, 0.25f, 0.25f, 0.28f));
        return t;
    }

    public static EntityDefTable CreateEntityDefs()
    {
        var t = EntityDefTable.CreateDefault();
        var door = t["door"];
        t.Add(door with
        {
            Name = DoorDef,
            Verbs = door.Verbs.Append(new VerbDef(HeistVerbs.Pick, 4.0, 8)).ToArray(),
        });
        t.Add(new EntityDef(CaseDef)
        {
            BlocksMovement = true, Openable = true, Slots = 1, Capacity = 20,
            Verbs = new VerbDef[]
            {
                new(VerbNames.Open, 0.5, 1), new(VerbNames.Close, 0.5, 1),
                new(VerbNames.Lock, 0.8, 2), new(VerbNames.Unlock, 0.8, 2),
                new(HeistVerbs.Pick, 5.0, 10),
            },
        });
        t.Add(new EntityDef(DeskDef) { BlocksMovement = true, Slots = 4, Capacity = 10 });
        t.Add(new EntityDef(ArtefactDef)
        {
            Carriable = true, Weight = 12,
            Verbs = new VerbDef[] { new(VerbNames.Take, 0.6, 2) },
        });
        t.Add(new EntityDef(CoinDef)
        {
            Carriable = true, Weight = 0.05,
            Verbs = new VerbDef[] { new(HeistVerbs.Throw, 0.5, 3), new(VerbNames.Take, 0.3, 1) },
        });
        t.Add(new EntityDef(LampDef)
        {
            FaceMounted = true, LightRadius = 10, LightIntensity = 230,
            InitialState = new Dictionary<string, EntityValue> { [StateKeys.On] = true },
        });
        t.Add(new EntityDef(SwitchDef)
        {
            FaceMounted = true,
            InitialState = new Dictionary<string, EntityValue> { [StateKeys.On] = true },
            Verbs = new VerbDef[] { new(HeistVerbs.Switch, 0.3, 1) },
        });
        return t;
    }

    /// <summary>An empty world with the heist's tables: what a save is loaded into.</summary>
    public static World CreateEmpty() => new(CreateMaterials(), CreateEntityDefs());

    public static World Create()
    {
        var w = CreateEmpty();
        var m = w.Materials;
        ushort grass = m.Id("grass"), brick = m.Id("brick"), roof = m.Id("roof"), wood = m.Id("wood");
        ushort marble = m.Id("marble"), plaster = m.Id("plaster"), railing = m.Id("railing");

        w.SetSolidBox(new(0, 0, 0), new(SizeX - 1, 0, SizeZ - 1), grass);
        w.SetSolidBox(new(X0, 0, Z0), new(X1, 0, Z1), marble);

        for (int y = GroundY; y < RoofY; y++)
        {
            // Outer walls.
            for (int x = X0; x <= X1; x++)
            {
                w.SetFace(new(x, y, Z0), Axis.Z, brick);
                w.SetFace(new(x, y, Z1 + 1), Axis.Z, brick);
            }
            for (int z = Z0; z <= Z1; z++)
            {
                w.SetFace(new(X0, y, z), Axis.X, brick);
                w.SetFace(new(X1 + 1, y, z), Axis.X, brick);
                // The hall's two side walls.
                w.SetFace(new(HallX0, y, z), Axis.X, plaster);
                w.SetFace(new(HallX1 + 1, y, z), Axis.X, plaster);
            }
            // The wall across each wing.
            for (int x = X0; x <= X1; x++)
                if (x < HallX0 || x > HallX1) w.SetFace(new(x, y, CrossZ), Axis.Z, plaster);
        }

        // Staircase: step i is i + 1 half metres high.
        for (int i = 0; i < StairSteps; i++)
        {
            int z = StairZ0 + i, full = (i + 1) / 2;
            for (int k = 0; k < full; k++) w.SetSolid(new(StairX, GroundY + k, z), wood);
            if ((i + 1) % 2 == 1) w.SetSolid(new(StairX, GroundY + full, z), wood, CellShape.Slab);
        }

        // Upper floor, open above the stairs, and the roof.
        for (int z = Z0; z <= Z1; z++)
        for (int x = X0; x <= X1; x++)
        {
            bool stairwell = x == StairX && z >= StairZ0 && z < StairZ0 + StairSteps;
            if (!stairwell) w.SetFace(new(x, UpperY, z), Axis.Y, wood);
            w.SetFace(new(x, RoofY, z), Axis.Y, roof);
        }

        // Pens for the caught, closed on every side.
        foreach (var pen in Pens)
        for (int y = 0; y < 2; y++)
        {
            var c = new Int3(pen.X, pen.Y + y, pen.Z);
            w.SetFace(c, Axis.X, railing);
            w.SetFace(new(c.X + 1, c.Y, c.Z), Axis.X, railing);
            w.SetFace(c, Axis.Z, railing);
            w.SetFace(new(c.X, c.Y, c.Z + 1), Axis.Z, railing);
        }

        var store = w.Entities;

        // Doors. The galleries on the ground floor have open doorways.
        Door(w, ServiceDoor, new(19, GroundY, Z0), Axis.Z);
        Door(w, StorageDoor, new(HallX0, GroundY, 9), Axis.X, key: "storage");
        Door(w, GuardDoor, new(HallX1 + 1, GroundY, 9), Axis.X);
        Doorway(w, new(HallX0, GroundY, 15), Axis.X);
        Doorway(w, new(HallX1 + 1, GroundY, 18), Axis.X);
        Door(w, VaultDoor, new(HallX0, UpperY, StairTop.Z), Axis.X, key: "vault");
        Door(w, OfficeDoor, new(HallX1 + 1, UpperY, 18), Axis.X);

        Window(w, new(10, GroundY + 1, Z1 + 1), Axis.Z);
        Window(w, new(28, GroundY + 1, Z1 + 1), Axis.Z);
        Window(w, new(X1 + 1, GroundY + 1, 18), Axis.X);
        Window(w, new(10, UpperY + 1, Z1 + 1), Axis.Z);
        Window(w, new(X1 + 1, UpperY + 1, 18), Axis.X);

        // Lamps hang from the ceiling: on the underside of the floor face above.
        Lamp(w, HallCircuit, new(19, GroundY, 9));
        Lamp(w, HallCircuit, new(19, GroundY, 19));
        Lamp(w, GuardCircuit, new(28, GroundY, 9));
        Lamp(w, VaultCircuit, new(12, UpperY, 20));
        Lamp(w, OfficeCircuit, new(28, UpperY, 18));

        // Switches, each on the wall of the room it is reached from.
        Switch(w, HallSwitch, HallCircuit, new(HallX0, GroundY, 7), FaceSide.Positive);
        Switch(w, GuardSwitch, GuardCircuit, new(HallX1 + 1, GroundY, 8), FaceSide.Positive);
        Switch(w, VaultSwitch, VaultCircuit, new(HallX0, UpperY, StairTop.Z + 1), FaceSide.Positive);

        // The guards' desk with the strongroom key in a drawer.
        var desk = Must(store.Spawn(DeskDef, new(30, GroundY, 9)));
        desk.Set(Tag, Desk);
        var key = store.Create("key");
        key.Set(StateKeys.Key, "vault");
        key.Set(Tag, VaultKey);
        Must(store.PutInto(desk, key));

        // The display case and what the party came for.
        var display = Must(store.Spawn(CaseDef, new(10, UpperY, 18)));
        display.Set(Tag, Case);
        display.Set(StateKeys.Key, "vault");
        display.Set(StateKeys.Locked, true);
        var artefact = store.Create(ArtefactDef);
        artefact.Set(Tag, Artefact);
        Must(store.PutInto(display, artefact));

        return w;
    }

    /// <summary>A gap two cells high in a wall.</summary>
    private static void Doorway(World w, Int3 cell, Axis axis)
    {
        w.SetFace(cell, axis, 0);
        w.SetFace(cell + Int3.Up, axis, 0);
    }

    private static void Door(World w, string tag, Int3 cell, Axis axis, string? key = null)
    {
        Doorway(w, cell, axis);
        var door = Must(w.Entities.SpawnOnFace(DoorDef, cell, axis));
        door.Set(Tag, tag);
        if (key == null) return;
        door.Set(StateKeys.Key, key);
        door.Set(StateKeys.Locked, true);
    }

    private static void Window(World w, Int3 cell, Axis axis)
    {
        w.SetFace(cell, axis, 0);
        Must(w.Entities.SpawnOnFace("window", cell, axis));
    }

    private static void Lamp(World w, string circuit, Int3 under)
    {
        // The ceiling of a storey is the floor face three cells up; the lamp hangs below it.
        var lamp = Must(w.Entities.SpawnOnFace(LampDef, new(under.X, under.Y + 3, under.Z), Axis.Y, FaceSide.Negative));
        lamp.Set(Circuit, circuit);
    }

    private static void Switch(World w, string tag, string circuit, Int3 cell, FaceSide side)
    {
        var s = Must(w.Entities.SpawnOnFace(SwitchDef, cell, Axis.X, side));
        s.Set(Tag, tag);
        s.Set(Circuit, circuit);
    }

    private static Entity Must(Entity? e) => e ?? throw new InvalidOperationException("The heist level does not fit together");

    private static void Must(bool ok)
    {
        if (!ok) throw new InvalidOperationException("The heist level does not fit together");
    }
}
