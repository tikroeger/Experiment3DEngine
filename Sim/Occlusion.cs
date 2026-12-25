namespace Sim;

/// <summary>
/// Reads cells for the perception code. It remembers the chunk of the last cell
/// read, so a walk through neighbouring cells costs one dictionary lookup per
/// chunk rather than one per layer per cell. Short-lived: create one per query.
/// </summary>
internal struct CellReader
{
    private readonly IReadOnlyDictionary<Int3, Chunk> _chunks;
    private readonly MaterialTable _materials;
    /// <summary>Entities in the way; null in a world that has none, which then reads exactly as before.</summary>
    private readonly IWorldBlockers? _blockers;
    private int _cx, _cy, _cz;
    private Chunk? _chunk;
    private bool _valid;

    public CellReader(World world)
    {
        _chunks = world.Chunks;
        _materials = world.Materials;
        _blockers = world.Blockers;
        _cx = _cy = _cz = 0;
        _chunk = null;
        _valid = false;
    }

    private Chunk? ChunkAt(int x, int y, int z)
    {
        int cx = x >> Chunk.Bits, cy = y >> Chunk.Bits, cz = z >> Chunk.Bits;
        if (_valid && cx == _cx && cy == _cy && cz == _cz) return _chunk;
        _chunks.TryGetValue(new Int3(cx, cy, cz), out _chunk);
        _cx = cx; _cy = cy; _cz = cz;
        _valid = true;
        return _chunk;
    }

    private static int Index(int x, int y, int z) => Chunk.Index(x & Chunk.Mask, y & Chunk.Mask, z & Chunk.Mask);

    public bool ChunkExists(int x, int y, int z) => ChunkAt(x, y, z) != null;

    /// <summary>True if there is a thin wall or floor on the cell's low face along the axis, other than a grating.</summary>
    public bool Face(int x, int y, int z, Axis axis)
    {
        var c = ChunkAt(x, y, z);
        return c != null && _materials.Closes(c.Faces(axis)[Index(x, y, z)]);
    }

    /// <summary>A thin wall or floor on the face, or an entity there that cannot be seen through (a closed door).</summary>
    public bool SightFace(int x, int y, int z, Axis axis) =>
        Face(x, y, z, axis) || (_blockers != null && _blockers.BlocksFaceSight(new Int3(x, y, z), axis));

    /// <summary>A thin wall or floor on the face, or an entity there that muffles sound (a door, a window).</summary>
    public bool SoundFace(int x, int y, int z, Axis axis) =>
        Face(x, y, z, axis) || (_blockers != null && _blockers.FaceSoundLoss(new Int3(x, y, z), axis) > 0);

    /// <summary>What entities on the face take off a sound crossing it, in metres; 0 without entities.</summary>
    public double EntityFaceLoss(int x, int y, int z, Axis axis) =>
        _blockers == null ? 0 : _blockers.FaceSoundLoss(new Int3(x, y, z), axis);

    /// <summary>What entities in the cell take off a sound entering it, in metres; 0 without entities.</summary>
    public double EntityCellLoss(int x, int y, int z) =>
        _blockers == null ? 0 : _blockers.CellSoundLoss(new Int3(x, y, z));

    public bool HasEntities => _blockers != null;

    public bool IsFullSolid(int x, int y, int z)
    {
        var c = ChunkAt(x, y, z);
        if (c == null) return false;
        int i = Index(x, y, z);
        return c.Solid[i] != MaterialTable.Air && c.Shape[i] == (byte)CellShape.Full;
    }

    /// <summary>
    /// How much of the cell, from its bottom up, cannot be seen through: 1 for a full
    /// solid, 0.5 for a slab, plus the depth of granular fill (snow, sand). Liquids and
    /// thin faces do not count.
    /// </summary>
    public double OpaqueHeight(int x, int y, int z)
    {
        if (_blockers != null && _blockers.BlocksCellSight(new Int3(x, y, z))) return 1;
        var c = ChunkAt(x, y, z);
        if (c == null) return 0;
        int i = Index(x, y, z);
        double h = 0;
        if (c.Solid[i] != MaterialTable.Air)
        {
            if (c.Shape[i] == (byte)CellShape.Full) return 1;
            h = 0.5;
        }
        byte amt = c.FillAmt[i];
        if (amt > 0 && _materials[c.FillMat[i]].Kind == MaterialKind.Granular)
            h += amt / 255.0;
        return h >= 1 ? 1 : h;
    }
}

