using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Sim.Scenarios;

/// <summary>A scenario description that cannot be used. <see cref="Errors"/> lists everything found wrong, each with where it is.</summary>
public sealed class ScenarioDataException(IReadOnlyList<string> errors)
    : Exception(errors.Count == 1 ? errors[0] : $"{errors.Count} problems in the scenario description:\n  " + string.Join("\n  ", errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

public sealed partial class Scenario
{
    /// <summary>
    /// Adds what a description in JSON defines: clock settings, flags, counters, texts,
    /// probes, timers, stages, objectives and triggers (the format is described in
    /// DESIGN.md). Zones it names must exist in the world, and actions, conditions and
    /// cell tests it calls must be registered. Everything is checked first; if anything is
    /// wrong, nothing is added and a <see cref="ScenarioDataException"/> lists every fault.
    /// What it adds are the same objects code would add.
    /// </summary>
    public void LoadJson(string json) => new ScenarioReader(this).Load(json);

    /// <summary>
    /// Writes every definition of this scenario, however it was made, in the form <see cref="LoadJson"/> reads. Not the state of play: that is in the save.
    /// Nor the forces, nerves, kinds and watches the game made in code: it makes them again before it reads what was written.
    /// </summary>
    public string ToJson() => ScenarioWriter.Write(this);

    // As the files said them.
    internal readonly List<Force> OwnForces = new();
    internal readonly List<Rules.NerveProfile> OwnNerves = new();
    internal readonly List<AgentKind> OwnKinds = new();
}

internal sealed partial class ScenarioReader(Scenario s)
{
    private readonly List<string> _errors = new();
    private readonly NameScope _scope = new(s);
    private readonly Dictionary<string, StateKind> _kinds = new(StringComparer.Ordinal);
    private INames Names => _scope;

    private void Err(string where, string message) => _errors.Add($"{where}: {message}");

    private static string Kind(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Object => "an object",
        JsonValueKind.Array => "a list",
        JsonValueKind.String => "a text",
        JsonValueKind.Number => "a number",
        JsonValueKind.True or JsonValueKind.False => "true/false",
        _ => "null",
    };

    private bool IsObject(JsonElement e, string where, params string[] allowed)
    {
        if (e.ValueKind != JsonValueKind.Object)
        {
            Err(where, $"must be an object, not {Kind(e)}");
            return false;
        }
        int index = 0;
        foreach (var p in e.EnumerateObject())
        {
            if (Array.IndexOf(allowed, p.Name) < 0)
                Err(where, $"unknown entry '{p.Name}' (known: {string.Join(", ", allowed)})");
            // The same entry again would quietly replace the first.
            int before = 0;
            foreach (var q in e.EnumerateObject())
            {
                if (before++ >= index) break;
                if (q.NameEquals(p.Name)) { Err(where, $"'{p.Name}' is written twice"); break; }
            }
            index++;
        }
        return true;
    }

    private string? Str(JsonElement obj, string key, string where, bool required = false)
    {
        if (!obj.TryGetProperty(key, out var v))
        {
            if (required) Err(where, $"'{key}' is missing");
            return null;
        }
        if (v.ValueKind == JsonValueKind.String) return v.GetString();
        Err(where, $"'{key}' must be a text, not {Kind(v)}");
        return null;
    }

    private long? Int(JsonElement obj, string key, string where)
    {
        if (!obj.TryGetProperty(key, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n)) return n;
        Err(where, $"'{key}' must be a whole number, not {(v.ValueKind == JsonValueKind.Number ? "a fraction" : Kind(v))}");
        return null;
    }

    private bool? Bool(JsonElement obj, string key, string where)
    {
        if (!obj.TryGetProperty(key, out var v)) return null;
        if (v.ValueKind is JsonValueKind.True or JsonValueKind.False) return v.GetBoolean();
        Err(where, $"'{key}' must be true or false, not {Kind(v)}");
        return null;
    }

    /// <summary>A length of time: a number of seconds or a text such as "30s", "5m", "00:20".</summary>
    private long? Duration(JsonElement obj, string key, string where)
    {
        if (!obj.TryGetProperty(key, out var v)) return null;
        string? text = v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : null;
        if (text != null && ScenarioClock.TryParseDuration(text, out long ticks))
        {
            if (ticks <= ScenarioClock.MaxDuration) return ticks;
            Err(where, $"'{key}' is longer than any game (the most is {ScenarioClock.MaxDuration / (3600L * ScenarioClock.TicksPerSecond)}h)");
            return null;
        }
        Err(where, $"'{key}' must be a length of time such as 30, \"30s\", \"5m\" or \"00:20\" (a whole number of 1/60 s)");
        return null;
    }

    /// <summary>A time of day in clock seconds.</summary>
    private long? Time(JsonElement obj, string key, string where)
    {
        if (!obj.TryGetProperty(key, out var v)) return null;
        if (v.ValueKind == JsonValueKind.String && ScenarioClock.TryParseTime(v.GetString()!, out long seconds)) return seconds;
        Err(where, $"'{key}' must be a time of day such as \"07:30\"");
        return null;
    }

    private Condition? Cond(JsonElement obj, string key, string where)
    {
        if (Str(obj, key, where) is not { } text) return null;
        try { return Condition.Parse(text, Names); }
        catch (FormatException ex)
        {
            Err($"{where}.{key}", ex.Message);
            return null;
        }
    }

    private static string Item(string section, int index, JsonElement e) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
            ? $"{section}[{index}] '{n.GetString()}'" : $"{section}[{index}]";

    private IEnumerable<(JsonElement Element, string Where)> Items(JsonElement root, string section)
    {
        if (!root.TryGetProperty(section, out var list)) yield break;
        if (list.ValueKind != JsonValueKind.Array)
        {
            Err(section, $"must be a list, not {Kind(list)}");
            yield break;
        }
        int i = 0;
        foreach (var e in list.EnumerateArray()) yield return (e, Item(section, i++, e));
    }

    /// <summary>Notes a name of a section before anything is built, so that every part of the file can refer to every other.</summary>
    private void Declare(JsonElement root, string section, NameKind kind, string what)
    {
        foreach (var (e, where) in Items(root, section))
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("name", out var n) || n.ValueKind != JsonValueKind.String) continue;
            string name = n.GetString()!;
            if (name.Length == 0) continue;
            if (Names.Has(kind, name) || !_scope.Add(kind, name)) Err(where, $"there is already a {what} named '{name}'");
        }
    }

    public void Load(string json)
    {
        try { Read(json); }
        catch (InvalidOperationException)
        {
            // (The JSON reader's way of saying that a text holds half a character.)
            throw new ScenarioDataException(["a name or text in the description is not proper text (half of a two-part character)"]);
        }
    }

    private void Read(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException ex)
        {
            throw new ScenarioDataException([$"line {ex.LineNumber + 1}, column {ex.BytePositionInLine + 1}: not valid JSON: {ex.Message}"]);
        }
        using (doc)
        {
            var root = doc.RootElement;
            if (!IsObject(root, "the description", "forces", "nerves", "kinds", "clock", "flags", "counters", "texts", "probes", "watches", "timers", "stages", "objectives", "autoResolve", "traps", "triggers"))
                throw new ScenarioDataException(_errors);

            // Names first.
            Declare(root, "forces", NameKind.Force, "force");
            DeclareNerves(root);
            Declare(root, "kinds", NameKind.Kind, "kind");
            var values = new List<(string Name, StateKind Kind, long Number, string Text)>();
            ReadValues(root, "flags", StateKind.Flag, values);
            ReadValues(root, "counters", StateKind.Counter, values);
            ReadValues(root, "texts", StateKind.Text, values);
            Declare(root, "probes", NameKind.Probe, "probe");
            DeclareWatches(root);
            Declare(root, "timers", NameKind.Timer, "timer");
            Declare(root, "stages", NameKind.Stage, "stage");
            Declare(root, "objectives", NameKind.Objective, "objective");
            Declare(root, "triggers", NameKind.Trigger, "trigger");
            DeclareTraps(root);

            // Then the things themselves.
            var forces = new List<Force>();
            foreach (var (e, where) in Items(root, "forces")) if (ReadForceKind(e, where) is { } f) forces.Add(f);
            var nerves = new List<Rules.NerveProfile>();
            foreach (var (e, where) in Items(root, "nerves")) if (ReadNerves(e, where) is { } n) nerves.Add(n);
            foreach (var (e, where) in Items(root, "kinds")) if (ReadKind(e, where) is { } k) _people.Add(k);
            var clock = ReadClock(root);
            var probes = new List<Probe>();
            foreach (var (e, where) in Items(root, "probes")) if (ReadProbe(e, where) is { } p) probes.Add(p);
            var watches = new List<SightWatchDef>();
            foreach (var (e, where) in Items(root, "watches")) if (ReadWatch(e, where) is { } w) watches.Add(w);
            var timers = new List<ScenarioTimer>();
            foreach (var (e, where) in Items(root, "timers")) if (ReadTimer(e, where, clock.DaySeconds) is { } t) timers.Add(t);
            var stages = new List<Stage>();
            foreach (var (e, where) in Items(root, "stages")) if (ReadStage(e, where) is { } st) stages.Add(st);
            var objectives = new List<Objective>();
            foreach (var (e, where) in Items(root, "objectives")) if (ReadObjective(e, where) is { } o) objectives.Add(o);
            var triggers = new List<Trigger>();
            foreach (var (e, where) in Items(root, "triggers")) if (ReadTrigger(e, where) is { } tr) triggers.Add(tr);
            var traps = new List<TrapDef>();
            foreach (var (e, where) in Items(root, "traps"))
            {
                if (ScenarioTraps.Read(e, where, s.Sim.World, Err) is not { } trap) continue;
                // (One that is there already stays as it is, see Scenario.PutOwnTraps.)
                if (s.Sim.TrapNamed(trap.Name) == null && TrapText.Clash(trap, traps.Concat(s.Sim.TrapsIfAny?.All.Select(t => t.Def) ?? [])) is { } clash) Err(where, clash);
                if (s.Sim.TrapNamed(trap.Name) == null && TrapSim.TakesFromMover(s.Sim, trap) is { } taken) Err(where, taken);
                traps.Add(trap);
            }
            bool? autoResolve = Bool(root, "autoResolve", "the description");

            if (_errors.Count > 0) throw new ScenarioDataException(_errors);

            // Everything checked out: add it. Nothing below can fail.
            foreach (var f in forces) s.Sim.Forces.Register(f);
            foreach (var n in nerves) s.Sim.NervesOfFiles!.Register(n);
            foreach (var k in _people) s.Sim.Kinds.Define(k);
            s.OwnForces.AddRange(forces);
            s.OwnNerves.AddRange(nerves);
            s.OwnKinds.AddRange(_people);
            if (s.LoadPending)
            {
                // Rules set up after a load: where the clock stands and how fast it runs is the save's
                // business. What is written here is what a new game starts with.
                s.Clock.Declare(clock.Rate, clock.HasDayLength ? clock.DaySeconds : null, clock.Day, clock.Time);
            }
            else
            {
                if (clock.Rate is { } rate) s.Clock.SetRate(rate.Num, rate.Den);
                if (clock.HasDayLength) s.Clock.SetDayLength(clock.DaySeconds);
                if (clock.Day != null || clock.Time != null) s.Clock.SetTime((int)(clock.Day ?? s.Clock.Day), clock.Time ?? s.Clock.TimeOfDay);
            }
            foreach (var (name, kind, number, text) in values)
            {
                if (kind == StateKind.Flag) s.State.DefineFlag(name, number != 0);
                else if (kind == StateKind.Counter) s.State.DefineCounter(name, number);
                else s.State.DefineText(name, text);
            }
            foreach (var p in probes) s.Probes.Add(p);
            foreach (var w in watches) s.Sim.Sight.WatchForRules(w, s.LoadPending);
            foreach (var t in timers) s.Timers.Add(t);
            foreach (var st in stages) s.Objectives.AddStage(st);
            foreach (var o in objectives) s.Objectives.AddChecked(o);
            foreach (var tr in triggers) s.Triggers.AddChecked(tr);
            if (autoResolve is { } auto) s.Objectives.AutoResolve = auto;
            s.AddTraps(traps);
        }
    }

    private void DeclareTraps(JsonElement root)
    {
        foreach (var (e, where) in Items(root, "traps"))
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("name", out var n) || n.ValueKind != JsonValueKind.String) continue;
            // (Rules set up after a load find the save's traps there already.)
            string name = n.GetString()!;
            if (!_scope.Add(NameKind.Trap, name) || s.IsOwnTrap(name) || (!s.LoadPending && s.Sim.TrapNamed(name) != null)) Err(where, $"there is already a trap named '{name}'");
        }
    }

    private void ReadValues(JsonElement root, string section, StateKind kind, List<(string, StateKind, long, string)> into)
    {
        if (!root.TryGetProperty(section, out var obj)) return;
        if (obj.ValueKind != JsonValueKind.Object)
        {
            Err(section, $"must be an object of names and starting values, not {Kind(obj)}");
            return;
        }
        foreach (var p in obj.EnumerateObject())
        {
            string where = $"{section}.{p.Name}";
            if (p.Name.Length == 0) { Err(where, "a name is missing"); continue; }
            if (Scenario.NameProblem(p.Name, "state value") is { } problem) { Err(section, problem); continue; }
            if (ConditionParser.IsReserved(p.Name)) { Err(where, $"'{p.Name}' is a built-in name of conditions; choose another"); continue; }
            var existing = s.State.KindOf(p.Name) ?? (_kinds.TryGetValue(p.Name, out var k) ? k : null);
            if (existing != null && (existing != kind || _kinds.ContainsKey(p.Name)))
            {
                Err(where, $"'{p.Name}' is already a {existing.ToString()!.ToLowerInvariant()}");
                continue;
            }
            var v = p.Value;
            switch (kind)
            {
                case StateKind.Flag when v.ValueKind is JsonValueKind.True or JsonValueKind.False: into.Add((p.Name, kind, v.GetBoolean() ? 1 : 0, "")); break;
                case StateKind.Counter when v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n): into.Add((p.Name, kind, n, "")); break;
                case StateKind.Text when v.ValueKind == JsonValueKind.String: into.Add((p.Name, kind, 0, v.GetString()!)); break;
                default:
                    Err(where, kind switch
                    {
                        StateKind.Flag => $"a flag starts as true or false, not {Kind(v)}",
                        StateKind.Counter => $"a counter starts as a whole number, not {Kind(v)}",
                        _ => $"a text starts as a text, not {Kind(v)}",
                    });
                    continue;
            }
            _kinds[p.Name] = kind;
            _scope.Add(kind == StateKind.Flag ? NameKind.Flag : kind == StateKind.Counter ? NameKind.Counter : NameKind.Text, p.Name);
        }
    }

    private sealed class ClockData
    {
        public (int Num, int Den)? Rate;
        public long DaySeconds;
        public bool HasDayLength;
        public long? Day, Time;
    }

    private ClockData ReadClock(JsonElement root)
    {
        // (After a load the clock is the save's; what is written here is then what a new game starts with.)
        var data = new ClockData { DaySeconds = s.LoadPending ? s.Clock.DeclaredDaySeconds : s.Clock.DaySeconds };
        if (!root.TryGetProperty("clock", out var c)) return data;
        const string where = "clock";
        if (!IsObject(c, where, "rate", "dayLength", "day", "time")) return data;
        if (c.TryGetProperty("rate", out var rate))
        {
            // Clock seconds per simulated second: a whole number, or "a/b" for an exact fraction.
            if (rate.ValueKind == JsonValueKind.Number && rate.TryGetInt32(out int whole) && whole >= 0) data.Rate = (whole, 1);
            else if (rate.ValueKind == JsonValueKind.String && rate.GetString()!.Split('/') is { Length: 2 } parts
                && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int num)
                && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int den) && den > 0) data.Rate = (num, den);
            else Err(where, "'rate' is clock seconds per simulated second: a whole number such as 48, or a fraction as text such as \"4/3\"");
        }
        if (Duration(c, "dayLength", where) is { } length)
        {
            if (length <= 0 || length % ScenarioClock.TicksPerSecond != 0) Err(where, "'dayLength' must be a positive number of whole seconds");
            else if (length / ScenarioClock.TicksPerSecond > ScenarioClock.MaxDaySeconds) Err(where, $"'dayLength' can be {ScenarioClock.MaxDaySeconds / 3600}h at most");
            else { data.DaySeconds = length / ScenarioClock.TicksPerSecond; data.HasDayLength = true; }
        }
        data.Day = Int(c, "day", where);
        if (data.Day < 1) { Err(where, "'day' starts at 1"); data.Day = null; }
        if (data.Day > ScenarioClock.MaxDay) { Err(where, $"'day' can be {ScenarioClock.MaxDay} at most"); data.Day = null; }
        data.Time = Time(c, "time", where);
        if (data.Time >= data.DaySeconds) { Err(where, "'time' is beyond the length of a day"); data.Time = null; }
        return data;
    }

    private Probe? ReadProbe(JsonElement e, string where)
    {
        if (!IsObject(e, where, "name", "zone", "test", "limit", "material")) return null;
        string? name = Str(e, "name", where, required: true), zone = Str(e, "zone", where, required: true), test = Str(e, "test", where, required: true);
        string? material = Str(e, "material", where);
        long limit = Int(e, "limit", where) ?? 0;
        if (name != null && Scenario.NameProblem(name, "probe") is { } problem) Err(where, problem);
        if (zone != null && !Names.Has(NameKind.Zone, zone)) Err($"{where}.zone", $"unknown zone '{zone}'");
        if (test != null && !Names.Has(NameKind.Evaluator, test))
            Err($"{where}.test", $"unknown cell test '{test}' (registered: {string.Join(", ", s.Probes.Evaluators)})");
        if (material != null && !s.Sim.World.Materials.TryId(material, out _)) Err($"{where}.material", $"unknown material '{material}'");
        if (string.IsNullOrEmpty(name) || zone == null || test == null) return null;
        return new Probe(name, zone, test) { Material = material, Limit = limit };
    }

    /// <summary>
    /// A watch may be there already: a file that was loaded before the rules were read has brought it.
    /// Otherwise a second one of a name would quietly replace the first.
    /// </summary>
    private void DeclareWatches(JsonElement root)
    {
        foreach (var (e, where) in Items(root, "watches"))
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("name", out var n) || n.ValueKind != JsonValueKind.String) continue;
            string name = n.GetString()!;
            if (name.Length == 0) continue;
            if (!s.LoadPending && s.Sim.SightIfAny?.Find(name) != null || !_scope.Add(NameKind.Watch, name)) Err(where, $"there is already a watch named '{name}'");
        }
    }

    /// <summary>{"name": "doll", "by": "party", "thing": "doll", "after": "2s"}: who looks (a tag or a list of them) at what.</summary>
    private SightWatchDef? ReadWatch(JsonElement e, string where)
    {
        if (!IsObject(e, where, "name", "by", "thing", "zone", "tagged", "cell", "after", "neverSeenCounts")) return null;
        string? name = Str(e, "name", where, required: true);
        var by = new List<string>();
        if (!e.TryGetProperty("by", out var who)) Err(where, "'by' is missing: a tag of those who look, or a list of tags");
        else if (who.ValueKind == JsonValueKind.String) by.Add(who.GetString()!);
        else if (who.ValueKind == JsonValueKind.Array && who.GetArrayLength() > 0 && who.EnumerateArray().All(x => x.ValueKind == JsonValueKind.String))
            by.AddRange(who.EnumerateArray().Select(x => x.GetString()!));
        else Err(where, "'by' must be a tag of those who look, or a list of tags");

        SightTarget? of = null;
        int targets = 0;
        foreach (var (key, kind) in new[] { ("thing", SightTargetKind.Named), ("zone", SightTargetKind.Zone), ("tagged", SightTargetKind.Tagged) })
        {
            if (!e.TryGetProperty(key, out _)) continue;
            targets++;
            if (Str(e, key, where) is not { } text) return null;
            if (Scenario.NameProblem(text, key) is { } bad) { Err(where, bad); return null; }
            if (kind == SightTargetKind.Zone && !Names.Has(NameKind.Zone, text)) { Err($"{where}.zone", $"unknown zone '{text}'"); return null; }
            of = SightTarget.Named(kind, text);
        }
        if (e.TryGetProperty("cell", out var cell))
        {
            targets++;
            var at = new int[3];
            if (cell.ValueKind != JsonValueKind.Array || cell.GetArrayLength() != 3
                || !Enumerable.Range(0, 3).All(i => cell[i].ValueKind == JsonValueKind.Number && cell[i].TryGetInt32(out at[i])))
            {
                Err(where, "'cell' must be three whole numbers, such as [4, 1, 7]");
                return null;
            }
            of = new Int3(at[0], at[1], at[2]);
        }
        if (targets != 1) { Err(where, "needs one of 'thing', 'zone', 'tagged' and 'cell': what is to be seen"); return null; }
        long after = Duration(e, "after", where) ?? 0;
        foreach (string tag in by)
            if (Scenario.NameProblem(tag, "tag") is { } bad) { Err(where, bad); return null; }
        if (name == null || of == null || by.Count == 0) return null;
        var def = new SightWatchDef(name, Viewers.Tagged(by.ToArray()), of.Value) { After = after, NeverSeenCounts = Bool(e, "neverSeenCounts", where) ?? false };
        if (SightSim.Problem(def) is { } problem) { Err(where, problem); return null; }
        return def;
    }

    private ScenarioTimer? ReadTimer(JsonElement e, string where, long daySeconds)
    {
        if (!IsObject(e, where, "name", "at", "after", "every", "until", "daily", "clock", "start")) return null;
        string? name = Str(e, "name", where, required: true);
        long? at = Time(e, "at", where), until = Time(e, "until", where);
        long? after = Duration(e, "after", where), every = Duration(e, "every", where);
        bool daily = Bool(e, "daily", where) ?? false, clock = Bool(e, "clock", where) ?? false;
        bool? start = Bool(e, "start", where);
        if (name == null) return null;
        bool hasAt = e.TryGetProperty("at", out _), hasAfter = e.TryGetProperty("after", out _);
        if (hasAt && hasAfter) Err(where, "give either 'at' (a time of day) or 'after' (a delay), not both");
        if (!hasAt && !hasAfter) Err(where, "needs 'at' (a time of day) or 'after' (a delay)");
        var t = new ScenarioTimer(name)
        {
            OnClock = clock || at != null,
            At = at * ScenarioClock.TicksPerSecond ?? -1,
            Until = until * ScenarioClock.TicksPerSecond ?? -1,
            Delay = after ?? 0,
            Every = every ?? 0,
            Daily = daily,
            AutoStart = start ?? at != null,
        };
        if (t.Problem(daySeconds * ScenarioClock.TicksPerSecond) is { } problem) Err(where, problem);
        return t;
    }

    private Stage? ReadStage(JsonElement e, string where)
    {
        if (!IsObject(e, where, "name", "title", "advanceWhen", "failWhen")) return null;
        string? name = Str(e, "name", where, required: true);
        if (name == "next") Err(where, "a stage cannot be called 'next'");
        else if (name != null && Scenario.NameProblem(name, "stage") is { } problem) Err(where, problem);
        var stage = new Stage(name ?? "") { Title = Str(e, "title", where) ?? "", AdvanceWhen = Cond(e, "advanceWhen", where), FailWhen = Cond(e, "failWhen", where) };
        return name == null ? null : stage;
    }

    private static ObjectiveState? ParseState(string text)
    {
        foreach (var state in Enum.GetValues<ObjectiveState>())
            if (ObjectiveSet.StateName(state) == text) return state;
        return null;
    }

    private ObjectiveState? StateOf(JsonElement e, string key, string where)
    {
        if (Str(e, key, where) is not { } text) return null;
        if (ParseState(text) is { } state) return state;
        Err(where, $"'{key}' must be one of hidden, offered, active, done, failed, withdrawn; not '{text}'");
        return null;
    }

    private Objective? ReadObjective(JsonElement e, string where)
    {
        if (!IsObject(e, where, "name", "title", "required", "stage", "target", "counter", "probe", "daily", "state")) return null;
        string? name = Str(e, "name", where, required: true);
        long? target = Int(e, "target", where);
        if (target < 0) Err(where, "'target' cannot be negative");
        var o = new Objective(name ?? "")
        {
            Title = Str(e, "title", where) ?? "",
            Required = Bool(e, "required", where) ?? true,
            Stage = Str(e, "stage", where),
            Target = Math.Max(0, target ?? 0),
            Counter = Str(e, "counter", where),
            Probe = Str(e, "probe", where),
            Daily = Bool(e, "daily", where) ?? false,
            Initial = StateOf(e, "state", where),
        };
        if (name == null) return null;
        ObjectiveSet.Problems(o, Names, _errors, where);
        return o;
    }

    private Trigger? ReadTrigger(JsonElement e, string where)
    {
        if (!IsObject(e, where, "name", "on", "if", "do", "once", "max", "cooldown", "priority", "enabled")) return null;
        string? name = Str(e, "name", where, required: true);
        TriggerSource? on = null;
        if (!e.TryGetProperty("on", out var onElement)) Err(where, "'on' is missing: what should set this trigger off?");
        else on = ReadSource(onElement, $"{where}.on");
        var actions = new List<TriggerAction>();
        if (!e.TryGetProperty("do", out var doElement)) Err(where, "'do' is missing: what should this trigger do?");
        else if (doElement.ValueKind != JsonValueKind.Array) Err($"{where}.do", $"must be a list of actions, not {Kind(doElement)}");
        else
        {
            int i = 0;
            foreach (var a in doElement.EnumerateArray())
            {
                string at = $"{where}.do[{i++}]";
                if (ReadAction(a, at) is not { } action) continue;
                if (action.Problem(Names) is { } problem) Err(at, problem);
                else actions.Add(action);
            }
        }
        bool once = Bool(e, "once", where) ?? false;
        long? max = Int(e, "max", where);
        if (once && max != null) Err(where, "give either 'once' or 'max', not both");
        if (max is < 0 or > int.MaxValue) { Err(where, "'max' must be 0 (no limit) or more"); max = null; }
        long? priority = Int(e, "priority", where);
        if (priority is < int.MinValue or > int.MaxValue) { Err(where, "'priority' is out of range"); priority = null; }
        var trigger = new Trigger(name ?? "", on ?? default, actions.ToArray())
        {
            If = Cond(e, "if", where),
            MaxFires = once ? 1 : (int)(max ?? 0),
            Cooldown = Duration(e, "cooldown", where) ?? 0,
            Priority = (int)(priority ?? 0),
            StartEnabled = Bool(e, "enabled", where) ?? true,
        };
        if (name != null && Scenario.NameProblem(name, "trigger") is { } badName) Err(where, badName);
        else if (trigger.Cooldown < 0) Err(where, "'cooldown' cannot be negative");
        return name == null || on == null ? null : trigger;
    }

    private static readonly (string Key, ScenarioEventKind Kind)[] Sources =
    {
        ("enter", ScenarioEventKind.RegionEnter), ("leave", ScenarioEventKind.RegionLeave), ("timer", ScenarioEventKind.Timer),
        ("event", ScenarioEventKind.Game), ("flag", ScenarioEventKind.Flag), ("counter", ScenarioEventKind.Counter),
        ("text", ScenarioEventKind.Text), ("tag", ScenarioEventKind.Tag), ("mode", ScenarioEventKind.Mode),
        ("objective", ScenarioEventKind.Objective), ("stage", ScenarioEventKind.Stage), ("probe", ScenarioEventKind.Probe), ("sight", ScenarioEventKind.Seen), ("room", ScenarioEventKind.Room), ("progress", ScenarioEventKind.Progress),
        ("outcome", ScenarioEventKind.Outcome), ("turn", ScenarioEventKind.TurnStart), ("round", ScenarioEventKind.RoundStart),
        ("day", ScenarioEventKind.Day), ("entity", ScenarioEventKind.Entity), ("trap", ScenarioEventKind.Trap),
    };

    internal static string SourceKey(ScenarioEventKind kind) => kind switch
    {
        ScenarioEventKind.TurnEnd => "turn",
        ScenarioEventKind.RoundEnd => "round",
        _ => Sources.First(x => x.Kind == kind).Key,
    };

    private static EntityPlacement? ParsePlacement(string text)
    {
        foreach (var p in Enum.GetValues<EntityPlacement>())
            if (p.ToString().ToLowerInvariant() == text) return p;
        return null;
    }

    private TriggerSource? ReadSource(JsonElement e, string where)
    {
        var keys = Sources.Select(x => x.Key).Concat(["becomes", "risesTo", "fallsTo", "state", "used"]).ToArray();
        if (!IsObject(e, where, keys)) return null;
        (string Key, ScenarioEventKind Kind)? found = null;
        foreach (var source in Sources)
        {
            if (!e.TryGetProperty(source.Key, out _)) continue;
            if (found != null) { Err(where, $"names two sources, '{found.Value.Key}' and '{source.Key}': a trigger listens for one"); return null; }
            found = source;
        }
        if (found is not { } f)
        {
            Err(where, $"names no source (one of: {string.Join(", ", Sources.Select(x => x.Key))})");
            return null;
        }
        if (Str(e, f.Key, where, required: true) is not { } value) return null;
        var kind = f.Kind;
        string? name = value == "*" ? null : value;
        switch (f.Key)
        {
            case "turn" or "round":
                if (value is not ("start" or "end")) { Err(where, $"'{f.Key}' must be \"start\" or \"end\""); return null; }
                if (value == "end") kind = f.Key == "turn" ? ScenarioEventKind.TurnEnd : ScenarioEventKind.RoundEnd;
                name = null;
                break;
            case "day":
                if (value != "start") { Err(where, "'day' must be \"start\""); return null; }
                name = null;
                break;
            case "entity":
                // "state" is a state value of the entity, or "placement" or "removed".
                if (name == null) { Err(where, "'entity' needs the name of an entity, not \"*\""); return null; }
                {
                    string? what = Str(e, "state", where), verb = Str(e, "used", where);
                    if (string.IsNullOrEmpty(what) == string.IsNullOrEmpty(verb))
                    {
                        Err(where, "'entity' goes with either 'state' (a state value, \"placement\" or \"removed\") or 'used' (a verb somebody did to it)");
                        return null;
                    }
                    // (Name and key are written as one, "door.open" or "door:use"; the last mark divides them.)
                    if ((what ?? verb)!.AsSpan().IndexOfAny('.', ':') >= 0)
                    {
                        Err(where, "a state value or verb of an entity cannot contain '.' or ':'");
                        return null;
                    }
                    name = string.IsNullOrEmpty(verb) ? name + "." + what : name + ":" + verb;
                }
                break;
            case "room":
                // {"room": "corridor", "becomes": "long"}
                if (name == null || !e.TryGetProperty("becomes", out var into) || into.ValueKind != JsonValueKind.String) { Err(where, "'room' needs the name of a room, and 'becomes' with one of its variants"); return null; }
                if (!Names.Has(NameKind.Room, name)) { Err(where, $"unknown room '{name}'"); return null; }
                if (!Names.Has(NameKind.Room, name + "." + into.GetString())) { Err(where, $"the room '{name}' has no variant '{into.GetString()}'"); return null; }
                return TriggerSource.RoomBecomes(name, into.GetString()!);
            case "mode":
                if (value is not ("turns" or "realtime" or "*")) { Err(where, "'mode' must be \"turns\", \"realtime\" or \"*\""); return null; }
                break;
            case "outcome":
                if (value is not ("won" or "lost" or "*")) { Err(where, "'outcome' must be \"won\", \"lost\" or \"*\""); return null; }
                break;
        }
        if (name != null && TriggerSource.NameKindOf(kind) is { } nameKind && !Names.Has(nameKind, name))
        {
            Err(where, $"unknown {f.Key switch { "enter" or "leave" => "zone", "sight" => "watch", var k => k }} '{name}'");
            return null;
        }

        var test = ValueTest.Any;
        long number = 0;
        int tests = 0;
        if (e.TryGetProperty("becomes", out var becomes))
        {
            tests++;
            test = ValueTest.Becomes;
            if (kind is ScenarioEventKind.Flag or ScenarioEventKind.Seen or ScenarioEventKind.Tag && becomes.ValueKind is JsonValueKind.True or JsonValueKind.False) number = becomes.GetBoolean() ? 1 : 0;
            else if (kind is ScenarioEventKind.Counter or ScenarioEventKind.Probe or ScenarioEventKind.Progress && becomes.ValueKind == JsonValueKind.Number && becomes.TryGetInt64(out long n)) number = n;
            else if (kind == ScenarioEventKind.Objective && becomes.ValueKind == JsonValueKind.String && ParseState(becomes.GetString()!) is { } state) number = (long)state;
            else if (kind == ScenarioEventKind.Entity && becomes.ValueKind is JsonValueKind.True or JsonValueKind.False) number = becomes.GetBoolean() ? 1 : 0;
            else if (kind == ScenarioEventKind.Entity && becomes.ValueKind == JsonValueKind.Number && becomes.TryGetInt64(out long amount)) number = amount;
            else if (kind == ScenarioEventKind.Entity && name!.EndsWith(".placement", StringComparison.Ordinal) && becomes.ValueKind == JsonValueKind.String
                && ParsePlacement(becomes.GetString()!) is { } placement) number = (long)placement;
            else if (kind == ScenarioEventKind.Trap && becomes.ValueKind == JsonValueKind.String && Scenario.ParseNews(becomes.GetString()!) is { } news) number = (long)news;
            else
            {
                Err(where, kind switch
                {
                    ScenarioEventKind.Flag => "'becomes' of a flag is true or false",
                    ScenarioEventKind.Seen => "'becomes' of a watch is true (seen) or false (out of sight)",
                    ScenarioEventKind.Tag => "'becomes' of a tag is true (somebody got it) or false (lost it)",
                    ScenarioEventKind.Counter or ScenarioEventKind.Probe or ScenarioEventKind.Progress => "'becomes' of a counter or probe is a whole number",
                    ScenarioEventKind.Objective => "'becomes' of an objective is one of hidden, offered, active, done, failed, withdrawn",
                    ScenarioEventKind.Entity => "'becomes' of an entity's state is true, false or a whole number; of its placement one of none, cells, face, held, contained",
                    ScenarioEventKind.Trap => $"'becomes' of a trap is one of {string.Join(", ", Enum.GetValues<TrapNewsKind>().Select(Scenario.NewsName))}",
                    _ => $"'becomes' goes with flag, tag, counter, probe or objective, not with '{f.Key}'",
                });
                return null;
            }
        }
        foreach (var (key, which) in new[] { ("risesTo", ValueTest.RisesTo), ("fallsTo", ValueTest.FallsTo) })
        {
            if (!e.TryGetProperty(key, out _)) continue;
            tests++;
            test = which;
            if (kind is not (ScenarioEventKind.Counter or ScenarioEventKind.Probe or ScenarioEventKind.Progress)) { Err(where, $"'{key}' goes with counter or probe, not with '{f.Key}'"); return null; }
            if (Int(e, key, where) is not { } n) return null;
            number = n;
        }
        if (tests > 1) { Err(where, "give only one of 'becomes', 'risesTo', 'fallsTo'"); return null; }
        return new TriggerSource(kind, name, test, number);
    }

    private static readonly string[] ActionKeys =
        { "set", "add", "start", "stop", "pause", "resume", "raise", "enable", "disable", "objective", "progress", "stage", "tag", "untag", "call", "win", "lose", "entity", "trap", "move", "lamps", "level", "room", "force", "bring", "takeAway" };
    private static readonly string[] ForceActs = Enum.GetNames<ForceAct>().Select(n => n.ToLowerInvariant()).ToArray();

    private TriggerAction? ReadAction(JsonElement e, string where)
    {
        if (e.ValueKind != JsonValueKind.Object) { Err(where, $"an action is an object such as {{\"raise\": \"alarm\"}}, not {Kind(e)}"); return null; }
        string? verb = null;
        foreach (var key in ActionKeys)
        {
            if (!e.TryGetProperty(key, out _)) continue;
            if (verb != null) { Err(where, $"names two actions, '{verb}' and '{key}': write them as two entries"); return null; }
            verb = key;
        }
        if (verb == null) { Err(where, $"names no action (one of: {string.Join(", ", ActionKeys)})"); return null; }
        string[] extra = verb switch
        {
            "set" => ["to"], "add" or "progress" => ["by"], "start" => ["after"], "raise" => ["value", "text"],
            "objective" => ["state"], "call" => ["arg"], "entity" => ["state", "to", "toggle"], "trap" => ["order"], "move" => ["to", "along"], "room" => ["becomes", "withPeople", "unseenBy", "waits", "callOff"],
            "force" => [.. ForceActs, "by", "from", "at", "to", "height", "for", "verb", "hard"], "lamps" => ["play", "from", "apart"], "level" => ["to", "over"], "bring" => ["to", "name", "tie"], _ => [],
        };
        if (!IsObject(e, where, [verb, .. extra])) return null;
        if (Str(e, verb, where, required: true) is not { } target) return null;
        switch (verb)
        {
            case "set":
            {
                if (!e.TryGetProperty("to", out var to)) { Err(where, "'to' is missing: set it to what?"); return null; }
                if (Names.Has(NameKind.Flag, target))
                    return to.ValueKind is JsonValueKind.True or JsonValueKind.False ? TriggerAction.SetFlag(target, to.GetBoolean()) : Wrong("flag", "true or false");
                if (Names.Has(NameKind.Counter, target))
                    return to.ValueKind == JsonValueKind.Number && to.TryGetInt64(out long n) ? TriggerAction.SetCounter(target, n) : Wrong("counter", "a whole number");
                if (Names.Has(NameKind.Text, target))
                    return to.ValueKind == JsonValueKind.String ? TriggerAction.SetText(target, to.GetString()!) : Wrong("text", "a text");
                Err(where, $"unknown name '{target}': no flag, counter or text is called that");
                return null;

                TriggerAction? Wrong(string what, string wants)
                {
                    Err(where, $"'{target}' is a {what}: 'to' must be {wants}, not {Kind(to)}");
                    return null;
                }
            }
            case "add": return TriggerAction.Add(target, Int(e, "by", where) ?? 1);
            case "start": return TriggerAction.StartTimer(target, Duration(e, "after", where) ?? -1);
            case "stop": return TriggerAction.StopTimer(target);
            case "pause": return TriggerAction.PauseTimer(target);
            case "resume": return TriggerAction.ResumeTimer(target);
            case "raise": return TriggerAction.Raise(target, Int(e, "value", where) ?? 0, Str(e, "text", where));
            case "enable": return TriggerAction.Enable(target);
            case "disable": return TriggerAction.Disable(target);
            case "objective":
                if (!e.TryGetProperty("state", out _)) { Err(where, "'state' is missing: which state should the objective get?"); return null; }
                return StateOf(e, "state", where) is { } state ? TriggerAction.Objective(target, state) : null;
            case "progress": return TriggerAction.Progress(target, Int(e, "by", where) ?? 1);
            case "stage": return target == "next" ? TriggerAction.NextStage() : TriggerAction.GoToStage(target);
            case "tag" or "untag" when (Scenario.NameProblem(target, "tag") ?? Scenario.BuiltInTagProblem(target)) is { } problem: Err(where, problem); return null;
            case "tag": return TriggerAction.Tag(target);
            case "untag": return TriggerAction.Untag(target);
            case "call": return TriggerAction.Call(target, Str(e, "arg", where));
            case "entity":
            {
                // {"entity": "vault_door", "state": "open", "to": true} or {"entity": "hall_lamp", "toggle": "on"}
                string? key = Str(e, "state", where), toggle = Str(e, "toggle", where);
                bool hasTo = e.TryGetProperty("to", out var to);
                if (toggle != null && key == null && !hasTo) return TriggerAction.ToggleEntity(target, toggle);
                if (key == null || !hasTo || toggle != null)
                {
                    Err(where, "an entity action is either 'state' with 'to' (set a state value) or 'toggle' (flip one)");
                    return null;
                }
                if (to.ValueKind is JsonValueKind.True or JsonValueKind.False) return TriggerAction.SetEntity(target, key, to.GetBoolean());
                if (to.ValueKind == JsonValueKind.Number && to.TryGetInt64(out long n)) return TriggerAction.SetEntity(target, key, n);
                if (to.ValueKind == JsonValueKind.String) return TriggerAction.SetEntity(target, key, to.GetString()!);
                Err(where, $"'to' must be true, false, a whole number or a text, not {Kind(to)}");
                return null;
            }
            case "trap": return Str(e, "order", where, required: true) is { } order ? TriggerAction.Trap(target, order) : null;
            case "move":
                // {"move": "doll", "to": "nursery"}
                // or, one point further with each time, {"move": "doll", "along": "doll_way"}
                if (e.TryGetProperty("along", out _))
                {
                    if (e.TryGetProperty("to", out _)) { Err(where, "move it either 'to' a marker or 'along' a route"); return null; }
                    return Str(e, "along", where) is { } route ? TriggerAction.MoveAlong(target, route) : null;
                }
                if (Str(e, "to", where, required: true) is not { } marker) return null;
                return TriggerAction.MoveEntity(target, marker);
            case "room":
                // {"room": "corridor", "becomes": "long", "unseenBy": "party", "waits": true}, and to call that off {"room": "corridor", "callOff": true}
                if (e.TryGetProperty("callOff", out _))
                {
                    if (Bool(e, "callOff", where) == true && e.EnumerateObject().Count() == 2) return TriggerAction.CallOffRoom(target);
                    Err(where, "'callOff' is true, and goes with nothing but the room");
                    return null;
                }
                if (Str(e, "becomes", where, required: true) is not { } variant) return null;
                return TriggerAction.ExchangeRoom(target, variant, Bool(e, "withPeople", where) ?? false, Str(e, "unseenBy", where), Bool(e, "waits", where) ?? false);
            case "force": return ReadForce(e, target, where);
            case "bring":
                // {"bring": "ghost", "to": "attic", "name": "lodger", "tie": "rent_book"}
                if (Str(e, "to", where, required: true) is not { } there) return null;
                if (Str(e, "tie", where) is { } tie && (_people.Find(k => k.Name == target) ?? s.Sim.KindsIfAny?.Find(target)) is { Body: null })
                {
                    Err(where, $"'{target}' has no body that could be tied to '{tie}'");
                    return null;
                }
                return TriggerAction.Bring(target, there, Str(e, "name", where), Str(e, "tie", where));
            case "takeAway": return TriggerAction.TakeAway(target);
            case "lamps":
                // {"lamps": "corridor_lamp", "play": "dying", "from": "stairs", "apart": "0.4s"}
                if (Str(e, "play", where, required: true) is not { } play) return null;
                return TriggerAction.PlayLights(target, play, Str(e, "from", where), Duration(e, "apart", where) ?? 0);
            case "level":
                // {"level": "sea", "to": 400, "over": "90s"}, in centimetres
                if (!e.TryGetProperty("to", out _)) { Err(where, "'to' is missing: how high, in centimetres?"); return null; }
                return Int(e, "to", where) is { } height ? TriggerAction.MoveLevel(target, height, Duration(e, "over", where) ?? 0) : null;
            case "win": return TriggerAction.Win(target);
            default: return TriggerAction.Lose(target);
        }
    }

    /// <summary>{"force": "unrest", "throw": "vase", "by": "ghost", "at": "party"}: one thing a force does, with what belongs to it.</summary>
    private TriggerAction? ReadForce(JsonElement e, string force, string where)
    {
        string? act = null;
        foreach (string key in ForceActs)
        {
            if (!e.TryGetProperty(key, out _)) continue;
            if (act != null) { Err(where, $"a force does one thing at a time, not '{act}' and '{key}'"); return null; }
            act = key;
        }
        if (act == null) { Err(where, $"what does the force do (one of: {string.Join(", ", ForceActs)})?"); return null; }
        string[] extra = act switch
        {
            "lift" => ["by", "from", "height"], "carry" => ["by", "from", "to"], "shake" => ["by", "from", "for"],
            "drop" => [], "throw" => ["by", "from", "at", "to"], _ => ["by", "from", "verb", "hard"],
        };
        if (!IsObject(e, where, ["force", act, .. extra])) return null;
        if (Str(e, act, where, required: true) is not { } thing) return null;
        int faults = _errors.Count;
        var order = new ForceOrder(force, Enum.Parse<ForceAct>(act, ignoreCase: true), thing)
        {
            By = Str(e, "by", where), From = Str(e, "from", where), At = Str(e, "at", where), To = Str(e, "to", where), Verb = Str(e, "verb", where),
            Hard = Bool(e, "hard", where) ?? false,
            Height = (int)Math.Clamp(Int(e, "height", where) ?? 1, 0, int.MaxValue),
            Ticks = Duration(e, "for", where) ?? 120,
        };
        if (_errors.Count == faults && order.Problem() is { } problem) Err(where, problem);
        return _errors.Count == faults ? TriggerAction.UseForce(order) : null;
    }
}

