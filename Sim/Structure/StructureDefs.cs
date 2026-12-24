namespace Sim;

/// <summary>How damage is dealt. A material takes a share of each kind: <see cref="Vulnerability"/>.</summary>
public enum DamageKind : byte
{
    /// <summary>Hammers, rams, falling things.</summary>
    Blunt,
    /// <summary>Picks, shovels, drills.</summary>
    Dig,
    /// <summary>Explosions.</summary>
    Blast,
    /// <summary>Fire and heat.</summary>
    Heat,
}

/// <summary>Which part of a cell's structure a <see cref="Piece"/> is.</summary>
public enum PiecePart : byte
{
    /// <summary>The block or half block in the cell.</summary>
    Solid = 0,
    /// <summary>The thin wall on the cell's low-X face.</summary>
    FaceX = 1,
    /// <summary>The thin floor on the cell's bottom face.</summary>
    FaceY = 2,
    /// <summary>The thin wall on the cell's low-Z face.</summary>
    FaceZ = 3,
}

/// <summary>
/// One piece of structure: the block (or half block) of a cell, or the thin wall or floor on
/// one of the cell's low faces. It names a place, whether or not something is there.
/// </summary>
public readonly record struct Piece(Int3 Cell, PiecePart Part) : IComparable<Piece>
{
    public static Piece Block(Int3 cell) => new(cell, PiecePart.Solid);
    public static Piece Face(Int3 cell, Axis axis) => new(cell, (PiecePart)((int)axis + 1));

    public bool IsFace => Part != PiecePart.Solid;
    /// <summary>The axis a face is perpendicular to. Only meaningful if <see cref="IsFace"/>.</summary>
    public Axis Axis => (Axis)((int)Part - 1);

    public bool Equals(Piece other) => Cell.Equals(other.Cell) && Part == other.Part;
    public override int GetHashCode() => unchecked(Cell.GetHashCode() * 31 + (int)Part * 486187739);

    /// <summary>Bottom first: by Y, then Z, then X, then part. The order collapses and saves go in.</summary>
    public int CompareTo(Piece other)
    {
        if (Cell.Y != other.Cell.Y) return Cell.Y.CompareTo(other.Cell.Y);
        if (Cell.Z != other.Cell.Z) return Cell.Z.CompareTo(other.Cell.Z);
        if (Cell.X != other.Cell.X) return Cell.X.CompareTo(other.Cell.X);
        return Part.CompareTo(other.Part);
    }

    public override string ToString() => $"{Part}@{Cell.X},{Cell.Y},{Cell.Z}";
}

public enum DamageOutcome : byte
{
    /// <summary>There is no structure at the piece.</summary>
    Nothing,
    /// <summary>The material cannot be damaged (no hit points, or not destructible).</summary>
    Indestructible,
    /// <summary>The level designer protected the cell.</summary>
    Protected,
    /// <summary>The material shrugs this kind of damage off: nothing got through.</summary>
    Resisted,
    /// <summary>Damage was added; the piece still stands.</summary>
    Damaged,
    /// <summary>The piece broke and is gone.</summary>
    Broken,
}

/// <param name="Applied">Damage that counted, after the material's vulnerability.</param>
/// <param name="Remaining">Hit points the piece has left; 0 if it broke or nothing was there.</param>
public readonly record struct DamageResult(DamageOutcome Outcome, int Applied, int Remaining)
{
    public bool Broke => Outcome == DamageOutcome.Broken;
}

/// <summary>Why a piece went away.</summary>
public enum BreakCause : byte
{
    /// <summary>Its hit points ran out.</summary>
    Damage,
    /// <summary>It had nothing to hold it up.</summary>
    Collapse,
    /// <summary>A script broke it outright (<see cref="StructureSim.Break"/>).</summary>
    Forced,
}

/// <summary>Raised when a piece took damage and still stands.</summary>
public readonly record struct DamagedEvent(Piece Piece, ushort Material, CellShape Shape, DamageKind Kind, int Applied, int Remaining, int HitPoints);

