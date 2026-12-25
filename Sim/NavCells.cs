using System.Runtime.CompilerServices;

namespace Sim;

/// <summary>A step out of a cell, as a search for a way sees it.</summary>
/// <param name="To">The cell entered, by its number (<see cref="NavCells.CellOf"/>).</param>
/// <param name="Cost">What it adds to the way, opening doors included.</param>
/// <param name="Thing">There is an entity on the way through, or a moving body: what it asks for has to be asked of it. Or it is a leap, with a price of its own.</param>
internal readonly record struct NavStep(int To, float Cost, bool Diagonal, bool Thing);

/// <summary>
/// What one search for a way has found out about the cells it came by: whether one can stand
/// there, which walls there are, what wading costs. A search comes by the same cell from up to
/// sixteen sides, and each time <see cref="Nav.CanStep"/> asks the world dozens of questions; here each is asked once.
///
/// It decides nothing itself: the rules are those of <see cref="Nav"/>, and wherever an entity hangs
/// on a face these are called. Nothing is remembered from one search to the next but the memory
/// itself, which the world keeps, so no answer can depend on what was asked before.
/// </summary>
internal sealed class NavCells
{
    // What is known of a cell. The first group is what the world says of the cell itself, the second follows from the cells around it.
    private const ushort Known = 1, Full = 2, Slab = 4, Floor = 8, WallX = 16, WallZ = 32, Blocked = 64, ThingX = 128, ThingZ = 256;
    /// <summary>One can stand there, as far as the structure goes; and also as deep as it is.</summary>
    private const ushort Judged = 512, Firm = 1024, Stands = 2048;
    /// <summary>Marks of the search itself, which stay when the cells are looked at afresh.</summary>
    private const ushort Flooded = 4096, Reached = 8192;
    /// <summary>A ladder is there, or steep stairs, on which one stands as on a half block.</summary>
    private const ushort Rung = 16384, Stairs = 32768;
    private const ushort InTheWay = Full | Slab | Floor | Blocked | Stairs;

    private const int LocalBits = 3 * Chunk.Bits, LocalMask = Chunk.Volume - 1;
    /// <summary>The memory for so many chunks is kept for the next search.</summary>
    private const int Keep = 256;

    /// <summary>The cells of a chunk, whether the world has that chunk or not.</summary>
    private sealed class Page
    {
        public int First; // number of its first cell
        public Int3 Place;
        public Chunk? Chunk;
        public int LookedAt; // see _look
        public readonly Page?[] Beside = new Page?[6];
        public readonly ushort[] Info = new ushort[Chunk.Volume];
        /// <summary><see cref="Nav.MoveCost"/> where one can stand.</summary>
        public float[]? Ground;
        /// <summary>Of cells that were reached: what the way there costs, and from where it comes.</summary>
        public float[]? Best;
        public int[]? From;
    }

    private const int East = 0, West = 1, South = 2, North = 3, Above = 4, Below = 5;

    private World _world = null!;
    private Agent? _mover;
    private bool _ignoreFill;
    private int _wadeBonus;
    private EntityStore? _things; // null if there is no entity or moving body in the way of anything
    private EntityStore? _climbs; // null if there is no ladder
    private int _look;
    private (long Ground, int Materials) _seen; // how much had changed in the world by then

    private Page[] _pages = new Page[16];
    private int _count;
    private readonly Dictionary<Int3, Page> _at = new();
    private readonly NavStep[] _steps = new NavStep[16 + 2 + 12] /* and up, down and leaps */;
    private List<(Int3 Cell, float Cost)>? _asked; // for one with a body of its own
    /// <summary>What the search has yet to look at.</summary>
    public readonly PriorityQueue<int, float> Queue = new();
    private int _found;
    private int[] _queue = new int[Nav.PenCheckCells];

    /// <summary>For one search, to be given back with <see cref="Close"/>. A search made in the middle of another, by a rule of the game, has its own.</summary>
    public static NavCells Open(World world, bool ignoreFill, int wadeBonus, Agent? mover)
    {
        var cells = Interlocked.Exchange(ref world.SpareNavCells, null) ?? new NavCells();
        cells._world = world;
        (cells._ignoreFill, cells._wadeBonus, cells._mover) = (ignoreFill, wadeBonus, mover);
        cells.LookAfresh();
        return cells;
    }

