namespace Sim;

/// <summary>
/// Limited destruction and construction of the world's structure: blocks, half blocks and
/// thin walls and floors. One place through which pieces are damaged, broken, placed and
/// removed, with the checks and events games need, so that a player's pickaxe, a builder's
/// order and a level script all take the same path.
///
/// Every change is made through the world's own setters, so meshes are marked dirty, fill
/// starts to flow, heat and gas wake, lights and sky cover are refreshed, and navigation,
/// which reads the cells directly, sees it at once.
///
/// What can break is the level designer's choice: a material without
/// <see cref="MaterialDef.HitPoints"/> cannot be damaged, and a cell can be protected.
///
/// Whole numbers only, fixed orders, no clock but its own step counter: the same calls give
/// the same world. Its state is saved with the world in the block <c>structure</c>.
/// </summary>
public sealed partial class StructureSim
{
    /// <summary>The largest blast radius <see cref="Explode"/> accepts, in cells.</summary>
    public const int MaxBlastRadius = 16;
    /// <summary>How many cells, its own included, debris may pile up through when there is no room; the rest is lost and counted.</summary>
    public const int DebrisStack = 4;

    private static readonly Int3[] Unit = { new(1, 0, 0), new(0, 1, 0), new(0, 0, 1) };

    private readonly World _world;
    private readonly Dictionary<Piece, (ushort Mat, CellShape Shape, int Damage)> _damage = new();
    private readonly Dictionary<Int3, ProtectedChunk> _protected = new();
    private int _protectedCount;

    private sealed class ProtectedChunk
    {
        public readonly ulong[] Bits = new ulong[Chunk.Volume / 64];
        public int Count;
    }

    public StructureSim(World world)
    {
        _world = world;
        // First the block: if one is waiting and is bad, this throws and nothing has been hooked up.
        world.AttachState(StateKey, StateVersion, SaveState, PrepareState);
        world.Reloaded += Reset;
        world.ChangedNow += ForgetDamage;
    }

    /// <summary>
    /// Damage goes with the piece, also when somebody else takes it away: the wall of a lift that
    /// leaves, a block a script removes. One of the same kind put there later starts whole, as after a load.
    /// </summary>
    private void ForgetDamage(Int3 cell)
    {
        if (_damage.Count == 0) return;
        for (int part = 0; part < 4; part++)
        {
            var piece = new Piece(cell, (PiecePart)part);
            if (!_damage.TryGetValue(piece, out var record)) continue;
            var (mat, shape) = Read(piece);
            if (mat != record.Mat || shape != record.Shape) _damage.Remove(piece);
        }
    }

    private StructureSim(World world, bool detached)
    {
        _world = world;
    }

    /// <summary>Reads and checks a saved block against a world's materials without anything taking it in; throws if it is bad.</summary>
    internal static void CheckState(World world, BinaryReader reader, int version) =>
        new StructureSim(world, detached: true).PrepareState(reader, version);

    public World World => _world;

    /// <summary>Steps taken so far; the clock collapses are timed on.</summary>
    public long StepCount => _step;

    // ---- events ----

    /// <summary>A piece took damage and still stands.</summary>
    public event Action<DamagedEvent>? Damaged;
    /// <summary>A piece broke: by damage, by collapse or by a script. The world has already changed.</summary>
    public event Action<BrokenEvent>? Broken;
    /// <summary>A piece was placed through <see cref="Place"/> or a finished blueprint.</summary>
    public event Action<BuiltEvent>? Placed;
    /// <summary>A piece was taken away whole through <see cref="Remove"/>.</summary>
    public event Action<BuiltEvent>? Removed;
    /// <summary>An explosion went off; raised after all its damage.</summary>
    public event Action<ExplodedEvent>? Exploded;

    // ---- counters (saved) ----

    /// <summary>Units of debris put into the world by breaking pieces, all materials together.</summary>
    public long DebrisPlaced { get; private set; }
    /// <summary>Units of debris that found no room and are gone.</summary>
    public long DebrisLost { get; private set; }
    /// <summary>Units of fill wiped out by full blocks placed with <see cref="BuildFlags.IgnoreFill"/>.</summary>
    public long FillDestroyed { get; private set; }
    /// <summary>Pieces broken so far, whatever the cause.</summary>
    public long BrokenCount { get; private set; }

    // ---- reading pieces ----

