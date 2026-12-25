using Sim.Ai;
using Sim.Levels;
using Sim.Rules;
using Sim.Scenarios;

namespace Sim;

/// <summary>A behaviour of a kind, with the name files know it by (<see cref="AgentKinds.RegisterBehaviour"/>).</summary>
public sealed record MindPart(string Name, Behaviour Behaviour);

/// <summary>
/// A kind of somebody as data: visitors, guards, a ghost. What it is given when it comes into being (<see cref="AgentKinds.Spawn(string, Int3, string?, double?, string?, NpcParameters?, IReadOnlyDictionary{string, long}?)"/>);
/// from then on it is an agent like any other, and a save has it as it is.
/// </summary>
public sealed record AgentKind(string Name)
{
    /// <summary>The team, by name; made if there is none of that name. Null: the player's.</summary>
    public string? Team { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = [];
    /// <summary>A body that is not like other people's (<see cref="SpiritSim.SetBody"/>). What it is tied to, if that is a thing, <see cref="TiedTo"/> says.</summary>
    public AgentBody? Body { get; init; }
    /// <summary>The name of the thing it is tied to.</summary>
    public string? TiedTo { get; init; }
    /// <summary>What it can be doing; none, and it has no mind of its own.</summary>
    public IReadOnlyList<MindPart> Behaviours { get; init; } = [];
    /// <summary>Its senses and whatever else its mind is set to; name and behaviours are those of the kind.</summary>
    public NpcArchetype Mind { get; init; } = new();
    /// <summary>The profile of its nerves (<see cref="Rules.Nerves"/>).</summary>
    public string? Nerves { get; init; }
    /// <summary>Attributes in the rules toolkit, in thousandths.</summary>
    public IReadOnlyDictionary<string, long> Stats { get; init; } = new SortedDictionary<string, long>(StringComparer.Ordinal);
    public int? CarrySlots { get; init; }
    public double? CarryCapacity { get; init; }
    public int? ActionPoints { get; init; }
}

/// <summary>
/// The kinds of agents a game or its files define, and the behaviours files may name. Rules of the game: defined again after a load, before or
/// after it. Nothing of this is in a save; agents, bodies, minds and nerves are, each where it always was.
/// </summary>
public sealed class AgentKinds
{
    private readonly Simulation _sim;
    private readonly SortedDictionary<string, AgentKind> _kinds = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, Func<Behaviour>> _behaviours = new(StringComparer.Ordinal);

    internal AgentKinds(Simulation sim)
    {
        _sim = sim;
        RegisterBehaviour("idle", () => new Idle());
        RegisterBehaviour("patrol", () => new Patrol());
        RegisterBehaviour("wander", () => new Wander());
        RegisterBehaviour("investigate", () => new Investigate());
        RegisterBehaviour("pursue", () => new Pursue());
        RegisterBehaviour("flee", () => new Flee());
        RegisterBehaviour("follow", () => new Follow());
        RegisterBehaviour("acknowledge", () => new Acknowledge());
        RegisterBehaviour("haunt", () => new Haunt());
        RegisterBehaviour("stalk", () => new Stalk());
        RegisterBehaviour("apparition", () => new Apparition());
        RegisterBehaviour("drawn", () => new Drawn());
    }

    /// <summary>
    /// Makes a behaviour known to files under a name: one of the game's own, or one of the engine's with a function files cannot write
    /// (<c>("night_watch", () => new StayWhile { Needed = … })</c>). A file may change its settings: its public init properties of simple types.
    /// </summary>
    public void RegisterBehaviour(string name, Func<Behaviour> make)
    {
        if (Scenario.NameProblem(name, "behaviour") is { } bad) throw new ArgumentException(bad, nameof(name));
        _behaviours[name] = make ?? throw new ArgumentNullException(nameof(make));
    }

    public IEnumerable<string> BehaviourNames => _behaviours.Keys;
    /// <summary>A new one of that name, or null if there is none.</summary>
    public Behaviour? NewBehaviour(string name) => _behaviours.TryGetValue(name, out var make) ? make() : null;

    /// <summary>By name.</summary>
    public IReadOnlyCollection<AgentKind> All => _kinds.Values;
    public AgentKind? Find(string name) => _kinds.GetValueOrDefault(name);

