using Sim.Ai;

namespace Sim;

/// <summary>
/// What a group sees, reached as <see cref="Simulation.Sight"/>. Two ways to ask:
///
/// - <see cref="Sees(Agent, SightTarget)"/> and <see cref="AnyoneSees"/> work the answer out
///   there and then. A game that moves a doll while nobody looks asks this right before it does.
/// - A <see cref="Watch"/> is a standing question. It is looked at <see cref="LookInterval"/>
///   ticks of simulated time apart, tells when the answer changes (<see cref="Changed"/>, and the
///   scenario event "seen") and knows for how long nobody has seen the thing.
///
/// What counts as seeing is what counts for NPCs (Simulation.Sight.cs): view, range, a clear
/// line, light. A cell is seen if there is a clear line to its middle; a thing in cells if one
/// of its cells is; one on a face if the cell on a side it can be seen from is, so a shut door is seen from both sides;
/// one in somebody's hands if its bearer is. What flies is seen in the cell it passes; what is in a bag, a chest or nowhere is not seen.
///
/// Watches are part of the save, definition and all, so one that a game makes while playing is
/// there after a load. Those given with the rules of a level are there after any load, unless the
/// save says that the game had ended or replaced them.
/// </summary>
public sealed class SightSim
{
    public const string SystemName = "sight";
    /// <summary>In <see cref="StepPhase.AfterAgents"/>: before the rules toolkit (50) and scenario logic (100), which may ask.</summary>
    public const int SystemOrder = 42;
    /// <summary>Ticks of simulated time between two looks of a watch.</summary>
    public const int LookInterval = Simulation.MaterialInterval;

    internal const string StateKey = "sight";
    // 2: which watches of the level's rules the game has ended.
    internal const int StateVersion = 2;

    private readonly Simulation _sim;
    private readonly List<SightWatch> _watches = new(); // in the order they were made
    private readonly List<SightWatchDef> _ofRules = new(); // what the rules of the level state, whether it runs or not
    private readonly List<string> _ended = new(); // those of them that the game has ended or replaced
    private readonly List<Int3> _cells = new();
    private readonly List<FaceRef> _faces = new();
    private int _nextNumber = 1;
    private long _named; // goes up when an entity comes, goes or is renamed

    internal SightSim(Simulation sim)
    {
        _sim = sim;
        sim.World.Entities.Now += (what, _, key) =>
        {
            if (what is World.Event.Added or World.Event.Removed || what == World.Event.State && key == Scenarios.Scenario.EntityNameKey) _named++;
        };
        sim.World.Entities.ResetNow += () => _named++;
        sim.World.Reloaded += () => Restore(null);
        sim.World.AttachOptionalState(StateKey, StateVersion, Save, (r, version) =>
        {
            var saved = Read(r, version);
            return () => Restore(saved);
        });
        sim.AddSightSystem(info => Step(info.Elapsed));
    }

    /// <summary>All watches, in the order they were made.</summary>
    public IReadOnlyList<SightWatch> Watches => _watches;

    /// <summary>
    /// Something came into the sight of those who watch for it (true) or has gone out of it for as
    /// long as the watch says (false). Told of one watch after the other, right after its look;
    /// a new watch tells once how things stand. A handler may do anything; a watch it makes is
    /// first looked at in a later step.
    /// </summary>
    public event Action<SightWatch, bool>? Changed;

    // ---- asking ----

    /// <summary>Does this agent see it right now, with the eyes given or its own? Nobody sees itself.</summary>
    public bool Sees(Agent viewer, SightTarget target, SenseConfig? eyes = null)
    {
        if (!viewer.Present) return false;
        var with = eyes ?? _sim.SensesOf(viewer);
        var entities = _sim.World.Entities;
        switch (target.Kind)
        {
            case SightTargetKind.Cell: return SeesCell(viewer, with, target.Cell);
            case SightTargetKind.Entity: return entities.Get(target.Id) is { } thing && SeesThing(viewer, with, thing);
            case SightTargetKind.Agent: return _sim.AgentById(target.Id) is { } other && SeesAgent(viewer, with, other);
            case SightTargetKind.Zone:
                if (target.Name == null || !_sim.World.Zones.TryGet(target.Name, out var zone)) return false;
                for (int i = 0; i < zone.Boxes.Count; i++)
                    if (SeesInto(viewer, with, zone.Boxes[i])) return true;
                return false;
            case SightTargetKind.Named:
                foreach (var e in entities.All)
                    if (Scenarios.Scenario.HandleOf(e) == target.Name && SeesThing(viewer, with, e)) return true;
                return false;
            default:
                foreach (var a in _sim.AgentList)
                    if (_sim.HasTag(a, target.Name!) && SeesAgent(viewer, with, a)) return true;
                return false;
        }
    }

