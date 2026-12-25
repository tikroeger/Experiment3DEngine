using System.Text.Json;
using Sim.Ai;
using Sim.Levels;
using Sim.Rules;

namespace Sim.Scenarios;

// The parts of a description that say what there is rather than what happens: forces, nerves and kinds of agents.
// Amounts are as people write them: metres, seconds, points with up to three decimals, degrees.

internal sealed partial class ScenarioReader
{
    private readonly List<AgentKind> _people = new();
    private readonly HashSet<string> _reactions = new(StringComparer.Ordinal);

    private double? Number(JsonElement obj, string key, string where)
    {
        if (!obj.TryGetProperty(key, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) && double.IsFinite(d)) return d;
        Err(where, $"'{key}' must be a number, not {Kind(v)}");
        return null;
    }

    /// <summary>An amount with up to three decimals, in thousandths.</summary>
    private long? Points(JsonElement obj, string key, string where)
    {
        if (!obj.TryGetProperty(key, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out decimal d) && AgentKinds.Points(d) is { } n) return n;
        Err(where, $"'{key}' must be a number with up to three decimals");
        return null;
    }

    private int? Small(JsonElement obj, string key, string where)
    {
        if (Int(obj, key, where) is not { } n) return null;
        if (n is >= int.MinValue and <= int.MaxValue) return (int)n;
        Err(where, $"'{key}' is out of range");
        return null;
    }

