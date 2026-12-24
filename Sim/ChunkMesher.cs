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
/// a sloped surface blended with their neighbours.
/// </summary>
public static class ChunkMesher
{
    /// <summary>Half the visual thickness of a thin wall, and the full thickness of a thin floor.</summary>
    public const float WallHalf = 0.12f;
    public const float FloorThickness = 0.12f;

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
    /// Builds the visible surfaces of one chunk. Cells at or above <paramref name="cutY"/>
    /// are left out, and whatever was sliced gets a dark cap.
    /// </summary>
    public static MeshData Build(World world, Int3 chunkCoord, int cutY = int.MaxValue)
    {
        var mesh = new MeshData();
        if (!world.Chunks.TryGetValue(chunkCoord, out var chunk)) return mesh;

        int baseX = chunkCoord.X << Chunk.Bits, baseY = chunkCoord.Y << Chunk.Bits, baseZ = chunkCoord.Z << Chunk.Bits;
        if (baseY >= cutY) return mesh;
        var ctx = new Context(world, mesh, cutY);

        for (int ly = 0; ly < Chunk.Size; ly++)
        {
            int y = baseY + ly;
            if (y >= cutY) break;
            for (int lz = 0; lz < Chunk.Size; lz++)
            for (int lx = 0; lx < Chunk.Size; lx++)
            {
                int i = Chunk.Index(lx, ly, lz);
                var p = new Int3(baseX + lx, y, baseZ + lz);
                ushort solid = chunk.Solid[i];
                bool slab = solid != MaterialTable.Air && chunk.Shape[i] == (byte)CellShape.Slab;

                if (solid != MaterialTable.Air) ctx.EmitSolid(p, world.Materials[solid], slab);
                if (chunk.FillAmt[i] > 0) ctx.EmitFill(p, chunk.FillMat[i], chunk.FillAmt[i], slab);
                if (chunk.FaceX[i] != MaterialTable.Air) ctx.EmitWall(p, Axis.X, world.Materials[chunk.FaceX[i]]);
                if (chunk.FaceZ[i] != MaterialTable.Air) ctx.EmitWall(p, Axis.Z, world.Materials[chunk.FaceZ[i]]);
                if (chunk.FaceY[i] != MaterialTable.Air) ctx.EmitFloor(p, world.Materials[chunk.FaceY[i]]);
                ctx.EmitPost(p);
            }
        }
        return mesh;
    }

    /// <summary>Height of the fill surface inside its cell, 0–1.</summary>
    public static float FillTop(byte amt, bool onSlab)
    {
        float baseH = onSlab ? 0.5f : 0f;
        return baseH + amt / 255f * (1f - baseH);
    }

    private sealed class Context(World world, MeshData mesh, int cutY)
    {
        private bool Visible(Int3 p) => p.Y < cutY;
        private bool Occludes(Int3 p) => p.Y < cutY && world.IsFullSolid(p);
        private bool IsSlab(Int3 p) => world.GetSolid(p) != MaterialTable.Air && world.GetShape(p) == CellShape.Slab;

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
            BoxFace(sideA, x0, p.Y, z0, x1, p.Y + 1, z1, mat.R, mat.G, mat.B);
            BoxFace(sideB, x0, p.Y, z0, x1, p.Y + 1, z1, mat.R, mat.G, mat.B);

            var above = p + Int3.Up;
            bool continues = HasWall(above, axis);
            if (continues && Visible(above)) return;
            float k = continues ? CutCapShade : 1f;
            BoxFace(PosY, x0, p.Y, z0, x1, p.Y + 1 - WallTopInset, z1, mat.R * k, mat.G * k, mat.B * k);
        }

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
            ushort id = PostMaterial(p);
            if (id == MaterialTable.Air) return;
            var mat = world.Materials[id];
            float x0 = p.X - WallHalf, x1 = p.X + WallHalf, z0 = p.Z - WallHalf, z1 = p.Z + WallHalf;

