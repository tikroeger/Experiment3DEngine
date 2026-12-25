using System.Globalization;

namespace Sim.Levels;

/// <summary>
/// Lifts, platforms and hoists from the objects of a level.
/// <list type="bullet">
/// <item><c>object mover 6,1,2 name=lift up=5</c>: a platform of one cell that goes where it is called, from the object's cell to five cells above it. The
/// stops are called "down" and "up". <c>up=4,8</c> has more of them, at those heights above the object's cell, called "1", "2", "3" from there on; <c>down=5</c> goes
/// down from it; <c>run=f6,u3</c> goes step by step as a pipe does: forward, back, left, right (as it faces), up, down. <c>stops=cellar,hall,loft</c> names the
/// points, the object's cell first, with <c>-</c> for one it only passes; without names a <c>run</c> stops at its ends. <c>start=up</c> says where it is at the beginning.</item>
/// <item>The body: <c>size=2x3</c>, so wide and so deep as one looks the way it faces (north if nothing is said), <c>of=wood</c>. With
/// <c>body=cabin</c> it has walls (<c>walls=</c> another material, <c>height=2</c>, <c>open=f,b</c> the sides without one or <c>none</c>, <c>roof=false</c>), with
/// <c>body=block</c> it is full cells, <c>height=1</c>. The object's cell is the lowest corner of it.</item>
/// <item>How it goes: <c>speed=1.5</c> (m/s), <c>acceleration=0</c> (m/s²), <c>schedule=called</c>, <c>shuttle</c> or <c>loop</c>, <c>wait=1s</c> at every stop, or one time for each
/// point; <c>running=</c>, <c>carries=</c>, <c>rideable=</c>; <c>agents=</c> and <c>things=</c> <c>stop</c>, <c>push</c>, <c>crush</c> or <c>push_or_crush</c>; <c>fill=255</c>,
/// <c>shove=2</c>, <c>hold=10s</c>. All of it as in <see cref="MoverSpec"/>.</item>
/// <item><c>object hoist 6,1,2 name=coal up=5 weight=200 counterweight=1200 node=@winch</c>: the same, and it hangs on a rope that this machine turns
/// (<see cref="HoistSpec"/>). <c>crank=true</c>: somebody turns it by hand, with 15 kg lifted by a metre in a second, or as the number says. Neither: it goes by weight. All weights
/// are in kg. <c>weight=</c> is what the cage weighs itself, 50 for each cell of its floor if nothing is said; <c>friction=5</c>; <c>speed_per_kg=20</c> (mm/s); <c>braked=true</c>.
/// <c>other=@right</c> is the mover on the other end of the rope, which has to start at the other end of its way; <c>mover=@left</c> takes one that is an object of
/// its own in place of the cage, and then the hoist's own cell means nothing. The cage is a mover with the name of the hoist.</item>
/// </list>
/// Levers and buttons are entities that say what they belong to: <c>hoist=@coal</c> for a brake or a crank, <c>mover=@coal stop=up</c> for a call. A <c>stop=</c> that
/// is none is found here. All of it turns with a prefab, and names written as references get its prefix.
/// </summary>
public static class LevelMovers
{
    public const string Mover = "mover", Hoist = "hoist";

    /// <summary>What <c>crank=true</c> means, in kg lifted by a metre in a second.</summary>
    public const int Person = 15;
    /// <summary>What a cage weighs for each cell of its floor if the level does not say, in grams.</summary>
    public const long CellWeight = 50_000;

    private static readonly string[] MoverKeys =
    {
        "name", "up", "down", "run", "stops", "start", "size", "of", "body", "height", "walls", "open", "roof",
        "speed", "acceleration", "schedule", "wait", "running", "carries", "rideable", "agents", "things", "fill", "shove", "hold",
    };

    private static readonly string[] RopeKeys = { "mover", "other", "weight", "counterweight", "friction", "speed_per_kg", "node", "crank", "braked" };

