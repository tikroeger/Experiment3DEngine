namespace Sim;

/// <summary>
/// Belts that carry counted goods. A piece of belt lies in a cell, like a piece of pipe, runs one way and hands on to
/// the next; corners, slopes, lifts, splitters and mergers are only where pieces lie. Goods on it are not entities but
/// items with a place, whole thousandths of a cell, never closer than <see cref="Spacing"/>, so they can be drawn moving smoothly.
///
/// What is reckoned with is not items but runs: a line of up to <see cref="LongestRun"/> pieces without a branch, whose
/// items are kept as the free space in front of each. As long as they move together only one number of a run changes in a step, however many there are.
///
/// Runs follow from the pieces alone, in a fixed order; they are worked out anew after an edit, and an item keeps
/// its place in its piece. The block "belts" holds pieces and items, only if there are any.
/// </summary>
public sealed partial class BeltSim
{
    /// <summary>A piece of belt is this long.</summary>
    public const int Cell = 1000;
    /// <summary>The least distance between two items: four to a cell.</summary>
    public const int Spacing = 250;
    /// <summary>The most pieces in a run.</summary>
    public const int LongestRun = 32;
    private const int Middle = Cell / 2;
    /// <summary>Where a belt ends the last item stops with its edge at that of the belt.</summary>
    private const int Stop = Spacing / 2;

    private sealed class Piece
    {
        public Int3 Cell;
        public string Kind = "";
        public int Rotation;
        public BeltWay Way;
        public bool Splits;
        /// <summary>For a splitter: the goods that go ahead, right and left only, or −1.</summary>
        public readonly int[] Filters = { -1, -1, -1 };
        /// <summary>Whose turn it is to come in, and to be handed to: counted among those there are.</summary>
        public int InTurn, OutTurn;
        /// <summary>For a merger: which of those that come in has the way to the middle free; −1 while none has.</summary>
        public int Let = -1;

        // Worked out from the pieces around it.
        public int Index;
        public readonly List<Piece> Feeders = new();
        public readonly List<(Piece To, int Filter)> Outs = new();
        public bool IsNode;
        /// <summary>Not a node: the run it is part of, and where in it the piece begins.</summary>
        public Run? Run;
        public int From;
        /// <summary>A node: the runs that end in its middle, as its feeders, and those that begin there, as its outs.</summary>
        public readonly List<Run> InRuns = new(), OutRuns = new();
    }

    private sealed class Run
    {
        public int Speed, Length;
        /// <summary>The pieces, with where each begins; of a node only half is part of it.</summary>
        public readonly List<(Piece Piece, int From)> Pieces = new();
        /// <summary>The middle of a splitter or merger where it ends, or null.</summary>
        public Piece? Into;
        /// <summary>The run it goes on into without a branch.</summary>
        public Run? Next;
        /// <summary>Runs that lead round to one another, this one among them, or null.</summary>
        public List<Run>? Circle;
        public readonly Items Items = new();
        /// <summary>Items at the front that stand close together at the end.</summary>
        public int Still;
        /// <summary>In the last step: so many items at the front stood, those after them moved as listed, and the rest the whole way.</summary>
        public int Stood;
        public readonly List<int> Slow = new();
        public bool Stepped;
        /// <summary>Came in before its turn in a step, from a circle of runs: put on at its end.</summary>
        public (int Good, int At)? Coming;
        public int LastMoved;

        /// <summary>Where the last item is; <see cref="Length"/> + <see cref="Spacing"/> if there is none.</summary>
        public int Tail => Length - Items.Gaps - (Items.Count - 1) * Spacing;
        /// <summary>How far in from its beginning an item may come; less than 0 if there is no room.</summary>
        public int Room => Coming is { } coming ? coming.At - Spacing : Items.Count == 0 ? Length : Tail - Spacing;
    }

    /// <summary>The items of a run from front to back: the goods, and the free space in front beyond <see cref="Spacing"/> (of the first: to the end of the run).</summary>
    private sealed class Items
    {
        private (int Good, int Gap)[] _ring = new (int, int)[8];
        private int _first;
        public int Count { get; private set; }
        /// <summary>All gaps together.</summary>
        public int Gaps { get; private set; }

        public (int Good, int Gap) this[int i] => _ring[(_first + i) & (_ring.Length - 1)];

        public void SetGap(int i, int gap)
        {
            ref var item = ref _ring[(_first + i) & (_ring.Length - 1)];
            Gaps += gap - item.Gap;
            item.Gap = gap;
        }

