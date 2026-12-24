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
    public Relation Default { get; set; } = Relation.Neutral;

    public int Count => _names.Count;

    /// <summary>The id of the team with this name, created if it does not exist yet.</summary>
    public int Define(string name)
    {
        int i = _names.IndexOf(name);
        if (i >= 0) return i;
        _names.Add(name);
        return _names.Count - 1;
    }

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
        if (a == b) return;
        _relations[Key(a, b)] = relation;
        if (mutual) _relations[Key(b, a)] = relation;
    }

    public bool AreHostile(int a, int b) => Get(a, b) == Relation.Hostile;

    internal void Save(BinaryWriter w)
    {
        w.Write((byte)Default);
        w.Write(_names.Count);
        foreach (var name in _names) w.Write(name);
        w.Write(_relations.Count);
        foreach (var (key, relation) in _relations.OrderBy(p => p.Key))
        {
            w.Write(key);
            w.Write((byte)relation);
        }
    }

    internal void Load(BinaryReader r) => Read(r)();

    /// <summary>Reads saved factions without changing anything; the action returned puts them in place.</summary>
    internal Action Read(BinaryReader r)
    {
        byte regard = r.ReadByte();
        if (regard > (byte)Relation.Hostile) throw new InvalidDataException("World file has corrupt factions");
        var names = new List<string>();
        for (int n = Count(r); n > 0; n--) names.Add(r.ReadString());
        var relations = new Dictionary<long, Relation>();
        for (int n = Count(r); n > 0; n--)
        {
            long key = r.ReadInt64();
            relations[key] = (Relation)r.ReadByte();
        }
        return () =>
        {
            Default = (Relation)regard;
            _names.Clear();
            _names.AddRange(names);
            _relations.Clear();
            foreach (var (key, relation) in relations) _relations[key] = relation;
        };

        static int Count(BinaryReader r)
        {
            int n = r.ReadInt32();
            if (n < 0 || n > r.BaseStream.Length - r.BaseStream.Position) throw new InvalidDataException("World file has corrupt factions");
            return n;
        }
    }

    private static long Key(int a, int b) => ((long)a << 32) | (uint)b;
}
