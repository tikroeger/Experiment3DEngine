using Sim.Ai;
using Sim.Levels;
using Sim.Rules;
using Sim.Scenarios;

namespace Sim.Tests.Houses;

/// <summary>
/// A small haunted house as the author of a game would write one: what is where in evening-house.level, what follows from what in
/// evening-house.json, and here only what has no data form. For tests; no game.
/// </summary>
internal sealed class EveningHouse
{
    public readonly Simulation Sim;
    public readonly Nerves Nerves;
    public readonly Agent Wren, Osk, Ghost;
    public readonly List<string> Said = new();

    public EveningHouse(ulong seed = 5, string? rules = null)
    {
        var level = LevelReader.Read(Text("evening-house.level"), new LevelReadOptions { NewWorld = m => new World(m, Things()) });
        Sim = new Simulation(level.World);
        Sim.Lights.Ambient = (byte)level.Settings.Int("light");
        LevelEntities.Spawn(level);
        Sim.Rooms.Define(level);
        Sim.Forces.Register(new Force("unrest") { Lifts = 5, Reach = 9 });

        var npcs = Sim.EnableNpcs(seed);
        var kit = new RulesKit(Sim, seed);
        Nerves = new Nerves(Sim, kit);
        Nerves.Register(Visitors);
        (Wren, Osk) = (Visitor("wren", 700), Visitor("osk", 1500));

        Ghost = Sim.Spawn("ghost", Sim.World.Markers["ghost"].Cell);
        Ghost.Team = Sim.Factions.Define("the dead");
        Sim.Scenario.State.Tag(Ghost, "ghost");
        // Doors do not hold it, walls do, and salt; it is seen where it is dark.
        Sim.Spirits.SetBody(Ghost, new AgentBody
        {
            Things = true, Floats = true, Traceless = true, StoppedBy = ["salt"],
            Seen = [new SeenIf { MaxLight = 60 }], Tie = new Tie { Zone = "haunted" },
        });
        npcs.Add(Ghost, new NpcArchetype { Name = "ghost", Behaviours = [new Haunt { Radius = 9 }, new Stalk { People = "visitors", Near = 3, Far = 6 }] });

        Sim.Scenario.RegisterAction("say", (_, _, text) => Said.Add(text ?? ""));
        Sim.Scenario.LoadJson(rules ?? Text("evening-house.json"));

        Agent Visitor(string name, long fearfulness)
        {
            var agent = Sim.Spawn(name, Sim.World.Markers[name].Cell);
            agent.CarrySlots = 4;
            agent.CarryCapacity = 10;
            Sim.Scenario.State.Tag(agent, "visitors");
            kit.Stats.Define(RuleOwner.Of(agent), Nerves.FearfulnessStat, fearfulness);
            Nerves.Add(agent, "visitor");
            return agent;
        }
    }

    private static long Points(double points) => (long)(points * Fixed.One);

    private static readonly NerveProfile Visitors = new("visitor")
    {
        Sources =
        [
            new(NerveCause.Always, Points(-0.5)),
            new(NerveCause.Dark, Points(2)) { Level = 50 },
            new(NerveCause.Alone, Points(1)) { Within = 6 },
            new(NerveCause.Near, Points(-5)) { Thing = "hearth", Within = 5 },
            new(NerveCause.Sees, Points(1)) { Thing = "doll", Shock = Points(6), Within = 12 },
            new(NerveCause.Sees, Points(4)) { Who = "ghost", Shock = Points(15), Within = 12 },
            new(NerveCause.Hears) { Level = 3, Shock = Points(10), Again = 5 },
        ],
        Reactions = [new("shaken", Points(30), Points(15)) { Tag = "shaken" }, new("panicked", Points(70), Points(40)) { Tag = "panicked" }],
    };

    private static EntityDefTable Things()
    {
        VerbDef[] take = [new(VerbNames.Take, 0.5, 1)];
        var defs = EntityDefTable.CreateDefault();
        defs.Add(new EntityDef("hearth") { BlocksMovement = true, LightRadius = 7, LightIntensity = 200 });
        defs.Add(new EntityDef("doll") { Carriable = true, Weight = 1, Verbs = take });
        defs.Add(new EntityDef("salt") { Properties = new Dictionary<string, EntityValue> { [StateKeys.Ward] = "salt" } });
        defs.Add(new EntityDef("vase") { Carriable = true, Weight = 2, Verbs = take });
        defs.Add(new EntityDef("cupboard") { BlocksMovement = true, Size = new(1, 2, 1) });
        defs.Add(new EntityDef("locket") { Carriable = true, Weight = 0.1, Verbs = take });
        return defs;
    }

    public static string Text(string name)
    {
        using var stream = typeof(EveningHouse).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException(name + " is missing");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public byte[] Save()
    {
        using var ms = new MemoryStream();
        WorldSerializer.Save(Sim.World, ms);
        return ms.ToArray();
    }

    /// <summary>A house set up afresh, and then the file.</summary>
    public static EveningHouse Load(byte[] file)
    {
        var house = new EveningHouse(seed: 99);
        WorldSerializer.LoadInto(house.Sim.World, new MemoryStream(file));
        return house;
    }
}

/// <summary>Walks the two through the evening with the orders a player has. It keeps nothing but how far each has got.</summary>
internal sealed class EveningBot
{
    private readonly int[] _at = new int[2];

    public EveningBot Copy()
    {
        var copy = new EveningBot();
        _at.CopyTo(copy._at, 0);
        return copy;
    }

    public void Act(EveningHouse house)
    {
        if (house.Sim.Scenario.Outcome != ScenarioOutcome.None) return;
        Follow(house, house.Wren, ref _at[0]);
        Follow(house, house.Osk, ref _at[1]);
    }

    private static void Follow(EveningHouse house, Agent who, ref int at)
    {
        var sim = house.Sim;
        if (who.Moving || who.InteractTarget != null) return;
        bool wren = who == house.Wren;
        switch (at)
        {
            case 0: Go(new(4, 1, wren ? 2 : 4), ref at); break;           // to the nursery door
            case 1: Go(new(wren ? 7 : 5, 1, 2), ref at); break;           // a look at the doll
            case 2: Go(new(wren ? 4 : 3, 1, 5), ref at); break;           // and away again
            case 3: Go(new(wren ? 10 : 9, 1, 5), ref at); break;          // the corridor
            case 4: Go(new(wren ? 14 : 12, 1, 10), ref at); break;        // the music room
            case 5 when !wren || sim.World.Zones["music"].Contains(house.Osk.Cell):
                if (wren) sim.OrderInteract(who, sim.Scenario.FindEntity("locket")!, VerbNames.Take);
                at++;
                break;
            case 6 when sim.Rooms.Current("corridor") == "long":
                Go(new(wren ? 3 : 2, 1, wren ? 7 : 6), ref at);           // back to the fire
                break;
        }

        void Go(Int3 to, ref int at)
        {
            if (who.Cell == to) at++;
            else sim.OrderMove(who, to);
        }
    }
}
