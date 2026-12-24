namespace Sim.Rules;

/// <summary>Which number of a stat a modifier changes.</summary>
public enum ModTarget : byte
{
    /// <summary>The value of an attribute, or the capacity (maximum) of a pool.</summary>
    Value,
    /// <summary>What a pool gains or loses per second.</summary>
    Rate,
}

/// <summary>What a modifier does. The order here is the order they are applied in; see <see cref="Stats"/>.</summary>
public enum ModOp : byte
{
    /// <summary>Replaces the base. Of several, the highest priority counts; among equals, the one added last.</summary>
    Set,
    /// <summary>Adds an amount. All of them are summed.</summary>
    Add,
    /// <summary>Raises by a fraction of what there is after adding (500 is +50 %). Fractions are summed, then applied once.</summary>
    Increase,
    /// <summary>Multiplies by a factor (1500 is ×1.5), each one in turn, in the order they were added.</summary>
    Multiply,
    /// <summary>A ceiling. The lowest one counts.</summary>
    AtMost,
    /// <summary>A floor. The highest one counts, and it beats any ceiling.</summary>
    AtLeast,
}

/// <summary>A change to a stat: what it does, to which number, by how much (in thousandths).</summary>
public readonly record struct Modifier(ModTarget Target, ModOp Op, long Amount, int Priority = 0)
{
    public static Modifier Set(long amount, int priority = 0) => new(ModTarget.Value, ModOp.Set, amount, priority);
    public static Modifier Add(long amount) => new(ModTarget.Value, ModOp.Add, amount);
    /// <summary>+<paramref name="fraction"/> of the value, in thousandths: 250 is +25 %, −500 is −50 %.</summary>
    public static Modifier Increase(long fraction) => new(ModTarget.Value, ModOp.Increase, fraction);
    /// <summary>×<paramref name="factor"/>, in thousandths: 1500 is ×1.5.</summary>
    public static Modifier Times(long factor) => new(ModTarget.Value, ModOp.Multiply, factor);
    public static Modifier AtMost(long amount) => new(ModTarget.Value, ModOp.AtMost, amount);
    public static Modifier AtLeast(long amount) => new(ModTarget.Value, ModOp.AtLeast, amount);
    /// <summary>The same change, applied to the pool's rate per second instead of its value.</summary>
    public Modifier OnRate() => this with { Target = ModTarget.Rate };

    internal bool Valid => Target <= ModTarget.Rate && Op <= ModOp.AtLeast && Fixed.InRange(Amount) && (Op != ModOp.Multiply || Amount >= 0);
}

/// <summary>What happens to what a pool holds when its capacity changes.</summary>
public enum CapacityChange : byte
{
    /// <summary>The content stays, cut down only if it no longer fits. A bigger tank is not a fuller one.</summary>
    Keep,
    /// <summary>The content moves by as much as the capacity did: what was missing stays missing.</summary>
    Shift,
    /// <summary>The content stays the same share of the capacity (rounded down).</summary>
    Scale,
}

/// <summary>A modifier in place on a stat.</summary>
public sealed class StatModifier
{
    /// <summary>Unique within the kit; later ones have higher ids.</summary>
    public long Id { get; internal set; }
    /// <summary>Who put it there ("boots", "wound"); for an effect, the effect's name.</summary>
    public string Source { get; internal set; } = "";
    public Modifier Modifier { get; internal set; }
    /// <summary>The effect it belongs to, or 0.</summary>
    public long EffectId { get; internal set; }
    /// <summary>Stacks of the effect: Add and Increase count this many times over, Multiply is applied this often.</summary>
    public int Scale { get; internal set; } = 1;
}

/// <summary>One line of <see cref="Stats.Explain"/>: a modifier, whether it counted, and the running result after it.</summary>
public readonly record struct StatLine(string Source, ModOp Op, long Amount, bool Counted, long After);

/// <summary>
/// A named number on an owner. An <b>attribute</b> has a base and a <see cref="Value"/>
/// (the base as changed by its modifiers). A <b>pool</b> (energy, health, money, heat) has in
/// addition a <see cref="Current"/> content between <see cref="Floor"/> and the value, which
/// is its capacity, and a rate per second. All amounts are thousandths (<see cref="Fixed"/>).
/// Change it only through <see cref="Stats"/>.
/// </summary>
public sealed class Stat
{
    internal readonly List<StatModifier> Mods = new();
    internal readonly List<long> Levels = new();
    internal long Carry;
    internal bool Gone;

