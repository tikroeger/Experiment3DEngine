using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;
using Sim;

/// <summary>
/// Paints values kept per cell onto whatever is drawn there: ice on water, char on a wall. Every chunk with something to
/// paint gets a box and one small texture per kind of value, with a texel per cell; a shader finds the surface behind each
/// pixel from the depth buffer and looks up the cells around it. So the paint lies exactly on what the meshes show, follows
/// the cutaway by itself, and runs smoothly over the borders of cells and chunks. Nothing is drawn where there are no values.
///
/// The shader gets the textures under the names given to <see cref="Create"/>, laid out as (x, z + Side * y), and
/// <c>chunk</c>, the first cell of its chunk. It has to leave alone what belongs to another chunk; see ice.gdshader.
/// </summary>
public sealed partial class CellPaint : Node3D
{
    /// <summary>Cells of the neighbouring chunks that a chunk knows on every side. The shaders have the same numbers.</summary>
    public const int Pad = 2, Side = Chunk.Size + 2 * Pad;
    private const int Volume = Side * Side * Side;
    /// <summary>How far a box reaches out of its chunk, for surfaces right on the border.</summary>
    private const float Rim = 0.2f;

    private sealed class Patch
    {
        public required MeshInstance3D Node;
        public required ShaderMaterial Material;
        public required byte[][] Texels;
        public required ImageTexture[] Textures;
        public required bool[] Stale;
        public Int3 Chunk;
        /// <summary>Cells with a value in any layer.</summary>
        public int Used;
        public bool Dirty;
    }

    private static readonly StringName PChunk = "chunk";
    private static readonly BoxMesh Box = new() { Size = Vector3.One };

    private readonly Dictionary<Int3, Patch> _patches = new();
    private readonly Stack<Patch> _spare = new();
    private readonly List<Patch> _dirty = new();
    private readonly Dictionary<StringName, Variant> _parameters = new();
    private Shader _shader = null!;
    private StringName[] _names = null!;
    private int _priority;

    /// <param name="priority">Of drawing: below 0, so that gas and fog lie on top.</param>
    /// <param name="layers">Names of the textures in the shader, one for each layer of values.</param>
    public static CellPaint Create(Shader shader, int priority, params string[] layers)
    {
        var paint = new CellPaint { Name = "CellPaint", _shader = shader, _priority = priority, _names = Array.ConvertAll(layers, l => new StringName(l)) };
        IsoCamera.IgnoreHeight(paint);
        return paint;
    }

    /// <summary>Chunks being painted, and textures sent to the graphics card so far.</summary>
    public int PatchCount => _patches.Count;
    public int Uploads { get; private set; }

    /// <summary>Sets a parameter of the shader for all chunks, now and later.</summary>
    public void SetParameter(StringName name, Variant value)
    {
        _parameters[name] = value;
        foreach (var patch in _patches.Values) patch.Material.SetShaderParameter(name, value);
    }

    /// <summary>The value of a cell: four bytes as the shader sees them, red first. 0 is nothing. Shown after <see cref="Flush"/>.</summary>
    public void Set(Int3 cell, int layer, uint value)
    {
        var low = World.ChunkOf(new Int3(cell.X - Pad, cell.Y - Pad, cell.Z - Pad));
        var high = World.ChunkOf(new Int3(cell.X + Pad, cell.Y + Pad, cell.Z + Pad));
        for (int y = low.Y; y <= high.Y; y++)
        for (int z = low.Z; z <= high.Z; z++)
        for (int x = low.X; x <= high.X; x++)
        {
            var cc = new Int3(x, y, z);
            if (!_patches.TryGetValue(cc, out var patch))
            {
                if (value == 0) continue;
                patch = Open(cc);
            }
            int at = cell.X - (x << Chunk.Bits) + Pad
                + Side * (cell.Z - (z << Chunk.Bits) + Pad + Side * (cell.Y - (y << Chunk.Bits) + Pad));
            var texels = MemoryMarshal.Cast<byte, uint>(patch.Texels[layer].AsSpan());
            if (texels[at] == value) continue;
            bool before = Any(patch, at);
            texels[at] = value;
            patch.Used += (Any(patch, at) ? 1 : 0) - (before ? 1 : 0);
            patch.Stale[layer] = true;
            if (patch.Dirty) continue;
            patch.Dirty = true;
            _dirty.Add(patch);
        }
    }

