using System.Globalization;

namespace Sim.Levels;

/// <summary>
/// A side of a cell, named as on a plan drawn with x to the right and z down the page:
/// north is −z, east +x, south +z, west −x.
/// </summary>
public enum Side : byte { North, East, South, West, Up, Down }

public static class Sides
{
    public static Int3 Offset(this Side side) => side switch
    {
        Side.North => new(0, 0, -1),
        Side.East => new(1, 0, 0),
        Side.South => new(0, 0, 1),
        Side.West => new(-1, 0, 0),
        Side.Up => new(0, 1, 0),
        _ => new(0, -1, 0),
    };

    /// <summary>
    /// The face on one side of a cell as the world stores it: the cell that owns it (faces
    /// belong to the cell on their high side) and its axis.
    /// </summary>
    public static (Int3 Cell, Axis Axis) FaceOf(Int3 cell, Side side) => side switch
    {
        Side.North => (cell, Axis.Z),
        Side.South => (new(cell.X, cell.Y, cell.Z + 1), Axis.Z),
        Side.West => (cell, Axis.X),
        Side.East => (new(cell.X + 1, cell.Y, cell.Z), Axis.X),
        Side.Down => (cell, Axis.Y),
        _ => (new(cell.X, cell.Y + 1, cell.Z), Axis.Y),
    };

    public static string Text(this Side side) => side switch
    {
        Side.North => "n", Side.East => "e", Side.South => "s", Side.West => "w", Side.Up => "up", _ => "down",
    };

    public static bool TryParse(string text, out Side side)
    {
        switch (text)
        {
            case "n": side = Side.North; return true;
            case "e": side = Side.East; return true;
            case "s": side = Side.South; return true;
            case "w": side = Side.West; return true;
            case "up": side = Side.Up; return true;
            case "down": side = Side.Down; return true;
            default: side = default; return false;
        }
    }
}

/// <summary>
/// Directions on the plan, in whole degrees clockwise from north as seen from above:
/// 0 north (−z), 90 east (+x), 180 south (+z), 270 west (−x).
/// </summary>
public static class Facing
{
    public static int Normalize(int degrees) => ((degrees % 360) + 360) % 360;

    /// <summary>The same direction as <see cref="Agent.Facing"/> and waypoints use: radians, 0 looking along +z.</summary>
    public static double ToRadians(int degrees)
    {
        double a = Normalize(degrees) * Math.PI / 180;
        return Normalize(degrees) switch
        {
            0 => Math.PI,
            90 => Math.PI / 2,
            180 => 0,
            270 => -Math.PI / 2,
            _ => Math.Atan2(Math.Sin(a), -Math.Cos(a)),
        };
    }

    public static string Text(int degrees) => Normalize(degrees) switch
    {
        0 => "n", 90 => "e", 180 => "s", 270 => "w",
        var d => d.ToString(CultureInfo.InvariantCulture),
    };

    public static bool TryParse(string text, out int degrees)
    {
        switch (text)
        {
            case "n": degrees = 0; return true;
            case "e": degrees = 90; return true;
            case "s": degrees = 180; return true;
            case "w": degrees = 270; return true;
        }
        if (int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out degrees) && degrees is > -360 and < 360)
        {
            degrees = Normalize(degrees);
            return true;
        }
        degrees = 0;
        return false;
    }
}

/// <summary>How cells and boxes are written in level text and in messages.</summary>
public static class CellText
{
    public static string Of(Int3 c) => string.Create(CultureInfo.InvariantCulture, $"{c.X},{c.Y},{c.Z}");
    public static string Of(Box3 b) => b.Min == b.Max ? Of(b.Min) : Of(b.Min) + ".." + Of(b.Max);
}

/// <summary>
/// Something placed in the level that the engine does not interpret: a door, a lamp, a guard,
/// a machine. The game, or a factory registered for the type, turns it into whatever it is.
/// </summary>
public sealed class LevelObject
{
    private readonly SortedDictionary<string, string> _data;

    public LevelObject(string type, Int3 cell, int? facing = null, Side? face = null, IEnumerable<KeyValuePair<string, string>>? data = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(type);
        Type = type;
        Cell = cell;
        Facing = facing is { } f ? Levels.Facing.Normalize(f) : null;
        Face = face;
        _data = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (data != null)
            foreach (var pair in data) _data[pair.Key] = pair.Value;
    }

    public string Type { get; }
    public Int3 Cell { get; }
    /// <summary>Degrees as in <see cref="Levels.Facing"/>, or null.</summary>
    public int? Facing { get; }
    public double? FacingRadians => Facing is { } f ? Levels.Facing.ToRadians(f) : null;
    /// <summary>For things mounted on a wall, floor or ceiling: the side of <see cref="Cell"/> they sit on.</summary>
    public Side? Face { get; }
    /// <summary>The face <see cref="Face"/> names, the way the world stores faces; null if the object is not mounted.</summary>
    public (Int3 Cell, Axis Axis)? WorldFace => Face is { } s ? Sides.FaceOf(Cell, s) : null;
    /// <summary>Free data; see <see cref="NamedData"/> for reading it.</summary>
    public IReadOnlyDictionary<string, string> Data => _data;
    /// <summary>The line of the level file the object was read from; 0 if it was not read from one.</summary>
    public int Line { get; init; }

    /// <summary>What it is and where, for messages.</summary>
    public override string ToString() => $"object {Type} at {CellText.Of(Cell)}" + (Line > 0 ? $" (line {Line})" : "");
}

/// <summary>What a legend symbol stands for in a cell: structure, fill and thin floor together.</summary>
public readonly record struct CellKind(ushort Solid, CellShape Shape, ushort FillMat, byte FillAmt, ushort Floor)
{
    public bool IsEmpty => Solid == MaterialTable.Air && FillAmt == 0 && Floor == MaterialTable.Air;

    public static CellKind At(World w, Int3 p)
    {
        ushort solid = w.GetSolid(p);
        var (fm, fa) = w.GetFill(p);
        return new CellKind(solid, solid == MaterialTable.Air ? CellShape.Full : w.GetShape(p), fa == 0 ? MaterialTable.Air : fm, fa, w.GetFace(p, Axis.Y));
    }
}

/// <summary>Symbols a level file used, kept so that writing it again uses the same ones.</summary>
public sealed class Legend
{
    public Dictionary<CellKind, char> Cells { get; } = new();
    /// <summary>Per wall material: the symbol on edge rows (walls running along x) and the one between cells of a row.</summary>
    public Dictionary<ushort, (char Along, char Across)> Walls { get; } = new();
}
