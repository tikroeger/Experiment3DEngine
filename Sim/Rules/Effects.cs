namespace Sim.Rules;

/// <summary>What applying an effect does when its owner already has it.</summary>
public enum Stacking : byte
{
    /// <summary>One instance; applying again starts its duration afresh.</summary>
    Refresh,
    /// <summary>One instance that counts stacks up to <see cref="EffectDef.MaxStacks"/>; applying again adds one and starts the duration afresh.</summary>
    Stack,
    /// <summary>Applying again while it lasts does nothing.</summary>
    Ignore,
}

public enum ApplyOutcome : byte { New, Refreshed, Stacked, Ignored }

public enum ExpireReason : byte
{
    /// <summary>Its duration ran out.</summary>
    TimedOut,
    /// <summary>The game removed it.</summary>
    Removed,
}

/// <summary>A modifier an effect puts on its owner's stat of that name.</summary>
public readonly record struct EffectModifier(string Stat, Modifier Modifier);

/// <summary>
/// A kind of effect as data: a wound, a buff, wet clothes, a burning fuse. Register it with
/// <see cref="Effects.Define"/>; definitions are saved with the kit.
/// </summary>
public sealed class EffectDef
{
    public required string Name { get; init; }
    /// <summary>How long it lasts: for good, a time, or a number of the owner's turns.</summary>
    public Duration Duration { get; init; } = Duration.Permanent;
    public Stacking Stacking { get; init; } = Stacking.Refresh;
    /// <summary>The most stacks under <see cref="Stacking.Stack"/>, 1 to 255.</summary>
    public int MaxStacks { get; init; } = 1;
    /// <summary>If set, the effect pulses each time this much time or this many turns have passed.</summary>
    public Duration? Period { get; init; }
    /// <summary>A pool of the owner that every pulse changes by <see cref="TickAmount"/> per stack (damage or healing over time).</summary>
    public string? TickStat { get; init; }
    public long TickAmount { get; init; }
    /// <summary>
    /// Modifiers on the owner's stats for as long as the effect lasts. With stacks, Add and
    /// Increase count once per stack and Multiply is applied once per stack; Set and the
    /// limits do not grow.
    /// </summary>
    public IReadOnlyList<EffectModifier> Modifiers { get; init; } = Array.Empty<EffectModifier>();

    internal bool UsesTurns => Duration.Kind == DurationKind.Turns || Period is { Kind: DurationKind.Turns };

    internal string? Problem()
    {
        if (string.IsNullOrEmpty(Name)) return "An effect needs a name";
        if (!Duration.Valid) return "Bad duration";
        if (Stacking > Stacking.Ignore) return "Unknown stacking rule";
        if (MaxStacks < 1 || MaxStacks > Effects.MaxStacksLimit) return "MaxStacks must be 1 to 255";
        if (Period is { } p && (p.Kind == DurationKind.Permanent || !p.Valid)) return "Bad period";
        if (TickStat == "" || !Fixed.InRange(TickAmount)) return "Bad pulse";
        if (Modifiers == null) return "Modifiers missing";
        foreach (var m in Modifiers)
            if (string.IsNullOrEmpty(m.Stat) || !m.Modifier.Valid) return "Bad modifier";
        return null;
    }

    internal bool Same(EffectDef o)
    {
        if (Name != o.Name || Duration != o.Duration || Stacking != o.Stacking || MaxStacks != o.MaxStacks || Period != o.Period
            || TickStat != o.TickStat || TickAmount != o.TickAmount || Modifiers.Count != o.Modifiers.Count) return false;
        for (int i = 0; i < Modifiers.Count; i++)
            if (Modifiers[i] != o.Modifiers[i]) return false;
        return true;
    }
}