            // A side is hidden where a wall segment runs off in that direction.
            if (!HasWall(p, Axis.Z)) BoxFace(PosX, x0, p.Y, z0, x1, p.Y + 1, z1, mat.R, mat.G, mat.B);
            if (!HasWall(new Int3(p.X - 1, p.Y, p.Z), Axis.Z)) BoxFace(NegX, x0, p.Y, z0, x1, p.Y + 1, z1, mat.R, mat.G, mat.B);
            if (!HasWall(p, Axis.X)) BoxFace(PosZ, x0, p.Y, z0, x1, p.Y + 1, z1, mat.R, mat.G, mat.B);
            if (!HasWall(new Int3(p.X, p.Y, p.Z - 1), Axis.X)) BoxFace(NegZ, x0, p.Y, z0, x1, p.Y + 1, z1, mat.R, mat.G, mat.B);

            var above = p + Int3.Up;
            bool continues = PostMaterial(above) != MaterialTable.Air;
            if (continues && Visible(above)) return;
            float k = continues ? CutCapShade : 1f;
            BoxFace(PosY, x0, p.Y, z0, x1, p.Y + 1 - WallTopInset, z1, mat.R * k, mat.G * k, mat.B * k);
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

        // ---- fill: snow, sand, water ----

        private byte FillOf(Int3 p, ushort mat)
        {
            if (!Visible(p)) return 0;
            var (m, amt) = world.GetFill(p);
            return m == mat ? amt : (byte)0;
        }

        public void EmitFill(Int3 p, ushort fillMat, byte amt, bool onSlab)
        {
            var mat = world.Materials[fillMat];
            float r = mat.R, g = mat.G, b = mat.B;
            float bottom = p.Y + (onSlab ? 0.5f : 0f);

            if (FillOf(p + Int3.Up, fillMat) > 0)
            {
                // Buried part of a column: plain vertical sides where it is exposed.
                foreach (int f in SideFaces)
                {
                    var n = p + Dirs[f];
                    if (Occludes(n) || FillOf(n, fillMat) == 255) continue;
                    BoxFace(f, p.X, bottom, p.Z, p.X + 1, p.Y + 1, p.Z + 1, r, g, b);
                }
                return;
            }

            // Top of a column: each corner is the average of the columns meeting there,
            // so the surface slopes between cells instead of stepping.
            float own = p.Y + FillTop(amt, onSlab);
            float h00 = CornerHeight(p, 0, 0, fillMat, own);
            float h01 = CornerHeight(p, 0, 1, fillMat, own);
            float h11 = CornerHeight(p, 1, 1, fillMat, own);
            float h10 = CornerHeight(p, 1, 0, fillMat, own);
            float centre = (h00 + h01 + h11 + h10) / 4f;
            float cx = p.X + 0.5f, cz = p.Z + 0.5f;

            Triangle(cx, centre, cz, p.X, h00, p.Z, p.X, h01, p.Z + 1, r, g, b);
            Triangle(cx, centre, cz, p.X, h01, p.Z + 1, p.X + 1, h11, p.Z + 1, r, g, b);
            Triangle(cx, centre, cz, p.X + 1, h11, p.Z + 1, p.X + 1, h10, p.Z, r, g, b);
            Triangle(cx, centre, cz, p.X + 1, h10, p.Z, p.X, h00, p.Z, r, g, b);

            // Skirts close the gap down to the base where no neighbouring surface continues.
            Skirt(p, PosX, fillMat, bottom, p.X + 1, p.Z + 1, h11, p.X + 1, p.Z, h10, r, g, b);
            Skirt(p, NegX, fillMat, bottom, p.X, p.Z, h00, p.X, p.Z + 1, h01, r, g, b);
            Skirt(p, PosZ, fillMat, bottom, p.X, p.Z + 1, h01, p.X + 1, p.Z + 1, h11, r, g, b);
            Skirt(p, NegZ, fillMat, bottom, p.X + 1, p.Z, h10, p.X, p.Z, h00, r, g, b);
        }

