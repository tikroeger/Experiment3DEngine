using Sim.Ai;

namespace Sim.Rules;

/// <summary>What works on somebody's nerves.</summary>
public enum NerveCause : byte
{
    /// <summary>Standing where it is darker than <see cref="NerveSource.Level"/> (0 to 255).</summary>
    Dark,
    /// <summary>Standing where it is as light as <see cref="NerveSource.Level"/>, or lighter.</summary>
    Light,
    /// <summary>Nobody of <see cref="NerveSource.Who"/> (left out: of one's own team) is within <see cref="NerveSource.Within"/>.</summary>
    Alone,
    /// <summary>Somebody of them is.</summary>
    Company,
    /// <summary>It is colder than <see cref="NerveSource.Level"/> °C.</summary>
    Cold,
    /// <summary>A thing called <see cref="NerveSource.Thing"/> that is not switched off is within <see cref="NerveSource.Within"/>, seen or not: a fire, a charm.</summary>
    Near,
    /// <summary>It sees somebody of <see cref="NerveSource.Who"/> or a thing called <see cref="NerveSource.Thing"/> within <see cref="NerveSource.Within"/>: blood, a doll, a ghost.</summary>
    Sees,
    /// <summary>It hears a noise as loud as <see cref="NerveSource.Level"/> (metres of reach left) that nobody on good terms with it made.</summary>
    Hears,
    /// <summary>Somebody of <see cref="NerveSource.Who"/> (left out: of its own team) within <see cref="NerveSource.Within"/> is in the reaction <see cref="NerveSource.Reaction"/>.</summary>
    Panic,
    /// <summary>Always: how somebody calms down by itself.</summary>
    Always,
}

/// <summary>
/// One thing that works on the nerves. Amounts are in thousandths of a point like all of the rules toolkit
/// (<see cref="Fixed"/>); above 0 frightens, below 0 calms.
/// </summary>
/// <param name="PerSecond">What it does for as long as it lasts, a second.</param>
public sealed record NerveSource(NerveCause Cause, long PerSecond = 0)
{
    /// <summary>What it does at once when it begins: at first sight, at a bang.</summary>
    public long Shock { get; init; }
    /// <summary>Seconds after which the same thing can shock again, counted from when it was last there.</summary>
    public int Again { get; init; } = 20;
    public double Within { get; init; } = 8;
    public int Level { get; init; }
    /// <summary>A tag of scenario logic, "team:2" and "party" among them.</summary>
    public string? Who { get; init; }
    /// <summary>A thing by the name rules know it by.</summary>
    public string? Thing { get; init; }
    public string? Reaction { get; init; }
}

/// <summary>
/// What fear does to somebody: begins when it has risen to <paramref name="From"/> and ends when it has sunk to
/// <paramref name="Until"/>. What that means (it stutters, refuses, runs, freezes, faints, sees things) is the game's.
/// </summary>
public sealed record NerveReaction(string Name, long From, long Until)
{
    /// <summary>A tag of scenario logic that the agent has while it lasts, so that rules, watches and conditions can go by it.</summary>
    public string? Tag { get; init; }
}

/// <summary>A kind of nerves as data: of the crew, of visitors, of somebody who has seen it all.</summary>
public sealed record NerveProfile(string Name)
{
    public IReadOnlyList<NerveSource> Sources { get; init; } = [];
    public IReadOnlyList<NerveReaction> Reactions { get; init; } = [];
    /// <summary>The most fear there is.</summary>
    public long Capacity { get; init; } = 100 * Fixed.One;

