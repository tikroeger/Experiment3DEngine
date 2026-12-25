using Sim;
using Sim.Ai;
using Xunit.Abstractions;
using static Sim.Tests.PlantWorld;

namespace Sim.Tests;

/// <summary>
/// A bot in the place of a player: an empty yard with a pond, a box of iron to pay with, a heap of coal in a box and two people.
/// It builds a plant out of <see cref="PlantMachines"/> with the calls a building mode uses, feeds it by hand and later by belt.
/// </summary>
public class PlantSceneTests(ITestOutputHelper output)
{
    private const int Iron = 400;

    private static Simulation Site()
    {
        var sim = PlantMachineTests.Yard(32, costs: true);
        var w = sim.World;
        w.AmbientTemperature = 15;
        for (int x = 12; x <= 14; x++)
            for (int z = 17; z <= 19; z++)
            {
                w.SetSolid(new(x, 0, z), MaterialTable.Air);
                w.SetFill(new(x, 0, z), w.Materials.Id("water"), 255);
            }
        foreach (var (name, cell, good, count) in new (string, Int3, string?, int)[]
            { ("depot", new(3, 1, 3), "iron", Iron), ("coal", new(3, 1, 10), "coal", 200), ("ashes", new(6, 1, 6), null, 0), ("store", new(24, 1, 7), null, 0) })
        {
            var box = sim.Entities.Spawn("box", cell)!;
            box.Set("name", name);
            if (good != null) Assert.Equal(count, sim.Machines.Put(box, sim.Good(good), count));
        }
        for (int i = 0; i < 2; i++) sim.Crew.Enlist(sim.Spawn("hand" + i, new Int3(5 + i, 1, 8)));
        return Run(sim);
    }

    /// <summary>What the game does at every start, also before a load.</summary>
    private static Simulation Run(Simulation sim)
    {
        sim.Building.Funds = new BoxFunds(sim, _ => sim.Entities.All.Where(e => e.Get("name").AsText == "depot"));
        return sim;
    }

    private static Simulation Again(Simulation sim)
    {
        var w = new World(MaterialTables.CreateFlammable(), PlantMachineTests.Goods());
        var twin = Run(PlantMachineTests.Define(new Simulation(w) { WeatherArea = sim.WeatherArea }, true));
        WorldSerializer.LoadInto(w, new MemoryStream(Bytes(sim)));
        return twin;
    }

    private static Entity Named(Simulation sim, string name) => sim.Entities.All.Single(e => e.Get("name").AsText == name);

    private void Do(Simulation sim, params BuildItem[] items)
    {
        var check = sim.Building.Build(new BuildOrder(items));
        Assert.True(check.Ok, $"{items[0]}: {check.First}, missing {string.Join(", ", check.Missing)}");
    }

    private static BuildItem One(string what, int x, int y, int z, int turn = 0, string? name = null) =>
        new(what, new(x, y, z), turn) { State = name == null ? Array.Empty<(string, EntityValue)>() : new (string, EntityValue)[] { ("name", name) } };

    private void Lay(Simulation sim, string kind, params (int X, int Y, int Z)[] corners)
    {
        for (int i = 1; i < corners.Length; i++)
        {
            var (a, b) = (corners[i - 1], corners[i]);
            var run = sim.Building.Line(kind, new(a.X, a.Y, a.Z), new(b.X, b.Y, b.Z));
            Do(sim, (i == 1 ? run : run.Where(r => r.Cell != new Int3(a.X, a.Y, a.Z))).ToArray());
        }
    }

