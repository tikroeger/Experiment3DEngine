namespace Sim.Ai;

/// <summary>How one faction regards another.</summary>
public enum Relation : byte
{
    Neutral,
    Ally,
    Hostile,
}

/// <summary>
/// The teams agents belong to (<see cref="Agent.Team"/>) and how they regard each other.
/// Team 0 is the player's and exists from the start. Members of one team are always allies;
/// two different teams are <see cref="Default"/> (neutral) until told otherwise.
/// </summary>
public sealed class Factions
{
    /// <summary>The player's team: the default for every agent, and never driven by an NPC brain.</summary>
    public const int Player = 0;

    private readonly List<string> _names = new() { "player" };
    private readonly Dictionary<long, Relation> _relations = new();

    /// <summary>How two different teams regard each other when nothing was set.</summary>
    public Relation Default
    {
        get => _default;
        set => _default = Known(value);
    }
    private Relation _default = Relation.Neutral;

    private static Relation Known(Relation relation) =>
        relation <= Relation.Hostile ? relation : throw new ArgumentOutOfRangeException(nameof(relation), relation, "Unknown relation");

    public int Count => _names.Count;

    /// <summary>The id of the team with this name, created if it does not exist yet.</summary>
    public int Define(string name)
    {
        Numbers.Name(name, nameof(name));
        int i = _names.IndexOf(name);
        if (i >= 0) return i;
        _names.Add(name);
        return _names.Count - 1;
    }

    /// <summary>Looks a team up by name without creating it. False (and -1) if there is none of that name.</summary>
    public bool TryFind(string name, out int team)
    {
        team = _names.IndexOf(name);
        return team >= 0;
    }

    /// <summary>The names of all teams; a team's id is its place in the list.</summary>
    public IReadOnlyList<string> Names => _names;

    /// <summary>
    /// Every relation that was set (<see cref="Set"/>), as: team, the team it regards, how —
    /// in order of the two ids. Pairs that were never set are <see cref="Default"/> and not listed.
    /// </summary>
    public IEnumerable<(int From, int To, Relation Relation)> Relations =>
        _relations.OrderBy(p => p.Key).Select(p => ((int)(p.Key >> 32), (int)p.Key, p.Value)).ToList();

    public string NameOf(int team) => team >= 0 && team < _names.Count ? _names[team] : $"team{team}";

    /// <summary>How team <paramref name="a"/> regards team <paramref name="b"/>.</summary>
    public Relation Get(int a, int b)
    {
        if (a == b) return Relation.Ally;
        return _relations.TryGetValue(Key(a, b), out var r) ? r : Default;
    }

    /// <summary>Sets how <paramref name="a"/> regards <paramref name="b"/>, and by default the reverse as well.</summary>
    public void Set(int a, int b, Relation relation, bool mutual = true)
    {
        Known(relation);
        if (a == b) return;
        _relations[Key(a, b)] = relation;
        if (mutual) _relations[Key(b, a)] = relation;
    }

    public bool AreHostile(int a, int b) => Get(a, b) == Relation.Hostile;

    /// <summary>The table in the form it is saved in; reading one checks it and changes nothing.</summary>
    internal sealed class Data
    {
        public Relation Default;
        public List<string> Names = new();
        public List<(long Key, Relation Relation)> Relations = new();

        public void Write(BinaryWriter w)
        {
            w.Write((byte)Default);
            w.Write(Names.Count);
            foreach (var name in Names) w.Write(name);
            w.Write(Relations.Count);
            foreach (var (key, relation) in Relations)
            {
                w.Write(key);
                w.Write((byte)relation);
            }
        }

        public static Data Read(BinaryReader r)
        {
            static InvalidDataException Bad(string what) => new($"NPC state is damaged: {what}");
            long Left() => r.BaseStream.Length - r.BaseStream.Position;

            var d = new Data();
            byte standard = r.ReadByte();
            if (standard > (byte)Relation.Hostile) throw Bad($"relation {standard}");
            d.Default = (Relation)standard;

            int names = r.ReadInt32();
            if (names < 1 || names > Left()) throw Bad($"it lists {names} teams");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < names; i++)
            {
                string name = r.ReadString();
                if (!seen.Add(name)) throw Bad($"two teams are called '{name}'");
                d.Names.Add(name);
            }

            int relations = r.ReadInt32();
            if (relations < 0 || relations > Left() / 9) throw Bad($"it lists {relations} relations");
            long last = long.MinValue;
            for (int i = 0; i < relations; i++)
            {
                long key = r.ReadInt64();
                byte relation = r.ReadByte();
                if (relation > (byte)Relation.Hostile) throw Bad($"relation {relation}");
                if (i > 0 && key <= last) throw Bad("relations are not in order");
                if ((int)(key >> 32) == (int)key) throw Bad("a team's relation to itself");
                last = key;
                d.Relations.Add((key, (Relation)relation));
            }
            return d;
        }
    }

    internal Data Capture()
    {
        var d = new Data { Default = Default };
        d.Names.AddRange(_names);
        foreach (var (key, relation) in _relations.OrderBy(p => p.Key)) d.Relations.Add((key, relation));
        return d;
    }

    internal void Restore(Data d)
    {
        _default = d.Default;
        _names.Clear();
        _names.AddRange(d.Names);
        _relations.Clear();
        foreach (var (key, relation) in d.Relations) _relations[key] = relation;
    }

    private static long Key(int a, int b) => ((long)a << 32) | (uint)b;
}
