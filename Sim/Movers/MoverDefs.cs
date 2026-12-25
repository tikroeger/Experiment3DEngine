namespace Sim;

/// <summary>A solid cell of a mover's body, relative to the body's origin.</summary>
public readonly record struct MoverCell(Int3 Offset, ushort Material, CellShape Shape = CellShape.Full);

/// <summary>A thin wall or floor of a mover's body, on the low face of a cell relative to the body's origin.</summary>
public readonly record struct MoverFace(Int3 Offset, Axis Axis, ushort Material);

/// <summary>
/// What a mover is made of: solid cells, thin walls and floors, or both. Things ride on its
/// <em>deck</em>: the cells directly above a full cell or a thin floor, and the cell of a half
/// block itself. The roof of a cabin is deck as well.
/// </summary>
public sealed class MoverBody
{
    /// <summary>The most cells and faces together.</summary>
    public const int MaxParts = 4096;
    /// <summary>The farthest a part may be from the origin along an axis.</summary>
    public const int MaxOffset = 256;

    public MoverBody(IEnumerable<MoverCell>? cells, IEnumerable<MoverFace>? faces = null)
    {
        Cells = Array.AsReadOnly(cells?.ToArray() ?? Array.Empty<MoverCell>());
        Faces = Array.AsReadOnly(faces?.ToArray() ?? Array.Empty<MoverFace>());
        if (Cells.Count + Faces.Count == 0) throw new ArgumentException("A mover needs at least one cell or face");
        if (Cells.Count + Faces.Count > MaxParts) throw new ArgumentException($"A mover may have at most {MaxParts} cells and faces");
        var seen = new HashSet<Int3>();
        foreach (var c in Cells)
        {
            if (!Near(c.Offset) || !seen.Add(c.Offset)) throw new ArgumentException($"Cell {c.Offset} of a mover is too far out or given twice");
            if (c.Shape > CellShape.Slab) throw new ArgumentException("Unknown cell shape");
        }
        var faceSeen = new HashSet<FaceRef>();
        foreach (var f in Faces)
        {
            if (f.Axis > Axis.Z) throw new ArgumentException("Unknown axis");
            if (!Near(f.Offset) || !faceSeen.Add(new FaceRef(f.Offset, f.Axis))) throw new ArgumentException($"Face {f.Offset} of a mover is too far out or given twice");
        }
    }

    public IReadOnlyList<MoverCell> Cells { get; }
    public IReadOnlyList<MoverFace> Faces { get; }

    private static bool Near(Int3 o) =>
        o.X is >= -MaxOffset and <= MaxOffset && o.Y is >= -MaxOffset and <= MaxOffset && o.Z is >= -MaxOffset and <= MaxOffset;

    /// <summary>A thin floor: a lift platform, a stage, a trapdoor.</summary>
    public static MoverBody Platform(int width, int depth, ushort material) =>
        new(null, from z in Enumerable.Range(0, depth) from x in Enumerable.Range(0, width) select new MoverFace(new Int3(x, 0, z), Axis.Y, material));

    /// <summary>A box of full cells: a sliding block.</summary>
    public static MoverBody Block(Int3 size, ushort material) =>
        new(from y in Enumerable.Range(0, size.Y) from z in Enumerable.Range(0, size.Z) from x in Enumerable.Range(0, size.X)
            select new MoverCell(new Int3(x, y, z), material));

    /// <summary>
    /// A cabin: a thin floor, thin walls around it and, if <paramref name="roof"/> is set, a thin
    /// ceiling. The faces in <paramref name="openings"/> are left out (a door opening is two of
    /// them, one above the other). The interior is <paramref name="size"/> cells.
    /// </summary>
    public static MoverBody Cabin(Int3 size, ushort floor, ushort wall, IEnumerable<FaceRef>? openings = null, bool roof = true)
    {
        var open = openings == null ? new HashSet<FaceRef>() : new HashSet<FaceRef>(openings);
        var faces = new List<MoverFace>();
        void Add(int x, int y, int z, Axis axis, ushort material)
        {
            var at = new Int3(x, y, z);
            if (!open.Contains(new FaceRef(at, axis))) faces.Add(new MoverFace(at, axis, material));
        }
        for (int z = 0; z < size.Z; z++)
        for (int x = 0; x < size.X; x++)
        {
            Add(x, 0, z, Axis.Y, floor);
            if (roof) Add(x, size.Y, z, Axis.Y, floor);
        }
        for (int y = 0; y < size.Y; y++)
        {
            for (int z = 0; z < size.Z; z++) { Add(0, y, z, Axis.X, wall); Add(size.X, y, z, Axis.X, wall); }
            for (int x = 0; x < size.X; x++) { Add(x, y, 0, Axis.Z, wall); Add(x, y, size.Z, Axis.Z, wall); }
        }
        return new MoverBody(null, faces);
    }
}

