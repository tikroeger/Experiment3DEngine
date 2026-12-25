using System.Reflection;

namespace Sim.Ai;

// Saving. The director attaches one block, "npcs", to the world (World.AttachState), so NPCs
// continue after loading exactly where they were. It holds the factions, the director's clock
// and random state, noises not yet delivered, and every brain: its archetype BY NAME, what it
// perceives, its interest, alert level, running behaviour, each behaviour's state and any
// path request still waiting.
//
// What it does not hold: the agents (position, path, team, footstep loudness — saved with the
// entities), the archetypes (they contain the game's functions), lights and settings.
//
// Loading is in two phases, as World.AttachState asks. Prepare reads and checks the WHOLE
// block into a Snapshot — plain numbers, agents and archetypes only as ids and names — and
// touches nothing; a block that is cut short, too long, from a newer program or inconsistent
// in itself throws there and the load changes nothing. Commit then cannot fail: it puts the
// factions and everything the director itself keeps (clock, random state, counters, waiting
// noises) in place at once, so the director is consistent straight after the load.
//
// Only two lookups wait until first use after the load (the next Step(), or looking at
// Brains/BrainOf): agents by id and archetypes by name, because the agents may be loaded by
// another block after this one and the archetypes are registered by the game. Until then the
// brains stay in the snapshot. Step() throws if agents or archetypes are still missing.
//
// Order when loading:
//   1. new Simulation(world); EnableNpcs(seed); Register(...) every archetype NPCs may use.
//   2. Load the world, which brings back this block and the agents, in either order.
//      (Loading first and enabling afterwards works too: the block waits to be claimed.)
//
// Layouts. The block's version (the one World.AttachState carries) says how it is laid out:
//   block version 1: starts with a byte, 1 or 2, naming the layout (as written before the
//                    two-phase form existed). Layout 2 added when each waiting noise was
//                    made and each brain's walk-up-beside memory.
//   block version 2: layout 3 — the content of layout 2, without that leading byte.
//   block version 3: layout 4 — uses two numbers earlier layouts left unused for the state
//                    of the turn under way (begun? heard?); adds, per percept, the reaction
//                    time left, the tick it began in and whether the enemy was ever seen
//                    (taken as seen in earlier layouts); per interest, the clock at which
//                    it was taken (the clock of the save in earlier layouts); per brain, its
//                    own parameters (none in earlier layouts) and whether it holds its agent in
//                    a gait, the job it has its agent doing, and the expectations it has seen
//                    broken; who controls it, in place of the yes or no of "enabled"; at the
//                    end, the gaits and gait profiles of agents and whose each profile is.
//   block version 4: layout 5 — adds, per gait profile, how easily the agent is seen in each
//                    gait (as anybody in earlier layouts); per brain, as of when it knows what
//                    it has noticed or was told, also of things that are in order (as of the
//                    start in earlier layouts), and whether it is up to date with its team;
//                    noises of the kind Report.
//   block version 5: layout 6 — adds, per noise, who is still to hear it, for a file saved
//                    while it was being heard (everybody in earlier layouts, which did not
//                    keep such a noise); per thing known, the light level it is judged by,
//                    if it is about light (whatever is stated next in earlier layouts); and
//                    whether a brain is up to date with a team apart from which one, as a
//                    team may have any number (-1 meant "with none" before).
//   block version 6: layout 7 — adds, behind the noises, how far the step had got in which the
//                    file was saved, if noises were being made or heard then (a file of an
//                    earlier layout does not say: its next step begins with everybody walking on).
// A new layout means: raise BlockVersion, write the new fields in Write(), read them in
// Read() under "layout >= N" (layout = block version + 1 from block version 2 on), and add
// a fixture test. NOTE for whoever merges the entities branch: it changes this block too
// (agent and mover references); give the merged result the next free block version rather
// than reusing one that either branch has already written.
public sealed partial class NpcDirector
{
    /// <summary>The name of the block NPC state is saved under.</summary>
    public const string StateKey = "npcs";
    internal const int BlockVersion = 6;
    private const int CurrentLayout = BlockVersion + 1;

    private readonly Dictionary<string, NpcArchetype> _archetypes = new(StringComparer.Ordinal);
    /// <summary>The brains (and what refers to agents) of a loaded save, waiting for agents and archetypes to be there.</summary>
    private Snapshot? _loaded;

    /// <summary>
    /// Makes an archetype known by its <see cref="NpcArchetype.Name"/> so that saved NPCs can
    /// find it again. <see cref="Add"/> registers an archetype whose name is still free, so
    /// only a game that loads before it adds has to call this — but names must be unique
    /// among the archetypes in use, or saving throws.
    /// </summary>
    public NpcArchetype Register(NpcArchetype archetype)
    {
        _archetypes[archetype.Name] = archetype;
        return archetype;
    }

    public NpcArchetype? ArchetypeNamed(string name) => _archetypes.GetValueOrDefault(name);

    /// <summary>
    /// True between loading a save and the brains being put back together. The director's own
    /// state (clock, random state, waiting noises, factions) is in place even while this is true.
    /// </summary>
    public bool LoadPending => _loaded != null;

    // ---- the saved form ----

    internal readonly record struct NoiseData(
        long Stamp, double X, double Y, double Z, double Loudness, byte Kind, int Source, int Subject, Int3? About, int[]? For = null, bool Told = false);

    internal readonly record struct InterestData(Int3 Cell, byte Kind, int Source, int Serial, long Since);

    internal readonly record struct PerceptData(
        int Target, double Awareness, bool Visible, bool Detected, Int3 LastKnownCell, long LastSeen)
    {
        public double ReactionLeft { get; init; }
        public long ReactionSince { get; init; } = -1;
        public bool Sighted { get; init; } = Detected;
    }

    internal sealed class ParameterData
    {
        public List<(Int3 Cell, double Wait, double? Facing)>? Waypoints;
        public Int3? Post, Centre;
        public double? PostFacing;
        public int? Radius, Leader, Subject;
        public List<Int3>? Cells;

        public void Write(BinaryWriter w)
        {
            int has = (Waypoints != null ? 1 : 0) | (Post != null ? 2 : 0) | (PostFacing != null ? 4 : 0) | (Centre != null ? 8 : 0)
                | (Radius != null ? 16 : 0) | (Leader != null ? 32 : 0) | (Cells != null ? 64 : 0) | (Subject != null ? 128 : 0);
            w.Write((byte)has);
            if (Waypoints != null)
            {
                w.Write(Waypoints.Count);
                foreach (var (cell, wait, facing) in Waypoints)
                {
                    NpcDirector.Write(w, cell);
                    w.Write(wait);
                    w.Write(facing.HasValue);
                    if (facing is { } f) w.Write(f);
                }
            }
            if (Post is { } post) NpcDirector.Write(w, post);
            if (PostFacing is { } pf) w.Write(pf);
            if (Centre is { } centre) NpcDirector.Write(w, centre);
            if (Radius is { } radius) w.Write(radius);
            if (Leader is { } leader) w.Write(leader);
            if (Cells != null)
            {
                w.Write(Cells.Count);
                foreach (var cell in Cells) NpcDirector.Write(w, cell);
            }
            if (Subject is { } subject) w.Write(subject);
        }

