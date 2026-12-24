namespace Sim.Scenarios;

public enum StateKind : byte { Flag, Counter, Text }

/// <summary>
/// A game's named state: flags (true or false), counters (whole numbers) and text values,
/// plus tags on agents. Every change raises an event that triggers can listen for, and
/// all of it is saved. A name belongs to one kind only.
/// </summary>
public sealed class StateStore
{
    private readonly Scenario _s;
    private readonly Dictionary<string, bool> _flags = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _counters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<int>> _tags = new(StringComparer.Ordinal);
    // What was declared, in order, with the starting values: the definition side, for writing data back.
    private readonly List<(string Name, StateKind Kind)> _declared = new();
    private readonly Dictionary<string, (StateKind Kind, long Number, string Text)> _initial = new(StringComparer.Ordinal);
    // Values a loaded save held that nothing has declared (yet).
    private readonly HashSet<string> _fromSave = new(StringComparer.Ordinal);

    internal StateStore(Scenario s) => _s = s;

    internal void Tell(in ScenarioEvent e)
    {
        // Every listener hears it, also when one before it throws; one that loads a file is the last to hear it.
        int epoch = _s.Epoch;
        if (e.Kind == ScenarioEventKind.Flag)
            foreach (var hear in Delegate.EnumerateInvocationList(FlagChanged))
            {
                try { hear(e.Name, e.Value != 0); }
                catch (Exception x) { _s.Caught(x); }
                if (epoch != _s.Epoch) return;
            }
        else if (e.Kind == ScenarioEventKind.Counter)
            foreach (var hear in Delegate.EnumerateInvocationList(CounterChanged))
            {
                try { hear(e.Name, e.Value, e.Old); }
                catch (Exception x) { _s.Caught(x); }
                if (epoch != _s.Epoch) return;
            }
        else
            foreach (var hear in Delegate.EnumerateInvocationList(TextChanged))
            {
                try { hear(e.Name, e.Text ?? ""); }
                catch (Exception x) { _s.Caught(x); }
                if (epoch != _s.Epoch) return;
            }
    }

    /// <summary>Every declared value back to its starting value, no tags, and nothing a load brought. Raises nothing.</summary>
    internal void Reset()
    {
        foreach (var name in _fromSave)
        {
            _initial.Remove(name);
            _flags.Remove(name);
            _counters.Remove(name);
            _texts.Remove(name);
        }
        _fromSave.Clear();
        foreach (var (name, kind) in _declared)
        {
            var d = _initial[name];
            if (kind == StateKind.Flag) _flags[name] = d.Number != 0;
            else if (kind == StateKind.Counter) _counters[name] = d.Number;
            else _texts[name] = d.Text;
        }
        _tags.Clear();
    }

    public event Action<string, bool>? FlagChanged;
    /// <summary>Name, new value, old value.</summary>
    public event Action<string, long, long>? CounterChanged;
    public event Action<string, string>? TextChanged;

    public IReadOnlyDictionary<string, bool> Flags => _flags;
    public IReadOnlyDictionary<string, long> Counters => _counters;
    public IReadOnlyDictionary<string, string> Texts => _texts;
    /// <summary>Every name with its kind, in the order declared.</summary>
    public IReadOnlyList<(string Name, StateKind Kind)> Declared => _declared;

    public bool HasFlag(string name) => _flags.ContainsKey(name);
    public bool HasCounter(string name) => _counters.ContainsKey(name);
    public bool HasText(string name) => _texts.ContainsKey(name);
    /// <summary>The kind of a declared value; null for a name nobody declared (also one only a loaded save knows).</summary>
    public StateKind? KindOf(string name) => !_fromSave.Contains(name) && _initial.TryGetValue(name, out var d) ? d.Kind : null;
    /// <summary>Is the name a declared value of that kind? Rules may only refer to those.</summary>
    internal bool IsDeclared(string name, StateKind kind) => KindOf(name) == kind;

