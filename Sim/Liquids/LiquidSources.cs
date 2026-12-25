using System.Numerics;

namespace Sim;

/// <summary>
/// The <see cref="LiquidSource"/>s of a world. They come first in a step, just before
/// <see cref="MaterialSim"/>, which lets everything flow as it always does. For each source:
///
/// - Its mouth is put at its level at once, all of it.
/// - From there all liquid is looked up that hangs together with it below the level: beside each other through open faces,
///   down through open floors, and up out of a cell that is full. Each of these cells rises or
///   sinks towards the level by <see cref="LiquidSource.Speed"/>, if the liquid in it stands on something.
/// - Where it has stood higher before, what is left above the level runs back as fast, to the last drop: sideways and down towards the
///   mouth, never up, so what a sill cuts off stays behind. Other liquid above the level is left to run off by itself.
///
/// Walls, shut doors and hatches, and bodies passing by hold it as they hold any fill. Cells with
/// other fill (snow, sand, ice, another liquid) are not touched, and no liquid comes up through floating ice.
/// Where two sources meet, a cell goes by the one that stands higher; of two that stand equally high, by the one that was added first.
///
/// This is only done while something changes: a level, or anything in a cell or face that was looked at the last time.
/// What is worked out follows from the world as it is, so it is not saved but worked out again; saved is only where liquid of a source has been.
/// </summary>
public sealed class LiquidSources
{
    public const string StateKey = "liquids";
    internal const int StateVersion = 1;
    /// <summary>The most boxes a mouth may be made of.</summary>
    public const int MaxBoxes = 1024;
    /// <summary>The most sources in a world.</summary>
    public const int MaxSources = 256;
    /// <summary>The most cells of a mouth, all its boxes together.</summary>
    public const int MaxMouthCells = 1 << 24;
    /// <summary>No cell of a mouth is further out than this.</summary>
    private const int MaxCoordinate = 1_000_000;

    private const int Full = 255;
    private static readonly (int Dx, int Dz)[] Sides = [(1, 0), (0, 1), (-1, 0), (0, -1)];

    private readonly World _world;
    private readonly MaterialSim _materials;
    private readonly IceSim _ice;
    private readonly List<LiquidSource> _sources = new();
    /// <summary>The highest first, then as they were added: what hangs together with several belongs to the highest, whatever was there before.</summary>
    private readonly List<LiquidSource> _highestFirst = new();
    private ChunkCursor _cursor;

    /// <summary>What hung together with a source when it was last looked at, the mouths left out.</summary>
    private CellSet _body = new();
    /// <summary>The cells that decided that, and what became of them.</summary>
    private readonly CellSet _looked = new();
    /// <summary>Cells of mouths that something has changed in since.</summary>
    private readonly CellSet _disturbed = new();
    /// <summary>What was changed in the mouths in this step.</summary>
    private readonly CellSet _written = new();
    private readonly List<Int3> _queue = new();
    /// <summary>Where liquid of a source has stood, until it has run back from there.</summary>
    private CellSet _flooded = new(), _stillFlooded = new();
    /// <summary>The cells above the level from which it runs back.</summary>
    private readonly CellSet _ebbing = new();
    /// <summary>Cells of liquid on ground that would take it up, and does not because a source keeps it wet.</summary>
    private CellSet _soaked = new(), _stillSoaked = new();
    private bool _unsettled = true, _mouthsUnknown = true, _writing, _changed;
    private long _iceSeen;
    /// <summary>The bounds the mouths are cut to.</summary>
    private (int MinX, int MinZ, int MaxX, int MaxZ)? _bounds;

    internal LiquidSources(World world, MaterialSim materials, IceSim ice)
    {
        (_world, _materials, _ice) = (world, materials, ice);
        _cursor = new ChunkCursor(world);
        // These only take note, for the next step.
        world.ChangedNow += OnChanged;
        world.Entities.BlockingChangedNow += OnBlockingChanged;
        world.Reloaded += Clear;
        world.AttachOptionalState(StateKey, StateVersion, SaveState, PrepareState);
    }

    internal MaterialTable Materials => _world.Materials;

    /// <summary>In the order they were added.</summary>
    public IReadOnlyList<LiquidSource> All => _sources;

    public LiquidSource? Find(string name)
    {
        foreach (var source in _sources) if (source.Name == name) return source;
        return null;
    }

    /// <summary>The source of a name; an exception if there is none.</summary>
    public LiquidSource this[string name] => Find(name) ?? throw new KeyNotFoundException($"There is no liquid source '{name}'");