    public RuleOwner Owner { get; internal set; }
    public string Name { get; internal set; } = "";
    public bool IsPool { get; internal set; }
    public long Base { get; internal set; }
    /// <summary>Hard limits of <see cref="Value"/>, whatever the modifiers say.</summary>
    public long Min { get; internal set; }
    public long Max { get; internal set; }
    /// <summary>The attribute's value, or the pool's capacity: the base after all modifiers.</summary>
    public long Value { get; internal set; }
    /// <summary>What a pool holds now. For an attribute, the same as <see cref="Value"/>.</summary>
    public long Current { get; internal set; }
    /// <summary>The least a pool can hold.</summary>
    public long Floor { get; internal set; }
    /// <summary>Gain (or, negative, loss) per second before modifiers.</summary>
    public long BaseRate { get; internal set; }
    /// <summary>Gain or loss per second after modifiers.</summary>
    public long Rate { get; internal set; }
    public CapacityChange OnCapacityChange { get; internal set; }
    public IReadOnlyList<StatModifier> Modifiers => Mods;
    /// <summary>The levels of <see cref="Current"/> that raise <see cref="Stats.ThresholdCrossed"/>, ascending.</summary>
    public IReadOnlyList<long> Thresholds => Levels;
    /// <summary>False once the stat has been removed, or dropped by a load.</summary>
    public bool Exists => !Gone;
    public bool IsEmpty => Current <= Floor;
    public bool IsFull => Current >= Value;

    public override string ToString() => IsPool ? $"{Name} {Fixed.Format(Current)}/{Fixed.Format(Value)}" : $"{Name} {Fixed.Format(Value)}";

    /// <summary>Dropped by a load: gone, and holding nothing.</summary>
    internal void Drop()
    {
        Gone = true;
        Base = Min = Max = Value = Current = Floor = BaseRate = Rate = Carry = 0;
        Mods.Clear();
        Levels.Clear();
    }

    internal void CopyFrom(Stat o)
    {
        Owner = o.Owner; Name = o.Name; IsPool = o.IsPool; Base = o.Base; Min = o.Min; Max = o.Max;
        Value = o.Value; Current = o.Current; Floor = o.Floor; BaseRate = o.BaseRate; Rate = o.Rate;
        OnCapacityChange = o.OnCapacityChange; Carry = o.Carry; Gone = false;
        Mods.Clear(); Mods.AddRange(o.Mods);
        Levels.Clear(); Levels.AddRange(o.Levels);
    }
}

/// <summary>
/// All stats of a <see cref="RulesKit"/>.
///
/// <b>Order of application.</b> A stat's value (and, separately, a pool's rate) is worked out
/// from its base in this fixed order, whatever order the modifiers were added in:
/// <list type="number">
/// <item><see cref="ModOp.Set"/>: the one with the highest priority replaces the base (ties: the newest). Others are ignored, so two conditions that each set a rate never add up.</item>
/// <item><see cref="ModOp.Add"/>: all amounts are summed and added.</item>
/// <item><see cref="ModOp.Increase"/>: all fractions are summed and applied once (+50 % and +20 % is ×1.7; never below ×0).</item>
/// <item><see cref="ModOp.Multiply"/>: each factor in turn, oldest first (×0.5 and ×0.5 is ×0.25), rounding down to a thousandth each time.</item>
/// <item><see cref="ModOp.AtMost"/> (the lowest), then <see cref="ModOp.AtLeast"/> (the highest).</item>
/// <item>For values: the stat's own hard <see cref="Stat.Min"/> and <see cref="Stat.Max"/>; a pool's capacity is never below its floor.</item>
/// </list>
/// Rates are applied once per tick of the rules clock with the remainder carried, so 1 point a
/// second is exactly 60 points a minute.
/// </summary>
public sealed class Stats
{
    private readonly RulesKit _kit;
    private List<Stat> _all = new();
    private readonly Dictionary<(RuleOwner, string), Stat> _byKey = new();
    /// <summary>The stats there were before the last load emptied the kit, so that the block can give them back to those who hold them.</summary>
    private readonly Dictionary<(RuleOwner, string), Stat> _beforeLoad = new();

    internal Stats(RulesKit kit) => _kit = kit;