    /// <summary>
    /// Registers the two object types. What an object says wrong is an <see cref="InvalidOperationException"/> that names it, and nothing of it is there then.
    /// The movers of a hoist may be listed after it. For one level: a second one gets factories of its own.
    /// </summary>
    public static LevelObjectFactories Register(LevelObjectFactories factories, Simulation sim)
    {
        var early = new HashSet<LevelObject>(); // movers built before their turn, for a hoist
        bool looked = false;
        return factories
            .Register(Mover, (level, o) => { Look(level); if (!early.Remove(o)) BuildMover(level, sim, o); })
            .Register(Hoist, (level, o) => { Look(level); BuildHoist(level, sim, o, early); });

        void Look(Level level)
        {
            if (!looked) CheckCranks(level, sim);
            looked = true;
        }
    }

    // ---- turning with a prefab ----

    internal static bool Knows(string type) => type is Mover or Hoist;

    /// <summary>How far the deck reaches from the object's cell. None if it is written wrong: that is said when it is built.</summary>
    internal static Int3 Extent(LevelObject o) => Size(o) is { } size ? new Int3(size.X - 1, 0, size.Z - 1) : Int3.Zero;

    /// <summary>Data that says left and right, for a fragment that is mirrored.</summary>
    internal static void Mirror(string type, SortedDictionary<string, string> data)
    {
        if (!Knows(type) && type != LevelNetworks.Pipe) return;
        foreach (string key in new[] { "run", "open" })
            if (data.TryGetValue(key, out string? text)) data[key] = string.Join(",", text.Split(',').Select(Other));

        static string Other(string part) => part.Length == 0 ? part : part[0] switch { 'l' => "r" + part[1..], 'r' => "l" + part[1..], _ => part };
    }

    // ---- movers ----

    private static Mover BuildMover(Level level, Simulation sim, LevelObject o)
    {
        Only(o, MoverKeys);
        var spec = Spec(sim, o);
        CheckStops(level, o, Mover, spec.Points);
        return Place(sim, o, spec);
    }

    private static Mover Place(Simulation sim, LevelObject o, MoverSpec spec)
    {
        try
        {
            return sim.Movers.Add(spec) ?? throw Wrong(o, $"there is no room for it at {CellText.Of(spec.Points[spec.Start].Cell)}, where it starts");
        }
        catch (ArgumentException e) { throw Wrong(o, e.Message); }
    }

    private static MoverSpec Spec(Simulation sim, LevelObject o)
    {
        string name = Need(o, "name");
        if (sim.Movers.Find(name) != null) throw Wrong(o, $"there is already a mover '{name}'");
        var points = Points(o);
        int start = points.FindIndex(p => p.IsStop);
        if (start < 0) throw Wrong(o, "it needs a stop");
        if (o.Data.Text("start") is { } at)
        {
            start = points.FindIndex(p => p.Stop == at);
            if (start < 0) throw NoStop(o, "start", at, points);
        }
        else if (start > 0) throw Wrong(o, "its first point is no stop, so it needs start=");
        return new MoverSpec(name, Body(sim, o), points)
        {
            Start = start,
            Speed = Thousandths(o, "speed", 1500, 1, MoverSpec.MaxSpeed), Acceleration = Thousandths(o, "acceleration", 0, 0, MoverSpec.MaxAcceleration),
            Schedule = o.Data.Text("schedule") switch
            {
                null or "called" => MoverSchedule.OnDemand, "shuttle" => MoverSchedule.BackAndForth, "loop" => MoverSchedule.Loop,
                var other => throw Wrong(o, $"schedule={other} should be called, shuttle or loop"),
            },
            Running = Flag(o, "running", true), Carries = Flag(o, "carries", true), Rideable = Flag(o, "rideable", true),
            OnAgent = Rule("agents"), OnEntity = Rule("things"),
            FillLimit = Whole(o, "fill", 255, 0, 255), ShoveReach = Whole(o, "shove", 2, 1, MoverSpec.MaxShoveReach),
            MaxHoldTicks = o.Data.Text("hold") is { } hold ? Ticks(o, "hold", hold) : 600,
        };

        MoverRule Rule(string key) => o.Data.Text(key) switch
        {
            null or "stop" => MoverRule.Stop, "push" => MoverRule.Push, "crush" => MoverRule.Crush, "push_or_crush" => MoverRule.PushOrCrush,
            var other => throw Wrong(o, $"{key}={other} should be stop, push, crush or push_or_crush"),
        };
    }