    /// <summary>Defines a kind, or another one under its name. Throws <see cref="ArgumentException"/> if something about it cannot be.</summary>
    public void Define(AgentKind kind)
    {
        ArgumentNullException.ThrowIfNull(kind);
        if (Problem(kind, name => _sim.NervesOfFiles?.ProfileNamed(name) != null) is { } problem) throw new ArgumentException(problem, nameof(kind));
        _kinds[kind.Name] = kind with { Tags = kind.Tags.ToArray(), Behaviours = kind.Behaviours.ToArray(), Stats = new SortedDictionary<string, long>(kind.Stats.ToDictionary(), StringComparer.Ordinal) };
        // Known by name at once, so that a file with agents of the kind finds it.
        if (kind.Behaviours.Count > 0) _sim.EnableNpcs().Register(MindOf(kind));
        // Tags are kept by the scenario, which has to be there before a file with tags is loaded.
        if (kind.Tags.Count > 0) _ = _sim.Scenario;
    }

    private static NpcArchetype MindOf(AgentKind kind) => kind.Mind with { Name = kind.Name, Behaviours = kind.Behaviours.Select(b => b.Behaviour).ToArray() };

    internal string? Problem(AgentKind kind, Func<string, bool> hasNerves)
    {
        if (Scenario.NameProblem(kind.Name, "kind") is { } bad) return bad;
        if (_sim.World.EntityDefs.TryGet(kind.Name, out _)) return $"'{kind.Name}' is a type of thing already";
        if (kind.Tags == null || kind.Behaviours == null || kind.Mind == null || kind.Stats == null) return "a list is missing";
        if (kind.Team != null && Scenario.NameProblem(kind.Team, "team") is { } team) return team;
        foreach (string tag in kind.Tags)
            if ((Scenario.NameProblem(tag, "tag") ?? Scenario.BuiltInTagProblem(tag)) is { } wrong) return wrong;
        if (kind.Body?.Problem() is { } body) return body;
        if (kind.TiedTo != null && (Scenario.NameProblem(kind.TiedTo, "thing") ?? (kind.Body?.Tie == null ? "what is tied to a thing needs a body with a tie" : kind.Body.Tie.Zone != null ? "it is tied to a thing or to a zone, not to both" : null)) is { } tied) return tied;
        foreach (var part in kind.Behaviours)
        {
            if (part?.Behaviour == null) return "a behaviour is missing";
            if (!_behaviours.ContainsKey(part.Name)) return $"unknown behaviour '{part.Name}' (known: {string.Join(", ", BehaviourNames)})";
            if (part.Behaviour.Problem() is { } setting) return $"behaviour '{part.Name}': {setting}";
        }
        if (kind.Behaviours.Count > 0 && !_sim.NpcsEnabled) return "it has a mind: the game has to call EnableNpcs before";
        if (kind.Behaviours.Count > 0 && (kind.Team == null || kind.Team == _sim.Factions.Names[Factions.Player])) return "it has a mind, which does nothing in the player's team: 'team' is missing";
        if (kind.Nerves != null && _sim.NervesOfFiles == null) return "it has nerves: the game has to make them (new Nerves(sim, kit)) before";
        if (kind.Nerves != null && !hasNerves(kind.Nerves)) return $"unknown nerves '{kind.Nerves}'";
        if (kind.Stats.Count > 0 && _sim.KitOfFiles == null) return "it has stats: the game has to make a rules toolkit (new RulesKit(sim, seed)) before";
        foreach (var (name, value) in kind.Stats)
        {
            if (Scenario.NameProblem(name, "stat") is { } stat) return stat;
            if (name == Rules.Nerves.FearStat) return $"'{name}' belongs to the nerves";
            if (!Fixed.InRange(value)) return $"the stat '{name}' is larger than can be";
        }
        return kind.CarrySlots < 0 || kind.CarryCapacity is { } c && !(c >= 0 && double.IsFinite(c)) || kind.ActionPoints < 0 ? "what it can carry and its action points must be 0 or more" : null;
    }

    /// <summary>
    /// Somebody of a kind comes into being. Null if a listener of <see cref="Simulation.AgentSpawned"/> loaded a file or took it away again.
    /// Throws <see cref="ArgumentException"/> for an unknown kind, or if what it is tied to is not there; then nobody came.
    /// What a listener throws comes once they are whole and have everything: they are there then.
    /// </summary>
    /// <param name="name">Its name; that of the kind if left out.</param>
    /// <param name="facing">Which way it looks, as <see cref="Agent.Facing"/>.</param>
    /// <param name="tiedTo">A zone or, if there is none of that name, a thing it is tied to instead of what its kind says.</param>
    /// <param name="parameters">Its own route, post and so on.</param>
    /// <param name="stats">Attributes, in thousandths, in place of those of the kind.</param>
    public Agent? Spawn(string kind, Int3 cell, string? name = null, double? facing = null, string? tiedTo = null, NpcParameters? parameters = null, IReadOnlyDictionary<string, long>? stats = null)
    {
        List<Exception>? errors = null;
        var agent = Spawn(kind, cell, name, facing, tiedTo, parameters, stats, ref errors);
        World.Throw(errors);
        return agent;
    }

