namespace Sim;

public sealed partial class World
{
    /// <summary>Is there open space between two neighbouring cells: no thin wall or floor but a grating, no half block's underside, nothing shut, and the second no full block?</summary>
    internal bool OpenBetween(Int3 a, Int3 b)
    {
        if (IsFullSolid(b)) return false;
        var face = FaceRef.Between(a, b);
        if (Materials.Closes(GetFace(face.Cell, face.Axis))) return false;
        if (face.Axis == Axis.Y && GetSolid(face.Cell) != MaterialTable.Air && GetShape(face.Cell) == CellShape.Slab) return false;
        return Blockers is not { } blockers || blockers.FaceGasPassage(face.Cell, face.Axis) >= 256;
    }

    /// <summary>
    /// Takes gas out of a cell, in whole units, the counterpart of <see cref="AddGas"/>.
    /// Returns how much was removed; any fraction of a unit in the cell stays there.
    /// </summary>
    public int RemoveGas(Int3 p, ushort mat, int amount)
    {
        RequireGas(mat);
        if (amount <= 0 || _gasLayers == 0 || !_chunks.TryGetValue(ChunkOf(p), out var c)) return 0;
        if (c.GasFor(mat) is not { } layer) return 0;
        int i = LocalIndex(p);
        int removed = Math.Min(amount, layer.Amt[i] / GasScale);
        if (removed == 0) return 0;
        WriteGas(layer, i, layer.Amt[i] - removed * GasScale);
        GasVersion++;
        Tell(Event.Gas, p);
        return removed;
    }
}
