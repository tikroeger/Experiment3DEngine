using System.Text.Json;
using System.Text.Json.Serialization;
using Sim;

namespace Steam;

/// <summary>A level as data: who pays for what, what there is to buy and what has to be done first. Read from <c>Levels/steam-*.json</c>.</summary>
/// <param name="Purse">Crowns at the beginning.</param>
/// <param name="Edition">Goes up whenever something on the map moves: saves of another edition are refused.</param>
/// <param name="Limit">So far below zero the purse may go.</param>
/// <param name="Scuttle">What a scuttle of coal costs (10 units of the simulation, 25 kg).</param>
/// <param name="Wagon">The same where a store takes it by the wagon.</param>
/// <param name="Wage">For each worker, each day after their first.</param>
/// <param name="Rent">For the ground the works stand on, every day.</param>
/// <param name="Rush">Hours in which somebody wants more than usual. Saves know them by their number: new ones only at the end, and none taken out, or an old save means another customer.</param>
/// <param name="Refund">Of a hundred crowns so many come back for what is taken down.</param>
/// <param name="Storey">Where the work of the two hands parts: what stands at this height or above it is up, all else down.</param>
/// <param name="SecondIsUp">The second hand has the upper floors, and not the lower ones.</param>
/// <param name="Intro">What the first page says; words between two stars stand out.</param>
/// <param name="Hired">What is said when the second hand comes.</param>
/// <param name="Helper">What the second hand is good for, for the shop.</param>
/// <param name="Won">What the card says once the level is done.</param>
/// <param name="Goal">So many customers served well for one whole day, whichever they are: that is praised, and without an <paramref name="Order"/> the level is done.</param>
/// <param name="Order">The great order that has to be kept to win.</param>
public sealed record SteamLevel(string Name, string Map, double Purse, double Limit, double Scuttle, double Wage,
    CustomerDef[] Customers, OfferDef[] Offers, int Goal, SetDef[] Sets, ShelfDef[] Catalogue, int Edition = 1, double Rent = 0, RushDef[]? Rush = null, int Refund = 100, int Storey = 3, bool SecondIsUp = false, string Intro = "", string Hired = "", string Helper = "", string Won = "", double Wagon = 0, OrderDef? Order = null)
{
    [JsonIgnore] public RushDef[] Rushes => Rush ?? [];

    /// <summary>"14:30" in seconds of the clock.</summary>
    internal static long TimeOf(string text) => Sim.Scenarios.ScenarioClock.TryParseTime(text, out long at) ? at : throw new InvalidDataException($"'{text}' should be a time of a day, like 14:30");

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
        if (Rushes.Where(r => r.Wins).ToList() is var great && (Order == null) != (great.Count == 0) || Order != null && (Order.Keep < 1 || Order.Keep > great.Count || great.Any(r => r.Day != great[0].Day)))
            throw new InvalidDataException($"{file}: the great order needs wishes that win, as many as are to be kept, all on one day");
        foreach (var c in Customers)
        {
            if (c.Hours.Count == 0 || c.Wants < 1 || c.Price <= 0 || c.Per < 1) throw new InvalidDataException($"{file}: '{c.Name}' wants nothing or pays nothing");
            if (Offers.Count(o => o.Customer == c.Name) != 1) throw new InvalidDataException($"{file}: '{c.Name}' needs exactly one offer");
        }
        foreach (var t in Things)
            if (t.Drawing > 0 && t.After != null) throw new InvalidDataException($"{file}: '{t.Name}' has two locks; one is enough");
        foreach (var s in Sets)
        {
            if (s.Pieces.FirstOrDefault(p => Things.All(t => t.Name != p.Thing)) is { } odd) throw new InvalidDataException($"{file}: the set '{s.Name}' needs a {odd.Thing}, which is not in the catalogue");
            if ((s.Needs ?? []).Concat(s.Instead ?? []).FirstOrDefault(n => Sets.All(o => o.Name != n)) is { } none) throw new InvalidDataException($"{file}: there is no set '{none}'");
        }
    }

    internal static Int3 CellOf(string text) => text.Split(',') is [var x, var y, var z] ? new(int.Parse(x), int.Parse(y), int.Parse(z)) : throw new InvalidDataException($"'{text}' should be x,y,z");

    [JsonIgnore] public IEnumerable<ThingDef> Things => Catalogue.SelectMany(s => s.Things);
}

