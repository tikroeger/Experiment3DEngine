using System.Globalization;
using System.Text.Json;

namespace Sim.Scenarios;

// Traps (section 28 of DESIGN.md) as part of scenario logic.
//
// What happens to a trap becomes an event of kind Trap, named as the trap: Value is the TrapNewsKind, Text its
// name in lower case ("setoff", "found"), Agent who set it off, disarmed or found it. Rules can give a trap an
// order and ask for its state (trap_is). Traps can be written in the description beside the rules, with the
// settings and lines of a level file; they are then the simulation's, which plays and saves them.
public sealed partial class Scenario
{
    // Those of the description, for ToJson and for a save that does not know them. (A trap a save holds is the save's, with its definition.)
    private readonly List<TrapDef> _ownTraps = new();

    private void AttachTraps()
    {
        Sim.TrapTold += news => PostFromSim(new ScenarioEvent(ScenarioEventKind.Trap, news.Trap.Name, news.Agent?.Id ?? -1, (long)news.Kind, Text: NewsName(news.Kind)));
        Sim.World.Loaded += PutOwnTraps;
    }

    internal static string NewsName(TrapNewsKind kind) => kind.ToString().ToLowerInvariant();
    internal static string StateName(TrapState state) => state.ToString().ToLowerInvariant();

    internal static TrapNewsKind? ParseNews(string text)
    {
        foreach (var kind in Enum.GetValues<TrapNewsKind>())
            if (NewsName(kind) == text) return kind;
        return null;
    }

    /// <summary>What a rule can do with a trap: reveal shows it to the agent of the event, mark to everybody.</summary>
    internal static readonly string[] TrapOrders = { "setoff", "arm", "disarm", "jam", "reveal", "mark" };

    internal void OrderTrap(string name, string order)
    {
        if (Sim.TrapNamed(name) is not { } trap) return;
        var agent = EventAgent;
        switch (order)
        {
            case "setoff": Sim.Traps.SetOff(trap, agent); break;
            case "arm": Sim.Traps.Arm(trap, agent); break;
            case "disarm": Sim.Traps.Disarm(trap, agent); break;
            case "jam": Sim.Traps.Jam(trap, agent); break;
            case "reveal": if (agent != null) Sim.Traps.Reveal(trap, agent); break;
            case "mark": Sim.Traps.Mark(trap); break;
        }
    }

    internal void AddTraps(List<TrapDef> traps)
    {
        _ownTraps.AddRange(traps);
        if (traps.Count > 0) PutOwnTraps();
    }

    private void PutOwnTraps()
    {
        foreach (var def in _ownTraps)
            if (Sim.TrapNamed(def.Name) == null) Sim.Traps.Add(def);
    }

    internal IReadOnlyList<TrapDef> OwnTraps => _ownTraps.ConvertAll(def => Sim.TrapNamed(def.Name)?.Def ?? def);
    internal bool IsOwnTrap(string name) => _ownTraps.Exists(def => def.Name == name);
}

internal static class ScenarioTraps
{
    private static readonly string[] Lists = { "when", "known", "area", "at" };

    /// <summary>The settings and lines of a trap, as in a level file. Null, with the faults noted, if there are any.</summary>
    public static TrapDef? Read(JsonElement e, string where, World world, Action<string, string> error)
    {
        if (e.ValueKind != JsonValueKind.Object)
        {
            error(where, "a trap must be an object");
            return null;
        }
        bool ok = true;
        void Fault(string at, string problem)
        {
            ok = false;
            error(at, problem);
        }

        string? name = null;
        var words = new List<TrapWord>();
        List<TrapEffect> doing = new(), back = new();
        var places = new TrapPlaces(world);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in e.EnumerateObject())
        {
            var v = p.Value;
            if (!seen.Add(p.Name)) { Fault(where, $"'{p.Name}' is written twice"); continue; }
            switch (p.Name)
            {
                case "name":
                    if (v.ValueKind == JsonValueKind.String) name = v.GetString();
                    else Fault(where, "'name' must be a text");
                    break;
                case "do" or "back":
                    if (v.ValueKind != JsonValueKind.Array) { Fault($"{where}.{p.Name}", "must be a list of lines such as \"shoot dart 1,2,3 dir=n\""); break; }
                    int i = 0;
                    foreach (var line in v.EnumerateArray())
                    {
                        string at = $"{where}.{p.Name}[{i++}]";
                        if (line.ValueKind != JsonValueKind.String) { Fault(at, "must be a line of text such as \"shoot dart 1,2,3 dir=n\""); continue; }
                        try { (p.Name == "do" ? doing : back).Add(TrapText.ReadEffect(line.GetString()!, places)); }
                        catch (TrapTextException x) { Fault(at, $"column {x.Column}: {x.Message}"); }
                    }
                    break;
                case "data":
                    if (v.ValueKind != JsonValueKind.Object) { Fault($"{where}.data", "must be an object of names and values"); break; }
                    foreach (var d in v.EnumerateObject())
                        if (Text(d.Value) is { } value) words.Add(Word("data." + d.Name, value));
                        else Fault($"{where}.data.{d.Name}", "must be a text, a number, true or false");
                    break;
                default:
                    string? text = Text(v);
                    if (v.ValueKind == JsonValueKind.Array && Array.IndexOf(Lists, p.Name) >= 0)
                    {
                        var parts = v.EnumerateArray().Select(Text).ToArray();
                        if (parts.Length > 0 && !parts.Contains(null)) text = string.Join(p.Name == "area" ? ';' : ',', parts);
                    }
                    if (text == null) Fault($"{where}.{p.Name}", Array.IndexOf(Lists, p.Name) >= 0 ? "must be a text or a list of texts" : "must be a text, a number, true or false");
                    else words.Add(Word(p.Name, text));
                    break;
            }
        }
        if (name == null)
        {
            if (!seen.Contains("name")) Fault(where, "'name' is missing");
            return null;
        }
        if (!ok) return null;
        try { return TrapText.Finish(TrapText.ReadHead(name, 1, words, 0, places) with { Do = doing.ToArray(), Back = back.ToArray() }, 1); }
        catch (TrapTextException x)
        {
            Fault(where, x.Message);
            return null;
        }

        static TrapWord Word(string key, string value) => new(key + "=" + value, 1, key.Length);

        static string? Text(JsonElement v) => v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };
    }

    public static void Write(Utf8JsonWriter w, TrapDef def)
    {
        w.WriteString("name", def.Name);
        foreach (var (key, value) in TrapText.Settings(def))
        {
            if (key.StartsWith("data.", StringComparison.Ordinal)) continue;
            if (value is "true" or "false") w.WriteBoolean(key, value == "true");
            else if (key is "need" or "uses" or "notice" or "avoid" && int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n)) w.WriteNumber(key, n);
            else if (Array.IndexOf(Lists, key) >= 0)
            {
                w.WriteStartArray(key);
                foreach (string part in value.Split(key == "area" ? ';' : ',')) w.WriteStringValue(part);
                w.WriteEndArray();
            }
            else w.WriteString(key, value);
        }
        if (def.Data.Count > 0)
        {
            w.WriteStartObject("data");
            foreach (var (key, value) in def.Data) w.WriteString(key, value);
            w.WriteEndObject();
        }
        Lines("do", def.Do);
        Lines("back", def.Back);

        void Lines(string key, IReadOnlyList<TrapEffect> effects)
        {
            if (effects.Count == 0) return;
            w.WriteStartArray(key);
            foreach (var effect in effects) w.WriteStringValue(TrapText.Write(effect));
            w.WriteEndArray();
        }
    }
}
