using System.Numerics;

namespace Sim;

/// <summary>Sides of the world: west is lower X, north lower Z.</summary>
[Flags]
public enum WorldSides : byte
{
    None = 0,
    West = 1,
    East = 2,
    North = 4,
    South = 8,
    All = West | East | North | South,
}

/// <summary>
/// Moves snow, sand and water through the fill layer. Amounts are integers
/// and only ever moved between cells, so material is conserved exactly and
/// the result is deterministic. Only cells near a recent change are looked at;
/// a settled world costs nothing.
///
/// A cell holds one fill material, lying on the bottom of the cell. Where a liquid and a
/// granular material meet one above the other, they therefore cannot interleave within a
/// cell, and one rule decides what becomes of them: each ends up lying on something.
///
/// - Liquid on grains runs through them and comes out at the nearest place lower down,
///   under the grains or beside them (meltwater at the edge of a snowfield, rain at the
///   foot of a sand heap). That is for liquid too shallow to flow; a deeper body of it
///   flows over the grains as over ground, and the film it leaves behind then runs through.
///   If cold snow takes it up first (<see cref="MaterialDef.Soak"/>), it freezes into the
///   snow instead. Only where there is no way out does shallow liquid stay on top.
/// - Grains that float (<see cref="MaterialDef.Floats"/>: snow) lie on liquid, and melt
///   into it at their melt ratio if it is what they melt into and warm enough.
/// - Grains that sink (sand) go down through a cell of liquid once there is as much of
///   them as of the liquid, and push the liquid out; less waits on the surface. Under
///   liquid, sand so exists only where it fills the liquid's place, never as a thin layer
///   with liquid hanging above it.
///
/// The only conversions are those the materials state (melting and soaking), in whole
/// quanta. Liquid on ground that takes it up (<see cref="MaterialDef.Drain"/>) leaves the
/// world and is counted; everything else is moved.
/// </summary>
public sealed class MaterialSim
{
    /// <summary>Material that falls below this level is lost.</summary>
    public const int KillY = -16;

    private const int Full = 255;
    /// <summary>Smallest level difference that makes liquid flow to a neighbour holding liquid.</summary>
    private const int LiquidMinDiff = 4;
    /// <summary>Smallest amount of liquid that spreads onto a dry cell; less stays as a puddle.</summary>
    internal const int LiquidMinSpread = 8;

    private static readonly (int Dx, int Dz)[] Sides =
    {
        (1, 0), (0, 1), (-1, 0), (0, -1), (1, 1), (-1, 1), (-1, -1), (1, -1),
    };

    private readonly World _world;
    private CellSet _awake = new();
    private CellSet _processing = new();
    private readonly CellSet _received = new();
    /// <summary>For what a step asks, cell after cell. Only good within one: see <see cref="StepAll"/>.</summary>
    private ChunkCursor _cursor;
    private long _tick;

    public MaterialSim(World world)
    {
        _world = world;
        _cursor = new ChunkCursor(world);
        _world.ChangedNow += OnChanged;
        // A door or window opened, shut, put in or taken out: what was held back may move now.
        _world.Entities.BlockingChangedNow += Wake;
        _world.Reloaded += OnReloaded;
        _world.AttachState("materials", 2, SaveState, PrepareState);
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
        ActiveFront.Write(w, _awake.Keys());
        w.Write(Drained); // since version 2
    }

    /// <summary>
    /// The world was replaced by a load. Nothing is known about what rests, so everything
    /// holding fill is woken; a save that carries the awake set then replaces this guess.
    /// </summary>
    private void OnReloaded()
    {
        RestoredFromSave = false;
        _tick = 0;
        Drained = 0;
        _awake.Clear();
        _received.Clear();
        WakeAll();
    }

