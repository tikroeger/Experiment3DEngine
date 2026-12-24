namespace Sim;

/// <summary>
/// Moves snow, sand and water through the fill layer. Amounts are integers
/// and only ever moved between cells, so material is conserved exactly and
/// the result is deterministic. Only cells near a recent change are looked at;
/// a settled world costs nothing.
/// </summary>
public sealed class MaterialSim
{
    /// <summary>Material that falls below this level is lost.</summary>
    public const int KillY = -16;

    private const int Full = 255;
    /// <summary>Smallest level difference that makes liquid flow to a neighbour holding liquid.</summary>
    private const int LiquidMinDiff = 4;
    /// <summary>Smallest amount of liquid that spreads onto a dry cell; less stays as a puddle.</summary>
    private const int LiquidMinSpread = 8;

    private static readonly (int Dx, int Dz)[] Sides =
    {
        (1, 0), (0, 1), (-1, 0), (0, -1), (1, 1), (-1, 1), (-1, -1), (1, -1),
    };

    private readonly World _world;
    private HashSet<Int3> _awake = new();
    private HashSet<Int3> _processing = new();
    private readonly HashSet<Int3> _received = new();
    private readonly List<Int3> _batch = new();
    private long _tick;

    public MaterialSim(World world)
    {
        _world = world;
        _world.Changed += Wake;
        // A door or window opened, shut, put in or taken out: what was held back may move now.
        _world.Entities.BlockingChanged += Wake;
        _world.Reloaded += OnReloaded;
        _world.AttachState("materials", 1, SaveState, PrepareState);
    }

    /// <summary>
    /// True if the awake set came from the most recent load (or, for a simulation attached
    /// after loading, from the save the world was loaded from). Waking everything on top of
    /// that is harmless but makes the continuation differ in detail from the run that was saved.
    /// </summary>
    public bool RestoredFromSave { get; private set; }

    // The clock and the awake set: which resting cells get looked at decides the order things
    // move in, so a loaded world only carries on exactly as the saved one if both come back.
    private void SaveState(BinaryWriter w)
    {
        w.Write(_tick);
        var keys = new long[_awake.Count];
        int i = 0;
        foreach (var c in _awake) keys[i++] = CellKey.Pack(c);
        ActiveFront.Write(w, keys.Order().ToArray());
    }

    /// <summary>
    /// The world was replaced by a load. Nothing is known about what rests, so everything
    /// holding fill is woken; a save that carries the awake set then replaces this guess.
    /// </summary>
    private void OnReloaded()
    {
        RestoredFromSave = false;
        _tick = 0;
        _awake.Clear();
        _received.Clear();
        WakeAll();
    }

    private Action PrepareState(BinaryReader r, int version)
    {
        long tick = r.ReadInt64();
        long[] keys = ActiveFront.Read(r);
        return () =>
        {
            RestoredFromSave = true;
            _tick = tick;
            _awake.Clear();
            foreach (long key in keys) _awake.Add(CellKey.Unpack(key));
        };
    }

    /// <summary>
    /// Horizontal extent of the simulated area, inclusive. Material that leaves it is
    /// lost at once, instead of raining down past the edge of the world.
    /// </summary>
    public (int MinX, int MinZ, int MaxX, int MaxZ)? Bounds { get; set; }

    /// <summary>Number of cells that will be examined on the next step; 0 means everything has settled.</summary>
    public int AwakeCount => _awake.Count;

    /// <summary>Marks a cell and its six neighbours for examination.</summary>
    public void Wake(Int3 c)
    {
        _awake.Add(c);
        _awake.Add(new Int3(c.X + 1, c.Y, c.Z));
        _awake.Add(new Int3(c.X - 1, c.Y, c.Z));
        _awake.Add(new Int3(c.X, c.Y + 1, c.Z));
        _awake.Add(new Int3(c.X, c.Y - 1, c.Z));
        _awake.Add(new Int3(c.X, c.Y, c.Z + 1));
        _awake.Add(new Int3(c.X, c.Y, c.Z - 1));
    }