    /// <summary>To the end: what listeners throw is noted, and nobody is left with half of what makes them one of their kind.</summary>
    private Agent? Spawn(string kind, Int3 cell, string? name, double? facing, string? tiedTo, NpcParameters? parameters, IReadOnlyDictionary<string, long>? stats, ref List<Exception>? errors)
    {
        var k = Find(kind) ?? throw new ArgumentException($"There is no kind '{kind}'", nameof(kind));
        var body = BodyOf(k, tiedTo);
        parameters = parameters?.Checked();
        if (stats != null)
            foreach (var (stat, value) in stats)
                if (!k.Stats.ContainsKey(stat) || !Fixed.InRange(value)) throw new ArgumentException($"'{kind}' has no stat '{stat}', or it cannot be {value}", nameof(stats));
        // Whoever saves because somebody came has them whole in the file.
        using var telling = _sim.World.Telling();
        int loads = _sim.World.LoadCount;
        var agent = _sim.Spawn(name ?? k.Name, cell, ref errors);
        if (_sim.World.LoadCount != loads || agent.Gone) return null;
        if (k.Team != null) agent.Team = _sim.Factions.Define(k.Team);
        if (facing is { } f) agent.Facing = f;
        if (k.CarrySlots is { } slots) agent.CarrySlots = slots;
        if (k.CarryCapacity is { } weight) agent.CarryCapacity = weight;
        if (k.ActionPoints is { } points) agent.MaxActionPoints = points;
        if (body != null) _sim.Spirits.SetBody(agent, body);
        foreach (var (stat, value) in k.Stats) _sim.KitOfFiles!.Stats.Define(RuleOwner.Of(agent), stat, stats?.GetValueOrDefault(stat, value) ?? value);
        if (k.Behaviours.Count > 0)
        {
            var npcs = _sim.EnableNpcs();
            npcs.Add(agent, npcs.ArchetypeNamed(k.Name) ?? npcs.Register(MindOf(k)), parameters);
        }
        // Who is told of these may do anything.
        if (k.Nerves != null)
            try { _sim.NervesOfFiles!.Add(agent, k.Nerves); }
            catch (Exception e) { World.Note(e, ref errors); }
        foreach (string tag in k.Tags)
        {
            if (_sim.World.LoadCount != loads || agent.Gone) return null;
            try { _sim.Scenario.State.Tag(agent, tag); }
            catch (Exception e) { World.Note(e, ref errors); }
        }
        return _sim.World.LoadCount != loads || agent.Gone ? null : agent;
    }

    /// <summary>
    /// Somebody of a kind comes to a marker, looking as it says: for rules (<c>{ "bring": "ghost", "to": "attic" }</c>). Whoever needs a floor comes to the
    /// nearest free place there if somebody is in theirs. Null, and nothing happens, if there is none, or what it is tied to is not there.
    /// </summary>
    public Agent? Bring(string kind, string marker, string? name = null, string? tiedTo = null)
    {
        if (Find(kind) is not { } k || !_sim.World.Markers.TryGet(marker, out var at)) return null;
        string? thing = tiedTo ?? k.TiedTo;
        if (thing != null && !(tiedTo != null && _sim.World.Zones.Has(tiedTo)) && _sim.Scenario.FindEntity(thing) == null || tiedTo != null && k.Body == null) return null;
        var cell = at.Cell;
        if (k.Body is not { Floats: true })
        {
            var free = Nav.NearbyStandable(_sim.World, cell, 9).Where(c => !_sim.Agents.Any(a => a.InTheWay && a.Cell == c)).Take(1).ToArray();
            if (free.Length == 0) return null;
            cell = free[0];
        }
        return Spawn(kind, cell, name, at.Facing is { } degrees ? Facing.ToRadians(degrees) : null, tiedTo);
    }

    private AgentBody? BodyOf(AgentKind k, string? tiedTo)
    {
        if (tiedTo != null && k.Body == null) throw new ArgumentException($"'{k.Name}' has no body that could be tied to anything", nameof(tiedTo));
        string? thing = k.TiedTo;
        var tie = k.Body?.Tie;
        if (tiedTo != null)
        {
            bool zone = _sim.World.Zones.Has(tiedTo);
            tie = (tie ?? new Tie()) with { Zone = zone ? tiedTo : null };
            thing = zone ? null : tiedTo;
        }
        if (thing != null) tie = tie! with { Thing = (_sim.Scenario.FindEntity(thing) ?? throw new ArgumentException($"'{k.Name}' is tied to '{thing}', which is not there")).Id };
        return k.Body == null ? null : k.Body with { Tie = tie };
    }

