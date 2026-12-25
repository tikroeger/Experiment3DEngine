using System.Text.Json;
using Sim;
using Sim.Rules;

namespace Brigade;

/// <summary>One of the calls in <c>Levels/brigade-calls.json</c>, where it is said what the numbers mean.</summary>
public sealed record CallDef
{
    public required string Name { get; init; }
    public required string Title { get; init; }
    public required string Text { get; init; }
    public required string Level { get; init; }
    public required int Storeys { get; init; }
    public required int Hose { get; init; }
    public required int Tank { get; init; }
    public required int[] People { get; init; }
    public required int Rooms { get; init; }
    public required int Pieces { get; init; }
    public required int Hot { get; init; }
    public required int Burning { get; init; }
    public required int OpenDoors { get; init; }
    public required int LockedDoors { get; init; }
    public required int Mistakes { get; init; }
}

/// <summary>Everything in the file: the calls, and the names from which households are made up.</summary>
public sealed record CallBook
{
    public required CallDef[] Calls { get; init; }
    public required string[] Families { get; init; }
    public required string[] Adults { get; init; }
    public required string[] Children { get; init; }
    public required string[] Old { get; init; }

    private static CallBook? _loaded;

    public static CallBook Load() => _loaded ??= JsonSerializer.Deserialize<CallBook>(BrigadeGame.Resource("brigade-calls.json"),
        new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
        ?? throw new InvalidDataException("brigade-calls.json is empty");

    public CallDef Find(string name) => Calls.FirstOrDefault(c => c.Name == name) ?? throw new KeyNotFoundException($"There is no call '{name}'");
}

/// <summary>Somebody who is at home tonight.</summary>
public sealed record Sleeper(string Name, PersonKind Kind, string Flat, string Room, bool Awake);

/// <summary>What one neighbour says. It need not be true.</summary>
/// <param name="Flat">The flat it is about, "" if about none.</param>
/// <param name="Count">How many people are said to be in there.</param>
public sealed record Word(string Flat, int Count, string Text);

/// <summary>What the seed makes of a call: where it burns, who is at home, which doors are open or locked, what is said in the street.</summary>
public sealed class CallSetup
{
    /// <summary>Rooms by their zone, such as "s2.left_kitchen".</summary>
    public List<string> Burning { get; } = new();
    public List<Sleeper> People { get; } = new();
    public List<string> OpenDoors { get; } = new();
    public List<string> LockedDoors { get; } = new();
    public List<Word> Words { get; } = new();
    /// <summary>The name of the household of each flat that has one, whether anybody is at home or not.</summary>
    public SortedDictionary<string, string> Families { get; } = new(StringComparer.Ordinal);
    /// <summary>Marker x of the hydrant: it is at one end of the street or the other.</summary>
    public bool HydrantEast { get; private set; }

    /// <summary>"s2.left" is "second floor, left"; the storey at the street is the ground floor.</summary>
    public static string FlatLabel(string flat)
    {
        if (flat.Length < 4) return flat;
        string[] floors = ["ground floor", "first floor", "second floor", "third floor"];
        return $"{floors[Math.Clamp(flat[1] - '1', 0, floors.Length - 1)]}, {flat[3..]}";
    }

    public static CallSetup Draw(CallDef call, CallBook book, RandomStream dice)
    {
        var setup = new CallSetup { HydrantEast = dice.Chance(1, 2) };
        var flats = new List<string>();
        for (int s = 1; s <= call.Storeys; s++) { flats.Add($"s{s}.left"); flats.Add($"s{s}.right"); }

        // Where it burns: never in the top storey, or there would be nobody above it to fetch; two fires are on different storeys.
        var origins = flats.Where(f => f[1] - '0' < call.Storeys && f[1] - '0' > (call.Storeys > 3 ? 1 : 0)).ToList();
        dice.Shuffle(origins);
        for (int i = 0; i < call.Rooms && origins.Count > 0; i++)
        {
            string flat = origins[0];
            setup.Burning.Add($"{flat}_{(dice.Chance(2, 3) ? "kitchen" : dice.Chance(1, 2) ? "front" : "bedroom")}");
            origins.RemoveAll(f => f[1] == flat[1]);
        }

        setup.DrawHouseholds(call, book, dice, flats);

        foreach (string flat in flats)
        {
            bool burning = setup.Burning.Any(b => b.StartsWith(flat, StringComparison.Ordinal));
            foreach (string room in new[] { "kitchen", "bedroom" })
                if (dice.Chance(call.OpenDoors, 100) && !(burning && setup.People.Any(p => p.Room == $"{flat}_{room}"))) setup.OpenDoors.Add($"{flat}_{room}_door");
            // Where it burns the flat's own door is shut, or the stairs would be lost before anybody is there.
            if (!burning && dice.Chance(call.LockedDoors, 100)) setup.LockedDoors.Add($"{flat}_door");
        }
        return setup;
    }

