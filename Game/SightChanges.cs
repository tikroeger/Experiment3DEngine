using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Sim;

/// <summary>
/// Tells views of sight when something changed that matters to them. The world reports every flake of snow that comes to
/// rest; what blocks sight changes far less often: a wall, a block, a door, or snow and sand gaining or losing a quarter of
/// a cell. One is shared by everybody who watches the same simulation. For light there is <see cref="LightMap.Version"/>.
/// </summary>
public sealed class SightChanges
{
    private static readonly ConditionalWeakTable<Simulation, SightChanges> All = new();

    private readonly World _world;
    private readonly Dictionary<Int3, byte[]> _known = new();

    /// <summary>
    /// Something that can hide a cell from another, or no longer does, is different in this cell. The flag is true for walls,
    /// blocks and doors, false for snow and sand.
    /// </summary>
    public event Action<Int3, bool>? Changed;

    /// <summary>The whole world was replaced by loading a save.</summary>
    public event Action? Reset;

    public static SightChanges Of(Simulation sim) => All.GetValue(sim, s => new SightChanges(s));

    private SightChanges(Simulation sim)
    {
        _world = sim.World;
        Learn();
        _world.Changed += OnCell;
        _world.Entities.BlockingChanged += cell => Changed?.Invoke(cell, true);
        _world.Reloaded += () =>
        {
            Learn();
            Reset?.Invoke();
        };
    }

    private void OnCell(Int3 p)
    {
        var cc = World.ChunkOf(p);
        if (!_known.TryGetValue(cc, out var codes)) _known[cc] = codes = new byte[Chunk.Size * Chunk.Size * Chunk.Size];
        if (!_world.Chunks.TryGetValue(cc, out var chunk)) return;
        int i = Chunk.Index(p.X & Chunk.Mask, p.Y & Chunk.Mask, p.Z & Chunk.Mask);
        byte now = Code(chunk, i), before = codes[i];
        if (now == before) return;
        codes[i] = now;
        Changed?.Invoke(p, (now & StructureBits) != (before & StructureBits));
    }

    private void Learn()
    {
        _known.Clear();
        foreach (var (cc, chunk) in _world.Chunks)
        {
            var codes = new byte[Chunk.Size * Chunk.Size * Chunk.Size];
            for (int i = 0; i < codes.Length; i++) codes[i] = Code(chunk, i);
            _known[cc] = codes;
        }
    }

    private const int StructureBits = 31;

    /// <summary>What the sight rules can tell apart, roughly: thin walls and floors, slab or block, quarters of snow or sand.</summary>
    private byte Code(Chunk chunk, int i)
    {
        int code = 0;
        if (chunk.FaceX[i] != MaterialTable.Air) code |= 1;
        if (chunk.FaceY[i] != MaterialTable.Air) code |= 2;
        if (chunk.FaceZ[i] != MaterialTable.Air) code |= 4;
        if (chunk.Solid[i] != MaterialTable.Air) code |= chunk.Shape[i] == (byte)CellShape.Full ? 16 : 8;
        int amount = chunk.FillAmt[i];
        if (amount > 0 && _world.Materials[chunk.FillMat[i]].Kind == MaterialKind.Granular) code |= (amount == 255 ? 4 : amount >> 6) << 5;
        return (byte)code;
    }
}