        private void Skirt(Int3 p, int face, ushort fillMat, float bottom,
            float ax, float az, float ah, float bx, float bz, float bh, float r, float g, float b)
        {
            var n = p + Dirs[face];
            if (Occludes(n) || world.WallBetween(p, n)) return;
            if (FillOf(n, fillMat) > 0 || FillOf(n + Int3.Up, fillMat) > 0) return;
            if (ah - bottom < 0.01f && bh - bottom < 0.01f) return;
            var d = Dirs[face];
            Quad(ax, bottom, az, bx, bottom, bz, bx, bh, bz, ax, ah, az, d.X, d.Y, d.Z, r, g, b);
        }

        /// <summary>
        /// Surface height at one corner of a fill cell: the average over the up to four
        /// columns meeting there, ignoring columns behind a wall or inside a block.
        /// </summary>
        private float CornerHeight(Int3 p, int cornerX, int cornerZ, ushort fillMat, float own)
        {
            float sum = own;
            int count = 1;
            int dx = cornerX == 0 ? -1 : 1, dz = cornerZ == 0 ? -1 : 1;

            var nx = new Int3(p.X + dx, p.Y, p.Z);
            var nz = new Int3(p.X, p.Y, p.Z + dz);
            var nd = new Int3(p.X + dx, p.Y, p.Z + dz);
            bool openX = !world.WallBetween(p, nx), openZ = !world.WallBetween(p, nz);

            if (openX) Add(nx);
            if (openZ) Add(nz);
            if ((openX && !world.WallBetween(nx, nd)) || (openZ && !world.WallBetween(nz, nd))) Add(nd);
            return sum / count;

            void Add(Int3 n)
            {
                if (ColumnHeight(n, fillMat) is { } h)
                {
                    sum += h;
                    count++;
                }
            }
        }

        /// <summary>
        /// Height of whatever surface a neighbouring column offers near the level of
        /// <paramref name="n"/>: fill, ground, or nothing if the column is a wall of blocks.
        /// </summary>
        private float? ColumnHeight(Int3 n, ushort fillMat)
        {
            for (int y = n.Y + 1; y >= n.Y - 1; y--)
            {
                var c = new Int3(n.X, y, n.Z);
                if (!Visible(c)) continue;
                if (world.IsFullSolid(c)) return y >= n.Y ? null : y + 1;
                bool slab = IsSlab(c);
                byte amt = FillOf(c, fillMat);
                if (amt > 0) return y + FillTop(amt, slab);
                if (slab) return y > n.Y ? null : y + 0.5f;
                if (y <= n.Y && world.GetFace(c, Axis.Y) != MaterialTable.Air) return y;
            }
            return n.Y - 1;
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

        /// <summary>Flat-shaded triangle with corners given counter-clockwise as seen from outside.</summary>
        private void Triangle(
            float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz,
            float r, float g, float b)
        {
            float ux = bx - ax, uy = by - ay, uz = bz - az;
            float vx = cx - ax, vy = cy - ay, vz = cz - az;
            float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            float len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len < 1e-9f) return;
            nx /= len; ny /= len; nz /= len;

            int start = mesh.VertexCount;
            Vertex(ax, ay, az, nx, ny, nz, r, g, b);
            Vertex(bx, by, bz, nx, ny, nz, r, g, b);
            Vertex(cx, cy, cz, nx, ny, nz, r, g, b);
            mesh.Indices.Add(start); mesh.Indices.Add(start + 2); mesh.Indices.Add(start + 1);
        }

        private void Vertex(float x, float y, float z, float nx, float ny, float nz, float r, float g, float b)
        {
            mesh.Positions.Add(x); mesh.Positions.Add(y); mesh.Positions.Add(z);
            mesh.Normals.Add(nx); mesh.Normals.Add(ny); mesh.Normals.Add(nz);
            mesh.Colors.Add(r); mesh.Colors.Add(g); mesh.Colors.Add(b);
        }
    }
}
