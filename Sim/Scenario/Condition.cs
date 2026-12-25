using System.Globalization;

namespace Sim.Scenarios;

/// <summary>
/// A test over scenario state, written as text so that rules read the same in data and in
/// code: <c>alert >= 3 and not alarm_raised</c>, <c>time &lt; 07:30 and inside(bus_stop)</c>.
///
/// Values: whole numbers; times of day <c>07:30</c> and lengths <c>30s 5m 2h</c>, both
/// in seconds; <c>'text'</c>; <c>true false</c>; the names of flags, counters and texts.
/// Built in: <c>time</c> (clock seconds since midnight), <c>day</c>, <c>seconds</c> and
/// <c>ticks</c> (simulated time passed), <c>round</c>, <c>turn_based</c>, <c>stage</c>,
/// <c>outcome</c>, and of the event being handled <c>event.name event.value event.old
/// event.text agent.id agent.team agent.name</c>.
/// Functions: <c>inside(zone)</c>, <c>inside_tagged(zone tag)</c> and <c>tagged(tag)</c>
/// for the event's agent; <c>count(zone, tags…)</c> and <c>agents(tags…)</c> count
/// agents ("team:0" is a tag); <c>running(timer) left(timer) fired(trigger)
/// enabled(trigger)</c>; <c>state(objective) progress(objective)</c> and
/// <c>hidden offered active done failed withdrawn (objective)</c>; <c>met(probe)
/// cells_left(probe) cells(probe)</c>; <c>entity_is(entity, key)</c> and
/// <c>entity_value(entity, key)</c> read a state value of an entity; <c>runs(machine)</c>,
/// <c>status(machine)</c> (a text: 'runs', 'waits', 'blocked', 'broken', 'off', 'idle', 'away'),
/// <c>stored(machine, good)</c>, and <c>made(good) used(good) built(building)</c> since the world began; <c>trap_is(trap, state)</c>, with
/// a state of <c>ready acting resting spent disarmed jammed</c>; <c>reading('gauge')</c> is what a
/// gauge of the networks shows (<see cref="NetworkSim.AddGauge"/>), 0 if there is none; <c>level('sea')</c> is how
/// high a liquid source stands (<see cref="LiquidSources"/>), in centimetres, 0 if there is none; <c>in_sight(watch)</c> says whether
/// those who watch for something see it, <c>out_of_sight(watch)</c> for how many seconds nobody has, and
/// <c>can_see(tag, entity)</c> whether anybody with a tag sees a thing right now; and any test a game registered, as <c>name()</c>
/// or <c>name('argument')</c>.
/// Comparisons <c>== != &lt; &lt;= &gt; &gt;=</c>; <c>and or not</c> (also <c>&amp;&amp; || !</c>) and brackets.
/// </summary>
public sealed class Condition
{
    private readonly Func<Scenario, bool> _test;

    private Condition(string text, Func<Scenario, bool> test)
    {
        Text = text;
        _test = test;
    }

    /// <summary>The condition as written.</summary>
    public string Text { get; }

    public bool Holds(Scenario scenario) => _test(scenario);

    public override string ToString() => Text;

    /// <summary>Reads a condition, checking every name against <paramref name="names"/>. Throws <see cref="FormatException"/> saying what is wrong and at which column.</summary>
    internal static Condition Parse(string text, INames names) => new(text, new ConditionParser(text, names).ParseAll());
}

internal sealed class ConditionParser
{
    private enum T { Bool, Num, Str }

