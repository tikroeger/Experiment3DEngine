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

/// <summary>A box of cells, both corners included.</summary>
public readonly record struct CellBox(Int3 Min, Int3 Max)
{
    /// <summary>The box spanned by any two opposite corners.</summary>
    public static CellBox Of(Int3 a, Int3 b) => new(
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z)),
        new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z)));

    public Int3 Size => new(Max.X - Min.X + 1, Max.Y - Min.Y + 1, Max.Z - Min.Z + 1);
    public long Volume => (long)Size.X * Size.Y * Size.Z;

    public bool Contains(Int3 c) =>
        c.X >= Min.X && c.X <= Max.X && c.Y >= Min.Y && c.Y <= Max.Y && c.Z >= Min.Z && c.Z <= Max.Z;

    public bool Contains(CellBox b) => Contains(b.Min) && Contains(b.Max);

    public CellBox Union(CellBox b) => new(
        new(Math.Min(Min.X, b.Min.X), Math.Min(Min.Y, b.Min.Y), Math.Min(Min.Z, b.Min.Z)),
        new(Math.Max(Max.X, b.Max.X), Math.Max(Max.Y, b.Max.Y), Math.Max(Max.Z, b.Max.Z)));

    /// <summary>Every cell, by y, then z, then x.</summary>
    public IEnumerable<Int3> Cells()
    {
        for (int y = Min.Y; y <= Max.Y; y++)
        for (int z = Min.Z; z <= Max.Z; z++)
        for (int x = Min.X; x <= Max.X; x++)
            yield return new Int3(x, y, z);
    }

    public override string ToString() => Min == Max ? Text(Min) : Text(Min) + ".." + Text(Max);

    internal static string Text(Int3 c) => string.Create(CultureInfo.InvariantCulture, $"{c.X},{c.Y},{c.Z}");
}

/// <summary>
/// Free key/value data on a named thing or an object, kept as text in key order. The engine
/// does not interpret it, with one exception: a value written <c>@name</c> (or a comma list of
/// them) refers to a marker, zone or route of the level. Such references are checked when a
/// level is read and renamed along with their targets when a prefab is stamped under a prefix.
/// </summary>
public sealed class Props : SortedDictionary<string, string>
{
    public Props() : base(StringComparer.Ordinal) { }
    public Props(IEnumerable<KeyValuePair<string, string>> items) : base(StringComparer.Ordinal)
    {
        foreach (var (k, v) in items) this[k] = v;
    }

    public string? Get(string key) => TryGetValue(key, out var v) ? v : null;
    public string Get(string key, string fallback) => TryGetValue(key, out var v) ? v : fallback;

    public int Int(string key, int fallback = 0) =>
        TryGetValue(key, out var v) && int.TryParse(v, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n) ? n : fallback;

    public double Number(string key, double fallback = 0) =>
        TryGetValue(key, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : fallback;

    public bool Flag(string key, bool fallback = false) =>
        TryGetValue(key, out var v) ? v is "true" or "yes" or "1" : fallback;

    /// <summary>A comma-separated value as its parts; empty if the key is missing.</summary>
    public string[] List(string key) =>
        TryGetValue(key, out var v) && v.Length > 0 ? v.Split(',') : Array.Empty<string>();

    public int[] Ints(string key) => Array.ConvertAll(List(key), s => int.Parse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));

    /// <summary>The name a value <c>@name</c> refers to, or null if the key is missing or not a reference.</summary>
    public string? Ref(string key) => TryGetValue(key, out var v) && v.Length > 1 && v[0] == '@' && !v.Contains(',') ? v[1..] : null;

    /// <summary>The names in a list of references <c>@a,@b</c>.</summary>
    public string[] Refs(string key) => Array.ConvertAll(List(key), s => s.StartsWith('@') ? s[1..] : s);

    /// <summary>The names a value refers to, if every part of it is written <c>@name</c>; otherwise none.</summary>
    public static IReadOnlyList<string> ReferencesIn(string value)
    {
        if (value.Length < 2 || value[0] != '@') return Array.Empty<string>();
        var parts = value.Split(',');
        foreach (var p in parts)
            if (p.Length < 2 || p[0] != '@') return Array.Empty<string>();
        return Array.ConvertAll(parts, p => p[1..]);
    }

    internal Props Renamed(Func<string, string> rename)
    {
        var copy = new Props();
        foreach (var (k, v) in this)
        {
            var refs = ReferencesIn(v);
            copy[k] = refs.Count == 0 ? v : string.Join(",", refs.Select(r => "@" + rename(r)));
        }
        return copy;
    }
}

/// <summary>A named point: a spawn point, a bed, a bus stop.</summary>
public sealed record Marker(string Name, Int3 Cell)
{
    /// <summary>Degrees as in <see cref="Levels.Facing"/>, or null if the place has no direction.</summary>
    public int? Facing { get; init; }
    public Props Properties { get; init; } = new();
}

/// <summary>One stop of a <see cref="Route"/>.</summary>
/// <param name="Facing">Which way to look there (degrees as in <see cref="Levels.Facing"/>), if it matters.</param>
/// <param name="Marker">The marker the point was taken from, if it was written as a reference.</param>
public readonly record struct RoutePoint(Int3 Cell, int? Facing = null, string? Marker = null);

/// <summary>A named, ordered list of points: a patrol, a stroll, a delivery round.</summary>
public sealed record Route(string Name, IReadOnlyList<RoutePoint> Points)
{
    public Props Properties { get; init; } = new();
    public IEnumerable<Int3> Cells => Points.Select(p => p.Cell);
}

/// <summary>
/// Something placed in the level that the engine does not interpret: a door, a lamp, a guard,
/// a machine. The game, or a factory registered for the type, turns it into whatever it is.
/// </summary>
public sealed record LevelObject(string Type, Int3 Cell)
{
    /// <summary>Degrees as in <see cref="Levels.Facing"/>, or null.</summary>
    public int? Facing { get; init; }
    /// <summary>For things mounted on a wall, floor or ceiling: the side of <see cref="Cell"/> they sit on.</summary>
    public Side? Face { get; init; }
    public Props Properties { get; init; } = new();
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
