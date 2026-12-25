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

/// <summary>What a cell does to things coming down its column; see <see cref="World.CoverAt"/>.</summary>
public enum ColumnCover : byte
{
    /// <summary>Nothing in the way.</summary>
    None,
    /// <summary>A half block or a thin floor: things land in this cell and go no further.</summary>
    Floor,
    /// <summary>A full block: things land in the cell above.</summary>
    Block,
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

    /// <summary>
    /// Temperature per cell as a difference from <see cref="World.AmbientTemperature"/>, in
    /// 1/<see cref="World.TemperatureScale"/> °C. Null until some cell of the chunk leaves ambient.
    /// </summary>
    public short[]? Temp;
    /// <summary>One layer per gas present in the chunk; null until the chunk first holds gas.</summary>
    public GasLayer[]? Gas;

    // ---- where it is in its world; all of this is empty for a chunk that is in none ----

    /// <summary>The chunk's own coordinate.</summary>
    internal Int3 Place;
    /// <summary>
    /// The chunks beside this one; null where there is none (yet). Kept by <see cref="World.GetOrCreateChunk"/>,
    /// so that a pass over cells goes from chunk to chunk without looking any of them up.
    /// East is +X, above +Y and south +Z.
    /// </summary>
    internal Chunk? West, East, Below, Above, North, South;
    /// <summary>Bookkeeping of the sparse simulations (<see cref="ActiveFront"/>): which cells are queued. One entry for each, by its number.</summary>
    internal FrontCells?[] Fronts = Array.Empty<FrontCells?>();
    /// <summary>The columns of cells this chunk is part of, for asking about the sky; see <see cref="World.CoverOf"/>.</summary>
    internal int[]? Cover;
    /// <summary>Which faces in the chunk have an entity or a part of a moving body on them, as known when <see cref="EntityStore.FaceMapsVersion"/> was <see cref="FaceMapSeen"/>.</summary>
    internal FaceMap? FaceMap;
    internal int FaceMapSeen;

    /// <summary>A bit for every gas there is a layer for: bit <c>mat % 64</c>, so another gas may share it. Says quickly what is not there.</summary>
    internal ulong GasBits;

    /// <summary>The layer of one gas, or null if the chunk never held it.</summary>
    public GasLayer? GasFor(ushort mat)
    {
        var layers = Gas;
        if (layers == null) return null;
        foreach (var layer in layers)
            if (layer.Mat == mat) return layer;
        return null;
    }

    internal GasLayer GasForOrCreate(ushort mat)
    {
        if (GasFor(mat) is { } existing) return existing;
        // Kept in order of material, so that the order says nothing about which gas came first.
        var layer = new GasLayer(mat);
        var old = Gas ?? Array.Empty<GasLayer>();
        var grown = new GasLayer[old.Length + 1];
        int at = 0;
        while (at < old.Length && old[at].Mat < mat) at++;
        Array.Copy(old, 0, grown, 0, at);
        grown[at] = layer;
        Array.Copy(old, at, grown, at + 1, old.Length - at);
        Gas = grown;
        GasBits |= 1UL << (mat & 63);
        return layer;
    }

    public ushort[] Faces(Axis axis) => axis switch { Axis.X => FaceX, Axis.Y => FaceY, _ => FaceZ };

    public static int Index(int lx, int ly, int lz) => lx | (lz << Bits) | (ly << (2 * Bits));
}

/// <summary>
/// Concentration of one gas in every cell of a chunk, in 1/<see cref="World.GasScale"/> of a
/// unit: 0–65535 stands for the 0–255 the rest of the API speaks of. The extra precision lets
/// gas even out across long distances instead of stalling on rounding.
/// </summary>
public sealed class GasLayer
{
    public GasLayer(ushort mat) { Mat = mat; }

    public ushort Mat { get; }
    public readonly ushort[] Amt = new ushort[Chunk.Volume];
    /// <summary>Number of cells holding any of the gas.</summary>
    public int Count { get; internal set; }
}