    internal string? Problem()
    {
        if (string.IsNullOrEmpty(Name)) return "a profile needs a name";
        if (Sources == null || Reactions == null) return $"'{Name}': a list is missing";
        if (Capacity <= 0 || !Fixed.InRange(Capacity)) return $"'{Name}': the most fear there is must be above 0";
        foreach (var s in Sources)
        {
            if (s == null || s.Cause > NerveCause.Always) return $"'{Name}': a source is missing or unknown";
            if (Math.Abs(s.PerSecond) > MostPerSecond || Math.Abs(s.Shock) > MostPerSecond) return $"'{Name}': {s.Cause} changes more than can be";
            if (s.Again < 0 || !(s.Within >= 0)) return $"'{Name}': {s.Cause} has a distance or a time below 0";
            if (s.Cause == NerveCause.Near && string.IsNullOrEmpty(s.Thing)) return $"'{Name}': near what?";
            if (s.Cause == NerveCause.Sees && string.IsNullOrEmpty(s.Thing) && string.IsNullOrEmpty(s.Who)) return $"'{Name}': sees what or whom?";
            if (s.Cause == NerveCause.Panic && string.IsNullOrEmpty(s.Reaction)) return $"'{Name}': which reaction of others?";
        }
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in Reactions)
        {
            if (r == null || string.IsNullOrEmpty(r.Name) || !names.Add(r.Name)) return $"'{Name}': a reaction has no name of its own";
            if (r.Until >= r.From) return $"'{Name}': '{r.Name}' would end where it begins";
            if (r.Tag != null && (Scenarios.Scenario.NameProblem(r.Tag, "tag") ?? Scenarios.Scenario.BuiltInTagProblem(r.Tag)) is { } bad) return bad;
        }
        return null;
    }

    private const long MostPerSecond = 1L << 40;
}

/// <summary>
/// A kit for the nerves of people, on top of the rules toolkit: fear is a pool there (<see cref="FearStat"/>), so modifiers, effects
/// and displays work with it as with any other. What frightens and calms, and what fear does to somebody, is data
/// (<see cref="NerveProfile"/>). For anybody: those the player leads, visitors, staff, the ghost itself.
///
/// In real time every agent is looked at once every half a second. In turns those who take turns are looked at when their own turn ends,
/// for as long as a turn stands for (<see cref="RulesKit.TurnTicks"/>), so that thinking, or somebody else's long walk, frightens nobody.
///
/// Profiles are rules of the game and are registered again after a load; who has which, what lasts and what has shocked whom is saved.
/// </summary>
public sealed class Nerves
{
    public const string FearStat = "fear";
    /// <summary>An attribute an agent may have: a factor on everything that frightens it (1000 is as anybody, 500 half as much).</summary>
    public const string FearfulnessStat = "fearfulness";
    public const string DefaultKey = "nerves";
    /// <summary>In <see cref="StepPhase.AfterAgents"/>: before the rules toolkit (50).</summary>
    public const int SystemOrder = 45;
    /// <summary>Ticks between two looks in real time.</summary>
    public const int LookInterval = 30;

    private sealed class State(Agent agent, string profile)
    {
        public readonly Agent Agent = agent;
        public readonly string Profile = profile;
        /// <summary>Reactions that last, in the order they began.</summary>
        public readonly List<string> Active = new();
        /// <summary>What has shocked it: which source, by whom or what, and when that was last there.</summary>
        public readonly List<(int Source, int By, long Last)> Shocks = new();
    }

    private readonly Simulation _sim;
    private readonly RulesKit _kit;
    private readonly Dictionary<string, NerveProfile> _profiles = new(StringComparer.Ordinal);
    private readonly SortedDictionary<int, State> _states = new();
    private readonly List<int> _scratch = new();
    /// <summary>
    /// Those whose fear is another, in the order it became so. They react when the rules toolkit has told all it had to: not as handlers in the
    /// middle of that, or a scream that goes from one to the next would be taken for handlers that set each other off without end.
    /// </summary>
    private readonly Queue<int> _toReact = new();
    private bool _reacting;

    public Nerves(Simulation sim, RulesKit kit, string key = DefaultKey)
    {
        (_sim, _kit) = (sim, kit);
        sim.NervesOfFiles ??= this;
        kit.Stats.Changed += (stat, _, _) => { if (stat.Name == FearStat && stat.Owner.Kind == OwnerKind.Agent) _toReact.Enqueue(stat.Owner.Id); };
        kit.Settled += ReactAll;
        sim.World.Reloaded += () =>
        {
            _states.Clear();
            _toReact.Clear();
        };
        sim.World.AttachOptionalState(key, 2, Save, (r, version) => // 2: who has still to react
        {
            var (saved, toReact) = Read(r, version);
            return () =>
            {
                _waiting = saved;
                Settle();
                foreach (int id in toReact) _toReact.Enqueue(id);
            };
        });
        sim.World.Loaded += () => { Settle(); _waiting = null; };
        sim.AddSystem(key, StepPhase.AfterAgents, SystemOrder, info => Step(info.Elapsed));
        sim.TurnEnded += agent => { if (agent.Present && _states.TryGetValue(agent.Id, out var s)) Look(s, kit.TurnTicks); };
        sim.NoiseEmitted += Hear;
        sim.AgentLeft += agent =>
        {
            if (_states.ContainsKey(agent.Id)) Remove(agent);
        };
    }