    /// <summary>
    /// All levels stand still and everything has followed them: the next step looks at no cell unless something happens. True as well
    /// where there is no source; what one that was taken away has left runs on by itself (<see cref="MaterialSim.AwakeCount"/>).
    /// </summary>
    public bool Settled
    {
        get
        {
            if (_sources.Count == 0) return _soaked.IsEmpty;
            if (_unsettled) return false;
            foreach (var source in _sources) if (source.Level != source.Shown || source.Course.Count > 0 || source.Adding) return false;
            return true;
        }
    }

    /// <summary>How many cells hung together with the sources, their mouths left out, when they were last looked at.</summary>
    public int Reached => _body.Count;

    /// <summary>
    /// Adds a source. The liquid at its <paramref name="mouth"/> is there at once, as high as <paramref name="metres"/>, in all
    /// cells of it that are open; from the next step of the world on it goes further. The mouth is what is always at the level: the open sea
    /// around a house, the last cells of a pipe. What lies behind doors and walls does not belong to it, and what lies outside of
    /// <see cref="MaterialSim.Bounds"/> does not count. Whatever cannot be put into water, as a mover of full blocks, has to be there before.
    /// <para>The game hears of the water when all of it is there (<see cref="World.Changed"/>). If one of its handlers throws, the caller gets that
    /// exception, but only after everybody has heard, and the source is there and stays, as with every other change of the world:
    /// it is found by its name, and not to be added once more.</para>
    /// </summary>
    /// <param name="open">False for one that is shut (<see cref="LiquidSource.Open"/>): nothing comes yet.</param>
    public LiquidSource Add(string name, string liquid, IEnumerable<Box3> mouth, double metres, bool open = true) =>
        Add(name, liquid, mouth, metres, open, speed: 2, course: null, repeats: false);

