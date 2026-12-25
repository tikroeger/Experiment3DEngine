using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

/// <summary>Where a sound goes, each with a loudness of its own. The order is that of the buses in <see cref="SoundBuses"/>.</summary>
public enum SoundBus { Machines, Alarms, Ambience, Interface, Music }

/// <summary>A named sound: one file, or several takes of the same thing that are played by turns.</summary>
public sealed record SoundDef(string Name)
{
    public string About { get; init; } = "";
    /// <summary>Files in Game/sounds.</summary>
    public string[] Takes { get; init; } = Array.Empty<string>();
    public bool Loop { get; init; }
    /// <summary>How far away it can still be heard, in metres; 0 for what has no place.</summary>
    public float Reach { get; init; }
    /// <summary>How loud it is by itself, in dB on top of what a voice says.</summary>
    public float Loud { get; init; }
    /// <summary>The longest take. A player is taken for that long.</summary>
    public float Seconds { get; init; }
    /// <summary>For a loop made of beats: how many there are in a second when it is played as it is.</summary>
    public float Rate { get; init; }
    /// <summary>The lowest and highest pitch in it, in Hz.</summary>
    public (float Low, float High) Band { get; init; }
}

/// <summary>A curve through points (value, result), straight between them and level beyond the last. Below the first there is nothing.</summary>
public sealed class SoundCurve
{
    private readonly float[] _at, _is;
    public SoundCurve(params (float At, float Is)[] points)
    {
        if (points.Length == 0) throw new FormatException("a curve needs a point");
        for (int i = 1; i < points.Length; i++)
            if (points[i].At <= points[i - 1].At) throw new FormatException($"the points of a curve go up: {points[i].At} comes after {points[i - 1].At}");
        (_at, _is) = (points.Select(p => p.At).ToArray(), points.Select(p => p.Is).ToArray());
    }

    /// <summary>From here on there is something.</summary>
    public float Begins => _at[0];

    public float Of(float value)
    {
        int last = _at.Length - 1;
        if (value <= _at[0]) return _is[0];
        if (value >= _at[last]) return _is[last];
        int i = 1;
        while (_at[i] < value) i++;
        return _is[i - 1] + (_is[i] - _is[i - 1]) * (value - _at[i - 1]) / (_at[i] - _at[i - 1]);
    }
}

/// <summary>A curve and the value it follows. The name "speed" is the speed of the machine, in thousandths of a turn a second.</summary>
public readonly record struct SoundRule(int Value, SoundCurve Curve);

/// <summary>One sound within a voice: beats at places in the turn, a loop that follows a value, or a single sound when a value rises or falls.</summary>
public sealed record LayerDef(SoundDef Sound)
{
    /// <summary>In dB, before the rules.</summary>
    public float Loud { get; init; }
    /// <summary>Each adds its dB. Where one of them has nothing, the layer is silent.</summary>
    public SoundRule[] Level { get; init; } = Array.Empty<SoundRule>();
    /// <summary>Each multiplies how fast, and so how high, it is played.</summary>
    public SoundRule[] Rate { get; init; } = Array.Empty<SoundRule>();

    /// <summary>For beats: places in the turn, or in <see cref="Every"/> turns, so that a rhythm may be longer than a turn. Null for a loop.</summary>
    public double[]? At { get; init; }
    public double Every { get; init; } = 1;
    /// <summary>Beats by the clock and not by the turn, for a machine that does not turn: how many turns a second it is taken to make.</summary>
    public SoundRule? Clock { get; init; }
    /// <summary>A loop of the same beats, for when they come too fast to be told apart.</summary>
    public SoundDef? Roll { get; init; }

    /// <summary>Played once when the value comes up to this, or falls below it.</summary>
    public (int Value, float Mark)? Rises { get; init; }
    public (int Value, float Mark)? Falls { get; init; }

    /// <summary>It tells of something that is wrong: when there are too many sounds, it stays.</summary>
    public bool Warns { get; init; }
    public SoundBus Bus { get; init; }
    public bool IsLoop => At == null && Rises == null && Falls == null;
}

