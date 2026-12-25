namespace Sim.Scenarios;

// Saving. Rules are definitions: triggers, objectives, stages, probes and zones are set up
// by the game again, like NPC archetypes, and the save holds only what changed while
// playing, by name. State values, tags and timers are saved whole.
//
// The block is read in the two phases World.AttachState asks for. Prepare reads and checks
// every byte and touches nothing. Commit cannot fail: clock, state, tags, timers and the
// outcome are in place at once; what belongs to a definition is handed to the definition
// of that name — at once if it exists, otherwise when it is added, until the first step
// after the load. What then matches nothing is dropped and listed in LoadMismatches;
// nothing here ever throws inside Simulation.Step.
public sealed partial class Scenario
{
    public const string StateKey = "scenario";
    // 2: zones gone while an event about them waits, and what waits inside waits share.
    // 3: where agents were last seen goes by id. Before, there was one entry for every id from 0 on: agents could not leave.
    internal const int StateVersion = 4;
    private const int MaxNameBytes = 4096;

    private sealed class Saved
    {
        public long Ticks, ClockTicks, Frac, DaySeconds, Overflows, Skipped;
        public int RateNum, RateDen, StageIndex;
        public bool Paused, Settled;
        public ScenarioOutcome Outcome;
        public string Reason = "", StageName = "";
        public readonly List<(string Name, StateKind Kind, long Number, string Text)> Values = new();
        public readonly List<(string Tag, int[] Ids)> Tags = new();
        public readonly List<ScenarioTimer> Timers = new();
        public readonly Dictionary<string, (bool Enabled, long Fired, long ReadyAt)> Triggers = new(StringComparer.Ordinal);
        public readonly Dictionary<string, (ObjectiveState State, long Progress, long Target)> Objectives = new(StringComparer.Ordinal);
        public readonly Dictionary<string, (long Reported, long Total)> Probes = new(StringComparer.Ordinal);
        public readonly List<(int Id, Int3 Cell)> Last = new();
        public readonly List<ZoneWatch.Seen> Zones = new(), Gone = new();
        public readonly List<Waiting> Queue = new();
        public readonly List<int> Roots = new();
        public readonly List<byte> RootDepth = new();
        public readonly List<int> RootOrigin = new(), RootTime = new(), RootMoments = new();
        public int SettleRoot = NothingHandled;
    }

    private Saved? _pending;
    private bool _loadPending;
    private bool _stagePending;
    private readonly List<string> _mismatches = new();

    /// <summary>
    /// A save was loaded and its state is still being matched to definitions: triggers,
    /// objectives, stages and probes added now take up what the save holds for their
    /// name. Ends with the first step, or with <see cref="FinishLoading"/>.
    /// </summary>
    public bool LoadPending => _loadPending;

    /// <summary>
    /// Where the last loaded save and the definitions did not match: a rule the save knows
    /// and the game no longer defines (its state is dropped), or one the game defines and
    /// the save does not know (it starts fresh). Complete once <see cref="LoadPending"/> is false.
    /// </summary>
    public IReadOnlyList<string> LoadMismatches => _mismatches;

    /// <summary>
    /// Raised after a load has replaced the scenario's state (or put it back to its start),
    /// for a UI to read everything anew and a game to tag its agents again: when the whole
    /// file is in place (<see cref="World.Loaded"/>), not while other parts are still on
    /// their way. Until then nothing that happens (entities appearing, the time mode being
    /// restored) counts as an event: it is the load's doing. From then on everything does,
    /// the first step included. No change events are raised for a load. A file loaded from
    /// inside a listener of another load can make this come twice for the same world.
    /// </summary>
    public event Action? Loaded;

    private void AttachSave()
    {
        Sim.World.AttachState(StateKey, StateVersion, Write, Prepare);
        AttachWays();
    }

    internal void NoteMismatch(string message) => _mismatches.Add(message);

    // ---- writing ----

