namespace Sim;

public enum CellShape : byte
{
    Full = 0,
    /// <summary>Bottom half of the cell.</summary>
    Slab = 1,
}

/// <summary>16³ block of cells, stored as one array per layer.</summary>
public sealed class Chunk
{
    public const int Bits = 4;
    public const int Size = 1 << Bits;
    public const int Mask = Size - 1;
    public const int Volume = Size * Size * Size;

    /// <summary>Structure material per cell; 0 = none.</summary>
    public readonly ushort[] Solid = new ushort[Volume];
    /// <summary><see cref="CellShape"/> of the structure.</summary>
    public readonly byte[] Shape = new byte[Volume];
    /// <summary>Granular or liquid material per cell; 0 = none.</summary>
    public readonly ushort[] FillMat = new ushort[Volume];
    /// <summary>How full the cell is with <see cref="FillMat"/>, 0–255.</summary>
    public readonly byte[] FillAmt = new byte[Volume];

    public static int Index(int lx, int ly, int lz) => lx | (lz << Bits) | (ly << (2 * Bits));
}
