namespace Sim;

// Structural support: what stays up, and the collapse of what does not.
//
// The rule. Pieces that share a surface or an edge are connected. A piece RESTS ON what is
// straight under it and carries it: a block or thin floor on the full block below or on the
// thin walls around the cell below, a block also on a thin floor in its own cell, a thin wall
// on the wall below it and on the full blocks and thin floors its lower edge stands on. Going
// from a piece to one it rests on costs nothing; going to any other connected piece (sideways,
// or to one it hangs from) costs 1. FIRM are pieces of a material with Span 0, pieces of
// protected cells and everything at or below GroundY. The DISTANCE of a piece is the cheapest
// way from it to something firm, and it is SUPPORTED if that is no more than its material's
// Span. So a column carries any height, a beam reaches Span cells out from its column, a
// beam between two columns may be 2 × Span cells long, and what is cut off from firm
// ground altogether falls whatever it is made of.
//
// Only the piece's own Span counts, not that of the pieces on the way: no stresses, no weight.
//
// Cost. Nothing is stored per piece and nothing is looked at until a piece is placed, removed
// or broken through StructureSim (or Recheck is called). Then one pass works out the distance
// of every piece that may have depended on the spot, in three floods whose size depends on
// the largest Span in use and not on the world.
public sealed partial class StructureSim
{
    /// <summary>Spans above this are treated as this. The cost of a check grows with the square of the span.</summary>
    public const int MaxSpanLimit = 16;

    private bool _enabled;
    private int _collapseDelay = 5, _maxCollapses = 24;
    private long _step;
    private readonly HashSet<Piece> _pending = new();
    private readonly Dictionary<Piece, long> _unstable = new();

