namespace Sim;

/// <summary>
/// What agents are exposed to: flames, hot and cold air, gas, explosions, debris from above.
/// It measures and tells; what it does to somebody (hit points, fear, coughing) is the game's.
///
/// A kind of agent has limits (<see cref="HazardLimits"/>). What reaches one is told by
/// <see cref="Exposed"/>: what lasts when it begins, at intervals while it holds, and when it
/// is over; a blow once. <see cref="Of(Agent)"/> says what holds now.
///
/// Only agents that take part are looked at, once per step of the world and thus never while a
/// player thinks. Blows are noted the moment they fall and told at the end of the tick, after
/// the agents, or in the step of the world. So everything is told from two fixed places, one
/// thing after the other, and never in the middle of an explosion. What waits is saved.
///
/// Handlers may do anything. What they cause is told the next time, so no chain of them runs
/// within one step. If one fails, the others still hear of everything.
/// </summary>
public sealed partial class HazardSim
{
    private sealed class Running
    {
        public HazardKind Kind;
        public ushort Gas;
        public int Strength;
        public Int3 Source;
        public int Steps;
        /// <summary>Steps below the limit in a row.</summary>
        public int Below;
        /// <summary>Reached its limit in this step; only within one.</summary>
        public bool Fresh;
    }

    private sealed class Due
    {
        /// <summary>Of an agent, or of an entity if <see cref="IsEntity"/>.</summary>
        public int Id;
        public bool IsEntity;
        public HazardKind Kind;
        public HazardPhase Phase;
        public int Strength, Steps;
        public Int3 Source;
        public ushort Gas;
        // Only of an impact.
        public int Thing, By = -1;
        public string Type = "", Cause = "";
    }

    private readonly Simulation _sim;
    private readonly World _world;
    private readonly Dictionary<string, HazardLimits> _defs = new(StringComparer.Ordinal);
    private string? _everyone;
    /// <summary>The agents with a kind of their own.</summary>
    private readonly SortedDictionary<int, string> _kinds = new();
    /// <summary>What agents are exposed to, by id, each list in order of kind and gas. Nobody has an empty one.</summary>
    private readonly Dictionary<int, List<Running>> _running = new();
    private readonly List<int> _gone = new();
    private readonly Queue<Due> _due = new();
    /// <summary>While things are told: how many of <see cref="_due"/> still belong to this time.</summary>
    private int _batch;
    private bool _telling;
    private int _generation;

    internal HazardSim(Simulation sim)
    {
        _sim = sim;
        _world = sim.World;
        _world.AttachOptionalState(StateKey, StateVersion, SaveState, PrepareState);
        _world.Reloaded += Reset;
    }

    /// <summary>Something happens to an agent.</summary>
    public event Action<HazardEvent>? Exposed;

    /// <summary>
    /// An explosion reached an entity whose type has <see cref="EntityDef.FeelsBlast"/>. It is as
    /// it was: the handler removes it, places it elsewhere, or sets a state.
    /// </summary>
    public event Action<EntityBlast>? EntityBlasted;

    // ---- who notices what ----

    /// <summary>
    /// Gives limits a name, or a name new limits. Not saved: a game does this at every start,
    /// before the first step, as with its jobs.
    /// </summary>
    public void Define(string kind, HazardLimits limits)
    {
        ArgumentException.ThrowIfNullOrEmpty(kind);
        ArgumentNullException.ThrowIfNull(limits);
        _defs[kind] = limits;
    }

    /// <summary>The kind of every agent that has none of its own; null, the default, for none. Not saved, as <see cref="Define"/>.</summary>
    public string? Everyone
    {
        get => _everyone;
        set => _everyone = value != "" ? value : throw new ArgumentException("A kind has a name", nameof(value));
    }

    /// <summary>Gives an agent a kind of its own, or takes it away again (null). Saved with the world.</summary>
    public void SetKind(Agent agent, string? kind)
    {
        if (kind == "") throw new ArgumentException("A kind has a name", nameof(kind));
        if (agent.Gone) return;
        if (kind == null) _kinds.Remove(agent.Id);
        else _kinds[agent.Id] = kind;
    }

    public string? KindOf(Agent agent) => _kinds.Count > 0 && _kinds.TryGetValue(agent.Id, out var own) ? own : _everyone;

    /// <summary>The limits that go for an agent; null if it has no kind, or one that is not defined.</summary>
    public HazardLimits? LimitsOf(Agent agent) => KindOf(agent) is { } kind ? _defs.GetValueOrDefault(kind) : null;

    // ---- asking ----