    private void Write(BinaryWriter w)
    {
        w.Write(Clock.Ticks); w.Write(Clock.ClockTicks); w.Write(Clock.Frac);
        w.Write(Clock.RateNum); w.Write(Clock.RateDen); w.Write(Clock.DaySeconds); w.Write(Clock.Paused);
        w.Write((byte)Outcome); w.Write(OutcomeReason); w.Write(Overflows);
        w.Write(_pending != null && _stagePending ? _pending.StageIndex : Objectives.StageIndex);
        w.Write(_pending != null && _stagePending ? _pending.StageName : Objectives.CurrentStage?.Name ?? "");
        // (Saved while a stage's condition is being asked: it is asked again after loading.)
        w.Write(_pending != null ? _pending.Settled : Objectives.IsSettled && !_settling);
        State.Write(w);
        Timers.Write(w);

        // What a load has not handed to a definition yet is written again as it came.
        var triggers = new SortedDictionary<string, (bool, long, long)>(StringComparer.Ordinal);
        foreach (var t in Triggers.All) triggers[t.Name] = (t.Enabled, t.Fired, t.ReadyAt);
        if (_pending != null) foreach (var (name, v) in _pending.Triggers) triggers[name] = v;
        w.Write(triggers.Count);
        foreach (var (name, (enabled, fired, readyAt)) in triggers) { w.Write(name); w.Write(enabled); w.Write(fired); w.Write(readyAt); }

        var objectives = new SortedDictionary<string, (ObjectiveState, long, long)>(StringComparer.Ordinal);
        foreach (var o in Objectives.All) objectives[o.Name] = (o.State, o.Progress, o.Target);
        if (_pending != null) foreach (var (name, v) in _pending.Objectives) objectives[name] = v;
        w.Write(objectives.Count);
        foreach (var (name, (state, progress, target)) in objectives) { w.Write(name); w.Write((byte)state); w.Write(progress); w.Write(target); }

        var probes = new SortedDictionary<string, (long, long)>(StringComparer.Ordinal);
        foreach (var p in Probes.All) probes[p.Name] = (p.Reported, p.ReportedTotal);
        if (_pending != null) foreach (var (name, v) in _pending.Probes) probes[name] = v;
        w.Write(probes.Count);
        foreach (var (name, (reported, total)) in probes) { w.Write(name); w.Write(reported); w.Write(total); }

        Zones.Write(w);
        Zones.WriteGone(w, _handling ? _now.Subject as Zone : null, _queue);

        // Events that wait, the one being handled first, with how far its handling has got:
        // a save made inside a listener or an action goes on from there.
        w.Write(_queue.Count + (_handling ? 1 : 0));
        if (_handling)
        {
            var now = _now;
            now.Resume = _phase switch { 0 => 1, 1 => 2, _ => 3 };
            if (_phase == 3 && _cursor != null)
            {
                now.ResumeTrigger = _cursor.Name;
                now.ResumePriority = _cursor.Priority;
                now.ResumeSequence = _cursor.Sequence;
                // In the middle of a rule's action about several entities: that action again, for those still to do.
                var toDo = _cursorAction is ActionEvaluate or ActionAfter ? null : EntitiesStillToDo();
                now.ResumeAction = _cursorAction is ActionEvaluate or ActionAfter ? _cursorAction : toDo != null ? _cursorAction : _cursorAction + 1;
                now.ResumeIds = toDo;
            }
            else if (_phase != 3) now.ResumeTrigger = null;
            Write(w, now);
        }
        foreach (var waiting in _queue) Write(w, waiting);
        w.Write(_roots.Count);
        foreach (int left in _roots) w.Write(left);
        foreach (byte depth in _rootDepth) w.Write(depth);
        foreach (int origin in _rootOrigin) w.Write(origin);
        foreach (int time in _rootTime) w.Write(time);
        foreach (int moments in _rootMoments) w.Write(moments);
        w.Write(_settleRoot);
    }

    // With how far an event's handling has got: it is for listeners only.
    private const byte QuietBit = 0x80;

    private static void Write(BinaryWriter w, in Waiting q)
    {
        var e = q.Event;
        w.Write((byte)e.Kind); w.Write(e.Name ?? ""); w.Write(e.Agent); w.Write(e.Value); w.Write(e.Old);
        w.Write(e.Text != null);
        if (e.Text != null) w.Write(e.Text);
        w.Write(q.Root); w.Write((byte)(q.Resume | (q.Quiet ? QuietBit : 0)));
        w.Write(q.ResumeTrigger != null);
        if (q.ResumeTrigger != null) { w.Write(q.ResumeTrigger); w.Write(q.ResumePriority); w.Write(q.ResumeSequence); w.Write(q.ResumeAction);
            w.Write(q.ResumeIds?.Length ?? -1);
            if (q.ResumeIds != null) foreach (int id in q.ResumeIds) w.Write(id);
        }
    }