    public void Close()
    {
        for (int i = 0; i < _count; i++)
        {
            _pages[i].Chunk = null; // it may be gone from the world by the next search
            Array.Clear(_pages[i].Beside);
        }
        if (_count > Keep) Array.Clear(_pages, Keep, _count - Keep);
        _count = 0;
        _at.Clear();
        Queue.Clear();
        _found = 0;
        _mover = null;
        _things = _climbs = null;
        Interlocked.Exchange(ref _world.SpareNavCells, this);
    }

    /// <summary>Nothing of a world is held on to.</summary>
    internal bool IsEmpty => _mover == null && _things == null && _climbs == null && _at.Count == 0
        && Array.TrueForAll(_pages, p => p == null || p.Chunk == null && Array.TrueForAll(p.Beside, b => b == null));

    /// <summary>
    /// To be called after a rule of the game may have been asked. If it has changed anything one
    /// walks on or past, what is known of the cells is looked at again when it is needed next.
    /// </summary>
    public void Asked()
    {
        if (_seen != (_world.WayVersion, _world.Materials.Version)) LookAfresh();
    }

    /// <summary>How often all cells were looked at afresh, by all searches this memory has served.</summary>
    internal int Looks => _look;

    private void LookAfresh()
    {
        _look++;
        _things = _world.Blockers != null ? _world.Entities : null;
        _climbs = _world.Climbs;
        _seen = (_world.WayVersion, _world.Materials.Version);
    }

    // ---- cells and their numbers ----

    public int NumberOf(Int3 c) => PageAt(World.ChunkOf(c)).First + World.LocalIndex(c);

    public Int3 CellOf(int cell) => World.CellAt(_pages[cell >> LocalBits].Place, cell & LocalMask);

    private Page PageAt(Int3 place)
    {
        if (_at.TryGetValue(place, out var page)) return page;
        if (_count == _pages.Length) Array.Resize(ref _pages, _count * 2);
        page = _pages[_count] ??= new Page();
        page.First = _count++ << LocalBits;
        page.Place = place;
        page.Chunk = _world.Chunks.GetValueOrDefault(place);
        page.LookedAt = _look;
        Array.Clear(page.Info);
        _at[place] = page;
        return page;
    }

    private Page Beside(Page page, int side) => page.Beside[side] ??= PageAt(page.Place + side switch
    {
        East => new Int3(1, 0, 0),
        West => new Int3(-1, 0, 0),
        South => new Int3(0, 0, 1),
        North => new Int3(0, 0, -1),
        Above => Int3.Up,
        _ => Int3.Down,
    });

    /// <summary>The cell a few cells away (less than a chunk).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int At(int cell, int dx, int dy, int dz)
    {
        int lx = (cell & Chunk.Mask) + dx, lz = (cell >> Chunk.Bits & Chunk.Mask) + dz, ly = (cell >> 2 * Chunk.Bits & Chunk.Mask) + dy;
        return ((lx | ly | lz) & ~Chunk.Mask) == 0 ? cell & ~LocalMask | Chunk.Index(lx, ly, lz) : Across(cell, lx, ly, lz);
    }

    private int Across(int cell, int lx, int ly, int lz)
    {
        var page = _pages[cell >> LocalBits];
        if (lx > Chunk.Mask) page = Beside(page, East); else if (lx < 0) page = Beside(page, West);
        if (lz > Chunk.Mask) page = Beside(page, South); else if (lz < 0) page = Beside(page, North);
        if (ly > Chunk.Mask) page = Beside(page, Above); else if (ly < 0) page = Beside(page, Below);
        return page.First | Chunk.Index(lx & Chunk.Mask, ly & Chunk.Mask, lz & Chunk.Mask);
    }

    // ---- what is known of them ----

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Page PageOf(int cell)
    {
        var page = _pages[cell >> LocalBits];
        if (page.LookedAt != _look) Refresh(page);
        return page;
    }

    private void Refresh(Page page)
    {
        page.LookedAt = _look;
        page.Chunk = _world.Chunks.GetValueOrDefault(page.Place);
        foreach (ref ushort info in page.Info.AsSpan()) info &= Flooded | Reached;
    }

