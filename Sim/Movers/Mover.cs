namespace Sim;

/// <summary>
/// A body of several cells that moves by itself along a path of straight segments and takes
/// along what is on it. Made and commanded through <see cref="MoverSim"/>.
///
/// At a stop its body is part of the world: real cells and faces, which navigation, light,
/// water, sound, meshes and structural support see like any others (<see cref="InGrid"/>).
/// On the way it is not in the cells but at an exact position between them, and claims every
/// cell it touches (see <see cref="MoverClaims"/>).
/// </summary>
public sealed class Mover
{
    /// <summary>Units of position per cell. 1 mm/s is 60 units per tick and 1 mm/s² is 1 unit per tick per tick, so motion is exact.</summary>
    public const long UnitsPerCell = 3_600_000;

    internal const byte Whole = 0, Owned = 1, Broken = 2;

    internal Mover(int id, MoverSpec spec)
    {
        Id = id;
        Spec = spec;
        At = Toward = spec.Start;
        Heading = 1;
        Speed = spec.Speed;
        CellState = new byte[spec.Body.Cells.Count];
        FaceState = new byte[spec.Body.Faces.Count];
        RefreshShape();
        foreach (var c in SolidAt.Keys) Reach = Math.Max(Reach, Far(c));
        foreach (var f in FaceAt.Keys) Reach = Math.Max(Reach, Far(f.Cell));
        Reach++; // the deck on top
        static int Far(Int3 o) => Math.Max(Math.Max(Math.Abs(o.X), Math.Abs(o.Y)), Math.Abs(o.Z));
    }

    /// <summary>No part of it is farther than this from its origin, along any axis.</summary>
    internal int Reach { get; }

    /// <summary>Unique among the movers of a simulation, never reused, kept across save and load.</summary>
    public int Id { get; }
    public string Name => Spec.Name;
    public MoverSpec Spec { get; }
    public MoverBody Body => Spec.Body;
    public IReadOnlyList<MoverPoint> Points => Spec.Points;

    /// <summary>
    /// For how long it stays at a stop. One that people may ride on and that waits for nobody stays for a tick at least:
    /// in that they can take a step, and without it nobody would ever get on, or off from the middle of its deck.
    /// </summary>
    internal int WaitAt(int point) => Math.Max(Points[point].WaitTicks, Spec is { Carries: true, Rideable: true, MaxHoldTicks: 0 } ? 1 : 0);
    /// <summary>False once it was removed.</summary>
    public bool Alive { get; internal set; } = true;

    // ---- where it is ----

    /// <summary>The point last left (or being at).</summary>
    internal int At;
    /// <summary>The point it is on the way to; only means something while <see cref="Offset"/> is above 0.</summary>
    internal int Toward;
    /// <summary>Which way through the list of points: +1 or -1.</summary>
    internal int Heading;
    /// <summary>Units travelled from <see cref="At"/>, less than the length of the segment.</summary>
    internal long Offset;
    /// <summary>Units per tick.</summary>
    internal long Velocity;
    /// <summary>The direction of the last cell step (index into <see cref="MoverSim.Directions"/>); starts as "down", as if set down where it is.</summary>
    internal int LastDirection = 3;

    /// <summary>
    /// True at a stop: the body is in the world's cells and drawn with them. False on the way:
    /// it has to be drawn at <see cref="Position"/>.
    /// </summary>
    public bool InGrid { get; internal set; }
    /// <summary>Between two cells rather than exactly on one.</summary>
    public bool BetweenCells => Offset % UnitsPerCell != 0;
    /// <summary>Under way: not in the grid, and neither halted nor held up.</summary>
    public bool Moving => !InGrid && Velocity > 0;
    /// <summary>Set by <see cref="MoverSim.Start"/> and <see cref="MoverSim.Stop"/>. A stopped mover stays where it is, between two cells if need be.</summary>
    public bool Running { get; internal set; } = true;
    /// <summary>Top speed in mm/s. See <see cref="MoverSim.SetSpeed"/>.</summary>
    public int Speed { get; internal set; }
    /// <summary>The speed it is moving at now, in mm/s, rounded down.</summary>
    public int CurrentSpeed => (int)(Velocity / 60);

    /// <summary>The stop it is at (in the grid), or null.</summary>
    public string? CurrentStop => InGrid ? Points[At].Stop : null;
    /// <summary>What it is held up by, or null.</summary>
    public MoverBlock? BlockedBy { get; internal set; }

    /// <summary>The stops it has been called to and not served yet, first come first (<see cref="MoverSchedule.OnDemand"/>).</summary>
    public IEnumerable<string> Calls => Requests.Select(i => Points[i].Stop!);

    /// <summary>One cell step along the present segment.</summary>
    internal Int3 Direction => Unit(Points[At].Cell, Points[Toward].Cell);