    // ---- reading: check everything, touch nothing ----

    private static InvalidDataException Bad(string what) => new($"Scenario state is damaged: {what}");

    private static string ReadName(BinaryReader r, string what)
    {
        string name = r.ReadString();
        if (name.Length == 0 || name.Length > MaxNameBytes) throw Bad($"{what} without a proper name");
        return name;
    }

    private static int ReadCount(BinaryReader r, int bytesEach, string what)
    {
        int count = r.ReadInt32();
        long left = r.BaseStream.Length - r.BaseStream.Position;
        if (count < 0 || (long)count * bytesEach > left) throw Bad($"impossible number of {what}");
        return count;
    }

    /// <summary>A time that leaves room to add to: nothing read from a file may overflow later.</summary>
    private static bool Sane(long time) => time >= 0 && time < 1L << 60;

    private static bool ReadBool(BinaryReader r)
    {
        byte b = r.ReadByte();
        return b <= 1 ? b == 1 : throw Bad("a yes-or-no value that is neither");
    }

    private Action Prepare(BinaryReader r, int version)
    {
        var s = Read(r, version);
        return () => Commit(s);
    }

    /// <summary>Reads a block as a load would and throws if it is damaged: for a file that arrives before anybody has used the scenario.</summary>
    internal static void CheckState(BinaryReader r, int version) => Read(r, version);

