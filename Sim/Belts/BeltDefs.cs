namespace Sim;

/// <summary>A kind of belt, as data. Added with <see cref="BeltSim.AddKind"/> at every start, saved by name.</summary>
public sealed record BeltDef(string Name)
{
    /// <summary>How far goods move in a step of the world, in thousandths of a cell: 100 is a cell a second. At most <see cref="BeltSim.Spacing"/>.</summary>
    public int Speed { get; init; } = 100;
}

/// <summary>Where a piece of belt hands its goods on.</summary>
public enum BeltWay : byte
{
    /// <summary>To the cell in front of it.</summary>
    Ahead,
    /// <summary>A slope: to the cell in front and one up.</summary>
    Up,
    /// <summary>A slope: to the cell in front and one down.</summary>
    Down,
    /// <summary>A lift: to the cell above.</summary>
    Lift,
    /// <summary>To the cell below.</summary>
    Drop,
}

/// <summary>A piece of belt in a cell. What it takes in comes from every belt that hands on to its cell, except one it hands on to itself.</summary>
/// <param name="Rotation">The way it runs: 0 north, 1 east, 2 south, 3 west. A lift faces that way, for the view.</param>
/// <param name="Splits">It hands on by turns ahead, to the right and to the left, wherever a belt takes it.</param>
public readonly record struct BeltPiece(Int3 Cell, string Kind, int Rotation, BeltWay Way, bool Splits);

/// <summary>One item on a belt, for a view.</summary>
/// <param name="Cell">The piece it is on.</param>
/// <param name="Offset">How far along it, 0 where it comes in, 500 in the middle, 1000 where it leaves.</param>
/// <param name="Side">The neighbour cell it comes from (up to the middle) or goes to (after it), as seen from <paramref name="Cell"/>; zero where the piece begins or ends without a neighbour.</param>
/// <param name="Moved">How far it came in the last step: a view that draws between two steps goes back by a part of that.</param>
public readonly record struct BeltItem(Int3 Cell, EntityDef Good, int Offset, Int3 Side, int Moved);