        public void Append(int good, int gap)
        {
            if (Count == _ring.Length)
            {
                var larger = new (int, int)[Count * 2];
                for (int i = 0; i < Count; i++) larger[i] = this[i];
                (_ring, _first) = (larger, 0);
            }
            _ring[(_first + Count++) & (_ring.Length - 1)] = (good, gap);
            Gaps += gap;
        }

        /// <summary>Takes the first off; the next has the way to the end before it.</summary>
        public void PopFirst()
        {
            int gap = this[0].Gap;
            _first = (_first + 1) & (_ring.Length - 1);
            Count--;
            Gaps -= gap;
            if (Count > 0) SetGap(0, this[0].Gap + gap + Spacing);
        }

        public void Insert(int i, int good, int gap)
        {
            if (i < Count) SetGap(i, this[i].Gap - gap - Spacing);
            Append(0, 0);
            for (int k = Count - 1; k > i; k--) _ring[(_first + k) & (_ring.Length - 1)] = this[k - 1];
            _ring[(_first + i) & (_ring.Length - 1)] = (good, gap);
            Gaps += gap;
        }

        public void RemoveAt(int i)
        {
            int gap = this[i].Gap;
            for (int k = i; k < Count - 1; k++) _ring[(_first + k) & (_ring.Length - 1)] = this[k + 1];
            Count--;
            Gaps -= gap;
            if (i < Count) SetGap(i, this[i].Gap + gap + Spacing);
        }

        public void Clear() => (Count, Gaps, _first) = (0, 0, 0);
    }

    /// <summary>An item by its piece, which is how it is saved and outlives an edit. Side: the neighbour, 0 if the piece is no node.</summary>
    private readonly record struct Placed(Int3 Cell, int Offset, int Side, int Good);

    private readonly World _world;
    private readonly Dictionary<string, BeltDef> _kinds = new(StringComparer.Ordinal);
    private readonly Dictionary<Int3, Piece> _pieces = new();
    private readonly List<Run> _runs = new();
    /// <summary>In the order they are stepped: whoever takes goods in before whoever hands them on.</summary>
    private readonly List<Run> _order = new();
    /// <summary>Items while the runs are not worked out, front to back; null while they are.</summary>
    private Dictionary<Int3, List<Placed>>? _loose = new();
    /// <summary>What lost its belt, to be laid down at the next step.</summary>
    private readonly List<(Int3 Cell, int Good)> _fallen = new();

    internal BeltSim(World world)
    {
        _world = world;
        world.Reloaded += Clear;
        world.AttachOptionalState(StateKey, StateVersion, Save, Prepare);
        world.ChangedNow += CrushAt;
    }

    /// <summary>Goes up with every edit, so a view knows when to draw the belts anew.</summary>
    public int Revision { get; private set; }
    public int PieceCount => _pieces.Count;

    // ---- kinds ----

    public IEnumerable<BeltDef> Kinds => _kinds.Values;
    public BeltDef? KindOf(string name) => _kinds.GetValueOrDefault(name);

    public BeltDef AddKind(BeltDef def)
    {
        if (def.Speed is < 1 or > Spacing) throw new ArgumentException($"Belt '{def.Name}' has to move 1 to {Spacing} thousandths of a cell in a step");
        if (!_kinds.TryAdd(def.Name, def)) throw new ArgumentException($"There is a belt '{def.Name}' already");
        Unravel(); // belts of a file have waited for it
        return def;
    }

    // ---- laying belts ----

    /// <summary>Lays a piece of belt. False if there is one in the cell already or the cell is solid.</summary>
    public bool Add(Int3 cell, string kind, int rotation, BeltWay way = BeltWay.Ahead, bool splits = false)
    {
        if (!_kinds.ContainsKey(kind)) throw new ArgumentException($"There is no belt '{kind}'", nameof(kind));
        if (way > BeltWay.Drop || (splits && way != BeltWay.Ahead)) throw new ArgumentException("Only a flat piece can split", nameof(way));
        if (_pieces.ContainsKey(cell) || _world.IsFullSolid(cell)) return false;
        Unravel();
        _pieces.Add(cell, new Piece { Cell = cell, Kind = kind, Rotation = rotation & 3, Way = way, Splits = splits });
        _world.NoteBuilt();
        return true;
    }

    /// <summary>Turns a piece of belt where it lies, with what is on it. False if there is none.</summary>
    public bool Turn(Int3 cell, int rotation)
    {
        if (!_pieces.TryGetValue(cell, out var piece)) return false;
        if (piece.Rotation == (rotation & 3)) return true;
        Unravel();
        piece.Rotation = rotation & 3;
        _world.NoteBuilt();
        return true;
    }

    /// <summary>Takes a piece of belt away. What was on it lies there.</summary>
    public bool Remove(Int3 cell)
    {
        if (!TakeOut(cell)) return false;
        LayDown();
        return true;
    }

