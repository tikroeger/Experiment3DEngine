using Sim.Scenarios;

namespace Sim;

/// <summary>A trap as it stands: what it is (<see cref="Def"/>) and how it is with it now. For views, also after a load.</summary>
public sealed class Trap
{
    internal enum RunKind : byte { None, Do, Back }
    internal enum ModeKind : byte { Armed, Disarmed, Jammed }

    private readonly TrapSim _owner;

    internal Trap(TrapSim owner, TrapDef def)
    {
        _owner = owner;
        Def = def;
        Mode = def.Armed ? ModeKind.Armed : ModeKind.Disarmed;
    }

    public TrapDef Def { get; internal set; }
    public string Name => Def.Name;

    public TrapState State =>
        Mode == ModeKind.Disarmed ? TrapState.Disarmed
        : Mode == ModeKind.Jammed ? TrapState.Jammed
        : Run != RunKind.None ? TrapState.Acting
        : IsSpent ? TrapState.Spent
        : Rest > 0 ? TrapState.Resting
        : TrapState.Ready;

    /// <summary>Ticks until it does the next thing, is ready again, or its rhythm sets it off; 0 if it waits for no time.</summary>
    public int TicksLeft => Run != RunKind.None ? Wait : Rest > 0 ? Rest : Next;
    /// <summary>How often it has gone off since it was armed.</summary>
    public int Fired { get; internal set; }
    /// <summary>Who set it off the last time, if anybody.</summary>
    public Agent? LastBy => _owner.AgentById(By);
    /// <summary>Do the signs it waits for hold?</summary>
    public bool SignsHold => Holds;
    /// <summary>Somebody has marked it: everybody knows of it.</summary>
    public bool Marked { get; internal set; }
    /// <summary>Does it do anybody harm as it is: neither spent nor made harmless?</summary>
    public bool Dangerous => Mode == ModeKind.Armed && !(IsSpent && Run == RunKind.None);

    internal ModeKind Mode;
    internal RunKind Run;
    internal int Step, Wait, Rest, Next, By = -1;
    /// <summary>Fresh: its signs have not been looked at yet. Owes: it went off by its signs and has yet to do what it does when they cease.</summary>
    internal bool Holds, Fresh = true, BySigns, Owes;
    internal readonly SortedSet<int> KnownBy = new(), KnownTo = new();
    /// <summary>Where it is, as long as nothing has moved (see TrapSim.Dangers).</summary>
    internal Int3[] Cells = Array.Empty<Int3>();

    internal bool IsSpent => Def.Uses > 0 && Fired >= Def.Uses;
    internal IReadOnlyList<TrapEffect> Doing => Run == RunKind.Back ? Def.Back : Def.Do;

    public override string ToString() => $"trap {Name} ({State})";
}

/// <summary>
/// Traps and machines that work like them: something sets them off, something happens, once or again.
///
/// What they feel with are entities: a type with <see cref="SenseRules"/> has its state "on" set by who and what is
/// on it, a lever by hand, a chest is opened, a lamp goes out. A <see cref="TrapDef"/> names those signs and says what follows. The same
/// signs are events of a scenario (section 22 of DESIGN.md), which can set off, arm and
/// disarm traps and hears of them; what a trap cannot say, a rule can.
///
/// Hidden traps are known to those who have found them (<see cref="Knows"/>). Who knows a trap walks round it: see
/// <see cref="TrapDef.Avoid"/>.
///
/// It runs as the system "traps" in <see cref="StepPhase.AfterAgents"/> at order 45, behind what flies and rolls. What it does is
/// done at the end of its step, when everything in the world is in place, and told by <see cref="Happened"/> in the same order.
/// In turn-based mode its time runs only while somebody acts. Saved with its definitions; without traps and plates there is nothing of it.
/// </summary>
public sealed partial class TrapSim
{
    public const string SystemName = "traps";
    public const int SystemOrder = 45;
    /// <summary>The state of a single entity that replaces the weight or the light from which its type is on.</summary>
    public const string SensesKey = "senses";
    /// <summary>What a person weighs without what they carry, in kg.</summary>
    public const double PersonWeight = 75;

    private readonly Simulation _sim;
    private readonly World _world;
    private readonly SortedDictionary<string, Trap> _traps = new(StringComparer.Ordinal);
    /// <summary>The same, for every tick.</summary>
    private readonly List<Trap> _list = new();
    private readonly Queue<Due> _due = new();
    private int _batch;
    private bool _telling, _stepping;

    internal TrapSim(Simulation sim)
    {
        _sim = sim;
        _world = sim.World;
        _world.Reloaded += Reset;
        _world.Entities.Now += Noticed;
    }

