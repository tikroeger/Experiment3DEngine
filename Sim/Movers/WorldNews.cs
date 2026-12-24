namespace Sim;

/// <summary>
/// What movers and falling things have done to entities and not told yet. They move many at
/// once, inside one <see cref="World.BeginChange"/>; listeners hear of the cells when that ends, and
/// then of the entities, so that nobody ever sees, or saves, half a lift.
///
/// Every item leaves its queue just before it is told, and what is left is saved with the
/// world: a file saved by a handler in between still holds the rest, and a handler that
/// throws does not lose it. What handlers cause in turn waits for the next round, so handlers
/// that set each other off never keep one round going for ever.
/// </summary>
internal sealed class WorldNews(World world)
{
    /// <summary>Cells for <see cref="EntityStore.BlockingChanged"/>.</summary>
    public readonly Queue<Int3> Blocking = new();
    /// <summary>Ids of entities for <see cref="EntityStore.Moved"/>.</summary>
    public readonly Queue<int> Moved = new();

    public bool Any => Blocking.Count + Moved.Count > 0;

    public void Block(IEnumerable<Int3> cells) { foreach (var c in cells) Blocking.Enqueue(c); }

    public void Clear()
    {
        Blocking.Clear();
        Moved.Clear();
    }

    /// <summary>Tells what was waiting when it was called. False if a handler loaded a file.</summary>
    public bool Tell()
    {
        int loads = world.LoadCount;
        for (int n = Blocking.Count; n > 0; n--)
        {
            world.Entities.AnnounceBlocking(Blocking.Dequeue());
            if (loads != world.LoadCount) return false;
        }
        for (int n = Moved.Count; n > 0; n--)
        {
            if (world.Entities.Get(Moved.Dequeue()) is { } e) world.Entities.RaiseMoved(e);
            if (loads != world.LoadCount) return false;
        }
        return true;
    }

    public void Save(BinaryWriter w)
    {
        w.Write(Blocking.Count);
        foreach (var c in Blocking) MoverSim.Write(w, c);
        w.Write(Moved.Count);
        foreach (int id in Moved) w.Write(id);
    }

    /// <summary>Reads and checks what <see cref="Save"/> wrote; the action puts it in place.</summary>
    public static Action<WorldNews> Read(BinaryReader r)
    {
        var blocking = new Int3[MoverSim.ReadCount(r)];
        for (int i = 0; i < blocking.Length; i++) blocking[i] = MoverSim.ReadInt3(r);
        var moved = new int[MoverSim.ReadCount(r)];
        for (int i = 0; i < moved.Length; i++) moved[i] = r.ReadInt32();
        return news =>
        {
            foreach (var c in blocking) news.Blocking.Enqueue(c);
            foreach (int id in moved) news.Moved.Enqueue(id);
        };
    }
}
