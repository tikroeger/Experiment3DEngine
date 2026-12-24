using Sim;

namespace Sim.Tests;

/// <summary>Shared scenery for the entity, door and inventory tests.</summary>
internal static class EntityTestWorld
{
    public const int Size = 24;
    /// <summary>The wall of <see cref="Walled"/> stands on the plane x = WallX; its doorway is at z = DoorZ.</summary>
    public const int WallX = 10, DoorZ = 5;

    /// <summary>The default types plus a few a game might add.</summary>
    public static EntityDefTable Defs()
    {
        var defs = EntityDefTable.CreateDefault();
        defs.Add(new EntityDef("machine") { Size = new(2, 2, 3), BlocksMovement = true, BlocksSight = true, SoundLoss = 3 });
        defs.Add(new EntityDef("coin") { Carriable = true, Weight = 1, Verbs = new VerbDef[] { new(VerbNames.Take, 0.3, 1) } });
        defs.Add(new EntityDef("anvil") { Carriable = true, Weight = 25, Verbs = new VerbDef[] { new(VerbNames.Take, 1, 3) } });
        defs.Add(new EntityDef("bag")
        {
            Carriable = true, Weight = 1, Slots = 3, Capacity = 5,
            Verbs = new VerbDef[] { new(VerbNames.Take, 0.3, 1), new(VerbNames.Put, 0.3, 1) },
        });
        defs.Add(new EntityDef("painting")
        {
            FaceMounted = true, Carriable = true, Weight = 4,
            Verbs = new VerbDef[] { new(VerbNames.Take, 2, 4) },
            Properties = new Dictionary<string, EntityValue> { ["value"] = 5000, ["artist"] = "unknown" },
        });
        defs.Add(new EntityDef("altar")
        {
            BlocksMovement = true,
            Verbs = new VerbDef[] { new("pray", 1.0, 3), new("inspect", 0, 0), new(VerbNames.Use, 0.5, 2) },
        });
        defs.Add(new EntityDef("stove")
        {
            BlocksMovement = true, HeatSource = 80,
            InitialState = new Dictionary<string, EntityValue> { [StateKeys.On] = false },
            Verbs = new VerbDef[] { new(VerbNames.Toggle, 0.2, 1) },
        });
        return defs;
    }

    public static World Floor(int size = Size)
    {
        var w = new World(MaterialTable.CreateDefault(), Defs());
        w.SetSolidBox(new(0, 0, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        return w;
    }

    /// <summary>
    /// A floor cut in two by a thin wall three cells high on the plane x = <see cref="WallX"/>,
    /// with a doorway two cells high at z = <see cref="DoorZ"/>.
    /// </summary>
    public static World Walled(int size = Size)
    {
        var w = Floor(size);
        ushort brick = w.Materials.Id("brick");
        for (int y = 1; y <= 3; y++)
        for (int z = 0; z < size; z++)
            if (z != DoorZ || y == 3) w.SetFace(new(WallX, y, z), Axis.X, brick);
        return w;
    }

    /// <summary>A door in the doorway of <see cref="Walled"/>.</summary>
    public static Entity Door(World w) => w.Entities.SpawnOnFace("door", new(WallX, 1, DoorZ), Axis.X)!;

    public static Simulation NewSim(World w) => new(w) { WeatherArea = (0, 0, Size - 1, Size - 1, 6) };

    public static void Settle(Simulation sim, int maxTicks = 5000)
    {
        for (int i = 0; i < maxTicks && sim.ActionInProgress; i++) sim.Step();
        Assert.False(sim.ActionInProgress, "still acting");
    }

    public static World SaveAndLoad(World source, World? into = null)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(source, ms);
        ms.Position = 0;
        into ??= new World(MaterialTable.CreateDefault(), Defs());
        WorldSerializer.LoadInto(into, ms);
        return into;
    }

    /// <summary>Everything about the entities of a world, as text, in order of id.</summary>
    public static string Describe(World w)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var e in w.Entities.All)
        {
            sb.Append($"{e.Id} {e.Def.Name} {e.Placement} {e.Cell} r{e.Rotation} {e.Axis} {e.Side} h{e.HolderId}");
            foreach (var (key, value) in e.State) sb.Append($" {key}={value.Kind}:{value}");
            sb.Append('\n');
        }
        return sb.ToString();
    }
}
