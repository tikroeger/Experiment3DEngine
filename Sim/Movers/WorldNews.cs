namespace Sim;

/// <summary>
/// Changes to the world and its entities that have been made and not been told yet. Movers
/// and falling things change many cells at once; those who listen (light, water, a game) hear
/// of it when all of it is in place, so that nobody ever sees, or saves, half a lift.
///
/// Every item leaves its queue just before it is told, and what is left is saved with the
/// world: a file saved by a handler in between still holds the rest, and a handler that
/// throws does not lose it. What handlers cause in turn waits for the next round, so handlers
/// that set each other off never keep one round going for ever.
/// </summary>
internal sealed class WorldNews(World world)
{
    /// <summary>Cells for <see cref="World.Changed"/>.</summary>
    public readonly Queue<Int3> Changed = new();
    /// <summary>Cells for <see cref="EntityStore.BlockingChanged"/>.</summary>
    public readonly Queue<Int3> Blocking = new();
    /// <summary>Ids of entities for <see cref="EntityStore.Moved"/>.</summary>
    public readonly Queue<int> Moved = new();

    /// <summary>Goes up when a load has replaced everything: whoever is in the middle of telling must stop.</summary>
    public int Resets { get; private set; }

    public bool Any => Changed.Count + Blocking.Count + Moved.Count > 0;

    public void Block(IEnumerable<Int3> cells) { foreach (var c in cells) Blocking.Enqueue(c); }

    public void Clear()
    {
        Resets++;
        Changed.Clear();
        Blocking.Clear();
        Moved.Clear();
    }

    /// <summary>Tells what was waiting when it was called. False if a handler loaded another state.</summary>
    public bool Tell()
    {
        int resets = Resets;
        for (int n = Changed.Count; n > 0; n--)
        {
            world.AnnounceChanged(Changed.Dequeue());
            if (resets != Resets) return false;
        }
        for (int n = Blocking.Count; n > 0; n--)
        {
            world.Entities.AnnounceBlocking(Blocking.Dequeue());
            if (resets != Resets) return false;
        }
        for (int n = Moved.Count; n > 0; n--)
        {
            if (world.Entities.Get(Moved.Dequeue()) is { } e) world.Entities.AnnounceMoved(e);
            if (resets != Resets) return false;
        }
        return true;
    }

    public void Save(BinaryWriter w)
    {
        w.Write(Changed.Count);
        foreach (var c in Changed) MoverSim.Write(w, c);
        w.Write(Blocking.Count);
        foreach (var c in Blocking) MoverSim.Write(w, c);
        w.Write(Moved.Count);
        foreach (int id in Moved) w.Write(id);
    }

    /// <summary>Reads and checks what <see cref="Save"/> wrote; the action puts it in place.</summary>
    public static Action<WorldNews> Read(BinaryReader r)
    {
        var changed = Cells();
        var blocking = Cells();
        var moved = new int[MoverSim.ReadCount(r)];
        for (int i = 0; i < moved.Length; i++) moved[i] = r.ReadInt32();
        return news =>
        {
            foreach (var c in changed) news.Changed.Enqueue(c);
            foreach (var c in blocking) news.Blocking.Enqueue(c);
            foreach (int id in moved) news.Moved.Enqueue(id);
        };

        Int3[] Cells()
        {
            var cells = new Int3[MoverSim.ReadCount(r)];
            for (int i = 0; i < cells.Length; i++) cells[i] = MoverSim.ReadInt3(r);
            return cells;
        }
    }
}

public sealed partial class World
{
    private Queue<Int3>? _heldChanges;

    /// <summary>
    /// While a queue is given, changes are put into it instead of being told: for a piece of
    /// work that must not be interrupted half way by whoever listens.
    /// </summary>
    internal void HoldChanges(Queue<Int3>? into) => _heldChanges = into;

    private void Tell(Int3 p)
    {
        if (_heldChanges != null) _heldChanges.Enqueue(p);
        else Changed?.Invoke(p);
    }
}
