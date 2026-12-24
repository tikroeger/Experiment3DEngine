using Sim;
using Sim.Levels;

namespace Sim.Tests;

/// <summary>Shared by the level tests: finding the level files and comparing worlds cell for cell.</summary>
internal static class LevelSupport
{
    /// <summary>The folder <c>Levels/</c> at the top of the repository.</summary>
    public static string LevelsFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "Levels");
            if (File.Exists(Path.Combine(candidate, "demo.level"))) return candidate;
        }
        throw new DirectoryNotFoundException("The Levels folder was not found above " + AppContext.BaseDirectory);
    }

    public static Level LoadFile(string name, LevelReadOptions? options = null) =>
        LevelReader.Load(Path.Combine(LevelsFolder(), name), options);

    /// <summary>
    /// The first cell in which two worlds differ in structure, shape, fill, thin floor or thin
    /// wall, as text; null if there is none. Materials are compared by name, and every cell of
    /// every chunk either world has is looked at.
    /// </summary>
    public static string? FirstDifference(World a, World b)
    {
        var chunks = new SortedSet<Int3>(a.Chunks.Keys.Concat(b.Chunks.Keys),
            Comparer<Int3>.Create((p, q) => p.Y != q.Y ? p.Y.CompareTo(q.Y) : p.Z != q.Z ? p.Z.CompareTo(q.Z) : p.X.CompareTo(q.X)));
        foreach (var cc in chunks)
        for (int i = 0; i < Chunk.Volume; i++)
        {
            var p = World.CellAt(cc, i);
            string da = Describe(a, p), db = Describe(b, p);
            if (da != db) return $"cell {p.X},{p.Y},{p.Z}: [{da}] against [{db}]";
        }
        return null;
    }

    public static int CellsCompared(World a, World b) =>
        a.Chunks.Keys.Concat(b.Chunks.Keys).Distinct().Count() * Chunk.Volume;

    private static string Describe(World w, Int3 p)
    {
        string Name(ushort id) => id == 0 ? "-" : w.Materials[id].Name;
        var (fm, fa) = w.GetFill(p);
        ushort solid = w.GetSolid(p);
        return $"solid {Name(solid)} {(solid == 0 ? CellShape.Full : w.GetShape(p))}, fill {(fa == 0 ? "-" : Name(fm))} {fa}, " +
               $"floor {Name(w.GetFace(p, Axis.Y))}, wall x {Name(w.GetFace(p, Axis.X))}, wall z {Name(w.GetFace(p, Axis.Z))}";
    }

    public static void AssertSameCells(World expected, World actual)
    {
        Assert.Null(FirstDifference(expected, actual));
        Assert.Equal(expected.AmbientTemperatureUnits, actual.AmbientTemperatureUnits);
    }

    public static byte[] Saved(World w)
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(w, ms);
        return ms.ToArray();
    }
}