    /// <summary>What an agent is exposed to now, in order of kind and gas, also right after a load. A new list on every call.</summary>
    public IReadOnlyList<Exposure> Of(Agent agent)
    {
        if (!_running.TryGetValue(agent.Id, out var list)) return Array.Empty<Exposure>();
        var now = new List<Exposure>(list.Count);
        foreach (var r in list) now.Add(new Exposure(r.Kind, r.Strength, r.Source, r.Gas, r.Steps));
        return now;
    }

    /// <summary>What an agent is exposed to of one kind (and gas), or null.</summary>
    public Exposure? Of(Agent agent, HazardKind kind, ushort gas = MaterialTable.Air)
    {
        if (_running.TryGetValue(agent.Id, out var list))
            foreach (var r in list)
                if (r.Kind == kind && r.Gas == gas) return new Exposure(r.Kind, r.Strength, r.Source, r.Gas, r.Steps);
        return null;
    }

    /// <summary>How strong something would be for a body standing in a cell, whatever anybody's limits are; 0 for blows, which do not last.</summary>
    public int StrengthAt(Int3 cell, HazardKind kind, ushort gas = MaterialTable.Air) => kind switch
    {
        HazardKind.Fire => FlamesAt(cell, cell + Int3.Up, out _),
        HazardKind.Heat => WholeC(TemperatureAt(cell, cell + Int3.Up, hottest: true, out _)),
        HazardKind.Cold => WholeC(TemperatureAt(cell, cell + Int3.Up, hottest: false, out _)),
        HazardKind.Gas => GasAt(cell, cell + Int3.Up, gas, breathed: false, out _),
        _ => 0,
    };

    private static int WholeC(int units) => (int)Math.Floor(units / (double)World.TemperatureScale);

    private int FlamesAt(Int3 feet, Int3 head, out Int3 source)
    {
        source = feet;
        var other = feet;
        int low = At(feet, ref source), high = At(head, ref other);
        if (high <= low) return low;
        source = other;
        return high;

        int At(Int3 cell, ref Int3 from)
        {
            int flames = _sim.Fire.FlamesAt(cell, ref from);
            if (!_sim.GasFire.IsBurning(cell)) return flames;
            if (flames == 0) from = cell;
            return flames + 1;
        }
    }

    private int TemperatureAt(Int3 feet, Int3 head, bool hottest, out Int3 source)
    {
        int low = _world.GetTemperatureUnits(feet), high = _world.GetTemperatureUnits(head);
        bool atHead = hottest ? high > low : high < low;
        source = atHead ? head : feet;
        return atHead ? high : low;
    }

    private int GasAt(Int3 feet, Int3 head, ushort gas, bool breathed, out Int3 source)
    {
        source = head;
        int high = _world.GetGas(source, gas);
        if (breathed) return high;
        int low = _world.GetGas(feet, gas);
        if (low <= high) return high;
        source = feet;
        return low;
    }

    // ---- the step ----

    /// <summary>Once per step of the world: looks at everybody first and then tells.</summary>
    internal void Step()
    {
        var agents = _sim.Agents;
        for (int i = 0; i < agents.Count; i++)
        {
            var agent = agents[i];
            List<Running>? list = null;
            if (_running.Count > 0) _running.TryGetValue(agent.Id, out list);
            if (!agent.Present)
            {
                if (list == null) continue;
                foreach (var r in list) Announce(agent.Id, r, HazardPhase.Ended);
                _running.Remove(agent.Id);
                continue;
            }
            HazardLimits? limits = null;
            if (KindOf(agent) is { } kind && !_defs.TryGetValue(kind, out limits)) continue; // not defined yet: left as it is
            if (limits != null) Measure(agent, limits, ref list);
            if (list != null) Proceed(agent.Id, list, limits);
        }
        if (_running.Count > 0 || _kinds.Count > 0) ForgetGone();
        Tell();
    }

    private void Measure(Agent agent, HazardLimits limits, ref List<Running>? list)
    {
        var cell = agent.Cell;
        var head = _sim.HeadOf(agent);
        if (limits.Flames is { } flames && (_sim.Fire.BurningCount > 0 || _sim.GasFire.BurningCount > 0))
        {
            int now = FlamesAt(cell, head, out var source);
            if (now >= Math.Max(flames, 1)) Reached(agent.Id, ref list, HazardKind.Fire, MaterialTable.Air, now, source);
        }
        if (limits.HotC is { } hot)
        {
            int now = WholeC(TemperatureAt(cell, head, hottest: true, out var source));
            if (now >= hot) Reached(agent.Id, ref list, HazardKind.Heat, MaterialTable.Air, now, source);
        }
        if (limits.ColdC is { } cold)
        {
            int now = WholeC(TemperatureAt(cell, head, hottest: false, out var source));
            if (now <= cold) Reached(agent.Id, ref list, HazardKind.Cold, MaterialTable.Air, now, source);
        }
        if (!_world.AnyGas) return;
        for (int i = 0; i < limits.Gases.Count; i++)
        {
            var limit = limits.Gases[i];
            if (!_world.Materials.TryId(limit.Gas, out ushort gas) || _world.Materials[gas].Kind != MaterialKind.Gas) continue;
            int now = GasAt(cell, head, gas, limit.Breathed, out var source);
            if (now >= Math.Max(limit.From, 1)) Reached(agent.Id, ref list, HazardKind.Gas, gas, now, source);
        }
    }