/// <summary>An effect in place on an owner.</summary>
public sealed class EffectInstance
{
    public long Id { get; internal set; }
    public RuleOwner Owner { get; internal set; }
    public EffectDef Def { get; internal set; } = null!;
    public string Name => Def.Name;
    public int Stacks { get; internal set; }
    /// <summary>Ticks or turns left, in the unit of the definition's duration; 0 for a permanent one.</summary>
    public long Remaining { get; internal set; }
    /// <summary>Ticks or turns since the last pulse.</summary>
    public long PeriodProgress { get; internal set; }
    /// <summary>In real time, ticks into the current stand-in turn (see <see cref="RulesKit.TurnTicks"/>).</summary>
    public int TurnProgress { get; internal set; }
    /// <summary>False once it has expired, was removed, or was dropped by a load.</summary>
    public bool Active { get; internal set; }
}

/// <summary>
/// Timed effects and conditions on owners.
///
/// <b>Time.</b> A duration in ticks runs on the rules clock, which on a simulation is the
/// simulation's time: every tick in real time; in turn-based mode the ticks during which
/// somebody acts and the time the world settles between rounds, but never the time a player
/// spends thinking. A duration in
/// turns counts the owner's turns: for an agent, each time its turn ends; for anything else, each
/// time a round ends. So "2 turns", applied during a turn, lasts through the end of that turn
/// and of the next. In real time there are no turns, so every <see cref="RulesKit.TurnTicks"/>
/// ticks (2 s by default) stand for one. Periods work the same way and may use the other unit.
/// On a tick or turn where both fall due, the pulse comes first, then the expiry.
/// </summary>
public sealed class Effects
{
    public const int MaxStacksLimit = 255;

    private readonly RulesKit _kit;
    private List<EffectDef> _defs = new();
    private Dictionary<string, EffectDef> _defByName = new();
    private List<EffectInstance> _active = new();
    private Dictionary<(RuleOwner, string), EffectInstance> _byKey = new();
    /// <summary>A counting pass is running: ended effects are taken out of the list when it is done. No handler runs during a pass.</summary>
    private bool _inPass;
    private bool _holes;

    internal Effects(RulesKit kit) => _kit = kit;

    /// <summary>An effect was applied, refreshed or stacked (not raised when ignored).</summary>
    public event Action<EffectInstance, ApplyOutcome>? Applied;
    /// <summary>An effect ended; its modifiers are already gone.</summary>
    public event Action<EffectInstance, ExpireReason>? Expired;
    /// <summary>An effect pulsed; its change to <see cref="EffectDef.TickStat"/> has been made.</summary>
    public event Action<EffectInstance>? Ticked;

    public IReadOnlyList<EffectDef> Definitions => _defs;
    /// <summary>Every effect in place, in the order they were applied.</summary>
    public IReadOnlyList<EffectInstance> Active => _active;

    /// <summary>
    /// Registers a kind of effect. Registering the same definition again (as a game does at
    /// start-up after a load) is fine; a different one under a name in use needs <see cref="Redefine"/>.
    /// </summary>
    public EffectDef Define(EffectDef def)
    {
        if (def.Problem() is { } problem) throw new ArgumentException(problem, nameof(def));
        if (_defByName.TryGetValue(def.Name, out var old))
            return old.Same(def) ? old : throw new InvalidOperationException($"A different effect '{def.Name}' is already defined; use Redefine");
        _defs.Add(def);
        _defByName[def.Name] = def;
        return def;
    }

    /// <summary>
    /// Replaces a definition (new balance for an old save). Effects in place take the new
    /// modifiers at once; they keep their stacks and time left as far as the new definition allows.
    /// </summary>
    public EffectDef Redefine(EffectDef def)
    {
        if (def.Problem() is { } problem) throw new ArgumentException(problem, nameof(def));
        if (!_defByName.TryGetValue(def.Name, out var old)) return Define(def);
        using var _ = _kit.Begin();
        _defs[_defs.IndexOf(old)] = def;
        _defByName[def.Name] = def;
        foreach (var inst in _active.ToArray())
        {
            if (!inst.Active || inst.Def != old) continue;
            Detach(inst);
            inst.Def = def;
            inst.Stacks = Math.Min(inst.Stacks, def.MaxStacks);
            inst.Remaining = def.Duration.Kind != old.Duration.Kind ? def.Duration.Amount : Math.Min(inst.Remaining, def.Duration.Amount);
            if (def.Period != old.Period) inst.PeriodProgress = 0;
            if (!def.UsesTurns) inst.TurnProgress = 0;
            AttachAll(inst);
        }
        return def;
    }