    /// <summary>A pool's content changed: the stat, the old and the new content.</summary>
    public event Action<Stat, long, long>? Changed;
    /// <summary>An attribute's value or a pool's capacity changed: the stat, old and new.</summary>
    public event Action<Stat, long, long>? ValueChanged;
    /// <summary>A pool came down to its floor.</summary>
    public event Action<Stat>? Depleted;
    /// <summary>A pool that was at its floor holds something again.</summary>
    public event Action<Stat>? Restored;
    /// <summary>A pool's content rose to its capacity.</summary>
    public event Action<Stat>? Filled;
    /// <summary>
    /// A pool's content passed one of its thresholds: the stat, the level, and true if it rose
    /// to or above it (false: it fell below). Several at once are reported in the order passed.
    /// </summary>
    public event Action<Stat, long, bool>? ThresholdCrossed;

    /// <summary>Every stat, in the order they were defined.</summary>
    public IReadOnlyList<Stat> All => _all;
    public int Count => _all.Count;

    /// <summary>An attribute: a number with modifiers (a skill, a cost, a speed). All amounts in thousandths.</summary>
    public Stat Define(RuleOwner owner, string name, long baseValue, long min = -Fixed.Limit, long max = Fixed.Limit)
    {
        var s = New(owner, name, baseValue, min, max);
        Add(s);
        return s;
    }

    /// <summary>
    /// A pool: something that is spent and regained. <paramref name="capacity"/> is the base of
    /// its maximum, <paramref name="start"/> what it holds at first (full if left out),
    /// <paramref name="ratePerSecond"/> what it gains (or loses) by itself.
    /// </summary>
    public Stat DefinePool(RuleOwner owner, string name, long capacity, long? start = null, long floor = 0,
        long ratePerSecond = 0, CapacityChange onCapacityChange = CapacityChange.Keep)
    {
        Fixed.Checked(floor, nameof(floor));
        Fixed.Checked(ratePerSecond, nameof(ratePerSecond));
        if (onCapacityChange > CapacityChange.Scale) throw new ArgumentOutOfRangeException(nameof(onCapacityChange));
        var s = New(owner, name, capacity, floor, Fixed.Limit);
        s.IsPool = true;
        s.Floor = floor;
        s.BaseRate = s.Rate = ratePerSecond;
        s.OnCapacityChange = onCapacityChange;
        s.Current = Math.Clamp(start ?? s.Value, floor, s.Value);
        Add(s);
        return s;
    }

    private Stat New(RuleOwner owner, string name, long baseValue, long min, long max)
    {
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("A stat needs a name", nameof(name));
        if (_byKey.ContainsKey((owner, name))) throw new InvalidOperationException($"{owner} already has a stat '{name}'");
        Fixed.Checked(baseValue, nameof(baseValue));
        Fixed.Checked(min, nameof(min));
        Fixed.Checked(max, nameof(max));
        if (min > max) throw new ArgumentException("min is above max");
        var s = new Stat { Owner = owner, Name = name, Base = baseValue, Min = min, Max = max };
        s.Value = s.Current = Math.Clamp(baseValue, min, max);
        return s;
    }

    private void Add(Stat s)
    {
        _all.Add(s);
        _byKey[(s.Owner, s.Name)] = s;
        _kit.Effects.Attach(s); // effects already on the owner reach a stat defined later
        Recompute(s, quiet: true);
        if (s.IsPool) s.Current = Math.Clamp(s.Current, s.Floor, s.Value);
        else s.Current = s.Value;
    }

    public Stat Get(RuleOwner owner, string name) =>
        _byKey.TryGetValue((owner, name), out var s) ? s : throw new KeyNotFoundException($"{owner} has no stat '{name}'");
    public Stat? Find(RuleOwner owner, string name) => _byKey.GetValueOrDefault((owner, name));
    public bool Has(RuleOwner owner, string name) => _byKey.ContainsKey((owner, name));

    /// <summary>Removes a stat with its modifiers and thresholds. No events.</summary>
    public void Remove(Stat stat)
    {
        if (stat.Gone || !_byKey.Remove((stat.Owner, stat.Name))) return;
        stat.Gone = true;
        _all.Remove(stat);
    }

    /// <summary>Removes every stat of an owner.</summary>
    public void RemoveOwner(RuleOwner owner)
    {
        for (int i = _all.Count - 1; i >= 0; i--)
            if (_all[i].Owner == owner && !_all[i].Gone) Remove(_all[i]);
    }