    private (ushort Mat, CellShape Shape) Read(Piece p)
    {
        if (!_world.Chunks.TryGetValue(World.ChunkOf(p.Cell), out var c)) return (MaterialTable.Air, CellShape.Full);
        int i = World.LocalIndex(p.Cell);
        return p.Part switch
        {
            PiecePart.Solid => (c.Solid[i], (CellShape)c.Shape[i]),
            PiecePart.FaceX => (c.FaceX[i], CellShape.Full),
            PiecePart.FaceY => (c.FaceY[i], CellShape.Full),
            PiecePart.FaceZ => (c.FaceZ[i], CellShape.Full),
            _ => (MaterialTable.Air, CellShape.Full),
        };
    }

    /// <summary>The material of the structure at a piece; 0 if there is none.</summary>
    public ushort MaterialAt(Piece piece) => Read(piece).Mat;

    /// <summary>
    /// Hit points of a whole piece of a material: <see cref="MaterialDef.HitPoints"/> for a full
    /// block, half for a half block, a quarter for a thin wall or floor, both rounded up.
    /// 0 means it cannot be damaged.
    /// </summary>
    public static int HitPointsOf(MaterialDef def, Piece piece, CellShape shape)
    {
        if (!def.Destructible || def.HitPoints <= 0 || def.Kind != MaterialKind.Solid) return 0;
        if (piece.IsFace) return (int)(((long)def.HitPoints + 3) / 4);
        return shape == CellShape.Slab ? (int)(((long)def.HitPoints + 1) / 2) : def.HitPoints;
    }

    /// <summary>
    /// Units of debris a piece of a material leaves: <see cref="Debris.PerBlock"/> for a full
    /// block, half for a half block, a quarter for a thin wall or floor, both rounded down.
    /// </summary>
    public static int DebrisOf(MaterialDef def, Piece piece, CellShape shape)
    {
        if (def.Debris is not { PerBlock: > 0 } debris) return 0;
        return piece.IsFace ? debris.PerBlock / 4 : shape == CellShape.Slab ? debris.PerBlock / 2 : debris.PerBlock;
    }

    /// <summary>Damage the piece has taken so far; 0 if it is whole or not there.</summary>
    public int DamageAt(Piece piece)
    {
        if (_damage.Count == 0) return 0;
        var (mat, shape) = Read(piece);
        return mat == MaterialTable.Air ? 0 : Taken(piece, mat, shape);
    }

    /// <summary>Hit points the piece has left; 0 if nothing is there or it cannot be damaged.</summary>
    public int HitPointsLeft(Piece piece)
    {
        var (mat, shape) = Read(piece);
        if (mat == MaterialTable.Air) return 0;
        int hp = HitPointsOf(_world.Materials[mat], piece, shape);
        return hp == 0 ? 0 : hp - Taken(piece, mat, shape);
    }

    /// <summary>Number of pieces carrying partial damage.</summary>
    public int DamagedCount => _damage.Count;

    /// <summary>
    /// A record only counts for the material and shape it was made against: if the piece was
    /// swapped behind our back (a script setting cells directly), the new one starts whole.
    /// </summary>
    private int Taken(Piece piece, ushort mat, CellShape shape)
    {
        if (!_damage.TryGetValue(piece, out var record)) return 0;
        if (record.Mat == mat && record.Shape == shape) return record.Damage;
        _damage.Remove(piece);
        return 0;
    }

    // ---- protection ----

    /// <summary>Cells marked as protected.</summary>
    public int ProtectedCount => _protectedCount;

    public bool IsProtectedCell(Int3 cell)
    {
        if (_protectedCount == 0 || !_protected.TryGetValue(World.ChunkOf(cell), out var chunk)) return false;
        int i = World.LocalIndex(cell);
        return (chunk.Bits[i >> 6] & (1UL << (i & 63))) != 0;
    }

    /// <summary>
    /// True if the piece cannot be damaged, broken by collapse, built on or removed: the block
    /// of a protected cell, or a thin wall or floor with a protected cell on either side.
    /// </summary>
    public bool IsProtected(Piece piece)
    {
        if (_protectedCount == 0) return false;
        if (IsProtectedCell(piece.Cell)) return true;
        return piece.IsFace && IsProtectedCell(piece.Cell - Unit[(int)piece.Axis]);
    }