    /// <summary>What the world says of the cell itself.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Info(int cell)
    {
        var page = PageOf(cell);
        int info = page.Info[cell & LocalMask];
        return (info & Known) != 0 ? info : Look(page, cell & LocalMask);
    }

    /// <summary>The same and whether one can stand there.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Judge(int cell)
    {
        var page = PageOf(cell);
        int info = page.Info[cell & LocalMask];
        return (info & Judged) != 0 ? info : Judge(page, cell);
    }

    private int Look(Page page, int i)
    {
        int info = page.Info[i] | Known;
        if (page.Chunk is { } chunk)
        {
            if (chunk.Solid[i] != MaterialTable.Air) info |= chunk.Shape[i] == (byte)CellShape.Full ? Full : Slab;
            if (chunk.FaceX[i] != MaterialTable.Air) info |= WallX;
            if (chunk.FaceY[i] != MaterialTable.Air) info |= Floor;
            if (chunk.FaceZ[i] != MaterialTable.Air) info |= WallZ;
        }
        if (_things != null)
        {
            var c = World.CellAt(page.Place, i);
            if (_things.BlocksCellMovement(c)) info |= Blocked;
            if (_things.AnythingOn(new FaceRef(c, Axis.X))) info |= ThingX;
            if (_things.AnythingOn(new FaceRef(c, Axis.Z))) info |= ThingZ;
            if (_climbs != null)
            {
                if (_climbs.LadderIn(c) != null) info |= Rung;
                if (_climbs.SteepStairsIn(c) != null) info |= Stairs;
            }
        }
        page.Info[i] = (ushort)info;
        return info;
    }

    /// <summary>As <see cref="Nav.IsStandable"/>, with and without what lies there.</summary>
    private int Judge(Page page, int cell)
    {
        int i = cell & LocalMask;
        int info = Info(cell) | Judged;
        if ((info & (Full | Blocked)) == 0 && (Info(At(cell, 0, 1, 0)) & InTheWay) == 0
            && ((info & (Slab | Stairs)) != 0 ? (Info(At(cell, 0, 2, 0)) & InTheWay) == 0 : (info & Floor) != 0 || Carried(cell) || ByLadder(cell)))
        {
            info |= Firm;
            var materials = _world.Materials;
            var (mat, amt) = Fill(cell);
            if (_ignoreFill || amt == 0 || amt <= materials[mat].WadeLimit
                || _wadeBonus > 0 && amt <= Math.Min(254, materials[mat].WadeLimit + (long)_wadeBonus) && Fill(At(cell, 0, 1, 0)).Amt == 0)
            {
                info |= Stands;
                (page.Ground ??= new float[Chunk.Volume])[i] = materials.AnySlippery ? Nav.MoveCost(_world, CellOf(cell)) : 1f + amt / 100f;
            }
        }
        page.Info[i] = (ushort)info;
        return info;
    }

    /// <summary>Does what is in the cell below hold somebody up?</summary>
    private bool Carried(int cell)
    {
        int below = At(cell, 0, -1, 0);
        if ((Info(below) & Full) != 0) return true;
        var (mat, amt) = Fill(below);
        return amt == 255 && _world.Materials[mat].Kind == MaterialKind.Granular
            || _world.Materials.CanFreeze && _world.IceCarries(CellOf(cell))
            || _things != null && _world.EntityDefs.AnyCarries && _things.CarriesOver(CellOf(cell));
    }

    /// <summary>Is there a ladder in the cell or just below, to hold on to?</summary>
    private bool ByLadder(int cell) => _climbs != null && ((Info(cell) | Info(At(cell, 0, -1, 0))) & Rung) != 0;

    /// <summary>As <see cref="Nav.IsPerch"/>, of a cell one can be in.</summary>
    private bool Hangs(int cell)
    {
        if (_climbs == null) return false;
        int info = Info(cell);
        return (info & Stairs) != 0 || (info & (Slab | Floor)) == 0 && ByLadder(cell) && !Carried(cell);
    }

    private (ushort Mat, byte Amt) Fill(int cell) =>
        PageOf(cell).Chunk is { } chunk ? (chunk.FillMat[cell & LocalMask], chunk.FillAmt[cell & LocalMask]) : (MaterialTable.Air, (byte)0);