    /// <summary>A reaction has begun (true) or ended (false).</summary>
    public event Action<Agent, NerveReaction, bool>? Reacts;

    public void Register(NerveProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.Problem() is { } problem) throw new ArgumentException(problem, nameof(profile));
        _profiles[profile.Name] = profile with { Sources = profile.Sources.ToArray(), Reactions = profile.Reactions.ToArray() };
        // Tags are kept by the scenario, which has to be there before a file with tags is loaded.
        if (profile.Reactions.Any(r => r.Tag != null)) _ = _sim.Scenario;
    }

    /// <summary>The profiles, by name.</summary>
    public IReadOnlyList<NerveProfile> Profiles => _profiles.Values.OrderBy(p => p.Name, StringComparer.Ordinal).ToArray();
    public NerveProfile? ProfileNamed(string name) => _profiles.GetValueOrDefault(name);

    /// <summary>Gives an agent nerves, calm ones, or others than it had (it keeps its fear).</summary>
    public void Add(Agent agent, string profile)
    {
        if (!_profiles.TryGetValue(profile, out var p)) throw new ArgumentException($"No profile '{profile}' is registered", nameof(profile));
        if (_sim.AgentById(agent.Id) != agent) throw new ArgumentException("The agent is not in this simulation", nameof(agent));
        List<Exception>? errors = null;
        int loads = _sim.World.LoadCount;
        if (_states.TryGetValue(agent.Id, out var had)) EndAll(had, ref errors);
        if (_sim.World.LoadCount != loads || agent.Gone)
        {
            World.Throw(errors);
            return;
        }
        _states[agent.Id] = new State(agent, profile);
        var owner = RuleOwner.Of(agent);
        if (_kit.Stats.Find(owner, FearStat) is { } fear) _kit.Stats.SetBase(fear, p.Capacity);
        else _kit.Stats.DefinePool(owner, FearStat, p.Capacity, start: 0);
        try { React(agent.Id); }
        catch (Exception e) { World.Note(e, ref errors); }
        World.Throw(errors);
    }

    /// <summary>Takes its nerves away: nothing frightens it any more. What lasted ends.</summary>
    public bool Remove(Agent agent)
    {
        if (!_states.Remove(agent.Id, out var state)) return false;
        if (_kit.Stats.Find(RuleOwner.Of(agent), FearStat) is { } fear) _kit.Stats.Remove(fear);
        List<Exception>? errors = null;
        EndAll(state, ref errors);
        World.Throw(errors);
        return true;
    }

    public bool Has(Agent agent) => _states.ContainsKey(agent.Id);
    public string? ProfileOf(Agent agent) => _states.TryGetValue(agent.Id, out var s) ? s.Profile : null;
    /// <summary>How afraid it is, in thousandths of a point.</summary>
    public long FearOf(Agent agent) => _kit.Stats.Find(RuleOwner.Of(agent), FearStat)?.Current ?? 0;
    /// <summary>The names of the reactions it is in, in the order they began.</summary>
    public IReadOnlyList<string> ReactionsOf(Agent agent) => _states.TryGetValue(agent.Id, out var s) ? s.Active : [];
    public bool IsIn(Agent agent, string reaction) => _states.TryGetValue(agent.Id, out var s) && s.Active.Contains(reaction);

    /// <summary>
    /// What works on somebody where they are now, in the order of their profile: for a view that says why somebody is afraid, or what calms them.
    /// Looked at when asked, so not every frame for a crowd; changes nothing. What is heard lasts no time and is not among it.
    /// </summary>
    public IReadOnlyList<NerveSource> WorkingOn(Agent agent)
    {
        if (!agent.Present || !_states.TryGetValue(agent.Id, out var state) || !_profiles.TryGetValue(state.Profile, out var profile)) return [];
        long none = 0;
        return profile.Sources.Where(s => s.Cause != NerveCause.Hears && Works(state, s, Asked, 0, ref none)).ToArray();
    }

    /// <summary>Frightens somebody (as much as its <see cref="FearfulnessStat"/> lets it) or, below 0, calms it. Returns by how much its fear changed.</summary>
    public long Frighten(Agent agent, long amount) =>
        _states.ContainsKey(agent.Id) && _kit.Stats.Find(RuleOwner.Of(agent), FearStat) is { } fear ? _kit.Stats.Change(fear, Felt(agent, amount)) : 0;

    private long Felt(Agent agent, long amount) =>
        amount > 0 && _kit.Stats.Find(RuleOwner.Of(agent), FearfulnessStat) is { } factor ? Fixed.Mul(amount, Math.Max(0, factor.Value)) : amount;

    private void Step(int elapsed)
    {
        ReactAll(); // what a file saved by a handler still had to do, or one that threw has kept from being done
        if (elapsed <= 0 || _states.Count == 0) return;
        _scratch.Clear();
        foreach (var (id, state) in _states)
            if ((_sim.Time + id * 7L) / LookInterval != (_sim.Time + id * 7L - elapsed) / LookInterval && state.Agent.Present
                && (_sim.Mode != TimeMode.TurnBased || !state.Agent.TakesTurns)) _scratch.Add(id);
        int loads = _sim.World.LoadCount;
        for (int i = 0; i < _scratch.Count && _sim.World.LoadCount == loads; i++)
            if (_states.TryGetValue(_scratch[i], out var state) && state.Agent.Present) Look(state, LookInterval);
    }

    /// <summary>What all sources together did to it in so many ticks.</summary>
    private void Look(State state, int ticks)
    {
        if (!_profiles.TryGetValue(state.Profile, out var profile)) return;
        long now = _sim.Time, more = 0, less = 0;
        for (int i = 0; i < profile.Sources.Count; i++)
        {
            var source = profile.Sources[i];
            if (source.Cause == NerveCause.Hears || !Works(state, source, i, now, ref more)) continue;
            long amount = source.PerSecond * ticks / RulesKit.TicksPerSecond;
            if (amount > 0) more += amount; else less += amount;
        }
        for (int i = state.Shocks.Count - 1; i >= 0; i--)
            if (state.Shocks[i].Source >= profile.Sources.Count || now - state.Shocks[i].Last > profile.Sources[state.Shocks[i].Source].Again * 60L) state.Shocks.RemoveAt(i);
        long change = Felt(state.Agent, Math.Min(more, Fixed.Limit)) + less;
        if (change != 0 && _kit.Stats.Find(RuleOwner.Of(state.Agent), FearStat) is { } fear) _kit.Stats.Change(fear, change);
    }

    private const int Nobody = int.MinValue;
    /// <summary>In place of the number of a source: somebody only asks, and nothing is noted.</summary>
    private const int Asked = -1;

    /// <summary>Does a source work on somebody now? Shocks are added to <paramref name="shock"/>.</summary>
    private bool Works(State state, NerveSource source, int index, long now, ref long shock)
    {
        var me = state.Agent;
        bool works = false;
        switch (source.Cause)
        {
            case NerveCause.Always: return true;
            case NerveCause.Dark: works = _sim.LightSeenAt(me.Cell) < source.Level; break;
            case NerveCause.Light: works = _sim.LightSeenAt(me.Cell) >= source.Level; break;
            case NerveCause.Cold: works = _sim.World.GetTemperature(me.Cell) < source.Level; break;
            case NerveCause.Alone: works = !Company(me, source, null); break;
            case NerveCause.Company: works = Company(me, source, null); break;
            case NerveCause.Panic: works = Company(me, source, source.Reaction); break;
            default:
                bool sees = source.Cause == NerveCause.Sees;
                if (sees && source.Who != null)
                    foreach (var other in _sim.AgentList)
                    {
                        if (other == me || !other.Present || !_sim.HasTag(other, source.Who) || Apart(me, other.X, other.Y, other.Z) > source.Within * source.Within
                            || !_sim.Sight.Sees(me, other)) continue;
                        works = true;
                        Note(state, source, index, other.Id, now, ref shock);
                    }
                if (source.Thing != null)
                    foreach (var e in _sim.World.Entities.All)
                    {
                        if (Scenarios.Scenario.HandleOf(e) != source.Thing || e.Placement is EntityPlacement.None or EntityPlacement.Contained
                            || e.Get(StateKeys.On).Kind != EntityValueKind.None && !e.IsOn) continue;
                        var at = _sim.PlaceOf(e);
                        if (Apart(me, at.X + 0.5, at.Y, at.Z + 0.5) > source.Within * source.Within || sees && !_sim.Sight.Sees(me, e)) continue;
                        works = true;
                        Note(state, source, index, -1 - e.Id, now, ref shock);
                    }
                return works;
        }
        if (works) Note(state, source, index, Nobody, now, ref shock);
        return works;
    }

    private static double Apart(Agent a, double x, double y, double z) => (a.X - x) * (a.X - x) + (a.Y - y) * (a.Y - y) + (a.Z - z) * (a.Z - z);

    private bool Company(Agent me, NerveSource source, string? reaction)
    {
        foreach (var other in _sim.AgentList)
            if (other != me && other.Present && (source.Who == null ? other.Team == me.Team : _sim.HasTag(other, source.Who))
                && Apart(me, other.X, other.Y, other.Z) <= source.Within * source.Within && (reaction == null || IsIn(other, reaction))) return true;
        return false;
    }

    /// <summary>It is there: a shock if it was not a while ago.</summary>
    private static void Note(State state, NerveSource source, int index, int by, long now, ref long shock)
    {
        if (index == Asked || source.Shock == 0) return;
        for (int i = 0; i < state.Shocks.Count; i++)
        {
            if (state.Shocks[i].Source != index || state.Shocks[i].By != by) continue;
            if (now - state.Shocks[i].Last > source.Again * 60L) shock += source.Shock;
            state.Shocks[i] = (index, by, now);
            return;
        }
        shock += source.Shock;
        state.Shocks.Add((index, by, now));
    }

    private void Hear(Noise noise)
    {
        if (_states.Count == 0) return;
        List<(int Id, long Shock)>? shocked = null;
        foreach (var (id, state) in _states)
        {
            var me = state.Agent;
            if (!me.Present || noise.Source == me || !_profiles.TryGetValue(state.Profile, out var profile)) continue;
            if (noise.Source is { } who && _sim.Factions.Get(me.Team, who.Team) == Relation.Ally) continue;
            double heard = -1;
            long shock = 0;
            for (int i = 0; i < profile.Sources.Count; i++)
            {
                var source = profile.Sources[i];
                if (source.Cause != NerveCause.Hears) continue;
                if (Apart(me, noise.Position.X, noise.Position.Y, noise.Position.Z) > noise.Loudness * noise.Loudness) break;
                if (heard < 0) heard = Sound.HearingAt(_sim.World, noise.Position.Cell, noise.Loudness, me.Cell);
                if (heard > 0 && heard >= source.Level) Note(state, source, i, noise.Source?.Id ?? Nobody, _sim.Time, ref shock);
            }
            if (shock != 0) (shocked ??= new()).Add((id, shock));
        }
        if (shocked == null) return;
        int loads = _sim.World.LoadCount;
        using var _ = _kit.Begin(); // one change: whoever hears of the first, all are frightened
        foreach (var (id, shock) in shocked)
            if (_sim.World.LoadCount == loads && _sim.AgentById(id) is { } agent) Frighten(agent, shock);
    }

    // ---- reactions ----

    /// <summary>All whose fear is another react, and those whom that frightens. Each is in the queue until it is done, so that a save made by a handler has it.</summary>
    private void ReactAll()
    {
        if (_reacting || _toReact.Count == 0) return;
        _reacting = true;
        int loads = _sim.World.LoadCount, told = 0;
        try
        {
            while (_sim.World.LoadCount == loads && _toReact.TryPeek(out int id))
            {
                told += React(id);
                if (_sim.World.LoadCount != loads) return;
                _toReact.Dequeue();
                if (told <= RulesKit.MaxCascadeEvents) continue;
                _toReact.Clear();
                throw new InvalidOperationException($"Handlers of reactions keep frightening and calming agents by turns (more than {RulesKit.MaxCascadeEvents} reactions from one change)");
            }
        }
        finally { _reacting = false; }
    }

    /// <summary>Its fear is another: what begins, what ends. One after the other, each told when it is so; what listeners throw comes at the end. Returns how many there were.</summary>
    private int React(int id)
    {
        int loads = _sim.World.LoadCount, told = 0;
        List<Exception>? errors = null;
        for (int i = 0; _sim.World.LoadCount == loads && _states.TryGetValue(id, out var state) && _profiles.TryGetValue(state.Profile, out var profile)
            && Next(state, profile) is { } next; i++)
        {
            if (i >= RulesKit.MaxCascade + profile.Reactions.Count)
            {
                _toReact.Clear();
                throw new InvalidOperationException($"Handlers of the reaction '{next.Name}' keep frightening and calming the agent by turns");
            }
            bool begins = !state.Active.Contains(next.Name);
            if (begins) state.Active.Add(next.Name); else state.Active.Remove(next.Name);
            told++;
            Tell(state.Agent, next, begins, ref errors);
        }
        World.Throw(errors);
        return told;
    }

    private NerveReaction? Next(State state, NerveProfile profile)
    {
        long fear = FearOf(state.Agent);
        foreach (var r in profile.Reactions)
            if (state.Active.Contains(r.Name) ? fear <= r.Until : fear >= r.From) return r;
        return null;
    }

    private void EndAll(State state, ref List<Exception>? errors)
    {
        if (!_profiles.TryGetValue(state.Profile, out var profile)) return;
        int loads = _sim.World.LoadCount;
        foreach (var r in profile.Reactions)
            if (_sim.World.LoadCount == loads && state.Active.Remove(r.Name)) Tell(state.Agent, r, false, ref errors);
    }

    private void Tell(Agent agent, NerveReaction reaction, bool begins, ref List<Exception>? errors)
    {
        int loads = _sim.World.LoadCount;
        try { if (reaction.Tag != null && !agent.Gone) _sim.Scenario.State.SetTag(agent.Id, reaction.Tag, begins); }
        catch (Exception e) { World.Note(e, ref errors); }
        if (_sim.World.LoadCount != loads) return;
        try { using (_sim.World.Telling()) Reacts?.Invoke(agent, reaction, begins); }
        catch (Exception e) { World.Note(e, ref errors); }
    }

    // ---- saving ----

    private sealed record Saved(int Id, string Profile, List<string> Active, List<(int, int, long)> Shocks);
    private List<Saved>? _waiting;

    private void Settle()
    {
        if (_waiting == null) return;
        _states.Clear();
        foreach (var s in _waiting)
        {
            if (_sim.AgentById(s.Id) is not { } agent) continue;
            var state = _states[s.Id] = new State(agent, s.Profile);
            state.Active.AddRange(s.Active);
            state.Shocks.AddRange(s.Shocks);
        }
    }

    private void Save(BinaryWriter w)
    {
        if (_states.Count == 0) return;
        w.Write(_states.Count);
        foreach (var (id, s) in _states)
        {
            w.Write(id);
            w.Write(s.Profile);
            w.Write(s.Active.Count);
            foreach (string name in s.Active) w.Write(name);
            w.Write(s.Shocks.Count);
            foreach (var (source, by, last) in s.Shocks) { w.Write(source); w.Write(by); w.Write(last); }
        }
        w.Write(_toReact.Count);
        foreach (int id in _toReact) w.Write(id);
    }

    private static (List<Saved> States, List<int> ToReact) Read(BinaryReader r, int version)
    {
        var saved = new List<Saved>();
        for (int n = Count(r), last = -1; n > 0; n--)
        {
            int id = r.ReadInt32();
            if (id <= last) throw Damaged();
            last = id;
            string profile = r.ReadString();
            var active = new List<string>();
            for (int k = Count(r); k > 0; k--) active.Add(r.ReadString());
            if (profile.Length == 0 || active.Contains("") || active.Distinct(StringComparer.Ordinal).Count() != active.Count) throw Damaged();
            var shocks = new List<(int, int, long)>();
            for (int k = Count(r); k > 0; k--)
            {
                var shock = (Source: r.ReadInt32(), By: r.ReadInt32(), Last: r.ReadInt64());
                if (shock.Source < 0 || shock.Last < 0) throw Damaged();
                shocks.Add(shock);
            }
            saved.Add(new Saved(id, profile, active, shocks));
        }
        var toReact = new List<int>();
        for (int k = version < 2 ? 0 : Count(r); k > 0; k--) toReact.Add(r.ReadInt32());
        return (saved, toReact);

        static int Count(BinaryReader r) => r.ReadInt32() is var n && n >= 0 && n <= r.BaseStream.Length ? n : throw Damaged();
        static InvalidDataException Damaged() => new("The nerves of agents are damaged");
    }
}