    private void Build(Simulation sim)
    {
        Do(sim, One("firebox", 10, 1, 10, name: "fire"));
        Do(sim, One("boiler", 10, 2, 10));
        Do(sim, One("safety_valve", 11, 3, 11), One("ash_pan", 10, 1, 9, name: "pan"));
        Do(sim, One("steam_valve", 12, 2, 10, name: "main"));
        Lay(sim, "steam_pipe", (13, 2, 10), (13, 1, 10), (14, 1, 10));
        Do(sim, One("engine", 15, 1, 10, name: "engine"), One("generator", 17, 1, 10, name: "generator"));
        Lay(sim, "wrapped_steam_pipe", (15, 2, 10), (15, 2, 12), (15, 1, 12), (16, 1, 12));
        Lay(sim, "wrapped_steam_pipe", (15, 3, 12), (15, 3, 13), (10, 3, 13), (10, 2, 13)); // over the supply and round it, for steam pipes join wherever they touch
        Lay(sim, "wrapped_steam_pipe", (14, 1, 12), (14, 1, 12));
        Do(sim, One("condenser", 17, 1, 12), One("electric_pump", 21, 1, 12, name: "cooling"), One("cooling_tower", 23, 1, 12));
        Lay(sim, "water_pipe", (20, 1, 12), (19, 1, 12), (19, 1, 14), (25, 1, 14), (25, 1, 12));
        Lay(sim, "water_pipe", (22, 1, 12), (22, 1, 12));
        Do(sim, One("electric_pump", 10, 2, 12, 3, "feed"), One("electric_pump", 14, 1, 11, 1, "drain"));
        Do(sim, One("one_way_valve", 11, 2, 12, 3, "fill"));
        Lay(sim, "water_pipe", (18, 1, 14), (11, 1, 14), (11, 2, 14), (11, 2, 13));
        Do(sim, One("well", 12, 1, 17));
        Lay(sim, "water_pipe", (12, 1, 16), (12, 1, 15));
        Lay(sim, "wire", (10, 1, 12), (10, 0, 12), (10, 0, 11), (21, 0, 11), (21, 0, 12));
        Lay(sim, "wire", (17, 0, 10), (17, 0, 10));
        Lay(sim, "wire", (19, 0, 10), (19, 0, 9));
        Do(sim, One("lathe", 19, 1, 9, name: "lathe"));

        // In front of the boiler and turned to it; then a regulator each for the fire, the feed pump and the first filling.
        Do(sim, One("pressure_gauge", 10, 2, 9, 2, "boiler"), One("water_glass", 11, 2, 9, 2, "glass"));
        foreach (var (z, gauge, sets, target, band) in new[] { (12, "boiler", "fire", 700, 150), (13, "glass", "feed", 700, 50), (14, "glass", "fill", 600, 0) })
        {
            Do(sim, One("regulator", 8, 1, z, name: "sets " + sets));
            var regulator = Named(sim, "sets " + sets);
            Assert.True(sim.Machines.Point(regulator, Named(sim, gauge)).IsNone && sim.Machines.Point(regulator, Named(sim, sets)).IsNone);
            sim.Machines.Regulate(regulator, target, band);
        }
    }

    private void Tell(Simulation sim, string when)
    {
        NetworkState At(string kind, int x, int y, int z) => sim.Networks.StateAt(new(x, y, z), sim.Networks.Catalog.KindId(kind));
        string S(NetworkState s) => $"{s.Pressure / 100.0:0.0}bar {s.Celsius:0}C level {s.Level}";
        output.WriteLine($"{when}: boiler {S(At("boiler", 10, 2, 10))}; supply {S(At("steam_pipe", 14, 1, 10))}; exhaust {S(At("wrapped_steam_pipe", 15, 2, 10))}; cooling {S(At("water_pipe", 20, 1, 12))}; shaft {At("shaft", 17, 1, 10).Speed}; "
            + $"parts {sim.Machines.Held(sim.Good("part"))}, coal {sim.Machines.Held(sim.Good("coal"))}, ash {sim.Machines.Held(sim.Good("ash"))}, iron left {sim.Building.Funds!.Has(0, "iron")}");
        output.WriteLine("    " + string.Join("; ", sim.Machines.All.Where(m => m.Def!.Slots == 0 || m.Def.Outlet != null).Select(m => $"{m.Entity!.Def.Name} {m.Status} {m.For}".TrimEnd())));
    }

    private static void Hand(Simulation sim, Agent boss, string machine, string verb, int times)
    {
        for (int i = 0; i < times; i++)
        {
            Assert.True(sim.OrderInteract(boss, Named(sim, machine), verb).Accepted, $"{machine} {verb}");
            for (int k = 0; k < 200 && (k < 2 || boss.Moving || boss.Job != null); k++) sim.Steps(1);
        }
    }