    private readonly struct Val
    {
        public readonly T Type;
        public readonly Func<Scenario, bool>? B;
        public readonly Func<Scenario, long>? N;
        public readonly Func<Scenario, string>? S;
        public Val(Func<Scenario, bool> b) { Type = T.Bool; B = b; N = null; S = null; }
        public Val(Func<Scenario, long> n) { Type = T.Num; N = n; B = null; S = null; }
        public Val(Func<Scenario, string> s) { Type = T.Str; S = s; B = null; N = null; }
    }

    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "and", "or", "not", "true", "false", "time", "day", "seconds", "ticks", "round", "turn_based", "stage", "outcome",
        "event.name", "event.value", "event.old", "event.text", "agent.id", "agent.team", "agent.name", "agent.traceless",
        "inside", "inside_tagged", "tagged", "count", "agents", "running", "left", "fired", "enabled", "state", "progress",
        "hidden", "offered", "active", "done", "failed", "withdrawn", "met", "cells_left", "cells", "entity_is", "entity_value", "trap_is", "reading",
        "in_sight", "out_of_sight", "can_see", "level", "room_is",
    };

    public static bool IsReserved(string name) => Reserved.Contains(name);

    private readonly string _text;
    private readonly INames _names;
    private int _pos;

    public ConditionParser(string text, INames names)
    {
        _text = text;
        _names = names;
    }

    /// <summary>The longest condition, in characters. (A chain of "and" is as deep as it is long when it is asked.)</summary>
    internal const int MaxLength = 4000;

    private FormatException Fail(string message, int at) =>
        new($"{message} (column {at + 1} of \"{(_text.Length <= 200 ? _text : _text[..200] + "…")}\")");

    public Func<Scenario, bool> ParseAll()
    {
        if (_text.Length > MaxLength) throw Fail($"a condition can have {MaxLength} characters at most; this one has {_text.Length}", 0);
        int start = Skip();
        var v = Or();
        if (Skip() < _text.Length) throw Fail($"unexpected '{_text[_pos]}'", _pos);
        return AsBool(v, start);
    }

    private int Skip()
    {
        while (_pos < _text.Length && char.IsWhiteSpace(_text[_pos])) _pos++;
        return _pos;
    }

    private Func<Scenario, bool> AsBool(Val v, int at) =>
        v.Type == T.Bool ? v.B! : throw Fail(v.Type == T.Num ? "a number is not a yes-or-no value: compare it with something" : "a text is not a yes-or-no value: compare it with something", at);

    private bool Word(string word, string? symbol = null)
    {
        Skip();
        if (symbol != null && string.CompareOrdinal(_text, _pos, symbol, 0, symbol.Length) == 0)
        {
            _pos += symbol.Length;
            return true;
        }
        if (string.CompareOrdinal(_text, _pos, word, 0, word.Length) != 0) return false;
        int end = _pos + word.Length;
        if (end < _text.Length && IsNameChar(_text[end])) return false;
        _pos = end;
        return true;
    }

    private static bool IsNameChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-';

    private Val Or()
    {
        int at = Skip();
        var left = And();
        while (Word("or", "||"))
        {
            var a = AsBool(left, at);
            int rightAt = Skip();
            var b = AsBool(And(), rightAt);
            left = new Val(s => a(s) || b(s));
        }
        return left;
    }

    private Val And()
    {
        int at = Skip();
        var left = Not();
        while (Word("and", "&&"))
        {
            var a = AsBool(left, at);
            int rightAt = Skip();
            var b = AsBool(Not(), rightAt);
            left = new Val(s => a(s) && b(s));
        }
        return left;
    }

    /// <summary>How deep brackets and "not" may nest.</summary>
    internal const int MaxDepth = 64;
    private int _depth;

    private Val Not()
    {
        Skip();
        if (++_depth > MaxDepth) throw Fail($"nested more than {MaxDepth} deep", _pos);
        try { return NotInner(); }
        finally { _depth--; }
    }

    private Val NotInner()
    {
        Skip();
        bool bang = _pos < _text.Length && _text[_pos] == '!' && (_pos + 1 >= _text.Length || _text[_pos + 1] != '=');
        if (bang) _pos++;
        if (bang || Word("not"))
        {
            int at = Skip();
            var inner = AsBool(Not(), at);
            return new Val(s => !inner(s));
        }
        return Comparison();
    }

    private Val Comparison()
    {
        int at = Skip();
        var left = Operand();
        Skip();
        string? op = null;
        foreach (var candidate in new[] { "==", "!=", "<=", ">=", "<", ">" })
            if (string.CompareOrdinal(_text, _pos, candidate, 0, candidate.Length) == 0) { op = candidate; break; }
        if (op == null) return left;
        int opAt = _pos;
        _pos += op.Length;
        int rightAt = Skip();
        var right = Operand();
        if (left.Type != right.Type) throw Fail($"cannot compare a {TypeWord(left.Type)} with a {TypeWord(right.Type)}", opAt);
        switch (left.Type)
        {
            case T.Num:
            {
                var a = left.N!; var b = right.N!;
                return op switch
                {
                    "==" => new Val(s => a(s) == b(s)),
                    "!=" => new Val(s => a(s) != b(s)),
                    "<" => new Val(s => a(s) < b(s)),
                    "<=" => new Val(s => a(s) <= b(s)),
                    ">" => new Val(s => a(s) > b(s)),
                    _ => new Val(s => a(s) >= b(s)),
                };
            }
            case T.Str:
            {
                var a = left.S!; var b = right.S!;
                if (op == "==") return new Val(s => a(s) == b(s));
                if (op == "!=") return new Val(s => a(s) != b(s));
                throw Fail($"texts can only be compared with == and !=, not {op}", opAt);
            }
            default:
            {
                var a = left.B!; var b = right.B!;
                if (op == "==") return new Val(s => a(s) == b(s));
                if (op == "!=") return new Val(s => a(s) != b(s));
                throw Fail($"yes-or-no values can only be compared with == and !=, not {op}", opAt);
            }
        }
        static string TypeWord(T t) => t == T.Num ? "number" : t == T.Str ? "text" : "yes-or-no value";
    }

    private Val Operand()
    {
        int at = Skip();
        if (at >= _text.Length) throw Fail("something is missing at the end", at);
        char c = _text[at];
        if (c == '(')
        {
            _pos++;
            var inner = Or();
            if (Skip() >= _text.Length || _text[_pos] != ')') throw Fail("missing ')'", _pos);
            _pos++;
            return inner;
        }
        if (c is '\'' or '"')
        {
            string text = Quoted();
            return new Val(_ => text);
        }
        if (char.IsAsciiDigit(c) || (c == '-' && at + 1 < _text.Length && char.IsAsciiDigit(_text[at + 1])))
        {
            long number = Number();
            return new Val(_ => number);
        }
        if (!char.IsAsciiLetter(c) && c != '_') throw Fail($"unexpected '{c}'", at);
        string name = Name();
        if (Skip() < _text.Length && _text[_pos] == '(') return Call(name, at);
        return Named(name, at);
    }

    private string Name()
    {
        int start = _pos;
        while (_pos < _text.Length && IsNameChar(_text[_pos])) _pos++;
        return _text[start.._pos];
    }

    private string Quoted()
    {
        char quote = _text[_pos];
        int start = ++_pos;
        while (_pos < _text.Length && _text[_pos] != quote) _pos++;
        if (_pos >= _text.Length) throw Fail("a text is not closed", start - 1);
        return _text[start..(_pos++)];
    }

    private long Number()
    {
        int start = _pos;
        if (_text[_pos] == '-') _pos++;
        while (_pos < _text.Length && (char.IsAsciiLetterOrDigit(_text[_pos]) || _text[_pos] is ':' or '.')) _pos++;
        string word = _text[start.._pos];
        if (long.TryParse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long plain)) return plain;
        if (word.Contains(':') && ScenarioClock.TryParseTime(word, out long time)) return time;
        if (!word.Contains(':') && ScenarioClock.TryParseDuration(word, out long ticks) && ticks % ScenarioClock.TicksPerSecond == 0)
            return ticks / ScenarioClock.TicksPerSecond;
        throw Fail($"'{word}' is not a number, a time such as 07:30 or a length such as 30s (whole seconds)", start);
    }

    private Val Named(string name, int at)
    {
        switch (name)
        {
            case "true": return new Val(_ => true);
            case "false": return new Val(_ => false);
            case "time": return new Val(s => s.Clock.TimeOfDay);
            case "day": return new Val(s => (long)s.Clock.Day);
            case "seconds": return new Val(s => s.Clock.Ticks / ScenarioClock.TicksPerSecond);
            case "ticks": return new Val(s => s.Clock.Ticks);
            case "round": return new Val(s => (long)s.Sim.Round);
            case "turn_based": return new Val(s => s.Sim.Mode == TimeMode.TurnBased);
            case "stage": return new Val(s => s.Objectives.CurrentStage?.Name ?? "");
            case "outcome": return new Val(s => s.Outcome == ScenarioOutcome.Won ? "won" : s.Outcome == ScenarioOutcome.Lost ? "lost" : "");
            case "event.name": return new Val(s => s.Current.Name);
            case "event.value": return new Val(s => s.Current.Value);
            case "event.old": return new Val(s => s.Current.Old);
            case "event.text": return new Val(s => s.Current.Text ?? "");
            case "agent.id": return new Val(s => (long)s.Current.Agent);
            case "agent.team": return new Val(s => s.EventAgent?.Team ?? -1L);
            case "agent.traceless": return new Val(s => s.EventAgent is { LeavesTraces: false });
            case "agent.name": return new Val(s => s.EventAgent?.Name ?? "");
        }
        if (Reserved.Contains(name)) throw Fail($"'{name}' needs an argument in brackets", at);
        if (_names.Has(NameKind.Flag, name)) return new Val(s => s.State.Flag(name));
        if (_names.Has(NameKind.Counter, name)) return new Val(s => s.State.Counter(name));
        if (_names.Has(NameKind.Text, name)) return new Val(s => s.State.Text(name));
        throw Fail($"unknown name '{name}': no flag, counter or text is called that", at);
    }

    private Val Call(string name, int at)
    {
        _pos++; // (
        var args = new List<(string Text, int At)>();
        if (Skip() < _text.Length && _text[_pos] == ')') _pos++;
        else
        {
            while (true)
            {
                int argAt = Skip();
                if (argAt >= _text.Length) throw Fail("missing ')'", argAt);
                char c = _text[argAt];
                string arg = c is '\'' or '"' ? Quoted() : IsNameChar(c) ? Name() : throw Fail($"unexpected '{c}'", argAt);
                args.Add((arg, argAt));
                if (Skip() < _text.Length && _text[_pos] == ',') { _pos++; continue; }
                if (_pos < _text.Length && _text[_pos] == ')') { _pos++; break; }
                throw Fail("expected ',' or ')'", _pos);
            }
        }

        string One(NameKind kind, string what)
        {
            if (args.Count != 1) throw Fail($"{name}() takes one {what}", at);
            if (!_names.Has(kind, args[0].Text)) throw Fail($"unknown {what} '{args[0].Text}'", args[0].At);
            return args[0].Text;
        }

        switch (name)
        {
            case "inside": { string z = One(NameKind.Zone, "zone"); return new Val(s => s.EventAgent is { } a && s.Zones.IsInside(a, z)); }
            case "inside_tagged":
            {
                if (args.Count != 1) throw Fail("inside_tagged() takes one zone tag", at);
                string tag = args[0].Text;
                return new Val(s => s.EventAgent is { } a && s.Zones.IsInsideTagged(a, tag));
            }
            case "tagged":
            {
                if (args.Count != 1) throw Fail("tagged() takes one tag", at);
                string tag = args[0].Text;
                return new Val(s => s.EventAgent is { } a && s.HasTag(a, tag));
            }
            case "count":
            {
                if (args.Count == 0) throw Fail("count() takes a zone, then any tags", at);
                if (!_names.Has(NameKind.Zone, args[0].Text)) throw Fail($"unknown zone '{args[0].Text}'", args[0].At);
                string[] all = args.Select(a => a.Text).ToArray();
                return new Val(s => (long)s.Zones.Count(all[0], all, 1));
            }
            case "agents":
            {
                string[] tags = args.Select(a => a.Text).ToArray();
                return new Val(s => (long)s.State.CountTagged(tags));
            }
            case "running": { string t = One(NameKind.Timer, "timer"); return new Val(s => s.Timers.IsRunning(t)); }
            case "left": { string t = One(NameKind.Timer, "timer"); return new Val(s => s.Timers.SecondsLeft(t)); }
            case "fired": { string t = One(NameKind.Trigger, "trigger"); return new Val(s => s.Triggers.Find(t)?.Fired ?? 0L); }
            case "enabled": { string t = One(NameKind.Trigger, "trigger"); return new Val(s => s.Triggers.Find(t)?.Enabled ?? false); }
            case "state": { string o = One(NameKind.Objective, "objective"); return new Val(s => ObjectiveSet.StateName(s.Objectives.Find(o)?.State ?? ObjectiveState.Hidden)); }
            case "progress": { string o = One(NameKind.Objective, "objective"); return new Val(s => s.Objectives.Find(o)?.Progress ?? 0L); }
            case "hidden": case "offered": case "active": case "done": case "failed": case "withdrawn":
            {
                string o = One(NameKind.Objective, "objective");
                var wanted = Enum.Parse<ObjectiveState>(name, ignoreCase: true);
                return new Val(s => s.Objectives.Find(o)?.State == wanted);
            }
            case "entity_is": case "entity_value":
            {
                if (args.Count != 2) throw Fail($"{name}() takes an entity's name and one of its state values", at);
                string handle = args[0].Text, key = args[1].Text;
                _names.UsesEntities();
                if (name == "entity_is") return new Val(s => s.FindEntity(handle)?.Get(key).AsBool ?? false);
                return new Val(s => (long)Math.Round(s.FindEntity(handle)?.Get(key).AsNumber ?? 0));
            }
            case "trap_is":
            {
                if (args.Count != 2) throw Fail("trap_is() takes a trap and one of its states", at);
                string trap = args[0].Text, wanted = args[1].Text;
                if (!_names.Has(NameKind.Trap, trap)) throw Fail($"unknown trap '{trap}'", args[0].At);
                var states = Enum.GetValues<TrapState>().Select(Scenario.StateName).ToArray();
                if (!states.Contains(wanted)) throw Fail($"a trap is never '{wanted}', but {string.Join(", ", states)}", args[1].At);
                return new Val(s => s.Sim.TrapNamed(trap) is { } t && Scenario.StateName(t.State) == wanted);
            }
            case "in_sight": { string w = One(NameKind.Watch, "watch"); return new Val(s => s.Sim.SightIfAny?.Find(w)?.Seen ?? false); }
            case "out_of_sight": { string w = One(NameKind.Watch, "watch"); return new Val(s => (s.Sim.SightIfAny?.UnseenFor(w) ?? 0) / ScenarioClock.TicksPerSecond); }
            case "can_see":
            {
                if (args.Count != 2) throw Fail("can_see() takes a tag of those who look and the name of a thing", at);
                if (Scenario.NameProblem(args[0].Text, "tag") is { } bad) throw Fail(bad, args[0].At);
                if (Scenario.NameProblem(args[1].Text, "thing") is { } wrong) throw Fail(wrong, args[1].At);
                var (who, what) = (Viewers.Tagged(args[0].Text), SightTarget.Things(args[1].Text));
                return new Val(s => s.Sim.Sight.AnyoneSees(who, what));
            }
            case "reading":
            {
                if (args.Count != 1) throw Fail("reading() takes the name of a gauge", at);
                string gauge = args[0].Text;
                return new Val(s => (long)s.Sim.GaugeReading(gauge));
            }
            case "level":
            {
                if (args.Count != 1) throw Fail("level() takes the name of a liquid source", at);
                string source = args[0].Text;
                return new Val(s => s.Sim.LiquidsIfAny?.Find(source) is { } l ? (long)Math.Round(l.Metres * 100) : 0L);
            }
            case "room_is":
            {
                if (args.Count != 2) throw Fail("room_is() takes a room and one of its variants", at);
                var (room, variant) = (args[0].Text, args[1].Text);
                if (!_names.Has(NameKind.Room, room)) throw Fail($"unknown room '{room}'", args[0].At);
                if (!_names.Has(NameKind.Room, room + "." + variant)) throw Fail($"the room '{room}' has no variant '{variant}'", args[1].At);
                return new Val(s => s.Sim.RoomsIfAny is { } rooms && rooms.Has(room) && rooms.Current(room) == variant);
            }
            case "met": { string p = One(NameKind.Probe, "probe"); return new Val(s => s.Probes.Find(p)?.Met ?? false); }
            case "cells_left": { string p = One(NameKind.Probe, "probe"); return new Val(s => (long)(s.Probes.Find(p)?.Left ?? 0)); }
            case "cells": { string p = One(NameKind.Probe, "probe"); return new Val(s => (long)(s.Probes.Find(p)?.Total ?? 0)); }
        }
        // Of machines and building. Not reserved names: a game that has a condition or flag called like one keeps it.
        if (!_names.Has(NameKind.Condition, name) && name is ("runs" or "status" or "stored" or "made" or "used" or "built" or "fault"))
        {
            bool ofGood = name is "made" or "used";
            if (name == "built")
            {
                if (args.Count != 1) throw Fail("built() takes the name of something one can build", at);
                var (building, buildingAt) = args[0];
                if (!_names.Has(NameKind.Building, building)) throw Fail($"unknown building '{building}'", buildingAt);
                return new Val(s => s.Sim.BuildingIfAny?.BuiltEver(building) ?? 0L);
            }
            if (name == "fault")
            {
                if (args.Count != 2) throw Fail("fault() takes a machine's name and that of a fault", at);
                var ((ill, _), (fault, faultAt)) = (args[0], args[1]);
                if (!_names.Has(NameKind.Fault, fault)) throw Fail($"unknown fault '{fault}'", faultAt);
                _names.UsesEntities();
                return new Val(s => s.FindMachine(ill) is { } m ? (long)s.Sim.Machines.Faults.Value(m, fault) : 0L);
            }
            if (args.Count != (name == "stored" ? 2 : 1)) throw Fail($"{name}() takes {(ofGood ? "a kind of goods" : name == "stored" ? "a machine's name and a kind of goods" : "a machine's name")}", at);
            var (last, lastAt) = args[^1];
            if ((ofGood || name == "stored") && !_names.Has(NameKind.Good, last)) throw Fail($"unknown kind of goods '{last}'", lastAt);
            string subject = args[0].Text;
            if (!ofGood) _names.UsesEntities();
            switch (name)
            {
                case "runs": return new Val(s => s.FindMachine(subject)?.Runs ?? false);
                case "status": return new Val(s => s.FindMachine(subject) is { } m ? Scenario.StatusName(m.Status) : "");
                case "stored": return new Val(s => s.FindEntity(subject) is { } e && s.Sim.MachinesIfAny is { } all ? all.CountOf(e, s.Sim.World.EntityDefs[last]) : 0L);
                case "made": return new Val(s => s.Sim.MachinesIfAny?.Ledger(s.Sim.World.EntityDefs[last]).Made ?? 0L);
                default: return new Val(s => s.Sim.MachinesIfAny?.Ledger(s.Sim.World.EntityDefs[last]).Used ?? 0L);
            }
        }
        if (!_names.Has(NameKind.Condition, name)) throw Fail($"unknown function '{name}': it is not built in and no condition of that name is registered", at);
        if (args.Count > 1) throw Fail($"{name}() takes at most one argument", at);
        string? argument = args.Count == 1 ? args[0].Text : null;
        return new Val(s => s.CallCondition(name, argument));
    }
}
