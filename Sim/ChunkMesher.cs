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
    public int QuadCount => Indices.Count / 6;
}

public static class ChunkMesher
{
    private static readonly Int3[] Dirs =
    {
        new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1),
    };

    private const int PosX = 0, NegX = 1, PosY = 2, NegY = 3, PosZ = 4, NegZ = 5;

    /// <summary>
    /// Builds the visible faces of one chunk. Cells at or above <paramref name="cutY"/>
    /// are left out, and the cells just below get a darkened cap where they were cut.
    /// </summary>
    public static MeshData Build(World world, Int3 chunkCoord, int cutY = int.MaxValue)
    {
        var mesh = new MeshData();
        if (!world.Chunks.TryGetValue(chunkCoord, out var chunk)) return mesh;

        int baseX = chunkCoord.X << Chunk.Bits, baseY = chunkCoord.Y << Chunk.Bits, baseZ = chunkCoord.Z << Chunk.Bits;
        if (baseY >= cutY) return mesh;

        for (int ly = 0; ly < Chunk.Size; ly++)
        {
            int y = baseY + ly;
            if (y >= cutY) break;
            for (int lz = 0; lz < Chunk.Size; lz++)
            for (int lx = 0; lx < Chunk.Size; lx++)
            {
                int i = Chunk.Index(lx, ly, lz);
                ushort solid = chunk.Solid[i];
                byte fillAmt = chunk.FillAmt[i];
                if (solid == MaterialTable.Air && fillAmt == 0) continue;

                var p = new Int3(baseX + lx, y, baseZ + lz);
                float shade = Shade(p);
                bool slab = solid != MaterialTable.Air && chunk.Shape[i] == (byte)CellShape.Slab;

                if (solid != MaterialTable.Air)
                    EmitSolid(mesh, world, p, world.Materials[solid], slab, shade, cutY);

                if (fillAmt > 0)
                    EmitFill(mesh, world, p, chunk.FillMat[i], fillAmt, slab, shade, cutY);
            }
        }
        return mesh;
    }

    private static bool Occludes(World world, Int3 p, int cutY) => p.Y < cutY && world.IsFullSolid(p);

    private static void EmitSolid(MeshData mesh, World world, Int3 p, MaterialDef mat, bool slab, float shade, int cutY)
    {
        float top = slab ? 0.5f : 1f;
        float r = mat.R * shade, g = mat.G * shade, b = mat.B * shade;
        for (int f = 0; f < 6; f++)
        {
            var n = p + Dirs[f];
            if (f == PosY)
            {
                if (slab)
                {
                    Quad(mesh, p, f, 0, top, r, g, b);
                }
                else if (!Occludes(world, n, cutY))
                {
                    // Cap of a wall sliced by the cutaway: draw it dark so cut walls read as cut.
                    bool cutCap = n.Y >= cutY && world.GetSolid(n) != MaterialTable.Air;
                    float k = cutCap ? 0.35f : 1f;
                    Quad(mesh, p, f, 0, top, r * k, g * k, b * k);
                }
            }
            else if (!Occludes(world, n, cutY))
            {
                Quad(mesh, p, f, 0, top, r, g, b);
            }
        }
    }

    /// <summary>Height of the fill surface inside its cell, 0–1.</summary>
    public static float FillTop(byte amt, bool onSlab)
    {
        float baseH = onSlab ? 0.5f : 0f;
        return baseH + amt / 255f * (1f - baseH);
    }

    private static void EmitFill(MeshData mesh, World world, Int3 p, ushort fillMat, byte amt, bool onSlab, float shade, int cutY)
    {
        var mat = world.Materials[fillMat];
        float bottom = onSlab ? 0.5f : 0f;
        float top = FillTop(amt, onSlab);
        float r = mat.R * shade, g = mat.G * shade, b = mat.B * shade;

        for (int f = 0; f < 6; f++)
        {
            if (f == NegY) continue; // never seen from the isometric camera
            var n = p + Dirs[f];
            if (Occludes(world, n, cutY)) continue;
            if (n.Y < cutY)
            {
                var (nMat, nAmt) = world.GetFill(n);
                if (nMat == fillMat && nAmt > 0)
                {
                    if (f == PosY)
                    {
                        if (amt == 255) continue; // continuous column
                    }
                    else
                    {
                        bool nSlab = world.GetSolid(n) != MaterialTable.Air && world.GetShape(n) == CellShape.Slab;
                        if (FillTop(nAmt, nSlab) >= top) continue; // neighbour covers this side
                    }
                }
            }
            Quad(mesh, p, f, bottom, top, r, g, b);
        }
    }

    /// <summary>Small per-cell brightness variation so that individual blocks stay readable.</summary>
    private static float Shade(Int3 p)
    {
        uint h = (uint)(p.X * 73856093) ^ (uint)(p.Y * 19349663) ^ (uint)(p.Z * 83492791);
        h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
        return 0.95f + (h & 0xFF) / 255f * 0.10f;
    }

    /// <summary>Emits one face of the box [p, p+1] in x/z and [y0, y1] in local height.</summary>
    private static void Quad(MeshData mesh, Int3 p, int face, float y0, float y1, float r, float g, float b)
    {
        float x0 = p.X, x1 = p.X + 1, z0 = p.Z, z1 = p.Z + 1;
        float ya = p.Y + y0, yb = p.Y + y1;
        int start = mesh.VertexCount;

        // Corners are listed counter-clockwise seen from outside.
        switch (face)
        {
            case PosX: V(x1, ya, z1); V(x1, ya, z0); V(x1, yb, z0); V(x1, yb, z1); break;
            case NegX: V(x0, ya, z0); V(x0, ya, z1); V(x0, yb, z1); V(x0, yb, z0); break;
            case PosY: V(x0, yb, z0); V(x0, yb, z1); V(x1, yb, z1); V(x1, yb, z0); break;
            case NegY: V(x0, ya, z0); V(x1, ya, z0); V(x1, ya, z1); V(x0, ya, z1); break;
            case PosZ: V(x0, ya, z1); V(x1, ya, z1); V(x1, yb, z1); V(x0, yb, z1); break;
            default: V(x1, ya, z0); V(x0, ya, z0); V(x0, yb, z0); V(x1, yb, z0); break;
        }

        var d = Dirs[face];
        for (int k = 0; k < 4; k++)
        {
            mesh.Normals.Add(d.X); mesh.Normals.Add(d.Y); mesh.Normals.Add(d.Z);
            mesh.Colors.Add(r); mesh.Colors.Add(g); mesh.Colors.Add(b);
        }

        // Reversed order: clockwise front faces.
        mesh.Indices.Add(start); mesh.Indices.Add(start + 2); mesh.Indices.Add(start + 1);
        mesh.Indices.Add(start); mesh.Indices.Add(start + 3); mesh.Indices.Add(start + 2);

        void V(float x, float y, float z)
        {
            mesh.Positions.Add(x); mesh.Positions.Add(y); mesh.Positions.Add(z);
        }
    }
}