    /// <summary><see cref="Nav.MoveCost"/> of a cell.</summary>
    private float Ground(int cell) => (Judge(cell) & Stands) != 0 ? PageOf(cell).Ground![cell & LocalMask] : Nav.MoveCost(_world, CellOf(cell));

    // ---- steps ----

    private const int No = 0, Yes = 1, Ask = 2;

    /// <summary>
    /// <see cref="Nav.CanStep"/> for a step along X or Z, also one up or down: <see cref="Ask"/> if there is
    /// something on the faces in between and all that is looked at before that is well.
    /// </summary>
    private int Leg(int a, int b, int dx, int dy, int dz)
    {
        int from = Judge(a), to = Judge(b);
        if ((from & Firm) == 0 || (to & Stands) == 0) return No;
        if (_climbs != null && (((from | to) & Stairs) != 0 || (to & Rung) != 0 || Hangs(b))) return Ask;
        if (Math.Abs(2 * dy + ((to & Slab) != 0 ? 1 : 0) - ((from & Slab) != 0 ? 1 : 0)) > 1) return No;

        // The faces belong to the cells of the higher coordinate, from the feet of the lower cell to the head in the upper one.
        bool forward = dx + dz > 0;
        int faces = Info(At(forward ? b : a, 0, 1, 0)) | (forward ? to : from);
        if (dy != 0) faces |= Info(At(forward ? b : a, 0, forward == dy > 0 ? -1 : 2, 0));
        if ((faces & (dx != 0 ? WallX : WallZ)) != 0) return No;
        if ((faces & (dx != 0 ? ThingX : ThingZ)) != 0) return Ask;
        return dy == 0 || (Info(At(dy > 0 ? a : b, 0, 2, 0)) & InTheWay) == 0 ? Yes : No;
    }

    private int Diagonal(int a, int b, int dx, int dz)
    {
        int viaX = At(a, dx, 0, 0), viaZ = At(a, 0, 0, dz), can;
        if (Hangs(a)) return No;
        if ((can = Leg(a, viaX, dx, 0, 0)) != Yes || (can = Leg(viaX, b, 0, 0, dz)) != Yes) return can;
        return (can = Leg(a, viaZ, 0, 0, dz)) != Yes ? can : Leg(viaZ, b, dx, 0, 0);
    }

    private bool CanStep(int a, int b, int dx, int dy, int dz)
    {
        if (_mover?.Spirit != null || dx == 0 && dz == 0) return AskWhetherOneCan(a, b);
        if (_mover?.Crawl != null && (Judge(a) & Judge(b) & Firm) == 0) return AskWhetherOneCan(a, b);
        int can = dx != 0 && dz != 0 ? Diagonal(a, b, dx, dz) : Leg(a, b, dx, dy, dz);
        return can == Ask ? AskWhetherOneCan(a, b) : can == Yes;
    }

    private bool AskWhetherOneCan(int a, int b)
    {
        bool can = Nav.CanStep(_world, CellOf(a), CellOf(b), _ignoreFill, _wadeBonus, _mover);
        Asked();
        return can;
    }

