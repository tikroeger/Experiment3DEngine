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
    /// <summary>Height of a wall that has been lowered so it does not hide what is behind it.</summary>
    public const float LowWallHeight = 0.3f;

    /// <summary>A changed cell affects the mesh this many cells to each side, below and above it.</summary>
    public const int ReachSide = FillMesher.ReachSide, ReachUp = FillMesher.ReachUp, ReachDown = FillMesher.ReachDown;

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
    /// Builds all visible surfaces of one chunk. Cells at or above <paramref name="cutY"/>
    /// are left out, and whatever was sliced gets a dark cap. Thin walls covered by
    /// <paramref name="wallCut"/> are lowered or left out.
    /// </summary>
    public static MeshData Build(World world, Int3 chunkCoord, int cutY = int.MaxValue, WallCut? wallCut = null)
    {
        var mesh = new MeshData();
        AddStructure(mesh, world, chunkCoord, cutY, wallCut ?? WallCut.None);
        AddFill(mesh, world, chunkCoord, cutY);
        return mesh;
    }

    /// <summary>Only blocks, walls and floors. Does not depend on fill.</summary>
    public static MeshData BuildStructure(World world, Int3 chunkCoord, int cutY = int.MaxValue, WallCut? wallCut = null)
    {
        var mesh = new MeshData();
        AddStructure(mesh, world, chunkCoord, cutY, wallCut ?? WallCut.None);
        return mesh;
    }

    /// <summary>Only snow, sand and water. Depends on the structure around it, but not on lowered walls.</summary>
    public static MeshData BuildFill(World world, Int3 chunkCoord, int cutY = int.MaxValue)
    {
        var mesh = new MeshData();
        AddFill(mesh, world, chunkCoord, cutY);
        return mesh;
    }

    private static void AddStructure(MeshData mesh, World world, Int3 chunkCoord, int cutY, WallCut wallCut)
    {
        if (!world.Chunks.TryGetValue(chunkCoord, out var chunk)) return;
        int baseX = chunkCoord.X << Chunk.Bits, baseY = chunkCoord.Y << Chunk.Bits, baseZ = chunkCoord.Z << Chunk.Bits;
        var ctx = new Context(world, mesh, cutY, wallCut);

        for (int ly = 0; ly < Chunk.Size && baseY + ly < cutY; ly++)
        for (int lz = 0; lz < Chunk.Size; lz++)
        for (int lx = 0; lx < Chunk.Size; lx++)
        {
            int i = Chunk.Index(lx, ly, lz);
            var p = new Int3(baseX + lx, baseY + ly, baseZ + lz);
            ushort solid = chunk.Solid[i];
            if (solid != MaterialTable.Air) ctx.EmitSolid(p, world.Materials[solid], chunk.Shape[i] == (byte)CellShape.Slab);
            if (chunk.FaceX[i] != MaterialTable.Air) ctx.EmitWall(p, Axis.X, world.Materials[chunk.FaceX[i]]);
            if (chunk.FaceZ[i] != MaterialTable.Air) ctx.EmitWall(p, Axis.Z, world.Materials[chunk.FaceZ[i]]);
            if (chunk.FaceY[i] != MaterialTable.Air) ctx.EmitFloor(p, world.Materials[chunk.FaceY[i]]);
            ctx.EmitPost(p);
        }
    }

    private static void AddFill(MeshData mesh, World world, Int3 chunkCoord, int cutY)
    {
        if (!world.Chunks.TryGetValue(chunkCoord, out var chunk)) return;
        int baseX = chunkCoord.X << Chunk.Bits, baseY = chunkCoord.Y << Chunk.Bits, baseZ = chunkCoord.Z << Chunk.Bits;
        var fill = new FillMesher(world, mesh, cutY, chunkCoord);

        for (int ly = 0; ly < Chunk.Size && baseY + ly < cutY; ly++)
        {
            fill.BeginLayer(baseY + ly);
            for (int lz = 0; lz < Chunk.Size; lz++)
            for (int lx = 0; lx < Chunk.Size; lx++)
            {
                int i = Chunk.Index(lx, ly, lz);
                var p = new Int3(baseX + lx, baseY + ly, baseZ + lz);
                if (chunk.FillAmt[i] > 0) fill.EmitFill(p);
                else if (chunk.Solid[i] == MaterialTable.Air || chunk.Shape[i] != (byte)CellShape.Full) fill.EmitApron(p);
            }
        }
    }

    /// <summary>Height of the fill surface inside its cell, 0–1.</summary>
    public static float FillTop(byte amt, bool onSlab)
    {
        float baseH = onSlab ? 0.5f : 0f;
        return baseH + amt / 255f * (1f - baseH);
    }

    private sealed class Context(World world, MeshData mesh, int cutY, WallCut wallCut)
    {
        private bool Visible(Int3 p) => p.Y < cutY;
        private bool Occludes(Int3 p) => p.Y < cutY && world.IsFullSolid(p);

        // ---- blocks ----

        public void EmitSolid(Int3 p, MaterialDef mat, bool slab)
        {
            float top = slab ? 0.5f : 1f;
            for (int f = 0; f < 6; f++)
            {
                var n = p + Dirs[f];
                float k = 1f;
                if (f == PosY)
                {
                    if (!slab)
                    {
                        if (Occludes(n)) continue;
                        if (!Visible(n) && world.GetSolid(n) != MaterialTable.Air) k = CutCapShade;
                    }
                }
                else if (Occludes(n))
                {
                    continue;
                }
                BoxFace(f, p.X, p.Y, p.Z, p.X + 1, p.Y + top, p.Z + 1, mat.R * k, mat.G * k, mat.B * k);
            }
        }

        // ---- thin walls and floors ----

        private bool HasWall(Int3 p, Axis axis) => world.GetFace(p, axis) != MaterialTable.Air;

        /// <summary>Wall segment between its two corner posts.</summary>
        public void EmitWall(Int3 p, Axis axis, MaterialDef mat)
        {
            if (wallCut.IsHidden(p)) return;
            bool low = wallCut.IsLow(p);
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
            BoxFace(sideA, x0, p.Y, z0, x1, top, z1, mat.R, mat.G, mat.B);
            BoxFace(sideB, x0, p.Y, z0, x1, top, z1, mat.R, mat.G, mat.B);

            bool continues = HasWall(p + Int3.Up, axis);
            if (continues && !low && WallShownAbove(p)) return;
            float k = continues || low ? CutCapShade : 1f;
            BoxFace(PosY, x0, p.Y, z0, x1, top - WallTopInset, z1, mat.R * k, mat.G * k, mat.B * k);
        }

        /// <summary>Is the wall cell above this one drawn, so that this one needs no top?</summary>
        private bool WallShownAbove(Int3 p) => p.Y + 1 < cutY && !wallCut.IsHidden(p + Int3.Up);

        /// <summary>Material of the corner post at the low-X, low-Z vertical edge of a cell, or 0.</summary>
        private ushort PostMaterial(Int3 p)
        {
            ushort xa = world.GetFace(p, Axis.X), xb = world.GetFace(new Int3(p.X, p.Y, p.Z - 1), Axis.X);
            ushort za = world.GetFace(p, Axis.Z), zb = world.GetFace(new Int3(p.X - 1, p.Y, p.Z), Axis.Z);
            // A wall running straight through wins over one that merely butts into it.
            if (xa != MaterialTable.Air && xb != MaterialTable.Air) return xa;
            if (za != MaterialTable.Air && zb != MaterialTable.Air) return za;
            return xa != MaterialTable.Air ? xa : za != MaterialTable.Air ? za : xb != MaterialTable.Air ? xb : zb;
        }

        /// <summary>Square post where walls meet or end; it fills the corner the wall segments leave open.</summary>
        public void EmitPost(Int3 p)
        {
            if (wallCut.IsHidden(p)) return;
            bool low = wallCut.IsLow(p);
            ushort id = PostMaterial(p);
            if (id == MaterialTable.Air) return;
            var mat = world.Materials[id];
            float x0 = p.X - WallHalf, x1 = p.X + WallHalf, z0 = p.Z - WallHalf, z1 = p.Z + WallHalf;
            float top = p.Y + (low ? LowWallHeight : 1f);

            // A side is hidden where a wall segment runs off in that direction.
            if (!HasWall(p, Axis.Z)) BoxFace(PosX, x0, p.Y, z0, x1, top, z1, mat.R, mat.G, mat.B);
            if (!HasWall(new Int3(p.X - 1, p.Y, p.Z), Axis.Z)) BoxFace(NegX, x0, p.Y, z0, x1, top, z1, mat.R, mat.G, mat.B);
            if (!HasWall(p, Axis.X)) BoxFace(PosZ, x0, p.Y, z0, x1, top, z1, mat.R, mat.G, mat.B);
            if (!HasWall(new Int3(p.X, p.Y, p.Z - 1), Axis.X)) BoxFace(NegZ, x0, p.Y, z0, x1, top, z1, mat.R, mat.G, mat.B);

            bool continues = PostMaterial(p + Int3.Up) != MaterialTable.Air;
            if (continues && !low && WallShownAbove(p)) return;
            float k = continues || low ? CutCapShade : 1f;
            BoxFace(PosY, x0, p.Y, z0, x1, top - WallTopInset, z1, mat.R * k, mat.G * k, mat.B * k);
        }

        /// <summary>Thin floor hanging just below the bottom plane of the cell, so its top is level with y.</summary>
        public void EmitFloor(Int3 p, MaterialDef mat)
        {
            float y0 = p.Y - FloorThickness, y1 = p.Y;
            BoxFace(PosY, p.X, y0, p.Z, p.X + 1, y1, p.Z + 1, mat.R, mat.G, mat.B);
            foreach (int f in SideFaces)
            {
                if (world.GetFace(p + Dirs[f], Axis.Y) != MaterialTable.Air) continue;
                BoxFace(f, p.X, y0, p.Z, p.X + 1, y1, p.Z + 1, mat.R * 0.8f, mat.G * 0.8f, mat.B * 0.8f);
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