internal static partial class ScenarioWriter
{
    public static string Write(Scenario s)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            // (Those of files. What a game defines in code, perhaps with what no file can say, it defines itself again.)
            List("forces", s.OwnForces.OrderBy(f => f.Name, StringComparer.Ordinal).ToArray(), f => WriteForceKind(w, f));
            List("nerves", s.OwnNerves.OrderBy(p => p.Name, StringComparer.Ordinal).ToArray(), p => WriteNerves(w, p));
            List("kinds", s.OwnKinds.OrderBy(k => k.Name, StringComparer.Ordinal).ToArray(), k => WriteKind(w, s.Sim.Kinds, k));
            WriteClock(w, s.Clock);
            foreach (var (section, kind) in new[] { ("flags", StateKind.Flag), ("counters", StateKind.Counter), ("texts", StateKind.Text) })
            {
                if (!s.State.Declared.Any(d => d.Kind == kind)) continue;
                w.WriteStartObject(section);
                foreach (var (name, k) in s.State.Declared)
                {
                    if (k != kind) continue;
                    var (number, text) = s.State.InitialOf(name);
                    if (kind == StateKind.Flag) w.WriteBoolean(name, number != 0);
                    else if (kind == StateKind.Counter) w.WriteNumber(name, number);
                    else w.WriteString(name, text);
                }
                w.WriteEndObject();
            }
            List("probes", s.Probes.All, p =>
            {
                w.WriteString("name", p.Name);
                w.WriteString("zone", p.Zone);
                w.WriteString("test", p.Test);
                if (p.Limit != 0) w.WriteNumber("limit", p.Limit);
                if (p.Material != null) w.WriteString("material", p.Material);
            });
            // (Those of the rules. What a game watches by itself it states itself.)
            List("watches", s.Sim.SightIfAny?.OfRules ?? [], x =>
            {
                w.WriteString("name", x.Name);
                if (x.By.Tags.Count == 1) w.WriteString("by", x.By.Tags[0]);
                else
                {
                    w.WriteStartArray("by");
                    foreach (string tag in x.By.Tags) w.WriteStringValue(tag);
                    w.WriteEndArray();
                }
                var of = x.Of;
                if (of.Kind == SightTargetKind.Cell)
                {
                    w.WriteStartArray("cell");
                    w.WriteNumberValue(of.Cell.X); w.WriteNumberValue(of.Cell.Y); w.WriteNumberValue(of.Cell.Z);
                    w.WriteEndArray();
                }
                else w.WriteString(of.Kind switch { SightTargetKind.Zone => "zone", SightTargetKind.Tagged => "tagged", _ => "thing" }, of.Name);
                if (x.After > 0) w.WriteString("after", ScenarioClock.FormatDuration(x.After));
                if (x.NeverSeenCounts) w.WriteBoolean("neverSeenCounts", true);
            });
            List("timers", s.Timers.All, t =>
            {
                w.WriteString("name", t.Name);
                if (t.At >= 0) w.WriteString("at", ScenarioClock.FormatTime(t.At / ScenarioClock.TicksPerSecond));
                else w.WriteString("after", ScenarioClock.FormatDuration(t.Delay));
                if (t.Every > 0) w.WriteString("every", ScenarioClock.FormatDuration(t.Every));
                if (t.Until >= 0) w.WriteString("until", ScenarioClock.FormatTime(t.Until / ScenarioClock.TicksPerSecond));
                if (t.Daily) w.WriteBoolean("daily", true);
                if (t.OnClock && t.At < 0) w.WriteBoolean("clock", true);
                w.WriteBoolean("start", t.AutoStart);
            });
            List("stages", s.Objectives.Stages, st =>
            {
                w.WriteString("name", st.Name);
                if (st.Title.Length > 0) w.WriteString("title", st.Title);
                if (st.AdvanceWhen != null) w.WriteString("advanceWhen", st.AdvanceWhen.Text);
                if (st.FailWhen != null) w.WriteString("failWhen", st.FailWhen.Text);
            });
            List("objectives", s.Objectives.All, o =>
            {
                w.WriteString("name", o.Name);
                if (o.Title.Length > 0) w.WriteString("title", o.Title);
                if (!o.Required) w.WriteBoolean("required", false);
                if (o.Stage != null) w.WriteString("stage", o.Stage);
                if (o.Counter != null) w.WriteString("counter", o.Counter);
                if (o.Probe != null) w.WriteString("probe", o.Probe);
                else if (o.Target != 0) w.WriteNumber("target", o.Target);
                if (o.Daily) w.WriteBoolean("daily", true);
                if (o.Initial is { } initial) w.WriteString("state", ObjectiveSet.StateName(initial));
            });
            if (s.Objectives.AutoResolve) w.WriteBoolean("autoResolve", true);
            List("traps", s.OwnTraps, trap => ScenarioTraps.Write(w, trap));
            List("triggers", s.Triggers.All, t =>
            {
                w.WriteString("name", t.Name);
                w.WriteStartObject("on");
                WriteSource(w, t.On);
                w.WriteEndObject();
                if (t.If != null) w.WriteString("if", t.If.Text);
                w.WriteStartArray("do");
                foreach (var a in t.Do)
                {
                    w.WriteStartObject();
                    WriteAction(w, a);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                if (t.MaxFires == 1) w.WriteBoolean("once", true);
                else if (t.MaxFires > 1) w.WriteNumber("max", t.MaxFires);
                if (t.Cooldown > 0) w.WriteString("cooldown", ScenarioClock.FormatDuration(t.Cooldown));
                if (t.Priority != 0) w.WriteNumber("priority", t.Priority);
                if (!t.StartEnabled) w.WriteBoolean("enabled", false);
            });
            w.WriteEndObject();

            void List<T>(string section, IReadOnlyList<T> items, Action<T> write)
            {
                if (items.Count == 0) return;
                w.WriteStartArray(section);
                foreach (var item in items)
                {
                    w.WriteStartObject();
                    write(item);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteClock(Utf8JsonWriter w, ScenarioClock c)
    {
        // What the game set up, which a new game starts with; a loaded save may be running on another clock.
        var declared = c.Declared;
        long daySeconds = c.DeclaredDaySeconds;
        bool rate = declared != (1, 1), length = daySeconds != 86400, start = c.StartClockTicks != 0;
        if (!rate && !length && !start) return;
        w.WriteStartObject("clock");
        if (rate)
        {
            if (declared.Den == 1) w.WriteNumber("rate", declared.Num);
            else w.WriteString("rate", $"{declared.Num}/{declared.Den}");
        }
        if (length) w.WriteString("dayLength", ScenarioClock.FormatDuration(daySeconds * ScenarioClock.TicksPerSecond));
        if (start)
        {
            long seconds = c.StartClockTicks / ScenarioClock.TicksPerSecond;
            w.WriteNumber("day", seconds / daySeconds + 1);
            w.WriteString("time", ScenarioClock.FormatTime(seconds % daySeconds));
        }
        w.WriteEndObject();
    }

    private static void WriteSource(Utf8JsonWriter w, TriggerSource on)
    {
        string key = ScenarioReader.SourceKey(on.Kind);
        if (on.Kind == ScenarioEventKind.Entity && on.Name != null)
        {
            int colon = on.Name.LastIndexOf(':'), dot = on.Name.LastIndexOf('.');
            if (colon > dot)
            {
                w.WriteString(key, on.Name[..colon]);
                w.WriteString("used", on.Name[(colon + 1)..]);
                if (on.Test == ValueTest.Becomes) w.WriteNumber("becomes", on.Value);
                return;
            }
            w.WriteString(key, on.Name[..dot]);
            w.WriteString("state", on.Name[(dot + 1)..]);
            if (on.Test == ValueTest.Becomes && on.Name.EndsWith(".placement", StringComparison.Ordinal))
                w.WriteString("becomes", ((EntityPlacement)on.Value).ToString().ToLowerInvariant());
            else if (on.Test == ValueTest.Becomes) w.WriteNumber("becomes", on.Value);
            return;
        }
        if (on is { Kind: ScenarioEventKind.Room, Name: { } changed })
        {
            int dot = changed.LastIndexOf('.');
            w.WriteString(key, changed[..dot]);
            w.WriteString("becomes", changed[(dot + 1)..]);
            return;
        }
        string value = on.Kind switch
        {
            ScenarioEventKind.TurnStart or ScenarioEventKind.RoundStart or ScenarioEventKind.Day => "start",
            ScenarioEventKind.TurnEnd or ScenarioEventKind.RoundEnd => "end",
            _ => on.Name ?? "*",
        };
        w.WriteString(key, value);
        switch (on.Test)
        {
            case ValueTest.Becomes when on.Kind is ScenarioEventKind.Flag or ScenarioEventKind.Seen or ScenarioEventKind.Tag: w.WriteBoolean("becomes", on.Value != 0); break;
            case ValueTest.Becomes when on.Kind == ScenarioEventKind.Objective: w.WriteString("becomes", ObjectiveSet.StateName((ObjectiveState)on.Value)); break;
            case ValueTest.Becomes when on.Kind == ScenarioEventKind.Trap: w.WriteString("becomes", Scenario.NewsName((TrapNewsKind)on.Value)); break;
            case ValueTest.Becomes: w.WriteNumber("becomes", on.Value); break;
            case ValueTest.RisesTo: w.WriteNumber("risesTo", on.Value); break;
            case ValueTest.FallsTo: w.WriteNumber("fallsTo", on.Value); break;
        }
    }

    private static void WriteAction(Utf8JsonWriter w, TriggerAction a)
    {
        switch (a.Kind)
        {
            case ActionKind.Set:
                w.WriteString("set", a.Target);
                if (a.SetKind == StateKind.Flag) w.WriteBoolean("to", a.Value != 0);
                else if (a.SetKind == StateKind.Counter) w.WriteNumber("to", a.Value);
                else w.WriteString("to", a.Text ?? "");
                break;
            case ActionKind.Add:
                w.WriteString("add", a.Target);
                if (a.Value != 1) w.WriteNumber("by", a.Value);
                break;
            case ActionKind.StartTimer:
                w.WriteString("start", a.Target);
                if (a.Value >= 0) w.WriteString("after", ScenarioClock.FormatDuration(a.Value));
                break;
            case ActionKind.StopTimer: w.WriteString("stop", a.Target); break;
            case ActionKind.PauseTimer: w.WriteString("pause", a.Target); break;
            case ActionKind.ResumeTimer: w.WriteString("resume", a.Target); break;
            case ActionKind.Raise:
                w.WriteString("raise", a.Target);
                if (a.Value != 0) w.WriteNumber("value", a.Value);
                if (a.Text != null) w.WriteString("text", a.Text);
                break;
            case ActionKind.Enable: w.WriteString("enable", a.Target); break;
            case ActionKind.Disable: w.WriteString("disable", a.Target); break;
            case ActionKind.Objective:
                w.WriteString("objective", a.Target);
                w.WriteString("state", ObjectiveSet.StateName((ObjectiveState)a.Value));
                break;
            case ActionKind.Progress:
                w.WriteString("progress", a.Target);
                if (a.Value != 1) w.WriteNumber("by", a.Value);
                break;
            case ActionKind.NextStage: w.WriteString("stage", "next"); break;
            case ActionKind.GoToStage: w.WriteString("stage", a.Target); break;
            case ActionKind.Tag: w.WriteString("tag", a.Target); break;
            case ActionKind.Untag: w.WriteString("untag", a.Target); break;
            case ActionKind.Call:
                w.WriteString("call", a.Target);
                if (a.Text != null) w.WriteString("arg", a.Text);
                break;
            case ActionKind.SetEntity:
                w.WriteString("entity", a.Target);
                w.WriteString("state", a.Key);
                if (a.SetKind == StateKind.Flag) w.WriteBoolean("to", a.Value != 0);
                else if (a.SetKind == StateKind.Counter) w.WriteNumber("to", a.Value);
                else w.WriteString("to", a.Text ?? "");
                break;
            case ActionKind.ToggleEntity:
                w.WriteString("entity", a.Target);
                w.WriteString("toggle", a.Key);
                break;
            case ActionKind.Trap:
                w.WriteString("trap", a.Target);
                w.WriteString("order", a.Text);
                break;
            case ActionKind.MoveEntity:
                w.WriteString("move", a.Target);
                w.WriteString("to", a.Text);
                break;
            case ActionKind.MoveAlong:
                w.WriteString("move", a.Target);
                w.WriteString("along", a.Text);
                break;
            case ActionKind.ExchangeRoom:
                w.WriteString("room", a.Target);
                w.WriteString("becomes", a.Text);
                if ((a.Value & 1) != 0) w.WriteBoolean("withPeople", true);
                if (a.Key != null) w.WriteString("unseenBy", a.Key);
                if ((a.Value & 2) != 0) w.WriteBoolean("waits", true);
                break;
            case ActionKind.CallOffRoom:
                w.WriteString("room", a.Target);
                w.WriteBoolean("callOff", true);
                break;
            case ActionKind.Bring:
                w.WriteString("bring", a.Target);
                w.WriteString("to", a.Key);
                if (a.Text != null) w.WriteString("name", a.Text);
                if (a.Tie != null) w.WriteString("tie", a.Tie);
                break;
            case ActionKind.TakeAway: w.WriteString("takeAway", a.Target); break;
            case ActionKind.UseForce:
                var o = a.Order!;
                w.WriteString("force", o.Force);
                w.WriteString(o.Act.ToString().ToLowerInvariant(), o.Thing);
                foreach (var (key, text) in new[] { ("by", o.By), ("from", o.From), ("at", o.At), ("to", o.To), ("verb", o.Verb) })
                    if (text != null) w.WriteString(key, text);
                if (o.Hard) w.WriteBoolean("hard", true);
                if (o.Act == ForceAct.Lift && o.Height != 1) w.WriteNumber("height", o.Height);
                if (o.Act == ForceAct.Shake) w.WriteString("for", ScenarioClock.FormatDuration(o.Ticks));
                break;
            case ActionKind.PlayLights:
                w.WriteString("lamps", a.Target);
                w.WriteString("play", a.Text);
                if (a.Key != null) w.WriteString("from", a.Key);
                if (a.Value > 0) w.WriteString("apart", ScenarioClock.FormatDuration(a.Value));
                break;
            case ActionKind.MoveLevel:
                w.WriteString("level", a.Target);
                w.WriteNumber("to", a.Value);
                if (a.Over != 0) w.WriteString("over", ScenarioClock.FormatDuration(a.Over));
                break;
            case ActionKind.Win: w.WriteString("win", a.Text ?? ""); break;
            case ActionKind.Lose: w.WriteString("lose", a.Text ?? ""); break;
        }
    }
}
