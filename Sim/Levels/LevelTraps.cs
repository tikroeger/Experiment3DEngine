namespace Sim.Levels;

/// <summary>
/// Hands the traps of a level to the simulation. A game calls <see cref="Set"/> once after reading a level and
/// spawning its objects (<see cref="LevelEntities.Spawn"/>). Not after loading a save: that has the traps as they were.
/// </summary>
public static class LevelTraps
{
    /// <summary>
    /// Adds every trap of the level. Throws <see cref="InvalidOperationException"/>, naming the trap and its line, if one
    /// cannot be: its name is taken, it speaks of an entity type that does not exist, or it would slide a part of a mover. Nothing has been added then.
    /// </summary>
    public static void Set(Level level, Simulation sim)
    {
        if (!ReferenceEquals(level.World, sim.World)) throw new ArgumentException("The level belongs to another world", nameof(sim));
        foreach (var def in level.Traps)
        {
            string where = $"trap '{def.Name}'" + (def.Line > 0 ? $" (line {def.Line})" : "");
            if (sim.TrapNamed(def.Name) != null) throw new InvalidOperationException($"{where}: there is a trap of that name already");
            try { TrapText.ReadTrap(TrapText.Write(def), new TrapPlaces(sim.World)); }
            catch (FormatException e) { throw new InvalidOperationException($"{where}: {e.Message}", e); }
            if (sim.TrapsIfAny is { } there && TrapText.Clash(def, there.All.Select(t => t.Def)) is { } clash) throw new InvalidOperationException($"{where}: {clash}");
            if (TrapSim.TakesFromMover(sim, def) is { } taken) throw new InvalidOperationException($"{where}: {taken}");
        }
        foreach (var def in level.Traps) sim.Traps.Add(def);
    }

    private const string Name = Scenarios.Scenario.EntityNameKey, Holds = "holds";

    /// <summary>What the entities an object becomes are known by (<see cref="Scenarios.Scenario.HandleOf"/>): itself and what it holds.</summary>
    internal static IEnumerable<string> Handles(LevelObject o)
    {
        yield return HandleOf(o.Type, o.Data.Text(Name));
        int i = 0;
        foreach (string type in o.Data.List(Holds)) yield return HandleOf(type, o.Data.Text($"{Holds}.{++i}.{Name}"));
    }

    /// <summary>The names given to an object and to what it holds.</summary>
    internal static IEnumerable<string> Names(LevelObject o)
    {
        if (o.Data.Text(Name) is { Length: > 0 } name) yield return name;
        for (int i = o.Data.List(Holds).Count(); i > 0; i--)
            if (o.Data.Text($"{Holds}.{i}.{Name}") is { Length: > 0 } inner) yield return inner;
    }

    private static string HandleOf(string type, string? name) => string.IsNullOrEmpty(name) ? type : name;

    /// <summary>The data of an object with other names for it and for what it holds.</summary>
    internal static IEnumerable<KeyValuePair<string, string>> Renamed(LevelObject o, IEnumerable<KeyValuePair<string, string>> data, Func<string, string> rename)
    {
        var all = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in data) all[key] = value;
        int i = -1;
        foreach (string handle in Handles(o))
        {
            string key = ++i == 0 ? Name : $"{Holds}.{i}.{Name}", name = rename(handle);
            if (name != handle) all[key] = name;
        }
        return all;
    }
}