    /// <summary>Wakes every cell that holds fill, e.g. after building or loading a world.</summary>
    public void WakeAll()
    {
        foreach (var (cc, chunk) in _world.Chunks)
        {
            for (int i = 0; i < Chunk.Volume; i++)
            {
                if (chunk.FillAmt[i] == 0) continue;
                int lx = i & Chunk.Mask, lz = (i >> Chunk.Bits) & Chunk.Mask, ly = i >> (2 * Chunk.Bits);
                _awake.Add(new Int3((cc.X << Chunk.Bits) + lx, (cc.Y << Chunk.Bits) + ly, (cc.Z << Chunk.Bits) + lz));
            }
        }
    }

    public void Step()
    {
        _tick++;
        (_processing, _awake) = (_awake, _processing);
        _awake.Clear();
        _received.Clear();

        // Bottom-up, so that a falling column closes up instead of stretching.
        _batch.Clear();
        _batch.AddRange(_processing);
        _batch.Sort(static (a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.X.CompareTo(b.X));

        foreach (var c in _batch) StepCell(c);
    }

    private void StepCell(Int3 c)
    {
        var (mat, amount) = _world.GetFill(c);
        if (amount == 0) return;
        // Material that arrived this tick waits a tick, so nothing travels more than one cell at a time.
        if (_received.Contains(c)) return;

        bool outside = Bounds is { } area && (c.X < area.MinX || c.X > area.MaxX || c.Z < area.MinZ || c.Z > area.MaxZ);
        if (c.Y < KillY || outside)
        {
            _world.SetFill(c, MaterialTable.Air, 0);
            return;
        }

        var def = _world.Materials[mat];
        if (TryFall(c, mat, amount, def)) return;
        if (def.Kind == MaterialKind.Liquid) Spread(c, mat, amount);
        else Slide(c, mat, amount, def);
    }

    /// <summary>A full block, or a body that is passing (<see cref="World.ClaimedByMover"/>): fill neither enters it nor falls through it.</summary>
    private bool Solid(Int3 c) => _world.IsFullSolid(c) || _world.ClaimedByMover(c);

    /// <summary>Does fill in the cell rest on a thin floor or a half block in it? Then it neither falls out nor is fallen through.</summary>
    private bool HasFloor(Int3 c) => _world.HasFloorIn(c);

    private bool TryFall(Int3 c, ushort mat, int amount, MaterialDef def)
    {
        if (HasFloor(c)) return false;
        var below = c + Int3.Down;
        if (Solid(below)) return false;

        var (belowMat, belowAmt) = _world.GetFill(below);
        if (belowAmt == 0 || belowMat == mat)
        {
            int moved = Math.Min(amount, Full - belowAmt);
            if (moved == 0) return false;
            Move(c, below, mat, amount, belowAmt, moved);
            return true;
        }

        // Snow and sand sink through water.
        if (def.Kind == MaterialKind.Granular && _world.Materials[belowMat].Kind == MaterialKind.Liquid)
        {
            _world.SetFill(below, mat, (byte)amount);
            _world.SetFill(c, belowMat, belowAmt);
            _received.Add(below);
            _received.Add(c);
            return true;
        }

        // Water on cold snow freezes into it.
        if (def.Kind == MaterialKind.Liquid && _world.Materials[belowMat].Soak is { } soak && soak.Liquid == def.Name
            && _world.GetTemperatureUnits(below) < soak.BelowC * World.TemperatureScale)
            return SoakInto(c, below, mat, amount, belowMat, belowAmt, soak);
        return false;
    }

    /// <summary>
    /// Converts liquid into the granular material under it, in whole quanta: first into the
    /// room left in the cell below, and if that is full, in place when all of it converts.
    /// </summary>
    private bool SoakInto(Int3 c, Int3 below, ushort liquid, int amount, ushort granular, int belowAmt, Soak soak)
    {
        int quanta = Math.Min(amount / soak.Units, (Full - belowAmt) / soak.Yield);
        if (quanta > 0)
        {
            _world.SetFill(below, granular, (byte)(belowAmt + quanta * soak.Yield));
            _world.SetFill(c, liquid, (byte)(amount - quanta * soak.Units));
            _received.Add(below);
            return true;
        }
        if (amount % soak.Units != 0 || amount / soak.Units * soak.Yield > Full) return false;
        _world.SetFill(c, granular, (byte)(amount / soak.Units * soak.Yield));
        _received.Add(c);
        return true;
    }

    /// <summary>Is there something under the cell that fill could rest on?</summary>
    private bool Supported(Int3 c)
    {
        if (HasFloor(c)) return true;
        var below = c + Int3.Down;
        if (Solid(below)) return true;
        // Liquid lies on snow or sand however deep it is, as it lies on the ground.
        var (belowMat, belowAmt) = _world.GetFill(below);
        return belowAmt == Full || (belowAmt > 0 && _world.Materials[belowMat].Kind == MaterialKind.Granular);
    }

    /// <summary>Can material pass sideways from one cell to a neighbour (orthogonal or diagonal)?</summary>
    private bool Open(Int3 c, Int3 n)
    {
        if (Solid(n)) return false;
        if (n.X == c.X || n.Z == c.Z) return !Walled(c, n);

        // Diagonal: both ways around the corner must be clear.
        var viaX = new Int3(n.X, c.Y, c.Z);
        var viaZ = new Int3(c.X, c.Y, n.Z);
        return !Solid(viaX) && !Solid(viaZ)
            && !Walled(c, viaX) && !Walled(viaX, n)
            && !Walled(c, viaZ) && !Walled(viaZ, n);
    }

    /// <summary>A direction to start with that varies by cell and tick, so piles do not lean one way.</summary>
    /// <summary>A thin wall between two neighbouring cells, or a shut door or a window in the opening: fill does not pass.</summary>
    private bool Walled(Int3 a, Int3 b) =>
        _world.WallBetween(a, b) || (_world.Blockers != null && _world.Entities.FaceBlocksMovement(FaceRef.Between(a, b)));

    private int Rotation(Int3 c) => (int)((_tick + c.X * 3L + c.Z * 5L) & 3);

    /// <summary>Granular: slide to the steepest neighbour if the slope exceeds what the material holds.</summary>
    private void Slide(Int3 c, ushort mat, int amount, MaterialDef def)
    {
        int rotation = Rotation(c);
        Int3 best = default;
        int bestAmt = 0, bestExcess = 0;

        for (int k = 0; k < 8; k++)
        {
            // Orthogonal directions are entries 0–3, diagonals 4–7; rotate within each group.
            int index = k < 4 ? (k + rotation) & 3 : 4 + ((k + rotation) & 3);
            var (dx, dz) = Sides[index];
            var n = new Int3(c.X + dx, c.Y, c.Z + dz);
            if (!Open(c, n)) continue;

            var (nMat, nAmt) = _world.GetFill(n);
            if (nAmt > 0 && nMat != mat) continue;
            if (nAmt == Full) continue;

            // A ledge counts as level ground: a pile only spills over an edge once it is
            // steeper than the material holds, so roofs and platforms keep a layer.
            int level = nAmt;
            int holds = index < 4 ? def.Repose : def.Repose * 181 / 128; // × √2 for diagonals
            int excess = amount - level - holds;
            if (excess > bestExcess)
            {
                bestExcess = excess;
                best = n;
                bestAmt = nAmt;
            }
        }

        if (bestExcess <= 0) return;
        int moved = Math.Min(Math.Min(amount, Full - bestAmt), (bestExcess + 1) / 2);
        if (moved > 0) Move(c, best, mat, amount, bestAmt, moved);
    }

    /// <summary>Liquid: even out with each orthogonal neighbour.</summary>
    private void Spread(Int3 c, ushort mat, int amount)
    {
        int rotation = Rotation(c);
        for (int k = 0; k < 4 && amount > 0; k++)
        {
            var (dx, dz) = Sides[(k + rotation) & 3];
            var n = new Int3(c.X + dx, c.Y, c.Z + dz);
            if (!Open(c, n)) continue;

            var (nMat, nAmt) = _world.GetFill(n);
            if (nAmt > 0 && nMat != mat) continue;

            int diff = amount - nAmt;
            int moved;
            if (nAmt == 0 && !Supported(n))
            {
                moved = amount; // over an edge: all of it runs off
            }
            else
            {
                if (nAmt == 0 ? amount < LiquidMinSpread : diff < LiquidMinDiff) continue;
                moved = diff / 2;
            }
            Move(c, n, mat, amount, nAmt, moved);
            amount -= moved;
        }
    }

    private void Move(Int3 from, Int3 to, ushort mat, int fromAmt, int toAmt, int moved)
    {
        _world.SetFill(to, mat, (byte)(toAmt + moved));
        _world.SetFill(from, mat, (byte)(fromAmt - moved));
        _received.Add(to);
    }

    /// <summary>
    /// Drops material onto whatever is highest in a column, as falling snow does.
    /// What does not fit in the landing cell stacks up in the cells above it.
    /// A surface of another material is landed on like ground: rain comes to lie on snow
    /// (and soaks in or runs off from there), snow on a pond (and sinks).
    /// All or nothing: returns false, and places nothing, if the column has no surface
    /// to land on or there is not room for all of it.
    /// </summary>
    public bool Deposit(int x, int z, int fromY, ushort mat, int amount) => Deposit(x, z, fromY, int.MaxValue, mat, amount);

    /// <summary>
    /// Throws material from a cell onto the column at (<paramref name="x"/>, <paramref name="z"/>),
    /// as a shovel does: it rises at most <paramref name="rise"/> cells above
    /// <paramref name="from"/>, less under a ceiling (<see cref="World.HighestOpenAbove"/>),
    /// crosses over at that height and comes down like <see cref="Deposit(int, int, int, ushort, int)"/>.
    /// So it can land on a bank or a ledge up to that high, never on top of the roof it was
    /// thrown under, and the heap it makes does not reach higher than the throw. Walls
    /// between the columns are the caller's business. All or nothing.
    /// </summary>
    public bool DepositThrown(Int3 from, int x, int z, int rise, ushort mat, int amount)
    {
        int top = _world.HighestOpenAbove(from, rise);
        return Deposit(x, z, top, top, mat, amount);
    }

    /// <param name="maxY">Nothing is placed above this height; what would stack higher does not fit.</param>
    private bool Deposit(int x, int z, int fromY, int maxY, ushort mat, int amount)
    {
        if (amount <= 0) return true;
        for (int y = fromY; y >= KillY; y--)
        {
            var c = new Int3(x, y, z);
            Int3 target;
            if (Solid(c)) target = c + Int3.Up;
            else
            {
                var (cellMat, cellAmt) = _world.GetFill(c);
                if (cellAmt == Full || (cellAmt > 0 && cellMat != mat)) target = c + Int3.Up;
                else if (cellAmt > 0 || HasFloor(c)) target = c;
                else continue;
            }
            if (target.Y > fromY) return false;

            // First make sure all of it fits, then place it.
            int room = 0, cells = 0;
            for (var t = target; room < amount; t += Int3.Up, cells++)
            {
                if (t.Y > maxY || Solid(t) || (cells > 0 && HasFloor(t))) return false;
                var (tMat, tAmt) = _world.GetFill(t);
                if (tAmt > 0 && tMat != mat) return false;
                room += Full - tAmt;
            }
            int left = amount;
            for (var t = target; left > 0; t += Int3.Up)
            {
                int tAmt = _world.GetFill(t).Amt;
                int fits = Math.Min(left, Full - tAmt);
                if (fits > 0) _world.SetFill(t, mat, (byte)(tAmt + fits));
                left -= fits;
            }
            return true;
        }
        return false;
    }
}