    public EffectDef? Definition(string name) => _defByName.GetValueOrDefault(name);

    /// <summary>Puts an effect on an owner, or refreshes, stacks or ignores it by the definition's rule.</summary>
    public EffectInstance Apply(RuleOwner owner, string name) => Apply(owner, name, out _);

    public EffectInstance Apply(RuleOwner owner, string name, out ApplyOutcome outcome)
    {
        if (!_defByName.TryGetValue(name, out var def)) throw new KeyNotFoundException($"No effect '{name}' is defined");
        using var _ = _kit.Begin();
        if (_byKey.TryGetValue((owner, name), out var inst))
        {
            if (def.Stacking == Stacking.Ignore)
            {
                outcome = ApplyOutcome.Ignored;
                return inst;
            }
            inst.Remaining = def.Duration.Amount;
            outcome = ApplyOutcome.Refreshed;
            if (def.Stacking == Stacking.Stack && inst.Stacks < def.MaxStacks)
            {
                inst.Stacks++;
                outcome = ApplyOutcome.Stacked;
                foreach (var stat in StatsOf(inst)) _kit.Stats.ScaleEffectModifiers(stat, inst.Id, inst.Stacks);
            }
            Post(RulesKit.Ev.Applied, inst, (byte)outcome);
            return inst;
        }
        inst = new EffectInstance { Id = _kit.NextId(), Owner = owner, Def = def, Stacks = 1, Remaining = def.Duration.Amount, Active = true };
        _active.Add(inst);
        _byKey[(owner, name)] = inst;
        AttachAll(inst);
        outcome = ApplyOutcome.New;
        Post(RulesKit.Ev.Applied, inst, (byte)outcome);
        return inst;
    }

    /// <summary>
    /// A modifier with a duration, without defining an effect by hand: an effect named
    /// <paramref name="source"/> that refreshes when applied again.
    /// </summary>
    public EffectInstance ApplyModifier(RuleOwner owner, string source, string stat, Modifier modifier, Duration duration)
    {
        Define(new EffectDef { Name = source, Duration = duration, Modifiers = new[] { new EffectModifier(stat, modifier) } });
        return Apply(owner, source);
    }

    public EffectInstance? Find(RuleOwner owner, string name) => _byKey.GetValueOrDefault((owner, name));
    public bool Has(RuleOwner owner, string name) => _byKey.ContainsKey((owner, name));

    /// <summary>Ends an effect now. Returns false if the owner did not have it.</summary>
    public bool Remove(RuleOwner owner, string name)
    {
        if (!_byKey.TryGetValue((owner, name), out var inst)) return false;
        using var _ = _kit.Begin();
        End(inst, ExpireReason.Removed);
        return true;
    }

    /// <summary>Ends every effect on an owner.</summary>
    public void RemoveOwner(RuleOwner owner)
    {
        using var _ = _kit.Begin();
        for (int i = _active.Count - 1; i >= 0; i--)
            if (_active[i].Owner == owner && _active[i].Active) End(_active[i], ExpireReason.Removed);
    }

    /// <summary>
    /// Counts one turn for the effects of an owner. A kit on a <see cref="Simulation"/> does
    /// this by itself when an agent's turn ends; a game with turns of its own calls it.
    /// </summary>
    public void EndTurn(RuleOwner owner)
    {
        using var _ = _kit.Begin();
        _inPass = true;
        for (int i = 0, count = _active.Count; i < count; i++)
        {
            var inst = _active[i];
            if (!inst.Active || inst.Owner != owner || !inst.Def.UsesTurns) continue;
            inst.TurnProgress = 0;
            CountTurn(inst);
            Resolve(inst);
        }
        EndPass();
    }

