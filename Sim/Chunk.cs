namespace Sim;

public enum Axis : byte { X, Y, Z }

/// <summary>What changed in a chunk since its mesh was last built.</summary>
[Flags]
public enum DirtyKind : byte
{
    None = 0,
    /// <summary>Solids, shapes, thin walls or floors.</summary>
    Structure = 1,
    /// <summary>Snow, sand, water: amounts or materials.</summary>
    Fill = 2,
    All = Structure | Fill,
}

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
    /// <summary>Thin wall on the cell's low-X face (the plane x = cell.X); material id, 0 = none.</summary>
    public readonly ushort[] FaceX = new ushort[Volume];
    /// <summary>Thin floor on the cell's bottom face (the plane y = cell.Y).</summary>
    public readonly ushort[] FaceY = new ushort[Volume];
    /// <summary>Thin wall on the cell's low-Z face (the plane z = cell.Z).</summary>
    public readonly ushort[] FaceZ = new ushort[Volume];

    public ushort[] Faces(Axis axis) => axis switch { Axis.X => FaceX, Axis.Y => FaceY, _ => FaceZ };

    public static int Index(int lx, int ly, int lz) => lx | (lz << Bits) | (ly << (2 * Bits));
}