    private void Declare(string name, StateKind kind, long number, string text)
    {
        if (Scenario.NameProblem(name, "state value") is { } problem) throw new ArgumentException(problem, nameof(name));
        if (ConditionParser.IsReserved(name)) throw new ArgumentException($"'{name}' is a built-in name of conditions and cannot name a state value", nameof(name));
        if (_initial.TryGetValue(name, out var old))
        {
            if (old.Kind != kind)
            {
                if (!_fromSave.Remove(name)) throw new ArgumentException($"'{name}' is already a {old.Kind.ToString().ToLowerInvariant()}", nameof(name));
                // Only a loaded save knew the name, and as something else: the declaration counts.
                _flags.Remove(name); _counters.Remove(name); _texts.Remove(name);
                _initial.Remove(name);
                _s.NoteMismatch($"state '{name}' is a {kind.ToString().ToLowerInvariant()} here but a {old.Kind.ToString().ToLowerInvariant()} in the save; set to its starting value");
                Declare(name, kind, number, text);
                return;
            }
            if (!_fromSave.Remove(name)) return;
            // A loaded save brought the value; now it gets its declaration and keeps the value.
            _initial[name] = (kind, number, text);
            _declared.Add((name, kind));
            return;
        }
        _initial[name] = (kind, number, text);
        _declared.Add((name, kind));
        if (kind == StateKind.Flag) _flags[name] = number != 0;
        else if (kind == StateKind.Counter) _counters[name] = number;
        else _texts[name] = text;
    }

    /// <summary>Declares a flag with its starting value. Declaring it again changes nothing.</summary>
    public void DefineFlag(string name, bool initial = false) => Declare(name, StateKind.Flag, initial ? 1 : 0, "");
    public void DefineCounter(string name, long initial = 0) => Declare(name, StateKind.Counter, initial, "");
    public void DefineText(string name, string initial = "") => Declare(name, StateKind.Text, 0, initial);

    internal (long Number, string Text) InitialOf(string name) => (_initial[name].Number, _initial[name].Text);

    /// <summary>A flag's value; false if there is no such flag.</summary>
    public bool Flag(string name) => _flags.TryGetValue(name, out bool v) && v;
    /// <summary>A counter's value; 0 if there is no such counter.</summary>
    public long Counter(string name) => _counters.TryGetValue(name, out long v) ? v : 0;
    /// <summary>A text value; empty if there is none of that name.</summary>
    public string Text(string name) => _texts.TryGetValue(name, out var v) ? v : "";

    /// <summary>Sets a flag, declaring it if need be. Returns whether it changed.</summary>
    public bool SetFlag(string name, bool value)
    {
        if (!_flags.TryGetValue(name, out bool old)) { DefineFlag(name); old = false; }
        if (old == value) return false;
        _flags[name] = value;
        _s.Post(new ScenarioEvent(ScenarioEventKind.Flag, name, _s.Current.Agent, value ? 1 : 0, old ? 1 : 0));
        return true;
    }

    public bool SetCounter(string name, long value)
    {
        if (!_counters.TryGetValue(name, out long old)) { DefineCounter(name); old = 0; }
        if (old == value) return false;
        _counters[name] = value;
        _s.Post(new ScenarioEvent(ScenarioEventKind.Counter, name, _s.Current.Agent, value, old));
        return true;
    }

    /// <summary>Adds to a counter (declaring it if need be) and returns the new value.</summary>
    public long Add(string name, long delta)
    {
        long value = Counter(name) + delta;
        SetCounter(name, value);
        return value;
    }

