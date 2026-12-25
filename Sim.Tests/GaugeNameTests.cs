using Sim;
using static Sim.Tests.PlantBuildTests;
using static Sim.Tests.PlantWorld;

namespace Sim.Tests;

/// <summary>Which gauge has which name when names change hands, and that a loaded game agrees.</summary>
public class GaugeNameTests
{
    private static Simulation Reload(Simulation sim)
    {
        var twin = Define(new Simulation(new World(MaterialTables.CreateFlammable(), Goods())) { WeatherArea = sim.WeatherArea }, false);
        WorldSerializer.LoadInto(twin.World, new MemoryStream(Bytes(sim)));
        return twin;
    }

    private static ushort Kind(Simulation sim, string name) => sim.Networks.Catalog.KindId(name);

    /// <summary>Tanks in a row, each with a glass and more in it than the one before, and a regulator that sets a valve at the first.</summary>
    private static (Simulation Sim, Entity[] Glasses, Entity Regulator) Row(params string[] names)
    {
        var sim = Yard();
        var glasses = new Entity[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            Put(sim, "tank", new(4 + 4 * i, 1, 4));
            sim.Networks.Put(new(4 + 4 * i, 1, 4), Kind(sim, "tank"), "water", 100 * (i + 1), 15);
            glasses[i] = Put(sim, "water_glass", new(4 + 4 * i, 1, 3), 2);
            glasses[i].Set("name", names[i]);
        }
        var valve = Put(sim, "water_valve", new(5, 1, 4));
        var regulator = Put(sim, "regulator", new(10, 1, 10));
        Assert.True(sim.Machines.Point(regulator, glasses[^1]).IsNone && sim.Machines.Point(regulator, valve).IsNone);
        sim.Machines.Regulate(regulator, 900, 100);
        sim.Steps(2);
        return (sim, glasses, regulator);
    }

    private static string Names(Simulation sim) =>
        string.Join(" ", sim.Machines.All.Where(m => m.TypeName == "water_glass").Select(m => m.Gauge?.Name ?? "-"));

    /// <summary>The game played on and the one saved and loaded here are the same from the next step on.</summary>
    private static void Alike(Simulation sim)
    {
        var twin = Reload(sim);
        sim.Steps(3);
        twin.Steps(3);
        Assert.Equal(Names(sim), Names(twin));
        Same(sim, twin);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_name_that_becomes_free_goes_to_the_gauge_that_waits_for_it(bool atOnce)
    {
        var (sim, glass, regulator) = Row("x", "y");
        void Rename() { glass[0].Set("name", "y"); glass[1].Set("name", "z"); }
        if (atOnce) sim.World.InOneGo(Rename); else Rename();
        sim.Steps(2);
        Assert.Equal("y z", Names(sim));
        Assert.Equal((MachineStatus.Runs, new Int3(4, 1, 4)), (sim.Machines.Of(regulator)!.Status, sim.Machines.Of(regulator)!.Control!.Gauge.Cell));
        Alike(sim);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Two_gauges_change_names(bool atOnce)
    {
        var (sim, glass, regulator) = Row("x", "y");
        void Swap() { glass[0].Set("name", "y"); glass[1].Set("name", "x"); }
        if (atOnce) sim.World.InOneGo(Swap); else Swap();
        sim.Steps(2);
        Assert.Equal("y x", Names(sim));
        Assert.Equal(new Int3(4, 1, 4), sim.Machines.Of(regulator)!.Control!.Gauge.Cell); // by the name, so it is the other glass now
        Alike(sim);
    }

    [Theory]
    [InlineData("taken down")]
    [InlineData("moved off")]
    [InlineData("burst")]
    public void The_one_that_had_the_name_is_gone(string how)
    {
        var (sim, glass, _) = Row("x", "y");
        glass[0].Set("name", "y");
        sim.Steps(1);
        Assert.Equal($"y_{glass[0].Id} y", Names(sim)); // who has it keeps it
        Alike(sim);
        if (how == "taken down") sim.Entities.Remove(glass[1]);
        else if (how == "moved off") Assert.True(sim.Building.Move(glass[1], new(14, 1, 14), 0).Ok);
        else
        {
            sim.Networks.DestroySegment(new(8, 1, 4), Kind(sim, "tank"));
            sim.Steps(1);
            glass[1].Set("name", "z"); // it shows nothing, and gives the name up all the same
        }
        sim.Steps(1);
        Assert.StartsWith("y", Names(sim));
        Assert.DoesNotContain("_", Names(sim));
        Alike(sim);
    }

    /// <summary>A gauge of the level or of the game is no machine: it keeps its name, and when it is taken away the name is free.</summary>
    [Fact]
    public void The_name_of_a_gauge_that_is_no_machine()
    {
        var (sim, glass, _) = Row("x", "w");
        var own = sim.Networks.AddGauge("y", NetworkQuantity.Level, new(8, 1, 4), Kind(sim, "tank"));
        glass[0].Set("name", "y");
        sim.Steps(1);
        Assert.Equal($"y_{glass[0].Id} w", Names(sim));
        Alike(sim);
        sim.Networks.RemoveGauge(own);
        sim.Steps(1);
        Assert.Equal("y w", Names(sim));
        Alike(sim);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Random_names_are_the_same_with_and_without_a_load(int seed)
    {
        var rng = new Random(seed);
        var (sim, glass, _) = Row("a", "b", "c", "d");
        string[] names = { "a", "b", "c", "", $"a_{glass[0].Id}", $"a_{glass[1].Id}", $"b_{glass[2].Id}", $"a_{glass[1].Id}_{glass[1].Id}" };
        var twin = Reload(sim);
        for (int turn = 0; turn < 25; turn++)
        {
            var orders = Enumerable.Range(0, rng.Next(1, 4)).Select(_ => (glass[rng.Next(4)].Id, names[rng.Next(names.Length)])).ToArray();
            bool atOnce = rng.Next(2) == 0;
            foreach (var game in new[] { sim, twin })
            {
                void Rename() { foreach (var (id, name) in orders) game.Entities.Get(id)!.Set("name", name); }
                if (atOnce) game.World.InOneGo(Rename); else Rename();
            }
            twin = Reload(twin); // before anything has been wired by a step
            sim.Steps(1);
            twin.Steps(1);
            Assert.Equal(Names(sim), Names(twin));
            Same(sim, twin);
            var shown = Names(sim).Split(' ');
            Assert.Equal(4, shown.Distinct().Count());
            Assert.DoesNotContain("-", shown);
            foreach (string wanted in glass.Select(g => g.Get("name").AsText).Where(n => n.Length > 0)) Assert.Contains(wanted, shown);
        }
    }
}
