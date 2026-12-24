using System.Reflection;

namespace Sim.Ai;

// Saving. The director attaches one block, "npcs", to the world (World.AttachState), so NPCs
// continue after loading exactly where they were. It holds the director's clock
// and random state, noises not yet delivered, and every brain: its archetype BY NAME, what it
// perceives, its interest, alert level, running behaviour, each behaviour's state and any
// path request still waiting.
//
// What it does not hold: the agents and the factions (position, path, team, footstep loudness,
// relations — saved by the simulation as "simulation.agents"), the archetypes (they contain the game's functions), lights and settings.
//
// Order when loading:
//   1. new Simulation(world); EnableNpcs(seed); Register(...) every archetype NPCs may use.
//   2. Load the world, which brings back this block and the agents, in either order.
//      (Loading first and enabling afterwards works too: the block waits to be claimed.)
//   3. Nothing else. The brains are put back together at the first use after loading — the
//      next Step(), or looking at Brains/BrainOf — by which time the agents with the saved ids
//      and the archetypes with the saved names must exist; Step() throws if they do not.
public sealed partial class NpcDirector
{
    /// <summary>The name of the block NPC state is saved under.</summary>
    public const string StateKey = "npcs";
    // Layout 1 and 2 carried the factions in front of the body; they are saved by the
    // simulation itself now ("simulation.agents"), so that a game with teams but no NPCs
    // keeps them. Layout 2 added to the body: when each waiting noise was made, and each
    // brain's walk-up-beside memory. Layout 3 is the body of 2 without the factions.
    // (For a while there was also a layout numbered 2 that was the body of 1 without
    // factions; it is told apart by its length field, see LoadState.)
    private const byte StateVersion = 3;
    private const byte LastVersionWithFactions = 2;
    /// <summary>The layout written; tests set it to an older one to check that old saves still load.</summary>
    internal byte WriteVersion = StateVersion;
    /// <summary>For tests, with <see cref="WriteVersion"/> 2: write the short-lived layout 2 that had no factions and the body of 1.</summary>
    internal bool WriteBare;
    /// <summary>The layout of the body waiting in <see cref="_loaded"/>: 1, or 2 (which layouts 2 and 3 share).</summary>
    private byte _loadedBody;

    private readonly Dictionary<string, NpcArchetype> _archetypes = new(StringComparer.Ordinal);
    /// <summary>The body of a loaded save, waiting for agents and archetypes to be there.</summary>
    private byte[]? _loaded;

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

    /// <summary>True between loading a save and the brains being put back together.</summary>
    public bool LoadPending => _loaded != null;

    private void SaveState(BinaryWriter w)
    {
        // A body still waiting to be taken up is written back as it came: an old one under
        // its old number (factions in front, which does no harm), a current one as it is.
        byte version = _loaded == null ? WriteVersion : _loadedBody == 1 ? (byte)1 : StateVersion;
        bool bare = _loaded == null && version == 2 && WriteBare;
        w.Write(version);
        if (version <= LastVersionWithFactions && !bare) Sim.Factions.Save(w);
        byte[] body = _loaded ?? Body(bare ? (byte)1 : Math.Min(version, (byte)2));
        w.Write(body.Length);
        w.Write(body);
    }

    private void LoadState(BinaryReader r)
    {
        byte version = r.ReadByte();
        if (version is < 1 or > StateVersion) throw new InvalidDataException($"NPC state version {version} is not supported");
        // The short-lived layout 2 without factions starts with the length of its body, which
        // is all that follows; the one with factions starts with the factions.
        var stream = r.BaseStream;
        long start = stream.Position;
        bool bare = version == 2 && stream.Length - start >= 4 && r.ReadInt32() == stream.Length - start - 4;
        stream.Position = start;
        if (version <= LastVersionWithFactions && !bare) Sim.Factions.Load(r);
        _loadedBody = version == 1 || bare ? (byte)1 : (byte)2;
        _loaded = r.ReadBytes(r.ReadInt32());
        // Whatever was going on belongs to the game that was replaced.
        _brains.Clear();
        _moves.Clear();
        _noises.Clear();
        _lastCell.Clear();
        _turnSeen = -1;
    }

    private static void Write(BinaryWriter w, Int3 c)
    {
        w.Write(c.X);
        w.Write(c.Y);
        w.Write(c.Z);
    }

    private static Int3 ReadCell(BinaryReader r)
    {
        int x = r.ReadInt32(), y = r.ReadInt32(), z = r.ReadInt32();
        return new Int3(x, y, z);
    }

