namespace Sim;

/// <summary>One point of the course of a level: so many ticks after its beginning it stands at so many units.</summary>
public readonly record struct LevelPoint(long Tick, int Level);

/// <summary>
/// Liquid that stands at a level, whatever flows out of it or into it: the sea, a river, a spring, a
/// drain. At its mouth it is always as high as its level. Whatever of the same liquid hangs together
/// with the mouth, through open cells, rises and sinks after it by <see cref="Speed"/>; how it spreads
/// over a dry floor and pours down a shaft is the ordinary flow of <see cref="MaterialSim"/>.
/// Heights are in units of 1/255 m above the bottom of the cells with Y = 0.
/// Made with <see cref="LiquidSources.Add(string, string, IEnumerable{Box3}, double)"/>.
/// After a load there are new ones: ask for them by name.
/// </summary>
public sealed class LiquidSource
{
    /// <summary>One metre, the height of a cell, in units.</summary>
    public const int Metre = 255;
    /// <summary>No level is further from 0 than this, in metres.</summary>
    public const int MaxHeight = 10_000;
    /// <summary>The most points a course may have.</summary>
    public const int MaxPoints = 4096;
    /// <summary>While the level is moving the liquid follows it in steps of this many units, 1.6 cm: finer ones cost much and show nothing.</summary>
    public const int Ripple = 4;
    /// <summary>The longest a course may take, in ticks: a year.</summary>
    internal const long MaxTicks = 60L * 60 * 60 * 24 * 365;

    private readonly LiquidSources _owner;
    private readonly Box3[] _mouth;
    private LevelPoint[] _course = Array.Empty<LevelPoint>();
    private int _speed;
    private bool _open = true;
    /// <summary>Where <see cref="SetLevel"/> or the course has it, in units.</summary>
    private int _base;
    /// <summary>What is added goes from one height to another in so many ticks, of which some are over. At rest it is at the second, and both numbers of ticks are 0.</summary>
    private int _addedFrom, _addedTo;
    private long _addedTicks, _addedElapsed;

    internal LiquidSource(LiquidSources owner, string name, ushort liquid, Box3[] mouth, int level, int speed, bool open)
    {
        (_owner, Name, Liquid, _mouth, Boxes, _base, Shown, _speed, _open) = (owner, name, liquid, mouth, mouth, level, level, speed, open);
    }

    public string Name { get; }
    /// <summary>The material.</summary>
    public ushort Liquid { get; }
    /// <summary>Where it comes from, as it was given. Only the cells within <see cref="MaterialSim.Bounds"/> count.</summary>
    public IReadOnlyList<Box3> Mouth => _mouth;
    /// <summary>What of the mouth lies within the bounds. There may be nothing left of it.</summary>
    internal Box3[] Boxes { get; private set; }

    /// <summary>Where the level is now, in units: what it was set to or its course says, and <see cref="Added"/> on top.</summary>
    public int Level => Math.Clamp(_base + Added, -MaxHeight * Metre, MaxHeight * Metre);
    /// <summary><see cref="Level"/> in metres.</summary>
    public double Metres => Level / (double)Metre;
    /// <summary>Where the liquid at the mouth stands: <see cref="Level"/>, or less than <see cref="Ripple"/> units away from it while that moves; further only while it catches up with a jump.</summary>
    public int Shown { get; private set; }

    /// <summary>
    /// By how many units, 1 to 255, what hangs together with the mouth rises or sinks in a step of the world (10 a second).
    /// 2, the default, is 8 cm a second: a room fills in 13 s for each metre.
    /// </summary>
    public int Speed
    {
        get => _speed;
        set
        {
            _speed = CheckSpeed(value);
            _owner.LookAgain();
        }
    }

    /// <summary>False: it gives and takes nothing, and all of it is ordinary liquid. The course of its level goes on.</summary>
    public bool Open
    {
        get => _open;
        set
        {
            if (_open == value) return;
            _open = value;
            if (!value) _owner.Release(this);
            _owner.LookAgain();
        }
    }

    /// <summary>Units it has put into the world so far. What the world holds, less this and plus <see cref="Taken"/>, does not change through it.</summary>
    public long Given { get; internal set; }
    /// <summary>Units it has taken out of the world so far.</summary>
    public long Taken { get; internal set; }