    /// <summary>The first of the group (by id) that sees it right now, or null if nobody does.</summary>
    public Agent? WhoSees(Viewers group, SightTarget target, SenseConfig? eyes = null)
    {
        ArgumentNullException.ThrowIfNull(group);
        foreach (var a in _sim.AgentList)
            if (a.Present && Belongs(a, group) && Sees(a, target, eyes)) return a;
        return null;
    }

    /// <summary>Does anybody of the group see it right now?</summary>
    public bool AnyoneSees(Viewers group, SightTarget target, SenseConfig? eyes = null) => WhoSees(group, target, eyes) != null;

    /// <summary>Does this agent see into any cell of a box?</summary>
    public bool SeesInto(Agent viewer, Box3 box, SenseConfig? eyes = null) => viewer.Present && SeesInto(viewer, eyes ?? _sim.SensesOf(viewer), box);

    internal bool Belongs(Agent agent, Viewers group)
    {
        for (int i = 0; i < group.Agents.Count; i++)
            if (group.Agents[i] == agent.Id) return true;
        for (int i = 0; i < group.Tags.Count; i++)
            if (_sim.HasTag(agent, group.Tags[i])) return true;
        return false;
    }

    private bool SeesCell(Agent viewer, SenseConfig eyes, Int3 cell) => _sim.NoticeabilityOf(viewer, eyes, cell, inDark: false) > 0;

    private bool SeesAgent(Agent viewer, SenseConfig eyes, Agent other) => other != viewer && _sim.NoticeabilityOf(viewer, eyes, other) > 0;

    private bool SeesInto(Agent viewer, SenseConfig eyes, Box3 box)
    {
        // Only as much of the box as is within range: a zone may be the whole map.
        var at = viewer.Cell;
        double range = Math.Min(eyes.ViewRange, 1 << 20);
        if (!(range > 0)) return false;
        int reach = (int)Math.Ceiling(range) + 2;
        for (long y = Math.Max(box.Min.Y, (long)at.Y - reach); y <= Math.Min(box.Max.Y, (long)at.Y + reach); y++)
        for (long z = Math.Max(box.Min.Z, (long)at.Z - reach); z <= Math.Min(box.Max.Z, (long)at.Z + reach); z++)
        for (long x = Math.Max(box.Min.X, (long)at.X - reach); x <= Math.Min(box.Max.X, (long)at.X + reach); x++)
            if (SeesCell(viewer, eyes, new Int3((int)x, (int)y, (int)z))) return true;
        return false;
    }

    private bool SeesThing(Agent viewer, SenseConfig eyes, Entity thing)
    {
        switch (thing.Placement)
        {
            case EntityPlacement.Held:
                return thing.HolderId == viewer.Id || _sim.AgentById(thing.HolderId) is { } bearer && SeesAgent(viewer, eyes, bearer);
            case EntityPlacement.Cells:
                _cells.Clear();
                EntityStore.Footprint(thing.Def, thing.Cell, thing.Rotation, _cells);
                foreach (var cell in _cells)
                    if (SeesCell(viewer, eyes, cell)) return true;
                return false;
            case EntityPlacement.Face:
                _faces.Clear();
                EntityStore.Faces(thing.Def, thing.Cell, thing.Axis, _faces);
                foreach (var face in _faces)
                    if (thing.Side != FaceSide.Negative && SeesCell(viewer, eyes, face.Cell)
                        || thing.Side != FaceSide.Positive && SeesCell(viewer, eyes, face.Opposite)) return true;
                return false;
            default: return _sim.FlyingIn(thing) is { } passing && SeesCell(viewer, eyes, passing);
        }
    }

    // ---- watches ----

    public SightWatch? Find(string name)
    {
        foreach (var w in _watches)
            if (w.Name == name) return w;
        return null;
    }