    /// <summary>
    /// Counts one turn for the effects of everything that has no turn of its own (the game,
    /// entities, custom owners). A kit on a <see cref="Simulation"/> does this when a round ends.
    /// </summary>
    public void EndRound()
    {
        using var _ = _kit.Begin();
        _inPass = true;
        for (int i = 0, count = _active.Count; i < count; i++)
        {
            var inst = _active[i];
            if (!inst.Active || inst.Owner.Kind == OwnerKind.Agent || !inst.Def.UsesTurns) continue;
            inst.TurnProgress = 0;
            CountTurn(inst);
            Resolve(inst);
        }
        EndPass();
    }

    internal void Tick(bool turnMode, int turnTicks)
    {
        _inPass = true;
        var active = _active;
        for (int i = 0, count = active.Count; i < count; i++)
        {
            var inst = active[i];
            if (!inst.Active) continue;
            var def = inst.Def;
            if (def.Duration.Kind == DurationKind.Ticks) inst.Remaining--;
            else if (def.Period == null && !(def.Duration.Kind == DurationKind.Turns && !turnMode)) continue; // nothing to count
            if (def.Period is { Kind: DurationKind.Ticks }) inst.PeriodProgress++;
            if (!turnMode && def.UsesTurns && ++inst.TurnProgress >= turnTicks)
            {
                inst.TurnProgress = 0;
                CountTurn(inst);
            }
            Resolve(inst);
        }
        EndPass();
    }

    private static void CountTurn(EffectInstance inst)
    {
        if (inst.Def.Period is { Kind: DurationKind.Turns }) inst.PeriodProgress++;
        if (inst.Def.Duration.Kind == DurationKind.Turns) inst.Remaining--;
    }

    private void Resolve(EffectInstance inst)
    {
        var def = inst.Def;
        if (def.Period is { } period && inst.PeriodProgress >= period.Amount)
        {
            inst.PeriodProgress = 0;
            if (def.TickStat != null && _kit.Stats.Find(inst.Owner, def.TickStat) is { IsPool: true } pool)
                _kit.Stats.Change(pool, Fixed.Clamp((Int128)def.TickAmount * inst.Stacks));
            Post(RulesKit.Ev.Ticked, inst, 0);
        }
        if (inst.Active && def.Duration.Kind != DurationKind.Permanent && inst.Remaining <= 0) End(inst, ExpireReason.TimedOut);
    }

    private void EndPass()
    {
        _inPass = false;
        if (!_holes) return;
        _holes = false;
        _active.RemoveAll(e => !e.Active);
    }

    /// <summary>Ends an effect completely (list, modifiers) and notes the event for later.</summary>
    private void End(EffectInstance inst, ExpireReason reason)
    {
        if (!inst.Active) return;
        inst.Active = false;
        _byKey.Remove((inst.Owner, inst.Name));
        if (_inPass) _holes = true;
        else _active.Remove(inst);
        Detach(inst);
        Post(RulesKit.Ev.Expired, inst, (byte)reason);
    }

    private void Post(RulesKit.Ev kind, EffectInstance inst, byte flag) => _kit.Post(new(kind, null, inst, null, null, 0, 0, flag));

    internal void Raise(in RulesKit.Pending e)
    {
        var inst = e.Effect!;
        switch (e.Kind)
        {
            case RulesKit.Ev.Applied: Applied?.Invoke(inst, (ApplyOutcome)e.Flag); break;
            case RulesKit.Ev.Expired: Expired?.Invoke(inst, (ExpireReason)e.Flag); break;
            case RulesKit.Ev.Ticked: Ticked?.Invoke(inst); break;
        }
    }