    private static List<MoverPoint> Points(LevelObject o)
    {
        var ways = new[] { "up", "down", "run" }.Where(o.Data.ContainsKey).ToList();
        if (ways.Count != 1) throw Wrong(o, ways.Count == 0 ? "it needs up=, down= or run=, where it goes" : $"{ways[0]}= and {ways[1]}= do not go together");
        string way = ways[0];
        var cells = new List<Int3> { o.Cell };
        if (way == "run")
        {
            int turns = Turns(o);
            foreach (string part in o.Data.List(way))
            {
                var step = (part.Length > 0 ? part[0] : ' ') switch
                {
                    'f' => new Int3(0, 0, -1), 'b' => new Int3(0, 0, 1), 'l' => new Int3(-1, 0, 0), 'r' => new Int3(1, 0, 0), 'u' => Int3.Up, 'd' => Int3.Down,
                    _ => default,
                };
                if (step == default || !IsWhole(part[1..], out int length) || length is < 1 or > 10_000) throw Wrong(o, $"'{part}' in run= should be f, b, l, r, u or d and a number, as in f4");
                step = NetworkNodeDef.Turn(step, turns);
                cells.Add(cells[^1] + new Int3(step.X * length, step.Y * length, step.Z * length));
            }
        }
        else
        {
            int before = 0;
            foreach (string part in o.Data.List(way))
            {
                if (!IsWhole(part, out int far) || far <= before || far > 10_000) throw Wrong(o, $"'{part}' in {way}= should be a number of cells from the object's own, each more than the one before");
                cells.Add(o.Cell + new Int3(0, way == "up" ? far : -far, 0));
                before = far;
            }
        }
        if (cells.Count < 2) throw Wrong(o, $"{way}= says no way");

        var names = new string?[cells.Count];
        if (o.Data.ContainsKey("stops"))
        {
            var given = o.Data.List("stops");
            if (given.Length != cells.Count) throw Wrong(o, $"stops= has {given.Length} names, and its way has {cells.Count} points, the object's cell included (- is one that it only passes)");
            for (int i = 0; i < names.Length; i++)
                names[i] = given[i].Length == 0 ? throw Wrong(o, "a stop in stops= needs a name, or - for a point that it only passes") : given[i] == "-" ? null : given[i];
        }
        else if (cells.Count == 2 && cells[0].Y != cells[1].Y) (names[0], names[1]) = cells[0].Y < cells[1].Y ? ("down", "up") : ("up", "down");
        else if (way == "run") (names[0], names[^1]) = ("first", "last");
        else for (int i = 0; i < names.Length; i++) names[i] = (i + 1).ToString(CultureInfo.InvariantCulture);

        var waits = o.Data.List("wait").Select(t => Ticks(o, "wait", t)).ToArray();
        if (waits.Length > 1 && waits.Length != cells.Count) throw Wrong(o, $"wait= has {waits.Length} times; it should be one, or one for each of the {cells.Count} points");
        return cells.Select((c, i) => new MoverPoint(c, names[i], waits.Length == 0 ? 60 : waits[waits.Length == 1 ? 0 : i])).ToList();
    }

