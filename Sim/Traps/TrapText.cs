using System.Globalization;
using System.Text;
using Sim.Levels;
using Sim.Scenarios;

namespace Sim;

/// <summary>A mistake in the text of a trap, with the column (from 1) it was found at.</summary>
internal sealed class TrapTextException(int column, string problem) : FormatException(problem)
{
    public int Column { get; } = column;
}

/// <summary>A word of a line, as the level reader takes it apart. Eq is where key and value divide, or -1.</summary>
internal readonly record struct TrapWord(string Text, int Col, int Eq)
{
    public bool IsPair => Eq > 0;
    public string Key => Text[..Eq];
    public string Value => Text[(Eq + 1)..];
}

/// <summary>What a text about traps is checked against: nothing without a world (a text that was checked before), and cells only against the bounds of a level.</summary>
internal readonly record struct TrapPlaces(World? World, Box3? Bounds = null, bool Types = true);

/// <summary>
/// The text of traps, one grammar for level files, scenario data, code and saves:
/// <code>
/// trap darts when=plate1,!idol:on need=all delay=0.5s reset=10s hidden=true notice=2
///   shoot dart 1,2,5 dir=e speed=20
///   wait 0.2s
/// back
///   set gate open=false
/// end
/// </code>
/// </summary>
internal static class TrapText
{
    private const int MostTicks = 100_000_000;
    internal const string Usage = "trap <name> [when=<entity>[:<state>],!<entity>…] [need=any|all|<n>] [delay=<time>] [reset=<time>] [once=true|uses=<n>] [every=<time>] [phase=<time>] " +
                                  "[armed=false] [hidden=true] [notice=<metres>] [known=<team>,…] [area=<cells>] [avoid=<cost>|never] [at=<entity>,…] [data.<key>=<value> …]";
    private static readonly string[] HeadKeys = { "when", "need", "delay", "reset", "once", "uses", "every", "phase", "armed", "hidden", "notice", "known", "area", "avoid", "at" };

    private static readonly (string Word, TrapEffectKind Kind, string Usage)[] Effects =
    {
        ("shoot", TrapEffectKind.Shoot, "shoot <type> <cells> dir=<n|e|s|w|degrees>|to=<cell> [speed=<m/s>]"),
        ("drop", TrapEffectKind.Drop, "drop <type> <cells>"),
        ("roll", TrapEffectKind.Roll, "roll <entity> [dir=n|e|s|w] [speed=<m/s>]"),
        ("set", TrapEffectKind.Set, "set <entity> <key>=<value> …"),
        ("toggle", TrapEffectKind.Toggle, "toggle <entity> <key>"),
        ("strike", TrapEffectKind.Strike, "strike <cells> strength=<n> [for=<time>]"),
        ("pour", TrapEffectKind.Pour, "pour <material> <cells> amount=<1 to 255> [for=<time>]"),
        ("gas", TrapEffectKind.Gas, "gas <gas> <cells> amount=<1 to 255> [for=<time>]"),
        ("ignite", TrapEffectKind.Ignite, "ignite <cells>"),
        ("break", TrapEffectKind.Break, "break <cells> [side=n|e|s|w|up|down] [damage=<n>]"),
        ("explode", TrapEffectKind.Explode, "explode <cells> radius=<n> power=<n>"),
        ("slide", TrapEffectKind.Slide, "slide <name> <cells> by=<x>,<y>,<z> [side=n|e|s|w|up|down] [speed=<m/s>] [drops=true]"),
        ("move", TrapEffectKind.Move, "move <mover> home|out|<stop>|start|stop|reverse"),
        ("noise", TrapEffectKind.Noise, "noise <cells> loudness=<n>"),
        ("trap", TrapEffectKind.Trap, "trap <name> setoff|arm|disarm|jam"),
        ("wait", TrapEffectKind.Wait, "wait <time>"),
    };

    /// <summary>The first words of the lines a trap can have, for messages.</summary>
    internal static string EffectWords => string.Join(", ", Effects.Select(e => e.Word));

    // ---- reading ----

    public static TrapEffect ReadEffect(string line, TrapPlaces places)
    {
        var words = Split(line);
        return words.Count == 0 ? throw new TrapTextException(1, $"an empty line does nothing; expected one of: {EffectWords}") : ReadEffect(words, places);
    }