    /// <summary>
    /// Marks a cell as protected, or lifts the mark. Protected pieces take no damage, never
    /// collapse, hold up what rests on them like firm ground, and are refused by
    /// <see cref="Place"/> and <see cref="Remove"/> unless told otherwise. The mark belongs to
    /// the cell, not to what is in it, and is saved with the world.
    /// </summary>
    public void Protect(Int3 cell, bool on = true)
    {
        var cc = World.ChunkOf(cell);
        int i = World.LocalIndex(cell);
        ulong bit = 1UL << (i & 63);
        if (!_protected.TryGetValue(cc, out var chunk))
        {
            if (!on) return;
            _protected[cc] = chunk = new ProtectedChunk();
        }
        bool was = (chunk.Bits[i >> 6] & bit) != 0;
        if (was == on) return;
        if (on)
        {
            chunk.Bits[i >> 6] |= bit;
            chunk.Count++;
            _protectedCount++;
        }
        else
        {
            chunk.Bits[i >> 6] &= ~bit;
            _protectedCount--;
            if (--chunk.Count == 0) _protected.Remove(cc);
        }
        Recheck(cell); // what it held up, or what it now holds up
    }

    /// <summary>Protects, or frees, every cell of an inclusive box.</summary>
    public void ProtectBox(Int3 min, Int3 max, bool on = true)
    {
        for (int y = min.Y; y <= max.Y; y++)
        for (int z = min.Z; z <= max.Z; z++)
        for (int x = min.X; x <= max.X; x++)
            Protect(new Int3(x, y, z), on);
    }

    // ---- damage ----

    /// <summary>Damages the block or half block of a cell. See <see cref="Damage(Piece, int, DamageKind)"/>.</summary>
    public DamageResult DamageCell(Int3 cell, int amount, DamageKind kind) => Damage(Piece.Block(cell), amount, kind);

    /// <summary>Damages the thin wall or floor on a cell's low face. See <see cref="Damage(Piece, int, DamageKind)"/>.</summary>
    public DamageResult DamageFace(Int3 cell, Axis axis, int amount, DamageKind kind) => Damage(Piece.Face(cell, axis), amount, kind);

    /// <summary>
    /// Deals damage to a piece. What counts is <c>amount × vulnerability / 100</c>, rounded
    /// down (<see cref="Vulnerability"/>); it adds up on the piece until its hit points
    /// (<see cref="HitPointsOf"/>) are reached, at which the piece is removed and its debris
    /// put in its place (<see cref="DebrisOf"/>). Raises <see cref="Damaged"/> or
    /// <see cref="Broken"/>. Nothing happens to pieces of a material without hit points or
    /// in a protected cell; the result says which.
    /// </summary>
    public DamageResult Damage(Piece piece, int amount, DamageKind kind)
    {
        var (mat, shape) = Read(piece);
        if (mat == MaterialTable.Air) return new(DamageOutcome.Nothing, 0, 0);
        var def = _world.Materials[mat];
        int hp = HitPointsOf(def, piece, shape);
        if (hp == 0) return new(DamageOutcome.Indestructible, 0, 0);
        int taken = Taken(piece, mat, shape);
        if (IsProtected(piece)) return new(DamageOutcome.Protected, 0, hp - taken);
        long applied = amount <= 0 ? 0 : (long)amount * (def.Vulnerability ?? Vulnerability.Default).Of(kind) / 100;
        if (applied <= 0) return new(DamageOutcome.Resisted, 0, hp - taken);
        if (applied > int.MaxValue) applied = int.MaxValue;

        if (taken + applied >= hp)
        {
            BreakPiece(piece, mat, shape, BreakCause.Damage, kind);
            return new(DamageOutcome.Broken, (int)applied, 0);
        }
        int now = taken + (int)applied;
        _damage[piece] = (mat, shape, now);
        using (_world.Telling()) Damaged?.Invoke(new DamagedEvent(piece, mat, shape, kind, (int)applied, hp - now, hp));
        return new(DamageOutcome.Damaged, (int)applied, hp - now);
    }

    /// <summary>Would <see cref="Damage(Piece, int, DamageKind)"/> break the piece? Changes nothing.</summary>
    public bool WouldBreak(Piece piece, int amount, DamageKind kind) =>
        !IsProtected(piece) && WouldBreak(_world, piece, amount, kind, DamageAt(piece));