    private List<string>? Texts(JsonElement obj, string key, string where)
    {
        if (!obj.TryGetProperty(key, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Array && v.EnumerateArray().All(x => x.ValueKind == JsonValueKind.String)) return v.EnumerateArray().Select(x => x.GetString()!).ToList();
        Err(where, $"'{key}' must be a list of names");
        return null;
    }

    private Force? ReadForceKind(JsonElement e, string where)
    {
        if (!IsObject(e, where, "name", "lifts", "reach", "speed", "throws", "noise") || Str(e, "name", where, required: true) is not { } name) return null;
        if (Scenario.NameProblem(name, "force") is { } bad) { Err(where, bad); return null; }
        var standard = new Force(name);
        // Metres a second here, millimetres there.
        int Speed(string key, int otherwise) => Points(e, key, where) is { } v ? (int)Math.Clamp(v, -1, int.MaxValue) : otherwise;
        var force = new Force(name)
        {
            Lifts = Number(e, "lifts", where) ?? standard.Lifts, Reach = Number(e, "reach", where) ?? standard.Reach, Noise = Number(e, "noise", where) ?? standard.Noise,
            Speed = Speed("speed", standard.Speed), Throws = Speed("throws", standard.Throws),
        };
        if (force.Problem() is { } problem) { Err(where, problem); return null; }
        return force;
    }

    /// <summary>The reactions of all profiles, of this file and before it, so that one that nobody has is noticed.</summary>
    private void DeclareNerves(JsonElement root)
    {
        Declare(root, "nerves", NameKind.Nerves, "profile of nerves");
        if (s.Sim.NervesOfFiles is { } nerves)
            foreach (var p in nerves.Profiles) foreach (var r in p.Reactions) _reactions.Add(r.Name);
        else if (root.TryGetProperty("nerves", out var section)) Err("nerves", "the game has to make its nerves (new Nerves(sim, kit)) before it reads this");
        foreach (var (e, _) in Items(root, "nerves"))
            if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("reactions", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var r in list.EnumerateArray())
                    if (r.ValueKind == JsonValueKind.Object && r.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String) _reactions.Add(n.GetString()!);
    }

    private NerveProfile? ReadNerves(JsonElement e, string where)
    {
        if (!IsObject(e, where, "name", "capacity", "sources", "reactions") || Str(e, "name", where, required: true) is not { } name) return null;
        if (Scenario.NameProblem(name, "profile of nerves") is { } bad) { Err(where, bad); return null; }
        int faults = _errors.Count;
        var sources = new List<NerveSource>();
        foreach (var (x, at) in Parts(e, "sources", where))
        {
            if (!IsObject(x, at, "cause", "perSecond", "shock", "again", "within", "level", "who", "thing", "reaction") || Str(x, "cause", at, required: true) is not { } cause) continue;
            if (!Enum.GetNames<NerveCause>().Contains(cause, StringComparer.OrdinalIgnoreCase) || cause != cause.ToLowerInvariant())
            {
                Err(at, $"unknown cause '{cause}' (one of: {string.Join(", ", Enum.GetNames<NerveCause>()).ToLowerInvariant()})");
                continue;
            }
            var standard = new NerveSource(Enum.Parse<NerveCause>(cause, ignoreCase: true));
            long again = Duration(x, "again", at) ?? standard.Again * 60L;
            if (again % 60 != 0 || again / 60 > int.MaxValue) Err(at, "'again' must be whole seconds");
            var source = standard with
            {
                PerSecond = Points(x, "perSecond", at) ?? 0, Shock = Points(x, "shock", at) ?? 0, Again = (int)Math.Min(again / 60, int.MaxValue),
                Within = Number(x, "within", at) ?? standard.Within, Level = Small(x, "level", at) ?? 0,
                Who = Str(x, "who", at), Thing = Str(x, "thing", at), Reaction = Str(x, "reaction", at),
            };
            if (source.Who != null && Scenario.NameProblem(source.Who, "tag") is { } tag) Err(at, tag);
            if (source.Reaction != null && !_reactions.Contains(source.Reaction)) Err(at, $"unknown reaction '{source.Reaction}'");
            if (new NerveProfile(name) { Sources = [source] }.Problem() is { } problem) Err(at, problem);
            sources.Add(source);
        }
        var reactions = new List<NerveReaction>();
        foreach (var (x, at) in Parts(e, "reactions", where))
        {
            if (!IsObject(x, at, "name", "from", "until", "tag") || Str(x, "name", at, required: true) is not { } reaction) continue;
            if (Points(x, "from", at) is not { } from) { if (!x.TryGetProperty("from", out _)) Err(at, "'from' is missing: how much fear it begins at"); continue; }
            var made = new NerveReaction(reaction, from, Points(x, "until", at) ?? from - 1) { Tag = Str(x, "tag", at) };
            if (new NerveProfile(name) { Reactions = [made] }.Problem() is { } problem) Err(at, problem);
            else if (reactions.Exists(r => r.Name == reaction)) Err(at, $"there is already a reaction named '{reaction}'");
            reactions.Add(made);
        }
        var profile = new NerveProfile(name) { Sources = sources, Reactions = reactions };
        if (Points(e, "capacity", where) is { } capacity) profile = profile with { Capacity = capacity };
        if (_errors.Count == faults && profile.Problem() is { } wrong) Err(where, wrong);
        return _errors.Count == faults ? profile : null;
    }

    private IEnumerable<(JsonElement Element, string Where)> Parts(JsonElement obj, string key, string where)
    {
        if (!obj.TryGetProperty(key, out var list)) yield break;
        if (list.ValueKind != JsonValueKind.Array) { Err(where, $"'{key}' must be a list, not {Kind(list)}"); yield break; }
        int i = 0;
        foreach (var x in list.EnumerateArray()) yield return (x, $"{where}.{key}[{i++}]");
    }

    private AgentKind? ReadKind(JsonElement e, string where)
    {
        var mind = DataSetting.Of(typeof(NpcArchetype)).Where(x => x.Key != "name").ToArray();
        if (!IsObject(e, where, ["name", "team", "tags", "body", "behaviours", "senses", "nerves", "stats", "carrySlots", "carryCapacity", "actionPoints", .. mind.Select(x => x.Key)])
            || Str(e, "name", where, required: true) is not { } name) return null;
        int faults = _errors.Count;
        var senses = new SenseConfig();
        if (e.TryGetProperty("senses", out var eyes) && IsObject(eyes, $"{where}.senses", Keys(senses))) Settings(eyes, senses, $"{where}.senses");
        var archetype = new NpcArchetype { Senses = senses };
        foreach (var x in mind) Setting(e, x, archetype, where);

        var parts = new List<MindPart>();
        foreach (var (x, at) in Parts(e, "behaviours", where))
        {
            // "flee", or with settings {"name": "stalk", "people": "party"}
            string? what = x.ValueKind == JsonValueKind.String ? x.GetString() : x.ValueKind == JsonValueKind.Object ? Str(x, "name", at, required: true) : null;
            if (x.ValueKind is not (JsonValueKind.String or JsonValueKind.Object)) Err(at, "a behaviour is a name, or an object with its name and settings");
            if (what == null) continue;
            if (s.Sim.Kinds.NewBehaviour(what) is not { } behaviour)
            {
                Err(at, $"unknown behaviour '{what}' (known: {string.Join(", ", s.Sim.Kinds.BehaviourNames)})");
                continue;
            }
            if (x.ValueKind == JsonValueKind.Object && IsObject(x, at, ["name", .. Keys(behaviour)])) Settings(x, behaviour, at);
            if (behaviour.Problem() is { } problem) Err(at, problem);
            parts.Add(new MindPart(what, behaviour));
        }

        string? tiedTo = null;
        AgentBody? body = null;
        if (e.TryGetProperty("body", out var b)) body = ReadBody(b, $"{where}.body", out tiedTo);

        var stats = new SortedDictionary<string, long>(StringComparer.Ordinal);
        if (e.TryGetProperty("stats", out var list))
        {
            if (list.ValueKind != JsonValueKind.Object) Err(where, $"'stats' must be an object of names and amounts, not {Kind(list)}");
            else
                foreach (var p in list.EnumerateObject())
                    if (Points(list, p.Name, $"{where}.stats") is { } amount && !stats.TryAdd(p.Name, amount)) Err($"{where}.stats", $"'{p.Name}' is written twice");
        }
        var kind = new AgentKind(name)
        {
            Team = Str(e, "team", where), Tags = Texts(e, "tags", where) ?? [], Body = body, TiedTo = tiedTo, Behaviours = parts, Mind = archetype,
            Nerves = Str(e, "nerves", where), Stats = stats,
            CarrySlots = Small(e, "carrySlots", where), CarryCapacity = Number(e, "carryCapacity", where), ActionPoints = Small(e, "actionPoints", where),
        };
        if (_errors.Count != faults) return null;
        if (s.Sim.Kinds.Problem(kind, n => Names.Has(NameKind.Nerves, n)) is not { } wrong) return kind;
        Err(where, wrong);
        return null;
    }

    private AgentBody? ReadBody(JsonElement e, string where, out string? tiedTo)
    {
        tiedTo = null;
        var body = new AgentBody();
        if (!IsObject(e, where, ["stoppedBy", "seen", "tie", .. Keys(body)])) return null;
        Settings(e, body, where);
        if (Texts(e, "stoppedBy", where) is { } stops) body = body with { StoppedBy = stops };
        if (e.TryGetProperty("seen", out _))
        {
            var seen = new List<SeenIf>();
            foreach (var (x, at) in Parts(e, "seen", where))
            {
                var when = new SeenIf();
                if (IsObject(x, at, Keys(when))) Settings(x, when, at);
                if (new AgentBody { Seen = [when] }.Problem() is { } problem) Err(at, problem);
                seen.Add(when);
            }
            body = body with { Seen = seen };
        }
        if (e.TryGetProperty("tie", out var t))
        {
            string at = $"{where}.tie";
            var tie = new Tie();
            // (By number a thing cannot be named here: by its name.)
            string[] keys = Keys(tie).Where(k => k != "thing").ToArray();
            if (IsObject(t, at, ["thing", .. keys]))
            {
                foreach (var x in DataSetting.Of(typeof(Tie))) if (x.Key != "thing") Setting(t, x, tie, at);
                tiedTo = Str(t, "thing", at);
                if ((tiedTo == null) == (tie.Zone == null)) Err(at, "it is tied either to a 'thing' or to a 'zone'");
                foreach (string? zone in (string?[])[tie.Zone, tie.RestsIn])
                    if (zone != null && !Names.Has(NameKind.Zone, zone)) Err(at, $"unknown zone '{zone}'");
            }
            body = body with { Tie = tie };
        }
        return body;
    }

    // ---- settings of anything ----

    private static string[] Keys(object of) => DataSetting.Of(of.GetType()).Select(x => x.Key).ToArray();

    private void Settings(JsonElement e, object into, string where)
    {
        foreach (var x in DataSetting.Of(into.GetType())) Setting(e, x, into, where);
    }

    private void Setting(JsonElement e, DataSetting x, object into, string where)
    {
        if (!e.TryGetProperty(x.Key, out var v)) return;
        object? value = null;
        switch (x.Kind)
        {
            case DataSetting.Form.Whole: value = Small(e, x.Key, where); break;
            case DataSetting.Form.Number: value = Number(e, x.Key, where); break;
            case DataSetting.Form.Degrees: value = Number(e, x.Key, where) * Math.PI / 180; break;
            case DataSetting.Form.Flag: value = Bool(e, x.Key, where); break;
            case DataSetting.Form.Text: value = Str(e, x.Key, where); break;
            case DataSetting.Form.Gait:
                if (v.ValueKind == JsonValueKind.String && Enum.GetValues<Gait>().Where(g => g.ToString().ToLowerInvariant() == v.GetString()).ToArray() is [var gait]) value = gait;
                else Err(where, $"'{x.Key}' must be one of {string.Join(", ", Enum.GetNames<Gait>()).ToLowerInvariant()}");
                break;
            case DataSetting.Form.Direction:
                if (Facing.TryParse(v.ValueKind == JsonValueKind.String ? v.GetString()! : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : "", out int degrees)) value = Facing.ToRadians(degrees);
                else Err(where, $"'{x.Key}' must be \"n\", \"e\", \"s\", \"w\" or whole degrees clockwise from north");
                break;
            case DataSetting.Form.Cell:
                var at = new int[3];
                if (v.ValueKind == JsonValueKind.String)
                {
                    // (After a load a room may be another variant than when these rules were first read.)
                    if (s.LoadPending && s.Sim.RoomsIfAny?.MarkerCell(v.GetString()!) is { } cell) value = cell;
                    else if (s.Sim.World.Markers.TryGet(v.GetString()!, out var marker)) value = marker.Cell;
                    else Err(where, $"unknown marker '{v.GetString()}'");
                }
                else if (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() == 3 && Enumerable.Range(0, 3).All(i => v[i].ValueKind == JsonValueKind.Number && v[i].TryGetInt32(out at[i]))) value = new Int3(at[0], at[1], at[2]);
                else Err(where, $"'{x.Key}' must be the name of a marker, or three whole numbers such as [4, 1, 7]");
                break;
        }
        if (value == null) return; // told already
        // (A game's own behaviour may refuse a value itself.)
        try { x.Set(into, value); }
        catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is ArgumentException inner) { Err(where, $"'{x.Key}': {inner.Message}"); }
    }
}