    private void DrawHouseholds(CallDef call, CallBook book, RandomStream dice, List<string> flats)
    {
        List<string> families = [.. book.Families], adults = [.. book.Adults], children = [.. book.Children], old = [.. book.Old];
        foreach (var names in new[] { families, adults, children, old }) dice.Shuffle(names);
        for (int i = 0; i < flats.Count; i++) Families[flats[i]] = families[i % families.Count];

        // Households are filled one after the other until enough people are at home. Those above the fire come first.
        int count = call.People[0] + dice.Next(call.People[1] - call.People[0] + 1);
        int fire = Burning.Max(b => b[1] - '0');
        var order = flats.ToList();
        dice.Shuffle(order);
        order = order.OrderByDescending(f => f[1] - '0' > fire ? 1 : 0).ToList();
        int emptyAbove = call.Storeys > 2 ? 1 : 0;
        foreach (string flat in order)
        {
            int left = count - People.Count;
            if (left <= 0) break;
            if (flat[1] - '0' > fire && emptyAbove > 0 && order.IndexOf(flat) > 1) { emptyAbove--; continue; }
            bool burns = Burning.Any(b => b.StartsWith(flat, StringComparison.Ordinal));
            // From where it burns most have run already; one may be cut off behind a door.
            int size = burns ? Math.Min(left, dice.Next(2)) : Math.Min(left, 1 + dice.Next(3));
            for (int n = 0; n < size; n++)
            {
                var kind = n == 0 ? (dice.Chance(1, 4) ? PersonKind.Old : PersonKind.Adult) : dice.Chance(3, 5) ? PersonKind.Child : PersonKind.Adult;
                var names = kind switch { PersonKind.Child => children, PersonKind.Old => old, _ => adults };
                if (names.Count == 0) continue;
                string room = kind == PersonKind.Child || dice.Chance(3, 5) ? "bedroom" : dice.Chance(1, 3) ? "kitchen" : "front";
                // Nobody sleeps in the room that burns.
                if (burns) room = Burning.Contains($"{flat}_bedroom") ? "kitchen" : "bedroom";
                People.Add(new(names[0], kind, flat, $"{flat}_{room}", dice.Chance(1, 8)));
                names.RemoveAt(0);
            }
        }
        DrawWords(call, dice, flats);
    }

    private void DrawWords(CallDef call, RandomStream dice, List<string> flats)
    {
        foreach (string flat in flats)
        {
            int home = People.Count(p => p.Flat == flat), young = People.Count(p => p.Flat == flat && p.Kind == PersonKind.Child);
            string family = Families[flat], where = FlatLabel(flat);
            bool mistaken = dice.Chance(call.Mistakes, 100);
            if (home == 0)
            {
                if (mistaken) Words.Add(new(flat, 2, $"The {Plural(family)} must be in there, {where}. I saw a light!"));
                else if (dice.Chance(1, 2)) Words.Add(new(flat, 0, $"The {Plural(family)} are away with the barge. {Capital(where)}: nobody."));
                continue;
            }
            // A mistake is that nobody thinks of them, or that a child is forgotten.
            if (mistaken && (young == 0 || dice.Chance(1, 2))) continue;
            int said = mistaken ? home - young : home;
            string who = said == 0 ? "somebody" : said == 1 ? "one" : said == 2 ? "two" : "three";
            string children = mistaken || young == 0 ? "" : young == 1 ? ", one of them a child" : $", {(young == 2 ? "two" : "three")} of them children";
            if (home == 1 && young == 0) Words.Add(new(flat, 1, $"One {family} lives alone, {where}."));
            else Words.Add(new(flat, Math.Max(1, said), $"The {Plural(family)}, {where}: {who} at home{children}."));
        }
        dice.Shuffle(Words);
    }

    private static string Plural(string name) => name.EndsWith('s') || name.EndsWith("ch", StringComparison.Ordinal) ? name + "es" : name + "s";
    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];
}
