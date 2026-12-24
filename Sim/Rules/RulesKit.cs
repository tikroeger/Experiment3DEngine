namespace Sim.Rules;

/// <summary>
/// The rules toolkit: the numbers, conditions and chance that every game would otherwise
/// write for itself. <see cref="Stats"/> are named numbers on owners with modifiers,
/// <see cref="Effects"/> are timed conditions that carry modifiers, <see cref="Chance"/> holds
/// independent random streams and decks or bags, and <see cref="Check(RuleOwner, string)"/>
/// tests a skill against a difficulty. Whole numbers only (see <see cref="Fixed"/>),
/// deterministic, and saved exactly in a state block of the world.
///
/// A game makes one with its <see cref="Simulation"/>; the kit then adds itself as a system
/// (<see cref="StepPhase.AfterAgents"/>, order 50 by default, so that it has run before
/// scenario logic at 100) and counts exactly the simulated time that passes (<see cref="StepInfo.Elapsed"/>). A game
/// with a clock of its own makes one with just the world and calls <see cref="Advance"/>.
///
/// Within a tick, effects go first (pulses, then expiries, in the order the effects were
/// applied), then the rates of pools (in the order the stats were defined).
///
/// Events are delivered when the operation that caused them is complete (for the clock: when
/// the tick is complete), in the order they happened, so a handler always finds the kit in a
/// consistent state, may save it, and may call anything. The numbers an event carries are
/// those of the moment it happened.
///
/// Every load of the world first empties the kit. A file with a block for the kit then fills
/// it: stats, streams and decks a game holds stay valid where the save has one for the same
/// owner and name; effect instances and pieces are new objects (find them again by name or
/// id). After loading a file without such a block the kit is as newly made, and the game
/// defines its stats, effects and decks again as for a new game. Event subscriptions are on
/// the kit and its decks and are untouched.
/// </summary>
public sealed class RulesKit
{
    public const int TicksPerSecond = 60;
    public const string DefaultKey = "rules";
    public const int DefaultOrder = 50;
    /// <summary>
    /// How many times in a row handlers may cause further events from one change before the kit
    /// gives up with an <see cref="InvalidOperationException"/>. The kit's state stays consistent;
    /// the events not yet delivered are dropped.
    /// </summary>
    public const int MaxCascade = 64;

    private readonly Simulation? _sim;
    private readonly ulong _firstSeed;
    private long _nextId = 1;
    private bool _manualTurns;
    private int _turnTicks = 2 * TicksPerSecond;

    // Events are never raised in the middle of a change. Every operation first puts all of its
    // state in place and only notes what happened; when the outermost operation is done the
    // notes are delivered, oldest first. So a handler always sees a consistent kit (it may save
    // it), may call anything, and what it causes is delivered after what was already noted.
    private readonly Queue<Pending> _pending = new();
    private int _depth;
    private bool _delivering;

    internal enum Ev : byte { Changed, ValueChanged, Depleted, Restored, Filled, Threshold, Applied, Expired, Ticked }
    internal readonly record struct Pending(Ev Kind, Stat? Stat, EffectInstance? Effect, long A, long B, byte Flag);

    internal readonly struct Operation(RulesKit kit) : IDisposable
    {
        public void Dispose() => kit.End();
    }

    /// <summary>Every public change is wrapped in one: <c>using var _ = kit.Begin();</c></summary>
    internal Operation Begin()
    {
        _depth++;
        return new Operation(this);
    }

    internal void Post(in Pending e) => _pending.Enqueue(e);

    private void End()
    {
        if (--_depth > 0 || _delivering) return;
        _delivering = true;
        try
        {
            // If a handler throws, what was not yet delivered stays noted for the next operation.
            // Events caused by handlers form the next wave. Handlers that keep setting each other
            // off (remove on depletion, apply again on removal) would go on for ever: stop them.
            int wave = 0, left = _pending.Count;
            while (_pending.TryDequeue(out var e))
            {
                if (left-- == 0)
                {
                    left = _pending.Count; // this event and all behind it were caused by the last wave
                    if (++wave > MaxCascade)
                    {
                        _pending.Clear();
                        throw new InvalidOperationException($"Event handlers of the rules kit keep setting each other off (more than {MaxCascade} waves from one change)");
                    }
                }
                if (e.Kind >= Ev.Applied) Effects.Raise(e);
                else Stats.Raise(e);
            }
        }
        finally
        {
            _delivering = false;
        }
    }

    /// <summary>A kit that the game steps itself with <see cref="Advance"/>, saved with <paramref name="world"/> under <paramref name="key"/>.</summary>
    public RulesKit(World world, ulong seed = 0, string key = DefaultKey)
    {
        Seed = _firstSeed = seed;
        Stats = new Stats(this);
        Effects = new Effects(this);
        Chance = new Chance(this);
        world.AttachState(key, 1, Save, Prepare);
        // Every load starts from an empty kit; a file that has a block for the kit then fills it.
        world.Reloaded += Reset;
    }

    /// <summary>Back to how the kit was made: no stats, effects, definitions, streams or decks, the clock at 0.</summary>
    private void Reset()
    {
        Ticks = 0; Seed = _firstSeed; _turnTicks = 2 * TicksPerSecond; _manualTurns = false; _nextId = 1;
        _pending.Clear();
        Stats.Reset();
        Effects.Reset();
        Chance.Reset();
        Loads++;
    }