    private Action PrepareState(BinaryReader r, int version)
    {
        long tick = r.ReadInt64();
        long[] keys = ActiveFront.Read(r);
        long drained = version >= 2 ? r.ReadInt64() : 0;
        if (drained < 0) throw new InvalidDataException("The materials block is corrupt: a negative amount drained");
        return () =>
        {
            RestoredFromSave = true;
            Drained = drained;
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

    /// <summary>
    /// The sides of <see cref="Bounds"/> that are a wall for liquids: a sea that reaches to the edge of the world stays in it.
    /// None, the default, lets everything run off. Snow and sand slide off as ever, and what is outside is lost.
    /// Like <see cref="Bounds"/> it is not saved, and without them it does nothing.
    /// </summary>
    public WorldSides LiquidWalls { get; set; }

    private bool PastWall(Int3 c) => LiquidWalls != WorldSides.None && Bounds is { } b
        && (c.X < b.MinX && (LiquidWalls & WorldSides.West) != 0 || c.X > b.MaxX && (LiquidWalls & WorldSides.East) != 0
            || c.Z < b.MinZ && (LiquidWalls & WorldSides.North) != 0 || c.Z > b.MaxZ && (LiquidWalls & WorldSides.South) != 0);

    /// <summary>Those that keep the ground under them wet; null as long as there are none.</summary>
    internal LiquidSources? Sources;

    /// <summary>Number of cells that will be examined on the next step; 0 means everything has settled.</summary>
    public int AwakeCount => _awake.Count;

    /// <summary>Units of liquid the ground has taken up so far (<see cref="MaterialDef.Drain"/>).</summary>
    public long Drained { get; private set; }

    /// <summary>While it is true a change wakes nothing: whoever makes the changes wakes the cells where they can set something going.</summary>
    internal bool WakingHeld;

    private void OnChanged(Int3 c)
    {
        if (!WakingHeld) Wake(c);
    }

    /// <summary>Marks a cell and its six neighbours for examination.</summary>
    public void Wake(Int3 c) => _awake.AddAround(c);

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
        _world.BeginChange();
        try { StepAll(); }
        finally { _world.EndChange(); }
    }

    private void StepAll()
    {
        _tick++;
        (_processing, _awake) = (_awake, _processing);
        _awake.Clear();
        _received.Clear();

        // The world's chunks may have been replaced since the last step, but are not during one.
        _cursor.Forget();
        // Bottom-up, so that a falling column closes up instead of stretching.
        foreach (var run in _processing.InOrder())
        {
            // Most cells were only woken by a neighbour and hold nothing. What comes into one of them
            // meanwhile, also into a chunk that is not there yet, has to wait for the next step anyway.
            if (_world.ChunkAt(run.Place) is not { } chunk) continue;
            for (uint cells = run.Cells; cells != 0; cells &= cells - 1)
            {
                int i = (run.Row << Chunk.Bits) + BitOperations.TrailingZeroCount(cells);
                if (chunk.FillAmt[i] != 0) StepCell(World.CellAt(run.Place, i), chunk.FillMat[i], chunk.FillAmt[i]);
            }
        }
    }

    /// <summary>Is a cell in the simulated area? What comes out of it is lost.</summary>
    internal bool Keeps(Int3 c) => c.Y >= KillY && !(Bounds is { } area && (c.X < area.MinX || c.X > area.MaxX || c.Z < area.MinZ || c.Z > area.MaxZ));

    private void StepCell(Int3 c, ushort mat, int amount)
    {
        // Material that arrived this tick waits a tick, so nothing travels more than one cell at a time.
        if (_received.Contains(c)) return;

        if (!Keeps(c))
        {
            _world.SetFill(c, MaterialTable.Air, 0);
            return;
        }

        var def = _world.Materials[mat];
        // The part of a liquid that is frozen, the lid on a pond, stays where it is.
        int frozen = _world.Ice is { } ice ? ice.LidIn(c) : 0;
        if (TryFall(c, mat, amount, def, frozen)) return;
        if (def.Kind != MaterialKind.Liquid) Slide(c, mat, amount, def);
        else if (DrainAway(c, mat, amount, frozen) is var left && left > frozen) Spread(c, mat, left, frozen);
    }

    /// <summary>How many cells of snow or sand liquid is drawn down through to reach the ground.</summary>
    private const int DrainReach = 16;

    /// <summary>Lets the ground take its share of the liquid lying on it, but nothing of the <paramref name="frozen"/> part. Returns what is left.</summary>
    private int DrainAway(Int3 c, ushort mat, int amount, int frozen)
    {
        if (amount <= frozen) return amount;
        int rate = DrainUnder(c);
        if (rate == 0 || Sources != null && Sources.KeepsWet(c)) return amount;
        _awake.Add(c); // it goes on until the liquid is gone, even in steps that take nothing
        // Fractions are spread over the steps, and over the cells, so that a pond does not sink in jerks.
        long phase = _tick + c.X * 7L + c.Z * 13L;
        int taken = (int)Math.Min(amount - frozen, (phase * rate >> 5) - ((phase - 1) * rate >> 5));
        if (taken == 0) return amount;
        _world.SetFill(c, mat, (byte)(amount - taken));
        Drained += taken;
        return amount - taken;
    }

    /// <summary>What the ground takes that the cell's liquid lies on, directly or on grains lying on it.</summary>
    private int DrainUnder(Int3 c)
    {
        for (int depth = 0; depth <= DrainReach; depth++, c += Int3.Down)
        {
            if (_world.Ice?.SheetIn(c) > 0) return 0; // ice on the ground seals it
            ushort solid = _world.GetSolid(c);
            if (solid != MaterialTable.Air) return _world.Materials[solid].Drain; // a half block
            ushort floor = _world.GetFace(c, Axis.Y);
            if (_world.Materials.Closes(floor)) return _world.Materials[floor].Drain;
            if (_world.Blockers != null && _world.Entities.FaceBlocksMovement(c, Axis.Y)) return 0;
            var below = c + Int3.Down;
            if (_world.IsFullSolid(below)) return _world.Materials[_world.GetSolid(below)].Drain;
            if (!IsGrains(below)) return 0;
        }
        return 0;
    }

    // The same questions as the world answers, for the cells a step looks at one after the other.

    private (ushort Mat, byte Amt) Fill(Int3 c)
    {
        if (_cursor.Find(c) is not { } chunk) return (MaterialTable.Air, 0);
        int i = World.LocalIndex(c);
        return (chunk.FillMat[i], chunk.FillAmt[i]);
    }

    /// <summary>A full block, or a body that is passing (<see cref="World.ClaimedByMover"/>): fill neither enters it nor falls through it.</summary>
    private bool Solid(Int3 c) => FullSolid(c) || _world.ClaimedByMover(c);

    private bool FullSolid(Int3 c)
    {
        if (_cursor.Find(c) is not { } chunk) return false;
        int i = World.LocalIndex(c);
        return chunk.Solid[i] != MaterialTable.Air && chunk.Shape[i] == (byte)CellShape.Full;
    }

    /// <summary>Does such a fill in the cell rest on a thin floor, a half block in it or a shut hatch? Then it neither falls out nor is fallen through.</summary>
    private bool HasFloor(Int3 c, ushort mat)
    {
        int i = World.LocalIndex(c);
        if (_cursor.Find(c) is not { } chunk) return _world.Blockers != null && OnFace(null, i, new FaceRef(c, Axis.Y));
        if (chunk.Solid[i] != MaterialTable.Air) return chunk.Shape[i] != (byte)CellShape.Full;
        return _world.Materials.Holds(chunk.FaceY[i], mat) || _world.Blockers != null && OnFace(chunk, i, new FaceRef(c, Axis.Y));
    }

    /// <summary>Is a face shut by something on it? Few faces have anything on them at all.</summary>
    private bool OnFace(Chunk? chunk, int i, FaceRef face)
    {
        var store = _world.Entities;
        var there = chunk != null ? store.FacesIn(chunk) : store.FacesIn(World.ChunkOf(face.Cell));
        return there != null && (there.Row(face.Axis, i >> Chunk.Bits) >> (i & Chunk.Mask) & 1) != 0 && store.FaceShuts(face);
    }

    /// <summary><see cref="Walled"/> for two cells beside each other.</summary>
    private bool WalledOff(Int3 a, Int3 b, ushort mat)
    {
        var face = FaceRef.Between(a, b);
        var chunk = _cursor.Find(face.Cell);
        int i = World.LocalIndex(face.Cell);
        if (chunk != null && _world.Materials.Holds(chunk.Faces(face.Axis)[i], mat)) return true;
        return _world.Blockers != null && OnFace(chunk, i, face);
    }

    private bool TryFall(Int3 c, ushort mat, int amount, MaterialDef def, int frozen)
    {
        if (HasFloor(c, mat)) return false;
        var below = c + Int3.Down;
        if (Solid(below)) return false;

        var (belowMat, belowAmt) = Fill(below);
        if (belowAmt == 0 || belowMat == mat)
        {
            int moved = Math.Min(amount - frozen, Full - belowAmt);
            if (moved <= 0) return false;
            Move(c, below, mat, amount, belowAmt, moved);
            return true;
        }

        // Two materials, one above the other. A cell holds only one, so they cannot mix; what
        // happens is what leaves each of them lying on something (see the class remarks).
        var belowDef = _world.Materials[belowMat];
        // Ice carries what lies on it, liquid too, and what is itself frozen does not run through anything.
        if (belowDef.Rigid || frozen > 0 || _world.Ice is { } ice && ice.LidIn(below) >= IceSim.CarriesGrains) return false;
        if (def.Kind == MaterialKind.Granular && belowDef.Kind == MaterialKind.Liquid)
            return def.Floats ? MeltInto(c, below, mat, amount, def, belowMat, belowAmt, belowDef) : Sink(c, below, mat, amount, belowMat, belowAmt);

        if (def.Kind == MaterialKind.Liquid && belowDef.Kind == MaterialKind.Granular)
        {
            // Water on cold snow freezes into it.
            if (belowDef.Soak is { } soak && soak.Liquid == def.Name
                && _world.GetTemperatureUnits(below) < soak.BelowC * World.TemperatureScale
                && SoakInto(c, below, mat, amount, belowMat, belowAmt, soak))
                return true;
            // Otherwise, what is too shallow to flow runs down through the grains to wherever
            // it comes out. Deeper liquid flows over them as over ground; what that leaves
            // behind is shallow in its turn.
            if (amount >= LiquidMinSpread) return false;
            // On ground that takes up liquid it goes no further than there. Running on to the
            // nearest gap instead, the water of a whole thaw would stand in the first few gaps.
            if (DrainUnder(c) > 0)
            {
                _world.SetFill(c, MaterialTable.Air, 0);
                Drained += amount;
                return true;
            }
            return Seep(c, below, mat, amount);
        }
        return false;
    }

    /// <summary>
    /// Floating material lying on liquid stays there. If the liquid is what it melts into, and
    /// warmer than its melting point, whole quanta of it melt into the liquid as far as there
    /// is room: snow falling into a pond that is not freezing is gone at once, at the melt ratio.
    /// </summary>
    private bool MeltInto(Int3 c, Int3 below, ushort mat, int amount, MaterialDef def, ushort liquid, int belowAmt, MaterialDef liquidDef)
    {
        if (def.Melt is not { } melt || melt.Into != liquidDef.Name) return false;
        if (_world.GetTemperatureUnits(below) <= melt.Point * World.TemperatureScale) return false;
        int quanta = Math.Min(amount / melt.Units, (Full - belowAmt) / melt.Yield);
        if (quanta == 0) return false;
        _world.SetFill(below, liquid, (byte)(belowAmt + quanta * melt.Yield));
        _world.SetFill(c, mat, (byte)(amount - quanta * melt.Units));
        _received.Add(below);
        return true;
    }

    /// <summary>
    /// Material that sinks, lying on liquid. It goes down once there is at least as much of
    /// it as there is liquid in the cell below: then it stands on the bottom of that cell at
    /// least as high as the liquid stood, and the liquid is pushed out, to the sides through
    /// the grains if there is room there, or else on top. Less than that waits on the surface
    /// (and does not slide about meanwhile): under liquid it would need the liquid above it in
    /// the same cell, which a cell cannot hold. Always true: the cell is dealt with.
    /// </summary>
    private bool Sink(Int3 c, Int3 below, ushort mat, int amount, ushort liquid, int belowAmt)
    {
        if (amount < belowAmt) return true;
        _world.SetFill(below, mat, (byte)amount);
        _world.SetFill(c, liquid, (byte)belowAmt);
        _received.Add(below);
        _received.Add(c);
        // A full cell of it carries the liquid as the ground would. On less, the liquid would
        // hang in the air above the grains: out with it now, if it can get out.
        if (amount < Full) Seep(c, below, liquid, belowAmt);
        return true;
    }

    /// <summary>How many cells of grains a search for a way out looks at around where the liquid lies.</summary>
    private const int SeepSearch = 64;
    /// <summary>How far along the level under the liquid a way out is looked for beyond that, in each of the four directions.</summary>
    private const int SeepRun = 64;

    private readonly List<Int3> _seepQueue = new();
    private readonly HashSet<Int3> _seepSeen = new();

    /// <summary>
    /// Liquid lying on snow or sand runs through it: it moves, at once, to the nearest place
    /// below its own level where it comes out of the grains, either underneath them or
    /// beside them. It always ends lower than it started, so this comes to rest. False, with
    /// nothing changed, if there is no such place within reach: then the liquid stays on top,
    /// as in a hollow that is full.
    /// </summary>
    private bool Seep(Int3 c, Int3 grains, ushort liquid, int amount)
    {
        if (FindOutlet(c, grains, liquid) is not { } outlet) return false;
        int outletAmt = Fill(outlet).Amt;
        int moved = Math.Min(amount, Full - outletAmt);
        _world.SetFill(outlet, liquid, (byte)(outletAmt + moved));
        _world.SetFill(c, liquid, (byte)(amount - moved));
        _received.Add(outlet);
        return true;
    }

    private bool TakesLiquid(Int3 p, ushort liquid)
    {
        var (mat, amt) = Fill(p);
        return amt == 0 || (mat == liquid && amt < Full);
    }

    private bool IsGrains(Int3 p)
    {
        var (mat, amt) = Fill(p);
        return amt > 0 && _world.Materials[mat] is { Kind: MaterialKind.Granular, Rigid: false };
    }

    private Int3? FindOutlet(Int3 c, Int3 start, ushort liquid)
    {
        int rotation = Rotation(c);
        _seepQueue.Clear();
        _seepSeen.Clear();
        _seepQueue.Add(start);
        _seepSeen.Add(start);
        // Nearest first, through the grains: straight down where that is possible, else sideways.
        for (int head = 0; head < _seepQueue.Count && head < SeepSearch; head++)
        {
            var g = _seepQueue[head];
            var down = g + Int3.Down;
            if (!HasFloor(g, liquid) && !FullSolid(down))
            {
                if (TakesLiquid(down, liquid)) return down;
                if (IsGrains(down) && _seepSeen.Add(down)) _seepQueue.Add(down);
            }
            for (int k = 0; k < 4; k++)
            {
                var (dx, dz) = Sides[(k + rotation) & 3];
                var n = new Int3(g.X + dx, g.Y, g.Z + dz);
                if (PastWall(n) || !Open(g, n, liquid)) continue;
                if (TakesLiquid(n, liquid)) return n;
                if (IsGrains(n) && _seepSeen.Add(n)) _seepQueue.Add(n);
            }
        }
        if (_seepQueue.Count <= SeepSearch) return null; // every cell of the grains was looked at

        // A wide field: along the ground under the liquid, the nearest edge in a straight line.
        Int3? best = null;
        int bestDistance = int.MaxValue;
        for (int k = 0; k < 4; k++)
        {
            var (dx, dz) = Sides[(k + rotation) & 3];
            var g = start;
            for (int distance = 1; distance <= SeepRun && distance < bestDistance; distance++)
            {
                var n = new Int3(g.X + dx, g.Y, g.Z + dz);
                if (PastWall(n) || !Open(g, n, liquid)) break;
                if (TakesLiquid(n, liquid))
                {
                    best = n;
                    bestDistance = distance;
                    break;
                }
                if (!IsGrains(n)) break;
                g = n;
            }
        }
        return best;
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

    /// <summary>Is there something under the cell that a liquid could rest on?</summary>
    private bool Supported(Int3 c, ushort liquid)
    {
        if (HasFloor(c, liquid)) return true;
        var below = c + Int3.Down;
        if (Solid(below)) return true;
        // Liquid lies on snow or sand however deep it is, as it lies on the ground; and on
        // another liquid (oil on a pond) likewise, for it cannot fall into that either.
        var (belowMat, belowAmt) = Fill(below);
        return belowAmt == Full || (belowAmt > 0 && belowMat != liquid);
    }

    /// <summary>Can material pass sideways from one cell to a neighbour (orthogonal or diagonal)?</summary>
    private bool Open(Int3 c, Int3 n, ushort mat)
    {
        if (Solid(n)) return false;
        if (n.X == c.X || n.Z == c.Z) return !WalledOff(c, n, mat);

        // Diagonal: both ways around the corner must be clear.
        var viaX = new Int3(n.X, c.Y, c.Z);
        var viaZ = new Int3(c.X, c.Y, n.Z);
        return !Solid(viaX) && !Solid(viaZ)
            && !WalledOff(c, viaX, mat) && !WalledOff(viaX, n, mat)
            && !WalledOff(c, viaZ, mat) && !WalledOff(viaZ, n, mat);
    }

    /// <summary>A thin wall between two neighbouring cells, or a shut door or a window in the opening: fill does not pass.</summary>
    internal bool Walled(Int3 a, Int3 b, ushort mat) =>
        _world.HoldsBack(a, b, mat) || (_world.Blockers != null && _world.Entities.FaceShuts(FaceRef.Between(a, b)));

    /// <summary><see cref="Walled"/>, or a side of the world that is a wall for liquids (<see cref="LiquidWalls"/>).</summary>
    internal bool HoldsLiquid(Int3 a, Int3 b, ushort liquid) => PastWall(b) || Walled(a, b, liquid);

    /// <summary>A direction to start with that varies by cell and tick, so piles do not lean one way.</summary>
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
            var (nMat, nAmt) = Fill(n);
            if (nAmt > 0 && nMat != mat) continue;
            if (nAmt == Full) continue;

            // A ledge counts as level ground: a pile only spills over an edge once it is
            // steeper than the material holds, so roofs and platforms keep a layer.
            int level = nAmt;
            int holds = index < 4 ? def.Repose : def.Repose * 181 / 128; // × √2 for diagonals
            int excess = amount - level - holds;
            if (excess > bestExcess && Open(c, n, mat)) // the dear question last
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

    /// <summary>Liquid: even out with each orthogonal neighbour. The <paramref name="frozen"/> part of it stays.</summary>
    private void Spread(Int3 c, ushort mat, int amount, int frozen)
    {
        int rotation = Rotation(c);
        for (int k = 0; k < 4 && amount > frozen; k++)
        {
            var (dx, dz) = Sides[(k + rotation) & 3];
            var n = new Int3(c.X + dx, c.Y, c.Z + dz);
            var (nMat, nAmt) = Fill(n);
            if (nAmt > 0 && nMat != mat) continue;

            int diff = amount - nAmt;
            if (nAmt > 0 && diff < LiquidMinDiff) continue;
            if (PastWall(n) || !Open(c, n, mat)) continue; // only now: it is the dear question
            int moved;
            if (nAmt == 0 && !Supported(n, mat))
            {
                moved = amount - frozen; // over an edge: all of it runs off
            }
            else
            {
                if (nAmt == 0 ? amount < LiquidMinSpread : diff < LiquidMinDiff) continue;
                moved = Math.Min(diff / 2, amount - frozen);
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
    /// (and freezes into it or runs through it from there), snow on a pond (where it floats,
    /// or melts if the pond is warm), sand on a pond (where it sinks once enough has gathered).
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
        if (LandingOf(x, z, fromY, maxY, mat, amount) is not { } landing) return false;
        int landAmt = _world.GetFill(landing).Amt;
        if (amount <= Full - landAmt) _world.SetFill(landing, mat, (byte)(landAmt + amount));
        else _world.InOneGo(() =>
        {
            int left = amount;
            for (var t = landing; left > 0; t += Int3.Up)
            {
                int tAmt = _world.GetFill(t).Amt;
                int fits = Math.Min(left, Full - tAmt);
                if (fits > 0) _world.SetFill(t, mat, (byte)(tAmt + fits));
                left -= fits;
            }
        });
        return true;
    }

    /// <summary>
    /// The cell material dropped into a column would come to lie in, the lowest one if it takes
    /// several; null if <see cref="Deposit(int, int, int, ushort, int)"/> would refuse it. Changes nothing.
    /// </summary>
    public Int3? LandingOf(int x, int z, int fromY, ushort mat, int amount) => LandingOf(x, z, fromY, int.MaxValue, mat, amount);

    /// <summary><see cref="Solid"/>, asked at any time.</summary>
    private bool SolidNow(Int3 c) => _world.IsFullSolid(c) || _world.ClaimedByMover(c);

    private Int3? LandingOf(int x, int z, int fromY, int maxY, ushort mat, int amount)
    {
        for (int y = fromY; y >= KillY; y--)
        {
            var c = new Int3(x, y, z);
            Int3 target;
            if (SolidNow(c)) target = c + Int3.Up;
            else
            {
                var (cellMat, cellAmt) = _world.GetFill(c);
                if (cellAmt == Full || (cellAmt > 0 && cellMat != mat)) target = c + Int3.Up;
                else if (cellAmt > 0 || _world.HoldsFillUp(c, mat)) target = c;
                else continue;
            }
            if (target.Y > fromY) return null;

            // Only if all of it fits.
            int room = 0, cells = 0;
            for (var t = target; room < amount; t += Int3.Up, cells++)
            {
                if (t.Y > maxY || SolidNow(t) || (cells > 0 && _world.HoldsFillUp(t, mat))) return null;
                var (tMat, tAmt) = _world.GetFill(t);
                if (tAmt > 0 && tMat != mat) return null;
                room += Full - tAmt;
            }
            return target;
        }
        return null;
    }
}
