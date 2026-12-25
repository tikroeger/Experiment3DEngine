using System.Numerics;

namespace Sim;

/// <summary>
/// Draws snow, sand and water as one soft surface. Every column of fill or bare
/// ground is a height sample; the surface is the smooth spline through the
/// samples, so it has the same height and the same normal on both sides of every
/// cell and chunk border. Where two neighbouring columns differ too much to be one
/// slope, or a wall stands between them, the surface splits into an upper and a
/// lower edge joined by a cut face, and the corners of the cut are rounded off.
/// All values at a corner or edge depend only on the columns meeting there, never
/// on which cell is being drawn: that is what keeps the surface free of cracks.
///
/// Liquids and grains are two surfaces of their own. To snow and sand the surface of a liquid is ground: they taper out over
/// it as they do over grass, so a shore is a slope and not a cliff. Liquids stay level and end under the grains beside them.
/// </summary>
internal sealed class FillMesher
{
    /// <summary>Quads per cell side.</summary>
    public const int Steps = 4;

    /// <summary>
    /// Height differences up to the first value are one slope, from the second on a cut.
    /// Settled snow drops by at most 1.33 m between neighbouring columns (its repose in
    /// each of two cells), so on open ground it always stays one surface.
    /// </summary>
    private const float SlopeLimit = 1.4f, CutLimit = 1.9f;
    /// <summary>How far the corner of a cut moves to round it; 0.25 turns a diagonal staircase into a straight line.</summary>
    private const float CornerRounding = 0.25f;
    /// <summary>Tapered edges dip this far below the ground, so the outline is where the two surfaces cross.</summary>
    private const float Sink = 0.03f;
    /// <summary>
    /// How far up and down from a cell its neighbouring columns are searched for a surface.
    /// What lies on the highest cell of that search counts too, so the mesh depends on one cell more upwards.
    /// </summary>
    public const int ReachUp = 2, ReachDown = 6;
    /// <summary>Fill from which on a cell holds up more of the same material above it.</summary>
    public const int EnoughToCarry = 192;
    /// <summary>What floats less than this many metres below the top of a pile is drawn right on what carries it, see <see cref="Gap"/>.</summary>
    public const int GapReach = 4;
    /// <summary>How far the surface hangs down along the border of its chunk, if asked for.</summary>
    private const float SkirtDepth = 0.25f;
    /// <summary>
    /// Under a floor, a slab or a block the surface stays this far below the top of its cell: in the middle of the thickness of
    /// a floor, which is where the plane of its top and the surface of a full cell would fight over every pixel.
    /// </summary>
    public const float LidGap = ChunkMesher.FloorThickness / 2;
    /// <summary>Horizontal distance over which a cell influences the surface.</summary>
    public const int ReachSide = 3;

    /// <summary>Columns looked at beyond each side of the chunk.</summary>
    public const int Margin = 4;
    private const int Span = Chunk.Size + 2 * Margin, Corners = Chunk.Size + 1;

    /// <summary>The surface one column offers near the current level.</summary>
    private struct Column
    {
        public float Height, Base, Cavity;
        public ushort Mat;
        /// <summary>False if there is no ground within reach.</summary>
        public bool Valid;
        public bool HasFill, Liquid;
        /// <summary>For wet snow, see <see cref="IsFilm"/>: the liquid, and its share in the colour. Such a column counts as snow.</summary>
        public ushort Film;
        public float Wet;
        /// <summary>A block sliced by the cut. Nothing is drawn on top of it, so no surface may lean onto it.</summary>
        public bool Sliced;
        /// <summary>In the surface of liquids: there are grains here, which have a surface of their own.</summary>
        public bool Grains;
        /// <summary>In the surface of grains: this ground is the surface of a liquid, which is never quite level.</summary>
        public bool Afloat;
        /// <summary>For a dusting of grains on a liquid, see <see cref="IsDust"/>: the liquid, and the share of the grains in its colour.</summary>
        public ushort Under;
        public float Dust;
        /// <summary>Grains that lie on a liquid, however thick.</summary>
        public bool Floats;
        /// <summary>In the surface of grains: is there liquid here, bare or with no more than a dusting on it?</summary>
        public readonly bool Watery => Afloat || Dust > 0f;
        public bool Known, CavityKnown, SqueezeKnown;
        public float Squeeze;
        /// <summary>On a staircase: how much the ground rises from the middle of the cell to its edge in either direction.</summary>
        public float RiseX, RiseZ;
        /// <summary>How much lower than the flat top of a step the column is drawn because of the treads.</summary>
        public float Drop;
        /// <summary>How far above the ground a layer on stairs starts at the least, so that it covers the edges of the treads.</summary>
        public float Cover;
        /// <summary>Does another step follow at the upper end? Otherwise there is a landing, which is level.</summary>
        public bool GoesOn;
        public bool OnStairs;
        public float Depth;
        /// <summary>
        /// Does a step count as cleared? 1 on bare ground and with a mere trace of fill on it, 0 from a few centimetres on. It
        /// changes quickly: in between only the edges of the treads look out of the snow.
        /// </summary>
        public readonly float Clear => Math.Clamp((0.025f - Depth) / 0.01f, 0f, 1f);
        /// <summary>The height without regard to treads.</summary>
        public readonly float Flat => Height + Drop;

        public static Column Bare(float height) => new() { Valid = true, Height = height, Base = height };

        public readonly float RiseTo(int dx, int dz) => dx * RiseX + dz * RiseZ;

        /// <summary>Turns a column on stairs into what it is at one of its edges or corners: higher or lower than in the middle.</summary>
        public void Toward(int dx, int dz)
        {
            float rise = RiseTo(dx, dz);
            Base += rise;
            bool landing = HasFill && rise > 0f && !GoesOn;
            if (landing) Cover = 0f; // the layer is as high there already
            else Height += rise;
        }
    }

    /// <summary>Colour of a thick and of a thin layer of a material, or of a mixture of several.</summary>
    private readonly record struct Tint(Vector3 Full, Vector3 Shallow);

    /// <summary>A spline control point.</summary>
    private struct Node
    {
        /// <summary>Average over the fill that went into this point, so that snow fades into sand; unset without fill.</summary>
        public Tint Tint;
        public float X, Y, Z, Depth, Cavity;
        /// <summary>Share of fill, as opposed to bare ground, that went into this point.</summary>
        public float Fill;
    }

    /// <summary>A grid corner as seen from each of the four columns around it, in the order of <see cref="Around"/>.</summary>
    private struct Corner
    {
        public Node N0, N1, N2, N3;
        public bool Known;
        public readonly Node this[int q] => q switch { 0 => N0, 1 => N1, 2 => N2, _ => N3 };
    }

    /// <summary>The columns around a grid corner, going round it.</summary>
    private static readonly (int X, int Z)[] Around = { (-1, -1), (0, -1), (0, 0), (-1, 0) };

    // What is being drawn. The rest is working memory, some 300 KB, which is kept from one chunk to the next.
    private World world = null!;
    private bool skirts, wholeFaces;
    private MeshData mesh = null!;
    private Cutaway cut;
    private int baseX, baseZ;
    /// <summary>The chunk being drawn and all its neighbours: every cell the surface depends on is in one of them.</summary>
    private readonly Chunk?[] _near = new Chunk?[27];
    private Int3 _nearMin;

    /// <summary>Turns to a chunk. <see cref="Release"/> has to follow when it is done.</summary>
    /// <param name="wholeFaces">Draw level surfaces as few large faces. They cover exactly what the small ones would.</param>
    public void Begin(World world, MeshData mesh, in Cutaway cut, Int3 chunk, bool skirts, bool wholeFaces)
    {
        this.skirts = skirts;
        this.wholeFaces = wholeFaces;
        this.world = world;
        this.mesh = mesh;
        this.cut = cut;
        if (_tints.Length < world.Materials.Count) _tints = new Tint?[world.Materials.Count];
        else Array.Clear(_tints);
        baseX = chunk.X << Chunk.Bits;
        baseZ = chunk.Z << Chunk.Bits;
        _nearMin = new Int3(chunk.X - 1, chunk.Y - 1, chunk.Z - 1);
        _slabs = false;
        for (int i = 0; i < 27; i++)
        {
            _near[i] = world.Chunks.GetValueOrDefault(new Int3(_nearMin.X + i % 3, _nearMin.Y + i / 9, _nearMin.Z + i / 3 % 3));
            _slabs |= _near[i] != null && _near[i]!.Shape.AsSpan().Contains((byte)CellShape.Slab);
        }
        Array.Clear(_wallRows);
        for (int row = 0; row < Rows; row++)
        {
            _fillRows[row] = false;
            for (int i = 0; i < 9 && !_fillRows[row]; i++)
                _fillRows[row] = _near[i + (row >> Chunk.Bits) * 9] is { } c && c.FillAmt.AsSpan((row & Chunk.Mask) * RowCells, RowCells).ContainsAnyExcept((byte)0);
        }
    }

    /// <summary>Lets go of the world. The working memory stays, clean.</summary>
    public void Release()
    {
        Clean();
        (world, mesh, cut) = (null!, null!, default);
        Array.Clear(_near);
    }

    /// <summary>Levels of cells in the chunk and those above and below it, and cells of one chunk on a level.</summary>
    private const int Rows = 3 * Chunk.Size, RowCells = Chunk.Size * Chunk.Size;
    /// <summary>Is there any fill on a level, in the chunk or around it?</summary>
    private readonly bool[] _fillRows = new bool[Rows];
    /// <summary>The same for thin walls: 0 not looked yet, 1 none, 2 some.</summary>
    private readonly byte[] _wallRows = new byte[Rows];

