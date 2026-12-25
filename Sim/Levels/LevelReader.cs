using System.Globalization;
using System.Text;

namespace Sim.Levels;

/// <summary>A mistake in a level file, with the place it was found (both counted from 1).</summary>
public sealed class LevelFormatException : Exception
{
    public LevelFormatException(string file, int line, int column, string problem)
        : base($"{file}({line},{column}): {problem}")
    {
        File = file;
        Line = line;
        Column = column;
        Problem = problem;
    }

    /// <summary>The name the text was read under.</summary>
    public string File { get; }
    public int Line { get; }
    public int Column { get; }
    /// <summary>The message without the position.</summary>
    public string Problem { get; }
}

public sealed class LevelReadOptions
{
    /// <summary>What to call the text in error messages; usually the file name.</summary>
    public string SourceName { get; set; } = "level";
    /// <summary>The table the level's materials are looked up in and added to; the default table if null.</summary>
    public MaterialTable? Materials { get; set; }
    /// <summary>For games whose worlds need more than a material table to be made.</summary>
    public Func<MaterialTable, World>? NewWorld { get; set; }
    /// <summary>Gives the text of a prefab that the file stamps but does not define itself, or null if there is none.</summary>
    public Func<string, string?>? Prefabs { get; set; }
}

/// <summary>Reads the level text format described in DESIGN.md ("Levels as text").</summary>
public static class LevelReader
{
    public const int FormatVersion = 1;
    /// <summary>Limits that catch typing mistakes; the design target is 128 × 32 × 128.</summary>
    public const int MaxWidth = 1024, MaxHeight = 256;
    /// <summary>The ambient temperatures a level file can say, in °C, and the highest conductivity of a material.</summary>
    public const int MinAmbient = -1000, MaxAmbient = 10000, MaxConductivity = 127;

    public static Level Read(string text, LevelReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        options ??= new LevelReadOptions();
        var shared = new Shared(options.Materials ?? MaterialTable.CreateDefault(), options);
        try
        {
            // The level's world comes first: its prefabs know the same entity types as it does.
            shared.Root = options.NewWorld != null ? options.NewWorld(shared.Materials) : new World(shared.Materials);
            return new Parser(shared, options.SourceName, text, prefabFile: false).ParseFile();
        }
        catch
        {
            // A level that could not be read leaves the table it was given as it found it.
            shared.TakeMaterialsBack();
            throw;
        }
    }