/// <summary>
/// A point of a mover's path: where its origin is when it is there. One with a name is a stop;
/// one without is only passed through (a corner of the path).
/// </summary>
/// <param name="WaitTicks">How long it stays at least, in ticks of simulated time. At least 1 where people may ride and <see cref="MoverSpec.MaxHoldTicks"/> is 0.</param>
public sealed record MoverPoint(Int3 Cell, string? Stop = null, int WaitTicks = 60)
{
    public bool IsStop => Stop != null;
}

/// <summary>When a mover sets out and where to.</summary>
public enum MoverSchedule : byte
{
    /// <summary>It stays where it is until it is sent or called to a stop. Calls are served in the order they came, those on the way along with them.</summary>
    OnDemand,
    /// <summary>From one end of the path to the other and back, stopping at every stop.</summary>
    BackAndForth,
    /// <summary>Round and round: from the last point on to the first.</summary>
    Loop,
}

/// <summary>What a mover does about an agent or an entity in its way.</summary>
public enum MoverRule : byte
{
    /// <summary>It stops in front of it and waits until the way is free.</summary>
    Stop,
    /// <summary>It pushes it along, or makes an agent step aside; where neither is possible it stops.</summary>
    Push,
    /// <summary>It presses on: <see cref="MoverSim.Crushed"/> is raised, and again every second for as long as the thing is there.</summary>
    Crush,
    /// <summary>It pushes, and crushes what cannot give way any more.</summary>
    PushOrCrush,
}

/// <summary>Everything that defines a mover. Saved with the world in full, so a file brings its movers back by itself.</summary>
public sealed record MoverSpec(string Name, MoverBody Body, IReadOnlyList<MoverPoint> Points)
{
    /// <summary>Fastest speed allowed: 20 m/s, a third of a cell per tick.</summary>
    public const int MaxSpeed = 20_000;
    public const int MaxAcceleration = 100_000;
    public const int MaxPoints = 1024;
    public const int MaxCoordinate = 1_000_000;
    public const int MaxWaitTicks = 100_000_000;
    public const int MaxShoveReach = 8;

    public MoverSchedule Schedule { get; init; } = MoverSchedule.OnDemand;
    /// <summary>Speed in millimetres per second. Exact: 1 mm/s is 60 of <see cref="Mover.UnitsPerCell"/> per tick.</summary>
    public int Speed { get; init; } = 1500;
    /// <summary>Speeding up and braking, in millimetres per second squared; 0 for full speed at once.</summary>
    public int Acceleration { get; init; }
    /// <summary>The point it starts at, which must be a stop.</summary>
    public int Start { get; init; }
    public bool Running { get; init; } = true;

    /// <summary>
    /// Takes along what is on its deck. A trapdoor that slides away from under people does not:
    /// what stood on it is left without a floor, and falls. Nor does it wait for those who are walking on
    /// or onto it, unless it has half blocks (<see cref="MaxHoldTicks"/>).
    /// </summary>
    public bool Carries { get; init; } = true;
    /// <summary>Whether <see cref="Simulation.OrderMove"/> may plan routes that ride on it.</summary>
    public bool Rideable { get; init; } = true;

    public MoverRule OnAgent { get; init; } = MoverRule.Stop;
    public MoverRule OnEntity { get; init; } = MoverRule.Stop;
    /// <summary>
    /// The most fill (snow, sand, water; 1/255 of a cell) in one cell in its way that it shoves
    /// aside; it stops at more. 0 stops at any fill, 255 is a plough. Fill is never lost.
    /// </summary>
    public int FillLimit { get; init; } = 255;
    /// <summary>How many cells beside the body shoved fill may be spread over.</summary>
    public int ShoveReach { get; init; } = 2;
    /// <summary>
    /// How long, in ticks, it waits at a stop for agents who are walking on, off or across it.
    /// After that they are stopped on the cell they are stepping onto, and it sets out; those
    /// carried off resume their walk at the next stop. One that carries nobody waits like this only for those
    /// at its half blocks, whose feet would be in it; for anybody else it does not wait at all.
    /// </summary>
    public int MaxHoldTicks { get; init; } = 600;