    public bool SetText(string name, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!_texts.TryGetValue(name, out var old)) { DefineText(name); old = ""; }
        if (old == value) return false;
        _texts[name] = value;
        _s.Post(new ScenarioEvent(ScenarioEventKind.Text, name, _s.Current.Agent, Text: value));
        return true;
    }

    // ---- tags ----

    /// <summary>Gives an agent a tag ("party", "caught"). Returns whether it was new; false also for an agent that has left the simulation.</summary>
    public bool Tag(Agent agent, string tag) => !agent.Gone && SetTag(agent.Id, tag, true);
    public bool Untag(Agent agent, string tag) => SetTag(agent.Id, tag, false);

    internal bool SetTag(int agent, string tag, bool on)
    {
        if (Scenario.BuiltInTagProblem(tag) is { } builtIn) throw new ArgumentException(builtIn, nameof(tag));
        if (Scenario.NameProblem(tag, "tag") is { } problem) throw new ArgumentException(problem, nameof(tag));
        if (on)
        {
            if (!_tags.TryGetValue(tag, out var set)) _tags[tag] = set = new HashSet<int>();
            if (!set.Add(agent)) return false;
        }
        else if (!_tags.TryGetValue(tag, out var set) || !set.Remove(agent)) return false;
        _s.Post(new ScenarioEvent(ScenarioEventKind.Tag, tag, agent, on ? 1 : 0, on ? 0 : 1));
        return true;
    }

    internal void Forget(int agent)
    {
        foreach (var set in _tags.Values) set.Remove(agent);
    }

    internal bool IsTagged(int agent, string tag) => _tags.TryGetValue(tag, out var set) && set.Contains(agent);

    /// <summary>How many agents carry all of the tags ("team:N" counts as a tag).</summary>
    public int CountTagged(params string[] tags)
    {
        int n = 0;
        var agents = _s.Sim.Agents;
        for (int i = 0; i < agents.Count; i++)
            if (HasAll(agents[i], tags)) n++;
        return n;
    }

    internal bool HasAll(Agent agent, string[] tags, int from = 0)
    {
        for (int t = from; t < tags.Length; t++)
            if (!_s.HasTag(agent, tags[t])) return false;
        return true;
    }

    // ---- saving ----

    internal void Write(BinaryWriter w)
    {
        var names = new List<string>(_initial.Keys);
        names.Sort(StringComparer.Ordinal);
        w.Write(names.Count);
        foreach (var name in names)
        {
            var kind = _initial[name].Kind;
            w.Write(name);
            w.Write((byte)kind);
            if (kind == StateKind.Flag) w.Write(_flags[name]);
            else if (kind == StateKind.Counter) w.Write(_counters[name]);
            else w.Write(_texts[name]);
        }
        var tags = _tags.Where(t => t.Value.Count > 0).Select(t => t.Key).ToList();
        tags.Sort(StringComparer.Ordinal);
        w.Write(tags.Count);
        foreach (var tag in tags)
        {
            var ids = _tags[tag].ToList();
            ids.Sort();
            w.Write(tag);
            w.Write(ids.Count);
            foreach (int id in ids) w.Write(id);
        }
    }

    /// <summary>Puts saved values in place without raising events. Values the save does not hold go back to their starting value.</summary>
    internal void Restore(List<(string Name, StateKind Kind, long Number, string Text)> values, List<(string Tag, int[] Ids)> tags, List<string> mismatches)
    {
        // What an earlier load brought and nobody declared goes with that load.
        foreach (var name in _fromSave)
        {
            _initial.Remove(name);
            _flags.Remove(name);
            _counters.Remove(name);
            _texts.Remove(name);
        }
        _fromSave.Clear();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, kind, number, text) in values)
        {
            seen.Add(name);
            if (_initial.TryGetValue(name, out var d) && d.Kind != kind)
            {
                mismatches.Add($"state '{name}' is a {d.Kind.ToString().ToLowerInvariant()} here but a {kind.ToString().ToLowerInvariant()} in the save; kept at its starting value");
                continue;
            }
            if (!_initial.ContainsKey(name))
            {
                _initial[name] = (kind, 0, "");
                _fromSave.Add(name);
            }
            if (kind == StateKind.Flag) _flags[name] = number != 0;
            else if (kind == StateKind.Counter) _counters[name] = number;
            else _texts[name] = text;
        }
        foreach (var (name, kind) in _declared)
        {
            if (seen.Contains(name)) continue;
            var d = _initial[name];
            if (kind == StateKind.Flag) _flags[name] = d.Number != 0;
            else if (kind == StateKind.Counter) _counters[name] = d.Number;
            else _texts[name] = d.Text;
            mismatches.Add($"state '{name}' is not in the save; set to its starting value");
        }
        _tags.Clear();
        foreach (var (tag, ids) in tags)
        {
            // A file from before the tag was built in: who is present is the simulation's to say.
            if (tag == Scenario.PresentTag)
            {
                mismatches.Add($"the save holds a tag '{tag}' of the game's own for {ids.Length} agent(s); that tag now follows who is taken out, and what the save said is dropped");
                continue;
            }
            _tags[tag] = new HashSet<int>(ids);
        }
    }
}