    public void SetBase(Stat stat, long baseValue)
    {
        using var _ = _kit.Begin();
        Live(stat).Base = Fixed.Checked(baseValue, nameof(baseValue));
        Recompute(stat);
    }

    public void SetBaseRate(Stat stat, long ratePerSecond)
    {
        using var _ = _kit.Begin();
        Pool(stat).BaseRate = Fixed.Checked(ratePerSecond, nameof(ratePerSecond));
        Recompute(stat);
    }

    /// <summary>Adds to (or takes from) a pool, stopping at its floor and capacity. Returns what was actually added.</summary>
    public long Change(Stat pool, long delta)
    {
        Fixed.Checked(delta, nameof(delta));
        using var _ = _kit.Begin();
        return SetCurrent(Pool(pool), Fixed.Clamp((Int128)pool.Current + delta));
    }

    /// <summary>Sets what a pool holds, within its floor and capacity. Returns the change.</summary>
    public long Set(Stat pool, long current)
    {
        using var _ = _kit.Begin();
        return SetCurrent(Pool(pool), Fixed.Checked(current, nameof(current)));
    }

    /// <summary>Can the pool pay this much without going below its floor?</summary>
    public bool CanSpend(Stat pool, long amount) => amount >= 0 && Pool(pool).Current - pool.Floor >= amount;

    /// <summary>Takes an amount from a pool if all of it is there; otherwise takes nothing and returns false.</summary>
    public bool TrySpend(Stat pool, long amount)
    {
        if (!CanSpend(pool, amount)) return false;
        using var _ = _kit.Begin();
        SetCurrent(pool, pool.Current - amount);
        return true;
    }

    /// <summary>As <see cref="TrySpend(Stat, long)"/>, the price being the value of an attribute (a cost with its modifiers).</summary>
    public bool TrySpend(Stat pool, Stat cost) => TrySpend(pool, Math.Max(0, Live(cost).Value));

    /// <summary>Puts a modifier on a stat. <paramref name="source"/> names who did, for display and for removing it again.</summary>
    public StatModifier AddModifier(Stat stat, string source, Modifier modifier) => AddModifier(stat, source, modifier, 0, 1, quiet: false);

    internal StatModifier AddModifier(Stat stat, string source, Modifier modifier, long effectId, int scale, bool quiet)
    {
        using var _ = _kit.Begin();
        Live(stat);
        if (string.IsNullOrEmpty(source)) throw new ArgumentException("A modifier needs a source", nameof(source));
        if (!modifier.Valid) throw new ArgumentException("Bad modifier (unknown operation, amount out of range or negative factor)", nameof(modifier));
        if (modifier.Target == ModTarget.Rate && !stat.IsPool) throw new InvalidOperationException($"'{stat.Name}' is not a pool and has no rate");
        var m = new StatModifier { Id = _kit.NextId(), Source = source, Modifier = modifier, EffectId = effectId, Scale = scale };
        stat.Mods.Add(m);
        Recompute(stat, quiet);
        return m;
    }

    public bool RemoveModifier(Stat stat, StatModifier modifier)
    {
        using var _ = _kit.Begin();
        if (!stat.Mods.Remove(modifier)) return false;
        Recompute(stat);
        return true;
    }

    /// <summary>Removes every modifier a source put on a stat (not those of effects). Returns how many.</summary>
    public int RemoveModifiers(Stat stat, string source)
    {
        using var _ = _kit.Begin();
        int n = stat.Mods.RemoveAll(m => m.EffectId == 0 && m.Source == source);
        if (n > 0) Recompute(stat);
        return n;
    }

    /// <summary>Removes every modifier a source put on any stat of an owner. Returns how many.</summary>
    public int RemoveModifiers(RuleOwner owner, string source)
    {
        using var _ = _kit.Begin();
        int n = 0;
        for (int i = 0; i < _all.Count; i++)
            if (_all[i].Owner == owner && !_all[i].Gone) n += RemoveModifiers(_all[i], source);
        return n;
    }

    internal void RemoveEffectModifiers(Stat stat, long effectId)
    {
        bool any = false;
        for (int i = stat.Mods.Count - 1; i >= 0; i--)
            if (stat.Mods[i].EffectId == effectId) { stat.Mods.RemoveAt(i); any = true; }
        if (any) Recompute(stat);
    }