    private static MoverBody Body(Simulation sim, LevelObject o)
    {
        var size = Size(o) ?? throw Wrong(o, $"size={o.Data.Text("size")} should be so wide by so deep, as in 2x3, each from 1 to {MostWide}");
        string kind = o.Data.Text("body") ?? "platform";
        if (kind is not ("platform" or "cabin" or "block")) throw Wrong(o, $"body={kind} should be platform, cabin or block");
        if (kind == "platform" && o.Data.ContainsKey("height")) throw Wrong(o, "a platform has no height=; that is for body=cabin or body=block");
        foreach (string key in new[] { "walls", "open", "roof" })
            if (kind != "cabin" && o.Data.ContainsKey(key)) throw Wrong(o, $"a {kind} has no {key}=; that is for body=cabin");
        ushort of = Material("of", "wood");
        size = new Int3(size.X, Whole(o, "height", kind == "cabin" ? 2 : 1, 1, MostWide), size.Z);
        int turns = Turns(o);
        try
        {
            if (kind == "platform") return MoverBody.Platform(size.X, size.Z, of);
            if (kind == "block") return MoverBody.Block(size, of);
            var open = new List<FaceRef>();
            string sides = o.Data.Text("open") ?? "f";
            foreach (string part in sides == "none" ? Array.Empty<string>() : sides.Split(','))
            {
                int side = part switch { "f" => 0, "r" => 1, "b" => 2, "l" => 3, _ => throw Wrong(o, $"'{part}' in open= should be f, b, l or r, or all of it none") };
                Open((Side)((side + turns) % 4));
            }
            return MoverBody.Cabin(size, of, o.Data.ContainsKey("walls") ? Material("walls", "") : of, open, Flag(o, "roof", true));

            void Open(Side side) // all of that side, as high as somebody walks
            {
                for (int y = 0; y < Math.Min(2, size.Y); y++)
                    if (side is Side.North or Side.South) for (int x = 0; x < size.X; x++) open.Add(new(new(x, y, side == Side.North ? 0 : size.Z), Axis.Z));
                    else for (int z = 0; z < size.Z; z++) open.Add(new(new(side == Side.West ? 0 : size.X, y, z), Axis.X));
            }
        }
        catch (ArgumentException e) { throw Wrong(o, e.Message); }

        ushort Material(string key, string otherwise)
        {
            string name = o.Data.Text(key) ?? otherwise;
            return sim.World.Materials.TryId(name, out ushort id) && id != MaterialTable.Air && sim.World.Materials[id].Kind == MaterialKind.Solid ? id
                : throw Wrong(o, $"there is no solid material '{name}'" + (o.Data.ContainsKey(key) ? "" : $"; say what it is made of with {key}="));
        }
    }

    private const int MostWide = 64;

    /// <summary>How many cells along x and z, as it faces; null if that is written wrong.</summary>
    private static Int3? Size(LevelObject o)
    {
        if (o.Data.Text("size") is not { } text) return new Int3(1, 1, 1);
        var parts = text.Split('x');
        if (parts.Length != 2 || !IsWhole(parts[0], out int wide) || !IsWhole(parts[1], out int deep) || wide is < 1 or > MostWide || deep is < 1 or > MostWide) return null;
        return (o.Facing ?? 0) / 90 % 2 == 0 ? new Int3(wide, 1, deep) : new Int3(deep, 1, wide);
    }

    private static int Turns(LevelObject o) => (o.Facing ?? 0) is var f && f % 90 == 0 ? f / 90 : throw Wrong(o, "it turns by quarter turns only");

    // ---- hoists ----