    /// <summary>All of a trap from its text; for saves and for checking one made in code.</summary>
    public static TrapDef ReadTrap(string text, TrapPlaces places)
    {
        var lines = text.Split('\n');
        var head = Split(lines[0]);
        if (head.Count < 2 || head[0].Text != "trap") throw new TrapTextException(1, $"expected '{Usage}'");
        var def = ReadHead(head[1].Text, head[1].Col, head, 2, places);
        List<TrapEffect> doing = new(), back = new();
        var into = doing;
        for (int i = 1; i < lines.Length; i++)
        {
            var words = Split(lines[i]);
            if (words.Count == 0) continue;
            if (words.Count == 1 && words[0].Text == "end") break;
            if (words.Count == 1 && words[0].Text == "back") into = back;
            else into.Add(ReadEffect(words, places));
        }
        return Finish(def with { Do = doing.ToArray(), Back = back.ToArray() }, 1);
    }

    /// <summary>What can only be seen once all of it is there.</summary>
    public static TrapDef Finish(TrapDef def, int column)
    {
        if (def.Back.Count > 0 && def.When.Count == 0) throw new TrapTextException(column, "what a trap does under 'back' follows when its signs cease, so it needs 'when='");
        return def;
    }

    public static TrapDef ReadHead(string name, int nameCol, IReadOnlyList<TrapWord> words, int from, TrapPlaces places)
    {
        if (!LevelReader.IsName(name)) throw new TrapTextException(nameCol, $"'{name}' cannot be used as the name of a trap: it must not be empty, contain a comma or start with @");
        var def = new TrapDef(name);
        var data = new SortedDictionary<string, string>(StringComparer.Ordinal);
        TrapWord? phase = null, need = null;
        foreach (var (key, value, w) in Pairs(words, from, Usage))
        {
            switch (key)
            {
                case "when": def = def with { When = Array.ConvertAll(value.Split(','), s => Sign(s, w)) }; break;
                case "need":
                    need = w;
                    def = def with { Need = value switch { "any" => 1, "all" => 0, _ => Whole(w, value, "need", 1, 1000) } };
                    break;
                case "delay": def = def with { Delay = Time(w, value, 0) }; break;
                case "reset": def = def with { Reset = Time(w, value, 0) }; break;
                case "every": def = def with { Every = Time(w, value, 1) }; break;
                case "phase":
                    phase = w;
                    def = def with { Phase = Time(w, value, 0) };
                    break;
                case "once":
                    if (words.Skip(from).Any(o => o.IsPair && o.Key == "uses")) throw new TrapTextException(w.Col, "give either 'once' or 'uses', not both");
                    def = def with { Uses = Flag(w, value) ? 1 : 0 };
                    break;
                case "uses": def = def with { Uses = Whole(w, value, "uses", 0, int.MaxValue) }; break;
                case "armed": def = def with { Armed = Flag(w, value) }; break;
                case "hidden": def = def with { Hidden = Flag(w, value) }; break;
                case "notice": def = def with { Notice = Whole(w, value, "notice", 0, 1000) }; break;
                case "known": def = def with { Known = Array.ConvertAll(value.Split(','), s => Whole(w, s, "known", int.MinValue, int.MaxValue)) }; break;
                case "area": def = def with { Area = Cells(w, value, places) }; break;
                case "avoid":
                    def = def with { Avoid = value == "never" ? TrapDef.Never : Whole(w, value, "avoid", 0, 10_000) };
                    break;
                case "at":
                    def = def with { At = Array.ConvertAll(value.Split(','), s => LevelReader.IsName(s) ? s : throw new TrapTextException(w.Col, $"'{s}' cannot be the name of an entity")) };
                    break;
                default:
                    if (key.StartsWith("data.", StringComparison.Ordinal) && key.Length > 5) data[key[5..]] = value;
                    else throw new TrapTextException(w.Col, $"unknown trap setting '{key}'; expected one of: {string.Join(", ", HeadKeys)}, or data.<key> for what only the game reads");
                    break;
            }
        }
        if (need is { } n && def.Need > Math.Max(1, def.When.Count)) throw new TrapTextException(n.Col, $"need={def.Need} can never be: 'when' has {def.When.Count}");
        if (phase is { } p && def.Every == 0) throw new TrapTextException(p.Col, "'phase' shifts a rhythm, so it needs 'every='");
        return def with { Data = data };
    }