    /// <summary>All steps out of a cell, in the order of <see cref="Nav.Neighbours"/>. Good until the next call.</summary>
    public ReadOnlySpan<NavStep> StepsFrom(int a)
    {
        if (_mover?.Spirit != null) return AskForSteps(a);
        bool crawls = _mover?.Crawl != null;
        if ((Judge(a) & Firm) == 0 && !crawls) return default;
        int n = 0;
        for (int side = 0; side < 4; side++)
        {
            int dx = side == 0 ? 1 : side == 1 ? -1 : 0, dz = side == 2 ? 1 : side == 3 ? -1 : 0;
            for (int dy = -1; dy <= 1; dy++)
            {
                int b = At(a, dx, dy, dz);
                int can = Leg(a, b, dx, dy, dz);
                if (crawls && can == No && PerhapsLow(a, b)) can = Ask;
                if (can == Yes) _steps[n++] = new(b, PageOf(b).Ground![b & LocalMask], false, false);
                else if (can == Ask && AskWhetherOneCan(a, b))
                {
                    float cost = _climbs == null && !crawls ? Ground(b) : Nav.StepCost(_world, CellOf(a), CellOf(b), _mover);
                    if (Nav.Portal(_world, CellOf(a), CellOf(b), _mover, out float extra, out _)) cost += extra;
                    Asked();
                    _steps[n++] = new(b, cost, false, true);
                }
            }
        }
        for (int corner = 0; corner < 4; corner++)
        {
            int dx = corner < 2 ? 1 : -1, dz = (corner & 1) == 0 ? 1 : -1;
            int b = At(a, dx, 0, dz);
            if (CanStep(a, b, dx, 0, dz)) _steps[n++] = new(b, Nav.Sqrt2 * Ground(b), true, false);
        }
        if (_climbs != null)
            for (int dy = -1; dy <= 1; dy += 2)
            {
                int b = At(a, 0, dy, 0);
                if ((Info(dy > 0 ? a : b) & Rung) == 0 || (Judge(b) & Stands) == 0 || !AskWhetherOneCan(a, b)) continue;
                Nav.Portal(_world, CellOf(a), CellOf(b), _mover, out float extra, out _);
                Asked();
                _steps[n++] = new(b, Nav.StepCost(_world, CellOf(a), CellOf(b), _mover) + extra, false, true);
            }
        if (_mover?.Leap is { } leap)
            foreach (var d in Nav.Leaps)
            {
                int b = At(a, d.X, d.Y, d.Z);
                if ((Judge(b) & Stands) != 0 && Nav.CanLeap(_world, CellOf(a), CellOf(b), _ignoreFill, _wadeBonus, _mover)) _steps[n++] = new(b, leap.Cost, false, true);
            }
        return _steps.AsSpan(0, n);
    }

    /// <summary>May a step begin or end in a place one cell high? To be asked of one who crawls, where it is none that can be walked.</summary>
    private bool PerhapsLow(int a, int b) => (Judge(a) & Judge(b) & Firm) == 0 && ((Judge(b) & Firm) != 0 || (Info(b) & (Full | Slab | Blocked)) == 0);

    /// <summary>
    /// For one with a body of its own (<see cref="AgentBody"/>), which goes through what others do not and keeps out of
    /// places they enter: what is noted here are the rules for people, so <see cref="Nav"/> is asked for all of it, prices included.
    /// </summary>
    private ReadOnlySpan<NavStep> AskForSteps(int a)
    {
        var from = CellOf(a);
        Nav.Neighbours(_world, from, _asked ??= new(_steps.Length), _ignoreFill, _wadeBonus, _mover);
        Asked();
        int n = 0;
        foreach (var (to, cost) in _asked) _steps[n++] = new(NumberOf(to), cost, to.X != from.X && to.Z != from.Z, true);
        return _steps.AsSpan(0, n);
    }

    /// <summary><see cref="Nav.StepPoints"/> for one of the <see cref="StepsFrom"/> a cell.</summary>
    public int PointsOf(int from, in NavStep step)
    {
        if (!step.Thing) return Nav.StepPoints(step.Diagonal, Ground(step.To));
        int points = Nav.StepPoints(_world, CellOf(from), CellOf(step.To), _mover);
        Asked();
        return points;
    }

    // ---- searches ----

    /// <summary>Marks a cell as come by. False if it was already.</summary>
    public bool Flood(int cell)
    {
        ref ushort info = ref _pages[cell >> LocalBits].Info[cell & LocalMask];
        if ((info & Flooded) != 0) return false;
        info |= Flooded;
        return true;
    }

    /// <summary>
    /// Walks backwards from a cell, to all from which one can walk there. True if that comes to an
    /// end before there are more than <paramref name="most"/> of them, <paramref name="start"/> not among them.
    /// </summary>
    /// <param name="met">The start was among them.</param>
    public bool ClosedOff(Int3 start, Int3 goal, int most, out bool met)
    {
        ForgetFound();
        Find(NumberOf(goal));
        return ClosedOff(start, most, out met);
    }

    /// <summary>The same from several cells, to any of which one could walk.</summary>
    public bool ClosedOff(Int3 start, HashSet<Int3> goals, int most, out bool met)
    {
        ForgetFound();
        foreach (var goal in goals) Find(NumberOf(goal));
        return ClosedOff(start, most, out met);
    }

    private void ForgetFound()
    {
        for (int i = 0; i < _found; i++) _pages[_queue[i] >> LocalBits].Info[_queue[i] & LocalMask] &= unchecked((ushort)~Flooded);
        _found = 0;
    }