    private void Reached(int id, ref List<Running>? list, HazardKind kind, ushort gas, int strength, Int3 source)
    {
        if (list == null) _running[id] = list = new List<Running>(2);
        int at = 0;
        while (at < list.Count && (list[at].Kind, list[at].Gas).CompareTo((kind, gas)) < 0) at++;
        if (at == list.Count || list[at].Kind != kind || list[at].Gas != gas)
            list.Insert(at, new Running { Kind = kind, Gas = gas, Steps = -1 });
        var r = list[at];
        r.Strength = strength;
        r.Source = source;
        r.Fresh = true;
    }

    private void Proceed(int id, List<Running> list, HazardLimits? limits)
    {
        int linger = limits?.Linger ?? 1, every = limits?.Every ?? 0;
        for (int i = 0; i < list.Count; i++)
        {
            var r = list[i];
            r.Below = r.Fresh ? 0 : r.Below + 1;
            r.Fresh = false;
            if (r.Below >= linger)
            {
                Announce(id, r, HazardPhase.Ended);
                list.RemoveAt(i--);
                continue;
            }
            if (r.Steps < int.MaxValue) r.Steps++;
            if (r.Steps == 0) Announce(id, r, HazardPhase.Began);
            else if (r.Below == 0 && every > 0 && r.Steps % every == 0) Announce(id, r, HazardPhase.GoesOn);
        }
        if (list.Count == 0) _running.Remove(id);
    }

    private void ForgetGone()
    {
        foreach (int id in _running.Keys)
            if (_sim.AgentById(id) == null) _gone.Add(id);
        foreach (int id in _gone) _running.Remove(id);
        _gone.Clear();
        foreach (int id in _kinds.Keys)
            if (_sim.AgentById(id) == null) _gone.Add(id);
        foreach (int id in _gone) _kinds.Remove(id);
        _gone.Clear();
    }

    // ---- blows ----

    /// <summary>An explosion has spread and does its damage next. Only takes note.</summary>
    internal void Blast(StructureSim structure, Int3 centre)
    {
        foreach (var agent in _sim.Agents)
        {
            if (!agent.Present || LimitsOf(agent)?.Blast is not { } least) continue;
            int strength = Math.Max(structure.BlastAt(agent.Cell), structure.BlastAt(_sim.HeadOf(agent)));
            if (strength >= Math.Max(least, 1)) _due.Enqueue(new Due { Id = agent.Id, Kind = HazardKind.Blast, Phase = HazardPhase.Struck, Strength = strength, Source = centre });
        }
        if (!_world.EntityDefs.AnyFeelsBlast) return;
        foreach (var e in _world.Entities.All)
        {
            if (e.Def.FeelsBlast is not { } least || e.Placement is not (EntityPlacement.Cells or EntityPlacement.Face)) continue;
            int strength = 0;
            if (e.Placement == EntityPlacement.Cells)
                foreach (var c in _world.Entities.CellsOf(e)) strength = Math.Max(strength, structure.BlastAt(c));
            else
                foreach (var f in _world.Entities.FacesOf(e))
                {
                    if (e.Side != FaceSide.Negative) strength = Math.Max(strength, structure.BlastAt(f.Cell));
                    if (e.Side != FaceSide.Positive) strength = Math.Max(strength, structure.BlastAt(f.Opposite));
                }
            if (strength >= Math.Max(least, 1)) _due.Enqueue(new Due { Id = e.Id, IsEntity = true, Kind = HazardKind.Blast, Phase = HazardPhase.Struck, Strength = strength, Source = centre });
        }
    }

