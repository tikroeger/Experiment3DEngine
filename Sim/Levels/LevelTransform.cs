namespace Sim.Levels;

/// <summary>
/// How a fragment of a level is turned before it is put somewhere: first mirrored (east and
/// west swap), then rotated about the vertical axis by quarter turns, clockwise as seen from
/// above (north goes to east). Every position is relative to the fragment's lowest corner, and
/// the turned fragment's lowest corner is again 0,0,0, so "at" always names the lowest corner
/// of where the fragment ends up.
/// </summary>
public readonly record struct LevelTransform(int QuarterTurns = 0, bool Mirror = false)
{
    public static readonly LevelTransform Identity = new(0, false);

    private int Turns => ((QuarterTurns % 4) + 4) % 4;

    /// <summary>The size of a fragment after turning.</summary>
    public Int3 MapSize(Int3 size) => Turns % 2 == 0 ? size : new Int3(size.Z, size.Y, size.X);

    /// <summary>Maps a corner point of the cell lattice (0…size on each axis).</summary>
    public Int3 MapPoint(Int3 p, Int3 size)
    {
        int x = Mirror ? size.X - p.X : p.X, z = p.Z;
        return Turns switch
        {
            0 => new(x, p.Y, z),
            1 => new(size.Z - z, p.Y, x),
            2 => new(size.X - x, p.Y, size.Z - z),
            _ => new(z, p.Y, size.X - x),
        };
    }

    public Int3 MapCell(Int3 c, Int3 size)
    {
        Int3 a = MapPoint(c, size), b = MapPoint(new(c.X + 1, c.Y + 1, c.Z + 1), size);
        return new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
    }

    public CellBox MapBox(CellBox box, Int3 size) => CellBox.Of(MapCell(box.Min, size), MapCell(box.Max, size));

    /// <summary>
    /// Maps a thin face given the way the world stores it (owning cell and axis). A wall on
    /// the low side of one cell can become a wall owned by a different cell on another axis.
    /// </summary>
    public (Int3 Cell, Axis Axis) MapFace(Int3 c, Axis axis, Int3 size)
    {
        // The face is a unit square; its opposite corners decide where it ends up.
        Int3 far = axis switch
        {
            Axis.X => new(c.X, c.Y + 1, c.Z + 1),
            Axis.Y => new(c.X + 1, c.Y, c.Z + 1),
            _ => new(c.X + 1, c.Y + 1, c.Z),
        };
        Int3 a = MapPoint(c, size), b = MapPoint(far, size);
        var min = new Int3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
        return (min, a.X == b.X ? Axis.X : a.Y == b.Y ? Axis.Y : Axis.Z);
    }

    public Side MapSide(Side side)
    {
        if (side is Side.Up or Side.Down) return side;
        int i = (int)side; // north, east, south, west = 0..3
        if (Mirror) i = (4 - i) % 4;
        return (Side)((i + Turns) % 4);
    }

    /// <summary>Maps a direction in degrees clockwise from north.</summary>
    public int MapFacing(int degrees) => Levels.Facing.Normalize((Mirror ? -degrees : degrees) + 90 * Turns);
}

/// <summary>What stamping a fragment does to what is already there.</summary>
public enum StampMode : byte
{
    /// <summary>Only what the fragment holds is written; its empty cells and missing walls leave the target alone.</summary>
    Merge,
    /// <summary>The whole box becomes the fragment, empty cells and missing walls included: a room cut into rock.</summary>
    Replace,
}