    internal void Attach() => _world.AttachOptionalState(StateKey, StateVersion, SaveState, (r, _) => PrepareState(r));

    internal Agent? AgentById(int id) => _sim.AgentById(id);

    /// <summary>Something has happened to a trap: it was set off, disarmed, found.</summary>
    public event Action<TrapNews>? Happened;

    /// <summary>What a person weighs on a plate, in kg. Null, the default: <see cref="PersonWeight"/> and what they carry. Not saved.</summary>
    public Func<Agent, double>? BodyWeight { get; set; }

    /// <summary>
    /// Does an agent step over a wire or round a plate? Asked in every tick they are there, so the
    /// answer must be the same each time. Null, the default: nobody does. Not saved.
    /// </summary>
    public Func<Agent, Entity, bool>? StepsOver { get; set; }

    /// <summary>What comes of it when somebody tries to disarm a trap (the verb "disarm"): the game's own check. Null, the default: it always works. Not saved.</summary>
    public Func<Agent, Trap, DisarmResult>? Disarming { get; set; }

    /// <summary>All traps, by name.</summary>
    public IReadOnlyCollection<Trap> All => _traps.Values;
    public int Count => _traps.Count;
    public Trap? Find(string name) => _traps.GetValueOrDefault(name);

    // ---- setting up ----

    /// <summary>
    /// Adds a trap. Throws <see cref="ArgumentException"/> if there is one of that name, if it speaks of an entity type or material that does not exist,
    /// or if it would slide a part of a mover, such as the wall of a cabin that stands there.
    /// Its signs are looked at in the next step for the first time; what holds then has been so all along and does not set it off.
    /// </summary>
    public Trap Add(TrapDef def)
    {
        ArgumentNullException.ThrowIfNull(def);
        if (_traps.ContainsKey(def.Name)) throw new ArgumentException($"There is a trap named '{def.Name}' already");
        return Put(def);
    }

    /// <summary>Adds a trap, or gives the one of that name another definition: what is known of it and whether it is armed stays, what it was just doing ends.</summary>
    public Trap Put(TrapDef def)
    {
        ArgumentNullException.ThrowIfNull(def);
        string text = TrapText.Write(def);
        TrapDef whole;
        try { whole = TrapText.ReadTrap(text, new TrapPlaces(_world)) with { Line = def.Line }; }
        catch (FormatException e) { throw new ArgumentException($"trap '{def.Name}': {e.Message}", e); }
        if (TrapText.Clash(whole, _list.Where(t => t.Name != def.Name).Select(t => t.Def)) is { } clash) throw new ArgumentException(clash);
        bool known = _traps.TryGetValue(def.Name, out var trap);
        if (!(known && TrapText.Write(trap!.Def) == text) && TakesFromMover(_sim, whole) is { } taken) throw new ArgumentException($"trap '{def.Name}': {taken}");
        if (known)
        {
            if (TrapText.Write(trap!.Def) == text) return trap;
            trap.Def = whole;
            Still(trap);
            trap.Fresh = true;
        }
        else Enlist(trap = new Trap(this, whole));
        foreach (int team in whole.Known) trap.KnownTo.Add(team);
        _watchStale = _dangerStale = true;
        _dirty.TryAdd(def.Name, -1);
        return trap;
    }

    private void Enlist(Trap trap)
    {
        _traps[trap.Name] = trap;
        int at = _list.FindIndex(t => string.CompareOrdinal(t.Name, trap.Name) > 0);
        _list.Insert(at < 0 ? _list.Count : at, trap);
    }

    // ---- by hand ----

    /// <summary>Sets a trap off whatever its signs say. False if it cannot go off now (<see cref="Trap.State"/>).</summary>
    public bool SetOff(Trap trap, Agent? by = null) => Go(trap, by?.Id ?? -1, bySigns: false);

    /// <summary>Makes it ready to go off, as it was at the start: also if it was spent, disarmed or jammed.</summary>
    public void Arm(Trap trap, Agent? by = null)
    {
        Still(trap);
        trap.Mode = Trap.ModeKind.Armed;
        trap.Fired = 0;
        if (trap.Holds) trap.Next = trap.Def.Phase;
        Tell(TrapNewsKind.Armed, trap, by?.Id ?? -1);
        Rethink(trap);
    }

    /// <summary>It does nothing any more until it is armed again; what it is doing ends at once.</summary>
    public void Disarm(Trap trap, Agent? by = null) => Stop(trap, Trap.ModeKind.Disarmed, TrapNewsKind.Disarmed, by);