    internal void ScaleEffectModifiers(Stat stat, long effectId, int scale)
    {
        bool any = false;
        for (int i = 0; i < stat.Mods.Count; i++)
            if (stat.Mods[i].EffectId == effectId) { stat.Mods[i].Scale = scale; any = true; }
        if (any) Recompute(stat);
    }

    /// <summary>Adds a level of a pool's content at which <see cref="ThresholdCrossed"/> is raised.</summary>
    public void AddThreshold(Stat pool, long level)
    {
        Fixed.Checked(level, nameof(level));
        int at = Pool(pool).Levels.BinarySearch(level);
        if (at < 0) pool.Levels.Insert(~at, level);
    }

    public bool RemoveThreshold(Stat pool, long level) => pool.Levels.Remove(level);

    /// <summary>
    /// How a stat's value (or rate) comes about, line by line in the order of application, for
    /// a UI: first the base, then each modifier, whether it counted, and the result so far.
    /// </summary>
    public List<StatLine> Explain(Stat stat, ModTarget target = ModTarget.Value)
    {
        var lines = new List<StatLine>();
        long start = target == ModTarget.Value ? stat.Base : stat.BaseRate;
        lines.Add(new StatLine("base", ModOp.Set, start, true, start));
        var mods = stat.Mods;
        Int128 v = start;
        var set = Winner(mods, target);
        if (set != null) v = set.Modifier.Amount;
        foreach (var m in mods)
            if (m.Modifier.Target == target && m.Modifier.Op == ModOp.Set)
                lines.Add(new StatLine(m.Source, ModOp.Set, m.Modifier.Amount, m == set, (long)v));
        foreach (var m in mods)
            if (m.Modifier.Target == target && m.Modifier.Op == ModOp.Add)
            {
                v = Fixed.Clamp(v + (Int128)m.Modifier.Amount * m.Scale);
                lines.Add(new StatLine(m.Source, ModOp.Add, Fixed.Clamp((Int128)m.Modifier.Amount * m.Scale), true, (long)v));
            }
        Int128 fraction = 0;
        Int128 before = v;
        foreach (var m in mods)
            if (m.Modifier.Target == target && m.Modifier.Op == ModOp.Increase)
            {
                fraction += (Int128)m.Modifier.Amount * m.Scale;
                v = Fixed.Clamp(Fixed.FloorDiv(before * Int128.Max(0, Fixed.One + fraction), Fixed.One));
                lines.Add(new StatLine(m.Source, ModOp.Increase, Fixed.Clamp((Int128)m.Modifier.Amount * m.Scale), true, (long)v));
            }
        foreach (var m in mods)
            if (m.Modifier.Target == target && m.Modifier.Op == ModOp.Multiply)
            {
                for (int i = 0; i < m.Scale; i++) v = Fixed.Clamp(Fixed.FloorDiv(v * m.Modifier.Amount, Fixed.One));
                lines.Add(new StatLine(m.Source, ModOp.Multiply, m.Modifier.Amount, true, (long)v));
            }
        long most = long.MaxValue, least = long.MinValue;
        foreach (var m in mods)
        {
            if (m.Modifier.Target != target) continue;
            if (m.Modifier.Op == ModOp.AtMost) most = Math.Min(most, m.Modifier.Amount);
            if (m.Modifier.Op == ModOp.AtLeast) least = Math.Max(least, m.Modifier.Amount);
        }
        foreach (var m in mods)
            if (m.Modifier.Target == target && m.Modifier.Op == ModOp.AtMost)
            {
                bool counted = m.Modifier.Amount == most && v > most;
                if (counted) v = most;
                lines.Add(new StatLine(m.Source, ModOp.AtMost, m.Modifier.Amount, counted, (long)v));
            }
        foreach (var m in mods)
            if (m.Modifier.Target == target && m.Modifier.Op == ModOp.AtLeast)
            {
                bool counted = m.Modifier.Amount == least && v < least;
                if (counted) v = least;
                lines.Add(new StatLine(m.Source, ModOp.AtLeast, m.Modifier.Amount, counted, (long)v));
            }
        long final = target == ModTarget.Value ? stat.Value : stat.Rate;
        if (final != (long)v) lines.Add(new StatLine("limits", ModOp.Set, final, true, final));
        return lines;
    }