    /// <summary>
    /// Brings everybody a level lists: every object whose type is a kind, in their order, and returns the objects of types that are neither kinds nor
    /// things (which are <see cref="LevelEntities.Spawn"/>'s, to be called before, for what they are tied to).
    /// <c>object visitor 3,1,8 facing=e name=wren fearfulness=0.7</c>: with <c>name</c>, <c>tie</c> (a zone or a thing), <c>route</c> and <c>post</c>
    /// (<c>route=@rounds</c>, for patrol and idle), and values for the stats of the kind. Throws <see cref="InvalidOperationException"/>, naming
    /// the object, for one that cannot be. Ends early if a listener loads a file.
    /// </summary>
    public List<LevelObject> Spawn(Level level)
    {
        ArgumentNullException.ThrowIfNull(level);
        if (level.World != _sim.World) throw new ArgumentException("The level is of another world", nameof(level));
        var rest = new List<LevelObject>();
        using var telling = _sim.World.Telling();
        int loads = _sim.World.LoadCount;
        List<Exception>? errors = null;
        foreach (var o in level.ObjectsToBuild())
        {
            if (Find(o.Type) is not { } kind)
            {
                if (!_sim.World.EntityDefs.TryGet(o.Type, out _)) rest.Add(o);
                continue;
            }
            if (o.Face != null) throw new InvalidOperationException($"{o}: somebody is not mounted on a face; drop face=");
            if (kind.Body == null && !Nav.IsStandable(_sim.World, o.Cell, ignoreFill: true)) throw new InvalidOperationException($"{o}: nobody can stand there");
            var stats = new SortedDictionary<string, long>(StringComparer.Ordinal);
            var own = new NpcParameters();
            foreach (var (key, value) in o.Data)
                switch (key)
                {
                    case "name": case "tie": break;
                    case "route":
                        if (!value.StartsWith('@') || !level.Routes.TryGet(value[1..], out var route)) throw new InvalidOperationException($"{o}: route= names a route, as @rounds");
                        var waits = route.Data.List("wait");
                        own = own with { Waypoints = route.Points.Select((p, i) => new Waypoint(p.Cell, i < waits.Length && double.TryParse(waits[i], System.Globalization.CultureInfo.InvariantCulture, out double wait) ? wait : 0, p.FacingRadians)).ToArray() };
                        break;
                    case "post":
                        if (!value.StartsWith('@') || !level.Markers.TryGet(value[1..], out var post)) throw new InvalidOperationException($"{o}: post= names a marker, as @gate");
                        own = own with { Post = post.Cell, PostFacing = post.Facing is { } degrees ? Facing.ToRadians(degrees) : null };
                        break;
                    default:
                        if (!kind.Stats.ContainsKey(key)) throw new InvalidOperationException($"{o}: unknown setting '{key}' (known: {string.Join(", ", new[] { "name", "tie", "route", "post" }.Concat(kind.Stats.Keys))})");
                        if (!decimal.TryParse(value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal points) || Points(points) is not { } amount)
                            throw new InvalidOperationException($"{o}: '{key}' is a number with up to three decimals, not '{value}'");
                        stats[key] = amount;
                        break;
                }
            try { Spawn(o.Type, o.Cell, o.Data.Text("name"), o.FacingRadians, o.Data.Text("tie"), own, stats, ref errors); }
            catch (ArgumentException e) { throw new InvalidOperationException($"{o}: {e.Message}", e); }
            if (_sim.World.LoadCount != loads) break;
        }
        World.Throw(errors);
        return rest;
    }

    /// <summary>Points as a file says them in the thousandths they are kept in; null if it is not a whole number of those, or too many.</summary>
    internal static long? Points(decimal points) =>
        Math.Abs(points) <= Fixed.Limit / Fixed.One && points * Fixed.One is var all && all == decimal.Truncate(all) && Fixed.InRange((long)all) ? (long)all : null;
}

public sealed partial class Simulation
{
    private AgentKinds? _kinds;

    /// <summary>Kinds of agents as data, by themselves or from a scenario file, and the behaviours files may name. Made at first use.</summary>
    public AgentKinds Kinds => _kinds ??= new AgentKinds(this);
    internal AgentKinds? KindsIfAny => _kinds;
    internal bool NpcsEnabled => _npcs != null;

    /// <summary>The first toolkit and the first nerves made for this simulation: those files mean.</summary>
    internal RulesKit? KitOfFiles;
    internal Nerves? NervesOfFiles;
}