/// <summary>
/// The one definition of "what is in the way" shared by sight, light and sound.
/// </summary>
internal static class Occlusion
{
    private const double Eps = 1e-9;

    /// <summary>
    /// True if the straight segment from A to B is unobstructed. Full solids, the
    /// opaque lower part of slab and fill cells, and thin walls and floors block it.
    ///
    /// The walk is an exact grid traversal. Two things make it trustworthy:
    /// the end points are put in a fixed order first, so the answer is the same in
    /// both directions; and where the segment passes exactly through a cell edge or
    /// corner it is only clear if every way round that edge is clear, so a wall or
    /// block that merely touches the edge still blocks (walls have thickness and
    /// corner posts). There is therefore no peeking diagonally past a wall corner.
    ///
    /// <paramref name="skipA"/> / <paramref name="skipB"/> ignore the content (not
    /// the faces) of the cell holding that end point, for "can this cell be seen"
    /// queries where the target is the cell itself rather than a point in it.
    /// </summary>
    public static bool Clear(
        ref CellReader r,
        double ax, double ay, double az,
        double bx, double by, double bz,
        bool skipA = false, bool skipB = false)
    {
        // Canonical direction, so that Clear(a, b) and Clear(b, a) run the identical walk.
        if (bx < ax || (bx == ax && (by < ay || (by == ay && bz < az))))
        {
            (ax, bx) = (bx, ax);
            (ay, by) = (by, ay);
            (az, bz) = (bz, az);
            (skipA, skipB) = (skipB, skipA);
        }

        double dx = bx - ax, dy = by - ay, dz = bz - az;
        int x = (int)Math.Floor(ax), y = (int)Math.Floor(ay), z = (int)Math.Floor(az);
        int ex = (int)Math.Floor(bx), ey = (int)Math.Floor(by), ez = (int)Math.Floor(bz);
        double len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        if (len == 0)
        {
            if (skipA || skipB) return true;
            double h0 = r.OpaqueHeight(x, y, z);
            return h0 < 1 && ay >= y + h0 - Eps;
        }

        // t runs from 0 at A to 1 at B.
        int sx = dx > 0 ? 1 : -1, sy = dy > 0 ? 1 : -1, sz = dz > 0 ? 1 : -1;
        double tDeltaX = dx != 0 ? Math.Abs(1 / dx) : double.PositiveInfinity;
        double tDeltaY = dy != 0 ? Math.Abs(1 / dy) : double.PositiveInfinity;
        double tDeltaZ = dz != 0 ? Math.Abs(1 / dz) : double.PositiveInfinity;
        double tMaxX = dx > 0 ? (x + 1 - ax) / dx : dx < 0 ? (x - ax) / dx : double.PositiveInfinity;
        double tMaxY = dy > 0 ? (y + 1 - ay) / dy : dy < 0 ? (y - ay) / dy : double.PositiveInfinity;
        double tMaxZ = dz > 0 ? (z + 1 - az) / dz : dz < 0 ? (z - az) / dz : double.PositiveInfinity;
        double tieEps = Eps / len;

        double tEnter = 0;
        bool first = true;
        while (true)
        {
            double tExit = Math.Min(tMaxX, Math.Min(tMaxY, tMaxZ));
            bool last = tExit >= 1;
            double tEnd = last ? 1 : tExit;

            bool skip = (first && skipA) || (skipB && x == ex && y == ey && z == ez);
            if (!skip)
            {
                double h = r.OpaqueHeight(x, y, z);
                if (h > 0)
                {
                    if (h >= 1) return false;
                    // Lowest point of the segment inside this cell.
                    double yMin = ay + dy * (dy < 0 ? tEnd : tEnter);
                    if (yMin < y + h - Eps) return false;
                }
            }
            if (last) return true;
            first = false;

            double tie = tExit + tieEps;
            bool stepX = tMaxX <= tie, stepY = tMaxY <= tie, stepZ = tMaxZ <= tie;
            int count = (stepX ? 1 : 0) + (stepY ? 1 : 0) + (stepZ ? 1 : 0);
            if (count == 1)
            {
                // Through one face; it belongs to whichever of the two cells has the higher coordinate.
                if (stepX)
                {
                    if (r.SightFace(sx > 0 ? x + 1 : x, y, z, Axis.X)) return false;
                }
                else if (stepY)
                {
                    if (r.SightFace(x, sy > 0 ? y + 1 : y, z, Axis.Y)) return false;
                }
                else
                {
                    if (r.SightFace(x, y, sz > 0 ? z + 1 : z, Axis.Z)) return false;
                }
            }
            else
            {
                int mask = (stepX ? 1 : 0) | (stepY ? 2 : 0) | (stepZ ? 4 : 0);
                var corner = new Corner(sx, sy, sz, stepY, sy > 0 ? y + 1 : y, ay + dy * tExit, false);
                if (!CornerClear(ref r, x, y, z, mask, in corner)) return false;
            }

            if (stepX) { x += sx; tMaxX += tDeltaX; }
            if (stepY) { y += sy; tMaxY += tDeltaY; }
            if (stepZ) { z += sz; tMaxZ += tDeltaZ; }
            tEnter = tExit;
        }
    }

