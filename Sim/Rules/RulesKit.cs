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
/// scenario logic at 100) and counts only ticks in which simulated time advances. A game
/// with a clock of its own makes one with just the world and calls <see cref="Advance"/>.
///
/// Within a tick, effects go first (pulses, then expiries, in the order the effects were
/// applied), then the rates of pools (in the order the stats were defined).
///
/// After a load, stats, streams and decks a game holds stay valid where the save has one
/// for the same owner and name; effect instances and pieces are new objects (find them again
/// by name or id). Event subscriptions are on the kit and its decks and are untouched.
/// </summary>
public sealed class RulesKit
{
    public const int TicksPerSecond = 60;
    public const string DefaultKey = "rules";
    public const int DefaultOrder = 50;

    private readonly Simulation? _sim;
    private long _nextId = 1;
    private bool _manualTurns;
    private int _turnTicks = 2 * TicksPerSecond;

    /// <summary>A kit that the game steps itself with <see cref="Advance"/>, saved with <paramref name="world"/> under <paramref name="key"/>.</summary>
    public RulesKit(World world, ulong seed = 0, string key = DefaultKey)
    {
        Seed = seed;
        Stats = new Stats(this);
        Effects = new Effects(this);
        Chance = new Chance(this);
        world.AttachState(key, 1, Save, Prepare);
    }

    /// <summary>
    /// A kit that runs with a simulation: one tick of the rules clock per tick in which time
    /// advances, turns counted from the simulation's turn events. Make it when the simulation
    /// is made, before the first step; like every system it is not saved as such, only its state is.
    /// </summary>
    public RulesKit(Simulation sim, ulong seed = 0, string key = DefaultKey, int order = DefaultOrder) : this(sim.World, seed, key)
    {
        _sim = sim;
        sim.AddSystem(key, StepPhase.AfterAgents, order, info =>
        {
            if (info.TimeAdvances) Advance();
        });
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
    /// <summary>How often a save has been loaded into this kit; a game holding effect instances or pieces looks them up again when it changes.</summary>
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
            Loads++;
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