    /// <summary><see cref="Remove"/>, as part of a larger change.</summary>
    internal bool TakeOut(Int3 cell)
    {
        if (!_pieces.ContainsKey(cell)) return false;
        Unravel();
        _pieces.Remove(cell);
        if (_loose!.Remove(cell, out var items))
            foreach (var item in items) _fallen.Add((cell, item.Good));
        return true;
    }

    /// <summary>A full solid put on a belt breaks it, in the same change.</summary>
    private void CrushAt(Int3 cell)
    {
        if (_pieces.Count > 0 && _pieces.ContainsKey(cell) && _world.IsFullSolid(cell)) TakeOut(cell);
    }

    public bool TryGet(Int3 cell, out BeltPiece piece)
    {
        bool there = _pieces.TryGetValue(cell, out var p);
        piece = there ? View(p!) : default;
        return there;
    }

    /// <summary>All pieces, by height, then z, then x.</summary>
    public IReadOnlyList<BeltPiece> Pieces => InOrder().Select(View).ToList();

    private static BeltPiece View(Piece p) => new(p.Cell, p.Kind, p.Rotation, p.Way, p.Splits);

    private List<Piece> InOrder()
    {
        var list = _pieces.Values.ToList();
        list.Sort(static (a, b) => Compare(a.Cell, b.Cell));
        return list;
    }