    /// <summary>The points the level goes along; empty if it stands still.</summary>
    public IReadOnlyList<LevelPoint> Course => _course;
    /// <summary>Whether <see cref="Course"/> begins again at its end.</summary>
    public bool Repeats { get; private set; }
    /// <summary>How far along its course the level is, in ticks.</summary>
    public long Elapsed { get; private set; }

    /// <summary>How much stands on top of the course now, in units; below 0 it is taken away from it.</summary>
    public int Added => _addedTicks == 0 ? _addedTo : _addedFrom + (int)((_addedTo - (long)_addedFrom) * _addedElapsed / _addedTicks);
    /// <summary>Where <see cref="Added"/> is going, in units; the same if it is at rest.</summary>
    public int AddedTarget => _addedTo;

    /// <summary>
    /// Puts something on top of the level, whatever course that follows: a surge over a tide, or below 0 an ebb. It goes evenly from
    /// what is added now to so many metres, within so many seconds of simulated time or at once, and stays there; it takes the place of what was
    /// added before. <see cref="SetLevel"/>, <see cref="MoveTo"/> and <see cref="Follow"/> do not touch it.
    /// </summary>
    public void AddOnTop(double metres, double seconds = 0)
    {
        int to = Units(metres);
        long ticks = Ticks(seconds);
        (_addedFrom, _addedTo, _addedTicks, _addedElapsed) = (ticks == 0 ? 0 : Added, to, ticks, 0);
    }

    /// <summary>Is <see cref="Added"/> on its way?</summary>
    internal bool Adding => _addedTicks > 0;

    /// <summary>Puts the level somewhere at once and ends its course. The mouth goes there by up to a metre a step of the world (10 a second), everything else follows by <see cref="Speed"/>.</summary>
    public void SetLevel(double metres)
    {
        int level = Units(metres);
        EndCourse();
        _base = level;
    }

    /// <summary>Lets the level go evenly from where it is to somewhere else, within so many seconds of simulated time.</summary>
    public void MoveTo(double metres, double seconds)
    {
        int level = Units(metres);
        long ticks = Ticks(seconds);
        if (ticks == 0) SetLevel(metres);
        else SetCourse([new(0, _base), new(ticks, level)], repeats: false);
    }

    /// <summary>
    /// Lets the level go along points in time: seconds from now, rising, and metres. Before the first
    /// point it is as high as there, and after the last one it stays, or begins again if it <paramref name="repeats"/>.
    /// </summary>
    public void Follow(IEnumerable<(double Second, double Metres)> points, bool repeats = false)
    {
        ArgumentNullException.ThrowIfNull(points);
        SetCourse(CourseOf(points, repeats), repeats);
    }

    internal static LevelPoint[] CourseOf(IEnumerable<(double Second, double Metres)> points, bool repeats)
    {
        var course = points.Select(static p => new LevelPoint(Ticks(p.Second), Units(p.Metres))).ToArray();
        return CourseProblem(course, repeats) is { } wrong ? throw new ArgumentException(wrong, nameof(points)) : course;
    }

    private void SetCourse(LevelPoint[] course, bool repeats)
    {
        (_course, Repeats, Elapsed) = (course, repeats, 0);
        _base = LevelAt(0);
    }

    private void EndCourse() => (_course, Repeats, Elapsed) = (Array.Empty<LevelPoint>(), false, 0);

    private static string? CourseProblem(LevelPoint[] course, bool repeats)
    {
        if (course.Length is 0 or > MaxPoints) return $"A course has 1 to {MaxPoints} points";
        for (int i = 0; i < course.Length; i++)
        {
            if (course[i].Tick < 0 || course[i].Tick > MaxTicks || i > 0 && course[i].Tick <= course[i - 1].Tick) return "The points of a course follow one another in time";
            if (Math.Abs((long)course[i].Level) > MaxHeight * Metre) return $"A level is at most {MaxHeight} m from 0";
        }
        return repeats && course[^1].Tick == 0 ? "A course that repeats takes some time" : null;
    }