    /// <summary>
    /// Whether this world has structural support at all. Off by default: nothing ever
    /// collapses, <see cref="BuildResult.Unsupported"/> is never returned and a step costs
    /// nothing. Turning it on checks nothing by itself: only what is edited from then on, or
    /// handed to <see cref="Recheck"/>. Turning it off forgets pending checks and collapses.
    /// </summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            if (value) return;
            _pending.Clear();
            _unstable.Clear();
        }
    }

    /// <summary>Steps between a piece losing its support and its fall (default 5: half a second at the world's 10 steps a second). Support restored in that time saves it.</summary>
    public int CollapseDelay
    {
        get => _collapseDelay;
        set => _collapseDelay = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    /// <summary>The most pieces that fall in one step (default 24); the rest follow on the next steps, lowest first.</summary>
    public int MaxCollapsesPerStep
    {
        get => _maxCollapses;
        set => _maxCollapses = value >= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    /// <summary>
    /// Everything in cells at or below this height is firm ground, whatever it is made of.
    /// Null (the default) leaves that to materials with <see cref="MaterialDef.Span"/> 0 and to
    /// protected cells. Call <see cref="RecheckBox"/> after changing it in a world already built.
    /// </summary>
    public int? GroundY { get; set; }

    /// <summary>A piece lost its support and will fall at the given step (<see cref="StepCount"/>) unless it is shored up. For creaks and dust.</summary>
    public event Action<Piece, long>? Unstable;
    /// <summary>A piece that was about to fall is supported again.</summary>
    public event Action<Piece>? Steadied;

    /// <summary>Pieces that have lost their support and not fallen yet.</summary>
    public int UnstableCount => _unstable.Count;
    /// <summary>Edits whose surroundings are still to be checked on the next step.</summary>
    public int PendingChecks => _pending.Count;
    /// <summary>Pieces the last support pass looked at; 0 if none has run. For measuring.</summary>
    public int LastPassPieces { get; private set; }
    /// <summary>
    /// Pieces looked at by support searches since this object was made: a measure of work that
    /// does not depend on the machine. It does not move while nothing is edited. Not saved.
    /// </summary>
    public long PiecesExamined { get; private set; }
    /// <summary>True if the next step has nothing to do.</summary>
    public bool Idle => _blocked.Count == 0 && _blastsWaiting.Count == 0 && (!_enabled || (_pending.Count == 0 && _unstable.Count == 0));

    /// <summary>Whether a piece is waiting to fall.</summary>
    public bool IsUnstable(Piece piece) => _unstable.ContainsKey(piece);

    /// <summary>
    /// Has the pieces of a cell (its block and its three faces) and everything that may depend
    /// on them checked on the next step. For structure changed with the world's own setters
    /// instead of through this class. Does nothing while support is off.
    /// </summary>
    public void Recheck(Int3 cell)
    {
        if (!_enabled) return;
        _pending.Add(Piece.Block(cell));
        _pending.Add(Piece.Face(cell, Axis.X));
        _pending.Add(Piece.Face(cell, Axis.Y));
        _pending.Add(Piece.Face(cell, Axis.Z));
    }

    /// <summary>As <see cref="Recheck"/> for every cell of an inclusive box that holds structure.</summary>
    public void RecheckBox(Int3 min, Int3 max)
    {
        if (!_enabled) return;
        for (int y = min.Y; y <= max.Y; y++)
        for (int z = min.Z; z <= max.Z; z++)
        for (int x = min.X; x <= max.X; x++)
        {
            var c = new Int3(x, y, z);
            if (_world.GetSolid(c) != MaterialTable.Air) _pending.Add(Piece.Block(c));
            for (int a = 0; a < 3; a++)
                if (_world.GetFace(c, (Axis)a) != MaterialTable.Air) _pending.Add(Piece.Face(c, (Axis)a));
        }
    }

    private void Touched(Piece piece)
    {
        if (_enabled) _pending.Add(piece);
    }

    /// <summary>
    /// One step: blocked blueprints are tried again, and where support is on, what was edited
    /// since the last step is checked and what is due falls. <see cref="Simulation"/> calls it
    /// after each step of the world; a world used on its own calls it itself.
    /// </summary>
    public void Step()
    {
        _step++;
        int resets = _resets;
        if (_blastsWaiting.Count > 0) SetOffQueuedExplosions();
        if (resets != _resets) return; // a handler loaded another state, which starts with its own next step
        if (_blocked.Count > 0) RetryBlocked();
        if (resets != _resets) return;
        if (!_enabled) return;
        if (_pending.Count == 0 && !AnyDue()) return;
        SupportPass();
    }

    private bool AnyDue()
    {
        if (_unstable.Count == 0) return false;
        foreach (long due in _unstable.Values)
            if (due <= _step) return true;
        return false;
    }

    // ---- the rule ----

    private int SpanOf(ushort mat) => Math.Min((int)_world.Materials[mat].Span, MaxSpanLimit);

    private bool IsFirm(Piece p, ushort mat) =>
        _world.Materials[mat].Span == 0 || (GroundY is { } ground && p.Cell.Y <= ground) || (_protectedCount > 0 && IsProtected(p));

    /// <summary>
    /// The distance of a piece from firm ground by the support rule: 0 if it is firm or rests
    /// on firm ground all the way down. −1 if there is nothing at the piece, or nothing firm
    /// within its material's span. Works whether or not <see cref="Enabled"/> is set.
    /// </summary>
    public int SupportDistance(Piece piece)
    {
        var (mat, shape) = Read(piece);
        return mat == MaterialTable.Air ? -1 : Distance(piece, mat, shape, hypothetical: false);
    }

    /// <summary>Whether the piece has something to hold it up, by the support rule. False if nothing is there.</summary>
    public bool IsSupported(Piece piece) => SupportDistance(piece) >= 0;

    /// <summary>Whether a piece of this material would be held up if it were placed.</summary>
    public bool WouldBeSupported(Piece piece, ushort material, CellShape shape = CellShape.Full) =>
        Distance(piece, material, shape, hypothetical: true) >= 0;

    /// <summary>As the public one, with other pieces that are to be placed along with it: a plan is held up by its own parts.</summary>
    internal bool WouldBeSupported(Piece piece, ushort material, CellShape shape, Dictionary<Piece, (ushort Mat, bool Full)> along)
    {
        _query.Along = along.Count > 0 ? along : null;
        try { return WouldBeSupported(piece, material, shape); }
        finally { _query.Along = null; }
    }

    private static bool RestsOn(Piece q, Piece n, bool nFull)
    {
        Int3 c = q.Cell, m = n.Cell;
        switch (q.Part)
        {
            case PiecePart.Solid:
            case PiecePart.FaceY:
                return n.Part switch
                {
                    PiecePart.Solid => nFull && m.X == c.X && m.Z == c.Z && m.Y == c.Y - 1,
                    PiecePart.FaceY => q.Part == PiecePart.Solid && m == c,
                    PiecePart.FaceX => m.Y == c.Y - 1 && m.Z == c.Z && (m.X == c.X || m.X == c.X + 1),
                    _ => m.Y == c.Y - 1 && m.X == c.X && (m.Z == c.Z || m.Z == c.Z + 1),
                };
            case PiecePart.FaceX:
                return n.Part switch
                {
                    PiecePart.Solid => nFull && m.Y == c.Y - 1 && m.Z == c.Z && (m.X == c.X || m.X == c.X - 1),
                    PiecePart.FaceX => m.Y == c.Y - 1 && m.X == c.X && m.Z == c.Z,
                    PiecePart.FaceY => m.Y == c.Y && m.Z == c.Z && (m.X == c.X || m.X == c.X - 1),
                    _ => false,
                };
            default:
                return n.Part switch
                {
                    PiecePart.Solid => nFull && m.Y == c.Y - 1 && m.X == c.X && (m.Z == c.Z || m.Z == c.Z - 1),
                    PiecePart.FaceZ => m.Y == c.Y - 1 && m.X == c.X && m.Z == c.Z,
                    PiecePart.FaceY => m.Y == c.Y && m.X == c.X && (m.Z == c.Z || m.Z == c.Z - 1),
                    _ => false,
                };
        }
    }

    // ---- searching ----

    private readonly record struct Near(Piece Piece, ushort Mat, bool Full);

    private sealed class Scratch
    {
        public readonly Dictionary<Piece, int> Candidates = new(), Explored = new(), Distances = new();
        public readonly List<Piece>[] Buckets = new List<Piece>[MaxSpanLimit + 1];
        public readonly List<Near> Near = new(40);
        public readonly List<Piece> Firm = new(), Order = new();
        public readonly HashSet<Piece> FirmSeen = new();
        public ChunkCursor Cursor;
        public bool HasHypo;
        public Piece Hypo;
        public ushort HypoMat;
        public bool HypoFull;
        /// <summary>Pieces that are not there yet but count as if they were; null outside of a question about a plan.</summary>
        public Dictionary<Piece, (ushort Mat, bool Full)>? Along;

        public Scratch()
        {
            for (int i = 0; i < Buckets.Length; i++) Buckets[i] = new List<Piece>();
        }

        public void Begin(World world)
        {
            Cursor = new ChunkCursor(world);
            HasHypo = false;
            foreach (var bucket in Buckets) bucket.Clear();
        }
    }

    // The pass and single questions keep apart, so that an event handler may ask while a pass runs.
    private readonly Scratch _pass = new(), _query = new();

    private static (ushort Mat, bool Full) Info(Scratch s, Piece p)
    {
        if (s.HasHypo && p == s.Hypo) return (s.HypoMat, s.HypoFull);
        if (s.Along != null && s.Along.TryGetValue(p, out var planned)) return planned;
        var chunk = s.Cursor.Find(p.Cell);
        if (chunk == null) return (MaterialTable.Air, true);
        int i = World.LocalIndex(p.Cell);
        return p.Part switch
        {
            PiecePart.Solid => (chunk.Solid[i], chunk.Shape[i] == (byte)CellShape.Full),
            PiecePart.FaceX => (chunk.FaceX[i], true),
            PiecePart.FaceY => (chunk.FaceY[i], true),
            _ => (chunk.FaceZ[i], true),
        };
    }

    /// <summary>
    /// Fills <c>s.Near</c> with every piece that shares a surface or an edge with the place
    /// <paramref name="p"/>. A half block only reaches up to the middle of its cell, so it
    /// touches nothing that lies wholly above it.
    /// </summary>
    private static void Neighbours(Scratch s, Piece p, bool selfSlab)
    {
        s.Near.Clear();
        var c = p.Cell;
        if (!p.IsFace)
        {
            for (int a = 0; a < 3; a++)
            {
                var u = Unit[a];
                AddBlock(s, c + u, p, selfSlab);
                AddBlock(s, c - u, p, selfSlab);
                AddFace(s, c, a, p, selfSlab);
                AddFace(s, c + u, a, p, selfSlab);
                for (int b = 0; b < 3; b++)
                {
                    if (b == a) continue;
                    var v = Unit[b];
                    AddFace(s, c - v, a, p, selfSlab);
                    AddFace(s, c + v, a, p, selfSlab);
                    AddFace(s, c + u - v, a, p, selfSlab);
                    AddFace(s, c + u + v, a, p, selfSlab);
                }
            }
            return;
        }

        int axis = (int)p.Part - 1;
        var n = Unit[axis];
        AddBlock(s, c, p, false);
        AddBlock(s, c - n, p, false);
        for (int b = 0; b < 3; b++)
        {
            if (b == axis) continue;
            var v = Unit[b];
            AddBlock(s, c + v, p, false);
            AddBlock(s, c - v, p, false);
            AddBlock(s, c - n + v, p, false);
            AddBlock(s, c - n - v, p, false);
            // In the same plane.
            AddFace(s, c + v, axis, p, false);
            AddFace(s, c - v, axis, p, false);
            // At right angles, along the two edges that run across b.
            AddFace(s, c, b, p, false);
            AddFace(s, c - n, b, p, false);
            AddFace(s, c + v, b, p, false);
            AddFace(s, c - n + v, b, p, false);
        }
    }

    private static void AddBlock(Scratch s, Int3 cell, Piece self, bool selfSlab)
    {
        var (mat, full) = Info(s, Piece.Block(cell));
        if (mat == MaterialTable.Air) return;
        if (!full && self.Cell.Y > cell.Y) return;
        if (selfSlab && cell.Y > self.Cell.Y) return;
        s.Near.Add(new Near(Piece.Block(cell), mat, full));
    }

    private static void AddFace(Scratch s, Int3 cell, int axis, Piece self, bool selfSlab)
    {
        if (selfSlab && cell.Y > self.Cell.Y) return;
        ushort mat = Info(s, Piece.Face(cell, (Axis)axis)).Mat;
        if (mat != MaterialTable.Air) s.Near.Add(new Near(Piece.Face(cell, (Axis)axis), mat, true));
    }

    /// <summary>Cheapest way from one piece (real or imagined) to something firm, within its own span; −1 if there is none.</summary>
    private int Distance(Piece source, ushort mat, CellShape shape, bool hypothetical)
    {
        if (IsFirm(source, mat)) return 0;
        var s = _query;
        s.Begin(_world);
        if (hypothetical)
        {
            s.HasHypo = true;
            s.Hypo = source;
            s.HypoMat = mat;
            s.HypoFull = source.IsFace || shape == CellShape.Full;
        }
        int bound = SpanOf(mat);
        var cost = s.Candidates;
        cost.Clear();
        cost[source] = 0;
        s.Buckets[0].Add(source);
        for (int k = 0; k <= bound; k++)
        {
            var bucket = s.Buckets[k];
            for (int at = 0; at < bucket.Count; at++)
            {
                var cur = bucket[at];
                if (cost[cur] != k) continue;
                var (curMat, curFull) = Info(s, cur);
                PiecesExamined++;
                if (cur != source && IsFirm(cur, curMat)) return k;
                Neighbours(s, cur, !cur.IsFace && !curFull);
                foreach (var near in s.Near)
                {
                    int next = k + (RestsOn(cur, near.Piece, near.Full) ? 0 : 1);
                    if (next > bound || (cost.TryGetValue(near.Piece, out int old) && old <= next)) continue;
                    cost[near.Piece] = next;
                    s.Buckets[next].Add(near.Piece);
                }
            }
        }
        return -1;
    }

    /// <summary>
    /// Spreads from the pieces already in <paramref name="cost"/> (and in the buckets) over
    /// connected pieces up to <paramref name="bound"/>. Forward follows the way a piece looks
    /// for support; reverse finds the pieces that could look for it here. Firm pieces are
    /// never passed through; forward they are collected.
    /// </summary>
    private void Flood(Scratch s, Dictionary<Piece, int> cost, int bound, bool reverse, Dictionary<Piece, int>? within, bool collectFirm)
    {
        for (int k = 0; k <= bound; k++)
        {
            var bucket = s.Buckets[k];
            for (int at = 0; at < bucket.Count; at++)
            {
                var cur = bucket[at];
                if (cost[cur] != k) continue;
                var (_, curFull) = Info(s, cur);
                PiecesExamined++;
                Neighbours(s, cur, !cur.IsFace && !curFull);
                foreach (var near in s.Near)
                {
                    if (within != null && !within.ContainsKey(near.Piece)) continue;
                    if (IsFirm(near.Piece, near.Mat))
                    {
                        if (collectFirm && k + (RestsOn(cur, near.Piece, near.Full) ? 0 : 1) <= bound && s.FirmSeen.Add(near.Piece))
                            s.Firm.Add(near.Piece);
                        continue;
                    }
                    bool rests = reverse ? RestsOn(near.Piece, cur, curFull) : RestsOn(cur, near.Piece, near.Full);
                    int next = k + (rests ? 0 : 1);
                    if (next > bound || (cost.TryGetValue(near.Piece, out int old) && old <= next)) continue;
                    cost[near.Piece] = next;
                    s.Buckets[next].Add(near.Piece);
                }
            }
            bucket.Clear();
        }
    }

    // ---- the pass ----

    private readonly List<Piece> _passSeeds = new(), _steadied = new();
    private readonly List<(long Due, Piece Piece)> _passDue = new(), _newlyUnstable = new();

    private void SupportPass()
    {
        var s = _pass;
        s.Begin(_world);
        int bound = 0;
        for (ushort id = 1; id < _world.Materials.Count; id++) bound = Math.Max(bound, SpanOf(id));

        // 1. Where to look: the edited places and what touches them, and what is due to fall.
        var candidates = s.Candidates;
        candidates.Clear();
        _passSeeds.Clear();
        _passSeeds.AddRange(_pending);
        _pending.Clear();
        foreach (var seed in _passSeeds)
        {
            var (mat, full) = Info(s, seed);
            if (mat != MaterialTable.Air && !IsFirm(seed, mat)) candidates[seed] = 0;
            Neighbours(s, seed, mat != MaterialTable.Air && !seed.IsFace && !full);
            foreach (var near in s.Near)
                if (!IsFirm(near.Piece, near.Mat)) candidates[near.Piece] = 0;
        }
        _passSeeds.Clear();
        foreach (var (piece, due) in _unstable)
            if (due <= _step) _passSeeds.Add(piece);
        foreach (var piece in _passSeeds)
        {
            var (mat, _) = Info(s, piece);
            if (mat == MaterialTable.Air || IsFirm(piece, mat)) _unstable.Remove(piece);
            else candidates[piece] = 0;
        }

        // 2. Everything that could have looked for its support through those places.
        foreach (var piece in candidates.Keys) s.Buckets[0].Add(piece);
        Flood(s, candidates, bound, reverse: true, within: null, collectFirm: false);

        // 3. Everything those could reach, and the firm pieces at the end of it.
        var explored = s.Explored;
        explored.Clear();
        s.Firm.Clear();
        s.FirmSeen.Clear();
        foreach (var piece in candidates.Keys)
        {
            explored[piece] = 0;
            s.Buckets[0].Add(piece);
        }
        Flood(s, explored, bound, reverse: false, within: null, collectFirm: true);
        LastPassPieces = explored.Count + s.Firm.Count;

        // 4. Back from the firm pieces: the distance of each explored piece.
        var distances = s.Distances;
        distances.Clear();
        foreach (var piece in s.Firm)
        {
            distances[piece] = 0;
            s.Buckets[0].Add(piece);
        }
        Flood(s, distances, bound, reverse: true, within: explored, collectFirm: false);

        // 5. Judge the candidates, in a fixed order.
        s.Order.Clear();
        s.Order.AddRange(candidates.Keys);
        s.Order.Sort();
        _passDue.Clear();
        _newlyUnstable.Clear();
        _steadied.Clear();
        foreach (var piece in s.Order)
        {
            var (mat, _) = Info(s, piece);
            bool supported = distances.TryGetValue(piece, out int d) && d <= SpanOf(mat);
            if (supported)
            {
                if (_unstable.Remove(piece)) _steadied.Add(piece);
                continue;
            }
            if (!_unstable.TryGetValue(piece, out long due))
            {
                due = _step + _collapseDelay;
                _unstable[piece] = due;
                _newlyUnstable.Add((due, piece));
            }
            if (due <= _step) _passDue.Add((due, piece));
        }

        // Handlers may edit the world; whatever they do is checked on the next step. If one loads another state, the pass ends.
        int resets = _resets;
        if (Steadied != null)
            foreach (var piece in _steadied.ToArray())
            {
                using (_world.Telling()) Steadied?.Invoke(piece);
                if (resets != _resets) return;
            }
        if (Unstable != null)
            foreach (var (due, piece) in _newlyUnstable.ToArray())
            {
                using (_world.Telling()) Unstable?.Invoke(piece, due);
                if (resets != _resets) return;
            }

        // 6. What is due falls: longest overdue first, then from the bottom up, so many a step.
        if (_passDue.Count == 0) return;
        _passDue.Sort(static (a, b) => a.Due != b.Due ? a.Due.CompareTo(b.Due) : a.Piece.CompareTo(b.Piece));
        var falling = _passDue.Count > _maxCollapses ? _passDue.GetRange(0, _maxCollapses) : _passDue.ToList();
        List<Exception>? errors = null; // a handler that fails does not hold up the others
        foreach (var (_, piece) in falling)
        {
            if (!_unstable.ContainsKey(piece)) continue; // a handler dealt with it
            var (mat, shape) = Read(piece);
            if (mat == MaterialTable.Air) _unstable.Remove(piece);
            else
                try { BreakPiece(piece, mat, shape, BreakCause.Collapse, DamageKind.Blunt); }
                catch (Exception e) { World.Note(e, ref errors); }
            if (resets != _resets) break;
        }
        World.Throw(errors);
    }
}