    /// <summary>
    /// Begins to watch. One of the same name is replaced; stated again just as it was, it goes on
    /// as if nothing had been said. It is first looked at within <see cref="LookInterval"/> ticks.
    /// </summary>
    public SightWatch Watch(SightWatchDef def)
    {
        ArgumentNullException.ThrowIfNull(def);
        return Begin(def, ofRules: false);
    }

    /// <summary>
    /// A watch that belongs to the rules of the level: a load puts it back to its beginning, or to what the file says, and does not end it.
    /// Where the rules are read after a load, the file may say that the game had ended it: so it stays.
    /// </summary>
    internal void WatchForRules(SightWatchDef def, bool afterLoad)
    {
        int stated = _ofRules.FindIndex(d => d.Name == def.Name);
        if (stated >= 0) _ofRules[stated] = def;
        else _ofRules.Add(def);
        if (afterLoad && _ended.Contains(def.Name)) return;
        Begin(def, ofRules: true);
        _ended.Remove(def.Name); // afterwards: one that it replaces is not one the game has ended
    }

    /// <summary>The watches that the rules of the level state, also those that the game has ended.</summary>
    internal IReadOnlyList<SightWatchDef> OfRules => _ofRules;

    /// <summary>Do the rules know a watch of this name, running or ended?</summary>
    internal bool Knows(string name) => Find(name) != null || _ofRules.Exists(d => d.Name == name);

    private SightWatch Begin(SightWatchDef def, bool ofRules)
    {
        if (Problem(def) is { } problem) throw new ArgumentException(problem, nameof(def));
        // Only what is about sight is kept of the eyes, so that a watch read from a file equals the one stated.
        if (def.Eyes is { } e)
            def = def with { Eyes = new SenseConfig { FovRadians = e.FovRadians, ViewRange = e.ViewRange, ProximityRange = e.ProximityRange, DarkNoticeability = e.DarkNoticeability, MinLight = e.MinLight } };
        if (Find(def.Name) is { } old)
        {
            // (One that a file brought becomes the level's once its rules are read.)
            if (old.Def == def)
            {
                old.OfRules |= ofRules;
                return old;
            }
            End(old);
        }
        var watch = new SightWatch(def, _nextNumber++, ofRules, _sim.Time);
        _watches.Add(watch);
        return watch;
    }

    /// <summary>
    /// Ends a watch. False if there is none of that name. One of the level's rules stays ended after a load of a later save,
    /// and is there again after one of an earlier save.
    /// </summary>
    public bool Unwatch(string name)
    {
        if (Find(name) is not { } watch) return false;
        End(watch);
        return true;
    }

    private void End(SightWatch watch)
    {
        _watches.Remove(watch);
        if (watch.OfRules && !_ended.Contains(watch.Name)) _ended.Add(watch.Name);
    }

    /// <summary>For how many ticks of simulated time nobody has seen it: 0 if somebody did at the last look, or if nobody ever has (unless <see cref="SightWatchDef.NeverSeenCounts"/>). Null if there is no such watch.</summary>
    public long? UnseenFor(string name) => Find(name) is not { } w ? null : w.Seen || w.LastSeen < 0 || w.NotMet ? 0 : _sim.Time - w.LastSeen;

    internal static string? Problem(SightWatchDef def)
    {
        if (Scenarios.Scenario.NameProblem(def.Name, "watch") is { } name) return name;
        if (def.By == null) return $"watch '{def.Name}': who is to see it?";
        if (def.After is < 0 or > Scenarios.ScenarioClock.MaxDuration) return $"watch '{def.Name}': 'after' must be a length of time";
        if (def.Of.Kind is SightTargetKind.Zone or SightTargetKind.Named or SightTargetKind.Tagged && string.IsNullOrEmpty(def.Of.Name)) return $"watch '{def.Name}': what is to be seen?";
        return def.Eyes is { } e && !Sound(e) ? $"watch '{def.Name}': the eyes have settings that are no numbers" : null;
    }

    private static bool Sound(SenseConfig e) =>
        double.IsFinite(e.FovRadians) && double.IsFinite(e.ViewRange) && double.IsFinite(e.ProximityRange) && double.IsFinite(e.DarkNoticeability);

