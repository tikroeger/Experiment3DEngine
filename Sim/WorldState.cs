namespace Sim;

// State that belongs to something attached to the world (a simulation's clock and work
// list, a game's own records) and has to be saved with it for a save to continue exactly.
public sealed partial class World
{
    private sealed record StateOwner(int Version, Action<BinaryWriter> Save, Func<BinaryReader, int, Action> Prepare, Func<bool>? Used = null);

    private readonly SortedDictionary<string, StateOwner> _state = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (int Version, byte[] Bytes)> _unclaimedState = new();

    /// <summary>
    /// Registers a named block of state to be written into every save of this world and
    /// handed back on load, with a layout version of the owner's own.
    ///
    /// Loading is in two phases, so that a damaged file changes nothing. First, before the
    /// world is touched, <paramref name="prepare"/> is given the block and the layout version
    /// it was saved with (never newer than <paramref name="version"/>: a block from a newer
    /// owner fails the load by itself). It must read and check the whole block without
    /// changing anything, throw if the block is bad, and return the action that puts the
    /// state in place. Only when every block of the file has been prepared is the world
    /// replaced and are those actions run, which therefore must not fail. Reading less or
    /// more than the block holds also fails the load.
    ///
    /// The state must not be prepared against the world's cells: at that time the world still
    /// holds the old content. Look at cells in the returned action, which runs after the new
    /// content is in place.
    ///
    /// A block loaded before anything asked for it is kept, saved again unchanged, and
    /// delivered on attaching. Attaching the same key again replaces the earlier owner.
    /// </summary>
    public void AttachState(string key, int version, Action<BinaryWriter> save, Func<BinaryReader, int, Action> prepare) =>
        AttachState(key, version, save, prepare, null);

    /// <summary>
    /// The same, for an owner that often has nothing to save: while <paramref name="used"/>
    /// says false the block is left out of the file altogether. (Entities: a world that never
    /// had one saves exactly as it did before entities existed.)
    /// </summary>
    internal void AttachState(string key, int version, Action<BinaryWriter> save, Func<BinaryReader, int, Action> prepare, Func<bool>? used)
    {
        if (version < 1) throw new ArgumentOutOfRangeException(nameof(version));
        var owner = new StateOwner(version, save, prepare, used);
        _state[key] = owner;
        if (!_unclaimedState.TryGetValue(key, out var block)) return;
        var commit = Prepare(key, owner, block.Version, block.Bytes); // throws and keeps the block if it is bad
        _unclaimedState.Remove(key);
        commit();
    }

    /// <summary>
    /// The simple form for state that needs no checking: <paramref name="load"/> reads what
    /// <paramref name="save"/> wrote. It runs after the world has been replaced, so if it can
    /// fail on bad data, use the form with a prepare step instead.
    /// </summary>
    public void AttachState(string key, Action<BinaryWriter> save, Action<BinaryReader> load) =>
        AttachState(key, 1, save, (reader, _) =>
        {
            var stream = reader.BaseStream;
            byte[] bytes = reader.ReadBytes((int)(stream.Length - stream.Position));
            return () =>
            {
                using var r = new BinaryReader(new MemoryStream(bytes), System.Text.Encoding.UTF8);
                load(r);
            };
        });

    internal List<(string Key, int Version, byte[] Bytes)> CollectState()
    {
        var list = new List<(string, int, byte[])>();
        foreach (var (key, owner) in _state)
        {
            if (owner.Used is { } used && !used()) continue;
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) owner.Save(w);
            list.Add((key, owner.Version, ms.ToArray()));
        }
        // Blocks nobody has claimed are carried along, so loading and saving again loses nothing.
        foreach (var (key, block) in _unclaimedState)
            list.Add((key, block.Version, block.Bytes));
        list.Sort((a, b) => StringComparer.Ordinal.Compare(a.Item1, b.Item1));
        return list;
    }

    /// <summary>First phase of loading: every owner checks its block. Changes nothing; throws if any block is bad.</summary>
    internal List<Action> PrepareState(List<(string Key, int Version, byte[] Bytes)> blocks)
    {
        var commits = new List<Action>();
        foreach (var (key, version, bytes) in blocks)
            if (_state.TryGetValue(key, out var owner)) commits.Add(Prepare(key, owner, version, bytes));
        return commits;
    }

    /// <summary>Second phase: the world's content is in place; put the prepared state in place too.</summary>
    internal void CommitState(List<(string Key, int Version, byte[] Bytes)> blocks, List<Action> commits)
    {
        _unclaimedState.Clear();
        foreach (var (key, version, bytes) in blocks)
            if (!_state.ContainsKey(key)) _unclaimedState[key] = (version, bytes);
        foreach (var commit in commits) commit();
    }

    private static Action Prepare(string key, StateOwner owner, int version, byte[] bytes)
    {
        if (version < 1 || version > owner.Version)
            throw new InvalidDataException($"State block '{key}' has version {version}; this program reads up to {owner.Version}");
        try
        {
            using var stream = new MemoryStream(bytes);
            using var r = new BinaryReader(stream, System.Text.Encoding.UTF8);
            var commit = owner.Prepare(r, version);
            if (stream.Position != stream.Length)
                throw new InvalidDataException($"State block '{key}' is longer than its owner reads");
            return commit;
        }
        catch (Exception ex) when (ex is not InvalidDataException)
        {
            throw new InvalidDataException($"State block '{key}' is damaged", ex);
        }
    }
}