    private static TrapSign Sign(string text, TrapWord w)
    {
        bool not = text.StartsWith('!');
        string rest = not ? text[1..] : text;
        int colon = rest.LastIndexOf(':');
        var sign = colon < 0 ? new TrapSign(rest, StateKeys.On, not) : new TrapSign(rest[..colon], rest[(colon + 1)..], not);
        if (!LevelReader.IsName(sign.Handle) || !LevelReader.IsKey(sign.Key))
            throw new TrapTextException(w.Col, $"'{text}' is no sign: expected the name of an entity, such as 'plate', 'chest:open', 'idol:taken' or '!lamp'");
        return sign;
    }

    public static TrapEffect ReadEffect(IReadOnlyList<TrapWord> words, TrapPlaces places)
    {
        var head = words[0];
        int index = Array.FindIndex(Effects, e => e.Word == head.Text);
        if (index < 0) throw new TrapTextException(head.Col, $"a trap cannot do '{head.Text}'; expected one of: {EffectWords}");
        var (_, kind, usage) = Effects[index];
        int next = 1;
        var effect = new TrapEffect(kind);
        if (kind is TrapEffectKind.Shoot or TrapEffectKind.Drop or TrapEffectKind.Roll or TrapEffectKind.Set or TrapEffectKind.Toggle or TrapEffectKind.Pour or TrapEffectKind.Gas or TrapEffectKind.Trap or TrapEffectKind.Slide or TrapEffectKind.Move)
        {
            var name = Word();
            if (!LevelReader.IsName(name.Text)) throw new TrapTextException(name.Col, $"'{name.Text}' cannot be a name here; the line should read '{usage}'");
            effect = effect with { Name = name.Text };
            Check(name);
        }
        if (kind is TrapEffectKind.Shoot or TrapEffectKind.Drop or TrapEffectKind.Strike or TrapEffectKind.Pour or TrapEffectKind.Gas or TrapEffectKind.Ignite
            or TrapEffectKind.Break or TrapEffectKind.Explode or TrapEffectKind.Noise or TrapEffectKind.Slide)
        {
            var cells = Word();
            effect = effect with { Cells = Cells(cells, cells.Text, places) };
        }
        if (kind == TrapEffectKind.Toggle)
        {
            var key = Word();
            if (!LevelReader.IsKey(key.Text)) throw new TrapTextException(key.Col, $"'{key.Text}' cannot be a state: use letters, digits and _ - . : /");
            effect = effect with { State = new[] { (key.Text, default(EntityValue)) } };
        }
        if (kind == TrapEffectKind.Trap)
        {
            var order = Word();
            if (order.Text is not ("setoff" or "arm" or "disarm" or "jam")) throw new TrapTextException(order.Col, $"expected setoff, arm, disarm or jam, found '{order.Text}'");
            effect = effect with { Order = order.Text };
        }
        if (kind == TrapEffectKind.Move)
        {
            var order = Word();
            if (!LevelReader.IsName(order.Text)) throw new TrapTextException(order.Col, $"expected home, out, another stop of the mover, start, stop or reverse, found '{order.Text}'");
            effect = effect with { Order = order.Text };
        }
        if (kind == TrapEffectKind.Wait)
        {
            var time = Word();
            effect = effect with { Ticks = Time(time, time.Text, 1) };
        }

        var state = new List<(string, EntityValue)>();
        bool speed = false;
        foreach (var (key, value, w) in Pairs(words, next, usage))
        {
            switch (key)
            {
                case var _ when kind == TrapEffectKind.Set: state.Add((key, ValueOf(value))); break;
                case "dir" when kind is TrapEffectKind.Shoot or TrapEffectKind.Roll:
                    if (!Facing.TryParse(value, out int degrees) || kind == TrapEffectKind.Roll && degrees % 90 != 0)
                        throw new TrapTextException(w.Col, $"expected a direction: n, e, s, w{(kind == TrapEffectKind.Roll ? "" : " or whole degrees clockwise from north")}, found '{value}'");
                    effect = effect with { Facing = degrees };
                    break;
                case "to" when kind == TrapEffectKind.Shoot:
                    var target = Cells(w, value, places);
                    if (target.Length != 1 || target[0].Min != target[0].Max) throw new TrapTextException(w.Col, $"expected one cell to aim at, found '{value}'");
                    effect = effect with { To = target[0].Min };
                    break;
                case "by" when kind == TrapEffectKind.Slide:
                    if (!TryCell(value, out var way) || (way.X != 0 ? 1 : 0) + (way.Y != 0 ? 1 : 0) + (way.Z != 0 ? 1 : 0) != 1 || way.X + way.Y + way.Z is < -MostSlide or > MostSlide)
                        throw new TrapTextException(w.Col, $"expected how far it slides, straight along one axis and {MostSlide} cells at most, such as by=0,-3,0, found '{value}'");
                    effect = effect with { By = way };
                    break;
                case "drops" when kind == TrapEffectKind.Slide: effect = effect with { Drops = Flag(w, value) }; break;
                case "speed" when kind is TrapEffectKind.Shoot or TrapEffectKind.Roll or TrapEffectKind.Slide:
                    speed = true;
                    if (kind == TrapEffectKind.Slide && decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal fast) && fast > MoverSpec.MaxSpeed / 1000)
                        throw new TrapTextException(w.Col, $"nothing slides faster than {MoverSpec.MaxSpeed / 1000} metres a second, found '{value}'");
                    if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal metres) || metres < 0.001m || metres > FlightSim.MaxSpeed / 1000)
                        throw new TrapTextException(w.Col, $"expected a speed in metres a second, up to {FlightSim.MaxSpeed / 1000}, found '{value}'");
                    effect = effect with { Speed = (int)(metres * 1000) };
                    break;
                case "for" when kind is TrapEffectKind.Strike or TrapEffectKind.Pour or TrapEffectKind.Gas: effect = effect with { Ticks = Time(w, value, 1) }; break;
                case "strength" when kind == TrapEffectKind.Strike: effect = effect with { Amount = Whole(w, value, key, 1, int.MaxValue) }; break;
                case "amount" when kind is TrapEffectKind.Pour or TrapEffectKind.Gas: effect = effect with { Amount = Whole(w, value, key, 1, 255) }; break;
                case "damage" when kind == TrapEffectKind.Break: effect = effect with { Amount = Whole(w, value, key, 1, int.MaxValue) }; break;
                case "side" when kind is TrapEffectKind.Break or TrapEffectKind.Slide:
                    effect = effect with { Side = Sides.TryParse(value, out var side) ? side : throw new TrapTextException(w.Col, $"expected side=n, e, s, w, up or down, found '{value}'") };
                    break;
                case "radius" when kind == TrapEffectKind.Explode: effect = effect with { Radius = Whole(w, value, key, 1, StructureSim.MaxBlastRadius) }; break;
                case "power" when kind == TrapEffectKind.Explode: effect = effect with { Amount = Whole(w, value, key, 1, int.MaxValue) }; break;
                case "loudness" when kind == TrapEffectKind.Noise: effect = effect with { Amount = Whole(w, value, key, 1, 10_000) }; break;
                default: throw new TrapTextException(w.Col, $"'{head.Text}' has no '{key}'; the line should read '{usage}'");
            }
        }
        if (kind == TrapEffectKind.Set)
        {
            if (state.Count == 0) throw Missing("which state");
            effect = effect with { State = state };
        }
        if (kind == TrapEffectKind.Shoot)
        {
            if (effect.Facing == null == (effect.To == null)) throw Missing("either dir= or to=");
            if (!speed) effect = effect with { Speed = 20_000 };
        }
        if (kind == TrapEffectKind.Slide)
        {
            if (effect.By == Int3.Zero) throw Missing("by=");
            if (!speed) effect = effect with { Speed = 4000 };
            long parts = effect.Cells.Sum(b => (b.Max.X - b.Min.X + 1L) * (b.Max.Y - b.Min.Y + 1L) * (b.Max.Z - b.Min.Z + 1L));
            if (parts > MoverBody.MaxParts || effect.Cells.Any(b => Far(b.Min - effect.Cells[0].Min) || Far(b.Max - effect.Cells[0].Min)))
                throw new TrapTextException(words[2].Col, $"what slides can have {MoverBody.MaxParts} cells at most, none further than {MoverBody.MaxOffset - 1} from the first");
        }
        if (kind == TrapEffectKind.Roll)
        {
            if (speed && effect.Facing == null) throw Missing("dir= to go with speed=");
            if (!speed && effect.Facing != null) effect = effect with { Speed = 1000 };
        }
        if (kind is TrapEffectKind.Strike or TrapEffectKind.Pour or TrapEffectKind.Gas or TrapEffectKind.Noise or TrapEffectKind.Explode && effect.Amount == 0)
            throw Missing(kind switch { TrapEffectKind.Strike => "strength=", TrapEffectKind.Noise => "loudness=", TrapEffectKind.Explode => "power=", _ => "amount=" });
        if (kind == TrapEffectKind.Explode && effect.Radius == 0) throw Missing("radius=");
        return effect;

        static bool Far(Int3 o) => Math.Max(Math.Abs(o.X), Math.Max(Math.Abs(o.Y), Math.Abs(o.Z))) >= MoverBody.MaxOffset;

        TrapWord Word()
        {
            if (next >= words.Count) throw Missing("a part");
            if (words[next].IsPair) throw new TrapTextException(words[next].Col, $"unexpected '{words[next].Text}' here; the line should read '{usage}'");
            return words[next++];
        }

        TrapTextException Missing(string what)
        {
            var last = words[^1];
            return new TrapTextException(last.Col + last.Text.Length, $"{what} is missing; the line should read '{usage}'");
        }

        void Check(TrapWord name)
        {
            if (places.World is not { } world) return;
            if (kind is TrapEffectKind.Shoot or TrapEffectKind.Drop)
            {
                if (!places.Types) return; // nobody said which there are
                if (!world.EntityDefs.TryGet(name.Text, out var type)) throw new TrapTextException(name.Col, $"there is no entity type '{name.Text}'");
                if (type.FaceMounted && !type.Carriable) throw new TrapTextException(name.Col, $"a '{name.Text}' is part of the building and cannot fly");
            }
            if (kind is TrapEffectKind.Pour or TrapEffectKind.Gas)
            {
                if (!world.Materials.TryId(name.Text, out ushort id) || id == MaterialTable.Air) throw new TrapTextException(name.Col, $"unknown material '{name.Text}'");
                bool gas = world.Materials[id].Kind == MaterialKind.Gas, fills = world.Materials[id].Kind is MaterialKind.Granular or MaterialKind.Liquid;
                if (kind == TrapEffectKind.Gas && !gas) throw new TrapTextException(name.Col, $"'{name.Text}' is no gas; use 'pour' for what fills cells");
                if (kind == TrapEffectKind.Pour && !fills) throw new TrapTextException(name.Col, gas ? $"'{name.Text}' is a gas; use 'gas'" : $"'{name.Text}' does not flow: 'pour' takes snow, sand, water and the like");
            }
        }
    }

    private static EntityValue ValueOf(string text) => text switch
    {
        "true" => true,
        "false" => false,
        _ => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n) ? n : text,
    };

    private static List<(string Key, string Value, TrapWord Word)> Pairs(IReadOnlyList<TrapWord> words, int from, string usage)
    {
        var list = new List<(string, string, TrapWord)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = from; i < words.Count; i++)
        {
            var w = words[i];
            if (!w.IsPair) throw new TrapTextException(w.Col, $"expected <key>=<value>, found '{w.Text}'; the line should read '{usage}'");
            if (!LevelReader.IsKey(w.Key)) throw new TrapTextException(w.Col, $"'{w.Key}' cannot be used as a key: use letters, digits and _ - . : /");
            if (!seen.Add(w.Key)) throw new TrapTextException(w.Col, $"'{w.Key}' is given twice");
            list.Add((w.Key, w.Value, w));
        }
        return list;
    }

    private static bool Flag(TrapWord w, string value) =>
        value switch { "true" => true, "false" => false, _ => throw new TrapTextException(w.Col, $"expected {w.Key}=true or {w.Key}=false, found '{value}'") };

    private static int Whole(TrapWord w, string value, string what, int min, int max)
    {
        if (!int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n) || n < min || n > max)
            throw new TrapTextException(w.Col, $"'{what}' must be a whole number{(max == int.MaxValue ? min == int.MinValue ? "" : $" of at least {min}" : $" from {min} to {max}")}, found '{value}'");
        return n;
    }

    private static int Time(TrapWord w, string value, int least)
    {
        if (!ScenarioClock.TryParseDuration(value, out long ticks) || ticks < least || ticks > MostTicks)
            throw new TrapTextException(w.Col, $"expected a length of time such as 2s, 0.5s, 30t (sixtieths of a second) or 1m{(least > 0 ? ", more than nothing" : "")}, found '{value}'");
        return (int)ticks;
    }

    /// <summary>Cells and boxes divided by <c>;</c>, or <c>@name</c> for the cell of a marker or the boxes of a zone.</summary>
    private static Box3[] Cells(TrapWord w, string text, TrapPlaces places)
    {
        var boxes = new List<Box3>();
        foreach (string part in text.Split(';'))
        {
            if (part.StartsWith('@') && places.World is { } world)
            {
                string name = part[1..];
                if (world.Markers.TryGet(name, out var marker)) boxes.Add(new Box3(marker.Cell, marker.Cell));
                else if (world.Zones.TryGet(name, out var zone)) boxes.AddRange(zone.Boxes);
                else throw new TrapTextException(w.Col, $"'{part}' refers to nothing: there is no marker or zone named '{name}' yet");
                continue;
            }
            int dots = part.IndexOf("..", StringComparison.Ordinal);
            Int3 a, b;
            if (!(dots < 0 ? TryCell(part, out a) & TryCell(part, out b) : TryCell(part[..dots], out a) & TryCell(part[(dots + 2)..], out b)))
                throw new TrapTextException(w.Col, $"expected cells as <x>,<y>,<z>, <x>,<y>,<z>..<x>,<y>,<z> or @<marker or zone>, several divided by ';', found '{part}'");
            var box = Box3.Of(a, b);
            if (places.Bounds is { } bounds && !bounds.Contains(box)) throw new TrapTextException(w.Col, $"{CellText.Of(box)} reaches outside the level, which spans {CellText.Of(bounds)}");
            boxes.Add(box);
        }
        long cells = 0;
        foreach (var box in boxes)
        {
            long x = (long)box.Max.X - box.Min.X + 1, y = (long)box.Max.Y - box.Min.Y + 1, z = (long)box.Max.Z - box.Min.Z + 1;
            cells = x > MostCells || y > MostCells || z > MostCells ? long.MaxValue : Math.Min(MostCells * 10L, cells + Math.Min(MostCells * 10L, x * y) * z);
            if (cells > MostCells) throw new TrapTextException(w.Col, $"'{text}' is more than {MostCells} cells");
        }
        return boxes.ToArray();
    }

    /// <summary>The most cells one list of boxes can have.</summary>
    internal const int MostCells = 10_000;
    /// <summary>The furthest a trap slides something.</summary>
    internal const int MostSlide = 100;

    private static bool TryCell(string text, out Int3 cell)
    {
        cell = default;
        var parts = text.Split(',');
        if (parts.Length != 3) return false;
        Span<int> n = stackalloc int[3];
        for (int i = 0; i < 3; i++)
            if (!int.TryParse(parts[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n[i]) || Math.Abs((long)n[i]) > Level.MaxCoordinate) return false;
        cell = new Int3(n[0], n[1], n[2]);
        return true;
    }

    /// <summary>A line as words, with quotes as in a level file.</summary>
    private static List<TrapWord> Split(string line)
    {
        var words = new List<TrapWord>();
        var sb = new StringBuilder();
        int i = 0;
        while (i < line.Length)
        {
            if (char.IsWhiteSpace(line[i])) { i++; continue; }
            int col = i + 1, eq = -1;
            sb.Clear();
            while (i < line.Length && !char.IsWhiteSpace(line[i]))
            {
                if (line[i] != '"')
                {
                    if (line[i] == '=' && eq < 0) eq = sb.Length;
                    sb.Append(line[i++]);
                    continue;
                }
                int open = i++;
                while (true)
                {
                    if (i >= line.Length) throw new TrapTextException(open + 1, "this quote is never closed");
                    if (line[i] == '"') { i++; break; }
                    if (line[i] == '\\' && i + 1 < line.Length && line[i + 1] is '"' or '\\' or 'n' or 'r' or 't')
                    {
                        sb.Append(line[i + 1] switch { 'n' => '\n', 'r' => '\r', 't' => '\t', var same => same });
                        i += 2;
                        continue;
                    }
                    sb.Append(line[i++]);
                }
            }
            words.Add(new TrapWord(sb.ToString(), col, eq));
        }
        return words;
    }

    // ---- writing ----

    /// <summary>What stands after "trap name": the settings that are not as they usually are.</summary>
    public static List<(string Key, string Value)> Settings(TrapDef def)
    {
        var list = new List<(string, string)>();
        if (def.When.Count > 0) list.Add(("when", string.Join(",", def.When)));
        if (def.Need != 1) list.Add(("need", def.Need == 0 ? "all" : Text(def.Need)));
        if (def.Delay > 0) list.Add(("delay", ScenarioClock.FormatDuration(def.Delay)));
        if (def.Reset > 0) list.Add(("reset", ScenarioClock.FormatDuration(def.Reset)));
        if (def.Every > 0) list.Add(("every", ScenarioClock.FormatDuration(def.Every)));
        if (def.Phase > 0) list.Add(("phase", ScenarioClock.FormatDuration(def.Phase)));
        if (def.Uses == 1) list.Add(("once", "true"));
        else if (def.Uses > 0) list.Add(("uses", Text(def.Uses)));
        if (!def.Armed) list.Add(("armed", "false"));
        if (def.Hidden) list.Add(("hidden", "true"));
        if (def.Notice > 0) list.Add(("notice", Text(def.Notice)));
        if (def.Known.Count > 0) list.Add(("known", string.Join(",", def.Known.Select(Text))));
        if (def.Area.Count > 0) list.Add(("area", Text(def.Area)));
        if (def.Avoid != 50) list.Add(("avoid", def.Avoid == TrapDef.Never ? "never" : Text(def.Avoid)));
        if (def.At.Count > 0) list.Add(("at", string.Join(",", def.At)));
        foreach (var (key, value) in def.Data) list.Add(("data." + key, value));
        return list;
    }

    public static string Write(TrapDef def)
    {
        var sb = new StringBuilder("trap ").Append(LevelWriter.Word(def.Name, "the name of a trap"));
        foreach (var (key, value) in Settings(def)) sb.Append(' ').Append(LevelWriter.Pair(key, value));
        sb.Append('\n');
        foreach (var e in def.Do) sb.Append("  ").Append(Write(e)).Append('\n');
        if (def.Back.Count > 0) sb.Append("back\n");
        foreach (var e in def.Back) sb.Append("  ").Append(Write(e)).Append('\n');
        return sb.Append("end\n").ToString();
    }

    public static string Write(TrapEffect e)
    {
        var sb = new StringBuilder(Array.Find(Effects, x => x.Kind == e.Kind).Word);
        if (e.Name.Length > 0) sb.Append(' ').Append(LevelWriter.Word(e.Name, "a name"));
        if (e.Cells.Count > 0) sb.Append(' ').Append(Text(e.Cells));
        switch (e.Kind)
        {
            case TrapEffectKind.Shoot or TrapEffectKind.Roll:
                if (e.Facing is { } facing) sb.Append(" dir=").Append(Facing.Text(facing));
                if (e.To is { } to) sb.Append(" to=").Append(CellText.Of(to));
                if (e.Facing != null || e.To != null) sb.Append(" speed=").Append((e.Speed / 1000m).ToString("0.###", CultureInfo.InvariantCulture));
                break;
            case TrapEffectKind.Set:
                foreach (var (key, value) in e.State) sb.Append(' ').Append(LevelWriter.Pair(key, value.AsText));
                break;
            case TrapEffectKind.Toggle: sb.Append(' ').Append(e.State.Count > 0 ? e.State[0].Key : StateKeys.On); break;
            case TrapEffectKind.Strike: sb.Append(" strength=").Append(Text(e.Amount)); break;
            case TrapEffectKind.Pour or TrapEffectKind.Gas: sb.Append(" amount=").Append(Text(e.Amount)); break;
            case TrapEffectKind.Break:
                if (e.Side is { } side) sb.Append(" side=").Append(side.Text());
                if (e.Amount > 0) sb.Append(" damage=").Append(Text(e.Amount));
                break;
            case TrapEffectKind.Slide:
                sb.Append(" by=").Append(CellText.Of(e.By));
                if (e.Side is { } low) sb.Append(" side=").Append(low.Text());
                sb.Append(" speed=").Append((e.Speed / 1000m).ToString("0.###", CultureInfo.InvariantCulture));
                if (e.Drops) sb.Append(" drops=true");
                break;
            case TrapEffectKind.Move: sb.Append(' ').Append(LevelWriter.Word(e.Order, "a stop")); break;
            case TrapEffectKind.Explode: sb.Append(" radius=").Append(Text(e.Radius)).Append(" power=").Append(Text(e.Amount)); break;
            case TrapEffectKind.Noise: sb.Append(" loudness=").Append(Text(e.Amount)); break;
            case TrapEffectKind.Trap: sb.Append(' ').Append(e.Order); break;
            case TrapEffectKind.Wait: sb.Append(' ').Append(ScenarioClock.FormatDuration(e.Ticks)); break;
        }
        if (e.Kind != TrapEffectKind.Wait && e.Ticks > 0) sb.Append(" for=").Append(ScenarioClock.FormatDuration(e.Ticks));
        return sb.ToString();
    }

    private static string Text(int n) => n.ToString(CultureInfo.InvariantCulture);
    private static string Text(IReadOnlyList<Box3> boxes) => string.Join(";", boxes.Select(CellText.Of));

    // ---- in a prefab ----

    /// <summary>The same trap turned and put somewhere, with the names of its fragment changed.</summary>
    public static TrapDef Moved(TrapDef def, string name, Func<Box3, Box3> move, Func<int, int> turn, Func<Side, Side> side, Func<string, string> entity, Func<string, string> trap, Func<string, string> mover)
    {
        Box3[] All(IReadOnlyList<Box3> boxes) => boxes.Select(move).ToArray();
        TrapEffect One(TrapEffect e) => e with
        {
            Name = e.Kind switch { TrapEffectKind.Roll or TrapEffectKind.Set or TrapEffectKind.Toggle => entity(e.Name), TrapEffectKind.Trap => trap(e.Name), TrapEffectKind.Slide or TrapEffectKind.Move => mover(e.Name), _ => e.Name },
            Cells = All(e.Cells),
            To = e.To is { } to ? move(new Box3(to, to)).Min : null,
            Facing = e.Facing is { } facing ? turn(facing) : null,
            By = move(new Box3(e.By, e.By)).Min - move(new Box3(Int3.Zero, Int3.Zero)).Min,
            Side = e.Side is { } wall ? side(wall) : null,
        };
        return def with
        {
            Name = name,
            When = def.When.Select(s => s with { Handle = entity(s.Handle) }).ToArray(),
            At = def.At.Select(entity).ToArray(),
            Area = All(def.Area),
            Do = def.Do.Select(One).ToArray(),
            Back = def.Back.Select(One).ToArray(),
        };
    }

    /// <summary>
    /// What one name slides is made once, by whichever trap goes off first, so every trap has to say the same of it. Null if all do; otherwise what is
    /// wrong between a trap and one of the others (or itself).
    /// </summary>
    public static string? Clash(TrapDef def, IEnumerable<TrapDef> others)
    {
        var mine = SlideLines(def).ToList();
        if (mine.Count == 0) return null;
        foreach (var other in others.Prepend(def))
        foreach (var theirs in SlideLines(other))
        foreach (var e in mine)
            if (e.Name == theirs.Name && !Same(e, theirs))
                return $"trap '{def.Name}' and trap '{other.Name}' both slide '{e.Name}', but not the same way: '{Write(e)}' and '{Write(theirs)}'. What moves under one name is made only once; another needs a name of its own";
        return null;

        static bool Same(TrapEffect a, TrapEffect b) =>
            ReferenceEquals(a, b) || (a.By, a.Side, a.Speed, a.Drops) == (b.By, b.Side, b.Speed, b.Drops)
            && a.Cells.SelectMany(c => c.Cells()).ToHashSet().SetEquals(b.Cells.SelectMany(c => c.Cells()));
    }

    internal static IEnumerable<TrapEffect> SlideLines(TrapDef def) => def.Do.Concat(def.Back).Where(e => e.Kind == TrapEffectKind.Slide);

    /// <summary>The names of what a trap slides.</summary>
    public static IEnumerable<string> Slides(TrapDef def) => SlideLines(def).Select(e => e.Name);

    /// <summary>The names of entities a trap speaks of.</summary>
    public static IEnumerable<string> Entities(TrapDef def) =>
        def.When.Select(s => s.Handle).Concat(def.At)
            .Concat(def.Do.Concat(def.Back).Where(e => e.Kind is TrapEffectKind.Roll or TrapEffectKind.Set or TrapEffectKind.Toggle).Select(e => e.Name));
}