        public static ParameterData Read(BinaryReader r)
        {
            var d = new ParameterData();
            byte has = r.ReadByte();
            if ((has & 1) != 0)
            {
                d.Waypoints = new();
                for (int n = ReadCount(r, 21, "waypoints"); n > 0; n--)
                {
                    var cell = ReadCell(r);
                    double wait = ReadNumber(r, "a waypoint's wait");
                    d.Waypoints.Add((cell, wait, ReadFlag(r, "a waypoint's facing") ? ReadNumber(r, "a waypoint's facing") : null));
                }
            }
            if ((has & 2) != 0) d.Post = ReadCell(r);
            if ((has & 4) != 0) d.PostFacing = ReadNumber(r, "a post's facing");
            if ((has & 8) != 0) d.Centre = ReadCell(r);
            if ((has & 16) != 0) d.Radius = r.ReadInt32();
            if (d.Radius < 0) throw Bad("a negative radius");
            if ((has & 32) != 0) d.Leader = ReadAgent(r, false, "a leader");
            if ((has & 64) != 0)
            {
                d.Cells = new();
                for (int n = ReadCount(r, 12, "cells to work on"); n > 0; n--) d.Cells.Add(ReadCell(r));
            }
            if ((has & 128) != 0) d.Subject = ReadAgent(r, false, "a subject");
            return d;
        }
    }

    internal sealed class BrainData
    {
        public ParameterData Parameters = new();
        public bool GaitSet;
        public byte Work;
        public Int3 WorkCell;
        public bool WorkPending, WorkStarted, WorkProgress, WorkFailed;
        public long WorkFailedAt;
        public int WorkEntity = -1, WorkWith = -1;
        public string WorkVerb = "";
        public List<(string Name, bool Broken, long Seen, int Level)> Known = new();
        public int? UpToDateWith;
        public int Agent;
        public string Archetype = "";
        public byte Control;
        public byte Alert;
        public int InterestSerial;
        public InterestData? Interest;
        public List<PerceptData> Percepts = new();
        public int Threat = -1;
        public Int3? MoveGoal;
        public bool MovePending, MoveFailed;
        public long MoveFailedAt;
        public Int3? BesideTarget;
        public int BesideRejected;
        public long BesideRetryAt;
        public int Current = -1;
        public List<(string Type, byte[] State)> Behaviours = new();
    }

    private sealed class Snapshot
    {
        public Factions.Data Factions = null!;
        public int AgentsNeeded;
        public long Clock;
        public ulong Random;
        public long PathSearches, SoundSearches;
        public byte Mode;
        public int TurnThinks;
        public bool TurnEnded;
        /// <summary>Has the director begun the turn that is on (counted its thinks from 0), and delivered the noises waiting at its start?</summary>
        public bool TurnSeen, TurnHeard = true;
        public List<Int3> LastCell = new();
        public List<NoiseData> Noises = new();
        public Rest? Rest;
        public List<BrainData> Brains = new();
        public List<int> Moves = new();
        public List<(int Agent, Gait Gait, GaitProfile Profile, bool Own)> Gaits = new();
    }

    private static NoiseData Pack(in Waiting waiting)
    {
        var n = waiting.Noise;
        return new(waiting.Stamp, n.Position.X, n.Position.Y, n.Position.Z, n.Loudness, (byte)n.Kind, n.Source?.Id ?? -1, n.Subject?.Id ?? -1,
            n.About, waiting.For, waiting.Told);
    }

    /// <summary>Everything as it stands now, in the saved form. With a load still pending, its brains are passed on as they came.</summary>
    private Snapshot Capture()
    {
        var s = new Snapshot
        {
            Factions = Sim.Factions.Capture(),
            Clock = Clock,
            Random = _random,
            PathSearches = PathSearches,
            SoundSearches = SoundSearches,
            Mode = (byte)SeenMode,
            TurnThinks = _turnThinks,
            TurnEnded = _turnEnded,
        };
        // A turn the director has ended is over for it even while the simulation is still
        // telling everybody (a save from a handler of TurnEnded or RoundStarted): saved as
        // not begun, so that whoever is active in the loaded game is given a turn and it is ended.
        bool over = _turnSeen == _turnSerial && _turnEnded;
        s.TurnSeen = _turnSeen == _turnSerial && !over;
        s.TurnHeard = _turnHeard == _turnSerial; // saved in the middle of that, Rest says what is still to be heard
        // Thinks and "ended" belong to a turn that has begun. Of one that has not — ended, or left
        // behind when a handler left turn mode — nothing is kept: the next turn starts them at nought.
        if (!s.TurnSeen) (s.TurnThinks, s.TurnEnded) = (0, false);
        s.LastCell.AddRange(_lastCell);
        foreach (var (id, entry) in _gaits)
        {
            s.Gaits.Add((id, entry.Gait, entry.Profile, entry.Own));
            s.AgentsNeeded = Math.Max(s.AgentsNeeded, id + 1);
        }
        if (_loaded != null) s.Noises.AddRange(_loaded.Noises); // older than anything made since
        s.Rest = _under ?? _owed;
        if (_alertDue && s.Rest is { } late && _listeners[_heardBy - 1] is { TakingNote: false, Removed: false } heard)
            s.Rest = late with { AlertOf = heard.Agent.Id };
        if (StillSounding() is { } now)
        {
            s.Noises.Add(Pack(now));
            if (s.Rest is { } rest) s.Rest = rest with { Due = rest.Due + 1 }; // it had been taken off
        }
        foreach (var noise in _noises) s.Noises.Add(Pack(noise));

        if (_loaded != null)
        {
            s.Brains.AddRange(_loaded.Brains);
            s.Moves.AddRange(_loaded.Moves);
            s.AgentsNeeded = Math.Max(s.AgentsNeeded, _loaded.AgentsNeeded);
            return s;
        }
        foreach (var brain in _brains)
        {
            string name = brain.Archetype.Name;
            if (!ReferenceEquals(_archetypes.GetValueOrDefault(name), brain.Archetype))
                throw new InvalidOperationException(
                    $"Cannot save NPC '{brain.Agent.Name}': its archetype '{name}' is not the one registered under that name. " +
                    "Give every archetype in use a name of its own.");
            s.Brains.Add(brain.Capture());
            s.AgentsNeeded = Math.Max(s.AgentsNeeded, brain.Agent.Id + 1);
        }
        s.AgentsNeeded = Math.Max(s.AgentsNeeded, _lastCell.Count);
        foreach (var brain in _moves)
            if (!brain.Removed) s.Moves.Add(brain.Agent.Id);
        return s;
    }