    /// <summary>The same in a world whose structure nothing has touched yet.</summary>
    internal static bool WouldBreakFresh(World world, Piece piece, int amount, DamageKind kind) => WouldBreak(world, piece, amount, kind, 0);

    private static bool WouldBreak(World world, Piece piece, int amount, DamageKind kind, int taken)
    {
        ushort mat = piece.IsFace ? world.GetFace(piece.Cell, piece.Axis) : world.GetSolid(piece.Cell);
        if (mat == MaterialTable.Air || amount <= 0) return false;
        var def = world.Materials[mat];
        int hp = HitPointsOf(def, piece, piece.IsFace ? CellShape.Full : world.GetShape(piece.Cell));
        return hp > 0 && taken + (long)amount * (def.Vulnerability ?? Vulnerability.Default).Of(kind) / 100 >= hp;
    }

    /// <summary>Takes damage off a piece again. Returns how much was mended.</summary>
    public int Repair(Piece piece, int amount)
    {
        if (amount <= 0) return 0;
        var (mat, shape) = Read(piece);
        if (mat == MaterialTable.Air) return 0;
        int taken = Taken(piece, mat, shape);
        int mended = Math.Min(taken, amount);
        if (mended == 0) return 0;
        if (mended == taken) _damage.Remove(piece);
        else _damage[piece] = (mat, shape, taken - mended);
        return mended;
    }

    /// <summary>
    /// Breaks a piece outright, as if its hit points had run out: it is removed, leaves its
    /// debris and raises <see cref="Broken"/>. For scripts (a trap wall crumbling); works on
    /// materials without hit points too. Protected pieces are only broken if
    /// <paramref name="evenIfProtected"/>. Returns false if nothing was broken.
    /// </summary>
    public bool Break(Piece piece, bool evenIfProtected = false)
    {
        var (mat, shape) = Read(piece);
        if (mat == MaterialTable.Air) return false;
        if (!evenIfProtected && IsProtected(piece)) return false;
        BreakPiece(piece, mat, shape, BreakCause.Forced, DamageKind.Blunt);
        return true;
    }

    private void BreakPiece(Piece piece, ushort mat, CellShape shape, BreakCause cause, DamageKind kind)
    {
        var def = _world.Materials[mat];
        int yield = 0, placed = 0, resets = _resets;
        ushort debris = MaterialTable.Air;
        var unseated = new List<EntityUnseatedEvent>();
        _world.ChangeAndTell(() => // so that nobody saves the hole without its debris and what it leaves unsupported
        {
            _damage.Remove(piece);
            _unstable.Remove(piece);
            Clear(piece);
            if (CameDown is { } fell && DebrisCell(piece) is { } at) fell(at, piece.IsFace ? 63 : shape == CellShape.Slab ? 128 : 255);

            yield = DebrisOf(def, piece, shape);
            if (yield > 0 && _world.Materials.TryId(def.Debris!.Into, out debris) && _world.Materials[debris].Kind != MaterialKind.Solid)
                placed = PlaceDebris(piece, debris, yield);
            else
            {
                yield = 0; // a rule naming no usable material yields nothing
                debris = MaterialTable.Air;
            }
            DebrisPlaced += placed;
            DebrisLost += yield - placed;
            BrokenCount++;
            Touched(piece);
            SettleEntitiesAfter(piece, unseated);
        },
        () => Announce(unseated, resets),
        () => Broken?.Invoke(new BrokenEvent(piece, mat, shape, cause, kind, debris, placed, yield - placed)));
    }

    private void Clear(Piece piece)
    {
        if (piece.IsFace) _world.SetFace(piece.Cell, piece.Axis, MaterialTable.Air);
        else _world.SetSolid(piece.Cell, MaterialTable.Air);
    }