    /// <summary>With its speed and its course, which it has before anybody hears of its water.</summary>
    internal LiquidSource Add(string name, string liquid, IEnumerable<Box3> mouth, double metres, bool open, int speed, IReadOnlyList<(double Second, double Metres)>? course, bool repeats)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(mouth);
        if (!_world.Materials.TryId(liquid, out ushort id) || _world.Materials[id].Kind != MaterialKind.Liquid) throw new ArgumentException($"There is no liquid '{liquid}'", nameof(liquid));
        if (Find(name) != null) throw new ArgumentException($"There is already a liquid source '{name}'", nameof(name));
        if (_sources.Count == MaxSources) throw new InvalidOperationException($"There are at most {MaxSources} liquid sources");
        var boxes = mouth.ToArray();
        if (MouthProblem(boxes) is { } wrong) throw new ArgumentException(wrong, nameof(mouth));
        Array.Sort(boxes, InOrder);
        var source = new LiquidSource(this, name, id, boxes, LiquidSource.Units(metres), LiquidSource.CheckSpeed(speed), open);
        if (course != null) source.Follow(course, repeats);
        CutToBounds();
        source.CutTo(_bounds);
        _sources.Add(source);
        LookAgain();
        if (open) FillMouth(source);
        return source;
    }

    public LiquidSource Add(string name, string liquid, Box3 mouth, double metres, bool open = true) => Add(name, liquid, [mouth], metres, open);

    /// <summary>What the next step would do first, for a source that is new. The game is told when all of it is there.</summary>
    private void FillMouth(LiquidSource source)
    {
        _world.BeginChange();
        try
        {
            _cursor.Forget();
            Rank();
            _writing = true;
            try { SetMouths([source], all: true); }
            finally { _writing = false; }
        }
        finally { _world.EndChange(); }
    }

    /// <summary>Takes a source away. What it has given stays, as ordinary liquid.</summary>
    public bool Remove(string name)
    {
        if (Find(name) is not { } source) return false;
        _sources.Remove(source);
        Release(source);
        if (_sources.Count == 0) _flooded.Clear();
        LookAgain();
        return true;
    }

    /// <summary>What <see cref="Add(string, string, IEnumerable{Box3}, double, bool)"/> and <see cref="LiquidSource.Follow"/> would complain about; null if nothing.</summary>
    internal static string? Problem(IReadOnlyList<Box3> mouth, double metres, List<(double, double)> course, bool repeats)
    {
        try
        {
            _ = LiquidSource.Units(metres);
            if (course.Count > 0) _ = LiquidSource.CourseOf(course, repeats);
            return MouthProblem(mouth.ToArray());
        }
        catch (ArgumentException e) { return e.Message; }
    }

    internal static string? MouthProblem(Box3[] boxes)
    {
        if (boxes.Length is 0 or > MaxBoxes) return $"A mouth has 1 to {MaxBoxes} boxes";
        long cells = 0;
        foreach (var box in boxes)
        {
            if (!box.IsValid) return "A box of the mouth is empty";
            if (Far(box.Min) || Far(box.Max)) return "A box of the mouth is too far out";
            cells += box.CellCount;
            if (cells > MaxMouthCells) return $"A mouth has at most {MaxMouthCells} cells";
        }
        return null;

        static bool Far(Int3 c) => c.X is < -MaxCoordinate or > MaxCoordinate || c.Z is < -MaxCoordinate or > MaxCoordinate || c.Y is < -LiquidSource.MaxHeight or > LiquidSource.MaxHeight;
    }

    /// <summary>Within a row the cells come in the order of X, so the boxes do.</summary>
    internal static int InOrder(Box3 a, Box3 b)
    {
        int by = a.Min.X.CompareTo(b.Min.X);
        if (by == 0) by = a.Min.Z.CompareTo(b.Min.Z);
        return by != 0 ? by : a.Min.Y.CompareTo(b.Min.Y);
    }

    // ---- what makes it look again ----

    /// <summary>Everything is looked at anew in the next step.</summary>
    internal void LookAgain() => _unsettled = _mouthsUnknown = true;

    /// <summary>The bounds are the game's to set, also later: then what is outside now is lost, and what is inside now is filled.</summary>
    private void CutToBounds()
    {
        if (_bounds == _materials.Bounds) return;
        _bounds = _materials.Bounds;
        foreach (var source in _sources)
        {
            var before = source.Boxes;
            source.CutTo(_bounds);
            foreach (var box in before)
            {
                if (_bounds is not { } b || box.Min.X >= b.MinX && box.Max.X <= b.MaxX && box.Min.Z >= b.MinZ && box.Max.Z <= b.MaxZ) continue;
                foreach (var c in box.Cells()) if (!_materials.Keeps(c) && _world.GetFill(c).Amt > 0) _materials.Wake(c);
            }
        }
        LookAgain();
    }

    private void Clear()
    {
        _sources.Clear();
        _highestFirst.Clear();
        _body.Clear();
        _looked.Clear();
        _disturbed.Clear();
        _soaked.Clear();
        _flooded.Clear();
        _cursor.Forget();
        LookAgain();
    }

    private void OnChanged(Int3 c)
    {
        if (_writing || _sources.Count == 0) return;
        if (InOpenMouth(c))
        {
            _disturbed.Add(c);
            _unsettled = true;
        }
        else if (!_unsettled && _looked.Contains(c)) _unsettled = true;
    }

    private void OnBlockingChanged(Int3 c)
    {
        OnChanged(c);
        foreach (var (dx, dz) in Sides) OnChanged(new Int3(c.X + dx, c.Y, c.Z + dz));
        OnChanged(c + Int3.Up);
        OnChanged(c + Int3.Down);
    }

    /// <summary>The mouth of one that is shut is a place like any other, which the liquid of others goes through.</summary>
    private bool InOpenMouth(Int3 c)
    {
        foreach (var source in _sources) if (source.Open && source.InMouth(c)) return true;
        return false;
    }

    // ---- when part of the world is put in place of another ----

    /// <summary>Liquid of a source that stands in a cell.</summary>
    internal readonly record struct Standing(Int3 Cell, LiquidSource Source, byte Amount);

    /// <summary>
    /// All that sources have standing in a box: in their mouths, and where it has got to from there, also what is cut off by now, and
    /// what hangs together with it in the box, as the film that runs ahead of it over a dry floor. (It goes by what is in a save, so the
    /// answer is the same after a load.) Other liquid is not among it.
    /// </summary>
    internal List<Standing> StandingIn(Box3 box)
    {
        var all = new List<Standing>();
        if (_sources.Count == 0) return all;
        // (From one cell further out: it may be just coming in.)
        var found = new CellSet();
        foreach (var c in new Box3(box.Min - new Int3(1, 1, 1), box.Max + new Int3(1, 1, 1)).Cells())
        {
            if (_world.GetFill(c) is not (var mat, > 0 and var amount) || OwnerOf(c, mat) is not { } source) continue;
            found.Add(c);
            all.Add(new(c, source, amount));
        }
        for (int head = 0; head < all.Count; head++)
        {
            var (c, source, _) = all[head];
            foreach (var (dx, dz) in Sides) Next(new(c.X + dx, c.Y, c.Z + dz));
            Next(c + Int3.Up);
            Next(c + Int3.Down);

            void Next(Int3 to)
            {
                if (!box.Contains(to) || found.Contains(to) || _world.GetFill(to) is not (var mat, > 0 and var amount) || mat != source.Liquid) return;
                if (to.Y == c.Y ? _materials.Walled(c, to, source.Liquid) : Floor(source, to.Y > c.Y ? to : c)) return;
                found.Add(to);
                all.Add(new(to, source, amount));
            }
        }
        all.RemoveAll(s => !box.Contains(s.Cell));
        return all;
    }

    private LiquidSource? OwnerOf(Int3 c, ushort liquid)
    {
        bool flooded = _flooded.Contains(c), found = false;
        LiquidSource? owner = null;
        foreach (var source in _sources)
        {
            if (source.Liquid != liquid) continue;
            bool mouth = source.Open && source.InMouth(c);
            if (!mouth && (found || !flooded)) continue;
            // A mouth before what has only got there, one that is open before one that is shut, and then the highest.
            if (owner == null || mouth && !found || mouth == found && (source.Open, source.Shown).CompareTo((owner.Open, owner.Shown)) > 0) owner = source;
            found |= mouth;
        }
        return owner;
    }

    /// <summary>
    /// Other cells are where it stood: it stands there again as far as there is room, and what there is none for the sources have taken back.
    /// To liquid of the same kind that came with the new cells it is added; what does not fit into the cell any more is taken back as well.
    /// </summary>
    internal void StandAgain(List<Standing> all)
    {
        // (Counted when all of it stands: should something that listens in throw before, the room is put back and nothing was taken.)
        var over = new int[all.Count];
        for (int i = 0; i < over.Length; i++)
        {
            var (c, source, amount) = all[i];
            var (mat, there) = _world.GetFill(c);
            if (_world.IsFullSolid(c) || _world.ClaimedByMover(c) || there > 0 && mat != source.Liquid) over[i] = amount;
            else
            {
                int both = Math.Min(there + amount, Full);
                over[i] = there + amount - both;
                if (both != there) _world.SetFill(c, source.Liquid, (byte)both);
            }
        }
        for (int i = 0; i < over.Length; i++) all[i].Source.Taken += over[i];
    }

    // ---- ground that takes up liquid ----

    /// <summary>Does a source keep the ground under a cell wet, so that it takes up nothing?</summary>
    internal bool KeepsWet(Int3 c)
    {
        if (_sources.Count == 0) return false;
        if (InOpenMouth(c)) return true;
        if (!_body.Contains(c)) return false;
        _soaked.Add(c);
        return true;
    }

    /// <summary>The mouth of a source that gives no more: the ground under it goes on taking up what it takes.</summary>
    internal void Release(LiquidSource source)
    {
        foreach (var box in source.Boxes)
            for (int y = box.Min.Y; y <= Math.Min(box.Max.Y, source.TopY); y++)
            for (int z = box.Min.Z; z <= box.Max.Z; z++)
            for (int x = box.Min.X; x <= box.Max.X; x++)
                if (_world.GetFill(new Int3(x, y, z)).Amt > 0) _materials.Wake(new Int3(x, y, z));
    }

    private void ReleaseSoaked()
    {
        if (_soaked.IsEmpty) return;
        _stillSoaked.Clear();
        foreach (long key in _soaked.Keys())
        {
            var c = CellKey.Unpack(key);
            if (_body.Contains(c)) _stillSoaked.Add(c);
            else _materials.Wake(c);
        }
        (_soaked, _stillSoaked) = (_stillSoaked, _soaked);
    }

    // ---- the step ----

    /// <summary>One step of the world, just before the materials. Only within a change of the world.</summary>
    internal void Step(int elapsed)
    {
        if (_sources.Count == 0 && _soaked.IsEmpty) return;
        CutToBounds();
        bool follow = false;
        foreach (var source in _sources) follow |= source.Advance(elapsed);
        if (_iceSeen != _ice.Version)
        {
            _iceSeen = _ice.Version;
            LookAgain();
        }
        if (!follow && !_unsettled) return;
        // (What a mouth cell holds goes by itself alone, but where there may be ice also by the cell under it.)
        bool all = follow || _mouthsUnknown || (!_disturbed.IsEmpty && _world.Materials.CanFreeze);
        _unsettled = _mouthsUnknown = _changed = false;
        Rank();
        _cursor.Forget();
        _body.Clear();
        _looked.Clear();
        _ebbing.Clear();
        _writing = true;
        try
        {
            SetMouths(_highestFirst, all);
            foreach (var source in _highestFirst) Follow(source);
            foreach (var source in _highestFirst) Ebb(source);
        }
        finally { _writing = false; }
        _disturbed.Clear();
        ReleaseSoaked();
        if (_changed) _unsettled = true;
        else if (!_ebbing.IsEmpty)
        {
            // All of it has run back.
            _stillFlooded.Clear();
            foreach (var run in _flooded.InOrder())
                foreach (var c in CellsOf(run)) if (!_ebbing.Contains(c)) _stillFlooded.Add(c);
            (_flooded, _stillFlooded) = (_stillFlooded, _flooded);
        }
    }

    private void Rank()
    {
        _highestFirst.Clear();
        foreach (var source in _sources)
        {
            if (!source.Open) continue;
            int at = _highestFirst.Count;
            while (at > 0 && _highestFirst[at - 1].Shown < source.Shown) at--;
            _highestFirst.Insert(at, source);
        }
    }

    /// <param name="all">Every cell of them, or only those that something has changed in.</param>
    private void SetMouths(List<LiquidSource> sources, bool all)
    {
        // Ice has rules of its own, cell by cell.
        bool plain = !_world.Materials.CanFreeze;
        _written.Clear();
        _materials.WakingHeld = true;
        try
        {
            foreach (var source in sources)
                if (all) SetMouth(source, plain && !UnderAnother(source));
                else RestoreMouth(source);
        }
        finally { _materials.WakingHeld = false; }
        foreach (var run in _written.InOrder())
            if (!plain || !Calm(run))
                foreach (var c in CellsOf(run)) _materials.Wake(c);
    }

    private static IEnumerable<Int3> CellsOf(CellSet.Run run)
    {
        for (uint cells = run.Cells; cells != 0; cells &= cells - 1)
            yield return World.CellAt(run.Place, (run.Row << Chunk.Bits) + BitOperations.TrailingZeroCount(cells));
    }

    /// <summary>All cells of the mouth, in the order of their keys as <see cref="RestoreMouth"/>.</summary>
    /// <param name="rows">Whether whole rows of cells can be dealt with at once.</param>
    private void SetMouth(LiquidSource source, bool rows)
    {
        if (source.Boxes.Length == 0) return;
        Int3 low = source.Boxes[0].Min, high = source.Boxes[0].Max;
        foreach (var box in source.Boxes)
        {
            low = new(0, Math.Min(low.Y, box.Min.Y), Math.Min(low.Z, box.Min.Z));
            high = new(0, Math.Max(high.Y, box.Max.Y), Math.Max(high.Z, box.Max.Z));
        }
        for (int y = low.Y; y <= high.Y; y++)
        for (int z = low.Z; z <= high.Z; z++)
            foreach (var box in source.Boxes)
            {
                if (y < box.Min.Y || y > box.Max.Y || z < box.Min.Z || z > box.Max.Z) continue;
                for (int x = box.Min.X; x <= box.Max.X; x++)
                    if (rows && (x & Chunk.Mask) == 0 && x + Chunk.Mask <= box.Max.X && SetMouthRow(source, new Int3(x, y, z))) x += Chunk.Mask;
                    else SetMouthCell(source, new Int3(x, y, z));
            }
    }

    /// <summary>
    /// <see cref="SetMouthCell"/> for a row of 16 cells of a chunk, in a world without ice. A sea is nearly all such
    /// rows, and most are as they should be. False, with nothing done, if there is anything but this liquid and air in it, or a body that passes.
    /// </summary>
    private bool SetMouthRow(LiquidSource source, Int3 first)
    {
        int want = source.Amount(first.Y);
        if (_cursor.Find(first) is not { } chunk) return want == 0;
        int at = World.LocalIndex(first);
        var amounts = chunk.FillAmt.AsSpan(at, Chunk.Size);
        var mats = chunk.FillMat.AsSpan(at, Chunk.Size);
        bool same = !amounts.ContainsAnyExcept((byte)want);
        if (same && want == 0) return true;
        bool all = !mats.ContainsAnyExcept(source.Liquid);
        if (same && all) return true;
        if (!all)
        {
            if (chunk.Solid.AsSpan(at, Chunk.Size).ContainsAnyExcept(MaterialTable.Air)) return false;
            for (int x = 0; x < Chunk.Size; x++) if (amounts[x] > 0 && mats[x] != source.Liquid) return false;
        }
        if (_world.Claims is { Empty: false })
            for (int x = 0; x < Chunk.Size; x++) if (_world.ClaimedByMover(first + new Int3(x, 0, 0))) return false;
        foreach (byte amount in amounts)
            if (amount < want) source.Given += want - amount;
            else source.Taken += amount - want;
        _changed = true;
        _written.AddRow(first);
        _world.SetFillRow(chunk, first, source.Liquid, (byte)want);
        return true;
    }

    /// <summary>May a mouth have cells in common with that of a higher source?</summary>
    private bool UnderAnother(LiquidSource source)
    {
        foreach (var higher in _highestFirst)
        {
            if (higher == source) return false;
            foreach (var a in higher.Boxes)
                foreach (var b in source.Boxes)
                    if (a.Min.X <= b.Max.X && b.Min.X <= a.Max.X && a.Min.Y <= b.Max.Y && b.Min.Y <= a.Max.Y && a.Min.Z <= b.Max.Z && b.Min.Z <= a.Max.Z) return true;
        }
        return false;
    }

    /// <summary>
    /// Are 16 cells that were just changed in the middle of a flat sea, so that nothing can come of it? All hold the same as the cells
    /// beside them, or as little, stand on full cells or the ground and have nothing over them. Only for a world without ice.
    /// </summary>
    private bool Calm(CellSet.Run run)
    {
        if (run.Cells != ushort.MaxValue || _world.ChunkAt(run.Place) is not { } chunk) return false;
        int at = run.Row << Chunk.Bits;
        ushort mat = chunk.FillMat[at];
        byte amount = chunk.FillAmt[at];
        var first = World.CellAt(run.Place, at);
        if (!_materials.Keeps(first) || !_materials.Keeps(first + new Int3(Chunk.Mask, 0, 0))) return false;
        if (!Holds(first, mat, amount) || !Holds(first + new Int3(0, 0, 1), mat, amount) || !Holds(first + new Int3(0, 0, -1), mat, amount)) return false;
        if (Fill(first + new Int3(-1, 0, 0)) != (mat, amount) || Fill(first + new Int3(Chunk.Size, 0, 0)) != (mat, amount)) return false;
        if (_cursor.Find(first + Int3.Up) is { } over && over.FillAmt.AsSpan(World.LocalIndex(first + Int3.Up), Chunk.Size).ContainsAnyExcept((byte)0)) return false;
        if (amount == 0 || Holds(first + Int3.Down, mat, Full)) return true;
        for (int x = 0; x < Chunk.Size; x++) if (!FullSolid(first + new Int3(x, -1, 0))) return false;
        return true;
    }

    private bool Holds(Int3 first, ushort mat, byte amount)
    {
        if (_cursor.Find(first) is not { } chunk) return false;
        int at = World.LocalIndex(first);
        return !chunk.FillAmt.AsSpan(at, Chunk.Size).ContainsAnyExcept(amount) && !chunk.FillMat.AsSpan(at, Chunk.Size).ContainsAnyExcept(mat);
    }

    private void RestoreMouth(LiquidSource source)
    {
        foreach (var run in _disturbed.InOrder())
            for (uint cells = run.Cells; cells != 0; cells &= cells - 1)
            {
                var c = World.CellAt(run.Place, (run.Row << Chunk.Bits) + BitOperations.TrailingZeroCount(cells));
                if (source.InMouth(c)) SetMouthCell(source, c);
            }
    }

    private void SetMouthCell(LiquidSource source, Int3 c)
    {
        foreach (var higher in _highestFirst)
        {
            if (higher == source) break;
            if (higher.InMouth(c)) return;
        }
        int want = source.Amount(c.Y);
        var (mat, amount) = Fill(c);
        if (amount == want && (want == 0 || mat == source.Liquid)) return;
        if (amount > 0 && mat != source.Liquid || Solid(c)) return;
        if (want < amount) want = Math.Min(amount, Math.Max(want, _ice.LidIn(c)));
        else if (IceUnder(c)) return;
        else if (source.InMouth(c + Int3.Down) && !Stands(source, c)) return; // over ice that holds the cell under it dry
        _written.Add(c);
        Set(source, c, amount, want);
    }

    /// <summary>Everything that hangs together with the mouth.</summary>
    private void Follow(LiquidSource source)
    {
        int top = source.TopY;
        _queue.Clear();
        foreach (var box in source.Boxes)
        {
            if (box.Min.Y > top) continue;
            for (int y = box.Min.Y; y <= Math.Min(box.Max.Y, top); y++)
            {
                for (int x = box.Min.X; x <= box.Max.X; x++)
                {
                    Reach(source, new(x, y, box.Min.Z), new(x, y, box.Min.Z - 1));
                    Reach(source, new(x, y, box.Max.Z), new(x, y, box.Max.Z + 1));
                }
                for (int z = box.Min.Z; z <= box.Max.Z; z++)
                {
                    Reach(source, new(box.Min.X, y, z), new(box.Min.X - 1, y, z));
                    Reach(source, new(box.Max.X, y, z), new(box.Max.X + 1, y, z));
                }
            }
            for (int z = box.Min.Z; z <= box.Max.Z; z++)
            for (int x = box.Min.X; x <= box.Max.X; x++)
            {
                Reach(source, new(x, box.Min.Y, z), new(x, box.Min.Y - 1, z));
                if (box.Max.Y < top) Reach(source, new(x, box.Max.Y, z), new(x, box.Max.Y + 1, z));
            }
        }
        for (int head = 0; head < _queue.Count; head++)
        {
            var c = _queue[head];
            int amount = Fill(c).Amt, want = source.Amount(c.Y);
            if (amount < want)
            {
                if (Stands(source, c) && !IceUnder(c)) Set(source, c, amount, Math.Min(amount + source.Speed, want));
            }
            else if (amount > want) Set(source, c, amount, Math.Min(amount, Math.Max(Math.Max(amount - source.Speed, want), _ice.LidIn(c))));
            Reach(source, c, c + Int3.Down);
            foreach (var (dx, dz) in Sides) Reach(source, c, new(c.X + dx, c.Y, c.Z + dz));
            if (c.Y < top) Reach(source, c, c + Int3.Up);
        }
    }

    /// <summary>Takes in a cell next to one that belongs to the source, if their liquid hangs together.</summary>
    private void Reach(LiquidSource source, Int3 from, Int3 to)
    {
        if (_body.Contains(to)) return;
        _looked.Add(to);
        if (FullSolid(to)) return;
        var (mat, amount) = Fill(to);
        if (amount > 0 && mat != source.Liquid) return;
        var (fromMat, fromAmount) = Fill(from);
        if (fromAmount == 0 || fromMat != source.Liquid) return;
        if (to.Y > from.Y)
        {
            // Up out of a full cell, into an empty one as well.
            if (fromAmount < Full || _ice.LidIn(from) > 0 || Floor(source, to)) return;
        }
        else if (to.Y < from.Y)
        {
            if (amount == 0 || Floor(source, from)) return;
        }
        else
        {
            if (amount == 0)
            {
                // A dry floor is left to the ordinary flow, but that does not spread a film.
                if (fromAmount >= MaterialSim.LiquidMinSpread || fromAmount < source.Amount(from.Y)) return;
                _looked.Add(to + Int3.Down);
                if (!Stands(source, to) || IceUnder(to)) return;
            }
            if (_materials.HoldsLiquid(from, to, source.Liquid)) return;
        }
        if (_world.ClaimedByMover(to) || InOpenMouth(to)) return;
        _body.Add(to);
        _flooded.Add(to);
        _queue.Add(to);
    }

    /// <summary>What has stood higher runs back: from the mouth and from what is at the level, sideways and up through cells that were under it.</summary>
    private void Ebb(LiquidSource source)
    {
        int top = source.TopY;
        if (!AnyFloodedAbove(top)) return;
        _queue.Clear();
        foreach (var box in source.Boxes)
        {
            for (int y = Math.Max(box.Min.Y, top + 1); y <= box.Max.Y; y++)
            {
                for (int x = box.Min.X; x <= box.Max.X; x++)
                {
                    RunBack(source, new(x, y, box.Min.Z), new(x, y, box.Min.Z - 1));
                    RunBack(source, new(x, y, box.Max.Z), new(x, y, box.Max.Z + 1));
                }
                for (int z = box.Min.Z; z <= box.Max.Z; z++)
                {
                    RunBack(source, new(box.Min.X, y, z), new(box.Min.X - 1, y, z));
                    RunBack(source, new(box.Max.X, y, z), new(box.Max.X + 1, y, z));
                }
            }
            if (box.Max.Y < top) continue;
            for (int z = box.Min.Z; z <= box.Max.Z; z++)
            for (int x = box.Min.X; x <= box.Max.X; x++) RunBack(source, new(x, box.Max.Y, z), new(x, box.Max.Y + 1, z));
        }
        foreach (var run in _body.InOrder())
        {
            if ((run.Place.Y << Chunk.Bits) + (run.Row >> Chunk.Bits) != top) continue;
            foreach (var c in CellsOf(run)) RunBack(source, c, c + Int3.Up);
        }
        for (int head = 0; head < _queue.Count; head++)
        {
            var c = _queue[head];
            var (mat, amount) = Fill(c);
            if (amount > 0 && mat == source.Liquid) Set(source, c, amount, Math.Min(amount, Math.Max(amount - source.Speed, _ice.LidIn(c))));
            foreach (var (dx, dz) in Sides) RunBack(source, c, new(c.X + dx, c.Y, c.Z + dz));
            RunBack(source, c, c + Int3.Up);
        }
    }

    private bool AnyFloodedAbove(int top)
    {
        foreach (var run in _flooded.InOrder())
            if ((run.Place.Y << Chunk.Bits) + (run.Row >> Chunk.Bits) > top) return true;
        return false;
    }

    private void RunBack(LiquidSource source, Int3 from, Int3 to)
    {
        if (!_flooded.Contains(to) || _ebbing.Contains(to) || _body.Contains(to)) return;
        _looked.Add(to);
        if (Solid(from) || Solid(to)) return;
        if (to.Y > from.Y ? Floor(source, to) : _materials.HoldsLiquid(from, to, source.Liquid)) return;
        foreach (var other in _sources) if (other != source && other.Open && other.Liquid == source.Liquid && to.Y <= other.TopY) return;
        _ebbing.Add(to);
        _queue.Add(to);
    }

    private void Set(LiquidSource source, Int3 c, int from, int to)
    {
        if (from == to) return;
        _world.SetFill(c, source.Liquid, (byte)to);
        if (to > from) source.Given += to - from;
        else source.Taken += from - to;
        _changed = true;
    }

    private (ushort Mat, byte Amt) Fill(Int3 c)
    {
        if (_cursor.Find(c) is not { } chunk) return (MaterialTable.Air, 0);
        int i = World.LocalIndex(c);
        return (chunk.FillMat[i], chunk.FillAmt[i]);
    }

    private bool FullSolid(Int3 c)
    {
        if (_cursor.Find(c) is not { } chunk) return false;
        int i = World.LocalIndex(c);
        return chunk.Solid[i] != MaterialTable.Air && chunk.Shape[i] == (byte)CellShape.Full;
    }

    private bool Solid(Int3 c) => FullSolid(c) || _world.ClaimedByMover(c);

    private bool Floor(LiquidSource source, Int3 c) => _world.HoldsFillUp(c, source.Liquid);

    /// <summary>Is there something under the liquid of a cell that it stands on? (Other fill carries it like the ground, as for <see cref="MaterialSim"/>.)</summary>
    private bool Stands(LiquidSource source, Int3 c)
    {
        if (Floor(source, c)) return true;
        var below = c + Int3.Down;
        if (Solid(below)) return true;
        var (mat, amount) = Fill(below);
        return amount == Full || amount > 0 && mat != source.Liquid;
    }

    /// <summary>Ice that floats under a cell, with no floor between: nothing comes up through that. Ice on the ground is ground.</summary>
    private bool IceUnder(Int3 c)
    {
        if (!_world.Materials.CanFreeze) return false;
        var below = c + Int3.Down;
        var (mat, amount) = Fill(below);
        return amount > 0 && (_world.Materials[mat].Rigid ? !_world.OnFirmGround(below) : _ice.LidIn(below) > 0) && !_world.HoldsFillUp(c);
    }

    // ---- saving ----

    internal static InvalidDataException Damaged(string what) => new($"The block of liquid sources is corrupt: {what}");

    private void SaveState(BinaryWriter w)
    {
        if (_sources.Count == 0 && _soaked.IsEmpty) return;
        w.Write(_sources.Count);
        foreach (var source in _sources) source.Save(w);
        Write(w, _soaked);
        Write(w, _flooded);
    }

    /// <summary>By rows of 16 cells along X.</summary>
    private static void Write(BinaryWriter w, CellSet cells)
    {
        var rows = cells.InOrder();
        w.Write(rows.Length);
        foreach (var row in rows)
        {
            w.Write(CellKey.Pack(World.CellAt(row.Place, row.Row << Chunk.Bits)));
            w.Write(row.Cells);
        }
    }

    private static List<Int3> ReadCells(BinaryReader r)
    {
        int count = r.ReadInt32();
        if (count < 0 || count > (r.BaseStream.Length - r.BaseStream.Position) / (sizeof(long) + sizeof(ushort))) throw Damaged("more cells than data");
        var cells = new List<Int3>();
        long last = -1;
        for (int i = 0; i < count; i++)
        {
            long key = r.ReadInt64();
            ushort row = r.ReadUInt16();
            if (key <= last || row == 0) throw Damaged("a row of cells");
            last = key;
            var first = CellKey.Unpack(key);
            if ((first.X & Chunk.Mask) != 0) throw Damaged("a row of cells");
            for (int x = 0; x < Chunk.Size; x++) if ((row >> x & 1) != 0) cells.Add(new Int3(first.X + x, first.Y, first.Z));
        }
        return cells;
    }

    private Action PrepareState(BinaryReader r, int version)
    {
        var (sources, soaked, flooded) = Parse(this, _world.Materials, r);
        return () =>
        {
            _sources.AddRange(sources);
            _bounds = _materials.Bounds;
            foreach (var source in sources) source.CutTo(_bounds);
            foreach (var c in soaked) _soaked.Add(c);
            foreach (var c in flooded) _flooded.Add(c);
        };
    }

    /// <summary>Checks a block for which there are no sources yet.</summary>
    internal static void Check(MaterialTable materials, BinaryReader r) => Parse(null!, materials, r);

    private static (List<LiquidSource> Sources, List<Int3> Soaked, List<Int3> Flooded) Parse(LiquidSources owner, MaterialTable materials, BinaryReader r)
    {
        int count = r.ReadInt32();
        if (count is < 0 or > MaxSources) throw Damaged("how many there are");
        var sources = new List<LiquidSource>();
        for (int i = 0; i < count; i++)
        {
            var source = LiquidSource.Read(owner, materials, r);
            foreach (var other in sources) if (other.Name == source.Name) throw Damaged($"'{source.Name}' is there twice");
            sources.Add(source);
        }
        List<Int3> soaked = ReadCells(r), flooded = ReadCells(r);
        if (count == 0 && (soaked.Count == 0 || flooded.Count > 0)) throw Damaged("it is empty");
        return (sources, soaked, flooded);
    }
}