    private void SaveState(BinaryWriter w) => Write(w, Capture(), CurrentLayout);

    /// <summary>The block as an earlier layout wrote it (with that layout's block version); for tests of loading old saves.</summary>
    internal (int BlockVersion, byte[] Bytes) BlockInLayout(int layout)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) Write(w, Capture(), layout);
        return (layout <= 2 ? 1 : layout - 1, ms.ToArray());
    }

    // ---- writing ----

    internal static void Write(BinaryWriter w, Int3 c)
    {
        w.Write(c.X);
        w.Write(c.Y);
        w.Write(c.Z);
    }

    private static void Write(BinaryWriter w, Int3? c)
    {
        w.Write(c.HasValue);
        if (c is { } cell) Write(w, cell);
    }

    private static void Write(BinaryWriter w, Snapshot s, int layout)
    {
        if (layout <= 2) w.Write((byte)layout);
        s.Factions.Write(w);

        // Layouts 1 to 3 wrap everything after the factions in a length; kept, so they stay readable.
        using var ms = new MemoryStream();
        using (var b = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) WriteBody(b, s, layout);
        w.Write((int)ms.Length);
        w.Write(ms.GetBuffer(), 0, (int)ms.Length);
    }

    private static void WriteBody(BinaryWriter w, Snapshot s, int layout)
    {
        w.Write(s.AgentsNeeded);
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var brain in s.Brains) names.Add(brain.Archetype);
        w.Write(names.Count);
        foreach (var name in names) w.Write(name);

        w.Write(s.Clock);
        w.Write(s.Random);
        w.Write(s.PathSearches);
        w.Write(s.SoundSearches);
        w.Write(s.Mode);
        // Two numbers no layout before 4 used (always -1 and 0). Layout 4: whether the turn
        // that is on has been begun, and whether what waited at its start has been heard.
        w.Write(layout >= 4 ? (s.TurnSeen ? 1 : 0) : -1);
        w.Write(layout >= 4 ? (s.TurnHeard ? 1 : 0) : 0);
        w.Write(s.TurnThinks);
        w.Write(s.TurnEnded);

        w.Write(s.LastCell.Count);
        foreach (var c in s.LastCell) Write(w, c);

        // Layouts before 6 cannot say that only some are still to hear a noise.
        w.Write(layout >= 6 ? s.Noises.Count : s.Noises.Count(n => n.For == null));
        foreach (var n in s.Noises)
        {
            if (layout < 6 && n.For != null) continue;
            if (layout >= 2) w.Write(n.Stamp);
            w.Write(n.X); w.Write(n.Y); w.Write(n.Z);
            w.Write(n.Loudness);
            w.Write(n.Kind);
            w.Write(n.Source);
            w.Write(n.Subject);
            Write(w, n.About);
            if (layout < 6) continue;
            w.Write(n.For?.Length ?? 0); // 0: everybody
            if (n.For == null) continue;
            foreach (int id in n.For) w.Write(id);
            w.Write(n.Told);
        }
        if (layout >= 7)
        {
            w.Write((byte)(s.Rest?.Stage ?? 0)); // 0: saved outside of it
            if (s.Rest is { } rest)
            {
                w.Write((byte)rest.Pace);
                w.Write(rest.Due);
                w.Write(rest.Budget);
                w.Write(rest.AlertOf);
            }
        }

        w.Write(s.Brains.Count);
        foreach (var b in s.Brains)
        {
            w.Write(b.Agent);
            w.Write(b.Archetype);
            if (layout >= 4) w.Write(b.Control);
            else w.Write(b.Control == (byte)BrainControl.Ai);
            w.Write(b.Alert);
            w.Write(b.InterestSerial);
            w.Write(b.Interest.HasValue);
            if (b.Interest is { } interest)
            {
                Write(w, interest.Cell);
                w.Write(interest.Kind);
                w.Write(interest.Source);
                w.Write(interest.Serial);
                if (layout >= 4) w.Write(interest.Since);
            }

            w.Write(b.Percepts.Count);
            foreach (var p in b.Percepts)
            {
                w.Write(p.Target);
                w.Write(p.Awareness);
                w.Write(p.Visible);
                w.Write(p.Detected);
                Write(w, p.LastKnownCell);
                w.Write(p.LastSeen);
                if (layout >= 4)
                {
                    w.Write(p.ReactionLeft);
                    w.Write(p.ReactionSince);
                    w.Write(p.Sighted);
                }
            }
            w.Write(b.Threat);

            Write(w, b.MoveGoal);
            w.Write(b.MovePending);
            w.Write(b.MoveFailed);
            w.Write(b.MoveFailedAt);
            if (layout >= 2)
            {
                Write(w, b.BesideTarget);
                w.Write(b.BesideRejected);
                w.Write(b.BesideRetryAt);
            }

            if (layout >= 4)
            {
                b.Parameters.Write(w);
                w.Write(b.GaitSet);
                w.Write(b.Work);
                Write(w, b.WorkCell);
                w.Write(b.WorkPending);
                w.Write(b.WorkStarted);
                w.Write(b.WorkProgress);
                w.Write(b.WorkFailed);
                w.Write(b.WorkFailedAt);
                w.Write(b.WorkEntity);
                w.Write(b.WorkVerb);
                w.Write(b.WorkWith);
                if (layout >= 5)
                {
                    if (layout >= 6) w.Write(b.UpToDateWith.HasValue);
                    w.Write(b.UpToDateWith ?? -1);
                    w.Write(b.Known.Count); // in order of name
                    foreach (var (name, broken, seen, level) in b.Known)
                    {
                        w.Write(name);
                        w.Write(broken);
                        w.Write(seen);
                        if (layout >= 6) w.Write((short)level);
                    }
                }
                else
                {
                    var noticed = b.Known.Where(k => k.Broken).ToList();
                    w.Write(noticed.Count);
                    foreach (var k in noticed) w.Write(k.Name);
                }
            }

            w.Write(b.Current);
            w.Write(b.Behaviours.Count);
            foreach (var (type, state) in b.Behaviours)
            {
                // Each behaviour's state is a block of its own, so one that reads too little or
                // too much, or is gone from the archetype, cannot upset the rest.
                w.Write(type);
                w.Write(state.Length);
                w.Write(state);
            }
        }

        w.Write(s.Moves.Count);
        foreach (int id in s.Moves) w.Write(id);
        if (layout < 4) return;

        w.Write(s.Gaits.Count);
        foreach (var (id, gait, p, own) in s.Gaits)
        {
            w.Write(id);
            w.Write((byte)gait);
            w.Write(own);
            w.Write(p.WalkSpeed); w.Write(p.WalkLoudness);
            w.Write(p.RunSpeed); w.Write(p.RunLoudness);
            w.Write(p.SneakSpeed); w.Write(p.SneakLoudness);
            if (layout < 5) continue;
            w.Write(p.WalkVisibility); w.Write(p.RunVisibility); w.Write(p.SneakVisibility);
        }
    }

    // ---- reading: checks everything, changes nothing ----

    private static InvalidDataException Bad(string what) => new($"NPC state is damaged: {what}");

    /// <summary>A count of items of at least <paramref name="size"/> bytes each: not negative, and not more than the rest of the block could hold.</summary>
    private static int ReadCount(BinaryReader r, int size, string what)
    {
        int n = r.ReadInt32();
        if (n < 0 || n > (r.BaseStream.Length - r.BaseStream.Position) / size) throw Bad($"it lists {n} {what}");
        return n;
    }

    private static bool ReadFlag(BinaryReader r, string what)
    {
        byte b = r.ReadByte();
        if (b > 1) throw Bad($"{what} is neither yes nor no");
        return b == 1;
    }

    private static Int3 ReadCell(BinaryReader r)
    {
        int x = r.ReadInt32(), y = r.ReadInt32(), z = r.ReadInt32();
        return new Int3(x, y, z);
    }

    private static Int3? ReadCellOrNone(BinaryReader r, string what) => ReadFlag(r, what) ? ReadCell(r) : null;

    private static int ReadAgent(BinaryReader r, bool orNone, string what)
    {
        int id = r.ReadInt32();
        if (id < (orNone ? -1 : 0)) throw Bad($"{what} refers to agent {id}");
        return id;
    }

    private static double ReadNumber(BinaryReader r, string what)
    {
        double d = r.ReadDouble();
        if (!double.IsFinite(d)) throw Bad($"{what} is not a number");
        return d;
    }

    private static Snapshot Read(BinaryReader r, int blockVersion)
    {
        int layout = blockVersion + 1;
        if (blockVersion == 1)
        {
            layout = r.ReadByte();
            if (layout is < 1 or > 2) throw Bad($"layout {layout} was never written with block version 1");
        }
        var s = new Snapshot { Factions = Factions.Data.Read(r) };

        int length = r.ReadInt32();
        if (length != r.BaseStream.Length - r.BaseStream.Position) throw Bad("its length does not match its content");

        s.AgentsNeeded = r.ReadInt32();
        if (s.AgentsNeeded < 0) throw Bad("it needs a negative number of agents");
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int n = ReadCount(r, 1, "archetype names"); n > 0; n--) names.Add(r.ReadString());

        s.Clock = r.ReadInt64();
        if (s.Clock < 0) throw Bad("its clock is negative");
        s.Random = r.ReadUInt64();
        if (s.Random == 0) throw Bad("its random state is zero");
        s.PathSearches = r.ReadInt64();
        s.SoundSearches = r.ReadInt64();
        s.Mode = r.ReadByte();
        if (s.Mode > (byte)TimeMode.TurnBased) throw Bad($"time mode {s.Mode}");
        int turnSeen = r.ReadInt32(), turnHeard = r.ReadInt32();
        if (layout >= 4)
        {
            if (turnSeen is < 0 or > 1 || turnHeard is < 0 or > 1) throw Bad("the state of the turn is neither yes nor no");
            (s.TurnSeen, s.TurnHeard) = (turnSeen == 1, turnHeard == 1);
        }
        s.TurnThinks = r.ReadInt32();
        if (s.TurnThinks < 0) throw Bad("a negative number of thinks");
        s.TurnEnded = ReadFlag(r, "turn ended");

        for (int n = ReadCount(r, 12, "agent cells"); n > 0; n--) s.LastCell.Add(ReadCell(r));
        if (s.LastCell.Count > s.AgentsNeeded) throw Bad("it tracks more agents than it says it needs");

        for (int n = ReadCount(r, 42, "noises"); n > 0; n--)
        {
            long stamp = layout >= 2 ? r.ReadInt64() : s.Clock;
            if (stamp < 0 || stamp > s.Clock) throw Bad("a noise from the future");
            double x = ReadNumber(r, "a noise's place"), y = ReadNumber(r, "a noise's place"), z = ReadNumber(r, "a noise's place");
            double loudness = ReadNumber(r, "a noise's loudness");
            byte kind = r.ReadByte();
            if (kind > (byte)(layout >= 5 ? NoiseKind.Report : NoiseKind.Alarm)) throw Bad($"noise kind {kind}");
            int source = ReadAgent(r, true, "a noise"), subject = ReadAgent(r, true, "a noise");
            var about = ReadCellOrNone(r, "a noise's subject place");
            int[]? only = null;
            bool told = false;
            if (layout >= 6 && ReadCount(r, 4, "listeners") is > 0 and int listeners)
            {
                only = new int[listeners];
                for (int k = 0; k < listeners; k++)
                {
                    only[k] = ReadAgent(r, false, "a listener");
                    if (k > 0 && only[k] <= only[k - 1]) throw Bad("listeners are not in order, one each");
                }
                told = ReadFlag(r, "a noise told of");
            }
            s.Noises.Add(new NoiseData(stamp, x, y, z, loudness, kind, source, subject, about, only, told));
        }
        if (layout >= 7 && r.ReadByte() is > 0 and var stage)
        {
            byte pace = r.ReadByte();
            int due = r.ReadInt32(), budget = r.ReadInt32();
            if (stage > (byte)Stage.TurnHearing || pace > (byte)Simulation.Pace.Still) throw Bad($"a step at stage {stage}, pace {pace}");
            if (due < 0 || budget < 0) throw Bad("a step with less than nothing to hear");
            s.Rest = new Rest((Simulation.Pace)pace, (Stage)stage, due, budget, ReadAgent(r, true, "a step"));
        }

        int last = -1;
        for (int n = ReadCount(r, 39, "brains"); n > 0; n--)
        {
            var b = new BrainData { Agent = ReadAgent(r, false, "a brain") };
            if (b.Agent <= last) throw Bad("brains are not in order of agent, one each");
            if (b.Agent >= s.AgentsNeeded) throw Bad("a brain for an agent beyond those it says it needs");
            last = b.Agent;
            b.Archetype = r.ReadString();
            if (!names.Contains(b.Archetype)) throw Bad($"archetype '{b.Archetype}' is not among those it lists");
            if (layout >= 4)
            {
                b.Control = r.ReadByte();
                if (b.Control > (byte)BrainControl.External) throw Bad($"kind of control {b.Control}");
            }
            else b.Control = (byte)(ReadFlag(r, "enabled") ? BrainControl.Ai : BrainControl.Passes);
            b.Alert = r.ReadByte();
            if (b.Alert > (byte)AlertLevel.Alert) throw Bad($"alert level {b.Alert}");
            b.InterestSerial = r.ReadInt32();
            if (ReadFlag(r, "interest"))
            {
                var cell = ReadCell(r);
                byte kind = r.ReadByte();
                if (kind > (byte)NpcBrain.LastInterestKind) throw Bad($"interest kind {kind}");
                int source = ReadAgent(r, true, "an interest");
                int serial = r.ReadInt32();
                long since = layout >= 4 ? r.ReadInt64() : s.Clock;
                if (since < 0 || since > s.Clock) throw Bad("an interest taken in the future");
                b.Interest = new InterestData(cell, kind, source, serial, since);
            }

            var seen = new HashSet<int>();
            for (int k = ReadCount(r, 34, "percepts"); k > 0; k--)
            {
                int target = ReadAgent(r, false, "a percept");
                if (target == b.Agent || !seen.Add(target)) throw Bad("a brain perceives itself or one agent twice");
                double awareness = ReadNumber(r, "awareness");
                if (awareness is < 0 or > 1) throw Bad($"awareness {awareness}");
                bool visible = ReadFlag(r, "visible"), detected = ReadFlag(r, "detected");
                var cell = ReadCell(r);
                long lastSeen = r.ReadInt64();
                if (lastSeen < 0 || lastSeen > s.Clock) throw Bad("an enemy last seen in the future");
                var p = new PerceptData(target, awareness, visible, detected, cell, lastSeen);
                if (layout >= 4)
                {
                    double reaction = ReadNumber(r, "reaction time");
                    if (reaction < 0) throw Bad("a negative reaction time");
                    long since = r.ReadInt64();
                    if (since < -1) throw Bad("a reaction begun before time");
                    bool sighted = ReadFlag(r, "sighted");
                    if (sighted && !detected) throw Bad("an enemy seen for what it is but not known");
                    p = p with { ReactionLeft = reaction, ReactionSince = since, Sighted = sighted };
                }
                b.Percepts.Add(p);
            }
            b.Threat = r.ReadInt32();
            if (b.Threat < -1 || b.Threat >= b.Percepts.Count) throw Bad("a threat that is not among the brain's percepts");
            if (b.Threat >= 0 && !b.Percepts[b.Threat].Detected) throw Bad("a threat that was never detected");

            b.MoveGoal = ReadCellOrNone(r, "move goal");
            b.MovePending = ReadFlag(r, "move pending");
            b.MoveFailed = ReadFlag(r, "move failed");
            b.MoveFailedAt = r.ReadInt64();
            if (b.MovePending && b.MoveGoal == null) throw Bad("a walk asked for to nowhere");
            if (layout >= 2)
            {
                b.BesideTarget = ReadCellOrNone(r, "beside target");
                b.BesideRejected = r.ReadInt32();
                if ((b.BesideRejected & ~((1 << 27) - 1)) != 0) throw Bad("sides of a target that do not exist");
                b.BesideRetryAt = r.ReadInt64();
            }

            if (layout >= 4)
            {
                b.Parameters = ParameterData.Read(r);
                b.GaitSet = ReadFlag(r, "gait set");
                b.Work = r.ReadByte();
                if (b.Work > (byte)WorkKind.Interact) throw Bad($"kind of work {b.Work}");
                b.WorkCell = ReadCell(r);
                b.WorkPending = ReadFlag(r, "work pending");
                b.WorkStarted = ReadFlag(r, "work started");
                b.WorkProgress = ReadFlag(r, "work progress");
                b.WorkFailed = ReadFlag(r, "work failed");
                b.WorkFailedAt = r.ReadInt64();
                b.WorkEntity = r.ReadInt32();
                b.WorkVerb = r.ReadString();
                b.WorkWith = r.ReadInt32();
                if (b.Work == (byte)WorkKind.Interact
                        ? b.WorkEntity < 0 || b.WorkWith < -1 || b.WorkCell != default
                        : b.WorkEntity != -1 || b.WorkWith != -1 || b.WorkVerb.Length != 0)
                    throw Bad("a job on an entity that does not fit its kind");
                if (b.Work == 0 && (b.WorkPending || b.WorkStarted || b.WorkProgress || b.WorkFailed || b.WorkFailedAt != 0 || b.WorkCell != default))
                    throw Bad("the state of a job without a job");
                if (b.WorkPending && b.MovePending) throw Bad("a walk and a job asked for at once");
                if (layout >= 5)
                {
                    bool? with = layout >= 6 ? ReadFlag(r, "up to date with a team") : null;
                    int team = r.ReadInt32();
                    if (with == false && team != -1) throw Bad("a team in the place of none");
                    if (with ?? team != -1) b.UpToDateWith = team;
                }
                for (int k = ReadCount(r, layout >= 5 ? 10 : 1, "noticed expectations"); k > 0; k--)
                {
                    string name = r.ReadString();
                    if (b.Known.Count > 0 && string.CompareOrdinal(b.Known[^1].Name, name) >= 0) throw Bad("noticed expectations are not in order, one each");
                    bool broken = layout < 5 || ReadFlag(r, "a noticed expectation");
                    long asOf = layout >= 5 ? r.ReadInt64() : 0;
                    if (asOf < -1 || asOf > s.Clock) throw Bad("something noticed in the future");
                    if (!broken && asOf < 0) throw Bad("something known neither to be nor not to be in order");
                    int level = layout >= 6 ? r.ReadInt16() : Known.AnyLevel;
                    if (level is < Known.AnyLevel or > 255) throw Bad($"light level {level}");
                    b.Known.Add((name, broken, asOf, level));
                }
            }

            b.Current = r.ReadInt32();
            int count = ReadCount(r, 5, "behaviours");
            if (b.Current < -1 || b.Current >= count) throw Bad("a running behaviour that is not among the brain's behaviours");
            for (int k = 0; k < count; k++)
            {
                string type = r.ReadString();
                int size = ReadCount(r, 1, "bytes of behaviour state");
                byte[] state = r.ReadBytes(size);
                // State in the engine's own form is checked here, where a bad block can still be refused.
                if (UsesDefaultState(type) && !BehaviourState.WellFormed(state)) throw Bad($"the state of behaviour '{type}'");
                b.Behaviours.Add((type, state));
            }
            s.Brains.Add(b);
        }

        var queued = new HashSet<int>();
        for (int n = ReadCount(r, 4, "queued walks"); n > 0; n--)
        {
            int id = r.ReadInt32();
            if (!queued.Add(id) || !s.Brains.Exists(b => b.Agent == id)) throw Bad("a queued walk for a brain it does not hold, or twice");
            s.Moves.Add(id);
        }
        if (layout < 4) return s;

        int lastGait = -1;
        for (int n = ReadCount(r, 42, "gaits"); n > 0; n--)
        {
            int id = ReadAgent(r, false, "a gait");
            if (id <= lastGait || id >= s.AgentsNeeded) throw Bad("gaits are not in order of agent, or for an agent beyond those it needs");
            lastGait = id;
            byte gait = r.ReadByte();
            if (gait > (byte)Gait.Sneak) throw Bad($"gait {gait}");
            bool own = ReadFlag(r, "a gait profile of its own");
            if (!own && gait == (byte)Gait.Walk) throw Bad("a walking agent kept without a profile of its own");
            float walk = r.ReadSingle(); double walkLoud = r.ReadDouble();
            float run = r.ReadSingle(); double runLoud = r.ReadDouble();
            float sneak = r.ReadSingle(); double sneakLoud = r.ReadDouble();
            var profile = new GaitProfile(walk, walkLoud, run, runLoud, sneak, sneakLoud);
            if (layout >= 5) profile = profile with { WalkVisibility = r.ReadDouble(), RunVisibility = r.ReadDouble(), SneakVisibility = r.ReadDouble() };
            if (!profile.Valid) throw Bad("a gait with a speed, loudness or visibility that cannot be");
            s.Gaits.Add((id, (Gait)gait, profile, own));
        }
        return s;
    }

    /// <summary>First phase of a load: read and check the whole block; nothing is changed until the returned action runs.</summary>
    private Action PrepareState(BinaryReader r, int blockVersion)
    {
        var loaded = ReadChecked(r, blockVersion);
        Sim.NoteNpcAgentsInFile(loaded.AgentsNeeded); // checked against the file's agents when all blocks were read
        return () => Commit(loaded);
    }

    /// <summary>
    /// Reads a block and throws if it is bad, without a director: for a file that brings NPC
    /// state to a simulation that has not enabled NPCs yet (Simulation.OnDemand.cs), so that
    /// a damaged block fails the load before anything is touched or the director made.
    /// </summary>
    internal static int CheckState(BinaryReader r, int blockVersion) => ReadChecked(r, blockVersion).AgentsNeeded;

    private static Snapshot ReadChecked(BinaryReader r, int blockVersion)
    {
        try
        {
            return Read(r, blockVersion);
        }
        catch (Exception e) when (e is FormatException or ArgumentException or OverflowException)
        {
            throw Bad($"text or a number in it cannot be read ({e.Message})"); // e.g. the length of a string
        }
    }

    /// <summary>
    /// Is the state of this behaviour written by the default hook (<see cref="BehaviourState"/>)?
    /// Only ever said of the engine's own behaviours, whose form this version knows. What a
    /// game's behaviour wrote is taken as it comes: it may write its own form, have written
    /// one in an earlier version of the game, or go back to the default hook in a later one,
    /// and a behaviour that cannot read what the file has for it starts afresh.
    /// </summary>
    private static bool UsesDefaultState(string typeName)
    {
        var type = typeof(Behaviour).Assembly.GetType(typeName);
        if (type == null || !typeof(Behaviour).IsAssignableFrom(type)) return false;
        var load = type.GetMethod(nameof(Behaviour.LoadState), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null, new[] { typeof(BinaryReader), typeof(NpcBrain) }, null);
        return load?.DeclaringType == typeof(Behaviour);
    }

    /// <summary>Second phase; cannot fail. Everything the director itself keeps is in place when this returns.</summary>
    private void Commit(Snapshot s)
    {
        Sim.Factions.Restore(s.Factions);
        Clock = s.Clock;
        _random = s.Random;
        PathSearches = s.PathSearches;
        SoundSearches = s.SoundSearches;
        _mode = (TimeMode)s.Mode;
        _turnThinks = s.TurnThinks;
        _turnEnded = s.TurnEnded;
        // The turn that is on is, to this director, the one the saved director was in.
        _turnSeen = s.TurnSeen ? _turnSerial : -1;
        _turnHeard = s.TurnHeard ? _turnSerial : _turnSerial - 1;
        _modeStale = false;
        _lastCell.Clear();
        _lastCell.AddRange(s.LastCell);
        _gaits.Clear();
        foreach (var (id, gait, profile, own) in s.Gaits) _gaits[id] = (gait, profile, own);

        // Whatever was going on belongs to the game that was replaced.
        foreach (var brain in _brains) brain.Removed = true;
        _brains.Clear();
        _moves.Clear();
        _noises.Clear();
        (_sounding, _under, _owed) = (null, null, s.Rest);
        _loaded = s; // its noises, brains and queued walks refer to agents: see Resolve
    }

    /// <summary>
    /// Puts loaded brains back together if a save is waiting and what it refers to exists.
    /// Returns false (or throws, if it <paramref name="must"/>) while it does not.
    /// </summary>
    private bool Resolve(bool must)
    {
        if (_loaded is not { } s) return true;

        // By id: every id below the number needed must have been given out. An agent that had
        // one and has left since the save was put in place is simply not found any more.
        string? missing = Sim.NextAgentId < s.AgentsNeeded
            ? $"the save refers to {s.AgentsNeeded} agents but the simulation has {Sim.NextAgentId}" : null;
        foreach (var b in s.Brains)
            if (!_archetypes.ContainsKey(b.Archetype)) missing ??= $"no archetype named '{b.Archetype}' is registered";
        if (missing != null)
        {
            if (must) throw new InvalidOperationException($"Loaded NPC state cannot be restored: {missing}. Register archetypes and restore agents before stepping.");
            return false;
        }
        _loaded = null;
        Agent? AgentOf(int id) => Sim.AgentById(id);

        // The saved noises are older than any made since the load. They go in first, and those
        // made since are queued again behind them, exactly as if they had been made with the
        // saved ones already waiting (one footstep per walker, the limit on the queue). The
        // clock has not moved since the load — nothing steps while a load is pending — so
        // their time stamps are unchanged.
        var since = _noises.ToArray();
        _noises.Clear();
        foreach (var n in s.Noises)
            if (n.Source < 0 || n.Kind == (byte)NoiseKind.Other || AgentOf(n.Source) != null) // see WithoutGone
                _noises.Add(new(new Noise(new Vec3d(n.X, n.Y, n.Z), n.Loudness, (NoiseKind)n.Kind, AgentOf(n.Source), AgentOf(n.Subject), n.About), n.Stamp, n.For, n.Told));
        foreach (var waiting in since) Enqueue(waiting.Noise);

        foreach (var data in s.Brains)
        {
            if (AgentOf(data.Agent) is not { } agent) continue;
            Remove(agent); // a brain given since the load gives way to the saved one
            var brain = new NpcBrain(this, agent, _archetypes[data.Archetype]);
            brain.Restore(data);
            int at = _brains.Count;
            while (at > 0 && _brains[at - 1].Agent.Id > agent.Id) at--;
            _brains.Insert(at, brain);
        }

        foreach (int id in s.Moves)
            foreach (var brain in _brains)
            {
                if (brain.Agent.Id != id || brain.MoveQueued) continue;
                brain.MoveQueued = true;
                _moves.Enqueue(brain);
                break;
            }
        return true;
    }
}