    /// <summary>The course goes on by so many ticks. True if the liquid has to follow.</summary>
    internal bool Advance(int ticks)
    {
        bool moving = false;
        if (_course.Length > 0)
        {
            Elapsed += ticks;
            if (Repeats) Elapsed %= _course[^1].Tick;
            _base = LevelAt(Elapsed);
            moving = Moving(Elapsed);
            if (!Repeats && Elapsed >= _course[^1].Tick) EndCourse();
        }
        if (Adding)
        {
            _addedElapsed += ticks;
            if (_addedElapsed >= _addedTicks) (_addedFrom, _addedTicks, _addedElapsed) = (0, 0, 0);
            else moving |= _addedFrom != _addedTo;
        }
        if (Level == Shown || moving && Math.Abs(Level - Shown) < Ripple) return false;
        // One layer of cells in a step: a jump of many metres over a wide sea would be too much for one.
        int layer = (int)Math.Floor(Shown / (double)Metre);
        Shown = Level > Shown ? Math.Min(Level, (layer + 1) * Metre)
            : Math.Max(Level, (Shown == layer * Metre ? layer - 1 : layer) * Metre);
        return true;
    }

    private int LevelAt(long tick)
    {
        int i = After(tick);
        if (i == 0) return _course[0].Level;
        if (i == _course.Length) return _course[^1].Level;
        var (from, to) = (_course[i - 1], _course[i]);
        return from.Level + (int)((to.Level - (long)from.Level) * (tick - from.Tick) / (to.Tick - from.Tick));
    }

    private bool Moving(long tick) => After(tick) is > 0 and var i && i < _course.Length && _course[i].Level != _course[i - 1].Level;

