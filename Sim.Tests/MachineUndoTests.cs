using Sim;
using static Sim.Tests.PlantBuildTests;
using static Sim.Tests.PlantWorld;

namespace Sim.Tests;

/// <summary>Taking down and undoing mend nothing, and a machine that falls apart does so whatever broke it.</summary>
public class MachineUndoTests
{
    private static Simulation Fresh(int size = 24)
    {
        var goods = Goods();
        goods.Add(new EntityDef("pot"));
        var w = new World(MaterialTables.CreateFlammable(), goods);
        w.SetSolidBox(new(0, -1, 0), new(size - 1, 0, size - 1), w.Materials.Id("stone"));
        var sim = Define(new Simulation(w) { WeatherArea = (0, 0, size - 1, size - 1, 8) }, true);
        sim.Machines.Add(new MachineDef("pot")
        {
            Slots = 2, HitPoints = 10, FallsApart = true,
            Connections = new MachineConnection[] { new("wire", default, NetworkSides.All), new("water_pipe", default, NetworkSides.All) },
        });
        return sim;
    }

    private static Simulation Reload(Simulation sim)
    {
        var twin = Fresh();
        WorldSerializer.LoadInto(twin.World, new MemoryStream(Bytes(sim)));
        return twin;
    }

    private sealed class Purse(int[] iron) : IBuildFunds
    {
        public long Has(int player, string good) => good == "iron" ? iron[0] : 0;
        public void Take(int player, string good, int count) => iron[0] -= count;
        public int Give(int player, string good, int count) { iron[0] += count; return count; }
    }

    /// <summary>A purse outside of the world, so that tests see every piece of iron.</summary>
    private static int[] Pay(Simulation sim, int iron)
    {
        var purse = new[] { iron };
        sim.Building.Funds = new Purse(purse);
        return purse;
    }

    private static ushort Kind(Simulation sim, string name) => sim.Networks.Catalog.KindId(name);
    private static Entity Only(Simulation sim, string what) => sim.Entities.All.Single(e => e.Def.Name == what);
    private static Machine Boiler(Simulation sim) => sim.Machines.Of(Only(sim, "boiler"))!;
    private static int Pieces(Simulation sim) => sim.Networks.Segments.Count(s => s.Kind == Kind(sim, "boiler"));
    private static BuildCheck Down(Simulation sim, string what) => sim.Building.TakeDown(new[] { sim.Building.ThingOf(Only(sim, what))! });

    [Theory]
    [InlineData("burst", 100, true, 3, 0)]
    [InlineData("burst before a step", 100, true, 3, 0)]
    [InlineData("hit", 40, false, 4, 12)]
    [InlineData("half mended", 30, true, 4, 14)]
    [InlineData("whole", 0, false, 4, 20)]
    public void Taken_down_and_undone_it_stands_as_it_stood(string what, int damage, bool broken, int pieces, int back)
    {
        var sim = Fresh();
        var purse = Pay(sim, 50);
        var e = Put(sim, "boiler", new(5, 1, 5));
        sim.Steps(1);
        if (what.StartsWith("burst")) sim.Networks.DestroySegment(new(6, 1, 5), Kind(sim, "boiler"));
        if (what == "hit") sim.Machines.Hit(e, 40);
        if (what == "half mended") { sim.Machines.Hit(e, 100); sim.Machines.Mend(e, 70); }
        if (what != "burst before a step") sim.Steps(1);
        Assert.Equal(30, purse[0]);
        var down = Down(sim, "boiler");
        Assert.Equal((30 + back, back, 0), (purse[0], down.Cost.Sum(c => c.Count), Pieces(sim)));

        var twin = Reload(sim);
        var other = Pay(twin, purse[0]);
        foreach (var s in new[] { sim, twin })
        {
            Assert.True(s.Building.Undo().IsNone);
            var m = Boiler(s);
            Assert.Equal((damage, broken, pieces), (m.Damage, m.Broken, Pieces(s)));
            s.Steps(3);
            Assert.Equal((damage, broken, pieces), (m.Damage, m.Broken, Pieces(s)));
            Assert.Equal(broken, m.Status == MachineStatus.Broken);
        }
        Same(sim, twin);
        Assert.Equal((30, 30), (purse[0], other[0]));
        sim.Machines.Mend(Only(sim, "boiler"), 100);
        Assert.Equal((false, 4), (Boiler(sim).Broken, Pieces(sim)));
        Assert.True(sim.Building.Undo().IsNone); // mended, it is worth its price again
        Assert.Equal((50, 0), (purse[0], sim.Machines.All.Count));
    }

