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
    // One constant per addition to the format, so a new one is a new line and a renumbering
    // touches only this block.
    private const int VersionFaces = 2; // thin face layers
    private const int VersionAir = 3; // ambient, temperature and gas
    private const int VersionState = 4; // named state blocks: clocks and work lists of the simulations
    private const int VersionBlockVersions = 5; // a layout version per state block; ambient in 1/32 °C
    private const int Version = VersionBlockVersions;

    public static void Save(World world, Stream output)
    {
        world.RequireWhole();
        // The state first: an owner may still have to settle something in the world before
        // it can say what its state is, and the cells written below must include that.
        var state = world.CollectState();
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

        // Temperature and gas are sparse: only cells away from ambient, only cells holding gas.
        w.Write(world.AmbientTemperatureUnits);
        var sparse = new List<(Int3 Chunk, ushort Mat, List<(ushort Index, short Value)> Cells)>();
        foreach (var (cc, chunk) in world.Chunks)
        {
            if (chunk.Temp == null) continue;
            var cells = new List<(ushort, short)>();
            for (int i = 0; i < Chunk.Volume; i++)
                if (chunk.Temp[i] != 0) cells.Add(((ushort)i, chunk.Temp[i]));
            if (cells.Count > 0) sparse.Add((cc, 0, cells));
        }
        WriteSparse(w, sparse, gas: false);

        sparse.Clear();
        foreach (var (cc, chunk) in world.Chunks)
        {
            if (chunk.Gas == null) continue;
            foreach (var layer in chunk.Gas)
            {
                if (layer.Count == 0) continue;
                var cells = new List<(ushort, short)>(layer.Count);
                for (int i = 0; i < Chunk.Volume; i++)
                    if (layer.Amt[i] != 0) cells.Add(((ushort)i, (short)layer.Amt[i]));
                sparse.Add((cc, layer.Mat, cells));
            }
        }
        WriteSparse(w, sparse, gas: true);

        w.Write(state.Count);
        foreach (var (key, blockVersion, bytes) in state)
        {
            w.Write(key);
            w.Write(blockVersion);
            w.Write(bytes.Length);
            w.Write(bytes);
        }
    }

    private static void WriteSparse(BinaryWriter w, List<(Int3 Chunk, ushort Mat, List<(ushort Index, short Value)> Cells)> blocks, bool gas)
    {
        w.Write(blocks.Count);
        foreach (var (cc, mat, cells) in blocks)
        {
            w.Write(cc.X); w.Write(cc.Y); w.Write(cc.Z);
            if (gas) w.Write(mat);
            w.Write(cells.Count);
            foreach (var (index, value) in cells)
            {
                w.Write(index);
                w.Write(value);
            }
        }
    }

    private static List<(Int3 Chunk, ushort Mat, List<(ushort Index, short Value)> Cells)> ReadSparse(BinaryReader r, ushort[] remap, string[] names, bool gas)
    {
        int count = r.ReadInt32();
        if (count < 0) throw new InvalidDataException("World file is corrupt");
        var blocks = new List<(Int3, ushort, List<(ushort, short)>)>();
        for (int n = 0; n < count; n++)
        {
            var cc = new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
            ushort mat = gas ? Remap(remap, names, r.ReadUInt16()) : (ushort)0;
            int cellCount = r.ReadInt32();
            if (cellCount is < 0 or > Chunk.Volume) throw new InvalidDataException("World file is corrupt");
            var cells = new List<(ushort, short)>(cellCount);
            for (int k = 0; k < cellCount; k++)
            {
                ushort index = r.ReadUInt16();
                if (index >= Chunk.Volume) throw new InvalidDataException("World file is corrupt");
                cells.Add((index, r.ReadInt16()));
            }
            blocks.Add((cc, mat, cells));
        }
        return blocks;
    }

    /// <summary>
    /// Replaces the contents of <paramref name="world"/> with the saved world. A handler of
    /// something raised while a file is being put in place (<see cref="World.Reloaded"/>, say)
    /// cannot load another: that throws and changes nothing. <see cref="World.Loaded"/> is the
    /// first moment for it.
    /// </summary>
    public static void LoadInto(World world, Stream input)
    {
        if (world.BeingLoaded)
            throw new InvalidOperationException("Another file is still being put in place. Load from World.Loaded instead, or after LoadInto has returned.");
        if (world.BeingAsked > 0)
            throw new InvalidOperationException("One of the game's functions is being asked a question, such as the lock rule, the cost of a way or the terms for a door on it. What asks it cannot go on in another world. Load after that.");
        world.RequireWhole();
        using var nobody = world.As(null); // also if an agent's verb loads it: see EntityNews.cs
        using var gz = new GZipStream(input, CompressionMode.Decompress, leaveOpen: true);
        using var r = new BinaryReader(gz, Encoding.UTF8, leaveOpen: true);

        if (r.ReadUInt32() != Magic) throw new InvalidDataException("Not a world file");
        int version = r.ReadInt32();
        if (version is < 1 or > Version) throw new InvalidDataException($"Unsupported world file version {version}");

        // (The packed stream does not say how long it is, so no memory is set aside on the word of a count alone.)
        int matCount = r.ReadInt32();
        if (matCount is < 0 or > ushort.MaxValue + 1) throw new InvalidDataException("World file is corrupt");
        var remap = new ushort[matCount];
        var names = new string[matCount];
        for (int i = 0; i < matCount; i++)
        {
            names[i] = ReadName(r);
            // A material this table lacks is only a problem if some cell uses it.
            if (!world.Materials.TryId(names[i], out remap[i])) remap[i] = Unknown;
        }

        // Read everything before touching the world, so a corrupt file leaves it intact.
        int chunkCount = r.ReadInt32();
        if (chunkCount < 0) throw new InvalidDataException("World file is corrupt");
        var loaded = new List<(Int3, Chunk)>(Math.Min(chunkCount, 1024));
        for (int n = 0; n < chunkCount; n++)
        {
            var cc = new Int3(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
            var chunk = new Chunk();
            ReadExactly(r, MemoryMarshal.AsBytes(chunk.Solid.AsSpan()));
            ReadExactly(r, chunk.Shape);
            ReadExactly(r, MemoryMarshal.AsBytes(chunk.FillMat.AsSpan()));
            ReadExactly(r, chunk.FillAmt);
            if (version >= VersionFaces)
            {
                ReadExactly(r, MemoryMarshal.AsBytes(chunk.FaceX.AsSpan()));
                ReadExactly(r, MemoryMarshal.AsBytes(chunk.FaceY.AsSpan()));
                ReadExactly(r, MemoryMarshal.AsBytes(chunk.FaceZ.AsSpan()));
            }
            for (int i = 0; i < Chunk.Volume; i++)
            {
                chunk.Solid[i] = Remap(remap, names, chunk.Solid[i]);
                chunk.FillMat[i] = Remap(remap, names, chunk.FillMat[i]);
                chunk.FaceX[i] = Remap(remap, names, chunk.FaceX[i]);
                chunk.FaceY[i] = Remap(remap, names, chunk.FaceY[i]);
                chunk.FaceZ[i] = Remap(remap, names, chunk.FaceZ[i]);
            }
            loaded.Add((cc, chunk));
        }

        // A file from before temperature existed says nothing about it: the default, not whatever was running.
        int ambient = World.DefaultAmbientUnits;
        var temps = new List<(Int3 Chunk, ushort Mat, List<(ushort Index, short Value)> Cells)>();
        var gases = temps;
        if (version >= VersionAir)
        {
            ambient = r.ReadInt32();
            if (version < VersionBlockVersions) ambient *= World.TemperatureScale; // was whole °C
            temps = ReadSparse(r, remap, names, gas: false);
            gases = ReadSparse(r, remap, names, gas: true);
        }

        var state = new List<(string, int, byte[])>();
        if (version >= VersionState)
        {
            int blocks = r.ReadInt32();
            if (blocks < 0) throw new InvalidDataException("World file is corrupt");
            for (int n = 0; n < blocks; n++)
            {
                string key = ReadName(r);
                int blockVersion = version >= VersionBlockVersions ? r.ReadInt32() : 1;
                int length = r.ReadInt32();
                if (length < 0) throw new InvalidDataException("World file is corrupt");
                state.Add((key, blockVersion, ReadBytes(r, length)));
            }
        }

        // Reading to the very end makes the decompressor check the file's checksum, and
        // anything after the last block means the file is not what it claims to be.
        if (r.Read(new byte[1], 0, 1) != 0) throw new InvalidDataException("World file has data after its end");
        // Every owner of a state block checks its block. Up to here nothing has been changed.
        var prepared = world.PrepareState(state);

        var errors = new List<Exception>();
        world.BeingLoaded = true;
        try
        {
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

            world.AmbientTemperatureUnits = ambient;
            foreach (var (cc, _, cells) in temps)
            {
                var temp = world.TempOf(world.GetOrCreateChunk(cc));
                foreach (var (index, value) in cells) temp[index] = value;
            }
            foreach (var (cc, mat, cells) in gases)
            {
                var layer = world.GasLayerOf(world.GetOrCreateChunk(cc), mat);
                foreach (var (index, value) in cells) World.WriteGas(layer, index, (ushort)value);
            }
            world.TemperatureVersion++;
            world.GasVersion++;
            // The simulations first queue everything that could move, which is all an older file
            // allows; then a file that carries their exact state puts them back where they were.
            // An owner attached from here on (by a Reloaded handler, say) gets this file's block.
            // Everyone gets their turn, whoever fails: the world must not be left half restored.
            world.BeginCommitState(state, prepared);
            world.RaiseReloaded(errors);
            world.FinishCommitState(errors);
        }
        finally { world.BeingLoaded = false; }
        world.RaiseLoaded(errors);
        if (errors.Count > 0)
            throw new AggregateException("The world was loaded, but not everything that listens or keeps state with it could follow", errors);
    }

    private const ushort Unknown = ushort.MaxValue;

    private static ushort Remap(ushort[] remap, string[] names, ushort id)
    {
        if (id >= remap.Length) throw new InvalidDataException($"World file references material id {id} it does not define");
        if (remap[id] == Unknown) throw new InvalidDataException($"World file uses unknown material '{names[id]}'");
        return remap[id];
    }

    private static string ReadName(BinaryReader r)
    {
        try { return r.ReadString(); }
        catch (Exception e) when (e is FormatException or IOException and not EndOfStreamException)
        {
            throw new InvalidDataException("World file is corrupt", e); // a length that cannot be
        }
    }

    /// <summary>So many bytes, with memory for them only as they come: a damaged length may say two gigabytes.</summary>
    private static byte[] ReadBytes(BinaryReader r, int length)
    {
        const int piece = 1 << 20;
        var bytes = new byte[Math.Min(length, piece)];
        int have = 0;
        while (true)
        {
            ReadExactly(r, bytes.AsSpan(have));
            have = bytes.Length;
            if (have == length) return bytes;
            Array.Resize(ref bytes, (int)Math.Min(length, 2L * have));
        }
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