internal static partial class ScenarioWriter
{
    private static decimal Points(long thousandths) => thousandths / 1000m;

    private static void WriteForceKind(Utf8JsonWriter w, Force f)
    {
        var standard = new Force(f.Name);
        w.WriteString("name", f.Name);
        if (f.Lifts != standard.Lifts) w.WriteNumber("lifts", f.Lifts);
        if (f.Reach != standard.Reach) w.WriteNumber("reach", f.Reach);
        if (f.Speed != standard.Speed) w.WriteNumber("speed", Points(f.Speed));
        if (f.Throws != standard.Throws) w.WriteNumber("throws", Points(f.Throws));
        if (f.Noise != standard.Noise) w.WriteNumber("noise", f.Noise);
    }

    private static void WriteNerves(Utf8JsonWriter w, NerveProfile p)
    {
        w.WriteString("name", p.Name);
        if (p.Capacity != new NerveProfile("").Capacity) w.WriteNumber("capacity", Points(p.Capacity));
        w.WriteStartArray("sources");
        foreach (var x in p.Sources)
        {
            var standard = new NerveSource(x.Cause);
            w.WriteStartObject();
            w.WriteString("cause", x.Cause.ToString().ToLowerInvariant());
            if (x.Who != null) w.WriteString("who", x.Who);
            if (x.Thing != null) w.WriteString("thing", x.Thing);
            if (x.Reaction != null) w.WriteString("reaction", x.Reaction);
            if (x.Level != 0) w.WriteNumber("level", x.Level);
            if (x.Within != standard.Within) w.WriteNumber("within", x.Within);
            if (x.PerSecond != 0) w.WriteNumber("perSecond", Points(x.PerSecond));
            if (x.Shock != 0) w.WriteNumber("shock", Points(x.Shock));
            if (x.Again != standard.Again) w.WriteString("again", ScenarioClock.FormatDuration(x.Again * 60L));
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("reactions");
        foreach (var r in p.Reactions)
        {
            w.WriteStartObject();
            w.WriteString("name", r.Name);
            w.WriteNumber("from", Points(r.From));
            w.WriteNumber("until", Points(r.Until));
            if (r.Tag != null) w.WriteString("tag", r.Tag);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static void WriteKind(Utf8JsonWriter w, AgentKinds all, AgentKind k)
    {
        w.WriteString("name", k.Name);
        if (k.Team != null) w.WriteString("team", k.Team);
        WriteTexts(w, "tags", k.Tags);
        if (k.Body is { } body)
        {
            w.WriteStartObject("body");
            WriteSettings(w, body, new AgentBody());
            WriteTexts(w, "stoppedBy", body.StoppedBy);
            if (body.Seen != null)
            {
                w.WriteStartArray("seen");
                foreach (var x in body.Seen)
                {
                    w.WriteStartObject();
                    WriteSettings(w, x, new SeenIf());
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }
            if (body.Tie is { } tie)
            {
                w.WriteStartObject("tie");
                if (k.TiedTo != null) w.WriteString("thing", k.TiedTo);
                WriteSettings(w, tie, new Tie(), "thing");
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }
        if (k.Behaviours.Count > 0)
        {
            w.WriteStartArray("behaviours");
            foreach (var part in k.Behaviours)
            {
                w.WriteStartObject();
                w.WriteString("name", part.Name);
                WriteSettings(w, part.Behaviour, all.NewBehaviour(part.Name)!);
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        WriteSettings(w, k.Mind, new NpcArchetype(), "name");
        if (k.Mind.Senses != SenseConfig.Default)
        {
            w.WriteStartObject("senses");
            WriteSettings(w, k.Mind.Senses, SenseConfig.Default);
            w.WriteEndObject();
        }
        if (k.Nerves != null) w.WriteString("nerves", k.Nerves);
        if (k.Stats.Count > 0)
        {
            w.WriteStartObject("stats");
            foreach (var (name, amount) in k.Stats) w.WriteNumber(name, Points(amount));
            w.WriteEndObject();
        }
        if (k.CarrySlots is { } slots) w.WriteNumber("carrySlots", slots);
        if (k.CarryCapacity is { } capacity) w.WriteNumber("carryCapacity", capacity);
        if (k.ActionPoints is { } points) w.WriteNumber("actionPoints", points);
    }

    private static void WriteTexts(Utf8JsonWriter w, string key, IReadOnlyList<string> texts)
    {
        if (texts.Count == 0) return;
        w.WriteStartArray(key);
        foreach (string t in texts) w.WriteStringValue(t);
        w.WriteEndArray();
    }

    /// <summary>The settings that are not as they would be if nothing was written.</summary>
    private static void WriteSettings(Utf8JsonWriter w, object of, object standard, string? not = null)
    {
        foreach (var x in DataSetting.Of(of.GetType()))
        {
            if (x.Key == not || x.Get(of) is not { } value || value.Equals(standard.GetType() == of.GetType() ? x.Get(standard) : null)) continue;
            switch (value)
            {
                case int n: w.WriteNumber(x.Key, n); break;
                case bool yes: w.WriteBoolean(x.Key, yes); break;
                case string text: w.WriteString(x.Key, text); break;
                case Gait gait: w.WriteString(x.Key, gait.ToString().ToLowerInvariant()); break;
                case Int3 c:
                    w.WriteStartArray(x.Key);
                    w.WriteNumberValue(c.X); w.WriteNumberValue(c.Y); w.WriteNumberValue(c.Z);
                    w.WriteEndArray();
                    break;
                case double a when x.Kind == DataSetting.Form.Direction: w.WriteString(x.Key, Facing.Text((int)Math.Round(180 - a * 180 / Math.PI))); break;
                case double a when x.Kind == DataSetting.Form.Degrees: w.WriteNumber(x.Key, Math.Round(a * 180 / Math.PI, 9)); break;
                case double d when double.IsFinite(d): w.WriteNumber(x.Key, d); break;
            }
        }
    }
}