    internal static Int3 Unit(Int3 a, Int3 b) => new(Math.Sign(b.X - a.X), Math.Sign(b.Y - a.Y), Math.Sign(b.Z - a.Z));

    internal static long Distance(Int3 a, Int3 b) => (Math.Abs((long)b.X - a.X) + Math.Abs((long)b.Y - a.Y) + Math.Abs((long)b.Z - a.Z)) * UnitsPerCell;

    internal long SegmentLength => Distance(Points[At].Cell, Points[Toward].Cell);

    /// <summary>The cell-aligned place it is on or was on last.</summary>
    internal Int3 BaseCell => Along((int)(Offset / UnitsPerCell));

    /// <summary>
    /// The cell its origin counts as being in: the nearest. Riders and what they carry belong
    /// to cells counted from here, and change over when the body is half way.
    /// </summary>
    public Int3 Origin => Along((int)((Offset + UnitsPerCell / 2) / UnitsPerCell));

    private Int3 Along(int cells)
    {
        var p = Points[At].Cell;
        if (cells == 0) return p;
        var d = Direction;
        return new Int3(p.X + d.X * cells, p.Y + d.Y * cells, p.Z + d.Z * cells);
    }

    /// <summary>The exact position of the body's origin (its lowest corner), in <see cref="UnitsPerCell"/>.</summary>
    public (long X, long Y, long Z) Position
    {
        get
        {
            var p = Points[At].Cell;
            var d = Offset == 0 ? Int3.Zero : Direction;
            return (p.X * UnitsPerCell + d.X * Offset, p.Y * UnitsPerCell + d.Y * Offset, p.Z * UnitsPerCell + d.Z * Offset);
        }
    }

    /// <summary><see cref="Position"/> in metres, for drawing.</summary>
    public double X => Position.X / (double)UnitsPerCell;
    public double Y => Position.Y / (double)UnitsPerCell;
    public double Z => Position.Z / (double)UnitsPerCell;

    // ---- what it is made of ----

    /// <summary>Per body cell: <see cref="Broken"/> or not.</summary>
    internal readonly byte[] CellState;
    /// <summary>Per body face: written into the grid by the mover (<see cref="Owned"/>), not written because the world or another mover has a face there (<see cref="Whole"/>), or broken.</summary>
    internal readonly byte[] FaceState;

    /// <summary>
    /// Goes up whenever <see cref="CellBroken"/>, <see cref="FaceBroken"/> or <see cref="CarriedFill"/>
    /// has changed: a view that draws the body on its way builds its mesh anew then, and not before.
    /// Broken parts change only at a stop, where the chunks show the body. Fill is taken up when it
    /// leaves and put down when it arrives, but on the way too: a platform that goes up into snow or
    /// water takes that onto its deck. Not saved: a load makes new movers, which count anew.
    /// </summary>
    public int Version { get; internal set; }

    /// <summary>
    /// How far the body is, in metres, from the cells that it and what goes with it count as being
    /// in: from <see cref="Origin"/>. Zero at a stop. See <see cref="MoverSim.ListDisplaced"/>.
    /// </summary>
    public (double X, double Y, double Z) Displacement => InGrid ? default : (X - Origin.X, Y - Origin.Y, Z - Origin.Z);

    /// <summary>
    /// Has the part of the body been destroyed? Something that is dug or knocked out of the body while it is at a stop is gone for good;
    /// noticed when it is about to leave. Never changes on the way.
    /// </summary>
    public bool CellBroken(int index) => CellState[index] == Broken;
    public bool FaceBroken(int index) => FaceState[index] == Broken;

    // Derived from the body and what of it is broken.
    internal readonly Dictionary<Int3, int> SolidAt = new();
    internal readonly Dictionary<FaceRef, int> FaceAt = new();
    internal readonly List<Int3> Deck = new();
    internal readonly HashSet<Int3> DeckSet = new();
    internal readonly HashSet<Int3> SlabDeck = new();

    internal void RefreshShape()
    {
        SolidAt.Clear();
        FaceAt.Clear();
        Deck.Clear();
        DeckSet.Clear();
        SlabDeck.Clear();
        for (int i = 0; i < CellState.Length; i++)
            if (CellState[i] != Broken) SolidAt[Body.Cells[i].Offset] = i;
        for (int i = 0; i < FaceState.Length; i++)
            if (FaceState[i] != Broken) FaceAt[new FaceRef(Body.Faces[i].Offset, Body.Faces[i].Axis)] = i;
        for (int i = 0; i < CellState.Length; i++)
        {
            if (CellState[i] == Broken) continue;
            var c = Body.Cells[i];
            if (c.Shape == CellShape.Slab) { AddDeck(c.Offset); SlabDeck.Add(c.Offset); }
            else if (!SolidAt.ContainsKey(c.Offset + Int3.Up)) AddDeck(c.Offset + Int3.Up);
            else if (Body.Cells[SolidAt[c.Offset + Int3.Up]].Shape == CellShape.Slab) AddDeck(c.Offset + Int3.Up);
        }
        for (int i = 0; i < FaceState.Length; i++)
        {
            var f = Body.Faces[i];
            if (FaceState[i] == Broken || f.Axis != Axis.Y) continue;
            if (!SolidAt.TryGetValue(f.Offset, out int solid) || Body.Cells[solid].Shape == CellShape.Slab) AddDeck(f.Offset);
        }
    }