    private static void BuildHoist(Level level, Simulation sim, LevelObject o, HashSet<LevelObject> early)
    {
        bool own = !o.Data.ContainsKey("mover");
        if (!own)
            foreach (string key in MoverKeys)
                if (key != "name" && o.Data.ContainsKey(key)) throw Wrong(o, $"{key}= belongs to the mover that mover= names, not to the hoist");
        Only(o, own ? MoverKeys.Concat(RopeKeys).ToArray() : RopeKeys.Prepend("name").ToArray());
        string name = Need(o, "name");
        if (sim.Hoists.Find(name) != null) throw Wrong(o, $"there is already a hoist '{name}'");
        var cage = own ? Spec(sim, o) : null;
        if (cage != null && cage.Schedule != MoverSchedule.OnDemand) throw Wrong(o, "a hoist goes where the weight takes it or where it is called, so it has no schedule=");
        string? mover = own ? name : NameIn(o, "mover"), other = NameIn(o, "other");
        double crank = o.Data.Text("crank") switch { "true" => Person, "false" => 0, _ => double.NaN };

        var made = new List<(LevelObject Object, Mover Mover)>();
        try
        {
            var first = own ? null : Listed("mover", mover!);
            var second = other != null ? Listed("other", other) : null;
            long weight = Grams("weight", Floor(cage?.Body ?? first!.Spec.Body) * CellWeight);
            var spec = new HoistSpec(name, mover!)
            {
                Other = other, Node = NameIn(o, "node"), Braked = Flag(o, "braked", false),
                Weight = weight, Counterweight = Grams("counterweight", second != null ? Floor(second.Spec.Body) * CellWeight : 0),
                Friction = Grams("friction", 5_000), SpeedPerKg = Whole(o, "speed_per_kg", 20, 1, HoistSpec.MaxSpeedPerKg),
                Crank = double.IsNaN(crank) ? Grams("crank", 0) : (long)crank * 1000,
            };
            if (own)
            {
                CheckStops(level, o, Mover, cage!.Points);
                first = Place(sim, o, cage);
                made.Add((o, first));
            }
            CheckStops(level, o, Hoist, first!.Points);
            if (spec.Crank == 0 && level.Objects.FirstOrDefault(x => x.Data.Ref(Hoist) == name && CrankOf(sim, x) is { } def && def.Verb(HoistSim.BrakeVerb) == null) is { } idle)
                throw Wrong(idle, $"the hoist '{name}' has no crank= that it could turn, as in crank=true");
            try { sim.Hoists.Add(spec); }
            catch (ArgumentException e) { throw Wrong(o, e.Message); }
        }
        catch
        {
            foreach (var (_, m) in made) sim.Movers.Remove(m);
            throw;
        }
        foreach (var (from, _) in made)
            if (from != o) early.Add(from);

        // One of the level that has not had its turn yet has it now.
        Mover Listed(string key, string called)
        {
            if (sim.Movers.Find(called) is { } there) return there;
            if (level.Objects.FirstOrDefault(x => x.Type == Mover && x.Data.Text("name") == called) is not { } listed) throw Wrong(o, $"{key}= names no mover: there is no '{called}'");
            var now = BuildMover(level, sim, listed);
            made.Add((listed, now));
            return now;
        }

        long Grams(string key, long otherwise) => o.Data.Text(key) is not { } text ? otherwise
            : Exact(text, HoistSpec.MaxWeight) ?? throw Wrong(o, $"{key}={text} should be a number of kg from 0 to {HoistSpec.MaxWeight / 1000}" + (key == "crank" ? ", or true" : ""));
    }

    /// <summary>How many cells a body covers, seen from above.</summary>
    private static long Floor(MoverBody body) =>
        body.Cells.Select(c => (c.Offset.X, c.Offset.Z)).Concat(body.Faces.Where(f => f.Axis == Axis.Y).Select(f => (f.Offset.X, f.Offset.Z))).Distinct().Count();

    // ---- what belongs to them ----

    /// <summary>The type of an object that is a crank as hoists mean it; null for anything else, also where the game has a handler of its own for the verb.</summary>
    private static EntityDef? CrankOf(Simulation sim, LevelObject o) =>
        sim.World.EntityDefs.TryGet(o.Type, out var def) && def.Verb(HoistSim.CrankVerb) != null && !sim.Verbs.IsOwn(def, HoistSim.CrankVerb) ? def : null;

    /// <summary>In a level with movers or hoists a crank says which hoist it is for (or its type does), and that is not the name of a mover.</summary>
    private static void CheckCranks(Level level, Simulation sim)
    {
        foreach (var thing in level.Objects)
        {
            if (CrankOf(sim, thing) is not { } def) continue;
            if (thing.Data.Ref(Hoist) is not { Length: > 0 } name)
            {
                if (def.Properties.ContainsKey(Hoist) || def.InitialState.ContainsKey(Hoist)) continue;
                throw Wrong(thing, "a crank needs hoist=, as in hoist=@coal");
            }
            if (Named(Mover) && !Named(Hoist)) throw Wrong(thing, $"hoist={name} names a mover, not a hoist");

            bool Named(string type) => level.Objects.Any(x => x.Type == type && x.Data.Text("name") == name);
        }
    }