    private static void ReadZones(BinaryReader r, List<ZoneWatch.Seen> into)
    {
        int n = ReadCount(r, 6, "zones");
        string before = "";
        for (int i = 0; i < n; i++)
        {
            string name = ReadName(r, "a zone");
            if (i > 0 && StringComparer.Ordinal.Compare(before, name) >= 0) throw Bad("the order of the zones");
            before = name;
            var boxes = new Box3[ReadCount(r, 24, "boxes of a zone")];
            for (int b = 0; b < boxes.Length; b++)
            {
                boxes[b] = new Box3(new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32()), new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));
                if (!boxes[b].IsValid) throw Bad($"zone '{name}'");
            }
            into.Add(new ZoneWatch.Seen(name, boxes, null));
        }
    }

    private static Saved Read(BinaryReader r, int version)
    {
        var s = new Saved
        {
            Ticks = r.ReadInt64(), ClockTicks = r.ReadInt64(), Frac = r.ReadInt64(),
            RateNum = r.ReadInt32(), RateDen = r.ReadInt32(), DaySeconds = r.ReadInt64(), Paused = ReadBool(r),
        };
        if (s.Ticks < 0 || s.Ticks > ScenarioClock.Never || s.ClockTicks < 0 || s.ClockTicks > ScenarioClock.Never || s.RateNum < 0 || s.RateDen <= 0 || s.Frac < 0 || s.Frac >= s.RateDen
            || s.DaySeconds <= 0 || s.DaySeconds > ScenarioClock.MaxDaySeconds)
            throw Bad("the clock");
        byte outcome = r.ReadByte();
        if (outcome > (byte)ScenarioOutcome.Lost) throw Bad("the outcome");
        s.Outcome = (ScenarioOutcome)outcome;
        s.Reason = r.ReadString();
        s.Overflows = r.ReadInt64();
        s.StageIndex = r.ReadInt32();
        s.StageName = r.ReadString();
        s.Settled = ReadBool(r);
        if (s.Overflows < 0 || s.StageIndex < -1 || (s.StageIndex == -1 && s.StageName.Length > 0)) throw Bad("counters or the stage");

        var names = new HashSet<string>(StringComparer.Ordinal);
        int n = ReadCount(r, 3, "state values");
        for (int i = 0; i < n; i++)
        {
            string name = ReadName(r, "a state value");
            if (!names.Add(name)) throw Bad($"state value '{name}' twice");
            byte kind = r.ReadByte();
            switch (kind)
            {
                case (byte)StateKind.Flag: s.Values.Add((name, StateKind.Flag, ReadBool(r) ? 1 : 0, "")); break;
                case (byte)StateKind.Counter: s.Values.Add((name, StateKind.Counter, r.ReadInt64(), "")); break;
                case (byte)StateKind.Text: s.Values.Add((name, StateKind.Text, 0, r.ReadString())); break;
                default: throw Bad($"state value '{name}' of an unknown kind");
            }
        }

        names.Clear();
        n = ReadCount(r, 6, "tags");
        for (int i = 0; i < n; i++)
        {
            string tag = ReadName(r, "a tag");
            if (!names.Add(tag)) throw Bad($"tag '{tag}' twice");
            int[] ids = new int[ReadCount(r, 4, "tagged agents")];
            for (int k = 0; k < ids.Length; k++)
            {
                ids[k] = r.ReadInt32();
                if (ids[k] < 0 || (k > 0 && ids[k] <= ids[k - 1])) throw Bad($"the agents of tag '{tag}'");
            }
            s.Tags.Add((tag, ids));
        }

        names.Clear();
        n = ReadCount(r, 66, "timers");
        for (int i = 0; i < n; i++)
        {
            string name = ReadName(r, "a timer");
            if (!names.Add(name)) throw Bad($"timer '{name}' twice");
            byte flags = r.ReadByte();
            if (flags > 15) throw Bad($"timer '{name}'");
            var t = new ScenarioTimer(name)
            {
                Running = (flags & 1) != 0, Paused = (flags & 2) != 0, OnClock = (flags & 4) != 0, Daily = (flags & 8) != 0,
                Delay = r.ReadInt64(), At = r.ReadInt64(), Every = r.ReadInt64(), Until = r.ReadInt64(),
                Due = r.ReadInt64(), LeftWhenPaused = r.ReadInt64(), Fired = r.ReadInt64(), CycleStart = r.ReadInt64(),
            };
            // (Its time of day may lie beyond the day as it is now; then it does not come due.)
            // (What does not fit together — "daily" without a time of day, say — code can set on a timer after
            // adding it; such a timer does nothing odd and must not make a save that does not load.)
            if (t.At < -1 || t.Until < -1 || !Sane(t.At + 1) || !Sane(t.Until + 1) || !Sane(t.Delay) || !Sane(t.Every) || !Sane(t.Due) || !Sane(t.LeftWhenPaused)
                || t.Fired < 0 || !Sane(t.CycleStart) || (t.Paused && !t.Running))
                throw Bad($"timer '{name}'");
            s.Timers.Add(t);
        }
        s.Skipped = r.ReadInt64();
        if (s.Skipped < 0) throw Bad("the count of skipped timers");

        n = ReadCount(r, 19, "triggers");
        for (int i = 0; i < n; i++)
        {
            string name = ReadName(r, "a trigger");
            var value = (ReadBool(r), r.ReadInt64(), r.ReadInt64());
            if (value.Item2 < 0 || !Sane(value.Item3) || !s.Triggers.TryAdd(name, value)) throw Bad($"trigger '{name}'");
        }

        n = ReadCount(r, 19, "objectives");
        for (int i = 0; i < n; i++)
        {
            string name = ReadName(r, "an objective");
            byte state = r.ReadByte();
            long progress = r.ReadInt64(), target = r.ReadInt64();
            if (state > (byte)ObjectiveState.Withdrawn || target < 0 || !s.Objectives.TryAdd(name, ((ObjectiveState)state, progress, target)))
                throw Bad($"objective '{name}'");
        }

        n = ReadCount(r, 18, "probes");
        for (int i = 0; i < n; i++)
        {
            string name = ReadName(r, "a probe");
            long reported = r.ReadInt64(), total = r.ReadInt64();
            if (reported < -1 || reported > int.MaxValue || total < -1 || total > int.MaxValue || !s.Probes.TryAdd(name, (reported, total))) throw Bad($"probe '{name}'");
        }

        n = ReadCount(r, 13, "agents");
        for (int i = 0; i < n; i++)
        {
            bool known = version >= 3 || ReadBool(r);
            int id = version >= 3 ? r.ReadInt32() : i;
            if (id < 0 || (s.Last.Count > 0 && id <= s.Last[^1].Id)) throw Bad("the order of the agents in zones");
            var cell = new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
            if (known) s.Last.Add((id, cell));
        }
        // The zones as they were when agents were last looked at, with their cells: one that has
        // changed since (just before the save, or between the load and the first step) is noticed.
        ReadZones(r, s.Zones);
        // And zones that were removed while an event about them still waited: its listeners are told with them.
        if (version >= 2) ReadZones(r, s.Gone);

        n = ReadCount(r, 28, "waiting events");
        for (int i = 0; i < n; i++)
        {
            byte kind = r.ReadByte();
            if (kind > (byte)ScenarioEventKind.Room) throw Bad("an event of an unknown kind");
            string name = r.ReadString();
            int agent = r.ReadInt32();
            long value = r.ReadInt64(), old = r.ReadInt64();
            string? text = ReadBool(r) ? r.ReadString() : null;
            var q = new Waiting { Event = new ScenarioEvent((ScenarioEventKind)kind, name, agent, value, old, text), Root = r.ReadInt32(), Resume = r.ReadByte() };
            if (version >= 4 && (q.Resume & QuietBit) != 0) { q.Quiet = true; q.Resume &= 0x7f; }
            if (agent < -1 || q.Resume > 3 || (q.Resume > 0 && i > 0)) throw Bad("a waiting event");
            if (ReadBool(r))
            {
                q.ResumeTrigger = r.ReadString();
                q.ResumePriority = r.ReadInt32(); q.ResumeSequence = r.ReadInt64(); q.ResumeAction = r.ReadInt32();
                int ids = r.ReadInt32();
                if (q.Resume != 3 || q.ResumeAction < ActionEvaluate || ids < -1 || ids * 4L > r.BaseStream.Length - r.BaseStream.Position) throw Bad("a waiting event");
                if (ids >= 0)
                {
                    q.ResumeIds = new int[ids];
                    for (int k = 0; k < ids; k++) q.ResumeIds[k] = r.ReadInt32();
                }
            }
            s.Queue.Add(q);
        }
        n = ReadCount(r, 4, "allowances");
        for (int i = 0; i < n; i++)
        {
            int left = r.ReadInt32();
            if (left < -1) throw Bad("an allowance");
            s.Roots.Add(left);
        }
        foreach (var q in s.Queue)
            if (q.Root < 0 || q.Root >= s.Roots.Count) throw Bad("a waiting event");
        for (int i = 0; i < n; i++)
        {
            byte depth = r.ReadByte();
            if (version >= 4 && depth == HasWaited) { s.RootDepth.Add(depth); continue; }
            if (depth > MaxTimeDepth) throw Bad("an allowance");
            s.RootDepth.Add(depth);
        }
        // (Version 1 did not have these: each allowance then stands for itself.)
        for (int i = 0; i < n; i++)
        {
            int origin = version >= 2 ? r.ReadInt32() : i;
            if (origin < 0 || origin >= n) throw Bad("an allowance");
            s.RootOrigin.Add(origin);
        }
        for (int i = 0; i < n; i++)
        {
            int time = version >= 2 ? r.ReadInt32() : int.MaxValue;
            if (time < 0) throw Bad("an allowance");
            s.RootTime.Add(time);
        }
        // (Before version 4 moments were not counted.)
        for (int i = 0; i < n; i++)
        {
            int moments = version >= 4 ? r.ReadInt32() : int.MaxValue;
            if (moments < 0 && s.RootDepth[i] == 0) throw Bad("an allowance");
            s.RootMoments.Add(moments);
        }
        // The event the stages follow when they are next looked at; before version 4 always the last one handled.
        s.SettleRoot = version >= 4 ? r.ReadInt32() : NothingHandled;
        if (s.SettleRoot < OnlyQuiet || s.SettleRoot >= n) throw Bad("an allowance");

        return s;
    }

    // ---- putting it in place: cannot fail ----

    /// <summary>
    /// A file is being loaded (World.Reloaded, before any block is put in place): all
    /// run-time state goes back to its start. The file's scenario block, if it has one, then
    /// replaces that; a file without one (from before there was a scenario, or from a level
    /// without rules) leaves the scenario as freshly set up, whatever was played before.
    /// Tags are run-time state without a declared start: they are cleared, and a game that
    /// tags its agents when it sets up does so again on <see cref="Loaded"/>.
    /// </summary>
    private void ResetRun()
    {
        Epoch++;
        _thrown = null; // what a listener of the game that is gone threw is gone with it
        _handling = _settling = false; // whatever was being handled belonged to the game that is gone
        _cursor = null;
        _mismatches.Clear();
        _queue.Clear();
        _pending = null;
        _loadPending = _stagePending = false;
        Clock.Reset();
        Outcome = ScenarioOutcome.None;
        OutcomeReason = "";
        Overflows = 0;
        State.Reset();
        Timers.Reset();
        Triggers.Reset();
        Objectives.Reset();
        Zones.Reset();
        Probes.Reset();
        _roots.Clear(); _rootDepth.Clear(); _rootOrigin.Clear(); _rootTime.Clear(); _rootMoments.Clear();
        _settleRoot = NothingHandled;
        // Quiet until the file is in place (World.Loaded).
        _loading = true;
    }

    private void OnWorldLoaded()
    {
        // (A file loaded by a listener inside another load makes this come twice; that does no harm.)
        _loading = false;
        // Every listener hears it, also when one before it throws; the first exception goes on to the load.
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? first = null;
        foreach (var hear in Delegate.EnumerateInvocationList(Loaded))
        {
            try { hear(); }
            catch (Exception x) { first ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(x); }
        }
        first?.Throw();
    }

    private void Commit(Saved s)
    {
        Epoch++;
        _thrown = null; // what a listener of the game that is gone threw is gone with it
        _handling = _settling = false;
        _cursor = null;
        _mismatches.Clear();
        _queue.Clear();
        foreach (var q in s.Queue) _queue.Enqueue(q);
        _roots.Clear();
        // (An allowance is never more than the limit, whatever a file says.)
        foreach (int left in s.Roots) _roots.Add(Math.Min(left, MaxEventsPerStep));
        _rootDepth.Clear();
        _rootDepth.AddRange(s.RootDepth);
        _rootOrigin.Clear();
        _rootOrigin.AddRange(s.RootOrigin);
        _rootTime.Clear();
        foreach (int time in s.RootTime) _rootTime.Add(Math.Min(time, MaxEventsPerStep));
        _rootMoments.Clear();
        foreach (int moments in s.RootMoments) _rootMoments.Add(Math.Min(moments, MaxMomentsPerStep));
        _settleRoot = s.SettleRoot;
        // The clock is state: where it stands, its rate and the length of its day are the save's.
        Clock.Ticks = s.Ticks; Clock.ClockTicks = s.ClockTicks; Clock.Frac = s.Frac;
        Clock.RateNum = s.RateNum; Clock.RateDen = s.RateDen; Clock.DaySeconds = s.DaySeconds; Clock.Paused = s.Paused;
        Clock.Recalculate();
        Outcome = s.Outcome;
        OutcomeReason = s.Reason;
        Overflows = s.Overflows;
        State.Restore(s.Values, s.Tags, _mismatches);
        Timers.Restore(s.Timers, s.Skipped, _mismatches);
        Zones.Restore(s.Last, s.Zones, s.Gone);
        Probes.RebuildAll();

        _pending = s;
        _loadPending = true;
        _stagePending = true;
        foreach (var t in Triggers.All) ClaimPending(t);
        foreach (var o in Objectives.All) ClaimPending(o);
        foreach (var p in Probes.All) ClaimPending(p);
        ClaimPendingStage();
        Objectives.MarkSettled(s.Settled);
        // Part of a load: quiet until all of it is in place. (Not when the scenario is only made
        // after the load and takes up its block then: nothing else is on its way.)
        if (!_constructing) _loading = true;
    }

    internal void ClaimPending(Trigger t)
    {
        if (_pending == null) return;
        if (_pending.Triggers.Remove(t.Name, out var v)) (t.Enabled, t.Fired, t.ReadyAt) = v;
        else
        {
            (t.Enabled, t.Fired, t.ReadyAt) = (t.StartEnabled, 0, 0);
            _mismatches.Add($"trigger '{t.Name}' is not in the save; it starts fresh");
        }
    }

    internal void ClaimPending(Objective o)
    {
        if (_pending == null) return;
        if (_pending.Objectives.Remove(o.Name, out var v))
        {
            (o.State, o.Progress) = (v.State, v.Progress);
            if (o.Probe != null) o.Target = v.Target;
        }
        else
        {
            (o.State, o.Progress) = (o.StartState, o.Counter != null ? State.Counter(o.Counter) : 0);
            _mismatches.Add($"objective '{o.Name}' is not in the save; it starts fresh");
        }
    }

    internal void ClaimPending(Probe p)
    {
        if (_pending == null) return;
        p.Rebuild = true;
        if (_pending.Probes.Remove(p.Name, out var reported)) (p.Reported, p.ReportedTotal) = reported;
        else
        {
            p.Reported = p.ReportedTotal = -1;
            _mismatches.Add($"probe '{p.Name}' is not in the save; it starts fresh");
        }
    }

    /// <summary>The game has chosen a stage itself: the one in the save is not looked for any more.</summary>
    internal void StageChosen() => _stagePending = false;

    /// <summary>Finds the saved stage among the stages defined so far, by name.</summary>
    internal void ClaimPendingStage()
    {
        if (_pending == null || !_stagePending) return;
        var stages = Objectives.Stages;
        if (_pending.StageIndex < 0)
        {
            Objectives.StageIndex = -1;
            _stagePending = false;
        }
        else if (_pending.StageName.Length == 0) Objectives.StageIndex = stages.Count; // all complete; more may still be added
        else
        {
            int index = -1;
            for (int i = 0; i < stages.Count; i++)
                if (stages[i].Name == _pending.StageName) index = i;
            if (index < 0) Objectives.StageIndex = Math.Min(_pending.StageIndex, stages.Count);
            else
            {
                Objectives.StageIndex = index;
                _stagePending = false;
            }
        }
    }

    /// <summary>
    /// Ends the matching of a loaded save to definitions now instead of at the next step:
    /// call it after setting up all rules to read <see cref="LoadMismatches"/> right away.
    /// </summary>
    public IReadOnlyList<string> FinishLoading()
    {
        if (_loadPending) FinishLoad();
        return _mismatches;
    }

    private void FinishLoad()
    {
        _loadPending = false;
        if (_pending is not { } s) return;
        ClaimPendingStage();
        if (_stagePending && s.StageIndex >= 0 && s.StageName.Length > 0)
            _mismatches.Add($"stage '{s.StageName}' of the save is not defined; continuing at stage {Objectives.StageIndex}");
        foreach (var name in s.Triggers.Keys.Order(StringComparer.Ordinal)) _mismatches.Add($"trigger '{name}' of the save is not defined; its state is dropped");
        foreach (var name in s.Objectives.Keys.Order(StringComparer.Ordinal)) _mismatches.Add($"objective '{name}' of the save is not defined; its state is dropped");
        foreach (var name in s.Probes.Keys.Order(StringComparer.Ordinal)) _mismatches.Add($"probe '{name}' of the save is not defined; its state is dropped");
        // Rules about zones the loaded world does not have: they stand, and wait for the zone.
        var zones = Sim.World.Zones;
        foreach (var t in Triggers.All)
            if (t.On.Kind is ScenarioEventKind.RegionEnter or ScenarioEventKind.RegionLeave && t.On.Name != null && !zones.Has(t.On.Name))
                _mismatches.Add($"trigger '{t.Name}' waits for zone '{t.On.Name}', which the loaded world does not have");
        foreach (var p in Probes.All)
            if (!zones.Has(p.Zone)) _mismatches.Add($"probe '{p.Name}' looks at zone '{p.Zone}', which the loaded world does not have");
        foreach (string name in _zonesNamedWhilePending)
            if (!zones.Has(name) && !_mismatches.Exists(m => m.Contains($"zone '{name}'")))
                _mismatches.Add($"the rules name zone '{name}', which the loaded world does not have");
        _zonesNamedWhilePending.Clear();
        _pending = null;
        _stagePending = false;
    }
}