    [Fact]
    public void What_was_damaged_since_it_was_built_brings_less()
    {
        var sim = Fresh();
        var purse = Pay(sim, 20);
        sim.Machines.Hit(Put(sim, "boiler", new(5, 1, 5)), 25);
        Assert.True(sim.Building.Undo().IsNone);
        Assert.Equal((15, 0), (purse[0], sim.Entities.Count));
        // Nor does a plan to take it down, which lays the goods on the ground.
        purse[0] = 20;
        sim.Machines.Hit(Put(sim, "boiler", new(5, 1, 5)), 25);
        var boss = sim.Spawn("boss", new(4, 1, 5));
        var plan = sim.Building.TakeDown(new[] { sim.Building.ThingOf(Only(sim, "boiler"))! }, asPlan: true);
        Assert.True(sim.OrderBuild(boss, plan.Sites[0]).Accepted);
        sim.Steps(600);
        Assert.Equal((0, 15), (sim.Machines.All.Count, sim.Entities.All.Where(e => e.Def.Name == "iron").Sum(sim.Entities.CountOf)));
    }

    /// <summary>Hit, burst, or moved before anybody has seen that it burst: it is gone, with open ends, and what it held lies there.</summary>
    [Theory]
    [InlineData("hit", false)]
    [InlineData("burst", false)]
    [InlineData("burst", true)]
    [InlineData("moved", false)]
    [InlineData("moved", true)]
    public void One_that_falls_apart_does_so_when_a_piece_of_it_bursts(string what, bool loaded)
    {
        var sim = Fresh();
        var pot = sim.Entities.Spawn("pot", new(5, 1, 5))!;
        sim.Networks.AddSegment(new(6, 1, 5), Kind(sim, "wire"), NetworkSides.All);
        sim.Machines.Put(pot, sim.Good("coal"), 3);
        sim.Steps(1);
        int gone = 0;
        if (what == "hit") Assert.True(sim.Machines.Hit(pot, 10));
        else sim.Networks.DestroySegment(new(5, 1, 5), Kind(sim, "water_pipe"));
        if (what == "moved") Assert.True(sim.Entities.PlaceInCells(pot, new(9, 1, 9)));
        if (loaded) sim = Reload(sim);
        sim.Entities.Removed += _ => gone++;
        var twin = Reload(sim);
        foreach (var s in new[] { sim, twin })
        {
            s.Steps(2);
            Assert.Empty(s.Machines.All);
            var left = Assert.Single(s.Entities.All);
            Assert.Equal(("coal", 3, new Int3(what == "moved" ? 9 : 5, 1, what == "moved" ? 9 : 5)), (left.Def.Name, s.Entities.CountOf(left), left.Cell));
            Assert.Equal(new Int3(6, 1, 5), Assert.Single(s.Networks.Segments).Cell);
        }
        Assert.Equal(what == "hit" ? 0 : 1, gone);
        Same(sim, twin);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Random_orders_and_undoing_mend_nothing_and_make_no_iron(int seed)
    {
        var random = new Random(seed);
        var sim = Fresh();
        var twin = Reload(sim);
        var purses = new Dictionary<Simulation, int[]> { [sim] = Pay(sim, 200) };
        purses[twin] = Pay(twin, 200);
        string[] what = { "boiler", "tank", "engine", "steam_valve" };
        int undone = 0;
        for (int round = 0; round < 300; round++)
        {
            int dice = random.Next(100), a = random.Next(1000), amount = random.Next(1, 130), turn = random.Next(4);
            var cell = new Int3(random.Next(1, 10), 1, random.Next(1, 10));
            foreach (var s in new[] { sim, twin })
            {
                s.Networks.LoadPendingState();
                var all = s.Machines.All.ToList();
                if (dice < 30 || all.Count == 0) s.Building.Build(new BuildOrder(new BuildItem(what[a % what.Length], cell, turn)));
                else if (dice < 40) s.Building.Move(all[a % all.Count].Entity!, cell, turn);
                else if (dice < 60) { if (all[a % all.Count] is { Broken: false } m) s.Machines.Hit(m.Entity!, amount); }
                else if (dice < 75)
                {
                    var own = s.Networks.Segments.ToList();
                    if (own.Count > 0) s.Networks.DestroySegment(own[a % own.Count].Cell, own[a % own.Count].Kind);
                }
                else if (dice < 90)
                {
                    // Down and back again: nothing has become better, or cost anything.
                    s.Steps(dice % 2);
                    var e = all[a % all.Count].Entity!;
                    s.Steps(1);
                    var m = s.Machines.Of(e)!;
                    var was = (m.Damage, m.Broken, string.Concat(m.Lost), purses[s][0]);
                    Assert.True(s.Building.TakeDown(new[] { s.Building.ThingOf(e)! }).Ok);
                    var why = s.Building.Undo();
                    if (!why.IsNone) continue;
                    m = s.Machines.All[^1];
                    Assert.Equal(was, (m.Damage, m.Broken, string.Concat(m.Lost), purses[s][0]));
                    undone++;
                }
                else s.Building.Undo();
                s.Steps(a % 2);
                Assert.InRange(purses[s][0], 0, 200);
            }
            Same(sim, twin);
            Assert.Equal(purses[sim][0], purses[twin][0]);
            if (round % 5 != 0) continue;
            int iron = purses[twin][0];
            twin = Reload(sim);
            purses[twin] = Pay(twin, iron);
        }
        Assert.True(undone > 30, $"{undone}");
    }
}
