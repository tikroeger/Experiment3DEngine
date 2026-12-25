using System.Globalization;

namespace Sim.Levels;

/// <summary>
/// Turns the objects of a level into entities, for every object whose type is the name of an
/// entity type of the world. The level reader knows nothing of this; a game calls
/// <see cref="Spawn"/> once after reading a level, or registers it among its own factories.
///
/// How an object is read:
/// <list type="bullet">
/// <item>A type that is mounted on a face (door, window, lamp, switch) needs <c>face=</c>: the
/// side of the object's cell it sits on. What blocks the way (a door, a window) sits in the
/// opening; anything else hangs on the side of the face that the object's cell is on, so a
/// lamp listed in a room with <c>face=up</c> hangs from that room's ceiling. <c>mount=both</c>
/// or <c>mount=side</c> says so explicitly.</item>
/// <item><c>cut=true</c> removes the thin wall wherever the entity covers it: a door two
/// cells high makes its own doorway.</item>
/// <item>Any other type occupies cells from the object's cell on; <c>facing</c> turns it by
/// quarter turns.</item>
/// <item><c>holds=a,b</c> puts new entities of those types inside it; <c>holds.1.key=value</c>
/// sets state on the first of them.</item>
/// <item><c>run=4</c>, for what one climbs on (<see cref="EntityDef.Climb"/>): so many pieces from there on, a
/// ladder upwards, steep stairs upwards in the direction they face.</item>
/// <item>Every other key becomes state of the entity: <c>true</c> and <c>false</c> as flags,
/// numbers as numbers, the rest as text (<c>locked=true key=vault</c>).</item>
/// </list>
/// </summary>
public static class LevelEntities
{
    private const string Holds = "holds", Cut = "cut", Mount = "mount", Run = "run";
    private const int LongestRun = 256;

    /// <summary>
    /// Spawns an entity for every object whose type the world's entity table knows, in the
    /// order they are listed, and returns the objects of other types. Throws
    /// <see cref="InvalidOperationException"/>, naming the object, if one cannot be placed.
    /// Ends early if a handler loads a file.
    /// </summary>
    public static List<LevelObject> Spawn(Level level, Action<LevelObject, Entity>? made = null)
    {
        var rest = new List<LevelObject>();
        int loads = level.World.LoadCount;
        using var building = level.World.Telling();
        foreach (var obj in level.ObjectsToBuild())
        {
            if (level.World.LoadCount != loads) break;
            if (!level.World.EntityDefs.TryGet(obj.Type, out _)) rest.Add(obj);
            else
            {
                var entity = SpawnOne(level.World, obj);
                if (entity.Alive) made?.Invoke(obj, entity);
            }
        }
        return rest;
    }

    /// <summary>Registers the spawning of entities for every entity type the table has now, for use with <see cref="Level.Build"/>.</summary>
    public static LevelObjectFactories Register(LevelObjectFactories factories, EntityDefTable defs, Action<LevelObject, Entity>? made = null)
    {
        foreach (var def in defs.All)
            factories.Register(def.Name, (level, obj) =>
            {
                var entity = SpawnOne(level.World, obj);
                if (entity.Alive) made?.Invoke(obj, entity);
            });
        return factories;
    }