public sealed partial class NpcBrain
{
    internal NpcDirector.BrainData Capture()
    {
        var d = new NpcDirector.BrainData
        {
            Agent = Agent.Id,
            Archetype = Archetype.Name,
            Control = (byte)_control,
            Alert = (byte)Alert,
            InterestSerial = _interestSerial,
            Interest = Interest is { } i ? new NpcDirector.InterestData(i.Cell, (byte)i.Kind, i.Source?.Id ?? -1, i.Serial, i.Since) : null,
            Threat = Threat == null ? -1 : _percepts.IndexOf(Threat),
            MoveGoal = _moveGoal,
            MovePending = MovePending,
            MoveFailed = _moveFailed,
            MoveFailedAt = _moveFailedAt,
            BesideTarget = _besideTarget,
            BesideRejected = _besideRejected,
            BesideRetryAt = _besideRetryAt,
            Current = Current == null ? -1 : _behaviours.IndexOf(Current),
            GaitSet = _gaitSet,
            Work = (byte)_work,
            WorkCell = _workCell,
            WorkPending = WorkPending,
            WorkStarted = _workStarted,
            WorkProgress = _workProgress,
            WorkFailed = _workFailed,
            WorkFailedAt = _workFailedAt,
            WorkEntity = _workEntity,
            WorkVerb = _workVerb,
            WorkWith = _workWith,
            Known = KnowledgeToSave(),
            UpToDateWith = UpToDateWith,
        };
        var own = _parameters;
        d.Parameters = new NpcDirector.ParameterData
        {
            Waypoints = own.Waypoints?.Select(wp => (wp.Cell, wp.Wait, wp.Facing)).ToList(),
            Post = own.Post,
            PostFacing = own.PostFacing,
            Centre = own.Centre,
            Radius = own.Radius,
            Leader = own.Leader?.Id,
            Cells = own.Cells?.ToList(),
            Subject = own.Subject?.Id,
        };
        foreach (var p in _percepts)
            d.Percepts.Add(new NpcDirector.PerceptData(p.Target.Id, p.Awareness, p.Visible, p.Detected, p.LastKnownCell, p.LastSeen) { ReactionLeft = p.ReactionLeft, ReactionSince = p.ReactionSince, Sighted = p.Sighted });
        foreach (var b in _behaviours)
        {
            using var ms = new MemoryStream();
            using (var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) b.SaveState(bw);
            d.Behaviours.Add((b.GetType().FullName ?? b.GetType().Name, ms.ToArray()));
        }
        return d;
    }