    private void Step(int elapsed)
    {
        if (elapsed <= 0 || _watches.Count == 0) return;
        int loads = _sim.World.LoadCount;
        long now = _sim.Time;
        // What a handler begins to watch waits for the next step. Between rounds every watch is due in every
        // step, and one that is made anew whenever it tells would tell for ever.
        int newer = _nextNumber;
        for (int i = 0; i < _watches.Count && _watches[i].Number < newer; i++)
        {
            var watch = _watches[i];
            // One look whenever its beat has come round since this last ran (several ticks pass at once between rounds).
            if ((now + watch.Number) / LookInterval == (now + watch.Number - elapsed) / LookInterval) continue;
            Look(watch, now);
            var told = watch.Seen ? SightWatch.Told.Seen
                : watch.NotMet ? SightWatch.Told.Nothing
                : now - watch.LastSeen >= watch.Def.After ? SightWatch.Told.Unseen : watch.LastTold;
            if (told == watch.LastTold) continue;
            watch.LastTold = told;
            _sim.TellSight(watch, told == SightWatch.Told.Seen);
            if (_sim.World.LoadCount != loads) return;
            using (_sim.World.Telling()) Changed?.Invoke(watch, told == SightWatch.Told.Seen);
            if (_sim.World.LoadCount != loads) return;
            // A handler may have ended watches: go on with the next one there is.
            if (i >= _watches.Count || _watches[i] != watch) i = After(watch.Number) - 1;
        }
    }

    /// <summary>Position of the first watch made after this one.</summary>
    private int After(int number)
    {
        for (int i = 0; i < _watches.Count; i++)
            if (_watches[i].Number > number) return i;
        return _watches.Count;
    }

    private void Look(SightWatch watch, long now)
    {
        Agent? by = null;
        var def = watch.Def;
        if (def.Of.Kind == SightTargetKind.Named)
        {
            if (watch.Things == null || watch.ThingsAt != _named)
            {
                (watch.Things ??= new()).Clear();
                foreach (var e in _sim.World.Entities.All)
                    if (Scenarios.Scenario.HandleOf(e) == def.Of.Name) watch.Things.Add(e.Id);
                watch.ThingsAt = _named;
            }
            if (watch.Things.Count > 0)
                foreach (var a in _sim.AgentList)
                {
                    if (!a.Present || !Belongs(a, def.By)) continue;
                    var eyes = def.Eyes ?? _sim.SensesOf(a);
                    foreach (int id in watch.Things)
                        if (_sim.World.Entities.Get(id) is { } thing && SeesThing(a, eyes, thing)) { by = a; break; }
                    if (by != null) break;
                }
        }
        else by = WhoSees(def.By, def.Of, def.Eyes);
        if (watch.LastSeen < 0) watch.LastSeen = now; // begun with a load, when the time was not known yet
        watch.Seen = by != null;
        watch.By = by?.Id ?? -1;
        if (by != null) watch.LastSeen = now;
    }

    // ---- saving ----

    private sealed record Saved(int NextNumber, List<SightWatch> Watches, List<string> Ended);

    private void Save(BinaryWriter w)
    {
        // (Also when all have ended: the number of the next one says on which ticks it looks.)
        if (_nextNumber == 1) return;
        w.Write(_nextNumber);
        w.Write(_watches.Count);
        foreach (var watch in _watches)
        {
            var def = watch.Def;
            w.Write(watch.Number);
            w.Write(watch.OfRules);
            w.Write(def.Name);
            w.Write(def.By.Tags.Count);
            foreach (string tag in def.By.Tags) w.Write(tag);
            w.Write(def.By.Agents.Count);
            foreach (int id in def.By.Agents) w.Write(id);
            w.Write((byte)def.Of.Kind);
            w.Write(def.Of.Cell.X); w.Write(def.Of.Cell.Y); w.Write(def.Of.Cell.Z);
            w.Write(def.Of.Id);
            w.Write(def.Of.Name ?? "");
            w.Write(def.After);
            w.Write(def.NeverSeenCounts);
            w.Write(def.Eyes != null);
            if (def.Eyes is { } e)
            {
                w.Write(e.FovRadians); w.Write(e.ViewRange); w.Write(e.ProximityRange); w.Write(e.DarkNoticeability);
                w.Write(e.MinLight);
            }
            w.Write(watch.Seen);
            w.Write(watch.By);
            w.Write(watch.LastSeen);
            w.Write((byte)watch.LastTold);
        }
        w.Write(_ended.Count);
        foreach (string name in _ended) w.Write(name);
    }

