using System.Reflection;
using Sim;
using Sim.Ai;
using Xunit;

namespace Sim.Tests;

/// <summary>
/// The state of a behaviour is read field by field, whatever the values are. A file with values that
/// cannot be (damaged on disk, or tampered with) may be refused, or played on as if the
/// behaviour began afresh. It must not throw in the middle of the game.
/// </summary>
public class NpcDamagedStateTests
{
    private static readonly Waypoint[] Route = { new(new(2, 1, 2), 0.2), new(new(8, 1, 2)), new(new(8, 1, 8), 0.1, 1.0) };

    private static readonly (string Name, Func<Behaviour> Make)[] Kinds =
    {
        ("patrol", () => new Patrol { Waypoints = Route }),
        ("patrol back and forth", () => new Patrol { Waypoints = Route, Loop = false }),
        ("wander", () => new Wander { Centre = new(6, 1, 6), Radius = 4 }),
        ("investigate", () => new Investigate()),
        ("pursue", () => new Pursue()),
        ("flee", () => new Flee()),
        ("work", () => new WorkCells { Cells = new Int3[] { new(4, 1, 4), new(5, 1, 4), new(9, 1, 9) } }),
        ("idle", () => new Idle()),
    };

    public static IEnumerable<object[]> Names() => Kinds.Select(k => new object[] { k.Name });

    [Theory]
    [MemberData(nameof(Names))]
    public void ValuesThatCannotBeNeverThrowLater(string kind)
    {
        var make = Kinds.First(k => k.Name == kind).Make;
        int tried = 0;
        for (var type = make().GetType(); type != typeof(object); type = type.BaseType!)
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                foreach (object value in Odd(field.FieldType))
                {
                    var (sim, behaviour) = World(make);
                    for (int i = 0; i < 30; i++) sim.Step();
                    var file = Save(sim.World);
                    field.SetValue(behaviour, value);
                    var damaged = Save(sim.World);
                    if (file.AsSpan().SequenceEqual(damaged)) continue; // not something that is saved
                    tried++;

                    var (other, _) = World(make);
                    try { WorldSerializer.LoadInto(other.World, new MemoryStream(damaged)); }
                    catch (InvalidDataException) { continue; }
                    var thrown = Record.Exception(() => { for (int i = 0; i < 60 * 6; i++) other.Step(); });
                    Assert.True(thrown == null, $"{field.Name} = {value}: {thrown}");
                }
            }
        Assert.True(tried > 0 || kind == "idle", "nothing was damaged");
    }

    private static IEnumerable<object> Odd(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(int)) return new object[] { int.MinValue, -128 << 24, -7, -1, 1000, int.MaxValue };
        if (type == typeof(long)) return new object[] { long.MinValue, -1L, long.MaxValue };
        if (type == typeof(double)) return new object[] { double.NaN, double.NegativeInfinity, double.PositiveInfinity, -1e300 };
        if (type == typeof(Int3)) return new object[] { new Int3(int.MinValue, int.MinValue, int.MinValue), new Int3(int.MaxValue, 1, int.MaxValue), new Int3(3, 900, 3) };
        if (type.IsEnum) return new[] { Enum.ToObject(type, -1), Enum.ToObject(type, 200) };
        return Array.Empty<object>();
    }

    private static byte[] Save(World world)
    {
        using var file = new MemoryStream();
        WorldSerializer.Save(world, file);
        return file.ToArray();
    }

    private static (Simulation, Behaviour) World(Func<Behaviour> make)
    {
        var world = new World(MaterialTable.CreateDefault());
        world.SetSolidBox(new(0, 0, 0), new(11, 0, 11), 1);
        foreach (var c in new Int3[] { new(4, 1, 4), new(5, 1, 4), new(9, 1, 9) }) world.SetFill(c, world.Materials.Id("snow"), 255);
        var sim = new Simulation(world);
        var npcs = sim.EnableNpcs(1);
        var kind = npcs.Register(new NpcArchetype { Name = "guard", Behaviours = new[] { make() }, ReactionSeconds = 0 });
        var agent = sim.Spawn("guard", new(2, 1, 2));
        agent.Team = sim.Factions.Define("guards");
        var brain = npcs.Add(agent, kind);
        var other = sim.Spawn("other", new(6, 1, 6));
        other.Team = sim.Factions.Define("others");
        sim.Factions.Set(agent.Team, other.Team, Relation.Hostile);
        npcs.RaiseStimulus(new(7, 1, 3), InterestKind.Noise, 1, sightRequired: false);
        return (sim, brain.Behaviours[0]);
    }
}