    private static StatModifier? Winner(List<StatModifier> mods, ModTarget target)
    {
        StatModifier? set = null;
        for (int i = 0; i < mods.Count; i++)
        {
            var m = mods[i];
            if (m.Modifier.Target != target || m.Modifier.Op != ModOp.Set) continue;
            if (set == null || m.Modifier.Priority > set.Modifier.Priority
                || (m.Modifier.Priority == set.Modifier.Priority && m.Id > set.Id)) set = m;
        }
        return set;
    }

    /// <summary>The order of application; see the class remarks. No allocation.</summary>
    internal static long Compute(long start, List<StatModifier> mods, ModTarget target)
    {
        if (mods.Count == 0) return start;
        Int128 v = start, add = 0, fraction = 0;
        long most = long.MaxValue, least = long.MinValue;
        StatModifier? set = null;
        bool multiply = false;
        for (int i = 0; i < mods.Count; i++)
        {
            var m = mods[i];
            var mod = m.Modifier;
            if (mod.Target != target) continue;
            switch (mod.Op)
            {
                case ModOp.Set:
                    if (set == null || mod.Priority > set.Modifier.Priority
                        || (mod.Priority == set.Modifier.Priority && m.Id > set.Id)) set = m;
                    break;
                case ModOp.Add: add += (Int128)mod.Amount * m.Scale; break;
                case ModOp.Increase: fraction += (Int128)mod.Amount * m.Scale; break;
                case ModOp.Multiply: multiply = true; break;
                case ModOp.AtMost: most = Math.Min(most, mod.Amount); break;
                case ModOp.AtLeast: least = Math.Max(least, mod.Amount); break;
            }
        }
        if (set != null) v = set.Modifier.Amount;
        v = Fixed.Clamp(v + add);
        if (fraction != 0) v = Fixed.Clamp(Fixed.FloorDiv(v * Int128.Max(0, Fixed.One + fraction), Fixed.One));
        if (multiply)
            for (int i = 0; i < mods.Count; i++)
            {
                var m = mods[i];
                if (m.Modifier.Target != target || m.Modifier.Op != ModOp.Multiply) continue;
                for (int k = 0; k < m.Scale; k++) v = Fixed.Clamp(Fixed.FloorDiv(v * m.Modifier.Amount, Fixed.One));
            }
        if (v > most) v = most;
        if (v < least) v = least;
        return Fixed.Clamp(v);
    }

    internal static long ValueOf(Stat s)
    {
        long v = Math.Clamp(Compute(s.Base, s.Mods, ModTarget.Value), s.Min, s.Max);
        return s.IsPool && v < s.Floor ? s.Floor : v;
    }

    internal static long RateOf(Stat s) => s.IsPool ? Compute(s.BaseRate, s.Mods, ModTarget.Rate) : 0;

    private void Recompute(Stat s, bool quiet = false)
    {
        s.Rate = RateOf(s);
        long old = s.Value, now = ValueOf(s);
        if (old == now) return;
        s.Value = now;
        if (!s.IsPool)
        {
            s.Current = now;
            if (!quiet && ValueChanged != null) _kit.Post(new(RulesKit.Ev.ValueChanged, s, null, null, null, old, now, 0));
            return;
        }
        long content = s.Current;
        switch (s.OnCapacityChange)
        {
            case CapacityChange.Shift:
                content = Fixed.Clamp((Int128)content + now - old);
                break;
            case CapacityChange.Scale:
                Int128 room = (Int128)old - s.Floor;
                if (room > 0) content = (long)(s.Floor + Fixed.FloorDiv(((Int128)content - s.Floor) * ((Int128)now - s.Floor), room));
                break;
        }
        if (quiet)
        {
            s.Current = Math.Clamp(content, s.Floor, now);
            return;
        }
        // Capacity and content change together; only then is anybody told.
        if (ValueChanged != null) _kit.Post(new(RulesKit.Ev.ValueChanged, s, null, null, null, old, now, 0));
        SetCurrent(s, content);
    }

