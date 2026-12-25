using System.Runtime.ExceptionServices;
namespace Sim;

// State that belongs to something attached to the world (a simulation's clock and work
// list, a game's own records) and has to be saved with it for a save to continue exactly.
public sealed partial class World
{
    private sealed record StateOwner(int Version, Action<BinaryWriter> Save, Func<BinaryReader, int, Action> Prepare, bool Optional = false);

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
    public void AttachState(string key, int version, Action<BinaryWriter> save, Func<BinaryReader, int, Action> prepare) =>
        Attach(key, new StateOwner(version, save, prepare));

    /// <summary>
    /// As <see cref="AttachState(string, int, Action{BinaryWriter}, Func{BinaryReader, int, Action})"/>,
    /// for an owner that is always there but seldom has anything to say: when
    /// <paramref name="save"/> writes nothing, the file gets no block for it. Such a file puts
    /// the owner back to its defaults through <see cref="Reloaded"/>, like any without the block.
    /// </summary>
    public void AttachOptionalState(string key, int version, Action<BinaryWriter> save, Func<BinaryReader, int, Action> prepare) =>
        Attach(key, new StateOwner(version, save, prepare, Optional: true));

    private void Attach(string key, StateOwner owner)
    {
        if (owner.Version < 1) throw new ArgumentOutOfRangeException(nameof(owner), "A state block's version starts at 1");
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
    internal (int Version, byte[] Bytes)? UnclaimedState(string key) => _unclaimedState.TryGetValue(key, out var block) ? block : null;

    internal List<(string Key, int Version, byte[] Bytes)> CollectState()
    {
        var list = new List<(string, int, byte[])>();
        foreach (var (key, owner) in _state)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) owner.Save(w);
            if (owner.Optional && ms.Length == 0) continue;
            list.Add((key, owner.Version, ms.ToArray()));
        }
        // Blocks nobody has claimed are carried along, so loading and saving again loses nothing.
        foreach (var (key, block) in _unclaimedState)
            list.Add((key, block.Version, block.Bytes));
        list.Sort((a, b) => StringComparer.Ordinal.Compare(a.Item1, b.Item1));
        return list;
    }

    /// <summary>First phase of loading: every owner checks its block. Changes nothing; throws if any block is bad.</summary>
    /// <summary>
    /// Raised before the blocks of a file are read and checked, and after all of them were:
    /// for owners of blocks that refer to each other. A handler of the second throws
    /// <see cref="InvalidDataException"/> if they do not agree, which fails the load like a bad block.
    /// </summary>
    internal event Action? StatePreparing, StatePrepared;

    internal Dictionary<string, (int Version, byte[] Bytes, Action Commit)> PrepareState(List<(string Key, int Version, byte[] Bytes)> blocks)
    {
        var prepared = new Dictionary<string, (int, byte[], Action)>();
        var seen = new HashSet<string>();
        StatePreparing?.Invoke();
        foreach (var (key, version, bytes) in blocks)
        {
            if (!seen.Add(key)) throw new InvalidDataException($"World file holds state block '{key}' twice");
            if (_state.TryGetValue(key, out var owner)) prepared[key] = (version, bytes, Prepare(key, owner, version, bytes));
            else if (_stateChecks.TryGetValue(key, out var check)) Prepare(key, check, version, bytes);
        }
        // What one block says about another (ids it refers to) can only be checked when both were read.
        StatePrepared?.Invoke();
        return prepared;
    }

    /// <summary>
    /// Second phase, part one: the world's content is in place. From here on the blocks of the
    /// new file are the ones an attaching owner gets; those of the file before are gone.
    /// </summary>
    internal void BeginCommitState(List<(string Key, int Version, byte[] Bytes)> blocks, Dictionary<string, (int Version, byte[] Bytes, Action Commit)> prepared)
    {
        LoadCount++;
        NoteWayChange();
        DropHeld(); // it is about cells that are gone
        _unclaimedState.Clear();
        foreach (var (key, version, bytes) in blocks)
            if (!prepared.ContainsKey(key)) _unclaimedState[key] = (version, bytes);
        _loadingState = prepared;
    }

    /// <summary>From the moment a load empties the world until all of the file is in place: no other file may be loaded meanwhile.</summary>
    internal bool BeingLoaded { get; set; }

    // ---- questions to the game ----
    //
    // Some of a game's functions only answer a question: whether somebody can work a lock, what it is worth not to go
    // somewhere, how far somebody can throw. They are asked in the middle of something that goes on with the answer,
    // such as a search for a way or an order to a whole group, and that cannot go on in another world. So no file may be
    // loaded meanwhile: that is refused where it is tried (WorldSerializer.LoadInto), and nothing has happened yet.

    /// <summary>Functions that ask, by an order they give, to be asked again, and so on. More than this never ends.</summary>
    private const int MostNested = 16;

    /// <summary>How many of a game's functions are being asked, one from within the other.</summary>
    internal int BeingAsked { get; private set; }

    /// <summary>One of them has failed. For whoever has set this to false before.</summary>
    internal bool AnswerFailed { get; set; }

    internal T Ask<TA, T>(Func<TA, T> rule, TA a)
    {
        BeginAsking();
        try { return rule(a); }
        catch { AnswerFailed = true; throw; }
        finally { BeingAsked--; }
    }

    internal T Ask<TA, TB, T>(Func<TA, TB, T> rule, TA a, TB b)
    {
        BeginAsking();
        try { return rule(a, b); }
        catch { AnswerFailed = true; throw; }
        finally { BeingAsked--; }
    }

    internal T Ask<TA, TB, TC, T>(Func<TA, TB, TC, T> rule, TA a, TB b, TC c)
    {
        BeginAsking();
        try { return rule(a, b, c); }
        catch { AnswerFailed = true; throw; }
        finally { BeingAsked--; }
    }

    private void BeginAsking()
    {
        if (BeingAsked >= MostNested)
        {
            AnswerFailed = true;
            throw new InvalidOperationException("One of the game's functions gives an order or looks for a way, for which it is asked again, without end.");
        }
        BeingAsked++;
    }

    /// <summary>
    /// Goes up with every file put in place. Any handler of any event may load one: code that
    /// raised the event compares this and, if it has changed, stops, because what it was
    /// working on is no longer there.
    /// </summary>
    internal int LoadCount { get; private set; }

    /// <summary>What can be held back: news about a cell (the first four), and news about an entity.</summary>
    internal enum Event : byte { Changed, Temperature, Gas, Blocking, Added, Moved, State, Removed }

    /// <param name="Depth">0 for what was done from outside; one more than the event whose handler did it otherwise.</param>
    /// <param name="By">Whose doing it is; see EntityNews.cs. (Not known for cells.)</param>
    private readonly record struct News(Event What, Int3 Cell, Entity? Entity, string? Key, int Depth, Agent? By = null);

    private int _holding;
    private bool _raisingHeld;
    private int _depth; // of the event being raised
    private long _answersLeft; // while events are raised: how many more changes handlers may make
    private Exception? _endless; // handlers that never stop have been found out, and the queue is given up
    private readonly Queue<News> _held = new();
    private readonly HashSet<Int3>[] _heldCells = { new(), new(), new(), new() }; // by event: what about cells is waiting

    private void DropHeld()
    {
        _held.Clear();
        foreach (var cells in _heldCells) cells.Clear();
    }

    /// <summary>Handlers that answer each other this often in a row are taken for ones that never stop.</summary>
    internal const int MaxAnswers = 100_000;
    /// <summary>
    /// So many changes by handlers are allowed in answer to one change, and <see cref="AnswersEach"/> more
    /// for every event of that change itself: several for every cell of the largest world. Handlers that change a
    /// whole room each time reach this long before <see cref="MaxAnswers"/>. The change itself may be as large as it likes.
    /// </summary>
    private const int MaxAnswersInAll = 2_000_000, AnswersEach = 8;
    /// <summary>The room the queue keeps for the next time; what one large change needed beyond it is given back.</summary>
    private const int KeptRoom = 65_536;

    /// <summary>
    /// Makes several changes that belong together, such as taking snow from one cell and putting
    /// it into another. Events about cells and entities are held back until all of it is done, and
    /// then raised in order, each cell once: a handler that saves, throws or loads finds a whole world. Inside
    /// another call, or a step of the world, they wait for the end of the outermost one. If
    /// <paramref name="changes"/> throws, the events about what it did change are still raised.
    /// Changes must not be made from <see cref="ChangedNow"/>.
    /// </summary>
    internal void InOneGo(Action changes) => ChangeAndTell(changes);

    /// <summary>
    /// <see cref="InOneGo"/>, and then what else there is to say about the change, one by one.
    /// Everything is said also if a handler of something before it failed; what failed is thrown
    /// at the end. If a handler loads a file, the rest is void. If <paramref name="changes"/>
    /// itself throws, there is nothing to say but the events about what it did change.
    /// </summary>
    internal void ChangeAndTell(Action changes, params ReadOnlySpan<Action> say)
    {
        int loads = LoadCount;
        List<Exception>? errors = null;
        bool done = false;
        BeginChange();
        try
        {
            changes();
            done = true;
        }
        catch (Exception e) { Note(e, ref errors); }
        try { EndChange(); }
        catch (Exception e) { Note(e, ref errors); }
        using var nobody = As(null); // as while any news is told
        if (done)
            foreach (var one in say)
            {
                if (LoadCount != loads) break;
                try { one(); }
                catch (Exception e) { Note(e, ref errors); }
            }
        Throw(errors);
    }

    internal static void Note(Exception e, ref List<Exception>? errors) => (errors ??= new()).Add(e);

    /// <summary>The one failure as it is, or all of them together, side by side also if some came together already.</summary>
    internal static void Throw(List<Exception>? errors)
    {
        if (errors == null) return;
        if (errors.Count == 1) ExceptionDispatchInfo.Throw(errors[0]);
        var all = new List<Exception>();
        foreach (var e in errors)
            if (e is AggregateException several) all.AddRange(several.Flatten().InnerExceptions);
            else all.Add(e);
        throw new AggregateException("Several things failed in a change of the world and in telling of it", all);
    }

    /// <summary><see cref="InOneGo"/> without a delegate, for what runs every step. <see cref="EndChange"/> has to follow, also after an exception.</summary>
    internal void BeginChange() => _holding++;

    /// <summary>False between <see cref="BeginChange"/> and <see cref="EndChange"/>: only the world may be changed then, and no event raised.</summary>
    internal bool IsWhole => _holding == 0;

    internal void EndChange()
    {
        if (--_holding == 0 && _held.Count > 0) RaiseHeld();
    }

    /// <summary>All of them, each to every listener, also if one throws: that comes out at the end. If one loads a file, the rest are void.</summary>
    private void RaiseHeld()
    {
        if (_raisingHeld) return; // a handler made changes of its own: their events join the queue being worked off
        List<Exception>? errors = null;
        int most = _held.Count;
        _answersLeft = MaxAnswersInAll + (long)AnswersEach * most;
        _raisingHeld = true;
        try
        {
            while (_held.TryDequeue(out var next))
            {
                if (next.Entity == null) _heldCells[(int)next.What].Remove(next.Cell);
                _depth = next.Depth;
                Raise(next, ref errors);
                if (_held.Count > most) most = _held.Count;
            }
        }
        finally
        {
            _raisingHeld = false;
            _depth = 0;
            if (_endless != null) Note(_endless, ref errors);
            _endless = null;
        }
        if (most > KeptRoom)
        {
            _held.TrimExcess();
            foreach (var cells in _heldCells) cells.TrimExcess();
        }
        Throw(errors);
    }

    /// <summary>
    /// Tells the engine about a cell at once. The game is told when the change it is part of is
    /// whole and after everything that already waits, so a handler's own changes never call
    /// handlers inside one another. False if a handler loaded a file.
    /// </summary>
    internal bool Tell(Event what, Int3 p)
    {
        if (what is Event.Changed or Event.Blocking) NoteWayChange();
        (what switch
        {
            Event.Changed => ChangedNow,
            Event.Temperature => TemperatureChangedNow,
            Event.Gas => GasChangedNow,
            _ => Entities.BlockingChangedNow,
        })?.Invoke(p);
        // (Once the queue is given up nothing may be marked as waiting in it: nobody would ever hear of that cell again.)
        if (CellHandlers(what) == null || GivenUp(what, p, null, null) || !_heldCells[(int)what].Add(p)) return true;
        return Enqueue(new News(what, p, null, null, NextDepth));
    }

    /// <summary>As <see cref="Tell(Event, Int3)"/>, about an entity.</summary>
    internal bool Tell(Event what, Entity e, string? key = null)
    {
        Entities.Now?.Invoke(what, e, key);
        Entities.Noted?.Invoke(what, e, key);
        if (Entities.Handlers(what) == null && Entities.ChangeHandlers == null || GivenUp(what, default, e, key)) return true;
        return Enqueue(new News(what, default, e, key, NextDepth, _acting)); // who it is matters now and not when it is told
    }

    private int NextDepth => _raisingHeld ? _depth + 1 : 0;

    /// <summary>
    /// Is nothing more told, because handlers never stop? This is where they are found out. It is
    /// not thrown from here: whoever is making the change finishes it first.
    /// </summary>
    private bool GivenUp(Event what, Int3 cell, Entity? e, string? key)
    {
        if (_endless != null) return true;
        if (!_raisingHeld || _depth < MaxAnswers && --_answersLeft >= 0) return false;
        DropHeld();
        string last = e != null ? $"{e} ({key ?? what.ToString()})" : $"cell {cell.X},{cell.Y},{cell.Z} ({what})";
        _endless = new InvalidOperationException($"Handlers of changes of the world set each other off without end; the last was {last}. Events still waiting were dropped.");
        return true;
    }

    private bool Enqueue(in News news)
    {
        _held.Enqueue(news);
        if (_holding > 0 || _raisingHeld) return true;
        int loads = LoadCount;
        RaiseHeld();
        return LoadCount == loads;
    }

    private Action<Int3>? CellHandlers(Event what) => what switch
    {
        Event.Changed => Changed,
        Event.Temperature => TemperatureChanged,
        Event.Gas => GasChanged,
        _ => Entities.BlockingHandlers,
    };

    /// <summary>
    /// Raises an event, to every listener even if one before it fails. If a handler loads a file,
    /// those after it are not called: the cell or entity they would hear about is not there any more.
    /// News about an entity goes to the event with a name of its own first, then to <see cref="EntityStore.Changed"/>.
    /// </summary>
    private void Raise(in News news, ref List<Exception>? errors)
    {
        int loads = LoadCount;
        using var nobody = As(null); // see EntityNews.cs
        if (news.Entity == null)
        {
            if (CellHandlers(news.What) is not { } handlers) return;
            foreach (var handler in Delegate.EnumerateInvocationList(handlers))
            {
                try { handler(news.Cell); }
                catch (Exception e) { Note(e, ref errors); }
                if (LoadCount != loads) return;
            }
            return;
        }
        foreach (var handler in Delegate.EnumerateInvocationList(Entities.Handlers(news.What)))
        {
            try
            {
                if (handler is Action<Entity, string> state) state(news.Entity, news.Key!);
                else ((Action<Entity>)handler)(news.Entity);
            }
            catch (Exception e) { Note(e, ref errors); }
            if (LoadCount != loads) return;
        }
        if (Entities.ChangeHandlers is not { } all) return;
        var kind = news.What switch
        {
            Event.Added => EntityChangeKind.Added,
            Event.Moved => EntityChangeKind.Moved,
            Event.State => EntityChangeKind.State,
            _ => EntityChangeKind.Removed,
        };
        var change = new EntityChange(kind, news.Entity, news.Key, news.By);
        foreach (var handler in Delegate.EnumerateInvocationList(all))
        {
            try { handler(change); }
            catch (Exception e) { Note(e, ref errors); }
            if (LoadCount != loads) return;
        }
    }

    /// <summary>
    /// For saving and loading. In the middle of a change only a game's own functions are called,
    /// those that networks take from and give to: a file written there would hold half a step.
    /// </summary>
    internal void RequireWhole()
    {
        if (_holding > 0)
            throw new InvalidOperationException("The world is in the middle of a change. Save or load from an event such as World.Changed instead, or after the step.");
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
            PuttingStateInPlace = true;
            try { block.Commit(); }
            catch (Exception ex) { errors.Add(new InvalidOperationException($"State block '{key}' could not be put in place", ex)); }
            finally { PuttingStateInPlace = false; }
        }
    }

    /// <summary>True while a load puts saved state in place: what is announced then is no change to what the file says.</summary>
    internal bool PuttingStateInPlace { get; private set; }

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