    /// <summary>The first point later than a tick.</summary>
    private int After(long tick)
    {
        int low = 0, high = _course.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (_course[middle].Tick > tick) high = middle;
            else low = middle + 1;
        }
        return low;
    }

    /// <summary>How much of a cell at a height is under the level.</summary>
    internal int Amount(int y) => Math.Clamp(Shown - y * Metre, 0, Metre);
    /// <summary>The height of the highest cells that anything of it stands in.</summary>
    internal int TopY => Shown > 0 ? (Shown - 1) / Metre : -(-Shown / Metre) - 1;

    /// <summary>Leaves away what lies outside, where nothing stays: it would be filled again in every step.</summary>
    internal void CutTo((int MinX, int MinZ, int MaxX, int MaxZ)? bounds)
    {
        Boxes = _mouth;
        if (bounds is not { } b) return;
        Boxes = _mouth.Select(box => new Box3(new(Math.Max(box.Min.X, b.MinX), box.Min.Y, Math.Max(box.Min.Z, b.MinZ)), new(Math.Min(box.Max.X, b.MaxX), box.Max.Y, Math.Min(box.Max.Z, b.MaxZ))))
            .Where(static box => box.IsValid).ToArray();
        Array.Sort(Boxes, LiquidSources.InOrder);
    }

    internal bool InMouth(Int3 c)
    {
        foreach (var box in Boxes) if (box.Contains(c)) return true;
        return false;
    }

    internal static int Units(double metres) => Math.Abs(metres) <= MaxHeight
        ? (int)Math.Round(metres * Metre)
        : throw new ArgumentOutOfRangeException(nameof(metres), $"A level is at most {MaxHeight} m from 0");

    private static long Ticks(double seconds) => seconds >= 0 && seconds * 60 <= MaxTicks
        ? (long)Math.Round(seconds * 60)
        : throw new ArgumentOutOfRangeException(nameof(seconds), "Must be 0 or more, and no more than a year");

    internal static int CheckSpeed(int speed) => speed is >= 1 and <= Metre ? speed : throw new ArgumentOutOfRangeException(nameof(speed), $"Must be 1 to {Metre}");

    // ---- saving ----

    internal void Save(BinaryWriter w)
    {
        w.Write(Name);
        w.Write(_owner.Materials[Liquid].Name);
        w.Write(_mouth.Length);
        foreach (var box in _mouth)
        {
            Write(w, box.Min);
            Write(w, box.Max);
        }
        w.Write((byte)_speed);
        w.Write(_open);
        w.Write(_base);
        w.Write(Shown);
        w.Write(Given);
        w.Write(Taken);
        w.Write(_course.Length);
        foreach (var point in _course)
        {
            w.Write(point.Tick);
            w.Write(point.Level);
        }
        w.Write(Repeats);
        w.Write(Elapsed);
        w.Write(_addedTo);
        w.Write(_addedTicks);
        if (!Adding) return;
        w.Write(_addedFrom);
        w.Write(_addedElapsed);
    }

    private static void Write(BinaryWriter w, Int3 c)
    {
        w.Write(c.X);
        w.Write(c.Y);
        w.Write(c.Z);
    }

    private static Int3 ReadCell(BinaryReader r) => new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());

    /// <summary>Reads and checks one; changes nothing.</summary>
    internal static LiquidSource Read(LiquidSources owner, MaterialTable materials, BinaryReader r)
    {
        string name = r.ReadString();
        string what = r.ReadString();
        if (name.Length == 0) throw LiquidSources.Damaged("a source without a name");
        if (!materials.TryId(what, out ushort liquid) || materials[liquid].Kind != MaterialKind.Liquid) throw LiquidSources.Damaged($"what comes out of '{name}'");
        int count = r.ReadInt32();
        if (count is < 1 or > LiquidSources.MaxBoxes) throw LiquidSources.Damaged($"the mouth of '{name}'");
        var boxes = new Box3[count];
        for (int i = 0; i < count; i++) boxes[i] = new Box3(ReadCell(r), ReadCell(r));
        if (LiquidSources.MouthProblem(boxes) != null) throw LiquidSources.Damaged($"the mouth of '{name}'");
        for (int i = 1; i < count; i++) if (LiquidSources.InOrder(boxes[i - 1], boxes[i]) > 0) throw LiquidSources.Damaged($"the mouth of '{name}'");
        int speed = r.ReadByte();
        byte open = r.ReadByte();
        if (speed == 0 || open > 1) throw LiquidSources.Damaged($"how '{name}' flows");
        int level = r.ReadInt32(), shown = r.ReadInt32();
        if (Math.Abs((long)level) > MaxHeight * Metre || Math.Abs((long)shown) > MaxHeight * Metre) throw LiquidSources.Damaged($"the level of '{name}'");
        long given = r.ReadInt64(), taken = r.ReadInt64();
        if (given < 0 || taken < 0) throw LiquidSources.Damaged($"what '{name}' has given");
        int points = r.ReadInt32();
        if (points is < 0 or > MaxPoints) throw LiquidSources.Damaged($"the course of '{name}'");
        var course = new LevelPoint[points];
        for (int i = 0; i < points; i++) course[i] = new(r.ReadInt64(), r.ReadInt32());
        byte repeats = r.ReadByte();
        long elapsed = r.ReadInt64();
        bool sound = repeats <= 1 && (points == 0 ? repeats == 0 && elapsed == 0
            : CourseProblem(course, repeats == 1) == null && elapsed >= 0 && elapsed < Math.Max(course[^1].Tick, 1));
        if (!sound) throw LiquidSources.Damaged($"the course of '{name}'");
        int addedTo = r.ReadInt32(), addedFrom = 0;
        long addedTicks = r.ReadInt64(), addedElapsed = 0;
        if (addedTicks != 0) (addedFrom, addedElapsed) = (r.ReadInt32(), r.ReadInt64());
        if (addedTicks is < 0 or > MaxTicks || addedElapsed < 0 || addedElapsed >= Math.Max(addedTicks, 1)
            || Math.Abs((long)addedTo) > MaxHeight * Metre || Math.Abs((long)addedFrom) > MaxHeight * Metre) throw LiquidSources.Damaged($"what is added to '{name}'");
        var source = new LiquidSource(owner, name, liquid, boxes, level, speed, open == 1)
        {
            Shown = shown, Given = given, Taken = taken, _course = course, Repeats = repeats == 1, Elapsed = elapsed,
            _addedFrom = addedFrom, _addedTo = addedTo, _addedTicks = addedTicks, _addedElapsed = addedElapsed,
        };
        if (points > 0 && source.LevelAt(elapsed) != level) throw LiquidSources.Damaged($"the level of '{name}'");
        return source;
    }
}