    /// <summary>
    /// Puts debris where the piece was: in its cell, and what does not fit there in the cells
    /// above, <see cref="DebrisStack"/> in all, as long as nothing closes the way. A thin wall
    /// or floor drops it in the cell that owned it, or the one across if that is a full block.
    /// Cells holding another fill material are passed over. Returns what was placed.
    /// </summary>
    private int PlaceDebris(Piece piece, ushort mat, int amount)
    {
        if (DebrisCell(piece) is not { } start) return 0;
        if (_world.Materials[mat].Kind == MaterialKind.Gas) return _world.AddGas(start, mat, amount);

        int left = amount;
        for (int up = 0; up < DebrisStack && left > 0; up++)
        {
            var t = new Int3(start.X, start.Y + up, start.Z);
            if (_world.IsFullSolid(t)) break;
            if (up > 0 && _world.HasFloorIn(t)) break;
            var (fillMat, fillAmt) = _world.GetFill(t);
            if (fillAmt > 0 && fillMat != mat) continue;
            int fits = Math.Min(left, 255 - fillAmt);
            if (fits == 0) continue;
            _world.SetFill(t, mat, (byte)(fillAmt + fits));
            left -= fits;
        }
        return amount - left;
    }

    /// <summary>The cell the debris of a piece comes out in, or null if both sides of a face are full blocks.</summary>
    private Int3? DebrisCell(Piece piece)
    {
        if (!piece.IsFace || !_world.IsFullSolid(piece.Cell)) return piece.Cell;
        var across = piece.Cell - Unit[(int)piece.Axis];
        return _world.IsFullSolid(across) ? null : across;
    }

    /// <summary>Told of every piece that breaks, in the middle of that change: the cell its debris comes out in, and its size in units of 255 a block.</summary>
    internal Action<Int3, int>? CameDown;

    // ---- explosions ----

    /// <summary>Told the centre of an explosion once it has spread and before it does any damage; <see cref="BlastAt"/> then says what reached a cell.</summary>
    internal Action<Int3>? BlastSpread;
    private (Int3 Centre, int Reach16, int Power) _blast;

    /// <summary>The strength of the present explosion in an open cell, 0 where it did not get to. Only during <see cref="BlastSpread"/>.</summary>
    internal int BlastAt(Int3 cell) =>
        _blastCells.Contains(cell) ? Strength(CellDistance16(cell, _blast.Centre), _blast.Reach16, _blast.Power) : 0;

    /// <summary>The open cells the present explosion got to. Only during <see cref="BlastSpread"/>.</summary>
    internal HashSet<Int3> BlastCells => _blastCells;

    private readonly List<(Piece Piece, int Strength)> _blastHits = new();
    private readonly HashSet<Piece> _blastSeen = new();
    private readonly HashSet<Int3> _blastCells = new();
    private readonly Queue<Int3> _blastQueue = new();
    private bool _exploding;
    /// <summary>
    /// Goes up whenever the state is replaced by a load, so that work under way when a handler
    /// loaded a file stops instead of going on in the loaded world. Not saved.
    /// </summary>
    private int _resets;

