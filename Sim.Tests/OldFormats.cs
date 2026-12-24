using System.IO.Compression;
using System.Text;
using Sim;

namespace Sim.Tests;

/// <summary>Writes world files the way earlier versions of the format laid them out, as fixtures for loading old saves.</summary>
internal static class OldFormats
{
    /// <summary>
    /// Version 1: solids and fill. 2: adds thin faces. 3: adds ambient in whole °C, temperature
    /// and gas. 4: adds state blocks without a version of their own. 5 is the current layout
    /// with blocks given by hand.
    /// </summary>
    public static byte[] Write(World w, int version, params (string Key, int Version, byte[] Bytes)[] blocks)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
        using (var bw = new BinaryWriter(gz, Encoding.UTF8))
        {
            bw.Write(0x57443345u);
            bw.Write(version);
            bw.Write(w.Materials.Count);
            for (ushort id = 0; id < w.Materials.Count; id++) bw.Write(w.Materials[id].Name);
            bw.Write(w.Chunks.Count);
            foreach (var (cc, chunk) in w.Chunks)
            {
                bw.Write(cc.X); bw.Write(cc.Y); bw.Write(cc.Z);
                foreach (ushort v in chunk.Solid) bw.Write(v);
                bw.Write(chunk.Shape);
                foreach (ushort v in chunk.FillMat) bw.Write(v);
                bw.Write(chunk.FillAmt);
                if (version < 2) continue;
                foreach (ushort v in chunk.FaceX) bw.Write(v);
                foreach (ushort v in chunk.FaceY) bw.Write(v);
                foreach (ushort v in chunk.FaceZ) bw.Write(v);
            }
            if (version >= 3)
            {
                bw.Write(version >= 5 ? w.AmbientTemperatureUnits : w.AmbientTemperature);
                var temps = w.Chunks.Where(c => c.Value.Temp != null).ToList();
                bw.Write(temps.Count);
                foreach (var (cc, chunk) in temps)
                {
                    bw.Write(cc.X); bw.Write(cc.Y); bw.Write(cc.Z);
                    var cells = Enumerable.Range(0, Chunk.Volume).Where(i => chunk.Temp![i] != 0).ToList();
                    bw.Write(cells.Count);
                    foreach (int i in cells) { bw.Write((ushort)i); bw.Write(chunk.Temp![i]); }
                }
                var layers = w.Chunks.Where(c => c.Value.Gas != null).SelectMany(c => c.Value.Gas!.Select(l => (c.Key, Layer: l))).ToList();
                bw.Write(layers.Count);
                foreach (var (cc, layer) in layers)
                {
                    bw.Write(cc.X); bw.Write(cc.Y); bw.Write(cc.Z);
                    bw.Write(layer.Mat);
                    var cells = Enumerable.Range(0, Chunk.Volume).Where(i => layer.Amt[i] != 0).ToList();
                    bw.Write(cells.Count);
                    foreach (int i in cells) { bw.Write((ushort)i); bw.Write(layer.Amt[i]); }
                }
            }
            if (version >= 4)
            {
                bw.Write(blocks.Length);
                foreach (var (key, blockVersion, bytes) in blocks)
                {
                    bw.Write(key);
                    if (version >= 5) bw.Write(blockVersion);
                    bw.Write(bytes.Length);
                    bw.Write(bytes);
                }
            }
        }
        return ms.ToArray();
    }

    public static byte[] Bytes(Action<BinaryWriter> write)
    {
        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true)) write(bw);
        return ms.ToArray();
    }
}