    /// <summary>
    /// Reads a level file. Prefabs it does not define are looked for as <c>name.level</c>
    /// next to it and in a folder <c>prefabs</c> next to it, unless the options say otherwise.
    /// </summary>
    public static Level Load(string path, LevelReadOptions? options = null)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var o = new LevelReadOptions
        {
            SourceName = options?.SourceName is { } s && s != "level" ? s : Path.GetFileName(path),
            Materials = options?.Materials,
            NewWorld = options?.NewWorld,
            Prefabs = options?.Prefabs ?? (name =>
            {
                if (!IsKey(name) || name.Contains('/') || name.Contains("..")) return null;
                foreach (var candidate in new[] { Path.Combine(dir, name + ".level"), Path.Combine(dir, "prefabs", name + ".level") })
                    if (File.Exists(candidate)) return File.ReadAllText(candidate);
                return null;
            }),
        };
        return Read(File.ReadAllText(path), o);
    }

    /// <summary>
    /// True for text that can stand as the name of a zone, marker, route, prefab or object
    /// type, or as a tag: not empty, no comma, no line break, not starting with <c>@</c>.
    /// Names with spaces are written in double quotes. The name of the level itself is free
    /// text and need not be one of these.
    /// </summary>
    public static bool IsName(string text)
    {
        if (text.Length == 0 || text[0] == '@') return false;
        foreach (char c in text)
            if (c == ',' || char.IsControl(c)) return false;
        return true;
    }

    /// <summary>True for text that can stand as a key: letters, digits and <c>_ - . : /</c>.</summary>
    public static bool IsKey(string text)
    {
        if (text.Length == 0) return false;
        foreach (char c in text)
            if (!(char.IsLetterOrDigit(c) || c is '_' or '-' or '.' or ':' or '/')) return false;
        return !text.StartsWith("//", StringComparison.Ordinal);
    }

    private sealed class Shared
    {
        public Shared(MaterialTable materials, LevelReadOptions options)
        {
            Materials = materials;
            Options = options;
            _materialsBefore = materials.Count;
        }

        public MaterialTable Materials { get; }
        public LevelReadOptions Options { get; }
        /// <summary>The world of the level being read.</summary>
        public World Root = null!;
        private readonly int _materialsBefore;
        private readonly List<MaterialDef> _changed = new();

        public void Add(MaterialDef def) => Materials.Add(def);

        public void Override(MaterialDef def)
        {
            ushort id = Materials.Id(def.Name);
            if (id < _materialsBefore) _changed.Add(Materials[id]);
            Materials.Override(def);
        }

        public void TakeMaterialsBack()
        {
            Materials.RemoveFrom(_materialsBefore);
            for (int i = _changed.Count - 1; i >= 0; i--) Materials.Override(_changed[i]);
            _changed.Clear();
        }

        public Dictionary<string, Level> ExternalPrefabs { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Loading { get; } = new(StringComparer.Ordinal);
    }

    /// <param name="Quoted">Written with quotes: never a word of the format, always a name or a value.</param>
    private readonly record struct Token(string Text, int Col, int Eq, bool Quoted = false)
    {
        public bool IsPair => Eq > 0;
        public string Key => Text[..Eq];
        public string Value => Text[(Eq + 1)..];
    }

    /// <summary>One level being put together: the file itself, or a prefab defined inside it.</summary>
    private sealed class Body
    {
        public string? PrefabName;
        public int StartLine;
        public Level? Level;
        public World? World;
        public string Name = "";
        public Int3? Size;
        public Int3 Origin;
        public bool OriginGiven;
        public readonly SortedDictionary<string, string> Settings = new(StringComparer.Ordinal);
        public readonly List<(string Name, int Line, int Col)> References = new();
        /// <summary>For each trap the line it came from: its own, or the one that stamped it.</summary>
        public readonly Dictionary<string, (int Line, int Col)> Traps = new(StringComparer.Ordinal);
        /// <summary>For a prefab made from another one: that one's name, and the zones, markers and routes it has from it and did not replace yet.</summary>
        public string? From;
        public readonly HashSet<(string Kind, string Name)> Inherited = new();
    }

    private sealed class Parser
    {
        private readonly Shared _shared;
        private readonly string _source;
        private readonly bool _prefabFile;
        private readonly string[] _lines;
        private readonly MaterialTable _mats;
        private readonly Dictionary<char, (CellKind Kind, int Line)> _cells = new();
        private readonly Dictionary<char, (ushort Mat, int Line)> _walls = new();
        private readonly Legend _legend = new();
        private readonly Dictionary<string, Level> _prefabs = new(StringComparer.Ordinal);
        private int _li;

        public Parser(Shared shared, string source, string text, bool prefabFile)
        {
            _shared = shared;
            _source = source;
            _prefabFile = prefabFile;
            _mats = shared.Materials;
            _lines = text.Split('\n');
            for (int i = 0; i < _lines.Length; i++) _lines[i] = _lines[i].TrimEnd('\r');
            _cells['.'] = (default, 0);
            _walls['.'] = (MaterialTable.Air, 0);
        }

        private int LineNo => _li + 1;

        private LevelFormatException Error(int line, int col, string problem) => new(_source, line, col, problem);
        private LevelFormatException Error(Token t, string problem) => new(_source, LineNo, t.Col, problem);
        private LevelFormatException ErrorAtEnd(string problem) => new(_source, LineNo, _lines[_li].TrimEnd().Length + 1, problem);

        // ---- the file ----

        public Level ParseFile()
        {
            List<Token> toks = new();
            while (_li < _lines.Length && (toks = Tokenize()).Count == 0) _li++;
            if (_li >= _lines.Length) throw Error(1, 1, $"the file is empty; it must start with 'level {FormatVersion}'");
            if (toks[0].Text != "level")
                throw Error(toks[0], $"expected 'level {FormatVersion}' as the first line, found '{toks[0].Text}'");
            if (toks.Count != 2) throw ErrorAtEnd($"expected 'level {FormatVersion}'");
            if (toks[1].Text != "1")
                throw Error(toks[1], $"this is format version '{toks[1].Text}'; this program reads version {FormatVersion}");
            _li++;

            var body = new Body { StartLine = 1, World = _prefabFile ? null : _shared.Root };
            ParseBody(body);
            if (body.Level == null)
            {
                int last = _lines.Length;
                while (last > 1 && _lines[last - 1].Trim().Length == 0) last--;
                throw Error(last, 1, "the level has no 'size <x> <y> <z>' line");
            }
            foreach (var (k, v) in _legend.Cells) body.Level.Legend.Cells[k] = v;
            foreach (var (k, v) in _legend.Walls) body.Level.Legend.Walls[k] = v;
            return body.Level;
        }

        private Level Ensure(Body body, Token at)
        {
            if (body.Level != null) return body.Level;
            if (body.Size is not { } size)
                throw Error(at, $"'{at.Text}' needs to know how large the {(body.PrefabName == null ? "level" : "prefab")} is: put 'size <x> <y> <z>' above it");
            var world = body.World ??= NewWorld(body);
            var max = new Int3(body.Origin.X + size.X - 1, body.Origin.Y + size.Y - 1, body.Origin.Z + size.Z - 1);
            body.Level = new Level(world, new Box3(body.Origin, max)) { Name = body.Name };
            foreach (var (k, v) in body.Settings) body.Level.Settings[k] = v;
            return body.Level;
        }

        /// <summary>A world for a prefab: the level's materials and entity types, nothing else of it.</summary>
        private World NewWorld(Body body) => new(_mats, _shared.Root.EntityDefs);

        private void ParseBody(Body body)
        {
            for (; _li < _lines.Length; _li++)
            {
                var toks = Tokenize();
                if (toks.Count == 0) continue;
                var head = toks[0];
                switch (head.Text)
                {
                    case "end":
                        if (body.PrefabName != null && toks.Count == 2 && toks[1].Text == "prefab")
                        {
                            Finish(body, head);
                            return;
                        }
                        throw Error(head, toks.Count == 2 && toks[1].Text == "prefab"
                            ? "'end prefab' without a prefab being open"
                            : "'end' without a block being open");
                    case "level":
                        throw Error(head, "'level' may only be the first line of a file");
                    case "name":
                        Count(toks, 2, 2, "name <text>");
                        body.Name = toks[1].Text;
                        if (body.Level != null) body.Level.Name = body.Name;
                        break;
                    case "size":
                        ParseSize(body, toks);
                        break;
                    case "origin":
                        Count(toks, 2, 2, "origin <x>,<y>,<z>");
                        if (body.From != null) throw Error(head, $"'{body.PrefabName}' has its origin from '{body.From}'");
                        if (body.Level != null) throw Error(head, "'origin' must come before the first thing placed in the level");
                        if (body.OriginGiven) throw Error(head, "'origin' is given twice");
                        body.Origin = Cell(toks[1]);
                        body.OriginGiven = true;
                        CheckExtent(body, toks[1]);
                        break;
                    case "ambient":
                        Count(toks, 2, 2, "ambient <degrees Celsius>");
                        NotInPrefab(body, head);
                        float celsius = Float(toks[1], "a temperature in °C");
                        if (celsius is < MinAmbient or > MaxAmbient) throw Error(toks[1], $"a temperature of {toks[1].Text} °C is out of range");
                        (body.World ??= NewWorld(body)).AmbientCelsius = celsius;
                        break;
                    case "set":
                        NotInPrefab(body, head);
                        if (toks.Count < 2) throw ErrorAtEnd("expected 'set <key>=<value> …'");
                        foreach (var (k, v, _) in Pairs(null, toks, 1, "set <key>=<value> …"))
                        {
                            body.Settings[k] = v;
                            if (body.Level != null) body.Level.Settings[k] = v;
                        }
                        break;
                    case "material":
                        ParseMaterial(toks);
                        break;
                    case "legend":
                        Count(toks, 1, 1, "legend");
                        ParseLegend();
                        break;
                    case "layer":
                    case "plan":
                        ParseGrid(Ensure(body, head), toks, head.Text == "plan");
                        break;
                    case "fill":
                        ParseFill(Ensure(body, head), toks);
                        break;
                    case "box":
                        ParseBox(Ensure(body, head), toks);
                        break;
                    case "wall":
                        ParseWall(Ensure(body, head), toks);
                        break;
                    case "stairs":
                        ParseStairs(Ensure(body, head), toks);
                        break;
                    case "prefab":
                        ParsePrefab(body, toks);
                        break;
                    case "without":
                        ParseWithout(body, toks);
                        break;
                    case "stamp":
                        ParseStamp(Ensure(body, head), toks);
                        foreach (var t in body.Level!.Traps) body.Traps.TryAdd(t.Name, (LineNo, toks[1].Col));
                        break;
                    case "room":
                        NotInPrefab(body, head);
                        if (_prefabFile) throw Error(head, "'room' belongs to a level: whoever stamps this file as a prefab would get the first variant and no room");
                        ParseRoom(Ensure(body, head), toks);
                        foreach (var t in body.Level!.Traps) body.Traps.TryAdd(t.Name, (LineNo, toks[1].Col));
                        break;
                    case "zone":
                        ParseZone(body, Ensure(body, head), toks);
                        break;
                    case "marker":
                        ParseMarker(body, Ensure(body, head), toks);
                        break;
                    case "route":
                        ParseRoute(body, Ensure(body, head), toks);
                        break;
                    case "object":
                        ParseObject(body, Ensure(body, head), toks);
                        break;
                    case "trap":
                        ParseTrap(body, Ensure(body, head), toks);
                        break;
                    default:
                        throw Error(head, $"unknown statement '{head.Text}'; expected one of: name, size, origin, ambient, set, material, legend, " +
                                          "layer, plan, fill, box, wall, stairs, prefab, without, stamp, room, zone, marker, route, object, trap");
                }
            }
            if (body.PrefabName != null)
                throw Error(body.StartLine, 1, $"prefab '{body.PrefabName}' is never closed: 'end prefab' is missing");
            Finish(body, null);
        }

        /// <summary>Checks the references of a finished level or prefab.</summary>
        private void Finish(Body body, Token? at)
        {
            if (body.Level == null)
            {
                if (body.Size == null)
                {
                    if (body.PrefabName != null) throw Error(at!.Value, $"prefab '{body.PrefabName}' has no 'size <x> <y> <z>' line");
                    return;
                }
                Ensure(body, default); // sized but empty
            }
            foreach (var (name, line, col) in body.References)
                if (!body.Level!.HasName(name))
                    throw Error(line, col, $"'@{name}' refers to nothing: there is no marker, zone, route or object named '{name}'{Known(body.Level)}");
            // What it has from another prefab may refer to what was taken out of it.
            if (body.From != null && body.Level!.BrokenReferences() is { Count: > 0 } broken)
                throw Error(body.StartLine, 1, $"in prefab '{body.PrefabName}' something from '{body.From}' refers to what is not there any more: {string.Join("; ", broken)}");
            // Its routes go by the markers as they are now.
            foreach (var (_, name) in body.Inherited.Where(i => i.Kind == "route").ToList())
                if (body.Level!.Routes[name] is var r && r.Points.Any(p => p.Marker != null))
                    body.Level.Routes.Set(new Route(name, r.Points.Select(p => p.Marker != null && body.Level.Markers.TryGet(p.Marker, out var m) ? new RoutePoint(m.Cell, m.Facing, m.Name) : p), r.Data));
            if (body.PrefabName == null && !_prefabFile) CheckTraps(body);
        }

        /// <summary>In the finished level the names in its traps have to mean something. (A prefab may speak of what the level has.)</summary>
        private void CheckTraps(Body body)
        {
            var level = body.Level!;
            if (level.Traps.Count == 0) return;
            var handles = level.Objects.SelectMany(LevelTraps.Handles).ToHashSet(StringComparer.Ordinal);
            foreach (var trap in level.Traps)
            {
                var (line, col) = body.Traps[trap.Name];
                foreach (string name in TrapText.Entities(trap))
                    if (!handles.Contains(name) && !level.World.EntityDefs.TryGet(name, out _))
                        throw Error(line, col, $"trap '{trap.Name}' speaks of '{name}', but no object has name={name} and none is of that type" +
                                               (handles.Count == 0 ? "" : $" (there are: {string.Join(", ", handles.Order(StringComparer.Ordinal).Take(30))}{(handles.Count > 30 ? ", …" : "")})"));
                foreach (var e in trap.Do.Concat(trap.Back))
                    if (e.Kind == TrapEffectKind.Trap && !level.HasTrap(e.Name))
                        throw Error(line, col, $"trap '{trap.Name}' speaks of trap '{e.Name}', which the level does not have (traps: {string.Join(", ", level.Traps.Select(t => t.Name).Take(30))})");
            }
        }

        private static string Known(Level level)
        {
            var names = level.Markers.All.Select(m => m.Name).Concat(level.Zones.All.Select(z => z.Name)).Concat(level.Routes.All.Select(r => r.Name))
                .Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
            return names.Count == 0 ? " (nothing is named yet)" : " (names: " + string.Join(", ", names.Take(30)) + (names.Count > 30 ? ", …" : "") + ")";
        }

        private void NotInPrefab(Body body, Token head)
        {
            if (body.PrefabName != null) throw Error(head, $"'{head.Text}' belongs to the level, not to a prefab");
        }

        // ---- header statements ----

        private void ParseSize(Body body, List<Token> toks)
        {
            Count(toks, 4, 4, "size <x> <y> <z>");
            if (body.From != null) throw Error(toks[0], $"'{body.PrefabName}' has its size from '{body.From}'");
            if (body.Size != null) throw Error(toks[0], "'size' is given twice");
            int x = Int(toks[1], "the width (cells along x)", 1, MaxWidth);
            int y = Int(toks[2], "the height (cells along y)", 1, MaxHeight);
            int z = Int(toks[3], "the depth (cells along z)", 1, MaxWidth);
            body.Size = new Int3(x, y, z);
            CheckExtent(body, toks[0]);
        }

        /// <summary>A level stays far enough from the ends of the number range that counting past its edges cannot go wrong.</summary>
        private void CheckExtent(Body body, Token at)
        {
            var o = body.Origin;
            var s = body.Size ?? new Int3(1, 1, 1);
            const int max = Level.MaxCoordinate;
            if (o.X < -max || o.Y < -max || o.Z < -max || (long)o.X + s.X - 1 > max || (long)o.Y + s.Y - 1 > max || (long)o.Z + s.Z - 1 > max)
                throw Error(at, $"with origin {CellText.Of(o)}" + (body.Size == null ? "" : $" and size {s.X} {s.Y} {s.Z}") +
                                $" the level would reach beyond {-max} to {max}, the furthest a level may lie on any axis");
        }

        private void ParseMaterial(List<Token> toks)
        {
            const string usage = "material <name> [kind=solid|granular|liquid|gas] [color=<r>,<g>,<b>] [destructible=true|false] [repose=0..255] [wade=0..255] [conductivity=0..127] [drain=0..255] [grated=true|false] [sifts=true|false]";
            if (toks.Count < 3) throw ErrorAtEnd($"expected '{usage}'");
            string name = toks[1].Text;
            if (name.Length == 0) throw Error(toks[1], "a material needs a name");
            bool exists = _mats.TryId(name, out ushort id);
            if (exists && id == MaterialTable.Air) throw Error(toks[1], "'air' cannot be changed");
            MaterialKind? kind = null;
            (float R, float G, float B)? color = null;
            bool? destructible = null, grated = null, sifts = null;
            byte? repose = null, wade = null, conductivity = null, drain = null;
            int? insulation = null;
            foreach (var (key, value, t) in Pairs(null, toks, 2, usage))
            {
                switch (key)
                {
                    case "kind":
                        kind = value switch
                        {
                            "solid" => MaterialKind.Solid, "granular" => MaterialKind.Granular, "liquid" => MaterialKind.Liquid, "gas" => MaterialKind.Gas,
                            _ => throw Error(t, $"unknown kind '{value}'; expected solid, granular, liquid or gas"),
                        };
                        break;
                    case "color":
                        var parts = value.Split(',');
                        float[] c = new float[3];
                        bool ok = parts.Length == 3;
                        for (int i = 0; ok && i < 3; i++)
                            ok = float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out c[i]) && c[i] is >= 0 and <= 1;
                        if (!ok) throw Error(t, $"expected color=<r>,<g>,<b> with three numbers from 0 to 1, found '{value}'");
                        color = (c[0], c[1], c[2]);
                        break;
                    case "destructible":
                        destructible = YesOrNo(t, value);
                        break;
                    case "grated": grated = YesOrNo(t, value); break;
                    case "sifts": sifts = YesOrNo(t, value); break;
                    case "repose": repose = ByteOf(t, value, 255); break;
                    case "wade": wade = ByteOf(t, value, 255); break;
                    case "drain": drain = ByteOf(t, value, 255); break;
                    case "conductivity": conductivity = ByteOf(t, value, MaxConductivity); break;
                    case "insulation":
                        insulation = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int times) && times is >= 1 and <= ThermalSim.MaxInsulation
                            ? times : throw Error(t, $"expected insulation=<whole number from 1 to {ThermalSim.MaxInsulation}>, found '{value}'");
                        break;
                    default:
                        throw Error(t, $"unknown material setting '{key}'; expected kind, color, destructible, repose, wade, conductivity, insulation, drain, grated or sifts");
                }
            }

            MaterialDef def;
            if (exists)
            {
                def = _mats[id];
                if (kind is { } k && k != def.Kind)
                    throw Error(toks[1], $"material '{name}' is {def.Kind.ToString().ToLowerInvariant()} and cannot become {k.ToString().ToLowerInvariant()}");
                if (color is { } col) def = def with { R = col.R, G = col.G, B = col.B };
            }
            else
            {
                if (kind == null || color == null)
                    throw Error(toks[1], $"material '{name}' is new, so it needs kind=… and color=…{KnownMaterials()}");
                def = new MaterialDef(name, kind.Value, color.Value.R, color.Value.G, color.Value.B);
            }
            if (destructible is { } d) def = def with { Destructible = d };
            if (repose is { } r) def = def with { Repose = r };
            if (wade is { } wl) def = def with { WadeLimit = wl };
            if (drain is { } dr) def = def with { Drain = dr };
            if (conductivity is { } cd) def = def with { Conductivity = cd };
            if (insulation is { } ins) def = def with { Insulation = ins };
            if (grated is { } g) def = g && def.Kind != MaterialKind.Solid ? throw Error(toks[1], $"material '{name}' is no solid, so it cannot be grated") : def with { Grated = g };
            if (sifts is { } sf) def = sf && def.Kind != MaterialKind.Granular ? throw Error(toks[1], $"material '{name}' is not granular, so it cannot sift") : def with { Sifts = sf };
            if (exists) _shared.Override(def);
            else _shared.Add(def);
        }

        private bool YesOrNo(Token t, string value) =>
            value switch { "true" => true, "false" => false, _ => throw Error(t, $"expected {t.Key}=true or {t.Key}=false, found '{value}'") };

        private byte ByteOf(Token t, string value, int max)
        {
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n > max)
                throw Error(t, $"expected {t.Key}=<whole number from 0 to {max}>, found '{value}'");
            return (byte)n;
        }

        private void ParseLegend()
        {
            int start = LineNo;
            for (_li++; _li < _lines.Length; _li++)
            {
                var toks = Tokenize();
                if (toks.Count == 0) continue;
                if (toks.Count == 1 && toks[0].Text == "end") return;
                int eq = toks.FindIndex(t => t.Text == "=");
                if (eq is not (1 or 2) || toks.Count < eq + 2)
                    throw Error(toks[0], "expected a legend entry '<symbol> = <content>' (or 'end'); content is 'air', 'wall <material>', " +
                                         "or any of 'solid <material> [slab]', 'fill <material> <1..255>', 'floor <material>'");
                for (int i = 0; i < eq; i++)
                    if (toks[i].Text.Length != 1) throw Error(toks[i], $"a legend symbol is a single character, found '{toks[i].Text}'");
                char first = toks[0].Text[0];
                var what = toks[eq + 1];
                if (what.Text == "wall")
                {
                    if (toks.Count < eq + 3) throw ErrorAtEnd("expected 'wall <material>'");
                    if (toks.Count > eq + 3) throw Error(toks[eq + 3], $"unexpected '{toks[eq + 3].Text}' after 'wall <material>'");
                    ushort mat = Material(toks[eq + 2]);
                    char second = eq == 2 ? toks[1].Text[0] : first;
                    for (int i = 0; i < eq; i++)
                    {
                        char sym = toks[i].Text[0];
                        if (i == 1 && sym == first) continue;
                        if (_walls.TryGetValue(sym, out var old))
                            throw Error(toks[i], old.Line == 0 ? $"'{sym}' always means 'nothing here' and cannot be redefined" : $"wall symbol '{sym}' is already defined on line {old.Line}");
                        _walls[sym] = (mat, LineNo);
                    }
                    _legend.Walls.TryAdd(mat, (first, second));
                    continue;
                }
                if (eq == 2) throw Error(toks[1], "only a wall entry takes two symbols (one for each direction a wall can run)");
                if (_cells.TryGetValue(first, out var prior))
                    throw Error(toks[0], prior.Line == 0 ? $"'{first}' always means 'nothing here' and cannot be redefined" : $"cell symbol '{first}' is already defined on line {prior.Line}");
                var kind = CellContent(toks, eq + 1);
                _cells[first] = (kind, LineNo);
                _legend.Cells.TryAdd(kind, first);
            }
            throw Error(start, 1, "this legend is never closed: 'end' is missing");
        }

        private CellKind CellContent(List<Token> toks, int i)
        {
            if (toks[i].Text == "air")
            {
                if (toks.Count != i + 1) throw Error(toks[i + 1], "'air' stands alone");
                return default;
            }
            ushort solid = 0, fillMat = 0, floor = 0;
            var shape = CellShape.Full;
            byte fillAmt = 0;
            bool hasSolid = false, hasFill = false, hasFloor = false;
            Token fillTok = default;
            while (i < toks.Count)
            {
                var part = toks[i];
                switch (part.Text)
                {
                    case "solid":
                        if (hasSolid) throw Error(part, "'solid' is given twice");
                        if (i + 1 >= toks.Count) throw ErrorAtEnd("expected a material after 'solid'");
                        solid = Material(toks[i + 1]);
                        hasSolid = true;
                        i += 2;
                        if (i < toks.Count && (toks[i].Text == "slab" || toks[i].Text == "full"))
                        {
                            shape = toks[i].Text == "slab" ? CellShape.Slab : CellShape.Full;
                            i++;
                        }
                        break;
                    case "fill":
                        if (hasFill) throw Error(part, "'fill' is given twice");
                        if (i + 2 >= toks.Count) throw ErrorAtEnd("expected 'fill <material> <amount 1..255>'");
                        fillMat = Material(toks[i + 1]);
                        fillAmt = (byte)Int(toks[i + 2], "the fill amount", 1, 255);
                        hasFill = true;
                        fillTok = part;
                        i += 3;
                        break;
                    case "floor":
                        if (hasFloor) throw Error(part, "'floor' is given twice");
                        if (i + 1 >= toks.Count) throw ErrorAtEnd("expected a material after 'floor'");
                        floor = Material(toks[i + 1]);
                        hasFloor = true;
                        i += 2;
                        break;
                    default:
                        throw Error(part, $"expected 'solid', 'fill' or 'floor', found '{part.Text}'");
                }
            }
            if (hasSolid && hasFill && shape == CellShape.Full)
                throw Error(fillTok, "a full solid block leaves no room for fill; make it a slab ('solid <material> slab') or drop the fill");
            return new CellKind(solid, shape, fillMat, fillAmt, floor);
        }

        // ---- grids ----

        private (int Y0, int Y1, int X0, int Z0) GridHeader(Level level, List<Token> toks, int i, string usage)
        {
            if (toks.Count <= i) throw ErrorAtEnd($"expected '{usage}'");
            var yt = toks[i];
            int y0, y1;
            int dots = yt.Text.IndexOf("..", StringComparison.Ordinal);
            if (dots > 0)
            {
                if (!int.TryParse(yt.Text[..dots], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out y0) ||
                    !int.TryParse(yt.Text[(dots + 2)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out y1))
                    throw Error(yt, $"expected a height <y> or a range <y0>..<y1>, found '{yt.Text}'");
                if (y1 < y0) throw Error(yt, $"the range {yt.Text} runs downwards; write the lower height first");
            }
            else if (!int.TryParse(yt.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out y0))
                throw Error(yt, $"expected a height <y> or a range <y0>..<y1>, found '{yt.Text}'");
            else y1 = y0;
            var b = level.Bounds;
            if (y0 < b.Min.Y || y1 > b.Max.Y)
                throw Error(yt, $"height {yt.Text} is outside the level, which spans y {b.Min.Y}..{b.Max.Y}");

            int x0 = b.Min.X, z0 = b.Min.Z;
            if (toks.Count > i + 1)
            {
                if (toks[i + 1].Text != "at") throw Error(toks[i + 1], $"unexpected '{toks[i + 1].Text}'; the line should read '{usage}'");
                if (toks.Count < i + 3) throw ErrorAtEnd("expected the corner of the grid as <x>,<z> after 'at'");
                if (toks.Count > i + 3) throw Error(toks[i + 3], $"unexpected '{toks[i + 3].Text}'; the line should read '{usage}'");
                var at = toks[i + 2];
                var parts = at.Text.Split(',');
                if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out x0) ||
                    !int.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out z0))
                    throw Error(at, $"expected the corner of the grid as <x>,<z>, found '{at.Text}'");
                if (x0 < b.Min.X || x0 > b.Max.X || z0 < b.Min.Z || z0 > b.Max.Z)
                    throw Error(at, $"the corner {at.Text} is outside the level, which spans x {b.Min.X}..{b.Max.X} and z {b.Min.Z}..{b.Max.Z}");
            }
            return (y0, y1, x0, z0);
        }

        private void ParseGrid(Level level, List<Token> toks, bool plan)
        {
            string word = toks[0].Text;
            var (y0, y1, x0, z0) = GridHeader(level, toks, 1, $"{word} <y>|<y0>..<y1> [at <x>,<z>]");
            int start = LineNo;
            var b = level.Bounds;
            var w = level.World;
            int row = 0;
            for (_li++; _li < _lines.Length; _li++, row++)
            {
                string line = _lines[_li];
                if (line.Trim() == "end") return;
                int z = z0 + (plan ? row / 2 : row);
                bool edgeRow = plan && row % 2 == 0;
                // The last edge row of a plan draws the far side of the last row of cells.
                if (z > b.Max.Z + (edgeRow ? 1 : 0))
                {
                    if (line.Trim().Length == 0) continue;
                    throw Error(LineNo, 1, $"this row would be z = {z}, outside the level, which spans z {b.Min.Z}..{b.Max.Z} (or is 'end' missing?)");
                }
                for (int i = 0; i < line.Length; i++)
                {
                    char ch = line[i];
                    if (ch == ' ') continue;
                    if (ch == '\t') throw Error(LineNo, i + 1, "a tab inside a grid; use spaces, every character is one position");
                    if (plan && edgeRow && i % 2 == 0) continue; // a corner: decoration
                    int x = x0 + (plan ? i / 2 : i);
                    bool cell = !plan || !edgeRow;
                    bool xEdge = plan && !edgeRow && i % 2 == 0;
                    if (xEdge) cell = false;
                    if (x > b.Max.X + (xEdge ? 1 : 0))
                        throw Error(LineNo, i + 1, $"this position would be x = {x}, outside the level, which spans x {b.Min.X}..{b.Max.X}");
                    if (cell)
                    {
                        if (!_cells.TryGetValue(ch, out var entry))
                            throw Error(LineNo, i + 1, $"unknown cell symbol '{ch}'{(plan && _walls.ContainsKey(ch) ? " (it is a wall symbol, and this position is a cell)" : "")}; the legend has: {Symbols(_cells.Keys)}");
                        for (int y = y0; y <= y1; y++) LevelOps.SetCell(w, new Int3(x, y, z), entry.Kind);
                    }
                    else
                    {
                        if (!_walls.TryGetValue(ch, out var entry))
                            throw Error(LineNo, i + 1, $"unknown wall symbol '{ch}'{(_cells.ContainsKey(ch) ? " (it is a cell symbol, and this position is the edge between two cells)" : "")}; the legend has: {Symbols(_walls.Keys)}");
                        for (int y = y0; y <= y1; y++) LevelOps.SetFace(w, new Int3(x, y, z), edgeRow ? Axis.Z : Axis.X, entry.Mat);
                    }
                }
            }
            throw Error(start, 1, $"this {word} is never closed: 'end' is missing");
        }

        private void ParseFill(Level level, List<Token> toks)
        {
            const string usage = "fill <material> <y> [at <x>,<z>]";
            if (toks.Count < 3) throw ErrorAtEnd($"expected '{usage}'");
            ushort mat = Material(toks[1]);
            var (y0, y1, x0, z0) = GridHeader(level, toks, 2, usage);
            int start = LineNo;
            var b = level.Bounds;
            int z = z0;
            for (_li++; _li < _lines.Length; _li++, z++)
            {
                if (_lines[_li].Trim() == "end") return;
                var row = Tokenize(comments: false);
                if (row.Count > 0 && z > b.Max.Z)
                    throw Error(row[0], $"this row would be z = {z}, outside the level, which spans z {b.Min.Z}..{b.Max.Z} (or is 'end' missing?)");
                for (int i = 0; i < row.Count; i++)
                {
                    var t = row[i];
                    if (t.Text == ".") continue;
                    int x = x0 + i;
                    if (x > b.Max.X) throw Error(t, $"this amount would be at x = {x}, outside the level, which spans x {b.Min.X}..{b.Max.X}");
                    int amt = Int(t, "a fill amount (or '.' for 'leave as it is')", 0, 255);
                    for (int y = y0; y <= y1; y++)
                    {
                        var p = new Int3(x, y, z);
                        if (amt > 0 && level.World.IsFullSolid(p))
                            throw Error(t, $"cell {CellText.Of(p)} is a full solid block and cannot hold fill");
                        LevelOps.SetFill(level.World, p, mat, (byte)amt);
                    }
                }
            }
            throw Error(start, 1, "this fill is never closed: 'end' is missing");
        }

        // ---- shapes ----

        private void ParseBox(Level level, List<Token> toks)
        {
            Count(toks, 3, 3, "box <cell symbol> <x>,<y>,<z>..<x>,<y>,<z>");
            var st = toks[1];
            if (st.Text.Length != 1 || !_cells.TryGetValue(st.Text[0], out var entry))
                throw Error(st, $"unknown cell symbol '{st.Text}'; the legend has: {Symbols(_cells.Keys)}");
            var box = BoxIn(level, toks[2]);
            foreach (var c in box.Cells()) LevelOps.SetCell(level.World, c, entry.Kind);
        }

        private void ParseWall(Level level, List<Token> toks)
        {
            const string usage = "wall <material|none> <x>,<y>,<z>..<x>,<y>,<z> <n|e|s|w|up|down|around> …";
            if (toks.Count < 4) throw ErrorAtEnd($"expected '{usage}'");
            // A material that happens to be called "none" is written in quotes.
            ushort mat = toks[1].Text == "none" && !toks[1].Quoted ? MaterialTable.Air : Material(toks[1]);
            var box = BoxIn(level, toks[2]);
            for (int i = 3; i < toks.Count; i++)
            {
                var t = toks[i];
                if (t.Text == "around")
                {
                    foreach (var c in box.Cells())
                    {
                        if (c.Z == box.Min.Z) Put(c, Side.North);
                        if (c.Z == box.Max.Z) Put(c, Side.South);
                        if (c.X == box.Min.X) Put(c, Side.West);
                        if (c.X == box.Max.X) Put(c, Side.East);
                    }
                }
                else if (Sides.TryParse(t.Text, out var side))
                {
                    foreach (var c in box.Cells()) Put(c, side);
                }
                else throw Error(t, $"expected a side (n, e, s, w, up, down) or 'around', found '{t.Text}'");
            }

            void Put(Int3 c, Side side)
            {
                var (cell, axis) = Sides.FaceOf(c, side);
                LevelOps.SetFace(level.World, cell, axis, mat);
            }
        }

        private void ParseStairs(Level level, List<Token> toks)
        {
            Count(toks, 5, 5, "stairs <material> <x>,<y>,<z> <n|e|s|w> <steps>");
            ushort mat = Material(toks[1]);
            var foot = CellIn(level, toks[2]);
            if (!Sides.TryParse(toks[3].Text, out var dir) || dir is Side.Up or Side.Down)
                throw Error(toks[3], $"expected the direction the stairs climb in (n, e, s or w), found '{toks[3].Text}'");
            int steps = Int(toks[4], "the number of half-metre steps", 1, 2 * MaxHeight);
            var d = dir.Offset();
            // Step i stands i + 1 half metres high: whole blocks with a half block on top of an odd count.
            Int3 last = new(foot.X + d.X * (steps - 1), foot.Y + (steps + 1) / 2 - 1, foot.Z + d.Z * (steps - 1));
            if (!level.Bounds.Contains(last))
                throw Error(toks[4], $"{steps} steps going {toks[3].Text} from {toks[2].Text} end at {CellText.Of(last)}, outside the level ({CellText.Of(level.Bounds)})");
            for (int i = 0; i < steps; i++)
            {
                int x = foot.X + d.X * i, z = foot.Z + d.Z * i, full = (i + 1) / 2;
                for (int k = 0; k < full; k++) LevelOps.SetSolid(level.World, new Int3(x, foot.Y + k, z), mat, CellShape.Full);
                if ((i + 1) % 2 == 1) LevelOps.SetSolid(level.World, new Int3(x, foot.Y + full, z), mat, CellShape.Slab);
            }
        }

        // ---- prefabs ----

        private void ParsePrefab(Body outer, List<Token> toks)
        {
            const string usage = "prefab <name> [from <prefab>]";
            Count(toks, 2, 4, usage);
            if (toks.Count == 3 || toks.Count == 4 && toks[2].Text != "from") throw Error(toks[2], $"unexpected '{toks[2].Text}'; the line should read '{usage}'");
            if (outer.PrefabName != null) throw Error(toks[0], "a prefab cannot be defined inside another prefab; define it before and stamp it");
            string name = NameOf(toks[1], "a prefab name");
            if (_prefabs.ContainsKey(name)) throw Error(toks[1], $"prefab '{name}' is already defined");
            var body = new Body { PrefabName = name, StartLine = LineNo };
            if (toks.Count == 4) TakeOver(body, toks[3]);
            _li++;
            ParseBody(body);
            _prefabs[name] = body.Level!;
        }

        /// <summary>A prefab that begins as another one is: its lines say only what is different. From then on it is a prefab like any other.</summary>
        private void TakeOver(Body body, Token fromTok)
        {
            var from = FindPrefab(fromTok);
            (body.From, body.Origin, body.Size, body.Name) = (fromTok.Text, from.Bounds.Min, from.Bounds.Size, from.Name);
            var level = Ensure(body, fromTok);
            foreach (var (k, v) in from.Settings) level.Settings[k] = v;
            StampInto(level, from, fromTok, fromTok, from.Bounds.Min, default, StampMode.Replace, null, shared: false);
            foreach (var z in level.Zones.All) body.Inherited.Add(("zone", z.Name));
            foreach (var m in level.Markers.All) body.Inherited.Add(("marker", m.Name));
            foreach (var r in level.Routes.All) body.Inherited.Add(("route", r.Name));
        }

        /// <summary>Is this name free for something new? In a prefab made from another one it is, once, if it was that one's: then the new one replaces it.</summary>
        private static bool Free(Body body, string kind, string name, bool taken, Func<string, bool> remove) =>
            !taken || body.Inherited.Remove((kind, name)) && remove(name);

        /// <summary>Takes something out of a prefab that is made from another one.</summary>
        private void ParseWithout(Body body, List<Token> toks)
        {
            const string usage = "without zone|marker|route <name>, or without object <type or name> [<x>,<y>,<z>]";
            if (body.From == null) throw Error(toks[0], "'without' is for a prefab made from another one: prefab <name> from <prefab>");
            Count(toks, 3, 4, usage);
            var (kind, name, level) = (toks[1].Text, toks[2].Text, body.Level!);
            if (kind != "object" && toks.Count > 3) throw Error(toks[3], $"unexpected '{toks[3].Text}'; the line should read '{usage}'");
            bool gone;
            switch (kind)
            {
                case "zone": gone = level.Zones.Remove(name); break;
                case "marker": gone = level.Markers.Remove(name); break;
                case "route": gone = level.Routes.Remove(name); break;
                case "object":
                    Int3? cell = toks.Count > 3 ? CellIn(level, toks[3]) : null;
                    var those = level.Objects.Where(o => (o.Type == name || o.Data.Text("name") == name) && (cell == null || o.Cell == cell)).ToList();
                    foreach (var o in those) level.Remove(o);
                    gone = those.Count > 0;
                    break;
                default: throw Error(toks[1], $"unexpected '{kind}'; the line should read '{usage}'");
            }
            if (!gone) throw Error(toks[2], $"'{body.From}' has no {kind} '{name}'" + (toks.Count > 3 ? $" at {toks[3].Text}" : ""));
            body.Inherited.Remove((kind, name));
        }

        private void ParseStamp(Level level, List<Token> toks)
        {
            const string usage = "stamp <prefab> <x>,<y>,<z> [rot=0|90|180|270] [mirror=x|z] [as=<prefix>] [names=own|shared] [mode=merge|replace]";
            if (toks.Count < 3) throw ErrorAtEnd($"expected '{usage}'");
            var nameTok = toks[1];
            var prefab = FindPrefab(nameTok);
            var at = Cell(toks[2]);
            int turns = 0;
            bool mirror = false;
            string? prefix = null;
            Token? names = null;
            bool shared = false;
            var mode = StampMode.Merge;
            foreach (var (key, value, t) in Pairs(null, toks, 3, usage))
            {
                switch (key)
                {
                    case "rot" or "mirror":
                        Turn(key, value, t, ref turns, ref mirror);
                        break;
                    case "as":
                        if (!IsName(value)) throw Error(t, $"'{value}' cannot be used as a name prefix");
                        prefix = value;
                        break;
                    case "names":
                        shared = Shared(value, t);
                        names = t;
                        break;
                    case "mode":
                        mode = value switch { "merge" => StampMode.Merge, "replace" => StampMode.Replace, _ => throw Error(t, $"expected mode=merge or mode=replace, found '{value}'") };
                        break;
                    default:
                        throw Error(t, $"unknown stamp setting '{key}'; expected rot, mirror, as, names or mode");
                }
            }
            if (names is { } given && prefix == null) throw Error(given, "names= goes with as=<prefix>; without a prefix nothing is renamed");
            StampInto(level, prefab, nameTok, toks[2], at, new LevelTransform(turns % 4, mirror), mode, prefix, shared);
        }

        private bool Shared(string value, Token t) => value switch
        {
            "own" => false,
            "shared" => true,
            _ => throw Error(t, $"expected names=own (objects are renamed as the prefix says) or names=shared (they keep their names), found '{value}'"),
        };

        private void Turn(string key, string value, Token t, ref int turns, ref bool mirror)
        {
            if (key == "rot")
                turns += value switch { "0" => 0, "90" => 1, "180" => 2, "270" => 3, _ => throw Error(t, $"expected rot=0, 90, 180 or 270 (clockwise seen from above), found '{value}'") };
            // Mirroring north–south is mirroring east–west and a half turn.
            else if (value == "x") mirror = true;
            else if (value == "z") { mirror = true; turns += 2; }
            else throw Error(t, $"expected mirror=x (east and west swap) or mirror=z (north and south swap), found '{value}'");
        }

        /// <summary>A place with several shapes, of which the first is built: all prefabs of one size.</summary>
        private void ParseRoom(Level level, List<Token> toks)
        {
            const string usage = "room <name> <x>,<y>,<z> <variant>=<prefab> <variant>=<prefab> … [rot=0|90|180|270] [mirror=x|z] [names=own|shared]";
            if (toks.Count < 3) throw ErrorAtEnd($"expected '{usage}'");
            string name = NameOf(toks[1], "a room name");
            if (level.Rooms.Exists(r => r.Name == name)) throw Error(toks[1], $"room '{name}' already exists");
            var at = Cell(toks[2]);
            int turns = 0;
            bool mirror = false, shared = false;
            var variants = new List<RoomVariant>();
            Token first = default;
            foreach (var (key, value, t) in Pairs(null, toks, 3, usage))
            {
                if (key is "rot" or "mirror") { Turn(key, value, t, ref turns, ref mirror); continue; }
                if (key == "names") { shared = Shared(value, t); continue; }
                if (key.Contains('.')) throw Error(t, $"'{key}': the name of a variant cannot contain a dot");
                var prefabTok = t with { Text = value, Eq = 0 };
                var prefab = FindPrefab(prefabTok);
                if (variants.Count == 0) first = prefabTok;
                else if (prefab.Bounds.Size != variants[0].Prefab.Bounds.Size)
                    throw Error(t, $"'{value}' is {prefab.Bounds.Size}, '{first.Text}' is {variants[0].Prefab.Bounds.Size}; the variants of a room have to be of one size");
                variants.Add(new RoomVariant(key, prefab));
            }
            if (variants.Count == 0) throw ErrorAtEnd($"room '{name}' has no variants; expected '{usage}'");
            var transform = new LevelTransform(turns % 4, mirror);
            // The whole box is the variant's, as it is when it comes back later.
            StampInto(level, variants[0].Prefab, first, toks[2], at, transform, StampMode.Replace, name, shared);
            level.Rooms.Add(new LevelRoom(name, at, transform, variants, shared));
        }

        private void StampInto(Level level, Level prefab, Token nameTok, Token atTok, Int3 at, LevelTransform transform, StampMode mode, string? prefix, bool shared)
        {
            StampResult result;
            try
            {
                result = level.Stamp(prefab, at, transform, mode, prefix, shared);
            }
            catch (ArgumentException ex)
            {
                throw Error(nameTok, $"cannot stamp '{nameTok.Text}' at {atTok.Text}: {ex.Message}");
            }
            if (result.FirstFillLost is { } lost)
                throw Error(nameTok, $"cannot stamp '{nameTok.Text}' at {atTok.Text}: its fill would land inside the full block at {CellText.Of(lost)}" +
                                     (result.FillLost > 1 ? $" (and in {result.FillLost - 1} more)" : "") +
                                     "; clear those cells first, or stamp with mode=replace");
        }

        private Level FindPrefab(Token nameTok)
        {
            string name = nameTok.Text;
            if (_prefabs.TryGetValue(name, out var prefab)) return prefab;
            if (_shared.ExternalPrefabs.TryGetValue(name, out prefab)) return prefab;
            if (_shared.Loading.Contains(name))
                throw Error(nameTok, $"prefab '{name}' stamps itself, directly or through another prefab");
            string? text = _shared.Options.Prefabs?.Invoke(name);
            if (text == null)
            {
                var known = _prefabs.Keys.Concat(_shared.ExternalPrefabs.Keys).OrderBy(n => n, StringComparer.Ordinal).ToList();
                throw Error(nameTok, $"unknown prefab '{name}'; " + (known.Count == 0
                    ? "none is defined above this line and no file of that name was found"
                    : $"defined so far: {string.Join(", ", known)}; and no file of that name was found"));
            }
            _shared.Loading.Add(name);
            try
            {
                prefab = new Parser(_shared, name + ".level", text, prefabFile: true).ParseFile();
            }
            finally
            {
                _shared.Loading.Remove(name);
            }
            _shared.ExternalPrefabs[name] = prefab;
            return prefab;
        }

        // ---- named things ----

        private void ParseZone(Body body, Level level, List<Token> toks)
        {
            const string usage = "zone <name> <x>,<y>,<z>..<x>,<y>,<z> … [tags=<a>,<b>] [<key>=<value> …]";
            if (toks.Count < 3) throw ErrorAtEnd($"expected '{usage}'");
            string name = NameOf(toks[1], "a zone name");
            if (!Free(body, "zone", name, level.Zones.Has(name), level.Zones.Remove)) throw Error(toks[1], $"zone '{name}' already exists");
            var boxes = new List<Box3>();
            int i = 2;
            for (; i < toks.Count && !toks[i].IsPair; i++) boxes.Add(BoxIn(level, toks[i]));
            if (boxes.Count == 0) throw Error(toks[2], $"zone '{name}' needs at least one box or cell before its settings");
            var data = new SortedDictionary<string, string>(StringComparer.Ordinal);
            string[] tags = Array.Empty<string>();
            foreach (var (key, value, t) in Pairs(body, toks, i, usage))
            {
                if (key == "tags")
                {
                    tags = value.Split(',');
                    foreach (var tag in tags)
                        if (!IsName(tag)) throw Error(t, $"'{tag}' cannot be used as a tag");
                }
                else data[key] = value;
            }
            level.Zones.Set(new Zone(name, boxes, tags, data));
        }

        private void ParseMarker(Body body, Level level, List<Token> toks)
        {
            const string usage = "marker <name> <x>,<y>,<z> [facing=n|e|s|w|<degrees>] [<key>=<value> …]";
            if (toks.Count < 3) throw ErrorAtEnd($"expected '{usage}'");
            string name = NameOf(toks[1], "a marker name");
            if (!Free(body, "marker", name, level.Markers.Has(name), level.Markers.Remove)) throw Error(toks[1], $"marker '{name}' already exists");
            var cell = CellIn(level, toks[2]);
            int? facing = null;
            var data = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, value, t) in Pairs(body, toks, 3, usage))
            {
                if (key == "facing") facing = FacingOf(t, value);
                else data[key] = value;
            }
            level.Markers.Set(new Marker(name, cell, facing, data));
        }

        private void ParseRoute(Body body, Level level, List<Token> toks)
        {
            const string usage = "route <name> <x>,<y>,<z>[:<facing>]|@<marker> … [<key>=<value> …]";
            if (toks.Count < 3) throw ErrorAtEnd($"expected '{usage}'");
            string name = NameOf(toks[1], "a route name");
            if (!Free(body, "route", name, level.Routes.Has(name), level.Routes.Remove)) throw Error(toks[1], $"route '{name}' already exists");
            var points = new List<RoutePoint>();
            int i = 2;
            for (; i < toks.Count && !toks[i].IsPair; i++)
            {
                var t = toks[i];
                if (t.Text.StartsWith('@'))
                {
                    string markerName = t.Text[1..];
                    if (!level.Markers.TryGet(markerName, out var marker))
                        throw Error(t, $"'{t.Text}' refers to nothing: there is no marker named '{markerName}' above this line{Known(level)}");
                    points.Add(new RoutePoint(marker.Cell, marker.Facing, marker.Name));
                    continue;
                }
                int colon = t.Text.IndexOf(':');
                int? facing = null;
                var cellTok = t;
                if (colon >= 0)
                {
                    facing = FacingOf(t, t.Text[(colon + 1)..]);
                    cellTok = t with { Text = t.Text[..colon] };
                }
                points.Add(new RoutePoint(CellIn(level, cellTok), facing));
            }
            if (points.Count == 0) throw Error(toks[2], $"route '{name}' needs at least one point before its settings");
            var data = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, value, _) in Pairs(body, toks, i, usage)) data[key] = value;
            level.Routes.Set(new Route(name, points, data));
        }

        private void ParseObject(Body body, Level level, List<Token> toks)
        {
            const string usage = "object <type> <x>,<y>,<z> [face=n|e|s|w|up|down] [facing=n|e|s|w|<degrees>] [<key>=<value> …]";
            if (toks.Count < 3) throw ErrorAtEnd($"expected '{usage}'");
            string type = NameOf(toks[1], "an object type");
            var cell = CellIn(level, toks[2]);
            int? facing = null;
            Side? face = null;
            var data = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, value, t) in Pairs(body, toks, 3, usage))
            {
                if (key == "facing") facing = FacingOf(t, value);
                else if (key == "face")
                    face = Sides.TryParse(value, out var s) ? s : throw Error(t, $"expected face=n, e, s, w, up or down, found '{value}'");
                else data[key] = value;
            }
            level.Add(new LevelObject(type, cell, facing, face, data) { Line = LineNo });
        }

        private void ParseTrap(Body body, Level level, List<Token> toks)
        {
            int first = LineNo, col = toks[0].Col;
            if (toks.Count < 2) throw ErrorAtEnd($"expected '{TrapText.Usage}'");
            var places = new TrapPlaces(level.World, level.Bounds, Types: _shared.Options.NewWorld != null);
            List<TrapEffect> doing = new(), back = new();
            List<TrapEffect>? into = null;
            TrapDef def;
            try
            {
                string name = toks[1].Text;
                def = TrapText.ReadHead(name, toks[1].Col, Words(toks), 2, places) with { Line = first };
                if (level.HasTrap(name)) throw Error(toks[1], $"trap '{name}' already exists");
                foreach (string value in def.Data.Values)
                foreach (string named in NamedData.References(value)) body.References.Add((named, first, col));
                while (true)
                {
                    if (++_li >= _lines.Length)
                    {
                        _li = first - 1;
                        throw Error(first, col, $"trap '{name}' is never closed: 'end' is missing");
                    }
                    var line = Tokenize();
                    if (line.Count == 0) continue;
                    if (line[0].Text == "end" && line.Count == 1) break;
                    if (line[0].Text == "back")
                    {
                        Count(line, 1, 1, "back");
                        if (into == back) throw Error(line[0], "'back' is given twice");
                        into = back;
                    }
                    else if (line[0].Text is "end" or "object" or "zone" or "marker" or "route" or "stamp" or "prefab" or "layer" or "plan")
                        throw Error(line[0], $"'{line[0].Text}' inside trap '{name}', which began in line {first}: is its 'end' missing?");
                    else (into ?? doing).Add(TrapText.ReadEffect(Words(line), places));
                }
            }
            catch (TrapTextException e) { throw Error(LineNo, e.Column, e.Message); }
            try { def = TrapText.Finish(def with { Do = doing.ToArray(), Back = back.ToArray() }, col); }
            catch (TrapTextException e) { throw Error(first, e.Column, e.Message); }
            if (TrapText.Clash(def, level.Traps) is { } clash) throw Error(first, col, clash);
            level.Add(def);
            body.Traps[def.Name] = (first, col);

            static List<TrapWord> Words(List<Token> line) => line.ConvertAll(t => new TrapWord(t.Text, t.Col, t.Eq));
        }

        // ---- pieces ----

        private int FacingOf(Token t, string value) =>
            Facing.TryParse(value, out int degrees)
                ? degrees
                : throw Error(t, $"expected a direction: n, e, s, w or whole degrees clockwise from north, found '{value}'");

        /// <summary>The key=value words from index <paramref name="from"/> on; anything else there is an error.</summary>
        private List<(string Key, string Value, Token Tok)> Pairs(Body? body, List<Token> toks, int from, string? usage)
        {
            var list = new List<(string, string, Token)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = from; i < toks.Count; i++)
            {
                var t = toks[i];
                if (!t.IsPair)
                    throw Error(t, $"expected <key>=<value>, found '{t.Text}'" + (usage == null ? "" : $"; the line should read '{usage}'"));
                if (!IsKey(t.Key)) throw Error(t, $"'{t.Key}' cannot be used as a key: use letters, digits and _ - . : /");
                if (!seen.Add(t.Key)) throw Error(t, $"'{t.Key}' is given twice");
                list.Add((t.Key, t.Value, t));
                if (body != null)
                    foreach (var name in NamedData.References(t.Value))
                        body.References.Add((name, LineNo, t.Col));
            }
            return list;
        }

        private void Count(List<Token> toks, int min, int max, string usage)
        {
            if (toks.Count < min) throw ErrorAtEnd($"expected '{usage}'");
            if (toks.Count > max) throw Error(toks[max], $"unexpected '{toks[max].Text}'; the line should read '{usage}'");
        }

        private string NameOf(Token t, string what) =>
            IsName(t.Text) ? t.Text : throw Error(t, $"'{t.Text}' cannot be used as {what}: it must not be empty, contain a comma or start with @");

        private int Int(Token t, string what, int min, int max)
        {
            if (!int.TryParse(t.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n))
                throw Error(t, $"expected {what}, a whole number from {min} to {max}, found '{t.Text}'");
            if (n < min || n > max) throw Error(t, $"{what} must be from {min} to {max}, found {n}");
            return n;
        }

        private float Float(Token t, string what) =>
            float.TryParse(t.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && float.IsFinite(f)
                ? f
                : throw Error(t, $"expected {what}, found '{t.Text}'");

        private Int3 Cell(Token t) =>
            TryCell(t.Text, out var c) ? c : throw Error(t, $"expected a cell as <x>,<y>,<z>, found '{t.Text}'");

        private Int3 CellIn(Level level, Token t)
        {
            var c = Cell(t);
            return level.Bounds.Contains(c) ? c : throw Error(t, $"cell {CellText.Of(c)} is outside the level, which spans {CellText.Of(level.Bounds)}");
        }

        private Box3 BoxIn(Level level, Token t)
        {
            int dots = t.Text.IndexOf("..", StringComparison.Ordinal);
            Int3 a, b;
            if (dots < 0)
            {
                if (!TryCell(t.Text, out a)) throw Error(t, $"expected a cell <x>,<y>,<z> or a box <x>,<y>,<z>..<x>,<y>,<z>, found '{t.Text}'");
                b = a;
            }
            else if (!TryCell(t.Text[..dots], out a) || !TryCell(t.Text[(dots + 2)..], out b))
                throw Error(t, $"expected a cell <x>,<y>,<z> or a box <x>,<y>,<z>..<x>,<y>,<z>, found '{t.Text}'");
            var box = Box3.Of(a, b);
            if (!level.Bounds.Contains(box)) throw Error(t, $"{CellText.Of(box)} reaches outside the level, which spans {CellText.Of(level.Bounds)}");
            return box;
        }

        private static bool TryCell(string text, out Int3 cell)
        {
            cell = default;
            var parts = text.Split(',');
            if (parts.Length != 3) return false;
            if (!int.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int x) ||
                !int.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int y) ||
                !int.TryParse(parts[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int z)) return false;
            cell = new Int3(x, y, z);
            return true;
        }

        private ushort Material(Token t)
        {
            if (_mats.TryId(t.Text, out ushort id) && id != MaterialTable.Air)
            {
                if (_mats[id].Kind == MaterialKind.Gas) throw Error(t, $"'{t.Text}' is a gas; a level places structure and fill only");
                return id;
            }
            throw Error(t, $"unknown material '{t.Text}'{KnownMaterials()}");
        }

        private string KnownMaterials()
        {
            var names = new List<string>();
            for (ushort i = 1; i < _mats.Count; i++) names.Add(_mats[i].Name);
            return " (materials: " + string.Join(", ", names) + ")";
        }

        private static string Symbols(IEnumerable<char> symbols) => string.Join(" ", symbols.OrderBy(c => c));

        /// <summary>
        /// Splits the current line into words. A double quote starts text that may hold spaces
        /// (with \" and \\ inside, and \n, \r, \t for a line break, a carriage return and a
        /// tab); a word starting with // ends the line as a comment. Apart from a tab, a
        /// control character is not part of a level file.
        /// </summary>
        private List<Token> Tokenize(bool comments = true)
        {
            string line = _lines[_li];
            var toks = new List<Token>();
            int i = 0;
            var sb = new StringBuilder();
            while (i < line.Length)
            {
                if (char.IsWhiteSpace(line[i])) { i++; continue; }
                if (comments && line[i] == '/' && i + 1 < line.Length && line[i + 1] == '/') break;
                int col = i + 1, eq = -1;
                bool quoted = false;
                sb.Clear();
                while (i < line.Length && !char.IsWhiteSpace(line[i]))
                {
                    char ch = line[i];
                    if (ch == '"')
                    {
                        int open = i;
                        quoted = true;
                        i++;
                        while (true)
                        {
                            if (i >= line.Length) throw Error(LineNo, open + 1, "this quote is never closed");
                            if (line[i] == '"') { i++; break; }
                            if (line[i] == '\\' && i + 1 < line.Length && line[i + 1] is '"' or '\\' or 'n' or 'r' or 't')
                            {
                                sb.Append(line[i + 1] switch { 'n' => '\n', 'r' => '\r', 't' => '\t', var same => same });
                                i += 2;
                                continue;
                            }
                            if (char.IsControl(line[i]) && line[i] != '\t') throw ControlCharacter(i);
                            sb.Append(line[i++]);
                        }
                        continue;
                    }
                    if (char.IsControl(ch)) throw ControlCharacter(i);
                    if (ch == '=' && eq < 0) eq = sb.Length;
                    sb.Append(ch);
                    i++;
                }
                toks.Add(new Token(sb.ToString(), col, eq, quoted));
            }
            return toks;
        }

        private LevelFormatException ControlCharacter(int index) =>
            Error(LineNo, index + 1, $"a control character (U+{(int)_lines[_li][index]:X4}) cannot be part of a level file; inside quotes write \\n, \\r or \\t");
    }
}