    /// <summary>Can anything be drawn on a level? Not without fill where <see cref="FindColumn"/> looks for it.</summary>
    public bool AnyNear(int y)
    {
        int row = y - (_nearMin.Y << Chunk.Bits);
        for (int k = row - ReachDown; k <= row + ReachUp; k++)
            if (_fillRows[k]) return true;
        return false;
    }

    private bool WallsAt(int y)
    {
        int row = y - (_nearMin.Y << Chunk.Bits);
        ref byte known = ref _wallRows[row];
        if (known != 0) return known == 2;
        known = 1;
        for (int i = 0; i < 9; i++)
            if (_near[i + (row >> Chunk.Bits) * 9] is { } c
                && (c.FaceX.AsSpan((row & Chunk.Mask) * RowCells, RowCells).ContainsAnyExcept(MaterialTable.Air)
                    || c.FaceZ.AsSpan((row & Chunk.Mask) * RowCells, RowCells).ContainsAnyExcept(MaterialTable.Air))) known = 2;
        return known == 2;
    }

    /// <summary>As <see cref="World.WallBetween"/>.</summary>
    private bool WallBetween(int ax, int az, int bx, int bz, int y)
    {
        if (!WallsAt(y)) return false;
        var p = new Int3(Math.Max(ax, bx), y, Math.Max(az, bz));
        return ChunkAt(p, out int i) is { } c && (ax != bx ? c.FaceX[i] : c.FaceZ[i]) != MaterialTable.Air;
    }

    /// <summary>Is there any half block around? Without one there are no stairs to look for.</summary>
    private bool _slabs;
    private Tint?[] _tints = Array.Empty<Tint?>();
    /// <summary>What there is in each column.</summary>
    private readonly Column[] _found = new Column[Span * Span];
    /// <summary>The columns and corners of the surface being drawn, and those of the other one.</summary>
    private Column[] _columns = Array.Empty<Column>(), _otherColumns = Array.Empty<Column>();
    private Corner[] _corners = Array.Empty<Corner>(), _otherCorners = Array.Empty<Corner>();
    private bool _liquids, _bothUsed;
    private readonly Node[] _net = new Node[9];
    private readonly int[] _grid = new int[(Steps + 1) * (Steps + 1)];
    private readonly float[] _gridY = new float[(Steps + 1) * (Steps + 1)];
    private int _y;
    private bool _used, _cornersUsed;

    /// <summary>Starts a new level of cells.</summary>
    public void BeginLayer(int y)
    {
        Clean();
        _y = y;
    }

    private void Clean()
    {
        if (!_used) return;
        Array.Clear(_found);
        Array.Clear(_columns);
        if (_flatsUsed) Array.Clear(_flats);
        if (_cornersUsed) Array.Clear(_corners);
        if (_bothUsed)
        {
            Array.Clear(_otherColumns);
            Array.Clear(_otherCorners);
        }
        _used = _bothUsed = _cornersUsed = _flatsUsed = false;
    }

    /// <summary>Turns to the surface of the liquids or to that of the grains.</summary>
    private void Turn(bool liquids)
    {
        if (liquids != _liquids)
        {
            _liquids = liquids;
            _bothUsed = true;
            (_columns, _otherColumns) = (_otherColumns, _columns);
            (_corners, _otherCorners) = (_otherCorners, _corners);
        }
        // Most chunks hold no fill, and most others have only one of the two surfaces.
        if (_columns.Length > 0) return;
        _columns = new Column[Span * Span];
        _corners = new Corner[Corners * Corners];
    }

    // ---- cells ----

    /// <summary>Draws the surface of a cell holding fill, unless more fill lies on top of it.</summary>
    public void EmitFill(Int3 p)
    {
        if (ContinuesInto(p + Int3.Up) || IsFalling(p)) return;
        bool liquid = Found(p.X, p.Z).Liquid;
        if (IsDustedDitch(p.X, p.Z))
        {
            // The water, tinted by what lies on it. The surface of the grains is pulled down under it.
            Turn(true);
            EmitPatch(p, apron: false);
        }
        Turn(liquid);
        if (wholeFaces && IsFlat(p.X, p.Z))
        {
            _toDraw[p.X - baseX + (p.Z - baseZ) * Chunk.Size] = true;
            _anyToDraw = true;
            return;
        }
        EmitPatch(p, apron: false);
        if (!liquid || !Near(p, liquids: false)) return;
        Turn(false);
        EmitPatch(p, apron: true);
    }

    /// <summary>Is there fill of one of the two surfaces in a neighbouring column?</summary>
    private bool Near(Int3 p, bool liquids)
    {
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
            if ((dx != 0 || dz != 0) && Found(p.X + dx, p.Z + dz) is { HasFill: true } c && (c.Liquid == liquids || c.Dust > 0f)) return true;
        return false;
    }

    /// <summary>
    /// For a cell without fill: the thin edge of a neighbouring surface, tapering out
    /// across this cell. It keeps the outline of a snow field from following the cell borders.
    /// </summary>
    public void EmitApron(Int3 p)
    {
        // Only where the ground is in this very cell; otherwise a lower cell takes care of it.
        if (!IsSlab(p) && FloorOf(p) == MaterialTable.Air && !IsFullSolid(p + Int3.Down)) return;

        foreach (bool liquids in Surfaces)
        {
            if (!Near(p, liquids)) continue;
            Turn(liquids);
            EmitPatch(p, apron: true);
        }
    }

    private static readonly bool[] Surfaces = { false, true };

    private void EmitPatch(Int3 p, bool apron)
    {
        var own = At(p.X, p.Z);
        float cavity = CavityAt(p.X, p.Z);
        ushort matId = own.Mat;

        // Control points: corners shared by four columns, edge middles by two, and the column itself.
        _net[0] = CornerAt(p.X, p.Z)[2];
        _net[2] = CornerAt(p.X + 1, p.Z)[3];
        _net[6] = CornerAt(p.X, p.Z + 1)[1];
        _net[8] = CornerAt(p.X + 1, p.Z + 1)[0];
        _net[1] = Middle(p.X, p.Z, 0, -1);
        _net[7] = Middle(p.X, p.Z, 0, 1);
        _net[3] = Middle(p.X, p.Z, -1, 0);
        _net[5] = Middle(p.X, p.Z, 1, 0);
        var (banksX, banksZ) = Banks(p.X, p.Z);
        float squeeze = Squeeze(p.X, p.Z);
        FindLimits(p);
        // Between banks the edge of the grains is pulled far down, but no farther than needed to stay under the water.
        // Cells that share a side have to agree on that.
        bool limited = own.Watery && Math.Max(squeeze, Math.Max(Math.Max(Squeeze(p.X - 1, p.Z), Squeeze(p.X + 1, p.Z)), Math.Max(Squeeze(p.X, p.Z - 1), Squeeze(p.X, p.Z + 1)))) > 0f;
        float lowest = limited ? Lowest(p.X, p.Z) : 0f;
        float left = limited ? Math.Min(lowest, Lowest(p.X - 1, p.Z)) : 0f, right = limited ? Math.Min(lowest, Lowest(p.X + 1, p.Z)) : 0f;
        float back = limited ? Math.Min(lowest, Lowest(p.X, p.Z - 1)) : 0f, front = limited ? Math.Min(lowest, Lowest(p.X, p.Z + 1)) : 0f;
        _net[4] = new Node
        {
            X = p.X + 0.5f, Z = p.Z + 0.5f, Cavity = cavity, Depth = own.Depth,
            Y = (apron ? own.Height - Sink : own.Height) - (banksX + banksZ + Math.Min(banksX, banksZ)) * own.Clear - squeeze,
            Fill = apron ? 0f : 1f, Tint = apron ? default : TintOf(own),
        };

        if (apron)
        {
            float share = 0f;
            foreach (var node in _net) share = Math.Max(share, node.Fill);
            if (share < 0.01f) return;
            matId = NeighbourMaterial(p);
        }
        bool liquid = world.Materials[matId].Kind == MaterialKind.Liquid;
        // Points without fill have no say in the colour: neighbouring cells could not agree on theirs.
        Tint? first = null;
        bool mixed = false;
        foreach (ref var node in _net.AsSpan())
        {
            if (node.Fill <= 0f) continue;
            first ??= node.Tint;
            mixed |= node.Tint != first;
        }
        var tint = first ?? TintOf(matId);
        foreach (ref var node in _net.AsSpan())
            if (node.Fill <= 0f) node.Tint = tint;

        const int n = Steps + 1;
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
        {
            float u = i / (float)Steps, v = j / (float)Steps;
            Evaluate(i, j, out var at, out float nx, out float ny, out float nz);
            // The corners themselves are never pulled.
            if (limited && (i is not (0 or Steps) || j is not (0 or Steps))) at.Y = Math.Max(at.Y, i == 0 ? left : i == Steps ? right : j == 0 ? back : j == Steps ? front : lowest);
            if (_covered)
            {
                float limit = LimitAt(i, j);
                // An edge tapering out stays below the liquid it lies on, here as elsewhere.
                if (apron && i is not (0 or Steps) && j is not (0 or Steps)) limit -= Sink;
                at.Y = Math.Min(at.Y, limit);
            }
            var c = SurfaceColour(mixed ? TintAt(u, v) : tint, liquid, at.Depth, at.Cavity, ny);
            _gridY[i + j * n] = at.Y;
            _grid[i + j * n] = Vertex(at.X, at.Y, at.Z, nx, ny, nz, c);
        }

        for (int j = 0; j < Steps; j++)
        for (int i = 0; i < Steps; i++)
        {
            int a = i + j * n, b = a + n, c = b + 1, d = a + 1;
            // Split each quad along the flatter diagonal.
            bool rising = MathF.Abs(_gridY[a] - _gridY[c]) <= MathF.Abs(_gridY[b] - _gridY[d]);
            // But where two edges in the plane of a floor meet, not so that a triangle lies between them in that plane.
            if ((i is 0 or Steps - 1) && (j is 0 or Steps - 1))
            {
                bool outward = i == j;
                int corner = outward ? (i == 0 ? a : c) : i == 0 ? b : d;
                float one = _gridY[outward ? b : a], two = _gridY[outward ? d : c];
                if ((apron || _covered || _gridY[corner] < own.Base + 1e-3f) && MathF.Abs(one - _gridY[corner]) < 1e-3f && MathF.Abs(two - _gridY[corner]) < 1e-3f) rising = outward;
            }
            if (rising)
            {
                Face(a, b, c);
                Face(a, c, d);
            }
            else
            {
                Face(a, b, d);
                Face(b, c, d);
            }
        }

        void Skirt(int start, int step)
        {
            if (!skirts) return;
            int before = -1;
            for (int i = 0; i < n; i++)
            {
                int top = _grid[start + i * step], at = 3 * top;
                // Not through the floor it lies on.
                float y = mesh.Positions[at + 1], hem = Math.Min(y, Math.Max(y - SkirtDepth, own.Base - Math.Abs(own.RiseX + own.RiseZ) - Sink));
                int low = Vertex(mesh.Positions[at], hem, mesh.Positions[at + 2],
                    mesh.Normals[at], mesh.Normals[at + 1], mesh.Normals[at + 2], new(mesh.Colors[at], mesh.Colors[at + 1], mesh.Colors[at + 2]));
                if (i > 0)
                {
                    int left = _grid[start + (i - 1) * step];
                    mesh.Indices.Add(left); mesh.Indices.Add(top); mesh.Indices.Add(low);
                    mesh.Indices.Add(left); mesh.Indices.Add(low); mesh.Indices.Add(before);
                }
                before = low;
            }
        }

        // Edges from left to right as seen from outside. A cut face closes the border of the chunk by itself.
        if (!CutFace(p, own, liquid, 1, 0, _net[8], _net[5], _net[2]) && (p.X & Chunk.Mask) == Chunk.Mask) Skirt(n * n - 1, -n);
        if (!CutFace(p, own, liquid, -1, 0, _net[0], _net[3], _net[6]) && (p.X & Chunk.Mask) == 0) Skirt(0, n);
        if (!CutFace(p, own, liquid, 0, 1, _net[6], _net[7], _net[8]) && (p.Z & Chunk.Mask) == Chunk.Mask) Skirt(n * (n - 1), 1);
        if (!CutFace(p, own, liquid, 0, -1, _net[2], _net[1], _net[0]) && (p.Z & Chunk.Mask) == 0) Skirt(n - 1, -1);

        void Face(int a, int b, int c)
        {
            // The part of a tapered edge that is below the ground. The surface of a liquid is not flat, so there it all stays.
            if (apron && !own.Afloat && _gridY[a] < Ground(a) && _gridY[b] < Ground(b) && _gridY[c] < Ground(c)) return;
            // Corners are counter-clockwise from above; front faces are clockwise.
            mesh.Indices.Add(_grid[a]); mesh.Indices.Add(_grid[c]); mesh.Indices.Add(_grid[b]);
        }

        float Ground(int at) => own.Height + own.RiseX * (at % n * 2f / Steps - 1f) + own.RiseZ * (at / n * 2f / Steps - 1f);
    }