    /// <summary>Something has been stuck into it: it can be set off and that is heard (<see cref="TrapNewsKind.Stuck"/>), but nothing comes of it.</summary>
    public void Jam(Trap trap, Agent? by = null) => Stop(trap, Trap.ModeKind.Jammed, TrapNewsKind.Jammed, by);

    private void Stop(Trap trap, Trap.ModeKind mode, TrapNewsKind news, Agent? by)
    {
        if (trap.Mode == mode) return;
        Still(trap);
        trap.Mode = mode;
        Tell(news, trap, by?.Id ?? -1);
    }

    private void Still(Trap trap)
    {
        trap.Run = Trap.RunKind.None;
        trap.Step = trap.Wait = trap.Rest = trap.Next = 0;
        trap.Owes = trap.BySigns = false;
        _lasting.RemoveAll(l => l.Trap == trap.Name);
    }

    // ---- the verb "disarm" ----

    /// <summary>The traps that can be disarmed at a thing: those it sets off, and those that name it (<see cref="TrapDef.At"/>).</summary>
    public IReadOnlyList<Trap> TrapsAt(Entity thing)
    {
        string handle = Scenario.HandleOf(thing);
        var list = new List<Trap>();
        foreach (var trap in _traps.Values)
            if (trap.Def.At.Contains(handle) || trap.Def.When.Any(s => s.Handle == handle)) list.Add(trap);
        return list;
    }

    internal Reason WhyNotDisarm(Agent agent, Entity thing)
    {
        var why = Reason.Refused; // nobody can disarm what they know nothing of
        foreach (var trap in TrapsAt(thing))
        {
            if (!Knows(agent, trap)) continue;
            if (trap.Mode != Trap.ModeKind.Disarmed) return Reason.None;
            why = Reason.AlreadyDone;
        }
        return why;
    }

    internal void DisarmAt(Agent agent, Entity thing)
    {
        int loads = _world.LoadCount;
        foreach (var trap in TrapsAt(thing))
        {
            if (!Knows(agent, trap) || trap.Mode == Trap.ModeKind.Disarmed) continue;
            var result = Disarming?.Invoke(agent, trap) ?? DisarmResult.Disarmed;
            if (_world.LoadCount != loads) return;
            if (result == DisarmResult.Disarmed) Disarm(trap, agent);
            else
            {
                Tell(TrapNewsKind.NotDisarmed, trap, agent.Id);
                if (result == DisarmResult.SetOff) SetOff(trap, agent);
            }
        }
    }

    // ---- the step ----

    private void Reset()
    {
        _traps.Clear();
        _list.Clear();
        _due.Clear();
        _batch = 0;
        _dirty.Clear();
        _crossed.Clear();
        _lasting.Clear();
        _pressed.Clear();
        _rethink.Clear();
        _sensors.Clear();
        _bySpot.Clear();
        _named.Clear();
        _handles.Clear();
        _sensorsStale = _watchStale = _dangerStale = true;
    }

    internal void Step(StepInfo info)
    {
        int loads = _world.LoadCount;
        for (int t = 0; t < info.Elapsed; t++)
        {
            _world.BeginChange();
            _stepping = true;
            try
            {
                Sense(beat: (_sim.Time + t) % Simulation.MaterialInterval == 0);
                foreach (var trap in _list) Pass(trap);
                LookAtSigns();
                foreach (var trap in _list) Begin(trap);
                Last();
            }
            finally
            {
                _stepping = false;
                _world.EndChange();
            }
            if (_world.LoadCount != loads) return; // a handler has loaded a file: what that has to do comes in its own next step
        }
        if (_telling || _due.Count == 0) return;
        _batch = _due.Count;
        TellRest();
    }

    /// <summary>A tick passes for a trap.</summary>
    private void Pass(Trap trap)
    {
        if (trap.Next > 0) trap.Next--;
        if (trap.Run != Trap.RunKind.None)
        {
            if (trap.Wait > 0) trap.Wait--;
            Proceed(trap);
        }
        else if (trap.Rest > 0 && --trap.Rest == 0 && !trap.IsSpent) Tell(TrapNewsKind.Ready, trap, -1);
    }

    private void LookAtSigns()
    {
        if (_dirty.Count == 0) return;
        var looked = _dirty.ToArray();
        _dirty.Clear();
        foreach (var (name, by) in looked)
        {
            if (!_traps.TryGetValue(name, out var trap)) continue;
            bool holds = SignsHold(trap.Def), before = trap.Holds;
            trap.Holds = holds;
            if (trap.Fresh)
            {
                trap.Fresh = false;
                trap.Next = trap.Def.Phase;
            }
            else if (holds && !before)
            {
                if (trap.Def.Every > 0) (trap.Next, trap.By) = (trap.Def.Phase, by);
                else Go(trap, by, bySigns: true);
            }
        }
    }