    private static Saved Read(BinaryReader r, int version)
    {
        int next = r.ReadInt32(), count = Count(r);
        var watches = new List<SightWatch>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        int before = 0;
        for (int i = 0; i < count; i++)
        {
            int number = r.ReadInt32();
            bool ofRules = Flag(r);
            string name = r.ReadString();
            var tags = new List<string>();
            for (int n = Count(r); n > 0; n--) tags.Add(r.ReadString());
            var agents = new List<int>();
            for (int n = Count(r); n > 0; n--) agents.Add(r.ReadInt32());
            byte kind = r.ReadByte();
            var cell = new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
            int id = r.ReadInt32();
            string target = r.ReadString();
            if (kind > (byte)SightTargetKind.Tagged || number <= before || number >= next || !names.Add(name)) throw Damaged();
            before = number;
            SightWatchDef def;
            try
            {
                SightTarget of = (SightTargetKind)kind switch
                {
                    SightTargetKind.Cell => cell,
                    SightTargetKind.Entity or SightTargetKind.Agent => SightTarget.Numbered((SightTargetKind)kind, id),
                    _ => SightTarget.Named((SightTargetKind)kind, target),
                };
                def = new SightWatchDef(name, Viewers.From(tags, agents), of) { After = r.ReadInt64(), NeverSeenCounts = Flag(r) };
            }
            catch (ArgumentException) { throw Damaged(); }
            if (Flag(r))
                def = def with
                {
                    Eyes = new SenseConfig
                    {
                        FovRadians = r.ReadDouble(), ViewRange = r.ReadDouble(), ProximityRange = r.ReadDouble(), DarkNoticeability = r.ReadDouble(),
                        MinLight = r.ReadInt32(),
                    },
                };
            if (Problem(def) != null) throw Damaged();
            bool seen = Flag(r);
            int by = r.ReadInt32();
            long last = r.ReadInt64();
            byte told = r.ReadByte();
            if (last < -1 || by < -1 || seen != by >= 0 || told > (byte)SightWatch.Told.Unseen) throw Damaged();
            watches.Add(new SightWatch(def, number, ofRules, last) { Seen = seen, By = by, LastTold = (SightWatch.Told)told });
        }
        if (next < 1) throw Damaged();
        var ended = new List<string>();
        var known = new HashSet<string>(watches.Where(w => w.OfRules).Select(w => w.Name), StringComparer.Ordinal);
        for (int n = version < 2 ? 0 : Count(r); n > 0; n--)
        {
            string name = r.ReadString();
            if (Scenarios.Scenario.NameProblem(name, "watch") != null || !known.Add(name)) throw Damaged();
            ended.Add(name);
        }
        return new Saved(next, watches, ended);

        static bool Flag(BinaryReader r) => r.ReadByte() is var b && b <= 1 ? b == 1 : throw Damaged();
        static int Count(BinaryReader r) => r.ReadInt32() is var n && n >= 0 && n <= r.BaseStream.Length - r.BaseStream.Position ? n : throw Damaged();
        static InvalidDataException Damaged() => new("The watches of what is seen are damaged");
    }

    internal static void Check(BinaryReader r, int version) => Read(r, version);

    /// <summary>What a file says, and beside that the watches of the level's rules as at their beginning, apart from those it says were ended.</summary>
    private void Restore(Saved? saved)
    {
        _watches.Clear();
        _ended.Clear();
        _nextNumber = saved?.NextNumber ?? 1;
        if (saved != null)
        {
            _watches.AddRange(saved.Watches);
            _ended.AddRange(saved.Ended);
        }
        _named++;
        foreach (var def in _ofRules)
        {
            if (_ended.Contains(def.Name)) continue;
            var there = Find(def.Name);
            if (there?.Def == def)
            {
                there.OfRules = true;
                continue;
            }
            if (there != null) _watches.Remove(there);
            _watches.Add(new SightWatch(def, _nextNumber++, ofRules: true, now: -1));
        }
    }
}