    private void Find(int cell)
    {
        Flood(cell);
        if (_found == _queue.Length) Array.Resize(ref _queue, _found * 2);
        _queue[_found++] = cell;
    }

    private bool ClosedOff(Int3 start, int most, out bool met)
    {
        met = false;
        int from = NumberOf(start);
        for (int head = 0; head < _found; head++)
        {
            int c = _queue[head];
            for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
            {
                if (dx == 0 && dz == 0 && _mover?.Spirit is not { Body.Floats: true } && (_climbs == null || dy == 0)) continue;
                if (dy != 0 && dx != 0 && dz != 0) continue; // diagonal steps stay level
                int n = At(c, dx, dy, dz);
                if ((_pages[n >> LocalBits].Info[n & LocalMask] & Flooded) != 0 || !CanStep(n, c, -dx, -dy, -dz)) continue;
                if (n == from)
                {
                    met = true;
                    return false;
                }
                if (_found >= most) return false;
                Find(n);
            }
            if (_mover?.Leap == null) continue;
            foreach (var d in Nav.Leaps)
            {
                int n = At(c, -d.X, -d.Y, -d.Z);
                if ((_pages[n >> LocalBits].Info[n & LocalMask] & Flooded) != 0 || (Judge(n) & Firm) == 0
                    || !Nav.CanLeap(_world, CellOf(n), CellOf(c), _ignoreFill, _wadeBonus, _mover)) continue;
                if (n == from)
                {
                    met = true;
                    return false;
                }
                if (_found >= most) return false;
                Find(n);
            }
        }
        return true;
    }

    /// <summary>The cells <see cref="ClosedOff"/> has come by.</summary>
    public HashSet<Int3> Found()
    {
        var found = new HashSet<Int3>(_found);
        for (int i = 0; i < _found; i++) found.Add(CellOf(_queue[i]));
        return found;
    }

    /// <summary>A*. See <see cref="Nav.FindPath"/>.</summary>
    public List<Int3>? Search(Int3 start, Int3 goal, int maxExpanded)
    {
        int first = NumberOf(start), last = NumberOf(goal), expanded = 0;
        var ways = _mover == null ? null : _world.WayCost;
        bool body = _mover?.Spirit != null;
        Reach(first, 0, Nowhere);
        Queue.Enqueue(first, Nav.Heuristic(start, goal, body));
        while (Queue.TryDequeue(out int current, out float priority))
        {
            if (current == last) return WayTo(last);
            float g = CostTo(current);
            if (priority > g + Nav.Heuristic(CellOf(current), goal, body) + 0.0001f) continue; // stale queue entry
            if (++expanded > maxExpanded) return null;
            foreach (ref readonly var step in StepsFrom(current))
            {
                // (Whatever makes a cell dearer for somebody, or closes it to them, belongs here: the
                // sum only has to be no less than what the ground costs, or the way found is not the cheapest.)
                float cost = g + step.Cost;
                if (ways != null && !Ways.Enters(ways, _mover!, CellOf(current), CellOf(step.To), step.To == last, ref cost)) continue;
                if (Reach(step.To, cost, current)) Queue.Enqueue(step.To, cost + Nav.Heuristic(CellOf(step.To), goal, body));
            }
        }
        return null;
    }

    /// <summary>
    /// Can one get from a cell to any of some others? It goes straight for them and does not look for the best way, so a yes costs little more than the
    /// way is long. A no does if they are shut in, and else means that everything has been seen that there is, or as much as it may.
    /// </summary>
    public bool Leads(Int3 start, HashSet<Int3> goals, int maxExpanded, out Learned learned)
    {
        learned = default;
        if (goals.Contains(start)) return true;
        if (ClosedOff(start, goals, Nav.PenCheckCells, out bool met))
        {
            learned = new(Found(), Around: true, ForAll: false);
            return false;
        }
        var ways = _mover == null ? null : _world.WayCost;
        if (met && ways == null) return true;
        int first = NumberOf(start), expanded = 0;
        Reach(first, 0, Nowhere);
        Queue.Enqueue(first, 0);
        while (Queue.TryDequeue(out int current, out _))
        {
            if (++expanded > maxExpanded) break;
            foreach (ref readonly var step in StepsFrom(current))
            {
                var to = CellOf(step.To);
                bool goal = goals.Contains(to);
                float cost = 0;
                if (ways != null && !Ways.Enters(ways, _mover!, CellOf(current), to, goal, ref cost)) continue;
                if (goal) return true;
                if (!Reach(step.To, 0, current)) continue;
                float left = float.MaxValue;
                foreach (var g in goals) left = Math.Min(left, Nav.Heuristic(to, g));
                Queue.Enqueue(step.To, left);
            }
        }
        // (Into some cells one goes only if one is sent there.)
        learned = new(ComeTo(), Around: false, ForAll: expanded <= maxExpanded && ways == null);
        return false;
    }