    /// <summary>
    /// An explosion: <see cref="DamageKind.Blast"/> damage to every piece the blast reaches,
    /// strongest at the centre and falling off in a straight line to nothing at
    /// <paramref name="radius"/> cells: a piece whose middle is <c>d</c> cells from the middle
    /// of the centre cell is dealt <c>power × (radius − d) / radius</c>, with <c>d</c> counted
    /// in sixteenths of a cell and everything rounded down.
    ///
    /// The blast spreads from cell to cell through open space inside that sphere, always
    /// outwards: no step may bring it nearer the centre along any axis. Full blocks, thin
    /// walls, thin floors and the underside of half blocks stop it: they take the damage and
    /// shield what lies behind them, even if they break. So a wall shields a room unless it
    /// has an opening, behind which the blast fans out again; a lone pillar shields only the
    /// cells straight behind it. The walls and full blocks of a mover on its way (<see cref="MoverSim"/>)
    /// shield too and take no damage. A half block is hit but lets the blast pass over it. Snow,
    /// sand and water neither stop it nor are moved by it. Pieces are damaged in a fixed
    /// order after the spreading is done.
    ///
    /// If <paramref name="reached"/> is given it receives every open cell the blast reached and
    /// its strength there by the same formula, so that a game can hurt who stands in it.
    /// Returns how many pieces broke.
    /// </summary>
    public int Explode(Int3 centre, int radius, int power, List<(Int3 Cell, int Strength)>? reached = null)
    {
        if (radius < 1 || radius > MaxBlastRadius) throw new ArgumentOutOfRangeException(nameof(radius));
        reached?.Clear();
        if (power <= 0) return 0;
        // An explosion asked for by another one's events waits its turn: a barrel that breaks
        // in a blast goes off on the next step, not in the middle of the first one's damage.
        if (_exploding)
        {
            QueueExplosion(centre, radius, power);
            return 0;
        }
        if (BlastReached != null) reached ??= _blastReached;
        _exploding = true;
        int damaged = 0, broken = 0, resets = _resets;
        List<Exception>? errors = null; // a handler that fails does not stop the blast
        try
        {
            _blastHits.Clear();
            _blastSeen.Clear();
            _blastCells.Clear();
            _blastQueue.Clear();
            int reach16 = radius * 16;

            if (_world.IsFullSolid(centre)) Hit(Piece.Block(centre), centre, reach16, power);
            else
            {
                _blastCells.Add(centre);
                _blastQueue.Enqueue(centre);
            }
            while (_blastQueue.Count > 0)
            {
                var c = _blastQueue.Dequeue();
                reached?.Add((c, Strength(CellDistance16(c, centre), reach16, power)));
                if (_world.GetSolid(c) != MaterialTable.Air) Hit(Piece.Block(c), centre, reach16, power); // a half block the blast passes over
                for (int a = 0; a < 3; a++)
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    // Outwards only: a step back towards the centre would let the blast curl round a pillar.
                    int off = a == 0 ? c.X - centre.X : a == 1 ? c.Y - centre.Y : c.Z - centre.Z;
                    if (sign > 0 ? off < 0 : off > 0) continue;
                    var n = sign > 0 ? c + Unit[a] : c - Unit[a];
                    if (CellDistance16(n, centre) >= reach16) continue;
                    var low = sign > 0 ? n : c; // the cell that owns the face between the two
                    if (_world.GetFace(low, (Axis)a) != MaterialTable.Air)
                    {
                        Hit(Piece.Face(low, (Axis)a), centre, reach16, power);
                        if (_world.Materials.Closes(_world.GetFace(low, (Axis)a))) continue; // through a grating it goes on
                    }
                    if (_world.IsFullSolid(n))
                    {
                        Hit(Piece.Block(n), centre, reach16, power);
                        continue;
                    }
                    // A half block is a floor: nothing passes between its cell and the one below.
                    if (a == 1 && _world.GetSolid(low) != MaterialTable.Air)
                    {
                        Hit(Piece.Block(low), centre, reach16, power);
                        continue;
                    }
                    // A mover on its way takes no damage, but what is inside or behind it is shielded.
                    if (_world.Claims is { } claims && (claims.Opaque(n) || (a == 1 ? claims.Floor(low) : claims.Face(new FaceRef(low, (Axis)a))))) continue;
                    if (_blastCells.Add(n)) _blastQueue.Enqueue(n);
                }
            }

            _blast = (centre, reach16, power);
            BlastSpread?.Invoke(centre); // where everybody stands now, before anything is changed
            // Then the pipes, quietly: a file saved by a handler of what follows then has them broken already.
            if (BlastReached != null)
            {
                try { BlastReached(reached!); }
                catch (Exception e) { World.Note(e, ref errors); } // somebody who heard of water or steam running out
                if (ReferenceEquals(reached, _blastReached)) reached!.Clear();
            }

            _blastHits.Sort(static (x, y) => x.Piece.CompareTo(y.Piece));
            // Handlers may edit the world while the damage is dealt; the list is what the blast reached.
            var hits = _blastHits.ToArray();
            foreach (var (piece, strength) in hits)
            {
                if (resets != _resets) break; // a handler loaded another state: the blast is not part of it
                try
                {
                    var result = Damage(piece, strength, DamageKind.Blast);
                    if (result.Outcome == DamageOutcome.Damaged) damaged++;
                    else if (result.Outcome == DamageOutcome.Broken) broken++;
                }
                catch (Exception e)
                {
                    World.Note(e, ref errors);
                    if (Read(piece).Mat == MaterialTable.Air) broken++;
                    else damaged++;
                }
            }
        }
        finally
        {
            _exploding = false;
        }
        if (resets == _resets)
            try { using (_world.Telling()) Exploded?.Invoke(new ExplodedEvent(centre, radius, power, damaged, broken)); }
            catch (Exception e) { World.Note(e, ref errors); }
        World.Throw(errors);
        return broken;
    }

    private readonly List<(Int3 Centre, int Radius, int Power)> _blastsWaiting = new();
    private int _maxExplosions = 4;

    /// <summary>
    /// How many waiting explosions go off in one step; the rest wait for the next, in the
    /// order they were asked for. At least 1. Saved.
    /// </summary>
    public int MaxExplosionsPerStep
    {
        get => _maxExplosions;
        set => _maxExplosions = value >= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    /// <summary>Explosions waiting to go off, the next one first.</summary>
    public IReadOnlyList<(Int3 Centre, int Radius, int Power)> QueuedExplosions => _blastsWaiting;

    /// <summary>
    /// Asks for an explosion on the next step instead of now. <see cref="Explode"/> does this
    /// by itself when it is called while another explosion is dealing its damage (from a
    /// handler of <see cref="Broken"/> or <see cref="Damaged"/>, say), so a chain of barrels
    /// needs no bookkeeping in the game: each link goes off one step after the one that set
    /// it off, in the order asked, at most <see cref="MaxExplosionsPerStep"/> a step. Those
    /// waiting are saved. A queued explosion reports through <see cref="Exploded"/>.
    /// </summary>
    public void QueueExplosion(Int3 centre, int radius, int power)
    {
        if (radius < 1 || radius > MaxBlastRadius) throw new ArgumentOutOfRangeException(nameof(radius));
        if (power > 0) _blastsWaiting.Add((centre, radius, power));
    }

    /// <summary>
    /// Sets off what was waiting when the step began; what these ask for in turn waits for the next step.
    /// Each leaves the queue only as it goes off: a file saved by a handler in between holds the others
    /// (they go off in the first step after loading), and a handler that throws does not lose them.
    /// </summary>
    private void SetOffQueuedExplosions()
    {
        int resets = _resets;
        for (int n = Math.Min(_maxExplosions, _blastsWaiting.Count); n > 0 && resets == _resets; n--)
        {
            var (centre, radius, power) = _blastsWaiting[0];
            _blastsWaiting.RemoveAt(0);
            Explode(centre, radius, power);
        }
    }

    /// <summary>
    /// For the networks: the open cells a blast has reached, nearest first, with its strength in each. Called
    /// before the damage is dealt. It may change the world, but not raise events of its own. Null unless there are networks.
    /// </summary>
    internal Action<List<(Int3 Cell, int Strength)>>? BlastReached;
    private readonly List<(Int3 Cell, int Strength)> _blastReached = new();

    private void Hit(Piece piece, Int3 centre, int reach16, int power)
    {
        if (!_blastSeen.Add(piece)) return;
        // In half cells: a cell's middle is at 2c + 1, a face's middle half a cell lower along its axis.
        long x = 2L * (piece.Cell.X - centre.X), y = 2L * (piece.Cell.Y - centre.Y), z = 2L * (piece.Cell.Z - centre.Z);
        if (piece.Part == PiecePart.FaceX) x--;
        else if (piece.Part == PiecePart.FaceY) y--;
        else if (piece.Part == PiecePart.FaceZ) z--;
        int strength = Strength(Sqrt((x * x + y * y + z * z) * 64), reach16, power);
        if (strength > 0) _blastHits.Add((piece, strength));
    }

    private static int CellDistance16(Int3 c, Int3 centre)
    {
        long x = c.X - centre.X, y = c.Y - centre.Y, z = c.Z - centre.Z;
        return Sqrt((x * x + y * y + z * z) * 256);
    }

    private static int Strength(int distance16, int reach16, int power) =>
        distance16 >= reach16 ? 0 : (int)((long)power * (reach16 - distance16) / reach16);

    /// <summary>Whole-number square root, rounded down.</summary>
    private static int Sqrt(long v)
    {
        long r = (long)Math.Sqrt(v);
        while (r * r > v) r--;
        while ((r + 1) * (r + 1) <= v) r++;
        return (int)r;
    }

    // ---- reload ----

    /// <summary>The world was replaced by a load: nothing of the old one holds. A saved block then puts its state in place.</summary>
    private void Reset()
    {
        _resets++;
        _damage.Clear();
        _protected.Clear();
        _protectedCount = 0;
        _pending.Clear();
        _unstable.Clear();
        _blueprints.Clear();
        _planned.Clear();
        _blocked.Clear();
        _blastsWaiting.Clear();
        _nextBlueprint = 1;
        _step = 0;
        DebrisPlaced = DebrisLost = FillDestroyed = BrokenCount = EntitiesUnseated = 0;
    }
}