    /// <summary>
    /// A piece has broken and what is left of it falls out of a cell. It hits whoever is the first
    /// below, with the head lower than that cell and nothing in between: no floor, no block, no
    /// entity that blocks movement (a table to hide under). Only takes note.
    /// </summary>
    internal void CameDown(Int3 from, int size)
    {
        int head = int.MinValue;
        foreach (var agent in _sim.Agents)
            if (agent.InTheWay && agent.Cell.X == from.X && agent.Cell.Z == from.Z && _sim.HeadOf(agent).Y is var top && top < from.Y) head = Math.Max(head, top);
        if (head == int.MinValue) return;
        for (int y = from.Y; y > head; y--)
        {
            var below = new Int3(from.X, y - 1, from.Z);
            if (_world.HasFloorIn(new Int3(from.X, y, from.Z)) || _world.IsFullSolid(below)) return;
            // The body of a mover on its way, such as the roof of a cabin. (Not every cell it claims: those of its deck are open above.)
            if (_world.Claims is { } claims && (claims.Opaque(below) || claims.Floor(new Int3(from.X, y, from.Z)))) return;
            foreach (var e in _world.Entities.At(below))
                if (e.Def.BlocksMovement && !e.Def.FaceMounted && e.Blocking) return;
        }
        foreach (var agent in _sim.Agents)
        {
            if (!agent.InTheWay || agent.Cell.X != from.X || agent.Cell.Z != from.Z || _sim.HeadOf(agent).Y != head) continue;
            if (LimitsOf(agent)?.Debris is not { } least || size < Math.Max(least, 1)) continue;
            if (Waiting(agent.Id) is { } before) before.Strength = (int)Math.Min((long)before.Strength + size, int.MaxValue);
            else _due.Enqueue(new Due { Id = agent.Id, Kind = HazardKind.Debris, Phase = HazardPhase.Struck, Strength = size, Source = from });
        }
    }

    /// <summary>Something that flies or rolls has hit an agent, or a trap has. Only takes note.</summary>
    internal void Struck(Agent agent, int strength, Int3 from, Entity? thing, Agent? by, string? cause)
    {
        if (!agent.Present || LimitsOf(agent)?.Impact is not { } least || strength < Math.Max(least, 1)) return;
        _due.Enqueue(new Due
        {
            Id = agent.Id, Kind = HazardKind.Impact, Phase = HazardPhase.Struck, Strength = strength, Source = from,
            Thing = thing?.Id ?? 0, Type = thing?.Def.Name ?? "", By = by?.Id ?? -1, Cause = cause ?? "",
        });
    }

    /// <summary>Debris on an agent that is still to be told of and is not part of what is being told now.</summary>
    private Due? Waiting(int id)
    {
        int n = 0;
        foreach (var due in _due)
            if (n++ >= _batch && due.Kind == HazardKind.Debris && due.Id == id) return due;
        return null;
    }

    // ---- telling ----

    private void Announce(int id, Running r, HazardPhase phase) =>
        _due.Enqueue(new Due { Id = id, Kind = r.Kind, Phase = phase, Strength = r.Strength, Source = r.Source, Gas = r.Gas, Steps = r.Steps });

    /// <summary>Tells what waits. What handlers cause meanwhile waits for the next time.</summary>
    internal void Tell()
    {
        if (_telling || _due.Count == 0) return;
        _batch = _due.Count;
        TellRest();
    }

    internal bool HasNews => _due.Count > 0;

    /// <summary>Was a save made in the middle of telling? Then the rest comes before anything else.</summary>
    internal bool HasRest => _batch > 0 && !_telling;

    internal void TellRest()
    {
        int generation = _generation;
        List<Exception>? errors = null;
        _telling = true;
        using var telling = _world.Telling();
        try
        {
            while (_batch > 0)
            {
                _batch--;
                var due = _due.Dequeue();
                if (due.IsEntity)
                {
                    if (_world.Entities.Get(due.Id) is not { Removing: false } entity) continue;
                    var news = new EntityBlast(entity, due.Strength, due.Source);
                    foreach (var handler in Delegate.EnumerateInvocationList(EntityBlasted))
                    {
                        try { handler(news); }
                        catch (Exception e) { World.Note(e, ref errors); }
                        if (generation != _generation) return;
                    }
                }
                else
                {
                    if (_sim.AgentById(due.Id) is not { } agent || (agent.TakenOut && due.Phase != HazardPhase.Ended)) continue;
                    var news = new HazardEvent(agent, due.Kind, due.Phase, due.Strength, due.Source, due.Gas, due.Steps);
                    if (due.Kind == HazardKind.Impact)
                        news = news with { Thing = _world.Entities.Get(due.Thing), ThingType = due.Type.Length > 0 ? due.Type : null, By = _sim.AgentById(due.By), Cause = due.Cause.Length > 0 ? due.Cause : null };
                    foreach (var handler in Delegate.EnumerateInvocationList(Exposed))
                    {
                        try { handler(news); }
                        catch (Exception e) { World.Note(e, ref errors); }
                        if (generation != _generation) return;
                    }
                }
            }
        }
        finally
        {
            _telling = false;
            World.Throw(errors);
        }
    }

    private void Reset()
    {
        _generation++;
        _kinds.Clear();
        _running.Clear();
        _due.Clear();
        _batch = 0;
    }
}