/// <summary>Somebody who pays for power. What they do with it is no business of the works: it goes out through the wall.</summary>
/// <param name="Type">What stands there and takes it (<see cref="SteamDefs"/>).</param>
/// <param name="At">Where, as "x,y,z".</param>
/// <param name="Wants">Units in each step of the networks (a tenth of a second) while they are open.</param>
/// <param name="From">The speed below which it is no use to them.</param>
/// <param name="Times">When they want it, as "06:30-12:00".</param>
/// <param name="Price">Crowns for <paramref name="Per"/> units.</param>
/// <param name="Sold">What is sold, for the page of the day.</param>
/// <param name="Turn">Quarter turns of what stands there; without any, the power comes to it from the west.</param>
/// <param name="Thread">Of a mill: for how many minutes the floor stands when the shaft sags and the threads break: they are tied again by hand. 0 for all whose work bears it.</param>
/// <param name="Breaks">Turns of the shaft under which they strain, and break if it lasts; without it <paramref name="From"/>.</param>
/// <param name="On">Of a mill: the floor whose work they go on with.</param>
/// <param name="Stuff">What they get from it.</param>
/// <param name="Stock">For how many minutes they have that lying by.</param>
public sealed record CustomerDef(string Name, string Title, string Type, string At, int Wants, int From, string[] Times, double Price, int Per, string Sold, int Turn = 0, int Thread = 0, int Breaks = 0, string On = "", string Stuff = "", int Stock = 0)
{
    /// <summary>The same in seconds of the clock.</summary>
    [JsonIgnore] public IReadOnlyList<(int From, int To)> Hours { get; } = Times.Select(Span).ToArray();
    [JsonIgnore] public Int3 Cell { get; } = SteamLevel.CellOf(At);
    [JsonIgnore] public int StockSeconds => Stock * 60 / SteamGame.ClockRate;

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

/// <summary>Things that are bought together because only together they are any use, with a place for each.</summary>
/// <param name="Called">How one says it in a sentence: "a steam engine".</param>
/// <param name="Needs">Sets that have to stand first.</param>
/// <param name="Instead">Sets that cannot be had beside this one: the same machine in another place, or one that would take its place.</param>
/// <param name="Was">Its pieces as earlier plans had them, the oldest first: such a plan goes on counting in a works where one of its pieces stands that today's plan does not have, for what is left of them would be in the way.</param>
public sealed record SetDef(string Name, string Title, string About, PieceDef[] Pieces, string[]? Needs = null, string? Called = null, string[]? Instead = null, string? Place = null, PieceDef[][]? Was = null)
{
    /// <summary>With its article, for the middle of a sentence.</summary>
    [JsonIgnore] public string Said => Called ?? $"the {Title.ToLowerInvariant()}";
}

/// <summary>One piece of a set.</summary>
/// <param name="At">Its cell, or the corners of a line of pipe with spaces between them.</param>
/// <param name="Name">What others know it by.</param>
/// <param name="Gauge">Of a regulator: what it goes by, with <paramref name="Sets"/> what it sets, and what it holds.</param>
/// <param name="Open">How far the fitter leaves it open, 0 to 1000; without it, as such a thing is delivered.</param>
/// <param name="Water">Cold water that the fitter fills into a boiler.</param>
public sealed record PieceDef(string Thing, string At, int Turn = 0, string? Name = null, string? Gauge = null, string? Sets = null, int Target = 0, int Band = 0, int? Open = null, int Water = 0)
{
    [JsonIgnore] public IReadOnlyList<Int3> Corners { get; } = At.Split(' ').Select(SteamLevel.CellOf).ToArray();
}

public sealed record ShelfDef(string Heading, ThingDef[] Things);

/// <summary>Something in the catalogue. It has at most one lock: shown after somebody has been served for so many seconds, or bought once as a drawing.</summary>
public sealed record ThingDef(string Name, int Cost, int Drawing = 0, Dictionary<string, int>? After = null);