    /// <summary>Throws an <see cref="ArgumentException"/> if a mover like this cannot exist. The loader applies the same test.</summary>
    internal void Validate(MaterialTable materials)
    {
        ArgumentException.ThrowIfNullOrEmpty(Name);
        Need(IsText(Name), "the name is not valid text");
        ArgumentNullException.ThrowIfNull(Body);
        ArgumentNullException.ThrowIfNull(Points);
        static void Need(bool ok, string what) { if (!ok) throw new ArgumentException($"Mover: {what}"); }

        foreach (var c in Body.Cells) Need(IsStructure(materials, c.Material), "a cell needs a solid material");
        foreach (var f in Body.Faces) Need(IsStructure(materials, f.Material), "a face needs a solid material");
        Need(Schedule <= MoverSchedule.Loop, "unknown schedule");
        Need(OnAgent <= MoverRule.PushOrCrush && OnEntity <= MoverRule.PushOrCrush, "unknown rule");
        Need(Speed is >= 1 and <= MaxSpeed, $"speed must be 1 to {MaxSpeed} mm/s");
        Need(Acceleration is >= 0 and <= MaxAcceleration, $"acceleration must be 0 to {MaxAcceleration} mm/s²");
        Need(FillLimit is >= 0 and <= 255, "fill limit must be 0 to 255");
        Need(ShoveReach is >= 1 and <= MaxShoveReach, $"shove reach must be 1 to {MaxShoveReach}");
        Need(MaxHoldTicks is >= 0 and <= MaxWaitTicks, "hold time out of range");

        Need(Points.Count is >= 2 and <= MaxPoints, $"a path has 2 to {MaxPoints} points");
        Need(Start >= 0 && Start < Points.Count && Points[Start] is { IsStop: true }, "it must start at a stop");
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < Points.Count; i++)
        {
            var p = Points[i];
            Need(p != null, "a point is missing");
            Need(Math.Abs((long)p!.Cell.X) <= MaxCoordinate && Math.Abs((long)p.Cell.Y) <= MaxCoordinate && Math.Abs((long)p.Cell.Z) <= MaxCoordinate, "a point is too far out");
            Need(p.WaitTicks is >= 0 and <= MaxWaitTicks, "waiting time out of range");
            if (p.Stop != null) Need(p.Stop.Length > 0 && IsText(p.Stop) && names.Add(p.Stop), "stops need names, each its own");
            if (i + 1 < Points.Count || Schedule == MoverSchedule.Loop)
            {
                var q = Points[(i + 1) % Points.Count];
                Need(q != null, "a point is missing");
                int axes = (p.Cell.X != q!.Cell.X ? 1 : 0) + (p.Cell.Y != q.Cell.Y ? 1 : 0) + (p.Cell.Z != q.Cell.Z ? 1 : 0);
                Need(axes == 1, "from one point to the next the path runs straight along one axis");
            }
        }
        if (Schedule != MoverSchedule.Loop) Need(Points[0].IsStop && Points[^1].IsStop, "both ends of the path must be stops");
    }

    /// <summary>A string with half a surrogate pair cannot be written to a file and read back as it was.</summary>
    private static bool IsText(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (!char.IsSurrogate(s[i])) continue;
            if (!char.IsSurrogatePair(s, i)) return false;
            i++;
        }
        return true;
    }

    private static bool IsStructure(MaterialTable materials, ushort id) =>
        id != MaterialTable.Air && id < materials.Count && materials[id].Kind == MaterialKind.Solid;
}

/// <summary>What stands in a mover's way. A belt counts as a solid.</summary>
public enum MoverObstacle : byte { Solid, Agent, Entity, Fill, Mover }

/// <summary>Why a mover is not moving on. Ids are -1 where they do not apply.</summary>
/// <param name="Rider">The agent or entity is not in front of the mover but riding on it, and would hit something.</param>
public readonly record struct MoverBlock(MoverObstacle Kind, Int3 Cell, int AgentId = -1, int EntityId = -1, bool Rider = false);

public enum MoverEventKind : byte { Departed, Arrived, Blocked, RiderOn, RiderOff, Crushed }

/// <summary>
/// Something a mover did, for rules written as data: <see cref="Name"/> reads
/// "<c>lift.arrived</c>", and <see cref="Stop"/> names the stop it left or reached.
/// </summary>
public readonly record struct MoverEvent(MoverEventKind Kind, Mover Mover, string? Stop, Agent? Agent, Entity? Entity, MoverBlock? Block)
{
    public string Name => Mover.Name + Kind switch
    {
        MoverEventKind.Departed => ".departed",
        MoverEventKind.Arrived => ".arrived",
        MoverEventKind.Blocked => ".blocked",
        MoverEventKind.RiderOn => ".rideron",
        MoverEventKind.RiderOff => ".rideroff",
        _ => ".crushed",
    };
}