    private long SetCurrent(Stat s, long now)
    {
        now = now < s.Floor ? s.Floor : now > s.Value ? s.Value : now;
        long old = s.Current;
        if (old == now) return 0;
        s.Current = now;
        if (Changed != null) _kit.Post(new(RulesKit.Ev.Changed, s, null, null, null, old, now, 0));
        var levels = s.Levels;
        if (levels.Count > 0 && ThresholdCrossed != null)
        {
            if (now > old)
            {
                for (int i = 0; i < levels.Count; i++)
                    if (old < levels[i] && levels[i] <= now) _kit.Post(new(RulesKit.Ev.Threshold, s, null, null, null, levels[i], 0, 1));
            }
            else
            {
                for (int i = levels.Count - 1; i >= 0; i--)
                    if (now < levels[i] && levels[i] <= old) _kit.Post(new(RulesKit.Ev.Threshold, s, null, null, null, levels[i], 0, 0));
            }
        }
        if (now == s.Floor) { if (Depleted != null) _kit.Post(new(RulesKit.Ev.Depleted, s, null, null, null, 0, 0, 0)); }
        else if (old == s.Floor && Restored != null) _kit.Post(new(RulesKit.Ev.Restored, s, null, null, null, 0, 0, 0));
        if (now == s.Value && now > old && Filled != null) _kit.Post(new(RulesKit.Ev.Filled, s, null, null, null, 0, 0, 0));
        return now - old;
    }

    internal void Raise(in RulesKit.Pending e)
    {
        var s = e.Stat!;
        switch (e.Kind)
        {
            case RulesKit.Ev.Changed: Changed?.Invoke(s, e.A, e.B); break;
            case RulesKit.Ev.ValueChanged: ValueChanged?.Invoke(s, e.A, e.B); break;
            case RulesKit.Ev.Depleted: Depleted?.Invoke(s); break;
            case RulesKit.Ev.Restored: Restored?.Invoke(s); break;
            case RulesKit.Ev.Filled: Filled?.Invoke(s); break;
            case RulesKit.Ev.Threshold: ThresholdCrossed?.Invoke(s, e.A, e.Flag == 1); break;
        }
    }

    /// <summary>One tick of the rules clock: every pool with a rate gains or loses its sixtieth. No handler runs in here.</summary>
    internal void Tick()
    {
        var all = _all;
        for (int i = 0; i < all.Count; i++)
        {
            var s = all[i];
            long rate = s.Rate;
            if (rate == 0 || s.Gone) continue;
            if (rate > 0 ? s.Current >= s.Value : s.Current <= s.Floor)
            {
                s.Carry = 0; // nothing builds up against a limit
                continue;
            }
            long carry = s.Carry + rate, whole = carry / RulesKit.TicksPerSecond;
            s.Carry = carry - whole * RulesKit.TicksPerSecond;
            if (whole != 0) SetCurrent(s, Fixed.Clamp((Int128)s.Current + whole));
        }
    }

    private static Stat Live(Stat s) => s.Gone ? throw new InvalidOperationException($"The stat '{s.Name}' no longer exists") : s;
    private static Stat Pool(Stat s) => Live(s).IsPool ? s : throw new InvalidOperationException($"'{s.Name}' is an attribute, not a pool");

    // ---- saving ----

    internal void Save(BinaryWriter w)
    {
        int count = 0;
        foreach (var s in _all) if (!s.Gone) count++;
        w.Write(count);
        foreach (var s in _all)
        {
            if (s.Gone) continue;
            w.Write((byte)s.Owner.Kind); w.Write(s.Owner.Id); w.Write(s.Name);
            w.Write(s.IsPool); w.Write((byte)s.OnCapacityChange);
            w.Write(s.Base); w.Write(s.Min); w.Write(s.Max); w.Write(s.Floor);
            w.Write(s.Current); w.Write(s.BaseRate); w.Write(s.Carry);
            w.Write(s.Levels.Count);
            foreach (long level in s.Levels) w.Write(level);
            w.Write(s.Mods.Count);
            foreach (var m in s.Mods)
            {
                w.Write(m.Id); w.Write(m.Source);
                w.Write((byte)m.Modifier.Target); w.Write((byte)m.Modifier.Op); w.Write(m.Modifier.Amount); w.Write(m.Modifier.Priority);
                w.Write(m.EffectId); w.Write(m.Scale);
            }
        }
    }