    /// <summary>All cells the search has come to.</summary>
    public HashSet<Int3> ComeTo()
    {
        var cells = new HashSet<Int3>();
        for (int n = 0; n < _count; n++)
            for (int i = 0; i < Chunk.Volume; i++)
                if ((_pages[n].Info[i] & Reached) != 0) cells.Add(World.CellAt(_pages[n].Place, i));
        return cells;
    }

    /// <summary>In <see cref="From"/>: the way begins here.</summary>
    public const int Nowhere = -1;

    /// <summary>What the cheapest way to a cell costs that is known so far. Only for cells that were reached.</summary>
    public float CostTo(int cell) => _pages[cell >> LocalBits].Best![cell & LocalMask];
    /// <summary>Where that way comes from, as given to <see cref="Reach"/>.</summary>
    public int From(int cell) => _pages[cell >> LocalBits].From![cell & LocalMask];

    /// <summary>Forgets all ways, but not what is known of the cells.</summary>
    public void ForgetWays()
    {
        Queue.Clear();
        for (int n = 0; n < _count; n++)
            foreach (ref ushort info in _pages[n].Info.AsSpan()) info &= unchecked((ushort)~Reached);
    }

    /// <summary>Notes a way to a cell. False if one as cheap is known.</summary>
    public bool Reach(int cell, float cost, int from)
    {
        var page = _pages[cell >> LocalBits];
        int i = cell & LocalMask;
        page.Best ??= new float[Chunk.Volume];
        page.From ??= new int[Chunk.Volume];
        if ((page.Info[i] & Reached) != 0 && page.Best[i] <= cost) return false;
        page.Info[i] |= Reached;
        page.Best[i] = cost;
        page.From[i] = from;
        return true;
    }

    private List<Int3> WayTo(int cell)
    {
        int length = 0;
        for (int c = cell; c != Nowhere; c = From(c)) length++;
        var way = new List<Int3>(length);
        for (int c = cell; c != Nowhere; c = From(c)) way.Add(CellOf(c));
        way.Reverse();
        return way;
    }

    /// <summary>For a search that keeps its own books: the number it has noted for a cell, -1 if none.</summary>
    public int NoteOn(int cell)
    {
        var page = _pages[cell >> LocalBits];
        return (page.Info[cell & LocalMask] & Reached) != 0 ? page.From![cell & LocalMask] : -1;
    }

    public void Note(int cell, int number)
    {
        var page = _pages[cell >> LocalBits];
        (page.From ??= new int[Chunk.Volume])[cell & LocalMask] = number;
        page.Info[cell & LocalMask] |= Reached;
    }
}

public sealed partial class World
{
    /// <summary>Memory for the next search for a way; null while one is under way.</summary>
    internal NavCells? SpareNavCells;

    /// <summary>
    /// Goes up with every change of what a way leads over, past or through, be it somebody's or that of a sound: structure
    /// and fill, what entities and moving bodies block, ice, and all of it with a load. Now and then also when nothing of it
    /// has changed, but never too seldom: a search that sees it changed looks at the world again.
    /// (What the materials are like has <see cref="MaterialTable.Version"/>.)
    /// </summary>
    internal long WayVersion { get; private set; }

    /// <summary>For changes no event tells of. The others count themselves in <see cref="Tell(Event, Int3)"/>.</summary>
    internal void NoteWayChange() => WayVersion++;
}

public sealed partial class EntityStore
{
    /// <summary>Is there an entity on the face, or a moving body? Whether it is in the way is another question.</summary>
    internal bool AnythingOn(FaceRef face) =>
        _byFace.Count > 0 && _byFace.ContainsKey(face) || _world.Claims is { } claims && claims.Face(face);
}
