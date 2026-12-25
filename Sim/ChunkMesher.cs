using System.Numerics;
using System.Runtime.InteropServices;

namespace Sim;

/// <summary>
/// Engine-neutral triangle mesh in world coordinates. Front faces are wound
/// clockwise (Godot's convention). Positions and normals are xyz triples,
/// colours rgb triples.
/// </summary>
public sealed class MeshData
{
    public readonly List<float> Positions = new();
    public readonly List<float> Normals = new();
    public readonly List<float> Colors = new();
    public readonly List<int> Indices = new();
    /// <summary>First vertices of the four-cornered faces where an upright cut goes through something. They are to be drawn as a section, not as the side of a thing.</summary>
    public readonly List<int> Slices = new();
    /// <summary>First vertices of the upright faces with a floor or the ground at their foot, where dirt gathers. Their first two vertices are the lower ones.</summary>
    public readonly List<int> Feet = new();

    /// <summary>Empties it. The memory stays, for the next mesh.</summary>
    public void Clear()
    {
        Positions.Clear();
        Normals.Clear();
        Colors.Clear();
        Indices.Clear();
        Slices.Clear();
        Feet.Clear();
    }

    /// <summary>A number that is the same for equal meshes and, as good as always, another one for any other.</summary>
    public ulong Fingerprint()
    {
        ulong print = 14695981039346656037;
        Mix(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(Positions)));
        Mix(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(Normals)));
        Mix(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(Colors)));
        Mix(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(Indices)));
        Mix(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(Slices)));
        Mix(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(Feet)));
        return print;

        void Mix(ReadOnlySpan<byte> bytes)
        {
            print = (print ^ (ulong)bytes.Length) * 1099511628211;
            var whole = MemoryMarshal.Cast<byte, ulong>(bytes);
            foreach (ulong part in whole) print = BitOperations.RotateLeft((print ^ part) * 0x9E3779B97F4A7C15, 29);
            foreach (byte b in bytes[(whole.Length * 8)..]) print = (print ^ b) * 1099511628211;
        }
    }

    public int VertexCount => Positions.Count / 3;
    public int TriangleCount => Indices.Count / 3;
}

/// <summary>
/// Turns one chunk into a mesh. The cells are only a logical grid: thin walls
/// become thick wall segments with corner posts, and snow, sand and water get
/// one soft surface across cells (see <see cref="FillMesher"/>).
/// </summary>
public static class ChunkMesher
{
    /// <summary>Half the visual thickness of a thin wall, and the full thickness of a thin floor.</summary>
    public const float WallHalf = 0.12f;
    public const float FloorThickness = 0.12f;
    /// <summary>How far the beams under a grating (<see cref="MaterialDef.Grated"/>) reach down.</summary>
    public const float GratingBeams = 0.18f;
    /// <summary>Height of a wall that has been lowered so it does not hide what is behind it.</summary>
    public const float LowWallHeight = 0.3f;

    /// <summary>A changed block, wall or floor affects the structure mesh up to this many cells away in any direction.</summary>
    public const int StructureReach = 3;
    /// <summary>A changed cell affects the fill mesh this many cells to each side, below and above it.</summary>
    /// <remarks>
    /// Above, a heap is followed one cell beyond what the fill mesh looks at by itself, and one more has the floor on top of it:
    /// its underside decides where the corner beside the heap lies.
    /// </remarks>
    public const int ReachSide = FillMesher.ReachSide, ReachUp = FillMesher.ReachUp + 2, ReachDown = FillMesher.ReachDown + FillMesher.GapReach;
    /// <summary>Under a floor, a slab or a block the surface of a full cell is drawn this far below the top of the cell.</summary>
    public const float LidGap = FillMesher.LidGap;
    /// <summary>Hiding a cell or wall affects the structure mesh this many cells to each side, and one level up and down.</summary>
    public const int CutReachSide = StructureReach, CutReachY = 1;

    /// <summary>Size of the rounding along the free edges of blocks.</summary>
    public const float Bevel = 0.14f;
    /// <summary>Small steps drawn per cell of a staircase.</summary>
    public const int Treads = 4;

    private const float CutCapShade = 0.35f;
    /// <summary>Wall tops sit a hair below the cell top so a floor or roof laid on them does not flicker.</summary>
    private const float WallTopInset = 0.004f;