    /// <summary>
    /// The face between this cell's edge and the lower edge of the neighbouring surface,
    /// given the edge's control points from left to right as seen from outside. False if the two surfaces meet.
    /// </summary>
    private bool CutFace(Int3 p, in Column own, bool liquid, int dx, int dz, in Node a, in Node m, in Node b)
    {
        int nx = p.X + dx, nz = p.Z + dz;
        var other = At(nx, nz);
        Node oa, om, ob;
        if (other.Valid)
        {
            (oa, ob) = (dx, dz) switch
            {
                (1, 0) => (CornerAt(p.X + 1, p.Z + 1)[1], CornerAt(p.X + 1, p.Z)[2]),
                (-1, 0) => (CornerAt(p.X, p.Z)[3], CornerAt(p.X, p.Z + 1)[0]),
                (0, 1) => (CornerAt(p.X, p.Z + 1)[2], CornerAt(p.X + 1, p.Z + 1)[3]),
                _ => (CornerAt(p.X + 1, p.Z)[0], CornerAt(p.X, p.Z)[1]),
            };
            om = Middle(nx, nz, -dx, -dz);
        }
        else
        {
            oa = om = ob = new Node { Y = float.NegativeInfinity };
        }
        if (a.Y - oa.Y < 1e-5f && m.Y - om.Y < 1e-5f && b.Y - ob.Y < 1e-5f) return false;

        // Over the rounded edge of a block the face hangs down a little, so no gap shows under it.
        float hang = 0f;
        var block = new Int3(p.X, (int)MathF.Round(own.Base) - 1, p.Z);
        if (IsFullSolid(block) && own.Base == MathF.Round(own.Base) && !ChunkMesher.SlicedBeside(world, cut, block)) hang = ChunkMesher.Bevel;

        // Above a sliced block there is no surface to meet: the face goes down as far as the layer.
        bool openSlice = LeansOnSlice(other, own);
        // Along the side of a staircase the ground slopes; the edge runs from left to right as seen from outside.
        // The stone of the treads stands up to half a tread above that slope and gets covered from outside.
        float shift = own.RiseTo(dx, dz) == 0f && own.RiseX + own.RiseZ != 0f ? 0.006f : 0f;
        float leftBase = own.Base + own.RiseTo(dx - dz, dz + dx), rightBase = own.Base + own.RiseTo(dx + dz, dz - dx);

        int previous = -1;
        for (int i = 0; i <= Steps; i++)
        {
            float t = i / (float)Steps, s = 1 - t;
            float wa = s * s, wm = 2 * s * t, wb = t * t;
            float x = wa * a.X + wm * m.X + wb * b.X, z = wa * a.Z + wm * m.Z + wb * b.Z;
            float top = wa * a.Y + wm * m.Y + wb * b.Y;
            if (_covered)
                top = Math.Min(top, (dx, dz) switch
                {
                    (1, 0) => LimitAt(Steps, Steps - i), (-1, 0) => LimitAt(0, i), (0, 1) => LimitAt(i, Steps), _ => LimitAt(Steps - i, 0),
                });
            float low = other.Valid && !openSlice ? wa * oa.Y + wm * om.Y + wb * ob.Y : float.NegativeInfinity;
            // Not where the layer has thinned out to nothing: there the ground itself is in view.
            float ground = leftBase + (rightBase - leftBase) * t;
            float bottom = ground - hang * Math.Clamp((top - ground) / 0.05f, 0f, 1f);
            low = Math.Min(top, Math.Max(low, bottom));

            // Outward normal: across the direction of the edge.
            float tx = s * (m.X - a.X) + t * (b.X - m.X), tz = s * (m.Z - a.Z) + t * (b.Z - m.Z);
            float len = MathF.Max(1e-6f, MathF.Sqrt(tx * tx + tz * tz));
            float ox = -tz / len, oz = tx / len;

            // The upper rim is lit partly from above, which makes the edge look soft. A cut
            // that is only just opening looks like the surface around it.
            float open = Math.Clamp((top - low) / 0.4f, 0f, 1f);
            float lift = 0.8f + (1f - open) * 4f, scale = 1f / MathF.Sqrt(1f + lift * lift);
            float footLift = (1f - open) * 4f, footScale = 1f / MathF.Sqrt(1f + footLift * footLift);
            float depth = wa * a.Depth + wm * m.Depth + wb * b.Depth, cavity = wa * a.Cavity + wm * m.Cavity + wb * b.Cavity;
            var tint = a.Tint == m.Tint && m.Tint == b.Tint ? m.Tint : new Tint(
                wa * a.Tint.Full + wm * m.Tint.Full + wb * b.Tint.Full,
                wa * a.Tint.Shallow + wm * m.Tint.Shallow + wb * b.Tint.Shallow);
            var deep = CutColour(tint);
            var rim = Vector3.Lerp(SurfaceColour(tint, liquid, depth, cavity, 1f), deep, 0.35f * open);
            var foot = Vector3.Lerp(rim, deep, open);
            x += dx * shift;
            z += dz * shift;
            int v = Vertex(x, top, z, ox * scale, lift * scale, oz * scale, rim);
            Vertex(x, low, z, ox * footScale, footLift * footScale, oz * footScale, foot);
            if (previous >= 0)
            {
                mesh.Indices.Add(previous); mesh.Indices.Add(v); mesh.Indices.Add(v + 1);
                mesh.Indices.Add(previous); mesh.Indices.Add(v + 1); mesh.Indices.Add(previous + 1);
            }
            previous = v;
        }
        return true;
    }

    // ---- level surfaces ----

    /// <summary>For the cells of the chunk and those right around it: 0 not known yet, 1 not flat, 2 flat. See <see cref="IsFlat"/>.</summary>
    private readonly byte[] _flats = new byte[(Chunk.Size + 2) * (Chunk.Size + 2)];
    /// <summary>The flat cells of the chunk that are still to be drawn.</summary>
    private readonly bool[] _toDraw = new bool[RowCells];
    private bool _flatsUsed, _anyToDraw;

    /// <summary>
    /// Is the surface of this cell a level square of one colour? So it is if the columns around it are all alike with nothing
    /// between them: then all control points are at one height. The answer is the same whichever chunk asks.
    /// </summary>
    private bool IsFlat(int x, int z)
    {
        ref byte known = ref _flats[x - baseX + 1 + (z - baseZ + 1) * (Chunk.Size + 2)];
        if (known == 0)
        {
            _flatsUsed = true;
            known = FindFlat(new Int3(x, _y, z)) ? (byte)2 : (byte)1;
        }
        return known == 2;
    }