/// <summary>All that one kind of machine can be heard to do.</summary>
public sealed record VoiceDef(string Name, LayerDef[] Layers)
{
    public string About { get; init; } = "";
    /// <summary>The names of the values its layers follow; a rule holds the place in here.</summary>
    public string[] Values { get; init; } = Array.Empty<string>();
    /// <summary>By how many dB everything that warns of nothing steps back while this value is up: for what must not be missed.</summary>
    public SoundRule? Hushes { get; init; }
}

/// <summary>What a condition is called on the screen, and how it is told from the others.</summary>
public sealed record ConditionDef(string Name, string Title, string Hint, string Band, string Rhythm);

/// <summary>All sounds and voices, read from two files: bank.json says what files there are, voices.json what is done with them.</summary>
public sealed class SoundBank
{
    /// <summary>The value every voice has: the speed, in thousandths of a turn a second.</summary>
    public const string Speed = "speed";

    public IReadOnlyDictionary<string, SoundDef> Sounds { get; private init; } = new Dictionary<string, SoundDef>();
    public IReadOnlyDictionary<string, VoiceDef> Voices { get; private init; } = new Dictionary<string, VoiceDef>();
    public IReadOnlyDictionary<string, ConditionDef> Conditions { get; private init; } = new Dictionary<string, ConditionDef>();

    /// <summary>Reads both files, or says in a sentence what is wrong with them and where.</summary>
    public static SoundBank Read(string bank, string voices)
    {
        var sounds = new Dictionary<string, SoundDef>();
        var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        using (var file = JsonDocument.Parse(bank, options))
            foreach (var s in file.RootElement.GetProperty("sounds").EnumerateObject())
                sounds[s.Name] = At(s.Name, () => ReadSound(s.Name, s.Value));

        var made = new Dictionary<string, VoiceDef>();
        var conditions = new Dictionary<string, ConditionDef>();
        using (var file = JsonDocument.Parse(voices, options))
        {
            foreach (var v in file.RootElement.GetProperty("voices").EnumerateObject())
            {
                var values = new List<string> { Speed };
                int n = 0;
                var layers = v.Value.GetProperty("layers").EnumerateArray().Select(l => At($"{v.Name}, layer {++n}", () => ReadLayer(l, sounds, values))).ToArray();
                var hushes = At(v.Name, () => ReadHush(v.Value, values));
                made[v.Name] = new VoiceDef(v.Name, layers) { About = Text(v.Value, "about"), Values = values.ToArray(), Hushes = hushes };
            }
            if (file.RootElement.TryGetProperty("conditions", out var all))
                foreach (var c in all.EnumerateObject())
                    conditions[c.Name] = new ConditionDef(c.Name, Text(c.Value, "title"), Text(c.Value, "hint"), Text(c.Value, "band"), Text(c.Value, "rhythm"));
        }
        return new SoundBank { Sounds = sounds, Voices = made, Conditions = conditions };
    }

    private static T At<T>(string where, Func<T> read)
    {
        try { return read(); }
        catch (Exception e) when (e is FormatException or InvalidOperationException or KeyNotFoundException) { throw new InvalidDataException($"{where}: {e.Message}"); }
    }

    private static SoundDef ReadSound(string name, JsonElement s)
    {
        Known(s, "about", "takes", "loop", "reach", "loud", "seconds", "rate", "band", "origin");
        var band = s.TryGetProperty("band", out var b) ? (b[0].GetSingle(), b[1].GetSingle()) : (20f, 20000f);
        var takes = s.GetProperty("takes").EnumerateArray().Select(t => t.GetString()!).ToArray();
        if (takes.Length == 0) throw new FormatException("a sound needs a take");
        return new SoundDef(name)
        {
            About = Text(s, "about"), Takes = takes, Loop = s.TryGetProperty("loop", out var loop) && loop.GetBoolean(),
            Reach = Number(s, "reach", 0), Loud = Number(s, "loud", 0), Seconds = Number(s, "seconds", 1), Rate = Number(s, "rate", 0), Band = band,
        };
    }

