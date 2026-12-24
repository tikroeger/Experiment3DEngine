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

    internal void LoadState(BinaryReader r)
    {
        var (entities, nextId) = Parse(r);
        Restore(entities, nextId);
    }

    /// <summary>
    /// Reads an entity block without changing anything; throws if it is corrupt or uses an
    /// entity type this world does not know. The serializer runs it before it touches the
    /// world, so that a file that cannot be loaded leaves the world as it was.
    /// </summary>
    internal (List<Entity> Entities, int NextId) Parse(BinaryReader r)
    {
        var world = _world;
        int nextId = r.ReadInt32();
        int typeCount = r.ReadInt32();
        if (typeCount < 0) throw new InvalidDataException("World file has a corrupt entity block");
        var types = new EntityDef[typeCount];
        for (int i = 0; i < typeCount; i++)
        {
            string name = r.ReadString();
            if (!world.EntityDefs.TryGet(name, out types[i]))
                throw new InvalidDataException($"World file uses unknown entity type '{name}'");
        }

        int count = r.ReadInt32();
        if (count < 0) throw new InvalidDataException("World file has a corrupt entity block");
        var entities = new List<Entity>();
        var ids = new HashSet<int>();
        for (int n = 0; n < count; n++)
        {
            int id = r.ReadInt32();
            int type = r.ReadInt32();
            if (type < 0 || type >= typeCount || id < 1 || !ids.Add(id)) throw new InvalidDataException("World file has a corrupt entity block");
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
            if (stateCount < 0) throw new InvalidDataException("World file has a corrupt entity block");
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

        // Something inside a container that is not in the file would be lost for good.
        foreach (var e in entities)
            if (e.Placement == EntityPlacement.Contained && !ids.Contains(e.HolderId))
                throw new InvalidDataException("World file has a corrupt entity block");
        return (entities, nextId);
    }
}