    /// <summary>Takes over saved state. The data was checked when it was read; what refers to agents that are not there is dropped.</summary>
    internal void Restore(NpcDirector.BrainData d)
    {
        Agent? AgentOf(int id) => Sim.AgentById(id);

        _control = (BrainControl)d.Control;
        _gaitSet = d.GaitSet;
        _work = (WorkKind)d.Work;
        _workCell = d.WorkCell;
        WorkPending = d.WorkPending;
        _workStarted = d.WorkStarted;
        _workProgress = d.WorkProgress;
        _workFailed = d.WorkFailed;
        _workFailedAt = d.WorkFailedAt;
        _workVerb = d.WorkVerb;
        _workEntity = d.WorkEntity;
        _workWith = d.WorkWith;
        RestoreKnowledge(d.Known, d.UpToDateWith);
        Alert = (AlertLevel)d.Alert;
        _interestSerial = d.InterestSerial;
        Interest = d.Interest is { } i ? new Interest(i.Cell, (InterestKind)i.Kind, AgentOf(i.Source), i.Serial, i.Since) : null;

        var own = d.Parameters;
        _parameters = new NpcParameters
        {
            Waypoints = own.Waypoints?.Select(wp => new Waypoint(wp.Cell, wp.Wait, wp.Facing)).ToArray(),
            Post = own.Post,
            PostFacing = own.PostFacing,
            Centre = own.Centre,
            Radius = own.Radius,
            Leader = own.Leader is { } leader ? AgentOf(leader) : null,
            Cells = own.Cells?.ToArray(),
            Subject = own.Subject is { } subject ? AgentOf(subject) : null,
        };

        _percepts.Clear();
        Threat = null;
        for (int k = 0; k < d.Percepts.Count; k++)
        {
            var saved = d.Percepts[k];
            if (AgentOf(saved.Target) is not { TakenOut: false } target) continue;
            var p = new Percept(target)
            {
                Awareness = saved.Awareness,
                Visible = saved.Visible,
                Detected = saved.Detected,
                LastKnownCell = saved.LastKnownCell,
                LastSeen = saved.LastSeen,
                ReactionLeft = saved.ReactionLeft,
                ReactionSince = saved.ReactionSince,
                Sighted = saved.Sighted,
            };
            _percepts.Add(p);
            if (k == d.Threat) Threat = p;
        }

        _moveGoal = d.MoveGoal;
        MovePending = d.MovePending;
        _moveFailed = d.MoveFailed;
        _moveFailedAt = d.MoveFailedAt;
        _besideTarget = d.BesideTarget;
        _besideRejected = d.BesideRejected;
        _besideRetryAt = d.BesideRetryAt;

        bool same = d.Behaviours.Count == _behaviours.Count;
        for (int k = 0; k < d.Behaviours.Count; k++)
        {
            var (type, state) = d.Behaviours[k];
            if (k >= _behaviours.Count || (_behaviours[k].GetType().FullName ?? _behaviours[k].GetType().Name) != type)
            {
                same = false; // the archetype was changed since: that behaviour starts afresh
                continue;
            }
            try
            {
                using var br = new BinaryReader(new MemoryStream(state), System.Text.Encoding.UTF8);
                _behaviours[k].LoadState(br, this);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or InvalidCastException or FormatException or OverflowException)
            {
                // State this behaviour cannot read (its own format changed): it starts afresh rather than stopping the game.
                _behaviours[k] = Archetype.Behaviours[k].Instantiate();
                same = false;
            }
        }
        // With a changed list the brain simply chooses again at its next think.
        Current = same && d.Current >= 0 && d.Current < _behaviours.Count ? _behaviours[d.Current] : null;
    }
}