    private static int ValueOf(string name, List<string> values)
    {
        int i = values.IndexOf(name);
        if (i >= 0) return i;
        values.Add(name);
        return values.Count - 1;
    }

    private static SoundRule ReadRule(JsonProperty p, List<string> values) =>
        new(ValueOf(p.Name, values), new SoundCurve(p.Value.EnumerateArray().Select(x => (x[0].GetSingle(), x[1].GetSingle())).ToArray()));

    private static SoundRule? ReadHush(JsonElement voice, List<string> values)
    {
        Known(voice, "about", "layers", "hushes");
        if (!voice.TryGetProperty("hushes", out var h)) return null;
        var rule = ReadRule(h.EnumerateObject().Single(), values);
        return rule.Curve.Of(float.MaxValue) < 0 ? rule : throw new FormatException("'hushes' says by how many dB the others go down, so it is less than 0");
    }

    private static LayerDef ReadLayer(JsonElement l, Dictionary<string, SoundDef> sounds, List<string> values)
    {
        Known(l, "sound", "loud", "level", "rate", "at", "every", "clock", "roll", "rises", "falls", "warns", "bus", "about");
        SoundDef Sound(string key) => sounds.TryGetValue(l.GetProperty(key).GetString()!, out var s) ? s : throw new FormatException($"there is no sound '{l.GetProperty(key).GetString()}'");
        int Value(string name) => ValueOf(name, values);
        SoundRule Rule(JsonProperty p) => ReadRule(p, values);
        SoundRule[] Rules(string key) => l.TryGetProperty(key, out var r) ? r.EnumerateObject().Select(Rule).ToArray() : Array.Empty<SoundRule>();
        (int, float)? Mark(string key) => l.TryGetProperty(key, out var m) ? m.EnumerateObject().Select(p => (Value(p.Name), p.Value.GetSingle())).Single() : null;

        double[]? at = l.TryGetProperty("at", out var places) ? places.EnumerateArray().Select(p => p.GetDouble()).ToArray() : null;
        double every = Number(l, "every", 1);
        if (every <= 0) throw new FormatException("'every' has to be more than 0");
        if (at != null && (at.Length == 0 || at.Any(a => a < 0 || a >= every))) throw new FormatException($"the places of beats lie from 0 to {every}");
        var layer = new LayerDef(Sound("sound"))
        {
            Loud = Number(l, "loud", 0), Level = Rules("level"), Rate = Rules("rate"), At = at, Every = every,
            Clock = Rules("clock") is { Length: > 0 } clock ? clock[0] : null, Roll = l.TryGetProperty("roll", out _) ? Sound("roll") : null,
            Rises = Mark("rises"), Falls = Mark("falls"), Warns = l.TryGetProperty("warns", out var w) && w.GetBoolean(),
            Bus = l.TryGetProperty("bus", out var bus) ? Enum.Parse<SoundBus>(bus.GetString()!) : SoundBus.Machines,
        };
        if (layer.IsLoop != layer.Sound.Loop) throw new FormatException(layer.IsLoop ? $"'{layer.Sound.Name}' is no loop, so it needs 'at', 'rises' or 'falls'" : $"'{layer.Sound.Name}' is a loop and cannot be a beat");
        if (layer.Roll is { } roll && (!roll.Loop || roll.Rate <= 0)) throw new FormatException($"'{roll.Name}' is not a loop of beats with a rate");
        return layer;
    }

    /// <summary>A slip of the pen in a name would go unnoticed otherwise: a machine would only be a little too quiet.</summary>
    private static void Known(JsonElement e, params string[] names)
    {
        foreach (var p in e.EnumerateObject())
            if (!names.Contains(p.Name)) throw new FormatException($"'{p.Name}' is not known here");
    }

    private static string Text(JsonElement e, string key) => e.TryGetProperty(key, out var t) ? t.GetString()! : "";
    private static float Number(JsonElement e, string key, float otherwise) => e.TryGetProperty(key, out var n) ? n.GetSingle() : otherwise;
}