    /// <summary>Rhythms, and what follows when signs have ceased.</summary>
    private void Begin(Trap trap)
    {
        if (trap.Mode != Trap.ModeKind.Armed || trap.Run != Trap.RunKind.None) return;
        if (trap.Owes && !trap.Holds)
        {
            trap.Owes = false;
            trap.Run = Trap.RunKind.Back;
            trap.Step = trap.Wait = 0;
            Tell(TrapNewsKind.Back, trap, -1);
            Proceed(trap);
        }
        else if (trap is { Def.Every: > 0, Holds: true, Fresh: false, Next: 0 } && Go(trap, trap.By, bySigns: trap.Def.When.Count > 0)) trap.Next = trap.Def.Every;
    }

    private bool Go(Trap trap, int by, bool bySigns)
    {
        if (trap.Mode == Trap.ModeKind.Jammed)
        {
            Tell(TrapNewsKind.Stuck, trap, by);
            return false;
        }
        if (trap.Mode != Trap.ModeKind.Armed || trap.Run != Trap.RunKind.None || trap.Rest > 0 || trap.IsSpent) return false;
        if (trap.Fired < int.MaxValue) trap.Fired++;
        trap.By = by;
        trap.Run = Trap.RunKind.Do;
        trap.Step = 0;
        trap.Wait = trap.Def.Delay;
        trap.BySigns = bySigns;
        Tell(TrapNewsKind.SetOff, trap, by);
        if (by >= 0) Learn(trap, by);
        if (bySigns || trap.Def.Every > 0 && _stepping) Proceed(trap); // by hand it begins with the next step, and so goes off once a tick at most
        return true;
    }

    /// <summary>Does what is due, up to the next wait or the end.</summary>
    private void Proceed(Trap trap)
    {
        while (trap.Run != Trap.RunKind.None && trap.Wait == 0)
        {
            var doing = trap.Doing;
            if (trap.Step >= doing.Count)
            {
                if (trap.Run == Trap.RunKind.Do) trap.Owes |= trap.BySigns && trap.Def.Back.Count > 0;
                trap.Run = Trap.RunKind.None;
                trap.Rest = trap.Def.Reset;
                return;
            }
            var effect = doing[trap.Step];
            if (effect.Kind == TrapEffectKind.Wait) trap.Wait = effect.Ticks;
            else
            {
                int parts = PartsOf(effect);
                for (int part = 0; part < parts; part++)
                    _due.Enqueue(new Due { What = DueKind.Effect, Trap = trap.Name, Agent = trap.By, Back = trap.Run == Trap.RunKind.Back, Index = trap.Step, Part = part });
            }
            trap.Step++;
        }
    }

    // ---- telling ----

    private enum DueKind : byte { News, Effect }

    private struct Due
    {
        public DueKind What;
        public TrapNewsKind Kind;
        public string Trap;
        public int Agent, Index;
        /// <summary>For an effect on several cells: which of them, see <see cref="PartsOf"/>.</summary>
        public int Part;
        public bool Back;
    }

    private void Tell(TrapNewsKind kind, Trap trap, int agent) => _due.Enqueue(new Due { What = DueKind.News, Kind = kind, Trap = trap.Name, Agent = agent });

    /// <summary>Was a save made in the middle of telling? Then the rest comes before anything else.</summary>
    internal bool HasRest => _batch > 0 && !_telling;

    internal void TellRest()
    {
        int loads = _world.LoadCount;
        List<Exception>? errors = null;
        _telling = true;
        try
        {
            while (_batch > 0)
            {
                _batch--;
                var due = _due.Dequeue();
                if (!_traps.TryGetValue(due.Trap, out var trap)) continue;
                if (due.What == DueKind.Effect)
                {
                    var doing = due.Back ? trap.Def.Back : trap.Def.Do;
                    // (A handler may have disarmed it since, or given it another definition.)
                    if (trap.Mode != Trap.ModeKind.Armed || due.Index >= doing.Count || due.Part >= PartsOf(doing[due.Index])) continue;
                    try { Do(trap, doing[due.Index], due); }
                    catch (Exception e) { World.Note(e, ref errors); }
                    if (_world.LoadCount != loads) return;
                    continue;
                }
                var news = new TrapNews(due.Kind, trap, _sim.AgentById(due.Agent));
                foreach (var handler in Delegate.EnumerateInvocationList(Happened))
                {
                    try { using (_world.As(null)) handler(news); }
                    catch (Exception e) { World.Note(e, ref errors); }
                    if (_world.LoadCount != loads) return;
                }
            }
        }
        finally
        {
            _telling = false;
            World.Throw(errors);
        }
    }
}
