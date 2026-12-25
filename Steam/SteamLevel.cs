using System.Text.Json;
using System.Text.Json.Serialization;
using Sim;

namespace Steam;

/// <summary>A level as data: who pays for what, what there is to buy and what has to be done first. Read from <c>Levels/steam-*.json</c>.</summary>
/// <param name="Purse">Crowns at the beginning.</param>
/// <param name="Limit">So far below zero the purse may go.</param>
/// <param name="Scuttle">What a scuttle of coal costs (10 units of the simulation, 25 kg).</param>
/// <param name="Wage">For each worker, each day after their first.</param>
/// <param name="Goal">So many customers served well for one whole day, whichever they are, and the level is done.</param>
public sealed record SteamLevel(string Name, string Map, double Purse, double Limit, double Scuttle, double Wage,
    CustomerDef[] Customers, OfferDef[] Offers, int Goal, ShelfDef[] Catalogue)
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    public static SteamLevel Read(string name)
    {
        var level = JsonSerializer.Deserialize<SteamLevel>(Resource(name + ".json"), Options) ?? throw new InvalidDataException($"{name}.json is empty");
        level.Check(name);
        return level;
    }

    internal static string Resource(string name)
    {
        using var stream = typeof(SteamLevel).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"{name} is missing from the library");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>A name written wrongly is said at once and not when a player comes to it.</summary>
    private void Check(string file)
    {
        var known = Customers.Select(c => c.Name).ToHashSet();
        if (known.Count != Customers.Length) throw new InvalidDataException($"{file}: two customers of one name");
        foreach (string name in Offers.Select(o => o.Customer).Concat(Offers.SelectMany(o => o.After?.Keys.AsEnumerable() ?? [])).Concat(Things.SelectMany(t => t.After?.Keys.AsEnumerable() ?? [])))
            if (!known.Contains(name)) throw new InvalidDataException($"{file}: there is no customer '{name}'");
        if (Goal < 1 || Goal > Customers.Length) throw new InvalidDataException($"{file}: goal should be a number of customers");
        foreach (var c in Customers)
        {
            if (c.Hours.Count == 0 || c.Wants < 1 || c.Price <= 0 || c.Per < 1) throw new InvalidDataException($"{file}: '{c.Name}' wants nothing or pays nothing");
            if (Offers.Count(o => o.Customer == c.Name) != 1) throw new InvalidDataException($"{file}: '{c.Name}' needs exactly one offer");
        }
        foreach (var t in Things)
            if (t.Drawing > 0 && t.After != null) throw new InvalidDataException($"{file}: '{t.Name}' has two locks; one is enough");
    }

    [JsonIgnore] public IEnumerable<ThingDef> Things => Catalogue.SelectMany(s => s.Things);
}

/// <summary>Somebody who pays for steam or power.</summary>
/// <param name="Type">What stands there and takes it (<see cref="SteamDefs"/>).</param>
/// <param name="At">Where, as "x,y,z".</param>
/// <param name="Wants">Units in each step of the networks (a tenth of a second) while they are open.</param>
/// <param name="From">The pressure or speed below which it is no use to them.</param>
/// <param name="Times">When they want it, as "06:30-12:00".</param>
/// <param name="Price">Crowns for <paramref name="Per"/> units.</param>
/// <param name="Sold">What is sold, for the page of the day: steam or power.</param>
public sealed record CustomerDef(string Name, string Title, string Type, string At, int Wants, int From, string[] Times, double Price, int Per, string Sold)
{
    /// <summary>The same in seconds of the clock.</summary>
    [JsonIgnore] public IReadOnlyList<(int From, int To)> Hours { get; } = Times.Select(Span).ToArray();
    [JsonIgnore] public Int3 Cell { get; } = At.Split(',') is [var x, var y, var z] ? new(int.Parse(x), int.Parse(y), int.Parse(z)) : throw new InvalidDataException($"'{Name}': at should be x,y,z");

    public bool OpenAt(long second) => Hours.Any(h => second >= h.From && second < h.To);

    private static (int, int) Span(string text)
    {
        if (text.Split('-') is not [var a, var b] || !Sim.Scenarios.ScenarioClock.TryParseTime(a, out long from) || !Sim.Scenarios.ScenarioClock.TryParseTime(b, out long to) || from >= to)
            throw new InvalidDataException($"'{text}' should be two times of a day, like 06:30-12:00");
        return ((int)from, (int)to);
    }
}

/// <summary>A customer who may be had: from the beginning, or after others have been served for so many seconds (of play) in all.</summary>
public sealed record OfferDef(string Customer, bool Signed = false, Dictionary<string, int>? After = null);

public sealed record ShelfDef(string Heading, ThingDef[] Things);

/// <summary>Something in the catalogue. It has at most one lock: shown after somebody has been served for so many seconds, or bought once as a drawing.</summary>
public sealed record ThingDef(string Name, int Cost, int Drawing = 0, Dictionary<string, int>? After = null);