    private IEnumerable<Stat> StatsOf(EffectInstance inst)
    {
        var mods = inst.Def.Modifiers;
        for (int i = 0; i < mods.Count; i++)
        {
            bool first = true;
            for (int k = 0; k < i; k++) first &= mods[k].Stat != mods[i].Stat;
            if (first && _kit.Stats.Find(inst.Owner, mods[i].Stat) is { } stat) yield return stat;
        }
    }

    private void AttachAll(EffectInstance inst)
    {
        foreach (var m in inst.Def.Modifiers)
            if (_kit.Stats.Find(inst.Owner, m.Stat) is { } stat && Fits(stat, m))
                _kit.Stats.AddModifier(stat, inst.Name, m.Modifier, inst.Id, inst.Stacks, quiet: false);
    }

    private void Detach(EffectInstance inst)
    {
        foreach (var stat in StatsOf(inst)) _kit.Stats.RemoveEffectModifiers(stat, inst.Id);
    }

    /// <summary>A stat defined after an effect was applied to its owner still gets the effect's modifiers.</summary>
    internal void Attach(Stat stat)
    {
        foreach (var inst in _active)
        {
            if (!inst.Active || inst.Owner != stat.Owner) continue;
            foreach (var m in inst.Def.Modifiers)
                if (m.Stat == stat.Name && Fits(stat, m))
                    _kit.Stats.AddModifier(stat, inst.Name, m.Modifier, inst.Id, inst.Stacks, quiet: true);
        }
    }

    /// <summary>A rate modifier aimed at an attribute has nothing to act on and is left out.</summary>
    private static bool Fits(Stat stat, EffectModifier m) => m.Modifier.Target == ModTarget.Value || stat.IsPool;

    // ---- saving ----

    internal void Save(BinaryWriter w)
    {
        w.Write(_defs.Count);
        foreach (var d in _defs)
        {
            w.Write(d.Name);
            w.Write((byte)d.Duration.Kind); w.Write(d.Duration.Amount);
            w.Write((byte)d.Stacking); w.Write(d.MaxStacks);
            w.Write(d.Period != null);
            if (d.Period is { } p) { w.Write((byte)p.Kind); w.Write(p.Amount); }
            w.Write(d.TickStat != null);
            if (d.TickStat != null) w.Write(d.TickStat);
            w.Write(d.TickAmount);
            w.Write(d.Modifiers.Count);
            foreach (var m in d.Modifiers)
            {
                w.Write(m.Stat);
                w.Write((byte)m.Modifier.Target); w.Write((byte)m.Modifier.Op); w.Write(m.Modifier.Amount); w.Write(m.Modifier.Priority);
            }
        }
        int count = 0;
        foreach (var e in _active) if (e.Active) count++;
        w.Write(count);
        foreach (var e in _active)
        {
            if (!e.Active) continue;
            w.Write(e.Id); w.Write((byte)e.Owner.Kind); w.Write(e.Owner.Id); w.Write(e.Name);
            w.Write(e.Stacks); w.Write(e.Remaining); w.Write(e.PeriodProgress); w.Write(e.TurnProgress);
        }
    }

    internal sealed record Loaded(List<EffectDef> Defs, Dictionary<string, EffectDef> ByName, List<EffectInstance> Active);

    private static Duration ReadDuration(BinaryReader r)
    {
        byte kind = r.ReadByte();
        var d = new Duration((DurationKind)kind, r.ReadInt64());
        return kind <= (byte)DurationKind.Turns && d.Valid ? d : throw new InvalidDataException("A duration is damaged");
    }