    /// <summary>A button, lever or crank of the level that belongs to it and names a stop names one it has.</summary>
    private static void CheckStops(Level level, LevelObject o, string key, IReadOnlyList<MoverPoint> points)
    {
        foreach (var thing in level.Objects)
            if (!Knows(thing.Type) && thing.Data.Text("stop") is { } stop && thing.Data.Ref(key) == o.Data.Text("name") && !points.Any(p => p.Stop == stop))
                throw NoStop(thing, "stop", stop, points);
    }

    private static InvalidOperationException NoStop(LevelObject o, string key, string stop, IEnumerable<MoverPoint> points) =>
        Wrong(o, $"{key}={stop} is no stop; there is {string.Join(", ", points.Where(p => p.IsStop).Select(p => p.Stop))}");

    // ---- reading ----

    private static string Need(LevelObject o, string key) => o.Data.Text(key) is { Length: > 0 } text ? text : throw Wrong(o, $"a {o.Type} needs {key}=");

    /// <summary>A name, best written as a reference: only then it is looked for when the file is read, and gets the prefix of a prefab.</summary>
    private static string? NameIn(LevelObject o, string key) => o.Data.Text(key) switch
    {
        null => null,
        "" or "@" => throw Wrong(o, $"{key}= needs a name, as in {key}=@left"),
        var text when text.Contains(',') => throw Wrong(o, $"{key}={text} should be one name"),
        var text => text.TrimStart('@'),
    };

    private static bool Flag(LevelObject o, string key, bool otherwise) => o.Data.Text(key) switch
    {
        null => otherwise, "true" => true, "false" => false,
        var text => throw Wrong(o, $"{key}={text} should be true or false"),
    };

    private static int Whole(LevelObject o, string key, int otherwise, int least, int most) => o.Data.Text(key) is not { } text ? otherwise
        : IsWhole(text, out int n) && n >= least && n <= most ? n : throw Wrong(o, $"{key}={text} should be a whole number from {least} to {most}");

    /// <summary>A number with up to three places behind the point, in thousandths.</summary>
    private static int Thousandths(LevelObject o, string key, int otherwise, int least, int most) => o.Data.Text(key) is not { } text ? otherwise
        : Exact(text, most) is { } n && n >= least ? (int)n
        : throw Wrong(o, string.Create(CultureInfo.InvariantCulture, $"{key}={text} should be a number from {least / 1000m} to {most / 1000m}, with up to three places behind the point"));

    private static int Ticks(LevelObject o, string key, string text) =>
        Exact(text.EndsWith('s') ? text[..^1] : text, MoverSpec.MaxWaitTicks * 1000L / 60) is { } n ? (int)((n * 60 + 500) / 1000) : throw Wrong(o, $"'{text}' in {key}= should be a time in seconds, as in 2s");

    /// <summary>In thousandths, 0 to <paramref name="most"/>; null if it is not such a number.</summary>
    private static long? Exact(string text, long most) =>
        decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal n) && n <= most / 1000m && n * 1000 is var t && t == decimal.Truncate(t) ? (long)t : null;

    private static bool IsWhole(string text, out int n) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out n);

    private static void Only(LevelObject o, params ReadOnlySpan<string> keys)
    {
        foreach (string key in o.Data.Keys)
            if (!keys.Contains(key)) throw Wrong(o, $"a {o.Type} has no {key}=; it knows {string.Join(", ", keys.ToArray())}");
        if (o.Face != null) throw Wrong(o, $"a {o.Type} is not mounted on a face; drop face=");
    }

    private static InvalidOperationException Wrong(LevelObject o, string what) => new($"{o}: {what}");
}