/// <summary>
/// The default way a behaviour's running state is saved: every non-public instance field of
/// a simple type, by name. Configuration (public init properties and public fields) is left
/// out; it comes from the archetype again.
/// </summary>
internal static class BehaviourState
{
    private enum Code : byte { Bool = 1, Int, Long, Float, Double, Cell, Agent, Enum, String }
    private const byte Nullable = 0x80;

    private static readonly Dictionary<Type, (FieldInfo Field, byte Code)[]> Cache = new();

    private static (FieldInfo Field, byte Code)[] Fields(Type type)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(type, out var known)) return known;
            var list = new List<(FieldInfo, byte)>();
            var chain = new List<Type>();
            for (var t = type; t != null && t != typeof(Behaviour) && t != typeof(object); t = t.BaseType) chain.Add(t);
            chain.Reverse();
            foreach (var t in chain)
            {
                var fields = t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                Array.Sort(fields, (a, b) => string.CompareOrdinal(a.Name, b.Name));
                foreach (var f in fields)
                {
                    if (f.IsInitOnly || IsConfiguration(t, f)) continue;
                    if (CodeOf(f.FieldType) is { } code) list.Add((f, code));
                }
            }
            return Cache[type] = list.ToArray();
        }
    }

    /// <summary>The hidden field behind a property anyone may set (or init) is configuration, not state.</summary>
    private static bool IsConfiguration(Type t, FieldInfo f)
    {
        if (!f.Name.StartsWith('<')) return false;
        int end = f.Name.IndexOf('>');
        if (end < 0) return false;
        var property = t.GetProperty(f.Name[1..end], BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        return property?.SetMethod is { IsPublic: true };
    }

    private static byte? CodeOf(Type type)
    {
        var inner = System.Nullable.GetUnderlyingType(type);
        byte flag = inner != null ? Nullable : (byte)0;
        var t = inner ?? type;
        Code? code =
            t == typeof(bool) ? Code.Bool :
            t == typeof(int) ? Code.Int :
            t == typeof(long) ? Code.Long :
            t == typeof(float) ? Code.Float :
            t == typeof(double) ? Code.Double :
            t == typeof(Int3) ? Code.Cell :
            t == typeof(Agent) ? Code.Agent :
            t == typeof(string) ? Code.String :
            t.IsEnum ? Code.Enum : null;
        if (code == null) return null;
        if (code == Code.String) flag = Nullable; // references may be null
        return (byte)((byte)code.Value | flag);
    }

    /// <summary>Clears every field that refers to an agent, as when it had never been set.</summary>
    public static void Forget(Behaviour behaviour, Agent agent)
    {
        foreach (var (field, code) in Fields(behaviour.GetType()))
            if ((Code)(code & ~Nullable) == Code.Agent && ReferenceEquals(field.GetValue(behaviour), agent)) field.SetValue(behaviour, null);
    }

    public static void Save(Behaviour behaviour, BinaryWriter w)
    {
        var fields = Fields(behaviour.GetType());
        w.Write(fields.Length);
        foreach (var (field, code) in fields)
        {
            w.Write(field.Name);
            w.Write(code);
            object? value = field.GetValue(behaviour);
            if ((code & Nullable) != 0)
            {
                w.Write(value != null);
                if (value == null) continue;
            }
            switch ((Code)(code & ~Nullable))
            {
                case Code.Bool: w.Write((bool)value!); break;
                case Code.Int: w.Write((int)value!); break;
                case Code.Long: w.Write((long)value!); break;
                case Code.Float: w.Write((float)value!); break;
                case Code.Double: w.Write((double)value!); break;
                case Code.Cell: var c = (Int3)value!; w.Write(c.X); w.Write(c.Y); w.Write(c.Z); break;
                case Code.Agent: w.Write(((Agent?)value)?.Id ?? -1); break;
                case Code.Enum: w.Write(Convert.ToInt64(value)); break;
                case Code.String: w.Write((string)value!); break;
            }
        }
    }

    /// <summary>Do these bytes read as what <see cref="Save"/> writes, to the last byte? Nothing is looked up or set.</summary>
    public static bool WellFormed(byte[] state)
    {
        try
        {
            using var r = new BinaryReader(new MemoryStream(state), System.Text.Encoding.UTF8);
            int n = r.ReadInt32();
            if (n < 0 || n > state.Length) return false;
            for (; n > 0; n--)
            {
                r.ReadString();
                byte code = r.ReadByte();
                if ((code & Nullable) != 0)
                {
                    byte has = r.ReadByte();
                    if (has > 1) return false;
                    if (has == 0) continue;
                }
                switch ((Code)(code & ~Nullable))
                {
                    case Code.Bool: if (r.ReadByte() > 1) return false; break;
                    case Code.Int: case Code.Float: case Code.Agent: r.ReadInt32(); break;
                    case Code.Long: case Code.Double: case Code.Enum: r.ReadInt64(); break;
                    case Code.Cell: r.ReadInt32(); r.ReadInt32(); r.ReadInt32(); break;
                    case Code.String: r.ReadString(); break;
                    default: return false;
                }
            }
            return r.BaseStream.Position == r.BaseStream.Length;
        }
        catch (Exception e) when (e is IOException or FormatException or ArgumentException or OverflowException)
        {
            return false;
        }
    }

    public static void Load(Behaviour behaviour, BinaryReader r, NpcBrain brain)
    {
        var fields = Fields(behaviour.GetType());
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            string name = r.ReadString();
            byte code = r.ReadByte();
            object? value = null;
            if ((code & Nullable) == 0 || r.ReadBoolean())
            {
                switch ((Code)(code & ~Nullable))
                {
                    case Code.Bool: value = r.ReadBoolean(); break;
                    case Code.Int: value = r.ReadInt32(); break;
                    case Code.Long: value = r.ReadInt64(); break;
                    case Code.Float: value = r.ReadSingle(); break;
                    case Code.Double: value = r.ReadDouble(); break;
                    case Code.Cell: int x = r.ReadInt32(), y = r.ReadInt32(), z = r.ReadInt32(); value = new Int3(x, y, z); break;
                    case Code.Agent: value = brain.Sim.AgentById(r.ReadInt32()); break;
                    case Code.Enum: value = r.ReadInt64(); break;
                    case Code.String: value = r.ReadString(); break;
                    default: throw new InvalidDataException($"Unknown field type {code} in saved behaviour state");
                }
            }
            // A field that was renamed, removed or changed type since keeps its fresh value.
            foreach (var (field, known) in fields)
            {
                if (field.Name != name || known != code) continue;
                if (value is long number && (Code)(code & ~Nullable) == Code.Enum)
                    value = Enum.ToObject(System.Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType, number);
                field.SetValue(behaviour, value);
                break;
            }
        }
    }
}
