using Sim.Ai;

namespace Sim;

/// <summary>
/// Who looks: everybody with one of some tags and certain agents, all of them together. Tags are
/// those of scenario logic, also the built-in ones ("party", "team:0", "present"). Who that is
/// is asked anew at every look, so whoever joins the party looks too. Somebody taken out sees nothing.
/// </summary>
public sealed class Viewers : IEquatable<Viewers>
{
    private Viewers(IEnumerable<string> tags, IEnumerable<int> agents)
    {
        Tags = tags.ToArray();
        Agents = agents.ToArray();
        foreach (var tag in Tags)
            if (Scenarios.Scenario.NameProblem(tag, "tag") is { } problem) throw new ArgumentException(problem);
    }

    /// <summary>The agents of a team.</summary>
    public static Viewers Team(int team) => new([$"team:{team}"], []);
    /// <summary>Everybody with at least one of these tags.</summary>
    public static Viewers Tagged(params string[] tags) => new(tags, []);
    /// <summary>These agents.</summary>
    public static Viewers Of(params Agent[] agents) => new([], agents.Select(a => a.Id));
    /// <summary>Everybody there is.</summary>
    public static Viewers Everybody { get; } = new([Scenarios.Scenario.PresentTag], []);
    internal static Viewers From(IEnumerable<string> tags, IEnumerable<int> agents) => new(tags, agents);

    public IReadOnlyList<string> Tags { get; }
    /// <summary>Agents by id.</summary>
    public IReadOnlyList<int> Agents { get; }

    public bool Equals(Viewers? other) => other != null && Tags.SequenceEqual(other.Tags) && Agents.SequenceEqual(other.Agents);
    public override bool Equals(object? obj) => Equals(obj as Viewers);
    public override int GetHashCode() => HashCode.Combine(Tags.Count, Agents.Count, Tags.Count > 0 ? Tags[0] : "");
}

public enum SightTargetKind : byte
{
    Cell,
    /// <summary>Any cell of a zone.</summary>
    Zone,
    /// <summary>One entity, by id.</summary>
    Entity,
    /// <summary>Every entity that rules know by a name (<see cref="Scenarios.Scenario.HandleOf"/>): one of them seen is enough.</summary>
    Named,
    /// <summary>One agent, by id.</summary>
    Agent,
    /// <summary>Any agent with a tag.</summary>
    Tagged,
}

/// <summary>What is looked at: a cell, a zone, a thing or somebody.</summary>
public readonly record struct SightTarget
{
    private SightTarget(SightTargetKind kind) => Kind = kind;

    public SightTargetKind Kind { get; }
    public Int3 Cell { get; private init; }
    /// <summary>Of the entity or agent.</summary>
    public int Id { get; private init; }
    /// <summary>Of the zone, the entities or the tag.</summary>
    public string? Name { get; private init; }

    public static implicit operator SightTarget(Int3 cell) => new(SightTargetKind.Cell) { Cell = cell };
    public static implicit operator SightTarget(Entity thing) => new(SightTargetKind.Entity) { Id = thing.Id };
    public static implicit operator SightTarget(Agent somebody) => new(SightTargetKind.Agent) { Id = somebody.Id };
    public static SightTarget Zone(string name) => Named(SightTargetKind.Zone, name);
    public static SightTarget Things(string name) => Named(SightTargetKind.Named, name);
    public static SightTarget Tagged(string tag) => Named(SightTargetKind.Tagged, tag);

    internal static SightTarget Named(SightTargetKind kind, string name) =>
        Scenarios.Scenario.NameProblem(name, "target") is { } problem ? throw new ArgumentException(problem) : new(kind) { Name = name };
    internal static SightTarget Numbered(SightTargetKind kind, int id) => new(kind) { Id = id };
}

/// <summary>
/// A standing question: does anybody of a group see this now? See <see cref="SightSim"/>.
/// </summary>
public sealed record SightWatchDef(string Name, Viewers By, SightTarget Of)
{
    /// <summary>
    /// The eyes they look with, all alike. Null: each with its own, as <see cref="Simulation.SensesOf"/>
    /// says. (Only what is about sight counts of it.)
    /// </summary>
    public SenseConfig? Eyes { get; init; }

    /// <summary>
    /// For how many ticks of simulated time nobody may have seen it before that is told. 0 tells
    /// at the first look at which nobody does; a second keeps a glance over the shoulder from counting.
    /// </summary>
    public long After { get; init; }

    /// <summary>
    /// Whether a thing nobody has seen yet counts as out of sight, from the beginning of the watch on. Normally it does not: only what was in
    /// sight once can go out of it, and until then the watch says nothing and <see cref="SightSim.UnseenFor"/> is 0.
    /// </summary>
    public bool NeverSeenCounts { get; init; }
}

/// <summary>One <see cref="SightWatchDef"/> and how things stand with it.</summary>
public sealed class SightWatch
{
    internal SightWatch(SightWatchDef def, int number, bool ofRules, long now)
    {
        Def = def;
        Number = number;
        OfRules = ofRules;
        LastSeen = now;
    }

    public SightWatchDef Def { get; }
    public string Name => Def.Name;
    /// <summary>Was it seen at the last look?</summary>
    public bool Seen { get; internal set; }
    /// <summary>Id of who saw it at the last look (the first of them, by id), or -1.</summary>
    public int By { get; internal set; } = -1;
    /// <summary><see cref="Simulation.Time"/> when it was last seen or, if it never was, when the watch began. (-1 until its first look, for one that begins with a load.)</summary>
    public long LastSeen { get; internal set; }

    /// <summary>What was last told: nothing yet, seen, or out of sight.</summary>
    internal Told LastTold;
    internal enum Told : byte { Nothing, Seen, Unseen }
    /// <summary>Nobody has seen it yet, and that does not count.</summary>
    internal bool NotMet => LastTold == Told.Nothing && !Seen && !Def.NeverSeenCounts;
    /// <summary>Tells it from others, and spreads the looks over the ticks.</summary>
    internal readonly int Number;
    /// <summary>Set up with the rules of a level, and there after any load.</summary>
    internal bool OfRules;
    // For things by name: which these are, worked out again when an entity comes, goes or is renamed.
    internal List<int>? Things;
    internal long ThingsAt = -1;
}