    private static int Compare(Int3 a, Int3 b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.X.CompareTo(b.X);

    /// <summary>
    /// Lets one kind of goods leave a splitter only on some sides: goods with a filter anywhere go nowhere else, and other goods never go
    /// where there is a filter. <paramref name="turn"/>: 0 ahead, 1 right, 3 left. Null takes the filter off.
    /// </summary>
    public bool SetFilter(Int3 cell, int turn, EntityDef? good)
    {
        if (turn is not (0 or 1 or 3)) throw new ArgumentOutOfRangeException(nameof(turn), turn, "0 is ahead, 1 right, 3 left");
        if (good is { Carriable: false }) throw new ArgumentException($"'{good.Name}' cannot be carried and never comes along a belt", nameof(good));
        if (!_pieces.TryGetValue(cell, out var p) || !p.Splits) return false;
        Unravel();
        p.Filters[turn == 3 ? 2 : turn] = good == null ? -1 : _world.EntityDefs.IndexOf(good.Name);
        return true;
    }

    public EntityDef? FilterOf(Int3 cell, int turn) =>
        _pieces.TryGetValue(cell, out var p) && p.Filters[turn == 3 ? 2 : turn & 1] is >= 0 and var good ? _world.EntityDefs.All[good] : null;

    // ---- goods ----

    /// <summary>All items on belts.</summary>
    public int ItemCount
    {
        get
        {
            Ravel();
            int sum = _fallen.Count;
            foreach (var run in _runs) sum += run.Items.Count;
            return sum;
        }
    }

    /// <summary>All items of a kind on belts.</summary>
    public long Held(EntityDef good)
    {
        Ravel();
        int g = _world.EntityDefs.IndexOf(good.Name);
        long sum = _fallen.Count(f => f.Good == g);
        foreach (var run in _runs)
            for (int i = 0; i < run.Items.Count; i++)
                if (run.Items[i].Good == g) sum++;
        return sum;
    }

    /// <summary>Puts one item on a piece of belt, in its middle. False if there is no belt, or something in the way just now.</summary>
    public bool Put(Int3 cell, EntityDef good) => good.Carriable && Put(cell, _world.EntityDefs.IndexOf(good.Name));

    internal bool Has(Int3 cell) => _pieces.Count > 0 && _pieces.ContainsKey(cell);

    internal bool Put(Int3 cell, int good)
    {
        if (good < 0 || !_pieces.TryGetValue(cell, out var p)) return false;
        Ravel();
        if (!p.IsNode) return PutAt(p.Run!, p.From + Middle, good);
        // On a splitter or merger it is on its way out at once.
        foreach (var run in p.OutRuns)
            if (Allowed(p, run, good) && PutAt(run, 0, good)) return true;
        return false;
    }

    private static bool PutAt(Run run, int at, int good)
    {
        if (!HasRoom(run.Circle)) return false;
        if (at > run.Length) at = run.Length;
        var items = run.Items;
        int i = 0, ahead = run.Length + Spacing; // where the one before it is
        for (; i < items.Count; i++)
        {
            int next = ahead - Spacing - items[i].Gap;
            if (next < at)
            {
                if (at - next < Spacing) return false;
                break;
            }
            ahead = next;
        }
        if (ahead - at < Spacing) return false;
        items.Insert(i, good, ahead - Spacing - at);
        run.Still = Math.Min(run.Still, i);
        run.Stood = Math.Min(run.Stood, i);
        run.Slow.Clear();
        return true;
    }

    /// <summary>Takes one item off a piece of belt: the one farthest on, of a kind or of any. Null if there is none.</summary>
    public EntityDef? Take(Int3 cell, EntityDef? good = null)
    {
        int g = good == null ? -1 : _world.EntityDefs.IndexOf(good.Name);
        int taken = Take(cell, x => g < 0 || x == g);
        return taken < 0 ? null : _world.EntityDefs.All[taken];
    }

    internal int Take(Int3 cell, Func<int, bool> wanted)
    {
        if (!Find(cell, wanted, out var run, out int i)) return -1;
        int good = run.Items[i].Good;
        run.Items.RemoveAt(i);
        run.Still = Math.Min(run.Still, i);
        run.Stood = Math.Min(run.Stood, i);
        run.Slow.Clear();
        return good;
    }

    private bool Find(Int3 cell, Func<int, bool> wanted, out Run run, out int index)
    {
        (run, index) = (null!, -1);
        if (!_pieces.TryGetValue(cell, out var p)) return false;
        Ravel();
        if (!p.IsNode) return FindIn(run = p.Run!, p.From, p.From + Cell, out index);
        foreach (var r in p.OutRuns) if (FindIn(run = r, 0, Middle, out index)) return true;
        foreach (var r in p.InRuns) if (FindIn(run = r, r.Length - Middle, r.Length + 1, out index)) return true;
        return false;

        bool FindIn(Run r, int from, int to, out int at)
        {
            int place = r.Length + Spacing;
            for (at = 0; at < r.Items.Count; at++)
            {
                place -= Spacing + r.Items[at].Gap;
                if (place < from) break;
                if (place < to && wanted(r.Items[at].Good)) return true;
            }
            at = -1;
            return false;
        }
    }

    /// <summary>What lies on a piece of belt, from the front, without a place.</summary>
    public IReadOnlyList<EntityDef> On(Int3 cell)
    {
        var items = new List<BeltItem>();
        ItemsOn(cell, items);
        return items.Select(i => i.Good).ToList();
    }

    // ---- views ----

    /// <summary>Every item with its place, run by run. For a view that draws all of them; see <see cref="ItemsOn"/> for one piece.</summary>
    public void AllItems(List<BeltItem> into)
    {
        Ravel();
        foreach (var run in _runs) ItemsOf(run, null, into);
    }

    /// <summary>The items on one piece.</summary>
    public void ItemsOn(Int3 cell, List<BeltItem> into)
    {
        if (!_pieces.TryGetValue(cell, out var p)) return;
        Ravel();
        if (!p.IsNode) { ItemsOf(p.Run!, p, into); return; }
        foreach (var run in p.OutRuns) ItemsOf(run, p, into);
        foreach (var run in p.InRuns) if (!p.OutRuns.Contains(run)) ItemsOf(run, p, into);
    }

    private void ItemsOf(Run run, Piece? only, List<BeltItem> into)
    {
        var defs = _world.EntityDefs.All;
        Walk(run, (piece, offset, side, good, i) =>
        {
            int moved = i < run.Stood ? 0 : i - run.Stood < run.Slow.Count ? run.Slow[i - run.Stood] : run.LastMoved;
            if (only == null || piece == only) into.Add(new BeltItem(piece.Cell, defs[good], offset, side, moved));
        });
    }

    /// <summary>Goes through the items of a run from the front, with the piece each is on.</summary>
    private static void Walk(Run run, Action<Piece, int, Int3, int, int> item)
    {
        int at = run.Length + Spacing, k = run.Pieces.Count - 1;
        for (int i = 0; i < run.Items.Count; i++)
        {
            at -= Spacing + run.Items[i].Gap;
            while (k > 0 && at < run.Pieces[k].From) k--;
            var (piece, from) = run.Pieces[k];
            int offset = at - from;
            Int3 side = default;
            if (from < 0) side = run.Pieces.Count > 1 ? run.Pieces[1].Piece.Cell - piece.Cell : default; // it begins in the middle of a node
            else if (offset < Middle || piece.IsNode) side = k > 0 ? run.Pieces[k - 1].Piece.Cell - piece.Cell : piece.Feeders.Count > 0 ? piece.Feeders[0].Cell - piece.Cell : default;
            else side = piece.Outs.Count > 0 ? piece.Outs[0].To.Cell - piece.Cell : default;
            item(piece, offset, side, run.Items[i].Good, i);
        }
    }
}