/// <summary>
/// Raised when a piece broke. <paramref name="DebrisPlaced"/> units of
/// <paramref name="DebrisMaterial"/> are now in the world and <paramref name="DebrisLost"/>
/// found no room; the two add up to what the material's <see cref="Debris"/> rule yields.
/// </summary>
public readonly record struct BrokenEvent(Piece Piece, ushort Material, CellShape Shape, BreakCause Cause, DamageKind Kind,
    ushort DebrisMaterial, int DebrisPlaced, int DebrisLost);

/// <summary>Raised when a piece was placed or taken away through the construction calls.</summary>
public readonly record struct BuiltEvent(Piece Piece, ushort Material, CellShape Shape);

/// <summary>Raised by <see cref="StructureSim.Explode"/>, after its damage was dealt.</summary>
public readonly record struct ExplodedEvent(Int3 Centre, int Radius, int Power, int Damaged, int Broken);

public enum BuildResult : byte
{
    Ok,
    /// <summary>Not a solid material, or none.</summary>
    InvalidMaterial,
    /// <summary>Only blocks have a shape; a face was given one other than <see cref="CellShape.Full"/>.</summary>
    InvalidShape,
    /// <summary>There already is structure at the piece.</summary>
    Occupied,
    /// <summary>The level designer protected the cell.</summary>
    Protected,
    /// <summary>Somebody stands where the piece would go.</summary>
    AgentInTheWay,
    /// <summary>The cell holds snow, sand or water, which a block would wipe out.</summary>
    FillInTheWay,
    /// <summary>Support is on in this world and the piece would have nothing to hold it up.</summary>
    Unsupported,
    /// <summary>Removing: there is nothing at the piece.</summary>
    NothingThere,
    /// <summary>Outside <see cref="StructureSim.Bounds"/>.</summary>
    OutOfBounds,
    /// <summary>Planning: the piece already has a blueprint.</summary>
    AlreadyPlanned,
    /// <summary>An entity is in the cell a block would fill, or in the opening a wall or floor would close (a door, a window).</summary>
    EntityInTheWay,
    /// <summary>A mover on its way is in the cell or about to be, or somebody or something riding on it is.</summary>
    MoverInTheWay,
}

/// <summary>Checks a construction call may skip. Level scripts usually pass <see cref="Force"/>.</summary>
[Flags]
public enum BuildFlags : byte
{
    None = 0,
    /// <summary>Do not ask whether somebody stands there.</summary>
    IgnoreAgents = 1,
    /// <summary>Build although the cell holds fill. A full block wipes it out (counted in <see cref="StructureSim.FillDestroyed"/>); a half block keeps it on top.</summary>
    IgnoreFill = 2,
    /// <summary>Build although nothing holds the piece up; it will collapse after the usual delay if that stays so.</summary>
    IgnoreSupport = 4,
    /// <summary>Build or remove in a protected cell.</summary>
    IgnoreProtection = 8,
    Force = IgnoreAgents | IgnoreFill | IgnoreSupport | IgnoreProtection,
}

/// <summary>
/// A planned piece: what is to be built where, how much material it needs and how much has
/// been brought. Pure data; see <see cref="StructureSim.Plan"/>.
/// </summary>
public sealed class Blueprint
{
    internal Blueprint(int id, Piece piece, ushort material, CellShape shape, int required)
    {
        Id = id;
        Piece = piece;
        Material = material;
        Shape = shape;
        Required = required;
    }

    public int Id { get; }
    public Piece Piece { get; }
    public ushort Material { get; }
    public CellShape Shape { get; }
    /// <summary>Units of material needed. By default as much as breaking the piece could at most yield: 255 a block, 127 a half block, 63 a face.</summary>
    public int Required { get; }
    /// <summary>Units contributed so far, 0 to <see cref="Required"/>.</summary>
    public int Progress { get; internal set; }
    /// <summary>
    /// Everything has been brought but the piece could not be placed, and why. It is tried
    /// again on every structure step until it fits. <see cref="BuildResult.Ok"/> while still collecting.
    /// </summary>
    public BuildResult Blocked { get; internal set; }

    public int Missing => Required - Progress;
}
