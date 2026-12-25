using System.Globalization;

namespace Sim.Levels;

/// <summary>
/// The sea, springs and the edge of the world from the objects of a level. Their cells mean nothing.
/// <list type="bullet">
/// <item><c>object source 0,0,0 name=sea liquid=water zone=@sea level=0.8 speed=2 course=0:0.8,45:1.05,210:2 repeat=true closed=true</c>: a
/// <see cref="LiquidSource"/> whose mouth are the boxes of the zone. Heights are metres above the bottom of the cells with
/// Y = 0, also in a prefab that is put higher up. <c>course</c> is a list of second:metres and takes the place of <c>level</c>.</item>
/// <item><c>object edge 0,0,0 walls=n,e,s,w</c>: these sides of the level hold liquids (<see cref="MaterialSim.LiquidWalls"/>),
/// all of them without <c>walls</c>. It sets <see cref="MaterialSim.Bounds"/> to those of the level if they are not set yet. Neither is saved:
/// a game that loads a file sets them itself.</item>
/// </list>
/// </summary>
public static class LevelLiquids
{
    public const string Source = "source", Edge = "edge";

    /// <summary>Registers the two object types. What an object says wrong is an <see cref="InvalidOperationException"/> that names it.</summary>
    public static LevelObjectFactories Register(LevelObjectFactories factories, Simulation sim) => factories
        .Register(Source, (_, o) => BuildSource(sim, o))
        .Register(Edge, (level, o) => BuildEdge(sim, level, o));

    private static void BuildSource(Simulation sim, LevelObject o)
    {
        Only(o, "name", "liquid", "zone", "level", "speed", "course", "repeat", "closed");
        string name = Need(o, "name"), liquid = Need(o, "liquid"), zone = o.Data.Ref("zone") ?? throw Wrong(o, "a source needs zone=@…, where it comes from");
        if (!sim.World.Zones.TryGet(zone, out var mouth)) throw Wrong(o, $"there is no zone '{zone}'");
        if (!sim.World.Materials.TryId(liquid, out ushort id) || sim.World.Materials[id].Kind != MaterialKind.Liquid) throw Wrong(o, $"there is no liquid '{liquid}'");
        if (sim.Liquids.Find(name) != null) throw Wrong(o, $"there is already a source '{name}'");
        var course = new List<(double, double)>();
        foreach (string part in o.Data.List("course"))
        {
            var fields = part.Split(':');
            if (fields.Length != 2) throw Wrong(o, $"the point '{part}' of course= should read second:metres");
            course.Add((Number(o, "course", fields[0]), Number(o, "course", fields[1])));
        }
        if (course.Count == 0 == (o.Data.Text("level") == null)) throw Wrong(o, "a source has either level= or course=");
        if (course.Count == 0 && o.Data.Flag("repeat")) throw Wrong(o, "only a course= repeats");
        double level = course.Count > 0 ? course[0].Item2 : Number(o, "level", o.Data.Text("level")!);
        int speed = 2;
        if (o.Data.Text("speed") is { } text && (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out speed) || speed is < 1 or > LiquidSource.Metre))
            throw Wrong(o, $"speed={text} should be a whole number from 1 to {LiquidSource.Metre}");
        LiquidSource? source = null;
        try
        {
            source = sim.Liquids.Add(name, liquid, mouth.Boxes, level);
            source.Speed = speed;
            source.Open = !o.Data.Flag("closed");
            if (course.Count > 0) source.Follow(course, o.Data.Flag("repeat"));
        }
        catch (ArgumentException e)
        {
            if (source != null) sim.Liquids.Remove(name);
            throw Wrong(o, e.Message);
        }
    }

    private static void BuildEdge(Simulation sim, Level level, LevelObject o)
    {
        Only(o, "walls");
        var sides = o.Data.ContainsKey("walls") ? WorldSides.None : WorldSides.All;
        foreach (string side in o.Data.List("walls"))
            sides |= side switch
            {
                "n" => WorldSides.North, "e" => WorldSides.East, "s" => WorldSides.South, "w" => WorldSides.West,
                _ => throw Wrong(o, $"'{side}' in walls= should be n, e, s or w"),
            };
        sim.Materials.Bounds ??= (level.Bounds.Min.X, level.Bounds.Min.Z, level.Bounds.Max.X, level.Bounds.Max.Z);
        sim.Materials.LiquidWalls = sides;
    }

    private static string Need(LevelObject o, string key) => o.Data.Text(key) is { Length: > 0 } text ? text : throw Wrong(o, $"a {o.Type} needs {key}=");

    private static double Number(LevelObject o, string key, string text) =>
        double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double n) ? n : throw Wrong(o, $"'{text}' in {key}= should be a number");

    private static void Only(LevelObject o, params ReadOnlySpan<string> keys)
    {
        foreach (string key in o.Data.Keys)
            if (!keys.Contains(key)) throw Wrong(o, $"a {o.Type} has no {key}=; it knows {string.Join(", ", keys.ToArray())}");
    }

    private static InvalidOperationException Wrong(LevelObject o, string what) => new($"{o}: {what}");
}