    private byte[] Body(byte version)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, System.Text.Encoding.UTF8);

        // First what loading needs to exist, so it can tell whether it is time yet.
        int agentsNeeded = 0;
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var brain in _brains)
        {
            string name = brain.Archetype.Name;
            if (!ReferenceEquals(_archetypes.GetValueOrDefault(name), brain.Archetype))
                throw new InvalidOperationException(
                    $"Cannot save NPC '{brain.Agent.Name}': its archetype '{name}' is not the one registered under that name. " +
                    "Give every archetype in use a name of its own.");
            names.Add(name);
            agentsNeeded = Math.Max(agentsNeeded, brain.Agent.Id + 1);
        }
        agentsNeeded = Math.Max(agentsNeeded, _lastCell.Count);
        w.Write(agentsNeeded);
        w.Write(names.Count);
        foreach (var name in names) w.Write(name);

        w.Write(Clock);
        w.Write(_random);
        w.Write(PathSearches);
        w.Write(SoundSearches);
        w.Write((byte)_mode);
        // Turn-based mode itself is not saved by the simulation; these four keep their place in the layout.
        w.Write(-1);
        w.Write(0);
        w.Write(_turnThinks);
        w.Write(_turnEnded);

        w.Write(_lastCell.Count);
        foreach (var c in _lastCell) Write(w, c);

        w.Write(_noises.Count);
        foreach (var (n, stamp) in _noises)
        {
            if (version >= 2) w.Write(stamp);
            w.Write(n.Position.X); w.Write(n.Position.Y); w.Write(n.Position.Z);
            w.Write(n.Loudness);
            w.Write((byte)n.Kind);
            w.Write(n.Source?.Id ?? -1);
            w.Write(n.Subject?.Id ?? -1);
            w.Write(n.About.HasValue);
            if (n.About is { } about) Write(w, about);
        }

        w.Write(_brains.Count);
        foreach (var brain in _brains)
        {
            w.Write(brain.Agent.Id);
            w.Write(brain.Archetype.Name);
            brain.Save(w, version);
        }

        w.Write(_moves.Count);
        foreach (var brain in _moves) w.Write(brain.Agent.Id);
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>
    /// Puts loaded brains back together if a save is waiting and what it refers to exists.
    /// Returns false (or throws, if it <paramref name="must"/>) while it does not.
    /// </summary>
    private bool Resolve(bool must)
    {
        if (_loaded == null) return true;
        using var r = new BinaryReader(new MemoryStream(_loaded), System.Text.Encoding.UTF8);
        var agents = Sim.Agents;

        int agentsNeeded = r.ReadInt32();
        string? missing = agents.Count < agentsNeeded
            ? $"the save refers to {agentsNeeded} agents but the simulation has {agents.Count}" : null;
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            string name = r.ReadString();
            if (!_archetypes.ContainsKey(name)) missing ??= $"no archetype named '{name}' is registered";
        }
        if (missing != null)
        {
            if (must) throw new InvalidOperationException($"Loaded NPC state cannot be restored: {missing}. Register archetypes and restore agents before stepping.");
            return false;
        }
        _loaded = null;
        byte version = _loadedBody;
        Agent? AgentOf(int id) => id < 0 ? null : agents[id];

        Clock = r.ReadInt64();
        _random = r.ReadUInt64();
        PathSearches = r.ReadInt64();
        SoundSearches = r.ReadInt64();
        _mode = (TimeMode)r.ReadByte();
        r.ReadInt32();
        r.ReadInt32();
        _turnThinks = r.ReadInt32();
        _turnEnded = r.ReadBoolean();

        _lastCell.Clear();
        for (int n = r.ReadInt32(); n > 0; n--) _lastCell.Add(ReadCell(r));

        _noises.Clear();
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            long stamp = version >= 2 ? r.ReadInt64() : Clock;
            double x = r.ReadDouble(), y = r.ReadDouble(), z = r.ReadDouble();
            double loudness = r.ReadDouble();
            var kind = (NoiseKind)r.ReadByte();
            var source = AgentOf(r.ReadInt32());
            var subject = AgentOf(r.ReadInt32());
            Int3? about = r.ReadBoolean() ? ReadCell(r) : null;
            _noises.Add((new Noise(new Vec3d(x, y, z), loudness, kind, source, subject, about), stamp));
        }

        _brains.Clear();
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var agent = agents[r.ReadInt32()];
            var brain = new NpcBrain(this, agent, _archetypes[r.ReadString()]);
            brain.Load(r, version);
            _brains.Add(brain); // saved in order of agent id
        }

        _moves.Clear();
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            int id = r.ReadInt32();
            foreach (var brain in _brains)
            {
                if (brain.Agent.Id != id) continue;
                brain.MoveQueued = true;
                _moves.Enqueue(brain);
                break;
            }
        }
        return true;
    }
}