    /// <summary>
    /// A kit that runs with a simulation: one tick of the rules clock per tick in which time
    /// advances, turns counted from the simulation's turn events. Make it when the simulation
    /// is made, before the first step; like every system it is not saved as such, only its state is.
    /// </summary>
    public RulesKit(Simulation sim, ulong seed = 0, string key = DefaultKey, int order = DefaultOrder) : this(sim.World, seed, key)
    {
        _sim = sim;
        // Elapsed is 1 on an ordinary tick, 0 while a player thinks, and a whole world step while
        // the world settles between rounds: the rules clock is the simulation's own time.
        sim.AddSystem(key, StepPhase.AfterAgents, order, info => Advance(info.Elapsed));
        sim.TurnEnded += agent => Effects.EndTurn(RuleOwner.Agent(agent.Id));
        sim.RoundStarted += round =>
        {
            if (round > 1) Effects.EndRound(); // round 1 starts with nothing ended
        };
    }

    public Stats Stats { get; }
    public Effects Effects { get; }
    public Chance Chance { get; }

    /// <summary>What every random stream of this kit starts from, together with its name. Saved.</summary>
    public ulong Seed { get; private set; }
    /// <summary>The rules clock: ticks counted so far.</summary>
    public long Ticks { get; private set; }
    /// <summary>How often a file has been loaded into this kit's world; a game holding effect instances or pieces looks them up again when it changes.</summary>
    public int Loads { get; private set; }

    /// <summary>In real time, how many ticks stand for one turn of a duration given in turns. 120 (2 s) by default. Saved.</summary>
    public int TurnTicks
    {
        get => _turnTicks;
        set => _turnTicks = value >= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    /// <summary>
    /// Whether turns are being played, so that durations in turns wait for
    /// <see cref="Effects.EndTurn"/> and <see cref="Effects.EndRound"/> instead of the clock.
    /// With a simulation this follows its mode; without, the game sets it (and it is saved).
    /// </summary>
    public bool TurnBased
    {
        get => _sim != null ? _sim.Mode == TimeMode.TurnBased : _manualTurns;
        set
        {
            if (_sim != null) throw new InvalidOperationException("This kit follows its simulation's mode");
            _manualTurns = value;
        }
    }

    /// <summary>Moves the rules clock on: effects count down and pulse, pools gain and lose. A kit on a simulation does this by itself.</summary>
    public void Advance(int ticks = 1)
    {
        for (int i = 0; i < ticks; i++)
        {
            using var _ = Begin(); // events of a tick are delivered when the whole tick is done
            Ticks++;
            Effects.Tick(TurnBased, _turnTicks);
            Stats.Tick();
        }
    }

    /// <summary>Starts a check of one of an owner's stats, with the stat's own breakdown.</summary>
    public Check Check(RuleOwner owner, string stat)
    {
        var s = Stats.Get(owner, stat);
        return new Check(stat, s.Value, Stats.Explain(s));
    }

    /// <summary>Starts a check of a plain number.</summary>
    public Check Check(string skill, long value) =>
        new(skill, value, new[] { new StatLine("base", ModOp.Set, value, true, value) });

    internal long NextId() => _nextId++;

    // ---- saving ----

    private void Save(BinaryWriter w)
    {
        w.Write(Ticks); w.Write(Seed); w.Write(_turnTicks); w.Write(_manualTurns); w.Write(_nextId);
        Stats.Save(w);
        Effects.Save(w);
        Chance.Save(w);
    }

    private Action Prepare(BinaryReader r, int version)
    {
        long ticks = r.ReadInt64();
        ulong seed = r.ReadUInt64();
        int turnTicks = r.ReadInt32();
        byte manual = r.ReadByte();
        long nextId = r.ReadInt64();
        if (ticks < 0 || turnTicks < 1 || manual > 1 || nextId < 1) throw new InvalidDataException("The rules clock is damaged");

        var ids = new HashSet<long>();
        var stats = Rules.Stats.Read(r, nextId, ids);
        var effects = Rules.Effects.Read(r, nextId, ids);
        var chance = Chance.Read(r);

        // Every modifier that says it belongs to an effect must match an effect in place.
        var byId = new Dictionary<long, EffectInstance>();
        foreach (var e in effects.Active) byId[e.Id] = e;
        foreach (var s in stats)
            foreach (var m in s.Modifiers)
            {
                if (m.EffectId == 0) continue;
                if (!byId.TryGetValue(m.EffectId, out var e) || e.Owner != s.Owner || e.Name != m.Source || e.Stacks != m.Scale
                    || !e.Def.Modifiers.Contains(new EffectModifier(s.Name, m.Modifier)))
                    throw new InvalidDataException($"A modifier on '{s.Name}' belongs to an effect that is not there");
            }

        return () =>
        {
            Ticks = ticks; Seed = seed; _turnTicks = turnTicks; _manualTurns = manual == 1; _nextId = nextId;
            Stats.Commit(stats);
            Effects.Commit(effects);
            Chance.Commit(chance);
        };
    }

    internal static int ReadCount(BinaryReader r, int leastBytesEach)
    {
        int n = r.ReadInt32();
        var s = r.BaseStream;
        if (n < 0 || (long)n * leastBytesEach > s.Length - s.Position) throw new InvalidDataException("A count is larger than the block");
        return n;
    }

    internal static string ReadName(BinaryReader r)
    {
        string s = r.ReadString();
        return s.Length > 0 ? s : throw new InvalidDataException("A name is empty");
    }

    internal static long ReadAmount(BinaryReader r)
    {
        long v = r.ReadInt64();
        return Fixed.InRange(v) ? v : throw new InvalidDataException("An amount is out of range");
    }

    internal static RuleOwner ReadOwner(BinaryReader r)
    {
        byte kind = r.ReadByte();
        int id = r.ReadInt32();
        if (kind > (byte)OwnerKind.Custom || (kind == (byte)OwnerKind.Game && id != 0)) throw new InvalidDataException("An owner is damaged");
        return new RuleOwner((OwnerKind)kind, id);
    }
}