    private bool FindFlat(Int3 p)
    {
        if (FillOf(p) == 0 || cut.IsHidden(p) || ContinuesInto(p + Int3.Up) || IsFalling(p)) return false;
        ref var own = ref Found(p.X, p.Z);
        if (own.Liquid != _liquids || own.OnStairs || own.Wet > 0f || own.Depth < 0f) return false;
        // Liquids from some depth on have one colour, whatever the ground is like.
        bool deep = own.Liquid && own.Depth >= FullColourDepth;
        int at = p.X - baseX + Margin + (p.Z - baseZ + Margin) * Span;
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            if (dx == 0 && dz == 0) continue;
            ref var c = ref _found[at + dx + dz * Span];
            if (!c.Known) Found(p.X + dx, p.Z + dz);
            if (!c.HasFill || c.Mat != own.Mat || c.Height != own.Height || c.OnStairs || c.Wet > 0f) return false;
            if (deep ? c.Depth < FullColourDepth : c.Depth != own.Depth) return false;
        }
        int y = (int)MathF.Floor(own.Height + 1e-3f);
        if (WallsAt(y))
            for (int d = -1; d <= 1; d++)
                if (WallBetween(p.X - 1, p.Z + d, p.X, p.Z + d, y) || WallBetween(p.X, p.Z + d, p.X + 1, p.Z + d, y)
                    || WallBetween(p.X + d, p.Z - 1, p.X + d, p.Z, y) || WallBetween(p.X + d, p.Z, p.X + d, p.Z + 1, y)) return false;
        if (!own.Liquid)
        {
            float cavity = CavityAt(p.X, p.Z);
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
                if (CavityAt(p.X + dx, p.Z + dz) != cavity) return false;
        }
        if (own.Height > _y + 1 - LidGap)
        {
            FindLimits(p);
            if (_covered && Array.IndexOf(_open, true) >= 0) return false;
        }
        return true;
    }

    /// <summary>
    /// Draws the flat cells of the level as rectangles, as large as they go. Along the border of a rectangle there is a point
    /// wherever a cell next to it has one, so the surface has no more cracks than one of small faces.
    /// </summary>
    public void EndLayer()
    {
        if (!_anyToDraw) return;
        _anyToDraw = false;
        for (int z = 0; z < Chunk.Size; z++)
        for (int x = 0; x < Chunk.Size; x++)
        {
            if (!_toDraw[x + z * Chunk.Size]) continue;
            // Cells beside each other that are flat have the same height and colour, or they would not be flat.
            int endX = x + 1, endZ = z + 1;
            while (endX < Chunk.Size && _toDraw[endX + z * Chunk.Size]) endX++;
            while (endZ < Chunk.Size && !_toDraw.AsSpan(x + endZ * Chunk.Size, endX - x).Contains(false)) endZ++;
            for (int k = z; k < endZ; k++) _toDraw.AsSpan(x + k * Chunk.Size, endX - x).Clear();
            EmitFlat(baseX + x, baseZ + z, baseX + endX, baseZ + endZ);
        }
    }

    private void EmitFlat(int x0, int z0, int x1, int z1)
    {
        var own = Found(x0, z0);
        Turn(own.Liquid);
        float y = own.Height;
        if (y > _y + 1 - LidGap && IsCovered(new Int3(x0, _y, z0))) y = _y + 1 - LidGap;
        var colour = SurfaceColour(TintOf(own), own.Liquid, own.Depth, CavityAt(x0, z0), 1f);

        // Around it counter-clockwise as seen from above, in triangles with the middle.
        int middle = Vertex((x0 + x1) / 2f, y, (z0 + z1) / 2f, 0, 1, 0, colour), first = middle + 1;
        for (int z = z0; z < z1; z++) Points(x0, z, 0, 1, x0 - 1, z);
        for (int x = x0; x < x1; x++) Points(x, z1, 1, 0, x, z1);
        for (int z = z1; z > z0; z--) Points(x1, z, 0, -1, x1, z - 1);
        for (int x = x1; x > x0; x--) Points(x, z0, -1, 0, x - 1, z0 - 1);
        int count = mesh.VertexCount - first;
        for (int k = 0; k < count; k++) Triangle(middle, first + k, first + (k + 1) % count);

        if (!skirts) return;
        if ((x0 & Chunk.Mask) == 0) Skirt(x0, z0, 0, 1, z1 - z0, 0, 0);
        if ((z1 & Chunk.Mask) == 0) Skirt(x0, z1, 1, 0, x1 - x0, 0, -1);
        if ((x1 & Chunk.Mask) == 0) Skirt(x1, z1, 0, -1, z1 - z0, -1, -1);
        if ((z0 & Chunk.Mask) == 0) Skirt(x1, z0, -1, 0, x1 - x0, -1, 0);

        // From one corner of a cell to the next, without the last point. A cell that is not flat itself has more of them.
        // So has all snow and sand along the border of its chunk: whether the cell beyond is flat depends, by its shading, on
        // cells further away than ReachSide.
        void Points(int x, int z, int dx, int dz, int besideX, int besideZ)
        {
            bool beyond = besideX < baseX || besideX >= baseX + Chunk.Size || besideZ < baseZ || besideZ >= baseZ + Chunk.Size;
            int parts = (own.Liquid || !beyond) && IsFlat(besideX, besideZ) ? 1 : Steps;
            for (int k = 0; k < parts; k++) Vertex(x + dx * k / (float)parts, y, z + dz * k / (float)parts, 0, 1, 0, colour);
        }

        // Counter-clockwise in, clockwise out: those are the front faces.
        void Triangle(int a, int b, int c)
        {
            mesh.Indices.Add(a); mesh.Indices.Add(c); mesh.Indices.Add(b);
        }

        // Down along the border of the chunk, in one piece as long as it hangs down equally far. The cell of each metre is at an offset.
        void Skirt(int x, int z, int dx, int dz, int length, int cellX, int cellZ)
        {
            for (int from = 0, to; from < length; from = to)
            {
                float hem = Hem(from);
                for (to = from + 1; to < length && Hem(to) == hem;) to++;
                int a = Vertex(x + dx * from, y, z + dz * from, 0, 1, 0, colour), b = Vertex(x + dx * to, y, z + dz * to, 0, 1, 0, colour);
                int c = Vertex(x + dx * to, hem, z + dz * to, 0, 1, 0, colour), d = Vertex(x + dx * from, hem, z + dz * from, 0, 1, 0, colour);
                mesh.Indices.Add(a); mesh.Indices.Add(b); mesh.Indices.Add(c);
                mesh.Indices.Add(a); mesh.Indices.Add(c); mesh.Indices.Add(d);
            }

            float Hem(int k) => Math.Min(y, Math.Max(y - SkirtDepth, Found(x + dx * k + cellX, z + dz * k + cellZ).Base - Sink));
        }
    }

    // ---- under floors ----

    /// <summary>Is there a floor, a slab or a block right above the cell being drawn?</summary>
    private bool _covered;
    /// <summary>Which of the cells around it, itself in the middle, show a surface that nothing covers. Edges shared with those stay where they are.</summary>
    private readonly bool[] _open = new bool[9];

    /// <summary>Is a floor, a slab or a block drawn right above this cell?</summary>
    private bool IsCovered(Int3 p)
    {
        var above = p + Int3.Up;
        return ChunkAt(above, out int i) is { } c && (c.FaceY[i] != MaterialTable.Air || c.Solid[i] != MaterialTable.Air) && !cut.IsHidden(above);
    }

    private void FindLimits(Int3 p)
    {
        _covered = IsCovered(p);
        if (!_covered) return;
        for (int k = 0; k < 9; k++)
        {
            var q = new Int3(p.X + k % 3 - 1, p.Y, p.Z + k / 3 - 1);
            _open[k] = FillOf(q) > 0 && !cut.IsHidden(q) && !IsCovered(q) && !ContinuesInto(q + Int3.Up);
        }
    }

    /// <summary>
    /// How high a grid point of a covered cell may lie: inside the floor above it, and where the surface goes on in a cell without
    /// one, as high as it is there, so that the two still meet, also where a heap beside them lifts it above the floor.
    /// </summary>
    private float LimitAt(int i, int j)
    {
        int x = i == 0 ? 0 : i == Steps ? 2 : 1, z = j == 0 ? 0 : j == Steps ? 2 : 1;
        bool open = _open[x + z * 3] || _open[1 + z * 3] || _open[x + 3];
        return open ? float.PositiveInfinity : _y + 1 - LidGap;
    }

    /// <summary>
    /// Would a rounded corner lie in the plane of a floor or slab, because it moves from the open under that? Asked for the level of
    /// each column around it, whichever is being drawn: they all share the corner, and it has to be in one place.
    /// </summary>
    private bool MovesUnderLid(int x, int z, float dx, float dz, Span<Node> nodes)
    {
        for (int k = 0; k < 4; k++)
        {
            ref var c = ref At(x + Around[k].X, z + Around[k].Z);
            if (!c.Valid) continue;
            // The cell its surface is drawn in. A full cell ends where the next one begins, and ground is where that does.
            int level = c.HasFill || c.Afloat ? (int)MathF.Ceiling(c.Height - 1e-3f) - 1 : (int)MathF.Floor(c.Height + 1e-3f);
            bool high = false;
            for (int q = 0; q < 4; q++) high |= At(x + Around[q].X, z + Around[q].Z).Valid && nodes[q].Y > level + 1 - LidGap;
            if (!high) continue;
            for (int q = 0; q < 4; q++)
                if (dx * (2 * Around[q].X + 1) >= 0f && dz * (2 * Around[q].Z + 1) >= 0f && IsCovered(new Int3(x + Around[q].X, level, z + Around[q].Z))) return true;
        }
        return false;
    }

    /// <summary>The material tapering out onto an empty cell: that of the thickest layer beside it.</summary>
    private ushort NeighbourMaterial(Int3 p)
    {
        ushort best = 0;
        float bestDepth = -1f;
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            ref var c = ref At(p.X + dx, p.Z + dz);
            // Corner neighbours only count if nothing touches along an edge.
            float depth = c.Depth - (dx != 0 && dz != 0 ? 100f : 0f);
            if (!c.HasFill || (best != 0 && depth <= bestDepth)) continue;
            best = c.Mat;
            bestDepth = depth;
        }
        return best;
    }

    // ---- control points ----

    /// <summary>How far two columns blend into one slope: 1 fully, 0 not at all.</summary>
    private static float Blend(in Column a, in Column b)
    {
        if (!a.Valid || !b.Valid) return 0f;
        if (LeansOnSlice(a, b) || LeansOnSlice(b, a)) return 0f;
        float d = MathF.Abs(a.Height - b.Height);
        // Two liquids stay level against each other.
        if (a.HasFill && b.HasFill && a.Mat != b.Mat && (a.Liquid || b.Liquid)) return 0f;
        // The surface of a liquid slopes as it is drawn itself: evenly towards more of it and towards lower ground, but not up a bank.
        bool slopes = a.Afloat && (b.Afloat || b.Height < a.Height) || b.Afloat && a.Height < b.Height;
        if (!a.HasFill && !b.HasFill && !slopes) return d < 0.01f ? 1f : 0f;
        // Fill lies flat against a bank of bare ground rather than climbing it.
        if (!a.HasFill && b.HasFill && a.Height > b.Height + 1e-3f) return b.Liquid ? 0f : Drape(d);
        if (!b.HasFill && a.HasFill && b.Height > a.Height + 1e-3f) return a.Liquid ? 0f : Drape(d);
        float t = Math.Clamp((d - SlopeLimit) / (CutLimit - SlopeLimit), 0f, 1f);
        return 1f - t * t * (3f - 2f * t);
    }

    /// <summary>
    /// How far snow or sand lies over the edge of a step instead of ending below it: 1 fully, 0 not at all. Only for
    /// steps lower than half a cell, such as the bank of a pond with snow on both.
    /// </summary>
    private static float Drape(float step) => Math.Clamp((0.4f - step) / 0.1f, 0f, 1f);

    /// <summary>
    /// How far a point between columns is raised to the ground of the higher one, whose edge would poke through otherwise:
    /// 1 fully, 0 not at all. With snow on both, steps of half a metre are covered as well, the more the thicker it lies.
    /// </summary>
    private static float OverEdge(in Column high, in Column low)
    {
        float step = high.Base - low.Height;
        return Math.Max(Drape(step), Math.Clamp((0.6f - step) / 0.1f, 0f, 1f) * Math.Clamp(Math.Min(high.Depth, low.Depth) / 0.1f, 0f, 1f));
    }

    /// <summary>Is the first column sliced by the cut, and the other one, outside the cut, not lower?</summary>
    private static bool LeansOnSlice(in Column a, in Column b) =>
        a.Sliced && !b.Sliced && (b.HasFill ? b.Height > a.Height + 1e-3f : b.Height >= a.Height);

    /// <summary>
    /// Does a thin wall part the surfaces of two adjacent columns? A wall counts if it
    /// stands anywhere between the two heights; snow deeper than a fence closes over it.
    /// </summary>
    private bool Walled(in Column a, in Column b, int ax, int az, int bx, int bz)
    {
        if (!a.Valid || !b.Valid) return false;
        int from = (int)MathF.Floor(Math.Min(a.Flat, b.Flat) + 1e-3f);
        int to = Math.Max(from, (int)MathF.Floor(Math.Max(a.Flat, b.Flat) - 1e-3f));
        for (int y = from; y <= to; y++)
            if (WallBetween(ax, az, bx, bz, y)) return true;
        return false;
    }

    /// <summary>The middle of a column's edge towards a neighbour.</summary>
    private Node Middle(int x, int z, int dx, int dz)
    {
        var own = At(x, z);
        var other = At(x + dx, z + dz);
        if (own.OnStairs) own.Toward(dx, dz);
        if (other.OnStairs) other.Toward(-dx, -dz);
        float w = Walled(own, other, x, z, x + dx, z + dz) ? 0f : Blend(own, other);
        float total = 1f + w;
        var node = new Node
        {
            X = x + 0.5f + dx * 0.5f,
            Z = z + 0.5f + dz * 0.5f,
            Y = (own.Height + w * other.Height) / total,
            Depth = (own.Depth + w * other.Depth) / total,
            Cavity = (CavityAt(x, z) + w * (w > 0 ? CavityAt(x + dx, z + dz) : 0f)) / total,
            Fill = (own.HasFill ? 1f : 0f) + (other.HasFill ? w : 0f),
        };
        if (own.HasFill) node.Tint = other.HasFill && w > 0f && !SameTint(own, other) ? MixTints(TintOf(own), TintOf(other), w / total) : TintOf(own);
        else if (node.Fill > 0f) node.Tint = TintOf(other);
        if (w > 0f && !own.Liquid && !other.Liquid)
        {
            bool higher = own.Base >= other.Base;
            float ground = higher ? own.Base : other.Base;
            if (node.Y < ground && (higher ? !own.Afloat || other.HasFill : !other.Afloat || own.HasFill)) node.Y += (ground - node.Y) * (higher ? OverEdge(own, other) : OverEdge(other, own));
        }
        node = Finish(node, own, other.HasFill ? 0f : w);
        if (w > 0f && (own.OnStairs || other.OnStairs) && Math.Min(own.Clear, other.Clear) is var clear and > 0f)
        {
            // Between two cleared cells: as low as the middles of both, or snow would lie across the path there.
            var (ownX, ownZ) = Banks(x, z);
            var (otherX, otherZ) = Banks(x + dx, z + dz);
            node.Y -= clear * (dx == 0 ? Math.Max(ownX, otherX) : Math.Max(ownZ, otherZ));
        }
        // The same on water: no snow lies across a ditch, nor across its mouth.
        if (own.Watery && other.Watery) node.Y -= Math.Max(Squeeze(x, z), Squeeze(x + dx, z + dz));
        return node;
    }

    /// <summary>
    /// How far the surface in the middle of a cleared step is pulled down because of the snow or sand beside it, in either
    /// direction: twice the height of that. The slope of the banks would reach across the whole cell otherwise, with only the
    /// edges of the treads looking out. So it ends within a sixth of a cell, and the treads between the banks are in view.
    /// </summary>
    private (float X, float Z) Banks(int x, int z)
    {
        var own = At(x, z);
        if (!own.OnStairs || own.Clear <= 0f) return default;
        return (Math.Max(Bank(-1, 0), Bank(1, 0)), Math.Max(Bank(0, -1), Bank(0, 1)));

        float Bank(int dx, int dz)
        {
            var other = At(x + dx, z + dz);
            if (!other.HasFill || other.Liquid || Walled(own, other, x, z, x + dx, z + dz)) return 0f;
            // The next step of the flight is higher or lower itself, but not at the edge between the two.
            float height = own.RiseTo(dx, dz) != 0f ? other.Depth : other.Flat - own.Flat;
            return 2f * Math.Max(0f, height) * Blend(own, other);
        }
    }

    /// <summary>
    /// In the surface of grains: how far the middle of a cell of water is pulled down, because of banks on several sides of it.
    /// The edge of a single bank reaches over up to three quarters of the cell. That makes a gentle shore, but
    /// from both sides of a ditch it would close over the water, and what is too deep to wade would look like a hollow in the snow.
    /// </summary>
    private float Squeeze(int x, int z)
    {
        ref var own = ref At(x, z);
        if (!own.Watery) return 0f;
        if (own.SqueezeKnown) return own.Squeeze;
        // How high the banks lift the middle of the cell, by the weights of the spline, and how high the highest would alone.
        float lift = 0f, highest = 0f, opposite = 0f, narrow = 0f;
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            float bank = Bank(own, x, z, dx, dz);
            if (bank <= 0f) continue;
            bool beside = dx == 0 || dz == 0;
            lift += bank * (beside ? 3f / 32f : 1f / 64f);
            highest = Math.Max(highest, bank);
            // The bank across, or for the bend of a ditch those on the two sides across. In the corner of a pond there is none.
            opposite = Math.Max(opposite, Math.Min(bank, beside ? Bank(own, x, z, -dx, -dz) : Math.Min(Bank(own, x, z, -dx, 0), Bank(own, x, z, 0, -dz))));
            // Two cells of water between the banks: less than half of them would be left.
            if (beside && At(x - dx, z - dz).Watery) narrow = Math.Max(narrow, Math.Min(bank, Bank(own, x, z, -2 * dx, -2 * dz)));
        }
        own.Squeeze = Math.Max(Math.Min(8f * Math.Max(0f, lift - highest / 8f), 3f * opposite), 0.35f * narrow);
        own.SqueezeKnown = true;
        return own.Squeeze;
    }

    /// <summary>No point of the surface in this cell would be lower than this if nothing pulled it down.</summary>
    private float Lowest(int x, int z)
    {
        float lowest = At(x, z).Height;
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
            if (At(x + dx, z + dz) is { Valid: true } c) lowest = Math.Min(lowest, c.Height);
        return lowest - 2f * Sink;
    }

    /// <summary>How much higher than the water of a column the snow or sand of another one is that slopes down to it.</summary>
    private float Bank(in Column water, int x, int z, int dx, int dz)
    {
        ref var other = ref At(x + dx, z + dz);
        if (!other.HasFill || other.Dust > 0f || other.Height <= water.Height) return 0f;
        // A dusted pond has more on one cell than on the next. That does not make a ditch.
        if (water.Dust > 0f && other.Floats) return 0f;
        if (Math.Abs(dx) + Math.Abs(dz) == 1 && Walled(water, other, x, z, x + dx, z + dz)) return 0f;
        return (other.Height - water.Height) * Blend(water, other);
    }

    /// <param name="bare">How far the point is shared with bare ground: there a layer thins out and lets the treads of stairs show.</param>
    private static Node Finish(Node node, in Column own, float bare)
    {
        if (own.HasFill) node.Y = Math.Max(node.Y, own.Base + own.Cover * (1f - bare));
        else node.Y -= Sink * (1f - Math.Min(1f, node.Fill));
        return node;
    }

    private ref Corner CornerAt(int x, int z)
    {
        ref var corner = ref _corners[x - baseX + (z - baseZ) * Corners];
        if (corner.Known) return ref corner;
        _cornersUsed = true;

        Span<Column> c = stackalloc Column[4];
        Span<float> cavity = stackalloc float[4];
        for (int q = 0; q < 4; q++)
        {
            c[q] = At(x + Around[q].X, z + Around[q].Z);
            if (c[q].OnStairs) c[q].Toward(-2 * Around[q].X - 1, -2 * Around[q].Z - 1);
            cavity[q] = CavityAt(x + Around[q].X, z + Around[q].Z);
        }

        // Which columns can be reached from which, going round the corner past any walls.
        Span<bool> open = stackalloc bool[4];
        bool wall = false;
        for (int q = 0; q < 4; q++)
        {
            int next = (q + 1) & 3;
            open[q] = !Walled(c[q], c[next],
                x + Around[q].X, z + Around[q].Z, x + Around[next].X, z + Around[next].Z);
            wall |= !open[q];
        }

        Span<float> w = stackalloc float[16];
        for (int a = 0; a < 4; a++)
        for (int b = 0; b < 4; b++)
        {
            bool linked = a == b || Linked(open, a, b);
            w[a * 4 + b] = a == b ? 1f : linked ? Blend(c[a], c[b]) : 0f;
        }

        var (ox, oz) = wall ? (0f, 0f) : Rounding(c, w);
        Span<Node> nodes = stackalloc Node[4];
        float highest = float.NegativeInfinity;
        bool someBare = false;
        for (int q = 0; q < 4; q++)
        {
            highest = Math.Max(highest, c[q].Base);
            someBare |= c[q].Valid && !c[q].HasFill;
        }
        for (int q = 0; q < 4; q++)
        {
            var node = new Node { X = x + ox, Z = z + oz };
            float total = 0f, bare = 0f;
            bool liquid = false;
            for (int k = 0; k < 4; k++)
            {
                float weight = w[q * 4 + k];
                if (weight <= 0f) continue;
                liquid |= c[k].Liquid;
                total += weight;
                node.Y += weight * c[k].Height;
                node.Depth += weight * c[k].Depth;
                node.Cavity += weight * cavity[k];
                if (!c[k].HasFill)
                {
                    bare = Math.Max(bare, weight);
                    continue;
                }
                node.Fill += weight;
                // Each further column takes its share of what is there so far; equal materials stay exactly equal.
                var tint = TintOf(c[k]);
                if (node.Fill == weight) node.Tint = tint;
                else if (node.Tint != tint) node.Tint = MixTints(node.Tint, tint, weight / node.Fill);
            }
            node.Y /= total;
            node.Depth /= total;
            node.Cavity /= total;
            if (!liquid && node.Y < highest)
            {
                float raise = 0f;
                for (int k = 0; k < 4; k++)
                {
                    if (w[q * 4 + k] <= 0f || c[k].Base <= node.Y) continue;
                    // The surface of a liquid has no edge that could poke through, except above lower snow or sand.
                    bool edge = !c[k].Afloat;
                    for (int j = 0; j < 4 && !edge; j++) edge = w[q * 4 + j] > 0f && c[j].Height < c[k].Base && c[j].HasFill;
                    if (!edge) continue;
                    float share = 1f;
                    for (int j = 0; j < 4; j++)
                        if (w[q * 4 + j] > 0f && c[j].Height < c[k].Base) share = Math.Min(share, OverEdge(c[k], c[j]));
                    if (share < 1f) share = Math.Max(share, OverStairs(c, w, k, q));
                    raise = Math.Max(raise, (c[k].Base - node.Y) * share);
                }
                node.Y += raise;
            }
            nodes[q] = Finish(node, c[q], bare);
        }

        // Bare ground at the edge of a step has no part in the snow below, but the snow beside it does and is lower there
        // for it. The two have to meet, or the thin edge on the bare ground would stand up like a flap.
        for (int q = 0; q < 4 && someBare; q++)
        {
            if (!c[q].Valid || c[q].HasFill) continue;
            float lower = 0f;
            for (int k = 0; k < 4; k++)
                if (c[k].HasFill && !c[k].Liquid && c[k].Height >= c[q].Height)
                    lower = Math.Max(lower, (nodes[q].Y - Math.Max(nodes[k].Y, c[q].Height)) * w[q * 4 + k]);
            nodes[q].Y -= lower;
        }
        if ((ox != 0f || oz != 0f) && MovesUnderLid(x, z, ox, oz, nodes))
            foreach (ref var node in nodes) (node.X, node.Z) = (x, z);
        (corner.N0, corner.N1, corner.N2, corner.N3) = (nodes[0], nodes[1], nodes[2], nodes[3]);
        corner.Known = true;
        return ref corner;

        // Ground beside stairs that is level with the upper end of a step: snow on the step reaches up to it. At the lower end
        // of the step that goes for all columns next to each other from there on, whatever lies directly before the ground.
        static float OverStairs(Span<Column> c, Span<float> w, int high, int q)
        {
            if (!c[high].HasFill || c[high].OnStairs) return 0f;
            float best = 0f;
            for (int way = 1; way <= 3; way += 2)
            {
                if (!c[(high + way) & 3].OnStairs) continue;
                float share = 1f;
                for (int from = high; from != q; from = (from + way) & 3)
                {
                    int to = (from + way) & 3;
                    share = w[from * 4 + to] <= 0f || !c[to].HasFill ? 0f : Math.Min(share, OverEdge(c[from], c[to]));
                    if (share <= 0f) break;
                }
                best = Math.Max(best, share);
            }
            return best;
        }

        static bool Linked(Span<bool> open, int a, int b)
        {
            bool forward = true, backward = true;
            for (int q = a; q != b; q = (q + 1) & 3) forward &= open[q];
            for (int q = b; q != a; q = (q + 1) & 3) backward &= open[q];
            return forward || backward;
        }
    }

    /// <summary>
    /// Where one column is cut off from the other three, the corner moves into it. This
    /// rounds the ends of a trench and straightens one that runs diagonally.
    /// </summary>
    private static (float X, float Z) Rounding(Span<Column> c, Span<float> w)
    {
        // Nor under the edge of grains beside a liquid.
        for (int q = 0; q < 4; q++)
            if (c[q].Grains) return (0f, 0f);

        // Not against a bank of bare ground or a sliced block either: those have square edges, and a gap would open.
        for (int a = 0; a < 4; a++)
        for (int b = 0; b < 4; b++)
            if (c[a].Valid && !c[a].HasFill && c[b].HasFill && (c[a].Height > c[b].Height + 1e-3f || LeansOnSlice(c[a], c[b]))) return (0f, 0f);

        float x = 0f, z = 0f;
        for (int q = 0; q < 4; q++)
        {
            int l = (q + 1) & 3, o = (q + 2) & 3, r = (q + 3) & 3;
            float apart = 1f - Math.Max(w[q * 4 + l], w[q * 4 + r]);
            float rest = Math.Min(Joined(c[o], c[l], w[o * 4 + l]), Joined(c[o], c[r], w[o * 4 + r]));
            float amount = CornerRounding * apart * rest;
            x += amount * (Around[q].X * 2 + 1);
            z += amount * (Around[q].Z * 2 + 1);
        }
        return (x, z);

        static float Joined(in Column a, in Column b, float w) => !a.Valid && !b.Valid ? 1f : w;
    }

    // ---- columns ----

    /// <summary>Is there fill in this cell that rests on fill in the cell below, with no floor or slab between them?</summary>
    private bool ContinuesInto(Int3 above) =>
        !cut.IsHidden(above) && FillOf(above) > 0 && FloorOf(above) == MaterialTable.Air && !IsSlab(above) && Carries(above + Int3.Down, above);

    /// <summary>
    /// Does the fill in a cell hold up what is in the next cell? A well filled cell does (it need not
    /// be quite full: snow sags and melts, and what is above follows a moment later), and so does another
    /// material. Little of the same material does not: what is above is still falling through.
    /// </summary>
    private bool Carries(Int3 below, Int3 above)
    {
        int amount = FillOf(below);
        return amount >= EnoughToCarry || (amount > 0 && MaterialOf(below) != MaterialOf(above));
    }

    /// <summary>
    /// Is this fill on its way down, with nothing underneath that carries it? It is not drawn until it
    /// lands: joined to the ground it would look like a pillar, on its own like a floating sheet.
    /// </summary>
    private bool IsFalling(Int3 p)
    {
        for (int lowest = _y - ReachDown; p.Y > lowest; p += Int3.Down) // no further than a change is reported
        {
            if (FloorOf(p) != MaterialTable.Air || IsSlab(p) || IsFullSolid(p + Int3.Down)) return false;
            if (!Carries(p + Int3.Down, p)) return true;
        }
        return false;
    }

    private ref Column At(int x, int z)
    {
        ref var c = ref _columns[x - baseX + Margin + (z - baseZ + Margin) * Span];
        if (c.Known) return ref c;
        ref var found = ref Found(x, z);
        if (!found.HasFill || found.Liquid == _liquids) c = found;
        else if (_liquids)
            c = IsDustedDitch(x, z) ? found with { Mat = found.Under, Liquid = true, Film = found.Mat, Wet = found.Dust, Dust = 0f } : new Column { Grains = true };
        else c = Column.Bare(found.Height) with { Afloat = true };
        c.Known = true;
        return ref c;
    }

    /// <summary>
    /// Is this narrow water with a dusting on it? There the grains would lean on the banks and close the ditch, with a single
    /// flake of snow. On open water they lie as a surface of their own.
    /// </summary>
    private bool IsDustedDitch(int x, int z)
    {
        if (Found(x, z).Dust <= 0f) return false;
        bool liquids = _liquids;
        Turn(false);
        bool narrow = Squeeze(x, z) > 0f;
        Turn(liquids);
        return narrow;
    }

    private ref Column Found(int x, int z)
    {
        ref var c = ref _found[x - baseX + Margin + (z - baseZ + Margin) * Span];
        if (c.Known) return ref c;
        _used = true;
        c = FindColumn(x, z);
        c.Known = true;
        return ref c;
    }

    private Column FindColumn(int x, int z)
    {
        var p = new Int3(x, _y, z);
        // A hidden cell counts as empty. Every column is cut at one level or not at all.
        int cutY = cut.LevelAt(x, z);
        if (p.Y < cutY && IsFullSolid(p))
        {
            // Inside a block: its top, if that is near.
            int limit = p.Y + ReachUp;
            while (p.Y <= limit && p.Y < cutY && IsFullSolid(p)) p += Int3.Up;
            if (p.Y >= cutY) return Column.Bare(p.Y) with { Sliced = true };
            if (FillOf(p) == 0) return AlongStairs(Column.Bare(p.Y + (IsSlab(p) ? 0.5f : 0f)), p);
        }

        for (int lowest = _y - ReachDown; p.Y >= lowest; p += Int3.Down)
        {
            if (p.Y >= cutY) continue;
            if (IsFullSolid(p)) return p.Y + 1 == cutY ? Column.Bare(p.Y + 1) with { Sliced = true } : AlongStairs(Column.Bare(p.Y + 1), p + Int3.Up);
            if (FillOf(p) > 0)
            {
                if (IsPlainPile(p, out var pile)) return pile;
                if (!IsFalling(p)) return FillColumn(p);
            }
            if (IsSlab(p)) return AlongStairs(Column.Bare(p.Y + 0.5f), p);
            if (FloorOf(p) != MaterialTable.Air) return Column.Bare(p.Y);
        }
        return default;
    }

    /// <summary>
    /// The usual pile, looked at in one go: one material without gaps from the ground up to this cell and nothing on top.
    /// For all others, false: that says nothing about what is there.
    /// </summary>
    private bool IsPlainPile(Int3 p, out Column c)
    {
        c = default;
        if (FillOf(p + Int3.Up) > 0) return false;
        const int down = RowCells;
        var chunk = ChunkAt(p, out int i)!;
        ushort mat = chunk.FillMat[i];
        float height = p.Y + ChunkMesher.FillTop(chunk.FillAmt[i], false);
        int foot = p.Y;
        while (true)
        {
            if (chunk.Solid[i] != MaterialTable.Air) return false;
            // As far down as FillColumn goes.
            if (chunk.FaceY[i] != MaterialTable.Air || foot <= _y - 2 * ReachDown) break;
            if (i >= down) i -= down;
            else if (ChunkAt(new Int3(p.X, foot - 1, p.Z), out i) is { } below) chunk = below;
            else return false;
            if (chunk.Solid[i] != MaterialTable.Air)
            {
                if (chunk.Shape[i] != (byte)CellShape.Full) return false;
                break;
            }
            if (chunk.FillAmt[i] < EnoughToCarry || chunk.FillMat[i] != mat) return false;
            foot--;
        }
        c = AlongStairs(new Column
        {
            Valid = true, HasFill = true, Mat = mat, Liquid = world.Materials[mat].Kind == MaterialKind.Liquid,
            Height = height, Base = foot, Depth = height - foot,
        }, new Int3(p.X, foot, p.Z));
        return true;
    }

    private Column FillColumn(Int3 p)
    {
        var top = p;
        while (top.Y <= _y + ReachUp && ContinuesInto(top + Int3.Up)) top += Int3.Up;
        var foot = p;
        while (foot.Y > _y - 2 * ReachDown && ContinuesInto(foot) && FillOf(foot + Int3.Down) > 0) foot += Int3.Down;
        ushort mat = MaterialOf(top);
        byte amt = FillOf(top);
        float height = top.Y + ChunkMesher.FillTop(amt, IsSlab(top)), gaps = 0f;
        for (var q = top; q.Y > foot.Y && q.Y > height - GapReach; q += Int3.Down)
            if (MaterialOf(q) != MaterialOf(q + Int3.Down))
                gaps += Gap(world.Materials[MaterialOf(q)], world.Materials[MaterialOf(q + Int3.Down)], ChunkMesher.FillTop(FillOf(q + Int3.Down), IsSlab(q + Int3.Down)), height - q.Y);
        ushort film = 0;
        float wet = 0f, thick = height - top.Y;
        if (top.Y > foot.Y && MaterialOf(top + Int3.Down) is var under && IsFilm(world.Materials[mat], world.Materials[under], thick))
        {
            // The less snow there is under it, the more it looks like water.
            wet = thick / (thick + 0.5f * FillOf(top + Int3.Down) / 255f);
            (film, mat) = (mat, under);
        }
        ushort liquid = 0;
        float dust = 0f;
        if (top.Y > foot.Y && top + Int3.Down is var next && IsDust(world.Materials[mat], world.Materials[MaterialOf(next)], thick)
            // On wet snow it is just more snow.
            && !(next.Y > foot.Y && IsFilm(world.Materials[MaterialOf(next)], world.Materials[MaterialOf(next + Int3.Down)], ChunkMesher.FillTop(FillOf(next), IsSlab(next)))))
            (liquid, dust) = (MaterialOf(next), thick / DustDepth);
        height -= gaps;
        float ground = foot.Y + (IsSlab(foot) ? 0.5f : 0f);
        var column = AlongStairs(new Column
        {
            Valid = true, HasFill = true, Mat = mat, Film = film, Wet = wet, Liquid = world.Materials[mat].Kind == MaterialKind.Liquid,
            Height = height, Base = ground, Depth = height - ground,
        }, foot);
        if (!column.OnStairs) (column.Under, column.Dust) = (liquid, dust);
        column.Floats = !column.Liquid && top.Y > foot.Y && world.Materials[MaterialOf(top + Int3.Down)].Kind == MaterialKind.Liquid;
        return column;
    }

    /// <summary>
    /// A flight of half steps is drawn with small treads that rise from the level of the lower neighbour to the top of the
    /// step. Snow and sand follow that slope instead of lying flat on a top that is not there.
    /// </summary>
    /// <param name="foot">The lowest open cell of the column, or the half block itself.</param>
    private Column AlongStairs(Column c, Int3 foot)
    {
        // No further than a change is reported: this looks at the cells around the foot as well.
        if (!_slabs || c.Liquid || c.Wet > 0f || foot.Y < _y - ReachDown + 2 || foot.Y > _y + ReachUp) return c;
        // Every step made of a whole block has a half block next to it. Quick to rule out, which matters: this is asked for all ground.
        var block = foot + Int3.Down;
        if (!IsSlab(foot) && !IsSlab(block + new Int3(1, 0, 0)) && !IsSlab(block + new Int3(-1, 0, 0))
            && !IsSlab(block + new Int3(0, 0, 1)) && !IsSlab(block + new Int3(0, 0, -1))) return c;
        int rises = StairsUnder(world, foot);
        if (rises < 0) return c;
        float even = EvenOut(c.Depth);
        if (even <= 0f) return c;
        (c.RiseX, c.RiseZ) = rises switch { 0 => (0.25f, 0f), 1 => (-0.25f, 0f), 4 => (0f, 0.25f), _ => (0f, -0.25f) };
        c.OnStairs = true;
        c.RiseX *= even;
        c.RiseZ *= even;
        c.Base -= 0.25f * even;
        c.Drop = c.HasFill ? StairDrop(c.Depth) : 0.25f;
        c.Height -= c.Drop;
        if (!c.HasFill) return c;
        c.Cover = HalfTread * Math.Clamp(c.Depth / CoversTreads, 0f, 1f) * even;
        var next = foot + new Int3(Math.Sign(c.RiseX), IsSlab(foot) ? 1 : 0, Math.Sign(c.RiseZ));
        c.GoesOn = StairsUnder(world, next) == rises;
        return c;
    }

    /// <summary>How much of the slope of stairs is left under a layer: all up to half a metre, nothing from a metre on.</summary>
    private static float EvenOut(float depth) => Math.Clamp((1f - depth) / 0.5f, 0f, 1f);

    /// <summary>The front edges of the treads stand this far above the slope of the stairs; a layer this thick covers them.</summary>
    private const float HalfTread = 0.5f / ChunkMesher.Treads, CoversTreads = 0.05f;

    /// <summary>
    /// How much lower a layer is drawn in the middle of a step because it lies on the slope of the treads. All but the
    /// thinnest covers the edges of the treads; under the last one before a landing the curve needs a little extra for that.
    /// </summary>
    public static float StairDrop(float depth) => (0.25f - 0.2f * Math.Clamp(depth / CoversTreads, 0f, 1f)) * EvenOut(depth);

    /// <summary>The direction in which stairs rise whose step carries what stands in this cell, see <see cref="ChunkMesher.StairDirection"/>; otherwise -1.</summary>
    public static int StairsUnder(World world, Int3 foot)
    {
        if (world.GetSolid(foot) != MaterialTable.Air) return ChunkMesher.StairDirection(world, foot);
        if (world.GetFace(foot, Axis.Y) != MaterialTable.Air || !world.IsFullSolid(foot + Int3.Down)) return -1;
        return ChunkMesher.StairDirection(world, foot + Int3.Down);
    }

    /// <summary>
    /// How much lower a pile is drawn because of the empty space where one material lies on another. Every material
    /// starts at the bottom of a cell, so snow on a pond that does not quite fill its cell would stand above the water.
    /// Not under a liquid, whose surface has to stay level, but for a film on snow. The effect ends smoothly deep inside a pile.
    /// </summary>
    /// <param name="below">Top of the lower material above the bottom of its cell.</param>
    /// <param name="depth">From the top of the pile down to where the upper material starts.</param>
    public static float Gap(MaterialDef upper, MaterialDef lower, float below, float depth) =>
        upper.Kind != MaterialKind.Liquid ? (1f - below) * Math.Clamp((GapReach - depth) / 2f, 0f, 1f)
        : IsFilm(upper, lower, depth) ? (1f - below) * Math.Clamp((FilmDepth - depth) / (0.5f * FilmDepth), 0f, 1f) : 0f;

    /// <summary>Up to this depth liquid on snow is drawn as wet snow. From half of it on it rises to where the liquid itself stands.</summary>
    private const float FilmDepth = 0.4f;

    /// <summary>
    /// Is this a film of liquid on something that floats, like meltwater on what is left of the snow? The liquid lies in the cell
    /// above, however little snow there is, and would stand up to a metre too high. It is drawn as wet snow of the height
    /// that both have together.
    /// </summary>
    private static bool IsFilm(MaterialDef upper, MaterialDef lower, float depth) =>
        depth < FilmDepth && upper.Kind == MaterialKind.Liquid && lower is { Kind: MaterialKind.Granular, Floats: true, Rigid: false };

    /// <summary>Up to this depth snow or sand on a liquid counts as a dusting.</summary>
    private const float DustDepth = 0.06f;

    /// <summary>
    /// Is this a mere dusting on a liquid? In a ditch it only colours the water, the more the thicker it lies. Not on the
    /// material ice, which carries snow like the ground does. Under a lid of <see cref="IceSim"/> there is still the liquid.
    /// </summary>
    private static bool IsDust(MaterialDef upper, MaterialDef lower, float depth) =>
        depth < DustDepth && upper is { Kind: MaterialKind.Granular, Rigid: false } && lower.Kind == MaterialKind.Liquid;

    // ---- cells: the same answers as the world gives, without looking the chunk up each time ----

    private Chunk? ChunkAt(Int3 p, out int index)
    {
        index = Chunk.Index(p.X & Chunk.Mask, p.Y & Chunk.Mask, p.Z & Chunk.Mask);
        int x = (p.X >> Chunk.Bits) - _nearMin.X, y = (p.Y >> Chunk.Bits) - _nearMin.Y, z = (p.Z >> Chunk.Bits) - _nearMin.Z;
        return _near[x + z * 3 + y * 9];
    }

    private byte FillOf(Int3 p) => ChunkAt(p, out int i) is { } c ? c.FillAmt[i] : (byte)0;
    private ushort MaterialOf(Int3 p) => ChunkAt(p, out int i) is { } c ? c.FillMat[i] : (ushort)0;
    private ushort FloorOf(Int3 p) => ChunkAt(p, out int i) is { } c ? c.FaceY[i] : MaterialTable.Air;
    private bool IsFullSolid(Int3 p) =>
        ChunkAt(p, out int i) is { } c && c.Solid[i] != MaterialTable.Air && c.Shape[i] == (byte)CellShape.Full;
    private bool IsSlab(Int3 p) =>
        _slabs && ChunkAt(p, out int i) is { } c && c.Solid[i] != MaterialTable.Air && c.Shape[i] == (byte)CellShape.Slab;

    /// <summary>
    /// How much higher (positive) or lower the fill around a column stands, in metres on
    /// average over two cells in every direction. Hollows are shaded and crests brightened,
    /// which makes a dug path stand out from any angle.
    /// </summary>
    private float CavityAt(int x, int z)
    {
        if (_liquids) return 0f; // liquids are not shaded
        ref var own = ref At(x, z);
        if (own.CavityKnown) return own.Cavity;
        float sum = 0f;
        if (own.Valid)
        {
            for (int dz = -2; dz <= 2; dz++)
            for (int dx = -2; dx <= 2; dx++)
            {
                ref var c = ref At(x + dx, z + dz);
                if (c.HasFill) sum += Math.Clamp(c.Flat - own.Flat, -1f, 1f);
            }
        }
        own.Cavity = sum / 24f;
        own.CavityKnown = true;
        return own.Cavity;
    }

    // ---- colour ----

    private Tint TintOf(ushort matId)
    {
        if (_tints[matId] is { } known) return known;
        var mat = world.Materials[matId];
        var full = new Vector3(mat.R, mat.G, mat.B);
        var tint = new Tint(full, mat.Shallow is var (r, g, b) ? new Vector3(r, g, b) : full * 0.86f);
        _tints[matId] = tint;
        return tint;
    }

    private Tint TintOf(in Column c) => c.Wet > 0f ? MixTints(TintOf(c.Mat), TintOf(c.Film), c.Wet) : TintOf(c.Mat);

    private static bool SameTint(in Column a, in Column b) => a.Mat == b.Mat && a.Wet == b.Wet;

    private static Tint MixTints(in Tint a, in Tint b, float t) =>
        new(Vector3.Lerp(a.Full, b.Full, t), Vector3.Lerp(a.Shallow, b.Shallow, t));

    /// <summary>Colour of the foot of a cut: the shade of a thin layer, darker.</summary>
    private static Vector3 CutColour(in Tint tint) => tint.Shallow * new Vector3(0.8f, 0.82f, 0.88f);

    /// <summary>From this depth on a layer has its full colour.</summary>
    private const float FullColourDepth = 0.6f;

    private static Vector3 SurfaceColour(in Tint tint, bool liquid, float depth, float cavity, float ny)
    {
        var colour = Vector3.Lerp(tint.Shallow, tint.Full, Math.Clamp(depth / FullColourDepth, 0f, 1f));
        if (liquid) return colour;
        // Hollows and steep slopes take on the shade colour.
        float shade = Math.Clamp(cavity * 1.3f, 0f, 0.7f) + Math.Clamp((0.9f - ny) * 0.8f, 0f, 0.3f);
        return Vector3.Lerp(colour, CutColour(tint), Math.Min(shade, 0.85f));
    }

    // ---- geometry ----

    /// <summary>For every point of the grid and every control point: its weight in the place, and in the slope along either side.</summary>
    private static readonly float[] Weights = MakeWeights();

    private static float[] MakeWeights()
    {
        var all = new float[27 * (Steps + 1) * (Steps + 1)];
        int at = 0;
        for (int gridJ = 0; gridJ <= Steps; gridJ++)
        for (int gridI = 0; gridI <= Steps; gridI++)
        {
            float u = gridI / (float)Steps, v = gridJ / (float)Steps;
            float[] bu = { (1 - u) * (1 - u), 2 * u * (1 - u), u * u }, bv = { (1 - v) * (1 - v), 2 * v * (1 - v), v * v };
            float[] du = { -2 * (1 - u), 2 - 4 * u, 2 * u }, dv = { -2 * (1 - v), 2 - 4 * v, 2 * v };
            for (int j = 0; j < 3; j++)
            for (int i = 0; i < 3; i++)
            {
                all[at++] = bu[i] * bv[j];
                all[at++] = du[i] * bv[j];
                all[at++] = bu[i] * dv[j];
            }
        }
        return all;
    }

    /// <summary>Point and normal of the biquadratic patch given by the nine control points, at a point of the grid.</summary>
    private void Evaluate(int i, int j, out Node at, out float nx, out float ny, out float nz)
    {
        at = default;
        float ux = 0, uy = 0, uz = 0, vx = 0, vy = 0, vz = 0;
        var weights = Weights.AsSpan(27 * (i + j * (Steps + 1)), 27);
        for (int k = 0; k < 9; k++)
        {
            ref var c = ref _net[k];
            float w = weights[3 * k], a = weights[3 * k + 1], b = weights[3 * k + 2];
            at.X += w * c.X; at.Y += w * c.Y; at.Z += w * c.Z;
            at.Depth += w * c.Depth; at.Cavity += w * c.Cavity;
            ux += a * c.X; uy += a * c.Y; uz += a * c.Z;
            vx += b * c.X; vy += b * c.Y; vz += b * c.Z;
        }
        nx = vy * uz - vz * uy;
        ny = vz * ux - vx * uz;
        nz = vx * uy - vy * ux;
        float len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
        if (len < 1e-6f) { nx = 0; ny = 1; nz = 0; return; }
        nx /= len; ny /= len; nz /= len;
    }

    /// <summary>The mixture of materials at a point of the patch.</summary>
    private Tint TintAt(float u, float v)
    {
        Vector3 full = default, shallow = default;
        float total = 1e-6f;
        for (int k = 0; k < 9; k++)
        {
            float w = Weight(u, k % 3) * Weight(v, k / 3) * Math.Min(1f, _net[k].Fill);
            total += w;
            full += w * _net[k].Tint.Full;
            shallow += w * _net[k].Tint.Shallow;
        }
        return new Tint(full / total, shallow / total);

        static float Weight(float t, int i) => i switch { 0 => (1 - t) * (1 - t), 1 => 2 * t * (1 - t), _ => t * t };
    }

    private int Vertex(float x, float y, float z, float nx, float ny, float nz, Vector3 colour)
    {
        int index = mesh.VertexCount;
        mesh.Positions.Add(x); mesh.Positions.Add(y); mesh.Positions.Add(z);
        mesh.Normals.Add(nx); mesh.Normals.Add(ny); mesh.Normals.Add(nz);
        mesh.Colors.Add(colour.X); mesh.Colors.Add(colour.Y); mesh.Colors.Add(colour.Z);
        return index;
    }
}
