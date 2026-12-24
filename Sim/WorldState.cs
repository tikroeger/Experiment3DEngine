namespace Sim;

// State that belongs to something attached to the world (a simulation's clock and work
// list, a game's own records) and has to be saved with it for a save to continue exactly.
public sealed partial class World
{
    private readonly SortedDictionary<string, (Action<BinaryWriter> Save, Action<BinaryReader> Load)> _state = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> _unclaimedState = new();

    /// <summary>
    /// Registers a named block of state to be written into every save of this world and
    /// handed back on load. <paramref name="save"/> writes it; <paramref name="load"/> reads
    /// exactly what was written. A block loaded before anything asked for it is kept and
    /// delivered on attaching. Attaching the same key again replaces the earlier owner.
    /// </summary>
    public void AttachState(string key, Action<BinaryWriter> save, Action<BinaryReader> load)
    {
        _state[key] = (save, load);
        if (_unclaimedState.Remove(key, out var bytes)) Deliver(load, bytes);
    }

    internal List<(string Key, byte[] Bytes)> CollectState()
    {
        var list = new List<(string, byte[])>();
        foreach (var (key, owner) in _state)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) owner.Save(w);
            list.Add((key, ms.ToArray()));
        }
        // Blocks nobody has claimed are carried along, so loading and saving again loses nothing.
        foreach (var (key, bytes) in _unclaimedState.OrderBy(p => p.Key, StringComparer.Ordinal))
            list.Add((key, bytes));
        return list;
    }

    internal void RestoreState(List<(string Key, byte[] Bytes)> blocks)
    {
        _unclaimedState.Clear();
        foreach (var (key, bytes) in blocks)
        {
            if (_state.TryGetValue(key, out var owner)) Deliver(owner.Load, bytes);
            else _unclaimedState[key] = bytes;
        }
    }

    private static void Deliver(Action<BinaryReader> load, byte[] bytes)
    {
        using var r = new BinaryReader(new MemoryStream(bytes), System.Text.Encoding.UTF8);
        load(r);
    }
}