    /// <summary>
    /// Spawns the entity one object describes, with its state and contents, before anybody hears
    /// of any of it. The object's type must be an entity type of the world. If a handler of that
    /// news loads a file, the entity returned is not <see cref="Entity.Alive"/>.
    /// </summary>
    public static Entity SpawnOne(World world, LevelObject obj)
    {
        if (!world.EntityDefs.TryGet(obj.Type, out var def))
            throw new InvalidOperationException($"{obj}: there is no entity type '{obj.Type}'");
        if (def.Climb != null && obj.Data.Text(Run) is { } run) return SpawnRun(world, obj, def, run);
        var store = world.Entities;

        // Everything is checked before anything is made, so a refusal leaves no half-built thing behind.
        var contents = new List<EntityDef>();
        foreach (string name in obj.Data.List(Holds))
        {
            if (!world.EntityDefs.TryGet(name, out var inner))
                throw new InvalidOperationException($"{obj}: it should hold a '{name}', but there is no such entity type");
            contents.Add(inner);
        }
        foreach (string key in obj.Data.Keys)
        {
            if (!key.StartsWith(Holds + ".", StringComparison.Ordinal)) continue;
            if (!TrySplitHolds(key, out int index, out _) || index < 1 || index > contents.Count)
                throw new InvalidOperationException($"{obj}: '{key}' should read holds.<number>.<key>, with a number from 1 to {contents.Count}");
        }

        // A doorway cut for an entity that is then refused is closed again.
        var cut = new List<(FaceRef Face, ushort Was)>();
        int firstNew = store.NextId;
        int loads = world.LoadCount;
        Entity? entity = null;
        try
        {
            world.BeginChange(); // the doorway, the door and what it holds are one change
            try
            {
                if (def.FaceMounted && obj.Face is { } side)
                {
                    var (cell, axis) = Sides.FaceOf(obj.Cell, side);
                    FaceSide mount = obj.Data.Text(Mount) switch
                    {
                        null => def.BlocksMovement ? FaceSide.Both : cell == obj.Cell ? FaceSide.Positive : FaceSide.Negative,
                        "both" => FaceSide.Both,
                        "side" => cell == obj.Cell ? FaceSide.Positive : FaceSide.Negative,
                        var other => throw new InvalidOperationException($"{obj}: mount={other} should be mount=both or mount=side"),
                    };
                    if (!store.CanPlaceOnFace(def, cell, axis, mount))
                        throw new InvalidOperationException($"{obj}: a '{def.Name}' does not fit on the {side.Text()} side of that cell; something is on that face already");
                    if (obj.Data.Flag(Cut))
                    {
                        var faces = new List<FaceRef>();
                        EntityStore.Faces(def, cell, axis, faces);
                        foreach (var f in faces)
                        {
                            ushort was = world.GetFace(f.Cell, f.Axis);
                            if (was == MaterialTable.Air) continue;
                            cut.Add((f, was));
                            world.SetFace(f.Cell, f.Axis, MaterialTable.Air);
                        }
                    }
                    entity = store.SpawnOnFace(def.Name, cell, axis, mount);
                }
                else if (def.FaceMounted && !def.Carriable)
                    throw new InvalidOperationException($"{obj}: a '{def.Name}' is mounted on a face, so it needs face=n, e, s, w, up or down");
                else
                {
                    if (obj.Face != null) throw new InvalidOperationException($"{obj}: a '{def.Name}' is not mounted on a face; drop face=");
                    int facing = obj.Facing ?? 0;
                    if (facing % 90 != 0) throw new InvalidOperationException($"{obj}: an entity turns by quarter turns only, not to {facing} degrees");
                    int rotation = facing / 90;
                    if (!store.CanPlaceInCells(def, obj.Cell, rotation))
                        throw new InvalidOperationException($"{obj}: a '{def.Name}' does not fit there; {(store.IsCutThrough(def, obj.Cell, rotation) ? "a wall or floor runs through it" : "the cell is solid or something stands in it")}");
                    entity = store.Spawn(def.Name, obj.Cell, rotation);
                }
                if (entity == null) throw new InvalidOperationException($"{obj}: the '{def.Name}' could not be placed");

                foreach (var (key, value) in obj.Data)
                {
                    if (key is Holds or Cut or Mount || key.StartsWith(Holds + ".", StringComparison.Ordinal)) continue;
                    entity.Set(key, ValueOf(value));
                }

                for (int i = 0; i < contents.Count; i++)
                {
                    var inner = store.Create(contents[i]);
                    foreach (var (key, value) in obj.Data)
                        if (TrySplitHolds(key, out int index, out string state) && index == i + 1) inner.Set(state, ValueOf(value));
                    if (!store.PutInto(entity, inner))
                        throw new InvalidOperationException($"{obj}: a '{contents[i].Name}' does not go into a '{def.Name}' (it must be carriable, and the container must have a free slot and the capacity)");
                }
            }
            finally { world.EndChange(); }
            return entity;
        }
        catch
        {
            // If a handler loaded a file, nothing of this is left to undo. (No exception filter: it
            // would be asked before the events are raised.)
            if (world.LoadCount != loads) throw;
            // Whatever was made on the way goes, also what a listener that then failed had already been told of.
            for (int id = store.NextId - 1; id >= firstNew; id--)
                if (store.Get(id) is { } left) store.Remove(left);
            foreach (var (face, was) in cut) world.SetFace(face.Cell, face.Axis, was);
            throw;
        }
    }

    /// <summary>Several pieces that go on from one another; all or none. Returns the first.</summary>
    private static Entity SpawnRun(World world, LevelObject obj, EntityDef def, string run)
    {
        if (!int.TryParse(run, NumberStyles.None, CultureInfo.InvariantCulture, out int count) || count is < 1 or > LongestRun)
            throw new InvalidOperationException($"{obj}: run={run} should be a number from 1 to {LongestRun}");
        var step = def.Climb!.Slopes ? Turning.Ahead((obj.Facing ?? 0) / 90) + Int3.Up : new Int3(0, def.Size.Y, 0);
        var data = obj.Data.Where(d => d.Key != Run).ToArray();
        var made = new List<Entity>();
        int loads = world.LoadCount;
        world.BeginChange();
        try
        {
            for (int i = 0; i < count; i++)
                made.Add(SpawnOne(world, new LevelObject(obj.Type, new(obj.Cell.X + i * step.X, obj.Cell.Y + i * step.Y, obj.Cell.Z + i * step.Z), obj.Facing, obj.Face, data) { Line = obj.Line }));
        }
        catch
        {
            if (world.LoadCount == loads)
                foreach (var e in made) if (e.Alive) world.Entities.Remove(e);
            throw;
        }
        finally { world.EndChange(); }
        return made[0];
    }

    private static bool TrySplitHolds(string key, out int index, out string state)
    {
        index = 0;
        state = "";
        if (!key.StartsWith(Holds + ".", StringComparison.Ordinal)) return false;
        int dot = key.IndexOf('.', Holds.Length + 1);
        if (dot < 0 || dot == key.Length - 1) return false;
        state = key[(dot + 1)..];
        return int.TryParse(key.AsSpan(Holds.Length + 1, dot - Holds.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out index);
    }

    private static EntityValue ValueOf(string text) => text switch
    {
        "true" => true,
        "false" => false,
        _ => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n) ? n : text,
    };
}