    private static readonly Int3[] Dirs =
    {
        new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1),
    };

    private const int PosX = 0, NegX = 1, PosY = 2, NegY = 3, PosZ = 4, NegZ = 5;
    private static readonly int[] SideFaces = { PosX, NegX, PosZ, NegZ };

    /// <summary>
    /// Builds all visible surfaces of one chunk. What <paramref name="cut"/> hides is left
    /// out, and whatever was sliced gets a dark cap.
    /// </summary>
    public static MeshData Build(World world, Int3 chunkCoord, Cutaway cut)
    {
        var mesh = new MeshData();
        AddStructure(mesh, world, chunkCoord, cut);
        AddFill(mesh, world, chunkCoord, cut);
        return mesh;
    }

    /// <summary>Only blocks, walls and floors. Does not depend on fill.</summary>
    public static MeshData BuildStructure(World world, Int3 chunkCoord, Cutaway cut)
    {
        var mesh = new MeshData();
        AddStructure(mesh, world, chunkCoord, cut);
        return mesh;
    }

    /// <summary>Only snow, sand and water. Depends on the structure around it, but not on lowered walls.</summary>
    /// <param name="skirts">
    /// Lets the surface hang down a little along the border of the chunk. Neighbouring chunks redrawn at different
    /// moments do not quite meet while the fill moves; this hides the crack.
    /// </param>
    public static MeshData BuildFill(World world, Int3 chunkCoord, Cutaway cut, bool skirts = false)
    {
        var mesh = new MeshData();
        AddFill(mesh, world, chunkCoord, cut, skirts);
        return mesh;
    }

    /// <summary>The same into a mesh used before, whose memory is used again. What was in it is gone.</summary>
    public static void BuildFill(MeshData into, World world, Int3 chunkCoord, Cutaway cut, bool skirts = false)
    {
        into.Clear();
        AddFill(into, world, chunkCoord, cut, skirts);
    }

    /// <summary>For tests: with level surfaces drawn cell by cell in small faces, as all others are.</summary>
    internal static MeshData BuildFillInSmallFaces(World world, Int3 chunkCoord, Cutaway cut, bool skirts = false)
    {
        var mesh = new MeshData();
        AddFill(mesh, world, chunkCoord, cut, skirts, wholeFaces: false);
        return mesh;
    }

    // The same with the cut given as a level and a box of lowered walls, see Cutaway.From.

    public static MeshData Build(World world, Int3 chunkCoord, int cutY = int.MaxValue, WallCut? wallCut = null) =>
        Build(world, chunkCoord, Cutaway.From(cutY, wallCut));
    public static MeshData BuildStructure(World world, Int3 chunkCoord, int cutY = int.MaxValue, WallCut? wallCut = null) =>
        BuildStructure(world, chunkCoord, Cutaway.From(cutY, wallCut));
    public static MeshData BuildFill(World world, Int3 chunkCoord, int cutY = int.MaxValue, WallCut? wallCut = null) =>
        BuildFill(world, chunkCoord, Cutaway.From(cutY, wallCut));

    private static void AddStructure(MeshData mesh, World world, Int3 chunkCoord, Cutaway cut)
    {
        if (!world.Chunks.TryGetValue(chunkCoord, out var chunk)) return;
        int baseX = chunkCoord.X << Chunk.Bits, baseY = chunkCoord.Y << Chunk.Bits, baseZ = chunkCoord.Z << Chunk.Bits;
        const int margin = StructureReach;
        cut = cut.Within(baseX - margin, baseZ - margin, baseX + Chunk.Mask + margin, baseZ + Chunk.Mask + margin);
        var ctx = new Context(world, mesh, cut);
        int end = cut.Area == null ? cut.Y : int.MaxValue;

        for (int ly = 0; ly < Chunk.Size && baseY + ly < end; ly++)
        for (int lz = 0; lz < Chunk.Size; lz++)
        for (int lx = 0; lx < Chunk.Size; lx++)
        {
            int i = Chunk.Index(lx, ly, lz);
            var p = new Int3(baseX + lx, baseY + ly, baseZ + lz);
            // Walls and posts may be cut with the columns next to them, so they decide for themselves.
            bool hidden = cut.IsHidden(p);
            ushort solid = chunk.Solid[i];
            if (solid != MaterialTable.Air && !hidden) ctx.EmitSolid(p, world.Materials[solid], chunk.Shape[i] == (byte)CellShape.Slab);
            if (chunk.FaceX[i] != MaterialTable.Air) ctx.EmitWall(p, Axis.X, world.Materials[chunk.FaceX[i]]);
            if (chunk.FaceZ[i] != MaterialTable.Air) ctx.EmitWall(p, Axis.Z, world.Materials[chunk.FaceZ[i]]);
            if (chunk.FaceY[i] != MaterialTable.Air && !hidden) ctx.EmitFloor(p, world.Materials[chunk.FaceY[i]]);
            ctx.EmitPost(p);
        }
    }

    /// <summary>The mesher of this thread while it is not at work. Its working memory is too large to be made anew for every chunk.</summary>
    [ThreadStatic] private static FillMesher? _idle;

    private static void AddFill(MeshData mesh, World world, Int3 chunkCoord, Cutaway cut, bool skirts = false, bool wholeFaces = true)
    {
        if (!world.Chunks.TryGetValue(chunkCoord, out var chunk)) return;
        int baseX = chunkCoord.X << Chunk.Bits, baseY = chunkCoord.Y << Chunk.Bits, baseZ = chunkCoord.Z << Chunk.Bits;
        const int margin = FillMesher.Margin;
        cut = cut.Within(baseX - margin, baseZ - margin, baseX + Chunk.Mask + margin, baseZ + Chunk.Mask + margin);
        var fill = _idle ?? new FillMesher();
        _idle = null; // if something is thrown it is not used again
        fill.Begin(world, mesh, cut, chunkCoord, skirts, wholeFaces);
        int end = cut.Area == null ? cut.Y : int.MaxValue;

        for (int ly = 0; ly < Chunk.Size && baseY + ly < end; ly++)
        {
            if (!fill.AnyNear(baseY + ly)) continue;
            fill.BeginLayer(baseY + ly);
            bool inside = ly < Chunk.Mask && cut.Area == null && cut.Front == null && baseY + ly + 1 < end;
            for (int lz = 0; lz < Chunk.Size; lz++)
            {
                int row = Chunk.Index(0, ly, lz);
                // Most rows are deep in water, up in the air or inside the ground. Quick to rule out here; the mesher would come
                // to the same result cell by cell.
                if (inside && IsDeep(chunk, row) || ly > 0 && IsOpenAir(chunk, row) || IsRock(chunk, row)) continue;
                for (int lx = 0; lx < Chunk.Size; lx++)
                {
                    int i = row + lx;
                    var p = new Int3(baseX + lx, baseY + ly, baseZ + lz);
                    if (cut.IsHidden(p)) continue;
                    if (chunk.FillAmt[i] > 0) fill.EmitFill(p);
                    else if (chunk.Solid[i] == MaterialTable.Air || chunk.Shape[i] != (byte)CellShape.Full) fill.EmitApron(p);
                }
            }
            fill.EndLayer();
        }
        fill.Release();
        _idle = fill;
    }

    /// <summary>From a cell of a chunk to the one above it.</summary>
    private const int Above = 1 << (2 * Chunk.Bits);

    /// <summary>Is every cell of a row filled so far that it carries the fill lying on it, with nothing in between?</summary>
    private static bool IsDeep(Chunk c, int row) =>
        !c.FillAmt.AsSpan(row, Chunk.Size).ContainsAnyInRange((byte)0, (byte)(FillMesher.EnoughToCarry - 1))
        && !c.FillAmt.AsSpan(row + Above, Chunk.Size).Contains((byte)0)
        && !c.FaceY.AsSpan(row + Above, Chunk.Size).ContainsAnyExcept(MaterialTable.Air)
        && !c.Solid.AsSpan(row + Above, Chunk.Size).ContainsAnyExcept(MaterialTable.Air);

    /// <summary>Is a row empty, without any ground under it?</summary>
    private static bool IsOpenAir(Chunk c, int row) =>
        !c.FillAmt.AsSpan(row, Chunk.Size).ContainsAnyExcept((byte)0)
        && !c.Solid.AsSpan(row, Chunk.Size).ContainsAnyExcept(MaterialTable.Air)
        && !c.FaceY.AsSpan(row, Chunk.Size).ContainsAnyExcept(MaterialTable.Air)
        && !c.Solid.AsSpan(row - Above, Chunk.Size).ContainsAnyExcept(MaterialTable.Air);

    /// <summary>Is a row of whole blocks? They hold no fill.</summary>
    private static bool IsRock(Chunk c, int row) =>
        !c.Solid.AsSpan(row, Chunk.Size).Contains(MaterialTable.Air) && !c.Shape.AsSpan(row, Chunk.Size).ContainsAnyExcept((byte)CellShape.Full);

    /// <summary>Height of the fill surface inside its cell, 0–1.</summary>
    public static float FillTop(byte amt, bool onSlab)
    {
        float baseH = onSlab ? 0.5f : 0f;
        return baseH + amt / 255f * (1f - baseH);
    }

    private static bool IsSlab(World w, Int3 p) => w.GetSolid(p) != MaterialTable.Air && w.GetShape(p) == CellShape.Slab;

    /// <summary>Can one stand at the very bottom of this cell: open, with a block or floor right below?</summary>
    private static bool IsLevel(World w, Int3 p) =>
        w.GetSolid(p) == MaterialTable.Air && (w.GetFace(p, Axis.Y) != MaterialTable.Air || w.IsFullSolid(p + Int3.Down));

    /// <summary>
    /// If this cell is part of a flight of half-metre steps, the direction in which it rises,
    /// as an index into the face directions; otherwise -1. A step has a surface half a metre
    /// lower on one side, and on the other one half a metre higher or, for the last step, level.
    /// Looks only at adjacent columns, and those at the corners.
    /// </summary>
    internal static int StairDirection(World w, Int3 p)
    {
        var above = p + Int3.Up;
        if (w.GetSolid(p) == MaterialTable.Air || w.GetSolid(above) != MaterialTable.Air) return -1;
        bool slab = w.GetShape(p) == CellShape.Slab;
        if (!slab && w.GetFace(above, Axis.Y) != MaterialTable.Air) return -1;

        int found = -1;
        foreach (int f in SideFaces)
        {
            Int3 up = p + Dirs[f], down = p + Dirs[f ^ 1];
            bool rises = slab
                ? IsLevel(w, down) && w.IsFullSolid(up) && w.GetSolid(up + Int3.Up) == MaterialTable.Air
                : IsSlab(w, down) && w.GetSolid(down + Int3.Up) == MaterialTable.Air && (IsSlab(w, up + Int3.Up) || IsLevel(w, up + Int3.Up));
            if (rises && !slab && RisesAcross(w, down, f)) continue; // the floor beside a flight that runs past is no step
            if (!rises || w.WallBetween(p, down) || w.WallBetween(above, up + Int3.Up)) continue;
            if (found >= 0) return -1; // a corner: no single direction
            found = f;
        }
        return found;
    }

    /// <summary>Is a half step part of a flight that rises at right angles to a direction?</summary>
    private static bool RisesAcross(World w, Int3 slab, int direction)
    {
        foreach (int f in SideFaces)
        {
            if (f == direction || f == (direction ^ 1)) continue;
            Int3 up = slab + Dirs[f], down = slab + Dirs[f ^ 1];
            if (IsLevel(w, down) && w.IsFullSolid(up) && w.GetSolid(up + Int3.Up) == MaterialTable.Air && !w.WallBetween(slab, down) && !w.WallBetween(slab + Int3.Up, up + Int3.Up)) return true;
        }
        return false;
    }

    /// <summary>
    /// Height of the drawn surface for someone at this position, if they are on a staircase or
    /// right next to one; otherwise null. Movement goes from cell centre to cell centre, up to
    /// a quarter of a metre above the treads, so a viewer uses this to keep feet on the ground.
    /// </summary>
    public static float? StairSurface(World w, double x, double y, double z)
    {
        int cx = (int)Math.Floor(x), cz = (int)Math.Floor(z);
        for (int cy = (int)Math.Floor(y + 0.5); cy >= (int)Math.Floor(y) - 1; cy--)
        {
            var p = new Int3(cx, cy, cz);
            int f = StairDirection(w, p);
            if (f >= 0)
            {
                float top = cy + (IsSlab(w, p) ? 0.5f : 1f);
                double along = Dirs[f].X != 0 ? x - cx : z - cz;
                if (Dirs[f].X + Dirs[f].Z < 0) along = 1 - along;
                return top - 0.5f + 0.5f * (float)along;
            }
            // The open cell on top of a step is not a landing: the step itself comes next.
            if (!IsLevel(w, p) || Math.Abs(y - cy) > 0.5 || StairDirection(w, p + Int3.Down) >= 0) continue;
            foreach (int side in SideFaces)
            {
                // Stairs going up from here, or arriving here from below.
                var n = p + Dirs[side];
                if (StairDirection(w, n) == side || StairDirection(w, n + Int3.Down) == (side ^ 1)) return cy;
            }
        }
        return null;
    }

    /// <summary>
    /// Does a block touch another one at its side that is hidden by the cut? Such blocks keep
    /// square edges, so that the slice is flat and closed.
    /// </summary>
    internal static bool SlicedBeside(World w, in Cutaway cut, Int3 p)
    {
        if (cut.Front == null && (cut.Area == null || p.Y < cut.Y)) return false;
        foreach (int f in SideFaces)
            if (cut.IsHidden(p + Dirs[f]) && w.IsFullSolid(p + Dirs[f])) return true;
        return false;
    }

    private sealed class Context(World world, MeshData mesh, Cutaway cut)
    {
        private bool Visible(Int3 p) => !cut.IsHidden(p);
        /// <summary>Does one stand on something in this cell: a block below or a floor?</summary>
        private bool HasGround(Int3 p) => world.IsFullSolid(p + Int3.Down) || world.GetFace(p, Axis.Y) != MaterialTable.Air;
        /// <summary>Is this cell gone because of the upright cut? A cut around a building hides its neighbours sideways as well, but that is no section.</summary>
        private bool InSection(Int3 p) => cut.Front is { } front && front.Hides(p.X, p.Z);
        private bool Occludes(Int3 p) => !cut.IsHidden(p) && world.IsFullSolid(p);

        // ---- blocks ----

        public void EmitSolid(Int3 p, MaterialDef mat, bool slab)
        {
            var above = p + Int3.Up;
            if (Visible(above) || world.GetSolid(above) == MaterialTable.Air)
            {
                int stair = StairDirection(world, p);
                if (stair >= 0)
                {
                    EmitStair(p, mat, stair);
                    return;
                }
            }

            float top = p.Y + (slab ? 0.5f : 1f);
            bool open = !slab && !Occludes(above);
            float cap = open && !Visible(above) && world.GetSolid(above) != MaterialTable.Air ? CutCapShade : 1f;
            bool px = false, nx = false, pz = false, nz = false;
            if (open && cap == 1f && world.GetSolid(above) == MaterialTable.Air && world.GetFace(above, Axis.Y) == MaterialTable.Air
                && !SlicedBeside(world, cut, p))
            {
                px = FreeEdge(p, PosX); nx = FreeEdge(p, NegX); pz = FreeEdge(p, PosZ); nz = FreeEdge(p, NegZ);
            }

            foreach (int f in SideFaces)
            {
                if (Occludes(p + Dirs[f])) continue;
                bool rounded = f switch { PosX => px, NegX => nx, PosZ => pz, _ => nz };
                // Where the block next to it was cut away, this side is a slice like the caps on top.
                bool sliced = world.IsFullSolid(p + Dirs[f]);
                float side = sliced ? CutCapShade : 1f;
                if (sliced && InSection(p + Dirs[f])) mesh.Slices.Add(mesh.VertexCount);
                else if (!sliced && HasGround(p + Dirs[f])) mesh.Feet.Add(mesh.VertexCount);
                BoxFace(f, p.X, p.Y, p.Z, p.X + 1, rounded ? top - Bevel : top, p.Z + 1, mat.R * side, mat.G * side, mat.B * side);
            }
            if (!Occludes(p + Int3.Down)) BoxFace(NegY, p.X, p.Y, p.Z, p.X + 1, top, p.Z + 1, mat.R, mat.G, mat.B);
            if (!slab && !open) return;
            // A floor lying on the block has its top in the same plane.
            if (!slab && Visible(above) && world.GetFace(above, Axis.Y) != MaterialTable.Air) return;

            float x0 = p.X + (nx ? Bevel : 0f), x1 = p.X + 1 - (px ? Bevel : 0f);
            float z0 = p.Z + (nz ? Bevel : 0f), z1 = p.Z + 1 - (pz ? Bevel : 0f);
            // Bits: the corners at (low x, low z), (high x, low z), (low x, high z), (high x, high z).
            int mitres = 0;
            if (open && cap == 1f)
                for (int c = 0; c < 4; c++)
                    if (InnerCorner(p, (c & 1) == 0 ? NegX : PosX, (c & 2) == 0 ? NegZ : PosZ)) mitres |= 1 << c;
            if (mitres == 0)
            {
                BoxFace(PosY, x0, p.Y, z0, x1, top, z1, mat.R * cap, mat.G * cap, mat.B * cap);
            }
            else
            {
                float Inset(int c) => (mitres & (1 << c)) != 0 ? Bevel : 0f;
                float za = p.Z + Bevel, zb = p.Z + 1 - Bevel;
                BoxFace(PosY, x0, p.Y, za, x1, top, zb, mat.R, mat.G, mat.B);
                if (!nz) BoxFace(PosY, x0 + Inset(0), p.Y, z0, x1 - Inset(1), top, za, mat.R, mat.G, mat.B);
                if (!pz) BoxFace(PosY, x0 + Inset(2), p.Y, zb, x1 - Inset(3), top, z1, mat.R, mat.G, mat.B);
                for (int c = 0; c < 4; c++)
                    if ((mitres & (1 << c)) != 0) Mitre(p, mat, top, (c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1);
            }
            if (nx) Round(p, mat, top, NegX, p.X, p.Z, x0, z0, nz, p.X, p.Z + 1, x0, z1, pz);
            if (px) Round(p, mat, top, PosX, p.X + 1, p.Z + 1, x1, z1, pz, p.X + 1, p.Z, x1, z0, nz);
            if (nz) Round(p, mat, top, NegZ, p.X + 1, p.Z, x1, z0, px, p.X, p.Z, x0, z0, nx);
            if (pz) Round(p, mat, top, PosZ, p.X, p.Z + 1, x0, z1, nx, p.X + 1, p.Z + 1, x1, z1, px);
        }

        /// <summary>Is this side of a block's top an outer edge, with nothing standing on or against it?</summary>
        private bool FreeEdge(Int3 p, int face)
        {
            var n = p + Dirs[face];
            return world.GetSolid(n) == MaterialTable.Air && world.GetSolid(n + Int3.Up) == MaterialTable.Air
                && !world.WallBetween(p, n) && !world.WallBetween(p + Int3.Up, n + Int3.Up)
                && world.GetFace(n + Int3.Up, Axis.Y) == MaterialTable.Air;
        }

        /// <summary>A block whose top is open and has nothing lying on it, so that its free edges are rounded.</summary>
        private bool HasRoundedTop(Int3 p)
        {
            var above = p + Int3.Up;
            return world.IsFullSolid(p) && Visible(p) && world.GetSolid(above) == MaterialTable.Air
                && world.GetFace(above, Axis.Y) == MaterialTable.Air && StairDirection(world, p) < 0
                && !SlicedBeside(world, cut, p);
        }

        /// <summary>
        /// Do the rounded edges of the blocks on two sides of this one meet at its corner?
        /// That is the inside corner of a pit, where the block itself has no free edge.
        /// </summary>
        private bool InnerCorner(Int3 p, int faceX, int faceZ)
        {
            Int3 besideX = p + Dirs[faceX], besideZ = p + Dirs[faceZ];
            return world.IsFullSolid(besideX) && world.IsFullSolid(besideZ)
                && world.GetSolid(besideX + Dirs[faceZ]) == MaterialTable.Air
                && HasRoundedTop(p) && HasRoundedTop(besideX) && HasRoundedTop(besideZ)
                && FreeEdge(besideX, faceZ) && FreeEdge(besideZ, faceX);
        }

        /// <summary>The piece of an inner corner that joins the two rounded edges ending there.</summary>
        private void Mitre(Int3 p, MaterialDef mat, float top, int sx, int sz)
        {
            float cx = p.X + (sx > 0 ? 1 : 0), cz = p.Z + (sz > 0 ? 1 : 0);
            float ix = cx - sx * Bevel, iz = cz - sz * Bevel;
            int v = mesh.VertexCount;
            Vertex(cx, top - Bevel, cz, sx * 0.70710678f, 0, sz * 0.70710678f, mat.R, mat.G, mat.B);
            Vertex(ix, top, cz, 0, 1, 0, mat.R, mat.G, mat.B);
            Vertex(ix, top, iz, 0, 1, 0, mat.R, mat.G, mat.B);
            Vertex(cx, top, iz, 0, 1, 0, mat.R, mat.G, mat.B);
            bool flip = sx * sz > 0;
            mesh.Indices.Add(v); mesh.Indices.Add(flip ? v + 1 : v + 2); mesh.Indices.Add(flip ? v + 2 : v + 1);
            mesh.Indices.Add(v); mesh.Indices.Add(flip ? v + 2 : v + 3); mesh.Indices.Add(flip ? v + 3 : v + 2);
        }

        /// <summary>
        /// The rounded edge along one side of a block's top, from its left to its right end as
        /// seen from outside. Outer points lie on the side of the block, inner ones on the top.
        /// </summary>
        private void Round(Int3 p, MaterialDef mat, float top, int face,
            float outAx, float outAz, float inAx, float inAz, bool cornerA,
            float outBx, float outBz, float inBx, float inBz, bool cornerB)
        {
            var d = Dirs[face];
            // At an outer corner two rounded edges share the diagonal, so they share its normal too.
            var (ax, az) = Outward(cornerA, inAx - outAx, inAz - outAz);
            var (bx, bz) = Outward(cornerB, inBx - outBx, inBz - outBz);
            float low = top - Bevel;
            int v = mesh.VertexCount;
            Vertex(outAx, low, outAz, ax, 0, az, mat.R, mat.G, mat.B);
            Vertex(outBx, low, outBz, bx, 0, bz, mat.R, mat.G, mat.B);
            Vertex(inBx, top, inBz, 0, 1, 0, mat.R, mat.G, mat.B);
            Vertex(inAx, top, inAz, 0, 1, 0, mat.R, mat.G, mat.B);
            mesh.Indices.Add(v); mesh.Indices.Add(v + 2); mesh.Indices.Add(v + 1);
            mesh.Indices.Add(v); mesh.Indices.Add(v + 3); mesh.Indices.Add(v + 2);

            // Where the edge runs into another block, close the little triangle at its end.
            if (!cornerA) End(outAx, outAz, inAx, inAz, outBx - outAx, outBz - outAz, flip: false);
            if (!cornerB) End(outBx, outBz, inBx, inBz, outAx - outBx, outAz - outBz, flip: true);

            (float, float) Outward(bool corner, float ix, float iz) =>
                corner ? (-ix / Bevel * 0.70710678f, -iz / Bevel * 0.70710678f) : (d.X, d.Z);

            void End(float ox, float oz, float ix, float iz, float nx, float nz, bool flip)
            {
                // The next block along the edge continues it if the same side of that one is
                // free too, or joins it to the edge around the corner.
                var next = new Int3(p.X - (int)nx, p.Y, p.Z - (int)nz);
                if (HasRoundedTop(next) && FreeEdge(next, face)) return;
                int back = nx > 0 ? PosX : nx < 0 ? NegX : nz > 0 ? PosZ : NegZ;
                if (d.X != 0 ? InnerCorner(next, face, back) : InnerCorner(next, back, face)) return;
                int e = mesh.VertexCount;
                Vertex(ox, low, oz, nx, 0, nz, mat.R, mat.G, mat.B);
                Vertex(ix, top, iz, nx, 0, nz, mat.R, mat.G, mat.B);
                Vertex(ox, top, oz, nx, 0, nz, mat.R, mat.G, mat.B);
                mesh.Indices.Add(e); mesh.Indices.Add(flip ? e + 1 : e + 2); mesh.Indices.Add(flip ? e + 2 : e + 1);
            }
        }

        /// <summary>
        /// A cell of a staircase: <see cref="Treads"/> small steps rising towards <paramref name="face"/>,
        /// from the level of the lower neighbour to the top of this cell.
        /// </summary>
        private void EmitStair(Int3 p, MaterialDef mat, int face)
        {
            float top = p.Y + (IsSlab(world, p) ? 0.5f : 1f);
            var d = Dirs[face];
            int front = face ^ 1; // the opposite direction
            float riser = 0.88f;
            var (left, right) = d.X != 0 ? (NegZ, PosZ) : (NegX, PosX);

            for (int k = 0; k < Treads; k++)
            {
                float h = top - 0.5f + 0.5f * (k + 1) / Treads;
                float from = k / (float)Treads, to = (k + 1) / (float)Treads;
                if (d.X + d.Z < 0) (from, to) = (1 - to, 1 - from);
                float x0 = p.X, x1 = p.X + 1, z0 = p.Z, z1 = p.Z + 1;
                if (d.X != 0) { x0 = p.X + from; x1 = p.X + to; }
                else { z0 = p.Z + from; z1 = p.Z + to; }

                BoxFace(PosY, x0, p.Y, z0, x1, h, z1, mat.R, mat.G, mat.B);
                float foot = k == 0 ? p.Y : h - 0.5f / Treads;
                BoxFace(front, x0, foot, z0, x1, h, z1, mat.R * riser, mat.G * riser, mat.B * riser);
                Flank(left);
                Flank(right);

                void Flank(int side)
                {
                    var n = p + Dirs[side];
                    if (!Occludes(n))
                    {
                        BoxFace(side, x0, p.Y, z0, x1, h, z1, mat.R, mat.G, mat.B);
                    }
                    else if (h < p.Y + 1 && StairDirection(world, n) != face)
                    {
                        // The side of the block next to the stairs shows above the treads.
                        var other = world.Materials[world.GetSolid(n)];
                        var (nx0, nx1, nz0, nz1) = side switch
                        {
                            PosX => (x1, x1 + 1, z0, z1),
                            NegX => (x0 - 1, x0, z0, z1),
                            PosZ => (x0, x1, z1, z1 + 1),
                            _ => (x0, x1, z0 - 1, z0),
                        };
                        BoxFace(side ^ 1, nx0, h, nz0, nx1, p.Y + 1, nz1, other.R, other.G, other.B);
                    }
                }
            }
            if (!Occludes(p + d)) BoxFace(face, p.X, p.Y, p.Z, p.X + 1, top, p.Z + 1, mat.R, mat.G, mat.B);
            if (!Occludes(p + Int3.Down)) BoxFace(NegY, p.X, p.Y, p.Z, p.X + 1, top, p.Z + 1, mat.R, mat.G, mat.B);
        }

        // ---- thin walls and floors ----

        private bool HasWall(Int3 p, Axis axis) => world.GetFace(p, axis) != MaterialTable.Air;

        /// <summary>Wall segment between its two corner posts.</summary>
        public void EmitWall(Int3 p, Axis axis, MaterialDef mat)
        {
            if (cut.IsWallHidden(p, axis)) return;
            bool low = cut.IsWallLow(p, axis);
            float top = p.Y + (low ? LowWallHeight : 1f);
            float x0, x1, z0, z1;
            int sideA, sideB;
            if (axis == Axis.X)
            {
                x0 = p.X - WallHalf; x1 = p.X + WallHalf; z0 = p.Z + WallHalf; z1 = p.Z + 1 - WallHalf;
                sideA = PosX; sideB = NegX;
            }
            else
            {
                x0 = p.X + WallHalf; x1 = p.X + 1 - WallHalf; z0 = p.Z - WallHalf; z1 = p.Z + WallHalf;
                sideA = PosZ; sideB = NegZ;
            }
            if (HasGround(p)) mesh.Feet.Add(mesh.VertexCount);
            BoxFace(sideA, x0, p.Y, z0, x1, top, z1, mat.R, mat.G, mat.B);
            if (HasGround(p + Dirs[sideB])) mesh.Feet.Add(mesh.VertexCount);
            BoxFace(sideB, x0, p.Y, z0, x1, top, z1, mat.R, mat.G, mat.B);

            bool continues = HasWall(p + Int3.Up, axis);
            if (continues && !low && !cut.IsWallHidden(p + Int3.Up, axis)) return;
            float k = continues || low ? CutCapShade : 1f;
            BoxFace(PosY, x0, p.Y, z0, x1, top - WallTopInset, z1, mat.R * k, mat.G * k, mat.B * k);
        }

        /// <summary>How tall the wall segment on a face is drawn: 0 if there is none or it is hidden.</summary>
        private float WallHeight(Int3 p, Axis axis) =>
            !HasWall(p, axis) || cut.IsWallHidden(p, axis) ? 0f : cut.IsWallLow(p, axis) ? LowWallHeight : 1f;

        /// <summary>
        /// Material of the corner post at the low-X, low-Z vertical edge of a cell, or 0. Only
        /// walls drawn at least <paramref name="height"/> tall count.
        /// </summary>
        private ushort PostMaterial(Int3 p, float height)
        {
            ushort xa = Material(p, Axis.X), xb = Material(new Int3(p.X, p.Y, p.Z - 1), Axis.X);
            ushort za = Material(p, Axis.Z), zb = Material(new Int3(p.X - 1, p.Y, p.Z), Axis.Z);
            // A wall running straight through wins over one that merely butts into it.
            if (xa != MaterialTable.Air && xb != MaterialTable.Air) return xa;
            if (za != MaterialTable.Air && zb != MaterialTable.Air) return za;
            return xa != MaterialTable.Air ? xa : za != MaterialTable.Air ? za : xb != MaterialTable.Air ? xb : zb;

            ushort Material(Int3 q, Axis axis) => WallHeight(q, axis) >= height ? world.GetFace(q, axis) : MaterialTable.Air;
        }

        /// <summary>
        /// Square post where walls meet or end; it fills the corner the wall segments leave open.
        /// It is as tall as the tallest of them, so that a fence running up to a cut house stays closed.
        /// </summary>
        public void EmitPost(Int3 p)
        {
            Int3 west = new(p.X - 1, p.Y, p.Z), north = new(p.X, p.Y, p.Z - 1);
            float xa = WallHeight(p, Axis.X), xb = WallHeight(north, Axis.X);
            float za = WallHeight(p, Axis.Z), zb = WallHeight(west, Axis.Z);
            float height = Math.Max(Math.Max(xa, xb), Math.Max(za, zb));
            if (height == 0f) return;
            var mat = world.Materials[PostMaterial(p, height)];
            float x0 = p.X - WallHalf, x1 = p.X + WallHalf, z0 = p.Z - WallHalf, z1 = p.Z + WallHalf;
            float top = p.Y + height;

            if (cut.Front is { } front)
            {
                // Where a wall runs on through an upright cut, its end is a slice like all the others.
                bool Sliced(Int3 q, Axis axis, float shown) => shown == 0f && front.Across != axis && HasWall(q, axis);
                if (za < height) Face(PosX, Sliced(p, Axis.Z, za));
                if (zb < height) Face(NegX, Sliced(west, Axis.Z, zb));
                if (xa < height) Face(PosZ, Sliced(p, Axis.X, xa));
                if (xb < height) Face(NegZ, Sliced(north, Axis.X, xb));
                void Face(int f, bool slice)
                {
                    if (slice) mesh.Slices.Add(mesh.VertexCount);
                    else MarkFoot(f);
                    float c = slice ? CutCapShade : 1f;
                    BoxFace(f, x0, p.Y, z0, x1, top, z1, mat.R * c, mat.G * c, mat.B * c);
                }
            }
            else
            {
            // A side is hidden where a wall segment of the same height runs off in that direction.
            if (za < height) { MarkFoot(PosX); BoxFace(PosX, x0, p.Y, z0, x1, top, z1, mat.R, mat.G, mat.B); }
            if (zb < height) { MarkFoot(NegX); BoxFace(NegX, x0, p.Y, z0, x1, top, z1, mat.R, mat.G, mat.B); }
            if (xa < height) { MarkFoot(PosZ); BoxFace(PosZ, x0, p.Y, z0, x1, top, z1, mat.R, mat.G, mat.B); }
            if (xb < height) { MarkFoot(NegZ); BoxFace(NegZ, x0, p.Y, z0, x1, top, z1, mat.R, mat.G, mat.B); }
            }

            // A post stands on the corner of four cells; each of its sides looks into two of them.
            void MarkFoot(int f)
            {
                var (a, b) = f switch { PosX => (p, north), NegX => (west, west + Dirs[NegZ]), PosZ => (p, west), _ => (north, north + Dirs[NegX]) };
                if (HasGround(a) || HasGround(b)) mesh.Feet.Add(mesh.VertexCount);
            }

            bool low = height < 1f;
            Int3 up = p + Int3.Up, westUp = west + Int3.Up, northUp = north + Int3.Up;
            bool shownAbove = WallHeight(up, Axis.X) > 0f || WallHeight(northUp, Axis.X) > 0f
                || WallHeight(up, Axis.Z) > 0f || WallHeight(westUp, Axis.Z) > 0f;
            if (shownAbove && !low) return;
            // Dark if the walls it belongs to were sliced here, not if they merely end at a building that was.
            bool sliced = low
                || (HasWall(up, Axis.X) || HasWall(northUp, Axis.X) || HasWall(up, Axis.Z) || HasWall(westUp, Axis.Z))
                && (xa == height && cut.BelongsToWall(p, Axis.X) || xb == height && cut.BelongsToWall(north, Axis.X)
                    || za == height && cut.BelongsToWall(p, Axis.Z) || zb == height && cut.BelongsToWall(west, Axis.Z));
            float k = sliced ? CutCapShade : 1f;
            BoxFace(PosY, x0, p.Y, z0, x1, top - WallTopInset, z1, mat.R * k, mat.G * k, mat.B * k);
        }

        /// <summary>Thin floor hanging just below the bottom plane of the cell, so its top is level with y.</summary>
        public void EmitFloor(Int3 p, MaterialDef mat)
        {
            if (mat.Grated)
            {
                EmitGrating(p, mat);
                return;
            }
            float y0 = p.Y - FloorThickness, y1 = p.Y;
            BoxFace(PosY, p.X, y0, p.Z, p.X + 1, y1, p.Z + 1, mat.R, mat.G, mat.B);
            if (Occludes(p + Int3.Down)) return; // on a block: its sides are where those of the block are
            foreach (int f in SideFaces)
            {
                bool continues = world.Materials.Closes(world.GetFace(p + Dirs[f], Axis.Y));
                if (continues && Visible(p + Dirs[f])) continue;
                float k = continues ? CutCapShade : 0.8f;
                if (continues && InSection(p + Dirs[f])) mesh.Slices.Add(mesh.VertexCount);
                BoxFace(f, p.X, y0, p.Z, p.X + 1, y1, p.Z + 1, mat.R * k, mat.G * k, mat.B * k);
            }
        }

        /// <summary>Flat bars with a thin one across every quarter of a metre, on two beams per cell.</summary>
        private void EmitGrating(Int3 p, MaterialDef mat)
        {
            const float bar = 0.018f, high = 0.05f;
            for (int i = 0; i < 10; i++) Bar(p.X, p.Z + (i + 0.5f) / 10 - bar / 2, p.X + 1, p.Z + (i + 0.5f) / 10 + bar / 2, high, false);
            for (int i = 0; i < 4; i++) Bar(p.X + (i + 0.5f) / 4 - bar / 2, p.Z, p.X + (i + 0.5f) / 4 + bar / 2, p.Z + 1, 0.02f, true);
            Bar(p.X, p.Z, p.X + 0.05f, p.Z + 1, GratingBeams, true);
            Bar(p.X + 0.95f, p.Z, p.X + 1, p.Z + 1, GratingBeams, true);

            void Bar(float x0, float z0, float x1, float z1, float deep, bool alongZ)
            {
                float y0 = p.Y - deep, y1 = p.Y;
                BoxFace(PosY, x0, y0, z0, x1, y1, z1, mat.R, mat.G, mat.B);
                foreach (int f in SideFaces)
                    if (Dirs[f].X != 0 == alongZ) BoxFace(f, x0, y0, z0, x1, y1, z1, mat.R * 0.8f, mat.G * 0.8f, mat.B * 0.8f);
                BoxFace(NegY, x0, y0, z0, x1, y1, z1, mat.R * 0.6f, mat.G * 0.6f, mat.B * 0.6f);
            }
        }

        // ---- primitives ----

        /// <summary>One face of an axis-aligned box.</summary>
        private void BoxFace(int face, float x0, float y0, float z0, float x1, float y1, float z1, float r, float g, float b)
        {
            var d = Dirs[face];
            switch (face)
            {
                case PosX: Quad(x1, y0, z1, x1, y0, z0, x1, y1, z0, x1, y1, z1, d.X, d.Y, d.Z, r, g, b); break;
                case NegX: Quad(x0, y0, z0, x0, y0, z1, x0, y1, z1, x0, y1, z0, d.X, d.Y, d.Z, r, g, b); break;
                case PosY: Quad(x0, y1, z0, x0, y1, z1, x1, y1, z1, x1, y1, z0, d.X, d.Y, d.Z, r, g, b); break;
                case NegY: Quad(x0, y0, z0, x1, y0, z0, x1, y0, z1, x0, y0, z1, d.X, d.Y, d.Z, r, g, b); break;
                case PosZ: Quad(x0, y0, z1, x1, y0, z1, x1, y1, z1, x0, y1, z1, d.X, d.Y, d.Z, r, g, b); break;
                default: Quad(x1, y0, z0, x0, y0, z0, x0, y1, z0, x1, y1, z0, d.X, d.Y, d.Z, r, g, b); break;
            }
        }

        /// <summary>Quad with corners given counter-clockwise as seen from outside.</summary>
        private void Quad(
            float ax, float ay, float az, float bx, float by, float bz,
            float cx, float cy, float cz, float dx, float dy, float dz,
            float nx, float ny, float nz, float r, float g, float b)
        {
            int start = mesh.VertexCount;
            Vertex(ax, ay, az, nx, ny, nz, r, g, b);
            Vertex(bx, by, bz, nx, ny, nz, r, g, b);
            Vertex(cx, cy, cz, nx, ny, nz, r, g, b);
            Vertex(dx, dy, dz, nx, ny, nz, r, g, b);
            // Reversed order: clockwise front faces.
            mesh.Indices.Add(start); mesh.Indices.Add(start + 2); mesh.Indices.Add(start + 1);
            mesh.Indices.Add(start); mesh.Indices.Add(start + 3); mesh.Indices.Add(start + 2);
        }

        private void Vertex(float x, float y, float z, float nx, float ny, float nz, float r, float g, float b)
        {
            mesh.Positions.Add(x); mesh.Positions.Add(y); mesh.Positions.Add(z);
            mesh.Normals.Add(nx); mesh.Normals.Add(ny); mesh.Normals.Add(nz);
            mesh.Colors.Add(r); mesh.Colors.Add(g); mesh.Colors.Add(b);
        }
    }
}