    /// <summary>What the player has people do: feed the fire by hand, take the ash away, keep the lathe going.</summary>
    private static Haul Orders(Simulation sim)
    {
        var crew = sim.Crew;
        crew.Add(sim.Good("ash"), 0, Named(sim, "pan"), Named(sim, "ashes"), 3, keep: true);
        crew.Add(sim.Good("iron"), 4, Named(sim, "depot"), Named(sim, "lathe"), 1, keep: true);
        crew.Add(sim.Good("part"), 0, Named(sim, "lathe"), Named(sim, "store"), 1, keep: true);
        return crew.Add(sim.Good("coal"), 2, Named(sim, "coal"), Named(sim, "fire"), 2, keep: true);
    }

    [Fact]
    public void A_bot_builds_a_plant_and_runs_it()
    {
        var sim = Site();
        var dear = sim.Building.Check(new BuildOrder(Enumerable.Range(0, 24).Select(i => One("engine", 2 + 3 * (i % 8), 1, 22 + i / 8 * 2)).ToArray()));
        Assert.Equal(BuildReason.TooExpensive, dear.First);
        Assert.Equal(new GoodsAmount("iron", 24 * 20 - Iron), Assert.Single(dear.Missing));

        Build(sim);
        long paid = Iron - sim.Building.Funds!.Has(0, "iron");
        Assert.InRange(paid, 150, 300);
        var boss = sim.Spawn("boss", new Int3(13, 1, 7));
        int byHand = Orders(sim).Id;
        var news = new SortedDictionary<string, int>(StringComparer.Ordinal);
        sim.Machines.StatusChanged += m => news[m.Entity!.ToString()] = news.GetValueOrDefault(m.Entity.ToString()) + 1;

        // Steam up, then somebody opens the main valve.
        for (int i = 0; i < 1000 && sim.Networks.FindGauge("boiler")!.Value < 450; i++) sim.Steps(1);
        Tell(sim, "steam up");
        Hand(sim, boss, "main", PlantHands.OpenMore, 4);
        sim.Steps(600);
        Tell(sim, "a minute later");
        long parts = PlantWorld.All(sim, "part");
        Assert.True(parts >= 5, $"{parts} parts");

        // Now the coal comes by itself: out of its box, over a belt into a hopper that pours into the firebox.
        Do(sim, One("coal_hopper", 9, 1, 10, 1, "hopper"));
        Do(sim, sim.Building.BeltLine("belt", new(5, 1, 10), new(8, 1, 10)).ToArray());
        Do(sim, One("arm", 4, 1, 10, 1));
        Assert.True(sim.Crew.Cancel(sim.Crew.HaulById(byHand)!));
        Simulation twin = sim;
        for (int i = 0; i < 4; i++)
        {
            twin = Again(sim);
            foreach (var s in new[] { sim, twin }) s.Steps(450 + 7 * i);
            Same(sim, twin);
        }
        Tell(sim, "by belt, three minutes later");
        output.WriteLine($"changes of status told: {string.Join(", ", news)}");
        Assert.Equal(200, PlantWorld.All(sim, "coal") + CoalBurnt(sim));
        Assert.True(sim.Machines.CountOf(Named(sim, "hopper"), sim.Good("coal")) > 0);
        Assert.True(sim.Machines.CountOf(Named(sim, "ashes"), sim.Good("ash")) > 0);
        Assert.True(PlantWorld.All(sim, "part") > parts + 15, $"{parts}, {PlantWorld.All(sim, "part")}");
        Assert.InRange(sim.Networks.FindGauge("boiler")!.Value, 450, 800);
        Assert.InRange(sim.Networks.FindGauge("glass")!.Value, 450, 750);
        Assert.DoesNotContain(sim.Machines.All, m => m.Broken);
    }

    /// <summary>Lumps poured onto the grate.</summary>
    private static long CoalBurnt(Simulation sim) => sim.Machines.Ledger(sim.Good("coal")).PouredOut;
}