    private static bool Any(Patch patch, int at)
    {
        foreach (var layer in patch.Texels)
            if (MemoryMarshal.Cast<byte, uint>(layer.AsSpan())[at] != 0) return true;
        return false;
    }

    /// <summary>Takes everything away.</summary>
    public void Clear()
    {
        foreach (var patch in _patches.Values)
        {
            for (int i = 0; i < patch.Texels.Length; i++)
            {
                Array.Clear(patch.Texels[i]);
                patch.Stale[i] = true;
            }
            patch.Used = 0;
            if (patch.Dirty) continue;
            patch.Dirty = true;
            _dirty.Add(patch);
        }
    }

    /// <summary>Shows what was set since the last time.</summary>
    public void Flush()
    {
        if (_dirty.Count == 0) return;
        foreach (var patch in _dirty)
        {
            patch.Dirty = false;
            if (patch.Used == 0)
            {
                // Its texels are all zero, but the textures are not: they stay stale for whoever uses it next.
                patch.Node.Visible = false;
                _patches.Remove(patch.Chunk);
                _spare.Push(patch);
                continue;
            }
            for (int i = 0; i < patch.Texels.Length; i++)
            {
                if (!patch.Stale[i]) continue;
                patch.Stale[i] = false;
                patch.Textures[i].Update(Image.CreateFromData(Side, Side * Side, false, Image.Format.Rgba8, patch.Texels[i]));
                Uploads++;
            }
            Fit(patch);
        }
        _dirty.Clear();
    }

    private Patch Open(Int3 cc)
    {
        if (!_spare.TryPop(out var patch))
        {
            var material = new ShaderMaterial { Shader = _shader, RenderPriority = _priority };
            var node = new MeshInstance3D { Mesh = Box, MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            var texels = new byte[_names.Length][];
            var textures = new ImageTexture[_names.Length];
            for (int i = 0; i < _names.Length; i++)
            {
                texels[i] = new byte[Volume * 4];
                textures[i] = ImageTexture.CreateFromImage(Image.CreateFromData(Side, Side * Side, false, Image.Format.Rgba8, texels[i]));
                material.SetShaderParameter(_names[i], textures[i]);
            }
            foreach (var (name, value) in _parameters) material.SetShaderParameter(name, value);
            patch = new Patch { Node = node, Material = material, Texels = texels, Textures = textures, Stale = new bool[_names.Length] };
            AddChild(node);
        }
        else foreach (var (name, value) in _parameters) patch.Material.SetShaderParameter(name, value);
        patch.Chunk = cc;
        patch.Material.SetShaderParameter(PChunk, new Vector3I(cc.X, cc.Y, cc.Z) * Chunk.Size);
        _patches[cc] = patch;
        return patch;
    }

    /// <summary>Puts the box around the cells with values, one cell wider for soft edges but inside the chunk.</summary>
    private static void Fit(Patch patch)
    {
        Int3 low = new(Side, Side, Side), high = new(-1, -1, -1);
        foreach (var layer in patch.Texels)
        {
            var texels = MemoryMarshal.Cast<byte, uint>(layer.AsSpan());
            for (int y = 0, at = 0; y < Side; y++)
            for (int z = 0; z < Side; z++, at += Side)
            {
                var row = texels.Slice(at, Side);
                int first = row.IndexOfAnyExcept(0u);
                if (first < 0) continue;
                low = new(Math.Min(low.X, first), Math.Min(low.Y, y), Math.Min(low.Z, z));
                high = new(Math.Max(high.X, row.LastIndexOfAnyExcept(0u)), Math.Max(high.Y, y), Math.Max(high.Z, z));
            }
        }
        var origin = new Vector3(patch.Chunk.X, patch.Chunk.Y, patch.Chunk.Z) * Chunk.Size;
        Vector3 near = Vector3.One * -Rim, far = Vector3.One * (Chunk.Size + Rim);
        var min = (new Vector3(low.X, low.Y, low.Z) - Vector3.One * (Pad + 1)).Clamp(near, far);
        var max = (new Vector3(high.X, high.Y, high.Z) - Vector3.One * (Pad - 2)).Clamp(near, far);
        // Only the rim of a neighbour's cells: nothing of this chunk is near enough to be painted.
        patch.Node.Visible = max.X > min.X && max.Y > min.Y && max.Z > min.Z;
        if (!patch.Node.Visible) return;
        patch.Node.Position = origin + (min + max) / 2;
        patch.Node.Scale = max - min;
    }
}