    /// <summary>
    /// A passage exactly through a cell edge or corner.
    /// <paramref name="YTied"/>: the edge lies in the horizontal plane y = <paramref name="YPlane"/>;
    /// otherwise it is vertical and is crossed at height <paramref name="YAt"/>.
    /// <paramref name="SolidOnly"/>: only full solids count as cell content (sound).
    /// </summary>
    internal readonly record struct Corner(int Sx, int Sy, int Sz, bool YTied, int YPlane, double YAt, bool SolidOnly);

    /// <summary>
    /// True if a diagonal move from the cell along all axes in <paramref name="mask"/>
    /// (bit 0 = X, 1 = Y, 2 = Z) is clear whichever order the axes are taken in:
    /// no face is crossed and no cell passed on the way is opaque where it touches the edge.
    /// The cell arrived at is not examined.
    /// </summary>
    internal static bool CornerClear(ref CellReader r, int x, int y, int z, int mask, in Corner c)
    {
        for (int bit = 1; bit <= 4; bit <<= 1)
        {
            if ((mask & bit) == 0) continue;
            int nx = x, ny = y, nz = z;
            bool face;
            if (bit == 1)
            {
                nx += c.Sx;
                face = Crossed(ref r, c.Sx > 0 ? nx : x, y, z, Axis.X, c.SolidOnly);
            }
            else if (bit == 2)
            {
                ny += c.Sy;
                face = Crossed(ref r, x, c.Sy > 0 ? ny : y, z, Axis.Y, c.SolidOnly);
            }
            else
            {
                nz += c.Sz;
                face = Crossed(ref r, x, y, c.Sz > 0 ? nz : z, Axis.Z, c.SolidOnly);
            }
            if (face) return false;

            int rest = mask & ~bit;
            if (rest == 0) continue;
            if (TouchesOpaque(ref r, nx, ny, nz, in c)) return false;
            if (!CornerClear(ref r, nx, ny, nz, rest, in c)) return false;
        }
        return true;
    }

    /// <summary>Is there something on the face: for sound if <paramref name="sound"/>, else for sight.</summary>
    private static bool Crossed(ref CellReader r, int x, int y, int z, Axis axis, bool sound) =>
        sound ? r.SoundFace(x, y, z, axis) : r.SightFace(x, y, z, axis);

    private static bool TouchesOpaque(ref CellReader r, int x, int y, int z, in Corner c)
    {
        if (c.SolidOnly) return r.IsFullSolid(x, y, z);
        double h = r.OpaqueHeight(x, y, z);
        if (h >= 1) return true;
        if (h <= 0) return false;
        // A partly opaque cell: touched along its bottom edge, its top edge, or at a height on a vertical edge.
        if (c.YTied) return y >= c.YPlane;
        return c.YAt < y + h - Eps;
    }
}