    internal static Loaded Read(BinaryReader r, long nextId, HashSet<long> ids)
    {
        int count = RulesKit.ReadCount(r, 26);
        var defs = new List<EffectDef>(count);
        var byName = new Dictionary<string, EffectDef>();
        for (int i = 0; i < count; i++)
        {
            string name = RulesKit.ReadName(r);
            var duration = ReadDuration(r);
            byte stacking = r.ReadByte();
            int maxStacks = r.ReadInt32();
            Duration? period = r.ReadBoolean() ? ReadDuration(r) : null;
            string? tickStat = r.ReadBoolean() ? RulesKit.ReadName(r) : null;
            long tickAmount = r.ReadInt64();
            int n = RulesKit.ReadCount(r, 15);
            var mods = new EffectModifier[n];
            for (int k = 0; k < n; k++)
            {
                string stat = RulesKit.ReadName(r);
                byte target = r.ReadByte(), op = r.ReadByte();
                if (target > (byte)ModTarget.Rate || op > (byte)ModOp.AtLeast) throw new InvalidDataException("Unknown modifier");
                mods[k] = new EffectModifier(stat, new Modifier((ModTarget)target, (ModOp)op, r.ReadInt64(), r.ReadInt32()));
            }
            if (stacking > (byte)Stacking.Ignore) throw new InvalidDataException("Unknown stacking rule");
            var def = new EffectDef
            {
                Name = name, Duration = duration, Stacking = (Stacking)stacking, MaxStacks = maxStacks, Period = period,
                TickStat = tickStat, TickAmount = tickAmount, Modifiers = mods,
            };
            if (def.Problem() is { } problem) throw new InvalidDataException($"Effect '{name}': {problem}");
            if (!byName.TryAdd(name, def)) throw new InvalidDataException($"Effect '{name}' is defined twice");
            defs.Add(def);
        }

        count = RulesKit.ReadCount(r, 38);
        var active = new List<EffectInstance>(count);
        var seen = new HashSet<(RuleOwner, string)>();
        long last = 0;
        for (int i = 0; i < count; i++)
        {
            var e = new EffectInstance { Id = r.ReadInt64(), Owner = RulesKit.ReadOwner(r), Active = true };
            string name = RulesKit.ReadName(r);
            if (!byName.TryGetValue(name, out var def)) throw new InvalidDataException($"An effect '{name}' is in place but not defined");
            e.Def = def;
            e.Stacks = r.ReadInt32(); e.Remaining = r.ReadInt64(); e.PeriodProgress = r.ReadInt64(); e.TurnProgress = r.ReadInt32();
            bool timeOk = def.Duration.Kind == DurationKind.Permanent ? e.Remaining == 0 : e.Remaining >= 1 && e.Remaining <= def.Duration.Amount;
            bool periodOk = def.Period is { } p ? e.PeriodProgress >= 0 && e.PeriodProgress < p.Amount : e.PeriodProgress == 0;
            if (e.Id <= last || e.Id >= nextId || !ids.Add(e.Id) || !seen.Add((e.Owner, name)) || e.Stacks < 1 || e.Stacks > def.MaxStacks
                || !timeOk || !periodOk || e.TurnProgress < 0 || (!def.UsesTurns && e.TurnProgress != 0))
                throw new InvalidDataException($"The effect '{name}' in place is damaged");
            last = e.Id;
            active.Add(e);
        }
        return new Loaded(defs, byName, active);
    }

    internal void Reset()
    {
        foreach (var old in _active) old.Active = false;
        _defs = new List<EffectDef>();
        _defByName = new Dictionary<string, EffectDef>();
        _active = new List<EffectInstance>();
        _byKey = new Dictionary<(RuleOwner, string), EffectInstance>();
        _holes = _inPass = false;
    }

    /// <summary>An effect that is over, for an event about it that is still to be delivered.</summary>
    internal static EffectInstance Detached(long id, RuleOwner owner, EffectDef def, int stacks) =>
        new() { Id = id, Owner = owner, Def = def, Stacks = stacks, Active = false };

    internal void Commit(Loaded loaded)
    {
        foreach (var old in _active) old.Active = false;
        _defs = loaded.Defs;
        _defByName = loaded.ByName;
        _active = loaded.Active;
        _byKey = new Dictionary<(RuleOwner, string), EffectInstance>(loaded.Active.Count);
        foreach (var e in loaded.Active) _byKey[(e.Owner, e.Name)] = e;
        _holes = false;
    }
}
