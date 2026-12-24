namespace Sim;

// State that belongs to something attached to the world (a simulation's clock and work
// list, a game's own records) and has to be saved with it for a save to continue exactly.
public sealed partial class World
{
    private sealed record StateOwner(int Version, Action<BinaryWriter> Save, Func<BinaryReader, int, Action> Prepare);

    private readonly SortedDictionary<string, StateOwner> _state = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (int Version, byte[] Bytes)> _unclaimedState = new();
    // While a load is being put in place: the blocks whose owners have prepared them and not yet committed.
    private Dictionary<string, (int Version, byte[] Bytes, Action Commit)>? _loadingState;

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
    /// delivered on attaching. If the owner then refuses it, attaching fails with the
    /// exception, nothing is registered and the block stays kept. Attaching the same key
    /// again replaces the earlier owner. An owner attached while a load is being put in
    /// place (from a <see cref="Reloaded"/> handler) gets the block of the file being loaded.
    ///
    /// A file that has no block for an owner says nothing about that owner's state. An owner
    /// whose state must then go back to its defaults does that on <see cref="Reloaded"/>,
    /// which is raised for every load before any block is put in place.
    /// </summary>
    public void AttachState(string key, int version, Action<BinaryWriter> save, Func<BinaryReader, int, Action> prepare)
    {
        if (version < 1) throw new ArgumentOutOfRangeException(nameof(version));
        var owner = new StateOwner(version, save, prepare);
        // First the block, then the registration: an owner that refuses its block is not registered.
        if (_loadingState != null && _loadingState.TryGetValue(key, out var loading))
        {
            // The earlier owner's prepared state is dropped with the earlier owner; the new
            // one's is put in place with all the others, once every listener has been told.
            _loadingState[key] = (loading.Version, loading.Bytes, Prepare(key, owner, loading.Version, loading.Bytes));
            _state[key] = owner;
            return;
        }
        if (!_unclaimedState.TryGetValue(key, out var block))
        {
            _state[key] = owner;
            return;
        }
        var commit = Prepare(key, owner, block.Version, block.Bytes);
        _state.TryGetValue(key, out var earlier);
        _unclaimedState.Remove(key);
        _state[key] = owner;
        try { commit(); }
        catch
        {
            // Putting it in place failed after all: as if the attach had not happened.
            if (earlier != null) _state[key] = earlier; else _state.Remove(key);
            _unclaimedState[key] = block;
            throw;
        }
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

    private readonly Dictionary<string, StateOwner> _stateChecks = new();

    /// <summary>
    /// Names a check for a block that may arrive while it has no owner: a system that is only
    /// created when a file brings its state. The check reads the block like a prepare step and
    /// throws if it is bad, so that such a file too fails before the world is touched.
    /// </summary>
    internal void CheckStateWithoutOwner(string key, int version, Action<BinaryReader, int> check) =>
        _stateChecks[key] = new StateOwner(version, static _ => { }, (r, v) => { check(r, v); return static () => { }; });

    /// <summary>Is a block for this key waiting for an owner: loaded, or being loaded, with nobody attached to take it?</summary>
    internal bool HasUnclaimedState(string key) => _unclaimedState.ContainsKey(key);

    internal List<(string Key, int Version, byte[] Bytes)> CollectState()
    {
        var list = new List<(string, int, byte[])>();
        foreach (var (key, owner) in _state)
        {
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
    internal Dictionary<string, (int Version, byte[] Bytes, Action Commit)> PrepareState(List<(string Key, int Version, byte[] Bytes)> blocks)
    {
        var prepared = new Dictionary<string, (int, byte[], Action)>();
        var seen = new HashSet<string>();
        foreach (var (key, version, bytes) in blocks)
        {
            if (!seen.Add(key)) throw new InvalidDataException($"World file holds state block '{key}' twice");
            if (_state.TryGetValue(key, out var owner)) prepared[key] = (version, bytes, Prepare(key, owner, version, bytes));
            else if (_stateChecks.TryGetValue(key, out var check)) Prepare(key, check, version, bytes);
        }
        return prepared;
    }

    /// <summary>
    /// Second phase, part one: the world's content is in place. From here on the blocks of the
    /// new file are the ones an attaching owner gets; those of the file before are gone.
    /// </summary>
    internal void BeginCommitState(List<(string Key, int Version, byte[] Bytes)> blocks, Dictionary<string, (int Version, byte[] Bytes, Action Commit)> prepared)
    {
        LoadCount++;
        _held.Clear(); // about cells that are gone
        _heldSet.Clear();
        _unclaimedState.Clear();
        foreach (var (key, version, bytes) in blocks)
            if (!prepared.ContainsKey(key)) _unclaimedState[key] = (version, bytes);
        _loadingState = prepared;
    }

    /// <summary>From the moment a load empties the world until all of the file is in place: no other file may be loaded meanwhile.</summary>
    internal bool BeingLoaded { get; set; }

    /// <summary>
    /// Goes up with every file put in place. Any handler of any event may load one: code that
    /// raised the event compares this and, if it has changed, stops, because what it was
    /// working on is no longer there.
    /// </summary>
    internal int LoadCount { get; private set; }

    private int _telling;        // how many cell events are being raised, one inside the other
    private int _stepLoads = -1; // LoadCount when the step begun by RunUntilLoaded began; -1 outside one

    private sealed class LoadedMeanwhileException : Exception { }

    private enum CellEvent : byte { Changed, Temperature, Gas }

    private int _holding;
    private bool _raisingHeld;
    private readonly Queue<(CellEvent Event, Int3 Cell)> _held = new();
    private readonly HashSet<(CellEvent Event, Int3 Cell)> _heldSet = new();

    /// <summary>
    /// Makes several changes that belong together, such as taking snow from one cell and putting
    /// it into another. Cell events are held back until all of it is done, and then raised in
    /// order, each cell once: a handler that saves, throws or loads finds a whole world. Inside
    /// another call, or a step of the world, they wait for the end of the outermost one. If
    /// <paramref name="changes"/> throws, the events about what it did change are still raised.
    /// Changes must not be made from <see cref="ChangedNow"/>.
    /// </summary>
    internal void InOneGo(Action changes)
    {
        _holding++;
        try { changes(); }
        finally
        {
            _holding--;
            if (_holding == 0) RaiseHeld();
        }
    }

    /// <summary>One at a time: if a handler throws, the rest are raised with the next ones; if it loads a file, they are void.</summary>
    private void RaiseHeld()
    {
        if (_raisingHeld) return; // a handler made changes of its own: their events join the queue being worked off
        _raisingHeld = true;
        try
        {
            while (_held.TryDequeue(out var next))
            {
                _heldSet.Remove(next);
                Raise(next.Event, next.Cell);
            }
        }
        finally { _raisingHeld = false; }
    }

    /// <summary>Tells the engine about a changed cell, and the game too unless events are being held back. False if a handler loaded a file.</summary>
    private bool Tell(CellEvent what, Int3 p)
    {
        (what switch
        {
            CellEvent.Changed => ChangedNow,
            CellEvent.Temperature => TemperatureChangedNow,
            _ => GasChangedNow,
        })?.Invoke(p);
        if (_holding == 0) return Raise(what, p);
        if (Handlers(what) != null && _heldSet.Add((what, p))) _held.Enqueue((what, p));
        return true;
    }

    private Action<Int3>? Handlers(CellEvent what) => what switch
    {
        CellEvent.Changed => Changed,
        CellEvent.Temperature => TemperatureChanged,
        _ => GasChanged,
    };

    /// <summary>
    /// Raises an event about a cell. If a handler loads a file, those after it are not called:
    /// the cell they would hear about is not there any more. False in that case.
    /// </summary>
    private bool Raise(CellEvent what, Int3 p)
    {
        if (Handlers(what) is not { } handlers) return true;
        int loads = LoadCount;
        _telling++;
        try
        {
            foreach (var handler in Delegate.EnumerateInvocationList(handlers))
            {
                handler(p);
                if (LoadCount != loads) break;
            }
        }
        finally { _telling--; }
        StopIfLoaded();
        return LoadCount == loads;
    }

    /// <summary>
    /// Runs a step of the world that ends at once when a file is loaded in it. Cell events wait
    /// for its end (<see cref="InOneGo"/>), but a game's own functions, such as those of a
    /// <see cref="Networks.WorldNetworkEnvironment"/>, are called in the middle of the work, and
    /// none of that may go on in the loaded world. False if a file was loaded, in the step or by a
    /// handler of the events after it.
    /// </summary>
    internal bool RunUntilLoaded(Action step)
    {
        var before = (_telling, _stepLoads);
        int loads = LoadCount;
        (_telling, _stepLoads) = (0, loads);
        InOneGo(() =>
        {
            try { step(); }
            catch (LoadedMeanwhileException) { }
            finally { (_telling, _stepLoads) = before; }
        });
        return LoadCount == loads;
    }

    /// <summary>Ends the step (<see cref="RunUntilLoaded"/>) if a file has been loaded since it began. For after calling a game's own function in one.</summary>
    internal void StopIfLoaded()
    {
        if (_telling == 0 && _stepLoads >= 0 && _stepLoads != LoadCount) throw new LoadedMeanwhileException();
    }

    /// <summary>
    /// For a <see cref="Reloaded"/> handler: does the file being put in place hold a block for
    /// this key? An owner that has events to raise can then leave its reset to the block.
    /// </summary>
    internal bool IsLoadingState(string key) => _loadingState != null && _loadingState.ContainsKey(key);

    /// <summary>
    /// Second phase, part two, after <see cref="Reloaded"/>: put the prepared state in place.
    /// Every block gets its turn even if one fails; failures are added to the list.
    /// </summary>
    internal void FinishCommitState(List<Exception> errors)
    {
        var prepared = _loadingState!;
        _loadingState = null;
        foreach (var (key, block) in prepared.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            try { block.Commit(); }
            catch (Exception ex) { errors.Add(new InvalidOperationException($"State block '{key}' could not be put in place", ex)); }
        }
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
