using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace Sim;

/// <summary>
/// Gzip-compressed binary world format. Materials are stored by name, so a
/// save survives the material table being reordered or extended.
/// </summary>
public static class WorldSerializer
{
    private const uint Magic = 0x57443345; // "E3DW"
    private const int Version = 2; // 2 adds the thin face layers

    public static void Save(World world, Stream output)
    {
        using var gz = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true);
        using var w = new BinaryWriter(gz, Encoding.UTF8, leaveOpen: true);

        w.Write(Magic);
        w.Write(Version);

        w.Write(world.Materials.Count);
        for (ushort id = 0; id < world.Materials.Count; id++) w.Write(world.Materials[id].Name);

        w.Write(world.Chunks.Count);
        foreach (var (cc, chunk) in world.Chunks)
        {
            w.Write(cc.X); w.Write(cc.Y); w.Write(cc.Z);
            w.Write(MemoryMarshal.AsBytes(chunk.Solid.AsSpan()));
            w.Write(chunk.Shape);
            w.Write(MemoryMarshal.AsBytes(chunk.FillMat.AsSpan()));
            w.Write(chunk.FillAmt);
            w.Write(MemoryMarshal.AsBytes(chunk.FaceX.AsSpan()));
            w.Write(MemoryMarshal.AsBytes(chunk.FaceY.AsSpan()));
            w.Write(MemoryMarshal.AsBytes(chunk.FaceZ.AsSpan()));
        }
    }

    /// <summary>Replaces the contents of <paramref name="world"/> with the saved world.</summary>
    public static void LoadInto(World world, Stream input)
    {
        using var gz = new GZipStream(input, CompressionMode.Decompress, leaveOpen: true);
        using var r = new BinaryReader(gz, Encoding.UTF8, leaveOpen: true);

        if (r.ReadUInt32() != Magic) throw new InvalidDataException("Not a world file");
        int version = r.ReadInt32();
        if (version is < 1 or > Version) throw new InvalidDataException($"Unsupported world file version {version}");

        int matCount = r.ReadInt32();
        var remap = new ushort[matCount];
        for (int i = 0; i < matCount; i++)
        {
            string name = r.ReadString();
            if (!world.Materials.TryId(name, out remap[i]))
                throw new InvalidDataException($"World file uses unknown material '{name}'");
        }

        // Read everything before touching the world, so a corrupt file leaves it intact.
        int chunkCount = r.ReadInt32();
        var loaded = new List<(Int3, Chunk)>(chunkCount);
        for (int n = 0; n < chunkCount; n++)
        {
            var cc = new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
            var chunk = new Chunk();
            ReadExactly(r, MemoryMarshal.AsBytes(chunk.Solid.AsSpan()));
            ReadExactly(r, chunk.Shape);
            ReadExactly(r, MemoryMarshal.AsBytes(chunk.FillMat.AsSpan()));
            ReadExactly(r, chunk.FillAmt);
            if (version >= 2)
            {
                ReadExactly(r, MemoryMarshal.AsBytes(chunk.FaceX.AsSpan()));
                ReadExactly(r, MemoryMarshal.AsBytes(chunk.FaceY.AsSpan()));
                ReadExactly(r, MemoryMarshal.AsBytes(chunk.FaceZ.AsSpan()));
            }
            for (int i = 0; i < Chunk.Volume; i++)
            {
                chunk.Solid[i] = Remap(remap, chunk.Solid[i]);
                chunk.FillMat[i] = Remap(remap, chunk.FillMat[i]);
                chunk.FaceX[i] = Remap(remap, chunk.FaceX[i]);
                chunk.FaceY[i] = Remap(remap, chunk.FaceY[i]);
                chunk.FaceZ[i] = Remap(remap, chunk.FaceZ[i]);
            }
            loaded.Add((cc, chunk));
        }

        world.Clear();
        foreach (var (cc, chunk) in loaded)
        {
            var target = world.GetOrCreateChunk(cc);
            chunk.Solid.CopyTo(target.Solid, 0);
            chunk.Shape.CopyTo(target.Shape, 0);
            chunk.FillMat.CopyTo(target.FillMat, 0);
            chunk.FillAmt.CopyTo(target.FillAmt, 0);
            chunk.FaceX.CopyTo(target.FaceX, 0);
            chunk.FaceY.CopyTo(target.FaceY, 0);
            chunk.FaceZ.CopyTo(target.FaceZ, 0);
            world.MarkChunkDirty(cc);
        }
    }

    private static ushort Remap(ushort[] remap, ushort id)
    {
        if (id >= remap.Length) throw new InvalidDataException($"World file references material id {id} it does not define");
        return remap[id];
    }

    private static void ReadExactly(BinaryReader r, Span<byte> buffer)
    {
        while (buffer.Length > 0)
        {
            int n = r.Read(buffer);
            if (n == 0) throw new EndOfStreamException("World file is truncated");
            buffer = buffer[n..];
        }
    }
}