    private void AddDeck(Int3 o)
    {
        if (DeckSet.Add(o)) Deck.Add(o);
    }

    // ---- what is on it ----

    internal struct Thing
    {
        public int Id;
        /// <summary>Its cell, counted from <see cref="Origin"/>.</summary>
        public Int3 Offset;
        /// <summary>Not riding but pushed along in front, for this cell step only.</summary>
        public bool Pushed;
    }

    internal readonly List<Thing> Agents = new();
    internal readonly List<Thing> Entities = new();
    internal readonly List<int> Attached = new();
    /// <summary>Fill it took out of the grid when it set out, by offset, lowest first.</summary>
    internal readonly List<(Int3 Offset, ushort Material, byte Amount)> Fill = new();

    /// <summary>Ids of the agents on it, at a stop or on the way.</summary>
    public IEnumerable<int> Riders => Agents.Where(a => !a.Pushed).Select(a => a.Id);
    /// <summary>Ids of the entities it is carrying at the moment, those fixed to it included; empty at a stop. Those it pushes are not in it: see <see cref="MoverSim.ListDisplaced"/>.</summary>
    public IEnumerable<int> CarriedEntities => Entities.Where(e => !e.Pushed).Select(e => e.Id);
    /// <summary>Loose fill it is carrying at the moment, by offset from the origin; at a stop it lies in the grid. Can change on the way: see <see cref="Version"/>.</summary>
    public IReadOnlyList<(Int3 Offset, ushort Material, byte Amount)> CarriedFill => Fill;

    // ---- what it is up to ----

    internal readonly List<int> Requests = new();
    internal int Wait, Hold, Retry, CrushWait;
    /// <summary>
    /// More than 0 while it would go on but for people in the middle of a step in its way or onto it: they end that step, and
    /// nobody begins another there (<see cref="MoverSim.KeepsOut"/>). Counts the ticks, up to one more than <see cref="MoverSim.LeaveTicks"/>.
    /// </summary>
    internal int Insists;
    /// <summary>While it insists on its way ahead: the cells and the faces that have to become free, those before what it pushes included.</summary>
    internal readonly HashSet<Int3> KeepClear = new();
    internal readonly List<FaceRef> KeepClearFaces = new();
    /// <summary>It has reached the stop <see cref="At"/> but something is where the body belongs.</summary>
    internal bool Docking;

    // Cells and faces it holds in MoverClaims at the moment.
    internal readonly List<Int3> ClaimedCells = new();
    internal readonly List<Int3> ClaimedOpaque = new();
    internal readonly List<(Int3 Cell, ushort Material)> ClaimedHalfBlocks = new(); // each of them in ClaimedCells too
    internal readonly List<(FaceRef Face, ushort Material)> ClaimedFaces = new();

    /// <summary>
    /// <see cref="World.BuiltVersion"/> and <see cref="EntityStore.BlockingVersion"/> when it last found the
    /// way through the cell it is entering clear. Saved as whether they are still the same.
    /// </summary>
    internal (int Built, int Blocking) Looked = (-1, -1);
    /// <summary>Cells where a game has put something solid while this body was claiming them, between two cells.</summary>
    internal readonly List<Int3> BuiltInto = new();

    /// <summary>The hoist whose rope it hangs on (<see cref="HoistSim"/>), or null: then it goes by itself.</summary>
    public Hoist? Hoist { get; internal set; }

    internal bool IsLoop => Spec.Schedule == MoverSchedule.Loop;

    internal bool StopsAt(int point)
    {
        if (!Points[point].IsStop) return false;
        if (Spec.Schedule != MoverSchedule.OnDemand || Requests.Count == 0 || Requests.Contains(point)) return true;
        return point == 0 || point == Points.Count - 1;
    }

    /// <summary>The next point in a direction, or -1 past the end of a path that is no loop.</summary>
    internal int Next(int point, int heading)
    {
        int n = point + heading;
        if (IsLoop) return (n + Points.Count) % Points.Count;
        return n < 0 || n >= Points.Count ? -1 : n;
    }

    internal int StopIndex(string stop)
    {
        for (int i = 0; i < Points.Count; i++)
            if (Points[i].Stop == stop) return i;
        return -1;
    }

    public override string ToString() => $"{Name}#{Id}";
}