public sealed partial class NpcBrain
{
    internal void Save(BinaryWriter w, byte version)
    {
        w.Write(Enabled);
        w.Write((byte)Alert);
        w.Write(_interestSerial);
        w.Write(Interest != null);
        if (Interest is { } interest)
        {
            WriteCell(w, interest.Cell);
            w.Write((byte)interest.Kind);
            w.Write(interest.Source?.Id ?? -1);
            w.Write(interest.Serial);
        }

        w.Write(_percepts.Count);
        foreach (var p in _percepts)
        {
            w.Write(p.Target.Id);
            w.Write(p.Awareness);
            w.Write(p.Visible);
            w.Write(p.Detected);
            WriteCell(w, p.LastKnownCell);
            w.Write(p.LastSeen);
        }
        w.Write(Threat == null ? -1 : _percepts.IndexOf(Threat));

        w.Write(_moveGoal.HasValue);
        if (_moveGoal is { } goal) WriteCell(w, goal);
        w.Write(MovePending);
        w.Write(_moveFailed);
        w.Write(_moveFailedAt);
        if (version >= 2)
        {
            w.Write(_besideTarget.HasValue);
            if (_besideTarget is { } beside) WriteCell(w, beside);
            w.Write(_besideRejected);
            w.Write(_besideRetryAt);
        }

        w.Write(Current == null ? -1 : _behaviours.IndexOf(Current));
        w.Write(_behaviours.Count);
        foreach (var b in _behaviours)
        {
            // Each behaviour's state is a block of its own, so one that reads too little or
            // too much, or is gone from the archetype, cannot upset the rest.
            using var ms = new MemoryStream();
            using (var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) b.SaveState(bw);
            w.Write(b.GetType().FullName ?? b.GetType().Name);
            w.Write((int)ms.Length);
            w.Write(ms.GetBuffer(), 0, (int)ms.Length);
        }
    }

    internal void Load(BinaryReader r, byte version)
    {
        var agents = Sim.Agents;
        _enabled = r.ReadBoolean();
        Alert = (AlertLevel)r.ReadByte();
        _interestSerial = r.ReadInt32();
        Interest = null;
        if (r.ReadBoolean())
        {
            var cell = ReadCell(r);
            var kind = (InterestKind)r.ReadByte();
            int source = r.ReadInt32();
            Interest = new Interest(cell, kind, source < 0 ? null : agents[source], r.ReadInt32());
        }

        _percepts.Clear();
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            var p = new Percept(agents[r.ReadInt32()]);
            p.Awareness = r.ReadDouble();
            p.Visible = r.ReadBoolean();
            p.Detected = r.ReadBoolean();
            p.LastKnownCell = ReadCell(r);
            p.LastSeen = r.ReadInt64();
            _percepts.Add(p);
        }
        int threat = r.ReadInt32();
        Threat = threat >= 0 && threat < _percepts.Count ? _percepts[threat] : null;

        _moveGoal = r.ReadBoolean() ? ReadCell(r) : null;
        MovePending = r.ReadBoolean();
        _moveFailed = r.ReadBoolean();
        _moveFailedAt = r.ReadInt64();
        if (version >= 2)
        {
            _besideTarget = r.ReadBoolean() ? ReadCell(r) : null;
            _besideRejected = r.ReadInt32();
            _besideRetryAt = r.ReadInt64();
        }

        int current = r.ReadInt32();
        int count = r.ReadInt32();
        bool same = count == _behaviours.Count;
        for (int i = 0; i < count; i++)
        {
            string type = r.ReadString();
            byte[] state = r.ReadBytes(r.ReadInt32());
            if (i >= _behaviours.Count || (_behaviours[i].GetType().FullName ?? _behaviours[i].GetType().Name) != type)
            {
                same = false; // the archetype was changed since: that behaviour starts afresh
                continue;
            }
            using var br = new BinaryReader(new MemoryStream(state), System.Text.Encoding.UTF8);
            _behaviours[i].LoadState(br, this);
        }
        // With a changed list the brain simply chooses again at its next think.
        Current = same && current >= 0 && current < _behaviours.Count ? _behaviours[current] : null;
    }

    private static void WriteCell(BinaryWriter w, Int3 c)
    {
        w.Write(c.X);
        w.Write(c.Y);
        w.Write(c.Z);
    }

    private static Int3 ReadCell(BinaryReader r)
    {
        int x = r.ReadInt32(), y = r.ReadInt32(), z = r.ReadInt32();
        return new Int3(x, y, z);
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
                    case Code.Agent: int id = r.ReadInt32(); value = id >= 0 && id < brain.Sim.Agents.Count ? brain.Sim.Agents[id] : null; break;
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
