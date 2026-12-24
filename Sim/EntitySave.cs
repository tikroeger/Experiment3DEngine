namespace Sim;

// Entities are saved with the world as the state block "entities" (see World.AttachState):
//
//   int nextId
//   int typeCount, then that many type names (only the types in use)
//   int entityCount, then per entity, in order of id:
//     int id, int type index
//     byte placement, int x, y, z, byte rotation, byte axis, byte side
//     int holder (agent id if held, container's entity id if contained, else -1)
//     int stateCount, then per value: string name, byte kind, and a bool, double or string
//
// Types are stored by name, like materials. What an agent carries is saved here under
// the agent's id; the agents themselves are saved by the simulation ("simulation.agents").
// A world file without the block (an older one) loads as a world without entities.
public sealed partial class EntityStore
{
    internal const string StateKey = "entities";
    internal const int StateVersion = 1;

    internal void SaveState(BinaryWriter w)
    {
        var store = this;
        var typeIndex = new Dictionary<EntityDef, int>();
        var types = new List<EntityDef>();
        foreach (var e in store.All)
        {
            if (typeIndex.ContainsKey(e.Def)) continue;
            typeIndex[e.Def] = types.Count;
            types.Add(e.Def);
        }

        w.Write(store.NextId);
        w.Write(types.Count);
        foreach (var def in types) w.Write(def.Name);

        w.Write(store.Count);
        foreach (var e in store.All)
        {
            w.Write(e.Id);
            w.Write(typeIndex[e.Def]);
            w.Write((byte)e.Placement);
            w.Write(e.Cell.X); w.Write(e.Cell.Y); w.Write(e.Cell.Z);
            w.Write((byte)e.Rotation);
            w.Write((byte)e.Axis);
            w.Write((byte)e.Side);
            w.Write(e.HolderId);

            w.Write(e.StateBag.Count);
            foreach (var (key, value) in e.StateBag)
            {
                w.Write(key);
                w.Write((byte)value.Kind);
                switch (value.Kind)
                {
                    case EntityValueKind.Bool: w.Write(value.AsBool); break;
                    case EntityValueKind.Number: w.Write(value.AsNumber); break;
                    case EntityValueKind.Text: w.Write(value.AsText); break;
                }
            }
        }
    }

    /// <summary>First phase of loading (see <see cref="World.AttachState(string, int, Action{BinaryWriter}, Func{BinaryReader, int, Action})"/>): reads and checks, changes nothing.</summary>
    internal Action PrepareState(BinaryReader r, int version)
    {
        var (entities, nextId) = Parse(r);
        return () =>
        {
            // The world was emptied of entities when the file replaced it (World.Reloaded);
            // a block that brings none has nothing more to say.
            if (entities.Count == 0 && nextId == 1 && _all.Count == 0 && _nextId == 1) return;
            Restore(entities, nextId);
        };
    }

    /// <summary>
    /// Reads an entity block without changing anything or looking at the world's cells; throws
    /// if it is damaged or uses an entity type this world does not know.
    /// </summary>
    internal (List<Entity> Entities, int NextId) Parse(BinaryReader r)
    {
        var world = _world;
        int nextId = r.ReadInt32();
        int typeCount = r.ReadInt32();
        if (nextId < 1 || typeCount > r.BaseStream.Length) throw new InvalidDataException("World file has a corrupt entity block");
        if (typeCount < 0) throw new InvalidDataException("World file has a corrupt entity block");
        var types = new EntityDef[typeCount];
        for (int i = 0; i < typeCount; i++)
        {
            string name = r.ReadString();
            if (!world.EntityDefs.TryGet(name, out types[i]))
                throw new InvalidDataException($"World file uses unknown entity type '{name}'");
        }

        int count = r.ReadInt32();
        if (count < 0 || count > r.BaseStream.Length) throw new InvalidDataException("World file has a corrupt entity block");
        var entities = new List<Entity>();
        var ids = new HashSet<int>();
        for (int n = 0; n < count; n++)
        {
            int id = r.ReadInt32();
            int type = r.ReadInt32();
            if (type < 0 || type >= typeCount || id < 1 || id >= nextId || !ids.Add(id)) throw new InvalidDataException("World file has a corrupt entity block");
            var e = new Entity(id, types[type]);

            byte placement = r.ReadByte();
            e.Cell = new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
            byte rotation = r.ReadByte(), axis = r.ReadByte(), side = r.ReadByte();
            if (placement > (byte)EntityPlacement.Contained || rotation > 3 || axis > (byte)Axis.Z || side > (byte)FaceSide.Positive)
                throw new InvalidDataException("World file has a corrupt entity block");
            e.Placement = (EntityPlacement)placement;
            e.Rotation = rotation;
            e.Axis = (Axis)axis;
            e.Side = (FaceSide)side;
            e.HolderId = r.ReadInt32();

            int stateCount = r.ReadInt32();
            if (stateCount < 0 || stateCount > r.BaseStream.Length) throw new InvalidDataException("World file has a corrupt entity block");
            for (int k = 0; k < stateCount; k++)
            {
                string key = r.ReadString();
                e.StateBag[key] = (EntityValueKind)r.ReadByte() switch
                {
                    EntityValueKind.Bool => r.ReadBoolean(),
                    EntityValueKind.Number => r.ReadDouble(),
                    EntityValueKind.Text => r.ReadString(),
                    _ => throw new InvalidDataException("World file has a corrupt entity block"),
                };
            }
            entities.Add(e);
        }

        // Where things are must make sense among themselves: held by an agent id that can
        // exist, inside something that is in the file and is a container, and never, by
        // whatever detour, inside itself.
        var byId = new Dictionary<int, Entity>();
        foreach (var e in entities) byId[e.Id] = e;
        foreach (var e in entities)
        {
            if (e.Placement == EntityPlacement.Held && e.HolderId < 0)
                throw new InvalidDataException("World file has an entity held by nobody");
            if (e.Placement != EntityPlacement.Contained) continue;
            int depth = 0;
            for (var c = e; c.Placement == EntityPlacement.Contained;)
            {
                if (!byId.TryGetValue(c.HolderId, out var box) || !box.Def.IsContainer)
                    throw new InvalidDataException("World file has an entity inside something that is no container");
                if (box == e || ++depth > MaxNesting)
                    throw new InvalidDataException("World file has containers inside each other");
                c = box;
            }
        }
        return (entities, nextId);
    }
}
