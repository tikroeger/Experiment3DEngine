namespace Sim;

public sealed partial class World
{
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
        Tell(CellEvent.Gas, p);
        return removed;
    }
}