    /// <summary>Reads and checks the stats of a block into new objects; touches nothing.</summary>
    internal static List<Stat> Read(BinaryReader r, long nextId, HashSet<long> ids)
    {
        int count = RulesKit.ReadCount(r, 60);
        var list = new List<Stat>(count);
        var seen = new HashSet<(RuleOwner, string)>();
        for (int i = 0; i < count; i++)
        {
            var s = new Stat { Owner = RulesKit.ReadOwner(r), Name = RulesKit.ReadName(r), IsPool = r.ReadBoolean() };
            byte mode = r.ReadByte();
            if (mode > (byte)CapacityChange.Scale) throw new InvalidDataException("Unknown capacity rule");
            s.OnCapacityChange = (CapacityChange)mode;
            s.Base = RulesKit.ReadAmount(r); s.Min = RulesKit.ReadAmount(r); s.Max = RulesKit.ReadAmount(r); s.Floor = RulesKit.ReadAmount(r);
            s.Current = RulesKit.ReadAmount(r); s.BaseRate = RulesKit.ReadAmount(r); s.Carry = r.ReadInt64();
            if (s.Min > s.Max || Math.Abs(s.Carry) >= RulesKit.TicksPerSecond) throw new InvalidDataException("Stat limits are damaged");
            if (!seen.Add((s.Owner, s.Name))) throw new InvalidDataException($"Stat '{s.Name}' appears twice");
            int levels = RulesKit.ReadCount(r, 8);
            for (int k = 0; k < levels; k++)
            {
                long level = RulesKit.ReadAmount(r);
                if (k > 0 && level <= s.Levels[k - 1]) throw new InvalidDataException("Thresholds are out of order");
                s.Levels.Add(level);
            }
            int mods = RulesKit.ReadCount(r, 36);
            for (int k = 0; k < mods; k++)
            {
                var m = new StatModifier { Id = r.ReadInt64(), Source = RulesKit.ReadName(r) };
                byte target = r.ReadByte(), op = r.ReadByte();
                long amount = r.ReadInt64();
                int priority = r.ReadInt32();
                if (target > (byte)ModTarget.Rate || op > (byte)ModOp.AtLeast) throw new InvalidDataException("Unknown modifier");
                m.Modifier = new Modifier((ModTarget)target, (ModOp)op, amount, priority);
                m.EffectId = r.ReadInt64(); m.Scale = r.ReadInt32();
                if (!m.Modifier.Valid || m.Id <= 0 || m.Id >= nextId || !ids.Add(m.Id) || m.EffectId < 0 || m.EffectId >= nextId
                    || m.Scale < 1 || m.Scale > Effects.MaxStacksLimit || (m.EffectId == 0 && m.Scale != 1)
                    || (m.Modifier.Target == ModTarget.Rate && !s.IsPool))
                    throw new InvalidDataException("A modifier is damaged");
                if (k > 0 && m.Id <= s.Mods[k - 1].Id) throw new InvalidDataException("Modifiers are out of order");
                s.Mods.Add(m);
            }
            s.Value = ValueOf(s);
            s.Rate = RateOf(s);
            if (s.IsPool)
            {
                if (s.Min != s.Floor || s.Current < s.Floor || s.Current > s.Value) throw new InvalidDataException($"Pool '{s.Name}' holds an impossible amount");
            }
            else if (s.Current != s.Value || s.Floor != 0 || s.BaseRate != 0 || s.Carry != 0 || levels != 0 || mode != 0)
                throw new InvalidDataException($"Attribute '{s.Name}' is damaged");
            list.Add(s);
        }
        return list;
    }

    /// <summary>A stat that is gone, for an event about it that is still to be delivered.</summary>
    internal static Stat Detached(RuleOwner owner, string name) => new() { Owner = owner, Name = name, Gone = true };

    /// <summary>A load begins: no stats. Those there were are remembered until the file's block, if it has one, is put in place.</summary>
    internal void Reset()
    {
        _beforeLoad.Clear();
        foreach (var s in _all)
        {
            _beforeLoad[(s.Owner, s.Name)] = s;
            s.Drop();
        }
        _all = new List<Stat>();
        _byKey.Clear();
    }

    /// <summary>Puts read stats in place. Objects a game already holds for the same owner and name stay valid.</summary>
    internal void Commit(List<Stat> read)
    {
        var fresh = new List<Stat>(read.Count);
        foreach (var (key, stat) in _byKey) _beforeLoad[key] = stat;
        _byKey.Clear();
        foreach (var s in read)
        {
            var key = (s.Owner, s.Name);
            var keep = s;
            if (_beforeLoad.Remove(key, out var existing))
            {
                existing.CopyFrom(s);
                keep = existing;
            }
            fresh.Add(keep);
            _byKey[key] = keep;
        }
        foreach (var gone in _beforeLoad.Values) gone.Drop();
        _beforeLoad.Clear();
        _all = fresh;
    }
}
